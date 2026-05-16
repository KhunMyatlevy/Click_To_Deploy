using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Code2Deploy_HelperAPI.DTO
{
    public class DeploymentHistoryResponse
    {
        public string AppId { get; set; } = string.Empty;
        public List<DeploymentVersion> Versions { get; set; } = new List<DeploymentVersion>();
    }

    public class DeploymentVersion
    {
        public string FolderName { get; set; } = string.Empty;
        public DateTime DeploymentDate { get; set; }
        public bool CurrentDeployOrNot {get;set;}
    }
}