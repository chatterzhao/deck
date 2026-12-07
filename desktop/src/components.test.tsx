import { describe, expect, it } from "vitest";
import { renderToStaticMarkup } from "react-dom/server";
import { PromptModal } from "./components";

describe("PromptModal", () => {
  const noop = () => {};

  it("renders an in-app input dialog with the suggested name prefilled", () => {
    const html = renderToStaticMarkup(
      <PromptModal
        config={{ title: "派生为 Custom", description: "自定义名称", defaultValue: "nodejs-default", confirmLabel: "派生" }}
        lang="zh-CN" busy={false} onConfirm={noop} onCancel={noop}
      />,
    );
    expect(html).toContain("派生为 Custom");
    expect(html).toContain("自定义名称");
    expect(html).toContain('value="nodejs-default"');
    expect(html).toContain("取消");
    expect(html).toContain("派生");
  });

  it("uses English labels when the app language is English", () => {
    const html = renderToStaticMarkup(
      <PromptModal
        config={{ title: "Derive to Custom", defaultValue: "node" }}
        lang="en" busy={false} onConfirm={noop} onCancel={noop}
      />,
    );
    expect(html).toContain('value="node"');
    expect(html).toContain("Cancel");
    expect(html).toContain("Confirm");
  });
});
