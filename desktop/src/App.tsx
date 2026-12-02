import { useCallback, useEffect, useRef, useState } from "react";
import { Channel, invoke } from "@tauri-apps/api/core";
import { confirm, open } from "@tauri-apps/plugin-dialog";
import TerminalPanel from "./TerminalPanel";
import {
  buildLifecycleArgs, buildStartArgs, buildCustomCleanArgs,
  buildRepoListArgs, buildRepoAddArgs, buildRepoTemplatesArgs, buildRepoReadArgs,
  buildRepoCommitArgs, buildRepoPullArgs, buildCustomInitArgs, buildDriftArgs,
  buildTemplateUseArgs, buildCustomLineageArgs,
} from "./commands";
import { OFFICIAL_TEMPLATE_REPOSITORY, type Snapshot } from "./domain";
import CanvasView from "./CanvasView";
import NodeInspector, { type InspectTarget } from "./NodeInspector";
import { parseLineage, type LineageReport } from "./lineage";
import { parseDrift, parseRepoList, parseRepoTemplates, type Repo, type RepoTemplate, type ProjectDrift } from "./repository";

type DeckInfo = { path: string; version: string };
type Settings = { cliPath?: string | null; engine?: string | null; projects?: string[]; activeProject?: string | null };
type OutputLine = { id: string; stream: "stdout" | "stderr" | "system"; text: string };
type OperationMessage =
  | { kind: "stdout"; operationId: string; line: string }
  | { kind: "stderr"; operationId: string; line: string }
  | { kind: "exit"; operationId: string; code: number };
type TerminalTab = { id: string; label: string; cwd: string; command: string | null };

/** Deck Desktop 只有一个主视图：血缘画布。节点详情由 NodeInspector 承载。 */
export default function App() {
  const [deck, setDeck] = useState<DeckInfo | null>(null);
  const [deckError, setDeckError] = useState<string | null>(null);
  const [cliPath, setCliPath] = useState("");
  const [project, setProject] = useState<Snapshot | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [projectPaths, setProjectPaths] = useState<string[]>([]);
  const [engine, setEngine] = useState("podman");
  const [lines, setLines] = useState<OutputLine[]>([]);
  const [busy, setBusy] = useState(false);
  const [terminalOpen, setTerminalOpen] = useState(true);
  const [tabs, setTabs] = useState<TerminalTab[]>([]);
  const [activeTabId, setActiveTabId] = useState<string | null>(null);
  const [repos, setRepos] = useState<Repo[]>([]);
  const [activeRepoId, setActiveRepoId] = useState<string | null>(null);
  const [repoTemplates, setRepoTemplates] = useState<RepoTemplate[]>([]);
  const [drift, setDrift] = useState<ProjectDrift | null>(null);
  const [lineage, setLineage] = useState<LineageReport | null>(null);
  const [inspect, setInspect] = useState<InspectTarget | null>(null);
  const [file, setFile] = useState<{ name: string; content: string; editable: boolean } | null>(null);
  const [fileDirty, setFileDirty] = useState(false);
  const [commitMessage, setCommitMessage] = useState("");
  const [changes, setChanges] = useState<string[]>([]);
  const [showSettings, setShowSettings] = useState(false);
  const [showAddRepo, setShowAddRepo] = useState(false);
  const [newRepoUrl, setNewRepoUrl] = useState("");
  const [newRepoBranch, setNewRepoBranch] = useState("main");
  const [newRepoPath, setNewRepoPath] = useState("");
  const operationRef = useRef<string | null>(null);
  const terminalWriters = useRef(new Map<string, (command: string) => void>());
  const outputRef = useRef<HTMLPreElement>(null);
  const deckRef = useRef<DeckInfo | null>(null);

  const loadDeck = useCallback(async (path?: string) => {
    try {
      const info = await invoke<DeckInfo>("deck_info", { explicitPath: path || null });
      setDeck(info);
      deckRef.current = info;
      setCliPath(info.path);
      setDeckError(null);
      return true;
    } catch (e) {
      setDeck(null);
      deckRef.current = null;
      setDeckError(String(e));
      return false;
    }
  }, []);

  useEffect(() => {
    void invoke<Settings>("load_settings").then(async (s) => {
      if (s.engine) setEngine(s.engine);
      if (s.cliPath) setCliPath(s.cliPath);
      if (s.projects) setProjectPaths(s.projects);
      const ok = await loadDeck(s.cliPath ?? undefined);
      if (ok && s.activeProject) await loadProject(s.activeProject);
    });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [loadDeck]);

  useEffect(() => { outputRef.current?.scrollTo({ top: outputRef.current.scrollHeight }); }, [lines]);

  const saveSettings = async (patch: Partial<Settings> = {}) => {
    const settings: Settings = {
      engine: patch.engine ?? engine,
      cliPath: patch.cliPath ?? cliPath,
      projects: patch.projects ?? projectPaths,
      activeProject: patch.activeProject ?? project?.root ?? null,
    };
    await invoke("save_settings", { settings });
  };

  const callJson = async (args: string[]): Promise<string> => {
    const current = deckRef.current;
    if (!current) throw new Error("未找到 Deck CLI");
    return invoke<string>("run_deck_json", {
      cliPath: current.path, args, cwd: project?.root ?? current.path.replace(/[^\\/]+$/, ""),
    });
  };

  const loadRepos = async () => {
    try {
      const items = parseRepoList(await callJson(buildRepoListArgs()));
      setRepos(items);
      if (items.length && !items.some((item) => item.id === activeRepoId)) setActiveRepoId(items[0].id);
      setError(null);
    } catch (e) { setError(`读取仓库失败: ${String(e)}`); }
  };

  useEffect(() => { if (deck) void loadRepos(); }, [deck]); // eslint-disable-line react-hooks/exhaustive-deps

  useEffect(() => {
    if (!activeRepoId) { setRepoTemplates([]); return; }
    void callJson(buildRepoTemplatesArgs(activeRepoId))
      .then((text) => setRepoTemplates(parseRepoTemplates(text)))
      .catch((e) => setError(`读取模板失败: ${String(e)}`));
  }, [activeRepoId]); // eslint-disable-line react-hooks/exhaustive-deps

  const loadProjectData = useCallback(async (snapshot: Snapshot) => {
    setProject(snapshot);
    const root = snapshot.root;
    void callJson(buildDriftArgs(root))
      .then((text) => setDrift(parseDrift(text)))
      .catch((e) => setError(`漂移检测失败: ${String(e)}`));
    void callJson(buildCustomLineageArgs(root))
      .then((text) => setLineage(parseLineage(text)))
      .catch((e) => setError(`读取血缘失败: ${String(e)}`));
  }, []); // eslint-disable-line react-hooks/exhaustive-deps

  useEffect(() => {
    if (!project) { setDrift(null); setLineage(null); }
  }, [project]);

  const rememberProject = async (path: string) => {
    const next = Array.from(new Set([...projectPaths, path]));
    setProjectPaths(next);
    await saveSettings({ projects: next, activeProject: path });
  };

  const addTerminal = (label = "Shell", command: string | null = null) => {
    if (!project) return;
    const id = crypto.randomUUID();
    setTabs((current) => [...current, { id, label, cwd: project.root, command }]);
    setActiveTabId(id);
    setTerminalOpen(true);
  };

  const loadProject = async (path: string) => {
    try {
      const info = await invoke<{ hasVcs: boolean; vcsRoot: string | null; hasDeck: boolean }>("inspect_project_root", { path });
      if (!info.hasVcs) {
        const message = info.vcsRoot
          ? `当前目录未检测到版本控制，但上级 ${info.vcsRoot} 是版本控制根目录。仍将当前目录当作项目根目录吗？`
          : "Deck 只应在项目根目录打开（通常含 .git）。当前目录未检测到版本控制，确定这是项目根目录吗？";
        if (!await confirm(message, { kind: "warning", okLabel: "确定", cancelLabel: "取消" })) return;
      }
      setError(null);
      setInspect(null);
      setFile(null);

      if (info.hasDeck) {
        await loadProjectData(await invoke<Snapshot>("scan_project", { root: path }));
        setNotice(null);
        await rememberProject(path);
        const id = crypto.randomUUID();
        setTabs([{ id, label: "Shell", cwd: path, command: null }]);
        setActiveTabId(id);
        return;
      }

      const ok = await confirm(
        "当前目录尚无 .deck 配置。Deck 将从官方模板仓库自动拉取模板并引导初始化（等价于 deck start）。完成后点“刷新”。现在继续吗？",
        { kind: "info", okLabel: "确定", cancelLabel: "取消" },
      );
      if (!ok) return;
      await loadProjectData({
        root: path, templates: [], custom: [], images: [], customTracked: false, hasVcs: info.hasVcs,
        templateSource: {
          repository: OFFICIAL_TEMPLATE_REPOSITORY, branch: "main", cacheTtl: "24h", autoUpdate: true,
          official: true, configured: false, custom: false,
        },
      });
      setNotice("请在下方终端完成 deck start 的提示，然后点击“刷新”。");
      await rememberProject(path);
      const id = crypto.randomUUID();
      setTabs([{ id, label: "deck start", cwd: path, command: `${quote(deck?.path ?? "deck")} start\r` }]);
      setActiveTabId(id);
      setTerminalOpen(true);
    } catch (e) { setError(String(e)); }
  };

  const quote = (value: string) => `'${value.replace(/'/g, "'\\''")}'`;

  const chooseProject = async () => {
    try {
      const selected = await open({ directory: true, multiple: false });
      if (typeof selected === "string") await loadProject(selected);
    } catch (e) { setError(String(e)); }
  };

  const refresh = async () => {
    if (!project) return;
    await loadProjectData(await invoke<Snapshot>("scan_project", { root: project.root }));
    await loadRepos();
  };

  const run = async (args: string[]) => {
    if (!deck || !project || busy) return;
    setBusy(true);
    setLines([{ id: "current", stream: "system", text: `deck ${args.join(" ")}` }]);
    let exited = false;
    const channel = new Channel<OperationMessage>((message) => {
      if (message.kind === "exit") {
        exited = true;
        setLines((current) => [...current, { id: message.operationId, stream: "system", text: `exit ${message.code}` }]);
        operationRef.current = null;
        setBusy(false);
        void refresh();
        return;
      }
      setLines((current) => [...current, { id: message.operationId, stream: message.kind, text: message.line }]);
    });
    try {
      const id = await invoke<string>("run_deck", { cliPath: deck.path, args, cwd: project.root, engine, channel });
      if (!exited) operationRef.current = id;
      setLines((current) => current.map((line) => line.id === "current" ? { ...line, id } : line));
    } catch (e) {
      setLines((current) => [...current, { id: "current", stream: "stderr", text: String(e) }]);
      operationRef.current = null;
      setBusy(false);
    }
  };

  const addRepo = async (repository: string, branch: string, path: string) => {
    setBusy(true);
    try {
      const result = JSON.parse(await callJson(buildRepoAddArgs(repository, branch, path)));
      if (!result.success) { setError(`添加仓库失败: ${(result.logs ?? []).join(" ")}`); return; }
      setNotice("仓库已添加。点击节点可查看与拉取模板。");
      await loadRepos();
      if (result.repository?.id) setActiveRepoId(result.repository.id);
    } catch (e) { setError(`添加仓库失败: ${String(e)}`); }
    finally { setBusy(false); }
  };

  const openFile = async (name: string, editable: boolean) => {
    if (!inspect || !project) return;
    try {
      let content: string;
      if (inspect.kind === "template") {
        const text = await callJson(buildRepoReadArgs(activeRepoId ?? "", inspect.template.name, name));
        content = JSON.parse(text).content ?? "";
      } else if (inspect.kind === "custom") {
        content = await invoke<string>("read_config_file", {
          root: project.root, layer: "custom", name: inspect.custom.name, file: name,
        });
      } else if (inspect.kind === "image") {
        content = await invoke<string>("read_config_file", {
          root: project.root, layer: "images", name: inspect.image.name, file: name,
        });
      } else return;
      setFile({ name, content, editable });
      setFileDirty(false);
    } catch (e) { setError(`读取文件失败: ${String(e)}`); }
  };

  const saveFile = async () => {
    if (!project || !inspect || !file || !file.editable) return;
    if (inspect.kind !== "custom") return;
    try {
      await invoke("write_config_file", {
        root: project.root, layer: "custom", name: inspect.custom.name, file: file.name, content: file.content,
      });
      setFileDirty(false);
      await refresh();
      setNotice("已保存到项目 .deck/custom。请填写提交信息并提交到项目 git。");
    } catch (e) { setError(String(e)); }
  };

  const derive = (customName: string) => {
    if (!project) { setNotice("请先打开一个项目。"); return; }
    if (inspect?.kind !== "template") return;
    void run(buildTemplateUseArgs(customName, inspect.template.name));
  };

  const build = (customName: string) => { void run(buildStartArgs("custom", customName, engine)); };
  const start = (imageName: string) => { void run(buildStartArgs("image", imageName, engine)); };

  const commitTemplate = (id: string, template: string, message: string, push: boolean) => {
    void callJson(buildRepoCommitArgs(id, template, message, push))
      .then((text) => {
        const result = JSON.parse(text);
        setNotice((result.logs ?? []).join(" ") || (result.success ? "提交完成。" : "提交失败。"));
      })
      .catch((e) => setError(`提交失败: ${String(e)}`));
  };

  const pullRepo = (id: string) => { void run(buildRepoPullArgs(id)); };

  const gitRefresh = async (name: string) => {
    if (!project) return;
    try { setChanges(await invoke<string[]>("git_custom_status", { root: project.root, name })); }
    catch (e) { setError(String(e)); }
  };

  const gitCommit = async (name: string, message: string) => {
    if (!project) return;
    try {
      await invoke("git_custom_commit", { root: project.root, name, message });
      setCommitMessage("");
      await gitRefresh(name);
      setNotice("已提交到项目 git。可在节点详情中推送。");
    } catch (e) { setError(String(e)); }
  };

  const gitPush = async () => {
    if (!project) return;
    try {
      const output = await invoke<string>("git_push", { root: project.root });
      setNotice(output ? `推送完成：${output}` : "推送完成。");
    } catch (e) { setError(String(e)); }
  };

  const deleteCustom = async (name: string) => {
    if (!await confirm(`删除自定义配置 ${name}？此操作不可撤销。`, { kind: "warning", okLabel: "确定", cancelLabel: "取消" })) return;
    await run(buildCustomCleanArgs(name));
    setInspect(null);
    setFile(null);
  };

  const lifecycle = (action: "stop" | "restart" | "logs", name: string) => { void run(buildLifecycleArgs(action, name, engine)); };
  const shell = (name: string) => addTerminal(name, `deck shell ${name} --engine ${engine}\r`);

  const activeTab = tabs.find((tab) => tab.id === activeTabId) ?? tabs.at(-1);

  return (
    <main className="app-shell">
      <aside className="sidebar">
        <div className="brand"><span className="brand-mark">D</span><div><strong>Deck</strong><small>Desktop</small></div></div>
        <nav>
          <button className="nav-item active" onClick={() => { setInspect(null); setFile(null); }}>血缘画布</button>
          <button className="nav-item" onClick={() => setTerminalOpen(true)}>终端</button>
          <button className="nav-item" onClick={() => void run(["doctor", "--engine", engine])}>诊断</button>
          <button className="nav-item" onClick={() => setShowSettings((v) => !v)}>设置</button>
        </nav>
        <div className="project-list">
          <p className="eyebrow">项目</p>
          {projectPaths.map((path) => (
            <button key={path} className={project?.root === path ? "project-item active" : "project-item"}
              title={path} onClick={() => void loadProject(path)}>
              {path.split(/[\\/]/).filter(Boolean).at(-1) ?? path}
            </button>
          ))}
          <button className="project-add" onClick={() => void chooseProject()}>+ 打开项目</button>
        </div>
        {showSettings && (
          <div className="sidebar-settings">
            <label>引擎
              <select value={engine} onChange={(e) => { const next = e.target.value; setEngine(next); void saveSettings({ engine: next }); }}>
                <option value="podman">Podman</option><option value="docker">Docker</option><option value="kiri">Kiri</option>
              </select>
            </label>
            <label>Deck CLI
              <input value={cliPath} onChange={(e) => setCliPath(e.target.value)} placeholder="自动检测" />
            </label>
            <button className="small" onClick={() => void loadDeck(cliPath)}>检测</button>
            <button className="small" onClick={() => void saveSettings({ cliPath })}>保存</button>
          </div>
        )}
        <div className="sidebar-foot">{deck ? <span className="status-dot" /> : <span className="status-dot bad" />}{deck?.version ?? "未找到 Deck CLI"}</div>
      </aside>

      <section className="workspace">
        <header className="topbar">
          <div><p className="eyebrow">PROJECT</p><h1>{project ? project.root.split(/[\\/]/).pop() : "选择项目"}</h1></div>
          <div className="topbar-actions">
            <button className="secondary" onClick={() => void refresh()} disabled={!project}>刷新</button>
            <button className="primary" onClick={() => void chooseProject()}>打开项目</button>
          </div>
        </header>

        {deckError && <div className="error-banner">{deckError}<button onClick={() => void loadDeck(cliPath)}>重试</button></div>}
        {error && <div className="error-banner">{error}<button onClick={() => setError(null)}>关闭</button></div>}
        {notice && <div className="notice-banner">{notice}<button onClick={() => setNotice(null)}>关闭</button></div>}

        <CanvasView
          repos={repos}
          activeRepo={repos.find((item) => item.id === activeRepoId) ?? null}
          templates={repoTemplates}
          snapshot={project}
          lineage={lineage}
          drift={drift}
          busy={busy}
          onSelectRepo={setActiveRepoId}
          onAddRepo={() => setShowAddRepo(true)}
          onRefreshRepos={() => void loadRepos()}
          onUseTemplate={(template) => {
            if (!project) { setNotice("请先打开一个项目。"); return; }
            const name = window.prompt("自定义名称（默认沿用模板名）", template);
            if (name?.trim()) void run(buildTemplateUseArgs(name.trim(), template));
          }}
          onCustomInit={() => {
            const name = window.prompt("新配置名称（不依赖模板）", "my-service");
            if (name?.trim()) void run(buildCustomInitArgs(name.trim()));
          }}
          onBuild={build}
          onStart={start}
          onInspect={(target) => { setInspect(target); setFile(null); setFileDirty(false); }}
        />

        {showAddRepo && (
          <div className="modal-backdrop" onClick={() => setShowAddRepo(false)}>
            <section className="modal" onClick={(event) => event.stopPropagation()}>
              <div className="panel-heading">
                <div><p className="eyebrow">TEMPLATE REPOSITORY</p><h2>添加模板仓库</h2></div>
                <button className="small" onClick={() => setShowAddRepo(false)}>关闭</button>
              </div>
              <p className="muted">官方仓库只读可浏览；填入自有仓库即可编辑模板并 git 提交。模板目录结构：templates/&lt;名称&gt;/&#123;Dockerfile, compose.yaml, .env&#125;</p>
              <label>仓库地址
                <input value={newRepoUrl} onChange={(e) => setNewRepoUrl(e.target.value)} placeholder="https://gitee.com/your-team/env.git" />
              </label>
              <label>分支
                <input value={newRepoBranch} onChange={(e) => setNewRepoBranch(e.target.value)} />
              </label>
              <label>本地目录（可选，留空用 ~/.deck/repos）
                <input value={newRepoPath} onChange={(e) => setNewRepoPath(e.target.value)} />
              </label>
              <button className="primary" disabled={busy || !newRepoUrl.trim()}
                onClick={() => { void addRepo(newRepoUrl.trim(), newRepoBranch.trim() || "main", newRepoPath.trim()); setShowAddRepo(false); }}>
                添加并克隆
              </button>
            </section>
          </div>
        )}

        {inspect && (
          <NodeInspector
            target={inspect} drift={drift} file={file} fileDirty={fileDirty} busy={busy}
            commitMessage={commitMessage} changes={changes}
            onClose={() => { setInspect(null); setFile(null); }}
            onSelectFile={(name) => void openFile(name, inspect.kind === "custom")}
            onFileChange={(value) => { setFile((current) => current ? { ...current, content: value } : current); setFileDirty(true); }}
            onSaveFile={() => void saveFile()}
            onDerive={derive}
            onBuild={build}
            onStart={start}
            onLifecycle={lifecycle}
            onShell={shell}
            onPull={pullRepo}
            onCommitTemplate={commitTemplate}
            onGitRefresh={(name) => void gitRefresh(name)}
            onGitCommit={(name, message) => void gitCommit(name, message)}
            onGitPush={() => void gitPush()}
            onCommitMessage={setCommitMessage}
            onRebuild={build}
            onDeleteCustom={(name) => void deleteCustom(name)}
          />
        )}

        {lines.length > 0 && (
          <section className="panel output-panel">
            <div className="panel-heading">
              <div><p className="eyebrow">OPERATIONS</p><h2>命令输出</h2></div>
              {busy && operationRef.current && (
                <button className="secondary" onClick={() => void invoke("cancel_operation", { operationId: operationRef.current })}>取消</button>
              )}
            </div>
            <pre className="output" ref={outputRef}>{lines.map((line, i) => <span key={i} className={line.stream}>{line.text}{"\n"}</span>)}</pre>
          </section>
        )}
      </section>

      {terminalOpen && project && (
        <section className="terminal-drawer">
          <div className="terminal-toolbar">
            <strong>终端</strong>
            <div className="terminal-tabs">
              {tabs.map((tab) => (
                <button key={tab.id} className={tab.id === activeTab?.id ? "active" : ""} onClick={() => setActiveTabId(tab.id)}>{tab.label}</button>
              ))}
            </div>
            <button onClick={() => addTerminal()}>+</button>
            {activeTab && <button onClick={() => {
              setTabs((current) => current.filter((tab) => tab.id !== activeTab.id));
              terminalWriters.current.delete(activeTab.id);
            }}>关闭标签</button>}
            <button onClick={() => setTerminalOpen(false)}>隐藏</button>
          </div>
          {activeTab && <TerminalPanel key={activeTab.id} cwd={activeTab.cwd} command={activeTab.command}
            onReady={(writer) => terminalWriters.current.set(activeTab.id, writer)} />}
        </section>
      )}
    </main>
  );
}
