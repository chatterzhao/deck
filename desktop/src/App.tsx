import { useCallback, useEffect, useRef, useState } from "react";
import { Channel, invoke } from "@tauri-apps/api/core";
import { confirm, open } from "@tauri-apps/plugin-dialog";
import TerminalPanel from "./TerminalPanel";
import { FileEditor, FileList, LayerSection, ResourceCard, TerminalHint } from "./components";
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
  resolveUpstream,
  type Layer,
  type Resource,
  type Snapshot,
} from "./domain";

type DeckInfo = { path: string; version: string };
type DesktopSettings = { cliPath?: string | null; engine?: string | null };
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
  const [projectPathInput, setProjectPathInput] = useState("");
  const [projectError, setProjectError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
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
      void loadDeck(settings.cliPath ?? undefined);
    });
  }, [loadDeck]);

  useEffect(() => {
    outputRef.current?.scrollTo({ top: outputRef.current.scrollHeight });
  }, [lines]);

  const saveSettings = async (nextEngine = engine, nextCliPath = cliPath) => {
    await invoke("save_settings", { settings: { engine: nextEngine, cliPath: nextCliPath } });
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
        if (!await confirm(message, { kind: "warning" })) return;
      }

      setProjectPathInput(path);
      setProjectError(null);
      setExpandedId(null);
      setSelection(null);
      setHint(null);

      if (rootInfo.hasDeck) {
        const snapshot = await invoke<Snapshot>("scan_project", { root: path });
        setProject(snapshot);
        setNotice(null);
        const id = crypto.randomUUID();
        setTabs([{ id, label: "Shell", cwd: path, command: null }]);
        setActiveTabId(id);
        return;
      }

      const shouldStart = await confirm(
        "当前根目录尚无 .deck 配置。将自动打开终端并执行 deck start，按交互提示完成初始化；完成后点击“刷新”加载配置。现在继续吗？",
        { kind: "info" },
      );
      if (!shouldStart) return;

      setProject({ root: path, templates: [], custom: [], images: [] });
      setNotice("尚未检测到 .deck 配置：请在终端完成 deck start 后点击“刷新”。");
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
    setProject(await invoke<Snapshot>("scan_project", { root: project.root }));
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
    if (await confirm(`删除镜像快照 ${resource.name}？此操作不可撤销。`, { kind: "warning" })) {
      void run(buildImageCleanArgs(resource.name, engine));
    }
  };

  const cleanCustom = async (resource: Resource) => {
    if (await confirm(`删除自定义配置 ${resource.name}？此操作不可撤销。`, { kind: "warning" })) {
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
          <button className="nav-item active">工作台</button>
          <button className="nav-item" onClick={() => setTerminalOpen(true)}>终端</button>
          <button className="nav-item" onClick={() => void run(["doctor", "--engine", engine])}>诊断</button>
        </nav>
        <div className="sidebar-foot">{deck ? <span className="status-dot" /> : <span className="status-dot bad" />}{deck?.version ?? "未找到 Deck CLI"}</div>
      </aside>

      <section className="workspace">
        <header className="topbar">
          <div><p className="eyebrow">PROJECT</p><h1>{project ? project.root.split(/[\\/]/).pop() : "选择项目"}</h1></div>
          <div className="topbar-actions">
            <select value={engine} onChange={(event) => { const next = event.target.value; setEngine(next); void saveSettings(next); }}>
              <option value="podman">Podman</option><option value="docker">Docker</option><option value="kiri">Kiri</option>
            </select>
            <button className="secondary" onClick={() => void refresh()} disabled={!project}>刷新</button>
            <button className="primary" onClick={() => void chooseProject()}>打开项目</button>
          </div>
        </header>

        {deckError && <div className="error-banner">{deckError}<button onClick={() => void loadDeck(cliPath)}>重试</button></div>}
        {projectError && <div className="error-banner">{projectError}<button onClick={() => setProjectError(null)}>关闭</button></div>}
        {notice && <div className="notice-banner">{notice}<button onClick={() => setNotice(null)}>关闭</button></div>}

        {!project ? (
          <div className="empty-state">
            <h2>打开一个已初始化 Deck 的项目</h2>
            <p>请打开项目根目录（通常含 .git）。若尚未初始化 Deck，桌面端会在终端中交互式执行 <code>deck start</code>。</p>
            <div className="project-form">
              <input value={projectPathInput} onChange={(event) => setProjectPathInput(event.target.value)} placeholder="项目目录绝对路径" />
              <button className="primary" disabled={!projectPathInput.trim()} onClick={() => void loadProject(projectPathInput.trim())}>加载</button>
            </div>
          </div>
        ) : (
          <div className="workbench">
            <div className="workbench-intro">
              <div><strong>{project.root}</strong><p>按「运行实例 → 可编辑配置 → 上游模板」的顺序查看。点击条目展开文件与操作。</p></div>
              <div className="intro-actions">
                <button className="secondary" disabled={busy} onClick={() => void run(buildPsArgs(engine))}>查询容器状态</button>
                <button className="secondary" onClick={() => void loadDeck(cliPath)}>检测 CLI</button>
              </div>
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
              description="你的配置在此编辑并保存。建议纳入 git 跟踪；Deck 未封装提交命令，保存后给出终端命令。"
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
                  </ResourceCard>
                );
              })}
            </LayerSection>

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
                  <ResourceCard key={id} resource={item} expanded={expandedId === id} onToggle={() => toggleResource(id)}>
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
