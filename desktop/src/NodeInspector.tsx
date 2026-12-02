import { useState } from "react";
import { translate, type Lang } from "./i18n";
import type { Resource } from "./domain";
import type { Repo, RepoTemplate } from "./repository";
import { canEditRepo } from "./repository";
import type { CustomLineage } from "./lineage";
import { lineageBadge } from "./lineage";
import type { ProjectDrift, DriftReport } from "./repository";
import { FileList, FileEditor } from "./components";

export type InspectTarget =
  | { kind: "repo"; repo: Repo }
  | { kind: "template"; template: RepoTemplate }
  | { kind: "custom"; custom: Resource; lineage: CustomLineage | null }
  | { kind: "image"; image: Resource; drift: DriftReport | null }
  | { kind: "container"; image: Resource };

export type FileView = { name: string; content: string; editable: boolean };

type Props = {
  target: InspectTarget;
  lang: Lang;
  drift: ProjectDrift | null;
  file: FileView | null;
  fileDirty: boolean;
  busy: boolean;
  engines: string[];
  engine: string;
  onEngine: (value: string) => void;
  commitMessage: string;
  changes: string[];
  onClose: () => void;
  onSelectFile: (name: string) => void;
  onFileChange: (value: string) => void;
  onSaveFile: () => void;
  onDerive: (name: string) => void;
  onBuild: (name: string) => void;
  onSnapshot: (name: string) => void;
  onImportRoot: () => void;
  onStart: (name: string) => void;
  onLifecycle: (action: "stop" | "restart" | "logs", name: string) => void;
  onShell: (name: string) => void;
  onPull: (id: string) => void;
  onCommitTemplate: (id: string, template: string, message: string, push: boolean) => void;
  onGitRefresh: (name: string) => void;
  onGitCommit: (name: string, message: string) => void;
  onGitPush: () => void;
  onCommitMessage: (value: string) => void;
  onRebuild: (name: string) => void;
  onDeleteCustom: (name: string) => void;
};

/** 画布节点的统一详情面板：一个节点 = 一个聚焦的工作区，不再有多个视图来回切换。 */
export default function NodeInspector(props: Props) {
  const { target, file, fileDirty, busy, lang, engines, engine, onEngine } = props;
  const t = (key: string) => translate(lang, key);
  const [deriveName, setDeriveName] = useState(target.kind === "template" ? target.template.name : "");
  const [templateMessage, setTemplateMessage] = useState("");

  return (
    <aside className="inspector">
      <div className="inspector-head">
        <div>
          <p className="eyebrow">{t(`node.${target.kind}`)}</p>
          <h2>{titleOf(target)}</h2>
        </div>
        <button className="small" onClick={props.onClose}>{t("close")}</button>
      </div>

      <div className="inspector-body">
        {target.kind === "repo" && <RepoDetail repo={target.repo} busy={busy} lang={lang} onPull={props.onPull} />}
        {target.kind === "template" && (
          <TemplateDetail
            template={target.template} busy={busy} lang={lang}
            deriveName={deriveName} onDeriveName={setDeriveName}
            onDerive={props.onDerive} file={file}
            onSelectFile={props.onSelectFile}
            message={templateMessage} onMessage={setTemplateMessage}
            onCommit={props.onCommitTemplate}
          />
        )}
        {target.kind === "custom" && (
          <CustomDetail
            custom={target.custom} lineage={target.lineage} busy={busy} lang={lang}
            engines={engines} engine={engine} onEngine={onEngine}
            file={file} fileDirty={fileDirty}
            onSelectFile={props.onSelectFile} onFileChange={props.onFileChange}
            onSaveFile={props.onSaveFile} onBuild={props.onBuild} onSnapshot={props.onSnapshot} onImportRoot={props.onImportRoot}
            onDelete={props.onDeleteCustom}
            changes={props.changes} commitMessage={props.commitMessage}
            onCommitMessage={props.onCommitMessage}
            onGitRefresh={props.onGitRefresh} onGitCommit={props.onGitCommit}
            onGitPush={props.onGitPush}
          />
        )}
        {target.kind === "image" && (
          <ImageDetail image={target.image} drift={target.drift} busy={busy} lang={lang}
            file={file} onSelectFile={props.onSelectFile} onRebuild={props.onRebuild} />
        )}
        {target.kind === "container" && (
          <ContainerDetail image={target.image} busy={busy} lang={lang}
            onLifecycle={props.onLifecycle} onShell={props.onShell} />
        )}
      </div>
    </aside>
  );
}

function titleOf(target: InspectTarget): string {
  switch (target.kind) {
    case "repo": return target.repo.repository;
    case "template": return target.template.name;
    case "custom": return target.custom.name;
    case "image": return target.image.name;
    case "container": return target.image.containerName ?? target.image.name;
  }
}

function RepoDetail({ repo, busy, lang, onPull }: { repo: Repo; busy: boolean; lang: Lang; onPull: (id: string) => void }) {
  const t = (key: string) => translate(lang, key);
  return (
    <>
      <dl className="inspect-facts">
        <div><dt>标识</dt><dd>{repo.id}</dd></div>
        <div><dt>分支</dt><dd>{repo.branch}</dd></div>
        <div><dt>本地路径</dt><dd>{repo.path}</dd></div>
        <div><dt>模板数</dt><dd>{repo.templateCount}</dd></div>
        <div><dt>状态</dt><dd>{repo.official ? "官方 · 只读" : "自有 · 可编辑"}</dd></div>
      </dl>
      <button className="primary small" disabled={busy} onClick={() => onPull(repo.id)}>拉取最新模板</button>
      {repo.error && <p className="warn-text">{repo.error}</p>}
      <p className="muted">模板在画布上显示为节点，点击可查看文件并从它派生 Custom。</p>
    </>
  );
}

function TemplateDetail({ template, busy, lang, deriveName, onDeriveName, onDerive, file, onSelectFile, message, onMessage, onCommit }: {
  template: RepoTemplate; busy: boolean; lang: Lang;
  deriveName: string; onDeriveName: (v: string) => void; onDerive: (name: string) => void;
  file: FileView | null; onSelectFile: (name: string) => void;
  message: string; onMessage: (v: string) => void;
  onCommit: (id: string, template: string, message: string, push: boolean) => void;
}) {
  const t = (key: string) => translate(lang, key);
  return (
    <>
      <p className="muted">模板每次从仓库同步，不能直接编辑。派生到项目的 Custom 后即可修改。</p>
      <p className="detail-title">派生为 Custom</p>
      <div className="inspect-row">
        <input value={deriveName} onChange={(e) => onDeriveName(e.target.value)} placeholder="自定义名称" />
        <button className="primary small" disabled={busy || !deriveName.trim()} onClick={() => onDerive(deriveName.trim())}>派生</button>
      </div>
      <p className="hint">默认沿用模板名；想复制多份就改成不同名字。</p>
      <p className="detail-title">模板文件（只读）</p>
      <FileList files={template.files} selected={file?.name ?? null} onSelect={onSelectFile} />
      {file && <FileEditor value={file.content} dirty={false} readOnly onChange={() => {}} onSave={() => {}} />}
    </>
  );
}

function CustomDetail({ custom, lineage, busy, lang, engines, engine, onEngine, file, fileDirty, onSelectFile, onFileChange, onSaveFile, onBuild, onSnapshot, onImportRoot, onDelete, changes, commitMessage, onCommitMessage, onGitRefresh, onGitCommit, onGitPush }: {
  custom: Resource; lineage: CustomLineage | null; busy: boolean; lang: Lang;
  engines: string[]; engine: string; onEngine: (value: string) => void;
  file: FileView | null; fileDirty: boolean;
  onSelectFile: (name: string) => void; onFileChange: (v: string) => void; onSaveFile: () => void;
  onBuild: (name: string) => void; onSnapshot: (name: string) => void; onImportRoot: () => void; onDelete: (name: string) => void;
  changes: string[]; commitMessage: string; onCommitMessage: (v: string) => void;
  onGitRefresh: (name: string) => void; onGitCommit: (name: string, message: string) => void;
  onGitPush: () => void;
}) {
  const t = (key: string) => translate(lang, key);
  const badge = lineageBadge(lineage);
  return (
    <>
      <div className={`inspect-badge badge-${badge.kind}`}>{badge.text}</div>
      {lineage?.source?.template && <p className="hint">来源模板：{lineage.source.template}</p>}
      <p className="detail-title">配置文件</p>
      <FileList files={custom.files} selected={file?.name ?? null} onSelect={onSelectFile} />
      {file?.editable && (
        <FileEditor value={file.content} dirty={fileDirty} readOnly={false}
          onChange={onFileChange} onSave={onSaveFile} />
      )}
      <p className="detail-title">{t("build.engine")}</p>
      <select value={engine} onChange={(e) => onEngine(e.target.value)}>
        {engines.map((item) => <option key={item} value={item}>{item}</option>)}
      </select>
      <div className="inspect-row gap">
        <button className="primary small" disabled={busy} onClick={() => onBuild(custom.name)}>一步到位：构建并启动 →</button>
        <button className="small" disabled={busy} title={t("build.snapshotHint")} onClick={() => onSnapshot(custom.name)}>{t("build.snapshotOnly")}</button>
        <button className="small" disabled={busy} title={t("image.importRootHint")} onClick={onImportRoot}>{t("image.importRoot")}</button>
        <button className="danger small" disabled={busy} onClick={() => onDelete(custom.name)}>删除</button>
      </div>

      <p className="detail-title">项目 git</p>
      <div className="inspect-row">
        <input value={commitMessage} onChange={(e) => onCommitMessage(e.target.value)} placeholder="提交信息" />
        <button className="small" disabled={busy} onClick={() => onGitRefresh(custom.name)}>查看变更</button>
      </div>
      {changes.length > 0 && <ul className="inspect-changes">{changes.map((line, i) => <li key={i}>{line}</li>)}</ul>}
      <div className="inspect-row gap">
        <button className="small" disabled={busy || !commitMessage.trim()} onClick={() => onGitCommit(custom.name, commitMessage.trim())}>提交</button>
        <button className="small" disabled={busy} onClick={onGitPush}>推送</button>
      </div>
    </>
  );
}

function ImageDetail({ image, drift, busy, lang, file, onSelectFile, onRebuild }: {
  image: Resource; drift: DriftReport | null; busy: boolean; lang: Lang;
  file: FileView | null; onSelectFile: (name: string) => void; onRebuild: (name: string) => void;
}) {
  const t = (key: string) => translate(lang, key);
  const drifted = drift?.hasDrift || Boolean(drift?.error);
  return (
    <>
      <div className="inspect-badge badge-readonly">{t("image.readonlyTitle")}</div>
      {drifted ? (
        <div className="inspect-badge badge-modified">配置已变更 · 当前容器仍是旧配置</div>
      ) : (
        <div className="inspect-badge badge-same">与来源 Custom 一致</div>
      )}
      <p className="muted">{t("image.readonlyDesc")}</p>
      <dl className="inspect-facts">
        <div><dt>来源</dt><dd>{image.sourceConfig?.split(/[\\/]/).pop() ?? "未知"}</dd></div>
        <div><dt>构建时间</dt><dd>{image.createdAt ?? "未知"}</dd></div>
        <div><dt>状态</dt><dd>{image.buildStatus ?? "未知"}</dd></div>
        <div><dt>{t("containers.engine")}</dt><dd>{image.engine ?? "auto"}</dd></div>
      </dl>
      <p className="detail-title">快照文件（只读）</p>
      <FileList files={image.files} selected={file?.name ?? null} onSelect={onSelectFile} />
      {file && <FileEditor value={file.content} dirty={false} readOnly onChange={() => {}} onSave={() => {}} />}
      <button className="primary small" disabled={busy} onClick={() => onRebuild(image.sourceConfig?.split(/[\\/]/).pop() ?? "")}>重新构建新快照</button>
      {drifted && <p className="hint">旧快照保留可回滚；不会覆盖现有快照。</p>}
    </>
  );
}

function ContainerDetail({ image, busy, lang, onLifecycle, onShell }: {
  image: Resource; busy: boolean; lang: Lang;
  onLifecycle: (action: "stop" | "restart" | "logs", name: string) => void;
  onShell: (name: string) => void;
}) {
  const t = (key: string) => translate(lang, key);
  return (
    <>
      <div className={`inspect-badge ${image.buildStatus === "Running" ? "badge-same" : "badge-independent"}`}>
        {image.buildStatus ?? "状态未知"}
      </div>
      <p className="muted">容器由 images 快照启动，项目根目录挂载到 /workspace。</p>
      <div className="inspect-actions">
        <button className="small" disabled={busy} onClick={() => onLifecycle("stop", image.name)}>停止</button>
        <button className="small" disabled={busy} onClick={() => onLifecycle("restart", image.name)}>重启</button>
        <button className="small" disabled={busy} onClick={() => onLifecycle("logs", image.name)}>日志</button>
        <button className="small" disabled={busy} onClick={() => onShell(image.name)}>Shell</button>
      </div>
    </>
  );
}
