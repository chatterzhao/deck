# Deck Desktop 架构

## 1. 目标与边界

Deck Desktop 是 Deck CLI 的图形化控制台，不重新实现容器编排逻辑。它负责：

- 选择项目根目录并维护当前项目上下文。
- 展示引擎、模板、Custom 与 Images 配置状态。
- 调用 Deck CLI 完成启动、停止、重启、日志、Shell、清理、镜像源和诊断。
- 提供内嵌终端窗口，可运行本地 Shell，也可执行 `deck shell` 进入容器。
- 流式展示命令输出与退出码，对破坏性操作进行二次确认。

CLI 仍是业务与平台兼容性的唯一事实来源。桌面端不得直接拼 `podman`/`docker` 命令，也不得修改 `.deck` 配置结构。

## 2. Kiri 参考结论

参考仓库：`D:/code/my-deck/kiri`（libracoder/kiri，Apache-2.0）。

Kiri 的桌面 UI 采用：

- Windows WebView2、macOS WKWebView、Linux WebKitGTK 原生壳。
- 内嵌单页 HTML/CSS/JavaScript，不依赖浏览器服务器。
- xterm.js 6 + fit/search/web-links addon。
- WebView 消息处理器连接前端与 Rust 引擎。
- 终端输出通过事件推送到页面，输入通过消息回传。

Deck 借鉴其“本地 WebView + xterm + 结构化消息”的信息架构，但不复制 Kiri 代码。Deck 使用 Tauri 2 统一三端 WebView 绑定，减少自行维护 WKWebView/WebKitGTK/WebView2 的成本。

## 3. 技术栈

| 层 | 选型 | 理由 |
|---|---|---|
| 桌面壳 | Tauri 2 + Rust | 小体积、跨平台、原生 WebView、Rust 终端生态 |
| 前端 | React + TypeScript + Vite | 组件化状态视图与终端面板 |
| 终端 | xterm.js + `@xterm/addon-fit` | 与 Kiri 一致的成熟终端体验 |
| PTY | Rust `portable-pty` | Windows ConPTY、Unix PTY 统一抽象 |
| 命令执行 | Rust `std::process` / `tokio::process` | 结构化 argv、流式输出、进程树取消 |
| 测试 | Vitest + Rust `cargo test` + CLI 真实运行回归 | 前端、PTY 与业务边界分别验证 |

## 4. 进程模型

```text
Tauri WebView (React)
  | invoke / Channel
  v
Tauri Rust Core
  |-- Deck Runner ---- deck.exe / deck (CLI sidecar)
  |-- PTY Manager ---- portable-pty ---- PowerShell / bash / deck shell
  |-- Project Store - .deck 只读快照
  `-- Settings Store ~/.deck/desktop/settings.json
```

### 4.1 CLI 发现顺序

1. 桌面应用同目录的 `deck.exe` / `deck`。
2. 环境变量 `DECK_CLI_PATH`。
3. `PATH` 中的 `deck`。

设置页可覆盖路径。启动时执行 `deck -V` 验证版本；不存在时显示安装/路径配置指引，不静默失败。

### 4.1.1 打开项目根目录

`inspect_project_root { path }` 检查所选目录：

- 版本控制标记（`.git`/`.hg`/`.svn`）必须位于所选目录本身，才是项目根目录；若只在上层发现，弹窗提示可能选错目录，由用户确认。
- 已存在 `.deck`：直接扫描并进入工作台。
- 不存在 `.deck`：提示将自动执行 `deck start`，用户确认后**在 PTY 终端中交互式运行** `deck start`（不是通过 `run_deck`，因为其 stdin 为 null，无法交互）。初始化完成后用户点击「刷新」加载配置。

### 4.2 Deck Runner

- 接收结构化参数数组，不使用 `cmd /c` 或 `sh -c` 拼接用户输入。
- 为每次操作生成 `operationId`，通过独立 Tauri Channel 流式发送 stdout、stderr 与 exit，避免全局事件权限和启动竞态。
- 支持取消：Windows 使用任务树终止，Unix 使用进程组信号。
- 命令工作目录固定为用户选择的项目根目录。
- 环境变量仅在子进程中设置，例如 `--engine kiri` 对应 `DOCKER_CONTEXT=kiri`。

### 4.3 PTY Manager

每个终端有独立会话 ID：

- `terminal_open { cwd, shell?, cols, rows, dataChannel, exitChannel } -> id`
- `terminal_write { id, dataBase64 }`
- `terminal_resize { id, cols, rows }`
- `terminal_close { id }`
- 独立 Channel 使用 Base64 传递 PTY 原始字节，避免 UTF-8 有损转换和首屏输出丢失。

终端关闭时释放 PTY、读取线程与子进程。应用退出时关闭全部会话。

## 5. 状态模型

桌面端通过只读扫描生成视图：

- `.deck/config.json`：模板仓库、分支、镜像源。
- `.deck/templates/<name>`：官方模板。
- `.deck/custom/<name>`：用户配置。
- `.deck/images/<name>/.deck-metadata`：镜像、容器名、构建状态。
- `.deck/images/<name>/{Dockerfile,compose.yaml,.env}`：配置完整性。

三层目录不是三类平行资源，而是一条**配置血缘链**：

- `templates` 由远程仓库同步，每次 `start` 覆盖，因此只读；修改必须从模板派生到 `custom`。
- `custom` 是用户配置，建议纳入 git 跟踪，是唯一可编辑层。
- `images` 是构建快照，与镜像/容器一一对应，因此只读；`.deck-metadata.sourceConfig` 记录它来自哪个 custom。

桌面端必须从元数据读取 `sourceConfig`、`buildStatus`、`containerName`，而不是自行推断容器命名。实时容器状态仍以 `deck ps` 输出为准，前端不解析人类可读文本、不直接调用容器引擎。后续若 CLI 提供结构化输出，桌面端优先消费该接口。

## 6. UI 信息架构

工作台按用户的实际任务顺序排布，而非按目录名平铺：

1. **运行实例 Images**（只读）：展示构建状态、容器记录与上游配置名；展开可查看配置快照文件；操作按钮对应 `start` / `stop` / `restart` / `logs` / `shell` / `images info` / `images clean`。实时状态通过「查询容器状态」执行 `deck ps` 查看。
2. **可编辑配置 Custom**：展开查看文件、编辑并保存；保存只写 `.deck/custom/<name>/<file>`，路径须通过边界校验。Deck CLI 没有 git 提交封装命令，因此保存后显示 `git add`/`git commit` 终端提示，可一键发送到终端，不伪造按钮。
3. **上游模板 Templates**（只读）：展开查看模板文件；「派生到 Custom」对应 `deck custom create <新名> <模板名>`，「更新模板」对应 `deck templates update`。

文件读取与写入通过 `read_config_file` / `write_config_file` 两个 Tauri 命令完成：只允许简单文件名，拒绝路径分隔符与 `..`，且只有 `custom` 层可写。

- **终端**：底部可隐藏抽屉，支持多标签与容器 Shell；终端提示可直接写入当前标签。
- **命令输出**：所有长操作显示流式 stdout/stderr 与退出码，失败时保留完整输出。

**按钮映射原则**：CLI 能可靠完成的动作做按钮；只读层不提供编辑控件；CLI 不具备的能力（模板发布、实时状态结构化展示）显示终端命令提示，而不是猜测或伪装成已实现。

### 6.1 多项目与版本管理

桌面端可管理多个项目根目录，保存在 `~/.deck/desktop/settings.json` 的 `projects` 中，侧栏可切换。三层的版本边界不同：

- `custom` 属于**项目自身的 git**。Deck 生成的 `.gitignore` 忽略 `templates/` 与 `images/`，只保留 `custom/`。桌面端提供受控的 `git_custom_status` / `git_custom_commit` / `git_push`（固定 argv、路径边界校验），不支持任意命令。修改流程：编辑文件 → 保存 → 查看变更 → 提交 → 推送。
- `templates` 属于 `config.json.remoteTemplates.repository` 指向的**远程模板仓库**，每次 `start` 覆盖本地。模板可用 `deck-template.json` 声明 `tags`（dev/test/prod/template），发布时选择覆盖同名模板或新建，桌面端生成确定的 git 命令供核对后在终端执行。
- `images` 是构建快照，不参与版本控制。

## 7. 安全约束

- Tauri capability 仅对 `main` 窗口暴露必要的 invoke/Channel/file dialog，不启用远程 URL 加载。
- CSP 禁止外部脚本、样式与连接；xterm 与前端资源本地打包。
- 用户输入通过 argv 传递，不进入 Shell 命令字符串。
- 破坏性操作必须在 UI 确认，并保留 CLI 自身确认。
- Settings 与项目元数据不记录令牌、代理密码或容器环境变量值。
- `deck shell` 与本地终端具有用户权限，界面需明确标识当前目录和目标容器。

## 8. 构建与发布

- 开发：`npm run tauri dev`。
- 检查：`npm run build`、`cargo test`、`npm run tauri build`。
- Windows 需要 WebView2 Runtime 与 Microsoft C++ Build Tools。
- macOS/Linux 使用系统 WebView；Linux 需 WebKitGTK 4.1。
- CLI 与桌面应用同目录发布；安装脚本负责注册 PATH 或开始菜单项。
