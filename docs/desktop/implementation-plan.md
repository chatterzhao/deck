# Deck Desktop 实施计划

## 阶段 0：CLI 职能复核

- [ ] 核对所有命令的帮助、参数、默认值、退出码、确认与文档。
- [ ] 修复仍存在的空实现、误导提示或跨引擎不一致。
- [ ] 保留真实 Podman 运行证据，桌面集成不替代 CLI 测试。

## 阶段 1：桌面骨架

- [ ] 在 `desktop/` 创建 Tauri 2 + React + TypeScript + Vite 工程。
- [ ] 配置本地 CSP、窗口、图标与最小 capability。
- [ ] 实现 CLI 发现、版本探测和项目文件夹选择。
- [ ] 实现 Overview 与 Settings 页面。

## 阶段 2：Deck Runner

- [ ] 实现结构化 argv 执行与工作目录绑定。
- [ ] 实现 stdout/stderr/exit 流式事件。
- [ ] 实现取消与进程树清理。
- [ ] 实现 Start/Stop/Restart/Logs/Doctor/Registry/Templates 操作适配。
- [ ] 对破坏性操作增加 UI 确认。

## 阶段 3：项目状态视图

- [ ] 扫描 `.deck/config.json`、Templates、Custom、Images。
- [ ] 读取 `.deck-metadata` 与配置文件完整性。
- [ ] 展示 Images/Custom/Templates 列表和状态。
- [ ] 调用 `deck ps --all` 获取运行状态并关联元数据容器名。

## 阶段 4：内嵌终端

- [ ] 集成 xterm.js 与 fit addon。
- [ ] Rust 侧实现 portable-pty 会话池。
- [ ] 实现 Base64 输入/输出、resize、关闭与退出事件。
- [ ] 实现多终端标签、底部抽屉与高度调整。
- [ ] 支持本地 Shell 和 `deck shell <name> --engine <engine>`。

## 阶段 5：验证与发布

- [ ] Vitest 覆盖项目扫描、操作状态与设置存储。
- [ ] Rust 测试覆盖 argv 构造、PTY 打开/写入/关闭和取消。
- [ ] `npm run build`、`cargo test`、Tauri Windows 构建。
- [ ] 在真实项目中选择目录、启动环境、查看日志、进入容器终端并清理。
- [ ] 更新根 README、桌面使用文档与发布说明。

## 验收标准

1. 不依赖 CLI 进程已启动，桌面能自动发现并校验 Deck。
2. 选择一个真实项目后，Templates/Custom/Images 与 CLI 显示一致。
3. Start/Stop/Restart 操作在桌面完成，输出与退出码实时可见。
4. 内嵌终端能执行本地命令，并能通过 `deck shell` 进入真实容器。
5. 关闭标签和退出应用后，没有残留 PTY 或 Deck 子进程。
6. Windows 构建产物可启动；其他平台至少通过前端与 Rust 检查。
7. 文档描述与最终实现一致，CLI `main` 分支不被修改。
