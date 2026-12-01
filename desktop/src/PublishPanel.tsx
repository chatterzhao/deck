import { useState } from "react";
import { buildTemplatePublishHint, type PublishMode } from "./domain";

const TAGS = ["dev", "test", "prod", "template"];

export default function PublishPanel({
  customName,
  onHint,
}: {
  customName: string;
  onHint: (command: string) => void;
}) {
  const [targetName, setTargetName] = useState(customName);
  const [tag, setTag] = useState("dev");
  const [mode, setMode] = useState<PublishMode>("new");
  const [repo, setRepo] = useState("");

  return (
    <div className="publish-panel">
      <div className="version-heading">
        <div>
          <strong>发布为模板</strong>
          <p>模板带标签并存放于模板仓库；Deck CLI 未封装发布，生成命令供你核对后在终端执行。</p>
        </div>
      </div>

      <div className="publish-grid">
        <label>模板名称<input value={targetName} onChange={(event) => setTargetName(event.target.value)} /></label>
        <label>标签
          <select value={tag} onChange={(event) => setTag(event.target.value)}>
            {TAGS.map((item) => <option key={item} value={item}>{item}</option>)}
          </select>
        </label>
        <label>方式
          <select value={mode} onChange={(event) => setMode(event.target.value as PublishMode)}>
            <option value="new">新建模板</option>
            <option value="overwrite">覆盖同名模板</option>
          </select>
        </label>
        <label className="wide">模板仓库本地路径
          <input value={repo} onChange={(event) => setRepo(event.target.value)} placeholder="/path/to/templates-repo" />
        </label>
      </div>

      <button
        className="secondary"
        disabled={!targetName.trim() || !repo.trim()}
        onClick={() => onHint(buildTemplatePublishHint(customName, repo.trim(), targetName.trim(), tag, mode))}
      >
        生成发布命令
      </button>
    </div>
  );
}
