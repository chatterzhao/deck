import { describe, expect, it } from "vitest";
import { translate, type Lang } from "./i18n";

describe("i18n", () => {
  it("has Chinese and English strings for core navigation", () => {
    expect(translate("zh-CN", "nav.canvas")).toBe("画布");
    expect(translate("en", "nav.canvas")).toBe("Canvas");
    expect(translate("zh-CN", "nav.containers")).toBe("容器列表");
    expect(translate("en", "nav.containers")).toBe("Containers");
  });

  it("interpolates variables", () => {
    expect(translate("zh-CN", "repo.trying", { host: "github.com", format: "ssh" }))
      .toBe("正在尝试 github.com 的 ssh 格式…");
  });

  it("falls back to the key when missing", () => {
    const lang: Lang = "en";
    expect(translate(lang, "__not_defined__")).toBe("__not_defined__");
  });
});
