import { describe, expect, it } from "vitest";
import { resolveSearchItemKeepVerdict } from "../components/CommandSearchModal";
import {
  buildDashboardCraftingAvailability,
  evaluateGroupKeepVerdict,
} from "../domain/hideoutIntel";
import { buildItemAllocations } from "../domain/itemAllocation";
import { formatUnlockCountdown } from "../domain/progressionIntel";
import {
  buildLiveStatusMaps,
  buildQuestIndex,
  getQuestStatus,
  getQuestStatusCategory,
  getTraderAccessState,
  LIGHTKEEPER_TRADER_ID,
} from "../domain/questIndex";
import { buildRaidPrepSummary } from "../domain/raidPrep";
import type {
  HideoutProgressResponseDto,
  QuestBoardMetaDto,
  QuestBranchDto,
  QuestConditionNodeDto,
  QuestStatusQuestDto,
  QuestStatusTraderInfoDto,
  QuestTreeIndexResponseDto,
  RequiredItemInventoryStackDto,
} from "../types/api";
import { ObjectiveProgressState, QuestStatus } from "../types/api";
import { computeNextLoyaltyGap, formatTraderSalesCompact } from "../views/progress/progressUtils";

const PRAPOR_ID = "54cb50c76803fa8b248b4571";
const THERAPIST_ID = "54cb57776803fa99248b456e";
const MECHANIC_ID = "5a7c2eca46aef81a7ca2145d";
const PEACEKEEPER_ID = "5935c25fb3acc3127c3d8cd9";
const FENCE_ID = "579dc571d53a0658a154fbec";

const AUGMENTIN_TPL = "5d1b3a5d86f774252167ba22";
const SALEWA_TPL = "544fb45d4bdc2dee738b4568";
const BOLTS_TPL = "57347c5b245977448d35f6e1";
const SCREWN_NUTS_TPL = "57347c77245977448d35f6e2";
const UNUSED_LOOT_TPL = "59e35ef086f7741777737012";

function makeQuest(
  partial: Partial<QuestBranchDto> & Pick<QuestBranchDto, "questId" | "traderId">
): QuestBranchDto {
  return {
    questName: partial.questName ?? partial.title ?? partial.questId,
    title: partial.title ?? partial.questId,
    minLevel: 1,
    requiredSide: "Pmc",
    prerequisiteQuestIds: [],
    startRequirements: [],
    rewards: [],
    startingItems: [],
    failRewards: [],
    completionState: "Unknown",
    acceptDelaySecondsMin: null,
    acceptDelaySecondsMax: null,
    leadsTo: [],
    unlockedBy: [],
    linkedOtherTraderQuests: [],
    objectives: [],
    failConditions: [],
    failRules: [],
    ...partial,
  };
}

function makeHandoverObjective(
  questId: string,
  idx: number,
  tpls: string[],
  labels: string[],
  quantity: number,
  foundInRaid = true,
  mapId: string | null = null
): QuestConditionNodeDto {
  return {
    objectiveId: `obj-${questId}-${idx}`,
    conditionId: `cond-${questId}-${idx}`,
    rootConditionId: `cond-${questId}-${idx}`,
    questId,
    map: mapId ? { id: mapId, name: mapId, source: "LocationId" } : null,
    questType: "HandoverItem",
    targetQuestId: null,
    conditionText: `Hand over ${labels.join(" / ")}`,
    requiredCount: quantity,
    requiredItems: [
      {
        targetItemTpls: tpls,
        targetItemLabels: labels,
        quantity,
        foundInRaid,
        targetMatch: tpls.length > 1 ? "AnyOf" : "Single",
      },
    ],
    completionState: "Unknown",
    conditionIndex: idx,
    parentId: null,
    visibilityConditionTargets: [],
    children: [],
  };
}

function makeMetaAndTree(
  quests: QuestBranchDto[],
  extraTraders: QuestBoardMetaDto["traders"] = []
): { meta: QuestBoardMetaDto; tree: QuestTreeIndexResponseDto } {
  const baseTraders: QuestBoardMetaDto["traders"] = [
    {
      traderId: PRAPOR_ID,
      name: "Prapor",
      slug: "prapor",
      order: 0,
      loyaltyThresholds: [
        { loyaltyLevel: 1, minLevel: 1, minSalesSum: 0, minStanding: 0 },
        { loyaltyLevel: 2, minLevel: 15, minSalesSum: 750_000, minStanding: 0.2 },
        { loyaltyLevel: 3, minLevel: 26, minSalesSum: 1_500_000, minStanding: 0.35 },
        { loyaltyLevel: 4, minLevel: 36, minSalesSum: 2_300_000, minStanding: 0.5 },
      ],
    },
    { traderId: THERAPIST_ID, name: "Therapist", slug: "therapist", order: 1 },
    { traderId: MECHANIC_ID, name: "Mechanic", slug: "mechanic", order: 2 },
    { traderId: PEACEKEEPER_ID, name: "Peacekeeper", slug: "peacekeeper", order: 3 },
    { traderId: FENCE_ID, name: "Fence", slug: "fence", order: 4 },
    ...extraTraders,
  ];

  const meta: QuestBoardMetaDto = {
    modVersion: "4.1.6",
    indexVersion: "usability-scale-v1",
    indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
    collectorQuestId: "quest-collector",
    traders: baseTraders,
    maps: [
      { mapId: "bigmap", name: "Customs", order: 101, bannerUrl: null, isSynthetic: false },
      { mapId: "shoreline", name: "Shoreline", order: 102, bannerUrl: null, isSynthetic: false },
      { mapId: "woods", name: "Woods", order: 103, bannerUrl: null, isSynthetic: false },
    ],
    specialItemTpls: [],
  };

  const questsByTrader = new Map<string, QuestBranchDto[]>();
  for (const t of baseTraders) {
    questsByTrader.set(t.traderId, []);
  }
  for (const q of quests) {
    const arr = questsByTrader.get(q.traderId) ?? [];
    arr.push(q);
    questsByTrader.set(q.traderId, arr);
  }

  const tree: QuestTreeIndexResponseDto = {
    apiVersion: "1.0.0",
    indexVersion: "usability-scale-v1",
    generatedAtUtc: "2026-01-01T00:00:00Z",
    buildDurationMs: 2,
    stats: {
      traderCount: baseTraders.length,
      questCount: quests.length,
      leafCount: quests.length,
      unresolvedLeafCount: 0,
    },
    traders: baseTraders.map((t) => ({
      traderId: t.traderId,
      name: t.name,
      quests: questsByTrader.get(t.traderId) ?? [],
    })),
  };

  return { meta, tree };
}

describe("resolveSearchItemKeepVerdict multi-TPL & surplus parity", () => {
  it("matches evaluateGroupKeepVerdict for multi-TPL medicine items with non-FIR copies in stash", () => {
    const quests = [
      makeQuest({
        questId: "q-meds",
        title: "Medicine Supply",
        traderId: THERAPIST_ID,
        objectives: [
          makeHandoverObjective(
            "q-meds",
            0,
            [AUGMENTIN_TPL, SALEWA_TPL],
            ["Augmentin", "Salewa"],
            3,
            true
          ),
        ],
      }),
    ];
    const { meta, tree } = makeMetaAndTree(quests);
    const index = buildQuestIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      {
        questId: "q-meds",
        status: QuestStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    // Stash holds 2 non-FIR Augmentin; group needs 3 FIR across Augmentin + Salewa
    const stacks: RequiredItemInventoryStackDto[] = [
      { templateId: AUGMENTIN_TPL, count: 2, foundInRaid: false },
    ];

    const fullAllocation = buildItemAllocations(index, statusMaps, stacks, null, {
      priorityMode: "quests_first",
      sourceFilter: "all",
    });

    expect(fullAllocation.itemGroups).toHaveLength(1);
    const medGroup = fullAllocation.itemGroups[0];
    const groupVerdict = evaluateGroupKeepVerdict(medGroup, fullAllocation, stacks);
    const searchVerdict = resolveSearchItemKeepVerdict(
      AUGMENTIN_TPL,
      "Augmentin",
      fullAllocation,
      stacks
    );

    expect(groupVerdict.verdict).toBe("keep");
    expect(searchVerdict).toEqual(groupVerdict);
    expect(searchVerdict.totalNeeded).toBe(3);
    expect(searchVerdict.firNeeded).toBe(3);
    expect(searchVerdict.inStashTotal).toBe(2);
    expect(searchVerdict.inStashFir).toBe(0);
    expect(searchVerdict.inStashNonFir).toBe(2);
    expect(searchVerdict.surplusTotal).toBe(0);
  });

  it("applies conservative multi-group fallback (keep > surplus > safe_to_sell) and surplus filtering", () => {
    const quests = [
      makeQuest({
        questId: "q-need-bolts",
        title: "Need Bolts",
        traderId: MECHANIC_ID,
        objectives: [makeHandoverObjective("q-need-bolts", 0, [BOLTS_TPL], ["Bolts"], 4, true)],
      }),
      makeQuest({
        questId: "q-multi-bolts",
        title: "Hardware Bundle",
        traderId: MECHANIC_ID,
        objectives: [
          makeHandoverObjective(
            "q-multi-bolts",
            0,
            [BOLTS_TPL, SCREWN_NUTS_TPL],
            ["Bolts", "Screw nuts"],
            1,
            false
          ),
        ],
      }),
      makeQuest({
        questId: "q-done-nuts",
        title: "Completed Nuts",
        traderId: PRAPOR_ID,
        objectives: [
          makeHandoverObjective("q-done-nuts", 0, [SCREWN_NUTS_TPL], ["Screw nuts"], 2, false),
        ],
      }),
    ];
    const { meta, tree } = makeMetaAndTree(quests);
    const index = buildQuestIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      {
        questId: "q-need-bolts",
        status: QuestStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        questId: "q-multi-bolts",
        status: QuestStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      },
      {
        questId: "q-done-nuts",
        status: QuestStatus.Success,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const stacks: RequiredItemInventoryStackDto[] = [
      { templateId: BOLTS_TPL, count: 2, foundInRaid: true },
      { templateId: SCREWN_NUTS_TPL, count: 6, foundInRaid: false },
      { templateId: UNUSED_LOOT_TPL, count: 3, foundInRaid: true },
    ];

    const fullAllocation = buildItemAllocations(index, statusMaps, stacks, null, {
      priorityMode: "quests_first",
      sourceFilter: "all",
    });

    // Bolts appears in multiple groups and total needed (5) > stash (2) => keep
    const boltsVerdict = resolveSearchItemKeepVerdict(BOLTS_TPL, "Bolts", fullAllocation, stacks);
    expect(boltsVerdict.verdict).toBe("keep");
    expect(boltsVerdict.surplusTotal).toBe(0);

    // Unused item with zero commitments in allocation => safe_to_sell
    const unusedVerdict = resolveSearchItemKeepVerdict(
      UNUSED_LOOT_TPL,
      "Unused Loot",
      fullAllocation,
      stacks
    );
    expect(unusedVerdict.verdict).toBe("safe_to_sell");
    expect(unusedVerdict.inStashTotal).toBe(3);

    // Surplus / Safe-to-Sell filter predicate matches RequiredItemsTab logic
    const surplusKeys = new Set(
      fullAllocation.groups
        .filter((g) => {
          const v = evaluateGroupKeepVerdict(g, fullAllocation, stacks);
          return v.surplusTotal > 0 || (v.verdict === "safe_to_sell" && v.inStashTotal > 0);
        })
        .map((g) => g.key)
    );
    const nutsGroup = fullAllocation.itemGroups.find((g) =>
      g.targetItemTpls.includes(SCREWN_NUTS_TPL)
    );
    const boltsOnlyGroup = fullAllocation.itemGroups.find(
      (g) => g.targetItemTpls.length === 1 && g.targetItemTpls[0] === BOLTS_TPL
    );
    expect(nutsGroup).toBeDefined();
    expect(boltsOnlyGroup).toBeDefined();
    expect(surplusKeys.has(nutsGroup!.key)).toBe(true);
    expect(surplusKeys.has(boltsOnlyGroup!.key)).toBe(false);
  });
});

describe("Trader Next Loyalty Level gap & compact currency formatting", () => {
  const praporThresholds = [
    { loyaltyLevel: 1, minLevel: 1, minSalesSum: 0, minStanding: 0 },
    { loyaltyLevel: 2, minLevel: 15, minSalesSum: 750_000, minStanding: 0.2 },
    { loyaltyLevel: 3, minLevel: 26, minSalesSum: 1_500_000, minStanding: 0.35 },
    { loyaltyLevel: 4, minLevel: 36, minSalesSum: 2_300_000, minStanding: 0.5 },
  ];

  it("computes partial vs fully met LL1 -> LL2 gaps accurately", () => {
    const partialInfo: Pick<QuestStatusTraderInfoDto, "loyaltyLevel" | "salesSum" | "standing"> = {
      loyaltyLevel: 1,
      salesSum: 500_000,
      standing: 0.14,
    };
    const partialGap = computeNextLoyaltyGap(partialInfo, praporThresholds, 18);
    expect(partialGap).not.toBeNull();
    expect(partialGap?.currentLoyaltyLevel).toBe(1);
    expect(partialGap?.nextLoyaltyLevel).toBe(2);
    expect(partialGap?.isMaxLevel).toBe(false);
    expect(partialGap?.levelMet).toBe(true);
    expect(partialGap?.levelGap).toBe(0);
    expect(partialGap?.salesMet).toBe(false);
    expect(partialGap?.salesGap).toBe(250_000);
    expect(partialGap?.standingMet).toBe(false);
    expect(partialGap?.standingGap).toBeCloseTo(0.06, 4);
    expect(partialGap?.allMet).toBe(false);

    const metInfo: Pick<QuestStatusTraderInfoDto, "loyaltyLevel" | "salesSum" | "standing"> = {
      loyaltyLevel: 1,
      salesSum: 800_000,
      standing: 0.2,
    };
    const metGap = computeNextLoyaltyGap(metInfo, praporThresholds, 15);
    expect(metGap?.levelMet).toBe(true);
    expect(metGap?.salesMet).toBe(true);
    expect(metGap?.standingMet).toBe(true);
    expect(metGap?.allMet).toBe(true);
  });

  it("handles MAX LL4 capped traders and null/empty thresholds", () => {
    const maxInfo: Pick<QuestStatusTraderInfoDto, "loyaltyLevel" | "salesSum" | "standing"> = {
      loyaltyLevel: 4,
      salesSum: 3_000_000,
      standing: 0.85,
    };
    const maxGap = computeNextLoyaltyGap(maxInfo, praporThresholds, 42);
    expect(maxGap).toEqual({
      currentLoyaltyLevel: 4,
      nextLoyaltyLevel: 4,
      isMaxLevel: true,
      requiredLevel: 0,
      levelGap: 0,
      levelMet: true,
      requiredSalesSum: 0,
      salesGap: 0,
      salesMet: true,
      requiredStanding: 0,
      standingGap: 0,
      standingMet: true,
      allMet: true,
    });

    expect(computeNextLoyaltyGap(null, praporThresholds, 10)).toBeNull();
    expect(computeNextLoyaltyGap(undefined, praporThresholds, 10)).toBeNull();
    expect(computeNextLoyaltyGap({ loyaltyLevel: 1, salesSum: 0, standing: 0 }, [], 10)).toBeNull();
    expect(
      computeNextLoyaltyGap({ loyaltyLevel: 4, salesSum: 0, standing: 0 }, null, 40)?.isMaxLevel
    ).toBe(true);
  });

  it("formats trader sales compactly in Roubles and Peacekeeper USD", () => {
    expect(formatTraderSalesCompact(0, "prapor")).toBe("₽0");
    expect(formatTraderSalesCompact(500, "prapor")).toBe("₽500");
    expect(formatTraderSalesCompact(750_000, "prapor")).toBe("₽750k");
    expect(formatTraderSalesCompact(1_200_000, "therapist")).toBe("₽1.2M");
    expect(formatTraderSalesCompact(2_000_000, "mechanic")).toBe("₽2M");

    expect(formatTraderSalesCompact(800, "peacekeeper")).toBe("$800");
    expect(formatTraderSalesCompact(12_500, "peacekeeper")).toBe("$12.5k");
    expect(formatTraderSalesCompact(1_500_000, PEACEKEEPER_ID)).toBe("$1.5M");
  });
});

describe("Wipe-stage scale & edge-case simulations", () => {
  it("handles mid-game scale: 25 active quests (12 on Customs), 80+ item groups, active craft timer & shortage craft suggestions", () => {
    const quests: QuestBranchDto[] = [];
    const statusEntries: QuestStatusQuestDto[] = [];
    const stacks: RequiredItemInventoryStackDto[] = [];

    // Generate 85 distinct item TPLs so allocation produces 80+ item groups
    const totalItemTpls = 85;
    const itemTpls = Array.from(
      { length: totalItemTpls },
      (_, i) => `tpl-midgame-${String(i).padStart(3, "0")}`
    );

    for (let qIdx = 0; qIdx < 25; qIdx++) {
      const questId = `q-mid-${qIdx}`;
      const isCustoms = qIdx < 12;
      const mapId = isCustoms ? "bigmap" : qIdx % 2 === 0 ? "shoreline" : "woods";
      const objectives: QuestConditionNodeDto[] = [];

      // Assign 3-4 distinct items per quest to cover all 85 TPLs across 25 active quests
      for (let itemOffset = 0; itemOffset < 4; itemOffset++) {
        const tplIndex = (qIdx * 4 + itemOffset) % totalItemTpls;
        const tpl = itemTpls[tplIndex];
        objectives.push(
          makeHandoverObjective(
            questId,
            itemOffset,
            [tpl],
            [`Midgame Item ${tplIndex}`],
            2 + (tplIndex % 3),
            tplIndex % 2 === 0,
            mapId
          )
        );
      }

      // Add overlapping Dorms kill/time-window objectives on Customs to exercise synergies + conflicts
      if (isCustoms && qIdx < 4) {
        objectives.push({
          objectiveId: `obj-${questId}-kill`,
          conditionId: `cond-${questId}-kill`,
          rootConditionId: `cond-${questId}-kill`,
          questId,
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          questType: "Kill",
          targetQuestId: null,
          conditionText: "Eliminate Scavs around Dorms",
          requiredCount: 5,
          requiredItems: [],
          completionState: "Unknown",
          conditionIndex: 10,
          parentId: null,
          visibilityConditionTargets: [],
          raidConstraints: {
            daytimeFrom: qIdx === 0 ? 22 : 6,
            daytimeTo: qIdx === 0 ? 4 : 18,
            weaponLabels: qIdx === 0 ? ["MP-133"] : qIdx === 1 ? ["AKM"] : [],
          },
          children: [],
        });
      }

      quests.push(
        makeQuest({
          questId,
          title: `Midgame Quest ${qIdx}`,
          traderId: qIdx % 2 === 0 ? PRAPOR_ID : THERAPIST_ID,
          minLevel: 10 + (qIdx % 10),
          objectives,
        })
      );

      statusEntries.push({
        questId,
        status: QuestStatus.Started,
        completedConditionIds: [],
        objectives: objectives.map((o) => ({
          objectiveId: o.objectiveId,
          conditionId: o.conditionId,
          state: ObjectiveProgressState.InProgress,
          progress: { current: 0, required: o.requiredCount ?? 1, percent: 0 },
          quantity: { current: 0, required: o.requiredCount ?? 1 },
        })),
      });
    }

    // Populate stash for first 50 items (mix of FIR and non-FIR), leave items 50..84 in shortage
    for (let i = 0; i < 50; i++) {
      stacks.push({
        templateId: itemTpls[i],
        count: i < 20 ? 10 : 1,
        foundInRaid: i % 2 === 0,
      });
    }

    const nowUnix = 1_700_000_000;
    const hideoutProgress: HideoutProgressResponseDto = {
      apiVersion: "1.0.0",
      hideoutVersion: "hv-midgame",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      profile: { profileId: "mid-1", nickname: "TerraMid", side: "Usec", level: 22 },
      areas: [
        {
          type: 7,
          name: "Medstation",
          currentLevel: 2,
          maxLevel: 3,
          progress01: 0.66,
          isConstructing: false,
          currentStageDescription: "",
          canUpgradeNow: false,
          nextStage: null,
          upcomingStages: [
            {
              level: 3,
              description: "Medstation Lv3",
              constructionTimeSeconds: 7200,
              requirements: [
                {
                  kind: "Item",
                  display: "Midgame Item 80",
                  required: 2,
                  current: 0,
                  isMet: false,
                  requiresFoundInRaid: true,
                  templateId: itemTpls[80],
                },
              ],
            },
          ],
        },
      ],
      activeCrafts: [
        {
          recipeId: "craft-active-1",
          areaType: 7,
          areaName: "Medstation",
          endProductTpl: itemTpls[55],
          productLabel: "Midgame Item 55",
          count: 2,
          startTimestampUnix: nowUnix - 600,
          productionTimeSeconds: 1800,
          completeTimeUnix: nowUnix + 1200,
          isReadyToCollect: false,
          isContinuous: false,
          isScavCase: false,
          isCultistCircle: false,
        },
        {
          recipeId: "craft-ready-1",
          areaType: 7,
          areaName: "Medstation",
          endProductTpl: itemTpls[56],
          productLabel: "Midgame Item 56",
          count: 1,
          startTimestampUnix: nowUnix - 2000,
          productionTimeSeconds: 1200,
          completeTimeUnix: nowUnix - 800,
          isReadyToCollect: true,
          isContinuous: false,
          isScavCase: false,
          isCultistCircle: false,
        },
      ],
      craftRecipes: [
        {
          recipeId: "craft-shortage-1",
          areaType: 7,
          areaName: "Medstation",
          requiredAreaLevel: 2,
          endProductTpl: itemTpls[80],
          endProductLabel: "Midgame Item 80",
          count: 2,
          productionTimeSeconds: 2400,
          requiredQuestIds: [],
          ingredients: [
            {
              templateId: itemTpls[0],
              label: "Midgame Item 0",
              count: 2,
              isTool: false,
              requiresFoundInRaid: false,
              inStashCount: 10,
            },
          ],
        },
      ],
    };

    const { meta, tree } = makeMetaAndTree(quests);
    const index = buildQuestIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps(statusEntries);

    // 1. Raid Prep summary on Customs (12 overlapping quests)
    const customsPrep = buildRaidPrepSummary("bigmap", index, statusMaps, stacks);
    expect(customsPrep).not.toBeNull();
    expect(customsPrep!.questCount).toBe(12);
    expect(customsPrep!.hasTimeWindowConflict).toBe(true);
    expect(customsPrep!.loadoutConflicts.length).toBeGreaterThan(0);
    expect(customsPrep!.synergyClusters.length).toBeGreaterThan(0);

    // 2. Item allocation across 85 item groups
    const allocation = buildItemAllocations(index, statusMaps, stacks, hideoutProgress, {
      priorityMode: "quests_first",
      sourceFilter: "all",
    });
    expect(allocation.itemGroups.length).toBeGreaterThanOrEqual(80);
    for (const group of allocation.itemGroups) {
      expect(Number.isFinite(group.totalNeeded)).toBe(true);
      expect(group.totalNeeded).toBeGreaterThanOrEqual(0);
      expect(Number.isFinite(group.inStashTotal)).toBe(true);
      expect(group.inStashTotal).toBeGreaterThanOrEqual(0);
      expect(Number.isFinite(group.allocatedTotal)).toBe(true);
      expect(group.allocatedTotal).toBeGreaterThanOrEqual(0);
      expect(Number.isFinite(group.shortageTotal)).toBe(true);
      expect(group.shortageTotal).toBeGreaterThanOrEqual(0);

      const verdict = evaluateGroupKeepVerdict(group, allocation, stacks);
      expect(Number.isFinite(verdict.surplusTotal)).toBe(true);
      expect(verdict.surplusTotal).toBeGreaterThanOrEqual(0);
      expect(verdict.inStashTotal).toBeGreaterThanOrEqual(0);
      expect(["keep", "surplus", "safe_to_sell"]).toContain(verdict.verdict);
    }

    // 3. Dashboard Crafting Availability (active timer + ready + shortage suggestion)
    const craftAvail = buildDashboardCraftingAvailability({
      hideoutProgress,
      questIndex: index,
      statusMaps,
      inventoryStacks: stacks,
      nowUnix,
    });
    expect(craftAvail.inProgressCount).toBe(1);
    expect(craftAvail.readyToCollectCount).toBe(1);
    expect(craftAvail.craftableForNeedsCount).toBeGreaterThanOrEqual(1);
    expect(craftAvail.readyForNeeds.some((item) => item.recipeId === "craft-shortage-1")).toBe(
      true
    );
    const shortageSuggestion = craftAvail.readyForNeeds.find(
      (item) => item.recipeId === "craft-shortage-1"
    );
    expect(shortageSuggestion?.shortageCount).toBeGreaterThan(0);
  });

  it("handles endgame scale: 200+ completed quests, mixed Active vs Prerequisite-locked Kappa chain, AvailableAfter countdowns & trader locks", () => {
    const quests: QuestBranchDto[] = [];
    const statusEntries: QuestStatusQuestDto[] = [];

    // 205 completed quests
    for (let i = 0; i < 205; i++) {
      const questId = `q-done-${i}`;
      quests.push(
        makeQuest({
          questId,
          title: `Completed Quest ${i}`,
          traderId: i % 2 === 0 ? PRAPOR_ID : THERAPIST_ID,
          minLevel: 1 + (i % 40),
        })
      );
      statusEntries.push({
        questId,
        status: QuestStatus.Success,
        completedConditionIds: [],
        objectives: [],
      });
    }

    // Kappa prerequisite chain: k1 (Started) -> k2 (AvailableAfter) -> k3 (Locked) -> Collector (Locked)
    quests.push(
      makeQuest({
        questId: "q-kappa-1",
        title: "The Guide",
        traderId: PEACEKEEPER_ID,
        minLevel: 40,
      }),
      makeQuest({
        questId: "q-kappa-2",
        title: "Insomnia",
        traderId: PRAPOR_ID,
        minLevel: 42,
        prerequisiteQuestIds: ["q-kappa-1"],
      }),
      makeQuest({
        questId: "q-kappa-3",
        title: "Psycho Sniper",
        traderId: MECHANIC_ID,
        minLevel: 44,
        prerequisiteQuestIds: ["q-kappa-2"],
      }),
      makeQuest({
        questId: "quest-collector",
        title: "Collector",
        traderId: FENCE_ID,
        minLevel: 48,
        prerequisiteQuestIds: ["q-kappa-1", "q-kappa-2", "q-kappa-3"],
      }),
      // Lightkeeper quest unlocked later
      makeQuest({
        questId: "q-lk-1",
        title: "Information Source",
        traderId: LIGHTKEEPER_TRADER_ID,
        minLevel: 35,
        prerequisiteQuestIds: ["q-kappa-1"],
      })
    );

    const nowUnix = 1_700_000_000;
    statusEntries.push(
      {
        questId: "q-kappa-1",
        status: QuestStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        questId: "q-kappa-2",
        status: QuestStatus.AvailableAfter,
        completedConditionIds: [],
        objectives: [],
        availableAfterUnlockUnix: nowUnix + 3665,
      },
      {
        questId: "q-kappa-3",
        status: QuestStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      },
      {
        questId: "quest-collector",
        status: QuestStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      },
      {
        questId: "q-lk-1",
        status: QuestStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      }
    );

    const { meta, tree } = makeMetaAndTree(quests, [
      { traderId: LIGHTKEEPER_TRADER_ID, name: "Lightkeeper", slug: "lightkeeper", order: 5 },
    ]);
    const index = buildQuestIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps(statusEntries);

    expect(index.allQuests).toHaveLength(210);
    expect(index.kappaRequiredIds.has("q-kappa-1")).toBe(true);
    expect(index.kappaRequiredIds.has("q-kappa-2")).toBe(true);
    expect(index.kappaRequiredIds.has("q-kappa-3")).toBe(true);
    expect(index.kappaRequiredIds.has("quest-collector")).toBe(true);

    // Status partitioning
    let completed = 0;
    let active = 0;
    let available = 0;
    let locked = 0;
    for (const q of index.allQuests) {
      const cat = getQuestStatusCategory(getQuestStatus(q.questId, statusMaps));
      if (cat === "complete") completed++;
      else if (cat === "active") active++;
      else if (cat === "available") available++;
      else if (cat === "locked") locked++;
    }
    expect(completed).toBe(205);
    expect(active).toBe(1);
    expect(available).toBe(1); // AvailableAfter counts as available/time-gated
    expect(locked).toBe(3);

    // AvailableAfter unlock countdown (formatUnlockCountdown takes nowMs in milliseconds)
    const unlockUnix = statusMaps.availableAfterUnlockUnixByQuestId.get("q-kappa-2");
    expect(unlockUnix).toBe(nowUnix + 3665);
    expect(formatUnlockCountdown(unlockUnix, nowUnix * 1000)).toBe("1h 1m");
    expect(formatUnlockCountdown(unlockUnix, (nowUnix + 4000) * 1000)).toBe("");

    // Trader lock classification (Lightkeeper locked vs Fence/Prapor unlocked)
    const traderStatusById = new Map<string, QuestStatusTraderInfoDto>([
      [
        PRAPOR_ID,
        {
          traderId: PRAPOR_ID,
          unlocked: true,
          disabled: false,
          loyaltyLevel: 4,
          standing: 0.9,
          salesSum: 5_000_000,
          nextResupply: 0,
        },
      ],
      [
        LIGHTKEEPER_TRADER_ID,
        {
          traderId: LIGHTKEEPER_TRADER_ID,
          unlocked: false,
          disabled: false,
          loyaltyLevel: 1,
          standing: 0,
          salesSum: 0,
          nextResupply: 0,
        },
      ],
    ]);

    const lkAccess = getTraderAccessState(
      LIGHTKEEPER_TRADER_ID,
      index.allQuests.filter((q) => q.traderId === LIGHTKEEPER_TRADER_ID),
      index,
      statusMaps,
      traderStatusById,
      48
    );
    expect(lkAccess.kind).toBe("trader_locked");

    const praporAccess = getTraderAccessState(
      PRAPOR_ID,
      index.allQuests.filter((q) => q.traderId === PRAPOR_ID),
      index,
      statusMaps,
      traderStatusById,
      48
    );
    expect(praporAccess.kind).toBe("unlocked");
    expect(praporAccess.completedCount).toBe(103);
  });
});
