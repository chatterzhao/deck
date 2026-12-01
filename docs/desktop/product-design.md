# Deck Desktop 产品设计：让三层配置的价值可见

> 状态：设计契约，待实现。本文综合 Deck CLI 的既有能力与用户期望的桌面体验，
> 明确"是什么 / 为什么 / 界面怎么表达 / 哪些动作禁止"。
> 实现前先读本文，避免再次出现 UI 不理解 Deck 领域模型的问题。

## 1. Deck 是什么（一句话）

Deck 把容器环境配置（Dockerfile / compose.yaml / .env）放进 git 仓库管理，
按 `templates → custom → images` 三层组织，产出可复现、可迁移、不锁死在单个项目的开发环境。
CLI 是唯一事实来源；桌面端只做可视化、编排调用和边界守护。

## 2. 三层模型：不可变数据链

```
仓库 templates/<名>/         上游模板，只读，每次 start 从仓库覆盖
        │ 使用 = 整目录复制（CopyDirectoryAsync）
        ▼
项目 .deck/custom/<名>/       项目自有配置，唯一可编辑层，由项目 git 跟踪
        │ 构建 = 整目录复制 + 写 .deck-metadata
        ▼
项目 .deck/images/<名>-时间/  构建快照，只读，与镜像/容器一一对应
        │ 启动
        ▼
容器 deck_<imageName>         运行实例
```

代码依据：
- `DirectoryManagementService.CreateCustomFromTemplateAsync`：模板 → custom 是复制，非引用。
- `DirectoryManagementService.CreateImageFromCustomAsync`：custom → images 是复制。
- `ThreeLayerWorkflowService`：写 `.deck-metadata.sourceConfig` 指向 custom 目录。
- `ImageMetadata`：ImageName / CreatedAt / SourceConfig / BuildStatus / LastStarted。
- 无任何"反向同步"代码。

### 2.1 由此推出的三条铁律

1. **箭头单向**：templates→custom→images→容器。不存在 images→custom 的写回。
2. **两层只读**：templates 每次 start 被覆盖，images 是证据快照。`write_config_file` 只允许 custom 层。
3. **改配置只在 custom**：想改环境，改 custom 后重新构建；想推广到多项目，改仓库模板后各项目重新"使用"。

## 3. 配置漂移：唯一正确处理是重建，不是覆盖

当 custom 被修改而 images 未重建时，界面显示"配置已变更，当前容器仍是旧配置"。
这是**状态提示**，不是错误，也不是需要用户二选一的冲突。

| 方案 | 判定 | 理由 |
|---|---|---|
| 用 custom 覆盖 images | 禁止 | images 是构建时证据，覆盖后无法回答"当前容器到底跑的什么配置" |
| 用 images 覆盖 custom | 禁止 | 丢失用户编辑，且 custom 是项目自有资产 |
| 保留旧快照 + 重建新快照 | 采用 | 不可变基础设施：新快照带新时间戳，旧快照留作回滚，容器切到新快照 |

界面只提供两个动作：`重新构建（生成新快照）` 与 `查看差异（diff）`。不提供任何"覆盖"按钮。

漂移检测在桌面端做：对 images 快照与 sourceConfig 指向的 custom 逐文件比较内容
（排除 `.env` 中明确标记为运行时的变量，细节见 `ImagePermissionService` 的保护/可改分层）。
检测结果分两级：
- **配置漂移**：custom ≠ 快照 → 提示重建。
- **运行漂移**：快照期望的容器状态 ≠ 实际（`deck ps`）→ 提示重启或排查。

## 4. 模板仓库：一等对象与本地工作副本

### 4.1 目录约定

```
~/.deck/
├── config.json                 用户级配置（现有，三级配置第一级）
│   ├── remoteTemplates            现有：默认仓库/分支/缓存/自动更新
│   ├── templateRepositories       新增：仓库列表 [{id, repository, branch, path, official}]
│   └── activeTemplateRepository   新增：当前选中的仓库 id
├── repos/                      新增：持久 git 工作副本根目录
│   ├── deck/                     官方仓库（只读语义）
│   └── <user-repo>/              用户自有仓库（可编辑/提交）
└── desktop/settings.json        桌面端设置（CLI 路径、引擎、项目列表）
```

两个路径字段记在 `~/.deck/config.json.templateRepositories`，每个仓库一条，
包含 `path` 允许用户把工作副本放到自己方便查看的位置。官方仓库也可改 path。
`activeTemplateRepository` 记住当前使用哪个，桌面端就是仓库下拉选择。

**重要**：新增字段必须加入 `ConfigurationMerger`，否则项目级 config 会覆盖掉用户级的这些字段。

### 4.2 官方仓库 vs 自有仓库

| 能力 | 官方 deck 仓库 | 用户自有仓库 |
|---|---|---|
| 浏览模板与 Dockerfile | 允许 | 允许 |
| "使用"模板到项目 | 允许（复制） | 允许（复制） |
| 编辑工作副本里的模板 | 禁止 | 允许 |
| git add / commit / push 模板 | 禁止 | 允许 |
| 改仓库路径 | 允许 | 允许 |

官方仓库拒绝写入的理由：它不是用户的资产，改了也无法 push；
用户想改模板，桌面端引导"创建自己的仓库 → 配置 → 从官方派生 → 再编辑"。

### 4.3 仓库工作副本 ≠ 项目 .deck/templates

这是最容易混淆的一点，界面必须讲清楚：

- `~/.deck/repos/<id>/templates/` 是**上游编辑区**，用户在这里改模板、提交、push。
- 项目 `.deck/templates/` 是**同步快照**，每次 `deck start` 从 active 仓库覆盖，只读。
- 改上游不会自动影响任何已有项目，因为项目在"使用"那一刻就拿走了独立副本（custom）。

## 5. "使用"模板：复制而非引用

模板列表按名称显示，默认折叠。展开看 Dockerfile / compose.yaml / .env / deck-template.json，
每个文件可点开阅读（官方）或编辑（自有仓库的模板文件——仅影响上游，不影响已派生项目）。

模板名右侧的"使用"按钮：
1. 弹出目录选择器，选项目根目录（校验 VCS 标记是否在当前目录，规则同 `inspect_project_root`）。
2. 输入 custom 名称（默认模板名，可改，校验 `IsValidConfigName`）。
3. 执行 `deck custom create <name> <template>` 于目标项目目录（CLI 唯一事实来源，不自行复制）。
4. 登记反向索引：`模板 → [项目绝对路径]`。

**反向索引是"仅记录、不联动"**：它回答"这个模板被哪些项目用过"，
但改模板不会同步到那些项目。界面必须显式标注，否则用户会产生错误预期。

## 6. 反向索引存哪里

新增 `~/.deck/desktop/template-usage.json`：
```json
{
  "usages": [
    {
      "repositoryId": "deck",
      "template": "nodejs-default",
      "project": "/absolute/path/to/project",
      "custom": "nodejs-customized",
      "createdAt": "2026-12-01T..."
    }
  ]
}
```
桌面端在"使用"成功后追加；项目被删除或 custom 被清理时标记为失效而非直接删除（保留历史）。
它是桌面端私有数据，不进 CLI 的 `.deck/config.json`。

## 7. 桌面端信息架构（目标形态）

```
侧栏：仓库选择器（官方 deck / 用户仓库…）+ 项目列表
主区：
  [仓库层] 当前仓库地址、分支、路径、官方/自有标识、配置按钮、同步按钮
  [模板层] 模板列表（默认折叠）→ 展开看文件 → 文件可阅读/编辑（自有）
           每个模板右侧「使用」→ 选项目 + 命名 → 生成 custom
  [项目层] 项目详情：custom 文件编辑 → 保存 → git add/commit（用户输入信息）→ 询问 push
           images 快照列表（只读）→ 漂移标记 → 重新构建 / 查看差异
           容器状态（deck ps）与快照一一对应
底部：终端抽屉 + 命令输出面板
```

## 8. CLI 需要新增的能力（供桌面端调用，保持事实来源）

CLI 不重新实现 UI 逻辑，只补齐确实缺失的命令：

- `deck templates repo add --repository <url> --branch <b> [--path <dir>] [--json]`
  克隆/登记工作副本到 `~/.deck/repos/`，写入 `templateRepositories`。
- `deck templates repo list [--json]`
  列出工作副本、状态、模板数。
- `deck templates repo status --id <id> [--json]`
  git status / ahead-behind / 模板漂移。
- `deck templates repo commit --id <id> --template <name> --message <msg> [--push] [--json]`
  仅自有仓库；官方仓库返回明确错误。
- `deck templates repo pull --id <id> [--json]`
- `deck templates drift --project <path> [--json]`
  逐文件比较 custom 与其 images 快照，输出差异列表。

`--json` 输出走 `DeckJsonSerializerContext`（AOT 必须），桌面端消费结构化输出，
不解析人类可读文本。所有 git 操作结构化 argv，禁止 shell 拼接。

## 9. 明确不做的事

- 不做"改模板同步到所有项目"：违反复制隔离，且会产生冲突合并。
- 不做"用 images 覆盖 custom"或反向：破坏不可变证据链。
- 不在 templates / images 层提供编辑控件（Rust 的 `write_config_file` 已拒绝）。
- 不让桌面端自行拼 git 命令操作仓库：统一走 CLI，保持单一事实来源。
- 不把凭据、token、绝对路径以外的敏感信息写进 `template-usage.json`。

## 10. 与既有文档的关系

- `docs/desktop/architecture.md`：技术栈、进程模型、安全约束仍然有效；本文补充产品语义。
- `docs/desktop/implementation-plan.md`：阶段划分仍有效，但"阶段 2/3/4"的 UI 表达以本文为准。
- README 的三层说明是权威领域事实，本文不与之冲突，只把隐含语义显式化。
