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
import { TaskStatus } from "../types/api";
import {
  buildItemAllocations,
  collectDedupedTaskRequirements,
  getStackEquippedCount,
  type ItemAllocationCommitment,
  type ItemAllocationGroup,
  type ItemAllocationResult,
  isCurrencyTemplateId,
  stackMatchesQualifiers,
} from "./itemAllocation";
import {
  type BuiltTaskIndex,
  getTaskDisplayTitle,
  getTaskStatus,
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

function getAreaUpcomingStages(area: HideoutAreaProgressDto): HideoutNextStageDto[] {
  if (area.upcomingStages && area.upcomingStages.length > 0) {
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
    const canUpgradeNow = isNextLevel
      ? !isConstructing &&
        (area.canUpgradeNow !== undefined
          ? area.canUpgradeNow
          : stage.requirements.length > 0 && stage.requirements.every((r) => r.isMet))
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

  const items: HideoutUpgradeChainItem[] = Array.from(itemAcc.values())
    .map((entry) => {
      const stash = stashCounts.get(entry.templateId.toLowerCase());
      const owned = entry.requiresFoundInRaid ? (stash?.fir ?? 0) : (stash?.total ?? 0);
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
  verdict: KeepVerdictKind;
}

function computeKeepVerdict(
  primaryTpl: string,
  commitments: readonly ItemAllocationCommitment[],
  inStashTotal: number,
  inStashFir: number,
  equippedTotal = 0,
  equippedFir = 0
): ItemKeepVerdict {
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

  // 4. Deduct equipped copies from raw non-FIR surplus first, then raw FIR surplus.
  const deductFromNonFir = Math.min(rawSurplusNonFir, clampedEquippedTotal);
  const deductFromFir = Math.min(rawSurplusFir, clampedEquippedTotal - deductFromNonFir);
  const equippedProtected = deductFromNonFir + deductFromFir;
  const surplusNonFir = rawSurplusNonFir - deductFromNonFir;
  const surplusFir = rawSurplusFir - deductFromFir;
  // When all needs are met (shortfall === 0), surplusFir + surplusNonFir === inStashTotal - totalNeeded - equippedProtected.
  // When a FIR shortfall exists, clamp sellable surplusTotal by (inStashTotal - totalNeeded - equippedProtected)
  // so items with inStashTotal <= totalNeeded never report sellable surplusTotal > 0 while still exposing
  // excess non-FIR copies in surplusNonFir.
  const maxSellableAboveTotalNeed = Math.max(0, inStashTotal - totalNeeded - equippedProtected);
  const surplusTotal =
    shortfall > 0
      ? Math.min(surplusFir + surplusNonFir, maxSellableAboveTotalNeed)
      : surplusFir + surplusNonFir;

  let verdict: KeepVerdictKind;
  if (rawSurplusTotal > 0 && surplusTotal === 0) {
    // Every extra copy is either protecting a shortfall or currently equipped on the PMC.
    verdict = "keep";
  } else if (
    (totalNeeded === 0 && (inStashTotal === 0 || surplusTotal === inStashTotal)) ||
    (inStashTotal > 0 && surplusTotal === inStashTotal)
  ) {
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
    verdict,
  };
}

export function evaluateItemKeepVerdict(
  tpl: string,
  allocationResult: ItemAllocationResult,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined
): ItemKeepVerdict {
  const trimmedTpl = tpl.trim();
  const normTpl = trimmedTpl.toLowerCase();
  const commitments: ItemAllocationCommitment[] = [];
  const seenIds = new Set<string>();

  if (normTpl) {
    for (const group of allocationResult.groups) {
      const matchesTpl = group.targetItemTpls.some((t) => t.trim().toLowerCase() === normTpl);
      if (!matchesTpl) {
        continue;
      }
      for (const c of group.commitments) {
        if (!seenIds.has(c.id)) {
          seenIds.add(c.id);
          commitments.push(c);
        }
      }
    }
  }

  let inStashTotal = 0;
  let inStashFir = 0;
  let equippedTotal = 0;
  let equippedFir = 0;
  if (normTpl) {
    for (const stack of inventoryStacks ?? []) {
      if (stack.count <= 0) continue;
      if (stack.templateId?.trim().toLowerCase() !== normTpl) continue;
      inStashTotal += stack.count;
      const eq = getStackEquippedCount(stack);
      equippedTotal += eq;
      if (stack.foundInRaid === true) {
        inStashFir += stack.count;
        equippedFir += eq;
      }
    }
  }

  return computeKeepVerdict(
    trimmedTpl,
    commitments,
    inStashTotal,
    inStashFir,
    equippedTotal,
    equippedFir
  );
}

export function evaluateGroupKeepVerdict(
  group: ItemAllocationGroup,
  fullAllocation: ItemAllocationResult,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined
): ItemKeepVerdict {
  const tplSet = new Set(group.targetItemTpls.map((t) => t.trim().toLowerCase()).filter(Boolean));
  const commitments: ItemAllocationCommitment[] = [];
  const seenIds = new Set<string>();

  const addGroupCommitments = (srcGroup: ItemAllocationGroup) => {
    for (const c of srcGroup.commitments) {
      if (!seenIds.has(c.id)) {
        seenIds.add(c.id);
        commitments.push(c);
      }
    }
  };

  if (tplSet.size > 0) {
    for (const candidate of fullAllocation.groups) {
      const sharesTpl = candidate.targetItemTpls.some((t) => tplSet.has(t.trim().toLowerCase()));
      if (!sharesTpl) {
        continue;
      }
      addGroupCommitments(candidate);
    }
  }
  addGroupCommitments(group);

  let inStashTotal = 0;
  let inStashFir = 0;
  let equippedTotal = 0;
  let equippedFir = 0;
  if (tplSet.size > 0) {
    for (const stack of inventoryStacks ?? []) {
      if (stack.count <= 0) continue;
      if (!stackMatchesQualifiers(tplSet, group.qualifiers, stack)) continue;
      inStashTotal += stack.count;
      const eq = getStackEquippedCount(stack);
      equippedTotal += eq;
      if (stack.foundInRaid === true) {
        inStashFir += stack.count;
        equippedFir += eq;
      }
    }
  }

  const primaryTpl = group.targetItemTpls[0]?.trim() ?? "";
  return computeKeepVerdict(
    primaryTpl,
    commitments,
    inStashTotal,
    inStashFir,
    equippedTotal,
    equippedFir
  );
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

interface EvaluatedCraftRecipe {
  stationCurrentLevel: number;
  stationReady: boolean;
  taskUnlocked: boolean;
  missingTaskIds: string[];
  missingTaskTitles: string[];
  ingredientsReadyCount: number;
  ingredientsTotalCount: number;
  missingIngredientCount: number;
  missingIngredients: HideoutCraftIngredientDto[];
  canCraftNow: boolean;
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

function evaluateCraftRecipe(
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

  const taskUnlocked = missingTaskIds.length === 0;
  const ingredients = recipe.ingredients ?? [];
  const ingredientsTotalCount = ingredients.length;
  const missingIngredients: HideoutCraftIngredientDto[] = [];
  let ingredientsReadyCount = 0;

  for (const ing of ingredients) {
    if (ing.inStashCount >= ing.count) {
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
    missingTaskIds,
    missingTaskTitles,
    ingredientsReadyCount,
    ingredientsTotalCount,
    missingIngredientCount,
    missingIngredients,
    canCraftNow,
  };
}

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
}

interface LootAccumulator {
  templateId: string;
  label: string;
  requiresFoundInRaid: boolean;
  isCurrency: boolean;
  nonToolNeeded: number;
  maxToolNeeded: number;
  fallbackInStash: number;
  inActiveCraftToolCount: number;
  sources: Map<string, GlobalPinnedLootSource>;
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
  const activeCraftStateById = new Map<string, { inProgress: boolean; ready: boolean }>();
  const nowUnix = options?.nowUnix;

  for (const craft of hideoutProgress.activeCrafts ?? []) {
    const id = craft.recipeId?.trim().toLowerCase();
    if (!id) continue;
    const isReady =
      craft.isReadyToCollect ||
      (nowUnix !== undefined &&
        craft.completeTimeUnix != null &&
        craft.completeTimeUnix > 0 &&
        craft.completeTimeUnix <= nowUnix);
    const prev = activeCraftStateById.get(id) ?? { inProgress: false, ready: false };
    if (isReady) prev.ready = true;
    else prev.inProgress = true;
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
  const stashCounts = buildStashCountsByTpl(inventoryStacks);
  const itemsByKey = new Map<string, LootAccumulator>();

  const addEntry = (params: {
    templateId: string;
    label: string;
    requiresFoundInRaid: boolean;
    needed: number;
    isTool?: boolean;
    fallbackInStash?: number;
    inActiveCraftCount?: number;
    source: GlobalPinnedLootSource;
  }) => {
    const tpl = params.templateId.trim();
    const tplLower = tpl.toLowerCase();
    if (!tplLower || params.needed <= 0) {
      return;
    }
    const key = `${tplLower}|${params.requiresFoundInRaid ? 1 : 0}`;
    let acc = itemsByKey.get(key);
    if (!acc) {
      acc = {
        templateId: tpl,
        label: params.label.trim() || tpl,
        requiresFoundInRaid: params.requiresFoundInRaid,
        isCurrency: isCurrencyTemplateId(tpl),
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
          : stage.requirements.length > 0 && stage.requirements.every((r) => r.isMet)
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
        addEntry({
          templateId: tpl,
          label: req.display?.trim() || tpl,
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

  // 2. Pinned active/available tasks & repeatables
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

      const tpl = req.requirement.targetItemTpls?.[0]?.trim();
      if (!tpl) {
        continue;
      }
      const label = req.requirement.targetItemLabels?.[0]?.trim() || tpl;

      addEntry({
        templateId: tpl,
        label,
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
        addEntry({
          templateId: tpl,
          label: ing.label?.trim() || tpl,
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

  const results: GlobalPinnedLootItem[] = [];
  for (const acc of itemsByKey.values()) {
    const needed = Math.max(acc.maxToolNeeded, acc.nonToolNeeded);
    const stash = stashCounts.get(acc.templateId.toLowerCase());
    const stashInInventory = stash
      ? acc.requiresFoundInRaid
        ? stash.fir
        : stash.total
      : acc.fallbackInStash;
    const activeToolCredit = !acc.requiresFoundInRaid ? acc.inActiveCraftToolCount : 0;
    const inStash = stashInInventory + activeToolCredit;
    const shortage = Math.max(0, needed - inStash);
    const craftSuggestions =
      shortage > 0
        ? findCraftSuggestionsForItem(acc.templateId, effectiveHideout, taskIndex, statusMaps)
        : [];

    results.push({
      templateId: acc.templateId,
      label: acc.label,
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
      const completeTimeUnix =
        craft.completeTimeUnix != null && craft.completeTimeUnix > 0
          ? craft.completeTimeUnix
          : null;
      const isReady =
        Boolean(craft.isReadyToCollect) ||
        (nowUnix !== undefined && completeTimeUnix !== null && completeTimeUnix <= nowUnix);
      const normId = craft.recipeId?.trim().toLowerCase() ?? "";

      return {
        craft,
        recipeId: craft.recipeId,
        areaType: craft.areaType ?? null,
        areaName: craft.areaName,
        endProductTpl: craft.endProductTpl ?? null,
        productLabel: craft.productLabel,
        count: craft.count,
        completeTimeUnix,
        productionTimeSeconds: craft.productionTimeSeconds,
        isReadyToCollect: isReady,
        isContinuous: craft.isContinuous,
        isScavCase: craft.isScavCase,
        isCultistCircle: craft.isCultistCircle,
        isPinned: Boolean(normId && pinnedCraftLower.has(normId)),
      };
    })
    .sort((a, b) => {
      if (a.isReadyToCollect !== b.isReadyToCollect) return a.isReadyToCollect ? -1 : 1;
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
  const pinnedHideoutCanonical = new Set<string>();
  for (const rawKey of input.pinnedHideoutTargets ?? []) {
    const parsed = parseHideoutPinKey(rawKey);
    if (parsed) {
      pinnedHideoutCanonical.add(makeHideoutPinKey(parsed.areaType, parsed.level));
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
        const isQualifyingHideout =
          c.tier === "hideout" &&
          (c.isNextHideoutStage || Boolean(hideoutKey && pinnedHideoutCanonical.has(hideoutKey)));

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
    for (const area of hideoutProgress.areas) {
      const stages = getAreaUpcomingStages(area);
      for (let stageIdx = 0; stageIdx < stages.length; stageIdx++) {
        const stage = stages[stageIdx];
        const pinKey = makeHideoutPinKey(area.type, stage.level);
        if (stageIdx !== 0 && !pinnedHideoutCanonical.has(pinKey)) {
          continue;
        }
        if (area.isConstructing && stageIdx === 0) {
          continue;
        }
        for (let reqIdx = 0; reqIdx < stage.requirements.length; reqIdx++) {
          const req = stage.requirements[reqIdx];
          if (req.kind.toLowerCase() !== "item" || !req.templateId || !req.required) {
            continue;
          }
          const tplLower = req.templateId.trim().toLowerCase();
          if (!tplLower) continue;
          const stash = stashCounts.get(tplLower);
          const owned = req.requiresFoundInRaid ? (stash?.fir ?? 0) : (stash?.total ?? 0);
          const shortage = Math.max(0, req.required - owned);
          if (shortage > 0) {
            recordShortage(
              tplLower,
              `hideout|${area.type}|${stage.level}|${reqIdx}`,
              shortage,
              `${area.name} Lv.${stage.level}`
            );
          }
        }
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
