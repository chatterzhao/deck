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
    expect(translate("zh-CN", "repo.sshAliasUsing", { alias: "gh" }))
      .toBe("将使用 SSH 别名 gh 连接");
    expect(translate("en", "repo.sshAliasUsing", { alias: "gh" }))
      .toBe("Connecting with SSH alias gh");
  });

  it("falls back to the key when missing", () => {
    const lang: Lang = "en";
    expect(translate(lang, "__not_defined__")).toBe("__not_defined__");
  });
});
