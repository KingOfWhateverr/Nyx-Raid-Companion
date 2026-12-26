import dagre from "@dagrejs/dagre";
import { t } from "../i18n";
import type { TaskBranchDto, TaskLinkDtoV2, TaskStatusTraderInfoDto } from "../types/api";
import { TaskStatus } from "../types/api";
import { lookupMapCI } from "./lookup";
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
export type TraderTierFilter = "all" | "ll1" | "ll2" | "ll3" | "ll4" | "chains";

export interface DagWaveColumn {
  threshold: number;
  x: number;
  width: number;
}

export interface DagSectionBand {
  id: string;
  kind: "pool" | "chains";
  loyaltyLevel: number | null;
  completedCount: number;
  totalCount: number;
  x: number;
  y: number;
  width: number;
  height: number;
  waveColumns: DagWaveColumn[];
}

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

export interface DagMilestoneMeta {
  kind: "trader_loyalty" | "pool_wave";
  traderId: string;
  traderName: string;
  loyaltyLevel: number;
  poolId?: string;
  requiredCount?: number;
  currentCount?: number;
  requiredLevel?: number | null;
  requiredStanding?: number | null;
  currentLoyaltyLevel?: number | null;
  currentStanding?: number | null;
  isMet: boolean;
}

export interface DagNodeLayout {
  taskId: string;
  task: TaskBranchDto | null;
  milestone?: DagMilestoneMeta | null;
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
  sections?: DagSectionBand[];
  availableTiers?: TraderTierFilter[];
}

export interface TraderLayoutOptions {
  hideCompleted?: boolean;
  tierFilter?: TraderTierFilter;
  poolVariables?: Readonly<Record<string, number>> | null;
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
  traderStatusById?: ReadonlyMap<string, TaskStatusTraderInfoDto> | null;
  poolVariables?: Readonly<Record<string, number>> | null;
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
  incomingCrossTraders: Pick<CrossTraderPortals, "mode" | "chips">,
  outgoingCrossTraders: Pick<CrossTraderPortals, "mode" | "chips">,
  baseHeight = NODE_HEIGHT
): number {
  const countRows = (portals: Pick<CrossTraderPortals, "mode" | "chips">): number => {
    if (portals.mode === "none") return 0;
    if (portals.mode === "chips") return Math.max(1, portals.chips.length);
    return 1;
  };
  const portalRows = countRows(incomingCrossTraders) + countRows(outgoingCrossTraders);
  if (portalRows === 0) return baseHeight;
  if (portalRows === 1) return baseHeight + 16;
  return baseHeight + 16 + (portalRows - 1) * 20;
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

  // Adjacent-rank left-to-right edges (2 points or 1 Dagre midpoint): use a clean
  // monotonic horizontal-tangent S-curve so arrows arrive level with zero vertical overshoot.
  if (pts.length <= 3) {
    const dx = Math.max(28, Math.abs(tX - sX) * 0.48);
    const c1x = sX + dx;
    const c2x = tX - dx;
    const pathD = `M ${sX.toFixed(1)} ${sY.toFixed(1)} C ${c1x.toFixed(1)} ${sY.toFixed(1)}, ${c2x.toFixed(1)} ${tY.toFixed(1)}, ${tX.toFixed(1)} ${tY.toFixed(1)}`;
    return {
      points: [
        { x: sX, y: sY },
        { x: tX, y: tY },
      ],
      pathD,
      labelPoint: { x: (sX + tX) / 2, y: (sY + tY) / 2 },
    };
  }

  // Multi-rank routed edges: convert Dagre waypoints into a monotonic cubic spline
  // with control points clamped strictly within each segment's bounding box (no hook/overshoot).
  const clamp = (v: number, a: number, b: number) =>
    Math.max(Math.min(a, b), Math.min(Math.max(a, b), v));
  let d = `M ${pts[0].x.toFixed(1)} ${pts[0].y.toFixed(1)}`;
  for (let i = 0; i < pts.length - 1; i++) {
    const p0 = pts[Math.max(0, i - 1)];
    const p1 = pts[i];
    const p2 = pts[i + 1];
    const p3 = pts[Math.min(pts.length - 1, i + 2)];

    const tension = 0.25;
    const rawC1x = p1.x + (p2.x - p0.x) * tension;
    const rawC1y = i === 0 ? p1.y : p1.y + (p2.y - p0.y) * tension;
    const rawC2x = p2.x - (p3.x - p1.x) * tension;
    const rawC2y = i === pts.length - 2 ? p2.y : p2.y - (p3.y - p1.y) * tension;
    const c1x = clamp(rawC1x, p1.x, p2.x);
    const c1y = clamp(rawC1y, p1.y, p2.y);
    const c2x = clamp(rawC2x, p1.x, p2.x);
    const c2y = clamp(rawC2y, p1.y, p2.y);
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

interface DagNodeSpec {
  nodeId?: string;
  task: TaskBranchDto | null;
  milestone?: DagMilestoneMeta | null;
  milestoneTitle?: string;
  width: number;
  height: number;
  isFocusTarget: boolean;
  incomingCrossTraders: CrossTraderPortals;
  outgoingCrossTraders: CrossTraderPortals;
}

type TaskNodeSpec = DagNodeSpec & { task: TaskBranchDto };

function getSpecNodeId(spec: DagNodeSpec): string {
  return spec.nodeId ?? spec.task?.taskId ?? "";
}

function runDagreLayout(
  mode: DagLayoutMode,
  nodeSpecs: DagNodeSpec[],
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
    const isMilA = a.milestone ? 0 : 1;
    const isMilB = b.milestone ? 0 : 1;
    if (isMilA !== isMilB) return isMilA - isMilB;
    const lvlA = a.task?.minLevel ?? a.milestone?.requiredLevel ?? 999;
    const lvlB = b.task?.minLevel ?? b.milestone?.requiredLevel ?? 999;
    if (lvlA !== lvlB) return lvlA - lvlB;
    const titleA = a.task ? getTaskDisplayTitle(a.task) : (a.milestoneTitle ?? getSpecNodeId(a));
    const titleB = b.task ? getTaskDisplayTitle(b.task) : (b.milestoneTitle ?? getSpecNodeId(b));
    return titleA.localeCompare(titleB);
  });

  for (const spec of sortedSpecs) {
    graph.setNode(getSpecNodeId(spec), {
      width: spec.width,
      height: spec.height,
    });
  }

  const { acyclicEdges, backEdges } = partitionCyclicEdges(
    sortedSpecs.map(getSpecNodeId),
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
    const id = getSpecNodeId(spec);
    const laidOut = graph.node(id);
    const centerX = laidOut?.x ?? spec.width / 2;
    const centerY = laidOut?.y ?? spec.height / 2;
    const left = Math.round(centerX - spec.width / 2);
    const top = Math.round(centerY - spec.height / 2);

    const traderId = spec.task?.traderId ?? spec.milestone?.traderId ?? "";
    const traderMeta = index.traderById.get(traderId);
    const node: DagNodeLayout = {
      taskId: id,
      task: spec.task,
      milestone: spec.milestone ?? null,
      title: spec.task ? getTaskDisplayTitle(spec.task) : (spec.milestoneTitle ?? id),
      traderId,
      traderName: traderMeta?.name ?? spec.milestone?.traderName ?? traderId,
      traderColor: index.traderColorById.get(traderId) ?? "#64748b",
      status: spec.task
        ? getTaskStatus(spec.task.taskId, statusMaps)
        : spec.milestone?.isMet
          ? TaskStatus.Success
          : TaskStatus.Locked,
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
function isPoolMemberTask(task: TaskBranchDto): boolean {
  return Boolean(
    task.questPool && task.questPool.loyaltyLevel >= 1 && task.questPool.isMember !== false
  );
}

export function layoutTraderTree(
  index: BuiltTaskIndex,
  traderId: string,
  statusMaps: LiveStatusMaps | null | undefined,
  options: TraderLayoutOptions = {}
): DagLayoutResult {
  const hideCompleted = options.hideCompleted ?? false;
  const tierFilter = options.tierFilter ?? "all";
  const poolVariables = options.poolVariables ?? null;
  const nodeWidth = options.nodeWidth ?? DEFAULT_NODE_WIDTH;
  const baseHeight = options.baseNodeHeight ?? DEFAULT_BASE_HEIGHT;
  const nodesep = options.nodesep ?? 28;
  const ranksep = options.ranksep ?? 64;
  const localeCode = options.localeCode;

  const allTraderTasks = index.allTasks.filter((q) => q.traderId === traderId);
  const poolLevelsPresent = new Set<number>();
  let hasChainTasks = false;
  for (const task of allTraderTasks) {
    if (isPoolMemberTask(task) && task.questPool) {
      poolLevelsPresent.add(task.questPool.loyaltyLevel);
    } else {
      hasChainTasks = true;
    }
  }

  // EFT 1.0 Core Traders: organize into horizontal Loyalty-Tier wave bands + Chains DAG below.
  if (poolLevelsPresent.size > 0) {
    return layoutTieredTraderTree(
      index,
      traderId,
      allTraderTasks,
      Array.from(poolLevelsPresent).sort((a, b) => a - b),
      hasChainTasks,
      statusMaps,
      {
        hideCompleted,
        tierFilter,
        poolVariables,
        nodeWidth,
        baseHeight,
        nodesep,
        ranksep,
        localeCode,
      }
    );
  }

  const traderTasks = allTraderTasks.filter((q) => {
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

function statusSortRank(status: TaskStatus): number {
  if (status === TaskStatus.Started || status === TaskStatus.AvailableForFinish) return 0;
  if (status === TaskStatus.AvailableForStart) return 1;
  if (status === TaskStatus.Locked) return 2;
  if (status === TaskStatus.Success) return 3;
  return 4;
}

function resolveTierKey(ll: number): TraderTierFilter {
  if (ll === 1) return "ll1";
  if (ll === 2) return "ll2";
  if (ll === 3) return "ll3";
  return "ll4";
}

function layoutTieredTraderTree(
  index: BuiltTaskIndex,
  traderId: string,
  allTraderTasks: readonly TaskBranchDto[],
  sortedLevels: readonly number[],
  hasChainTasks: boolean,
  statusMaps: LiveStatusMaps | null | undefined,
  opts: {
    hideCompleted: boolean;
    tierFilter: TraderTierFilter;
    poolVariables: Readonly<Record<string, number>> | null;
    nodeWidth: number;
    baseHeight: number;
    nodesep: number;
    ranksep: number;
    localeCode?: string | null;
  }
): DagLayoutResult {
  const availableTiers: TraderTierFilter[] = [
    "all",
    ...sortedLevels.map(resolveTierKey),
    ...(hasChainTasks ? (["chains"] as const) : []),
  ];
  const effectiveFilter = availableTiers.includes(opts.tierFilter) ? opts.tierFilter : "all";

  const visibleTasks = allTraderTasks.filter((q) => {
    if (opts.hideCompleted && getTaskStatus(q.taskId, statusMaps) === TaskStatus.Success) {
      return false;
    }
    if (effectiveFilter === "all") return true;
    if (effectiveFilter === "chains") return !isPoolMemberTask(q);
    return (
      isPoolMemberTask(q) &&
      q.questPool != null &&
      resolveTierKey(q.questPool.loyaltyLevel) === effectiveFilter
    );
  });
  const visibleTaskIds = new Set(visibleTasks.map((q) => q.taskId));

  const rawEdgeMap = new Map<string, RawEdge>();
  const specByTaskId = new Map<string, TaskNodeSpec>();
  for (const task of visibleTasks) {
    const incomingAll = resolveIncomingLinks(task, index);
    const outgoingAll = resolveOutgoingLinks(task, index);
    const incomingCross = buildPortalList(
      incomingAll,
      "incoming",
      task,
      traderId,
      index,
      statusMaps,
      opts.localeCode
    );
    const outgoingCross = buildPortalList(
      outgoingAll,
      "outgoing",
      task,
      traderId,
      index,
      statusMaps,
      opts.localeCode
    );
    for (const link of dedupeLinks(incomingAll)) {
      if (!visibleTaskIds.has(link.sourceTaskId)) continue;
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
      if (!visibleTaskIds.has(link.targetTaskId)) continue;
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
    specByTaskId.set(task.taskId, {
      task,
      width: opts.nodeWidth,
      height: computeDagNodeHeight(incomingCross, outgoingCross, opts.baseHeight),
      isFocusTarget: false,
      incomingCrossTraders: incomingCross,
      outgoingCrossTraders: outgoingCross,
    });
  }

  const OUTER_PAD = 28;
  const BAND_PAD_X = 20;
  const BAND_PAD_BOTTOM = 20;
  const BAND_HEADER_H = 40;
  const WAVE_HEADER_H = 26;
  const COL_GAP = 44;
  const ROW_GAP = 14;
  const BAND_GAP = 24;

  const nodes: DagNodeLayout[] = [];
  const nodeById = new Map<string, DagNodeLayout>();
  const sectionByTaskId = new Map<string, string>();
  const sections: DagSectionBand[] = [];
  let cursorY = OUTER_PAD;

  const makeNode = (spec: DagNodeSpec, x: number, y: number, sectionId: string): DagNodeLayout => {
    const task = spec.task;
    const traderId = task?.traderId ?? "";
    const traderMeta = index.traderById.get(traderId);
    const id = task?.taskId ?? getSpecNodeId(spec);
    const node: DagNodeLayout = {
      taskId: id,
      task,
      milestone: null,
      title: task ? getTaskDisplayTitle(task) : id,
      traderId,
      traderName: traderMeta?.name ?? traderId,
      traderColor: index.traderColorById.get(traderId) ?? "#64748b",
      status: task ? getTaskStatus(task.taskId, statusMaps) : TaskStatus.Locked,
      x: Math.round(x),
      y: Math.round(y),
      width: spec.width,
      height: spec.height,
      isFocusTarget: spec.isFocusTarget,
      incomingCrossTraders: spec.incomingCrossTraders,
      outgoingCrossTraders: spec.outgoingCrossTraders,
    };
    nodes.push(node);
    nodeById.set(node.taskId, node);
    sectionByTaskId.set(node.taskId, sectionId);
    return node;
  };

  for (const ll of sortedLevels) {
    const tierKey = resolveTierKey(ll);
    if (effectiveFilter !== "all" && effectiveFilter !== tierKey) continue;

    const allBandTasks = allTraderTasks.filter(
      (q) => isPoolMemberTask(q) && q.questPool?.loyaltyLevel === ll
    );
    const visibleBandSpecs = visibleTasks
      .filter((q) => isPoolMemberTask(q) && q.questPool?.loyaltyLevel === ll)
      .map((q) => specByTaskId.get(q.taskId))
      .filter((s): s is TaskNodeSpec => Boolean(s));

    if (visibleBandSpecs.length === 0) continue;

    // Count live completion from pool variable if present, falling back to completed tasks in band.
    const bandPoolIds = new Set(
      allBandTasks.map((q) => q.questPool?.poolId).filter((id): id is string => Boolean(id))
    );
    let varCompleted = 0;
    if (opts.poolVariables) {
      for (const pid of bandPoolIds) {
        const direct = opts.poolVariables[pid];
        if (typeof direct === "number" && Number.isFinite(direct)) {
          varCompleted += direct;
        }
      }
    }
    const statusCompleted = allBandTasks.filter(
      (q) => getTaskStatus(q.taskId, statusMaps) === TaskStatus.Success
    ).length;
    const completedCount = Math.min(allBandTasks.length, Math.max(varCompleted, statusCompleted));

    const byWave = new Map<number, TaskNodeSpec[]>();
    for (const spec of visibleBandSpecs) {
      const wave = Math.max(0, spec.task.questPool?.waveThreshold ?? 0);
      const list = byWave.get(wave);
      if (list) list.push(spec);
      else byWave.set(wave, [spec]);
    }

    const sortedWaves = Array.from(byWave.keys()).sort((a, b) => a - b);
    const waveColumns: DagWaveColumn[] = [];
    let colX = OUTER_PAD + BAND_PAD_X;
    let maxColHeight = 0;

    for (const wave of sortedWaves) {
      const colSpecs = byWave.get(wave) ?? [];
      colSpecs.sort((a, b) => {
        const sr =
          statusSortRank(getTaskStatus(a.task.taskId, statusMaps)) -
          statusSortRank(getTaskStatus(b.task.taskId, statusMaps));
        if (sr !== 0) return sr;
        const lvl = (a.task.minLevel ?? 999) - (b.task.minLevel ?? 999);
        if (lvl !== 0) return lvl;
        return getTaskDisplayTitle(a.task).localeCompare(getTaskDisplayTitle(b.task));
      });

      waveColumns.push({ threshold: wave, x: colX, width: opts.nodeWidth });

      let rowY = cursorY + BAND_HEADER_H + WAVE_HEADER_H;
      for (const spec of colSpecs) {
        makeNode(spec, colX, rowY, `tier-ll${ll}`);
        rowY += spec.height + ROW_GAP;
      }
      const colHeight = Math.max(0, rowY - ROW_GAP - (cursorY + BAND_HEADER_H + WAVE_HEADER_H));
      maxColHeight = Math.max(maxColHeight, colHeight);
      colX += opts.nodeWidth + COL_GAP;
    }

    const bandWidth = Math.max(
      opts.nodeWidth + BAND_PAD_X * 2,
      colX - COL_GAP + BAND_PAD_X - OUTER_PAD
    );
    const bandHeight = BAND_HEADER_H + WAVE_HEADER_H + maxColHeight + BAND_PAD_BOTTOM;
    sections.push({
      id: `tier-ll${ll}`,
      kind: "pool",
      loyaltyLevel: ll,
      completedCount,
      totalCount: allBandTasks.length,
      x: OUTER_PAD,
      y: cursorY,
      width: bandWidth,
      height: bandHeight,
      waveColumns,
    });
    cursorY += bandHeight + BAND_GAP;
  }

  // Chains & Cross-Trader band: group connected multi-step chains into ordered horizontal tracks,
  // followed by standalone cross-trader/side tasks in a tidy grid sorted by minLevel then title.
  const dagreChainEdgePoints = new Map<string, Array<{ x: number; y: number }>>();
  if (effectiveFilter === "all" || effectiveFilter === "chains") {
    const allChainTasks = allTraderTasks.filter((q) => !isPoolMemberTask(q));
    const visibleChainSpecs = visibleTasks
      .filter((q) => !isPoolMemberTask(q))
      .map((q) => specByTaskId.get(q.taskId))
      .filter((s): s is TaskNodeSpec => Boolean(s));

    if (visibleChainSpecs.length > 0) {
      const chainSpecById = new Map(visibleChainSpecs.map((s) => [s.task.taskId, s]));
      const chainEdges = Array.from(rawEdgeMap.values()).filter(
        (e) => chainSpecById.has(e.sourceTaskId) && chainSpecById.has(e.targetTaskId)
      );

      // Partition into connected components (undirected) and track in-degree for root ordering.
      const undirected = new Map<string, string[]>();
      const inDegree = new Map<string, number>();
      for (const spec of visibleChainSpecs) {
        undirected.set(spec.task.taskId, []);
        inDegree.set(spec.task.taskId, 0);
      }
      for (const edge of chainEdges) {
        undirected.get(edge.sourceTaskId)?.push(edge.targetTaskId);
        undirected.get(edge.targetTaskId)?.push(edge.sourceTaskId);
        inDegree.set(edge.targetTaskId, (inDegree.get(edge.targetTaskId) ?? 0) + 1);
      }

      const visited = new Set<string>();
      const multiStepChains: TaskNodeSpec[][] = [];
      const standaloneSpecs: TaskNodeSpec[] = [];

      for (const spec of visibleChainSpecs) {
        if (visited.has(spec.task.taskId)) continue;
        const compIds: string[] = [];
        const queue = [spec.task.taskId];
        visited.add(spec.task.taskId);
        while (queue.length > 0) {
          const cur = queue.shift();
          if (!cur) continue;
          compIds.push(cur);
          for (const next of undirected.get(cur) ?? []) {
            if (!visited.has(next)) {
              visited.add(next);
              queue.push(next);
            }
          }
        }
        const compSpecs = compIds
          .map((id) => chainSpecById.get(id))
          .filter((s): s is TaskNodeSpec => Boolean(s));
        if (compSpecs.length > 1) {
          multiStepChains.push(compSpecs);
        } else if (compSpecs.length === 1) {
          standaloneSpecs.push(compSpecs[0]);
        }
      }

      const getComponentSortMeta = (comp: TaskNodeSpec[]) => {
        const roots = comp.filter((s) => (inDegree.get(s.task.taskId) ?? 0) === 0);
        const candidates = roots.length > 0 ? roots : comp;
        const minLvl = Math.min(...candidates.map((s) => s.task.minLevel ?? 999));
        const firstTitle =
          candidates
            .map((s) => getTaskDisplayTitle(s.task))
            .sort((a, b) => a.localeCompare(b))[0] ?? "";
        return { minLvl, firstTitle };
      };

      multiStepChains.sort((a, b) => {
        const ma = getComponentSortMeta(a);
        const mb = getComponentSortMeta(b);
        if (ma.minLvl !== mb.minLvl) return ma.minLvl - mb.minLvl;
        if (b.length !== a.length) return b.length - a.length;
        return ma.firstTitle.localeCompare(mb.firstTitle);
      });

      standaloneSpecs.sort((a, b) => {
        const lvl = (a.task.minLevel ?? 999) - (b.task.minLevel ?? 999);
        if (lvl !== 0) return lvl;
        return getTaskDisplayTitle(a.task).localeCompare(getTaskDisplayTitle(b.task));
      });

      const CHAIN_TRACK_GAP = 24;
      const STANDALONE_GAP = 28;
      const STANDALONE_COL_GAP = 32;
      const contentStartX = OUTER_PAD + BAND_PAD_X;
      const contentStartY = cursorY + BAND_HEADER_H + 8;
      let trackY = contentStartY;
      let maxTrackWidth = opts.nodeWidth;

      for (const compSpecs of multiStepChains) {
        const compIdSet = new Set(compSpecs.map((s) => s.task.taskId));
        const compEdges = chainEdges.filter(
          (e) => compIdSet.has(e.sourceTaskId) && compIdSet.has(e.targetTaskId)
        );
        const compLayout = runDagreLayout("trader", compSpecs, compEdges, index, statusMaps, {
          nodesep: opts.nodesep,
          ranksep: opts.ranksep,
          truncatedByCap: false,
          totalAncestorCount: 0,
          shownAncestorCount: 0,
          notice: null,
        });

        let minX = Infinity;
        let minY = Infinity;
        let maxR = 0;
        let maxB = 0;
        for (const n of compLayout.nodes) {
          minX = Math.min(minX, n.x);
          minY = Math.min(minY, n.y);
          maxR = Math.max(maxR, n.x + n.width);
          maxB = Math.max(maxB, n.y + n.height);
        }
        if (!Number.isFinite(minX)) minX = 0;
        if (!Number.isFinite(minY)) minY = 0;

        const offsetX = contentStartX - minX;
        const offsetY = trackY - minY;
        for (const n of compLayout.nodes) {
          const spec = chainSpecById.get(n.taskId);
          if (spec) {
            makeNode(spec, n.x + offsetX, n.y + offsetY, "tier-chains");
          }
        }
        for (const e of compLayout.edges) {
          if (!e.isBackEdge && e.points.length > 0) {
            dagreChainEdgePoints.set(
              e.id,
              e.points.map((pt) => ({ x: pt.x + offsetX, y: pt.y + offsetY }))
            );
          }
        }

        const compW = Math.max(opts.nodeWidth, maxR - minX);
        const compH = Math.max(opts.baseHeight, maxB - minY);
        maxTrackWidth = Math.max(maxTrackWidth, compW);
        trackY += compH + CHAIN_TRACK_GAP;
      }

      if (standaloneSpecs.length > 0) {
        if (multiStepChains.length > 0) {
          trackY += STANDALONE_GAP - CHAIN_TRACK_GAP;
        }
        const fitCols = Math.max(
          1,
          Math.floor((maxTrackWidth + STANDALONE_COL_GAP) / (opts.nodeWidth + STANDALONE_COL_GAP))
        );
        const targetCols = Math.min(
          standaloneSpecs.length,
          Math.max(fitCols, Math.min(4, standaloneSpecs.length))
        );
        for (let i = 0; i < standaloneSpecs.length; i += targetCols) {
          const rowSpecs = standaloneSpecs.slice(i, i + targetCols);
          let rowHeight = opts.baseHeight;
          for (let col = 0; col < rowSpecs.length; col++) {
            const spec = rowSpecs[col];
            const x = contentStartX + col * (opts.nodeWidth + STANDALONE_COL_GAP);
            makeNode(spec, x, trackY, "tier-chains");
            rowHeight = Math.max(rowHeight, spec.height);
          }
          const rowW =
            rowSpecs.length * opts.nodeWidth +
            Math.max(0, rowSpecs.length - 1) * STANDALONE_COL_GAP;
          maxTrackWidth = Math.max(maxTrackWidth, rowW);
          trackY += rowHeight + ROW_GAP;
        }
        trackY -= ROW_GAP;
      } else if (multiStepChains.length > 0) {
        trackY -= CHAIN_TRACK_GAP;
      }

      const contentW = Math.max(opts.nodeWidth, maxTrackWidth);
      const contentH = Math.max(opts.baseHeight, trackY - contentStartY);
      const bandWidth = contentW + BAND_PAD_X * 2;
      const bandHeight = BAND_HEADER_H + 8 + contentH + BAND_PAD_BOTTOM;
      const chainCompleted = allChainTasks.filter(
        (q) => getTaskStatus(q.taskId, statusMaps) === TaskStatus.Success
      ).length;

      sections.push({
        id: "tier-chains",
        kind: "chains",
        loyaltyLevel: null,
        completedCount: chainCompleted,
        totalCount: allChainTasks.length,
        x: OUTER_PAD,
        y: cursorY,
        width: bandWidth,
        height: bandHeight,
        waveColumns: [],
      });
      cursorY += bandHeight + BAND_GAP;
    }
  }

  // Align LL1-LL4 pool bands to a shared pool width without stretching them across a wide Chains DAG.
  const unifiedPoolWidth = sections
    .filter((s) => s.kind === "pool")
    .reduce((max, s) => Math.max(max, s.width), 0);
  for (const section of sections) {
    if (section.kind === "pool") {
      section.width = unifiedPoolWidth;
    } else if (unifiedPoolWidth > section.width) {
      section.width = unifiedPoolWidth;
    }
  }
  const maxSectionWidth = sections.reduce((max, s) => Math.max(max, s.width), 0);

  // Draw only intra-section edges so cross-band Pool -> Chains prerequisites do not cut vertically through unrelated LL bands.
  const allEdges = Array.from(rawEdgeMap.values()).filter((e) => {
    const srcSec = sectionByTaskId.get(e.sourceTaskId);
    const dstSec = sectionByTaskId.get(e.targetTaskId);
    return srcSec !== undefined && srcSec === dstSec;
  });
  const { acyclicEdges, backEdges } = partitionCyclicEdges(
    nodes.map((n) => n.taskId),
    allEdges
  );
  const edges: DagEdgeLayout[] = [];
  let maxRight = OUTER_PAD + maxSectionWidth;
  let maxBottom = Math.max(OUTER_PAD, cursorY - BAND_GAP);

  for (const edge of acyclicEdges) {
    const source = nodeById.get(edge.sourceTaskId);
    const target = nodeById.get(edge.targetTaskId);
    if (!source || !target) continue;
    const routed = buildSmoothEdgePath(source, target, dagreChainEdgePoints.get(edge.id), false);
    for (const pt of routed.points) {
      maxRight = Math.max(maxRight, pt.x);
      maxBottom = Math.max(maxBottom, pt.y + 12);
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

  return {
    mode: "trader",
    nodes,
    nodeById,
    edges,
    width: Math.max(240, Math.ceil(maxRight + OUTER_PAD)),
    height: Math.max(160, Math.ceil(maxBottom + OUTER_PAD)),
    truncatedByCap: false,
    totalAncestorCount: 0,
    shownAncestorCount: 0,
    notice: null,
    sections,
    availableTiers,
  };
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
  const nodeSpecs: DagNodeSpec[] = Array.from(keptSet)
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
        nodeId: task.taskId,
        task,
        milestone: null,
        width: nodeWidth,
        height: nodeHeight,
        isFocusTarget: targets.has(task.taskId),
        incomingCrossTraders: EMPTY_PORTALS,
        outgoingCrossTraders: EMPTY_PORTALS,
      };
    });

  // Synthesize upstream Trader Loyalty (LL2-4) & Wave milestone nodes so EFT 1.0 loyalty-tier
  // tasks (like Ragman LL2 Ballet Lover) show what unlocks them instead of floating alone.
  const traderStatusById = options.traderStatusById ?? null;
  const poolVariables = options.poolVariables ?? null;
  const completedPoolMembersByPoolId = new Map<string, number>();
  for (const q of index.allTasks) {
    const pool = q.questPool;
    if (!pool || pool.isMember === false) continue;
    if (getTaskStatus(q.taskId, statusMaps) === TaskStatus.Success) {
      completedPoolMembersByPoolId.set(
        pool.poolId,
        (completedPoolMembersByPoolId.get(pool.poolId) ?? 0) + 1
      );
    }
  }

  const milestoneSpecsById = new Map<string, DagNodeSpec>();
  const milestoneHeight = Math.max(72, nodeHeight - 14);

  const ensureLoyaltyMilestone = (traderId: string, loyaltyLevel: number): string | null => {
    const traderMeta = lookupMapCI(index.traderById, traderId);
    const canonicalTraderId = traderMeta?.traderId ?? traderId;
    const traderName = traderMeta?.name ?? traderId;
    const info = lookupMapCI(traderStatusById, canonicalTraderId);
    const currentLL = info?.loyaltyLevel ?? null;
    const isMet = currentLL !== null && currentLL >= loyaltyLevel;
    if (scope === "remaining" && isMet) return null;

    const id = `milestone:ll:${canonicalTraderId.toLowerCase()}:${loyaltyLevel}`;
    if (!milestoneSpecsById.has(id)) {
      const threshold = traderMeta?.loyaltyThresholds?.find(
        (th) => th.loyaltyLevel === loyaltyLevel
      );
      const meta: DagMilestoneMeta = {
        kind: "trader_loyalty",
        traderId: canonicalTraderId,
        traderName,
        loyaltyLevel,
        requiredLevel: threshold?.minLevel ?? null,
        requiredStanding: threshold?.minStanding ?? null,
        currentLoyaltyLevel: currentLL,
        currentStanding: info?.standing ?? null,
        isMet,
      };
      milestoneSpecsById.set(id, {
        nodeId: id,
        task: null,
        milestone: meta,
        milestoneTitle: `${traderName} LL${loyaltyLevel}`,
        width: nodeWidth,
        height: milestoneHeight,
        isFocusTarget: false,
        incomingCrossTraders: EMPTY_PORTALS,
        outgoingCrossTraders: EMPTY_PORTALS,
      });
    }
    return id;
  };

  const ensureWaveMilestone = (
    poolId: string,
    traderId: string,
    loyaltyLevel: number,
    requiredCount: number
  ): string | null => {
    const traderMeta = lookupMapCI(index.traderById, traderId);
    const canonicalTraderId = traderMeta?.traderId ?? traderId;
    const traderName = traderMeta?.name ?? traderId;
    const currentCount = Math.max(
      poolVariables?.[poolId] ?? 0,
      completedPoolMembersByPoolId.get(poolId) ?? 0
    );
    const isMet = currentCount >= requiredCount;
    if (scope === "remaining" && isMet) return null;

    const id = `milestone:wave:${poolId.toLowerCase()}:${requiredCount}`;
    if (!milestoneSpecsById.has(id)) {
      const meta: DagMilestoneMeta = {
        kind: "pool_wave",
        traderId: canonicalTraderId,
        traderName,
        loyaltyLevel,
        poolId,
        requiredCount,
        currentCount,
        isMet,
      };
      milestoneSpecsById.set(id, {
        nodeId: id,
        task: null,
        milestone: meta,
        milestoneTitle: `${traderName} LL${loyaltyLevel} · Complete ${requiredCount}`,
        width: nodeWidth,
        height: milestoneHeight,
        isFocusTarget: false,
        incomingCrossTraders: EMPTY_PORTALS,
        outgoingCrossTraders: EMPTY_PORTALS,
      });
    }
    return id;
  };

  const addMilestoneEdge = (sourceId: string, targetId: string, isCrossTrader: boolean): void => {
    const key = `${sourceId}->${targetId}`;
    if (!rawEdgeMap.has(key)) {
      rawEdgeMap.set(key, {
        id: key,
        sourceTaskId: sourceId,
        targetTaskId: targetId,
        trigger: "OnComplete",
        targetStatuses: null,
        availableAfterSeconds: null,
        availableAfterSecondsMax: null,
        isCrossTrader,
      });
    }
  };

  for (const taskId of keptSet) {
    const task = index.taskById.get(taskId);
    if (!task) continue;
    const status = getTaskStatus(taskId, statusMaps);
    if (
      scope === "remaining" &&
      (status === TaskStatus.AvailableForStart ||
        status === TaskStatus.Started ||
        status === TaskStatus.AvailableForFinish ||
        status === TaskStatus.Success)
    ) {
      continue;
    }

    const coveredLoyaltyKeys = new Set<string>();
    const pool = task.questPool;
    if (pool && pool.loyaltyLevel >= 1) {
      const poolTraderId = pool.traderId || task.traderId;
      const llNodeId =
        pool.loyaltyLevel >= 2 ? ensureLoyaltyMilestone(poolTraderId, pool.loyaltyLevel) : null;
      if (pool.loyaltyLevel >= 2) {
        coveredLoyaltyKeys.add(`${poolTraderId.toLowerCase()}:${pool.loyaltyLevel}`);
      }
      const waveNodeId =
        pool.waveThreshold > 0
          ? ensureWaveMilestone(pool.poolId, poolTraderId, pool.loyaltyLevel, pool.waveThreshold)
          : null;

      const isCross = poolTraderId.toLowerCase() !== task.traderId.toLowerCase();
      if (llNodeId && waveNodeId) {
        addMilestoneEdge(llNodeId, waveNodeId, false);
        addMilestoneEdge(waveNodeId, task.taskId, isCross);
      } else if (waveNodeId) {
        addMilestoneEdge(waveNodeId, task.taskId, isCross);
      } else if (llNodeId) {
        addMilestoneEdge(llNodeId, task.taskId, isCross);
      }
    }

    for (const req of task.startRequirements ?? []) {
      if (
        req.kind.trim().toLowerCase() !== "traderloyalty" ||
        !req.traderId ||
        req.value == null ||
        req.value < 2
      ) {
        continue;
      }
      const reqLL = Math.round(req.value);
      const key = `${req.traderId.toLowerCase()}:${reqLL}`;
      if (coveredLoyaltyKeys.has(key)) continue;
      coveredLoyaltyKeys.add(key);
      const llNodeId = ensureLoyaltyMilestone(req.traderId, reqLL);
      if (llNodeId) {
        addMilestoneEdge(
          llNodeId,
          task.taskId,
          req.traderId.toLowerCase() !== task.traderId.toLowerCase()
        );
      }
    }
  }

  for (const ms of milestoneSpecsById.values()) {
    nodeSpecs.push(ms);
  }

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
