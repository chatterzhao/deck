using Deck.Core.Interfaces;
using Deck.Core.Models;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Net.NetworkInformation;
using System.Text.Json;

namespace Deck.Services;

/// <summary>
/// 系统检测服务 - 基于 deck-shell 的 system-detect.sh 实现
/// 检测操作系统、架构、容器引擎、项目类型等系统信息
/// </summary>
public class SystemDetectionService : ISystemDetectionService
{
    private static readonly TimeSpan CommandProbeTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StateProbeTimeout = TimeSpan.FromSeconds(15);

    private readonly ILogger<SystemDetectionService> _logger;
    private readonly IUserInteractionPolicy? _interactionPolicy;

    public SystemDetectionService(ILogger<SystemDetectionService> logger, IUserInteractionPolicy? interactionPolicy = null)
    {
        _logger = logger;
        _interactionPolicy = interactionPolicy;
    }

    public async Task<SystemInfo> GetSystemInfoAsync()
    {
        _logger.LogDebug("开始检测系统信息");

        var systemInfo = new SystemInfo
        {
            OperatingSystem = GetOperatingSystemType(),
            Architecture = GetSystemArchitecture(),
            Version = GetSystemVersion(),
            IsWsl = await IsWslEnvironmentAsync(),
            AvailableMemoryMb = GetAvailableMemoryMb(),
            AvailableDiskSpaceGb = await GetAvailableDiskSpaceGbAsync()
        };

        _logger.LogInformation("系统检测完成: {OS} {Arch} {Version}, WSL: {IsWsl}", 
            systemInfo.OperatingSystem, systemInfo.Architecture, systemInfo.Version, systemInfo.IsWsl);

        return systemInfo;
    }

    public async Task<ContainerEngineInfo> DetectContainerEngineAsync()
    {
        _logger.LogDebug("开始检测容器引擎");

        var preferredEngine = _interactionPolicy?.PreferredEngine;

        // 显式选择引擎时只检测该引擎，不能回退到其他引擎。
        if (string.Equals(preferredEngine, "kiri", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(preferredEngine, "docker", StringComparison.OrdinalIgnoreCase))
        {
            var useKiriContext = string.Equals(preferredEngine, "kiri", StringComparison.OrdinalIgnoreCase);
            Environment.SetEnvironmentVariable("DOCKER_CONTEXT", useKiriContext ? "kiri" : null);
            return await CheckContainerEngineAsync(ContainerEngineType.Docker, "docker");
        }

        if (string.Equals(preferredEngine, "podman", StringComparison.OrdinalIgnoreCase))
        {
            return await CheckContainerEngineAsync(ContainerEngineType.Podman, "podman");
        }

        // 自动检测：优先检测 Podman (对应 deck-shell 的优先级)
        var podmanInfo = await CheckContainerEngineAsync(ContainerEngineType.Podman, "podman");
        if (podmanInfo.IsAvailable)
        {
            return podmanInfo;
        }

        // 检测 Docker 作为备用
        var dockerInfo = await CheckContainerEngineAsync(ContainerEngineType.Docker, "docker");
        if (dockerInfo.IsAvailable)
        {
            return dockerInfo;
        }

        // 如果都没有可用的引擎，但Podman存在（即使machine未运行），优先返回Podman
        if (podmanInfo.Type == ContainerEngineType.Podman)
        {
            return podmanInfo;
        }

        // 都不可用
        return new ContainerEngineInfo
        {
            Type = ContainerEngineType.None,
            IsAvailable = false,
            ErrorMessage = "未检测到可用的容器引擎 (Kiri、Podman 或 Docker) 或对应的 compose 工具"
        };
    }

    public async Task<ProjectTypeInfo> DetectProjectTypeAsync(string projectPath)
    {
        _logger.LogDebug("检测项目类型: {ProjectPath}", projectPath);

        var detectedTypes = new List<ProjectType>();
        var projectFiles = new List<string>();
        ProjectType? recommendedType = null;

        // 基于 deck-shell 的项目类型检测逻辑 (按优先级顺序)
        // 1. Tauri 项目检测 (最高优先级，Cargo.toml + package.json 组合)
        if (File.Exists(Path.Combine(projectPath, "Cargo.toml")) && 
            File.Exists(Path.Combine(projectPath, "package.json")))
        {
            var cargoContent = await File.ReadAllTextAsync(Path.Combine(projectPath, "Cargo.toml"));
            var packageContent = await File.ReadAllTextAsync(Path.Combine(projectPath, "package.json"));
            
            if (cargoContent.Contains("tauri", StringComparison.OrdinalIgnoreCase) || 
                packageContent.Contains("tauri", StringComparison.OrdinalIgnoreCase))
            {
                detectedTypes.Add(ProjectType.Tauri);
                projectFiles.Add("Cargo.toml, package.json");
                recommendedType ??= ProjectType.Tauri;
                _logger.LogDebug("检测到 Tauri 项目: Cargo.toml + package.json 组合");
            }
        }

        // 2. Flutter 项目检测 (pubspec.yaml 文件)
        if (File.Exists(Path.Combine(projectPath, "pubspec.yaml")))
        {
            var pubspecContent = await File.ReadAllTextAsync(Path.Combine(projectPath, "pubspec.yaml"));
            if (pubspecContent.Contains("flutter", StringComparison.OrdinalIgnoreCase))
            {
                detectedTypes.Add(ProjectType.Flutter);
                projectFiles.Add("pubspec.yaml");
                recommendedType ??= ProjectType.Flutter;
                _logger.LogDebug("检测到 Flutter 项目: pubspec.yaml");
            }
        }

        // 3. Avalonia 项目检测 (.csproj 文件中的 Avalonia 引用)
        var csprojFiles = Directory.GetFiles(projectPath, "*.csproj", SearchOption.TopDirectoryOnly);
        foreach (var csprojFile in csprojFiles)
        {
            var content = await File.ReadAllTextAsync(csprojFile);
            if (content.Contains("Avalonia", StringComparison.OrdinalIgnoreCase))
            {
                detectedTypes.Add(ProjectType.Avalonia);
                projectFiles.Add(Path.GetFileName(csprojFile));
                recommendedType ??= ProjectType.Avalonia;
                _logger.LogDebug("检测到 Avalonia 项目: {CsprojFile}", Path.GetFileName(csprojFile));
                break; // 找到一个就够了
            }
        }

        // 4. React Native 项目检测
        if (File.Exists(Path.Combine(projectPath, "package.json")))
        {
            var hasReactNativeConfig = File.Exists(Path.Combine(projectPath, "react-native.config.js"));
            var hasNativeDirs = Directory.Exists(Path.Combine(projectPath, "android")) && 
                               Directory.Exists(Path.Combine(projectPath, "ios"));
            
            if (hasReactNativeConfig || hasNativeDirs)
            {
                detectedTypes.Add(ProjectType.ReactNative);
                projectFiles.Add("package.json, android/, ios/");
                recommendedType ??= ProjectType.ReactNative;
                _logger.LogDebug("检测到 React Native 项目");
            }
        }

        // 5. Electron 项目检测
        if (File.Exists(Path.Combine(projectPath, "package.json")))
        {
            var packageContent = await File.ReadAllTextAsync(Path.Combine(projectPath, "package.json"));
            if (packageContent.Contains("electron", StringComparison.OrdinalIgnoreCase))
            {
                detectedTypes.Add(ProjectType.Electron);
                projectFiles.Add("package.json");
                recommendedType ??= ProjectType.Electron;
                _logger.LogDebug("检测到 Electron 项目");
            }
        }

        // 6. 通用 Node.js 项目检测 (如果前面没有检测到相关类型)
        if (File.Exists(Path.Combine(projectPath, "package.json")) && 
            !detectedTypes.Contains(ProjectType.ReactNative) && 
            !detectedTypes.Contains(ProjectType.Electron))
        {
            detectedTypes.Add(ProjectType.Node);
            projectFiles.Add("package.json");
            recommendedType ??= ProjectType.Node;
            _logger.LogDebug("检测到 Node.js 项目");
        }

        // 7. 通用 Rust 项目检测 (如果前面没有检测到Tauri)
        if (File.Exists(Path.Combine(projectPath, "Cargo.toml")) && 
            !detectedTypes.Contains(ProjectType.Tauri))
        {
            detectedTypes.Add(ProjectType.Rust);
            projectFiles.Add("Cargo.toml");
            recommendedType ??= ProjectType.Rust;
            _logger.LogDebug("检测到 Rust 项目");
        }

        // 8. 通用 .NET 项目检测 (如果前面没有检测到Avalonia)
        if (csprojFiles.Length > 0 && 
            !detectedTypes.Contains(ProjectType.Avalonia))
        {
            detectedTypes.Add(ProjectType.DotNet);
            projectFiles.Add("*.csproj");
            recommendedType ??= ProjectType.DotNet;
            _logger.LogDebug("检测到 .NET 项目");
        }

        // 9. Python 项目检测
        var hasPythonFiles = Directory.GetFiles(projectPath, "*.py", SearchOption.TopDirectoryOnly).Length > 0;
        var hasRequirements = File.Exists(Path.Combine(projectPath, "requirements.txt"));
        var hasPyproject = File.Exists(Path.Combine(projectPath, "pyproject.toml"));

        if (hasPythonFiles || hasRequirements || hasPyproject)
        {
            detectedTypes.Add(ProjectType.Python);
            var pythonFiles = new List<string>();
            if (hasRequirements) pythonFiles.Add("requirements.txt");
            if (hasPyproject) pythonFiles.Add("pyproject.toml");
            if (hasPythonFiles) pythonFiles.Add("*.py");
            projectFiles.Add(string.Join(", ", pythonFiles));
            recommendedType ??= ProjectType.Python;
            _logger.LogDebug("检测到 Python 项目");
        }

        // 如果什么都没检测到
        if (!detectedTypes.Any())
        {
            _logger.LogDebug("未检测到已知项目类型");
        }

        return new ProjectTypeInfo
        {
            DetectedTypes = detectedTypes,
            RecommendedType = recommendedType,
            ProjectRoot = projectPath,
            ProjectFiles = projectFiles
        };
    }

    public async Task<SystemRequirementsResult> CheckSystemRequirementsAsync()
    {
        _logger.LogDebug("检查系统要求");

        var checks = new List<RequirementCheck>();
        var warnings = new List<string>();

        // 内存检查 (最少 4GB 推荐，参考 deck-shell)
        var memoryMb = GetAvailableMemoryMb();
        var memoryRequiredMb = 4096; // 4GB
        checks.Add(new RequirementCheck
        {
            Name = "可用内存",
            Passed = memoryMb >= memoryRequiredMb,
            Description = $"当前可用内存: {memoryMb}MB (推荐: {memoryRequiredMb}MB)",
            Suggestion = memoryMb < memoryRequiredMb ? "建议至少有 4GB 可用内存用于容器运行，当前可能影响性能" : null
        });

        // 磁盘空间检查 (最少 10GB 推荐，参考 deck-shell)
        var diskSpaceGb = await GetAvailableDiskSpaceGbAsync();
        var diskRequiredGb = 10; // 10GB
        checks.Add(new RequirementCheck
        {
            Name = "可用磁盘空间",
            Passed = diskSpaceGb >= diskRequiredGb,
            Description = $"当前可用磁盘空间: {diskSpaceGb:0.##}GB (推荐: {diskRequiredGb}GB)",
            Suggestion = diskSpaceGb < diskRequiredGb ? "建议至少有 10GB 可用磁盘空间用于镜像存储，容器构建等操作" : null
        });

        // 容器引擎检查 (优先检测 Podman，参考 deck-shell)
        var containerEngine = await DetectContainerEngineAsync();
        checks.Add(new RequirementCheck
        {
            Name = "容器引擎",
            Passed = containerEngine.IsAvailable,
            Description = containerEngine.IsAvailable 
                ? $"检测到 {containerEngine.Type} {containerEngine.Version}" 
                : "未检测到可用的容器引擎 (Podman 或 Docker)",
            Suggestion = !containerEngine.IsAvailable ? "请安装 Podman (推荐) 或 Docker" : null
        });

        // 网络连接检查 (集成网络检测)
        try
        {
            var networkConnectivity = await CheckBasicNetworkConnectivityAsync();
            checks.Add(new RequirementCheck
            {
                Name = "网络连接",
                Passed = networkConnectivity.IsConnected,
                Description = networkConnectivity.IsConnected 
                    ? $"网络连接正常，已连通 {networkConnectivity.ConnectedServicesCount} 个服务" 
                    : "网络连接异常，可能影响模板下载和镜像拉取",
                Suggestion = !networkConnectivity.IsConnected ? "检查网络连接，或考虑使用离线模式" : null
            });

            if (!networkConnectivity.IsConnected)
            {
                warnings.Add("网络连接不可用，将限制模板同步和远程镜像拉取功能");
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "网络连接检查失败");
            warnings.Add("无法检查网络连接状态");
        }

        // 必需工具检查 (基于 deck-shell 的工具要求)
        var requiredTools = new[] { "curl", "tar", "gzip" };
        foreach (var tool in requiredTools)
        {
            var isAvailable = await IsToolAvailableAsync(tool);
            checks.Add(new RequirementCheck
            {
                Name = $"必需工具: {tool}",
                Passed = isAvailable,
                Description = isAvailable ? $"{tool} 工具可用" : $"{tool} 工具不可用",
                Suggestion = !isAvailable ? $"请安装 {tool} 工具" : null
            });
        }

        var allPassed = checks.All(c => c.Passed);

        return new SystemRequirementsResult
        {
            MeetsRequirements = allPassed,
            Checks = checks,
            Warnings = warnings
        };
    }

    #region Private Methods

    private static OperatingSystemType GetOperatingSystemType()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return OperatingSystemType.Windows;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            return OperatingSystemType.Linux;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return OperatingSystemType.MacOS;
        
        return OperatingSystemType.Unknown;
    }

    private static SystemArchitecture GetSystemArchitecture()
    {
        return RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => SystemArchitecture.X64,
            Architecture.Arm64 => SystemArchitecture.ARM64,
            Architecture.X86 => SystemArchitecture.X86,
            _ => SystemArchitecture.Unknown
        };
    }

    private static string GetSystemVersion()
    {
        return RuntimeInformation.OSDescription;
    }

    private async Task<bool> IsWslEnvironmentAsync()
    {
        try
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                return false;

            // 检查 /proc/version 是否包含 Microsoft 或 WSL
            if (File.Exists("/proc/version"))
            {
                var version = await File.ReadAllTextAsync("/proc/version");
                return version.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) ||
                       version.Contains("WSL", StringComparison.OrdinalIgnoreCase);
            }

            return false;
        }
        catch
        {
            return false;
        }
    }

    private static long GetAvailableMemoryMb()
    {
        try
        {
            var info = GC.GetGCMemoryInfo();
            return info.TotalAvailableMemoryBytes / (1024 * 1024);
        }
        catch
        {
            return 0;
        }
    }

    private async Task<double> GetAvailableDiskSpaceGbAsync()
    {
        const double bytesPerGb = 1024d * 1024 * 1024;
        string path;

        try
        {
            path = Directory.GetCurrentDirectory();
        }
        catch
        {
            path = Path.GetTempPath();
        }

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = "df",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                startInfo.ArgumentList.Add("-Pk");
                startInfo.ArgumentList.Add(path);

                using var process = Process.Start(startInfo);
                if (process != null)
                {
                    var outputTask = process.StandardOutput.ReadToEndAsync();
                    var errorTask = process.StandardError.ReadToEndAsync();
                    await process.WaitForExitAsync();
                    var output = await outputTask;
                    var error = await errorTask;

                    if (process.ExitCode == 0)
                    {
                        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                        if (lines.Length > 1)
                        {
                            var columns = lines[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                            if (columns.Length >= 4 && long.TryParse(columns[3], out var availableKb))
                            {
                                return availableKb * 1024d / bytesPerGb;
                            }
                        }
                    }
                    else
                    {
                        _logger.LogWarning("df 检测磁盘空间失败: {Error}", error.Trim());
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "使用 df 检测磁盘空间失败，将尝试 DriveInfo");
            }
        }

        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(path) ?? path);
            return drive.IsReady ? drive.AvailableFreeSpace / bytesPerGb : 0;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "检测磁盘空间失败");
            return 0;
        }
    }

    protected virtual async Task<ContainerEngineInfo> CheckContainerEngineAsync(ContainerEngineType type, string command)
    {
        try
        {
            var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = command,
                    Arguments = "--version",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            process.Start();
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(CommandProbeTimeout);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                return new ContainerEngineInfo
                {
                    Type = ContainerEngineType.None,
                    IsAvailable = false,
                    ErrorMessage = $"{command} --version 执行超时"
                };
            }
            var output = await outputTask;
            var error = await errorTask;

            if (process.ExitCode == 0 && !string.IsNullOrWhiteSpace(output))
            {
                var engineInfo = new ContainerEngineInfo
                {
                    Type = type,
                    Version = output.Trim().Split('\n')[0], // 取第一行作为版本信息
                    IsAvailable = true,
                    InstallPath = command,
                    Context = type == ContainerEngineType.Docker
                        ? Environment.GetEnvironmentVariable("DOCKER_CONTEXT")
                        : null
                };

                // 对于 Podman，还需要检查 machine 状态 (仅限 macOS/Windows)
                if (type == ContainerEngineType.Podman && !RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                {
                    // 不用 `podman info` 探测：machine 未启动时它可能阻塞并触发隐式启动
                    var machineStatus = await CheckPodmanMachineStatusAsync();
                    if (!machineStatus.IsRunning)
                    {
                        _logger.LogWarning("Podman machine 未运行，需要初始化: {Message}", machineStatus.ErrorMessage);
                        engineInfo.IsAvailable = false;
                        engineInfo.ErrorMessage = $"Podman machine 未运行: {machineStatus.ErrorMessage}";
                        // machine 未运行时 compose 探测必然失败，跳过以免再等一次超时
                        return engineInfo;
                    }
                }

                if (!await IsCommandAvailableAsync(command, "compose", "version"))
                {
                    engineInfo.IsAvailable = false;
                    engineInfo.ErrorMessage = type == ContainerEngineType.Podman
                        ? "检测到 Podman，但 podman compose 不可用，请安装 podman-compose 或 docker-compose provider"
                        : "检测到 Docker，但 docker compose 不可用，请安装 Docker Compose 插件";
                }

                if (engineInfo.IsAvailable &&
                    type == ContainerEngineType.Docker &&
                    !await IsCommandAvailableAsync(command, "info"))
                {
                    engineInfo.IsAvailable = false;
                    engineInfo.ErrorMessage = string.IsNullOrEmpty(engineInfo.Context)
                        ? "检测到 Docker CLI，但 Docker/Kiri 引擎未运行，请先启动 Docker Desktop 或 Kiri"
                        : $"检测到 Docker CLI，但 context '{engineInfo.Context}' 对应的引擎未运行，请先启动 Kiri";
                }

                return engineInfo;
            }

            return new ContainerEngineInfo
            {
                Type = type,
                IsAvailable = false,
                ErrorMessage = !string.IsNullOrWhiteSpace(error) ? error : "命令执行失败"
            };
        }
        catch (Exception ex)
        {
            return new ContainerEngineInfo
            {
                Type = ContainerEngineType.None,
                IsAvailable = false,
                ErrorMessage = ex.Message
            };
        }
    }

    /// <summary>
    /// 检查基础网络连通性 (简化版本，集成网络检测)
    /// </summary>
    private async Task<(bool IsConnected, int ConnectedServicesCount)> CheckBasicNetworkConnectivityAsync()
    {
        var testUrls = new[]
        {
            "8.8.8.8",           // Google DNS
            "1.1.1.1",           // Cloudflare DNS
            "github.com",        // GitHub
            "docker.io"          // Docker Hub
        };

        var replies = await Task.WhenAll(testUrls.Select(async url =>
        {
            try
            {
                using var ping = new Ping();
                var reply = await ping.SendPingAsync(url, 3000);
                return reply.Status == IPStatus.Success;
            }
            catch
            {
                // 忽略单个服务的检测错误
                return false;
            }
        }));

        var connectedServices = replies.Count(connected => connected);
        return (connectedServices > 0, connectedServices);
    }

    private async Task<bool> IsCommandAvailableAsync(string fileName, params string[] arguments)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = fileName,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            using var process = Process.Start(startInfo);
            if (process == null)
            {
                return false;
            }

            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(StateProbeTimeout);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                return false;
            }
            await outputTask;
            await errorTask;

            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 检查系统工具是否可用
    /// </summary>
    private async Task<bool> IsToolAvailableAsync(string toolName)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = toolName,
                Arguments = "--version",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            // Windows 系统需要特殊处理
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                startInfo.FileName = "where";
                startInfo.Arguments = toolName;
            }
            else
            {
                startInfo.FileName = "which";
                startInfo.Arguments = toolName;
            }

            using var process = new Process { StartInfo = startInfo };
            process.Start();
            await process.WaitForExitAsync();

            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 检查 Podman Machine 状态
    /// </summary>
    private async Task<(bool IsRunning, string ErrorMessage)> CheckPodmanMachineStatusAsync()
    {
        try
        {
            // 首先检查是否有任何 machine
            var listProcess = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "podman",
                    Arguments = "machine list --format json",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            listProcess.Start();
            var listOutputTask = listProcess.StandardOutput.ReadToEndAsync();
            var listErrorTask = listProcess.StandardError.ReadToEndAsync();
            using var listTimeout = new CancellationTokenSource(StateProbeTimeout);
            try
            {
                await listProcess.WaitForExitAsync(listTimeout.Token);
            }
            catch (OperationCanceledException)
            {
                listProcess.Kill(entireProcessTree: true);
                return (false, "检查 Podman machine 状态超时");
            }
            var listOutput = await listOutputTask;
            var listError = await listErrorTask;

            if (listProcess.ExitCode != 0)
            {
                // 可能没有初始化任何 machine
                if (listError.Contains("no such file or directory") || 
                    listError.Contains("No such file or directory") ||
                    listError.Contains("machine does not exist") ||
                    string.IsNullOrWhiteSpace(listOutput))
                {
                    return (false, "未找到 Podman machine，需要初始化");
                }
                return (false, $"检查 machine 状态失败: {listError}");
            }

            // 检查是否有运行中的 machine
            if (string.IsNullOrWhiteSpace(listOutput) || listOutput.Trim() == "[]")
            {
                return (false, "未找到任何 Podman machine，需要初始化");
            }

            // Podman 输出 JSON；按字段判断，避免依赖空格或大小写格式
            using var document = JsonDocument.Parse(listOutput);
            foreach (var machine in document.RootElement.EnumerateArray())
            {
                if (machine.TryGetProperty("Running", out var running) &&
                    (running.ValueKind == JsonValueKind.True ||
                     (running.ValueKind == JsonValueKind.String &&
                      string.Equals(running.GetString(), "running", StringComparison.OrdinalIgnoreCase))))
                {
                    return (true, "Podman machine 正在运行");
                }
            }

            return (false, "Podman machine 存在但未运行，需要启动");
        }
        catch (Exception ex)
        {
            return (false, $"检查 Podman machine 状态时出错: {ex.Message}");
        }
    }

    /// <summary>
    /// 尝试自动初始化和启动 Podman Machine
    /// </summary>
    public async Task<bool> TryInitializePodmanMachineAsync()
    {
        try
        {
            _logger.LogInformation("尝试自动初始化 Podman Machine");

            // 首先尝试启动现有的 machine
            Console.WriteLine("🔧 [调试] 尝试启动现有的 Podman Machine...");
            var startResult = await ExecutePodmanCommandAsync("machine start");
            if (startResult.Success)
            {
                _logger.LogInformation("成功启动现有的 Podman Machine");
                Console.WriteLine("✅ [调试] 成功启动现有的 Podman Machine");
                return true;
            }
            else
            {
                }

            // 如果启动失败，尝试初始化新的 machine
            _logger.LogInformation("启动失败，尝试初始化新的 Podman Machine");
            var initResult = await ExecutePodmanCommandAsync("machine init");
            if (!initResult.Success)
            {
                _logger.LogWarning("初始化 Podman Machine 失败: {Error}", initResult.ErrorMessage);
                    return false;
            }
            else
            {
                Console.WriteLine("✅ [调试] 成功初始化新的 Podman Machine");
            }

            // 初始化成功后启动
            var startAfterInitResult = await ExecutePodmanCommandAsync("machine start");
            if (startAfterInitResult.Success)
            {
                _logger.LogInformation("成功初始化并启动 Podman Machine");
                Console.WriteLine("✅ [调试] 成功初始化并启动 Podman Machine");
                return true;
            }

            _logger.LogWarning("初始化后启动 Podman Machine 失败: {Error}", startAfterInitResult.ErrorMessage);
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "自动初始化 Podman Machine 时发生错误");
            return false;
        }
    }

    /// <summary>
    /// 执行 Podman 命令
    /// </summary>
    private async Task<(bool Success, string ErrorMessage)> ExecutePodmanCommandAsync(string arguments)
    {
        try
        {
            
            var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "podman",
                    Arguments = arguments,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            process.Start();
            var output = await process.StandardOutput.ReadToEndAsync();
            var error = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            

            if (process.ExitCode == 0)
            {
                return (true, string.Empty);
            }

            return (false, !string.IsNullOrWhiteSpace(error) ? error : "命令执行失败");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"❌ [调试] 执行命令时发生异常: {ex}");
            return (false, ex.Message);
        }
    }

    #endregion
}