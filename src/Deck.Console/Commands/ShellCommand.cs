using Deck.Core.Interfaces;
using Deck.Core.Models;
using Deck.Services;
using Microsoft.Extensions.Logging;
using System.Diagnostics;

namespace Deck.Console.Commands;

/// <summary>
/// 进入容器Shell命令
/// </summary>
public class ShellCommand : ContainerCommandBase
{
    private readonly IContainerService _containerService;
    private readonly IContainerEngineFactory _containerEngineFactory;

    public ShellCommand(
        IConsoleDisplay consoleDisplay,
        IInteractiveSelectionService interactiveSelection,
        ILoggingService loggingService,
        IDirectoryManagementService directoryManagement,
        IContainerService containerService,
        IContainerEngineFactory containerEngineFactory)
        : base(consoleDisplay, interactiveSelection, loggingService, directoryManagement)
    {
        _containerService = containerService;
        _containerEngineFactory = containerEngineFactory;
    }

    /// <summary>
    /// 执行进入容器Shell命令
    /// </summary>
    public override async Task<bool> ExecuteAsync(string? imageName, CancellationToken cancellationToken = default)
    {
        var logger = LoggingService.GetLogger("Deck.Console.Shell");
        
        try
        {
            // 获取镜像名称
            var selectedImageName = await GetOrSelectImageNameAsync(imageName, "Shell");
            if (string.IsNullOrEmpty(selectedImageName))
            {
                ConsoleDisplay.ShowError("没有选择镜像，进入Shell操作取消。");
                return false;
            }

            // 验证镜像存在
            if (!await ValidateImageExistsAsync(selectedImageName))
            {
                ConsoleDisplay.ShowError($"镜像 '{selectedImageName}' 不存在。");
                return false;
            }

            logger.LogInformation("Starting shell command for image: {ImageName}", selectedImageName);

            // 显示进入Shell信息
            ConsoleDisplay.ShowInfo($"💻 正在进入 '{selectedImageName}' 容器环境...");

            // 获取实际的容器名称
            var containerName = await GetActualContainerNameAsync(selectedImageName);
            if (string.IsNullOrEmpty(containerName))
            {
                ConsoleDisplay.ShowError($"无法确定 '{selectedImageName}' 的容器名称");
                return false;
            }

            // 检查容器是否在运行
            var isRunning = await _containerService.IsContainerRunningAsync(containerName);
            if (!isRunning)
            {
                ConsoleDisplay.ShowWarning($"容器 '{containerName}' 没有运行");
                ConsoleDisplay.ShowInfo("💡 提示: 请先使用 'deck start " + selectedImageName + "' 启动容器");
                return false;
            }

            // 显示教育性的 Podman 命令提示
            ShowEngineHint(selectedImageName, "shell");

            // 显示进入提示
            ConsoleDisplay.ShowInfo($"🚀 进入容器开发环境: {containerName}");
            ConsoleDisplay.WriteLine($"   工作目录: /workspace");
            ConsoleDisplay.WriteLine($"   退出方式: 输入 'exit' 或按 Ctrl+D");
            ConsoleDisplay.WriteLine();

            // 执行Shell命令
            var result = await ExecuteShellCommandAsync(containerName, cancellationToken);

            if (result)
            {
                ConsoleDisplay.ShowSuccess($"✅ 已退出 '{selectedImageName}' 容器环境");
                logger.LogInformation("Shell command completed successfully for image: {ImageName}", selectedImageName);
            }
            else
            {
                ConsoleDisplay.ShowError($"❌ 进入容器环境失败");
                logger.LogWarning("Shell command failed for image: {ImageName}", selectedImageName);
                
                // 给用户一些建议
                ConsoleDisplay.ShowInfo("\n💡 故障排除建议:");
                ConsoleDisplay.WriteLine("  - 确保容器正在运行: deck start " + selectedImageName);
                ConsoleDisplay.WriteLine("  - 检查容器状态: deck ps");
                ConsoleDisplay.WriteLine($"  - 确认容器引擎已启动，并手动执行: exec -it {containerName} bash");
            }

            return result;
        }
        catch (OperationCanceledException)
        {
            ConsoleDisplay.ShowInfo("\nShell会话已取消");
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Shell command execution failed");
            ConsoleDisplay.ShowError($"执行Shell命令时出错: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 执行实际的Shell命令
    /// </summary>
    private async Task<bool> ExecuteShellCommandAsync(string containerName, CancellationToken cancellationToken)
    {
        try
        {
            var engine = await _containerEngineFactory.GetPreferredEngineAsync();
            if (engine == null)
            {
                ConsoleDisplay.ShowError("没有可用的容器引擎");
                return false;
            }

            var engineName = engine.Type == ContainerEngineType.Podman ? "podman" : "docker";
            var startInfo = new ProcessStartInfo
            {
                FileName = engineName,
                UseShellExecute = false,
                CreateNoWindow = false
            };
            startInfo.ArgumentList.Add("exec");
            startInfo.ArgumentList.Add("-it");
            startInfo.ArgumentList.Add(containerName);
            startInfo.ArgumentList.Add("bash");

            using var process = new Process { StartInfo = startInfo };
            process.Start();
            await process.WaitForExitAsync(cancellationToken);

            return process.ExitCode == 0;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            ConsoleDisplay.ShowError($"执行Shell命令失败: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 获取实际的容器名称
    /// </summary>
    private async Task<string?> GetActualContainerNameAsync(string imageName)
    {
        try
        {
            var configuredName = await GetConfiguredContainerNameAsync(imageName);
            if (!string.IsNullOrWhiteSpace(configuredName) &&
                await _containerService.GetContainerInfoAsync(configuredName) != null)
            {
                return configuredName;
            }

            // 首先尝试使用镜像名称作为容器名称
            var directNameContainer = await _containerService.GetContainerInfoAsync(imageName);
            if (directNameContainer != null)
            {
                return imageName;
            }

            // 然后尝试使用镜像名-dev格式
            var devName = $"{imageName}-dev";
            var devContainer = await _containerService.GetContainerInfoAsync(devName);
            if (devContainer != null)
            {
                return devName;
            }

            // 如果找不到确切的容器，返回镜像名称作为默认值
            return imageName;
        }
        catch (Exception ex)
        {
            LoggingService.GetLogger("Deck.Console.Shell")
                .LogWarning(ex, "Failed to get actual container name for image: {ImageName}", imageName);
            return imageName; // 回退到镜像名称
        }
    }
}