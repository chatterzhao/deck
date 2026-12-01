import type { ReactNode } from "react";
import type { Resource, ResourceFile } from "./domain";
import { buildStatusLabel, formatBytes } from "./domain";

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
}: {
  files: ResourceFile[];
  selected: string | null;
  onSelect: (name: string) => void;
}) {
  if (files.length === 0) {
    return <p className="muted">该配置没有可浏览的文件。</p>;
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

export function FileEditor({
  value,
  dirty,
  readOnly,
  onChange,
  onSave,
}: {
  value: string;
  dirty: boolean;
  readOnly: boolean;
  onChange: (value: string) => void;
  onSave: () => void;
}) {
  return (
    <div className="file-editor">
      <div className="file-editor-bar">
        <span>{readOnly ? "只读快照" : dirty ? "未保存" : "已保存"}</span>
        {!readOnly && (
          <button className="primary small" disabled={!dirty} onClick={onSave}>
            保存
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

export function TerminalHint({
  command,
  onSend,
}: {
  command: string;
  onSend: () => void;
}) {
  return (
    <div className="terminal-hint">
      <div>
        <strong>需在终端执行</strong>
        <p>Deck CLI 未封装此操作，桌面端不代为执行。</p>
      </div>
      <code>{command}</code>
      <button className="secondary" onClick={onSend}>发送到终端</button>
    </div>
  );
}
