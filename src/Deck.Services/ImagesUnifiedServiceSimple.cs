#pragma warning disable CS1998 // 异步方法缺少await运算符
using Deck.Core.Interfaces;
using Deck.Core.Models;
using Microsoft.Extensions.Logging;

namespace Deck.Services;

/// <summary>
/// 三层统一管理服务 - 简化版本实现（用于快速验证）
/// </summary>
public class ImagesUnifiedServiceSimple : IImagesUnifiedService
{
    private readonly ILogger<ImagesUnifiedServiceSimple> _logger;
    private readonly IFileSystemService _fileSystemService;
    private readonly IResourceCleanupService _resourceCleanupService;

    // 三层目录路径
    private readonly string _imagesDirectory = ".deck/images";
    private readonly string _customDirectory = ".deck/custom";
    private readonly string _templatesDirectory = ".deck/templates";

    public ImagesUnifiedServiceSimple(
        ILogger<ImagesUnifiedServiceSimple> logger,
        IFileSystemService fileSystemService,
        IResourceCleanupService resourceCleanupService)
    {
        _logger = logger;
        _fileSystemService = fileSystemService;
        _resourceCleanupService = resourceCleanupService;
    }

    public async Task<UnifiedResourceList> GetUnifiedResourceListAsync(string? environmentType = null)
    {
        _logger.LogDebug("获取三层统一资源列表，环境类型过滤: {EnvironmentType}", environmentType ?? "无");

        var result = new UnifiedResourceList();

        // 获取Images层资源
        result.Images = GetImagesResources();
        
        // 获取Custom层资源  
        result.Custom = GetCustomResources();
        
        // 获取Templates层资源（包括内置模板）
        result.Templates = GetTemplatesResources();

        // 应用环境类型过滤
        if (!string.IsNullOrEmpty(environmentType) && environmentType != "unknown")
        {
            result = result.FilterByEnvironmentType(environmentType);
        }

        _logger.LogInformation("获取到资源统计: Images={ImagesCount}, Custom={CustomCount}, Templates={TemplatesCount}",
            result.Images.Count, result.Custom.Count, result.Templates.Count);

        return result;
    }

    public Task<Dictionary<string, ResourceRelationship>> GetResourceRelationshipsAsync()
    {
        _logger.LogDebug("获取资源关联关系映射");
        var relationships = new Dictionary<string, ResourceRelationship>();
        
        // 简化实现：暂时返回空关系
        return Task.FromResult(relationships);
    }

    public async Task<UnifiedResourceDetail?> GetResourceDetailAsync(UnifiedResourceType resourceType, string resourceName)
    {
        _logger.LogDebug("获取资源详细信息: {ResourceType}/{ResourceName}", resourceType, resourceName);

        var resourcePath = GetResourcePath(resourceType, resourceName);
        if (string.IsNullOrEmpty(resourcePath) || !_fileSystemService.DirectoryExists(resourcePath))
        {
            _logger.LogWarning("资源目录不存在: {ResourcePath}", resourcePath);
            return null;
        }

        var resource = CreateUnifiedResource(resourceType, resourceName, resourcePath);
        var configStatus = GetConfigurationStatus(resourcePath);
        var fileSystemInfo = await GetFileSystemInfoAsync(resourcePath);

        return new UnifiedResourceDetail
        {
            Resource = resource,
            ConfigurationStatus = configStatus,
            FileSystemInfo = fileSystemInfo
        };
    }

    public async Task<List<CleaningOption>> GetCleaningOptionsAsync(int keepCount = 3)
    {
        if (keepCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(keepCount), "保留数量必须大于等于 0");
        }

        _logger.LogDebug("获取三层清理选项，保留数量: {KeepCount}", keepCount);

        var options = new List<CleaningOption>();

        // Images清理选项
        var imagesCount = _fileSystemService.DirectoryExists(_imagesDirectory)
            ? Directory.GetDirectories(_imagesDirectory).Length
            : 0;

        if (imagesCount > 0)
        {
            // 选择性清理：按目录名逐个清理（容器 + 镜像 + 配置目录）
            options.Add(new CleaningOption
            {
                Id = "images_selective",
                DisplayName = "选择性清理（按目录名选择）",
                Description = "列出 .deck/images/ 下的目录名，输入序号后一次性清理对应的容器、镜像和配置目录",
                ResourceType = UnifiedResourceType.Images,
                Strategy = CleaningStrategy.DeleteSpecific,
                WarningLevel = ConfirmationLevel.High,
                EstimatedCount = imagesCount
            });

            // 清理旧镜像：每个前缀保留最新 N 个
            options.Add(new CleaningOption
            {
                Id = "images_keep_latest",
                DisplayName = $"清理旧镜像（保留最新{keepCount}个）",
                Description = $"删除每个前缀下的旧镜像，每个前缀保留最新的{keepCount}个镜像",
                ResourceType = UnifiedResourceType.Images,
                Strategy = CleaningStrategy.KeepLatestN,
                WarningLevel = ConfirmationLevel.Medium,
                EstimatedCount = Math.Max(0, imagesCount - keepCount),
                Parameters = new Dictionary<string, object> { ["keepCount"] = keepCount }
            });
        }

        // Templates智能提示
        options.Add(new CleaningOption
        {
            Id = "templates_smart_suggestion",
            DisplayName = "Templates清理建议",
            Description = "提供Templates管理的智能建议和替代方案",
            ResourceType = UnifiedResourceType.Templates,
            Strategy = CleaningStrategy.SmartSuggestion,
            WarningLevel = ConfirmationLevel.Low,
            EstimatedCount = 0
        });

        return options;
    }

    public async Task<CleaningResult> ExecuteCleaningAsync(CleaningOption cleaningOption, Func<string, Task<bool>>? confirmationCallback = null)
    {
        _logger.LogInformation("执行清理操作: {CleaningOptionId}", cleaningOption.Id);

        var result = new CleaningResult();

        var targets = ResolveCleaningTargets(cleaningOption);
        if (targets.Count == 0)
        {
            result.IsSuccess = true;
            result.CleanedResources.Add("没有需要清理的资源");
            return result;
        }

        if (confirmationCallback != null)
        {
            var confirmed = await confirmationCallback(BuildConfirmationMessage(cleaningOption, targets));
            if (!confirmed)
            {
                result.IsSuccess = true;
                result.CleanedResources.Add("用户已取消清理操作");
                return result;
            }
        }

        var cleanedCount = 0;
        var errors = new List<string>();

        foreach (var target in targets)
        {
            var cleanupResult = await _resourceCleanupService.CleanupAsync(new ResourceCleanupRequest
            {
                ResourceType = cleaningOption.ResourceType,
                ResourceName = target,
                ConfigOnly = GetBooleanParameter(cleaningOption, "configOnly"),
                DryRun = GetBooleanParameter(cleaningOption, "dryRun")
            });

            result.CleanedResources.AddRange(cleanupResult.Details);

            if (cleanupResult.IsSuccess)
            {
                cleanedCount++;
                result.CleanedResources.Add($"✅ 已清理: {target}");
            }
            else
            {
                errors.AddRange(cleanupResult.Errors);
                result.CleanedResources.AddRange(cleanupResult.Errors.Select(error => $"❌ {error}"));
            }
        }

        result.CleanedCount = cleanedCount;
        result.IsSuccess = errors.Count == 0;
        if (!result.IsSuccess)
        {
            result.ErrorMessage = string.Join("; ", errors);
        }

        return result;
    }

    public async Task<ResourceValidationResult> ValidateResourceAsync(UnifiedResourceType resourceType, string resourceName)
    {
        _logger.LogDebug("验证资源: {ResourceType}/{ResourceName}", resourceType, resourceName);

        var result = new ResourceValidationResult { IsValid = true };
        var resourcePath = GetResourcePath(resourceType, resourceName);

        if (string.IsNullOrEmpty(resourcePath) || !_fileSystemService.DirectoryExists(resourcePath))
        {
            result.ValidationErrors.Add($"资源目录不存在: {resourcePath}");
            result.IsValid = false;
            return result;
        }

        // 检查配置文件完整性
        var configStatus = GetConfigurationStatus(resourcePath);
        result.ConfigurationStatus = configStatus;

        if (!configStatus.IsComplete)
        {
            result.ValidationErrors.AddRange(configStatus.MissingFiles.Select(f => $"缺少必需文件: {f}"));
            result.IsValid = false;
        }

        return result;
    }

    #region Private Helper Methods

    /// <summary>
    /// 解析清理选项对应的待清理资源名列表
    /// </summary>
    private List<string> ResolveCleaningTargets(CleaningOption cleaningOption)
    {
        if (cleaningOption.ResourceType != UnifiedResourceType.Images)
        {
            return new List<string>();
        }

        return cleaningOption.Strategy switch
        {
            CleaningStrategy.DeleteSpecific => ResolveSpecificTargets(cleaningOption),
            CleaningStrategy.KeepLatestN => ResolveKeepLatestTargets(GetKeepCount(cleaningOption)),
            _ => new List<string>()
        };
    }

    private static bool GetBooleanParameter(CleaningOption cleaningOption, string key)
    {
        return cleaningOption.Parameters.TryGetValue(key, out var value) && value is true;
    }

    /// <summary>
    /// 获取清理选项中的保留数量
    /// </summary>
    private static int GetKeepCount(CleaningOption cleaningOption)
    {
        if (cleaningOption.Parameters.TryGetValue("keepCount", out var value))
        {
            if (value is int intValue)
            {
                return intValue;
            }

            if (value is string stringValue && int.TryParse(stringValue, out var parsed))
            {
                return parsed;
            }
        }

        return 3;
    }

    /// <summary>
    /// 解析"选择性清理"指定的资源名
    /// </summary>
    private static List<string> ResolveSpecificTargets(CleaningOption cleaningOption)
    {
        var targets = new List<string>();

        if (cleaningOption.Parameters.TryGetValue("resourceNames", out var namesValue) &&
            namesValue is IEnumerable<string> names)
        {
            targets.AddRange(names);
        }

        if (cleaningOption.Parameters.TryGetValue("resourceName", out var nameValue) &&
            nameValue is string name && !string.IsNullOrWhiteSpace(name))
        {
            targets.Add(name);
        }

        return targets
            .Where(target => !string.IsNullOrWhiteSpace(target))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// 计算"保留最新 N 个"策略下需要清理的资源名
    /// </summary>
    private List<string> ResolveKeepLatestTargets(int keepCount)
    {
        var targets = new List<string>();

        if (!_fileSystemService.DirectoryExists(_imagesDirectory))
        {
            return targets;
        }

        var groups = Directory.GetDirectories(_imagesDirectory)
            .Select(directory => new
            {
                Name = Path.GetFileName(directory),
                CreatedAt = GetDirectoryCreationTime(directory)
            })
            .GroupBy(item => ExtractImagePrefix(item.Name));

        foreach (var group in groups)
        {
            var ordered = group
                .OrderByDescending(item => item.CreatedAt)
                .ThenByDescending(item => item.Name, StringComparer.Ordinal)
                .ToList();

            if (ordered.Count <= keepCount)
            {
                continue;
            }

            targets.AddRange(ordered.Skip(keepCount).Select(item => item.Name));
        }

        return targets;
    }

    /// <summary>
    /// 获取目录创建时间（失败时返回最小值）
    /// </summary>
    private static DateTime GetDirectoryCreationTime(string path)
    {
        try
        {
            return Directory.GetCreationTime(path);
        }
        catch (Exception)
        {
            return DateTime.MinValue;
        }
    }

    /// <summary>
    /// 提取镜像名前缀（去掉环境后缀和时间戳后缀，如 demo-1-20250101-0000-dev → demo-1）
    /// </summary>
    private static string ExtractImagePrefix(string imageName)
    {
        var name = imageName;

        foreach (var suffix in new[] { "-dev", "-test", "-prod" })
        {
            if (name.EndsWith(suffix, StringComparison.Ordinal))
            {
                name = name[..^suffix.Length];
                break;
            }
        }

        var match = System.Text.RegularExpressions.Regex.Match(name, @"-\d{8}-\d{4}$");
        if (match.Success)
        {
            name = name[..match.Index];
        }

        return name;
    }

    /// <summary>
    /// 构建清理确认信息
    /// </summary>
    private static string BuildConfirmationMessage(CleaningOption cleaningOption, List<string> targets)
    {
        var lines = new List<string>
        {
            $"⚠️ [{cleaningOption.DisplayName}] 即将清理 {targets.Count} 个配置，",
            "   将同时删除与目录名匹配的容器、镜像和配置目录（不可撤销）:"
        };

        lines.AddRange(targets.Select(target => $"  • {target}"));
        lines.Add("确认执行清理操作?");

        return string.Join(Environment.NewLine, lines);
    }

    private List<UnifiedResource> GetImagesResources()
    {
        var resources = new List<UnifiedResource>();

        if (!_fileSystemService.DirectoryExists(_imagesDirectory))
        {
            return resources;
        }

        foreach (var imageDir in Directory.GetDirectories(_imagesDirectory))
        {
            var imageName = Path.GetFileName(imageDir);
            var resource = CreateUnifiedResource(UnifiedResourceType.Images, imageName, imageDir);
            resources.Add(resource);
        }

        // 按名称排序
        resources.Sort((a, b) => string.Compare(b.Name, a.Name, StringComparison.Ordinal));

        return resources;
    }

    private List<UnifiedResource> GetCustomResources()
    {
        var resources = new List<UnifiedResource>();

        if (!_fileSystemService.DirectoryExists(_customDirectory))
        {
            return resources;
        }

        foreach (var customDir in Directory.GetDirectories(_customDirectory))
        {
            var customName = Path.GetFileName(customDir);
            var resource = CreateUnifiedResource(UnifiedResourceType.Custom, customName, customDir);
            resources.Add(resource);
        }

        return resources;
    }

    private List<UnifiedResource> GetTemplatesResources()
    {
        var resources = new List<UnifiedResource>();

        // 检查实际模板目录
        if (_fileSystemService.DirectoryExists(_templatesDirectory))
        {
            foreach (var templateDir in Directory.GetDirectories(_templatesDirectory))
            {
                var templateName = Path.GetFileName(templateDir);
                var resource = CreateUnifiedResource(UnifiedResourceType.Templates, templateName, templateDir);
                resources.Add(resource);
            }
        }
        else
        {
            // 使用内置模板
            var defaultTemplates = new[] { "tauri-default", "flutter-default", "avalonia-default" };
            foreach (var template in defaultTemplates)
            {
                resources.Add(new UnifiedResource
                {
                    Name = template,
                    Type = UnifiedResourceType.Templates,
                    Status = ResourceStatus.Builtin,
                    DisplayLabel = $"{template}（内置）",
                    IsAvailable = true
                });
            }
        }

        return resources;
    }

    private UnifiedResource CreateUnifiedResource(UnifiedResourceType type, string name, string path)
    {
        var configStatus = GetConfigurationStatus(path);
        var relativeTime = GetRelativeTime(path);

        return new UnifiedResource
        {
            Name = name,
            Type = type,
            Status = ResourceStatus.Ready,
            DisplayLabel = CreateDisplayLabel(type, name, relativeTime),
            RelativeTime = relativeTime,
            IsAvailable = configStatus.IsComplete,
            UnavailableReason = configStatus.IsComplete ? null : $"缺少: {string.Join(", ", configStatus.MissingFiles)}"
        };
    }

    private ConfigurationStatus GetConfigurationStatus(string path)
    {
        var status = new ConfigurationStatus();
        var requiredFiles = new[] { "compose.yaml", "Dockerfile" };

        foreach (var file in requiredFiles)
        {
            var filePath = Path.Combine(path, file);
            var exists = _fileSystemService.FileExists(filePath);

            switch (file)
            {
                case "compose.yaml":
                    status.HasComposeYaml = exists;
                    break;
                case "Dockerfile":
                    status.HasDockerfile = exists;
                    break;
            }

            if (!exists)
            {
                status.MissingFiles.Add(file);
            }
        }

        // 检查.env文件
        var envPath = Path.Combine(path, ".env");
        status.HasEnvFile = _fileSystemService.FileExists(envPath);

        return status;
    }

    private async Task<ResourceFileSystemInfo> GetFileSystemInfoAsync(string path)
    {
        var dirInfo = new DirectoryInfo(path);
        var size = await _fileSystemService.GetDirectorySizeAsync(path);
        
        return new ResourceFileSystemInfo
        {
            DirectoryPath = path,
            DirectorySize = size >= 0 ? FormatFileSize(size) : "未知",
            CreatedAt = dirInfo.CreationTime,
            ModifiedAt = dirInfo.LastWriteTime
        };
    }

    private string CreateDisplayLabel(UnifiedResourceType type, string name, string? relativeTime)
    {
        var typeLabel = type switch
        {
            UnifiedResourceType.Images => "启动镜像",
            UnifiedResourceType.Custom => "从配置构建",
            UnifiedResourceType.Templates => "从模板创建",
            _ => "未知"
        };

        return string.IsNullOrEmpty(relativeTime) 
            ? $"{typeLabel}: {name}" 
            : $"{typeLabel}: {name} ({relativeTime})";
    }

    private string? GetRelativeTime(string path)
    {
        try
        {
            var dirInfo = new DirectoryInfo(path);
            var timeSpan = DateTime.Now - dirInfo.CreationTime;

            if (timeSpan.TotalDays >= 1)
                return $"{(int)timeSpan.TotalDays}天前";
            if (timeSpan.TotalHours >= 1)
                return $"{(int)timeSpan.TotalHours}小时前";
            if (timeSpan.TotalMinutes >= 1)
                return $"{(int)timeSpan.TotalMinutes}分钟前";

            return "刚刚";
        }
        catch
        {
            return null;
        }
    }

    private string FormatFileSize(long bytes)
    {
        const int scale = 1024;
        string[] orders = { "B", "KB", "MB", "GB", "TB" };
        
        var order = 0;
        var size = (decimal)bytes;
        
        while (size >= scale && order < orders.Length - 1)
        {
            order++;
            size /= scale;
        }
        
        return $"{size:0.##} {orders[order]}";
    }

    private string GetResourcePath(UnifiedResourceType resourceType, string resourceName)
    {
        return resourceType switch
        {
            UnifiedResourceType.Images => Path.Combine(_imagesDirectory, resourceName),
            UnifiedResourceType.Custom => Path.Combine(_customDirectory, resourceName),
            UnifiedResourceType.Templates => Path.Combine(_templatesDirectory, resourceName),
            _ => string.Empty
        };
    }

    #endregion
}