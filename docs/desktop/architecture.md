# Deck Desktop 架构

> 面向：贡献者与维护者。最终用户请读 [项目 README](../../README.md)。

[交互架构图](../desktop-architecture.html) — 视图层、IPC、Rust Core 与外部 CLI 的边界。

## 1. 一句话边界

Deck Desktop 是 `deck` CLI 的图形控制台。**CLI 是业务与平台兼容性的唯一事实来源**；桌面端不实现容器编排、不拼 `podman`/`docker` 命令、不修改 `.deck` 配置结构。

## 2. 技术栈

| 层 | 选型 | 证据 |
|---|---|---|
| 桌面壳 | Tauri 2 + Rust | `desktop/src-tauri/tauri.conf.json` |
| 前端 | React 18 + TypeScript + Vite | `desktop/package.json` |
| 画布 | React Flow (`@xyflow/react`) | `desktop/src/CanvasView.tsx` |
| 终端 | xterm.js + `portable-pty` | `desktop/src/TerminalPanel.tsx`、`src-tauri/src/lib.rs` |
| 测试 | Vitest + `cargo test` | `desktop/src/*.test.ts`、`src-tauri/src/lib.rs` 内测试模块 |

## 3. 进程与调用边界

```text
React 视图 (App.tsx)
  ├─ 短查询 → invoke("run_deck_json") → CLI --json → 解析后入 state
  ├─ 长操作 → invoke("run_deck") + Channel → CLI 流式 stdout/stderr/exit
  ├─ 本地扫描 → invoke("scan_project" / "read_config_file")
  ├─ git 受控操作 → invoke("git_custom_status" / "git_custom_commit" / "git_push")
  └─ 终端 → invoke("terminal_open/write/resize/close") → portable-pty
```

两条 CLI 通道的分工（`desktop/src-tauri/src/lib.rs:641`、`lib.rs:683`）：

- `run_deck_json`：一次性捕获 stdout，按行识别 JSON 起点（避开日志里的方括号），供 `templates repo list/templates/status/drift`、`custom lineage` 消费。
- `run_deck`：生成 `operationId`，通过独立 Channel 推送 stdout/stderr/exit；支持取消（Windows 任务树、Unix 进程组）；stdout 为 pipe、`stdin` 为 null。因此交互式 `deck start` 走 PTY，不走这里。

CLI 发现顺序：同目录 `deck` → `DECK_CLI_PATH` → `PATH`；设置页可覆盖。启动时 `deck -V` 验证（`desktop/src/App.tsx:65`）。打包通过 `externalBin: ["bin/deck"]` 将 CLI 置于应用旁。

## 4. 视图与数据流

单一主视图。侧栏入口：画布、容器列表、项目列表、打开项目、终端、诊断，设置置底；另有 ⌘/Ctrl+K 命令面板与 ⌘/Ctrl+1..4、⌘/Ctrl+` 快捷键（详见 README）：

| 视图 | 内容 | 数据来源 |
|---|---|---|
| 画布 | 仓库→模板→Custom→images→容器节点，箭头即动作，可缩放拖拽 | `templates repo list/templates`、`scan_project`、`drift`、`custom lineage` |
| 容器列表 | kiri 风格：项目分组、容器名 + images 名、状态筛选、行内操作 | `scan_project` |
| 项目列表 | 已登记项目卡片、外部来源发现/纳入、来源跟踪与漂移数量 | `scan_project`、`discover_configs`、`custom lineage` |
| 设置 | 语言、主题、引擎、CLI 路径、版本、更新检查、手动同步模板 | 本地偏好 + GitHub Releases + CLI |

点击节点打开右侧 `NodeInspector`，所有操作（编辑、git 提交、重建、容器生命周期、外部来源差异决策）都在该面板完成。项目通过「打开项目」选择本机目录，或在模板派生 Custom 时选目录隐式创建，**没有独立的"新建项目"入口**。

## 5. 状态与持久化

- 项目快照：`scan_project` 只读生成，字段见 `desktop/src/domain.ts`。
- 血缘与一致性：`custom lineage --json` 提供 `.deck-source.json` 与目录内容哈希结果（`desktop/src/lineage.ts`）。哈希排除 `.deck-metadata`、`.deck-source.json` 和 `.env` 的 `PROJECT_NAME` 行——改名是 Deck 的预期行为，不算"用户修改"。
- 偏好：`~/.deck/desktop/settings.json`，含 `projects`、`activeProject`、`engine`、`cliPath`、`lang`、`theme`、`autoDownload`、`updateChannel`。
- 布局：画布节点坐标按 `deck:layout:<projectRoot>`、缩放/平移视口按 `deck:viewport:<projectRoot>`、终端开合按 `deck:terminalOpen` 存入 localStorage，刷新与重启后保留；项目间相互隔离。视口恢复走 `onInit` 单一路径并用就绪门控屏蔽初始化期间的 `onMoveEnd` 写回，避免临时 fitView 覆盖已保存视口。

## 6. 安全约束

- Tauri capability 仅对 `main` 窗口暴露必要 invoke / Channel / file dialog，不启用远程 URL 加载。
- CSP 默认拒绝外联，仅放行 `api.github.com` / `github.com` / `gitee.com` 供更新检查（`tauri.conf.json:23`）；不加载外部脚本样式。
- 所有用户输入经 argv 传递，不进入 shell 字符串；`read_config_file` / `write_config_file` 拒绝路径分隔符与 `..`，且只有 `custom` 层可写。
- 官方模板仓库在 CLI 与 UI 均拒绝编辑/提交；自有仓库可编辑并 `commit [--push]`。
- 破坏性操作 UI 二次确认，CLI 保留自身检查。
- 更新检查只读 Releases；当前构建无签名密钥与发布产物，不自动下载安装。App Store 构建识别后提示去商店更新。

## 7. 构建与检查

```bash
cd desktop
npm install && npm run tauri dev     # 开发
npm test && npm run build            # 前端检查
cd src-tauri && cargo test && cargo clippy --lib -- -D warnings   # Rust 检查
```

Windows 需 WebView2 Runtime 与 MSVC Build Tools；macOS/Linux 用系统 WebView（Linux 需 WebKitGTK 4.1）。CLI 须先构建并置于桌面应用旁，详见 [desktop/README.md](../../desktop/README.md)。

## 8. 已知限制

- 画布节点位置与缩放/平移视口都按 `deck:layout:<projectRoot>` / `deck:viewport:<projectRoot>` 跨会话保留；首次打开或清除记录时回到 fitView 默认视口。
- 仓库节点绑定单个仓库；「设为当前」仅在项目没有 Custom / Images 时可用。一旦已派生下级节点，切换当前仓库会让血缘指向错误来源，因此被锁定；新增仓库统一走「＋ 添加仓库」。
- 容器列表不采集端口 / CPU / 内存，实时状态以 `deck ps` 为准。
- `.deck-metadata` 已统一为带 `format` / `schemaVersion` 标识的规范 JSON；旧的无标识 JSON 与 KEY=VALUE 仅只读兼容，可用 `deck images migrate` 升级。未运行迁移的旧快照仍会在桌面端按历史格式解析。
