export type DesktopResourceKind = "image" | "custom" | "template";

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

export function buildImageCleanArgs(name: string, engine: string): string[] {
  return ["images", "clean", "--name", name, "--yes", "--engine", engine];
}

export function buildCustomCleanArgs(name: string): string[] {
  return ["custom", "clean", name, "--yes"];
}

export function buildCustomCreateArgs(name: string, template: string): string[] {
  // 第二个参数是模板前缀筛选；传入完整模板名时只会匹配唯一模板
  return ["custom", "create", name, template];
}

export function buildPsArgs(engine: string): string[] {
  return ["ps", "--all", "--engine", engine];
}

export function buildContainerStatusArgs(engine: string): string[] {
  return ["ps", "--engine", engine];
}

export function buildImagesInfoArgs(name: string): string[] {
  return ["images", "info", name];
}

export function buildCustomEditArgs(name: string): string[] {
  return ["custom", "edit", name];
}

/** 从配置的模板仓库重新同步模板；这是 Deck 自动拉取官方配置文件的方式。 */
export function buildTemplatesUpdateArgs(): string[] {
  return ["templates", "update"];
}

/** 展示当前模板仓库、分支与同步策略。 */
export function buildTemplatesConfigArgs(): string[] {
  return ["templates", "config"];
}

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
