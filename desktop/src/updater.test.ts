import { describe, expect, it } from "vitest";
import { isAppStoreBuild, parseGitHubRelease } from "./updater";

const payload = {
  tag_name: "v1.3.0",
  name: "Release 1.3.0",
  body: "bug fixes",
  published_at: "2026-12-01T00:00:00Z",
  html_url: "https://github.com/chatterzhao/deck/releases/tag/v1.3.0",
};

describe("updater", () => {
  it("parses GitHub release and detects update", () => {
    const info = parseGitHubRelease(payload, "1.2.0");
    expect(info.latest).toBe("1.3.0");
    expect(info.hasUpdate).toBe(true);
    expect(info.downloadPage).toContain("v1.3.0");
  });

  it("treats equal or older version as no update", () => {
    expect(parseGitHubRelease(payload, "1.3.0").hasUpdate).toBe(false);
    expect(parseGitHubRelease(payload, "2.0.0").hasUpdate).toBe(false);
  });

  it("detects App Store builds", () => {
    expect(isAppStoreBuild("App Store")).toBe(true);
    expect(isAppStoreBuild("github")).toBe(false);
  });
});
