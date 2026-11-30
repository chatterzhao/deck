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
