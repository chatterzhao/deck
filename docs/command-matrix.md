# Deck 命令职能矩阵

本矩阵描述 CLI 的稳定契约。桌面端复用同一 CLI，不另写容器编排逻辑。

## 全局约定

- 容器相关命令支持 `--engine auto|kiri|podman|docker`。
- 显式指定引擎时严格使用该引擎；不可用则返回非零退出码，不静默回退。
- `docker` 会清除继承的 `DOCKER_CONTEXT`；`kiri` 仅在当前进程设置 `DOCKER_CONTEXT=kiri`。
- 长操作输出流式日志；破坏性操作默认确认，EOF 视为取消。
- 查询命令读取 `.deck`；`start` 负责初始化项目结构和默认配置。`ps`、`images list/info`、`templates list/config`、`registry status` 在空目录中不会创建 `.deck`。

## 命令矩阵

| 命令 | 主要输入 | 成功结果 | 副作用 / 安全 |
|---|---|---|---|
| `start` | 位置参数、`--target`、`--workflow`、`--environment`、`--yes`、`--no-interactive` | 返回镜像名与容器名 | 初始化 `.deck`、同步模板、生成 Images 快照、构建并启动；非交互 direct build 必须指定环境 |
| `stop` | 镜像名、`--engine` | 容器停止 | 按元数据解析真实容器名；无确认 |
| `restart` | 镜像名、`--engine` | 容器重启 | 按元数据解析真实容器名；无确认 |
| `logs` | 镜像名、`-f/--follow`、`--engine` | 输出日志 | `-f` 使用引擎流式日志，Ctrl+C 结束 |
| `shell` | 镜像名、`--engine` | 进入容器 Shell | 交互式 PTY；退出码与容器 Shell 一致 |
| `ps` | `-a/--all`、`--env`、`--engine` | 配置与容器状态列表 | 默认隐藏未创建项；`--all` 显示全部配置 |
| `rm` | 容器名、`--force`、`--remove-image`、`--all`、`--engine` | 删除 Deck 归属容器 | 命名删除需确认；`--force` 跳过确认；镜像仅在 `--remove-image` 时删除 |
| `images list` | 无 | Images/Custom/Templates 概览 | 只读文件系统 |
| `images create` | Custom 名、`--engine`、`--json` | 只生成 images 快照 | 已存在则复用不覆盖；元数据为规范 JSON |
| `images import` | 快照名、`--from`、`--engine`、`--json` | 导入项目根目录已有容器配置 | 已存在则拒绝；元数据为规范 JSON |
| `images migrate` | `--dry-run`、`--json` | 把旧 `.deck-metadata` 升级为规范格式 | 只写元数据文件；无法解析的快照逐个报错不静默跳过 |
| `images info` | 镜像名 | 配置完整性与目录信息 | 只读文件系统 |
| `images clean` | `--keep`、`--name`、`--yes`、`--dry-run`、`--config-only`、`--engine` | 清理或预览清理结果 | `--keep >= 0`；`--name --yes` 支持无人值守；引擎查询失败时保留配置 |
| `clean` | `--dry-run`、`--config-only`、`--engine` | 清理选中 Images/Custom 配置 | 无效序号返回非零；Templates 仅给更新建议 |
| `custom list` | 无 | Custom 配置列表 | 只读 |
| `custom create` | 名称、类型 | 创建 Custom 配置 | 拒绝覆盖与非法名称 |
| `custom edit` | 名称、`--open` | 显示路径或用默认程序打开 | 默认只读；`--open` 才启动系统应用 |
| `custom clean` | 名称、`--yes` | 删除 Custom 配置 | 路径边界检查；`--yes` 仅用于明确目标自动化 |
| `custom init` | 名称（可选） | 不依赖模板直接创建 Custom | 生成最小 Dockerfile / compose.yaml / .env；重名阻止 |
| `custom import` | 配置名、`--from`、`--json` | 从已有目录导入为 Custom，锚定来源路径用于差异跟踪 | compose / Dockerfile 变体标准化为标准名；`.deck-source.json` 写入 `OriginPath` + `OriginKind=external` + 双基线哈希；只复制不删除源文件 |
| `custom lineage` | 名称（可选）、`--project`、`--json` | Custom 与上游的一致性报告；外部来源时输出三方漂移判定 | 只读；`originDrift` ∈ in-sync / origin-changed / local-changed / both-changed / unavailable |
| `custom sync` | 配置名、`--strategy`、`--project`、`--json` | 按策略处理外部来源与 Deck 副本的差异 | 策略 from-origin / to-origin / keep-local；写前自动备份到 `.backup-<时间戳>`；仅 `--json` 输出结构化结果 |
| `discover` | `--root`（必填）、`--deep`、`--json` | 发现目录下已有的容器配置组（compose + Dockerfile + .env） | 只读；默认仅根目录，`--deep` 额外扫描 docker/deploy/dev 等常见子目录；按完整度分类并给出建议名称 |
| `templates list` | 无 | 模板列表 | 只读本地模板目录 |
| `templates config` | 无 | 仓库、分支、缓存配置 | 读取配置 |
| `templates update` | 无 | 从配置仓库更新模板 | 配置分支浅克隆、稀疏检出、重试与临时目录清理 |
| `templates sync` | 无 | 同 update | 强制同步别名 |
| `templates clean` | `--yes` | 清理本地模板缓存 | 默认确认；不影响 Custom/Images |
| `templates adopt` | 模板名、`--from`、`--json` | 把根目录已有容器配置接管为项目内模板 | 已存在则拒绝；只复制不删除根目录文件 |
| `templates drift` | `--project`、`--json` | Custom 与 Images 快照的逐文件差异 | 只读；不提供覆盖动作 |
| `templates repo add` | 仓库地址、`--branch`、`--path`、`--json` | 克隆并登记工作副本到 `~/.deck/repos/` | 官方仓库只读；重名与非空目录拒绝覆盖 |
| `templates repo list/status/templates/read` | 仓库 id、`--json` | 工作副本状态、模板与文件 | 只读；官方只读 |
| `templates repo pull` | 仓库 id、`--json` | 拉取最新模板 | `--ff-only`，本地未推送时需人工处理 |
| `templates repo commit` | 仓库 id、`--template`、`--message`、`--push`、`--json` | 提交模板变更，可选推送 | 官方仓库拒绝；结构化 argv |
| `templates repo publish` | Custom 名、仓库 id、`--name`、`--message`、`--push`、`--json` | 把 Custom 发布为自有仓库模板 | 官方仓库拒绝；`--message` 才自动提交；`--push` 才推送 |
| `doctor` | `--engine` | 环境诊断与退出码 | 检查引擎、Compose、磁盘、网络、仓库和目录结构 |
| `install` | `kiri/podman/docker/auto`、`--yes`、`--no-interactive` | 安装并确认引擎就绪 | 包管理器或 Deck 弹性下载；区分已安装与可用 |
| `registry test` | 无 | 并行镜像源探测结果 | 网络只读 |
| `registry status` | 无 | 项目首选源与 Kiri 限制 | 不读取伪 `daemon.json` |
| `registry configure` | 镜像源、`--yes`、`--no-interactive` | 保存项目首选源 | 仅写 Deck 配置；Kiri 无全局 registry-mirrors |
| `--help` / `-V` | 无 | 帮助 / 版本 | 只读 |

## 网络与缓存契约

- Deck 自管 HTTP 下载：4 次指数退避、Range 续传、60 秒读取超时、`.part`、原子落盘。
- rootfs 与安装包缓存在 `~/.deck/cache/`。
- Git 模板使用配置分支浅克隆、低网速阈值和 3 次重试。
- 容器镜像由 Podman/Docker 分层拉取，模板通过 `DOCKER_REGISTRY` 使用项目镜像源。

## 验证基线

- 所有命令帮助解析通过。
- 单元测试覆盖参数构造、EOF、引擎严格选择、清理失败保护、rm 归属与确认。
- 真实 Podman 验证覆盖构建、启动、停止、重启、日志、Shell、ps、rm、清理、模板同步、registry、doctor 和安装检测。
- Windows 上 Tauri 桌面应用可构建并启动；前端命令构造测试与 Rust 单元测试通过。
