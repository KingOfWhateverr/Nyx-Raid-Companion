import type {
  HideoutProgressResponseDto,
  QuestBranchDto,
  QuestConditionNodeDto,
  QuestItemRequirementDto,
  RequiredItemInventoryStackDto,
} from "../types/api";
import { ObjectiveProgressState, QuestStatus } from "../types/api";
import {
  type BuiltQuestIndex,
  flattenObjectives,
  getQuestDisplayTitle,
  getQuestStatus,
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
  inStashTotal: number;
  inStashFir: number;
  allocatedTotal: number;
  shortageTotal: number;
  activeNeeded: number;
  activeAllocated: number;
  activeShortage: number;
  commitments: ItemAllocationCommitment[];
}

export interface ItemAllocationResult {
  groups: ItemAllocationGroup[];
  currencyGroups: ItemAllocationGroup[];
  itemGroups: ItemAllocationGroup[];
}

const CURRENCY_TEMPLATE_IDS = new Set([
  "5449016a4bdc2d6f028b456f", // Roubles
  "5696686a4bdc2da3298b456a", // Dollars
  "569668774bdc2da2298b4568", // Euros
  "59faff1d86f7746c51718c9c", // Physical Bitcoin
  "5d235b4d86f7742e017bc88a", // GP coin
]);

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

interface RawQuestObjectiveItem {
  quest: QuestBranchDto;
  objective: QuestConditionNodeDto;
  requirement: QuestItemRequirementDto;
  signature: string;
  isHandIn: boolean;
}

interface PairedQuestRequirement {
  quest: QuestBranchDto;
  signature: string;
  requirement: QuestItemRequirementDto;
  objectiveId: string;
  objectiveType: string;
  conditionText: string;
  foundInRaid: boolean;
  totalRequired: number;
  alreadyHandedOver: number;
  remainingNeeded: number;
}

function collectDedupedQuestRequirements(
  index: BuiltQuestIndex,
  statusMaps: LiveStatusMaps | null | undefined
): PairedQuestRequirement[] {
  const results: PairedQuestRequirement[] = [];

  for (const quest of index.allQuests) {
    const questStatus = getQuestStatus(quest.questId, statusMaps);
    const flat =
      index.flattenedObjectivesByQuestId.get(quest.questId) ?? flattenObjectives(quest.objectives);

    // Group objective item requirements by (questId, requirementSignature)
    const bySig = new Map<string, RawQuestObjectiveItem[]>();
    const seenObjectiveItemKeys = new Set<string>();

    for (const { node: obj } of flat) {
      for (const req of obj.requiredItems ?? []) {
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
        // Prevent duplicate condition nodes inside same objective
        const objItemKey = `${obj.objectiveId}|${obj.questType ?? ""}|${req.quantity}|${req.foundInRaid ? 1 : 0}|${sig}`;
        if (seenObjectiveItemKeys.has(objItemKey)) {
          continue;
        }
        seenObjectiveItemKeys.add(objItemKey);

        const list = bySig.get(sig) ?? [];
        list.push({
          quest,
          objective: obj,
          requirement: req,
          signature: sig,
          isHandIn: isHandInObjectiveType(obj.questType),
        });
        bySig.set(sig, list);
      }
    }

    for (const [signature, items] of bySig.entries()) {
      const handIns = items.filter((item) => item.isHandIn);
      const nonHandIns = items.filter((item) => !item.isHandIn);

      // Deduplicate paired FindItem + HandoverItem (or same-signature pairs):
      // Take max quantity across Find vs Handover rather than summing them!
      // Multiple distinct Handover objectives for the same item on the same quest still sum if separate handovers exist,
      // while paired Find + Handover collapses cleanly via max(findTotal, handInTotal).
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
          const live = statusMaps?.objectiveById.get(h.objective.objectiveId);
          const completedSet = statusMaps?.completedConditionIdsByQuestId.get(quest.questId);
          if (
            live?.state === ObjectiveProgressState.Complete ||
            (h.objective.conditionId && completedSet?.has(h.objective.conditionId))
          ) {
            alreadyHandedOver += h.requirement.quantity;
          } else if (live?.progress) {
            alreadyHandedOver += Math.min(
              h.requirement.quantity,
              Math.max(0, live.progress.current)
            );
          } else if (live?.quantity) {
            alreadyHandedOver += Math.min(
              h.requirement.quantity,
              Math.max(0, live.quantity.current)
            );
          }
        }
      } else {
        // Standalone FindItem / LeaveItem / PlaceBeacon with no paired Handover:
        // only consider satisfied if the objective itself is already marked Complete.
        let completedQty = 0;
        for (const nh of nonHandIns) {
          const live = statusMaps?.objectiveById.get(nh.objective.objectiveId);
          const completedSet = statusMaps?.completedConditionIdsByQuestId.get(quest.questId);
          if (
            live?.state === ObjectiveProgressState.Complete ||
            (nh.objective.conditionId && completedSet?.has(nh.objective.conditionId))
          ) {
            completedQty += nh.requirement.quantity;
          }
        }
        alreadyHandedOver = Math.min(totalRequired, completedQty);
      }

      const remainingNeeded = Math.max(0, totalRequired - alreadyHandedOver);
      const primary = handIns[0] ?? nonHandIns[0];
      const foundInRaid = items.some((i) => i.requirement.foundInRaid);

      results.push({
        quest,
        signature,
        requirement: primary.requirement,
        objectiveId: primary.objective.objectiveId,
        objectiveType: primary.objective.questType || "",
        conditionText: primary.objective.conditionText || "",
        foundInRaid,
        totalRequired,
        alreadyHandedOver,
        remainingNeeded,
      });
    }
  }

  return results;
}

function tierForQuestStatus(status: QuestStatus): AllocationSourceTier {
  if (isQuestActiveStatus(status)) return "active";
  if (isQuestAvailableStatus(status)) return "available";
  return "locked";
}

function tierRank(tier: AllocationSourceTier): number {
  switch (tier) {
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
 * across Active quests -> Available quests -> Locked quests -> Hideout upgrades,
 * prioritizing Found-in-Raid commitments out of FIR stash first.
 */
export function buildItemAllocations(
  index: BuiltQuestIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  hideoutProgress: HideoutProgressResponseDto | null | undefined
): ItemAllocationResult {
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

  // 1. Collect deduplicated quest item commitments
  const questReqs = collectDedupedQuestRequirements(index, statusMaps);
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
    const questStatus = getQuestStatus(req.quest.questId, statusMaps);
    const traderMeta = index.traderById.get(req.quest.traderId);

    group.commitments.push({
      id: `quest|${req.quest.questId}|${req.signature}`,
      groupKey: req.signature,
      source: "quest",
      tier: tierForQuestStatus(questStatus),
      questId: req.quest.questId,
      questTitle: getQuestDisplayTitle(req.quest),
      traderId: req.quest.traderId,
      traderName: traderMeta?.name ?? req.quest.traderId,
      objectiveId: req.objectiveId,
      objectiveType: req.objectiveType,
      isKappaRequired: index.kappaRequiredIds.has(req.quest.questId),
      isNextHideoutStage: false,
      foundInRaid: req.foundInRaid,
      totalRequired: req.totalRequired,
      alreadyHandedOver: req.alreadyHandedOver,
      remainingNeeded: req.remainingNeeded,
      allocatedFromStash: 0,
      shortage: req.remainingNeeded,
      questStatus,
    });
  }

  // 2. Collect upcoming hideout item requirements
  for (const area of hideoutProgress?.areas ?? []) {
    const stages =
      area.upcomingStages && area.upcomingStages.length > 0
        ? area.upcomingStages
        : area.nextStage
          ? [area.nextStage]
          : [];

    for (let stageIdx = 0; stageIdx < stages.length; stageIdx++) {
      const stage = stages[stageIdx];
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

  // 3. Mutable inventory pool for greedy priority allocation
  const pool = (inventoryStacks ?? [])
    .filter((s) => s.count > 0 && s.templateId)
    .map((s, idx) => ({
      stack: s,
      remaining: s.count,
      idx,
    }));

  // Precompute tpl sets for each group
  const tplSetByKey = new Map<string, Set<string>>();
  for (const [key, meta] of groupMetaByKey.entries()) {
    tplSetByKey.set(key, new Set(meta.targetItemTpls.map((t) => t.trim().toLowerCase())));
  }

  // Sort ALL outstanding commitments globally by priority:
  // Tier (Active < Available < Locked < Hideout)
  // -> FIR required BEFORE non-FIR (so FIR items cover FIR obligations first within same tier)
  // -> Higher qualifier specificity
  // -> Fewer target template variants (Single before AnyOf)
  // -> Next hideout stage / quest title
  const allCommitments: Array<{ commitment: ItemAllocationCommitment; meta: GroupMeta }> = [];
  for (const meta of groupMetaByKey.values()) {
    for (const c of meta.commitments) {
      if (c.remainingNeeded > 0) {
        allCommitments.push({ commitment: c, meta });
      }
    }
  }

  allCommitments.sort((a, b) => {
    const tDiff = tierRank(a.commitment.tier) - tierRank(b.commitment.tier);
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
    for (const entry of pool) {
      if (stackMatchesQualifiers(tplSet, meta.qualifiers, entry.stack)) {
        inStashTotal += entry.stack.count;
        if (entry.stack.foundInRaid) {
          inStashFir += entry.stack.count;
        }
      }
    }

    const sortedCommitments = [...meta.commitments].sort(
      (a, b) => tierRank(a.tier) - tierRank(b.tier) || a.questTitle.localeCompare(b.questTitle)
    );

    let totalNeeded = 0;
    let firNeeded = 0;
    let nonFirNeeded = 0;
    let allocatedTotal = 0;
    let shortageTotal = 0;
    let activeNeeded = 0;
    let activeAllocated = 0;
    let activeShortage = 0;

    for (const c of sortedCommitments) {
      totalNeeded += c.remainingNeeded;
      if (c.foundInRaid) firNeeded += c.remainingNeeded;
      else nonFirNeeded += c.remainingNeeded;
      allocatedTotal += c.allocatedFromStash;
      shortageTotal += c.shortage;
      if (c.tier === "active") {
        activeNeeded += c.remainingNeeded;
        activeAllocated += c.allocatedFromStash;
        activeShortage += c.shortage;
      }
    }

    const isCurrency = meta.targetItemTpls.some((t) => CURRENCY_TEMPLATE_IDS.has(t.toLowerCase()));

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
      inStashTotal,
      inStashFir,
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
