# Deck

**Deck 是一个容器环境配置编排 CLI：它把模板、自定义配置和构建快照转成可复现的 Kiri、Podman 或 Docker 开发/生产环境。**

它解决的是手工复制 Dockerfile / Compose、环境参数漂移、容器与配置对不上、团队无法复用环境的问题。你仍然得到标准的 Dockerfile、Compose 和 `.env`；即使不再使用 Deck，这些配置也能直接被容器引擎使用。

## Deck 负责什么

- 管理 `.deck/templates → .deck/custom → .deck/images` 三层配置生命周期。
- 同步团队模板、生成可编辑配置、保存可追溯的构建快照。
- 检测、引导安装并调用 Kiri / Podman / Docker。
- 编排构建、启动、停止、日志、Shell、端口和统一清理。
- 让交互式使用和 AI/CI 无人值守使用共享同一套配置。

## Deck 不负责什么

- 不实现容器引擎、Linux VM、镜像仓库或容器运行时。
- 不管理业务源码，也不替业务决定运行逻辑。
- 不把配置锁定在 Deck 中；生成物保持标准、可迁移。

## 架构

[打开交互式架构图](docs/system-architecture.html)：查看 Deck 的管理边界、`templates → custom → images` 三层配置链，以及 Kiri、Podman、Docker 在运行时层的位置。

## 最快上手

安装 Deck 后，在宿主机项目根目录执行：

```bash
mkdir my-project
cd my-project
deck start nodejs
```

Deck 会初始化 `.deck`、同步模板、选择环境、处理端口与项目名称，然后构建并启动容器。无人值守场景可直接指定目标：

```bash
deck start --engine kiri --target template:nodejs-default \
  --workflow build --environment dev --yes --no-interactive
```

## 快速开始

### 下载预编译版本

从 [Github Releases](https://github.com/chatterzhao/deck/releases) 或 [Gitee Releases](https://gitee.com/zhaoquan/deck/releases/) 页面下载适合您系统的版本：

- **Windows**: `deck-vX.X.X-win-x64.msi` 或 `deck-vX.X.X-win-arm64.msi`
- **Linux**: `deck-vX.X.X-linux-x64.deb` / `deck-vX.X.X-linux-x64.rpm` 或 ARM64 版本
- **macOS**: `deck-vX.X.X-osx-x64.pkg` 或 `deck-vX.X.X-osx-arm64.pkg`

### 安装或卸载步骤

#### Windows
1. 下载 `.msi` 安装包
2. 双击运行安装程序，按向导完成安装
3. 安装完成后，在终端中运行 `deck --help` 验证
4. 卸载方法：控制面板 → 程序和功能 → 找到 `Deck` 并卸载

#### macOS
1. 下载 `.pkg` 安装包
2. 双击运行安装程序（双击安装包后，如果提示安全问题，问是否移动到“废纸篓”，不要点这个按钮，点其他的按钮，比如“确定”，然后打开“系统设置”中的“安全性和隐私”，滚到底，在安全区域，点击“仍要打开”）
3. 按向导完成安装
3. 安装完成后，在终端中运行 `deck --help` 验证
4. 终端执行 `deck-uninstall`

#### Linux
1. 下载对应的 `.deb` 或 `.rpm` 包
2. Ubuntu/Debian: `sudo dpkg -i deck-vX.X.X-linux-x64.deb`
3. CentOS/RHEL: `sudo rpm -ivh deck-vX.X.X-linux-x64.rpm`
4. 或通过包管理器安装（如 apt、yum）
5. 验证安装：`deck --help`
6. 卸载方法：终端执行命令 `rm -rf /usr/local/bin/deck`

### 开始使用 deck 命令

```bash
# 假如您还没有项目目录，则在终端执行命令或手工创建项目目录
# 在宿主机创建（不是容器内）
mkdir my-project
```
```bash
# 在终端执行命令进入您的项目目录
cd my-project
```

### 执行 deck start 命令
> 注意：deck start 命令必须在项目根目录（my-project）比如 `weichat/` 下运行，因为它会自动创建 .deck 目录，并自动把根目录挂在到容器的 workspace。此命令会自动尝试安装 podman 或 docker 并启动，如果您想手工安装或者自动安装失败，请先手工安装 [podman](https://podman.io) 和 `podman compose` provider、[podman-compose](https://github.com/containers/podman-compose)，或 [docker](https://www.docker.com) 和 [docker-compose](https://docs.docker.com/compose/)。使用 `--workflow build --no-interactive` 直接构建模板时，必须同时指定 `--environment dev|test|prod`。
```bash
# 在终端应用执行命令启动交互式环境选择
deck start

# 或直接指定环境模板前缀进行筛选模板
# 建议模板命名是`xx-yy`，如`avalonia-default`，命令会自动取前缀xx，它的作用仅是筛选，当前缀没有命中，会显示所有模板
deck start nodejs
deck start python
deck start golang
```

Deck 三层目录 `templates -> custom -> images`和 `config.json` 文件的说明：
```
your-project/
└── .deck/                    # 工具管理目录（执行 deck start 命令后自动创建）
    ├── config.json           # 配置文件
    ├── templates/            # 远程模板（执行 deck start 命令后会从仓库拉取最新模板覆盖）
    │   ├── nodejs-default/
    │   ├── python-default/
    │   └── golang-default/
    ├── custom/               # 用户配置（可编辑）
    │   ├── nodejs-customized/
    │   └── python-api/
    └── images/               # 构建记录（不建议修改，最佳实践是永远与已构建镜像一致）
        ├── nodejs-customized-20250121-1430-dev/
        ├── nodejs-customized-20250121-1430-prod/
        └── python-api-20250120-0920/
```
- templates 目录存放官方模板。您可在 .deck/config.json 中设置您自己的仓库链接（注意：这个目录每次执行 deck start 命令都会从仓库拉取最新模板覆盖，所以你不应在这个目录进行模板配置，否则执行命令就丢失，应该复制到 custom 目录进行配置）。`.deck/templates` 目录在您项目建议添加 .gitignore 忽略
- custom 目录存放您的自定义模板。您可以在 custom 目录里创建新的模板，也可以复制 templates 目录里的模板来这里修改。`.deck/custom` 目录建议参与 git 跟踪，便于团队共享可编辑配置；Deck 生成的 `.gitignore` 不会忽略该目录。
- images 目录存放您基于 templates 或 custom 目录里某个配置构建镜像的配置。为了方便您与镜像或容器进行对照，知道当前镜像或容器的构建配置是什么，除 .env 里的运行时变量可修改外（运行时变量，每次启动容器会读取。建议开发或测试可这样直接修改，标准操作应该是 custom 修改好一个配置，构建后，images 不做任何修改，永远与构建后的镜像或容器能对应上）。假如您自定义的某个配置，当您构建镜像等测试没有问题，可以复制到 templates 目录，然后提交到 github 仓库，之后执行 deck start 将会自动从仓库获取到，这也是您内部团队共用模板的方式。`.deck/images` 是构建快照，Deck 生成的 `.gitignore` 默认忽略该目录；如需共享快照，可自行调整忽略规则。注：如果您仅仅想通过文本与团队进行分享而不是镜像文件，请禁止在容器内部手工修改配置版本，比如 dotnet8 -> dotnet9 等，否则您别人用您的配置拉取的镜像，运行您的项目可能与您的不一致。
- config.json 用于存放配置模板的链接。如果您想更换模板为您自己的仓库，您需要修改链接，否则不需要修改

### 命令价值对照表

下表中 `<engine>` 表示 `docker`、`podman` 或 `kiri`。完整的命令职能、自动化与安全契约见 [命令职能矩阵](docs/command-matrix.md)。Deck 不是替代这些引擎，而是在引擎命令之上增加配置管理、项目上下文和生命周期编排。Kiri 通过内置的 `kiri` Docker context 接入，Deck 仅在自身进程内设置 `DOCKER_CONTEXT=kiri`，不会修改您的全局默认 context；选择 `docker` 时会清除继承的 `DOCKER_CONTEXT`。Kiri 不读取 `daemon.json`，镜像源通过模板的 `DOCKER_REGISTRY` 生效。`start`、`stop`、`restart`、`logs`、`shell`、`doctor`、`clean`、`images clean`、`ps`、`rm` 均支持 `--engine auto|kiri|podman|docker`。显式指定引擎时不会回退到其他引擎，所选引擎不可用时命令返回非零退出码。

| Deck 命令 | 等效引擎命令或组合 | Deck 额外生成 / 负责 | 直接用引擎时 Deck 不知道什么 |
|---|---|---|---|
| `deck start` | `<engine> compose up -d --build` | 同步模板、选择配置、生成 Images 快照、更新 `.env`/Compose、处理端口和项目名、复用已有容器 | 当前目录对应哪个 Deck 配置、历史构建和环境类型 |
| `deck stop` | `<engine> stop <name/id>` | 从镜像名解析真实容器，支持交互选择 | 镜像、配置目录与容器的对应关系 |
| `deck restart` | `<engine> restart <name/id>` | 同上，并保持项目上下文 | 容器是否由当前 Deck 项目创建 |
| `deck logs [-f]` | `<engine> logs [-f] <name/id>` | 解析真实容器名，支持项目内选择与实时跟随 | 日志属于哪个 Images 快照 |
| `deck shell` | `<engine> exec -it <name/id> bash` | 自动选择引擎并解析容器 | 配置与运行容器的映射 |
| `deck ps` | `<engine> ps -a` | 按当前项目过滤并关联 Images/Custom/Templates | 哪些容器属于当前项目 |
| `deck rm [--remove-image]` | `<engine> rm [-f] <name/id>` | 项目内选择、命名删除前确认、按 Deck 元数据或 Compose 标签过滤容器；关联镜像仅在 `--remove-image` 时删除 | 删除后 `.deck` 配置是否应同步清理 |
| `deck images list` | 读取 `.deck/images` | 统一展示配置与目录完整性 | 配置是否完整、目录大小与创建时间 |
| `deck images info` | 读取 `.deck/images` 与文件系统 | 汇总配置、文件系统和目录状态；容器运行状态使用 `deck ps` | 配置快照与目录的完整关系 |
| `deck images clean` | `<engine> rm -f` + `<engine> rmi -f` + 删除配置目录 | 清理选中镜像、同名容器与配置目录，带生产容器保护、确认和 `--dry-run`/`--config-only`；`--name --yes` 支持自动化 | 哪些资源可以安全一起删除 |
| `deck clean` | 上述清理命令的组合 | 在 Images/Custom/Templates 间统一选择；Templates 仅提供更新建议 | 用户真正想清理哪一层 |
| `deck custom list` | 列出 `.deck/custom` | 提供 Deck 配置视图 | 目录是否有完整 Dockerfile/Compose/.env |
| `deck custom create` | 复制模板 + 修改 `PROJECT_NAME` | 模板筛选、名称校验、防覆盖 | 新配置来自哪个模板 |
| `deck custom edit` | 无直接等价命令 | 显示配置文件路径；`--open` 使用系统默认程序打开首个现有配置文件 | 配置目录与关键文件是否完整 |
| `deck custom import <name> --from <dir>` | 手工复制 Dockerfile/Compose | 把已有目录的容器配置纳入为 Custom，标准化文件名并锚定来源路径 | 源文件是否被改动、`custom lineage` 的差异跟踪 |
| `deck custom lineage` | 无直接等价命令 | 报告 Custom 与模板或外部来源的一致性（含三方漂移） | 外部配置改了没有、Deck 副本改了没有 |
| `deck custom sync <name> --strategy` | 手工比对并复制 | 按 from-origin / to-origin / keep-local 处理差异，写前自动备份 | 差异由谁覆盖、覆盖前的版本 |
| `deck discover --root <dir> [--deep]` | `find` + 人工识别 | 发现目录下已有的容器配置组（compose + Dockerfile + .env） | 哪些已有项目可以纳入 Deck |
| `deck custom clean [--yes]` | 删除 `.deck/custom/<name>` | 二次确认和路径安全校验；`--yes` 用于明确目标的自动化清理 | 目录是否位于 Deck 管理边界内 |
| `deck templates list` | 列出 `.deck/templates` | 提供可用模板视图 | 模板来源和可用性 |
| `deck templates update` | `git clone/pull` 模板仓库 | 按 `.deck/config.json` 同步并覆盖模板 | 远程模板仓库、分支和缓存策略 |
| `deck templates config` | 读取 `.deck/config.json` | 展示 Deck 模板配置 | 配置来源和合并规则 |
| `deck templates sync` | 等同 update | 强制从配置的远程仓库同步模板 | 远程模板仓库、分支和缓存策略 |
| `deck templates clean` | 删除本地模板缓存 | 清理 `.deck/templates`，`--yes` 跳过确认；下次 start/update 自动恢复 | 模板会自动同步覆盖 |
| `deck doctor` | `<engine> info` + 磁盘/网络/工具检查 | 检查 `.deck`、引擎、Compose、空间和模板仓库 | 当前项目是否具备完整运行条件 |
| `deck install <kiri\|podman\|docker\|auto>` | Homebrew / WinGet / APT 等安装命令 | 检测系统、选择引擎、安装并初始化 context/machine；区分“已安装”和“引擎已就绪” | 应该安装哪个引擎以及如何接入 Deck |
| `deck registry test/status/configure` | HTTP 探测 + 项目配置写入 | 实测国内源、更新项目首选源（Kiri 不支持全局镜像配置） | 哪个镜像源当前可用、模板应使用哪个前缀 |
| `deck --help` / `deck <command> --help` | `<engine> --help` | 查看 Deck 的参数和交互契约 | Deck 特有的配置与生命周期选项 |

## 🌐 网络韧性与缓存

Deck 对不同类型的下载采用不同策略：

- **Podman rootfs 与安装包**：Deck 使用 HTTP 下载器，支持 4 次指数退避重试、HTTP Range 断点续传、60 秒读取超时、`.part` 临时文件和原子落盘；文件缓存在 `~/.deck/cache/podman-rootfs/` 与 `~/.deck/cache/podman-installer/`。rootfs 下载失败时回退到 `podman machine init` 自带下载。
- **Git 模板**：按 `remoteTemplates.branch` 配置分支进行浅克隆，只稀疏检出 `templates`；Git 使用低网速阈值，克隆失败最多重试 3 次并清理不完整临时目录。
- **容器镜像**：由 Podman/Docker 分层拉取并缓存；模板通过 `DOCKER_REGISTRY` 使用项目首选镜像源，Kiri 不支持全局 `daemon.json` 镜像配置。
- **镜像源探测**：并行测试候选源，单个源 8 秒超时；`deck registry configure` 只更新项目首选源，不修改引擎全局配置。

## 📚 使用指南

### 智能清理功能详解

**主清理命令 `deck clean`：**
```bash
$ deck clean
请选择要清理的类型：

Images list:
1. nodejs-app-20250121-1430
2. python-api-20250120-0920

Custom list:
3. nodejs-customized
4. python-api

Templates list:
5. nodejs-default
6. python-default

请输入序号（或按Enter取消）: 1
你输入类型是镜像，将同时清理images下的目录、同名镜像、同名容器，请谨慎操作，确认删除 nodejs-app-20250121-1430？ (y/n): y
```

**三层统一管理示例（.NET版本重要优化）：**

**`deck images list` / `deck images info <名称>` - 配置目录信息：**
```bash
$ deck images list
当前项目 Images 配置：
1. nodejs-app-20250121-1430
2. python-api-20250120-0920

$ deck images info nodejs-app-20250121-1430
配置目录: .deck/images/nodejs-app-20250121-1430
Dockerfile: 存在
compose.yaml: 存在
.env: 存在
```
> `images list/info` 读取 `.deck/images` 与文件系统，不查询容器引擎；容器运行状态请使用 `deck ps`。

**`deck images clean` - 清理选中资源：**
```bash
$ deck images clean --keep 5 --engine podman
请选择清理策略：
1. 清理旧镜像（每个前缀保留最新 5 个）
2. 选择单个 Images 配置目录

# 选择目录清理时，会检查同名容器、镜像和生产容器保护，
# 确认后删除容器、镜像与 .deck/images/<名称> 目录。
# --dry-run 只展示计划；--config-only 只删除配置目录；--keep 必须 >= 0。
```

**`deck templates clean` - 清理本地模板缓存：**
```bash
$ deck templates clean --yes
✅ 本地模板缓存已清理
💡 下次 deck start 或 deck templates update 会重新同步模板
```
> 不带 `--yes` 时会先要求确认；该命令只清理 `.deck/templates`，不影响 `.deck/custom` 与 `.deck/images`。

### 交互式选择体验（.NET版本优化）

**无参数交互式选择示例：**
```bash
$ deck stop

💡 提示：您也可以直接使用 Podman 命令：
   podman stop a1b2c3d4    # 停止 nodejs-app-dev
   podman ps -a            # 查看所有容器

请选择要停止的容器：

当前项目相关容器：
1. nodejs-app-20250121-1430-dev (运行中) [ID: a1b2c3d4]
2. nodejs-app-20250121-1430-test (已停止) [ID: e5f6g7h8]


请输入序号（或按 Enter 取消）: 1
正在停止容器 nodejs-app-20250121-1430-dev...
✅ 已停止容器 nodejs-app-20250121-1430-dev (a1b2c3d4)

等效的 Podman 命令：podman stop a1b2c3d4
```

**智能项目容器过滤：**
```bash
$ deck ps
💡 提示：您也可以直接使用 Podman 命令：
💡 查看所有容器：podman ps -a
💡 查看系统容器：podman ps -a --all

当前项目相关容器：

运行中 (2)：
- nodejs-app-20250121-1430-dev [ID: a1b2c3d4] 运行时间: 2小时
- nodejs-app-20250121-1430-prod [ID: e5f6g7h8] 运行时间: 1天

已停止 (1)：  
- nodejs-app-20250121-1430-test [ID: x9y8z7w6] 退出码: 0
```

## 镜像与容器概念

- **镜像（Image）**: 静态的应用模板，类似于"光盘镜像"
- **容器（Container）**: 镜像的运行实例，类似于"正在运行的程序"
- **关系**: 一个镜像可以创建多个容器，删除镜像前需要先处理所有相关容器

**podman 命令：**

```bash
# 容器操作（操作运行实例）
podman ps -a                      # 查看所有容器（运行中+已停止）
podman stop [CONTAINER-name/ID]        # 停止容器
podman rm [CONTAINER-name/ID]          # 删除容器

# 镜像操作（操作静态模板）
podman images                     # 查看所有镜像
podman rmi [IMAGE-name/ID]        # 删除镜像（需要先删除相关容器）
podman build -t [IMAGE-NAME] .    # 构建镜像

# 清理构建缓存
podman builder prune -f

# 清理系统资源
podman system prune -f
```

## 容器开发最佳实践

### VS Code容器开发

1. **安装必要 VS Code 扩展**：
   - [Dev Containers](https://marketplace.visualstudio.com/items?itemName=ms-vscode-remote.remote-containers) - 容器开发支持

2. **Podman配置**：
   > 如果您安装是 docker 则不用配置，否则要配置，不然下一步连接时，会提示没有安装 docker
   如果使用Podman而非Docker，需要在VS Code设置中添加以下配置：
   ```json
   {
     "remote-containers.containerEngine": "podman",
     "dev.containers.dockerPath": "podman"
   }

3. **连接到运行中的容器**：
> 先把容器运行起来
   1. 点击VS Code左下角的`><`图标
   2. 选择"Attach to Running Container..."或"附加到正在运行的容器..."
   3. 将列出容器，选择目标容器
   4. 这个时候，一般 VS Code 左侧资源管理器还看不到打开的项目，你需要：
     - 点击“资源管理器”图标
     - 然后看到“已连接到远程。”下面有个按钮“打开文件夹”，点击它
     - 弹窗输入框会有"/root/"，把它删除，然后输入“workspace"，然后在现实的列表找到 “workspace”，点击它
     - 然后点输入框右侧的“确定”按钮
     - 这个时候资源管理器就现实项目了
     - 之后就正常进行开发

   5. 如果您还没有通过上一步打开项目，你可在终端中输入 "cd /workspace"，注意要有斜杠

## 🛠️ 系统要求

- **容器引擎**: Docker、Podman 或 Kiri（Kiri 通过 Docker context 接入）
- **操作系统**: 
  - Windows 10/11 (x64/ARM64)
  - macOS 10.15+ (Intel/Apple Silicon)
  - Linux (x64/ARM64)

## 🖥️ Deck Desktop

Deck Desktop 是 CLI 的图形控制台。主视图是**血缘画布**：仓库、模板、Custom、Images 快照、容器按单向箭头连接，节点右侧的 `+` 就是动作——从模板派生配置、从配置构建并启动容器。点节点打开详情面板，在那里编辑文件、提交 git、重建快照或控制容器。

侧栏还有 **容器列表**（kiri 风格，显示容器名与对应 images 快照名）、**打开项目**（选择本机已有项目目录）、**终端**、**诊断**和**设置**（语言、主题、引擎、版本与更新检查）。首次启动或要接管已有项目时，用「打开项目」选择目录；也可以在派生 Custom 时选目录隐式创建项目。

**键盘操作**：`⌘/Ctrl+K` 打开命令面板（搜索并执行高频操作，含当前项目的所有 Custom）；`⌘/Ctrl+O` 直接打开本机项目；`⌘/Ctrl+1..4` 切换画布 / 容器 / 项目 / 设置；`⌘/Ctrl+\`` 开关终端；`Esc` 由内到外关闭弹层。画布缩放/平移与终端开合状态按项目持久化。

业务逻辑仍由 `deck` CLI 执行，桌面端通过结构化参数调用，不直接操作 Podman/Docker。

- [Desktop 交互架构图](docs/desktop-architecture.html) · [架构与边界](docs/desktop/architecture.md) · [开发打包](desktop/README.md)

开发：

```bash
cd desktop
npm install
npm run tauri dev
```

检查：

```bash
npm test
npm run build
cd src-tauri && cargo test
```

Windows 需要 WebView2 Runtime 与 Microsoft C++ Build Tools；macOS/Linux 使用系统 WebView。

## 🤝 贡献

我们欢迎社区贡献！

### 开发环境搭建

从源码构建和运行测试需要 **.NET 10 SDK**（.NET 10 LTS）。

```bash
# 克隆仓库
git clone https://gitee.com/zhaoquan/deck.git # 或 git clone https://github.com/chatterzhao/deck.git
cd deck

# 安装依赖
dotnet restore

# 运行测试
dotnet test

# 运行开发版本
dotnet run --project src/Deck.Console

# macOS 构建（本地）
# 构建后在 build/release 下按您系统平台找到 deck.console 即可复制路径到终端执行
./scripts/build.sh # 或 Windows ./scripts/build.ps1

# macOS 打包（本地）
./scripts/package.sh # 或 Windows ./scripts/package.ps1

# 使用 GitHub 发布
# 通过 tag 触发 GitHub Action
git tag vxx && git push origin vxx

# 删除本地和远程 tag
git tag -d vxx && git push --delete origin vxx
```

### 版本管理

本项目使用 Git tag 作为版本号的唯一来源，确保所有构建和分发包使用一致的版本号。

#### 发布流程（自动版本更新）

通过设置的 Git hooks，可以实现推送 tag 时自动更新版本号：
> 前置条件（先运行）：`./scripts/setup-hooks.sh`
1. 创建 Git tag：`git tag -a v1.2.3 -m "Release version 1.2.3"`
2. 推送 tag（自动更新版本号）：`git push origin v1.2.3`
3. 推送其他更改（如果需要）：`git push`

系统会自动：
- 检测到 tag 推送
- 更新项目中的版本号
- 提交更改（如果需要）

GitHub Actions 会自动验证版本一致性，构建所有平台的二进制文件，创建分发包，并发布到 GitHub Releases。

#### 手动发布流程（可选）

如果你不想使用自动版本更新，也可以手动执行：

1. 更新版本号：`./scripts/update-version.sh 1.2.3`
2. 提交更改：`git add . && git commit -m "chore: update version to 1.2.3" && git push`
3. 创建 Git tag：`git tag -a v1.2.3 -m "Release version 1.2.3"`
4. 推送更改和 tag：`git push && git push origin v1.2.3`

#### 版本号格式
版本号采用 `vX.Y.Z` 格式，遵循 [语义化版本控制规范](https://semver.org/lang/zh-CN/)：
- `v` 前缀是可选的
- `X` 是主版本号（重大变化）
- `Y` 是次版本号（新增功能）
- `Z` 是修订版本号（问题修复）

#### 自动版本提取
构建脚本会自动从 Git tag 提取版本号：
```bash
# 提取版本号并移除 'v' 前缀
TAG_VERSION="${GITHUB_REF_NAME#v}"
```

#### 版本管理工具
项目提供了以下脚本来管理版本：

1. **版本验证脚本** - 验证版本一致性：
   ```bash
   # 验证当前版本一致性
   ./scripts/validate-version.sh
   
   # 验证新版本是否比当前版本大
   ./scripts/validate-version.sh v1.2.3
   ```

2. **版本更新脚本** - 更新项目中的版本号：
   ```bash
   # 更新项目版本号
   ./scripts/update-version.sh 1.2.3
   ```

3. **Git hooks 设置** - 设置 Git hooks：
   ```bash
   # 设置 Git hooks（包括 pre-commit 和 pre-push）
   ./scripts/setup-hooks.sh
   ```

### 项目结构

```
src/
├── Deck.Console/          # 命令行界面
├── Deck.Core/             # 核心业务逻辑
├── Deck.Services/         # 业务服务层
└── Deck.Infrastructure/   # 基础设施层
tests/
├── Deck.Console.Tests/    # 控制台测试
└── Deck.Services.Tests/   # 服务层测试
```

## 📄 许可证

本项目基于 [MIT License](LICENSE) 开源。

Copyright © 2025 Deck Team

## 🔗 相关链接

- [问题反馈](https://gitee.com/zhaoquan/deck/issues)
- [讨论区](https://github.com/chatterzhao/deck/discussions)

---

⭐ 如果这个项目对您有帮助，请给我们一个 Star！