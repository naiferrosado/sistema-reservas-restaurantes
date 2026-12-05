using System.Text.Json.Serialization;

namespace SistemaReservas.Models
{
    public class Tag
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;

        [JsonIgnore]
        public ICollection<MenuItemTag> MenuItemTags { get; set; } = new List<MenuItemTag>();
    }
}
