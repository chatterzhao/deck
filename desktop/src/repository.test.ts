import { describe, expect, it } from "vitest";
import {
  canEditRepo, coreFilesOf, otherFilesOf, parseDrift, parseRepoList, parseRepoTemplates,
  type Repo, type RepoTemplate,
} from "./repository";

const repo = (overrides: Partial<Repo> = {}): Repo => ({
  id: "deck-1",
  repository: "https://gitee.com/zhaoquan/deck.git",
  branch: "main",
  path: "~/.deck/repos/deck-1",
  official: true,
  hasTemplatesDirectory: true,
  dirty: false,
  ahead: 0,
  behind: 0,
  templateCount: 1,
  ...overrides,
});

const template = (): RepoTemplate => ({
  name: "nodejs-default",
  path: "/tmp/templates/nodejs-default",
  files: [
    { name: "Dockerfile", size: 10 },
    { name: "compose.yaml", size: 20 },
    { name: ".env", size: 5 },
    { name: "deck-template.json", size: 30 },
  ],
  tags: ["dev"],
});

describe("repository domain", () => {
  it("marks official repos read-only and custom repos editable", () => {
    expect(canEditRepo(repo())).toBe(false);
    expect(canEditRepo(repo({ official: false }))).toBe(true);
    expect(canEditRepo(null)).toBe(false);
  });

  it("separates core Deck files from auxiliary files", () => {
    const item = template();
    expect(coreFilesOf(item).map((file) => file.name)).toEqual(["Dockerfile", "compose.yaml", ".env"]);
    expect(otherFilesOf(item).map((file) => file.name)).toEqual(["deck-template.json"]);
  });

  it("parses repo list JSON and rejects non-arrays", () => {
    expect(parseRepoList(JSON.stringify([repo()]))[0].id).toBe("deck-1");
    expect(() => parseRepoList("{}")).toThrow();
  });

  it("parses template list JSON", () => {
    expect(parseRepoTemplates(JSON.stringify([template()]))[0].name).toBe("nodejs-default");
  });

  it("parses drift report and counts drifted snapshots", () => {
    const report = {
      projectRoot: "/demo",
      snapshots: [{ imageName: "a", customName: "a", hasDrift: true, files: [] }],
      driftCount: 1,
    };
    const parsed = parseDrift(JSON.stringify(report));
    expect(parsed.driftCount).toBe(1);
    expect(parsed.snapshots[0].hasDrift).toBe(true);
  });
});
