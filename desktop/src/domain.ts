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
  tags: string[];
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

/** Deck 的价值主张：配置在 git 中管理、可迁移、来自可替换的仓库。 */
export type ValuePoint = {
  title: string;
  detail: string;
};

export function deckValuePoints(snapshot: Snapshot): ValuePoint[] {
  const source = snapshot.templateSource;
  return [
    {
      title: source.official ? "官方模板仓库" : "自有模板仓库",
      detail: source.official
        ? `当前使用 Deck 官方仓库（${repositoryLabel(source.repository)}）。模板每次 start 都会从仓库同步，不在本地固化。`
        : `配置来自你的仓库 ${repositoryLabel(source.repository)}（${source.branch}）。团队改配置就是改 git，与 Deck 工具解耦。`,
    },
    {
      title: snapshot.customTracked ? "配置由项目 git 管理" : "配置尚未纳入 git",
      detail: snapshot.customTracked
        ? ".deck/custom 参与项目版本控制，可查看变更、提交、推送；镜像快照与配置一一对应。"
        : ".deck/custom 未纳入 git。建议提交到项目仓库，才能让团队复用并追溯环境配置。",
    },
    {
      title: "不锁死在具体项目",
      detail: `同一套配置不锁死在单个项目：模板仓库可被多个项目共用，当前已管理 ${snapshot.templates.length} 个模板、${snapshot.custom.length} 套项目配置、${snapshot.images.length} 份构建快照。`,
    },
  ];
}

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

export type PublishMode = "overwrite" | "new";

/**
 * 发布配置到模板仓库：Deck CLI 未封装模板发布，且这涉及远程仓库推送，
 * 因此生成确定的 git 命令供用户核对并在终端执行。
 */
export function buildTemplatePublishHint(
  customName: string,
  templateRepo: string,
  targetName: string,
  tag: string,
  mode: PublishMode,
): string {
  const target = `${targetName}-${tag}`;
  const action = mode === "overwrite" ? "覆盖已有模板" : "新建模板";
  const repo = templateRepo.replace(/'/g, "'\\''");
  const source = `.deck/custom/${customName}`;

  return [
    `# ${action}: ${customName} -> ${target} (tag: ${tag})`,
    `cp -R '${source}/.' '${repo}/templates/${target}/'`,
    `git -C '${repo}' add 'templates/${target}'`,
    `git -C '${repo}' commit -m '模板: ${target} (来自 ${customName})'`,
    `git -C '${repo}' push`,
  ].join("\n");
}

/** 模板标签优先取 deck-template.json，缺失时按名字前缀推断。 */
export function tagsOf(resource: { name: string; tags: string[] }): string[] {
  if (resource.tags.length > 0) return resource.tags;
  const prefix = resource.name.split("-")[0];
  return prefix ? [prefix] : [];
}
