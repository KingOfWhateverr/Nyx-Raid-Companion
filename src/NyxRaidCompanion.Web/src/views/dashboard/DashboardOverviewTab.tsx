import type { JSX } from "preact";
import { useEffect, useMemo, useState } from "preact/hooks";
import { IconLock } from "../../components/Icons";
import { RecapEventList } from "../../components/PostRaidRecapPopover";
import {
  PinTaskButton,
  RepeatableCategoryBadge,
  TaskStatusBadge,
} from "../../components/StatusViews";
import { describeTraderAccess, TraderAvatar } from "../../components/TraderBadge";
import { parseHideoutPinKey } from "../../domain/hideoutIntel";
import type { PostRaidRecapEvent } from "../../domain/liveLoadout";
import {
  buildXpMilestoneForecast,
  computeKappaReadiness,
  formatUnlockCountdown,
} from "../../domain/progressionIntel";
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
  HideoutCraftRecipeDto,
  HideoutProgressResponseDto,
  PmcLoadoutSnapshotDto,
  RaidBoardMetaTraderDto,
  RepeatableTaskDto,
  RequiredItemInventoryStackDto,
  TaskBranchDto,
  TaskStatusProfileDto,
} from "../../types/api";
import { TaskStatus } from "../../types/api";
import { clampPercent, computeNextLoyaltyGap, formatTraderSalesCompact } from "./dashboardUtils";
import { StorylineSummaryCard } from "./StorylineSummaryCard";

function translateWithFallback(
  t: Translator,
  key: string,
  englishFallback: string,
  params?: Record<string, string | number>
): string {
  const res = (t as unknown as (k: string, p?: Record<string, string | number>) => string)(
    key,
    params
  );
  if (res !== key) {
    return res;
  }
  if (!params) {
    return englishFallback;
  }
  return englishFallback.replace(/\{(\w+)\}/g, (match, name: string) => {
    const value = params[name];
    return value !== undefined ? String(value) : match;
  });
}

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
  recapEvents,
  achievementsProgress,
  t,
}: DashboardOverviewTabProps): JSX.Element {
  const { locale } = useTranslation();
  const state = useAppStore();
  const effectivePinnedTaskIds = pinnedTaskIds ?? state.pinnedTaskIds;
  const effectivePinnedHideoutTargets = pinnedHideoutTargets ?? state.pinnedHideoutTargets;
  const effectivePinnedCraftIds = pinnedCraftIds ?? state.pinnedCraftIds;
  const effectiveRepeatables = repeatableTasks ?? state.repeatableTasks;
  const effectiveInventoryStacks = inventoryStacks ?? state.inventoryStacks;
  const effectiveProfile = activeProfile ?? state.activeProfile;
  const effectiveRecapEvents = recapEvents ?? state.recapEvents;
  const playerLevel = effectiveProfile?.level ?? 1;

  const hasRepeatableExpiryTimer = useMemo(
    () => effectiveRepeatables.some((rq) => Boolean(rq.endTimeUnix && rq.endTimeUnix > 0)),
    [effectiveRepeatables]
  );
  const [nowUnix, setNowUnix] = useState(() => Math.floor(Date.now() / 1000));

  useEffect(() => {
    setNowUnix(Math.floor(Date.now() / 1000));
    if (!hasRepeatableExpiryTimer) return;
    const timer = window.setInterval(() => {
      setNowUnix(Math.floor(Date.now() / 1000));
    }, 30000);
    return () => window.clearInterval(timer);
  }, [hasRepeatableExpiryTimer]);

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

  const kappaReadiness = useMemo(
    () =>
      computeKappaReadiness(
        taskIndex,
        statusMaps,
        state.traderStatusById,
        playerLevel,
        effectiveInventoryStacks
      ),
    [taskIndex, statusMaps, state.traderStatusById, playerLevel, effectiveInventoryStacks]
  );

  const summary = useMemo(() => {
    let total = 0;
    let complete = 0;
    let active = 0;
    let available = 0;

    for (const q of taskIndex.allTasks) {
      total++;
      const status = getTaskStatus(q.taskId, statusMaps);
      const isDone = status === TaskStatus.Success;
      if (isDone) complete++;
      else if (isTaskActiveStatus(status)) active++;
      else if (status === TaskStatus.AvailableForStart || status === TaskStatus.AvailableAfter) {
        available++;
      }
    }

    return {
      total,
      complete,
      active,
      available,
      overallPct: clampPercent(complete, total),
      kappaTotal: kappaReadiness.totalCriteria,
      kappaComplete: kappaReadiness.totalCriteriaMet,
      kappaPct: kappaReadiness.progressPercent,
    };
  }, [taskIndex, statusMaps, kappaReadiness]);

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
        level: effectiveProfile?.level ?? 1,
        experience: effectiveProfile?.experience ?? 0,
        pmcLevelCumulativeXp,
        taskIndex,
        statusMaps,
        repeatableTasks: effectiveRepeatables,
        traderStatusById: state.traderStatusById,
      }),
    [
      effectiveProfile,
      pmcLevelCumulativeXp,
      taskIndex,
      statusMaps,
      effectiveRepeatables,
      state.traderStatusById,
    ]
  );

  const pinnedTasks = useMemo(() => {
    if (effectivePinnedTaskIds.size === 0) return [];
    const list: Array<{
      taskId: string;
      title: string;
      traderId: string;
      traderName: string;
      traderColor: string;
      status: TaskStatus;
      isRepeatable: boolean;
    }> = [];
    for (const tid of effectivePinnedTaskIds) {
      const q = taskIndex.taskById.get(tid);
      if (q) {
        list.push({
          taskId: q.taskId,
          title: getTaskDisplayTitle(q),
          traderId: q.traderId,
          traderName: taskIndex.traderById.get(q.traderId)?.name ?? q.traderId,
          traderColor: taskIndex.traderColorById.get(q.traderId) ?? "#64748b",
          status: getTaskStatus(q.taskId, statusMaps),
          isRepeatable: false,
        });
      } else {
        const rq = effectiveRepeatables.find((r) => r.taskId === tid);
        if (rq) {
          list.push({
            taskId: rq.taskId,
            title: rq.title,
            traderId: rq.traderId,
            traderName: rq.traderName,
            traderColor: taskIndex.traderColorById.get(rq.traderId) ?? "#64748b",
            status: rq.status,
            isRepeatable: true,
          });
        }
      }
    }
    return list;
  }, [effectivePinnedTaskIds, taskIndex, statusMaps, effectiveRepeatables]);

  const pinnedHideoutEntries = useMemo(() => {
    if (effectivePinnedHideoutTargets.size === 0) return [];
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
    for (const rawKey of effectivePinnedHideoutTargets) {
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
  }, [effectivePinnedHideoutTargets, hideoutProgress, t]);

  const pinnedCraftEntries = useMemo(() => {
    if (effectivePinnedCraftIds.size === 0) return [];
    const recipeByLowerId = new Map<string, HideoutCraftRecipeDto>();
    for (const recipe of hideoutProgress?.craftRecipes ?? []) {
      recipeByLowerId.set(recipe.recipeId.trim().toLowerCase(), recipe);
    }
    const list: Array<{
      recipeId: string;
      areaType: number | null;
      areaName: string;
      title: string;
      count: number;
    }> = [];
    for (const rawId of effectivePinnedCraftIds) {
      const recipe = recipeByLowerId.get(rawId.trim().toLowerCase());
      if (recipe) {
        list.push({
          recipeId: recipe.recipeId,
          areaType: recipe.areaType,
          areaName: recipe.areaName,
          title: recipe.endProductLabel,
          count: recipe.count,
        });
      } else {
        list.push({
          recipeId: rawId,
          areaType: null,
          areaName: "",
          title: rawId,
          count: 1,
        });
      }
    }
    return list.sort((a, b) => a.title.localeCompare(b.title));
  }, [effectivePinnedCraftIds, hideoutProgress?.craftRecipes]);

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

  const recentRecapEvents = effectiveRecapEvents.slice(0, 8);
  const levelPct = Math.round(xpForecast.currentLevelProgress01 * 100);
  const totalPinnedCount =
    effectivePinnedTaskIds.size + effectivePinnedHideoutTargets.size + effectivePinnedCraftIds.size;

  return (
    <div class="nrc-overview-tab">
      {/* 1. Top Campaign KPI Strip */}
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
          {kappaReadiness.isModernCollector && (
            <div class="nrc-kpi-submeta nrc-mono nrc-text-xs nrc-text-muted">
              <span>
                {t("dashboard.collectorCriteriaSummary", {
                  tasksDone: kappaReadiness.completedTaskCount,
                  tasksTotal: kappaReadiness.totalTaskCount,
                  tradersDone: kappaReadiness.traderRequirements.filter((tr) => tr.isMet).length,
                  tradersTotal: kappaReadiness.traderRequirements.length,
                  itemsReady: kappaReadiness.collectorItems.readyOrCompleted,
                  itemsTotal: kappaReadiness.collectorItems.total,
                })}
              </span>
            </div>
          )}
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
          {totalPinnedCount > 0 && (
            <div class="nrc-kpi-submeta nrc-mono nrc-text-xs nrc-text-muted">
              <span>{t("pin.countBadge", { count: totalPinnedCount })}</span>
            </div>
          )}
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

      {/* 1b. 1.0 Storyline Summary Card */}
      <StorylineSummaryCard
        storyIndex={state.storyIndex}
        storyStatus={state.storyStatus}
        spoilerMode={state.storySpoilerMode}
        locale={locale}
        t={t}
      />

      {/* 2. XP & Milestone Forecast */}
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
              {xpForecast.milestones.map((m) => {
                const needsRepOrSpend = m.kind === "trader_loyalty" && m.levelMet && !m.isUnlocked;
                const tagClass = needsRepOrSpend
                  ? "nrc-tag-timegate"
                  : m.scope === "ready"
                    ? "nrc-tag-synergy"
                    : "nrc-tag-kappa";
                const statusSuffix = needsRepOrSpend
                  ? translateWithFallback(
                      t,
                      "dashboard.milestoneNeedsRepOrSpend",
                      "Needs Rep/Spend"
                    )
                  : m.scope === "ready"
                    ? t("dashboard.milestoneReady")
                    : t("dashboard.milestoneActive");

                return (
                  <span key={m.id} class={`nrc-tag ${tagClass}`}>
                    {m.kind === "flea_market"
                      ? t("dashboard.milestoneFlea", { level: m.level })
                      : `${m.label} (Lv ${m.level})`}{" "}
                    · {statusSuffix}
                  </span>
                );
              })}
            </div>
          </div>
        )}
      </section>

      {/* 3. Trader Standing & Loyalty Progress Grid */}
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

      {/* 4. Operational Task ROI Triage */}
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
              const mapSynergyCount = targetMapId
                ? (item.synergyStoryCountByMapId[targetMapId] ?? item.synergyStoryTaskCount)
                : item.synergyStoryTaskCount;
              const targetMapName =
                (targetMapId ? taskIndex.mapById.get(targetMapId)?.name : null) ??
                item.synergyMapNames[0] ??
                targetMapId;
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
                      <button
                        type="button"
                        class="nrc-link-btn nrc-ops-title"
                        onClick={() => appStore.openOperationalTask(rq.traderId, rq.taskId)}
                      >
                        {rq.title}
                      </button>
                      <span class="nrc-text-secondary nrc-text-xs">{traderName}</span>
                    </div>
                    <div class="nrc-tag-row">
                      {item.isInstantTurnIn && (
                        <span class="nrc-tag nrc-tag-handin is-compact">
                          {t("ops.instantTurnIn")}
                        </span>
                      )}
                      {mapSynergyCount > 0 && targetMapId && (
                        <button
                          type="button"
                          class="nrc-tag nrc-tag-synergy is-compact nrc-ops-synergy-btn"
                          title={t("ops.mapSynergyTitle", {
                            map: targetMapName ?? targetMapId,
                          })}
                          onClick={() => {
                            appStore.openRaidPrepForMap(targetMapId);
                          }}
                        >
                          {t("ops.mapSynergy", { count: mapSynergyCount })}
                          {targetMapName ? ` · ${targetMapName}` : ""}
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

      {/* 5. Pinned Goals & Recent Post-Raid Recap */}
      <div class="nrc-command-center-grid">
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
                const openPinnedTask = () => {
                  if (!pq.isRepeatable && taskIndex.taskById.has(pq.taskId)) {
                    appStore.openTaskDrawer(pq.taskId);
                  } else if (pq.isRepeatable && pq.traderId) {
                    appStore.openOperationalTask(pq.traderId, pq.taskId);
                  }
                };
                return (
                  <div
                    key={pq.taskId}
                    role="button"
                    tabIndex={0}
                    class="nrc-mini-row"
                    onClick={openPinnedTask}
                    onKeyDown={(e) => {
                      if (e.key === "Enter" || e.key === " ") {
                        e.preventDefault();
                        openPinnedTask();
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
                      onClick={() => appStore.openHideoutStation(entry.areaType)}
                      onKeyDown={(e) => {
                        if (e.key === "Enter" || e.key === " ") {
                          e.preventDefault();
                          appStore.openHideoutStation(entry.areaType);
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

              {pinnedCraftEntries.length > 0 && (
                <>
                  <div class="nrc-overview-pinned-subhead">
                    {t("overview.craftSubPinned", { count: pinnedCraftEntries.length })}
                  </div>
                  {pinnedCraftEntries.map((craft) => (
                    <div
                      key={craft.recipeId}
                      role="button"
                      tabIndex={0}
                      class="nrc-mini-row"
                      onClick={() => {
                        if (craft.areaType !== null) {
                          appStore.openHideoutStation(craft.areaType);
                        } else {
                          appStore.setDashboardTab("hideout");
                        }
                      }}
                      onKeyDown={(e) => {
                        if (e.key === "Enter" || e.key === " ") {
                          e.preventDefault();
                          if (craft.areaType !== null) {
                            appStore.openHideoutStation(craft.areaType);
                          } else {
                            appStore.setDashboardTab("hideout");
                          }
                        }
                      }}
                    >
                      {craft.areaName && <span class="nrc-tag is-compact">{craft.areaName}</span>}
                      <span class="nrc-mini-row-title">
                        {craft.title}
                        {craft.count > 1 && (
                          <span class="nrc-mono"> ×{formatNumber(craft.count, locale)}</span>
                        )}
                      </span>
                      <button
                        type="button"
                        class="nrc-global-unpin-btn"
                        aria-label={t("globalLoot.unpinAria", { target: craft.title })}
                        title={t("globalLoot.unpinAria", { target: craft.title })}
                        onClick={(e) => {
                          e.stopPropagation();
                          appStore.togglePinCraft(craft.recipeId);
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

        {recentRecapEvents.length > 0 && (
          <section class="nrc-forecast-card">
            <div class="nrc-forecast-head">
              <h3 class="nrc-section-heading">
                {t("overview.recentRecapTitle", { count: effectiveRecapEvents.length })}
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
    </div>
  );
}
