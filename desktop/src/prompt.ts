/**
 * 命名输入：只拦截明显不可用的输入，业务命名规则仍由 CLI 负责。
 * Tauri 的 WKWebView 不实现 window.prompt，所有需要输入名字的入口都走应用内弹窗。
 */

export type NameIssue = "empty" | "separator" | "parent" | "control" | "too-long" | null;

export type PromptConfig = {
  title: string;
  description?: string;
  label?: string;
  placeholder?: string;
  defaultValue?: string;
  confirmLabel?: string;
};

export function normalizeName(raw: string): { value: string; issue: NameIssue } {
  const value = raw.trim();
  if (!value) return { value, issue: "empty" };
  if (value.length > 80) return { value, issue: "too-long" };
  if (/[\\/]/.test(value)) return { value, issue: "separator" };
  if (value.includes("..")) return { value, issue: "parent" };
  if (/[\r\n\0]/.test(value)) return { value, issue: "control" };
  return { value, issue: null };
}
