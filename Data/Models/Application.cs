using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Code2Deploy_HelperAPI.Data.Models
{
   [Table("Applications")]
    public class Application
    {
        [Key]
        [StringLength(50)]
        public string AppId { get; set; } = string.Empty;

        [Required]
        [StringLength(100)]
        public string FolderName { get; set; } = string.Empty;

        [Required]
        [StringLength(100)]
        public string AppPool { get; set; } = string.Empty;

        [Required]
        [StringLength(100)]
        public string SiteName { get; set; } = string.Empty;

        [Required]
        [StringLength(500)]
        public string HealthURL { get; set; } = string.Empty;

        [Required]
        public int Port { get; set; }

        [Required]
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public string BaseDirectory {get;set;} = string.Empty;
    }
}