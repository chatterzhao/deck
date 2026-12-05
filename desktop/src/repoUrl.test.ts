import { describe, expect, it } from "vitest";
import { parseRepoSlug } from "./repoUrl";

describe("repoUrl", () => {
  it("parses https, scp-style and gh-cli formats", () => {
    expect(parseRepoSlug("https://github.com/owner/repo.git")).toEqual({ host: "github.com", owner: "owner", repo: "repo" });
    expect(parseRepoSlug("git@gitee.com:team/env.git")).toEqual({ host: "gitee.com", owner: "team", repo: "env" });
    expect(parseRepoSlug("gh:owner/repo")).toEqual({ host: "github.com", owner: "owner", repo: "repo" });
    expect(parseRepoSlug("github:owner/repo")).toEqual({ host: "github.com", owner: "owner", repo: "repo" });
    expect(parseRepoSlug("nonsense")).toBeNull();
  });
});
