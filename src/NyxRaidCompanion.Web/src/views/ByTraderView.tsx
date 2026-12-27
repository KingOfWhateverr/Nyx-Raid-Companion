import type { JSX } from "preact";
import { useEffect, useMemo, useRef, useState } from "preact/hooks";
import { IconLock } from "../components/Icons";
import {
  ChoiceForkBadge,
  DerankRiskBadge,
  EventCategoryBadge,
  PinTaskButton,
  RaidConstraintsPills,
  RepeatableCategoryBadge,
  TaskStatusBadge,
  UnlockDelayBadge,
} from "../components/StatusViews";
import { StoryImpactBadge } from "../components/StoryImpactBadge";
import { TaskDetailContent } from "../components/TaskDetailContent";
import { describeTraderAccess, TraderAvatar } from "../components/TraderBadge";
import { isStackedSplitViewport } from "../domain/breakpoints";
import { OPERATIONAL_SECTION_SENTINEL } from "../domain/eftIds";
import { findHandInReadyObjectives } from "../domain/liveLoadout";
import {
  buildChoiceForkMap,
  collectTaskDerankRisks,
  formatUnlockCountdown,
  getChoiceComparisonForTask,
} from "../domain/progressionIntel";
import { type EvaluatedRepeatableTask, evaluateRepeatableTasks } from "../domain/repeatableTriage";
import {
  type BuiltTaskIndex,
  formatMapRefLabel,
  formatRewardAmount,
  getObjectiveProgressSummary,
  getTaskDisplayTitle,
  getTaskStatus,
  getTaskStatusCategory,
  getTraderAccessState,
  isTaskActiveStatus,
  isTaskAvailableStatus,
  type LiveStatusMaps,
  resolveBtrActiveFamilyMember,
  type TraderAccessInfo,
} from "../domain/taskIndex";
import { formatNumber } from "../i18n";
import { formatRewardDisplay } from "../i18n/labels";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, useAppStore } from "../state/store";
import type { TaskBranchDto, TaskStatusTraderInfoDto } from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";

interface ByTraderViewProps {
  taskIndex: BuiltTaskIndex;
  statusMaps: LiveStatusMaps;
  traderStatusById: Map<string, TaskStatusTraderInfoDto>;
  selectedTraderId: string | null;
}

type StatusFilter = "all" | "active" | "available" | "complete" | "locked" | "failed";

function getTraderTaskSortPriority(status: TaskStatus): number {
  if (isTaskActiveStatus(status)) return 0;
  if (isTaskAvailableStatus(status)) return 1;
  if (status === TaskStatus.Locked) return 2;
  if (status === TaskStatus.Success) return 4;
  return 3;
}

export function ByTraderView({
  taskIndex,
  statusMaps,
  traderStatusById,
  selectedTraderId,
}: ByTraderViewProps): JSX.Element {
  const { locale, t } = useTranslation();
  const state = useAppStore();
  const pinnedTaskIds = state.pinnedTaskIds;
  const repeatableTasks = state.repeatableTasks;

  const [statusFilter, setStatusFilter] = useState<StatusFilter>("all");
  const [search, setSearch] = useState("");
  const [kappaOnly, setKappaOnly] = useState(false);
  const [moddedOnly, setModdedOnly] = useState(false);
  const [hasNoteOnly, setHasNoteOnly] = useState(false);
  const [hideCompleted, setHideCompleted] = useState(true);
  const [hideLocked, setHideLocked] = useState(true);
  const [selectedTaskId, setSelectedTaskId] = useState<string | null>(null);
  const [highlightedOpTaskId, setHighlightedOpTaskId] = useState<string | null>(null);
  const detailPaneRef = useRef<HTMLElement>(null);
  const detailScrollRef = useRef<HTMLDivElement>(null);
  const repeatableSectionRef = useRef<HTMLDivElement>(null);
  const opCardRefs = useRef<Map<string, HTMLDivElement>>(new Map());
  const taskNotes = state.taskNotes;
  const playerLevel = state.activeProfile?.level ?? 1;
  const selectedOperationalTaskId = state.selectedOperationalTaskId;
  const selectedTraderTaskId = state.selectedTraderTaskId;

  const traderCountsAndTasks = useMemo(() => {
    const countsMap = new Map<string, { total: number; complete: number; active: number }>();
    const tasksMap = new Map<string, TaskBranchDto[]>();
    for (const trader of taskIndex.traders) {
      countsMap.set(trader.traderId, { total: 0, complete: 0, active: 0 });
      tasksMap.set(trader.traderId, []);
    }
    for (const q of taskIndex.allTasks) {
      const b = countsMap.get(q.traderId);
      if (b) {
        b.total++;
        const s = getTaskStatus(q.taskId, statusMaps);
        if (s === TaskStatus.Success) b.complete++;
        else if (isTaskActiveStatus(s)) b.active++;
      }
      tasksMap.get(q.traderId)?.push(q);
    }
    return { countsMap, tasksMap };
  }, [taskIndex, statusMaps]);

  const traderCounts = traderCountsAndTasks.countsMap;

  const traderAccessById = useMemo(() => {
    const map = new Map<
      string,
      { access: TraderAccessInfo; display: ReturnType<typeof describeTraderAccess> }
    >();
    for (const trader of taskIndex.traders) {
      const tasks = traderCountsAndTasks.tasksMap.get(trader.traderId) ?? [];
      const access = getTraderAccessState(
        trader.traderId,
        tasks,
        taskIndex,
        statusMaps,
        traderStatusById,
        playerLevel,
        state.storyIndex
      );
      map.set(trader.traderId, {
        access,
        display: describeTraderAccess(trader.traderId, access, taskIndex, t),
      });
    }
    return map;
  }, [
    taskIndex,
    traderCountsAndTasks.tasksMap,
    statusMaps,
    traderStatusById,
    playerLevel,
    state.storyIndex,
    t,
  ]);

  const activeTraderId = useMemo(() => {
    if (selectedTraderId && taskIndex.traderById.has(selectedTraderId)) {
      return selectedTraderId;
    }
    const firstWithActiveWork = taskIndex.traders.find((trader) => {
      const entry = traderAccessById.get(trader.traderId);
      return entry?.access.kind === "unlocked" && (entry.access.activeOrAvailableCount ?? 0) > 0;
    });
    if (firstWithActiveWork) {
      return firstWithActiveWork.traderId;
    }
    const firstUnlocked = taskIndex.traders.find(
      (trader) => traderAccessById.get(trader.traderId)?.access.kind === "unlocked"
    );
    return firstUnlocked?.traderId ?? taskIndex.traders[0]?.traderId ?? "";
  }, [selectedTraderId, taskIndex.traderById, taskIndex.traders, traderAccessById]);

  const traderRepeatables = useMemo(() => {
    return repeatableTasks.filter((repeatableTask) => repeatableTask.traderId === activeTraderId);
  }, [repeatableTasks, activeTraderId]);

  const hasRepeatableTimer = useMemo(
    () =>
      traderRepeatables.some((repeatableTask) =>
        Boolean(repeatableTask.endTimeUnix && repeatableTask.endTimeUnix > 0)
      ),
    [traderRepeatables]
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

  const { sortedTraderRepeatables, evaluatedRepeatablesById } = useMemo(() => {
    const map = new Map<string, EvaluatedRepeatableTask>();
    const evaluated = evaluateRepeatableTasks(
      traderRepeatables,
      taskIndex,
      statusMaps,
      state.inventoryStacks,
      nowUnix
    );
    for (const item of evaluated) {
      map.set(item.task.taskId, item);
    }
    const ordered: typeof traderRepeatables = evaluated.map((item) => item.task);
    const seenIds = new Set(ordered.map((repeatableTask) => repeatableTask.taskId));
    for (const repeatableTask of traderRepeatables) {
      if (!seenIds.has(repeatableTask.taskId)) {
        ordered.push(repeatableTask);
      }
    }
    return { sortedTraderRepeatables: ordered, evaluatedRepeatablesById: map };
  }, [traderRepeatables, taskIndex, statusMaps, state.inventoryStacks, nowUnix]);

  const filteredTraderRepeatables = useMemo(() => {
    if (kappaOnly || moddedOnly || hasNoteOnly) return [];
    const qLower = search.trim().toLowerCase();
    return sortedTraderRepeatables.filter((repeatableTask) => {
      const cat = getTaskStatusCategory(repeatableTask.status);
      if (
        hideCompleted &&
        statusFilter !== "complete" &&
        repeatableTask.status === TaskStatus.Success
      ) {
        return false;
      }
      if (hideLocked && statusFilter !== "locked" && repeatableTask.status === TaskStatus.Locked) {
        return false;
      }
      if (statusFilter !== "all" && cat !== statusFilter) {
        return false;
      }
      if (qLower) {
        const titleMatch = repeatableTask.title.toLowerCase().includes(qLower);
        const idMatch = repeatableTask.taskId.toLowerCase().includes(qLower);
        const objMatch = repeatableTask.objectives.some((o) =>
          o.text?.toLowerCase().includes(qLower)
        );
        if (!titleMatch && !idMatch && !objMatch) {
          return false;
        }
      }
      return true;
    });
  }, [
    sortedTraderRepeatables,
    search,
    statusFilter,
    hideCompleted,
    hideLocked,
    kappaOnly,
    moddedOnly,
    hasNoteOnly,
  ]);

  const handInSummary = useMemo(
    () =>
      findHandInReadyObjectives(taskIndex, statusMaps, state.inventoryStacks, state.loadout, {
        repeatableTasks,
      }),
    [taskIndex, statusMaps, state.inventoryStacks, state.loadout, repeatableTasks]
  );

  const choiceForkMap = useMemo(
    () => buildChoiceForkMap(taskIndex, statusMaps, traderStatusById),
    [taskIndex, statusMaps, traderStatusById]
  );

  const { filteredTasks, totalLockedForTrader, totalCompletedForTrader } = useMemo(() => {
    const qLower = search.trim().toLowerCase();
    const seenBtrFamilies = new Set<string>();
    const list: TaskBranchDto[] = [];

    for (const task of taskIndex.allTasks) {
      if (task.traderId !== activeTraderId) continue;

      // Collapse BTR variant duplicates cleanly
      const fam = taskIndex.btrFamilyByTaskId.get(task.taskId);
      if (fam) {
        if (seenBtrFamilies.has(fam.familyKey)) continue;
        seenBtrFamilies.add(fam.familyKey);
        const resolvedId = resolveBtrActiveFamilyMember(fam, statusMaps) ?? fam.summaryTaskId;
        const resolvedTask = taskIndex.taskById.get(resolvedId) ?? task;
        list.push(resolvedTask);
        continue;
      }

      list.push(task);
    }

    let lockedCount = 0;
    let completedCount = 0;
    for (const q of list) {
      const st = getTaskStatus(q.taskId, statusMaps);
      if (st === TaskStatus.Locked) lockedCount++;
      else if (st === TaskStatus.Success) completedCount++;
    }

    const filtered = list.filter((task) => {
      const status = getTaskStatus(task.taskId, statusMaps);
      const cat = getTaskStatusCategory(status);
      if (hideCompleted && statusFilter !== "complete" && status === TaskStatus.Success)
        return false;
      if (hideLocked && statusFilter !== "locked" && status === TaskStatus.Locked) return false;
      if (statusFilter !== "all" && cat !== statusFilter) return false;
      if (kappaOnly && !taskIndex.kappaRequiredIds.has(task.taskId)) return false;
      if (moddedOnly && !task.isModded) return false;
      if (hasNoteOnly && !taskNotes[task.taskId]) return false;
      if (qLower) {
        const title = getTaskDisplayTitle(task).toLowerCase();
        const rawTitle = (task.title ?? "").toLowerCase();
        const chain = (task.chainName ?? "").toLowerCase();
        if (
          !title.includes(qLower) &&
          !rawTitle.includes(qLower) &&
          !task.taskId.toLowerCase().includes(qLower) &&
          !chain.includes(qLower)
        ) {
          return false;
        }
      }
      return true;
    });

    filtered.sort((a, b) => {
      const statusA = getTaskStatus(a.taskId, statusMaps);
      const statusB = getTaskStatus(b.taskId, statusMaps);
      const priorityDiff = getTraderTaskSortPriority(statusA) - getTraderTaskSortPriority(statusB);
      if (priorityDiff !== 0) return priorityDiff;

      const llA = a.questPool?.loyaltyLevel ?? 99;
      const llB = b.questPool?.loyaltyLevel ?? 99;
      if (llA !== llB) return llA - llB;

      const waveA = a.questPool?.waveThreshold ?? 999;
      const waveB = b.questPool?.waveThreshold ?? 999;
      if (waveA !== waveB) return waveA - waveB;

      const minA = a.minLevel ?? 999;
      const minB = b.minLevel ?? 999;
      if (minA !== minB) return minA - minB;

      return getTaskDisplayTitle(a).localeCompare(getTaskDisplayTitle(b), undefined, {
        numeric: true,
        sensitivity: "base",
      });
    });

    return {
      filteredTasks: filtered,
      totalLockedForTrader: lockedCount,
      totalCompletedForTrader: completedCount,
    };
  }, [
    taskIndex,
    activeTraderId,
    statusMaps,
    statusFilter,
    search,
    kappaOnly,
    moddedOnly,
    hasNoteOnly,
    taskNotes,
    hideCompleted,
    hideLocked,
  ]);

  // Deep-link into a specific task when jumping across traders from task details
  useEffect(() => {
    if (!selectedTraderTaskId) return;
    const target = taskIndex.taskById.get(selectedTraderTaskId);
    if (!target || target.traderId !== activeTraderId) {
      return;
    }

    const status = getTaskStatus(selectedTraderTaskId, statusMaps);
    const category = getTaskStatusCategory(status);
    const nextStatusFilter = statusFilter === category ? statusFilter : "all";
    if (statusFilter !== nextStatusFilter) setStatusFilter(nextStatusFilter);
    if (hideCompleted && status === TaskStatus.Success && nextStatusFilter !== "complete") {
      setHideCompleted(false);
    }
    if (hideLocked && status === TaskStatus.Locked && nextStatusFilter !== "locked") {
      setHideLocked(false);
    }
    if (kappaOnly && !taskIndex.kappaRequiredIds.has(selectedTraderTaskId)) setKappaOnly(false);
    if (moddedOnly && !target.isModded) setModdedOnly(false);
    if (hasNoteOnly && !taskNotes[selectedTraderTaskId]) setHasNoteOnly(false);
    const query = search.trim().toLowerCase();
    if (
      query &&
      !getTaskDisplayTitle(target).toLowerCase().includes(query) &&
      !selectedTraderTaskId.toLowerCase().includes(query) &&
      !(target.chainName ?? "").toLowerCase().includes(query)
    ) {
      setSearch("");
    }
    setSelectedTaskId(selectedTraderTaskId);
    appStore.clearSelectedTraderTask();
  }, [
    selectedTraderTaskId,
    activeTraderId,
    taskIndex,
    statusMaps,
    statusFilter,
    hideCompleted,
    hideLocked,
    kappaOnly,
    moddedOnly,
    hasNoteOnly,
    taskNotes,
    search,
  ]);

  // Keep selectedTaskId valid inside active trader list
  useEffect(() => {
    if (selectedTaskId && filteredTasks.some((q) => q.taskId === selectedTaskId)) {
      return;
    }
    const firstActive =
      filteredTasks.find((q) => isTaskActiveStatus(getTaskStatus(q.taskId, statusMaps))) ??
      filteredTasks.find((q) => isTaskAvailableStatus(getTaskStatus(q.taskId, statusMaps))) ??
      filteredTasks[0] ??
      null;
    setSelectedTaskId(firstActive?.taskId ?? null);
  }, [filteredTasks, selectedTaskId, statusMaps]);

  // Reset detail scroll position whenever selected task changes
  useEffect(() => {
    if (!selectedTaskId) return;
    if (detailScrollRef.current) {
      detailScrollRef.current.scrollTop = 0;
    }
  }, [selectedTaskId]);

  // Deep-link scroll & highlight for Operational Tasks
  useEffect(() => {
    if (!selectedOperationalTaskId) return;
    const isSpecificTask = selectedOperationalTaskId !== OPERATIONAL_SECTION_SENTINEL;
    const matchingRep = isSpecificTask
      ? sortedTraderRepeatables.find(
          (repeatableTask) => repeatableTask.taskId === selectedOperationalTaskId
        )
      : undefined;
    const isCurrentlyVisible =
      !isSpecificTask ||
      !matchingRep ||
      filteredTraderRepeatables.some(
        (repeatableTask) => repeatableTask.taskId === selectedOperationalTaskId
      );

    const needsFilterClear =
      kappaOnly ||
      moddedOnly ||
      hasNoteOnly ||
      (isSpecificTask && Boolean(matchingRep) && !isCurrentlyVisible);

    if (needsFilterClear) {
      if (kappaOnly) setKappaOnly(false);
      if (moddedOnly) setModdedOnly(false);
      if (hasNoteOnly) setHasNoteOnly(false);
      if (matchingRep) {
        if (statusFilter !== "all" && getTaskStatusCategory(matchingRep.status) !== statusFilter) {
          setStatusFilter("all");
        }
        if (hideCompleted && matchingRep.status === TaskStatus.Success) {
          setHideCompleted(false);
        }
        if (hideLocked && matchingRep.status === TaskStatus.Locked) {
          setHideLocked(false);
        }
        if (search.trim()) {
          setSearch("");
        }
      }
      return;
    }

    const targetEl = isSpecificTask
      ? (opCardRefs.current.get(selectedOperationalTaskId) ?? repeatableSectionRef.current)
      : repeatableSectionRef.current;

    setHighlightedOpTaskId(selectedOperationalTaskId);
    const rafId = window.requestAnimationFrame(() => {
      targetEl?.scrollIntoView({ behavior: "smooth", block: "nearest" });
    });
    appStore.clearSelectedOperationalTask();

    return () => {
      window.cancelAnimationFrame(rafId);
    };
  }, [
    selectedOperationalTaskId,
    kappaOnly,
    moddedOnly,
    hasNoteOnly,
    statusFilter,
    hideCompleted,
    hideLocked,
    search,
    sortedTraderRepeatables,
    filteredTraderRepeatables,
  ]);

  useEffect(() => {
    if (!highlightedOpTaskId) return;
    const timer = window.setTimeout(() => setHighlightedOpTaskId(null), 2400);
    return () => window.clearTimeout(timer);
  }, [highlightedOpTaskId]);

  const handleSelectTask = (taskId: string) => {
    setSelectedTaskId(taskId);
    if (isStackedSplitViewport()) {
      window.requestAnimationFrame(() => {
        detailPaneRef.current?.scrollIntoView({ behavior: "smooth", block: "nearest" });
      });
    }
  };

  const selectedTask = selectedTaskId ? (taskIndex.taskById.get(selectedTaskId) ?? null) : null;

  const selectPrerequisite = (taskId: string) => {
    const target = taskIndex.taskById.get(taskId);
    const family = taskIndex.btrFamilyByTaskId.get(taskId);
    const visibleFamilyId = family
      ? (resolveBtrActiveFamilyMember(family, statusMaps) ?? family.summaryTaskId)
      : taskId;
    if (!target || taskId !== visibleFamilyId) {
      appStore.openTaskDrawer(taskId);
      return;
    }
    if (target.traderId !== activeTraderId) {
      appStore.openTaskInTrader(target.traderId, taskId);
      return;
    }

    const status = getTaskStatus(taskId, statusMaps);
    const category = getTaskStatusCategory(status);
    const nextStatusFilter = statusFilter === category ? statusFilter : "all";
    if (statusFilter !== nextStatusFilter) setStatusFilter(nextStatusFilter);
    if (hideCompleted && status === TaskStatus.Success && nextStatusFilter !== "complete") {
      setHideCompleted(false);
    }
    if (hideLocked && status === TaskStatus.Locked && nextStatusFilter !== "locked") {
      setHideLocked(false);
    }
    if (kappaOnly && !taskIndex.kappaRequiredIds.has(taskId)) setKappaOnly(false);
    if (moddedOnly && !target.isModded) setModdedOnly(false);
    if (hasNoteOnly && !taskNotes[taskId]) setHasNoteOnly(false);
    const query = search.trim().toLowerCase();
    if (
      query &&
      !getTaskDisplayTitle(target).toLowerCase().includes(query) &&
      !taskId.toLowerCase().includes(query) &&
      !(target.chainName ?? "").toLowerCase().includes(query)
    ) {
      setSearch("");
    }
    setSelectedTaskId(taskId);
  };

  const activeTrader = taskIndex.traderById.get(activeTraderId);
  const activeTraderName = activeTrader?.name ?? activeTraderId;
  const activeTraderColor = taskIndex.traderColorById.get(activeTraderId) ?? "#64748b";
  const activeAccessEntry = traderAccessById.get(activeTraderId);
  const activeAccess = activeAccessEntry?.access ?? {
    kind: "unlocked" as const,
    unlockLevel: null,
    unlockTaskId: null,
    unlockTaskTitle: null,
    activeOrAvailableCount: 0,
    completedCount: 0,
    lockedTaskCount: 0,
  };
  const activeDisplay =
    activeAccessEntry?.display ?? describeTraderAccess(activeTraderId, activeAccess, taskIndex, t);
  const activeUnlockTaskId =
    activeAccess.unlockTaskId && taskIndex.taskById.has(activeAccess.unlockTaskId)
      ? activeAccess.unlockTaskId
      : null;
  const isActiveTraderLocked = activeDisplay.isHardLocked || activeDisplay.isTasksLocked;
  const showLockedBriefingInDetail = !selectedTask && isActiveTraderLocked;
  const showLockedListBanner = isActiveTraderLocked && !showLockedBriefingInDetail;

  const activeLockedRequirementText =
    activeDisplay.isLockedByLevelOnly && activeAccess.unlockLevel !== null
      ? t("traders.tasksLevelRequirement", {
          quest: activeAccess.unlockTaskTitle ?? "",
          level: activeAccess.unlockLevel,
        })
      : activeUnlockTaskId
        ? t("traders.unlockedByQuest", {
            quest: activeAccess.unlockTaskTitle ?? activeUnlockTaskId,
          })
        : activeAccess.storyUnlock
          ? t("story.traderUnlockViaStory", {
              chapter: activeAccess.storyUnlock.chapterName,
              step: activeAccess.storyUnlock.stepTitle,
            })
          : activeDisplay.detailText ||
            t("traders.tasksLockedGeneric", { count: totalLockedForTrader });

  return (
    <div class="nrc-split-shell nrc-bytrader-layout">
      {/* Left Trader Rail */}
      <aside class="nrc-trader-rail" aria-label={t("traders.railAria")}>
        <div class="nrc-panel-head">{t("traders.railTitle")}</div>
        <div class="nrc-trader-rail-list">
          {taskIndex.traders.map((trader) => {
            const color = taskIndex.traderColorById.get(trader.traderId) ?? "#64748b";
            const counts = traderCounts.get(trader.traderId) ?? {
              total: 0,
              complete: 0,
              active: 0,
            };
            const pct = counts.total > 0 ? Math.round((counts.complete / counts.total) * 100) : 0;
            const info = traderStatusById.get(trader.traderId);
            const accessDisplay = traderAccessById.get(trader.traderId)?.display;
            const hardLocked = Boolean(accessDisplay?.isHardLocked);
            const tasksLocked = Boolean(accessDisplay?.isTasksLocked);
            const active = trader.traderId === activeTraderId;
            const readyCount = handInSummary.byTraderId.get(trader.traderId) ?? 0;

            return (
              <button
                key={trader.traderId}
                type="button"
                aria-pressed={active}
                class={`nrc-trader-rail-item ${active ? "is-active" : ""} ${hardLocked ? "is-locked" : tasksLocked ? "is-tasks-locked" : ""}`}
                style={{ borderLeftColor: active ? color : "transparent" }}
                title={hardLocked || tasksLocked ? accessDisplay?.detailText : undefined}
                onClick={() => appStore.selectTrader(trader.traderId)}
              >
                <TraderAvatar
                  traderId={trader.traderId}
                  name={trader.name}
                  avatarUrl={trader.avatarUrl}
                  color={color}
                  size={30}
                  locked={hardLocked}
                />
                <div class="nrc-trader-rail-info">
                  <div class="nrc-trader-rail-top">
                    <span class="nrc-trader-rail-name">{trader.name}</span>
                    {hardLocked ? (
                      <span class="nrc-ll-badge is-locked">
                        <IconLock size={10} /> {accessDisplay?.badgeText ?? t("status.locked")}
                      </span>
                    ) : (
                      <div class="nrc-tag-row">
                        {tasksLocked && accessDisplay && (
                          <span class="nrc-tasks-locked-pill is-tasks-locked">
                            {accessDisplay.badgeText}
                          </span>
                        )}
                        {info && (
                          <>
                            <span
                              class="nrc-ll-badge"
                              title={
                                info.loyaltyLevel >= 4
                                  ? t("dashboard.llMax")
                                  : t("tooltip.loyaltyLevel", { level: info.loyaltyLevel })
                              }
                            >
                              {info.loyaltyLevel >= 4 ? "♛" : `LL${info.loyaltyLevel}`}
                            </span>
                            <span
                              class="nrc-trader-rail-rep nrc-mono"
                              title={t("dashboard.traderRep", {
                                rep: info.standing.toFixed(2),
                              })}
                            >
                              {t("dashboard.traderRep", {
                                rep: info.standing.toFixed(2),
                              })}
                            </span>
                          </>
                        )}
                      </div>
                    )}
                  </div>
                  <div class="nrc-progress-track is-thin">
                    <div
                      class="nrc-progress-fill"
                      style={{ width: `${pct}%`, backgroundColor: color }}
                    />
                  </div>
                  <div class="nrc-trader-rail-meta nrc-mono">
                    <span>
                      {t("traders.doneCount", {
                        complete: counts.complete,
                        total: counts.total,
                      })}
                    </span>
                    {counts.active > 0 && (
                      <span class="nrc-count-active">
                        {t("traders.activeCount", { count: counts.active })}
                      </span>
                    )}
                    {readyCount > 0 && (
                      <span class="nrc-tag nrc-tag-handin is-compact">
                        {t("handIn.traderReadyCount", { count: readyCount })}
                      </span>
                    )}
                  </div>
                </div>
              </button>
            );
          })}
        </div>
      </aside>

      {/* Center Task List */}
      <section class="nrc-list-pane" aria-label={t("traders.listAria")}>
        {showLockedListBanner && (
          <div
            class={`nrc-trader-locked-banner ${activeDisplay.isTasksLocked ? "is-tasks-locked" : ""}`}
          >
            <div class="nrc-trader-locked-banner-title">
              <IconLock size={13} />
              <strong>
                {activeDisplay.isHardLocked
                  ? t("traders.lockedBannerTitle", { trader: activeTraderName })
                  : t("traders.tasksLockedTitle", { trader: activeTraderName })}
              </strong>
            </div>
            {activeUnlockTaskId ? (
              <div class="nrc-trader-locked-banner-actions">
                <button
                  type="button"
                  class="nrc-link-btn"
                  onClick={() => appStore.openTaskDrawer(activeUnlockTaskId)}
                >
                  {activeDisplay.isLockedByLevelOnly && activeAccess.unlockLevel !== null
                    ? t("traders.tasksLevelRequirement", {
                        quest: activeAccess.unlockTaskTitle ?? activeUnlockTaskId,
                        level: activeAccess.unlockLevel,
                      })
                    : t("traders.unlockedByQuest", {
                        quest: activeAccess.unlockTaskTitle ?? activeUnlockTaskId,
                      })}
                </button>
                <button
                  type="button"
                  class="nrc-btn-ghost-xs"
                  onClick={() => appStore.focusTaskPath(activeUnlockTaskId)}
                >
                  {t("detail.focusPath")}
                </button>
              </div>
            ) : activeAccess.storyUnlock ? (
              <div class="nrc-trader-locked-banner-actions">
                <button
                  type="button"
                  class="nrc-link-btn"
                  onClick={() =>
                    appStore.openStoryChapter(activeAccess.storyUnlock?.chapterId ?? "", "chapters")
                  }
                >
                  {t("story.traderUnlockViaStory", {
                    chapter: activeAccess.storyUnlock.chapterName,
                    step: activeAccess.storyUnlock.stepTitle,
                  })}
                </button>
              </div>
            ) : activeDisplay.detailText ? (
              <div class="nrc-text-xs nrc-text-secondary">{activeDisplay.detailText}</div>
            ) : null}
          </div>
        )}

        <div class="nrc-filter-bar">
          <div class="nrc-filter-search-row">
            <input
              type="search"
              class="nrc-input"
              placeholder={t("traders.filterPlaceholder")}
              value={search}
              onInput={(e) => setSearch(e.currentTarget.value)}
            />
            <select
              class="nrc-select"
              aria-label={t("traders.statusAria")}
              value={statusFilter}
              onChange={(e) => setStatusFilter(e.currentTarget.value as StatusFilter)}
            >
              <option value="all">{t("traders.allStatuses")}</option>
              <option value="active">{t("status.active")}</option>
              <option value="available">{t("status.available")}</option>
              <option value="locked">{t("status.locked")}</option>
              <option value="complete">{t("status.completed")}</option>
              <option value="failed">{t("status.failed")}</option>
            </select>
          </div>
          <div class="nrc-filter-toggles">
            <label class="nrc-toggle-chip">
              <input
                type="checkbox"
                checked={hideCompleted}
                onChange={(e) => setHideCompleted(e.currentTarget.checked)}
              />
              <span>{t("traders.hideCompleted")}</span>
            </label>
            <label class="nrc-toggle-chip">
              <input
                type="checkbox"
                checked={hideLocked}
                onChange={(e) => setHideLocked(e.currentTarget.checked)}
              />
              <span>{t("traders.hideLocked")}</span>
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
        </div>

        <div class="nrc-task-list-scroll">
          {filteredTraderRepeatables.length > 0 && (
            <div
              ref={repeatableSectionRef}
              class={`nrc-repeatable-section ${highlightedOpTaskId === OPERATIONAL_SECTION_SENTINEL ? "is-highlighted" : ""}`}
            >
              <div class="nrc-repeatable-head">
                {t("repeatable.heading", { count: filteredTraderRepeatables.length })}
              </div>
              {filteredTraderRepeatables.map((repeatableTask) => {
                const expiry = formatUnlockCountdown(repeatableTask.endTimeUnix, nowUnix * 1000);
                const isPinned = pinnedTaskIds.has(repeatableTask.taskId);
                const readiness = evaluatedRepeatablesById.get(repeatableTask.taskId);
                const hasHandInReady = handInSummary.byTaskId.has(repeatableTask.taskId);
                const targetMapId = readiness?.primaryMapId ?? null;
                const targetMapName = targetMapId
                  ? (taskIndex.mapById.get(targetMapId)?.name ??
                    readiness?.synergyMapNames[0] ??
                    targetMapId)
                  : null;
                const targetMapSynergyCount =
                  targetMapId && readiness
                    ? (readiness.synergyStoryCountByMapId[targetMapId] ?? 0)
                    : 0;
                const isOpHighlighted = highlightedOpTaskId === repeatableTask.taskId;
                return (
                  <div
                    key={repeatableTask.taskId}
                    ref={(el) => {
                      if (el) {
                        opCardRefs.current.set(repeatableTask.taskId, el);
                      } else {
                        opCardRefs.current.delete(repeatableTask.taskId);
                      }
                    }}
                    class={`nrc-repeatable-card ${readiness?.isInstantTurnIn ? "is-instant" : ""} ${isOpHighlighted ? "is-highlighted" : ""}`}
                  >
                    <div class="nrc-task-row-top">
                      <span class="nrc-task-row-title">{repeatableTask.title}</span>
                      <div class="nrc-tag-row">
                        {readiness?.isInstantTurnIn ? (
                          <span class="nrc-tag nrc-tag-handin is-compact">
                            {t("ops.instantTurnIn")}
                          </span>
                        ) : (
                          hasHandInReady && (
                            <span class="nrc-tag nrc-tag-handin is-compact">
                              {t("handIn.badge")}
                            </span>
                          )
                        )}
                        {readiness && targetMapId && targetMapSynergyCount > 0 && (
                          <button
                            type="button"
                            class="nrc-tag nrc-tag-synergy is-compact nrc-ops-synergy-btn"
                            title={t("ops.mapSynergyTitle", {
                              map: targetMapName ?? targetMapId,
                            })}
                            onClick={() => appStore.openRaidPrepForMap(targetMapId)}
                          >
                            {t("ops.mapSynergy", { count: targetMapSynergyCount })}
                            {targetMapName ? ` · ${targetMapName}` : ""}
                          </button>
                        )}
                        <PinTaskButton taskId={repeatableTask.taskId} pinned={isPinned} compact />
                        <RepeatableCategoryBadge category={repeatableTask.category} compact />
                        <TaskStatusBadge status={repeatableTask.status} compact />
                      </div>
                    </div>
                    <div class="nrc-task-row-meta nrc-mono">
                      {readiness?.isExpiringSoon && expiry ? (
                        <span class="nrc-ops-expiring-pill">
                          {t("ops.expiringSoon", { duration: expiry })}
                        </span>
                      ) : expiry ? (
                        <span class="nrc-delay-pill">
                          {t("repeatable.expiresIn", { duration: expiry })}
                        </span>
                      ) : repeatableTask.endTimeUnix ? (
                        <span class="nrc-text-muted">{t("repeatable.expired")}</span>
                      ) : null}
                      {repeatableTask.xpReward > 0 && (
                        <span class="nrc-ok-text">
                          {t("repeatable.xpReward", {
                            xp: formatNumber(repeatableTask.xpReward, locale),
                          })}
                        </span>
                      )}
                    </div>
                    {repeatableTask.objectives.length > 0 && (
                      <div class="nrc-repeatable-objs">
                        {repeatableTask.objectives.map((obj) => {
                          const reqCount = Math.max(1, obj.requiredCount || 1);
                          const curCount = Math.min(reqCount, Math.max(0, obj.currentCount || 0));
                          const pct =
                            obj.state === ObjectiveProgressState.Complete
                              ? 100
                              : Math.min(100, Math.round((curCount / reqCount) * 100));
                          const mapLbl = formatMapRefLabel(obj.map, taskIndex.mapById);
                          return (
                            <div key={obj.objectiveId} class="nrc-repeatable-obj">
                              <div class="nrc-repeatable-obj-top">
                                <span>{obj.text}</span>
                                <span class="nrc-mono nrc-text-muted">
                                  {formatNumber(curCount, locale)}/{formatNumber(reqCount, locale)}
                                </span>
                              </div>
                              <div class="nrc-obj-tags">
                                {mapLbl && <span class="nrc-tag">{mapLbl}</span>}
                                <RaidConstraintsPills constraints={obj.raidConstraints} />
                              </div>
                              <div class="nrc-progress-track is-thin">
                                <div
                                  class={`nrc-progress-fill ${pct >= 100 ? "is-complete" : ""}`}
                                  style={{ width: `${pct}%` }}
                                />
                              </div>
                            </div>
                          );
                        })}
                      </div>
                    )}
                    {repeatableTask.rewards.length > 0 && (
                      <div class="nrc-repeatable-rewards">
                        {repeatableTask.rewards.slice(0, 4).map((r, idx) => {
                          const disp = formatRewardDisplay(r, locale);
                          const amt = formatRewardAmount(r, locale);
                          return (
                            <span key={`${r.type}-${idx}`} class="nrc-tag">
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
          )}

          {filteredTasks.length === 0 ? (
            !(statusFilter !== "all" || search.trim() || kappaOnly || moddedOnly || hasNoteOnly) &&
            (activeAccess.kind !== "unlocked" || (hideLocked && totalLockedForTrader > 0)) ? (
              <div class="nrc-trader-locked-list-note">
                <div class="nrc-trader-locked-list-summary">
                  <IconLock size={13} />
                  <span>
                    {t("traders.tasksLockedGeneric", {
                      count: formatNumber(totalLockedForTrader, locale),
                    })}
                  </span>
                </div>
                {!showLockedBriefingInDetail &&
                  totalLockedForTrader > 0 &&
                  (hideLocked || statusFilter !== "all") && (
                    <button
                      type="button"
                      class="nrc-btn nrc-btn-xs"
                      onClick={() => {
                        setHideLocked(false);
                        setStatusFilter("all");
                      }}
                    >
                      {t("traders.showAllLocked", {
                        count: formatNumber(totalLockedForTrader, locale),
                      })}
                    </button>
                  )}
              </div>
            ) : (
              <div class="nrc-empty-state">
                <strong>{t("traders.emptyTitle")}</strong>
                <p>{t("traders.emptyHint")}</p>
                <div class="nrc-tag-row">
                  {hideCompleted && totalCompletedForTrader > 0 && (
                    <button
                      type="button"
                      class="nrc-btn nrc-btn-xs"
                      onClick={() => setHideCompleted(false)}
                    >
                      {t("traders.showCompleted")}
                    </button>
                  )}
                  {(statusFilter !== "all" || search || kappaOnly || moddedOnly || hasNoteOnly) && (
                    <button
                      type="button"
                      class="nrc-btn nrc-btn-xs"
                      onClick={() => {
                        setStatusFilter("all");
                        setSearch("");
                        setKappaOnly(false);
                        setModdedOnly(false);
                        setHasNoteOnly(false);
                      }}
                    >
                      {t("dashboard.resetFilters")}
                    </button>
                  )}
                </div>
              </div>
            )
          ) : (
            filteredTasks.map((task) => {
              const status = getTaskStatus(task.taskId, statusMaps);
              const progress = getObjectiveProgressSummary(
                task,
                statusMaps,
                taskIndex.flattenedObjectivesByTaskId.get(task.taskId)
              );
              const isSelected = task.taskId === selectedTaskId;
              const isKappa = taskIndex.kappaRequiredIds.has(task.taskId);
              const isLightkeeperUnlock = taskIndex.lightkeeperUnlockTaskId === task.taskId;
              const isPinned = pinnedTaskIds.has(task.taskId);
              const fork = getChoiceComparisonForTask(task.taskId, choiceForkMap);
              const derankRisks = collectTaskDerankRisks(
                task,
                taskIndex,
                traderStatusById,
                fork,
                statusMaps
              );
              const unlockUnix =
                status === TaskStatus.AvailableAfter
                  ? statusMaps.availableAfterUnlockUnixByTaskId.get(task.taskId)
                  : null;
              const mapLabels = (() => {
                const seen = new Set<string>();
                const out: string[] = [];
                for (const o of taskIndex.flattenedObjectivesByTaskId.get(task.taskId) ?? []) {
                  const rawLabel = formatMapRefLabel(o.node.map, taskIndex.mapById);
                  if (!rawLabel) continue;
                  for (const part of rawLabel.split(/\s*(?:\/|,)\s*/)) {
                    const trimmed = part.trim();
                    if (!trimmed) continue;
                    const key = trimmed.toLowerCase();
                    if (seen.has(key)) continue;
                    seen.add(key);
                    out.push(trimmed);
                  }
                }
                return out.slice(0, 2);
              })();

              return (
                <div
                  key={task.taskId}
                  role="button"
                  tabIndex={0}
                  class={`nrc-task-row ${isSelected ? "is-active" : ""}`}
                  onClick={() => handleSelectTask(task.taskId)}
                  onKeyDown={(e) => {
                    if (e.target !== e.currentTarget) return;
                    if (e.key === "Enter" || e.key === " ") {
                      e.preventDefault();
                      handleSelectTask(task.taskId);
                    }
                  }}
                >
                  <div class="nrc-task-row-top">
                    <span class="nrc-task-row-title">{getTaskDisplayTitle(task)}</span>
                    <div class="nrc-tag-row">
                      {handInSummary.byTaskId.has(task.taskId) && (
                        <span class="nrc-tag nrc-tag-handin is-compact">{t("handIn.badge")}</span>
                      )}
                      <PinTaskButton taskId={task.taskId} pinned={isPinned} compact />
                      <TaskStatusBadge status={status} compact />
                    </div>
                  </div>
                  <div class="nrc-task-row-meta">
                    {task.minLevel !== null && (
                      <span class="nrc-mono nrc-text-muted">
                        {t("common.levelPlus", { level: task.minLevel })}
                      </span>
                    )}
                    {mapLabels.length > 0 && (
                      <span class="nrc-text-secondary">{mapLabels.join(", ")}</span>
                    )}
                    {isKappa && <span class="nrc-tag nrc-tag-kappa">{t("common.kappa")}</span>}
                    {isLightkeeperUnlock && (
                      <span class="nrc-tag nrc-tag-kappa">{t("tree.presetLightkeeper")}</span>
                    )}
                    {taskNotes[task.taskId] && (
                      <span class="nrc-tag nrc-tag-note is-compact" title={taskNotes[task.taskId]}>
                        {t("notes.badge")}
                      </span>
                    )}
                    <UnlockDelayBadge unlockUnix={unlockUnix} compact />
                    <EventCategoryBadge event={task.event} compact />
                    <ChoiceForkBadge taskId={task.taskId} fork={fork} compact />
                    <DerankRiskBadge risks={derankRisks} compact />
                    <StoryImpactBadge impacts={task.storyImpacts} compact />
                  </div>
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
            })
          )}
        </div>
      </section>

      {/* Right Split Detail Pane */}
      <section ref={detailPaneRef} class="nrc-detail-pane" aria-label={t("traders.detailAria")}>
        {selectedTask ? (
          <div ref={detailScrollRef} class="nrc-detail-pane-scroll">
            <TaskDetailContent
              task={selectedTask}
              taskIndex={taskIndex}
              statusMaps={statusMaps}
              onSelectTask={selectPrerequisite}
            />
          </div>
        ) : showLockedBriefingInDetail ? (
          <div class="nrc-locked-trader-briefing-wrap">
            <div
              class={`nrc-trader-tasks-locked-card nrc-locked-trader-briefing ${activeDisplay.isTasksLocked ? "is-tasks-locked" : "is-hard-locked"}`}
              data-testid="locked-trader-briefing"
            >
              <div class="nrc-locked-trader-briefing-head">
                <TraderAvatar
                  traderId={activeTraderId}
                  name={activeTraderName}
                  avatarUrl={activeTrader?.avatarUrl}
                  color={activeTraderColor}
                  size={52}
                  locked={activeDisplay.isHardLocked}
                />
                <div class="nrc-locked-trader-briefing-title-col">
                  <div class="nrc-locked-trader-briefing-top">
                    <h2 class="nrc-detail-title">{activeTraderName}</h2>
                    <span
                      class={
                        activeDisplay.isTasksLocked
                          ? "nrc-tasks-locked-pill is-tasks-locked"
                          : "nrc-ll-badge is-locked"
                      }
                    >
                      <IconLock size={11} /> {activeDisplay.badgeText || t("status.locked")}
                    </span>
                  </div>
                  <div class="nrc-trader-locked-banner-title">
                    <strong>
                      {activeDisplay.isHardLocked
                        ? t("traders.lockedBannerTitle", { trader: activeTraderName })
                        : t("traders.tasksLockedTitle", { trader: activeTraderName })}
                    </strong>
                  </div>
                </div>
              </div>

              <p class="nrc-text-secondary nrc-text-sm nrc-trader-tasks-locked-desc">
                {activeLockedRequirementText}
              </p>

              <div class="nrc-trader-locked-card-actions">
                {activeUnlockTaskId ? (
                  <>
                    <button
                      type="button"
                      class="nrc-btn nrc-btn-primary nrc-btn-xs"
                      onClick={() => appStore.openTaskDrawer(activeUnlockTaskId)}
                    >
                      {activeAccess.unlockTaskTitle ?? activeUnlockTaskId}
                    </button>
                    <button
                      type="button"
                      class="nrc-btn nrc-btn-xs"
                      onClick={() => appStore.focusTaskPath(activeUnlockTaskId)}
                    >
                      {t("detail.focusPath")}
                    </button>
                  </>
                ) : activeAccess.storyUnlock ? (
                  <button
                    type="button"
                    class="nrc-btn nrc-btn-primary nrc-btn-xs"
                    onClick={() =>
                      appStore.openStoryChapter(
                        activeAccess.storyUnlock?.chapterId ?? "",
                        "chapters"
                      )
                    }
                  >
                    {t("story.openInStory")}
                  </button>
                ) : null}
                {totalLockedForTrader > 0 && (hideLocked || statusFilter !== "all") && (
                  <button
                    type="button"
                    class={
                      activeUnlockTaskId || activeAccess.storyUnlock
                        ? "nrc-btn nrc-btn-xs"
                        : "nrc-btn nrc-btn-primary nrc-btn-xs"
                    }
                    onClick={() => {
                      setHideLocked(false);
                      setStatusFilter("all");
                    }}
                  >
                    {t("traders.showAllLocked", {
                      count: formatNumber(totalLockedForTrader, locale),
                    })}
                  </button>
                )}
              </div>
            </div>
          </div>
        ) : (
          <div class="nrc-empty-state">
            <strong>{t("traders.selectTitle")}</strong>
            <p>{t("traders.selectHint")}</p>
          </div>
        )}
      </section>
    </div>
  );
}
