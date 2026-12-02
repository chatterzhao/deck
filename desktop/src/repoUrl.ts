/**
 * 仓库地址智能规范化：用户输入任意常见格式，产出候选 https/ssh/gh 地址列表。
 * 网络探测由 CLI `templates repo add` 完成（它真正 clone），本模块只负责生成候选与分类错误。
 */

export type RepoFormat = "https" | "ssh" | "gh-cli";

export type RepoCandidate = { format: RepoFormat; url: string };

export function parseRepoSlug(input: string): { host: string; owner: string; repo: string } | null {
  const value = input.trim();
  if (!value) return null;

  const scp = value.match(/^git@([^:]+):([^/]+)\/(.+?)(?:\.git)?$/i);
  if (scp) return { host: scp[1], owner: scp[2], repo: scp[3] };

  const ghCli = value.match(/^(?:gh:|github:|gitee:)([^/]+)\/([^/]+)$/i);
  if (ghCli) return { host: value.toLowerCase().includes("gitee") ? "gitee.com" : "github.com", owner: ghCli[1], repo: ghCli[2] };

  const plain = value.match(/^(?:github\.com|gitee\.com|github|gitee)[:/]([^/]+)\/([^/]+)$/i);
  if (plain) return { host: value.toLowerCase().includes("gitee") ? "gitee.com" : "github.com", owner: plain[1], repo: plain[2] };

  const url = value.match(/^(?:https?|ssh):\/\/([^/]+)\/([^/]+)\/([^/]+?)(?:\.git)?\/?$/i);
  if (url) return { host: url[1], owner: url[2], repo: url[3] };

  return null;
}

export function buildCandidates(input: string): RepoCandidate[] {
  const slug = parseRepoSlug(input);
  if (!slug) return [];
  const { host, owner, repo } = slug;
  const candidates: RepoCandidate[] = [
    { format: "https", url: `https://${host}/${owner}/${repo}.git` },
  ];
  if (host === "github.com" || host === "gitee.com") {
    candidates.push({ format: "ssh", url: `git@${host}:${owner}/${repo}.git` });
  }
  if (host === "github.com") {
    candidates.push({ format: "gh-cli", url: `gh:${owner}/${repo}` });
  }
  return candidates;
}

export function isChinaUnfriendly(host: string): boolean {
  return /github\.com/i.test(host);
}

/** 根据 CLI 错误文本区分网络失败与权限失败，给出准确提示。 */
export function classifyRepoError(message: string, host: string): "network" | "auth" | "unknown" {
  const text = message.toLowerCase();
  if (/denied|permission|401|403|authentication|not found|private|could not read username|no such file/i.test(text)) {
    return "auth";
  }
  if (/timed out|timeout|unable to access|could not resolve|network|connection|failed to connect|ssl|tls|502|503|dns/i.test(text)) {
    return "network";
  }
  void host;
  return "unknown";
}
