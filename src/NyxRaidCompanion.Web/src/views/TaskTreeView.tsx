import type { JSX } from "preact";
import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from "preact/hooks";
import { IconClock, IconClose, IconCrosshair, IconLock, IconSearch } from "../components/Icons";
import {
  DerankRiskBadge,
  PinTaskButton,
  TaskStatusBadge,
  TimeGateBadge,
} from "../components/StatusViews";
import { StoryImpactBadge } from "../components/StoryImpactBadge";
import { TaskDetailContent } from "../components/TaskDetailContent";
import { describeTraderAccess, TraderAvatar } from "../components/TraderBadge";
import {
  type CrossTraderPortalChip,
  type DagNodeLayout,
  type DagSectionBand,
  type FocusScope,
  layoutMultiFocusSubgraph,
  layoutTraderTree,
  NODE_HEIGHT,
  NODE_WIDTH,
  type TraderTierFilter,
} from "../domain/dagLayout";
import {
  buildChoiceForkMap,
  collectTaskDerankRisks,
  computeTargetPathCost,
  getChoiceComparisonForTask,
  type MilestonePresetId,
  resolveMilestonePreset,
  type TraderDerankWarning,
} from "../domain/progressionIntel";
import {
  type BuiltTaskIndex,
  formatDurationRangeSeconds,
  getObjectiveProgressSummary,
  getTaskDisplayTitle,
  getTaskStatus,
  getTraderAccessState,
  isTaskActiveStatus,
  isTaskAvailableStatus,
  isTaskFailedStatus,
  type LiveStatusMaps,
  pickDefaultTraderId,
} from "../domain/taskIndex";
import { translateWithFallback } from "../i18n";
import { getEventBadgeDisplay } from "../i18n/labels";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, useAppStore } from "../state/store";
import { type TaskBranchDto, TaskStatus } from "../types/api";

interface TaskTreeViewProps {
  taskIndex: BuiltTaskIndex;
  statusMaps: LiveStatusMaps;
  selectedTraderId: string | null;
  focusTaskId: string | null;
  selectedDrawerTaskId: string | null;
  dockedInspector?: boolean;
  suppressHotkeys?: boolean;
  suppressInspectorEscape?: boolean;
  onOpenSearch: () => void;
}

interface TransformState {
  x: number;
  y: number;
  k: number;
}

function tierToSectionId(tier: TraderTierFilter): string | null {
  if (tier === "all") return null;
  if (tier === "chains") return "tier-chains";
  return `tier-${tier}`;
}

const MIN_SCALE = 0.16;
const MAX_SCALE = 2.2;
const KEYBOARD_PAN_STEP = 60;

export function TaskTreeView({
  taskIndex,
  statusMaps,
  selectedTraderId,
  focusTaskId,
  selectedDrawerTaskId,
  dockedInspector = false,
  suppressHotkeys = false,
  suppressInspectorEscape = false,
  onOpenSearch,
}: TaskTreeViewProps): JSX.Element {
  const { locale, t } = useTranslation();
  const state = useAppStore();
  const pinnedTaskIds = state.pinnedTaskIds;
  const traderStatusById = state.traderStatusById;
  const playerLevel = state.activeProfile?.level ?? 1;

  const activeTraderId =
    selectedTraderId && taskIndex.traderById.has(selectedTraderId)
      ? selectedTraderId
      : pickDefaultTraderId(taskIndex, statusMaps, traderStatusById);

  const [focusScope, setFocusScope] = useState<FocusScope>("remaining");
  const [includeDownstream, setIncludeDownstream] = useState(false);
  const [hideCompleted, setHideCompleted] = useState(false);
  const [dimCompleted, setDimCompleted] = useState(true);
  const [focusedTier, setFocusedTier] = useState<TraderTierFilter>("all");
  const [activePreset, setActivePreset] = useState<MilestonePresetId | null>(null);
  const presetResolution = useMemo(() => {
    if (!activePreset) return null;
    return resolveMilestonePreset(activePreset, taskIndex, {
      pinnedTaskIds,
      statusMaps,
    });
  }, [activePreset, taskIndex, pinnedTaskIds, statusMaps]);
  const multiFocusPresetMode =
    (activePreset === "pinned" || activePreset === "labyrinth") &&
    (presetResolution?.targetTaskIds.length ?? 0) > 0;
  const mode = focusTaskId || multiFocusPresetMode ? "focus" : "trader";
  const [hoveredTaskId, setHoveredTaskId] = useState<string | null>(null);
  const [transform, setTransform] = useState<TransformState>({ x: 24, y: 24, k: 0.85 });
  const [isPanning, setIsPanning] = useState(false);
  const [legendCollapsed, setLegendCollapsed] = useState(false);
  const inspectorScrollRef = useRef<HTMLDivElement>(null);
  const treeHighlightedTaskId = state.treeHighlightedTaskId;
  const dockedTask =
    dockedInspector && selectedDrawerTaskId
      ? (taskIndex.taskById.get(selectedDrawerTaskId) ?? null)
      : null;
  const hasBlockingDrawer = Boolean(selectedDrawerTaskId && !dockedTask);

  useEffect(() => {
    if (dockedTask && inspectorScrollRef.current) {
      inspectorScrollRef.current.scrollTop = 0;
    }
  }, [dockedTask?.taskId]);

  // Clear pinned preset automatically if all pins are removed
  useEffect(() => {
    if (activePreset === "pinned" && pinnedTaskIds.size === 0) {
      setActivePreset(null);
    }
  }, [activePreset, pinnedTaskIds.size]);

  // Keep the focus presets tied to their task paths.
  useEffect(() => {
    const presetFocusId =
      activePreset === "kappa" && taskIndex.taskById.has(taskIndex.collectorTaskId)
        ? taskIndex.collectorTaskId
        : activePreset === "lightkeeper"
          ? taskIndex.lightkeeperUnlockTaskId
          : null;
    if (activePreset && focusTaskId !== presetFocusId && (focusTaskId || presetFocusId)) {
      setActivePreset(null);
    }
  }, [focusTaskId, activePreset, taskIndex]);

  const viewportRef = useRef<HTMLDivElement>(null);
  const transformRef = useRef<TransformState>(transform);
  transformRef.current = transform;
  const activePointersRef = useRef<Map<number, { x: number; y: number }>>(new Map());
  const pinchRef = useRef<{ dist: number; midX: number; midY: number } | null>(null);
  const dragRef = useRef<{
    active: boolean;
    pointerId: number | null;
    captured: boolean;
    moved: boolean;
    startX: number;
    startY: number;
    origX: number;
    origY: number;
  }>({
    active: false,
    pointerId: null,
    captured: false,
    moved: false,
    startX: 0,
    startY: 0,
    origX: 0,
    origY: 0,
  });

  // Trader counts and tasks for the top trader strip
  const { traderStats, tasksByTraderId } = useMemo(() => {
    const map = new Map<string, { total: number; complete: number; active: number }>();
    const qMap = new Map<string, TaskBranchDto[]>();
    for (const trader of taskIndex.traders) {
      map.set(trader.traderId, { total: 0, complete: 0, active: 0 });
      qMap.set(trader.traderId, []);
    }
    for (const task of taskIndex.allTasks) {
      const bucket = map.get(task.traderId);
      if (bucket) {
        bucket.total++;
        const status = getTaskStatus(task.taskId, statusMaps);
        if (status === TaskStatus.Success) bucket.complete++;
        else if (isTaskActiveStatus(status)) bucket.active++;
      }
      qMap.get(task.traderId)?.push(task);
    }
    return { traderStats: map, tasksByTraderId: qMap };
  }, [taskIndex, statusMaps]);

  const poolVariables = state.storyStatus?.variables ?? null;

  // Fallback member-completion counts per poolId when storyStatus.variables has no rolled-up group value.
  const completedPoolMembersByPoolId = useMemo(() => {
    const counts = new Map<string, number>();
    for (const task of taskIndex.allTasks) {
      const pool = task.questPool;
      if (!pool || pool.isMember === false) continue;
      if (getTaskStatus(task.taskId, statusMaps) === TaskStatus.Success) {
        counts.set(pool.poolId, (counts.get(pool.poolId) ?? 0) + 1);
      }
    }
    return counts;
  }, [taskIndex, statusMaps]);

  const pendingTierFocusRef = useRef<{ traderId: string; tier: TraderTierFilter } | null>(null);
  const lastTreeResetNonceRef = useRef(state.treeResetNonce);

  useEffect(() => {
    if (state.treeResetNonce === lastTreeResetNonceRef.current) return;
    lastTreeResetNonceRef.current = state.treeResetNonce;
    setActivePreset(null);
    setFocusedTier("all");
  }, [state.treeResetNonce]);

  useEffect(() => {
    const pending = pendingTierFocusRef.current;
    if (pending && pending.traderId === activeTraderId) {
      setFocusedTier(pending.tier);
      return;
    }
    setFocusedTier("all");
  }, [activeTraderId]);

  useEffect(() => {
    if (focusedTier === "all") return;
    if (treeHighlightedTaskId) {
      const highlighted = taskIndex.taskById.get(treeHighlightedTaskId);
      if (highlighted && highlighted.traderId === activeTraderId) {
        setFocusedTier("all");
      }
    }
  }, [treeHighlightedTaskId, activeTraderId, taskIndex, focusedTier]);

  const layout = useMemo(() => {
    const targets = multiFocusPresetMode
      ? (presetResolution?.targetTaskIds ?? [])
      : focusTaskId
        ? [focusTaskId]
        : [];
    if (targets.length) {
      return layoutMultiFocusSubgraph(taskIndex, targets, statusMaps, {
        scope: focusScope,
        includeDownstream,
        nodeWidth: NODE_WIDTH,
        nodeHeight: NODE_HEIGHT + 6,
        localeCode: locale,
        traderStatusById,
        poolVariables,
      });
    }
    // Always keep all loyalty tiers & chains rendered so tier buttons pan & center cleanly
    // instead of hiding neighboring tiers.
    return layoutTraderTree(taskIndex, activeTraderId, statusMaps, {
      hideCompleted,
      tierFilter: "all",
      poolVariables,
      nodeWidth: NODE_WIDTH,
      baseNodeHeight: NODE_HEIGHT,
      localeCode: locale,
    });
  }, [
    multiFocusPresetMode,
    presetResolution,
    focusTaskId,
    activeTraderId,
    taskIndex,
    statusMaps,
    traderStatusById,
    focusScope,
    includeDownstream,
    hideCompleted,
    poolVariables,
    locale,
  ]);

  const activePathCost = useMemo(() => {
    const targets =
      activePreset === "lightkeeper"
        ? taskIndex.lightkeeperUnlockTaskId
          ? [taskIndex.lightkeeperUnlockTaskId]
          : Array.from(taskIndex.lightkeeperChainIds)
        : presetResolution && presetResolution.targetTaskIds.length > 0
          ? presetResolution.targetTaskIds
          : mode === "focus" && focusTaskId
            ? [focusTaskId]
            : [];
    if (targets.length === 0) return null;
    return computeTargetPathCost(targets, taskIndex, statusMaps, traderStatusById, playerLevel);
  }, [
    activePreset,
    presetResolution,
    mode,
    focusTaskId,
    taskIndex,
    statusMaps,
    traderStatusById,
    playerLevel,
  ]);

  const choiceForkMap = useMemo(
    () => buildChoiceForkMap(taskIndex, statusMaps, traderStatusById),
    [taskIndex, statusMaps, traderStatusById]
  );

  const derankRisksByTaskId = useMemo(() => {
    const map = new Map<string, TraderDerankWarning[]>();
    for (const node of layout.nodes) {
      if (!node.task) continue;
      const fork = getChoiceComparisonForTask(node.taskId, choiceForkMap);
      const risks = collectTaskDerankRisks(
        node.task,
        taskIndex,
        traderStatusById,
        fork,
        statusMaps
      );
      if (risks.length > 0) {
        map.set(node.taskId, risks);
      }
    }
    return map;
  }, [layout.nodes, taskIndex, traderStatusById, choiceForkMap, statusMaps]);

  // Connected neighbor highlight set when hovering or selecting a node.
  // In Focus Mode the graph is already pruned to the target path, so only dim on active hover.
  const highlightedIds = useMemo(() => {
    const target =
      mode === "focus"
        ? hoveredTaskId
        : (hoveredTaskId ?? selectedDrawerTaskId ?? treeHighlightedTaskId);
    if (!target || !layout.nodeById.has(target)) return null;
    const set = new Set<string>([target]);
    for (const edge of layout.edges) {
      if (edge.sourceTaskId === target) set.add(edge.targetTaskId);
      if (edge.targetTaskId === target) set.add(edge.sourceTaskId);
    }
    return set;
  }, [mode, hoveredTaskId, selectedDrawerTaskId, treeHighlightedTaskId, layout]);

  const presetMatchesInView = useMemo(() => {
    if (!presetResolution || mode !== "trader") return false;
    return layout.nodes.some((n) => presetResolution.chainTaskIds.has(n.taskId));
  }, [presetResolution, mode, layout.nodes]);

  const fitToViewport = useCallback(() => {
    const el = viewportRef.current;
    if (!el || layout.width <= 0 || layout.height <= 0) return;
    const vw = el.clientWidth;
    const vh = el.clientHeight;
    if (vw <= 0 || vh <= 0) return;

    const pad = 28;
    const scaleX = (vw - pad * 2) / layout.width;
    const scaleY = (vh - pad * 2) / layout.height;
    const nextK = Math.max(MIN_SCALE, Math.min(1.05, Math.min(scaleX, scaleY)));
    const scaledW = layout.width * nextK;
    const scaledH = layout.height * nextK;
    const x = Math.round((vw - scaledW) / 2);
    const y = Math.round((vh - scaledH) / 2);
    setTransform({ x, y, k: nextK });
  }, [layout.width, layout.height]);

  const resetZoom100 = useCallback(() => {
    const el = viewportRef.current;
    if (!el) {
      setTransform({ x: 24, y: 24, k: 1 });
      return;
    }
    const vw = el.clientWidth;
    const vh = el.clientHeight;
    const x = layout.width < vw ? Math.round((vw - layout.width) / 2) : 28;
    const y = layout.height < vh ? Math.round((vh - layout.height) / 2) : 28;
    setTransform({ x, y, k: 1 });
  }, [layout.width, layout.height]);

  const centerOnActive = useCallback(() => {
    const el = viewportRef.current;
    if (!el || layout.nodes.length === 0) return;
    const candidates = layout.nodes.filter((n) => {
      if (mode === "focus" && n.isFocusTarget) return true;
      return isTaskActiveStatus(n.status) || isTaskAvailableStatus(n.status);
    });
    const targets = candidates.length > 0 ? candidates : layout.nodes;

    let minX = Infinity;
    let minY = Infinity;
    let maxX = -Infinity;
    let maxY = -Infinity;
    for (const n of targets) {
      minX = Math.min(minX, n.x);
      minY = Math.min(minY, n.y);
      maxX = Math.max(maxX, n.x + n.width);
      maxY = Math.max(maxY, n.y + n.height);
    }

    const vw = el.clientWidth;
    const vh = el.clientHeight;
    const bw = Math.max(240, maxX - minX);
    const bh = Math.max(120, maxY - minY);
    const pad = 48;
    const k = Math.max(
      MIN_SCALE,
      Math.min(1.1, Math.min((vw - pad * 2) / bw, (vh - pad * 2) / bh))
    );
    const cx = (minX + maxX) / 2;
    const cy = (minY + maxY) / 2;
    setTransform({
      x: Math.round(vw / 2 - cx * k),
      y: Math.round(vh / 2 - cy * k),
      k,
    });
  }, [layout.nodes, mode]);

  const clampTransform = useCallback(
    (next: TransformState): TransformState => {
      if (mode !== "trader") return next;
      const el = viewportRef.current;
      if (!el || layout.width <= 0 || layout.height <= 0) return next;
      const vw = el.clientWidth;
      const vh = el.clientHeight;
      if (vw <= 0 || vh <= 0) return next;

      const pad = 28;
      const scaledW = layout.width * next.k;
      const scaledH = layout.height * next.k;

      // Bound horizontal pan strictly to the largest band width when in Trader View.
      const x =
        scaledW <= vw - pad * 2
          ? Math.round((vw - scaledW) / 2)
          : Math.round(Math.max(vw - pad - scaledW, Math.min(pad, next.x)));

      // Bound vertical pan cleanly from the top band down to the bottom band.
      const y =
        scaledH <= vh - pad * 2
          ? Math.round((vh - scaledH) / 2)
          : Math.round(Math.max(vh - pad - scaledH, Math.min(pad, next.y)));

      return { x, y, k: next.k };
    },
    [mode, layout.width, layout.height]
  );

  const zoomAroundCenter = useCallback(
    (factor: number) => {
      const el = viewportRef.current;
      if (!el) return;
      const cx = el.clientWidth / 2;
      const cy = el.clientHeight / 2;
      setTransform((prev) => {
        const nextK = Math.max(MIN_SCALE, Math.min(MAX_SCALE, prev.k * factor));
        const ratio = nextK / prev.k;
        return clampTransform({
          x: cx - (cx - prev.x) * ratio,
          y: cy - (cy - prev.y) * ratio,
          k: nextK,
        });
      });
    },
    [clampTransform]
  );

  const centerOnNode = useCallback(
    (node: DagNodeLayout, zoomLevel = 0.85) => {
      const el = viewportRef.current;
      if (!el) return;
      const vw = el.clientWidth;
      const vh = el.clientHeight;
      if (vw <= 0 || vh <= 0) return;
      const k = Math.max(0.78, Math.min(MAX_SCALE, zoomLevel));
      const cx = node.x + node.width / 2;
      const cy = node.y + node.height / 2;
      setTransform(
        clampTransform({
          x: Math.round(vw / 2 - cx * k),
          y: Math.round(vh / 2 - cy * k),
          k,
        })
      );
    },
    [clampTransform]
  );

  const centerOnSection = useCallback(
    (section: DagSectionBand) => {
      const el = viewportRef.current;
      if (!el || section.width <= 0 || section.height <= 0) return;
      const vw = el.clientWidth;
      const vh = el.clientHeight;
      if (vw <= 0 || vh <= 0) return;

      const pad = 32;
      const scaleX = (vw - pad * 2) / section.width;
      const scaleY = (vh - pad * 2) / section.height;
      const fitK = Math.min(scaleX, scaleY);

      if (fitK >= 0.52) {
        const k = Math.max(MIN_SCALE, Math.min(0.95, fitK));
        const cx = section.x + section.width / 2;
        const cy = section.y + section.height / 2;
        setTransform(
          clampTransform({
            x: Math.round(vw / 2 - cx * k),
            y: Math.round(vh / 2 - cy * k),
            k,
          })
        );
        return;
      }

      // Large section (e.g. tall Chains band): keep cards readable and frame the band top cleanly.
      const k = Math.max(0.55, Math.min(0.88, scaleX));
      const scaledW = section.width * k;
      const x =
        scaledW <= vw - pad * 2
          ? Math.round(vw / 2 - (section.x + section.width / 2) * k)
          : Math.round(pad - section.x * k);
      const y = Math.round(pad - section.y * k);
      setTransform(clampTransform({ x, y, k }));
    },
    [clampTransform]
  );

  const centerInitialCamera = useCallback(() => {
    const el = viewportRef.current;
    if (!el || layout.width <= 0 || layout.height <= 0 || layout.nodes.length === 0) return;
    const vw = el.clientWidth;
    const vh = el.clientHeight;
    if (vw <= 0 || vh <= 0) return;

    const pad = 28;
    const scaleX = (vw - pad * 2) / layout.width;
    const scaleY = (vh - pad * 2) / layout.height;
    const fitScale = Math.min(scaleX, scaleY);

    if (mode === "focus") {
      const nextK = Math.max(MIN_SCALE, Math.min(0.95, fitScale));
      const scaledW = layout.width * nextK;
      const scaledH = layout.height * nextK;
      setTransform({
        x: Math.round((vw - scaledW) / 2),
        y: Math.round((vh - scaledH) / 2),
        k: nextK,
      });
      return;
    }

    if (fitScale >= 0.78) {
      const nextK = Math.min(1.0, fitScale);
      const scaledW = layout.width * nextK;
      const scaledH = layout.height * nextK;
      setTransform({
        x: Math.round((vw - scaledW) / 2),
        y: Math.round((vh - scaledH) / 2),
        k: nextK,
      });
      return;
    }

    // Tiered trader trees (LL1..LL4 + Chains): frame cleanly from the top instead of centering the top-left card in mid-viewport.
    if ((layout.sections?.length ?? 0) > 0) {
      const nextK = Math.min(0.92, Math.max(0.75, scaleX));
      const scaledW = layout.width * nextK;
      setTransform({
        x: scaledW <= vw - pad * 2 ? Math.round((vw - scaledW) / 2) : pad,
        y: pad,
        k: nextK,
      });
      return;
    }

    const activeOrAvailable =
      layout.nodes.find((n) => isTaskActiveStatus(n.status) || isTaskAvailableStatus(n.status)) ??
      layout.nodes[0];
    centerOnNode(activeOrAvailable, 0.85);
  }, [layout, mode, centerOnNode]);

  const focusTierSection = useCallback(
    (tier: TraderTierFilter) => {
      setFocusedTier(tier);
      if (tier === "all") {
        centerInitialCamera();
        return;
      }
      const sectionId = tierToSectionId(tier);
      const section = sectionId ? layout.sections?.find((s) => s.id === sectionId) : undefined;
      if (section) {
        centerOnSection(section);
      } else {
        centerInitialCamera();
      }
    },
    [layout.sections, centerOnSection, centerInitialCamera]
  );

  const navigationKey = JSON.stringify([
    selectedTraderId,
    activeTraderId,
    focusTaskId,
    activePreset,
    focusScope,
  ]);
  const lastCenteredNavigationKey = useRef<string | null>(null);
  const lastCenteredHighlight = useRef<string | null>(null);
  useLayoutEffect(() => {
    if (!treeHighlightedTaskId) lastCenteredHighlight.current = null;
    if (layout.nodes.length === 0) return;

    const navigationChanged = lastCenteredNavigationKey.current !== navigationKey;
    const highlightedNode = treeHighlightedTaskId
      ? layout.nodeById.get(treeHighlightedTaskId)
      : undefined;
    const newHighlight = highlightedNode && lastCenteredHighlight.current !== treeHighlightedTaskId;
    if (!navigationChanged && !newHighlight) return;

    const raf = window.requestAnimationFrame(() => {
      const viewport = viewportRef.current;
      if (!viewport || viewport.clientWidth <= 0 || viewport.clientHeight <= 0) return;
      const pending = pendingTierFocusRef.current;
      if (pending && pending.traderId === activeTraderId && mode !== "focus") {
        pendingTierFocusRef.current = null;
        const targetId = tierToSectionId(pending.tier);
        const section = targetId ? layout.sections?.find((s) => s.id === targetId) : undefined;
        if (section) {
          centerOnSection(section);
          lastCenteredNavigationKey.current = navigationKey;
          return;
        }
      }
      if (highlightedNode && mode !== "focus") {
        centerOnNode(highlightedNode, 0.85);
        lastCenteredHighlight.current = treeHighlightedTaskId;
      } else {
        if (highlightedNode) {
          lastCenteredHighlight.current = treeHighlightedTaskId;
        }
        centerInitialCamera();
      }
      lastCenteredNavigationKey.current = navigationKey;
    });
    return () => window.cancelAnimationFrame(raf);
  }, [
    navigationKey,
    treeHighlightedTaskId,
    activeTraderId,
    mode,
    layout,
    centerInitialCamera,
    centerOnNode,
    centerOnSection,
  ]);

  // Keyboard shortcuts: +, -, F, C, Esc
  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape" && dockedTask && !suppressInspectorEscape) {
        e.preventDefault();
        e.stopPropagation();
        appStore.closeTaskDrawer();
        return;
      }
      if (hasBlockingDrawer || suppressHotkeys) return;
      const target = e.target as HTMLElement | null;
      if (
        target &&
        (target.tagName === "INPUT" ||
          target.tagName === "TEXTAREA" ||
          target.tagName === "SELECT" ||
          target.isContentEditable)
      ) {
        return;
      }
      if (e.ctrlKey || e.metaKey || e.altKey) return;

      if (e.key === "+" || e.key === "=") {
        e.preventDefault();
        zoomAroundCenter(1.18);
      } else if (e.key === "-" || e.key === "_") {
        e.preventDefault();
        zoomAroundCenter(1 / 1.18);
      } else if (e.key === "f" || e.key === "F") {
        e.preventDefault();
        fitToViewport();
      } else if (e.key === "c" || e.key === "C") {
        e.preventDefault();
        centerOnActive();
      } else if (e.key === "Escape" && mode === "focus") {
        e.preventDefault();
        setActivePreset(null);
        appStore.navigate({ focus: null });
      }
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [
    dockedTask,
    suppressInspectorEscape,
    hasBlockingDrawer,
    suppressHotkeys,
    mode,
    fitToViewport,
    centerOnActive,
    zoomAroundCenter,
  ]);

  // Release latched drag state if window loses focus mid-drag
  useEffect(() => {
    const onBlur = () => {
      activePointersRef.current.clear();
      pinchRef.current = null;
      dragRef.current.captured = false;
      dragRef.current.pointerId = null;
      if (dragRef.current.active) {
        dragRef.current.active = false;
        setIsPanning(false);
      }
    };
    window.addEventListener("blur", onBlur);
    return () => window.removeEventListener("blur", onBlur);
  }, []);

  const handleViewportKeyDown = (e: KeyboardEvent) => {
    if (hasBlockingDrawer || suppressHotkeys) return;
    if (e.ctrlKey || e.metaKey || e.altKey) return;
    const target = e.target as HTMLElement | null;
    if (
      target &&
      (target.tagName === "INPUT" ||
        target.tagName === "TEXTAREA" ||
        target.tagName === "SELECT" ||
        target.isContentEditable)
    ) {
      return;
    }

    if (e.key === "ArrowUp") {
      e.preventDefault();
      setTransform((prev) => clampTransform({ ...prev, y: prev.y + KEYBOARD_PAN_STEP }));
    } else if (e.key === "ArrowDown") {
      e.preventDefault();
      setTransform((prev) => clampTransform({ ...prev, y: prev.y - KEYBOARD_PAN_STEP }));
    } else if (e.key === "ArrowLeft") {
      e.preventDefault();
      setTransform((prev) => clampTransform({ ...prev, x: prev.x + KEYBOARD_PAN_STEP }));
    } else if (e.key === "ArrowRight") {
      e.preventDefault();
      setTransform((prev) => clampTransform({ ...prev, x: prev.x - KEYBOARD_PAN_STEP }));
    } else if (e.key === "+" || e.key === "=") {
      e.preventDefault();
      e.stopPropagation();
      zoomAroundCenter(1.18);
    } else if (e.key === "-" || e.key === "_") {
      e.preventDefault();
      e.stopPropagation();
      zoomAroundCenter(1 / 1.18);
    }
  };

  const handleWheel = (e: WheelEvent) => {
    if (e.deltaY === 0 && e.deltaX === 0) return;
    e.preventDefault();
    const el = viewportRef.current;
    if (!el) return;

    // Ctrl/Cmd + Wheel (and trackpad pinch) zooms around the cursor.
    if (e.ctrlKey || e.metaKey) {
      if (e.deltaY === 0) return;
      const rect = el.getBoundingClientRect();
      const mx = e.clientX - rect.left;
      const my = e.clientY - rect.top;
      const factor = e.deltaY < 0 ? 1.12 : 1 / 1.12;
      setTransform((prev) => {
        const nextK = Math.max(MIN_SCALE, Math.min(MAX_SCALE, prev.k * factor));
        const ratio = nextK / prev.k;
        return clampTransform({
          x: mx - (mx - prev.x) * ratio,
          y: my - (my - prev.y) * ratio,
          k: nextK,
        });
      });
      return;
    }

    // Default scroll pans vertically (Shift+Wheel or trackpad deltaX pans horizontally).
    const dx = e.shiftKey && e.deltaX === 0 ? e.deltaY : e.deltaX;
    const dy = e.shiftKey && e.deltaX === 0 ? 0 : e.deltaY;
    setTransform((prev) =>
      clampTransform({
        ...prev,
        x: prev.x - dx,
        y: prev.y - dy,
      })
    );
  };

  const handlePointerDown = (e: PointerEvent) => {
    if (e.pointerType === "mouse" && e.button !== 0) return;
    const target = e.target as HTMLElement | null;
    if (target?.closest("button, a, input, select, .nrc-tree-camera-hud, .nrc-tree-legend")) return;

    const el = viewportRef.current;
    if (activePointersRef.current.size >= 2) return;
    activePointersRef.current.set(e.pointerId, { x: e.clientX, y: e.clientY });

    if (activePointersRef.current.size === 2 && el) {
      const pts = Array.from(activePointersRef.current.values());
      const rect = el.getBoundingClientRect();
      const dx = pts[1].x - pts[0].x;
      const dy = pts[1].y - pts[0].y;
      pinchRef.current = {
        dist: Math.hypot(dx, dy),
        midX: (pts[0].x + pts[1].x) / 2 - rect.left,
        midY: (pts[0].y + pts[1].y) / 2 - rect.top,
      };
      dragRef.current.active = false;
      dragRef.current.moved = true;
      setIsPanning(false);
      return;
    }

    pinchRef.current = null;
    dragRef.current = {
      active: true,
      pointerId: e.pointerId,
      captured: false,
      moved: false,
      startX: e.clientX,
      startY: e.clientY,
      origX: transformRef.current.x,
      origY: transformRef.current.y,
    };
  };

  const handlePointerMove = (e: PointerEvent) => {
    if (!activePointersRef.current.has(e.pointerId)) return;
    if (e.pointerType === "mouse" && dragRef.current.active && (e.buttons & 1) === 0) {
      handlePointerUp(e);
      return;
    }

    activePointersRef.current.set(e.pointerId, { x: e.clientX, y: e.clientY });

    if (activePointersRef.current.size === 2 && pinchRef.current && viewportRef.current) {
      const pts = Array.from(activePointersRef.current.values());
      const rect = viewportRef.current.getBoundingClientRect();
      const dist = Math.hypot(pts[1].x - pts[0].x, pts[1].y - pts[0].y);
      const midX = (pts[0].x + pts[1].x) / 2 - rect.left;
      const midY = (pts[0].y + pts[1].y) / 2 - rect.top;
      const prevPinch = pinchRef.current;

      if (dist > 4 && prevPinch.dist > 4) {
        const factor = dist / prevPinch.dist;
        const panDx = midX - prevPinch.midX;
        const panDy = midY - prevPinch.midY;
        setTransform((prev) => {
          const nextK = Math.max(MIN_SCALE, Math.min(MAX_SCALE, prev.k * factor));
          const ratio = nextK / prev.k;
          return {
            x: midX - (midX - (prev.x + panDx)) * ratio,
            y: midY - (midY - (prev.y + panDy)) * ratio,
            k: nextK,
          };
        });
      }
      pinchRef.current = { dist, midX, midY };
      return;
    }

    if (!dragRef.current.active || dragRef.current.pointerId !== e.pointerId) return;
    const dx = e.clientX - dragRef.current.startX;
    const dy = e.clientY - dragRef.current.startY;
    if (!dragRef.current.moved) {
      if (Math.abs(dx) <= 5 && Math.abs(dy) <= 5) return;
      dragRef.current.moved = true;
      setIsPanning(true);
      if (viewportRef.current?.setPointerCapture) {
        try {
          viewportRef.current.setPointerCapture(e.pointerId);
          dragRef.current.captured = true;
        } catch {
          // Synthetic pointers may not support capture.
        }
      }
    }
    setTransform((prev) =>
      clampTransform({
        ...prev,
        x: dragRef.current.origX + dx,
        y: dragRef.current.origY + dy,
      })
    );
  };

  const handlePointerUp = (e: PointerEvent) => {
    // Touch capture can transfer from a node to the viewport when panning starts.
    if (e.type === "lostpointercapture" && e.target !== viewportRef.current) return;
    if (!activePointersRef.current.has(e.pointerId)) return;
    const captured = dragRef.current.pointerId === e.pointerId && dragRef.current.captured;
    if (dragRef.current.pointerId === e.pointerId) {
      dragRef.current.pointerId = null;
      dragRef.current.captured = false;
    }
    try {
      if (captured && viewportRef.current?.hasPointerCapture?.(e.pointerId)) {
        viewportRef.current.releasePointerCapture(e.pointerId);
      }
    } catch {
      // Ignore synthetic pointer capture errors
    }
    const wasSingleDragClick =
      e.type === "pointerup" &&
      dragRef.current.active &&
      !dragRef.current.moved &&
      activePointersRef.current.size <= 1;
    activePointersRef.current.delete(e.pointerId);
    if (activePointersRef.current.size < 2) {
      pinchRef.current = null;
    }
    if (activePointersRef.current.size === 0) {
      dragRef.current.active = false;
      setIsPanning(false);
      if (wasSingleDragClick) {
        appStore.clearTreeHighlight();
      }
    }
  };

  const handlePortalChipClick = (e: MouseEvent, chip: CrossTraderPortalChip) => {
    e.stopPropagation();
    if (e.shiftKey) {
      appStore.focusTaskPath(chip.taskId);
      return;
    }
    appStore.navigate({
      view: "tree",
      trader: chip.traderId,
      focus: null,
      task: chip.taskId,
    });
  };

  const focusTask = focusTaskId ? (taskIndex.taskById.get(focusTaskId) ?? null) : null;
  const collectorAvailable = taskIndex.taskById.has(taskIndex.collectorTaskId);
  const lkAvailable = Boolean(taskIndex.lightkeeperUnlockTaskId);
  const hasActiveFilters =
    hideCompleted ||
    !dimCompleted ||
    activePreset !== null ||
    (mode === "trader" && focusedTier !== "all") ||
    (mode === "focus" && (focusScope !== "remaining" || includeDownstream));

  const resetFilters = () => {
    setHideCompleted(false);
    setDimCompleted(true);
    setFocusedTier("all");
    setFocusScope("remaining");
    setIncludeDownstream(false);
    setActivePreset(null);
    centerInitialCamera();
  };

  const isPresetActive = (preset: MilestonePresetId): boolean =>
    activePreset === preset ||
    (preset === "kappa" && mode === "focus" && focusTaskId === taskIndex.collectorTaskId) ||
    (preset === "lightkeeper" &&
      mode === "focus" &&
      Boolean(taskIndex.lightkeeperUnlockTaskId) &&
      focusTaskId === taskIndex.lightkeeperUnlockTaskId);

  const handleSelectPreset = (preset: MilestonePresetId) => {
    if (isPresetActive(preset)) {
      setActivePreset(null);
      appStore.clearTreeHighlight();
      if (mode === "focus") {
        appStore.navigate({ focus: null });
      }
      return;
    }

    setActivePreset(preset);
    setFocusedTier("all");
    if (preset === "pinned" || preset === "labyrinth") {
      appStore.clearTreeHighlight();
      if (focusTaskId) appStore.navigate({ focus: null });
      return;
    }

    if (preset === "kappa" && collectorAvailable) {
      appStore.focusTaskPath(taskIndex.collectorTaskId);
      return;
    }
    if (preset === "lightkeeper" && taskIndex.lightkeeperUnlockTaskId) {
      appStore.focusTaskPath(taskIndex.lightkeeperUnlockTaskId);
      return;
    }

    appStore.clearTreeHighlight();
    const res = resolveMilestonePreset(preset, taskIndex, { pinnedTaskIds, statusMaps });
    const hasMatchInCurrentTrader =
      mode === "trader" &&
      taskIndex.allTasks.some(
        (q) => q.traderId === activeTraderId && res.chainTaskIds.has(q.taskId)
      );

    if (!hasMatchInCurrentTrader && res.targetTaskIds.length > 0) {
      const preferredTargetId =
        res.targetTaskIds.find((id) => getTaskStatus(id, statusMaps) !== TaskStatus.Success) ??
        res.targetTaskIds[0];
      const targetTask = taskIndex.taskById.get(preferredTargetId);
      if (targetTask) {
        appStore.navigate({
          view: "tree",
          trader: targetTask.traderId,
          focus: null,
        });
        return;
      }
    }

    if (mode === "focus") {
      appStore.navigate({ focus: null });
    }
  };

  const presetLabel = (preset: MilestonePresetId): string => {
    switch (preset) {
      case "kappa":
        return t("tree.presetKappa");
      case "lightkeeper":
        return t("tree.presetLightkeeper");
      case "gunsmith":
        return t("tree.presetGunsmith");
      case "btr":
        return t("tree.presetBtr");
      case "labyrinth":
        return t("tree.presetLabyrinth");
      case "pinned":
        return t("tree.presetPinned", { count: pinnedTaskIds.size });
    }
  };

  const renderNodeCard = (node: DagNodeLayout) => {
    if (node.milestone) {
      const m = node.milestone;
      const tierKey: TraderTierFilter =
        m.loyaltyLevel === 1
          ? "ll1"
          : m.loyaltyLevel === 2
            ? "ll2"
            : m.loyaltyLevel === 3
              ? "ll3"
              : "ll4";
      const dimmedByHover = highlightedIds !== null && !highlightedIds.has(node.taskId);
      const openMilestoneTier = () => {
        if (multiFocusPresetMode) setActivePreset(null);
        if (activeTraderId === m.traderId && mode === "trader") {
          focusTierSection(tierKey);
        } else {
          pendingTierFocusRef.current = { traderId: m.traderId, tier: tierKey };
        }
        appStore.navigate({
          view: "tree",
          trader: m.traderId,
          focus: null,
        });
      };

      const pct =
        m.kind === "pool_wave" && (m.requiredCount ?? 0) > 0
          ? Math.min(100, Math.round(((m.currentCount ?? 0) / (m.requiredCount ?? 1)) * 100))
          : m.isMet
            ? 100
            : 0;

      const metaSummary =
        m.kind === "trader_loyalty"
          ? [
              m.requiredLevel != null ? `Lv ${m.requiredLevel}` : null,
              m.requiredStanding != null ? `Rep ${m.requiredStanding.toFixed(2)}` : null,
            ]
              .filter(Boolean)
              .join(" · ")
          : `${Math.min(m.currentCount ?? 0, m.requiredCount ?? 0)}/${m.requiredCount ?? 0} ${translateWithFallback(t, "tree.tierDoneShort", "done")}`;

      return (
        <div
          key={node.taskId}
          class={`nrc-dag-node is-milestone ${m.isMet ? "is-complete" : "is-locked"} ${dimmedByHover ? "is-dimmed" : ""}`}
          style={{
            left: `${node.x}px`,
            top: `${node.y}px`,
            width: `${node.width}px`,
            height: `${node.height}px`,
            borderLeftColor: node.traderColor,
          }}
          onMouseEnter={() => setHoveredTaskId(node.taskId)}
          onMouseLeave={() => setHoveredTaskId((cur) => (cur === node.taskId ? null : cur))}
          onClick={(e) => {
            e.stopPropagation();
            if (dragRef.current.moved) return;
            openMilestoneTier();
          }}
          role="button"
          tabIndex={0}
          onKeyDown={(e) => {
            if (e.target !== e.currentTarget) return;
            if (e.key === "Enter" || e.key === " ") {
              e.preventDefault();
              openMilestoneTier();
            }
          }}
        >
          <div class="nrc-dag-node-head">
            <span class="nrc-dag-node-title" title={node.title}>
              {node.title}
            </span>
            <span class={`nrc-mini-tag nrc-mono ${m.isMet ? "is-complete" : "is-milestone-tag"}`}>
              {m.isMet
                ? `✓ LL${m.loyaltyLevel}`
                : m.kind === "trader_loyalty"
                  ? `LL${m.loyaltyLevel}`
                  : `${m.currentCount ?? 0}/${m.requiredCount ?? 0}`}
            </span>
          </div>
          <div class="nrc-dag-node-meta">
            <span class="nrc-dag-trader-pill" style={{ color: node.traderColor }}>
              {m.traderName}
            </span>
            {metaSummary && <span class="nrc-mono nrc-text-muted">{metaSummary}</span>}
            <span class="nrc-dag-milestone-cta nrc-mono">LL{m.loyaltyLevel} →</span>
          </div>
          {m.kind === "pool_wave" && (
            <div class="nrc-dag-progress-bar">
              <div
                class={`nrc-dag-progress-fill ${m.isMet ? "is-complete" : ""}`}
                style={{ width: `${pct}%` }}
              />
            </div>
          )}
        </div>
      );
    }

    if (!node.task) return null;
    const status = node.status;
    const isComplete = status === TaskStatus.Success;
    const isActive = isTaskActiveStatus(status);
    const isAvailable = isTaskAvailableStatus(status);
    const isKappa = taskIndex.kappaRequiredIds.has(node.taskId);
    const isPinned = pinnedTaskIds.has(node.taskId);
    const unlockUnix =
      status === TaskStatus.AvailableAfter
        ? statusMaps.availableAfterUnlockUnixByTaskId.get(node.taskId)
        : null;
    const derankRisks = derankRisksByTaskId.get(node.taskId) ?? [];
    const eventBadge = getEventBadgeDisplay(node.task.event, locale);
    const progress = getObjectiveProgressSummary(
      node.task,
      statusMaps,
      taskIndex.flattenedObjectivesByTaskId.get(node.taskId)
    );

    const isPresetMatch = Boolean(presetResolution?.chainTaskIds.has(node.taskId));
    const isPresetTarget = Boolean(presetResolution?.targetTaskIds.includes(node.taskId));
    const dimmedByPreset = presetMatchesInView && !isPresetMatch;
    const dimmedByToggle = dimCompleted && isComplete && !node.isFocusTarget;
    const dimmedByHover = highlightedIds !== null && !highlightedIds.has(node.taskId);
    const isDimmed = dimmedByToggle || dimmedByHover || (highlightedIds === null && dimmedByPreset);
    const isSelected = selectedDrawerTaskId === node.taskId;
    const isTreeHighlighted = treeHighlightedTaskId === node.taskId;

    const statusClass = isComplete
      ? "is-complete"
      : isActive
        ? "is-active"
        : isAvailable
          ? "is-available"
          : isTaskFailedStatus(status)
            ? "is-failed"
            : "is-locked";

    return (
      <div
        key={node.taskId}
        class={`nrc-dag-node ${statusClass} ${node.isFocusTarget || isPresetTarget ? "is-focus-target" : ""} ${isPresetMatch ? "is-preset-match" : ""} ${isSelected ? "is-selected" : ""} ${isTreeHighlighted ? "nrc-tree-node--highlighted is-highlighted" : ""} ${isDimmed ? "is-dimmed" : ""}`}
        style={{
          left: `${node.x}px`,
          top: `${node.y}px`,
          width: `${node.width}px`,
          height: `${node.height}px`,
          borderLeftColor: node.traderColor,
        }}
        onMouseEnter={() => setHoveredTaskId(node.taskId)}
        onMouseLeave={() => setHoveredTaskId((cur) => (cur === node.taskId ? null : cur))}
        onClick={(e) => {
          e.stopPropagation();
          if (dragRef.current.moved) return;
          if (treeHighlightedTaskId && treeHighlightedTaskId !== node.taskId) {
            appStore.clearTreeHighlight();
          }
          appStore.openTaskDrawer(node.taskId);
        }}
        role="button"
        tabIndex={0}
        onKeyDown={(e) => {
          if (e.target !== e.currentTarget) return;
          if (e.key === "Enter" || e.key === " ") {
            e.preventDefault();
            if (treeHighlightedTaskId && treeHighlightedTaskId !== node.taskId) {
              appStore.clearTreeHighlight();
            }
            appStore.openTaskDrawer(node.taskId);
          }
        }}
      >
        <div class="nrc-dag-node-head">
          <span class="nrc-dag-node-title" title={node.title}>
            {node.title}
          </span>
          <PinTaskButton taskId={node.taskId} pinned={isPinned} compact />
          <TaskStatusBadge status={status} compact />
        </div>

        <div class="nrc-dag-node-meta">
          {mode === "focus" && (
            <span class="nrc-dag-trader-pill" style={{ color: node.traderColor }}>
              {node.traderName}
            </span>
          )}
          {mode === "focus" && node.task.questPool && node.task.questPool.waveThreshold > 0 && (
            <span
              class="nrc-mini-tag nrc-mono"
              title={translateWithFallback(t, "tree.tierPoolHint", "Trader loyalty-tier pool")}
            >
              LL{node.task.questPool.loyaltyLevel} ·{" "}
              {Math.min(
                node.task.questPool.waveThreshold,
                Math.max(
                  poolVariables?.[node.task.questPool.poolId] ?? 0,
                  completedPoolMembersByPoolId.get(node.task.questPool.poolId) ?? 0
                )
              )}
              /{node.task.questPool.waveThreshold}
            </span>
          )}
          {node.task.minLevel !== null && (
            <span class="nrc-mono nrc-text-muted">
              {t("common.levelPlus", { level: node.task.minLevel })}
            </span>
          )}
          {isKappa && (
            <span class="nrc-mini-tag is-kappa" title={t("common.kappa")}>
              {t("common.kappaShort")}
            </span>
          )}
          {node.task.isModded && (
            <span class="nrc-mini-tag is-mod" title={t("common.modded")}>
              {t("common.moddedShort")}
            </span>
          )}
          <TimeGateBadge unlockUnix={unlockUnix} compact />
          <DerankRiskBadge risks={derankRisks} compact />
          <StoryImpactBadge impacts={node.task.storyImpacts} compact />
          {eventBadge && (
            <span
              class={`nrc-mini-tag nrc-tag-event ${eventBadge.cssClass}`}
              title={eventBadge.label}
            >
              {eventBadge.label}
            </span>
          )}
          {progress.total > 0 && (
            <span class="nrc-dag-obj-count nrc-mono">
              {progress.completed}/{progress.total}
            </span>
          )}
        </div>

        {progress.total > 0 && (
          <div class="nrc-dag-progress-bar">
            <div
              class={`nrc-dag-progress-fill ${isComplete ? "is-complete" : ""}`}
              style={{ width: `${progress.percent}%` }}
            />
          </div>
        )}

        {node.incomingCrossTraders.mode !== "none" && (
          <div class="nrc-portal-row">
            {node.incomingCrossTraders.mode === "chips"
              ? node.incomingCrossTraders.chips.map((chip) => {
                  const gateLabel = formatDurationRangeSeconds(
                    chip.availableAfterSeconds,
                    chip.availableAfterSecondsMax
                  );
                  const baseTitle = t("tree.prereqPortalTitle", {
                    trader: chip.traderName,
                    title: chip.title,
                  });
                  return (
                    <button
                      key={`in-${chip.taskId}`}
                      type="button"
                      class="nrc-portal-chip"
                      style={{ borderColor: chip.traderColor }}
                      title={
                        gateLabel
                          ? `${baseTitle} · ${t("tree.availableAfter", { duration: gateLabel })}`
                          : baseTitle
                      }
                      onClick={(e) => handlePortalChipClick(e, chip)}
                    >
                      <span style={{ color: chip.traderColor }}>← {chip.traderName}:</span>{" "}
                      <span class="nrc-portal-title">{chip.title}</span>
                      {gateLabel && (
                        <span class="nrc-portal-timegate nrc-mono">
                          <IconClock size={9} />
                          {gateLabel}
                        </span>
                      )}
                    </button>
                  );
                })
              : node.incomingCrossTraders.hub && (
                  <button
                    type="button"
                    class="nrc-portal-hub"
                    title={t("tree.focusUpstreamTitle")}
                    onClick={(e) => {
                      e.stopPropagation();
                      appStore.focusTaskPath(node.taskId);
                    }}
                  >
                    ←{" "}
                    {t("tree.hubPrereqs", {
                      completed: node.incomingCrossTraders.hub.completedCount,
                      total: node.incomingCrossTraders.hub.totalCount,
                    })}
                  </button>
                )}
          </div>
        )}

        {node.outgoingCrossTraders.mode !== "none" && (
          <div class="nrc-portal-row">
            {node.outgoingCrossTraders.mode === "chips"
              ? node.outgoingCrossTraders.chips.map((chip) => {
                  const gateLabel = formatDurationRangeSeconds(
                    chip.availableAfterSeconds,
                    chip.availableAfterSecondsMax
                  );
                  const baseTitle = t("tree.unlockPortalTitle", {
                    trader: chip.traderName,
                    title: chip.title,
                  });
                  return (
                    <button
                      key={`out-${chip.taskId}`}
                      type="button"
                      class="nrc-portal-chip"
                      style={{ borderColor: chip.traderColor }}
                      title={
                        gateLabel
                          ? `${baseTitle} · ${t("tree.availableAfter", { duration: gateLabel })}`
                          : baseTitle
                      }
                      onClick={(e) => handlePortalChipClick(e, chip)}
                    >
                      <span style={{ color: chip.traderColor }}>→ {chip.traderName}:</span>{" "}
                      <span class="nrc-portal-title">{chip.title}</span>
                      {gateLabel && (
                        <span class="nrc-portal-timegate nrc-mono">
                          <IconClock size={9} />
                          {gateLabel}
                        </span>
                      )}
                    </button>
                  );
                })
              : node.outgoingCrossTraders.hub && (
                  <button
                    type="button"
                    class="nrc-portal-hub"
                    title={t("tree.focusDownstreamTitle")}
                    onClick={(e) => {
                      e.stopPropagation();
                      setIncludeDownstream(true);
                      appStore.focusTaskPath(node.taskId);
                    }}
                  >
                    →{" "}
                    {t("tree.hubUnlocks", {
                      completed: node.outgoingCrossTraders.hub.completedCount,
                      total: node.outgoingCrossTraders.hub.totalCount,
                    })}
                  </button>
                )}
          </div>
        )}
      </div>
    );
  };

  const localizedNotice = layout.truncatedByCap
    ? focusScope === "remaining"
      ? translateWithFallback(
          t,
          "tree.focusCapNoticeRemaining",
          "Showing {shown} nearest remaining tasks out of {total} total prerequisites (cap: {cap}).",
          {
            shown: layout.shownAncestorCount,
            total: layout.totalAncestorCount,
            cap: 220,
          }
        )
      : t("tree.focusCapNotice", {
          shown: layout.shownAncestorCount,
          total: layout.totalAncestorCount,
          cap: 220,
        })
    : layout.notice
      ? t("tree.focusNotFound")
      : null;

  return (
    <div class="nrc-tree-view">
      {/* Trader Bar */}
      <div class="nrc-trader-bar" role="tablist" aria-label={t("tree.tablistAria")}>
        {taskIndex.traders.map((trader) => {
          const stats = traderStats.get(trader.traderId) ?? { total: 0, complete: 0, active: 0 };
          const color = taskIndex.traderColorById.get(trader.traderId) ?? "#64748b";
          const isSelected = mode === "trader" && trader.traderId === activeTraderId;
          const access = getTraderAccessState(
            trader.traderId,
            tasksByTraderId.get(trader.traderId) ?? [],
            taskIndex,
            statusMaps,
            traderStatusById,
            playerLevel,
            state.storyIndex
          );
          const accessDisplay = describeTraderAccess(trader.traderId, access, taskIndex, t);

          return (
            <button
              key={trader.traderId}
              type="button"
              role="tab"
              aria-selected={isSelected}
              class={`nrc-trader-pill ${isSelected ? "is-active" : ""} ${accessDisplay.isHardLocked ? "is-locked" : accessDisplay.isTasksLocked ? "is-tasks-locked" : ""}`}
              style={{ "--trader-color": color } as JSX.CSSProperties}
              title={
                accessDisplay.isHardLocked || accessDisplay.isTasksLocked
                  ? accessDisplay.detailText
                  : undefined
              }
              onClick={() => {
                if (multiFocusPresetMode) setActivePreset(null);
                if (isSelected) {
                  setFocusedTier("all");
                  setActivePreset(null);
                  centerInitialCamera();
                }
                if (treeHighlightedTaskId) {
                  appStore.clearTreeHighlight();
                }
                appStore.navigate({
                  view: "tree",
                  trader: trader.traderId,
                  focus: null,
                  task: null,
                });
              }}
            >
              <TraderAvatar
                traderId={trader.traderId}
                name={trader.name}
                avatarUrl={trader.avatarUrl}
                color={color}
                size={22}
                locked={accessDisplay.isHardLocked}
              />
              <span class="nrc-trader-pill-name">{trader.name}</span>
              <span class="nrc-trader-pill-counts nrc-mono">
                {accessDisplay.isHardLocked && (
                  <span class="nrc-ll-badge is-locked">
                    <IconLock size={9} /> {accessDisplay.badgeText}
                  </span>
                )}
                {accessDisplay.isTasksLocked && (
                  <span class="nrc-tasks-locked-pill is-tasks-locked">
                    {accessDisplay.badgeText}
                  </span>
                )}
                {stats.active > 0 && (
                  <span class="nrc-count-active" title={t("tree.activeQuestsTitle")}>
                    {stats.active}
                  </span>
                )}
                <span>
                  {stats.complete}/{stats.total}
                </span>
              </span>
            </button>
          );
        })}
      </div>

      {/* Mode & Controls Toolbar */}
      <div class="nrc-tree-toolbar">
        <div class="nrc-toolbar-group">
          <div class="nrc-segmented" role="group" aria-label={t("tree.modeAria")}>
            <button
              type="button"
              class={`nrc-seg-btn ${mode === "trader" ? "is-active" : ""}`}
              aria-pressed={mode === "trader"}
              onClick={() => {
                if (multiFocusPresetMode) setActivePreset(null);
                appStore.navigate({ focus: null });
              }}
            >
              {t("tree.traderTree")}
            </button>
            <button
              type="button"
              class={`nrc-seg-btn ${mode === "focus" ? "is-active" : ""}`}
              aria-pressed={mode === "focus"}
              onClick={() => {
                if (mode === "focus") return;
                const fallbackId =
                  selectedDrawerTaskId ??
                  (collectorAvailable ? taskIndex.collectorTaskId : null) ??
                  layout.nodes[0]?.taskId ??
                  taskIndex.allTasks[0]?.taskId;
                if (fallbackId) {
                  appStore.focusTaskPath(fallbackId);
                }
              }}
            >
              {t("tree.focusPath")}
            </button>
          </div>

          <div class="nrc-preset-strip">
            {collectorAvailable && (
              <button
                type="button"
                aria-pressed={isPresetActive("kappa")}
                class={`nrc-btn nrc-btn-xs ${isPresetActive("kappa") ? "is-highlight" : ""}`}
                onClick={() => handleSelectPreset("kappa")}
                title={t("tree.focusKappaTitle")}
              >
                {t("tree.presetKappa")}
              </button>
            )}

            {lkAvailable && taskIndex.lightkeeperUnlockTaskId && (
              <button
                type="button"
                aria-pressed={isPresetActive("lightkeeper")}
                class={`nrc-btn nrc-btn-xs ${isPresetActive("lightkeeper") ? "is-highlight" : ""}`}
                onClick={() => handleSelectPreset("lightkeeper")}
                title={t("tree.focusLightkeeperTitle")}
              >
                {t("tree.presetLightkeeper")}
              </button>
            )}

            <button
              type="button"
              aria-pressed={isPresetActive("gunsmith")}
              class={`nrc-btn nrc-btn-xs ${isPresetActive("gunsmith") ? "is-highlight" : ""}`}
              onClick={() => handleSelectPreset("gunsmith")}
            >
              {t("tree.presetGunsmith")}
            </button>

            <button
              type="button"
              aria-pressed={isPresetActive("labyrinth")}
              class={`nrc-btn nrc-btn-xs ${isPresetActive("labyrinth") ? "is-highlight" : ""}`}
              onClick={() => handleSelectPreset("labyrinth")}
            >
              {t("tree.presetLabyrinth")}
            </button>

            {pinnedTaskIds.size > 0 && (
              <button
                type="button"
                aria-pressed={isPresetActive("pinned")}
                class={`nrc-btn nrc-btn-xs ${isPresetActive("pinned") ? "is-highlight" : ""}`}
                onClick={() => handleSelectPreset("pinned")}
              >
                {t("tree.presetPinned", { count: pinnedTaskIds.size })}
              </button>
            )}
          </div>

          <button
            type="button"
            class="nrc-btn nrc-btn-xs"
            onClick={onOpenSearch}
            title={t("tree.pickQuestTitle")}
          >
            <IconSearch size={13} />
            <span>{t("tree.pickQuest")}</span>
          </button>
        </div>

        {(mode === "focus" && focusTask) || activePreset ? (
          <div class="nrc-toolbar-group">
            {mode === "focus" && focusTask ? (
              <span class="nrc-focus-badge">
                <IconCrosshair size={13} />
                <strong>{getTaskDisplayTitle(focusTask)}</strong>
              </span>
            ) : activePreset ? (
              <span class="nrc-focus-badge">
                <IconCrosshair size={13} />
                <strong>{t("tree.presetLabel", { name: presetLabel(activePreset) })}</strong>
              </span>
            ) : null}

            {activePathCost && (
              <span class="nrc-pathcost-pill nrc-mono">
                {t("pathCost.summary", {
                  count: activePathCost.remainingTaskCount,
                  level: activePathCost.maxMinLevel || playerLevel,
                  hours: Math.round((activePathCost.criticalPathTimeGateSeconds / 3600) * 10) / 10,
                })}
                {activePathCost.unmetTraderRequirements.length > 0 && (
                  <span class="nrc-warn-text">
                    {" · "}
                    {activePathCost.unmetTraderRequirements
                      .slice(0, 2)
                      .map((r) =>
                        r.kind === "loyalty"
                          ? t("pathCost.unmetTraderLl", {
                              trader: r.traderName,
                              current: r.currentValue,
                              required: r.requiredValue,
                            })
                          : t("pathCost.unmetTraderRep", {
                              trader: r.traderName,
                              current: r.currentValue.toFixed(2),
                              required: r.requiredValue.toFixed(2),
                            })
                      )
                      .join(", ")}
                    {activePathCost.unmetTraderRequirements.length > 2 &&
                      ` (${t("common.moreCount", {
                        count: activePathCost.unmetTraderRequirements.length - 2,
                      })})`}
                  </span>
                )}
              </span>
            )}

            {activePreset && (mode === "trader" || multiFocusPresetMode) && (
              <button
                type="button"
                class="nrc-btn nrc-btn-xs"
                onClick={() => setActivePreset(null)}
              >
                {t("tree.clearPreset")}
              </button>
            )}

            {(multiFocusPresetMode || focusTask) && (
              <>
                <div class="nrc-segmented" role="group" aria-label={t("tree.focusScopeAria")}>
                  <button
                    type="button"
                    class={`nrc-seg-btn ${focusScope === "remaining" ? "is-active" : ""}`}
                    aria-pressed={focusScope === "remaining"}
                    onClick={() => setFocusScope("remaining")}
                  >
                    {t("tree.remaining")}
                  </button>
                  <button
                    type="button"
                    class={`nrc-seg-btn ${focusScope === "all" ? "is-active" : ""}`}
                    aria-pressed={focusScope === "all"}
                    onClick={() => setFocusScope("all")}
                  >
                    {t("tree.allWithCount", {
                      count:
                        layout.totalAncestorCount +
                        layout.nodes.filter((node) => node.isFocusTarget).length,
                    })}
                  </button>
                </div>
                <label class="nrc-toggle-chip">
                  <input
                    type="checkbox"
                    checked={includeDownstream}
                    onChange={(e) => setIncludeDownstream(e.currentTarget.checked)}
                  />
                  <span>{t("tree.downstream")}</span>
                </label>
              </>
            )}
          </div>
        ) : null}

        <div class="nrc-toolbar-group nrc-toolbar-right">
          {mode === "trader" && layout.availableTiers && layout.availableTiers.length > 1 && (
            <div
              class="nrc-segmented nrc-tree-tier-filter"
              role="group"
              aria-label={translateWithFallback(
                t,
                "tree.tierCenterAria",
                "Center view on loyalty tier"
              )}
            >
              {layout.availableTiers.map((tier) => {
                const label =
                  tier === "all"
                    ? translateWithFallback(t, "story.evidenceFilterAll", "All")
                    : tier === "chains"
                      ? translateWithFallback(t, "tree.tierChainsShort", "Chains")
                      : tier.toUpperCase();
                return (
                  <button
                    key={tier}
                    type="button"
                    class={`nrc-seg-btn ${focusedTier === tier ? "is-active" : ""}`}
                    aria-pressed={focusedTier === tier}
                    onClick={() => focusTierSection(tier)}
                  >
                    {label}
                  </button>
                );
              })}
            </div>
          )}
          {mode === "trader" && (
            <label class="nrc-toggle-chip">
              <input
                type="checkbox"
                checked={hideCompleted}
                onChange={(e) => setHideCompleted(e.currentTarget.checked)}
              />
              <span>{t("tree.hideCompleted")}</span>
            </label>
          )}
          <label class="nrc-toggle-chip">
            <input
              type="checkbox"
              checked={dimCompleted}
              onChange={(e) => setDimCompleted(e.currentTarget.checked)}
            />
            <span>{t("tree.dimCompleted")}</span>
          </label>
          {hasActiveFilters && (
            <button type="button" class="nrc-btn nrc-btn-xs" onClick={resetFilters}>
              {t("tree.resetFilters")}
            </button>
          )}
        </div>
      </div>

      {localizedNotice && (
        <div class="nrc-tree-notice">
          <span>{localizedNotice}</span>
          {focusScope === "all" && (
            <button
              type="button"
              class="nrc-btn nrc-btn-xs"
              onClick={() => setFocusScope("remaining")}
            >
              {t("tree.switchToRemaining")}
            </button>
          )}
        </div>
      )}

      {/* Interactive Pan/Zoom Stage + Optional Docked Desktop Inspector */}
      <div class={`nrc-tree-workspace ${dockedTask ? "has-inspector" : ""}`}>
        <div
          ref={viewportRef}
          role="region"
          // biome-ignore lint/a11y/noNoninteractiveTabindex: keyboard-pannable/zoomable DAG canvas viewport
          tabIndex={0}
          aria-label={translateWithFallback(t, "tree.viewportAria", "Task tree graph canvas")}
          class={`nrc-tree-viewport ${isPanning ? "is-panning" : ""}`}
          style={{ touchAction: "none" }}
          onKeyDown={handleViewportKeyDown}
          onWheel={handleWheel}
          onPointerDown={handlePointerDown}
          onPointerMove={handlePointerMove}
          onPointerUp={handlePointerUp}
          onPointerCancel={handlePointerUp}
          onPointerLeave={(e) => {
            if (e.pointerType === "mouse" && !dragRef.current.captured) handlePointerUp(e);
          }}
          onLostPointerCapture={handlePointerUp}
        >
          {layout.nodes.length === 0 ? (
            <div class="nrc-empty-state">
              <strong>{t("tree.emptyTitle")}</strong>
              <p>{mode === "focus" ? t("tree.emptyFocus") : t("tree.emptyTrader")}</p>
              <div class="nrc-tag-row">
                {mode === "focus" && focusScope === "remaining" && (
                  <button
                    type="button"
                    class="nrc-btn nrc-btn-xs"
                    onClick={() => setFocusScope("all")}
                  >
                    {t("tree.allWithCount", { count: layout.totalAncestorCount + 1 })}
                  </button>
                )}
                {hasActiveFilters && (
                  <button type="button" class="nrc-btn nrc-btn-xs" onClick={resetFilters}>
                    {t("tree.resetFilters")}
                  </button>
                )}
              </div>
            </div>
          ) : (
            <div
              class="nrc-tree-stage"
              style={{
                width: `${layout.width}px`,
                height: `${layout.height}px`,
                transform: `translate3d(${transform.x}px, ${transform.y}px, 0) scale(${transform.k})`,
              }}
            >
              {/* Loyalty-Tier Pool & Chains Section Bands (EFT 1.0 core traders) */}
              {layout.sections?.map((section) => {
                const heading =
                  section.kind === "chains"
                    ? translateWithFallback(
                        t,
                        "tree.tierChainsHeading",
                        "Quest Chains & Cross-Trader"
                      )
                    : translateWithFallback(t, "tree.tierPoolHeading", "LL{level}", {
                        level: section.loyaltyLevel ?? 1,
                      });
                const isFocusedBand = tierToSectionId(focusedTier) === section.id;
                return (
                  <div
                    key={section.id}
                    class={`nrc-tree-section-band is-${section.kind} ${isFocusedBand ? "is-focused-band" : ""}`}
                    data-section-id={section.id}
                    style={{
                      left: `${section.x}px`,
                      top: `${section.y}px`,
                      width: `${section.width}px`,
                      height: `${section.height}px`,
                    }}
                  >
                    <div class="nrc-tree-section-head">
                      <span class="nrc-tree-section-title">{heading}</span>
                      <span class="nrc-tree-section-count nrc-mono">
                        {section.completedCount}/{section.totalCount}{" "}
                        {translateWithFallback(t, "tree.tierDoneShort", "done")}
                      </span>
                    </div>
                    {section.waveColumns.map((col) => (
                      <div
                        key={`${section.id}-w${col.threshold}`}
                        class="nrc-tree-wave-header"
                        style={{
                          left: `${col.x - section.x}px`,
                          width: `${col.width}px`,
                        }}
                      >
                        {col.threshold === 0
                          ? translateWithFallback(t, "tree.waveStart", "Start")
                          : translateWithFallback(t, "tree.waveThreshold", "{count} done", {
                              count: col.threshold,
                            })}
                      </div>
                    ))}
                  </div>
                );
              })}

              <svg
                class="nrc-tree-svg"
                aria-hidden="true"
                width={layout.width}
                height={layout.height}
                viewBox={`0 0 ${layout.width} ${layout.height}`}
              >
                <defs>
                  <marker
                    id="nrc-arrow-complete"
                    viewBox="0 0 10 10"
                    refX="8.5"
                    refY="5"
                    markerWidth="6"
                    markerHeight="6"
                    orient="auto-start-reverse"
                  >
                    <path d="M 0 1.5 L 8.5 5 L 0 8.5 z" />
                  </marker>
                  <marker
                    id="nrc-arrow-accept"
                    viewBox="0 0 10 10"
                    refX="8.5"
                    refY="5"
                    markerWidth="6"
                    markerHeight="6"
                    orient="auto-start-reverse"
                  >
                    <path d="M 0 1.5 L 8.5 5 L 0 8.5 z" />
                  </marker>
                  <marker
                    id="nrc-arrow-fail"
                    viewBox="0 0 10 10"
                    refX="8.5"
                    refY="5"
                    markerWidth="6"
                    markerHeight="6"
                    orient="auto-start-reverse"
                  >
                    <path d="M 0 1.5 L 8.5 5 L 0 8.5 z" />
                  </marker>
                  <marker
                    id="nrc-arrow-highlight"
                    viewBox="0 0 10 10"
                    refX="8.5"
                    refY="5"
                    markerWidth="7"
                    markerHeight="7"
                    orient="auto-start-reverse"
                  >
                    <path d="M 0 1.5 L 8.5 5 L 0 8.5 z" />
                  </marker>
                </defs>

                {layout.edges.map((edge) => {
                  const targetFocus =
                    hoveredTaskId ?? selectedDrawerTaskId ?? treeHighlightedTaskId;
                  const isEdgeHighlighted =
                    targetFocus !== null &&
                    (edge.sourceTaskId === targetFocus || edge.targetTaskId === targetFocus);

                  const srcNode = layout.nodeById.get(edge.sourceTaskId);
                  const isCompletedEdge =
                    dimCompleted && srcNode?.status === TaskStatus.Success && !isEdgeHighlighted;
                  const isDimmedEdge =
                    (highlightedIds !== null && !isEdgeHighlighted) || isCompletedEdge;

                  const markerId = isEdgeHighlighted
                    ? "url(#nrc-arrow-highlight)"
                    : edge.styleKind === "accept"
                      ? "url(#nrc-arrow-accept)"
                      : edge.styleKind === "fail"
                        ? "url(#nrc-arrow-fail)"
                        : "url(#nrc-arrow-complete)";

                  return (
                    <g
                      key={edge.id}
                      class={`nrc-edge-group is-${edge.styleKind} ${isEdgeHighlighted ? "is-highlighted" : ""} ${isDimmedEdge ? "is-dimmed" : ""}`}
                    >
                      <path d={edge.pathD} class="nrc-edge-path" marker-end={markerId} />
                    </g>
                  );
                })}
              </svg>

              {/* Timegate edge pills rendered crisply in HTML layer */}
              {layout.edges
                .filter((edge) => Boolean(edge.timegateLabel))
                .map((edge) => (
                  <div
                    key={`tg-${edge.id}`}
                    class="nrc-edge-timegate"
                    style={{
                      left: `${edge.labelPoint.x}px`,
                      top: `${edge.labelPoint.y}px`,
                    }}
                    title={t("tree.availableAfter", { duration: edge.timegateLabel })}
                  >
                    <IconClock size={10} />
                    <span>{edge.timegateLabel}</span>
                  </div>
                ))}

              {/* HTML Quest Cards */}
              {layout.nodes.map(renderNodeCard)}
            </div>
          )}

          {/* Edge Legend Overlay (collapsible) */}
          <section
            class={`nrc-tree-legend ${legendCollapsed ? "is-collapsed" : ""}`}
            aria-label={t("tree.legendAria")}
          >
            <button
              type="button"
              class="nrc-tree-legend-toggle"
              aria-expanded={!legendCollapsed}
              onClick={() => setLegendCollapsed((prev) => !prev)}
            >
              {legendCollapsed ? "Legend ▸" : "Legend ▾"}
            </button>
            {!legendCollapsed && (
              <>
                <span class="nrc-legend-item">
                  <span class="nrc-legend-line is-complete" /> {t("trigger.onComplete")}
                </span>
                <span class="nrc-legend-item">
                  <span class="nrc-legend-line is-accept" /> {t("trigger.onAccept")}
                </span>
                <span class="nrc-legend-item">
                  <span class="nrc-legend-line is-fail" /> {t("trigger.onFail")}
                </span>
                <span class="nrc-legend-item">
                  <IconClock size={11} /> {t("tree.legendTimegate")}
                </span>
              </>
            )}
          </section>

          {/* Floating Camera Controls HUD */}
          <div
            class="nrc-tree-camera-hud"
            role="toolbar"
            aria-label={translateWithFallback(t, "tree.cameraControlsAria", "Tree camera controls")}
            onWheel={(e) => e.stopPropagation()}
          >
            <button
              type="button"
              class="nrc-btn nrc-btn-xs"
              onClick={fitToViewport}
              title={t("tree.fitTitle")}
            >
              {t("tree.fitWholeTree")}
            </button>
            <button
              type="button"
              class="nrc-btn nrc-btn-xs"
              onClick={resetZoom100}
              title={t("tree.zoom100Title")}
            >
              100%
            </button>
            <button
              type="button"
              class="nrc-btn nrc-btn-xs"
              onClick={centerOnActive}
              title={t("tree.centerActiveTitle")}
            >
              {t("tree.centerActive")}
            </button>
            <span class="nrc-tree-camera-sep" aria-hidden="true" />
            <button
              type="button"
              class="nrc-btn nrc-btn-xs"
              onClick={() => zoomAroundCenter(1 / 1.18)}
              title={t("tree.zoomOutTitle")}
              aria-label={t("tree.zoomOutAria")}
            >
              −
            </button>
            <span class="nrc-mono nrc-zoom-readout">{Math.round(transform.k * 100)}%</span>
            <button
              type="button"
              class="nrc-btn nrc-btn-xs"
              onClick={() => zoomAroundCenter(1.18)}
              title={t("tree.zoomInTitle")}
              aria-label={t("tree.zoomInAria")}
            >
              +
            </button>
          </div>
        </div>

        {dockedTask && (
          <aside class="nrc-tree-inspector" aria-label={t("detail.dialogAria")}>
            <div class="nrc-drawer-topbar">
              <div class="nrc-drawer-topbar-lead">
                <span class="nrc-drawer-kicker">{t("detail.kicker")}</span>
                <span class="nrc-drawer-title" title={getTaskDisplayTitle(dockedTask)}>
                  {getTaskDisplayTitle(dockedTask)}
                </span>
              </div>
              <button
                type="button"
                class="nrc-icon-btn"
                onClick={() => appStore.closeTaskDrawer()}
                aria-label={t("detail.closeAria")}
                title={t("detail.closeTitle")}
              >
                <IconClose size={16} />
              </button>
            </div>
            <div ref={inspectorScrollRef} class="nrc-drawer-scroll">
              <TaskDetailContent
                task={dockedTask}
                taskIndex={taskIndex}
                statusMaps={statusMaps}
                onSelectTask={(nextId) => appStore.openTaskDrawer(nextId)}
              />
            </div>
          </aside>
        )}
      </div>
    </div>
  );
}
