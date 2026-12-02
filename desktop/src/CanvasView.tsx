import { useEffect, useMemo } from "react";
import {
  ReactFlow, Background, Controls, Handle, Position, MarkerType, useNodesState,
  type Node, type Edge, type NodeProps, type NodeTypes,
} from "@xyflow/react";
import "@xyflow/react/dist/style.css";
import type { Repo, RepoTemplate } from "./repository";
import { canEditRepo } from "./repository";
import type { Snapshot } from "./domain";
import type { LineageReport, CustomLineage } from "./lineage";
import { lineageBadge } from "./lineage";
import type { InspectTarget } from "./NodeInspector";
import type { ProjectDrift } from "./repository";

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
};

type CanvasProps = {
  repos: Repo[];
  activeRepo: Repo | null;
  templates: RepoTemplate[];
  snapshot: Snapshot | null;
  lineage: LineageReport | null;
  drift: ProjectDrift | null;
  busy: boolean;
  onSelectRepo: (id: string) => void;
  onAddRepo: () => void;
  onRefreshRepos: () => void;
  onUseTemplate: (template: string) => void;
  onCustomInit: () => void;
  onBuild: (custom: string) => void;
  onStart: (image: string) => void;
  onInspect: (target: InspectTarget) => void;
};

function KindNode({ data, selected }: NodeProps) {
  const node = data as CanvasNodeData;
  const badgeClass = node.badgeKind ? `canvas-badge badge-${node.badgeKind}` : "";
  return (
    <div className={`canvas-node node-${node.kind} ${selected ? "selected" : ""}`} onClick={() => node.onInspect?.()}>
      {node.kind !== "repo" && <Handle type="target" position={Position.Left} className="canvas-handle" />}
      <div className="canvas-node-head">
        <span className="canvas-node-kind">{kindLabel(node.kind)}</span>
        {node.badge && <span className={badgeClass}>{node.badge}</span>}
      </div>
      <strong title={node.path ?? node.label}>{node.label}</strong>
      <small>{node.subtitle}</small>
      {node.onPlus && (
        <button className="canvas-plus" title={plusTitle(node.kind)}
          onClick={(event) => { event.stopPropagation(); node.onPlus?.(); }}>+</button>
      )}
      {node.kind !== "container" && <Handle type="source" position={Position.Right} className="canvas-handle" />}
    </div>
  );
}

function kindLabel(kind: NodeKind): string {
  return { repo: "模板仓库", template: "模板", custom: "Custom", image: "Images 快照", container: "容器" }[kind];
}

function plusTitle(kind: NodeKind): string {
  return kind === "template" ? "派生为 Custom（命名 + 选项目）" : "构建并启动容器";
}

const nodeTypes: NodeTypes = { kindNode: KindNode };

/** ComfyUI 式配置血缘画布：节点是资产，箭头是单向动作，可缩放平移。 */
export default function CanvasView(props: CanvasProps) {
  const {
    repos, activeRepo, templates, snapshot, lineage, drift, busy,
    onSelectRepo, onAddRepo, onRefreshRepos, onUseTemplate, onCustomInit,
    onBuild, onStart, onInspect,
  } = props;

  const lineageMap = useMemo(() => {
    const map = new Map<string, CustomLineage>();
    for (const item of lineage?.customs ?? []) map.set(item.customName, item);
    return map;
  }, [lineage]);

  const driftFor = (imageName: string) =>
    drift?.snapshots.find((item) => item.imageName === imageName) ?? null;

  const { nodes, edges } = useMemo(() => {
    const nodes: Node[] = [];
    const edges: Edge[] = [];
    const COL = { repo: 60, template: 340, custom: 640, image: 940, container: 1240 };
    const ROW = 120;

    repos.forEach((repo, index) => {
      const id = `repo:${repo.id}`;
      nodes.push({
        id, type: "kindNode", position: { x: COL.repo, y: ROW + index * 150 },
        data: {
          kind: "repo", label: repo.id.slice(0, 22), subtitle: repo.repository,
          badge: repo.official ? "官方·只读" : "自有·可编辑",
          badgeKind: repo.official ? "readonly" : "editable", path: repo.path,
          onInspect: () => onInspect({ kind: "repo", repo }),
        } as CanvasNodeData,
      });
    });

    templates.forEach((template, index) => {
      const id = `template:${template.name}`;
      nodes.push({
        id, type: "kindNode", position: { x: COL.template, y: ROW + index * 150 },
        data: {
          kind: "template", label: template.name,
          subtitle: `${template.files.length} 个文件${template.tags.length ? ` · ${template.tags.join(",")}` : ""}`,
          badge: activeRepo?.official ? "只读" : undefined, badgeKind: "readonly",
          onPlus: busy ? undefined : () => onUseTemplate(template.name),
          onInspect: () => onInspect({ kind: "template", template }),
        } as CanvasNodeData,
      });
      if (activeRepo) edges.push({
        id: `e:${activeRepo.id}:${template.name}`, source: `repo:${activeRepo.id}`, target: id,
        animated: false, style: { stroke: "#85B7EB", strokeWidth: 1.5 },
        markerEnd: { type: MarkerType.ArrowClosed, color: "#85B7EB" },
      });
    });

    const customs = snapshot?.custom ?? [];
    customs.forEach((custom, index) => {
      const id = `custom:${custom.name}`;
      const item = lineageMap.get(custom.name) ?? null;
      const badge = lineageBadge(item);
      nodes.push({
        id, type: "kindNode", position: { x: COL.custom, y: ROW + index * 150 },
        data: {
          kind: "custom", label: custom.name,
          subtitle: `项目 ${snapshot?.root.split(/[\\/]/).pop() ?? ""}`,
          badge: badge.text, badgeKind: badge.kind, path: custom.path,
          onPlus: busy ? undefined : () => onBuild(custom.name),
          onInspect: () => onInspect({ kind: "custom", custom, lineage: lineageMap.get(custom.name) ?? null }),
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
      nodes.push({
        id, type: "kindNode", position: { x: COL.image, y: ROW + index * 150 },
        data: {
          kind: "image", label: image.name,
          subtitle: image.sourceConfig?.split(/[\\/]/).pop() ?? "来源未知",
          badge: "只读快照", badgeKind: "readonly", path: image.path,
          onInspect: () => onInspect({ kind: "image", image, drift: driftFor(image.name) }),
        } as CanvasNodeData,
      });
      const customName = image.sourceConfig?.split(/[\\/]/).pop();
      if (customName && customs.some((item2) => item2.name === customName)) {
        edges.push({
          id: `e:${customName}:${image.name}`, source: `custom:${customName}`, target: id,
          style: { stroke: "#EF9F27", strokeWidth: 1.5 },
          markerEnd: { type: MarkerType.ArrowClosed, color: "#EF9F27" },
        });
      }
      const containerId = `container:${image.name}`;
      nodes.push({
        id: containerId, type: "kindNode", position: { x: COL.container, y: ROW + index * 150 },
        data: {
          kind: "container", label: image.containerName ?? image.name,
          subtitle: image.buildStatus ?? "状态未知",
          badge: image.buildStatus === "Running" ? "运行中" : "未运行",
          badgeKind: image.buildStatus === "Running" ? "same" : "independent",
          onInspect: () => onInspect({ kind: "container", image }),
          onPlus: busy ? undefined : () => onStart(image.name),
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
      data: { kind: "repo", label: "添加模板仓库", subtitle: "从官方或自有仓库开始", badge: "起点", onInspect: onAddRepo } as CanvasNodeData,
    });
    if (customs.length === 0 && templates.length > 0) nodes.push({
      id: "custom-empty", type: "kindNode", position: { x: COL.custom, y: ROW },
      data: { kind: "custom", label: "直接新建配置", subtitle: "不依赖模板也可以", onInspect: onCustomInit } as CanvasNodeData,
    });

    return { nodes, edges };
  }, [repos, activeRepo, templates, snapshot, lineageMap, drift, busy, onUseTemplate, onBuild, onStart, onInspect, onSelectRepo, onAddRepo, onCustomInit]);

  const [rfNodes, setRfNodes, onNodesChange] = useNodesState<Node>([]);
  useEffect(() => {
    setRfNodes((current) => nodes.map((node) => {
      const previous = current.find((item) => item.id === node.id);
      return previous ? { ...node, position: previous.position } : node;
    }));
  }, [nodes, setRfNodes]);

  return (
    <div className="canvas-view">
      <div className="canvas-toolbar">
        <div>
          <p className="eyebrow">DECK · 配置血缘画布</p>
          <h1>从仓库到容器，一眼看清</h1>
          <p className="muted">节点右侧的 + 是动作；箭头是单向的复制/构建关系。滚轮缩放，拖拽平移。</p>
        </div>
        <div className="canvas-actions">
          <button className="small" disabled={busy} onClick={onRefreshRepos}>刷新仓库</button>
          <button className="small" onClick={onAddRepo}>＋ 仓库</button>
        </div>
      </div>
      <div className="canvas-legend">
        <span><i className="dot dot-source" />模板仓库 / 模板（只读）</span>
        <span><i className="dot dot-custom" />Custom（可编辑）</span>
        <span><i className="dot dot-image" />Images 快照（只读）</span>
        <span><i className="dot dot-container" />容器</span>
      </div>
      <div className="canvas-stage">
        <ReactFlow
          nodes={rfNodes} edges={edges} nodeTypes={nodeTypes} onNodesChange={onNodesChange}
          fitView fitViewOptions={{ padding: 0.15, maxZoom: 1 }}
          minZoom={0.2} maxZoom={2}
          proOptions={{ hideAttribution: true }}
          nodesDraggable nodesConnectable={false} elementsSelectable
        >
          <Background gap={24} size={1} color="#263453" />
          <Controls showInteractive={false} />
        </ReactFlow>
      </div>
    </div>
  );
}
