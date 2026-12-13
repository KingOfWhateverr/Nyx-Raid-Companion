import type {
  HideoutProgressResponseDto,
  RepeatableTaskDto,
  RequiredItemCategoryCountDto,
  RequiredItemInventoryStackDto,
  TaskItemRequirementDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import {
  type BuiltTaskIndex,
  extractMapIdsFromRef,
  flattenObjectives,
  type GunsmithTaskEntry,
  getTaskDisplayTitle,
  getTaskStatus,
  isNonRaidMapId,
  isTaskActiveStatus,
  isTaskAvailableStatus,
  isTaskFailedStatus,
  type LiveStatusMaps,
} from "./taskIndex";

export type AllocationSourceTier = "active" | "available" | "locked" | "hideout";

export interface ItemQualifierInfo {
  dogtagLevel: number | null;
  minDurability: number | null;
  maxDurability: number | null;
  isEncoded: boolean;
}

export interface ItemAllocationCommitment {
  id: string;
  groupKey: string;
  source: "task" | "hideout";
  tier: AllocationSourceTier;
  taskId: string | null;
  taskTitle: string;
  traderId: string | null;
  traderName: string;
  objectiveId: string;
  objectiveType: string;
  isKappaRequired: boolean;
  isNextHideoutStage: boolean;
  hideoutAreaType?: number | null;
  hideoutStageLevel?: number | null;
  isRepeatable?: boolean;
  foundInRaid: boolean;
  totalRequired: number;
  alreadyHandedOver: number;
  remainingNeeded: number;
  allocatedFromStash: number;
  shortage: number;
  taskStatus: TaskStatus | null;
}

export interface ItemAllocationGroup {
  key: string;
  title: string;
  isCurrency: boolean;
  targetItemTpls: string[];
  targetItemLabels: string[];
  qualifiers: ItemQualifierInfo;
  hasFirRequirement: boolean;
  hasKappaRequirement: boolean;
  hasActiveRequirement: boolean;
  hasTaskSource: boolean;
  hasHideoutSource: boolean;
  totalNeeded: number;
  firNeeded: number;
  nonFirNeeded: number;
  taskNeeded: number;
  hideoutNeeded: number;
  isContended: boolean;
  inStashTotal: number;
  inStashFir: number;
  equippedTotal: number;
  equippedFir: number;
  allocatedTotal: number;
  shortageTotal: number;
  activeNeeded: number;
  activeAllocated: number;
  activeShortage: number;
  commitments: ItemAllocationCommitment[];
}

export interface ItemAllocationOptions {
  priorityMode?: "tasks_first" | "hideout_first";
  sourceFilter?: "all" | "tasks" | "hideout";
  nextHideoutStageOnly?: boolean;
  includeRepeatables?: boolean;
  repeatableTasks?: readonly RepeatableTaskDto[];
  pinnedOnly?: boolean;
  pinnedTaskIds?: ReadonlySet<string>;
  pinnedHideoutTargets?: ReadonlySet<string>;
}

export interface ItemAllocationResult {
  groups: ItemAllocationGroup[];
  currencyGroups: ItemAllocationGroup[];
  itemGroups: ItemAllocationGroup[];
}

export interface GunsmithReadinessItem {
  kind: "baseWeapon" | "part";
  tpl: string;
  ownedCount: number;
  equippedCount: number;
}

export interface GunsmithReadinessResult {
  status: "ready" | "partial" | "missing";
  ownedCount: number;
  totalChecks: number;
  weaponOwned: boolean;
  baseWeaponEquipped: number;
  partOwnedByTpl: Record<string, number>;
  partEquippedByTpl: Record<string, number>;
  categoryOwnedById: Record<string, number>;
  items: GunsmithReadinessItem[];
}

export function getStackEquippedCount(stack: RequiredItemInventoryStackDto): number {
  const raw = stack.equippedCount ?? 0;
  if (!Number.isFinite(raw) || raw <= 0 || stack.count <= 0) {
    return 0;
  }
  return Math.min(stack.count, raw);
}

const CURRENCY_TEMPLATE_IDS = new Set([
  "5449016a4bdc2d6f028b456f", // Roubles
  "5696686a4bdc2da3298b456a", // Dollars
  "569668774bdc2da2298b4568", // Euros
  "59faff1d86f7746c51718c9c", // Physical Bitcoin
  "5d235b4d86f7742e017bc88a", // GP coin
]);

export function isCurrencyTemplateId(tpl: string | null | undefined): boolean {
  const normalized = tpl?.trim().toLowerCase();
  return Boolean(normalized && CURRENCY_TEMPLATE_IDS.has(normalized));
}

export function isHandInObjectiveType(value: string | null | undefined): boolean {
  const lower = (value ?? "").trim().toLowerCase();
  return lower === "handoveritem" || lower === "itemhandover" || lower === "itemdelivery";
}

function qualifierKey(req: ItemQualifierInfo): string {
  return `${req.dogtagLevel ?? ""}|${req.minDurability ?? ""}|${req.maxDurability ?? ""}|${req.isEncoded ? "1" : "0"}`;
}

function buildRequirementSignature(req: TaskItemRequirementDto): string {
  const tpls = (req.targetItemTpls ?? [])
    .map((t) => t.trim().toLowerCase())
    .filter(Boolean)
    .sort();
  const matchKey = tpls.length === 1 ? "Single" : req.targetMatch || "AnyOf";
  return `${matchKey}|${qualifierKey({
    dogtagLevel: req.dogtagLevel ?? null,
    minDurability: req.minDurability ?? null,
    maxDurability: req.maxDurability ?? null,
    isEncoded: req.isEncoded === true,
  })}|${tpls.join(",")}`;
}

function stripVariantSuffix(value: string): string {
  const idx = value.indexOf(" — ");
  return idx > 0 ? value.slice(0, idx).trimEnd() : value;
}

function simplifyConditionTitle(text: string): string {
  let value = text.trim();
  const prefixes = [
    "Hand over ",
    "Turn in ",
    "Find ",
    "Obtain ",
    "Get ",
    "the ",
    "any ",
    "found in raid ",
    "item: ",
  ];
  let changed = true;
  while (changed) {
    changed = false;
    for (const prefix of prefixes) {
      if (value.toLowerCase().startsWith(prefix.toLowerCase())) {
        value = value.slice(prefix.length).trimStart();
        changed = true;
      }
    }
  }
  return value || text.trim();
}

function resolveGroupTitle(tpls: string[], labels: string[], fallbackText: string): string {
  const options = labels.length === tpls.length && labels.length > 0 ? labels : tpls;
  if (options.length === 0) return "(Unknown item)";
  if (options.length === 1) return options[0];

  const shared = new Set(options.map((o) => stripVariantSuffix(o).toLowerCase()));
  if (shared.size === 1) {
    return stripVariantSuffix(options[0]);
  }
  return fallbackText ? simplifyConditionTitle(fallbackText) : `Any of (${options.length})`;
}

export function stackMatchesQualifiers(
  tplSet: Set<string>,
  qualifiers: ItemQualifierInfo,
  stack: RequiredItemInventoryStackDto
): boolean {
  const tpl = stack.templateId?.trim().toLowerCase();
  if (!tpl || !tplSet.has(tpl)) {
    return false;
  }
  if (qualifiers.dogtagLevel !== null && qualifiers.dogtagLevel > 0) {
    if ((stack.dogtagLevel ?? -1) < qualifiers.dogtagLevel) {
      return false;
    }
  }
  if (qualifiers.minDurability !== null || qualifiers.maxDurability !== null) {
    const dur = stack.durabilityPercent;
    if (dur === null || dur === undefined || !Number.isFinite(dur)) {
      return false;
    }
    if (qualifiers.minDurability !== null && dur < qualifiers.minDurability) {
      return false;
    }
    if (qualifiers.maxDurability !== null && dur > qualifiers.maxDurability) {
      return false;
    }
  }
  if (qualifiers.isEncoded && stack.isEncoded !== true) {
    return false;
  }
  return true;
}

export interface RawObjectiveItemInput {
  objectiveId: string;
  objectiveType: string;
  conditionText: string;
  requirement: TaskItemRequirementDto;
  isHandIn: boolean;
  isComplete: boolean;
  currentProgress: number;
  mapId?: string | null;
}

export interface PairedTaskRequirement {
  taskId: string;
  taskTitle: string;
  traderId: string;
  traderName: string;
  taskStatus: TaskStatus;
  isKappaRequired: boolean;
  isRepeatable: boolean;
  signature: string;
  requirement: TaskItemRequirementDto;
  objectiveId: string;
  objectiveType: string;
  conditionText: string;
  foundInRaid: boolean;
  totalRequired: number;
  alreadyHandedOver: number;
  remainingNeeded: number;
  mapId: string | null;
}

export function pairObjectiveItemsForTask(
  taskId: string,
  taskTitle: string,
  traderId: string,
  traderName: string,
  taskStatus: TaskStatus,
  isKappaRequired: boolean,
  isRepeatable: boolean,
  rawItems: readonly RawObjectiveItemInput[]
): PairedTaskRequirement[] {
  const bySig = new Map<string, Array<RawObjectiveItemInput & { signature: string }>>();
  const seenObjectiveItemKeys = new Set<string>();

  for (const item of rawItems) {
    const req = item.requirement;
    if (
      !req ||
      req.isTaskItem === true ||
      req.quantity <= 0 ||
      !req.targetItemTpls ||
      req.targetItemTpls.length === 0
    ) {
      continue;
    }
    const sig = buildRequirementSignature(req);
    const objItemKey = `${item.objectiveId}|${item.objectiveType}|${req.quantity}|${req.foundInRaid ? 1 : 0}|${sig}`;
    if (seenObjectiveItemKeys.has(objItemKey)) {
      continue;
    }
    seenObjectiveItemKeys.add(objItemKey);

    const list = bySig.get(sig) ?? [];
    list.push({ ...item, signature: sig });
    bySig.set(sig, list);
  }

  const results: PairedTaskRequirement[] = [];
  for (const [signature, items] of bySig.entries()) {
    const handIns = items.filter((item) => item.isHandIn);
    const nonHandIns = items.filter((item) => !item.isHandIn);

    const findTotal = nonHandIns.reduce((sum, item) => sum + item.requirement.quantity, 0);
    const handInTotal = handIns.reduce((sum, item) => sum + item.requirement.quantity, 0);

    let totalRequired: number;
    if (handIns.length > 0 && nonHandIns.length > 0) {
      totalRequired = Math.max(handInTotal, findTotal);
    } else if (handIns.length > 0) {
      totalRequired = handInTotal;
    } else {
      totalRequired = findTotal;
    }

    let alreadyHandedOver = 0;
    if (taskStatus === TaskStatus.Success) {
      alreadyHandedOver = totalRequired;
    } else if (handIns.length > 0) {
      for (const h of handIns) {
        if (h.isComplete) {
          alreadyHandedOver += h.requirement.quantity;
        } else {
          alreadyHandedOver += Math.min(h.requirement.quantity, Math.max(0, h.currentProgress));
        }
      }
    } else {
      let completedQty = 0;
      for (const nh of nonHandIns) {
        if (nh.isComplete) {
          completedQty += nh.requirement.quantity;
        }
      }
      alreadyHandedOver = Math.min(totalRequired, completedQty);
    }

    const remainingNeeded = Math.max(0, totalRequired - alreadyHandedOver);
    const primary = handIns[0] ?? nonHandIns[0];
    const foundInRaid = items.some((i) => i.requirement.foundInRaid);
    const mapId = items.find((i) => i.mapId)?.mapId ?? null;

    results.push({
      taskId,
      taskTitle,
      traderId,
      traderName,
      taskStatus,
      isKappaRequired,
      isRepeatable,
      signature,
      requirement: primary.requirement,
      objectiveId: primary.objectiveId,
      objectiveType: primary.objectiveType,
      conditionText: primary.conditionText,
      foundInRaid,
      totalRequired,
      alreadyHandedOver,
      remainingNeeded,
      mapId,
    });
  }

  return results;
}

export function collectDedupedTaskRequirements(
  index: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  options: ItemAllocationOptions,
  includeAvailableRepeatables = false
): PairedTaskRequirement[] {
  const results: PairedTaskRequirement[] = [];
  const pinnedOnly = options.pinnedOnly ?? false;
  const pinnedTaskIds = options.pinnedTaskIds;

  for (const task of index.allTasks) {
    if (pinnedOnly && !pinnedTaskIds?.has(task.taskId)) {
      continue;
    }

    const taskStatus = getTaskStatus(task.taskId, statusMaps);
    const flat =
      index.flattenedObjectivesByTaskId.get(task.taskId) ?? flattenObjectives(task.objectives);
    const completedSet = statusMaps?.completedConditionIdsByTaskId.get(task.taskId);

    const rawItems: RawObjectiveItemInput[] = [];
    for (const { node: obj } of flat) {
      const live = statusMaps?.objectiveById.get(obj.objectiveId);
      const isComplete =
        live?.state === ObjectiveProgressState.Complete ||
        Boolean(obj.conditionId && completedSet?.has(obj.conditionId));
      const currentProgress = live?.progress?.current ?? live?.quantity?.current ?? 0;

      const mapId = extractMapIdsFromRef(obj.map).find((id) => !isNonRaidMapId(id)) ?? null;
      for (const req of obj.requiredItems ?? []) {
        rawItems.push({
          objectiveId: obj.objectiveId,
          objectiveType: obj.taskType || "",
          conditionText: obj.conditionText || "",
          requirement: req,
          isHandIn: isHandInObjectiveType(obj.taskType),
          isComplete,
          currentProgress,
          mapId,
        });
      }
    }

    if (rawItems.length === 0) continue;

    const traderMeta = index.traderById.get(task.traderId);
    results.push(
      ...pairObjectiveItemsForTask(
        task.taskId,
        getTaskDisplayTitle(task),
        task.traderId,
        traderMeta?.name ?? task.traderId,
        taskStatus,
        index.kappaRequiredIds.has(task.taskId),
        false,
        rawItems
      )
    );
  }

  if (options.includeRepeatables !== false) {
    for (const rq of options.repeatableTasks ?? []) {
      const isIncluded =
        isTaskActiveStatus(rq.status) ||
        (includeAvailableRepeatables && isTaskAvailableStatus(rq.status));
      if (!isIncluded) {
        continue;
      }
      if (pinnedOnly && !pinnedTaskIds?.has(rq.taskId)) {
        continue;
      }

      const rawItems: RawObjectiveItemInput[] = [];
      for (const obj of rq.objectives) {
        const isComplete = obj.state === ObjectiveProgressState.Complete;
        const mapId = extractMapIdsFromRef(obj.map).find((id) => !isNonRaidMapId(id)) ?? null;
        for (const req of obj.requiredItems ?? []) {
          rawItems.push({
            objectiveId: obj.objectiveId,
            objectiveType: obj.conditionType || "",
            conditionText: obj.text || "",
            requirement: req,
            isHandIn: isHandInObjectiveType(obj.conditionType),
            isComplete,
            currentProgress: obj.currentCount,
            mapId,
          });
        }
      }

      if (rawItems.length === 0) continue;

      const traderName = rq.traderName || (index.traderById.get(rq.traderId)?.name ?? rq.traderId);
      const paired = pairObjectiveItemsForTask(
        rq.taskId,
        rq.title,
        rq.traderId,
        traderName,
        rq.status,
        false,
        true,
        rawItems
      );
      for (const item of paired) {
        if (item.remainingNeeded > 0) {
          results.push(item);
        }
      }
    }
  }

  return results;
}

function tierForTaskStatus(status: TaskStatus): AllocationSourceTier {
  if (isTaskActiveStatus(status)) return "active";
  if (isTaskAvailableStatus(status)) return "available";
  return "locked";
}

function tierRank(
  commitment: Pick<ItemAllocationCommitment, "tier" | "isNextHideoutStage">,
  priorityMode: "tasks_first" | "hideout_first"
): number {
  if (priorityMode === "hideout_first") {
    if (commitment.tier === "hideout") {
      return commitment.isNextHideoutStage ? 0 : 1;
    }
    switch (commitment.tier) {
      case "active":
        return 2;
      case "available":
        return 3;
      case "locked":
        return 4;
    }
  }

  switch (commitment.tier) {
    case "active":
      return 0;
    case "available":
      return 1;
    case "locked":
      return 2;
    case "hideout":
      return 3;
  }
}

function qualifierSpecificity(q: ItemQualifierInfo): number {
  let score = 0;
  if (q.dogtagLevel !== null && q.dogtagLevel > 0) score++;
  if (q.minDurability !== null) score++;
  if (q.maxDurability !== null) score++;
  if (q.isEncoded) score++;
  return score;
}

/**
 * Aggregates task & hideout item requirements and allocates player stash inventory
 * according to `priorityMode` ("tasks_first" or "hideout_first"),
 * prioritizing Found-in-Raid commitments out of FIR stash first.
 */
export function buildItemAllocations(
  index: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  hideoutProgress: HideoutProgressResponseDto | null | undefined,
  options: ItemAllocationOptions = {}
): ItemAllocationResult {
  const priorityMode = options.priorityMode ?? "tasks_first";
  const sourceFilter = options.sourceFilter ?? "all";
  const pinnedOnly = options.pinnedOnly ?? false;
  const nextHideoutStageOnly = options.nextHideoutStageOnly ?? false;
  const pinnedHideoutTargets = options.pinnedHideoutTargets;

  interface GroupMeta {
    key: string;
    targetItemTpls: string[];
    targetItemLabels: string[];
    qualifiers: ItemQualifierInfo;
    fallbackText: string;
    commitments: ItemAllocationCommitment[];
  }

  const groupMetaByKey = new Map<string, GroupMeta>();

  const ensureGroup = (
    key: string,
    tpls: string[],
    labels: string[],
    qualifiers: ItemQualifierInfo,
    fallbackText: string
  ): GroupMeta => {
    let existing = groupMetaByKey.get(key);
    if (!existing) {
      existing = {
        key,
        targetItemTpls: tpls,
        targetItemLabels: labels,
        qualifiers,
        fallbackText,
        commitments: [],
      };
      groupMetaByKey.set(key, existing);
    } else if (existing.targetItemLabels.length === 0 && labels.length > 0) {
      existing.targetItemLabels = labels;
    }
    return existing;
  };

  // 1. Collect deduplicated task + optional repeatable task item commitments
  if (sourceFilter !== "hideout") {
    const taskReqs = collectDedupedTaskRequirements(index, statusMaps, options);
    for (const req of taskReqs) {
      const tpls = req.requirement.targetItemTpls.map((t) => t.trim()).filter(Boolean);
      const labels = (req.requirement.targetItemLabels ?? []).map((l) => l.trim()).filter(Boolean);
      const qualifiers: ItemQualifierInfo = {
        dogtagLevel: req.requirement.dogtagLevel ?? null,
        minDurability: req.requirement.minDurability ?? null,
        maxDurability: req.requirement.maxDurability ?? null,
        isEncoded: req.requirement.isEncoded === true,
      };

      const group = ensureGroup(req.signature, tpls, labels, qualifiers, req.conditionText);

      group.commitments.push({
        id: `${req.isRepeatable ? "repeatable" : "task"}|${req.taskId}|${req.signature}`,
        groupKey: req.signature,
        source: "task",
        tier: tierForTaskStatus(req.taskStatus),
        taskId: req.taskId,
        taskTitle: req.taskTitle,
        traderId: req.traderId,
        traderName: req.traderName,
        objectiveId: req.objectiveId,
        objectiveType: req.objectiveType,
        isKappaRequired: req.isKappaRequired,
        isNextHideoutStage: false,
        isRepeatable: req.isRepeatable,
        foundInRaid: req.foundInRaid,
        totalRequired: req.totalRequired,
        alreadyHandedOver: req.alreadyHandedOver,
        remainingNeeded: req.remainingNeeded,
        allocatedFromStash: 0,
        shortage: req.remainingNeeded,
        taskStatus: req.taskStatus,
      });
    }

    // 1b. Scan unfinished tasks' weaponAssembly objectives (Gunsmith weapons + required mod parts).
    // Note: requiredCategoryIds are intentionally excluded here because generic category IDs lack
    // weapon compatibility metadata and would falsely lock unrelated parts in stash.
    const ownedTplSet = new Set<string>();
    for (const stack of inventoryStacks ?? []) {
      const tpl = stack.templateId?.trim().toLowerCase();
      if (tpl && stack.count > 0) {
        ownedTplSet.add(tpl);
      }
    }

    const emptyQualifiers: ItemQualifierInfo = {
      dogtagLevel: null,
      minDurability: null,
      maxDurability: null,
      isEncoded: false,
    };

    for (const task of index.allTasks) {
      if (pinnedOnly && !options.pinnedTaskIds?.has(task.taskId)) {
        continue;
      }

      const taskStatus = getTaskStatus(task.taskId, statusMaps);
      if (taskStatus === TaskStatus.Success || isTaskFailedStatus(taskStatus)) {
        continue;
      }

      const flat =
        index.flattenedObjectivesByTaskId.get(task.taskId) ?? flattenObjectives(task.objectives);
      const completedSet = statusMaps?.completedConditionIdsByTaskId.get(task.taskId);
      const traderMeta = index.traderById.get(task.traderId);
      const traderName = traderMeta?.name ?? task.traderId;
      const taskTitle = getTaskDisplayTitle(task);
      const isKappaRequired = index.kappaRequiredIds.has(task.taskId);
      const tier = tierForTaskStatus(taskStatus);

      for (const { node: obj } of flat) {
        const spec = obj.weaponAssembly;
        if (!spec) {
          continue;
        }
        const live = statusMaps?.objectiveById.get(obj.objectiveId);
        const isComplete =
          live?.state === ObjectiveProgressState.Complete ||
          Boolean(obj.conditionId && completedSet?.has(obj.conditionId));
        if (isComplete) {
          continue;
        }

        const addWeaponAssemblyItem = (tpl: string, label: string, role: "base" | "part") => {
          const reqDto: TaskItemRequirementDto = {
            targetItemTpls: [tpl],
            targetItemLabels: [label],
            quantity: 1,
            foundInRaid: false,
            targetMatch: "AnyOf",
          };
          const sig = buildRequirementSignature(reqDto);
          const group = ensureGroup(
            sig,
            [tpl],
            [label],
            emptyQualifiers,
            obj.conditionText || label
          );
          group.commitments.push({
            id: `task|${task.taskId}|weaponAssembly|${obj.objectiveId}|${role}|${sig}`,
            groupKey: sig,
            source: "task",
            tier,
            taskId: task.taskId,
            taskTitle,
            traderId: task.traderId,
            traderName,
            objectiveId: obj.objectiveId,
            objectiveType: obj.taskType || "WeaponAssembly",
            isKappaRequired,
            isNextHideoutStage: false,
            isRepeatable: false,
            foundInRaid: false,
            totalRequired: 1,
            alreadyHandedOver: 0,
            remainingNeeded: 1,
            allocatedFromStash: 0,
            shortage: 1,
            taskStatus,
          });
        };

        // Base weapon: reserve 1 owned variant if present, otherwise the primary first variant
        const baseVariants: Array<{ tpl: string; label: string }> = [];
        const seenBaseLower = new Set<string>();
        const targetTpls = spec.targetItemTpls ?? [];
        for (let i = 0; i < targetTpls.length; i++) {
          const tpl = targetTpls[i]?.trim();
          const lower = tpl?.toLowerCase();
          if (tpl && lower && !seenBaseLower.has(lower)) {
            seenBaseLower.add(lower);
            const label = spec.targetItemLabels?.[i]?.trim() || tpl;
            baseVariants.push({ tpl, label });
          }
        }
        if (baseVariants.length === 1) {
          addWeaponAssemblyItem(baseVariants[0].tpl, baseVariants[0].label, "base");
        } else if (baseVariants.length > 1) {
          const chosenBase =
            baseVariants.find((v) => ownedTplSet.has(v.tpl.toLowerCase())) ?? baseVariants[0];
          addWeaponAssemblyItem(chosenBase.tpl, chosenBase.label, "base");
        }

        // Required mod parts: 1 non-FIR demand each
        const seenPartsLower = new Set<string>();
        const partTpls = spec.containsItemTpls ?? [];
        for (let i = 0; i < partTpls.length; i++) {
          const tpl = partTpls[i]?.trim();
          const lower = tpl?.toLowerCase();
          if (tpl && lower && !seenPartsLower.has(lower)) {
            seenPartsLower.add(lower);
            const label = spec.containsItemLabels?.[i]?.trim() || tpl;
            addWeaponAssemblyItem(tpl, label, "part");
          }
        }
      }
    }
  }

  // 2. Collect upcoming hideout item requirements
  if (sourceFilter !== "tasks") {
    for (const area of hideoutProgress?.areas ?? []) {
      const stages =
        area.upcomingStages && area.upcomingStages.length > 0
          ? area.upcomingStages
          : area.nextStage
            ? [area.nextStage]
            : [];

      for (let stageIdx = 0; stageIdx < stages.length; stageIdx++) {
        if (nextHideoutStageOnly && stageIdx !== 0) {
          continue;
        }
        const stage = stages[stageIdx];
        const pinKey = `${area.type}:${stage.level}`;
        if (pinnedOnly && !pinnedHideoutTargets?.has(pinKey)) {
          continue;
        }
        const isConstructingThisStage = area.isConstructing && stageIdx === 0;
        for (let reqIdx = 0; reqIdx < stage.requirements.length; reqIdx++) {
          const req = stage.requirements[reqIdx];
          if (
            req.kind.toLowerCase() !== "item" ||
            !req.templateId ||
            !req.required ||
            req.required <= 0
          ) {
            continue;
          }
          const tpl = req.templateId.trim();
          const sig = `Single|${qualifierKey({
            dogtagLevel: null,
            minDurability: null,
            maxDurability: null,
            isEncoded: false,
          })}|${tpl.toLowerCase()}`;

          const group = ensureGroup(
            sig,
            [tpl],
            [req.display || tpl],
            {
              dogtagLevel: null,
              minDurability: null,
              maxDurability: null,
              isEncoded: false,
            },
            req.display || tpl
          );

          const needed = isConstructingThisStage ? 0 : req.required;
          group.commitments.push({
            id: `hideout|${area.type}|${stage.level}|${reqIdx}`,
            groupKey: sig,
            source: "hideout",
            tier: "hideout",
            taskId: null,
            taskTitle: `${area.name} Lv.${stage.level}`,
            traderId: null,
            traderName: "Hideout",
            objectiveId: `hideout:${area.type}:${stage.level}:${reqIdx}`,
            objectiveType: "Hideout",
            isKappaRequired: false,
            isNextHideoutStage: stageIdx === 0,
            hideoutAreaType: area.type,
            hideoutStageLevel: stage.level,
            foundInRaid: req.requiresFoundInRaid,
            totalRequired: req.required,
            alreadyHandedOver: isConstructingThisStage ? req.required : 0,
            remainingNeeded: needed,
            allocatedFromStash: 0,
            shortage: needed,
            taskStatus: null,
          });
        }
      }
    }
  }

  // 3. Mutable inventory pool for greedy priority allocation
  const pool = (inventoryStacks ?? [])
    .filter((s) => s.count > 0 && s.templateId)
    .map((s, idx) => ({
      stack: s,
      remaining: s.count,
      idx,
    }));

  const tplSetByKey = new Map<string, Set<string>>();
  for (const [key, meta] of groupMetaByKey.entries()) {
    tplSetByKey.set(key, new Set(meta.targetItemTpls.map((t) => t.trim().toLowerCase())));
  }

  const allCommitments: Array<{ commitment: ItemAllocationCommitment; meta: GroupMeta }> = [];
  for (const meta of groupMetaByKey.values()) {
    for (const c of meta.commitments) {
      if (c.remainingNeeded > 0) {
        allCommitments.push({ commitment: c, meta });
      }
    }
  }

  allCommitments.sort((a, b) => {
    const tDiff = tierRank(a.commitment, priorityMode) - tierRank(b.commitment, priorityMode);
    if (tDiff !== 0) return tDiff;

    if (a.commitment.foundInRaid !== b.commitment.foundInRaid) {
      return a.commitment.foundInRaid ? -1 : 1;
    }

    const specDiff =
      qualifierSpecificity(b.meta.qualifiers) - qualifierSpecificity(a.meta.qualifiers);
    if (specDiff !== 0) return specDiff;

    const tplDiff = a.meta.targetItemTpls.length - b.meta.targetItemTpls.length;
    if (tplDiff !== 0) return tplDiff;

    if (a.commitment.isNextHideoutStage !== b.commitment.isNextHideoutStage) {
      return a.commitment.isNextHideoutStage ? -1 : 1;
    }

    return a.commitment.taskTitle.localeCompare(b.commitment.taskTitle);
  });

  for (const { commitment, meta } of allCommitments) {
    const tplSet = tplSetByKey.get(meta.key);
    if (!tplSet) continue;
    const candidates = pool.filter(
      (entry) =>
        entry.remaining > 0 &&
        stackMatchesQualifiers(tplSet, meta.qualifiers, entry.stack) &&
        (!commitment.foundInRaid || entry.stack.foundInRaid === true)
    );

    // If commitment does NOT require FIR, consume non-FIR stacks FIRST
    // so FIR stacks are preserved for downstream FIR commitments!
    candidates.sort((a, b) => {
      if (!commitment.foundInRaid && a.stack.foundInRaid !== b.stack.foundInRaid) {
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

    let need = commitment.remainingNeeded;
    let takenTotal = 0;
    for (const candidate of candidates) {
      if (need <= 0) break;
      const take = Math.min(need, candidate.remaining);
      candidate.remaining -= take;
      need -= take;
      takenTotal += take;
    }

    commitment.allocatedFromStash = takenTotal;
    commitment.shortage = Math.max(0, commitment.remainingNeeded - takenTotal);
  }

  // 4. Build final grouped projections
  const groups: ItemAllocationGroup[] = [];
  for (const meta of groupMetaByKey.values()) {
    const tplSet = tplSetByKey.get(meta.key);
    if (!tplSet) continue;
    let inStashTotal = 0;
    let inStashFir = 0;
    let equippedTotal = 0;
    let equippedFir = 0;
    for (const entry of pool) {
      if (stackMatchesQualifiers(tplSet, meta.qualifiers, entry.stack)) {
        inStashTotal += entry.stack.count;
        const eq = getStackEquippedCount(entry.stack);
        equippedTotal += eq;
        if (entry.stack.foundInRaid) {
          inStashFir += entry.stack.count;
          equippedFir += eq;
        }
      }
    }
    equippedTotal = Math.min(inStashTotal, equippedTotal);
    equippedFir = Math.min(inStashFir, equippedTotal, equippedFir);

    const sortedCommitments = [...meta.commitments].sort(
      (a, b) =>
        tierRank(a, priorityMode) - tierRank(b, priorityMode) ||
        a.taskTitle.localeCompare(b.taskTitle)
    );

    let totalNeeded = 0;
    let firNeeded = 0;
    let nonFirNeeded = 0;
    let taskNeeded = 0;
    let hideoutNeeded = 0;
    let allocatedTotal = 0;
    let shortageTotal = 0;
    let activeNeeded = 0;
    let activeAllocated = 0;
    let activeShortage = 0;

    for (const c of sortedCommitments) {
      totalNeeded += c.remainingNeeded;
      if (c.foundInRaid) firNeeded += c.remainingNeeded;
      else nonFirNeeded += c.remainingNeeded;
      if (c.source === "task") taskNeeded += c.remainingNeeded;
      else if (c.source === "hideout") hideoutNeeded += c.remainingNeeded;
      allocatedTotal += c.allocatedFromStash;
      shortageTotal += c.shortage;
      if (c.tier === "active") {
        activeNeeded += c.remainingNeeded;
        activeAllocated += c.allocatedFromStash;
        activeShortage += c.shortage;
      }
    }

    const isCurrency = meta.targetItemTpls.some((t) => CURRENCY_TEMPLATE_IDS.has(t.toLowerCase()));
    const isContended = taskNeeded > 0 && hideoutNeeded > 0 && shortageTotal > 0;

    groups.push({
      key: meta.key,
      title: resolveGroupTitle(meta.targetItemTpls, meta.targetItemLabels, meta.fallbackText),
      isCurrency,
      targetItemTpls: meta.targetItemTpls,
      targetItemLabels: meta.targetItemLabels,
      qualifiers: meta.qualifiers,
      hasFirRequirement: sortedCommitments.some((c) => c.foundInRaid && c.remainingNeeded > 0),
      hasKappaRequirement: sortedCommitments.some((c) => c.isKappaRequired),
      hasActiveRequirement: sortedCommitments.some(
        (c) => c.tier === "active" && c.remainingNeeded > 0
      ),
      hasTaskSource: sortedCommitments.some((c) => c.source === "task"),
      hasHideoutSource: sortedCommitments.some((c) => c.source === "hideout"),
      totalNeeded,
      firNeeded,
      nonFirNeeded,
      taskNeeded,
      hideoutNeeded,
      isContended,
      inStashTotal,
      inStashFir,
      equippedTotal,
      equippedFir,
      allocatedTotal,
      shortageTotal,
      activeNeeded,
      activeAllocated,
      activeShortage,
      commitments: sortedCommitments,
    });
  }

  groups.sort((a, b) => {
    if (a.isCurrency !== b.isCurrency) return a.isCurrency ? -1 : 1;
    if (b.shortageTotal !== a.shortageTotal) return b.shortageTotal - a.shortageTotal;
    return a.title.localeCompare(b.title);
  });

  return {
    groups,
    currencyGroups: groups.filter((g) => g.isCurrency),
    itemGroups: groups.filter((g) => !g.isCurrency),
  };
}

export function computeGunsmithReadiness(
  entry: Pick<GunsmithTaskEntry, "objectives">,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  categoryCounts: Readonly<Record<string, RequiredItemCategoryCountDto>> | null | undefined
): GunsmithReadinessResult {
  const stashTotalByTpl = new Map<string, number>();
  const equippedTotalByTpl = new Map<string, number>();
  for (const stack of inventoryStacks ?? []) {
    const tpl = stack.templateId?.trim().toLowerCase();
    if (!tpl || stack.count <= 0) continue;
    stashTotalByTpl.set(tpl, (stashTotalByTpl.get(tpl) ?? 0) + stack.count);
    const eq = getStackEquippedCount(stack);
    if (eq > 0) {
      equippedTotalByTpl.set(tpl, (equippedTotalByTpl.get(tpl) ?? 0) + eq);
    }
  }

  const categoryTotalById = new Map<string, number>();
  if (categoryCounts) {
    for (const [catId, counts] of Object.entries(categoryCounts)) {
      const key = catId.trim().toLowerCase();
      if (!key || !counts) continue;
      categoryTotalById.set(key, Math.max(0, counts.total ?? 0));
    }
  }

  const targetWeaponTpls: string[] = [];
  const seenWeaponLower = new Set<string>();
  const containsItemTpls: string[] = [];
  const seenContainsLower = new Set<string>();
  const requiredCategoryIds: string[] = [];
  const seenCategoryLower = new Set<string>();

  for (const obj of entry.objectives ?? []) {
    const spec = obj.weaponAssembly;
    if (!spec) continue;

    for (const rawTpl of spec.targetItemTpls ?? []) {
      const tpl = rawTpl.trim();
      const lower = tpl.toLowerCase();
      if (tpl && !seenWeaponLower.has(lower)) {
        seenWeaponLower.add(lower);
        targetWeaponTpls.push(tpl);
      }
    }

    for (const rawTpl of spec.containsItemTpls ?? []) {
      const tpl = rawTpl.trim();
      const lower = tpl.toLowerCase();
      if (tpl && !seenContainsLower.has(lower)) {
        seenContainsLower.add(lower);
        containsItemTpls.push(tpl);
      }
    }

    for (const rawCat of spec.requiredCategoryIds ?? []) {
      const catId = rawCat.trim();
      const lower = catId.toLowerCase();
      if (catId && !seenCategoryLower.has(lower)) {
        seenCategoryLower.add(lower);
        requiredCategoryIds.push(catId);
      }
    }
  }

  const partOwnedByTpl: Record<string, number> = {};
  const partEquippedByTpl: Record<string, number> = {};
  const categoryOwnedById: Record<string, number> = {};
  const items: GunsmithReadinessItem[] = [];
  let totalChecks = 0;
  let ownedCount = 0;
  let weaponOwned = false;
  let baseWeaponEquipped = 0;

  if (targetWeaponTpls.length > 0) {
    totalChecks++;
    for (const tpl of targetWeaponTpls) {
      const norm = tpl.toLowerCase();
      const count = stashTotalByTpl.get(norm) ?? 0;
      const eq = Math.min(count, equippedTotalByTpl.get(norm) ?? 0);
      partOwnedByTpl[tpl] = count;
      partEquippedByTpl[tpl] = eq;
      items.push({
        kind: "baseWeapon",
        tpl,
        ownedCount: count,
        equippedCount: eq,
      });
      if (count > 0) {
        weaponOwned = true;
      }
      baseWeaponEquipped += eq;
    }
    if (weaponOwned) {
      ownedCount++;
    }
  }

  for (const tpl of containsItemTpls) {
    const norm = tpl.toLowerCase();
    const count = stashTotalByTpl.get(norm) ?? 0;
    const eq = Math.min(count, equippedTotalByTpl.get(norm) ?? 0);
    partOwnedByTpl[tpl] = count;
    partEquippedByTpl[tpl] = eq;
    items.push({
      kind: "part",
      tpl,
      ownedCount: count,
      equippedCount: eq,
    });
    totalChecks++;
    if (count > 0) {
      ownedCount++;
    }
  }

  for (const catId of requiredCategoryIds) {
    const count = categoryTotalById.get(catId.toLowerCase()) ?? 0;
    categoryOwnedById[catId] = count;
    totalChecks++;
    if (count > 0) {
      ownedCount++;
    }
  }

  let status: "ready" | "partial" | "missing";
  if (totalChecks === 0 || ownedCount === 0) {
    status = "missing";
  } else if (ownedCount >= totalChecks) {
    status = "ready";
  } else {
    status = "partial";
  }

  return {
    status,
    ownedCount,
    totalChecks,
    weaponOwned,
    baseWeaponEquipped,
    partOwnedByTpl,
    partEquippedByTpl,
    categoryOwnedById,
    items,
  };
}
