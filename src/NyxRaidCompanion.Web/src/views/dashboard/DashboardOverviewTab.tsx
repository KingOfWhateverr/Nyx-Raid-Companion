import type { JSX } from "preact";
import { useEffect, useMemo, useState } from "preact/hooks";
import { isCraftRecipePinned } from "../../components/CraftSuggestionsBadge";
import { GlobalPinnedLootPanel } from "../../components/GlobalPinnedLootPanel";
import { IconLock, IconPin } from "../../components/Icons";
import { formatTaskInventoryActionLabel } from "../../components/LiveAlertsBar";
import { RecapEventList } from "../../components/PostRaidRecapPopover";
import {
  ChoiceForkBadge,
  DerankRiskBadge,
  PinTaskButton,
  RepeatableCategoryBadge,
  TaskStatusBadge,
} from "../../components/StatusViews";
import { describeTraderAccess, TraderAvatar } from "../../components/TraderBadge";
import { buildDashboardCraftingAvailability, parseHideoutPinKey } from "../../domain/hideoutIntel";
import {
  analyzeTaskInventory,
  findHandInReadyObjectives,
  type PostRaidRecapEvent,
} from "../../domain/liveLoadout";
import {
  buildChoiceForkMap,
  buildXpMilestoneForecast,
  collectTaskDerankRisks,
  formatUnlockCountdown,
  getChoiceComparisonForTask,
} from "../../domain/progressionIntel";
import { rankRecommendedRaidMaps } from "../../domain/raidPrep";
import { evaluateRepeatableTasksTriage } from "../../domain/repeatableTriage";
import {
  type BuiltTaskIndex,
  formatRewardAmount,
  getTaskDisplayTitle,
  getTaskStatus,
  getTraderAccessState,
  isTaskActiveStatus,
  type LiveStatusMaps,
} from "../../domain/taskIndex";
import { formatNumber, type Translator } from "../../i18n";
import { formatRewardDisplay } from "../../i18n/labels";
import { useTranslation } from "../../i18n/useTranslation";
import { appStore, useAppStore } from "../../state/store";
import type {
  AchievementProgressResponseDto,
  HideoutAreaProgressDto,
  HideoutProgressResponseDto,
  PmcLoadoutSnapshotDto,
  RaidBoardMetaTraderDto,
  RepeatableTaskDto,
  RequiredItemInventoryStackDto,
  TaskBranchDto,
  TaskStatusProfileDto,
} from "../../types/api";
import { TaskStatus } from "../../types/api";
import {
  clampPercent,
  computeNextLoyaltyGap,
  formatCountdown,
  formatTraderSalesCompact,
} from "./dashboardUtils";

export interface DashboardOverviewTabProps {
  taskIndex: BuiltTaskIndex;
  statusMaps: LiveStatusMaps;
  pmcLevelCumulativeXp?: readonly number[] | null;
  activeProfile?: TaskStatusProfileDto | null;
  repeatableTasks?: readonly RepeatableTaskDto[];
  pinnedTaskIds?: ReadonlySet<string>;
  pinnedHideoutTargets?: ReadonlySet<string>;
  pinnedCraftIds?: ReadonlySet<string>;
  hideoutProgress?: HideoutProgressResponseDto | null;
  inventoryStacks?: readonly RequiredItemInventoryStackDto[];
  loadout?: PmcLoadoutSnapshotDto | null;
  recapEvents?: readonly PostRaidRecapEvent[];
  achievementsProgress?: AchievementProgressResponseDto | null;
  selectedMapId?: string | null;
  t: Translator;
}

export function DashboardOverviewTab({
  taskIndex,
  statusMaps,
  pmcLevelCumulativeXp,
  activeProfile,
  repeatableTasks,
  pinnedTaskIds,
  pinnedHideoutTargets,
  pinnedCraftIds,
  hideoutProgress,
  inventoryStacks,
  loadout,
  recapEvents,
  achievementsProgress,
  t,
}: DashboardOverviewTabProps): JSX.Element {
  const { locale } = useTranslation();
  const state = useAppStore();
  const effectivePinnedCraftIds = pinnedCraftIds ?? state.pinnedCraftIds;
  const effectiveRepeatables = repeatableTasks ?? state.repeatableTasks;
  const effectiveInventoryStacks = inventoryStacks ?? state.inventoryStacks;
  const effectivePinnedTaskIds = pinnedTaskIds ?? state.pinnedTaskIds;
  const effectiveProfile = activeProfile ?? state.activeProfile;
  const playerLevel = effectiveProfile?.level ?? 1;
  const activeCraftsRaw = hideoutProgress?.activeCrafts ?? [];
  const hasRunningCraftTimer = useMemo(
    () =>
      activeCraftsRaw.some(
        (c) => !c.isReadyToCollect && Boolean(c.completeTimeUnix && c.completeTimeUnix > 0)
      ),
    [activeCraftsRaw]
  );
  const hasRepeatableExpiryTimer = useMemo(
    () => effectiveRepeatables.some((rq) => Boolean(rq.endTimeUnix && rq.endTimeUnix > 0)),
    [effectiveRepeatables]
  );
  const [nowUnix, setNowUnix] = useState(() => Math.floor(Date.now() / 1000));

  useEffect(() => {
    setNowUnix(Math.floor(Date.now() / 1000));
    if (!hasRunningCraftTimer && !hasRepeatableExpiryTimer) return;
    const intervalMs = hasRunningCraftTimer ? 1000 : 30000;
    const timer = window.setInterval(() => {
      setNowUnix(Math.floor(Date.now() / 1000));
    }, intervalMs);
    return () => window.clearInterval(timer);
  }, [hasRunningCraftTimer, hasRepeatableExpiryTimer]);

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

  const { traderStatsById, tasksByTraderId } = useMemo(() => {
    const map = new Map<string, { total: number; complete: number; active: number }>();
    const qMap = new Map<string, TaskBranchDto[]>();
    for (const tr of taskIndex.traders) {
      map.set(tr.traderId, { total: 0, complete: 0, active: 0 });
      qMap.set(tr.traderId, []);
    }
    for (const q of taskIndex.allTasks) {
      const status = getTaskStatus(q.taskId, statusMaps);
      const tb = map.get(q.traderId);
      if (tb) {
        tb.total++;
        if (status === TaskStatus.Success) tb.complete++;
        else if (isTaskActiveStatus(status)) tb.active++;
      }
      qMap.get(q.traderId)?.push(q);
    }
    return { traderStatsById: map, tasksByTraderId: qMap };
  }, [taskIndex, statusMaps]);

  const summary = useMemo(() => {
    let total = 0;
    let complete = 0;
    let active = 0;
    let available = 0;
    let kappaTotal = 0;
    let kappaComplete = 0;

    for (const q of taskIndex.allTasks) {
      total++;
      const status = getTaskStatus(q.taskId, statusMaps);
      const isDone = status === TaskStatus.Success;
      if (isDone) complete++;
      else if (isTaskActiveStatus(status)) active++;
      else if (status === TaskStatus.AvailableForStart || status === TaskStatus.AvailableAfter) {
        available++;
      }

      if (taskIndex.kappaRequiredIds.has(q.taskId)) {
        kappaTotal++;
        if (isDone) kappaComplete++;
      }
    }

    return {
      total,
      complete,
      active,
      available,
      overallPct: clampPercent(complete, total),
      kappaTotal,
      kappaComplete,
      kappaPct: clampPercent(kappaComplete, kappaTotal),
    };
  }, [taskIndex, statusMaps]);

  const achSummary = achievementsProgress?.summary ?? {
    total: 0,
    unlocked: 0,
    commonTotal: 0,
    commonUnlocked: 0,
    rareTotal: 0,
    rareUnlocked: 0,
    legendaryTotal: 0,
    legendaryUnlocked: 0,
  };
  const achPct = clampPercent(achSummary.unlocked, achSummary.total);

  const xpForecast = useMemo(
    () =>
      buildXpMilestoneForecast({
        level: activeProfile?.level ?? 1,
        experience: activeProfile?.experience ?? 0,
        pmcLevelCumulativeXp,
        taskIndex,
        statusMaps,
        repeatableTasks,
      }),
    [activeProfile, pmcLevelCumulativeXp, taskIndex, statusMaps, repeatableTasks]
  );

  const pinnedRecommendedMaps = useMemo(() => {
    if (!pinnedTaskIds || pinnedTaskIds.size === 0) return [];
    return rankRecommendedRaidMaps(taskIndex, statusMaps, {
      pinnedTaskIds,
      repeatableTasks,
      includeAvailable: false,
      pinnedOnly: true,
    })
      .filter(
        (m) =>
          m.pinnedTaskCount > 0 &&
          (m.score > 0 || m.activeTaskCount > 0 || m.availableTaskCount > 0)
      )
      .slice(0, 4);
  }, [taskIndex, statusMaps, pinnedTaskIds, repeatableTasks]);

  const recommendedMaps = useMemo(
    () =>
      rankRecommendedRaidMaps(taskIndex, statusMaps, {
        pinnedTaskIds,
        repeatableTasks,
        includeAvailable: false,
        pinnedOnly: false,
      })
        .filter((m) => m.score > 0 || m.activeTaskCount > 0 || m.availableTaskCount > 0)
        .slice(0, 4),
    [taskIndex, statusMaps, pinnedTaskIds, repeatableTasks]
  );

  const pinnedTasks = useMemo(() => {
    if (!pinnedTaskIds || pinnedTaskIds.size === 0) return [];
    const list: Array<{
      taskId: string;
      title: string;
      traderName: string;
      traderColor: string;
      status: TaskStatus;
    }> = [];
    for (const tid of pinnedTaskIds) {
      const q = taskIndex.taskById.get(tid);
      if (q) {
        list.push({
          taskId: q.taskId,
          title: getTaskDisplayTitle(q),
          traderName: taskIndex.traderById.get(q.traderId)?.name ?? q.traderId,
          traderColor: taskIndex.traderColorById.get(q.traderId) ?? "#64748b",
          status: getTaskStatus(q.taskId, statusMaps),
        });
      } else {
        const rq = repeatableTasks?.find((r) => r.taskId === tid);
        if (rq) {
          list.push({
            taskId: rq.taskId,
            title: rq.title,
            traderName: rq.traderName,
            traderColor: taskIndex.traderColorById.get(rq.traderId) ?? "#64748b",
            status: rq.status,
          });
        }
      }
    }
    return list;
  }, [pinnedTaskIds, taskIndex, statusMaps, repeatableTasks]);

  const pinnedHideoutEntries = useMemo(() => {
    if (!pinnedHideoutTargets || pinnedHideoutTargets.size === 0) return [];
    const areaByType = new Map<number, HideoutAreaProgressDto>();
    for (const area of hideoutProgress?.areas ?? []) {
      areaByType.set(area.type, area);
    }
    const list: Array<{
      key: string;
      areaType: number;
      level: number;
      label: string;
      canUpgradeNow: boolean;
      isBuilt: boolean;
    }> = [];
    for (const rawKey of pinnedHideoutTargets) {
      const parsed = parseHideoutPinKey(rawKey);
      if (!parsed) continue;
      const area = areaByType.get(parsed.areaType);
      const areaName = area?.name ?? `Station ${parsed.areaType}`;
      const isBuilt = Boolean(area && area.currentLevel >= parsed.level);
      const canUpgradeNow = Boolean(
        area && !isBuilt && parsed.level === area.currentLevel + 1 && area.canUpgradeNow
      );
      list.push({
        key: rawKey,
        areaType: parsed.areaType,
        level: parsed.level,
        label: `${areaName} ${t("hideout.craftLevelTag", { level: parsed.level })}`,
        canUpgradeNow,
        isBuilt,
      });
    }
    return list.sort((a, b) => a.label.localeCompare(b.label));
  }, [pinnedHideoutTargets, hideoutProgress, t]);

  const readyHideoutAreas = useMemo(
    () => (hideoutProgress?.areas ?? []).filter((a) => a.canUpgradeNow),
    [hideoutProgress]
  );

  const readyCrafts = useMemo(
    () => (hideoutProgress?.activeCrafts ?? []).filter((c) => c.isReadyToCollect),
    [hideoutProgress]
  );

  const craftingAvailability = useMemo(
    () =>
      buildDashboardCraftingAvailability({
        hideoutProgress: hideoutProgress ?? null,
        taskIndex,
        statusMaps,
        inventoryStacks: inventoryStacks ?? [],
        pinnedTaskIds,
        pinnedHideoutTargets,
        pinnedCraftIds: effectivePinnedCraftIds,
        repeatableTasks,
        nowUnix,
      }),
    [
      hideoutProgress,
      taskIndex,
      statusMaps,
      inventoryStacks,
      pinnedTaskIds,
      pinnedHideoutTargets,
      effectivePinnedCraftIds,
      repeatableTasks,
      nowUnix,
    ]
  );

  const hideoutReadyCount = readyHideoutAreas.length + readyCrafts.length;

  const handInSummary = useMemo(
    () =>
      findHandInReadyObjectives(taskIndex, statusMaps, inventoryStacks ?? [], loadout, {
        repeatableTasks,
      }),
    [taskIndex, statusMaps, inventoryStacks, loadout, repeatableTasks]
  );

  const choiceForkMap = useMemo(
    () => buildChoiceForkMap(taskIndex, statusMaps, state.traderStatusById),
    [taskIndex, statusMaps, state.traderStatusById]
  );

  const taskInventory = useMemo(
    () => analyzeTaskInventory(loadout, taskIndex, statusMaps, repeatableTasks),
    [loadout, taskIndex, statusMaps, repeatableTasks]
  );

  const repeatableTriageItems = useMemo(
    () =>
      evaluateRepeatableTasksTriage(
        effectiveRepeatables,
        taskIndex,
        statusMaps,
        effectiveInventoryStacks,
        nowUnix
      ),
    [effectiveRepeatables, taskIndex, statusMaps, effectiveInventoryStacks, nowUnix]
  );

  const hasTaskStorage = taskInventory.raidItems.length > 0 || taskInventory.stashItems.length > 0;
  const recentRecapEvents = (recapEvents ?? []).slice(0, 8);
  const showIntelGrid =
    hideoutReadyCount > 0 ||
    handInSummary.alerts.length > 0 ||
    hasTaskStorage ||
    recentRecapEvents.length > 0;

  const levelPct = Math.round(xpForecast.currentLevelProgress01 * 100);
  const totalPinnedCount = pinnedTasks.length + pinnedHideoutEntries.length;

  return (
    <div class="nrc-overview-tab">
      {/* a. Top KPI Strip */}
      <div class="nrc-kpi-grid">
        <div class="nrc-kpi-card">
          <span class="nrc-kpi-label">{t("dashboard.overallCompletion")}</span>
          <strong class="nrc-kpi-value nrc-mono">
            {summary.complete} / {summary.total}{" "}
            <span class="nrc-text-muted">({summary.overallPct}%)</span>
          </strong>
          <div class="nrc-progress-track">
            <div
              class="nrc-progress-fill is-complete"
              style={{ width: `${summary.overallPct}%` }}
            />
          </div>
        </div>

        <div class="nrc-kpi-card">
          <span class="nrc-kpi-label">{t("dashboard.kappaChain")}</span>
          <strong class="nrc-kpi-value nrc-mono">
            {summary.kappaComplete} / {summary.kappaTotal}{" "}
            <span class="nrc-text-muted">({summary.kappaPct}%)</span>
          </strong>
          <div class="nrc-progress-track">
            <div class="nrc-progress-fill is-gold" style={{ width: `${summary.kappaPct}%` }} />
          </div>
          <div class="nrc-kpi-actions">
            {taskIndex.taskById.has(taskIndex.collectorTaskId) && (
              <button
                type="button"
                class="nrc-btn nrc-btn-xs"
                onClick={() => appStore.focusTaskPath(taskIndex.collectorTaskId)}
              >
                {t("dashboard.focusKappaPath")}
              </button>
            )}
            <button
              type="button"
              class="nrc-btn nrc-btn-xs"
              onClick={() => appStore.setDashboardTab("kappa")}
            >
              {t("dashboard.openTradersKappa")}
            </button>
          </div>
        </div>

        <div class="nrc-kpi-card">
          <span class="nrc-kpi-label">{t("dashboard.activeAndAvailable")}</span>
          <strong class="nrc-kpi-value nrc-mono">
            <span class="nrc-ok-text">
              {t("dashboard.activeSummary", { count: summary.active })}
            </span>{" "}
            ·{" "}
            <span class="nrc-gold-text">
              {t("dashboard.availableSummary", { count: summary.available })}
            </span>
          </strong>
          <div class="nrc-kpi-actions">
            <button
              type="button"
              class="nrc-btn nrc-btn-xs"
              onClick={() => appStore.setView("raid-prep")}
            >
              {t("overview.jumpToRaidPrep")}
            </button>
          </div>
        </div>

        <div class="nrc-kpi-card">
          <span class="nrc-kpi-label">{t("dashboard.achievementsSummaryLabel")}</span>
          <strong class="nrc-kpi-value nrc-mono">
            {t("achievements.unlockedCount", {
              unlocked: formatNumber(achSummary.unlocked, locale),
              total: formatNumber(achSummary.total, locale),
            })}{" "}
            <span class="nrc-text-muted">({achPct}%)</span>
          </strong>
          <div class="nrc-progress-track">
            <div class="nrc-progress-fill is-gold" style={{ width: `${achPct}%` }} />
          </div>
          <div class="nrc-kpi-submeta nrc-mono nrc-text-xs nrc-text-muted">
            <span>
              {t("achievements.rarityCommon")}: {achSummary.commonUnlocked}/{achSummary.commonTotal}
            </span>
            <span>
              {t("achievements.rarityRare")}: {achSummary.rareUnlocked}/{achSummary.rareTotal}
            </span>
            <span>
              {t("achievements.rarityLegendary")}: {achSummary.legendaryUnlocked}/
              {achSummary.legendaryTotal}
            </span>
          </div>
          <div class="nrc-kpi-actions">
            <button
              type="button"
              class="nrc-btn nrc-btn-xs"
              onClick={() => appStore.setDashboardTab("achievements")}
            >
              {t("dashboard.openAchievements")}
            </button>
          </div>
        </div>
      </div>

      {/* b. Compact XP & Milestone Forecast */}
      <section class="nrc-forecast-card nrc-forecast-compact">
        <div class="nrc-forecast-head">
          <h3 class="nrc-section-heading">{t("dashboard.xpForecastTitle")}</h3>
          <span class="nrc-mono nrc-text-muted">
            {t("common.levelFull", { level: xpForecast.currentLevel })} ·{" "}
            {xpForecast.xpToNextLevel > 0
              ? t("dashboard.xpToNext", {
                  xp: formatNumber(xpForecast.xpToNextLevel, locale),
                  level: xpForecast.currentLevel + 1,
                })
              : t("dashboard.xpMaxLevel")}
          </span>
        </div>

        <div class="nrc-progress-track">
          <div class="nrc-progress-fill is-gold" style={{ width: `${levelPct}%` }} />
        </div>

        <div class="nrc-forecast-rows nrc-forecast-rows-inline nrc-mono">
          <div class="nrc-forecast-row">
            <span class="nrc-ok-text">{t("dashboard.readyTurnInXp")}</span>
            <span>
              {t("dashboard.xpQuestsSummary", {
                count: xpForecast.readyTaskCount,
                xp: formatNumber(xpForecast.readyXp, locale),
                level: xpForecast.projectedReadyLevel,
              })}
            </span>
          </div>
          <div class="nrc-forecast-row">
            <span class="nrc-gold-text">{t("dashboard.activeInProgressXp")}</span>
            <span>
              {t("dashboard.xpQuestsSummary", {
                count: xpForecast.inProgressTaskCount,
                xp: formatNumber(xpForecast.inProgressXp, locale),
                level: xpForecast.projectedActiveLevel,
              })}
            </span>
          </div>
        </div>

        {xpForecast.milestones.length > 0 && (
          <div class="nrc-forecast-milestones">
            <span class="nrc-text-muted nrc-text-xs">{t("dashboard.milestonesCrossed")}</span>
            <div class="nrc-tag-row">
              {xpForecast.milestones.map((m) => (
                <span
                  key={m.id}
                  class={`nrc-tag ${m.scope === "ready" ? "nrc-tag-synergy" : "nrc-tag-kappa"}`}
                >
                  {m.kind === "flea_market"
                    ? t("dashboard.milestoneFlea")
                    : `${m.label} (Lv ${m.level})`}{" "}
                  ·{" "}
                  {m.scope === "ready"
                    ? t("dashboard.milestoneReady")
                    : t("dashboard.milestoneActive")}
                </span>
              ))}
            </div>
          </div>
        )}
      </section>

      {/* c. Live Action Grid */}
      {showIntelGrid && (
        <div class="nrc-command-center-grid">
          {hideoutReadyCount > 0 && (
            <section class="nrc-forecast-card">
              <div class="nrc-forecast-head">
                <h3 class="nrc-section-heading">
                  {t("overview.hideoutReadyTitle", { count: hideoutReadyCount })}
                </h3>
                <button
                  type="button"
                  class="nrc-btn nrc-btn-xs"
                  onClick={() => appStore.setDashboardTab("hideout")}
                >
                  {t("overview.openHideout")}
                </button>
              </div>
              <div class="nrc-mini-list">
                {readyHideoutAreas.map((area) => {
                  const nextLevel = area.nextStage?.level ?? area.currentLevel + 1;
                  return (
                    <button
                      key={`area-${area.type}`}
                      type="button"
                      class="nrc-mini-row"
                      onClick={() => appStore.setDashboardTab("hideout")}
                    >
                      <span class="nrc-mini-row-title">
                        {area.name} {t("hideout.craftLevelTag", { level: nextLevel })}
                      </span>
                      <span class="nrc-status-badge is-complete is-compact">
                        {t("hideout.readyToBuild")}
                      </span>
                    </button>
                  );
                })}
                {readyCrafts.map((craft, idx) => (
                  <button
                    key={`craft-${craft.recipeId}-${idx}`}
                    type="button"
                    class="nrc-mini-row"
                    onClick={() => appStore.setDashboardTab("hideout")}
                  >
                    <span class="nrc-mini-row-title">
                      {craft.productLabel}
                      {craft.count > 1 ? ` ×${formatNumber(craft.count, locale)}` : ""}
                    </span>
                    <span class="nrc-text-muted nrc-text-xs">{craft.areaName}</span>
                    <span class="nrc-status-badge is-complete is-compact">
                      {t("hideout.readyToCollect")}
                    </span>
                  </button>
                ))}
              </div>
            </section>
          )}

          {handInSummary.alerts.length > 0 && (
            <section class="nrc-forecast-card">
              <div class="nrc-forecast-head">
                <h3 class="nrc-section-heading">
                  {t("overview.handInReadyTitle", { count: handInSummary.alerts.length })}
                </h3>
                <span class="nrc-tag nrc-tag-handin">{t("handIn.badge")}</span>
              </div>
              <div class="nrc-mini-list">
                {handInSummary.alerts.map((alert) => {
                  const color = taskIndex.traderColorById.get(alert.traderId) ?? "#64748b";
                  const canOpen = !alert.isRepeatable && taskIndex.taskById.has(alert.taskId);
                  const taskObj = canOpen ? taskIndex.taskById.get(alert.taskId) : undefined;
                  const fork = taskObj
                    ? getChoiceComparisonForTask(taskObj.taskId, choiceForkMap)
                    : null;
                  const derankRisks = taskObj
                    ? collectTaskDerankRisks(taskObj, taskIndex, state.traderStatusById, fork)
                    : [];
                  const hasWarnings = Boolean(fork || derankRisks.length > 0);
                  return (
                    <div
                      key={alert.id}
                      class={`nrc-handin-row ${hasWarnings ? "has-warning" : ""}`}
                    >
                      <div class="nrc-handin-row-top">
                        <span class="nrc-trader-dot" style={{ backgroundColor: color }} />
                        {canOpen ? (
                          <button
                            type="button"
                            class="nrc-link-btn nrc-mini-row-title"
                            onClick={() => appStore.openTaskDrawer(alert.taskId)}
                          >
                            {alert.taskTitle}
                          </button>
                        ) : (
                          <span class="nrc-mini-row-title">{alert.taskTitle}</span>
                        )}
                        <span class="nrc-tag nrc-tag-handin is-compact">{t("handIn.badge")}</span>
                      </div>
                      <div class="nrc-handin-row-meta nrc-mono">
                        <span style={{ color }}>{alert.traderName}</span>
                        <span>
                          {alert.itemLabel} · {formatNumber(alert.matchingOwned, locale)} /{" "}
                          {formatNumber(alert.remainingNeeded, locale)}
                        </span>
                        {alert.foundInRaid && (
                          <span class="nrc-fir-badge" title={t("tooltip.fir")}>
                            {t("common.fir")}
                          </span>
                        )}
                      </div>
                      {hasWarnings && (
                        <div class="nrc-handin-row-warnings">
                          <ChoiceForkBadge taskId={alert.taskId} fork={fork} compact />
                          <DerankRiskBadge risks={derankRisks} compact />
                        </div>
                      )}
                    </div>
                  );
                })}
              </div>
            </section>
          )}

          {hasTaskStorage && (
            <section class="nrc-forecast-card">
              <h3 class="nrc-section-heading">{t("overview.questStorageTitle")}</h3>

              {taskInventory.raidItems.length > 0 && (
                <div class="nrc-storage-group is-risk">
                  <div class="nrc-storage-group-head">
                    <strong>{t("overview.inRaidPouchHeading")}</strong>
                    <span class="nrc-mono nrc-text-xs">{taskInventory.raidItems.length}</span>
                  </div>
                  <div class="nrc-mini-list">
                    {taskInventory.raidItems.map((item) => {
                      const primaryTask = item.linkedTasks[0] ?? null;
                      const canOpen = Boolean(
                        primaryTask &&
                          !primaryTask.isRepeatable &&
                          taskIndex.taskById.has(primaryTask.taskId)
                      );
                      return (
                        <div key={item.itemId || item.templateId} class="nrc-storage-row">
                          <div class="nrc-storage-row-top">
                            <span class="nrc-storage-item-label">{item.label}</span>
                            <span
                              class={`nrc-tag nrc-live-alert-action is-${item.recommendedAction}`}
                            >
                              {formatTaskInventoryActionLabel(
                                item.recommendedAction,
                                primaryTask,
                                t,
                                true
                              )}
                            </span>
                          </div>
                          {primaryTask &&
                            (canOpen ? (
                              <button
                                type="button"
                                class="nrc-link-btn nrc-text-xs"
                                onClick={() => appStore.openTaskDrawer(primaryTask.taskId)}
                              >
                                {primaryTask.taskTitle}
                                {primaryTask.traderName ? ` · ${primaryTask.traderName}` : ""}
                              </button>
                            ) : (
                              <span class="nrc-text-muted nrc-text-xs">
                                {primaryTask.taskTitle}
                                {primaryTask.traderName ? ` · ${primaryTask.traderName}` : ""}
                              </span>
                            ))}
                        </div>
                      );
                    })}
                  </div>
                </div>
              )}

              {taskInventory.stashItems.length > 0 && (
                <div class="nrc-storage-group is-safe">
                  <div class="nrc-storage-group-head">
                    <strong>{t("overview.offRaidStashHeading")}</strong>
                    <span class="nrc-mono nrc-text-xs">{taskInventory.stashItems.length}</span>
                  </div>
                  <div class="nrc-mini-list">
                    {taskInventory.stashItems.map((item) => {
                      const primaryTask = item.linkedTasks[0] ?? null;
                      const canOpen = Boolean(
                        primaryTask &&
                          !primaryTask.isRepeatable &&
                          taskIndex.taskById.has(primaryTask.taskId)
                      );
                      return (
                        <div key={item.itemId || item.templateId} class="nrc-storage-row">
                          <div class="nrc-storage-row-top">
                            <span class="nrc-storage-item-label">{item.label}</span>
                            <span
                              class={`nrc-tag nrc-live-alert-action is-${item.recommendedAction}`}
                            >
                              {formatTaskInventoryActionLabel(
                                item.recommendedAction,
                                primaryTask,
                                t,
                                false
                              )}
                            </span>
                          </div>
                          {primaryTask &&
                            (canOpen ? (
                              <button
                                type="button"
                                class="nrc-link-btn nrc-text-xs"
                                onClick={() => appStore.openTaskDrawer(primaryTask.taskId)}
                              >
                                {primaryTask.taskTitle}
                                {primaryTask.traderName ? ` · ${primaryTask.traderName}` : ""}
                              </button>
                            ) : (
                              <span class="nrc-text-muted nrc-text-xs">
                                {primaryTask.taskTitle}
                                {primaryTask.traderName ? ` · ${primaryTask.traderName}` : ""}
                              </span>
                            ))}
                        </div>
                      );
                    })}
                  </div>
                </div>
              )}
            </section>
          )}

          {recentRecapEvents.length > 0 && (
            <section class="nrc-forecast-card">
              <div class="nrc-forecast-head">
                <h3 class="nrc-section-heading">
                  {t("overview.recentRecapTitle", { count: recapEvents?.length ?? 0 })}
                </h3>
                <button
                  type="button"
                  class="nrc-btn nrc-btn-xs"
                  onClick={() => appStore.clearRecapEvents()}
                >
                  {t("recap.clear")}
                </button>
              </div>
              <RecapEventList
                events={recentRecapEvents}
                taskIndex={taskIndex}
                onOpenTask={(taskId) => appStore.openTaskDrawer(taskId)}
                compact
              />
            </section>
          )}
        </div>
      )}

      {/* c2. Operational Tasks (Dailies & Weeklies) Triage */}
      {repeatableTriageItems.length > 0 && (
        <section class="nrc-forecast-card nrc-ops-triage-card">
          <div class="nrc-forecast-head">
            <h3 class="nrc-section-heading">
              {t("ops.cardTitle", { count: repeatableTriageItems.length })}
            </h3>
            <button
              type="button"
              class="nrc-btn nrc-btn-xs"
              onClick={() => appStore.navigate({ view: "tasks", mode: "trader" })}
            >
              {t("dashboard.browseTasksBtn")}
            </button>
          </div>
          <div class="nrc-ops-list">
            {repeatableTriageItems.map((item) => {
              const rq = item.task;
              const traderColor = taskIndex.traderColorById.get(rq.traderId) ?? "#64748b";
              const traderName =
                rq.traderName || (taskIndex.traderById.get(rq.traderId)?.name ?? rq.traderId);
              const expiry = formatUnlockCountdown(rq.endTimeUnix, nowUnix * 1000);
              const isPinned = effectivePinnedTaskIds.has(rq.taskId);
              const targetMapId = item.primaryMapId;
              const nonXpRewards = rq.rewards
                .filter((r) => r.type.trim().toLowerCase() !== "experience")
                .slice(0, 3);

              return (
                <div
                  key={rq.taskId}
                  class={`nrc-ops-row ${item.isInstantTurnIn ? "is-instant" : ""}`}
                >
                  <div class="nrc-ops-row-top">
                    <div class="nrc-ops-row-title-wrap">
                      <span class="nrc-trader-dot" style={{ backgroundColor: traderColor }} />
                      <RepeatableCategoryBadge category={rq.category} compact />
                      <strong class="nrc-ops-title">{rq.title}</strong>
                      <span class="nrc-text-secondary nrc-text-xs">{traderName}</span>
                    </div>
                    <div class="nrc-tag-row">
                      {item.isInstantTurnIn && (
                        <span class="nrc-tag nrc-tag-handin is-compact">
                          {t("ops.instantTurnIn")}
                        </span>
                      )}
                      {item.synergyStoryTaskCount > 0 && targetMapId && (
                        <button
                          type="button"
                          class="nrc-tag nrc-tag-synergy is-compact nrc-ops-synergy-btn"
                          title={t("ops.mapSynergyTitle", {
                            map: item.synergyMapNames[0] ?? targetMapId,
                          })}
                          onClick={() => {
                            appStore.openRaidPrepForMap(targetMapId);
                          }}
                        >
                          {t("ops.mapSynergy", { count: item.synergyStoryTaskCount })}
                          {item.synergyMapNames[0] ? ` · ${item.synergyMapNames[0]}` : ""}
                        </button>
                      )}
                      <TaskStatusBadge status={rq.status} compact />
                      <PinTaskButton taskId={rq.taskId} pinned={isPinned} compact />
                    </div>
                  </div>

                  <div class="nrc-ops-row-meta nrc-mono">
                    {item.isExpiringSoon && expiry ? (
                      <span class="nrc-ops-expiring-pill">
                        {t("ops.expiringSoon", { duration: expiry })}
                      </span>
                    ) : expiry ? (
                      <span class="nrc-timegate-pill">
                        {t("repeatable.expiresIn", { duration: expiry })}
                      </span>
                    ) : null}
                    {item.totalObjectivesCount > 0 && (
                      <span class="nrc-text-muted">
                        {t("ops.objectivesProgress", {
                          ready: formatNumber(item.readyObjectivesCount, locale),
                          total: formatNumber(item.totalObjectivesCount, locale),
                        })}
                      </span>
                    )}
                    {rq.xpReward > 0 && (
                      <span class="nrc-ok-text">
                        {t("repeatable.xpReward", { xp: formatNumber(rq.xpReward, locale) })}
                      </span>
                    )}
                  </div>

                  {nonXpRewards.length > 0 && (
                    <div class="nrc-ops-row-rewards">
                      {nonXpRewards.map((r, idx) => {
                        const disp = formatRewardDisplay(r, locale);
                        const amt = formatRewardAmount(r, locale);
                        return (
                          <span key={`${rq.taskId}-r-${idx}`} class="nrc-tag">
                            {amt ? `${amt} ` : ""}
                            {disp.label}
                          </span>
                        );
                      })}
                    </div>
                  )}
                </div>
              );
            })}
          </div>
        </section>
      )}

      {/* d. Pinned Focus & Separate Raid Map Suggestions Grid */}
      <div class="nrc-command-center-grid">
        {/* Card 1: Pinned Tasks & Hideout */}
        <section class="nrc-forecast-card">
          <div class="nrc-forecast-head">
            <h3 class="nrc-section-heading">
              {t("dashboard.pinnedFocusTitle", { count: totalPinnedCount })}
            </h3>
          </div>
          {totalPinnedCount === 0 ? (
            <div class="nrc-pinned-empty-box">
              <p class="nrc-pinned-empty-hint nrc-text-muted nrc-text-sm">
                {t("dashboard.pinnedEmptyHint")}
              </p>
              <button
                type="button"
                class="nrc-btn nrc-btn-xs"
                onClick={() => appStore.navigate({ view: "tasks", mode: "trader" })}
              >
                {t("dashboard.browseTasksBtn")}
              </button>
            </div>
          ) : (
            <div class="nrc-mini-list">
              {pinnedTasks.map((pq) => {
                const isMainTask = taskIndex.taskById.has(pq.taskId);
                return (
                  <div
                    key={pq.taskId}
                    role="button"
                    tabIndex={0}
                    class="nrc-mini-row"
                    onClick={() => {
                      if (isMainTask) appStore.openTaskDrawer(pq.taskId);
                    }}
                    onKeyDown={(e) => {
                      if ((e.key === "Enter" || e.key === " ") && isMainTask) {
                        e.preventDefault();
                        appStore.openTaskDrawer(pq.taskId);
                      }
                    }}
                  >
                    <span class="nrc-trader-dot" style={{ backgroundColor: pq.traderColor }} />
                    <span class="nrc-mini-row-title">{pq.title}</span>
                    <TaskStatusBadge status={pq.status} compact />
                    <PinTaskButton taskId={pq.taskId} pinned compact />
                  </div>
                );
              })}

              {pinnedHideoutEntries.length > 0 && (
                <>
                  <div class="nrc-overview-pinned-subhead">
                    {t("overview.pinnedHideoutHeader", { count: pinnedHideoutEntries.length })}
                  </div>
                  {pinnedHideoutEntries.map((entry) => (
                    <div
                      key={entry.key}
                      role="button"
                      tabIndex={0}
                      class="nrc-mini-row"
                      onClick={() => appStore.setDashboardTab("hideout")}
                      onKeyDown={(e) => {
                        if (e.key === "Enter" || e.key === " ") {
                          e.preventDefault();
                          appStore.setDashboardTab("hideout");
                        }
                      }}
                    >
                      <span class="nrc-mini-row-title">{entry.label}</span>
                      {entry.canUpgradeNow && (
                        <span class="nrc-status-badge is-complete is-compact">
                          {t("hideout.readyToBuild")}
                        </span>
                      )}
                      {entry.isBuilt && (
                        <span class="nrc-status-badge is-complete is-compact">
                          {t("hideout.built")}
                        </span>
                      )}
                      <button
                        type="button"
                        class="nrc-global-unpin-btn"
                        aria-label={t("globalLoot.unpinAria", { target: entry.label })}
                        title={t("globalLoot.unpinAria", { target: entry.label })}
                        onClick={(e) => {
                          e.stopPropagation();
                          appStore.togglePinHideout(entry.areaType, entry.level);
                        }}
                      >
                        ×
                      </button>
                    </div>
                  ))}
                </>
              )}
            </div>
          )}
        </section>

        {/* Card 2: Pinned Task Raid Suggestions */}
        {pinnedRecommendedMaps.length > 0 && (
          <section class="nrc-forecast-card">
            <div class="nrc-forecast-head">
              <h3 class="nrc-section-heading">{t("dashboard.pinnedRaidsTitle")}</h3>
              <button
                type="button"
                class={`nrc-btn nrc-btn-xs ${state.raidPrepPinnedOnly ? "is-highlight" : ""}`}
                aria-pressed={state.raidPrepPinnedOnly}
                onClick={() => {
                  const next = !state.raidPrepPinnedOnly;
                  if (next) {
                    const topPinnedMap = pinnedRecommendedMaps[0];
                    if (topPinnedMap) {
                      appStore.openRaidPrepForMap(topPinnedMap.mapId, { pinnedOnly: true });
                    } else {
                      appStore.setRaidPrepPinnedOnly(true);
                      appStore.setView("raid-prep");
                    }
                  } else {
                    appStore.setRaidPrepPinnedOnly(false);
                  }
                }}
              >
                {t("dashboard.prepPinnedBtn")}
              </button>
            </div>
            <div class="nrc-mini-list">
              {pinnedRecommendedMaps.map((rec, idx) => (
                <button
                  key={rec.mapId}
                  type="button"
                  class="nrc-mini-row"
                  onClick={() => {
                    appStore.openRaidPrepForMap(rec.mapId, { pinnedOnly: true });
                  }}
                >
                  <span class="nrc-rec-rank nrc-mono">#{idx + 1}</span>
                  <span class="nrc-mini-row-title">{rec.mapName}</span>
                  <span class="nrc-mono nrc-text-xs nrc-gold-text">
                    {t("pin.countBadge", { count: rec.pinnedTaskCount })}
                  </span>
                  {rec.activeObjectiveCount > 0 && (
                    <span class="nrc-mono nrc-text-xs nrc-badge-active">
                      {t("maps.recObjectives", { count: rec.activeObjectiveCount })}
                    </span>
                  )}
                  {rec.availableTaskCount > 0 && (
                    <span class="nrc-mono nrc-text-xs nrc-badge-avail">
                      {t("maps.availBadge", { count: rec.availableTaskCount })}
                    </span>
                  )}
                </button>
              ))}
            </div>
          </section>
        )}

        {/* Card 3: Recommended Next Raids */}
        <section class="nrc-forecast-card">
          <div class="nrc-forecast-head">
            <h3 class="nrc-section-heading">{t("dashboard.allActiveRaidsTitle")}</h3>
          </div>
          {recommendedMaps.length === 0 ? (
            <p class="nrc-text-muted nrc-text-sm">{t("common.none")}</p>
          ) : (
            <div class="nrc-mini-list">
              {recommendedMaps.map((rec, idx) => (
                <button
                  key={rec.mapId}
                  type="button"
                  class="nrc-mini-row"
                  onClick={() => {
                    appStore.openRaidPrepForMap(rec.mapId, { pinnedOnly: false });
                  }}
                >
                  <span class="nrc-rec-rank nrc-mono">#{idx + 1}</span>
                  <span class="nrc-mini-row-title">{rec.mapName}</span>
                  {rec.activeObjectiveCount > 0 && (
                    <span class="nrc-mono nrc-text-xs nrc-badge-active">
                      {t("maps.recObjectives", { count: rec.activeObjectiveCount })}
                    </span>
                  )}
                  {rec.availableTaskCount > 0 && (
                    <span class="nrc-mono nrc-text-xs nrc-badge-avail">
                      {t("maps.availBadge", { count: rec.availableTaskCount })}
                    </span>
                  )}
                  {rec.pinnedTaskCount > 0 && (
                    <span class="nrc-mono nrc-text-xs nrc-gold-text">
                      {t("pin.countBadge", { count: rec.pinnedTaskCount })}
                    </span>
                  )}
                  {rec.synergyCount > 0 && (
                    <span class="nrc-mono nrc-text-xs nrc-ok-text">
                      {t("maps.recSynergies", { count: rec.synergyCount })}
                    </span>
                  )}
                </button>
              ))}
            </div>
          )}
        </section>
      </div>

      {/* d2. Crafting Availability */}
      <section class="nrc-forecast-card nrc-crafting-card">
        <div class="nrc-forecast-head">
          <h3 class="nrc-section-heading">{t("overview.craftingAvailabilityTitle")}</h3>
          <div class="nrc-craft-kpi-strip nrc-mono">
            <span class="nrc-craft-kpi-pill is-ready">
              <span class="nrc-text-muted">{t("overview.craftKpiReadyToCollect")}:</span>{" "}
              <strong>{formatNumber(craftingAvailability.readyToCollectCount, locale)}</strong>
            </span>
            <span class="nrc-craft-kpi-pill is-active">
              <span class="nrc-text-muted">{t("overview.craftKpiInProgress")}:</span>{" "}
              <strong>{formatNumber(craftingAvailability.inProgressCount, locale)}</strong>
            </span>
            <span class="nrc-craft-kpi-pill is-needs">
              <span class="nrc-text-muted">{t("overview.craftKpiCraftableForNeeds")}:</span>{" "}
              <strong>{formatNumber(craftingAvailability.craftableForNeedsCount, locale)}</strong>
            </span>
            <span class="nrc-craft-kpi-pill is-pinned">
              <span class="nrc-text-muted">{t("overview.craftKpiPinned")}:</span>{" "}
              <strong>{formatNumber(craftingAvailability.pinnedCount, locale)}</strong>
            </span>
          </div>
          <button
            type="button"
            class="nrc-btn nrc-btn-xs"
            onClick={() => appStore.setDashboardTab("hideout")}
          >
            {t("overview.openHideout")}
          </button>
        </div>

        {craftingAvailability.activeCrafts.length === 0 &&
        craftingAvailability.pinnedCrafts.length === 0 &&
        craftingAvailability.readyForNeeds.length === 0 ? (
          <p class="nrc-text-muted nrc-text-sm nrc-pinned-empty-hint">
            {t("overview.craftEmptyHint")}
          </p>
        ) : (
          <div class="nrc-crafting-sections">
            {craftingAvailability.activeCrafts.length > 0 && (
              <div class="nrc-crafting-subsection">
                <div class="nrc-overview-pinned-subhead">
                  {t("overview.craftSubActive", {
                    count: craftingAvailability.activeCrafts.length,
                  })}
                </div>
                <div class="nrc-mini-list">
                  {craftingAvailability.activeCrafts.map((craft, idx) => {
                    const countdown = formatCountdown(craft.completeTimeUnix, nowUnix);
                    return (
                      <div key={`active-${craft.recipeId}-${idx}`} class="nrc-mini-row">
                        <span class="nrc-tag is-compact">{craft.areaName}</span>
                        <span class="nrc-mini-row-title">
                          {craft.productLabel}
                          {craft.count > 1 && (
                            <span class="nrc-mono"> ×{formatNumber(craft.count, locale)}</span>
                          )}
                        </span>
                        {craft.isScavCase && (
                          <span class="nrc-tag is-compact">{t("hideout.scavCase")}</span>
                        )}
                        {craft.isCultistCircle && (
                          <span class="nrc-tag is-compact">{t("hideout.cultistCircle")}</span>
                        )}
                        {craft.isContinuous && (
                          <span class="nrc-tag is-compact">{t("hideout.continuous")}</span>
                        )}
                        {craft.isPaused ? (
                          <span class="nrc-timegate-pill">{t("hideout.craftPaused")}</span>
                        ) : craft.isReadyToCollect ? (
                          <span class="nrc-status-badge is-complete is-compact">
                            {t("hideout.readyToCollect")}
                          </span>
                        ) : countdown ? (
                          <span class="nrc-timegate-pill">{countdown}</span>
                        ) : (
                          <span class="nrc-tag is-compact">{t("overview.craftInProgress")}</span>
                        )}
                      </div>
                    );
                  })}
                </div>
              </div>
            )}

            {craftingAvailability.pinnedCrafts.length > 0 && (
              <div class="nrc-crafting-subsection">
                <div class="nrc-overview-pinned-subhead">
                  {t("overview.craftSubPinned", {
                    count: craftingAvailability.pinnedCrafts.length,
                  })}
                </div>
                <div class="nrc-mini-list">
                  {craftingAvailability.pinnedCrafts.map((pc) => {
                    const statusBadge = pc.isReadyToCollect ? (
                      <span class="nrc-status-badge is-complete is-compact">
                        {t("hideout.readyToCollect")}
                      </span>
                    ) : pc.isCurrentlyCrafting ? (
                      <span class="nrc-timegate-pill">{t("overview.craftInProgress")}</span>
                    ) : pc.canCraftNow ? (
                      <span class="nrc-status-badge is-complete is-compact">
                        {t("overview.craftableNow")}
                      </span>
                    ) : pc.stationLocked ? (
                      <span class="nrc-craft-status is-blocked">
                        {t("overview.craftNeedsStation", {
                          area: pc.areaName,
                          level: pc.requiredAreaLevel,
                        })}
                      </span>
                    ) : !pc.taskUnlocked ? (
                      <span class="nrc-craft-status is-task-locked">
                        {t("overview.craftQuestLocked")}
                      </span>
                    ) : (
                      <span class="nrc-shortage-badge nrc-mono">
                        {t("overview.craftMissingIngredients", {
                          count: formatNumber(pc.missingIngredientCount, locale),
                        })}
                      </span>
                    );

                    return (
                      <div key={`pinned-${pc.recipeId}`} class="nrc-mini-row">
                        <span class="nrc-tag is-compact">
                          {pc.areaName}{" "}
                          {t("hideout.craftLevelTag", { level: pc.requiredAreaLevel })}
                        </span>
                        <span class="nrc-mini-row-title">
                          {pc.title}
                          {pc.count > 1 && (
                            <span class="nrc-mono"> ×{formatNumber(pc.count, locale)}</span>
                          )}
                        </span>
                        {statusBadge}
                        <button
                          type="button"
                          class="nrc-btn nrc-btn-xs"
                          onClick={() => appStore.togglePinCraft(pc.recipeId)}
                        >
                          {t("overview.craftUnpin")}
                        </button>
                      </div>
                    );
                  })}
                </div>
              </div>
            )}

            {craftingAvailability.readyForNeeds.length > 0 && (
              <div class="nrc-crafting-subsection">
                <div class="nrc-overview-pinned-subhead">
                  {t("overview.craftSubNeeds", {
                    count: craftingAvailability.readyForNeeds.length,
                  })}
                </div>
                <div class="nrc-mini-list">
                  {craftingAvailability.readyForNeeds.map((need) => {
                    const isPinned = isCraftRecipePinned(effectivePinnedCraftIds, need.recipeId);
                    const targetsText = need.neededForLabels.slice(0, 2).join(", ");

                    return (
                      <div key={`need-${need.recipeId}`} class="nrc-mini-row nrc-craft-need-row">
                        <span class="nrc-tag is-compact">
                          {need.areaName}{" "}
                          {t("hideout.craftLevelTag", { level: need.requiredAreaLevel })}
                        </span>
                        <div class="nrc-craft-need-main">
                          <span class="nrc-mini-row-title">
                            {need.endProductLabel}
                            {need.count > 1 && (
                              <span class="nrc-mono"> ×{formatNumber(need.count, locale)}</span>
                            )}
                          </span>
                          {targetsText && (
                            <span class="nrc-text-muted nrc-text-xs">
                              {t("overview.craftNeededFor", { targets: targetsText })}
                              {need.neededForLabels.length > 2
                                ? ` (+${need.neededForLabels.length - 2})`
                                : ""}
                            </span>
                          )}
                        </div>
                        <span class="nrc-shortage-badge nrc-mono">
                          -{formatNumber(need.shortageCount, locale)}
                        </span>
                        {need.canCraftNow ? (
                          <span class="nrc-status-badge is-complete is-compact">
                            {t("overview.craftableNow")}
                          </span>
                        ) : need.stationLocked ? (
                          <span class="nrc-craft-status is-blocked">
                            {t("overview.craftStationLv", { level: need.requiredAreaLevel })}
                          </span>
                        ) : !need.taskUnlocked ? (
                          <span class="nrc-craft-status is-task-locked">
                            {t("overview.craftQuestLocked")}
                          </span>
                        ) : (
                          <span class="nrc-craft-status is-blocked">
                            {t("overview.craftMissingIngredients", {
                              count: formatNumber(need.missingIngredientCount, locale),
                            })}
                          </span>
                        )}
                        <button
                          type="button"
                          class={`nrc-pin-btn is-compact ${isPinned ? "is-pinned" : ""}`}
                          aria-pressed={isPinned}
                          onClick={() => appStore.togglePinCraft(need.recipeId)}
                        >
                          <IconPin size={10} filled={isPinned} />
                          <span>{isPinned ? t("craft.pinned") : t("craft.pinCraft")}</span>
                        </button>
                      </div>
                    );
                  })}
                </div>
              </div>
            )}
          </div>
        )}
      </section>

      {/* e. Trader Loyalty & Standing Summary */}
      {taskIndex.traders.length > 0 && (
        <section class="nrc-section-block">
          <div class="nrc-forecast-head">
            <h3 class="nrc-section-heading">{t("dashboard.traderProgress")}</h3>
            <button
              type="button"
              class="nrc-btn nrc-btn-xs"
              onClick={() => appStore.setDashboardTab("kappa")}
            >
              {t("dashboard.openTradersKappa")}
            </button>
          </div>
          <div class="nrc-trader-progress-grid">
            {taskIndex.traders.map((trader) => {
              const color = taskIndex.traderColorById.get(trader.traderId) ?? "#64748b";
              const stats = traderStatsById.get(trader.traderId) ?? {
                total: 0,
                complete: 0,
                active: 0,
              };
              const pct = clampPercent(stats.complete, stats.total);
              const info = state.traderStatusById.get(trader.traderId);
              const traderMeta = traderMetaById.get(trader.traderId) ?? trader;
              const access = getTraderAccessState(
                trader.traderId,
                tasksByTraderId.get(trader.traderId) ?? [],
                taskIndex,
                statusMaps,
                state.traderStatusById,
                playerLevel
              );
              const accessDisplay = describeTraderAccess(trader.traderId, access, taskIndex, t);
              const loyaltyGap = !accessDisplay.isHardLocked
                ? computeNextLoyaltyGap(info, traderMeta.loyaltyThresholds, playerLevel)
                : null;
              const salesCurrencyKey = traderMeta.slug || trader.traderId;

              return (
                <button
                  key={trader.traderId}
                  type="button"
                  class={`nrc-trader-prog-card ${accessDisplay.isHardLocked ? "is-locked" : accessDisplay.isTasksLocked ? "is-tasks-locked" : ""}`}
                  onClick={() =>
                    appStore.navigate({ view: "tasks", mode: "trader", trader: trader.traderId })
                  }
                >
                  <div class="nrc-trader-prog-head">
                    <TraderAvatar
                      traderId={trader.traderId}
                      name={trader.name}
                      avatarUrl={trader.avatarUrl}
                      color={color}
                      size={32}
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
                          <span>
                            {info
                              ? `${info.loyaltyLevel >= 4 ? t("dashboard.llMax") : `LL${info.loyaltyLevel}`} · ${t("dashboard.traderRep", { rep: info.standing.toFixed(2) })}`
                              : t("dashboard.traderStatusFallback")}
                          </span>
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
                  {loyaltyGap && info && !loyaltyGap.isMaxLevel && (
                    <div class="nrc-trader-ll-gap nrc-mono nrc-text-xs nrc-text-muted">
                      {t("dashboard.nextLoyaltyLine", { level: loyaltyGap.nextLoyaltyLevel })}{" "}
                      {!loyaltyGap.levelMet &&
                        t("dashboard.nextLoyaltyLv", { level: loyaltyGap.requiredLevel })}{" "}
                      {!loyaltyGap.salesMet &&
                        formatTraderSalesCompact(loyaltyGap.salesGap, salesCurrencyKey)}{" "}
                      {!loyaltyGap.standingMet &&
                        t("dashboard.nextLoyaltyRep", {
                          rep: loyaltyGap.requiredStanding.toFixed(2),
                        })}
                    </div>
                  )}
                </button>
              );
            })}
          </div>
        </section>
      )}

      {/* f. Global Pinned Loot Goals */}
      <GlobalPinnedLootPanel
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        inventoryStacks={inventoryStacks ?? []}
        hideoutProgress={hideoutProgress ?? null}
      />
    </div>
  );
}
