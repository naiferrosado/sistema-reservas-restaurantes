using System.Text.Json.Serialization;

namespace SistemaReservas.Models
{
    public class MenuItemTag
    {
        public int MenuItemId { get; set; }

        [JsonIgnore]
        public MenuItem? MenuItem { get; set; }

        public int TagId { get; set; }
        public Tag? Tag { get; set; }
    }
}
