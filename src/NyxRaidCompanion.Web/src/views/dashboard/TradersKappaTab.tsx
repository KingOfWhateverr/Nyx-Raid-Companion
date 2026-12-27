import type { JSX } from "preact";
import { useMemo, useState } from "preact/hooks";
import { IconLock, IconPin } from "../../components/Icons";
import { PinTaskButton, TaskStatusBadge } from "../../components/StatusViews";
import { describeTraderAccess, TraderAvatar } from "../../components/TraderBadge";
import { FENCE_TRADER_ID } from "../../domain/eftIds";
import { lookupMapCI } from "../../domain/lookup";
import { computeKappaReadiness } from "../../domain/progressionIntel";
import {
  type BuiltTaskIndex,
  getTaskDisplayTitle,
  getTaskStatus,
  getTraderAccessState,
  isTaskActiveStatus,
  type LiveStatusMaps,
} from "../../domain/taskIndex";
import { type Translator, translateWithFallback as tr } from "../../i18n";
import { appStore, useAppStore } from "../../state/store";
import type {
  RaidBoardMetaTraderDto,
  TaskBranchDto,
  TaskStatusTraderInfoDto,
} from "../../types/api";
import { TaskStatus } from "../../types/api";
import { clampPercent, computeNextLoyaltyGap, formatTraderSalesCompact } from "./dashboardUtils";

export interface TradersKappaTabProps {
  taskIndex: BuiltTaskIndex;
  statusMaps: LiveStatusMaps;
  traderStatusById: Map<string, TaskStatusTraderInfoDto>;
  pinnedTaskIds?: ReadonlySet<string>;
  t: Translator;
}

export function TradersKappaTab({
  taskIndex,
  statusMaps,
  traderStatusById,
  pinnedTaskIds,
  t,
}: TradersKappaTabProps): JSX.Element {
  const state = useAppStore();
  const playerLevel = state.activeProfile?.level ?? 1;
  const [kappaFilter, setKappaFilter] = useState<"remaining" | "all">("remaining");

  const [selectedTraderFilter, setSelectedTraderFilter] = useState<string | null>(null);
  const [search, setSearch] = useState("");
  const [showLocked, setShowLocked] = useState<boolean | null>(null);
  const [showCollectorItems, setShowCollectorItems] = useState(false);
  const [collectorItemsMissingOnly, setCollectorItemsMissingOnly] = useState(false);
  const query = search.trim().toLowerCase();
  const pinnedItemTplsLower = useMemo(() => {
    const set = new Set<string>();
    for (const tpl of state.pinnedItemTpls) {
      const norm = tpl.trim().toLowerCase();
      if (norm) set.add(norm);
    }
    return set;
  }, [state.pinnedItemTpls]);
  const traderMetaById = useMemo(() => {
    const map = new Map<string, RaidBoardMetaTraderDto>();
    for (const metaTrader of taskIndex.traders) {
      map.set(metaTrader.traderId, metaTrader);
    }
    for (const metaTrader of state.meta?.traders ?? []) {
      map.set(metaTrader.traderId, metaTrader);
    }
    return map;
  }, [taskIndex.traders, state.meta?.traders]);

  const { byTrader, tasksByTraderId, kappaTotal } = useMemo(() => {
    const map = new Map<string, { total: number; complete: number; active: number }>();
    const qMap = new Map<string, TaskBranchDto[]>();
    for (const tr of taskIndex.traders) {
      map.set(tr.traderId, { total: 0, complete: 0, active: 0 });
      qMap.set(tr.traderId, []);
    }
    let kappaCount = 0;

    for (const q of taskIndex.allTasks) {
      const status = getTaskStatus(q.taskId, statusMaps);
      const isDone = status === TaskStatus.Success;
      if (taskIndex.kappaRequiredIds.has(q.taskId)) {
        kappaCount++;
      }

      const tb = lookupMapCI(map, q.traderId);
      if (tb) {
        tb.total++;
        if (isDone) tb.complete++;
        else if (isTaskActiveStatus(status)) tb.active++;
      }
      lookupMapCI(qMap, q.traderId)?.push(q);
    }

    return { byTrader: map, tasksByTraderId: qMap, kappaTotal: kappaCount };
  }, [taskIndex, statusMaps]);

  const kappaReadiness = useMemo(
    () =>
      computeKappaReadiness(
        taskIndex,
        statusMaps,
        traderStatusById,
        playerLevel,
        state.inventoryStacks
      ),
    [taskIndex, statusMaps, traderStatusById, playerLevel, state.inventoryStacks]
  );

  const kappaRemainingIds = kappaReadiness.remainingTaskIds;
  const fenceCollectorStandingReq = useMemo(() => {
    const match = kappaReadiness.traderRequirements.find(
      (req) => req.traderId.toLowerCase() === FENCE_TRADER_ID && req.kind === "standing"
    );
    if (match) return match.requiredValue;
    return kappaReadiness.isModernCollector ? 3.0 : null;
  }, [kappaReadiness.traderRequirements, kappaReadiness.isModernCollector]);
  const showCollectorRequirementsCard =
    kappaReadiness.isModernCollector || kappaReadiness.levelRequired !== null;
  const effectiveShowLocked = showLocked ?? (kappaReadiness.isModernCollector || kappaTotal <= 25);
  const collectorItemEntries = kappaReadiness.collectorItems.entries ?? [];
  const visibleCollectorItems = useMemo(
    () =>
      collectorItemsMissingOnly
        ? collectorItemEntries.filter((entry) => !entry.isComplete && !entry.isReady)
        : collectorItemEntries,
    [collectorItemEntries, collectorItemsMissingOnly]
  );

  const collectorTasks = useMemo(
    () =>
      taskIndex.allTasks.filter(
        (q) =>
          taskIndex.kappaRequiredIds.has(q.taskId) &&
          (kappaFilter === "all" || kappaRemainingIds.has(q.taskId)) &&
          (!selectedTraderFilter || q.traderId === selectedTraderFilter) &&
          (!query || getTaskDisplayTitle(q).toLowerCase().includes(query))
      ),
    [taskIndex, kappaFilter, kappaRemainingIds, selectedTraderFilter, query]
  );

  const { playableKappaTasks, lockedKappaTasks, completed } = useMemo(() => {
    const completed: TaskBranchDto[] = [];
    const playable: TaskBranchDto[] = [];
    const locked: TaskBranchDto[] = [];
    for (const q of collectorTasks) {
      const status = getTaskStatus(q.taskId, statusMaps);
      if (!kappaRemainingIds.has(q.taskId)) completed.push(q);
      else if (isTaskActiveStatus(status) || status === TaskStatus.AvailableForStart) {
        playable.push(q);
      } else {
        locked.push(q);
      }
    }
    playable.sort((a, b) => {
      const statusA = getTaskStatus(a.taskId, statusMaps);
      const statusB = getTaskStatus(b.taskId, statusMaps);
      const actA = isTaskActiveStatus(statusA) ? 0 : 1;
      const actB = isTaskActiveStatus(statusB) ? 0 : 1;
      if (actA !== actB) return actA - actB;
      return (a.minLevel ?? 999) - (b.minLevel ?? 999);
    });
    locked.sort((a, b) => (a.minLevel ?? 999) - (b.minLevel ?? 999));
    return { playableKappaTasks: playable, lockedKappaTasks: locked, completed };
  }, [collectorTasks, kappaRemainingIds, statusMaps]);

  const renderKappaCard = (task: TaskBranchDto, isPlayable: boolean) => {
    const trader = lookupMapCI(taskIndex.traderById, task.traderId);
    const color = lookupMapCI(taskIndex.traderColorById, task.traderId) ?? "#64748b";
    const status = getTaskStatus(task.taskId, statusMaps);
    const isPinned = Boolean(pinnedTaskIds?.has(task.taskId));
    return (
      <div
        key={task.taskId}
        role="button"
        tabIndex={0}
        class={`nrc-kappa-card ${isPlayable ? "is-playable" : ""}`}
        style={{ borderLeftColor: color }}
        onClick={() => appStore.openTaskDrawer(task.taskId)}
        onKeyDown={(e) => {
          if (e.target !== e.currentTarget) return;
          if (e.key === "Enter" || e.key === " ") {
            e.preventDefault();
            appStore.openTaskDrawer(task.taskId);
          }
        }}
      >
        <div class="nrc-task-row-top">
          <span class="nrc-task-row-title">{getTaskDisplayTitle(task)}</span>
          <div class="nrc-tag-row">
            {isPlayable && (
              <button
                type="button"
                class="nrc-btn-ghost-xs"
                title={t("search.focusPathTitle")}
                onClick={(e) => {
                  e.stopPropagation();
                  appStore.focusTaskPath(task.taskId);
                }}
              >
                {t("detail.focusPath")}
              </button>
            )}
            <PinTaskButton taskId={task.taskId} pinned={isPinned} compact />
            <TaskStatusBadge status={status} compact />
          </div>
        </div>
        <div class="nrc-task-row-meta">
          <span style={{ color }}>{trader?.name ?? task.traderId}</span>
          {task.minLevel !== null && (
            <span class="nrc-mono nrc-text-muted">
              {t("common.levelPlus", { level: task.minLevel })}
            </span>
          )}
          {isPlayable && !isTaskActiveStatus(status) && (
            <span class="nrc-tag nrc-tag-synergy">{t("dashboard.kappaPlayableBadge")}</span>
          )}
        </div>
      </div>
    );
  };

  return (
    <div class="nrc-overview-tab">
      {/* Per-Trader Progress Grid */}
      <section class="nrc-section-block">
        <div class="nrc-section-bar">
          <h3 class="nrc-section-heading">{t("dashboard.traderProgress")}</h3>
          <span class="nrc-text-xs nrc-text-muted">
            {tr(t, "kappa.clickTraderHint", "Click a trader to filter")}
          </span>
        </div>
        <div class="nrc-trader-progress-grid">
          {taskIndex.traders.map((trader) => {
            const color = lookupMapCI(taskIndex.traderColorById, trader.traderId) ?? "#64748b";
            const stats = lookupMapCI(byTrader, trader.traderId) ?? {
              total: 0,
              complete: 0,
              active: 0,
            };
            const pct = clampPercent(stats.complete, stats.total);
            const info = lookupMapCI(traderStatusById, trader.traderId);
            const traderMeta = lookupMapCI(traderMetaById, trader.traderId) ?? trader;
            const access = getTraderAccessState(
              trader.traderId,
              lookupMapCI(tasksByTraderId, trader.traderId) ?? [],
              taskIndex,
              statusMaps,
              traderStatusById,
              playerLevel,
              state.storyIndex
            );
            const accessDisplay = describeTraderAccess(trader.traderId, access, taskIndex, t);
            const loyaltyGap = !accessDisplay.isHardLocked
              ? computeNextLoyaltyGap(info, traderMeta.loyaltyThresholds, playerLevel)
              : null;
            const selected = selectedTraderFilter === trader.traderId;
            const salesCurrencyKey = traderMeta.slug || trader.traderId;

            return (
              <button
                key={trader.traderId}
                type="button"
                class={`nrc-trader-prog-card ${selected ? "is-active" : ""} ${accessDisplay.isHardLocked ? "is-locked" : accessDisplay.isTasksLocked ? "is-tasks-locked" : ""}`}
                aria-pressed={selected}
                onClick={() => setSelectedTraderFilter(selected ? null : trader.traderId)}
              >
                <div class="nrc-trader-prog-head">
                  <TraderAvatar
                    traderId={trader.traderId}
                    name={trader.name}
                    avatarUrl={trader.avatarUrl}
                    color={color}
                    size={36}
                    locked={accessDisplay.isHardLocked}
                  />
                  <div class="nrc-trader-prog-title">
                    <strong>{trader.name}</strong>
                    <div class="nrc-mono nrc-text-xs nrc-text-muted nrc-trader-prog-sub">
                      {accessDisplay.isHardLocked ? (
                        <span class="nrc-ll-badge is-locked">
                          <IconLock size={10} /> {accessDisplay.badgeText}
                        </span>
                      ) : (
                        <>
                          <span title={t("tooltip.llAbbr")}>
                            {info
                              ? `${info.loyaltyLevel >= 4 ? t("dashboard.llMax") : `LL${info.loyaltyLevel}`} · ${t("dashboard.traderRep", { rep: info.standing.toFixed(2) })}`
                              : t("dashboard.traderStatusFallback")}
                          </span>
                          {accessDisplay.isTasksLocked && (
                            <span class="nrc-tasks-locked-pill is-tasks-locked">
                              {accessDisplay.badgeText}
                            </span>
                          )}
                        </>
                      )}
                    </div>
                  </div>
                  <span class="nrc-mono nrc-trader-prog-pct">{pct}%</span>
                </div>
                <div class="nrc-progress-track">
                  <div
                    class="nrc-progress-fill"
                    style={{ width: `${pct}%`, backgroundColor: color }}
                  />
                </div>
                {trader.traderId.trim().toLowerCase() === FENCE_TRADER_ID
                  ? fenceCollectorStandingReq !== null && (
                      <div class="nrc-trader-ll-gap nrc-mono nrc-text-xs">
                        <span
                          class={
                            info && info.standing >= fenceCollectorStandingReq - 1e-6
                              ? "nrc-ok-text"
                              : "nrc-gold-text"
                          }
                        >
                          {t("dashboard.collectorFenceNote", {
                            required: fenceCollectorStandingReq.toFixed(2),
                            max: "6.00",
                          })}
                        </span>
                      </div>
                    )
                  : loyaltyGap &&
                    info && (
                      <div
                        class="nrc-trader-ll-gap nrc-mono nrc-text-xs"
                        title={
                          loyaltyGap.isMaxLevel
                            ? t("dashboard.llMax")
                            : t("dashboard.nextLoyaltyTooltip", {
                                level: loyaltyGap.nextLoyaltyLevel,
                                reqLevel: loyaltyGap.requiredLevel,
                                curLevel: playerLevel,
                                reqSales: formatTraderSalesCompact(
                                  loyaltyGap.requiredSalesSum,
                                  salesCurrencyKey
                                ),
                                curSales: formatTraderSalesCompact(info.salesSum, salesCurrencyKey),
                                reqRep: loyaltyGap.requiredStanding.toFixed(2),
                                curRep: info.standing.toFixed(2),
                              })
                        }
                      >
                        {loyaltyGap.isMaxLevel ? (
                          <span class="nrc-ok-text">{t("dashboard.nextLoyaltyMax")}</span>
                        ) : (
                          <>
                            <span class="nrc-text-muted">
                              {t("dashboard.nextLoyaltyLine", {
                                level: loyaltyGap.nextLoyaltyLevel,
                              })}
                            </span>{" "}
                            <span class={loyaltyGap.levelMet ? "nrc-ok-text" : "nrc-gold-text"}>
                              {t("dashboard.nextLoyaltyLv", { level: loyaltyGap.requiredLevel })}
                            </span>
                            {loyaltyGap.requiredSalesSum > 0 && (
                              <>
                                {" · "}
                                <span class={loyaltyGap.salesMet ? "nrc-ok-text" : "nrc-gold-text"}>
                                  {formatTraderSalesCompact(
                                    loyaltyGap.requiredSalesSum,
                                    salesCurrencyKey
                                  )}
                                </span>
                              </>
                            )}
                            {" · "}
                            <span class={loyaltyGap.standingMet ? "nrc-ok-text" : "nrc-gold-text"}>
                              {t("dashboard.nextLoyaltyRep", {
                                rep: loyaltyGap.requiredStanding.toFixed(2),
                              })}
                            </span>
                          </>
                        )}
                      </div>
                    )}
                <div class="nrc-trader-prog-foot nrc-mono">
                  <span>
                    {t("dashboard.completedRatio", {
                      complete: stats.complete,
                      total: stats.total,
                    })}
                  </span>
                  {accessDisplay.isHardLocked ? (
                    <span class="nrc-text-muted">{accessDisplay.detailText}</span>
                  ) : accessDisplay.isTasksLocked ? (
                    <span class="nrc-tasks-locked-foot">{accessDisplay.detailText}</span>
                  ) : stats.active > 0 ? (
                    <span class="nrc-count-active">
                      {t("traders.activeCount", { count: stats.active })}
                    </span>
                  ) : null}
                </div>
              </button>
            );
          })}
        </div>
      </section>

      {/* Collector Requirements Checklist (EFT 1.0+ non-task requirements) */}
      {showCollectorRequirementsCard && (
        <section class="nrc-forecast-card nrc-collector-reqs-card">
          <div class="nrc-forecast-head">
            <h3 class="nrc-section-heading">{t("dashboard.collectorRequirementsTitle")}</h3>
            <div class="nrc-tag-row">
              {taskIndex.taskById.has(kappaReadiness.collectorTaskId) && (
                <button
                  type="button"
                  class="nrc-btn nrc-btn-xs"
                  onClick={() => appStore.openTaskDrawer(kappaReadiness.collectorTaskId)}
                >
                  {t("tree.presetKappa")}
                </button>
              )}
              <span class="nrc-mono nrc-text-sm">
                {kappaReadiness.totalCriteriaMet} / {kappaReadiness.totalCriteria}{" "}
                <span class="nrc-text-muted">({kappaReadiness.progressPercent}%)</span>
              </span>
            </div>
          </div>
          <div class="nrc-progress-track is-thin">
            <div
              class={`nrc-progress-fill ${kappaReadiness.progressPercent === 100 ? "is-complete" : "is-gold"}`}
              style={{ width: `${kappaReadiness.progressPercent}%` }}
            />
          </div>
          <div class="nrc-tag-row nrc-collector-reqs-chips">
            {kappaReadiness.levelRequired !== null && (
              <span
                class={`nrc-tag nrc-mono ${kappaReadiness.levelMet ? "nrc-tag-synergy" : "nrc-tag-delay"}`}
              >
                {kappaReadiness.levelMet ? "✓ " : "○ "}
                {kappaReadiness.levelMet
                  ? t("dashboard.collectorLevelMet", {
                      required: kappaReadiness.levelRequired,
                    })
                  : t("dashboard.collectorLevelReq", {
                      current: kappaReadiness.playerLevel,
                      required: kappaReadiness.levelRequired,
                    })}
              </span>
            )}
            {kappaReadiness.traderRequirements.map((req) => (
              <span
                key={`${req.traderId}-${req.kind}`}
                class={`nrc-tag nrc-mono ${req.isMet ? "nrc-tag-synergy" : "nrc-tag-delay"}`}
              >
                {req.isMet ? "✓ " : "○ "}
                {req.kind === "loyalty"
                  ? req.isMet
                    ? t("dashboard.collectorTraderLlMet", {
                        trader: req.traderName,
                        required: req.requiredValue,
                      })
                    : t("dashboard.collectorTraderLlReq", {
                        trader: req.traderName,
                        current: req.currentValue,
                        required: req.requiredValue,
                      })
                  : t("dashboard.collectorTraderRepReq", {
                      trader: req.traderName,
                      current: req.currentValue.toFixed(2),
                      required: req.requiredValue.toFixed(2),
                    })}
              </span>
            ))}
            {kappaReadiness.collectorItems.total > 0 &&
              (collectorItemEntries.length > 0 ? (
                <button
                  type="button"
                  class={`nrc-tag nrc-mono nrc-collector-items-toggle ${
                    kappaReadiness.collectorItems.readyOrCompleted >=
                    kappaReadiness.collectorItems.total
                      ? "nrc-tag-synergy"
                      : "nrc-tag-kappa"
                  }`}
                  aria-expanded={showCollectorItems}
                  onClick={() => setShowCollectorItems((prev) => !prev)}
                >
                  {showCollectorItems ? "▾ " : "▸ "}
                  {t("dashboard.collectorItemsCount", {
                    ready: kappaReadiness.collectorItems.readyOrCompleted,
                    total: kappaReadiness.collectorItems.total,
                  })}
                </button>
              ) : (
                <span
                  class={`nrc-tag nrc-mono ${
                    kappaReadiness.collectorItems.readyOrCompleted >=
                    kappaReadiness.collectorItems.total
                      ? "nrc-tag-synergy"
                      : "nrc-tag-kappa"
                  }`}
                >
                  {t("dashboard.collectorItemsCount", {
                    ready: kappaReadiness.collectorItems.readyOrCompleted,
                    total: kappaReadiness.collectorItems.total,
                  })}
                </span>
              ))}
          </div>
          {showCollectorItems && collectorItemEntries.length > 0 && (
            <div class="nrc-collector-items-panel">
              <div class="nrc-collector-items-bar">
                <span class="nrc-text-xs nrc-text-muted nrc-mono">
                  {kappaReadiness.collectorItems.readyOrCompleted} /{" "}
                  {kappaReadiness.collectorItems.total} FIR
                </span>
                {kappaReadiness.collectorItems.readyOrCompleted > 0 &&
                  kappaReadiness.collectorItems.readyOrCompleted <
                    kappaReadiness.collectorItems.total && (
                    <label class="nrc-toggle-chip">
                      <input
                        type="checkbox"
                        checked={collectorItemsMissingOnly}
                        onChange={(e) => setCollectorItemsMissingOnly(e.currentTarget.checked)}
                      />
                      <span>{t("dashboard.remaining")}</span>
                    </label>
                  )}
              </div>
              <div class="nrc-collector-items-grid">
                {visibleCollectorItems.map((entry) => {
                  const isPinned =
                    entry.tpl.length > 0 && pinnedItemTplsLower.has(entry.tpl.toLowerCase());
                  const statusText = entry.isComplete
                    ? t("status.completed")
                    : entry.isReady
                      ? "FIR"
                      : `${entry.handedIn + entry.ownedFir}/${entry.required}`;
                  return (
                    <div
                      key={entry.objectiveId}
                      class={`nrc-collector-item-row ${entry.isComplete || entry.isReady ? "is-ready" : "is-missing"}`}
                    >
                      <span class="nrc-collector-item-check" aria-hidden="true">
                        {entry.isComplete || entry.isReady ? "✓" : "○"}
                      </span>
                      <span class="nrc-collector-item-name" title={entry.label}>
                        {entry.label}
                      </span>
                      <span class="nrc-mono nrc-text-xs nrc-collector-item-status">
                        {statusText}
                      </span>
                      {entry.tpl && !entry.isComplete && (
                        <button
                          type="button"
                          class={`nrc-pin-btn is-compact ${isPinned ? "is-pinned" : ""}`}
                          aria-pressed={isPinned}
                          aria-label={
                            isPinned
                              ? tr(t, "pin.unpinItemTitle", "Unpin item")
                              : tr(t, "pin.pinItemTitle", "Pin item to watchlist")
                          }
                          title={
                            isPinned
                              ? tr(t, "pin.unpinItemTitle", "Unpin item")
                              : tr(t, "pin.pinItemTitle", "Pin item to watchlist")
                          }
                          onClick={() => appStore.togglePinnedItem(entry.tpl)}
                        >
                          <IconPin size={11} filled={isPinned} />
                        </button>
                      )}
                    </div>
                  );
                })}
              </div>
            </div>
          )}
        </section>
      )}

      {/* Collector Checklist */}
      <section class="nrc-section-block">
        <div class="nrc-section-bar">
          <h3>
            {kappaFilter === "remaining"
              ? t("dashboard.kappaRequiredQuestsRemaining", { count: collectorTasks.length })
              : t("dashboard.kappaRequiredQuests", { count: collectorTasks.length })}
          </h3>
          <div class="nrc-kappa-section-controls">
            <input
              type="search"
              class="nrc-input nrc-kappa-search-input"
              aria-label={tr(t, "kappa.searchTasks", "Search Kappa tasks")}
              placeholder={tr(t, "kappa.searchTasks", "Search Kappa tasks")}
              value={search}
              onInput={(e) => setSearch(e.currentTarget.value)}
            />
            {selectedTraderFilter && (
              <button
                type="button"
                class="nrc-link-chip"
                onClick={() => setSelectedTraderFilter(null)}
              >
                {tr(t, "kappa.showingTrader", "Showing: {trader} ×", {
                  trader:
                    lookupMapCI(taskIndex.traderById, selectedTraderFilter)?.name ??
                    selectedTraderFilter,
                })}
              </button>
            )}
            <div class="nrc-segmented" role="group" aria-label={t("dashboard.kappaChain")}>
              <button
                type="button"
                class={`nrc-seg-btn ${kappaFilter === "remaining" ? "is-active" : ""}`}
                aria-pressed={kappaFilter === "remaining"}
                onClick={() => setKappaFilter("remaining")}
              >
                {t("dashboard.remaining")}
              </button>
              <button
                type="button"
                class={`nrc-seg-btn ${kappaFilter === "all" ? "is-active" : ""}`}
                aria-pressed={kappaFilter === "all"}
                onClick={() => setKappaFilter("all")}
              >
                {t("tree.allWithCount", { count: kappaTotal })}
              </button>
            </div>
          </div>
        </div>
        {collectorTasks.length === 0 ? (
          <div class="nrc-empty-state">
            <strong>
              {query || selectedTraderFilter
                ? tr(t, "kappa.noMatchingTasks", "No matching Kappa tasks")
                : t("dashboard.allKappaDone")}
            </strong>
          </div>
        ) : (
          <div class="nrc-kappa-groups">
            {playableKappaTasks.length > 0 && (
              <div class="nrc-kappa-group">
                <h4 class="nrc-kappa-group-head">
                  {t("dashboard.kappaPlayableNow", { count: playableKappaTasks.length })}
                </h4>
                <div class="nrc-kappa-grid">
                  {playableKappaTasks.map((task) => renderKappaCard(task, true))}
                </div>
              </div>
            )}
            {lockedKappaTasks.length > 0 && (
              <div class="nrc-kappa-group">
                <button
                  type="button"
                  class="nrc-btn nrc-kappa-group-head nrc-kappa-locked-toggle"
                  aria-expanded={effectiveShowLocked}
                  onClick={() => setShowLocked(!effectiveShowLocked)}
                >
                  {effectiveShowLocked
                    ? tr(t, "kappa.hideLocked", "Hide Locked / Upcoming")
                    : tr(t, "kappa.showLocked", "Show Locked Tasks")}{" "}
                  ({lockedKappaTasks.length})
                </button>
                {effectiveShowLocked && (
                  <div class="nrc-kappa-grid">
                    {lockedKappaTasks.map((task) => renderKappaCard(task, false))}
                  </div>
                )}
              </div>
            )}
            {completed.length > 0 && (
              <div class="nrc-kappa-group">
                <h4 class="nrc-kappa-group-head">
                  {tr(t, "kappa.completedCount", "Completed ({count})", {
                    count: completed.length,
                  })}
                </h4>
                <div class="nrc-kappa-grid">
                  {completed.map((task) => renderKappaCard(task, false))}
                </div>
              </div>
            )}
          </div>
        )}
      </section>
    </div>
  );
}
