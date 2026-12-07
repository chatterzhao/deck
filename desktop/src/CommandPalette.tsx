import { useEffect, useMemo, useRef, useState } from "react";
import { translate, type Lang } from "./i18n";

export type PaletteAction = {
  id: string;
  label: string;
  hint?: string;
  run: () => void;
};

/** 命令面板：把分散在各视图的高频操作集中到一个可搜索、纯键盘的入口。 */
export default function CommandPalette({
  lang,
  actions,
  onClose,
}: {
  lang: Lang;
  actions: PaletteAction[];
  onClose: () => void;
}) {
  const t = (key: string) => translate(lang, key);
  const [query, setQuery] = useState("");
  const [active, setActive] = useState(0);
  const inputRef = useRef<HTMLInputElement>(null);

  const matches = useMemo(() => {
    const needle = query.trim().toLowerCase();
    if (!needle) return actions;
    return actions.filter((action) =>
      action.label.toLowerCase().includes(needle) || action.hint?.toLowerCase().includes(needle));
  }, [actions, query]);

  useEffect(() => { inputRef.current?.focus(); }, []);
  useEffect(() => { setActive(0); }, [query]);

  const choose = (action: PaletteAction | undefined) => {
    if (!action) return;
    onClose();
    action.run();
  };

  return (
    <div className="modal-backdrop" onMouseDown={(event) => { if (event.target === event.currentTarget) onClose(); }}>
      <section className="modal palette-modal" role="dialog" aria-modal="true" aria-label={t("palette.title")}
        onKeyDown={(event) => {
          if (event.key === "Escape") { event.preventDefault(); onClose(); }
          if (event.key === "ArrowDown") { event.preventDefault(); setActive((i) => Math.min(i + 1, matches.length - 1)); }
          if (event.key === "ArrowUp") { event.preventDefault(); setActive((i) => Math.max(i - 1, 0)); }
          if (event.key === "Enter") { event.preventDefault(); choose(matches[active]); }
        }}>
        <div className="panel-heading">
          <div><p className="eyebrow">DECK</p><h2>{t("palette.title")}</h2></div>
          <button className="small" onClick={onClose}>{t("close")}</button>
        </div>
        <input ref={inputRef} value={query} placeholder={t("palette.placeholder")}
          onChange={(event) => setQuery(event.target.value)} />
        <div className="palette-results">
          {matches.length === 0 ? <p className="muted">{t("palette.empty")}</p> : matches.map((action, index) => (
            <button key={action.id} className={index === active ? "palette-item active" : "palette-item"}
              onMouseEnter={() => setActive(index)} onClick={() => choose(action)}>
              <strong>{action.label}</strong>
              {action.hint && <small>{action.hint}</small>}
            </button>
          ))}
        </div>
        <p className="hint">{t("palette.hint")}</p>
      </section>
    </div>
  );
}
