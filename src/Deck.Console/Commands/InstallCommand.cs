using Deck.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace Deck.Console.Commands;

/// <summary>
/// Install命令 - 安装 Kiri、Podman 或 Docker 容器引擎
/// </summary>
public class InstallCommand
{
    private readonly IConsoleDisplay _consoleDisplay;
    private readonly IContainerEngineManagementService _containerEngineManagement;
    private readonly IUserInteractionPolicy _interactionPolicy;
    private readonly ILoggingService _loggingService;
    private readonly ILogger _logger;

    public InstallCommand(
        IConsoleDisplay consoleDisplay,
        IContainerEngineManagementService containerEngineManagement,
        IUserInteractionPolicy interactionPolicy,
        ILoggingService loggingService)
    {
        _consoleDisplay = consoleDisplay;
        _containerEngineManagement = containerEngineManagement;
        _interactionPolicy = interactionPolicy;
        _loggingService = loggingService;
        _logger = _loggingService.GetLogger("Deck.Console.InstallCommand");
    }

    public async Task<bool> ExecuteAsync(
        string component,
        bool assumeYes = false,
        bool nonInteractive = false)
    {
        try
        {
            _logger.LogInformation("Starting install command for component: {Component}", component);
            _interactionPolicy.AssumeYes = assumeYes;
            _interactionPolicy.NonInteractive = nonInteractive;

            var normalizedComponent = component?.Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(normalizedComponent))
            {
                _consoleDisplay.ShowError("❌ 请指定要安装的组件");
                ShowUsage();
                return false;
            }

            if (normalizedComponent is not ("kiri" or "podman" or "docker" or "auto"))
            {
                _consoleDisplay.ShowError($"❌ 不支持的组件: {component}");
                ShowUsage();
                return false;
            }

            if (!_interactionPolicy.CanPrompt && !assumeYes)
            {
                _consoleDisplay.ShowError("❌ 非交互模式下需要 --yes 才能安装");
                _consoleDisplay.ShowInfo($"请执行: deck install {normalizedComponent} --yes --no-interactive");
                return false;
            }

            return normalizedComponent == "auto"
                ? await _containerEngineManagement.InstallContainerEngineAsync()
                : await _containerEngineManagement.InstallEngineAsync(normalizedComponent);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Install command execution failed for component: {Component}", component);
            _consoleDisplay.ShowError($"❌ 安装组件失败: {ex.Message}");
            return false;
        }
    }

    private void ShowUsage()
    {
        _consoleDisplay.ShowInfo("💡 用法: deck install <kiri|podman|docker|auto> [--yes] [--no-interactive]");
        _consoleDisplay.ShowInfo("  kiri   - 轻量 Docker 兼容引擎");
        _consoleDisplay.ShowInfo("  podman - Podman 容器引擎");
        _consoleDisplay.ShowInfo("  docker - Docker Desktop / Engine");
        _consoleDisplay.ShowInfo("  auto   - 按当前策略选择引擎");
    }
}
