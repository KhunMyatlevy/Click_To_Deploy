using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Code2Deploy_HelperAPI.Config
{
    public class AppConfig
    {
        public string AppId { get; set; } = string.Empty;
        public string FolderName { get; set; } = string.Empty;
        public string AppPool { get; set; } = string.Empty;
        public string SiteName { get; set; } = string.Empty;
        public string HealthURL {get;set;} = string.Empty;

    }

    public class AppRegistry
    {
        public List<AppConfig> Apps { get; set; } = new List<AppConfig>();
    }
}