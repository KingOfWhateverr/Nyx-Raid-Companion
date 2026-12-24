import type { JSX } from "preact";
import { useEffect, useMemo, useState } from "preact/hooks";
import { IconLock } from "../components/Icons";
import {
  EventCategoryBadge,
  PinTaskButton,
  RepeatableCategoryBadge,
  TaskStatusBadge,
} from "../components/StatusViews";
import { TraderAvatar } from "../components/TraderBadge";
import { formatUnlockCountdown } from "../domain/progressionIntel";
import { buildLockedMapUnlockMap, objectiveMatchesMap } from "../domain/raidPrep";
import { EXPIRING_SOON_THRESHOLD_SECONDS } from "../domain/repeatableTriage";
import {
  type BuiltTaskIndex,
  extractMapIdsFromRef,
  flattenObjectives,
  getObjectiveProgressSummary,
  getTaskDisplayTitle,
  getTaskStatus,
  isNonRaidMapId,
  isRepeatableTaskExpired,
  isTaskActiveStatus,
  isTaskAvailableStatus,
  type LiveStatusMaps,
  normalizeMapBucketId,
} from "../domain/taskIndex";
import { formatNumber, translateWithFallback } from "../i18n";
import { formatObjectiveTypeLabel } from "../i18n/labels";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, useAppStore } from "../state/store";
import type { RaidBoardMetaMapDto, RepeatableTaskDto, TaskBranchDto } from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";

function getMapTaskSortPriority(status: TaskStatus): number {
  if (isTaskActiveStatus(status)) return 0;
  if (isTaskAvailableStatus(status)) return 1;
  if (status === TaskStatus.Success) return 3;
  return 2;
}

interface ByMapViewProps {
  taskIndex: BuiltTaskIndex;
  statusMaps: LiveStatusMaps;
  selectedMapId: string | null;
}

export function ByMapView({ taskIndex, statusMaps, selectedMapId }: ByMapViewProps): JSX.Element {
  const { locale, t } = useTranslation();
  const state = useAppStore();
  const pinnedTaskIds = state.pinnedTaskIds;
  const repeatableTasks = state.repeatableTasks;

  const [showSynthetic, setShowSynthetic] = useState(false);
  const [search, setSearch] = useState("");
  const [hideLockedTasks, setHideLockedTasks] = useState(true);
  const [hideCompletedTasks, setHideCompletedTasks] = useState(true);
  const [kappaOnly, setKappaOnly] = useState(false);
  const [moddedOnly, setModdedOnly] = useState(false);
  const [hasNoteOnly, setHasNoteOnly] = useState(false);
  const [pinnedOnly, setPinnedOnly] = useState(false);
  const taskNotes = state.taskNotes;

  const hasRepeatableTimer = useMemo(
    () => repeatableTasks.some((rq) => Boolean(rq.endTimeUnix && rq.endTimeUnix > 0)),
    [repeatableTasks]
  );
  const [nowUnix, setNowUnix] = useState(() => Math.floor(Date.now() / 1000));

  useEffect(() => {
    setNowUnix(Math.floor(Date.now() / 1000));
    if (!hasRepeatableTimer) return;
    const timer = window.setInterval(() => {
      setNowUnix(Math.floor(Date.now() / 1000));
    }, 30000);
    return () => window.clearInterval(timer);
  }, [hasRepeatableTimer]);

  const normalizedSelected =
    normalizeMapBucketId(selectedMapId) ??
    taskIndex.maps.find((m) => !m.isSynthetic)?.mapId ??
    taskIndex.maps[0]?.mapId ??
    "bigmap";

  const query = search.trim().toLowerCase();
  const tasksMatchingFilters = useMemo(
    () =>
      taskIndex.allTasks.filter((task) => {
        if (hideCompletedTasks && getTaskStatus(task.taskId, statusMaps) === TaskStatus.Success) {
          return false;
        }
        if (pinnedOnly && !pinnedTaskIds.has(task.taskId)) return false;
        if (kappaOnly && !taskIndex.kappaRequiredIds.has(task.taskId)) return false;
        if (moddedOnly && !task.isModded) return false;
        if (hasNoteOnly && !taskNotes[task.taskId]) return false;
        return (
          !query ||
          getTaskDisplayTitle(task).toLowerCase().includes(query) ||
          (task.title ?? "").toLowerCase().includes(query) ||
          task.taskId.toLowerCase().includes(query) ||
          (taskIndex.traderById.get(task.traderId)?.name ?? "").toLowerCase().includes(query)
        );
      }),
    [
      taskIndex,
      statusMaps,
      hideCompletedTasks,
      pinnedOnly,
      pinnedTaskIds,
      kappaOnly,
      moddedOnly,
      hasNoteOnly,
      taskNotes,
      query,
    ]
  );

  const eligibleRepeatables = useMemo(() => {
    if (kappaOnly || moddedOnly || hasNoteOnly) return [];
    const list: RepeatableTaskDto[] = [];
    for (const rq of repeatableTasks) {
      if (isRepeatableTaskExpired(rq, nowUnix)) continue;
      if (!isTaskActiveStatus(rq.status) && !isTaskAvailableStatus(rq.status)) continue;
      if (pinnedOnly && !pinnedTaskIds.has(rq.taskId)) continue;
      if (
        query &&
        !rq.title.toLowerCase().includes(query) &&
        !rq.taskId.toLowerCase().includes(query) &&
        !(taskIndex.traderById.get(rq.traderId)?.name ?? rq.traderName ?? "")
          .toLowerCase()
          .includes(query)
      ) {
        continue;
      }
      list.push(rq);
    }
    return list;
  }, [
    repeatableTasks,
    nowUnix,
    kappaOnly,
    moddedOnly,
    hasNoteOnly,
    pinnedOnly,
    pinnedTaskIds,
    query,
    taskIndex.traderById,
  ]);

  const mapTaskCounts = useMemo(() => {
    const counts = new Map<
      string,
      {
        activeTasks: Set<string>;
        availableTasks: Set<string>;
        totalTasks: Set<string>;
        pinnedTasks: Set<string>;
        repeatableTasks: Set<string>;
      }
    >();
    const ensureBucket = (mid: string) => {
      let bucket = counts.get(mid);
      if (!bucket) {
        bucket = {
          activeTasks: new Set(),
          availableTasks: new Set(),
          totalTasks: new Set(),
          pinnedTasks: new Set(),
          repeatableTasks: new Set(),
        };
        counts.set(mid, bucket);
      }
      return bucket;
    };

    for (const m of taskIndex.maps) {
      ensureBucket(m.mapId);
    }

    for (const task of tasksMatchingFilters) {
      const status = getTaskStatus(task.taskId, statusMaps);
      if (hideLockedTasks && status === TaskStatus.Locked) continue;
      const isActive = isTaskActiveStatus(status);
      const isAvail = isTaskAvailableStatus(status);
      const isPinned = pinnedTaskIds.has(task.taskId);
      const completedSet = statusMaps.completedConditionIdsByTaskId.get(task.taskId);
      const flat =
        taskIndex.flattenedObjectivesByTaskId.get(task.taskId) ??
        flattenObjectives(task.objectives);

      for (const { node, isLeaf } of flat) {
        const mapIds = extractMapIdsFromRef(node.map);
        if (mapIds.length === 0) continue;
        for (const mid of mapIds) {
          ensureBucket(mid).totalTasks.add(task.taskId);
        }
        if (!isLeaf && !node.requiredItems?.length) continue;

        const live = statusMaps.objectiveById.get(node.objectiveId);
        const objIncomplete =
          status !== TaskStatus.Success &&
          live?.state !== ObjectiveProgressState.Complete &&
          !(node.conditionId && completedSet?.has(node.conditionId));

        if (!objIncomplete) continue;
        for (const mid of mapIds) {
          const bucket = ensureBucket(mid);
          if (isActive) bucket.activeTasks.add(task.taskId);
          else if (isAvail) bucket.availableTasks.add(task.taskId);
          if (isPinned && (isActive || isAvail)) {
            bucket.pinnedTasks.add(task.taskId);
          }
        }
      }
    }

    for (const rq of eligibleRepeatables) {
      const isActive = isTaskActiveStatus(rq.status);
      const isPinned = pinnedTaskIds.has(rq.taskId);
      for (const obj of rq.objectives) {
        if (obj.state === ObjectiveProgressState.Complete) continue;
        for (const mid of extractMapIdsFromRef(obj.map)) {
          const bucket = ensureBucket(mid);
          bucket.repeatableTasks.add(rq.taskId);
          bucket.totalTasks.add(rq.taskId);
          if (isActive) bucket.activeTasks.add(rq.taskId);
          else bucket.availableTasks.add(rq.taskId);
          if (isPinned) {
            bucket.pinnedTasks.add(rq.taskId);
          }
        }
      }
    }

    return counts;
  }, [
    taskIndex,
    tasksMatchingFilters,
    statusMaps,
    pinnedTaskIds,
    eligibleRepeatables,
    hideLockedTasks,
  ]);

  const { raidMaps, nonRaidMaps } = useMemo(() => {
    const raid: RaidBoardMetaMapDto[] = [];
    const nonRaid: RaidBoardMetaMapDto[] = [];
    for (const m of taskIndex.maps) {
      if (!m.isSynthetic) {
        raid.push(m);
      } else if (showSynthetic || m.mapId === normalizedSelected) {
        nonRaid.push(m);
      }
    }
    return { raidMaps: raid, nonRaidMaps: nonRaid };
  }, [taskIndex.maps, showSynthetic, normalizedSelected]);

  const activeMapMeta = taskIndex.mapById.get(normalizedSelected);
  const isRaidMap = !isNonRaidMapId(normalizedSelected);

  const { mapTasks, hiddenLockedCount } = useMemo(() => {
    const result: TaskBranchDto[] = [];
    let lockedCount = 0;

    for (const task of tasksMatchingFilters) {
      const flat =
        taskIndex.flattenedObjectivesByTaskId.get(task.taskId) ??
        flattenObjectives(task.objectives);
      if (!flat.some(({ node }) => objectiveMatchesMap(node.map, normalizedSelected))) continue;

      if (hideLockedTasks && getTaskStatus(task.taskId, statusMaps) === TaskStatus.Locked) {
        lockedCount++;
        continue;
      }

      result.push(task);
    }

    result.sort((a, b) => {
      const pA = pinnedTaskIds.has(a.taskId) ? 0 : 1;
      const pB = pinnedTaskIds.has(b.taskId) ? 0 : 1;
      if (pA !== pB) return pA - pB;

      const sA = getTaskStatus(a.taskId, statusMaps);
      const sB = getTaskStatus(b.taskId, statusMaps);
      const pDiff = getMapTaskSortPriority(sA) - getMapTaskSortPriority(sB);
      if (pDiff !== 0) return pDiff;
      return (a.minLevel ?? 999) - (b.minLevel ?? 999);
    });

    return { mapTasks: result, hiddenLockedCount: lockedCount };
  }, [
    taskIndex,
    tasksMatchingFilters,
    normalizedSelected,
    statusMaps,
    hideLockedTasks,
    pinnedTaskIds,
  ]);

  const mapRepeatables = useMemo(() => {
    const matching = eligibleRepeatables.filter((rq) =>
      rq.objectives.some(
        (obj) =>
          obj.state !== ObjectiveProgressState.Complete &&
          extractMapIdsFromRef(obj.map).includes(normalizedSelected)
      )
    );

    matching.sort((a, b) => {
      const pA = pinnedTaskIds.has(a.taskId) ? 0 : 1;
      const pB = pinnedTaskIds.has(b.taskId) ? 0 : 1;
      if (pA !== pB) return pA - pB;

      const actA = isTaskActiveStatus(a.status) ? 0 : 1;
      const actB = isTaskActiveStatus(b.status) ? 0 : 1;
      if (actA !== actB) return actA - actB;

      const endA = a.endTimeUnix && a.endTimeUnix > 0 ? a.endTimeUnix : Number.MAX_SAFE_INTEGER;
      const endB = b.endTimeUnix && b.endTimeUnix > 0 ? b.endTimeUnix : Number.MAX_SAFE_INTEGER;
      if (endA !== endB) return endA - endB;

      return a.title.localeCompare(b.title);
    });

    return matching;
  }, [eligibleRepeatables, normalizedSelected, pinnedTaskIds]);

  const lockedMapUnlocks = useMemo(
    () =>
      buildLockedMapUnlockMap(
        state.storyIndex,
        state.storyStatus,
        state.activeProfile?.unlockedLocations
      ),
    [state.storyIndex, state.storyStatus, state.activeProfile?.unlockedLocations]
  );

  const renderMapCard = (m: RaidBoardMetaMapDto) => {
    const counts = mapTaskCounts.get(m.mapId);
    const active = m.mapId === normalizedSelected;
    const activeCount = counts?.activeTasks.size ?? 0;
    const availableCount = counts?.availableTasks.size ?? 0;
    const totalCount = counts?.totalTasks.size ?? 0;
    const pinnedCount = counts?.pinnedTasks.size ?? 0;
    const repCount = counts?.repeatableTasks.size ?? 0;
    const normMapId = normalizeMapBucketId(m.mapId) ?? m.mapId;
    const lockInfo = !m.isSynthetic ? lockedMapUnlocks.get(normMapId) : undefined;
    const lockTitle = lockInfo
      ? lockInfo.chapterName
        ? `${lockInfo.chapterName}: ${lockInfo.sourceTitle}`
        : lockInfo.sourceTitle
      : undefined;

    return (
      <button
        key={m.mapId}
        type="button"
        class={`nrc-map-card ${active ? "is-active" : ""} ${m.isSynthetic ? "is-synthetic" : ""} ${lockInfo ? "is-locked-map" : ""}`}
        title={lockTitle}
        onClick={() => appStore.selectMap(m.mapId)}
      >
        {m.bannerUrl && (
          <img
            src={m.bannerUrl}
            alt=""
            class="nrc-map-card-banner"
            loading="lazy"
            onError={(e) => {
              e.currentTarget.style.display = "none";
            }}
          />
        )}
        <div class="nrc-map-card-overlay">
          <div class="nrc-map-card-top">
            <div class="nrc-map-card-name">
              {lockInfo && <IconLock size={11} />}
              <span>{m.name}</span>
            </div>
            {pinnedCount > 0 && (
              <span class="nrc-map-pin-pill nrc-mono">
                {t("pin.countBadge", { count: pinnedCount })}
              </span>
            )}
          </div>
          <div class="nrc-map-card-counts nrc-mono">
            {activeCount > 0 && (
              <span class="nrc-badge-active">{t("maps.activeBadge", { count: activeCount })}</span>
            )}
            {availableCount > 0 && (
              <span class="nrc-badge-avail">{t("maps.availBadge", { count: availableCount })}</span>
            )}
            {repCount > 0 && (
              <span class="nrc-badge-rep">{t("repeatable.countBadge", { count: repCount })}</span>
            )}
            {activeCount === 0 && availableCount === 0 && (
              <span class="nrc-text-muted">
                {hideLockedTasks && totalCount === 0
                  ? t("maps.activeBadge", { count: 0 })
                  : t("maps.totalBadge", { count: totalCount })}
              </span>
            )}
          </div>
        </div>
      </button>
    );
  };

  const activeMapName = activeMapMeta?.name ?? normalizedSelected;

  return (
    <div class="nrc-maps-view">
      {/* Map Selector Grid */}
      <section class="nrc-maps-header">
        <div class="nrc-maps-controls">
          <h2 class="nrc-view-title">{t("maps.title")}</h2>
          <label class="nrc-toggle-chip">
            <input
              type="checkbox"
              checked={showSynthetic}
              onChange={(e) => setShowSynthetic(e.currentTarget.checked)}
            />
            <span>{t("maps.showNonRaid")}</span>
          </label>
        </div>

        <h3 class="nrc-maps-group-title">{t("maps.raidLocations")}</h3>
        <div class="nrc-map-cards-grid">{raidMaps.map(renderMapCard)}</div>

        {nonRaidMaps.length > 0 && (
          <>
            <h3 class="nrc-maps-group-title">{t("maps.nonRaidCategories")}</h3>
            <div class="nrc-map-cards-grid">{nonRaidMaps.map(renderMapCard)}</div>
          </>
        )}
      </section>

      {/* Map Tasks List */}
      <section class="nrc-map-tasks-section">
        <div class="nrc-section-bar">
          <div class="nrc-tag-row">
            <h3>
              {hideCompletedTasks
                ? t("maps.uncompletedQuestsOnMap", {
                    map: activeMapName,
                    count: mapTasks.length,
                  })
                : t("maps.questsOnMap", {
                    map: activeMapName,
                    count: mapTasks.length,
                  })}
            </h3>
            {hideLockedTasks && hiddenLockedCount > 0 && (
              <span class="nrc-count-pill nrc-mono">
                {t("maps.lockedHiddenHint", { count: hiddenLockedCount })}
              </span>
            )}
          </div>

          {isRaidMap && (
            <button
              type="button"
              class="nrc-btn nrc-btn-primary nrc-btn-xs"
              onClick={() => appStore.openRaidPrepForMap(normalizedSelected)}
            >
              {t("maps.prepRaidBtn", { map: activeMapName })}
            </button>
          )}
        </div>

        <div class="nrc-map-filter-bar">
          <input
            type="search"
            class="nrc-input nrc-catalog-search"
            placeholder={t("traders.filterPlaceholder")}
            value={search}
            onInput={(e) => setSearch(e.currentTarget.value)}
          />
          <label class="nrc-toggle-chip">
            <input
              type="checkbox"
              checked={hideLockedTasks}
              onChange={(e) => setHideLockedTasks(e.currentTarget.checked)}
            />
            <span>{t("maps.hideLocked")}</span>
          </label>
          <label class="nrc-toggle-chip">
            <input
              type="checkbox"
              checked={hideCompletedTasks}
              onChange={(e) => setHideCompletedTasks(e.currentTarget.checked)}
            />
            <span>{t("maps.hideCompleted")}</span>
          </label>
          <label class="nrc-toggle-chip">
            <input
              type="checkbox"
              checked={pinnedOnly}
              onChange={(e) => setPinnedOnly(e.currentTarget.checked)}
            />
            <span>{t("pin.pinnedOnly")}</span>
          </label>
          <label class="nrc-toggle-chip">
            <input
              type="checkbox"
              checked={kappaOnly}
              onChange={(e) => setKappaOnly(e.currentTarget.checked)}
            />
            <span>{t("common.kappa")}</span>
          </label>
          <label class="nrc-toggle-chip">
            <input
              type="checkbox"
              checked={moddedOnly}
              onChange={(e) => setModdedOnly(e.currentTarget.checked)}
            />
            <span>{t("common.modded")}</span>
          </label>
          <label class="nrc-toggle-chip">
            <input
              type="checkbox"
              checked={hasNoteOnly}
              onChange={(e) => setHasNoteOnly(e.currentTarget.checked)}
            />
            <span>{t("notes.hasNoteFilter")}</span>
          </label>
        </div>

        {mapRepeatables.length > 0 && (
          <div class="nrc-map-ops-section">
            <h4 class="nrc-maps-group-title nrc-map-ops-heading">
              {translateWithFallback(
                t,
                "maps.operationalQuestsOnMap",
                "Operational Tasks on {map} ({count})",
                {
                  map: activeMapName,
                  count: formatNumber(mapRepeatables.length, locale),
                }
              )}
            </h4>
            <div class="nrc-task-cards-grid">
              {mapRepeatables.map((rep) => {
                const trader = taskIndex.traderById.get(rep.traderId);
                const traderName = trader?.name ?? rep.traderName ?? rep.traderId;
                const color = taskIndex.traderColorById.get(rep.traderId) ?? "#64748b";
                const isPinned = pinnedTaskIds.has(rep.taskId);
                const expiry = formatUnlockCountdown(rep.endTimeUnix, nowUnix * 1000);
                const remainingSec =
                  rep.endTimeUnix && rep.endTimeUnix > 0 ? rep.endTimeUnix - nowUnix : 0;
                const isExpiringSoon =
                  remainingSec > 0 && remainingSec <= EXPIRING_SOON_THRESHOLD_SECONDS;
                const matchingObjs = rep.objectives.filter(
                  (obj) =>
                    obj.state !== ObjectiveProgressState.Complete &&
                    extractMapIdsFromRef(obj.map).includes(normalizedSelected)
                );
                const totalObjs = rep.objectives.length;
                const completedObjs = rep.objectives.filter(
                  (o) =>
                    o.state === ObjectiveProgressState.Complete ||
                    (o.requiredCount > 0 && o.currentCount >= o.requiredCount)
                ).length;
                const pct = totalObjs > 0 ? Math.round((completedObjs / totalObjs) * 100) : 0;

                return (
                  <div
                    key={rep.taskId}
                    class="nrc-map-task-card nrc-map-op-card"
                    style={{ borderLeftColor: color }}
                  >
                    <div class="nrc-task-row-top">
                      <span class="nrc-task-row-title">{rep.title}</span>
                      <div class="nrc-tag-row">
                        <PinTaskButton taskId={rep.taskId} pinned={isPinned} compact />
                        <RepeatableCategoryBadge category={rep.category} compact />
                        <TaskStatusBadge status={rep.status} compact />
                      </div>
                    </div>
                    <div class="nrc-task-row-meta">
                      <span class="nrc-trader-inline">
                        <TraderAvatar
                          traderId={rep.traderId}
                          name={traderName}
                          avatarUrl={trader?.avatarUrl}
                          color={color}
                          size={20}
                        />
                        <span style={{ color }}>{traderName}</span>
                      </span>
                      {expiry &&
                        (isExpiringSoon ? (
                          <span class="nrc-ops-expiring-pill nrc-mono">
                            {t("ops.expiringSoon", { duration: expiry })}
                          </span>
                        ) : (
                          <span class="nrc-timegate-pill">
                            {t("repeatable.expiresIn", { duration: expiry })}
                          </span>
                        ))}
                      {rep.xpReward > 0 && (
                        <span class="nrc-mono nrc-ok-text">
                          {t("repeatable.xpReward", { xp: formatNumber(rep.xpReward, locale) })}
                        </span>
                      )}
                    </div>
                    {matchingObjs.length > 0 && (
                      <ul class="nrc-map-task-objs">
                        {matchingObjs.slice(0, 3).map((obj) => {
                          const reqCount = Math.max(1, obj.requiredCount || 1);
                          const curCount = Math.min(reqCount, Math.max(0, obj.currentCount || 0));
                          return (
                            <li key={obj.objectiveId}>
                              <span>{obj.text}</span>{" "}
                              <span class="nrc-mono nrc-text-muted">
                                ({formatNumber(curCount, locale)}/{formatNumber(reqCount, locale)})
                              </span>
                            </li>
                          );
                        })}
                        {matchingObjs.length > 3 && (
                          <li class="nrc-text-muted">
                            {t("common.moreCount", { count: matchingObjs.length - 3 })}
                          </li>
                        )}
                      </ul>
                    )}
                    <div class="nrc-map-op-footer">
                      {totalObjs > 0 && (
                        <div class="nrc-task-row-progress nrc-map-op-progress">
                          <div class="nrc-progress-track is-thin">
                            <div
                              class={`nrc-progress-fill ${pct >= 100 ? "is-complete" : ""}`}
                              style={{ width: `${pct}%` }}
                            />
                          </div>
                          <span class="nrc-mono nrc-text-muted">
                            {completedObjs}/{totalObjs}
                          </span>
                        </div>
                      )}
                      <button
                        type="button"
                        class="nrc-btn nrc-btn-xs"
                        onClick={() => appStore.openOperationalTask(rep.traderId, rep.taskId)}
                      >
                        {translateWithFallback(t, "maps.openOperationalTask", "View in Trader")}
                      </button>
                    </div>
                  </div>
                );
              })}
            </div>
          </div>
        )}

        {mapTasks.length === 0 && mapRepeatables.length === 0 ? (
          <div class="nrc-empty-state">
            <strong>{t("maps.emptyFiltered", { map: activeMapName })}</strong>
            {(search ||
              hideLockedTasks ||
              hideCompletedTasks ||
              pinnedOnly ||
              kappaOnly ||
              moddedOnly ||
              hasNoteOnly) && (
              <div class="nrc-tag-row">
                <button
                  type="button"
                  class="nrc-btn nrc-btn-xs"
                  onClick={() => {
                    setSearch("");
                    setHideLockedTasks(false);
                    setHideCompletedTasks(false);
                    setPinnedOnly(false);
                    setKappaOnly(false);
                    setModdedOnly(false);
                    setHasNoteOnly(false);
                  }}
                >
                  {t("dashboard.resetFilters")}
                </button>
              </div>
            )}
          </div>
        ) : mapTasks.length > 0 ? (
          <div class="nrc-task-cards-grid">
            {mapTasks.map((task) => {
              const trader = taskIndex.traderById.get(task.traderId);
              const color = taskIndex.traderColorById.get(task.traderId) ?? "#64748b";
              const status = getTaskStatus(task.taskId, statusMaps);
              const progress = getObjectiveProgressSummary(
                task,
                statusMaps,
                taskIndex.flattenedObjectivesByTaskId.get(task.taskId)
              );
              const mapObjs = (taskIndex.flattenedObjectivesByTaskId.get(task.taskId) ?? []).filter(
                ({ node, isLeaf }) => isLeaf && objectiveMatchesMap(node.map, normalizedSelected)
              );
              const isPinned = pinnedTaskIds.has(task.taskId);

              return (
                <div
                  key={task.taskId}
                  role="button"
                  tabIndex={0}
                  class="nrc-map-task-card"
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
                      <PinTaskButton taskId={task.taskId} pinned={isPinned} compact />
                      <TaskStatusBadge status={status} compact />
                    </div>
                  </div>
                  <div class="nrc-task-row-meta">
                    <span class="nrc-map-task-inline-meta">
                      <span style={{ color, fontWeight: 600 }}>
                        {trader?.name ?? task.traderId}
                      </span>
                      {task.minLevel !== null && (
                        <>
                          <span class="nrc-meta-sep" aria-hidden="true">
                            ·
                          </span>
                          <span class="nrc-mono nrc-text-muted">
                            {t("common.levelPlus", { level: task.minLevel })}
                          </span>
                        </>
                      )}
                    </span>
                    {taskIndex.kappaRequiredIds.has(task.taskId) && (
                      <span class="nrc-tag nrc-tag-kappa">{t("common.kappa")}</span>
                    )}
                    {task.isModded && (
                      <span class="nrc-tag nrc-tag-modded">{t("common.modded")}</span>
                    )}
                    {taskNotes[task.taskId] && (
                      <span class="nrc-tag nrc-tag-note" title={taskNotes[task.taskId]}>
                        {t("notes.badge")}
                      </span>
                    )}
                    <EventCategoryBadge event={task.event} compact />
                  </div>
                  {mapObjs.length > 0 && (
                    <ul class="nrc-map-task-objs">
                      {mapObjs.slice(0, 3).map(({ node }) => (
                        <li key={node.objectiveId}>
                          {node.conditionText || formatObjectiveTypeLabel(node.taskType, locale)}
                        </li>
                      ))}
                      {mapObjs.length > 3 && (
                        <li class="nrc-text-muted">
                          {t("common.moreCount", { count: mapObjs.length - 3 })}
                        </li>
                      )}
                    </ul>
                  )}
                  {progress.total > 0 && (
                    <div class="nrc-task-row-progress">
                      <div class="nrc-progress-track is-thin">
                        <div
                          class={`nrc-progress-fill ${status === TaskStatus.Success ? "is-complete" : ""}`}
                          style={{ width: `${progress.percent}%` }}
                        />
                      </div>
                      <span class="nrc-mono nrc-text-muted">
                        {progress.completed}/{progress.total}
                      </span>
                    </div>
                  )}
                </div>
              );
            })}
          </div>
        ) : null}
      </section>
    </div>
  );
}
