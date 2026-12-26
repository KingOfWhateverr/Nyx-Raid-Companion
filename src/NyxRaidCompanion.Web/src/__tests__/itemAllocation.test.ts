import { describe, expect, it } from "vitest";
import { evaluateItemKeepVerdict } from "../domain/hideoutIntel";
import {
  buildItemAllocations,
  collectActiveStoryItemRequirements,
  computeGunsmithReadiness,
  evaluateGunsmithSpecPartRows,
  evaluateGunsmithTaskReadiness,
  formatItemGroupTitle,
} from "../domain/itemAllocation";
import { buildLiveStatusMaps, buildTaskIndex, type GunsmithTaskEntry } from "../domain/taskIndex";
import type {
  HideoutProgressResponseDto,
  RaidBoardMetaDto,
  RepeatableTaskDto,
  RequiredItemCategoryCountDto,
  RequiredItemInventoryStackDto,
  TaskBranchDto,
  TaskConditionNodeDto,
  TaskStatusTaskDto,
  TaskTreeIndexResponseDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import {
  makeHandoverObjective,
  makeHideoutArea,
  makeHideoutSnapshot,
  makeObjective,
  makeStoryFixture,
  makeStoryStep,
  makeTask,
  makeTestIndex,
  makeWeaponAssembly,
  TEST_TRADER_IDS,
} from "./helpers/fixtures";

const THERAPIST_ID = "54cb57776803fa99248b456e";
const SALEWA_TPL = "544fb45d4bdc2dee738b4568";
const GASAN_TPL = "590a3efd86f77437d351a25b";
const ROUBLES_TPL = "5449016a4bdc2d6f028b456f";
const DOGTAG_TPL = "59f32bb586f774757e1e8442";

function makeItemTask(
  taskId: string,
  title: string,
  objectives: TaskBranchDto["objectives"]
): TaskBranchDto {
  return {
    taskId,
    taskName: title,
    title,
    traderId: THERAPIST_ID,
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
    objectives,
    failConditions: [],
    failRules: [],
  };
}

describe("itemAllocation engine", () => {
  it("deduplicates paired FindItem + HandoverItem per task without double-counting", () => {
    const qPaired = makeItemTask("q-shortage", "Shortage", [
      {
        objectiveId: "obj-find",
        conditionId: "c-find",
        rootConditionId: "c-find",
        taskId: "q-shortage",
        map: null,
        taskType: "FindItem",
        targetTaskId: null,
        conditionText: "Find 3 Salewa in raid",
        requiredCount: 3,
        requiredItems: [
          {
            targetItemTpls: [SALEWA_TPL],
            targetItemLabels: ["Salewa first aid kit"],
            quantity: 3,
            foundInRaid: true,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
      {
        objectiveId: "obj-handover",
        conditionId: "c-handover",
        rootConditionId: "c-handover",
        taskId: "q-shortage",
        map: null,
        taskType: "HandoverItem",
        targetTaskId: null,
        conditionText: "Hand over 3 Salewa",
        requiredCount: 3,
        requiredItems: [
          {
            targetItemTpls: [SALEWA_TPL],
            targetItemLabels: ["Salewa first aid kit"],
            quantity: 3,
            foundInRaid: true,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 1,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);

    const tree: TaskTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "items-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, taskCount: 1, leafCount: 2, unresolvedLeafCount: 0 },
      traders: [{ traderId: THERAPIST_ID, name: "Therapist", tasks: [qPaired] }],
    };

    const index = buildTaskIndex(tree, null);
    // 1 Salewa already handed over, 1 FIR Salewa currently in stash
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-shortage",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [
          {
            objectiveId: "obj-handover",
            conditionId: "c-handover",
            state: ObjectiveProgressState.InProgress,
            progress: { current: 1, required: 3, percent: 33 },
            quantity: null,
          },
        ],
      },
    ]);
    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: SALEWA_TPL, count: 1, foundInRaid: true },
    ];

    const result = buildItemAllocations(index, statusMaps, stash, null);
    expect(result.itemGroups).toHaveLength(1);
    const salewa = result.itemGroups[0];
    // Total task need = max(3, 3) = 3; minus 1 handed over = 2 remaining (NOT 6!)
    expect(salewa.totalNeeded).toBe(2);
    expect(salewa.allocatedTotal).toBe(1);
    expect(salewa.shortageTotal).toBe(1);
  });

  it("allocates stash by priority Active -> Available -> Locked -> Hideout and preserves FIR stacks", () => {
    const qLockedNonFir = makeItemTask("q-locked-nonfir", "Locked Non-FIR", [
      {
        objectiveId: "o1",
        conditionId: "c1",
        rootConditionId: "c1",
        taskId: "q-locked-nonfir",
        map: null,
        taskType: "HandoverItem",
        targetTaskId: null,
        conditionText: "Hand over 1 Gas Analyzer",
        requiredCount: 1,
        requiredItems: [
          {
            targetItemTpls: [GASAN_TPL],
            targetItemLabels: ["Gas analyzer"],
            quantity: 1,
            foundInRaid: false,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);

    const qActiveNonFir = makeItemTask("q-active-nonfir", "Active Non-FIR", [
      {
        objectiveId: "o2",
        conditionId: "c2",
        rootConditionId: "c2",
        taskId: "q-active-nonfir",
        map: null,
        taskType: "HandoverItem",
        targetTaskId: null,
        conditionText: "Hand over 1 Gas Analyzer",
        requiredCount: 1,
        requiredItems: [
          {
            targetItemTpls: [GASAN_TPL],
            targetItemLabels: ["Gas analyzer"],
            quantity: 1,
            foundInRaid: false,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);

    const qActiveFir = makeItemTask("q-active-fir", "Active FIR", [
      {
        objectiveId: "o3",
        conditionId: "c3",
        rootConditionId: "c3",
        taskId: "q-active-fir",
        map: null,
        taskType: "HandoverItem",
        targetTaskId: null,
        conditionText: "Hand over 1 FIR Gas Analyzer",
        requiredCount: 1,
        requiredItems: [
          {
            targetItemTpls: [GASAN_TPL],
            targetItemLabels: ["Gas analyzer"],
            quantity: 1,
            foundInRaid: true,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);

    const qAvailFir = makeItemTask("q-avail-fir", "Available FIR", [
      {
        objectiveId: "o4",
        conditionId: "c4",
        rootConditionId: "c4",
        taskId: "q-avail-fir",
        map: null,
        taskType: "HandoverItem",
        targetTaskId: null,
        conditionText: "Hand over 1 FIR Gas Analyzer",
        requiredCount: 1,
        requiredItems: [
          {
            targetItemTpls: [GASAN_TPL],
            targetItemLabels: ["Gas analyzer"],
            quantity: 1,
            foundInRaid: true,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);

    const tree: TaskTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "prio-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, taskCount: 4, leafCount: 4, unresolvedLeafCount: 0 },
      traders: [
        {
          traderId: THERAPIST_ID,
          name: "Therapist",
          tasks: [qLockedNonFir, qActiveNonFir, qActiveFir, qAvailFir],
        },
      ],
    };

    const index = buildTaskIndex(tree, null);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-active-nonfir",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-active-fir",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-avail-fir",
        status: TaskStatus.AvailableForStart,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-locked-nonfir",
        status: TaskStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    // Stash: 1 non-FIR + 2 FIR Gas Analyzers = 3 total
    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: GASAN_TPL, count: 1, foundInRaid: false },
      { templateId: GASAN_TPL, count: 2, foundInRaid: true },
    ];

    const hideout: HideoutProgressResponseDto = {
      apiVersion: "1.0.0",
      hideoutVersion: "h1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      profile: { profileId: "p1", nickname: "Nyx", side: "Usec", level: 15 },
      areas: [
        {
          type: 1,
          name: "Intelligence Center",
          currentLevel: 0,
          maxLevel: 3,
          progress01: 0,
          isConstructing: false,
          currentStageDescription: "",
          nextStage: null,
          upcomingStages: [
            {
              level: 1,
              description: "Level 1",
              requirements: [
                {
                  kind: "Item",
                  display: "Gas analyzer",
                  required: 1,
                  current: 1,
                  isMet: true,
                  requiresFoundInRaid: false,
                  templateId: GASAN_TPL,
                },
              ],
            },
          ],
        },
      ],
    };

    const res = buildItemAllocations(index, statusMaps, stash, hideout);
    const group = res.itemGroups[0];
    expect(group.totalNeeded).toBe(5);
    expect(group.allocatedTotal).toBe(3);
    expect(group.shortageTotal).toBe(2);

    const cActiveFir = group.commitments.find((c) => c.taskId === "q-active-fir")!;
    const cActiveNonFir = group.commitments.find((c) => c.taskId === "q-active-nonfir")!;
    const cAvailFir = group.commitments.find((c) => c.taskId === "q-avail-fir")!;
    const cLocked = group.commitments.find((c) => c.taskId === "q-locked-nonfir")!;
    const cHideout = group.commitments.find((c) => c.source === "hideout")!;

    // Active FIR gets 1 FIR, Active Non-FIR gets the 1 Non-FIR (preserving the 2nd FIR!),
    // Available FIR gets the 2nd FIR! Locked and Hideout get 0 (shortage).
    expect(cActiveFir.allocatedFromStash).toBe(1);
    expect(cActiveNonFir.allocatedFromStash).toBe(1);
    expect(cAvailFir.allocatedFromStash).toBe(1);
    expect(cLocked.allocatedFromStash).toBe(0);
    expect(cHideout.allocatedFromStash).toBe(0);
  });

  it("matches dogtag level qualifiers and classifies currencies cleanly", () => {
    const qMoneyAndTags = makeItemTask("q-tags", "Tags & Cash", [
      {
        objectiveId: "o-cash",
        conditionId: "c-cash",
        rootConditionId: "c-cash",
        taskId: "q-tags",
        map: null,
        taskType: "HandoverItem",
        targetTaskId: null,
        conditionText: "Hand over 50000 Roubles",
        requiredCount: 50000,
        requiredItems: [
          {
            targetItemTpls: [ROUBLES_TPL],
            targetItemLabels: ["Roubles"],
            quantity: 50000,
            foundInRaid: false,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
      {
        objectiveId: "o-tags",
        conditionId: "c-tags",
        rootConditionId: "c-tags",
        taskId: "q-tags",
        map: null,
        taskType: "HandoverItem",
        targetTaskId: null,
        conditionText: "Hand over 2 Lv 15+ dogtags",
        requiredCount: 2,
        requiredItems: [
          {
            targetItemTpls: [DOGTAG_TPL],
            targetItemLabels: ["BEAR Dogtag"],
            quantity: 2,
            foundInRaid: true,
            targetMatch: "AnyOf",
            dogtagLevel: 15,
          },
        ],
        completionState: "Unknown",
        conditionIndex: 1,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);

    const meta: RaidBoardMetaDto = {
      modVersion: "4.1.0",
      indexVersion: "tag-1",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorTaskId: "collector",
      traders: [
        { traderId: THERAPIST_ID, name: "Therapist", slug: "therapist", order: 1, avatarUrl: null },
      ],
      maps: [],
      specialItemTpls: [],
    };
    const tree: TaskTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "tag-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, taskCount: 1, leafCount: 2, unresolvedLeafCount: 0 },
      traders: [{ traderId: THERAPIST_ID, name: "Therapist", tasks: [qMoneyAndTags] }],
    };

    const index = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-tags", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
    ]);
    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: ROUBLES_TPL, count: 120000, foundInRaid: false },
      { templateId: DOGTAG_TPL, count: 3, foundInRaid: true, dogtagLevel: 8 }, // Too low!
      { templateId: DOGTAG_TPL, count: 1, foundInRaid: true, dogtagLevel: 22 }, // Qualifies!
    ];

    const res = buildItemAllocations(index, statusMaps, stash, null);
    expect(res.currencyGroups).toHaveLength(1);
    expect(res.currencyGroups[0].shortageTotal).toBe(0);

    expect(res.itemGroups).toHaveLength(1);
    expect(res.itemGroups[0].inStashTotal).toBe(1);
    expect(res.itemGroups[0].allocatedTotal).toBe(1);
    expect(res.itemGroups[0].shortageTotal).toBe(1);
  });

  it("shifts contended FIR allocation between quests_first and hideout_first priority modes and marks isContended", () => {
    const ledxTpl = "5c0530ee86f774697952d952";
    const qCrisis = makeItemTask("q-private-clinic", "Private Clinic", [
      {
        objectiveId: "o-ledx",
        conditionId: "c-ledx",
        rootConditionId: "c-ledx",
        taskId: "q-private-clinic",
        map: null,
        taskType: "HandoverItem",
        targetTaskId: null,
        conditionText: "Hand over 1 FIR LEDX",
        requiredCount: 1,
        requiredItems: [
          {
            targetItemTpls: [ledxTpl],
            targetItemLabels: ["LEDX Skin Transilluminator"],
            quantity: 1,
            foundInRaid: true,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);

    const tree: TaskTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "contend-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, taskCount: 1, leafCount: 1, unresolvedLeafCount: 0 },
      traders: [{ traderId: THERAPIST_ID, name: "Therapist", tasks: [qCrisis] }],
    };
    const index = buildTaskIndex(tree, null);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-private-clinic",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const hideout: HideoutProgressResponseDto = {
      apiVersion: "1.0.0",
      hideoutVersion: "h-contend",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      profile: { profileId: "p1", nickname: "Nyx", side: "Usec", level: 25 },
      areas: [
        {
          type: 7,
          name: "Medstation",
          currentLevel: 2,
          maxLevel: 3,
          progress01: 0,
          isConstructing: false,
          currentStageDescription: "",
          nextStage: null,
          upcomingStages: [
            {
              level: 3,
              description: "Level 3",
              requirements: [
                {
                  kind: "Item",
                  display: "LEDX Skin Transilluminator",
                  required: 1,
                  current: 1,
                  isMet: true,
                  requiresFoundInRaid: true,
                  templateId: ledxTpl,
                },
              ],
            },
          ],
        },
      ],
    };

    // Only 1 FIR LEDX in stash, needed by both 1x Active Quest and 1x Hideout Lv.3
    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: ledxTpl, count: 1, foundInRaid: true },
    ];

    const questsFirst = buildItemAllocations(index, statusMaps, stash, hideout, {
      priorityMode: "tasks_first",
    });
    const qGroup = questsFirst.itemGroups[0];
    expect(qGroup.isContended).toBe(true);
    expect(qGroup.taskNeeded).toBe(1);
    expect(qGroup.hideoutNeeded).toBe(1);
    expect(qGroup.shortageTotal).toBe(1);
    expect(qGroup.commitments.find((c) => c.source === "task")!.allocatedFromStash).toBe(1);
    expect(qGroup.commitments.find((c) => c.source === "hideout")!.allocatedFromStash).toBe(0);

    const hideoutFirst = buildItemAllocations(index, statusMaps, stash, hideout, {
      priorityMode: "hideout_first",
    });
    const hGroup = hideoutFirst.itemGroups[0];
    expect(hGroup.isContended).toBe(true);
    expect(hGroup.commitments.find((c) => c.source === "hideout")!.allocatedFromStash).toBe(1);
    expect(hGroup.commitments.find((c) => c.source === "task")!.allocatedFromStash).toBe(0);
  });

  it("supports includeRepeatables opt-out and pinnedOnly filtering", () => {
    const qPinned = makeItemTask("q-pinned", "Pinned Quest", [
      {
        objectiveId: "o-pin",
        conditionId: "c-pin",
        rootConditionId: "c-pin",
        taskId: "q-pinned",
        map: null,
        taskType: "HandoverItem",
        targetTaskId: null,
        conditionText: "Hand over 2 Salewa",
        requiredCount: 2,
        requiredItems: [
          {
            targetItemTpls: [SALEWA_TPL],
            targetItemLabels: ["Salewa first aid kit"],
            quantity: 2,
            foundInRaid: true,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);
    const qUnpinned = makeItemTask("q-unpinned", "Unpinned Quest", [
      {
        objectiveId: "o-unpin",
        conditionId: "c-unpin",
        rootConditionId: "c-unpin",
        taskId: "q-unpinned",
        map: null,
        taskType: "HandoverItem",
        targetTaskId: null,
        conditionText: "Hand over 1 Gas Analyzer",
        requiredCount: 1,
        requiredItems: [
          {
            targetItemTpls: [GASAN_TPL],
            targetItemLabels: ["Gas analyzer"],
            quantity: 1,
            foundInRaid: true,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);

    const tree: TaskTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "opts-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, taskCount: 2, leafCount: 2, unresolvedLeafCount: 0 },
      traders: [{ traderId: THERAPIST_ID, name: "Therapist", tasks: [qPinned, qUnpinned] }],
    };
    const index = buildTaskIndex(tree, null);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-pinned",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-unpinned",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const repeatables: RepeatableTaskDto[] = [
      {
        taskId: "rep-daily-items",
        category: "Daily",
        traderId: THERAPIST_ID,
        traderName: "Therapist",
        title: "Daily Meds",
        status: TaskStatus.Started,
        endTimeUnix: null,
        xpReward: 3000,
        rewards: [],
        objectives: [
          {
            objectiveId: "rep-o-salewa",
            conditionId: "rep-c-salewa",
            conditionType: "HandoverItem",
            text: "Hand over 1 Salewa",
            map: null,
            requiredCount: 1,
            currentCount: 0,
            state: ObjectiveProgressState.InProgress,
            requiredItems: [
              {
                targetItemTpls: [SALEWA_TPL],
                targetItemLabels: ["Salewa first aid kit"],
                quantity: 1,
                foundInRaid: true,
                targetMatch: "AnyOf",
              },
            ],
          },
        ],
      },
    ];

    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: SALEWA_TPL, count: 2, foundInRaid: true },
    ];

    // includeRepeatables: true (default) includes the 1x Salewa repeatable commitment (total 3)
    const withRep = buildItemAllocations(index, statusMaps, stash, null, {
      includeRepeatables: true,
      repeatableTasks: repeatables,
    });
    const salewaWithRep = withRep.itemGroups.find((g) => g.targetItemTpls.includes(SALEWA_TPL))!;
    expect(salewaWithRep.totalNeeded).toBe(3);
    expect(salewaWithRep.commitments.some((c) => c.isRepeatable)).toBe(true);

    // includeRepeatables: false excludes repeatable task demand (total 2)
    const withoutRep = buildItemAllocations(index, statusMaps, stash, null, {
      includeRepeatables: false,
      repeatableTasks: repeatables,
    });
    const salewaWithoutRep = withoutRep.itemGroups.find((g) =>
      g.targetItemTpls.includes(SALEWA_TPL)
    )!;
    expect(salewaWithoutRep.totalNeeded).toBe(2);
    expect(salewaWithoutRep.commitments.some((c) => c.isRepeatable)).toBe(false);

    // pinnedOnly: true filters out q-unpinned and unpinned repeatables
    const pinnedOnly = buildItemAllocations(index, statusMaps, stash, null, {
      pinnedOnly: true,
      pinnedTaskIds: new Set(["q-pinned"]),
      includeRepeatables: true,
      repeatableTasks: repeatables,
    });
    expect(pinnedOnly.itemGroups).toHaveLength(1);
    expect(pinnedOnly.itemGroups[0].targetItemTpls).toEqual([SALEWA_TPL]);
    expect(pinnedOnly.itemGroups[0].totalNeeded).toBe(2);
  });

  it("computes Gunsmith readiness (ready, partial, missing) across weapon, parts, and categoryCounts", () => {
    const weaponTpl = "tpl-mp133";
    const partTpl = "tpl-gk02";
    const catId = "cat-tactical";

    const gunsmithEntry = {
      objectives: [
        {
          objectiveId: "obj-gs-1",
          conditionId: "c-gs-1",
          rootConditionId: "c-gs-1",
          taskId: "q-gs-1",
          map: null,
          taskType: "WeaponAssembly",
          targetTaskId: null,
          conditionText: "Modify MP-133",
          requiredCount: 1,
          requiredItems: null,
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
          weaponAssembly: {
            targetItemTpls: [weaponTpl],
            containsItemTpls: [partTpl],
            requiredCategoryIds: [catId],
            durability: null,
            ergonomics: null,
            recoil: null,
            magazineCapacity: null,
            weight: null,
            width: null,
            height: null,
            baseAccuracy: null,
            effectiveDistance: null,
            muzzleVelocity: null,
            emptyTacticalSlot: null,
          },
        },
      ],
    };

    // Missing: nothing in stash or categoryCounts
    const missing = computeGunsmithReadiness(gunsmithEntry, [], {});
    expect(missing.status).toBe("missing");
    expect(missing.ownedCount).toBe(0);
    expect(missing.totalChecks).toBe(3);
    expect(missing.weaponOwned).toBe(false);

    // Partial: weapon owned + category owned, but required part missing
    const catPartial: Record<string, RequiredItemCategoryCountDto> = {
      [catId]: { total: 2, fir: 1 },
    };
    const partial = computeGunsmithReadiness(
      gunsmithEntry,
      [{ templateId: weaponTpl, count: 1, foundInRaid: false }],
      catPartial
    );
    expect(partial.status).toBe("partial");
    expect(partial.ownedCount).toBe(2);
    expect(partial.totalChecks).toBe(3);
    expect(partial.weaponOwned).toBe(true);
    expect(partial.partOwnedByTpl[partTpl]).toBe(0);
    expect(partial.categoryOwnedById[catId]).toBe(2);

    // Ready: weapon + part + category all satisfied
    const ready = computeGunsmithReadiness(
      gunsmithEntry,
      [
        { templateId: weaponTpl, count: 1, foundInRaid: false },
        { templateId: partTpl, count: 1, foundInRaid: false },
      ],
      catPartial
    );
    expect(ready.status).toBe("ready");
    expect(ready.ownedCount).toBe(3);
    expect(ready.totalChecks).toBe(3);
    expect(ready.weaponOwned).toBe(true);
    expect(ready.partOwnedByTpl[partTpl]).toBe(1);
    expect(ready.categoryOwnedById[catId]).toBe(2);
  });

  it("supports sourceFilter, nextHideoutStageOnly, pinnedHideoutTargets, and hideout metadata on commitments", () => {
    const wiresTpl = "5c06779c86f77426e00dd782";
    const boltsTpl = "57347c5b245977448d35f6e1";

    const qSalewa = makeItemTask("q-salewa", "Medical Prep", [
      {
        objectiveId: "o-sal",
        conditionId: "c-sal",
        rootConditionId: "c-sal",
        taskId: "q-salewa",
        map: null,
        taskType: "HandoverItem",
        targetTaskId: null,
        conditionText: "Hand over 2 Salewa",
        requiredCount: 2,
        requiredItems: [
          {
            targetItemTpls: [SALEWA_TPL],
            targetItemLabels: ["Salewa first aid kit"],
            quantity: 2,
            foundInRaid: true,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);

    const tree: TaskTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "filters-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, taskCount: 1, leafCount: 1, unresolvedLeafCount: 0 },
      traders: [{ traderId: THERAPIST_ID, name: "Therapist", tasks: [qSalewa] }],
    };
    const index = buildTaskIndex(tree, null);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-salewa",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const hideout: HideoutProgressResponseDto = {
      apiVersion: "1.0.0",
      hideoutVersion: "h-filters",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      profile: { profileId: "p1", nickname: "Nyx", side: "Usec", level: 10 },
      areas: [
        {
          type: 10,
          name: "Workbench",
          currentLevel: 0,
          maxLevel: 3,
          progress01: 0,
          isConstructing: false,
          currentStageDescription: "",
          nextStage: null,
          upcomingStages: [
            {
              level: 1,
              description: "Lv 1",
              requirements: [
                {
                  kind: "Item",
                  display: "Bolts",
                  required: 2,
                  current: 0,
                  isMet: false,
                  requiresFoundInRaid: false,
                  templateId: boltsTpl,
                },
              ],
            },
            {
              level: 2,
              description: "Lv 2",
              requirements: [
                {
                  kind: "Item",
                  display: "Wires",
                  required: 4,
                  current: 0,
                  isMet: false,
                  requiresFoundInRaid: true,
                  templateId: wiresTpl,
                },
              ],
            },
          ],
        },
      ],
    };

    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: boltsTpl, count: 1, foundInRaid: false },
    ];

    // sourceFilter: "hideout" skips tasks and populates hideoutAreaType/hideoutStageLevel
    const hideoutOnly = buildItemAllocations(index, statusMaps, stash, hideout, {
      sourceFilter: "hideout",
    });
    expect(hideoutOnly.groups.some((g) => g.hasTaskSource)).toBe(false);
    expect(hideoutOnly.groups).toHaveLength(2);
    const boltsCommit = hideoutOnly.groups.find((g) => g.targetItemTpls.includes(boltsTpl))!
      .commitments[0];
    expect(boltsCommit.hideoutAreaType).toBe(10);
    expect(boltsCommit.hideoutStageLevel).toBe(1);
    expect(boltsCommit.isNextHideoutStage).toBe(true);

    // sourceFilter: "tasks" skips hideout commitments
    const questsOnly = buildItemAllocations(index, statusMaps, stash, hideout, {
      sourceFilter: "tasks",
    });
    expect(questsOnly.groups.some((g) => g.hasHideoutSource)).toBe(false);
    expect(questsOnly.groups).toHaveLength(1);
    expect(questsOnly.groups[0].targetItemTpls).toEqual([SALEWA_TPL]);

    // nextHideoutStageOnly: true keeps only stageIdx === 0 (Lv 1 Bolts, excludes Lv 2 Wires)
    const nextOnly = buildItemAllocations(index, statusMaps, stash, hideout, {
      sourceFilter: "hideout",
      nextHideoutStageOnly: true,
    });
    expect(nextOnly.groups).toHaveLength(1);
    expect(nextOnly.groups[0].targetItemTpls).toEqual([boltsTpl]);

    // pinnedOnly: true filters tasks by pinnedTaskIds AND hideout stages by pinnedHideoutTargets
    const pinnedMixed = buildItemAllocations(index, statusMaps, stash, hideout, {
      pinnedOnly: true,
      pinnedTaskIds: new Set(),
      pinnedHideoutTargets: new Set(["10:2"]),
    });
    expect(pinnedMixed.groups).toHaveLength(1);
    expect(pinnedMixed.groups[0].targetItemTpls).toEqual([wiresTpl]);
    expect(pinnedMixed.groups[0].commitments[0].hideoutStageLevel).toBe(2);

    // sourceFilter: "all" + nextHideoutStageOnly: true keeps tasks + Lv.1 hideout stage only
    const allNextOnly = buildItemAllocations(index, statusMaps, stash, hideout, {
      sourceFilter: "all",
      nextHideoutStageOnly: true,
    });
    expect(allNextOnly.groups.some((g) => g.targetItemTpls.includes(SALEWA_TPL))).toBe(true);
    expect(allNextOnly.groups.some((g) => g.targetItemTpls.includes(boltsTpl))).toBe(true);
    expect(allNextOnly.groups.some((g) => g.targetItemTpls.includes(wiresTpl))).toBe(false);

    // pinnedOnly: true without pinnedHideoutTargets excludes all hideout commitments
    const pinnedNoHideout = buildItemAllocations(index, statusMaps, stash, hideout, {
      pinnedOnly: true,
      pinnedTaskIds: new Set(["q-salewa"]),
    });
    expect(pinnedNoHideout.groups).toHaveLength(1);
    expect(pinnedNoHideout.groups[0].hasHideoutSource).toBe(false);
    expect(pinnedNoHideout.groups[0].targetItemTpls).toEqual([SALEWA_TPL]);

    // Constructing stage 0 zeros remainingNeeded for Lv.1 while preserving Lv.2 when nextHideoutStageOnly is false,
    // and nextStage fallback works when upcomingStages is empty
    const constructingHideout: HideoutProgressResponseDto = {
      ...hideout,
      areas: [
        {
          ...hideout.areas[0],
          isConstructing: true,
        },
        {
          type: 5,
          name: "Heating",
          currentLevel: 0,
          maxLevel: 2,
          progress01: 0,
          isConstructing: false,
          currentStageDescription: "",
          nextStage: {
            level: 1,
            description: "Heating Lv1",
            requirements: [
              {
                kind: "Item",
                display: "Salewa first aid kit",
                required: 1,
                current: 0,
                isMet: false,
                requiresFoundInRaid: false,
                templateId: SALEWA_TPL,
              },
            ],
          },
          upcomingStages: [],
        },
      ],
    };
    const constructingRes = buildItemAllocations(index, statusMaps, stash, constructingHideout, {
      sourceFilter: "all",
    });
    const boltsGroup = constructingRes.groups.find((g) => g.targetItemTpls.includes(boltsTpl))!;
    expect(boltsGroup.totalNeeded).toBe(0);
    expect(boltsGroup.commitments[0].alreadyHandedOver).toBe(2);
    expect(constructingRes.groups.some((g) => g.targetItemTpls.includes(wiresTpl))).toBe(true);

    // Shared Salewa group combines Quest (2 FIR) + Heating Lv.1 (1 non-FIR)
    const sharedSalewa = constructingRes.groups.find((g) => g.targetItemTpls.includes(SALEWA_TPL))!;
    expect(sharedSalewa.hasTaskSource).toBe(true);
    expect(sharedSalewa.hasHideoutSource).toBe(true);
    expect(sharedSalewa.taskNeeded).toBe(2);
    expect(sharedSalewa.hideoutNeeded).toBe(1);
  });

  it("allocates unfinished weaponAssembly base weapons and required mod parts as non-FIR demands while keeping requiredCategoryIds bounded", () => {
    const MECHANIC_ID = "5a7c2eca46aef81a7ca2145d";
    const ak74nTpl = "5644bd2b4bdc2d3b4c8b4572";
    const aks74nTpl = "5ab8e9ef86f77406ac3839a0";
    const rk0GripTpl = "59fc127b86f7746a7d3d8492";
    const psoScopeTpl = "57616c112459773cce774d66";
    const donePartTpl = "5a7c14a0e899ef001503ffb7";
    const stockCatId = "55818a594bdc2db9688b456a";

    const gsActive: TaskBranchDto = {
      ...makeItemTask("q-gs-active", "Gunsmith - Part 4", [
        {
          objectiveId: "obj-gs-active",
          conditionId: "c-gs-active",
          rootConditionId: "c-gs-active",
          taskId: "q-gs-active",
          map: null,
          taskType: "WeaponAssembly",
          targetTaskId: null,
          conditionText: "Modify AK-74N",
          requiredCount: 1,
          requiredItems: null,
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
          weaponAssembly: {
            targetItemTpls: [ak74nTpl, aks74nTpl],
            targetItemLabels: ["AK-74N", "AKS-74N"],
            containsItemTpls: [rk0GripTpl, psoScopeTpl],
            containsItemLabels: ["Zenit RK-0", "PSO-1M2-1"],
            requiredCategoryIds: [stockCatId],
            requiredCategoryLabels: ["Stock"],
            durability: { compareMethod: ">=", value: 60 },
            ergonomics: null,
            recoil: null,
            magazineCapacity: null,
            weight: null,
            width: null,
            height: null,
            baseAccuracy: null,
            effectiveDistance: null,
            muzzleVelocity: null,
            emptyTacticalSlot: null,
          },
        },
      ]),
      traderId: MECHANIC_ID,
    };

    const gsLockedSingle: TaskBranchDto = {
      ...makeItemTask("q-gs-locked", "Gunsmith - Part 5", [
        {
          objectiveId: "obj-gs-locked",
          conditionId: "c-gs-locked",
          rootConditionId: "c-gs-locked",
          taskId: "q-gs-locked",
          map: null,
          taskType: "WeaponAssembly",
          targetTaskId: null,
          conditionText: "Modify DVL-10",
          requiredCount: 1,
          requiredItems: null,
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
          weaponAssembly: {
            targetItemTpls: ["tpl-dvl10"],
            targetItemLabels: ["DVL-10"],
            containsItemTpls: [rk0GripTpl],
            containsItemLabels: ["Zenit RK-0"],
            requiredCategoryIds: [],
            durability: null,
            ergonomics: null,
            recoil: null,
            magazineCapacity: null,
            weight: null,
            width: null,
            height: null,
            baseAccuracy: null,
            effectiveDistance: null,
            muzzleVelocity: null,
            emptyTacticalSlot: null,
          },
        },
      ]),
      traderId: MECHANIC_ID,
    };

    const gsDone: TaskBranchDto = {
      ...makeItemTask("q-gs-done", "Gunsmith - Part 1", [
        {
          objectiveId: "obj-gs-done",
          conditionId: "c-gs-done",
          rootConditionId: "c-gs-done",
          taskId: "q-gs-done",
          map: null,
          taskType: "WeaponAssembly",
          targetTaskId: null,
          conditionText: "Modify MP-133",
          requiredCount: 1,
          requiredItems: null,
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
          weaponAssembly: {
            targetItemTpls: ["tpl-mp133"],
            targetItemLabels: ["MP-133"],
            containsItemTpls: [donePartTpl],
            containsItemLabels: ["GK-02"],
            requiredCategoryIds: [],
            durability: null,
            ergonomics: null,
            recoil: null,
            magazineCapacity: null,
            weight: null,
            width: null,
            height: null,
            baseAccuracy: null,
            effectiveDistance: null,
            muzzleVelocity: null,
            emptyTacticalSlot: null,
          },
        },
      ]),
      traderId: MECHANIC_ID,
    };

    const tree: TaskTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "gs-alloc-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, taskCount: 3, leafCount: 3, unresolvedLeafCount: 0 },
      traders: [
        { traderId: MECHANIC_ID, name: "Mechanic", tasks: [gsActive, gsLockedSingle, gsDone] },
      ],
    };
    const index = buildTaskIndex(tree, null);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-gs-active",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-gs-locked",
        status: TaskStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-gs-done",
        status: TaskStatus.Success,
        completedConditionIds: ["c-gs-done"],
        objectives: [],
      },
    ]);

    // Player owns the SECOND base weapon variant (AKS-74N), 1x RK-0 grip, 1x completed GK-02, and an unrelated stock
    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: aks74nTpl, count: 1, foundInRaid: false },
      { templateId: rk0GripTpl, count: 1, foundInRaid: false },
      { templateId: donePartTpl, count: 1, foundInRaid: false },
      { templateId: "tpl-unrelated-stock", count: 1, foundInRaid: false },
    ];

    const alloc = buildItemAllocations(index, statusMaps, stash, null);

    // AnyOf base weapon group preserves both accepted variants (AK-74N + AKS-74N) and satisfies from owned AKS-74N
    const aksGroup = alloc.itemGroups.find((g) => g.targetItemTpls.includes(aks74nTpl));
    expect(aksGroup).toBeDefined();
    expect(aksGroup!.targetItemTpls).toEqual([ak74nTpl, aks74nTpl]);
    expect(aksGroup!.nonFirNeeded).toBe(1);
    expect(aksGroup!.allocatedTotal).toBe(1);
    expect(aksGroup!.shortageTotal).toBe(0);
    expect(evaluateItemKeepVerdict(aks74nTpl, alloc, stash).verdict).toBe("keep");

    // Required mod parts: RK-0 needed by BOTH Part 4 (active) + Part 5 (locked) => total 2 non-FIR, 1 allocated, 1 shortage
    const rk0Group = alloc.itemGroups.find((g) => g.targetItemTpls.includes(rk0GripTpl))!;
    expect(rk0Group.totalNeeded).toBe(2);
    expect(rk0Group.firNeeded).toBe(0);
    expect(rk0Group.nonFirNeeded).toBe(2);
    expect(rk0Group.allocatedTotal).toBe(1);
    expect(rk0Group.shortageTotal).toBe(1);
    expect(evaluateItemKeepVerdict(rk0GripTpl, alloc, stash).verdict).toBe("keep");

    // Missing PSO scope creates non-FIR demand (shortage 1)
    const psoGroup = alloc.itemGroups.find((g) => g.targetItemTpls.includes(psoScopeTpl))!;
    expect(psoGroup.nonFirNeeded).toBe(1);
    expect(psoGroup.shortageTotal).toBe(1);

    // When no variant is owned, AnyOf base weapon group still lists all accepted variants with shortage 1
    const emptyAlloc = buildItemAllocations(index, statusMaps, [], null);
    const emptyBaseGroup = emptyAlloc.itemGroups.find((g) => g.targetItemTpls.includes(ak74nTpl));
    expect(emptyBaseGroup).toBeDefined();
    expect(emptyBaseGroup!.targetItemTpls).toEqual([ak74nTpl, aks74nTpl]);
    expect(emptyBaseGroup!.shortageTotal).toBe(1);

    // Completed Gunsmith task generates zero demand -> GK-02 remains safe_to_sell
    expect(alloc.itemGroups.some((g) => g.targetItemTpls.includes(donePartTpl))).toBe(false);
    expect(evaluateItemKeepVerdict(donePartTpl, alloc, stash).verdict).toBe("safe_to_sell");

    // Category requirements (requiredCategoryIds) never lock unrelated items in allocation
    expect(alloc.itemGroups.some((g) => g.targetItemTpls.includes(stockCatId))).toBe(false);
    expect(evaluateItemKeepVerdict("tpl-unrelated-stock", alloc, stash).verdict).toBe(
      "safe_to_sell"
    );
  });

  it("allocates roubles across multiple Hideout upgrades from a 1,000,000 rouble stash", () => {
    const hideout = makeHideoutSnapshot({
      areas: [
        { type: 1, name: "Ventilation", cost: 100_000 },
        { type: 2, name: "Security", cost: 47_000 },
      ].map(({ type, name, cost }) =>
        makeHideoutArea({
          type,
          name,
          maxLevel: 1,
          upcomingStages: [
            {
              level: 1,
              description: "Level 1",
              requirements: [
                {
                  kind: "Item",
                  display: "Roubles",
                  required: cost,
                  current: 1_000_000,
                  isMet: true,
                  requiresFoundInRaid: false,
                  templateId: ROUBLES_TPL,
                },
              ],
            },
          ],
        })
      ),
    });

    const { built } = makeTestIndex([]);
    const { currencyGroups } = buildItemAllocations(
      built,
      null,
      [{ templateId: ROUBLES_TPL, count: 1_000_000, foundInRaid: false }],
      hideout
    );

    expect(currencyGroups).toHaveLength(1);
    expect(currencyGroups[0]).toMatchObject({
      isCurrency: true,
      inStashTotal: 1_000_000,
      hideoutNeeded: 147_000,
      totalNeeded: 147_000,
      allocatedTotal: 147_000,
      shortageTotal: 0,
    });
  });

  it("exposes baseWeaponEquipped and partEquippedByTpl on GunsmithReadinessResult", () => {
    const mp133Tpl = "54491c4f4bdc2db1078b456c";
    const gripTpl = "5a7c147ce899ef001503ffb5";
    const muzzleTpl = "5a7c14a0e899ef001503ffb7";
    const stockCatId = "55818a594bdc2db9688b456a";

    const entry: Pick<GunsmithTaskEntry, "objectives"> = {
      objectives: [
        makeObjective({
          objectiveId: "obj-gs",
          conditionId: "c-gs",
          taskId: "gs-test",
          taskType: "WeaponAssembly",
          conditionText: "Modify MP-133",
          weaponAssembly: makeWeaponAssembly({
            targetItemTpls: [mp133Tpl],
            targetItemLabels: ["MP-133 12ga"],
            containsItemTpls: [gripTpl, muzzleTpl],
            containsItemLabels: ["Custom Grip", "Remington Tactical Choke"],
            requiredCategoryIds: [stockCatId],
            requiredCategoryLabels: ["Stock"],
          }),
        }),
      ],
    };

    const stacks: RequiredItemInventoryStackDto[] = [
      { templateId: mp133Tpl, count: 1, foundInRaid: false, equippedCount: 1 },
      { templateId: gripTpl, count: 1, foundInRaid: false, equippedCount: 1 },
      { templateId: gripTpl, count: 1, foundInRaid: true, equippedCount: 0 },
    ];
    const categoryCounts: Record<string, RequiredItemCategoryCountDto> = {
      [stockCatId]: { total: 1, fir: 0 },
    };

    const readiness = computeGunsmithReadiness(entry, stacks, categoryCounts);
    expect(readiness.status).toBe("partial");
    expect(readiness.weaponOwned).toBe(true);
    expect(readiness.baseWeaponEquipped).toBe(1);
    expect(readiness.partOwnedByTpl).toEqual({
      [mp133Tpl]: 1,
      [gripTpl]: 2,
      [muzzleTpl]: 0,
    });
    expect(readiness.partEquippedByTpl).toEqual({
      [mp133Tpl]: 1,
      [gripTpl]: 1,
      [muzzleTpl]: 0,
    });
    expect(readiness.items).toEqual([
      { kind: "baseWeapon", tpl: mp133Tpl, requiredCount: 1, ownedCount: 1, equippedCount: 1 },
      { kind: "part", tpl: gripTpl, requiredCount: 1, ownedCount: 2, equippedCount: 1 },
      { kind: "part", tpl: muzzleTpl, requiredCount: 1, ownedCount: 0, equippedCount: 0 },
    ]);
  });

  it("rebalances AnyOf {X|Y} + {X} via augmenting paths, ignores Failed tasks, and tracks twin Gunsmith mounts & sequential duplicate spec rows", () => {
    const itemX = "tpl-item-x";
    const itemY = "tpl-item-y";
    const twinMount = "tpl-twin-mount";
    const baseGunA = "tpl-gun-a";
    const baseGunB = "tpl-gun-b";
    const tacCatId = "cat-tactical-device";

    const qAny = makeTask({
      taskId: "q-any-xy",
      title: "Any X or Y",
      traderId: TEST_TRADER_IDS.PRAPOR,
      objectives: [makeHandoverObjective("q-any-xy", 0, [itemX, itemY], ["Item X", "Item Y"], 1)],
    });
    const qExact = makeTask({
      taskId: "q-exact-x",
      title: "Exact X",
      traderId: TEST_TRADER_IDS.THERAPIST,
      objectives: [makeHandoverObjective("q-exact-x", 0, [itemX], ["Item X"], 1)],
    });
    const qFailed = makeTask({
      taskId: "q-failed",
      title: "Failed Task",
      traderId: TEST_TRADER_IDS.SKIER,
      objectives: [makeHandoverObjective("q-failed", 0, [itemY], ["Item Y"], 5)],
    });
    const qTwinGunsmith = makeTask({
      taskId: "q-gs-twin",
      title: "Gunsmith Twin",
      traderId: TEST_TRADER_IDS.MECHANIC,
      objectives: [
        makeObjective({
          objectiveId: "o-gs-1",
          conditionId: "c-gs-1",
          taskId: "q-gs-twin",
          taskType: "WeaponAssembly",
          conditionText: "Assemble Gun A with 2x Twin Mount",
          weaponAssembly: makeWeaponAssembly({
            targetItemTpls: [baseGunA],
            targetItemLabels: ["Gun A"],
            containsItemTpls: [twinMount, twinMount],
            containsItemLabels: ["Twin Mount", "Twin Mount"],
            requiredCategoryIds: [tacCatId, tacCatId],
            requiredCategoryLabels: ["Tactical device", "Tactical device"],
          }),
        }),
        makeObjective({
          objectiveId: "o-gs-2",
          conditionId: "c-gs-2",
          taskId: "q-gs-twin",
          taskType: "WeaponAssembly",
          conditionText: "Assemble Gun B",
          conditionIndex: 1,
          weaponAssembly: makeWeaponAssembly({
            targetItemTpls: [baseGunB],
            targetItemLabels: ["Gun B"],
          }),
        }),
      ],
    });

    const { built } = makeTestIndex([qAny, qExact, qFailed, qTwinGunsmith]);
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-any-xy", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      {
        taskId: "q-exact-x",
        status: TaskStatus.AvailableForStart,
        completedConditionIds: [],
        objectives: [],
      },
      { taskId: "q-failed", status: TaskStatus.Fail, completedConditionIds: [], objectives: [] },
      {
        taskId: "q-gs-twin",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: itemX, count: 1, foundInRaid: true },
      { templateId: itemY, count: 1, foundInRaid: true },
      { templateId: baseGunA, count: 1, foundInRaid: false },
      { templateId: twinMount, count: 1, foundInRaid: false },
    ];
    const categoryCounts = { [tacCatId]: { total: 1, fir: 0 } };

    const alloc = buildItemAllocations(built, statusMaps, stash, null);
    const xyGroup = alloc.itemGroups.find((g) => g.key.includes(itemY))!;
    const xGroup = alloc.itemGroups.find(
      (g) => g.targetItemTpls.length === 1 && g.targetItemTpls[0] === itemX
    )!;
    expect(xyGroup.shortageTotal).toBe(0);
    expect(xGroup.shortageTotal).toBe(0);
    expect(alloc.itemGroups.some((g) => g.commitments.some((c) => c.taskId === "q-failed"))).toBe(
      false
    );

    const mountGroup = alloc.itemGroups.find((g) => g.targetItemTpls.includes(twinMount))!;
    expect(mountGroup.totalNeeded).toBe(2);
    expect(mountGroup.shortageTotal).toBe(1);

    const gsReadiness = evaluateGunsmithTaskReadiness(qTwinGunsmith, stash, categoryCounts);
    expect(gsReadiness?.status).toBe("partial");
    expect(gsReadiness?.weaponOwned).toBe(false);
    expect(gsReadiness?.totalChecks).toBe(6);
    expect(gsReadiness?.ownedCount).toBe(3);

    const spec = qTwinGunsmith.objectives[0].weaponAssembly!;
    const rowEval = evaluateGunsmithSpecPartRows(spec, stash, categoryCounts);
    expect(rowEval.partRows.map((r) => [r.allocatedCount, r.requiredCount, r.satisfied])).toEqual([
      [1, 1, true],
      [0, 1, false],
    ]);
    expect(
      rowEval.categoryRows.map((r) => [r.allocatedCount, r.requiredCount, r.satisfied])
    ).toEqual([
      [1, 1, true],
      [0, 1, false],
    ]);
  });

  it("uses Math.max for reusable tools across pinned crafts and skips already-paid constructing Hideout stages while preserving pinned later stages", () => {
    const toolTpl = "tpl-leatherman";
    const stage3Tpl = "tpl-military-filter";
    const { built } = makeTestIndex([]);
    const statusMaps = buildLiveStatusMaps([]);

    const hideout = makeHideoutSnapshot({
      areas: [
        makeHideoutArea({
          type: 10,
          name: "Workbench",
          currentLevel: 1,
          maxLevel: 3,
          isConstructing: true,
          upcomingStages: [
            {
              level: 2,
              description: "Constructing Lv.2",
              requirements: [
                {
                  kind: "Item",
                  display: "Paid Lv.2 Item",
                  required: 2,
                  current: 2,
                  isMet: true,
                  requiresFoundInRaid: false,
                  templateId: "tpl-lv2-paid",
                },
              ],
            },
            {
              level: 3,
              description: "Upcoming Lv.3",
              requirements: [
                {
                  kind: "Item",
                  display: "Military power filter",
                  required: 2,
                  current: 0,
                  isMet: false,
                  requiresFoundInRaid: false,
                  templateId: stage3Tpl,
                },
              ],
            },
          ],
        }),
      ],
      craftRecipes: [
        {
          recipeId: "craft-1",
          areaType: 10,
          areaName: "Workbench",
          requiredAreaLevel: 1,
          endProductTpl: "tpl-out-1",
          endProductLabel: "Craft Out 1",
          count: 1,
          productionTimeSeconds: 1800,
          requiredTaskIds: [],
          ingredients: [
            {
              templateId: toolTpl,
              label: "Leatherman Multitool",
              count: 1,
              requiresFoundInRaid: false,
              inStashCount: 1,
              isTool: true,
            },
          ],
        },
        {
          recipeId: "craft-2",
          areaType: 10,
          areaName: "Workbench",
          requiredAreaLevel: 1,
          endProductTpl: "tpl-out-2",
          endProductLabel: "Craft Out 2",
          count: 1,
          productionTimeSeconds: 1800,
          requiredTaskIds: [],
          ingredients: [
            {
              templateId: toolTpl,
              label: "Leatherman Multitool",
              count: 1,
              requiresFoundInRaid: false,
              inStashCount: 1,
              isTool: true,
            },
          ],
        },
      ],
    });

    const pinnedCraftIds = new Set(["craft-1", "craft-2"]);
    const pinnedHideoutTargets = new Set(["10:3"]);

    const alloc = buildItemAllocations(built, statusMaps, [], hideout, {
      pinnedCraftIds,
      pinnedHideoutTargets,
    });

    expect(alloc.itemGroups.find((g) => g.targetItemTpls.includes(toolTpl))?.totalNeeded).toBe(1);
    expect(
      alloc.itemGroups.find((g) => g.targetItemTpls.includes("tpl-lv2-paid"))?.totalNeeded ?? 0
    ).toBe(0);
    expect(alloc.itemGroups.find((g) => g.targetItemTpls.includes(stage3Tpl))?.totalNeeded).toBe(2);

    // Pre-filtered upcomingStages starting at level 3 while isConstructing=true must still keep level 3 demand
    const prefilteredHideout = makeHideoutSnapshot({
      ...hideout,
      areas: [{ ...hideout.areas[0], upcomingStages: [hideout.areas[0].upcomingStages[1]] }],
    });
    const scopedAlloc = buildItemAllocations(built, statusMaps, [], prefilteredHideout, {
      pinnedOnly: true,
      pinnedHideoutTargets,
    });
    expect(
      scopedAlloc.itemGroups.find((g) => g.targetItemTpls.includes(stage3Tpl))?.totalNeeded
    ).toBe(2);
  });

  it("collects active Storyline item requirements with partial progress and marks Story+Task and Story+Hideout contention", () => {
    const blueFoldersTpl = "65815f0e647e3d7246384e14";
    const bitcoinTpl = "59faff1d86f7746c51718c9c";
    const toolsetTpl = "590c2e1186f77425357b6124";

    const { storyIndex, storyStatus } = makeStoryFixture({
      storyIndex: {
        chapters: [
          {
            chapterId: "tour",
            order: 1,
            name: "Tour",
            description: "Done",
            noteCount: 0,
            failPointCount: 0,
            majorEvidenceIds: [],
            steps: [
              makeStoryStep({
                stepId: "step-tour-done",
                chapterId: "tour",
                objectives: [
                  {
                    conditionId: "cond-tour-toolset",
                    conditionType: "HandoverItem",
                    text: "Hand over Toolset",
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
                    requiredItems: [
                      {
                        targetItemTpls: [toolsetTpl],
                        targetItemLabels: ["Toolset"],
                        quantity: 1,
                        foundInRaid: false,
                        targetMatch: "Exact",
                      },
                    ],
                  },
                ],
              }),
            ],
          },
          {
            chapterId: "batya",
            order: 2,
            name: "Batya",
            description: "Active",
            noteCount: 0,
            failPointCount: 0,
            majorEvidenceIds: [],
            steps: [
              makeStoryStep({
                stepId: "step-batya-active",
                chapterId: "batya",
                objectives: [
                  {
                    conditionId: "cond-folders",
                    conditionType: "HandoverItem",
                    text: "Hand over 3 Blue Folders",
                    hintText: null,
                    targetId: null,
                    targetName: null,
                    requiredCount: 3,
                    isCompletableItem: false,
                    isTape: false,
                    variableGroupId: null,
                    noteId: null,
                    parentId: null,
                    map: null,
                    requiredItems: [
                      {
                        targetItemTpls: [blueFoldersTpl],
                        targetItemLabels: ["Blue Folders"],
                        quantity: 3,
                        foundInRaid: true,
                        targetMatch: "Exact",
                      },
                    ],
                  },
                  {
                    conditionId: "cond-btc",
                    conditionType: "HandoverItem",
                    text: "Hand over 40 Bitcoin",
                    hintText: null,
                    targetId: null,
                    targetName: null,
                    requiredCount: 40,
                    isCompletableItem: false,
                    isTape: false,
                    variableGroupId: null,
                    noteId: null,
                    parentId: null,
                    map: null,
                    requiredItems: [
                      {
                        targetItemTpls: [bitcoinTpl],
                        targetItemLabels: ["Physical Bitcoin"],
                        quantity: 40,
                        foundInRaid: false,
                        targetMatch: "Exact",
                      },
                    ],
                  },
                ],
              }),
            ],
          },
        ],
      },
      storyStatus: {
        stepStatuses: {
          "step-tour-done": {
            stepId: "step-tour-done",
            status: TaskStatus.Success,
            completedConditionIds: ["cond-tour-toolset"],
            conditionProgress: {},
          },
          "step-batya-active": {
            stepId: "step-batya-active",
            status: TaskStatus.Started,
            completedConditionIds: [],
            conditionProgress: { "cond-folders": { current: 1, target: 3 } },
          },
        },
      },
    });

    const reqs = collectActiveStoryItemRequirements(storyIndex, storyStatus);
    expect(reqs.map((r) => [r.requirement.targetItemTpls[0], r.remainingNeeded])).toEqual([
      [blueFoldersTpl, 2],
      [bitcoinTpl, 40],
    ]);

    const sideTask = makeTask({
      taskId: "q-side-folders",
      title: "Side Folders",
      objectives: [
        makeHandoverObjective("q-side-folders", 0, [blueFoldersTpl], ["Blue Folders"], 1),
      ],
    });
    const { built } = makeTestIndex([sideTask]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-side-folders",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const stacks: RequiredItemInventoryStackDto[] = [
      { templateId: blueFoldersTpl, count: 1, foundInRaid: true },
    ];

    const storyOnly = buildItemAllocations(built, statusMaps, stacks, null, {
      sourceFilter: "story",
      storyIndex,
      storyStatus,
    });
    expect(storyOnly.groups).toHaveLength(2);
    const storyFolderGroup = storyOnly.groups.find((g) =>
      g.targetItemTpls.includes(blueFoldersTpl)
    )!;
    expect(storyFolderGroup.hasStorySource).toBe(true);
    expect(storyFolderGroup.inStashFir).toBe(1);
    expect(storyFolderGroup.shortageTotal).toBe(1);

    // Story + Task contention
    const storyPlusTask = buildItemAllocations(built, statusMaps, stacks, null, {
      includeStory: true,
      storyIndex,
      storyStatus,
    });
    const taskContended = storyPlusTask.groups.find((g) =>
      g.targetItemTpls.includes(blueFoldersTpl)
    )!;
    expect(taskContended.taskNeeded).toBe(1);
    expect(taskContended.storyNeeded).toBe(2);
    expect(taskContended.isContended).toBe(true);

    // Story + Hideout contention (no side tasks)
    const hideout = makeHideoutSnapshot({
      areas: [
        makeHideoutArea({
          type: 4,
          name: "Generator",
          upcomingStages: [
            {
              level: 1,
              description: "Generator Lv1",
              requirements: [
                {
                  kind: "Item",
                  templateId: blueFoldersTpl,
                  display: "Blue Folders",
                  required: 1,
                  current: 0,
                  requiresFoundInRaid: false,
                  isMet: false,
                },
              ],
            },
          ],
        }),
      ],
    });
    const storyPlusHideout = buildItemAllocations(
      makeTestIndex([]).built,
      buildLiveStatusMaps([]),
      stacks,
      hideout,
      { includeStory: true, storyIndex, storyStatus }
    );
    const hideoutContended = storyPlusHideout.groups.find((g) =>
      g.targetItemTpls.includes(blueFoldersTpl)
    )!;
    expect(hideoutContended.hideoutNeeded).toBe(1);
    expect(hideoutContended.storyNeeded).toBe(2);
    expect(hideoutContended.isContended).toBe(true);
  });

  it("conserves allocatedTotal + shortageTotal === totalNeeded across mid-game scale (25 tasks, 85 item groups)", () => {
    const totalItemTpls = 85;
    const itemTpls = Array.from(
      { length: totalItemTpls },
      (_, i) => `tpl-midgame-${String(i).padStart(3, "0")}`
    );
    const tasks: TaskBranchDto[] = [];
    const statusEntries: TaskStatusTaskDto[] = [];
    const stacks: RequiredItemInventoryStackDto[] = [];

    for (let qIdx = 0; qIdx < 25; qIdx++) {
      const taskId = `q-mid-${qIdx}`;
      const objectives: TaskConditionNodeDto[] = [];
      for (let itemOffset = 0; itemOffset < 4; itemOffset++) {
        const tplIndex = (qIdx * 4 + itemOffset) % totalItemTpls;
        objectives.push(
          makeHandoverObjective(
            taskId,
            itemOffset,
            [itemTpls[tplIndex]],
            [`Midgame Item ${tplIndex}`],
            2 + (tplIndex % 3),
            tplIndex % 2 === 0
          )
        );
      }
      tasks.push(makeTask({ taskId, title: `Midgame Quest ${qIdx}`, objectives }));
      statusEntries.push({
        taskId,
        status: TaskStatus.Started,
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

    for (let i = 0; i < 50; i++) {
      stacks.push({ templateId: itemTpls[i], count: i < 20 ? 10 : 1, foundInRaid: i % 2 === 0 });
    }

    const { built } = makeTestIndex(tasks);
    const statusMaps = buildLiveStatusMaps(statusEntries);
    const allocation = buildItemAllocations(built, statusMaps, stacks, null, {
      priorityMode: "tasks_first",
      sourceFilter: "all",
    });

    expect(allocation.itemGroups.length).toBeGreaterThanOrEqual(80);
    for (const group of allocation.itemGroups) {
      expect(group.allocatedTotal + group.shortageTotal).toBe(group.totalNeeded);
      expect(group.allocatedTotal).toBeLessThanOrEqual(group.inStashTotal);
      expect(group.shortageTotal).toBeGreaterThanOrEqual(0);
    }
  });

  it("includes unlocked traders' current Loyalty Tier pool tasks and 1-hop chain follow-ups in currentTasksOnly (Now) while excluding higher LL tiers", () => {
    const ll1Tpl = "tpl-ll1-wave2";
    const ll2Tpl = "tpl-ll2-future";
    const chainNextTpl = "tpl-chain-hop1";
    const chainLaterTpl = "tpl-chain-hop2";

    const qActive = makeTask({
      taskId: "q-ll1-start",
      title: "First in Line",
      traderId: THERAPIST_ID,
      questPool: {
        poolId: "pool-therapist-ll1",
        traderId: THERAPIST_ID,
        loyaltyLevel: 1,
        waveThreshold: 0,
        poolTaskCount: 2,
      },
      objectives: [makeHandoverObjective("q-ll1-start", 0, [SALEWA_TPL], ["Salewa"], 1, true)],
    });
    const qLl1Upcoming = makeTask({
      taskId: "q-ll1-wave2",
      title: "Shortage",
      traderId: THERAPIST_ID,
      questPool: {
        poolId: "pool-therapist-ll1",
        traderId: THERAPIST_ID,
        loyaltyLevel: 1,
        waveThreshold: 2,
        poolTaskCount: 2,
      },
      objectives: [makeHandoverObjective("q-ll1-wave2", 0, [ll1Tpl], ["Medkit LL1"], 2, true)],
    });
    const qLl2Future = makeTask({
      taskId: "q-ll2-future",
      title: "LL2 Future Task",
      traderId: THERAPIST_ID,
      questPool: {
        poolId: "pool-therapist-ll2",
        traderId: THERAPIST_ID,
        loyaltyLevel: 2,
        waveThreshold: 0,
        poolTaskCount: 1,
      },
      objectives: [makeHandoverObjective("q-ll2-future", 0, [ll2Tpl], ["LL2 Item"], 1, true)],
    });
    const qChainHop1 = makeTask({
      taskId: "q-chain-hop1",
      title: "Chain Follow-Up 1",
      traderId: THERAPIST_ID,
      prerequisiteTaskIds: ["q-ll1-start"],
      objectives: [
        makeHandoverObjective("q-chain-hop1", 0, [chainNextTpl], ["Chain Hop 1 Item"], 1, true),
      ],
    });
    const qChainHop2 = makeTask({
      taskId: "q-chain-hop2",
      title: "Chain Follow-Up 2",
      traderId: THERAPIST_ID,
      prerequisiteTaskIds: ["q-chain-hop1"],
      objectives: [
        makeHandoverObjective("q-chain-hop2", 0, [chainLaterTpl], ["Chain Hop 2 Item"], 1, true),
      ],
    });

    const { built } = makeTestIndex([qActive, qLl1Upcoming, qLl2Future, qChainHop1, qChainHop2]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-ll1-start",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const traderStatusById = new Map([
      [
        THERAPIST_ID,
        {
          traderId: THERAPIST_ID,
          loyaltyLevel: 1,
          salesSum: 0,
          standing: 0.2,
          nextResupply: 0,
          unlocked: true,
          disabled: false,
        },
      ],
    ]);

    const nowAlloc = buildItemAllocations(built, statusMaps, [], null, {
      currentTasksOnly: true,
      traderStatusById,
    });
    const trackedTpls = nowAlloc.itemGroups.flatMap((g) => g.targetItemTpls);
    expect(trackedTpls).toContain(SALEWA_TPL); // Active
    expect(trackedTpls).toContain(ll1Tpl); // Same unlocked LL1 pool
    expect(trackedTpls).toContain(chainNextTpl); // Direct 1-hop follow-up of Active task
    expect(trackedTpls).not.toContain(ll2Tpl); // Higher LL2 tier excluded
    expect(trackedTpls).not.toContain(chainLaterTpl); // 2-hop chain excluded
  });

  it("gates task lookahead by pool membership, wave proximity, PMC level, and progressive 1→4 slider steps", () => {
    const imminentTpl = "tpl-wave-imminent";
    const distantWaveTpl = "tpl-wave-distant";
    const highLevelTpl = "tpl-high-level";
    const nonMemberTpl = "tpl-non-member";
    const nextLlTpl = "tpl-next-ll";
    const farLlTpl = "tpl-far-ll";
    const hop2Tpl = "tpl-hop-2";
    const hop3Tpl = "tpl-hop-3";

    const qActive = makeTask({
      taskId: "q-active",
      title: "Active Starter",
      traderId: THERAPIST_ID,
      questPool: {
        poolId: "pool-t-ll1",
        traderId: THERAPIST_ID,
        loyaltyLevel: 1,
        waveThreshold: 0,
        poolTaskCount: 8,
        isMember: true,
      },
      objectives: [makeHandoverObjective("q-active", 0, [SALEWA_TPL], ["Salewa"], 1, true)],
    });
    const qImminentWave = makeTask({
      taskId: "q-imminent",
      title: "Wave 4 Imminent (poolDone=2)",
      traderId: THERAPIST_ID,
      minLevel: 20,
      questPool: {
        poolId: "pool-t-ll1",
        traderId: THERAPIST_ID,
        loyaltyLevel: 1,
        waveThreshold: 4,
        poolTaskCount: 8,
        isMember: true,
      },
      objectives: [makeHandoverObjective("q-imminent", 0, [imminentTpl], ["Imminent"], 1, false)],
    });
    const qDistantWave = makeTask({
      taskId: "q-distant",
      title: "Wave 8 Distant (poolDone=2)",
      traderId: THERAPIST_ID,
      minLevel: 20,
      questPool: {
        poolId: "pool-t-ll1",
        traderId: THERAPIST_ID,
        loyaltyLevel: 1,
        waveThreshold: 8,
        poolTaskCount: 8,
        isMember: true,
      },
      objectives: [
        makeHandoverObjective("q-distant", 0, [distantWaveTpl], ["Distant Wave"], 1, false),
      ],
    });
    const qHighLevel = makeTask({
      taskId: "q-high-level",
      title: "High Level Wave 2",
      traderId: THERAPIST_ID,
      minLevel: 35,
      questPool: {
        poolId: "pool-t-ll1",
        traderId: THERAPIST_ID,
        loyaltyLevel: 1,
        waveThreshold: 2,
        poolTaskCount: 8,
        isMember: true,
      },
      objectives: [
        makeHandoverObjective("q-high-level", 0, [highLevelTpl], ["High Level"], 1, false),
      ],
    });
    const qNonMember = makeTask({
      taskId: "q-non-member",
      title: "Non-Member Starter",
      traderId: THERAPIST_ID,
      questPool: {
        poolId: "pool-t-ll1",
        traderId: THERAPIST_ID,
        loyaltyLevel: 1,
        waveThreshold: 0,
        poolTaskCount: 8,
        isMember: false,
      },
      objectives: [
        makeHandoverObjective("q-non-member", 0, [nonMemberTpl], ["Non-Member"], 1, false),
      ],
    });
    const qNextLl = makeTask({
      taskId: "q-next-ll",
      title: "LL2 Pool Task",
      traderId: THERAPIST_ID,
      questPool: {
        poolId: "pool-t-ll2",
        traderId: THERAPIST_ID,
        loyaltyLevel: 2,
        waveThreshold: 0,
        poolTaskCount: 4,
        isMember: true,
      },
      objectives: [makeHandoverObjective("q-next-ll", 0, [nextLlTpl], ["Next LL"], 1, false)],
    });
    const qFarLl = makeTask({
      taskId: "q-far-ll",
      title: "LL3 Pool Task",
      traderId: THERAPIST_ID,
      questPool: {
        poolId: "pool-t-ll3",
        traderId: THERAPIST_ID,
        loyaltyLevel: 3,
        waveThreshold: 0,
        poolTaskCount: 4,
        isMember: true,
      },
      objectives: [makeHandoverObjective("q-far-ll", 0, [farLlTpl], ["Far LL"], 1, false)],
    });
    const qHop1 = makeTask({
      taskId: "q-hop-1",
      title: "Hop 1",
      traderId: THERAPIST_ID,
      prerequisiteTaskIds: ["q-active"],
      objectives: [],
    });
    const qHop2 = makeTask({
      taskId: "q-hop-2",
      title: "Hop 2",
      traderId: THERAPIST_ID,
      prerequisiteTaskIds: ["q-hop-1"],
      objectives: [makeHandoverObjective("q-hop-2", 0, [hop2Tpl], ["Hop 2 Item"], 1, false)],
    });
    const qHop3 = makeTask({
      taskId: "q-hop-3",
      title: "Hop 3",
      traderId: THERAPIST_ID,
      prerequisiteTaskIds: ["q-hop-2"],
      objectives: [makeHandoverObjective("q-hop-3", 0, [hop3Tpl], ["Hop 3 Item"], 1, false)],
    });

    const { built } = makeTestIndex([
      qActive,
      qImminentWave,
      qDistantWave,
      qHighLevel,
      qNonMember,
      qNextLl,
      qFarLl,
      qHop1,
      qHop2,
      qHop3,
    ]);
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-active", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
    ]);
    const traderStatusById = new Map([
      [
        THERAPIST_ID,
        {
          traderId: THERAPIST_ID,
          loyaltyLevel: 1,
          salesSum: 0,
          standing: 0.2,
          nextResupply: 0,
          unlocked: true,
          disabled: false,
        },
      ],
    ]);

    const tplsAt = (steps: number) =>
      buildItemAllocations(built, statusMaps, [], null, {
        lookaheadSteps: steps,
        traderStatusById,
        playerLevel: 20,
        poolVariables: { "pool-t-ll1": 2 },
      }).itemGroups.flatMap((g) => g.targetItemTpls);

    // Step 1 (Next): Active + imminent wave (4 <= 2+2, Lv20 <= 20+2), excludes distant wave, high level, non-member, LL2+, hop 2+
    const s1 = tplsAt(1);
    expect(s1).toContain(SALEWA_TPL);
    expect(s1).toContain(imminentTpl);
    expect(s1).not.toContain(distantWaveTpl);
    expect(s1).not.toContain(highLevelTpl);
    expect(s1).not.toContain(nonMemberTpl);
    expect(s1).not.toContain(nextLlTpl);
    expect(s1).not.toContain(hop2Tpl);

    // Step 2 (+2 Steps): adds full current LL1 pool + 2-hop chain; still excludes non-member, LL2+, hop 3
    const s2 = tplsAt(2);
    expect(s2).toContain(distantWaveTpl);
    expect(s2).toContain(highLevelTpl);
    expect(s2).toContain(hop2Tpl);
    expect(s2).not.toContain(nonMemberTpl);
    expect(s2).not.toContain(nextLlTpl);
    expect(s2).not.toContain(hop3Tpl);

    // Step 3 (+3 Steps): adds LL2 pool + 3-hop chain; still excludes LL3 and non-member
    const s3 = tplsAt(3);
    expect(s3).toContain(nextLlTpl);
    expect(s3).toContain(hop3Tpl);
    expect(s3).not.toContain(farLlTpl);
    expect(s3).not.toContain(nonMemberTpl);

    // Step 4 (Max): includes everything
    const s4 = tplsAt(4);
    expect(s4).toContain(farLlTpl);
    expect(s4).toContain(nonMemberTpl);
  });

  it("formats multi-item category titles with smart English title casing and preserves single-item casing", () => {
    expect(
      formatItemGroupTitle(
        {
          title: "items from the body armor category",
          targetItemTpls: ["tpl-a", "tpl-b"],
        },
        "en"
      )
    ).toBe("Items from the Body Armor Category");

    expect(
      formatItemGroupTitle(
        {
          title: "class 5 or 6 ballistic plate",
          targetItemTpls: ["tpl-a", "tpl-b"],
        },
        "en"
      )
    ).toBe("Class 5 or 6 Ballistic Plate");

    // Concrete single item preserves exact Tarkov casing
    expect(
      formatItemGroupTitle(
        {
          title: "Bottle of water (0.6L)",
          targetItemTpls: ["tpl-only"],
        },
        "en"
      )
    ).toBe("Bottle of water (0.6L)");

    // Fallback multi-item title derivation: Ushanka, shared plural noun, <=3 join, >3 overflow
    const qUshanka = makeTask({
      taskId: "q-ushanka",
      title: "Setup",
      objectives: [
        makeHandoverObjective(
          "q-ushanka",
          0,
          ["u1", "u2"],
          ["Ushanka ear flap hat — Standard", "Ushanka ear flap hat — Worn"],
          2,
          true
        ),
        makeHandoverObjective("q-ushanka", 1, ["k1", "k2"], ["Red keycard", "Blue keycard"], 1),
        makeHandoverObjective("q-ushanka", 2, ["a1", "a2", "a3"], ["Alpha", "Beta", "Gamma"], 1),
        makeHandoverObjective(
          "q-ushanka",
          3,
          ["b1", "b2", "b3", "b4"],
          ["Item One", "Item Two", "Item Three", "Item Four"],
          1
        ),
      ],
    });
    for (const obj of qUshanka.objectives) {
      obj.conditionText = "Hand over items";
    }
    const { built } = makeTestIndex([qUshanka]);
    const alloc = buildItemAllocations(
      built,
      buildLiveStatusMaps([
        {
          taskId: "q-ushanka",
          status: TaskStatus.Started,
          completedConditionIds: [],
          objectives: [],
        },
      ]),
      [],
      null
    );
    const titles = alloc.itemGroups.map((g) => g.title);
    expect(titles).toContain("Ushanka ear flap hat");
    expect(titles).toContain("keycards");
    expect(titles).toContain("Alpha / Beta / Gamma");
    expect(titles).toContain("Item One / Item Two (+2)");
  });
});
