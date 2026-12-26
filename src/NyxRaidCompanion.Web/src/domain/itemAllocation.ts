import { getBcp47LocaleTag } from "../i18n";
import type {
  HideoutCraftRecipeDto,
  HideoutProgressResponseDto,
  RepeatableTaskDto,
  RequiredItemCategoryCountDto,
  RequiredItemInventoryStackDto,
  StoryIndexResponseDto,
  StoryStatusResponseDto,
  StoryStepLiveStatusDto,
  TaskBranchDto,
  TaskConditionNodeDto,
  TaskItemRequirementDto,
  TaskRaidConstraintsDto,
  TaskWeaponAssemblyRequirementDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import { BipartiteFlowSolver } from "./bipartiteFlow";
import { CURRENCY_TEMPLATE_IDS } from "./eftIds";
import { buildLowercaseRecordMap } from "./lookup";
import {
  type BuiltTaskIndex,
  extractMapIdsFromRef,
  flattenObjectives,
  type GunsmithTaskEntry,
  getTaskDisplayTitle,
  getTaskStatus,
  isInactiveBtrChoiceTask,
  isNonRaidMapId,
  isRepeatableTaskExpired,
  isTaskActiveStatus,
  isTaskAvailableStatus,
  isTaskFailedStatus,
  type LiveStatusMaps,
} from "./taskIndex";

export type AllocationSourceTier = "active" | "available" | "locked" | "hideout";

export type AllocationPriorityMode = "tasks_first" | "hideout_first" | "balanced";

export interface ItemQualifierInfo {
  dogtagLevel: number | null;
  minDurability: number | null;
  maxDurability: number | null;
  isEncoded: boolean;
}

export interface ItemAllocationCommitment {
  id: string;
  groupKey: string;
  source: "task" | "hideout" | "story";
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
  storyChapterId?: string | null;
  storyChapterName?: string | null;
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
  hasStorySource?: boolean;
  totalNeeded: number;
  firNeeded: number;
  nonFirNeeded: number;
  taskNeeded: number;
  hideoutNeeded: number;
  storyNeeded?: number;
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
  priorityMode?: AllocationPriorityMode;
  sourceFilter?: "all" | "tasks" | "hideout" | "story";
  nextHideoutStageOnly?: boolean;
  includeRepeatables?: boolean;
  repeatableTasks?: readonly RepeatableTaskDto[];
  includeStory?: boolean;
  storyIndex?: StoryIndexResponseDto | null;
  storyStatus?: StoryStatusResponseDto | null;
  currentTasksOnly?: boolean;
  /** Number of progression tiers / chain hops ahead to include (1 = next, 2 = +2 steps, 3 = +3 steps, undefined/4+ = all remaining). */
  lookaheadSteps?: number;
  traderStatusById?: ReadonlyMap<string, import("../types/api").TaskStatusTraderInfoDto>;
  playerLevel?: number | null;
  poolVariables?: Record<string, number> | null;
  pinnedOnly?: boolean;
  pinnedTaskIds?: ReadonlySet<string>;
  pinnedHideoutTargets?: ReadonlySet<string>;
  pinnedCraftIds?: ReadonlySet<string>;
  pinnedCraftRecipes?: readonly HideoutCraftRecipeDto[];
  nowSec?: number;
  nowUnix?: number;
}

export type BuildItemAllocationsInput = ItemAllocationOptions;

export interface ProtectedRaidConstraintDemand {
  signature: string;
  targetItemTpls: string[];
  targetItemLabels: string[];
  taskId: string;
  taskTitle: string;
  traderId: string;
  traderName: string;
  objectiveId: string;
  conditionText: string;
  tier: AllocationSourceTier;
  taskStatus: TaskStatus;
  isKappaRequired: boolean;
  isRepeatable: boolean;
}

// Keep every transitive AnyOf competitor together, including protected raid gear.
export function buildKeepVerdictContext(
  full: ItemAllocationResult,
  inventory: readonly RequiredItemInventoryStackDto[]
) {
  const groupsByTpl = new Map<string, ItemAllocationGroup[]>();
  const templates = (group: ItemAllocationGroup) =>
    group.targetItemTpls.map((t) => t.trim().toLowerCase());
  const gear = full.protectedGearGroups ?? [];
  for (const group of [...full.groups, ...gear]) {
    for (const tpl of templates(group)) {
      const bucket = groupsByTpl.get(tpl);
      if (bucket) bucket.push(group);
      else groupsByTpl.set(tpl, [group]);
    }
  }

  type Component = { allocation: ItemAllocationResult; stacks: RequiredItemInventoryStackDto[] };
  const byTpl = new Map<string, Component>();
  const byKey = new Map<string, Component>();
  for (const root of groupsByTpl.keys()) {
    if (byTpl.has(root)) continue;
    const component: Component = {
      allocation: { groups: [], itemGroups: [], currencyGroups: [], protectedGearGroups: [] },
      stacks: [],
    };
    const pending = new Set([root]);
    const visited = new Set<ItemAllocationGroup>();
    for (const tpl of pending) {
      byTpl.set(tpl, component);
      for (const group of groupsByTpl.get(tpl) ?? []) {
        if (visited.has(group)) continue;
        visited.add(group);
        for (const sibling of templates(group)) pending.add(sibling);
      }
    }
  }
  // Preserve original group and stack order for ties and linked names.
  for (const group of full.groups) {
    const component = byTpl.get(group.targetItemTpls[0]?.trim().toLowerCase());
    if (!component) continue;
    byKey.set(group.key, component);
    const result = component.allocation;
    result.groups.push(group);
    (group.isCurrency ? result.currencyGroups : result.itemGroups).push(group);
  }
  for (const group of gear) {
    byTpl
      .get(group.targetItemTpls[0]?.trim().toLowerCase())
      ?.allocation.protectedGearGroups?.push(group);
  }
  const stacksByTpl = new Map<string, RequiredItemInventoryStackDto[]>();
  for (const stack of inventory) {
    const tpl = stack.templateId.trim().toLowerCase();
    byTpl.get(tpl)?.stacks.push(stack);
    const bucket = stacksByTpl.get(tpl);
    if (bucket) bucket.push(stack);
    else stacksByTpl.set(tpl, [stack]);
  }
  return { byKey, stacksByTpl };
}

export interface ItemAllocationResult {
  groups: ItemAllocationGroup[];
  currencyGroups: ItemAllocationGroup[];
  itemGroups: ItemAllocationGroup[];
  protectedGearGroups?: ItemAllocationGroup[];
}

export interface GunsmithReadinessItem {
  kind: "baseWeapon" | "part";
  tpl: string;
  ownedCount: number;
  equippedCount: number;
  requiredCount?: number;
}

export interface GunsmithPartRowEvaluation {
  index: number;
  tpl: string;
  label: string;
  requiredCount: number;
  allocatedCount: number;
  allocatedEquippedCount: number;
  totalOwnedForTpl: number;
  satisfied: boolean;
}

export interface GunsmithCategoryRowEvaluation {
  index: number;
  categoryId: string;
  label: string;
  requiredCount: number;
  allocatedCount: number;
  totalOwnedForCategory: number;
  satisfied: boolean;
}

export interface GunsmithSpecRowEvaluationResult {
  partRows: GunsmithPartRowEvaluation[];
  categoryRows: GunsmithCategoryRowEvaluation[];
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
  partRowEvaluations?: GunsmithPartRowEvaluation[];
  categoryRowEvaluations?: GunsmithCategoryRowEvaluation[];
  partRowEvaluationsByObjectiveId?: Record<string, GunsmithPartRowEvaluation[]>;
  categoryRowEvaluationsByObjectiveId?: Record<string, GunsmithCategoryRowEvaluation[]>;
}

export type GunsmithTaskReadinessResult = GunsmithReadinessResult;

export function getStackEquippedCount(stack: RequiredItemInventoryStackDto): number {
  const raw = stack.equippedCount ?? 0;
  if (!Number.isFinite(raw) || raw <= 0 || stack.count <= 0) {
    return 0;
  }
  return Math.min(stack.count, raw);
}

export function isCurrencyTemplateId(tpl: string | null | undefined): boolean {
  const normalized = tpl?.trim().toLowerCase();
  return Boolean(normalized && CURRENCY_TEMPLATE_IDS.has(normalized));
}

export function isHandInObjectiveType(value: string | null | undefined): boolean {
  const lower = (value ?? "").trim().toLowerCase();
  return lower === "handoveritem" || lower === "itemhandover" || lower === "itemdelivery";
}

export function isAcquisitionObjectiveType(value: string | null | undefined): boolean {
  const lower = (value ?? "").trim().toLowerCase();
  return lower === "finditem" || lower === "collectitem";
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

function deriveFallbackMultiItemTitle(options: readonly string[]): string {
  const clean = Array.from(
    new Set(options.map((o) => stripVariantSuffix(o).trim()).filter(Boolean))
  );
  if (clean.length === 0) return "(Unknown item)";
  if (clean.some((l) => /\bushanka\b/i.test(l))) {
    return "Ushanka hats";
  }
  const lastWords = clean.map((l) => {
    const m = l.match(/([\p{L}\p{N}-]{3,})[)"']*$/u);
    return m ? m[1] : "";
  });
  if (lastWords[0] && lastWords.every((w) => w.toLowerCase() === lastWords[0].toLowerCase())) {
    const noun = lastWords[0];
    return noun.toLowerCase().endsWith("s") ? noun : `${noun}s`;
  }
  if (clean.length <= 3) {
    return clean.join(" / ");
  }
  return `${clean.slice(0, 2).join(" / ")} (+${clean.length - 2})`;
}

function resolveGroupTitle(tpls: string[], labels: string[], fallbackText: string): string {
  const options = labels.length === tpls.length && labels.length > 0 ? labels : tpls;
  if (options.length === 0) return "(Unknown item)";
  if (options.length === 1) return options[0];

  const shared = new Set(options.map((o) => stripVariantSuffix(o).toLowerCase()));
  if (shared.size === 1) {
    return stripVariantSuffix(options[0]);
  }
  if (fallbackText) {
    const simplified = simplifyConditionTitle(fallbackText)
      .replace(/\s+in\s+raid\s*$/i, "")
      .trim();
    if (simplified && !/^(?:the\s+)?items?$/i.test(simplified)) {
      return simplified;
    }
  }
  return deriveFallbackMultiItemTitle(options);
}

const TITLE_CASE_MINOR_WORDS = new Set([
  "a",
  "an",
  "and",
  "as",
  "at",
  "by",
  "for",
  "from",
  "in",
  "nor",
  "of",
  "on",
  "or",
  "per",
  "the",
  "to",
  "with",
]);

export function formatItemGroupTitle(
  group: Pick<ItemAllocationGroup, "title" | "targetItemTpls">,
  locale = "en"
): string {
  if (group.targetItemTpls.length <= 1) return group.title;
  const isEnglish = locale.toLowerCase().startsWith("en");
  if (!isEnglish) return group.title;
  const bcp47 = getBcp47LocaleTag(locale);
  let wordIndex = 0;
  return group.title.replace(
    /(^|[\s/-])(\p{L}[\p{L}\p{N}'"-]*)/gu,
    (_, separator, word: string) => {
      const idx = wordIndex++;
      if (idx > 0 && TITLE_CASE_MINOR_WORDS.has(word.toLowerCase())) {
        return separator + word.toLowerCase();
      }
      return separator + word[0].toLocaleUpperCase(bcp47) + word.slice(1);
    }
  );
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
  firNeeded?: number;
  nonFirNeeded?: number;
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

  const computeCompletedProgress = (
    entries: readonly RawObjectiveItemInput[],
    cap: number
  ): number => {
    if (cap <= 0) return 0;
    if (taskStatus === TaskStatus.Success) return cap;
    let done = 0;
    for (const entry of entries) {
      if (entry.isComplete) {
        done += entry.requirement.quantity;
      } else {
        done += Math.min(entry.requirement.quantity, Math.max(0, entry.currentProgress));
      }
    }
    return Math.min(cap, done);
  };

  const results: PairedTaskRequirement[] = [];

  const emitPaired = (
    signature: string,
    primary: RawObjectiveItemInput,
    foundInRaid: boolean,
    totalRequired: number,
    alreadyHandedOver: number,
    mapId: string | null
  ) => {
    if (totalRequired <= 0) return;
    const clampedHandedOver = Math.min(totalRequired, Math.max(0, alreadyHandedOver));
    const remainingNeeded = Math.max(0, totalRequired - clampedHandedOver);
    const requirement: TaskItemRequirementDto =
      primary.requirement.foundInRaid === foundInRaid
        ? primary.requirement
        : { ...primary.requirement, foundInRaid };

    results.push({
      taskId,
      taskTitle,
      traderId,
      traderName,
      taskStatus,
      isKappaRequired,
      isRepeatable,
      signature,
      requirement,
      objectiveId: primary.objectiveId,
      objectiveType: primary.objectiveType,
      conditionText: primary.conditionText,
      foundInRaid,
      totalRequired,
      alreadyHandedOver: clampedHandedOver,
      remainingNeeded,
      firNeeded: foundInRaid ? remainingNeeded : 0,
      nonFirNeeded: foundInRaid ? 0 : remainingNeeded,
      mapId,
    });
  };

  for (const [signature, items] of bySig.entries()) {
    const handIns = items.filter((item) => item.isHandIn);
    const acquisitions = items.filter(
      (item) => !item.isHandIn && isAcquisitionObjectiveType(item.objectiveType)
    );
    const standalones = items.filter(
      (item) => !item.isHandIn && !isAcquisitionObjectiveType(item.objectiveType)
    );

    // 1. Pair ONLY acquisition objectives (FindItem / CollectItem) with HandoverItem objectives,
    //    keeping separate FIR and non-FIR demands instead of promoting mixed demands to all-FIR.
    if (handIns.length > 0 || acquisitions.length > 0) {
      const firHandIns = handIns.filter((h) => h.requirement.foundInRaid);
      const nonFirHandIns = handIns.filter((h) => !h.requirement.foundInRaid);
      const firAcqs = acquisitions.filter((a) => a.requirement.foundInRaid);
      const nonFirAcqs = acquisitions.filter((a) => !a.requirement.foundInRaid);

      const firHandInTotal = firHandIns.reduce((s, h) => s + h.requirement.quantity, 0);
      const nonFirHandInTotal = nonFirHandIns.reduce((s, h) => s + h.requirement.quantity, 0);
      const handInTotal = firHandInTotal + nonFirHandInTotal;

      const firAcqTotal = firAcqs.reduce((s, a) => s + a.requirement.quantity, 0);
      const nonFirAcqTotal = nonFirAcqs.reduce((s, a) => s + a.requirement.quantity, 0);
      const acqTotal = firAcqTotal + nonFirAcqTotal;

      const pairedTotal =
        handIns.length > 0 && acquisitions.length > 0
          ? Math.max(handInTotal, acqTotal)
          : handIns.length > 0
            ? handInTotal
            : acqTotal;

      const unpairedAcqExcess = Math.max(0, pairedTotal - handInTotal);
      const firAcqExcess = Math.min(unpairedAcqExcess, Math.max(0, firAcqTotal - firHandInTotal));
      const firTotal = firHandInTotal + firAcqExcess;
      const nonFirTotal = Math.max(0, pairedTotal - firTotal);

      const pairGroupMapId =
        handIns.find((i) => i.mapId)?.mapId ?? acquisitions.find((i) => i.mapId)?.mapId ?? null;

      if (firTotal > 0) {
        const firDoneFromHandIn = computeCompletedProgress(firHandIns, firHandInTotal);
        const firDoneFromAcq =
          firAcqExcess > 0
            ? Math.max(0, computeCompletedProgress(firAcqs, firAcqTotal) - firHandInTotal)
            : 0;
        const primaryFir = firHandIns[0] ?? firAcqs[0] ?? handIns[0] ?? acquisitions[0];
        emitPaired(
          signature,
          primaryFir,
          true,
          firTotal,
          firDoneFromHandIn + Math.min(firAcqExcess, firDoneFromAcq),
          pairGroupMapId
        );
      }

      if (nonFirTotal > 0) {
        const nonFirAcqExcess = Math.max(0, nonFirTotal - nonFirHandInTotal);
        const nonFirDoneFromHandIn = computeCompletedProgress(nonFirHandIns, nonFirHandInTotal);
        const nonFirDoneFromAcq =
          nonFirAcqExcess > 0
            ? Math.max(
                0,
                computeCompletedProgress(
                  nonFirAcqs.length > 0 ? nonFirAcqs : acquisitions,
                  nonFirAcqs.length > 0 ? nonFirAcqTotal : acqTotal
                ) - nonFirHandInTotal
              )
            : 0;
        const primaryNonFir = nonFirHandIns[0] ?? nonFirAcqs[0] ?? handIns[0] ?? acquisitions[0];
        emitPaired(
          signature,
          primaryNonFir,
          false,
          nonFirTotal,
          nonFirDoneFromHandIn + Math.min(nonFirAcqExcess, nonFirDoneFromAcq),
          pairGroupMapId
        );
      }
    }

    // 2. Standalone objectives (Plant / PlaceBeacon / LeaveItemAtLocation / etc.) never collapse
    //    with HandoverItem objectives, and subtract both completed siblings and partial live progress.
    if (standalones.length > 0) {
      const firStandalones = standalones.filter((s) => s.requirement.foundInRaid);
      const nonFirStandalones = standalones.filter((s) => !s.requirement.foundInRaid);

      if (firStandalones.length > 0) {
        const total = firStandalones.reduce((s, x) => s + x.requirement.quantity, 0);
        const done = computeCompletedProgress(firStandalones, total);
        const mapId = firStandalones.find((x) => x.mapId)?.mapId ?? null;
        emitPaired(signature, firStandalones[0], true, total, done, mapId);
      }

      if (nonFirStandalones.length > 0) {
        const total = nonFirStandalones.reduce((s, x) => s + x.requirement.quantity, 0);
        const done = computeCompletedProgress(nonFirStandalones, total);
        const mapId = nonFirStandalones.find((x) => x.mapId)?.mapId ?? null;
        emitPaired(signature, nonFirStandalones[0], false, total, done, mapId);
      }
    }
  }

  return results;
}

export function collectTaskPairedRequirements(
  task: TaskBranchDto,
  index: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined
): PairedTaskRequirement[] {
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

  if (rawItems.length === 0) {
    return [];
  }

  const traderMeta = index.traderById.get(task.traderId);
  return pairObjectiveItemsForTask(
    task.taskId,
    getTaskDisplayTitle(task),
    task.traderId,
    traderMeta?.name ?? task.traderId,
    taskStatus,
    index.kappaRequiredIds.has(task.taskId),
    false,
    rawItems
  );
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
    if (isTaskFailedStatus(taskStatus)) {
      continue;
    }
    if (isInactiveBtrChoiceTask(task, index, statusMaps, pinnedTaskIds)) {
      continue;
    }

    const paired = collectTaskPairedRequirements(task, index, statusMaps);
    if (paired.length > 0) {
      results.push(...paired);
    }
  }

  if (options.includeRepeatables !== false) {
    const nowSec = options.nowSec ?? options.nowUnix;
    for (const rq of options.repeatableTasks ?? []) {
      if (isRepeatableTaskExpired(rq, nowSec)) {
        continue;
      }
      const isIncluded =
        isTaskActiveStatus(rq.status) ||
        (includeAvailableRepeatables && isTaskAvailableStatus(rq.status));
      if (!isIncluded || isTaskFailedStatus(rq.status)) {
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

export interface PairedStoryRequirement extends PairedTaskRequirement {
  chapterId: string;
  chapterName: string;
}

/**
 * Extracts active storyline step item requirements (Started / AvailableForFinish steps,
 * incomplete objectives with `requiredItems`) and pairs FindItem + HandoverItem entries.
 */
export function collectActiveStoryItemRequirements(
  storyIndex: StoryIndexResponseDto | null | undefined,
  storyStatus: StoryStatusResponseDto | null | undefined
): PairedStoryRequirement[] {
  if (!storyIndex || !storyStatus || !Array.isArray(storyIndex.chapters)) {
    return [];
  }

  const lowerStepStatuses = new Map<string, StoryStepLiveStatusDto>();
  if (storyStatus.stepStatuses && typeof storyStatus.stepStatuses === "object") {
    for (const [key, val] of Object.entries(storyStatus.stepStatuses)) {
      if (val) {
        lowerStepStatuses.set(key.trim().toLowerCase(), val);
      }
    }
  }

  const results: PairedStoryRequirement[] = [];
  const orderedChapters = [...storyIndex.chapters].sort((a, b) => a.order - b.order);

  for (const chapter of orderedChapters) {
    const orderedSteps = [...(chapter.steps ?? [])].sort((a, b) => a.order - b.order);
    for (const step of orderedSteps) {
      const live =
        storyStatus.stepStatuses?.[step.stepId] ??
        lowerStepStatuses.get(step.stepId.trim().toLowerCase());
      if (!live) continue;
      if (live.status !== TaskStatus.Started && live.status !== TaskStatus.AvailableForFinish) {
        continue;
      }

      const completedSet = new Set(
        (live.completedConditionIds ?? []).map((id) => id.trim().toLowerCase())
      );
      const conditionProgressByLower = buildLowercaseRecordMap(live.conditionProgress);
      const rawItems: RawObjectiveItemInput[] = [];

      for (const obj of step.objectives ?? []) {
        if (!obj.requiredItems || obj.requiredItems.length === 0) continue;
        const condLower = obj.conditionId.trim().toLowerCase();
        const isComplete = completedSet.has(condLower);
        const currentProgress = conditionProgressByLower.get(condLower)?.current ?? 0;
        const mapId =
          extractMapIdsFromRef(obj.map ?? step.map).find((id) => !isNonRaidMapId(id)) ?? null;

        for (const req of obj.requiredItems) {
          rawItems.push({
            objectiveId: obj.conditionId,
            objectiveType: obj.conditionType || "",
            conditionText: obj.text || "",
            requirement: req,
            isHandIn: isHandInObjectiveType(obj.conditionType),
            isComplete,
            currentProgress,
            mapId,
          });
        }
      }

      if (rawItems.length === 0) continue;

      const paired = pairObjectiveItemsForTask(
        step.stepId,
        step.title,
        step.traderId,
        step.traderName || chapter.name,
        live.status as TaskStatus,
        false,
        false,
        rawItems
      );

      for (const item of paired) {
        if (item.remainingNeeded > 0) {
          results.push({
            ...item,
            chapterId: chapter.chapterId,
            chapterName: chapter.name,
          });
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
  commitment: Pick<ItemAllocationCommitment, "tier" | "source" | "isNextHideoutStage">,
  priorityMode: AllocationPriorityMode
): number {
  if (priorityMode === "hideout_first") {
    if (commitment.source === "hideout") {
      if (commitment.tier === "active") return 0;
      return commitment.isNextHideoutStage ? 1 : 2;
    }
    switch (commitment.tier) {
      case "active":
        return 3;
      case "available":
        return 4;
      case "locked":
        return 5;
      case "hideout":
        return commitment.isNextHideoutStage ? 1 : 2;
    }
  }

  if (priorityMode === "balanced") {
    if (commitment.tier === "active") {
      return 0;
    }
    if (
      commitment.tier === "available" ||
      (commitment.source === "hideout" && commitment.isNextHideoutStage)
    ) {
      return 1;
    }
    return 2;
  }

  if (commitment.source === "hideout") {
    if (commitment.tier === "active") return 3;
    return commitment.isNextHideoutStage ? 4 : 5;
  }

  switch (commitment.tier) {
    case "active":
      return 0;
    case "available":
      return 1;
    case "locked":
      return 2;
    case "hideout":
      return commitment.isNextHideoutStage ? 4 : 5;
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

function pruneSupersetClauses(clauses: readonly (readonly string[])[]): string[][] {
  const unique: string[][] = [];
  const seenKeys = new Set<string>();
  for (const clause of clauses) {
    if (clause.length === 0) continue;
    const sortedKey = [...clause].sort().join(",");
    if (seenKeys.has(sortedKey)) continue;
    seenKeys.add(sortedKey);
    unique.push([...clause]);
  }
  unique.sort((a, b) => a.length - b.length);

  const minimal: string[][] = [];
  for (const candidate of unique) {
    const candSet = new Set(candidate);
    const isSuperset = minimal.some((smaller) => smaller.every((item) => candSet.has(item)));
    if (!isSuperset) {
      minimal.push(candidate);
    }
  }
  return minimal;
}

/**
 * Attempts to factor EFT's disjunctive normal form (DNF) gear constraint clauses
 * into independent AnyOf equipment slots when the clauses form an exact Cartesian
 * product (e.g. `[[A,C],[A,D],[B,C],[B,D]]` -> `[[A,B], [C,D]]`).
 * Returns `null` for irregular DNF sets so the caller falls back to picking the
 * best-satisfied single branch.
 */
function tryFactorCartesianSlots(clauses: readonly (readonly string[])[]): string[][] | null {
  if (clauses.length < 2) return null;
  const k = clauses[0].length;
  if (k < 2) return null;
  for (const c of clauses) {
    if (c.length !== k) return null;
  }

  const clauseKeySet = new Set(clauses.map((c) => [...c].sort().join(",")));
  const allItems = new Set<string>();
  for (const c of clauses) {
    for (const item of c) allItems.add(item);
  }

  const base = clauses[0];
  const slots: string[][] = [];
  const covered = new Set<string>();
  let expectedProduct = 1;

  for (let pos = 0; pos < k; pos++) {
    const slot: string[] = [];
    for (const candidateItem of allItems) {
      const substituted = [...base];
      substituted[pos] = candidateItem;
      const deduped = new Set(substituted);
      if (deduped.size !== k) continue;
      const key = Array.from(deduped).sort().join(",");
      if (clauseKeySet.has(key)) {
        slot.push(candidateItem);
      }
    }
    if (slot.length === 0) return null;
    for (const item of slot) {
      if (covered.has(item)) return null;
      covered.add(item);
    }
    slots.push(slot);
    expectedProduct *= slot.length;
    if (expectedProduct > clauses.length) return null;
  }

  if (covered.size !== allItems.size || expectedProduct !== clauses.length) {
    return null;
  }

  const slotSets = slots.map((s) => new Set(s));
  for (const clause of clauses) {
    for (const sSet of slotSets) {
      let hits = 0;
      for (const item of clause) {
        if (sSet.has(item)) hits++;
      }
      if (hits !== 1) return null;
    }
  }

  return slots;
}

function decomposePositiveDnfConstraintGroups(
  rawGroups: readonly (readonly string[])[] | null | undefined,
  rawLabelGroups: readonly (readonly string[])[] | null | undefined,
  ownedCountByLowerTpl?: ReadonlyMap<string, number>
): Array<{ tpls: string[]; labels: string[] }> {
  if (!rawGroups || rawGroups.length === 0) {
    return [];
  }

  const metaByLower = new Map<string, { tpl: string; label: string }>();
  const rawClauses: string[][] = [];

  for (let gIdx = 0; gIdx < rawGroups.length; gIdx++) {
    const group = rawGroups[gIdx];
    if (!group || group.length === 0) continue;
    const labelGroup = rawLabelGroups?.[gIdx];
    const clause: string[] = [];
    const seenInClause = new Set<string>();

    for (let i = 0; i < group.length; i++) {
      const tpl = group[i]?.trim();
      const lower = tpl?.toLowerCase();
      if (!tpl || !lower) continue;
      const label = labelGroup?.[i]?.trim() || tpl;
      if (!metaByLower.has(lower)) {
        metaByLower.set(lower, { tpl, label });
      }
      if (!seenInClause.has(lower)) {
        seenInClause.add(lower);
        clause.push(lower);
      }
    }

    if (clause.length > 0) {
      rawClauses.push(clause);
    }
  }

  const clauses = pruneSupersetClauses(rawClauses);
  if (clauses.length === 0) {
    return [];
  }

  const toSlot = (lowers: readonly string[]): { tpls: string[]; labels: string[] } => {
    const tpls: string[] = [];
    const labels: string[] = [];
    for (const lower of lowers) {
      const meta = metaByLower.get(lower);
      if (meta) {
        tpls.push(meta.tpl);
        labels.push(meta.label);
      }
    }
    return { tpls, labels };
  };

  if (clauses.length === 1) {
    return clauses[0].map((lower) => toSlot([lower]));
  }

  if (clauses.every((c) => c.length === 1)) {
    return [toSlot(clauses.map((c) => c[0]))];
  }

  // Factor out common required templates shared across every disjunctive branch
  const common = clauses[0].filter((lower) => clauses.every((c) => c.includes(lower)));
  const out: Array<{ tpls: string[]; labels: string[] }> = [];
  for (const lower of common) {
    out.push(toSlot([lower]));
  }

  const commonSet = new Set(common);
  const stripped = clauses.map((c) => c.filter((lower) => !commonSet.has(lower)));
  if (stripped.some((c) => c.length === 0)) {
    return out;
  }

  const remaining = pruneSupersetClauses(stripped);
  if (remaining.length === 0) {
    return out;
  }
  if (remaining.length === 1) {
    for (const lower of remaining[0]) {
      out.push(toSlot([lower]));
    }
    return out;
  }
  if (remaining.every((c) => c.length === 1)) {
    out.push(toSlot(remaining.map((c) => c[0])));
    return out;
  }

  const cartesianSlots = tryFactorCartesianSlots(remaining);
  if (cartesianSlots) {
    for (const slot of cartesianSlots) {
      out.push(toSlot(slot));
    }
    return out;
  }

  // Irregular multi-item DNF (e.g. [[vest, ushanka], [rigAlt]]): select the best-satisfied
  // branch deterministically (100% owned first, else highest owned count, else fewest missing, else canonical index 0).
  let bestClause = remaining[0];
  let bestFullyOwned = false;
  let bestOwnedCount = -1;
  let bestMissingCount = Number.MAX_SAFE_INTEGER;

  for (const clause of remaining) {
    let ownedInClause = 0;
    for (const lower of clause) {
      if ((ownedCountByLowerTpl?.get(lower) ?? 0) > 0) {
        ownedInClause++;
      }
    }
    const fullyOwned = ownedInClause === clause.length;
    const missingCount = clause.length - ownedInClause;
    const isBetter =
      (fullyOwned && !bestFullyOwned) ||
      (fullyOwned === bestFullyOwned &&
        (ownedInClause > bestOwnedCount ||
          (ownedInClause === bestOwnedCount && missingCount < bestMissingCount)));
    if (isBetter) {
      bestClause = clause;
      bestFullyOwned = fullyOwned;
      bestOwnedCount = ownedInClause;
      bestMissingCount = missingCount;
    }
  }

  for (const lower of bestClause) {
    out.push(toSlot([lower]));
  }
  return out;
}

function extractPositiveRaidConstraintSlots(
  rc: TaskRaidConstraintsDto | null | undefined,
  ownedCountByLowerTpl?: ReadonlyMap<string, number>
): Array<{ tpls: string[]; labels: string[] }> {
  if (!rc) {
    return [];
  }
  const slots: Array<{ tpls: string[]; labels: string[] }> = [];

  if (rc.weaponTpls && rc.weaponTpls.length > 0) {
    const tpls: string[] = [];
    const labels: string[] = [];
    const seen = new Set<string>();
    for (let i = 0; i < rc.weaponTpls.length; i++) {
      const tpl = rc.weaponTpls[i]?.trim();
      const lower = tpl?.toLowerCase();
      if (!tpl || !lower || seen.has(lower)) continue;
      seen.add(lower);
      tpls.push(tpl);
      labels.push(rc.weaponLabels?.[i]?.trim() || tpl);
    }
    if (tpls.length > 0) {
      slots.push({ tpls, labels });
    }
  }

  // Only positive required groups (weaponModGroups & equipmentGroups) are protected;
  // negated/forbidden groups (weaponModExclusiveGroups & equipmentExclusiveGroups) are intentionally excluded!
  slots.push(
    ...decomposePositiveDnfConstraintGroups(
      rc.weaponModGroups,
      rc.weaponModGroupLabels,
      ownedCountByLowerTpl
    )
  );
  slots.push(
    ...decomposePositiveDnfConstraintGroups(
      rc.equipmentGroups,
      rc.equipmentGroupLabels,
      ownedCountByLowerTpl
    )
  );

  return slots;
}

export function collectProtectedRaidConstraintDemands(
  index: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  options: ItemAllocationOptions = {},
  inventoryStacks?: readonly RequiredItemInventoryStackDto[] | null
): ProtectedRaidConstraintDemand[] {
  if (options.sourceFilter === "hideout" || options.sourceFilter === "story") {
    return [];
  }

  const ownedCountByLowerTpl = new Map<string, number>();
  for (const stack of inventoryStacks ?? []) {
    const lower = stack.templateId?.trim().toLowerCase();
    if (lower && stack.count > 0) {
      ownedCountByLowerTpl.set(lower, (ownedCountByLowerTpl.get(lower) ?? 0) + stack.count);
    }
  }

  const pinnedOnly = options.pinnedOnly ?? false;
  const pinnedTaskIds = options.pinnedTaskIds;
  const priorityMode = options.priorityMode ?? "tasks_first";
  const bySignature = new Map<string, ProtectedRaidConstraintDemand>();

  const recordSlot = (params: {
    tpls: string[];
    labels: string[];
    taskId: string;
    taskTitle: string;
    traderId: string;
    traderName: string;
    objectiveId: string;
    conditionText: string;
    tier: AllocationSourceTier;
    taskStatus: TaskStatus;
    isKappaRequired: boolean;
    isRepeatable: boolean;
  }) => {
    if (params.tpls.length === 0) return;
    const reqDto: TaskItemRequirementDto = {
      targetItemTpls: params.tpls,
      targetItemLabels: params.labels,
      quantity: 1,
      foundInRaid: false,
      targetMatch: params.tpls.length > 1 ? "AnyOf" : "Single",
    };
    const sig = buildRequirementSignature(reqDto);
    const candidate: ProtectedRaidConstraintDemand = {
      signature: sig,
      targetItemTpls: params.tpls,
      targetItemLabels: params.labels,
      taskId: params.taskId,
      taskTitle: params.taskTitle,
      traderId: params.traderId,
      traderName: params.traderName,
      objectiveId: params.objectiveId,
      conditionText: params.conditionText,
      tier: params.tier,
      taskStatus: params.taskStatus,
      isKappaRequired: params.isKappaRequired,
      isRepeatable: params.isRepeatable,
    };

    const existing = bySignature.get(sig);
    if (!existing) {
      bySignature.set(sig, candidate);
      return;
    }

    const existingRank = tierRank(
      { tier: existing.tier, source: "task", isNextHideoutStage: false },
      priorityMode
    );
    const candidateRank = tierRank(
      { tier: candidate.tier, source: "task", isNextHideoutStage: false },
      priorityMode
    );
    if (
      candidateRank < existingRank ||
      (candidateRank === existingRank && candidate.isKappaRequired && !existing.isKappaRequired)
    ) {
      bySignature.set(sig, candidate);
    }
  };

  for (const task of index.allTasks) {
    if (pinnedOnly && !pinnedTaskIds?.has(task.taskId)) {
      continue;
    }
    const taskStatus = getTaskStatus(task.taskId, statusMaps);
    if (taskStatus === TaskStatus.Success || isTaskFailedStatus(taskStatus)) {
      continue;
    }
    if (isInactiveBtrChoiceTask(task, index, statusMaps, pinnedTaskIds)) {
      continue;
    }

    const completedSet = statusMaps?.completedConditionIdsByTaskId.get(task.taskId);
    const traderMeta = index.traderById.get(task.traderId);
    const traderName = traderMeta?.name ?? task.traderId;
    const taskTitle = getTaskDisplayTitle(task);
    const isKappaRequired = index.kappaRequiredIds.has(task.taskId);
    const tier = tierForTaskStatus(taskStatus);

    const visitObjectiveNode = (node: TaskConditionNodeDto) => {
      const live = statusMaps?.objectiveById.get(node.objectiveId);
      const isComplete =
        live?.state === ObjectiveProgressState.Complete ||
        Boolean(node.conditionId && completedSet?.has(node.conditionId));
      if (isComplete) {
        return;
      }

      if (node.raidConstraints) {
        const slots = extractPositiveRaidConstraintSlots(
          node.raidConstraints,
          ownedCountByLowerTpl
        );
        for (const slot of slots) {
          recordSlot({
            tpls: slot.tpls,
            labels: slot.labels,
            taskId: task.taskId,
            taskTitle,
            traderId: task.traderId,
            traderName,
            objectiveId: node.objectiveId,
            conditionText: node.conditionText || slot.labels.join(" / "),
            tier,
            taskStatus,
            isKappaRequired,
            isRepeatable: false,
          });
        }
      }

      for (const child of node.children ?? []) {
        visitObjectiveNode(child);
      }
    };

    for (const root of task.objectives ?? []) {
      visitObjectiveNode(root);
    }
  }

  if (options.includeRepeatables !== false) {
    const nowSec = options.nowSec ?? options.nowUnix;
    for (const rq of options.repeatableTasks ?? []) {
      if (isRepeatableTaskExpired(rq, nowSec)) {
        continue;
      }
      if (!isTaskActiveStatus(rq.status) || isTaskFailedStatus(rq.status)) {
        continue;
      }
      if (pinnedOnly && !pinnedTaskIds?.has(rq.taskId)) {
        continue;
      }

      const traderName = rq.traderName || (index.traderById.get(rq.traderId)?.name ?? rq.traderId);
      const tier = tierForTaskStatus(rq.status);

      for (const obj of rq.objectives ?? []) {
        const isComplete =
          obj.state === ObjectiveProgressState.Complete ||
          (obj.requiredCount > 0 && obj.currentCount >= obj.requiredCount);
        if (isComplete || !obj.raidConstraints) {
          continue;
        }
        const slots = extractPositiveRaidConstraintSlots(obj.raidConstraints, ownedCountByLowerTpl);
        for (const slot of slots) {
          recordSlot({
            tpls: slot.tpls,
            labels: slot.labels,
            taskId: rq.taskId,
            taskTitle: rq.title,
            traderId: rq.traderId,
            traderName,
            objectiveId: obj.objectiveId,
            conditionText: obj.text || slot.labels.join(" / "),
            tier,
            taskStatus: rq.status,
            isKappaRequired: false,
            isRepeatable: true,
          });
        }
      }
    }
  }

  return Array.from(bySignature.values());
}

export function collectProtectedRaidConstraintGroups(
  index: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  inventoryStacks?: readonly RequiredItemInventoryStackDto[] | null,
  options: ItemAllocationOptions = {}
): ItemAllocationGroup[] {
  const demands = collectProtectedRaidConstraintDemands(
    index,
    statusMaps,
    options,
    inventoryStacks
  );
  if (demands.length === 0) {
    return [];
  }

  const emptyQualifiers: ItemQualifierInfo = {
    dogtagLevel: null,
    minDurability: null,
    maxDurability: null,
    isEncoded: false,
  };

  return demands.map((d) => {
    const key = `RaidConstraint|${d.signature}`;
    const commitment: ItemAllocationCommitment = {
      id: `raidConstraint|${d.taskId}|${d.objectiveId}|${d.signature}`,
      groupKey: key,
      source: "task",
      tier: d.tier,
      taskId: d.taskId,
      taskTitle: d.taskTitle,
      traderId: d.traderId,
      traderName: d.traderName,
      objectiveId: d.objectiveId,
      objectiveType: "RaidConstraint",
      isKappaRequired: d.isKappaRequired,
      isNextHideoutStage: false,
      isRepeatable: d.isRepeatable,
      foundInRaid: false,
      totalRequired: 1,
      alreadyHandedOver: 0,
      remainingNeeded: 1,
      allocatedFromStash: 0,
      shortage: 1,
      taskStatus: d.taskStatus,
    };

    return {
      key,
      title: resolveGroupTitle(d.targetItemTpls, d.targetItemLabels, d.conditionText),
      isCurrency: d.targetItemTpls.some((t) => CURRENCY_TEMPLATE_IDS.has(t.toLowerCase())),
      targetItemTpls: d.targetItemTpls,
      targetItemLabels: d.targetItemLabels,
      qualifiers: emptyQualifiers,
      hasFirRequirement: false,
      hasKappaRequirement: d.isKappaRequired,
      hasActiveRequirement: d.tier === "active",
      hasTaskSource: true,
      hasHideoutSource: false,
      totalNeeded: 1,
      firNeeded: 0,
      nonFirNeeded: 1,
      taskNeeded: 1,
      hideoutNeeded: 0,
      isContended: false,
      inStashTotal: 0,
      inStashFir: 0,
      equippedTotal: 0,
      equippedFir: 0,
      allocatedTotal: 0,
      shortageTotal: 1,
      activeNeeded: d.tier === "active" ? 1 : 0,
      activeAllocated: 0,
      activeShortage: d.tier === "active" ? 1 : 0,
      commitments: [commitment],
    };
  });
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
  if (sourceFilter !== "hideout" && sourceFilter !== "story") {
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
        id: `${req.isRepeatable ? "repeatable" : "task"}|${req.taskId}|${req.objectiveId}|${req.foundInRaid ? "fir" : "any"}|${req.signature}`,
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
      if (isInactiveBtrChoiceTask(task, index, statusMaps, options.pinnedTaskIds)) {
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

        const addWeaponAssemblyCommitment = (
          tpls: string[],
          labels: string[],
          role: "base" | "part",
          quantity: number
        ) => {
          if (tpls.length === 0 || quantity <= 0) return;
          const reqDto: TaskItemRequirementDto = {
            targetItemTpls: tpls,
            targetItemLabels: labels,
            quantity,
            foundInRaid: false,
            targetMatch: "AnyOf",
          };
          const sig = buildRequirementSignature(reqDto);
          const group = ensureGroup(
            sig,
            tpls,
            labels,
            emptyQualifiers,
            obj.conditionText || labels.join(" / ")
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
            totalRequired: quantity,
            alreadyHandedOver: 0,
            remainingNeeded: quantity,
            allocatedFromStash: 0,
            shortage: quantity,
            taskStatus,
          });
        };

        // Base weapon: emit Single when 1 weapon accepted, or AnyOf across all accepted base weapons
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
        if (baseVariants.length > 0) {
          addWeaponAssemblyCommitment(
            baseVariants.map((v) => v.tpl),
            baseVariants.map((v) => v.label),
            "base",
            1
          );
        }

        // Required mod parts: count actual occurrences per template ID so presets requiring 2x of the same mount demand 2 units
        const partCountByLower = new Map<string, { tpl: string; label: string; count: number }>();
        const partTpls = spec.containsItemTpls ?? [];
        for (let i = 0; i < partTpls.length; i++) {
          const tpl = partTpls[i]?.trim();
          const lower = tpl?.toLowerCase();
          if (!tpl || !lower) continue;
          const label = spec.containsItemLabels?.[i]?.trim() || tpl;
          const existing = partCountByLower.get(lower);
          if (existing) {
            existing.count += 1;
          } else {
            partCountByLower.set(lower, { tpl, label, count: 1 });
          }
        }
        for (const part of partCountByLower.values()) {
          addWeaponAssemblyCommitment([part.tpl], [part.label], "part", part.count);
        }
      }
    }
  }

  // Hidden locked tasks must not reserve stock ahead of visible hideout upgrades.
  // Lookahead step progression:
  //   1 (Next): Active + Available + Pinned + 1-hop chain follow-ups + imminent waves in unlocked
  //             traders' current LL pool (waveThreshold <= poolDone + 2, minLevel <= playerLevel + 2).
  //   2 (+2 Steps): Step 1 + 2-hop chain follow-ups + all remaining waves in current unlocked LL pools.
  //   3 (+3 Steps): Step 2 + 3-hop chain follow-ups + next Trader LL pool (loyaltyLevel <= currentLL + 1).
  //   4+ / undefined (Max): All remaining uncompleted tasks.
  const effectiveLookaheadSteps =
    options.lookaheadSteps !== undefined
      ? options.lookaheadSteps
      : options.currentTasksOnly
        ? 1
        : undefined;
  if (effectiveLookaheadSteps !== undefined && effectiveLookaheadSteps < 4) {
    const steps = Math.max(1, Math.floor(effectiveLookaheadSteps));
    const activeOrAvailableTaskIds = new Set<string>();
    const currentTierLookaheadIds = new Set<string>();
    const completedByPoolId = new Map<string, number>();

    for (const task of index.allTasks) {
      const st = getTaskStatus(task.taskId, statusMaps);
      if (isTaskActiveStatus(st) || isTaskAvailableStatus(st)) {
        activeOrAvailableTaskIds.add(task.taskId);
        continue;
      }
      if (st === TaskStatus.Success) {
        const pool = task.questPool;
        if (pool && pool.isMember !== false) {
          completedByPoolId.set(pool.poolId, (completedByPoolId.get(pool.poolId) ?? 0) + 1);
        }
      }
    }

    const getPoolDone = (poolId: string): number =>
      Math.max(options.poolVariables?.[poolId] ?? 0, completedByPoolId.get(poolId) ?? 0);

    for (const task of index.allTasks) {
      if (activeOrAvailableTaskIds.has(task.taskId)) continue;
      const st = getTaskStatus(task.taskId, statusMaps);
      if (st === TaskStatus.Success) continue;

      const pool = task.questPool;
      if (!pool || pool.isMember === false || !options.traderStatusById) continue;

      const traderInfo = options.traderStatusById.get(pool.traderId);
      if (!traderInfo?.unlocked || traderInfo.disabled) continue;

      const currentLL = Math.max(1, traderInfo.loyaltyLevel);
      if (steps === 1) {
        if (pool.loyaltyLevel > currentLL) continue;
        if (pool.waveThreshold > getPoolDone(pool.poolId) + 2) continue;
        if (
          options.playerLevel != null &&
          task.minLevel != null &&
          task.minLevel > options.playerLevel + 2
        ) {
          continue;
        }
        currentTierLookaheadIds.add(task.taskId);
      } else if (steps === 2) {
        if (pool.loyaltyLevel <= currentLL) {
          currentTierLookaheadIds.add(task.taskId);
        }
      } else {
        // Step 3: include next Loyalty Tier pool
        if (pool.loyaltyLevel <= currentLL + 1) {
          currentTierLookaheadIds.add(task.taskId);
        }
      }
    }

    // N-hop follow-ups for linear Quest -> Quest chains and specialist traders.
    if (options.traderStatusById && activeOrAvailableTaskIds.size > 0) {
      let frontier = new Set<string>(activeOrAvailableTaskIds);
      for (let hop = 0; hop < steps && frontier.size > 0; hop++) {
        const nextFrontier = new Set<string>();
        for (const task of index.allTasks) {
          if (
            currentTierLookaheadIds.has(task.taskId) ||
            activeOrAvailableTaskIds.has(task.taskId)
          ) {
            continue;
          }
          const st = getTaskStatus(task.taskId, statusMaps);
          if (st === TaskStatus.Success) continue;
          const traderInfo = options.traderStatusById.get(task.traderId);
          if (traderInfo && (!traderInfo.unlocked || traderInfo.disabled)) continue;
          const hasFrontierPrereq =
            (task.prerequisiteTaskIds ?? []).some((pid) => frontier.has(pid)) ||
            (task.unlockedBy ?? []).some((link) => frontier.has(link.sourceTaskId));
          if (hasFrontierPrereq) {
            currentTierLookaheadIds.add(task.taskId);
            nextFrontier.add(task.taskId);
          }
        }
        frontier = nextFrontier;
      }
    }

    for (const [key, meta] of groupMetaByKey) {
      meta.commitments = meta.commitments.filter(
        (c) =>
          c.tier === "active" ||
          c.tier === "available" ||
          (c.taskId !== null &&
            c.taskStatus !== TaskStatus.Success &&
            (Boolean(options.pinnedTaskIds?.has(c.taskId)) ||
              currentTierLookaheadIds.has(c.taskId)))
      );
      if (!meta.commitments.length) groupMetaByKey.delete(key);
    }
  }

  // 2. Collect upcoming hideout item requirements & pinned craft commitments
  if (sourceFilter !== "tasks" && sourceFilter !== "story") {
    const emptyHideoutQualifiers: ItemQualifierInfo = {
      dogtagLevel: null,
      minDurability: null,
      maxDurability: null,
      isEncoded: false,
    };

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
        const isImmediateNextStage = stage.level === area.currentLevel + 1;
        const isConstructingThisStage = Boolean(area.isConstructing && isImmediateNextStage);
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
          const sig = `Single|${qualifierKey(emptyHideoutQualifiers)}|${tpl.toLowerCase()}`;

          const group = ensureGroup(
            sig,
            [tpl],
            [req.display || tpl],
            emptyHideoutQualifiers,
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
            isNextHideoutStage: isImmediateNextStage || stageIdx === 0,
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

    // 2b. Pinned craft commitments: consumables additive per craft, reusable tools deduplicated via Math.max per template ID
    const resolvedPinnedCrafts: HideoutCraftRecipeDto[] = [];
    const seenPinnedRecipeIds = new Set<string>();
    const pushPinnedRecipe = (recipe: HideoutCraftRecipeDto) => {
      const idKey = recipe.recipeId?.trim().toLowerCase();
      if (!idKey || seenPinnedRecipeIds.has(idKey)) return;
      seenPinnedRecipeIds.add(idKey);
      resolvedPinnedCrafts.push(recipe);
    };

    for (const recipe of options.pinnedCraftRecipes ?? []) {
      pushPinnedRecipe(recipe);
    }
    if (options.pinnedCraftIds && options.pinnedCraftIds.size > 0) {
      const normalizedPinnedIds = new Set<string>();
      for (const id of options.pinnedCraftIds) {
        const norm = id.trim().toLowerCase();
        if (norm) normalizedPinnedIds.add(norm);
      }
      for (const recipe of hideoutProgress?.craftRecipes ?? []) {
        const idKey = recipe.recipeId?.trim().toLowerCase();
        if (idKey && normalizedPinnedIds.has(idKey)) {
          pushPinnedRecipe(recipe);
        }
      }
    }

    if (resolvedPinnedCrafts.length > 0) {
      interface DeduplicatedCraftTool {
        tpl: string;
        label: string;
        maxTotal: number;
        maxFir: number;
        primaryRecipe: HideoutCraftRecipeDto;
        recipeTitles: string[];
      }

      const toolByLowerTpl = new Map<string, DeduplicatedCraftTool>();

      for (const recipe of resolvedPinnedCrafts) {
        const craftTitle = recipe.endProductLabel?.trim() || recipe.recipeId;
        const areaLabel = recipe.areaName?.trim() || "Hideout";

        for (let ingIdx = 0; ingIdx < (recipe.ingredients ?? []).length; ingIdx++) {
          const ing = recipe.ingredients[ingIdx];
          const tpl = ing.templateId?.trim();
          const count = Math.max(0, ing.count ?? 0);
          if (!tpl || count <= 0) continue;

          const lower = tpl.toLowerCase();
          const label = ing.label?.trim() || tpl;

          if (ing.isTool) {
            const existing = toolByLowerTpl.get(lower);
            if (!existing) {
              toolByLowerTpl.set(lower, {
                tpl,
                label,
                maxTotal: count,
                maxFir: ing.requiresFoundInRaid ? count : 0,
                primaryRecipe: recipe,
                recipeTitles: [craftTitle],
              });
            } else {
              existing.maxTotal = Math.max(existing.maxTotal, count);
              if (ing.requiresFoundInRaid) {
                existing.maxFir = Math.max(existing.maxFir, count);
              }
              if (!existing.recipeTitles.includes(craftTitle)) {
                existing.recipeTitles.push(craftTitle);
              }
            }
            continue;
          }

          const sig = `Single|${qualifierKey(emptyHideoutQualifiers)}|${lower}`;
          const group = ensureGroup(sig, [tpl], [label], emptyHideoutQualifiers, label);
          group.commitments.push({
            id: `craft|${recipe.recipeId}|${ingIdx}`,
            groupKey: sig,
            source: "hideout",
            tier: "active",
            taskId: `craft:${recipe.recipeId}`,
            taskTitle: craftTitle,
            traderId: null,
            traderName: areaLabel,
            objectiveId: `craft:${recipe.recipeId}:${ingIdx}`,
            objectiveType: "Craft",
            isKappaRequired: false,
            isNextHideoutStage: true,
            hideoutAreaType: recipe.areaType,
            hideoutStageLevel: recipe.requiredAreaLevel,
            foundInRaid: Boolean(ing.requiresFoundInRaid),
            totalRequired: count,
            alreadyHandedOver: 0,
            remainingNeeded: count,
            allocatedFromStash: 0,
            shortage: count,
            taskStatus: null,
          });
        }
      }

      for (const [lower, tool] of toolByLowerTpl.entries()) {
        const sig = `Single|${qualifierKey(emptyHideoutQualifiers)}|${lower}`;
        const group = ensureGroup(
          sig,
          [tool.tpl],
          [tool.label],
          emptyHideoutQualifiers,
          tool.label
        );
        const primary = tool.primaryRecipe;
        const baseTitle = primary.endProductLabel?.trim() || primary.recipeId;
        const toolTaskTitle =
          tool.recipeTitles.length > 1
            ? `${baseTitle} (+${tool.recipeTitles.length - 1})`
            : baseTitle;
        const areaLabel = primary.areaName?.trim() || "Hideout";

        const firCount = Math.min(tool.maxTotal, tool.maxFir);
        const nonFirCount = Math.max(0, tool.maxTotal - firCount);

        // Align with buildGlobalPinnedLootList: reusable craft tools share physical units with
        // non-tool commitments of the same FIR bucket (Math.max(maxToolNeeded, nonToolNeeded))
        // rather than double-reserving tool + consumed when 1 tool can run the craft first.
        let existingFir = 0;
        let existingNonFir = 0;
        for (const c of group.commitments) {
          if (c.objectiveType === "CraftTool" || c.remainingNeeded <= 0) continue;
          const isUnpinnedLockedTask =
            c.source === "task" &&
            c.tier === "locked" &&
            !(c.taskId && options.pinnedTaskIds?.has(c.taskId));
          if (isUnpinnedLockedTask) continue;
          if (c.foundInRaid) existingFir += c.remainingNeeded;
          else existingNonFir += c.remainingNeeded;
        }
        const netFirCount = Math.max(0, firCount - existingFir);
        const netNonFirCount = Math.max(0, nonFirCount - existingNonFir);

        if (netFirCount > 0) {
          group.commitments.push({
            id: `craft|tool|${lower}|fir`,
            groupKey: sig,
            source: "hideout",
            tier: "active",
            taskId: `craft:${primary.recipeId}`,
            taskTitle: toolTaskTitle,
            traderId: null,
            traderName: areaLabel,
            objectiveId: `craft:tool:${lower}:fir`,
            objectiveType: "CraftTool",
            isKappaRequired: false,
            isNextHideoutStage: true,
            hideoutAreaType: primary.areaType,
            hideoutStageLevel: primary.requiredAreaLevel,
            foundInRaid: true,
            totalRequired: netFirCount,
            alreadyHandedOver: 0,
            remainingNeeded: netFirCount,
            allocatedFromStash: 0,
            shortage: netFirCount,
            taskStatus: null,
          });
        }

        if (netNonFirCount > 0) {
          group.commitments.push({
            id: `craft|tool|${lower}|any`,
            groupKey: sig,
            source: "hideout",
            tier: "active",
            taskId: `craft:${primary.recipeId}`,
            taskTitle: toolTaskTitle,
            traderId: null,
            traderName: areaLabel,
            objectiveId: `craft:tool:${lower}:any`,
            objectiveType: "CraftTool",
            isKappaRequired: false,
            isNextHideoutStage: true,
            hideoutAreaType: primary.areaType,
            hideoutStageLevel: primary.requiredAreaLevel,
            foundInRaid: false,
            totalRequired: netNonFirCount,
            alreadyHandedOver: 0,
            remainingNeeded: netNonFirCount,
            allocatedFromStash: 0,
            shortage: netNonFirCount,
            taskStatus: null,
          });
        }
      }
    }
  }

  // 2c. Active storyline step hand-in / find item requirements
  if (
    sourceFilter !== "tasks" &&
    sourceFilter !== "hideout" &&
    options.includeStory !== false &&
    !pinnedOnly &&
    options.storyIndex &&
    options.storyStatus
  ) {
    const storyReqs = collectActiveStoryItemRequirements(options.storyIndex, options.storyStatus);
    for (const req of storyReqs) {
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
        id: `story|${req.chapterId}|${req.taskId}|${req.objectiveId}|${req.foundInRaid ? "fir" : "any"}|${req.signature}`,
        groupKey: req.signature,
        source: "story",
        tier: "active",
        taskId: req.taskId,
        taskTitle: req.taskTitle,
        traderId: req.traderId || null,
        traderName: req.traderName,
        objectiveId: req.objectiveId,
        objectiveType: req.objectiveType,
        isKappaRequired: false,
        isNextHideoutStage: false,
        storyChapterId: req.chapterId,
        storyChapterName: req.chapterName,
        isRepeatable: false,
        foundInRaid: req.foundInRaid,
        totalRequired: req.totalRequired,
        alreadyHandedOver: req.alreadyHandedOver,
        remainingNeeded: req.remainingNeeded,
        allocatedFromStash: 0,
        shortage: req.remainingNeeded,
        taskStatus: req.taskStatus,
      });
    }
  }

  // 3. Mutable inventory pool for priority allocation + AnyOf contention & bottleneck augmenting flow
  const pool = (inventoryStacks ?? [])
    .filter((s) => s.count > 0 && s.templateId)
    .map((s, idx) => ({
      stack: s,
      tplLower: s.templateId.trim().toLowerCase(),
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

  // Track demand per template across all commitments so AnyOf groups prefer lower-contention templates first
  const totalDemandByTpl = new Map<string, number>();
  for (const { commitment, meta } of allCommitments) {
    const tplSet = tplSetByKey.get(meta.key);
    if (!tplSet) continue;
    for (const tpl of tplSet) {
      totalDemandByTpl.set(tpl, (totalDemandByTpl.get(tpl) ?? 0) + commitment.remainingNeeded);
    }
  }

  const remainingByTpl = new Map<string, number>();
  for (const entry of pool) {
    remainingByTpl.set(entry.tplLower, (remainingByTpl.get(entry.tplLower) ?? 0) + entry.remaining);
  }

  const metaByCommitment = new Map<ItemAllocationCommitment, GroupMeta>();
  const emptyTplSet = new Set<string>();

  const canEntrySatisfy = (
    entry: (typeof pool)[number],
    c: ItemAllocationCommitment,
    m: GroupMeta
  ): boolean => {
    const tSet = tplSetByKey.get(m.key);
    if (!tSet) return false;
    return (
      stackMatchesQualifiers(tSet, m.qualifiers, entry.stack) &&
      (!c.foundInRaid || entry.stack.foundInRaid === true)
    );
  };

  const flowSolver = new BipartiteFlowSolver<(typeof pool)[number], ItemAllocationCommitment>({
    pools: pool,
    getEligibleTpls: (c) => {
      const m = metaByCommitment.get(c);
      return m ? (tplSetByKey.get(m.key) ?? emptyTplSet) : emptyTplSet;
    },
    canSatisfy: (entry, _poolIdx, c) => {
      const m = metaByCommitment.get(c);
      return m ? canEntrySatisfy(entry, c, m) : false;
    },
    compareRelocationPools: (holder, aIdx, bIdx) => {
      const a = pool[aIdx];
      const b = pool[bIdx];
      if (!holder.foundInRaid && a.stack.foundInRaid !== b.stack.foundInRaid) {
        return a.stack.foundInRaid ? 1 : -1;
      }
      return a.idx - b.idx;
    },
    onPoolConsumed: (poolIdx, delta) => {
      const tpl = pool[poolIdx].tplLower;
      remainingByTpl.set(tpl, Math.max(0, (remainingByTpl.get(tpl) ?? 0) - delta));
    },
  });

  for (const { commitment, meta } of allCommitments) {
    metaByCommitment.set(commitment, meta);
    const tplSet = tplSetByKey.get(meta.key);
    if (!tplSet) continue;

    // If commitment does NOT require FIR, consume non-FIR stacks FIRST so FIR stacks are
    // preserved for downstream FIR commitments; within AnyOf groups, prefer lower-contention templates.
    const candidateIndices = flowSolver.getEligiblePoolIndices(commitment, {
      onlyRemaining: true,
      comparator: (aIdx, bIdx) => {
        const a = pool[aIdx];
        const b = pool[bIdx];
        if (!commitment.foundInRaid && a.stack.foundInRaid !== b.stack.foundInRaid) {
          return a.stack.foundInRaid ? 1 : -1;
        }
        if (a.tplLower !== b.tplLower) {
          const otherDemandA = Math.max(
            0,
            (totalDemandByTpl.get(a.tplLower) ?? 0) - commitment.remainingNeeded
          );
          const otherDemandB = Math.max(
            0,
            (totalDemandByTpl.get(b.tplLower) ?? 0) - commitment.remainingNeeded
          );
          const netPressureA = otherDemandA - (remainingByTpl.get(a.tplLower) ?? 0);
          const netPressureB = otherDemandB - (remainingByTpl.get(b.tplLower) ?? 0);
          if (netPressureA !== netPressureB) {
            return netPressureA - netPressureB;
          }
          if (otherDemandA !== otherDemandB) {
            return otherDemandA - otherDemandB;
          }
        }
        const dogA = a.stack.dogtagLevel ?? -1;
        const dogB = b.stack.dogtagLevel ?? -1;
        if (dogA !== dogB) return dogA - dogB;
        const durA = a.stack.durabilityPercent ?? -1;
        const durB = b.stack.durabilityPercent ?? -1;
        if (durA !== durB) return durA - durB;
        return a.idx - b.idx;
      },
    });

    let need = commitment.remainingNeeded;
    let takenTotal = 0;
    for (let i = 0; i < candidateIndices.length; i++) {
      if (need <= 0) break;
      const poolIdx = candidateIndices[i];
      const candidate = pool[poolIdx];
      const take = Math.min(need, candidate.remaining);
      flowSolver.consumeDirect(commitment, poolIdx, take);
      need -= take;
      takenTotal += take;
    }

    if (need > 0) {
      const augmented = flowSolver.augment(commitment, need);
      need -= augmented;
      takenTotal += augmented;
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
    for (const tpl of tplSet) {
      const indices = flowSolver.poolIndicesByTpl.get(tpl);
      if (!indices) continue;
      for (let i = 0; i < indices.length; i++) {
        const entry = pool[indices[i]];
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
    let storyNeeded = 0;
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
      else if (c.source === "story") storyNeeded += c.remainingNeeded;
      allocatedTotal += c.allocatedFromStash;
      shortageTotal += c.shortage;
      if (c.tier === "active") {
        activeNeeded += c.remainingNeeded;
        activeAllocated += c.allocatedFromStash;
        activeShortage += c.shortage;
      }
    }

    const isCurrency = meta.targetItemTpls.some((t) => CURRENCY_TEMPLATE_IDS.has(t.toLowerCase()));
    const contendingSourceCount =
      (taskNeeded > 0 ? 1 : 0) + (hideoutNeeded > 0 ? 1 : 0) + (storyNeeded > 0 ? 1 : 0);
    const isContended = contendingSourceCount >= 2 && shortageTotal > 0;
    const hasStorySource = sortedCommitments.some((c) => c.source === "story");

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
      hasStorySource,
      totalNeeded,
      firNeeded,
      nonFirNeeded,
      taskNeeded,
      hideoutNeeded,
      storyNeeded,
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

  const protectedGearGroups = collectProtectedRaidConstraintGroups(
    index,
    statusMaps,
    inventoryStacks,
    options
  );

  return {
    groups,
    currencyGroups: groups.filter((g) => g.isCurrency),
    itemGroups: groups.filter((g) => !g.isCurrency),
    protectedGearGroups,
  };
}

export function evaluateGunsmithSpecPartRows(
  spec: Pick<
    TaskWeaponAssemblyRequirementDto,
    "containsItemTpls" | "containsItemLabels" | "requiredCategoryIds" | "requiredCategoryLabels"
  >,
  readinessOrStacks:
    | Pick<GunsmithReadinessResult, "partOwnedByTpl" | "partEquippedByTpl" | "categoryOwnedById">
    | readonly RequiredItemInventoryStackDto[]
    | null
    | undefined,
  categoryCounts?: Readonly<Record<string, RequiredItemCategoryCountDto>> | null
): GunsmithSpecRowEvaluationResult {
  const totalByLowerTpl = new Map<string, number>();
  const equippedByLowerTpl = new Map<string, number>();
  const totalByLowerCategory = new Map<string, number>();

  if (Array.isArray(readinessOrStacks)) {
    for (const stack of readinessOrStacks) {
      const lower = stack.templateId?.trim().toLowerCase();
      if (!lower || stack.count <= 0) continue;
      totalByLowerTpl.set(lower, (totalByLowerTpl.get(lower) ?? 0) + stack.count);
      const eq = getStackEquippedCount(stack);
      if (eq > 0) {
        equippedByLowerTpl.set(lower, (equippedByLowerTpl.get(lower) ?? 0) + eq);
      }
    }
    if (categoryCounts) {
      for (const [catId, counts] of Object.entries(categoryCounts)) {
        const lower = catId.trim().toLowerCase();
        if (lower && counts) {
          totalByLowerCategory.set(lower, Math.max(0, counts.total ?? 0));
        }
      }
    }
  } else if (readinessOrStacks) {
    const r = readinessOrStacks as Pick<
      GunsmithReadinessResult,
      "partOwnedByTpl" | "partEquippedByTpl" | "categoryOwnedById"
    >;
    for (const [tpl, count] of Object.entries(r.partOwnedByTpl ?? {})) {
      const lower = tpl.trim().toLowerCase();
      if (lower) {
        totalByLowerTpl.set(lower, Math.max(totalByLowerTpl.get(lower) ?? 0, count));
      }
    }
    for (const [tpl, count] of Object.entries(r.partEquippedByTpl ?? {})) {
      const lower = tpl.trim().toLowerCase();
      if (lower) {
        equippedByLowerTpl.set(lower, Math.max(equippedByLowerTpl.get(lower) ?? 0, count));
      }
    }
    for (const [catId, count] of Object.entries(r.categoryOwnedById ?? {})) {
      const lower = catId.trim().toLowerCase();
      if (lower) {
        totalByLowerCategory.set(lower, Math.max(totalByLowerCategory.get(lower) ?? 0, count));
      }
    }
  }

  const remainingTpl = new Map(totalByLowerTpl);
  const remainingEquipped = new Map<string, number>();
  for (const [lower, total] of totalByLowerTpl.entries()) {
    remainingEquipped.set(lower, Math.min(total, equippedByLowerTpl.get(lower) ?? 0));
  }
  const remainingCat = new Map(totalByLowerCategory);

  const partTpls = spec.containsItemTpls ?? [];
  const partLabels =
    spec.containsItemLabels && spec.containsItemLabels.length > 0
      ? spec.containsItemLabels
      : partTpls;
  const rowCount = Math.max(partTpls.length, partLabels.length);
  const partRows: GunsmithPartRowEvaluation[] = [];

  for (let idx = 0; idx < rowCount; idx++) {
    const tpl = partTpls[idx]?.trim() ?? "";
    const lower = tpl.toLowerCase();
    const label = partLabels[idx]?.trim() || tpl;
    const totalOwned = lower ? (totalByLowerTpl.get(lower) ?? 0) : 0;
    const rem = lower ? (remainingTpl.get(lower) ?? 0) : 0;
    const allocatedCount = rem >= 1 ? 1 : 0;
    if (allocatedCount > 0 && lower) {
      remainingTpl.set(lower, rem - allocatedCount);
    }
    const remEq = lower ? (remainingEquipped.get(lower) ?? 0) : 0;
    const allocatedEquippedCount = allocatedCount > 0 && remEq >= 1 ? 1 : 0;
    if (allocatedEquippedCount > 0 && lower) {
      remainingEquipped.set(lower, remEq - allocatedEquippedCount);
    }

    partRows.push({
      index: idx,
      tpl,
      label,
      requiredCount: 1,
      allocatedCount,
      allocatedEquippedCount,
      totalOwnedForTpl: totalOwned,
      satisfied: allocatedCount >= 1,
    });
  }

  const catIds = spec.requiredCategoryIds ?? [];
  const catLabels =
    spec.requiredCategoryLabels && spec.requiredCategoryLabels.length > 0
      ? spec.requiredCategoryLabels
      : catIds;
  const catRowCount = Math.max(catIds.length, catLabels.length);
  const categoryRows: GunsmithCategoryRowEvaluation[] = [];

  for (let idx = 0; idx < catRowCount; idx++) {
    const categoryId = catIds[idx]?.trim() ?? "";
    const lower = categoryId.toLowerCase();
    const label = catLabels[idx]?.trim() || categoryId;
    const totalOwned = lower ? (totalByLowerCategory.get(lower) ?? 0) : 0;
    const rem = lower ? (remainingCat.get(lower) ?? 0) : 0;
    const allocatedCount = rem >= 1 ? 1 : 0;
    if (allocatedCount > 0 && lower) {
      remainingCat.set(lower, rem - allocatedCount);
    }

    categoryRows.push({
      index: idx,
      categoryId,
      label,
      requiredCount: 1,
      allocatedCount,
      totalOwnedForCategory: totalOwned,
      satisfied: allocatedCount >= 1,
    });
  }

  return { partRows, categoryRows };
}

export function computeGunsmithReadiness(
  entry: Pick<GunsmithTaskEntry, "objectives"> & { task?: Pick<TaskBranchDto, "taskId"> },
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  categoryCounts: Readonly<Record<string, RequiredItemCategoryCountDto>> | null | undefined,
  statusMaps?: LiveStatusMaps | null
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

  const remainingStashByTpl = new Map<string, number>(stashTotalByTpl);
  const remainingEquippedByTpl = new Map<string, number>();
  for (const [lower, total] of stashTotalByTpl.entries()) {
    remainingEquippedByTpl.set(lower, Math.min(total, equippedTotalByTpl.get(lower) ?? 0));
  }
  const remainingCategoryById = new Map<string, number>(categoryTotalById);

  const taskId = entry.task?.taskId;
  const taskIsCompleted = Boolean(
    taskId && statusMaps && getTaskStatus(taskId, statusMaps) === TaskStatus.Success
  );
  const completedConditionSet =
    taskId && statusMaps ? statusMaps.completedConditionIdsByTaskId.get(taskId) : undefined;

  const partOwnedByTpl: Record<string, number> = {};
  const partEquippedByTpl: Record<string, number> = {};
  const categoryOwnedById: Record<string, number> = {};
  const items: GunsmithReadinessItem[] = [];
  const itemByKey = new Map<string, GunsmithReadinessItem>();
  const seenBaseEquippedLower = new Set<string>();
  const partRowEvaluations: GunsmithPartRowEvaluation[] = [];
  const categoryRowEvaluations: GunsmithCategoryRowEvaluation[] = [];
  const partRowEvaluationsByObjectiveId: Record<string, GunsmithPartRowEvaluation[]> = {};
  const categoryRowEvaluationsByObjectiveId: Record<string, GunsmithCategoryRowEvaluation[]> = {};

  let totalChecks = 0;
  let ownedCount = 0;
  let anyWeaponObjective = false;
  let allWeaponObjectivesOwned = true;
  let baseWeaponEquipped = 0;

  for (const obj of entry.objectives ?? []) {
    const spec = obj.weaponAssembly;
    if (!spec) continue;

    if (statusMaps && !taskIsCompleted) {
      const live = statusMaps.objectiveById.get(obj.objectiveId);
      const isObjDone =
        live?.state === ObjectiveProgressState.Complete ||
        Boolean(obj.conditionId && completedConditionSet?.has(obj.conditionId));
      if (isObjDone) {
        continue;
      }
    }

    // 1. Base weapon options for THIS objective (AnyOf within this objective, independent across objectives)
    const objTargetWeapons: Array<{ tpl: string; lower: string }> = [];
    const seenObjWeapon = new Set<string>();
    for (const rawTpl of spec.targetItemTpls ?? []) {
      const tpl = rawTpl.trim();
      const lower = tpl.toLowerCase();
      if (tpl && !seenObjWeapon.has(lower)) {
        seenObjWeapon.add(lower);
        objTargetWeapons.push({ tpl, lower });
      }
    }

    if (objTargetWeapons.length > 0) {
      anyWeaponObjective = true;
      totalChecks++;

      let bestCandidate: { tpl: string; lower: string; rem: number } | null = null;
      for (const candidate of objTargetWeapons) {
        const total = stashTotalByTpl.get(candidate.lower) ?? 0;
        const eq = Math.min(total, equippedTotalByTpl.get(candidate.lower) ?? 0);
        partOwnedByTpl[candidate.tpl] = total;
        partEquippedByTpl[candidate.tpl] = eq;

        const itemKey = `baseWeapon|${candidate.lower}`;
        const existingItem = itemByKey.get(itemKey);
        if (existingItem) {
          existingItem.requiredCount = (existingItem.requiredCount ?? 1) + 1;
        } else {
          const item: GunsmithReadinessItem = {
            kind: "baseWeapon",
            tpl: candidate.tpl,
            ownedCount: total,
            equippedCount: eq,
            requiredCount: 1,
          };
          itemByKey.set(itemKey, item);
          items.push(item);
        }

        if (!seenBaseEquippedLower.has(candidate.lower)) {
          seenBaseEquippedLower.add(candidate.lower);
          baseWeaponEquipped += eq;
        }

        const rem = remainingStashByTpl.get(candidate.lower) ?? 0;
        if (rem >= 1 && (!bestCandidate || rem > bestCandidate.rem)) {
          bestCandidate = { ...candidate, rem };
        }
      }

      if (bestCandidate) {
        remainingStashByTpl.set(bestCandidate.lower, bestCandidate.rem - 1);
        ownedCount++;
      } else {
        allWeaponObjectivesOwned = false;
      }
    }

    // 2. Required mod parts for THIS objective: consume per-row sequentially across duplicate template IDs
    const rawPartTpls = spec.containsItemTpls ?? [];
    const rawPartLabels =
      spec.containsItemLabels && spec.containsItemLabels.length > 0
        ? spec.containsItemLabels
        : rawPartTpls;
    const objPartRows: GunsmithPartRowEvaluation[] = [];
    const objPartCounts = new Map<string, { tpl: string; needed: number; claimed: number }>();

    for (let pIdx = 0; pIdx < rawPartTpls.length; pIdx++) {
      const tpl = rawPartTpls[pIdx]?.trim() ?? "";
      const lower = tpl.toLowerCase();
      if (!tpl) continue;
      const label = rawPartLabels[pIdx]?.trim() || tpl;
      const total = stashTotalByTpl.get(lower) ?? 0;
      const rem = remainingStashByTpl.get(lower) ?? 0;
      const allocatedCount = rem >= 1 ? 1 : 0;
      if (allocatedCount > 0) {
        remainingStashByTpl.set(lower, rem - allocatedCount);
      }
      const remEq = remainingEquippedByTpl.get(lower) ?? 0;
      const allocatedEquippedCount = allocatedCount > 0 && remEq >= 1 ? 1 : 0;
      if (allocatedEquippedCount > 0) {
        remainingEquippedByTpl.set(lower, remEq - allocatedEquippedCount);
      }

      const rowEval: GunsmithPartRowEvaluation = {
        index: pIdx,
        tpl,
        label,
        requiredCount: 1,
        allocatedCount,
        allocatedEquippedCount,
        totalOwnedForTpl: total,
        satisfied: allocatedCount >= 1,
      };
      objPartRows.push(rowEval);
      partRowEvaluations.push(rowEval);

      const existing = objPartCounts.get(lower);
      if (existing) {
        existing.needed += 1;
        existing.claimed += allocatedCount;
      } else {
        objPartCounts.set(lower, { tpl, needed: 1, claimed: allocatedCount });
      }
    }
    if (obj.objectiveId) {
      partRowEvaluationsByObjectiveId[obj.objectiveId] = objPartRows;
    }

    for (const [lower, part] of objPartCounts.entries()) {
      const total = stashTotalByTpl.get(lower) ?? 0;
      const eq = Math.min(total, equippedTotalByTpl.get(lower) ?? 0);
      partOwnedByTpl[part.tpl] = total;
      partEquippedByTpl[part.tpl] = eq;

      const itemKey = `part|${lower}`;
      const existingItem = itemByKey.get(itemKey);
      if (existingItem) {
        existingItem.requiredCount = (existingItem.requiredCount ?? 1) + part.needed;
      } else {
        const item: GunsmithReadinessItem = {
          kind: "part",
          tpl: part.tpl,
          ownedCount: total,
          equippedCount: eq,
          requiredCount: part.needed,
        };
        itemByKey.set(itemKey, item);
        items.push(item);
      }

      totalChecks += part.needed;
      ownedCount += part.claimed;
    }

    // 3. Required categories for THIS objective: consume per-row sequentially across duplicate category IDs
    const rawCatIds = spec.requiredCategoryIds ?? [];
    const rawCatLabels =
      spec.requiredCategoryLabels && spec.requiredCategoryLabels.length > 0
        ? spec.requiredCategoryLabels
        : rawCatIds;
    const objCatRows: GunsmithCategoryRowEvaluation[] = [];
    const objCategoryCounts = new Map<string, { catId: string; needed: number; claimed: number }>();

    for (let cIdx = 0; cIdx < rawCatIds.length; cIdx++) {
      const catId = rawCatIds[cIdx]?.trim() ?? "";
      const lower = catId.toLowerCase();
      if (!catId) continue;
      const label = rawCatLabels[cIdx]?.trim() || catId;
      const total = categoryTotalById.get(lower) ?? 0;
      const rem = remainingCategoryById.get(lower) ?? 0;
      const allocatedCount = rem >= 1 ? 1 : 0;
      if (allocatedCount > 0) {
        remainingCategoryById.set(lower, rem - allocatedCount);
      }

      const catEval: GunsmithCategoryRowEvaluation = {
        index: cIdx,
        categoryId: catId,
        label,
        requiredCount: 1,
        allocatedCount,
        totalOwnedForCategory: total,
        satisfied: allocatedCount >= 1,
      };
      objCatRows.push(catEval);
      categoryRowEvaluations.push(catEval);

      const existing = objCategoryCounts.get(lower);
      if (existing) {
        existing.needed += 1;
        existing.claimed += allocatedCount;
      } else {
        objCategoryCounts.set(lower, { catId, needed: 1, claimed: allocatedCount });
      }
    }
    if (obj.objectiveId) {
      categoryRowEvaluationsByObjectiveId[obj.objectiveId] = objCatRows;
    }

    for (const [lower, cat] of objCategoryCounts.entries()) {
      const total = categoryTotalById.get(lower) ?? 0;
      categoryOwnedById[cat.catId] = total;

      totalChecks += cat.needed;
      ownedCount += cat.claimed;
    }
  }

  const weaponOwned = anyWeaponObjective && allWeaponObjectivesOwned;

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
    partRowEvaluations,
    categoryRowEvaluations,
    partRowEvaluationsByObjectiveId,
    categoryRowEvaluationsByObjectiveId,
  };
}

export const evaluateGunsmithTaskReadiness = computeGunsmithReadiness;
