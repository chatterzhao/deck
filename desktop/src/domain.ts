/** 桌面端领域模型：三层配置与血缘关系。 */

export type ResourceKind = "image" | "custom" | "template";
export type Layer = "images" | "custom" | "templates";

export type ResourceFile = {
  name: string;
  size: number;
};

export type Resource = {
  name: string;
  path: string;
  kind: ResourceKind;
  complete: boolean;
  containerName?: string | null;
  sourceConfig?: string | null;
  buildStatus?: string | null;
  createdAt?: string | null;
  lastStarted?: string | null;
  files: ResourceFile[];
};

export type Snapshot = {
  root: string;
  config?: unknown;
  templates: Resource[];
  custom: Resource[];
  images: Resource[];
};

export type Upstream = {
  customName: string | null;
  resolved: boolean;
};

const BUILD_STATUS: Record<string, string> = {
  Prepared: "已准备",
  Building: "构建中",
  Built: "已构建",
  Running: "运行中",
  Stopped: "已停止",
  Failed: "构建失败",
  Unknown: "未知",
};

export function buildStatusLabel(status?: string | null): string {
  if (!status) return "状态未知";
  return BUILD_STATUS[status] ?? status;
}

export function formatBytes(size: number): string {
  if (size < 1024) return `${size} B`;
  if (size < 1024 * 1024) return `${(size / 1024).toFixed(1)} KB`;
  return `${(size / 1024 / 1024).toFixed(1)} MB`;
}

/** sourceConfig 可能是名称，也可能是容器内绝对路径，统一取末段名称。 */
export function normalizeSourceName(source?: string | null): string | null {
  if (!source || !source.trim()) return null;
  const parts = source.trim().split(/[\\/]/).filter((part) => part.length > 0);
  return parts.at(-1) ?? null;
}

/** 从 images 的元数据解析上游 custom；是否能与当前项目配置对应上单独标记。 */
export function resolveUpstream(image: Resource, custom: Resource[]): Upstream {
  const name = normalizeSourceName(image.sourceConfig);
  if (!name) return { customName: null, resolved: false };
  return {
    customName: name,
    resolved: custom.some((item) => item.name === name),
  };
}

/** Deck CLI 没有 git 提交封装命令，保存配置后给出可执行的终端提示。 */
export function buildGitHint(name: string, file: string): string {
  const relative = `.deck/custom/${name}/${file}`;
  const escaped = relative.replace(/'/g, "'\\''");
  return `git add '${escaped}' && git commit -m "配置变更: ${name}/${file}"`;
}

/** 不能从 UI 安全执行的操作，统一给出终端提示。 */
export function buildTemplateOverrideHint(name: string): string {
  return `deck custom create <新配置名> ${name}`;
}
