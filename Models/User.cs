using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace SistemaReservas.Models
{
    public class User
    {
        public int Id { get; set; }
        public string Email { get; set; } = string.Empty;
        public string PasswordHash { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;

        public int RoleId { get; set; }
        public RoleEntity? RoleEntity { get; set; }

        [NotMapped]
        [JsonIgnore]
        private string _roleFallback = "Administrador";

        [NotMapped]
        public string Role
        {
            get => RoleEntity?.Name ?? _roleFallback;
            set => _roleFallback = value;
        }

        public bool IsActive { get; set; } = true;
        public int FailedLoginAttempts { get; set; } = 0;
        public string? ResetToken { get; set; }
        public DateTime? ResetTokenExpiresAt { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
