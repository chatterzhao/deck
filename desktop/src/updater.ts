/**
 * 更新检查：按构建来源与平台自动分流。
 * - App Store 构建（构建期注入）：提示去商店更新，不查 GitHub。
 * - 官网构建：Rust 侧请求 GitHub Releases；国内 Gitee 仅作下载镜像。
 * 网络请求走 Tauri 命令，避免 WebView fetch 的 CSP/代理限制。
 */
import { invoke } from "@tauri-apps/api/core";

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

/** 构建期注入的商店标识由 Vite define 提供；未注入即官网构建。 */
export function detectChannel(): UpdateChannel {
  const store = (globalThis as Record<string, unknown>).__DECK_CHANNEL__;
  if (typeof store === "string" && /app.?store|mas/i.test(store)) return "appstore";
  try {
    const region = new Intl.DateTimeFormat().resolvedOptions().timeZone;
    return /Asia\/Shanghai|Asia\/Chongqing|Asia\/Hong_Kong/i.test(region) ? "gitee" : "github";
  } catch {
    return "github";
  }
}

export async function checkUpdate(current: string, channel: UpdateChannel): Promise<UpdateResult> {
  try {
    const info = await invoke<UpdateInfo>("check_update", { current, channel });
    if (channel === "gitee" && info.downloadPage) {
      info.downloadPage = "https://gitee.com/zhaoquan/deck/releases";
    }
    return { ok: true, info };
  } catch (error) {
    return { ok: false, error: String(error), tried: ["rust:check_update"] };
  }
}
