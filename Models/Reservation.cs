using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace SistemaReservas.Models
{
    public class Reservation
    {
        public int Id { get; set; }
        public string ReservationCode { get; set; } = string.Empty; // e.g. RES-2026-X102

        public int RestaurantId { get; set; }
        public Restaurant? Restaurant { get; set; }

        public int? TableId { get; set; }
        public RestaurantTable? Table { get; set; }

        public int CustomerId { get; set; }
        public Customer? Customer { get; set; }

        [NotMapped]
        private string _customerNameFallback = string.Empty;
        [NotMapped]
        private string _customerEmailFallback = string.Empty;
        [NotMapped]
        private string _customerPhoneFallback = string.Empty;

        [NotMapped]
        public string CustomerName
        {
            get => Customer?.FullName ?? _customerNameFallback;
            set => _customerNameFallback = value;
        }

        [NotMapped]
        public string CustomerEmail
        {
            get => Customer?.Email ?? _customerEmailFallback;
            set => _customerEmailFallback = value;
        }

        [NotMapped]
        public string CustomerPhone
        {
            get => Customer?.Phone ?? _customerPhoneFallback;
            set => _customerPhoneFallback = value;
        }

        public DateTime ReservationDate { get; set; }
        public string ReservationTime { get; set; } = string.Empty; // e.g. "19:30"
        public int PartySize { get; set; }

        public string? SpecialRequests { get; set; }
        public string Status { get; set; } = "Pendiente"; // Pendiente, Confirmada, Rechazada, Cancelada, Completada
        public string? AdminNotes { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAt { get; set; }
    }
}
