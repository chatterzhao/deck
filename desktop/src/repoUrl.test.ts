import { describe, expect, it } from "vitest";
import { buildCandidates, classifyRepoError, isChinaUnfriendly, parseRepoSlug } from "./repoUrl";

describe("repoUrl", () => {
  it("parses https, scp-style and gh-cli formats", () => {
    expect(parseRepoSlug("https://github.com/owner/repo.git")).toEqual({ host: "github.com", owner: "owner", repo: "repo" });
    expect(parseRepoSlug("git@gitee.com:team/env.git")).toEqual({ host: "gitee.com", owner: "team", repo: "env" });
    expect(parseRepoSlug("gh:owner/repo")).toEqual({ host: "github.com", owner: "owner", repo: "repo" });
    expect(parseRepoSlug("github:owner/repo")).toEqual({ host: "github.com", owner: "owner", repo: "repo" });
    expect(parseRepoSlug("nonsense")).toBeNull();
  });

  it("builds https/ssh/gh candidates in order", () => {
    const candidates = buildCandidates("github.com/owner/repo");
    expect(candidates.map((item) => item.format)).toEqual(["https", "ssh", "gh-cli"]);
    expect(candidates[0].url).toBe("https://github.com/owner/repo.git");
    expect(candidates[1].url).toBe("git@github.com:owner/repo.git");
    expect(buildCandidates("gitee.com/team/env").map((item) => item.format)).toEqual(["https", "ssh"]);
  });

  it("classifies network vs auth failures", () => {
    expect(classifyRepoError("Failed to connect: timeout", "github.com")).toBe("network");
    expect(classifyRepoError("Permission denied (publickey)", "github.com")).toBe("auth");
    expect(classifyRepoError("something else", "gitee.com")).toBe("unknown");
    expect(isChinaUnfriendly("github.com")).toBe(true);
    expect(isChinaUnfriendly("gitee.com")).toBe(false);
  });
});
