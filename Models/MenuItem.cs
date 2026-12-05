using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace SistemaReservas.Models
{
    public class MenuItem
    {
        public int Id { get; set; }
        public int RestaurantId { get; set; }
        
        [JsonIgnore]
        public Restaurant? Restaurant { get; set; }

        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public decimal Price { get; set; }

        public int CategoryId { get; set; }
        public MenuCategory? MenuCategory { get; set; }

        [NotMapped]
        private string _categoryFallback = "Platos Fuertes";

        [NotMapped]
        public string Category
        {
            get => MenuCategory?.Name ?? _categoryFallback;
            set => _categoryFallback = value;
        }

        public string ImageUrl { get; set; } = string.Empty;
        public bool IsAvailable { get; set; } = true;

        public ICollection<MenuItemTag> MenuItemTags { get; set; } = new List<MenuItemTag>();

        [NotMapped]
        private string _tagsFallback = string.Empty;

        [NotMapped]
        public string Tags
        {
            get => MenuItemTags.Any()
                ? string.Join(", ", MenuItemTags.Where(mt => mt.Tag != null).Select(mt => mt.Tag!.Name))
                : _tagsFallback;
            set => _tagsFallback = value;
        }
    }
}
