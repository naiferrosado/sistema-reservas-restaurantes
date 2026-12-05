using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SistemaReservas.Data;
using SistemaReservas.Models;
using SistemaReservas.Services;
using SistemaReservas.ViewModels;

namespace SistemaReservas.Controllers
{
    [Authorize]
    public class DashboardController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly IEmailService _emailService;
        private readonly ILogger<DashboardController> _logger;

        private static readonly HashSet<string> ValidRoles = new(StringComparer.Ordinal)
        {
            "Administrador",
            "Gerente / Encargado",
            "Anfitrión / Recepcionista",
            "Mesero / Personal de Sala"
        };

        private static readonly HashSet<string> AllowedImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".png", ".webp"
        };

        private const long MaxImageFileBytes = 5 * 1024 * 1024; // 5 MB

        private string GetCurrentRole() =>
            User.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value ?? string.Empty;

        private bool IsAjaxRequest() =>
            string.Equals(Request.Headers["X-Requested-With"], "XMLHttpRequest", StringComparison.OrdinalIgnoreCase);

        private IActionResult UserFormError(string message, int restaurantId)
        {
            if (IsAjaxRequest())
                return BadRequest(new { success = false, message });

            TempData["ErrorMessage"] = message;
            return RedirectToAction(nameof(Index), new { restaurantId, tab = "users" });
        }

        private IActionResult UserFormSuccess(string message, int restaurantId)
        {
            if (IsAjaxRequest())
            {
                TempData["SuccessMessage"] = message;
                return Ok(new { success = true, message });
            }

            TempData["SuccessMessage"] = message;
            return RedirectToAction(nameof(Index), new { restaurantId, tab = "users" });
        }

        private static bool CanManageTargetRole(string currentRole, string targetRole)
        {
            if (currentRole == "Administrador") return true;
            if (currentRole == "Gerente / Encargado") return targetRole != "Administrador";
            return false;
        }

        private static bool IsSafeImageUrl(string? url)
        {
            if (string.IsNullOrWhiteSpace(url)) return true;
            var trimmed = url.Trim();
            if (trimmed.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase)) return true;
            if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
            {
                return uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp;
            }
            return false;
        }

        private async Task<(bool Success, string? Url, string? ErrorMessage)> SaveValidatedDishImageAsync(IFormFile imageFile)
        {
            if (imageFile.Length <= 0)
                return (false, null, "El archivo de imagen está vacío.");

            if (imageFile.Length > MaxImageFileBytes)
                return (false, null, "La imagen no puede superar los 5 MB.");

            var ext = Path.GetExtension(imageFile.FileName);
            if (string.IsNullOrWhiteSpace(ext) || !AllowedImageExtensions.Contains(ext))
                return (false, null, "Formato de imagen no permitido. Solo se aceptan JPG, PNG o WEBP.");

            // Verificar firma binaria (magic bytes) para evitar archivos renombrados maliciosos
            using var ms = new MemoryStream();
            await imageFile.CopyToAsync(ms);
            var bytes = ms.ToArray();
            if (!HasValidImageSignature(bytes, ext))
                return (false, null, "El contenido del archivo no corresponde a una imagen válida.");

            var uploadsDir = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads", "dishes");
            if (!Directory.Exists(uploadsDir)) Directory.CreateDirectory(uploadsDir);

            var fileName = $"{Guid.NewGuid():N}{ext.ToLowerInvariant()}";
            var filePath = Path.Combine(uploadsDir, fileName);
            await System.IO.File.WriteAllBytesAsync(filePath, bytes);

            return (true, $"/uploads/dishes/{fileName}", null);
        }

        private static bool HasValidImageSignature(byte[] bytes, string ext)
        {
            if (bytes.Length < 12) return false;
            return ext.ToLowerInvariant() switch
            {
                ".jpg" or ".jpeg" => bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF,
                ".png" => bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47,
                ".webp" => bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46 &&
                           bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50,
                _ => false
            };
        }

        public DashboardController(
            ApplicationDbContext context,
            IEmailService emailService,
            ILogger<DashboardController> logger)
        {
            _context = context;
            _emailService = emailService;
            _logger = logger;
        }

        // GET /Dashboard/Index?restaurantId=1&tab=reservations
        [HttpGet]
        public async Task<IActionResult> Index(int? restaurantId, string? tab, string? filterStatus, string? filterSearch, DateTime? filterDate)
        {
            var currentRole = User.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value ?? "Administrador";

            // Control de acceso a pestañas según rol
            if (tab == "users" && currentRole != "Administrador" && currentRole != "Gerente / Encargado")
            {
                tab = "reservations";
            }
            if ((tab == "menu" || tab == "restaurants") && currentRole != "Administrador" && currentRole != "Gerente / Encargado")
            {
                tab = "reservations";
            }
            if (tab == "inbox" && currentRole == "Mesero / Personal de Sala")
            {
                tab = "reservations";
            }

            var restaurants = await _context.Restaurants
                .Include(r => r.Tables)
                .Include(r => r.MenuItems)
                .Include(r => r.Reservations)
                .OrderBy(r => r.Id)
                .ToListAsync();

            if (!restaurants.Any())
            {
                return View(new DashboardViewModel());
            }

            var selectedId = restaurantId ?? restaurants.First().Id;
            var selectedRestaurant = restaurants.FirstOrDefault(r => r.Id == selectedId) ?? restaurants.First();

            var today = DateTimeHelper.Today;

            // KPIs
            var todayReservations = await _context.Reservations
                .Where(r => r.RestaurantId == selectedId && r.ReservationDate.Date == today)
                .ToListAsync();

            var allTables = await _context.Tables
                .Where(t => t.RestaurantId == selectedId)
                .OrderBy(t => t.Location)
                .ThenBy(t => t.TableNumber)
                .ToListAsync();

            int totalTables = allTables.Count;
            int occupiedTables = allTables.Count(t => t.Status == "Ocupada" || t.Status == "Reservada");
            double occupancyRate = totalTables > 0
                ? Math.Round(((double)occupiedTables / totalTables) * 100, 1)
                : 0.0;

            // Tabla de reservas con filtros
            var resQuery = _context.Reservations
                .Include(r => r.Restaurant)
                .Include(r => r.Table)
                .Include(r => r.Customer)
                .Where(r => r.RestaurantId == selectedId)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(filterStatus) && filterStatus != "Todos")
                resQuery = resQuery.Where(r => r.Status == filterStatus);

            if (filterDate.HasValue)
            {
                var fd = filterDate.Value.Date;
                resQuery = resQuery.Where(r => r.ReservationDate.Date == fd);
            }

            if (!string.IsNullOrWhiteSpace(filterSearch))
            {
                var s = filterSearch.ToLower();
                resQuery = resQuery.Where(r =>
                    r.Customer!.FullName.ToLower().Contains(s) ||
                    r.Customer.Email.ToLower().Contains(s) ||
                    r.ReservationCode.ToLower().Contains(s));
            }

            var reservations = await resQuery
                .OrderByDescending(r => r.ReservationDate)
                .ThenBy(r => r.ReservationTime)
                .ToListAsync();

            // Mesas agrupadas por zona para plano
            var tablesByZone = allTables
                .GroupBy(t => t.Location)
                .ToDictionary(g => g.Key, g => g.ToList());

            // Bandeja de correos (solo para roles con acceso)
            var notifications = currentRole != "Mesero / Personal de Sala"
                ? await _context.Notifications
                    .Where(n => n.ReservationId != null)
                    .OrderByDescending(n => n.SentAt)
                    .Take(50)
                    .ToListAsync()
                : new List<NotificationLog>();

            // Menú (normalizado con categoría y etiquetas)
            var menuItems = await _context.MenuItems
                .Include(m => m.MenuCategory)
                .Include(m => m.MenuItemTags)
                    .ThenInclude(mt => mt.Tag)
                .Where(m => m.RestaurantId == selectedId)
                .OrderBy(m => m.MenuCategory!.Name)
                .ThenBy(m => m.Name)
                .ToListAsync();

            var menuByCategory = menuItems
                .GroupBy(m => m.Category)
                .ToDictionary(g => g.Key, g => g.ToList());

            // Lista de usuarios (solo cargada para Administrador y Gerente)
            var users = (currentRole == "Administrador" || currentRole == "Gerente / Encargado")
                ? await _context.Users
                    .Include(u => u.RoleEntity)
                    .OrderBy(u => u.FullName)
                    .ToListAsync()
                : new List<User>();

            var vm = new DashboardViewModel
            {
                SelectedRestaurantId = selectedId,
                Restaurants = restaurants,
                SelectedRestaurant = selectedRestaurant,
                ActiveTab = tab ?? "reservations",
                TotalReservationsToday = todayReservations.Count,
                ExpectedGuestsToday = todayReservations
                    .Where(r => r.Status == "Aprobada" || r.Status == "Confirmada" || r.Status == "Pendiente")
                    .Sum(r => r.PartySize),
                OccupancyRate = occupancyRate,
                PendingCount = todayReservations.Count(r => r.Status == "Pendiente"),
                ConfirmedCount = todayReservations.Count(r => r.Status == "Aprobada" || r.Status == "Confirmada"),
                RejectedCount = todayReservations.Count(r => r.Status == "Rechazada"),
                TotalTables = totalTables,
                OccupiedTables = occupiedTables,
                Reservations = reservations,
                FilterStatus = filterStatus,
                FilterSearch = filterSearch,
                FilterDate = filterDate,
                TablesByZone = tablesByZone,
                Notifications = notifications,
                MenuItems = menuItems,
                MenuByCategory = menuByCategory,
                Users = users
            };

            return View(vm);
        }

        // =====================================================================
        // MÓDULO DE GESTIÓN DE USUARIOS (Administrador y Gerente)
        // =====================================================================

        // POST /Dashboard/CreateUser
        [HttpPost]
        [Authorize(Roles = "Administrador,Gerente / Encargado")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateUser(
            int restaurantId,
            string fullName,
            string email,
            string temporaryPassword,
            string role,
            bool isActive = true)
        {
            if (string.IsNullOrWhiteSpace(fullName) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(temporaryPassword))
                return UserFormError("Todos los campos obligatorios deben completarse.", restaurantId);

            var targetRole = string.IsNullOrWhiteSpace(role) ? "Anfitrión / Recepcionista" : role.Trim();
            if (!ValidRoles.Contains(targetRole))
                return UserFormError("El rol seleccionado no es válido.", restaurantId);

            if (!CanManageTargetRole(GetCurrentRole(), targetRole))
                return UserFormError("No tienes permisos para crear usuarios con el rol Administrador.", restaurantId);

            var trimmedPassword = temporaryPassword.Trim();
            var (isPwdValid, pwdError) = PasswordPolicy.Validate(trimmedPassword);
            if (!isPwdValid)
                return UserFormError(pwdError, restaurantId);

            var cleanEmail = email.Trim().ToLowerInvariant();
            var exists = await _context.Users.AnyAsync(u => u.Email.ToLower() == cleanEmail);
            if (exists)
                return UserFormError($"El correo electrónico '{cleanEmail}' ya se encuentra registrado con otro usuario.", restaurantId);

            var roleEntity = await _context.Roles.FirstOrDefaultAsync(r => r.Name == targetRole);
            if (roleEntity == null)
            {
                roleEntity = new RoleEntity { Name = targetRole };
                _context.Roles.Add(roleEntity);
                await _context.SaveChangesAsync();
            }

            var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<string>();
            var user = new User
            {
                FullName = fullName.Trim(),
                Email = cleanEmail,
                RoleId = roleEntity.Id,
                RoleEntity = roleEntity,
                IsActive = isActive,
                PasswordHash = hasher.HashPassword(cleanEmail, trimmedPassword),
                CreatedAt = DateTime.UtcNow
            };

            _context.Users.Add(user);
            await _context.SaveChangesAsync();

            _logger.LogInformation("Usuario creado: {Email} con rol {Role}", user.Email, user.Role);
            return UserFormSuccess($"Usuario \"{user.FullName}\" ({user.Role}) creado exitosamente.", restaurantId);
        }

        // POST /Dashboard/UpdateUser
        [HttpPost]
        [Authorize(Roles = "Administrador,Gerente / Encargado")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateUser(
            int id,
            int restaurantId,
            string fullName,
            string email,
            string role,
            bool isActive = true)
        {
            var user = await _context.Users.Include(u => u.RoleEntity).FirstOrDefaultAsync(u => u.Id == id);
            if (user == null) return NotFound();

            if (!CanManageTargetRole(GetCurrentRole(), user.Role))
            {
                TempData["ErrorMessage"] = "No tienes permisos para eliminar una cuenta de Administrador.";
                return RedirectToAction(nameof(Index), new { restaurantId, tab = "users" });
            }

            if (!CanManageTargetRole(GetCurrentRole(), user.Role))
            {
                TempData["ErrorMessage"] = "No tienes permisos para cambiar el estado de una cuenta de Administrador.";
                return RedirectToAction(nameof(Index), new { restaurantId, tab = "users" });
            }

            var currentRole = GetCurrentRole();
            if (!CanManageTargetRole(currentRole, user.Role))
                return UserFormError("No tienes permisos para modificar una cuenta de Administrador.", restaurantId);

            if (string.IsNullOrWhiteSpace(fullName) || string.IsNullOrWhiteSpace(email))
                return UserFormError("El nombre y el correo son obligatorios.", restaurantId);

            var targetRole = string.IsNullOrWhiteSpace(role) ? user.Role : role.Trim();
            if (!ValidRoles.Contains(targetRole))
                return UserFormError("El rol seleccionado no es válido.", restaurantId);

            if (!CanManageTargetRole(currentRole, targetRole))
                return UserFormError("No tienes permisos para asignar el rol Administrador.", restaurantId);

            var cleanEmail = email.Trim().ToLowerInvariant();
            var duplicate = await _context.Users.AnyAsync(u => u.Email.ToLower() == cleanEmail && u.Id != id);
            if (duplicate)
                return UserFormError($"El correo '{cleanEmail}' ya está asignado a otro usuario.", restaurantId);

            // Si es el usuario logueado en sesión, proteger contra auto-desactivación o pérdida de rol administrativo
            var currentUserId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (currentUserId == id.ToString())
            {
                targetRole = user.Role;
                isActive = true;
            }

            var roleEntity = await _context.Roles.FirstOrDefaultAsync(r => r.Name == targetRole);
            if (roleEntity == null)
            {
                roleEntity = new RoleEntity { Name = targetRole };
                _context.Roles.Add(roleEntity);
                await _context.SaveChangesAsync();
            }

            user.FullName = fullName.Trim();
            user.Email = cleanEmail;
            user.RoleId = roleEntity.Id;
            user.RoleEntity = roleEntity;
            user.IsActive = isActive;
            if (isActive)
            {
                user.FailedLoginAttempts = 0;
            }

            await _context.SaveChangesAsync();

            return UserFormSuccess($"Usuario \"{user.FullName}\" actualizado correctamente.", restaurantId);
        }

        // POST /Dashboard/ToggleUserStatus
        [HttpPost]
        [Authorize(Roles = "Administrador,Gerente / Encargado")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleUserStatus(int id, int restaurantId)
        {
            var user = await _context.Users.Include(u => u.RoleEntity).FirstOrDefaultAsync(u => u.Id == id);
            if (user == null) return NotFound();

            if (!CanManageTargetRole(GetCurrentRole(), user.Role))
            {
                TempData["ErrorMessage"] = "No tienes permisos para cambiar el estado de una cuenta de Administrador.";
                return RedirectToAction(nameof(Index), new { restaurantId, tab = "users" });
            }

            var currentUserId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (currentUserId == id.ToString())
            {
                TempData["ErrorMessage"] = "No puedes desactivar tu propia cuenta activa.";
                return RedirectToAction(nameof(Index), new { restaurantId, tab = "users" });
            }

            user.IsActive = !user.IsActive;
            if (user.IsActive)
            {
                user.FailedLoginAttempts = 0;
            }
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = $"El usuario \"{user.FullName}\" ahora está {(user.IsActive ? "Activo" : "Inactivo")}.";
            return RedirectToAction(nameof(Index), new { restaurantId, tab = "users" });
        }

        // POST /Dashboard/ResetUserPassword
        [HttpPost]
        [Authorize(Roles = "Administrador,Gerente / Encargado")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetUserPassword(
            int id,
            int restaurantId,
            string? newPassword,
            bool sendEmail = false)
        {
            var user = await _context.Users.Include(u => u.RoleEntity).FirstOrDefaultAsync(u => u.Id == id);
            if (user == null) return NotFound();

            if (!CanManageTargetRole(GetCurrentRole(), user.Role))
                return UserFormError("No tienes permisos para restablecer la contraseña de un Administrador.", restaurantId);

            var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<string>();

            if (!string.IsNullOrWhiteSpace(newPassword))
            {
                var trimmedPassword = newPassword.Trim();
                var (isPwdValid, pwdError) = PasswordPolicy.Validate(trimmedPassword);
                if (!isPwdValid)
                    return UserFormError(pwdError, restaurantId);

                user.PasswordHash = hasher.HashPassword(user.Email.ToLowerInvariant(), trimmedPassword);
                user.ResetToken = null;
                user.ResetTokenExpiresAt = null;
                user.FailedLoginAttempts = 0;
                user.IsActive = true;
                await _context.SaveChangesAsync();
            }

            if (sendEmail)
            {
                var tokenBytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
                var token = Convert.ToHexString(tokenBytes).ToLowerInvariant();
                user.ResetToken = PasswordPolicy.HashToken(token);
                user.ResetTokenExpiresAt = DateTime.UtcNow.AddMinutes(30);
                await _context.SaveChangesAsync();

                var resetLink = Url.Action("ResetPassword", "Account", new { token, email = user.Email }, Request.Scheme)
                    ?? $"{Request.Scheme}://{Request.Host}/Account/ResetPassword?token={token}&email={Uri.EscapeDataString(user.Email)}";

                try
                {
                    await _emailService.SendPasswordResetAsync(user.Email, user.FullName, resetLink, 30);
                    return UserFormSuccess($"Contraseña actualizada y enlace de acceso enviado a {user.Email}.", restaurantId);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error al enviar correo de recuperación a {Email}", user.Email);
                    return UserFormSuccess($"Contraseña actualizada para {user.FullName}, pero falló el envío del correo SMTP.", restaurantId);
                }
            }
            else
            {
                return UserFormSuccess($"Contraseña de {user.FullName} actualizada exitosamente.", restaurantId);
            }
        }

        // POST /Dashboard/DeleteUser
        [HttpPost]
        [Authorize(Roles = "Administrador,Gerente / Encargado")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteUser(int id, int restaurantId)
        {
            var currentUserId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (currentUserId == id.ToString())
            {
                TempData["ErrorMessage"] = "No puedes eliminar tu propio usuario en sesión.";
                return RedirectToAction(nameof(Index), new { restaurantId, tab = "users" });
            }

            var user = await _context.Users.Include(u => u.RoleEntity).FirstOrDefaultAsync(u => u.Id == id);
            if (user == null) return NotFound();

            if (!CanManageTargetRole(GetCurrentRole(), user.Role))
            {
                TempData["ErrorMessage"] = "No tienes permisos para eliminar una cuenta de Administrador.";
                return RedirectToAction(nameof(Index), new { restaurantId, tab = "users" });
            }

            if (!CanManageTargetRole(GetCurrentRole(), user.Role))
            {
                TempData["ErrorMessage"] = "No tienes permisos para cambiar el estado de una cuenta de Administrador.";
                return RedirectToAction(nameof(Index), new { restaurantId, tab = "users" });
            }

            var name = user.FullName;
            _context.Users.Remove(user);
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = $"Usuario \"{name}\" eliminado correctamente.";
            return RedirectToAction(nameof(Index), new { restaurantId, tab = "users" });
        }

        // =====================================================================
        // GESTIÓN DE RESERVAS (Aprobación, Rechazo, Finalización)
        // =====================================================================

        // POST /Dashboard/ApproveReservation
        [HttpPost]
        [Authorize(Roles = "Administrador,Gerente / Encargado,Anfitrión / Recepcionista")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ApproveReservation(int id, int restaurantId)
        {
            var reservation = await _context.Reservations
                .Include(r => r.Restaurant)
                .Include(r => r.Table)
                .Include(r => r.Customer)
                .FirstOrDefaultAsync(r => r.Id == id);

            if (reservation == null)
                return NotFound();

            var previousStatus = reservation.Status;
            reservation.Status = "Aprobada";
            reservation.UpdatedAt = DateTime.UtcNow;

            // Actualizar estado de mesa si la reserva es para hoy
            if (reservation.Table != null && reservation.ReservationDate.Date == DateTime.UtcNow.Date)
            {
                reservation.Table.Status = "Reservada";
            }

            await _context.SaveChangesAsync();

            // Enviar correo de confirmación
            if (previousStatus != "Aprobada" && previousStatus != "Confirmada")
            {
                try
                {
                    await _emailService.SendReservationConfirmationAsync(reservation);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error al enviar correo de aprobación para reserva {Id}", id);
                }
            }

            TempData["SuccessMessage"] = $"Reserva {reservation.ReservationCode} aprobada correctamente.";
            return RedirectToAction(nameof(Index), new { restaurantId, tab = "reservations" });
        }

        // POST /Dashboard/RejectReservation
        [HttpPost]
        [Authorize(Roles = "Administrador,Gerente / Encargado,Anfitrión / Recepcionista")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RejectReservation(int id, int restaurantId, string? reason)
        {
            var reservation = await _context.Reservations
                .Include(r => r.Restaurant)
                .Include(r => r.Table)
                .Include(r => r.Customer)
                .FirstOrDefaultAsync(r => r.Id == id);

            if (reservation == null)
                return NotFound();

            var previousStatus = reservation.Status;
            reservation.Status = "Rechazada";
            reservation.AdminNotes = reason ?? "Sin motivo especificado.";
            reservation.UpdatedAt = DateTime.UtcNow;

            // Liberar la mesa si fue asignada
            if (reservation.Table != null)
            {
                var hasOtherActiveReservations = await _context.Reservations.AnyAsync(r =>
                    r.TableId == reservation.TableId &&
                    r.Id != reservation.Id &&
                    (r.Status == "Aprobada" || r.Status == "Confirmada" || r.Status == "Pendiente"));

                if (!hasOtherActiveReservations)
                {
                    reservation.Table.Status = "Disponible";
                }
            }

            await _context.SaveChangesAsync();

            if (previousStatus != "Rechazada")
            {
                try
                {
                    await _emailService.SendReservationRejectionAsync(reservation, reason);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error al enviar correo de rechazo para reserva {Id}", id);
                }
            }

            TempData["SuccessMessage"] = $"Reserva {reservation.ReservationCode} rechazada.";
            return RedirectToAction(nameof(Index), new { restaurantId, tab = "reservations" });
        }

        // POST /Dashboard/CompleteReservation
        [HttpPost]
        [Authorize(Roles = "Administrador,Gerente / Encargado,Anfitrión / Recepcionista,Mesero / Personal de Sala")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CompleteReservation(int id, int restaurantId)
        {
            var reservation = await _context.Reservations
                .Include(r => r.Table)
                .FirstOrDefaultAsync(r => r.Id == id && r.RestaurantId == restaurantId);

            if (reservation == null)
                return NotFound();

            reservation.Status = "Finalizada";
            reservation.UpdatedAt = DateTimeHelper.Now;

            if (reservation.Table != null)
            {
                reservation.Table.Status = "Disponible";
            }

            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = $"Servicio finalizado para {reservation.ReservationCode}. Mesa liberada.";
            return RedirectToAction(nameof(Index), new { restaurantId, tab = "reservations" });
        }

        // POST /Dashboard/ReleaseTable
        [HttpPost]
        [Authorize(Roles = "Administrador,Gerente / Encargado,Anfitrión / Recepcionista,Mesero / Personal de Sala")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ReleaseTable(int tableId, int restaurantId)
        {
            var table = await _context.Tables.FirstOrDefaultAsync(t => t.Id == tableId && t.RestaurantId == restaurantId);
            if (table != null)
            {
                table.Status = "Disponible";
                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = $"Mesa {table.TableNumber} ({table.Location}) marcada como Disponible.";
            }

            return RedirectToAction(nameof(Index), new { restaurantId, tab = "floorplan" });
        }

        // POST /Dashboard/ReleaseAllTables
        [HttpPost]
        [Authorize(Roles = "Administrador,Gerente / Encargado,Anfitrión / Recepcionista,Mesero / Personal de Sala")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ReleaseAllTables(int restaurantId)
        {
            var tables = await _context.Tables
                .Where(t => t.RestaurantId == restaurantId && t.Status != "Disponible")
                .ToListAsync();

            foreach (var table in tables)
            {
                table.Status = "Disponible";
            }

            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = $"Se han liberado {tables.Count} mesa(s). Todas están Disponibles.";
            return RedirectToAction(nameof(Index), new { restaurantId, tab = "floorplan" });
        }

        // =====================================================================
        // CRUD GESTIÓN DE MENÚ (Solo Administrador y Gerente)
        // =====================================================================

        // POST /Dashboard/AddMenuItem
        [HttpPost]
        [Authorize(Roles = "Administrador,Gerente / Encargado")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddMenuItem(
            int restaurantId,
            string name,
            string? description,
            decimal price,
            string category,
            string? imageUrl,
            string? tags,
            IFormFile? imageFile,
            bool isAvailable = true)
        {
            if (string.IsNullOrWhiteSpace(name) || price <= 0)
            {
                TempData["ErrorMessage"] = "El nombre y el precio del platillo son obligatorios.";
                return RedirectToAction(nameof(Index), new { restaurantId, tab = "menu" });
            }

            string finalImageUrl = IsSafeImageUrl(imageUrl) ? (imageUrl?.Trim() ?? string.Empty) : string.Empty;

            if (imageFile != null && imageFile.Length > 0)
            {
                var (success, savedUrl, uploadError) = await SaveValidatedDishImageAsync(imageFile);
                if (!success)
                {
                    TempData["ErrorMessage"] = uploadError ?? "No se pudo procesar la imagen.";
                    return RedirectToAction(nameof(Index), new { restaurantId, tab = "menu" });
                }
                finalImageUrl = savedUrl!;
            }

            if (string.IsNullOrWhiteSpace(finalImageUrl))
            {
                finalImageUrl = "https://images.unsplash.com/photo-1546069901-ba9599a7e63c?auto=format&fit=crop&w=600&q=80";
            }

            var categoryName = string.IsNullOrWhiteSpace(category) ? "Platos Fuertes" : category.Trim();
            var categoryEntity = await _context.MenuCategories
                .FirstOrDefaultAsync(c => c.Name.ToLower() == categoryName.ToLower());
            if (categoryEntity == null)
            {
                categoryEntity = new MenuCategory { Name = categoryName };
                _context.MenuCategories.Add(categoryEntity);
                await _context.SaveChangesAsync();
            }

            var item = new MenuItem
            {
                RestaurantId = restaurantId,
                Name = name.Trim(),
                Description = description?.Trim() ?? string.Empty,
                Price = price,
                CategoryId = categoryEntity.Id,
                ImageUrl = finalImageUrl,
                IsAvailable = isAvailable
            };

            _context.MenuItems.Add(item);
            await _context.SaveChangesAsync();
            await SyncMenuItemTagsAsync(item.Id, tags);

            TempData["SuccessMessage"] = $"Platillo \"{item.Name}\" agregado a la carta exitosamente.";
            return RedirectToAction(nameof(Index), new { restaurantId, tab = "menu" });
        }

        // POST /Dashboard/CreateMenuItem (alias para compatibilidad)
        [HttpPost]
        [Authorize(Roles = "Administrador,Gerente / Encargado")]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> CreateMenuItem(
            int restaurantId,
            string name,
            string? description,
            decimal price,
            string category,
            string? imageUrl,
            string? tags,
            bool isAvailable = true)
        {
            return AddMenuItem(restaurantId, name, description, price, category, imageUrl, tags, null, isAvailable);
        }

        // POST /Dashboard/UpdateMenuItem
        [HttpPost]
        [Authorize(Roles = "Administrador,Gerente / Encargado")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateMenuItem(
            int id,
            int restaurantId,
            string name,
            string? description,
            decimal price,
            string category,
            string? imageUrl,
            string? tags,
            IFormFile? imageFile,
            bool isAvailable = true)
        {
            var item = await _context.MenuItems.FirstOrDefaultAsync(m => m.Id == id && m.RestaurantId == restaurantId);
            if (item == null)
                return NotFound();

            if (string.IsNullOrWhiteSpace(name))
            {
                TempData["ErrorMessage"] = "El nombre del platillo es obligatorio.";
                return RedirectToAction(nameof(Index), new { restaurantId, tab = "menu" });
            }

            item.Name = name.Trim();
            item.Description = description?.Trim() ?? string.Empty;
            item.Price = price > 0 ? price : item.Price;
            if (!string.IsNullOrWhiteSpace(category))
            {
                var catName = category.Trim();
                var catEntity = await _context.MenuCategories
                    .FirstOrDefaultAsync(c => c.Name.ToLower() == catName.ToLower());
                if (catEntity == null)
                {
                    catEntity = new MenuCategory { Name = catName };
                    _context.MenuCategories.Add(catEntity);
                    await _context.SaveChangesAsync();
                }
                item.CategoryId = catEntity.Id;
            }
            item.IsAvailable = isAvailable;

            if (imageFile != null && imageFile.Length > 0)
            {
                var (success, savedUrl, uploadError) = await SaveValidatedDishImageAsync(imageFile);
                if (!success)
                {
                    TempData["ErrorMessage"] = uploadError ?? "No se pudo procesar la imagen.";
                    return RedirectToAction(nameof(Index), new { restaurantId, tab = "menu" });
                }
                item.ImageUrl = savedUrl!;
            }
            else if (!string.IsNullOrWhiteSpace(imageUrl) && IsSafeImageUrl(imageUrl))
            {
                item.ImageUrl = imageUrl.Trim();
            }

            await _context.SaveChangesAsync();
            await SyncMenuItemTagsAsync(item.Id, tags);

            TempData["SuccessMessage"] = $"Platillo \"{item.Name}\" actualizado exitosamente.";
            return RedirectToAction(nameof(Index), new { restaurantId, tab = "menu" });
        }

        private async Task SyncMenuItemTagsAsync(int menuItemId, string? tagsCsv)
        {
            var existing = await _context.MenuItemTags.Where(mt => mt.MenuItemId == menuItemId).ToListAsync();
            if (existing.Any())
            {
                _context.MenuItemTags.RemoveRange(existing);
            }

            if (!string.IsNullOrWhiteSpace(tagsCsv))
            {
                var tagNames = tagsCsv
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                foreach (var tagName in tagNames)
                {
                    var tag = await _context.Tags.FirstOrDefaultAsync(t => t.Name.ToLower() == tagName.ToLower());
                    if (tag == null)
                    {
                        tag = new Tag { Name = tagName };
                        _context.Tags.Add(tag);
                        await _context.SaveChangesAsync();
                    }

                    _context.MenuItemTags.Add(new MenuItemTag
                    {
                        MenuItemId = menuItemId,
                        TagId = tag.Id
                    });
                }
            }

            await _context.SaveChangesAsync();
        }

        // POST /Dashboard/DeleteMenuItem
        [HttpPost]
        [Authorize(Roles = "Administrador,Gerente / Encargado")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteMenuItem(int id, int restaurantId)
        {
            var item = await _context.MenuItems.FirstOrDefaultAsync(m => m.Id == id && m.RestaurantId == restaurantId);
            if (item != null)
            {
                var name = item.Name;
                _context.MenuItems.Remove(item);
                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = $"Platillo \"{name}\" eliminado de la carta.";
            }

            return RedirectToAction(nameof(Index), new { restaurantId, tab = "menu" });
        }

        // POST /Dashboard/ToggleMenuItemAvailability
        [HttpPost]
        [Authorize(Roles = "Administrador,Gerente / Encargado")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleMenuItemAvailability(int id, int restaurantId)
        {
            var item = await _context.MenuItems.FirstOrDefaultAsync(m => m.Id == id && m.RestaurantId == restaurantId);
            if (item != null)
            {
                item.IsAvailable = !item.IsAvailable;
                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = $"Platillo \"{item.Name}\" ahora está {(item.IsAvailable ? "Disponible" : "No disponible")}.";
            }

            return RedirectToAction(nameof(Index), new { restaurantId, tab = "menu" });
        }

        // =====================================================================
        // CRUD PLANO DE MESAS (Administrador y Gerente)
        // =====================================================================

        // POST /Dashboard/CreateTable
        [HttpPost]
        [Authorize(Roles = "Administrador,Gerente / Encargado")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateTable(
            int restaurantId,
            int tableNumber,
            int capacity,
            string location,
            string status)
        {
            var restaurant = await _context.Restaurants.FindAsync(restaurantId);
            if (restaurant == null) return NotFound();

            if (tableNumber <= 0)
            {
                TempData["ErrorMessage"] = "El número de mesa debe ser un entero positivo mayor a cero.";
                return RedirectToAction(nameof(Index), new { restaurantId, tab = "floorplan" });
            }

            var duplicate = await _context.Tables.AnyAsync(t => t.RestaurantId == restaurantId && t.TableNumber == tableNumber);
            if (duplicate)
            {
                TempData["ErrorMessage"] = $"Ya existe una mesa con el número {tableNumber} en este restaurante.";
                return RedirectToAction(nameof(Index), new { restaurantId, tab = "floorplan" });
            }

            var table = new RestaurantTable
            {
                RestaurantId = restaurantId,
                TableNumber = tableNumber,
                Capacity = capacity > 0 ? capacity : 2,
                Location = string.IsNullOrWhiteSpace(location) ? "Salón Principal" : location.Trim(),
                Status = string.IsNullOrWhiteSpace(status) ? "Disponible" : status.Trim(),
                PosX = 0,
                PosY = 0
            };

            _context.Tables.Add(table);
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = $"Mesa {table.TableNumber} creada exitosamente en {table.Location}.";
            return RedirectToAction(nameof(Index), new { restaurantId, tab = "floorplan" });
        }

        // POST /Dashboard/UpdateTable
        [HttpPost]
        [Authorize(Roles = "Administrador,Gerente / Encargado")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateTable(
            int id,
            int restaurantId,
            int tableNumber,
            int capacity,
            string location,
            string status)
        {
            var table = await _context.Tables.FindAsync(id);
            if (table == null) return NotFound();

            if (tableNumber <= 0)
            {
                TempData["ErrorMessage"] = "El número de mesa debe ser un entero positivo mayor a cero.";
                return RedirectToAction(nameof(Index), new { restaurantId, tab = "floorplan" });
            }

            var duplicate = await _context.Tables.AnyAsync(t => t.RestaurantId == restaurantId && t.TableNumber == tableNumber && t.Id != id);
            if (duplicate)
            {
                TempData["ErrorMessage"] = $"El número de mesa {tableNumber} ya está en uso por otra mesa de este restaurante.";
                return RedirectToAction(nameof(Index), new { restaurantId, tab = "floorplan" });
            }

            table.TableNumber = tableNumber;
            table.Capacity = capacity > 0 ? capacity : table.Capacity;
            table.Location = string.IsNullOrWhiteSpace(location) ? table.Location : location.Trim();
            table.Status = string.IsNullOrWhiteSpace(status) ? table.Status : status.Trim();

            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = $"Mesa {table.TableNumber} actualizada exitosamente.";
            return RedirectToAction(nameof(Index), new { restaurantId, tab = "floorplan" });
        }

        // POST /Dashboard/DeleteTable
        [HttpPost]
        [Authorize(Roles = "Administrador,Gerente / Encargado")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteTable(int id, int restaurantId)
        {
            var table = await _context.Tables.FindAsync(id);
            if (table == null) return NotFound();

            var num = table.TableNumber;
            _context.Tables.Remove(table);
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = $"Mesa {num} eliminada correctamente.";
            return RedirectToAction(nameof(Index), new { restaurantId, tab = "floorplan" });
        }

        // =====================================================================
        // GESTIÓN DE RESTAURANTES (Solo Administrador)
        // =====================================================================

        // POST /Dashboard/CreateRestaurant
        [HttpPost]
        [Authorize(Roles = "Administrador,Gerente / Encargado")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateRestaurant(
            string name,
            string description,
            string address,
            string phone,
            string email,
            string cuisineType,
            string openingTime,
            string closingTime,
            string? imageUrl,
            double rating,
            string priceRange,
            int totalCapacity)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                TempData["ErrorMessage"] = "El nombre del restaurante es obligatorio.";
                return RedirectToAction(nameof(Index), new { tab = "restaurants" });
            }

            var restaurant = new Restaurant
            {
                Name = name.Trim(),
                Description = description?.Trim() ?? string.Empty,
                Address = address?.Trim() ?? "Santo Domingo, República Dominicana",
                Phone = phone?.Trim() ?? "+1 (809) 000-0000",
                Email = email?.Trim() ?? "info@restaurante.com.do",
                CuisineType = cuisineType?.Trim() ?? "Criolla Contemporánea",
                OpeningTime = string.IsNullOrWhiteSpace(openingTime) ? "12:00" : openingTime.Trim(),
                ClosingTime = string.IsNullOrWhiteSpace(closingTime) ? "23:00" : closingTime.Trim(),
                ImageUrl = string.IsNullOrWhiteSpace(imageUrl) ? "https://images.unsplash.com/photo-1517248135467-4c7edcad34c4?w=800&q=80" : imageUrl.Trim(),
                Rating = rating > 0 ? rating : 4.8,
                PriceRange = string.IsNullOrWhiteSpace(priceRange) ? "$$$" : priceRange.Trim(),
                TotalCapacity = totalCapacity > 0 ? totalCapacity : 50
            };

            _context.Restaurants.Add(restaurant);
            await _context.SaveChangesAsync();

            var starterTables = new List<RestaurantTable>
            {
                new() { RestaurantId = restaurant.Id, TableNumber = 1, Capacity = 2, Location = "Principal", Status = "Disponible" },
                new() { RestaurantId = restaurant.Id, TableNumber = 2, Capacity = 4, Location = "Principal", Status = "Disponible" },
                new() { RestaurantId = restaurant.Id, TableNumber = 3, Capacity = 6, Location = "Terraza", Status = "Disponible" },
                new() { RestaurantId = restaurant.Id, TableNumber = 4, Capacity = 4, Location = "Terraza", Status = "Disponible" }
            };
            _context.Tables.AddRange(starterTables);
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = $"Restaurante \"{restaurant.Name}\" creado exitosamente.";
            return RedirectToAction(nameof(Index), new { restaurantId = restaurant.Id, tab = "restaurants" });
        }

        // POST /Dashboard/UpdateRestaurant
        [HttpPost]
        [Authorize(Roles = "Administrador")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateRestaurant(
            int id,
            string name,
            string description,
            string address,
            string phone,
            string email,
            string cuisineType,
            string openingTime,
            string closingTime,
            string? imageUrl,
            double rating,
            string priceRange,
            int totalCapacity)
        {
            var restaurant = await _context.Restaurants.FindAsync(id);
            if (restaurant == null) return NotFound();

            if (string.IsNullOrWhiteSpace(name))
            {
                TempData["ErrorMessage"] = "El nombre del restaurante no puede estar vacío.";
                return RedirectToAction(nameof(Index), new { restaurantId = id, tab = "restaurants" });
            }

            restaurant.Name = name.Trim();
            restaurant.Description = description?.Trim() ?? string.Empty;
            restaurant.Address = address?.Trim() ?? restaurant.Address;
            restaurant.Phone = phone?.Trim() ?? restaurant.Phone;
            restaurant.Email = email?.Trim() ?? restaurant.Email;
            restaurant.CuisineType = cuisineType?.Trim() ?? restaurant.CuisineType;
            restaurant.OpeningTime = string.IsNullOrWhiteSpace(openingTime) ? restaurant.OpeningTime : openingTime.Trim();
            restaurant.ClosingTime = string.IsNullOrWhiteSpace(closingTime) ? restaurant.ClosingTime : closingTime.Trim();
            if (!string.IsNullOrWhiteSpace(imageUrl))
                restaurant.ImageUrl = imageUrl.Trim();
            restaurant.Rating = rating > 0 ? rating : restaurant.Rating;
            restaurant.PriceRange = string.IsNullOrWhiteSpace(priceRange) ? restaurant.PriceRange : priceRange.Trim();
            restaurant.TotalCapacity = totalCapacity > 0 ? totalCapacity : restaurant.TotalCapacity;

            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = $"Restaurante \"{restaurant.Name}\" actualizado exitosamente.";
            return RedirectToAction(nameof(Index), new { restaurantId = id, tab = "restaurants" });
        }

        // POST /Dashboard/DeleteRestaurant
        [HttpPost]
        [Authorize(Roles = "Administrador,Gerente / Encargado")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteRestaurant(int id)
        {
            var count = await _context.Restaurants.CountAsync();
            if (count <= 1)
            {
                TempData["ErrorMessage"] = "No es posible eliminar el único restaurante del sistema.";
                return RedirectToAction(nameof(Index), new { restaurantId = id, tab = "restaurants" });
            }

            var restaurant = await _context.Restaurants
                .Include(r => r.Reservations)
                .Include(r => r.Tables)
                .Include(r => r.MenuItems)
                .FirstOrDefaultAsync(r => r.Id == id);

            if (restaurant == null) return NotFound();

            var name = restaurant.Name;

            if (restaurant.Reservations.Any())
            {
                var reservationIds = restaurant.Reservations.Select(res => res.Id).ToList();
                var logs = await _context.Notifications
                    .Where(n => n.ReservationId != null && reservationIds.Contains(n.ReservationId.Value))
                    .ToListAsync();
                _context.Notifications.RemoveRange(logs);
                _context.Reservations.RemoveRange(restaurant.Reservations);
            }

            _context.MenuItems.RemoveRange(restaurant.MenuItems);
            _context.Tables.RemoveRange(restaurant.Tables);
            _context.Restaurants.RemoveRange(restaurant);
            await _context.SaveChangesAsync();

            var fallback = await _context.Restaurants.OrderBy(r => r.Id).FirstOrDefaultAsync();

            TempData["SuccessMessage"] = $"Restaurante \"{name}\" eliminado correctamente.";
            return RedirectToAction(nameof(Index), new { restaurantId = fallback?.Id, tab = "restaurants" });
        }

        // ===========================
        // ENDPOINT API (para Swagger)
        // ===========================

        [HttpGet]
        [Route("api/dashboard/stats")]
        public async Task<IActionResult> ApiGetStats([FromQuery] int? restaurantId)
        {
            var today = DateTime.UtcNow.Date;

            var resQuery = _context.Reservations.AsQueryable();
            var tablesQuery = _context.Tables.AsQueryable();

            if (restaurantId.HasValue)
            {
                resQuery = resQuery.Where(r => r.RestaurantId == restaurantId.Value);
                tablesQuery = tablesQuery.Where(t => t.RestaurantId == restaurantId.Value);
            }

            var todayReservations = await resQuery
                .Where(r => r.ReservationDate.Date == today)
                .ToListAsync();

            var allTables = await tablesQuery.ToListAsync();

            int totalTables = allTables.Count;
            int occupiedTables = allTables.Count(t => t.Status == "Ocupada" || t.Status == "Reservada");
            double occupancyRate = totalTables > 0
                ? Math.Round(((double)occupiedTables / totalTables) * 100, 1)
                : 0.0;

            return Json(new
            {
                TotalReservationsToday = todayReservations.Count,
                ExpectedGuestsToday = todayReservations
                    .Where(r => r.Status == "Aprobada" || r.Status == "Confirmada" || r.Status == "Pendiente")
                    .Sum(r => r.PartySize),
                PendingCount = todayReservations.Count(r => r.Status == "Pendiente"),
                ConfirmedCount = todayReservations.Count(r => r.Status == "Aprobada" || r.Status == "Confirmada"),
                RejectedCount = todayReservations.Count(r => r.Status == "Rechazada"),
                TotalTables = totalTables,
                OccupiedTables = occupiedTables,
                OccupancyRate = occupancyRate
            });
        }
    }
}
