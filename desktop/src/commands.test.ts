import { describe, expect, it } from "vitest";
import {
  buildCustomCleanArgs,
  buildCustomCreateArgs,
  buildCustomEditArgs,
  buildImagesInfoArgs,
  buildImageCleanArgs,
  buildLifecycleArgs,
  buildPsArgs,
  buildStartArgs,
  buildTemplatesConfigArgs,
  buildTemplatesUpdateArgs,
} from "./commands";

describe("desktop Deck command construction", () => {
  it("builds an image start command", () => {
    expect(buildStartArgs("image", "demo-dev", "podman")).toEqual([
      "start", "--target", "image:demo-dev", "--engine", "podman",
      "--environment", "dev", "--yes", "--no-interactive",
    ]);
  });

  it("builds a custom start command", () => {
    expect(buildStartArgs("custom", "my-node", "docker")[2]).toBe("config:my-node");
  });

  it("adds editable workflow for templates", () => {
    expect(buildStartArgs("template", "dotnet", "kiri")).toContain("editable");
  });

  it("builds lifecycle commands without shell concatenation", () => {
    expect(buildLifecycleArgs("logs", "demo dev", "docker")).toEqual([
      "logs", "demo dev", "--engine", "docker",
    ]);
  });

  it("builds noninteractive cleanup commands", () => {
    expect(buildImageCleanArgs("demo-dev", "podman")).toEqual([
      "images", "clean", "--name", "demo-dev", "--yes", "--engine", "podman",
    ]);
    expect(buildCustomCleanArgs("my-node")).toEqual(["custom", "clean", "my-node", "--yes"]);
  });

  it("builds read-only inspection commands", () => {
    expect(buildPsArgs("podman")).toEqual(["ps", "--all", "--engine", "podman"]);
    expect(buildImagesInfoArgs("demo-dev")).toEqual(["images", "info", "demo-dev"]);
    expect(buildCustomEditArgs("my-node")).toEqual(["custom", "edit", "my-node"]);
  });

  it("uses the template name as the custom create filter", () => {
    expect(buildCustomCreateArgs("my-node", "nodejs-default")).toEqual([
      "custom", "create", "my-node", "nodejs-default",
    ]);
  });

  it("builds template repository inspection and sync commands", () => {
    expect(buildTemplatesConfigArgs()).toEqual(["templates", "config"]);
    expect(buildTemplatesUpdateArgs()).toEqual(["templates", "update"]);
  });
});
