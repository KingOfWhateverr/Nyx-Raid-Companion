import type {
  RepeatableTaskDto,
  RepeatableTaskObjectiveDto,
  RequiredItemInventoryStackDto,
  TaskItemRequirementDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import {
  type ItemQualifierInfo,
  isAcquisitionObjectiveType,
  isHandInObjectiveType,
  pairObjectiveItemsForTask,
  type RawObjectiveItemInput,
  stackMatchesQualifiers,
} from "./itemAllocation";
import {
  type BuiltTaskIndex,
  extractMapIdsFromRef,
  flattenObjectives,
  getTaskStatus,
  isInactiveBtrChoiceTask,
  isNonRaidMapId,
  isRepeatableTaskExpired,
  isTaskActiveStatus,
  isTaskAvailableStatus,
  type LiveStatusMaps,
} from "./taskIndex";

export const EXPIRING_SOON_THRESHOLD_SECONDS = 7200;

export interface EvaluatedRepeatableTask {
  task: RepeatableTaskDto;
  isInstantTurnIn: boolean;
  readyObjectivesCount: number;
  totalObjectivesCount: number;
  isActive: boolean;
  isAvailable: boolean;
  isExpired: boolean;
  isExpiringSoon: boolean;
  remainingSeconds: number;
  synergyMapIds: string[];
  synergyMapNames: string[];
  synergyStoryTaskCount: number;
  synergyStoryCountByMapId: Record<string, number>;
  primaryMapId: string | null;
}

function isRepeatableObjectiveComplete(obj: RepeatableTaskObjectiveDto): boolean {
  if (obj.state === ObjectiveProgressState.Complete) {
    return true;
  }
  return obj.requiredCount > 0 && obj.currentCount >= obj.requiredCount;
}

function buildQualifiers(req: TaskItemRequirementDto): ItemQualifierInfo {
  return {
    dogtagLevel: req.dogtagLevel ?? null,
    minDurability: req.minDurability ?? null,
    maxDurability: req.maxDurability ?? null,
    isEncoded: req.isEncoded === true,
  };
}

function isSingleRequirementCoveredInStacks(
  req: TaskItemRequirementDto,
  currentProgress: number,
  fallbackRequiredCount: number,
  inventoryStacks: readonly RequiredItemInventoryStackDto[]
): boolean {
  if (!req || req.isTaskItem === true) {
    return false;
  }
  const tpls = (req.targetItemTpls ?? []).map((t) => t.trim().toLowerCase()).filter(Boolean);
  if (tpls.length === 0) {
    return false;
  }
  const totalReq = req.quantity > 0 ? req.quantity : Math.max(0, fallbackRequiredCount);
  if (totalReq <= 0) {
    return false;
  }
  const remaining = Math.max(0, totalReq - Math.max(0, currentProgress));
  if (remaining === 0) {
    return true;
  }

  const tplSet = new Set(tpls);
  const qualifiers = buildQualifiers(req);
  let available = 0;
  for (const stack of inventoryStacks) {
    if (stack.count <= 0) continue;
    if (req.foundInRaid && stack.foundInRaid !== true) continue;
    if (stackMatchesQualifiers(tplSet, qualifiers, stack)) {
      available += stack.count;
      if (available >= remaining) {
        return true;
      }
    }
  }
  return false;
}

function evaluateObjectiveCoverage(
  repeatableTask: RepeatableTaskDto,
  inventoryStacks: readonly RequiredItemInventoryStackDto[]
): {
  isInstantTurnIn: boolean;
  readyObjectivesCount: number;
  totalObjectivesCount: number;
} {
  const objectives = repeatableTask.objectives ?? [];
  const totalObjectivesCount = objectives.length;
  if (totalObjectivesCount === 0) {
    return { isInstantTurnIn: false, readyObjectivesCount: 0, totalObjectivesCount: 0 };
  }

  let readyObjectivesCount = 0;
  let allIncompleteHaveItems = true;
  let hasInvalidTaskItemReq = false;
  const rawItems: RawObjectiveItemInput[] = [];

  for (const obj of objectives) {
    const complete = isRepeatableObjectiveComplete(obj);
    if (complete) {
      readyObjectivesCount++;
    } else {
      const reqs = obj.requiredItems ?? [];
      if (reqs.length === 0) {
        allIncompleteHaveItems = false;
      } else {
        const allReqsCovered = reqs.every((req) =>
          isSingleRequirementCoveredInStacks(
            req,
            obj.currentCount,
            obj.requiredCount,
            inventoryStacks
          )
        );
        if (allReqsCovered) {
          readyObjectivesCount++;
        } else {
          allIncompleteHaveItems = false;
        }
      }
    }

    for (const req of obj.requiredItems ?? []) {
      if (req.isTaskItem === true) {
        if (!complete) {
          hasInvalidTaskItemReq = true;
        }
        continue;
      }
      if (!req.targetItemTpls?.length) {
        if (!complete) {
          allIncompleteHaveItems = false;
        }
        continue;
      }
      const normalizedReq: TaskItemRequirementDto =
        req.quantity > 0 ? req : { ...req, quantity: Math.max(0, obj.requiredCount) };
      if (normalizedReq.quantity <= 0) {
        if (!complete) {
          allIncompleteHaveItems = false;
        }
        continue;
      }
      rawItems.push({
        objectiveId: obj.objectiveId,
        objectiveType: obj.conditionType || "",
        conditionText: obj.text || "",
        requirement: normalizedReq,
        isHandIn: isHandInObjectiveType(obj.conditionType),
        isComplete: complete,
        currentProgress: Math.max(0, obj.currentCount || 0),
        mapId: extractMapIdsFromRef(obj.map).find((id) => !isNonRaidMapId(id)) ?? null,
      });
    }
  }

  if (!allIncompleteHaveItems || hasInvalidTaskItemReq) {
    return { isInstantTurnIn: false, readyObjectivesCount, totalObjectivesCount };
  }

  // Verify simultaneous coverage across all paired item requirements using a task-local pool
  // (FIR requirements reserve FIR stacks first; non-FIR requirements consume non-FIR first).
  const paired = pairObjectiveItemsForTask(
    repeatableTask.taskId,
    repeatableTask.title,
    repeatableTask.traderId,
    repeatableTask.traderName,
    repeatableTask.status,
    false,
    true,
    rawItems
  ).filter((item) => item.remainingNeeded > 0);

  if (paired.length === 0) {
    return { isInstantTurnIn: true, readyObjectivesCount, totalObjectivesCount };
  }

  const pool = inventoryStacks
    .filter((s) => s.count > 0 && s.templateId)
    .map((s, idx) => ({ stack: s, remaining: s.count, idx }));

  paired.sort((a, b) => {
    if (a.foundInRaid !== b.foundInRaid) {
      return a.foundInRaid ? -1 : 1;
    }
    return a.requirement.targetItemTpls.length - b.requirement.targetItemTpls.length;
  });

  for (const item of paired) {
    const tplSet = new Set(
      item.requirement.targetItemTpls.map((t) => t.trim().toLowerCase()).filter(Boolean)
    );
    const qualifiers = buildQualifiers(item.requirement);
    const candidates = pool
      .filter(
        (entry) =>
          entry.remaining > 0 &&
          stackMatchesQualifiers(tplSet, qualifiers, entry.stack) &&
          (!item.foundInRaid || entry.stack.foundInRaid === true)
      )
      .sort((a, b) => {
        if (!item.foundInRaid && a.stack.foundInRaid !== b.stack.foundInRaid) {
          return a.stack.foundInRaid ? 1 : -1;
        }
        const dogA = a.stack.dogtagLevel ?? -1;
        const dogB = b.stack.dogtagLevel ?? -1;
        if (dogA !== dogB) return dogA - dogB;
        const durA = a.stack.durabilityPercent ?? -1;
        const durB = b.stack.durabilityPercent ?? -1;
        if (durA !== durB) return durA - durB;
        return a.idx - b.idx;
      });

    let need = item.remainingNeeded;
    for (const candidate of candidates) {
      if (need <= 0) break;
      const take = Math.min(need, candidate.remaining);
      candidate.remaining -= take;
      need -= take;
    }
    if (need > 0) {
      return { isInstantTurnIn: false, readyObjectivesCount, totalObjectivesCount };
    }
  }

  return { isInstantTurnIn: true, readyObjectivesCount, totalObjectivesCount };
}

function buildActiveStoryMapCoverage(
  taskIndex: BuiltTaskIndex | null | undefined,
  statusMaps: LiveStatusMaps | null | undefined
): {
  activeStoryTasksByMap: Map<string, Set<string>>;
  allActiveRaidStoryTaskIds: Set<string>;
} {
  const activeStoryTasksByMap = new Map<string, Set<string>>();
  const allActiveRaidStoryTaskIds = new Set<string>();
  if (!taskIndex) {
    return { activeStoryTasksByMap, allActiveRaidStoryTaskIds };
  }

  for (const task of taskIndex.allTasks) {
    if (isInactiveBtrChoiceTask(task, taskIndex, statusMaps)) {
      continue;
    }

    const status = getTaskStatus(task.taskId, statusMaps);
    if (!isTaskActiveStatus(status)) {
      continue;
    }

    const completedSet = statusMaps?.completedConditionIdsByTaskId.get(task.taskId);
    const flat =
      taskIndex.flattenedObjectivesByTaskId.get(task.taskId) ?? flattenObjectives(task.objectives);

    const incompleteMaps = new Set<string>();
    const allMaps = new Set<string>();

    for (const { node: obj } of flat) {
      const mapIds = extractMapIdsFromRef(obj.map).filter((id) => !isNonRaidMapId(id));
      if (mapIds.length === 0) continue;

      for (const mid of mapIds) {
        allMaps.add(mid);
      }

      const live = statusMaps?.objectiveById.get(obj.objectiveId);
      const isDone =
        live?.state === ObjectiveProgressState.Complete ||
        Boolean(obj.conditionId && completedSet?.has(obj.conditionId));
      if (!isDone) {
        for (const mid of mapIds) {
          incompleteMaps.add(mid);
        }
      }
    }

    const taskMaps =
      incompleteMaps.size > 0
        ? incompleteMaps
        : status === TaskStatus.AvailableForFinish
          ? allMaps
          : incompleteMaps;

    if (taskMaps.size === 0) {
      continue;
    }

    allActiveRaidStoryTaskIds.add(task.taskId);
    for (const mid of taskMaps) {
      let set = activeStoryTasksByMap.get(mid);
      if (!set) {
        set = new Set<string>();
        activeStoryTasksByMap.set(mid, set);
      }
      set.add(task.taskId);
    }
  }

  return { activeStoryTasksByMap, allActiveRaidStoryTaskIds };
}

function isMaplessTurnInObjective(obj: RepeatableTaskObjectiveDto): boolean {
  const cType = obj.conditionType ?? "";
  if (isHandInObjectiveType(cType) || isAcquisitionObjectiveType(cType)) {
    return true;
  }
  const hasExplicitAnyRaidMap = extractMapIdsFromRef(obj.map).some((id) => {
    const lower = id.toLowerCase();
    return lower === "any" || lower === "any_location";
  });
  return Boolean(obj.requiredItems?.length) && !hasExplicitAnyRaidMap && !cType.trim();
}

function resolveRepeatableEndUnix(repeatableTask: RepeatableTaskDto): number | null {
  const raw =
    repeatableTask.endTimeUnix ??
    (repeatableTask as { endTimestampUnix?: number | null }).endTimestampUnix ??
    null;
  if (raw !== null && raw !== undefined && Number.isFinite(raw) && raw > 0) {
    return Math.floor(raw);
  }
  return null;
}

export function evaluateRepeatableTasks(
  repeatableTasks: readonly RepeatableTaskDto[] | null | undefined,
  taskIndex: BuiltTaskIndex | null | undefined,
  statusMaps: LiveStatusMaps | null | undefined,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  nowUnix: number = Math.floor(Date.now() / 1000),
  options?: { excludeExpired?: boolean }
): EvaluatedRepeatableTask[] {
  if (!repeatableTasks || repeatableTasks.length === 0) {
    return [];
  }

  const stacks = inventoryStacks ?? [];
  const nowSec = Math.floor(nowUnix);
  const excludeExpired = options?.excludeExpired === true;
  const { activeStoryTasksByMap } = buildActiveStoryMapCoverage(taskIndex, statusMaps);

  const sortMapIds = (mapIds: Iterable<string>): string[] => {
    return Array.from(mapIds).sort((a, b) => {
      const countDiff =
        (activeStoryTasksByMap.get(b)?.size ?? 0) - (activeStoryTasksByMap.get(a)?.size ?? 0);
      if (countDiff !== 0) return countDiff;
      const orderA = taskIndex?.mapById.get(a)?.order ?? Number.MAX_SAFE_INTEGER;
      const orderB = taskIndex?.mapById.get(b)?.order ?? Number.MAX_SAFE_INTEGER;
      if (orderA !== orderB) return orderA - orderB;
      const nameA = taskIndex?.mapById.get(a)?.name ?? a;
      const nameB = taskIndex?.mapById.get(b)?.name ?? b;
      return nameA.localeCompare(nameB);
    });
  };

  const pickBestPrimaryMapId = (
    orderedMapIds: readonly string[],
    countByMapId: Readonly<Record<string, number>>
  ): string | null => {
    if (orderedMapIds.length === 0) {
      return null;
    }
    let bestMapId = orderedMapIds[0];
    let bestCount = countByMapId[bestMapId] ?? 0;
    for (let i = 1; i < orderedMapIds.length; i++) {
      const candidate = orderedMapIds[i];
      const count = countByMapId[candidate] ?? 0;
      if (count > bestCount) {
        bestCount = count;
        bestMapId = candidate;
      }
    }
    return bestMapId;
  };

  const results: EvaluatedRepeatableTask[] = [];

  for (const repeatableTask of repeatableTasks) {
    const isActive = isTaskActiveStatus(repeatableTask.status);
    const isAvailable = isTaskAvailableStatus(repeatableTask.status);
    const isStatusExpired = repeatableTask.status === TaskStatus.Expired;
    if (!isActive && !isAvailable && !isStatusExpired) {
      continue;
    }

    const endUnix = resolveRepeatableEndUnix(repeatableTask);
    const isExpired = isRepeatableTaskExpired(repeatableTask, nowSec);
    if (isExpired && excludeExpired) {
      continue;
    }
    const remainingSeconds = endUnix !== null && !isExpired ? Math.max(0, endUnix - nowSec) : 0;
    const isExpiringSoon =
      !isExpired && remainingSeconds > 0 && remainingSeconds <= EXPIRING_SOON_THRESHOLD_SECONDS;

    const coverage = evaluateObjectiveCoverage(repeatableTask, stacks);
    const isInstantTurnIn = isExpired ? false : coverage.isInstantTurnIn;
    const { readyObjectivesCount, totalObjectivesCount } = coverage;

    const taskIncompleteMaps = new Set<string>();
    const taskAllMaps = new Set<string>();
    let hasIncompleteInRaidActionObjective = false;

    for (const obj of repeatableTask.objectives ?? []) {
      const complete = isRepeatableObjectiveComplete(obj);
      const mapIds = extractMapIdsFromRef(obj.map).filter((id) => !isNonRaidMapId(id));
      for (const mid of mapIds) {
        taskAllMaps.add(mid);
        if (!complete) {
          taskIncompleteMaps.add(mid);
        }
      }
      if (!complete && !isMaplessTurnInObjective(obj)) {
        hasIncompleteInRaidActionObjective = true;
      }
    }

    const taskConcreteMaps =
      taskIncompleteMaps.size > 0
        ? taskIncompleteMaps
        : repeatableTask.status === TaskStatus.AvailableForFinish
          ? taskAllMaps
          : taskIncompleteMaps;

    let synergyMapIds: string[] = [];
    let synergyStoryTaskCount = 0;
    const synergyStoryCountByMapId: Record<string, number> = {};
    let primaryMapId: string | null = null;

    if (!isExpired && taskConcreteMaps.size > 0) {
      const union = new Set<string>();
      const sharedMaps: string[] = [];
      for (const mid of taskConcreteMaps) {
        const tasksOnMap = activeStoryTasksByMap.get(mid);
        if (tasksOnMap && tasksOnMap.size > 0) {
          sharedMaps.push(mid);
          synergyStoryCountByMapId[mid] = tasksOnMap.size;
          for (const tid of tasksOnMap) {
            union.add(tid);
          }
        }
      }
      synergyStoryTaskCount = union.size;
      synergyMapIds = sortMapIds(sharedMaps);
      primaryMapId =
        pickBestPrimaryMapId(synergyMapIds, synergyStoryCountByMapId) ??
        sortMapIds(taskConcreteMaps)[0] ??
        null;
    } else if (!isExpired && !isInstantTurnIn && hasIncompleteInRaidActionObjective) {
      const union = new Set<string>();
      const candidateMaps: string[] = [];
      for (const [mid, tasksOnMap] of activeStoryTasksByMap.entries()) {
        if (tasksOnMap.size > 0) {
          candidateMaps.push(mid);
          synergyStoryCountByMapId[mid] = tasksOnMap.size;
          for (const tid of tasksOnMap) {
            union.add(tid);
          }
        }
      }
      synergyStoryTaskCount = union.size;
      synergyMapIds = synergyStoryTaskCount > 0 ? sortMapIds(candidateMaps) : [];
      primaryMapId = pickBestPrimaryMapId(synergyMapIds, synergyStoryCountByMapId);
    }

    const synergyMapNames = synergyMapIds.map((id) => taskIndex?.mapById.get(id)?.name ?? id);

    results.push({
      task: repeatableTask,
      isInstantTurnIn,
      readyObjectivesCount,
      totalObjectivesCount,
      isActive: isActive && !isExpired,
      isAvailable: isAvailable && !isExpired,
      isExpired,
      isExpiringSoon,
      remainingSeconds,
      synergyMapIds,
      synergyMapNames,
      synergyStoryTaskCount,
      synergyStoryCountByMapId,
      primaryMapId,
    });
  }

  results.sort((a, b) => {
    if (a.isExpired !== b.isExpired) {
      return a.isExpired ? 1 : -1;
    }
    if (a.isInstantTurnIn !== b.isInstantTurnIn) {
      return a.isInstantTurnIn ? -1 : 1;
    }
    if (a.isActive !== b.isActive) {
      return a.isActive ? -1 : 1;
    }
    if (a.synergyStoryTaskCount !== b.synergyStoryTaskCount) {
      return b.synergyStoryTaskCount - a.synergyStoryTaskCount;
    }
    const endA = resolveRepeatableEndUnix(a.task) ?? Number.MAX_SAFE_INTEGER;
    const endB = resolveRepeatableEndUnix(b.task) ?? Number.MAX_SAFE_INTEGER;
    if (endA !== endB) {
      return endA - endB;
    }
    return a.task.title.localeCompare(b.task.title) || a.task.taskId.localeCompare(b.task.taskId);
  });

  return results;
}
