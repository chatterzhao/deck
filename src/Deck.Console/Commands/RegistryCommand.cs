using Deck.Core.Interfaces;
using Deck.Core.Models;
using Microsoft.Extensions.Logging;

namespace Deck.Console.Commands;

/// <summary>
/// 容器镜像源测试与配置命令
/// </summary>
public class RegistryCommand
{
    private readonly IConsoleDisplay _consoleDisplay;
    private readonly IRegistryMirrorService _registryMirrorService;
    private readonly IConfigurationService _configurationService;
    private readonly IInteractiveSelectionService _interactiveSelection;
    private readonly IUserInteractionPolicy _interactionPolicy;
    private readonly ILoggingService _loggingService;
    private readonly ILogger _logger;

    public RegistryCommand(
        IConsoleDisplay consoleDisplay,
        IRegistryMirrorService registryMirrorService,
        IConfigurationService configurationService,
        IInteractiveSelectionService interactiveSelection,
        IUserInteractionPolicy interactionPolicy,
        ILoggingService loggingService)
    {
        _consoleDisplay = consoleDisplay;
        _registryMirrorService = registryMirrorService;
        _configurationService = configurationService;
        _interactiveSelection = interactiveSelection;
        _interactionPolicy = interactionPolicy;
        _loggingService = loggingService;
        _logger = _loggingService.GetLogger("Deck.Console.Registry");
    }

    public async Task<bool> ExecuteTestAsync()
    {
        try
        {
            _consoleDisplay.ShowInfo("🌐 正在测试国内 Docker Hub 镜像源...");
            var results = await _registryMirrorService.TestAsync();
            DisplayResults(results);

            if (results.All(result => !result.IsAvailable))
            {
                _consoleDisplay.ShowWarning("没有可用镜像源，请检查网络或使用 deck registry configure <自定义源>");
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Registry mirror test failed");
            _consoleDisplay.ShowError($"镜像源测试失败: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> ExecuteStatusAsync()
    {
        try
        {
            var config = await _configurationService.GetConfigAsync();
            var kiriMirrors = await _registryMirrorService.GetKiriMirrorsAsync();

            _consoleDisplay.ShowInfo("📦 当前镜像源配置");
            _consoleDisplay.ShowInfo($"   项目首选: {config.Registry?.PreferredMirror ?? "未配置"}");
            _consoleDisplay.ShowInfo($"   自动优化: {config.Registry?.AutoOptimize ?? false}");
            _consoleDisplay.ShowInfo(kiriMirrors.Count == 0
                ? "   Kiri: 未配置 registry-mirrors"
                : $"   Kiri: {string.Join(", ", kiriMirrors)}");
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Registry status failed");
            _consoleDisplay.ShowError($"读取镜像源配置失败: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> ExecuteConfigureAsync(
        string? mirror,
        bool assumeYes = false,
        bool nonInteractive = false)
    {
        try
        {
            _interactionPolicy.AssumeYes = assumeYes;
            _interactionPolicy.NonInteractive = nonInteractive;

            if (!_interactionPolicy.CanPrompt && !assumeYes)
            {
                _consoleDisplay.ShowError("非交互模式下需要 --yes 才能配置镜像源");
                return false;
            }

            _consoleDisplay.ShowInfo("🌐 正在选择可用镜像源...");
            var candidates = _registryMirrorService.GetCandidates()
                .GroupBy(candidate => ToRegistryHost(candidate.Url), StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .ToList();
            if (!string.IsNullOrWhiteSpace(mirror) &&
                candidates.All(candidate => !string.Equals(ToRegistryHost(candidate.Url), ToRegistryHost(mirror), StringComparison.OrdinalIgnoreCase)))
            {
                candidates.Add(new RegistryMirrorCandidate("自定义", mirror));
            }

            var results = await _registryMirrorService.TestAsync(candidates);
            DisplayResults(results);
            var available = results.Where(result => result.IsAvailable).ToList();
            if (available.Count == 0)
            {
                _consoleDisplay.ShowError("没有可用镜像源，未修改任何配置");
                return false;
            }

            if (!string.IsNullOrWhiteSpace(mirror) &&
                available.All(result => !string.Equals(ToRegistryHost(result.Candidate.Url), ToRegistryHost(mirror), StringComparison.OrdinalIgnoreCase)))
            {
                _consoleDisplay.ShowError($"指定镜像源当前不可用: {mirror}");
                return false;
            }

            RegistryMirrorTestResult selected;
            if (!string.IsNullOrWhiteSpace(mirror))
            {
                selected = available.First(result =>
                    string.Equals(ToRegistryHost(result.Candidate.Url), ToRegistryHost(mirror), StringComparison.OrdinalIgnoreCase));
            }
            else if (_interactionPolicy.CanPrompt)
            {
                var options = available.Select(result => new SelectableOption
                {
                    Value = result.Candidate.Url,
                    DisplayName = result.Candidate.Name,
                    Description = $"{result.ResponseTimeMs} ms"
                }).ToList();
                var selection = await _interactiveSelection.ShowSingleSelectionAsync(new InteractiveSelector<SelectableOption>
                {
                    Prompt = "请选择首选镜像源",
                    Items = options
                });
                if (selection.IsCancelled || selection.SelectedItem == null)
                {
                    _consoleDisplay.ShowInfo("已取消配置");
                    return true;
                }

                selected = available.First(result => result.Candidate.Url == selection.SelectedItem.Value);
            }
            else
            {
                selected = available[0];
            }

            if (!assumeYes && !await _interactiveSelection.ShowConfirmationAsync(
                    $"确认使用 {selected.Candidate.Name} ({selected.Candidate.Url})？", false))
            {
                _consoleDisplay.ShowInfo("已取消配置");
                return true;
            }

            var selectedHost = ToRegistryHost(selected.Candidate.Url);
            var mirrorHosts = new[] { selectedHost }
                .Concat(available
                    .Select(result => ToRegistryHost(result.Candidate.Url))
                    .Where(host => !string.Equals(host, selectedHost, StringComparison.OrdinalIgnoreCase)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var kiriConfigPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".kiri",
                "daemon.json");
            await _registryMirrorService.ConfigureKiriAsync(kiriConfigPath, mirrorHosts);

            var config = await _configurationService.GetConfigAsync();
            config.Registry ??= new RegistryConfig();
            config.Registry.PreferredMirror = ToRegistryHost(selected.Candidate.Url);
            config.Registry.Mirrors = mirrorHosts.ToList();
            config.Registry.AutoOptimize = true;
            await _configurationService.SaveConfigAsync(config);

            _consoleDisplay.ShowSuccess($"✅ 首选镜像源已设置为: {config.Registry.PreferredMirror}");
            _consoleDisplay.ShowInfo($"   Kiri 配置: {kiriConfigPath}");
            _consoleDisplay.ShowInfo("💡 模板构建会通过 DOCKER_REGISTRY 使用该源；旧版 Kiri 也可直接拉取 mirror/library/image");
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Registry configure failed");
            _consoleDisplay.ShowError($"镜像源配置失败: {ex.Message}");
            return false;
        }
    }

    private void DisplayResults(IReadOnlyList<RegistryMirrorTestResult> results)
    {
        foreach (var result in results)
        {
            var status = result.IsAvailable ? "✅" : "❌";
            var detail = result.IsAvailable ? $"{result.ResponseTimeMs} ms" : result.ErrorMessage ?? $"HTTP {result.StatusCode}";
            _consoleDisplay.ShowInfo($"  {status} {result.Candidate.Name}: {result.Candidate.Url} ({detail})");
        }
    }

    private static string ToRegistryHost(string mirror)
    {
        var value = mirror.Trim().TrimEnd('/');
        if (!value.Contains("://", StringComparison.Ordinal))
        {
            value = "https://" + value;
        }

        return Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri.Authority : value;
    }
}
