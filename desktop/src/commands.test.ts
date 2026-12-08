import { describe, expect, it } from "vitest";
import {
  buildStartArgs, buildLifecycleArgs, buildCustomCleanArgs,
  buildRepoListArgs, buildRepoAddArgs, buildRepoCommitArgs, buildRepoReadArgs,
  buildCustomInitArgs, buildDriftArgs, buildTemplateUseArgs, buildCustomLineageArgs,
  buildRmArgs, buildImagesCleanArgs, buildImagesCreateArgs, buildCustomSyncArgs, parseSyncResult,
} from "./commands";

describe("parseSyncResult", () => {
  it("extracts the backup path from CLI JSON", () => {
    expect(parseSyncResult('{"success":true,"strategy":"from-origin","backup":"/p/.deck/custom/x/.backup-20260101-1200"}'))
      .toEqual({ success: true, strategy: "from-origin", backup: "/p/.deck/custom/x/.backup-20260101-1200" });
  });

  it("returns null for non-JSON or malformed output", () => {
    expect(parseSyncResult("done")).toBeNull();
    expect(parseSyncResult("{}")).toBeNull();
  });
});

describe("custom sync args", () => {
  it("builds explicit drift-resolution strategies", () => {
    expect(buildCustomSyncArgs("demo", "from-origin")).toEqual(["custom", "sync", "demo", "--strategy", "from-origin", "--json"]);
    expect(buildCustomSyncArgs("demo", "to-origin")).toContain("to-origin");
    expect(buildCustomSyncArgs("demo", "keep-local")).toContain("keep-local");
  });
});

describe("commands", () => {
  it("builds start args for each layer", () => {
    expect(buildStartArgs("image", "demo-dev", "podman")).toEqual([
      "start", "--target", "image:demo-dev", "--engine", "podman",
      "--environment", "dev", "--yes", "--no-interactive",
    ]);
    expect(buildStartArgs("custom", "mine", "docker")).toContain("config:mine");
    expect(buildStartArgs("template", "nodejs", "podman")).toContain("--workflow");
  });

  it("builds lifecycle and clean args", () => {
    expect(buildLifecycleArgs("stop", "demo", "podman")).toEqual(["stop", "demo", "--engine", "podman"]);
    expect(buildCustomCleanArgs("mine")).toEqual(["custom", "clean", "mine", "--yes"]);
  });

  it("builds repository commands with json output", () => {
    expect(buildRepoListArgs()).toEqual(["templates", "repo", "list", "--json"]);
    expect(buildRepoAddArgs("https://gitee.com/a/b.git", "dev", "/tmp/x")).toEqual([
      "templates", "repo", "add", "https://gitee.com/a/b.git", "--branch", "dev", "--json", "--path", "/tmp/x",
    ]);
    expect(buildRepoReadArgs("id", "tpl", "Dockerfile")).toEqual([
      "templates", "repo", "read", "id", "--template", "tpl", "--file", "Dockerfile", "--json",
    ]);
    expect(buildRepoCommitArgs("id", "tpl", "msg", true)).toContain("--push");
  });

  it("builds distinct container vs snapshot deletion commands", () => {
    expect(buildRmArgs("deck_demo", "podman", false)).toEqual([
      "rm", "deck_demo", "--force", "--engine", "podman",
    ]);
    expect(buildRmArgs("deck_demo", "docker", true)).toContain("--remove-image");
    expect(buildImagesCleanArgs("demo-build", "podman", false)).toEqual([
      "images", "clean", "--name", "demo-build", "--yes", "--engine", "podman",
    ]);
    expect(buildImagesCleanArgs("demo-build", "podman", true)).toContain("--config-only");
  });

  it("builds snapshot-only command for the split flow", () => {
    expect(buildImagesCreateArgs("demo", "podman")).toEqual([
      "images", "create", "demo", "--engine", "podman",
    ]);
  });

  it("builds custom, drift, lineage and template-use commands", () => {
    expect(buildCustomInitArgs("my-service")).toEqual(["custom", "init", "my-service"]);
    expect(buildDriftArgs("/demo")).toEqual(["templates", "drift", "--project", "/demo", "--json"]);
    expect(buildCustomLineageArgs("/demo")).toEqual(["custom", "lineage", "--project", "/demo", "--json"]);
    expect(buildTemplateUseArgs("mine", "nodejs-default")).toEqual(["custom", "create", "mine", "nodejs-default"]);
  });
});
