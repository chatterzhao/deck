import { describe, expect, it } from "vitest";
import { readViewport, saveViewport, viewportKey, type ViewportStore } from "./viewport";

function fakeStore(): ViewportStore {
  const data = new Map<string, string>();
  return {
    getItem: (key) => data.get(key) ?? null,
    setItem: (key, value) => { data.set(key, value); },
  };
}

describe("viewport persistence", () => {
  it("isolates viewports by project root", () => {
    expect(viewportKey("/a")).not.toBe(viewportKey("/b"));
    const store = fakeStore();
    saveViewport("/a", { x: 10, y: 20, zoom: 1.5 }, store);
    expect(readViewport("/a", store)).toEqual({ x: 10, y: 20, zoom: 1.5 });
    expect(readViewport("/b", store)).toBeNull();
  });

  it("ignores malformed or implausible saved values", () => {
    const store = fakeStore();
    store.setItem(viewportKey("/a"), "not json");
    expect(readViewport("/a", store)).toBeNull();
    store.setItem(viewportKey("/a"), JSON.stringify({ x: 0, y: 0, zoom: 0 }));
    expect(readViewport("/a", store)).toBeNull();
    store.setItem(viewportKey("/a"), JSON.stringify({ x: "1", y: 0, zoom: 1 }));
    expect(readViewport("/a", store)).toBeNull();
  });

  it("round-trips a valid viewport and tolerates a missing store", () => {
    const store = fakeStore();
    const viewport = { x: -120.5, y: 64, zoom: 0.75 };
    saveViewport("/a", viewport, store);
    expect(readViewport("/a", store)).toEqual(viewport);
    expect(() => saveViewport("/a", viewport, null)).not.toThrow();
    expect(readViewport("/a", null)).toBeNull();
  });
});
