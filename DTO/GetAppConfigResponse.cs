using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Code2Deploy_HelperAPI.DTO
{
    public class GetAppConfigResponse
    {
        public List<GetAppConfig> GetAppConfigs {get;set;} = new List<GetAppConfig>();
    }
    public class GetAppConfig
    {
        public int Id {get;set;}
        public string Name {get;set;} = string.Empty;
        public string Path {get;set;} = string.Empty;
    }
}