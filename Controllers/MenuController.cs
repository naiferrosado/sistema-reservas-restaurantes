using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SistemaReservas.Data;
using SistemaReservas.DTOs;
using SistemaReservas.Models;

namespace SistemaReservas.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class MenuController : ControllerBase
    {
        private readonly ApplicationDbContext _context;

        public MenuController(ApplicationDbContext context)
        {
            _context = context;
        }

        [HttpGet]
        public async Task<ActionResult<IEnumerable<MenuItem>>> GetMenu([FromQuery] int? restaurantId)
        {
            var query = _context.MenuItems.AsQueryable();

            if (restaurantId.HasValue)
            {
                query = query.Where(m => m.RestaurantId == restaurantId.Value);
            }

            var items = await query
                .Include(m => m.MenuCategory)
                .Include(m => m.MenuItemTags)
                    .ThenInclude(mt => mt.Tag)
                .OrderBy(m => m.MenuCategory!.Name)
                .ThenBy(m => m.Name)
                .ToListAsync();

            return Ok(items);
        }

        private async Task<int> ResolveCategoryIdAsync(string? categoryName)
        {
            var cleanName = string.IsNullOrWhiteSpace(categoryName) ? "Platos Fuertes" : categoryName.Trim();
            var existing = await _context.MenuCategories
                .FirstOrDefaultAsync(c => c.Name.ToLower() == cleanName.ToLower());
            if (existing != null) return existing.Id;

            var created = new MenuCategory { Name = cleanName };
            _context.MenuCategories.Add(created);
            await _context.SaveChangesAsync();
            return created.Id;
        }

        private async Task SyncMenuItemTagsAsync(MenuItem item, string? tagsCsv)
        {
            var existingLinks = await _context.MenuItemTags
                .Where(mt => mt.MenuItemId == item.Id)
                .ToListAsync();
            if (existingLinks.Any())
            {
                _context.MenuItemTags.RemoveRange(existingLinks);
            }

            if (string.IsNullOrWhiteSpace(tagsCsv))
            {
                await _context.SaveChangesAsync();
                return;
            }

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
                    MenuItemId = item.Id,
                    TagId = tag.Id
                });
            }

            await _context.SaveChangesAsync();
        }

        [HttpPost]
        [Authorize(Roles = "Administrador,Gerente / Encargado")]
        public async Task<ActionResult<MenuItem>> CreateItem([FromBody] CreateMenuItemDto dto)
        {
            var restaurant = await _context.Restaurants.FindAsync(dto.RestaurantId);
            if (restaurant == null)
            {
                return BadRequest(new { message = "Restaurante no encontrado" });
            }

            var categoryId = await ResolveCategoryIdAsync(dto.Category);
            var item = new MenuItem
            {
                RestaurantId = dto.RestaurantId,
                Name = dto.Name,
                Description = dto.Description,
                Price = dto.Price,
                CategoryId = categoryId,
                ImageUrl = string.IsNullOrWhiteSpace(dto.ImageUrl) 
                    ? "https://images.unsplash.com/photo-1546069901-ba9599a7e63c?auto=format&fit=crop&w=600&q=80" 
                    : dto.ImageUrl,
                IsAvailable = dto.IsAvailable
            };

            _context.MenuItems.Add(item);
            await _context.SaveChangesAsync();
            await SyncMenuItemTagsAsync(item, dto.Tags);

            return Ok(item);
        }

        [HttpPut("{id}")]
        [Authorize(Roles = "Administrador,Gerente / Encargado")]
        public async Task<IActionResult> UpdateItem(int id, [FromBody] CreateMenuItemDto dto)
        {
            var item = await _context.MenuItems.FindAsync(id);
            if (item == null)
            {
                return NotFound(new { message = "Platillo no encontrado" });
            }

            item.Name = dto.Name;
            item.Description = dto.Description;
            item.Price = dto.Price;
            item.CategoryId = await ResolveCategoryIdAsync(dto.Category);
            item.ImageUrl = dto.ImageUrl;
            item.IsAvailable = dto.IsAvailable;

            await _context.SaveChangesAsync();
            await SyncMenuItemTagsAsync(item, dto.Tags);
            return Ok(item);
        }

        [HttpDelete("{id}")]
        [Authorize(Roles = "Administrador,Gerente / Encargado")]
        public async Task<IActionResult> DeleteItem(int id)
        {
            var item = await _context.MenuItems.FindAsync(id);
            if (item == null)
            {
                return NotFound(new { message = "Platillo no encontrado" });
            }

            _context.MenuItems.Remove(item);
            await _context.SaveChangesAsync();

            return NoContent();
        }
    }
}
