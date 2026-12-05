using System.Text.Json.Serialization;

namespace SistemaReservas.Models
{
    public class MenuCategory
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;

        [JsonIgnore]
        public ICollection<MenuItem> MenuItems { get; set; } = new List<MenuItem>();
    }
}
