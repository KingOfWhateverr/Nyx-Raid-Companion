import type {
  HideoutProgressResponseDto,
  QuestItemRequirementDto,
  RepeatableQuestDto,
  RequiredItemCategoryCountDto,
  RequiredItemInventoryStackDto,
} from "../types/api";
import { ObjectiveProgressState, QuestStatus } from "../types/api";
import {
  type BuiltQuestIndex,
  extractMapIdsFromRef,
  flattenObjectives,
  type GunsmithQuestEntry,
  getQuestDisplayTitle,
  getQuestStatus,
  isNonRaidMapId,
  isQuestActiveStatus,
  isQuestAvailableStatus,
  type LiveStatusMaps,
} from "./questIndex";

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
  source: "quest" | "hideout";
  tier: AllocationSourceTier;
  questId: string | null;
  questTitle: string;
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
  questStatus: QuestStatus | null;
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
  hasQuestSource: boolean;
  hasHideoutSource: boolean;
  totalNeeded: number;
  firNeeded: number;
  nonFirNeeded: number;
  questNeeded: number;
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
  priorityMode?: "quests_first" | "hideout_first";
  sourceFilter?: "all" | "quests" | "hideout";
  nextHideoutStageOnly?: boolean;
  includeRepeatables?: boolean;
  repeatableQuests?: readonly RepeatableQuestDto[];
  pinnedOnly?: boolean;
  pinnedQuestIds?: ReadonlySet<string>;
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

function buildRequirementSignature(req: QuestItemRequirementDto): string {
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
  requirement: QuestItemRequirementDto;
  isHandIn: boolean;
  isComplete: boolean;
  currentProgress: number;
  mapId?: string | null;
}

export interface PairedQuestRequirement {
  questId: string;
  questTitle: string;
  traderId: string;
  traderName: string;
  questStatus: QuestStatus;
  isKappaRequired: boolean;
  isRepeatable: boolean;
  signature: string;
  requirement: QuestItemRequirementDto;
  objectiveId: string;
  objectiveType: string;
  conditionText: string;
  foundInRaid: boolean;
  totalRequired: number;
  alreadyHandedOver: number;
  remainingNeeded: number;
  mapId: string | null;
}

export function pairObjectiveItemsForQuest(
  questId: string,
  questTitle: string,
  traderId: string,
  traderName: string,
  questStatus: QuestStatus,
  isKappaRequired: boolean,
  isRepeatable: boolean,
  rawItems: readonly RawObjectiveItemInput[]
): PairedQuestRequirement[] {
  const bySig = new Map<string, Array<RawObjectiveItemInput & { signature: string }>>();
  const seenObjectiveItemKeys = new Set<string>();

  for (const item of rawItems) {
    const req = item.requirement;
    if (
      !req ||
      req.isQuestItem === true ||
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

  const results: PairedQuestRequirement[] = [];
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
    if (questStatus === QuestStatus.Success) {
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
      questId,
      questTitle,
      traderId,
      traderName,
      questStatus,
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

export function collectDedupedQuestRequirements(
  index: BuiltQuestIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  options: ItemAllocationOptions,
  includeAvailableRepeatables = false
): PairedQuestRequirement[] {
  const results: PairedQuestRequirement[] = [];
  const pinnedOnly = options.pinnedOnly ?? false;
  const pinnedQuestIds = options.pinnedQuestIds;

  for (const quest of index.allQuests) {
    if (pinnedOnly && !pinnedQuestIds?.has(quest.questId)) {
      continue;
    }

    const questStatus = getQuestStatus(quest.questId, statusMaps);
    const flat =
      index.flattenedObjectivesByQuestId.get(quest.questId) ?? flattenObjectives(quest.objectives);
    const completedSet = statusMaps?.completedConditionIdsByQuestId.get(quest.questId);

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
          objectiveType: obj.questType || "",
          conditionText: obj.conditionText || "",
          requirement: req,
          isHandIn: isHandInObjectiveType(obj.questType),
          isComplete,
          currentProgress,
          mapId,
        });
      }
    }

    if (rawItems.length === 0) continue;

    const traderMeta = index.traderById.get(quest.traderId);
    results.push(
      ...pairObjectiveItemsForQuest(
        quest.questId,
        getQuestDisplayTitle(quest),
        quest.traderId,
        traderMeta?.name ?? quest.traderId,
        questStatus,
        index.kappaRequiredIds.has(quest.questId),
        false,
        rawItems
      )
    );
  }

  if (options.includeRepeatables !== false) {
    for (const rq of options.repeatableQuests ?? []) {
      const isIncluded =
        isQuestActiveStatus(rq.status) ||
        (includeAvailableRepeatables && isQuestAvailableStatus(rq.status));
      if (!isIncluded) {
        continue;
      }
      if (pinnedOnly && !pinnedQuestIds?.has(rq.questId)) {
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
      const paired = pairObjectiveItemsForQuest(
        rq.questId,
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

function tierForQuestStatus(status: QuestStatus): AllocationSourceTier {
  if (isQuestActiveStatus(status)) return "active";
  if (isQuestAvailableStatus(status)) return "available";
  return "locked";
}

function tierRank(
  commitment: Pick<ItemAllocationCommitment, "tier" | "isNextHideoutStage">,
  priorityMode: "quests_first" | "hideout_first"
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
 * Aggregates quest & hideout item requirements and allocates player stash inventory
 * according to `priorityMode` ("quests_first" or "hideout_first"),
 * prioritizing Found-in-Raid commitments out of FIR stash first.
 */
export function buildItemAllocations(
  index: BuiltQuestIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  hideoutProgress: HideoutProgressResponseDto | null | undefined,
  options: ItemAllocationOptions = {}
): ItemAllocationResult {
  const priorityMode = options.priorityMode ?? "quests_first";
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

  // 1. Collect deduplicated quest + optional repeatable quest item commitments
  if (sourceFilter !== "hideout") {
    const questReqs = collectDedupedQuestRequirements(index, statusMaps, options);
    for (const req of questReqs) {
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
        id: `${req.isRepeatable ? "repeatable" : "quest"}|${req.questId}|${req.signature}`,
        groupKey: req.signature,
        source: "quest",
        tier: tierForQuestStatus(req.questStatus),
        questId: req.questId,
        questTitle: req.questTitle,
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
        questStatus: req.questStatus,
      });
    }
  }

  // 2. Collect upcoming hideout item requirements
  if (sourceFilter !== "quests") {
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
            questId: null,
            questTitle: `${area.name} Lv.${stage.level}`,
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
            questStatus: null,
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

    return a.commitment.questTitle.localeCompare(b.commitment.questTitle);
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
        a.questTitle.localeCompare(b.questTitle)
    );

    let totalNeeded = 0;
    let firNeeded = 0;
    let nonFirNeeded = 0;
    let questNeeded = 0;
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
      if (c.source === "quest") questNeeded += c.remainingNeeded;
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
    const isContended = questNeeded > 0 && hideoutNeeded > 0 && shortageTotal > 0;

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
      hasQuestSource: sortedCommitments.some((c) => c.source === "quest"),
      hasHideoutSource: sortedCommitments.some((c) => c.source === "hideout"),
      totalNeeded,
      firNeeded,
      nonFirNeeded,
      questNeeded,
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
  entry: Pick<GunsmithQuestEntry, "objectives">,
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
