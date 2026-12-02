namespace Deck.Core.Models;

/// <summary>
/// 模板仓库工作副本：~/.deck/repos/&lt;id&gt;/ 下的持久 git clone。
/// 与 .deck/templates（每次 start 覆盖的只读快照）是不同概念。
/// </summary>
public class TemplateRepository
{
    public string Id { get; set; } = string.Empty;
    public string Repository { get; set; } = string.Empty;
    public string Branch { get; set; } = "main";
    public string Path { get; set; } = string.Empty;
    public bool Official { get; set; }
    public bool HasTemplatesDirectory { get; set; } = true;
    public string? LastSyncedAt { get; set; }
    public string? CurrentBranch { get; set; }
    public bool Dirty { get; set; }
    public int Ahead { get; set; }
    public int Behind { get; set; }
    public int TemplateCount { get; set; }
    public string? Head { get; set; }
    public string? Error { get; set; }
}

public class TemplateRepositoryIndex
{
    public List<TemplateRepository> Repositories { get; set; } = new();
}

public class TemplateFile
{
    public string Name { get; set; } = string.Empty;
    public long Size { get; set; }
}

public class RepositoryTemplate
{
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public List<TemplateFile> Files { get; set; } = new();
    public List<string> Tags { get; set; } = new();
}

public class TemplateRepositoryAddResult
{
    public bool Success { get; set; }
    public TemplateRepository? Repository { get; set; }
    public List<string> Logs { get; set; } = new();
}

public class TemplateRepositoryStatus
{
    public bool Success { get; set; }
    public string RepositoryId { get; set; } = string.Empty;
    public string Branch { get; set; } = string.Empty;
    public string Head { get; set; } = string.Empty;
    public bool Dirty { get; set; }
    public int Ahead { get; set; }
    public int Behind { get; set; }
    public List<string> Changes { get; set; } = new();
    public List<string> Logs { get; set; } = new();
}

public class TemplateRepositoryCommitResult
{
    public bool Success { get; set; }
    public bool Pushed { get; set; }
    public string CommitHash { get; set; } = string.Empty;
    public List<string> Logs { get; set; } = new();
}

/// <summary>模板文件读取结果（JSON 包装，避免裸文本混入 CLI 日志）。</summary>
public class TemplateFileContent
{
    public string Content { get; set; } = string.Empty;
}

public class TemplateRepositoryPullResult
{
    public bool Success { get; set; }
    public string Head { get; set; } = string.Empty;
    public List<string> Logs { get; set; } = new();
}

public static class OfficialTemplateRepositories
{
    public const string Gitee = "https://gitee.com/zhaoquan/deck.git";
    public const string GitHub = "https://github.com/chatterzhao/deck.git";

    public static bool IsOfficial(string? repository)
    {
        if (string.IsNullOrWhiteSpace(repository)) return false;
        var value = Normalize(repository);
        return Normalize(Gitee) == value || Normalize(GitHub) == value;
    }

    public static string Normalize(string value)
    {
        var trimmed = value.Trim().TrimEnd('/');
        if (trimmed.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^4];
        var schemeIndex = trimmed.IndexOf("://", StringComparison.Ordinal);
        if (schemeIndex >= 0) trimmed = trimmed[(schemeIndex + 3)..];
        if (trimmed.StartsWith("git@", StringComparison.OrdinalIgnoreCase)) trimmed = trimmed[4..];
        return trimmed.Replace(':', '/').ToLowerInvariant();
    }
}
