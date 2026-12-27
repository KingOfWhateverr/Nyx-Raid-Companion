import type {
  HideoutActiveCraftDto,
  HideoutAreaProgressDto,
  HideoutCraftIngredientDto,
  HideoutCraftRecipeDto,
  HideoutNextStageDto,
  HideoutProgressResponseDto,
  RepeatableTaskDto,
  RequiredItemInventoryStackDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import { BipartiteFlowSolver } from "./bipartiteFlow";
import {
  buildItemAllocations,
  collectDedupedTaskRequirements,
  collectProtectedRaidConstraintGroups,
  getStackEquippedCount,
  type ItemAllocationCommitment,
  type ItemAllocationGroup,
  type ItemAllocationResult,
  type ItemQualifierInfo,
  isCurrencyTemplateId,
  stackMatchesQualifiers,
} from "./itemAllocation";
import {
  type BuiltTaskIndex,
  flattenObjectives,
  getTaskDisplayTitle,
  getTaskStatus,
  isInactiveBtrChoiceTask,
  isTaskFailedStatus,
  type LiveStatusMaps,
} from "./taskIndex";

// ---------------------------------------------------------------------------
// Hideout Pin Key Helpers
// ---------------------------------------------------------------------------

export interface ParsedHideoutPinKey {
  areaType: number;
  level: number;
}

export function makeHideoutPinKey(areaType: number, level: number): string {
  return `${areaType}:${level}`;
}

export function parseHideoutPinKey(key: string): ParsedHideoutPinKey | null {
  if (typeof key !== "string") {
    return null;
  }
  const trimmed = key.trim();
  if (!trimmed) {
    return null;
  }
  const parts = trimmed.split(":");
  if (parts.length !== 2) {
    return null;
  }
  const areaPart = parts[0].trim();
  const levelPart = parts[1].trim();
  if (!/^\d+$/.test(areaPart) || !/^\d+$/.test(levelPart)) {
    return null;
  }
  const areaType = Number(areaPart);
  const level = Number(levelPart);
  if (!Number.isSafeInteger(areaType) || !Number.isSafeInteger(level)) {
    return null;
  }
  if (areaType < 0 || level < 1) {
    return null;
  }
  return { areaType, level };
}

// ---------------------------------------------------------------------------
// Shared Stash Lookup Helper
// ---------------------------------------------------------------------------

function buildStashCountsByTpl(
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined
): Map<string, { total: number; fir: number }> {
  const counts = new Map<string, { total: number; fir: number }>();
  for (const stack of inventoryStacks ?? []) {
    const tpl = stack.templateId?.trim().toLowerCase();
    if (!tpl || stack.count <= 0) {
      continue;
    }
    const existing = counts.get(tpl) ?? { total: 0, fir: 0 };
    existing.total += stack.count;
    if (stack.foundInRaid === true) {
      existing.fir += stack.count;
    }
    counts.set(tpl, existing);
  }
  return counts;
}

export function isHideoutStagePrereqsMet(
  stage: HideoutNextStageDto,
  allAreas: readonly HideoutAreaProgressDto[]
): boolean {
  return stage.requirements.every((req) => {
    const kindLower = req.kind.trim().toLowerCase();
    if (kindLower === "item") return true;
    if (req.isMet) return true;
    if (kindLower === "area") {
      const level = req.required;
      return (
        level != null &&
        allAreas.some((other) => other.type === req.areaType && other.currentLevel >= level)
      );
    }
    return false;
  });
}

export function isHideoutNextStageAvailable(
  area: HideoutAreaProgressDto,
  allAreas: readonly HideoutAreaProgressDto[]
): boolean {
  if (!area.nextStage) return false;
  return isHideoutStagePrereqsMet(area.nextStage, allAreas);
}

function createHideoutStageDistanceCalculator(
  hideoutProgress: HideoutProgressResponseDto
): (areaType: number, targetLevel: number) => number {
  const areaByType = new Map<number, HideoutAreaProgressDto>();
  for (const area of hideoutProgress.areas) {
    areaByType.set(area.type, area);
  }
  const memo = new Map<string, number>();
  const visiting = new Set<string>();

  const compute = (areaType: number, targetLevel: number): number => {
    const area = areaByType.get(areaType);
    if (!area) return Number.POSITIVE_INFINITY;
    if (area.currentLevel >= targetLevel) return 0;
    if (targetLevel > area.maxLevel) return Number.POSITIVE_INFINITY;

    const key = `${areaType}:${targetLevel}`;
    const cached = memo.get(key);
    if (cached !== undefined) return cached;
    if (visiting.has(key)) return Number.POSITIVE_INFINITY;

    visiting.add(key);
    try {
      const stages = getAreaUpcomingStages(area);
      const stage = stages.find((s) => s.level === targetLevel);
      let dist = Math.max(1, targetLevel - area.currentLevel);

      // Building targetLevel requires completing any unbuilt prior stage of the same station first.
      if (targetLevel > area.currentLevel + 1) {
        const prevDist = compute(areaType, targetLevel - 1);
        if (!Number.isFinite(prevDist)) {
          memo.set(key, Number.POSITIVE_INFINITY);
          return Number.POSITIVE_INFINITY;
        }
        dist = Math.max(dist, prevDist + 1);
      }

      if (stage) {
        for (const req of stage.requirements) {
          const kindLower = req.kind.trim().toLowerCase();
          if (kindLower === "item" || req.isMet) continue;

          if (kindLower === "gameversion" || kindLower === "prestigelevel") {
            memo.set(key, Number.POSITIVE_INFINITY);
            return Number.POSITIVE_INFINITY;
          }

          if (kindLower === "area") {
            if (req.areaType != null && req.required != null) {
              const prereqArea = areaByType.get(req.areaType);
              if (prereqArea && prereqArea.currentLevel >= req.required) {
                continue;
              }
              const prereqDist = compute(req.areaType, req.required);
              if (!Number.isFinite(prereqDist)) {
                memo.set(key, Number.POSITIVE_INFINITY);
                return Number.POSITIVE_INFINITY;
              }
              dist = Math.max(dist, prereqDist + 1);
            } else {
              dist = Math.max(dist, 2);
            }
          } else if (kindLower === "traderloyalty" || kindLower === "trader") {
            const gap =
              req.required != null ? Math.max(1, Math.ceil(req.required - (req.current ?? 0))) : 1;
            dist = Math.max(dist, 1 + gap);
          } else if (kindLower === "skill") {
            const gap =
              req.required != null && req.current != null ? req.required - req.current : 3;
            dist = Math.max(dist, gap <= 2 ? 2 : 3);
          } else {
            // TraderUnlock, TaskComplete, HasItem, GlobalVariable, etc.
            dist = Math.max(dist, 2);
          }
        }
      }

      memo.set(key, dist);
      return dist;
    } finally {
      visiting.delete(key);
    }
  };

  return compute;
}

/**
 * Computes the progression step distance to a Hideout stage, accounting for unbuilt same-station
 * stages, recursive Area prerequisites, Trader loyalty gaps, Skill gaps, and permanent gates
 * (GameVersion / PrestigeLevel return Infinity so they only appear at Max Upgrade).
 */
export function computeHideoutStageDistance(
  areaType: number,
  targetLevel: number,
  hideoutProgress: HideoutProgressResponseDto
): number {
  return createHideoutStageDistanceCalculator(hideoutProgress)(areaType, targetLevel);
}

export interface HideoutLookaheadFilterOptions {
  lookaheadSteps: number;
  pinnedScope?: boolean;
  pinnedHideoutTargets?: ReadonlySet<string>;
}

/**
 * Filters a HideoutProgressResponseDto to only the upcoming stages within the chosen lookahead
 * step distance (or pinned targets). Step 1 keeps immediately buildable next stages; Steps 2–3
 * keep stages with prerequisite distance <= lookaheadSteps; Step 4+ returns all remaining stages.
 */
export function filterHideoutProgressByLookahead(
  hideoutProgress: HideoutProgressResponseDto | null,
  options: HideoutLookaheadFilterOptions
): HideoutProgressResponseDto | null {
  if (!hideoutProgress) return null;
  if (!options.pinnedScope && options.lookaheadSteps >= 4) {
    return hideoutProgress;
  }

  const getStageDistance = createHideoutStageDistanceCalculator(hideoutProgress);
  const steps = Math.max(1, Math.floor(options.lookaheadSteps));

  const filteredAreas = hideoutProgress.areas.map((area) => {
    const stages = getAreaUpcomingStages(area);
    const keptStages = stages.filter((stage) => {
      if (area.isConstructing && stage.level === area.currentLevel + 1) {
        return false;
      }
      if (options.pinnedScope) {
        return Boolean(options.pinnedHideoutTargets?.has(`${area.type}:${stage.level}`));
      }
      if (steps <= 1) {
        return (
          stage.level === area.currentLevel + 1 &&
          isHideoutStagePrereqsMet(stage, hideoutProgress.areas)
        );
      }
      return getStageDistance(area.type, stage.level) <= steps;
    });
    return {
      ...area,
      isConstructing:
        area.isConstructing && keptStages.some((stage) => stage.level === area.currentLevel + 1),
      nextStage: keptStages[0] ?? null,
      upcomingStages: keptStages,
    };
  });

  return {
    ...hideoutProgress,
    areas: filteredAreas,
  };
}

export interface UnlockedHideoutLootItem {
  key: string;
  templateId: string;
  label: string;
  need: number;
  have: number;
  fir: boolean;
  stationLabels: string[];
}

/**
 * Returns non-currency item shortages for currently unlocked next Hideout stages
 * (stations whose prerequisite stations are already built), sorted with multi-station
 * staples first. Used to give first-raid / unpinned PMCs an actionable starter loot list.
 */
export function buildUnlockedHideoutLootList(
  taskIndex: BuiltTaskIndex,
  statusMaps: LiveStatusMaps,
  inventoryStacks: readonly RequiredItemInventoryStackDto[],
  hideoutProgress: HideoutProgressResponseDto | null | undefined
): UnlockedHideoutLootItem[] {
  const areas = hideoutProgress?.areas ?? [];
  if (!hideoutProgress || areas.length === 0) {
    return [];
  }
  const availableAreas = areas.filter((area) => isHideoutNextStageAvailable(area, areas));
  if (availableAreas.length === 0) {
    return [];
  }
  const alloc = buildItemAllocations(
    taskIndex,
    statusMaps,
    inventoryStacks,
    { ...hideoutProgress, areas: availableAreas },
    { sourceFilter: "hideout", nextHideoutStageOnly: true }
  );

  const items: UnlockedHideoutLootItem[] = [];
  for (const group of alloc.itemGroups) {
    if (group.shortageTotal <= 0) continue;
    const tpl = (group.targetItemTpls[0] ?? "").trim();
    const tplLower = tpl.toLowerCase();
    if (!tplLower || isCurrencyTemplateId(tplLower)) continue;

    const stationSet = new Set<string>();
    let requiresFir = false;
    for (const commitment of group.commitments) {
      if (commitment.shortage <= 0 || commitment.source !== "hideout") continue;
      if (commitment.foundInRaid) requiresFir = true;
      if (commitment.taskTitle) stationSet.add(commitment.taskTitle);
    }
    if (stationSet.size === 0) continue;

    items.push({
      key: tplLower,
      templateId: tpl,
      label: group.title,
      need: group.shortageTotal,
      have: group.inStashTotal,
      fir: requiresFir,
      stationLabels: Array.from(stationSet),
    });
  }

  items.sort((a, b) => {
    if (b.stationLabels.length !== a.stationLabels.length) {
      return b.stationLabels.length - a.stationLabels.length;
    }
    if (a.fir !== b.fir) {
      return a.fir ? -1 : 1;
    }
    return a.label.localeCompare(b.label);
  });
  return items;
}

function getAreaUpcomingStages(area: HideoutAreaProgressDto): HideoutNextStageDto[] {
  if (area.upcomingStages && area.upcomingStages.length > 0) {
    if (
      area.nextStage &&
      !area.upcomingStages.some((stage) => stage.level === area.nextStage?.level)
    ) {
      return [area.nextStage, ...area.upcomingStages].sort((a, b) => a.level - b.level);
    }
    return area.upcomingStages;
  }
  return area.nextStage ? [area.nextStage] : [];
}

// ---------------------------------------------------------------------------
// 1. Recursive Hideout Upgrade Chain & Prerequisite Calculator
// ---------------------------------------------------------------------------

export interface HideoutUpgradeChainStage {
  areaType: number;
  areaName: string;
  level: number;
  pinKey: string;
  isConstructing: boolean;
  canUpgradeNow: boolean;
  constructionTimeSeconds: number;
}

export interface HideoutUpgradeChainItem {
  templateId: string;
  label: string;
  needed: number;
  owned: number;
  shortage: number;
  requiresFoundInRaid: boolean;
  isCurrency: boolean;
}

export interface HideoutChainRequirementGap {
  kind: "TraderLoyalty" | "Skill";
  display: string;
  required: number | null;
  current: number | null;
  areaType: number;
  areaName: string;
  level: number;
}

export interface HideoutUpgradeChainResult {
  targetAreaType: number;
  targetAreaName: string;
  targetLevel: number;
  stagesToBuild: HideoutUpgradeChainStage[];
  items: HideoutUpgradeChainItem[];
  unmetTraderRequirements: HideoutChainRequirementGap[];
  unmetSkillRequirements: HideoutChainRequirementGap[];
  totalConstructionTimeSeconds: number;
}

export function computeHideoutUpgradeChain(
  areaType: number,
  targetLevel: number,
  hideoutProgress: HideoutProgressResponseDto | null | undefined,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  options?: { nowUnix?: number }
): HideoutUpgradeChainResult {
  const areas = hideoutProgress?.areas ?? [];
  const areaByType = new Map<number, HideoutAreaProgressDto>();
  const stagesByArea = new Map<number, Map<number, HideoutNextStageDto>>();

  for (const area of areas) {
    areaByType.set(area.type, area);
    const stageMap = new Map<number, HideoutNextStageDto>();
    for (const stage of getAreaUpcomingStages(area)) {
      stageMap.set(stage.level, stage);
    }
    stagesByArea.set(area.type, stageMap);
  }

  const targetArea = areaByType.get(areaType);
  const emptyResult: HideoutUpgradeChainResult = {
    targetAreaType: areaType,
    targetAreaName: targetArea?.name ?? `Station ${areaType}`,
    targetLevel,
    stagesToBuild: [],
    items: [],
    unmetTraderRequirements: [],
    unmetSkillRequirements: [],
    totalConstructionTimeSeconds: 0,
  };

  if (!targetArea || !Number.isInteger(targetLevel) || targetLevel <= targetArea.currentLevel) {
    return emptyResult;
  }

  const visited = new Set<string>();
  const activePath = new Set<string>();
  const orderedPairs: Array<{ area: HideoutAreaProgressDto; stage: HideoutNextStageDto }> = [];

  const visitStage = (curAreaType: number, curLevel: number): void => {
    const key = makeHideoutPinKey(curAreaType, curLevel);
    if (visited.has(key) || activePath.has(key)) {
      return;
    }

    const area = areaByType.get(curAreaType);
    if (!area || curLevel <= area.currentLevel) {
      return;
    }

    const stage = stagesByArea.get(curAreaType)?.get(curLevel);
    if (!stage) {
      return;
    }

    activePath.add(key);

    // Ensure intermediate levels of the same station precede this level
    if (curLevel - 1 > area.currentLevel) {
      visitStage(curAreaType, curLevel - 1);
    }

    // Resolve explicit unmet Area prerequisites before this stage
    for (const req of stage.requirements) {
      if (req.kind.trim().toLowerCase() !== "area") {
        continue;
      }
      if (req.areaType === null || req.areaType === undefined) {
        continue;
      }
      const requiredLevel = req.required ?? 0;
      if (requiredLevel <= 0) {
        continue;
      }
      const prereqArea = areaByType.get(req.areaType);
      if (!prereqArea || prereqArea.currentLevel >= requiredLevel) {
        continue;
      }
      for (let pLvl = prereqArea.currentLevel + 1; pLvl <= requiredLevel; pLvl++) {
        visitStage(req.areaType, pLvl);
      }
    }

    activePath.delete(key);
    if (!visited.has(key)) {
      visited.add(key);
      orderedPairs.push({ area, stage });
    }
  };

  for (let lvl = targetArea.currentLevel + 1; lvl <= targetLevel; lvl++) {
    visitStage(areaType, lvl);
  }

  const nowUnix = options?.nowUnix ?? Math.floor(Date.now() / 1000);
  const stashCounts = buildStashCountsByTpl(inventoryStacks);
  const itemAcc = new Map<
    string,
    {
      templateId: string;
      label: string;
      needed: number;
      requiresFoundInRaid: boolean;
      isCurrency: boolean;
    }
  >();
  const seenGaps = new Set<string>();
  const unmetTraderRequirements: HideoutChainRequirementGap[] = [];
  const unmetSkillRequirements: HideoutChainRequirementGap[] = [];
  const stagesToBuild: HideoutUpgradeChainStage[] = [];
  let totalConstructionTimeSeconds = 0;

  for (const { area, stage } of orderedPairs) {
    const isNextLevel = stage.level === area.currentLevel + 1;
    const isConstructing = Boolean(area.isConstructing && isNextLevel);
    const allRequirementsMet = stage.requirements.every((r) => r.isMet);
    const canUpgradeNow = isNextLevel
      ? !isConstructing &&
        (area.canUpgradeNow !== undefined ? area.canUpgradeNow : allRequirementsMet)
      : false;

    const stageTime = isConstructing
      ? area.completeTimeUnix != null && area.completeTimeUnix > 0
        ? Math.max(0, area.completeTimeUnix - nowUnix)
        : 0
      : Math.max(0, stage.constructionTimeSeconds ?? 0);

    totalConstructionTimeSeconds += stageTime;

    stagesToBuild.push({
      areaType: area.type,
      areaName: area.name,
      level: stage.level,
      pinKey: makeHideoutPinKey(area.type, stage.level),
      isConstructing,
      canUpgradeNow,
      constructionTimeSeconds: stageTime,
    });

    if (isConstructing) {
      continue;
    }

    for (const req of stage.requirements) {
      const kindLower = req.kind.trim().toLowerCase();
      if (kindLower === "item") {
        const tpl = req.templateId?.trim();
        const required = req.required ?? 0;
        if (!tpl || required <= 0) {
          continue;
        }
        const requiresFir = req.requiresFoundInRaid === true;
        const key = `${tpl.toLowerCase()}|${requiresFir ? 1 : 0}`;
        const existing = itemAcc.get(key);
        if (existing) {
          existing.needed += required;
          if (!existing.label && req.display?.trim()) {
            existing.label = req.display.trim();
          }
        } else {
          itemAcc.set(key, {
            templateId: tpl,
            label: req.display?.trim() || tpl,
            needed: required,
            requiresFoundInRaid: requiresFir,
            isCurrency: isCurrencyTemplateId(tpl),
          });
        }
      } else if (kindLower === "traderloyalty" && !req.isMet) {
        const display = req.display?.trim() || "Trader Loyalty";
        const gapKey = `TraderLoyalty|${display.toLowerCase()}`;
        if (!seenGaps.has(gapKey)) {
          seenGaps.add(gapKey);
          unmetTraderRequirements.push({
            kind: "TraderLoyalty",
            display,
            required: req.required,
            current: req.current,
            areaType: area.type,
            areaName: area.name,
            level: stage.level,
          });
        }
      } else if (kindLower === "skill" && !req.isMet) {
        const display = req.display?.trim() || "Skill";
        const gapKey = `Skill|${display.toLowerCase()}`;
        if (!seenGaps.has(gapKey)) {
          seenGaps.add(gapKey);
          unmetSkillRequirements.push({
            kind: "Skill",
            display,
            required: req.required,
            current: req.current,
            areaType: area.type,
            areaName: area.name,
            level: stage.level,
          });
        }
      }
    }
  }

  // Allocate scarce FIR units to FIR demands first before counting remaining FIR + non-FIR
  // units toward unrestricted non-FIR demands (never double-crediting 1 FIR unit to both).
  const firNeededByTpl = new Map<string, number>();
  for (const entry of itemAcc.values()) {
    if (entry.requiresFoundInRaid) {
      const lower = entry.templateId.toLowerCase();
      firNeededByTpl.set(lower, (firNeededByTpl.get(lower) ?? 0) + entry.needed);
    }
  }

  const items: HideoutUpgradeChainItem[] = Array.from(itemAcc.values())
    .map((entry) => {
      const lower = entry.templateId.toLowerCase();
      const stash = stashCounts.get(lower);
      const totalStash = stash?.total ?? 0;
      const firStash = stash?.fir ?? 0;
      const nonFirStash = Math.max(0, totalStash - firStash);

      let owned: number;
      if (entry.requiresFoundInRaid) {
        owned = firStash;
      } else {
        const reservedFir = Math.min(firStash, firNeededByTpl.get(lower) ?? 0);
        const remainingFir = Math.max(0, firStash - reservedFir);
        owned = remainingFir + nonFirStash;
      }
      const shortage = Math.max(0, entry.needed - owned);
      return {
        ...entry,
        owned,
        shortage,
      };
    })
    .sort((a, b) => {
      if (a.isCurrency !== b.isCurrency) return a.isCurrency ? 1 : -1;
      if (b.shortage > 0 !== a.shortage > 0) return b.shortage > 0 ? 1 : -1;
      if (b.shortage !== a.shortage) return b.shortage - a.shortage;
      return a.label.localeCompare(b.label);
    });

  return {
    targetAreaType: targetArea.type,
    targetAreaName: targetArea.name,
    targetLevel,
    stagesToBuild,
    items,
    unmetTraderRequirements,
    unmetSkillRequirements,
    totalConstructionTimeSeconds,
  };
}

export const buildHideoutItemSummaries = computeHideoutUpgradeChain;

// ---------------------------------------------------------------------------
// 2. "Safe to Sell / Keep?" Item Verdict Evaluator
// ---------------------------------------------------------------------------

export type KeepVerdictKind = "keep" | "surplus" | "safe_to_sell";

export interface ItemKeepVerdict {
  tpl: string;
  totalNeeded: number;
  taskNeeded: number;
  hideoutNeeded: number;
  firNeeded: number;
  nonFirNeeded: number;
  inStashTotal: number;
  inStashFir: number;
  inStashNonFir: number;
  equippedTotal: number;
  equippedFir: number;
  equippedProtected: number;
  surplusTotal: number;
  surplusFir: number;
  surplusNonFir: number;
  linkedNames: string[];
  hideoutPending: boolean;
  verdict: KeepVerdictKind;
}

export interface KeepVerdictOptions {
  pinnedCraftIds?: ReadonlySet<string> | null;
  pinnedTaskIds?: ReadonlySet<string> | null;
  craftRecipes?: readonly HideoutCraftRecipeDto[] | null;
  hideoutProgress?: HideoutProgressResponseDto | null;
  hideoutLoaded?: boolean;
  taskIndex?: BuiltTaskIndex | null;
  statusMaps?: LiveStatusMaps | null;
  protectedGearGroups?: readonly ItemAllocationGroup[] | null;
  prepared?: PreparedKeepVerdictReservation | null;
}

interface PreparedStackPoolEntry {
  stack: RequiredItemInventoryStackDto;
  tplLower: string;
  remaining: number;
  idx: number;
  poolIdx: number;
}

interface PreparedScopedCommitment {
  orderIdx: number;
  commitment: ItemAllocationCommitment;
  tplSet: Set<string>;
  tplOrder: Map<string, number>;
  qualifiers: ItemQualifierInfo;
  specificity: number;
  isRaidConstraint: boolean;
  initialDemand: number;
  remainingDemand: number;
}

export interface PreparedKeepVerdictTplBucket {
  stacks: readonly PreparedStackPoolEntry[];
  rawStacks: readonly RequiredItemInventoryStackDto[];
  scopedCommitments: readonly PreparedScopedCommitment[];
  hasDemand: boolean;
}

export interface PreparedKeepVerdictReservation {
  hideoutPending: boolean;
  stackPool: readonly PreparedStackPoolEntry[];
  allScoped: readonly PreparedScopedCommitment[];
  claimedByScoped: ReadonlyMap<PreparedScopedCommitment, ReadonlyMap<number, number>>;
  byTpl: ReadonlyMap<string, PreparedKeepVerdictTplBucket>;
  byKey: ReadonlyMap<string, ItemAllocationGroup>;
  rawStacksByTpl: ReadonlyMap<string, readonly RequiredItemInventoryStackDto[]>;
  demandedTpls: ReadonlySet<string>;
}

const EMPTY_QUALIFIERS: ItemQualifierInfo = {
  dogtagLevel: null,
  minDurability: null,
  maxDurability: null,
  isEncoded: false,
};

function qualifierSpecificityScore(q: ItemQualifierInfo): number {
  let score = 0;
  if (q.dogtagLevel !== null && q.dogtagLevel > 0) score++;
  if (q.minDurability !== null) score++;
  if (q.maxDurability !== null) score++;
  if (q.isEncoded) score++;
  return score;
}

function buildQualifiersSignature(q: ItemQualifierInfo): string {
  return `${q.dogtagLevel ?? ""}|${q.minDurability ?? ""}|${q.maxDurability ?? ""}|${q.isEncoded ? "1" : "0"}`;
}

function buildEffectiveGroupsWithPinnedCrafts(
  baseGroups: readonly ItemAllocationGroup[],
  options?: KeepVerdictOptions
): ItemAllocationGroup[] {
  const hasExistingCraftCommitments = baseGroups.some((g) =>
    g.commitments.some((c) => Boolean(c.taskId?.startsWith("craft:")))
  );
  if (hasExistingCraftCommitments || !options) {
    return [...baseGroups];
  }

  const allRecipes = options.craftRecipes ?? options.hideoutProgress?.craftRecipes ?? [];
  if (allRecipes.length === 0) {
    return [...baseGroups];
  }

  let pinnedRecipes: HideoutCraftRecipeDto[];
  if (options.pinnedCraftIds && options.pinnedCraftIds.size > 0) {
    const pinnedLower = new Set<string>();
    for (const id of options.pinnedCraftIds) {
      const norm = id.trim().toLowerCase();
      if (norm) pinnedLower.add(norm);
    }
    pinnedRecipes = allRecipes.filter((r) => {
      const key = r.recipeId?.trim().toLowerCase();
      return Boolean(key && pinnedLower.has(key));
    });
  } else if (options.craftRecipes && options.craftRecipes.length > 0 && !options.pinnedCraftIds) {
    pinnedRecipes = [...options.craftRecipes];
  } else {
    return [...baseGroups];
  }

  if (pinnedRecipes.length === 0) {
    return [...baseGroups];
  }

  const clonedGroups: ItemAllocationGroup[] = baseGroups.map((g) => ({
    ...g,
    commitments: [...g.commitments],
  }));
  const singleGroupByLowerTpl = new Map<string, ItemAllocationGroup>();
  for (const g of clonedGroups) {
    if (g.targetItemTpls.length === 1 && qualifierSpecificityScore(g.qualifiers) === 0) {
      singleGroupByLowerTpl.set(g.targetItemTpls[0].trim().toLowerCase(), g);
    }
  }

  const ensureSingleGroup = (tpl: string, label: string): ItemAllocationGroup => {
    const lower = tpl.toLowerCase();
    let group = singleGroupByLowerTpl.get(lower);
    if (!group) {
      const key = `Single|${buildQualifiersSignature(EMPTY_QUALIFIERS)}|${lower}`;
      group = {
        key,
        title: label,
        isCurrency: isCurrencyTemplateId(tpl),
        targetItemTpls: [tpl],
        targetItemLabels: [label],
        qualifiers: EMPTY_QUALIFIERS,
        hasFirRequirement: false,
        hasKappaRequirement: false,
        hasActiveRequirement: true,
        hasTaskSource: false,
        hasHideoutSource: true,
        totalNeeded: 0,
        firNeeded: 0,
        nonFirNeeded: 0,
        taskNeeded: 0,
        hideoutNeeded: 0,
        isContended: false,
        inStashTotal: 0,
        inStashFir: 0,
        equippedTotal: 0,
        equippedFir: 0,
        allocatedTotal: 0,
        shortageTotal: 0,
        activeNeeded: 0,
        activeAllocated: 0,
        activeShortage: 0,
        commitments: [],
      };
      singleGroupByLowerTpl.set(lower, group);
      clonedGroups.push(group);
    }
    return group;
  };

  const toolByLowerTpl = new Map<
    string,
    {
      tpl: string;
      label: string;
      maxTotal: number;
      maxFir: number;
      primaryRecipe: HideoutCraftRecipeDto;
      recipeCount: number;
    }
  >();

  for (const recipe of pinnedRecipes) {
    const craftTitle = recipe.endProductLabel?.trim() || recipe.recipeId;
    const areaName = recipe.areaName?.trim() || "Hideout";
    for (let idx = 0; idx < (recipe.ingredients ?? []).length; idx++) {
      const ing = recipe.ingredients[idx];
      const tpl = ing.templateId?.trim();
      const count = Math.max(0, ing.count ?? 0);
      if (!tpl || count <= 0) continue;
      const lower = tpl.toLowerCase();
      const label = ing.label?.trim() || tpl;

      if (ing.isTool) {
        const prev = toolByLowerTpl.get(lower);
        if (!prev) {
          toolByLowerTpl.set(lower, {
            tpl,
            label,
            maxTotal: count,
            maxFir: ing.requiresFoundInRaid ? count : 0,
            primaryRecipe: recipe,
            recipeCount: 1,
          });
        } else {
          prev.maxTotal = Math.max(prev.maxTotal, count);
          if (ing.requiresFoundInRaid) {
            prev.maxFir = Math.max(prev.maxFir, count);
          }
          prev.recipeCount += 1;
        }
        continue;
      }

      const group = ensureSingleGroup(tpl, label);
      group.commitments.push({
        id: `craft|${recipe.recipeId}|${idx}`,
        groupKey: group.key,
        source: "hideout",
        tier: "active",
        taskId: `craft:${recipe.recipeId}`,
        taskTitle: craftTitle,
        traderId: null,
        traderName: areaName,
        objectiveId: `craft:${recipe.recipeId}:${idx}`,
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
    const group = ensureSingleGroup(tool.tpl, tool.label);
    const primary = tool.primaryRecipe;
    const baseTitle = primary.endProductLabel?.trim() || primary.recipeId;
    const title = tool.recipeCount > 1 ? `${baseTitle} (+${tool.recipeCount - 1})` : baseTitle;
    const areaName = primary.areaName?.trim() || "Hideout";
    const firCount = Math.min(tool.maxTotal, tool.maxFir);
    const nonFirCount = Math.max(0, tool.maxTotal - firCount);

    let existingFir = 0;
    let existingNonFir = 0;
    for (const c of group.commitments) {
      if (c.objectiveType === "CraftTool" || c.remainingNeeded <= 0) continue;
      const isUnpinnedLockedTask =
        c.source === "task" &&
        c.tier === "locked" &&
        !(c.taskId && options?.pinnedTaskIds?.has(c.taskId));
      if (isUnpinnedLockedTask) continue;
      if (c.foundInRaid) existingFir += c.remainingNeeded;
      else existingNonFir += c.remainingNeeded;
    }
    const netFirCount = Math.max(0, firCount - existingFir);
    const netNonFirCount = Math.max(0, nonFirCount - existingNonFir);

    if (netFirCount > 0) {
      group.commitments.push({
        id: `craft|tool|${lower}|fir`,
        groupKey: group.key,
        source: "hideout",
        tier: "active",
        taskId: `craft:${primary.recipeId}`,
        taskTitle: title,
        traderId: null,
        traderName: areaName,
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
        groupKey: group.key,
        source: "hideout",
        tier: "active",
        taskId: `craft:${primary.recipeId}`,
        taskTitle: title,
        traderId: null,
        traderName: areaName,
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

  return clonedGroups;
}

function clampSurplusBreakdown(
  surplusFir: number,
  surplusNonFir: number,
  targetSurplusTotal: number
): { surplusFir: number; surplusNonFir: number; surplusTotal: number } {
  const clampedTotal = Math.max(0, targetSurplusTotal);
  const currentSum = surplusFir + surplusNonFir;
  if (currentSum <= clampedTotal) {
    return { surplusFir, surplusNonFir, surplusTotal: currentSum };
  }
  let excess = currentSum - clampedTotal;
  const reduceNonFir = Math.min(surplusNonFir, excess);
  const nextNonFir = surplusNonFir - reduceNonFir;
  excess -= reduceNonFir;
  const reduceFir = Math.min(surplusFir, excess);
  const nextFir = surplusFir - reduceFir;
  return {
    surplusFir: nextFir,
    surplusNonFir: nextNonFir,
    surplusTotal: nextFir + nextNonFir,
  };
}

export function computeKeepVerdict(
  primaryTpl: string,
  commitments: readonly ItemAllocationCommitment[],
  inStashTotal: number,
  inStashFir: number,
  equippedTotal = 0,
  equippedFir = 0,
  options?: Pick<KeepVerdictOptions, "hideoutLoaded">
): ItemKeepVerdict {
  const hideoutPending = options?.hideoutLoaded === false;
  let totalNeeded = 0;
  let taskNeeded = 0;
  let hideoutNeeded = 0;
  let firNeeded = 0;
  let nonFirNeeded = 0;
  const linkedNames: string[] = [];
  const seenLinked = new Set<string>();

  for (const c of commitments) {
    if (c.remainingNeeded <= 0) {
      continue;
    }
    totalNeeded += c.remainingNeeded;
    if (c.source === "task") {
      taskNeeded += c.remainingNeeded;
    } else if (c.source === "hideout") {
      hideoutNeeded += c.remainingNeeded;
    }

    if (c.foundInRaid) {
      firNeeded += c.remainingNeeded;
    } else {
      nonFirNeeded += c.remainingNeeded;
    }

    const name = c.taskTitle.trim();
    if (name && !seenLinked.has(name)) {
      seenLinked.add(name);
      linkedNames.push(name);
    }
  }

  const inStashNonFir = Math.max(0, inStashTotal - inStashFir);
  const clampedEquippedTotal = Math.min(inStashTotal, Math.max(0, equippedTotal));
  const clampedEquippedFir = Math.min(inStashFir, clampedEquippedTotal, Math.max(0, equippedFir));
  const clampedEquippedNonFir = Math.min(
    inStashNonFir,
    Math.max(0, clampedEquippedTotal - clampedEquippedFir)
  );

  // 1. Satisfy firNeeded strictly from owned FIR copies (non-FIR can never satisfy FIR).
  const remFir = Math.max(0, inStashFir - firNeeded);
  const firShortfall = Math.max(0, firNeeded - inStashFir);

  // 2. Satisfy nonFirNeeded from owned non-FIR first, then any deficit from remaining FIR.
  const usedNonFir = Math.min(inStashNonFir, nonFirNeeded);
  const nonFirDeficit = nonFirNeeded - usedNonFir;
  const remFirAfter = Math.max(0, remFir - nonFirDeficit);
  const nonFirShortfall = Math.max(0, nonFirDeficit - remFir);
  const shortfall = firShortfall + nonFirShortfall;

  // 3. Raw leftovers after fulfilling FIR and non-FIR demands.
  const rawSurplusNonFir = Math.max(0, inStashNonFir - usedNonFir);
  const rawSurplusFir = remFirAfter;
  const rawSurplusTotal = rawSurplusNonFir + rawSurplusFir;

  // 4. Deduct protected equipped FIR copies from raw FIR surplus FIRST, and equipped non-FIR
  //    copies from raw non-FIR surplus FIRST, spilling any unabsorbed equipped count afterward.
  const primaryDeductFir = Math.min(rawSurplusFir, clampedEquippedFir);
  const primaryDeductNonFir = Math.min(rawSurplusNonFir, clampedEquippedNonFir);
  const unabsorbedEquipped = Math.max(
    0,
    clampedEquippedTotal - (primaryDeductFir + primaryDeductNonFir)
  );
  const spillDeductNonFir = Math.min(rawSurplusNonFir - primaryDeductNonFir, unabsorbedEquipped);
  const spillDeductFir = Math.min(
    rawSurplusFir - primaryDeductFir,
    unabsorbedEquipped - spillDeductNonFir
  );
  const deductFromFir = primaryDeductFir + spillDeductFir;
  const deductFromNonFir = primaryDeductNonFir + spillDeductNonFir;
  const equippedProtected = deductFromFir + deductFromNonFir;
  const afterEqNonFir = rawSurplusNonFir - deductFromNonFir;
  const afterEqFir = rawSurplusFir - deductFromFir;

  // When only FIR copies are needed (nonFirNeeded === 0) and non-FIR copies exist, non-FIR copies
  // can never satisfy FIR demand, so expose sellable non-FIR surplus cleanly as "surplus".
  const hasPureFirShortfallWithSellableNonFir =
    firNeeded > inStashFir && nonFirNeeded === 0 && afterEqNonFir > 0;
  const maxSellableAboveTotalNeed = Math.max(0, inStashTotal - totalNeeded - equippedProtected);
  const rawTargetSurplusTotal = hasPureFirShortfallWithSellableNonFir
    ? afterEqFir + afterEqNonFir
    : shortfall > 0
      ? Math.min(afterEqFir + afterEqNonFir, maxSellableAboveTotalNeed)
      : afterEqFir + afterEqNonFir;

  const clamped = hideoutPending
    ? { surplusFir: 0, surplusNonFir: 0, surplusTotal: 0 }
    : clampSurplusBreakdown(afterEqFir, afterEqNonFir, rawTargetSurplusTotal);
  const { surplusFir, surplusNonFir, surplusTotal } = clamped;

  let verdict: KeepVerdictKind;
  if (hideoutPending) {
    verdict = "keep";
  } else if (totalNeeded === 0 && surplusTotal === inStashTotal) {
    verdict = "safe_to_sell";
  } else if (inStashTotal <= 0) {
    verdict = "keep";
  } else if (rawSurplusTotal > 0 && surplusTotal === 0) {
    // Every extra copy is either protecting a mixed shortfall or currently equipped on the PMC.
    verdict = "keep";
  } else if (surplusTotal > 0) {
    verdict = "surplus";
  } else {
    verdict = "keep";
  }

  return {
    tpl: primaryTpl,
    totalNeeded,
    taskNeeded,
    hideoutNeeded,
    firNeeded,
    nonFirNeeded,
    inStashTotal,
    inStashFir,
    inStashNonFir,
    equippedTotal: clampedEquippedTotal,
    equippedFir: clampedEquippedFir,
    equippedProtected,
    surplusTotal,
    surplusFir,
    surplusNonFir,
    linkedNames,
    hideoutPending,
    verdict,
  };
}

function resolveProtectedGearGroups(
  allocationResult: ItemAllocationResult,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  options?: KeepVerdictOptions
): readonly ItemAllocationGroup[] {
  if (allocationResult.protectedGearGroups) {
    return allocationResult.protectedGearGroups;
  }
  if (options?.protectedGearGroups) {
    return options.protectedGearGroups;
  }
  if (options?.taskIndex) {
    return collectProtectedRaidConstraintGroups(
      options.taskIndex,
      options.statusMaps,
      inventoryStacks
    );
  }
  return [];
}

function prepareKeepVerdictReservationFromGroups(
  effectiveGroups: readonly ItemAllocationGroup[],
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  options?: KeepVerdictOptions
): PreparedKeepVerdictReservation {
  const hideoutPending = options?.hideoutLoaded === false;

  const stackPool: PreparedStackPoolEntry[] = [];
  const stacksByTpl = new Map<string, PreparedStackPoolEntry[]>();
  const rawStacksByTpl = new Map<string, RequiredItemInventoryStackDto[]>();

  const rawStacks = inventoryStacks ?? [];
  for (let i = 0; i < rawStacks.length; i++) {
    const stack = rawStacks[i];
    const tplLower = stack.templateId?.trim().toLowerCase() ?? "";
    if (!tplLower || stack.count <= 0) continue;
    const entry: PreparedStackPoolEntry = {
      stack,
      tplLower,
      remaining: stack.count,
      idx: i,
      poolIdx: stackPool.length,
    };
    stackPool.push(entry);

    const poolBucket = stacksByTpl.get(tplLower);
    if (poolBucket) poolBucket.push(entry);
    else stacksByTpl.set(tplLower, [entry]);

    const rawBucket = rawStacksByTpl.get(tplLower);
    if (rawBucket) rawBucket.push(stack);
    else rawStacksByTpl.set(tplLower, [stack]);
  }

  const allScoped: PreparedScopedCommitment[] = [];
  const scopedByTpl = new Map<string, PreparedScopedCommitment[]>();
  const byKey = new Map<string, ItemAllocationGroup>();
  const seenCommitmentIds = new Set<string>();

  for (const group of effectiveGroups) {
    if (!byKey.has(group.key)) {
      byKey.set(group.key, group);
    }
    const orderedLowers: string[] = [];
    const tplOrder = new Map<string, number>();
    for (const rawTpl of group.targetItemTpls) {
      const lower = rawTpl.trim().toLowerCase();
      if (lower && !tplOrder.has(lower)) {
        tplOrder.set(lower, orderedLowers.length);
        orderedLowers.push(lower);
      }
    }
    if (orderedLowers.length === 0) continue;
    const gTplSet = new Set(orderedLowers);
    const specificity = qualifierSpecificityScore(group.qualifiers);

    for (const c of group.commitments) {
      if (c.remainingNeeded <= 0 || seenCommitmentIds.has(c.id)) continue;
      seenCommitmentIds.add(c.id);
      const commitment: PreparedScopedCommitment = {
        orderIdx: allScoped.length,
        commitment: c,
        tplSet: gTplSet,
        tplOrder,
        qualifiers: group.qualifiers,
        specificity,
        isRaidConstraint: c.objectiveType === "RaidConstraint",
        initialDemand: c.remainingNeeded,
        remainingDemand: c.remainingNeeded,
      };
      allScoped.push(commitment);
      for (const lower of orderedLowers) {
        const list = scopedByTpl.get(lower);
        if (list) list.push(commitment);
        else scopedByTpl.set(lower, [commitment]);
      }
    }
  }

  // Consistent, query-independent pool reservation with bottleneck augmenting-path reassignment so
  // AnyOf sibling queries never contradict each other by each blaming the other sibling.
  const orderedCommitments = [...allScoped].sort((a, b) => {
    if (a.commitment.foundInRaid !== b.commitment.foundInRaid) {
      return a.commitment.foundInRaid ? -1 : 1;
    }
    if (b.specificity !== a.specificity) return b.specificity - a.specificity;
    if (a.tplSet.size !== b.tplSet.size) return a.tplSet.size - b.tplSet.size;
    if (a.isRaidConstraint !== b.isRaidConstraint) return a.isRaidConstraint ? 1 : -1;
    const gCmp = a.commitment.groupKey.localeCompare(b.commitment.groupKey);
    if (gCmp !== 0) return gCmp;
    return a.commitment.id.localeCompare(b.commitment.id);
  });

  const compareCandidatesForScoped = (
    commitment: PreparedScopedCommitment,
    a: PreparedStackPoolEntry,
    b: PreparedStackPoolEntry
  ): number => {
    if (!commitment.commitment.foundInRaid && a.stack.foundInRaid !== b.stack.foundInRaid) {
      return a.stack.foundInRaid ? 1 : -1;
    }
    const dogA = a.stack.dogtagLevel ?? -1;
    const dogB = b.stack.dogtagLevel ?? -1;
    if (dogA !== dogB) return dogA - dogB;
    const durA = a.stack.durabilityPercent ?? -1;
    const durB = b.stack.durabilityPercent ?? -1;
    if (durA !== durB) return durA - durB;
    if (a.tplLower !== b.tplLower) {
      const ordA = commitment.tplOrder.get(a.tplLower) ?? Number.MAX_SAFE_INTEGER;
      const ordB = commitment.tplOrder.get(b.tplLower) ?? Number.MAX_SAFE_INTEGER;
      if (ordA !== ordB) return ordA - ordB;
      return a.tplLower.localeCompare(b.tplLower);
    }
    return a.idx - b.idx;
  };

  const flowSolver = new BipartiteFlowSolver<PreparedStackPoolEntry, PreparedScopedCommitment>({
    pools: stackPool,
    getEligibleTpls: (commitment) => commitment.tplSet,
    canSatisfy: (entry, _poolIdx, commitment) =>
      stackMatchesQualifiers(commitment.tplSet, commitment.qualifiers, entry.stack) &&
      (!commitment.commitment.foundInRaid || entry.stack.foundInRaid === true),
    compareRootPools: (commitment, aIdx, bIdx) =>
      compareCandidatesForScoped(commitment, stackPool[aIdx], stackPool[bIdx]),
    compareRelocationPools: (holder, aIdx, bIdx) =>
      compareCandidatesForScoped(holder, stackPool[aIdx], stackPool[bIdx]),
  });

  for (const commitment of orderedCommitments) {
    if (commitment.remainingDemand <= 0) continue;
    const candidateIndices = flowSolver.getEligiblePoolIndices(commitment, {
      onlyRemaining: true,
      comparator: (aIdx, bIdx) =>
        compareCandidatesForScoped(commitment, stackPool[aIdx], stackPool[bIdx]),
    });

    for (let i = 0; i < candidateIndices.length; i++) {
      if (commitment.remainingDemand <= 0) break;
      const poolIdx = candidateIndices[i];
      const take = Math.min(commitment.remainingDemand, stackPool[poolIdx].remaining);
      flowSolver.consumeDirect(commitment, poolIdx, take);
      commitment.remainingDemand -= take;
    }

    if (commitment.remainingDemand > 0) {
      const augmented = flowSolver.augment(commitment, commitment.remainingDemand);
      commitment.remainingDemand -= augmented;
    }
  }

  const claimedByScoped = flowSolver.claimedByCommitment;

  // Precompute exact per-TPL active demand so search scoring can check `hasDemand` in O(1).
  const demandedTpls = new Set<string>();
  for (const commitment of allScoped) {
    if (!commitment.isRaidConstraint) {
      for (const tpl of commitment.tplSet) {
        demandedTpls.add(tpl);
      }
      continue;
    }
    const claims = claimedByScoped.get(commitment);
    if (!claims || claims.size === 0) {
      for (const tpl of commitment.tplSet) {
        demandedTpls.add(tpl);
      }
      continue;
    }
    let totalClaimed = 0;
    const claimedPerTpl = new Map<string, number>();
    for (const [poolIdx, qty] of claims.entries()) {
      totalClaimed += qty;
      const tpl = stackPool[poolIdx].tplLower;
      claimedPerTpl.set(tpl, (claimedPerTpl.get(tpl) ?? 0) + qty);
    }
    for (const tpl of commitment.tplSet) {
      const claimedFromOutside = totalClaimed - (claimedPerTpl.get(tpl) ?? 0);
      if (commitment.initialDemand - claimedFromOutside > 0) {
        demandedTpls.add(tpl);
      }
    }
  }

  const byTpl = new Map<string, PreparedKeepVerdictTplBucket>();
  const allIndexedTpls = new Set<string>([...stacksByTpl.keys(), ...scopedByTpl.keys()]);
  for (const tpl of allIndexedTpls) {
    byTpl.set(tpl, {
      stacks: stacksByTpl.get(tpl) ?? [],
      rawStacks: rawStacksByTpl.get(tpl) ?? [],
      scopedCommitments: scopedByTpl.get(tpl) ?? [],
      hasDemand: demandedTpls.has(tpl),
    });
  }

  return {
    hideoutPending,
    stackPool,
    allScoped,
    claimedByScoped,
    byTpl,
    byKey,
    rawStacksByTpl,
    demandedTpls,
  };
}

/**
 * Stage 1 of the two-stage keep-verdict evaluator: solves the query-independent
 * bipartite commitment reservation ONCE and indexes supply/demand by TPL (`byTpl`)
 * and group key (`byKey`) so individual items/groups project in O(deg(tpl)).
 */
export function prepareKeepVerdictReservation(
  allocationResult: ItemAllocationResult,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  options?: KeepVerdictOptions
): PreparedKeepVerdictReservation {
  const protectedGearGroups = resolveProtectedGearGroups(
    allocationResult,
    inventoryStacks,
    options
  );
  const effectiveGroups = [
    ...buildEffectiveGroupsWithPinnedCrafts(allocationResult.groups, options),
    ...protectedGearGroups,
  ];
  return prepareKeepVerdictReservationFromGroups(effectiveGroups, inventoryStacks, options);
}

export function hasKeepVerdictDemandForTpl(
  prepared: PreparedKeepVerdictReservation,
  tplLower: string
): boolean {
  return prepared.demandedTpls.has(tplLower);
}

export function hasKeepVerdictStashForTpl(
  prepared: PreparedKeepVerdictReservation,
  tplLower: string
): boolean {
  return prepared.rawStacksByTpl.has(tplLower);
}

function projectKeepVerdictFromPrepared(
  prepared: PreparedKeepVerdictReservation,
  primaryTpl: string,
  targetStacks: readonly PreparedStackPoolEntry[],
  relevantScoped: readonly PreparedScopedCommitment[]
): ItemKeepVerdict {
  const { hideoutPending } = prepared;

  let inStashTotal = 0;
  let inStashFir = 0;
  let equippedTotal = 0;
  let equippedFir = 0;
  let rawSurplusFir = 0;
  let rawSurplusNonFir = 0;

  // Fast O(1) path for items with zero active demand and zero owned stash stacks.
  if (targetStacks.length === 0 && relevantScoped.length === 0) {
    return {
      tpl: primaryTpl,
      totalNeeded: 0,
      taskNeeded: 0,
      hideoutNeeded: 0,
      firNeeded: 0,
      nonFirNeeded: 0,
      inStashTotal: 0,
      inStashFir: 0,
      inStashNonFir: 0,
      equippedTotal: 0,
      equippedFir: 0,
      equippedProtected: 0,
      surplusTotal: 0,
      surplusFir: 0,
      surplusNonFir: 0,
      linkedNames: [],
      hideoutPending,
      verdict: hideoutPending ? "keep" : "safe_to_sell",
    };
  }

  const targetPoolIdxSet = new Set<number>();
  for (let i = 0; i < targetStacks.length; i++) {
    const entry = targetStacks[i];
    targetPoolIdxSet.add(entry.poolIdx);
    const { stack } = entry;
    inStashTotal += stack.count;
    const eq = getStackEquippedCount(stack);
    equippedTotal += eq;
    if (stack.foundInRaid === true) {
      inStashFir += stack.count;
      equippedFir += eq;
      if (entry.remaining > 0) {
        rawSurplusFir += entry.remaining;
      }
    } else if (entry.remaining > 0) {
      rawSurplusNonFir += entry.remaining;
    }
  }

  let totalNeeded = 0;
  let taskNeeded = 0;
  let hideoutNeeded = 0;
  let firNeeded = 0;
  let nonFirNeeded = 0;
  let residualTargetNonFirDemand = 0;
  let residualTargetTotalDemand = 0;
  const linkedNames: string[] = [];
  const seenLinked = new Set<string>();

  for (let i = 0; i < relevantScoped.length; i++) {
    const commitment = relevantScoped[i];
    const claims = prepared.claimedByScoped.get(commitment);
    let claimedFromOutside = 0;
    if (claims) {
      for (const [poolIdx, qty] of claims.entries()) {
        if (!targetPoolIdxSet.has(poolIdx)) {
          claimedFromOutside += qty;
        }
      }
    }

    const demandAfterOutside = Math.max(0, commitment.initialDemand - claimedFromOutside);
    const countedNeeded = commitment.isRaidConstraint
      ? demandAfterOutside
      : commitment.initialDemand;
    if (countedNeeded > 0) {
      const c = commitment.commitment;
      totalNeeded += countedNeeded;
      if (c.source === "task") taskNeeded += countedNeeded;
      else if (c.source === "hideout") hideoutNeeded += countedNeeded;
      if (c.foundInRaid) firNeeded += countedNeeded;
      else nonFirNeeded += countedNeeded;

      const name = c.taskTitle.trim();
      if (name && !seenLinked.has(name)) {
        seenLinked.add(name);
        linkedNames.push(name);
      }
    }

    if (demandAfterOutside > 0 && targetStacks.length > 0) {
      const matchesAnyTarget = targetStacks.some((entry) =>
        stackMatchesQualifiers(commitment.tplSet, commitment.qualifiers, entry.stack)
      );
      if (matchesAnyTarget) {
        residualTargetTotalDemand += demandAfterOutside;
        if (!commitment.commitment.foundInRaid) {
          residualTargetNonFirDemand += demandAfterOutside;
        }
      }
    }
  }

  const inStashNonFir = Math.max(0, inStashTotal - inStashFir);
  const clampedEquippedTotal = Math.min(inStashTotal, Math.max(0, equippedTotal));
  const clampedEquippedFir = Math.min(inStashFir, clampedEquippedTotal, Math.max(0, equippedFir));
  const clampedEquippedNonFir = Math.min(
    inStashNonFir,
    Math.max(0, clampedEquippedTotal - clampedEquippedFir)
  );

  if (inStashTotal <= 0) {
    return {
      tpl: primaryTpl,
      totalNeeded,
      taskNeeded,
      hideoutNeeded,
      firNeeded,
      nonFirNeeded,
      inStashTotal: 0,
      inStashFir: 0,
      inStashNonFir: 0,
      equippedTotal: 0,
      equippedFir: 0,
      equippedProtected: 0,
      surplusTotal: 0,
      surplusFir: 0,
      surplusNonFir: 0,
      linkedNames,
      hideoutPending,
      verdict: hideoutPending || totalNeeded > 0 ? "keep" : "safe_to_sell",
    };
  }

  const rawSurplusTotal = rawSurplusFir + rawSurplusNonFir;

  // Check whether any remaining unconsumed target stack matches qualifiers of an unmet FIR commitment
  // while mixed non-FIR demand is also present on those stacks.
  const hasUnmetCompatibleFirDemand = relevantScoped.some(
    (commitment) =>
      commitment.remainingDemand > 0 &&
      commitment.commitment.foundInRaid &&
      targetStacks.some(
        (entry) =>
          entry.remaining > 0 &&
          stackMatchesQualifiers(commitment.tplSet, commitment.qualifiers, entry.stack)
      )
  );

  // Deduct equipped FIR from FIR surplus FIRST, equipped non-FIR from non-FIR surplus FIRST.
  const primaryDeductFir = Math.min(rawSurplusFir, clampedEquippedFir);
  const primaryDeductNonFir = Math.min(rawSurplusNonFir, clampedEquippedNonFir);
  const unabsorbedEquipped = Math.max(
    0,
    clampedEquippedTotal - (primaryDeductFir + primaryDeductNonFir)
  );
  const spillDeductNonFir = Math.min(rawSurplusNonFir - primaryDeductNonFir, unabsorbedEquipped);
  const spillDeductFir = Math.min(
    rawSurplusFir - primaryDeductFir,
    unabsorbedEquipped - spillDeductNonFir
  );
  const deductFromFir = primaryDeductFir + spillDeductFir;
  const deductFromNonFir = primaryDeductNonFir + spillDeductNonFir;
  const equippedProtected = deductFromFir + deductFromNonFir;

  const afterEqFir = rawSurplusFir - deductFromFir;
  const afterEqNonFir = rawSurplusNonFir - deductFromNonFir;

  const shouldClampMixedFirShortfall =
    hasUnmetCompatibleFirDemand && residualTargetNonFirDemand > 0;
  const maxSellableAboveTargetNeed = Math.max(
    0,
    inStashTotal - residualTargetTotalDemand - equippedProtected
  );
  const rawTargetSurplusTotal = shouldClampMixedFirShortfall
    ? Math.min(afterEqFir + afterEqNonFir, maxSellableAboveTargetNeed)
    : afterEqFir + afterEqNonFir;

  const clamped = hideoutPending
    ? { surplusFir: 0, surplusNonFir: 0, surplusTotal: 0 }
    : clampSurplusBreakdown(afterEqFir, afterEqNonFir, rawTargetSurplusTotal);
  const { surplusFir, surplusNonFir, surplusTotal } = clamped;

  let verdict: KeepVerdictKind;
  if (hideoutPending) {
    verdict = "keep";
  } else if (rawSurplusTotal > 0 && surplusTotal === 0) {
    verdict = "keep";
  } else if (totalNeeded === 0 && surplusTotal === inStashTotal) {
    verdict = "safe_to_sell";
  } else if (surplusTotal > 0) {
    verdict = "surplus";
  } else {
    verdict = "keep";
  }

  return {
    tpl: primaryTpl,
    totalNeeded,
    taskNeeded,
    hideoutNeeded,
    firNeeded,
    nonFirNeeded,
    inStashTotal,
    inStashFir,
    inStashNonFir,
    equippedTotal: clampedEquippedTotal,
    equippedFir: clampedEquippedFir,
    equippedProtected,
    surplusTotal,
    surplusFir,
    surplusNonFir,
    linkedNames,
    hideoutPending,
    verdict,
  };
}

/**
 * Stage 2 projection for a single item template ID in O(deg(tpl)) time.
 */
export function projectItemKeepVerdict(
  prepared: PreparedKeepVerdictReservation,
  tpl: string
): ItemKeepVerdict {
  const trimmedTpl = tpl.trim();
  const normTpl = trimmedTpl.toLowerCase();
  if (!normTpl) {
    return computeKeepVerdict(trimmedTpl, [], 0, 0, 0, 0, {
      hideoutLoaded: !prepared.hideoutPending,
    });
  }
  const bucket = prepared.byTpl.get(normTpl);
  if (!bucket) {
    return projectKeepVerdictFromPrepared(prepared, trimmedTpl, [], []);
  }
  return projectKeepVerdictFromPrepared(
    prepared,
    trimmedTpl,
    bucket.stacks,
    bucket.scopedCommitments
  );
}

/**
 * Stage 2 projection for an `ItemAllocationGroup` in O(deg(group)) time.
 */
export function projectGroupKeepVerdict(
  prepared: PreparedKeepVerdictReservation,
  group: ItemAllocationGroup
): ItemKeepVerdict {
  const tplSet = new Set(group.targetItemTpls.map((t) => t.trim().toLowerCase()).filter(Boolean));
  const primaryTpl = group.targetItemTpls[0]?.trim() ?? "";

  if (tplSet.size === 0) {
    return computeKeepVerdict(primaryTpl, group.commitments, 0, 0, 0, 0, {
      hideoutLoaded: !prepared.hideoutPending,
    });
  }

  const targetStacks: PreparedStackPoolEntry[] = [];
  let relevantScoped: readonly PreparedScopedCommitment[];

  if (tplSet.size === 1) {
    const [onlyTpl] = tplSet;
    const bucket = prepared.byTpl.get(onlyTpl);
    if (bucket) {
      for (const entry of bucket.stacks) {
        if (stackMatchesQualifiers(tplSet, group.qualifiers, entry.stack)) {
          targetStacks.push(entry);
        }
      }
      relevantScoped = bucket.scopedCommitments;
    } else {
      relevantScoped = [];
    }
  } else {
    const seenScoped = new Set<PreparedScopedCommitment>();
    const mergedScoped: PreparedScopedCommitment[] = [];
    for (const tpl of tplSet) {
      const bucket = prepared.byTpl.get(tpl);
      if (!bucket) continue;
      for (const entry of bucket.stacks) {
        if (stackMatchesQualifiers(tplSet, group.qualifiers, entry.stack)) {
          targetStacks.push(entry);
        }
      }
      for (const commitment of bucket.scopedCommitments) {
        if (!seenScoped.has(commitment)) {
          seenScoped.add(commitment);
          mergedScoped.push(commitment);
        }
      }
    }
    if (mergedScoped.length > 1) {
      // Preserve allScoped insertion order for consistent linkedNames output.
      mergedScoped.sort((a, b) => a.orderIdx - b.orderIdx);
    }
    relevantScoped = mergedScoped;
  }

  return projectKeepVerdictFromPrepared(prepared, primaryTpl, targetStacks, relevantScoped);
}

export function evaluateItemKeepVerdict(
  tpl: string,
  allocationResult: ItemAllocationResult,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  options?: KeepVerdictOptions
): ItemKeepVerdict {
  if (options?.prepared) {
    return projectItemKeepVerdict(options.prepared, tpl);
  }
  const trimmedTpl = tpl.trim();
  if (!trimmedTpl) {
    return computeKeepVerdict(trimmedTpl, [], 0, 0, 0, 0, options);
  }
  const prepared = prepareKeepVerdictReservation(allocationResult, inventoryStacks, options);
  return projectItemKeepVerdict(prepared, trimmedTpl);
}

export function evaluateGroupKeepVerdict(
  group: ItemAllocationGroup,
  fullAllocation: ItemAllocationResult,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  options?: KeepVerdictOptions
): ItemKeepVerdict {
  if (options?.prepared?.byKey.has(group.key)) {
    return projectGroupKeepVerdict(options.prepared, group);
  }
  const tplSet = new Set(group.targetItemTpls.map((t) => t.trim().toLowerCase()).filter(Boolean));
  const primaryTpl = group.targetItemTpls[0]?.trim() ?? "";

  if (tplSet.size === 0) {
    return computeKeepVerdict(primaryTpl, group.commitments, 0, 0, 0, 0, options);
  }

  const baseWithGroup = fullAllocation.groups.some((g) => g.key === group.key)
    ? fullAllocation.groups
    : [...fullAllocation.groups, group];
  const protectedGearGroups = resolveProtectedGearGroups(fullAllocation, inventoryStacks, options);
  const effectiveGroups = [
    ...buildEffectiveGroupsWithPinnedCrafts(baseWithGroup, options),
    ...protectedGearGroups,
  ];
  const prepared = prepareKeepVerdictReservationFromGroups(
    effectiveGroups,
    inventoryStacks,
    options
  );
  return projectGroupKeepVerdict(prepared, group);
}

// ---------------------------------------------------------------------------
// 3. Hideout Craft-to-Satisfy Suggestions
// ---------------------------------------------------------------------------

export interface HideoutCraftSuggestion {
  recipe: HideoutCraftRecipeDto;
  recipeId: string;
  areaType: number;
  areaName: string;
  requiredAreaLevel: number;
  stationCurrentLevel: number;
  stationReady: boolean;
  taskUnlocked: boolean;
  isLocked?: boolean;
  hasBusyToolBlock: boolean;
  missingTaskIds: string[];
  missingTaskTitles: string[];
  ingredientsReadyCount: number;
  ingredientsTotalCount: number;
  canCraftNow: boolean;
  endProductTpl: string;
  endProductLabel: string;
  count: number;
  productionTimeSeconds: number;
  ingredients: HideoutCraftIngredientDto[];
}

export interface EvaluatedCraftRecipe {
  stationCurrentLevel: number;
  stationReady: boolean;
  taskUnlocked: boolean;
  isLocked: boolean;
  hasBusyToolBlock: boolean;
  missingTaskIds: string[];
  missingTaskTitles: string[];
  ingredientsReadyCount: number;
  ingredientsTotalCount: number;
  missingIngredientCount: number;
  missingIngredients: HideoutCraftIngredientDto[];
  canCraftNow: boolean;
}

export function getAvailableCraftIngredientCount(
  ing: Pick<HideoutCraftIngredientDto, "inStashCount" | "isTool" | "inActiveCraftCount">
): number {
  return ing.isTool
    ? Math.max(0, (ing.inStashCount ?? 0) - Math.max(0, ing.inActiveCraftCount ?? 0))
    : Math.max(0, ing.inStashCount ?? 0);
}

function buildAreaLevelMap(
  areas: readonly HideoutAreaProgressDto[] | null | undefined
): Map<number, number> {
  const map = new Map<number, number>();
  for (const area of areas ?? []) {
    map.set(area.type, area.currentLevel);
  }
  return map;
}

export function evaluateCraftReadiness(
  recipe: HideoutCraftRecipeDto,
  areaLevelByType: ReadonlyMap<number, number>,
  taskIndex: BuiltTaskIndex | null | undefined,
  statusMaps: LiveStatusMaps | null | undefined
): EvaluatedCraftRecipe {
  const stationCurrentLevel = areaLevelByType.get(recipe.areaType) ?? 0;
  const stationReady = stationCurrentLevel >= recipe.requiredAreaLevel;

  const missingTaskIds: string[] = [];
  const missingTaskTitles: string[] = [];
  const seenMissingIds = new Set<string>();

  // ProductionScheme-locked crafts unlocked at quest start (e.g. Getting Acquainted V3 flash drive)
  // have isLocked === true && isUnlocked === true while their requiredTaskIds are still Started.
  const isQuestStartSchemeUnlocked = Boolean(recipe.isLocked && recipe.isUnlocked === true);
  if (!isQuestStartSchemeUnlocked) {
    for (const rawTid of recipe.requiredTaskIds ?? []) {
      const tid = rawTid.trim();
      if (!tid || seenMissingIds.has(tid)) {
        continue;
      }
      if (getTaskStatus(tid, statusMaps) !== TaskStatus.Success) {
        seenMissingIds.add(tid);
        missingTaskIds.push(tid);
        const task = taskIndex?.taskById.get(tid);
        missingTaskTitles.push(task ? getTaskDisplayTitle(task) : tid);
      }
    }
  }

  const isEffectivelyLocked = Boolean(recipe.isLocked && !recipe.isUnlocked);
  const taskUnlocked = missingTaskIds.length === 0 && !isEffectivelyLocked;
  const ingredients = recipe.ingredients ?? [];
  const ingredientsTotalCount = ingredients.length;
  const missingIngredients: HideoutCraftIngredientDto[] = [];
  let ingredientsReadyCount = 0;
  let hasBusyToolBlock = false;

  for (const ing of ingredients) {
    // Server semantics: ing.inStashCount === looseStash + inActiveCraftCount.
    // A tool currently locked inside an active craft is NOT free to start another craft immediately.
    const totalOwned = Math.max(0, ing.inStashCount ?? 0);
    const looseAvailableNow = getAvailableCraftIngredientCount(ing);
    if (ing.isTool && totalOwned >= ing.count && looseAvailableNow < ing.count) {
      hasBusyToolBlock = true;
    }
    if (looseAvailableNow >= ing.count) {
      ingredientsReadyCount++;
    } else {
      missingIngredients.push(ing);
    }
  }

  const missingIngredientCount = missingIngredients.length;
  const canCraftNow =
    stationReady && taskUnlocked && ingredientsReadyCount === ingredientsTotalCount;

  return {
    stationCurrentLevel,
    stationReady,
    taskUnlocked,
    isLocked: isEffectivelyLocked,
    hasBusyToolBlock,
    missingTaskIds,
    missingTaskTitles,
    ingredientsReadyCount,
    ingredientsTotalCount,
    missingIngredientCount,
    missingIngredients,
    canCraftNow,
  };
}

const evaluateCraftRecipe = evaluateCraftReadiness;

function buildCraftSuggestion(
  recipe: HideoutCraftRecipeDto,
  evaluated: EvaluatedCraftRecipe
): HideoutCraftSuggestion {
  return {
    recipe,
    recipeId: recipe.recipeId,
    areaType: recipe.areaType,
    areaName: recipe.areaName,
    requiredAreaLevel: recipe.requiredAreaLevel,
    stationCurrentLevel: evaluated.stationCurrentLevel,
    stationReady: evaluated.stationReady,
    taskUnlocked: evaluated.taskUnlocked,
    isLocked: evaluated.isLocked,
    hasBusyToolBlock: evaluated.hasBusyToolBlock,
    missingTaskIds: evaluated.missingTaskIds,
    missingTaskTitles: evaluated.missingTaskTitles,
    ingredientsReadyCount: evaluated.ingredientsReadyCount,
    ingredientsTotalCount: evaluated.ingredientsTotalCount,
    canCraftNow: evaluated.canCraftNow,
    endProductTpl: recipe.endProductTpl,
    endProductLabel: recipe.endProductLabel,
    count: recipe.count,
    productionTimeSeconds: recipe.productionTimeSeconds,
    ingredients: recipe.ingredients ?? [],
  };
}

export function findCraftSuggestionsForTpls(
  tpls: readonly string[],
  hideoutProgress: HideoutProgressResponseDto | null | undefined,
  taskIndex: BuiltTaskIndex | null | undefined,
  statusMaps: LiveStatusMaps | null | undefined
): HideoutCraftSuggestion[];
export function findCraftSuggestionsForTpls(
  tpls: readonly string[],
  recipes: readonly HideoutCraftRecipeDto[] | null | undefined,
  stations: readonly HideoutAreaProgressDto[] | null | undefined,
  statusMaps: LiveStatusMaps | null | undefined,
  taskIndex?: BuiltTaskIndex | null
): HideoutCraftSuggestion[];
export function findCraftSuggestionsForTpls(
  tpls: readonly string[],
  hideoutOrRecipes:
    | HideoutProgressResponseDto
    | readonly HideoutCraftRecipeDto[]
    | null
    | undefined,
  taskIndexOrStations: BuiltTaskIndex | readonly HideoutAreaProgressDto[] | null | undefined,
  statusMaps: LiveStatusMaps | null | undefined,
  optionalTaskIndex?: BuiltTaskIndex | null
): HideoutCraftSuggestion[] {
  const normTplSet = new Set(tpls.map((t) => t.trim().toLowerCase()).filter(Boolean));
  const recipes = Array.isArray(hideoutOrRecipes)
    ? hideoutOrRecipes
    : ((hideoutOrRecipes as HideoutProgressResponseDto | null | undefined)?.craftRecipes ?? []);
  if (normTplSet.size === 0 || recipes.length === 0) {
    return [];
  }

  const areas = Array.isArray(hideoutOrRecipes)
    ? Array.isArray(taskIndexOrStations)
      ? taskIndexOrStations
      : []
    : ((hideoutOrRecipes as HideoutProgressResponseDto | null | undefined)?.areas ?? []);
  const taskIndex = Array.isArray(hideoutOrRecipes)
    ? (optionalTaskIndex ?? null)
    : ((taskIndexOrStations as BuiltTaskIndex | null | undefined) ?? null);

  const areaLevelByType = buildAreaLevelMap(areas);
  const seenRecipeIds = new Set<string>();
  const suggestions: HideoutCraftSuggestion[] = [];

  for (const recipe of recipes) {
    const productTpl = recipe.endProductTpl?.trim().toLowerCase();
    if (!productTpl || !normTplSet.has(productTpl)) {
      continue;
    }
    const recipeKey = recipe.recipeId?.trim().toLowerCase() || recipe.recipeId;
    if (seenRecipeIds.has(recipeKey)) {
      continue;
    }
    seenRecipeIds.add(recipeKey);

    const evaluated = evaluateCraftRecipe(recipe, areaLevelByType, taskIndex, statusMaps);
    suggestions.push(buildCraftSuggestion(recipe, evaluated));
  }

  suggestions.sort((a, b) => {
    if (a.canCraftNow !== b.canCraftNow) return a.canCraftNow ? -1 : 1;
    const aUnlocked = a.stationReady && a.taskUnlocked;
    const bUnlocked = b.stationReady && b.taskUnlocked;
    if (aUnlocked !== bUnlocked) return aUnlocked ? -1 : 1;
    const ratioA =
      a.ingredientsTotalCount > 0 ? a.ingredientsReadyCount / a.ingredientsTotalCount : 1;
    const ratioB =
      b.ingredientsTotalCount > 0 ? b.ingredientsReadyCount / b.ingredientsTotalCount : 1;
    if (ratioA !== ratioB) return ratioB - ratioA;
    if (a.productionTimeSeconds !== b.productionTimeSeconds) {
      return a.productionTimeSeconds - b.productionTimeSeconds;
    }
    return a.areaName.localeCompare(b.areaName);
  });

  return suggestions;
}

export function findCraftSuggestionsForItem(
  tpl: string,
  hideoutProgress: HideoutProgressResponseDto | null | undefined,
  taskIndex: BuiltTaskIndex | null | undefined,
  statusMaps: LiveStatusMaps | null | undefined
): HideoutCraftSuggestion[] {
  return findCraftSuggestionsForTpls([tpl], hideoutProgress, taskIndex, statusMaps);
}

export const getCraftSuggestionsForItem = findCraftSuggestionsForItem;
export const getCraftSuggestionsForTpls = findCraftSuggestionsForTpls;

// ---------------------------------------------------------------------------
// 4. Global Pinned Scavenging Checklist (Hideout + Tasks)
// ---------------------------------------------------------------------------

export interface GlobalPinnedLootSource {
  kind: "hideout" | "task" | "craft";
  id: string;
  label: string;
  title?: string;
  areaName?: string;
  isTool?: boolean;
  mapId?: string | null;
  canUpgradeNow?: boolean;
  canCraftNow?: boolean;
}

export interface GlobalPinnedLootItem {
  templateId: string;
  label: string;
  targetItemTpls?: string[];
  targetItemLabels?: string[];
  qualifiers?: ItemQualifierInfo;
  requiresFoundInRaid: boolean;
  isCurrency: boolean;
  needed: number;
  inStash: number;
  shortage: number;
  sources: GlobalPinnedLootSource[];
  craftSuggestions: HideoutCraftSuggestion[];
}

export interface PinnedCraftSummary {
  recipeId: string;
  recipe: HideoutCraftRecipeDto;
  title: string;
  endProductTpl: string;
  areaType: number;
  areaName: string;
  requiredAreaLevel: number;
  stationCurrentLevel: number;
  stationUnlocked: boolean;
  stationLocked: boolean;
  taskUnlocked: boolean;
  isLocked?: boolean;
  hasBusyToolBlock: boolean;
  missingTaskIds: string[];
  missingTaskTitles: string[];
  canCraftNow: boolean;
  craftableNow: boolean;
  ingredientsReadyCount: number;
  ingredientsTotalCount: number;
  missingIngredientCount: number;
  missingIngredients: HideoutCraftIngredientDto[];
  count: number;
  productionTimeSeconds: number;
  isCurrentlyCrafting: boolean;
  isReadyToCollect: boolean;
  isPaused?: boolean;
  remainingSeconds?: number | null;
}

interface LootAccumulator {
  templateId: string;
  targetItemTpls: string[];
  targetItemLabels: string[];
  tplSet: Set<string>;
  qualifiers: ItemQualifierInfo;
  specificity: number;
  label: string;
  requiresFoundInRaid: boolean;
  isCurrency: boolean;
  nonToolNeeded: number;
  maxToolNeeded: number;
  fallbackInStash: number;
  inActiveCraftToolCount: number;
  sources: Map<string, GlobalPinnedLootSource>;
}

function resolveActiveCraftTiming(
  craft: HideoutActiveCraftDto,
  nowUnix: number | undefined
): {
  completeTimeUnix: number | null;
  isPaused: boolean;
  remainingSeconds: number | null;
  isReady: boolean;
} {
  const isPaused = Boolean(craft.isPaused);
  const completeTimeUnix =
    craft.completeTimeUnix != null && craft.completeTimeUnix > 0 ? craft.completeTimeUnix : null;
  const rawRemaining =
    craft.remainingSeconds != null && Number.isFinite(craft.remainingSeconds)
      ? Math.max(0, craft.remainingSeconds)
      : null;
  const isReady =
    Boolean(craft.isReadyToCollect) ||
    (!isPaused &&
      nowUnix !== undefined &&
      completeTimeUnix !== null &&
      completeTimeUnix <= nowUnix);

  let remainingSeconds: number | null = rawRemaining;
  if (isReady) {
    remainingSeconds = 0;
  } else if (!isPaused && completeTimeUnix !== null && nowUnix !== undefined) {
    remainingSeconds = Math.max(0, completeTimeUnix - nowUnix);
  }

  return {
    completeTimeUnix,
    isPaused,
    remainingSeconds,
    isReady,
  };
}

export function buildPinnedCraftSummaries(
  pinnedCraftIds: ReadonlySet<string> | null | undefined,
  hideoutProgress: HideoutProgressResponseDto | null | undefined,
  taskIndex?: BuiltTaskIndex | null,
  statusMaps?: LiveStatusMaps | null,
  options?: { nowUnix?: number }
): PinnedCraftSummary[] {
  if (!pinnedCraftIds || pinnedCraftIds.size === 0 || !hideoutProgress?.craftRecipes?.length) {
    return [];
  }

  const pinnedLower = new Set<string>();
  for (const rawId of pinnedCraftIds) {
    const norm = rawId.trim().toLowerCase();
    if (norm) pinnedLower.add(norm);
  }
  if (pinnedLower.size === 0) {
    return [];
  }

  const areaLevelByType = buildAreaLevelMap(hideoutProgress.areas);
  const activeCraftStateById = new Map<
    string,
    { inProgress: boolean; ready: boolean; isPaused: boolean; remainingSeconds: number | null }
  >();
  const nowUnix = options?.nowUnix;

  for (const craft of hideoutProgress.activeCrafts ?? []) {
    const id = craft.recipeId?.trim().toLowerCase();
    if (!id) continue;
    const timing = resolveActiveCraftTiming(craft, nowUnix);
    const prev = activeCraftStateById.get(id) ?? {
      inProgress: false,
      ready: false,
      isPaused: false,
      remainingSeconds: null,
    };
    if (timing.isReady) {
      prev.ready = true;
      prev.remainingSeconds = 0;
    } else {
      prev.inProgress = true;
      if (timing.isPaused) prev.isPaused = true;
      if (
        timing.remainingSeconds !== null &&
        (prev.remainingSeconds === null || timing.remainingSeconds < prev.remainingSeconds)
      ) {
        prev.remainingSeconds = timing.remainingSeconds;
      }
    }
    activeCraftStateById.set(id, prev);
  }

  const seenRecipeIds = new Set<string>();
  const summaries: PinnedCraftSummary[] = [];

  for (const recipe of hideoutProgress.craftRecipes) {
    const normId = recipe.recipeId?.trim().toLowerCase();
    if (!normId || !pinnedLower.has(normId) || seenRecipeIds.has(normId)) {
      continue;
    }
    seenRecipeIds.add(normId);

    const evaluated = evaluateCraftRecipe(recipe, areaLevelByType, taskIndex, statusMaps);
    const activeState = activeCraftStateById.get(normId);

    summaries.push({
      recipeId: recipe.recipeId,
      recipe,
      title: recipe.endProductLabel?.trim() || recipe.recipeId,
      endProductTpl: recipe.endProductTpl,
      areaType: recipe.areaType,
      areaName: recipe.areaName,
      requiredAreaLevel: recipe.requiredAreaLevel,
      stationCurrentLevel: evaluated.stationCurrentLevel,
      stationUnlocked: evaluated.stationReady,
      stationLocked: !evaluated.stationReady,
      taskUnlocked: evaluated.taskUnlocked,
      isLocked: evaluated.isLocked,
      hasBusyToolBlock: evaluated.hasBusyToolBlock,
      missingTaskIds: evaluated.missingTaskIds,
      missingTaskTitles: evaluated.missingTaskTitles,
      canCraftNow: evaluated.canCraftNow,
      craftableNow: evaluated.canCraftNow,
      ingredientsReadyCount: evaluated.ingredientsReadyCount,
      ingredientsTotalCount: evaluated.ingredientsTotalCount,
      missingIngredientCount: evaluated.missingIngredientCount,
      missingIngredients: evaluated.missingIngredients,
      count: recipe.count,
      productionTimeSeconds: recipe.productionTimeSeconds,
      isCurrentlyCrafting: Boolean(activeState?.inProgress),
      isReadyToCollect: Boolean(activeState?.ready),
      isPaused: Boolean(activeState?.isPaused),
      remainingSeconds: activeState?.remainingSeconds ?? null,
    });
  }

  summaries.sort((a, b) => {
    if (a.isReadyToCollect !== b.isReadyToCollect) return a.isReadyToCollect ? -1 : 1;
    if (a.canCraftNow !== b.canCraftNow) return a.canCraftNow ? -1 : 1;
    const aUnlocked = a.stationUnlocked && a.taskUnlocked;
    const bUnlocked = b.stationUnlocked && b.taskUnlocked;
    if (aUnlocked !== bUnlocked) return aUnlocked ? -1 : 1;
    if (a.missingIngredientCount !== b.missingIngredientCount) {
      return a.missingIngredientCount - b.missingIngredientCount;
    }
    return a.title.localeCompare(b.title);
  });

  return summaries;
}

export function buildGlobalPinnedLootList(
  taskIndex: BuiltTaskIndex | null | undefined,
  statusMaps: LiveStatusMaps | null | undefined,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  hideoutProgress: HideoutProgressResponseDto | null | undefined,
  pinnedTaskIds: ReadonlySet<string> | null | undefined,
  pinnedHideoutTargets: ReadonlySet<string> | null | undefined,
  repeatableTasks?: readonly RepeatableTaskDto[] | null | undefined,
  pinnedCraftIds?: ReadonlySet<string> | null | undefined,
  hideoutOverride?: HideoutProgressResponseDto | null | undefined
): GlobalPinnedLootItem[] {
  const effectiveHideout = hideoutOverride !== undefined ? hideoutOverride : hideoutProgress;
  const itemsByKey = new Map<string, LootAccumulator>();

  const addEntry = (params: {
    targetItemTpls: readonly string[];
    targetItemLabels?: readonly string[];
    label: string;
    qualifiers?: ItemQualifierInfo;
    requiresFoundInRaid: boolean;
    needed: number;
    isTool?: boolean;
    fallbackInStash?: number;
    inActiveCraftCount?: number;
    source: GlobalPinnedLootSource;
  }) => {
    if (params.needed <= 0) {
      return;
    }
    const cleanTpls: string[] = [];
    const cleanLabels: string[] = [];
    const seenLower = new Set<string>();

    for (let i = 0; i < params.targetItemTpls.length; i++) {
      const tpl = params.targetItemTpls[i]?.trim();
      const lower = tpl?.toLowerCase();
      if (!tpl || !lower || seenLower.has(lower)) continue;
      seenLower.add(lower);
      cleanTpls.push(tpl);
      const lbl = params.targetItemLabels?.[i]?.trim();
      if (lbl) cleanLabels.push(lbl);
    }

    if (cleanTpls.length === 0) {
      return;
    }

    const qualifiers = params.qualifiers ?? EMPTY_QUALIFIERS;
    const sortedLowers = Array.from(seenLower).sort();
    const matchKind = cleanTpls.length > 1 ? "AnyOf" : "Single";
    const key = `${matchKind}|${buildQualifiersSignature(qualifiers)}|${sortedLowers.join(",")}|${params.requiresFoundInRaid ? 1 : 0}`;

    let acc = itemsByKey.get(key);
    if (!acc) {
      const primaryTpl = cleanTpls[0];
      const resolvedLabel =
        params.label.trim() ||
        (cleanLabels.length > 0 ? Array.from(new Set(cleanLabels)).join(" / ") : primaryTpl);
      acc = {
        templateId: primaryTpl,
        targetItemTpls: cleanTpls,
        targetItemLabels: cleanLabels,
        tplSet: seenLower,
        qualifiers,
        specificity: qualifierSpecificityScore(qualifiers),
        label: resolvedLabel,
        requiresFoundInRaid: params.requiresFoundInRaid,
        isCurrency: cleanTpls.some((t) => isCurrencyTemplateId(t)),
        nonToolNeeded: 0,
        maxToolNeeded: 0,
        fallbackInStash: 0,
        inActiveCraftToolCount: 0,
        sources: new Map(),
      };
      itemsByKey.set(key, acc);
    }

    if (params.isTool) {
      acc.maxToolNeeded = Math.max(acc.maxToolNeeded, params.needed);
      const activeToolCount = Math.max(0, params.inActiveCraftCount ?? 0);
      if (activeToolCount > acc.inActiveCraftToolCount) {
        acc.inActiveCraftToolCount = activeToolCount;
      }
    } else {
      acc.nonToolNeeded += params.needed;
    }
    if (params.fallbackInStash !== undefined && params.fallbackInStash > acc.fallbackInStash) {
      acc.fallbackInStash = params.fallbackInStash;
    }

    const sourceKey = `${params.source.kind}|${params.source.id}`;
    const existingSource = acc.sources.get(sourceKey);
    if (!existingSource) {
      acc.sources.set(sourceKey, params.source);
    } else if (!existingSource.mapId && params.source.mapId) {
      existingSource.mapId = params.source.mapId;
    }
  };

  // 1. Pinned Hideout stages
  if (pinnedHideoutTargets && pinnedHideoutTargets.size > 0 && effectiveHideout?.areas?.length) {
    const areaByType = new Map<number, HideoutAreaProgressDto>();
    for (const area of effectiveHideout.areas) {
      areaByType.set(area.type, area);
    }

    for (const rawKey of pinnedHideoutTargets) {
      const parsed = parseHideoutPinKey(rawKey);
      if (!parsed) {
        continue;
      }
      const area = areaByType.get(parsed.areaType);
      if (!area) {
        continue;
      }
      if (area.currentLevel >= parsed.level) {
        continue;
      }
      if (area.isConstructing && parsed.level === area.currentLevel + 1) {
        continue;
      }

      const stages = getAreaUpcomingStages(area);
      const stage = stages.find((s) => s.level === parsed.level);
      if (!stage) {
        continue;
      }

      const isNextLevel = stage.level === area.currentLevel + 1;
      const canUpgradeNow = isNextLevel
        ? area.canUpgradeNow !== undefined
          ? area.canUpgradeNow
          : stage.requirements.every((r) => r.isMet)
        : false;
      const pinId = makeHideoutPinKey(area.type, stage.level);

      for (const req of stage.requirements) {
        if (req.kind.trim().toLowerCase() !== "item") {
          continue;
        }
        const tpl = req.templateId?.trim();
        const required = req.required ?? 0;
        if (!tpl || required <= 0) {
          continue;
        }
        const label = req.display?.trim() || tpl;
        addEntry({
          targetItemTpls: [tpl],
          targetItemLabels: [label],
          label,
          requiresFoundInRaid: req.requiresFoundInRaid === true,
          needed: required,
          source: {
            kind: "hideout",
            id: pinId,
            label: `${area.name} Lv.${stage.level}`,
            mapId: null,
            canUpgradeNow,
          },
        });
      }
    }
  }

  // 2. Pinned active/available/locked tasks, Gunsmith parts & repeatables
  if (taskIndex && pinnedTaskIds && pinnedTaskIds.size > 0) {
    const pinnedLower = new Set<string>();
    for (const id of pinnedTaskIds) {
      const norm = id.trim().toLowerCase();
      if (norm) pinnedLower.add(norm);
    }

    const matchedPinnedTaskIds = new Set<string>(pinnedTaskIds);
    for (const q of taskIndex.allTasks) {
      if (pinnedLower.has(q.taskId.toLowerCase())) {
        matchedPinnedTaskIds.add(q.taskId);
      }
    }
    for (const rq of repeatableTasks ?? []) {
      if (pinnedLower.has(rq.taskId.toLowerCase())) {
        matchedPinnedTaskIds.add(rq.taskId);
      }
    }

    const taskReqs = collectDedupedTaskRequirements(
      taskIndex,
      statusMaps,
      {
        pinnedOnly: true,
        pinnedTaskIds: matchedPinnedTaskIds,
        includeRepeatables: true,
        repeatableTasks: repeatableTasks ?? [],
      },
      true
    );

    for (const req of taskReqs) {
      if (req.remainingNeeded <= 0) {
        continue;
      }
      if (req.taskStatus === TaskStatus.Success || isTaskFailedStatus(req.taskStatus)) {
        continue;
      }

      const tpls = (req.requirement.targetItemTpls ?? []).map((t) => t.trim()).filter(Boolean);
      if (tpls.length === 0) {
        continue;
      }
      const labels = (req.requirement.targetItemLabels ?? []).map((l) => l.trim()).filter(Boolean);
      const label =
        labels.length > 1 ? Array.from(new Set(labels)).join(" / ") : labels[0] || tpls[0];
      const qualifiers: ItemQualifierInfo = {
        dogtagLevel: req.requirement.dogtagLevel ?? null,
        minDurability: req.requirement.minDurability ?? null,
        maxDurability: req.requirement.maxDurability ?? null,
        isEncoded: req.requirement.isEncoded === true,
      };

      addEntry({
        targetItemTpls: tpls,
        targetItemLabels: labels,
        label,
        qualifiers,
        requiresFoundInRaid: req.foundInRaid,
        needed: req.remainingNeeded,
        source: {
          kind: "task",
          id: req.taskId,
          label: req.taskTitle,
          mapId: req.mapId,
        },
      });
    }

    // 2b. Pinned tasks' unfinished weaponAssembly objectives (base weapons + occurrence-counted mod parts)
    for (const task of taskIndex.allTasks) {
      if (!matchedPinnedTaskIds.has(task.taskId)) continue;
      const taskStatus = getTaskStatus(task.taskId, statusMaps);
      if (taskStatus === TaskStatus.Success || isTaskFailedStatus(taskStatus)) continue;
      if (isInactiveBtrChoiceTask(task, taskIndex, statusMaps, matchedPinnedTaskIds)) continue;

      const flat =
        taskIndex.flattenedObjectivesByTaskId.get(task.taskId) ??
        flattenObjectives(task.objectives);
      const completedSet = statusMaps?.completedConditionIdsByTaskId.get(task.taskId);
      const taskTitle = getTaskDisplayTitle(task);

      for (const { node: obj } of flat) {
        const spec = obj.weaponAssembly;
        if (!spec) continue;
        const liveObj = statusMaps?.objectiveById.get(obj.objectiveId);
        const isDone =
          liveObj?.state === ObjectiveProgressState.Complete ||
          Boolean(obj.conditionId && completedSet?.has(obj.conditionId));
        if (isDone) continue;

        const baseTpls: string[] = [];
        const baseLabels: string[] = [];
        const seenBase = new Set<string>();
        for (let i = 0; i < (spec.targetItemTpls ?? []).length; i++) {
          const tpl = spec.targetItemTpls[i]?.trim();
          const lower = tpl?.toLowerCase();
          if (tpl && lower && !seenBase.has(lower)) {
            seenBase.add(lower);
            baseTpls.push(tpl);
            baseLabels.push(spec.targetItemLabels?.[i]?.trim() || tpl);
          }
        }
        if (baseTpls.length > 0) {
          addEntry({
            targetItemTpls: baseTpls,
            targetItemLabels: baseLabels,
            label:
              baseLabels.length > 1
                ? Array.from(new Set(baseLabels)).join(" / ")
                : baseLabels[0] || baseTpls[0],
            requiresFoundInRaid: false,
            needed: 1,
            source: {
              kind: "task",
              id: task.taskId,
              label: taskTitle,
              mapId: null,
            },
          });
        }

        const partCounts = new Map<string, { tpl: string; label: string; count: number }>();
        for (let i = 0; i < (spec.containsItemTpls ?? []).length; i++) {
          const tpl = spec.containsItemTpls[i]?.trim();
          const lower = tpl?.toLowerCase();
          if (!tpl || !lower) continue;
          const label = spec.containsItemLabels?.[i]?.trim() || tpl;
          const prev = partCounts.get(lower);
          if (prev) {
            prev.count += 1;
          } else {
            partCounts.set(lower, { tpl, label, count: 1 });
          }
        }
        for (const part of partCounts.values()) {
          addEntry({
            targetItemTpls: [part.tpl],
            targetItemLabels: [part.label],
            label: part.label,
            requiresFoundInRaid: false,
            needed: part.count,
            source: {
              kind: "task",
              id: task.taskId,
              label: taskTitle,
              mapId: null,
            },
          });
        }
      }
    }
  }

  // 3. Pinned Hideout crafts (ingredients + tools)
  if (pinnedCraftIds && pinnedCraftIds.size > 0 && effectiveHideout?.craftRecipes?.length) {
    const pinnedCrafts = buildPinnedCraftSummaries(
      pinnedCraftIds,
      effectiveHideout,
      taskIndex,
      statusMaps
    );

    for (const summary of pinnedCrafts) {
      for (const ing of summary.recipe.ingredients ?? []) {
        const tpl = ing.templateId?.trim();
        if (!tpl || ing.count <= 0) {
          continue;
        }
        const label = ing.label?.trim() || tpl;
        addEntry({
          targetItemTpls: [tpl],
          targetItemLabels: [label],
          label,
          requiresFoundInRaid: ing.requiresFoundInRaid === true,
          needed: ing.count,
          isTool: ing.isTool === true,
          fallbackInStash: Math.max(0, ing.inStashCount ?? 0),
          inActiveCraftCount: ing.isTool ? Math.max(0, ing.inActiveCraftCount ?? 0) : 0,
          source: {
            kind: "craft",
            id: summary.recipeId,
            label: `${summary.title} (${summary.areaName})`,
            title: summary.title,
            areaName: summary.areaName,
            isTool: ing.isTool === true,
            mapId: null,
            canCraftNow: summary.canCraftNow,
          },
        });
      }
    }
  }

  // 4. Qualifier-aware, AnyOf-aware, FIR-first shared stash credit without double-counting active-craft tools
  const pool = (inventoryStacks ?? [])
    .filter((s) => s.count > 0 && Boolean(s.templateId))
    .map((s, idx) => ({
      stack: s,
      tplLower: s.templateId.trim().toLowerCase(),
      remaining: s.count,
      idx,
    }));

  const hasAnyPoolMatchForTplSet = (tplSet: Set<string>): boolean =>
    pool.some((p) => tplSet.has(p.tplLower));

  const accumulators = Array.from(itemsByKey.values());
  const allocOrder = [...accumulators].sort((a, b) => {
    if (a.requiresFoundInRaid !== b.requiresFoundInRaid) {
      return a.requiresFoundInRaid ? -1 : 1;
    }
    if (b.specificity !== a.specificity) return b.specificity - a.specificity;
    if (a.targetItemTpls.length !== b.targetItemTpls.length) {
      return a.targetItemTpls.length - b.targetItemTpls.length;
    }
    return a.label.localeCompare(b.label);
  });

  const inStashByAcc = new Map<LootAccumulator, number>();
  for (const acc of allocOrder) {
    const needed = Math.max(acc.maxToolNeeded, acc.nonToolNeeded);
    const matching = pool.filter(
      (entry) =>
        entry.remaining > 0 &&
        stackMatchesQualifiers(acc.tplSet, acc.qualifiers, entry.stack) &&
        (!acc.requiresFoundInRaid || entry.stack.foundInRaid === true)
    );

    // Non-FIR demands consume non-FIR stacks first so scarce FIR stacks remain for FIR demands.
    matching.sort((a, b) => {
      if (!acc.requiresFoundInRaid && a.stack.foundInRaid !== b.stack.foundInRaid) {
        return a.stack.foundInRaid ? 1 : -1;
      }
      const dogA = a.stack.dogtagLevel ?? -1;
      const dogB = b.stack.dogtagLevel ?? -1;
      if (dogA !== dogB) return dogA - dogB;
      return a.idx - b.idx;
    });

    const totalAvailableMatching = matching.reduce((sum, entry) => sum + entry.remaining, 0);
    let toReserve = needed;
    for (const entry of matching) {
      if (toReserve <= 0) break;
      const take = Math.min(toReserve, entry.remaining);
      entry.remaining -= take;
      toReserve -= take;
    }

    const activeToolCredit = !acc.requiresFoundInRaid ? acc.inActiveCraftToolCount : 0;
    const hasInventoryEntry = hasAnyPoolMatchForTplSet(acc.tplSet);
    // Server semantics: ing.inStashCount (fallbackInStash) ALREADY equals looseStash + inActiveCraftCount!
    // Only add activeToolCredit when reading loose inventoryStacks; on fallback, never add activeToolCredit twice.
    const inStash = hasInventoryEntry
      ? totalAvailableMatching + activeToolCredit
      : Math.max(acc.fallbackInStash, activeToolCredit);
    inStashByAcc.set(acc, inStash);
  }

  const results: GlobalPinnedLootItem[] = [];
  for (const acc of accumulators) {
    const needed = Math.max(acc.maxToolNeeded, acc.nonToolNeeded);
    const inStash = inStashByAcc.get(acc) ?? 0;
    const shortage = Math.max(0, needed - inStash);
    const craftSuggestions =
      shortage > 0
        ? findCraftSuggestionsForTpls(acc.targetItemTpls, effectiveHideout, taskIndex, statusMaps)
        : [];

    results.push({
      templateId: acc.templateId,
      label: acc.label,
      targetItemTpls: acc.targetItemTpls,
      targetItemLabels: acc.targetItemLabels,
      qualifiers: acc.qualifiers,
      requiresFoundInRaid: acc.requiresFoundInRaid,
      isCurrency: acc.isCurrency,
      needed,
      inStash,
      shortage,
      sources: Array.from(acc.sources.values()),
      craftSuggestions,
    });
  }

  const sourcePriorityRank = (item: GlobalPinnedLootItem): number => {
    const hasHideoutOrCraft = item.sources.some((s) => s.kind === "hideout" || s.kind === "craft");
    const hasTask = item.sources.some((s) => s.kind === "task");
    if (hasHideoutOrCraft && hasTask) return 2;
    if (hasHideoutOrCraft) return 1;
    return 0;
  };

  results.sort((a, b) => {
    const aHasShortage = a.shortage > 0 ? 1 : 0;
    const bHasShortage = b.shortage > 0 ? 1 : 0;
    if (bHasShortage !== aHasShortage) return bHasShortage - aHasShortage;
    if (a.isCurrency !== b.isCurrency) return a.isCurrency ? 1 : -1;
    const prioDiff = sourcePriorityRank(b) - sourcePriorityRank(a);
    if (prioDiff !== 0) return prioDiff;
    if (b.shortage !== a.shortage) return b.shortage - a.shortage;
    if (a.requiresFoundInRaid !== b.requiresFoundInRaid) {
      return a.requiresFoundInRaid ? -1 : 1;
    }
    return a.label.localeCompare(b.label);
  });

  return results;
}

// ---------------------------------------------------------------------------
// 5. Dashboard Crafting Availability View-Model
// ---------------------------------------------------------------------------

export interface DashboardActiveCraftEntry {
  craft: HideoutActiveCraftDto;
  recipeId: string;
  areaType: number | null;
  areaName: string;
  endProductTpl: string | null;
  productLabel: string;
  count: number;
  completeTimeUnix: number | null;
  productionTimeSeconds: number;
  isReadyToCollect: boolean;
  isContinuous: boolean;
  isScavCase: boolean;
  isCultistCircle: boolean;
  isPaused: boolean;
  remainingSeconds: number | null;
  isPinned: boolean;
}

export interface DashboardCraftNeedItem {
  recipe: HideoutCraftRecipeDto;
  recipeId: string;
  areaType: number;
  areaName: string;
  requiredAreaLevel: number;
  stationCurrentLevel: number;
  stationUnlocked: boolean;
  stationLocked: boolean;
  taskUnlocked: boolean;
  isLocked?: boolean;
  hasBusyToolBlock: boolean;
  missingTaskIds: string[];
  missingTaskTitles: string[];
  canCraftNow: boolean;
  craftableNow: boolean;
  ingredientsReadyCount: number;
  ingredientsTotalCount: number;
  missingIngredientCount: number;
  missingIngredients: HideoutCraftIngredientDto[];
  endProductTpl: string;
  endProductLabel: string;
  count: number;
  productionTimeSeconds: number;
  ingredients: HideoutCraftIngredientDto[];
  shortageCount: number;
  neededForLabels: string[];
  neededForTaskIds: string[];
  isPinned: boolean;
}

export interface DashboardCraftingAvailability {
  activeCrafts: DashboardActiveCraftEntry[];
  pinnedCrafts: PinnedCraftSummary[];
  readyForNeeds: DashboardCraftNeedItem[];
  readyToCollectCount: number;
  inProgressCount: number;
  craftableForNeedsCount: number;
  pinnedCount: number;
}

export interface BuildDashboardCraftingAvailabilityInput {
  hideoutProgress: HideoutProgressResponseDto | null | undefined;
  taskIndex: BuiltTaskIndex | null | undefined;
  statusMaps: LiveStatusMaps | null | undefined;
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined;
  pinnedTaskIds?: ReadonlySet<string> | null;
  pinnedHideoutTargets?: ReadonlySet<string> | null;
  pinnedCraftIds?: ReadonlySet<string> | null;
  repeatableTasks?: readonly RepeatableTaskDto[] | null;
  nowUnix?: number;
  maxReadyForNeeds?: number;
}

export function buildDashboardCraftingAvailability(
  input: BuildDashboardCraftingAvailabilityInput
): DashboardCraftingAvailability {
  const hideoutProgress = input.hideoutProgress;
  const pinnedCraftLower = new Set<string>();
  for (const id of input.pinnedCraftIds ?? []) {
    const norm = id.trim().toLowerCase();
    if (norm) pinnedCraftLower.add(norm);
  }

  const nowUnix = input.nowUnix;
  const activeCrafts: DashboardActiveCraftEntry[] = (hideoutProgress?.activeCrafts ?? [])
    .map((craft) => {
      const timing = resolveActiveCraftTiming(craft, nowUnix);
      const normId = craft.recipeId?.trim().toLowerCase() ?? "";

      return {
        craft,
        recipeId: craft.recipeId,
        areaType: craft.areaType ?? null,
        areaName: craft.areaName,
        endProductTpl: craft.endProductTpl ?? null,
        productLabel: craft.productLabel,
        count: craft.count,
        completeTimeUnix: timing.completeTimeUnix,
        productionTimeSeconds: craft.productionTimeSeconds,
        isReadyToCollect: timing.isReady,
        isContinuous: craft.isContinuous,
        isScavCase: craft.isScavCase,
        isCultistCircle: craft.isCultistCircle,
        isPaused: timing.isPaused,
        remainingSeconds: timing.remainingSeconds,
        isPinned: Boolean(normId && pinnedCraftLower.has(normId)),
      };
    })
    .sort((a, b) => {
      if (a.isReadyToCollect !== b.isReadyToCollect) return a.isReadyToCollect ? -1 : 1;
      if (a.isPaused !== b.isPaused) return a.isPaused ? 1 : -1;
      const timeA = a.completeTimeUnix ?? Number.MAX_SAFE_INTEGER;
      const timeB = b.completeTimeUnix ?? Number.MAX_SAFE_INTEGER;
      if (timeA !== timeB) return timeA - timeB;
      return a.productLabel.localeCompare(b.productLabel);
    });

  let readyToCollectCount = 0;
  let inProgressCount = 0;
  for (const craft of activeCrafts) {
    if (craft.isReadyToCollect) readyToCollectCount++;
    else inProgressCount++;
  }

  const pinnedCrafts = buildPinnedCraftSummaries(
    input.pinnedCraftIds,
    hideoutProgress,
    input.taskIndex,
    input.statusMaps,
    { nowUnix }
  );

  // Build shortage index across active/available/pinned tasks and next/pinned hideout stages
  const pinnedTaskLower = new Set<string>();
  for (const tid of input.pinnedTaskIds ?? []) {
    const norm = tid.trim().toLowerCase();
    if (norm) pinnedTaskLower.add(norm);
  }
  const normalizedPinnedHideoutKeys = new Set<string>();
  for (const rawKey of input.pinnedHideoutTargets ?? []) {
    const parsed = parseHideoutPinKey(rawKey);
    if (parsed) {
      normalizedPinnedHideoutKeys.add(makeHideoutPinKey(parsed.areaType, parsed.level));
    }
  }

  const shortageByTpl = new Map<
    string,
    {
      shortageCount: number;
      commitmentIds: Set<string>;
      labels: string[];
      labelSet: Set<string>;
      taskIds: string[];
      taskIdSet: Set<string>;
    }
  >();

  const recordShortage = (
    tplLower: string,
    commitmentId: string,
    shortage: number,
    label: string,
    taskId?: string | null
  ) => {
    if (!tplLower || shortage <= 0) return;
    let entry = shortageByTpl.get(tplLower);
    if (!entry) {
      entry = {
        shortageCount: 0,
        commitmentIds: new Set(),
        labels: [],
        labelSet: new Set(),
        taskIds: [],
        taskIdSet: new Set(),
      };
      shortageByTpl.set(tplLower, entry);
    }
    if (!entry.commitmentIds.has(commitmentId)) {
      entry.commitmentIds.add(commitmentId);
      entry.shortageCount += shortage;
    }
    const cleanLabel = label.trim();
    if (cleanLabel && !entry.labelSet.has(cleanLabel)) {
      entry.labelSet.add(cleanLabel);
      entry.labels.push(cleanLabel);
    }
    if (taskId && !entry.taskIdSet.has(taskId)) {
      entry.taskIdSet.add(taskId);
      entry.taskIds.push(taskId);
    }
  };

  if (input.taskIndex) {
    const allocation = buildItemAllocations(
      input.taskIndex,
      input.statusMaps,
      input.inventoryStacks,
      hideoutProgress,
      {
        includeRepeatables: true,
        repeatableTasks: input.repeatableTasks ?? [],
        pinnedCraftIds: input.pinnedCraftIds ?? undefined,
        nowUnix,
      }
    );

    for (const group of allocation.groups) {
      for (const c of group.commitments) {
        if (c.shortage <= 0) continue;

        const isQualifyingTask =
          c.source === "task" &&
          (c.tier === "active" ||
            c.tier === "available" ||
            (c.taskId !== null &&
              pinnedTaskLower.has(c.taskId.toLowerCase()) &&
              c.taskStatus !== TaskStatus.Success));

        const hideoutKey =
          c.hideoutAreaType != null && c.hideoutStageLevel != null
            ? makeHideoutPinKey(c.hideoutAreaType, c.hideoutStageLevel)
            : null;
        const isPinnedCraft = c.source === "hideout" && Boolean(c.taskId?.startsWith("craft:"));
        const isQualifyingHideout =
          isPinnedCraft ||
          (c.tier === "hideout" &&
            (c.isNextHideoutStage ||
              Boolean(hideoutKey && normalizedPinnedHideoutKeys.has(hideoutKey))));

        if (!isQualifyingTask && !isQualifyingHideout) {
          continue;
        }

        for (const rawTpl of group.targetItemTpls) {
          const tplLower = rawTpl.trim().toLowerCase();
          if (tplLower) {
            recordShortage(tplLower, c.id, c.shortage, c.taskTitle, c.taskId);
          }
        }
      }
    }
  } else if (hideoutProgress?.areas?.length) {
    const stashCounts = buildStashCountsByTpl(input.inventoryStacks);
    const remainingPoolByTpl = new Map<string, { fir: number; nonFir: number }>();
    for (const [tplLower, counts] of stashCounts.entries()) {
      remainingPoolByTpl.set(tplLower, {
        fir: counts.fir,
        nonFir: Math.max(0, counts.total - counts.fir),
      });
    }

    const pendingHideoutReqs: Array<{
      tplLower: string;
      required: number;
      requiresFir: boolean;
      commitmentId: string;
      label: string;
    }> = [];

    for (const area of hideoutProgress.areas) {
      const stages = getAreaUpcomingStages(area);
      for (let stageIdx = 0; stageIdx < stages.length; stageIdx++) {
        const stage = stages[stageIdx];
        const pinKey = makeHideoutPinKey(area.type, stage.level);
        if (stageIdx !== 0 && !normalizedPinnedHideoutKeys.has(pinKey)) {
          continue;
        }
        if (area.isConstructing && stage.level === area.currentLevel + 1) {
          continue;
        }
        for (let reqIdx = 0; reqIdx < stage.requirements.length; reqIdx++) {
          const req = stage.requirements[reqIdx];
          if (req.kind.toLowerCase() !== "item" || !req.templateId || !req.required) {
            continue;
          }
          const tplLower = req.templateId.trim().toLowerCase();
          if (!tplLower) continue;
          pendingHideoutReqs.push({
            tplLower,
            required: req.required,
            requiresFir: req.requiresFoundInRaid === true,
            commitmentId: `hideout|${area.type}|${stage.level}|${reqIdx}`,
            label: `${area.name} Lv.${stage.level}`,
          });
        }
      }
    }

    pendingHideoutReqs.sort((a, b) =>
      a.requiresFir === b.requiresFir ? 0 : a.requiresFir ? -1 : 1
    );

    for (const req of pendingHideoutReqs) {
      const poolEntry = remainingPoolByTpl.get(req.tplLower) ?? { fir: 0, nonFir: 0 };
      let satisfied = 0;
      if (req.requiresFir) {
        satisfied = Math.min(req.required, poolEntry.fir);
        poolEntry.fir -= satisfied;
      } else {
        const fromNonFir = Math.min(req.required, poolEntry.nonFir);
        poolEntry.nonFir -= fromNonFir;
        const fromFir = Math.min(req.required - fromNonFir, poolEntry.fir);
        poolEntry.fir -= fromFir;
        satisfied = fromNonFir + fromFir;
      }
      remainingPoolByTpl.set(req.tplLower, poolEntry);
      const shortage = Math.max(0, req.required - satisfied);
      if (shortage > 0) {
        recordShortage(req.tplLower, req.commitmentId, shortage, req.label);
      }
    }
  }

  const areaLevelByType = buildAreaLevelMap(hideoutProgress?.areas);
  const needCandidates: DashboardCraftNeedItem[] = [];
  const seenNeedRecipeIds = new Set<string>();

  for (const recipe of hideoutProgress?.craftRecipes ?? []) {
    const productTpl = recipe.endProductTpl?.trim().toLowerCase();
    if (!productTpl) continue;
    const shortage = shortageByTpl.get(productTpl);
    if (!shortage || shortage.shortageCount <= 0) continue;

    const normId = recipe.recipeId?.trim().toLowerCase() || recipe.recipeId;
    if (seenNeedRecipeIds.has(normId)) continue;
    seenNeedRecipeIds.add(normId);

    const evaluated = evaluateCraftRecipe(
      recipe,
      areaLevelByType,
      input.taskIndex,
      input.statusMaps
    );

    needCandidates.push({
      recipe,
      recipeId: recipe.recipeId,
      areaType: recipe.areaType,
      areaName: recipe.areaName,
      requiredAreaLevel: recipe.requiredAreaLevel,
      stationCurrentLevel: evaluated.stationCurrentLevel,
      stationUnlocked: evaluated.stationReady,
      stationLocked: !evaluated.stationReady,
      taskUnlocked: evaluated.taskUnlocked,
      isLocked: evaluated.isLocked,
      hasBusyToolBlock: evaluated.hasBusyToolBlock,
      missingTaskIds: evaluated.missingTaskIds,
      missingTaskTitles: evaluated.missingTaskTitles,
      canCraftNow: evaluated.canCraftNow,
      craftableNow: evaluated.canCraftNow,
      ingredientsReadyCount: evaluated.ingredientsReadyCount,
      ingredientsTotalCount: evaluated.ingredientsTotalCount,
      missingIngredientCount: evaluated.missingIngredientCount,
      missingIngredients: evaluated.missingIngredients,
      endProductTpl: recipe.endProductTpl,
      endProductLabel: recipe.endProductLabel,
      count: recipe.count,
      productionTimeSeconds: recipe.productionTimeSeconds,
      ingredients: recipe.ingredients ?? [],
      shortageCount: shortage.shortageCount,
      neededForLabels: shortage.labels,
      neededForTaskIds: shortage.taskIds,
      isPinned: pinnedCraftLower.has(normId),
    });
  }

  needCandidates.sort((a, b) => {
    if (a.canCraftNow !== b.canCraftNow) return a.canCraftNow ? -1 : 1;
    const aUnlocked = a.stationUnlocked && a.taskUnlocked;
    const bUnlocked = b.stationUnlocked && b.taskUnlocked;
    if (aUnlocked !== bUnlocked) return aUnlocked ? -1 : 1;
    if (a.stationUnlocked !== b.stationUnlocked) return a.stationUnlocked ? -1 : 1;
    if (a.taskUnlocked !== b.taskUnlocked) return a.taskUnlocked ? -1 : 1;
    const ratioA =
      a.ingredientsTotalCount > 0 ? a.ingredientsReadyCount / a.ingredientsTotalCount : 1;
    const ratioB =
      b.ingredientsTotalCount > 0 ? b.ingredientsReadyCount / b.ingredientsTotalCount : 1;
    if (ratioA !== ratioB) return ratioB - ratioA;
    if (a.shortageCount !== b.shortageCount) return b.shortageCount - a.shortageCount;
    if (a.productionTimeSeconds !== b.productionTimeSeconds) {
      return a.productionTimeSeconds - b.productionTimeSeconds;
    }
    return a.endProductLabel.localeCompare(b.endProductLabel);
  });

  const craftableForNeedsCount = needCandidates.filter((n) => n.canCraftNow).length;
  const maxNeeds =
    input.maxReadyForNeeds !== undefined && Number.isFinite(input.maxReadyForNeeds)
      ? Math.max(0, Math.floor(input.maxReadyForNeeds))
      : 8;

  return {
    activeCrafts,
    pinnedCrafts,
    readyForNeeds: needCandidates.slice(0, maxNeeds),
    readyToCollectCount,
    inProgressCount,
    craftableForNeedsCount,
    pinnedCount: pinnedCrafts.length,
  };
}
