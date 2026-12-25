import dagre from "@dagrejs/dagre";
import type {
  StoryDecisionForkDto,
  StoryDecisionOptionDto,
  StoryEndingDto,
  StoryEndingLiveState,
  StoryEndingLiveStatusDto,
  StoryIndexResponseDto,
  StoryStatusResponseDto,
} from "../types/api";
import { TaskStatus } from "../types/api";
import { ARMORED_CASE_KEPT_VAR_ID, ARMORED_CASE_STEP_ID, PLAYER_SELF_TRADER_ID } from "./eftIds";
import { buildLowercaseRecordMap } from "./lookup";

export type StoryDagVisualState = "taken" | "active" | "available" | "locked-out";

export interface StoryDagNodeLayout {
  id: string;
  kind: "fork" | "ending";
  title: string;
  subtitle: string;
  chapterId: string | null;
  stepId: string | null;
  forkId: string | null;
  endingId: string | null;
  traderName: string | null;
  isPointOfNoReturn: boolean;
  state: StoryDagVisualState;
  endingLiveState: StoryEndingLiveState | null;
  estimatedRoubleCost: number | null;
  majorEvidenceMargin: number | null;
  x: number;
  y: number;
  width: number;
  height: number;
}

export interface StoryDagEdgeLayout {
  id: string;
  sourceId: string;
  targetId: string;
  forkId: string;
  optionId: string;
  label: string;
  outcomeSummary: string;
  isPointOfNoReturn: boolean;
  state: StoryDagVisualState;
  points: Array<{ x: number; y: number }>;
  pathD: string;
  labelPoint: { x: number; y: number };
  labelWidth: number;
  labelHeight: number;
}

export interface StoryDagLayoutResult {
  nodes: StoryDagNodeLayout[];
  nodeById: Map<string, StoryDagNodeLayout>;
  edges: StoryDagEdgeLayout[];
  width: number;
  height: number;
}

export const STORY_FORK_NODE_WIDTH = 276;
export const STORY_FORK_NODE_HEIGHT = 96;
export const STORY_ENDING_NODE_WIDTH = 248;
export const STORY_ENDING_NODE_HEIGHT = 82;

const EDGE_LABEL_HEIGHT = 32;
const CANVAS_PAD = 36;
const MIN_EDGE_MARGIN = 16;

function estimateEdgeLabelWidth(label: string): number {
  return Math.round(Math.min(268, Math.max(88, label.length * 6.8 + 20)));
}

function getDisplayTraderName(
  traderId: string | null | undefined,
  traderName: string | null | undefined
): string | null {
  if (normalizeId(traderId) === PLAYER_SELF_TRADER_ID) return null;
  const trimmed = (traderName ?? "").trim();
  return trimmed.length > 0 ? trimmed : null;
}

interface LabelBox {
  edge: StoryDagEdgeLayout;
  x: number;
  y: number;
  w: number;
  h: number;
}

/**
 * Iteratively nudges Dagre edge-label midpoints vertically (up to 16 passes) so
 * decision pills neither collide with fork/ending node boxes nor stack on top of
 * horizontally overlapping sibling branch labels.
 */
function separateEdgeLabels(nodes: StoryDagNodeLayout[], edges: StoryDagEdgeLayout[]): void {
  if (edges.length === 0) return;
  const boxes: LabelBox[] = edges.map((edge) => ({
    edge,
    x: edge.labelPoint.x,
    y: edge.labelPoint.y,
    w: edge.labelWidth,
    h: edge.labelHeight,
  }));

  const nodePadX = 8;
  const nodePadY = 6;
  const labelPadX = 8;
  const labelPadY = 8;

  for (let iter = 0; iter < 16; iter++) {
    let moved = false;

    // 1. Keep edge labels clear of every node bounding box
    for (const box of boxes) {
      for (const node of nodes) {
        const halfW = box.w / 2;
        const halfH = box.h / 2;
        const overlapX =
          box.x + halfW > node.x - nodePadX && box.x - halfW < node.x + node.width + nodePadX;
        const overlapY =
          box.y + halfH > node.y - nodePadY && box.y - halfH < node.y + node.height + nodePadY;
        if (!overlapX || !overlapY) continue;

        const aboveY = Math.floor(node.y - nodePadY - halfH);
        const belowY = Math.ceil(node.y + node.height + nodePadY + halfH);
        const canGoAbove = aboveY >= MIN_EDGE_MARGIN + halfH;
        const nextY =
          canGoAbove && Math.abs(box.y - aboveY) <= Math.abs(belowY - box.y) ? aboveY : belowY;
        if (nextY !== box.y) {
          box.y = nextY;
          moved = true;
        }
      }
    }

    // 2. Separate edge labels that sit too close vertically when horizontally overlapping
    const ordered = [...boxes].sort((a, b) => a.y - b.y || a.x - b.x);
    for (let i = 0; i < ordered.length; i++) {
      for (let j = i + 1; j < ordered.length; j++) {
        const a = ordered[i];
        const b = ordered[j];
        const horizGap = (a.w + b.w) / 2 + labelPadX;
        if (Math.abs(a.x - b.x) >= horizGap) continue;
        const minVertDist = (a.h + b.h) / 2 + labelPadY;
        const dy = b.y - a.y;
        if (dy >= minVertDist) continue;

        const deficit = Math.ceil(minVertDist - dy);
        const pushUp = Math.min(
          Math.floor(deficit / 2),
          Math.max(0, a.y - (MIN_EDGE_MARGIN + a.h / 2))
        );
        const pushDown = deficit - pushUp;
        if (pushUp > 0) {
          a.y -= pushUp;
          moved = true;
        }
        if (pushDown > 0) {
          b.y += pushDown;
          moved = true;
        }
      }
    }

    if (!moved) break;
  }

  for (const box of boxes) {
    box.edge.labelPoint = { x: Math.round(box.x), y: Math.round(box.y) };
  }
}

function normalizeId(value: string | null | undefined): string {
  return (value ?? "").trim().toLowerCase();
}

function buildSmoothPath(points: Array<{ x: number; y: number }>): string {
  if (points.length === 0) return "";
  if (points.length === 1) return `M ${points[0].x} ${points[0].y}`;
  if (points.length === 2) {
    const [p0, p1] = points;
    const dx = Math.max(24, (p1.x - p0.x) * 0.45);
    return `M ${p0.x} ${p0.y} C ${p0.x + dx} ${p0.y}, ${p1.x - dx} ${p1.y}, ${p1.x} ${p1.y}`;
  }
  const parts: string[] = [`M ${points[0].x} ${points[0].y}`];
  for (let i = 1; i < points.length - 1; i++) {
    const curr = points[i];
    const next = points[i + 1];
    const midX = (curr.x + next.x) / 2;
    const midY = (curr.y + next.y) / 2;
    parts.push(`Q ${curr.x} ${curr.y} ${midX} ${midY}`);
  }
  const last = points[points.length - 1];
  parts.push(`L ${last.x} ${last.y}`);
  return parts.join(" ");
}

function computeLabelPoint(points: Array<{ x: number; y: number }>): { x: number; y: number } {
  if (points.length === 0) return { x: 0, y: 0 };
  if (points.length === 1) return points[0];
  const midIdx = Math.floor(points.length / 2);
  if (points.length % 2 === 1) {
    return points[midIdx];
  }
  const a = points[midIdx - 1];
  const b = points[midIdx];
  return { x: (a.x + b.x) / 2, y: (a.y + b.y) / 2 };
}

function mapEndingLiveStateToVisual(liveState: StoryEndingLiveState | null): StoryDagVisualState {
  switch (liveState) {
    case "Achieved":
      return "taken";
    case "ActiveRoute":
      return "active";
    case "LockedOut":
      return "locked-out";
    default:
      return "available";
  }
}

function matchesStoryVariable(
  option: StoryDecisionOptionDto,
  variables: Record<string, number>
): boolean {
  if (!option.variableId || option.variableValue === null) return false;
  const direct = variables[option.variableId];
  if (typeof direct === "number" && direct === option.variableValue) {
    return true;
  }
  const targetVarNorm = normalizeId(option.variableId);
  for (const [key, val] of Object.entries(variables)) {
    if (normalizeId(key) === targetVarNorm && val === option.variableValue) {
      return true;
    }
  }
  return false;
}

function resolveArmoredCaseFallbackOptionId(
  fork: StoryDecisionForkDto,
  choice: StoryStatusResponseDto["armoredCaseChoice"]
): string | null {
  if (choice !== "KeptForSelf" && choice !== "GaveToPrapor") {
    return null;
  }

  const hasKeptVarOption = fork.options.some(
    (opt) => normalizeId(opt.variableId) === ARMORED_CASE_KEPT_VAR_ID
  );
  const isArmoredCaseFork =
    normalizeId(fork.stepId) === ARMORED_CASE_STEP_ID ||
    normalizeId(fork.forkId).endsWith("_sky_05") ||
    hasKeptVarOption;
  if (!isArmoredCaseFork) {
    return null;
  }

  // Primary locale-independent check via canonical Armored Case kept-variable ID.
  if (hasKeptVarOption) {
    const keptByVar = fork.options.find(
      (opt) => normalizeId(opt.variableId) === ARMORED_CASE_KEPT_VAR_ID && opt.variableValue !== 0
    );
    const praporByVar = fork.options.find(
      (opt) => normalizeId(opt.variableId) === ARMORED_CASE_KEPT_VAR_ID && opt.variableValue === 0
    );

    if (choice === "KeptForSelf") {
      if (keptByVar) return keptByVar.optionId;
      if (praporByVar) {
        return fork.options.find((opt) => opt.optionId !== praporByVar.optionId)?.optionId ?? null;
      }
      return null;
    }

    // GaveToPrapor: match only the non-kept option, never the kept option.
    if (praporByVar) return praporByVar.optionId;
    if (keptByVar) {
      const nonKept = fork.options.filter((opt) => opt.optionId !== keptByVar.optionId);
      if (nonKept.length === 1) return nonKept[0].optionId;
      if (nonKept.length > 1) {
        return (
          nonKept.find((opt) => opt.locksOutEndingIds.length > 0)?.optionId ?? nonKept[0].optionId
        );
      }
    }
    return null;
  }

  // Fallback when no option carries ARMORED_CASE_KEPT_VAR_ID: use locale-independent
  // option metadata (ending lockouts or internal optionId) without inverting options.
  const locksOutAny = fork.options.filter((opt) => opt.locksOutEndingIds.length > 0);
  const locksOutNone = fork.options.filter((opt) => opt.locksOutEndingIds.length === 0);
  if (locksOutAny.length === 1 && locksOutNone.length === 1) {
    return choice === "GaveToPrapor" ? locksOutAny[0].optionId : locksOutNone[0].optionId;
  }

  const keptById = fork.options.find((opt) => {
    const id = normalizeId(opt.optionId);
    return id.includes("keep") || id.includes("self") || id.includes("kerman");
  });
  const praporById = fork.options.find((opt) => {
    const id = normalizeId(opt.optionId);
    return id.includes("prapor") || id.includes("give") || id.includes("hand");
  });
  if (keptById || praporById) {
    if (choice === "KeptForSelf") {
      if (keptById) return keptById.optionId;
      if (praporById) {
        return fork.options.find((opt) => opt.optionId !== praporById.optionId)?.optionId ?? null;
      }
      return null;
    }
    if (praporById) return praporById.optionId;
    if (keptById) {
      return fork.options.find((opt) => opt.optionId !== keptById.optionId)?.optionId ?? null;
    }
  }

  return null;
}

/**
 * Determines whether the player has taken a given story fork option.
 * Primary check matches the backend story variable ID/value directly; falls back
 * to `storyStatus.armoredCaseChoice` strictly on the Falling Skies Armored Case
 * fork when raw story variables do not resolve the fork.
 */
export function isDecisionOptionTaken(
  option: StoryDecisionOptionDto,
  fork: StoryDecisionForkDto,
  storyStatus: StoryStatusResponseDto | null
): boolean {
  if (!storyStatus) return false;
  if (matchesStoryVariable(option, storyStatus.variables)) {
    return true;
  }
  if (fork.options.some((opt) => matchesStoryVariable(opt, storyStatus.variables))) {
    return false;
  }

  const fallbackOptionId = resolveArmoredCaseFallbackOptionId(fork, storyStatus.armoredCaseChoice);
  return fallbackOptionId !== null && fallbackOptionId === option.optionId;
}

function getForkLeadingEndings(fork: StoryDecisionForkDto): Set<string> {
  const out = new Set<string>();
  for (const opt of fork.options) {
    for (const eid of opt.leadsToEndingIds) {
      const norm = normalizeId(eid);
      if (norm) out.add(norm);
    }
  }
  return out;
}

export function buildStoryFlowchartLayout(
  storyIndex: StoryIndexResponseDto,
  storyStatus: StoryStatusResponseDto | null
): StoryDagLayoutResult {
  const chapterOrderById = new Map<string, number>();
  const chapterNameById = new Map<string, string>();
  const stepOrderById = new Map<string, number>();
  for (const ch of storyIndex.chapters) {
    chapterOrderById.set(normalizeId(ch.chapterId), ch.order);
    chapterNameById.set(normalizeId(ch.chapterId), ch.name);
    for (const step of ch.steps ?? []) {
      stepOrderById.set(normalizeId(step.stepId), step.order);
    }
  }

  const endingByNormId = new Map<string, StoryEndingDto>();
  for (const ending of storyIndex.endings) {
    endingByNormId.set(normalizeId(ending.endingId), ending);
    if (ending.systemName) {
      endingByNormId.set(normalizeId(ending.systemName), ending);
    }
  }

  const endingLiveByNormId = new Map<string, StoryEndingLiveStatusDto>();
  for (const live of storyStatus?.endingStates ?? []) {
    endingLiveByNormId.set(normalizeId(live.endingId), live);
    if (live.systemName) {
      endingLiveByNormId.set(normalizeId(live.systemName), live);
    }
  }
  const stepStatusByNormId = buildLowercaseRecordMap(storyStatus?.stepStatuses);

  const orderedForks = [...storyIndex.decisionForks].sort((a, b) => {
    const chA = chapterOrderById.get(normalizeId(a.chapterId)) ?? 999;
    const chB = chapterOrderById.get(normalizeId(b.chapterId)) ?? 999;
    if (chA !== chB) return chA - chB;
    const stA = stepOrderById.get(normalizeId(a.stepId)) ?? 999;
    const stB = stepOrderById.get(normalizeId(b.stepId)) ?? 999;
    if (stA !== stB) return stA - stB;
    return a.forkId.localeCompare(b.forkId);
  });

  const g = new dagre.graphlib.Graph({ multigraph: true });
  g.setGraph({
    rankdir: "LR",
    nodesep: 56,
    ranksep: 204,
    edgesep: 32,
    marginx: 32,
    marginy: 32,
  });
  g.setDefaultEdgeLabel(() => ({}));

  const nodeMeta = new Map<string, Omit<StoryDagNodeLayout, "x" | "y">>();
  const forkEndingsSets = orderedForks.map((f) => getForkLeadingEndings(f));
  const takenOptionByForkId = new Map<string, string | null>();

  // 1. Register fork nodes
  for (const fork of orderedForks) {
    const takenOpt = fork.options.find((opt) => isDecisionOptionTaken(opt, fork, storyStatus));
    takenOptionByForkId.set(fork.forkId, takenOpt?.optionId ?? null);

    const stepLive = fork.stepId
      ? (storyStatus?.stepStatuses[fork.stepId] ?? stepStatusByNormId.get(normalizeId(fork.stepId)))
      : undefined;
    const stepIsActive =
      stepLive?.status === TaskStatus.Started ||
      stepLive?.status === TaskStatus.AvailableForFinish ||
      stepLive?.status === TaskStatus.AvailableForStart;

    const forkEndings = Array.from(getForkLeadingEndings(fork));
    const allEndingsLockedOut =
      forkEndings.length > 0 &&
      Boolean(storyStatus) &&
      forkEndings.every((eid) => endingLiveByNormId.get(eid)?.state === "LockedOut");

    let state: StoryDagVisualState = "available";
    if (takenOpt) {
      state = "taken";
    } else if (stepIsActive) {
      state = "active";
    } else if (allEndingsLockedOut) {
      state = "locked-out";
    }

    const nodeId = `fork:${fork.forkId}`;
    const chapterName = chapterNameById.get(normalizeId(fork.chapterId)) ?? fork.chapterId;
    const displayTrader = getDisplayTraderName(fork.traderId, fork.traderName);
    nodeMeta.set(nodeId, {
      id: nodeId,
      kind: "fork",
      title: fork.title,
      subtitle: displayTrader ? `${displayTrader} · ${chapterName}` : chapterName,
      chapterId: fork.chapterId,
      stepId: fork.stepId,
      forkId: fork.forkId,
      endingId: null,
      traderName: displayTrader,
      isPointOfNoReturn: fork.isPointOfNoReturn,
      state,
      endingLiveState: null,
      estimatedRoubleCost: null,
      majorEvidenceMargin: null,
      width: STORY_FORK_NODE_WIDTH,
      height: STORY_FORK_NODE_HEIGHT,
    });
    g.setNode(nodeId, { width: STORY_FORK_NODE_WIDTH, height: STORY_FORK_NODE_HEIGHT });
  }

  // 2. Register ending nodes
  for (const ending of storyIndex.endings) {
    const live =
      endingLiveByNormId.get(normalizeId(ending.endingId)) ??
      endingLiveByNormId.get(normalizeId(ending.systemName)) ??
      null;
    const nodeId = `ending:${ending.endingId}`;
    nodeMeta.set(nodeId, {
      id: nodeId,
      kind: "ending",
      title: ending.title,
      subtitle: ending.subtitle,
      chapterId: null,
      stepId: ending.finaleStepId || null,
      forkId: null,
      endingId: ending.endingId,
      traderName: null,
      isPointOfNoReturn: false,
      state: mapEndingLiveStateToVisual(live?.state ?? null),
      endingLiveState: live?.state ?? null,
      estimatedRoubleCost: live?.estimatedRoubleCost ?? null,
      majorEvidenceMargin: live?.majorEvidenceMargin ?? null,
      width: STORY_ENDING_NODE_WIDTH,
      height: STORY_ENDING_NODE_HEIGHT,
    });
    g.setNode(nodeId, { width: STORY_ENDING_NODE_WIDTH, height: STORY_ENDING_NODE_HEIGHT });
  }

  // 3. Connect decision fork options to downstream forks or directly to endings
  const edgeMeta = new Map<string, Omit<StoryDagEdgeLayout, "points" | "pathD" | "labelPoint">>();
  const connectedEndingIds = new Set<string>();

  for (let i = 0; i < orderedForks.length; i++) {
    const fork = orderedForks[i];
    const sourceNodeId = `fork:${fork.forkId}`;
    const sourceState = nodeMeta.get(sourceNodeId)?.state ?? "available";
    const takenOptId = takenOptionByForkId.get(fork.forkId) ?? null;

    for (const opt of fork.options) {
      const optTaken = takenOptId !== null && takenOptId === opt.optionId;
      const lockedSet = new Set(opt.locksOutEndingIds.map(normalizeId).filter(Boolean));
      const leadsList = opt.leadsToEndingIds.map(normalizeId).filter(Boolean);

      const allOptionTargetsLocked =
        leadsList.length > 0 &&
        Boolean(storyStatus) &&
        leadsList.every((eid) => endingLiveByNormId.get(eid)?.state === "LockedOut");

      let edgeState: StoryDagVisualState = "available";
      if (optTaken) {
        edgeState = "taken";
      } else if (takenOptId !== null || allOptionTargetsLocked || sourceState === "locked-out") {
        edgeState = "locked-out";
      } else if (sourceState === "active") {
        edgeState = "active";
      }

      const targets = new Set<string>();
      for (const endingNorm of leadsList) {
        // Find the earliest downstream fork that splits/handles this ending without requiring a locked-out ending exclusively
        let routedToFork: StoryDecisionForkDto | null = null;
        for (let j = i + 1; j < orderedForks.length; j++) {
          const candidateEndings = forkEndingsSets[j];
          if (!candidateEndings.has(endingNorm)) continue;
          // Make sure this candidate fork isn't locked out by this option
          const candidateHasUnlockedEnding = Array.from(candidateEndings).some(
            (eid) => !lockedSet.has(eid)
          );
          if (!candidateHasUnlockedEnding) continue;
          routedToFork = orderedForks[j];
          break;
        }

        if (routedToFork) {
          targets.add(`fork:${routedToFork.forkId}`);
        } else {
          const matchedEnding = endingByNormId.get(endingNorm);
          if (matchedEnding) {
            const targetId = `ending:${matchedEnding.endingId}`;
            targets.add(targetId);
            connectedEndingIds.add(matchedEnding.endingId);
          }
        }
      }

      // If an option didn't name any explicit ending, connect to the next fork if available
      if (targets.size === 0 && i + 1 < orderedForks.length) {
        targets.add(`fork:${orderedForks[i + 1].forkId}`);
      }

      for (const targetId of targets) {
        const edgeId = `${sourceNodeId}--${opt.optionId}-->${targetId}`;
        if (edgeMeta.has(edgeId)) continue;
        const labelWidth = estimateEdgeLabelWidth(opt.label);
        const labelHeight = EDGE_LABEL_HEIGHT;
        edgeMeta.set(edgeId, {
          id: edgeId,
          sourceId: sourceNodeId,
          targetId,
          forkId: fork.forkId,
          optionId: opt.optionId,
          label: opt.label,
          outcomeSummary: opt.outcomeSummary,
          isPointOfNoReturn: fork.isPointOfNoReturn,
          state: edgeState,
          labelWidth,
          labelHeight,
        });
        g.setEdge(
          sourceNodeId,
          targetId,
          { label: opt.label, width: labelWidth, height: labelHeight, labelpos: "c" },
          edgeId
        );
      }
    }
  }

  // Ensure every ending has at least one incoming edge if forks exist
  if (orderedForks.length > 0) {
    const lastFork = orderedForks[orderedForks.length - 1];
    const lastForkNodeId = `fork:${lastFork.forkId}`;
    for (const ending of storyIndex.endings) {
      if (connectedEndingIds.has(ending.endingId)) continue;
      const targetId = `ending:${ending.endingId}`;
      const edgeId = `${lastForkNodeId}--fallback-->${targetId}`;
      const live =
        endingLiveByNormId.get(normalizeId(ending.endingId)) ??
        endingLiveByNormId.get(normalizeId(ending.systemName));
      const labelWidth = estimateEdgeLabelWidth(ending.title);
      const labelHeight = EDGE_LABEL_HEIGHT;
      edgeMeta.set(edgeId, {
        id: edgeId,
        sourceId: lastForkNodeId,
        targetId,
        forkId: lastFork.forkId,
        optionId: "fallback",
        label: ending.title,
        outcomeSummary: ending.subtitle,
        isPointOfNoReturn: false,
        state: mapEndingLiveStateToVisual(live?.state ?? null),
        labelWidth,
        labelHeight,
      });
      g.setEdge(
        lastForkNodeId,
        targetId,
        { label: ending.title, width: labelWidth, height: labelHeight, labelpos: "c" },
        edgeId
      );
    }
  }

  dagre.layout(g);

  const nodes: StoryDagNodeLayout[] = [];
  const nodeById = new Map<string, StoryDagNodeLayout>();

  for (const [id, meta] of nodeMeta.entries()) {
    const positioned = g.node(id);
    if (!positioned) continue;
    const x = Math.round(positioned.x - meta.width / 2);
    const y = Math.round(positioned.y - meta.height / 2);
    const layoutNode: StoryDagNodeLayout = { ...meta, x, y };
    nodes.push(layoutNode);
    nodeById.set(id, layoutNode);
  }

  const edges: StoryDagEdgeLayout[] = [];
  for (const edgeDescriptor of g.edges()) {
    const edgeId = edgeDescriptor.name;
    if (!edgeId) continue;
    const meta = edgeMeta.get(edgeId);
    const dagreEdge = g.edge(edgeDescriptor);
    if (!meta || !dagreEdge) continue;
    const points = (dagreEdge.points ?? []).map((p: { x: number; y: number }) => ({
      x: Math.round(p.x),
      y: Math.round(p.y),
    }));
    const hasDagreLabelPos =
      typeof dagreEdge.x === "number" &&
      Number.isFinite(dagreEdge.x) &&
      typeof dagreEdge.y === "number" &&
      Number.isFinite(dagreEdge.y);
    const labelPoint = hasDagreLabelPos
      ? { x: Math.round(dagreEdge.x), y: Math.round(dagreEdge.y) }
      : computeLabelPoint(points);
    edges.push({
      ...meta,
      points,
      pathD: buildSmoothPath(points),
      labelPoint,
    });
  }

  separateEdgeLabels(nodes, edges);

  // Shift entire layout if any node, curve point, or edge label intrudes past the top/left margin
  let minLeft = Number.POSITIVE_INFINITY;
  let minTop = Number.POSITIVE_INFINITY;
  for (const n of nodes) {
    minLeft = Math.min(minLeft, n.x);
    minTop = Math.min(minTop, n.y);
  }
  for (const e of edges) {
    for (const p of e.points) {
      minLeft = Math.min(minLeft, p.x);
      minTop = Math.min(minTop, p.y);
    }
    minLeft = Math.min(minLeft, e.labelPoint.x - e.labelWidth / 2);
    minTop = Math.min(minTop, e.labelPoint.y - e.labelHeight / 2);
  }
  const shiftX =
    Number.isFinite(minLeft) && minLeft < MIN_EDGE_MARGIN
      ? Math.ceil(MIN_EDGE_MARGIN - minLeft)
      : 0;
  // Normalize vertical origin to CANVAS_PAD so Dagre does not leave empty dark headroom at the top.
  const shiftY = Number.isFinite(minTop) ? Math.round(CANVAS_PAD - minTop) : 0;
  if (shiftX !== 0 || shiftY !== 0) {
    for (const n of nodes) {
      n.x += shiftX;
      n.y += shiftY;
    }
    for (const e of edges) {
      e.points = e.points.map((p) => ({ x: p.x + shiftX, y: p.y + shiftY }));
      e.pathD = buildSmoothPath(e.points);
      e.labelPoint = { x: e.labelPoint.x + shiftX, y: e.labelPoint.y + shiftY };
    }
  }

  let maxRight = 0;
  let maxBottom = 0;
  for (const n of nodes) {
    maxRight = Math.max(maxRight, n.x + n.width);
    maxBottom = Math.max(maxBottom, n.y + n.height);
  }
  for (const e of edges) {
    for (const p of e.points) {
      maxRight = Math.max(maxRight, p.x);
      maxBottom = Math.max(maxBottom, p.y);
    }
    maxRight = Math.max(maxRight, e.labelPoint.x + e.labelWidth / 2);
    maxBottom = Math.max(maxBottom, e.labelPoint.y + e.labelHeight / 2);
  }

  const graphMeta = g.graph();
  const width = Math.max(
    360,
    Math.round(Math.max((graphMeta?.width ?? 0) + shiftX, maxRight + CANVAS_PAD))
  );
  const height = Math.max(220, Math.round(maxBottom + CANVAS_PAD));

  return {
    nodes,
    nodeById,
    edges,
    width,
    height,
  };
}
