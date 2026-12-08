export type DesktopResourceKind = "image" | "custom" | "template";

/** custom sync --json 的结构化输出：含写入前自动备份的路径。 */
export function parseSyncResult(text: string): { success: boolean; strategy: string; backup: string } | null {
  try {
    const value = JSON.parse(text);
    if (!value || typeof value !== "object" || typeof value.success !== "boolean") return null;
    return {
      success: value.success,
      strategy: typeof value.strategy === "string" ? value.strategy : "",
      backup: typeof value.backup === "string" ? value.backup : "",
    };
  } catch {
    return null;
  }
}

export function buildStartArgs(kind: DesktopResourceKind, name: string, engine: string): string[] {
  const targetType = kind === "image" ? "image" : kind === "custom" ? "config" : "template";
  const workflow = kind === "template" ? ["--workflow", "editable"] : [];
  return [
    "start",
    "--target",
    `${targetType}:${name}`,
    ...workflow,
    "--engine",
    engine,
    "--environment",
    "dev",
    "--yes",
    "--no-interactive",
  ];
}

export function buildLifecycleArgs(action: "stop" | "restart" | "logs", name: string, engine: string): string[] {
  return [action, name, "--engine", engine];
}

export function buildCustomCleanArgs(name: string): string[] {
  return ["custom", "clean", name, "--yes"];
}

/** 从配置的模板仓库重新同步模板；这是 Deck 自动拉取官方配置文件的方式。 */
/** 展示当前模板仓库、分支与同步策略。 */
/** 模板仓库工作副本命令（CLI 新增，桌面端通过 run_deck_json 获取结构化结果）。 */
export function buildRepoListArgs(): string[] {
  return ["templates", "repo", "list", "--json"];
}

export function buildRepoAddArgs(repository: string, branch: string, path?: string): string[] {
  return [
    "templates", "repo", "add", repository,
    "--branch", branch, "--json",
    ...(path && path.trim() ? ["--path", path.trim()] : []),
  ];
}

export function buildRepoTemplatesArgs(id: string): string[] {
  return ["templates", "repo", "templates", id, "--json"];
}

export function buildRepoStatusArgs(id: string): string[] {
  return ["templates", "repo", "status", id, "--json"];
}

export function buildRepoReadArgs(id: string, template: string, file: string): string[] {
  return ["templates", "repo", "read", id, "--template", template, "--file", file, "--json"];
}

export function buildRepoCommitArgs(id: string, template: string, message: string, push: boolean): string[] {
  return [
    "templates", "repo", "commit", id,
    "--template", template, "--message", message,
    ...(push ? ["--push"] : []), "--json",
  ];
}

export function buildRepoPullArgs(id: string): string[] {
  return ["templates", "repo", "pull", id, "--json"];
}

/** 直接创建独立 custom（不依赖模板）。 */
export function buildCustomInitArgs(name: string): string[] {
  return ["custom", "init", name];
}

/** 检测 custom 与 images 快照的漂移。 */
export function buildDriftArgs(projectRoot: string): string[] {
  return ["templates", "drift", "--project", projectRoot, "--json"];
}

/** 读取项目下所有 custom 的血缘与一致性状态。 */
export function buildCustomLineageArgs(projectRoot: string): string[] {
  return ["custom", "lineage", "--project", projectRoot, "--json"];
}

/** 把仓库模板复制到指定项目成为 custom（在目标项目 cwd 下执行）。 */
export function buildTemplateUseArgs(name: string, template: string): string[] {
  return ["custom", "create", name, template];
}

/** 同步官方模板（使用项目 config.json 中配置的仓库）。 */
export function buildTemplatesUpdateArgs(): string[] {
  return ["templates", "update"];
}

/** 删除容器；removeImage 时连带删除容器镜像（不动 .deck/images 配置快照）。 */
export function buildRmArgs(containerName: string, engine: string, removeImage: boolean): string[] {
  return [
    "rm", containerName, "--force",
    ...(removeImage ? ["--remove-image"] : []),
    "--engine", engine,
  ];
}

/** 清理 images 配置快照；configOnly 时只删配置目录，不查容器/镜像。 */
export function buildImagesCleanArgs(imageName: string, engine: string, configOnly: boolean): string[] {
  return [
    "images", "clean", "--name", imageName, "--yes",
    ...(configOnly ? ["--config-only"] : []),
    "--engine", engine,
  ];
}

/** 只从 Custom 生成 images 快照，不构建镜像、不启动容器（分步流程第一步）。 */
export function buildImagesCreateArgs(customName: string, engine: string): string[] {
  return ["images", "create", customName, "--engine", engine];
}

/** 从项目根目录已有的 Dockerfile/compose/.env 导入为 images 快照。 */
export function buildImagesImportArgs(name: string, engine: string): string[] {
  return ["images", "import", name, "--from", ".", "--engine", engine];
}

/** 把项目根目录已有容器配置接管为项目模板（template 层）。 */
export function buildTemplatesAdoptArgs(name: string, from: string): string[] {
  return ["templates", "adopt", name, "--from", from];
}

/** 把外部目录已有容器配置纳入为可编辑 Custom，并记录来源路径用于差异跟踪。 */
export function buildCustomImportArgs(name: string, from: string): string[] {
  return ["custom", "import", name, "--from", from, "--json"];
}

/** 处理外部来源与 Deck 副本的差异（显式决策）。 */
export function buildCustomSyncArgs(name: string, strategy: "from-origin" | "to-origin" | "keep-local"): string[] {
  return ["custom", "sync", name, "--strategy", strategy, "--json"];
}
