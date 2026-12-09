import dagre from "@dagrejs/dagre";
import type { QuestBranchDto, QuestLinkDtoV2 } from "../types/api";
import { QuestStatus } from "../types/api";
import {
  classifyEdgeTrigger,
  dedupeLinks,
  formatDurationSeconds,
  getQuestDisplayTitle,
  getQuestStatus,
  type BuiltQuestIndex,
  type EdgeTriggerKind,
  type LiveStatusMaps,
} from "./questIndex";

export type DagLayoutMode = "trader" | "focus";
export type FocusScope = "remaining" | "all";

export interface CrossTraderPortalChip {
  questId: string;
  traderId: string;
  traderName: string;
  traderColor: string;
  title: string;
  trigger: string;
  availableAfterSeconds: number | null;
  status: QuestStatus;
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
  questId: string;
  quest: QuestBranchDto;
  title: string;
  traderId: string;
  traderName: string;
  traderColor: string;
  status: QuestStatus;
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
  sourceQuestId: string;
  targetQuestId: string;
  trigger: string;
  availableAfterSeconds: number | null;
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
  notice: string | null;
}

export interface TraderLayoutOptions {
  hideCompleted?: boolean;
  nodeWidth?: number;
  baseNodeHeight?: number;
  nodesep?: number;
  ranksep?: number;
}

export interface FocusLayoutOptions {
  scope?: FocusScope;
  includeDownstream?: boolean;
  maxAncestors?: number;
  nodeWidth?: number;
  nodeHeight?: number;
  nodesep?: number;
  ranksep?: number;
}

const DEFAULT_NODE_WIDTH = 244;
const DEFAULT_BASE_HEIGHT = 76;
const DEFAULT_FOCUS_HEIGHT = 82;
const DEFAULT_MAX_ANCESTORS = 220;
const EMPTY_PORTALS: CrossTraderPortals = {
  mode: "none",
  chips: [],
  hub: null,
  allLinks: [],
};

function buildPortalList(
  links: readonly QuestLinkDtoV2[],
  direction: "incoming" | "outgoing",
  ownerTraderId: string,
  index: BuiltQuestIndex,
  statusMaps: LiveStatusMaps | null | undefined
): CrossTraderPortals {
  const seenQuestIds = new Set<string>();
  const allLinks: CrossTraderPortalChip[] = [];

  for (const link of links) {
    const otherQuestId =
      direction === "incoming" ? link.sourceQuestId : link.targetQuestId;
    if (!otherQuestId || seenQuestIds.has(otherQuestId)) {
      continue;
    }

    const otherQuest = index.questById.get(otherQuestId);
    if (!otherQuest || otherQuest.traderId === ownerTraderId) {
      continue;
    }

    seenQuestIds.add(otherQuestId);
    const traderMeta = index.traderById.get(otherQuest.traderId);
    const traderName = traderMeta?.name ?? otherQuest.traderId;
    const traderColor = index.traderColorById.get(otherQuest.traderId) ?? "#64748b";

    allLinks.push({
      questId: otherQuestId,
      traderId: otherQuest.traderId,
      traderName,
      traderColor,
      title: getQuestDisplayTitle(otherQuest),
      trigger: link.trigger || "OnComplete",
      availableAfterSeconds: link.availableAfterSeconds ?? null,
      status: getQuestStatus(otherQuestId, statusMaps),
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

  const completedCount = allLinks.filter(
    (item) => item.status === QuestStatus.Success
  ).length;
  const totalCount = allLinks.length;
  const label =
    direction === "incoming"
      ? `${completedCount}/${totalCount} Cross-Trader Prereqs`
      : `${completedCount}/${totalCount} Cross-Trader Unlocks`;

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
  sourceQuestId: string;
  targetQuestId: string;
  trigger: string;
  availableAfterSeconds: number | null;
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
    if (edge.sourceQuestId === edge.targetQuestId) {
      continue;
    }
    adj.get(edge.sourceQuestId)?.push(edge);
  }

  const state = new Map<string, 0 | 1 | 2>(); // 0=unvisited, 1=visiting, 2=done
  const backEdgeIds = new Set<string>();

  const dfs = (u: string) => {
    state.set(u, 1);
    for (const edge of adj.get(u) ?? []) {
      const vState = state.get(edge.targetQuestId) ?? 0;
      if (vState === 1) {
        backEdgeIds.add(edge.id);
      } else if (vState === 0) {
        dfs(edge.targetQuestId);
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
    if (edge.sourceQuestId === edge.targetQuestId || backEdgeIds.has(edge.id)) {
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

  const interior =
    dagrePoints && dagrePoints.length > 2 ? dagrePoints.slice(1, -1) : [];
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

  // Smooth spline through Dagre interior waypoints using Catmull-Rom -> Cubic Bezier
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
    quest: QuestBranchDto;
    width: number;
    height: number;
    isFocusTarget: boolean;
    incomingCrossTraders: CrossTraderPortals;
    outgoingCrossTraders: CrossTraderPortals;
  }>,
  rawEdges: RawEdge[],
  index: BuiltQuestIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  options: { nodesep: number; ranksep: number; truncatedByCap: boolean; totalAncestorCount: number; notice: string | null }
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
    const lvlA = a.quest.minLevel ?? 999;
    const lvlB = b.quest.minLevel ?? 999;
    if (lvlA !== lvlB) return lvlA - lvlB;
    return getQuestDisplayTitle(a.quest).localeCompare(getQuestDisplayTitle(b.quest));
  });

  for (const spec of sortedSpecs) {
    graph.setNode(spec.quest.questId, {
      width: spec.width,
      height: spec.height,
    });
  }

  const { acyclicEdges, backEdges } = partitionCyclicEdges(
    sortedSpecs.map((s) => s.quest.questId),
    rawEdges
  );

  for (const edge of acyclicEdges) {
    graph.setEdge(edge.sourceQuestId, edge.targetQuestId, {
      id: edge.id,
    });
  }

  dagre.layout(graph);

  const nodes: DagNodeLayout[] = [];
  const nodeById = new Map<string, DagNodeLayout>();
  let maxRight = 0;
  let maxBottom = 0;

  for (const spec of sortedSpecs) {
    const laidOut = graph.node(spec.quest.questId);
    const centerX = laidOut?.x ?? spec.width / 2;
    const centerY = laidOut?.y ?? spec.height / 2;
    const left = Math.round(centerX - spec.width / 2);
    const top = Math.round(centerY - spec.height / 2);

    const traderMeta = index.traderById.get(spec.quest.traderId);
    const node: DagNodeLayout = {
      questId: spec.quest.questId,
      quest: spec.quest,
      title: getQuestDisplayTitle(spec.quest),
      traderId: spec.quest.traderId,
      traderName: traderMeta?.name ?? spec.quest.traderId,
      traderColor: index.traderColorById.get(spec.quest.traderId) ?? "#64748b",
      status: getQuestStatus(spec.quest.questId, statusMaps),
      x: left,
      y: top,
      width: spec.width,
      height: spec.height,
      isFocusTarget: spec.isFocusTarget,
      incomingCrossTraders: spec.incomingCrossTraders,
      outgoingCrossTraders: spec.outgoingCrossTraders,
    };

    nodes.push(node);
    nodeById.set(node.questId, node);
    maxRight = Math.max(maxRight, left + spec.width);
    maxBottom = Math.max(maxBottom, top + spec.height);
  }

  const edges: DagEdgeLayout[] = [];
  for (const edge of acyclicEdges) {
    const source = nodeById.get(edge.sourceQuestId);
    const target = nodeById.get(edge.targetQuestId);
    if (!source || !target) continue;

    const dagreEdge = graph.edge(edge.sourceQuestId, edge.targetQuestId);
    const routed = buildSmoothEdgePath(source, target, dagreEdge?.points, false);
    edges.push({
      id: edge.id,
      sourceQuestId: edge.sourceQuestId,
      targetQuestId: edge.targetQuestId,
      trigger: edge.trigger,
      availableAfterSeconds: edge.availableAfterSeconds,
      timegateLabel: formatDurationSeconds(edge.availableAfterSeconds),
      styleKind: classifyEdgeTrigger(edge.trigger),
      isCrossTrader: edge.isCrossTrader,
      isBackEdge: false,
      ...routed,
    });
  }

  for (const edge of backEdges) {
    const source = nodeById.get(edge.sourceQuestId);
    const target = nodeById.get(edge.targetQuestId);
    if (!source || !target) continue;

    const routed = buildSmoothEdgePath(source, target, undefined, true);
    for (const pt of routed.points) {
      maxRight = Math.max(maxRight, pt.x);
      maxBottom = Math.max(maxBottom, pt.y + 16);
    }
    edges.push({
      id: edge.id,
      sourceQuestId: edge.sourceQuestId,
      targetQuestId: edge.targetQuestId,
      trigger: edge.trigger,
      availableAfterSeconds: edge.availableAfterSeconds,
      timegateLabel: formatDurationSeconds(edge.availableAfterSeconds),
      styleKind: classifyEdgeTrigger(edge.trigger),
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
    notice: options.notice,
  };
}

function resolveIncomingLinks(
  quest: QuestBranchDto,
  index: BuiltQuestIndex
): QuestLinkDtoV2[] {
  const bySource = new Map<string, QuestLinkDtoV2>();
  for (const edge of quest.unlockedBy ?? []) {
    if (edge.sourceQuestId && index.questById.has(edge.sourceQuestId)) {
      bySource.set(edge.sourceQuestId, edge);
    }
  }
  for (const pid of quest.prerequisiteQuestIds ?? []) {
    if (pid && index.questById.has(pid) && !bySource.has(pid)) {
      bySource.set(pid, {
        trigger: "OnComplete",
        sourceQuestId: pid,
        targetQuestId: quest.questId,
        targetTraderId: quest.traderId,
        targetStatuses: [QuestStatus.Success],
        availableAfterSeconds: null,
      });
    }
  }
  return Array.from(bySource.values());
}

function resolveOutgoingLinks(
  quest: QuestBranchDto,
  index: BuiltQuestIndex
): QuestLinkDtoV2[] {
  const byTarget = new Map<string, QuestLinkDtoV2>();
  for (const edge of quest.leadsTo ?? []) {
    if (edge.targetQuestId && index.questById.has(edge.targetQuestId)) {
      byTarget.set(edge.targetQuestId, edge);
    }
  }
  for (const depId of index.dependentsByQuestId.get(quest.questId) ?? []) {
    if (depId && index.questById.has(depId) && !byTarget.has(depId)) {
      const target = index.questById.get(depId)!;
      byTarget.set(depId, {
        trigger: "OnComplete",
        sourceQuestId: quest.questId,
        targetQuestId: depId,
        targetTraderId: target.traderId,
        targetStatuses: [QuestStatus.Success],
        availableAfterSeconds: null,
      });
    }
  }
  return Array.from(byTarget.values());
}

/**
 * Mode A: Per-Trader Horizontal DAG (`rankdir: 'LR'`).
 * Includes ONLY quests belonging to `traderId` and same-trader edges,
 * attaching clickable Cross-Trader Portal Chips (1-2) or Hub Summaries (3+).
 */
export function layoutTraderTree(
  index: BuiltQuestIndex,
  traderId: string,
  statusMaps: LiveStatusMaps | null | undefined,
  options: TraderLayoutOptions = {}
): DagLayoutResult {
  const hideCompleted = options.hideCompleted ?? false;
  const nodeWidth = options.nodeWidth ?? DEFAULT_NODE_WIDTH;
  const baseHeight = options.baseNodeHeight ?? DEFAULT_BASE_HEIGHT;
  const nodesep = options.nodesep ?? 28;
  const ranksep = options.ranksep ?? 64;

  const traderQuests = index.allQuests.filter((q) => {
    if (q.traderId !== traderId) return false;
    if (hideCompleted && getQuestStatus(q.questId, statusMaps) === QuestStatus.Success) {
      return false;
    }
    return true;
  });
  const traderQuestIds = new Set(traderQuests.map((q) => q.questId));

  const rawEdgeMap = new Map<string, RawEdge>();
  const nodeSpecs = traderQuests.map((quest) => {
    const incomingAll = resolveIncomingLinks(quest, index);
    const outgoingAll = resolveOutgoingLinks(quest, index);

    const incomingCross = buildPortalList(
      incomingAll,
      "incoming",
      traderId,
      index,
      statusMaps
    );
    const outgoingCross = buildPortalList(
      outgoingAll,
      "outgoing",
      traderId,
      index,
      statusMaps
    );

    for (const link of dedupeLinks(incomingAll)) {
      if (!traderQuestIds.has(link.sourceQuestId)) continue;
      const key = `${link.sourceQuestId}->${quest.questId}`;
      if (!rawEdgeMap.has(key)) {
        rawEdgeMap.set(key, {
          id: key,
          sourceQuestId: link.sourceQuestId,
          targetQuestId: quest.questId,
          trigger: link.trigger || "OnComplete",
          availableAfterSeconds: link.availableAfterSeconds ?? null,
          isCrossTrader: false,
        });
      }
    }

    for (const link of dedupeLinks(outgoingAll)) {
      if (!traderQuestIds.has(link.targetQuestId)) continue;
      const key = `${quest.questId}->${link.targetQuestId}`;
      if (!rawEdgeMap.has(key)) {
        rawEdgeMap.set(key, {
          id: key,
          sourceQuestId: quest.questId,
          targetQuestId: link.targetQuestId,
          trigger: link.trigger || "OnComplete",
          availableAfterSeconds: link.availableAfterSeconds ?? null,
          isCrossTrader: false,
        });
      }
    }

    const portalRows =
      (incomingCross.mode !== "none" ? 1 : 0) +
      (outgoingCross.mode !== "none" ? 1 : 0);
    const height = baseHeight + portalRows * 24;

    return {
      quest,
      width: nodeWidth,
      height,
      isFocusTarget: false,
      incomingCrossTraders: incomingCross,
      outgoingCrossTraders: outgoingCross,
    };
  });

  return runDagreLayout(
    "trader",
    nodeSpecs,
    Array.from(rawEdgeMap.values()),
    index,
    statusMaps,
    {
      nodesep,
      ranksep,
      truncatedByCap: false,
      totalAncestorCount: 0,
      notice: null,
    }
  );
}

/**
 * Mode B: Focus Dependency Subgraph ("Path to Quest").
 * Traverses across ALL traders along `unlockedBy` / `prerequisiteQuestIds`
 * (and optionally `leadsTo` when `includeDownstream` is true).
 */
export function layoutFocusSubgraph(
  index: BuiltQuestIndex,
  focusQuestId: string,
  statusMaps: LiveStatusMaps | null | undefined,
  options: FocusLayoutOptions = {}
): DagLayoutResult {
  const scope: FocusScope = options.scope ?? "remaining";
  const includeDownstream = options.includeDownstream ?? false;
  const maxAncestors = options.maxAncestors ?? DEFAULT_MAX_ANCESTORS;
  const nodeWidth = options.nodeWidth ?? DEFAULT_NODE_WIDTH;
  const nodeHeight = options.nodeHeight ?? DEFAULT_FOCUS_HEIGHT;
  const nodesep = options.nodesep ?? 28;
  const ranksep = options.ranksep ?? 64;

  const focusQuest = index.questById.get(focusQuestId);
  if (!focusQuest) {
    return {
      mode: "focus",
      nodes: [],
      nodeById: new Map(),
      edges: [],
      width: 0,
      height: 0,
      truncatedByCap: false,
      totalAncestorCount: 0,
      notice: "Focus quest was not found in the active index.",
    };
  }

  // BFS backward from focusQuestId to find all ancestors and their hop distance
  const ancestorDistance = new Map<string, number>();
  const upstreamQueue: Array<{ id: string; dist: number }> = [
    { id: focusQuestId, dist: 0 },
  ];
  ancestorDistance.set(focusQuestId, 0);

  let qHead = 0;
  while (qHead < upstreamQueue.length) {
    const { id, dist } = upstreamQueue[qHead++];
    const quest = index.questById.get(id);
    if (!quest) continue;

    for (const link of resolveIncomingLinks(quest, index)) {
      if (!ancestorDistance.has(link.sourceQuestId)) {
        ancestorDistance.set(link.sourceQuestId, dist + 1);
        upstreamQueue.push({ id: link.sourceQuestId, dist: dist + 1 });
      }
    }
  }

  const totalAncestorCount = Math.max(0, ancestorDistance.size - 1);

  // Filter according to scope ('remaining' drops completed ancestors, keeping focus quest)
  const eligibleIds: string[] = [];
  for (const id of ancestorDistance.keys()) {
    if (id === focusQuestId) {
      eligibleIds.push(id);
      continue;
    }
    if (scope === "remaining") {
      const st = getQuestStatus(id, statusMaps);
      if (st === QuestStatus.Success) {
        continue;
      }
    }
    eligibleIds.push(id);
  }

  // Optional downstream traversal (BFS forward along leadsTo / dependents)
  const downstreamDistance = new Map<string, number>();
  if (includeDownstream) {
    const downQueue: Array<{ id: string; dist: number }> = [
      { id: focusQuestId, dist: 0 },
    ];
    let dHead = 0;
    while (dHead < downQueue.length) {
      const { id, dist } = downQueue[dHead++];
      const quest = index.questById.get(id);
      if (!quest) continue;
      for (const link of resolveOutgoingLinks(quest, index)) {
        const tid = link.targetQuestId;
        if (!ancestorDistance.has(tid) && !downstreamDistance.has(tid)) {
          downstreamDistance.set(tid, dist + 1);
          downQueue.push({ id: tid, dist: dist + 1 });
        }
      }
    }
  }

  // Apply maxAncestors cap safely (closest hops to focusQuestId first)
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
      .sort((a, b) => a[1] - b[1])
      .slice(0, remainingBudget);
    for (const [did] of downOrdered) {
      keptSet.add(did);
    }
  }

  const rawEdgeMap = new Map<string, RawEdge>();
  const nodeSpecs = Array.from(keptSet)
    .map((id) => index.questById.get(id))
    .filter((q): q is QuestBranchDto => Boolean(q))
    .map((quest) => {
      for (const link of resolveIncomingLinks(quest, index)) {
        if (!keptSet.has(link.sourceQuestId)) continue;
        const src = index.questById.get(link.sourceQuestId);
        const key = `${link.sourceQuestId}->${quest.questId}`;
        if (!rawEdgeMap.has(key)) {
          rawEdgeMap.set(key, {
            id: key,
            sourceQuestId: link.sourceQuestId,
            targetQuestId: quest.questId,
            trigger: link.trigger || "OnComplete",
            availableAfterSeconds: link.availableAfterSeconds ?? null,
            isCrossTrader: src ? src.traderId !== quest.traderId : false,
          });
        }
      }

      for (const link of resolveOutgoingLinks(quest, index)) {
        if (!keptSet.has(link.targetQuestId)) continue;
        const dst = index.questById.get(link.targetQuestId);
        const key = `${quest.questId}->${link.targetQuestId}`;
        if (!rawEdgeMap.has(key)) {
          rawEdgeMap.set(key, {
            id: key,
            sourceQuestId: quest.questId,
            targetQuestId: link.targetQuestId,
            trigger: link.trigger || "OnComplete",
            availableAfterSeconds: link.availableAfterSeconds ?? null,
            isCrossTrader: dst ? dst.traderId !== quest.traderId : false,
          });
        }
      }

      return {
        quest,
        width: nodeWidth,
        height: nodeHeight,
        isFocusTarget: quest.questId === focusQuestId,
        incomingCrossTraders: EMPTY_PORTALS,
        outgoingCrossTraders: EMPTY_PORTALS,
      };
    });

  const notice = truncatedByCap
    ? `Showing ${keptUpstreamIds.length} nearest quests out of ${eligibleIds.length} total prerequisites (cap: ${maxAncestors}). Switch to Remaining to focus on uncompleted steps.`
    : null;

  return runDagreLayout(
    "focus",
    nodeSpecs,
    Array.from(rawEdgeMap.values()),
    index,
    statusMaps,
    {
      nodesep,
      ranksep,
      truncatedByCap,
      totalAncestorCount,
      notice,
    }
  );
}
