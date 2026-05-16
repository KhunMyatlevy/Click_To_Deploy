using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Code2Deploy_HelperAPI.DTO
{
    public class PublishRequest
    {
        public IFormFile? File { get; set; }
        public string AppId { get; set; } = string.Empty;
    }
    public class RollBackRequest
    {
        public string AppId { get; set; } = string.Empty;
        public string FolderName { get; set; } = string.Empty;
    }
    public class CreateRequest
    {
        public IFormFile? File { get; set; }
        public string AppId { get; set; } = string.Empty;
        public string AppName {get;set;} = string.Empty;
        public string HealthURL { get; set; } = string.Empty;
        public int Port { get; set; }
    }
}