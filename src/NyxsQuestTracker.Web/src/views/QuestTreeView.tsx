import type { JSX } from "preact";
import {
  useCallback,
  useEffect,
  useLayoutEffect,
  useMemo,
  useRef,
  useState,
} from "preact/hooks";
import { TraderAvatar } from "../components/TraderBadge";
import { IconClock, IconCrosshair, IconSearch } from "../components/Icons";
import { QuestStatusBadge } from "../components/StatusViews";
import {
  layoutFocusSubgraph,
  layoutTraderTree,
  type CrossTraderPortalChip,
  type DagNodeLayout,
  type FocusScope,
} from "../domain/dagLayout";
import {
  getObjectiveProgressSummary,
  getQuestDisplayTitle,
  getQuestStatus,
  isQuestActiveStatus,
  isQuestAvailableStatus,
  type BuiltQuestIndex,
  type LiveStatusMaps,
} from "../domain/questIndex";
import { appStore } from "../state/store";
import { QuestStatus } from "../types/api";

interface QuestTreeViewProps {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  selectedTraderId: string | null;
  focusQuestId: string | null;
  selectedDrawerQuestId: string | null;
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
  onOpenSearch,
}: QuestTreeViewProps): JSX.Element {
  const mode: "trader" | "focus" = focusQuestId ? "focus" : "trader";
  const activeTraderId =
    selectedTraderId && questIndex.traderById.has(selectedTraderId)
      ? selectedTraderId
      : questIndex.traders[0]?.traderId ?? "";

  const [focusScope, setFocusScope] = useState<FocusScope>("remaining");
  const [includeDownstream, setIncludeDownstream] = useState(false);
  const [dimCompleted, setDimCompleted] = useState(false);
  const [hoveredQuestId, setHoveredQuestId] = useState<string | null>(null);
  const [transform, setTransform] = useState<TransformState>({ x: 24, y: 24, k: 1 });
  const [isPanning, setIsPanning] = useState(false);

  const viewportRef = useRef<HTMLDivElement>(null);
  const dragRef = useRef<{
    active: boolean;
    moved: boolean;
    startX: number;
    startY: number;
    origX: number;
    origY: number;
  }>({ active: false, moved: false, startX: 0, startY: 0, origX: 0, origY: 0 });

  // Trader counts for the top trader strip
  const traderStats = useMemo(() => {
    const map = new Map<string, { total: number; complete: number; active: number }>();
    for (const trader of questIndex.traders) {
      map.set(trader.traderId, { total: 0, complete: 0, active: 0 });
    }
    for (const quest of questIndex.allQuests) {
      const bucket = map.get(quest.traderId);
      if (!bucket) continue;
      bucket.total++;
      const status = getQuestStatus(quest.questId, statusMaps);
      if (status === QuestStatus.Success) bucket.complete++;
      else if (isQuestActiveStatus(status)) bucket.active++;
    }
    return map;
  }, [questIndex, statusMaps]);

  const layout = useMemo(() => {
    if (mode === "focus" && focusQuestId) {
      return layoutFocusSubgraph(questIndex, focusQuestId, statusMaps, {
        scope: focusScope,
        includeDownstream,
      });
    }
    return layoutTraderTree(questIndex, activeTraderId, statusMaps);
  }, [mode, focusQuestId, activeTraderId, questIndex, statusMaps, focusScope, includeDownstream]);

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

  // Auto-fit when trader / mode / focus / scope / downstream changes
  const layoutFitKey = `${mode}|${activeTraderId}|${focusQuestId ?? ""}|${focusScope}|${includeDownstream ? 1 : 0}`;
  useLayoutEffect(() => {
    const raf = window.requestAnimationFrame(() => {
      fitToViewport();
    });
    return () => window.cancelAnimationFrame(raf);
  }, [layoutFitKey, fitToViewport]);

  // Keyboard shortcuts: +, -, F, C, Esc
  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (selectedDrawerQuestId) return;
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
  }, [selectedDrawerQuestId, mode, fitToViewport, centerOnActive, zoomAroundCenter]);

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

  const focusQuest = focusQuestId ? questIndex.questById.get(focusQuestId) ?? null : null;
  const collectorAvailable = questIndex.questById.has(questIndex.collectorQuestId);
  const lkAvailable = Boolean(questIndex.lightkeeperUnlockQuestId);

  const renderNodeCard = (node: DagNodeLayout) => {
    const status = node.status;
    const isComplete = status === QuestStatus.Success;
    const isActive = isQuestActiveStatus(status);
    const isAvailable = isQuestAvailableStatus(status);
    const isKappa = questIndex.kappaRequiredIds.has(node.questId);
    const progress = getObjectiveProgressSummary(
      node.quest,
      statusMaps,
      questIndex.flattenedObjectivesByQuestId.get(node.questId)
    );

    const dimmedByToggle = dimCompleted && isComplete && !node.isFocusTarget;
    const dimmedByHover = highlightedIds !== null && !highlightedIds.has(node.questId);
    const isDimmed = dimmedByToggle || dimmedByHover;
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
        class={`nqt-dag-node ${statusClass} ${node.isFocusTarget ? "is-focus-target" : ""} ${isSelected ? "is-selected" : ""} ${isDimmed ? "is-dimmed" : ""}`}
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
        <div class="nqt-dag-node-head">
          <span class="nqt-dag-node-title" title={node.title}>
            {node.title}
          </span>
          <QuestStatusBadge status={status} compact />
        </div>

        <div class="nqt-dag-node-meta">
          {mode === "focus" && (
            <span class="nqt-dag-trader-pill" style={{ color: node.traderColor }}>
              {node.traderName}
            </span>
          )}
          {node.quest.minLevel !== null && (
            <span class="nqt-mono nqt-text-muted">Lv {node.quest.minLevel}+</span>
          )}
          {isKappa && <span class="nqt-mini-tag is-kappa">K</span>}
          {node.quest.isModded && <span class="nqt-mini-tag is-mod">MOD</span>}
          {progress.total > 0 && (
            <span class="nqt-dag-obj-count nqt-mono">
              {progress.completed}/{progress.total}
            </span>
          )}
        </div>

        {progress.total > 0 && (
          <div class="nqt-dag-progress-bar">
            <div
              class={`nqt-dag-progress-fill ${isComplete ? "is-complete" : ""}`}
              style={{ width: `${progress.percent}%` }}
            />
          </div>
        )}

        {node.incomingCrossTraders.mode !== "none" && (
          <div class="nqt-portal-row">
            {node.incomingCrossTraders.mode === "chips" ? (
              node.incomingCrossTraders.chips.map((chip) => (
                <button
                  key={`in-${chip.questId}`}
                  type="button"
                  class="nqt-portal-chip"
                  style={{ borderColor: chip.traderColor }}
                  title={`Prerequisite from ${chip.traderName}: ${chip.title} (Click to jump, Shift+Click to Focus Path)`}
                  onClick={(e) => handlePortalChipClick(e, chip)}
                >
                  <span style={{ color: chip.traderColor }}>← {chip.traderName}:</span>{" "}
                  <span class="nqt-portal-title">{chip.title}</span>
                </button>
              ))
            ) : (
              node.incomingCrossTraders.hub && (
                <button
                  type="button"
                  class="nqt-portal-hub"
                  title="Focus full cross-trader dependency path"
                  onClick={(e) => {
                    e.stopPropagation();
                    appStore.focusQuestPath(node.questId);
                  }}
                >
                  ← {node.incomingCrossTraders.hub.label} · Focus
                </button>
              )
            )}
          </div>
        )}

        {node.outgoingCrossTraders.mode !== "none" && (
          <div class="nqt-portal-row">
            {node.outgoingCrossTraders.mode === "chips" ? (
              node.outgoingCrossTraders.chips.map((chip) => (
                <button
                  key={`out-${chip.questId}`}
                  type="button"
                  class="nqt-portal-chip"
                  style={{ borderColor: chip.traderColor }}
                  title={`Unlocks ${chip.traderName}: ${chip.title} (Click to jump)`}
                  onClick={(e) => handlePortalChipClick(e, chip)}
                >
                  <span style={{ color: chip.traderColor }}>→ {chip.traderName}:</span>{" "}
                  <span class="nqt-portal-title">{chip.title}</span>
                </button>
              ))
            ) : (
              node.outgoingCrossTraders.hub && (
                <button
                  type="button"
                  class="nqt-portal-hub"
                  title="Focus downstream path"
                  onClick={(e) => {
                    e.stopPropagation();
                    setIncludeDownstream(true);
                    appStore.focusQuestPath(node.questId);
                  }}
                >
                  → {node.outgoingCrossTraders.hub.label} · Focus
                </button>
              )
            )}
          </div>
        )}
      </div>
    );
  };

  return (
    <div class="nqt-tree-view">
      {/* Trader Bar */}
      <div class="nqt-trader-bar" role="tablist" aria-label="Trader Quest Trees">
        {questIndex.traders.map((trader) => {
          const stats = traderStats.get(trader.traderId) ?? { total: 0, complete: 0, active: 0 };
          const color = questIndex.traderColorById.get(trader.traderId) ?? "#64748b";
          const isSelected = mode === "trader" && trader.traderId === activeTraderId;

          return (
            <button
              key={trader.traderId}
              type="button"
              role="tab"
              aria-selected={isSelected}
              class={`nqt-trader-pill ${isSelected ? "is-active" : ""}`}
              style={{ "--trader-color": color } as JSX.CSSProperties}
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
              />
              <span class="nqt-trader-pill-name">{trader.name}</span>
              <span class="nqt-trader-pill-counts nqt-mono">
                {stats.active > 0 && (
                  <span class="nqt-count-active" title="Active quests">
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
      <div class="nqt-tree-toolbar">
        <div class="nqt-toolbar-group">
          <div class="nqt-segmented" role="group" aria-label="Tree layout mode">
            <button
              type="button"
              class={`nqt-seg-btn ${mode === "trader" ? "is-active" : ""}`}
              onClick={() => appStore.navigate({ focus: null })}
            >
              Trader Tree
            </button>
            <button
              type="button"
              class={`nqt-seg-btn ${mode === "focus" ? "is-active" : ""}`}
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
              Focus Path
            </button>
          </div>

          {lkAvailable && (
            <button
              type="button"
              class={`nqt-btn nqt-btn-xs ${focusQuestId === questIndex.lightkeeperUnlockQuestId ? "is-highlight" : ""}`}
              onClick={() =>
                appStore.focusQuestPath(questIndex.lightkeeperUnlockQuestId!)
              }
              title="Focus cross-trader path to unlock Lightkeeper"
            >
              Lightkeeper Unlock
            </button>
          )}

          {collectorAvailable && (
            <button
              type="button"
              class={`nqt-btn nqt-btn-xs ${focusQuestId === questIndex.collectorQuestId ? "is-highlight" : ""}`}
              onClick={() => appStore.focusQuestPath(questIndex.collectorQuestId)}
              title="Focus dependency path to Kappa (Collector)"
            >
              Kappa (Collector)
            </button>
          )}

          <button
            type="button"
            class="nqt-btn nqt-btn-xs"
            onClick={onOpenSearch}
            title="Pick a quest to view or focus"
          >
            <IconSearch size={13} />
            <span>Pick Quest</span>
          </button>
        </div>

        {mode === "focus" && focusQuest && (
          <div class="nqt-toolbar-group">
            <span class="nqt-focus-badge">
              <IconCrosshair size={13} />
              <strong>{getQuestDisplayTitle(focusQuest)}</strong>
            </span>
            <div class="nqt-segmented" role="group" aria-label="Focus subgraph scope">
              <button
                type="button"
                class={`nqt-seg-btn ${focusScope === "remaining" ? "is-active" : ""}`}
                onClick={() => setFocusScope("remaining")}
              >
                Remaining
              </button>
              <button
                type="button"
                class={`nqt-seg-btn ${focusScope === "all" ? "is-active" : ""}`}
                onClick={() => setFocusScope("all")}
              >
                All ({layout.totalAncestorCount + 1})
              </button>
            </div>
            <label class="nqt-toggle-chip">
              <input
                type="checkbox"
                checked={includeDownstream}
                onChange={(e) => setIncludeDownstream(e.currentTarget.checked)}
              />
              <span>Downstream</span>
            </label>
          </div>
        )}

        <div class="nqt-toolbar-group nqt-toolbar-right">
          <label class="nqt-toggle-chip">
            <input
              type="checkbox"
              checked={dimCompleted}
              onChange={(e) => setDimCompleted(e.currentTarget.checked)}
            />
            <span>Dim Completed</span>
          </label>
          <button
            type="button"
            class="nqt-btn nqt-btn-xs"
            onClick={fitToViewport}
            title="Fit graph to screen (F)"
          >
            Fit
          </button>
          <button
            type="button"
            class="nqt-btn nqt-btn-xs"
            onClick={resetZoom100}
            title="Reset zoom to 100%"
          >
            100%
          </button>
          <button
            type="button"
            class="nqt-btn nqt-btn-xs"
            onClick={centerOnActive}
            title="Center on active quests (C)"
          >
            Center Active
          </button>
          <button
            type="button"
            class="nqt-btn nqt-btn-xs"
            onClick={() => zoomAroundCenter(1 / 1.18)}
            title="Zoom out (-)"
            aria-label="Zoom out"
          >
            −
          </button>
          <span class="nqt-mono nqt-zoom-readout">{Math.round(transform.k * 100)}%</span>
          <button
            type="button"
            class="nqt-btn nqt-btn-xs"
            onClick={() => zoomAroundCenter(1.18)}
            title="Zoom in (+)"
            aria-label="Zoom in"
          >
            +
          </button>
        </div>
      </div>

      {layout.notice && (
        <div class="nqt-tree-notice">
          <span>{layout.notice}</span>
          {focusScope === "all" && (
            <button
              type="button"
              class="nqt-btn nqt-btn-xs"
              onClick={() => setFocusScope("remaining")}
            >
              Switch to Remaining
            </button>
          )}
        </div>
      )}

      {/* Interactive Pan/Zoom Stage */}
      <div
        ref={viewportRef}
        class={`nqt-tree-viewport ${isPanning ? "is-panning" : ""}`}
        onWheel={handleWheel}
        onPointerDown={handlePointerDown}
        onPointerMove={handlePointerMove}
        onPointerUp={handlePointerUp}
        onPointerCancel={handlePointerUp}
      >
        {layout.nodes.length === 0 ? (
          <div class="nqt-empty-state">
            <strong>No quests in this view</strong>
            <p>
              {mode === "focus"
                ? "Try switching scope to All or selecting another focus quest."
                : "No quests matched the selected trader and visibility filters."}
            </p>
          </div>
        ) : (
          <div
            class="nqt-tree-stage"
            style={{
              width: `${layout.width}px`,
              height: `${layout.height}px`,
              transform: `translate3d(${transform.x}px, ${transform.y}px, 0) scale(${transform.k})`,
            }}
          >
            <svg
              class="nqt-tree-svg"
              width={layout.width}
              height={layout.height}
              viewBox={`0 0 ${layout.width} ${layout.height}`}
            >
              <defs>
                <marker
                  id="nqt-arrow-complete"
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
                  id="nqt-arrow-accept"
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
                  id="nqt-arrow-fail"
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
                  id="nqt-arrow-highlight"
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
                  ? "url(#nqt-arrow-highlight)"
                  : edge.styleKind === "accept"
                    ? "url(#nqt-arrow-accept)"
                    : edge.styleKind === "fail"
                      ? "url(#nqt-arrow-fail)"
                      : "url(#nqt-arrow-complete)";

                return (
                  <g
                    key={edge.id}
                    class={`nqt-edge-group is-${edge.styleKind} ${isEdgeHighlighted ? "is-highlighted" : ""} ${isDimmedEdge ? "is-dimmed" : ""}`}
                  >
                    <path
                      d={edge.pathD}
                      class="nqt-edge-path"
                      marker-end={markerId}
                    />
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
                  class="nqt-edge-timegate"
                  style={{
                    left: `${edge.labelPoint.x}px`,
                    top: `${edge.labelPoint.y}px`,
                  }}
                  title={`Available after ${edge.timegateLabel}`}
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
        <div class="nqt-tree-legend" aria-label="Edge legend">
          <span class="nqt-legend-item">
            <span class="nqt-legend-line is-complete" /> On Complete
          </span>
          <span class="nqt-legend-item">
            <span class="nqt-legend-line is-accept" /> On Accept
          </span>
          <span class="nqt-legend-item">
            <span class="nqt-legend-line is-fail" /> On Fail
          </span>
          <span class="nqt-legend-item">
            <IconClock size={11} /> Timegate
          </span>
        </div>
      </div>
    </div>
  );
}
