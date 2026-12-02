/**
 * 更新检查：只读查询 Releases，不下载不安装。
 * - 国内优先 Gitee，失败回退 GitHub（Gitee API 需 token，故以 GitHub 为主）。
 * - App Store 构建由 store 标识接管，提示去 App Store 更新。
 * - 自动下载仅在配置了 updater 签名与发布产物时才有意义，当前仅保存偏好并如实说明。
 */

export type UpdateChannel = "gitee" | "github" | "appstore";

export type UpdateInfo = {
  channel: UpdateChannel;
  current: string;
  latest: string;
  tag: string;
  notes: string;
  publishedAt: string;
  downloadPage: string;
  hasUpdate: boolean;
};

export type UpdateResult =
  | { ok: true; info: UpdateInfo }
  | { ok: false; error: string; tried: string[] };

const GITHUB_API = "https://api.github.com/repos/chatterzhao/deck/releases/latest";
const GITHUB_PAGE = "https://github.com/chatterzhao/deck/releases/latest";
const GITEE_PAGE = "https://gitee.com/zhaoquan/deck/releases";

function normalizeVersion(value: string): string {
  return value.trim().replace(/^v/i, "");
}

function compareVersions(a: string, b: string): number {
  const pa = normalizeVersion(a).split(/[.\-]/).map((x) => parseInt(x, 10) || 0);
  const pb = normalizeVersion(b).split(/[.\-]/).map((x) => parseInt(x, 10) || 0);
  for (let i = 0; i < Math.max(pa.length, pb.length); i++) {
    const diff = (pa[i] ?? 0) - (pb[i] ?? 0);
    if (diff !== 0) return diff;
  }
  return 0;
}

export function parseGitHubRelease(payload: unknown, current: string): UpdateInfo {
  const data = payload as { tag_name?: string; name?: string; body?: string; published_at?: string; html_url?: string };
  const tag = data.tag_name ?? "";
  const latest = normalizeVersion(tag);
  return {
    channel: "github",
    current: normalizeVersion(current),
    latest,
    tag,
    notes: data.body ?? "",
    publishedAt: data.published_at ?? "",
    downloadPage: data.html_url || GITHUB_PAGE,
    hasUpdate: Boolean(latest) && compareVersions(latest, current) > 0,
  };
}

/** Tauri 桌面端：检查最新版本。带 6 秒超时，避免网络不好时卡住。 */
export async function checkUpdate(current: string, channel: UpdateChannel): Promise<UpdateResult> {
  if (channel === "appstore") {
    return {
      ok: true,
      info: {
        channel: "appstore", current: normalizeVersion(current), latest: "", tag: "",
        notes: "", publishedAt: "", downloadPage: "", hasUpdate: false,
      },
    };
  }

  const tried: string[] = [];
  try {
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), 6000);
    tried.push(GITHUB_API);
    const response = await fetch(GITHUB_API, {
      signal: controller.signal,
      headers: { Accept: "application/vnd.github+json", "User-Agent": "deck-desktop" },
    });
    clearTimeout(timer);
    if (!response.ok) throw new Error(`HTTP ${response.status}`);
    const info = parseGitHubRelease(await response.json(), current);
    if (channel === "gitee") info.downloadPage = GITEE_PAGE;
    return { ok: true, info };
  } catch (error) {
    return { ok: false, error: String(error), tried };
  }
}

export function isAppStoreBuild(marketingSource?: string): boolean {
  return Boolean(marketingSource && /app.?store/i.test(marketingSource));
}
