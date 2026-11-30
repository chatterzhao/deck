using Deck.Core.Interfaces;
using Deck.Core.Models;
using Deck.Services;
using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace Deck.Console.Commands;

/// <summary>
/// Rm命令 - 容器删除和交互式选择
/// 仅删除能够通过 Deck 元数据或 Compose 标签确认归属的容器。
/// </summary>
public class RmCommand
{
    private readonly IConsoleDisplay _consoleDisplay;
    private readonly IDirectoryManagementService _directoryManagement;
    private readonly IInteractiveSelectionService _interactiveSelection;
    private readonly ILoggingService _loggingService;
    private readonly IContainerEngineFactory _containerEngineFactory;
    private readonly IProcessRunner _processRunner;
    private readonly ILogger _logger;
    private string _engineCommand = "podman";

    public RmCommand(
        IConsoleDisplay consoleDisplay,
        IDirectoryManagementService directoryManagement,
        IInteractiveSelectionService interactiveSelection,
        ILoggingService loggingService,
        IContainerEngineFactory containerEngineFactory,
        IProcessRunner processRunner)
    {
        _consoleDisplay = consoleDisplay;
        _directoryManagement = directoryManagement;
        _interactiveSelection = interactiveSelection;
        _loggingService = loggingService;
        _containerEngineFactory = containerEngineFactory;
        _processRunner = processRunner;
        _logger = _loggingService.GetLogger("Deck.Console.RmCommand");
    }

    /// <summary>
    /// 执行容器删除
    /// </summary>
    public async Task<bool> ExecuteAsync(
        string? containerName = null,
        bool force = false,
        bool all = false,
        bool removeImage = false)
    {
        try
        {
            _logger.LogInformation(
                "Starting rm command execution with container: {Container}, force: {Force}, removeImage: {RemoveImage}, all: {All}",
                containerName ?? "interactive", force, removeImage, all);

            if (all && !string.IsNullOrWhiteSpace(containerName))
            {
                _consoleDisplay.ShowError("--all 不能与容器名称同时使用");
                return false;
            }

            var engine = await _containerEngineFactory.GetPreferredEngineAsync()
                ?? throw new InvalidOperationException("没有可用的容器引擎");
            _engineCommand = engine.Type switch
            {
                ContainerEngineType.Docker => "docker",
                ContainerEngineType.Podman => "podman",
                _ => throw new InvalidOperationException("没有可用的容器引擎")
            };

            if (all)
            {
                return await RemoveAllContainersAsync(force, removeImage);
            }

            if (!string.IsNullOrWhiteSpace(containerName))
            {
                return await RemoveSpecificContainerAsync(containerName.Trim(), force, removeImage);
            }

            return await RemoveContainerInteractiveAsync(force, removeImage);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Rm command execution failed");
            _consoleDisplay.ShowError($"❌ 删除容器失败: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 交互式删除容器
    /// </summary>
    private async Task<bool> RemoveContainerInteractiveAsync(bool force, bool removeImage)
    {
        _consoleDisplay.ShowInfo("🗑️ 容器删除 - 交互式选择");
        _consoleDisplay.WriteLine();

        var containers = await GetRemovableContainersAsync();

        if (!containers.Any())
        {
            _consoleDisplay.ShowInfo("📋 当前无可删除的 Deck 容器");
            _consoleDisplay.ShowInfo("💡 只能删除已停止、已创建或能够确认 Deck 归属的容器");
            return true;
        }

        _consoleDisplay.ShowInfo($"找到 {containers.Count} 个可删除的容器:");
        _consoleDisplay.WriteLine();

        var selectionOptions = containers.Select(c => new SelectableOption
        {
            Value = c.ContainerName,
            DisplayName = FormatContainerForSelection(c),
            Description = GetContainerDescription(c)
        }).ToList();

        if (containers.Count > 1)
        {
            selectionOptions.Add(new SelectableOption
            {
                Value = "cleanup-old",
                DisplayName = "🧹 智能清理 - 保留最新容器，删除旧版本",
                Description = "按项目分组，每个项目保留最新的容器"
            });

            selectionOptions.Add(new SelectableOption
            {
                Value = "remove-all-stopped",
                DisplayName = "🗑️ 删除所有已停止的 Deck 容器",
                Description = "删除所有状态为已停止的 Deck 容器"
            });
        }

        selectionOptions.Add(new SelectableOption
        {
            Value = "cancel",
            DisplayName = "❌ 取消删除",
            Description = "退出删除操作"
        });

        var selector = new InteractiveSelector<SelectableOption>
        {
            Prompt = "请选择要删除的容器:",
            Items = selectionOptions,
            AllowMultiple = true
        };

        var result = await _interactiveSelection.ShowMultipleSelectionAsync(selector);

        if (result.IsCancelled)
        {
            _consoleDisplay.ShowInfo("❌ 用户取消删除操作");
            return true;
        }

        var selectedOptions = result.SelectedItems;
        if (!selectedOptions.Any())
        {
            return true;
        }

        return await ProcessRemovalSelectionsAsync(selectedOptions, containers, force, removeImage);
    }

    /// <summary>
    /// 处理删除选择
    /// </summary>
    private async Task<bool> ProcessRemovalSelectionsAsync(
        List<SelectableOption> selections,
        List<RemovableContainer> containers,
        bool force,
        bool removeImage)
    {
        var allSuccess = true;

        foreach (var selection in selections)
        {
            switch (selection.Value)
            {
                case "cleanup-old":
                    allSuccess &= await SmartCleanupContainersAsync(containers, force, removeImage);
                    break;

                case "remove-all-stopped":
                    var stoppedContainers = containers.Where(c => c.Status == ContainerStatus.Stopped).ToList();
                    allSuccess &= await RemoveMultipleContainersAsync(stoppedContainers, force, removeImage);
                    break;

                default:
                    var container = containers.FirstOrDefault(c => c.ContainerName == selection.Value);
                    if (container != null)
                    {
                        allSuccess &= await RemoveContainerAsync(container, force, removeImage);
                    }
                    break;
            }
        }

        return allSuccess;
    }

    /// <summary>
    /// 智能清理容器 - 基于deck-shell的clean_old_images逻辑
    /// </summary>
    private async Task<bool> SmartCleanupContainersAsync(
        List<RemovableContainer> containers,
        bool force,
        bool removeImage)
    {
        try
        {
            _consoleDisplay.ShowInfo("🧹 开始智能清理...");

            var groupedContainers = containers
                .GroupBy(c => GetProjectPrefix(c.Name))
                .ToList();

            var allSuccess = true;
            var totalRemoved = 0;

            foreach (var group in groupedContainers)
            {
                var projectContainers = group.OrderByDescending(c => c.CreatedTime).ToList();

                if (projectContainers.Count <= 1)
                {
                    continue;
                }

                var containersToRemove = projectContainers.Skip(1).ToList();

                _consoleDisplay.ShowInfo($"📦 项目 '{group.Key}': 保留最新容器，删除 {containersToRemove.Count} 个旧容器");

                foreach (var container in containersToRemove)
                {
                    if (await RemoveContainerAsync(container, force, removeImage, false))
                    {
                        totalRemoved++;
                    }
                    else
                    {
                        allSuccess = false;
                    }
                }
            }

            if (totalRemoved > 0)
            {
                _consoleDisplay.ShowSuccess($"🎉 智能清理完成，已删除 {totalRemoved} 个容器");
            }
            else
            {
                _consoleDisplay.ShowInfo("✨ 无需清理，所有项目都只有最新容器");
            }

            return allSuccess;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Smart cleanup failed");
            _consoleDisplay.ShowError($"❌ 智能清理失败: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 删除指定名称的容器
    /// </summary>
    private async Task<bool> RemoveSpecificContainerAsync(
        string containerName,
        bool force,
        bool removeImage)
    {
        var containers = await GetRemovableContainersAsync();
        var container = containers.FirstOrDefault(c =>
            c.ContainerName.Equals(containerName, StringComparison.OrdinalIgnoreCase) ||
            c.Name.Equals(containerName, StringComparison.OrdinalIgnoreCase));

        if (container == null)
        {
            _consoleDisplay.ShowError($"❌ 容器 '{containerName}' 未找到、不可删除或不属于当前 Deck 项目");
            _consoleDisplay.ShowInfo("💡 使用 'deck ps' 查看可用容器");
            _consoleDisplay.ShowInfo("💡 只能删除已停止或已创建状态的 Deck 容器");
            return false;
        }

        if (!force)
        {
            var confirmed = await _interactiveSelection.ShowConfirmationAsync(
                $"确认删除容器 '{container.ContainerName}'？",
                false);
            if (!confirmed)
            {
                _consoleDisplay.ShowInfo("已取消删除操作");
                return true;
            }
        }

        return await RemoveContainerAsync(container, force, removeImage);
    }

    /// <summary>
    /// 删除所有可删除的 Deck 容器
    /// </summary>
    private async Task<bool> RemoveAllContainersAsync(bool force, bool removeImage)
    {
        _consoleDisplay.ShowWarning("⚠️ 即将删除所有已停止或已创建的 Deck 容器！");

        if (!force)
        {
            var options = new List<SelectableOption>
            {
                new() { Value = "yes", DisplayName = "是 - 删除所有可删除的 Deck 容器" },
                new() { Value = "no", DisplayName = "否 - 取消删除" }
            };

            var selector = new InteractiveSelector<SelectableOption>
            {
                Prompt = "确定要删除所有可删除的 Deck 容器吗？",
                Items = options
            };

            var confirmation = await _interactiveSelection.ShowSingleSelectionAsync(selector);

            if (confirmation.IsCancelled || confirmation.SelectedItem?.Value != "yes")
            {
                _consoleDisplay.ShowInfo("❌ 用户取消删除操作");
                return true;
            }
        }

        var containers = await GetRemovableContainersAsync();
        return await RemoveMultipleContainersAsync(containers, force, removeImage);
    }

    /// <summary>
    /// 删除多个容器
    /// </summary>
    private async Task<bool> RemoveMultipleContainersAsync(
        List<RemovableContainer> containers,
        bool force,
        bool removeImage)
    {
        if (!containers.Any())
        {
            _consoleDisplay.ShowInfo("📋 无 Deck 容器需要删除");
            return true;
        }

        var allSuccess = true;
        var successCount = 0;

        foreach (var container in containers)
        {
            if (await RemoveContainerAsync(container, force, removeImage, false))
            {
                successCount++;
            }
            else
            {
                allSuccess = false;
            }
        }

        _consoleDisplay.ShowInfo($"📊 删除结果: {successCount}/{containers.Count} 个容器已删除");

        if (allSuccess)
        {
            _consoleDisplay.ShowSuccess("🎉 所有容器删除成功");
        }
        else
        {
            _consoleDisplay.ShowWarning("⚠️ 部分容器删除失败");
        }

        return allSuccess;
    }

    /// <summary>
    /// 删除单个容器
    /// </summary>
    private async Task<bool> RemoveContainerAsync(
        RemovableContainer container,
        bool force,
        bool removeImage,
        bool showIndividualResult = true)
    {
        try
        {
            if (showIndividualResult)
            {
                _consoleDisplay.ShowInfo($"🗑️ 删除容器: {container.Name}");
            }

            if (container.Status == ContainerStatus.Running)
            {
                _consoleDisplay.ShowInfo("  ⏹️  容器正在运行，先停止...");
                var stopSuccess = await ExecuteCommandAsync($"stop {container.ContainerName}");

                if (!stopSuccess && !force)
                {
                    _consoleDisplay.ShowError($"  ❌ 无法停止容器 {container.ContainerName}");
                    return false;
                }
            }

            var removeCommand = force
                ? $"rm -f {container.ContainerName}"
                : $"rm {container.ContainerName}";

            var removeSuccess = await ExecuteCommandAsync(removeCommand);

            if (!removeSuccess)
            {
                _consoleDisplay.ShowError($"  ❌ 无法删除容器 {container.ContainerName}");
                return false;
            }

            // 关联镜像删除是显式 opt-in；不加 -f，避免删除仍被其他容器使用的镜像。
            if (removeImage &&
                !string.IsNullOrWhiteSpace(container.ImageName) &&
                container.ImageName != "<none>")
            {
                _consoleDisplay.ShowInfo("  🖼️ 删除关联镜像...");
                if (!await ExecuteCommandAsync($"rmi {container.ImageName}"))
                {
                    _consoleDisplay.ShowError($"  ❌ 容器已删除，但关联镜像删除失败: {container.ImageName}");
                    return false;
                }
            }

            if (showIndividualResult)
            {
                _consoleDisplay.ShowSuccess($"  ✅ 容器 {container.Name} 删除成功");
            }

            _logger.LogInformation("Container removed successfully: {Container}", container.ContainerName);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to remove container: {Container}", container.ContainerName);
            _consoleDisplay.ShowError($"  ❌ 删除容器失败: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 获取可删除的 Deck 容器列表。查询失败时抛出异常，不能当作空 inventory。
    /// </summary>
    private async Task<List<RemovableContainer>> GetRemovableContainersAsync()
    {
        var knownProjects = await GetDeckProjectNamesAsync();
        var result = await _processRunner.RunAsync(
            _engineCommand,
            "ps -a --format \"{{json .}}\"",
            CancellationToken.None);

        if (!result.IsSuccess)
        {
            var error = string.IsNullOrWhiteSpace(result.StandardError)
                ? $"引擎命令失败（退出码 {result.ExitCode}）"
                : result.StandardError.Trim();
            throw new InvalidOperationException($"无法查询容器列表: {error}");
        }

        var containers = new List<RemovableContainer>();
        foreach (var line in result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var container = ParseContainer(line.Trim(), knownProjects);
            if (container is { Status: not ContainerStatus.Running })
            {
                containers.Add(container);
            }
        }

        return containers.OrderBy(c => c.Name).ThenByDescending(c => c.CreatedTime).ToList();
    }

    private async Task<HashSet<string>> GetDeckProjectNamesAsync()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var images = await _directoryManagement.GetImagesAsync() ?? new List<ConfigurationOption>();

        foreach (var image in images)
        {
            AddProjectName(names, image.Name);
            AddProjectName(names, image.Metadata?.ContainerName);

            if (image.Metadata?.RuntimeVariables != null &&
                image.Metadata.RuntimeVariables.TryGetValue("PROJECT_NAME", out var projectName))
            {
                AddProjectName(names, projectName);
            }

            if (!string.IsNullOrWhiteSpace(image.Path))
            {
                var envPath = Path.Combine(image.Path, ".env");
                if (File.Exists(envPath))
                {
                    foreach (var envLine in await File.ReadAllLinesAsync(envPath))
                    {
                        var trimmed = envLine.Trim();
                        if (trimmed.StartsWith("PROJECT_NAME=", StringComparison.OrdinalIgnoreCase))
                        {
                            AddProjectName(names, trimmed["PROJECT_NAME=".Length..].Trim().Trim('"', '\''));
                        }
                    }
                }
            }
        }

        return names;
    }

    private static void AddProjectName(HashSet<string> names, string? projectName)
    {
        if (!string.IsNullOrWhiteSpace(projectName))
        {
            names.Add(projectName.Trim());
        }
    }

    private static RemovableContainer? ParseContainer(string json, HashSet<string> knownProjects)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        var containerName = GetJsonString(root, "Names");
        if (string.IsNullOrWhiteSpace(containerName))
        {
            throw new JsonException("容器列表记录缺少 Names 字段");
        }

        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetProperty("Labels", out var labelsElement) &&
            labelsElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var label in labelsElement.EnumerateObject())
            {
                labels[label.Name] = label.Value.GetString() ?? string.Empty;
            }
        }

        if (!IsDeckOwned(containerName, labels, knownProjects))
        {
            return null;
        }

        var status = GetJsonString(root, "Status") ?? GetJsonString(root, "State") ?? string.Empty;
        var createdAt = GetJsonString(root, "CreatedAt") ?? string.Empty;

        return new RemovableContainer
        {
            Name = ExtractProjectName(containerName),
            ContainerName = containerName,
            ImageName = GetJsonString(root, "Image") ?? string.Empty,
            Status = ParseContainerStatus(status),
            CreatedTime = ParseCreatedTime(createdAt)
        };
    }

    private static string? GetJsonString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property))
        {
            return null;
        }

        return property.ValueKind switch
        {
            JsonValueKind.String => property.GetString(),
            JsonValueKind.Array when property.GetArrayLength() > 0 && property[0].ValueKind == JsonValueKind.String
                => property[0].GetString(),
            JsonValueKind.Number => property.GetRawText(),
            _ => null
        };
    }

    private static bool IsDeckOwned(
        string containerName,
        Dictionary<string, string> labels,
        HashSet<string> knownProjects)
    {
        string[] projectLabels =
        [
            "deck.project",
            "com.docker.compose.project",
            "io.podman.compose.project"
        ];

        foreach (var labelName in projectLabels)
        {
            if (labels.TryGetValue(labelName, out var project) && knownProjects.Contains(project))
            {
                return true;
            }
        }

        if (knownProjects.Contains(containerName))
        {
            return true;
        }

        return knownProjects.Any(project =>
            containerName.Equals("deck_" + project, StringComparison.OrdinalIgnoreCase) ||
            containerName.StartsWith("deck_" + project + "-", StringComparison.OrdinalIgnoreCase) ||
            containerName.StartsWith(project + "-", StringComparison.OrdinalIgnoreCase) ||
            containerName.StartsWith(project + "_", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 执行命令并返回是否成功
    /// </summary>
    private async Task<bool> ExecuteCommandAsync(string arguments)
    {
        var result = await _processRunner.RunAsync(_engineCommand, arguments, CancellationToken.None);
        if (!result.IsSuccess)
        {
            _logger.LogWarning("引擎命令失败: {Engine} {Arguments}: {Error}",
                _engineCommand, arguments, result.StandardError);
        }

        return result.IsSuccess;
    }

    /// <summary>
    /// 解析容器状态
    /// </summary>
    private static ContainerStatus ParseContainerStatus(string status)
    {
        if (status.Contains("up", StringComparison.OrdinalIgnoreCase) ||
            status.Contains("running", StringComparison.OrdinalIgnoreCase))
            return ContainerStatus.Running;
        if (status.Contains("exited", StringComparison.OrdinalIgnoreCase) ||
            status.Contains("stopped", StringComparison.OrdinalIgnoreCase))
            return ContainerStatus.Stopped;
        if (status.Contains("created", StringComparison.OrdinalIgnoreCase))
            return ContainerStatus.Created;

        return ContainerStatus.Unknown;
    }

    /// <summary>
    /// 解析创建时间
    /// </summary>
    private static DateTime ParseCreatedTime(string createdAt)
    {
        if (string.IsNullOrWhiteSpace(createdAt))
        {
            return DateTime.MinValue;
        }

        if (DateTime.TryParse(createdAt, out var date))
        {
            return date;
        }

        if (long.TryParse(createdAt, out var unixValue))
        {
            try
            {
                return unixValue > 1_000_000_000_000
                    ? DateTimeOffset.FromUnixTimeMilliseconds(unixValue / 1_000_000).DateTime
                    : DateTimeOffset.FromUnixTimeSeconds(unixValue).DateTime;
            }
            catch (ArgumentOutOfRangeException)
            {
                return DateTime.MinValue;
            }
        }

        return DateTime.MinValue;
    }

    /// <summary>
    /// 从容器名称提取项目名称
    /// </summary>
    private static string ExtractProjectName(string containerName)
    {
        var parts = containerName.Split('-');
        if (parts.Length > 1 && parts.Last().All(char.IsDigit) && parts.Last().Length == 8)
        {
            return string.Join("-", parts.Take(parts.Length - 1));
        }

        return containerName;
    }

    private static string GetProjectPrefix(string name)
    {
        return name.Split('-').FirstOrDefault() ?? name;
    }

    private static string FormatContainerForSelection(RemovableContainer container)
    {
        var statusIcon = container.Status switch
        {
            ContainerStatus.Stopped => "🟡",
            ContainerStatus.Created => "🔵",
            _ => "⚪"
        };

        var timeInfo = container.CreatedTime == DateTime.MinValue
            ? "Unknown"
            : container.CreatedTime.ToString("MM-dd HH:mm");

        return $"{statusIcon} {container.Name} ({container.Status}, {timeInfo})";
    }

    private static string GetContainerDescription(RemovableContainer container)
    {
        return $"容器名: {container.ContainerName}, 镜像: {container.ImageName}";
    }
}

/// <summary>
/// 可删除的容器信息
/// </summary>
public class RemovableContainer
{
    public string Name { get; set; } = string.Empty;
    public string ContainerName { get; set; } = string.Empty;
    public string ImageName { get; set; } = string.Empty;
    public ContainerStatus Status { get; set; }
    public DateTime CreatedTime { get; set; }
}
