import type { JSX } from "preact";
import { useEffect, useMemo, useRef } from "preact/hooks";
import { GlobalPinnedLootPanel } from "../components/GlobalPinnedLootPanel";
import { IconAlert, IconClose, IconLock } from "../components/Icons";
import { formatTaskInventoryActionLabel } from "../components/LiveAlertsBar";
import { RaidPrepPanel } from "../components/RaidPrepPanel";
import { analyzeTaskInventory, findHandInReadyObjectives } from "../domain/liveLoadout";
import { buildLockedMapUnlockMap, rankRecommendedRaidMaps } from "../domain/raidPrep";
import {
  buildSquadMapSummary,
  filterSquadMembers,
  getTeammateColor,
  MAX_SQUAD_MEMBERS,
} from "../domain/squadIntel";
import {
  type BuiltTaskIndex,
  isNonRaidMapId,
  type LiveStatusMaps,
  normalizeMapBucketId,
} from "../domain/taskIndex";
import { formatNumber, translateWithFallback as tr } from "../i18n";
import { useTranslation } from "../i18n/useTranslation";
import type { DashboardTab, DossierTab, StashTab } from "../state/router";
import { appStore, useAppStore } from "../state/store";
import type {
  HideoutProgressResponseDto,
  RequiredItemInventoryStackDto,
  SkillProgressGroupDto,
  TaskStatusTraderInfoDto,
} from "../types/api";
import { AchievementsTab } from "./dashboard/AchievementsTab";
import { CraftingTab } from "./dashboard/CraftingTab";
import { GunsmithTab } from "./dashboard/GunsmithTab";
import { HideoutTab } from "./dashboard/HideoutTab";
import { OverviewTab } from "./dashboard/OverviewTab";
import { RequiredItemsTab } from "./dashboard/RequiredItemsTab";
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
  const includeAvailableInPrep = state.includeAvailableInPrep;

  const stashTabs: Array<{ id: StashTab; label: string }> = [
    { id: "items", label: t("dashboard.tabItems") },
    { id: "hideout", label: t("dashboard.tabHideout") },
    { id: "crafting", label: tr(t, "dashboard.tabCrafting", "Crafting") },
    { id: "gunsmith", label: t("dashboard.tabGunsmith") },
  ];

  const dossierTabs: Array<{ id: DossierTab; label: string }> = [
    { id: "overview", label: t("dashboard.tabOverview") },
    { id: "kappa", label: t("dashboard.tabTradersKappa") },
    { id: "achievements", label: t("dashboard.tabAchievements") },
  ];

  const isRaidPrepMode = mode === "raid-prep";
  const mapStripRef = useRef<HTMLDivElement>(null);

  const handInSummary = useMemo(
    () =>
      isRaidPrepMode
        ? findHandInReadyObjectives(taskIndex, statusMaps, inventoryStacks, state.loadout, {
            repeatableTasks: state.repeatableTasks,
          })
        : null,
    [isRaidPrepMode, taskIndex, statusMaps, inventoryStacks, state.loadout, state.repeatableTasks]
  );

  const taskInventory = useMemo(
    () =>
      isRaidPrepMode
        ? analyzeTaskInventory(state.loadout, taskIndex, statusMaps, state.repeatableTasks)
        : null,
    [isRaidPrepMode, state.loadout, taskIndex, statusMaps, state.repeatableTasks]
  );

  const rankedMaps = useMemo(
    () =>
      isRaidPrepMode
        ? rankRecommendedRaidMaps(taskIndex, statusMaps, {
            pinnedTaskIds: state.pinnedTaskIds,
            repeatableTasks: state.repeatableTasks,
            includeAvailable: includeAvailableInPrep,
            pinnedOnly: state.raidPrepPinnedOnly,
            storyIndex: state.storyIndex,
            storyStatus: state.storyStatus,
          })
        : [],
    [
      isRaidPrepMode,
      taskIndex,
      statusMaps,
      state.pinnedTaskIds,
      state.repeatableTasks,
      includeAvailableInPrep,
      state.raidPrepPinnedOnly,
      state.storyIndex,
      state.storyStatus,
    ]
  );

  const availableTeammates = useMemo(
    () =>
      isRaidPrepMode
        ? state.profiles
            .filter(
              (p) =>
                p.profileId &&
                p.profileId.trim().toLowerCase() !== state.selectedProfileId.trim().toLowerCase()
            )
            .sort(
              (a, b) =>
                Number(Boolean(b.isOnline)) - Number(Boolean(a.isOnline)) ||
                (a.nickname || a.profileId).localeCompare(b.nickname || b.profileId)
            )
        : [],
    [isRaidPrepMode, state.profiles, state.selectedProfileId]
  );

  const validTeammateIdsLower = useMemo(
    () => new Set(availableTeammates.map((p) => p.profileId.trim().toLowerCase())),
    [availableTeammates]
  );

  const activeSquadIds = useMemo(
    () =>
      state.squadProfileIds.filter((id) => {
        const lower = id.trim().toLowerCase();
        if (!lower || lower === state.selectedProfileId.trim().toLowerCase()) return false;
        return state.profiles.length === 0 || validTeammateIdsLower.has(lower);
      }),
    [state.squadProfileIds, state.selectedProfileId, state.profiles.length, validTeammateIdsLower]
  );

  const selectedSquadSet = useMemo(
    () => new Set(activeSquadIds.map((id) => id.trim().toLowerCase())),
    [activeSquadIds]
  );

  const squadMapSummary = useMemo(
    () =>
      isRaidPrepMode
        ? buildSquadMapSummary(filterSquadMembers(state.squadProgress, activeSquadIds))
        : buildSquadMapSummary(null),
    [isRaidPrepMode, state.squadProgress, activeSquadIds]
  );

  const displayedRankedMaps = useMemo(() => {
    if (
      !isRaidPrepMode ||
      selectedSquadSet.size === 0 ||
      state.squadMapSort !== "squad_overlap" ||
      squadMapSummary.byMapId.size === 0
    ) {
      return rankedMaps;
    }
    const baseRankById = new Map(rankedMaps.map((m, idx) => [m.mapId, idx]));
    return [...rankedMaps].sort((a, b) => {
      const sa = squadMapSummary.byMapId.get(a.mapId);
      const sb = squadMapSummary.byMapId.get(b.mapId);
      const myA =
        a.activeTaskCount +
        (includeAvailableInPrep ? a.availableTaskCount : 0) +
        a.repeatableTaskCount +
        (a.storyCount ?? 0);
      const myB =
        b.activeTaskCount +
        (includeAvailableInPrep ? b.availableTaskCount : 0) +
        b.repeatableTaskCount +
        (b.storyCount ?? 0);
      const totalA = myA + (sa?.totalTaskAssignments ?? 0);
      const totalB = myB + (sb?.totalTaskAssignments ?? 0);
      if (totalB !== totalA) return totalB - totalA;
      const memDiff = (sb?.memberCount ?? 0) - (sa?.memberCount ?? 0);
      if (memDiff !== 0) return memDiff;
      return (baseRankById.get(a.mapId) ?? 0) - (baseRankById.get(b.mapId) ?? 0);
    });
  }, [
    isRaidPrepMode,
    selectedSquadSet.size,
    state.squadMapSort,
    squadMapSummary,
    rankedMaps,
    includeAvailableInPrep,
  ]);

  const raidMaps = useMemo(
    () =>
      isRaidPrepMode
        ? taskIndex.maps.filter((m) => !m.isSynthetic && !isNonRaidMapId(m.mapId))
        : [],
    [isRaidPrepMode, taskIndex.maps]
  );
  const normalizedSelectedMap = normalizeMapBucketId(state.route.map);
  const validSelectedMap = normalizedSelectedMap
    ? (raidMaps.find((m) => m.mapId.toLowerCase() === normalizedSelectedMap.toLowerCase())?.mapId ??
      null)
    : null;
  const selectedMapRanked = validSelectedMap
    ? (displayedRankedMaps.find((r) => r.mapId === validSelectedMap) ?? null)
    : null;
  const topRankedMap = displayedRankedMaps[0] ?? null;
  const selectedMapHasMatchedTasks = Boolean(
    selectedMapRanked &&
      selectedMapRanked.activeTaskCount +
        selectedMapRanked.availableTaskCount +
        selectedMapRanked.repeatableTaskCount +
        (selectedMapRanked.storyCount ?? 0) +
        (squadMapSummary.byMapId.get(selectedMapRanked.mapId)?.uniqueTaskCount ?? 0) >
        0
  );
  const topRankedHasMatchedTasks = Boolean(
    topRankedMap &&
      topRankedMap.activeTaskCount +
        topRankedMap.availableTaskCount +
        topRankedMap.repeatableTaskCount +
        (topRankedMap.storyCount ?? 0) +
        (squadMapSummary.byMapId.get(topRankedMap.mapId)?.uniqueTaskCount ?? 0) >
        0
  );
  const effectiveRaidPrepMapId =
    state.raidPrepPinnedOnly &&
    validSelectedMap &&
    !selectedMapHasMatchedTasks &&
    topRankedHasMatchedTasks &&
    topRankedMap
      ? topRankedMap.mapId
      : (validSelectedMap ?? displayedRankedMaps[0]?.mapId ?? raidMaps[0]?.mapId ?? null);

  useEffect(() => {
    if (!isRaidPrepMode || !effectiveRaidPrepMapId) return;
    const activeEl = mapStripRef.current?.querySelector<HTMLElement>(
      ".nrc-raidprep-map-pill.is-active"
    );
    activeEl?.scrollIntoView?.({ inline: "nearest", block: "nearest" });
  }, [isRaidPrepMode, effectiveRaidPrepMapId]);

  if (isRaidPrepMode && handInSummary && taskInventory) {
    const hasPouchRisk =
      taskInventory.atRiskCount > 0 &&
      taskInventory.riskSignature !== state.dismissedTaskRaidSignature;
    const readyCrafts = (hideoutProgress?.activeCrafts ?? []).filter((c) => c.isReadyToCollect);
    const showBetweenRaidStrip =
      handInSummary.alerts.length > 0 || hasPouchRisk || readyCrafts.length > 0;
    const pinnedGoalsCount =
      state.pinnedTaskIds.size + state.pinnedHideoutTargets.size + state.pinnedCraftIds.size;
    const hasPinnedLoot = pinnedGoalsCount > 0;
    const showPinnedRail = hasPinnedLoot && !state.pinnedRailCollapsed;
    const lockedMapUnlocks = buildLockedMapUnlockMap(
      state.storyIndex,
      state.storyStatus,
      state.activeProfile?.unlockedLocations
    );
    const onlineTeammateIds = availableTeammates
      .filter((p) => p.isOnline)
      .map((p) => p.profileId)
      .slice(0, MAX_SQUAD_MEMBERS);
    const hasActiveSquad = selectedSquadSet.size > 0;

    return (
      <div class="nrc-dashboard-view nrc-raidprep-workspace-view">
        {availableTeammates.length > 0 && (
          <div class="nrc-squad-bar" data-testid="squad-selector-bar">
            <span class="nrc-squad-bar-label">{tr(t, "squad.barLabel", "Squad")}</span>
            <div class="nrc-squad-bar-chips">
              {availableTeammates.map((mate) => {
                const isSelected = selectedSquadSet.has(mate.profileId.trim().toLowerCase());
                const atLimit = !isSelected && selectedSquadSet.size >= MAX_SQUAD_MEMBERS;
                const dotColor = mate.isOnline ? "var(--nrc-ok)" : getTeammateColor(mate.profileId);
                return (
                  <button
                    key={mate.profileId}
                    type="button"
                    data-testid="squad-member-toggle"
                    class={`nrc-squad-chip ${isSelected ? "is-selected" : ""} ${mate.isOnline ? "is-online" : ""}`}
                    aria-pressed={isSelected}
                    disabled={atLimit}
                    title={
                      mate.fikaPresence
                        ? `${mate.nickname || mate.profileId} · ${mate.fikaPresence}`
                        : mate.nickname || mate.profileId
                    }
                    onClick={() => appStore.toggleSquadMember(mate.profileId)}
                  >
                    <span
                      class={`nrc-squad-chip-dot ${mate.isOnline ? "is-online" : ""}`}
                      style={{ backgroundColor: dotColor }}
                    />
                    <span>{mate.nickname || mate.profileId}</span>
                  </button>
                );
              })}
            </div>
            <div class="nrc-squad-bar-actions">
              {onlineTeammateIds.length > 0 && (
                <button
                  type="button"
                  class="nrc-btn nrc-btn-xs"
                  onClick={() => appStore.setSquadProfileIds(onlineTeammateIds)}
                >
                  {tr(t, "squad.selectOnline", "Online")}
                </button>
              )}
              {hasActiveSquad && (
                <>
                  <div class="nrc-segmented nrc-squad-sort-toggle">
                    <button
                      type="button"
                      class={`nrc-seg-btn ${state.squadMapSort === "my_tasks" ? "is-active" : ""}`}
                      aria-pressed={state.squadMapSort === "my_tasks"}
                      onClick={() => appStore.setSquadMapSort("my_tasks")}
                    >
                      {tr(t, "squad.sortMyTasks", "My Tasks")}
                    </button>
                    <button
                      type="button"
                      class={`nrc-seg-btn ${state.squadMapSort === "squad_overlap" ? "is-active" : ""}`}
                      aria-pressed={state.squadMapSort === "squad_overlap"}
                      onClick={() => appStore.setSquadMapSort("squad_overlap")}
                    >
                      {tr(t, "squad.sortSquadOverlap", "Squad Overlap")}
                    </button>
                  </div>
                  <button
                    type="button"
                    class="nrc-btn nrc-btn-xs"
                    onClick={() => appStore.clearSquad()}
                  >
                    {tr(t, "squad.clear", "Clear")}
                  </button>
                </>
              )}
            </div>
          </div>
        )}

        {/* 1. Single-Row Ranked Map Selector Strip */}
        <div
          ref={mapStripRef}
          class="nrc-raidprep-map-strip nrc-raidprep-ranked-strip"
          role="group"
          aria-label={t("dashboard.raidPrepMapStripAria")}
          onWheel={(e) => {
            const el = e.currentTarget;
            if (el.scrollWidth <= el.clientWidth) return;
            if (Math.abs(e.deltaY) > Math.abs(e.deltaX) && !e.shiftKey) {
              e.preventDefault();
              const step =
                e.deltaMode === 1
                  ? e.deltaY * 28
                  : e.deltaMode === 2
                    ? e.deltaY * el.clientWidth
                    : e.deltaY;
              el.scrollLeft += step;
            }
          }}
        >
          {displayedRankedMaps.map((rec) => {
            const isActive = rec.mapId === effectiveRaidPrepMapId;
            const lockInfo = lockedMapUnlocks.get(rec.mapId) ?? null;
            const squadMetrics = squadMapSummary.byMapId.get(rec.mapId) ?? null;
            const isDimmed =
              rec.activeTaskCount === 0 &&
              rec.availableTaskCount === 0 &&
              rec.repeatableTaskCount === 0 &&
              (rec.storyCount ?? 0) === 0 &&
              (squadMetrics?.uniqueTaskCount ?? 0) === 0;
            const lockTooltip = lockInfo
              ? tr(t, "raidPrep.mapLockedTooltip", "Locked — unlock via {source}", {
                  source: lockInfo.chapterName
                    ? `${lockInfo.chapterName}: ${lockInfo.sourceTitle}`
                    : lockInfo.sourceTitle,
                })
              : undefined;

            return (
              <button
                key={rec.mapId}
                type="button"
                class={`nrc-raidprep-map-pill ${isActive ? "is-active" : ""} ${isDimmed ? "is-dimmed" : ""} ${lockInfo ? "is-locked" : ""}`}
                aria-pressed={isActive}
                title={lockTooltip}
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
                {lockInfo && (
                  <span class="nrc-map-lock-icon" aria-hidden="true">
                    <IconLock size={11} />
                  </span>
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
                  {(rec.storyCount ?? 0) > 0 && (
                    <span class="nrc-badge-story" data-testid="map-pill-story-badge">
                      {t("dashboard.sourceStoryShort")} {formatNumber(rec.storyCount ?? 0, locale)}
                    </span>
                  )}
                  {squadMetrics && squadMetrics.uniqueTaskCount > 0 && (
                    <span
                      class="nrc-badge-squad"
                      data-testid="map-pill-squad-badge"
                      title={squadMetrics.memberNicknames.join(", ")}
                    >
                      {tr(t, "squad.mapBadge", "Squad +{count}", {
                        count: formatNumber(squadMetrics.uniqueTaskCount, locale),
                      })}
                    </span>
                  )}
                </span>
              </button>
            );
          })}
        </div>

        {/* 2. Scrolling Tactical Workspace: Between-Raid Alerts + RaidPrepPanel + Sticky Pinned Loot Rail */}
        <div
          class={`nrc-dashboard-body nrc-raidprep-workspace${showPinnedRail ? " has-pinned" : ""}`}
        >
          {showBetweenRaidStrip && (
            <div class="nrc-between-raid-strip">
              {handInSummary.alerts.length > 0 && (
                <div class="nrc-between-raid-group is-handin">
                  <span class="nrc-tag nrc-tag-handin">{t("handIn.readyLabel")}</span>
                  <div class="nrc-tag-row">
                    {handInSummary.alerts.slice(0, 4).map((alert) => {
                      const canOpenStory =
                        !alert.isRepeatable && taskIndex.taskById.has(alert.taskId);
                      const repTraderId =
                        alert.traderId ||
                        state.repeatableTasks.find((rq) => rq.taskId === alert.taskId)?.traderId ||
                        "";
                      const canOpenRepeatable = Boolean(alert.isRepeatable && repTraderId);
                      if (canOpenStory) {
                        return (
                          <button
                            key={alert.id}
                            type="button"
                            class="nrc-link-chip"
                            onClick={() => appStore.openTaskDrawer(alert.taskId)}
                          >
                            {alert.taskTitle} · {alert.itemLabel}
                          </button>
                        );
                      }
                      if (canOpenRepeatable) {
                        return (
                          <button
                            key={alert.id}
                            type="button"
                            class="nrc-link-chip"
                            onClick={() => appStore.openOperationalTask(repTraderId, alert.taskId)}
                          >
                            {alert.taskTitle} · {alert.itemLabel}
                          </button>
                        );
                      }
                      return (
                        <span key={alert.id} class="nrc-tag">
                          {alert.taskTitle} · {alert.itemLabel}
                        </span>
                      );
                    })}
                    {handInSummary.alerts.length > 4 && (
                      <span class="nrc-tag nrc-mono">
                        {t("common.moreCount", { count: handInSummary.alerts.length - 4 })}
                      </span>
                    )}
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
                    {readyCrafts.slice(0, 4).map((craft, idx) => (
                      <button
                        key={`${craft.recipeId}-${idx}`}
                        type="button"
                        class="nrc-link-chip is-craft is-ready"
                        onClick={() => {
                          if (typeof craft.areaType === "number") {
                            appStore.openHideoutStation(craft.areaType);
                          } else {
                            appStore.setDashboardTab("hideout");
                          }
                        }}
                      >
                        {craft.productLabel}
                        {craft.count > 1 ? ` ×${formatNumber(craft.count, locale)}` : ""}
                      </button>
                    ))}
                    {readyCrafts.length > 4 && (
                      <span class="nrc-tag nrc-mono">
                        {t("common.moreCount", { count: readyCrafts.length - 4 })}
                      </span>
                    )}
                  </div>
                </div>
              )}
            </div>
          )}

          <RaidPrepPanel
            taskIndex={taskIndex}
            statusMaps={statusMaps}
            inventoryStacks={inventoryStacks}
            selectedMapId={effectiveRaidPrepMapId}
            includeAvailable={includeAvailableInPrep}
            onIncludeAvailableChange={(v) => appStore.setIncludeAvailableInPrep(v)}
            pinnedOnly={state.raidPrepPinnedOnly}
            onPinnedOnlyChange={(v) => appStore.setRaidPrepPinnedOnly(v)}
            hideMapStrip
            hasPinnedLoot={hasPinnedLoot}
            pinnedGoalsCount={pinnedGoalsCount}
            pinnedRailCollapsed={state.pinnedRailCollapsed}
          />
          {showPinnedRail && (
            <GlobalPinnedLootPanel
              taskIndex={taskIndex}
              statusMaps={statusMaps}
              inventoryStacks={inventoryStacks}
              hideoutProgress={hideoutProgress}
            />
          )}
        </div>
      </div>
    );
  }

  if (mode === "stash") {
    const activeStashTab: StashTab =
      tab === "hideout" || tab === "crafting" || tab === "gunsmith" ? tab : "items";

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
          {activeStashTab === "crafting" && (
            <CraftingTab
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

  const activeDossierTab: DossierTab = tab === "kappa" || tab === "achievements" ? tab : "overview";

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
          <OverviewTab
            skillGroups={skillGroups}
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
