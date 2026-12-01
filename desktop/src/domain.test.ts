import { describe, expect, it } from "vitest";
import {
  buildGitHint,
  buildStatusLabel,
  buildTemplatePublishHint,
  deckValuePoints,
  isValidRepository,
  repositoryLabel,
  tagsOf,
  normalizeSourceName,
  resolveUpstream,
  type Resource,
  type Snapshot,
} from "./domain";

function resource(overrides: Partial<Resource> = {}): Resource {
  return {
    name: "demo-dev",
    path: "/workspace/.deck/images/demo-dev",
    kind: "image",
    complete: true,
    files: [],
    tags: [],
    ...overrides,
  };
}

describe("deck desktop domain", () => {
  it("normalizes sourceConfig that may be a container path", () => {
    expect(normalizeSourceName("/workspace/.deck/custom/my-node")).toBe("my-node");
    expect(normalizeSourceName("C:\\workspace\\.deck\\custom\\my-node")).toBe("my-node");
    expect(normalizeSourceName("  ")).toBeNull();
  });

  it("resolves upstream custom and reports whether it is present locally", () => {
    const image = resource({ sourceConfig: "/workspace/.deck/custom/my-node" });
    expect(resolveUpstream(image, [resource({ name: "other", kind: "custom" })])).toEqual({
      customName: "my-node",
      resolved: false,
    });
    expect(resolveUpstream(image, [resource({ name: "my-node", kind: "custom" })])).toEqual({
      customName: "my-node",
      resolved: true,
    });
    expect(resolveUpstream(resource(), [])).toEqual({ customName: null, resolved: false });
  });

  it("maps build status to readable labels", () => {
    expect(buildStatusLabel("Running")).toBe("运行中");
    expect(buildStatusLabel("Prepared")).toBe("已准备");
    expect(buildStatusLabel(null)).toBe("状态未知");
  });

  it("builds a git hint instead of pretending a commit button exists", () => {
    expect(buildGitHint("my-node", ".env")).toContain("git add '.deck/custom/my-node/.env'");
    expect(buildGitHint("my-node", ".env")).toContain("git commit -m");
  });

  it("derives template tags from sidecar or name prefix", () => {
    expect(tagsOf({ name: "nodejs-default", tags: ["dev", "template"] })).toEqual(["dev", "template"]);
    expect(tagsOf({ name: "nodejs-default", tags: [] })).toEqual(["nodejs"]);
  });

  it("builds a publish command with the chosen tag and overwrite mode", () => {
    const hint = buildTemplatePublishHint("my-node", "/tmp/templates", "my-node", "prod", "overwrite");
    expect(hint).toContain("覆盖已有模板");
    expect(hint).toContain("templates/my-node-prod");
    expect(hint).toContain("git -C '/tmp/templates' push");

    const fresh = buildTemplatePublishHint("my-node", "/tmp/templates", "my-node", "dev", "new");
    expect(fresh).toContain("新建模板");
  });

  it("renders readable repository labels for https and scp URLs", () => {
    expect(repositoryLabel("https://gitee.com/zhaoquan/deck.git")).toBe("zhaoquan/deck");
    expect(repositoryLabel("git@gitee.com:my-team/env-templates.git")).toBe("my-team/env-templates");
  });

  it("validates repository transports before sending to the backend", () => {
    expect(isValidRepository("https://gitee.com/a/b.git")).toBe(true);
    expect(isValidRepository("git@gitee.com:a/b.git")).toBe(true);
    expect(isValidRepository("rm -rf /")).toBe(false);
    expect(isValidRepository("  ")).toBe(false);
  });

  it("explains Deck value using the real template source and git tracking state", () => {
    const snapshot: Snapshot = {
      root: "/demo",
      templateSource: {
        repository: "https://gitee.com/my-team/env.git",
        branch: "prod",
        cacheTtl: "24h",
        autoUpdate: true,
        official: false,
        configured: true,
        custom: true,
      },
      templates: [resource({ name: "nodejs-default", kind: "template" })],
      custom: [resource({ name: "my-node", kind: "custom" })],
      images: [],
      customTracked: true,
      hasVcs: true,
    };
    const points = deckValuePoints(snapshot);
    expect(points[0].title).toBe("自有模板仓库");
    expect(points[0].detail).toContain("my-team/env");
    expect(points[1].title).toBe("配置由项目 git 管理");
    expect(points[2].detail).toContain("不锁死");
  });
});
