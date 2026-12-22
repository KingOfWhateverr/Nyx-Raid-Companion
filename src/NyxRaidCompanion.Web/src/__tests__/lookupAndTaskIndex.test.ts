import { describe, expect, it, vi } from "vitest";
import { CaseInsensitiveMap, getConditionProgress, lookupMapCI } from "../domain/lookup";
import {
  computeKappaReadiness,
  evaluateTraderDerankRisks,
  getDirectedTaskConsequences,
} from "../domain/progressionIntel";
import {
  BTR_DRIVER_TRADER_ID,
  type BuiltTaskIndex,
  buildLiveStatusMaps,
  extractGunsmithTasks,
  getIncomingFailRulesByTargetTaskId,
  getRecoveryTaskIdsByTraderId,
  getTaskStatus,
  getTaskStatusCategory,
  getTraderAccessState,
  isInactiveBtrChoiceTask,
  LIGHTKEEPER_TRADER_ID,
  normalizeMapBucketId,
} from "../domain/taskIndex";
import type {
  TaskBranchDto,
  TaskFailRuleDto,
  TaskStatusTaskDto,
  TaskStatusTraderInfoDto,
} from "../types/api";
import { TaskStatus } from "../types/api";
import {
  makeObjective,
  makeRichStoryFixture,
  makeTask,
  makeTestIndex,
  makeTrader,
  makeTraderStatus,
  makeWeaponAssembly,
  TEST_TRADER_IDS,
} from "./helpers/fixtures";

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

describe("CaseInsensitiveMap & case-insensitive ID lookups", () => {
  it("preserves original-case keys and resolves hits and misses without scanning entries", () => {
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

    const entriesSpy = vi.spyOn(map, "entries");
    expect(lookupMapCI(map, "nonexistent-key")).toBeUndefined();
    expect(lookupMapCI(map, "task-beta")).toBe(2);
    expect(entriesSpy).not.toHaveBeenCalled();

    expect(map.delete("task-alpha")).toBe(true);
    expect(map.has("TASK-ALPHA")).toBe(false);
    expect(map.size).toBe(1);

    expect(getConditionProgress({ "COND-A": { current: 2, target: 5 } }, "cond-a")).toEqual({
      current: 2,
      target: 5,
    });

    const large = new CaseInsensitiveMap<number>();
    for (let i = 0; i < 5_000; i++) {
      large.set(`ID_${i}`, i);
    }
    const largeEntriesSpy = vi.spyOn(large, "entries");
    let unexpectedHits = 0;
    for (let i = 0; i < 1_000; i++) {
      if (lookupMapCI(large, `MISS_${i}`) !== undefined) {
        unexpectedHits++;
      }
    }
    expect(unexpectedHits).toBe(0);
    expect(largeEntriesSpy).not.toHaveBeenCalled();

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

  it("matches mixed-case collector and trader IDs across status maps and Kappa readiness", () => {
    const collectorTask = makeTask({
      taskId: "Collector-1",
      traderId: TEST_TRADER_IDS.PRAPOR.toUpperCase(),
      title: "Collector",
      minLevel: 20,
      startRequirements: [
        {
          kind: "TraderLoyalty",
          traderId: TEST_TRADER_IDS.PRAPOR.toUpperCase(),
          compareMethod: ">=",
          value: 2,
        },
      ],
    });
    const { built } = makeTestIndex([collectorTask], {
      meta: { collectorTaskId: "collector-1" },
    });
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "collector-1",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    expect(getTaskStatus("COLLECTOR-1", statusMaps)).toBe(TaskStatus.Started);

    const traderStatusById = new Map<string, TaskStatusTraderInfoDto>([
      [
        TEST_TRADER_IDS.PRAPOR.toLowerCase(),
        makeTraderStatus(TEST_TRADER_IDS.PRAPOR.toLowerCase(), {
          loyaltyLevel: 2,
          standing: 0.5,
          salesSum: 1_000_000,
        }),
      ],
    ]);
    const kappa = computeKappaReadiness(built, statusMaps, traderStatusById, 20, []);
    expect(kappa.traderRequirements[0]?.isMet).toBe(true);
  });
});

describe("BuiltTaskIndex reverse indices & task indexing", () => {
  it("produces identical reverse-index results for buildTaskIndex and partial hand-constructed BuiltTaskIndex literals", () => {
    const choiceA = makeTask({
      taskId: "choice-a",
      traderId: TEST_TRADER_IDS.PRAPOR,
      title: "Choice A",
      rewards: [
        {
          type: "TraderStanding",
          amount: null,
          targetTraderId: TEST_TRADER_IDS.PRAPOR,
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
      traderId: TEST_TRADER_IDS.PRAPOR,
      title: "Loyalty Buyout",
      rewards: [
        {
          type: "TraderStanding",
          amount: null,
          targetTraderId: TEST_TRADER_IDS.PRAPOR,
          standingDelta: 0.25,
          label: "Prapor +0.25",
        },
      ],
    });

    const { built } = makeTestIndex([choiceA, choiceB, recovery], {
      meta: {
        traders: [
          makeTrader({
            traderId: TEST_TRADER_IDS.PRAPOR,
            name: "Prapor",
            slug: "prapor",
            order: 0,
            loyaltyThresholds: [
              { loyaltyLevel: 1, minLevel: 1, minStanding: 0, minSalesSum: 0 },
              { loyaltyLevel: 2, minLevel: 15, minStanding: 0.2, minSalesSum: 750_000 },
            ],
          }),
          makeTrader({
            traderId: BTR_DRIVER_TRADER_ID,
            name: "BTR Driver",
            slug: "btr-driver",
            order: 1,
          }),
        ],
      },
    });
    expect(built.incomingFailRulesByTargetTaskId).toBeDefined();
    expect(built.recoveryTaskIdsByTraderId).toBeDefined();

    const handConstructed: BuiltTaskIndex = {
      ...built,
      incomingFailRulesByTargetTaskId: undefined,
      recoveryTaskIdsByTraderId: undefined,
    };

    expect(getIncomingFailRulesByTargetTaskId(handConstructed).get("choice-a")).toEqual(
      getIncomingFailRulesByTargetTaskId(built).get("choice-a")
    );
    expect(getRecoveryTaskIdsByTraderId(handConstructed).get(TEST_TRADER_IDS.PRAPOR)).toEqual(
      getRecoveryTaskIdsByTraderId(built).get(TEST_TRADER_IDS.PRAPOR)
    );
    expect(getDirectedTaskConsequences("choice-a", handConstructed)).toEqual(
      getDirectedTaskConsequences("choice-a", built)
    );

    const traderStatus = new CaseInsensitiveMap<TaskStatusTraderInfoDto>([
      [
        TEST_TRADER_IDS.PRAPOR,
        makeTraderStatus(TEST_TRADER_IDS.PRAPOR, {
          loyaltyLevel: 2,
          standing: 0.25,
          salesSum: 1_000_000,
        }),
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

  it("extracts Gunsmith, Gunsmith Master (sorted by part number), and other WeaponAssembly tasks", () => {
    const gsMp133 = makeTask({
      taskId: "gs-mp133",
      title: "Gunsmith - MP-133",
      traderId: TEST_TRADER_IDS.MECHANIC,
      minLevel: 2,
      taskType: "WeaponAssembly",
    });
    const gsAks = makeTask({
      taskId: "gs-aks74u",
      title: "Gunsmith - AKS-74U",
      traderId: TEST_TRADER_IDS.MECHANIC,
      minLevel: 5,
      prerequisiteTaskIds: ["gs-mp133"],
      taskType: "WeaponAssembly",
    });
    const gsMaster3 = makeTask({
      taskId: "gsm-3",
      title: "Gunsmith Master - Part 3",
      traderId: TEST_TRADER_IDS.MECHANIC,
      minLevel: 20,
      taskType: "WeaponAssembly",
    });
    const gsMaster1 = makeTask({
      taskId: "gsm-1",
      title: "Gunsmith Master - Part 1",
      traderId: TEST_TRADER_IDS.MECHANIC,
      minLevel: 25,
      taskType: "WeaponAssembly",
    });
    const breathingRoom = makeTask({
      taskId: "q-breathing-room",
      title: "Breathing Room",
      traderId: TEST_TRADER_IDS.MECHANIC,
      minLevel: 12,
      objectives: [
        makeObjective({
          objectiveId: "br-obj",
          conditionId: "br-c",
          taskId: "q-breathing-room",
          taskType: "WeaponAssembly",
          conditionText: "Modify an M4A1",
          weaponAssembly: makeWeaponAssembly({
            targetItemTpls: ["tpl-m4a1"],
            ergonomics: { compareMethod: ">=", value: 50 },
          }),
        }),
      ],
    });
    const regularTask = makeTask({
      taskId: "q-regular",
      title: "Signal - Part 1",
      traderId: TEST_TRADER_IDS.MECHANIC,
    });

    const { built } = makeTestIndex([
      breathingRoom,
      gsMaster3,
      gsAks,
      regularTask,
      gsMaster1,
      gsMp133,
    ]);

    const extracted = extractGunsmithTasks(built);
    expect(extracted.map((e) => [e.task.taskId, e.group, e.partNumber])).toEqual([
      ["gs-mp133", "gunsmith", null],
      ["gs-aks74u", "gunsmith", null],
      ["gsm-1", "gunsmith_master", 1],
      ["gsm-3", "gunsmith_master", 3],
      ["q-breathing-room", "other", null],
    ]);
  });

  it("normalizes variant map bucket IDs, assigns distinct hex colors to story NPCs, and resolves the Lightkeeper chain", () => {
    expect(normalizeMapBucketId("sandbox_start")).toBe("sandbox");
    expect(normalizeMapBucketId("sandbox_high")).toBe("sandbox");
    expect(normalizeMapBucketId("laboratory_dark")).toBe("laboratory");
    expect(normalizeMapBucketId("factory4_night")).toBe("factory4_day");

    const qPreLight = makeTask({
      taskId: "q-pre-light",
      title: "Signal Relay",
      traderId: TEST_TRADER_IDS.MECHANIC,
    });
    const qToTheLight = makeTask({
      taskId: "q-to-the-light",
      title: "To the Light",
      traderId: TEST_TRADER_IDS.MECHANIC,
      prerequisiteTaskIds: ["q-pre-light"],
      rewards: [
        {
          type: "TraderUnlock",
          label: "Lightkeeper",
          amount: null,
          targetTraderId: LIGHTKEEPER_TRADER_ID,
        },
      ],
    });
    const qLkInfo = makeTask({
      taskId: "q-lk-info",
      title: "Information Source",
      traderId: LIGHTKEEPER_TRADER_ID,
    });

    const storyNpcIds = [
      "npc-kerman",
      "npc-voevoda",
      "npc-taran",
      "npc-survivor",
      "npc-radio",
      "npc-story",
    ] as const;

    const { built } = makeTestIndex([qPreLight, qToTheLight, qLkInfo], {
      meta: {
        traders: [
          makeTrader({ traderId: TEST_TRADER_IDS.MECHANIC, name: "Mechanic", order: 0 }),
          makeTrader({ traderId: LIGHTKEEPER_TRADER_ID, name: "Lightkeeper", order: 1 }),
          makeTrader({ traderId: "npc-kerman", name: "Mr. Kerman", slug: "mr-kerman", order: 2 }),
          makeTrader({ traderId: "npc-voevoda", name: "Voevoda", slug: "voevoda", order: 3 }),
          makeTrader({ traderId: "npc-taran", name: "Taran", slug: "taran", order: 4 }),
          makeTrader({ traderId: "npc-survivor", name: "Survivor", slug: "survivor", order: 5 }),
          makeTrader({
            traderId: "npc-radio",
            name: "Radio Station",
            slug: "radio-station",
            order: 6,
          }),
          makeTrader({ traderId: "npc-story", name: "Story", slug: "story", order: 7 }),
        ],
      },
    });

    const npcColors = storyNpcIds.map((id) => built.traderColorById.get(id));
    for (const color of npcColors) {
      expect(color).toMatch(/^#[0-9a-f]{6}$/i);
    }
    expect(new Set(npcColors).size).toBe(storyNpcIds.length);

    expect(built.lightkeeperUnlockTaskId).toBe("q-to-the-light");
    expect(Array.from(built.lightkeeperChainIds).sort()).toEqual([
      "q-lk-info",
      "q-pre-light",
      "q-to-the-light",
    ]);
  });

  it("partitions 200+ completed endgame tasks, identifies Kappa prerequisites, and bridges Story trader unlocks", () => {
    const tasks: TaskBranchDto[] = [];
    const statusEntries: TaskStatusTaskDto[] = [];

    for (let i = 0; i < 205; i++) {
      const taskId = `q-done-${i}`;
      tasks.push(
        makeTask({
          taskId,
          title: `Completed Quest ${i}`,
          traderId: i % 2 === 0 ? TEST_TRADER_IDS.PRAPOR : TEST_TRADER_IDS.THERAPIST,
          minLevel: 1 + (i % 40),
        })
      );
      statusEntries.push({
        taskId,
        status: TaskStatus.Success,
        completedConditionIds: [],
        objectives: [],
      });
    }

    tasks.push(
      makeTask({
        taskId: "q-kappa-1",
        title: "The Guide",
        traderId: TEST_TRADER_IDS.PEACEKEEPER,
        minLevel: 40,
      }),
      makeTask({
        taskId: "q-kappa-2",
        title: "Insomnia",
        traderId: TEST_TRADER_IDS.PRAPOR,
        minLevel: 42,
        prerequisiteTaskIds: ["q-kappa-1"],
      }),
      makeTask({
        taskId: "q-kappa-3",
        title: "Psycho Sniper",
        traderId: TEST_TRADER_IDS.MECHANIC,
        minLevel: 44,
        prerequisiteTaskIds: ["q-kappa-2"],
      }),
      makeTask({
        taskId: "task-collector",
        title: "Collector",
        traderId: TEST_TRADER_IDS.FENCE,
        minLevel: 48,
        prerequisiteTaskIds: ["q-kappa-1", "q-kappa-2", "q-kappa-3"],
      }),
      makeTask({
        taskId: "q-lk-1",
        title: "Information Source",
        traderId: LIGHTKEEPER_TRADER_ID,
        minLevel: 35,
        prerequisiteTaskIds: ["q-kappa-1"],
      })
    );

    const nowUnix = 1_700_000_000;
    statusEntries.push(
      {
        taskId: "q-kappa-1",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-kappa-2",
        status: TaskStatus.AvailableAfter,
        completedConditionIds: [],
        objectives: [],
        availableAfterUnlockUnix: nowUnix + 3665,
      },
      { taskId: "q-kappa-3", status: TaskStatus.Locked, completedConditionIds: [], objectives: [] },
      {
        taskId: "task-collector",
        status: TaskStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      },
      { taskId: "q-lk-1", status: TaskStatus.Locked, completedConditionIds: [], objectives: [] }
    );

    const { built } = makeTestIndex(tasks, {
      meta: {
        collectorTaskId: "task-collector",
        traders: [
          makeTrader({ traderId: TEST_TRADER_IDS.PRAPOR, name: "Prapor", order: 0 }),
          makeTrader({ traderId: TEST_TRADER_IDS.THERAPIST, name: "Therapist", order: 1 }),
          makeTrader({ traderId: TEST_TRADER_IDS.MECHANIC, name: "Mechanic", order: 2 }),
          makeTrader({ traderId: TEST_TRADER_IDS.PEACEKEEPER, name: "Peacekeeper", order: 3 }),
          makeTrader({ traderId: TEST_TRADER_IDS.FENCE, name: "Fence", order: 4 }),
          makeTrader({ traderId: LIGHTKEEPER_TRADER_ID, name: "Lightkeeper", order: 5 }),
        ],
      },
    });
    const statusMaps = buildLiveStatusMaps(statusEntries);

    expect(built.allTasks).toHaveLength(210);
    for (const id of ["q-kappa-1", "q-kappa-2", "q-kappa-3", "task-collector"]) {
      expect(built.kappaRequiredIds.has(id)).toBe(true);
    }

    const counts = { complete: 0, active: 0, available: 0, locked: 0 };
    for (const q of built.allTasks) {
      const cat = getTaskStatusCategory(getTaskStatus(q.taskId, statusMaps));
      if (cat in counts) counts[cat as keyof typeof counts]++;
    }
    expect(counts).toEqual({ complete: 205, active: 1, available: 1, locked: 3 });

    const traderStatusById = new Map<string, TaskStatusTraderInfoDto>([
      [
        TEST_TRADER_IDS.PRAPOR,
        makeTraderStatus(TEST_TRADER_IDS.PRAPOR, {
          loyaltyLevel: 4,
          standing: 0.9,
          salesSum: 5_000_000,
        }),
      ],
      [LIGHTKEEPER_TRADER_ID, makeTraderStatus(LIGHTKEEPER_TRADER_ID, { unlocked: false })],
      [TEST_TRADER_IDS.MECHANIC, makeTraderStatus(TEST_TRADER_IDS.MECHANIC, { unlocked: false })],
    ]);

    const lkAccess = getTraderAccessState(
      LIGHTKEEPER_TRADER_ID,
      built.allTasks.filter((q) => q.traderId === LIGHTKEEPER_TRADER_ID),
      built,
      statusMaps,
      traderStatusById,
      48
    );
    expect(lkAccess.kind).toBe("trader_locked");

    const praporAccess = getTraderAccessState(
      TEST_TRADER_IDS.PRAPOR,
      built.allTasks.filter((q) => q.traderId === TEST_TRADER_IDS.PRAPOR),
      built,
      statusMaps,
      traderStatusById,
      48
    );
    expect(praporAccess.kind).toBe("unlocked");
    expect(praporAccess.completedCount).toBe(103);

    // Story trader unlock bridge for locked Mechanic
    const { storyIndex } = makeRichStoryFixture();
    const mechanicAccess = getTraderAccessState(
      TEST_TRADER_IDS.MECHANIC,
      [],
      built,
      statusMaps,
      traderStatusById,
      1,
      storyIndex
    );
    expect(mechanicAccess.kind).toBe("trader_locked");
    expect(mechanicAccess.storyUnlock?.chapterId).toBe("tour");
    expect(mechanicAccess.storyUnlock?.stepTitle).toBe("Visit Customs Factory Zone");
  });
});
