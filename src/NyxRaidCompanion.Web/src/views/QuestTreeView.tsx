import type { JSX } from "preact";
import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from "preact/hooks";
import { IconClock, IconCrosshair, IconLock, IconSearch } from "../components/Icons";
import {
  DerankRiskBadge,
  PinQuestButton,
  QuestStatusBadge,
  TimeGateBadge,
} from "../components/StatusViews";
import { describeTraderAccess, TraderAvatar } from "../components/TraderBadge";
import {
  type CrossTraderPortalChip,
  type DagNodeLayout,
  type FocusScope,
  layoutFocusSubgraph,
  layoutTraderTree,
} from "../domain/dagLayout";
import {
  computeTargetPathCost,
  evaluateTraderDerankRisks,
  type MilestonePresetId,
  resolveMilestonePreset,
  type TraderDerankWarning,
} from "../domain/progressionIntel";
import {
  type BuiltQuestIndex,
  getObjectiveProgressSummary,
  getQuestDisplayTitle,
  getQuestStatus,
  getTraderAccessState,
  isQuestActiveStatus,
  isQuestAvailableStatus,
  type LiveStatusMaps,
} from "../domain/questIndex";
import { getEventBadgeDisplay } from "../i18n/labels";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, useAppStore } from "../state/store";
import { type QuestBranchDto, QuestStatus } from "../types/api";

interface QuestTreeViewProps {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  selectedTraderId: string | null;
  focusQuestId: string | null;
  selectedDrawerQuestId: string | null;
  suppressHotkeys?: boolean;
  onOpenSearch: () => void;
}

interface TransformState {
  x: number;
  y: number;
  k: number;
}

const MIN_SCALE = 0.16;
const MAX_SCALE = 2.2;

export function QuestTreeView({
  questIndex,
  statusMaps,
  selectedTraderId,
  focusQuestId,
  selectedDrawerQuestId,
  suppressHotkeys = false,
  onOpenSearch,
}: QuestTreeViewProps): JSX.Element {
  const { locale, t } = useTranslation();
  const state = useAppStore();
  const pinnedQuestIds = state.pinnedQuestIds;
  const traderStatusById = state.traderStatusById;
  const playerLevel = state.activeProfile?.level ?? 1;

  const mode: "trader" | "focus" = focusQuestId ? "focus" : "trader";
  const activeTraderId =
    selectedTraderId && questIndex.traderById.has(selectedTraderId)
      ? selectedTraderId
      : (questIndex.traders[0]?.traderId ?? "");

  const [focusScope, setFocusScope] = useState<FocusScope>("remaining");
  const [includeDownstream, setIncludeDownstream] = useState(false);
  const [hideCompleted, setHideCompleted] = useState(false);
  const [dimCompleted, setDimCompleted] = useState(true);
  const [activePreset, setActivePreset] = useState<MilestonePresetId | null>(null);
  const [hoveredQuestId, setHoveredQuestId] = useState<string | null>(null);
  const [transform, setTransform] = useState<TransformState>({ x: 24, y: 24, k: 1 });
  const [isPanning, setIsPanning] = useState(false);

  // Clear pinned preset automatically if all pins are removed
  useEffect(() => {
    if (activePreset === "pinned" && pinnedQuestIds.size === 0) {
      setActivePreset(null);
    }
  }, [activePreset, pinnedQuestIds.size]);

  // Keep preset in sync if user manually focuses a non-preset quest
  useEffect(() => {
    if (!focusQuestId) return;
    if (activePreset === "kappa" && focusQuestId === questIndex.collectorQuestId) return;
    if (activePreset === "lightkeeper" && focusQuestId === questIndex.lightkeeperUnlockQuestId) {
      return;
    }
    if (activePreset !== null) {
      setActivePreset(null);
    }
  }, [
    focusQuestId,
    activePreset,
    questIndex.collectorQuestId,
    questIndex.lightkeeperUnlockQuestId,
  ]);

  const viewportRef = useRef<HTMLDivElement>(null);
  const dragRef = useRef<{
    active: boolean;
    moved: boolean;
    startX: number;
    startY: number;
    origX: number;
    origY: number;
  }>({ active: false, moved: false, startX: 0, startY: 0, origX: 0, origY: 0 });

  // Trader counts and quests for the top trader strip
  const { traderStats, questsByTraderId } = useMemo(() => {
    const map = new Map<string, { total: number; complete: number; active: number }>();
    const qMap = new Map<string, QuestBranchDto[]>();
    for (const trader of questIndex.traders) {
      map.set(trader.traderId, { total: 0, complete: 0, active: 0 });
      qMap.set(trader.traderId, []);
    }
    for (const quest of questIndex.allQuests) {
      const bucket = map.get(quest.traderId);
      if (bucket) {
        bucket.total++;
        const status = getQuestStatus(quest.questId, statusMaps);
        if (status === QuestStatus.Success) bucket.complete++;
        else if (isQuestActiveStatus(status)) bucket.active++;
      }
      qMap.get(quest.traderId)?.push(quest);
    }
    return { traderStats: map, questsByTraderId: qMap };
  }, [questIndex, statusMaps]);

  const layout = useMemo(() => {
    if (mode === "focus" && focusQuestId) {
      return layoutFocusSubgraph(questIndex, focusQuestId, statusMaps, {
        scope: focusScope,
        includeDownstream,
      });
    }
    return layoutTraderTree(questIndex, activeTraderId, statusMaps, {
      hideCompleted,
    });
  }, [
    mode,
    focusQuestId,
    activeTraderId,
    questIndex,
    statusMaps,
    focusScope,
    includeDownstream,
    hideCompleted,
  ]);

  const presetResolution = useMemo(() => {
    if (!activePreset) return null;
    return resolveMilestonePreset(activePreset, questIndex, {
      pinnedQuestIds,
      statusMaps,
    });
  }, [activePreset, questIndex, pinnedQuestIds, statusMaps]);

  const activePathCost = useMemo(() => {
    const targets =
      presetResolution && presetResolution.targetQuestIds.length > 0
        ? presetResolution.targetQuestIds
        : mode === "focus" && focusQuestId
          ? [focusQuestId]
          : [];
    if (targets.length === 0) return null;
    return computeTargetPathCost(targets, questIndex, statusMaps, traderStatusById, playerLevel);
  }, [presetResolution, mode, focusQuestId, questIndex, statusMaps, traderStatusById, playerLevel]);

  const derankRisksByQuestId = useMemo(() => {
    const map = new Map<string, TraderDerankWarning[]>();
    for (const node of layout.nodes) {
      const risks = evaluateTraderDerankRisks(node.quest, questIndex, traderStatusById, "both");
      if (risks.length > 0) {
        map.set(node.questId, risks);
      }
    }
    return map;
  }, [layout.nodes, questIndex, traderStatusById]);

  // Connected neighbor highlight set when hovering or selecting a node
  const highlightedIds = useMemo(() => {
    const target = hoveredQuestId ?? selectedDrawerQuestId;
    if (!target || !layout.nodeById.has(target)) return null;
    const set = new Set<string>([target]);
    for (const edge of layout.edges) {
      if (edge.sourceQuestId === target) set.add(edge.targetQuestId);
      if (edge.targetQuestId === target) set.add(edge.sourceQuestId);
    }
    return set;
  }, [hoveredQuestId, selectedDrawerQuestId, layout]);

  const presetMatchesInView = useMemo(() => {
    if (!presetResolution || mode !== "trader") return false;
    return layout.nodes.some((n) => presetResolution.chainQuestIds.has(n.questId));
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
      return isQuestActiveStatus(n.status) || isQuestAvailableStatus(n.status);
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

  const zoomAroundCenter = useCallback((factor: number) => {
    const el = viewportRef.current;
    if (!el) return;
    const cx = el.clientWidth / 2;
    const cy = el.clientHeight / 2;
    setTransform((prev) => {
      const nextK = Math.max(MIN_SCALE, Math.min(MAX_SCALE, prev.k * factor));
      const ratio = nextK / prev.k;
      return {
        x: cx - (cx - prev.x) * ratio,
        y: cy - (cy - prev.y) * ratio,
        k: nextK,
      };
    });
  }, []);

  // Auto-fit when trader / mode / focus / scope / downstream / hideCompleted changes
  const layoutFitKey = `${mode}|${activeTraderId}|${focusQuestId ?? ""}|${focusScope}|${includeDownstream ? 1 : 0}|${hideCompleted ? 1 : 0}`;
  useLayoutEffect(() => {
    const raf = window.requestAnimationFrame(() => {
      fitToViewport();
    });
    return () => window.cancelAnimationFrame(raf);
  }, [layoutFitKey, fitToViewport]);

  // Keyboard shortcuts: +, -, F, C, Esc
  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (selectedDrawerQuestId || suppressHotkeys) return;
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
        appStore.navigate({ focus: null });
      }
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [
    selectedDrawerQuestId,
    suppressHotkeys,
    mode,
    fitToViewport,
    centerOnActive,
    zoomAroundCenter,
  ]);

  const handleWheel = (e: WheelEvent) => {
    e.preventDefault();
    const el = viewportRef.current;
    if (!el) return;
    const rect = el.getBoundingClientRect();
    const mx = e.clientX - rect.left;
    const my = e.clientY - rect.top;
    const factor = e.deltaY < 0 ? 1.12 : 1 / 1.12;

    setTransform((prev) => {
      const nextK = Math.max(MIN_SCALE, Math.min(MAX_SCALE, prev.k * factor));
      const ratio = nextK / prev.k;
      return {
        x: mx - (mx - prev.x) * ratio,
        y: my - (my - prev.y) * ratio,
        k: nextK,
      };
    });
  };

  const handlePointerDown = (e: PointerEvent) => {
    if (e.button !== 0) return;
    const target = e.target as HTMLElement | null;
    if (target?.closest("button, a, input, select")) return;

    dragRef.current = {
      active: true,
      moved: false,
      startX: e.clientX,
      startY: e.clientY,
      origX: transform.x,
      origY: transform.y,
    };
    setIsPanning(true);
  };

  const handlePointerMove = (e: PointerEvent) => {
    if (!dragRef.current.active) return;
    const dx = e.clientX - dragRef.current.startX;
    const dy = e.clientY - dragRef.current.startY;
    if (Math.abs(dx) > 3 || Math.abs(dy) > 3) {
      dragRef.current.moved = true;
    }
    setTransform((prev) => ({
      ...prev,
      x: dragRef.current.origX + dx,
      y: dragRef.current.origY + dy,
    }));
  };

  const handlePointerUp = () => {
    dragRef.current.active = false;
    setIsPanning(false);
  };

  const handlePortalChipClick = (e: MouseEvent, chip: CrossTraderPortalChip) => {
    e.stopPropagation();
    if (e.shiftKey) {
      appStore.focusQuestPath(chip.questId);
      return;
    }
    appStore.navigate({
      view: "tree",
      trader: chip.traderId,
      focus: null,
      quest: chip.questId,
    });
  };

  const focusQuest = focusQuestId ? (questIndex.questById.get(focusQuestId) ?? null) : null;
  const collectorAvailable = questIndex.questById.has(questIndex.collectorQuestId);
  const lkAvailable = Boolean(questIndex.lightkeeperUnlockQuestId);
  const hasActiveFilters =
    hideCompleted ||
    !dimCompleted ||
    activePreset !== null ||
    (mode === "focus" && (focusScope !== "remaining" || includeDownstream));

  const resetFilters = () => {
    setHideCompleted(false);
    setDimCompleted(true);
    setFocusScope("remaining");
    setIncludeDownstream(false);
    setActivePreset(null);
  };

  const handleSelectPreset = (preset: MilestonePresetId) => {
    if (activePreset === preset) {
      setActivePreset(null);
      if (mode === "focus" && (preset === "kappa" || preset === "lightkeeper")) {
        appStore.navigate({ focus: null });
      }
      return;
    }

    setActivePreset(preset);

    if (preset === "kappa" && collectorAvailable) {
      appStore.focusQuestPath(questIndex.collectorQuestId);
      return;
    }
    if (preset === "lightkeeper" && questIndex.lightkeeperUnlockQuestId) {
      appStore.focusQuestPath(questIndex.lightkeeperUnlockQuestId);
      return;
    }

    const res = resolveMilestonePreset(preset, questIndex, { pinnedQuestIds, statusMaps });
    const hasMatchInCurrentTrader =
      mode === "trader" &&
      questIndex.allQuests.some(
        (q) => q.traderId === activeTraderId && res.chainQuestIds.has(q.questId)
      );

    if (!hasMatchInCurrentTrader && res.targetQuestIds.length > 0) {
      const preferredTargetId =
        res.targetQuestIds.find((id) => getQuestStatus(id, statusMaps) !== QuestStatus.Success) ??
        res.targetQuestIds[0];
      const targetQuest = questIndex.questById.get(preferredTargetId);
      if (targetQuest) {
        appStore.navigate({
          view: "tree",
          trader: targetQuest.traderId,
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
        return t("tree.presetPinned", { count: pinnedQuestIds.size });
    }
  };

  const renderNodeCard = (node: DagNodeLayout) => {
    const status = node.status;
    const isComplete = status === QuestStatus.Success;
    const isActive = isQuestActiveStatus(status);
    const isAvailable = isQuestAvailableStatus(status);
    const isKappa = questIndex.kappaRequiredIds.has(node.questId);
    const isPinned = pinnedQuestIds.has(node.questId);
    const unlockUnix =
      status === QuestStatus.AvailableAfter
        ? statusMaps.availableAfterUnlockUnixByQuestId.get(node.questId)
        : null;
    const derankRisks = derankRisksByQuestId.get(node.questId) ?? [];
    const eventBadge = getEventBadgeDisplay(node.quest.event, locale);
    const progress = getObjectiveProgressSummary(
      node.quest,
      statusMaps,
      questIndex.flattenedObjectivesByQuestId.get(node.questId)
    );

    const isPresetMatch = Boolean(presetResolution?.chainQuestIds.has(node.questId));
    const isPresetTarget = Boolean(presetResolution?.targetQuestIds.includes(node.questId));
    const dimmedByPreset = presetMatchesInView && !isPresetMatch;
    const dimmedByToggle = dimCompleted && isComplete && !node.isFocusTarget;
    const dimmedByHover = highlightedIds !== null && !highlightedIds.has(node.questId);
    const isDimmed = dimmedByToggle || dimmedByHover || (highlightedIds === null && dimmedByPreset);
    const isSelected = selectedDrawerQuestId === node.questId;

    const statusClass = isComplete
      ? "is-complete"
      : isActive
        ? "is-active"
        : isAvailable
          ? "is-available"
          : "is-locked";

    return (
      <div
        key={node.questId}
        class={`nrc-dag-node ${statusClass} ${node.isFocusTarget || isPresetTarget ? "is-focus-target" : ""} ${isPresetMatch ? "is-preset-match" : ""} ${isSelected ? "is-selected" : ""} ${isDimmed ? "is-dimmed" : ""}`}
        style={{
          left: `${node.x}px`,
          top: `${node.y}px`,
          width: `${node.width}px`,
          height: `${node.height}px`,
          borderLeftColor: node.traderColor,
        }}
        onMouseEnter={() => setHoveredQuestId(node.questId)}
        onMouseLeave={() => setHoveredQuestId((cur) => (cur === node.questId ? null : cur))}
        onClick={(e) => {
          e.stopPropagation();
          if (dragRef.current.moved) return;
          appStore.openQuestDrawer(node.questId);
        }}
        role="button"
        tabIndex={0}
        onKeyDown={(e) => {
          if (e.key === "Enter" || e.key === " ") {
            e.preventDefault();
            appStore.openQuestDrawer(node.questId);
          }
        }}
      >
        <div class="nrc-dag-node-head">
          <span class="nrc-dag-node-title" title={node.title}>
            {node.title}
          </span>
          <PinQuestButton questId={node.questId} pinned={isPinned} compact />
          <QuestStatusBadge status={status} compact />
        </div>

        <div class="nrc-dag-node-meta">
          {mode === "focus" && (
            <span class="nrc-dag-trader-pill" style={{ color: node.traderColor }}>
              {node.traderName}
            </span>
          )}
          {node.quest.minLevel !== null && (
            <span class="nrc-mono nrc-text-muted">
              {t("common.levelPlus", { level: node.quest.minLevel })}
            </span>
          )}
          {isKappa && (
            <span class="nrc-mini-tag is-kappa" title={t("common.kappa")}>
              {t("common.kappaShort")}
            </span>
          )}
          {node.quest.isModded && (
            <span class="nrc-mini-tag is-mod" title={t("common.modded")}>
              {t("common.moddedShort")}
            </span>
          )}
          <TimeGateBadge unlockUnix={unlockUnix} compact />
          <DerankRiskBadge risks={derankRisks} compact />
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
              ? node.incomingCrossTraders.chips.map((chip) => (
                  <button
                    key={`in-${chip.questId}`}
                    type="button"
                    class="nrc-portal-chip"
                    style={{ borderColor: chip.traderColor }}
                    title={t("tree.prereqPortalTitle", {
                      trader: chip.traderName,
                      title: chip.title,
                    })}
                    onClick={(e) => handlePortalChipClick(e, chip)}
                  >
                    <span style={{ color: chip.traderColor }}>← {chip.traderName}:</span>{" "}
                    <span class="nrc-portal-title">{chip.title}</span>
                  </button>
                ))
              : node.incomingCrossTraders.hub && (
                  <button
                    type="button"
                    class="nrc-portal-hub"
                    title={t("tree.focusUpstreamTitle")}
                    onClick={(e) => {
                      e.stopPropagation();
                      appStore.focusQuestPath(node.questId);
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
              ? node.outgoingCrossTraders.chips.map((chip) => (
                  <button
                    key={`out-${chip.questId}`}
                    type="button"
                    class="nrc-portal-chip"
                    style={{ borderColor: chip.traderColor }}
                    title={t("tree.unlockPortalTitle", {
                      trader: chip.traderName,
                      title: chip.title,
                    })}
                    onClick={(e) => handlePortalChipClick(e, chip)}
                  >
                    <span style={{ color: chip.traderColor }}>→ {chip.traderName}:</span>{" "}
                    <span class="nrc-portal-title">{chip.title}</span>
                  </button>
                ))
              : node.outgoingCrossTraders.hub && (
                  <button
                    type="button"
                    class="nrc-portal-hub"
                    title={t("tree.focusDownstreamTitle")}
                    onClick={(e) => {
                      e.stopPropagation();
                      setIncludeDownstream(true);
                      appStore.focusQuestPath(node.questId);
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
    ? t("tree.focusCapNotice", {
        shown: layout.nodes.length,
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
        {questIndex.traders.map((trader) => {
          const stats = traderStats.get(trader.traderId) ?? { total: 0, complete: 0, active: 0 };
          const color = questIndex.traderColorById.get(trader.traderId) ?? "#64748b";
          const isSelected = mode === "trader" && trader.traderId === activeTraderId;
          const access = getTraderAccessState(
            trader.traderId,
            questsByTraderId.get(trader.traderId) ?? [],
            questIndex,
            statusMaps,
            traderStatusById,
            playerLevel
          );
          const accessDisplay = describeTraderAccess(trader.traderId, access, questIndex, t);

          return (
            <button
              key={trader.traderId}
              type="button"
              role="tab"
              aria-selected={isSelected}
              class={`nrc-trader-pill ${isSelected ? "is-active" : ""} ${accessDisplay.isHardLocked ? "is-locked" : accessDisplay.isQuestsLocked ? "is-quests-locked" : ""}`}
              style={{ "--trader-color": color } as JSX.CSSProperties}
              title={
                accessDisplay.isHardLocked || accessDisplay.isQuestsLocked
                  ? accessDisplay.detailText
                  : undefined
              }
              onClick={() =>
                appStore.navigate({
                  view: "tree",
                  trader: trader.traderId,
                  focus: null,
                })
              }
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
                {accessDisplay.isQuestsLocked && (
                  <span class="nrc-tasks-locked-pill is-quests-locked">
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
              onClick={() => appStore.navigate({ focus: null })}
            >
              {t("tree.traderTree")}
            </button>
            <button
              type="button"
              class={`nrc-seg-btn ${mode === "focus" ? "is-active" : ""}`}
              aria-pressed={mode === "focus"}
              onClick={() => {
                if (focusQuestId) return;
                const fallbackId =
                  selectedDrawerQuestId ??
                  (collectorAvailable ? questIndex.collectorQuestId : null) ??
                  layout.nodes[0]?.questId ??
                  questIndex.allQuests[0]?.questId;
                if (fallbackId) {
                  appStore.focusQuestPath(fallbackId);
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
                class={`nrc-btn nrc-btn-xs ${activePreset === "kappa" || focusQuestId === questIndex.collectorQuestId ? "is-highlight" : ""}`}
                onClick={() => handleSelectPreset("kappa")}
                title={t("tree.focusKappaTitle")}
              >
                {t("tree.presetKappa")}
              </button>
            )}

            {lkAvailable && questIndex.lightkeeperUnlockQuestId && (
              <button
                type="button"
                class={`nrc-btn nrc-btn-xs ${activePreset === "lightkeeper" || focusQuestId === questIndex.lightkeeperUnlockQuestId ? "is-highlight" : ""}`}
                onClick={() => handleSelectPreset("lightkeeper")}
                title={t("tree.focusLightkeeperTitle")}
              >
                {t("tree.presetLightkeeper")}
              </button>
            )}

            <button
              type="button"
              class={`nrc-btn nrc-btn-xs ${activePreset === "gunsmith" ? "is-highlight" : ""}`}
              onClick={() => handleSelectPreset("gunsmith")}
            >
              {t("tree.presetGunsmith")}
            </button>

            <button
              type="button"
              class={`nrc-btn nrc-btn-xs ${activePreset === "btr" ? "is-highlight" : ""}`}
              onClick={() => handleSelectPreset("btr")}
            >
              {t("tree.presetBtr")}
            </button>

            <button
              type="button"
              class={`nrc-btn nrc-btn-xs ${activePreset === "labyrinth" ? "is-highlight" : ""}`}
              onClick={() => handleSelectPreset("labyrinth")}
            >
              {t("tree.presetLabyrinth")}
            </button>

            {pinnedQuestIds.size > 0 && (
              <button
                type="button"
                class={`nrc-btn nrc-btn-xs ${activePreset === "pinned" ? "is-highlight" : ""}`}
                onClick={() => handleSelectPreset("pinned")}
              >
                {t("tree.presetPinned", { count: pinnedQuestIds.size })}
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

        {(mode === "focus" && focusQuest) || activePreset ? (
          <div class="nrc-toolbar-group">
            {mode === "focus" && focusQuest ? (
              <span class="nrc-focus-badge">
                <IconCrosshair size={13} />
                <strong>{getQuestDisplayTitle(focusQuest)}</strong>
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
                  count: activePathCost.remainingQuestCount,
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
                  </span>
                )}
              </span>
            )}

            {activePreset && mode === "trader" && (
              <button
                type="button"
                class="nrc-btn nrc-btn-xs"
                onClick={() => setActivePreset(null)}
              >
                {t("tree.clearPreset")}
              </button>
            )}

            {mode === "focus" && focusQuest && (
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
                    {t("tree.allWithCount", { count: layout.totalAncestorCount + 1 })}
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
          <button
            type="button"
            class="nrc-btn nrc-btn-xs"
            onClick={fitToViewport}
            title={t("tree.fitTitle")}
          >
            {t("tree.fit")}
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

      {/* Interactive Pan/Zoom Stage */}
      <div
        ref={viewportRef}
        class={`nrc-tree-viewport ${isPanning ? "is-panning" : ""}`}
        onWheel={handleWheel}
        onPointerDown={handlePointerDown}
        onPointerMove={handlePointerMove}
        onPointerUp={handlePointerUp}
        onPointerCancel={handlePointerUp}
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
                  <path d="M 0 1.5 L 8.5 5 L 0 8.5 z" fill="#5e7290" />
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
                  <path d="M 0 1.5 L 8.5 5 L 0 8.5 z" fill="#d4a64a" />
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
                  <path d="M 0 1.5 L 8.5 5 L 0 8.5 z" fill="#ef4444" />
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
                  <path d="M 0 1.5 L 8.5 5 L 0 8.5 z" fill="#f5c96a" />
                </marker>
              </defs>

              {layout.edges.map((edge) => {
                const targetFocus = hoveredQuestId ?? selectedDrawerQuestId;
                const isEdgeHighlighted =
                  targetFocus !== null &&
                  (edge.sourceQuestId === targetFocus || edge.targetQuestId === targetFocus);

                const srcNode = layout.nodeById.get(edge.sourceQuestId);
                const isCompletedEdge =
                  dimCompleted && srcNode?.status === QuestStatus.Success && !isEdgeHighlighted;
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

        {/* Edge Legend Overlay */}
        <section class="nrc-tree-legend" aria-label={t("tree.legendAria")}>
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
        </section>
      </div>
    </div>
  );
}
