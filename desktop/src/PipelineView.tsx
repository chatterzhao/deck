import { useState } from "react";
import type { ProjectDrift, Repo, RepoTemplate, TemplateFile } from "./repository";
import { canEditRepo, coreFilesOf, otherFilesOf } from "./repository";
import type { Snapshot } from "./domain";

export type PipelineProps = {
  repos: Repo[];
  activeRepo: Repo | null;
  templates: RepoTemplate[];
  snapshot: Snapshot | null;
  drift: ProjectDrift | null;
  busy: boolean;
  onSelectRepo: (id: string) => void;
  onAddRepo: (repository: string, branch: string, path: string) => void;
  onRefreshRepos: () => void;
  onSyncRepo: (id: string) => void;
  onUseTemplate: (template: string) => void;
  onCustomInit: () => void;
  onEditFile: (id: string, template: string, file: string) => void;
  onCommitTemplate: (id: string, template: string, message: string, push: boolean) => void;
  onBuild: (custom: string) => void;
  onStart: (image: string) => void;
  onShowDiff: (image: string) => void;
  onOpenProject: () => void;
};

const STAGE_LABELS = ["模板仓库", "Custom 配置", "Images 快照", "容器"];
const STAGE_HINTS = ["只读上游", "可编辑", "只读证据", "运行实例"];

/** 四阶段横向管道：让用户一眼看懂 Deck 的数据流。 */
export default function PipelineView(props: PipelineProps) {
  const {
    repos, activeRepo, templates, snapshot, drift, busy,
    onSelectRepo, onAddRepo, onRefreshRepos, onSyncRepo, onUseTemplate, onCustomInit,
    onEditFile, onCommitTemplate, onBuild, onStart, onShowDiff, onOpenProject,
  } = props;
  const [showAddRepo, setShowAddRepo] = useState(false);
  const [repoUrl, setRepoUrl] = useState("");
  const [repoBranch, setRepoBranch] = useState("main");
  const [repoPath, setRepoPath] = useState("");
  const [expandedTemplate, setExpandedTemplate] = useState<string | null>(null);
  const [selectedFile, setSelectedFile] = useState<{ template: string; file: string } | null>(null);
  const [commitMessage, setCommitMessage] = useState("");
  const [selectedCustom, setSelectedCustom] = useState<string | null>(null);

  const editable = canEditRepo(activeRepo);
  const drifts = drift?.snapshots.filter((item) => item.hasDrift || item.error) ?? [];

  return (
    <div className="pipeline-view">
      <section className="pipeline-head">
        <div>
          <p className="eyebrow">DECK · 容器配置编排</p>
          <h1>配置从仓库到容器</h1>
          <p className="muted">仓库复制为 Custom，Custom 构建成快照，快照拉起容器。箭头就是动作。</p>
        </div>
        <button className="primary" onClick={onOpenProject}>打开项目</button>
      </section>

      <div className="pipeline-stages">
        {STAGE_LABELS.map((label, index) => (
          <div className="pipeline-stage-wrap" key={label}>
            <div className={`pipeline-stage stage-${index}`}>
              <span className="stage-index">{index + 1}</span>
              <strong>{label}</strong>
              <small>{STAGE_HINTS[index]}</small>
            </div>
            {index < 3 && <div className={`stage-arrow arrow-${index}`} aria-hidden="true">→</div>}
          </div>
        ))}
      </div>

      <div className="pipeline-columns">
        {/* 阶段 1：模板仓库 */}
        <section className="pipeline-col col-source">
          <header className="col-head">
            <h2>模板仓库</h2>
            <div className="col-head-actions">
              <button className="small" disabled={busy} onClick={onRefreshRepos} title="重新读取 CLI 中的仓库列表">刷新</button>
              <button className="small" onClick={() => setShowAddRepo((value) => !value)}>＋ 仓库</button>
            </div>
          </header>

          {showAddRepo && (
            <div className="repo-add-form">
              <label>仓库地址
                <input value={repoUrl} onChange={(e) => setRepoUrl(e.target.value)} placeholder="https://gitee.com/your-team/env.git" />
              </label>
              <label>分支
                <input value={repoBranch} onChange={(e) => setRepoBranch(e.target.value)} />
              </label>
              <label>本地目录（可选）
                <input value={repoPath} onChange={(e) => setRepoPath(e.target.value)} placeholder="留空用 ~/.deck/repos" />
              </label>
              <p className="muted">templates/&lt;名称&gt;/&#123;Dockerfile, compose.yaml, .env&#125;</p>
              <button className="primary small" disabled={busy || !repoUrl.trim()}
                onClick={() => { onAddRepo(repoUrl.trim(), repoBranch.trim() || "main", repoPath.trim()); setShowAddRepo(false); }}>
                添加仓库
              </button>
            </div>
          )}

          <div className="repo-list">
            {repos.length === 0 && <p className="muted">尚无工作副本。添加官方或自有仓库开始。</p>}
            {repos.map((repo) => (
              <button key={repo.id}
                className={`repo-item ${activeRepo?.id === repo.id ? "active" : ""}`}
                onClick={() => onSelectRepo(repo.id)}>
                <span className={`repo-badge ${repo.official ? "official" : "custom"}`}>
                  {repo.official ? "官方·只读" : "自有·可编辑"}
                </span>
                <strong>{repo.id.slice(0, 28)}</strong>
                <small>{repo.repository}</small>
                <small>{repo.templateCount} 个模板 · {repo.branch}</small>
              </button>
            ))}
          </div>

          {activeRepo && (
            <div className="repo-actions">
              <button className="secondary small" disabled={busy} onClick={() => onSyncRepo(activeRepo.id)}>拉取更新</button>
              <span className={activeRepo.official ? "read-only-note" : "editable-note"}>
                {activeRepo.official ? "官方仓库只读，改配置请先派生到 Custom" : "可编辑模板并 git 提交"}
              </span>
            </div>
          )}
        </section>

        {/* 阶段 2：Custom 配置 */}
        <section className="pipeline-col col-custom">
          <header className="col-head">
            <h2>Custom 配置</h2>
            <button className="small" disabled={busy} onClick={onCustomInit}>＋ 直接新建</button>
          </header>
          <p className="muted col-note">从模板复制一份后独立编辑；一个模板可复制无数份，互不关联。</p>

          <div className="template-list">
            {templates.length === 0 && <p className="muted">该仓库暂无模板，或尚未选择仓库。</p>}
            {templates.map((template) => (
              <article className={`template-card ${expandedTemplate === template.name ? "expanded" : ""}`} key={template.name}>
                <div className="template-head">
                  <button className="template-toggle" onClick={() => {
                    setExpandedTemplate((value) => value === template.name ? null : template.name);
                    setSelectedFile(null);
                  }}>
                    <span>{expandedTemplate === template.name ? "▾" : "▸"}</span>
                    <strong>{template.name}</strong>
                    <small>{template.files.length} 文件</small>
                  </button>
                  <button className="primary small" disabled={busy || !snapshot}
                    onClick={() => onUseTemplate(template.name)}>使用 →</button>
                </div>
                {expandedTemplate === template.name && (
                  <div className="template-body">
                    <FileRowList template={template} selected={selectedFile}
                      onSelect={(name) => setSelectedFile({ template: template.name, file: name })} />
                    {editable && selectedFile?.template === template.name && (
                      <div className="template-edit-bar">
                        <button className="small" disabled={busy}
                          onClick={() => onEditFile(activeRepo!.id, template.name, selectedFile.file)}>
                          读取并编辑 {selectedFile.file}
                        </button>
                        <input value={commitMessage} onChange={(e) => setCommitMessage(e.target.value)}
                          placeholder="提交信息" />
                        <button className="small" disabled={busy || !commitMessage.trim()}
                          onClick={() => onCommitTemplate(activeRepo!.id, template.name, commitMessage.trim(), false)}>
                          git commit
                        </button>
                        <button className="small" disabled={busy || !commitMessage.trim()}
                          onClick={() => onCommitTemplate(activeRepo!.id, template.name, commitMessage.trim(), true)}>
                          commit & push
                        </button>
                      </div>
                    )}
                    {!editable && <p className="read-only-note">官方模板只读。点击「使用」复制到项目后即可编辑。</p>}
                  </div>
                )}
              </article>
            ))}
          </div>
        </section>

        {/* 阶段 3：Images 快照 */}
        <section className="pipeline-col col-images">
          <header className="col-head"><h2>Images 快照</h2></header>
          <p className="muted col-note">构建时从 Custom 复制，记录所属项目；一旦生成不可修改。</p>
          {snapshot?.images.length === 0 && <p className="muted">尚无快照。</p>}
          <div className="image-list">
            {snapshot?.images.map((image) => {
              const drifted = drifts.some((item) => item.imageName === image.name);
              return (
                <article className={`image-card ${drifted ? "drifted" : ""}`} key={image.name}>
                  <div className="image-head">
                    <strong>{image.name}</strong>
                    <span className={drifted ? "drift-badge" : "ok-badge"}>{drifted ? "配置已变更" : "一致"}</span>
                  </div>
                  <small>来自 {image.sourceConfig?.split(/[\\/]/).pop() ?? "未知"}</small>
                  {image.containerName && <small>容器 {image.containerName}</small>}
                  <div className="image-actions">
                    <button className="small" disabled={busy} onClick={() => onShowDiff(image.name)}>查看差异</button>
                    <button className="primary small" disabled={busy} onClick={() => onBuild(image.sourceConfig?.split(/[\\/]/).pop() ?? "")}>
                      重新构建 →
                    </button>
                  </div>
                  {drifted && <p className="drift-note">Custom 已改但快照未更新。请重新构建生成新快照，旧快照保留可回滚。不提供覆盖。</p>}
                </article>
              );
            })}
          </div>
          {snapshot?.custom.length ? (
            <div className="build-select">
              <label>从 Custom 构建
                <select value={selectedCustom ?? ""} onChange={(e) => setSelectedCustom(e.target.value)}>
                  <option value="">选择配置…</option>
                  {snapshot.custom.map((item) => <option key={item.name} value={item.name}>{item.name}</option>)}
                </select>
              </label>
              <button className="small" disabled={busy || !selectedCustom} onClick={() => selectedCustom && onBuild(selectedCustom)}>构建</button>
            </div>
          ) : null}
        </section>

        {/* 阶段 4：容器 */}
        <section className="pipeline-col col-container">
          <header className="col-head"><h2>容器</h2></header>
          <p className="muted col-note">由快照启动的运行实例，状态以 deck ps 为准。</p>
          <div className="container-list">
            {snapshot?.images.map((image) => (
              <article className="container-card" key={image.name}>
                <strong>{image.containerName ?? image.name}</strong>
                <span className={image.buildStatus === "Running" ? "running-badge" : "stopped-badge"}>
                  {image.buildStatus ?? "未知"}
                </span>
                <button className="small" disabled={busy} onClick={() => onStart(image.name)}>启动 →</button>
              </article>
            ))}
          </div>
        </section>
      </div>
    </div>
  );
}

function FileRowList({ template, selected, onSelect }: {
  template: RepoTemplate;
  selected: { template: string; file: string } | null;
  onSelect: (name: string) => void;
}) {
  const render = (file: TemplateFile) => (
    <button key={file.name}
      className={`file-row ${selected?.template === template.name && selected.file === file.name ? "active" : ""}`}
      onClick={() => onSelect(file.name)}>
      <span>{file.name}</span><small>{file.size} B</small>
    </button>
  );
  return (
    <div className="file-rows">
      {coreFilesOf(template).map(render)}
      {otherFilesOf(template).map(render)}
    </div>
  );
}
