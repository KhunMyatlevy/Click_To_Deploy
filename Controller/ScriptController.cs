using Microsoft.AspNetCore.Mvc;
using System.Diagnostics;
using Microsoft.Web.Administration;
using Code2Deploy_HelperAPI.DTO;
using Code2Deploy_HelperAPI.Config;
using Microsoft.Extensions.Options;
using Code2Deploy_HelperAPI.Data;
using Code2Deploy_HelperAPI.Data.Models;

namespace Code2Deploy_HelperAPI.Controllers
{
    [ApiController]
    [Route("[controller]")]
    public class ScriptController : ControllerBase
    {
        private readonly DeploymentSettings _settings;
        private readonly AppDbContext _context;
        public ScriptController(IOptions<DeploymentSettings> options, AppDbContext context)
        {
            _settings = options.Value;
            _context = context;
        }

        [HttpGet("HelloWorld")]
        public IActionResult Hello()
        {
            return Ok("Path issue modified");
        }

        [HttpPost("run")]
        public IActionResult RunScript()
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-ExecutionPolicy Bypass -File \"C:\\Script\\TestScript.ps1\"",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using var process = Process.Start(psi);
                string output = process.StandardOutput.ReadToEnd();
                string errors = process.StandardError.ReadToEnd();
                process.WaitForExit();

                if (process.ExitCode == 0)
                {
                    return Ok(new { success = true, output });
                }
                else
                {
                    return BadRequest(new { success = false, errors });
                }
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { success = false, error = ex.Message });
            }
        }

        // GET: /Script/ports
        [HttpGet("ports")]
        public IActionResult GetUsedPorts()
        {
            try
            {
                var response = new GetUsedPortsResponse();

                // Open IIS Server Manager
                using var serverManager = new ServerManager();

                foreach (var site in serverManager.Sites)
                {
                    foreach (var binding in site.Bindings)
                    {
                        if (binding.Protocol.Equals("http", StringComparison.OrdinalIgnoreCase))
                        {
                            // bindingInformation format: "IP:Port:HostName"
                            var parts = binding.BindingInformation.Split(':');
                            if (parts.Length >= 2 && int.TryParse(parts[1], out int port))
                            {
                                response.GetUsedPortsObjects.Add(new GetUsedPortsObject
                                {
                                    Port = parts[1],
                                    Path = site.Applications["/"].VirtualDirectories["/"].PhysicalPath,
                                    Name = site.Name
                                });
                            }
                        }
                    }
                }

                return Ok(response);
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"Error retrieving IIS ports: {ex.Message}");
            }
        }

        [HttpGet("app-configs")]
        public IActionResult GetAppConfigs()
        {
            try
            {
                var filePath = @"C:\Data\AppConfig\config.json";

                // Check if file exists
                if (!System.IO.File.Exists(filePath))
                {
                    return NotFound($"Config file not found at {filePath}");
                }

                // Read JSON content
                var json = System.IO.File.ReadAllText(filePath);

                // Deserialize into List<GetAppConfig>
                var configs = System.Text.Json.JsonSerializer.Deserialize<List<GetAppConfig>>(
                    json,
                    new System.Text.Json.JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    }
                );

                if (configs == null || !configs.Any())
                {
                    return BadRequest("Config file is empty or invalid.");
                }

                // Prepare response
                var response = new GetAppConfigResponse
                {
                    GetAppConfigs = configs
                };

                return Ok(response);
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"Error reading config file: {ex.Message}");
            }
        }

        [HttpGet("test-config")]
        public IActionResult TestConfig()
        {
            return Ok(_settings);
        }
        
        [HttpPost("publish")]    
        public async Task<IActionResult> Publish([FromForm] PublishRequest request)
        {
            Console.WriteLine("[TRACE 00] Publish endpoint hit.");

            if (request.File == null || request.File.Length == 0)
            {
                Console.WriteLine("[TRACE 01] Rejection: No file uploaded.");
                return BadRequest("No file uploaded");
            }

            Console.WriteLine($"[TRACE 02] Target App ID: '{request.AppId}'. Loading configurations...");
            var app = _context.Applications.Where(x => x.AppId == request.AppId).FirstOrDefault();

            if (app == null)
            {
                Console.WriteLine($"[TRACE 03] Rejection: Invalid AppId '{request.AppId}'");
                return BadRequest("Invalid AppId");
            }

            // 1. CAPTURE THE BACKUP PATH
            Console.WriteLine("[TRACE 04] Invoking GetActiveDeploymentPath to capture historical rollback target...");
            string previousWorkingPath = GetActiveDeploymentPath(request.AppId);
            Console.WriteLine($"[TRACE 05] Captured previous path: '{previousWorkingPath}'");

            try
            {
                // 2. Extract zip
                Console.WriteLine($"[TRACE 06] Starting file extraction for zip payload size: {request.File.Length} bytes...");
                var resultPath = ExtractZipAndReturnPath(request.File);
                Console.WriteLine($"[TRACE 07] File extraction completed successfully. Temp path: '{resultPath}'");
                
                // 3. Stop App Pool
                Console.WriteLine($"[TRACE 08] Attempting to STOP IIS App Pool: '{app.AppPool}'...");
                StopAppPoolWithRetry(app.AppPool); // 👈 Updated to robust retry wrapper
                Console.WriteLine($"[TRACE 09] IIS App Pool '{app.AppPool}' successfully stopped.");

                // 4. Move to timestamped folder
                Console.WriteLine($"[TRACE 10] Moving staging directory contents to target application folder matching pattern: '{app.FolderName}_*'...");
                var finalPath = RenameDeploymentFolder(resultPath, app.FolderName, app.AppId);
                Console.WriteLine($"[TRACE 11] Folder mapping complete. Physical destination target: '{finalPath}'");

                // 5. SWITCH IIS PHYSICAL PATH
                Console.WriteLine($"[TRACE 12] Interrogating ServerManager to switch IIS Site '{app.SiteName}' physical path to: '{finalPath}'...");
                UpdateIISSitePath(app.SiteName, finalPath);
                Console.WriteLine("[TRACE 13] ServerManager committed configuration updates successfully.");

                // ☕ COOLDOWN: Give WAS 1.5 seconds to flush configuration file locks to disk
                Console.WriteLine("[TRACE 13.5] Pausing 1500ms to allow IIS configuration changes to settle...");
                await Task.Delay(1500);

                // 6. Start App Pool
                Console.WriteLine($"[TRACE 14] Attempting to START IIS App Pool: '{app.AppPool}'...");
                StartAppPoolWithRetry(app.AppPool); // 👈 Updated to robust retry wrapper
                Console.WriteLine($"[TRACE 15] IIS App Pool '{app.AppPool}' signaled up successfully.");

                // 7. CANARY HEALTH CHECK
                Console.WriteLine($"[TRACE 16] Triggering asynchronous outbound HTTP task loop to target health link: '{app.HealthURL}'...");
                bool isHealthy = await IsApplicationHealthyAsync(app.HealthURL);
                Console.WriteLine($"[TRACE 17] Health check probe response evaluated. Result state isHealthy = {isHealthy}");

                if (!isHealthy)
                {
                    throw new Exception("The new deployment failed health check validation checks (Non-200 Status or Timeout).");
                }

                Console.WriteLine("[TRACE 18] Deployment sequence completely validated. Sending 200 OK back to runner.");
                return Ok(new
                {
                    message = "Deployment successful and verified healthy!",
                    appId = request.AppId,
                    path = finalPath
                });
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ALERT / CRITICAL TRACE] Deployment caught runtime error: {ex.Message}. Initiating isolated safety rollback routine...");

                if (!string.IsNullOrEmpty(previousWorkingPath) && Directory.Exists(previousWorkingPath))
                {
                    // ROLLBACK STEP 1: Try to stop the app pool safely
                    try
                    {
                        Console.WriteLine($"[ROLLBACK STEP 1] Attempting to stop App Pool: '{app.AppPool}'...");
                        StopAppPoolWithRetry(app.AppPool);
                        Console.WriteLine("[ROLLBACK STEP 1 SUCCESS] App Pool stopped.");
                    }
                    catch (Exception poolStopEx)
                    {
                        Console.WriteLine($"[ROLLBACK WARNING] Could not stop App Pool gracefully: {poolStopEx.Message}. Forcing path switch anyway.");
                    }

                    // ROLLBACK STEP 2: Force the physical folder change.
                    try
                    {
                        Console.WriteLine($"[ROLLBACK STEP 2] Reverting IIS Site '{app.SiteName}' physical path back to: '{previousWorkingPath}'...");
                        UpdateIISSitePath(app.SiteName, previousWorkingPath);
                        Console.WriteLine("[ROLLBACK STEP 2 SUCCESS] Physical IIS path successfully pointed back to the working version.");
                    }
                    catch (Exception pathEx)
                    {
                        Console.WriteLine($"[ROLLBACK CRITICAL FAILURE] Failed to revert IIS physical path update! {pathEx.Message}");
                    }

                    // ROLLBACK STEP 3: Wait window, then try restarting the pool with retry logic
                    try
                    {
                        Console.WriteLine("[ROLLBACK STEP 3] Waiting 2 seconds for IIS message queue cooldown...");
                        await Task.Delay(2000);

                        Console.WriteLine($"[ROLLBACK STEP 3] Attempting to restart App Pool: '{app.AppPool}'...");
                        StartAppPoolWithRetry(app.AppPool);
                        Console.WriteLine($"[ROLLBACK SUCCESS] Application state safely restored to historical version: {previousWorkingPath}");
                    }
                    catch (Exception poolStartEx)
                    {
                        Console.WriteLine($"[ROLLBACK WARNING] Folder path was reverted, but the App Pool failed to start: {poolStartEx.Message}");
                    }
                }
                else
                {
                    Console.WriteLine("[ROLLBACK SKIPPED] No structural backup path was mapped, or the directory was scrubbed off the disk.");
                }

                return BadRequest(new
                {
                    message = $"Deployment failed: {ex.Message}. The system attempted an automated fallback.",
                    stackTrace = ex.StackTrace,
                    inner = ex.InnerException?.Message
                });
            }
        }

        [HttpPost("create")]
        public async Task<IActionResult> Create([FromForm] CreateRequest request)
        {
            Console.WriteLine($"[TRACE] Create endpoint hit for AppId: '{request.AppId}', AppName: '{request.AppName}'");
            
            var isPortUsed = IsPortInUseByIIS(request.Port);
            if (isPortUsed)
            {
                return BadRequest("Port is already in use by another IIS instance.");
            }
            
            // 1. Basic Request Validation
            if (string.IsNullOrWhiteSpace(request.AppId) || string.IsNullOrWhiteSpace(request.AppName))
            {
                return BadRequest("AppId and AppName are required fields.");
            }
            if (request.File == null)
            {
                return BadRequest("File cannot be null.");
            }

            try
            {
                // 2. Safety Check: Ensure this AppId doesn't already exist in your SQL Server database
                bool appExists = _context.Applications.Any(x => x.AppId == request.AppId);
                if (appExists)
                {
                    Console.WriteLine($"[REJECTION] AppId '{request.AppId}' already exists in the system.");
                    return BadRequest($"An application configuration with AppId '{request.AppId}' already exists.");
                }

                // 3. Clean up the AppName to make it safe for IIS and folder paths
                string safeName = request.AppName.Replace(" ", "").Trim();

                // 4. INFRASTRUCTURE STEP A: Unpack the deployment zip package to target nested path layout
                // Generates: D:\Deployments\TarBerAPI\TarBerAPI_20260516_170000
                string physicalPath = MovePublishToTargetLayout(request.File, safeName);

                // 5. INFRASTRUCTURE STEP B: Dynamically spin up the host Application Pool and Web Site in IIS
                CreateIISInstance(safeName, request.Port, physicalPath);
                var baseDirectory = Path.Combine(_settings.BasePath, request.AppName);
                // 6. METADATA STEP: Map the request parameters to your EF Core Application entity
                var newAppConfig = new Code2Deploy_HelperAPI.Data.Models.Application
                {
                    AppId = request.AppId,
                    FolderName = safeName,      
                    AppPool = safeName,         
                    SiteName = safeName,        
                    HealthURL = request.HealthURL,
                    Port = request.Port,
                    CreatedAt = DateTime.Now,
                    BaseDirectory = baseDirectory 
                };

                // 7. Stage the entity record and commit changes to the SQL Server database
                _context.Applications.Add(newAppConfig);
                await _context.SaveChangesAsync();

                Console.WriteLine($"[SUCCESS] Infrastructure created and metadata tracked for AppId: '{request.AppId}'");
                
                return Ok(new
                {
                    message = "Application infrastructure provisioned and registered successfully!",
                    physicalPath = physicalPath,
                    data = newAppConfig
                });
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[CRITICAL ERROR] Failed during infrastructure provisioning pipeline: {ex.Message}");
                return StatusCode(500, $"Internal server error during provisioning workflow: {ex.Message}");
            }
        }

        [HttpPost("rollback")]
        public IActionResult Rollback([FromBody] RollBackRequest request)
        {
            Console.WriteLine($"Rollback requested for AppId: {request.AppId} to target folder: {request.FolderName}");

            // 1. Basic validation
            if (string.IsNullOrWhiteSpace(request.AppId) || string.IsNullOrWhiteSpace(request.FolderName))
            {
                return BadRequest("AppId and FolderName are required.");
            }

            // 2. Find matching app configuration
            var app = _context.Applications.Where(x => x.AppId == request.AppId).FirstOrDefault();

            if (app == null)
            {
                return BadRequest("Invalid AppId");
            }

            // 3. Security & Integrity Check: Ensure the target folder actually exists on disk
            var basePath = _settings.BasePath; // e.g., D:\Deployments
            string targetPhysicalPath = Path.Combine(basePath, request.FolderName);

            if (!Directory.Exists(targetPhysicalPath))
            {
                return NotFound($"The target rollback directory does not exist on the server: {request.FolderName}");
            }

            // 4. Security Check: Prevent directory traversal attacks (ensure folder belongs to this app)
            if (!request.FolderName.StartsWith($"{app.FolderName}_"))
            {
                return BadRequest("Target folder name does not match the chosen application ID prefix.");
            }

            try
            {
                // 5. Stop the Application Pool to drop active locks and cleanly stop the current app instance
                StopAppPool(app.AppPool);

                // 6. SWAP THE IIS PHYSICAL PATH configuration back to the older version
                UpdateIISSitePath(app.SiteName, targetPhysicalPath);

                // 7. Start everything back up on the historical version
                StartAppPool(app.AppPool);

                return Ok(new
                {
                    message = "Rollback executed successfully",
                    appId = request.AppId,
                    activeFolder = request.FolderName,
                    activePath = targetPhysicalPath
                });
            }
            catch (Exception ex)
            {
                // Safety step: If things fail midway, attempting to guarantee the App Pool restarts 
                // prevents a prolonged system blackout.
                try { StartAppPool(app.AppPool); } catch { /* Log failure silently */ }

                return BadRequest(new
                {
                    message = $"Rollback failed: {ex.Message}",
                    stackTrace = ex.StackTrace,
                    inner = ex.InnerException?.Message
                });
            }
        }

        // [HttpGet("apps")]
        // public IActionResult GetApps()
        // {
        //     try
        //     {
        //         var data = _context;
        //         return Ok(data);
        //     }
        //     catch (Exception ex)
        //     {
        //         WriteLog(ex);

        //         return StatusCode(500, "Error occurred (check log file)");
        //     }
        // }

        

        [HttpGet("history/{appId}")]
        public IActionResult GetDeploymentHistory(string appId)
        {
            Console.WriteLine($"[TRACE] Fetching history logs for AppId: '{appId}'");

            // 1. Fetch metadata configuration context out of SQL Database
            var app = _context.Applications.FirstOrDefault(x => x.AppId == appId);
            if (app == null)
            {
                return BadRequest("Invalid AppId");
            }

            // 2. DYNAMIC LOOKUP PATH MAPPING
            // Instead of looking in D:\Deployments, look inside D:\Deployments\KhunNawAPI
            var appDirectoryPath = app.BaseDirectory;

            if (!Directory.Exists(appDirectoryPath))
            {
                // If the database entry exists but the user hasn't uploaded a zip yet,
                // return an empty version list instead of crashing.
                return Ok(new DeploymentHistoryResponse { AppId = appId });
            }

            try
            {
                // 3. Fetch the CURRENT ACTIVE physical path mapping from IIS metabase
                string currentActiveIISPath = string.Empty;
                using (ServerManager serverManager = new ServerManager())
                {
                    var site = serverManager.Sites[app.SiteName];
                    if (site != null)
                    {
                        var rootApp = site.Applications["/"];
                        var rootVDir = rootApp?.VirtualDirectories["/"];
                        if (rootVDir != null)
                        {
                            currentActiveIISPath = rootVDir.PhysicalPath;
                        }
                    }
                }

                // 4. Scan the application's root subdirectory context
                var appFolderInfo = new DirectoryInfo(appDirectoryPath);
                
                // Scan for your specific timestamp format, matching: "KhunNawAPI_*"
                var directories = appFolderInfo.GetDirectories($"{app.FolderName}_*").ToList();

                var response = new DeploymentHistoryResponse
                {
                    AppId = appId
                };

                // 5. Parse, flag and assemble version objects
                foreach (var dir in directories)
                {
                    var version = new DeploymentVersion
                    {
                        FolderName = dir.Name, // Returns e.g. "KhunNawAPI_20260516_172450"
                        DeploymentDate = dir.LastWriteTime,
                        
                        // Compares full path matching logic safely (handles trailing slash edge cases cleanly)
                        CurrentDeployOrNot = dir.FullName.TrimEnd(Path.DirectorySeparatorChar)
                            .Equals(currentActiveIISPath.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)
                    };

                    response.Versions.Add(version);
                }

                // 6. Sort chronological history so index [0] is ALWAYS the newest folder on disk
                response.Versions = response.Versions.OrderByDescending(v => v.DeploymentDate).ToList();

                return Ok(response);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ERROR] Failed compiling deployment trace details: {ex.Message}");
                return StatusCode(500, new { message = $"Failed to read deployment history: {ex.Message}" });
            }
        }
        private string ExtractZipAndReturnPath(IFormFile file)
        {
            if (file == null || file.Length == 0)
                throw new Exception("No file uploaded");

            // Fixed paths (same as your code)
            var deployBasePath = @"D:\Deployments";
            var tempPath = Path.Combine(deployBasePath, "temp_zip");
            var extractPath = Path.Combine(deployBasePath, "temp_extract");

            // Cleanup old temp folders
            if (Directory.Exists(tempPath))
                Directory.Delete(tempPath, true);

            if (Directory.Exists(extractPath))
                Directory.Delete(extractPath, true);

            Directory.CreateDirectory(tempPath);
            Directory.CreateDirectory(extractPath);

            // 1. Save zip
            var zipPath = Path.Combine(tempPath, file.FileName);

            using (var stream = new FileStream(zipPath, FileMode.Create))
            {
                file.CopyTo(stream); // keep sync (same behavior as your code)
            }

            // 2. Extract zip
            ZipFile.ExtractToDirectory(zipPath, extractPath);

            // 3. Find "publish" folder
            var publishFolder = Directory.GetDirectories(extractPath)
                .FirstOrDefault(d => Path.GetFileName(d) == "publish");

            if (publishFolder == null)
                throw new Exception("No 'publish' folder found in zip");

            // 4. Destination path
            var finalPath = Path.Combine(deployBasePath, "publish");

            // Clean destination if exists
            if (Directory.Exists(finalPath))
                Directory.Delete(finalPath, true);

            Directory.CreateDirectory(finalPath);

            // 5. Copy files
            foreach (var filePath in Directory.GetFiles(publishFolder, "*", SearchOption.AllDirectories))
            {
                var relativePath = Path.GetRelativePath(publishFolder, filePath);
                var destFile = Path.Combine(finalPath, relativePath);

                Directory.CreateDirectory(Path.GetDirectoryName(destFile)!);
                System.IO.File.Copy(filePath, destFile, true);
            }

            // 6. Cleanup temp
            Directory.Delete(tempPath, true);
            Directory.Delete(extractPath, true);

            // ✅ return final path
            return finalPath;
        }

        private string RenameDeploymentFolder(string sourcePath, string appFolderName, string appId)
        {
            var deployBasePath = _settings.BasePath; // e.g., D:\Deployments

            // 1. Generate a unique folder name using the current timestamp (Format: YYYYMMDD_HHMMSS)
            string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss"); 
            string timestampedFolderName = $"{appFolderName}_{timestamp}"; // e.g., KhunMyatAPI_20260516_170244
            
            // DYNAMIC TARGET PATH LAYOUT:
            // First, combine BasePath and AppFolderName -> D:\Deployments\KhunMyatAPI
            string parentAppFolder = Path.Combine(deployBasePath, appFolderName);
            
            // Next, combine parent folder with the timestamped folder -> D:\Deployments\KhunMyatAPI\KhunMyatAPI_20260516_170244
            string finalDeploymentPath = Path.Combine(parentAppFolder, timestampedFolderName);

            // Ensure the parent application folder exists before moving files into it
            Directory.CreateDirectory(parentAppFolder);

            // 2. Move your newly extracted files directly into this new timestamped version folder
            if (Directory.Exists(sourcePath))
            {
                Directory.Move(sourcePath, finalDeploymentPath);
                Console.WriteLine($"Successfully deployed new version to: {finalDeploymentPath}");
            }
            else
            {
                throw new DirectoryNotFoundException($"Source path not found: {sourcePath}");
            }

            // 3. Keep your directory clean: Pass parentAppFolder so it checks inside the correct directory context
            EnforceRetentionPolicy(parentAppFolder, appFolderName, maxBackupsToKeep: 5, appId);

            // Return the new structured path
            return finalDeploymentPath; 
        }
        private void EnforceRetentionPolicy(string basePath, string appFolderName, int maxBackupsToKeep, string appId)
        {
            try
            {
                // 1. Fetch the exact live path currently configured in IIS
                string currentlyActivePath = GetActiveDeploymentPath(appId);
                Console.WriteLine($"[RETENTION] Actively running production path to protect: '{currentlyActivePath}'");

                var directoryInfo = new DirectoryInfo(basePath);
                
                // 2. Find all historical folders belonging to this app (e.g., "TarBerAPI_*")
                // Sorted by Name descending so newest timestamps come first
                var historicalFolders = directoryInfo.GetDirectories($"{appFolderName}_*")
                    .OrderByDescending(d => d.Name) 
                    .ToList();

                // 3. UPTIME GUARD RAIL: Explicitly filter out the folder IIS is currently running,
                // THEN skip the allowed maximum backups we want to keep.
                var foldersEligibleForDeletion = historicalFolders
                    .Where(d => !d.FullName.Equals(currentlyActivePath, StringComparison.OrdinalIgnoreCase))
                    .Skip(maxBackupsToKeep);

                foreach (var oldFolder in foldersEligibleForDeletion)
                {
                    try
                    {
                        // Double safety check right before hard deletion
                        if (oldFolder.FullName.Equals(currentlyActivePath, StringComparison.OrdinalIgnoreCase))
                        {
                            Console.WriteLine($"[RETENTION CRITICAL ABORT] Blocked attempt to delete live running folder: {oldFolder.Name}");
                            continue;
                        }

                        oldFolder.Delete(true); // 'true' recursively deletes files inside
                        Console.WriteLine($"[RETENTION SUCCESS] Purged old historical deployment: {oldFolder.Name}");
                    }
                    catch (IOException ioEx)
                    {
                        // If an application file is locked inside an old deployment, log it but keep cleaning others
                        Console.WriteLine($"[RETENTION WARNING] Could not delete folder {oldFolder.Name} because a file is locked: {ioEx.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                // Log the exception but don't crash a successful deployment over a cleanup glitch
                Console.WriteLine($"[RETENTION ERROR] Failed to clean up old deployment versions: {ex.Message}");
            }
        }
        private void StartAppPool(string appPoolName)
        {
            using (var serverManager = new Microsoft.Web.Administration.ServerManager())
            {
                var appPool = serverManager.ApplicationPools[appPoolName];

                if (appPool == null)
                    throw new Exception($"AppPool '{appPoolName}' not found");

                if (appPool.State != ObjectState.Started)
                {
                    appPool.Start();
                }
            }
        }

        private void StopAppPool(string appPoolName)
        {
            using (var serverManager = new Microsoft.Web.Administration.ServerManager())
            {
                var appPool = serverManager.ApplicationPools[appPoolName];

                if (appPool == null)
                    throw new Exception($"AppPool '{appPoolName}' not found");

                if (appPool.State != ObjectState.Stopped)
                {
                    appPool.Stop();
                }
            }
        }

        private void WriteLog(Exception ex)
        {
            try
            {
                var basePath = AppContext.BaseDirectory;
                var logPath = Path.Combine(basePath, "log");

                if (!Directory.Exists(logPath))
                    Directory.CreateDirectory(logPath);

                var filePath = Path.Combine(logPath, "error.log");

                var text =
                    "============================\n" +
                    $"Time: {DateTime.Now}\n" +
                    $"Message: {ex.Message}\n" +
                    $"StackTrace:\n{ex.StackTrace}\n\n";

                System.IO.File.AppendAllText(filePath, text);
            }
            catch
            {
                // do nothing (never break API because logging failed)
            }
        }
        // private AppRegistry LoadApps()
        // {
        //     var response = new AppRegistry();
        //     var data = _context.Applications.ToList();
            
        //     // var path = Path.Combine(AppContext.BaseDirectory, "Config", "apps.json");

        //     // var json = System.IO.File.ReadAllText(path);

        //     // var options = new JsonSerializerOptions
        //     // {
        //     //     PropertyNameCaseInsensitive = true
        //     // };

        //     // return JsonSerializer.Deserialize<AppRegistry>(json, options);
        // }

        private void UpdateIISSitePath(string siteName, string newPhysicalPath)
        {
            using (ServerManager serverManager = new ServerManager())
            {
                // Find the targeted website in IIS
                var site = serverManager.Sites[siteName];
                if (site == null)
                {
                    throw new Exception($"IIS Site '{siteName}' not found. Cannot update physical path.");
                }

                // Target the root application ("/") and root virtual directory ("/")
                var rootApplication = site.Applications["/"];
                var rootVirtualDirectory = rootApplication.VirtualDirectories["/"];

                // Update the physical path config to point to the new timestamp directory
                rootVirtualDirectory.PhysicalPath = newPhysicalPath;

                // Commit the changes directly to IIS applicationHost.config
                serverManager.CommitChanges();
                Console.WriteLine($"IIS Site '{siteName}' physical path successfully updated to: {newPhysicalPath}");
            }
        }

        private async Task<bool> IsApplicationHealthyAsync(string healthUrl)
        {
            using (var client = new HttpClient())
            {
                // 1. Set a reasonable timeout so your deployment script doesn't freeze 
                // if the application hangs during startup.
                client.Timeout = TimeSpan.FromSeconds(10);

                try
                {
                    Console.WriteLine($"Initiating health probe request to: {healthUrl}");

                    // 2. We create an explicit HttpRequestMessage
                    var request = new HttpRequestMessage(HttpMethod.Get, healthUrl);
                    
                    // 3. Send the request. SendAsync does NOT throw an exception on 400/500 codes.
                    using (var response = await client.SendAsync(request))
                    {
                        Console.WriteLine($"Health probe completed. HTTP Status Code: {(int)response.StatusCode} ({response.StatusCode})");

                        // 4. Check if it returned a success status (200-299)
                        if (response.IsSuccessStatusCode)
                        {
                            return true;
                        }
                        
                        // Explicitly logs bad responses like 400, 401, 500
                        Console.WriteLine($"Warning: Health check rejected target application state as unhealthy.");
                        return false;
                    }
                }
                catch (HttpRequestException httpEx)
                {
                    // Catches network connection drops or if IIS completely rejects the connection
                    Console.WriteLine($"Health check failed to establish a connection: {httpEx.Message}");
                    return false;
                }
                catch (TaskCanceledException timeEx)
                {
                    // Catches situations where the app is stuck in an infinite bootloop or thread deadlocks
                    Console.WriteLine($"Health check failed: Application timed out responding within 10 seconds.");
                    return false;
                }
                catch (Exception ex)
                {
                    // Catch-all for unexpected infrastructure anomalies
                    Console.WriteLine($"Unexpected health check validation anomaly: {ex.Message}");
                    return false;
                }
            }
        }

        private string GetActiveDeploymentPath(string appId)
        {
            // 1. Find matching app config to get the registered IIS SiteName
            var app = _context.Applications.Where(x => x.AppId == appId).FirstOrDefault();
            
            if (app == null)
            {
                Console.WriteLine($"Error: AppId '{appId}' not found in configuration.");
                return string.Empty;
            }

            try
            {
                // 2. Open up the IIS Server Configurations
                using (ServerManager serverManager = new ServerManager())
                {
                    var site = serverManager.Sites[app.SiteName];
                    if (site == null)
                    {
                        Console.WriteLine($"Warning: IIS Site '{app.SiteName}' was not found on this server.");
                        return string.Empty;
                    }

                    // 3. Drill down into the root Application and Virtual Directory mappings
                    var rootApp = site.Applications["/"];
                    var rootVDir = rootApp?.VirtualDirectories["/"];

                    if (rootVDir != null && !string.IsNullOrWhiteSpace(rootVDir.PhysicalPath))
                    {
                        // Returns the absolute path (e.g., "D:\Deployments\TarBerAPI_20260516_130540")
                        return rootVDir.PhysicalPath;
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Exception occurred while pulling active IIS configuration: {ex.Message}");
            }

            return string.Empty;
        }

        private bool IsPortInUseByIIS(int targetPort)
        {
            try
            {
                using var serverManager = new ServerManager();

                // Scan all sites and bindings to see if any match the target port
                return serverManager.Sites.Any(site => 
                    site.Bindings.Any(binding => 
                        binding.Protocol.Equals("http", StringComparison.OrdinalIgnoreCase) &&
                        binding.BindingInformation.Split(':').Length >= 2 &&
                        int.TryParse(binding.BindingInformation.Split(':')[1], out int activePort) &&
                        activePort == targetPort
                    )
                );
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[WARNING] Error checking port usage in IIS: {ex.Message}");
                // Default to true as a safety guard rail so we don't try to assign 
                // a port if the IIS interrogation crashes
                return true; 
            }
        }

        private string MovePublishToTargetLayout(IFormFile file, string appName)
        {
            // 1. Run your original extraction method as-is
            // This extracts the zip file and returns "D:\Deployments\publish"
            string temporaryPublishPath = ExtractZipAndReturnPath(file);

            if (!Directory.Exists(temporaryPublishPath))
            {
                throw new DirectoryNotFoundException($"Expected extracted files at '{temporaryPublishPath}', but directory was not found.");
            }

            // 2. Define your custom target layout paths
            // Base layout: D:\Deployments\TarBerAPI
            string deployBasePath = @"D:\Deployments";
            string parentAppFolder = Path.Combine(deployBasePath, appName);
            
            // Timestamped target: D:\Deployments\TarBerAPI\TarBerAPI_20260516_164530
            string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string finalDeploymentPath = Path.Combine(parentAppFolder, $"{appName}_{timestamp}");

            try
            {
                // 3. Ensure target directory branches exist
                Directory.CreateDirectory(finalDeploymentPath);

                // 4. Move all files from \publish to \AppName\AppName_Timestamp
                foreach (string filePath in Directory.GetFiles(temporaryPublishPath, "*", SearchOption.AllDirectories))
                {
                    // Compute relative subfolder structures inside the publish folder
                    string relativePath = Path.GetRelativePath(temporaryPublishPath, filePath);
                    string destinationFile = Path.Combine(finalDeploymentPath, relativePath);

                    // Ensure nested directories inside the destination exist
                    Directory.CreateDirectory(Path.GetDirectoryName(destinationFile)!);

                    // Move the file natively (Faster than copy + delete)
                    System.IO.File.Move(filePath, destinationFile, overwrite: true);
                }

                Console.WriteLine($"[WORKSPACE ORCHESTRATOR] Relocated artifacts safely to: {finalDeploymentPath}");
                return finalDeploymentPath; 
            }
            finally
            {
                // 5. Hard house-keeping cleanup of the temporary root "\publish" folder
                if (Directory.Exists(temporaryPublishPath))
                {
                    Directory.Delete(temporaryPublishPath, true);
                }
            }
        }

        private void CreateIISInstance(string siteAndPoolName, int port, string physicalPath)
        {
            Console.WriteLine($"[IIS PROVISION] Starting provisioning for Site: '{siteAndPoolName}' on Port: {port}...");

            using var serverManager = new ServerManager();

            // 1. Manage Application Pool
            var appPool = serverManager.ApplicationPools[siteAndPoolName];
            if (appPool == null)
            {
                appPool = serverManager.ApplicationPools.Add(siteAndPoolName);
                
                // CRITICAL FOR .NET CORE / .NET 9: Set to "No Managed Code" 
                // because .NET Core runs out-of-process via the InProcess/OutOfProcess hosting model
                appPool.ManagedRuntimeVersion = ""; 
                appPool.StartMode = StartMode.AlwaysRunning;
                
                Console.WriteLine($"[IIS PROVISION] Application Pool '{siteAndPoolName}' created successfully.");
            }
            else
            {
                Console.WriteLine($"[IIS PROVISION] Application Pool '{siteAndPoolName}' already exists. Reusing it.");
            }

            // 2. Manage Website
            var site = serverManager.Sites[siteAndPoolName];
            if (site != null)
            {
                // Safety Guard: If a site with this name already exists, we should throw an exception 
                // to prevent bad bindings or overriding configurations
                throw new InvalidOperationException($"An IIS Website named '{siteAndPoolName}' already exists on this server.");
            }

            // Binding format details -> *:PORT: maps to all unassigned IP addresses (standard for http://localhost:port)
            string bindingInformation = $"*:{port}:";
            
            // Add the site using the resolved timestamped folder path
            site = serverManager.Sites.Add(siteAndPoolName, "http", bindingInformation, physicalPath);
            
            // 3. Associate the site with its dedicated Application Pool
            site.Applications["/"].ApplicationPoolName = siteAndPoolName;
            site.ServerAutoStart = true;

            // 4. Commit changes permanently to the IIS host configuration file (applicationHost.config)
            serverManager.CommitChanges();
            
            Console.WriteLine($"[IIS PROVISION SUCCESS] Website '{siteAndPoolName}' is now active at {physicalPath} via port {port}.");
        }

        private void StartAppPoolWithRetry(string appPoolName)
        {
            int maxRetries = 3;
            int delayMs = 1000;

            for (int i = 1; i <= maxRetries; i++)
            {
                try
                {
                    // Call your existing StartAppPool core logic method here
                    StartAppPool(appPoolName); 
                    return; // Success! Exit method.
                }
                catch (Exception ex) when (ex.Message.Contains("0x80070425") || ex.Message.Contains("accept control messages"))
                {
                    Console.WriteLine($"[IIS RETRY] App Pool Start busy (Attempt {i}/{maxRetries}). Retrying in {delayMs}ms...");
                    if (i == maxRetries) throw; // Re-throw if it's the final attempt
                    System.Threading.Thread.Sleep(delayMs);
                    delayMs += 1000; // Exponential backup delay increments
                }
            }
        }

        private void StopAppPoolWithRetry(string appPoolName)
        {
            int maxRetries = 3;
            int delayMs = 1000;

            for (int i = 1; i <= maxRetries; i++)
            {
                try
                {
                    // Call your existing StopAppPool core logic method here
                    StopAppPool(appPoolName);
                    return; // Success!
                }
                catch (Exception ex) when (ex.Message.Contains("0x80070425") || ex.Message.Contains("accept control messages"))
                {
                    Console.WriteLine($"[IIS RETRY] App Pool Stop busy (Attempt {i}/{maxRetries}). Retrying in {delayMs}ms...");
                    if (i == maxRetries) throw;
                    System.Threading.Thread.Sleep(delayMs);
                    delayMs += 1000;
                }
            }
        }
    }
}