/** 仓库地址解析：把用户输入的常见格式收敛成 host/owner/repo，供 SSH 别名匹配等场景使用。 */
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
