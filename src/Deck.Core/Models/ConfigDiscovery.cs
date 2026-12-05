using System.Text.Json.Serialization;

namespace Deck.Core.Models;

/// <summary>
/// 已有项目容器配置发现：识别用户机器上不由 Deck 创建的配置文件，
/// 并按"配置组"聚类（同一目录的 compose + Dockerfile + .env 为一组）。
/// 这是"把已有项目纳入 Deck 管理"的入口：只读扫描，不写任何文件。
/// </summary>
public static class ConfigDiscovery
{
    /// <summary>Deck 下游构建链硬依赖的标准文件名；导入时会标准化为这三个名字。</summary>
    public static readonly string[] RequiredFileNames = { ".env", "compose.yaml", "Dockerfile" };

    /// <summary>常见的 compose 文件名变体（含标准名）。</summary>
    public static readonly string[] ComposeFileNames =
    {
        "compose.yaml", "compose.yml", "docker-compose.yaml", "docker-compose.yml",
    };

    /// <summary>Dockerfile 文件名变体。</summary>
    public static readonly string[] DockerfileNames = { "Dockerfile", "Dockerfile.dev", "dockerfile" };

    /// <summary>默认每层扫描的常见配置子目录。</summary>
    public static readonly string[] CommonSubDirectories = { "docker", "deploy", "dev", ".devcontainer", "container", "compose" };

    /// <summary>
    /// 扫描一个根目录下是否有容器配置组。非递归只扫根目录本身；
    /// deep 时额外扫描 <see cref="CommonSubDirectories"/> 一层。
    /// </summary>
    public static List<DiscoveredConfig> Discover(string root, bool deep = false)
    {
        var results = new List<DiscoveredConfig>();
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return results;

        var candidates = new List<string> { Path.GetFullPath(root) };
        if (deep)
        {
            foreach (var sub in CommonSubDirectories)
            {
                var path = Path.Combine(root, sub);
                if (Directory.Exists(path)) candidates.Add(path);
            }
        }

        foreach (var dir in candidates)
        {
            var files = new List<string>();
            if (ComposeFileNames.Any(name => File.Exists(Path.Combine(dir, name))))
                files.AddRange(ComposeFileNames.Where(name => File.Exists(Path.Combine(dir, name))));
            if (DockerfileNames.Any(name => File.Exists(Path.Combine(dir, name))))
                files.Add(DockerfileNames.First(name => File.Exists(Path.Combine(dir, name))));
            if (File.Exists(Path.Combine(dir, ".env"))) files.Add(".env");
            if (files.Count == 0) continue;

            var hasCompose = files.Any(f => ComposeFileNames.Contains(f, StringComparer.OrdinalIgnoreCase));
            var hasDockerfile = files.Any(f => DockerfileNames.Contains(f, StringComparer.OrdinalIgnoreCase));
            var hasEnv = files.Contains(".env", StringComparer.OrdinalIgnoreCase);
            results.Add(new DiscoveredConfig
            {
                Directory = dir,
                Files = files,
                Completeness = hasCompose && hasDockerfile && hasEnv ? "complete" : "partial",
                SuggestedName = SafeName(Path.GetFileName(dir)),
            });
        }
        return results;
    }

    /// <summary>把目录名转为合法的 Deck 资源名；无法转换时返回 fallback。</summary>
    public static string SafeName(string? raw, string fallback = "imported")
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        var chars = raw.Trim().Select(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '-').ToArray();
        var name = new string(chars).Trim('-');
        return string.IsNullOrEmpty(name) ? fallback : name;
    }

    /// <summary>
    /// 把来源目录的 compose/Dockerfile 变体标准化复制到目标目录。
    /// .env 原样复制；compose 变体统一写为 compose.yaml；Dockerfile 变体统一为 Dockerfile。
    /// 返回实际复制的文件名列表。
    /// </summary>
    public static List<string> CopyStandardized(string source, string target)
    {
        Directory.CreateDirectory(target);
        var copied = new List<string>();

        var compose = ComposeFileNames.FirstOrDefault(n => File.Exists(Path.Combine(source, n)));
        if (compose != null)
        {
            File.Copy(Path.Combine(source, compose), Path.Combine(target, "compose.yaml"), true);
            copied.Add("compose.yaml");
        }
        var dockerfile = DockerfileNames.FirstOrDefault(n => File.Exists(Path.Combine(source, n)));
        if (dockerfile != null)
        {
            File.Copy(Path.Combine(source, dockerfile), Path.Combine(target, "Dockerfile"), true);
            copied.Add("Dockerfile");
        }
        if (File.Exists(Path.Combine(source, ".env")))
        {
            File.Copy(Path.Combine(source, ".env"), Path.Combine(target, ".env"), true);
            copied.Add(".env");
        }
        return copied;
    }
}

/// <summary>一个目录内发现的容器配置组（供 CLI discover 与桌面端消费）。</summary>
public class DiscoveredConfig
{
    public string Directory { get; set; } = string.Empty;
    public List<string> Files { get; set; } = new();
    /// <summary>complete：compose + Dockerfile + .env 齐全；partial：仅部分文件。</summary>
    public string Completeness { get; set; } = "partial";
    /// <summary>建议的导入名称（目录名）。</summary>
    public string SuggestedName { get; set; } = string.Empty;
}
