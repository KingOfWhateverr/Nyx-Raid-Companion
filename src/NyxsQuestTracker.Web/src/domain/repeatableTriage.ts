import type {
  QuestItemRequirementDto,
  RepeatableQuestDto,
  RepeatableQuestObjectiveDto,
  RequiredItemInventoryStackDto,
} from "../types/api";
import { ObjectiveProgressState, QuestStatus } from "../types/api";
import {
  type ItemQualifierInfo,
  isHandInObjectiveType,
  pairObjectiveItemsForQuest,
  type RawObjectiveItemInput,
  stackMatchesQualifiers,
} from "./itemAllocation";
import {
  type BuiltQuestIndex,
  extractMapIdsFromRef,
  flattenObjectives,
  getQuestStatus,
  isNonRaidMapId,
  isQuestActiveStatus,
  isQuestAvailableStatus,
  type LiveStatusMaps,
  resolveBtrActiveFamilyMember,
} from "./questIndex";

export const EXPIRING_SOON_THRESHOLD_SECONDS = 7200;

export interface RepeatableQuestTriageItem {
  quest: RepeatableQuestDto;
  isInstantTurnIn: boolean;
  readyObjectivesCount: number;
  totalObjectivesCount: number;
  isActive: boolean;
  isAvailable: boolean;
  isExpiringSoon: boolean;
  remainingSeconds: number;
  synergyMapIds: string[];
  synergyMapNames: string[];
  synergyStoryQuestCount: number;
  primaryMapId: string | null;
}

function isRepeatableObjectiveComplete(obj: RepeatableQuestObjectiveDto): boolean {
  if (obj.state === ObjectiveProgressState.Complete) {
    return true;
  }
  return obj.requiredCount > 0 && obj.currentCount >= obj.requiredCount;
}

function buildQualifiers(req: QuestItemRequirementDto): ItemQualifierInfo {
  return {
    dogtagLevel: req.dogtagLevel ?? null,
    minDurability: req.minDurability ?? null,
    maxDurability: req.maxDurability ?? null,
    isEncoded: req.isEncoded === true,
  };
}

function isSingleRequirementCoveredInStacks(
  req: QuestItemRequirementDto,
  currentProgress: number,
  fallbackRequiredCount: number,
  inventoryStacks: readonly RequiredItemInventoryStackDto[]
): boolean {
  if (!req || req.isQuestItem === true) {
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
  rq: RepeatableQuestDto,
  inventoryStacks: readonly RequiredItemInventoryStackDto[]
): {
  isInstantTurnIn: boolean;
  readyObjectivesCount: number;
  totalObjectivesCount: number;
} {
  const objectives = rq.objectives ?? [];
  const totalObjectivesCount = objectives.length;
  if (totalObjectivesCount === 0) {
    return { isInstantTurnIn: false, readyObjectivesCount: 0, totalObjectivesCount: 0 };
  }

  let readyObjectivesCount = 0;
  let allIncompleteHaveItems = true;
  let hasInvalidQuestItemReq = false;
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
      if (req.isQuestItem === true) {
        if (!complete) {
          hasInvalidQuestItemReq = true;
        }
        continue;
      }
      if (!req.targetItemTpls?.length) {
        if (!complete) {
          allIncompleteHaveItems = false;
        }
        continue;
      }
      const normalizedReq: QuestItemRequirementDto =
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

  if (!allIncompleteHaveItems || hasInvalidQuestItemReq) {
    return { isInstantTurnIn: false, readyObjectivesCount, totalObjectivesCount };
  }

  // Verify simultaneous coverage across all paired item requirements using a quest-local pool
  // (FIR requirements reserve FIR stacks first; non-FIR requirements consume non-FIR first).
  const paired = pairObjectiveItemsForQuest(
    rq.questId,
    rq.title,
    rq.traderId,
    rq.traderName,
    rq.status,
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
  questIndex: BuiltQuestIndex | null | undefined,
  statusMaps: LiveStatusMaps | null | undefined
): {
  activeStoryQuestsByMap: Map<string, Set<string>>;
  allActiveRaidStoryQuestIds: Set<string>;
} {
  const activeStoryQuestsByMap = new Map<string, Set<string>>();
  const allActiveRaidStoryQuestIds = new Set<string>();
  if (!questIndex) {
    return { activeStoryQuestsByMap, allActiveRaidStoryQuestIds };
  }

  for (const quest of questIndex.allQuests) {
    const btrFamily = questIndex.btrFamilyByQuestId.get(quest.questId);
    if (btrFamily) {
      const activeMember = resolveBtrActiveFamilyMember(btrFamily, statusMaps);
      if (activeMember) {
        if (quest.questId !== activeMember) continue;
      } else if (quest.questId !== btrFamily.summaryQuestId) {
        continue;
      }
    }

    const status = getQuestStatus(quest.questId, statusMaps);
    if (!isQuestActiveStatus(status)) {
      continue;
    }

    const completedSet = statusMaps?.completedConditionIdsByQuestId.get(quest.questId);
    const flat =
      questIndex.flattenedObjectivesByQuestId.get(quest.questId) ??
      flattenObjectives(quest.objectives);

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

    const questMaps =
      incompleteMaps.size > 0
        ? incompleteMaps
        : status === QuestStatus.AvailableForFinish
          ? allMaps
          : incompleteMaps;

    if (questMaps.size === 0) {
      continue;
    }

    allActiveRaidStoryQuestIds.add(quest.questId);
    for (const mid of questMaps) {
      let set = activeStoryQuestsByMap.get(mid);
      if (!set) {
        set = new Set<string>();
        activeStoryQuestsByMap.set(mid, set);
      }
      set.add(quest.questId);
    }
  }

  return { activeStoryQuestsByMap, allActiveRaidStoryQuestIds };
}

export function evaluateRepeatableQuestsTriage(
  repeatableQuests: readonly RepeatableQuestDto[] | null | undefined,
  questIndex: BuiltQuestIndex | null | undefined,
  statusMaps: LiveStatusMaps | null | undefined,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  nowUnix: number = Math.floor(Date.now() / 1000)
): RepeatableQuestTriageItem[] {
  if (!repeatableQuests || repeatableQuests.length === 0) {
    return [];
  }

  const stacks = inventoryStacks ?? [];
  const { activeStoryQuestsByMap, allActiveRaidStoryQuestIds } = buildActiveStoryMapCoverage(
    questIndex,
    statusMaps
  );

  const sortMapIds = (mapIds: Iterable<string>): string[] => {
    return Array.from(mapIds).sort((a, b) => {
      const countDiff =
        (activeStoryQuestsByMap.get(b)?.size ?? 0) - (activeStoryQuestsByMap.get(a)?.size ?? 0);
      if (countDiff !== 0) return countDiff;
      const orderA = questIndex?.mapById.get(a)?.order ?? Number.MAX_SAFE_INTEGER;
      const orderB = questIndex?.mapById.get(b)?.order ?? Number.MAX_SAFE_INTEGER;
      if (orderA !== orderB) return orderA - orderB;
      const nameA = questIndex?.mapById.get(a)?.name ?? a;
      const nameB = questIndex?.mapById.get(b)?.name ?? b;
      return nameA.localeCompare(nameB);
    });
  };

  const results: RepeatableQuestTriageItem[] = [];

  for (const rq of repeatableQuests) {
    const isActive = isQuestActiveStatus(rq.status);
    const isAvailable = isQuestAvailableStatus(rq.status);
    if (!isActive && !isAvailable) {
      continue;
    }

    const hasExpiry =
      rq.endTimeUnix !== null &&
      rq.endTimeUnix !== undefined &&
      Number.isFinite(rq.endTimeUnix) &&
      rq.endTimeUnix > 0;
    const remainingSeconds = hasExpiry
      ? Math.max(0, Math.floor(rq.endTimeUnix as number) - Math.floor(nowUnix))
      : 0;
    const isExpiringSoon =
      remainingSeconds > 0 && remainingSeconds <= EXPIRING_SOON_THRESHOLD_SECONDS;

    const { isInstantTurnIn, readyObjectivesCount, totalObjectivesCount } =
      evaluateObjectiveCoverage(rq, stacks);

    const rqIncompleteMaps = new Set<string>();
    const rqAllMaps = new Set<string>();
    for (const obj of rq.objectives ?? []) {
      const mapIds = extractMapIdsFromRef(obj.map).filter((id) => !isNonRaidMapId(id));
      for (const mid of mapIds) {
        rqAllMaps.add(mid);
        if (!isRepeatableObjectiveComplete(obj)) {
          rqIncompleteMaps.add(mid);
        }
      }
    }

    const rqConcreteMaps =
      rqIncompleteMaps.size > 0
        ? rqIncompleteMaps
        : rq.status === QuestStatus.AvailableForFinish
          ? rqAllMaps
          : rqIncompleteMaps;

    let synergyMapIds: string[];
    let synergyStoryQuestCount: number;
    let primaryMapId: string | null;

    if (rqConcreteMaps.size > 0) {
      const union = new Set<string>();
      const sharedMaps: string[] = [];
      for (const mid of rqConcreteMaps) {
        const questsOnMap = activeStoryQuestsByMap.get(mid);
        if (questsOnMap && questsOnMap.size > 0) {
          sharedMaps.push(mid);
          for (const qid of questsOnMap) {
            union.add(qid);
          }
        }
      }
      synergyStoryQuestCount = union.size;
      synergyMapIds = sortMapIds(sharedMaps);
      primaryMapId = synergyMapIds[0] ?? sortMapIds(rqConcreteMaps)[0] ?? null;
    } else {
      synergyStoryQuestCount = allActiveRaidStoryQuestIds.size;
      synergyMapIds = synergyStoryQuestCount > 0 ? sortMapIds(activeStoryQuestsByMap.keys()) : [];
      primaryMapId = synergyMapIds[0] ?? null;
    }

    const synergyMapNames = synergyMapIds.map((id) => questIndex?.mapById.get(id)?.name ?? id);

    results.push({
      quest: rq,
      isInstantTurnIn,
      readyObjectivesCount,
      totalObjectivesCount,
      isActive,
      isAvailable,
      isExpiringSoon,
      remainingSeconds,
      synergyMapIds,
      synergyMapNames,
      synergyStoryQuestCount,
      primaryMapId,
    });
  }

  results.sort((a, b) => {
    if (a.isInstantTurnIn !== b.isInstantTurnIn) {
      return a.isInstantTurnIn ? -1 : 1;
    }
    if (a.isActive !== b.isActive) {
      return a.isActive ? -1 : 1;
    }
    if (a.synergyStoryQuestCount !== b.synergyStoryQuestCount) {
      return b.synergyStoryQuestCount - a.synergyStoryQuestCount;
    }
    const endA =
      a.quest.endTimeUnix !== null && a.quest.endTimeUnix !== undefined && a.quest.endTimeUnix > 0
        ? a.quest.endTimeUnix
        : Number.MAX_SAFE_INTEGER;
    const endB =
      b.quest.endTimeUnix !== null && b.quest.endTimeUnix !== undefined && b.quest.endTimeUnix > 0
        ? b.quest.endTimeUnix
        : Number.MAX_SAFE_INTEGER;
    if (endA !== endB) {
      return endA - endB;
    }
    return (
      a.quest.title.localeCompare(b.quest.title) || a.quest.questId.localeCompare(b.quest.questId)
    );
  });

  return results;
}
