import { useCallback, useEffect, useRef, useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";
import { open } from "@tauri-apps/plugin-dialog";
import TerminalPanel from "./TerminalPanel";
import { buildLifecycleArgs, buildStartArgs } from "./commands";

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
type OutputLine = { id: string; stream: "stdout" | "stderr" | "system"; text: string };

export default function App() {
  const [deck, setDeck] = useState<DeckInfo | null>(null);
  const [deckError, setDeckError] = useState<string | null>(null);
  const [cliPath, setCliPath] = useState("");
  const [project, setProject] = useState<Snapshot | null>(null);
  const [engine, setEngine] = useState("podman");
  const [lines, setLines] = useState<OutputLine[]>([]);
  const [busy, setBusy] = useState(false);
  const [terminalOpen, setTerminalOpen] = useState(true);
  const [terminalCommand, setTerminalCommand] = useState<string | null>(null);
  const operationRef = useRef<string | null>(null);
  const terminalWriterRef = useRef<((command: string) => void) | null>(null);

  const loadDeck = useCallback(async (path?: string) => {
    try {
      const info = await invoke<DeckInfo>("deck_info", { explicitPath: path || null });
      setDeck(info);
      setCliPath(info.path);
      setDeckError(null);
    } catch (error) {
      setDeck(null);
      setDeckError(String(error));
    }
  }, []);

  useEffect(() => { void loadDeck(); }, [loadDeck]);

  useEffect(() => {
    const unlistenStdout = listen<{ operationId: string; line: string }>("deck://stdout", (event) => {
      setLines((current) => [...current, { id: event.payload.operationId, stream: "stdout", text: event.payload.line }]);
    });
    const unlistenStderr = listen<{ operationId: string; line: string }>("deck://stderr", (event) => {
      setLines((current) => [...current, { id: event.payload.operationId, stream: "stderr", text: event.payload.line }]);
    });
    const unlistenExit = listen<{ operationId: string; code: number }>("deck://exit", (event) => {
      if (event.payload.operationId === operationRef.current) {
        setLines((current) => [...current, { id: event.payload.operationId, stream: "system", text: `exit ${event.payload.code}` }]);
        setBusy(false);
      }
    });
    return () => {
      unlistenStdout.then((unlisten) => unlisten());
      unlistenStderr.then((unlisten) => unlisten());
      unlistenExit.then((unlisten) => unlisten());
    };
  }, []);

  const chooseProject = async () => {
    const selected = await open({ directory: true, multiple: false });
    if (typeof selected !== "string") return;
    const snapshot = await invoke<Snapshot>("scan_project", { root: selected });
    setProject(snapshot);
    setTerminalCommand(null);
  };

  const refresh = async () => {
    if (!project) return;
    setProject(await invoke<Snapshot>("scan_project", { root: project.root }));
  };

  const run = async (args: string[]) => {
    if (!deck || !project || busy) return;
    setBusy(true);
    setLines([{ id: "current", stream: "system", text: `deck ${args.join(" ")}` }]);
    try {
      const id = await invoke<string>("run_deck", {
        cliPath: deck.path,
        args,
        cwd: project.root,
        engine,
      });
      operationRef.current = id;
      setLines((current) => current.map((line) => line.id === "current" ? { ...line, id } : line));
    } catch (error) {
      setLines((current) => [...current, { id: "current", stream: "stderr", text: String(error) }]);
      setBusy(false);
    }
  };

  const start = (resource: Resource) => {
    const kind = resource.kind === "image" ? "image" : resource.kind === "custom" ? "custom" : "template";
    void run(buildStartArgs(kind, resource.name, engine));
  };

  const shell = (resource: Resource) => {
    setTerminalOpen(true);
    setTerminalCommand(`deck shell ${resource.name} --engine ${engine}\r`);
  };

  const clean = (resource: Resource) => {
    if (!window.confirm(`Delete ${resource.name}? This cannot be undone.`)) return;
    void run(["images", "clean", "--engine", engine]);
  };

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
            <select value={engine} onChange={(event) => setEngine(event.target.value)}>
              <option value="podman">Podman</option><option value="docker">Docker</option><option value="kiri">Kiri</option>
            </select>
            <button className="secondary" onClick={() => void refresh()} disabled={!project}>Refresh</button>
            <button className="primary" onClick={() => void chooseProject()}>Open project</button>
          </div>
        </header>

        {deckError && <div className="error-banner">{deckError}<button onClick={() => void loadDeck(cliPath)}>Retry</button></div>}

        <div className="content-grid">
          <section className="panel overview">
            <div className="panel-heading"><div><p className="eyebrow">WORKSPACE</p><h2>Environment overview</h2></div><button className="secondary" onClick={() => void run(["doctor", "--engine", engine])} disabled={!project || busy}>Run doctor</button></div>
            <div className="stats">
              <Stat label="Images" value={project?.images.length ?? 0} />
              <Stat label="Custom" value={project?.custom.length ?? 0} />
              <Stat label="Templates" value={project?.templates.length ?? 0} />
            </div>
            <div className="project-path">{project?.root ?? "No project selected"}</div>
          </section>

          <section className="panel settings">
            <div className="panel-heading"><div><p className="eyebrow">CLI</p><h2>Connection</h2></div></div>
            <label>Deck executable<input value={cliPath} onChange={(event) => setCliPath(event.target.value)} placeholder="Auto-detected deck path" /></label>
            <button className="secondary" onClick={() => void loadDeck(cliPath)}>Test connection</button>
            {deck && <p className="muted">{deck.version}</p>}
          </section>
        </div>

        <section className="panel environments">
          <div className="panel-heading"><div><p className="eyebrow">RESOURCES</p><h2>Environments</h2></div></div>
          {!project ? <div className="empty">Open a project to load its Deck configuration.</div> : (
            <div className="resource-columns">
              <ResourceColumn title="Images" resources={project.images} onStart={start} onStop={(name) => void run(buildLifecycleArgs("stop", name, engine))} onRestart={(name) => void run(buildLifecycleArgs("restart", name, engine))} onLogs={(name) => void run(buildLifecycleArgs("logs", name, engine))} onShell={shell} onClean={clean} busy={busy} />
              <ResourceColumn title="Custom" resources={project.custom} onStart={start} busy={busy} />
              <ResourceColumn title="Templates" resources={project.templates} onStart={(resource) => { setTerminalOpen(true); setTerminalCommand(`deck start --target template:${resource.name} --workflow editable --engine ${engine} --environment dev --yes --no-interactive\r`); }} busy={busy} />
            </div>
          )}
        </section>

        <section className="panel output-panel">
          <div className="panel-heading"><div><p className="eyebrow">OPERATIONS</p><h2>Command output</h2></div>{busy && operationRef.current && <button className="secondary" onClick={() => operationRef.current && void invoke("cancel_operation", { operationId: operationRef.current })}>Cancel</button>}</div>
          <pre className="output">{lines.length ? lines.map((line, index) => <span key={index} className={line.stream}>{line.text}{"\n"}</span>) : "Command output will appear here."}</pre>
        </section>
      </section>

      {terminalOpen && project && <section className="terminal-drawer">
        <div className="terminal-toolbar"><strong>Terminal</strong><span>{project.root}</span><button onClick={() => setTerminalOpen(false)}>Close</button></div>
        <TerminalPanel cwd={project.root} command={terminalCommand} onReady={(writer) => { terminalWriterRef.current = writer; }} />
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
