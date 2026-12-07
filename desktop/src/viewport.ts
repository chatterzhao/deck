/** 画布视口持久化：按项目隔离，与节点位置存储分开，避免互相覆盖。 */
export type Viewport = { x: number; y: number; zoom: number };

export type ViewportStore = {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
};

export function viewportKey(projectRoot: string | null): string {
  return `deck:viewport:${projectRoot ?? "none"}`;
}

export function readViewport(projectRoot: string | null, store: ViewportStore | null): Viewport | null {
  if (!store) return null;
  try {
    const raw = store.getItem(viewportKey(projectRoot));
    if (!raw) return null;
    const value = JSON.parse(raw);
    if (
      typeof value?.x === "number" && Number.isFinite(value.x) &&
      typeof value?.y === "number" && Number.isFinite(value.y) &&
      typeof value?.zoom === "number" && Number.isFinite(value.zoom) && value.zoom > 0
    ) {
      return { x: value.x, y: value.y, zoom: value.zoom };
    }
    return null;
  } catch {
    return null;
  }
}

export function saveViewport(projectRoot: string | null, viewport: Viewport, store: ViewportStore | null): void {
  if (!store) return;
  try {
    store.setItem(viewportKey(projectRoot), JSON.stringify(viewport));
  } catch {
    /* 隐私模式下 localStorage 不可用时静默降级 */
  }
}
