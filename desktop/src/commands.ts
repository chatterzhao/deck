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
