import type {
  AchievementEntryDto,
  AchievementProgressResponseDto,
  EquippedWeaponSnapshotDto,
  HideoutActiveCraftDto,
  HideoutProgressResponseDto,
  LoadoutItemRefDto,
  PmcLoadoutSnapshotDto,
  QuestBranchDto,
  QuestConditionNodeDto,
  QuestItemRequirementDto,
  QuestRaidConstraintsDto,
  RepeatableQuestDto,
  RequiredItemInventoryStackDto,
} from "../types/api";
import { ObjectiveProgressState, QuestStatus } from "../types/api";
import { makeHideoutPinKey, parseHideoutPinKey } from "./hideoutIntel";
import {
  type ItemQualifierInfo,
  isHandInObjectiveType,
  stackMatchesQualifiers,
} from "./itemAllocation";
import {
  type BuiltQuestIndex,
  extractMapIdsFromRef,
  flattenObjectives,
  getQuestDisplayTitle,
  getQuestStatus,
  getTrackableObjectives,
  isNonRaidMapId,
  isQuestActiveStatus,
  isQuestAvailableStatus,
  isQuestFailedStatus,
  type LiveStatusMaps,
  normalizeMapBucketId,
  resolveBtrActiveFamilyMember,
} from "./questIndex";
import {
  collectMapExfilRequirements,
  objectiveMatchesMap,
  type RaidPrepExfilRequirement,
  type RaidPrepOptions,
  type RaidPrepSummary,
  summarizeConstraintGroups,
} from "./raidPrep";

// ---------------------------------------------------------------------------
// Shared Constants & Normalization Helpers
// ---------------------------------------------------------------------------

const BRING_OR_PLANT_TYPES = new Set([
  "placebeacon",
  "leaveitematlocation",
  "placeitem",
  "launchflare",
]);

const QUEST_ITEM_PLANT_TYPES = new Set(["placeitem", "leaveitematlocation", "placebeacon"]);

const MAX_DIFF_BATCH_EVENTS = 30;

function normalizeTpl(value: string | null | undefined): string {
  return (value ?? "").trim().toLowerCase();
}

function normalizeTplList(values: readonly string[] | null | undefined): string[] {
  const seen = new Set<string>();
  const out: string[] = [];
  for (const raw of values ?? []) {
    const norm = normalizeTpl(raw);
    if (!norm || seen.has(norm)) continue;
    seen.add(norm);
    out.push(norm);
  }
  return out;
}

function normalizeTplGroups(groups: readonly (readonly string[])[] | null | undefined): string[][] {
  const out: string[][] = [];
  const seenGroup = new Set<string>();
  for (const group of groups ?? []) {
    const norm = normalizeTplList(group);
    if (norm.length === 0) continue;
    const key = [...norm].sort().join("|");
    if (seenGroup.has(key)) continue;
    seenGroup.add(key);
    out.push(norm);
  }
  return out;
}

function isObjectiveComplete(
  questId: string,
  obj: Pick<QuestConditionNodeDto, "objectiveId" | "conditionId">,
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

function isQuestIncludedForChecklist(
  quest: QuestBranchDto,
  status: QuestStatus,
  includeAvailable: boolean,
  index: BuiltQuestIndex,
  statusMaps: LiveStatusMaps | null | undefined
): boolean {
  const btrFamily = index.btrFamilyByQuestId.get(quest.questId);
  if (btrFamily) {
    const activeMember = resolveBtrActiveFamilyMember(btrFamily, statusMaps);
    if (activeMember) {
      if (quest.questId !== activeMember) return false;
    } else if (quest.questId !== btrFamily.summaryQuestId) {
      return false;
    }
  }

  if (isQuestActiveStatus(status)) {
    return true;
  }
  if (includeAvailable && isQuestAvailableStatus(status)) {
    return true;
  }
  return false;
}

function resolveRequirementLabel(req: QuestItemRequirementDto): string {
  const labels = (req.targetItemLabels ?? []).map((l) => l.trim()).filter(Boolean);
  if (labels.length > 0) {
    return Array.from(new Set(labels)).join(" / ");
  }
  const tpls = (req.targetItemTpls ?? []).map((t) => t.trim()).filter(Boolean);
  if (tpls.length > 0) {
    return Array.from(new Set(tpls)).join(" / ");
  }
  return "(Unknown item)";
}

function buildQualifiers(req: QuestItemRequirementDto): ItemQualifierInfo {
  return {
    dogtagLevel: req.dogtagLevel ?? null,
    minDurability: req.minDurability ?? null,
    maxDurability: req.maxDurability ?? null,
    isEncoded: req.isEncoded === true,
  };
}

function dedupePreserveCase(values: readonly string[]): string[] {
  const seen = new Set<string>();
  const out: string[] = [];
  for (const raw of values) {
    const trimmed = raw.trim();
    if (!trimmed) continue;
    const key = trimmed.toLowerCase();
    if (seen.has(key)) continue;
    seen.add(key);
    out.push(trimmed);
  }
  return out;
}

function populateGroupLabelMap(
  tplGroups: readonly (readonly string[])[] | null | undefined,
  labelGroups: readonly (readonly string[])[] | null | undefined,
  outMap: Map<string, string>
): void {
  if (!tplGroups || !labelGroups || tplGroups.length !== labelGroups.length) {
    return;
  }
  for (let i = 0; i < tplGroups.length; i++) {
    const tpls = tplGroups[i];
    const labels = labelGroups[i];
    if (!tpls || !labels || tpls.length !== labels.length) {
      continue;
    }
    for (let j = 0; j < tpls.length; j++) {
      const tpl = normalizeTpl(tpls[j]);
      const label = labels[j]?.trim();
      if (tpl && label && !outMap.has(tpl)) {
        outMap.set(tpl, label);
      }
    }
  }
}

function populatePairLabelMap(
  tpls: readonly string[] | null | undefined,
  labels: readonly string[] | null | undefined,
  outMap: Map<string, string>
): void {
  if (!tpls || !labels || tpls.length !== labels.length) {
    return;
  }
  for (let i = 0; i < tpls.length; i++) {
    const tpl = normalizeTpl(tpls[i]);
    const label = labels[i]?.trim();
    if (tpl && label && !outMap.has(tpl)) {
      outMap.set(tpl, label);
    }
  }
}

/**
 * Builds a case-normalized templateId -> display label lookup from the quest index
 * and optional live loadout / hideout / repeatable quest payloads.
 */
export function buildItemLabelsByTpl(
  questIndex: BuiltQuestIndex,
  options?: {
    repeatableQuests?: readonly RepeatableQuestDto[] | null;
    loadout?: PmcLoadoutSnapshotDto | null;
    hideoutProgress?: HideoutProgressResponseDto | null;
  }
): Map<string, string> {
  const map = new Map<string, string>();

  const ingestRequiredItems = (reqs: readonly QuestItemRequirementDto[] | null | undefined) => {
    for (const req of reqs ?? []) {
      populatePairLabelMap(req.targetItemTpls, req.targetItemLabels, map);
    }
  };

  const ingestRaidConstraints = (rc: QuestRaidConstraintsDto | null | undefined) => {
    if (!rc) return;
    populatePairLabelMap(rc.weaponTpls, rc.weaponLabels, map);
    populateGroupLabelMap(rc.weaponModGroups, rc.weaponModGroupLabels, map);
    populateGroupLabelMap(rc.weaponModExclusiveGroups, rc.weaponModExclusiveGroupLabels, map);
    populateGroupLabelMap(rc.equipmentGroups, rc.equipmentGroupLabels, map);
    populateGroupLabelMap(rc.equipmentExclusiveGroups, rc.equipmentExclusiveGroupLabels, map);
  };

  for (const quest of questIndex.allQuests) {
    const flat =
      questIndex.flattenedObjectivesByQuestId.get(quest.questId) ??
      flattenObjectives(quest.objectives);
    for (const { node } of flat) {
      ingestRequiredItems(node.requiredItems);
      if (node.weaponAssembly) {
        populatePairLabelMap(
          node.weaponAssembly.targetItemTpls,
          node.weaponAssembly.targetItemLabels,
          map
        );
        populatePairLabelMap(
          node.weaponAssembly.containsItemTpls,
          node.weaponAssembly.containsItemLabels,
          map
        );
      }
      ingestRaidConstraints(node.raidConstraints);
    }
  }

  for (const rq of options?.repeatableQuests ?? []) {
    for (const obj of rq.objectives) {
      ingestRequiredItems(obj.requiredItems);
      ingestRaidConstraints(obj.raidConstraints);
    }
  }

  for (const area of options?.hideoutProgress?.areas ?? []) {
    const stages =
      area.upcomingStages && area.upcomingStages.length > 0
        ? area.upcomingStages
        : area.nextStage
          ? [area.nextStage]
          : [];
    for (const stage of stages) {
      for (const req of stage.requirements) {
        const tpl = normalizeTpl(req.templateId);
        const label = req.display?.trim();
        if (tpl && label && !map.has(tpl)) {
          map.set(tpl, label);
        }
      }
    }
  }

  for (const recipe of options?.hideoutProgress?.craftRecipes ?? []) {
    const prodTpl = normalizeTpl(recipe.endProductTpl);
    if (prodTpl && recipe.endProductLabel?.trim() && !map.has(prodTpl)) {
      map.set(prodTpl, recipe.endProductLabel.trim());
    }
    for (const ing of recipe.ingredients ?? []) {
      const ingTpl = normalizeTpl(ing.templateId);
      if (ingTpl && ing.label?.trim() && !map.has(ingTpl)) {
        map.set(ingTpl, ing.label.trim());
      }
    }
  }

  for (const craft of options?.hideoutProgress?.activeCrafts ?? []) {
    const tpl = normalizeTpl(craft.endProductTpl);
    if (tpl && craft.productLabel?.trim() && !map.has(tpl)) {
      map.set(tpl, craft.productLabel.trim());
    }
  }

  const loadout = options?.loadout;
  if (loadout) {
    for (const w of loadout.equippedWeapons ?? []) {
      const tpl = normalizeTpl(w.templateId);
      if (tpl && w.label?.trim() && !map.has(tpl)) {
        map.set(tpl, w.label.trim());
      }
      for (const mod of w.attachedMods ?? []) {
        const mtpl = normalizeTpl(mod.templateId);
        if (mtpl && mod.label?.trim() && !map.has(mtpl)) {
          map.set(mtpl, mod.label.trim());
        }
      }
    }
    for (const g of loadout.equippedGear ?? []) {
      const tpl = normalizeTpl(g.templateId);
      if (tpl && g.label?.trim() && !map.has(tpl)) {
        map.set(tpl, g.label.trim());
      }
    }
    for (const c of loadout.carriedItems ?? []) {
      const tpl = normalizeTpl(c.templateId);
      if (tpl && c.label?.trim() && !map.has(tpl)) {
        map.set(tpl, c.label.trim());
      }
    }
    for (const q of [...(loadout.questRaidItems ?? []), ...(loadout.questStashItems ?? [])]) {
      const tpl = normalizeTpl(q.templateId);
      if (tpl && q.label?.trim() && !map.has(tpl)) {
        map.set(tpl, q.label.trim());
      }
    }
  }

  return map;
}

function lookupItemLabel(
  tpl: string,
  customMap: ReadonlyMap<string, string> | null | undefined,
  fallbackMap: ReadonlyMap<string, string>
): string {
  const norm = normalizeTpl(tpl);
  const direct = customMap?.get(tpl) ?? customMap?.get(norm);
  if (direct?.trim()) {
    return direct.trim();
  }
  const fallback = fallbackMap.get(norm);
  if (fallback?.trim()) {
    return fallback.trim();
  }
  return tpl;
}

// ---------------------------------------------------------------------------
// A. Pre-Raid Loadout Checker
// ---------------------------------------------------------------------------

export type LoadoutCheckStatus =
  | "ready"
  | "pack_from_stash"
  | "partial"
  | "missing"
  | "forbidden_equipped";

export type LoadoutCheckKind =
  | "bring_item"
  | "quest_item"
  | "exfil_fee"
  | "weapon"
  | "weapon_mod"
  | "equipment"
  | "forbidden_mod"
  | "forbidden_gear";

export interface RaidLoadoutCheckItem {
  id: string;
  kind: LoadoutCheckKind;
  status: LoadoutCheckStatus;
  questId: string;
  questTitle: string;
  traderName: string;
  objectiveId: string;
  objectiveText: string;
  label: string;
  detail: string;
  neededCount?: number;
  packedCount?: number;
  inStashCount?: number;
  inSecuredContainerCount?: number;
  inQuestStashCount?: number;
  matchedItems?: string[];
  missingItems?: string[];
  offendingItems?: string[];
  exfilName?: string;
  exfilDisplayName?: string;
  requiredItemTpl?: string;
}

export interface EvaluateRaidLoadoutOptions extends RaidPrepOptions {
  plan?: RaidPrepSummary | null;
  exfilRequirements?: readonly RaidPrepExfilRequirement[] | null;
}

export interface RaidLoadoutEvaluation {
  hasLoadoutData: boolean;
  equippedWeapons: EquippedWeaponSnapshotDto[];
  equippedGear: LoadoutItemRefDto[];
  checks: RaidLoadoutCheckItem[];
  readyCount: number;
  attentionCount: number;
  missingCount: number;
  forbiddenCount: number;
  overallStatus: "ready" | "attention" | "missing" | "forbidden" | "unavailable";
}

interface NormalizedLoadoutObjective {
  questId: string;
  questTitle: string;
  traderName: string;
  objectiveId: string;
  questType: string;
  objectiveText: string;
  currentProgress: number;
  requiredItems: QuestItemRequirementDto[] | null;
  raidConstraints: QuestRaidConstraintsDto | null;
}

function collectLoadoutObjectives(
  mapId: string,
  index: BuiltQuestIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  options: RaidPrepOptions
): NormalizedLoadoutObjective[] {
  const isAllMaps = mapId.trim().toLowerCase() === "all";
  const normalizedMap = isAllMaps ? null : normalizeMapBucketId(mapId);
  if (!isAllMaps && (!normalizedMap || isNonRaidMapId(normalizedMap))) {
    return [];
  }

  const includeAvailable = options.includeAvailable ?? false;
  const pinnedOnly = options.pinnedOnly ?? false;
  const pinnedQuestIds = options.pinnedQuestIds;
  const results: NormalizedLoadoutObjective[] = [];

  for (const quest of index.allQuests) {
    const status = getQuestStatus(quest.questId, statusMaps);
    if (!isQuestIncludedForChecklist(quest, status, includeAvailable, index, statusMaps)) {
      continue;
    }
    if (pinnedOnly && !pinnedQuestIds?.has(quest.questId)) {
      continue;
    }

    const questTitle = getQuestDisplayTitle(quest);
    const traderName = index.traderById.get(quest.traderId)?.name ?? quest.traderId;
    const flat =
      index.flattenedObjectivesByQuestId.get(quest.questId) ?? flattenObjectives(quest.objectives);

    for (const { node: obj, isLeaf } of flat) {
      if (!isAllMaps && normalizedMap && !objectiveMatchesMap(obj.map, normalizedMap)) {
        continue;
      }
      if (isObjectiveComplete(quest.questId, obj, statusMaps)) {
        continue;
      }
      if (!isLeaf && !obj.requiredItems?.length && !obj.weaponAssembly && !obj.raidConstraints) {
        continue;
      }

      const live = statusMaps?.objectiveById.get(obj.objectiveId);
      const currentProgress = live?.progress?.current ?? live?.quantity?.current ?? 0;

      results.push({
        questId: quest.questId,
        questTitle,
        traderName,
        objectiveId: obj.objectiveId,
        questType: obj.questType ?? "",
        objectiveText: obj.conditionText?.trim() || "Complete objective",
        currentProgress,
        requiredItems: obj.requiredItems ?? null,
        raidConstraints: obj.raidConstraints ?? null,
      });
    }
  }

  for (const rq of options.repeatableQuests ?? []) {
    const isIncludedStatus =
      isQuestActiveStatus(rq.status) || (includeAvailable && isQuestAvailableStatus(rq.status));
    if (!isIncludedStatus) {
      continue;
    }
    if (pinnedOnly && !pinnedQuestIds?.has(rq.questId)) {
      continue;
    }

    const traderName = rq.traderName || (index.traderById.get(rq.traderId)?.name ?? rq.traderId);
    for (const obj of rq.objectives) {
      if (!isAllMaps && normalizedMap && !objectiveMatchesMap(obj.map, normalizedMap)) {
        continue;
      }
      if (obj.state === ObjectiveProgressState.Complete) {
        continue;
      }

      results.push({
        questId: rq.questId,
        questTitle: rq.title,
        traderName,
        objectiveId: obj.objectiveId,
        questType: obj.conditionType ?? "",
        objectiveText: obj.text?.trim() || "Complete objective",
        currentProgress: Math.max(0, obj.currentCount),
        requiredItems: obj.requiredItems ?? null,
        raidConstraints: obj.raidConstraints ?? null,
      });
    }
  }

  return results;
}

function buildOwnedCountByTpl(
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  loadout: PmcLoadoutSnapshotDto
): Map<string, number> {
  const counts = new Map<string, number>();
  for (const stack of inventoryStacks ?? []) {
    const tpl = normalizeTpl(stack.templateId);
    if (!tpl || stack.count <= 0) continue;
    counts.set(tpl, (counts.get(tpl) ?? 0) + stack.count);
  }
  for (const carried of loadout.carriedItems ?? []) {
    const tpl = normalizeTpl(carried.templateId);
    if (!tpl || carried.count <= 0) continue;
    counts.set(tpl, Math.max(counts.get(tpl) ?? 0, carried.count));
  }
  return counts;
}

function buildConstraintLabelResolver(
  rc: QuestRaidConstraintsDto,
  loadout: PmcLoadoutSnapshotDto
): Map<string, string> {
  const map = new Map<string, string>();
  populatePairLabelMap(rc.weaponTpls, rc.weaponLabels, map);
  populateGroupLabelMap(rc.weaponModGroups, rc.weaponModGroupLabels, map);
  populateGroupLabelMap(rc.weaponModExclusiveGroups, rc.weaponModExclusiveGroupLabels, map);
  populateGroupLabelMap(rc.equipmentGroups, rc.equipmentGroupLabels, map);
  populateGroupLabelMap(rc.equipmentExclusiveGroups, rc.equipmentExclusiveGroupLabels, map);

  for (const w of loadout.equippedWeapons ?? []) {
    const wtpl = normalizeTpl(w.templateId);
    if (wtpl && w.label?.trim() && !map.has(wtpl)) {
      map.set(wtpl, w.label.trim());
    }
    for (const m of w.attachedMods ?? []) {
      const mtpl = normalizeTpl(m.templateId);
      if (mtpl && m.label?.trim() && !map.has(mtpl)) {
        map.set(mtpl, m.label.trim());
      }
    }
  }
  for (const g of loadout.equippedGear ?? []) {
    const gtpl = normalizeTpl(g.templateId);
    if (gtpl && g.label?.trim() && !map.has(gtpl)) {
      map.set(gtpl, g.label.trim());
    }
  }
  for (const c of loadout.carriedItems ?? []) {
    const ctpl = normalizeTpl(c.templateId);
    if (ctpl && c.label?.trim() && !map.has(ctpl)) {
      map.set(ctpl, c.label.trim());
    }
  }
  return map;
}

function resolveModDisplayLabel(
  mod: LoadoutItemRefDto,
  labelResolver: ReadonlyMap<string, string>
): string {
  const rawLabel = mod.label?.trim();
  const normTpl = normalizeTpl(mod.templateId);
  if (rawLabel && rawLabel.toLowerCase() !== normTpl) {
    return rawLabel;
  }
  return labelResolver.get(normTpl) ?? (rawLabel || mod.templateId);
}

function getWeaponMatchedModGroup(
  weapon: EquippedWeaponSnapshotDto,
  modGroups: readonly (readonly string[])[],
  labelResolver: ReadonlyMap<string, string>
): string[] | null {
  const weaponTpl = normalizeTpl(weapon.templateId);
  const byTpl = new Map<string, string>();
  if (weaponTpl) {
    byTpl.set(weaponTpl, weapon.label?.trim() || labelResolver.get(weaponTpl) || weapon.templateId);
  }
  for (const mod of weapon.attachedMods ?? []) {
    const mtpl = normalizeTpl(mod.templateId);
    if (mtpl && !byTpl.has(mtpl)) {
      byTpl.set(mtpl, resolveModDisplayLabel(mod, labelResolver));
    }
  }

  for (const group of modGroups) {
    if (group.length === 0) continue;
    if (group.every((tpl) => byTpl.has(tpl))) {
      return dedupePreserveCase(
        group.map((tpl) => byTpl.get(tpl) ?? labelResolver.get(tpl) ?? tpl)
      );
    }
  }

  return null;
}

function getWeaponExclusiveViolations(
  weapon: EquippedWeaponSnapshotDto,
  exclusiveGroups: readonly (readonly string[])[],
  labelResolver: ReadonlyMap<string, string>
): string[] {
  const attachedByTpl = new Map<string, string>();
  for (const mod of weapon.attachedMods ?? []) {
    const mtpl = normalizeTpl(mod.templateId);
    if (mtpl && !attachedByTpl.has(mtpl)) {
      attachedByTpl.set(mtpl, resolveModDisplayLabel(mod, labelResolver));
    }
  }

  const offending: string[] = [];
  for (const group of exclusiveGroups) {
    if (group.length === 0) continue;
    if (group.every((tpl) => attachedByTpl.has(tpl))) {
      for (const tpl of group) {
        const label = attachedByTpl.get(tpl);
        if (label) offending.push(label);
      }
    }
  }
  return dedupePreserveCase(offending);
}

function evaluateModGroupsAgainstStashAndWeapons(
  modGroups: readonly (readonly string[])[],
  candidateWeapons: readonly EquippedWeaponSnapshotDto[],
  ownedCountByTpl: ReadonlyMap<string, number>,
  labelResolver: ReadonlyMap<string, string>
): { status: LoadoutCheckStatus; matchedItems: string[]; missingItems: string[]; detail: string } {
  const candidateModTpls = new Set<string>();
  for (const w of candidateWeapons) {
    const wtpl = normalizeTpl(w.templateId);
    if (wtpl) candidateModTpls.add(wtpl);
    for (const m of w.attachedMods ?? []) {
      const mtpl = normalizeTpl(m.templateId);
      if (mtpl) candidateModTpls.add(mtpl);
    }
  }

  let bestScore = -1;
  let bestAllAvailable = false;
  let bestMatched: string[] = [];
  let bestMissing: string[] = [];

  for (const group of modGroups) {
    if (group.length === 0) continue;
    const matched: string[] = [];
    const missing: string[] = [];
    let availableCount = 0;

    for (const tpl of group) {
      const label = labelResolver.get(tpl) ?? tpl;
      if (candidateModTpls.has(tpl)) {
        matched.push(label);
        availableCount++;
      } else if ((ownedCountByTpl.get(tpl) ?? 0) > 0) {
        missing.push(label);
        availableCount++;
      } else {
        missing.push(label);
      }
    }

    const allAvailable = availableCount === group.length;
    const score = matched.length * 100 + availableCount;
    if (
      (allAvailable && !bestAllAvailable) ||
      (allAvailable === bestAllAvailable && score > bestScore)
    ) {
      bestScore = score;
      bestAllAvailable = allAvailable;
      bestMatched = matched;
      bestMissing = missing;
    }
  }

  if (bestAllAvailable) {
    return {
      status: "pack_from_stash",
      matchedItems: dedupePreserveCase(bestMatched),
      missingItems: dedupePreserveCase(bestMissing),
      detail: `Required mod(s) owned in stash (${bestMissing.join(", ")}) — attach before raid`,
    };
  }

  if (bestMatched.length > 0 || bestScore > 0) {
    return {
      status: "partial",
      matchedItems: dedupePreserveCase(bestMatched),
      missingItems: dedupePreserveCase(bestMissing),
      detail: `Missing required mod(s): ${bestMissing.join(", ")}`,
    };
  }

  return {
    status: "missing",
    matchedItems: [],
    missingItems: dedupePreserveCase(bestMissing),
    detail: "No matching weapon mod equipped or owned in stash",
  };
}

function measureCarriedItem(
  loadout: PmcLoadoutSnapshotDto,
  tplSet: ReadonlySet<string>
): { packedOnPmc: number; inSecuredContainer: number } {
  let packedOnPmc = 0;
  let inSecuredContainer = 0;
  for (const carried of loadout.carriedItems ?? []) {
    if (!tplSet.has(normalizeTpl(carried.templateId))) continue;
    packedOnPmc += Math.max(0, carried.count);
    inSecuredContainer += Math.max(0, carried.inSecuredContainerCount);
  }
  return { packedOnPmc, inSecuredContainer };
}

function evaluateExfilFeeCheck(
  exfil: RaidPrepExfilRequirement,
  index: BuiltQuestIndex,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  loadout: PmcLoadoutSnapshotDto
): RaidLoadoutCheckItem | null {
  const normTpl = normalizeTpl(exfil.requiredItemTpl);
  const needed = Math.max(0, exfil.requiredItemCount ?? 0);
  if (!normTpl || needed <= 0) {
    return null;
  }

  const tplSet = new Set([normTpl]);
  const { packedOnPmc, inSecuredContainer } = measureCarriedItem(loadout, tplSet);

  let totalFromStacks = 0;
  for (const stack of inventoryStacks ?? []) {
    if (stack.count <= 0) continue;
    if (normalizeTpl(stack.templateId) === normTpl) {
      totalFromStacks += stack.count;
    }
  }

  const totalOwned = Math.max(totalFromStacks, packedOnPmc);
  const inStashCount = Math.max(0, totalOwned - packedOnPmc);
  const itemLabel = exfil.requiredItemLabel?.trim() || exfil.requiredItemTpl || normTpl;

  let status: LoadoutCheckStatus;
  let detail: string;
  if (packedOnPmc >= needed) {
    status = "ready";
    detail =
      inSecuredContainer > 0
        ? `${packedOnPmc}/${needed} carried on PMC (${inSecuredContainer} in secure container) for ${exfil.displayName}`
        : `${packedOnPmc}/${needed} carried on PMC for ${exfil.displayName}`;
  } else if (totalOwned >= needed) {
    status = "pack_from_stash";
    detail = `${packedOnPmc}/${needed} carried · ${inStashCount} in stash — pack for ${exfil.displayName}`;
  } else {
    status = "missing";
    detail = `${totalOwned}/${needed} owned — bring ${itemLabel} for ${exfil.displayName}`;
  }

  const primaryQuestId = exfil.questIds[0] ?? "";
  const primaryQuest = primaryQuestId ? index.questById.get(primaryQuestId) : undefined;
  const traderName = primaryQuest
    ? (index.traderById.get(primaryQuest.traderId)?.name ?? primaryQuest.traderId)
    : "Exfil";

  return {
    id: `exfil_fee|${exfil.key}`,
    kind: "exfil_fee",
    status,
    questId: primaryQuestId,
    questTitle: exfil.questTitles.length > 0 ? exfil.questTitles.join(" · ") : exfil.displayName,
    traderName,
    objectiveId: exfil.key,
    objectiveText: exfil.objectiveSummaries[0] || exfil.displayName,
    label: `${exfil.displayName} · ${itemLabel}`,
    detail,
    neededCount: needed,
    packedCount: packedOnPmc,
    inStashCount,
    inSecuredContainerCount: inSecuredContainer,
    matchedItems: packedOnPmc > 0 ? [itemLabel] : undefined,
    missingItems: packedOnPmc >= needed ? [] : [itemLabel],
    exfilName: exfil.exitName,
    exfilDisplayName: exfil.displayName,
    requiredItemTpl: exfil.requiredItemTpl ?? undefined,
  };
}

function evaluateBringItemCheck(
  obj: NormalizedLoadoutObjective,
  req: QuestItemRequirementDto,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  loadout: PmcLoadoutSnapshotDto
): RaidLoadoutCheckItem | null {
  const tpls = normalizeTplList(req.targetItemTpls);
  if (tpls.length === 0) {
    return null;
  }

  const tplSet = new Set(tpls);
  const label = resolveRequirementLabel(req);
  const baseQty = Math.max(1, req.quantity || 1);
  const needed = Math.max(0, baseQty - Math.max(0, obj.currentProgress));
  if (needed <= 0) {
    return null;
  }

  const primaryKey = tpls[0] ?? label.toLowerCase();

  if (req.isQuestItem === true) {
    const matchedRaid = (loadout.questRaidItems ?? []).filter((item) =>
      tplSet.has(normalizeTpl(item.templateId))
    );
    const matchedStash = (loadout.questStashItems ?? []).filter((item) =>
      tplSet.has(normalizeTpl(item.templateId))
    );
    const packedOnPmc = matchedRaid.length;
    const inQuestStash = matchedStash.length;
    const totalQuestItems = packedOnPmc + inQuestStash;

    let status: LoadoutCheckStatus;
    let detail: string;
    if (packedOnPmc >= needed) {
      status = "ready";
      detail = `${packedOnPmc}/${needed} in quest raid inventory`;
    } else if (totalQuestItems >= needed) {
      status = "pack_from_stash";
      detail = `${packedOnPmc}/${needed} on PMC · ${inQuestStash} in Quest Stash — transfer before raid`;
    } else if (totalQuestItems > 0) {
      status = "partial";
      detail = `${packedOnPmc}/${needed} on PMC · ${inQuestStash} in Quest Stash`;
    } else {
      status = "missing";
      detail = `0/${needed} in quest inventory`;
    }

    return {
      id: `${obj.questId}|${obj.objectiveId}|quest_item|${primaryKey}`,
      kind: "quest_item",
      status,
      questId: obj.questId,
      questTitle: obj.questTitle,
      traderName: obj.traderName,
      objectiveId: obj.objectiveId,
      objectiveText: obj.objectiveText,
      label,
      detail,
      neededCount: needed,
      packedCount: packedOnPmc,
      inQuestStashCount: inQuestStash,
      matchedItems:
        matchedRaid.length > 0 ? dedupePreserveCase(matchedRaid.map((i) => i.label)) : undefined,
      missingItems: packedOnPmc >= needed ? [] : [label],
    };
  }

  const { packedOnPmc, inSecuredContainer } = measureCarriedItem(loadout, tplSet);

  const qualifiers = buildQualifiers(req);
  let totalFromStacks = 0;
  for (const stack of inventoryStacks ?? []) {
    if (stack.count <= 0) continue;
    if (stackMatchesQualifiers(tplSet, qualifiers, stack)) {
      totalFromStacks += stack.count;
    }
  }

  const totalOwned = Math.max(totalFromStacks, packedOnPmc);
  const inStashCount = Math.max(0, totalOwned - packedOnPmc);

  let status: LoadoutCheckStatus;
  let detail: string;
  if (packedOnPmc >= needed) {
    status = "ready";
    detail =
      inSecuredContainer > 0
        ? `${packedOnPmc}/${needed} packed on PMC (${inSecuredContainer} in secure container)`
        : `${packedOnPmc}/${needed} packed on PMC`;
  } else if (totalOwned >= needed) {
    status = "pack_from_stash";
    detail = `${packedOnPmc}/${needed} packed · ${inStashCount} in stash — pack before raid`;
  } else if (totalOwned > 0) {
    status = "partial";
    detail = `${totalOwned}/${needed} owned (${packedOnPmc} packed, ${inStashCount} in stash)`;
  } else {
    status = "missing";
    detail = `0/${needed} owned`;
  }

  return {
    id: `${obj.questId}|${obj.objectiveId}|bring|${primaryKey}`,
    kind: "bring_item",
    status,
    questId: obj.questId,
    questTitle: obj.questTitle,
    traderName: obj.traderName,
    objectiveId: obj.objectiveId,
    objectiveText: obj.objectiveText,
    label,
    detail,
    neededCount: needed,
    packedCount: packedOnPmc,
    inStashCount,
    inSecuredContainerCount: inSecuredContainer,
    matchedItems: packedOnPmc > 0 ? [label] : undefined,
    missingItems: packedOnPmc >= needed ? [] : [label],
  };
}

function evaluateCandidateWeaponMods(params: {
  obj: NormalizedLoadoutObjective;
  candidateWeapons: readonly EquippedWeaponSnapshotDto[];
  modGroups: readonly (readonly string[])[];
  modExclusiveGroups: readonly (readonly string[])[];
  modLabel: string;
  ownedCountByTpl: ReadonlyMap<string, number>;
  labelResolver: ReadonlyMap<string, string>;
}): RaidLoadoutCheckItem[] {
  const {
    obj,
    candidateWeapons,
    modGroups,
    modExclusiveGroups,
    modLabel,
    ownedCountByTpl,
    labelResolver,
  } = params;
  const checks: RaidLoadoutCheckItem[] = [];
  const hasModReq = modGroups.length > 0;
  const hasModExcl = modExclusiveGroups.length > 0;

  const offendingModLabels: string[] = [];
  const weaponAnalysis = candidateWeapons.map((w) => {
    const violations = hasModExcl
      ? getWeaponExclusiveViolations(w, modExclusiveGroups, labelResolver)
      : [];
    for (const v of violations) {
      offendingModLabels.push(v);
    }
    const matchedMods = hasModReq ? getWeaponMatchedModGroup(w, modGroups, labelResolver) : null;
    return { weapon: w, violations, matchedMods };
  });

  const uniqueOffending = dedupePreserveCase(offendingModLabels);
  if (uniqueOffending.length > 0) {
    checks.push({
      id: `${obj.questId}|${obj.objectiveId}|forbidden_mod`,
      kind: "forbidden_mod",
      status: "forbidden_equipped",
      questId: obj.questId,
      questTitle: obj.questTitle,
      traderName: obj.traderName,
      objectiveId: obj.objectiveId,
      objectiveText: obj.objectiveText,
      label: `Forbidden mod: ${uniqueOffending.join(", ")}`,
      detail: `Remove forbidden mod(s) from equipped weapon: ${uniqueOffending.join(", ")}`,
      offendingItems: uniqueOffending,
    });
  }

  if (hasModReq) {
    const cleanMatch = weaponAnalysis.find(
      (entry) => entry.matchedMods !== null && entry.violations.length === 0
    );
    if (cleanMatch?.matchedMods) {
      checks.push({
        id: `${obj.questId}|${obj.objectiveId}|weapon_mod`,
        kind: "weapon_mod",
        status: "ready",
        questId: obj.questId,
        questTitle: obj.questTitle,
        traderName: obj.traderName,
        objectiveId: obj.objectiveId,
        objectiveText: obj.objectiveText,
        label: modLabel,
        detail: `Mounted on ${cleanMatch.weapon.label}: ${cleanMatch.matchedMods.join(" + ")}`,
        matchedItems: cleanMatch.matchedMods,
      });
    } else {
      const violatedMatch = weaponAnalysis.find((entry) => entry.matchedMods !== null);
      if (violatedMatch?.matchedMods) {
        checks.push({
          id: `${obj.questId}|${obj.objectiveId}|weapon_mod`,
          kind: "weapon_mod",
          status: "partial",
          questId: obj.questId,
          questTitle: obj.questTitle,
          traderName: obj.traderName,
          objectiveId: obj.objectiveId,
          objectiveText: obj.objectiveText,
          label: modLabel,
          detail: `Required mod(s) mounted on ${violatedMatch.weapon.label}, but weapon has forbidden mod(s)`,
          matchedItems: violatedMatch.matchedMods,
        });
      } else {
        const modEval = evaluateModGroupsAgainstStashAndWeapons(
          modGroups,
          candidateWeapons,
          ownedCountByTpl,
          labelResolver
        );
        checks.push({
          id: `${obj.questId}|${obj.objectiveId}|weapon_mod`,
          kind: "weapon_mod",
          status: modEval.status,
          questId: obj.questId,
          questTitle: obj.questTitle,
          traderName: obj.traderName,
          objectiveId: obj.objectiveId,
          objectiveText: obj.objectiveText,
          label: modLabel,
          detail: modEval.detail,
          matchedItems: modEval.matchedItems.length > 0 ? modEval.matchedItems : undefined,
          missingItems: modEval.missingItems.length > 0 ? modEval.missingItems : undefined,
        });
      }
    }
  }

  return checks;
}

function evaluateObjectiveWeaponConstraints(
  obj: NormalizedLoadoutObjective,
  rc: QuestRaidConstraintsDto,
  loadout: PmcLoadoutSnapshotDto,
  ownedCountByTpl: ReadonlyMap<string, number>,
  labelResolver: ReadonlyMap<string, string>
): RaidLoadoutCheckItem[] {
  const checks: RaidLoadoutCheckItem[] = [];
  const weaponTpls = normalizeTplList(rc.weaponTpls);
  const modGroups = normalizeTplGroups(rc.weaponModGroups);
  const modExclusiveGroups = normalizeTplGroups(rc.weaponModExclusiveGroups);

  const hasWeaponReq = weaponTpls.length > 0;
  const hasModReq = modGroups.length > 0;
  const hasModExcl = modExclusiveGroups.length > 0;

  if (!hasWeaponReq && !hasModReq && !hasModExcl) {
    return checks;
  }

  const equippedWeapons = loadout.equippedWeapons ?? [];
  const modSummary = summarizeConstraintGroups(
    rc.weaponModGroupLabels && rc.weaponModGroupLabels.length > 0
      ? rc.weaponModGroupLabels
      : (rc.weaponModGroups ?? [])
  );
  const modLabel = modSummary ? `Mod: ${modSummary}` : "Required weapon mod";

  if (!hasWeaponReq) {
    return evaluateCandidateWeaponMods({
      obj,
      candidateWeapons: equippedWeapons,
      modGroups,
      modExclusiveGroups,
      modLabel,
      ownedCountByTpl,
      labelResolver,
    });
  }

  const allowedSet = new Set(weaponTpls);
  const matchingWeapons = equippedWeapons.filter((w) => allowedSet.has(normalizeTpl(w.templateId)));
  const weaponDisplayList =
    rc.weaponLabels && rc.weaponLabels.length > 0 ? rc.weaponLabels : (rc.weaponTpls ?? weaponTpls);
  const weaponLabel = summarizeConstraintGroups([weaponDisplayList]);

  if (matchingWeapons.length === 0) {
    const weaponInStash = weaponTpls.some((tpl) => (ownedCountByTpl.get(tpl) ?? 0) > 0);
    checks.push({
      id: `${obj.questId}|${obj.objectiveId}|weapon`,
      kind: "weapon",
      status: weaponInStash ? "pack_from_stash" : "missing",
      questId: obj.questId,
      questTitle: obj.questTitle,
      traderName: obj.traderName,
      objectiveId: obj.objectiveId,
      objectiveText: obj.objectiveText,
      label: weaponLabel,
      detail: weaponInStash
        ? "Required weapon in stash — equip before raid"
        : "No matching weapon equipped or in stash",
      missingItems: [weaponLabel],
    });

    if (hasModReq) {
      const modEval = evaluateModGroupsAgainstStashAndWeapons(
        modGroups,
        [],
        ownedCountByTpl,
        labelResolver
      );
      checks.push({
        id: `${obj.questId}|${obj.objectiveId}|weapon_mod`,
        kind: "weapon_mod",
        status: modEval.status,
        questId: obj.questId,
        questTitle: obj.questTitle,
        traderName: obj.traderName,
        objectiveId: obj.objectiveId,
        objectiveText: obj.objectiveText,
        label: modLabel,
        detail: modEval.detail,
        matchedItems: modEval.matchedItems.length > 0 ? modEval.matchedItems : undefined,
        missingItems: modEval.missingItems.length > 0 ? modEval.missingItems : undefined,
      });
    }

    return checks;
  }

  checks.push({
    id: `${obj.questId}|${obj.objectiveId}|weapon`,
    kind: "weapon",
    status: "ready",
    questId: obj.questId,
    questTitle: obj.questTitle,
    traderName: obj.traderName,
    objectiveId: obj.objectiveId,
    objectiveText: obj.objectiveText,
    label: weaponLabel,
    detail: `Equipped: ${dedupePreserveCase(matchingWeapons.map((w) => w.label)).join(", ")}`,
    matchedItems: dedupePreserveCase(matchingWeapons.map((w) => w.label)),
  });

  checks.push(
    ...evaluateCandidateWeaponMods({
      obj,
      candidateWeapons: matchingWeapons,
      modGroups,
      modExclusiveGroups,
      modLabel,
      ownedCountByTpl,
      labelResolver,
    })
  );

  return checks;
}

function evaluateObjectiveEquipmentConstraints(
  obj: NormalizedLoadoutObjective,
  rc: QuestRaidConstraintsDto,
  loadout: PmcLoadoutSnapshotDto,
  ownedCountByTpl: ReadonlyMap<string, number>,
  labelResolver: ReadonlyMap<string, string>
): RaidLoadoutCheckItem[] {
  const checks: RaidLoadoutCheckItem[] = [];
  const eqGroups = normalizeTplGroups(rc.equipmentGroups);
  const eqExclusiveGroups = normalizeTplGroups(rc.equipmentExclusiveGroups);

  if (eqGroups.length > 0) {
    const equippedGearByTpl = new Map<string, LoadoutItemRefDto>();
    for (const item of loadout.equippedGear ?? []) {
      const tpl = normalizeTpl(item.templateId);
      if (tpl && !equippedGearByTpl.has(tpl)) {
        equippedGearByTpl.set(tpl, item);
      }
    }

    const eqSummaryLabel = summarizeConstraintGroups(
      rc.equipmentGroupLabels && rc.equipmentGroupLabels.length > 0
        ? rc.equipmentGroupLabels
        : (rc.equipmentGroups ?? [])
    );

    let satisfiedWorn: string[] | null = null;
    interface EquipmentOptionCandidate {
      worn: string[];
      missingLabels: string[];
      ownedMissingCount: number;
      allMissingOwned: boolean;
    }
    let bestOption: EquipmentOptionCandidate | null = null;

    for (const group of eqGroups) {
      const worn: string[] = [];
      const missingLabels: string[] = [];
      let ownedMissingCount = 0;

      for (const tpl of group) {
        const equipped = equippedGearByTpl.get(tpl);
        if (equipped) {
          worn.push(resolveModDisplayLabel(equipped, labelResolver));
        } else {
          const label = labelResolver.get(tpl) ?? tpl;
          missingLabels.push(label);
          if ((ownedCountByTpl.get(tpl) ?? 0) > 0) {
            ownedMissingCount++;
          }
        }
      }

      if (missingLabels.length === 0) {
        satisfiedWorn = dedupePreserveCase(worn);
        break;
      }

      const candidate: EquipmentOptionCandidate = {
        worn: dedupePreserveCase(worn),
        missingLabels: dedupePreserveCase(missingLabels),
        ownedMissingCount,
        allMissingOwned: ownedMissingCount === missingLabels.length,
      };

      if (!bestOption) {
        bestOption = candidate;
      } else if (candidate.worn.length > bestOption.worn.length) {
        bestOption = candidate;
      } else if (candidate.worn.length === bestOption.worn.length) {
        if (candidate.allMissingOwned !== bestOption.allMissingOwned) {
          if (candidate.allMissingOwned) bestOption = candidate;
        } else if (candidate.ownedMissingCount > bestOption.ownedMissingCount) {
          bestOption = candidate;
        } else if (
          candidate.ownedMissingCount === bestOption.ownedMissingCount &&
          candidate.missingLabels.length < bestOption.missingLabels.length
        ) {
          bestOption = candidate;
        }
      }
    }

    if (satisfiedWorn) {
      checks.push({
        id: `${obj.questId}|${obj.objectiveId}|equipment`,
        kind: "equipment",
        status: "ready",
        questId: obj.questId,
        questTitle: obj.questTitle,
        traderName: obj.traderName,
        objectiveId: obj.objectiveId,
        objectiveText: obj.objectiveText,
        label: eqSummaryLabel,
        detail: `Equipped: ${satisfiedWorn.join(" + ")}`,
        matchedItems: satisfiedWorn,
        missingItems: [],
      });
    } else if (bestOption) {
      let status: LoadoutCheckStatus;
      let detail: string;
      if (bestOption.allMissingOwned) {
        status = "pack_from_stash";
        detail =
          bestOption.worn.length > 0
            ? `Wearing ${bestOption.worn.join(" + ")}; equip ${bestOption.missingLabels.join(" + ")} from stash`
            : `Owned in stash — equip ${bestOption.missingLabels.join(" + ")}`;
      } else if (bestOption.worn.length > 0 || bestOption.ownedMissingCount > 0) {
        status = "partial";
        detail =
          bestOption.worn.length > 0
            ? `Wearing ${bestOption.worn.join(" + ")}; missing ${bestOption.missingLabels.join(", ")}`
            : `Partially owned in stash; missing ${bestOption.missingLabels.join(", ")}`;
      } else {
        status = "missing";
        detail = `Missing required gear: ${bestOption.missingLabels.join(", ")}`;
      }

      checks.push({
        id: `${obj.questId}|${obj.objectiveId}|equipment`,
        kind: "equipment",
        status,
        questId: obj.questId,
        questTitle: obj.questTitle,
        traderName: obj.traderName,
        objectiveId: obj.objectiveId,
        objectiveText: obj.objectiveText,
        label: eqSummaryLabel,
        detail,
        matchedItems: bestOption.worn.length > 0 ? bestOption.worn : undefined,
        missingItems: bestOption.missingLabels,
      });
    }
  }

  if (eqExclusiveGroups.length > 0) {
    // Union of equippedGear + equippedWeapons + each weapon's attachedMods (catches armor, NVGs, thermals)
    const equippedUnion = new Map<string, string>();
    for (const item of loadout.equippedGear ?? []) {
      const tpl = normalizeTpl(item.templateId);
      if (tpl && !equippedUnion.has(tpl)) {
        equippedUnion.set(tpl, resolveModDisplayLabel(item, labelResolver));
      }
    }
    for (const weapon of loadout.equippedWeapons ?? []) {
      const wtpl = normalizeTpl(weapon.templateId);
      if (wtpl && !equippedUnion.has(wtpl)) {
        equippedUnion.set(
          wtpl,
          weapon.label?.trim() || labelResolver.get(wtpl) || weapon.templateId
        );
      }
      for (const mod of weapon.attachedMods ?? []) {
        const mtpl = normalizeTpl(mod.templateId);
        if (mtpl && !equippedUnion.has(mtpl)) {
          equippedUnion.set(mtpl, resolveModDisplayLabel(mod, labelResolver));
        }
      }
    }

    const offendingGear: string[] = [];
    for (const group of eqExclusiveGroups) {
      if (group.length > 0 && group.every((tpl) => equippedUnion.has(tpl))) {
        for (const tpl of group) {
          const label = equippedUnion.get(tpl);
          if (label) offendingGear.push(label);
        }
      }
    }

    const uniqueOffendingGear = dedupePreserveCase(offendingGear);
    if (uniqueOffendingGear.length > 0) {
      checks.push({
        id: `${obj.questId}|${obj.objectiveId}|forbidden_gear`,
        kind: "forbidden_gear",
        status: "forbidden_equipped",
        questId: obj.questId,
        questTitle: obj.questTitle,
        traderName: obj.traderName,
        objectiveId: obj.objectiveId,
        objectiveText: obj.objectiveText,
        label: `Forbidden gear: ${uniqueOffendingGear.join(", ")}`,
        detail: `Remove forbidden equipped item(s): ${uniqueOffendingGear.join(", ")}`,
        offendingItems: uniqueOffendingGear,
      });
    }
  }

  return checks;
}

/**
 * Evaluates the live PMC loadout snapshot against incomplete quest objectives on `mapId`
 * (or `"all"` maps) for bring/plant items, quest items, weapons, weapon mods, and gear constraints.
 */
export function evaluateRaidLoadout(
  mapId: string,
  index: BuiltQuestIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  loadout: PmcLoadoutSnapshotDto | null | undefined,
  options: EvaluateRaidLoadoutOptions = {}
): RaidLoadoutEvaluation {
  if (!loadout) {
    return {
      hasLoadoutData: false,
      equippedWeapons: [],
      equippedGear: [],
      checks: [],
      readyCount: 0,
      attentionCount: 0,
      missingCount: 0,
      forbiddenCount: 0,
      overallStatus: "unavailable",
    };
  }

  const objectives = collectLoadoutObjectives(mapId, index, statusMaps, options);
  const ownedCountByTpl = buildOwnedCountByTpl(inventoryStacks, loadout);
  const checks: RaidLoadoutCheckItem[] = [];

  for (const obj of objectives) {
    const qType = obj.questType.trim().toLowerCase();
    if (BRING_OR_PLANT_TYPES.has(qType) && obj.requiredItems && obj.requiredItems.length > 0) {
      for (const req of obj.requiredItems) {
        const itemCheck = evaluateBringItemCheck(obj, req, inventoryStacks, loadout);
        if (itemCheck) {
          checks.push(itemCheck);
        }
      }
    }

    if (obj.raidConstraints) {
      const labelResolver = buildConstraintLabelResolver(obj.raidConstraints, loadout);
      checks.push(
        ...evaluateObjectiveWeaponConstraints(
          obj,
          obj.raidConstraints,
          loadout,
          ownedCountByTpl,
          labelResolver
        )
      );
      checks.push(
        ...evaluateObjectiveEquipmentConstraints(
          obj,
          obj.raidConstraints,
          loadout,
          ownedCountByTpl,
          labelResolver
        )
      );
    }
  }

  const exfilReqs: RaidPrepExfilRequirement[] = options.exfilRequirements
    ? [...options.exfilRequirements]
    : options.plan?.exfilRequirements
      ? [...options.plan.exfilRequirements]
      : mapId.trim().toLowerCase() === "all"
        ? (() => {
            const seen = new Set<string>();
            const allExfils: RaidPrepExfilRequirement[] = [];
            for (const m of index.maps) {
              if (m.isSynthetic || isNonRaidMapId(m.mapId)) continue;
              for (const ex of collectMapExfilRequirements(m.mapId, index, statusMaps, options)) {
                if (!seen.has(ex.key)) {
                  seen.add(ex.key);
                  allExfils.push(ex);
                }
              }
            }
            return allExfils;
          })()
        : collectMapExfilRequirements(mapId, index, statusMaps, options);

  for (const exfil of exfilReqs) {
    const exfilCheck = evaluateExfilFeeCheck(exfil, index, inventoryStacks, loadout);
    if (exfilCheck) {
      checks.push(exfilCheck);
    }
  }

  let readyCount = 0;
  let attentionCount = 0;
  let missingCount = 0;
  let forbiddenCount = 0;

  for (const check of checks) {
    switch (check.status) {
      case "ready":
        readyCount++;
        break;
      case "pack_from_stash":
      case "partial":
        attentionCount++;
        break;
      case "missing":
        missingCount++;
        break;
      case "forbidden_equipped":
        forbiddenCount++;
        break;
    }
  }

  let overallStatus: RaidLoadoutEvaluation["overallStatus"] = "ready";
  if (forbiddenCount > 0) {
    overallStatus = "forbidden";
  } else if (missingCount > 0) {
    overallStatus = "missing";
  } else if (attentionCount > 0) {
    overallStatus = "attention";
  }

  return {
    hasLoadoutData: true,
    equippedWeapons: loadout.equippedWeapons ?? [],
    equippedGear: loadout.equippedGear ?? [],
    checks,
    readyCount,
    attentionCount,
    missingCount,
    forbiddenCount,
    overallStatus,
  };
}

// ---------------------------------------------------------------------------
// B. In-Raid Quest Inventory Risk Analyzer
// ---------------------------------------------------------------------------

export type QuestInventoryRecommendedAction = "turn_in_now" | "plant_on_map" | "keep_safe";

export interface QuestInventoryLinkedQuest {
  questId: string;
  questTitle: string;
  traderId: string;
  traderName: string;
  questStatus: QuestStatus;
  objectiveId: string;
  objectiveType: string;
  objectiveText: string;
  mapId: string | null;
  mapName: string | null;
  action: QuestInventoryRecommendedAction;
  isRepeatable?: boolean;
}

export interface QuestInventoryRiskItem {
  itemId: string;
  templateId: string;
  label: string;
  isAtRiskInRaidPouch: boolean;
  recommendedAction: QuestInventoryRecommendedAction;
  linkedQuests: QuestInventoryLinkedQuest[];
}

export interface QuestInventoryRiskAnalysis {
  hasLoadoutData: boolean;
  raidItems: QuestInventoryRiskItem[];
  stashItems: QuestInventoryRiskItem[];
  atRiskCount: number;
  stashCount: number;
  turnInNowCount: number;
  plantOnMapCount: number;
  riskSignature: string;
}

function actionPriority(action: QuestInventoryRecommendedAction): number {
  switch (action) {
    case "turn_in_now":
      return 3;
    case "plant_on_map":
      return 2;
    case "keep_safe":
      return 1;
  }
}

function classifyQuestInventoryAction(
  objectiveType: string,
  questStatus: QuestStatus
): QuestInventoryRecommendedAction {
  if (!isQuestActiveStatus(questStatus)) {
    return "keep_safe";
  }
  if (isHandInObjectiveType(objectiveType)) {
    return "turn_in_now";
  }
  const lower = objectiveType.trim().toLowerCase();
  if (QUEST_ITEM_PLANT_TYPES.has(lower)) {
    return "plant_on_map";
  }
  return "keep_safe";
}

function addLinkedQuestCandidate(
  bucketMap: Map<string, Map<string, QuestInventoryLinkedQuest>>,
  tpl: string,
  candidate: QuestInventoryLinkedQuest
): void {
  let byQuest = bucketMap.get(tpl);
  if (!byQuest) {
    byQuest = new Map();
    bucketMap.set(tpl, byQuest);
  }
  const existing = byQuest.get(candidate.questId);
  if (!existing || actionPriority(candidate.action) > actionPriority(existing.action)) {
    byQuest.set(candidate.questId, candidate);
  }
}

/**
 * Analyzes in-raid quest pouch items (`questRaidItems`, lost on death) and quest stash items
 * (`questStashItems`) against incomplete objectives to recommend immediate turn-ins or plantings.
 */
export function analyzeQuestInventory(
  loadout: PmcLoadoutSnapshotDto | null | undefined,
  questIndex: BuiltQuestIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  repeatableQuests?: readonly RepeatableQuestDto[] | null
): QuestInventoryRiskAnalysis {
  if (!loadout) {
    return {
      hasLoadoutData: false,
      raidItems: [],
      stashItems: [],
      atRiskCount: 0,
      stashCount: 0,
      turnInNowCount: 0,
      plantOnMapCount: 0,
      riskSignature: "",
    };
  }

  const primaryByTpl = new Map<string, Map<string, QuestInventoryLinkedQuest>>();
  const fallbackByTpl = new Map<string, Map<string, QuestInventoryLinkedQuest>>();

  for (const quest of questIndex.allQuests) {
    const status = getQuestStatus(quest.questId, statusMaps);
    if (status === QuestStatus.Success) {
      continue;
    }

    const btrFamily = questIndex.btrFamilyByQuestId.get(quest.questId);
    if (btrFamily) {
      const activeMember = resolveBtrActiveFamilyMember(btrFamily, statusMaps);
      if (activeMember) {
        if (quest.questId !== activeMember) continue;
      } else if (quest.questId !== btrFamily.summaryQuestId) {
        continue;
      }
    }

    const isPrimaryScope = isQuestActiveStatus(status) || isQuestAvailableStatus(status);
    const targetMap = isPrimaryScope ? primaryByTpl : fallbackByTpl;
    const questTitle = getQuestDisplayTitle(quest);
    const traderName = questIndex.traderById.get(quest.traderId)?.name ?? quest.traderId;
    const flat =
      questIndex.flattenedObjectivesByQuestId.get(quest.questId) ??
      flattenObjectives(quest.objectives);

    for (const { node: obj } of flat) {
      if (!obj.requiredItems || obj.requiredItems.length === 0) continue;
      if (isObjectiveComplete(quest.questId, obj, statusMaps)) continue;

      const objType = obj.questType ?? "";
      const action = isPrimaryScope ? classifyQuestInventoryAction(objType, status) : "keep_safe";
      const mapIds = extractMapIdsFromRef(obj.map);
      const primaryMapId = mapIds[0] ?? null;
      const primaryMapName =
        (primaryMapId ? questIndex.mapById.get(primaryMapId)?.name : null) ?? obj.map?.name ?? null;

      for (const req of obj.requiredItems) {
        for (const tpl of normalizeTplList(req.targetItemTpls)) {
          addLinkedQuestCandidate(targetMap, tpl, {
            questId: quest.questId,
            questTitle,
            traderId: quest.traderId,
            traderName,
            questStatus: status,
            objectiveId: obj.objectiveId,
            objectiveType: objType,
            objectiveText: obj.conditionText?.trim() || "Complete objective",
            mapId: primaryMapId,
            mapName: primaryMapName,
            action,
            isRepeatable: false,
          });
        }
      }
    }
  }

  for (const rq of repeatableQuests ?? []) {
    if (rq.status === QuestStatus.Success) continue;
    const isPrimaryScope = isQuestActiveStatus(rq.status);
    const targetMap = isPrimaryScope ? primaryByTpl : fallbackByTpl;
    const traderName =
      rq.traderName || (questIndex.traderById.get(rq.traderId)?.name ?? rq.traderId);

    for (const obj of rq.objectives) {
      if (obj.state === ObjectiveProgressState.Complete) continue;
      if (!obj.requiredItems || obj.requiredItems.length === 0) continue;
      const objType = obj.conditionType ?? "";
      const action = isPrimaryScope
        ? classifyQuestInventoryAction(objType, rq.status)
        : "keep_safe";
      const mapIds = extractMapIdsFromRef(obj.map);
      const primaryMapId = mapIds[0] ?? null;
      const primaryMapName =
        (primaryMapId ? questIndex.mapById.get(primaryMapId)?.name : null) ?? obj.map?.name ?? null;

      for (const req of obj.requiredItems) {
        for (const tpl of normalizeTplList(req.targetItemTpls)) {
          addLinkedQuestCandidate(targetMap, tpl, {
            questId: rq.questId,
            questTitle: rq.title,
            traderId: rq.traderId,
            traderName,
            questStatus: rq.status,
            objectiveId: obj.objectiveId,
            objectiveType: objType,
            objectiveText: obj.text?.trim() || "Complete objective",
            mapId: primaryMapId,
            mapName: primaryMapName,
            action,
            isRepeatable: true,
          });
        }
      }
    }
  }

  const projectItem = (
    item: PmcLoadoutSnapshotDto["questRaidItems"][number],
    isAtRiskInRaidPouch: boolean
  ): QuestInventoryRiskItem => {
    const tpl = normalizeTpl(item.templateId);
    const primaryLinks = primaryByTpl.get(tpl);
    const fallbackLinks = !primaryLinks || primaryLinks.size === 0 ? fallbackByTpl.get(tpl) : null;
    const linkedQuests = Array.from((primaryLinks ?? fallbackLinks)?.values() ?? []).sort(
      (a, b) =>
        actionPriority(b.action) - actionPriority(a.action) ||
        a.questTitle.localeCompare(b.questTitle)
    );

    const recommendedAction: QuestInventoryRecommendedAction =
      linkedQuests[0]?.action ?? "keep_safe";

    return {
      itemId: item.itemId,
      templateId: item.templateId,
      label: item.label?.trim() || item.templateId,
      isAtRiskInRaidPouch,
      recommendedAction,
      linkedQuests,
    };
  };

  const raidItems = (loadout.questRaidItems ?? []).map((item) => projectItem(item, true));
  const stashItems = (loadout.questStashItems ?? []).map((item) => projectItem(item, false));

  let turnInNowCount = 0;
  let plantOnMapCount = 0;
  for (const entry of [...raidItems, ...stashItems]) {
    if (entry.recommendedAction === "turn_in_now") turnInNowCount++;
    else if (entry.recommendedAction === "plant_on_map") plantOnMapCount++;
  }

  const riskSignature = (loadout.questRaidItems ?? [])
    .map((item) => `${normalizeTpl(item.itemId)}:${normalizeTpl(item.templateId)}`)
    .sort()
    .join("|");

  return {
    hasLoadoutData: true,
    raidItems,
    stashItems,
    atRiskCount: raidItems.length,
    stashCount: stashItems.length,
    turnInNowCount,
    plantOnMapCount,
    riskSignature,
  };
}

// ---------------------------------------------------------------------------
// C. Instant "Hand-In Ready in Stash" Analyzer
// ---------------------------------------------------------------------------

export interface HandInReadyAlert {
  id: string;
  questId: string;
  questTitle: string;
  traderId: string;
  traderName: string;
  questStatus: QuestStatus;
  objectiveId: string;
  objectiveText: string;
  itemLabel: string;
  templateIds: string[];
  foundInRaid: boolean;
  isQuestItem: boolean;
  remainingNeeded: number;
  matchingOwned: number;
  inQuestRaidCount?: number;
  inQuestStashCount?: number;
  isRepeatable?: boolean;
}

export interface HandInReadySummary {
  alerts: HandInReadyAlert[];
  byTraderId: Map<string, number>;
  byQuestId: Map<string, HandInReadyAlert[]>;
}

/**
 * Finds incomplete hand-in (`HandoverItem` / `ItemHandover` / `ItemDelivery`) objectives across
 * active quests and active repeatables that the player already has enough matching items to submit.
 */
export function findHandInReadyObjectives(
  questIndex: BuiltQuestIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  loadout?: PmcLoadoutSnapshotDto | null,
  options?: { repeatableQuests?: readonly RepeatableQuestDto[] }
): HandInReadySummary {
  const alerts: HandInReadyAlert[] = [];

  const evaluateObjectiveReq = (params: {
    questId: string;
    questTitle: string;
    traderId: string;
    traderName: string;
    questStatus: QuestStatus;
    objectiveId: string;
    objectiveText: string;
    currentProgress: number;
    req: QuestItemRequirementDto;
    isRepeatable: boolean;
  }) => {
    const { req } = params;
    if (!req || req.quantity <= 0) return;

    const tpls = normalizeTplList(req.targetItemTpls);
    if (tpls.length === 0) return;

    const alreadyHandedOver = Math.min(req.quantity, Math.max(0, params.currentProgress));
    const remainingNeeded = Math.max(0, req.quantity - alreadyHandedOver);
    if (remainingNeeded <= 0) return;

    const tplSet = new Set(tpls);
    const isQuestItem = req.isQuestItem === true;
    let matchingOwned = 0;
    let inQuestRaidCount: number | undefined;
    let inQuestStashCount: number | undefined;

    if (isQuestItem) {
      if (loadout) {
        inQuestRaidCount = (loadout.questRaidItems ?? []).filter((item) =>
          tplSet.has(normalizeTpl(item.templateId))
        ).length;
        inQuestStashCount = (loadout.questStashItems ?? []).filter((item) =>
          tplSet.has(normalizeTpl(item.templateId))
        ).length;
        matchingOwned = inQuestRaidCount + inQuestStashCount;
      }
    } else {
      const qualifiers = buildQualifiers(req);
      for (const stack of inventoryStacks ?? []) {
        if (stack.count <= 0) continue;
        if (req.foundInRaid && stack.foundInRaid !== true) continue;
        if (stackMatchesQualifiers(tplSet, qualifiers, stack)) {
          matchingOwned += stack.count;
        }
      }
    }

    if (matchingOwned < remainingNeeded) {
      return;
    }

    const itemLabel = resolveRequirementLabel(req);
    alerts.push({
      id: `${params.questId}|${params.objectiveId}|${tpls[0]}`,
      questId: params.questId,
      questTitle: params.questTitle,
      traderId: params.traderId,
      traderName: params.traderName,
      questStatus: params.questStatus,
      objectiveId: params.objectiveId,
      objectiveText: params.objectiveText,
      itemLabel,
      templateIds: req.targetItemTpls.map((t) => t.trim()).filter(Boolean),
      foundInRaid: req.foundInRaid,
      isQuestItem,
      remainingNeeded,
      matchingOwned,
      inQuestRaidCount,
      inQuestStashCount,
      isRepeatable: params.isRepeatable,
    });
  };

  for (const quest of questIndex.allQuests) {
    const status = getQuestStatus(quest.questId, statusMaps);
    if (!isQuestActiveStatus(status)) {
      continue;
    }

    const btrFamily = questIndex.btrFamilyByQuestId.get(quest.questId);
    if (btrFamily) {
      const activeMember = resolveBtrActiveFamilyMember(btrFamily, statusMaps);
      if (activeMember && quest.questId !== activeMember) {
        continue;
      }
    }

    const questTitle = getQuestDisplayTitle(quest);
    const traderName = questIndex.traderById.get(quest.traderId)?.name ?? quest.traderId;
    const flat =
      questIndex.flattenedObjectivesByQuestId.get(quest.questId) ??
      flattenObjectives(quest.objectives);

    for (const { node: obj } of flat) {
      if (!isHandInObjectiveType(obj.questType)) continue;
      if (isObjectiveComplete(quest.questId, obj, statusMaps)) continue;
      if (!obj.requiredItems || obj.requiredItems.length === 0) continue;

      const live = statusMaps?.objectiveById.get(obj.objectiveId);
      const currentProgress = live?.progress?.current ?? live?.quantity?.current ?? 0;

      for (const req of obj.requiredItems) {
        evaluateObjectiveReq({
          questId: quest.questId,
          questTitle,
          traderId: quest.traderId,
          traderName,
          questStatus: status,
          objectiveId: obj.objectiveId,
          objectiveText: obj.conditionText?.trim() || "Hand over item",
          currentProgress,
          req,
          isRepeatable: false,
        });
      }
    }
  }

  for (const rq of options?.repeatableQuests ?? []) {
    if (!isQuestActiveStatus(rq.status)) {
      continue;
    }
    const traderName =
      rq.traderName || (questIndex.traderById.get(rq.traderId)?.name ?? rq.traderId);

    for (const obj of rq.objectives) {
      if (!isHandInObjectiveType(obj.conditionType)) continue;
      if (obj.state === ObjectiveProgressState.Complete) continue;
      if (!obj.requiredItems || obj.requiredItems.length === 0) continue;

      for (const req of obj.requiredItems) {
        evaluateObjectiveReq({
          questId: rq.questId,
          questTitle: rq.title,
          traderId: rq.traderId,
          traderName,
          questStatus: rq.status,
          objectiveId: obj.objectiveId,
          objectiveText: obj.text?.trim() || "Hand over item",
          currentProgress: Math.max(0, obj.currentCount),
          req,
          isRepeatable: true,
        });
      }
    }
  }

  alerts.sort(
    (a, b) =>
      a.traderName.localeCompare(b.traderName) ||
      a.questTitle.localeCompare(b.questTitle) ||
      a.itemLabel.localeCompare(b.itemLabel)
  );

  const byTraderId = new Map<string, number>();
  const byQuestId = new Map<string, HandInReadyAlert[]>();
  for (const alert of alerts) {
    byTraderId.set(alert.traderId, (byTraderId.get(alert.traderId) ?? 0) + 1);
    const list = byQuestId.get(alert.questId);
    if (list) {
      list.push(alert);
    } else {
      byQuestId.set(alert.questId, [alert]);
    }
  }

  return { alerts, byTraderId, byQuestId };
}

// ---------------------------------------------------------------------------
// D. Post-Raid "What Changed?" Diff Engine
// ---------------------------------------------------------------------------

export interface RecapObjectiveProgressEntry {
  current: number;
  required: number;
  complete: boolean;
}

export interface RecapItemCountEntry {
  total: number;
  fir: number;
}

export interface ProfileRecapBaseline {
  version: 1;
  profileId: string;
  indexVersion: string;
  capturedAtUtc: string;
  level: number;
  experience: number;
  questStatuses: Record<string, QuestStatus>;
  objectiveProgress: Record<string, RecapObjectiveProgressEntry>;
  itemCounts: Record<string, RecapItemCountEntry>;
  questRaidTpls: string[];
  hideoutLevels?: Record<string, number>;
  hideoutReadyKeys?: string[];
  readyCraftIds?: string[];
  unlockedAchievementIds?: string[];
}

export type PostRaidRecapEventKind =
  | "level_up"
  | "xp_gained"
  | "achievement_unlocked"
  | "quest_completed"
  | "quest_ready"
  | "quest_started"
  | "quest_unlocked"
  | "quest_failed"
  | "objective_completed"
  | "objective_progress"
  | "item_acquired"
  | "quest_raid_item"
  | "hideout_upgraded"
  | "hideout_ready"
  | "craft_ready";

export interface PostRaidRecapEvent {
  id: string;
  timestampUtc: string;
  kind: PostRaidRecapEventKind;
  questId?: string;
  achievementId?: string;
  traderId?: string;
  tpl?: string;
  title: string;
  detail?: string;
  delta?: number;
}

export interface BuildRecapBaselineInput {
  profileId: string;
  indexVersion: string;
  level: number;
  experience: number;
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps | null | undefined;
  repeatableQuests?: readonly RepeatableQuestDto[] | null;
  inventoryStacks?: readonly RequiredItemInventoryStackDto[] | null;
  loadout?: PmcLoadoutSnapshotDto | null;
  hideoutProgress?: HideoutProgressResponseDto | null;
  capturedAtUtc?: string;
  achievementsProgress?: AchievementProgressResponseDto | null;
}

/**
 * Captures a serializable snapshot of quest statuses, objective progress, FIR/total tracked
 * item counts, and in-raid quest items for post-raid change diffing.
 */
export function buildRecapBaseline(
  input: BuildRecapBaselineInput,
  achievementsProgress?: AchievementProgressResponseDto | null
): ProfileRecapBaseline {
  const questStatuses: Record<string, QuestStatus> = {};
  const objectiveProgress: Record<string, RecapObjectiveProgressEntry> = {};

  for (const quest of input.questIndex.allQuests) {
    const status = getQuestStatus(quest.questId, input.statusMaps);
    questStatuses[quest.questId] = status;

    const flat =
      input.questIndex.flattenedObjectivesByQuestId.get(quest.questId) ??
      flattenObjectives(quest.objectives);
    const trackable = getTrackableObjectives(flat);
    const completedSet = input.statusMaps?.completedConditionIdsByQuestId.get(quest.questId);

    for (const obj of trackable) {
      if (!obj.objectiveId) continue;
      const live = input.statusMaps?.objectiveById.get(obj.objectiveId);
      const complete =
        status === QuestStatus.Success ||
        live?.state === ObjectiveProgressState.Complete ||
        Boolean(obj.conditionId && completedSet?.has(obj.conditionId));
      const required = Math.max(
        1,
        live?.progress?.required ?? live?.quantity?.required ?? obj.requiredCount ?? 1
      );
      const rawCurrent = live?.progress?.current ?? live?.quantity?.current ?? 0;
      const current = complete ? required : Math.min(required, Math.max(0, rawCurrent));
      objectiveProgress[obj.objectiveId] = { current, required, complete };
    }
  }

  for (const rq of input.repeatableQuests ?? []) {
    if (!rq.questId) continue;
    questStatuses[rq.questId] = rq.status;
    for (const obj of rq.objectives) {
      if (!obj.objectiveId) continue;
      const complete =
        rq.status === QuestStatus.Success || obj.state === ObjectiveProgressState.Complete;
      const required = Math.max(1, obj.requiredCount || 1);
      const current = complete ? required : Math.min(required, Math.max(0, obj.currentCount));
      objectiveProgress[obj.objectiveId] = { current, required, complete };
    }
  }

  const itemCounts: Record<string, RecapItemCountEntry> = {};
  for (const stack of input.inventoryStacks ?? []) {
    const tpl = normalizeTpl(stack.templateId);
    if (!tpl || stack.count <= 0) continue;
    const entry = itemCounts[tpl] ?? { total: 0, fir: 0 };
    entry.total += stack.count;
    if (stack.foundInRaid) {
      entry.fir += stack.count;
    }
    itemCounts[tpl] = entry;
  }

  const questRaidTpls = (input.loadout?.questRaidItems ?? [])
    .map((item) => normalizeTpl(item.templateId))
    .filter(Boolean)
    .sort();

  let hideoutLevels: Record<string, number> | undefined;
  let hideoutReadyKeys: string[] | undefined;
  let readyCraftIds: string[] | undefined;

  if (input.hideoutProgress) {
    hideoutLevels = {};
    const readyKeys: string[] = [];
    for (const area of input.hideoutProgress.areas ?? []) {
      hideoutLevels[String(area.type)] = area.currentLevel;
      const nextStage = area.nextStage ?? area.upcomingStages?.[0] ?? null;
      if (area.canUpgradeNow && nextStage) {
        readyKeys.push(makeHideoutPinKey(area.type, nextStage.level));
      }
    }
    hideoutReadyKeys = Array.from(new Set(readyKeys)).sort();

    const crafts: string[] = [];
    const seenCrafts = new Set<string>();
    for (const craft of input.hideoutProgress.activeCrafts ?? []) {
      if (!craft.isReadyToCollect) continue;
      const recipeId = craft.recipeId?.trim();
      if (!recipeId) continue;
      const norm = recipeId.toLowerCase();
      if (seenCrafts.has(norm)) continue;
      seenCrafts.add(norm);
      crafts.push(recipeId);
    }
    readyCraftIds = crafts.sort();
  }

  const resolvedAchievementsProgress =
    achievementsProgress !== undefined ? achievementsProgress : input.achievementsProgress;
  let unlockedAchievementIds: string[] | undefined;
  if (resolvedAchievementsProgress) {
    const unlockedSet = new Set<string>();
    for (const ach of resolvedAchievementsProgress.achievements ?? []) {
      const id = ach.achievementId?.trim();
      if (ach.isUnlocked && id) {
        unlockedSet.add(id);
      }
    }
    unlockedAchievementIds = Array.from(unlockedSet).sort();
  }

  return {
    version: 1,
    profileId: input.profileId,
    indexVersion: input.indexVersion,
    capturedAtUtc: input.capturedAtUtc ?? new Date().toISOString(),
    level: Math.max(0, input.level),
    experience: Math.max(0, input.experience),
    questStatuses,
    objectiveProgress,
    itemCounts,
    questRaidTpls,
    ...(hideoutLevels !== undefined ? { hideoutLevels } : {}),
    ...(hideoutReadyKeys !== undefined ? { hideoutReadyKeys } : {}),
    ...(readyCraftIds !== undefined ? { readyCraftIds } : {}),
    ...(unlockedAchievementIds !== undefined ? { unlockedAchievementIds } : {}),
  };
}

function recapEventPriority(kind: PostRaidRecapEventKind): number {
  switch (kind) {
    case "level_up":
      return 15;
    case "achievement_unlocked":
      return 14;
    case "quest_completed":
      return 13;
    case "hideout_upgraded":
      return 12;
    case "quest_ready":
      return 11;
    case "hideout_ready":
      return 10;
    case "craft_ready":
      return 9;
    case "quest_failed":
      return 8;
    case "quest_raid_item":
      return 7;
    case "objective_completed":
      return 6;
    case "quest_started":
      return 5;
    case "quest_unlocked":
      return 4;
    case "objective_progress":
      return 3;
    case "item_acquired":
      return 2;
    case "xp_gained":
      return 1;
  }
}

interface ObjectiveMetaRef {
  questId: string;
  questTitle: string;
  traderId: string;
  objectiveText: string;
}

/**
 * Computes a prioritized, capped diff of meaningful post-raid events between two baselines.
 * Returns an empty array if `profileId` differs, and restricts quest/objective key comparisons
 * to keys already present in `prev` when `indexVersion` changes.
 */
export function diffRecapBaselines(
  prev: ProfileRecapBaseline,
  next: ProfileRecapBaseline,
  questIndex: BuiltQuestIndex,
  _statusMaps?: LiveStatusMaps | null,
  repeatableQuests?: readonly RepeatableQuestDto[] | null,
  itemLabelsByTpl?: ReadonlyMap<string, string> | null,
  hideoutProgress?: HideoutProgressResponseDto | null,
  achievementsProgress?: AchievementProgressResponseDto | null
): PostRaidRecapEvent[] {
  if (!prev.profileId || prev.profileId !== next.profileId) {
    return [];
  }

  const timestampUtc = next.capturedAtUtc || new Date().toISOString();
  const sameIndexVersion = prev.indexVersion === next.indexVersion;
  const fallbackLabels = buildItemLabelsByTpl(questIndex, { repeatableQuests, hideoutProgress });

  const questMetaById = new Map<
    string,
    { title: string; traderId: string; traderName: string; isRepeatable: boolean }
  >();
  const objectiveMetaById = new Map<string, ObjectiveMetaRef>();

  for (const quest of questIndex.allQuests) {
    const title = getQuestDisplayTitle(quest);
    const traderName = questIndex.traderById.get(quest.traderId)?.name ?? quest.traderId;
    questMetaById.set(quest.questId, {
      title,
      traderId: quest.traderId,
      traderName,
      isRepeatable: false,
    });
    const flat =
      questIndex.flattenedObjectivesByQuestId.get(quest.questId) ??
      flattenObjectives(quest.objectives);
    for (const { node } of flat) {
      if (node.objectiveId) {
        objectiveMetaById.set(node.objectiveId, {
          questId: quest.questId,
          questTitle: title,
          traderId: quest.traderId,
          objectiveText: node.conditionText?.trim() || "Objective",
        });
      }
    }
  }

  for (const rq of repeatableQuests ?? []) {
    const traderName =
      rq.traderName || (questIndex.traderById.get(rq.traderId)?.name ?? rq.traderId);
    questMetaById.set(rq.questId, {
      title: rq.title,
      traderId: rq.traderId,
      traderName,
      isRepeatable: true,
    });
    for (const obj of rq.objectives) {
      if (obj.objectiveId) {
        objectiveMetaById.set(obj.objectiveId, {
          questId: rq.questId,
          questTitle: rq.title,
          traderId: rq.traderId,
          objectiveText: obj.text?.trim() || "Objective",
        });
      }
    }
  }

  const events: PostRaidRecapEvent[] = [];

  if (next.level > prev.level) {
    events.push({
      id: `${timestampUtc}|level_up|${next.level}`,
      timestampUtc,
      kind: "level_up",
      title: `Reached Level ${next.level}`,
      detail: `PMC level ${prev.level} → ${next.level}`,
      delta: next.level - prev.level,
    });
  }

  if (next.experience > prev.experience) {
    const xpDelta = next.experience - prev.experience;
    events.push({
      id: `${timestampUtc}|xp_gained|${next.experience}`,
      timestampUtc,
      kind: "xp_gained",
      title: `+${xpDelta.toLocaleString("en-US")} XP`,
      detail: `${prev.experience.toLocaleString("en-US")} → ${next.experience.toLocaleString("en-US")} XP`,
      delta: xpDelta,
    });
  }

  const completedQuestIds = new Set<string>();

  for (const [questId, nextStatus] of Object.entries(next.questStatuses)) {
    const hasPrevKey = Object.hasOwn(prev.questStatuses, questId);
    if (!sameIndexVersion && !hasPrevKey) {
      continue;
    }

    const meta = questMetaById.get(questId);
    const prevStatus = hasPrevKey ? prev.questStatuses[questId] : QuestStatus.Locked;
    if (prevStatus === nextStatus) {
      continue;
    }

    // Avoid reporting new repeatable rotations as freshly unlocked unless already tracked or active
    if (!hasPrevKey && meta?.isRepeatable && nextStatus === QuestStatus.AvailableForStart) {
      continue;
    }

    const title = meta?.title ?? questId;
    const traderId = meta?.traderId;
    const traderPrefix = meta?.traderName ? `${meta.traderName} · ` : "";

    if (nextStatus === QuestStatus.Success) {
      completedQuestIds.add(questId);
      events.push({
        id: `${timestampUtc}|quest_completed|${questId}`,
        timestampUtc,
        kind: "quest_completed",
        questId,
        traderId,
        title,
        detail: `${traderPrefix}Completed`,
      });
    } else if (nextStatus === QuestStatus.AvailableForFinish) {
      events.push({
        id: `${timestampUtc}|quest_ready|${questId}`,
        timestampUtc,
        kind: "quest_ready",
        questId,
        traderId,
        title,
        detail: `${traderPrefix}Ready to turn in`,
      });
    } else if (isQuestFailedStatus(nextStatus) && !isQuestFailedStatus(prevStatus)) {
      events.push({
        id: `${timestampUtc}|quest_failed|${questId}`,
        timestampUtc,
        kind: "quest_failed",
        questId,
        traderId,
        title,
        detail: `${traderPrefix}Failed`,
      });
    } else if (
      nextStatus === QuestStatus.Started &&
      prevStatus !== QuestStatus.AvailableForFinish
    ) {
      events.push({
        id: `${timestampUtc}|quest_started|${questId}`,
        timestampUtc,
        kind: "quest_started",
        questId,
        traderId,
        title,
        detail: `${traderPrefix}Accepted`,
      });
    } else if (
      nextStatus === QuestStatus.AvailableForStart &&
      (prevStatus === QuestStatus.Locked || prevStatus === QuestStatus.AvailableAfter)
    ) {
      events.push({
        id: `${timestampUtc}|quest_unlocked|${questId}`,
        timestampUtc,
        kind: "quest_unlocked",
        questId,
        traderId,
        title,
        detail: `${traderPrefix}Unlocked`,
      });
    }
  }

  for (const [objectiveId, nextObj] of Object.entries(next.objectiveProgress)) {
    const hasPrevKey = Object.hasOwn(prev.objectiveProgress, objectiveId);
    if (!sameIndexVersion && !hasPrevKey) {
      continue;
    }

    const prevObj = hasPrevKey
      ? prev.objectiveProgress[objectiveId]
      : { current: 0, required: nextObj.required, complete: false };

    const meta = objectiveMetaById.get(objectiveId);
    // Avoid emitting redundant per-objective completion noise when the whole quest just completed
    if (meta && completedQuestIds.has(meta.questId)) {
      continue;
    }

    if (!prevObj.complete && nextObj.complete) {
      const delta = Math.max(0, nextObj.required - prevObj.current);
      events.push({
        id: `${timestampUtc}|objective_completed|${objectiveId}`,
        timestampUtc,
        kind: "objective_completed",
        questId: meta?.questId,
        traderId: meta?.traderId,
        title: meta?.questTitle ?? "Objective completed",
        detail: meta?.objectiveText ?? "Completed",
        delta: delta > 0 ? delta : undefined,
      });
    } else if (!nextObj.complete && nextObj.current > prevObj.current) {
      const delta = nextObj.current - prevObj.current;
      events.push({
        id: `${timestampUtc}|objective_progress|${objectiveId}`,
        timestampUtc,
        kind: "objective_progress",
        questId: meta?.questId,
        traderId: meta?.traderId,
        title: meta?.questTitle ?? "Objective progress",
        detail: `${meta?.objectiveText ?? "Progress"} (${nextObj.current}/${nextObj.required})`,
        delta,
      });
    }
  }

  for (const [rawTpl, nextCounts] of Object.entries(next.itemCounts)) {
    const tpl = normalizeTpl(rawTpl);
    const prevCounts = prev.itemCounts[tpl] ?? prev.itemCounts[rawTpl];
    const firDelta = nextCounts.fir - (prevCounts?.fir ?? 0);
    if (firDelta <= 0) {
      continue;
    }

    const label = lookupItemLabel(rawTpl, itemLabelsByTpl, fallbackLabels);
    events.push({
      id: `${timestampUtc}|item_acquired|${tpl}`,
      timestampUtc,
      kind: "item_acquired",
      tpl,
      title: label,
      detail: `+${firDelta} Found in Raid (${nextCounts.fir} FIR total)`,
      delta: firDelta,
    });
  }

  const prevQuestTplCounts = new Map<string, number>();
  for (const rawTpl of prev.questRaidTpls) {
    const tpl = normalizeTpl(rawTpl);
    if (tpl) {
      prevQuestTplCounts.set(tpl, (prevQuestTplCounts.get(tpl) ?? 0) + 1);
    }
  }
  const nextQuestTplCounts = new Map<string, number>();
  for (const rawTpl of next.questRaidTpls) {
    const tpl = normalizeTpl(rawTpl);
    if (tpl) {
      nextQuestTplCounts.set(tpl, (nextQuestTplCounts.get(tpl) ?? 0) + 1);
    }
  }
  for (const [tpl, nextCount] of nextQuestTplCounts.entries()) {
    const prevCount = prevQuestTplCounts.get(tpl) ?? 0;
    const delta = nextCount - prevCount;
    if (delta <= 0) continue;
    const label = lookupItemLabel(tpl, itemLabelsByTpl, fallbackLabels);
    events.push({
      id: `${timestampUtc}|quest_raid_item|${tpl}`,
      timestampUtc,
      kind: "quest_raid_item",
      tpl,
      title: label,
      detail: "Picked up in in-raid quest inventory",
      delta,
    });
  }

  if (prev.hideoutLevels !== undefined && next.hideoutLevels !== undefined) {
    const areaNameByType = new Map<number, string>();
    for (const area of hideoutProgress?.areas ?? []) {
      areaNameByType.set(area.type, area.name);
    }

    for (const [areaTypeKey, nextLevel] of Object.entries(next.hideoutLevels)) {
      if (!Object.hasOwn(prev.hideoutLevels, areaTypeKey)) {
        continue;
      }
      const prevLevel = prev.hideoutLevels[areaTypeKey];
      if (nextLevel > prevLevel) {
        const areaType = Number.parseInt(areaTypeKey, 10);
        const areaName =
          (Number.isFinite(areaType) ? areaNameByType.get(areaType) : undefined) ||
          `Station ${areaTypeKey}`;
        events.push({
          id: `${timestampUtc}|hideout_upgraded|${areaTypeKey}|${nextLevel}`,
          timestampUtc,
          kind: "hideout_upgraded",
          title: areaName,
          detail: `Lv.${prevLevel} → Lv.${nextLevel}`,
          delta: nextLevel - prevLevel,
        });
      }
    }

    if (prev.hideoutReadyKeys !== undefined && next.hideoutReadyKeys !== undefined) {
      const prevReadySet = new Set(prev.hideoutReadyKeys);
      for (const readyKey of next.hideoutReadyKeys) {
        if (prevReadySet.has(readyKey)) {
          continue;
        }
        const parsed = parseHideoutPinKey(readyKey);
        const areaName =
          (parsed ? areaNameByType.get(parsed.areaType) : undefined) ||
          (parsed ? `Station ${parsed.areaType}` : readyKey);
        const title = parsed ? `${areaName} Lv.${parsed.level}` : readyKey;
        events.push({
          id: `${timestampUtc}|hideout_ready|${readyKey}`,
          timestampUtc,
          kind: "hideout_ready",
          title,
          detail: "Ready to upgrade",
        });
      }
    }

    if (prev.readyCraftIds !== undefined && next.readyCraftIds !== undefined) {
      const prevCraftSet = new Set(prev.readyCraftIds.map((id) => id.trim().toLowerCase()));
      const activeCraftById = new Map<string, HideoutActiveCraftDto>();
      for (const craft of hideoutProgress?.activeCrafts ?? []) {
        const key = craft.recipeId?.trim().toLowerCase();
        if (key && !activeCraftById.has(key)) {
          activeCraftById.set(key, craft);
        }
      }

      for (const recipeId of next.readyCraftIds) {
        const normId = recipeId.trim().toLowerCase();
        if (!normId || prevCraftSet.has(normId)) {
          continue;
        }
        const craft = activeCraftById.get(normId);
        const title = craft?.productLabel?.trim() || craft?.areaName?.trim() || recipeId;
        const detail = craft?.areaName
          ? `${craft.areaName} · Ready to collect`
          : "Ready to collect";
        events.push({
          id: `${timestampUtc}|craft_ready|${recipeId}`,
          timestampUtc,
          kind: "craft_ready",
          tpl: craft?.endProductTpl ?? undefined,
          title,
          detail,
          delta: craft && craft.count > 1 ? craft.count : undefined,
        });
      }
    }
  }

  if (prev.unlockedAchievementIds !== undefined && next.unlockedAchievementIds !== undefined) {
    const prevUnlockedSet = new Set(
      prev.unlockedAchievementIds.map((id) => id.trim()).filter(Boolean)
    );
    const achievementById = new Map<string, AchievementEntryDto>();
    for (const ach of achievementsProgress?.achievements ?? []) {
      const id = ach.achievementId?.trim();
      if (id) {
        achievementById.set(id, ach);
      }
    }

    for (const rawId of next.unlockedAchievementIds) {
      const achievementId = rawId.trim();
      if (!achievementId || prevUnlockedSet.has(achievementId)) {
        continue;
      }
      const entry = achievementById.get(achievementId);
      const title = entry?.name?.trim() || achievementId;
      const detail = entry?.rarity?.trim()
        ? `Achievement Unlocked · ${entry.rarity.trim()}`
        : "Achievement Unlocked";
      events.push({
        id: `${timestampUtc}|achievement_unlocked|${achievementId}`,
        timestampUtc,
        kind: "achievement_unlocked",
        achievementId,
        title,
        detail,
      });
    }
  }

  events.sort(
    (a, b) =>
      recapEventPriority(b.kind) - recapEventPriority(a.kind) ||
      (b.delta ?? 0) - (a.delta ?? 0) ||
      a.title.localeCompare(b.title)
  );

  return events.slice(0, MAX_DIFF_BATCH_EVENTS);
}
