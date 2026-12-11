import { describe, expect, it } from "vitest";
import {
  buildChoiceForkMap,
  buildUnlockSearchEntries,
  buildXpMilestoneForecast,
  computeTargetPathCost,
  evaluateTraderDerankRisks,
  formatUnlockCountdown,
  getChoiceComparisonForQuest,
  resolveMilestonePreset,
  searchUnlockEntries,
} from "../domain/progressionIntel";
import {
  BTR_DRIVER_TRADER_ID,
  buildLiveStatusMaps,
  buildQuestIndex,
  LIGHTKEEPER_TRADER_ID,
} from "../domain/questIndex";
import type {
  QuestBoardMetaDto,
  QuestBranchDto,
  QuestStatusTraderInfoDto,
  QuestTreeIndexResponseDto,
  RepeatableQuestDto,
} from "../types/api";
import { QuestStatus } from "../types/api";

const PRAPOR_ID = "54cb50c76803fa8b248b4571";
const THERAPIST_ID = "54cb57776803fa99248b456e";
const SKIER_ID = "58330581ace78e27b8b10cee";
const MECHANIC_ID = "5a7c2eca46aef81a7ca2145d";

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

function makeTraderStatus(
  traderId: string,
  loyaltyLevel: number,
  standing: number
): QuestStatusTraderInfoDto {
  return {
    traderId,
    loyaltyLevel,
    salesSum: 1_000_000,
    standing,
    nextResupply: 0,
    unlocked: true,
    disabled: false,
  };
}

describe("progressionIntel engine", () => {
  it("builds 3-way QuestConsequence choice forks and resolves getChoiceComparisonForQuest", () => {
    const qSkier = makeQuest({
      questId: "q-chem4",
      title: "Chemical - Part 4",
      traderId: SKIER_ID,
      rewards: [
        {
          type: "TraderStanding",
          label: "Skier +0.1",
          amount: null,
          targetTraderId: SKIER_ID,
          standingDelta: 0.1,
        },
        {
          type: "TraderStanding",
          label: "Prapor -0.25",
          amount: null,
          targetTraderId: PRAPOR_ID,
          standingDelta: -0.25,
        },
      ],
      leadsTo: [
        {
          trigger: "OnComplete",
          sourceQuestId: "q-chem4",
          targetQuestId: "q-skier-followup",
          targetTraderId: SKIER_ID,
          targetStatuses: [4],
        },
      ],
      failRules: [
        {
          rootConditionId: "fr-skier-1",
          rootConditionType: "Quest",
          category: "QuestConsequence",
          triggerKind: "QuestStatus",
          effectKind: "FailQuest",
          effectScope: "Quest",
          targetQuestId: "q-out-of-curiosity",
          targetStatuses: [4],
        },
        {
          rootConditionId: "fr-skier-2",
          rootConditionType: "Quest",
          category: "QuestConsequence",
          triggerKind: "QuestStatus",
          effectKind: "FailQuest",
          effectScope: "Quest",
          targetQuestId: "q-big-customer",
          targetStatuses: [4],
        },
      ],
    });

    const qTherapist = makeQuest({
      questId: "q-out-of-curiosity",
      title: "Out of Curiosity",
      traderId: THERAPIST_ID,
      rewards: [
        {
          type: "TraderStanding",
          label: "Therapist +0.15",
          amount: null,
          targetTraderId: THERAPIST_ID,
          standingDelta: 0.15,
        },
      ],
      failRules: [
        {
          rootConditionId: "fr-th-1",
          rootConditionType: "Quest",
          category: "QuestConsequence",
          triggerKind: "QuestStatus",
          effectKind: "FailQuest",
          effectScope: "Quest",
          targetQuestId: "q-chem4",
          targetStatuses: [4],
        },
        {
          rootConditionId: "fr-th-2",
          rootConditionType: "Quest",
          category: "QuestConsequence",
          triggerKind: "QuestStatus",
          effectKind: "FailQuest",
          effectScope: "Quest",
          targetQuestId: "q-big-customer",
          targetStatuses: [4],
        },
      ],
    });

    const qPrapor = makeQuest({
      questId: "q-big-customer",
      title: "Big Customer",
      traderId: PRAPOR_ID,
      rewards: [
        {
          type: "TraderStanding",
          label: "Prapor +0.15",
          amount: null,
          targetTraderId: PRAPOR_ID,
          standingDelta: 0.15,
        },
      ],
      failRules: [
        {
          rootConditionId: "fr-pr-1",
          rootConditionType: "Quest",
          category: "QuestConsequence",
          triggerKind: "QuestStatus",
          effectKind: "FailQuest",
          effectScope: "Quest",
          targetQuestId: "q-chem4",
          targetStatuses: [4],
        },
      ],
    });

    const qFollowup = makeQuest({
      questId: "q-skier-followup",
      title: "Skier Follow-Up",
      traderId: SKIER_ID,
      prerequisiteQuestIds: ["q-chem4"],
    });

    const meta: QuestBoardMetaDto = {
      modVersion: "4.1.0",
      indexVersion: "fork-1",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorQuestId: "collector",
      traders: [
        {
          traderId: PRAPOR_ID,
          name: "Prapor",
          slug: "prapor",
          order: 0,
          loyaltyThresholds: [
            { loyaltyLevel: 1, minLevel: 1, minSalesSum: 0, minStanding: 0 },
            { loyaltyLevel: 2, minLevel: 15, minSalesSum: 750000, minStanding: 0.2 },
          ],
        },
        { traderId: THERAPIST_ID, name: "Therapist", slug: "therapist", order: 1 },
        { traderId: SKIER_ID, name: "Skier", slug: "skier", order: 2 },
      ],
      maps: [],
      specialItemTpls: [],
    };
    const tree: QuestTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "fork-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 3, questCount: 4, leafCount: 0, unresolvedLeafCount: 0 },
      traders: [
        { traderId: PRAPOR_ID, name: "Prapor", quests: [qPrapor] },
        { traderId: THERAPIST_ID, name: "Therapist", quests: [qTherapist] },
        { traderId: SKIER_ID, name: "Skier", quests: [qSkier, qFollowup] },
      ],
    };

    const index = buildQuestIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      {
        questId: "q-chem4",
        status: QuestStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        questId: "q-out-of-curiosity",
        status: QuestStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        questId: "q-big-customer",
        status: QuestStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const traderStatusById = new Map<string, QuestStatusTraderInfoDto>([
      [PRAPOR_ID, makeTraderStatus(PRAPOR_ID, 2, 0.25)],
      [THERAPIST_ID, makeTraderStatus(THERAPIST_ID, 2, 0.3)],
      [SKIER_ID, makeTraderStatus(SKIER_ID, 2, 0.25)],
    ]);

    const forkMap = buildChoiceForkMap(index, statusMaps, traderStatusById);
    expect(forkMap.size).toBe(3);

    const cmpFromMap = getChoiceComparisonForQuest("q-out-of-curiosity", forkMap);
    const cmpFromIndex = getChoiceComparisonForQuest(
      "q-chem4",
      index,
      statusMaps,
      traderStatusById
    );
    expect(cmpFromMap).not.toBeNull();
    expect(cmpFromIndex).not.toBeNull();
    expect(cmpFromMap!.forkId).toBe(cmpFromIndex!.forkId);
    expect(cmpFromMap!.options).toHaveLength(3);

    const skierOpt = cmpFromMap!.options.find((o) => o.questId === "q-chem4")!;
    expect(skierOpt.unlocksQuestIds).toEqual(["q-skier-followup"]);
    expect(skierOpt.standingDeltas).toEqual(
      expect.arrayContaining([
        { traderId: SKIER_ID, traderName: "Skier", delta: 0.1 },
        { traderId: PRAPOR_ID, traderName: "Prapor", delta: -0.25 },
      ])
    );
    expect(skierOpt.derankRisks).toHaveLength(1);
    expect(skierOpt.derankRisks[0].traderId).toBe(PRAPOR_ID);
    expect(skierOpt.derankRisks[0].projectedLoyaltyLevel).toBe(1);

    expect(getChoiceComparisonForQuest("q-skier-followup", forkMap)).toBeNull();
  });

  it("evaluates trader derank risks when standing + standingDelta < minStanding and links recovery quests", () => {
    const qRisky = makeQuest({
      questId: "q-risky",
      title: "Risky Betrayal",
      traderId: SKIER_ID,
      rewards: [
        {
          type: "TraderStanding",
          label: "Prapor -0.20",
          amount: null,
          targetTraderId: PRAPOR_ID,
          standingDelta: -0.2,
        },
      ],
      failRewards: [
        {
          type: "TraderStanding",
          label: "Skier -0.15",
          amount: null,
          targetTraderId: SKIER_ID,
          standingDelta: -0.15,
        },
      ],
    });

    const qRecovery = makeQuest({
      questId: "q-trust-regain",
      title: "Trust Regain",
      traderId: PRAPOR_ID,
      rewards: [
        {
          type: "TraderStandingRestore",
          label: "Prapor +0.25",
          amount: null,
          targetTraderId: PRAPOR_ID,
          standingDelta: 0.25,
        },
      ],
    });

    const meta: QuestBoardMetaDto = {
      modVersion: "4.1.0",
      indexVersion: "derank-1",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorQuestId: "collector",
      traders: [
        {
          traderId: PRAPOR_ID,
          name: "Prapor",
          slug: "prapor",
          order: 0,
          loyaltyThresholds: [
            { loyaltyLevel: 1, minLevel: 1, minSalesSum: 0, minStanding: 0 },
            { loyaltyLevel: 2, minLevel: 15, minSalesSum: 750000, minStanding: 0.2 },
            { loyaltyLevel: 3, minLevel: 26, minSalesSum: 1500000, minStanding: 0.35 },
          ],
        },
        {
          traderId: SKIER_ID,
          name: "Skier",
          slug: "skier",
          order: 1,
          loyaltyThresholds: [
            { loyaltyLevel: 1, minLevel: 1, minSalesSum: 0, minStanding: 0 },
            { loyaltyLevel: 2, minLevel: 15, minSalesSum: 800000, minStanding: 0.2 },
          ],
        },
      ],
      maps: [],
      specialItemTpls: [],
    };
    const tree: QuestTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "derank-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 2, questCount: 2, leafCount: 0, unresolvedLeafCount: 0 },
      traders: [
        { traderId: PRAPOR_ID, name: "Prapor", quests: [qRecovery] },
        { traderId: SKIER_ID, name: "Skier", quests: [qRisky] },
      ],
    };

    const index = buildQuestIndex(tree, meta);
    const traderStatusById = new Map<string, QuestStatusTraderInfoDto>([
      // Prapor LL3 at 0.36 -> 0.36 - 0.20 = 0.16 (< 0.20 LL2 & < 0.35 LL3 => drops to LL1!)
      [PRAPOR_ID, makeTraderStatus(PRAPOR_ID, 3, 0.36)],
      // Skier LL2 at 0.25 -> fail delta -0.15 => 0.10 (< 0.20 => drops to LL1!)
      [SKIER_ID, makeTraderStatus(SKIER_ID, 2, 0.25)],
    ]);

    const warnings = evaluateTraderDerankRisks(qRisky, index, traderStatusById, "both");
    expect(warnings).toHaveLength(2);

    const praporWarn = warnings.find((w) => w.source === "reward")!;
    expect(praporWarn.traderId).toBe(PRAPOR_ID);
    expect(praporWarn.currentLoyaltyLevel).toBe(3);
    expect(praporWarn.projectedLoyaltyLevel).toBe(1);
    expect(praporWarn.projectedStanding).toBe(0.16);
    expect(praporWarn.requiredMinStanding).toBe(0.35);
    expect(praporWarn.recoveryQuestIds).toEqual(["q-trust-regain"]);

    const skierWarn = warnings.find((w) => w.source === "fail")!;
    expect(skierWarn.traderId).toBe(SKIER_ID);
    expect(skierWarn.currentLoyaltyLevel).toBe(2);
    expect(skierWarn.projectedLoyaltyLevel).toBe(1);
    expect(skierWarn.projectedStanding).toBe(0.1);
  });

  it("computes XP milestone forecast with Ready/Active jumps, Flea Market Lv 15, and Trader LL crossings", () => {
    // Cumulative XP table for levels 1..17 (index i = level i+1 start XP)
    const pmcLevelCumulativeXp = [
      0, // Lv 1
      1000, // Lv 2
      3000, // Lv 3
      6000, // Lv 4
      10000, // Lv 5
      15000, // Lv 6
      21000, // Lv 7
      28000, // Lv 8
      36000, // Lv 9
      45000, // Lv 10
      55000, // Lv 11
      66000, // Lv 12
      78000, // Lv 13
      91000, // Lv 14
      105000, // Lv 15 (Flea Market)
      120000, // Lv 16
      136000, // Lv 17
    ];

    const qReady = makeQuest({
      questId: "q-ready-xp",
      traderId: PRAPOR_ID,
      rewards: [{ type: "Experience", label: "+15000 XP", amount: 15000 }],
    });
    const qActive = makeQuest({
      questId: "q-active-xp",
      traderId: THERAPIST_ID,
      rewards: [{ type: "Experience", label: "+20000 XP", amount: 20000 }],
    });

    const repeatables: RepeatableQuestDto[] = [
      {
        questId: "rep-xp",
        category: "Daily",
        traderId: PRAPOR_ID,
        traderName: "Prapor",
        title: "Daily XP",
        status: QuestStatus.Started,
        endTimeUnix: null,
        xpReward: 5000,
        rewards: [],
        objectives: [],
      },
    ];

    const meta: QuestBoardMetaDto = {
      modVersion: "4.1.0",
      indexVersion: "xp-1",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorQuestId: "collector",
      pmcLevelCumulativeXp,
      traders: [
        {
          traderId: PRAPOR_ID,
          name: "Prapor",
          slug: "prapor",
          order: 0,
          loyaltyThresholds: [
            { loyaltyLevel: 1, minLevel: 1, minSalesSum: 0, minStanding: 0 },
            { loyaltyLevel: 2, minLevel: 15, minSalesSum: 750000, minStanding: 0.2 },
          ],
        },
        {
          traderId: THERAPIST_ID,
          name: "Therapist",
          slug: "therapist",
          order: 1,
          loyaltyThresholds: [
            { loyaltyLevel: 1, minLevel: 1, minSalesSum: 0, minStanding: 0 },
            { loyaltyLevel: 2, minLevel: 13, minSalesSum: 400000, minStanding: 0.15 },
          ],
        },
      ],
      maps: [],
      specialItemTpls: [],
    };
    const tree: QuestTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "xp-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 2, questCount: 2, leafCount: 0, unresolvedLeafCount: 0 },
      traders: [
        { traderId: PRAPOR_ID, name: "Prapor", quests: [qReady] },
        { traderId: THERAPIST_ID, name: "Therapist", quests: [qActive] },
      ],
    };

    const index = buildQuestIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      {
        questId: "q-ready-xp",
        status: QuestStatus.AvailableForFinish,
        completedConditionIds: [],
        objectives: [],
      },
      {
        questId: "q-active-xp",
        status: QuestStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    // Player starts at 72,000 XP -> Level 12 (between 66,000 and 78,000)
    // +15,000 readyXp => 87,000 XP (Level 13, crosses Therapist LL2 @ 13)
    // +25,000 inProgressXp (20k quest + 5k repeatable) => 112,000 XP (Level 15, crosses Flea Market & Prapor LL2 @ 15)
    const forecast = buildXpMilestoneForecast({
      level: 12,
      experience: 72000,
      pmcLevelCumulativeXp,
      questIndex: index,
      statusMaps,
      repeatableQuests: repeatables,
    });

    expect(forecast.currentLevel).toBe(12);
    expect(forecast.currentLevelXpStart).toBe(66000);
    expect(forecast.nextLevelXp).toBe(78000);
    expect(forecast.xpToNextLevel).toBe(6000);
    expect(forecast.currentLevelProgress01).toBeCloseTo(0.5, 5);

    expect(forecast.readyXp).toBe(15000);
    expect(forecast.readyQuestCount).toBe(1);
    expect(forecast.projectedReadyXp).toBe(87000);
    expect(forecast.projectedReadyLevel).toBe(13);

    expect(forecast.inProgressXp).toBe(25000);
    expect(forecast.inProgressQuestCount).toBe(2);
    expect(forecast.projectedActiveXp).toBe(112000);
    expect(forecast.projectedActiveLevel).toBe(15);

    expect(forecast.milestones).toEqual([
      {
        id: `trader:${THERAPIST_ID}:ll2`,
        kind: "trader_loyalty",
        label: "Therapist LL2",
        level: 13,
        traderId: THERAPIST_ID,
        traderName: "Therapist",
        loyaltyLevel: 2,
        scope: "ready",
      },
      {
        id: "flea-market",
        kind: "flea_market",
        label: "Flea Market",
        level: 15,
        scope: "active",
      },
      {
        id: `trader:${PRAPOR_ID}:ll2`,
        kind: "trader_loyalty",
        label: "Prapor LL2",
        level: 15,
        traderId: PRAPOR_ID,
        traderName: "Prapor",
        loyaltyLevel: 2,
        scope: "active",
      },
    ]);
  });

  it("computes target path cost: remaining ancestors, maxMinLevel/levelDelta, critical-path time gate, and unmet trader requirements", () => {
    const qDone = makeQuest({
      questId: "q-done",
      traderId: PRAPOR_ID,
      minLevel: 2,
    });
    const qA = makeQuest({
      questId: "q-a",
      traderId: PRAPOR_ID,
      minLevel: 10,
      prerequisiteQuestIds: ["q-done"],
      acceptDelaySecondsMin: 1800,
    });
    const qB = makeQuest({
      questId: "q-b",
      traderId: PRAPOR_ID,
      minLevel: 18,
      prerequisiteQuestIds: ["q-a"],
      acceptDelaySecondsMin: 3600,
      unlockedBy: [
        {
          trigger: "OnComplete",
          sourceQuestId: "q-a",
          targetQuestId: "q-b",
          targetTraderId: PRAPOR_ID,
          targetStatuses: [4],
          availableAfterSeconds: 3600,
        },
      ],
      startRequirements: [
        { kind: "TraderLoyalty", traderId: PRAPOR_ID, compareMethod: ">=", value: 3 },
      ],
    });
    const qFastSide = makeQuest({
      questId: "q-fast",
      traderId: THERAPIST_ID,
      minLevel: 12,
      acceptDelaySecondsMin: 600,
    });
    const qTarget = makeQuest({
      questId: "q-target",
      traderId: THERAPIST_ID,
      minLevel: 25,
      prerequisiteQuestIds: ["q-b", "q-fast"],
      acceptDelaySecondsMin: 7200,
      unlockedBy: [
        {
          trigger: "OnComplete",
          sourceQuestId: "q-b",
          targetQuestId: "q-target",
          targetTraderId: THERAPIST_ID,
          targetStatuses: [4],
          availableAfterSeconds: 7200,
        },
        {
          trigger: "OnComplete",
          sourceQuestId: "q-fast",
          targetQuestId: "q-target",
          targetTraderId: THERAPIST_ID,
          targetStatuses: [4],
          availableAfterSeconds: 1200,
        },
      ],
      startRequirements: [
        { kind: "TraderStanding", traderId: THERAPIST_ID, compareMethod: ">=", value: 0.4 },
      ],
    });

    const meta: QuestBoardMetaDto = {
      modVersion: "4.1.0",
      indexVersion: "path-1",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorQuestId: "collector",
      traders: [
        { traderId: PRAPOR_ID, name: "Prapor", slug: "prapor", order: 0 },
        { traderId: THERAPIST_ID, name: "Therapist", slug: "therapist", order: 1 },
      ],
      maps: [],
      specialItemTpls: [],
    };
    const tree: QuestTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "path-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 2, questCount: 5, leafCount: 0, unresolvedLeafCount: 0 },
      traders: [
        { traderId: PRAPOR_ID, name: "Prapor", quests: [qDone, qA, qB] },
        { traderId: THERAPIST_ID, name: "Therapist", quests: [qFastSide, qTarget] },
      ],
    };

    const index = buildQuestIndex(tree, meta);
    const nowUnix = 1_700_000_000;
    const statusMaps = buildLiveStatusMaps([
      { questId: "q-done", status: QuestStatus.Success, completedConditionIds: [], objectives: [] },
      // Live AvailableAfter countdown of 1000s overrides q-a's static 1800s acceptDelaySecondsMin
      {
        questId: "q-a",
        status: QuestStatus.AvailableAfter,
        completedConditionIds: [],
        objectives: [],
        availableAfterUnlockUnix: nowUnix + 1000,
      },
    ]);
    const traderStatusById = new Map<string, QuestStatusTraderInfoDto>([
      [PRAPOR_ID, makeTraderStatus(PRAPOR_ID, 2, 0.25)],
      [THERAPIST_ID, makeTraderStatus(THERAPIST_ID, 2, 0.3)],
    ]);

    const breakdown = computeTargetPathCost(
      ["q-target"],
      index,
      statusMaps,
      traderStatusById,
      20,
      nowUnix
    );

    // q-done is completed, so remaining nodes are q-a, q-b, q-fast, q-target
    expect(breakdown.remainingQuestCount).toBe(4);
    expect(breakdown.remainingQuestIds.sort()).toEqual(["q-a", "q-b", "q-fast", "q-target"]);
    expect(breakdown.maxMinLevel).toBe(25);
    expect(breakdown.levelDelta).toBe(5);

    // Critical path: q-a (1000s live) -> q-b (+3600s = 4600s) -> q-target (+7200s = 11800s)
    // vs q-fast (600s) -> q-target (+1200s = 1800s)
    expect(breakdown.criticalPathTimeGateSeconds).toBe(11800);

    expect(breakdown.unmetTraderRequirements).toEqual([
      {
        traderId: PRAPOR_ID,
        traderName: "Prapor",
        kind: "loyalty",
        requiredValue: 3,
        currentValue: 2,
        compareMethod: ">=",
        questIds: ["q-b"],
      },
      {
        traderId: THERAPIST_ID,
        traderName: "Therapist",
        kind: "standing",
        requiredValue: 0.4,
        currentValue: 0.3,
        compareMethod: ">=",
        questIds: ["q-target"],
      },
    ]);
  });

  it("resolves all 6 milestone presets (kappa, lightkeeper, gunsmith, btr, labyrinth, pinned)", () => {
    const qKappaPrereq = makeQuest({ questId: "q-kp", traderId: PRAPOR_ID });
    const qCollector = makeQuest({
      questId: "collector",
      title: "Collector",
      traderId: PRAPOR_ID,
      prerequisiteQuestIds: ["q-kp"],
    });
    const qLkPrereq = makeQuest({ questId: "q-lk-pre", traderId: MECHANIC_ID });
    const qLightkeeper = makeQuest({
      questId: "q-lk-1",
      title: "Information Source",
      traderId: LIGHTKEEPER_TRADER_ID,
      prerequisiteQuestIds: ["q-lk-pre"],
    });
    const qGunsmith1 = makeQuest({
      questId: "q-gs-1",
      questName: "Gunsmith - Part 1",
      title: "Gunsmith - Part 1",
      traderId: MECHANIC_ID,
    });
    const qBtr = makeQuest({
      questId: "q-btr-1",
      title: "BTR Delivery",
      traderId: BTR_DRIVER_TRADER_ID,
      prerequisiteQuestIds: ["q-kp"],
    });
    const qLabyrinth = makeQuest({
      questId: "q-lab-1",
      title: "Maze Runner",
      traderId: THERAPIST_ID,
      objectives: [
        {
          objectiveId: "o-lab",
          conditionId: "c-lab",
          rootConditionId: "c-lab",
          questId: "q-lab-1",
          map: { id: "labyrinth", name: "The Labyrinth", source: "LocationId" },
          questType: "VisitPlace",
          targetQuestId: null,
          conditionText: "Enter The Labyrinth",
          requiredCount: 1,
          requiredItems: null,
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
      ],
    });

    const meta: QuestBoardMetaDto = {
      modVersion: "4.1.0",
      indexVersion: "preset-1",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorQuestId: "collector",
      traders: [
        { traderId: PRAPOR_ID, name: "Prapor", slug: "prapor", order: 0 },
        { traderId: THERAPIST_ID, name: "Therapist", slug: "therapist", order: 1 },
        { traderId: MECHANIC_ID, name: "Mechanic", slug: "mechanic", order: 2 },
        { traderId: LIGHTKEEPER_TRADER_ID, name: "Lightkeeper", slug: "lightkeeper", order: 3 },
        { traderId: BTR_DRIVER_TRADER_ID, name: "BTR Driver", slug: "btr-driver", order: 4 },
      ],
      maps: [],
      specialItemTpls: [],
    };
    const tree: QuestTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "preset-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 5, questCount: 7, leafCount: 1, unresolvedLeafCount: 0 },
      traders: [
        { traderId: PRAPOR_ID, name: "Prapor", quests: [qKappaPrereq, qCollector] },
        { traderId: THERAPIST_ID, name: "Therapist", quests: [qLabyrinth] },
        { traderId: MECHANIC_ID, name: "Mechanic", quests: [qLkPrereq, qGunsmith1] },
        { traderId: LIGHTKEEPER_TRADER_ID, name: "Lightkeeper", quests: [qLightkeeper] },
        { traderId: BTR_DRIVER_TRADER_ID, name: "BTR Driver", quests: [qBtr] },
      ],
    };

    const index = buildQuestIndex(tree, meta);

    const kappa = resolveMilestonePreset("kappa", index);
    expect(kappa.targetQuestIds).toEqual(["collector"]);
    expect(Array.from(kappa.chainQuestIds).sort()).toEqual(["collector", "q-kp"]);

    const lk = resolveMilestonePreset("lightkeeper", index);
    expect(lk.targetQuestIds).toEqual(["q-lk-1"]);
    expect(Array.from(lk.chainQuestIds).sort()).toEqual(["q-lk-1", "q-lk-pre"]);

    const gunsmith = resolveMilestonePreset("gunsmith", index);
    expect(gunsmith.targetQuestIds).toEqual(["q-gs-1"]);
    expect(Array.from(gunsmith.chainQuestIds)).toEqual(["q-gs-1"]);

    const btr = resolveMilestonePreset("btr", index);
    expect(btr.targetQuestIds).toEqual(["q-btr-1"]);
    expect(Array.from(btr.chainQuestIds).sort()).toEqual(["q-btr-1", "q-kp"]);

    const labyrinth = resolveMilestonePreset("labyrinth", index);
    expect(labyrinth.targetQuestIds).toEqual(["q-lab-1"]);
    expect(Array.from(labyrinth.chainQuestIds)).toEqual(["q-lab-1"]);

    const pinned = resolveMilestonePreset("pinned", index, {
      pinnedQuestIds: new Set(["q-btr-1", "non-existent-id"]),
    });
    expect(pinned.targetQuestIds).toEqual(["q-btr-1"]);
    expect(Array.from(pinned.chainQuestIds).sort()).toEqual(["q-btr-1", "q-kp"]);
  });

  it("builds unlock search entries and supports multi-token + TPL reverse-lookup search", () => {
    const q1 = makeQuest({
      questId: "q-punisher-5",
      title: "The Punisher - Part 5",
      traderId: PRAPOR_ID,
      rewards: [
        {
          type: "AssortmentUnlock",
          label: "7.62x39mm BP gzh (Prapor LL3)",
          amount: null,
          sourceItemTpl: "59e0d99486f7744a32234762",
        },
        {
          type: "Item",
          label: "Roubles",
          amount: 100000,
          sourceItemTpl: "5449016a4bdc2d6f028b456f", // Currency should be excluded
        },
      ],
    });
    const q2 = makeQuest({
      questId: "q-collector",
      title: "Collector",
      traderId: PRAPOR_ID,
      prerequisiteQuestIds: ["q-punisher-5"],
      rewards: [
        {
          type: "ProductionScheme",
          label: "LEDX Skin Transilluminator (Medstation Lv.3)",
          amount: null,
          sourceItemTpl: "5c0530ee86f774697952d952",
        },
      ],
    });

    const tree: QuestTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "unlock-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, questCount: 2, leafCount: 0, unresolvedLeafCount: 0 },
      traders: [{ traderId: PRAPOR_ID, name: "Prapor", quests: [q1, q2] }],
    };
    const meta: QuestBoardMetaDto = {
      modVersion: "4.1.0",
      indexVersion: "unlock-1",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorQuestId: "q-collector",
      traders: [{ traderId: PRAPOR_ID, name: "Prapor", slug: "prapor", order: 0 }],
      maps: [],
      specialItemTpls: [],
    };

    const index = buildQuestIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      {
        questId: "q-punisher-5",
        status: QuestStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const entries = buildUnlockSearchEntries(index, statusMaps);
    // Currency reward is excluded, leaving 2 unlock entries
    expect(entries).toHaveLength(2);
    expect(entries.every((e) => e.kappaRequired)).toBe(true);

    // Multi-token search across label + trader
    const multiTokenMatches = searchUnlockEntries(entries, "bp prapor");
    expect(multiTokenMatches).toHaveLength(1);
    expect(multiTokenMatches[0].questId).toBe("q-punisher-5");

    // Template ID reverse-lookup search
    const tplMatches = searchUnlockEntries(entries, "5c0530ee86f774697952d952");
    expect(tplMatches).toHaveLength(1);
    expect(tplMatches[0].questId).toBe("q-collector");
    expect(tplMatches[0].rewardType).toBe("ProductionScheme");
  });

  it("formats unlock countdowns cleanly across days, hours, minutes, seconds, and expired values", () => {
    const nowMs = 1_700_000_000_000;
    const nowUnix = 1_700_000_000;

    expect(formatUnlockCountdown(null, nowMs)).toBe("");
    expect(formatUnlockCountdown(nowUnix - 10, nowMs)).toBe("");
    expect(formatUnlockCountdown(nowUnix + 45, nowMs)).toBe("45s");
    expect(formatUnlockCountdown(nowUnix + 5 * 60 + 12, nowMs)).toBe("5m 12s");
    expect(formatUnlockCountdown(nowUnix + 5 * 60, nowMs)).toBe("5m");
    expect(formatUnlockCountdown(nowUnix + 3 * 3600 + 20 * 60, nowMs)).toBe("3h 20m");
    expect(formatUnlockCountdown(nowUnix + 3 * 3600, nowMs)).toBe("3h");
    expect(formatUnlockCountdown(nowUnix + 2 * 86400 + 4 * 3600, nowMs)).toBe("2d 4h");
    expect(formatUnlockCountdown(nowUnix + 2 * 86400, nowMs)).toBe("2d");
  });
});
