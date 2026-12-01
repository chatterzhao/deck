using Deck.Core.Models;

namespace Deck.Core.Interfaces;

/// <summary>
/// 模板仓库工作副本服务：管理 ~/.deck/repos/ 下的持久 git clone。
/// 桌面端"仓库优先"体验的后端，与 .deck/templates 只读快照分离。
/// </summary>
public interface ITemplateRepositoryService
{
    string RepositoriesRoot { get; }

    Task<TemplateRepositoryIndex> LoadIndexAsync();

    /// <summary>确保仓库已克隆并登记；已存在则复用。official 由 URL 判定，写入时拒绝。</summary>
    Task<TemplateRepositoryAddResult> AddAsync(
        string repository, string branch, string? path, bool forceRefresh, CancellationToken cancellationToken);

    Task<List<TemplateRepository>> ListAsync(CancellationToken cancellationToken);

    Task<TemplateRepositoryStatus> StatusAsync(string id, CancellationToken cancellationToken);

    Task<List<RepositoryTemplate>> TemplatesAsync(string id, CancellationToken cancellationToken);

    Task<string> ReadFileAsync(string id, string template, string file, CancellationToken cancellationToken);

    Task WriteFileAsync(string id, string template, string file, string content, CancellationToken cancellationToken);

    /// <summary>提交指定模板变更并可选推送；官方仓库拒绝。</summary>
    Task<TemplateRepositoryCommitResult> CommitAsync(
        string id, string template, string message, bool push, CancellationToken cancellationToken);

    Task<TemplateRepositoryPullResult> PullAsync(string id, CancellationToken cancellationToken);

    Task<bool> RemoveAsync(string id);
}
