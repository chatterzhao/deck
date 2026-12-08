# 已有项目容器配置纳入 Deck 管理 — 设计与实现

> 状态：已实现并验证（CLI + Desktop）
> 日期：2026-12-05
> 命题来源：项目负责人提出的"deck 应顺滑管理用户所有项目的容器配置，特别是已有的"。

## 1. 问题陈述

用户机器上存在大量**不由 Deck 创建**的项目，其容器配置散落在：
- 项目根目录（`Dockerfile` / `compose.yaml` / `docker-compose.yml` / `docker-compose.yaml` / `.env`）
- 各种自定义子目录（`docker/`、`deploy/`、`dev/`、`.devcontainer/` 等）

Deck 的价值是"把容器管好"，但如果只能管理"从 `deck start` 创建的项目"，就放弃了这个存量市场。命题要求我回答：**如何把已有项目的容器配置纳入 Deck 管理，且不破坏用户既有工作流。**

## 2. 现状研究结论（代码实证）

CLI 已有三个"纳入"命令，但语义混乱、能力残缺：

| 命令 | 行为 | 来源记录 | 差异跟踪 | 决策 |
|---|---|---|---|---|
| `templates adopt <name> --from <dir>` | 复制根目录配置到 `.deck/templates/<name>`（`managed:false`） | `deck-template.json` 仅记 `tags/adopted`，**不记来源路径** | 无 | 无 |
| `custom import <name> --from <dir>` | 复制到 `.deck/custom/<name>` | `.deck-source.json` 写 `Template=""`、`SourceHash=<复制时哈希>` | 血缘服务因 `Template=""` 直接判为"独立配置·无上游" | 无 |
| `images import <name> --from <dir>` | 复制到 `.deck/images/<name>` 快照 | `.deck-metadata` | `templates drift` 只比 custom↔images | 无 |

Desktop UI 现状：
- `adoptProject()` 用 `templates adopt` 把当前项目根配置"接管为模板"（设计时 UI 标签为"添加项目"、语义易混淆；2026-12-07 已改名为"接管当前项目配置"并加说明 tooltip）
- `importRoot()` 用 `images import` 从根目录导入快照
- `custom import` **未在 UI 暴露**
- `ProjectListView` 只读展示 `settings.projects[]` 里手动登记的路径，不扫描、不发现、不显示跟踪状态

**核心断点**：
1. 复制时**不记来源绝对路径** → 原始文件改了，deck 无法感知（用户命题里"自动跟踪版本差异"完全缺失）
2. 没有"发现"能力 → 用户得手动知道哪些项目有容器配置
3. 漂移检测只有只读报告，没有"让用户决策怎么处理"的动作
4. 三个命令分层混乱，用户不知道该用哪个

## 3. 设计决策

### 3.1 核心理念：来源可追溯的"纳入"（Adoption with Provenance）

不是"复制走就完事"，而是建立一条**可追溯、可决策、可演进**的链：

```
外部项目容器配置（原地不动）
   │  discover（发现）→ adopt（纳入，复制 + 记录来源路径 + 哈希）
   ▼
.deck/custom/<name>  ←→ 外部源：持续比对哈希，检测双侧修改
   │  derive（派生）
   ▼
.deck/images/<name>  ←→  custom：drift 检测（已有）
   │  publish（上升）
   ▼
自有模板仓库 ←→ 其他项目 adopt/track
```

### 3.2 用户命题六个问题的回答

**Q1：如何发现？**
新增 `deck config discover --root <dir> [--deep] --json`：扫描目录下的候选配置文件，按"配置组"聚类（同一目录下的 compose + Dockerfile + .env 算一组），返回路径、文件清单、完整度。默认非递归，只扫根目录与一层常见子目录（`docker/`、`deploy/`、`dev/`）。不写任何文件。

**Q2：复制还是引用？**
**复制 + 来源锚定**。理由：
- Deck 的三层工作流（custom→images→容器）要求配置在 `.deck` 内，且要保证可复现快照，引用外部可变文件会破坏 images 的"只读证据"语义。
- 但**必须记录来源绝对路径**（`CustomSourceInfo.OriginPath`）和纳入时哈希，否则就是断链。
- 用户原文件**不删除、不修改**，保持既有工作流。

**Q3：差异跟踪与决策？**
`custom lineage` 扩展：当 `OriginPath` 存在时，计算外部源当前哈希，与 `SourceHash`（纳入时）和 `CurrentHash`（deck 副本当前）三方比对，输出四类状态：
- `in-sync`：源与副本都等于纳入时哈希
- `origin-changed`：源变了、副本没变 → 建议"用源更新副本"
- `local-changed`：副本变了、源没变 → 正常（deck 内编辑），可"回写源"
- `both-changed`：双侧都变 → 需人工决策

新增 `deck custom sync <name> --strategy from-origin|to-origin|keep-local --json` 提供决策动作（带备份，不静默覆盖）。

**Q4：是否引导上升为模板？**
是，但**分阶段引导，不强制**。当某 custom 被稳定使用（有 images 快照）后，在节点详情提示"可发布为团队模板"。这是既有 `templates repo publish` 能力，只补 UI 引导入口（本次实现 CLI 发现 + 数据支撑，UI 入口作为后续）。

**Q5：布局应展示什么？**
`ProjectListView` 从"只读路径列表"升级为"项目资产视图"：项目名、本机路径、是否有 `.deck`、custom/images 数量、**外部源跟踪状态**（几个纳入源、几个有漂移）、VCS 状态。新增"发现并纳入"动作。

**Q6：如何顺滑？**
- 发现时不打断、不修改文件
- 纳入时一次点击，自动命名（取源目录名）
- 漂移时在画布节点与详情面板显式提示，一键决策
- 全过程 i18n 双语

## 4. 实现范围（本次）

1. **C# CLI**：
   - `CustomSourceInfo` 增加 `OriginPath`、`OriginKind`、`OriginHash`
   - `CustomLineageStatus` 增加外部源漂移字段
   - `CustomLineageService` 实现三方比对
   - `custom import` 写入 `OriginPath`（`--from` 的绝对路径）
   - `deck config discover` 新命令
   - `deck custom sync` 新命令
   - 单元测试

2. **Desktop**：
   - Rust `discover_configs(root)` 命令（复用 CLI 语义，桌面端直接扫文件系统）
   - `ProjectListView` 升级：展示跟踪状态 + "发现并纳入"
   - 画布 custom 节点显示外部源漂移徽章
   - i18n 键

3. **验证**：C# 测试、Rust 测试、前端测试/构建、computer use 实机验收。

## 5. 非目标（本次不做）

- 不修改用户外部源文件（除显式 `to-origin` 决策且带备份）
- 不自动上升为模板（只提示）
- 不恢复"发布为模板"完整 UI（用户此前明确暂不动，本次仅补数据支撑）

## 6. 实现结果（验证记录）

### 已落地
- **CLI**：`discover`（只读发现，支持 compose/Dockerfile 变体与常见子目录）、`custom import`（标准化复制 + 双基线来源锚定）、`custom sync`（三策略差异处置 + 时间戳备份）、`custom lineage`（外部来源三方漂移 `originDrift`）。
- **数据模型**：`CustomSourceInfo` 增加 `OriginPath` / `OriginKind` / `LocalBaselineHash`；`CustomLineageStatus` 增加 `OriginAvailable` / `CurrentOriginHash` / `OriginChanged` / `OriginDrift`。
- **Desktop**：新增 Tauri `discover_configs` 命令；项目页从"只读路径列表"升级为"发现并纳入已有配置"（顶部与卡片内均有发现入口，发现结果按完整度分类、可一键纳入），i18n 中英双语。2026-12-07 补上 `custom sync` 的 UI：外部来源漂移状态与三策略决策按钮出现在 Custom 详情面板，CLI 参数由 `buildCustomSyncArgs` 生成。
- **文档**：command-matrix、README 补全新命令契约。

### 关键设计修正（实机发现）
首次实现用单一 `SourceHash` 同时表示"来源基线"与"副本基线"，但导入会把 `docker-compose.yml` 标准化为 `compose.yaml`，导致文件名不同、目录哈希天然不同——**刚导入就误报 `origin-changed`**。修正为 `SourceHash`（外部源基线）+ `LocalBaselineHash`（副本基线）双基线后，实机复验：导入即 `in-sync`、改外部源检出 `origin-changed`、同步后恢复 `in-sync`。

### 验证
- C#：`Deck.Services.Tests` 372 通过 / 3 跳过（新增 4 项：发现、标准化、改名不误报、三方漂移）；CLI publish + 真实目录端到端跑通。
- Rust：21 项测试通过、clippy 零警告（新增 2 项发现逻辑测试）。
- 前端：tsc 零错误、24 测试通过、build 通过。
- 实机：computer use 启动应用，项目页正常渲染发现入口，点击发现按钮调用链正常（无配置目录正确返回空）。新增 CLI 二进制已同步到 Tauri bin。

### 后续可演进
- 差异可视化：在 NodeInspector 展示逐文件 diff（当前仅有状态 + 一键决策）。
- 模板上升引导：当某 Custom 稳定使用后提示 `templates repo publish`（用户此前选择暂不恢复完整 UI）。
- 定时后台扫描：定期检测所有外部来源漂移并在画布徽章提示。
