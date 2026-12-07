# Deck 得心应手：输入与文案体验打磨

> 面向：设计与实现决策的维护者。本文记录一次以「项目主人」视角主动找活、按代码实证排优先级并落地的可用性改进。
>
> 关联设计基线：[产品设计与桌面端契约](product-design.md)、[桌面端架构](architecture.md)。

## 1. 方法

不靠猜：以桌面端代码实证盘点「会让用户卡住」的障碍，按 **操作是否失效 > 是否找得到 > 是否看得懂** 排序，只做能完整验证的高优先级项。

## 2. 障碍清单（按优先级）

| 级别 | 障碍 | 代码证据 | 用户感受 |
|---|---|---|---|
| P0 | 命名类操作在 macOS 上静默失效 | `App.tsx:376/383/389/572/576` 五处 `window.prompt` | 点「添加项目 / 从快照导入 / 纳入已有配置 / 派生模板 / 新建配置」后什么都没发生，也没有报错 |
| P1 | 英文模式详情面板仍是大片中文 | `NodeInspector.tsx:124-128,147-157,176-203,223-232,249-255`、`components.tsx:79,115,118` | 英文用户看不懂配置、构建、git 操作区 |
| P2 | 命名输入无即时校验 | 同上五处直接使用 `window.prompt` 返回值 | 非法名称要到 CLI 执行后才失败，反馈晚 |
| P2 | 键盘不可用 | 命名弹窗无 Enter 提交 / Esc 取消 | 高频命名只能鼠标点，违背「得心应手」 |

### P0 根因

`window.prompt` 不是 Tauri 的受支持对话框。macOS WKWebView 不实现原生 JS prompt：调用后直接返回 `null`，**不弹窗也不抛错**。项目其余危险操作已使用 `@tauri-apps/plugin-dialog` 的 `confirm`，唯独「需要输入一个名字」的五处仍依赖浏览器原生 prompt。用户所在平台正是 macOS，因此这些入口实际上是不可用的。

约束：CLI 对名称只做最小约束（见 `DirectoryManagementService.cs:601`），前端不应臆造业务规则，只拦截明显不可用的输入（空、路径分隔符、`..`、控制字符、超长）。

## 3. 设计决策

1. **一个应用内输入弹窗，Promise 化**：`askName(config) -> Promise<string | null>`，与现有 `confirm` 模态一致，所有命名入口共用。主题、语言、控件尺寸沿用设计系统，不引入浏览器原生 UI。
2. **默认可操作**：输入框自动聚焦并预填建议名；Enter 提交、Esc / 点遮罩取消；提交前即时校验，非法输入给出行内提示且禁用确认按钮。
3. **文案单一来源**：复用 i18n 已有 key，只补真正缺失的几个；新增测试强制 `zh`/`en` 字典键集合一致、英文值不含中日韩字符，防止「英文模式中文残留」再次回归。
4. **不做的事**：不改 CLI 参数、不改 `.deck` 结构、不引入新依赖、不把校验规则写成业务逻辑。

## 4. 实现结果

- `desktop/src/prompt.ts`：命名输入归一化与最小校验（`normalizeName`），返回可 i18n 的 `NameIssue` 码，不复制 CLI 业务规则。
- `desktop/src/components.tsx`：新增 `PromptModal`——应用内对话框，自动聚焦并全选预填名、Enter 提交、Esc / 点遮罩取消、非法输入行内提示且禁用确认；`FileList` / `FileEditor` 接受 `lang`，消除共享组件中文残留。
- `desktop/src/App.tsx`：五处 `window.prompt` 全部改为 `askName(...)` Promise 调用（添加项目、从快照导入、纳入外部配置、派生模板、新建配置）；新增「无项目时先提示、不弹命名框」的前置守卫；错误横幅、确认对话框与提交反馈统一走 i18n。
- `desktop/src/NodeInspector.tsx`：仓库、模板、Custom、Images、容器五类详情面板的硬编码中文全部改为既有 i18n key，补齐 `detail.createdAt` / `detail.snapshotFiles`。
- `desktop/src/i18n.ts`：补命名校验、错误、对话框与文件区文案；新增 `dictionary(lang)` 供测试诊断。
- `desktop/src/styles.css`：`.prompt-modal` / `.prompt-actions` 沿用既有设计系统令牌。

### 验证（实测结论）

- `npm test`：9 文件 33 通过（新增 `prompt.test.ts` 5 项、`components.test.tsx` 2 项、i18n 字典对齐与英文无中文 2 项）。
- `npm run build`（含 `tsc`）：通过，仅有既有的 chunk 体积提示。
- 源码扫描：`desktop/src` 下无 `window.prompt` / `window.alert` / `window.confirm` 调用（仅注释提及）。
- 实机 UI（Vite + 桩化 Tauri IPC，英文模式）：模板 `+` 与「新建配置」入口弹出应用内对话框，预填建议名；输入 `a/b` 显示「Name cannot contain / or \」且确认按钮禁用；Esc 与点遮罩关闭；Enter 提交并关闭；无项目时点「新建配置」只提示「Open a project first.」，不再出现无法执行的命名框。验证用的临时页面与浏览器会话已清理，Vite 进程已停止。

## 5. 仍不在本轮范围

- 终端抽屉固定高度、画布视口不跨会话持久化（既有设计选择）。
- macOS 包上传渠道与策略缺口（见项目目标文档）。
- 全局命令面板 / 快捷键体系：待输入与文案这一层稳定后再评估。
