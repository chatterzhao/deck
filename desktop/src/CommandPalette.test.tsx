import { describe, expect, it } from "vitest";
import { renderToStaticMarkup } from "react-dom/server";
import CommandPalette from "./CommandPalette";

describe("CommandPalette", () => {
  const actions = [
    { id: "a", label: "Open project", hint: "⌘O", run: () => {} },
    { id: "b", label: "Refresh", run: () => {} },
  ];

  it("renders all actions with the keyboard hint", () => {
    const html = renderToStaticMarkup(
      <CommandPalette lang="en" actions={actions} onClose={() => {}} />,
    );
    expect(html).toContain("Quick actions");
    expect(html).toContain("Open project");
    expect(html).toContain("Refresh");
    expect(html).toContain("↑↓ to select");
  });

  it("uses Chinese labels when the app language is Chinese", () => {
    const html = renderToStaticMarkup(
      <CommandPalette lang="zh-CN" actions={actions} onClose={() => {}} />,
    );
    expect(html).toContain("快速操作");
    expect(html).toContain("输入命令或名称");
  });
});
