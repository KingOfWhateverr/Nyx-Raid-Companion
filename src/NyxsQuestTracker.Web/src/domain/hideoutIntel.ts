import type {
  HideoutAreaProgressDto,
  HideoutCraftIngredientDto,
  HideoutCraftRecipeDto,
  HideoutNextStageDto,
  HideoutProgressResponseDto,
  RepeatableQuestDto,
  RequiredItemInventoryStackDto,
} from "../types/api";
import { QuestStatus } from "../types/api";
import {
  collectDedupedQuestRequirements,
  type ItemAllocationResult,
  isCurrencyTemplateId,
} from "./itemAllocation";
import {
  type BuiltQuestIndex,
  getQuestDisplayTitle,
  getQuestStatus,
  isQuestActiveStatus,
  isQuestAvailableStatus,
  type LiveStatusMaps,
} from "./questIndex";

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
  questNeeded: number;
  hideoutNeeded: number;
  firNeeded: number;
  nonFirNeeded: number;
  inStashTotal: number;
  inStashFir: number;
  inStashNonFir: number;
  surplusTotal: number;
  surplusFir: number;
  surplusNonFir: number;
  linkedNames: string[];
  verdict: KeepVerdictKind;
}

export function evaluateItemKeepVerdict(
  tpl: string,
  allocationResult: ItemAllocationResult,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined
): ItemKeepVerdict {
  const trimmedTpl = tpl.trim();
  const normTpl = trimmedTpl.toLowerCase();

  let totalNeeded = 0;
  let questNeeded = 0;
  let hideoutNeeded = 0;
  let firNeeded = 0;
  let nonFirNeeded = 0;
  const linkedNames: string[] = [];
  const seenLinked = new Set<string>();

  if (normTpl) {
    for (const group of allocationResult.groups) {
      const matchesTpl = group.targetItemTpls.some((t) => t.trim().toLowerCase() === normTpl);
      if (!matchesTpl) {
        continue;
      }

      for (const c of group.commitments) {
        if (c.remainingNeeded <= 0) {
          continue;
        }
        totalNeeded += c.remainingNeeded;
        if (c.source === "quest") {
          questNeeded += c.remainingNeeded;
        } else if (c.source === "hideout") {
          hideoutNeeded += c.remainingNeeded;
        }

        if (c.foundInRaid) {
          firNeeded += c.remainingNeeded;
        } else {
          nonFirNeeded += c.remainingNeeded;
        }

        const name = c.questTitle.trim();
        if (name && !seenLinked.has(name)) {
          seenLinked.add(name);
          linkedNames.push(name);
        }
      }
    }
  }

  let inStashTotal = 0;
  let inStashFir = 0;
  if (normTpl) {
    for (const stack of inventoryStacks ?? []) {
      if (stack.count <= 0) continue;
      if (stack.templateId?.trim().toLowerCase() !== normTpl) continue;
      inStashTotal += stack.count;
      if (stack.foundInRaid === true) {
        inStashFir += stack.count;
      }
    }
  }

  const inStashNonFir = Math.max(0, inStashTotal - inStashFir);
  const surplusTotal = Math.max(0, inStashTotal - totalNeeded);
  const surplusFir = Math.max(0, inStashFir - firNeeded);
  // Excess non-FIR copies not needed for remaining non-FIR needs (cannot satisfy FIR needs)
  const surplusNonFir = Math.max(0, inStashNonFir - nonFirNeeded);

  let verdict: KeepVerdictKind;
  if (totalNeeded === 0 || (inStashTotal > 0 && surplusTotal === inStashTotal)) {
    verdict = "safe_to_sell";
  } else if (surplusTotal > 0 && totalNeeded > 0) {
    verdict = "surplus";
  } else {
    verdict = "keep";
  }

  return {
    tpl: trimmedTpl,
    totalNeeded,
    questNeeded,
    hideoutNeeded,
    firNeeded,
    nonFirNeeded,
    inStashTotal,
    inStashFir,
    inStashNonFir,
    surplusTotal,
    surplusFir,
    surplusNonFir,
    linkedNames,
    verdict,
  };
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
  questUnlocked: boolean;
  missingQuestIds: string[];
  missingQuestTitles: string[];
  ingredientsReadyCount: number;
  ingredientsTotalCount: number;
  canCraftNow: boolean;
  endProductTpl: string;
  endProductLabel: string;
  count: number;
  productionTimeSeconds: number;
  ingredients: HideoutCraftIngredientDto[];
}

export function findCraftSuggestionsForItem(
  tpl: string,
  hideoutProgress: HideoutProgressResponseDto | null | undefined,
  questIndex: BuiltQuestIndex | null | undefined,
  statusMaps: LiveStatusMaps | null | undefined
): HideoutCraftSuggestion[] {
  const normTpl = tpl.trim().toLowerCase();
  const recipes = hideoutProgress?.craftRecipes ?? [];
  if (!normTpl || recipes.length === 0) {
    return [];
  }

  const areaLevelByType = new Map<number, number>();
  for (const area of hideoutProgress?.areas ?? []) {
    areaLevelByType.set(area.type, area.currentLevel);
  }

  const suggestions: HideoutCraftSuggestion[] = [];

  for (const recipe of recipes) {
    if (recipe.endProductTpl?.trim().toLowerCase() !== normTpl) {
      continue;
    }

    const stationCurrentLevel = areaLevelByType.get(recipe.areaType) ?? 0;
    const stationReady = stationCurrentLevel >= recipe.requiredAreaLevel;

    const missingQuestIds: string[] = [];
    const missingQuestTitles: string[] = [];
    const seenMissingIds = new Set<string>();

    for (const rawQid of recipe.requiredQuestIds ?? []) {
      const qid = rawQid.trim();
      if (!qid || seenMissingIds.has(qid)) {
        continue;
      }
      if (getQuestStatus(qid, statusMaps) !== QuestStatus.Success) {
        seenMissingIds.add(qid);
        missingQuestIds.push(qid);
        const quest = questIndex?.questById.get(qid);
        missingQuestTitles.push(quest ? getQuestDisplayTitle(quest) : qid);
      }
    }

    const questUnlocked = missingQuestIds.length === 0;
    const ingredients = recipe.ingredients ?? [];
    const ingredientsTotalCount = ingredients.length;
    let ingredientsReadyCount = 0;
    for (const ing of ingredients) {
      if (ing.inStashCount >= ing.count) {
        ingredientsReadyCount++;
      }
    }
    const canCraftNow =
      stationReady && questUnlocked && ingredientsReadyCount === ingredientsTotalCount;

    suggestions.push({
      recipe,
      recipeId: recipe.recipeId,
      areaType: recipe.areaType,
      areaName: recipe.areaName,
      requiredAreaLevel: recipe.requiredAreaLevel,
      stationCurrentLevel,
      stationReady,
      questUnlocked,
      missingQuestIds,
      missingQuestTitles,
      ingredientsReadyCount,
      ingredientsTotalCount,
      canCraftNow,
      endProductTpl: recipe.endProductTpl,
      endProductLabel: recipe.endProductLabel,
      count: recipe.count,
      productionTimeSeconds: recipe.productionTimeSeconds,
      ingredients,
    });
  }

  suggestions.sort((a, b) => {
    if (a.canCraftNow !== b.canCraftNow) return a.canCraftNow ? -1 : 1;
    const aUnlocked = a.stationReady && a.questUnlocked;
    const bUnlocked = b.stationReady && b.questUnlocked;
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

// ---------------------------------------------------------------------------
// 4. Global Pinned Scavenging Checklist (Hideout + Quests)
// ---------------------------------------------------------------------------

export interface GlobalPinnedLootSource {
  kind: "hideout" | "quest";
  id: string;
  label: string;
  mapId?: string | null;
  canUpgradeNow?: boolean;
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

interface LootAccumulator {
  templateId: string;
  label: string;
  requiresFoundInRaid: boolean;
  isCurrency: boolean;
  needed: number;
  sources: Map<string, GlobalPinnedLootSource>;
}

export function buildGlobalPinnedLootList(
  questIndex: BuiltQuestIndex | null | undefined,
  statusMaps: LiveStatusMaps | null | undefined,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  hideoutProgress: HideoutProgressResponseDto | null | undefined,
  pinnedQuestIds: ReadonlySet<string> | null | undefined,
  pinnedHideoutTargets: ReadonlySet<string> | null | undefined,
  repeatableQuests?: readonly RepeatableQuestDto[] | null | undefined
): GlobalPinnedLootItem[] {
  const stashCounts = buildStashCountsByTpl(inventoryStacks);
  const itemsByKey = new Map<string, LootAccumulator>();

  const addEntry = (params: {
    templateId: string;
    label: string;
    requiresFoundInRaid: boolean;
    needed: number;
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
        needed: 0,
        sources: new Map(),
      };
      itemsByKey.set(key, acc);
    }
    acc.needed += params.needed;

    const sourceKey = `${params.source.kind}|${params.source.id}`;
    const existingSource = acc.sources.get(sourceKey);
    if (!existingSource) {
      acc.sources.set(sourceKey, params.source);
    } else if (!existingSource.mapId && params.source.mapId) {
      existingSource.mapId = params.source.mapId;
    }
  };

  // 1. Pinned Hideout stages
  if (pinnedHideoutTargets && pinnedHideoutTargets.size > 0 && hideoutProgress?.areas?.length) {
    const areaByType = new Map<number, HideoutAreaProgressDto>();
    for (const area of hideoutProgress.areas) {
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

  // 2. Pinned active/available quests & repeatables
  if (questIndex && pinnedQuestIds && pinnedQuestIds.size > 0) {
    const pinnedLower = new Set<string>();
    for (const id of pinnedQuestIds) {
      const norm = id.trim().toLowerCase();
      if (norm) pinnedLower.add(norm);
    }

    const matchedPinnedQuestIds = new Set<string>(pinnedQuestIds);
    for (const q of questIndex.allQuests) {
      if (pinnedLower.has(q.questId.toLowerCase())) {
        matchedPinnedQuestIds.add(q.questId);
      }
    }
    for (const rq of repeatableQuests ?? []) {
      if (pinnedLower.has(rq.questId.toLowerCase())) {
        matchedPinnedQuestIds.add(rq.questId);
      }
    }

    const questReqs = collectDedupedQuestRequirements(
      questIndex,
      statusMaps,
      {
        pinnedOnly: true,
        pinnedQuestIds: matchedPinnedQuestIds,
        includeRepeatables: true,
        repeatableQuests: repeatableQuests ?? [],
      },
      true
    );

    for (const req of questReqs) {
      if (req.remainingNeeded <= 0) {
        continue;
      }
      if (!isQuestActiveStatus(req.questStatus) && !isQuestAvailableStatus(req.questStatus)) {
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
          kind: "quest",
          id: req.questId,
          label: req.questTitle,
          mapId: req.mapId,
        },
      });
    }
  }

  const results: GlobalPinnedLootItem[] = [];
  for (const acc of itemsByKey.values()) {
    const stash = stashCounts.get(acc.templateId.toLowerCase());
    const inStash = acc.requiresFoundInRaid ? (stash?.fir ?? 0) : (stash?.total ?? 0);
    const shortage = Math.max(0, acc.needed - inStash);
    const craftSuggestions =
      shortage > 0
        ? findCraftSuggestionsForItem(acc.templateId, hideoutProgress, questIndex, statusMaps)
        : [];

    results.push({
      templateId: acc.templateId,
      label: acc.label,
      requiresFoundInRaid: acc.requiresFoundInRaid,
      isCurrency: acc.isCurrency,
      needed: acc.needed,
      inStash,
      shortage,
      sources: Array.from(acc.sources.values()),
      craftSuggestions,
    });
  }

  const sourcePriorityRank = (item: GlobalPinnedLootItem): number => {
    const hasHideout = item.sources.some((s) => s.kind === "hideout");
    const hasQuest = item.sources.some((s) => s.kind === "quest");
    if (hasHideout && hasQuest) return 2;
    if (hasHideout) return 1;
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
