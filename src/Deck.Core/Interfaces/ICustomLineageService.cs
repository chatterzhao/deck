using Deck.Core.Models;

namespace Deck.Core.Interfaces;

/// <summary>
/// custom 血缘与内容一致性服务。
/// 比较采用目录内容哈希：纳入文件相对路径与原始字节（含注释），
/// 排除 Deck 自身元数据（.deck-metadata / .deck-source.json），不含外层目录名。
/// </summary>
public interface ICustomLineageService
{
    /// <summary>计算目录内容哈希；目录不存在返回空串。</summary>
    string ComputeDirectoryHash(string directory);

    /// <summary>读取 custom 的血缘标记；不存在返回 null。</summary>
    Task<CustomSourceInfo?> ReadSourceAsync(string customDirectory);

    /// <summary>写入血缘标记（由 CLI 在 custom create 时调用）。</summary>
    Task WriteSourceAsync(string customDirectory, CustomSourceInfo info);

    /// <summary>获取某个 custom 的一致性状态。</summary>
    Task<CustomLineageStatus> GetStatusAsync(string projectRoot, string customName, CancellationToken cancellationToken);

    /// <summary>获取项目下全部 custom 的一致性状态。</summary>
    Task<CustomLineageReport> GetReportAsync(string projectRoot, CancellationToken cancellationToken);
}
