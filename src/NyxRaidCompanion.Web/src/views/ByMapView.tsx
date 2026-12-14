import type { JSX } from "preact";
import { useMemo, useState } from "preact/hooks";
import { EventCategoryBadge, PinTaskButton, TaskStatusBadge } from "../components/StatusViews";
import { objectiveMatchesMap } from "../domain/raidPrep";
import {
  type BuiltTaskIndex,
  extractMapIdsFromRef,
  flattenObjectives,
  getObjectiveProgressSummary,
  getTaskDisplayTitle,
  getTaskStatus,
  isNonRaidMapId,
  isTaskActiveStatus,
  isTaskAvailableStatus,
  type LiveStatusMaps,
  normalizeMapBucketId,
} from "../domain/taskIndex";
import { formatObjectiveTypeLabel } from "../i18n/labels";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, useAppStore } from "../state/store";
import type { RaidBoardMetaMapDto, TaskBranchDto } from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";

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

  const mapObjectiveCounts = useMemo(() => {
    const counts = new Map<
      string,
      {
        activeObj: number;
        availableObj: number;
        totalTasks: number;
        pinnedTasks: Set<string>;
        repeatableTasks: Set<string>;
      }
    >();
    const ensureBucket = (mid: string) => {
      let bucket = counts.get(mid);
      if (!bucket) {
        bucket = {
          activeObj: 0,
          availableObj: 0,
          totalTasks: 0,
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

      const touchedMapsForTask = new Set<string>();
      for (const { node, isLeaf } of flat) {
        const mapIds = extractMapIdsFromRef(node.map);
        if (mapIds.length === 0) continue;
        for (const mid of mapIds) {
          touchedMapsForTask.add(mid);
        }
        if (!isLeaf && !node.requiredItems?.length) continue;

        const live = statusMaps.objectiveById.get(node.objectiveId);
        const objIncomplete =
          status !== TaskStatus.Success &&
          live?.state !== ObjectiveProgressState.Complete &&
          !(node.conditionId && completedSet?.has(node.conditionId));

        for (const mid of mapIds) {
          const bucket = ensureBucket(mid);
          if (objIncomplete) {
            if (isActive) bucket.activeObj++;
            else if (isAvail) bucket.availableObj++;
            if (isPinned && (isActive || isAvail)) {
              bucket.pinnedTasks.add(task.taskId);
            }
          }
        }
      }

      for (const mid of touchedMapsForTask) {
        const bucket = ensureBucket(mid);
        bucket.totalTasks++;
      }
    }

    const visibleRepeatables = kappaOnly || moddedOnly || hasNoteOnly ? [] : repeatableTasks;
    for (const rq of visibleRepeatables) {
      const isActive = isTaskActiveStatus(rq.status);
      if (!isActive && !isTaskAvailableStatus(rq.status)) continue;
      const isPinned = pinnedTaskIds.has(rq.taskId);
      if (pinnedOnly && !isPinned) continue;
      if (
        query &&
        !rq.title.toLowerCase().includes(query) &&
        !rq.taskId.toLowerCase().includes(query) &&
        !(taskIndex.traderById.get(rq.traderId)?.name ?? "").toLowerCase().includes(query)
      ) {
        continue;
      }
      for (const obj of rq.objectives) {
        if (obj.state === ObjectiveProgressState.Complete) continue;
        for (const mid of extractMapIdsFromRef(obj.map)) {
          const bucket = ensureBucket(mid);
          bucket.repeatableTasks.add(rq.taskId);
          if (isActive) bucket.activeObj++;
          else bucket.availableObj++;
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
    repeatableTasks,
    hideLockedTasks,
    kappaOnly,
    moddedOnly,
    hasNoteOnly,
    pinnedOnly,
    query,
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
      const prio = (s: TaskStatus) =>
        isTaskActiveStatus(s) ? 0 : isTaskAvailableStatus(s) ? 1 : s === TaskStatus.Success ? 3 : 2;
      const pDiff = prio(sA) - prio(sB);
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

  const renderMapCard = (m: RaidBoardMetaMapDto) => {
    const c = mapObjectiveCounts.get(m.mapId) ?? {
      activeObj: 0,
      availableObj: 0,
      totalTasks: 0,
      pinnedTasks: new Set<string>(),
      repeatableTasks: new Set<string>(),
    };
    const active = m.mapId === normalizedSelected;
    const pinnedCount = c.pinnedTasks.size;
    const repCount = c.repeatableTasks.size;

    return (
      <button
        key={m.mapId}
        type="button"
        class={`nrc-map-card ${active ? "is-active" : ""} ${m.isSynthetic ? "is-synthetic" : ""}`}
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
            <div class="nrc-map-card-name">{m.name}</div>
            {pinnedCount > 0 && (
              <span class="nrc-map-pin-pill nrc-mono">
                {t("pin.countBadge", { count: pinnedCount })}
              </span>
            )}
          </div>
          <div class="nrc-map-card-counts nrc-mono">
            {c.activeObj > 0 && (
              <span class="nrc-badge-active">{t("maps.activeBadge", { count: c.activeObj })}</span>
            )}
            {c.availableObj > 0 && (
              <span class="nrc-badge-avail">{t("maps.availBadge", { count: c.availableObj })}</span>
            )}
            {repCount > 0 && (
              <span class="nrc-badge-rep">{t("repeatable.countBadge", { count: repCount })}</span>
            )}
            {c.activeObj === 0 && c.availableObj === 0 && (
              <span class="nrc-text-muted">{t("maps.totalBadge", { count: c.totalTasks })}</span>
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

        {mapTasks.length === 0 ? (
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
        ) : (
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
                    <span style={{ color }}>{trader?.name ?? task.traderId}</span>
                    {task.minLevel !== null && (
                      <span class="nrc-mono nrc-text-muted">
                        {t("common.levelPlus", { level: task.minLevel })}
                      </span>
                    )}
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
        )}
      </section>
    </div>
  );
}
