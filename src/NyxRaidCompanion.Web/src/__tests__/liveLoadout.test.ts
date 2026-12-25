import { describe, expect, it } from "vitest";
import {
  analyzeTaskInventory,
  buildRecapBaseline,
  diffRecapBaselines,
  evaluateRaidLoadout,
  findHandInReadyObjectives,
} from "../domain/liveLoadout";
import { buildRaidPrepSummary } from "../domain/raidPrep";
import { buildLiveStatusMaps, buildTaskIndex } from "../domain/taskIndex";
import type {
  AchievementProgressResponseDto,
  HideoutProgressResponseDto,
  MapExfilDto,
  OwnedKeyStatusDto,
  PmcLoadoutSnapshotDto,
  RaidBoardMetaDto,
  RepeatableTaskDto,
  RequiredItemInventoryStackDto,
  TaskBranchDto,
  TaskTreeIndexResponseDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import {
  makeLiveLoadout,
  makeObjective,
  makeTask as makeSharedTask,
  makeTestIndex,
  TEST_TRADER_IDS,
} from "./helpers/fixtures";

const PRAPOR_ID = "54cb50c76803fa8b248b4571";
const THERAPIST_ID = "54cb57776803fa99248b456e";

function makeIndex(tasks: TaskBranchDto[], indexVersion = "live-1") {
  const meta: RaidBoardMetaDto = {
    modVersion: "4.1.0",
    indexVersion,
    indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
    collectorTaskId: "collector",
    traders: [
      { traderId: PRAPOR_ID, name: "Prapor", slug: "prapor", order: 0, avatarUrl: null },
      { traderId: THERAPIST_ID, name: "Therapist", slug: "therapist", order: 1, avatarUrl: null },
    ],
    maps: [
      { mapId: "bigmap", name: "Customs", order: 101, bannerUrl: null, isSynthetic: false },
      { mapId: "factory4_day", name: "Factory", order: 102, bannerUrl: null, isSynthetic: false },
      { mapId: "woods", name: "Woods", order: 103, bannerUrl: null, isSynthetic: false },
    ],
    specialItemTpls: [],
  };
  const tree: TaskTreeIndexResponseDto = {
    apiVersion: "1.0.0",
    indexVersion,
    generatedAtUtc: "2026-01-01T00:00:00Z",
    buildDurationMs: 1,
    stats: {
      traderCount: 2,
      taskCount: tasks.length,
      leafCount: tasks.length,
      unresolvedLeafCount: 0,
    },
    traders: [
      {
        traderId: PRAPOR_ID,
        name: "Prapor",
        tasks: tasks.filter((q) => q.traderId === PRAPOR_ID),
      },
      {
        traderId: THERAPIST_ID,
        name: "Therapist",
        tasks: tasks.filter((q) => q.traderId === THERAPIST_ID),
      },
    ],
  };
  return buildTaskIndex(tree, meta);
}

function makeTask(
  taskId: string,
  title: string,
  traderId: string,
  objectives: TaskBranchDto["objectives"]
): TaskBranchDto {
  return {
    taskId,
    taskName: title,
    title,
    traderId,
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

describe("liveLoadout domain engine", () => {
  it("returns unavailable when loadout snapshot is null", () => {
    const index = makeIndex([]);
    const statusMaps = buildLiveStatusMaps([]);
    const res = evaluateRaidLoadout("bigmap", index, statusMaps, [], null);
    expect(res.hasLoadoutData).toBe(false);
    expect(res.overallStatus).toBe("unavailable");
    expect(res.checks).toHaveLength(0);
  });

  it("evaluates bring items, task items, single-weapon mod rules, DNF equipment, and forbidden items", () => {
    const markerTpl = "tpl-marker";
    const cameraTpl = "tpl-camera";
    const folderTpl = "tpl-folder-0022";
    const m1aTpl = "tpl-m1a";
    const ak74Tpl = "tpl-ak74";
    const hybridTpl = "tpl-hybrid46";
    const reapIrTpl = "tpl-reap-ir";
    const flirTpl = "tpl-flir";
    const vestTpl = "tpl-scav-vest";
    const ushankaTpl = "tpl-ushanka";
    const rigAltTpl = "tpl-idea-rig";
    const nvgTpl = "tpl-gpnvg";

    const tasks: TaskBranchDto[] = [
      makeTask("q-plant", "Plant Prep", PRAPOR_ID, [
        {
          objectiveId: "obj-marker",
          conditionId: "c-marker",
          rootConditionId: "c-marker",
          taskId: "q-plant",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "PlaceBeacon",
          targetTaskId: null,
          conditionText: "Mark 3 tankers",
          requiredCount: 3,
          requiredItems: [
            {
              targetItemTpls: [markerTpl],
              targetItemLabels: ["MS2000 Marker"],
              quantity: 3,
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
          objectiveId: "obj-cam",
          conditionId: "c-cam",
          rootConditionId: "c-cam",
          taskId: "q-plant",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "LeaveItemAtLocation",
          targetTaskId: null,
          conditionText: "Stash 1 WI-FI Camera",
          requiredCount: 1,
          requiredItems: [
            {
              targetItemTpls: [cameraTpl],
              targetItemLabels: ["WI-FI Camera"],
              quantity: 1,
              foundInRaid: false,
              targetMatch: "AnyOf",
            },
          ],
          completionState: "Unknown",
          conditionIndex: 1,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
        {
          objectiveId: "obj-folder",
          conditionId: "c-folder",
          rootConditionId: "c-folder",
          taskId: "q-plant",
          map: { id: "factory4_night", name: "Factory", source: "LocationId" },
          taskType: "LeaveItemAtLocation",
          targetTaskId: null,
          conditionText: "Leave Document 0022",
          requiredCount: 1,
          requiredItems: [
            {
              targetItemTpls: [folderTpl],
              targetItemLabels: ["Secure Folder 0022"],
              quantity: 1,
              foundInRaid: false,
              targetMatch: "AnyOf",
              isTaskItem: true,
            },
          ],
          completionState: "Unknown",
          conditionIndex: 2,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
      ]),
      makeTask("q-test-drive", "Test Drive", PRAPOR_ID, [
        {
          objectiveId: "obj-td",
          conditionId: "c-td",
          rootConditionId: "c-td",
          taskId: "q-test-drive",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "Kills",
          targetTaskId: null,
          conditionText: "Eliminate PMCs with M1A + Hybrid 46 + REAP-IR",
          requiredCount: 5,
          requiredItems: null,
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
          raidConstraints: {
            weaponTpls: [m1aTpl],
            weaponLabels: ["Springfield M1A"],
            weaponModGroups: [[hybridTpl, reapIrTpl]],
            weaponModGroupLabels: [["Hybrid 46", "REAP-IR"]],
            weaponModExclusiveGroups: [[flirTpl]],
            weaponModExclusiveGroupLabels: [["FLIR RS-32"]],
            equipmentGroups: [[vestTpl, ushankaTpl], [rigAltTpl]],
            equipmentGroupLabels: [["Scav vest", "Ushanka"], ["IDEA rig"]],
            equipmentExclusiveGroups: [[nvgTpl], [flirTpl]],
            equipmentExclusiveGroupLabels: [["GPNVG-18"], ["FLIR RS-32"]],
          },
        },
      ]),
    ];

    const index = makeIndex(tasks);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-plant",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [
          {
            objectiveId: "obj-marker",
            conditionId: "c-marker",
            state: ObjectiveProgressState.InProgress,
            progress: { current: 1, required: 3, percent: 33 },
            quantity: { current: 1, required: 3 },
          },
        ],
      },
      {
        taskId: "q-test-drive",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const stacks: RequiredItemInventoryStackDto[] = [
      { templateId: markerTpl, count: 2, foundInRaid: false },
      { templateId: cameraTpl, count: 1, foundInRaid: false },
      { templateId: hybridTpl, count: 1, foundInRaid: false },
      { templateId: reapIrTpl, count: 1, foundInRaid: false },
      { templateId: ushankaTpl, count: 1, foundInRaid: false },
    ];

    // Scenario 1: Bare M1A + AK-74N carrying mods + forbidden FLIR on AK + wearing Scav vest only (Ushanka in stash)
    const badLoadout: PmcLoadoutSnapshotDto = {
      equippedWeapons: [
        {
          slotId: "FirstPrimaryWeapon",
          templateId: m1aTpl,
          label: "M1A",
          attachedMods: [],
        },
        {
          slotId: "SecondPrimaryWeapon",
          templateId: ak74Tpl,
          label: "AK-74N",
          attachedMods: [
            { templateId: hybridTpl, label: "Hybrid 46" },
            { templateId: reapIrTpl, label: "REAP-IR" },
            { templateId: flirTpl, label: "FLIR RS-32" },
          ],
        },
      ],
      equippedGear: [
        { templateId: vestTpl, label: "Scav vest", slotId: "TacticalVest" },
        { templateId: nvgTpl, label: "GPNVG-18", slotId: "mod_nvg" },
      ],
      carriedItems: [
        {
          templateId: markerTpl,
          label: "MS2000 Marker",
          count: 2,
          firCount: 0,
          inSecuredContainerCount: 2,
        },
      ],
      taskRaidItems: [],
      taskStashItems: [{ itemId: "qi-1", templateId: folderTpl, label: "Secure Folder 0022" }],
    };

    const customsEval = evaluateRaidLoadout("bigmap", index, statusMaps, stacks, badLoadout);
    expect(customsEval.hasLoadoutData).toBe(true);
    expect(customsEval.overallStatus).toBe("forbidden");
    expect(customsEval.forbiddenCount).toBe(1); // equipmentExclusiveGroups catches BOTH GPNVG-18 & FLIR RS-32 on AK-74N

    const markerCheck = customsEval.checks.find((c) => c.objectiveId === "obj-marker")!;
    expect(markerCheck.neededCount).toBe(2); // 3 - 1 completed
    expect(markerCheck.packedCount).toBe(2);
    expect(markerCheck.inSecuredContainerCount).toBe(2);
    expect(markerCheck.status).toBe("ready");

    const camCheck = customsEval.checks.find((c) => c.objectiveId === "obj-cam")!;
    expect(camCheck.status).toBe("pack_from_stash");
    expect(camCheck.inStashCount).toBe(1);

    const weaponCheck = customsEval.checks.find((c) => c.kind === "weapon")!;
    expect(weaponCheck.status).toBe("ready");

    // AK-74N has the mods, NOT M1A, so weapon_mod must NOT be ready!
    const modCheck = customsEval.checks.find((c) => c.kind === "weapon_mod")!;
    expect(modCheck.status).toBe("pack_from_stash");

    // Equipment: Scav vest worn (1 piece), Ushanka in stash -> picks [Scav vest, Ushanka] and reports pack_from_stash
    const eqCheck = customsEval.checks.find((c) => c.kind === "equipment")!;
    expect(eqCheck.status).toBe("pack_from_stash");
    expect(eqCheck.matchedItems).toEqual(["Scav vest"]);
    expect(eqCheck.missingItems).toEqual(["Ushanka"]);

    const forbiddenGear = customsEval.checks.find((c) => c.kind === "forbidden_gear")!;
    expect(forbiddenGear.status).toBe("forbidden_equipped");
    expect(forbiddenGear.offendingItems).toEqual(
      expect.arrayContaining(["GPNVG-18", "FLIR RS-32"])
    );

    // Factory check (normalized from factory4_night -> factory4_day): task item in Quest Stash -> pack_from_stash
    const factoryEval = evaluateRaidLoadout(
      "factory4_night",
      index,
      statusMaps,
      stacks,
      badLoadout
    );
    expect(factoryEval.checks).toHaveLength(1);
    expect(factoryEval.checks[0].kind).toBe("task_item");
    expect(factoryEval.checks[0].status).toBe("pack_from_stash");
    expect(factoryEval.checks[0].inTaskStashCount).toBe(1);

    // "all" map evaluates both Customs and Factory objectives
    const allEval = evaluateRaidLoadout("all", index, statusMaps, stacks, badLoadout);
    expect(allEval.checks.some((c) => c.objectiveId === "obj-folder")).toBe(true);
    expect(allEval.checks.some((c) => c.objectiveId === "obj-td" && c.kind === "weapon")).toBe(
      true
    );

    // Scenario 2: Clean valid M1A + clean gear + camera & folder packed -> ready!
    const readyLoadout: PmcLoadoutSnapshotDto = {
      equippedWeapons: [
        {
          slotId: "FirstPrimaryWeapon",
          templateId: m1aTpl,
          label: "M1A",
          attachedMods: [
            { templateId: hybridTpl, label: "Hybrid 46" },
            { templateId: reapIrTpl, label: "REAP-IR" },
          ],
        },
      ],
      equippedGear: [
        { templateId: vestTpl, label: "Scav vest", slotId: "TacticalVest" },
        { templateId: ushankaTpl, label: "Ushanka", slotId: "Headwear" },
      ],
      carriedItems: [
        {
          templateId: markerTpl,
          label: "MS2000 Marker",
          count: 2,
          firCount: 0,
          inSecuredContainerCount: 2,
        },
        {
          templateId: cameraTpl,
          label: "WI-FI Camera",
          count: 1,
          firCount: 0,
          inSecuredContainerCount: 0,
        },
      ],
      taskRaidItems: [{ itemId: "qi-1", templateId: folderTpl, label: "Secure Folder 0022" }],
      taskStashItems: [],
    };

    const readyCustoms = evaluateRaidLoadout("bigmap", index, statusMaps, stacks, readyLoadout);
    expect(readyCustoms.overallStatus).toBe("ready");
    expect(readyCustoms.forbiddenCount).toBe(0);
    expect(readyCustoms.missingCount).toBe(0);
    expect(readyCustoms.attentionCount).toBe(0);

    // Scenario 3: M1A violates weaponModExclusiveGroups directly
    const forbiddenM1aLoadout: PmcLoadoutSnapshotDto = {
      ...readyLoadout,
      equippedWeapons: [
        {
          slotId: "FirstPrimaryWeapon",
          templateId: m1aTpl,
          label: "M1A",
          attachedMods: [
            { templateId: hybridTpl, label: "Hybrid 46" },
            { templateId: reapIrTpl, label: "REAP-IR" },
            { templateId: flirTpl, label: "FLIR RS-32" },
          ],
        },
      ],
    };
    const forbiddenM1aEval = evaluateRaidLoadout(
      "bigmap",
      index,
      statusMaps,
      stacks,
      forbiddenM1aLoadout
    );
    expect(forbiddenM1aEval.overallStatus).toBe("forbidden");
    expect(forbiddenM1aEval.checks.some((c) => c.kind === "forbidden_mod")).toBe(true);
  });

  it("analyzes task raid/stash inventory risk and hand-in ready objectives", () => {
    const watchTpl = "tpl-watch";
    const folderTpl = "tpl-folder";
    const unknownTpl = "tpl-unknown-task";
    const salewaTpl = "tpl-salewa";
    const dogtagTpl = "tpl-dogtag";

    const tasks: TaskBranchDto[] = [
      makeTask("q-checking", "Checking", PRAPOR_ID, [
        {
          objectiveId: "obj-handover-watch",
          conditionId: "c-ho-watch",
          rootConditionId: "c-ho-watch",
          taskId: "q-checking",
          map: null,
          taskType: "HandoverItem",
          targetTaskId: null,
          conditionText: "Hand over Bronze pocket watch",
          requiredCount: 1,
          requiredItems: [
            {
              targetItemTpls: [watchTpl],
              targetItemLabels: ["Bronze pocket watch"],
              quantity: 1,
              foundInRaid: false,
              targetMatch: "AnyOf",
              isTaskItem: true,
            },
          ],
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
      ]),
      makeTask("q-delivery", "Delivery", PRAPOR_ID, [
        {
          objectiveId: "obj-plant-folder",
          conditionId: "c-plant-folder",
          rootConditionId: "c-plant-folder",
          taskId: "q-delivery",
          map: { id: "factory4_day", name: "Factory", source: "LocationId" },
          taskType: "LeaveItemAtLocation",
          targetTaskId: null,
          conditionText: "Leave folder in Factory",
          requiredCount: 1,
          requiredItems: [
            {
              targetItemTpls: [folderTpl],
              targetItemLabels: ["Secure Folder"],
              quantity: 1,
              foundInRaid: false,
              targetMatch: "AnyOf",
              isTaskItem: true,
            },
          ],
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
      ]),
      makeTask("q-shortage", "Shortage", THERAPIST_ID, [
        {
          objectiveId: "obj-salewa",
          conditionId: "c-salewa",
          rootConditionId: "c-salewa",
          taskId: "q-shortage",
          map: null,
          taskType: "HandoverItem",
          targetTaskId: null,
          conditionText: "Hand over 3 Salewas",
          requiredCount: 3,
          requiredItems: [
            {
              targetItemTpls: [salewaTpl],
              targetItemLabels: ["Salewa"],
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
      ]),
      makeTask("q-punisher", "Punisher", PRAPOR_ID, [
        {
          objectiveId: "obj-dogtag",
          conditionId: "c-dogtag",
          rootConditionId: "c-dogtag",
          taskId: "q-punisher",
          map: null,
          taskType: "HandoverItem",
          targetTaskId: null,
          conditionText: "Hand over Lv.15+ dogtag",
          requiredCount: 2,
          requiredItems: [
            {
              targetItemTpls: [dogtagTpl],
              targetItemLabels: ["Dogtag"],
              quantity: 2,
              foundInRaid: false,
              targetMatch: "AnyOf",
              dogtagLevel: 15,
            },
          ],
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
      ]),
    ];

    const index = makeIndex(tasks);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-checking",
        status: TaskStatus.AvailableForFinish,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-delivery",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-shortage",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [
          {
            objectiveId: "obj-salewa",
            conditionId: "c-salewa",
            state: ObjectiveProgressState.InProgress,
            progress: { current: 1, required: 3, percent: 33 },
            quantity: { current: 1, required: 3 },
          },
        ],
      },
      {
        taskId: "q-punisher",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const loadout: PmcLoadoutSnapshotDto = {
      equippedWeapons: [],
      equippedGear: [],
      carriedItems: [],
      taskRaidItems: [
        { itemId: "id-b", templateId: unknownTpl, label: "Mystery Case" },
        { itemId: "id-a", templateId: watchTpl, label: "Bronze pocket watch" },
      ],
      taskStashItems: [{ itemId: "id-c", templateId: folderTpl, label: "Secure Folder" }],
    };

    const repeatables: RepeatableTaskDto[] = [
      {
        taskId: "rep-ho",
        category: "Daily",
        traderId: THERAPIST_ID,
        traderName: "Therapist",
        title: "Daily Meds",
        status: TaskStatus.Started,
        endTimeUnix: null,
        xpReward: 1500,
        rewards: [],
        objectives: [
          {
            objectiveId: "rep-obj-ho",
            conditionId: "rep-c-ho",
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
      },
    ];

    const risk = analyzeTaskInventory(loadout, index, statusMaps, repeatables);
    expect(risk.hasLoadoutData).toBe(true);
    expect(risk.atRiskCount).toBe(2);
    expect(risk.stashCount).toBe(1);
    expect(risk.turnInNowCount).toBe(1);
    expect(risk.plantOnMapCount).toBe(1);
    expect(risk.riskSignature).toBe(`id-a:${watchTpl}|id-b:${unknownTpl}`);
    expect(risk.raidItems.find((i) => i.itemId === "id-a")?.recommendedAction).toBe("turn_in_now");
    expect(risk.raidItems.find((i) => i.itemId === "id-b")?.recommendedAction).toBe("keep_safe");
    expect(risk.stashItems[0].recommendedAction).toBe("plant_on_map");

    // Stash has 2 FIR Salewas (remaining needed on Shortage = 3 - 1 = 2!) + 1 Lv.10 dogtag (too low) + 2 Lv.20 dogtags
    const stacks: RequiredItemInventoryStackDto[] = [
      { templateId: salewaTpl, count: 2, foundInRaid: true },
      { templateId: salewaTpl, count: 5, foundInRaid: false },
      { templateId: dogtagTpl, count: 1, foundInRaid: false, dogtagLevel: 10 },
      { templateId: dogtagTpl, count: 2, foundInRaid: false, dogtagLevel: 20 },
    ];

    const handIns = findHandInReadyObjectives(index, statusMaps, stacks, loadout, {
      repeatableTasks: repeatables,
    });
    // Shared stash pool prevents double-counting 2 FIR Salewas across Shortage (2) + Daily Meds (1):
    // story Shortage claims the 2 FIR Salewas first, leaving 3 simultaneously ready hand-ins
    expect(handIns.alerts).toHaveLength(3); // Checking watch + Shortage Salewa + Punisher Dogtags
    expect(handIns.byTraderId.get(PRAPOR_ID)).toBe(2);
    expect(handIns.byTraderId.get(THERAPIST_ID)).toBe(1);
    expect(handIns.byTaskId.get("q-shortage")?.[0].remainingNeeded).toBe(2);
    expect(handIns.byTaskId.get("q-checking")?.[0].isTaskItem).toBe(true);

    // With 3 FIR Salewas, both Shortage (2) and Daily Meds (1) are simultaneously hand-in ready
    const stacksWithExtraFirSalewa: RequiredItemInventoryStackDto[] = [
      { templateId: salewaTpl, count: 3, foundInRaid: true },
      ...stacks.slice(1),
    ];
    const allFourHandIns = findHandInReadyObjectives(
      index,
      statusMaps,
      stacksWithExtraFirSalewa,
      loadout,
      { repeatableTasks: repeatables }
    );
    expect(allFourHandIns.alerts).toHaveLength(4);
    expect(allFourHandIns.byTraderId.get(THERAPIST_ID)).toBe(2);
  });

  it("diffs post-raid baselines accurately and respects profileId and indexVersion guards", () => {
    const salewaTpl = "tpl-salewa";
    const watchTpl = "tpl-watch";
    const q1 = makeTask("q1", "Shortage", THERAPIST_ID, [
      {
        objectiveId: "o1",
        conditionId: "c1",
        rootConditionId: "c1",
        taskId: "q1",
        map: null,
        taskType: "HandoverItem",
        targetTaskId: null,
        conditionText: "Hand over 3 Salewa",
        requiredCount: 3,
        requiredItems: [
          {
            targetItemTpls: [salewaTpl],
            targetItemLabels: ["Salewa"],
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
    ]);
    const q2 = makeTask("q2", "Next Quest", PRAPOR_ID, [
      {
        objectiveId: "o2",
        conditionId: "c2",
        rootConditionId: "c2",
        taskId: "q2",
        map: { id: "bigmap", name: "Customs", source: "LocationId" },
        taskType: "Kills",
        targetTaskId: null,
        conditionText: "Eliminate 5 Scavs",
        requiredCount: 5,
        requiredItems: null,
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);
    const qNewSeasonal = makeTask("q-seasonal", "Christmas Quest", PRAPOR_ID, []);

    const indexV1 = makeIndex([q1, q2], "v1");
    const indexV2 = makeIndex([q1, q2, qNewSeasonal], "v2");

    const prevStatus = buildLiveStatusMaps([
      {
        taskId: "q1",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [
          {
            objectiveId: "o1",
            conditionId: "c1",
            state: ObjectiveProgressState.InProgress,
            progress: { current: 0, required: 3, percent: 0 },
            quantity: { current: 0, required: 3 },
          },
        ],
      },
      {
        taskId: "q2",
        status: TaskStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const prev = buildRecapBaseline({
      profileId: "pmc-1",
      indexVersion: "v1",
      level: 14,
      experience: 100000,
      taskIndex: indexV1,
      statusMaps: prevStatus,
      inventoryStacks: [{ templateId: salewaTpl, count: 1, foundInRaid: true }],
      loadout: null,
      capturedAtUtc: "2026-01-01T00:00:00Z",
    });

    const nextStatus = buildLiveStatusMaps([
      {
        taskId: "q1",
        status: TaskStatus.AvailableForFinish,
        completedConditionIds: ["c1"],
        objectives: [
          {
            objectiveId: "o1",
            conditionId: "c1",
            state: ObjectiveProgressState.Complete,
            progress: { current: 3, required: 3, percent: 100 },
            quantity: { current: 3, required: 3 },
          },
        ],
      },
      {
        taskId: "q2",
        status: TaskStatus.AvailableForStart,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-seasonal",
        status: TaskStatus.AvailableForStart,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const next = buildRecapBaseline({
      profileId: "pmc-1",
      indexVersion: "v2",
      level: 15,
      experience: 108500,
      taskIndex: indexV2,
      statusMaps: nextStatus,
      inventoryStacks: [{ templateId: salewaTpl, count: 3, foundInRaid: true }],
      loadout: {
        equippedWeapons: [],
        equippedGear: [],
        carriedItems: [],
        taskRaidItems: [{ itemId: "qr-1", templateId: watchTpl, label: "Bronze pocket watch" }],
        taskStashItems: [],
      },
      capturedAtUtc: "2026-01-01T00:10:00Z",
    });

    // Different profileId guard
    expect(diffRecapBaselines({ ...prev, profileId: "other" }, next, indexV2)).toEqual([]);

    const labels = new Map([[watchTpl, "Bronze pocket watch"]]);
    const events = diffRecapBaselines(prev, next, indexV2, nextStatus, [], labels);

    expect(events.some((e) => e.kind === "level_up" && e.delta === 1)).toBe(true);
    expect(events.some((e) => e.kind === "xp_gained" && e.delta === 8500)).toBe(true);
    expect(events.some((e) => e.kind === "task_ready" && e.taskId === "q1")).toBe(true);
    expect(events.some((e) => e.kind === "objective_completed" && e.taskId === "q1")).toBe(true);
    expect(events.some((e) => e.kind === "task_unlocked" && e.taskId === "q2")).toBe(true);
    expect(
      events.some((e) => e.kind === "item_acquired" && e.tpl === salewaTpl && e.delta === 2)
    ).toBe(true);
    expect(events.some((e) => e.kind === "task_raid_item" && e.tpl === watchTpl)).toBe(true);

    // indexVersion mismatch guard: newly visible q-seasonal MUST NOT trigger task_unlocked!
    expect(events.some((e) => e.taskId === "q-seasonal")).toBe(false);
  });

  it("evaluates weapon + mod DNF combinations, unequipped/missing mods, and exclusive scope violations", () => {
    const mp153Tpl = "tpl-mp153";
    const mp155Tpl = "tpl-mp155";
    const akmTpl = "tpl-akm";
    const mosinTpl = "tpl-mosin";
    const salveTpl = "tpl-salvo12";
    const hexagonTpl = "tpl-hexagon12";
    const puScopeTpl = "tpl-pu-scope";
    const tac30Tpl = "tpl-tac30";

    const tasks: TaskBranchDto[] = [
      makeTask("q-silent", "Silent Caliber", PRAPOR_ID, [
        {
          objectiveId: "obj-silent",
          conditionId: "c-silent",
          rootConditionId: "c-silent",
          taskId: "q-silent",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "Kills",
          targetTaskId: null,
          conditionText: "Eliminate targets with suppressed 12ga shotgun",
          requiredCount: 10,
          requiredItems: null,
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
          raidConstraints: {
            weaponTpls: [mp153Tpl, mp155Tpl],
            weaponLabels: ["MP-153", "MP-155"],
            weaponModGroups: [[salveTpl], [hexagonTpl]],
            weaponModGroupLabels: [["Salvo 12"], ["Hexagon 12K"]],
            weaponModExclusiveGroups: [[tac30Tpl]],
            weaponModExclusiveGroupLabels: [["TAC-30"]],
          },
        },
      ]),
      makeTask("q-ts1", "Tarkov Shooter - Part 1", PRAPOR_ID, [
        {
          objectiveId: "obj-ts1",
          conditionId: "c-ts1",
          rootConditionId: "c-ts1",
          taskId: "q-ts1",
          map: { id: "woods", name: "Woods", source: "LocationId" },
          taskType: "Kills",
          targetTaskId: null,
          conditionText: "Eliminate Scavs with bolt-action rifle without optics",
          requiredCount: 5,
          requiredItems: null,
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
          raidConstraints: {
            weaponTpls: [mosinTpl],
            weaponLabels: ["Mosin"],
            weaponModExclusiveGroups: [[puScopeTpl], [tac30Tpl]],
            weaponModExclusiveGroupLabels: [["PU 3.5x"], ["TAC-30"]],
          },
        },
      ]),
    ];

    const index = makeIndex(tasks);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-silent",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-ts1",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    // 1. DNF second shotgun + second suppressor -> ready
    const dnfReady = evaluateRaidLoadout("bigmap", index, statusMaps, [], {
      equippedWeapons: [
        {
          slotId: "FirstPrimaryWeapon",
          templateId: mp155Tpl,
          label: "MP-155",
          attachedMods: [{ templateId: hexagonTpl, label: "Hexagon 12K" }],
        },
      ],
      equippedGear: [],
      carriedItems: [],
      taskRaidItems: [],
      taskStashItems: [],
    });
    expect(dnfReady.overallStatus).toBe("ready");
    expect(dnfReady.checks.find((c) => c.kind === "weapon")?.status).toBe("ready");
    const readyMod = dnfReady.checks.find((c) => c.kind === "weapon_mod")!;
    expect(readyMod.status).toBe("ready");
    expect(readyMod.matchedItems).toEqual(["Hexagon 12K"]);

    // 2. Wrong gun equipped carrying the suppressor, required gun missing, suppressor missing from stash -> missing
    const wrongGunNoStash = evaluateRaidLoadout("bigmap", index, statusMaps, [], {
      equippedWeapons: [
        {
          slotId: "FirstPrimaryWeapon",
          templateId: akmTpl,
          label: "AKM",
          attachedMods: [{ templateId: salveTpl, label: "Salvo 12" }],
        },
      ],
      equippedGear: [],
      carriedItems: [],
      taskRaidItems: [],
      taskStashItems: [],
    });
    expect(wrongGunNoStash.overallStatus).toBe("missing");
    expect(wrongGunNoStash.checks.find((c) => c.kind === "weapon")?.status).toBe("missing");
    expect(wrongGunNoStash.checks.find((c) => c.kind === "weapon_mod")?.status).toBe("missing");

    // 3. Wrong gun equipped, required shotgun + suppressor both in stash -> both pack_from_stash
    const wrongGunInStash = evaluateRaidLoadout(
      "bigmap",
      index,
      statusMaps,
      [
        { templateId: mp153Tpl, count: 1, foundInRaid: false },
        { templateId: salveTpl, count: 1, foundInRaid: false },
      ],
      {
        equippedWeapons: [
          {
            slotId: "FirstPrimaryWeapon",
            templateId: akmTpl,
            label: "AKM",
            attachedMods: [],
          },
        ],
        equippedGear: [],
        carriedItems: [],
        taskRaidItems: [],
        taskStashItems: [],
      }
    );
    expect(wrongGunInStash.overallStatus).toBe("attention");
    expect(wrongGunInStash.checks.find((c) => c.kind === "weapon")?.status).toBe("pack_from_stash");
    expect(wrongGunInStash.checks.find((c) => c.kind === "weapon_mod")?.status).toBe(
      "pack_from_stash"
    );

    // 4. Correct gun equipped bare, suppressor missing from stash -> weapon ready, weapon_mod missing
    const bareGunNoMod = evaluateRaidLoadout("bigmap", index, statusMaps, [], {
      equippedWeapons: [
        {
          slotId: "FirstPrimaryWeapon",
          templateId: mp153Tpl,
          label: "MP-153",
          attachedMods: [],
        },
      ],
      equippedGear: [],
      carriedItems: [],
      taskRaidItems: [],
      taskStashItems: [],
    });
    expect(bareGunNoMod.checks.find((c) => c.kind === "weapon")?.status).toBe("ready");
    expect(bareGunNoMod.checks.find((c) => c.kind === "weapon_mod")?.status).toBe("missing");

    // 5. Required weapon has BOTH valid inclusive mod AND forbidden exclusive mod -> forbidden_mod + partial weapon_mod
    const mixedForbidden = evaluateRaidLoadout("bigmap", index, statusMaps, [], {
      equippedWeapons: [
        {
          slotId: "FirstPrimaryWeapon",
          templateId: mp153Tpl,
          label: "MP-153",
          attachedMods: [
            { templateId: salveTpl, label: "Salvo 12" },
            { templateId: tac30Tpl, label: "TAC-30" },
          ],
        },
      ],
      equippedGear: [],
      carriedItems: [],
      taskRaidItems: [],
      taskStashItems: [],
    });
    expect(mixedForbidden.overallStatus).toBe("forbidden");
    const forbiddenSilent = mixedForbidden.checks.find((c) => c.kind === "forbidden_mod")!;
    expect(forbiddenSilent.status).toBe("forbidden_equipped");
    expect(forbiddenSilent.offendingItems).toEqual(["TAC-30"]);
    expect(mixedForbidden.checks.find((c) => c.kind === "weapon_mod")?.status).toBe("partial");

    // 6. Tarkov Shooter - Part 1 exclusive scope check names offending scope
    const ts1Violation = evaluateRaidLoadout("woods", index, statusMaps, [], {
      equippedWeapons: [
        {
          slotId: "FirstPrimaryWeapon",
          templateId: mosinTpl,
          label: "Mosin",
          attachedMods: [{ templateId: puScopeTpl, label: "PU 3.5x" }],
        },
      ],
      equippedGear: [],
      carriedItems: [],
      taskRaidItems: [],
      taskStashItems: [],
    });
    expect(ts1Violation.overallStatus).toBe("forbidden");
    const ts1Forbidden = ts1Violation.checks.find((c) => c.kind === "forbidden_mod")!;
    expect(ts1Forbidden.status).toBe("forbidden_equipped");
    expect(ts1Forbidden.offendingItems).toEqual(["PU 3.5x"]);
    expect(ts1Forbidden.label).toContain("PU 3.5x");
  });

  it("evaluates multi-piece Setup gear, exclusive armor/thermal violations, and bring/plant containers", () => {
    const ushankaTpl = "tpl-ushanka";
    const scavVestTpl = "tpl-scav-vest";
    const pacaTpl = "tpl-paca";
    const nvgTpl = "tpl-n15";
    const markerTpl = "tpl-marker";
    const jammerTpl = "tpl-jammer";
    const caseTpl = "tpl-task-case";

    const tasks: TaskBranchDto[] = [
      makeTask("q-setup", "Setup", PRAPOR_ID, [
        {
          objectiveId: "obj-setup",
          conditionId: "c-setup",
          rootConditionId: "c-setup",
          taskId: "q-setup",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "Kills",
          targetTaskId: null,
          conditionText: "Eliminate PMCs wearing Ushanka and Scav vest",
          requiredCount: 8,
          requiredItems: null,
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
          raidConstraints: {
            equipmentGroups: [[ushankaTpl, scavVestTpl]],
            equipmentGroupLabels: [["Ushanka", "Scav vest"]],
          },
        },
      ]),
      makeTask("q-unprotected", "Unprotected but Dangerous", THERAPIST_ID, [
        {
          objectiveId: "obj-unprotected",
          conditionId: "c-unprotected",
          rootConditionId: "c-unprotected",
          taskId: "q-unprotected",
          map: { id: "woods", name: "Woods", source: "LocationId" },
          taskType: "Kills",
          targetTaskId: null,
          conditionText: "Eliminate Scavs without body armor or NVGs",
          requiredCount: 5,
          requiredItems: null,
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
          raidConstraints: {
            equipmentExclusiveGroups: [[pacaTpl], [nvgTpl]],
            equipmentExclusiveGroupLabels: [["PACA Soft Armor"], ["N-15 NVG"]],
          },
        },
      ]),
      makeTask("q-bring", "Supply Drop", PRAPOR_ID, [
        {
          objectiveId: "obj-jammer",
          conditionId: "c-jammer",
          rootConditionId: "c-jammer",
          taskId: "q-bring",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "PlaceBeacon",
          targetTaskId: null,
          conditionText: "Plant 2 Signal Jammers",
          requiredCount: 2,
          requiredItems: [
            {
              targetItemTpls: [jammerTpl],
              targetItemLabels: ["Signal Jammer"],
              quantity: 2,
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
          objectiveId: "obj-marker-miss",
          conditionId: "c-marker-miss",
          rootConditionId: "c-marker-miss",
          taskId: "q-bring",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "LeaveItemAtLocation",
          targetTaskId: null,
          conditionText: "Place 1 Marker",
          requiredCount: 1,
          requiredItems: [
            {
              targetItemTpls: [markerTpl],
              targetItemLabels: ["MS2000 Marker"],
              quantity: 1,
              foundInRaid: false,
              targetMatch: "AnyOf",
            },
          ],
          completionState: "Unknown",
          conditionIndex: 1,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
        {
          objectiveId: "obj-case",
          conditionId: "c-case",
          rootConditionId: "c-case",
          taskId: "q-bring",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "LeaveItemAtLocation",
          targetTaskId: null,
          conditionText: "Stash Quest Case",
          requiredCount: 1,
          requiredItems: [
            {
              targetItemTpls: [caseTpl],
              targetItemLabels: ["Quest Case"],
              quantity: 1,
              foundInRaid: false,
              targetMatch: "AnyOf",
              isTaskItem: true,
            },
          ],
          completionState: "Unknown",
          conditionIndex: 2,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
      ]),
    ];

    const index = makeIndex(tasks);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-setup",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-unprotected",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-bring",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    // Ready multi-piece gear + rig/pocket jammer (not secure container) + task item in taskRaidItems + missing marker
    const customsPartial = evaluateRaidLoadout(
      "bigmap",
      index,
      statusMaps,
      [{ templateId: jammerTpl, count: 1, foundInRaid: false }],
      {
        equippedWeapons: [],
        equippedGear: [
          { templateId: ushankaTpl, label: "Ushanka", slotId: "Headwear" },
          { templateId: scavVestTpl, label: "Scav vest", slotId: "TacticalVest" },
        ],
        carriedItems: [
          {
            templateId: jammerTpl,
            label: "Signal Jammer",
            count: 1,
            firCount: 0,
            inSecuredContainerCount: 0,
          },
        ],
        taskRaidItems: [{ itemId: "qc-1", templateId: caseTpl, label: "Quest Case" }],
        taskStashItems: [],
      }
    );

    const setupReady = customsPartial.checks.find((c) => c.objectiveId === "obj-setup")!;
    expect(setupReady.status).toBe("ready");
    expect(setupReady.matchedItems).toEqual(["Ushanka", "Scav vest"]);

    const jammerPartial = customsPartial.checks.find((c) => c.objectiveId === "obj-jammer")!;
    expect(jammerPartial.status).toBe("partial");
    expect(jammerPartial.packedCount).toBe(1);
    expect(jammerPartial.inSecuredContainerCount).toBe(0);

    const markerMissing = customsPartial.checks.find((c) => c.objectiveId === "obj-marker-miss")!;
    expect(markerMissing.status).toBe("missing");

    const caseReady = customsPartial.checks.find((c) => c.objectiveId === "obj-case")!;
    expect(caseReady.kind).toBe("task_item");
    expect(caseReady.status).toBe("ready");
    expect(caseReady.packedCount).toBe(1);
    expect(caseReady.inTaskStashCount).toBe(0);

    // Jammer packed in pockets/rig (2/2, inSecuredContainerCount: 0) vs missing task item
    const rigPackedEval = evaluateRaidLoadout("bigmap", index, statusMaps, [], {
      equippedWeapons: [],
      equippedGear: [{ templateId: ushankaTpl, label: "Ushanka", slotId: "Headwear" }],
      carriedItems: [
        {
          templateId: jammerTpl,
          label: "Signal Jammer",
          count: 2,
          firCount: 0,
          inSecuredContainerCount: 0,
        },
      ],
      taskRaidItems: [],
      taskStashItems: [],
    });
    const setupMissingVest = rigPackedEval.checks.find((c) => c.objectiveId === "obj-setup")!;
    expect(setupMissingVest.status).toBe("partial");
    expect(setupMissingVest.matchedItems).toEqual(["Ushanka"]);
    expect(setupMissingVest.missingItems).toEqual(["Scav vest"]);

    const jammerRigReady = rigPackedEval.checks.find((c) => c.objectiveId === "obj-jammer")!;
    expect(jammerRigReady.status).toBe("ready");
    expect(jammerRigReady.inSecuredContainerCount).toBe(0);
    expect(jammerRigReady.detail).not.toContain("secure container");

    const caseMissing = rigPackedEval.checks.find((c) => c.objectiveId === "obj-case")!;
    expect(caseMissing.status).toBe("missing");

    // Exclusive gear check on Woods: wearing PACA armor triggers forbidden_gear naming PACA Soft Armor
    const woodsArmorViolation = evaluateRaidLoadout("woods", index, statusMaps, [], {
      equippedWeapons: [],
      equippedGear: [{ templateId: pacaTpl, label: "PACA Soft Armor", slotId: "ArmorVest" }],
      carriedItems: [],
      taskRaidItems: [],
      taskStashItems: [],
    });
    expect(woodsArmorViolation.overallStatus).toBe("forbidden");
    const armorCheck = woodsArmorViolation.checks.find((c) => c.kind === "forbidden_gear")!;
    expect(armorCheck.status).toBe("forbidden_equipped");
    expect(armorCheck.offendingItems).toEqual(["PACA Soft Armor"]);
  });

  it("handles null loadout and deterministic riskSignature in analyzeTaskInventory, plus negative qualifier/FIR cases in findHandInReadyObjectives", () => {
    const salewaTpl = "tpl-salewa";
    const bandageTpl = "tpl-bandage";
    const dogtagTpl = "tpl-dogtag";
    const watchTpl = "tpl-watch";
    const folderTpl = "tpl-folder";

    const tasks: TaskBranchDto[] = [
      makeTask("q-fir", "FIR Meds", THERAPIST_ID, [
        {
          objectiveId: "obj-fir",
          conditionId: "c-fir",
          rootConditionId: "c-fir",
          taskId: "q-fir",
          map: null,
          taskType: "HandoverItem",
          targetTaskId: null,
          conditionText: "Hand over 2 FIR Salewas",
          requiredCount: 2,
          requiredItems: [
            {
              targetItemTpls: [salewaTpl],
              targetItemLabels: ["Salewa"],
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
      ]),
      makeTask("q-nonfir", "Standard Meds", THERAPIST_ID, [
        {
          objectiveId: "obj-nonfir",
          conditionId: "c-nonfir",
          rootConditionId: "c-nonfir",
          taskId: "q-nonfir",
          map: null,
          taskType: "HandoverItem",
          targetTaskId: null,
          conditionText: "Hand over 2 Bandages",
          requiredCount: 2,
          requiredItems: [
            {
              targetItemTpls: [bandageTpl],
              targetItemLabels: ["Bandage"],
              quantity: 2,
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
      ]),
      makeTask("q-tags", "Dogtag Collection", PRAPOR_ID, [
        {
          objectiveId: "obj-tags",
          conditionId: "c-tags",
          rootConditionId: "c-tags",
          taskId: "q-tags",
          map: null,
          taskType: "HandoverItem",
          targetTaskId: null,
          conditionText: "Hand over Lv.15+ dogtag",
          requiredCount: 1,
          requiredItems: [
            {
              targetItemTpls: [dogtagTpl],
              targetItemLabels: ["Dogtag"],
              quantity: 1,
              foundInRaid: false,
              targetMatch: "AnyOf",
              dogtagLevel: 15,
            },
          ],
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
      ]),
      makeTask("q-watch", "Pocket Watch", PRAPOR_ID, [
        {
          objectiveId: "obj-watch",
          conditionId: "c-watch",
          rootConditionId: "c-watch",
          taskId: "q-watch",
          map: null,
          taskType: "HandoverItem",
          targetTaskId: null,
          conditionText: "Hand over Bronze pocket watch",
          requiredCount: 1,
          requiredItems: [
            {
              targetItemTpls: [watchTpl],
              targetItemLabels: ["Bronze pocket watch"],
              quantity: 1,
              foundInRaid: false,
              targetMatch: "AnyOf",
              isTaskItem: true,
            },
          ],
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
      ]),
      makeTask("q-future", "Future Delivery", PRAPOR_ID, [
        {
          objectiveId: "obj-future",
          conditionId: "c-future",
          rootConditionId: "c-future",
          taskId: "q-future",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "LeaveItemAtLocation",
          targetTaskId: null,
          conditionText: "Leave folder",
          requiredCount: 1,
          requiredItems: [
            {
              targetItemTpls: [folderTpl],
              targetItemLabels: ["Secure Folder"],
              quantity: 1,
              foundInRaid: false,
              targetMatch: "AnyOf",
              isTaskItem: true,
            },
          ],
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
      ]),
    ];

    const index = makeIndex(tasks);
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-fir", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      {
        taskId: "q-nonfir",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [
          {
            objectiveId: "obj-nonfir",
            conditionId: "c-nonfir",
            state: ObjectiveProgressState.InProgress,
            progress: { current: 1, required: 2, percent: 50 },
            quantity: { current: 1, required: 2 },
          },
        ],
      },
      { taskId: "q-tags", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      {
        taskId: "q-watch",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-future",
        status: TaskStatus.AvailableForStart,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    expect(analyzeTaskInventory(null, index, statusMaps)).toEqual({
      hasLoadoutData: false,
      raidItems: [],
      stashItems: [],
      atRiskCount: 0,
      stashCount: 0,
      turnInNowCount: 0,
      plantOnMapCount: 0,
      riskSignature: "",
    });

    const loadoutOrderA: PmcLoadoutSnapshotDto = {
      equippedWeapons: [],
      equippedGear: [],
      carriedItems: [],
      taskRaidItems: [
        { itemId: "i-2", templateId: folderTpl, label: "Secure Folder" },
        { itemId: "i-1", templateId: watchTpl, label: "Bronze pocket watch" },
      ],
      taskStashItems: [{ itemId: "s-1", templateId: watchTpl, label: "Bronze pocket watch" }],
    };
    const loadoutOrderB: PmcLoadoutSnapshotDto = {
      ...loadoutOrderA,
      taskRaidItems: [...loadoutOrderA.taskRaidItems].reverse(),
      taskStashItems: [],
    };

    const riskA = analyzeTaskInventory(loadoutOrderA, index, statusMaps);
    const riskB = analyzeTaskInventory(loadoutOrderB, index, statusMaps);
    expect(riskA.riskSignature).toBe(riskB.riskSignature);
    expect(riskA.raidItems.every((r) => r.isAtRiskInRaidPouch)).toBe(true);
    expect(riskA.stashItems.every((s) => !s.isAtRiskInRaidPouch)).toBe(true);
    // AvailableForStart (not yet accepted) recommends keep_safe rather than plant_on_map
    expect(riskA.raidItems.find((i) => i.itemId === "i-2")?.recommendedAction).toBe("keep_safe");

    // Non-FIR Salewas must NOT satisfy q-fir; Lv.10 dogtag must NOT satisfy q-tags;
    // 1 non-FIR Bandage satisfies remainingNeeded (2 - 1 = 1) on q-nonfir;
    // q-watch finds task item split across taskRaidItems (1) + taskStashItems (1)
    const stacks: RequiredItemInventoryStackDto[] = [
      { templateId: salewaTpl, count: 5, foundInRaid: false },
      { templateId: bandageTpl, count: 1, foundInRaid: false },
      { templateId: dogtagTpl, count: 3, foundInRaid: false, dogtagLevel: 10 },
    ];

    const handIns = findHandInReadyObjectives(index, statusMaps, stacks, loadoutOrderA);
    expect(handIns.byTaskId.has("q-fir")).toBe(false);
    expect(handIns.byTaskId.has("q-tags")).toBe(false);
    expect(handIns.byTaskId.get("q-nonfir")?.[0].remainingNeeded).toBe(1);
    const watchAlert = handIns.byTaskId.get("q-watch")?.[0];
    expect(watchAlert?.isTaskItem).toBe(true);
    expect(watchAlert?.inTaskRaidCount).toBe(1);
    expect(watchAlert?.inTaskStashCount).toBe(1);
    expect(watchAlert?.matchingOwned).toBe(2);

    // Without loadout, task-item alerts are omitted
    const handInsNoLoadout = findHandInReadyObjectives(index, statusMaps, stacks, null);
    expect(handInsNoLoadout.byTaskId.has("q-watch")).toBe(false);
    expect(handInsNoLoadout.byTaskId.has("q-nonfir")).toBe(true);
  });

  it("diffs cold-start empty profileId, kill counter progress, status transitions, and new objectives across indexVersion", () => {
    const qActive = makeTask("q-kills", "Kill Scavs", PRAPOR_ID, [
      {
        objectiveId: "o-kills",
        conditionId: "c-kills",
        rootConditionId: "c-kills",
        taskId: "q-kills",
        map: { id: "bigmap", name: "Customs", source: "LocationId" },
        taskType: "Kills",
        targetTaskId: null,
        conditionText: "Eliminate 5 Scavs",
        requiredCount: 5,
        requiredItems: null,
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);
    const qComplete = makeTask("q-done", "Debut", PRAPOR_ID, [
      {
        objectiveId: "o-done",
        conditionId: "c-done",
        rootConditionId: "c-done",
        taskId: "q-done",
        map: null,
        taskType: "Kills",
        targetTaskId: null,
        conditionText: "Eliminate 5 Scavs",
        requiredCount: 5,
        requiredItems: null,
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);
    const qAccept = makeTask("q-accept", "Accepted Quest", THERAPIST_ID, []);
    const qFail = makeTask("q-fail", "Failed Quest", THERAPIST_ID, []);

    const indexV1 = makeIndex([qActive, qComplete, qAccept, qFail], "v1");
    const qActiveWithNewObj: TaskBranchDto = {
      ...qActive,
      objectives: [
        ...qActive.objectives,
        {
          objectiveId: "o-new-in-v2",
          conditionId: "c-new-in-v2",
          rootConditionId: "c-new-in-v2",
          taskId: "q-kills",
          map: null,
          taskType: "VisitPlace",
          targetTaskId: null,
          conditionText: "Added in v2",
          requiredCount: 1,
          requiredItems: null,
          completionState: "Unknown",
          conditionIndex: 1,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
      ],
    };
    const indexV2 = makeIndex([qActiveWithNewObj, qComplete, qAccept, qFail], "v2");

    const prevStatus = buildLiveStatusMaps([
      {
        taskId: "q-kills",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [
          {
            objectiveId: "o-kills",
            conditionId: "c-kills",
            state: ObjectiveProgressState.InProgress,
            progress: { current: 1, required: 5, percent: 20 },
            quantity: { current: 1, required: 5 },
          },
        ],
      },
      {
        taskId: "q-done",
        status: TaskStatus.AvailableForFinish,
        completedConditionIds: [],
        objectives: [
          {
            objectiveId: "o-done",
            conditionId: "c-done",
            state: ObjectiveProgressState.InProgress,
            progress: { current: 4, required: 5, percent: 80 },
            quantity: { current: 4, required: 5 },
          },
        ],
      },
      {
        taskId: "q-accept",
        status: TaskStatus.AvailableForStart,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-fail",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const prev = buildRecapBaseline({
      profileId: "pmc-1",
      indexVersion: "v1",
      level: 10,
      experience: 50000,
      taskIndex: indexV1,
      statusMaps: prevStatus,
      capturedAtUtc: "2026-01-01T00:00:00Z",
    });

    // Cold-start empty profileId or identical baseline returns []
    expect(diffRecapBaselines({ ...prev, profileId: "" }, prev, indexV1)).toEqual([]);
    expect(diffRecapBaselines(prev, prev, indexV1)).toEqual([]);

    const nextStatus = buildLiveStatusMaps([
      {
        taskId: "q-kills",
        status: TaskStatus.Started,
        completedConditionIds: ["c-new-in-v2"],
        objectives: [
          {
            objectiveId: "o-kills",
            conditionId: "c-kills",
            state: ObjectiveProgressState.InProgress,
            progress: { current: 3, required: 5, percent: 60 },
            quantity: { current: 3, required: 5 },
          },
          {
            objectiveId: "o-new-in-v2",
            conditionId: "c-new-in-v2",
            state: ObjectiveProgressState.Complete,
            progress: { current: 1, required: 1, percent: 100 },
            quantity: { current: 1, required: 1 },
          },
        ],
      },
      {
        taskId: "q-done",
        status: TaskStatus.Success,
        completedConditionIds: ["c-done"],
        objectives: [
          {
            objectiveId: "o-done",
            conditionId: "c-done",
            state: ObjectiveProgressState.Complete,
            progress: { current: 5, required: 5, percent: 100 },
            quantity: { current: 5, required: 5 },
          },
        ],
      },
      {
        taskId: "q-accept",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-fail",
        status: TaskStatus.FailRestartable,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const next = buildRecapBaseline({
      profileId: "pmc-1",
      indexVersion: "v2",
      level: 10,
      experience: 51200,
      taskIndex: indexV2,
      statusMaps: nextStatus,
      capturedAtUtc: "2026-01-01T00:15:00Z",
    });

    const events = diffRecapBaselines(prev, next, indexV2);
    expect(
      events.some(
        (e) =>
          e.kind === "objective_progress" &&
          e.taskId === "q-kills" &&
          e.delta === 2 &&
          e.detail?.includes("(3/5)")
      )
    ).toBe(true);
    expect(events.some((e) => e.kind === "task_completed" && e.taskId === "q-done")).toBe(true);
    // Suppresses redundant objective_completed when task itself transitions to Success
    expect(events.some((e) => e.kind === "objective_completed" && e.taskId === "q-done")).toBe(
      false
    );
    expect(events.some((e) => e.kind === "task_started" && e.taskId === "q-accept")).toBe(true);
    expect(events.some((e) => e.kind === "task_failed" && e.taskId === "q-fail")).toBe(true);
    // indexVersion mismatch guard also prevents newly indexed objectives from firing spurious completions
    expect(events.some((e) => e.id.includes("o-new-in-v2"))).toBe(false);
  });

  it("diffs hideout upgrades, newly ready upgrades, and newly ready crafts while safely skipping legacy baselines", () => {
    const index = makeIndex([], "h-recap-1");
    const statusMaps = buildLiveStatusMaps([]);

    const prevHideout: HideoutProgressResponseDto = {
      apiVersion: "1.0.0",
      hideoutVersion: "hv-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      profile: { profileId: "pmc-1", nickname: "Nyx", side: "Usec", level: 10 },
      areas: [
        {
          type: 5,
          name: "Heating",
          currentLevel: 0,
          maxLevel: 3,
          progress01: 0,
          isConstructing: true,
          currentStageDescription: "",
          nextStage: { level: 1, description: "Lv1", requirements: [] },
          upcomingStages: [],
          canUpgradeNow: false,
        },
        {
          type: 10,
          name: "Workbench",
          currentLevel: 1,
          maxLevel: 3,
          progress01: 0.33,
          isConstructing: false,
          currentStageDescription: "",
          nextStage: { level: 2, description: "Lv2", requirements: [] },
          upcomingStages: [],
          canUpgradeNow: false,
        },
      ],
      activeCrafts: [
        {
          recipeId: "recipe-wires",
          areaType: 10,
          areaName: "Workbench",
          endProductTpl: "tpl-wires",
          productLabel: "Wires",
          count: 8,
          startTimestampUnix: 1000,
          productionTimeSeconds: 600,
          completeTimeUnix: 1600,
          isReadyToCollect: false,
          isContinuous: false,
          isScavCase: false,
          isCultistCircle: false,
        },
      ],
    };

    const nextHideout: HideoutProgressResponseDto = {
      ...prevHideout,
      hideoutVersion: "hv-2",
      areas: [
        {
          type: 5,
          name: "Heating",
          currentLevel: 1,
          maxLevel: 3,
          progress01: 0.33,
          isConstructing: false,
          currentStageDescription: "",
          nextStage: { level: 2, description: "Lv2", requirements: [] },
          upcomingStages: [],
          canUpgradeNow: false,
        },
        {
          type: 10,
          name: "Workbench",
          currentLevel: 1,
          maxLevel: 3,
          progress01: 0.33,
          isConstructing: false,
          currentStageDescription: "",
          nextStage: { level: 2, description: "Lv2", requirements: [] },
          upcomingStages: [],
          canUpgradeNow: true,
        },
      ],
      activeCrafts: [
        {
          recipeId: "recipe-wires",
          areaType: 10,
          areaName: "Workbench",
          endProductTpl: "tpl-wires",
          productLabel: "Wires",
          count: 8,
          startTimestampUnix: 1000,
          productionTimeSeconds: 600,
          completeTimeUnix: 1600,
          isReadyToCollect: true,
          isContinuous: false,
          isScavCase: false,
          isCultistCircle: false,
        },
      ],
    };

    // Legacy baseline (without hideoutLevels) must upgrade seamlessly with ZERO false hideout events
    const legacyPrev = buildRecapBaseline({
      profileId: "pmc-1",
      indexVersion: "h-recap-1",
      level: 10,
      experience: 50000,
      taskIndex: index,
      statusMaps,
      capturedAtUtc: "2026-01-01T00:00:00Z",
    });
    expect(legacyPrev.hideoutLevels).toBeUndefined();

    const next = buildRecapBaseline({
      profileId: "pmc-1",
      indexVersion: "h-recap-1",
      level: 10,
      experience: 50000,
      taskIndex: index,
      statusMaps,
      hideoutProgress: nextHideout,
      capturedAtUtc: "2026-01-01T00:20:00Z",
    });

    const fromLegacyEvents = diffRecapBaselines(
      legacyPrev,
      next,
      index,
      statusMaps,
      [],
      null,
      nextHideout
    );
    expect(fromLegacyEvents).toEqual([]);

    // Full Hideout baseline diff emits hideout_upgraded, hideout_ready, and craft_ready
    const prev = buildRecapBaseline({
      profileId: "pmc-1",
      indexVersion: "h-recap-1",
      level: 10,
      experience: 50000,
      taskIndex: index,
      statusMaps,
      hideoutProgress: prevHideout,
      capturedAtUtc: "2026-01-01T00:00:00Z",
    });
    const events = diffRecapBaselines(prev, next, index, statusMaps, [], null, nextHideout);

    expect(
      events.some(
        (e) =>
          e.kind === "hideout_upgraded" &&
          e.title === "Heating" &&
          e.detail === "Lv.0 → Lv.1" &&
          e.delta === 1
      )
    ).toBe(true);
    expect(events.some((e) => e.kind === "hideout_ready" && e.title === "Workbench Lv.2")).toBe(
      true
    );
    expect(
      events.some(
        (e) =>
          e.kind === "craft_ready" && e.title === "Wires" && e.tpl === "tpl-wires" && e.delta === 8
      )
    ).toBe(true);

    // Re-diffing against the same next state must NOT re-emit hideout_upgraded, hideout_ready, or craft_ready
    expect(diffRecapBaselines(next, next, index, statusMaps, [], null, nextHideout)).toEqual([]);

    // Multi-level upgrade (delta > 1), newly added areaType ignored, count: 1 omits delta, and null hideoutProgress fallback
    const laterHideout: HideoutProgressResponseDto = {
      ...nextHideout,
      hideoutVersion: "hv-3",
      areas: [
        {
          ...nextHideout.areas[0],
          currentLevel: 3, // Lv.1 -> Lv.3 (delta: 2)
        },
        nextHideout.areas[1],
        {
          type: 99, // New area not present in next.hideoutLevels -> no spurious hideout_upgraded
          name: "New Station",
          currentLevel: 2,
          maxLevel: 2,
          progress01: 1,
          isConstructing: false,
          currentStageDescription: "",
          nextStage: null,
          upcomingStages: [],
          canUpgradeNow: true,
        },
      ],
      activeCrafts: [
        ...nextHideout.activeCrafts!,
        {
          recipeId: "recipe-single",
          areaType: 7,
          areaName: "Medstation",
          endProductTpl: "tpl-salewa",
          productLabel: "Salewa",
          count: 1,
          startTimestampUnix: 1200,
          productionTimeSeconds: 300,
          completeTimeUnix: 1500,
          isReadyToCollect: true,
          isContinuous: false,
          isScavCase: false,
          isCultistCircle: false,
        },
      ],
    };
    const later = buildRecapBaseline({
      profileId: "pmc-1",
      indexVersion: "h-recap-1",
      level: 10,
      experience: 50000,
      taskIndex: index,
      statusMaps,
      hideoutProgress: laterHideout,
      capturedAtUtc: "2026-01-01T00:30:00Z",
    });

    const laterEvents = diffRecapBaselines(next, later, index, statusMaps, [], null, laterHideout);
    expect(
      laterEvents.some(
        (e) =>
          e.kind === "hideout_upgraded" &&
          e.title === "Heating" &&
          e.detail === "Lv.1 → Lv.3" &&
          e.delta === 2
      )
    ).toBe(true);
    expect(
      laterEvents.some((e) => e.kind === "hideout_upgraded" && e.title === "New Station")
    ).toBe(false);
    const singleCraftEvent = laterEvents.find(
      (e) => e.kind === "craft_ready" && e.title === "Salewa"
    );
    expect(singleCraftEvent).toBeDefined();
    expect(singleCraftEvent?.delta).toBeUndefined();
    expect(
      laterEvents.some((e) => e.kind === "hideout_ready" && e.title === "Workbench Lv.2")
    ).toBe(false);

    // Null hideoutProgress fallback still emits events using raw station type / recipeId
    const fallbackEvents = diffRecapBaselines(next, later, index, statusMaps, [], null, null);
    expect(
      fallbackEvents.some((e) => e.kind === "hideout_upgraded" && e.title === "Station 5")
    ).toBe(true);
    expect(
      fallbackEvents.some((e) => e.kind === "craft_ready" && e.title === "recipe-single")
    ).toBe(true);
  });

  it("diffs unlocked achievements and suppresses false events when prev.unlockedAchievementIds is undefined", () => {
    const index = makeIndex([], "ach-recap-1");
    const statusMaps = buildLiveStatusMaps([]);

    const prevAchievements: AchievementProgressResponseDto = {
      apiVersion: "1.0.0",
      achievementsVersion: "av-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      profile: { profileId: "pmc-1", nickname: "Nyx", side: "Usec", level: 15 },
      summary: {
        total: 2,
        unlocked: 1,
        commonTotal: 1,
        commonUnlocked: 1,
        rareTotal: 1,
        rareUnlocked: 0,
        legendaryTotal: 0,
        legendaryUnlocked: 0,
      },
      achievements: [
        {
          achievementId: "ach-already",
          name: "Welcome to Tarkov",
          description: "Die in Tarkov for the first time",
          rarity: "Common",
          side: "All",
          hidden: false,
          isCustom: false,
          index: 0,
          imageUrl: null,
          isUnlocked: true,
          unlockedAtUnix: 1700000000,
          progressPercent: 100,
          showConditions: true,
          showProgress: true,
          progressBarEnabled: false,
          conditions: [],
          rewards: [],
        },
        {
          achievementId: "ach-boss",
          name: "King of Dorms",
          description: "Eliminate Reshala",
          rarity: "Rare",
          side: "Pmc",
          hidden: false,
          isCustom: false,
          index: 1,
          imageUrl: null,
          isUnlocked: false,
          unlockedAtUnix: null,
          progressPercent: 0,
          showConditions: true,
          showProgress: true,
          progressBarEnabled: false,
          conditions: [],
          rewards: [],
        },
      ],
    };

    const nextAchievements: AchievementProgressResponseDto = {
      ...prevAchievements,
      achievementsVersion: "av-2",
      summary: {
        ...prevAchievements.summary,
        unlocked: 2,
        rareUnlocked: 1,
      },
      achievements: [
        prevAchievements.achievements[0],
        {
          ...prevAchievements.achievements[1],
          isUnlocked: true,
          unlockedAtUnix: 1700003600,
          progressPercent: 100,
        },
      ],
    };

    // Legacy baseline without achievementsProgress has undefined unlockedAchievementIds -> zero false events
    const legacyPrev = buildRecapBaseline({
      profileId: "pmc-1",
      indexVersion: "ach-recap-1",
      level: 15,
      experience: 100000,
      taskIndex: index,
      statusMaps,
      capturedAtUtc: "2026-01-01T00:00:00Z",
    });
    expect(legacyPrev.unlockedAchievementIds).toBeUndefined();

    const next = buildRecapBaseline(
      {
        profileId: "pmc-1",
        indexVersion: "ach-recap-1",
        level: 15,
        experience: 100000,
        taskIndex: index,
        statusMaps,
        capturedAtUtc: "2026-01-01T00:10:00Z",
      },
      nextAchievements
    );
    expect(next.unlockedAchievementIds).toEqual(["ach-already", "ach-boss"]);

    expect(
      diffRecapBaselines(legacyPrev, next, index, statusMaps, [], null, null, nextAchievements)
    ).toEqual([]);

    // Baseline with prevAchievements emits achievement_unlocked ONLY for newly unlocked ach-boss
    const prev = buildRecapBaseline({
      profileId: "pmc-1",
      indexVersion: "ach-recap-1",
      level: 15,
      experience: 100000,
      taskIndex: index,
      statusMaps,
      achievementsProgress: prevAchievements,
      capturedAtUtc: "2026-01-01T00:00:00Z",
    });
    expect(prev.unlockedAchievementIds).toEqual(["ach-already"]);

    const events = diffRecapBaselines(
      prev,
      next,
      index,
      statusMaps,
      [],
      null,
      null,
      nextAchievements
    );
    expect(events).toHaveLength(1);
    expect(events[0]).toMatchObject({
      kind: "achievement_unlocked",
      achievementId: "ach-boss",
      title: "King of Dorms",
      detail: "Achievement Unlocked · Rare",
    });

    // Re-diffing against the same snapshot emits nothing
    expect(
      diffRecapBaselines(next, next, index, statusMaps, [], null, null, nextAchievements)
    ).toEqual([]);
  });

  it("evaluates paid V-Ex exfil_fee checks across ready, pack_from_stash, and missing states", () => {
    const roublesTpl = "5449016a4bdc2d6f028b456f";
    const meta: RaidBoardMetaDto = {
      modVersion: "4.1.0",
      indexVersion: "vex-loadout-1",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorTaskId: "collector",
      traders: [{ traderId: PRAPOR_ID, name: "Prapor", slug: "prapor", order: 0, avatarUrl: null }],
      maps: [
        {
          mapId: "sandbox",
          name: "Ground Zero",
          order: 100,
          bannerUrl: null,
          isSynthetic: false,
          exfils: [
            {
              exitName: "Sandbox_VExit",
              displayName: "Police Cordon V-Ex",
              passageRequirement: "TransferItem",
              requiredItemTpl: roublesTpl,
              requiredItemLabel: "Roubles",
              requiredItemCount: 5000,
              eligibleForPmc: true,
            },
          ],
        },
      ],
      specialItemTpls: [],
    };
    const task = makeTask("q-vex", "Burning Rubber", PRAPOR_ID, [
      {
        objectiveId: "obj-vex",
        conditionId: "c-vex",
        rootConditionId: "c-vex",
        taskId: "q-vex",
        map: { id: "sandbox", name: "Ground Zero", source: "LocationId" },
        taskType: "ExitName",
        targetTaskId: null,
        exitName: "Sandbox_VExit",
        conditionText: "Extract at Police Cordon V-Ex",
        requiredCount: 1,
        requiredItems: null,
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);
    const tree: TaskTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "vex-loadout-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, taskCount: 1, leafCount: 1, unresolvedLeafCount: 0 },
      traders: [{ traderId: PRAPOR_ID, name: "Prapor", tasks: [task] }],
    };

    const index = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-vex", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
    ]);

    const emptyLoadout: PmcLoadoutSnapshotDto = {
      equippedWeapons: [],
      equippedGear: [],
      carriedItems: [],
      taskRaidItems: [],
      taskStashItems: [],
    };

    // 1. Ready when carried in secure container / pockets / rig / backpack >= 5,000
    const readyEval = evaluateRaidLoadout(
      "sandbox",
      index,
      statusMaps,
      [{ templateId: roublesTpl, count: 5000, foundInRaid: false }],
      {
        ...emptyLoadout,
        carriedItems: [
          {
            templateId: roublesTpl,
            label: "Roubles",
            count: 5000,
            firCount: 0,
            inSecuredContainerCount: 5000,
          },
        ],
      }
    );
    const readyFee = readyEval.checks.find((c) => c.kind === "exfil_fee")!;
    expect(readyFee).toBeDefined();
    expect(readyFee.status).toBe("ready");
    expect(readyFee.neededCount).toBe(5000);
    expect(readyFee.packedCount).toBe(5000);
    expect(readyFee.inSecuredContainerCount).toBe(5000);
    expect(readyFee.exfilDisplayName).toBe("Police Cordon V-Ex");

    // 2. Pack from stash when carried < 5,000 and stash has >= 5,000
    const stashEval = evaluateRaidLoadout(
      "sandbox",
      index,
      statusMaps,
      [{ templateId: roublesTpl, count: 12000, foundInRaid: false }],
      emptyLoadout
    );
    const stashFee = stashEval.checks.find((c) => c.kind === "exfil_fee")!;
    expect(stashFee.status).toBe("pack_from_stash");
    expect(stashFee.packedCount).toBe(0);
    expect(stashFee.inStashCount).toBe(12000);

    // 3. Missing when total owned < 5,000
    const missingEval = evaluateRaidLoadout(
      "sandbox",
      index,
      statusMaps,
      [{ templateId: roublesTpl, count: 2000, foundInRaid: false }],
      emptyLoadout
    );
    const missingFee = missingEval.checks.find((c) => c.kind === "exfil_fee")!;
    expect(missingFee.status).toBe("missing");
    expect(missingFee.inStashCount).toBe(2000);
    expect(missingEval.overallStatus).toBe("missing");
  });

  it("combines three Cultist knife plants on one task into a single 0/3 check", () => {
    const taskId = "cultist-knife-plants";
    const knife = {
      targetItemTpls: ["cultist-knife"],
      targetItemLabels: ["Cultist knife"],
      quantity: 1,
      foundInRaid: false,
      targetMatch: "AnyOf" as const,
    };
    const task = makeSharedTask({
      taskId,
      traderId: TEST_TRADER_IDS.SKIER,
      objectives: [0, 1, 2].map((index) =>
        makeObjective({
          objectiveId: `${taskId}-obj-${index}`,
          conditionId: `${taskId}-c-${index}`,
          taskId,
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "Plant",
          conditionText: `Plant knife at spot ${index + 1}`,
          conditionIndex: index,
          requiredItems: [knife],
        })
      ),
    });
    const { built } = makeTestIndex([task]);
    const evaluation = evaluateRaidLoadout(
      "bigmap",
      built,
      buildLiveStatusMaps([
        { taskId, status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      ]),
      [],
      makeLiveLoadout()
    );

    expect(evaluation.checks).toMatchObject([
      {
        taskId,
        kind: "bring_item",
        label: "Cultist knife",
        status: "missing",
        neededCount: 3,
        detail: "0/3 owned",
      },
    ]);
  });

  it("enforces durability on carried items, missing mandatory keys, and blocked required exfils before reporting ready", () => {
    const markerTpl = "5991b51486f77447b112d44f";
    const sv98Tpl = "tpl-sv98";
    const dorm206KeyTpl = "tpl-dorm-206-key";
    const backpackTpl = "tpl-raid-backpack";

    const customsExfils: MapExfilDto[] = [
      {
        exitName: "Sewer Manhole",
        displayName: "Sewer Manhole",
        requirements: [
          {
            passageRequirement: "Empty",
            requiredItemTpl: null,
            requiredItemLabel: null,
            requiredItemCount: 0,
            requiredSlot: "Backpack",
            requirementTip: "No backpack allowed",
          },
        ],
      },
    ];

    const qRaidWork = makeSharedTask({
      taskId: "q-raid-work",
      title: "Customs Deployment",
      requiredKeys: [
        {
          templateId: dorm206KeyTpl,
          label: "Dorm room 206 key",
          mapId: "bigmap",
          room: "2-story Dorms 206",
          optional: false,
        },
      ],
      objectives: [
        makeObjective({
          objectiveId: "o-plant",
          conditionId: "c-plant",
          taskId: "q-raid-work",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "Plant",
          conditionText: "Plant MS2000 Marker",
          requiredItems: [
            {
              targetItemTpls: [markerTpl],
              targetItemLabels: ["MS2000 Marker"],
              quantity: 1,
              foundInRaid: false,
              targetMatch: "Exact",
            },
          ],
        }),
        makeObjective({
          objectiveId: "o-leave-cond",
          conditionId: "c-leave-cond",
          taskId: "q-raid-work",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "LeaveItemAtLocationCondition",
          conditionText: "Stash SV-98 (>= 80% durability)",
          requiredItems: [
            {
              targetItemTpls: [sv98Tpl],
              targetItemLabels: ["SV-98"],
              quantity: 1,
              foundInRaid: false,
              minDurability: 80,
              targetMatch: "Exact",
            },
          ],
        }),
        makeObjective({
          objectiveId: "o-exfil-manhole",
          conditionId: "c-exfil-manhole",
          taskId: "q-raid-work",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "ExitName",
          exitName: "Sewer Manhole",
          conditionText: "Extract via Sewer Manhole",
        }),
      ],
    });

    const { built } = makeTestIndex([qRaidWork], {
      meta: {
        maps: [
          {
            mapId: "bigmap",
            name: "Customs",
            order: 1,
            bannerUrl: null,
            isSynthetic: false,
            exfils: customsExfils,
          },
        ],
      },
    });
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-raid-work",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    // Low-durability carried SV-98 (20%) must not borrow 95% stash copy
    const lowDurStacks: RequiredItemInventoryStackDto[] = [
      { templateId: markerTpl, count: 1, carriedCount: 1, foundInRaid: false },
      { templateId: sv98Tpl, count: 1, carriedCount: 1, foundInRaid: false, durabilityPercent: 20 },
      { templateId: sv98Tpl, count: 1, carriedCount: 0, foundInRaid: false, durabilityPercent: 95 },
    ];
    const baseLoadout = makeLiveLoadout({
      carriedItems: [
        {
          templateId: markerTpl,
          label: "MS2000 Marker",
          count: 1,
          firCount: 0,
          inSecuredContainerCount: 1,
        },
        { templateId: sv98Tpl, label: "SV-98", count: 1, firCount: 0, inSecuredContainerCount: 0 },
      ],
    });

    const evalLowDur = evaluateRaidLoadout("bigmap", built, statusMaps, lowDurStacks, baseLoadout);
    const sv98Check = evalLowDur.checks.find((c) => c.objectiveId === "o-leave-cond")!;
    expect(sv98Check.status).toBe("pack_from_stash");
    expect(sv98Check.packedCount).toBe(0);
    expect(sv98Check.inStashCount).toBe(1);

    // Exhausted mandatory key blocks overallStatus === "ready" even when all items are packed
    const allReadyStacks: RequiredItemInventoryStackDto[] = [
      { templateId: markerTpl, count: 1, carriedCount: 1, foundInRaid: false },
      { templateId: sv98Tpl, count: 1, carriedCount: 1, foundInRaid: false, durabilityPercent: 95 },
    ];
    const exhaustedKeys: OwnedKeyStatusDto[] = [
      {
        templateId: dorm206KeyTpl,
        inPouchCount: 0,
        inStashCount: 0,
        carriedCount: 0,
        exhaustedCount: 1,
        remainingUses: 0,
        maxUses: 40,
      },
    ];
    const prepMissingKey = buildRaidPrepSummary("bigmap", built, statusMaps, allReadyStacks, {
      ownedKeys: exhaustedKeys,
      loadout: baseLoadout,
    })!;
    const evalMissingKey = evaluateRaidLoadout(
      "bigmap",
      built,
      statusMaps,
      allReadyStacks,
      baseLoadout,
      { plan: prepMissingKey }
    );
    expect(evalMissingKey.checks.every((c) => c.status === "ready")).toBe(true);
    expect(evalMissingKey.missingMandatoryKeyCount).toBe(1);
    expect(evalMissingKey.overallStatus).toBe("missing");

    // Ready key + backpack blocking Sewer Manhole -> blockedRequiredExfilCount: 1, overallStatus: "missing"
    const loadoutBlockingManhole = makeLiveLoadout({
      ...baseLoadout,
      equippedGear: [{ templateId: backpackTpl, label: "6Sh118", slotId: "Backpack" }],
    });
    const readyKeys: OwnedKeyStatusDto[] = [
      {
        templateId: dorm206KeyTpl,
        inPouchCount: 1,
        inStashCount: 0,
        carriedCount: 0,
        exhaustedCount: 0,
        remainingUses: 40,
        pouchRemainingUses: 40,
        maxUses: 40,
      },
    ];
    const prepBlockedExfil = buildRaidPrepSummary("bigmap", built, statusMaps, allReadyStacks, {
      ownedKeys: readyKeys,
      loadout: loadoutBlockingManhole,
    })!;
    const evalBlockedExfil = evaluateRaidLoadout(
      "bigmap",
      built,
      statusMaps,
      allReadyStacks,
      loadoutBlockingManhole,
      { plan: prepBlockedExfil }
    );
    expect(evalBlockedExfil.missingMandatoryKeyCount).toBe(0);
    expect(evalBlockedExfil.blockedRequiredExfilCount).toBe(1);
    expect(evalBlockedExfil.overallStatus).toBe("missing");
  });

  it("summarizes multi-weapon OR alternatives with slash separator and exposes acceptedAlternatives", () => {
    const setupTask = makeTask("q-setup", "Setup", PRAPOR_ID, [
      {
        objectiveId: "obj-setup",
        conditionId: "c-setup",
        rootConditionId: "c-setup",
        taskId: "q-setup",
        map: { id: "bigmap", name: "Customs", source: "LocationId" },
        taskType: "Kills",
        targetTaskId: null,
        conditionText: "Eliminate PMCs with Scav weapons",
        requiredCount: 15,
        requiredItems: null,
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
        raidConstraints: {
          weaponTpls: ["w-133", "w-153", "w-155", "w-43", "w-sks"],
          weaponLabels: [
            "MP-133 12ga shotgun",
            "MP-153 12ga shotgun",
            "MP-155 12ga shotgun",
            "MP-43-1C shotgun",
            "OP-SKS carbine",
          ],
        },
      },
    ]);

    const built = makeIndex([setupTask]);
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-setup", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
    ]);
    const evalRes = evaluateRaidLoadout(
      "bigmap",
      built,
      statusMaps,
      [],
      makeLiveLoadout({ equippedWeapons: [], equippedGear: [], carriedItems: [] })
    );
    const weaponCheck = evalRes.checks.find((c) => c.kind === "weapon");
    expect(weaponCheck).toBeDefined();
    expect(weaponCheck?.label).toBe("MP-133 12ga shotgun / MP-153 12ga shotgun (+3)");
    expect(weaponCheck?.label).not.toContain(" + ");
    expect(weaponCheck?.acceptedAlternatives).toHaveLength(5);
  });
});
