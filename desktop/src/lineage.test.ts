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
    expect(lineageBadge(item()).kind).toBe("same");
    expect(lineageBadge(item({ matchesSource: false, label: "已修改" })).kind).toBe("modified");
    expect(lineageBadge(item({ source: null })).kind).toBe("independent");
  });

  it("shows upstream-changed nuance without claiming modification", () => {
    const badge = lineageBadge(item({ upstreamChanged: true }));
    expect(badge.kind).toBe("same");
    expect(badge.text).toContain("上游已更新");
  });

  it("parses CLI lineage report", () => {
    const report = parseLineage(JSON.stringify({
      projectRoot: "/p", customs: [item()],
    }));
    expect(report.customs[0].customName).toBe("demo");
    expect(() => parseLineage("{}")).toThrow();
  });
});
