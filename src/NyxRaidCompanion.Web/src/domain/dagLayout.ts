import dagre from "@dagrejs/dagre";
import { t } from "../i18n";
import type { TaskBranchDto, TaskLinkDtoV2 } from "../types/api";
import { TaskStatus } from "../types/api";
import {
  type BuiltTaskIndex,
  classifyEdgeTrigger,
  dedupeLinks,
  type EdgeTriggerKind,
  formatDurationRangeSeconds,
  getTaskDisplayTitle,
  getTaskStatus,
  isTaskLinkSatisfied,
  type LiveStatusMaps,
} from "./taskIndex";

export type DagLayoutMode = "trader" | "focus";
export type FocusScope = "remaining" | "all";

export interface CrossTraderPortalChip {
  taskId: string;
  traderId: string;
  traderName: string;
  traderColor: string;
  title: string;
  trigger: string;
  availableAfterSeconds: number | null;
  availableAfterSecondsMax?: number | null;
  status: TaskStatus;
  direction: "incoming" | "outgoing";
}

export interface CrossTraderHubSummary {
  direction: "incoming" | "outgoing";
  totalCount: number;
  completedCount: number;
  label: string;
  action: "focus";
}

export interface CrossTraderPortals {
  mode: "none" | "chips" | "hub";
  chips: CrossTraderPortalChip[];
  hub: CrossTraderHubSummary | null;
  allLinks: CrossTraderPortalChip[];
}

export interface DagNodeLayout {
  taskId: string;
  task: TaskBranchDto;
  title: string;
  traderId: string;
  traderName: string;
  traderColor: string;
  status: TaskStatus;
  x: number;
  y: number;
  width: number;
  height: number;
  isFocusTarget: boolean;
  incomingCrossTraders: CrossTraderPortals;
  outgoingCrossTraders: CrossTraderPortals;
}

export interface DagEdgeLayout {
  id: string;
  sourceTaskId: string;
  targetTaskId: string;
  trigger: string;
  availableAfterSeconds: number | null;
  availableAfterSecondsMax?: number | null;
  timegateLabel: string;
  styleKind: EdgeTriggerKind;
  isCrossTrader: boolean;
  isBackEdge: boolean;
  points: Array<{ x: number; y: number }>;
  pathD: string;
  labelPoint: { x: number; y: number };
}

export interface DagLayoutResult {
  mode: DagLayoutMode;
  nodes: DagNodeLayout[];
  nodeById: Map<string, DagNodeLayout>;
  edges: DagEdgeLayout[];
  width: number;
  height: number;
  truncatedByCap: boolean;
  totalAncestorCount: number;
  shownAncestorCount: number;
  notice: string | null;
}

export interface TraderLayoutOptions {
  hideCompleted?: boolean;
  nodeWidth?: number;
  baseNodeHeight?: number;
  nodesep?: number;
  ranksep?: number;
  localeCode?: string | null;
}

export interface FocusLayoutOptions {
  scope?: FocusScope;
  includeDownstream?: boolean;
  maxAncestors?: number;
  nodeWidth?: number;
  nodeHeight?: number;
  nodesep?: number;
  ranksep?: number;
  localeCode?: string | null;
}

export const NODE_WIDTH = 288;
export const NODE_HEIGHT = 90;
const DEFAULT_NODE_WIDTH = NODE_WIDTH;
const DEFAULT_BASE_HEIGHT = NODE_HEIGHT;
const DEFAULT_MAX_ANCESTORS = 220;
const EMPTY_PORTALS: CrossTraderPortals = {
  mode: "none",
  chips: [],
  hub: null,
  allLinks: [],
};

export function computeDagNodeHeight(
  incomingCrossTraders: Pick<CrossTraderPortals, "mode">,
  outgoingCrossTraders: Pick<CrossTraderPortals, "mode">,
  baseHeight = NODE_HEIGHT
): number {
  const portalRows =
    (incomingCrossTraders.mode !== "none" ? 1 : 0) + (outgoingCrossTraders.mode !== "none" ? 1 : 0);
  if (portalRows === 0) return baseHeight;
  if (portalRows === 1) return baseHeight + 14;
  return baseHeight + 30;
}

function buildPortalList(
  links: readonly TaskLinkDtoV2[],
  direction: "incoming" | "outgoing",
  ownerTask: TaskBranchDto,
  ownerTraderId: string,
  index: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  localeCode?: string | null
): CrossTraderPortals {
  const seenTaskIds = new Set<string>();
  const allLinks: CrossTraderPortalChip[] = [];
  const satisfiedTaskIds = new Set<string>();

  for (const link of links) {
    const otherTaskId = direction === "incoming" ? link.sourceTaskId : link.targetTaskId;
    if (!otherTaskId || seenTaskIds.has(otherTaskId)) {
      continue;
    }

    const otherTask = index.taskById.get(otherTaskId);
    if (!otherTask || otherTask.traderId === ownerTraderId) {
      continue;
    }

    seenTaskIds.add(otherTaskId);
    const traderMeta = index.traderById.get(otherTask.traderId);
    const traderName = traderMeta?.name ?? otherTask.traderId;
    const traderColor = index.traderColorById.get(otherTask.traderId) ?? "#64748b";
    const status = getTaskStatus(otherTaskId, statusMaps);

    const isSatisfied =
      direction === "incoming"
        ? isTaskLinkSatisfied(link, statusMaps, ownerTask)
        : status === TaskStatus.Success;
    if (isSatisfied) {
      satisfiedTaskIds.add(otherTaskId);
    }

    allLinks.push({
      taskId: otherTaskId,
      traderId: otherTask.traderId,
      traderName,
      traderColor,
      title: getTaskDisplayTitle(otherTask),
      trigger: link.trigger || "OnComplete",
      availableAfterSeconds: link.availableAfterSeconds ?? null,
      availableAfterSecondsMax: link.availableAfterSecondsMax ?? null,
      status,
      direction,
    });
  }

  if (allLinks.length === 0) {
    return EMPTY_PORTALS;
  }

  allLinks.sort((a, b) => {
    const traderCmp = a.traderName.localeCompare(b.traderName);
    if (traderCmp !== 0) return traderCmp;
    return a.title.localeCompare(b.title);
  });

  if (allLinks.length <= 2) {
    return {
      mode: "chips",
      chips: allLinks,
      hub: null,
      allLinks,
    };
  }

  const completedCount = satisfiedTaskIds.size;
  const totalCount = allLinks.length;
  const label =
    direction === "incoming"
      ? t(localeCode, "tree.hubPrereqs", { completed: completedCount, total: totalCount })
      : t(localeCode, "tree.hubUnlocks", { completed: completedCount, total: totalCount });

  return {
    mode: "hub",
    chips: [],
    hub: {
      direction,
      totalCount,
      completedCount,
      label,
      action: "focus",
    },
    allLinks,
  };
}

interface RawEdge {
  id: string;
  sourceTaskId: string;
  targetTaskId: string;
  trigger: string;
  targetStatuses: number[] | null;
  availableAfterSeconds: number | null;
  availableAfterSecondsMax: number | null;
  isCrossTrader: boolean;
}

/**
 * Cycle-safe edge partition: identifies acyclic forward edges for Dagre layout
 * and separates self-loops / back-edges so Dagre never loops or crashes.
 */
function partitionCyclicEdges(
  nodeIds: readonly string[],
  rawEdges: readonly RawEdge[]
): { acyclicEdges: RawEdge[]; backEdges: RawEdge[] } {
  const adj = new Map<string, RawEdge[]>();
  for (const id of nodeIds) {
    adj.set(id, []);
  }
  for (const edge of rawEdges) {
    if (edge.sourceTaskId === edge.targetTaskId) {
      continue;
    }
    adj.get(edge.sourceTaskId)?.push(edge);
  }

  const state = new Map<string, 0 | 1 | 2>(); // 0=unvisited, 1=visiting, 2=done
  const backEdgeIds = new Set<string>();

  const dfs = (u: string) => {
    state.set(u, 1);
    for (const edge of adj.get(u) ?? []) {
      const vState = state.get(edge.targetTaskId) ?? 0;
      if (vState === 1) {
        backEdgeIds.add(edge.id);
      } else if (vState === 0) {
        dfs(edge.targetTaskId);
      }
    }
    state.set(u, 2);
  };

  for (const id of nodeIds) {
    if ((state.get(id) ?? 0) === 0) {
      dfs(id);
    }
  }

  const acyclicEdges: RawEdge[] = [];
  const backEdges: RawEdge[] = [];
  for (const edge of rawEdges) {
    if (edge.sourceTaskId === edge.targetTaskId || backEdgeIds.has(edge.id)) {
      backEdges.push(edge);
    } else {
      acyclicEdges.push(edge);
    }
  }

  return { acyclicEdges, backEdges };
}

function buildSmoothEdgePath(
  source: DagNodeLayout,
  target: DagNodeLayout,
  dagrePoints: Array<{ x: number; y: number }> | undefined,
  isBackEdge: boolean
): {
  points: Array<{ x: number; y: number }>;
  pathD: string;
  labelPoint: { x: number; y: number };
} {
  const sX = source.x + source.width;
  const sY = source.y + source.height / 2;
  const tX = target.x;
  const tY = target.y + target.height / 2;

  // Back-edges (or edges whose target sits left of source) loop underneath both nodes
  // with a proportional drop so cycle arcs stay visually distinct from left-to-right flow.
  if (isBackEdge || tX < sX - 8) {
    const startX = source.x + source.width / 2;
    const startY = source.y + source.height;
    const endX = target.x + target.width / 2;
    const endY = target.y + target.height;
    const arcDrop = Math.max(46, Math.abs(startX - endX) * 0.25);
    const maxY = Math.max(startY, endY) + arcDrop;
    const pathD = `M ${startX.toFixed(1)} ${startY.toFixed(1)} C ${startX.toFixed(1)} ${maxY.toFixed(1)}, ${endX.toFixed(1)} ${maxY.toFixed(1)}, ${endX.toFixed(1)} ${endY.toFixed(1)}`;
    return {
      points: [
        { x: startX, y: startY },
        { x: (startX + endX) / 2, y: maxY },
        { x: endX, y: endY },
      ],
      pathD,
      labelPoint: { x: (startX + endX) / 2, y: maxY - 12 },
    };
  }

  const interior = dagrePoints && dagrePoints.length > 2 ? dagrePoints.slice(1, -1) : [];
  const pts = [{ x: sX, y: sY }, ...interior, { x: tX, y: tY }];

  if (pts.length === 2) {
    const dx = Math.max(28, Math.abs(tX - sX) * 0.48);
    const c1x = sX + dx;
    const c2x = tX - dx;
    const pathD = `M ${sX.toFixed(1)} ${sY.toFixed(1)} C ${c1x.toFixed(1)} ${sY.toFixed(1)}, ${c2x.toFixed(1)} ${tY.toFixed(1)}, ${tX.toFixed(1)} ${tY.toFixed(1)}`;
    return {
      points: pts,
      pathD,
      labelPoint: { x: (sX + tX) / 2, y: (sY + tY) / 2 },
    };
  }

  // Convert Dagre's polyline waypoints into a C1-continuous cubic Bezier spline via
  // Catmull-Rom tangents (clamped endpoints, tension 0.28 avoids overshooting narrow ranks).
  let d = `M ${pts[0].x.toFixed(1)} ${pts[0].y.toFixed(1)}`;
  for (let i = 0; i < pts.length - 1; i++) {
    const p0 = pts[Math.max(0, i - 1)];
    const p1 = pts[i];
    const p2 = pts[i + 1];
    const p3 = pts[Math.min(pts.length - 1, i + 2)];

    const tension = 0.28;
    const c1x = p1.x + (p2.x - p0.x) * tension;
    const c1y = p1.y + (p2.y - p0.y) * tension;
    const c2x = p2.x - (p3.x - p1.x) * tension;
    const c2y = p2.y - (p3.y - p1.y) * tension;
    d += ` C ${c1x.toFixed(1)} ${c1y.toFixed(1)}, ${c2x.toFixed(1)} ${c2y.toFixed(1)}, ${p2.x.toFixed(1)} ${p2.y.toFixed(1)}`;
  }

  const midIdx = Math.floor(pts.length / 2);
  const labelPoint =
    pts.length % 2 === 1
      ? pts[midIdx]
      : {
          x: (pts[midIdx - 1].x + pts[midIdx].x) / 2,
          y: (pts[midIdx - 1].y + pts[midIdx].y) / 2,
        };

  return {
    points: pts,
    pathD: d,
    labelPoint,
  };
}

function runDagreLayout(
  mode: DagLayoutMode,
  nodeSpecs: Array<{
    task: TaskBranchDto;
    width: number;
    height: number;
    isFocusTarget: boolean;
    incomingCrossTraders: CrossTraderPortals;
    outgoingCrossTraders: CrossTraderPortals;
  }>,
  rawEdges: RawEdge[],
  index: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  options: {
    nodesep: number;
    ranksep: number;
    truncatedByCap: boolean;
    totalAncestorCount: number;
    shownAncestorCount: number;
    notice: string | null;
  }
): DagLayoutResult {
  if (nodeSpecs.length === 0) {
    return {
      mode,
      nodes: [],
      nodeById: new Map(),
      edges: [],
      width: 0,
      height: 0,
      truncatedByCap: options.truncatedByCap,
      totalAncestorCount: options.totalAncestorCount,
      shownAncestorCount: options.shownAncestorCount,
      notice: options.notice,
    };
  }

  const graph = new dagre.graphlib.Graph();
  graph.setGraph({
    rankdir: "LR",
    nodesep: options.nodesep,
    ranksep: options.ranksep,
    marginx: 36,
    marginy: 36,
    acyclicer: "greedy",
  });
  graph.setDefaultEdgeLabel(() => ({}));

  const sortedSpecs = [...nodeSpecs].sort((a, b) => {
    const lvlA = a.task.minLevel ?? 999;
    const lvlB = b.task.minLevel ?? 999;
    if (lvlA !== lvlB) return lvlA - lvlB;
    return getTaskDisplayTitle(a.task).localeCompare(getTaskDisplayTitle(b.task));
  });

  for (const spec of sortedSpecs) {
    graph.setNode(spec.task.taskId, {
      width: spec.width,
      height: spec.height,
    });
  }

  const { acyclicEdges, backEdges } = partitionCyclicEdges(
    sortedSpecs.map((s) => s.task.taskId),
    rawEdges
  );

  for (const edge of acyclicEdges) {
    graph.setEdge(edge.sourceTaskId, edge.targetTaskId, {
      id: edge.id,
    });
  }

  dagre.layout(graph);

  const nodes: DagNodeLayout[] = [];
  const nodeById = new Map<string, DagNodeLayout>();
  let maxRight = 0;
  let maxBottom = 0;

  for (const spec of sortedSpecs) {
    const laidOut = graph.node(spec.task.taskId);
    const centerX = laidOut?.x ?? spec.width / 2;
    const centerY = laidOut?.y ?? spec.height / 2;
    const left = Math.round(centerX - spec.width / 2);
    const top = Math.round(centerY - spec.height / 2);

    const traderMeta = index.traderById.get(spec.task.traderId);
    const node: DagNodeLayout = {
      taskId: spec.task.taskId,
      task: spec.task,
      title: getTaskDisplayTitle(spec.task),
      traderId: spec.task.traderId,
      traderName: traderMeta?.name ?? spec.task.traderId,
      traderColor: index.traderColorById.get(spec.task.traderId) ?? "#64748b",
      status: getTaskStatus(spec.task.taskId, statusMaps),
      x: left,
      y: top,
      width: spec.width,
      height: spec.height,
      isFocusTarget: spec.isFocusTarget,
      incomingCrossTraders: spec.incomingCrossTraders,
      outgoingCrossTraders: spec.outgoingCrossTraders,
    };

    nodes.push(node);
    nodeById.set(node.taskId, node);
    maxRight = Math.max(maxRight, left + spec.width);
    maxBottom = Math.max(maxBottom, top + spec.height);
  }

  const edges: DagEdgeLayout[] = [];
  for (const edge of acyclicEdges) {
    const source = nodeById.get(edge.sourceTaskId);
    const target = nodeById.get(edge.targetTaskId);
    if (!source || !target) continue;

    const dagreEdge = graph.edge(edge.sourceTaskId, edge.targetTaskId);
    const routed = buildSmoothEdgePath(source, target, dagreEdge?.points, false);
    edges.push({
      id: edge.id,
      sourceTaskId: edge.sourceTaskId,
      targetTaskId: edge.targetTaskId,
      trigger: edge.trigger,
      availableAfterSeconds: edge.availableAfterSeconds,
      availableAfterSecondsMax: edge.availableAfterSecondsMax,
      timegateLabel: formatDurationRangeSeconds(
        edge.availableAfterSeconds,
        edge.availableAfterSecondsMax
      ),
      styleKind: classifyEdgeTrigger(edge.trigger, edge.targetStatuses),
      isCrossTrader: edge.isCrossTrader,
      isBackEdge: false,
      ...routed,
    });
  }

  for (const edge of backEdges) {
    const source = nodeById.get(edge.sourceTaskId);
    const target = nodeById.get(edge.targetTaskId);
    if (!source || !target) continue;

    const routed = buildSmoothEdgePath(source, target, undefined, true);
    for (const pt of routed.points) {
      maxRight = Math.max(maxRight, pt.x);
      maxBottom = Math.max(maxBottom, pt.y + 16);
    }
    edges.push({
      id: edge.id,
      sourceTaskId: edge.sourceTaskId,
      targetTaskId: edge.targetTaskId,
      trigger: edge.trigger,
      availableAfterSeconds: edge.availableAfterSeconds,
      availableAfterSecondsMax: edge.availableAfterSecondsMax,
      timegateLabel: formatDurationRangeSeconds(
        edge.availableAfterSeconds,
        edge.availableAfterSecondsMax
      ),
      styleKind: classifyEdgeTrigger(edge.trigger, edge.targetStatuses),
      isCrossTrader: edge.isCrossTrader,
      isBackEdge: true,
      ...routed,
    });
  }

  const graphInfo = graph.graph();
  const width = Math.max(Math.ceil(graphInfo?.width ?? 0), maxRight + 40);
  const height = Math.max(Math.ceil(graphInfo?.height ?? 0), maxBottom + 40);

  return {
    mode,
    nodes,
    nodeById,
    edges,
    width,
    height,
    truncatedByCap: options.truncatedByCap,
    totalAncestorCount: options.totalAncestorCount,
    shownAncestorCount: options.shownAncestorCount,
    notice: options.notice,
  };
}

function resolveIncomingLinks(task: TaskBranchDto, index: BuiltTaskIndex): TaskLinkDtoV2[] {
  const bySource = new Map<string, TaskLinkDtoV2>();
  for (const edge of task.unlockedBy ?? []) {
    if (edge.sourceTaskId && index.taskById.has(edge.sourceTaskId)) {
      bySource.set(edge.sourceTaskId, edge);
    }
  }
  for (const pid of task.prerequisiteTaskIds ?? []) {
    if (pid && index.taskById.has(pid) && !bySource.has(pid)) {
      bySource.set(pid, {
        trigger: "OnComplete",
        sourceTaskId: pid,
        targetTaskId: task.taskId,
        targetTraderId: task.traderId,
        targetStatuses: [TaskStatus.Success],
        availableAfterSeconds: null,
      });
    }
  }
  return Array.from(bySource.values());
}

function resolveOutgoingLinks(task: TaskBranchDto, index: BuiltTaskIndex): TaskLinkDtoV2[] {
  const byTarget = new Map<string, TaskLinkDtoV2>();
  for (const edge of task.leadsTo ?? []) {
    if (edge.targetTaskId && index.taskById.has(edge.targetTaskId)) {
      byTarget.set(edge.targetTaskId, edge);
    }
  }
  for (const depId of index.dependentsByTaskId.get(task.taskId) ?? []) {
    if (!depId || byTarget.has(depId)) continue;
    const target = index.taskById.get(depId);
    if (target) {
      byTarget.set(depId, {
        trigger: "OnComplete",
        sourceTaskId: task.taskId,
        targetTaskId: depId,
        targetTraderId: target.traderId,
        targetStatuses: [TaskStatus.Success],
        availableAfterSeconds: null,
      });
    }
  }
  return Array.from(byTarget.values());
}

/**
 * Mode A: Per-Trader Horizontal DAG (`rankdir: 'LR'`).
 * Includes ONLY tasks belonging to `traderId` and same-trader edges,
 * attaching clickable Cross-Trader Portal Chips (1-2) or Hub Summaries (3+).
 */
export function layoutTraderTree(
  index: BuiltTaskIndex,
  traderId: string,
  statusMaps: LiveStatusMaps | null | undefined,
  options: TraderLayoutOptions = {}
): DagLayoutResult {
  const hideCompleted = options.hideCompleted ?? false;
  const nodeWidth = options.nodeWidth ?? DEFAULT_NODE_WIDTH;
  const baseHeight = options.baseNodeHeight ?? DEFAULT_BASE_HEIGHT;
  const nodesep = options.nodesep ?? 28;
  const ranksep = options.ranksep ?? 64;
  const localeCode = options.localeCode;

  const traderTasks = index.allTasks.filter((q) => {
    if (q.traderId !== traderId) return false;
    if (hideCompleted && getTaskStatus(q.taskId, statusMaps) === TaskStatus.Success) {
      return false;
    }
    return true;
  });
  const traderTaskIds = new Set(traderTasks.map((q) => q.taskId));

  const rawEdgeMap = new Map<string, RawEdge>();
  const nodeSpecs = traderTasks.map((task) => {
    const incomingAll = resolveIncomingLinks(task, index);
    const outgoingAll = resolveOutgoingLinks(task, index);

    const incomingCross = buildPortalList(
      incomingAll,
      "incoming",
      task,
      traderId,
      index,
      statusMaps,
      localeCode
    );
    const outgoingCross = buildPortalList(
      outgoingAll,
      "outgoing",
      task,
      traderId,
      index,
      statusMaps,
      localeCode
    );

    for (const link of dedupeLinks(incomingAll)) {
      if (!traderTaskIds.has(link.sourceTaskId)) continue;
      const key = `${link.sourceTaskId}->${task.taskId}`;
      if (!rawEdgeMap.has(key)) {
        rawEdgeMap.set(key, {
          id: key,
          sourceTaskId: link.sourceTaskId,
          targetTaskId: task.taskId,
          trigger: link.trigger || "OnComplete",
          targetStatuses: link.targetStatuses ?? null,
          availableAfterSeconds: link.availableAfterSeconds ?? null,
          availableAfterSecondsMax: link.availableAfterSecondsMax ?? null,
          isCrossTrader: false,
        });
      }
    }

    for (const link of dedupeLinks(outgoingAll)) {
      if (!traderTaskIds.has(link.targetTaskId)) continue;
      const key = `${task.taskId}->${link.targetTaskId}`;
      if (!rawEdgeMap.has(key)) {
        rawEdgeMap.set(key, {
          id: key,
          sourceTaskId: task.taskId,
          targetTaskId: link.targetTaskId,
          trigger: link.trigger || "OnComplete",
          targetStatuses: link.targetStatuses ?? null,
          availableAfterSeconds: link.availableAfterSeconds ?? null,
          availableAfterSecondsMax: link.availableAfterSecondsMax ?? null,
          isCrossTrader: false,
        });
      }
    }

    const height = computeDagNodeHeight(incomingCross, outgoingCross, baseHeight);

    return {
      task,
      width: nodeWidth,
      height,
      isFocusTarget: false,
      incomingCrossTraders: incomingCross,
      outgoingCrossTraders: outgoingCross,
    };
  });

  return runDagreLayout("trader", nodeSpecs, Array.from(rawEdgeMap.values()), index, statusMaps, {
    nodesep,
    ranksep,
    truncatedByCap: false,
    totalAncestorCount: 0,
    shownAncestorCount: 0,
    notice: null,
  });
}

/**
 * Mode B: Focus Dependency Subgraph ("Path to Task").
 * Traverses across ALL traders along `unlockedBy` / `prerequisiteTaskIds`
 * (and optionally `leadsTo` when `includeDownstream` is true).
 */
export function layoutFocusSubgraph(
  index: BuiltTaskIndex,
  focusTaskId: string,
  statusMaps: LiveStatusMaps | null | undefined,
  options: FocusLayoutOptions = {}
): DagLayoutResult {
  return layoutMultiFocusSubgraph(index, [focusTaskId], statusMaps, options);
}

export function layoutMultiFocusSubgraph(
  index: BuiltTaskIndex,
  targetTaskIds: readonly string[],
  statusMaps: LiveStatusMaps | null | undefined,
  options: FocusLayoutOptions = {}
): DagLayoutResult {
  const targets = new Set(targetTaskIds.filter((id) => index.taskById.has(id)));
  const scope: FocusScope = options.scope ?? "remaining";
  const includeDownstream = options.includeDownstream ?? false;
  const maxAncestors = Math.max(targets.size, options.maxAncestors ?? DEFAULT_MAX_ANCESTORS);
  const nodeWidth = options.nodeWidth ?? DEFAULT_NODE_WIDTH;
  const nodeHeight = options.nodeHeight ?? computeDagNodeHeight(EMPTY_PORTALS, EMPTY_PORTALS);
  const nodesep = options.nodesep ?? 28;
  const ranksep = options.ranksep ?? 64;
  const localeCode = options.localeCode;

  if (!targets.size) {
    return {
      mode: "focus",
      nodes: [],
      nodeById: new Map(),
      edges: [],
      width: 0,
      height: 0,
      truncatedByCap: false,
      totalAncestorCount: 0,
      shownAncestorCount: 0,
      notice: t(localeCode, "tree.focusNotFound"),
    };
  }

  // BFS backward from all targets to find all structural ancestors and their hop distance
  const ancestorDistance = new Map<string, number>();
  const upstreamQueue = Array.from(targets, (id) => ({ id, dist: 0 }));
  for (const id of targets) ancestorDistance.set(id, 0);

  let qHead = 0;
  while (qHead < upstreamQueue.length) {
    const { id, dist } = upstreamQueue[qHead++];
    const task = index.taskById.get(id);
    if (!task) continue;

    for (const link of resolveIncomingLinks(task, index)) {
      if (!ancestorDistance.has(link.sourceTaskId)) {
        ancestorDistance.set(link.sourceTaskId, dist + 1);
        upstreamQueue.push({ id: link.sourceTaskId, dist: dist + 1 });
      }
    }
  }

  const totalAncestorCount = ancestorDistance.size - targets.size;

  // Filter according to scope ('remaining' traverses only along unsatisfied incoming links,
  // handling [Fail], [Started, Success], and [Success] requirements accurately while keeping all targets).
  let eligibleIds: string[];
  if (scope === "remaining") {
    const remainingSet = new Set(targets);
    const remQueue = Array.from(targets);
    let rHead = 0;
    while (rHead < remQueue.length) {
      const currId = remQueue[rHead++];
      const currTask = index.taskById.get(currId);
      if (!currTask) continue;

      const currStatus = getTaskStatus(currId, statusMaps);
      if (
        currStatus === TaskStatus.AvailableForStart ||
        currStatus === TaskStatus.Started ||
        currStatus === TaskStatus.AvailableForFinish ||
        currStatus === TaskStatus.Success
      ) {
        // Once a node is already unlocked/accepted/completed, its upstream start prerequisites are behind us.
        continue;
      }

      for (const link of resolveIncomingLinks(currTask, index)) {
        if (isTaskLinkSatisfied(link, statusMaps, currTask)) {
          continue;
        }
        const srcId = link.sourceTaskId;
        if (!remainingSet.has(srcId)) {
          remainingSet.add(srcId);
          remQueue.push(srcId);
        }
      }
    }
    eligibleIds = Array.from(ancestorDistance.keys()).filter((id) => remainingSet.has(id));
  } else {
    eligibleIds = Array.from(ancestorDistance.keys());
  }

  // Optional downstream traversal (BFS forward along leadsTo / dependents)
  const downstreamDistance = new Map<string, number>();
  if (includeDownstream) {
    const downQueue = Array.from(targets, (id) => ({ id, dist: 0 }));
    let dHead = 0;
    while (dHead < downQueue.length) {
      const { id, dist } = downQueue[dHead++];
      const task = index.taskById.get(id);
      if (!task) continue;
      for (const link of resolveOutgoingLinks(task, index)) {
        const tid = link.targetTaskId;
        if (!targets.has(tid) && !downstreamDistance.has(tid)) {
          downstreamDistance.set(tid, dist + 1);
          downQueue.push({ id: tid, dist: dist + 1 });
        }
      }
    }
  }

  // Apply maxAncestors cap safely (closest hops to any target first)
  let truncatedByCap = false;
  let keptUpstreamIds = eligibleIds;
  if (eligibleIds.length > maxAncestors) {
    truncatedByCap = true;
    keptUpstreamIds = [...eligibleIds]
      .sort((a, b) => {
        const da = ancestorDistance.get(a) ?? 9999;
        const db = ancestorDistance.get(b) ?? 9999;
        if (da !== db) return da - db;
        return a.localeCompare(b);
      })
      .slice(0, maxAncestors);
  }

  const keptSet = new Set<string>(keptUpstreamIds);
  if (includeDownstream) {
    const remainingBudget = Math.max(0, maxAncestors - keptSet.size + 40);
    const downOrdered = Array.from(downstreamDistance.entries())
      .filter(([id]) => !keptSet.has(id))
      .sort((a, b) => a[1] - b[1])
      .slice(0, remainingBudget);
    for (const [did] of downOrdered) {
      keptSet.add(did);
    }
  }

  const rawEdgeMap = new Map<string, RawEdge>();
  const nodeSpecs = Array.from(keptSet)
    .map((id) => index.taskById.get(id))
    .filter((q): q is TaskBranchDto => Boolean(q))
    .map((task) => {
      for (const link of resolveIncomingLinks(task, index)) {
        if (!keptSet.has(link.sourceTaskId)) continue;
        const src = index.taskById.get(link.sourceTaskId);
        const key = `${link.sourceTaskId}->${task.taskId}`;
        if (!rawEdgeMap.has(key)) {
          rawEdgeMap.set(key, {
            id: key,
            sourceTaskId: link.sourceTaskId,
            targetTaskId: task.taskId,
            trigger: link.trigger || "OnComplete",
            targetStatuses: link.targetStatuses ?? null,
            availableAfterSeconds: link.availableAfterSeconds ?? null,
            availableAfterSecondsMax: link.availableAfterSecondsMax ?? null,
            isCrossTrader: src ? src.traderId !== task.traderId : false,
          });
        }
      }

      for (const link of resolveOutgoingLinks(task, index)) {
        if (!keptSet.has(link.targetTaskId)) continue;
        const dst = index.taskById.get(link.targetTaskId);
        const key = `${task.taskId}->${link.targetTaskId}`;
        if (!rawEdgeMap.has(key)) {
          rawEdgeMap.set(key, {
            id: key,
            sourceTaskId: task.taskId,
            targetTaskId: link.targetTaskId,
            trigger: link.trigger || "OnComplete",
            targetStatuses: link.targetStatuses ?? null,
            availableAfterSeconds: link.availableAfterSeconds ?? null,
            availableAfterSecondsMax: link.availableAfterSecondsMax ?? null,
            isCrossTrader: dst ? dst.traderId !== task.traderId : false,
          });
        }
      }

      return {
        task,
        width: nodeWidth,
        height: nodeHeight,
        isFocusTarget: targets.has(task.taskId),
        incomingCrossTraders: EMPTY_PORTALS,
        outgoingCrossTraders: EMPTY_PORTALS,
      };
    });

  const upstreamTotalCount = eligibleIds.length - targets.size;
  const shownAncestorCount = keptUpstreamIds.filter(
    (id) => !targets.has(id) && index.taskById.has(id)
  ).length;
  const effectiveUpstreamCap = maxAncestors - targets.size;
  const notice = truncatedByCap
    ? t(localeCode, "tree.focusCapNotice", {
        shown: shownAncestorCount,
        total: upstreamTotalCount,
        cap: effectiveUpstreamCap,
      })
    : null;

  return runDagreLayout("focus", nodeSpecs, Array.from(rawEdgeMap.values()), index, statusMaps, {
    nodesep,
    ranksep,
    truncatedByCap,
    totalAncestorCount,
    shownAncestorCount,
    notice,
  });
}
