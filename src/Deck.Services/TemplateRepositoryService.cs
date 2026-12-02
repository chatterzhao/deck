using System.Diagnostics;
using System.Text.Json;
using Deck.Core.Interfaces;
using Deck.Core.Models;
using Deck.Core.Serialization;
using Microsoft.Extensions.Logging;

namespace Deck.Services;

/// <summary>
/// 模板仓库工作副本服务。
/// 目录约定：~/.deck/repos/&lt;id&gt;/ 是 git clone，~/.deck/repos/index.json 记录登记信息。
/// 官方仓库也会 clone 便于浏览，但写入与提交由本服务拒绝。
/// </summary>
public class TemplateRepositoryService : ITemplateRepositoryService
{
    private readonly ILogger<TemplateRepositoryService> _logger;

    public TemplateRepositoryService(ILogger<TemplateRepositoryService> logger) => _logger = logger;

    public string RepositoriesRoot => Path.Combine(GetHomeDirectory(), ".deck", "repos");
    private string IndexPath => Path.Combine(RepositoriesRoot, "index.json");

    public async Task<TemplateRepositoryIndex> LoadIndexAsync()
    {
        if (!File.Exists(IndexPath)) return new TemplateRepositoryIndex();
        try
        {
            var text = await File.ReadAllTextAsync(IndexPath);
            return JsonSerializer.Deserialize(text, DeckJsonSerializerContext.Default.TemplateRepositoryIndex)
                   ?? new TemplateRepositoryIndex();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "读取模板仓库索引失败: {Path}", IndexPath);
            return new TemplateRepositoryIndex();
        }
    }

    public async Task<TemplateRepositoryAddResult> AddAsync(
        string repository, string branch, string? path, bool forceRefresh, CancellationToken cancellationToken)
    {
        var result = new TemplateRepositoryAddResult();
        repository = repository?.Trim() ?? string.Empty;
        branch = string.IsNullOrWhiteSpace(branch) ? "main" : branch.Trim();

        if (!IsValidRepository(repository))
        {
            result.Logs.Add("仓库地址无效：仅支持 http://、https://、git@ 或 ssh:// 开头的 git 地址。");
            return result;
        }
        if (!IsValidBranch(branch))
        {
            result.Logs.Add("分支名无效。");
            return result;
        }

        var id = DeriveId(repository);
        var official = OfficialTemplateRepositories.IsOfficial(repository);
        var workDir = string.IsNullOrWhiteSpace(path)
            ? Path.Combine(RepositoriesRoot, id)
            : Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim()));
        Directory.CreateDirectory(RepositoriesRoot);

        if (Directory.Exists(Path.Combine(workDir, ".git")))
        {
            result.Logs.Add($"本地工作副本已存在: {workDir}");
            if (forceRefresh)
            {
                var fetch = await RunGitAsync(workDir, new[] { "fetch", "--all", "--prune" }, cancellationToken, 300);
                result.Logs.Add(fetch.Success ? "已检查远端更新。" : fetch.Error);
            }
        }
        else
        {
            if (Directory.Exists(workDir) && Directory.EnumerateFileSystemEntries(workDir).Any())
            {
                result.Logs.Add($"目录 {workDir} 已存在且非空但不是 git 仓库，未覆盖。请指定其他目录。");
                return result;
            }
            var parent = Path.GetDirectoryName(workDir)!;
            Directory.CreateDirectory(parent);
            result.Logs.Add($"正在克隆 {repository} 到 {workDir} …");
            var clone = await RunGitAsync(parent, new[]
            {
                "clone", "--depth", "1", "--single-branch", "--branch", branch,
                "--filter=blob:none", repository, Path.GetFileName(workDir),
            }, cancellationToken, 300);
            if (!clone.Success)
            {
                result.Logs.Add($"克隆失败: {clone.Error}");
                return result;
            }
            result.Logs.Add("克隆完成。");
        }

        var checkout = await RunGitAsync(workDir, new[] { "checkout", branch }, cancellationToken);
        if (!checkout.Success)
        {
            result.Logs.Add($"无法切换到分支 {branch}: {checkout.Error}");
            return result;
        }

        var head = await RunGitAsync(workDir, new[] { "rev-parse", "--short", "HEAD" }, cancellationToken);
        var hasTemplates = Directory.Exists(Path.Combine(workDir, "templates"));
        if (!hasTemplates)
            result.Logs.Add("⚠️ 仓库根目录没有 templates/ 目录，请参考官方仓库结构组织模板。");

        var index = await LoadIndexAsync();
        var entry = index.Repositories.FirstOrDefault(item => item.Id == id) ?? new TemplateRepository();
        entry.Id = id;
        entry.Repository = repository;
        entry.Branch = branch;
        entry.Path = workDir;
        entry.Official = official;
        entry.HasTemplatesDirectory = hasTemplates;
        entry.LastSyncedAt = DateTimeOffset.UtcNow.ToString("o");
        entry.CurrentBranch = branch;
        entry.Head = head.Success ? head.Output.Trim() : null;
        entry.Error = null;
        entry.TemplateCount = hasTemplates ? Directory.GetDirectories(Path.Combine(workDir, "templates")).Length : 0;
        if (!index.Repositories.Contains(entry)) index.Repositories.Add(entry);
        await SaveIndexAsync(index);

        result.Success = true;
        result.Repository = entry;
        return result;
    }

    public async Task<List<TemplateRepository>> ListAsync(CancellationToken cancellationToken)
    {
        var index = await LoadIndexAsync();
        var result = new List<TemplateRepository>();
        foreach (var item in index.Repositories)
        {
            var enriched = new TemplateRepository
            {
                Id = item.Id, Repository = item.Repository, Branch = item.Branch, Path = item.Path,
                Official = item.Official, HasTemplatesDirectory = item.HasTemplatesDirectory,
                LastSyncedAt = item.LastSyncedAt,
            };
            try
            {
                if (!Directory.Exists(Path.Combine(item.Path, ".git")))
                {
                    enriched.Error = "本地工作副本缺失";
                    result.Add(enriched);
                    continue;
                }
                var data = await ReadStatusDataAsync(item.Path, cancellationToken);
                enriched.CurrentBranch = data.Branch;
                enriched.Head = data.Head;
                enriched.Dirty = data.Dirty;
                enriched.Ahead = data.Ahead;
                enriched.Behind = data.Behind;
                enriched.TemplateCount = Directory.Exists(Path.Combine(item.Path, "templates"))
                    ? Directory.GetDirectories(Path.Combine(item.Path, "templates")).Length : 0;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "读取仓库状态失败: {Id}", item.Id);
                enriched.Error = ex.Message;
            }
            result.Add(enriched);
        }
        return result;
    }

    public async Task<TemplateRepositoryStatus> StatusAsync(string id, CancellationToken cancellationToken)
    {
        var entry = await FindAsync(id);
        if (entry == null) return new TemplateRepositoryStatus { Logs = { "仓库未登记" } };
        var data = await ReadStatusDataAsync(entry.Path, cancellationToken);
        return new TemplateRepositoryStatus
        {
            Success = true, RepositoryId = entry.Id, Branch = data.Branch, Head = data.Head,
            Dirty = data.Dirty, Ahead = data.Ahead, Behind = data.Behind, Changes = data.Changes,
        };
    }

    public async Task<List<RepositoryTemplate>> TemplatesAsync(string id, CancellationToken cancellationToken)
    {
        var entry = await FindAsync(id);
        var templates = new List<RepositoryTemplate>();
        if (entry == null) return templates;
        var root = Path.Combine(entry.Path, "templates");
        if (!Directory.Exists(root)) return templates;
        foreach (var directory in Directory.GetDirectories(root).OrderBy(path => path))
        {
            var files = Directory.GetFiles(directory)
                .Select(file => new TemplateFile { Name = Path.GetFileName(file), Size = new FileInfo(file).Length })
                .OrderBy(file => file.Name).ToList();
            templates.Add(new RepositoryTemplate
            {
                Name = Path.GetFileName(directory), Path = directory, Files = files, Tags = ReadTags(directory),
            });
        }
        return templates;
    }

    public async Task<string> ReadFileAsync(string id, string template, string file, CancellationToken cancellationToken)
        => await File.ReadAllTextAsync(ResolveTemplateFile(id, template, file), cancellationToken);

    public async Task WriteFileAsync(string id, string template, string file, string content, CancellationToken cancellationToken)
    {
        var entry = await FindAsync(id);
        if (entry == null) throw new InvalidOperationException("仓库未登记");
        if (entry.Official) throw new InvalidOperationException("官方模板仓库是只读的，请先配置自己的仓库。");
        await File.WriteAllTextAsync(ResolveTemplateFile(id, template, file), content, cancellationToken);
    }

    public async Task<TemplateRepositoryCommitResult> CommitAsync(
        string id, string template, string message, bool push, CancellationToken cancellationToken)
    {
        var result = new TemplateRepositoryCommitResult();
        var entry = await FindAsync(id);
        if (entry == null) { result.Logs.Add("仓库未登记"); return result; }
        if (entry.Official) { result.Logs.Add("官方模板仓库是只读的，不能提交。"); return result; }
        if (!IsSimpleName(template)) { result.Logs.Add("模板名不合法"); return result; }
        if (string.IsNullOrWhiteSpace(message)) { result.Logs.Add("提交信息不能为空"); return result; }

        var relative = $"templates/{template}";
        var add = await RunGitAsync(entry.Path, new[] { "add", "--", relative }, cancellationToken);
        if (!add.Success) { result.Logs.Add(add.Error); return result; }
        var commit = await RunGitAsync(entry.Path, new[] { "commit", "-m", message, "--", relative }, cancellationToken);
        if (!commit.Success) { result.Logs.Add(string.IsNullOrWhiteSpace(commit.Error) ? "git commit 失败" : commit.Error); return result; }

        var hash = await RunGitAsync(entry.Path, new[] { "rev-parse", "--short", "HEAD" }, cancellationToken);
        result.CommitHash = hash.Success ? hash.Output.Trim() : string.Empty;
        result.Success = true;
        result.Logs.Add($"已提交 {result.CommitHash}");

        if (push)
        {
            var pushed = await RunGitAsync(entry.Path, new[] { "push" }, cancellationToken, 300);
            result.Pushed = pushed.Success;
            result.Logs.Add(pushed.Success ? "已推送到远端。" : $"提交成功，但推送失败: {pushed.Error}（可在终端手动 git push 重试）");
        }
        return result;
    }

    public async Task<TemplateRepositoryPullResult> PullAsync(string id, CancellationToken cancellationToken)
    {
        var result = new TemplateRepositoryPullResult();
        var entry = await FindAsync(id);
        if (entry == null) { result.Logs.Add("仓库未登记"); return result; }
        var pull = await RunGitAsync(entry.Path, new[] { "pull", "--ff-only" }, cancellationToken, 300);
        if (!pull.Success)
        {
            result.Logs.Add(string.IsNullOrWhiteSpace(pull.Error) ? "git pull 失败" : pull.Error);
            result.Logs.Add("若有本地未推送提交，请先在终端处理。");
            return result;
        }
        var head = await RunGitAsync(entry.Path, new[] { "rev-parse", "--short", "HEAD" }, cancellationToken);
        result.Success = true;
        result.Head = head.Success ? head.Output.Trim() : string.Empty;
        result.Logs.Add(string.IsNullOrWhiteSpace(pull.Output) ? "已是最新。" : pull.Output.Trim());
        return result;
    }

    public async Task<bool> RemoveAsync(string id)
    {
        var index = await LoadIndexAsync();
        var before = index.Repositories.Count;
        index.Repositories.RemoveAll(item => item.Id == id);
        if (index.Repositories.Count == before) return false;
        await SaveIndexAsync(index);
        return true;
    }

    private async Task<TemplateRepository?> FindAsync(string id)
    {
        var index = await LoadIndexAsync();
        return index.Repositories.FirstOrDefault(item => item.Id == id);
    }

    private string ResolveTemplateFile(string id, string template, string file)
    {
        if (!IsSimpleName(id) || !IsSimpleName(template) || !IsSimpleName(file))
            throw new InvalidOperationException("仓库、模板或文件名不合法");
        var entry = FindAsync(id).GetAwaiter().GetResult();
        if (entry == null) throw new InvalidOperationException("仓库未登记");
        var baseDir = Path.GetFullPath(Path.Combine(entry.Path, "templates", template));
        var candidate = Path.GetFullPath(Path.Combine(baseDir, file));
        var prefix = baseDir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(prefix, StringComparison.Ordinal))
            throw new InvalidOperationException("文件不在允许的模板目录内");
        if (!File.Exists(candidate)) throw new FileNotFoundException("模板文件不存在", candidate);
        return candidate;
    }

    private async Task SaveIndexAsync(TemplateRepositoryIndex index)
    {
        Directory.CreateDirectory(RepositoriesRoot);
        var text = JsonSerializer.Serialize(index, DeckJsonSerializerContext.Default.TemplateRepositoryIndex);
        var temp = IndexPath + ".tmp";
        await File.WriteAllTextAsync(temp, text);
        File.Move(temp, IndexPath, overwrite: true);
    }

    private sealed class StatusData
    {
        public string Branch { get; set; } = string.Empty;
        public string Head { get; set; } = string.Empty;
        public bool Dirty { get; set; }
        public int Ahead { get; set; }
        public int Behind { get; set; }
        public List<string> Changes { get; set; } = new();
    }

    private static async Task<StatusData> ReadStatusDataAsync(string workDir, CancellationToken cancellationToken)
    {
        var branch = await RunGitAsync(workDir, new[] { "rev-parse", "--abbrev-ref", "HEAD" }, cancellationToken);
        var head = await RunGitAsync(workDir, new[] { "rev-parse", "--short", "HEAD" }, cancellationToken);
        var status = await RunGitAsync(workDir, new[] { "status", "--porcelain" }, cancellationToken);
        var upstream = await RunGitAsync(workDir, new[] { "rev-list", "--left-right", "--count", "HEAD...@{upstream}" }, cancellationToken);

        var ahead = 0; var behind = 0;
        if (upstream.Success && !string.IsNullOrWhiteSpace(upstream.Output))
        {
            var parts = upstream.Output.Trim().Split('\t', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2) { int.TryParse(parts[0], out ahead); int.TryParse(parts[1], out behind); }
        }
        return new StatusData
        {
            Branch = branch.Success ? branch.Output.Trim() : string.Empty,
            Head = head.Success ? head.Output.Trim() : string.Empty,
            Dirty = !string.IsNullOrWhiteSpace(status.Output),
            Ahead = ahead, Behind = behind,
            Changes = status.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList(),
        };
    }

    private static async Task<(bool Success, string Output, string Error)> RunGitAsync(
        string workDir, string[] args, CancellationToken cancellationToken, int timeoutSeconds = 60)
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "git", WorkingDirectory = workDir,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                    UseShellExecute = false, CreateNoWindow = true,
                },
            };
            foreach (var arg in args) process.StartInfo.ArgumentList.Add(arg);
            process.Start();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
            var stdoutTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            return (process.ExitCode == 0, await stdoutTask, await stderrTask);
        }
        catch (Exception ex) { return (false, string.Empty, ex.Message); }
    }

    private static List<string> ReadTags(string templateDirectory)
    {
        var sidecar = Path.Combine(templateDirectory, "deck-template.json");
        if (!File.Exists(sidecar)) return new List<string>();
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(sidecar));
            if (!document.RootElement.TryGetProperty("tags", out var tags)) return new List<string>();
            return tags.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString() ?? string.Empty).Where(value => value.Length > 0).ToList();
        }
        catch { return new List<string>(); }
    }

    public static string DeriveId(string repository)
    {
        var value = OfficialTemplateRepositories.Normalize(repository);
        var parts = value.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var host = parts.Length > 0 ? parts[0] : "repo";
        var owner = parts.Length > 1 ? parts[^2] : "owner";
        var name = parts.Length > 2 ? parts[^1] : "templates";
        // string.GetHashCode() 在 .NET 每次进程启动会随机化，导致同一 URL 反复登记成不同 id。
        // 使用稳定的 SHA256 前缀，确保同一仓库永远映射到同一 id。
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(value)))[..8].ToLowerInvariant();
        var slug = string.Join("-", new[] { host, owner, name }
            .Select(part => new string(part.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray()))
            .Where(part => part.Length > 0));
        return $"{slug}-{hash}";
    }

    private static bool IsValidRepository(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 512 || value.Any(char.IsControl)) return false;
        return value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("git@", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("file://", StringComparison.OrdinalIgnoreCase)
            || Path.IsPathRooted(value);
    }

    private static bool IsValidBranch(string value)
        => !string.IsNullOrWhiteSpace(value) && value.Length <= 128 && !value.Contains("..")
           && !value.Any(char.IsControl) && value == value.Trim();

    private static bool IsSimpleName(string value)
        => !string.IsNullOrWhiteSpace(value) && value != "." && value != ".."
           && !value.Contains('/') && !value.Contains('\\') && !value.Contains('\0');

    private static string GetHomeDirectory()
        => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) is { Length: > 0 } home
            ? home : Environment.GetEnvironmentVariable("HOME")
                     ?? Environment.GetEnvironmentVariable("USERPROFILE") ?? Path.GetTempPath();
}
