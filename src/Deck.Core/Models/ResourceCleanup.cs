namespace Deck.Core.Models;

/// <summary>
/// 资源清理请求 - 描述要清理的三层资源单元（配置目录 + 同名容器 + 同名镜像）
/// </summary>
public class ResourceCleanupRequest
{
    /// <summary>
    /// 资源类型（Images/Custom/Templates）
    /// </summary>
    public UnifiedResourceType ResourceType { get; set; } = UnifiedResourceType.Images;

    /// <summary>
    /// 资源名称（即 .deck/{层}/ 下的目录名）
    /// </summary>
    public required string ResourceName { get; set; }

    /// <summary>
    /// 是否删除同名容器
    /// </summary>
    public bool RemoveContainers { get; set; } = true;

    /// <summary>
    /// 是否删除同名镜像
    /// </summary>
    public bool RemoveImages { get; set; } = true;

    /// <summary>
    /// 是否删除配置目录
    /// </summary>
    public bool RemoveConfigDirectory { get; set; } = true;

    /// <summary>
    /// 是否仅删除配置目录（不查询或删除容器和镜像）
    /// </summary>
    public bool ConfigOnly { get; set; }

    /// <summary>
    /// 是否为试运行（只计算不删除）
    /// </summary>
    public bool DryRun { get; set; }
}

/// <summary>
/// 资源清理结果
/// </summary>
public class ResourceCleanupResult
{
    /// <summary>
    /// 是否全部成功
    /// </summary>
    public bool IsSuccess { get; set; }

    /// <summary>
    /// 资源名称
    /// </summary>
    public string ResourceName { get; set; } = string.Empty;

    /// <summary>
    /// 是否为试运行结果
    /// </summary>
    public bool DryRun { get; set; }

    /// <summary>
    /// 已删除（或试运行中将被删除）的容器名称
    /// </summary>
    public List<string> RemovedContainers { get; set; } = new();

    /// <summary>
    /// 已删除（或试运行中将被删除）的镜像名称
    /// </summary>
    public List<string> RemovedImages { get; set; } = new();

    /// <summary>
    /// 配置目录是否已删除
    /// </summary>
    public bool ConfigDirectoryRemoved { get; set; }

    /// <summary>
    /// 错误信息
    /// </summary>
    public List<string> Errors { get; set; } = new();

    /// <summary>
    /// 可展示给用户的详细步骤
    /// </summary>
    public List<string> Details { get; set; } = new();

    /// <summary>
    /// 本次清理涉及的具体资源数量（容器 + 镜像 + 配置目录）
    /// </summary>
    public int RemovedResourceCount =>
        RemovedContainers.Count + RemovedImages.Count + (ConfigDirectoryRemoved ? 1 : 0);
}
