export default function VersionPanel({
  changes,
  message,
  busy,
  onMessageChange,
  onRefresh,
  onCommit,
  onPush,
}: {
  changes: string[];
  message: string;
  busy: boolean;
  onMessageChange: (value: string) => void;
  onRefresh: () => void;
  onCommit: () => void;
  onPush: () => void;
}) {
  return (
    <div className="version-panel">
      <div className="version-heading">
        <div>
          <strong>版本管理</strong>
          <p>custom 配置由项目自身的 git 管理；templates 与 images 不参与版本控制。</p>
        </div>
        <button className="secondary small" onClick={onRefresh}>查看变更</button>
      </div>

      {changes.length === 0 ? (
        <p className="muted">当前没有未提交变更。</p>
      ) : (
        <ul className="change-list">
          {changes.map((line) => <li key={line}>{line}</li>)}
        </ul>
      )}

      <div className="version-actions">
        <input
          value={message}
          onChange={(event) => onMessageChange(event.target.value)}
          placeholder="提交说明，例如：调整 dev 环境端口"
        />
        <button className="primary small" disabled={busy || !message.trim() || changes.length === 0} onClick={onCommit}>
          提交
        </button>
        <button className="secondary small" disabled={busy} onClick={onPush}>
          推送到平台
        </button>
      </div>
    </div>
  );
}
