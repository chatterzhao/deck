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
  engine?: string | null;
  files: ResourceFile[];
  tags: string[];
  managed?: boolean | null;
};

/** 模板仓库是 Deck 的核心：配置来自 git 仓库，而不是锁死在某个项目或工具里。 */
export type TemplateSource = {
  repository: string;
  branch: string;
  cacheTtl: string;
  autoUpdate: boolean;
  official: boolean;
  configured: boolean;
  custom: boolean;
};

export type Snapshot = {
  root: string;
  config?: unknown;
  templateSource: TemplateSource;
  templates: Resource[];
  custom: Resource[];
  images: Resource[];
  customTracked: boolean;
  hasVcs: boolean;
};

/**
 * 是否允许切换当前模板仓库。
 * 一旦项目派生过 Custom 或 Images，血缘链已经落在具体仓库的模板上；
 * 切换 activeRepo 会让画布把已有节点画到另一个仓库名下，因此锁定。
 */
export function canSwitchActiveRepo(snapshot: Snapshot | null): boolean {
  if (!snapshot) return true;
  return snapshot.custom.length === 0 && snapshot.images.length === 0;
}

export const OFFICIAL_TEMPLATE_REPOSITORY = "https://gitee.com/zhaoquan/deck.git";

/** 从一个仓库地址得到易读的展示名，便于用户在切换仓库时核对。 */
export function repositoryLabel(repository: string): string {
  const trimmed = repository.trim().replace(/\.git$/, "");
  const scpStyle = trimmed.match(/^git@[^:]+:(.+)$/);
  const path = scpStyle ? scpStyle[1] : trimmed.replace(/^[a-z]+:\/\//i, "");
  return path.split("/").filter(Boolean).slice(-2).join("/") || trimmed;
}

/** 前端也做一次校验，避免把明显错误的地址发给后端。 */
export function isValidRepository(value: string): boolean {
  const trimmed = value.trim();
  if (!trimmed || trimmed.length > 512 || /[\r\n\0]/.test(trimmed)) return false;
  return /^(https?:\/\/|git@|ssh:\/\/)/i.test(trimmed);
}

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

/** 模板标签优先取 deck-template.json，缺失时按名字前缀推断。 */
export function tagsOf(resource: { name: string; tags: string[] }): string[] {
  if (resource.tags.length > 0) return resource.tags;
  const prefix = resource.name.split("-")[0];
  return prefix ? [prefix] : [];
}
