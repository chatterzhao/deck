# AGENTS.md —— Deck 项目速览

## 项目地图

- `src/`：.NET 9 CLI（Deck.Console / Core / Services / Infrastructure），`tests/`：xUnit，共 422 个测试。
- `desktop/`：Tauri 2 桌面端（React + Rust），`desktop/src-tauri/tauri.conf.json` 的 `identifier` 是 `com.deck.desktop.mac.zhaoyu`。
- `scripts/build.sh` / `build.ps1`：跨平台构建；`package.sh` / `package.ps1`：平台安装包；`package-desktop.sh`：把 CLI 塞进 Tauri bundle 并构建桌面端。
- macOS 分发三条线：**官网 DMG**（Developer ID Application + 公证）、**官网 PKG**（CLI，需 Developer ID Installer）、**Mac App Store PKG**（Apple Distribution + 3rd Party Mac Developer Installer + 沙盒）。
- `.sh` / `.entitlements` / `.env` 等本地配置不入库；入仓的是 `*.sh.example` / `*.entitlements.example` / `.env.example`。本机生成物在 `scripts/` 和 `scripts/macos/` 下。

## 验证命令（结论必须来自实测）

```bash
dotnet build Deck.sln -c Release          # 0 warning
dotnet test -c Release --no-build --filter "Category!=Integration"   # 422 tests
(cd desktop && npm ci && npm test && npm run build && npx tsc --noEmit)
(cd desktop/src-tauri && cargo test && cargo clippy --lib -- -D warnings)
bash -n scripts/*.sh scripts/*.sh.example 2>/dev/null || true
./scripts/package.sh --version <ver> --no-aot    # 默认打包回归
```

CI 有两个门禁：`Build and test` 和 `Desktop frontend`，都绿才算完成。

## 安全约束

- 不把 Apple ID、App 专用密码、API key、p12 口令写进任何脚本、文档、git 或命令行参数；凭据只在终端交互读入或放本机钥匙串。
- App Store Connect 凭据来自本机已有的 API key 文件；脚本引用 secret 名，不引用值。
- 发布/上架脚本默认 dry-run；真正上传必须显式确认。不执行 `git reset --hard`、不强杀进程。
- 不提交 `dist/`、`build/`、`node_modules/`、`.env`、本地 DB、日志、媒体缓存。
- Mac App Store 包必须沙盒签名；`com.apple.application-identifier` 不能为了本地能跑而删掉。

## 常规行为

- 功能分支从 `develop` 拉，做完合回 `develop`；`main` 只在发版时动。
- push 走现有远端配置（`origin` = Gitee，`github` = GitHub），先推 GitHub 再推 Gitee。
- 改打包/发布脚本后必须本地实测产物，不能只做语法检查。
- 签名公证本机复用 notarytool keychain profile；缺 profile 时脚本给明确命令，不等待输入、不编造凭据。
- 用户要“以后打包发布你自己做好”时：先确认版本号和目标渠道，只生成产物；上传/提交审核前再确认一次。
