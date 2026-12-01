# Deck Desktop

Tauri 2 + React + TypeScript 的 Deck 图形控制台。CLI 仍是业务事实来源，桌面通过结构化 argv 调用 `deck`。

## 功能

- 项目目录选择与 `.deck` 只读扫描。
- Images/Custom/Templates 列表及 Start/Stop/Restart/Logs/Shell/Clean。
- 模板更新、同步、清理与镜像源状态/配置。
- 多标签内嵌终端（xterm.js + portable-pty）。
- CLI 路径、默认引擎持久化。
- 命令流式输出、取消与退出码。

## 开发

```bash
cd desktop
npm install
npm run tauri dev
```

需要 Rust、Node 22、系统 WebView（Windows WebView2、macOS WKWebView、Linux WebKitGTK 4.1）。

## 检查

```bash
npm test
npm run build
cd src-tauri
cargo test
cargo build
```

## 打包

先构建 Deck CLI，再将 CLI 放到桌面应用旁边：

```powershell
# Windows
./scripts/package-desktop.ps1 -DeckPath ./src/Deck.Console/bin/Release/net10.0/win-x64/publish/deck.exe
```

```bash
# macOS / Linux
CONFIGURATION=release ./scripts/package-desktop.sh ./src/Deck.Console/bin/Release/net10.0/linux-x64/publish/deck
```

开发时也可用 `DECK_CLI_PATH` 环境变量或在 Settings 中指定 CLI。应用启动时按“同目录 deck → DECK_CLI_PATH → PATH”顺序查找。

## 安全边界

- 不直接调用 Podman/Docker，所有业务操作交给 Deck CLI。
- 终端与 CLI 子进程拥有当前用户权限。
- 破坏性操作在 UI 二次确认，CLI 自身仍保留安全检查。
- 设置保存在 `~/.deck/desktop/settings.json`，不保存令牌或代理密码。
