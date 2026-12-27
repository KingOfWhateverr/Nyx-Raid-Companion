import { formatNumber, t } from "../i18n";
import type {
  AchievementEntryDto,
  AchievementProgressResponseDto,
  CarriedLoadoutItemDto,
  CashBalancesDto,
  EquippedWeaponSnapshotDto,
  HideoutActiveCraftDto,
  HideoutProgressResponseDto,
  LoadoutItemRefDto,
  PmcLoadoutSnapshotDto,
  RepeatableTaskDto,
  RequiredItemInventoryStackDto,
  TaskBranchDto,
  TaskConditionNodeDto,
  TaskInventoryItemDto,
  TaskItemRequirementDto,
  TaskRaidConstraintsDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import { CASH_CURRENCY_TPLS, DOLLARS_TPL, EUROS_TPL, ROUBLES_TPL } from "./eftIds";
import { makeHideoutPinKey, parseHideoutPinKey } from "./hideoutIntel";
import {
  type ItemQualifierInfo,
  isHandInObjectiveType,
  stackMatchesQualifiers,
} from "./itemAllocation";
import {
  collectAllMapExfilRequirements,
  collectMapExfilRequirements,
  isBringIntoRaidObjectiveType,
  isOperationalTaskExpired,
  objectiveMatchesMap,
  type RaidPrepExfilRequirement,
  type RaidPrepOptions,
  type RaidPrepSummary,
  summarizeConstraintGroups,
} from "./raidPrep";
import {
  type BuiltTaskIndex,
  extractMapIdsFromRef,
  flattenObjectives,
  getTaskDisplayTitle,
  getTaskStatus,
  getTrackableObjectives,
  isInactiveBtrChoiceTask,
  isNonRaidMapId,
  isTaskActiveStatus,
  isTaskAvailableStatus,
  isTaskFailedStatus,
  type LiveStatusMaps,
  normalizeMapBucketId,
} from "./taskIndex";

// ---------------------------------------------------------------------------
// Shared Constants & Normalization Helpers
// ---------------------------------------------------------------------------

const TASK_ITEM_PLANT_TYPES = new Set([
  "placeitem",
  "plant",
  "leaveitematlocation",
  "leaveitematlocationcondition",
  "placebeacon",
]);

const MAX_RECAP_DIFF_EVENTS = 30;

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
  taskId: string,
  obj: Pick<TaskConditionNodeDto, "objectiveId" | "conditionId">,
  statusMaps: LiveStatusMaps | null | undefined
): boolean {
  const live = statusMaps?.objectiveById.get(obj.objectiveId);
  if (live?.state === ObjectiveProgressState.Complete) {
    return true;
  }
  const completedSet = statusMaps?.completedConditionIdsByTaskId.get(taskId);
  if (obj.conditionId && completedSet?.has(obj.conditionId)) {
    return true;
  }
  return false;
}

function isTaskIncludedForChecklist(
  task: TaskBranchDto,
  status: TaskStatus,
  includeAvailable: boolean,
  index: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  pinnedTaskIds?: ReadonlySet<string>
): boolean {
  if (isInactiveBtrChoiceTask(task, index, statusMaps, pinnedTaskIds)) {
    return false;
  }

  if (isTaskActiveStatus(status)) {
    return true;
  }
  if (includeAvailable && isTaskAvailableStatus(status)) {
    return true;
  }
  return false;
}

function resolveRequirementLabel(req: TaskItemRequirementDto): string {
  const labels = dedupePreserveCase(req.targetItemLabels ?? []);
  if (labels.length > 0) {
    return summarizeConstraintGroups(
      labels.map((l) => [l]),
      2
    );
  }
  const tpls = dedupePreserveCase(req.targetItemTpls ?? []);
  if (tpls.length > 0) {
    return summarizeConstraintGroups(
      tpls.map((t) => [t]),
      2
    );
  }
  return "(Unknown item)";
}

function buildQualifiers(req: TaskItemRequirementDto): ItemQualifierInfo {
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
 * Builds a case-normalized templateId -> display label lookup from the task index
 * and optional live loadout / hideout / repeatable task payloads.
 */
export function buildItemLabelsByTpl(
  taskIndex: BuiltTaskIndex,
  options?: {
    repeatableTasks?: readonly RepeatableTaskDto[] | null;
    loadout?: PmcLoadoutSnapshotDto | null;
    hideoutProgress?: HideoutProgressResponseDto | null;
  }
): Map<string, string> {
  const map = new Map<string, string>();

  const ingestRequiredItems = (reqs: readonly TaskItemRequirementDto[] | null | undefined) => {
    for (const req of reqs ?? []) {
      populatePairLabelMap(req.targetItemTpls, req.targetItemLabels, map);
    }
  };

  const ingestRaidConstraints = (rc: TaskRaidConstraintsDto | null | undefined) => {
    if (!rc) return;
    populatePairLabelMap(rc.weaponTpls, rc.weaponLabels, map);
    populateGroupLabelMap(rc.weaponModGroups, rc.weaponModGroupLabels, map);
    populateGroupLabelMap(rc.weaponModExclusiveGroups, rc.weaponModExclusiveGroupLabels, map);
    populateGroupLabelMap(rc.equipmentGroups, rc.equipmentGroupLabels, map);
    populateGroupLabelMap(rc.equipmentExclusiveGroups, rc.equipmentExclusiveGroupLabels, map);
  };

  for (const task of taskIndex.allTasks) {
    for (const keyReq of task.requiredKeys ?? []) {
      const keyTpl = normalizeTpl(keyReq.templateId);
      const keyLabel = keyReq.label?.trim();
      if (keyTpl && keyLabel && !map.has(keyTpl)) {
        map.set(keyTpl, keyLabel);
      }
    }
    const flat =
      taskIndex.flattenedObjectivesByTaskId.get(task.taskId) ?? flattenObjectives(task.objectives);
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

  for (const rq of options?.repeatableTasks ?? []) {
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
    for (const q of [...(loadout.taskRaidItems ?? []), ...(loadout.taskStashItems ?? [])]) {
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
  | "task_item"
  | "exfil_fee"
  | "weapon"
  | "weapon_mod"
  | "equipment"
  | "forbidden_mod"
  | "forbidden_gear";

export type LoadoutGuidanceKind =
  | "bring_ready"
  | "bring_pack_from_stash"
  | "bring_partial"
  | "bring_missing"
  | "task_item_ready"
  | "task_item_transfer_from_stash"
  | "task_item_partial"
  | "task_item_missing"
  | "exfil_fee_ready"
  | "exfil_fee_pack_from_stash"
  | "exfil_fee_missing"
  | "weapon_equipped"
  | "weapon_in_stash"
  | "weapon_missing"
  | "weapon_mod_mounted"
  | "weapon_mod_has_forbidden"
  | "weapon_mod_in_stash"
  | "weapon_mod_partial"
  | "weapon_mod_missing"
  | "forbidden_mod_remove"
  | "equipment_equipped"
  | "equipment_partial_in_stash"
  | "equipment_in_stash"
  | "equipment_partial_worn"
  | "equipment_partial_stash"
  | "equipment_missing"
  | "forbidden_gear_remove";

export interface RaidLoadoutCheckItem {
  id: string;
  kind: LoadoutCheckKind;
  status: LoadoutCheckStatus;
  taskId: string;
  taskTitle: string;
  traderName: string;
  objectiveId: string;
  objectiveText: string;
  label: string;
  detail: string;
  guidanceKind?: LoadoutGuidanceKind;
  guidanceParams?: Record<string, string | number>;
  neededCount?: number;
  packedCount?: number;
  inStashCount?: number;
  inSecuredContainerCount?: number;
  inSpecialSlotCount?: number;
  inTaskStashCount?: number;
  matchedItems?: string[];
  missingItems?: string[];
  offendingItems?: string[];
  acceptedAlternatives?: string[];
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
  missingMandatoryKeyCount: number;
  stashMandatoryKeyCount: number;
  blockedRequiredExfilCount: number;
  stashRequiredExfilCount: number;
  overallStatus: "ready" | "attention" | "missing" | "forbidden" | "unavailable";
}

interface NormalizedLoadoutObjective {
  taskId: string;
  taskTitle: string;
  traderName: string;
  taskStatus: TaskStatus;
  objectiveId: string;
  taskType: string;
  objectiveText: string;
  currentProgress: number;
  requiredItems: TaskItemRequirementDto[] | null;
  raidConstraints: TaskRaidConstraintsDto | null;
}

function collectLoadoutObjectives(
  mapId: string,
  index: BuiltTaskIndex,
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
  const pinnedTaskIds = options.pinnedTaskIds;
  const results: NormalizedLoadoutObjective[] = [];

  for (const task of index.allTasks) {
    const status = getTaskStatus(task.taskId, statusMaps);
    if (
      !isTaskIncludedForChecklist(task, status, includeAvailable, index, statusMaps, pinnedTaskIds)
    ) {
      continue;
    }
    if (pinnedOnly && !pinnedTaskIds?.has(task.taskId)) {
      continue;
    }

    const taskTitle = getTaskDisplayTitle(task);
    const traderName = index.traderById.get(task.traderId)?.name ?? task.traderId;
    const flat =
      index.flattenedObjectivesByTaskId.get(task.taskId) ?? flattenObjectives(task.objectives);

    for (const { node: obj, isLeaf } of flat) {
      if (!isAllMaps && normalizedMap && !objectiveMatchesMap(obj.map, normalizedMap)) {
        continue;
      }
      if (isObjectiveComplete(task.taskId, obj, statusMaps)) {
        continue;
      }
      if (!isLeaf && !obj.requiredItems?.length && !obj.weaponAssembly && !obj.raidConstraints) {
        continue;
      }

      const live = statusMaps?.objectiveById.get(obj.objectiveId);
      const currentProgress = live?.progress?.current ?? live?.quantity?.current ?? 0;

      results.push({
        taskId: task.taskId,
        taskTitle,
        traderName,
        taskStatus: status,
        objectiveId: obj.objectiveId,
        taskType: obj.taskType ?? "",
        objectiveText: obj.conditionText?.trim() || "Complete objective",
        currentProgress,
        requiredItems: obj.requiredItems ?? null,
        raidConstraints: obj.raidConstraints ?? null,
      });
    }
  }

  const nowSec = options.nowUnix ?? Math.floor(Date.now() / 1000);
  for (const rq of options.repeatableTasks ?? []) {
    if (isOperationalTaskExpired(rq, nowSec)) {
      continue;
    }
    const isIncludedStatus =
      isTaskActiveStatus(rq.status) || (includeAvailable && isTaskAvailableStatus(rq.status));
    if (!isIncludedStatus) {
      continue;
    }
    if (pinnedOnly && !pinnedTaskIds?.has(rq.taskId)) {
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
        taskId: rq.taskId,
        taskTitle: rq.title,
        traderName,
        taskStatus: rq.status,
        objectiveId: obj.objectiveId,
        taskType: obj.conditionType ?? "",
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
  rc: TaskRaidConstraintsDto,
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
): {
  status: LoadoutCheckStatus;
  matchedItems: string[];
  missingItems: string[];
  detail: string;
  guidanceKind: LoadoutGuidanceKind;
  guidanceParams: Record<string, string | number>;
} {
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
    const missingItems = dedupePreserveCase(bestMissing);
    return {
      status: "pack_from_stash",
      matchedItems: dedupePreserveCase(bestMatched),
      missingItems,
      detail: `Required mod(s) owned in stash (${bestMissing.join(", ")}) — attach before raid`,
      guidanceKind: "weapon_mod_in_stash",
      guidanceParams: { items: missingItems.join(", ") },
    };
  }

  if (bestMatched.length > 0 || bestScore > 0) {
    const missingItems = dedupePreserveCase(bestMissing);
    return {
      status: "partial",
      matchedItems: dedupePreserveCase(bestMatched),
      missingItems,
      detail: `Missing required mod(s): ${bestMissing.join(", ")}`,
      guidanceKind: "weapon_mod_partial",
      guidanceParams: { items: missingItems.join(", ") },
    };
  }

  return {
    status: "missing",
    matchedItems: [],
    missingItems: dedupePreserveCase(bestMissing),
    detail: "No matching weapon mod equipped or owned in stash",
    guidanceKind: "weapon_mod_missing",
    guidanceParams: {},
  };
}

function isCashCurrencyTemplate(tplLower: string): boolean {
  return tplLower === ROUBLES_TPL || tplLower === DOLLARS_TPL || tplLower === EUROS_TPL;
}

function getCashBalanceForTemplate(
  tplLower: string,
  cashBalances?: CashBalancesDto | null
): number {
  if (!cashBalances) return 0;
  if (tplLower === ROUBLES_TPL) return Math.max(0, cashBalances.rub ?? 0);
  if (tplLower === DOLLARS_TPL) return Math.max(0, cashBalances.usd ?? 0);
  if (tplLower === EUROS_TPL) return Math.max(0, cashBalances.eur ?? 0);
  return 0;
}

function getCarriedSpecialSlotCount(carried: CarriedLoadoutItemDto): number {
  const raw = (carried as { inSpecialSlotCount?: number | null }).inSpecialSlotCount ?? 0;
  if (!Number.isFinite(raw) || raw <= 0 || carried.count <= 0) {
    return 0;
  }
  return Math.min(carried.count, raw);
}

function hasActiveQualifiers(q: ItemQualifierInfo): boolean {
  return (
    (q.dogtagLevel !== null && q.dogtagLevel > 0) ||
    q.minDurability !== null ||
    q.maxDurability !== null ||
    q.isEncoded
  );
}

function qualifierSpecificity(q: ItemQualifierInfo): number {
  let score = 0;
  if (q.dogtagLevel !== null && q.dogtagLevel > 0) score++;
  if (q.minDurability !== null) score++;
  if (q.maxDurability !== null) score++;
  if (q.isEncoded) score++;
  return score;
}

function formatCarriedContainerSuffix(inSecuredContainer: number, inSpecialSlot: number): string {
  if (inSecuredContainer > 0 && inSpecialSlot > 0) {
    return ` (${inSecuredContainer} in secure container, ${inSpecialSlot} in special slot)`;
  }
  if (inSecuredContainer > 0) {
    return ` (${inSecuredContainer} in secure container)`;
  }
  if (inSpecialSlot > 0) {
    return ` (${inSpecialSlot} in special slot)`;
  }
  return "";
}

interface CarriedPoolEntry {
  tpl: string;
  label: string;
  remainingNonFir: number;
  remainingFir: number;
  remainingSecured: number;
  remainingSpecial: number;
}

interface StackPoolEntry {
  stack: RequiredItemInventoryStackDto;
  tpl: string;
  remaining: number;
  remainingCarried: number;
  idx: number;
}

interface SharedLoadoutInventoryPool {
  carriedPool: CarriedPoolEntry[];
  stackPool: StackPoolEntry[];
  hasStackCarriedCounts: boolean;
  remainingTaskRaid: TaskInventoryItemDto[];
  remainingTaskStash: TaskInventoryItemDto[];
  cashRemainingByTpl: Map<string, number>;
  carriedCashRemainingByTpl: Map<string, number>;
}

function createSharedLoadoutInventoryPool(
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  loadout: PmcLoadoutSnapshotDto,
  cashBalances?: CashBalancesDto | null
): SharedLoadoutInventoryPool {
  const carriedPool: CarriedPoolEntry[] = [];
  for (const carried of loadout.carriedItems ?? []) {
    const tpl = normalizeTpl(carried.templateId);
    const total = Math.max(0, carried.count);
    if (!tpl || total <= 0) continue;
    const fir = Math.min(total, Math.max(0, carried.firCount ?? 0));
    const nonFir = Math.max(0, total - fir);
    const secured = Math.min(total, Math.max(0, carried.inSecuredContainerCount ?? 0));
    const special = Math.min(Math.max(0, total - secured), getCarriedSpecialSlotCount(carried));
    carriedPool.push({
      tpl,
      label: carried.label,
      remainingNonFir: nonFir,
      remainingFir: fir,
      remainingSecured: secured,
      remainingSpecial: special,
    });
  }

  const stackPool: StackPoolEntry[] = [];
  const rawStacks = inventoryStacks ?? [];
  const hasStackCarriedCounts = rawStacks.some((s) => typeof s.carriedCount === "number");
  for (let i = 0; i < rawStacks.length; i++) {
    const stack = rawStacks[i];
    const tpl = normalizeTpl(stack.templateId);
    if (!tpl || stack.count <= 0) continue;
    const remainingCarried = Math.min(stack.count, Math.max(0, stack.carriedCount ?? 0));
    stackPool.push({
      stack,
      tpl,
      remaining: stack.count,
      remainingCarried,
      idx: i,
    });
  }

  const cashRemainingByTpl = new Map<string, number>();
  const carriedCashRemainingByTpl = new Map<string, number>();
  for (const cashTpl of CASH_CURRENCY_TPLS) {
    let stackTotal = 0;
    let stackCarriedTotal = 0;
    for (const entry of stackPool) {
      if (entry.tpl === cashTpl) {
        stackTotal += entry.remaining;
        stackCarriedTotal += entry.remainingCarried;
      }
    }
    let carriedTotal = 0;
    for (const entry of carriedPool) {
      if (entry.tpl === cashTpl) carriedTotal += entry.remainingNonFir + entry.remainingFir;
    }
    const cashTotal = Math.max(
      stackTotal,
      carriedTotal,
      getCashBalanceForTemplate(cashTpl, cashBalances)
    );
    const extraCash = Math.max(0, cashTotal - stackTotal);
    if (extraCash > 0) {
      cashRemainingByTpl.set(cashTpl, extraCash);
    }
    const extraCarriedCash = Math.min(extraCash, Math.max(0, carriedTotal - stackCarriedTotal));
    if (extraCarriedCash > 0) {
      carriedCashRemainingByTpl.set(cashTpl, extraCarriedCash);
    }
  }

  return {
    carriedPool,
    stackPool,
    hasStackCarriedCounts,
    remainingTaskRaid: [...(loadout.taskRaidItems ?? [])],
    remainingTaskStash: [...(loadout.taskStashItems ?? [])],
    cashRemainingByTpl,
    carriedCashRemainingByTpl,
  };
}

/**
 * Claims required items from a mutable shared PMC/stash inventory pool so multiple
 * bring-into-raid checks cannot double-count the same physical stack.
 * Prefers non-FIR stacks when FIR is not required (preserving FIR items for stricter
 * checks), consumes carried units before stash units, and attributes secure-container
 * and special-slot counts proportionally to the claimed carried units.
 */
function claimFromSharedInventoryPool(
  pool: SharedLoadoutInventoryPool,
  tplSet: Set<string>,
  qualifiers: ItemQualifierInfo,
  requiresFir: boolean,
  needed: number
): {
  packedOnPmc: number;
  inStashCount: number;
  totalOwned: number;
  inSecuredContainer: number;
  inSpecialSlot: number;
} {
  const qualifiersActive = hasActiveQualifiers(qualifiers);
  const matchingStacks = pool.stackPool.filter(
    (entry) =>
      entry.remaining > 0 &&
      stackMatchesQualifiers(tplSet, qualifiers, entry.stack) &&
      (!requiresFir || entry.stack.foundInRaid === true)
  );
  matchingStacks.sort((a, b) => {
    if (!requiresFir && a.stack.foundInRaid !== b.stack.foundInRaid) {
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

  let extraCashAvailable = 0;
  let extraCarriedCashAvailable = 0;
  if (!requiresFir && !qualifiersActive) {
    for (const tpl of tplSet) {
      extraCashAvailable += pool.cashRemainingByTpl.get(tpl) ?? 0;
      extraCarriedCashAvailable += pool.carriedCashRemainingByTpl.get(tpl) ?? 0;
    }
  }

  const totalFromStacks =
    matchingStacks.reduce((sum, entry) => sum + entry.remaining, 0) + extraCashAvailable;

  // Measure matching carried units (strictly from stack-qualified carriedCount when provided by server snapshots,
  // preserving legacy fallback for mock fixtures that omit carriedCount on stacks).
  const matchingCarried = pool.carriedPool.filter((entry) => {
    if (!tplSet.has(entry.tpl)) return false;
    const avail = requiresFir ? entry.remainingFir : entry.remainingNonFir + entry.remainingFir;
    return avail > 0;
  });

  const rawCarriedAvailable = matchingCarried.reduce(
    (sum, entry) =>
      sum + (requiresFir ? entry.remainingFir : entry.remainingNonFir + entry.remainingFir),
    0
  );
  const effectiveCarriedAvailable = pool.hasStackCarriedCounts
    ? matchingStacks.reduce((sum, entry) => sum + entry.remainingCarried, 0) +
      extraCarriedCashAvailable
    : qualifiersActive
      ? Math.min(rawCarriedAvailable, totalFromStacks)
      : rawCarriedAvailable;

  const totalOwned = Math.max(totalFromStacks, effectiveCarriedAvailable);
  const packedToClaim = Math.min(needed, effectiveCarriedAvailable);

  let remainingCarriedClaim = packedToClaim;
  let claimedSecured = 0;
  let claimedSpecial = 0;

  for (const entry of matchingCarried) {
    if (remainingCarriedClaim <= 0) break;
    let entryTaken = 0;
    if (requiresFir) {
      const takeFir = Math.min(remainingCarriedClaim, entry.remainingFir);
      entry.remainingFir -= takeFir;
      entryTaken = takeFir;
    } else {
      const takeNonFir = Math.min(remainingCarriedClaim, entry.remainingNonFir);
      entry.remainingNonFir -= takeNonFir;
      const takeFir = Math.min(remainingCarriedClaim - takeNonFir, entry.remainingFir);
      entry.remainingFir -= takeFir;
      entryTaken = takeNonFir + takeFir;
    }

    if (entryTaken > 0) {
      remainingCarriedClaim -= entryTaken;
      const fromSecured = Math.min(entryTaken, entry.remainingSecured);
      entry.remainingSecured -= fromSecured;
      claimedSecured += fromSecured;
      const fromSpecial = Math.min(entryTaken - fromSecured, entry.remainingSpecial);
      entry.remainingSpecial -= fromSpecial;
      claimedSpecial += fromSpecial;
    }
  }

  // Also count any additional available carried units beyond `needed` for display accuracy when 1 objective needs < carried
  const packedOnPmc = effectiveCarriedAvailable;
  let extraSecured = 0;
  let extraSpecial = 0;
  if (packedOnPmc > packedToClaim) {
    let extraWindow = packedOnPmc - packedToClaim;
    for (const entry of matchingCarried) {
      if (extraWindow <= 0) break;
      const avail = requiresFir ? entry.remainingFir : entry.remainingNonFir + entry.remainingFir;
      const consider = Math.min(extraWindow, avail);
      const sec = Math.min(consider, entry.remainingSecured);
      const spec = Math.min(consider - sec, entry.remainingSpecial);
      extraSecured += sec;
      extraSpecial += spec;
      extraWindow -= consider;
    }
  }

  // Claim up to `needed` total units from stackPool (+ cash supplement) so subsequent objectives share remaining inventory
  if (pool.hasStackCarriedCounts) {
    let carriedStackToClaim = packedToClaim;
    for (const entry of matchingStacks) {
      if (carriedStackToClaim <= 0) break;
      const takeCarried = Math.min(carriedStackToClaim, entry.remainingCarried, entry.remaining);
      if (takeCarried <= 0) continue;
      entry.remainingCarried -= takeCarried;
      entry.remaining -= takeCarried;
      carriedStackToClaim -= takeCarried;
    }
    if (carriedStackToClaim > 0 && !requiresFir && !qualifiersActive) {
      for (const tpl of tplSet) {
        if (carriedStackToClaim <= 0) break;
        const carriedCashRem = pool.carriedCashRemainingByTpl.get(tpl) ?? 0;
        if (carriedCashRem <= 0) continue;
        const take = Math.min(carriedStackToClaim, carriedCashRem);
        pool.carriedCashRemainingByTpl.set(tpl, carriedCashRem - take);
        const cashRem = pool.cashRemainingByTpl.get(tpl) ?? 0;
        pool.cashRemainingByTpl.set(tpl, Math.max(0, cashRem - take));
        carriedStackToClaim -= take;
      }
    }

    let stashUnitsToClaim = Math.max(0, Math.min(needed, totalFromStacks) - packedToClaim);
    for (const entry of matchingStacks) {
      if (stashUnitsToClaim <= 0) break;
      const stashAvail = Math.max(0, entry.remaining - entry.remainingCarried);
      if (stashAvail <= 0) continue;
      const take = Math.min(stashUnitsToClaim, stashAvail);
      entry.remaining -= take;
      stashUnitsToClaim -= take;
    }
    if (stashUnitsToClaim > 0 && !requiresFir && !qualifiersActive) {
      for (const tpl of tplSet) {
        if (stashUnitsToClaim <= 0) break;
        const cashRem = pool.cashRemainingByTpl.get(tpl) ?? 0;
        const carriedCashRem = pool.carriedCashRemainingByTpl.get(tpl) ?? 0;
        const stashCashRem = Math.max(0, cashRem - carriedCashRem);
        if (stashCashRem <= 0) continue;
        const take = Math.min(stashUnitsToClaim, stashCashRem);
        pool.cashRemainingByTpl.set(tpl, cashRem - take);
        stashUnitsToClaim -= take;
      }
    }
    if (stashUnitsToClaim > 0) {
      for (const entry of matchingStacks) {
        if (stashUnitsToClaim <= 0) break;
        const take = Math.min(stashUnitsToClaim, entry.remaining);
        entry.remaining -= take;
        entry.remainingCarried = Math.min(entry.remainingCarried, entry.remaining);
        stashUnitsToClaim -= take;
      }
    }
  } else {
    let stackUnitsToClaim = Math.min(needed, totalFromStacks);
    for (const entry of matchingStacks) {
      if (stackUnitsToClaim <= 0) break;
      const take = Math.min(stackUnitsToClaim, entry.remaining);
      entry.remaining -= take;
      stackUnitsToClaim -= take;
    }
    if (stackUnitsToClaim > 0 && !requiresFir && !qualifiersActive) {
      for (const tpl of tplSet) {
        if (stackUnitsToClaim <= 0) break;
        const cashRem = pool.cashRemainingByTpl.get(tpl) ?? 0;
        if (cashRem <= 0) continue;
        const take = Math.min(stackUnitsToClaim, cashRem);
        pool.cashRemainingByTpl.set(tpl, cashRem - take);
        stackUnitsToClaim -= take;
      }
    }
  }

  const inStashCount = Math.max(0, totalOwned - packedOnPmc);
  return {
    packedOnPmc,
    inStashCount,
    totalOwned,
    inSecuredContainer: claimedSecured + extraSecured,
    inSpecialSlot: claimedSpecial + extraSpecial,
  };
}

function evaluateExfilFeeCheck(
  exfil: RaidPrepExfilRequirement,
  index: BuiltTaskIndex,
  pool: SharedLoadoutInventoryPool
): RaidLoadoutCheckItem | null {
  const normTpl = normalizeTpl(exfil.requiredItemTpl);
  const needed = Math.max(0, exfil.requiredItemCount ?? 0);
  if (!normTpl || needed <= 0) {
    return null;
  }
  const passageLower = exfil.passageRequirement.trim().toLowerCase();
  if (
    !exfil.isPaidVex &&
    passageLower !== "transferitem" &&
    passageLower !== "secrettransferitem"
  ) {
    return null;
  }

  const isActualCurrencyFee = exfil.isPaidVex && isCashCurrencyTemplate(normTpl);
  const tplSet = new Set([normTpl]);
  const emptyQualifiers: ItemQualifierInfo = {
    dogtagLevel: null,
    minDurability: null,
    maxDurability: null,
    isEncoded: false,
  };
  const { packedOnPmc, inStashCount, totalOwned, inSecuredContainer, inSpecialSlot } =
    claimFromSharedInventoryPool(pool, tplSet, emptyQualifiers, false, needed);

  const itemLabel = exfil.requiredItemLabel?.trim() || exfil.requiredItemTpl || normTpl;
  const containerSuffix = formatCarriedContainerSuffix(inSecuredContainer, inSpecialSlot);

  let status: LoadoutCheckStatus;
  let detail: string;
  let guidanceKind: LoadoutGuidanceKind;
  let guidanceParams: Record<string, string | number>;
  if (packedOnPmc >= needed) {
    status = "ready";
    detail = `${packedOnPmc}/${needed} carried on PMC${containerSuffix} for ${exfil.displayName}`;
    guidanceKind = "exfil_fee_ready";
    guidanceParams = {
      packed: packedOnPmc,
      needed,
      secured: inSecuredContainer,
      special: inSpecialSlot,
      exfil: exfil.displayName,
    };
  } else if (totalOwned >= needed) {
    status = "pack_from_stash";
    detail = `${packedOnPmc}/${needed} carried · ${inStashCount} in stash — pack for ${exfil.displayName}`;
    guidanceKind = "exfil_fee_pack_from_stash";
    guidanceParams = {
      packed: packedOnPmc,
      needed,
      stash: inStashCount,
      exfil: exfil.displayName,
    };
  } else {
    status = "missing";
    detail = `${totalOwned}/${needed} owned — bring ${itemLabel} for ${exfil.displayName}`;
    guidanceKind = "exfil_fee_missing";
    guidanceParams = {
      owned: totalOwned,
      needed,
      item: itemLabel,
      exfil: exfil.displayName,
    };
  }

  const primaryTaskId = exfil.taskIds[0] ?? "";
  const primaryTask = primaryTaskId ? index.taskById.get(primaryTaskId) : undefined;
  const traderName = primaryTask
    ? (index.traderById.get(primaryTask.traderId)?.name ?? primaryTask.traderId)
    : "Exfil";
  const checkKind: LoadoutCheckKind = isActualCurrencyFee ? "exfil_fee" : "bring_item";

  return {
    id: `${checkKind}|${exfil.key}`,
    kind: checkKind,
    status,
    taskId: primaryTaskId,
    taskTitle: exfil.taskTitles.length > 0 ? exfil.taskTitles.join(" · ") : exfil.displayName,
    traderName,
    objectiveId: exfil.key,
    objectiveText: exfil.objectiveSummaries[0] || exfil.displayName,
    label: `${exfil.displayName} · ${itemLabel}`,
    detail,
    guidanceKind,
    guidanceParams,
    neededCount: needed,
    packedCount: packedOnPmc,
    inStashCount,
    inSecuredContainerCount: inSecuredContainer,
    ...(inSpecialSlot > 0 ? { inSpecialSlotCount: inSpecialSlot } : {}),
    matchedItems: packedOnPmc > 0 ? [itemLabel] : undefined,
    missingItems: packedOnPmc >= needed ? [] : [itemLabel],
    exfilName: exfil.exitName,
    exfilDisplayName: exfil.displayName,
    requiredItemTpl: exfil.requiredItemTpl ?? undefined,
  };
}

function evaluateBringItemCheck(
  obj: NormalizedLoadoutObjective,
  req: TaskItemRequirementDto,
  needed: number,
  pool: SharedLoadoutInventoryPool
): RaidLoadoutCheckItem | null {
  const tpls = normalizeTplList(req.targetItemTpls);
  if (tpls.length === 0) {
    return null;
  }

  const tplSet = new Set(tpls);
  const label = resolveRequirementLabel(req);
  const rawAlternatives = dedupePreserveCase(
    req.targetItemLabels && req.targetItemLabels.length > 0 ? req.targetItemLabels : tpls
  );
  const bringAlternatives = rawAlternatives.length > 2 ? rawAlternatives : undefined;

  const primaryKey = tpls[0] ?? label.toLowerCase();

  if (req.isTaskItem === true) {
    const matchedRaid: TaskInventoryItemDto[] = [];
    for (const item of pool.remainingTaskRaid) {
      if (tplSet.has(normalizeTpl(item.templateId))) {
        matchedRaid.push(item);
      }
    }
    const matchedStash: TaskInventoryItemDto[] = [];
    for (const item of pool.remainingTaskStash) {
      if (tplSet.has(normalizeTpl(item.templateId))) {
        matchedStash.push(item);
      }
    }

    const packedOnPmc = matchedRaid.length;
    const inTaskStash = matchedStash.length;
    const totalTaskItems = packedOnPmc + inTaskStash;

    // Consume up to `needed` from shared taskRaidItems first, then taskStashItems
    const toClaimRaid = Math.min(needed, packedOnPmc);
    if (toClaimRaid > 0) {
      const claimedRaidIds = new Set(matchedRaid.slice(0, toClaimRaid));
      pool.remainingTaskRaid = pool.remainingTaskRaid.filter((item) => !claimedRaidIds.has(item));
    }
    const toClaimStash = Math.min(Math.max(0, needed - toClaimRaid), inTaskStash);
    if (toClaimStash > 0) {
      const claimedStashIds = new Set(matchedStash.slice(0, toClaimStash));
      pool.remainingTaskStash = pool.remainingTaskStash.filter(
        (item) => !claimedStashIds.has(item)
      );
    }

    let status: LoadoutCheckStatus;
    let detail: string;
    let guidanceKind: LoadoutGuidanceKind;
    let guidanceParams: Record<string, string | number>;
    if (packedOnPmc >= needed) {
      status = "ready";
      detail = `${packedOnPmc}/${needed} in task raid inventory`;
      guidanceKind = "task_item_ready";
      guidanceParams = { packed: packedOnPmc, needed };
    } else if (totalTaskItems >= needed) {
      status = "pack_from_stash";
      detail = `${packedOnPmc}/${needed} on PMC · ${inTaskStash} in Task Stash — transfer before raid`;
      guidanceKind = "task_item_transfer_from_stash";
      guidanceParams = { packed: packedOnPmc, needed, taskStash: inTaskStash };
    } else if (totalTaskItems > 0) {
      status = "partial";
      detail = `${packedOnPmc}/${needed} on PMC · ${inTaskStash} in Task Stash`;
      guidanceKind = "task_item_partial";
      guidanceParams = { packed: packedOnPmc, needed, taskStash: inTaskStash };
    } else {
      status = "missing";
      detail = `0/${needed} in task inventory`;
      guidanceKind = "task_item_missing";
      guidanceParams = { needed };
    }

    return {
      id: `${obj.taskId}|${obj.objectiveId}|task_item|${primaryKey}`,
      kind: "task_item",
      status,
      taskId: obj.taskId,
      taskTitle: obj.taskTitle,
      traderName: obj.traderName,
      objectiveId: obj.objectiveId,
      objectiveText: obj.objectiveText,
      label,
      detail,
      guidanceKind,
      guidanceParams,
      neededCount: needed,
      packedCount: packedOnPmc,
      inTaskStashCount: inTaskStash,
      matchedItems:
        matchedRaid.length > 0 ? dedupePreserveCase(matchedRaid.map((i) => i.label)) : undefined,
      missingItems: packedOnPmc >= needed ? [] : [label],
    };
  }

  const qualifiers = buildQualifiers(req);
  const { packedOnPmc, inStashCount, totalOwned, inSecuredContainer, inSpecialSlot } =
    claimFromSharedInventoryPool(pool, tplSet, qualifiers, req.foundInRaid === true, needed);
  const containerSuffix = formatCarriedContainerSuffix(inSecuredContainer, inSpecialSlot);

  let status: LoadoutCheckStatus;
  let detail: string;
  let guidanceKind: LoadoutGuidanceKind;
  let guidanceParams: Record<string, string | number>;
  if (packedOnPmc >= needed) {
    status = "ready";
    detail = `${packedOnPmc}/${needed} packed on PMC${containerSuffix}`;
    guidanceKind = "bring_ready";
    guidanceParams = {
      packed: packedOnPmc,
      needed,
      secured: inSecuredContainer,
      special: inSpecialSlot,
    };
  } else if (totalOwned >= needed) {
    status = "pack_from_stash";
    detail = `${packedOnPmc}/${needed} packed · ${inStashCount} in stash — pack before raid`;
    guidanceKind = "bring_pack_from_stash";
    guidanceParams = { packed: packedOnPmc, needed, stash: inStashCount };
  } else if (totalOwned > 0) {
    status = "partial";
    detail = `${totalOwned}/${needed} owned (${packedOnPmc} packed, ${inStashCount} in stash)`;
    guidanceKind = "bring_partial";
    guidanceParams = { owned: totalOwned, needed, packed: packedOnPmc, stash: inStashCount };
  } else {
    status = "missing";
    detail = `0/${needed} owned`;
    guidanceKind = "bring_missing";
    guidanceParams = { needed };
  }

  return {
    id: `${obj.taskId}|${obj.objectiveId}|bring|${primaryKey}`,
    kind: "bring_item",
    status,
    taskId: obj.taskId,
    taskTitle: obj.taskTitle,
    traderName: obj.traderName,
    objectiveId: obj.objectiveId,
    objectiveText: obj.objectiveText,
    label,
    detail,
    guidanceKind,
    guidanceParams,
    neededCount: needed,
    packedCount: packedOnPmc,
    inStashCount,
    inSecuredContainerCount: inSecuredContainer,
    ...(inSpecialSlot > 0 ? { inSpecialSlotCount: inSpecialSlot } : {}),
    matchedItems: packedOnPmc > 0 ? [label] : undefined,
    missingItems: packedOnPmc >= needed ? [] : [label],
    acceptedAlternatives: bringAlternatives,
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
      id: `${obj.taskId}|${obj.objectiveId}|forbidden_mod`,
      kind: "forbidden_mod",
      status: "forbidden_equipped",
      taskId: obj.taskId,
      taskTitle: obj.taskTitle,
      traderName: obj.traderName,
      objectiveId: obj.objectiveId,
      objectiveText: obj.objectiveText,
      label: `Forbidden mod: ${uniqueOffending.join(", ")}`,
      detail: `Remove forbidden mod(s) from equipped weapon: ${uniqueOffending.join(", ")}`,
      guidanceKind: "forbidden_mod_remove",
      guidanceParams: { items: uniqueOffending.join(", ") },
      offendingItems: uniqueOffending,
    });
  }

  if (hasModReq) {
    const cleanMatch = weaponAnalysis.find(
      (entry) => entry.matchedMods !== null && entry.violations.length === 0
    );
    if (cleanMatch?.matchedMods) {
      checks.push({
        id: `${obj.taskId}|${obj.objectiveId}|weapon_mod`,
        kind: "weapon_mod",
        status: "ready",
        taskId: obj.taskId,
        taskTitle: obj.taskTitle,
        traderName: obj.traderName,
        objectiveId: obj.objectiveId,
        objectiveText: obj.objectiveText,
        label: modLabel,
        detail: `Mounted on ${cleanMatch.weapon.label}: ${cleanMatch.matchedMods.join(" + ")}`,
        guidanceKind: "weapon_mod_mounted",
        guidanceParams: {
          weapon: cleanMatch.weapon.label,
          mods: cleanMatch.matchedMods.join(" + "),
        },
        matchedItems: cleanMatch.matchedMods,
      });
    } else {
      const violatedMatch = weaponAnalysis.find((entry) => entry.matchedMods !== null);
      if (violatedMatch?.matchedMods) {
        checks.push({
          id: `${obj.taskId}|${obj.objectiveId}|weapon_mod`,
          kind: "weapon_mod",
          status: "partial",
          taskId: obj.taskId,
          taskTitle: obj.taskTitle,
          traderName: obj.traderName,
          objectiveId: obj.objectiveId,
          objectiveText: obj.objectiveText,
          label: modLabel,
          detail: `Required mod(s) mounted on ${violatedMatch.weapon.label}, but weapon has forbidden mod(s)`,
          guidanceKind: "weapon_mod_has_forbidden",
          guidanceParams: { weapon: violatedMatch.weapon.label },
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
          id: `${obj.taskId}|${obj.objectiveId}|weapon_mod`,
          kind: "weapon_mod",
          status: modEval.status,
          taskId: obj.taskId,
          taskTitle: obj.taskTitle,
          traderName: obj.traderName,
          objectiveId: obj.objectiveId,
          objectiveText: obj.objectiveText,
          label: modLabel,
          detail: modEval.detail,
          guidanceKind: modEval.guidanceKind,
          guidanceParams: modEval.guidanceParams,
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
  rc: TaskRaidConstraintsDto,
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
  const weaponDisplayList = dedupePreserveCase(
    rc.weaponLabels && rc.weaponLabels.length > 0 ? rc.weaponLabels : (rc.weaponTpls ?? weaponTpls)
  );
  const weaponLabel =
    (weaponDisplayList.length >= 2 && rc.weaponCategoryLabel?.trim()) ||
    summarizeConstraintGroups(
      weaponDisplayList.map((w) => [w]),
      2
    );
  const weaponAlternatives = weaponDisplayList.length > 1 ? weaponDisplayList : undefined;

  if (matchingWeapons.length === 0) {
    const weaponInStash = weaponTpls.some((tpl) => (ownedCountByTpl.get(tpl) ?? 0) > 0);
    checks.push({
      id: `${obj.taskId}|${obj.objectiveId}|weapon`,
      kind: "weapon",
      status: weaponInStash ? "pack_from_stash" : "missing",
      taskId: obj.taskId,
      taskTitle: obj.taskTitle,
      traderName: obj.traderName,
      objectiveId: obj.objectiveId,
      objectiveText: obj.objectiveText,
      label: weaponLabel,
      detail: weaponInStash
        ? "Required weapon in stash — equip before raid"
        : "No matching weapon equipped or in stash",
      guidanceKind: weaponInStash ? "weapon_in_stash" : "weapon_missing",
      guidanceParams: { item: weaponLabel },
      missingItems: [weaponLabel],
      acceptedAlternatives: weaponAlternatives,
    });

    if (hasModReq) {
      const modEval = evaluateModGroupsAgainstStashAndWeapons(
        modGroups,
        [],
        ownedCountByTpl,
        labelResolver
      );
      checks.push({
        id: `${obj.taskId}|${obj.objectiveId}|weapon_mod`,
        kind: "weapon_mod",
        status: modEval.status,
        taskId: obj.taskId,
        taskTitle: obj.taskTitle,
        traderName: obj.traderName,
        objectiveId: obj.objectiveId,
        objectiveText: obj.objectiveText,
        label: modLabel,
        detail: modEval.detail,
        guidanceKind: modEval.guidanceKind,
        guidanceParams: modEval.guidanceParams,
        matchedItems: modEval.matchedItems.length > 0 ? modEval.matchedItems : undefined,
        missingItems: modEval.missingItems.length > 0 ? modEval.missingItems : undefined,
      });
    }

    return checks;
  }

  const matchedWeaponNames = dedupePreserveCase(matchingWeapons.map((w) => w.label));
  checks.push({
    id: `${obj.taskId}|${obj.objectiveId}|weapon`,
    kind: "weapon",
    status: "ready",
    taskId: obj.taskId,
    taskTitle: obj.taskTitle,
    traderName: obj.traderName,
    objectiveId: obj.objectiveId,
    objectiveText: obj.objectiveText,
    label: weaponLabel,
    detail: `Equipped: ${matchedWeaponNames.join(", ")}`,
    guidanceKind: "weapon_equipped",
    guidanceParams: { items: matchedWeaponNames.join(", ") },
    matchedItems: matchedWeaponNames,
    acceptedAlternatives: weaponAlternatives,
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
  rc: TaskRaidConstraintsDto,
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
        id: `${obj.taskId}|${obj.objectiveId}|equipment`,
        kind: "equipment",
        status: "ready",
        taskId: obj.taskId,
        taskTitle: obj.taskTitle,
        traderName: obj.traderName,
        objectiveId: obj.objectiveId,
        objectiveText: obj.objectiveText,
        label: eqSummaryLabel,
        detail: `Equipped: ${satisfiedWorn.join(" + ")}`,
        guidanceKind: "equipment_equipped",
        guidanceParams: { items: satisfiedWorn.join(" + ") },
        matchedItems: satisfiedWorn,
        missingItems: [],
      });
    } else if (bestOption) {
      let status: LoadoutCheckStatus;
      let detail: string;
      let guidanceKind: LoadoutGuidanceKind;
      let guidanceParams: Record<string, string | number>;
      if (bestOption.allMissingOwned) {
        status = "pack_from_stash";
        if (bestOption.worn.length > 0) {
          detail = `Wearing ${bestOption.worn.join(" + ")}; equip ${bestOption.missingLabels.join(" + ")} from stash`;
          guidanceKind = "equipment_partial_in_stash";
          guidanceParams = {
            worn: bestOption.worn.join(" + "),
            missing: bestOption.missingLabels.join(" + "),
          };
        } else {
          detail = `Owned in stash — equip ${bestOption.missingLabels.join(" + ")}`;
          guidanceKind = "equipment_in_stash";
          guidanceParams = { missing: bestOption.missingLabels.join(" + ") };
        }
      } else if (bestOption.worn.length > 0 || bestOption.ownedMissingCount > 0) {
        status = "partial";
        if (bestOption.worn.length > 0) {
          detail = `Wearing ${bestOption.worn.join(" + ")}; missing ${bestOption.missingLabels.join(", ")}`;
          guidanceKind = "equipment_partial_worn";
          guidanceParams = {
            worn: bestOption.worn.join(" + "),
            missing: bestOption.missingLabels.join(", "),
          };
        } else {
          detail = `Partially owned in stash; missing ${bestOption.missingLabels.join(", ")}`;
          guidanceKind = "equipment_partial_stash";
          guidanceParams = { missing: bestOption.missingLabels.join(", ") };
        }
      } else {
        status = "missing";
        detail = `Missing required gear: ${bestOption.missingLabels.join(", ")}`;
        guidanceKind = "equipment_missing";
        guidanceParams = { missing: bestOption.missingLabels.join(", ") };
      }

      checks.push({
        id: `${obj.taskId}|${obj.objectiveId}|equipment`,
        kind: "equipment",
        status,
        taskId: obj.taskId,
        taskTitle: obj.taskTitle,
        traderName: obj.traderName,
        objectiveId: obj.objectiveId,
        objectiveText: obj.objectiveText,
        label: eqSummaryLabel,
        detail,
        guidanceKind,
        guidanceParams,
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
        id: `${obj.taskId}|${obj.objectiveId}|forbidden_gear`,
        kind: "forbidden_gear",
        status: "forbidden_equipped",
        taskId: obj.taskId,
        taskTitle: obj.taskTitle,
        traderName: obj.traderName,
        objectiveId: obj.objectiveId,
        objectiveText: obj.objectiveText,
        label: `Forbidden gear: ${uniqueOffendingGear.join(", ")}`,
        detail: `Remove forbidden equipped item(s): ${uniqueOffendingGear.join(", ")}`,
        guidanceKind: "forbidden_gear_remove",
        guidanceParams: { items: uniqueOffendingGear.join(", ") },
        offendingItems: uniqueOffendingGear,
      });
    }
  }

  return checks;
}

/**
 * Evaluates the live PMC loadout snapshot against incomplete task objectives on `mapId`
 * (or `"all"` maps) for bring/plant items, task items, weapons, weapon mods, and gear constraints.
 */
export function evaluateRaidLoadout(
  mapId: string,
  index: BuiltTaskIndex,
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
      missingMandatoryKeyCount: 0,
      stashMandatoryKeyCount: 0,
      blockedRequiredExfilCount: 0,
      stashRequiredExfilCount: 0,
      overallStatus: "unavailable",
    };
  }

  const objectives = collectLoadoutObjectives(mapId, index, statusMaps, options);
  const ownedCountByTpl = buildOwnedCountByTpl(inventoryStacks, loadout);
  const sharedPool = createSharedLoadoutInventoryPool(
    inventoryStacks,
    loadout,
    options.cashBalances
  );
  const checks: RaidLoadoutCheckItem[] = [];

  // Allocate carried/stash items across all bring/plant objectives using consistent priority
  // (active before available, FIR before non-FIR, stricter qualifiers first) while preserving display order.
  interface PendingBringSlot {
    obj: NormalizedLoadoutObjective;
    req: TaskItemRequirementDto;
    needed: number;
    checksSlotIndex: number;
    priorityTuple: [number, number, number, number, number];
  }

  const pendingSlots: PendingBringSlot[] = [];
  const bringByTarget = new Map<string, PendingBringSlot>();
  const placeholderChecks: Array<RaidLoadoutCheckItem | null> = [];
  let jobOrder = 0;

  for (const obj of objectives) {
    if (obj.requiredItems && obj.requiredItems.length > 0) {
      for (const req of obj.requiredItems) {
        if (!isBringIntoRaidObjectiveType(obj.taskType, req.foundInRaid)) {
          continue;
        }
        const needed = Math.max(1, req.quantity || 1) - Math.max(0, obj.currentProgress);
        if (needed <= 0) continue;
        const q = buildQualifiers(req);
        const tpls = normalizeTplList(req.targetItemTpls);
        // Only pool requirements that can consume the same inventory stacks.
        const key = req.isTaskItem
          ? null
          : JSON.stringify([obj.taskId, tpls.sort(), req.foundInRaid === true, q]);
        const existing = key && bringByTarget.get(key);
        if (existing) {
          existing.needed += needed;
          continue;
        }
        const slot: PendingBringSlot = {
          obj,
          req,
          needed,
          checksSlotIndex: placeholderChecks.length,
          priorityTuple: [
            isTaskActiveStatus(obj.taskStatus) ? 0 : 1,
            req.foundInRaid ? 0 : 1,
            -qualifierSpecificity(q),
            tpls.length,
            jobOrder++,
          ],
        };
        if (key) bringByTarget.set(key, slot);
        pendingSlots.push(slot);
        placeholderChecks.push(null);
      }
    }

    if (obj.raidConstraints) {
      const labelResolver = buildConstraintLabelResolver(obj.raidConstraints, loadout);
      for (const c of evaluateObjectiveWeaponConstraints(
        obj,
        obj.raidConstraints,
        loadout,
        ownedCountByTpl,
        labelResolver
      )) {
        placeholderChecks.push(c);
      }
      for (const c of evaluateObjectiveEquipmentConstraints(
        obj,
        obj.raidConstraints,
        loadout,
        ownedCountByTpl,
        labelResolver
      )) {
        placeholderChecks.push(c);
      }
    }
  }

  pendingSlots.sort((a, b) => {
    for (let i = 0; i < a.priorityTuple.length; i++) {
      if (a.priorityTuple[i] !== b.priorityTuple[i]) {
        return a.priorityTuple[i] - b.priorityTuple[i];
      }
    }
    return 0;
  });

  for (const slot of pendingSlots) {
    placeholderChecks[slot.checksSlotIndex] = evaluateBringItemCheck(
      slot.obj,
      slot.req,
      slot.needed,
      sharedPool
    );
  }

  for (const item of placeholderChecks) {
    if (item) {
      checks.push(item);
    }
  }

  const exfilReqs: RaidPrepExfilRequirement[] = options.exfilRequirements
    ? [...options.exfilRequirements]
    : options.plan?.exfilRequirements
      ? [...options.plan.exfilRequirements]
      : mapId.trim().toLowerCase() === "all"
        ? collectAllMapExfilRequirements(index, statusMaps, options)
        : collectMapExfilRequirements(mapId, index, statusMaps, options);

  for (const exfil of exfilReqs) {
    const exfilCheck = evaluateExfilFeeCheck(exfil, index, sharedPool);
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

  let missingMandatoryKeyCount = 0;
  let stashMandatoryKeyCount = 0;
  for (const key of options.plan?.requiredKeys ?? []) {
    if (key.optional) continue;
    if (key.status === "missing") {
      missingMandatoryKeyCount++;
    } else if (key.status === "in_stash") {
      stashMandatoryKeyCount++;
    }
  }

  let blockedRequiredExfilCount = 0;
  let stashRequiredExfilCount = 0;
  if (
    exfilReqs.length > 0 &&
    options.plan?.exfilReadiness &&
    options.plan.exfilReadiness.length > 0
  ) {
    const requiredExitNames = new Set<string>();
    const requiredDisplayNames = new Set<string>();
    for (const exfil of exfilReqs) {
      const exitLower = exfil.exitName.trim().toLowerCase();
      if (exitLower) requiredExitNames.add(exitLower);
      const displayLower = exfil.displayName.trim().toLowerCase();
      if (displayLower) requiredDisplayNames.add(displayLower);
    }

    for (const exfilItem of options.plan.exfilReadiness) {
      const exitLower = exfilItem.exitName.trim().toLowerCase();
      const displayLower = exfilItem.displayName.trim().toLowerCase();
      const isRequired =
        (exitLower !== "" && requiredExitNames.has(exitLower)) ||
        (displayLower !== "" && requiredDisplayNames.has(displayLower));
      if (!isRequired) continue;

      if (exfilItem.status === "blocked" || exfilItem.status === "missing") {
        blockedRequiredExfilCount++;
      } else if (exfilItem.status === "in_stash") {
        stashRequiredExfilCount++;
      }
    }
  }

  let overallStatus: RaidLoadoutEvaluation["overallStatus"] = "ready";
  if (forbiddenCount > 0) {
    overallStatus = "forbidden";
  } else if (missingCount > 0 || missingMandatoryKeyCount > 0 || blockedRequiredExfilCount > 0) {
    overallStatus = "missing";
  } else if (attentionCount > 0 || stashMandatoryKeyCount > 0 || stashRequiredExfilCount > 0) {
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
    missingMandatoryKeyCount,
    stashMandatoryKeyCount,
    blockedRequiredExfilCount,
    stashRequiredExfilCount,
    overallStatus,
  };
}

// ---------------------------------------------------------------------------
// B. In-Raid Task Inventory Risk Analyzer
// ---------------------------------------------------------------------------

export type TaskInventoryRecommendedAction = "turn_in_now" | "plant_on_map" | "keep_safe";

export interface TaskInventoryLinkedTask {
  taskId: string;
  taskTitle: string;
  traderId: string;
  traderName: string;
  taskStatus: TaskStatus;
  objectiveId: string;
  objectiveType: string;
  objectiveText: string;
  mapId: string | null;
  mapName: string | null;
  action: TaskInventoryRecommendedAction;
  isRepeatable?: boolean;
}

export interface TaskInventoryRiskItem {
  itemId: string;
  templateId: string;
  label: string;
  isAtRiskInRaidPouch: boolean;
  recommendedAction: TaskInventoryRecommendedAction;
  linkedTasks: TaskInventoryLinkedTask[];
}

export interface TaskInventoryRiskAnalysis {
  hasLoadoutData: boolean;
  raidItems: TaskInventoryRiskItem[];
  stashItems: TaskInventoryRiskItem[];
  atRiskCount: number;
  stashCount: number;
  turnInNowCount: number;
  plantOnMapCount: number;
  riskSignature: string;
}

function actionPriority(action: TaskInventoryRecommendedAction): number {
  switch (action) {
    case "turn_in_now":
      return 3;
    case "plant_on_map":
      return 2;
    case "keep_safe":
      return 1;
  }
}

function classifyTaskInventoryAction(
  objectiveType: string,
  taskStatus: TaskStatus
): TaskInventoryRecommendedAction {
  if (!isTaskActiveStatus(taskStatus)) {
    return "keep_safe";
  }
  if (isHandInObjectiveType(objectiveType)) {
    return "turn_in_now";
  }
  const lower = objectiveType.trim().toLowerCase();
  if (TASK_ITEM_PLANT_TYPES.has(lower)) {
    return "plant_on_map";
  }
  return "keep_safe";
}

function addLinkedTaskCandidate(
  bucketMap: Map<string, Map<string, TaskInventoryLinkedTask>>,
  tpl: string,
  candidate: TaskInventoryLinkedTask
): void {
  let byTask = bucketMap.get(tpl);
  if (!byTask) {
    byTask = new Map();
    bucketMap.set(tpl, byTask);
  }
  const existing = byTask.get(candidate.taskId);
  if (!existing || actionPriority(candidate.action) > actionPriority(existing.action)) {
    byTask.set(candidate.taskId, candidate);
  }
}

/**
 * Analyzes in-raid task pouch items (`taskRaidItems`, lost on death) and task stash items
 * (`taskStashItems`) against incomplete objectives to recommend immediate turn-ins or plantings.
 */
export function analyzeTaskInventory(
  loadout: PmcLoadoutSnapshotDto | null | undefined,
  taskIndex: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  repeatableTasks?: readonly RepeatableTaskDto[] | null,
  options?: { nowUnix?: number }
): TaskInventoryRiskAnalysis {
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

  const primaryByTpl = new Map<string, Map<string, TaskInventoryLinkedTask>>();
  const fallbackByTpl = new Map<string, Map<string, TaskInventoryLinkedTask>>();

  for (const task of taskIndex.allTasks) {
    const status = getTaskStatus(task.taskId, statusMaps);
    if (status === TaskStatus.Success) {
      continue;
    }

    if (isInactiveBtrChoiceTask(task, taskIndex, statusMaps)) {
      continue;
    }

    const isPrimaryScope = isTaskActiveStatus(status) || isTaskAvailableStatus(status);
    const targetMap = isPrimaryScope ? primaryByTpl : fallbackByTpl;
    const taskTitle = getTaskDisplayTitle(task);
    const traderName = taskIndex.traderById.get(task.traderId)?.name ?? task.traderId;
    const flat =
      taskIndex.flattenedObjectivesByTaskId.get(task.taskId) ?? flattenObjectives(task.objectives);

    for (const { node: obj } of flat) {
      if (!obj.requiredItems || obj.requiredItems.length === 0) continue;
      if (isObjectiveComplete(task.taskId, obj, statusMaps)) continue;

      const objType = obj.taskType ?? "";
      const action = isPrimaryScope ? classifyTaskInventoryAction(objType, status) : "keep_safe";
      const mapIds = extractMapIdsFromRef(obj.map);
      const primaryMapId = mapIds[0] ?? null;
      const primaryMapName =
        (primaryMapId ? taskIndex.mapById.get(primaryMapId)?.name : null) ?? obj.map?.name ?? null;

      for (const req of obj.requiredItems) {
        for (const tpl of normalizeTplList(req.targetItemTpls)) {
          addLinkedTaskCandidate(targetMap, tpl, {
            taskId: task.taskId,
            taskTitle,
            traderId: task.traderId,
            traderName,
            taskStatus: status,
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

  const nowSec = options?.nowUnix ?? Math.floor(Date.now() / 1000);
  for (const rq of repeatableTasks ?? []) {
    if (rq.status === TaskStatus.Success || isOperationalTaskExpired(rq, nowSec)) continue;
    const isPrimaryScope = isTaskActiveStatus(rq.status);
    const targetMap = isPrimaryScope ? primaryByTpl : fallbackByTpl;
    const traderName =
      rq.traderName || (taskIndex.traderById.get(rq.traderId)?.name ?? rq.traderId);

    for (const obj of rq.objectives) {
      if (obj.state === ObjectiveProgressState.Complete) continue;
      if (!obj.requiredItems || obj.requiredItems.length === 0) continue;
      const objType = obj.conditionType ?? "";
      const action = isPrimaryScope ? classifyTaskInventoryAction(objType, rq.status) : "keep_safe";
      const mapIds = extractMapIdsFromRef(obj.map);
      const primaryMapId = mapIds[0] ?? null;
      const primaryMapName =
        (primaryMapId ? taskIndex.mapById.get(primaryMapId)?.name : null) ?? obj.map?.name ?? null;

      for (const req of obj.requiredItems) {
        for (const tpl of normalizeTplList(req.targetItemTpls)) {
          addLinkedTaskCandidate(targetMap, tpl, {
            taskId: rq.taskId,
            taskTitle: rq.title,
            traderId: rq.traderId,
            traderName,
            taskStatus: rq.status,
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
    item: PmcLoadoutSnapshotDto["taskRaidItems"][number],
    isAtRiskInRaidPouch: boolean
  ): TaskInventoryRiskItem => {
    const tpl = normalizeTpl(item.templateId);
    const primaryLinks = primaryByTpl.get(tpl);
    const fallbackLinks = !primaryLinks || primaryLinks.size === 0 ? fallbackByTpl.get(tpl) : null;
    const linkedTasks = Array.from((primaryLinks ?? fallbackLinks)?.values() ?? []).sort(
      (a, b) =>
        actionPriority(b.action) - actionPriority(a.action) ||
        a.taskTitle.localeCompare(b.taskTitle)
    );

    const recommendedAction: TaskInventoryRecommendedAction = linkedTasks[0]?.action ?? "keep_safe";

    return {
      itemId: item.itemId,
      templateId: item.templateId,
      label: item.label?.trim() || item.templateId,
      isAtRiskInRaidPouch,
      recommendedAction,
      linkedTasks,
    };
  };

  const raidItems = (loadout.taskRaidItems ?? []).map((item) => projectItem(item, true));
  const stashItems = (loadout.taskStashItems ?? []).map((item) => projectItem(item, false));

  let turnInNowCount = 0;
  let plantOnMapCount = 0;
  for (const entry of [...raidItems, ...stashItems]) {
    if (entry.recommendedAction === "turn_in_now") turnInNowCount++;
    else if (entry.recommendedAction === "plant_on_map") plantOnMapCount++;
  }

  const riskSignature = (loadout.taskRaidItems ?? [])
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
  taskId: string;
  taskTitle: string;
  traderId: string;
  traderName: string;
  taskStatus: TaskStatus;
  objectiveId: string;
  objectiveText: string;
  itemLabel: string;
  templateIds: string[];
  foundInRaid: boolean;
  isTaskItem: boolean;
  remainingNeeded: number;
  matchingOwned: number;
  inTaskRaidCount?: number;
  inTaskStashCount?: number;
  isRepeatable?: boolean;
}

export interface HandInReadySummary {
  alerts: HandInReadyAlert[];
  byTraderId: Map<string, number>;
  byTaskId: Map<string, HandInReadyAlert[]>;
}

/**
 * Finds incomplete hand-in (`HandoverItem` / `ItemHandover` / `ItemDelivery`) objectives across
 * active tasks and active repeatables that the player already has enough matching items to submit.
 */
export function findHandInReadyObjectives(
  taskIndex: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  loadout?: PmcLoadoutSnapshotDto | null,
  options?: { repeatableTasks?: readonly RepeatableTaskDto[]; nowUnix?: number }
): HandInReadySummary {
  interface HandInCandidate {
    taskId: string;
    taskTitle: string;
    traderId: string;
    traderName: string;
    taskStatus: TaskStatus;
    objectiveId: string;
    objectiveText: string;
    currentProgress: number;
    req: TaskItemRequirementDto;
    isRepeatable: boolean;
    isKappaRequired: boolean;
    tpls: string[];
    tplSet: Set<string>;
    qualifiers: ItemQualifierInfo;
    specificity: number;
    remainingNeeded: number;
    order: number;
  }

  const candidates: HandInCandidate[] = [];
  let candidateOrder = 0;

  const enqueueCandidate = (params: {
    taskId: string;
    taskTitle: string;
    traderId: string;
    traderName: string;
    taskStatus: TaskStatus;
    objectiveId: string;
    objectiveText: string;
    currentProgress: number;
    req: TaskItemRequirementDto;
    isRepeatable: boolean;
    isKappaRequired: boolean;
  }) => {
    const { req } = params;
    if (!req || req.quantity <= 0) return;

    const tpls = normalizeTplList(req.targetItemTpls);
    if (tpls.length === 0) return;

    const alreadyHandedOver = Math.min(req.quantity, Math.max(0, params.currentProgress));
    const remainingNeeded = Math.max(0, req.quantity - alreadyHandedOver);
    if (remainingNeeded <= 0) return;

    const qualifiers = buildQualifiers(req);
    candidates.push({
      ...params,
      tpls,
      tplSet: new Set(tpls),
      qualifiers,
      specificity: qualifierSpecificity(qualifiers),
      remainingNeeded,
      order: candidateOrder++,
    });
  };

  for (const task of taskIndex.allTasks) {
    const status = getTaskStatus(task.taskId, statusMaps);
    if (!isTaskActiveStatus(status)) {
      continue;
    }
    if (isInactiveBtrChoiceTask(task, taskIndex, statusMaps)) {
      continue;
    }

    const taskTitle = getTaskDisplayTitle(task);
    const traderName = taskIndex.traderById.get(task.traderId)?.name ?? task.traderId;
    const isKappaRequired = taskIndex.kappaRequiredIds.has(task.taskId);
    const flat =
      taskIndex.flattenedObjectivesByTaskId.get(task.taskId) ?? flattenObjectives(task.objectives);

    for (const { node: obj } of flat) {
      if (!isHandInObjectiveType(obj.taskType)) continue;
      if (isObjectiveComplete(task.taskId, obj, statusMaps)) continue;
      if (!obj.requiredItems || obj.requiredItems.length === 0) continue;

      const live = statusMaps?.objectiveById.get(obj.objectiveId);
      const currentProgress = live?.progress?.current ?? live?.quantity?.current ?? 0;

      for (const req of obj.requiredItems) {
        enqueueCandidate({
          taskId: task.taskId,
          taskTitle,
          traderId: task.traderId,
          traderName,
          taskStatus: status,
          objectiveId: obj.objectiveId,
          objectiveText: obj.conditionText?.trim() || "Hand over item",
          currentProgress,
          req,
          isRepeatable: false,
          isKappaRequired,
        });
      }
    }
  }

  const nowSec = options?.nowUnix ?? Math.floor(Date.now() / 1000);
  for (const rq of options?.repeatableTasks ?? []) {
    if (!isTaskActiveStatus(rq.status) || isOperationalTaskExpired(rq, nowSec)) {
      continue;
    }
    const traderName =
      rq.traderName || (taskIndex.traderById.get(rq.traderId)?.name ?? rq.traderId);

    for (const obj of rq.objectives) {
      if (!isHandInObjectiveType(obj.conditionType)) continue;
      if (obj.state === ObjectiveProgressState.Complete) continue;
      if (!obj.requiredItems || obj.requiredItems.length === 0) continue;

      for (const req of obj.requiredItems) {
        enqueueCandidate({
          taskId: rq.taskId,
          taskTitle: rq.title,
          traderId: rq.traderId,
          traderName,
          taskStatus: rq.status,
          objectiveId: obj.objectiveId,
          objectiveText: obj.text?.trim() || "Hand over item",
          currentProgress: Math.max(0, obj.currentCount),
          req,
          isRepeatable: true,
          isKappaRequired: false,
        });
      }
    }
  }

  // Allocate shared stash stacks and task items across hand-in candidates so 1 owned item
  // cannot simultaneously badge 2 separate tasks as "Hand-In Ready".
  candidates.sort((a, b) => {
    if (a.isRepeatable !== b.isRepeatable) return a.isRepeatable ? 1 : -1;
    if (a.isKappaRequired !== b.isKappaRequired) return a.isKappaRequired ? -1 : 1;
    if (a.req.foundInRaid !== b.req.foundInRaid) return a.req.foundInRaid ? -1 : 1;
    if (b.specificity !== a.specificity) return b.specificity - a.specificity;
    if (a.tpls.length !== b.tpls.length) return a.tpls.length - b.tpls.length;
    return a.order - b.order;
  });

  const stackPool = (inventoryStacks ?? [])
    .filter((s) => s.count > 0 && Boolean(s.templateId))
    .map((stack, idx) => ({
      stack,
      remaining: stack.count,
      idx,
    }));

  let remainingTaskRaid = [...(loadout?.taskRaidItems ?? [])];
  let remainingTaskStash = [...(loadout?.taskStashItems ?? [])];

  const alerts: HandInReadyAlert[] = [];

  for (const candidate of candidates) {
    const { req, tplSet, qualifiers, remainingNeeded } = candidate;
    const isTaskItem = req.isTaskItem === true;
    let matchingOwned = 0;
    let inTaskRaidCount: number | undefined;
    let inTaskStashCount: number | undefined;

    if (isTaskItem) {
      if (loadout) {
        const matchedRaid = remainingTaskRaid.filter((item) =>
          tplSet.has(normalizeTpl(item.templateId))
        );
        const matchedStash = remainingTaskStash.filter((item) =>
          tplSet.has(normalizeTpl(item.templateId))
        );
        inTaskRaidCount = matchedRaid.length;
        inTaskStashCount = matchedStash.length;
        matchingOwned = inTaskRaidCount + inTaskStashCount;

        if (matchingOwned >= remainingNeeded) {
          const claimRaidCount = Math.min(remainingNeeded, matchedRaid.length);
          if (claimRaidCount > 0) {
            const claimedRaid = new Set(matchedRaid.slice(0, claimRaidCount));
            remainingTaskRaid = remainingTaskRaid.filter((item) => !claimedRaid.has(item));
          }
          const claimStashCount = Math.min(
            Math.max(0, remainingNeeded - claimRaidCount),
            matchedStash.length
          );
          if (claimStashCount > 0) {
            const claimedStash = new Set(matchedStash.slice(0, claimStashCount));
            remainingTaskStash = remainingTaskStash.filter((item) => !claimedStash.has(item));
          }
        }
      }
    } else {
      const matchingStacks = stackPool.filter(
        (entry) =>
          entry.remaining > 0 &&
          (!req.foundInRaid || entry.stack.foundInRaid === true) &&
          stackMatchesQualifiers(tplSet, qualifiers, entry.stack)
      );
      matchingStacks.sort((a, b) => {
        if (!req.foundInRaid && a.stack.foundInRaid !== b.stack.foundInRaid) {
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

      matchingOwned = matchingStacks.reduce((sum, entry) => sum + entry.remaining, 0);

      if (matchingOwned >= remainingNeeded) {
        let toClaim = remainingNeeded;
        for (const entry of matchingStacks) {
          if (toClaim <= 0) break;
          const take = Math.min(toClaim, entry.remaining);
          entry.remaining -= take;
          toClaim -= take;
        }
      }
    }

    if (matchingOwned < remainingNeeded) {
      continue;
    }

    const itemLabel = resolveRequirementLabel(req);
    alerts.push({
      id: `${candidate.taskId}|${candidate.objectiveId}|${candidate.tpls[0]}`,
      taskId: candidate.taskId,
      taskTitle: candidate.taskTitle,
      traderId: candidate.traderId,
      traderName: candidate.traderName,
      taskStatus: candidate.taskStatus,
      objectiveId: candidate.objectiveId,
      objectiveText: candidate.objectiveText,
      itemLabel,
      templateIds: req.targetItemTpls.map((t) => t.trim()).filter(Boolean),
      foundInRaid: req.foundInRaid,
      isTaskItem,
      remainingNeeded,
      matchingOwned,
      inTaskRaidCount,
      inTaskStashCount,
      isRepeatable: candidate.isRepeatable,
    });
  }

  alerts.sort(
    (a, b) =>
      a.traderName.localeCompare(b.traderName) ||
      a.taskTitle.localeCompare(b.taskTitle) ||
      a.itemLabel.localeCompare(b.itemLabel)
  );

  const byTraderId = new Map<string, number>();
  const byTaskId = new Map<string, HandInReadyAlert[]>();
  for (const alert of alerts) {
    byTraderId.set(alert.traderId, (byTraderId.get(alert.traderId) ?? 0) + 1);
    const list = byTaskId.get(alert.taskId);
    if (list) {
      list.push(alert);
    } else {
      byTaskId.set(alert.taskId, [alert]);
    }
  }

  return { alerts, byTraderId, byTaskId };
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
  version: 2;
  profileId: string;
  indexVersion: string;
  capturedAtUtc: string;
  level: number;
  experience: number;
  taskStatuses: Record<string, TaskStatus>;
  objectiveProgress: Record<string, RecapObjectiveProgressEntry>;
  itemCounts: Record<string, RecapItemCountEntry>;
  trackedTpls?: string[];
  taskRaidTpls: string[];
  hideoutLevels?: Record<string, number>;
  hideoutReadyKeys?: string[];
  readyCraftIds?: string[];
  unlockedAchievementIds?: string[];
}

export type PostRaidRecapEventKind =
  | "level_up"
  | "xp_gained"
  | "achievement_unlocked"
  | "task_completed"
  | "task_ready"
  | "task_started"
  | "task_unlocked"
  | "task_failed"
  | "objective_completed"
  | "objective_progress"
  | "item_acquired"
  | "task_raid_item"
  | "hideout_upgraded"
  | "hideout_ready"
  | "craft_ready";

export interface PostRaidRecapEvent {
  source?: "raid" | "hideout" | "task" | "stash";
  id: string;
  timestampUtc: string;
  kind: PostRaidRecapEventKind;
  taskId?: string;
  achievementId?: string;
  areaType?: number;
  traderId?: string;
  tpl?: string;
  title: string;
  detail?: string;
  delta?: number;
  titleI18nKey?: string;
  titleI18nParams?: Record<string, string | number>;
  i18nKey?: string;
  i18nParams?: Record<string, string | number>;
}

export interface BuildRecapBaselineInput {
  profileId: string;
  indexVersion: string;
  level: number;
  experience: number;
  taskIndex: BuiltTaskIndex;
  statusMaps: LiveStatusMaps | null | undefined;
  repeatableTasks?: readonly RepeatableTaskDto[] | null;
  inventoryStacks?: readonly RequiredItemInventoryStackDto[] | null;
  loadout?: PmcLoadoutSnapshotDto | null;
  hideoutProgress?: HideoutProgressResponseDto | null;
  capturedAtUtc?: string;
  achievementsProgress?: AchievementProgressResponseDto | null;
}

/**
 * Captures a serializable snapshot of task statuses, objective progress, FIR/total tracked
 * item counts, and in-raid task items for post-raid change diffing.
 */
export function buildRecapBaseline(
  input: BuildRecapBaselineInput,
  achievementsProgress?: AchievementProgressResponseDto | null
): ProfileRecapBaseline {
  const taskStatuses: Record<string, TaskStatus> = {};
  const objectiveProgress: Record<string, RecapObjectiveProgressEntry> = {};

  for (const task of input.taskIndex.allTasks) {
    const status = getTaskStatus(task.taskId, input.statusMaps);
    taskStatuses[task.taskId] = status;

    const flat =
      input.taskIndex.flattenedObjectivesByTaskId.get(task.taskId) ??
      flattenObjectives(task.objectives);
    const trackable = getTrackableObjectives(flat);
    const completedSet = input.statusMaps?.completedConditionIdsByTaskId.get(task.taskId);

    for (const obj of trackable) {
      if (!obj.objectiveId) continue;
      const live = input.statusMaps?.objectiveById.get(obj.objectiveId);
      const complete =
        status === TaskStatus.Success ||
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

  for (const rq of input.repeatableTasks ?? []) {
    if (!rq.taskId) continue;
    taskStatuses[rq.taskId] = rq.status;
    for (const obj of rq.objectives) {
      if (!obj.objectiveId) continue;
      const complete =
        rq.status === TaskStatus.Success || obj.state === ObjectiveProgressState.Complete;
      const required = Math.max(1, obj.requiredCount || 1);
      const current = complete ? required : Math.min(required, Math.max(0, obj.currentCount));
      objectiveProgress[obj.objectiveId] = { current, required, complete };
    }
  }

  const itemCounts: Record<string, RecapItemCountEntry> = {};
  const trackedTplSet = new Set<string>();

  for (const task of input.taskIndex.allTasks) {
    const flat =
      input.taskIndex.flattenedObjectivesByTaskId.get(task.taskId) ??
      flattenObjectives(task.objectives);
    for (const { node } of flat) {
      for (const req of node.requiredItems ?? []) {
        for (const rawTpl of req.targetItemTpls ?? []) {
          const tpl = normalizeTpl(rawTpl);
          if (tpl) trackedTplSet.add(tpl);
        }
      }
      if (node.weaponAssembly) {
        for (const rawTpl of node.weaponAssembly.targetItemTpls ?? []) {
          const tpl = normalizeTpl(rawTpl);
          if (tpl) trackedTplSet.add(tpl);
        }
        for (const rawTpl of node.weaponAssembly.containsItemTpls ?? []) {
          const tpl = normalizeTpl(rawTpl);
          if (tpl) trackedTplSet.add(tpl);
        }
      }
    }
  }

  for (const rq of input.repeatableTasks ?? []) {
    for (const obj of rq.objectives) {
      for (const req of obj.requiredItems ?? []) {
        for (const rawTpl of req.targetItemTpls ?? []) {
          const tpl = normalizeTpl(rawTpl);
          if (tpl) trackedTplSet.add(tpl);
        }
      }
    }
  }

  if (input.hideoutProgress) {
    for (const area of input.hideoutProgress.areas ?? []) {
      const stages =
        area.upcomingStages && area.upcomingStages.length > 0
          ? area.upcomingStages
          : area.nextStage
            ? [area.nextStage]
            : [];
      for (const stage of stages) {
        for (const req of stage.requirements ?? []) {
          if (req.kind.trim().toLowerCase() === "item" && req.templateId) {
            const tpl = normalizeTpl(req.templateId);
            if (tpl) trackedTplSet.add(tpl);
          }
        }
      }
    }
    for (const recipe of input.hideoutProgress.craftRecipes ?? []) {
      for (const ing of recipe.ingredients ?? []) {
        const tpl = normalizeTpl(ing.templateId);
        if (tpl) trackedTplSet.add(tpl);
      }
    }
  }

  for (const stack of input.inventoryStacks ?? []) {
    const tpl = normalizeTpl(stack.templateId);
    if (!tpl || stack.count <= 0) continue;
    trackedTplSet.add(tpl);
    const entry = itemCounts[tpl] ?? { total: 0, fir: 0 };
    entry.total += stack.count;
    if (stack.foundInRaid) {
      entry.fir += stack.count;
    }
    itemCounts[tpl] = entry;
  }

  const trackedTpls = Array.from(trackedTplSet).sort();

  const taskRaidTpls = (input.loadout?.taskRaidItems ?? [])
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
    version: 2,
    profileId: input.profileId,
    indexVersion: input.indexVersion,
    capturedAtUtc: input.capturedAtUtc ?? new Date().toISOString(),
    level: Math.max(0, input.level),
    experience: Math.max(0, input.experience),
    taskStatuses,
    objectiveProgress,
    itemCounts,
    trackedTpls,
    taskRaidTpls,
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
    case "task_completed":
      return 13;
    case "hideout_upgraded":
      return 12;
    case "task_ready":
      return 11;
    case "hideout_ready":
      return 10;
    case "craft_ready":
      return 9;
    case "task_failed":
      return 8;
    case "task_raid_item":
      return 7;
    case "objective_completed":
      return 6;
    case "task_started":
      return 5;
    case "task_unlocked":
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
  taskId: string;
  taskTitle: string;
  traderId: string;
  objectiveText: string;
}

/**
 * Computes a prioritized, capped diff of meaningful post-raid events between two baselines.
 * Returns an empty array if `profileId` differs, and restricts task/objective key comparisons
 * to keys already present in `prev` when `indexVersion` changes.
 */
export function diffRecapBaselines(
  prev: ProfileRecapBaseline,
  next: ProfileRecapBaseline,
  taskIndex: BuiltTaskIndex,
  _statusMaps?: LiveStatusMaps | null,
  repeatableTasks?: readonly RepeatableTaskDto[] | null,
  itemLabelsByTpl?: ReadonlyMap<string, string> | null,
  hideoutProgress?: HideoutProgressResponseDto | null,
  achievementsProgress?: AchievementProgressResponseDto | null,
  localeCode?: string | null
): PostRaidRecapEvent[] {
  if (!prev.profileId || prev.profileId !== next.profileId) {
    return [];
  }

  const fmtNum = (value: number): string =>
    localeCode ? formatNumber(value, localeCode) : value.toLocaleString("en-US");

  const timestampUtc = next.capturedAtUtc || new Date().toISOString();
  const sameIndexVersion = prev.indexVersion === next.indexVersion;
  const fallbackLabels = buildItemLabelsByTpl(taskIndex, { repeatableTasks, hideoutProgress });

  const taskMetaById = new Map<
    string,
    { title: string; traderId: string; traderName: string; isRepeatable: boolean }
  >();
  const objectiveMetaById = new Map<string, ObjectiveMetaRef>();

  for (const task of taskIndex.allTasks) {
    const title = getTaskDisplayTitle(task);
    const traderName = taskIndex.traderById.get(task.traderId)?.name ?? task.traderId;
    taskMetaById.set(task.taskId, {
      title,
      traderId: task.traderId,
      traderName,
      isRepeatable: false,
    });
    const flat =
      taskIndex.flattenedObjectivesByTaskId.get(task.taskId) ?? flattenObjectives(task.objectives);
    for (const { node } of flat) {
      if (node.objectiveId) {
        objectiveMetaById.set(node.objectiveId, {
          taskId: task.taskId,
          taskTitle: title,
          traderId: task.traderId,
          objectiveText: node.conditionText?.trim() || "Objective",
        });
      }
    }
  }

  for (const rq of repeatableTasks ?? []) {
    const traderName =
      rq.traderName || (taskIndex.traderById.get(rq.traderId)?.name ?? rq.traderId);
    taskMetaById.set(rq.taskId, {
      title: rq.title,
      traderId: rq.traderId,
      traderName,
      isRepeatable: true,
    });
    for (const obj of rq.objectives) {
      if (obj.objectiveId) {
        objectiveMetaById.set(obj.objectiveId, {
          taskId: rq.taskId,
          taskTitle: rq.title,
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
      titleI18nKey: "recap.titleLevelUp",
      titleI18nParams: { level: next.level },
      i18nKey: "recap.detailLevelUp",
      i18nParams: { prev: prev.level, next: next.level },
    });
  }

  if (next.experience > prev.experience) {
    const xpDelta = next.experience - prev.experience;
    events.push({
      id: `${timestampUtc}|xp_gained|${next.experience}`,
      timestampUtc,
      kind: "xp_gained",
      title: `+${fmtNum(xpDelta)} XP`,
      detail: `${fmtNum(prev.experience)} → ${fmtNum(next.experience)} XP`,
      delta: xpDelta,
      titleI18nKey: "recap.kindXp",
      titleI18nParams: { xp: xpDelta },
      i18nKey: "recap.detailXpGained",
      i18nParams: { prev: prev.experience, next: next.experience },
    });
  }

  const completedTaskIds = new Set<string>();

  for (const [taskId, nextStatus] of Object.entries(next.taskStatuses)) {
    const hasPrevKey = Object.hasOwn(prev.taskStatuses, taskId);
    if (!sameIndexVersion && !hasPrevKey) {
      continue;
    }

    const meta = taskMetaById.get(taskId);
    const prevStatus = hasPrevKey ? prev.taskStatuses[taskId] : TaskStatus.Locked;
    if (prevStatus === nextStatus) {
      continue;
    }

    // Avoid reporting new repeatable rotations as freshly unlocked unless already tracked or active
    if (!hasPrevKey && meta?.isRepeatable && nextStatus === TaskStatus.AvailableForStart) {
      continue;
    }

    const title = meta?.title ?? taskId;
    const traderId = meta?.traderId;
    const traderName = meta?.traderName ?? "";
    const traderPrefix = traderName ? `${traderName} · ` : "";

    if (nextStatus === TaskStatus.Success) {
      completedTaskIds.add(taskId);
      const statusText = localeCode ? t(localeCode, "recap.kindCompleted") : "Completed";
      events.push({
        id: `${timestampUtc}|task_completed|${taskId}`,
        timestampUtc,
        kind: "task_completed",
        taskId,
        traderId,
        title,
        detail: `${traderPrefix}${statusText}`,
        i18nKey: traderName ? "recap.detailTaskCompletedWithTrader" : "recap.kindCompleted",
        i18nParams: traderName ? { trader: traderName } : {},
      });
    } else if (nextStatus === TaskStatus.AvailableForFinish) {
      const statusText = localeCode ? t(localeCode, "recap.kindReady") : "Ready to turn in";
      events.push({
        id: `${timestampUtc}|task_ready|${taskId}`,
        timestampUtc,
        kind: "task_ready",
        taskId,
        traderId,
        title,
        detail: `${traderPrefix}${statusText}`,
        i18nKey: traderName ? "recap.detailTaskReadyWithTrader" : "recap.kindReady",
        i18nParams: traderName ? { trader: traderName } : {},
      });
    } else if (isTaskFailedStatus(nextStatus) && !isTaskFailedStatus(prevStatus)) {
      const statusText = localeCode ? t(localeCode, "recap.kindFailed") : "Failed";
      events.push({
        id: `${timestampUtc}|task_failed|${taskId}`,
        timestampUtc,
        kind: "task_failed",
        taskId,
        traderId,
        title,
        detail: `${traderPrefix}${statusText}`,
        i18nKey: traderName ? "recap.detailTaskFailedWithTrader" : "recap.kindFailed",
        i18nParams: traderName ? { trader: traderName } : {},
      });
    } else if (nextStatus === TaskStatus.Started && prevStatus !== TaskStatus.AvailableForFinish) {
      const statusText = localeCode ? t(localeCode, "recap.kindStarted") : "Accepted";
      events.push({
        id: `${timestampUtc}|task_started|${taskId}`,
        timestampUtc,
        kind: "task_started",
        taskId,
        traderId,
        title,
        detail: `${traderPrefix}${statusText}`,
        i18nKey: traderName ? "recap.detailTaskStartedWithTrader" : "recap.kindStarted",
        i18nParams: traderName ? { trader: traderName } : {},
      });
    } else if (
      nextStatus === TaskStatus.AvailableForStart &&
      (prevStatus === TaskStatus.Locked || prevStatus === TaskStatus.AvailableAfter)
    ) {
      const statusText = localeCode ? t(localeCode, "recap.kindUnlocked") : "Unlocked";
      events.push({
        id: `${timestampUtc}|task_unlocked|${taskId}`,
        timestampUtc,
        kind: "task_unlocked",
        taskId,
        traderId,
        title,
        detail: `${traderPrefix}${statusText}`,
        i18nKey: traderName ? "recap.detailTaskUnlockedWithTrader" : "recap.kindUnlocked",
        i18nParams: traderName ? { trader: traderName } : {},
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
    // Avoid emitting redundant per-objective completion noise when the whole task just completed
    if (meta && completedTaskIds.has(meta.taskId)) {
      continue;
    }

    if (!prevObj.complete && nextObj.complete) {
      const delta = Math.max(0, nextObj.required - prevObj.current);
      events.push({
        id: `${timestampUtc}|objective_completed|${objectiveId}`,
        timestampUtc,
        kind: "objective_completed",
        taskId: meta?.taskId,
        traderId: meta?.traderId,
        title: meta?.taskTitle ?? "Objective completed",
        detail: meta?.objectiveText ?? "Completed",
        delta: delta > 0 ? delta : undefined,
        ...(meta?.taskTitle ? {} : { titleI18nKey: "recap.kindObjDone" }),
        ...(meta?.objectiveText ? {} : { i18nKey: "recap.kindCompleted", i18nParams: {} }),
      });
    } else if (!nextObj.complete && nextObj.current > prevObj.current) {
      const delta = nextObj.current - prevObj.current;
      events.push({
        id: `${timestampUtc}|objective_progress|${objectiveId}`,
        timestampUtc,
        kind: "objective_progress",
        taskId: meta?.taskId,
        traderId: meta?.traderId,
        title: meta?.taskTitle ?? "Objective progress",
        detail: `${meta?.objectiveText ?? "Progress"} (${nextObj.current}/${nextObj.required})`,
        delta,
        ...(meta?.taskTitle ? {} : { titleI18nKey: "recap.kindProgress" }),
        i18nKey: "recap.detailObjectiveProgress",
        i18nParams: {
          text: meta?.objectiveText ?? "",
          current: nextObj.current,
          required: nextObj.required,
        },
      });
    }
  }

  const indexVersionChanged = Boolean(
    prev.indexVersion && next.indexVersion && prev.indexVersion !== next.indexVersion
  );
  const prevTrackedTplSet = new Set<string>();
  for (const rawKey of Object.keys(prev.itemCounts)) {
    const norm = normalizeTpl(rawKey);
    if (norm) prevTrackedTplSet.add(norm);
  }
  for (const rawTpl of prev.trackedTpls ?? []) {
    const norm = normalizeTpl(rawTpl);
    if (norm) prevTrackedTplSet.add(norm);
  }

  for (const [rawTpl, nextCounts] of Object.entries(next.itemCounts)) {
    const tpl = normalizeTpl(rawTpl);
    const hasPrevItemKey =
      Object.hasOwn(prev.itemCounts, tpl) || Object.hasOwn(prev.itemCounts, rawTpl);
    if (indexVersionChanged && !hasPrevItemKey && !prevTrackedTplSet.has(tpl)) {
      continue;
    }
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
      detail: `+${fmtNum(firDelta)} Found in Raid (${fmtNum(nextCounts.fir)} FIR total)`,
      delta: firDelta,
      i18nKey: "recap.detailItemAcquired",
      i18nParams: { delta: firDelta, total: nextCounts.fir },
    });
  }

  const prevTaskTplCounts = new Map<string, number>();
  for (const rawTpl of prev.taskRaidTpls) {
    const tpl = normalizeTpl(rawTpl);
    if (tpl) {
      prevTaskTplCounts.set(tpl, (prevTaskTplCounts.get(tpl) ?? 0) + 1);
    }
  }
  const nextTaskTplCounts = new Map<string, number>();
  for (const rawTpl of next.taskRaidTpls) {
    const tpl = normalizeTpl(rawTpl);
    if (tpl) {
      nextTaskTplCounts.set(tpl, (nextTaskTplCounts.get(tpl) ?? 0) + 1);
    }
  }
  for (const [tpl, nextCount] of nextTaskTplCounts.entries()) {
    const prevCount = prevTaskTplCounts.get(tpl) ?? 0;
    const delta = nextCount - prevCount;
    if (delta <= 0) continue;
    const label = lookupItemLabel(tpl, itemLabelsByTpl, fallbackLabels);
    events.push({
      id: `${timestampUtc}|task_raid_item|${tpl}`,
      timestampUtc,
      kind: "task_raid_item",
      tpl,
      title: label,
      detail: "Picked up in in-raid task inventory",
      delta,
      i18nKey: "recap.detailTaskRaidItem",
      i18nParams: { delta },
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
        const validAreaType = Number.isFinite(areaType) ? areaType : undefined;
        const areaName =
          (validAreaType !== undefined ? areaNameByType.get(validAreaType) : undefined) ||
          `Station ${areaTypeKey}`;
        events.push({
          id: `${timestampUtc}|hideout_upgraded|${areaTypeKey}|${nextLevel}`,
          timestampUtc,
          kind: "hideout_upgraded",
          areaType: validAreaType,
          title: areaName,
          detail: `Lv.${prevLevel} → Lv.${nextLevel}`,
          delta: nextLevel - prevLevel,
          i18nKey: "recap.detailHideoutUpgraded",
          i18nParams: { prev: prevLevel, next: nextLevel },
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
        const readyDetail = localeCode ? t(localeCode, "hideout.readyToBuild") : "Ready to upgrade";
        events.push({
          id: `${timestampUtc}|hideout_ready|${readyKey}`,
          timestampUtc,
          kind: "hideout_ready",
          areaType: parsed?.areaType,
          title,
          detail: readyDetail,
          i18nKey: "hideout.readyToBuild",
          i18nParams: parsed ? { area: areaName, level: parsed.level } : {},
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
        const areaName = craft?.areaName?.trim() || "";
        const collectText = localeCode
          ? t(localeCode, "hideout.readyToCollect")
          : "Ready to collect";
        const detail = areaName ? `${areaName} · ${collectText}` : collectText;
        events.push({
          id: `${timestampUtc}|craft_ready|${recipeId}`,
          timestampUtc,
          kind: "craft_ready",
          areaType: typeof craft?.areaType === "number" ? craft.areaType : undefined,
          tpl: craft?.endProductTpl ?? undefined,
          title,
          detail,
          delta: craft && craft.count > 1 ? craft.count : undefined,
          i18nKey: areaName ? "recap.detailCraftReadyWithArea" : "hideout.readyToCollect",
          i18nParams: areaName ? { area: areaName } : {},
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
      const rarity = entry?.rarity?.trim() || "";
      const detail = rarity ? `Achievement Unlocked · ${rarity}` : "Achievement Unlocked";
      events.push({
        id: `${timestampUtc}|achievement_unlocked|${achievementId}`,
        timestampUtc,
        kind: "achievement_unlocked",
        achievementId,
        title,
        detail,
        i18nKey: rarity ? "recap.detailAchievementWithRarity" : "recap.detailAchievement",
        i18nParams: rarity ? { rarity } : {},
      });
    }
  }

  events.sort(
    (a, b) =>
      recapEventPriority(b.kind) - recapEventPriority(a.kind) ||
      (b.delta ?? 0) - (a.delta ?? 0) ||
      a.title.localeCompare(b.title)
  );

  return events.slice(0, MAX_RECAP_DIFF_EVENTS);
}
