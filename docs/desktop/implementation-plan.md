# Deck Desktop 实施计划（历史归档）

> **本文已归档**，仅保留最初的阶段划分与验收基线，不代表当前状态。
> 当前设计请读 [产品设计](product-design.md)，实现边界请读 [架构](architecture.md)，
> 最终用户请读 [项目 README](../../README.md)。

## 阶段 0：CLI 职能复核

- [x] 核对所有命令的帮助、参数、默认值、退出码、确认与文档。
- [x] 修复仍存在的空实现、误导提示或跨引擎不一致。
- [x] 保留真实 Podman 运行证据，桌面集成不替代 CLI 测试。

## 阶段 1：桌面骨架

- [x] 在 `desktop/` 创建 Tauri 2 + React + TypeScript + Vite 工程。
- [x] 配置本地 CSP、窗口、图标与最小 capability。
- [x] 实现 CLI 发现、版本探测和项目文件夹选择。
- [x] 实现 Overview 与 Settings 页面。

## 阶段 2：Deck Runner

- [x] 实现结构化 argv 执行与工作目录绑定。
- [x] 实现 stdout/stderr/exit 独立 Channel 流式输出。
- [x] 实现取消与进程树清理。
- [x] 实现 Start/Stop/Restart/Logs/Doctor/Registry/Templates 操作适配。
- [x] 对破坏性操作增加 UI 确认。

## 阶段 3：项目状态视图

- [x] 扫描 `.deck/config.json`、Templates、Custom、Images。
- [x] 读取 `.deck-metadata` 与配置文件完整性。
- [x] 展示 Images/Custom/Templates 列表和状态。
- [x] 展示元数据容器名，运行状态以 CLI 输出为准。

## 阶段 4：内嵌终端

- [x] 集成 xterm.js 与 fit addon。
- [x] Rust 侧实现 portable-pty 会话池。
- [x] 实现 Base64 输入/输出、resize、关闭与退出 Channel。
- [x] 实现多终端标签、底部抽屉与显示/隐藏。
- [x] 支持本地 Shell 和 `deck shell <name> --engine <engine>`。

## 阶段 5：验证与发布

- [x] Vitest 覆盖命令参数构造。
- [x] Rust 测试覆盖项目扫描、CLI 发现与 Channel 消息契约。
- [x] `npm run build`、`cargo test`、Tauri Windows 构建。
- [x] 在真实 Windows 项目中验证目录加载、命令输出/退出码、终端首屏与多标签交互。
- [x] 更新根 README、桌面使用文档与发布说明。

## 验收标准

1. 不依赖 CLI 进程已启动，桌面能自动发现并校验 Deck。
2. 选择一个真实项目后，Templates/Custom/Images 与 CLI 显示一致。
3. Start/Stop/Restart 操作在桌面完成，输出与退出码实时可见。
4. 内嵌终端能执行本地命令，并能通过 `deck shell` 进入真实容器。
5. 关闭标签和退出应用后，没有残留 PTY 或 Deck 子进程。
6. Windows 构建产物可启动；其他平台至少通过前端与 Rust 检查。
7. 文档描述与最终实现一致，CLI `main` 分支不被修改。
