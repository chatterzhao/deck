import { useMemo, useState } from "react";
import type { Snapshot } from "./domain";
import { translate, type Lang } from "./i18n";

type Filter = "all" | "running" | "stopped" | "failed";

type Props = {
  snapshot: Snapshot | null;
  busy: boolean;
  lang: Lang;
  onStart: (name: string) => void;
  onStop: (name: string) => void;
  onRestart: (name: string) => void;
  onLogs: (name: string) => void;
  onFocus: (imageName: string) => void;
  onDelete: (container: string, image: string) => void;
};

/** kiri 风格容器列表：按项目分组，显示容器名 + images 快照名 + 状态 + 行内操作。 */
export default function ContainerListView(props: Props) {
  const { snapshot, busy, lang, onStart, onStop, onRestart, onLogs, onFocus, onDelete } = props;
  const t = (key: string) => translate(lang, key);
  const [filter, setFilter] = useState<Filter>("all");

  const groups = useMemo(() => {
    const items = (snapshot?.images ?? []).filter((image) => {
      const status = (image.buildStatus ?? "").toLowerCase();
      if (filter === "running") return status === "running";
      if (filter === "stopped") return status === "stopped" || status === "built";
      if (filter === "failed") return status === "failed";
      return true;
    });
    const projectName = snapshot?.root.split(/[\\/]/).pop() ?? t("containers.noContext");
    return [{ project: projectName, images: items }];
  }, [snapshot, filter, t]);

  return (
    <div className="container-list-view">
      <div className="canvas-toolbar">
        <div>
          <p className="eyebrow">DECK</p>
          <h1>{t("containers.title")}</h1>
          <p className="muted">{t("containers.subtitle")}</p>
        </div>
        <div className="filter-pills">
          {(["all", "running", "stopped", "failed"] as Filter[]).map((item) => (
            <button key={item} className={filter === item ? "pill active" : "pill"}
              onClick={() => setFilter(item)}>{t(item)}</button>
          ))}
        </div>
      </div>

      {groups.map((group) => (
        <section className="container-group" key={group.project}>
          <header className="container-group-head">
            <strong>{group.project}</strong>
            <span className="muted">{group.images.length}</span>
          </header>
          {group.images.length === 0 ? (
            <p className="muted">{t("containers.empty")}</p>
          ) : (
            <div className="container-rows">
              {group.images.map((image) => {
                const running = image.buildStatus === "Running";
                return (
                  <article className="container-row" key={image.name}>
                    <div className="container-row-main" onClick={() => onFocus(image.name)}>
                      <span className={`status-dot ${running ? "" : "bad"}`} />
                      <div className="container-row-name">
                        <strong>{image.containerName ?? image.name}</strong>
                        <small>{t("containers.image")}: {image.name} · {t("containers.engine")}: {image.engine ?? "auto"}</small>
                      </div>
                      <span className={running ? "badge-running" : "badge-stopped"}>
                        {image.buildStatus ? t(image.buildStatus.toLowerCase() === "running" ? "running" : "stopped") : t("unknown")}
                      </span>
                    </div>
                    <div className="container-row-actions">
                      <button className="small" disabled={busy || running} onClick={() => onStart(image.name)}>{t("start")}</button>
                      <button className="small" disabled={busy || !running} onClick={() => onStop(image.name)}>{t("stop")}</button>
                      <button className="small" disabled={busy} onClick={() => onRestart(image.name)}>{t("restart")}</button>
                      <button className="small" disabled={busy} onClick={() => onLogs(image.name)}>{t("logs")}</button>
                      <button className="small" disabled={busy} onClick={() => onFocus(image.name)}>{t("containers.viewConfig")}</button>
                      <button className="small" disabled={busy} onClick={() => onStart(image.name)}>{t("image.rebuildStart")}</button>
                      <button className="small danger" disabled={busy} onClick={() => onDelete(image.containerName ?? `deck_${image.name}`, image.name)}>{t("delete")}</button>
                    </div>
                  </article>
                );
              })}
            </div>
          )}
        </section>
      ))}
    </div>
  );
}
