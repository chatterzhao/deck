using Deck.Core.Models;

namespace Deck.Core.Interfaces;

/// <summary>
/// 检测项目 custom 配置与其 images 构建快照之间是否已漂移。
/// 只读服务：报告差异，不修改任何文件。
/// </summary>
public interface IConfigurationDriftService
{
    /// <summary>检测某个项目下所有 images 快照的漂移。</summary>
    Task<ProjectDriftReport> DetectAsync(string projectRoot, CancellationToken cancellationToken = default);

    /// <summary>检测单个快照。</summary>
    Task<ConfigurationDriftReport> DetectSnapshotAsync(string projectRoot, string imageName, CancellationToken cancellationToken = default);
}
