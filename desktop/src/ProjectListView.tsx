import { useCallback, useEffect, useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import { open } from "@tauri-apps/plugin-dialog";
import type { Snapshot } from "./domain";
import { translate, type Lang } from "./i18n";

type Props = {
  paths: string[];
  activePath: string | null;
  lang: Lang;
  busy: boolean;
  onOpenProject: (path: string) => void;
  onOpenConfig: (path: string, customName: string) => void;
  onAdopt: (directory: string, name: string) => Promise<boolean>;
  onOpenProjectDialog: () => void;
  onTracking: (path: string) => Promise<{ total: number; drifted: number }>;
};

type Tracking = { total: number; drifted: number };
type ProjectEntry = { path: string; name: string; snapshot: Snapshot | null; tracking: Tracking | null; error?: string };
type DiscoveredConfig = {
  directory: string; files: string[]; completeness: string; suggestedName: string;
};

/** 项目资产视图：浏览各项目 .deck，发现并纳入已有容器配置。 */
export default function ProjectListView(props: Props) {
  const { paths, activePath, lang, busy, onOpenProject, onOpenConfig, onAdopt, onOpenProjectDialog, onTracking } = props;
  const t = (key: string, vars?: Record<string, string>) => translate(lang, key, vars);
  const [entries, setEntries] = useState<ProjectEntry[]>([]);
  const [discovered, setDiscovered] = useState<DiscoveredConfig[]>([]);
  const [discoverEmpty, setDiscoverEmpty] = useState(false);
  const [discovering, setDiscovering] = useState(false);
  const [adoptedDirs, setAdoptedDirs] = useState<string[]>([]);

  useEffect(() => {
    let cancelled = false;
    void Promise.all(paths.map(async (path) => {
      const name = path.split(/[\\/]/).filter(Boolean).at(-1) ?? path;
      try {
        const [snapshot, tracking] = await Promise.all([
          invoke<Snapshot>("scan_project", { root: path }),
          onTracking(path),
        ]);
        return { path, name, snapshot, tracking };
      } catch (error) {
        return { path, name, snapshot: null, tracking: null, error: String(error) };
      }
    })).then((result) => { if (!cancelled) setEntries(result); });
    return () => { cancelled = true; };
  }, [paths, onTracking]);

  const runDiscover = useCallback(async (root: string) => {
    setDiscovering(true);
    try {
      const groups = await invoke<DiscoveredConfig[]>("discover_configs", { root, deep: true });
      const visible = groups.filter((g) => !adoptedDirs.includes(g.directory));
      setDiscovered(visible);
      setDiscoverEmpty(visible.length === 0);
    } catch {
      setDiscovered([]);
      setDiscoverEmpty(true);
    } finally {
      setDiscovering(false);
    }
  }, [adoptedDirs]);

  const pickDirectory = async () => {
    const selected = await open({ directory: true, multiple: false, directoryTitle: t("projects.discoverPick") });
    if (typeof selected === "string") await runDiscover(selected);
  };

  const adopt = async (group: DiscoveredConfig) => {
    // 只有用户确认命名并真正发起纳入后才移除条目；取消时保留，避免被迫重新扫描。
    if (!await onAdopt(group.directory, group.suggestedName)) return;
    setAdoptedDirs((current) => [...current, group.directory]);
    setDiscovered((current) => current.filter((g) => g.directory !== group.directory));
  };

  return (
    <div className="project-list-view">
      <div className="canvas-toolbar">
        <div>
          <p className="eyebrow">DECK · PROJECTS</p>
          <h1>{t("projects.title")}</h1>
          <p className="muted">{t("projects.subtitle")}</p>
        </div>
        <div className="canvas-actions">
          <button className="primary small" onClick={onOpenProjectDialog}>{t("openProject")}</button>
          <button className="secondary" disabled={discovering} onClick={() => void pickDirectory()}>
            {t("projects.discover")}
          </button>
        </div>
      </div>

      {(discovered.length > 0 || discoverEmpty) && (
        <section className="panel discover-panel">
          <div className="panel-heading">
            <div><p className="eyebrow">DISCOVERED</p><h2>{t("projects.discover")}</h2></div>
          </div>
          <p className="hint">{t("projects.discoverHint")}</p>
          {discoverEmpty && <p className="muted">{t("projects.discoverEmpty")}</p>}
          <div className="discover-list">
            {discovered.map((group) => (
              <div className="discover-item" key={group.directory}>
                <div>
                  <div className="discover-item-title">
                    <strong>{group.suggestedName}</strong>
                    <span className={`badge-readonly ${group.completeness === "complete" ? "badge-complete" : ""}`}>
                      {t(group.completeness === "complete" ? "projects.complete" : "projects.partial")}
                    </span>
                  </div>
                  <p className="muted" title={group.directory}>{group.directory}</p>
                  <p className="hint">{group.files.join(" · ")}</p>
                </div>
                <button className="small primary" disabled={busy} onClick={() => void adopt(group)}>
                  {t("projects.adopt")}
                </button>
              </div>
            ))}
          </div>
        </section>
      )}

      {entries.length === 0 ? (
        <p className="muted">{t("projects.empty")}</p>
      ) : (
        <div className="project-cards">
          {entries.map((entry) => {
            const customs = entry.snapshot?.custom ?? [];
            const images = entry.snapshot?.images ?? [];
            return (
              <section className="panel project-card" key={entry.path}>
                <div className="panel-heading">
                  <div>
                    <h2>{entry.name}</h2>
                    <p className="muted" title={entry.path}>{entry.path}</p>
                  </div>
                  <div className="project-card-actions">
                    <button className="small" disabled={discovering} onClick={() => void runDiscover(entry.path)}>
                      {t("projects.discover")}
                    </button>
                    <span className="badge-readonly">{t("projects.readonly")}</span>
                  </div>
                </div>
                {entry.error ? (
                  <p className="warn-text">{entry.error}</p>
                ) : (
                  <>
                    <dl className="inspect-facts">
                      <div><dt>{t("projects.path")}</dt><dd><code>{entry.path}/.deck</code></dd></div>
                      <div><dt>{t("projects.customCount")}</dt><dd>{customs.length}</dd></div>
                      <div><dt>{t("projects.imageCount")}</dt><dd>{images.length}</dd></div>
                      <div><dt>{t("projects.tracking")}</dt><dd>
                        {entry.tracking && entry.tracking.total > 0
                          ? t("projects.trackingCounts", { total: String(entry.tracking.total), drifted: String(entry.tracking.drifted) })
                          : t("projects.trackingNone")}
                      </dd></div>
                    </dl>
                    {customs.length > 0 && (
                      <div className="project-configs">
                        {customs.map((custom) => (
                          <button key={custom.name} className="small" disabled={busy}
                            onClick={() => onOpenConfig(entry.path, custom.name)}>
                            {t("projects.openConfig")}: {custom.name}
                          </button>
                        ))}
                      </div>
                    )}
                    <button className="small" onClick={() => onOpenProject(entry.path)}>
                      {activePath === entry.path ? "✓" : "→"} {entry.name}
                    </button>
                  </>
                )}
              </section>
            );
          })}
        </div>
      )}
    </div>
  );
}
