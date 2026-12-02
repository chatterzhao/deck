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

## 10. 现状审计：原有设计达标到什么程度（2026-12-01 代码核查）

结论：**领域主链达标，缺三块；桌面端的主要责任是把已有逻辑可视化，而非重写逻辑。**

### 10.1 已达标的部分（不要改）

| 能力 | 代码依据 | 判定 |
|---|---|---|
| templates → custom 是复制而非引用 | `DirectoryManagementService.CreateCustomFromTemplateAsync`（678-712）整目录复制并改 PROJECT_NAME | 达标 |
| custom → images 是复制快照 | `CreateImageFromCustomAsync`（717+）整目录复制 | 达标 |
| images 记录来源 custom | `ImageMetadata.SourceConfig`；`ThreeLayerWorkflowService` 152/472 行写入 | 达标 |
| images 只读保护 | `ImagePermissionService` 明确"构建快照不可改"；`write_config_file` 只允许 custom | 达标 |
| 容器名与 image 关联 | `ContainerName = deck_<imageName>`（ThreeLayerWorkflowService 177/191） | 达标 |
| 模板每次 start 覆盖 | `RemoteTemplatesService.PerformGitSyncAsync` 临时 clone → 复制 → 删临时目录 | 达标 |
| 官方仓库只读语义 | 仓库地址默认官方，用户可换自有；templates 层不可编辑 | 达标 |

### 10.2 缺口一：custom 不能脱离模板独立创建（用户明确要求）

`CustomCommand.ExecuteCreateAsync`（85-92 行）第一件事是取模板列表，
模板为空直接报"请先运行 deck templates update 同步模板"并返回 false。
**没有"直接在 custom 建一份同类格式配置、与模板无关"的路径。**
用户要求补这个能力：手写 Dockerfile/compose/.env 建 custom，不依赖任何模板。

### 10.3 缺口二：images 没有记录"哪个项目"（用户明确要求）

`ImageMetadata` 字段只有 ImageName / CreatedAt / CreatedBy / SourceConfig / BuildStatus /
LastStarted / ContainerName / RuntimeVariables。
`SourceConfig` 的值来自 `GetCustomConfigPath`，即 `<cwd>/.deck/custom/<name>`，
其中 cwd 是当前工作目录。所以"项目"信息**隐含在路径里，没有独立字段**；
且 `SaveImageMetadataAsync` 用 `Directory.GetCurrentDirectory()` 重新拼路径，
换目录运行时会错位。用户要求显式记录项目绝对路径，需要给 ImageMetadata 加
`ProjectRoot` 字段并写入时固化。

### 10.4 缺口三：没有漂移检测（用户明确要求）

全代码库无 custom vs images 的逐文件对比实现。`ImagePermissionService` 只做静态保护提示，
不做运行时差异检测。需要新增 `deck templates drift` 或同类命令。

### 10.5 结论：-logic 与 -UI 的分工

- **逻辑要改**：10.2 / 10.3 / 10.4 三处是真实缺口，必须在 CLI 层补齐，桌面端不能伪造。
- **UI/UX 要重做**：把已达标的主链（10.1）用图形表达出来，让用户一眼看懂"复制、只读、快照、一一对应"。
- **不要改**：主链的复制语义、单向性、只读边界——这些本来就对。

## 11. 用户描述的流程逐条对照

用户原话流程：templates（gitee 仓库维护）→ 复制为 custom（可编辑，一个模板可复制无数份，
无模板时可直接建 custom 不依赖模板）→ 选某个 custom + 选某个项目构建 → 复制到 images 并记录
项目（不可编辑）→ 拉起 container。

| 用户描述 | 判定 | 说明 |
|---|---|---|
| templates 来源于仓库维护 | 对 | 官方 gitee 默认，可换自有 |
| 复制为 custom，一个模板可复制无数份 | 对 | 复制语义，`GenerateUniqueCustomName` 支持 |
| 无模板时可直接建 custom，不依赖模板 | **对，但当前代码不支持** | 见 10.2，需补 CLI 能力 |
| 选某个 custom + 选某个项目构建 | 部分对 | CLI 是"在某个项目 cwd 下选 custom"，没有跨项目选择；桌面端要显式化项目上下文 |
| 复制到 images，不可编辑 | 对 | 见 10.1 |
| images 记录是哪个项目用 | **对，但当前只是隐含** | 见 10.3，需加 ProjectRoot 字段 |
| 拉起 container | 对 | `deck_<imageName>` |

**唯一需要纠正的表述**：images 里复制的是 **custom 的配置**，不是"模板"。用户原话
"进行容器构建模板会复制到 images 目录"容易让人误以为模板直接进 images，实际链路是
templates →(复制)→ custom →(复制)→ images。界面必须把中间那一跳画出来。

## 12. 桌面端如何让三层一眼可见（UX 契约）

图比文字更能表达"复制"和"只读"。主工作区固定为一条**横向管道**，四个阶段从左到右，
用户视线自然跟随数据流：

```
[1 模板仓库]  ──复制──▶  [2 Custom]  ──构建──▶  [3 Images 快照]  ──启动──▶  [4 容器]
   只读徽章                可编辑徽章        只读徽章 + 项目名        运行中徽章
```

### 12.1 每阶段的视觉语言

- **颜色编码**：templates 冷色（蓝，只读）、custom 暖绿（可编辑）、images 琥珀（快照）、容器紫（运行）。
  与 `docs/desktop/product-design.md` 前附的单向数据流图一致，全应用统一。
- **箭头即动作**：箭头本身是按钮。点 `复制` 触发"使用模板"；点 `构建` 触发 images 生成；
  点 `启动` 拉容器。用户不需要找菜单。
- **只读的视觉暗示**：templates 和 images 卡片无编辑图标、文件区只有"查看"；
  custom 卡片有明显"编辑/保存/git"工具条。徽章文字直接写"只读/可编辑"。
- **血缘连线**：每张 custom 卡片顶部显示"来自 <模板名>"；每张 images 卡片显示
  "来自 <custom> · 项目 <绝对路径>"；容器卡片显示"来自 <image 快照>"。
  链路断了（源被删）用红色文字标"来源缺失"。

### 12.2 关键交互的落点

- **模板列表**：按名称排序，默认全部折叠；展开显示 Dockerfile / compose.yaml / .env / deck-template.json；
  每个文件可点开阅读（官方）或编辑（自有仓库的模板文件，改的是上游）。
  模板名右侧常驻「使用」按钮 → 弹目录选择 + 命名 → 复制成 custom。
- **Custom 列表**：文件可编辑保存；工具条含 git status / commit（输入信息）/ push。
  卡片上标注"可复制多份，互不关联"。提供「直接新建」入口（无模板，手写三文件）——对应缺口 10.2。
- **Images 列表**：只读。显示项目绝对路径、来源 custom、构建时间、容器状态。
  漂移时卡片变琥珀色并显示"配置已变更 · 重新构建 / 查看差异"，**不出现覆盖按钮**。
- **容器区**：显示 `deck ps` 的实际状态，与 images 快照一一对应地排在同一行下方。

### 12.3 一屏讲清 Deck 价值的文案（首屏空态）

"Deck 把容器配置放进 git 仓库：从仓库复制模板 → 改成你的版本 → 构建成快照 → 拉起容器。
每一份快照记录它属于哪个项目，随时可追溯、可回滚、不锁死在单个项目。"

### 12.4 不做的事（防止 UI 暗示错误能力）

- 不画 templates ← custom 或 images ← custom 的反向箭头。
- 不在 images 卡片放任何编辑/覆盖按钮。
- 不把"记录模板被哪些项目用过"画成联动线，只作只读清单，注明"仅记录，改模板不会同步"。
- 官方仓库模板的编辑/提交入口直接隐藏并说明原因，而不是禁用后留个问号。

## 13. 与既有文档的关系

- `docs/desktop/architecture.md`：技术栈、进程模型、安全约束仍然有效；本文补充产品语义。
- `docs/desktop/implementation-plan.md`：阶段划分仍有效，但"阶段 2/3/4"的 UI 表达以本文为准。
- README 的三层说明是权威领域事实，本文不与之冲突，只把隐含语义显式化。

## 14. 节点画布设计（v3，2026-12-01）

用户提出用 ComfyUI / 脑图 / AI 视频创作那种**线条画布**替代横向管道：节点之间用箭头连线，画布可自由缩放，便于看出谁是谁的上级。

### 14.1 判定：采纳

三层模型本质是**有向无环图**，不是线性管道：

- 一个模板 → 可以被复制成多份 custom（用户明确："一个模板可复制无数份"）
- 一个 custom → 可以构建出多个 images 快照（每次构建带时间戳）
- 一个 images 快照 → 对应一个容器

横向管道无法表达"一对多"和跨项目血缘；节点画布可以。这是比 v1 管道更合适的表达，采纳为桌面端主视图。

### 14.2 节点与连线

| 节点 | 内容 | 颜色 | 只读/可编辑 |
|---|---|---|---|
| 仓库 | 仓库地址、官方/自有、分支 | 蓝 | 官方只读，自有可编辑 |
| 模板 | 模板名、Dockerfile/compose/.env 文件列表 | 蓝 | 只读 |
| Custom | 配置名、**所属项目名**、文件列表 | 绿 | 可编辑 |
| Images 快照 | 快照名、构建时间、容器状态 | 琥珀 | 只读 |
| 容器 | 容器名、运行状态 | 紫 | 运行时 |

- 连线是单向箭头，表示"复制"或"构建"，不画反向箭头。
- 节点上的 `+` 就是动作入口：模板右侧 `+` → 命名 + 选项目 → 生成 custom；custom 右侧 `+` → 构建 → 生成 images + 启动容器。
- 一个模板节点可以连出多条线到不同项目的 custom，血缘一眼可见。

### 14.3 关键修正：项目选择在"模板 → custom"这一步

用户设想"取消新建项目，在 custom + → images 时选项目目录"。**需调整**：选择项目必须发生在模板 `+` → custom 这一步，原因有三：

1. CLI 现实：`GetCustomConfigPath` 用 `Directory.GetCurrentDirectory()`，custom 天生就在**某个项目的 `.deck/custom/`** 内，不存在脱离项目的 custom。
2. custom 由**该项目 git 跟踪**（README 明确），它的归属在创建那一刻就确定了。
3. `deck start` 在项目根目录执行并把根目录挂到容器 `/workspace`（README 第 88 行）——项目上下文在 custom 阶段已经存在。

所以正确流程是：

```
模板 + → [输入名称 + 选项目目录] → 在该项目 .deck/custom/ 生成配置
custom + → [无需选项目] → 在该项目 .deck/images/ 生成快照 + 构建 + 启动容器 + 挂载项目目录
```

"取消新建项目按钮"是对的：项目不再是独立入口，而是通过"从模板派生一份 custom 到某目录"这个动作隐式创建——这正是 Deck"不锁死在具体项目"的体现。侧栏的项目列表保留为"已管理项目"，但不再有"新建项目"按钮。

### 14.4 一个必须补的底层缺口：模板 → custom 的血缘未持久化

代码确认：`CreateCustomFromTemplateAsync` 只复制模板全部文件到 custom 并改 `PROJECT_NAME`，**没有记录"这份 custom 来自哪个模板、哪个仓库"**。`deck-template.json` 只是模板的标签 sidecar，不是血缘。`.deck-metadata.sourceConfig` 只记录 images ← custom，不记录 custom ← template。

因此画布若要画出"模板 → custom"的连线，必须先补一层血缘记录。方案：

- custom 目录新增 `.deck-source.json`（或复用 `deck-template.json` 扩展），记录 `repositoryId`、`template`、`createdAt`。
- 由 CLI 在 `custom create` 时写入，桌面端只读消费，保持 CLI 为事实来源。
- 历史 custom 没有该标记时，画布把 custom 画成"来源未知"的孤立节点，不猜。

### 14.5 画布 UX 要点

- **缩放/平移**：滚轮缩放、拖拽平移，适配大图；提供"适应画布"按钮复位。
- **项目分组**：同一项目的 custom/images 可以折叠成一组，避免多项目时画布爆炸。
- **状态编码**：漂移的 custom→images 连线用琥珀虚线并标"配置已变更"，断链（源不存在）用红色；不提供任何"覆盖"交互。
- **详情侧栏**：点击节点在右侧打开文件列表/编辑器/提交面板，而不是弹窗打断画布。
- **官方只读**：官方模板节点的 `+` 允许"派生到 custom"，但不提供编辑/提交入口（隐藏而非禁用）。
- **无模板场景**：保留"直接新建 custom"入口，生成的节点无上游连线，符合"custom 可以不依赖模板"的设计。

### 14.6 与现有实现的关系

- v1 的四阶段管道（`PipelineView`）作为"简洁视图"保留，画布作为"血缘视图"，两者共享同一份 CLI 数据与动作命令。
- 需要新增 CLI 血缘写入（14.4）与桌面端画布组件；现有 `templates repo`、`drift`、`custom init` 命令可直接复用。
- 画布布局（节点坐标）存 `~/.deck/desktop/canvas-layout.json`，属桌面端私有数据。

## 15. 版本记录

- v1（2026-12-01）：确立仓库优先、三层单向数据流、漂移用重建而非覆盖。
- v2（2026-12-01）：补充代码现状审计（三处缺口）、用户流程逐条对照、桌面端 UX 契约。
- v3（2026-12-01）：采纳节点画布；修正项目选择时机到模板→custom；识别模板血缘未持久化的底层缺口。
