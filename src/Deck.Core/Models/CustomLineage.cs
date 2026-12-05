namespace Deck.Core.Models;

/// <summary>
/// custom 的来源血缘，写入 .deck/custom/&lt;name&gt;/.deck-source.json。
/// 记录事实（模板来源或外部项目配置来源），不提供隐式"反向同步"语义——
/// 任何回写都必须由用户通过显式 sync 决策触发。
/// </summary>
public class CustomSourceInfo
{
    /// <summary>来源模板名；直接新建或从外部项目导入的 custom 为空。</summary>
    public string Template { get; set; } = string.Empty;

    /// <summary>来源模板仓库地址（来自当前项目 config.json）。</summary>
    public string Repository { get; set; } = string.Empty;

    /// <summary>
    /// 创建时来源目录的内容哈希（含注释、不含外层目录名）。
    /// 模板派生时是模板哈希；外部纳入时是【外部源目录】当时的哈希。
    /// </summary>
    public string SourceHash { get; set; } = string.Empty;

    /// <summary>
    /// Deck 副本在纳入/同步时的内容哈希基线（仅外部来源有意义）。
    /// 与 SourceHash 分离是必要的：导入会把 docker-compose.yml 等标准化为 compose.yaml，
    /// 副本与外部源的文件名不同，内容哈希天然不同，不能共用同一基线。
    /// 旧文件缺省为空，此时回退用 SourceHash 作为副本基线。
    /// </summary>
    public string LocalBaselineHash { get; set; } = string.Empty;

    /// <summary>创建时间 ISO 8601。</summary>
    public string CreatedAt { get; set; } = string.Empty;

    /// <summary>
    /// 外部配置来源的绝对路径（从已有项目纳入时写入）。
    /// 空表示来源为模板或独立创建；非空时 lineage 会持续跟踪该目录的变化。
    /// </summary>
    public string OriginPath { get; set; } = string.Empty;

    /// <summary>
    /// 来源类型：template（模板派生）/ external（外部项目配置纳入）/ standalone（独立创建）。
    /// 旧文件缺省为空，读取时按 Template 是否为空推断。
    /// </summary>
    public string OriginKind { get; set; } = string.Empty;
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

    /// <summary>
    /// 外部项目配置来源是否仍然存在且可访问（仅 OriginKind=external 时有效）。
    /// </summary>
    public bool OriginAvailable { get; set; }

    /// <summary>外部来源目录当前的内容哈希（仅 OriginAvailable 时有效）。</summary>
    public string? CurrentOriginHash { get; set; }

    /// <summary>
    /// 外部来源相对纳入时是否变化（仅 OriginAvailable 时有效）。
    /// </summary>
    public bool OriginChanged { get; set; }

    /// <summary>
    /// 外部来源与 Deck 副本的双侧漂移判定：
    /// in-sync / origin-changed / local-changed / both-changed / unavailable。
    /// 非外部来源为空。
    /// </summary>
    public string OriginDrift { get; set; } = string.Empty;

    /// <summary>状态说明，供 UI 直接展示。</summary>
    public string Label { get; set; } = string.Empty;
}

public class CustomLineageReport
{
    public string ProjectRoot { get; set; } = string.Empty;
    public List<CustomLineageStatus> Customs { get; set; } = new();
}
