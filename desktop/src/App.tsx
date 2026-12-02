import { useCallback, useEffect, useRef, useState } from "react";
import { Channel, invoke } from "@tauri-apps/api/core";
import { confirm, open } from "@tauri-apps/plugin-dialog";
import TerminalPanel from "./TerminalPanel";
import VersionPanel from "./VersionPanel";
import PublishPanel from "./PublishPanel";
import { FileEditor, FileList, LayerSection, ResourceCard, TerminalHint, TemplateSourcePanel, ValueStrip } from "./components";
import {
  buildCustomCreateArgs,
  buildCustomEditArgs,
  buildImagesInfoArgs,
  buildLifecycleArgs,
  buildPsArgs,
  buildStartArgs,
  buildImageCleanArgs,
  buildCustomCleanArgs,
} from "./commands";
import {
  buildGitHint,
  buildTemplateOverrideHint,
  deckValuePoints,
  OFFICIAL_TEMPLATE_REPOSITORY,
  isValidRepository,
  repositoryLabel,
  resolveUpstream,
  tagsOf,
  type Layer,
  type Resource,
  type Snapshot,
  type TemplateSource,
} from "./domain";
import {
  buildTemplatesConfigArgs, buildTemplatesUpdateArgs, buildRepoListArgs, buildRepoAddArgs,
  buildRepoTemplatesArgs, buildRepoReadArgs, buildRepoCommitArgs, buildRepoPullArgs,
  buildCustomInitArgs, buildDriftArgs, buildTemplateUseArgs, buildCustomLineageArgs,
} from "./commands";
import PipelineView from "./PipelineView";
import CanvasView from "./CanvasView";
import { parseLineage, type LineageReport } from "./lineage";
import {
  canEditRepo, parseDrift, parseRepoList, parseRepoTemplates,
  type Repo, type RepoTemplate, type ProjectDrift,
} from "./repository";

type DeckInfo = { path: string; version: string };
type DesktopSettings = {
  cliPath?: string | null;
  engine?: string | null;
  projects?: string[];
  activeProject?: string | null;
};
type OutputLine = { id: string; stream: "stdout" | "stderr" | "system"; text: string };
type OperationMessage =
  | { kind: "stdout"; operationId: string; line: string }
  | { kind: "stderr"; operationId: string; line: string }
  | { kind: "exit"; operationId: string; code: number };
type TerminalTab = { id: string; label: string; cwd: string; command: string | null };
type FileSelection = { layer: Layer; name: string; file: string };

const layerOf = (layer: Layer): string => layer;

export default function App() {
  const [deck, setDeck] = useState<DeckInfo | null>(null);
  const [deckError, setDeckError] = useState<string | null>(null);
  const [cliPath, setCliPath] = useState("");
  const [project, setProject] = useState<Snapshot | null>(null);
  const [projectError, setProjectError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [projectPaths, setProjectPaths] = useState<string[]>([]);
  const [commitMessage, setCommitMessage] = useState("");
  const [changes, setChanges] = useState<string[]>([]);
  const [engine, setEngine] = useState("podman");
  const [lines, setLines] = useState<OutputLine[]>([]);
  const [busy, setBusy] = useState(false);
  const [terminalOpen, setTerminalOpen] = useState(true);
  const [tabs, setTabs] = useState<TerminalTab[]>([]);
  const [activeTabId, setActiveTabId] = useState<string | null>(null);
  const [expandedId, setExpandedId] = useState<string | null>(null);
  const [selection, setSelection] = useState<FileSelection | null>(null);
  const [fileContent, setFileContent] = useState("");
  const [fileDirty, setFileDirty] = useState(false);
  const [hint, setHint] = useState<string | null>(null);
  const [createName, setCreateName] = useState("");
  const [repoInput, setRepoInput] = useState("");
  const [branchInput, setBranchInput] = useState("main");
  const [sourceBusy, setSourceBusy] = useState(false);
  const [view, setView] = useState<"canvas" | "pipeline" | "workbench">("canvas");
  const [repos, setRepos] = useState<Repo[]>([]);
  const [activeRepoId, setActiveRepoId] = useState<string | null>(null);
  const [repoTemplates, setRepoTemplates] = useState<RepoTemplate[]>([]);
  const [drift, setDrift] = useState<ProjectDrift | null>(null);
  const [lineage, setLineage] = useState<LineageReport | null>(null);
  const [inspected, setInspected] = useState<{ label: string; subtitle: string; path?: string } | null>(null);
  const [repoEditor, setRepoEditor] = useState<{ id: string; template: string; file: string; content: string } | null>(null);
  const operationRef = useRef<string | null>(null);
  const operationChannels = useRef(new Set<Channel<OperationMessage>>());
  const terminalWriters = useRef(new Map<string, (command: string) => void>());
  const outputRef = useRef<HTMLPreElement>(null);

  const loadDeck = useCallback(async (path?: string) => {
    try {
      const info = await invoke<DeckInfo>("deck_info", { explicitPath: path || null });
      setDeck(info);
      setCliPath(info.path);
      setDeckError(null);
      return true;
    } catch (error) {
      setDeck(null);
      setDeckError(String(error));
      return false;
    }
  }, []);

  useEffect(() => {
    void invoke<DesktopSettings>("load_settings").then((settings) => {
      if (settings.engine) setEngine(settings.engine);
      if (settings.cliPath) setCliPath(settings.cliPath);
      if (settings.projects) setProjectPaths(settings.projects);
      void loadDeck(settings.cliPath ?? undefined);
    });
  }, [loadDeck]);

  useEffect(() => {
    outputRef.current?.scrollTo({ top: outputRef.current.scrollHeight });
  }, [lines]);

  const saveSettings = async (patch: Partial<DesktopSettings> = {}) => {
    const settings: DesktopSettings = {
      engine: patch.engine ?? engine,
      cliPath: patch.cliPath ?? cliPath,
      projects: patch.projects ?? projectPaths,
      activeProject: patch.activeProject ?? project?.root ?? null,
    };
    await invoke("save_settings", { settings });
  };

  const rememberProject = async (path: string) => {
    const next = Array.from(new Set([...projectPaths, path]));
    setProjectPaths(next);
    await saveSettings({ projects: next, activeProject: path });
  };

  /** 调用 CLI 的 --json 命令并拿到结构化输出；cwd 缺省用当前项目根。 */
  const callJson = async (args: string[], cwd?: string): Promise<string> => {
    if (!deck) throw new Error("未找到 Deck CLI");
    return invoke<string>("run_deck_json", {
      cliPath: deck.path,
      args,
      cwd: cwd ?? project?.root ?? deck.path.replace(/[^\\/]+$/, ""),
    });
  };

  const loadRepos = async () => {
    try {
      const items = parseRepoList(await callJson(buildRepoListArgs()));
      setRepos(items);
      if (items.length > 0 && !items.some((item) => item.id === activeRepoId)) {
        setActiveRepoId(items[0].id);
      }
      setProjectError(null);
    } catch (error) {
      setProjectError(`读取仓库列表失败: ${String(error)}`);
    }
  };

  const loadRepoTemplates = async (id: string) => {
    try {
      setRepoTemplates(parseRepoTemplates(await callJson(buildRepoTemplatesArgs(id))));
      setProjectError(null);
    } catch (error) {
      setProjectError(`读取模板失败: ${String(error)}`);
    }
  };

  const loadDrift = async () => {
    if (!project) return;
    try {
      setDrift(parseDrift(await callJson(buildDriftArgs(project.root))));
    } catch (error) {
      setProjectError(`检测漂移失败: ${String(error)}`);
    }
  };

  useEffect(() => {
    if (deck) void loadRepos();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [deck]);

  useEffect(() => {
    if (activeRepoId) void loadRepoTemplates(activeRepoId);
    else setRepoTemplates([]);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [activeRepoId]);

  const loadLineage = async () => {
    if (!project) return;
    try {
      setLineage(parseLineage(await callJson(buildCustomLineageArgs(project.root))));
    } catch (error) {
      setProjectError(`读取血缘失败: ${String(error)}`);
    }
  };

  useEffect(() => {
    if (project) {
      void loadDrift();
      void loadLineage();
    } else {
      setDrift(null);
      setLineage(null);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [project]);

  const addRepo = async (repository: string, branch: string, path: string) => {
    setBusy(true);
    try {
      const text = await callJson(buildRepoAddArgs(repository, branch, path));
      const result = JSON.parse(text);
      if (!result.success) {
        setProjectError(`添加仓库失败: ${(result.logs ?? []).join(" ")}`);
        return;
      }
      setNotice("仓库已添加并克隆到本地工作副本。");
      await loadRepos();
      if (result.repository?.id) setActiveRepoId(result.repository.id);
    } catch (error) {
      setProjectError(`添加仓库失败: ${String(error)}`);
    } finally {
      setBusy(false);
    }
  };

  const readTemplateFile = async (id: string, template: string, file: string) => {
    try {
      const result = JSON.parse(await callJson(buildRepoReadArgs(id, template, file)));
      setRepoEditor({ id, template, file, content: result.content ?? "" });
    } catch (error) {
      setProjectError(`读取文件失败: ${String(error)}`);
    }
  };

  const saveRepoFile = async () => {
    if (!repoEditor) return;
    // 模板仓库工作副本的写入通过 commit 命令完成；这里展示编辑后让用户填提交信息。
    setNotice(`已读取 ${repoEditor.file}，编辑后请用提交信息框执行 git commit。模板工作副本不提供单独保存。`);
  };

  const commitTemplate = async (id: string, template: string, message: string, push: boolean) => {
    setBusy(true);
    try {
      const text = await callJson(buildRepoCommitArgs(id, template, message, push));
      const result = JSON.parse(text);
      setNotice((result.logs ?? []).join(" ") || (result.success ? "提交完成。" : "提交失败。"));
    } catch (error) {
      setProjectError(`提交失败: ${String(error)}`);
    } finally {
      setBusy(false);
    }
  };

  const useTemplate = async (template: string) => {
    if (!project) {
      setNotice("请先打开一个项目，模板会复制到该项目的 .deck/custom。");
      return;
    }
    const name = window.prompt("复制到 Custom 的名称", template);
    if (!name || !name.trim()) return;
    void run(buildTemplateUseArgs(name.trim(), template));
  };

  const addTerminal = (label = "Shell", command: string | null = null) => {
    if (!project) return;
    const id = crypto.randomUUID();
    setTabs((current) => [...current, { id, label, cwd: project.root, command }]);
    setActiveTabId(id);
    setTerminalOpen(true);
  };

  const closeTerminal = (id: string) => {
    setTabs((current) => {
      const next = current.filter((tab) => tab.id !== id);
      setActiveTabId((active) => active === id ? next.at(-1)?.id ?? null : active);
      return next;
    });
    terminalWriters.current.delete(id);
  };

  const loadProject = async (path: string) => {
    try {
      const rootInfo = await invoke<{ hasVcs: boolean; vcsRoot: string | null; hasDeck: boolean }>(
        "inspect_project_root",
        { path },
      );

      if (!rootInfo.hasVcs) {
        const message = rootInfo.vcsRoot
          ? `Deck 只应在项目根目录打开。当前目录未检测到版本控制目录，但上级 ${rootInfo.vcsRoot} 是版本控制根目录。仍要将当前目录当作项目根目录吗？`
          : "Deck 只应在项目根目录打开（通常含 .git、.hg 或 .svn）。当前目录未检测到版本控制目录，确定这是项目根目录吗？";
        if (!await confirm(message, { kind: "warning", okLabel: "确定", cancelLabel: "取消" })) return;
      }

      setProjectError(null);
      setExpandedId(null);
      setSelection(null);
      setHint(null);

      if (rootInfo.hasDeck) {
        const snapshot = await invoke<Snapshot>("scan_project", { root: path });
        setProject(snapshot);
        setRepoInput(snapshot.templateSource.repository);
        setBranchInput(snapshot.templateSource.branch);
        setNotice(null);
        void rememberProject(path);
        const id = crypto.randomUUID();
        setTabs([{ id, label: "Shell", cwd: path, command: null }]);
        setActiveTabId(id);
        return;
      }

      const shouldStart = await confirm(
        "当前根目录尚无 .deck 配置。Deck 将从官方模板仓库自动拉取模板并引导你选择环境（等价于 deck start）。完成后点击“刷新”加载配置。现在继续吗？",
        { kind: "info", okLabel: "确定", cancelLabel: "取消" },
      );
      if (!shouldStart) return;

      setProject({
        root: path,
        templates: [],
        custom: [],
        images: [],
        customTracked: false,
        hasVcs: rootInfo.hasVcs,
        templateSource: {
          repository: OFFICIAL_TEMPLATE_REPOSITORY,
          branch: "main",
          cacheTtl: "24h",
          autoUpdate: true,
          official: true,
          configured: false,
          custom: false,
        },
      });
      setRepoInput(OFFICIAL_TEMPLATE_REPOSITORY);
      setBranchInput("main");
      setNotice("正在从模板仓库初始化：请在下方终端完成 deck start 的提示，然后点击“刷新”。");
      void rememberProject(path);
      const id = crypto.randomUUID();
      setTabs([{ id, label: "deck start", cwd: path, command: `${shellQuote(deck?.path ?? "deck")} start\r` }]);
      setActiveTabId(id);
      setTerminalOpen(true);
    } catch (error) {
      setProjectError(String(error));
    }
  };

  function shellQuote(value: string): string {
    return `'${value.replace(/'/g, "'\\''")}'`;
  }

  const chooseProject = async () => {
    try {
      const selected = await open({ directory: true, multiple: false });
      if (typeof selected === "string") await loadProject(selected);
    } catch (error) {
      setProjectError(String(error));
    }
  };

  const refresh = async () => {
    if (!project) return;
    const snapshot = await invoke<Snapshot>("scan_project", { root: project.root });
    setProject(snapshot);
    await Promise.all([loadDrift(), loadLineage(), loadRepos()]);
  };

  const run = async (args: string[]) => {
    if (!deck || !project || busy) return;
    setBusy(true);
    setLines([{ id: "current", stream: "system", text: `deck ${args.join(" ")}` }]);
    let exited = false;
    const channel = new Channel<OperationMessage>((message) => {
      if (message.kind === "exit") {
        exited = true;
        operationChannels.current.delete(channel);
        setLines((current) => [...current, { id: message.operationId, stream: "system", text: `exit ${message.code}` }]);
        operationRef.current = null;
        setBusy(false);
        return;
      }
      setLines((current) => [...current, { id: message.operationId, stream: message.kind, text: message.line }]);
    });
    operationChannels.current.add(channel);
    try {
      const id = await invoke<string>("run_deck", { cliPath: deck.path, args, cwd: project.root, engine, channel });
      if (!exited) operationRef.current = id;
      setLines((current) => current.map((line) => line.id === "current" ? { ...line, id } : line));
    } catch (error) {
      operationChannels.current.delete(channel);
      operationRef.current = null;
      setLines((current) => [...current, { id: "current", stream: "stderr", text: String(error) }]);
      setBusy(false);
    }
  };

  /** 同步模板仓库：Deck 从 config.json 指定的仓库拉取最新模板覆盖本地。 */
  const syncTemplates = () => {
    void run(buildTemplatesUpdateArgs());
  };

  /** 切换模板仓库；只改 remoteTemplates，registry 等其他配置保持不动。 */
  const switchRepository = async () => {
    if (!project) return;
    const repository = repoInput.trim();
    if (!isValidRepository(repository)) {
      setProjectError("仓库地址无效：仅支持 http://、https://、git@ 或 ssh:// 开头的 git 地址。");
      return;
    }
    setSourceBusy(true);
    try {
      const source = await invoke<TemplateSource>("save_template_source", {
        root: project.root,
        repository,
        branch: branchInput.trim() || "main",
      });
      setProject((current) => current ? { ...current, templateSource: source } : current);
      setNotice("模板仓库已切换。点击「同步模板」从新仓库拉取配置。");
      setProjectError(null);
    } catch (error) {
      setProjectError(String(error));
    } finally {
      setSourceBusy(false);
    }
  };

  const toggleResource = (id: string) => {
    setExpandedId((current) => current === id ? null : id);
    setSelection(null);
    setFileContent("");
    setFileDirty(false);
    setHint(null);
  };

  const selectFile = async (next: FileSelection) => {
    if (!project) return;
    setSelection(next);
    setFileDirty(false);
    setHint(null);
    try {
      const text = await invoke<string>("read_config_file", {
        root: project.root,
        layer: layerOf(next.layer),
        name: next.name,
        file: next.file,
      });
      setFileContent(text);
    } catch (error) {
      setFileContent("");
      setProjectError(String(error));
    }
  };

  const saveFile = async () => {
    if (!project || !selection) return;
    try {
      await invoke("write_config_file", {
        root: project.root,
        layer: layerOf(selection.layer),
        name: selection.name,
        file: selection.file,
        content: fileContent,
      });
      setFileDirty(false);
      await refresh();
      setHint(buildGitHint(selection.name, selection.file));
    } catch (error) {
      setProjectError(String(error));
    }
  };

  const loadChanges = async (name: string) => {
    if (!project) return;
    try {
      setChanges(await invoke<string[]>("git_custom_status", { root: project.root, name }));
    } catch (error) {
      setProjectError(String(error));
    }
  };

  const commitChanges = async (name: string) => {
    if (!project) return;
    try {
      await invoke("git_custom_commit", { root: project.root, name, message: commitMessage.trim() });
      setCommitMessage("");
      await loadChanges(name);
      setNotice("已提交到项目 git，可点击“推送到平台”。");
    } catch (error) {
      setProjectError(String(error));
    }
  };

  const pushChanges = async () => {
    if (!project) return;
    try {
      const output = await invoke<string>("git_push", { root: project.root });
      setNotice(output ? `推送完成：${output}` : "推送完成。");
    } catch (error) {
      setProjectError(String(error));
    }
  };

  const sendHint = () => {
    if (!hint) return;
    const command = `${hint}\r`;
    const activeId = activeTabId ?? tabs.at(-1)?.id;
    const writer = activeId ? terminalWriters.current.get(activeId) : null;
    if (writer) {
      writer(command);
    } else {
      addTerminal("终端提示", command);
    }
    setHint(null);
  };

  const start = (resource: Resource) => {
    const kind = resource.kind === "image" ? "image" : resource.kind === "custom" ? "custom" : "template";
    void run(buildStartArgs(kind, resource.name, engine));
  };

  const shell = (resource: Resource) => addTerminal(resource.name, `deck shell ${resource.name} --engine ${engine}\r`);

  const cleanImage = async (resource: Resource) => {
    if (await confirm(`删除镜像快照 ${resource.name}？此操作不可撤销。`, { kind: "warning", okLabel: "确定", cancelLabel: "取消" })) {
      void run(buildImageCleanArgs(resource.name, engine));
    }
  };

  const cleanCustom = async (resource: Resource) => {
    if (await confirm(`删除自定义配置 ${resource.name}？此操作不可撤销。`, { kind: "warning", okLabel: "确定", cancelLabel: "取消" })) {
      void run(buildCustomCleanArgs(resource.name));
    }
  };

  const createCustom = (template: string) => {
    const name = createName.trim();
    if (!name) return;
    void run(buildCustomCreateArgs(name, template));
    setCreateName("");
  };

  const activeTab = tabs.find((tab) => tab.id === activeTabId) ?? tabs.at(-1);

  return (
    <main className="app-shell">
      <aside className="sidebar">
        <div className="brand"><span className="brand-mark">D</span><div><strong>Deck</strong><small>Desktop</small></div></div>
        <nav>
          <button className={`nav-item ${view === "canvas" ? "active" : ""}`} onClick={() => setView("canvas")}>血缘画布</button>
          <button className={`nav-item ${view === "pipeline" ? "active" : ""}`} onClick={() => setView("pipeline")}>配置管道</button>
          <button className={`nav-item ${view === "workbench" ? "active" : ""}`} onClick={() => setView("workbench")}>项目详情</button>
          <button className="nav-item" onClick={() => setTerminalOpen(true)}>终端</button>
          <button className="nav-item" onClick={() => void run(["doctor", "--engine", engine])}>诊断</button>
        </nav>
        <div className="project-list">
          <p className="eyebrow">PROJECTS</p>
          {projectPaths.map((path) => (
            <button
              key={path}
              className={project?.root === path ? "project-item active" : "project-item"}
              title={path}
              onClick={() => void loadProject(path)}
            >
              {path.split(/[\\/]/).filter(Boolean).at(-1) ?? path}
            </button>
          ))}
          <button className="project-add" onClick={() => void chooseProject()}>+ 添加项目</button>
        </div>
        <div className="sidebar-foot">{deck ? <span className="status-dot" /> : <span className="status-dot bad" />}{deck?.version ?? "未找到 Deck CLI"}</div>
      </aside>

      <section className="workspace">
        <header className="topbar">
          <div><p className="eyebrow">PROJECT</p><h1>{project ? project.root.split(/[\\/]/).pop() : "选择项目"}</h1></div>
          <div className="topbar-actions">
            <select value={engine} onChange={(event) => { const next = event.target.value; setEngine(next); void saveSettings({ engine: next }); }}>
              <option value="podman">Podman</option><option value="docker">Docker</option><option value="kiri">Kiri</option>
            </select>
            <button className="secondary" onClick={() => void refresh()} disabled={!project}>刷新</button>
            <button className="primary" onClick={() => void chooseProject()}>打开项目</button>
          </div>
        </header>

        {deckError && <div className="error-banner">{deckError}<button onClick={() => void loadDeck(cliPath)}>重试</button></div>}
        {projectError && <div className="error-banner">{projectError}<button onClick={() => setProjectError(null)}>关闭</button></div>}
        {notice && <div className="notice-banner">{notice}<button onClick={() => setNotice(null)}>关闭</button></div>}

        {view === "canvas" ? (
          <>
            <CanvasView
              repos={repos}
              activeRepo={repos.find((item) => item.id === activeRepoId) ?? null}
              templates={repoTemplates}
              snapshot={project}
              lineage={lineage}
              busy={busy}
              onSelectRepo={setActiveRepoId}
              onAddRepo={() => { setView("pipeline"); }}
              onRefreshRepos={() => void loadRepos()}
              onUseTemplate={(template) => void useTemplate(template)}
              onCustomInit={() => {
                const name = window.prompt("新配置名称（不依赖模板）", "my-service");
                if (name?.trim()) void run(buildCustomInitArgs(name.trim()));
              }}
              onBuild={(custom) => { void run(buildStartArgs("custom", custom, engine)); }}
              onStart={(image) => { void run(buildStartArgs("image", image, engine)); }}
              onInspect={(data) => setInspected({ label: data.label, subtitle: data.subtitle, path: data.path })}
            />
            {inspected && (
              <section className="panel canvas-inspect">
                <div className="panel-heading">
                  <div><p className="eyebrow">NODE</p><h2>{inspected.label}</h2></div>
                  <button className="small" onClick={() => setInspected(null)}>关闭</button>
                </div>
                <p>{inspected.subtitle}</p>
                {inspected.path && <code>{inspected.path}</code>}
              </section>
            )}
          </>
        ) : view === "pipeline" ? (
          <>
            <PipelineView
              repos={repos}
              activeRepo={repos.find((item) => item.id === activeRepoId) ?? null}
              templates={repoTemplates}
              snapshot={project}
              drift={drift}
              busy={busy}
              onSelectRepo={setActiveRepoId}
              onAddRepo={(repository, branch, path) => void addRepo(repository, branch, path)}
              onRefreshRepos={() => void loadRepos()}
              onSyncRepo={(id) => void run(buildRepoPullArgs(id))}
              onUseTemplate={(template) => void useTemplate(template)}
              onCustomInit={() => {
                const name = window.prompt("新配置名称（不依赖模板）", "my-service");
                if (name?.trim()) void run(buildCustomInitArgs(name.trim()));
              }}
              onEditFile={(id, template, file) => void readTemplateFile(id, template, file)}
              onCommitTemplate={(id, template, message, push) => void commitTemplate(id, template, message, push)}
              onBuild={(custom) => { void run(buildStartArgs("custom", custom, engine)); }}
              onStart={(image) => { void run(buildStartArgs("image", image, engine)); }}
              onShowDiff={(image) => void run(["templates", "drift", "--project", project?.root ?? "", "--json"])}
              onOpenProject={() => void chooseProject()}
            />
            {repoEditor && (
              <section className="panel repo-editor">
                <div className="panel-heading">
                  <div><p className="eyebrow">TEMPLATE FILE</p><h2>{repoEditor.template}/{repoEditor.file}</h2></div>
                  <button className="small" onClick={() => setRepoEditor(null)}>关闭</button>
                </div>
                <textarea readOnly value={repoEditor.content} spellCheck={false} />
                <p className="muted">
                  {canEditRepo(repos.find((item) => item.id === repoEditor.id) ?? null)
                    ? "自有仓库：在管道中填写提交信息并执行 git commit / push。"
                    : "官方模板只读；请用「使用」复制到项目 Custom 后再编辑。"}
                </p>
                <button className="secondary small" disabled={busy}
                  onClick={() => { void saveRepoFile(); }}>说明</button>
              </section>
            )}
          </>
        ) : !project ? (
          <div className="empty-state">
            <h2>从一个项目开始管理容器环境</h2>
            <p>Deck 把容器配置（Dockerfile / Compose / .env）放进 git 仓库管理，按模板 → 自定义 → 构建快照三层组织，可复现、可迁移、不锁死在具体项目。</p>
            <p className="muted">选择项目根目录（含 .git 的那一层，例如 path/to/demo 而不是它的 README.md）。首次打开会自动引导从官方模板仓库初始化。</p>
            <button className="primary" onClick={() => void chooseProject()}>打开项目</button>
          </div>
        ) : (
          <div className="workbench">
            <TemplateSourcePanel
              source={project.templateSource}
              repoInput={repoInput}
              branchInput={branchInput}
              busy={busy}
              sourceBusy={sourceBusy}
              onRepoInput={setRepoInput}
              onBranchInput={setBranchInput}
              onSync={syncTemplates}
              onConfig={() => void run(buildTemplatesConfigArgs())}
              onSwitch={() => void switchRepository()}
            />

            <ValueStrip points={deckValuePoints(project)} />

            <div className="workbench-intro">
              <div><strong>{project.root}</strong><p>按「运行实例 → 可编辑配置 → 上游模板」的顺序查看。点击条目展开文件与操作。</p></div>
              <div className="intro-actions">
                <button className="secondary" disabled={busy} onClick={() => void run(buildPsArgs(engine))}>查询容器状态</button>
              </div>
            </div>
            <div className="cli-row">
              <label>Deck CLI 路径
                <input value={cliPath} onChange={(event) => setCliPath(event.target.value)} placeholder="自动检测或手动指定" />
              </label>
              <button className="secondary" onClick={() => void loadDeck(cliPath)}>检测</button>
              <button className="secondary" onClick={() => void saveSettings({ cliPath })}>保存</button>
            </div>

            <LayerSection
              eyebrow="RUNTIME · 只读快照"
              title="运行实例 Images"
              description="每次构建生成一份配置快照，与镜像/容器一一对应。此处只读，避免快照与真实运行环境脱节。"
              count={project.images.length}
            >
              {project.images.length === 0 ? <p className="muted">尚无构建快照。运行 deck start 生成。</p> : project.images.map((image) => {
                const upstream = resolveUpstream(image, project.custom);
                const id = `images:${image.name}`;
                return (
                  <ResourceCard key={id} resource={image} expanded={expandedId === id} onToggle={() => toggleResource(id)}>
                    <div className="lineage">
                      <span className="lineage-label">上游</span>
                      {upstream.customName ? (
                        <span className={upstream.resolved ? "lineage-value" : "lineage-value missing"}>
                          {upstream.customName}{upstream.resolved ? "（当前项目可编辑配置）" : "（该配置不在当前项目）"}
                        </span>
                      ) : <span className="lineage-value missing">元数据未记录来源</span>}
                    </div>
                    <div className="detail-grid">
                      <div>
                        <p className="detail-title">配置快照（只读）</p>
                        <FileList files={image.files} selected={selection?.name === image.name ? selection.file : null} onSelect={(file) => void selectFile({ layer: "images", name: image.name, file })} />
                      </div>
                      <div>
                        <p className="detail-title">操作</p>
                        <div className="action-row">
                          <button className="primary" disabled={busy} onClick={() => start(image)}>启动</button>
                          <button disabled={busy} onClick={() => void run(buildLifecycleArgs("stop", image.name, engine))}>停止</button>
                          <button disabled={busy} onClick={() => void run(buildLifecycleArgs("restart", image.name, engine))}>重启</button>
                          <button disabled={busy} onClick={() => void run(buildLifecycleArgs("logs", image.name, engine))}>日志</button>
                          <button disabled={busy} onClick={() => shell(image)}>Shell</button>
                          <button disabled={busy} onClick={() => void run(buildImagesInfoArgs(image.name))}>详情</button>
                        </div>
                        <p className="hint">实时容器状态由 <code>deck ps</code> 给出，上方「查询容器状态」可查看。</p>
                      </div>
                    </div>
                    {selection?.layer === "images" && selection.name === image.name && (
                      <FileEditor value={fileContent} dirty={false} readOnly onChange={() => {}} onSave={() => {}} />
                    )}
                  </ResourceCard>
                );
              })}
            </LayerSection>

            <LayerSection
              eyebrow="EDITABLE · 用户配置"
              title="可编辑配置 Custom"
              description="你的配置在此编辑并保存，再由项目 git 提交、推送。发布为模板时选择标签与覆盖方式。"
              count={project.custom.length}
            >
              {project.custom.length === 0 ? <p className="muted">尚无自定义配置。可从下方模板派生。</p> : project.custom.map((item) => {
                const id = `custom:${item.name}`;
                return (
                  <ResourceCard key={id} resource={item} expanded={expandedId === id} onToggle={() => toggleResource(id)}>
                    <div className="detail-grid">
                      <div>
                        <p className="detail-title">配置文件</p>
                        <FileList files={item.files} selected={selection?.name === item.name ? selection.file : null} onSelect={(file) => void selectFile({ layer: "custom", name: item.name, file })} />
                      </div>
                      <div>
                        <p className="detail-title">操作</p>
                        <div className="action-row">
                          <button className="primary" disabled={busy} onClick={() => start(item)}>构建启动</button>
                          <button disabled={busy} onClick={() => void run(buildCustomEditArgs(item.name))}>查看路径</button>
                          <button className="danger" disabled={busy} onClick={() => void cleanCustom(item)}>删除</button>
                        </div>
                      </div>
                    </div>
                    {selection?.layer === "custom" && selection.name === item.name && (
                      <FileEditor
                        value={fileContent}
                        dirty={fileDirty}
                        readOnly={false}
                        onChange={(value) => { setFileContent(value); setFileDirty(true); }}
                        onSave={() => void saveFile()}
                      />
                    )}
                    {expandedId === id && (
                      <VersionPanel
                        changes={changes}
                        message={commitMessage}
                        busy={busy}
                        onMessageChange={setCommitMessage}
                        onRefresh={() => void loadChanges(item.name)}
                        onCommit={() => void commitChanges(item.name)}
                        onPush={() => void pushChanges()}
                      />
                    )}
                  </ResourceCard>
                );
              })}
            </LayerSection>

            {expandedId?.startsWith("custom:") && (
              <PublishPanel customName={expandedId.slice("custom:".length)} onHint={setHint} />
            )}

            <LayerSection
              eyebrow="UPSTREAM · 远程模板"
              title="上游模板 Templates"
              description="模板由远程仓库同步，每次 start 覆盖，不能直接编辑。派生到 Custom 后再修改。"
              count={project.templates.length}
            >
              <div className="template-toolbar">
                <input value={createName} onChange={(event) => setCreateName(event.target.value)} placeholder="新配置名称，例如 my-node" />
                <span className="hint">选择模板后点击「派生到 Custom」</span>
              </div>
              {project.templates.length === 0 ? <p className="muted">未找到模板。可在终端运行 deck templates update。</p> : project.templates.map((item) => {
                const id = `templates:${item.name}`;
                return (
                  <ResourceCard key={id} resource={item} expanded={expandedId === id} onToggle={() => toggleResource(id)} extraBadges={tagsOf(item)}>
                    <div className="detail-grid">
                      <div>
                        <p className="detail-title">模板文件（只读）</p>
                        <FileList files={item.files} selected={selection?.name === item.name ? selection.file : null} onSelect={(file) => void selectFile({ layer: "templates", name: item.name, file })} />
                      </div>
                      <div>
                        <p className="detail-title">操作</p>
                        <div className="action-row">
                          <button className="primary" disabled={busy || !createName.trim()} onClick={() => createCustom(item.name)}>派生到 Custom</button>
                          <button disabled={busy} onClick={() => void run(["templates", "update"])}>更新模板</button>
                          <button disabled={busy} onClick={() => setHint(buildTemplateOverrideHint(item.name))}>如何在终端使用</button>
                        </div>
                      </div>
                    </div>
                    {selection?.layer === "templates" && selection.name === item.name && (
                      <FileEditor value={fileContent} dirty={false} readOnly onChange={() => {}} onSave={() => {}} />
                    )}
                  </ResourceCard>
                );
              })}
            </LayerSection>

            {hint && <TerminalHint command={hint} onSend={sendHint} />}

            <section className="panel output-panel">
              <div className="panel-heading">
                <div><p className="eyebrow">OPERATIONS</p><h2>命令输出</h2></div>
                {busy && operationRef.current && <button className="secondary" onClick={() => operationRef.current && void invoke("cancel_operation", { operationId: operationRef.current })}>取消</button>}
              </div>
              <pre className="output" ref={outputRef}>{lines.length ? lines.map((line, index) => <span key={index} className={line.stream}>{line.text}{"\n"}</span>) : "命令输出与退出码显示在这里。"}</pre>
            </section>
          </div>
        )}
      </section>

      {terminalOpen && project && <section className="terminal-drawer">
        <div className="terminal-toolbar">
          <strong>终端</strong>
          <div className="terminal-tabs">{tabs.map((tab) => <button key={tab.id} className={tab.id === activeTab?.id ? "active" : ""} onClick={() => setActiveTabId(tab.id)}>{tab.label}</button>)}</div>
          <button onClick={() => addTerminal()}>+</button>
          {activeTab && <button onClick={() => closeTerminal(activeTab.id)}>关闭标签</button>}
          <button onClick={() => setTerminalOpen(false)}>隐藏</button>
        </div>
        {activeTab && <TerminalPanel key={activeTab.id} cwd={activeTab.cwd} command={activeTab.command} onReady={(writer) => terminalWriters.current.set(activeTab.id, writer)} />}
      </section>}
    </main>
  );
}
