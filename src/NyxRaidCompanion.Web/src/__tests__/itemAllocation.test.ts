import { describe, expect, it } from "vitest";
import { evaluateItemKeepVerdict } from "../domain/hideoutIntel";
import { buildItemAllocations, computeGunsmithReadiness } from "../domain/itemAllocation";
import { buildLiveStatusMaps, buildTaskIndex } from "../domain/taskIndex";
import type {
  HideoutProgressResponseDto,
  RaidBoardMetaDto,
  RepeatableTaskDto,
  RequiredItemCategoryCountDto,
  RequiredItemInventoryStackDto,
  TaskBranchDto,
  TaskTreeIndexResponseDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";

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
});
