using Deck.Core.Models;

namespace Deck.Core.Interfaces;

/// <summary>
/// 资源清理执行服务 - 三层统一清理的底层执行
/// 负责删除配置目录，以及与该目录名匹配的容器与镜像
/// </summary>
public interface IResourceCleanupService
{
    /// <summary>
    /// 查询与资源名关联的容器名称（只查询，不删除）
    /// </summary>
    /// <param name="resourceName">资源名称（目录名）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>容器名称列表；仅查询失败时返回空列表，执行清理时会将查询失败作为错误报告</returns>
    Task<List<string>> FindRelatedContainersAsync(
        string resourceName,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 查询与资源名关联的镜像名称（只查询，不删除）
    /// </summary>
    /// <param name="resourceName">资源名称（目录名）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>镜像名称列表；仅查询失败时返回空列表，执行清理时会将查询失败作为错误报告</returns>
    Task<List<string>> FindRelatedImagesAsync(
        string resourceName,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 执行清理：按请求删除容器、镜像和配置目录
    /// </summary>
    /// <param name="request">清理请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>清理结果</returns>
    Task<ResourceCleanupResult> CleanupAsync(
        ResourceCleanupRequest request,
        CancellationToken cancellationToken = default);
}
