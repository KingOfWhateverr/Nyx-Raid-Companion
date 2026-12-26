import type { JSX } from "preact";
import { useEffect, useMemo, useState } from "preact/hooks";
import { addCatalogLabels } from "../../components/CommandSearchModal";
import { RecapEventList } from "../../components/PostRaidRecapPopover";
import {
  PinTaskButton,
  RepeatableCategoryBadge,
  TaskStatusBadge,
} from "../../components/StatusViews";
import { parseHideoutPinKey } from "../../domain/hideoutIntel";
import { buildItemLabelsByTpl, type PostRaidRecapEvent } from "../../domain/liveLoadout";
import {
  buildXpMilestoneForecast,
  computeKappaReadiness,
  formatUnlockCountdown,
} from "../../domain/progressionIntel";
import { evaluateRepeatableTasks } from "../../domain/repeatableTriage";
import {
  type BuiltTaskIndex,
  formatRewardAmount,
  getTaskDisplayTitle,
  getTaskStatus,
  isTaskActiveStatus,
  type LiveStatusMaps,
} from "../../domain/taskIndex";
import { formatNumber, type Translator, translateWithFallback } from "../../i18n";
import { formatRewardDisplay } from "../../i18n/labels";
import { useTranslation } from "../../i18n/useTranslation";
import { appStore, useAppStore } from "../../state/store";
import type {
  AchievementProgressResponseDto,
  HideoutAreaProgressDto,
  HideoutCraftRecipeDto,
  HideoutProgressResponseDto,
  PmcLoadoutSnapshotDto,
  RepeatableTaskDto,
  RequiredItemInventoryStackDto,
  SkillProgressGroupDto,
  TaskStatusProfileDto,
} from "../../types/api";
import { TaskStatus } from "../../types/api";
import { clampPercent, filterVisibleAchievements } from "./dashboardUtils";
import { StorylineSummaryCard } from "./StorylineSummaryCard";

export interface OverviewTabProps {
  skillGroups: readonly SkillProgressGroupDto[];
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

export function OverviewTab({
  skillGroups,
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
}: OverviewTabProps): JSX.Element {
  const { locale } = useTranslation();
  const state = useAppStore();
  const effectivePinnedTaskIds = pinnedTaskIds ?? state.pinnedTaskIds;
  const effectivePinnedHideoutTargets = pinnedHideoutTargets ?? state.pinnedHideoutTargets;
  const effectivePinnedCraftIds = pinnedCraftIds ?? state.pinnedCraftIds;
  const effectiveRepeatables = repeatableTasks ?? state.repeatableTasks;
  const effectiveInventoryStacks = inventoryStacks ?? state.inventoryStacks;
  const effectiveProfile = activeProfile ?? state.activeProfile;
  const effectiveRecapEvents = recapEvents ?? state.recapEvents;
  const prestige = effectiveProfile?.prestige;
  const prestigeLevel = effectiveProfile?.prestigeLevel ?? prestige?.currentLevel ?? 0;
  const prestigeMaxLevel = prestige?.maxLevel ?? prestige?.allTiers?.length ?? 0;
  const nextTier = prestige?.nextTier;
  const prestigeAllTiers = useMemo(
    () => [...(prestige?.allTiers ?? [])].sort((a, b) => a.level - b.level),
    [prestige?.allTiers]
  );
  const prestigeBadge = (
    <span class="nrc-tag nrc-gold-text">
      {prestige?.currentIconUrl ? (
        <img src={prestige.currentIconUrl} width={20} height={20} alt="" />
      ) : (
        "★"
      )}{" "}
      {prestigeMaxLevel > 0
        ? t("overview.prestigeLevelOfMax", { level: prestigeLevel, max: prestigeMaxLevel })
        : t("overview.prestigeLevel", { level: prestigeLevel })}
    </span>
  );
  const leagueRankBadge =
    effectiveProfile?.leagueRank != null ? (
      <span class="nrc-tag nrc-tag-kappa nrc-mono nrc-league-rank-pill">
        {effectiveProfile.leagueRankName?.trim()
          ? effectiveProfile.leagueMaxRank != null
            ? `${effectiveProfile.leagueRankName.trim()} (${formatNumber(effectiveProfile.leagueRank, locale)}/${formatNumber(effectiveProfile.leagueMaxRank, locale)})`
            : `${effectiveProfile.leagueRankName.trim()} (#${formatNumber(effectiveProfile.leagueRank, locale)})`
          : effectiveProfile.leagueMaxRank != null
            ? t("overview.leagueRankOfMax", {
                rank: formatNumber(effectiveProfile.leagueRank, locale),
                max: formatNumber(effectiveProfile.leagueMaxRank, locale),
              })
            : t("overview.leagueRank", {
                rank: formatNumber(effectiveProfile.leagueRank, locale),
              })}
      </span>
    ) : null;
  const skills = useMemo(() => {
    const cards = skillGroups.map((group) => ({
      name: group.skillName,
      id: group.skillId,
      current: group.currentLevel,
      tasks: group.requirements,
      targets: [] as { label: string; level: number; areaType?: number }[],
    }));
    // Hideout sends a localized display label without a skill ID.
    for (const area of hideoutProgress?.areas ?? []) {
      const stages = new Map(area.upcomingStages.map((stage) => [stage.level, stage]));
      if (area.nextStage) stages.set(area.nextStage.level, area.nextStage);
      for (const stage of stages.values()) {
        for (const req of stage.requirements) {
          if (req.kind.toLowerCase() !== "skill" || !req.required) continue;
          const name = req.display.replace(/\s+\S+\s+\d+$/u, "").trim();
          let card = cards.find((c) => c.name.toLowerCase() === name.toLowerCase());
          if (!card) {
            card = { name, id: name, current: req.current ?? 0, tasks: [], targets: [] };
            cards.push(card);
          }
          card.targets.push({
            label: `${area.name} ${stage.level}`,
            level: req.required,
            areaType: area.type,
          });
        }
      }
    }
    for (const cond of nextTier?.conditions ?? []) {
      const label = cond.label.trim().toLowerCase();
      const card = cards.find(
        (c) => c.id.toLowerCase() === label || c.name.toLowerCase() === label
      );
      card?.targets.push({ label: nextTier?.name ?? "Prestige", level: cond.required });
    }
    return cards.filter((c) => c.tasks.length || c.targets.length);
  }, [skillGroups, hideoutProgress, nextTier]);

  const hasRepeatableExpiryTimer = useMemo(
    () =>
      effectiveRepeatables.some((repeatableTask) =>
        Boolean(repeatableTask.endTimeUnix && repeatableTask.endTimeUnix > 0)
      ),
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

  const kappaReadiness = useMemo(
    () =>
      computeKappaReadiness(
        taskIndex,
        statusMaps,
        state.traderStatusById,
        effectiveProfile?.level ?? 1,
        effectiveInventoryStacks
      ),
    [
      taskIndex,
      statusMaps,
      state.traderStatusById,
      effectiveProfile?.level,
      effectiveInventoryStacks,
    ]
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

  const { summary: achSummary, extraRarities: achExtraRarities } = useMemo(
    () => filterVisibleAchievements(achievementsProgress, state.showArchivedAchievements),
    [achievementsProgress, state.showArchivedAchievements]
  );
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
        const repeatableTask = effectiveRepeatables.find((r) => r.taskId === tid);
        if (repeatableTask) {
          list.push({
            taskId: repeatableTask.taskId,
            title: repeatableTask.title,
            traderId: repeatableTask.traderId,
            traderName: repeatableTask.traderName,
            traderColor: taskIndex.traderColorById.get(repeatableTask.traderId) ?? "#64748b",
            status: repeatableTask.status,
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

  const evaluatedRepeatables = useMemo(
    () =>
      evaluateRepeatableTasks(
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
  const watchedItems = useMemo(() => {
    if (!state.pinnedItemTpls.size) return [];
    const labels = buildItemLabelsByTpl(taskIndex, {
      repeatableTasks: effectiveRepeatables,
      loadout: state.loadout,
      hideoutProgress,
    });
    addCatalogLabels(labels, state.meta);
    return Array.from(state.pinnedItemTpls, (tpl) => ({
      tpl,
      label: labels.get(tpl.toLowerCase()) || tpl,
    }));
  }, [
    state.pinnedItemTpls,
    taskIndex,
    effectiveRepeatables,
    state.loadout,
    hideoutProgress,
    state.meta,
  ]);
  const pinnedAchievements = useMemo(() => {
    if (!state.pinnedAchievementIds.size) return [];
    const byLowerId = new Map(
      (achievementsProgress?.achievements ?? []).map((a) => [a.achievementId.toLowerCase(), a])
    );
    return Array.from(state.pinnedAchievementIds, (id) => {
      const entry = byLowerId.get(id.toLowerCase());
      return {
        achievementId: entry?.achievementId ?? id,
        name: entry?.name || id,
        isUnlocked: Boolean(entry?.isUnlocked),
        progressPercent: entry?.progressPercent ?? 0,
      };
    });
  }, [state.pinnedAchievementIds, achievementsProgress]);
  const totalPinnedCount =
    effectivePinnedTaskIds.size +
    effectivePinnedHideoutTargets.size +
    effectivePinnedCraftIds.size +
    watchedItems.length +
    pinnedAchievements.length;

  return (
    <div class="nrc-overview-tab">
      {/* 1. Top Campaign KPI Strip */}
      <div class="nrc-kpi-grid">
        <div class="nrc-kpi-card">
          <span class="nrc-kpi-label">
            {translateWithFallback(t, "overview.tasksCompleted", "Tasks Completed")}
          </span>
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
          <div class="nrc-kpi-submeta nrc-mono nrc-text-xs nrc-text-muted">
            <span>
              {formatNumber(Math.max(0, summary.total - summary.complete), locale)}{" "}
              {t("dashboard.remaining").toLowerCase()}
            </span>
          </div>
          <div class="nrc-kpi-actions">
            <button
              type="button"
              class="nrc-btn nrc-btn-xs"
              onClick={() => appStore.navigate({ view: "tasks", mode: "trader" })}
            >
              {t("dashboard.browseTasksBtn")}
            </button>
          </div>
        </div>

        <div class="nrc-kpi-card">
          <span class="nrc-kpi-label">
            {translateWithFallback(t, "overview.kappaProgress", "Kappa Progress")}
          </span>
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
                {kappaReadiness.levelRequired !== null &&
                  ` · ${t("common.levelShort", { level: kappaReadiness.playerLevel })}/${kappaReadiness.levelRequired}`}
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
          <div class="nrc-kpi-submeta nrc-mono nrc-text-xs">
            <span class="nrc-rarity-badge is-compact is-common">
              {t("achievements.rarityCommon")}: {achSummary.commonUnlocked}/{achSummary.commonTotal}
            </span>
            <span class="nrc-rarity-badge is-compact is-rare">
              {t("achievements.rarityRare")}: {achSummary.rareUnlocked}/{achSummary.rareTotal}
            </span>
            <span class="nrc-rarity-badge is-compact is-legendary">
              {t("achievements.rarityLegendary")}: {achSummary.legendaryUnlocked}/
              {achSummary.legendaryTotal}
            </span>
            {achExtraRarities.map((r) => (
              <span
                key={r.key}
                class={`nrc-rarity-badge is-compact is-${r.key === "seasonal" ? "seasonal" : "other"}`}
              >
                {r.display}: {r.unlocked}/{r.total}
              </span>
            ))}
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

      {/* 2. Story, XP Forecast & Prestige Bento Grid */}
      <div class="nrc-overview-bento">
        <StorylineSummaryCard
          storyIndex={state.storyIndex}
          storyStatus={state.storyStatus}
          spoilerMode={state.storySpoilerMode}
          locale={locale}
          t={t}
        />

        {/* 3. XP & Milestone Forecast */}
        <section class="nrc-forecast-card nrc-forecast-compact">
          <div class="nrc-forecast-head">
            <h3 class="nrc-section-heading">{t("dashboard.xpForecastTitle")}</h3>
          </div>
          <div class="nrc-forecast-head nrc-mono">
            <div class="nrc-tag-row">
              <strong>{t("common.levelShort", { level: xpForecast.currentLevel })}</strong>
              {prestigeLevel > 0 && prestigeBadge}
              {leagueRankBadge}
            </div>
            <span>
              {formatNumber(xpForecast.currentExperience, locale)}{" "}
              {xpForecast.xpToNextLevel > 0
                ? `/ ${formatNumber(xpForecast.nextLevelXp, locale)} XP`
                : t("dashboard.xpMaxLevel")}
            </span>
          </div>
          <div class="nrc-progress-track">
            <div class="nrc-progress-fill is-gold" style={{ width: `${levelPct}%` }} />
          </div>
          <div class="nrc-tag-row nrc-forecast-stats">
            <span class="nrc-tag nrc-tag-handin">
              {t("dashboard.readyTurnInXp")}: {xpForecast.readyTaskCount}{" "}
              {xpForecast.readyTaskCount === 1 ? "task" : "tasks"} (+
              {formatNumber(xpForecast.readyXp, locale)} XP)
            </span>
            <span class="nrc-tag nrc-tag-kappa">
              {t("status.inProgress")}: {xpForecast.inProgressTaskCount}{" "}
              {xpForecast.inProgressTaskCount === 1 ? "task" : "tasks"} (+
              {formatNumber(xpForecast.inProgressXp, locale)} XP →{" "}
              {t("common.levelShort", { level: xpForecast.projectedActiveLevel })})
            </span>
          </div>
          {xpForecast.milestones.length > 0 && (
            <div class="nrc-forecast-milestones">
              <span class="nrc-text-muted nrc-text-xs">{t("dashboard.milestonesCrossed")}</span>
              <div class="nrc-tag-row">
                {xpForecast.milestones.map((m) => {
                  const needsRepOrSpend =
                    m.kind === "trader_loyalty" && m.levelMet && !m.isUnlocked;
                  const tagClass = needsRepOrSpend
                    ? "nrc-tag-delay"
                    : m.scope === "ready"
                      ? "nrc-tag-synergy"
                      : "nrc-tag-kappa";
                  const statusSuffix = needsRepOrSpend
                    ? m.salesMet
                      ? translateWithFallback(t, "dashboard.milestoneNeedsRep", "Needs Rep")
                      : translateWithFallback(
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

        {/* 4. Prestige Progress */}
        {prestige && prestigeMaxLevel > 0 && (
          <section class="nrc-forecast-card nrc-prestige-card">
            <div class="nrc-forecast-head">
              <h3 class="nrc-section-heading">
                {translateWithFallback(t, "overview.prestigeProgress", "Prestige Progress")}
              </h3>
              {prestigeBadge}
            </div>
            {nextTier && (
              <>
                <div class="nrc-forecast-head">
                  <strong>{nextTier.name}</strong>
                  <span class="nrc-mono">
                    {nextTier.metCount} / {nextTier.totalCount}
                  </span>
                </div>
                {nextTier.conditions.map((c) => (
                  <div key={c.id} class="nrc-forecast-head nrc-text-sm">
                    <span class={c.isMet ? "nrc-ok-text" : "nrc-text-secondary"}>
                      {c.isMet ? "✓" : "○"} {c.label}
                    </span>
                    <span class="nrc-mono">
                      {formatNumber(c.current, locale)} / {formatNumber(c.required, locale)}
                    </span>
                  </div>
                ))}
              </>
            )}
            {prestigeAllTiers.length > 0 && (
              <div class="nrc-prestige-ladder">
                <details class="nrc-prestige-ladder-details">
                  <summary class="nrc-prestige-ladder-summary nrc-text-xs nrc-text-secondary">
                    {t("overview.prestigeAllTiersToggle", { count: prestigeAllTiers.length })}
                  </summary>
                  <div class="nrc-prestige-tier-list">
                    {prestigeAllTiers.map((tier) => {
                      const isEarned = tier.level <= prestigeLevel;
                      const tierRewards =
                        nextTier && tier.level === nextTier.level && nextTier.rewards?.length
                          ? nextTier.rewards
                          : tier.rewards;
                      return (
                        <div key={`detail-${tier.id}`} class="nrc-prestige-tier-row">
                          <div class="nrc-forecast-head nrc-text-sm">
                            <span
                              class={isEarned ? "nrc-ok-text" : ""}
                              style={{ display: "inline-flex", alignItems: "center", gap: "5px" }}
                            >
                              {tier.iconUrl && (
                                <img src={tier.iconUrl} width={14} height={14} alt="" />
                              )}
                              {isEarned ? "✓ " : "○ "}
                              <strong>
                                {tier.title || t("overview.prestigeLevel", { level: tier.level })}
                              </strong>
                            </span>
                            <span class="nrc-mono nrc-text-xs nrc-text-muted">
                              {t("overview.prestigeConditionCount", {
                                count: formatNumber(tier.conditionCount, locale),
                              })}
                            </span>
                          </div>
                          {tierRewards && tierRewards.length > 0 && (
                            <div class="nrc-tag-row">
                              {tierRewards.map((reward, rIdx) => {
                                const isSkillExp =
                                  reward.type.trim().toLowerCase() === "skill" ||
                                  /\bexp$/i.test((reward.label ?? "").trim());
                                const amountPrefix =
                                  reward.amount && reward.amount > 0
                                    ? isSkillExp
                                      ? `+${formatNumber(reward.amount, locale)} `
                                      : reward.amount > 1
                                        ? `${formatNumber(reward.amount, locale)}× `
                                        : ""
                                    : "";
                                return (
                                  <span key={`${tier.id}-r-${rIdx}`} class="nrc-tag is-compact">
                                    {amountPrefix}
                                    {reward.label}
                                  </span>
                                );
                              })}
                            </div>
                          )}
                        </div>
                      );
                    })}
                  </div>
                </details>
              </div>
            )}
          </section>
        )}
      </div>
      {/* 5. Skill Requirements */}
      {skills.length > 0 && (
        <section class="nrc-section-block">
          <h3 class="nrc-section-heading">
            {translateWithFallback(t, "overview.skillRequirements", "Skill Requirements")}
          </h3>
          <div class="nrc-skill-grid">
            {skills.map((card) => {
              const maxReq = Math.max(
                ...card.tasks.map((r) => r.requiredLevel),
                ...card.targets.map((r) => r.level)
              );
              const pct = clampPercent(card.current, maxReq, 100);
              return (
                <article key={card.id} class="nrc-kpi-card nrc-skill-card">
                  <div class="nrc-forecast-head">
                    <strong>{card.name}</strong>
                    <span class="nrc-mono">
                      {t("common.levelShort", { level: card.current })} / {maxReq}
                    </span>
                  </div>
                  <div class="nrc-progress-track is-thin">
                    <div
                      class={pct === 100 ? "nrc-progress-fill is-complete" : "nrc-progress-fill"}
                      style={{ width: `${pct}%` }}
                    />
                  </div>
                  <div class="nrc-tag-row">
                    {card.tasks.map((req) => {
                      const isMet = card.current >= req.requiredLevel;
                      return (
                        <button
                          type="button"
                          key={req.taskId + req.objectiveId}
                          class={`nrc-link-chip nrc-skill-chip is-task ${isMet ? "nrc-ok-text" : ""}`}
                          title={req.traderName}
                          onClick={() => appStore.openTaskDrawer(req.taskId)}
                        >
                          {isMet && "✓ "}
                          {req.taskTitle} · {t("common.levelShort", { level: req.requiredLevel })}
                        </button>
                      );
                    })}
                    {card.targets.map(({ label, level, areaType }) => {
                      const isMet = card.current >= level;
                      return areaType !== undefined ? (
                        <button
                          type="button"
                          key={areaType + label}
                          class={`nrc-link-chip nrc-skill-chip is-hideout ${isMet ? "nrc-ok-text" : ""}`}
                          onClick={() => appStore.openHideoutStation(areaType)}
                        >
                          {isMet && "✓ "}
                          {label} · {t("common.levelShort", { level })}
                        </button>
                      ) : (
                        <span key={label} class={`nrc-tag ${isMet ? "nrc-ok-text" : ""}`}>
                          {isMet && "✓ "}
                          {label} · {t("common.levelShort", { level })}
                        </span>
                      );
                    })}
                  </div>
                </article>
              );
            })}
          </div>
        </section>
      )}
      {/* 6. Operational Task Readiness Summary */}
      {evaluatedRepeatables.length > 0 && (
        <section class="nrc-forecast-card nrc-ops-summary-card">
          <div class="nrc-forecast-head">
            <h3 class="nrc-section-heading">
              {t("ops.cardTitle", { count: evaluatedRepeatables.length })}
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
            {evaluatedRepeatables.map((item) => {
              const repeatableTask = item.task;
              const traderColor =
                taskIndex.traderColorById.get(repeatableTask.traderId) ?? "#64748b";
              const traderName =
                repeatableTask.traderName ||
                (taskIndex.traderById.get(repeatableTask.traderId)?.name ??
                  repeatableTask.traderId);
              const expiry = formatUnlockCountdown(repeatableTask.endTimeUnix, nowUnix * 1000);
              const isPinned = effectivePinnedTaskIds.has(repeatableTask.taskId);
              const targetMapId = item.primaryMapId;
              const mapSynergyCount = targetMapId
                ? (item.synergyStoryCountByMapId[targetMapId] ?? item.synergyStoryTaskCount)
                : item.synergyStoryTaskCount;
              const targetMapName =
                (targetMapId ? taskIndex.mapById.get(targetMapId)?.name : null) ??
                item.synergyMapNames[0] ??
                targetMapId;
              const nonXpRewards = repeatableTask.rewards
                .filter((r) => r.type.trim().toLowerCase() !== "experience")
                .slice(0, 3);

              return (
                <div
                  key={repeatableTask.taskId}
                  class={`nrc-ops-row ${item.isInstantTurnIn ? "is-instant" : ""}`}
                >
                  <div class="nrc-ops-row-top">
                    <div class="nrc-ops-row-title-wrap">
                      <span class="nrc-trader-dot" style={{ backgroundColor: traderColor }} />
                      <RepeatableCategoryBadge category={repeatableTask.category} compact />
                      <button
                        type="button"
                        class="nrc-link-btn nrc-ops-title"
                        onClick={() =>
                          appStore.openOperationalTask(
                            repeatableTask.traderId,
                            repeatableTask.taskId
                          )
                        }
                      >
                        {repeatableTask.title}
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
                      <TaskStatusBadge status={repeatableTask.status} compact />
                      <PinTaskButton taskId={repeatableTask.taskId} pinned={isPinned} compact />
                    </div>
                  </div>

                  <div class="nrc-ops-row-meta nrc-mono">
                    {item.isExpiringSoon && expiry ? (
                      <span class="nrc-ops-expiring-pill">
                        {t("ops.expiringSoon", { duration: expiry })}
                      </span>
                    ) : expiry ? (
                      <span class="nrc-delay-pill">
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
                    {repeatableTask.xpReward > 0 && (
                      <span class="nrc-ok-text">
                        {t("repeatable.xpReward", {
                          xp: formatNumber(repeatableTask.xpReward, locale),
                        })}
                      </span>
                    )}
                  </div>

                  {nonXpRewards.length > 0 && (
                    <div class="nrc-ops-row-rewards">
                      {nonXpRewards.map((r, idx) => {
                        const disp = formatRewardDisplay(r, locale);
                        const amt = formatRewardAmount(r, locale);
                        return (
                          <span key={`${repeatableTask.taskId}-r-${idx}`} class="nrc-tag">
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

      {/* 7. Pinned Goals & Recent Activity */}
      <div class="nrc-command-center-grid nrc-overview-bottom-grid" style={{ alignItems: "start" }}>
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
              {watchedItems.length > 0 && (
                <>
                  <div class="nrc-overview-pinned-subhead">
                    {translateWithFallback(t, "items.watched", "Watched Items")} (
                    {watchedItems.length})
                  </div>
                  {watchedItems.map(({ tpl, label }) => (
                    <div key={tpl} class="nrc-mini-row">
                      <button
                        type="button"
                        class="nrc-btn nrc-btn-xs nrc-mini-row-title"
                        onClick={() => appStore.openItemInStash(tpl)}
                      >
                        {label}
                      </button>
                      <button
                        type="button"
                        class="nrc-global-unpin-btn"
                        aria-label={t("globalLoot.unpinAria", { target: label })}
                        title={t("globalLoot.unpinAria", { target: label })}
                        onClick={() => appStore.togglePinnedItem(tpl)}
                      >
                        ×
                      </button>
                    </div>
                  ))}
                </>
              )}
              {pinnedAchievements.length > 0 && (
                <>
                  <div class="nrc-overview-pinned-subhead">
                    {t("dashboard.achievementsSummaryLabel")} ({pinnedAchievements.length})
                  </div>
                  {pinnedAchievements.map((ach) => (
                    <div
                      key={ach.achievementId}
                      role="button"
                      tabIndex={0}
                      class="nrc-mini-row"
                      onClick={() => appStore.openAchievementInDossier(ach.achievementId)}
                      onKeyDown={(e) => {
                        if (e.key === "Enter" || e.key === " ") {
                          e.preventDefault();
                          appStore.openAchievementInDossier(ach.achievementId);
                        }
                      }}
                    >
                      <span class="nrc-mini-row-title">{ach.name}</span>
                      {ach.isUnlocked ? (
                        <span class="nrc-status-badge is-complete is-compact">
                          {t("achievements.statusUnlocked")}
                        </span>
                      ) : ach.progressPercent > 0 ? (
                        <span class="nrc-mono nrc-text-xs nrc-text-muted">
                          {Math.round(ach.progressPercent)}%
                        </span>
                      ) : null}
                      <button
                        type="button"
                        class="nrc-global-unpin-btn"
                        aria-label={t("globalLoot.unpinAria", { target: ach.name })}
                        title={t("globalLoot.unpinAria", { target: ach.name })}
                        onClick={(e) => {
                          e.stopPropagation();
                          appStore.togglePinnedAchievement(ach.achievementId);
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
                {translateWithFallback(t, "recap.activityHeading", "Recent Activity")}
              </h3>
              <button
                type="button"
                class="nrc-btn nrc-btn-xs"
                onClick={() => appStore.clearRecapEvents()}
              >
                {t("recap.clear")}
              </button>
            </div>
            <div style={{ maxHeight: "18rem", overflowY: "auto" }}>
              <RecapEventList
                events={recentRecapEvents}
                taskIndex={taskIndex}
                onOpenTask={(taskId) => appStore.openTaskDrawer(taskId)}
                compact
              />
            </div>
          </section>
        )}
      </div>
    </div>
  );
}
