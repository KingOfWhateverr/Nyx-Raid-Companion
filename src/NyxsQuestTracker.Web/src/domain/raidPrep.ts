import type {
  MapRefDto,
  QuestBranchDto,
  QuestConditionNodeDto,
  QuestItemRequirementDto,
  RequiredItemInventoryStackDto,
} from "../types/api";
import { ObjectiveProgressState, QuestStatus } from "../types/api";
import {
  type BuiltQuestIndex,
  extractMapIdsFromRef,
  flattenObjectives,
  getQuestDisplayTitle,
  getQuestStatus,
  isNonRaidMapId,
  type LiveStatusMaps,
  normalizeMapBucketId,
  resolveBtrActiveFamilyMember,
} from "./questIndex";

export interface RaidPrepBringItem {
  key: string;
  tpl: string | null;
  label: string;
  totalNeeded: number;
  inStashCount: number;
  firInStashCount: number;
  isSpecialItem: boolean;
  quests: Array<{
    questId: string;
    title: string;
    traderName: string;
    count: number;
  }>;
}

export interface RaidPrepExtractItem {
  key: string;
  label: string;
  totalNeeded: number;
  quests: Array<{
    questId: string;
    title: string;
    traderName: string;
    objectiveText: string;
  }>;
}

export interface RaidPrepObjectiveAction {
  objectiveId: string;
  conditionId: string;
  questType: string;
  text: string;
  state: ObjectiveProgressState;
  current: number;
  required: number;
  percent: number;
}

export interface RaidPrepQuestActionGroup {
  questId: string;
  title: string;
  traderId: string;
  traderName: string;
  traderColor: string;
  status: QuestStatus;
  objectives: RaidPrepObjectiveAction[];
}

export interface RaidPrepConstraint {
  kind: "Weapon" | "Key" | "Special Item";
  summary: string;
  quests: Array<{ questId: string; title: string }>;
}

export interface RaidPrepSummary {
  mapId: string;
  mapName: string;
  questCount: number;
  bringIntoRaid: RaidPrepBringItem[];
  questItemsToExtract: RaidPrepExtractItem[];
  actionChecklist: RaidPrepQuestActionGroup[];
  specialConstraints: RaidPrepConstraint[];
}

export interface RaidPrepOptions {
  includeAvailable?: boolean;
}

const BRING_OR_PLANT_TYPES = new Set([
  "placebeacon",
  "leaveitematlocation",
  "placeitem",
  "launchflare",
]);

const FIND_OR_EXTRACT_TYPES = new Set([
  "finditem",
  "collectitem",
  "handoveritem",
  "itemhandover",
  "itemdelivery",
]);

export function objectiveMatchesMap(
  map: MapRefDto | null | undefined,
  normalizedMapId: string
): boolean {
  const ids = extractMapIdsFromRef(map);
  for (const id of ids) {
    if (id.toLowerCase() === normalizedMapId.toLowerCase()) {
      return true;
    }
  }
  return false;
}

function resolveItemLabel(req: QuestItemRequirementDto): string {
  const labels = (req.targetItemLabels ?? []).map((l) => l.trim()).filter(Boolean);
  if (labels.length > 0) {
    return Array.from(new Set(labels)).join(" / ");
  }
  const tpls = (req.targetItemTpls ?? []).map((t) => t.trim()).filter(Boolean);
  if (tpls.length > 0) {
    return Array.from(new Set(tpls)).join(" / ");
  }
  return "";
}

function mentionsKeyOrKeycard(text: string | null | undefined): boolean {
  if (!text) return false;
  return /\b(keys?|keycards?)\b/i.test(text);
}

function isObjectiveComplete(
  questId: string,
  obj: QuestConditionNodeDto,
  statusMaps: LiveStatusMaps | null | undefined
): boolean {
  const live = statusMaps?.objectiveById.get(obj.objectiveId);
  if (live?.state === ObjectiveProgressState.Complete) {
    return true;
  }
  const completedSet = statusMaps?.completedConditionIdsByQuestId.get(questId);
  if (obj.conditionId && completedSet?.has(obj.conditionId)) {
    return true;
  }
  return false;
}

function buildStashLookup(
  stacks: readonly RequiredItemInventoryStackDto[] | null | undefined
): Map<string, { total: number; fir: number }> {
  const map = new Map<string, { total: number; fir: number }>();
  for (const stack of stacks ?? []) {
    const tpl = stack.templateId?.trim().toLowerCase();
    if (!tpl || stack.count <= 0) continue;
    const entry = map.get(tpl) ?? { total: 0, fir: 0 };
    entry.total += stack.count;
    if (stack.foundInRaid) {
      entry.fir += stack.count;
    }
    map.set(tpl, entry);
  }
  return map;
}

function isQuestIncludedForRaidPrep(
  quest: QuestBranchDto,
  status: QuestStatus,
  includeAvailable: boolean,
  index: BuiltQuestIndex,
  statusMaps: LiveStatusMaps | null | undefined
): boolean {
  // Collapse unresolved BTR variant families so identical routes aren't duplicated
  const btrFamily = index.btrFamilyByQuestId.get(quest.questId);
  if (btrFamily) {
    const activeMember = resolveBtrActiveFamilyMember(btrFamily, statusMaps);
    if (activeMember) {
      if (quest.questId !== activeMember) return false;
    } else if (quest.questId !== btrFamily.summaryQuestId) {
      return false;
    }
  }

  if (status === QuestStatus.Started || status === QuestStatus.AvailableForFinish) {
    return true;
  }
  if (
    includeAvailable &&
    (status === QuestStatus.AvailableForStart || status === QuestStatus.AvailableAfter)
  ) {
    return true;
  }
  return false;
}

export function buildRaidPrepSummary(
  mapId: string,
  index: BuiltQuestIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  options: RaidPrepOptions = {}
): RaidPrepSummary | null {
  const normalizedMap = normalizeMapBucketId(mapId);
  if (!normalizedMap || isNonRaidMapId(normalizedMap)) {
    return null;
  }

  const includeAvailable = options.includeAvailable ?? false;
  const stashByTpl = buildStashLookup(inventoryStacks);
  const mapMeta = index.mapById.get(normalizedMap);
  const mapName = mapMeta?.name ?? normalizedMap;

  const bringMap = new Map<
    string,
    {
      key: string;
      tpl: string | null;
      label: string;
      totalNeeded: number;
      inStashCount: number;
      firInStashCount: number;
      isSpecialItem: boolean;
      quests: Map<string, { questId: string; title: string; traderName: string; count: number }>;
    }
  >();

  const extractMap = new Map<
    string,
    {
      key: string;
      label: string;
      totalNeeded: number;
      quests: Map<
        string,
        { questId: string; title: string; traderName: string; objectiveText: string }
      >;
    }
  >();

  const constraintMap = new Map<
    string,
    {
      kind: "Weapon" | "Key" | "Special Item";
      summary: string;
      quests: Map<string, { questId: string; title: string }>;
    }
  >();

  const actionChecklist: RaidPrepQuestActionGroup[] = [];
  const matchedQuestIds = new Set<string>();

  const addConstraint = (
    kind: "Weapon" | "Key" | "Special Item",
    summary: string,
    questId: string,
    title: string
  ) => {
    const key = `${kind}|${summary.toLowerCase()}`;
    let acc = constraintMap.get(key);
    if (!acc) {
      acc = { kind, summary, quests: new Map() };
      constraintMap.set(key, acc);
    }
    acc.quests.set(questId, { questId, title });
  };

  for (const quest of index.allQuests) {
    const status = getQuestStatus(quest.questId, statusMaps);
    if (!isQuestIncludedForRaidPrep(quest, status, includeAvailable, index, statusMaps)) {
      continue;
    }

    const title = getQuestDisplayTitle(quest);
    const traderMeta = index.traderById.get(quest.traderId);
    const traderName = traderMeta?.name ?? quest.traderId;
    const traderColor = index.traderColorById.get(quest.traderId) ?? "#64748b";

    const flat =
      index.flattenedObjectivesByQuestId.get(quest.questId) ?? flattenObjectives(quest.objectives);
    const questActions: RaidPrepObjectiveAction[] = [];

    for (const { node: obj, isLeaf } of flat) {
      if (!objectiveMatchesMap(obj.map, normalizedMap)) {
        continue;
      }
      if (isObjectiveComplete(quest.questId, obj, statusMaps)) {
        continue;
      }
      // If a parent container has children and no requiredItems of its own, only inspect leaves unless it has no objectiveId children
      if (!isLeaf && !obj.requiredItems?.length && !obj.weaponAssembly) {
        continue;
      }

      matchedQuestIds.add(quest.questId);
      const qType = (obj.questType ?? "").trim().toLowerCase();
      const isBringOrPlant = BRING_OR_PLANT_TYPES.has(qType);
      const isFindOrExtract = FIND_OR_EXTRACT_TYPES.has(qType);
      const live = statusMaps?.objectiveById.get(obj.objectiveId);
      const remainingObjCount = (() => {
        if (live?.quantity && live.quantity.required > 0) {
          return Math.max(1, live.quantity.required - live.quantity.current);
        }
        return null;
      })();

      if (obj.requiredItems && obj.requiredItems.length > 0) {
        for (const req of obj.requiredItems) {
          const label = resolveItemLabel(req);
          if (!label) continue;

          const tpls = (req.targetItemTpls ?? [])
            .map((t) => t.trim().toLowerCase())
            .filter(Boolean);
          const isSpecial = tpls.some((t) => index.specialItemTplSet.has(t));
          const needed = remainingObjCount ?? Math.max(1, req.quantity || 1);

          if (isBringOrPlant) {
            const primaryTpl = tpls[0] ?? null;
            const key = primaryTpl ?? label.toLowerCase();
            let inStash = 0;
            let firInStash = 0;
            for (const tpl of tpls) {
              const stash = stashByTpl.get(tpl);
              if (stash) {
                inStash += stash.total;
                firInStash += stash.fir;
              }
            }

            let acc = bringMap.get(key);
            if (!acc) {
              acc = {
                key,
                tpl: primaryTpl,
                label,
                totalNeeded: 0,
                inStashCount: inStash,
                firInStashCount: firInStash,
                isSpecialItem: isSpecial,
                quests: new Map(),
              };
              bringMap.set(key, acc);
            }
            acc.totalNeeded += needed;
            const prevQ = acc.quests.get(quest.questId);
            acc.quests.set(quest.questId, {
              questId: quest.questId,
              title,
              traderName,
              count: (prevQ?.count ?? 0) + needed,
            });
          } else if (isFindOrExtract && req.isQuestItem === true) {
            const key = label.toLowerCase();
            let acc = extractMap.get(key);
            if (!acc) {
              acc = {
                key,
                label,
                totalNeeded: 0,
                quests: new Map(),
              };
              extractMap.set(key, acc);
            }
            acc.totalNeeded += needed;
            acc.quests.set(quest.questId, {
              questId: quest.questId,
              title,
              traderName,
              objectiveText: obj.conditionText?.trim() || label,
            });
          }

          if (isSpecial) {
            addConstraint("Special Item", label, quest.questId, title);
          }
        }
      } else if (isBringOrPlant) {
        const label =
          obj.conditionText?.trim() ||
          (qType === "launchflare" ? "Signal flare" : "Marker / plant item");
        const needed = remainingObjCount ?? Math.max(1, obj.requiredCount ?? 1);
        const key = label.toLowerCase();
        let acc = bringMap.get(key);
        if (!acc) {
          acc = {
            key,
            tpl: null,
            label,
            totalNeeded: 0,
            inStashCount: 0,
            firInStashCount: 0,
            isSpecialItem: false,
            quests: new Map(),
          };
          bringMap.set(key, acc);
        }
        acc.totalNeeded += needed;
        const prevQ = acc.quests.get(quest.questId);
        acc.quests.set(quest.questId, {
          questId: quest.questId,
          title,
          traderName,
          count: (prevQ?.count ?? 0) + needed,
        });
      }

      if (obj.weaponAssembly) {
        addConstraint(
          "Weapon",
          obj.conditionText?.trim() || "Weapon assembly requirement",
          quest.questId,
          title
        );
      } else if (mentionsKeyOrKeycard(obj.conditionText) && obj.conditionText) {
        addConstraint("Key", obj.conditionText.trim(), quest.questId, title);
      }

      // Action checklist captures non-pure-handover raid actions (kills, visits, beacons, extracts, quest items)
      const isPureHandover =
        qType === "handoveritem" || qType === "itemhandover" || qType === "itemdelivery";
      if (!isPureHandover) {
        const current = live?.progress?.current ?? live?.quantity?.current ?? 0;
        const required =
          live?.progress?.required ?? live?.quantity?.required ?? obj.requiredCount ?? 1;
        const percent =
          live?.progress?.percent ??
          (required > 0 ? Math.min(100, Math.round((current / required) * 100)) : 0);

        questActions.push({
          objectiveId: obj.objectiveId,
          conditionId: obj.conditionId,
          questType: obj.questType || "Objective",
          text: obj.conditionText?.trim() || "Complete objective",
          state: live?.state ?? ObjectiveProgressState.InProgress,
          current,
          required,
          percent,
        });
      }
    }

    if (questActions.length > 0) {
      actionChecklist.push({
        questId: quest.questId,
        title,
        traderId: quest.traderId,
        traderName,
        traderColor,
        status,
        objectives: questActions,
      });
    }
  }

  const bringIntoRaid: RaidPrepBringItem[] = Array.from(bringMap.values())
    .map((item) => ({
      ...item,
      quests: Array.from(item.quests.values()).sort((a, b) => a.title.localeCompare(b.title)),
    }))
    .sort((a, b) => a.label.localeCompare(b.label));

  const questItemsToExtract: RaidPrepExtractItem[] = Array.from(extractMap.values())
    .map((item) => ({
      ...item,
      quests: Array.from(item.quests.values()).sort((a, b) => a.title.localeCompare(b.title)),
    }))
    .sort((a, b) => a.label.localeCompare(b.label));

  const specialConstraints: RaidPrepConstraint[] = Array.from(constraintMap.values())
    .map((c) => ({
      kind: c.kind,
      summary: c.summary,
      quests: Array.from(c.quests.values()).sort((a, b) => a.title.localeCompare(b.title)),
    }))
    .sort((a, b) => a.kind.localeCompare(b.kind) || a.summary.localeCompare(b.summary));

  actionChecklist.sort((a, b) => a.title.localeCompare(b.title));

  return {
    mapId: normalizedMap,
    mapName,
    questCount: matchedQuestIds.size,
    bringIntoRaid,
    questItemsToExtract,
    actionChecklist,
    specialConstraints,
  };
}
