// @vitest-environment happy-dom

import { render } from "preact";
import { act } from "preact/test-utils";
import { afterEach, describe, expect, it, vi } from "vitest";
import { buildUnlockSearchEntries, computeKappaReadiness } from "../domain/progressionIntel";
import { buildRaidPrepSummary } from "../domain/raidPrep";
import {
  buildLiveStatusMaps,
  buildTaskIndex,
  extractGunsmithTasks,
  LIGHTKEEPER_TRADER_ID,
  normalizeMapBucketId,
} from "../domain/taskIndex";
import { createTranslator } from "../i18n";
import { formatObjectiveTypeLabel, formatRewardTypeLabel } from "../i18n/labels";
import { appStore } from "../state/store";
import type {
  AchievementProgressResponseDto,
  HideoutProgressResponseDto,
  MapExfilDto,
  RaidBoardMetaDto,
  RequiredItemInventoryStackDto,
  TaskBranchDto,
  TaskStatusProfileDto,
  TaskStatusTraderInfoDto,
  TaskTreeIndexResponseDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import { AchievementsTab } from "../views/dashboard/AchievementsTab";
import { GunsmithTab } from "../views/dashboard/GunsmithTab";
import { HideoutTab } from "../views/dashboard/HideoutTab";
import { OverviewTab } from "../views/dashboard/OverviewTab";
import { TradersKappaTab } from "../views/dashboard/TradersKappaTab";

const COLLECTOR_ID = "5c51aac186f77432ea65c552";
const PRAPOR_ID = "54cb50c76803fa8b248b4571";
const THERAPIST_ID = "54cb57776803fa99248b456e";
const SKIER_ID = "58330581ace78e27b8b10cee";
const PEACEKEEPER_ID = "5935c25fb3acc3127c3d8cd9";
const MECHANIC_ID = "5a7c2eca46aef81a7ca2145d";
const RAGMAN_ID = "5ac3b934156ae10c4430e83c";
const JAEGER_ID = "5c0647fdd443bc2504c2d371";
const FENCE_ID = "579dc571d53a0658a154fbec";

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
    salesSum: 2_000_000,
    standing,
    nextResupply: 0,
    unlocked: true,
    disabled: false,
  };
}

function makeModernCollectorFixture() {
  const tradersMeta = [
    { traderId: PRAPOR_ID, name: "Prapor", slug: "prapor", order: 0 },
    { traderId: THERAPIST_ID, name: "Therapist", slug: "therapist", order: 1 },
    { traderId: SKIER_ID, name: "Skier", slug: "skier", order: 2 },
    { traderId: PEACEKEEPER_ID, name: "Peacekeeper", slug: "peacekeeper", order: 3 },
    { traderId: MECHANIC_ID, name: "Mechanic", slug: "mechanic", order: 4 },
    { traderId: RAGMAN_ID, name: "Ragman", slug: "ragman", order: 5 },
    { traderId: JAEGER_ID, name: "Jaeger", slug: "jaeger", order: 6 },
    { traderId: FENCE_ID, name: "Fence", slug: "fence", order: 7 },
  ];

  const prereqTasks = [
    makeTask({ taskId: "q-kp-1", title: "Crisis", traderId: THERAPIST_ID, minLevel: 48 }),
    makeTask({ taskId: "q-kp-2", title: "Psycho Sniper", traderId: MECHANIC_ID, minLevel: 35 }),
    makeTask({ taskId: "q-kp-3", title: "The Guide", traderId: PEACEKEEPER_ID, minLevel: 40 }),
    makeTask({ taskId: "q-kp-4", title: "Intimidator", traderId: PRAPOR_ID, minLevel: 45 }),
  ];

  const collectorObjectives = [
    {
      objectiveId: "col-obj-1",
      conditionId: "col-c-1",
      rootConditionId: "col-c-1",
      taskId: COLLECTOR_ID,
      map: null,
      taskType: "HandoverItem",
      targetTaskId: null,
      conditionText: "Hand over Old firesteel",
      requiredCount: 1,
      requiredItems: [
        {
          targetItemTpls: ["tpl-firesteel"],
          targetItemLabels: ["Old firesteel"],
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
    {
      objectiveId: "col-obj-2",
      conditionId: "col-c-2",
      rootConditionId: "col-c-2",
      taskId: COLLECTOR_ID,
      map: null,
      taskType: "HandoverItem",
      targetTaskId: null,
      conditionText: "Hand over Antique axe",
      requiredCount: 1,
      requiredItems: [
        {
          targetItemTpls: ["tpl-axe"],
          targetItemLabels: ["Antique axe"],
          quantity: 1,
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
    {
      objectiveId: "col-obj-3",
      conditionId: "col-c-3",
      rootConditionId: "col-c-3",
      taskId: COLLECTOR_ID,
      map: null,
      taskType: "HandoverItem",
      targetTaskId: null,
      conditionText: "Hand over Golden rooster figurine",
      requiredCount: 1,
      requiredItems: [
        {
          targetItemTpls: ["tpl-rooster"],
          targetItemLabels: ["Golden rooster figurine"],
          quantity: 1,
          foundInRaid: true,
          targetMatch: "AnyOf",
        },
      ],
      completionState: "Unknown",
      conditionIndex: 2,
      parentId: null,
      visibilityConditionTargets: [],
      children: [],
    },
  ];

  const collector = makeTask({
    taskId: COLLECTOR_ID,
    taskName: "Collector",
    title: "Collector",
    traderId: FENCE_ID,
    minLevel: 40,
    prerequisiteTaskIds: prereqTasks.map((t) => t.taskId),
    startRequirements: [
      { kind: "Level", compareMethod: ">=", value: 40 },
      { kind: "TraderLoyalty", traderId: PRAPOR_ID, compareMethod: ">=", value: 4 },
      { kind: "TraderLoyalty", traderId: THERAPIST_ID, compareMethod: ">=", value: 4 },
      { kind: "TraderLoyalty", traderId: SKIER_ID, compareMethod: ">=", value: 4 },
      { kind: "TraderLoyalty", traderId: PEACEKEEPER_ID, compareMethod: ">=", value: 4 },
      { kind: "TraderLoyalty", traderId: MECHANIC_ID, compareMethod: ">=", value: 4 },
      { kind: "TraderLoyalty", traderId: RAGMAN_ID, compareMethod: ">=", value: 4 },
      { kind: "TraderLoyalty", traderId: JAEGER_ID, compareMethod: ">=", value: 4 },
      { kind: "TraderStanding", traderId: FENCE_ID, compareMethod: ">=", value: 3.0 },
    ],
    objectives: collectorObjectives,
  });

  const meta: RaidBoardMetaDto = {
    modVersion: "5.0.0",
    indexVersion: "eft-1.0-kappa",
    indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
    collectorTaskId: COLLECTOR_ID,
    traders: tradersMeta,
    maps: [],
    specialItemTpls: [],
  };

  const tree: TaskTreeIndexResponseDto = {
    apiVersion: "1.0.0",
    indexVersion: "eft-1.0-kappa",
    generatedAtUtc: "2026-12-21T00:00:00Z",
    buildDurationMs: 1,
    stats: { traderCount: 8, taskCount: 5, leafCount: 3, unresolvedLeafCount: 0 },
    traders: [
      { traderId: PRAPOR_ID, name: "Prapor", tasks: [prereqTasks[3]] },
      { traderId: THERAPIST_ID, name: "Therapist", tasks: [prereqTasks[0]] },
      { traderId: PEACEKEEPER_ID, name: "Peacekeeper", tasks: [prereqTasks[2]] },
      { traderId: MECHANIC_ID, name: "Mechanic", tasks: [prereqTasks[1]] },
      { traderId: FENCE_ID, name: "Fence", tasks: [collector] },
    ],
  };

  const taskIndex = buildTaskIndex(tree, meta);
  const statusMaps = buildLiveStatusMaps([
    { taskId: "q-kp-1", status: TaskStatus.Success, completedConditionIds: [], objectives: [] },
    { taskId: "q-kp-2", status: TaskStatus.Success, completedConditionIds: [], objectives: [] },
    { taskId: "q-kp-3", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
    { taskId: "q-kp-4", status: TaskStatus.Locked, completedConditionIds: [], objectives: [] },
    {
      taskId: COLLECTOR_ID,
      status: TaskStatus.Locked,
      completedConditionIds: ["col-c-1"],
      objectives: [
        {
          objectiveId: "col-obj-1",
          conditionId: "col-c-1",
          state: ObjectiveProgressState.Complete,
          progress: { current: 1, required: 1, percent: 100 },
          quantity: { current: 1, required: 1 },
        },
      ],
    },
  ]);

  const traderStatusById = new Map<string, TaskStatusTraderInfoDto>([
    [PRAPOR_ID, makeTraderStatus(PRAPOR_ID, 4, 0.8)],
    [THERAPIST_ID, makeTraderStatus(THERAPIST_ID, 4, 0.9)],
    [SKIER_ID, makeTraderStatus(SKIER_ID, 4, 0.75)],
    [PEACEKEEPER_ID, makeTraderStatus(PEACEKEEPER_ID, 3, 0.5)],
    [MECHANIC_ID, makeTraderStatus(MECHANIC_ID, 3, 0.4)],
    [RAGMAN_ID, makeTraderStatus(RAGMAN_ID, 2, 0.3)],
    [JAEGER_ID, makeTraderStatus(JAEGER_ID, 2, 0.25)],
    [FENCE_ID, makeTraderStatus(FENCE_ID, 1, 1.85)],
  ]);

  const inventoryStacks: RequiredItemInventoryStackDto[] = [
    { templateId: "tpl-axe", count: 1, foundInRaid: true },
    { templateId: "tpl-rooster", count: 1, foundInRaid: false }, // non-FIR should not count
  ];

  return { taskIndex, statusMaps, traderStatusById, inventoryStacks };
}

let mountRoot: HTMLDivElement | null = null;

function createMount(): HTMLDivElement {
  mountRoot = document.createElement("div");
  document.body.appendChild(mountRoot);
  return mountRoot;
}

afterEach(() => {
  if (mountRoot) {
    const el = mountRoot;
    act(() => render(null, el));
    el.remove();
    mountRoot = null;
  }
  vi.restoreAllMocks();
});

describe("Milestone 2B: EFT 1.0 progression systems", () => {
  it("computes unified EFT 1.0 Collector readiness vs classic ancestor chain readiness", () => {
    const { taskIndex, statusMaps, traderStatusById, inventoryStacks } =
      makeModernCollectorFixture();

    // Player Lv 32: 2/5 tasks + 3/8 trader reqs + 0/1 level req = 5/14 criteria
    const modern = computeKappaReadiness(
      taskIndex,
      statusMaps,
      traderStatusById,
      32,
      inventoryStacks
    );
    expect(modern.isModernCollector).toBe(true);
    expect(modern.levelRequired).toBe(40);
    expect(modern.levelMet).toBe(false);
    expect(modern.traderRequirements).toHaveLength(8);
    expect(modern.traderRequirements.filter((r) => r.isMet)).toHaveLength(3);
    const fenceReq = modern.traderRequirements.find((r) => r.traderId === FENCE_ID)!;
    expect(fenceReq.kind).toBe("standing");
    expect(fenceReq.requiredValue).toBe(3.0);
    expect(fenceReq.currentValue).toBe(1.85);
    expect(fenceReq.isMet).toBe(false);

    expect(modern.totalTaskCount).toBe(5);
    expect(modern.completedTaskCount).toBe(2);
    expect(modern.remainingTaskIds.size).toBe(3);

    // Collector items: 1 completed (firesteel) + 1 FIR in stash (axe), rooster is non-FIR -> 2/3
    expect(modern.collectorItems).toEqual({
      total: 3,
      completed: 1,
      ownedFir: 1,
      readyOrCompleted: 2,
    });

    expect(modern.totalCriteria).toBe(14);
    expect(modern.totalCriteriaMet).toBe(5);
    expect(modern.progressPercent).toBe(Math.round((5 / 14) * 100));

    // Classic Collector (no TraderLoyalty / TraderStanding startRequirements)
    const classicPrereq = makeTask({ taskId: "q-classic-1", traderId: PRAPOR_ID });
    const classicCollector = makeTask({
      taskId: COLLECTOR_ID,
      title: "Collector",
      traderId: FENCE_ID,
      prerequisiteTaskIds: ["q-classic-1"],
    });
    const classicIndex = buildTaskIndex(
      {
        apiVersion: "1.0.0",
        indexVersion: "classic-kappa",
        generatedAtUtc: "2026-12-21T00:00:00Z",
        buildDurationMs: 1,
        stats: { traderCount: 2, taskCount: 2, leafCount: 0, unresolvedLeafCount: 0 },
        traders: [
          { traderId: PRAPOR_ID, name: "Prapor", tasks: [classicPrereq] },
          { traderId: FENCE_ID, name: "Fence", tasks: [classicCollector] },
        ],
      },
      null
    );
    const classicStatus = buildLiveStatusMaps([
      {
        taskId: "q-classic-1",
        status: TaskStatus.Success,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const classic = computeKappaReadiness(classicIndex, classicStatus, traderStatusById, 20);
    expect(classic.isModernCollector).toBe(false);
    expect(classic.totalTaskCount).toBe(2);
    expect(classic.completedTaskCount).toBe(1);
    expect(classic.totalCriteria).toBe(2);
    expect(classic.totalCriteriaMet).toBe(1);
    expect(classic.progressPercent).toBe(50);
  });

  it("extracts Gunsmith, Gunsmith Master (sorted Part 1..13), and other WeaponAssembly tasks", () => {
    const gsMp133 = makeTask({
      taskId: "gs-mp133",
      taskName: "Gunsmith - MP-133",
      title: "Gunsmith - MP-133",
      traderId: MECHANIC_ID,
      minLevel: 2,
      taskType: "WeaponAssembly",
    });
    const gsAks = makeTask({
      taskId: "gs-aks74u",
      taskName: "Gunsmith - AKS-74U",
      title: "Gunsmith - AKS-74U",
      traderId: MECHANIC_ID,
      minLevel: 5,
      prerequisiteTaskIds: ["gs-mp133"],
      taskType: "WeaponAssembly",
    });
    const gsMaster3 = makeTask({
      taskId: "gsm-3",
      taskName: "Gunsmith Master - Part 3",
      title: "Gunsmith Master - Part 3",
      traderId: MECHANIC_ID,
      minLevel: 20,
      taskType: "WeaponAssembly",
    });
    const gsMaster1 = makeTask({
      taskId: "gsm-1",
      taskName: "Gunsmith Master - Part 1",
      title: "Gunsmith Master - Part 1",
      traderId: MECHANIC_ID,
      minLevel: 25, // even with higher minLevel, partNumber 1 sorts before part 3 in master group
      taskType: "WeaponAssembly",
    });
    const breathingRoom = makeTask({
      taskId: "q-breathing-room",
      taskName: "Breathing Room",
      title: "Breathing Room",
      traderId: MECHANIC_ID,
      minLevel: 12,
      objectives: [
        {
          objectiveId: "br-obj",
          conditionId: "br-c",
          rootConditionId: "br-c",
          taskId: "q-breathing-room",
          map: null,
          taskType: "WeaponAssembly",
          targetTaskId: null,
          conditionText: "Modify an M4A1",
          requiredCount: 1,
          requiredItems: null,
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
          weaponAssembly: {
            targetItemTpls: ["tpl-m4a1"],
            containsItemTpls: [],
            requiredCategoryIds: [],
            durability: null,
            ergonomics: { compareMethod: ">=", value: 50 },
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
    });
    const regularTask = makeTask({
      taskId: "q-regular",
      taskName: "Signal - Part 1",
      title: "Signal - Part 1",
      traderId: MECHANIC_ID,
    });

    const index = buildTaskIndex(
      {
        apiVersion: "1.0.0",
        indexVersion: "gs-1.0",
        generatedAtUtc: "2026-12-21T00:00:00Z",
        buildDurationMs: 1,
        stats: { traderCount: 1, taskCount: 6, leafCount: 1, unresolvedLeafCount: 0 },
        traders: [
          {
            traderId: MECHANIC_ID,
            name: "Mechanic",
            tasks: [breathingRoom, gsMaster3, gsAks, regularTask, gsMaster1, gsMp133],
          },
        ],
      },
      null
    );

    const extracted = extractGunsmithTasks(index);
    expect(extracted.map((e) => [e.task.taskId, e.group, e.partNumber])).toEqual([
      ["gs-mp133", "gunsmith", null],
      ["gs-aks74u", "gunsmith", null],
      ["gsm-1", "gunsmith_master", 1],
      ["gsm-3", "gunsmith_master", 3],
      ["q-breathing-room", "other", null],
    ]);
  });

  it("normalizes sandbox_start/laboratory_dark, assigns story NPC colors, resolves To the Light, and maps 1.0 condition/reward labels", () => {
    expect(normalizeMapBucketId("sandbox_start")).toBe("sandbox");
    expect(normalizeMapBucketId("sandbox_high")).toBe("sandbox");
    expect(normalizeMapBucketId("laboratory_dark")).toBe("laboratory");
    expect(normalizeMapBucketId("factory4_night")).toBe("factory4_day");

    // Story NPC colors + EFT 1.0 Lightkeeper "To the Light" chain + LocationUnlock/TraderDialogueUnlock
    const qPreLight = makeTask({
      taskId: "q-pre-light",
      title: "Signal Relay",
      traderId: MECHANIC_ID,
      rewards: [
        { type: "LocationUnlock", label: "The Labyrinth", amount: null },
        { type: "TraderDialogueUnlock", label: "Mr. Kerman Dialogue", amount: null },
      ],
    });
    const qToTheLight = makeTask({
      taskId: "q-to-the-light",
      taskName: "To the Light",
      title: "To the Light",
      traderId: MECHANIC_ID,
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
      // No direct prerequisiteTaskIds linking back to To the Light (EFT 1.0 pattern)
    });

    const meta: RaidBoardMetaDto = {
      modVersion: "5.0.0",
      indexVersion: "eft-1.0-lk",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorTaskId: COLLECTOR_ID,
      traders: [
        { traderId: MECHANIC_ID, name: "Mechanic", slug: "mechanic", order: 0 },
        { traderId: LIGHTKEEPER_TRADER_ID, name: "Lightkeeper", slug: "lightkeeper", order: 1 },
        { traderId: "npc-kerman", name: "Mr. Kerman", slug: "mr-kerman", order: 2 },
        { traderId: "npc-voevoda", name: "Voevoda", slug: "voevoda", order: 3 },
        { traderId: "npc-taran", name: "Taran", slug: "taran", order: 4 },
        { traderId: "npc-survivor", name: "Survivor", slug: "survivor", order: 5 },
        { traderId: "npc-radio", name: "Radio Station", slug: "radio-station", order: 6 },
        { traderId: "npc-story", name: "Story", slug: "story", order: 7 },
      ],
      maps: [],
      specialItemTpls: [],
    };
    const index = buildTaskIndex(
      {
        apiVersion: "1.0.0",
        indexVersion: "eft-1.0-lk",
        generatedAtUtc: "2026-12-21T00:00:00Z",
        buildDurationMs: 1,
        stats: { traderCount: 2, taskCount: 3, leafCount: 0, unresolvedLeafCount: 0 },
        traders: [
          { traderId: MECHANIC_ID, name: "Mechanic", tasks: [qPreLight, qToTheLight] },
          { traderId: LIGHTKEEPER_TRADER_ID, name: "Lightkeeper", tasks: [qLkInfo] },
        ],
      },
      meta
    );

    expect(index.traderColorById.get("npc-kerman")).toBe("#c8a052");
    expect(index.traderColorById.get("npc-voevoda")).toBe("#548f74");
    expect(index.traderColorById.get("npc-taran")).toBe("#6e77a8");
    expect(index.traderColorById.get("npc-survivor")).toBe("#6290ad");
    expect(index.traderColorById.get("npc-radio")).toBe("#b86d7a");
    expect(index.traderColorById.get("npc-story")).toBe("#c8ae74");

    expect(index.lightkeeperUnlockTaskId).toBe("q-to-the-light");
    expect(Array.from(index.lightkeeperChainIds).sort()).toEqual([
      "q-lk-info",
      "q-pre-light",
      "q-to-the-light",
    ]);

    const unlocks = buildUnlockSearchEntries(index, null);
    expect(unlocks.some((u) => u.rewardType === "LocationUnlock")).toBe(true);
    expect(unlocks.some((u) => u.rewardType === "TraderDialogueUnlock")).toBe(true);

    expect(formatObjectiveTypeLabel("CompletableItem", "en")).toBe("Item Condition");
    expect(formatObjectiveTypeLabel("LocationTrigger", "en")).toBe("Location Trigger");
    expect(formatObjectiveTypeLabel("HasItem", "en")).toBe("Carry Item");
    expect(formatObjectiveTypeLabel("SearchAndDestroy", "en")).toBe("Search & Destroy");
    expect(formatObjectiveTypeLabel("PrestigeLevel", "en")).toBe("Prestige Level");
    expect(formatObjectiveTypeLabel("GlobalVariableValue", "en")).toBe("World State");
    expect(formatRewardTypeLabel("LocationUnlock", "en")).toBe("Location Unlock");
    expect(formatRewardTypeLabel("TraderDialogueUnlock", "en")).toBe("Dialogue Unlock");
  });

  it("consumes structured mapExfils entries with isTransit === true in raidPrep", () => {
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
        exitName: "customs_to_reserve_transit",
        displayName: "Transit to Reserve",
        passageRequirement: "Transit",
        eligibleForPmc: true,
        isTransit: true,
        targetMapId: "RezervBase",
        targetMapName: "Reserve",
      },
    ];

    const transitTask = makeTask({
      taskId: "q-transit",
      title: "Marathon Run",
      traderId: PRAPOR_ID,
      objectives: [
        {
          objectiveId: "obj-tr-1",
          conditionId: "c-tr-1",
          rootConditionId: "c-tr-1",
          taskId: "q-transit",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "Transit",
          targetTaskId: null,
          conditionText: "Use the transit from Customs to Factory",
          requiredCount: 1,
          requiredItems: null,
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
        {
          objectiveId: "obj-tr-2",
          conditionId: "c-tr-2",
          rootConditionId: "c-tr-2",
          taskId: "q-transit",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "Transit",
          targetTaskId: null,
          conditionText: "Transit to Shoreline",
          requiredCount: 1,
          requiredItems: null,
          completionState: "Unknown",
          conditionIndex: 1,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
      ],
    });

    const meta: RaidBoardMetaDto = {
      modVersion: "5.0.0",
      indexVersion: "transit-1",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorTaskId: COLLECTOR_ID,
      traders: [{ traderId: PRAPOR_ID, name: "Prapor", slug: "prapor", order: 0 }],
      maps: [
        {
          mapId: "bigmap",
          name: "Customs",
          order: 0,
          bannerUrl: null,
          isSynthetic: false,
          exfils: structuredExfils,
        },
      ],
      specialItemTpls: [],
    };
    const index = buildTaskIndex(
      {
        apiVersion: "1.0.0",
        indexVersion: "transit-1",
        generatedAtUtc: "2026-12-21T00:00:00Z",
        buildDurationMs: 1,
        stats: { traderCount: 1, taskCount: 1, leafCount: 2, unresolvedLeafCount: 0 },
        traders: [{ traderId: PRAPOR_ID, name: "Prapor", tasks: [transitTask] }],
      },
      meta
    );
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-transit",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const summary = buildRaidPrepSummary("bigmap", index, statusMaps, [])!;
    expect(summary.exfilRequirements).toHaveLength(2);

    const factoryTransit = summary.exfilRequirements.find(
      (e) => e.exitName === "customs_to_factory_transit"
    );
    expect(factoryTransit).toBeDefined();
    expect(factoryTransit!.isTransit).toBe(true);
    expect(factoryTransit!.displayName).toBe("Transit to Factory (Warehouse 4)");
    expect(factoryTransit!.targetMapId).toBe("factory4_day");
    expect(factoryTransit!.targetMapName).toBe("Factory");

    // Fallback text-parsed transit still works when no structured transit matches Shoreline
    const shorelineFallback = summary.exfilRequirements.find((e) =>
      e.displayName.includes("Shoreline")
    );
    expect(shorelineFallback).toBeDefined();
    expect(shorelineFallback!.isTransit).toBe(true);
  });

  it("renders Collector Requirements checklist & Fence 3.0 threshold in TradersKappaTab", () => {
    const { taskIndex, statusMaps, traderStatusById, inventoryStacks } =
      makeModernCollectorFixture();
    vi.spyOn(appStore, "getState").mockReturnValue({
      ...appStore.getState(),
      activeProfile: { profileId: "p1", nickname: "Nyx", side: "Usec", level: 32 },
      inventoryStacks,
      traderStatusById,
    });

    const root = createMount();
    const t = createTranslator("en");
    act(() => {
      render(
        <TradersKappaTab
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          traderStatusById={traderStatusById}
          t={t}
        />,
        root
      );
    });

    const checklist = root.querySelector(".nrc-collector-reqs-card");
    expect(checklist).not.toBeNull();
    const text = checklist!.textContent ?? "";
    expect(text).toContain("Collector Requirements");
    expect(text).toContain("5 / 14");
    expect(text).toContain("PMC Lv 32/40");
    expect(text).toContain("Prapor LL4");
    expect(text).toContain("Peacekeeper LL3/4");
    expect(text).toContain("Fence Rep 1.85/3.00");
    expect(text).toContain("Collector Items: 2/3 FIR");

    // Fence trader card notes Collector: 3.00 alongside Max Rep: 6.00
    expect(root.textContent).toContain("Collector: 3.00 · Max Rep: 6.00");
  });

  it("renders Prestige 1-6 ladder, rewards, conditional LeagueRank pill, and modern Kappa KPI in OverviewTab", () => {
    const { taskIndex, statusMaps, traderStatusById, inventoryStacks } =
      makeModernCollectorFixture();
    vi.spyOn(appStore, "getState").mockReturnValue({
      ...appStore.getState(),
      traderStatusById,
      inventoryStacks,
    });

    const t = createTranslator("en");
    const root = createMount();

    const profileWithLeague: TaskStatusProfileDto = {
      profileId: "p1",
      nickname: "Nyx",
      side: "Usec",
      level: 32,
      experience: 1_200_000,
      prestigeLevel: 2,
      leagueRank: 4,
      leagueMaxRank: 10,
      leagueRankName: "Gold IV",
      prestige: {
        currentLevel: 2,
        currentIconUrl: null,
        maxLevel: 6,
        nextTier: {
          level: 3,
          id: "prestige-3",
          name: "Prestige 3",
          iconUrl: null,
          metCount: 1,
          totalCount: 2,
          conditions: [
            { id: "c1", label: "PMC Level", current: 32, required: 55, isMet: false },
            { id: "c2", label: "Kappa", current: 1, required: 1, isMet: true },
          ],
          rewards: [
            { type: "Customization", label: "Prestige 3 Dogtag", amount: 1 },
            { type: "Item", label: "Prestige Poster", amount: 2 },
          ],
        },
        allTiers: [1, 2, 3, 4, 5, 6].map((lvl) => ({
          level: lvl,
          id: `prestige-${lvl}`,
          title: `Prestige ${lvl}`,
          iconUrl: null,
          conditionCount: 6,
          rewards: [{ type: "Customization", label: `Tier ${lvl} Crest`, amount: 1 }],
        })),
      },
    };

    act(() => {
      render(
        <OverviewTab
          skillGroups={[]}
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          activeProfile={profileWithLeague}
          inventoryStacks={inventoryStacks}
          t={t}
        />,
        root
      );
    });

    const text = root.textContent ?? "";
    expect(text).toContain("5 / 14");
    expect(text).toContain("Tasks 2/5 · Traders 3/8 · Items 2/3");
    expect(text).toContain("Prestige 2 / 6");
    expect(text).toContain("Prestige 3 Dogtag");
    expect(text).toContain("2× Prestige Poster");
    expect(text).toContain("Prestige Ladder (6 Tiers)");
    expect(root.querySelector(".nrc-league-rank-pill")?.textContent).toContain("Gold IV (4/10)");

    // When leagueRank is null/undefined, LeagueRank pill MUST NOT render
    const profileNoLeague: TaskStatusProfileDto = {
      ...profileWithLeague,
      leagueRank: null,
      leagueMaxRank: null,
      leagueRankName: null,
    };
    act(() => {
      render(
        <OverviewTab
          skillGroups={[]}
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          activeProfile={profileNoLeague}
          inventoryStacks={inventoryStacks}
          t={t}
        />,
        root
      );
    });
    expect(root.querySelector(".nrc-league-rank-pill")).toBeNull();
  });

  it("renders Gunsmith group pills & SPT 5.0 tooltip, Hideout 1.0 req kinds, and non-classic Achievement rarities", () => {
    const t = createTranslator("en");
    const root = createMount();

    // 1. GunsmithTab group pills + SPT 5.0 wiki tooltip
    const gs1 = makeTask({
      taskId: "gs-1",
      taskName: "Gunsmith - MP-133",
      title: "Gunsmith - MP-133",
      traderId: MECHANIC_ID,
      taskType: "WeaponAssembly",
    });
    const gsm1 = makeTask({
      taskId: "gsm-1",
      taskName: "Gunsmith Master - Part 1",
      title: "Gunsmith Master - Part 1",
      traderId: MECHANIC_ID,
      taskType: "WeaponAssembly",
    });
    const gsIndex = buildTaskIndex(
      {
        apiVersion: "1.0.0",
        indexVersion: "gs-ui",
        generatedAtUtc: "2026-12-21T00:00:00Z",
        buildDurationMs: 1,
        stats: { traderCount: 1, taskCount: 2, leafCount: 0, unresolvedLeafCount: 0 },
        traders: [{ traderId: MECHANIC_ID, name: "Mechanic", tasks: [gs1, gsm1] }],
      },
      null
    );
    const gsStatus = buildLiveStatusMaps([
      { taskId: "gs-1", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      {
        taskId: "gsm-1",
        status: TaskStatus.AvailableForStart,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    act(() => {
      render(<GunsmithTab taskIndex={gsIndex} statusMaps={gsStatus} t={t} />, root);
    });
    expect(root.textContent).toContain("Gunsmith Master");
    const wikiLink = root.querySelector<HTMLAnchorElement>(".nrc-wiki-link");
    expect(wikiLink?.title).toContain("SPT 5.0");
    expect(wikiLink?.title).not.toContain("SPT 4.1");

    // 2. HideoutTab new requirement kinds
    const hideoutProgress: HideoutProgressResponseDto = {
      apiVersion: "1.0.0",
      hideoutVersion: "ho-1.0",
      generatedAtUtc: "2026-12-21T00:00:00Z",
      profile: { profileId: "p1", nickname: "Nyx", side: "Usec", level: 20 },
      areas: [
        {
          type: 20,
          name: "Hall of Fame",
          currentLevel: 0,
          maxLevel: 1,
          progress01: 0,
          isConstructing: false,
          currentStageDescription: "",
          nextStage: {
            level: 1,
            description: "Stage 1",
            requirements: [
              {
                kind: "PrestigeLevel",
                display: "Prestige 1",
                required: 1,
                current: 0,
                isMet: false,
                requiresFoundInRaid: false,
              },
              {
                kind: "HasItem",
                display: "Special Token",
                required: 1,
                current: 0,
                isMet: false,
                requiresFoundInRaid: false,
              },
              {
                kind: "GlobalVariable",
                display: "Story Flag",
                required: 1,
                current: 1,
                isMet: true,
                requiresFoundInRaid: false,
              },
              {
                kind: "GameVersion",
                display: "Unheard Edition",
                required: 1,
                current: 1,
                isMet: true,
                requiresFoundInRaid: false,
              },
            ],
          },
          upcomingStages: [],
        },
      ],
    };

    act(() => {
      render(
        <HideoutTab
          hideoutProgress={hideoutProgress}
          taskIndex={gsIndex}
          statusMaps={gsStatus}
          locale="en"
          t={t}
        />,
        root
      );
    });
    const hoText = root.textContent ?? "";
    expect(hoText).toContain("Prestige Level");
    expect(hoText).toContain("Carry Item");
    expect(hoText).toContain("World State");
    expect(hoText).toContain("Game Edition");

    // 3. AchievementsTab non-classic rarity string ("Mythic") preserved & filterable
    const achievementsProgress: AchievementProgressResponseDto = {
      apiVersion: "1.0.0",
      achievementsVersion: "ach-1.0",
      generatedAtUtc: "2026-12-21T00:00:00Z",
      profile: { profileId: "p1", nickname: "Nyx", side: "Usec", level: 20 },
      summary: {
        total: 2,
        unlocked: 1,
        commonTotal: 1,
        commonUnlocked: 1,
        rareTotal: 0,
        rareUnlocked: 0,
        legendaryTotal: 0,
        legendaryUnlocked: 0,
      },
      achievements: [
        {
          achievementId: "ach-common",
          name: "First Raid",
          description: "Survive once",
          rarity: "Common",
          side: "Pmc",
          hidden: false,
          isCustom: false,
          index: 0,
          imageUrl: null,
          isUnlocked: true,
          unlockedAtUnix: 1700000000,
          progressPercent: 100,
          showConditions: true,
          showProgress: true,
          progressBarEnabled: true,
          conditions: [],
          rewards: [],
        },
        {
          achievementId: "ach-mythic",
          name: "Terminal Survivor",
          description: "Escape Tarkov",
          rarity: "Mythic",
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

    act(() => {
      render(
        <AchievementsTab
          achievementsProgress={achievementsProgress}
          taskIndex={gsIndex}
          locale="en"
          t={t}
        />,
        root
      );
    });

    const mythicCard = root.querySelector('[data-achievement-id="ach-mythic"]');
    expect(mythicCard).not.toBeNull();
    expect(mythicCard?.querySelector(".nrc-rarity-badge")?.textContent).toBe("Mythic");
    const raritySelect = root.querySelector<HTMLSelectElement>('select[aria-label="All Rarities"]');
    const optionValues = Array.from(raritySelect?.options ?? []).map((o) => o.value);
    expect(optionValues).toContain("mythic");
  });
});
