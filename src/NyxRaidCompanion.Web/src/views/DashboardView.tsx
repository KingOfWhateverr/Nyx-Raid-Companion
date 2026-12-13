import type { JSX } from "preact";
import { useMemo, useState } from "preact/hooks";
import { GlobalPinnedLootPanel } from "../components/GlobalPinnedLootPanel";
import { IconAlert, IconClose } from "../components/Icons";
import { formatTaskInventoryActionLabel } from "../components/LiveAlertsBar";
import { RaidPrepPanel } from "../components/RaidPrepPanel";
import { analyzeTaskInventory, findHandInReadyObjectives } from "../domain/liveLoadout";
import { buildXpMilestoneForecast } from "../domain/progressionIntel";
import { rankRecommendedRaidMaps } from "../domain/raidPrep";
import {
  type BuiltTaskIndex,
  getTaskStatus,
  isNonRaidMapId,
  isTaskActiveStatus,
  type LiveStatusMaps,
  normalizeMapBucketId,
} from "../domain/taskIndex";
import { formatNumber } from "../i18n";
import { useTranslation } from "../i18n/useTranslation";
import type { DashboardTab, DossierTab, StashTab } from "../state/router";
import { appStore, useAppStore } from "../state/store";
import type {
  HideoutProgressResponseDto,
  RequiredItemInventoryStackDto,
  SkillProgressGroupDto,
  TaskStatusTraderInfoDto,
} from "../types/api";
import { TaskStatus } from "../types/api";
import { AchievementsTab } from "./dashboard/AchievementsTab";
import { DashboardOverviewTab } from "./dashboard/DashboardOverviewTab";
import { clampPercent } from "./dashboard/dashboardUtils";
import { GunsmithTab } from "./dashboard/GunsmithTab";
import { HideoutTab } from "./dashboard/HideoutTab";
import { RequiredItemsTab } from "./dashboard/RequiredItemsTab";
import { SkillsTab } from "./dashboard/SkillsTab";
import { TradersKappaTab } from "./dashboard/TradersKappaTab";

export type DashboardMode = "raid-prep" | "stash" | "dossier";

interface DashboardViewProps {
  mode?: DashboardMode;
  tab: DashboardTab;
  taskIndex: BuiltTaskIndex;
  statusMaps: LiveStatusMaps;
  traderStatusById: Map<string, TaskStatusTraderInfoDto>;
  inventoryStacks: readonly RequiredItemInventoryStackDto[];
  hideoutProgress: HideoutProgressResponseDto | null;
  skillGroups: readonly SkillProgressGroupDto[];
}

export function DashboardView({
  mode = "raid-prep",
  tab,
  taskIndex,
  statusMaps,
  traderStatusById,
  inventoryStacks,
  hideoutProgress,
  skillGroups,
}: DashboardViewProps): JSX.Element {
  const { locale, t } = useTranslation();
  const state = useAppStore();
  const [includeAvailableInPrep, setIncludeAvailableInPrep] = useState(false);

  const stashTabs: Array<{ id: StashTab; label: string }> = [
    { id: "items", label: t("dashboard.tabItems") },
    { id: "hideout", label: t("dashboard.tabHideout") },
    { id: "gunsmith", label: t("dashboard.tabGunsmith") },
  ];

  const dossierTabs: Array<{ id: DossierTab; label: string }> = [
    { id: "overview", label: t("dashboard.tabOverview") },
    { id: "kappa", label: t("dashboard.tabTradersKappa") },
    { id: "skills", label: t("dashboard.tabSkills") },
    { id: "achievements", label: t("dashboard.tabAchievements") },
  ];

  const dossierSummary = useMemo(() => {
    let activeCount = 0;
    let readyTurnInCount = 0;
    let kappaTotal = 0;
    let kappaComplete = 0;

    for (const q of taskIndex.allTasks) {
      const status = getTaskStatus(q.taskId, statusMaps);
      if (isTaskActiveStatus(status)) {
        activeCount++;
      }
      if (status === TaskStatus.AvailableForFinish) {
        readyTurnInCount++;
      }
      if (taskIndex.kappaRequiredIds.has(q.taskId)) {
        kappaTotal++;
        if (status === TaskStatus.Success) {
          kappaComplete++;
        }
      }
    }

    return { activeCount, readyTurnInCount, kappaTotal, kappaComplete };
  }, [taskIndex, statusMaps]);

  const xpForecast = useMemo(
    () =>
      buildXpMilestoneForecast({
        level: state.activeProfile?.level ?? 1,
        experience: state.activeProfile?.experience ?? 0,
        pmcLevelCumulativeXp: state.meta?.pmcLevelCumulativeXp ?? null,
        taskIndex,
        statusMaps,
        repeatableTasks: state.repeatableTasks,
      }),
    [
      state.activeProfile,
      state.meta?.pmcLevelCumulativeXp,
      taskIndex,
      statusMaps,
      state.repeatableTasks,
    ]
  );

  const handInSummary = useMemo(
    () =>
      findHandInReadyObjectives(taskIndex, statusMaps, inventoryStacks, state.loadout, {
        repeatableTasks: state.repeatableTasks,
      }),
    [taskIndex, statusMaps, inventoryStacks, state.loadout, state.repeatableTasks]
  );

  const taskInventory = useMemo(
    () => analyzeTaskInventory(state.loadout, taskIndex, statusMaps, state.repeatableTasks),
    [state.loadout, taskIndex, statusMaps, state.repeatableTasks]
  );

  const rankedMaps = useMemo(
    () =>
      rankRecommendedRaidMaps(taskIndex, statusMaps, {
        pinnedTaskIds: state.pinnedTaskIds,
        repeatableTasks: state.repeatableTasks,
        includeAvailable: includeAvailableInPrep,
        pinnedOnly: false,
      }),
    [taskIndex, statusMaps, state.pinnedTaskIds, state.repeatableTasks, includeAvailableInPrep]
  );

  const raidMaps = useMemo(
    () => taskIndex.maps.filter((m) => !m.isSynthetic && !isNonRaidMapId(m.mapId)),
    [taskIndex.maps]
  );
  const normalizedSelectedMap = normalizeMapBucketId(state.route.map);
  const validSelectedMap = normalizedSelectedMap
    ? (raidMaps.find((m) => m.mapId.toLowerCase() === normalizedSelectedMap.toLowerCase())?.mapId ??
      null)
    : null;
  const effectiveRaidPrepMapId =
    validSelectedMap ?? rankedMaps[0]?.mapId ?? raidMaps[0]?.mapId ?? null;

  if (mode === "raid-prep") {
    const levelPct = clampPercent(Math.round(xpForecast.currentLevelProgress01 * 100), 100);
    const achSummary = state.achievementsProgress?.summary ?? { total: 0, unlocked: 0 };
    const handInCount = Math.max(dossierSummary.readyTurnInCount, handInSummary.alerts.length);
    const hasPouchRisk =
      taskInventory.atRiskCount > 0 &&
      taskInventory.riskSignature !== state.dismissedTaskRaidSignature;
    const readyCrafts = (hideoutProgress?.activeCrafts ?? []).filter((c) => c.isReadyToCollect);
    const showBetweenRaidStrip =
      handInSummary.alerts.length > 0 || hasPouchRisk || readyCrafts.length > 0;
    const hasPinnedLoot =
      state.pinnedTaskIds.size > 0 ||
      state.pinnedHideoutTargets.size > 0 ||
      state.pinnedCraftIds.size > 0;

    return (
      <div class="nrc-dashboard-view nrc-raidprep-workspace-view">
        {/* 1. Slim 1-line Dossier Strip */}
        <div class="nrc-dossier-strip">
          <div class="nrc-dossier-strip-xp">
            <strong class="nrc-mono">
              {t("common.levelShort", { level: xpForecast.currentLevel })}
            </strong>
            <div
              class="nrc-progress-track nrc-dossier-xp-track"
              title={
                xpForecast.xpToNextLevel > 0
                  ? t("dashboard.xpToNext", {
                      xp: formatNumber(xpForecast.xpToNextLevel, locale),
                      level: xpForecast.currentLevel + 1,
                    })
                  : t("dashboard.xpMaxLevel")
              }
            >
              <div class="nrc-progress-fill is-gold" style={{ width: `${levelPct}%` }} />
            </div>
            <span class="nrc-mono nrc-text-xs nrc-text-muted">
              {xpForecast.xpToNextLevel > 0
                ? t("dashboard.xpToNext", {
                    xp: formatNumber(xpForecast.xpToNextLevel, locale),
                    level: xpForecast.currentLevel + 1,
                  })
                : t("dashboard.xpMaxLevel")}
            </span>
          </div>

          <button
            type="button"
            class="nrc-btn nrc-btn-xs nrc-dossier-stat-btn"
            onClick={() => appStore.setView("tasks")}
          >
            <span>{t("dashboard.activeSummary", { count: dossierSummary.activeCount })}</span>
            {handInCount > 0 && (
              <span class="nrc-tag nrc-tag-handin is-compact">
                {t("handIn.readyLabel")}: {formatNumber(handInCount, locale)}
              </span>
            )}
          </button>

          <button
            type="button"
            class="nrc-btn nrc-btn-xs nrc-dossier-stat-btn"
            onClick={() => appStore.setDashboardTab("kappa")}
          >
            <span>{t("common.kappa")}</span>
            <strong class="nrc-mono">
              {formatNumber(dossierSummary.kappaComplete, locale)}/
              {formatNumber(dossierSummary.kappaTotal, locale)}
            </strong>
          </button>

          <button
            type="button"
            class="nrc-btn nrc-btn-xs nrc-dossier-stat-btn"
            onClick={() => appStore.setDashboardTab("achievements")}
          >
            <span>{t("dashboard.achievementsSummaryLabel")}</span>
            <strong class="nrc-mono">
              {formatNumber(achSummary.unlocked, locale)}/{formatNumber(achSummary.total, locale)}
            </strong>
          </button>

          {state.cashBalances !== null && (
            <div class="nrc-dossier-cash nrc-mono" style={{ fontVariantNumeric: "tabular-nums" }}>
              <span>₽{formatNumber(state.cashBalances.rub, locale)}</span>
              <span>${formatNumber(state.cashBalances.usd, locale)}</span>
              <span>€{formatNumber(state.cashBalances.eur, locale)}</span>
            </div>
          )}
        </div>

        {/* 2. Conditional Between-Raid Action Strip */}
        {showBetweenRaidStrip && (
          <div class="nrc-between-raid-strip">
            {handInSummary.alerts.length > 0 && (
              <div class="nrc-between-raid-group is-handin">
                <span class="nrc-tag nrc-tag-handin">{t("handIn.readyLabel")}</span>
                <div class="nrc-tag-row">
                  {handInSummary.alerts.slice(0, 6).map((alert) => {
                    const canOpen = !alert.isRepeatable && taskIndex.taskById.has(alert.taskId);
                    return canOpen ? (
                      <button
                        key={alert.id}
                        type="button"
                        class="nrc-link-chip"
                        onClick={() => appStore.openTaskDrawer(alert.taskId)}
                      >
                        {alert.taskTitle} · {alert.itemLabel}
                      </button>
                    ) : (
                      <span key={alert.id} class="nrc-tag">
                        {alert.taskTitle} · {alert.itemLabel}
                      </span>
                    );
                  })}
                </div>
              </div>
            )}

            {hasPouchRisk && (
              <div class="nrc-between-raid-group is-pouch-risk" role="alert">
                <span class="nrc-live-alert-title">
                  <IconAlert size={14} />
                  <strong>
                    {t("alert.questPouchTitle", { count: taskInventory.atRiskCount })}
                  </strong>
                </span>
                <div class="nrc-tag-row">
                  {taskInventory.raidItems.map((item) => {
                    const primaryTask = item.linkedTasks[0] ?? null;
                    return (
                      <span
                        key={item.itemId || item.templateId}
                        class={`nrc-tag nrc-live-alert-action is-${item.recommendedAction}`}
                      >
                        {item.label} ·{" "}
                        {formatTaskInventoryActionLabel(
                          item.recommendedAction,
                          primaryTask,
                          t,
                          true
                        )}
                      </span>
                    );
                  })}
                </div>
                <button
                  type="button"
                  class="nrc-btn nrc-btn-xs nrc-live-alert-dismiss"
                  onClick={() => appStore.dismissTaskRaidWarning(taskInventory.riskSignature)}
                >
                  <IconClose size={12} />
                  <span>{t("alert.dismiss")}</span>
                </button>
              </div>
            )}

            {readyCrafts.length > 0 && (
              <div class="nrc-between-raid-group is-crafts">
                <span class="nrc-status-badge is-complete is-compact">
                  {t("hideout.readyToCollect")} ({formatNumber(readyCrafts.length, locale)})
                </span>
                <div class="nrc-tag-row">
                  {readyCrafts.slice(0, 5).map((craft, idx) => (
                    <button
                      key={`${craft.recipeId}-${idx}`}
                      type="button"
                      class="nrc-link-chip is-craft is-ready"
                      onClick={() => appStore.setDashboardTab("hideout")}
                    >
                      {craft.productLabel}
                      {craft.count > 1 ? ` ×${formatNumber(craft.count, locale)}` : ""}
                    </button>
                  ))}
                </div>
              </div>
            )}
          </div>
        )}

        {/* 3. Ranked Map Selector Strip */}
        <div
          class="nrc-raidprep-map-strip nrc-raidprep-ranked-strip"
          role="group"
          aria-label={t("dashboard.raidPrepMapStripAria")}
        >
          {rankedMaps.map((rec) => {
            const isActive = rec.mapId === effectiveRaidPrepMapId;
            const isDimmed =
              rec.activeTaskCount === 0 &&
              rec.availableTaskCount === 0 &&
              rec.repeatableTaskCount === 0;

            return (
              <button
                key={rec.mapId}
                type="button"
                class={`nrc-raidprep-map-pill ${isActive ? "is-active" : ""} ${isDimmed ? "is-dimmed" : ""}`}
                aria-pressed={isActive}
                onClick={() => appStore.selectMap(rec.mapId)}
              >
                {rec.bannerUrl && (
                  <img
                    class="nrc-raidprep-map-thumb"
                    src={rec.bannerUrl}
                    alt=""
                    loading="lazy"
                    onError={(e) => {
                      (e.currentTarget as HTMLImageElement).style.display = "none";
                    }}
                  />
                )}
                <span class="nrc-raidprep-map-name">{rec.mapName}</span>
                <span class="nrc-raidprep-map-badges nrc-mono">
                  {rec.activeTaskCount > 0 && (
                    <span class="nrc-badge-active">
                      {t("maps.activeBadge", { count: rec.activeTaskCount })}
                    </span>
                  )}
                  {rec.availableTaskCount > 0 && (
                    <span class="nrc-badge-avail">
                      {t("maps.availBadge", { count: rec.availableTaskCount })}
                    </span>
                  )}
                  {rec.pinnedTaskCount > 0 && (
                    <span class="nrc-map-pin-pill">
                      {t("pin.countBadge", { count: rec.pinnedTaskCount })}
                    </span>
                  )}
                  {rec.synergyCount > 0 && (
                    <span class="nrc-ok-text">
                      {t("maps.recSynergies", { count: rec.synergyCount })}
                    </span>
                  )}
                  {rec.repeatableTaskCount > 0 && (
                    <span class="nrc-badge-rep">
                      {t("repeatable.countBadge", { count: rec.repeatableTaskCount })}
                    </span>
                  )}
                </span>
              </button>
            );
          })}
        </div>

        {/* 4. 2-Column Tactical Workspace: RaidPrepPanel + GlobalPinnedLootPanel */}
        <div
          class="nrc-dashboard-body nrc-raidprep-workspace"
          style={
            hasPinnedLoot
              ? {
                  display: "grid",
                  gridTemplateColumns: "minmax(0, 1fr) minmax(300px, 420px)",
                  gap: "14px",
                  alignItems: "start",
                }
              : undefined
          }
        >
          <RaidPrepPanel
            taskIndex={taskIndex}
            statusMaps={statusMaps}
            inventoryStacks={inventoryStacks}
            selectedMapId={effectiveRaidPrepMapId}
            includeAvailable={includeAvailableInPrep}
            onIncludeAvailableChange={setIncludeAvailableInPrep}
            pinnedOnly={state.raidPrepPinnedOnly}
            onPinnedOnlyChange={(v) => appStore.setRaidPrepPinnedOnly(v)}
            hideMapStrip
          />
          <GlobalPinnedLootPanel
            taskIndex={taskIndex}
            statusMaps={statusMaps}
            inventoryStacks={inventoryStacks}
            hideoutProgress={hideoutProgress}
          />
        </div>
      </div>
    );
  }

  if (mode === "stash") {
    const activeStashTab: StashTab = tab === "hideout" || tab === "gunsmith" ? tab : "items";

    return (
      <div class="nrc-dashboard-view">
        <div class="nrc-subtabs" role="tablist" aria-label={t("stash.tabsAria")}>
          {stashTabs.map((item) => (
            <button
              key={item.id}
              type="button"
              role="tab"
              aria-selected={activeStashTab === item.id}
              class={`nrc-subtab ${activeStashTab === item.id ? "is-active" : ""}`}
              onClick={() => appStore.setDashboardTab(item.id)}
            >
              {item.label}
            </button>
          ))}
        </div>

        <div class="nrc-dashboard-body">
          {activeStashTab === "items" && (
            <RequiredItemsTab
              taskIndex={taskIndex}
              statusMaps={statusMaps}
              inventoryStacks={inventoryStacks}
              hideoutProgress={hideoutProgress}
              locale={locale}
              t={t}
            />
          )}
          {activeStashTab === "hideout" && (
            <HideoutTab
              hideoutProgress={hideoutProgress}
              taskIndex={taskIndex}
              statusMaps={statusMaps}
              locale={locale}
              t={t}
            />
          )}
          {activeStashTab === "gunsmith" && (
            <GunsmithTab
              taskIndex={taskIndex}
              statusMaps={statusMaps}
              inventoryStacks={inventoryStacks}
              categoryCounts={state.categoryCounts}
              t={t}
            />
          )}
        </div>
      </div>
    );
  }

  const activeDossierTab: DossierTab =
    tab === "kappa" || tab === "skills" || tab === "achievements" ? tab : "overview";

  return (
    <div class="nrc-dashboard-view">
      <div class="nrc-subtabs" role="tablist" aria-label={t("dossier.tabsAria")}>
        {dossierTabs.map((item) => (
          <button
            key={item.id}
            type="button"
            role="tab"
            aria-selected={activeDossierTab === item.id}
            class={`nrc-subtab ${activeDossierTab === item.id ? "is-active" : ""}`}
            onClick={() => appStore.setDashboardTab(item.id)}
          >
            {item.label}
          </button>
        ))}
      </div>

      <div class="nrc-dashboard-body">
        {activeDossierTab === "overview" && (
          <DashboardOverviewTab
            taskIndex={taskIndex}
            statusMaps={statusMaps}
            pmcLevelCumulativeXp={state.meta?.pmcLevelCumulativeXp ?? null}
            activeProfile={state.activeProfile}
            repeatableTasks={state.repeatableTasks}
            pinnedTaskIds={state.pinnedTaskIds}
            pinnedHideoutTargets={state.pinnedHideoutTargets}
            pinnedCraftIds={state.pinnedCraftIds}
            hideoutProgress={hideoutProgress}
            inventoryStacks={inventoryStacks}
            loadout={state.loadout}
            recapEvents={state.recapEvents}
            achievementsProgress={state.achievementsProgress}
            selectedMapId={state.route.map}
            t={t}
          />
        )}
        {activeDossierTab === "kappa" && (
          <TradersKappaTab
            taskIndex={taskIndex}
            statusMaps={statusMaps}
            traderStatusById={traderStatusById}
            pinnedTaskIds={state.pinnedTaskIds}
            t={t}
          />
        )}
        {activeDossierTab === "skills" && (
          <SkillsTab skillGroups={skillGroups} statusMaps={statusMaps} locale={locale} t={t} />
        )}
        {activeDossierTab === "achievements" && (
          <AchievementsTab
            achievementsProgress={state.achievementsProgress}
            taskIndex={taskIndex}
            locale={locale}
            t={t}
          />
        )}
      </div>
    </div>
  );
}
