using Deck.Core.Interfaces;
using Deck.Core.Models;
using Microsoft.Extensions.Logging;
using System.Diagnostics;

namespace Deck.Console.Commands;

/// <summary>
/// Custom配置管理命令 - 替代原config命令
/// 管理.deck/custom/目录中的用户自定义配置
/// </summary>
public class CustomCommand
{
    private readonly IConsoleDisplay _consoleDisplay;
    private readonly IInteractiveSelectionService _interactiveSelection;
    private readonly IDirectoryManagementService _directoryManagement;
    private readonly IFileSystemService _fileSystem;
    private readonly ILoggingService _loggingService;
    private readonly ILogger _logger;

    public CustomCommand(
        IConsoleDisplay consoleDisplay,
        IInteractiveSelectionService interactiveSelection,
        IDirectoryManagementService directoryManagement,
        IFileSystemService fileSystem,
        ILoggingService loggingService)
    {
        _consoleDisplay = consoleDisplay;
        _interactiveSelection = interactiveSelection;
        _directoryManagement = directoryManagement;
        _fileSystem = fileSystem;
        _loggingService = loggingService;
        _logger = _loggingService.GetLogger("Deck.Console.CustomCommand");
    }

    public async Task<bool> ExecuteListAsync()
    {
        try
        {
            _logger.LogInformation("Starting custom list command execution");

            _consoleDisplay.ShowInfo("📋 用户自定义配置列表");
            _consoleDisplay.WriteLine();

            // Get custom configurations using directory management service
            var customConfigs = await GetCustomConfigurationsAsync();

            if (!customConfigs.Any())
            {
                _consoleDisplay.ShowInfo("暂无用户自定义配置");
                _consoleDisplay.ShowInfo("💡 使用 'deck custom create' 创建新配置");
                return true;
            }

            // Display configurations
            for (int i = 0; i < customConfigs.Count; i++)
            {
                var config = customConfigs[i];
                _consoleDisplay.ShowInfo($"  {i + 1,2}. {config.Name}");
            }

            _consoleDisplay.WriteLine();
            _consoleDisplay.ShowInfo("💡 使用以下命令管理配置:");
            _consoleDisplay.ShowInfo("   deck custom create [name] [type]  # 创建新配置");
            _consoleDisplay.ShowInfo("   deck custom edit [name]           # 编辑配置");
            _consoleDisplay.ShowInfo("   deck custom clean                 # 清理配置");

            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Custom list command execution failed");
            _consoleDisplay.ShowError($"❌ 执行失败: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> ExecuteCreateAsync(string? configName, string? envType)
    {
        try
        {
            _logger.LogInformation("Starting custom create command execution");

            _consoleDisplay.ShowInfo("🆕 创建新的自定义配置");

            var options = await _directoryManagement.GetThreeLayerOptionsAsync();
            var templates = options?.Templates.Where(t => t.IsAvailable).ToList() ?? new List<ConfigurationOption>();
            if (templates.Count == 0)
            {
                _consoleDisplay.ShowWarning("暂无可用模板");
                _consoleDisplay.ShowInfo("💡 请先运行 'deck templates update' 同步模板");
                return false;
            }

            var templateFilter = envType?.Trim();
            var candidates = string.IsNullOrEmpty(templateFilter)
                ? templates
                : templates.Where(t => t.Name.StartsWith(templateFilter, StringComparison.OrdinalIgnoreCase)).ToList();

            if (candidates.Count == 0)
            {
                _consoleDisplay.ShowWarning($"未找到匹配环境类型 '{templateFilter}' 的模板");
                _consoleDisplay.ShowInfo($"可用模板: {string.Join(", ", templates.Select(t => t.Name))}");
                return false;
            }

            var template = candidates.Count == 1
                ? candidates[0]
                : await SelectConfigurationAsync(candidates, "请选择用于创建自定义配置的模板");

            if (template == null)
            {
                _consoleDisplay.ShowInfo("已取消创建操作");
                return true;
            }

            var suggestedName = _directoryManagement.GenerateUniqueCustomName(template.Name);
            configName = string.IsNullOrWhiteSpace(configName)
                ? await _interactiveSelection.ShowInputAsync(
                    "请输入自定义配置名称",
                    suggestedName,
                    IsValidConfigName)
                : configName.Trim();

            if (string.IsNullOrWhiteSpace(configName))
            {
                _consoleDisplay.ShowInfo("已取消创建操作");
                return true;
            }

            if (!IsValidConfigName(configName))
            {
                _consoleDisplay.ShowError("配置名称只能包含字母、数字、点、下划线和连字符，且不能是 . 或 ..");
                return false;
            }

            var customPath = _directoryManagement.GetCustomConfigPath(configName);
            if (_fileSystem.DirectoryExists(customPath))
            {
                _consoleDisplay.ShowError($"自定义配置 '{configName}' 已存在: {customPath}");
                return false;
            }

            var created = await _directoryManagement.CreateCustomFromTemplateAsync(
                template.Name,
                configName,
                templateFilter ?? "dev");

            if (!created)
            {
                _consoleDisplay.ShowError($"从模板 '{template.Name}' 创建配置失败");
                return false;
            }

            _consoleDisplay.ShowSuccess($"✅ 已创建自定义配置: {configName}");
            _consoleDisplay.ShowInfo($"   模板: {template.Name}");
            _consoleDisplay.ShowInfo($"   路径: {customPath}");
            _consoleDisplay.ShowInfo("💡 使用 'deck custom edit " + configName + "' 查看配置，使用 'deck start " + configName + "' 构建启动");
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Custom create command execution failed");
            _consoleDisplay.ShowError($"❌ 创建配置失败: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 不依赖模板创建 custom：用于用户没有合适模板、想直接手写容器配置的场景。
    /// </summary>
    public async Task<bool> ExecuteInitAsync(string? configName)
    {
        try
        {
            _consoleDisplay.ShowInfo("🆕 创建独立自定义配置（不使用模板）");
            if (string.IsNullOrWhiteSpace(configName))
            {
                configName = await _interactiveSelection.ShowInputAsync(
                    "请输入配置名称", "my-service", name =>
                        !string.IsNullOrWhiteSpace(name)
                        && name is not ("." or "..")
                        && !name.Any(char.IsWhiteSpace)
                        && !name.Contains('/') && !name.Contains('\\'));
            }
            if (string.IsNullOrWhiteSpace(configName))
            {
                _consoleDisplay.ShowInfo("已取消创建操作");
                return true;
            }

            var created = await _directoryManagement.CreateCustomWithoutTemplateAsync(configName.Trim());
            if (!created)
            {
                _consoleDisplay.ShowError($"❌ 创建失败：名称不合法或配置已存在 '{configName}'");
                return false;
            }

            var customPath = _directoryManagement.GetCustomConfigPath(configName.Trim());
            _consoleDisplay.ShowSuccess($"✅ 已创建独立配置: {configName}");
            _consoleDisplay.ShowInfo($"   路径: {customPath}");
            _consoleDisplay.ShowInfo("💡 已生成最小 Dockerfile / compose.yaml / .env，请按需要改写后执行 deck start");
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Custom init command execution failed");
            _consoleDisplay.ShowError($"❌ 创建配置失败: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> ExecuteEditAsync(string? configName, bool open = false)
    {
        try
        {
            _logger.LogInformation("Starting custom edit command execution");

            _consoleDisplay.ShowInfo("✏️ 编辑自定义配置");

            var customConfigs = await GetCustomConfigurationsAsync();
            var config = await ResolveCustomConfigurationAsync(customConfigs, configName);
            if (config == null)
            {
                if (!string.IsNullOrWhiteSpace(configName))
                {
                    _consoleDisplay.ShowError($"未找到自定义配置: {configName}");
                    return false;
                }

                _consoleDisplay.ShowInfo("已取消编辑操作");
                return true;
            }

            _consoleDisplay.ShowSuccess($"配置目录: {config.Path}");
            _consoleDisplay.WriteLine();

            var requiredFiles = new[] { ".env", "compose.yaml", "Dockerfile" };
            foreach (var fileName in requiredFiles)
            {
                var filePath = Path.Combine(config.Path, fileName);
                var exists = _fileSystem.FileExists(filePath);
                _consoleDisplay.ShowInfo($"  {(exists ? "✅" : "❌")} {filePath}");
            }

            _consoleDisplay.WriteLine();
            if (open)
            {
                var fileToOpen = requiredFiles
                    .Select(fileName => Path.Combine(config.Path, fileName))
                    .FirstOrDefault(_fileSystem.FileExists);
                if (fileToOpen == null)
                {
                    _consoleDisplay.ShowWarning("没有可打开的配置文件（.env、compose.yaml 或 Dockerfile）");
                    return false;
                }

                Process.Start(new ProcessStartInfo(fileToOpen) { UseShellExecute = true });
                _consoleDisplay.ShowInfo($"已使用系统默认程序打开: {fileToOpen}");
            }

            _consoleDisplay.ShowInfo("💡 修改 .env、compose.yaml 或 Dockerfile 后，使用 'deck start " + config.Name + "' 构建启动");
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Custom edit command execution failed");
            _consoleDisplay.ShowError($"❌ 编辑配置失败: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> ExecuteCleanAsync(string? configName = null, bool assumeYes = false)
    {
        try
        {
            _logger.LogInformation("Starting custom clean command execution");

            _consoleDisplay.ShowInfo("🧹 自定义配置清理");

            var customConfigs = await GetCustomConfigurationsAsync();
            if (customConfigs.Count == 0)
            {
                _consoleDisplay.ShowInfo("暂无用户自定义配置需要清理");
                return true;
            }

            var config = await ResolveCustomConfigurationAsync(customConfigs, configName);
            if (config == null)
            {
                if (!string.IsNullOrWhiteSpace(configName))
                {
                    _consoleDisplay.ShowError($"未找到自定义配置: {configName}");
                    return false;
                }

                _consoleDisplay.ShowInfo("已取消清理操作");
                return true;
            }

            if (!IsPathInsideCustomRoot(config.Path))
            {
                _consoleDisplay.ShowError($"配置路径不在 .deck/custom 目录内，已拒绝删除: {config.Path}");
                return false;
            }

            var confirmed = assumeYes || await _interactiveSelection.ShowConfirmationAsync(
                $"确认删除自定义配置 '{config.Name}'？该操作会删除 {config.Path}，且无法撤销。",
                false);

            if (!confirmed)
            {
                _consoleDisplay.ShowInfo("已取消清理操作");
                return true;
            }

            var deleted = await _fileSystem.SafeDeleteDirectoryAsync(config.Path, true);
            if (!deleted)
            {
                _consoleDisplay.ShowError($"删除自定义配置失败: {config.Name}");
                return false;
            }

            _consoleDisplay.ShowSuccess($"✅ 已删除自定义配置: {config.Name}");
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Custom clean command execution failed");
            _consoleDisplay.ShowError($"❌ 清理配置失败: {ex.Message}");
            return false;
        }
    }

    private async Task<ConfigurationOption?> SelectConfigurationAsync(
        List<ConfigurationOption> configurations,
        string prompt)
    {
        var selector = new InteractiveSelector<ConfigurationOption>
        {
            Prompt = prompt,
            Items = configurations,
            AllowMultiple = false,
            Required = false,
            EnableSearch = true
        };

        var result = await _interactiveSelection.ShowSingleSelectionAsync(selector);
        return result.IsCancelled ? null : result.SelectedItem;
    }

    private async Task<ConfigurationOption?> ResolveCustomConfigurationAsync(
        List<ConfigurationOption> configurations,
        string? configName)
    {
        if (!string.IsNullOrWhiteSpace(configName))
        {
            return configurations.FirstOrDefault(c =>
                string.Equals(c.Name, configName, StringComparison.OrdinalIgnoreCase));
        }

        if (configurations.Count == 1)
        {
            return configurations[0];
        }

        return await SelectConfigurationAsync(configurations, "请选择一个自定义配置");
    }

    private static bool IsValidConfigName(string configName)
    {
        if (string.IsNullOrWhiteSpace(configName) || configName is "." or "..")
        {
            return false;
        }

        return configName.Length <= 128 &&
               configName.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_') &&
               !configName.StartsWith('.');
    }

    private bool IsPathInsideCustomRoot(string configPath)
    {
        var customRoot = Path.GetDirectoryName(Path.GetFullPath(_directoryManagement.GetCustomConfigPath("__root__")));
        if (string.IsNullOrEmpty(customRoot))
        {
            return false;
        }

        var fullPath = Path.GetFullPath(configPath);
        var relativePath = Path.GetRelativePath(customRoot, fullPath);
        return relativePath != "." &&
               !Path.IsPathRooted(relativePath) &&
               !string.Equals(relativePath, "..", StringComparison.Ordinal) &&
               !relativePath.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    /// <summary>
    /// 获取自定义配置列表（简化实现）
    /// </summary>
    private async Task<List<ConfigurationOption>> GetCustomConfigurationsAsync()
    {
        try
        {
            // Try to get configurations from directory management service
            // This is a simplified approach for now
            var threeLayerOptions = await _directoryManagement.GetThreeLayerOptionsAsync();
            return threeLayerOptions?.Custom ?? new List<ConfigurationOption>();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to get custom configurations, returning empty list");
            return new List<ConfigurationOption>();
        }
    }
}