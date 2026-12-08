import { useCallback, useEffect, useMemo, useRef } from "react";
import {
  ReactFlow, Background, Controls, Handle, Position, MarkerType, useNodesState,
  type Node, type Edge, type NodeProps, type NodeTypes, type ReactFlowInstance,
} from "@xyflow/react";
import "@xyflow/react/dist/style.css";
import type { Repo, RepoTemplate, ProjectDrift } from "./repository";
import type { Snapshot } from "./domain";
import type { LineageReport, CustomLineage } from "./lineage";
import { lineageBadge } from "./lineage";
import type { InspectTarget } from "./NodeInspector";
import { translate, type Lang } from "./i18n";
import { readViewport, saveViewport } from "./viewport";

type NodeKind = "repo" | "template" | "custom" | "image" | "container";

type CanvasNodeData = {
  label: string;
  subtitle: string;
  kind: NodeKind;
  badge?: string;
  badgeKind?: "same" | "modified" | "independent" | "readonly" | "editable";
  path?: string;
  onPlus?: () => void;
  onInspect?: () => void;
  onSecondary?: () => void;
  secondaryLabel?: string;
  secondaryDisabled?: boolean;
  secondaryTitle?: string;
  onStart?: () => void;
  onStop?: () => void;
  onDelete?: () => void;
  lang: Lang;
  focused?: boolean;
  /** custom 节点专属：项目名（大字）/ 项目路径（小字）/ 配置目录名 */
  projectName?: string;
  projectPath?: string;
  configName?: string;
};

type CanvasProps = {
  repos: Repo[];
  activeRepo: Repo | null;
  templates: RepoTemplate[];
  snapshot: Snapshot | null;
  projectRoot: string | null;
  lineage: LineageReport | null;
  drift: ProjectDrift | null;
  busy: boolean;
  lang: Lang;
  onSelectRepo: (id: string) => void;
  onAddRepo: () => void;
  onAddProject: () => void;
  onOpenProject: () => void;
  canSwitchRepo: boolean;
  onRefreshRepos: () => void;
  onUseTemplate: (template: string) => void;
  onCustomInit: () => void;
  onBuild: (custom: string) => void;
  onStart: (image: string) => void;
  onStop: (image: string) => void;
  onDeleteContainer: (container: string, image: string) => void;
  onInspect: (target: InspectTarget) => void;
  focusNode: string | null;
  engines: string[];
  onBuildWithEngine: (custom: string, engine: string) => void;
};

function KindNode({ data, selected }: NodeProps) {
  const node = data as CanvasNodeData;
  const t = (key: string) => translate(node.lang, key);
  const badgeClass = node.badgeKind ? `canvas-badge badge-${node.badgeKind}` : "";
  return (
    <div className={`canvas-node node-${node.kind} ${selected || (node as CanvasNodeData & { focused?: boolean }).focused ? "selected" : ""}`} onClick={() => node.onInspect?.()}>
      {node.kind !== "repo" && <Handle type="target" position={Position.Left} className="canvas-handle" />}
      <div className="canvas-node-head">
        <span className="canvas-node-kind">{t(`node.${node.kind}`)}</span>
        {node.badge && <span className={badgeClass}>{node.badge}</span>}
      </div>
      {node.kind === "custom" && node.projectName ? (
        <div className="canvas-project-info">
          <strong className="project-name" title={node.projectPath}>{node.projectName}</strong>
          <small className="project-path" title={node.projectPath}>{node.projectPath}</small>
          <span className="config-name">{node.configName ?? node.label}</span>
        </div>
      ) : (
        <>
          <strong title={node.path ?? node.label}>{node.label}</strong>
          <small>{node.subtitle}</small>
        </>
      )}

      {node.secondaryLabel && (
        <button className="canvas-secondary nodrag nopan" title={node.secondaryTitle ?? node.secondaryLabel}
          disabled={node.secondaryDisabled}
          onClick={(e) => { e.stopPropagation(); node.onSecondary?.(); }}>{node.secondaryLabel}</button>
      )}

      {node.kind === "container" && (
        <div className="canvas-container-controls">
          <button className="mini primary nodrag nopan" title={t("start")} disabled={!node.onStart}
            onClick={(e) => { e.stopPropagation(); node.onStart?.(); }}>▶</button>
          <button className="mini nodrag nopan" title={t("stop")} disabled={!node.onStop}
            onClick={(e) => { e.stopPropagation(); node.onStop?.(); }}>■</button>
          <button className="mini danger nodrag nopan" title={t("delete")} disabled={!node.onDelete}
            onClick={(e) => { e.stopPropagation(); node.onDelete?.(); }}>✕</button>
        </div>
      )}

      {node.onPlus && (
        <button className="canvas-plus nodrag nopan" title={plusTitle(node.kind, t)}
          onClick={(e) => { e.stopPropagation(); node.onPlus?.(); }}>+</button>
      )}
      {node.kind !== "container" && <Handle type="source" position={Position.Right} className="canvas-handle" />}
    </div>
  );
}

function plusTitle(kind: NodeKind, t: (key: string) => string): string {
  if (kind === "repo" || kind === "template") return t("canvas.plusTemplate");
  if (kind === "custom") return t("canvas.plusCustom");
  if (kind === "image") return t("image.rebuildStart");
  return t("canvas.plusContainer");
}

const nodeTypes: NodeTypes = { kindNode: KindNode };

/** 节点位置持久化：按项目+节点 id 存 localStorage，与 ReactFlow state 解耦，避免状态回灌循环。 */
function positionsKey(projectRoot: string | null): string {
  return `deck:layout:${projectRoot ?? "none"}`;
}
function readPositions(projectRoot: string | null): Record<string, { x: number; y: number }> {
  try {
    const raw = localStorage.getItem(positionsKey(projectRoot));
    return raw ? JSON.parse(raw) : {};
  } catch { return {}; }
}
function savePosition(projectRoot: string | null, id: string, position: { x: number; y: number }) {
  try {
    const all = readPositions(projectRoot);
    all[id] = position;
    localStorage.setItem(positionsKey(projectRoot), JSON.stringify(all));
  } catch { /* 隐私模式下 localStorage 不可用时静默降级 */ }
}

/** 单一主视图：ComfyUI 式血缘画布。 */
export default function CanvasView(props: CanvasProps) {
  const {
    repos, activeRepo, templates, snapshot, projectRoot, lineage, drift, busy, lang,
    onSelectRepo, onAddRepo, onAddProject, onOpenProject, canSwitchRepo, onRefreshRepos, onUseTemplate, onCustomInit,
    onBuild, onStart, onStop, onDeleteContainer, onInspect, focusNode, engines, onBuildWithEngine,
  } = props;
  // 稳定引用：nodes 的 useMemo 依赖 t，若每次渲染都换函数会导致节点数组重建，
  // 进而让下面的受控同步 effect 在拖动过程中把实时位置打回。
  const t = useCallback((key: string) => translate(lang, key), [lang]);

  const lineageMap = useMemo(() => {
    const map = new Map<string, CustomLineage>();
    for (const item of lineage?.customs ?? []) map.set(item.customName, item);
    return map;
  }, [lineage]);

  const driftFor = (imageName: string) => drift?.snapshots.find((item) => item.imageName === imageName) ?? null;

  const { nodes, edges } = useMemo(() => {
    const nodes: Node[] = [];
    const edges: Edge[] = [];
    const COL = { repo: 60, template: 360, custom: 680, image: 1000, container: 1320 };
    const ROW = 120;

    repos.forEach((repo, index) => {
      nodes.push({
        id: `repo:${repo.id}`, type: "kindNode", position: { x: COL.repo, y: ROW + index * 170 },
        data: {
          kind: "repo", label: repo.id.slice(0, 22), subtitle: repo.repository,
          badge: repo.official ? t("detail.official") : t("detail.custom"),
          badgeKind: repo.official ? "readonly" : "editable", path: repo.path,
          onPlus: onAddRepo,
          ...(repo.id === activeRepo?.id ? {} : {
            // 仓库节点只绑定自身；「设为当前」是切换 activeRepo 的唯一入口，
            // 一旦项目已派生 Custom/Images 就锁定，避免画布血缘指向错误仓库。
            onSecondary: canSwitchRepo ? () => onSelectRepo(repo.id) : undefined,
            secondaryLabel: t("canvas.setActiveRepo"),
            secondaryDisabled: !canSwitchRepo,
            secondaryTitle: canSwitchRepo ? t("canvas.setActiveRepoHint") : t("canvas.repoLockedHint"),
          }),
          onInspect: () => onInspect({ kind: "repo", repo }),
          lang,
        } as CanvasNodeData,
      });
    });

    templates.forEach((template, index) => {
      const id = `template:${template.name}`;
      nodes.push({
        id, type: "kindNode", position: { x: COL.template, y: ROW + index * 170 },
        data: {
          kind: "template", label: template.name,
          subtitle: `${template.managed === false ? t("template.local") : t("template.managed")} · ${template.files.length} ${lang === "en" ? "files" : "个文件"}`,
          badge: activeRepo?.official ? t("detail.official") : undefined, badgeKind: "readonly",
          onPlus: busy ? undefined : () => onUseTemplate(template.name),
          onInspect: () => onInspect({ kind: "template", template }),
          lang,
        } as CanvasNodeData,
      });
      if (activeRepo) edges.push({
        id: `e:${activeRepo.id}:${template.name}`, source: `repo:${activeRepo.id}`, target: id,
        style: { stroke: "#85B7EB", strokeWidth: 1.5 },
        markerEnd: { type: MarkerType.ArrowClosed, color: "#85B7EB" },
      });
    });

    const customs = snapshot?.custom ?? [];
    customs.forEach((custom, index) => {
      const id = `custom:${custom.name}`;
      const item = lineageMap.get(custom.name) ?? null;
      const badge = lineageBadge(item, lang);
      nodes.push({
        id, type: "kindNode", position: { x: COL.custom, y: ROW + index * 170 },
        data: {
          kind: "custom", label: custom.name,
          subtitle: custom.name,
          projectName: snapshot?.root.split(/[\\/]/).pop() ?? "",
          projectPath: snapshot?.root ?? custom.path,
          configName: custom.name,
          badge: badge.text, badgeKind: badge.kind, path: custom.path,
          onPlus: busy ? undefined : () => onBuild(custom.name),
          onInspect: () => onInspect({ kind: "custom", custom, lineage: item }),
          lang, focused: focusNode === `custom:${custom.name}`,
        } as CanvasNodeData,
      });
      const sourceName = item?.source?.template;
      if (sourceName && templates.some((item2) => item2.name === sourceName)) {
        edges.push({
          id: `e:${sourceName}:${custom.name}`, source: `template:${sourceName}`, target: id,
          style: { stroke: "#5DCAA5", strokeWidth: 1.5 },
          markerEnd: { type: MarkerType.ArrowClosed, color: "#5DCAA5" },
        });
      }
    });

    const images = snapshot?.images ?? [];
    images.forEach((image, index) => {
      const id = `image:${image.name}`;
      const d = driftFor(image.name);
      const drifted = d?.hasDrift || Boolean(d?.error);
      nodes.push({
        id, type: "kindNode", position: { x: COL.image, y: ROW + index * 170 },
        data: {
          kind: "image", label: image.name,
          subtitle: `${t("containers.image")}: ${image.sourceConfig?.split(/[\\/]/).pop() ?? "?"}`,
          badge: t("image.readonlyTitle"),
          badgeKind: "readonly", path: image.path,
          onInspect: () => onInspect({ kind: "image", image, drift: d }),
          onPlus: busy ? undefined : () => onStart(image.name),
          lang, focused: focusNode === `image:${image.name}`,
        } as CanvasNodeData,
      });
      const customName = image.sourceConfig?.split(/[\\/]/).pop();
      if (customName && customs.some((item2) => item2.name === customName)) {
        edges.push({
          id: `e:${customName}:${image.name}`, source: `custom:${customName}`, target: id,
          style: { stroke: "#EF9F27", strokeWidth: 1.5, strokeDasharray: drifted ? "5 4" : undefined },
          markerEnd: { type: MarkerType.ArrowClosed, color: "#EF9F27" },
        });
      }

      const containerId = `container:${image.name}`;
      nodes.push({
        id: containerId, type: "kindNode", position: { x: COL.container, y: ROW + index * 170 },
        data: {
          kind: "container", label: image.containerName ?? image.name,
          subtitle: `${t("containers.engine")}: ${image.engine ?? "auto"} · ${t("containers.image")}: ${image.name}`,
          badge: image.buildStatus === "Running" ? t("running") : t("stopped"),
          badgeKind: image.buildStatus === "Running" ? "same" : "independent",
          onInspect: () => onInspect({ kind: "container", image }),
          onStart: busy ? undefined : () => onStart(image.name),
          onStop: busy ? undefined : () => onStop(image.name),
          onDelete: busy ? undefined : () => onDeleteContainer(image.containerName ?? `deck_${image.name}`, image.name),
          lang,
        } as CanvasNodeData,
      });
      edges.push({
        id: `e:${image.name}:container`, source: id, target: containerId,
        style: { stroke: "#AFA9EC", strokeWidth: 1.5 },
        markerEnd: { type: MarkerType.ArrowClosed, color: "#AFA9EC" },
      });
    });

    if (repos.length === 0) nodes.push({
      id: "empty", type: "kindNode", position: { x: COL.repo, y: ROW },
      data: { kind: "repo", label: t("canvas.emptyRepo"), subtitle: t("canvas.emptyRepoHint"), onPlus: onAddRepo, lang } as CanvasNodeData,
    });
    if (customs.length === 0 && templates.length > 0) nodes.push({
      id: "custom-empty", type: "kindNode", position: { x: COL.custom, y: ROW },
      data: { kind: "custom", label: t("canvas.emptyCustom"), subtitle: t("canvas.emptyCustomHint"), onInspect: onCustomInit, lang } as CanvasNodeData,
    });

    const saved = readPositions(projectRoot);
    for (const node of nodes) {
      const position = saved[node.id];
      if (position) node.position = position;
    }
    return { nodes, edges };
  }, [projectRoot, repos, activeRepo, templates, snapshot, lineageMap, drift, busy, lang, onAddRepo, onSelectRepo,
      canSwitchRepo, onUseTemplate, onBuild, onStart, onStop, onDeleteContainer, onInspect, onCustomInit, onAddProject,
      focusNode, engines, onBuildWithEngine, t]);

  const [rfNodes, setRfNodes, onNodesChange] = useNodesState<Node>([]);
  const flowRef = useRef<ReactFlowInstance<Node, Edge> | null>(null);
  const stageRef = useRef<HTMLDivElement>(null);
  const draggingRef = useRef(false);
  const userNavigatedRef = useRef(false);
  // 视口恢复尚未完成时禁止 onMoveEnd 写回，否则初始化期间的临时 fitView 会覆盖已保存视口。
  const viewportReadyRef = useRef(false);

  // 领域数据派生出的 nodes 已带 localStorage 中的持久化位置，是位置的权威来源。
  // 拖动中跳过同步：onNodesChange 正在实时更新 rfNodes，此时回灌会把位置打回起点。
  // 1544315 的回归正是用 current 的旧 position 覆盖新 nodes；这里只保留"拖动中"这一种情形。
  useEffect(() => {
    if (draggingRef.current) return;
    setRfNodes(nodes);
  }, [nodes, setRfNodes]);

  const focusFirst = useCallback(() => {
    const first = nodes.find((node) => node.id.startsWith("repo:")) ?? nodes[0];
    if (!first || !flowRef.current) return;
    flowRef.current.fitView({ nodes: [{ id: first.id }], duration: 400, padding: 0.6, maxZoom: 1.1 });
  }, [nodes]);

  // 终端抽屉开关会改变画布容器尺寸；尺寸变化后重算 fitView，避免节点被挤出可视区。
  // 用户已手动导航（拖节点/缩放/平移）时不再自动 fitView，以免覆盖手动视口。
  useEffect(() => {
    const stage = stageRef.current;
    if (!stage) return;
    let timer: number | undefined;
    const observer = new ResizeObserver(() => {
      window.clearTimeout(timer);
      timer = window.setTimeout(() => {
        if (!flowRef.current || userNavigatedRef.current) return;
        flowRef.current.fitView({ padding: 0.15, maxZoom: 1, duration: 200 });
      }, 120);
    });
    observer.observe(stage);
    return () => { observer.disconnect(); window.clearTimeout(timer); };
  }, []);

  return (
    <div className="canvas-view">
      <div className="canvas-toolbar">
        <div>
          <p className="eyebrow">DECK</p>
          <h1>{t("canvas.title")}</h1>
          <p className="muted">{t("canvas.subtitle")}</p>
        </div>
        <div className="canvas-actions">
          <button className={snapshot ? "small" : "small primary"} onClick={onOpenProject}>{t("openProject")}</button>
          <button className="small" disabled={busy} onClick={onRefreshRepos}>{t("canvas.refreshRepos")}</button>
          <button className="small" onClick={onAddRepo}>＋ {t("addRepo")}</button>
          <button className="small" title={t("canvas.addProjectDesc")} onClick={onAddProject}>{t("canvas.addProject")}</button>
        </div>
      </div>
      <div className="canvas-legend">
        <span><i className="dot dot-source" />{t("canvas.legend.source")}</span>
        <span><i className="dot dot-custom" />{t("canvas.legend.custom")}</span>
        <span><i className="dot dot-image" />{t("canvas.legend.image")}</span>
        <span><i className="dot dot-container" />{t("canvas.legend.container")}</span>
      </div>
      <div className="canvas-stage" ref={stageRef}>
        <ReactFlow
          key={projectRoot ?? "none"}
          nodes={rfNodes} edges={edges} nodeTypes={nodeTypes}
          onNodesChange={onNodesChange}
          onNodeDragStart={() => { draggingRef.current = true; userNavigatedRef.current = true; }}
          onNodeDragStop={(_, node) => {
            draggingRef.current = false;
            savePosition(projectRoot, node.id, node.position);
          }}
          onMoveEnd={(_, viewport) => {
            userNavigatedRef.current = true;
            if (viewportReadyRef.current) saveViewport(projectRoot, viewport, window.localStorage);
          }}
          onInit={(instance) => {
            flowRef.current = instance;
            // 每个项目只在自己的实例里恢复一次；初始化期间屏蔽自动 fitView，
            // 否则容器尺寸变化触发的 fitView 会把已保存视口覆盖掉。
            userNavigatedRef.current = true;
            const rootAtInit = projectRoot;
            const saved = readViewport(rootAtInit, window.localStorage);
            requestAnimationFrame(() => requestAnimationFrame(() => {
              if (saved) instance.setViewport(saved);
              else instance.fitView({ padding: 0.15, maxZoom: 1 });
              viewportReadyRef.current = true;
            }));
          }}
          minZoom={0.2} maxZoom={2} proOptions={{ hideAttribution: true }}
          nodesDraggable nodesConnectable={false} elementsSelectable
        >
          <Background gap={24} size={1} color="var(--canvas-grid)" />
          <div className="canvas-controls">
            <button className="small" title={t("canvas.focusFirst")} onClick={focusFirst}>⌖ {t("canvas.focusFirst")}</button>
            <Controls showInteractive={false} />
          </div>
        </ReactFlow>
      </div>
    </div>
  );
}
