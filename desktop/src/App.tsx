import { useCallback, useEffect, useRef, useState } from "react";
import { Channel, invoke } from "@tauri-apps/api/core";
import { confirm, open } from "@tauri-apps/plugin-dialog";
import TerminalPanel from "./TerminalPanel";
import ContainerListView from "./ContainerListView";
import SettingsView from "./SettingsView";
import ProjectListView from "./ProjectListView";
import { PromptModal } from "./components";
import CommandPalette, { type PaletteAction } from "./CommandPalette";
import type { PromptConfig } from "./prompt";
import { translate, type Lang } from "./i18n";
import { parseRepoSlug } from "./repoUrl";
import {
  buildLifecycleArgs, buildStartArgs, buildCustomCleanArgs,
  buildRepoListArgs, buildRepoAddArgs, buildRepoTemplatesArgs, buildRepoReadArgs,
  buildRepoCommitArgs, buildRepoPullArgs, buildCustomInitArgs, buildDriftArgs, buildRmArgs, buildImagesCleanArgs, buildImagesCreateArgs, buildImagesImportArgs,
  buildTemplateUseArgs, buildCustomLineageArgs, buildTemplatesUpdateArgs, buildTemplatesAdoptArgs,
  buildCustomImportArgs, buildCustomSyncArgs, parseSyncResult,
} from "./commands";
import { OFFICIAL_TEMPLATE_REPOSITORY, canSwitchActiveRepo, type Snapshot } from "./domain";
import CanvasView from "./CanvasView";
import NodeInspector, { type InspectTarget } from "./NodeInspector";
import { parseLineage, type LineageReport } from "./lineage";
import { parseDrift, parseRepoList, parseRepoTemplates, type Repo, type RepoTemplate, type ProjectDrift } from "./repository";

type DeckInfo = { path: string; version: string };
type Settings = {
  cliPath?: string | null; engine?: string | null; projects?: string[]; activeProject?: string | null;
  lang?: Lang; theme?: "dark" | "light"; autoDownload?: boolean;
};
let autoConfiguredRepo = false;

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
  const [terminalOpen, setTerminalOpen] = useState(() => {
    try { return localStorage.getItem("deck:terminalOpen") !== "false"; } catch { return true; }
  });
  const [tabs, setTabs] = useState<TerminalTab[]>([]);
  const [activeTabId, setActiveTabId] = useState<string | null>(null);
  const [repos, setRepos] = useState<Repo[]>([]);
  const [activeRepoId, setActiveRepoId] = useState<string | null>(null);
  const [repoTemplates, setRepoTemplates] = useState<RepoTemplate[]>([]);
  const [drift, setDrift] = useState<ProjectDrift | null>(null);
  const [lineage, setLineage] = useState<LineageReport | null>(null);
  const [inspect, setInspect] = useState<InspectTarget | null>(null);
  const [focusNode, setFocusNode] = useState<string | null>(null);
  const [buildEngine, setBuildEngine] = useState("auto");
  const [file, setFile] = useState<{ name: string; content: string; editable: boolean } | null>(null);
  const [fileDirty, setFileDirty] = useState(false);
  const [commitMessage, setCommitMessage] = useState("");
  const [changes, setChanges] = useState<string[]>([]);
  const [view, setView] = useState<"canvas" | "containers" | "projects" | "settings">("canvas");
  const [lang, setLang] = useState<Lang>("zh-CN");
  const [theme, setTheme] = useState<"dark" | "light">("dark");
  const [autoDownload, setAutoDownload] = useState(false);
  const [showAddRepo, setShowAddRepo] = useState(false);
  const [deleteTarget, setDeleteTarget] = useState<{ container: string; image: string } | null>(null);
  const [newRepoUrl, setNewRepoUrl] = useState("");
  const [newRepoBranch, setNewRepoBranch] = useState("main");
  const [sshAliases, setSshAliases] = useState<{ alias: string; hostname: string }[]>([]);
  const [selectedAlias, setSelectedAlias] = useState<string>("");
  const [newRepoPath, setNewRepoPath] = useState("");
  const [prompt, setPrompt] = useState<{ config: PromptConfig; resolve: (value: string | null) => void } | null>(null);
  const [paletteOpen, setPaletteOpen] = useState(false);
  const askName = useCallback((config: PromptConfig) =>
    new Promise<string | null>((resolve) => setPrompt({ config, resolve })), []);
  const operationRef = useRef<string | null>(null);
  const terminalWriters = useRef(new Map<string, (command: string) => void>());
  // Mirrors the latest loaded/saved preferences so an async save cannot re-write
  // stale initial state after load_settings resolves (e.g. resetting theme to dark).
  const settingsRef = useRef<Settings>({});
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
      settingsRef.current = { ...s };
      if (s.engine) setEngine(s.engine);
      if (s.cliPath) setCliPath(s.cliPath);
      if (s.projects) setProjectPaths(s.projects);
      if (s.lang) setLang(s.lang);
      if (s.theme) setTheme(s.theme);
      if (typeof s.autoDownload === "boolean") setAutoDownload(s.autoDownload);
      const ok = await loadDeck(s.cliPath ?? undefined);
      if (ok && s.activeProject) await loadProject(s.activeProject);
    });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [loadDeck]);

  useEffect(() => { outputRef.current?.scrollTo({ top: outputRef.current.scrollHeight }); }, [lines]);
  useEffect(() => {
    document.documentElement.setAttribute("data-theme", theme);
  }, [theme]);
  // 常规提示自动消失，避免长期占据顶部；错误横幅仍需手动关闭。
  useEffect(() => {
    if (!notice) return;
    const timer = window.setTimeout(() => setNotice(null), 15000);
    return () => window.clearTimeout(timer);
  }, [notice]);
  useEffect(() => {
    try { localStorage.setItem("deck:terminalOpen", String(terminalOpen)); } catch { /* 隐私模式降级 */ }
  }, [terminalOpen]);

  // 键盘快捷键：Esc 由内到外关闭弹层；⌘/Ctrl+1..4 切视图；⌘/Ctrl+` 开关终端。
  // 输入框内不拦截数字键，避免影响命名与提交信息编辑。
  useEffect(() => {
    const onKey = (event: KeyboardEvent) => {
      if (event.key === "Escape") {
        if (paletteOpen) { setPaletteOpen(false); return; }
        if (prompt) { const resolve = prompt.resolve; setPrompt(null); resolve(null); return; }
        if (deleteTarget) { setDeleteTarget(null); return; }
        if (showAddRepo) { setShowAddRepo(false); return; }
        if (inspect) { setInspect(null); setFile(null); return; }
        return;
      }
      const target = event.target as HTMLElement | null;
      const typing = Boolean(target && (target.tagName === "INPUT" || target.tagName === "TEXTAREA" || target.tagName === "SELECT" || target.isContentEditable));
      if (!(event.metaKey || event.ctrlKey)) return;
      if (event.key.toLowerCase() === "k") { event.preventDefault(); setPaletteOpen((open) => !open); return; }
      if (event.key.toLowerCase() === "o") { event.preventDefault(); setPaletteOpen(false); void chooseProject(); return; }
      if (typing) return;
      if (["1", "2", "3", "4"].includes(event.key)) {
        event.preventDefault();
        setView((["canvas", "containers", "projects", "settings"] as const)[Number(event.key) - 1]);
        return;
      }
      if (event.key === "`") { event.preventDefault(); setTerminalOpen((open) => !open); }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [prompt, deleteTarget, showAddRepo, inspect, paletteOpen]);

  const saveSettings = async (patch: Partial<Settings> = {}) => {
    const settings: Settings = {
      engine: patch.engine ?? settingsRef.current.engine ?? engine,
      cliPath: patch.cliPath ?? settingsRef.current.cliPath ?? cliPath,
      projects: patch.projects ?? settingsRef.current.projects ?? projectPaths,
      activeProject: patch.activeProject ?? settingsRef.current.activeProject ?? project?.root ?? null,
      lang: patch.lang ?? settingsRef.current.lang ?? lang,
      theme: patch.theme ?? settingsRef.current.theme ?? theme,
      autoDownload: patch.autoDownload ?? settingsRef.current.autoDownload ?? autoDownload,
    };
    settingsRef.current = settings;
    await invoke("save_settings", { settings });
  };

  // Keep the mirror in step with state changes that do not go through saveSettings
  // (for example the CLI path detected at startup).
  useEffect(() => {
    settingsRef.current = {
      ...settingsRef.current,
      engine, cliPath,
      projects: projectPaths.length ? projectPaths : settingsRef.current.projects,
      activeProject: project?.root ?? settingsRef.current.activeProject,
      lang, theme, autoDownload,
    };
  }, [engine, cliPath, projectPaths, project?.root, lang, theme, autoDownload]);

  const callJson = useCallback(async (args: string[]): Promise<string> => {
    const current = deckRef.current;
    if (!current) throw new Error(translate(lang, "error.noCli"));
    return invoke<string>("run_deck_json", {
      cliPath: current.path, args, cwd: project?.root ?? current.path.replace(/[^\\/]+$/, ""),
    });
  }, [lang, project?.root]);

  const getTracking = useCallback(async (path: string): Promise<{ total: number; drifted: number }> => {
    try {
      const report = parseLineage(await callJson(buildCustomLineageArgs(path)));
      const external = report.customs.filter((item) => item.source?.originKind === "external");
      return {
        total: external.length,
        drifted: external.filter((item) => Boolean(item.originDrift) && item.originDrift !== "in-sync").length,
      };
    } catch {
      return { total: 0, drifted: 0 };
    }
  }, [callJson]);

  const loadRepos = async () => {
    try {
      let items = parseRepoList(await callJson(buildRepoListArgs()));
      // 首次使用：没有任何仓库登记时，自动配置 Deck 官方模板仓库并拉模板。
      // 这是「默认配置、自动就拉模板」的落点——不再让用户打开空白画布。
      if (items.length === 0 && !autoConfiguredRepo) {
        autoConfiguredRepo = true;
        setNotice(t("repo.autoAdding"));
        try {
          await callJson(buildRepoAddArgs(OFFICIAL_TEMPLATE_REPOSITORY, "main"));
          items = parseRepoList(await callJson(buildRepoListArgs()));
          setNotice(t("repo.autoAdded"));
        } catch (e) {
          // 网络失败不阻塞：保留空列表，用户可稍后重试或手动配置。
          setNotice(`${t("repo.autoAddFailed")}: ${String(e)}`);
        }
      }
      setRepos(items);
      if (items.length && !items.some((item) => item.id === activeRepoId)) setActiveRepoId(items[0].id);
      setError(null);
    } catch (e) { setError(`${t("error.repoList")}: ${String(e)}`); }
  };

  useEffect(() => { if (deck) void loadRepos(); }, [deck]); // eslint-disable-line react-hooks/exhaustive-deps

  useEffect(() => {
    if (!activeRepoId) { setRepoTemplates([]); return; }
    void callJson(buildRepoTemplatesArgs(activeRepoId))
      .then((text) => setRepoTemplates(parseRepoTemplates(text)))
      .catch((e) => setError(`${t("error.repoTemplates")}: ${String(e)}`));
  }, [activeRepoId]); // eslint-disable-line react-hooks/exhaustive-deps

  const loadProjectData = useCallback(async (snapshot: Snapshot) => {
    setProject(snapshot);
    const root = snapshot.root;
    void callJson(buildDriftArgs(root))
      .then((text) => setDrift(parseDrift(text)))
      .catch((e) => setError(`${t("error.drift")}: ${String(e)}`));
    void callJson(buildCustomLineageArgs(root))
      .then((text) => setLineage(parseLineage(text)))
      .catch((e) => setError(`${t("error.lineage")}: ${String(e)}`));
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
          ? t("confirm.subdirVcs", { root: info.vcsRoot })
          : t("confirm.noVcs");
        if (!await confirm(message, { kind: "warning", okLabel: t("confirm"), cancelLabel: t("cancel") })) return;
      }
      setError(null);
      setInspect(null);
      setFile(null);

      if (info.hasDeck) {
        const snapshot = await invoke<Snapshot>("scan_project", { root: path });
        await loadProjectData(snapshot);
        setNotice(null);
        await rememberProject(path);
        // 模板为空时自动从官方仓库同步，避免用户打开空白画布无从下手。
        if (snapshot.templates.length === 0) {
          setNotice(t("sync.hint"));
          void callJson(buildTemplatesUpdateArgs())
            .then(() => refreshAfterSync(path))
            .catch((e) => setNotice(`${t("sync.done")}（${String(e)}）`));
        }
        const id = crypto.randomUUID();
        setTabs([{ id, label: "Shell", cwd: path, command: null }]);
        setActiveTabId(id);
        return;
      }

      const ok = await confirm(
        t("confirm.initDeck"),
        { kind: "info", okLabel: t("confirm"), cancelLabel: t("cancel") },
      );
      if (!ok) return;
      await loadProjectData({
        root: path, templates: [], custom: [], images: [], customTracked: false, hasVcs: info.hasVcs,
        templateSource: {
          repository: OFFICIAL_TEMPLATE_REPOSITORY, branch: "main", cacheTtl: "24h", autoUpdate: true,
          official: true, configured: false, custom: false,
        },
      });
      setNotice(t("notice.terminalStartHint"));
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

  const refreshAfterSync = async (path: string) => {
    await loadProjectData(await invoke<Snapshot>("scan_project", { root: path }));
    await loadRepos();
    setNotice(t("sync.done"));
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
        setLines((current) => {
          const output = current.filter((line) => line.id === message.operationId).map((line) => line.text).join(" ");
          if (message.code !== 0 && /指定的容器引擎.*不可用|engine.*not available/i.test(output)) {
            const match = output.match(/'(podman|docker|kiri)'/i);
            const missing = match?.[1] ?? buildEngine;
            setNotice(`${t("build.engineMissing")}: ${missing}。${t("build.installEngine")}: deck install ${missing}`);
          }
          return [...current, { id: message.operationId, stream: "system", text: `exit ${message.code}` }];
        });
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
      if (!result.success) { setError(`${t("error.repoAdd")}: ${(result.logs ?? []).join(" ")}`); return; }
      setNotice(t("notice.addRepoDone"));
      await loadRepos();
      if (result.repository?.id) setActiveRepoId(result.repository.id);
    } catch (e) { setError(`${t("error.repoAdd")}: ${String(e)}`); }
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
    } catch (e) { setError(`${t("error.fileRead")}: ${String(e)}`); }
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
      setNotice(t("notice.savedCustom"));
    } catch (e) { setError(String(e)); }
  };

  const derive = (customName: string) => {
    if (!project) { setNotice(t("notice.noProject")); return; }
    if (inspect?.kind !== "template") return;
    void run(buildTemplateUseArgs(customName, inspect.template.name));
  };

  const adoptProject = async () => {
    if (!project) { setNotice(t("notice.noProject")); return; }
    const name = await askName({
      title: t("canvas.addProjectTitle"),
      description: t("canvas.addProjectDesc"),
      defaultValue: project.root.split(/[\\/]/).filter(Boolean).at(-1) ?? "adopted",
      confirmLabel: t("canvas.adoptStart"),
    });
    if (!name) return;
    void run(buildTemplatesAdoptArgs(name, project.root))
      .then(() => { setNotice(t("canvas.adoptDone")); void refresh(); });
  };

  const importRoot = async () => {
    const name = await askName({
      title: t("image.importRoot"),
      description: t("image.importRootHint"),
      defaultValue: "imported-app",
    });
    if (!name) return;
    void run(buildImagesImportArgs(name, buildEngine === "auto" ? "auto" : buildEngine));
  };

  /** 把发现到的外部目录容器配置纳入当前项目为 Custom（记录来源，持续跟踪差异）。 */
  const adoptExternalConfig = async (directory: string, suggestedName: string): Promise<boolean> => {
    const name = await askName({
      title: t("projects.adopt"),
      description: t("projects.adoptHint"),
      defaultValue: suggestedName,
    });
    if (!name) return false;
    void run(buildCustomImportArgs(name, directory))
      .then(() => { setNotice(t("projects.adopted").replace("{name}", name)); void refresh(); });
    return true;
  };

  const snapshotOnly = (customName: string) => {
    const eng = buildEngine === "auto" ? "auto" : buildEngine;
    void run(buildImagesCreateArgs(customName, eng));
  };

  const build = (customName: string, chosenEngine?: string) => {
    const selected = chosenEngine ?? buildEngine;
    setBuildEngine(selected);
    void run(buildStartArgs("custom", customName, selected));
  };
  const start = (imageName: string, chosenEngine?: string) => {
    const selected = chosenEngine ?? engineOf(imageName) ?? buildEngine;
    setBuildEngine(selected);
    void run(buildStartArgs("image", imageName, selected));
  };
  const engineOf = (imageName: string): string | undefined =>
    project?.images.find((item) => item.name === imageName)?.engine ?? undefined;

  const commitTemplate = (id: string, template: string, message: string, push: boolean) => {
    void callJson(buildRepoCommitArgs(id, template, message, push))
      .then((text) => {
        const result = JSON.parse(text);
        setNotice((result.logs ?? []).join(" ") || t(result.success ? "notice.templateCommitDone" : "notice.templateCommitFailed"));
      })
      .catch((e) => setError(`${t("error.commit")}: ${String(e)}`));
  };

  const pullRepo = (id: string) => { void run(buildRepoPullArgs(id)); };

  const syncTemplates = () => {
    if (!project) { setNotice(t("notice.noProject")); return; }
    setNotice(t("sync.hint"));
    void callJson(buildTemplatesUpdateArgs())
      .then(() => refreshAfterSync(project.root))
      .catch((e) => setNotice(`${t("sync.done")}（${String(e)}）`));
  };

  const syncCustom = (name: string, strategy: "from-origin" | "to-origin" | "keep-local") => {
    void callJson(buildCustomSyncArgs(name, strategy))
      .then((text) => {
        // CLI --json 返回 { success, strategy, backup }；展示备份路径，便于回退。
        const backup = parseSyncResult(text)?.backup ?? "";
        setNotice(backup ? t("notice.synced", { path: backup }) : t("notice.synced", { path: "—" }));
        void refresh();
      })
      .catch((e) => setError(`${t("error.sync")}: ${String(e)}`));
  };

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
      setNotice(t("notice.committed"));
    } catch (e) { setError(String(e)); }
  };

  const gitPush = async () => {
    if (!project) return;
    try {
      await invoke("git_push", { root: project.root });
      setNotice(t("notice.pushed"));
    } catch (e) { setError(String(e)); }
  };

  const deleteCustom = async (name: string) => {
    if (!await confirm(t("confirm.deleteCustom", { name }), { kind: "warning", okLabel: t("confirm"), cancelLabel: t("cancel") })) return;
    await run(buildCustomCleanArgs(name));
    setInspect(null);
    setFile(null);
  };

  const lifecycle = (action: "stop" | "restart" | "logs", name: string) => { void run(buildLifecycleArgs(action, name, engine)); };
  const shell = (name: string) => addTerminal(name, `deck shell ${name} --engine ${engine}\r`);

  const activeTab = tabs.find((tab) => tab.id === activeTabId) ?? tabs.at(-1);
  const t = (key: string, vars?: Record<string, string>) => translate(lang, key, vars);

  const inputSlug = parseRepoSlug(newRepoUrl);
  const matchedAliases = inputSlug
    ? sshAliases.filter((item) => {
        const h = item.hostname.toLowerCase();
        const target = inputSlug.host.toLowerCase();
        return h === target || (target === "github.com" && h === "ssh.github.com");
      })
    : [];
  const effectiveAlias = selectedAlias && matchedAliases.some((a) => a.alias === selectedAlias)
    ? selectedAlias
    : matchedAliases.length === 1 ? matchedAliases[0].alias : "";

  const openCanvasNode = (nodeId: string, path?: string) => {
    if (path && path !== project?.root) {
      void loadProject(path).then(() => {
        setView("canvas");
        setFocusNode(nodeId);
      });
      return;
    }
    setView("canvas");
    setFocusNode(nodeId);
    const target = inspectFromNodeId(nodeId);
    if (target) setInspect(target);
  };

  const inspectFromNodeId = (nodeId: string): InspectTarget | null => {
    if (!project) return null;
    if (nodeId.startsWith("image:")) {
      const name = nodeId.slice(6);
      const image = project.images.find((item) => item.name === name);
      return image ? { kind: "image", image, drift: null } : null;
    }
    if (nodeId.startsWith("custom:")) {
      const name = nodeId.slice(7);
      const custom = project.custom.find((item) => item.name === name);
      return custom ? { kind: "custom", custom, lineage: null } : null;
    }
    return null;
  };

  const paletteActions: PaletteAction[] = [
    { id: "open", label: t("openProject"), hint: "⌘/Ctrl + O", run: () => void chooseProject() },
    { id: "canvas", label: t("nav.canvas"), hint: "⌘/Ctrl + 1", run: () => { setView("canvas"); setInspect(null); setFile(null); } },
    { id: "containers", label: t("nav.containers"), hint: "⌘/Ctrl + 2", run: () => setView("containers") },
    { id: "projects", label: t("nav.projects"), hint: "⌘/Ctrl + 3", run: () => setView("projects") },
    { id: "settings", label: t("nav.settings"), hint: "⌘/Ctrl + 4", run: () => setView("settings") },
    { id: "refresh", label: t("refresh"), run: () => void refresh() },
    { id: "syncTemplates", label: t("settings.syncTemplates"), run: syncTemplates },
    { id: "doctor", label: t("nav.diagnose"), run: () => void run(["doctor", "--engine", engine]) },
    { id: "terminal", label: t("nav.terminal"), hint: "⌘/Ctrl + `", run: () => setTerminalOpen((open) => !open) },
    { id: "repo", label: t("addRepo"), run: () => setShowAddRepo(true) },
    ...(project?.custom ?? []).map((custom) => ({
      id: `custom:${custom.name}`, label: custom.name, hint: t("node.custom"),
      run: () => openCanvasNode(`custom:${custom.name}`),
    })),
  ];

  const stop = (imageName: string) => { void run(buildLifecycleArgs("stop", imageName, engine)); };

  const performDelete = (mode: "container" | "withImage" | "withSnapshot") => {
    if (!deleteTarget) return;
    const { container, image } = deleteTarget;
    setDeleteTarget(null);
    const eng = engineOf(image) ?? engine;
    if (mode === "withSnapshot") {
      // images clean 会按资源类型清理同名容器/镜像与 .deck/images 配置，一条命令完成。
      void run(buildImagesCleanArgs(image, eng, false));
      return;
    }
    void run(buildRmArgs(container, eng, mode === "withImage"));
  };
  const restart = (imageName: string) => { void run(buildLifecycleArgs("restart", imageName, engine)); };

  return (
    <main className="app-shell">
      <aside className="sidebar">
        <div className="brand"><span className="brand-mark">D</span><div><strong>Deck</strong><small>Desktop</small></div></div>
        <nav>
          <button className={`nav-item ${view === "canvas" ? "active" : ""}`} title="⌘/Ctrl + 1"
            onClick={() => { setView("canvas"); setInspect(null); setFile(null); }}>{t("nav.canvas")}</button>
          <button className={`nav-item ${view === "containers" ? "active" : ""}`} title="⌘/Ctrl + 2"
            onClick={() => setView("containers")}>{t("nav.containers")}</button>
          <button className={`nav-item ${view === "projects" ? "active" : ""}`} title="⌘/Ctrl + 3"
            onClick={() => setView("projects")}>{t("nav.projects")}</button>
          <button className="nav-item" title="⌘/Ctrl + O" onClick={() => void chooseProject()}>{t("openProject")}</button>
          <button className="nav-item" title="⌘/Ctrl + `" onClick={() => setTerminalOpen(true)}>{t("nav.terminal")}</button>
          <button className="nav-item" onClick={() => void run(["doctor", "--engine", engine])}>{t("nav.diagnose")}</button>
          <button className="nav-item" onClick={() => void refresh()} disabled={!project}>{t("refresh")}</button>
        </nav>
        <div className="sidebar-bottom">
          <div className="sidebar-foot">{deck ? <span className="status-dot" /> : <span className="status-dot bad" />}{deck?.version ?? "Deck CLI"}</div>
          <button className={`nav-item ${view === "settings" ? "active" : ""}`} title="⌘/Ctrl + 4"
            onClick={() => setView("settings")}>⚙ {t("nav.settings")}</button>
        </div>
      </aside>

      <section className="workspace">
        {deckError && <div className="error-banner">{deckError}<button onClick={() => void loadDeck(cliPath)}>{t("refresh")}</button></div>}
        {error && <div className="error-banner">{error}<button onClick={() => setError(null)}>{t("close")}</button></div>}
        {notice && <div className="notice-banner">{notice}<button onClick={() => setNotice(null)}>{t("close")}</button></div>}

        {view === "canvas" && (
          <CanvasView
            repos={repos}
            activeRepo={repos.find((item) => item.id === activeRepoId) ?? null}
            templates={Array.from(new Map([
              ...repoTemplates.map((item) => [item.name, item] as const),
              ...(project?.templates ?? []).map((item) => [item.name, item] as const),
            ]).values())}
            snapshot={project}
            projectRoot={project?.root ?? null}
            lineage={lineage}
            drift={drift}
            busy={busy}
            lang={lang}
            onSelectRepo={(id) => {
              if (!canSwitchActiveRepo(project)) {
                setNotice(t("canvas.repoLockedHint"));
                return;
              }
              setActiveRepoId(id);
            }}
            onAddRepo={() => setShowAddRepo(true)}
            onAddProject={() => void adoptProject()}
            onOpenProject={() => void chooseProject()}
            canSwitchRepo={canSwitchActiveRepo(project)}
            onRefreshRepos={() => void loadRepos()}
            onUseTemplate={(template) => {
              if (!project) { setNotice(t("containers.noContext")); return; }
              void askName({
                title: t("canvas.plusTemplate"),
                description: t("canvas.derivePrompt"),
                defaultValue: template,
              }).then((name) => { if (name) void run(buildTemplateUseArgs(name, template)); });
            }}
            onCustomInit={() => {
              if (!project) { setNotice(t("notice.noProject")); return; }
              void askName({
                title: t("canvas.emptyCustom"),
                description: t("canvas.initPrompt"),
                defaultValue: "my-service",
              }).then((name) => { if (name) void run(buildCustomInitArgs(name)); });
            }}
            onBuild={build}
            onStart={start}
            onStop={stop}
            onDeleteContainer={(container, image) => setDeleteTarget({ container, image })}
            onInspect={(target) => { setInspect(target); setFile(null); setFileDirty(false); }}
            focusNode={focusNode}
            engines={["auto", "podman", "docker", "kiri"]}
            onBuildWithEngine={(custom, eng) => build(custom, eng)}
          />
        )}

        {view === "containers" && (
          <ContainerListView
            snapshot={project} busy={busy} lang={lang}
            onStart={start} onStop={stop} onRestart={restart} onLogs={(name) => void run(buildLifecycleArgs("logs", name, engine))}
            onFocus={(imageName) => openCanvasNode(`image:${imageName}`)}
            onDelete={(container, image) => setDeleteTarget({ container, image })}
          />
        )}

        {view === "projects" && (
          <ProjectListView
            paths={projectPaths} activePath={project?.root ?? null} lang={lang} busy={busy}
            onOpenProject={(path) => void loadProject(path)}
            onOpenConfig={(path, custom) => openCanvasNode(`custom:${custom}`, path)}
            onAdopt={adoptExternalConfig}
            onOpenProjectDialog={() => void chooseProject()}
            onTracking={getTracking}
          />
        )}

        {view === "settings" && (
          <SettingsView
            lang={lang} theme={theme} version={deck?.version ?? "1.0.0"}
            cliPath={cliPath} autoDownload={autoDownload}
            onLang={(value: Lang) => { setLang(value); setNotice(null); void saveSettings({ lang: value }); }}
            onTheme={(value: "dark" | "light") => { setTheme(value); void saveSettings({ theme: value }); }}
            onDetectCli={() => void loadDeck(cliPath)}
            onSyncTemplates={syncTemplates}
            onAutoDownload={(value: boolean) => { setAutoDownload(value); void saveSettings({ autoDownload: value }); }}
          />
        )}

        {paletteOpen && (
          <CommandPalette lang={lang} actions={paletteActions} onClose={() => setPaletteOpen(false)} />
        )}

        {deleteTarget && (
          <div className="modal-backdrop" onClick={() => setDeleteTarget(null)}>
            <section className="modal" onClick={(event) => event.stopPropagation()}>
              <div className="panel-heading">
                <div><p className="eyebrow">CONTAINER</p><h2>{t("delete.title")} · {deleteTarget.container}</h2></div>
                <button className="small" onClick={() => setDeleteTarget(null)}>{t("close")}</button>
              </div>
              <p className="muted">{t("delete.desc")}</p>
              <button className="secondary" onClick={() => performDelete("container")}>
                <strong>{t("delete.containerOnly")}</strong><br /><small>{t("delete.containerOnlyDesc")}</small>
              </button>
              <button className="secondary" onClick={() => performDelete("withImage")}>
                <strong>{t("delete.withImage")}</strong><br /><small>{t("delete.withImageDesc")}</small>
              </button>
              <button className="danger" onClick={() => performDelete("withSnapshot")}>
                <strong>{t("delete.withSnapshot")}</strong><br /><small>{t("delete.withSnapshotDesc")}</small>
              </button>
            </section>
          </div>
        )}

        {showAddRepo && (
          <div className="modal-backdrop" onClick={() => setShowAddRepo(false)}>
            <section className="modal" onClick={(event) => event.stopPropagation()}>
              <div className="panel-heading">
                <div><p className="eyebrow">TEMPLATE REPOSITORY</p><h2>{t("repo.addTitle")}</h2></div>
                <button className="small" onClick={() => setShowAddRepo(false)}>{t("close")}</button>
              </div>
              <p className="muted">{t("repo.addHint")}</p>
              <label>{t("repo.url")}
                <input value={newRepoUrl} onChange={(e) => setNewRepoUrl(e.target.value)} placeholder={t("repo.urlPlaceholder")} />
              </label>
              <label>{t("repo.branch")}
                <input value={newRepoBranch} onChange={(e) => setNewRepoBranch(e.target.value)} />
              </label>
              <label>{t("repo.localPath")}
                <input value={newRepoPath} onChange={(e) => setNewRepoPath(e.target.value)} />
              </label>
              {matchedAliases.length > 1 && (
                <label>{t("repo.sshAlias")}
                  <select value={effectiveAlias} onChange={(e) => setSelectedAlias(e.target.value)}>
                    <option value="">{t("repo.sshAliasHttps")}</option>
                    {matchedAliases.map((item) => <option key={item.alias} value={item.alias}>{item.alias} → {item.hostname}</option>)}
                  </select>
                </label>
              )}
              {effectiveAlias && <p className="muted">{t("repo.sshAliasUsing").replace("{alias}", effectiveAlias)}</p>}
              <button className="primary" disabled={busy || !newRepoUrl.trim()}
                onClick={() => {
                  const raw = newRepoUrl.trim();
                  const slug = parseRepoSlug(raw);
                  // 开源仓库（官方 Gitee/GitHub）直接用 HTTPS；非开源且匹配到唯一别名时代用户改 SSH。
                  const openSource = OFFICIAL_TEMPLATE_REPOSITORY.includes(inputSlug?.host ?? "@@") ||
                    (slug?.host === "github.com" && slug.owner === "chatterzhao") ||
                    (slug?.host === "gitee.com" && slug.owner === "zhaoquan");
                  const url = !openSource && effectiveAlias && slug
                    ? `git@${effectiveAlias}:${slug.owner}/${slug.repo}.git`
                    : raw;
                  void addRepo(url, newRepoBranch.trim() || "main", newRepoPath.trim());
                  setShowAddRepo(false);
                  setSelectedAlias("");
                }}>
                {t("repo.clone")}
              </button>
            </section>
          </div>
        )}

        {prompt && (
          <PromptModal
            config={prompt.config} lang={lang} busy={busy}
            onConfirm={(value) => { const resolve = prompt.resolve; setPrompt(null); resolve(value); }}
            onCancel={() => { const resolve = prompt.resolve; setPrompt(null); resolve(null); }}
          />
        )}

        {inspect && view === "canvas" && (
          <NodeInspector
            target={inspect} drift={drift} file={file} fileDirty={fileDirty} busy={busy} lang={lang}
            engines={["auto", "podman", "docker", "kiri"]} engine={buildEngine} onEngine={setBuildEngine}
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
            onSync={syncCustom}
            onCommitMessage={setCommitMessage}
            onSnapshot={snapshotOnly}
            onImportRoot={importRoot}
            onRebuild={build}
            onDeleteCustom={(name) => void deleteCustom(name)}
          />
        )}

        {lines.length > 0 && (
          <section className="panel output-panel">
            <div className="panel-heading">
              <div><p className="eyebrow">OPERATIONS</p><h2>{t("output.title")}</h2></div>
              {busy && operationRef.current && (
                <button className="secondary" onClick={() => void invoke("cancel_operation", { operationId: operationRef.current })}>{t("output.cancel")}</button>
              )}
            </div>
            <pre className="output" ref={outputRef}>{lines.map((line, i) => <span key={i} className={line.stream}>{line.text}{"\n"}</span>)}</pre>
          </section>
        )}
      </section>

      {terminalOpen && project && (
        <section className="terminal-drawer">
          <div className="terminal-toolbar">
            <strong>{t("nav.terminal")}</strong>
            <div className="terminal-tabs">
              {tabs.map((tab) => (
                <button key={tab.id} className={tab.id === activeTab?.id ? "active" : ""} onClick={() => setActiveTabId(tab.id)}>{tab.label}</button>
              ))}
            </div>
            <button onClick={() => addTerminal()}>+</button>
            {activeTab && <button onClick={() => {
              setTabs((current) => current.filter((tab) => tab.id !== activeTab.id));
              terminalWriters.current.delete(activeTab.id);
            }}>{t("terminal.closeTab")}</button>}
            <button onClick={() => setTerminalOpen(false)}>{t("terminal.hide")}</button>
          </div>
          {activeTab && <TerminalPanel key={activeTab.id} cwd={activeTab.cwd} command={activeTab.command} theme={theme}
            onReady={(writer) => terminalWriters.current.set(activeTab.id, writer)} />}
        </section>
      )}
    </main>
  );
}
