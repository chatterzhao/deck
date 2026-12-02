import { describe, expect, it } from "vitest";
import { detectChannel } from "./updater";

describe("updater channel detection", () => {
  it("returns a valid channel", () => {
    expect(["gitee", "github", "appstore"]).toContain(detectChannel());
  });

  it("prefers appstore when build-time channel is injected", () => {
    (globalThis as Record<string, unknown>).__DECK_CHANNEL__ = "appstore";
    expect(detectChannel()).toBe("appstore");
    delete (globalThis as Record<string, unknown>).__DECK_CHANNEL__;
  });
});
