using System.Diagnostics;
using Deck.Core.Interfaces;
using Deck.Core.Models;
using Microsoft.Extensions.Logging;

namespace Deck.Services;

/// <summary>
/// 基于容器 CLI 的引擎公共实现。
/// Docker 与 Podman 的命令行契约一致，差异仅在可执行文件名与引擎类型，
/// 因此具体的行为实现集中在此，子类只负责声明自身身份。
/// </summary>
public abstract class ContainerCliEngine : IContainerEngine
{
    private readonly ILogger _logger;
    private readonly IPortConflictService _portConflictService;
    private readonly INetworkService _networkService;

    protected ContainerCliEngine(
        ILogger logger,
        IPortConflictService portConflictService,
        INetworkService networkService,
        ContainerEngineType type)
    {
        _logger = logger;
        _portConflictService = portConflictService;
        _networkService = networkService;
        Type = type;
    }

    /// <summary>
    /// 容器引擎类型
    /// </summary>
    public ContainerEngineType Type { get; }

    /// <summary>
    /// 容器 CLI 的可执行文件名，例如 docker 或 podman
    /// </summary>
    protected abstract string ExecutableName { get; }

    public async Task<bool> ContainerExistsAsync(string containerName)
    {
        try
        {
            _logger.LogDebug("Checking if container exists: {ContainerName}", containerName);

            var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = ExecutableName,
                    Arguments = $"inspect {containerName} --format json",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            process.Start();
            await process.WaitForExitAsync();

            return process.ExitCode == 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to check if container exists: {ContainerName}", containerName);
            return false;
        }
    }

    public async Task<ContainerInfo?> GetContainerInfoAsync(string containerName)
    {
        try
        {
            _logger.LogDebug("Getting container info for: {ContainerName}", containerName);

            var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = ExecutableName,
                    Arguments = $"inspect {containerName} --format json",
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

            if (process.ExitCode != 0)
            {
                _logger.LogWarning("Container {ContainerName} not found: {Error}", containerName, error);
                return null;
            }

            return ContainerJsonParser.ParseInspect(output, containerName);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get container info for {ContainerName}", containerName);
            return null;
        }
    }

    public async Task<List<ContainerInfo>> GetAllContainersAsync()
    {
        try
        {
            _logger.LogDebug("Getting all containers");

            var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = ExecutableName,
                    Arguments = "ps -a --format json",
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

            if (process.ExitCode != 0)
            {
                _logger.LogError("Failed to get all containers: {Error}", error);
                return new List<ContainerInfo>();
            }

            return ContainerJsonParser.ParseList(output);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get all containers");
            return new List<ContainerInfo>();
        }
    }

    public async Task<List<ContainerInfo>> GetRunningContainersAsync()
    {
        try
        {
            _logger.LogDebug("Getting running containers");

            var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = ExecutableName,
                    Arguments = "ps --filter status=running --format json",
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

            if (process.ExitCode != 0)
            {
                _logger.LogError("Failed to get running containers: {Error}", error);
                return new List<ContainerInfo>();
            }

            return ContainerJsonParser.ParseList(output);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get running containers");
            return new List<ContainerInfo>();
        }
    }

    public async Task<StartContainerResult> StartContainerAsync(string containerName, StartOptions? options = null)
    {
        var startTime = DateTime.UtcNow;
        try
        {
            _logger.LogInformation("Starting container: {ContainerName}", containerName);

            // 检查容器是否已经在运行
            var isRunning = await IsContainerRunningAsync(containerName);
            if (isRunning)
            {
                var existingContainer = await GetContainerInfoAsync(containerName);
                return new StartContainerResult
                {
                    Success = true,
                    Mode = StartMode.AttachedToRunning,
                    Message = "Container is already running",
                    Container = existingContainer,
                    StartupTime = DateTime.UtcNow - startTime
                };
            }

            // 检查端口冲突
            var container = await GetContainerInfoAsync(containerName);
            if (container != null)
            {
                var portConflictResult = await _portConflictService.CheckAndResolvePortConflictsAsync(container);
                if (portConflictResult.HasConflict)
                {
                    return new StartContainerResult
                    {
                        Success = false,
                        Mode = StartMode.New,
                        Message = $"Port conflicts detected on port {portConflictResult.Port}: {string.Join(", ", portConflictResult.ConflictingServices)}"
                    };
                }
            }

            // 执行启动命令
            var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = ExecutableName,
                    Arguments = $"start {containerName}",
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

            var success = process.ExitCode == 0;
            var updatedContainer = success ? await GetContainerInfoAsync(containerName) : null;

            return new StartContainerResult
            {
                Success = success,
                Mode = StartMode.New,
                Message = success ? "Container started successfully" : $"Failed to start container: {error}",
                Container = updatedContainer,
                StartupTime = DateTime.UtcNow - startTime
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to start container {ContainerName}", containerName);
            return new StartContainerResult
            {
                Success = false,
                Mode = StartMode.New,
                Message = $"Exception occurred while starting container: {ex.Message}"
            };
        }
    }

    public async Task<StopContainerResult> StopContainerAsync(string containerName, bool force = false)
    {
        try
        {
            _logger.LogInformation("Stopping container: {ContainerName}", containerName);

            var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = ExecutableName,
                    Arguments = $"stop {(force ? "--time 0 " : "")}{containerName}",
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

            var success = process.ExitCode == 0;

            return new StopContainerResult
            {
                Success = success,
                Message = success ? "Container stopped successfully" : $"Failed to stop container: {error}"
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to stop container {ContainerName}", containerName);
            return new StopContainerResult
            {
                Success = false,
                Message = $"Exception occurred while stopping container: {ex.Message}"
            };
        }
    }

    public async Task<RestartContainerResult> RestartContainerAsync(string containerName)
    {
        try
        {
            _logger.LogInformation("Restarting container: {ContainerName}", containerName);

            var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = ExecutableName,
                    Arguments = $"restart {containerName}",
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

            var success = process.ExitCode == 0;
            var updatedContainer = success ? await GetContainerInfoAsync(containerName) : null;

            return new RestartContainerResult
            {
                Success = success,
                Message = success ? "Container restarted successfully" : $"Failed to restart container: {error}",
                Container = updatedContainer
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to restart container {ContainerName}", containerName);
            return new RestartContainerResult
            {
                Success = false,
                Message = $"Exception occurred while restarting container: {ex.Message}"
            };
        }
    }

    public async Task<bool> IsContainerRunningAsync(string containerName)
    {
        try
        {
            _logger.LogDebug("Checking if container is running: {ContainerName}", containerName);

            var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = ExecutableName,
                    Arguments = $"ps --filter name={containerName} --filter status=running --format \"{{{{.ID}}}}\"",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            process.Start();
            var output = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();

            return !string.IsNullOrWhiteSpace(output);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to check if container is running: {ContainerName}", containerName);
            return false;
        }
    }

    public async Task<ShellExecutionResult> ExecuteInContainerAsync(string containerName, string command, ShellOptions? options = null)
    {
        try
        {
            _logger.LogInformation("Executing command in container: {ContainerName}", containerName);

            var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = ExecutableName,
                    Arguments = $"exec {containerName} {command}",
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

            return new ShellExecutionResult
            {
                Success = process.ExitCode == 0,
                Output = output,
                Error = error,
                ExitCode = process.ExitCode
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to execute command in container {ContainerName}", containerName);
            return new ShellExecutionResult
            {
                Success = false,
                Error = $"Exception occurred while executing command: {ex.Message}",
                ExitCode = -1
            };
        }
    }

    public async Task<ContainerLogsResult> GetContainerLogsAsync(string containerName, int tailLines = 100, bool follow = false)
    {
        try
        {
            _logger.LogDebug("Getting logs for container: {ContainerName}", containerName);

            var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = ExecutableName,
                    Arguments = $"logs {(follow ? "-f " : "")}--tail {tailLines} {containerName}",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            process.Start();
            if (follow)
            {
                process.OutputDataReceived += (_, eventArgs) =>
                {
                    if (eventArgs.Data != null)
                    {
                        Console.Out.WriteLine(eventArgs.Data);
                    }
                };
                process.ErrorDataReceived += (_, eventArgs) =>
                {
                    if (eventArgs.Data != null)
                    {
                        Console.Error.WriteLine(eventArgs.Data);
                    }
                };
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                await process.WaitForExitAsync();

                return new ContainerLogsResult
                {
                    Success = process.ExitCode == 0,
                    Logs = string.Empty,
                    Error = process.ExitCode != 0 ? $"{ExecutableName} logs exited with code {process.ExitCode}" : null
                };
            }

            var output = await process.StandardOutput.ReadToEndAsync();
            var error = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();

            return new ContainerLogsResult
            {
                Success = process.ExitCode == 0,
                Logs = output,
                Error = process.ExitCode != 0 ? error : null
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get logs for container {ContainerName}", containerName);
            return new ContainerLogsResult
            {
                Success = false,
                Error = $"Exception occurred while getting logs: {ex.Message}"
            };
        }
    }
}
