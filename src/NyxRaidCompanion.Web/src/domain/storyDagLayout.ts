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
}

export interface StoryDagLayoutResult {
  nodes: StoryDagNodeLayout[];
  nodeById: Map<string, StoryDagNodeLayout>;
  edges: StoryDagEdgeLayout[];
  width: number;
  height: number;
}

export const STORY_FORK_NODE_WIDTH = 228;
export const STORY_FORK_NODE_HEIGHT = 76;
export const STORY_ENDING_NODE_WIDTH = 216;
export const STORY_ENDING_NODE_HEIGHT = 86;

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

function isDecisionOptionTaken(
  option: StoryDecisionOptionDto,
  fork: StoryDecisionForkDto,
  storyStatus: StoryStatusResponseDto | null
): boolean {
  if (!storyStatus) return false;
  if (option.variableId && option.variableValue !== null) {
    const direct = storyStatus.variables[option.variableId];
    if (typeof direct === "number" && direct === option.variableValue) {
      return true;
    }
    const targetVarNorm = normalizeId(option.variableId);
    for (const [key, val] of Object.entries(storyStatus.variables)) {
      if (normalizeId(key) === targetVarNorm && val === option.variableValue) {
        return true;
      }
    }
  }

  // Locale-independent fallback for Armored Case choice (Falling Skies step 679cdee4ce3a208fee0ad657)
  const ARMORED_CASE_STEP_ID = "679cdee4ce3a208fee0ad657";
  const ARMORED_CASE_KEPT_VAR_ID = "68d82af444abe9f4e6f8fbaf";
  const forkSig = `${fork.forkId} ${fork.title}`.toLowerCase();
  const optSig = `${option.optionId} ${option.label}`.toLowerCase();
  const isArmoredCaseFork =
    normalizeId(fork.stepId) === ARMORED_CASE_STEP_ID ||
    fork.forkId.endsWith("_Sky_05") ||
    forkSig.includes("armored") ||
    forkSig.includes("case");
  if (isArmoredCaseFork) {
    const isKeptVar =
      option.variableId !== null && normalizeId(option.variableId) === ARMORED_CASE_KEPT_VAR_ID;
    if (storyStatus.armoredCaseChoice === "GaveToPrapor") {
      if (
        (isKeptVar && option.variableValue === 0) ||
        (!isKeptVar && option.variableId !== null) ||
        optSig.includes("prapor") ||
        optSig.includes("give") ||
        optSig.includes("hand")
      ) {
        return true;
      }
    }
    if (storyStatus.armoredCaseChoice === "KeptForSelf") {
      if (
        (isKeptVar && option.variableValue !== 0) ||
        optSig.includes("keep") ||
        optSig.includes("self") ||
        optSig.includes("kerman")
      ) {
        return true;
      }
    }
  }

  return false;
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
    nodesep: 32,
    ranksep: 88,
    marginx: 24,
    marginy: 24,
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
    nodeMeta.set(nodeId, {
      id: nodeId,
      kind: "fork",
      title: fork.title,
      subtitle: fork.traderName ? `${fork.traderName} · ${chapterName}` : chapterName,
      chapterId: fork.chapterId,
      stepId: fork.stepId,
      forkId: fork.forkId,
      endingId: null,
      traderName: fork.traderName || null,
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
        });
        g.setEdge(sourceNodeId, targetId, { label: opt.label }, edgeId);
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
      });
      g.setEdge(lastForkNodeId, targetId, {}, edgeId);
    }
  }

  dagre.layout(g);

  const nodes: StoryDagNodeLayout[] = [];
  const nodeById = new Map<string, StoryDagNodeLayout>();
  let maxRight = 0;
  let maxBottom = 0;

  for (const [id, meta] of nodeMeta.entries()) {
    const positioned = g.node(id);
    if (!positioned) continue;
    const x = Math.round(positioned.x - meta.width / 2);
    const y = Math.round(positioned.y - meta.height / 2);
    const layoutNode: StoryDagNodeLayout = { ...meta, x, y };
    nodes.push(layoutNode);
    nodeById.set(id, layoutNode);
    maxRight = Math.max(maxRight, x + meta.width);
    maxBottom = Math.max(maxBottom, y + meta.height);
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
    for (const p of points) {
      maxRight = Math.max(maxRight, p.x);
      maxBottom = Math.max(maxBottom, p.y);
    }
    edges.push({
      ...meta,
      points,
      pathD: buildSmoothPath(points),
      labelPoint: computeLabelPoint(points),
    });
  }

  const graphMeta = g.graph();
  const width = Math.max(360, Math.round(Math.max(graphMeta?.width ?? 0, maxRight + 32)));
  const height = Math.max(220, Math.round(Math.max(graphMeta?.height ?? 0, maxBottom + 32)));

  return {
    nodes,
    nodeById,
    edges,
    width,
    height,
  };
}
