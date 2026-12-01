using Deck.Core.Interfaces;
using Deck.Core.Models;
using Deck.Services;
using Microsoft.Extensions.Logging;

namespace Deck.Console.Commands;

/// <summary>
/// Clean命令 - 三层配置清理选择
/// 提供Images/Custom/Templates三层清理选项，按序号选择后确认删除
/// </summary>
public class CleanCommand
{
    private readonly IConsoleDisplay _consoleDisplay;
    private readonly IInteractiveSelectionService _interactiveSelection;
    private readonly ICleaningService _cleaningService;
    private readonly IDirectoryManagementService _directoryManagement;
    private readonly IResourceCleanupService _resourceCleanupService;
    private readonly ILoggingService _loggingService;
    private readonly ILogger _logger;

    public CleanCommand(
        IConsoleDisplay consoleDisplay,
        IInteractiveSelectionService interactiveSelection,
        ICleaningService cleaningService,
        IDirectoryManagementService directoryManagement,
        IResourceCleanupService resourceCleanupService,
        ILoggingService loggingService)
    {
        _consoleDisplay = consoleDisplay;
        _interactiveSelection = interactiveSelection;
        _cleaningService = cleaningService;
        _directoryManagement = directoryManagement;
        _resourceCleanupService = resourceCleanupService;
        _loggingService = loggingService;
        _logger = _loggingService.GetLogger("Deck.Console.CleanCommand");
    }

    public async Task<bool> ExecuteAsync(bool dryRun = false, bool configOnly = false)
    {
        try
        {
            _logger.LogInformation("Starting clean command execution (dry-run: {DryRun}, config-only: {ConfigOnly})", dryRun, configOnly);

            _consoleDisplay.ShowInfo("🧹 资源清理 - 三层配置选择");
            _consoleDisplay.WriteLine();

            // 获取三层配置选项
            var threeLayerOptions = await _directoryManagement.GetThreeLayerOptionsAsync();

            var items = BuildCleanupItems(threeLayerOptions);
            if (!items.Any())
            {
                _consoleDisplay.ShowInfo("✨ 暂无资源需要清理");
                _consoleDisplay.ShowInfo("💡 您的环境已经很干净了！");
                return true;
            }

            DisplayCleanupItems(items);

            // 读取用户序号（输入为空或 EOF 时取消，不会无限重试）
            var input = await _interactiveSelection.ReadLineAsync("请输入序号（直接回车取消）");
            if (string.IsNullOrEmpty(input))
            {
                _consoleDisplay.ShowInfo("已取消清理操作");
                return true;
            }

            if (!int.TryParse(input, out var index) || index < 1 || index > items.Count)
            {
                _consoleDisplay.ShowError($"❌ 无效的序号: {input}");
                return false;
            }

            return await CleanupItemAsync(items[index - 1], dryRun, configOnly);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Clean command execution failed");
            _consoleDisplay.ShowError($"❌ 清理操作失败: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 执行单个资源的清理（必须先通过 y/n 确认）
    /// </summary>
    private async Task<bool> CleanupItemAsync(CleanupItem item, bool dryRun, bool configOnly)
    {
        if (item.Type == UnifiedResourceType.Templates)
        {
            _consoleDisplay.ShowWarning("⚠️  Templates 目录每次执行 deck start 时都会从远程仓库自动覆盖更新，清理意义不大");
            _consoleDisplay.ShowInfo("💡 建议使用: deck templates update");
            return true;
        }

        ResourceCleanupRequest request;

        if (item.Type == UnifiedResourceType.Images)
        {
            _consoleDisplay.ShowWarning(configOnly
                ? $"⚠️  将仅删除 images 下的配置目录: .deck/images/{item.Name}"
                : "⚠️  你输入类型是镜像，将同时清理 images 下的目录、同名镜像、同名容器，请谨慎操作");
            request = new ResourceCleanupRequest
            {
                ResourceType = UnifiedResourceType.Images,
                ResourceName = item.Name,
                ConfigOnly = configOnly,
                DryRun = dryRun
            };
        }
        else
        {
            _consoleDisplay.ShowWarning($"⚠️  将删除自定义配置目录: .deck/custom/{item.Name}");
            request = new ResourceCleanupRequest
            {
                ResourceType = UnifiedResourceType.Custom,
                ResourceName = item.Name,
                RemoveContainers = false,
                RemoveImages = false,
                ConfigOnly = true,
                DryRun = dryRun
            };
        }

        // 显示该层级的清理警告（来自 CleaningService）
        await DisplayCleaningWarningsAsync(item);

        // 试运行不执行删除，无需确认；实际删除前必须得到明确的 y/n 确认。
        if (!dryRun)
        {
            var confirmed = await _interactiveSelection.ShowConfirmationAsync(
                $"确认删除 {item.Name} ？此操作无法撤销",
                false);

            if (!confirmed)
            {
                _consoleDisplay.ShowInfo("已取消清理操作");
                return true;
            }
        }

        _consoleDisplay.ShowInfo(dryRun ? "🔍 正在试运行清理..." : "🧹 正在清理资源...");
        var result = await _resourceCleanupService.CleanupAsync(request);

        foreach (var detail in result.Details)
        {
            _consoleDisplay.ShowInfo($"  {detail}");
        }

        if (result.IsSuccess)
        {
            var summary = dryRun
                ? $"✅ 试运行完成: {item.Name} (共涉及 {result.RemovedResourceCount} 个资源)"
                : $"✅ 清理完成: {item.Name} (共删除 {result.RemovedResourceCount} 个资源)";
            _consoleDisplay.ShowSuccess(summary);
        }
        else
        {
            _consoleDisplay.ShowError($"❌ 清理失败: {string.Join("; ", result.Errors)}");
        }

        return result.IsSuccess;
    }

    /// <summary>
    /// 显示指定层级的清理警告
    /// </summary>
    private async Task DisplayCleaningWarningsAsync(CleanupItem item)
    {
        var cleaningType = item.Type switch
        {
            UnifiedResourceType.Images => CleaningType.Images,
            UnifiedResourceType.Custom => CleaningType.Custom,
            UnifiedResourceType.Templates => CleaningType.Templates,
            _ => CleaningType.Selective
        };

        var warnings = await _cleaningService.GetCleaningWarningsAsync(
            cleaningType,
            new List<string> { item.Name });

        foreach (var warning in warnings)
        {
            _consoleDisplay.ShowWarning($"⚠️  {warning.Message}");
            if (!string.IsNullOrEmpty(warning.Suggestion))
            {
                _consoleDisplay.ShowInfo($"    💡 {warning.Suggestion}");
            }
        }
    }

    /// <summary>
    /// 构建三层待清理资源清单（Images → Custom → Templates 顺序编号）
    /// </summary>
    private static List<CleanupItem> BuildCleanupItems(ThreeLayerOptions? threeLayerOptions)
    {
        var items = new List<CleanupItem>();

        if (threeLayerOptions?.Images != null)
        {
            items.AddRange(threeLayerOptions.Images.Select(option =>
                new CleanupItem(UnifiedResourceType.Images, option.Name)));
        }

        if (threeLayerOptions?.Custom != null)
        {
            items.AddRange(threeLayerOptions.Custom.Select(option =>
                new CleanupItem(UnifiedResourceType.Custom, option.Name)));
        }

        if (threeLayerOptions?.Templates != null)
        {
            items.AddRange(threeLayerOptions.Templates.Select(option =>
                new CleanupItem(UnifiedResourceType.Templates, option.Name)));
        }

        return items;
    }

    /// <summary>
    /// 显示待清理资源清单
    /// </summary>
    private void DisplayCleanupItems(List<CleanupItem> items)
    {
        _consoleDisplay.ShowSubtitle("请选择要清理的配置:");
        _consoleDisplay.ShowSeparator();

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            _consoleDisplay.ShowInfo($"  {i + 1}. {GetLayerIcon(item.Type)} {GetLayerDisplayName(item.Type)} - {item.Name}");
        }

        _consoleDisplay.ShowSeparator();
        _consoleDisplay.ShowInfo("💡 清理说明:");
        _consoleDisplay.ShowInfo("   Images: 同时删除配置目录、同名镜像和同名容器");
        _consoleDisplay.ShowInfo("   Custom: 仅删除自定义配置目录（需二次确认）");
        _consoleDisplay.ShowInfo("   Templates: 不推荐清理（deck start 会自动覆盖更新）");
        _consoleDisplay.ShowInfo("   所有删除操作都需要 y/n 确认");
        _consoleDisplay.WriteLine();
    }

    private static string GetLayerIcon(UnifiedResourceType type) => type switch
    {
        UnifiedResourceType.Images => "🖼️",
        UnifiedResourceType.Custom => "⚙️",
        UnifiedResourceType.Templates => "📦",
        _ => "📁"
    };

    private static string GetLayerDisplayName(UnifiedResourceType type) => type switch
    {
        UnifiedResourceType.Images => "Images",
        UnifiedResourceType.Custom => "Custom",
        UnifiedResourceType.Templates => "Templates",
        _ => "未知"
    };

    /// <summary>
    /// 待清理资源项
    /// </summary>
    private sealed record CleanupItem(UnifiedResourceType Type, string Name);
}
