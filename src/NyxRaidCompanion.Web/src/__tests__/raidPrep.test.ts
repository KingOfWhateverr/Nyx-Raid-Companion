import { describe, expect, it } from "vitest";
import {
  buildLockedMapUnlockMap,
  buildRaidPrepSummary,
  collectAllMapExfilRequirements,
  collectMapExfilRequirements,
  detectMapSynergies,
  extractActiveStoryMapItems,
  inferEliminationTargets,
  isBringIntoRaidObjectiveType,
  rankRecommendedRaidMaps,
  summarizeConstraintGroups,
} from "../domain/raidPrep";
import { buildLiveStatusMaps, buildTaskIndex } from "../domain/taskIndex";
import type {
  CashBalancesDto,
  MapExfilDto,
  OwnedKeyStatusDto,
  PmcLoadoutSnapshotDto,
  RaidBoardMetaDto,
  RepeatableTaskDto,
  RequiredItemInventoryStackDto,
  TaskBranchDto,
  TaskConditionNodeDto,
  TaskStatusTaskDto,
  TaskTreeIndexResponseDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import {
  makeHandoverObjective,
  makeLiveLoadout,
  makeObjective,
  makeStoryFixture,
  makeStoryStep,
  makeTask,
  makeTestIndex,
  TEST_TRADER_IDS,
} from "./helpers/fixtures";

function makeRaidPrepFixture() {
  const praporId = "54cb50c76803fa8b248b4571";
  const markerTpl = "5991b51486f77447b112d44f";
  const wifiTpl = "5b4391a586f7745321235ab2";

  const tasks: TaskBranchDto[] = [
    {
      taskId: "q-bp-depot",
      taskName: "BP Depot",
      title: "BP Depot",
      traderId: praporId,
      minLevel: 5,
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
      objectives: [
        {
          objectiveId: "obj-bp-1",
          conditionId: "c1",
          rootConditionId: "c1",
          taskId: "q-bp-depot",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "PlaceBeacon",
          targetTaskId: null,
          conditionText: "Mark fuel tank 1 on Customs",
          requiredCount: 1,
          requiredItems: [
            {
              targetItemTpls: [markerTpl],
              targetItemLabels: ["MS2000 Marker"],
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
          objectiveId: "obj-bp-done",
          conditionId: "c2",
          rootConditionId: "c2",
          taskId: "q-bp-depot",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "PlaceBeacon",
          targetTaskId: null,
          conditionText: "Already marked fuel tank",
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
      ],
      failConditions: [],
      failRules: [],
    },
    {
      taskId: "q-checking",
      taskName: "Checking",
      title: "Checking",
      traderId: praporId,
      minLevel: 2,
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
      objectives: [
        {
          objectiveId: "obj-watch",
          conditionId: "c-watch",
          rootConditionId: "c-watch",
          taskId: "q-checking",
          map: {
            id: null,
            name: null,
            source: "MultipleMaps",
            ids: ["bigmap", "factory4_night"],
            names: ["Customs", "Factory"],
          },
          taskType: "FindItem",
          targetTaskId: null,
          conditionText: "Obtain the Bronze pocket watch (Requires Machinery key)",
          requiredCount: 1,
          requiredItems: [
            {
              targetItemTpls: ["590de7e986f7741b096e5f63"],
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
        {
          objectiveId: "obj-kills",
          conditionId: "c-kills",
          rootConditionId: "c-kills",
          taskId: "q-checking",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "Kill",
          targetTaskId: null,
          conditionText: "Eliminate 5 Scavs on Customs",
          requiredCount: 5,
          requiredItems: null,
          completionState: "Unknown",
          conditionIndex: 1,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
      ],
      failConditions: [],
      failRules: [],
    },
    {
      taskId: "q-upcoming",
      taskName: "Upcoming Plant",
      title: "Upcoming Plant",
      traderId: praporId,
      minLevel: 7,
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
      objectives: [
        {
          objectiveId: "obj-wifi",
          conditionId: "c-wifi",
          rootConditionId: "c-wifi",
          taskId: "q-upcoming",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "LeaveItemAtLocation",
          targetTaskId: null,
          conditionText: "Plant WI-FI Camera",
          requiredCount: 1,
          requiredItems: [
            {
              targetItemTpls: [wifiTpl],
              targetItemLabels: ["WI-FI Camera"],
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
      ],
      failConditions: [],
      failRules: [],
    },
  ];

  const meta: RaidBoardMetaDto = {
    modVersion: "4.1.0",
    indexVersion: "raidprep-1",
    indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
    collectorTaskId: "collector",
    traders: [{ traderId: praporId, name: "Prapor", slug: "prapor", order: 0, avatarUrl: null }],
    maps: [
      { mapId: "bigmap", name: "Customs", order: 101, bannerUrl: null, isSynthetic: false },
      { mapId: "factory4_day", name: "Factory", order: 102, bannerUrl: null, isSynthetic: false },
      { mapId: "any_location", name: "Any Location", order: 0, bannerUrl: null, isSynthetic: true },
    ],
    specialItemTpls: [markerTpl],
  };

  const tree: TaskTreeIndexResponseDto = {
    apiVersion: "1.0.0",
    indexVersion: "raidprep-1",
    generatedAtUtc: "2026-01-01T00:00:00Z",
    buildDurationMs: 1,
    stats: { traderCount: 1, taskCount: 3, leafCount: 5, unresolvedLeafCount: 0 },
    traders: [{ traderId: praporId, name: "Prapor", tasks }],
  };

  const index = buildTaskIndex(tree, meta);
  const statusMaps = buildLiveStatusMaps([
    {
      taskId: "q-bp-depot",
      status: TaskStatus.Started,
      completedConditionIds: ["c2"],
      objectives: [
        {
          objectiveId: "obj-bp-1",
          conditionId: "c1",
          state: ObjectiveProgressState.InProgress,
          progress: { current: 0, required: 1, percent: 0 },
          quantity: null,
        },
        {
          objectiveId: "obj-bp-done",
          conditionId: "c2",
          state: ObjectiveProgressState.Complete,
          progress: { current: 1, required: 1, percent: 100 },
          quantity: null,
        },
      ],
    },
    {
      taskId: "q-checking",
      status: TaskStatus.Started,
      completedConditionIds: [],
      objectives: [
        {
          objectiveId: "obj-kills",
          conditionId: "c-kills",
          state: ObjectiveProgressState.InProgress,
          progress: { current: 2, required: 5, percent: 40 },
          quantity: null,
        },
      ],
    },
    {
      taskId: "q-upcoming",
      status: TaskStatus.AvailableForStart,
      completedConditionIds: [],
      objectives: [],
    },
  ]);

  const stash: RequiredItemInventoryStackDto[] = [
    { templateId: markerTpl, count: 4, foundInRaid: false },
  ];

  return { index, statusMaps, stash };
}

describe("raidPrep engine", () => {
  it("groups active raid prep items, task-item extracts, constraints, and action checklist", () => {
    const { index, statusMaps, stash } = makeRaidPrepFixture();

    const prep = buildRaidPrepSummary("bigmap", index, statusMaps, stash, {
      includeAvailable: false,
    });
    expect(prep).not.toBeNull();
    expect(prep!.taskCount).toBe(2);

    // Bring into raid: only incomplete obj-bp-1 (2x MS2000 Marker), NOT completed obj-bp-done, NOT available q-upcoming
    expect(prep!.bringIntoRaid).toHaveLength(1);
    expect(prep!.bringIntoRaid[0].label).toBe("MS2000 Marker");
    expect(prep!.bringIntoRaid[0].totalNeeded).toBe(2);
    expect(prep!.bringIntoRaid[0].inStashCount).toBe(4);
    expect(prep!.bringIntoRaid[0].isSpecialItem).toBe(true);

    // Quest items to extract
    expect(prep!.taskItemsToExtract).toHaveLength(1);
    expect(prep!.taskItemsToExtract[0].label).toBe("Bronze pocket watch");

    // Loadout requirements (Special Item + Key mention)
    expect(prep!.loadoutRequirements.some((c) => c.kind === "Key")).toBe(true);
    expect(prep!.loadoutRequirements.some((c) => c.kind === "Special Item")).toBe(true);

    // Action checklist grouped by task with live kill counts
    expect(prep!.actionChecklist).toHaveLength(2);
    const checkingGroup = prep!.actionChecklist.find((g) => g.taskId === "q-checking")!;
    const killAction = checkingGroup.objectives.find((o) => o.objectiveId === "obj-kills")!;
    expect(killAction.current).toBe(2);
    expect(killAction.required).toBe(5);
  });

  it("supports MultipleMaps normalization (factory4_night -> factory4_day) and includeAvailable toggle", () => {
    const { index, statusMaps, stash } = makeRaidPrepFixture();

    // Factory matches Checking's MultipleMaps ["bigmap", "factory4_night"]
    const factoryPrep = buildRaidPrepSummary("factory4_night", index, statusMaps, stash);
    expect(factoryPrep).not.toBeNull();
    expect(factoryPrep!.mapId).toBe("factory4_day");
    expect(factoryPrep!.taskItemsToExtract).toHaveLength(1);

    // Include available adds q-upcoming (WI-FI Camera) on bigmap
    const withAvail = buildRaidPrepSummary("bigmap", index, statusMaps, stash, {
      includeAvailable: true,
    });
    expect(withAvail!.bringIntoRaid).toHaveLength(2);
    expect(withAvail!.bringIntoRaid.some((i) => i.label === "WI-FI Camera")).toBe(true);
  });

  it("returns null for non-raid synthetic map buckets", () => {
    const { index, statusMaps, stash } = makeRaidPrepFixture();
    expect(buildRaidPrepSummary("any_location", index, statusMaps, stash)).toBeNull();
    expect(buildRaidPrepSummary("hideout", index, statusMaps, stash)).toBeNull();
  });

  it("filters by pinnedOnly + pinnedTaskIds and includes active repeatableTasks in checklist", () => {
    const { index, statusMaps, stash } = makeRaidPrepFixture();
    const repeatables: RepeatableTaskDto[] = [
      {
        taskId: "rep-daily-customs",
        category: "Daily",
        traderId: "54cb50c76803fa8b248b4571",
        traderName: "Prapor",
        title: "Daily Scav Sweep",
        status: TaskStatus.Started,
        endTimeUnix: 1767229200,
        xpReward: 4200,
        rewards: [],
        objectives: [
          {
            objectiveId: "rep-obj-1",
            conditionId: "rep-c-1",
            conditionType: "Kills",
            text: "Eliminate 8 Scavs on Customs",
            map: { id: "bigmap", name: "Customs", source: "LocationId" },
            requiredCount: 8,
            currentCount: 3,
            state: ObjectiveProgressState.InProgress,
          },
        ],
      },
      {
        taskId: "rep-avail-customs",
        category: "Weekly",
        traderId: "54cb50c76803fa8b248b4571",
        traderName: "Prapor",
        title: "Available Weekly",
        status: TaskStatus.AvailableForStart,
        endTimeUnix: 1767229200,
        xpReward: 9000,
        rewards: [],
        objectives: [
          {
            objectiveId: "rep-obj-2",
            conditionId: "rep-c-2",
            conditionType: "Kills",
            text: "Eliminate 20 Scavs on Customs",
            map: { id: "bigmap", name: "Customs", source: "LocationId" },
            requiredCount: 20,
            currentCount: 0,
            state: ObjectiveProgressState.InProgress,
          },
        ],
      },
    ];

    const withRepeatables = buildRaidPrepSummary("bigmap", index, statusMaps, stash, {
      repeatableTasks: repeatables,
      nowUnix: 1767200000,
    });
    expect(withRepeatables!.repeatableTaskCount).toBe(1);
    expect(withRepeatables!.taskCount).toBe(3);
    const repGroup = withRepeatables!.actionChecklist.find((g) => g.taskId === "rep-daily-customs");
    expect(repGroup).toBeDefined();
    expect(repGroup!.isRepeatable).toBe(true);
    expect(repGroup!.repeatableCategory).toBe("Daily");
    expect(repGroup!.objectives[0].current).toBe(3);
    expect(repGroup!.objectives[0].required).toBe(8);

    // pinnedOnly restricts standard tasks, bringIntoRaid, and repeatables to pinnedTaskIds
    const pinnedOnlySummary = buildRaidPrepSummary("bigmap", index, statusMaps, stash, {
      pinnedOnly: true,
      pinnedTaskIds: new Set(["q-checking", "rep-daily-customs"]),
      repeatableTasks: repeatables,
      nowUnix: 1767200000,
    });
    expect(pinnedOnlySummary!.taskCount).toBe(2);
    expect(pinnedOnlySummary!.bringIntoRaid).toHaveLength(0);
    expect(pinnedOnlySummary!.actionChecklist.map((g) => g.taskId).sort()).toEqual([
      "q-checking",
      "rep-daily-customs",
    ]);
    expect(pinnedOnlySummary!.actionChecklist.every((g) => g.isPinned)).toBe(true);
  });

  it("extracts loadoutRequirements, daytime windows, and detects daytime + weapon conflicts and synergies", () => {
    const praporId = "54cb50c76803fa8b248b4571";
    const tasks: TaskBranchDto[] = [
      {
        taskId: "q-night-shotgun",
        taskName: "Night Shotgun",
        title: "Night Shotgun",
        traderId: praporId,
        minLevel: 10,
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
        objectives: [
          {
            objectiveId: "obj-ns",
            conditionId: "c-ns",
            rootConditionId: "c-ns",
            taskId: "q-night-shotgun",
            map: { id: "bigmap", name: "Customs", source: "LocationId" },
            taskType: "Kills",
            targetTaskId: null,
            conditionText: "Eliminate 10 Scavs at Dorms between 22:00 and 05:00",
            requiredCount: 10,
            requiredItems: null,
            completionState: "Unknown",
            conditionIndex: 0,
            parentId: null,
            visibilityConditionTargets: [],
            children: [],
            raidConstraints: {
              daytimeFrom: 22,
              daytimeTo: 5,
              weaponTpls: ["tpl-mp153"],
              weaponLabels: ["MP-153"],
              weaponModGroups: [["tpl-supp"]],
              weaponModGroupLabels: [["12ga Suppressor"]],
              equipmentGroups: [["tpl-ushanka"]],
              equipmentGroupLabels: [["Ushanka ear flap hat"]],
              distance: { compareMethod: ">=", value: 40 },
            },
          },
        ],
        failConditions: [],
        failRules: [],
      },
      {
        taskId: "q-night-scavs-2",
        taskName: "Night Scavs 2",
        title: "Night Scavs 2",
        traderId: praporId,
        minLevel: 12,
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
        objectives: [
          {
            objectiveId: "obj-ns2",
            conditionId: "c-ns2",
            rootConditionId: "c-ns2",
            taskId: "q-night-scavs-2",
            map: { id: "bigmap", name: "Customs", source: "LocationId" },
            taskType: "Kills",
            targetTaskId: null,
            conditionText: "Eliminate 5 Scavs at Dorms at night",
            requiredCount: 5,
            requiredItems: null,
            completionState: "Unknown",
            conditionIndex: 0,
            parentId: null,
            visibilityConditionTargets: [],
            children: [],
            raidConstraints: {
              daytimeFrom: 23,
              daytimeTo: 4,
              weaponTpls: ["tpl-ak74n"],
              weaponLabels: ["AK-74N"],
            },
          },
        ],
        failConditions: [],
        failRules: [],
      },
      {
        taskId: "q-day-only",
        taskName: "Day Recon",
        title: "Day Recon",
        traderId: praporId,
        minLevel: 14,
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
        objectives: [
          {
            objectiveId: "obj-day",
            conditionId: "c-day",
            rootConditionId: "c-day",
            taskId: "q-day-only",
            map: { id: "bigmap", name: "Customs", source: "LocationId" },
            taskType: "VisitPlace",
            targetTaskId: null,
            conditionText: "Scout area during daytime (08:00-18:00)",
            requiredCount: 1,
            requiredItems: null,
            completionState: "Unknown",
            conditionIndex: 0,
            parentId: null,
            visibilityConditionTargets: [],
            children: [],
            raidConstraints: {
              daytimeFrom: 8,
              daytimeTo: 18,
            },
          },
        ],
        failConditions: [],
        failRules: [],
      },
    ];

    const meta: RaidBoardMetaDto = {
      modVersion: "4.1.0",
      indexVersion: "synergy-1",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorTaskId: "collector",
      traders: [{ traderId: praporId, name: "Prapor", slug: "prapor", order: 0, avatarUrl: null }],
      maps: [{ mapId: "bigmap", name: "Customs", order: 101, bannerUrl: null, isSynthetic: false }],
      specialItemTpls: [],
    };
    const tree: TaskTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "synergy-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, taskCount: 3, leafCount: 3, unresolvedLeafCount: 0 },
      traders: [{ traderId: praporId, name: "Prapor", tasks }],
    };

    const index = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-night-shotgun",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-night-scavs-2",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-day-only",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const summary = buildRaidPrepSummary("bigmap", index, statusMaps, []);
    expect(summary).not.toBeNull();

    // Loadout requirements extracted from raidConstraints
    expect(summary!.loadoutRequirements).toEqual(
      expect.arrayContaining([
        expect.objectContaining({ kind: "Weapon", summary: "MP-153" }),
        expect.objectContaining({ kind: "Weapon", summary: "Mod: 12ga Suppressor" }),
        expect.objectContaining({ kind: "Weapon", summary: "Distance >= 40m" }),
        expect.objectContaining({ kind: "Equipment", summary: "Ushanka ear flap hat" }),
      ])
    );

    // Daytime windows & conflict detection (22:00-05:00 vs 08:00-18:00)
    expect(summary!.daytimeWindows).toHaveLength(3);
    expect(summary!.hasTimeWindowConflict).toBe(true);

    // Synergy clusters & conflicts from detectMapSynergies
    expect(summary!.synergyClusters.some((c) => c.id === "kills:scav")).toBe(true);
    expect(summary!.synergyClusters.some((c) => c.id === "night:window")).toBe(true);
    expect(summary!.synergyClusters.some((c) => c.id === "zone:dorms")).toBe(true);
    expect(summary!.loadoutConflicts.some((c) => c.kind === "time_conflict")).toBe(true);
    expect(summary!.loadoutConflicts.some((c) => c.kind === "weapon_conflict")).toBe(true);

    // Direct detectMapSynergies check with objectiveNodesById fallback
    const directSynergy = detectMapSynergies(summary!.actionChecklist);
    expect(directSynergy.clusters.find((c) => c.id === "kills:scav")?.taskIds.sort()).toEqual([
      "q-night-scavs-2",
      "q-night-shotgun",
    ]);
    expect(
      directSynergy.conflicts.find((c) => c.kind === "weapon_conflict")?.taskIds.sort()
    ).toEqual(["q-night-scavs-2", "q-night-shotgun"]);
  });

  it("ranks recommended raid maps using active, kappa, pinned, repeatable, synergy, and conflict signals", () => {
    const praporId = "54cb50c76803fa8b248b4571";
    const tasks: TaskBranchDto[] = [
      {
        taskId: "q-collector",
        taskName: "Collector",
        title: "Collector",
        traderId: praporId,
        minLevel: 45,
        requiredSide: "Pmc",
        prerequisiteTaskIds: ["q-shore-1"],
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
      },
      {
        taskId: "q-shore-1",
        taskName: "Shoreline Kappa",
        title: "Shoreline Kappa",
        traderId: praporId,
        minLevel: 10,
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
        objectives: [
          {
            objectiveId: "o-s1",
            conditionId: "c-s1",
            rootConditionId: "c-s1",
            taskId: "q-shore-1",
            map: { id: "shoreline", name: "Shoreline", source: "LocationId" },
            taskType: "Kills",
            targetTaskId: null,
            conditionText: "Eliminate 5 Scavs at Health Resort",
            requiredCount: 5,
            requiredItems: null,
            completionState: "Unknown",
            conditionIndex: 0,
            parentId: null,
            visibilityConditionTargets: [],
            children: [],
          },
        ],
        failConditions: [],
        failRules: [],
      },
      {
        taskId: "q-shore-2",
        taskName: "Shoreline Synergy",
        title: "Shoreline Synergy",
        traderId: praporId,
        minLevel: 11,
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
        objectives: [
          {
            objectiveId: "o-s2",
            conditionId: "c-s2",
            rootConditionId: "c-s2",
            taskId: "q-shore-2",
            map: { id: "shoreline", name: "Shoreline", source: "LocationId" },
            taskType: "Kills",
            targetTaskId: null,
            conditionText: "Eliminate 3 Scavs at Health Resort",
            requiredCount: 3,
            requiredItems: null,
            completionState: "Unknown",
            conditionIndex: 0,
            parentId: null,
            visibilityConditionTargets: [],
            children: [],
          },
        ],
        failConditions: [],
        failRules: [],
      },
      {
        taskId: "q-woods-1",
        taskName: "Woods Active",
        title: "Woods Active",
        traderId: praporId,
        minLevel: 5,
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
        objectives: [
          {
            objectiveId: "o-w1",
            conditionId: "c-w1",
            rootConditionId: "c-w1",
            taskId: "q-woods-1",
            map: { id: "woods", name: "Woods", source: "LocationId" },
            taskType: "VisitPlace",
            targetTaskId: null,
            conditionText: "Locate USEC Camp",
            requiredCount: 1,
            requiredItems: null,
            completionState: "Unknown",
            conditionIndex: 0,
            parentId: null,
            visibilityConditionTargets: [],
            children: [],
          },
        ],
        failConditions: [],
        failRules: [],
      },
    ];

    const meta: RaidBoardMetaDto = {
      modVersion: "4.1.0",
      indexVersion: "rank-1",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorTaskId: "q-collector",
      traders: [{ traderId: praporId, name: "Prapor", slug: "prapor", order: 0, avatarUrl: null }],
      maps: [
        { mapId: "shoreline", name: "Shoreline", order: 101, bannerUrl: null, isSynthetic: false },
        { mapId: "woods", name: "Woods", order: 102, bannerUrl: null, isSynthetic: false },
        {
          mapId: "any_location",
          name: "Any Location",
          order: 0,
          bannerUrl: null,
          isSynthetic: true,
        },
      ],
      specialItemTpls: [],
    };
    const tree: TaskTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "rank-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, taskCount: 4, leafCount: 3, unresolvedLeafCount: 0 },
      traders: [{ traderId: praporId, name: "Prapor", tasks }],
    };

    const index = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-shore-1",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-shore-2",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-woods-1",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const repeatables: RepeatableTaskDto[] = [
      {
        taskId: "rep-shore",
        category: "Daily",
        traderId: praporId,
        traderName: "Prapor",
        title: "Shoreline Daily",
        status: TaskStatus.Started,
        endTimeUnix: null,
        xpReward: 2500,
        rewards: [],
        objectives: [
          {
            objectiveId: "rep-o1",
            conditionId: "rep-c1",
            conditionType: "Survive",
            text: "Extract Shoreline",
            map: { id: "shoreline", name: "Shoreline", source: "LocationId" },
            requiredCount: 1,
            currentCount: 0,
            state: ObjectiveProgressState.InProgress,
          },
        ],
      },
    ];

    const ranked = rankRecommendedRaidMaps(index, statusMaps, {
      pinnedTaskIds: new Set(["q-shore-1"]),
      repeatableTasks: repeatables,
    });

    // Synthetic map is excluded
    expect(ranked.map((r) => r.mapId)).toEqual(["shoreline", "woods"]);
    const shoreline = ranked[0];
    expect(shoreline.activeTaskCount).toBe(3); // 2 active tasks + 1 active repeatable
    expect(shoreline.kappaTaskCount).toBe(1);
    expect(shoreline.pinnedTaskCount).toBe(1);
    expect(shoreline.repeatableTaskCount).toBe(1);
    expect(shoreline.synergyCount).toBeGreaterThanOrEqual(2); // kills:scav + zone:health-resort
    expect(shoreline.score).toBeGreaterThan(ranked[1].score);

    // pinnedOnly: true returns ONLY maps with pinned tasks (unpinned active tasks on other maps are excluded)
    const woodsOnly = rankRecommendedRaidMaps(index, statusMaps, {
      pinnedOnly: true,
      pinnedTaskIds: new Set(["q-woods-1"]),
      repeatableTasks: repeatables,
    });
    expect(woodsOnly.map((r) => r.mapId)).toEqual(["woods"]);
    expect(woodsOnly[0].pinnedTaskCount).toBe(1);

    const shorelineOnly = rankRecommendedRaidMaps(index, statusMaps, {
      pinnedOnly: true,
      pinnedTaskIds: new Set(["q-shore-1"]),
      repeatableTasks: repeatables,
    });
    expect(shorelineOnly.map((r) => r.mapId)).toEqual(["shoreline"]);
    expect(shorelineOnly[0].pinnedTaskCount).toBe(1);

    const emptyPinned = rankRecommendedRaidMaps(index, statusMaps, {
      pinnedOnly: true,
      pinnedTaskIds: new Set(),
      repeatableTasks: repeatables,
    });
    expect(emptyPinned).toEqual([]);
  });

  it("summarizes DNF constraint groups and exclusive constraints cleanly without emitting row explosions", () => {
    expect(
      summarizeConstraintGroups([
        ["Scav vest", "Ushanka ear flap hat", "scav vest"],
        ["scav vest", "USHANKA EAR FLAP HAT"],
        ["Idea rig", "Balaclava"],
      ])
    ).toBe("Scav vest + Ushanka ear flap hat / Idea rig + Balaclava");

    expect(
      summarizeConstraintGroups([
        ["Suppressor A"],
        ["Suppressor B"],
        ["Suppressor C"],
        ["Suppressor D"],
        ["Suppressor E"],
      ])
    ).toBe("Suppressor A / Suppressor B / Suppressor C (+2)");

    // Shared required prefix item (e.g. Scav Vest across multiple Ushanka variants) is factored once
    expect(
      summarizeConstraintGroups(
        [
          ["Scav Vest", "Ushanka ear flap hat"],
          ["Scav Vest", "Domontovich ushanka hat"],
          ["Scav Vest", "New Year ushanka hat"],
          ["Scav Vest", "Christmas ushanka hat"],
        ],
        2
      )
    ).toBe("Scav Vest + Ushanka ear flap hat / Domontovich ushanka hat (+2)");

    const praporId = "54cb50c76803fa8b248b4571";
    const suppressors = Array.from({ length: 12 }, (_, idx) => [`Suppressor ${idx + 1}`]);
    const suppressorTpls = Array.from({ length: 12 }, (_, idx) => [`tpl-supp-${idx + 1}`]);

    const tree: TaskTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "dnf-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, taskCount: 1, leafCount: 1, unresolvedLeafCount: 0 },
      traders: [
        {
          traderId: praporId,
          name: "Prapor",
          tasks: [
            {
              taskId: "q-dnf",
              taskName: "Setup DNF",
              title: "Setup DNF",
              traderId: praporId,
              minLevel: 10,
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
              objectives: [
                {
                  objectiveId: "obj-dnf",
                  conditionId: "c-dnf",
                  rootConditionId: "c-dnf",
                  taskId: "q-dnf",
                  map: { id: "bigmap", name: "Customs", source: "LocationId" },
                  taskType: "Kills",
                  targetTaskId: null,
                  conditionText: "Eliminate targets",
                  requiredCount: 15,
                  requiredItems: null,
                  completionState: "Unknown",
                  conditionIndex: 0,
                  parentId: null,
                  visibilityConditionTargets: [],
                  children: [],
                  raidConstraints: {
                    weaponModGroups: suppressorTpls,
                    weaponModGroupLabels: suppressors,
                    weaponModExclusiveGroups: [["tpl-thermal"]],
                    weaponModExclusiveGroupLabels: [["REAP-IR thermal scope"]],
                    equipmentGroups: [["tpl-vest", "tpl-ushanka"]],
                    equipmentGroupLabels: [["Scav vest", "Ushanka ear flap hat"]],
                    equipmentExclusiveGroups: [["tpl-nvg"], ["tpl-gp7"]],
                    equipmentExclusiveGroupLabels: [["GPNVG-18"], ["GP-7 gas mask"]],
                  },
                },
              ],
              failConditions: [],
              failRules: [],
            },
          ],
        },
      ],
    };

    const meta: RaidBoardMetaDto = {
      modVersion: "4.1.0",
      indexVersion: "dnf-1",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorTaskId: "collector",
      traders: [{ traderId: praporId, name: "Prapor", slug: "prapor", order: 0, avatarUrl: null }],
      maps: [{ mapId: "bigmap", name: "Customs", order: 101, bannerUrl: null, isSynthetic: false }],
      specialItemTpls: [],
    };

    const index = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-dnf",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const summary = buildRaidPrepSummary("bigmap", index, statusMaps, []);
    expect(summary).not.toBeNull();
    expect(summary!.loadoutRequirements).toEqual(
      expect.arrayContaining([
        expect.objectContaining({
          kind: "Weapon",
          summary: "Mod: Suppressor 1 / Suppressor 2 / Suppressor 3 (+9)",
        }),
        expect.objectContaining({
          kind: "Weapon",
          summary: "Forbidden mods: REAP-IR thermal scope",
        }),
        expect.objectContaining({
          kind: "Equipment",
          summary: "Scav vest + Ushanka ear flap hat",
        }),
        expect.objectContaining({
          kind: "Equipment",
          summary: "Forbidden gear: GPNVG-18 / GP-7 gas mask",
        }),
      ])
    );
  });

  it("extracts paid V-Ex exfil requirements via explicit exitName and null-exitName heuristic without double-counting fees", () => {
    const skierId = "58330581ace78e27b8b10cee";
    const therapistId = "54cb57776803fa99248b456e";
    const roublesTpl = "5449016a4bdc2d6f028b456f";

    const tasks: TaskBranchDto[] = [
      {
        taskId: "q-burning-rubber",
        taskName: "Burning Rubber",
        title: "Burning Rubber",
        traderId: skierId,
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
        objectives: [
          {
            objectiveId: "obj-br-vex",
            conditionId: "c-br-vex",
            rootConditionId: "c-br-vex",
            taskId: "q-burning-rubber",
            map: { id: "sandbox", name: "Ground Zero", source: "LocationId" },
            taskType: "ExitStatus",
            targetTaskId: null,
            exitName: null,
            conditionText: "Use the paid vehicle extraction on Ground Zero",
            requiredCount: 1,
            requiredItems: null,
            completionState: "Unknown",
            conditionIndex: 0,
            parentId: null,
            visibilityConditionTargets: [],
            children: [],
          },
        ],
        failConditions: [],
        failRules: [],
      },
      {
        taskId: "q-second-vex",
        taskName: "Cordon Express",
        title: "Cordon Express",
        traderId: therapistId,
        minLevel: 2,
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
        objectives: [
          {
            objectiveId: "obj-second-vex",
            conditionId: "c-second-vex",
            rootConditionId: "c-second-vex",
            taskId: "q-second-vex",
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
        ],
        failConditions: [],
        failRules: [],
      },
    ];

    const meta: RaidBoardMetaDto = {
      modVersion: "4.1.0",
      indexVersion: "vex-1",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorTaskId: "collector",
      traders: [
        { traderId: skierId, name: "Skier", slug: "skier", order: 0, avatarUrl: null },
        { traderId: therapistId, name: "Therapist", slug: "therapist", order: 1, avatarUrl: null },
      ],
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
            {
              exitName: "Sandbox_ScavCoop",
              displayName: "Scav Checkpoint",
              passageRequirement: "ScavCooperation",
              eligibleForPmc: true,
            },
          ],
        },
      ],
      specialItemTpls: [],
    };

    const tree: TaskTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "vex-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 2, taskCount: 2, leafCount: 2, unresolvedLeafCount: 0 },
      traders: [
        { traderId: skierId, name: "Skier", tasks: [tasks[0]] },
        { traderId: therapistId, name: "Therapist", tasks: [tasks[1]] },
      ],
    };

    const index = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-burning-rubber",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-second-vex",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: roublesTpl, count: 25000, foundInRaid: false },
    ];

    // Single-task check via null-exitName heuristic (Burning Rubber)
    const singleStatusMaps = buildLiveStatusMaps([
      {
        taskId: "q-burning-rubber",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const singlePrep = buildRaidPrepSummary("sandbox", index, singleStatusMaps, stash)!;
    expect(singlePrep.exfilRequirements).toHaveLength(1);
    expect(singlePrep.exfilRequirements[0]).toMatchObject({
      exitName: "Sandbox_VExit",
      displayName: "Police Cordon V-Ex",
      isPaidVex: true,
      requiredItemTpl: roublesTpl,
      requiredItemCount: 5000,
      taskIds: ["q-burning-rubber"],
    });

    // Two tasks sharing the same V-Ex (null heuristic + explicit exitName) -> merged with 5,000 fee (no double-counting!)
    const mergedPrep = buildRaidPrepSummary("sandbox", index, statusMaps, stash)!;
    expect(mergedPrep.exfilRequirements).toHaveLength(1);
    expect(mergedPrep.exfilRequirements[0].taskIds).toEqual(["q-burning-rubber", "q-second-vex"]);
    expect(mergedPrep.exfilRequirements[0].requiredItemCount).toBe(5000);

    const feeEntry = mergedPrep.bringIntoRaid.find((b) => b.isExfilFee === true);
    expect(feeEntry).toBeDefined();
    expect(feeEntry!.tpl).toBe(roublesTpl);
    expect(feeEntry!.totalNeeded).toBe(5000);
    expect(feeEntry!.inStashCount).toBe(25000);
    expect(feeEntry!.exfilNames).toEqual(["Police Cordon V-Ex"]);

    // VisitPlace mentioning a V-Ex landmark (e.g. Pathfinder "Visit the Power Station V-Ex exit")
    // must NOT be treated as a required paid extraction or require bringing roubles.
    const visitVexTask = {
      ...tasks[1],
      taskId: "q-pathfinder",
      title: "Pathfinder",
      objectives: [
        {
          ...tasks[1].objectives[0],
          objectiveId: "o-visit-vex",
          conditionId: "o-visit-vex",
          rootConditionId: "o-visit-vex",
          taskId: "q-pathfinder",
          taskType: "VisitPlace",
          exitName: null,
          conditionText: "Visit the Police Cordon V-Ex exit on Ground Zero",
        },
      ],
    };
    const visitTree: TaskTreeIndexResponseDto = {
      ...tree,
      traders: [{ traderId: therapistId, name: "Therapist", tasks: [visitVexTask] }],
    };
    const visitIndex = buildTaskIndex(visitTree, meta);
    const visitStatusMaps = buildLiveStatusMaps([
      {
        taskId: "q-pathfinder",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const visitPrep = buildRaidPrepSummary("sandbox", visitIndex, visitStatusMaps, stash)!;
    expect(visitPrep.exfilRequirements).toHaveLength(0);
    expect(visitPrep.bringIntoRaid.some((b) => b.isExfilFee === true)).toBe(false);
  });

  it("evaluates exfilReadiness across V-Ex roubles, non-rouble TransferItem, Scabbard WearsItem, Empty slots, and null loadout fallback", () => {
    const { index, statusMaps } = makeRaidPrepFixture();
    const roublesTpl = "5449016a4bdc2d6f028b456f";
    const paracordTpl = "5c12688486f77426843c7d32";
    const redRebelTpl = "5c0126f40db834002a125382";
    const secretCodeTpl = "6601542386f7742f2d2c0101";

    const reserveExfils: MapExfilDto[] = [
      {
        exitName: "EXFIL_Bunker_D2",
        displayName: "D-2",
        passageRequirement: "None",
        eligibleForPmc: true,
      },
      {
        exitName: "EXFIL_ScavOnly",
        displayName: "Heating Pipe",
        passageRequirement: "None",
        eligibleForPmc: false,
      },
      {
        exitName: "EXFIL_Cliff",
        displayName: "Cliff Descent",
        passageRequirement: "WearsItem",
        requiredItemTpl: redRebelTpl,
        requiredItemLabel: "Red Rebel ice pick",
        requiredSlot: "Scabbard",
        requirementTip: "Requires Red Rebel + Paracord + no body armor",
        eligibleForPmc: true,
        requirements: [
          {
            passageRequirement: "WearsItem",
            requiredItemTpl: redRebelTpl,
            requiredItemLabel: "Red Rebel ice pick",
            requiredItemCount: 1,
            requiredSlot: "Scabbard",
            requirementTip: "Equip Red Rebel",
          },
          {
            passageRequirement: "TransferItem",
            requiredItemTpl: paracordTpl,
            requiredItemLabel: "Paracord",
            requiredItemCount: 1,
            requiredSlot: null,
            requirementTip: "Carry Paracord",
          },
          {
            passageRequirement: "Empty",
            requiredItemTpl: null,
            requiredItemLabel: null,
            requiredItemCount: null,
            requiredSlot: "ArmorVest",
            requirementTip: "No body armor",
          },
        ],
      },
      {
        exitName: "EXFIL_Sewer",
        displayName: "Sewer Manhole",
        passageRequirement: "Empty",
        requiredSlot: "Backpack",
        requirementTip: "No backpack allowed",
        eligibleForPmc: true,
      },
      {
        exitName: "EXFIL_VEx",
        displayName: "Car V-Ex",
        passageRequirement: "TransferItem",
        requiredItemTpl: roublesTpl,
        requiredItemLabel: "Roubles",
        requiredItemCount: 5000,
        eligibleForPmc: true,
      },
      {
        exitName: "EXFIL_Secret",
        displayName: "Secret Tunnel",
        passageRequirement: "SecretTransferItem",
        requiredItemTpl: secretCodeTpl,
        requiredItemLabel: "Secret Code",
        requiredItemCount: 1,
        eligibleForPmc: true,
      },
      {
        exitName: "EXFIL_Coop",
        displayName: "Scav Lands",
        passageRequirement: "ScavCooperation",
        requirementTip: "Extract with a friendly Scav",
        eligibleForPmc: true,
      },
    ];

    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: paracordTpl, count: 1, foundInRaid: false },
      { templateId: roublesTpl, count: 20000, foundInRaid: false },
    ];

    // 1. Null loadout + null cashBalances -> degrades gracefully to "info", filters out None and Scav-only
    const noLoadoutPrep = buildRaidPrepSummary("bigmap", index, statusMaps, stash, {
      mapExfils: reserveExfils,
    })!;
    expect(noLoadoutPrep.exfilReadiness.some((e) => e.exitName === "EXFIL_Bunker_D2")).toBe(false);
    expect(noLoadoutPrep.exfilReadiness.some((e) => e.exitName === "EXFIL_ScavOnly")).toBe(false);
    expect(noLoadoutPrep.exfilReadiness).toHaveLength(5);
    expect(noLoadoutPrep.exfilReadiness.every((e) => e.status === "info")).toBe(true);

    // 2. Loadout wearing ArmorVest + Backpack, missing Paracord/Secret Code on PMC, has Red Rebel in Scabbard, cashBalances covers V-Ex
    const blockedLoadout: PmcLoadoutSnapshotDto = {
      equippedWeapons: [],
      equippedGear: [
        { templateId: redRebelTpl, label: "Red Rebel ice pick", slotId: "Scabbard" },
        { templateId: "tpl-armor", label: "Slick", slotId: "ArmorVest" },
        { templateId: "tpl-bag", label: "Attack 2", slotId: "Backpack" },
      ],
      carriedItems: [],
      taskRaidItems: [],
      taskStashItems: [],
    };
    const cashOk: CashBalancesDto = { rub: 20000, usd: 0, eur: 0 };

    const blockedPrep = buildRaidPrepSummary("bigmap", index, statusMaps, stash, {
      mapExfils: reserveExfils,
      loadout: blockedLoadout,
      cashBalances: cashOk,
    })!;

    const cliffBlocked = blockedPrep.exfilReadiness.find((e) => e.exitName === "EXFIL_Cliff")!;
    expect(cliffBlocked.status).toBe("blocked");
    expect(cliffBlocked.checks.find((c) => c.passageRequirement === "WearsItem")?.status).toBe(
      "ready"
    );
    expect(cliffBlocked.checks.find((c) => c.passageRequirement === "TransferItem")?.status).toBe(
      "missing"
    );
    expect(
      cliffBlocked.checks.find((c) => c.passageRequirement === "TransferItem")?.inStashCount
    ).toBe(1);
    expect(cliffBlocked.checks.find((c) => c.passageRequirement === "Empty")?.status).toBe(
      "blocked"
    );
    expect(cliffBlocked.requirementTips).toEqual([
      "Requires Red Rebel + Paracord + no body armor",
      "Equip Red Rebel",
      "Carry Paracord",
      "No body armor",
    ]);

    const sewerBlocked = blockedPrep.exfilReadiness.find((e) => e.exitName === "EXFIL_Sewer")!;
    expect(sewerBlocked.status).toBe("blocked");

    const vexCashInStash = blockedPrep.exfilReadiness.find((e) => e.exitName === "EXFIL_VEx")!;
    expect(vexCashInStash.status).toBe("in_stash");

    const secretMissing = blockedPrep.exfilReadiness.find((e) => e.exitName === "EXFIL_Secret")!;
    expect(secretMissing.status).toBe("missing");

    const coopInfo = blockedPrep.exfilReadiness.find((e) => e.exitName === "EXFIL_Coop")!;
    expect(coopInfo.status).toBe("info");

    // 3. Ready loadout: no ArmorVest/Backpack, carries Paracord + Secret Code + Roubles, wrong Scabbard item test
    const readyLoadout: PmcLoadoutSnapshotDto = {
      equippedWeapons: [],
      equippedGear: [{ templateId: redRebelTpl, label: "Red Rebel ice pick", slotId: "Scabbard" }],
      carriedItems: [
        {
          templateId: paracordTpl,
          label: "Paracord",
          count: 1,
          firCount: 0,
          inSecuredContainerCount: 1,
        },
        {
          templateId: secretCodeTpl,
          label: "Secret Code",
          count: 1,
          firCount: 0,
          inSecuredContainerCount: 1,
        },
        {
          templateId: roublesTpl,
          label: "Roubles",
          count: 5000,
          firCount: 0,
          inSecuredContainerCount: 5000,
        },
      ],
      taskRaidItems: [],
      taskStashItems: [],
    };
    const readyPrep = buildRaidPrepSummary("bigmap", index, statusMaps, stash, {
      mapExfils: reserveExfils,
      loadout: readyLoadout,
      cashBalances: { rub: 0, usd: 0, eur: 0 },
    })!;

    expect(readyPrep.exfilReadiness.find((e) => e.exitName === "EXFIL_Cliff")?.status).toBe(
      "ready"
    );
    expect(readyPrep.exfilReadiness.find((e) => e.exitName === "EXFIL_Sewer")?.status).toBe(
      "ready"
    );
    expect(readyPrep.exfilReadiness.find((e) => e.exitName === "EXFIL_VEx")?.status).toBe("ready");
    expect(readyPrep.exfilReadiness.find((e) => e.exitName === "EXFIL_Secret")?.status).toBe(
      "ready"
    );

    // 4. Low cash + uncarried roubles -> V-Ex is "missing", and non-Red-Rebel knife in Scabbard -> "missing"
    const missingLoadout: PmcLoadoutSnapshotDto = {
      equippedWeapons: [],
      equippedGear: [{ templateId: "tpl-regular-knife", label: "ER Bayonet", slotId: "Scabbard" }],
      carriedItems: [],
      taskRaidItems: [],
      taskStashItems: [],
    };
    const missingPrep = buildRaidPrepSummary("bigmap", index, statusMaps, [], {
      mapExfils: reserveExfils,
      loadout: missingLoadout,
      cashBalances: { rub: 1000, usd: 0, eur: 0 },
    })!;
    expect(missingPrep.exfilReadiness.find((e) => e.exitName === "EXFIL_VEx")?.status).toBe(
      "missing"
    );
    expect(
      missingPrep.exfilReadiness
        .find((e) => e.exitName === "EXFIL_Cliff")
        ?.checks.find((c) => c.passageRequirement === "WearsItem")?.status
    ).toBe("missing");
  });

  it("buckets tasks, story steps, hazards, and all-map exfils identically in a single pass", () => {
    const customsTask = makeTask({
      taskId: "t-customs-vex",
      title: "Customs V-Ex Run",
      objectives: [
        makeObjective({
          objectiveId: "obj-c1",
          conditionId: "cond-c1",
          taskId: "t-customs-vex",
          taskType: "ExitStatus",
          conditionText: "Extract via Dorms V-Ex",
          exitName: "Dorms V-Ex",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
        }),
      ],
    });
    const woodsAvailable = makeTask({
      taskId: "t-woods-avail",
      title: "Woods Scout",
      objectives: [
        makeObjective({
          objectiveId: "obj-w1",
          conditionId: "cond-w1",
          taskId: "t-woods-avail",
          taskType: "ExitStatus",
          conditionText: "Extract via Bridge V-Ex",
          exitName: "Bridge V-Ex",
          map: { id: "woods", name: "Woods", source: "LocationId" },
        }),
      ],
    });

    const { built } = makeTestIndex([customsTask, woodsAvailable], {
      meta: {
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
                eligibleForPmc: true,
              },
            ],
          },
        ],
      },
    });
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

    const { storyIndex, storyStatus } = makeStoryFixture({
      storyIndex: {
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
              makeStoryStep({
                stepId: "step-1",
                chapterId: "ch-1",
                title: "Woods Signal",
                map: { id: "woods", name: "Woods", source: "LocationId" },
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
              }),
            ],
          },
        ],
      },
      storyStatus: {
        stepStatuses: {
          "step-1": {
            stepId: "step-1",
            status: TaskStatus.Started,
            completedConditionIds: [],
            conditionProgress: {},
          },
        },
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
      },
    });

    const ranked = rankRecommendedRaidMaps(built, statusMaps, { storyIndex, storyStatus });
    expect(ranked.find((r) => r.mapId === "bigmap")).toMatchObject({
      activeTaskCount: 1,
      storyStepCount: 0,
    });
    expect(ranked.find((r) => r.mapId === "woods")).toMatchObject({
      availableTaskCount: 1,
      storyStepCount: 1,
      storyHazardCount: 1,
    });

    const singlePassExfils = collectAllMapExfilRequirements(built, statusMaps, {
      includeAvailable: true,
    });
    const expectedExfils = [
      ...collectMapExfilRequirements("bigmap", built, statusMaps, { includeAvailable: true }),
      ...collectMapExfilRequirements("woods", built, statusMaps, { includeAvailable: true }),
    ];
    expect(singlePassExfils).toEqual(expectedExfils);
  });

  it("aggregates map-filtered keys, sorts by priority/status, suppresses completed map legs, and flags exhausted 0-use keys", () => {
    const machineryKey = "5937ee6486f77408994ba448";
    const dorm206Key = "5938603e86f77435642354f4";
    const unknownKey = "593962ca86f774068014d9af";
    const zb014Key = "tpl-zb014-key";

    const q1 = makeTask({
      taskId: "q-check",
      title: "Background Check",
      requiredKeys: [
        {
          templateId: machineryKey,
          label: "Machinery key",
          mapId: "bigmap",
          room: "Truck cab",
          optional: false,
        },
        {
          templateId: unknownKey,
          label: "Unknown key",
          mapId: "bigmap",
          room: "Shack",
          optional: true,
        },
      ],
      objectives: [
        makeObjective({
          objectiveId: "o-check",
          conditionId: "c-check",
          taskId: "q-check",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
        }),
      ],
    });
    const q2 = makeTask({
      taskId: "q-aqua",
      title: "Operation Aquarius - Part 1",
      requiredKeys: [
        {
          templateId: dorm206Key,
          label: "Dorm room 206 key",
          mapId: "bigmap",
          room: "Dorms 206",
          optional: false,
        },
        {
          templateId: "other-map-key",
          label: "Resort 306 key",
          mapId: "shoreline",
          room: "West 306",
          optional: false,
        },
      ],
      objectives: [
        makeObjective({
          objectiveId: "o-aqua",
          conditionId: "c-aqua",
          taskId: "q-aqua",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
        }),
      ],
    });
    const qMulti = makeTask({
      taskId: "q-multimap",
      title: "Multi-Map Recon",
      requiredKeys: [
        {
          templateId: "tpl-done-customs-key",
          label: "Done Key",
          mapId: "bigmap",
          room: "Dorms",
          optional: false,
        },
        {
          templateId: zb014Key,
          label: "ZB-014 key",
          mapId: "woods",
          room: "ZB-014",
          optional: false,
        },
      ],
      objectives: [
        makeObjective({
          objectiveId: "o-c-done",
          conditionId: "c-c-done",
          taskId: "q-multimap",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
        }),
        makeObjective({
          objectiveId: "o-w-open",
          conditionId: "c-w-open",
          taskId: "q-multimap",
          map: { id: "woods", name: "Woods", source: "LocationId" },
        }),
      ],
    });

    const { built } = makeTestIndex([q1, q2, qMulti]);
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-check", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      { taskId: "q-aqua", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      {
        taskId: "q-multimap",
        status: TaskStatus.Started,
        completedConditionIds: ["c-c-done"],
        objectives: [
          {
            objectiveId: "o-c-done",
            conditionId: "c-c-done",
            state: ObjectiveProgressState.Complete,
            progress: { current: 1, required: 1, percent: 100 },
            quantity: null,
          },
        ],
      },
    ]);

    const ownedKeys: OwnedKeyStatusDto[] = [
      {
        templateId: machineryKey,
        inPouchCount: 1,
        inStashCount: 0,
        carriedCount: 0,
        remainingUses: 1,
        maxUses: 1,
      },
      {
        templateId: dorm206Key,
        inPouchCount: 0,
        inStashCount: 2,
        carriedCount: 0,
        remainingUses: 38,
        maxUses: 40,
      },
      {
        templateId: zb014Key,
        inPouchCount: 0,
        inStashCount: 0,
        carriedCount: 0,
        exhaustedCount: 1,
        remainingUses: 0,
        maxUses: 40,
      },
    ];

    const customsPrep = buildRaidPrepSummary("bigmap", built, statusMaps, [], { ownedKeys })!;
    // Completed customs leg of q-multimap must not demand tpl-done-customs-key
    expect(customsPrep.requiredKeys.map((k) => [k.templateId, k.status, k.optional])).toEqual([
      [dorm206Key, "in_stash", false],
      [machineryKey, "ready_in_pouch", false],
      [unknownKey, "missing", true],
    ]);
    expect(customsPrep.requiredKeys[0].remainingUses).toBe(38);
    expect(customsPrep.requiredKeys[0].maxUses).toBe(40);
    expect(customsPrep.requiredKeys[0].tasks[0].title).toBe("Operation Aquarius - Part 1");

    const woodsPrep = buildRaidPrepSummary("woods", built, statusMaps, [], { ownedKeys })!;
    expect(woodsPrep.requiredKeys).toHaveLength(1);
    expect(woodsPrep.requiredKeys[0]).toMatchObject({
      templateId: zb014Key,
      status: "missing",
      isExhaustedOnly: true,
      statusKind: "exhausted",
      remainingUses: 0,
    });
  });

  it("consumes structured transit exfils, checks Scabbard in equippedWeapons, and marks stash-only V-Ex in_stash", () => {
    const redRebelTpl = "tpl-red-rebel";
    const paracordTpl = "tpl-paracord";
    const roublesTpl = "5449016a4bdc2d6f028b456f";

    const transitTask = makeTask({
      taskId: "q-transit",
      title: "Marathon Run",
      objectives: [
        makeObjective({
          objectiveId: "obj-tr-1",
          conditionId: "c-tr-1",
          taskId: "q-transit",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "Transit",
          conditionText: "Use the transit from Customs to Factory",
        }),
        makeObjective({
          objectiveId: "obj-tr-2",
          conditionId: "c-tr-2",
          taskId: "q-transit",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "Transit",
          conditionText: "Transit to Shoreline",
          conditionIndex: 1,
        }),
      ],
    });

    const structuredExfils: MapExfilDto[] = [
      {
        exitName: "customs_to_factory_transit",
        displayName: "Transit to Factory (Warehouse 4)",
        passageRequirement: "Transit",
        eligibleForPmc: true,
        isTransit: true,
        targetMapId: "factory4_day",
        targetMapName: "Factory",
      },
      {
        exitName: "Cliff_Descent",
        displayName: "Cliff Descent",
        passageRequirement: "WearsItem",
        requiredItemTpl: redRebelTpl,
        requiredItemLabel: "Red Rebel ice pick",
        requiredItemCount: 1,
        requiredSlot: "Scabbard",
      },
      {
        exitName: "Cliff_Descent",
        displayName: "Cliff Descent",
        passageRequirement: "TransferItem",
        requiredItemTpl: paracordTpl,
        requiredItemLabel: "Paracord",
        requiredItemCount: 1,
      },
      {
        exitName: "Customs_VEx",
        displayName: "Dorms V-Ex",
        passageRequirement: "TransferItem",
        requiredItemTpl: roublesTpl,
        requiredItemLabel: "Roubles",
        requiredItemCount: 5000,
      },
    ];

    const { built } = makeTestIndex([transitTask], {
      meta: {
        maps: [
          {
            mapId: "bigmap",
            name: "Customs",
            order: 0,
            isSynthetic: false,
            exfils: structuredExfils,
          },
        ],
      },
    });
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-transit",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const loadout = makeLiveLoadout({
      equippedWeapons: [
        {
          slotId: "Scabbard",
          templateId: redRebelTpl,
          label: "Red Rebel ice pick",
          attachedMods: [],
        },
      ],
      carriedItems: [
        {
          templateId: paracordTpl,
          label: "Paracord",
          count: 1,
          firCount: 0,
          inSecuredContainerCount: 0,
          inSpecialSlotCount: 1,
        },
      ],
    });

    const summary = buildRaidPrepSummary("bigmap", built, statusMaps, [], {
      mapExfils: structuredExfils,
      loadout,
      cashBalances: { rub: 50_000, usd: 0, eur: 0 },
    })!;

    const factoryTransit = summary.exfilRequirements.find(
      (e) => e.exitName === "customs_to_factory_transit"
    );
    expect(factoryTransit).toMatchObject({
      isTransit: true,
      displayName: "Transit to Factory (Warehouse 4)",
      targetMapId: "factory4_day",
      targetMapName: "Factory",
    });
    expect(
      summary.exfilRequirements.find((e) => e.displayName.includes("Shoreline"))?.isTransit
    ).toBe(true);

    expect(summary.exfilReadiness.find((e) => e.exitName === "Cliff_Descent")?.status).toBe(
      "ready"
    );
    expect(summary.exfilReadiness.find((e) => e.exitName === "Customs_VEx")?.status).toBe(
      "in_stash"
    );
  });

  it("extracts active Storyline steps, skips completed objectives, normalizes map names, and matches case-insensitive conditionProgress", () => {
    const { storyIndex, storyStatus } = makeStoryFixture({
      storyIndex: {
        chapters: [
          {
            chapterId: "tour",
            order: 1,
            name: "Tour",
            description: null,
            noteCount: 0,
            failPointCount: 0,
            majorEvidenceIds: [],
            steps: [
              makeStoryStep({
                stepId: "step-tour-done",
                chapterId: "tour",
                map: { id: "bigmap", name: "Customs", source: "LocationId" },
              }),
            ],
          },
          {
            chapterId: "batya",
            order: 2,
            name: "Batya",
            description: null,
            noteCount: 0,
            failPointCount: 0,
            majorEvidenceIds: [],
            steps: [
              makeStoryStep({
                stepId: "step-batya-interchange",
                chapterId: "batya",
                traderId: TEST_TRADER_IDS.MECHANIC,
                traderName: "Mechanic",
                map: null,
                title: "Recover Interchange ARRS Signal",
                objectives: [
                  {
                    conditionId: "cond-done",
                    conditionType: "VisitPlace",
                    text: "Already visited",
                    hintText: null,
                    targetId: null,
                    targetName: null,
                    requiredCount: 1,
                    isCompletableItem: false,
                    isTape: false,
                    variableGroupId: null,
                    noteId: null,
                    parentId: null,
                    map: { id: "interchange", name: "Interchange", source: "LocationId" },
                  },
                  {
                    conditionId: "cond-arrs",
                    conditionType: "CompletableItem",
                    text: "Locate ARRS tape",
                    hintText: null,
                    targetId: null,
                    targetName: null,
                    requiredCount: 2,
                    isCompletableItem: true,
                    isTape: true,
                    variableGroupId: null,
                    noteId: null,
                    parentId: null,
                    map: { id: "interchange", name: "Interchange", source: "LocationId" },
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
            completedConditionIds: [],
            conditionProgress: {},
          },
          "step-batya-interchange": {
            stepId: "step-batya-interchange",
            status: TaskStatus.Started,
            completedConditionIds: ["cond-done"],
            conditionProgress: { "COND-ARRS": { current: 1, target: 2 } },
          },
        },
        activeHazards: [
          {
            hazardId: "haz-ic",
            severity: "Critical",
            category: "TapeOrder",
            chapterId: "batya",
            chapterName: "Batya",
            stepId: "step-batya-interchange",
            mapId: "interchange",
            relatedSideTaskId: null,
            title: "Play ARRS Tape First",
            message: "Listen in stash.",
          },
        ],
      },
    });

    const ic = extractActiveStoryMapItems(storyIndex, storyStatus, "Interchange");
    expect(ic.steps).toHaveLength(1);
    expect(ic.steps[0].objectives.map((o) => [o.conditionId, o.current, o.target])).toEqual([
      ["cond-arrs", 1, 2],
    ]);
    expect(ic.hazards.map((h) => h.hazardId)).toEqual(["haz-ic"]);

    expect(extractActiveStoryMapItems(storyIndex, storyStatus, "Customs").steps).toHaveLength(0);
    expect(extractActiveStoryMapItems(null, null, "interchange")).toEqual({
      mapId: "interchange",
      steps: [],
      hazards: [],
    });
  });

  it("classifies bring-into-raid objective types, maps structured kill targets safely, and detects mid-game Customs conflicts & synergies", () => {
    expect(isBringIntoRaidObjectiveType("Plant")).toBe(true);
    expect(isBringIntoRaidObjectiveType("LeaveItemAtLocationCondition")).toBe(true);
    expect(isBringIntoRaidObjectiveType("UseItem", false)).toBe(true);
    expect(isBringIntoRaidObjectiveType("UseItem")).toBe(true);
    expect(isBringIntoRaidObjectiveType("UseItem", true)).toBe(false);

    expect(inferEliminationTargets(["Savage"])).toEqual([
      { key: "scav", label: "Scav eliminations" },
    ]);
    expect(inferEliminationTargets(["bossBully", "followerBully"])).toEqual([
      { key: "boss:reshala", label: "Reshala / Guard eliminations" },
    ]);
    expect(inferEliminationTargets(null, "Убейте 5 диких на Таможне")).toEqual([]);
    expect(inferEliminationTargets([], "タモジュニャでスカブを5人倒す")).toEqual([]);

    // 12 overlapping Customs tasks with night/day windows, weapon conflicts, and Dorms synergies
    const tasks: TaskBranchDto[] = [];
    const statuses: TaskStatusTaskDto[] = [];
    for (let i = 0; i < 12; i++) {
      const taskId = `q-customs-${i}`;
      const objectives: TaskConditionNodeDto[] = [
        makeHandoverObjective(taskId, 0, [`tpl-${i}`], [`Item ${i}`], 1, true, "bigmap"),
      ];
      if (i < 4) {
        objectives.push(
          makeObjective({
            objectiveId: `obj-${taskId}-kill`,
            conditionId: `cond-${taskId}-kill`,
            taskId,
            map: { id: "bigmap", name: "Customs", source: "LocationId" },
            taskType: "Kill",
            conditionText: "Eliminate Scavs around Dorms",
            requiredCount: 5,
            raidConstraints: {
              daytimeFrom: i === 0 ? 22 : 6,
              daytimeTo: i === 0 ? 4 : 18,
              weaponLabels: i === 0 ? ["MP-133"] : i === 1 ? ["AKM"] : [],
            },
          })
        );
      }
      tasks.push(makeTask({ taskId, title: `Customs Quest ${i}`, objectives }));
      statuses.push({
        taskId,
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      });
    }

    const { built } = makeTestIndex(tasks);
    const prep = buildRaidPrepSummary("bigmap", built, buildLiveStatusMaps(statuses), [])!;
    expect(prep.taskCount).toBe(12);
    expect(prep.hasTimeWindowConflict).toBe(true);
    expect(prep.loadoutConflicts.length).toBeGreaterThan(0);
    expect(prep.synergyClusters.length).toBeGreaterThan(0);
  });

  it("computes locked maps from Story locationUnlocks and auto-unlocks via profile, completed sourceId, or active map step", () => {
    const { storyIndex, storyStatus } = makeStoryFixture({
      storyIndex: {
        chapters: [
          {
            chapterId: "tour",
            order: 0,
            name: "Tour",
            description: null,
            noteCount: 0,
            failPointCount: 0,
            majorEvidenceIds: [],
            steps: [
              makeStoryStep({
                stepId: "step-unlock-customs",
                chapterId: "tour",
                title: "Talk to Ragman",
                map: { id: "interchange", name: "Interchange", source: "LocationId" },
              }),
            ],
          },
          {
            chapterId: "boreas",
            order: 9,
            name: "Boreas",
            description: null,
            noteCount: 0,
            failPointCount: 0,
            majorEvidenceIds: [],
            steps: [
              makeStoryStep({
                stepId: "step-icebreaker-visit",
                chapterId: "boreas",
                title: "Arrive at the icebreaker",
                map: { id: "icebreaker", name: "Icebreaker", source: "LocationId" },
              }),
            ],
          },
        ],
        locationUnlocks: [
          {
            mapId: "bigmap",
            mapName: "Customs",
            sourceKind: "StoryStep",
            chapterId: "tour",
            sourceId: "step-unlock-customs",
            sourceTitle: "Talk to Ragman",
          },
          {
            mapId: "tarkovstreets",
            mapName: "Streets of Tarkov",
            sourceKind: "StoryStep",
            chapterId: "tour",
            sourceId: "step-unlock-streets",
            sourceTitle: "Pay Therapist",
          },
          {
            mapId: "icebreaker",
            mapName: "Icebreaker",
            sourceKind: "StoryStep",
            chapterId: "boreas",
            sourceId: "step-hovercraft",
            sourceTitle: "Board hovercraft",
          },
          {
            mapId: "terminal",
            mapName: "Terminal",
            sourceKind: "StoryStep",
            chapterId: "ticket",
            sourceId: "step-terminal",
            sourceTitle: "Terminal Escape",
          },
        ],
      },
      storyStatus: {
        unlockedLocations: ["tarkovstreets"],
        stepStatuses: {
          "STEP-UNLOCK-CUSTOMS": {
            stepId: "STEP-UNLOCK-CUSTOMS",
            status: TaskStatus.Success,
            completedConditionIds: [],
            conditionProgress: {},
          },
          "step-icebreaker-visit": {
            stepId: "step-icebreaker-visit",
            status: TaskStatus.Started,
            completedConditionIds: [],
            conditionProgress: {},
          },
        },
      },
    });

    const locked = buildLockedMapUnlockMap(storyIndex, storyStatus, []);
    expect(locked.has("tarkovstreets")).toBe(false);
    expect(locked.has("bigmap")).toBe(false);
    expect(locked.has("icebreaker")).toBe(false);
    expect(locked.get("terminal")).toMatchObject({
      mapId: "terminal",
      sourceTitle: "Terminal Escape",
    });
  });
});
