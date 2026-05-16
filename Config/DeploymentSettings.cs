using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Code2Deploy_HelperAPI.Config
{
    public class DeploymentSettings
    {
        public string BasePath { get; set; } = string.Empty;
        public string TempPath { get; set; } = string.Empty;
    }
}