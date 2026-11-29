using Deck.Core.Interfaces;
using Deck.Core.Models;
using Deck.Core.Serialization;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Deck.Services;

/// <summary>
/// 资源清理执行服务 - 删除配置目录及其同名的容器与镜像
/// 对应 deck-shell 的 remove_image / clean_old_images 逻辑
/// </summary>
public class ResourceCleanupService : IResourceCleanupService
{
    private const string DeckDirName = ".deck";
    private const string ImagesDirName = "images";
    private const string CustomDirName = "custom";
    private const string TemplatesDirName = "templates";
    private const string NoneImageName = "<none>";

    private readonly ILogger<ResourceCleanupService> _logger;
    private readonly IFileSystemService _fileSystemService;
    private readonly IProcessRunner _processRunner;
    private readonly IContainerEngineFactory _containerEngineFactory;
    private string? _engineCommand;

    public ResourceCleanupService(
        ILogger<ResourceCleanupService> logger,
        IFileSystemService fileSystemService,
        IProcessRunner processRunner,
        IContainerEngineFactory containerEngineFactory)
    {
        _logger = logger;
        _fileSystemService = fileSystemService;
        _processRunner = processRunner;
        _containerEngineFactory = containerEngineFactory;
    }

    /// <inheritdoc />
    public async Task<List<string>> FindRelatedContainersAsync(
        string resourceName,
        CancellationToken cancellationToken = default)
    {
        var containers = new List<string>();

        if (string.IsNullOrWhiteSpace(resourceName))
        {
            return containers;
        }

        var engineCommand = await GetEngineCommandAsync(cancellationToken);
        var result = await _processRunner.RunAsync(
            engineCommand,
            "ps -a --format \"{{.Names}}\"",
            cancellationToken);

        if (!result.IsSuccess)
        {
            _logger.LogDebug("无法获取容器列表（容器引擎可能不可用）: {Error}", result.StandardError);
            return containers;
        }

        foreach (var line in SplitLines(result.StandardOutput))
        {
            if (IsRelatedName(line, resourceName))
            {
                containers.Add(line);
            }
        }

        return containers;
    }

    /// <inheritdoc />
    public async Task<List<string>> FindRelatedImagesAsync(
        string resourceName,
        CancellationToken cancellationToken = default)
    {
        var images = new List<string>();

        if (string.IsNullOrWhiteSpace(resourceName))
        {
            return images;
        }

        var engineCommand = await GetEngineCommandAsync(cancellationToken);
        var result = await _processRunner.RunAsync(
            engineCommand,
            "images --format \"{{.Repository}}:{{.Tag}}\"",
            cancellationToken);

        if (!result.IsSuccess)
        {
            _logger.LogDebug("无法获取镜像列表（容器引擎可能不可用）: {Error}", result.StandardError);
            return images;
        }

        foreach (var line in SplitLines(result.StandardOutput))
        {
            if (IsRelatedImageReference(line, resourceName))
            {
                images.Add(line);
            }
        }

        return images;
    }

    /// <inheritdoc />
    public async Task<ResourceCleanupResult> CleanupAsync(
        ResourceCleanupRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = new ResourceCleanupResult
        {
            ResourceName = request.ResourceName,
            DryRun = request.DryRun
        };

        if (string.IsNullOrWhiteSpace(request.ResourceName))
        {
            result.Errors.Add("资源名称不能为空");
            return result;
        }

        _logger.LogInformation(
            "开始清理资源: {ResourceType}/{ResourceName} (试运行: {DryRun})",
            request.ResourceType,
            request.ResourceName,
            request.DryRun);

        var shouldInspectContainers = request.RemoveContainers || request.RemoveImages;
        var containers = shouldInspectContainers
            ? await FindRelatedContainersAsync(request.ResourceName, cancellationToken)
            : new List<string>();

        var images = request.RemoveImages
            ? await FindRelatedImagesAsync(request.ResourceName, cancellationToken)
            : new List<string>();

        if (request.ResourceType == UnifiedResourceType.Images)
        {
            var (containerName, imageReference) = await GetConfiguredReferencesAsync(request.ResourceName, cancellationToken);
            if (!string.IsNullOrWhiteSpace(containerName) &&
                !containers.Contains(containerName, StringComparer.OrdinalIgnoreCase))
            {
                containers.Add(containerName);
            }
            if (!string.IsNullOrWhiteSpace(imageReference) &&
                !images.Contains(imageReference, StringComparer.OrdinalIgnoreCase))
            {
                images.Add(imageReference);
            }
        }

        if (!request.DryRun)
        {
            var productionContainers = containers.Where(IsProductionContainerName).ToList();
            if (productionContainers.Count > 0)
            {
                result.Errors.Add($"检测到生产容器: {string.Join(", ", productionContainers)}。已终止清理，请先手动处理生产容器。");
                result.Details.Add("🛑 生产环境保护：未删除任何容器、镜像或配置目录");
                _logger.LogWarning("清理资源 {ResourceName} 被生产容器保护: {Containers}", request.ResourceName, productionContainers);
                return result;
            }
        }

        if (request.DryRun)
        {
            result.RemovedContainers.AddRange(containers);
            result.RemovedImages.AddRange(images);
            result.ConfigDirectoryRemoved = request.RemoveConfigDirectory &&
                _fileSystemService.DirectoryExists(GetResourcePath(request.ResourceType, request.ResourceName));
            result.IsSuccess = true;
            return result;
        }

        foreach (var container in containers)
        {
            if (await RemoveContainerAsync(container, cancellationToken))
            {
                result.RemovedContainers.Add(container);
                result.Details.Add($"✅ 已删除容器: {container}");
            }
            else
            {
                result.Errors.Add($"删除容器失败: {container}");
            }
        }

        foreach (var image in images)
        {
            if (await RemoveImageAsync(image, cancellationToken))
            {
                result.RemovedImages.Add(image);
                result.Details.Add($"✅ 已删除镜像: {image}");
            }
            else
            {
                result.Errors.Add($"删除镜像失败: {image}");
            }
        }

        if (request.RemoveConfigDirectory)
        {
            var resourcePath = GetResourcePath(request.ResourceType, request.ResourceName);

            if (!_fileSystemService.DirectoryExists(resourcePath))
            {
                result.Details.Add($"ℹ️  配置目录不存在，已跳过: {resourcePath}");
            }
            else if (await _fileSystemService.SafeDeleteDirectoryAsync(resourcePath, true))
            {
                result.ConfigDirectoryRemoved = true;
                result.Details.Add($"✅ 已删除配置目录: {resourcePath}");
            }
            else
            {
                result.Errors.Add($"删除配置目录失败: {resourcePath}");
            }
        }

        result.IsSuccess = result.Errors.Count == 0;

        _logger.LogInformation(
            "资源清理完成: {ResourceName}, 容器:{ContainerCount}, 镜像:{ImageCount}, 配置目录:{ConfigRemoved}",
            request.ResourceName,
            result.RemovedContainers.Count,
            result.RemovedImages.Count,
            result.ConfigDirectoryRemoved);

        return result;
    }

    /// <summary>
    /// 删除容器（先停止再强制删除）
    /// </summary>
    private async Task<bool> RemoveContainerAsync(string containerName, CancellationToken cancellationToken)
    {
        // 容器可能已停止，停止失败不作为致命错误
        var engineCommand = await GetEngineCommandAsync(cancellationToken);
        var stopResult = await _processRunner.RunAsync(
            engineCommand,
            $"stop {containerName}",
            cancellationToken);

        if (!stopResult.IsSuccess)
        {
            _logger.LogDebug("停止容器 {ContainerName} 未成功（可能已停止）: {Error}", containerName, stopResult.StandardError);
        }

        var removeResult = await _processRunner.RunAsync(
            engineCommand,
            $"rm -f {containerName}",
            cancellationToken);

        if (!removeResult.IsSuccess)
        {
            _logger.LogWarning("删除容器失败: {ContainerName}, {Error}", containerName, removeResult.StandardError);
        }

        return removeResult.IsSuccess;
    }

    /// <summary>
    /// 删除镜像
    /// </summary>
    private async Task<bool> RemoveImageAsync(string imageName, CancellationToken cancellationToken)
    {
        var engineCommand = await GetEngineCommandAsync(cancellationToken);
        var removeResult = await _processRunner.RunAsync(
            engineCommand,
            $"rmi -f {imageName}",
            cancellationToken);

        if (!removeResult.IsSuccess)
        {
            _logger.LogWarning("删除镜像失败: {ImageName}, {Error}", imageName, removeResult.StandardError);
        }

        return removeResult.IsSuccess;
    }

    private async Task<(string? ContainerName, string? ImageReference)> GetConfiguredReferencesAsync(
        string resourceName,
        CancellationToken cancellationToken)
    {
        var resourcePath = GetResourcePath(UnifiedResourceType.Images, resourceName);
        var metadataPath = Path.Combine(resourcePath, ".deck-metadata");
        var composePath = Path.Combine(resourcePath, "compose.yaml");
        string? containerName = null;
        string? imageReference = null;

        if (File.Exists(metadataPath))
        {
            var json = await File.ReadAllTextAsync(metadataPath, cancellationToken);
            var metadata = JsonSerializer.Deserialize(json, DeckJsonSerializerContext.Default.ImageMetadata);
            containerName = metadata?.ContainerName;
        }

        if (File.Exists(composePath))
        {
            var compose = await File.ReadAllTextAsync(composePath, cancellationToken);
            var match = Regex.Match(compose, @"^\s*image:\s*[""']?([^""'\s#]+)", RegexOptions.Multiline);
            if (match.Success)
            {
                imageReference = match.Groups[1].Value;
            }
        }

        return (containerName, imageReference);
    }

    private async Task<string> GetEngineCommandAsync(CancellationToken cancellationToken)
    {
        if (!string.IsNullOrEmpty(_engineCommand))
        {
            return _engineCommand;
        }

        var engine = await _containerEngineFactory.GetPreferredEngineAsync();
        _engineCommand = engine?.Type == ContainerEngineType.Docker ? "docker" : "podman";
        return _engineCommand;
    }

    private static bool IsProductionContainerName(string containerName)
    {
        return containerName.EndsWith("-prod", StringComparison.OrdinalIgnoreCase) ||
               containerName.EndsWith("_prod", StringComparison.OrdinalIgnoreCase) ||
               containerName.EndsWith("-production", StringComparison.OrdinalIgnoreCase) ||
               containerName.EndsWith("_production", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 判断容器名是否与资源名匹配
    /// </summary>
    private static bool IsRelatedName(string candidate, string resourceName)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        return candidate.Equals(resourceName, StringComparison.Ordinal) ||
               candidate.StartsWith(resourceName + "-", StringComparison.Ordinal) ||
               candidate.StartsWith(resourceName + "_", StringComparison.Ordinal) ||
               candidate.Equals("deck_" + resourceName, StringComparison.Ordinal) ||
               candidate.StartsWith("deck_" + resourceName + "-", StringComparison.Ordinal);
    }

    /// <summary>
    /// 判断镜像引用（repository:tag）是否与资源名匹配
    /// </summary>
    private static bool IsRelatedImageReference(string reference, string resourceName)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            return false;
        }

        // 去掉 tag（注意不要误伤 registry:port 形式）
        var withoutTag = reference;
        var colonIndex = reference.LastIndexOf(':');
        if (colonIndex > reference.LastIndexOf('/'))
        {
            withoutTag = reference[..colonIndex];
        }

        var repository = withoutTag.Contains('/')
            ? withoutTag[(withoutTag.LastIndexOf('/') + 1)..]
            : withoutTag;

        if (repository.Equals(NoneImageName, StringComparison.Ordinal))
        {
            return false;
        }

        return repository.Equals(resourceName, StringComparison.Ordinal) ||
               repository.StartsWith(resourceName + "-", StringComparison.Ordinal) ||
               repository.StartsWith(resourceName + "_", StringComparison.Ordinal);
    }

    /// <summary>
    /// 获取三层资源对应的配置目录路径
    /// </summary>
    private static string GetResourcePath(UnifiedResourceType resourceType, string resourceName)
    {
        return resourceType switch
        {
            UnifiedResourceType.Images => Path.Combine(DeckDirName, ImagesDirName, resourceName),
            UnifiedResourceType.Custom => Path.Combine(DeckDirName, CustomDirName, resourceName),
            UnifiedResourceType.Templates => Path.Combine(DeckDirName, TemplatesDirName, resourceName),
            _ => string.Empty
        };
    }

    /// <summary>
    /// 拆分命令输出行
    /// </summary>
    private static IEnumerable<string> SplitLines(string output)
    {
        return output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => !string.IsNullOrEmpty(line));
    }
}
