import type { JSX } from "preact";
import { useMemo } from "preact/hooks";
import {
  isAcquisitionObjectiveType,
  isHandInObjectiveType,
  pairObjectiveItemsForTask,
  type RawObjectiveItemInput,
} from "../domain/itemAllocation";
import {
  evaluateRaidLoadout,
  type LoadoutCheckStatus,
  type RaidLoadoutEvaluation,
} from "../domain/liveLoadout";
import {
  buildChoiceForkMap,
  collectTaskDerankRisks,
  formatUnlockCountdown,
  getChoiceComparisonForTask,
} from "../domain/progressionIntel";
import {
  buildRaidPrepSummary,
  objectiveMatchesMap,
  type RaidPrepConstraintKind,
  type RaidPrepExfilReadinessItem,
  type RaidPrepExfilRequirement,
  type RaidPrepOptions,
} from "../domain/raidPrep";
import {
  type BuiltTaskIndex,
  extractMapIdsFromRef,
  flattenObjectives,
  getTaskDisplayTitle,
  getTaskStatus,
  isInactiveBtrChoiceTask,
  isNonRaidMapId,
  isTaskActiveStatus,
  isTaskAvailableStatus,
  isTaskFailedStatus,
  type LiveStatusMaps,
  normalizeMapBucketId,
} from "../domain/taskIndex";
import { evaluateTraderOffersForTpls } from "../domain/traderOffers";
import { formatNumber } from "../i18n";
import { formatObjectiveTypeLabel } from "../i18n/labels";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, useAppStore } from "../state/store";
import type {
  CashBalancesDto,
  ItemHandbookEntryDto,
  PmcLoadoutSnapshotDto,
  RequiredItemInventoryStackDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import {
  ChoiceForkBadge,
  DerankRiskBadge,
  formatHourPad,
  PinTaskButton,
  RaidConstraintsPills,
  RepeatableCategoryBadge,
  TaskStatusBadge,
} from "./StatusViews";
import { TraderOffersBadge } from "./TraderOffersBadge";

export interface RaidPrepPanelProps {
  taskIndex: BuiltTaskIndex;
  statusMaps: LiveStatusMaps;
  inventoryStacks: readonly RequiredItemInventoryStackDto[];
  selectedMapId: string | null;
  includeAvailable: boolean;
  onIncludeAvailableChange: (includeAvailable: boolean) => void;
  pinnedOnly: boolean;
  onPinnedOnlyChange: (pinnedOnly: boolean) => void;
  hideMapStrip?: boolean;
}

function getHandbookIconUrl(
  itemHandbook: Record<string, ItemHandbookEntryDto> | undefined,
  tpl: string | null | undefined
): string | null {
  if (!itemHandbook || !tpl) return null;
  const trimmed = tpl.trim();
  if (!trimmed) return null;
  return itemHandbook[trimmed]?.iconUrl ?? itemHandbook[trimmed.toLowerCase()]?.iconUrl ?? null;
}

const FIND_EXTRACT_TYPES = new Set([
  "finditem",
  "collectitem",
  "handoveritem",
  "itemhandover",
  "itemdelivery",
]);

function syncAcquisitionProgressIntoHandIns(rawItems: RawObjectiveItemInput[]): void {
  const maxAcqProgressByTplSig = new Map<string, number>();
  for (const item of rawItems) {
    if (!item.isHandIn && isAcquisitionObjectiveType(item.objectiveType)) {
      const sig = `${item.requirement.foundInRaid ? 1 : 0}|${(item.requirement.targetItemTpls ?? [])
        .map((t) => t.trim().toLowerCase())
        .filter(Boolean)
        .sort()
        .join(",")}`;
      const prev = maxAcqProgressByTplSig.get(sig) ?? 0;
      if (item.currentProgress > prev) {
        maxAcqProgressByTplSig.set(sig, item.currentProgress);
      }
    }
  }
  if (maxAcqProgressByTplSig.size === 0) {
    return;
  }
  for (const item of rawItems) {
    if (item.isHandIn) {
      const sig = `${item.requirement.foundInRaid ? 1 : 0}|${(item.requirement.targetItemTpls ?? [])
        .map((t) => t.trim().toLowerCase())
        .filter(Boolean)
        .sort()
        .join(",")}`;
      const acqProgress = maxAcqProgressByTplSig.get(sig) ?? 0;
      if (acqProgress > item.currentProgress) {
        item.currentProgress = acqProgress;
      }
    }
  }
}

const LOADOUT_CHECK_STATUS_ORDER: Record<LoadoutCheckStatus, number> = {
  forbidden_equipped: 0,
  missing: 1,
  partial: 2,
  pack_from_stash: 3,
  ready: 4,
};

export function RaidPrepPanel({
  taskIndex,
  statusMaps,
  inventoryStacks,
  selectedMapId,
  includeAvailable,
  onIncludeAvailableChange,
  pinnedOnly,
  onPinnedOnlyChange,
  hideMapStrip = false,
}: RaidPrepPanelProps): JSX.Element | null {
  const { locale, t } = useTranslation();
  const state = useAppStore();
  const pinnedTaskIds = state.pinnedTaskIds;
  const repeatableTasks = state.repeatableTasks;

  const choiceForkMap = useMemo(
    () => buildChoiceForkMap(taskIndex, statusMaps, state.traderStatusById),
    [taskIndex, statusMaps, state.traderStatusById]
  );

  const raidMaps = useMemo(
    () => taskIndex.maps.filter((m) => !m.isSynthetic && !isNonRaidMapId(m.mapId)),
    [taskIndex.maps]
  );

  const rawNormalized = normalizeMapBucketId(selectedMapId);
  const activeRaidMap =
    (rawNormalized
      ? raidMaps.find((m) => m.mapId.toLowerCase() === rawNormalized.toLowerCase())
      : null) ??
    raidMaps[0] ??
    null;

  const normalizedSelected = activeRaidMap?.mapId ?? "";

  const mapObjectiveCounts = useMemo(() => {
    const counts = new Map<
      string,
      {
        activeObj: number;
        availableObj: number;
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
          pinnedTasks: new Set(),
          repeatableTasks: new Set(),
        };
        counts.set(mid, bucket);
      }
      return bucket;
    };

    for (const m of raidMaps) {
      ensureBucket(m.mapId);
    }

    for (const task of taskIndex.allTasks) {
      const status = getTaskStatus(task.taskId, statusMaps);
      const isActive = isTaskActiveStatus(status);
      const isAvail = isTaskAvailableStatus(status);
      if (!isActive && !isAvail) continue;

      const isPinned = pinnedTaskIds.has(task.taskId);
      const completedSet = statusMaps.completedConditionIdsByTaskId.get(task.taskId);
      const flat =
        taskIndex.flattenedObjectivesByTaskId.get(task.taskId) ??
        flattenObjectives(task.objectives);

      for (const { node, isLeaf } of flat) {
        if (!isLeaf && !node.requiredItems?.length) continue;
        const mapIds = extractMapIdsFromRef(node.map);
        if (mapIds.length === 0) continue;

        const live = statusMaps.objectiveById.get(node.objectiveId);
        const objIncomplete =
          status !== TaskStatus.Success &&
          live?.state !== ObjectiveProgressState.Complete &&
          !(node.conditionId && completedSet?.has(node.conditionId));
        if (!objIncomplete) continue;

        for (const mid of mapIds) {
          if (isNonRaidMapId(mid)) continue;
          const bucket = ensureBucket(mid);
          if (isActive) bucket.activeObj++;
          else if (isAvail) bucket.availableObj++;
          if (isPinned) {
            bucket.pinnedTasks.add(task.taskId);
          }
        }
      }
    }

    for (const rq of repeatableTasks) {
      if (!isTaskActiveStatus(rq.status) && !isTaskAvailableStatus(rq.status)) continue;
      const isPinned = pinnedTaskIds.has(rq.taskId);
      for (const obj of rq.objectives) {
        if (obj.state === ObjectiveProgressState.Complete) continue;
        for (const mid of extractMapIdsFromRef(obj.map)) {
          if (isNonRaidMapId(mid)) continue;
          const bucket = ensureBucket(mid);
          if (isTaskActiveStatus(rq.status)) {
            bucket.repeatableTasks.add(rq.taskId);
            bucket.activeObj++;
          } else {
            bucket.availableObj++;
          }
          if (isPinned) {
            bucket.pinnedTasks.add(rq.taskId);
          }
        }
      }
    }

    return counts;
  }, [raidMaps, taskIndex, statusMaps, pinnedTaskIds, repeatableTasks]);

  const raidPrep = useMemo(() => {
    if (!normalizedSelected) return null;
    const options: RaidPrepOptions & {
      loadout?: PmcLoadoutSnapshotDto | null;
      cashBalances?: CashBalancesDto | null;
    } = {
      includeAvailable,
      pinnedOnly,
      pinnedTaskIds,
      repeatableTasks,
      ownedKeys: state.ownedKeys,
      loadout: state.loadout,
      cashBalances: state.cashBalances,
    };
    return buildRaidPrepSummary(
      normalizedSelected,
      taskIndex,
      statusMaps,
      inventoryStacks,
      options
    );
  }, [
    normalizedSelected,
    taskIndex,
    statusMaps,
    inventoryStacks,
    includeAvailable,
    pinnedOnly,
    pinnedTaskIds,
    repeatableTasks,
    state.ownedKeys,
    state.loadout,
    state.cashBalances,
  ]);

  const loadoutEval: RaidLoadoutEvaluation | null = useMemo(() => {
    if (!normalizedSelected) return null;
    return evaluateRaidLoadout(
      normalizedSelected,
      taskIndex,
      statusMaps,
      inventoryStacks,
      state.loadout,
      {
        includeAvailable,
        pinnedOnly,
        pinnedTaskIds,
        repeatableTasks,
      }
    );
  }, [
    normalizedSelected,
    taskIndex,
    statusMaps,
    inventoryStacks,
    state.loadout,
    includeAvailable,
    pinnedOnly,
    pinnedTaskIds,
    repeatableTasks,
  ]);

  const sortedLoadoutChecks = useMemo(() => {
    if (!loadoutEval) return [];
    return [...loadoutEval.checks].sort(
      (a, b) =>
        LOADOUT_CHECK_STATUS_ORDER[a.status] - LOADOUT_CHECK_STATUS_ORDER[b.status] ||
        a.taskTitle.localeCompare(b.taskTitle) ||
        a.label.localeCompare(b.label)
    );
  }, [loadoutEval]);

  const firLootItems = useMemo(() => {
    if (!normalizedSelected) return [];
    const mapItems = new Map<
      string,
      {
        key: string;
        label: string;
        totalNeeded: number;
        tasks: Array<{ taskId: string; title: string; isRepeatable?: boolean }>;
      }
    >();

    for (const task of taskIndex.allTasks) {
      const status = getTaskStatus(task.taskId, statusMaps);
      const included =
        isTaskActiveStatus(status) || (includeAvailable && isTaskAvailableStatus(status));
      if (!included || isTaskFailedStatus(status)) continue;
      if (isInactiveBtrChoiceTask(task, taskIndex, statusMaps, pinnedTaskIds)) continue;
      if (pinnedOnly && !pinnedTaskIds.has(task.taskId)) continue;

      const completedSet = statusMaps.completedConditionIdsByTaskId.get(task.taskId);
      const flat =
        taskIndex.flattenedObjectivesByTaskId.get(task.taskId) ??
        flattenObjectives(task.objectives);
      const rawItems: RawObjectiveItemInput[] = [];

      for (const { node } of flat) {
        if (!objectiveMatchesMap(node.map, normalizedSelected)) continue;
        const live = statusMaps.objectiveById.get(node.objectiveId);
        if (
          live?.state === ObjectiveProgressState.Complete ||
          (node.conditionId && completedSet?.has(node.conditionId))
        ) {
          continue;
        }
        const tType = (node.taskType ?? "").trim().toLowerCase();
        if (!FIND_EXTRACT_TYPES.has(tType)) continue;
        const currentProgress = live?.progress?.current ?? live?.quantity?.current ?? 0;

        for (const req of node.requiredItems ?? []) {
          if (!req.foundInRaid || req.isTaskItem === true) continue;
          rawItems.push({
            objectiveId: node.objectiveId,
            objectiveType: node.taskType ?? "",
            conditionText: node.conditionText ?? "",
            requirement: req,
            isHandIn: isHandInObjectiveType(node.taskType),
            isComplete: false,
            currentProgress,
            mapId: normalizedSelected,
          });
        }
      }

      if (rawItems.length === 0) continue;
      syncAcquisitionProgressIntoHandIns(rawItems);

      const taskTitle = getTaskDisplayTitle(task);
      const traderName = taskIndex.traderById.get(task.traderId)?.name ?? task.traderId;
      const pairedList = pairObjectiveItemsForTask(
        task.taskId,
        taskTitle,
        task.traderId,
        traderName,
        status,
        taskIndex.kappaRequiredIds.has(task.taskId),
        false,
        rawItems
      );

      for (const paired of pairedList) {
        if (!paired.foundInRaid || paired.remainingNeeded <= 0) continue;
        const req = paired.requirement;
        const label =
          req.targetItemLabels?.filter(Boolean).join(" / ") || req.targetItemTpls.join(" / ");
        if (!label) continue;
        const key = label.toLowerCase();
        const existing = mapItems.get(key) ?? {
          key,
          label,
          totalNeeded: 0,
          tasks: [],
        };
        existing.totalNeeded += paired.remainingNeeded;
        if (!existing.tasks.some((q) => q.taskId === task.taskId)) {
          existing.tasks.push({
            taskId: task.taskId,
            title: taskTitle,
          });
        }
        mapItems.set(key, existing);
      }
    }

    for (const rq of repeatableTasks) {
      const included =
        isTaskActiveStatus(rq.status) || (includeAvailable && isTaskAvailableStatus(rq.status));
      if (!included || isTaskFailedStatus(rq.status)) continue;
      if (pinnedOnly && !pinnedTaskIds.has(rq.taskId)) continue;

      const rawItems: RawObjectiveItemInput[] = [];
      for (const obj of rq.objectives) {
        if (!objectiveMatchesMap(obj.map, normalizedSelected)) continue;
        if (obj.state === ObjectiveProgressState.Complete) continue;
        const tType = (obj.conditionType ?? "").trim().toLowerCase();
        if (!FIND_EXTRACT_TYPES.has(tType)) continue;

        for (const req of obj.requiredItems ?? []) {
          if (!req.foundInRaid || req.isTaskItem === true) continue;
          rawItems.push({
            objectiveId: obj.objectiveId,
            objectiveType: obj.conditionType ?? "",
            conditionText: obj.text ?? "",
            requirement: req,
            isHandIn: isHandInObjectiveType(obj.conditionType),
            isComplete: false,
            currentProgress: obj.currentCount,
            mapId: normalizedSelected,
          });
        }
      }

      if (rawItems.length === 0) continue;
      syncAcquisitionProgressIntoHandIns(rawItems);

      const traderName =
        rq.traderName || (taskIndex.traderById.get(rq.traderId)?.name ?? rq.traderId);
      const pairedList = pairObjectiveItemsForTask(
        rq.taskId,
        rq.title,
        rq.traderId,
        traderName,
        rq.status,
        false,
        true,
        rawItems
      );

      for (const paired of pairedList) {
        if (!paired.foundInRaid || paired.remainingNeeded <= 0) continue;
        const req = paired.requirement;
        const label =
          req.targetItemLabels?.filter(Boolean).join(" / ") || req.targetItemTpls.join(" / ");
        if (!label) continue;
        const key = label.toLowerCase();
        const existing = mapItems.get(key) ?? {
          key,
          label,
          totalNeeded: 0,
          tasks: [],
        };
        existing.totalNeeded += paired.remainingNeeded;
        if (!existing.tasks.some((q) => q.taskId === rq.taskId)) {
          existing.tasks.push({
            taskId: rq.taskId,
            title: rq.title,
            isRepeatable: true,
          });
        }
        mapItems.set(key, existing);
      }
    }

    return Array.from(mapItems.values()).sort((a, b) => a.label.localeCompare(b.label));
  }, [
    normalizedSelected,
    taskIndex,
    statusMaps,
    includeAvailable,
    pinnedOnly,
    pinnedTaskIds,
    repeatableTasks,
  ]);

  if (!activeRaidMap || !normalizedSelected) {
    return null;
  }

  const constraintKindLabel = (kind: RaidPrepConstraintKind) => {
    switch (kind) {
      case "Weapon":
        return t("maps.constraintWeapon");
      case "Key":
        return t("maps.constraintKey");
      case "Equipment":
        return t("maps.constraintEquipment");
      default:
        return t("maps.constraintSpecial");
    }
  };

  const overallLoadoutBadge = (status: RaidLoadoutEvaluation["overallStatus"]) => {
    switch (status) {
      case "ready":
        return { label: t("loadout.overallReady"), cssClass: "is-ready" };
      case "attention":
        return { label: t("loadout.overallPack"), cssClass: "is-pack" };
      case "missing":
        return { label: t("loadout.overallMissing"), cssClass: "is-missing" };
      case "forbidden":
        return { label: t("loadout.overallForbidden"), cssClass: "is-forbidden" };
      case "unavailable":
        return { label: t("loadout.overallUnavailable"), cssClass: "is-unavailable" };
    }
  };

  const checkStatusBadge = (status: LoadoutCheckStatus) => {
    switch (status) {
      case "ready":
        return { label: t("loadout.statusReady"), cssClass: "is-ready" };
      case "pack_from_stash":
        return { label: t("loadout.statusPackFromStash"), cssClass: "is-pack" };
      case "partial":
        return { label: t("loadout.statusPartial"), cssClass: "is-partial" };
      case "missing":
        return { label: t("loadout.statusMissing"), cssClass: "is-missing" };
      case "forbidden_equipped":
        return { label: t("loadout.statusForbidden"), cssClass: "is-forbidden" };
    }
  };

  const activeMapName = activeRaidMap.name ?? normalizedSelected;
  const exfilReadiness: readonly RaidPrepExfilReadinessItem[] = raidPrep?.exfilReadiness ?? [];
  const totalLootCount = (raidPrep?.taskItemsToExtract.length ?? 0) + firLootItems.length;
  const hasLeftPrepItems = Boolean(
    raidPrep &&
      (raidPrep.bringIntoRaid.length > 0 ||
        raidPrep.requiredKeys.length > 0 ||
        raidPrep.loadoutRequirements.length > 0 ||
        raidPrep.exfilRequirements.length > 0 ||
        totalLootCount > 0)
  );
  const hasPrepObjectives = Boolean(
    raidPrep &&
      (hasLeftPrepItems || exfilReadiness.length > 0 || raidPrep.actionChecklist.length > 0)
  );
  const hasSynergyOrConflict = Boolean(
    raidPrep &&
      (raidPrep.synergyClusters.length > 0 ||
        raidPrep.loadoutConflicts.length > 0 ||
        raidPrep.daytimeWindows.length > 0 ||
        raidPrep.hasTimeWindowConflict)
  );

  const exfilReadinessBadge = (entry: RaidPrepExfilReadinessItem) => {
    switch (entry.status) {
      case "ready":
        return {
          label: t("loadout.statusReady"),
          cssClass: "is-ready is-pouch",
        };
      case "in_stash":
        return {
          label: t("loadout.statusPackFromStash"),
          cssClass: "is-in_stash is-pack is-stash",
        };
      case "missing":
        return {
          label: t("keys.statusMissing"),
          cssClass: "is-missing",
        };
      case "blocked":
        return {
          label: t("loadout.statusForbidden"),
          cssClass: "is-blocked is-forbidden",
        };
      default:
        return {
          label: entry.checks[0]?.passageRequirement || t("event.special"),
          cssClass: "is-info",
        };
    }
  };

  return (
    <section class="nrc-raidprep-panel">
      {/* Compact Raid Map Selector Strip */}
      {!hideMapStrip && (
        <div
          class="nrc-raidprep-map-strip"
          role="group"
          aria-label={t("dashboard.raidPrepMapStripAria")}
        >
          {raidMaps.map((m) => {
            const c = mapObjectiveCounts.get(m.mapId) ?? {
              activeObj: 0,
              availableObj: 0,
              pinnedTasks: new Set<string>(),
              repeatableTasks: new Set<string>(),
            };
            const isActive = m.mapId === normalizedSelected;
            const isDimmed = c.activeObj === 0 && c.availableObj === 0;
            const pinnedCount = c.pinnedTasks.size;
            const repCount = c.repeatableTasks.size;

            return (
              <button
                key={m.mapId}
                type="button"
                class={`nrc-raidprep-map-pill ${isActive ? "is-active" : ""} ${isDimmed ? "is-dimmed" : ""}`}
                aria-pressed={isActive}
                onClick={() => appStore.selectMap(m.mapId)}
              >
                <span class="nrc-raidprep-map-name">{m.name}</span>
                <span class="nrc-raidprep-map-badges nrc-mono">
                  {c.activeObj > 0 && (
                    <span class="nrc-badge-active">
                      {t("maps.activeBadge", { count: c.activeObj })}
                    </span>
                  )}
                  {c.availableObj > 0 && (
                    <span class="nrc-badge-avail">
                      {t("maps.availBadge", { count: c.availableObj })}
                    </span>
                  )}
                  {pinnedCount > 0 && (
                    <span class="nrc-map-pin-pill">
                      {t("pin.countBadge", { count: pinnedCount })}
                    </span>
                  )}
                  {repCount > 0 && (
                    <span class="nrc-badge-rep">
                      {t("repeatable.countBadge", { count: repCount })}
                    </span>
                  )}
                </span>
              </button>
            );
          })}
        </div>
      )}

      {/* Raid Prep Header (always expanded) */}
      <div class="nrc-raidprep-head">
        <div class="nrc-raidprep-title">
          <strong>{t("maps.raidPrepTitle", { map: activeMapName })}</strong>
          {raidPrep && (
            <span class="nrc-mono nrc-text-muted">
              {includeAvailable
                ? t("maps.raidPrepCountActiveAvail", { count: raidPrep.taskCount })
                : t("maps.raidPrepCountActive", { count: raidPrep.taskCount })}
            </span>
          )}
        </div>

        <div class="nrc-filter-toggles">
          <label class="nrc-toggle-chip">
            <input
              type="checkbox"
              checked={pinnedOnly}
              onChange={(e) => onPinnedOnlyChange(e.currentTarget.checked)}
            />
            <span>{t("pin.pinnedOnly")}</span>
          </label>
          {pinnedTaskIds.size > 0 && (
            <button
              type="button"
              class="nrc-btn nrc-btn-xs"
              onClick={() => appStore.clearPinnedTasks()}
            >
              {t("pin.clearPins", { count: pinnedTaskIds.size })}
            </button>
          )}
          <label class="nrc-toggle-chip">
            <input
              type="checkbox"
              checked={includeAvailable}
              onChange={(e) => onIncludeAvailableChange(e.currentTarget.checked)}
            />
            <span>{t("maps.includeAvailable")}</span>
          </label>
        </div>
      </div>

      <div class="nrc-raidprep-body">
        {!loadoutEval?.hasLoadoutData && !hasPrepObjectives ? (
          <p class="nrc-text-muted">
            {t("maps.noIncomplete", { map: activeMapName })}
            {!includeAvailable && t("maps.noIncompleteHint")}
          </p>
        ) : (
          <div class="nrc-raidprep-grid">
            {/* Pre-Raid Loadout Checker */}
            {loadoutEval && (
              <div class="nrc-prep-card nrc-prep-card-wide nrc-loadout-checker">
                <div class="nrc-loadout-head">
                  <h3 class="nrc-prep-card-title">{t("loadout.title")}</h3>
                  {(() => {
                    const badge = overallLoadoutBadge(loadoutEval.overallStatus);
                    return (
                      <span class={`nrc-loadout-overall-pill ${badge.cssClass}`}>
                        {badge.label}
                      </span>
                    );
                  })()}
                </div>

                {!loadoutEval.hasLoadoutData ? (
                  <p class="nrc-text-muted nrc-text-sm">{t("loadout.unavailableHint")}</p>
                ) : (
                  <>
                    <div class="nrc-loadout-equipped-strip">
                      <span class="nrc-loadout-strip-label">{t("loadout.equippedTitle")}</span>
                      {loadoutEval.equippedWeapons.length === 0 &&
                      loadoutEval.equippedGear.length === 0 ? (
                        <span class="nrc-text-muted nrc-text-xs">{t("loadout.noneEquipped")}</span>
                      ) : (
                        <div class="nrc-tag-row">
                          {loadoutEval.equippedWeapons.map((w) => {
                            const modTitle =
                              w.attachedMods.length > 0
                                ? w.attachedMods.map((m) => m.label).join(", ")
                                : undefined;
                            return (
                              <span
                                key={w.slotId || w.templateId}
                                class="nrc-tag nrc-loadout-weapon-chip"
                                title={modTitle}
                              >
                                <span>{w.label}</span>
                                {w.attachedMods.length > 0 && (
                                  <span class="nrc-loadout-mod-count nrc-mono">
                                    {t("loadout.modCount", {
                                      count: formatNumber(w.attachedMods.length, locale),
                                    })}
                                  </span>
                                )}
                              </span>
                            );
                          })}
                          {loadoutEval.equippedGear.map((g, idx) => (
                            <span
                              key={`${g.slotId ?? "gear"}-${g.templateId}-${idx}`}
                              class="nrc-tag"
                              title={g.slotId ?? undefined}
                            >
                              {g.label}
                            </span>
                          ))}
                        </div>
                      )}
                    </div>

                    {sortedLoadoutChecks.length === 0 ? (
                      <p class="nrc-text-muted nrc-text-sm">{t("loadout.noChecks")}</p>
                    ) : (
                      <div class="nrc-loadout-checks">
                        {sortedLoadoutChecks.map((check) => {
                          const badge = checkStatusBadge(check.status);
                          const canOpenTask = taskIndex.taskById.has(check.taskId);
                          const isCountCheck =
                            check.kind === "bring_item" ||
                            check.kind === "task_item" ||
                            check.kind === "exfil_fee";

                          return (
                            <div key={check.id} class={`nrc-loadout-check-row is-${check.status}`}>
                              <span class={`nrc-loadout-status-badge ${badge.cssClass}`}>
                                {badge.label}
                              </span>

                              <div class="nrc-loadout-check-body">
                                <div class="nrc-loadout-check-top">
                                  {canOpenTask ? (
                                    <button
                                      type="button"
                                      class="nrc-link-btn"
                                      onClick={() => appStore.openTaskDrawer(check.taskId)}
                                    >
                                      <strong>{check.taskTitle}</strong>
                                    </button>
                                  ) : (
                                    <strong>{check.taskTitle}</strong>
                                  )}
                                  <span class="nrc-text-muted nrc-text-xs">{check.traderName}</span>
                                  {check.kind === "exfil_fee" && (
                                    <span class="nrc-tag nrc-tag-vex" title={t("tooltip.vex")}>
                                      {t("raidPrep.vexFeeTag")}
                                    </span>
                                  )}
                                  <span class="nrc-loadout-check-label">{check.label}</span>
                                </div>

                                <div class="nrc-loadout-check-meta">
                                  <span class="nrc-text-secondary nrc-text-xs">{check.detail}</span>

                                  {isCountCheck && typeof check.neededCount === "number" && (
                                    <div class="nrc-tag-row nrc-mono">
                                      <span class="nrc-tag">
                                        {t("loadout.packedCount", {
                                          packed: formatNumber(check.packedCount ?? 0, locale),
                                          needed: formatNumber(check.neededCount, locale),
                                        })}
                                      </span>
                                      {(check.inSecuredContainerCount ?? 0) > 0 && (
                                        <span class="nrc-tag nrc-tag-synergy">
                                          {t("loadout.securedCount", {
                                            count: formatNumber(
                                              check.inSecuredContainerCount ?? 0,
                                              locale
                                            ),
                                          })}
                                        </span>
                                      )}
                                      {(check.inStashCount ?? 0) > 0 && (
                                        <span class="nrc-tag">
                                          {t("loadout.inStashCount", {
                                            count: formatNumber(check.inStashCount ?? 0, locale),
                                          })}
                                        </span>
                                      )}
                                      {(check.inTaskStashCount ?? 0) > 0 && (
                                        <span class="nrc-tag">
                                          {t("loadout.inQuestStashCount", {
                                            count: formatNumber(
                                              check.inTaskStashCount ?? 0,
                                              locale
                                            ),
                                          })}
                                        </span>
                                      )}
                                    </div>
                                  )}

                                  {(check.kind === "weapon_mod" ||
                                    check.kind === "equipment" ||
                                    check.kind === "weapon") && (
                                    <div class="nrc-tag-row">
                                      {check.matchedItems && check.matchedItems.length > 0 && (
                                        <span class="nrc-tag nrc-tag-synergy">
                                          {t("loadout.matchedLabel", {
                                            items: check.matchedItems.join(" + "),
                                          })}
                                        </span>
                                      )}
                                      {check.missingItems && check.missingItems.length > 0 && (
                                        <span class="nrc-tag nrc-tag-timegate">
                                          {t("loadout.missingLabel", {
                                            items: check.missingItems.join(", "),
                                          })}
                                        </span>
                                      )}
                                    </div>
                                  )}

                                  {(check.kind === "forbidden_mod" ||
                                    check.kind === "forbidden_gear") &&
                                    check.offendingItems &&
                                    check.offendingItems.length > 0 && (
                                      <div class="nrc-tag-row">
                                        <span class="nrc-tag nrc-tag-forbidden">
                                          {t("loadout.unequipLabel", {
                                            items: check.offendingItems.join(", "),
                                          })}
                                        </span>
                                      </div>
                                    )}
                                </div>
                              </div>
                            </div>
                          );
                        })}
                      </div>
                    )}
                  </>
                )}
              </div>
            )}

            {/* 2-Column Tactical Prep Grid */}
            {raidPrep && hasPrepObjectives ? (
              <>
                {/* Left Column: Keys, Bring Into Raid / Loadout Rules, Loot, Exfil Readiness */}
                <div class="nrc-raidprep-col nrc-raidprep-col-left">
                  {!hasLeftPrepItems ? (
                    <div class="nrc-prep-card nrc-prep-all-clear" role="status">
                      <span>{t("raidPrep.allClear")}</span>
                    </div>
                  ) : (
                    <>
                      {/* Keys to Bring */}
                      {raidPrep.requiredKeys.length > 0 && (
                        <div class="nrc-prep-card">
                          <h3 class="nrc-prep-card-title">
                            {t("keys.title", { count: raidPrep.requiredKeys.length })}
                          </h3>
                          <ul class="nrc-prep-list nrc-keys-list">
                            {raidPrep.requiredKeys.map((req) => {
                              const keyIconUrl = getHandbookIconUrl(
                                state.meta?.itemHandbook,
                                req.templateId
                              );
                              const keyOffers =
                                req.status === "missing"
                                  ? evaluateTraderOffersForTpls([req.templateId], {
                                      traderOffers: state.meta?.traderOffers,
                                      taskIndex,
                                      statusMaps,
                                      traderStatusById: state.traderStatusById,
                                      inventoryStacks,
                                      cashBalances: state.cashBalances,
                                      localeCode: locale,
                                    })
                                  : [];
                              const statusPill =
                                req.status === "ready_in_pouch"
                                  ? { className: "is-pouch", text: t("keys.statusInPouch") }
                                  : req.status === "ready_carried"
                                    ? {
                                        className: "is-carried is-pouch",
                                        text: t("keys.statusCarried"),
                                      }
                                    : req.status === "in_stash"
                                      ? {
                                          className: "is-stash",
                                          text: t("keys.statusInStash", {
                                            count: formatNumber(req.inStashCount, locale),
                                          }),
                                        }
                                      : { className: "is-missing", text: t("keys.statusMissing") };

                              return (
                                <li key={req.templateId} class="nrc-prep-item">
                                  <div class="nrc-prep-item-top">
                                    <span class="nrc-prep-item-label">
                                      {keyIconUrl && (
                                        <img
                                          class="nrc-item-icon"
                                          src={keyIconUrl}
                                          alt=""
                                          loading="lazy"
                                          onError={(e) => {
                                            (e.currentTarget as HTMLImageElement).style.display =
                                              "none";
                                          }}
                                        />
                                      )}
                                      <span>{req.label}</span>
                                      {req.room && (
                                        <span class="nrc-text-muted nrc-text-xs">
                                          {" "}
                                          · {req.room}
                                        </span>
                                      )}
                                      {req.optional && (
                                        <span class="nrc-tag">{t("keys.optional")}</span>
                                      )}
                                    </span>
                                    <div class="nrc-tag-row">
                                      {req.remainingUses !== null && req.maxUses !== null && (
                                        <span class="nrc-mono nrc-text-xs nrc-text-muted">
                                          {t("keys.usesRemaining", {
                                            remaining: formatNumber(req.remainingUses, locale),
                                            max: formatNumber(req.maxUses, locale),
                                          })}
                                        </span>
                                      )}
                                      <span
                                        class={`nrc-tag nrc-key-status-badge ${statusPill.className}`}
                                      >
                                        {statusPill.text}
                                      </span>
                                    </div>
                                  </div>
                                  <div class="nrc-prep-item-tasks">
                                    {req.tasks.map((q) =>
                                      taskIndex.taskById.has(q.taskId) ? (
                                        <button
                                          key={q.taskId}
                                          type="button"
                                          class="nrc-link-chip"
                                          onClick={() => appStore.openTaskDrawer(q.taskId)}
                                        >
                                          {q.title}
                                        </button>
                                      ) : (
                                        <span key={q.taskId} class="nrc-tag">
                                          {q.title}
                                        </span>
                                      )
                                    )}
                                  </div>
                                  {keyOffers.length > 0 && (
                                    <div class="nrc-prep-item-offers">
                                      <TraderOffersBadge
                                        offers={keyOffers}
                                        cashBalances={state.cashBalances}
                                        compact
                                      />
                                    </div>
                                  )}
                                </li>
                              );
                            })}
                          </ul>
                        </div>
                      )}

                      {/* Bring Into Raid */}
                      {raidPrep.bringIntoRaid.length > 0 && (
                        <div class="nrc-prep-card">
                          <h3 class="nrc-prep-card-title">
                            {t("maps.bringIntoRaid", { count: raidPrep.bringIntoRaid.length })}
                          </h3>
                          <ul class="nrc-prep-list">
                            {raidPrep.bringIntoRaid.map((item) => {
                              const itemIconUrl = getHandbookIconUrl(
                                state.meta?.itemHandbook,
                                item.tpl
                              );
                              const itemOffers =
                                !item.isExfilFee && item.tpl
                                  ? evaluateTraderOffersForTpls([item.tpl], {
                                      traderOffers: state.meta?.traderOffers,
                                      taskIndex,
                                      statusMaps,
                                      traderStatusById: state.traderStatusById,
                                      inventoryStacks,
                                      cashBalances: state.cashBalances,
                                      localeCode: locale,
                                    })
                                  : [];
                              return (
                                <li key={item.key} class="nrc-prep-item">
                                  <div class="nrc-prep-item-top">
                                    <span class="nrc-prep-item-label">
                                      {itemIconUrl && (
                                        <img
                                          class="nrc-item-icon"
                                          src={itemIconUrl}
                                          alt=""
                                          loading="lazy"
                                          onError={(e) => {
                                            (e.currentTarget as HTMLImageElement).style.display =
                                              "none";
                                          }}
                                        />
                                      )}
                                      <strong class="nrc-mono">
                                        {formatNumber(item.totalNeeded, locale)}×
                                      </strong>{" "}
                                      {item.label}
                                      {item.isExfilFee && (
                                        <span class="nrc-tag nrc-tag-vex" title={t("tooltip.vex")}>
                                          {item.exfilNames && item.exfilNames.length > 0
                                            ? t("raidPrep.vexFeeWithNames", {
                                                exfils: item.exfilNames.join(", "),
                                              })
                                            : item.note || t("raidPrep.vexFeeTag")}
                                        </span>
                                      )}
                                      {item.isSpecialItem && (
                                        <span class="nrc-tag nrc-tag-event is-event">
                                          {t("event.special")}
                                        </span>
                                      )}
                                    </span>
                                    {item.tpl && (
                                      <span
                                        class={`nrc-mono nrc-text-xs ${item.inStashCount >= item.totalNeeded ? "nrc-ok-text" : "nrc-warn-text"}`}
                                      >
                                        {t("maps.stashCount", {
                                          count: formatNumber(item.inStashCount, locale),
                                        })}
                                      </span>
                                    )}
                                  </div>
                                  <div class="nrc-prep-item-tasks">
                                    {item.tasks.map((q) => {
                                      const canOpen = taskIndex.taskById.has(q.taskId);
                                      return canOpen ? (
                                        <button
                                          key={q.taskId}
                                          type="button"
                                          class="nrc-link-chip"
                                          onClick={() => appStore.openTaskDrawer(q.taskId)}
                                        >
                                          {q.title} ({formatNumber(q.count, locale)}×)
                                        </button>
                                      ) : (
                                        <span key={q.taskId} class="nrc-tag">
                                          {q.title} ({formatNumber(q.count, locale)}×)
                                        </span>
                                      );
                                    })}
                                  </div>
                                  {itemOffers.length > 0 && (
                                    <div class="nrc-prep-item-offers">
                                      <TraderOffersBadge
                                        offers={itemOffers}
                                        cashBalances={state.cashBalances}
                                        compact
                                      />
                                    </div>
                                  )}
                                </li>
                              );
                            })}
                          </ul>
                        </div>
                      )}

                      {/* Required Gear & Weapons / Loadout Rules */}
                      {raidPrep.loadoutRequirements.length > 0 && (
                        <div class="nrc-prep-card">
                          <h3 class="nrc-prep-card-title">
                            {t("maps.requiredGear", { count: raidPrep.loadoutRequirements.length })}
                          </h3>
                          <ul class="nrc-prep-list">
                            {raidPrep.loadoutRequirements.map((req, idx) => (
                              <li key={`${req.kind}-${idx}`} class="nrc-prep-item">
                                <div class="nrc-prep-item-top">
                                  <span class="nrc-prep-item-label">
                                    <span class="nrc-tag">{constraintKindLabel(req.kind)}</span>{" "}
                                    <span>{req.summary}</span>
                                  </span>
                                </div>
                                <div class="nrc-prep-item-tasks">
                                  {req.tasks.map((q) => {
                                    const canOpen = taskIndex.taskById.has(q.taskId);
                                    return canOpen ? (
                                      <button
                                        key={q.taskId}
                                        type="button"
                                        class="nrc-link-chip"
                                        onClick={() => appStore.openTaskDrawer(q.taskId)}
                                      >
                                        {q.title}
                                      </button>
                                    ) : (
                                      <span key={q.taskId} class="nrc-tag">
                                        {q.title}
                                      </span>
                                    );
                                  })}
                                </div>
                              </li>
                            ))}
                          </ul>
                        </div>
                      )}

                      {/* Loot / Acquire In Raid */}
                      {totalLootCount > 0 && (
                        <div class="nrc-prep-card">
                          <h3 class="nrc-prep-card-title">
                            {t("maps.lootInRaid", { count: totalLootCount })}
                          </h3>
                          <ul class="nrc-prep-list">
                            {raidPrep.taskItemsToExtract.map((item) => (
                              <li key={`qi-${item.key}`} class="nrc-prep-item">
                                <div class="nrc-prep-item-top">
                                  <span class="nrc-prep-item-label">
                                    <strong class="nrc-mono">
                                      {formatNumber(item.totalNeeded, locale)}×
                                    </strong>{" "}
                                    {item.label}{" "}
                                    <span class="nrc-tag nrc-tag-kappa">
                                      {t("maps.questItemTag")}
                                    </span>
                                  </span>
                                </div>
                                <div class="nrc-prep-item-tasks">
                                  {item.tasks.map((q) => {
                                    const canOpen = taskIndex.taskById.has(q.taskId);
                                    return canOpen ? (
                                      <button
                                        key={q.taskId}
                                        type="button"
                                        class="nrc-link-chip"
                                        onClick={() => appStore.openTaskDrawer(q.taskId)}
                                      >
                                        {q.title}
                                      </button>
                                    ) : (
                                      <span key={q.taskId} class="nrc-tag">
                                        {q.title}
                                      </span>
                                    );
                                  })}
                                </div>
                              </li>
                            ))}
                            {firLootItems.map((item) => (
                              <li key={`fir-${item.key}`} class="nrc-prep-item">
                                <div class="nrc-prep-item-top">
                                  <span class="nrc-prep-item-label">
                                    <strong class="nrc-mono">
                                      {formatNumber(item.totalNeeded, locale)}×
                                    </strong>{" "}
                                    {item.label}{" "}
                                    <span class="nrc-fir-badge" title={t("tooltip.fir")}>
                                      {t("maps.firLootTag")}
                                    </span>
                                  </span>
                                </div>
                                <div class="nrc-prep-item-tasks">
                                  {item.tasks.map((q) =>
                                    q.isRepeatable || !taskIndex.taskById.has(q.taskId) ? (
                                      <span key={q.taskId} class="nrc-tag">
                                        {q.title}
                                      </span>
                                    ) : (
                                      <button
                                        key={q.taskId}
                                        type="button"
                                        class="nrc-link-chip"
                                        onClick={() => appStore.openTaskDrawer(q.taskId)}
                                      >
                                        {q.title}
                                      </button>
                                    )
                                  )}
                                </div>
                              </li>
                            ))}
                          </ul>
                        </div>
                      )}

                      {/* Required Exfils & Transits */}
                      {raidPrep.exfilRequirements.length > 0 && (
                        <div class="nrc-prep-card">
                          <h3 class="nrc-prep-card-title">
                            {t("raidPrep.requiredExfilsTitle", {
                              count: raidPrep.exfilRequirements.length,
                            })}
                          </h3>
                          <ul class="nrc-prep-list">
                            {raidPrep.exfilRequirements.map((exfil: RaidPrepExfilRequirement) => {
                              const hasDistinctRawName =
                                Boolean(exfil.exitName) &&
                                exfil.exitName.trim().toLowerCase() !==
                                  exfil.displayName.trim().toLowerCase();
                              const feeLabel =
                                exfil.requiredItemCount > 0 && exfil.requiredItemLabel
                                  ? `${formatNumber(exfil.requiredItemCount, locale)} ${exfil.requiredItemLabel}`
                                  : "";
                              const reqLower = (exfil.passageRequirement ?? "")
                                .trim()
                                .toLowerCase();
                              const slot = exfil.requiredSlot?.trim() || "";
                              let passageTag: string | null = null;
                              let passageClass = "";

                              if (reqLower === "empty" || (slot && reqLower === "requiredslot")) {
                                if (reqLower === "empty" && slot.toLowerCase() === "backpack") {
                                  passageTag = t("raidPrep.noBackpack");
                                } else if (reqLower === "empty" && slot) {
                                  passageTag = t("raidPrep.emptySlot", { slot });
                                } else if (reqLower === "empty") {
                                  passageTag = t("raidPrep.badgeEmptySlot");
                                } else {
                                  passageTag = t("raidPrep.requiredSlot", { slot });
                                }
                                passageClass = "is-slot";
                              } else if (slot) {
                                passageTag = t("raidPrep.requiredSlot", { slot });
                                passageClass = "is-slot";
                              } else if (reqLower === "scavcooperation") {
                                passageTag = t("raidPrep.badgeScavCoop");
                                passageClass = "is-coop";
                              } else if (reqLower === "train") {
                                passageTag = t("raidPrep.badgeTrain");
                                passageClass = "is-train";
                              } else if (reqLower === "timer") {
                                passageTag = t("raidPrep.badgeTimer");
                                passageClass = "is-timer";
                              } else if (reqLower === "worldevent") {
                                passageTag = t("raidPrep.badgeWorldEvent");
                                passageClass = "is-event";
                              } else if (
                                reqLower &&
                                reqLower !== "none" &&
                                reqLower !== "transferitem" &&
                                reqLower !== "transit"
                              ) {
                                passageTag = exfil.passageRequirement;
                              }

                              return (
                                <li key={exfil.key} class="nrc-prep-item">
                                  <div class="nrc-prep-item-top">
                                    <span class="nrc-prep-item-label nrc-exfil-item-label">
                                      <strong>{exfil.displayName}</strong>
                                      {hasDistinctRawName && (
                                        <span class="nrc-mono nrc-text-xs nrc-text-muted">
                                          ({exfil.exitName})
                                        </span>
                                      )}
                                    </span>
                                    <span class="nrc-tag-row">
                                      {exfil.isPaidVex && (
                                        <span class="nrc-tag nrc-tag-vex" title={t("tooltip.vex")}>
                                          {feeLabel
                                            ? t("raidPrep.badgePaidVexWithFee", { fee: feeLabel })
                                            : t("raidPrep.badgePaidVex")}
                                        </span>
                                      )}
                                      {exfil.isTransit && (
                                        <span class="nrc-tag nrc-tag-transit">
                                          {t("raidPrep.badgeTransit")}
                                        </span>
                                      )}
                                      {passageTag && (
                                        <span class={`nrc-tag nrc-tag-passage ${passageClass}`}>
                                          {passageTag}
                                        </span>
                                      )}
                                    </span>
                                  </div>
                                  {exfil.requirementTip && (
                                    <p class="nrc-text-muted nrc-text-xs nrc-exfil-tip">
                                      {exfil.requirementTip}
                                    </p>
                                  )}
                                  {exfil.taskIds.length > 0 && (
                                    <div class="nrc-prep-item-tasks">
                                      {exfil.taskIds.map((tid, tIdx) => {
                                        const title = exfil.taskTitles[tIdx] ?? tid;
                                        return taskIndex.taskById.has(tid) ? (
                                          <button
                                            key={tid}
                                            type="button"
                                            class="nrc-link-chip"
                                            onClick={() => appStore.openTaskDrawer(tid)}
                                          >
                                            {title}
                                          </button>
                                        ) : (
                                          <span key={tid} class="nrc-tag">
                                            {title}
                                          </span>
                                        );
                                      })}
                                    </div>
                                  )}
                                </li>
                              );
                            })}
                          </ul>
                        </div>
                      )}
                    </>
                  )}

                  {/* Exfil Readiness (conditional map extracts) */}
                  {exfilReadiness.length > 0 && (
                    <div class="nrc-prep-card nrc-exfil-readiness-card">
                      <h3 class="nrc-prep-card-title">{t("raidPrep.exfilReadiness")}</h3>
                      <ul class="nrc-prep-list">
                        {exfilReadiness.map((entry, idx) => {
                          const badge = exfilReadinessBadge(entry);
                          const hasDistinctRaw =
                            Boolean(entry.exitName) &&
                            entry.exitName.trim().toLowerCase() !==
                              entry.displayName.trim().toLowerCase();

                          return (
                            <li
                              key={`${entry.exitName}-${idx}`}
                              class={`nrc-prep-item is-${entry.status}`}
                            >
                              <div class="nrc-prep-item-top">
                                <span class="nrc-prep-item-label nrc-exfil-item-label">
                                  <strong>{entry.displayName}</strong>
                                  {hasDistinctRaw && (
                                    <span class="nrc-mono nrc-text-xs nrc-text-muted">
                                      ({entry.exitName})
                                    </span>
                                  )}
                                </span>
                                <span class="nrc-tag-row">
                                  <span class={`nrc-tag nrc-exfil-status-badge ${badge.cssClass}`}>
                                    {badge.label}
                                  </span>
                                </span>
                              </div>
                              {entry.checks.length > 0 && (
                                <ul class="nrc-exfil-checks">
                                  {entry.checks.map((check, cIdx) => {
                                    const toneClass =
                                      check.status === "in_stash"
                                        ? "nrc-gold-text"
                                        : check.status === "missing" || check.status === "blocked"
                                          ? "nrc-warn-text"
                                          : "nrc-text-muted";
                                    return (
                                      <li
                                        key={`${check.passageRequirement}-${check.label}-${cIdx}`}
                                        class={`${toneClass} nrc-text-xs nrc-exfil-tip`}
                                      >
                                        <strong>{check.label}:</strong> {check.detail}
                                      </li>
                                    );
                                  })}
                                </ul>
                              )}
                              {entry.requirementTips.map((tip, tIdx) => (
                                <p
                                  key={`tip-${tIdx}`}
                                  class="nrc-text-muted nrc-text-xs nrc-exfil-tip"
                                >
                                  {tip}
                                </p>
                              ))}
                            </li>
                          );
                        })}
                      </ul>
                    </div>
                  )}
                </div>

                {/* Right Column: Map Synergy / Conflict callouts + Active/Pinned & Operational Tasks */}
                <div class="nrc-raidprep-col nrc-raidprep-col-right">
                  {hasSynergyOrConflict && (
                    <div class="nrc-prep-card nrc-synergy-card">
                      <h3 class="nrc-prep-card-title">{t("maps.synergiesTitle")}</h3>

                      {raidPrep.daytimeWindows.length > 0 && (
                        <div
                          class={`nrc-time-banner ${raidPrep.hasTimeWindowConflict ? "is-conflict" : ""}`}
                        >
                          <span>
                            {t("maps.timeWindowBanner", {
                              windows: raidPrep.daytimeWindows
                                .map((w) => `${formatHourPad(w.from)}–${formatHourPad(w.to)}`)
                                .join(" · "),
                            })}
                          </span>
                          {raidPrep.hasTimeWindowConflict && (
                            <span class="nrc-warn-text nrc-mono">
                              {t("maps.timeWindowConflictBanner")}
                            </span>
                          )}
                        </div>
                      )}

                      {raidPrep.loadoutConflicts.length > 0 && (
                        <div class="nrc-synergy-list">
                          {raidPrep.loadoutConflicts.map((conflict, idx) => (
                            <div key={`${conflict.kind}-${idx}`} class="nrc-conflict-row">
                              <span class="nrc-tag nrc-tag-derank">{t("maps.conflictBadge")}</span>
                              <span>{conflict.summary}</span>
                            </div>
                          ))}
                        </div>
                      )}

                      {raidPrep.synergyClusters.length > 0 && (
                        <div class="nrc-synergy-list">
                          {raidPrep.synergyClusters.map((cluster) => (
                            <div key={cluster.id} class="nrc-synergy-row">
                              <span class="nrc-tag nrc-tag-synergy">{t("maps.synergyBadge")}</span>
                              <strong>{cluster.summary}</strong>
                              <span class="nrc-text-muted nrc-text-xs">
                                {cluster.taskTitles.join(" · ")}
                              </span>
                            </div>
                          ))}
                        </div>
                      )}
                    </div>
                  )}

                  {/* Action Checklist (Active + optional Available + Active/Available Repeatables) */}
                  <div class="nrc-prep-card">
                    <h3 class="nrc-prep-card-title">
                      {t("maps.actionChecklist", { count: raidPrep.actionChecklist.length })}
                    </h3>
                    {raidPrep.actionChecklist.length === 0 ? (
                      <p class="nrc-text-muted nrc-text-sm">{t("maps.noActionObjs")}</p>
                    ) : (
                      <div class="nrc-checklist-groups">
                        {raidPrep.actionChecklist.map((group) => {
                          const expiry = group.isRepeatable
                            ? formatUnlockCountdown(group.endTimeUnix)
                            : "";
                          const taskObj = !group.isRepeatable
                            ? taskIndex.taskById.get(group.taskId)
                            : undefined;
                          const fork = taskObj
                            ? getChoiceComparisonForTask(taskObj.taskId, choiceForkMap)
                            : null;
                          const derankRisks = taskObj
                            ? collectTaskDerankRisks(
                                taskObj,
                                taskIndex,
                                state.traderStatusById,
                                fork
                              )
                            : [];
                          const hasWarnings = Boolean(fork || derankRisks.length > 0);
                          return (
                            <div
                              key={group.taskId}
                              class={`nrc-checklist-task ${group.isRepeatable ? "is-repeatable" : ""}`}
                            >
                              <div class="nrc-checklist-task-head">
                                {group.isRepeatable ? (
                                  <span class="nrc-trader-inline">
                                    <span
                                      class="nrc-trader-dot"
                                      style={{ backgroundColor: group.traderColor }}
                                    />
                                    <strong>{group.title}</strong>
                                  </span>
                                ) : (
                                  <button
                                    type="button"
                                    class="nrc-link-btn"
                                    onClick={() => appStore.openTaskDrawer(group.taskId)}
                                  >
                                    <span
                                      class="nrc-trader-dot"
                                      style={{ backgroundColor: group.traderColor }}
                                    />
                                    <strong>{group.title}</strong>
                                  </button>
                                )}
                                <span class="nrc-text-muted nrc-text-xs">{group.traderName}</span>
                                {group.isRepeatable && (
                                  <RepeatableCategoryBadge
                                    category={group.repeatableCategory}
                                    compact
                                  />
                                )}
                                {expiry && (
                                  <span class="nrc-timegate-pill">
                                    {t("repeatable.expiresIn", { duration: expiry })}
                                  </span>
                                )}
                                <TaskStatusBadge status={group.status} compact />
                                <span class="nrc-checklist-pin">
                                  <PinTaskButton
                                    taskId={group.taskId}
                                    pinned={pinnedTaskIds.has(group.taskId)}
                                    compact
                                  />
                                </span>
                              </div>
                              {hasWarnings && (
                                <div class="nrc-task-warning-row">
                                  <ChoiceForkBadge taskId={group.taskId} fork={fork} compact />
                                  <DerankRiskBadge risks={derankRisks} compact />
                                </div>
                              )}
                              <ul class="nrc-checklist-objs">
                                {group.objectives.map((obj) => (
                                  <li key={obj.objectiveId} class="nrc-checklist-obj">
                                    <span class="nrc-tag">
                                      {formatObjectiveTypeLabel(obj.taskType, locale)}
                                    </span>
                                    <div class="nrc-checklist-obj-body">
                                      <span class="nrc-checklist-obj-text">{obj.text}</span>
                                      <div class="nrc-obj-tags">
                                        <RaidConstraintsPills
                                          constraints={obj.raidConstraints}
                                          daytimeFrom={obj.daytimeFrom}
                                          daytimeTo={obj.daytimeTo}
                                        />
                                      </div>
                                    </div>
                                    {obj.required > 1 && (
                                      <span class="nrc-mono nrc-text-muted">
                                        {formatNumber(obj.current, locale)}/
                                        {formatNumber(obj.required, locale)}
                                      </span>
                                    )}
                                  </li>
                                ))}
                              </ul>
                            </div>
                          );
                        })}
                      </div>
                    )}
                  </div>
                </div>
              </>
            ) : (
              <div class="nrc-prep-card nrc-prep-card-wide">
                <p class="nrc-text-muted">
                  {t("maps.noIncomplete", { map: activeMapName })}
                  {!includeAvailable && t("maps.noIncompleteHint")}
                </p>
              </div>
            )}
          </div>
        )}
      </div>
    </section>
  );
}
