import { describe, expect, it, vi } from "vitest";
import { resolveSearchItemKeepVerdict } from "../components/CommandSearchModal";
import { BipartiteFlowSolver } from "../domain/bipartiteFlow";
import {
  evaluateGroupKeepVerdict,
  evaluateItemKeepVerdict,
  hasKeepVerdictDemandForTpl,
  hasKeepVerdictStashForTpl,
  prepareKeepVerdictReservation,
  projectGroupKeepVerdict,
  projectItemKeepVerdict,
} from "../domain/hideoutIntel";
import { buildItemAllocations } from "../domain/itemAllocation";
import { CaseInsensitiveMap, getConditionProgress, lookupMapCI } from "../domain/lookup";
import { evaluateTraderDerankRisks, getDirectedTaskConsequences } from "../domain/progressionIntel";
import {
  collectAllMapExfilRequirements,
  collectMapExfilRequirements,
  rankRecommendedRaidMaps,
} from "../domain/raidPrep";
import {
  BTR_DRIVER_TRADER_ID,
  type BuiltTaskIndex,
  buildLiveStatusMaps,
  buildTaskIndex,
  getIncomingFailRulesByTargetTaskId,
  getRecoveryTaskIdsByTraderId,
  getTaskStatus,
  isInactiveBtrChoiceTask,
} from "../domain/taskIndex";
import {
  type MapRefDto,
  type RaidBoardMetaDto,
  type RequiredItemInventoryStackDto,
  type StoryIndexResponseDto,
  type StoryStatusResponseDto,
  type TaskBranchDto,
  type TaskConditionNodeDto,
  type TaskFailRuleDto,
  TaskStatus,
  type TaskStatusTraderInfoDto,
  type TaskTreeIndexResponseDto,
} from "../types/api";

const PRAPOR_ID = "54cb50c76803fa8b248b4571";
const THERAPIST_ID = "54cb57776803fa99248b456e";

function makeMapRef(id: string, name: string): MapRefDto {
  return { id, name, source: "LocationId" };
}

function makeObjective(
  taskId: string,
  overrides: Partial<TaskConditionNodeDto> &
    Pick<TaskConditionNodeDto, "objectiveId" | "conditionId">
): TaskConditionNodeDto {
  return {
    objectiveId: overrides.objectiveId,
    conditionId: overrides.conditionId,
    rootConditionId: overrides.rootConditionId ?? overrides.conditionId,
    taskId,
    map: overrides.map ?? null,
    taskType: overrides.taskType ?? null,
    targetTaskId: overrides.targetTaskId ?? null,
    conditionText: overrides.conditionText ?? null,
    requiredCount: overrides.requiredCount ?? null,
    requiredItems: overrides.requiredItems ?? null,
    completionState: overrides.completionState ?? "InProgress",
    conditionIndex: overrides.conditionIndex ?? 0,
    parentId: overrides.parentId ?? null,
    visibilityConditionTargets: overrides.visibilityConditionTargets ?? [],
    children: overrides.children ?? [],
    weaponAssembly: overrides.weaponAssembly,
    raidConstraints: overrides.raidConstraints,
    exitName: overrides.exitName,
  };
}

function makeFailRule(
  targetTaskId: string,
  targetStatuses: number[],
  triggerKind = "Complete"
): TaskFailRuleDto {
  return {
    rootConditionId: `fail-${targetTaskId}`,
    rootConditionType: "Quest",
    category: "TaskConsequence",
    triggerKind,
    effectKind: "FailTask",
    effectScope: "Task",
    targetTaskId,
    targetStatuses,
  };
}

function makeTask(
  overrides: Partial<TaskBranchDto> & Pick<TaskBranchDto, "taskId" | "title">
): TaskBranchDto {
  return {
    taskId: overrides.taskId,
    traderId: overrides.traderId ?? PRAPOR_ID,
    title: overrides.title,
    taskName: overrides.taskName ?? overrides.title ?? overrides.taskId,
    minLevel: overrides.minLevel ?? 1,
    requiredSide: overrides.requiredSide ?? "Any",
    prerequisiteTaskIds: overrides.prerequisiteTaskIds ?? [],
    startRequirements: overrides.startRequirements ?? [],
    rewards: overrides.rewards ?? [],
    startingItems: overrides.startingItems ?? [],
    failRewards: overrides.failRewards ?? [],
    completionState: overrides.completionState ?? "Locked",
    acceptDelaySecondsMin: overrides.acceptDelaySecondsMin ?? null,
    acceptDelaySecondsMax: overrides.acceptDelaySecondsMax ?? null,
    leadsTo: overrides.leadsTo ?? [],
    unlockedBy: overrides.unlockedBy ?? [],
    linkedOtherTraderTasks: overrides.linkedOtherTraderTasks ?? [],
    failConditions: overrides.failConditions ?? [],
    failRules: overrides.failRules ?? [],
    objectives: overrides.objectives ?? [],
    requiredKeys: overrides.requiredKeys,
    taskType: overrides.taskType,
  };
}

function makeMeta(extraTraders: RaidBoardMetaDto["traders"] = []): RaidBoardMetaDto {
  return {
    modVersion: "2.0.0-test",
    indexVersion: "test-algo-v1",
    indexState: {
      state: "Ready",
      startedUtc: null,
      completedUtc: null,
      lastError: null,
    },
    collectorTaskId: "collector-id",
    fleaMarketMinLevel: 15,
    specialItemTpls: [],
    traders: [
      {
        traderId: PRAPOR_ID,
        name: "Prapor",
        slug: "prapor",
        order: 0,
        avatarUrl: null,
        loyaltyThresholds: [
          { loyaltyLevel: 1, minLevel: 1, minStanding: 0, minSalesSum: 0 },
          { loyaltyLevel: 2, minLevel: 15, minStanding: 0.2, minSalesSum: 750000 },
        ],
      },
      {
        traderId: THERAPIST_ID,
        name: "Therapist",
        slug: "therapist",
        order: 1,
        avatarUrl: null,
      },
      {
        traderId: BTR_DRIVER_TRADER_ID,
        name: "BTR Driver",
        slug: "btr-driver",
        order: 2,
        avatarUrl: null,
      },
      ...extraTraders,
    ],
    maps: [
      {
        mapId: "bigmap",
        name: "Customs",
        order: 0,
        isSynthetic: false,
        exfils: [
          {
            exitName: "Dorms V-Ex",
            displayName: "Dorms V-Ex",
            passageRequirement: "TransferItem",
            requiredItemTpl: "5449016a4bdc2d6f028b456f",
            requiredItemLabel: "Roubles",
            requiredItemCount: 5000,
            requiredSlot: null,
            requirementTip: null,
            eligibleForPmc: true,
          },
        ],
      },
      {
        mapId: "woods",
        name: "Woods",
        order: 1,
        isSynthetic: false,
        exfils: [
          {
            exitName: "Bridge V-Ex",
            displayName: "Bridge V-Ex",
            passageRequirement: "TransferItem",
            requiredItemTpl: "5449016a4bdc2d6f028b456f",
            requiredItemLabel: "Roubles",
            requiredItemCount: 5000,
            requiredSlot: null,
            requirementTip: null,
            eligibleForPmc: true,
          },
        ],
      },
    ],
  };
}

function makeTree(tasks: TaskBranchDto[]): TaskTreeIndexResponseDto {
  const byTrader = new Map<string, TaskBranchDto[]>();
  for (const t of tasks) {
    const list = byTrader.get(t.traderId) ?? [];
    list.push(t);
    byTrader.set(t.traderId, list);
  }
  return {
    apiVersion: "2.0",
    indexVersion: "test-algo-v1",
    generatedAtUtc: "2026-01-01T00:00:00Z",
    buildDurationMs: 1,
    stats: {
      traderCount: byTrader.size,
      taskCount: tasks.length,
      leafCount: tasks.length,
      unresolvedLeafCount: 0,
    },
    traders: Array.from(byTrader.entries()).map(([traderId, traderTasks]) => ({
      traderId,
      name: traderId,
      tasks: traderTasks,
    })),
  };
}

describe("P1: Capacity-aware Edmonds-Karp bottleneck bipartite flow", () => {
  it("pushes 250,000-unit multi-hop augmenting flow in milliseconds with exact totals", () => {
    const pools = [
      { tplLower: "tpl-a", remaining: 250_000 },
      { tplLower: "tpl-b", remaining: 250_000 },
      { tplLower: "tpl-c", remaining: 250_000 },
    ];

    interface Job {
      id: string;
      tpls: Set<string>;
    }
    const job1: Job = { id: "job-ab", tpls: new Set(["tpl-a", "tpl-b"]) };
    const job2: Job = { id: "job-bc", tpls: new Set(["tpl-b", "tpl-c"]) };
    const job3: Job = { id: "job-a-only", tpls: new Set(["tpl-a"]) };

    const solver = new BipartiteFlowSolver<(typeof pools)[number], Job>({
      pools,
      getEligibleTpls: (job) => job.tpls,
      canSatisfy: (pool, _idx, job) => job.tpls.has(pool.tplLower),
    });

    // Greedily lock pool 0 (tpl-a) to job1 and pool 1 (tpl-b) to job2.
    solver.consumeDirect(job1, 0, 250_000);
    solver.consumeDirect(job2, 1, 250_000);

    // Augmenting path: job3 -> pool 0 (job1) -> pool 1 (job2) -> pool 2 (free 250,000)
    const startMs = performance.now();
    const allocated = solver.augment(job3, 250_000);
    const elapsedMs = performance.now() - startMs;

    expect(allocated).toBe(250_000);
    expect(elapsedMs).toBeLessThan(100);
    expect(pools[0].remaining).toBe(0);
    expect(pools[1].remaining).toBe(0);
    expect(pools[2].remaining).toBe(0);
    expect(solver.getClaims(job3)?.get(0)).toBe(250_000);
    expect(solver.getClaims(job1)?.get(1)).toBe(250_000);
    expect(solver.getClaims(job2)?.get(2)).toBe(250_000);
  });

  it("rebalances 250,000-unit overlapping AnyOf allocations in buildItemAllocations without unit-by-unit stall", () => {
    const TPL_A = "tpl_ammo_a";
    const TPL_B = "tpl_ammo_b";

    const activeAnyOf = makeTask({
      taskId: "t-anyof",
      title: "Active AnyOf Bulk",
      objectives: [
        makeObjective("t-anyof", {
          objectiveId: "obj-anyof",
          conditionId: "c-anyof",
          taskType: "HandoverItem",
          conditionText: "Hand over bulk ammo",
          requiredItems: [
            {
              targetItemTpls: [TPL_A, TPL_B],
              targetItemLabels: ["Ammo A", "Ammo B"],
              quantity: 250_000,
              foundInRaid: false,
              targetMatch: "AnyOf",
            },
          ],
        }),
      ],
    });

    const availableStrictA = makeTask({
      taskId: "t-strict-a",
      title: "Available Strict A Bulk",
      objectives: [
        makeObjective("t-strict-a", {
          objectiveId: "obj-strict-a",
          conditionId: "c-strict-a",
          taskType: "HandoverItem",
          conditionText: "Hand over Ammo A",
          requiredItems: [
            {
              targetItemTpls: [TPL_A],
              targetItemLabels: ["Ammo A"],
              quantity: 250_000,
              foundInRaid: false,
              targetMatch: "Single",
            },
          ],
        }),
      ],
    });

    const index = buildTaskIndex(makeTree([activeAnyOf, availableStrictA]), makeMeta());
    const statusMaps = buildLiveStatusMaps([
      { taskId: "t-anyof", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      {
        taskId: "t-strict-a",
        status: TaskStatus.AvailableForStart,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const inventory: RequiredItemInventoryStackDto[] = [
      { templateId: TPL_A, count: 250_000, foundInRaid: false },
      { templateId: TPL_B, count: 250_000, foundInRaid: false },
    ];

    const startMs = performance.now();
    const alloc = buildItemAllocations(index, statusMaps, inventory, null);
    const elapsedMs = performance.now() - startMs;

    expect(elapsedMs).toBeLessThan(200);
    expect(alloc.groups).toHaveLength(2);
    for (const group of alloc.groups) {
      expect(group.allocatedTotal).toBe(250_000);
      expect(group.shortageTotal).toBe(0);
    }
  });
});

describe("P0: Two-stage keep-verdict reservation & projection parity", () => {
  it("matches evaluateItemKeepVerdict and evaluateGroupKeepVerdict across AnyOf, FIR, qualifiers, equipped, raid gear, and zero-demand items", () => {
    const TPL_SALEWA = "544fb45d4bdc2dee738b4568";
    const TPL_IFAK = "590c678286f77426c9660122";
    const TPL_DOGTAG = "59f32c3b86f77472a31742f0";
    const TPL_GEAR = "5b432b965acfc47a8774094e";
    const TPL_UNUSED = "unused_junk_tpl";

    const tAnyOf = makeTask({
      taskId: "t-meds-anyof",
      title: "Med Choice",
      objectives: [
        makeObjective("t-meds-anyof", {
          objectiveId: "o1",
          conditionId: "c1",
          taskType: "HandoverItem",
          conditionText: "Hand over medkits",
          requiredItems: [
            {
              targetItemTpls: [TPL_SALEWA, TPL_IFAK],
              targetItemLabels: ["Salewa", "IFAK"],
              quantity: 2,
              foundInRaid: true,
              targetMatch: "AnyOf",
            },
          ],
        }),
      ],
    });

    const tStrictSalewa = makeTask({
      taskId: "t-salewa-only",
      title: "Shortage",
      objectives: [
        makeObjective("t-salewa-only", {
          objectiveId: "o2",
          conditionId: "c2",
          taskType: "HandoverItem",
          conditionText: "Hand over Salewa",
          requiredItems: [
            {
              targetItemTpls: [TPL_SALEWA],
              targetItemLabels: ["Salewa"],
              quantity: 1,
              foundInRaid: false,
              targetMatch: "Single",
            },
          ],
        }),
      ],
    });

    const tDogtag = makeTask({
      taskId: "t-dogtag",
      title: "Punisher Tags",
      objectives: [
        makeObjective("t-dogtag", {
          objectiveId: "o3",
          conditionId: "c3",
          taskType: "HandoverItem",
          conditionText: "Hand over Lv15+ dogtags",
          requiredItems: [
            {
              targetItemTpls: [TPL_DOGTAG],
              targetItemLabels: ["USEC Dogtag"],
              quantity: 1,
              foundInRaid: true,
              targetMatch: "Single",
              dogtagLevel: 15,
            },
          ],
        }),
      ],
    });

    const tGear = makeTask({
      taskId: "t-gear",
      title: "Setup Gear",
      objectives: [
        makeObjective("t-gear", {
          objectiveId: "o4",
          conditionId: "c4",
          taskType: "Kill",
          conditionText: "Eliminate PMCs wearing Ushanka",
          raidConstraints: {
            equipmentGroups: [[TPL_GEAR]],
            equipmentGroupLabels: [["Ushanka"]],
          },
        }),
      ],
    });

    const index = buildTaskIndex(makeTree([tAnyOf, tStrictSalewa, tDogtag, tGear]), makeMeta());
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "t-meds-anyof",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "t-salewa-only",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      { taskId: "t-dogtag", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      { taskId: "t-gear", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
    ]);

    const inventory: RequiredItemInventoryStackDto[] = [
      { templateId: TPL_SALEWA, count: 2, foundInRaid: true },
      { templateId: TPL_SALEWA, count: 1, foundInRaid: false, equippedCount: 1 },
      { templateId: TPL_IFAK, count: 3, foundInRaid: true },
      { templateId: TPL_DOGTAG, count: 1, foundInRaid: true, dogtagLevel: 20 },
      { templateId: TPL_DOGTAG, count: 2, foundInRaid: true, dogtagLevel: 5 },
      { templateId: TPL_GEAR, count: 2, foundInRaid: false },
      { templateId: TPL_UNUSED, count: 4, foundInRaid: false },
    ];

    const alloc = buildItemAllocations(index, statusMaps, inventory, null);

    for (const hideoutLoaded of [true, false]) {
      const prepared = prepareKeepVerdictReservation(alloc, inventory, { hideoutLoaded });

      for (const tpl of [TPL_SALEWA, TPL_IFAK, TPL_DOGTAG, TPL_GEAR, TPL_UNUSED, "missing_tpl"]) {
        const expected = evaluateItemKeepVerdict(tpl, alloc, inventory, { hideoutLoaded });
        const projected = projectItemKeepVerdict(prepared, tpl);
        const viaSearch = resolveSearchItemKeepVerdict(
          tpl,
          tpl,
          alloc,
          inventory,
          { hideoutLoaded },
          prepared
        );

        expect(projected).toEqual(expected);
        expect(viaSearch).toEqual(expected);
        expect(hasKeepVerdictDemandForTpl(prepared, tpl.toLowerCase())).toBe(
          expected.totalNeeded > 0
        );
        expect(hasKeepVerdictStashForTpl(prepared, tpl.toLowerCase())).toBe(
          expected.inStashTotal > 0
        );
      }

      for (const group of alloc.groups) {
        const expected = evaluateGroupKeepVerdict(group, alloc, inventory, { hideoutLoaded });
        const projected = projectGroupKeepVerdict(prepared, group);
        expect(projected).toEqual(expected);
      }
    }
  });
});

describe("P2: Strict O(1) CaseInsensitiveMap & BuiltTaskIndex reverse indices", () => {
  it("preserves original-case keys, supports O(1) hits and misses without scanning entries", () => {
    const map = new CaseInsensitiveMap<number>([
      ["Task-Alpha", 1],
      ["Task-Beta", 2],
    ]);

    expect(map instanceof Map).toBe(true);
    expect(map.get("task-alpha")).toBe(1);
    expect(map.get("TASK-BETA")).toBe(2);
    expect(map.has("  task-alpha  ")).toBe(true);
    expect(map.has("missing")).toBe(false);
    expect(Array.from(map.keys())).toEqual(["Task-Alpha", "Task-Beta"]);

    // Overwriting with a different case replaces the canonical entry without duplicating size.
    map.set("TASK-ALPHA", 10);
    expect(map.size).toBe(2);
    expect(map.get("Task-Alpha")).toBe(10);

    // Verify lookupMapCI takes the O(1) fast path without iterating entries on miss.
    const entriesSpy = vi.spyOn(map, "entries");
    expect(lookupMapCI(map, "nonexistent-key")).toBeUndefined();
    expect(lookupMapCI(map, "task-beta")).toBe(2);
    expect(entriesSpy).not.toHaveBeenCalled();

    expect(map.delete("task-alpha")).toBe(true);
    expect(map.has("TASK-ALPHA")).toBe(false);
    expect(map.size).toBe(1);

    // getConditionProgress supports both Record and CaseInsensitiveMap inputs.
    expect(getConditionProgress({ "COND-A": { current: 2, target: 5 } }, "cond-a")).toEqual({
      current: 2,
      target: 5,
    });

    // Large miss benchmark: 5,000 entries x 10,000 misses stays strictly O(1) per miss.
    const large = new CaseInsensitiveMap<number>();
    for (let i = 0; i < 5_000; i++) {
      large.set(`ID_${i}`, i);
    }
    const startMs = performance.now();
    let unexpectedHits = 0;
    for (let i = 0; i < 10_000; i++) {
      if (lookupMapCI(large, `MISS_${i}`) !== undefined) {
        unexpectedHits++;
      }
    }
    expect(unexpectedHits).toBe(0);
    expect(performance.now() - startMs).toBeLessThan(150);

    // buildLiveStatusMaps uses CaseInsensitiveMap for O(1) getTaskStatus hits and misses.
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "Quest-One",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    expect(statusMaps.taskStatusById instanceof CaseInsensitiveMap).toBe(true);
    expect(getTaskStatus("QUEST-ONE", statusMaps)).toBe(TaskStatus.Started);
    expect(getTaskStatus("never-seen", statusMaps)).toBe(TaskStatus.Locked);
  });

  it("produces identical reverse-index results for buildTaskIndex and partial hand-constructed BuiltTaskIndex literals", () => {
    const choiceA = makeTask({
      taskId: "choice-a",
      traderId: PRAPOR_ID,
      title: "Choice A",
      rewards: [
        {
          type: "TraderStanding",
          amount: null,
          targetTraderId: PRAPOR_ID,
          standingDelta: -0.25,
          label: "Prapor -0.25",
        },
      ],
      failRules: [makeFailRule("choice-b", [TaskStatus.Success], "Complete")],
    });
    const choiceB = makeTask({
      taskId: "choice-b",
      traderId: BTR_DRIVER_TRADER_ID,
      title: "Choice B",
      failRules: [makeFailRule("choice-a", [TaskStatus.Started], "Accept")],
    });
    const recovery = makeTask({
      taskId: "prapor-amends",
      traderId: PRAPOR_ID,
      title: "Loyalty Buyout",
      rewards: [
        {
          type: "TraderStanding",
          amount: null,
          targetTraderId: PRAPOR_ID,
          standingDelta: 0.25,
          label: "Prapor +0.25",
        },
      ],
    });

    const built = buildTaskIndex(makeTree([choiceA, choiceB, recovery]), makeMeta());
    expect(built.incomingFailRulesByTargetTaskId).toBeDefined();
    expect(built.recoveryTaskIdsByTraderId).toBeDefined();

    // Hand-construct a partial BuiltTaskIndex literal without the optional reverse-index fields.
    const handConstructed: BuiltTaskIndex = {
      ...built,
      incomingFailRulesByTargetTaskId: undefined,
      recoveryTaskIdsByTraderId: undefined,
    };

    expect(getIncomingFailRulesByTargetTaskId(handConstructed).get("choice-a")).toEqual(
      getIncomingFailRulesByTargetTaskId(built).get("choice-a")
    );
    expect(getRecoveryTaskIdsByTraderId(handConstructed).get(PRAPOR_ID)).toEqual(
      getRecoveryTaskIdsByTraderId(built).get(PRAPOR_ID)
    );

    expect(getDirectedTaskConsequences("choice-a", handConstructed)).toEqual(
      getDirectedTaskConsequences("choice-a", built)
    );

    const traderStatus = new CaseInsensitiveMap<TaskStatusTraderInfoDto>([
      [
        PRAPOR_ID,
        {
          traderId: PRAPOR_ID,
          unlocked: true,
          disabled: false,
          loyaltyLevel: 2,
          standing: 0.25,
          salesSum: 1_000_000,
          nextResupply: 0,
        },
      ],
    ]);
    const builtWarnings = evaluateTraderDerankRisks(choiceA, built, traderStatus);
    const fallbackWarnings = evaluateTraderDerankRisks(choiceA, handConstructed, traderStatus);
    expect(builtWarnings).toEqual(fallbackWarnings);
    expect(builtWarnings[0]?.recoveryTaskIds).toEqual(["prapor-amends"]);

    const statusMaps = buildLiveStatusMaps([
      { taskId: "choice-a", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      {
        taskId: "choice-b",
        status: TaskStatus.AvailableForStart,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    expect(isInactiveBtrChoiceTask(choiceB, built, statusMaps)).toBe(true);
    expect(isInactiveBtrChoiceTask(choiceB, handConstructed, statusMaps)).toBe(true);
  });
});

describe("P3: Single-pass map bucketing parity", () => {
  it("buckets tasks, story objectives, hazards, and all-map exfils identically in a single pass", () => {
    const customsTask = makeTask({
      taskId: "t-customs-vex",
      title: "Customs V-Ex Run",
      objectives: [
        makeObjective("t-customs-vex", {
          objectiveId: "obj-c1",
          conditionId: "cond-c1",
          taskType: "ExitStatus",
          conditionText: "Extract via Dorms V-Ex",
          exitName: "Dorms V-Ex",
          map: makeMapRef("bigmap", "Customs"),
        }),
      ],
    });
    const woodsAvailable = makeTask({
      taskId: "t-woods-avail",
      title: "Woods Scout",
      objectives: [
        makeObjective("t-woods-avail", {
          objectiveId: "obj-w1",
          conditionId: "cond-w1",
          taskType: "ExitStatus",
          conditionText: "Extract via Bridge V-Ex",
          exitName: "Bridge V-Ex",
          map: makeMapRef("woods", "Woods"),
        }),
      ],
    });

    const index = buildTaskIndex(makeTree([customsTask, woodsAvailable]), makeMeta());
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "t-customs-vex",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "t-woods-avail",
        status: TaskStatus.AvailableForStart,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const storyIndex: StoryIndexResponseDto = {
      apiVersion: "2.0",
      storyIndexVersion: "s-1",
      locale: "en",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      chapters: [
        {
          chapterId: "ch-1",
          name: "Chapter 1",
          order: 0,
          description: null,
          noteCount: 0,
          failPointCount: 0,
          majorEvidenceIds: [],
          steps: [
            {
              stepId: "step-1",
              order: 0,
              chapterId: "ch-1",
              title: "Woods Signal",
              traderId: PRAPOR_ID,
              traderName: "Prapor",
              map: makeMapRef("woods", "Woods"),
              isOptional: false,
              isFinisher: false,
              isHidden: false,
              decisionForkId: null,
              advisoryIds: [],
              startRequirements: [],
              failTriggers: [],
              notes: [],
              objectives: [
                {
                  conditionId: "sc-1",
                  conditionType: "Visit",
                  text: "Visit bunker",
                  hintText: null,
                  targetId: null,
                  targetName: null,
                  requiredCount: 1,
                  isCompletableItem: false,
                  isTape: false,
                  variableGroupId: null,
                  noteId: null,
                  parentId: null,
                  map: null,
                },
              ],
            },
          ],
        },
      ],
      endings: [],
      evidenceCatalog: {
        majorGroupId: "maj",
        majorRequiredCount: 0,
        minorGroupId: "min",
        majorItems: [],
        minorItems: [],
      },
      tapes: [],
      decisionForks: [],
      sideTaskImpacts: [],
      traderUnlocks: [],
      locationUnlocks: [],
      advisories: [],
    };
    const storyStatus: StoryStatusResponseDto = {
      apiVersion: "2.0",
      storyIndexVersion: "s-1",
      storyStatusVersion: "ss-1",
      profileId: "p-1",
      unchanged: false,
      chapters: [],
      stepStatuses: {
        "step-1": {
          stepId: "step-1",
          status: TaskStatus.Started,
          completedConditionIds: [],
          conditionProgress: {},
        },
      },
      variables: {},
      completableItems: {},
      unlockedNoteIds: [],
      unlockedLocations: [],
      endingStates: [],
      evidenceStates: {},
      tapeStates: {},
      activeHazards: [
        {
          hazardId: "h-1",
          severity: "Warning",
          category: "RaidHazard",
          chapterId: "ch-1",
          chapterName: "Chapter 1",
          stepId: "step-1",
          mapId: "woods",
          relatedSideTaskId: null,
          title: "Sniper Ridge",
          message: "Watch out",
        },
      ],
      majorEvidenceDelivered: 0,
      majorEvidenceLost: 0,
      majorEvidenceRequired: 0,
      minorEvidenceDelivered: 0,
      armoredCaseChoice: "Undecided",
      intelCenterLevel: 1,
      fenceStanding: 0,
      btrStanding: 0,
    };

    const ranked = rankRecommendedRaidMaps(index, statusMaps, { storyIndex, storyStatus });
    const woodsRank = ranked.find((r) => r.mapId === "woods");
    const customsRank = ranked.find((r) => r.mapId === "bigmap");

    expect(customsRank?.activeTaskCount).toBe(1);
    expect(customsRank?.storyStepCount).toBe(0);
    expect(woodsRank?.availableTaskCount).toBe(1);
    expect(woodsRank?.storyStepCount).toBe(1);
    expect(woodsRank?.storyHazardCount).toBe(1);

    // Single-pass collectAllMapExfilRequirements matches per-map collection + deduplication.
    const singlePassExfils = collectAllMapExfilRequirements(index, statusMaps, {
      includeAvailable: true,
    });
    const expectedExfils = [
      ...collectMapExfilRequirements("bigmap", index, statusMaps, { includeAvailable: true }),
      ...collectMapExfilRequirements("woods", index, statusMaps, { includeAvailable: true }),
    ];
    expect(singlePassExfils).toEqual(expectedExfils);
  });
});
