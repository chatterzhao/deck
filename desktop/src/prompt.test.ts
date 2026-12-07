import { describe, expect, it } from "vitest";
import { normalizeName } from "./prompt";

describe("normalizeName", () => {
  it("trims surrounding whitespace and accepts a valid name", () => {
    expect(normalizeName("  nodejs-custom  ")).toEqual({ value: "nodejs-custom", issue: null });
  });

  it("rejects an empty name", () => {
    expect(normalizeName("   ")).toEqual({ value: "", issue: "empty" });
  });

  it("rejects path separators so a name cannot escape the config directory", () => {
    expect(normalizeName("a/b").issue).toBe("separator");
    expect(normalizeName("a\\b").issue).toBe("separator");
  });

  it("rejects parent traversals", () => {
    expect(normalizeName("..").issue).toBe("parent");
    expect(normalizeName("a..b").issue).toBe("parent");
  });

  it("rejects control characters and over-long names", () => {
    expect(normalizeName("a\nb").issue).toBe("control");
    expect(normalizeName("a\0b").issue).toBe("control");
    expect(normalizeName("x".repeat(81)).issue).toBe("too-long");
    expect(normalizeName("x".repeat(80)).issue).toBeNull();
  });
});
