import { useCallback, useEffect, useRef, useState } from "react";
import { Channel, invoke } from "@tauri-apps/api/core";
import { confirm, open } from "@tauri-apps/plugin-dialog";
import TerminalPanel from "./TerminalPanel";
import { buildCustomCleanArgs, buildImageCleanArgs, buildLifecycleArgs, buildStartArgs } from "./commands";

type Resource = {
  name: string;
  path: string;
  kind: string;
  complete: boolean;
  containerName?: string;
};

type Snapshot = {
  root: string;
  config?: unknown;
  templates: Resource[];
  custom: Resource[];
  images: Resource[];
};

type DeckInfo = { path: string; version: string };
type DesktopSettings = { cliPath?: string | null; engine?: string | null };
type OutputLine = { id: string; stream: "stdout" | "stderr" | "system"; text: string };
type OperationMessage =
  | { kind: "stdout"; operationId: string; line: string }
  | { kind: "stderr"; operationId: string; line: string }
  | { kind: "exit"; operationId: string; code: number };
type TerminalTab = { id: string; label: string; cwd: string; command: string | null };

export default function App() {
  const [deck, setDeck] = useState<DeckInfo | null>(null);
  const [deckError, setDeckError] = useState<string | null>(null);
  const [cliPath, setCliPath] = useState("");
  const [project, setProject] = useState<Snapshot | null>(null);
  const [projectPathInput, setProjectPathInput] = useState("");
  const [projectError, setProjectError] = useState<string | null>(null);
  const [engine, setEngine] = useState("podman");
  const [lines, setLines] = useState<OutputLine[]>([]);
  const [busy, setBusy] = useState(false);
  const [terminalOpen, setTerminalOpen] = useState(true);
  const [tabs, setTabs] = useState<TerminalTab[]>([]);
  const [activeTabId, setActiveTabId] = useState<string | null>(null);
  const [mirror, setMirror] = useState("");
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
      const snapshot = await invoke<Snapshot>("scan_project", { root: path });
      setProject(snapshot);
      setProjectPathInput(path);
      setProjectError(null);
      const id = crypto.randomUUID();
      setTabs([{ id, label: "Shell", cwd: path, command: null }]);
      setActiveTabId(id);
    } catch (error) {
      setProjectError(String(error));
    }
  };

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

  const start = (resource: Resource) => {
    const kind = resource.kind === "image" ? "image" : resource.kind === "custom" ? "custom" : "template";
    void run(buildStartArgs(kind, resource.name, engine));
  };

  const shell = (resource: Resource) => addTerminal(resource.name, `deck shell ${resource.name} --engine ${engine}\r`);

  const cleanImage = async (resource: Resource) => {
    if (await confirm(`Delete ${resource.name}? This cannot be undone.`, { kind: "warning" })) {
      void run(buildImageCleanArgs(resource.name, engine));
    }
  };

  const cleanCustom = async (resource: Resource) => {
    if (await confirm(`Delete ${resource.name}? This cannot be undone.`, { kind: "warning" })) {
      void run(buildCustomCleanArgs(resource.name));
    }
  };

  const activeTab = tabs.find((tab) => tab.id === activeTabId) ?? tabs.at(-1);

  return (
    <main className="app-shell">
      <aside className="sidebar">
        <div className="brand"><span className="brand-mark">D</span><div><strong>Deck</strong><small>Desktop</small></div></div>
        <nav>
          <button className="nav-item active">Overview</button>
          <button className="nav-item" onClick={() => setTerminalOpen(true)}>Terminal</button>
          <button className="nav-item" onClick={() => void run(["doctor", "--engine", engine])}>Doctor</button>
        </nav>
        <div className="sidebar-foot">{deck ? <span className="status-dot" /> : <span className="status-dot bad" />}{deck?.version ?? "Deck CLI not found"}</div>
      </aside>

      <section className="workspace">
        <header className="topbar">
          <div><p className="eyebrow">PROJECT</p><h1>{project ? project.root.split(/[\\/]/).pop() : "Choose a project"}</h1></div>
          <div className="topbar-actions">
            <select value={engine} onChange={(event) => { const next = event.target.value; setEngine(next); void saveSettings(next); }}>
              <option value="podman">Podman</option><option value="docker">Docker</option><option value="kiri">Kiri</option>
            </select>
            <button className="secondary" onClick={() => void refresh()} disabled={!project}>Refresh</button>
            <button className="primary" onClick={() => void chooseProject()}>Open project</button>
          </div>
        </header>

        {deckError && <div className="error-banner">{deckError}<button onClick={() => void loadDeck(cliPath)}>Retry</button></div>}
        {projectError && <div className="error-banner">{projectError}<button onClick={() => setProjectError(null)}>Dismiss</button></div>}

        <div className="content-grid">
          <section className="panel overview">
            <div className="panel-heading"><div><p className="eyebrow">WORKSPACE</p><h2>Environment overview</h2></div><button className="secondary" onClick={() => void run(["doctor", "--engine", engine])} disabled={!project || busy}>Run doctor</button></div>
            <div className="stats">
              <Stat label="Images" value={project?.images.length ?? 0} />
              <Stat label="Custom" value={project?.custom.length ?? 0} />
              <Stat label="Templates" value={project?.templates.length ?? 0} />
            </div>
            <div className="project-path">{project?.root ?? "No project selected"}</div>
            <div className="project-form"><input value={projectPathInput} onChange={(event) => setProjectPathInput(event.target.value)} placeholder="Project folder path" /><button className="secondary" disabled={!projectPathInput.trim()} onClick={() => void loadProject(projectPathInput.trim())}>Load path</button></div>
          </section>

          <section className="panel settings">
            <div className="panel-heading"><div><p className="eyebrow">CLI</p><h2>Connection</h2></div></div>
            <label>Deck executable<input value={cliPath} onChange={(event) => setCliPath(event.target.value)} placeholder="Auto-detected deck path" /></label>
            <button className="secondary" onClick={async () => { if (await loadDeck(cliPath)) await saveSettings(engine, cliPath); }}>Test & save</button>
            {deck && <p className="muted">{deck.version}</p>}
          </section>
        </div>

        <section className="panel environments">
          <div className="panel-heading"><div><p className="eyebrow">RESOURCES</p><h2>Environments</h2></div></div>
          {!project ? <div className="empty">Open a project to load its Deck configuration.</div> : (
            <div className="resource-columns">
              <ResourceColumn title="Images" resources={project.images} onStart={start} onStop={(name) => void run(buildLifecycleArgs("stop", name, engine))} onRestart={(name) => void run(buildLifecycleArgs("restart", name, engine))} onLogs={(name) => void run(buildLifecycleArgs("logs", name, engine))} onShell={shell} onClean={cleanImage} busy={busy} />
              <ResourceColumn title="Custom" resources={project.custom} onStart={start} onClean={cleanCustom} busy={busy} />
              <ResourceColumn title="Templates" resources={project.templates} onStart={start} busy={busy} />
            </div>
          )}
          <div className="template-actions">
            <button className="secondary" disabled={!project || busy} onClick={() => void run(["templates", "update"])}>Update templates</button>
            <button className="secondary" disabled={!project || busy} onClick={() => void run(["templates", "sync"])}>Sync templates</button>
            <button className="danger" disabled={!project || busy} onClick={async () => { if (await confirm("Clear local template cache?", { kind: "warning" })) void run(["templates", "clean", "--yes"]); }}>Clean templates</button>
          </div>
        </section>

        <section className="panel registry-panel">
          <div className="panel-heading"><div><p className="eyebrow">NETWORK</p><h2>Registry mirror</h2></div><button className="secondary" disabled={!project || busy} onClick={() => void run(["registry", "status"])}>Status</button></div>
          <div className="registry-form"><input value={mirror} onChange={(event) => setMirror(event.target.value)} placeholder="docker.m.daocloud.io" /><button className="primary" disabled={!project || busy || !mirror.trim()} onClick={() => void run(["registry", "configure", mirror.trim(), "--yes", "--no-interactive"])}>Configure</button></div>
        </section>

        <section className="panel output-panel">
          <div className="panel-heading"><div><p className="eyebrow">OPERATIONS</p><h2>Command output</h2></div>{busy && operationRef.current && <button className="secondary" onClick={() => operationRef.current && void invoke("cancel_operation", { operationId: operationRef.current })}>Cancel</button>}</div>
          <pre className="output" ref={outputRef}>{lines.length ? lines.map((line, index) => <span key={index} className={line.stream}>{line.text}{"\n"}</span>) : "Command output will appear here."}</pre>
        </section>
      </section>

      {terminalOpen && project && <section className="terminal-drawer">
        <div className="terminal-toolbar">
          <strong>Terminal</strong>
          <div className="terminal-tabs">{tabs.map((tab) => <button key={tab.id} className={tab.id === activeTab?.id ? "active" : ""} onClick={() => setActiveTabId(tab.id)}>{tab.label}</button>)}</div>
          <button onClick={() => addTerminal()}>+</button>
          {activeTab && <button onClick={() => closeTerminal(activeTab.id)}>Close tab</button>}
          <button onClick={() => setTerminalOpen(false)}>Hide</button>
        </div>
        {activeTab && <TerminalPanel key={activeTab.id} cwd={activeTab.cwd} command={activeTab.command} onReady={(writer) => terminalWriters.current.set(activeTab.id, writer)} />}
      </section>}
    </main>
  );
}

function Stat({ label, value }: { label: string; value: number }) {
  return <div className="stat"><strong>{value}</strong><span>{label}</span></div>;
}

function ResourceColumn({ title, resources, onStart, onStop, onRestart, onLogs, onShell, onClean, busy }: {
  title: string;
  resources: Resource[];
  onStart: (resource: Resource) => void;
  onStop?: (name: string) => void;
  onRestart?: (name: string) => void;
  onLogs?: (name: string) => void;
  onShell?: (resource: Resource) => void;
  onClean?: (resource: Resource) => void;
  busy: boolean;
}) {
  return <div className="resource-column"><h3>{title}<span>{resources.length}</span></h3>{resources.length === 0 ? <p className="muted">None</p> : resources.map((resource) => <article className="resource" key={resource.path}>
    <div><strong>{resource.name}</strong><small>{resource.complete ? "Ready" : "Missing files"}{resource.containerName ? ` · ${resource.containerName}` : ""}</small></div>
    <div className="resource-actions"><button disabled={busy} onClick={() => onStart(resource)}>Start</button>{onStop && <button disabled={busy} onClick={() => onStop(resource.name)}>Stop</button>}{onRestart && <button disabled={busy} onClick={() => onRestart(resource.name)}>Restart</button>}{onLogs && <button disabled={busy} onClick={() => onLogs(resource.name)}>Logs</button>}{onShell && <button disabled={busy} onClick={() => onShell(resource)}>Shell</button>}{onClean && <button className="danger" disabled={busy} onClick={() => onClean(resource)}>Clean</button>}</div>
  </article>)}</div>;
}
