import { describe, expect, it } from "vitest";
import { lineageBadge, parseLineage, type CustomLineage } from "./lineage";

const item = (overrides: Partial<CustomLineage> = {}): CustomLineage => ({
  customName: "demo",
  customPath: "/p/.deck/custom/demo",
  source: { template: "demo", repository: "gitee", sourceHash: "abc", createdAt: "2026-12-01" },
  currentHash: "abc",
  matchesSource: true,
  templateAvailable: true,
  upstreamChanged: false,
  label: "与上游一致",
  ...overrides,
});

describe("lineage domain", () => {
  it("badges matching, modified and independent customs", () => {
    expect(lineageBadge(item(), "zh-CN").kind).toBe("same");
    expect(lineageBadge(item({ matchesSource: false, label: "已修改" }), "zh-CN").kind).toBe("modified");
    expect(lineageBadge(item({ source: null }), "zh-CN").kind).toBe("independent");
  });

  it("shows upstream-changed nuance without claiming modification", () => {
    const badge = lineageBadge(item({ upstreamChanged: true }), "zh-CN");
    expect(badge.kind).toBe("same");
    expect(badge.text).toContain("上游已更新");
  });

  it("localizes badge text in English", () => {
    expect(lineageBadge(item(), "en").text).toBe("Matches upstream");
    expect(lineageBadge(item({ matchesSource: false }), "en").text).toBe("Modified");
    expect(lineageBadge(item({ source: null }), "en").text).toBe("Standalone · no upstream");
    expect(lineageBadge(null, "en").text).toBe("Unknown");
    expect(lineageBadge(item({ upstreamChanged: true }), "en").text).toBe("Unchanged · upstream updated");
  });

  it("badges external-origin drift on the canvas", () => {
    const external = (drift: string) => item({
      source: { template: "", repository: "gitee", sourceHash: "abc", createdAt: "2026-12-01", originKind: "external", originPath: "/other/app" },
      originDrift: drift,
    });
    expect(lineageBadge(external("in-sync"), "en").text).toBe("In sync with external origin");
    expect(lineageBadge(external("origin-changed"), "en")).toEqual({ text: "External origin changed", kind: "modified" });
    expect(lineageBadge(external("unavailable"), "en").kind).toBe("independent");
  });

  it("parses external-origin drift fields", () => {
    const report = parseLineage(JSON.stringify({
      projectRoot: "/p",
      customs: [{
        ...item(), source: {
          ...item().source, originKind: "external", originPath: "/other/app",
          localBaselineHash: "base",
        },
        originAvailable: true, currentOriginHash: "new", originChanged: true,
        originDrift: "origin-changed",
      }],
    }));
    const custom = report.customs[0];
    expect(custom.source?.originPath).toBe("/other/app");
    expect(custom.source?.originKind).toBe("external");
    expect(custom.originDrift).toBe("origin-changed");
    expect(custom.originChanged).toBe(true);
  });

  it("parses CLI lineage report", () => {
    const report = parseLineage(JSON.stringify({
      projectRoot: "/p", customs: [item()],
    }));
    expect(report.customs[0].customName).toBe("demo");
    expect(() => parseLineage("{}")).toThrow();
  });
});
