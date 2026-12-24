import { describe, expect, it } from "vitest";
import {
  buildChoiceForkMap,
  buildUnlockSearchEntries,
  buildXpMilestoneForecast,
  collectTaskDerankRisks,
  computeKappaReadiness,
  computeKappaRemainingTaskIds,
  computeTargetPathCost,
  evaluateTraderDerankRisks,
  formatUnlockCountdown,
  getChoiceComparisonForTask,
  getDirectedTaskConsequences,
  resolveMilestonePreset,
  searchUnlockEntries,
} from "../domain/progressionIntel";
import {
  EXPIRING_SOON_THRESHOLD_SECONDS,
  evaluateRepeatableTasksTriage,
} from "../domain/repeatableTriage";
import {
  BTR_DRIVER_TRADER_ID,
  buildLiveStatusMaps,
  buildTaskIndex,
  LIGHTKEEPER_TRADER_ID,
} from "../domain/taskIndex";
import type {
  RaidBoardMetaDto,
  RepeatableTaskDto,
  RequiredItemInventoryStackDto,
  TaskBranchDto,
  TaskStatusTraderInfoDto,
  TaskTreeIndexResponseDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import { computeNextLoyaltyGap, formatTraderSalesCompact } from "../views/dashboard/dashboardUtils";
import {
  makeAchievementEntry,
  makeAchievementsSnapshot,
  makeHandoverObjective,
  makeObjective,
  makeRepeatableTask,
  makeTask as makeSharedTask,
  makeTraderStatus as makeSharedTraderStatus,
  makeTestIndex,
  makeTrader,
  TEST_TRADER_IDS,
} from "./helpers/fixtures";

const PRAPOR_ID = "54cb50c76803fa8b248b4571";
const THERAPIST_ID = "54cb57776803fa99248b456e";
const SKIER_ID = "58330581ace78e27b8b10cee";
const MECHANIC_ID = "5a7c2eca46aef81a7ca2145d";

function makeTask(
  partial: Partial<TaskBranchDto> & Pick<TaskBranchDto, "taskId" | "traderId">
): TaskBranchDto {
  return {
    taskName: partial.taskName ?? partial.title ?? partial.taskId,
    title: partial.title ?? partial.taskId,
    minLevel: 1,
    requiredSide: "Pmc",
    prerequisiteTaskIds: [],
    startRequirements: [],
    rewards: [],
    startingItems: [],
    failRewards: [],
    completionState: "Unknown",
    acceptDelaySecondsMin: null,
    acceptDelaySecondsMax: null,
    leadsTo: [],
    unlockedBy: [],
    linkedOtherTraderTasks: [],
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
): TaskStatusTraderInfoDto {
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
  it("builds 3-way TaskConsequence choice forks and resolves getChoiceComparisonForTask", () => {
    const qSkier = makeTask({
      taskId: "q-chem4",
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
          sourceTaskId: "q-chem4",
          targetTaskId: "q-skier-followup",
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
          targetTaskId: "q-out-of-curiosity",
          targetStatuses: [4],
        },
        {
          rootConditionId: "fr-skier-2",
          rootConditionType: "Quest",
          category: "QuestConsequence",
          triggerKind: "QuestStatus",
          effectKind: "FailQuest",
          effectScope: "Quest",
          targetTaskId: "q-big-customer",
          targetStatuses: [4],
        },
      ],
    });

    const qTherapist = makeTask({
      taskId: "q-out-of-curiosity",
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
          targetTaskId: "q-chem4",
          targetStatuses: [4],
        },
        {
          rootConditionId: "fr-th-2",
          rootConditionType: "Quest",
          category: "QuestConsequence",
          triggerKind: "QuestStatus",
          effectKind: "FailQuest",
          effectScope: "Quest",
          targetTaskId: "q-big-customer",
          targetStatuses: [4],
        },
      ],
    });

    const qPrapor = makeTask({
      taskId: "q-big-customer",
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
          targetTaskId: "q-chem4",
          targetStatuses: [4],
        },
      ],
    });

    const qFollowup = makeTask({
      taskId: "q-skier-followup",
      title: "Skier Follow-Up",
      traderId: SKIER_ID,
      prerequisiteTaskIds: ["q-chem4"],
    });

    const meta: RaidBoardMetaDto = {
      modVersion: "4.1.0",
      indexVersion: "fork-1",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorTaskId: "collector",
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
    const tree: TaskTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "fork-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 3, taskCount: 4, leafCount: 0, unresolvedLeafCount: 0 },
      traders: [
        { traderId: PRAPOR_ID, name: "Prapor", tasks: [qPrapor] },
        { traderId: THERAPIST_ID, name: "Therapist", tasks: [qTherapist] },
        { traderId: SKIER_ID, name: "Skier", tasks: [qSkier, qFollowup] },
      ],
    };

    const index = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-chem4",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-out-of-curiosity",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-big-customer",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const traderStatusById = new Map<string, TaskStatusTraderInfoDto>([
      [PRAPOR_ID, makeTraderStatus(PRAPOR_ID, 2, 0.25)],
      [THERAPIST_ID, makeTraderStatus(THERAPIST_ID, 2, 0.3)],
      [SKIER_ID, makeTraderStatus(SKIER_ID, 2, 0.25)],
    ]);

    const forkMap = buildChoiceForkMap(index, statusMaps, traderStatusById);
    expect(forkMap.size).toBe(3);

    const cmpFromMap = getChoiceComparisonForTask("q-out-of-curiosity", forkMap);
    const cmpFromIndex = getChoiceComparisonForTask("q-chem4", index, statusMaps, traderStatusById);
    expect(cmpFromMap).not.toBeNull();
    expect(cmpFromIndex).not.toBeNull();
    expect(cmpFromMap!.forkId).toBe(cmpFromIndex!.forkId);
    expect(cmpFromMap!.options).toHaveLength(3);

    const skierOpt = cmpFromMap!.options.find((o) => o.taskId === "q-chem4")!;
    expect(skierOpt.unlocksTaskIds).toEqual(["q-skier-followup"]);
    expect(skierOpt.standingDeltas).toEqual(
      expect.arrayContaining([
        { traderId: SKIER_ID, traderName: "Skier", delta: 0.1 },
        { traderId: PRAPOR_ID, traderName: "Prapor", delta: -0.25 },
      ])
    );
    expect(skierOpt.derankRisks).toHaveLength(1);
    expect(skierOpt.derankRisks[0].traderId).toBe(PRAPOR_ID);
    expect(skierOpt.derankRisks[0].projectedLoyaltyLevel).toBe(1);

    expect(getChoiceComparisonForTask("q-skier-followup", forkMap)).toBeNull();
  });

  it("evaluates trader derank risks when standing + standingDelta < minStanding and links recovery tasks", () => {
    const qRisky = makeTask({
      taskId: "q-risky",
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

    const qRecovery = makeTask({
      taskId: "q-trust-regain",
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

    const meta: RaidBoardMetaDto = {
      modVersion: "4.1.0",
      indexVersion: "derank-1",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorTaskId: "collector",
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
    const tree: TaskTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "derank-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 2, taskCount: 2, leafCount: 0, unresolvedLeafCount: 0 },
      traders: [
        { traderId: PRAPOR_ID, name: "Prapor", tasks: [qRecovery] },
        { traderId: SKIER_ID, name: "Skier", tasks: [qRisky] },
      ],
    };

    const index = buildTaskIndex(tree, meta);
    const traderStatusById = new Map<string, TaskStatusTraderInfoDto>([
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
    expect(praporWarn.recoveryTaskIds).toEqual(["q-trust-regain"]);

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

    const qReady = makeTask({
      taskId: "q-ready-xp",
      traderId: PRAPOR_ID,
      rewards: [{ type: "Experience", label: "+15000 XP", amount: 15000 }],
    });
    const qActive = makeTask({
      taskId: "q-active-xp",
      traderId: THERAPIST_ID,
      rewards: [{ type: "Experience", label: "+20000 XP", amount: 20000 }],
    });

    const repeatables: RepeatableTaskDto[] = [
      {
        taskId: "rep-xp",
        category: "Daily",
        traderId: PRAPOR_ID,
        traderName: "Prapor",
        title: "Daily XP",
        status: TaskStatus.Started,
        endTimeUnix: null,
        xpReward: 5000,
        rewards: [],
        objectives: [],
      },
    ];

    const meta: RaidBoardMetaDto = {
      modVersion: "4.1.0",
      indexVersion: "xp-1",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorTaskId: "collector",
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
    const tree: TaskTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "xp-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 2, taskCount: 2, leafCount: 0, unresolvedLeafCount: 0 },
      traders: [
        { traderId: PRAPOR_ID, name: "Prapor", tasks: [qReady] },
        { traderId: THERAPIST_ID, name: "Therapist", tasks: [qActive] },
      ],
    };

    const index = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-ready-xp",
        status: TaskStatus.AvailableForFinish,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-active-xp",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    // Player starts at 72,000 XP -> Level 12 (between 66,000 and 78,000)
    // +15,000 readyXp => 87,000 XP (Level 13, crosses Therapist LL2 @ 13)
    // +25,000 inProgressXp (20k task + 5k repeatable) => 112,000 XP (Level 15, crosses Flea Market & Prapor LL2 @ 15)
    const forecast = buildXpMilestoneForecast({
      level: 12,
      experience: 72000,
      pmcLevelCumulativeXp,
      taskIndex: index,
      statusMaps,
      repeatableTasks: repeatables,
    });

    expect(forecast.currentLevel).toBe(12);
    expect(forecast.currentLevelXpStart).toBe(66000);
    expect(forecast.nextLevelXp).toBe(78000);
    expect(forecast.xpToNextLevel).toBe(6000);
    expect(forecast.currentLevelProgress01).toBeCloseTo(0.5, 5);

    expect(forecast.readyXp).toBe(15000);
    expect(forecast.readyTaskCount).toBe(1);
    expect(forecast.projectedReadyXp).toBe(87000);
    expect(forecast.projectedReadyLevel).toBe(13);

    expect(forecast.inProgressXp).toBe(25000);
    expect(forecast.inProgressTaskCount).toBe(2);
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
        levelMet: true,
        standingMet: true,
        salesMet: true,
        isUnlocked: true,
      },
      {
        id: "flea-market",
        kind: "flea_market",
        label: "Flea Market",
        level: 15,
        scope: "active",
        levelMet: true,
        standingMet: true,
        salesMet: true,
        isUnlocked: true,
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
        levelMet: true,
        standingMet: true,
        salesMet: true,
        isUnlocked: true,
      },
    ]);
  });

  it("computes target path cost: remaining ancestors, maxMinLevel/levelDelta, critical-path time gate, and unmet trader requirements", () => {
    const qDone = makeTask({
      taskId: "q-done",
      traderId: PRAPOR_ID,
      minLevel: 2,
    });
    const qA = makeTask({
      taskId: "q-a",
      traderId: PRAPOR_ID,
      minLevel: 10,
      prerequisiteTaskIds: ["q-done"],
      acceptDelaySecondsMin: 1800,
    });
    const qB = makeTask({
      taskId: "q-b",
      traderId: PRAPOR_ID,
      minLevel: 18,
      prerequisiteTaskIds: ["q-a"],
      acceptDelaySecondsMin: 3600,
      unlockedBy: [
        {
          trigger: "OnComplete",
          sourceTaskId: "q-a",
          targetTaskId: "q-b",
          targetTraderId: PRAPOR_ID,
          targetStatuses: [4],
          availableAfterSeconds: 3600,
        },
      ],
      startRequirements: [
        { kind: "TraderLoyalty", traderId: PRAPOR_ID, compareMethod: ">=", value: 3 },
      ],
    });
    const qFastSide = makeTask({
      taskId: "q-fast",
      traderId: THERAPIST_ID,
      minLevel: 12,
      acceptDelaySecondsMin: 600,
    });
    const qTarget = makeTask({
      taskId: "q-target",
      traderId: THERAPIST_ID,
      minLevel: 25,
      prerequisiteTaskIds: ["q-b", "q-fast"],
      acceptDelaySecondsMin: 7200,
      unlockedBy: [
        {
          trigger: "OnComplete",
          sourceTaskId: "q-b",
          targetTaskId: "q-target",
          targetTraderId: THERAPIST_ID,
          targetStatuses: [4],
          availableAfterSeconds: 7200,
        },
        {
          trigger: "OnComplete",
          sourceTaskId: "q-fast",
          targetTaskId: "q-target",
          targetTraderId: THERAPIST_ID,
          targetStatuses: [4],
          availableAfterSeconds: 1200,
        },
      ],
      startRequirements: [
        { kind: "TraderStanding", traderId: THERAPIST_ID, compareMethod: ">=", value: 0.4 },
      ],
    });

    const meta: RaidBoardMetaDto = {
      modVersion: "4.1.0",
      indexVersion: "path-1",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorTaskId: "collector",
      traders: [
        { traderId: PRAPOR_ID, name: "Prapor", slug: "prapor", order: 0 },
        { traderId: THERAPIST_ID, name: "Therapist", slug: "therapist", order: 1 },
      ],
      maps: [],
      specialItemTpls: [],
    };
    const tree: TaskTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "path-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 2, taskCount: 5, leafCount: 0, unresolvedLeafCount: 0 },
      traders: [
        { traderId: PRAPOR_ID, name: "Prapor", tasks: [qDone, qA, qB] },
        { traderId: THERAPIST_ID, name: "Therapist", tasks: [qFastSide, qTarget] },
      ],
    };

    const index = buildTaskIndex(tree, meta);
    const nowUnix = 1_700_000_000;
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-done", status: TaskStatus.Success, completedConditionIds: [], objectives: [] },
      // Live AvailableAfter countdown of 1000s overrides q-a's static 1800s acceptDelaySecondsMin
      {
        taskId: "q-a",
        status: TaskStatus.AvailableAfter,
        completedConditionIds: [],
        objectives: [],
        availableAfterUnlockUnix: nowUnix + 1000,
      },
    ]);
    const traderStatusById = new Map<string, TaskStatusTraderInfoDto>([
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
    expect(breakdown.remainingTaskCount).toBe(4);
    expect(breakdown.remainingTaskIds.sort()).toEqual(["q-a", "q-b", "q-fast", "q-target"]);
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
        taskIds: ["q-b"],
      },
      {
        traderId: THERAPIST_ID,
        traderName: "Therapist",
        kind: "standing",
        requiredValue: 0.4,
        currentValue: 0.3,
        compareMethod: ">=",
        taskIds: ["q-target"],
      },
    ]);
  });

  it("resolves all 6 milestone presets (kappa, lightkeeper, gunsmith, btr, labyrinth, pinned)", () => {
    const qKappaPrereq = makeTask({ taskId: "q-kp", traderId: PRAPOR_ID });
    const qCollector = makeTask({
      taskId: "collector",
      title: "Collector",
      traderId: PRAPOR_ID,
      prerequisiteTaskIds: ["q-kp"],
    });
    const qLkPrereq = makeTask({ taskId: "q-lk-pre", traderId: MECHANIC_ID });
    const qLightkeeper = makeTask({
      taskId: "q-lk-1",
      title: "Information Source",
      traderId: LIGHTKEEPER_TRADER_ID,
      prerequisiteTaskIds: ["q-lk-pre"],
    });
    const qGunsmith1 = makeTask({
      taskId: "q-gs-1",
      taskName: "Gunsmith - Part 1",
      title: "Gunsmith - Part 1",
      traderId: MECHANIC_ID,
    });
    const qBtr = makeTask({
      taskId: "q-btr-1",
      title: "BTR Delivery",
      traderId: BTR_DRIVER_TRADER_ID,
      prerequisiteTaskIds: ["q-kp"],
    });
    const qLabyrinth = makeTask({
      taskId: "q-lab-1",
      title: "Maze Runner",
      traderId: THERAPIST_ID,
      objectives: [
        {
          objectiveId: "o-lab",
          conditionId: "c-lab",
          rootConditionId: "c-lab",
          taskId: "q-lab-1",
          map: { id: "labyrinth", name: "The Labyrinth", source: "LocationId" },
          taskType: "VisitPlace",
          targetTaskId: null,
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

    const meta: RaidBoardMetaDto = {
      modVersion: "4.1.0",
      indexVersion: "preset-1",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorTaskId: "collector",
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
    const tree: TaskTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "preset-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 5, taskCount: 7, leafCount: 1, unresolvedLeafCount: 0 },
      traders: [
        { traderId: PRAPOR_ID, name: "Prapor", tasks: [qKappaPrereq, qCollector] },
        { traderId: THERAPIST_ID, name: "Therapist", tasks: [qLabyrinth] },
        { traderId: MECHANIC_ID, name: "Mechanic", tasks: [qLkPrereq, qGunsmith1] },
        { traderId: LIGHTKEEPER_TRADER_ID, name: "Lightkeeper", tasks: [qLightkeeper] },
        { traderId: BTR_DRIVER_TRADER_ID, name: "BTR Driver", tasks: [qBtr] },
      ],
    };

    const index = buildTaskIndex(tree, meta);

    const kappa = resolveMilestonePreset("kappa", index);
    expect(kappa.targetTaskIds).toEqual(["collector"]);
    expect(Array.from(kappa.chainTaskIds).sort()).toEqual(["collector", "q-kp"]);

    const lk = resolveMilestonePreset("lightkeeper", index);
    expect(lk.targetTaskIds).toEqual(["q-lk-1"]);
    expect(Array.from(lk.chainTaskIds).sort()).toEqual(["q-lk-1", "q-lk-pre"]);

    const gunsmith = resolveMilestonePreset("gunsmith", index);
    expect(gunsmith.targetTaskIds).toEqual(["q-gs-1"]);
    expect(Array.from(gunsmith.chainTaskIds)).toEqual(["q-gs-1"]);

    const btr = resolveMilestonePreset("btr", index);
    expect(btr.targetTaskIds).toEqual(["q-btr-1"]);
    expect(Array.from(btr.chainTaskIds).sort()).toEqual(["q-btr-1", "q-kp"]);

    const labyrinth = resolveMilestonePreset("labyrinth", index);
    expect(labyrinth.targetTaskIds).toEqual(["q-lab-1"]);
    expect(Array.from(labyrinth.chainTaskIds)).toEqual(["q-lab-1"]);

    const pinned = resolveMilestonePreset("pinned", index, {
      pinnedTaskIds: new Set(["q-btr-1", "non-existent-id"]),
    });
    expect(pinned.targetTaskIds).toEqual(["q-btr-1"]);
    expect(Array.from(pinned.chainTaskIds).sort()).toEqual(["q-btr-1", "q-kp"]);
  });

  it("builds unlock search entries and supports multi-token + TPL reverse-lookup search", () => {
    const q1 = makeTask({
      taskId: "q-punisher-5",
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
    const q2 = makeTask({
      taskId: "q-collector",
      title: "Collector",
      traderId: PRAPOR_ID,
      prerequisiteTaskIds: ["q-punisher-5"],
      rewards: [
        {
          type: "ProductionScheme",
          label: "LEDX Skin Transilluminator (Medstation Lv.3)",
          amount: null,
          sourceItemTpl: "5c0530ee86f774697952d952",
        },
      ],
    });

    const tree: TaskTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "unlock-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, taskCount: 2, leafCount: 0, unresolvedLeafCount: 0 },
      traders: [{ traderId: PRAPOR_ID, name: "Prapor", tasks: [q1, q2] }],
    };
    const meta: RaidBoardMetaDto = {
      modVersion: "4.1.0",
      indexVersion: "unlock-1",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorTaskId: "q-collector",
      traders: [{ traderId: PRAPOR_ID, name: "Prapor", slug: "prapor", order: 0 }],
      maps: [],
      specialItemTpls: [],
    };

    const index = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-punisher-5",
        status: TaskStatus.Started,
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
    expect(multiTokenMatches[0].taskId).toBe("q-punisher-5");

    // Template ID reverse-lookup search
    const tplMatches = searchUnlockEntries(entries, "5c0530ee86f774697952d952");
    expect(tplMatches).toHaveLength(1);
    expect(tplMatches[0].taskId).toBe("q-collector");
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

  it("computes unified EFT 1.0 Collector readiness vs classic ancestor chain readiness", () => {
    const collectorId = "5c51aac186f77432ea65c552";
    const prereqTasks = [
      makeSharedTask({
        taskId: "q-kp-1",
        title: "Crisis",
        traderId: TEST_TRADER_IDS.THERAPIST,
        minLevel: 48,
      }),
      makeSharedTask({
        taskId: "q-kp-2",
        title: "Psycho Sniper",
        traderId: TEST_TRADER_IDS.MECHANIC,
        minLevel: 35,
      }),
      makeSharedTask({
        taskId: "q-kp-3",
        title: "The Guide",
        traderId: TEST_TRADER_IDS.PEACEKEEPER,
        minLevel: 40,
      }),
      makeSharedTask({
        taskId: "q-kp-4",
        title: "Intimidator",
        traderId: TEST_TRADER_IDS.PRAPOR,
        minLevel: 45,
      }),
    ];
    const collector = makeSharedTask({
      taskId: collectorId,
      title: "Collector",
      traderId: TEST_TRADER_IDS.FENCE,
      minLevel: 40,
      prerequisiteTaskIds: prereqTasks.map((t) => t.taskId),
      startRequirements: [
        { kind: "Level", compareMethod: ">=", value: 40 },
        { kind: "TraderLoyalty", traderId: TEST_TRADER_IDS.PRAPOR, compareMethod: ">=", value: 4 },
        {
          kind: "TraderLoyalty",
          traderId: TEST_TRADER_IDS.THERAPIST,
          compareMethod: ">=",
          value: 4,
        },
        { kind: "TraderLoyalty", traderId: TEST_TRADER_IDS.SKIER, compareMethod: ">=", value: 4 },
        {
          kind: "TraderLoyalty",
          traderId: TEST_TRADER_IDS.PEACEKEEPER,
          compareMethod: ">=",
          value: 4,
        },
        {
          kind: "TraderLoyalty",
          traderId: TEST_TRADER_IDS.MECHANIC,
          compareMethod: ">=",
          value: 4,
        },
        { kind: "TraderLoyalty", traderId: TEST_TRADER_IDS.RAGMAN, compareMethod: ">=", value: 4 },
        { kind: "TraderLoyalty", traderId: TEST_TRADER_IDS.JAEGER, compareMethod: ">=", value: 4 },
        {
          kind: "TraderStanding",
          traderId: TEST_TRADER_IDS.FENCE,
          compareMethod: ">=",
          value: 3.0,
        },
      ],
      objectives: [
        makeHandoverObjective(collectorId, 0, ["tpl-firesteel"], ["Old firesteel"], 1, true),
        makeHandoverObjective(collectorId, 1, ["tpl-axe"], ["Antique axe"], 1, true),
        makeHandoverObjective(collectorId, 2, ["tpl-rooster"], ["Golden rooster"], 1, true),
      ],
    });

    const { built } = makeTestIndex([...prereqTasks, collector], {
      meta: { collectorTaskId: collectorId },
    });
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-kp-1", status: TaskStatus.Success, completedConditionIds: [], objectives: [] },
      { taskId: "q-kp-2", status: TaskStatus.Success, completedConditionIds: [], objectives: [] },
      { taskId: "q-kp-3", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      { taskId: "q-kp-4", status: TaskStatus.Locked, completedConditionIds: [], objectives: [] },
      {
        taskId: collectorId,
        status: TaskStatus.Locked,
        completedConditionIds: [`cond-${collectorId}-0`],
        objectives: [
          {
            objectiveId: `obj-${collectorId}-0`,
            conditionId: `cond-${collectorId}-0`,
            state: ObjectiveProgressState.Complete,
            progress: { current: 1, required: 1, percent: 100 },
            quantity: { current: 1, required: 1 },
          },
        ],
      },
    ]);
    const traderStatusById = new Map<string, TaskStatusTraderInfoDto>([
      [
        TEST_TRADER_IDS.PRAPOR,
        makeSharedTraderStatus(TEST_TRADER_IDS.PRAPOR, { loyaltyLevel: 4, standing: 0.8 }),
      ],
      [
        TEST_TRADER_IDS.THERAPIST,
        makeSharedTraderStatus(TEST_TRADER_IDS.THERAPIST, { loyaltyLevel: 4, standing: 0.9 }),
      ],
      [
        TEST_TRADER_IDS.SKIER,
        makeSharedTraderStatus(TEST_TRADER_IDS.SKIER, { loyaltyLevel: 4, standing: 0.75 }),
      ],
      [
        TEST_TRADER_IDS.PEACEKEEPER,
        makeSharedTraderStatus(TEST_TRADER_IDS.PEACEKEEPER, { loyaltyLevel: 3, standing: 0.5 }),
      ],
      [
        TEST_TRADER_IDS.MECHANIC,
        makeSharedTraderStatus(TEST_TRADER_IDS.MECHANIC, { loyaltyLevel: 3, standing: 0.4 }),
      ],
      [
        TEST_TRADER_IDS.RAGMAN,
        makeSharedTraderStatus(TEST_TRADER_IDS.RAGMAN, { loyaltyLevel: 2, standing: 0.3 }),
      ],
      [
        TEST_TRADER_IDS.JAEGER,
        makeSharedTraderStatus(TEST_TRADER_IDS.JAEGER, { loyaltyLevel: 2, standing: 0.25 }),
      ],
      [
        TEST_TRADER_IDS.FENCE,
        makeSharedTraderStatus(TEST_TRADER_IDS.FENCE, { loyaltyLevel: 1, standing: 1.85 }),
      ],
    ]);
    const stacks: RequiredItemInventoryStackDto[] = [
      { templateId: "tpl-axe", count: 1, foundInRaid: true },
      { templateId: "tpl-rooster", count: 1, foundInRaid: false },
    ];

    const modern = computeKappaReadiness(built, statusMaps, traderStatusById, 32, stacks);
    expect(modern).toMatchObject({
      isModernCollector: true,
      levelRequired: 40,
      levelMet: false,
      totalTaskCount: 5,
      completedTaskCount: 2,
      totalCriteria: 14,
      totalCriteriaMet: 5,
      progressPercent: Math.round((5 / 14) * 100),
      collectorItems: { total: 3, completed: 1, ownedFir: 1, readyOrCompleted: 2 },
    });
    expect(modern.traderRequirements.filter((r) => r.isMet)).toHaveLength(3);
    expect(
      modern.traderRequirements.find((r) => r.traderId === TEST_TRADER_IDS.FENCE)
    ).toMatchObject({
      kind: "standing",
      requiredValue: 3.0,
      currentValue: 1.85,
      isMet: false,
    });

    // Classic Collector without loyalty/standing startRequirements
    const classicIndex = makeTestIndex([
      makeSharedTask({ taskId: "q-classic-1", traderId: TEST_TRADER_IDS.PRAPOR }),
      makeSharedTask({
        taskId: collectorId,
        title: "Collector",
        traderId: TEST_TRADER_IDS.FENCE,
        prerequisiteTaskIds: ["q-classic-1"],
      }),
    ]).built;
    const classicStatus = buildLiveStatusMaps([
      {
        taskId: "q-classic-1",
        status: TaskStatus.Success,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    expect(computeKappaReadiness(classicIndex, classicStatus, traderStatusById, 20)).toMatchObject({
      isModernCollector: false,
      totalTaskCount: 2,
      completedTaskCount: 1,
      progressPercent: 50,
    });
  });

  it("excludes satisfied OnFail/OnAccept ancestors from computeKappaRemainingTaskIds and tracks directed consequences, TraderStandingReset, settled rival guards, and status-aware path cost", () => {
    const qFailedAncestor = makeSharedTask({ taskId: "q-failed-anc", title: "Supply Plans" });
    const qStartedAncestor = makeSharedTask({ taskId: "q-started-anc", title: "Accept Ancestor" });
    const qUnmetAncestor = makeSharedTask({ taskId: "q-unmet-anc", title: "Open Ancestor" });
    const qKappaGate = makeSharedTask({
      taskId: "q-kappa-gate",
      title: "Kappa Gate",
      prerequisiteTaskIds: ["q-failed-anc", "q-started-anc", "q-unmet-anc"],
      unlockedBy: [
        {
          sourceTaskId: "q-failed-anc",
          targetTaskId: "q-kappa-gate",
          targetTraderId: SKIER_ID,
          trigger: "OnFail",
          targetStatuses: [TaskStatus.Fail],
        },
        {
          sourceTaskId: "q-started-anc",
          targetTaskId: "q-kappa-gate",
          targetTraderId: SKIER_ID,
          trigger: "OnAccept",
          targetStatuses: [TaskStatus.Started],
        },
        {
          sourceTaskId: "q-unmet-anc",
          targetTaskId: "q-kappa-gate",
          targetTraderId: SKIER_ID,
          trigger: "OnComplete",
          targetStatuses: [TaskStatus.Success],
        },
      ],
    });
    const qCollector = makeSharedTask({
      taskId: "collector-1",
      title: "Collector",
      prerequisiteTaskIds: ["q-kappa-gate"],
    });
    const qRecovery = makeSharedTask({
      taskId: "q-recovery",
      title: "Compensation Task",
      acceptDelaySecondsMin: 7200,
      prerequisiteTaskIds: ["q-failed-anc"],
      unlockedBy: [
        {
          trigger: "OnFail",
          sourceTaskId: "q-failed-anc",
          targetTaskId: "q-recovery",
          targetTraderId: SKIER_ID,
          targetStatuses: [TaskStatus.Fail],
        },
      ],
    });

    // Directed chain C -> B -> A + TraderStandingReset + active vs settled rival choice fork
    const qDirA = makeSharedTask({
      taskId: "q-dir-a",
      failRules: [
        {
          rootConditionId: "fr-ba",
          rootConditionType: "Quest",
          category: "QuestConsequence",
          triggerKind: "QuestStatus",
          effectKind: "FailQuest",
          effectScope: "Quest",
          targetTaskId: "q-dir-b",
          targetStatuses: [4],
        },
      ],
    });
    const qDirB = makeSharedTask({
      taskId: "q-dir-b",
      traderId: THERAPIST_ID,
      rewards: [
        {
          type: "TraderStandingReset",
          label: "Prapor reset",
          amount: null,
          targetTraderId: PRAPOR_ID,
          standingValue: 0,
        },
      ],
      failRules: [
        {
          rootConditionId: "fr-cb",
          rootConditionType: "Quest",
          category: "QuestConsequence",
          triggerKind: "QuestStatus",
          effectKind: "FailQuest",
          effectScope: "Quest",
          targetTaskId: "q-dir-c",
          targetStatuses: [4],
        },
      ],
    });
    const qDirC = makeSharedTask({ taskId: "q-dir-c", traderId: SKIER_ID });

    const qChoicePrapor = makeSharedTask({
      taskId: "q-fork-prapor",
      traderId: PRAPOR_ID,
      failRules: [
        {
          rootConditionId: "fr-p",
          rootConditionType: "Quest",
          category: "TaskConsequence",
          triggerKind: "Complete",
          effectKind: "Fail",
          effectScope: "Task",
          targetTaskId: "q-fork-therapist",
          targetStatuses: [TaskStatus.Success],
        },
      ],
    });
    const qChoiceTherapist = makeSharedTask({
      taskId: "q-fork-therapist",
      traderId: THERAPIST_ID,
      failRewards: [
        {
          type: "TraderStanding",
          label: "Therapist -0.25",
          amount: null,
          targetTraderId: THERAPIST_ID,
          standingDelta: -0.25,
        },
      ],
      failRules: [
        {
          rootConditionId: "fr-t",
          rootConditionType: "Quest",
          category: "TaskConsequence",
          triggerKind: "Complete",
          effectKind: "Fail",
          effectScope: "Task",
          targetTaskId: "q-fork-prapor",
          targetStatuses: [TaskStatus.Success],
        },
      ],
    });

    const { built } = makeTestIndex(
      [
        qFailedAncestor,
        qStartedAncestor,
        qUnmetAncestor,
        qKappaGate,
        qCollector,
        qRecovery,
        qDirA,
        qDirB,
        qDirC,
        qChoicePrapor,
        qChoiceTherapist,
      ],
      {
        meta: {
          collectorTaskId: "collector-1",
          traders: [
            makeTrader({
              traderId: PRAPOR_ID,
              name: "Prapor",
              loyaltyThresholds: [
                { loyaltyLevel: 1, minLevel: 1, minStanding: 0, minSalesSum: 0 },
                { loyaltyLevel: 2, minLevel: 15, minStanding: 0.2, minSalesSum: 0 },
              ],
            }),
            makeTrader({
              traderId: THERAPIST_ID,
              name: "Therapist",
              loyaltyThresholds: [
                { loyaltyLevel: 1, minLevel: 1, minStanding: 0, minSalesSum: 0 },
                { loyaltyLevel: 2, minLevel: 13, minStanding: 0.15, minSalesSum: 400_000 },
              ],
            }),
          ],
        },
      }
    );

    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-failed-anc",
        status: TaskStatus.Fail,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-started-anc",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-unmet-anc",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-kappa-gate",
        status: TaskStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-recovery",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-fork-prapor",
        status: TaskStatus.AvailableForFinish,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-fork-therapist",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const traderStatusById = new Map<string, TaskStatusTraderInfoDto>([
      [PRAPOR_ID, makeSharedTraderStatus(PRAPOR_ID, { loyaltyLevel: 2, standing: 0.25 })],
      [
        THERAPIST_ID,
        makeSharedTraderStatus(THERAPIST_ID, { loyaltyLevel: 2, standing: 0.2, salesSum: 500_000 }),
      ],
    ]);

    const remaining = computeKappaRemainingTaskIds(built, statusMaps);
    expect(remaining.has("collector-1")).toBe(true);
    expect(remaining.has("q-kappa-gate")).toBe(true);
    expect(remaining.has("q-unmet-anc")).toBe(true);
    expect(remaining.has("q-failed-anc")).toBe(false);
    expect(remaining.has("q-started-anc")).toBe(false);

    expect(getDirectedTaskConsequences("q-dir-b", built).fails.map((c) => c.taskId)).toEqual([
      "q-dir-a",
    ]);
    expect(getDirectedTaskConsequences("q-dir-b", built).failsWhen.map((c) => c.taskId)).toEqual([
      "q-dir-c",
    ]);

    const forkMap = buildChoiceForkMap(built, statusMaps, traderStatusById);
    expect(
      collectTaskDerankRisks(qDirB, built, traderStatusById, forkMap.get("q-dir-b"))[0]
    ).toMatchObject({
      traderId: PRAPOR_ID,
      projectedLoyaltyLevel: 1,
    });
    expect(
      collectTaskDerankRisks(
        qChoicePrapor,
        built,
        traderStatusById,
        forkMap.get("q-fork-prapor"),
        statusMaps
      )[0]
    ).toMatchObject({ traderId: THERAPIST_ID, currentLoyaltyLevel: 2, projectedLoyaltyLevel: 1 });

    // Settled rival (Fail or Success) is not re-counted for derank
    for (const settledStatus of [TaskStatus.Fail, TaskStatus.Success]) {
      const settledMaps = buildLiveStatusMaps([
        {
          taskId: "q-fork-prapor",
          status: TaskStatus.Started,
          completedConditionIds: [],
          objectives: [],
        },
        {
          taskId: "q-fork-therapist",
          status: settledStatus,
          completedConditionIds: [],
          objectives: [],
        },
      ]);
      const settledForks = buildChoiceForkMap(built, settledMaps, traderStatusById);
      expect(
        collectTaskDerankRisks(
          qChoicePrapor,
          built,
          traderStatusById,
          settledForks.get("q-fork-prapor"),
          settledMaps
        )
      ).toEqual([]);
    }

    // Started recovery task with already-Failed prereq -> 0 remaining prereqs, 0 wait
    expect(
      computeTargetPathCost(["q-recovery"], built, statusMaps, traderStatusById, 20)
    ).toMatchObject({
      remainingTaskCount: 1,
      criticalPathTimeGateSeconds: 0,
    });
  });

  it("gates XP milestone trader LL unlocks by standing/sales and respects configurable fleaMarketMinLevel", () => {
    const pmcLevelCumulativeXp = Array.from({ length: 20 }, (_, i) => i * 10_000);
    const qXp = makeSharedTask({
      taskId: "q-xp",
      title: "XP Push",
      rewards: [{ type: "Experience", label: "XP", amount: 75_000 }],
    });
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-xp",
        status: TaskStatus.AvailableForFinish,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const praporTrader = makeTrader({
      traderId: PRAPOR_ID,
      name: "Prapor",
      loyaltyThresholds: [
        { loyaltyLevel: 1, minLevel: 1, minStanding: 0, minSalesSum: 0 },
        { loyaltyLevel: 2, minLevel: 15, minStanding: 0.2, minSalesSum: 1_000_000 },
      ],
    });
    const traderStatusById = new Map<string, TaskStatusTraderInfoDto>([
      [
        PRAPOR_ID,
        makeSharedTraderStatus(PRAPOR_ID, { loyaltyLevel: 1, standing: 0.1, salesSum: 400_000 }),
      ],
    ]);

    const { built: indexLv10 } = makeTestIndex([qXp], {
      meta: { fleaMarketMinLevel: 10, traders: [praporTrader] },
    });
    const forecastLv10 = buildXpMilestoneForecast({
      level: 9,
      experience: 85_000,
      pmcLevelCumulativeXp,
      taskIndex: indexLv10,
      statusMaps,
      traderStatusById,
    });
    expect(forecastLv10.projectedReadyLevel).toBe(17);
    expect(forecastLv10.milestones.find((m) => m.id === "flea-market")).toMatchObject({
      level: 10,
      scope: "ready",
    });
    expect(forecastLv10.milestones.find((m) => m.id === `trader:${PRAPOR_ID}:ll2`)).toMatchObject({
      levelMet: true,
      standingMet: false,
      salesMet: false,
      isUnlocked: false,
    });

    // Hardcore fleaMarketMinLevel beyond max level suppresses Flea Market milestone
    const { built: indexLv99 } = makeTestIndex([qXp], { meta: { fleaMarketMinLevel: 99 } });
    const forecastLv99 = buildXpMilestoneForecast({
      level: 9,
      experience: 85_000,
      pmcLevelCumulativeXp,
      taskIndex: indexLv99,
      statusMaps,
    });
    expect(forecastLv99.milestones.some((m) => m.id === "flea-market")).toBe(false);
  });

  it("includes LocationUnlock/TraderDialogueUnlock and excludes hidden locked achievements from Unlocks search", () => {
    const qUnlocks = makeSharedTask({
      taskId: "q-unlocks",
      title: "Signal Relay",
      rewards: [
        { type: "LocationUnlock", label: "The Labyrinth", amount: null },
        { type: "TraderDialogueUnlock", label: "Mr. Kerman Dialogue", amount: null },
      ],
    });
    const { built } = makeTestIndex([qUnlocks]);
    const statusMaps = buildLiveStatusMaps([]);
    const achSnapshot = makeAchievementsSnapshot([
      makeAchievementEntry({
        achievementId: "ach-secret-locked",
        name: "Ultra Secret Spoiler Title",
        hidden: true,
        isUnlocked: false,
        rewards: [{ type: "Item", label: "Secret Armband", amount: 1 }],
      }),
      makeAchievementEntry({
        achievementId: "ach-secret-unlocked",
        name: "Earned Secret Title",
        hidden: true,
        isUnlocked: true,
        rewards: [{ type: "Item", label: "Visible Reward", amount: 1 }],
      }),
    ]);

    const entries = buildUnlockSearchEntries(built, statusMaps, {
      achievementsProgress: achSnapshot,
      locale: "en",
    });
    expect(entries.some((u) => u.rewardType === "LocationUnlock")).toBe(true);
    expect(entries.some((u) => u.rewardType === "TraderDialogueUnlock")).toBe(true);
    expect(searchUnlockEntries(entries, "Ultra Secret Spoiler", 10)).toHaveLength(0);
    expect(searchUnlockEntries(entries, "Secret Armband", 10)).toHaveLength(0);
    expect(searchUnlockEntries(entries, "Visible Reward", 10)).toHaveLength(1);
  });

  it("computes next trader loyalty gaps and formats compact RUB / Peacekeeper USD sales", () => {
    const praporThresholds = [
      { loyaltyLevel: 1, minLevel: 1, minSalesSum: 0, minStanding: 0 },
      { loyaltyLevel: 2, minLevel: 15, minSalesSum: 750_000, minStanding: 0.2 },
      { loyaltyLevel: 3, minLevel: 26, minSalesSum: 1_500_000, minStanding: 0.35 },
      { loyaltyLevel: 4, minLevel: 36, minSalesSum: 2_300_000, minStanding: 0.5 },
    ];

    const partial = computeNextLoyaltyGap(
      { loyaltyLevel: 1, salesSum: 500_000, standing: 0.14 },
      praporThresholds,
      18
    );
    expect(partial).toMatchObject({
      nextLoyaltyLevel: 2,
      isMaxLevel: false,
      levelMet: true,
      salesMet: false,
      salesGap: 250_000,
      standingMet: false,
      allMet: false,
    });
    expect(partial?.standingGap).toBeCloseTo(0.06, 4);

    expect(
      computeNextLoyaltyGap(
        { loyaltyLevel: 1, salesSum: 800_000, standing: 0.2 },
        praporThresholds,
        15
      )?.allMet
    ).toBe(true);
    expect(
      computeNextLoyaltyGap(
        { loyaltyLevel: 4, salesSum: 3_000_000, standing: 0.85 },
        praporThresholds,
        42
      )?.isMaxLevel
    ).toBe(true);
    expect(computeNextLoyaltyGap(null, praporThresholds, 10)).toBeNull();
    expect(computeNextLoyaltyGap({ loyaltyLevel: 1, salesSum: 0, standing: 0 }, [], 10)).toBeNull();

    expect(formatTraderSalesCompact(0, "prapor")).toBe("₽0");
    expect(formatTraderSalesCompact(750_000, "prapor")).toBe("₽750k");
    expect(formatTraderSalesCompact(1_200_000, "therapist")).toBe("₽1.2M");
    expect(formatTraderSalesCompact(12_500, "peacekeeper")).toBe("$12.5k");
    expect(formatTraderSalesCompact(1_500_000, TEST_TRADER_IDS.PEACEKEEPER)).toBe("$1.5M");
  });

  it("triages operational tasks for instant turn-in (FIR, durability, pool contention), map synergy, expiry boundary, and expired exclusion", () => {
    const nowUnix = 1_700_000_000;
    const salewaTpl = "544fb45d4bdc2dee738b4568";
    const gasanTpl = "590a3efd86f77437d351a25b";
    const armorTpl = "5c0e530286f7747fa1419862";

    const qCustoms = makeSharedTask({
      taskId: "q-c1",
      objectives: [
        makeObjective({
          objectiveId: "oc1",
          conditionId: "cc1",
          taskId: "q-c1",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
        }),
      ],
    });
    const qWoods = makeSharedTask({
      taskId: "q-w1",
      objectives: [
        makeObjective({
          objectiveId: "ow1",
          conditionId: "cw1",
          taskId: "q-w1",
          map: { id: "woods", name: "Woods", source: "LocationId" },
        }),
      ],
    });
    const { built } = makeTestIndex([qCustoms, qWoods]);
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-c1", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      { taskId: "q-w1", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
    ]);

    const rqReady = makeRepeatableTask({
      taskId: "rq-ready",
      title: "Ready Hand-In",
      endTimeUnix: nowUnix + 50_000,
      objectives: [
        {
          objectiveId: "o1",
          conditionId: "c1",
          conditionType: "HandoverItem",
          text: "Hand over 2 Salewa",
          map: null,
          requiredCount: 2,
          currentCount: 0,
          state: ObjectiveProgressState.InProgress,
          requiredItems: [
            {
              targetItemTpls: [salewaTpl],
              targetItemLabels: ["Salewa"],
              quantity: 2,
              foundInRaid: true,
              targetMatch: "AnyOf",
            },
          ],
        },
      ],
    });
    const rqLowDur = makeRepeatableTask({
      taskId: "rq-dur",
      title: "Armor Durability",
      endTimeUnix: nowUnix + EXPIRING_SOON_THRESHOLD_SECONDS,
      objectives: [
        {
          objectiveId: "o2",
          conditionId: "c2",
          conditionType: "HandoverItem",
          text: "Hand over Armor >= 80%",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          requiredCount: 1,
          currentCount: 0,
          state: ObjectiveProgressState.InProgress,
          requiredItems: [
            {
              targetItemTpls: [armorTpl],
              targetItemLabels: ["Armor"],
              quantity: 1,
              foundInRaid: true,
              targetMatch: "AnyOf",
              minDurability: 80,
            },
          ],
        },
      ],
    });
    const rqExpired = makeRepeatableTask({
      taskId: "rq-expired",
      title: "Expired Daily",
      endTimeUnix: nowUnix - 60,
      objectives: [
        {
          objectiveId: "o3",
          conditionId: "c3",
          conditionType: "HandoverItem",
          text: "Hand over 1 Salewa",
          map: null,
          requiredCount: 1,
          currentCount: 0,
          state: ObjectiveProgressState.InProgress,
          requiredItems: [
            {
              targetItemTpls: [salewaTpl],
              targetItemLabels: ["Salewa"],
              quantity: 1,
              foundInRaid: true,
              targetMatch: "AnyOf",
            },
          ],
        },
      ],
    });
    const rqAnyLocation = makeRepeatableTask({
      taskId: "rq-any",
      title: "Any Location Weekly",
      category: "Weekly",
      endTimeUnix: nowUnix + EXPIRING_SOON_THRESHOLD_SECONDS + 1,
      objectives: [
        {
          objectiveId: "o4",
          conditionId: "c4",
          conditionType: "Elimination",
          text: "Eliminate PMCs",
          map: { id: "any_location", name: "Any Location", source: "RuleBased" },
          requiredCount: 10,
          currentCount: 0,
          state: ObjectiveProgressState.InProgress,
        },
      ],
    });

    const stacks: RequiredItemInventoryStackDto[] = [
      { templateId: salewaTpl, count: 2, foundInRaid: true },
      { templateId: gasanTpl, count: 3, foundInRaid: false },
      { templateId: armorTpl, count: 1, foundInRaid: true, durabilityPercent: 60 },
    ];

    const triaged = evaluateRepeatableTasksTriage(
      [rqAnyLocation, rqExpired, rqLowDur, rqReady],
      built,
      statusMaps,
      stacks,
      nowUnix
    );
    // Sorted by instant turn-in first, then highest map synergy (+2 AnyLocation > +1 Customs), then soonest expiry
    expect(triaged.map((t) => t.task.taskId)).toEqual([
      "rq-ready",
      "rq-any",
      "rq-dur",
      "rq-expired",
    ]);

    const byId = new Map(triaged.map((t) => [t.task.taskId, t]));
    expect(byId.get("rq-ready")?.isInstantTurnIn).toBe(true);
    expect(byId.get("rq-dur")).toMatchObject({
      isInstantTurnIn: false,
      isExpiringSoon: true,
      synergyStoryTaskCount: 1,
    });
    expect(byId.get("rq-any")).toMatchObject({ isExpiringSoon: false, synergyStoryTaskCount: 2 });
    expect(byId.get("rq-expired")).toMatchObject({
      isExpired: true,
      isInstantTurnIn: false,
      isExpiringSoon: false,
    });

    // Repaired armor durability >= 80% flips rq-dur to instant turn-in; non-FIR or short partial quantity stays false
    const rqPartialQty = makeRepeatableTask({
      taskId: "rq-qty",
      title: "Partial Qty",
      endTimeUnix: nowUnix + 50_000,
      objectives: [
        {
          objectiveId: "o-qty",
          conditionId: "c-qty",
          conditionType: "HandoverItem",
          text: "Hand over 4 Gas analyzer",
          map: null,
          requiredCount: 4,
          currentCount: 1,
          state: ObjectiveProgressState.InProgress,
          requiredItems: [
            {
              targetItemTpls: [gasanTpl],
              targetItemLabels: ["Gas analyzer"],
              quantity: 4,
              foundInRaid: true,
              targetMatch: "AnyOf",
            },
          ],
        },
      ],
    });
    const [repairedDur, shortQty] = evaluateRepeatableTasksTriage(
      [rqLowDur, rqPartialQty],
      built,
      statusMaps,
      [
        { templateId: armorTpl, count: 1, foundInRaid: true, durabilityPercent: 85 },
        { templateId: gasanTpl, count: 2, foundInRaid: true },
      ],
      nowUnix
    );
    expect(repairedDur.isInstantTurnIn).toBe(true);
    expect(shortQty.isInstantTurnIn).toBe(false);

    // Quest-local pool contention: 1 armor cannot satisfy two 1x armor objectives simultaneously
    const rqContended = makeRepeatableTask({
      taskId: "rq-contended",
      title: "Two Armor Objectives",
      endTimeUnix: nowUnix + 50_000,
      objectives: [
        {
          objectiveId: "oc-1",
          conditionId: "cc-1",
          conditionType: "HandoverItem",
          text: "Armor 1",
          map: null,
          requiredCount: 1,
          currentCount: 0,
          state: ObjectiveProgressState.InProgress,
          requiredItems: [
            {
              targetItemTpls: [armorTpl],
              targetItemLabels: ["Armor"],
              quantity: 1,
              foundInRaid: true,
              targetMatch: "AnyOf",
              minDurability: 80,
            },
          ],
        },
        {
          objectiveId: "oc-2",
          conditionId: "cc-2",
          conditionType: "HandoverItem",
          text: "Armor 2",
          map: null,
          requiredCount: 1,
          currentCount: 0,
          state: ObjectiveProgressState.InProgress,
          requiredItems: [
            {
              targetItemTpls: [armorTpl],
              targetItemLabels: ["Armor"],
              quantity: 1,
              foundInRaid: false,
              targetMatch: "AnyOf",
            },
          ],
        },
      ],
    });
    const [contended] = evaluateRepeatableTasksTriage(
      [rqContended],
      built,
      statusMaps,
      [{ templateId: armorTpl, count: 1, foundInRaid: true, durabilityPercent: 90 }],
      nowUnix
    );
    expect(contended.readyObjectivesCount).toBe(2);
    expect(contended.isInstantTurnIn).toBe(false);
  });

  it("folds questPool loyaltyLevel and trader loyaltyThresholds into computeTargetPathCost", () => {
    const ragmanId = TEST_TRADER_IDS.RAGMAN;
    const qBallet = makeSharedTask({
      taskId: "q-ballet-lover",
      title: "Ballet Lover",
      traderId: ragmanId,
      minLevel: 1,
      questPool: {
        poolId: "pool-ragman-ll2",
        traderId: ragmanId,
        loyaltyLevel: 2,
        waveThreshold: 2,
        poolTaskCount: 10,
        isMember: true,
      },
    });
    const { built } = makeTestIndex([qBallet], {
      meta: {
        traders: [
          {
            traderId: ragmanId,
            name: "Ragman",
            slug: "ragman",
            order: 5,
            avatarUrl: null,
            loyaltyThresholds: [
              { loyaltyLevel: 1, minLevel: 1, minSalesSum: 0, minStanding: 0 },
              { loyaltyLevel: 2, minLevel: 12, minSalesSum: 750_000, minStanding: 0.5 },
            ],
          },
        ],
      },
    });
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-ballet-lover",
        status: TaskStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const traderStatusById = new Map([[ragmanId, makeTraderStatus(ragmanId, 1, 0.2)]]);

    const cost = computeTargetPathCost(["q-ballet-lover"], built, statusMaps, traderStatusById, 3);
    expect(cost.maxMinLevel).toBe(12);
    expect(cost.levelDelta).toBe(9);
    expect(cost.unmetTraderRequirements).toEqual([
      expect.objectContaining({
        traderId: ragmanId,
        traderName: "Ragman",
        kind: "loyalty",
        currentValue: 1,
        requiredValue: 2,
      }),
    ]);
  });
});
