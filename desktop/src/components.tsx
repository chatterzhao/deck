import { useEffect, useRef, useState, type ReactNode } from "react";
import type { Resource, ResourceFile } from "./domain";
import { buildStatusLabel, formatBytes } from "./domain";
import { translate, type Lang } from "./i18n";
import { normalizeName, type PromptConfig } from "./prompt";

export function LayerSection({
  eyebrow,
  title,
  description,
  count,
  children,
}: {
  eyebrow: string;
  title: string;
  description: string;
  count: number;
  children: ReactNode;
}) {
  return (
    <section className="layer-section">
      <header className="layer-heading">
        <div>
          <p className="eyebrow">{eyebrow}</p>
          <h2>{title}</h2>
          <p className="layer-description">{description}</p>
        </div>
        <span className="layer-count">{count}</span>
      </header>
      <div className="layer-body">{children}</div>
    </section>
  );
}

export function ResourceCard({
  resource,
  expanded,
  onToggle,
  extraBadges = [],
  children,
}: {
  resource: Resource;
  expanded: boolean;
  onToggle: () => void;
  extraBadges?: string[];
  children: ReactNode;
}) {
  const badges = [
    buildStatusLabel(resource.buildStatus),
    resource.complete ? "配置完整" : "缺少文件",
    ...extraBadges.map((tag) => `tag: ${tag}`),
  ];
  if (resource.containerName) badges.push(resource.containerName);

  return (
    <article className={`resource-card ${expanded ? "expanded" : ""}`}>
      <button className="resource-header" onClick={onToggle} aria-expanded={expanded}>
        <span className="chevron">{expanded ? "▾" : "▸"}</span>
        <span className="resource-name">{resource.name}</span>
        <span className="badges">
          {badges.map((badge) => (
            <span className="badge" key={badge}>{badge}</span>
          ))}
        </span>
      </button>
      {expanded && <div className="resource-detail">{children}</div>}
    </article>
  );
}

export function FileList({
  files,
  selected,
  onSelect,
  lang = "zh-CN",
}: {
  files: ResourceFile[];
  selected: string | null;
  onSelect: (name: string) => void;
  lang?: Lang;
}) {
  if (files.length === 0) {
    return <p className="muted">{translate(lang, "file.empty")}</p>;
  }

  return (
    <ul className="file-list">
      {files.map((file) => (
        <li key={file.name}>
          <button
            className={selected === file.name ? "file-item active" : "file-item"}
            onClick={() => onSelect(file.name)}
          >
            <span>{file.name}</span>
            <small>{formatBytes(file.size)}</small>
          </button>
        </li>
      ))}
    </ul>
  );
}

/** 应用内命名弹窗：替代 Tauri WKWebView 不支持的 window.prompt。 */
export function PromptModal({
  config,
  lang,
  busy,
  onConfirm,
  onCancel,
}: {
  config: PromptConfig;
  lang: Lang;
  busy: boolean;
  onConfirm: (value: string) => void;
  onCancel: () => void;
}) {
  const [raw, setRaw] = useState(config.defaultValue ?? "");
  const { value, issue } = normalizeName(raw);
  const inputRef = useRef<HTMLInputElement>(null);
  useEffect(() => {
    inputRef.current?.focus();
    inputRef.current?.select();
  }, []);

  const submit = () => { if (!issue && !busy) onConfirm(value); };
  const cancel = () => { if (!busy) onCancel(); };

  return (
    <div className="modal-backdrop" onMouseDown={(event) => { if (event.target === event.currentTarget) cancel(); }}>
      <section className="modal prompt-modal" role="dialog" aria-modal="true" aria-label={config.title}
        onKeyDown={(event) => { if (event.key === "Escape") { event.preventDefault(); cancel(); } }}>
        <div className="panel-heading">
          <div><p className="eyebrow">DECK</p><h2>{config.title}</h2></div>
          <button className="small" onClick={cancel}>{translate(lang, "close")}</button>
        </div>
        {config.description && <p className="muted">{config.description}</p>}
        <label>{config.label ?? translate(lang, "prompt.nameLabel")}
          <input ref={inputRef} value={raw} placeholder={config.placeholder}
            onChange={(event) => setRaw(event.target.value)}
            onKeyDown={(event) => {
              if (event.key === "Enter") { event.preventDefault(); submit(); }
              if (event.key === "Escape") { event.preventDefault(); cancel(); }
            }} />
        </label>
        {issue && <p className="warn-text">{translate(lang, `prompt.${issue}`)}</p>}
        <div className="prompt-actions">
          <button className="secondary" onClick={cancel}>{translate(lang, "cancel")}</button>
          <button className="primary" disabled={busy || Boolean(issue)} onClick={submit}>
            {config.confirmLabel ?? translate(lang, "confirm")}
          </button>
        </div>
      </section>
    </div>
  );
}

export function FileEditor({
  value,
  dirty,
  readOnly,
  onChange,
  onSave,
  lang = "zh-CN",
}: {
  value: string;
  dirty: boolean;
  readOnly: boolean;
  onChange: (value: string) => void;
  onSave: () => void;
  lang?: Lang;
}) {
  return (
    <div className="file-editor">
      <div className="file-editor-bar">
        <span>{translate(lang, readOnly ? "file.readonly" : dirty ? "file.unsaved" : "file.saved")}</span>
        {!readOnly && (
          <button className="primary small" disabled={!dirty} onClick={onSave}>
            {translate(lang, "save")}
          </button>
        )}
      </div>
      <textarea
        value={value}
        readOnly={readOnly}
        spellCheck={false}
        onChange={(event) => onChange(event.target.value)}
      />
    </div>
  );
}
