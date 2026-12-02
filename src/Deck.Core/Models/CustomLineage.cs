namespace Deck.Core.Models;

/// <summary>
/// custom 的来源血缘，写入 .deck/custom/&lt;name&gt;/.deck-source.json。
/// 只记录事实，不提供"反向同步"语义——custom 与 templates 是复制关系。
/// </summary>
public class CustomSourceInfo
{
    /// <summary>来源模板名；直接新建的 custom 为空。</summary>
    public string Template { get; set; } = string.Empty;

    /// <summary>来源模板仓库地址（来自当前项目 config.json）。</summary>
    public string Repository { get; set; } = string.Empty;

    /// <summary>创建时来源目录的内容哈希（含注释、不含外层目录名）。</summary>
    public string SourceHash { get; set; } = string.Empty;

    /// <summary>创建时间 ISO 8601。</summary>
    public string CreatedAt { get; set; } = string.Empty;
}

/// <summary>custom 与上游的一致性状态（只读报告）。</summary>
public class CustomLineageStatus
{
    public string CustomName { get; set; } = string.Empty;
    public string CustomPath { get; set; } = string.Empty;

    /// <summary>来源信息；null 表示无血缘（直接新建的 custom）。</summary>
    public CustomSourceInfo? Source { get; set; }

    /// <summary>当前 custom 目录内容哈希。</summary>
    public string CurrentHash { get; set; } = string.Empty;

    /// <summary>当前 custom 是否与创建时的上游相同。</summary>
    public bool MatchesSource { get; set; }

    /// <summary>来源模板目录当前是否仍存在（可能已被 templates clean 清掉）。</summary>
    public bool TemplateAvailable { get; set; }

    /// <summary>当前上游模板的内容哈希（仅 TemplateAvailable 时有效）。</summary>
    public string? CurrentTemplateHash { get; set; }

    /// <summary>上游模板在 custom 创建之后是否变化过。</summary>
    public bool UpstreamChanged { get; set; }

    /// <summary>状态说明，供 UI 直接展示。</summary>
    public string Label { get; set; } = string.Empty;
}

public class CustomLineageReport
{
    public string ProjectRoot { get; set; } = string.Empty;
    public List<CustomLineageStatus> Customs { get; set; } = new();
}
