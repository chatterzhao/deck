namespace Deck.Core.Models;

/// <summary>
/// custom 与其构建快照 images 之间的配置漂移检测结果。
/// 只读报告，不提供任何覆盖动作——覆盖会破坏不可变证据链。
/// </summary>
public class ConfigurationDriftReport
{
    /// <summary>项目根目录绝对路径。</summary>
    public string ProjectRoot { get; set; } = string.Empty;

    /// <summary>来源 custom 名称。</summary>
    public string CustomName { get; set; } = string.Empty;

    /// <summary>images 快照名称。</summary>
    public string ImageName { get; set; } = string.Empty;

    /// <summary>快照构建时间。</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>是否存在漂移。</summary>
    public bool HasDrift { get; set; }

    /// <summary>逐文件差异。</summary>
    public List<DriftFileChange> Files { get; set; } = new();

    /// <summary>检测失败原因（如源 custom 已删除）。</summary>
    public string? Error { get; set; }
}

/// <summary>单个文件的漂移状态。</summary>
public class DriftFileChange
{
    public string File { get; set; } = string.Empty;
    public DriftKind Kind { get; set; }
    public long CustomSize { get; set; }
    public long ImageSize { get; set; }
}

public enum DriftKind
{
    /// <summary>两边一致。</summary>
    Same,
    /// <summary>custom 有改动，快照是旧版。</summary>
    Modified,
    /// <summary>custom 新增文件，快照没有。</summary>
    Added,
    /// <summary>custom 删除了文件，快照仍保留。</summary>
    Removed,
}

/// <summary>整个项目的漂移报告。</summary>
public class ProjectDriftReport
{
    public string ProjectRoot { get; set; } = string.Empty;
    public List<ConfigurationDriftReport> Snapshots { get; set; } = new();
    public int DriftCount => Snapshots.Count(item => item.HasDrift);
}
