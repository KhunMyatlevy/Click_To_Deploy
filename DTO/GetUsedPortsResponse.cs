using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Code2Deploy_HelperAPI.DTO
{
    public class GetUsedPortsResponse
    {
        public List<GetUsedPortsObject> GetUsedPortsObjects {get;set;} = new List<GetUsedPortsObject>();
    }
    public class GetUsedPortsObject
    {
        public string Port {get;set;} = string.Empty;
        public string Path {get;set;} = string.Empty;
        public string Name {get;set;} = string.Empty;
    }
}