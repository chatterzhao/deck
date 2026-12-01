import type { ReactNode } from "react";
import type { Resource, ResourceFile, TemplateSource, ValuePoint } from "./domain";
import { buildStatusLabel, formatBytes, repositoryLabel } from "./domain";

/**
 * 模板仓库面板：Deck 的核心价值入口。
 * 展示配置来自哪个仓库、是否官方、git 管理状态，并提供同步与切换操作。
 */
export function TemplateSourcePanel({
  source,
  repoInput,
  branchInput,
  busy,
  sourceBusy,
  onRepoInput,
  onBranchInput,
  onSync,
  onConfig,
  onSwitch,
}: {
  source: TemplateSource;
  repoInput: string;
  branchInput: string;
  busy: boolean;
  sourceBusy: boolean;
  onRepoInput: (value: string) => void;
  onBranchInput: (value: string) => void;
  onSync: () => void;
  onConfig: () => void;
  onSwitch: () => void;
}) {
  return (
    <section className="panel source-panel">
      <div className="panel-heading">
        <div>
          <p className="eyebrow">CONFIG SOURCE · Deck 的核心</p>
          <h2>模板仓库</h2>
          <p className="muted">配置来自 git 仓库，不锁死在某个项目或工具里。换仓库即换整套环境配置来源。</p>
        </div>
        <span className={source.official ? "badge source-official" : "badge source-custom"}>
          {source.official ? "官方仓库" : "自有仓库"}
        </span>
      </div>

      <div className="source-current">
        <div className="source-field">
          <span className="source-label">当前仓库</span>
          <strong title={source.repository}>{repositoryLabel(source.repository)}</strong>
          <code>{source.repository}</code>
        </div>
        <div className="source-field">
          <span className="source-label">分支</span>
          <strong>{source.branch}</strong>
        </div>
        <div className="source-field">
          <span className="source-label">自动更新 / 缓存</span>
          <strong>{source.autoUpdate ? "开启" : "关闭"} · {source.cacheTtl}</strong>
        </div>
        <div className="source-field">
          <span className="source-label">本地配置</span>
          <strong>{source.configured ? "已初始化" : "使用默认值"}</strong>
        </div>
      </div>

      <div className="source-actions">
        <button className="primary" disabled={busy} onClick={onSync}>同步模板</button>
        <button className="secondary" disabled={busy} onClick={onConfig}>查看仓库配置</button>
      </div>

      <details className="source-switch">
        <summary>切换到自己的模板仓库</summary>
        <p className="muted">填入团队自己的 git 仓库地址与分支，保存后同步一次即可从新仓库拉取配置。</p>
        <div className="source-switch-form">
          <label>仓库地址
            <input value={repoInput} onChange={(event) => onRepoInput(event.target.value)} placeholder="https://gitee.com/your-team/env-templates.git" />
          </label>
          <label>分支
            <input value={branchInput} onChange={(event) => onBranchInput(event.target.value)} placeholder="main" />
          </label>
          <button className="secondary" disabled={sourceBusy} onClick={onSwitch}>
            {sourceBusy ? "保存中…" : "保存并切换"}
          </button>
        </div>
      </details>
    </section>
  );
}

/** 把 Deck "是什么 / 能做什么 / 为什么值得用" 讲清楚，避免只堆功能按钮。 */
export function ValueStrip({ points }: { points: ValuePoint[] }) {
  return (
    <section className="value-strip">
      {points.map((point) => (
        <article className="value-card" key={point.title}>
          <h3>{point.title}</h3>
          <p>{point.detail}</p>
        </article>
      ))}
    </section>
  );
}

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
