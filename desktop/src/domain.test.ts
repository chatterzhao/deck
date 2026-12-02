import { describe, expect, it } from "vitest";
import { buildStatusLabel, formatBytes, isValidRepository, repositoryLabel, tagsOf, type Resource } from "./domain";

const resource = (overrides: Partial<Resource> = {}): Resource => ({
  name: "demo", path: "/tmp/demo", kind: "custom", complete: true,
  files: [], tags: [], ...overrides,
});

describe("domain primitives", () => {
  it("formats bytes and build status", () => {
    expect(formatBytes(512)).toBe("512 B");
    expect(formatBytes(2048)).toBe("2.0 KB");
    expect(buildStatusLabel("Running")).toBe("运行中");
    expect(buildStatusLabel(null)).toBe("状态未知");
  });

  it("validates and labels repositories", () => {
    expect(isValidRepository("https://gitee.com/a/b.git")).toBe(true);
    expect(isValidRepository("rm -rf /")).toBe(false);
    expect(repositoryLabel("git@gitee.com:my-team/env.git")).toBe("my-team/env");
  });

  it("falls back tags to name prefix", () => {
    expect(tagsOf(resource({ tags: ["dev"] }))).toEqual(["dev"]);
    expect(tagsOf(resource({ name: "nodejs-prod" }))).toEqual(["nodejs"]);
  });
});
