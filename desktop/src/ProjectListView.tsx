import { useEffect, useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import type { Snapshot } from "./domain";
import { translate, type Lang } from "./i18n";

type Props = {
  paths: string[];
  activePath: string | null;
  lang: Lang;
  busy: boolean;
  onOpenProject: (path: string) => void;
  onOpenConfig: (path: string, customName: string) => void;
};

type ProjectEntry = { path: string; name: string; snapshot: Snapshot | null; error?: string };

/** 项目列表：只读浏览各项目的 .deck，不提供任何编辑控件。 */
export default function ProjectListView(props: Props) {
  const { paths, activePath, lang, busy, onOpenProject, onOpenConfig } = props;
  const t = (key: string) => translate(lang, key);
  const [entries, setEntries] = useState<ProjectEntry[]>([]);

  useEffect(() => {
    let cancelled = false;
    void Promise.all(paths.map(async (path) => {
      try {
        const snapshot = await invoke<Snapshot>("scan_project", { root: path });
        return { path, name: path.split(/[\\/]/).filter(Boolean).at(-1) ?? path, snapshot };
      } catch (error) {
        return { path, name: path.split(/[\\/]/).filter(Boolean).at(-1) ?? path, snapshot: null, error: String(error) };
      }
    })).then((result) => { if (!cancelled) setEntries(result); });
    return () => { cancelled = true; };
  }, [paths]);

  return (
    <div className="project-list-view">
      <div className="canvas-toolbar">
        <div>
          <p className="eyebrow">DECK · READ ONLY</p>
          <h1>{t("projects.title")}</h1>
          <p className="muted">{t("projects.subtitle")}</p>
        </div>
      </div>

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
                  <span className="badge-readonly">{t("projects.readonly")}</span>
                </div>
                {entry.error ? (
                  <p className="warn-text">{entry.error}</p>
                ) : (
                  <>
                    <dl className="inspect-facts">
                      <div><dt>{t("projects.path")}</dt><dd><code>{entry.path}/.deck</code></dd></div>
                      <div><dt>{t("projects.customCount")}</dt><dd>{customs.length}</dd></div>
                      <div><dt>{t("projects.imageCount")}</dt><dd>{images.length}</dd></div>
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
