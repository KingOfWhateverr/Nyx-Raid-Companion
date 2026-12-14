import { describe, expect, it } from "vitest";
import { evaluateGroupKeepVerdict, evaluateItemKeepVerdict } from "../domain/hideoutIntel";
import { buildItemAllocations, computeGunsmithReadiness } from "../domain/itemAllocation";
import {
  EXPIRING_SOON_THRESHOLD_SECONDS,
  evaluateRepeatableTasksTriage,
} from "../domain/repeatableTriage";
import {
  BACKUP_SCHEMA,
  BACKUP_VERSION,
  buildSettingsBackupPayload,
  MAX_BACKUP_PINS_PER_LIST,
  parseSettingsBackupJson,
} from "../domain/settingsBackup";
import { buildLiveStatusMaps, buildTaskIndex, type GunsmithTaskEntry } from "../domain/taskIndex";
import type {
  RaidBoardMetaDto,
  RepeatableTaskDto,
  RequiredItemCategoryCountDto,
  RequiredItemInventoryStackDto,
  TaskBranchDto,
  TaskTreeIndexResponseDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";

const PRAPOR_ID = "54cb50c76803fa8b248b4571";
const THERAPIST_ID = "54cb57776803fa99248b456e";

const GASAN_TPL = "590a3efd86f77437d351a25b";
const SALEWA_TPL = "544fb45d4bdc2dee738b4568";
const BOLTS_TPL = "57347c5b245977448d35f6e1";
const ARMOR_TPL = "5c0e530286f7747fa1419862";
const MP133_TPL = "54491c4f4bdc2db1078b456c";
const GRIP_TPL = "5a7c147ce899ef001503ffb5";
const MUZZLE_TPL = "5a7c14a0e899ef001503ffb7";
const STOCK_CAT_ID = "55818a594bdc2db9688b456a";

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

function makeIndex(tasks: TaskBranchDto[]) {
  const meta: RaidBoardMetaDto = {
    modVersion: "4.1.0",
    indexVersion: "tracks2to4-1",
    indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
    collectorTaskId: "q-collector",
    traders: [
      { traderId: PRAPOR_ID, name: "Prapor", slug: "prapor", order: 0, avatarUrl: null },
      { traderId: THERAPIST_ID, name: "Therapist", slug: "therapist", order: 1, avatarUrl: null },
    ],
    maps: [
      { mapId: "bigmap", name: "Customs", order: 101, bannerUrl: null, isSynthetic: false },
      { mapId: "woods", name: "Woods", order: 102, bannerUrl: null, isSynthetic: false },
      { mapId: "shoreline", name: "Shoreline", order: 103, bannerUrl: null, isSynthetic: false },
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
    indexVersion: "tracks2to4-1",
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

describe("Equipped-on-PMC surplus protection & Gunsmith equipped tracking", () => {
  it("protects a single equipped copy (count=1, equippedCount=1, 0 task need) from sell advice", () => {
    const index = makeIndex([]);
    const statusMaps = buildLiveStatusMaps([]);
    const stacks: RequiredItemInventoryStackDto[] = [
      { templateId: ARMOR_TPL, count: 1, foundInRaid: false, equippedCount: 1 },
    ];
    const allocation = buildItemAllocations(index, statusMaps, stacks, null);
    const verdict = evaluateItemKeepVerdict(ARMOR_TPL, allocation, stacks);

    const rawSurplusTotal = Math.max(0, verdict.inStashTotal - verdict.totalNeeded);
    expect(rawSurplusTotal).toBe(1);
    expect(verdict.surplusTotal).toBe(0);
    expect(verdict.surplusFir).toBe(0);
    expect(verdict.surplusNonFir).toBe(0);
    expect(verdict.equippedTotal).toBe(1);
    expect(verdict.equippedProtected).toBe(1);
    expect(verdict.verdict).toBe("keep");
  });

  it("marks only the extra unequipped copy as surplus when count=2, equippedCount=1, 0 task need", () => {
    const index = makeIndex([]);
    const statusMaps = buildLiveStatusMaps([]);
    const stacks: RequiredItemInventoryStackDto[] = [
      { templateId: ARMOR_TPL, count: 2, foundInRaid: false, equippedCount: 1 },
    ];
    const allocation = buildItemAllocations(index, statusMaps, stacks, null);
    const verdict = evaluateItemKeepVerdict(ARMOR_TPL, allocation, stacks);

    expect(verdict.inStashTotal).toBe(2);
    expect(verdict.totalNeeded).toBe(0);
    expect(verdict.surplusTotal).toBe(1);
    expect(verdict.surplusNonFir).toBe(1);
    expect(verdict.equippedTotal).toBe(1);
    expect(verdict.equippedProtected).toBe(1);
    expect(verdict.verdict).toBe("surplus");

    // Contrast with unequipped stash copies: both are safe_to_sell
    const unequippedStacks: RequiredItemInventoryStackDto[] = [
      { templateId: ARMOR_TPL, count: 2, foundInRaid: false, equippedCount: 0 },
    ];
    const unequippedVerdict = evaluateItemKeepVerdict(
      ARMOR_TPL,
      buildItemAllocations(index, statusMaps, unequippedStacks, null),
      unequippedStacks
    );
    expect(unequippedVerdict.surplusTotal).toBe(2);
    expect(unequippedVerdict.equippedProtected).toBe(0);
    expect(unequippedVerdict.verdict).toBe("safe_to_sell");
  });

  it("tracks equippedTotal/equippedFir on groups and protects worn extras when task needs exist", () => {
    const q = makeTask({
      taskId: "q-gasan",
      title: "Sanitary Standards",
      traderId: THERAPIST_ID,
      objectives: [
        {
          objectiveId: "obj-gasan",
          conditionId: "c-gasan",
          rootConditionId: "c-gasan",
          taskId: "q-gasan",
          map: null,
          taskType: "HandoverItem",
          targetTaskId: null,
          conditionText: "Hand over Gas analyzer",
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
      ],
    });
    const index = makeIndex([q]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-gasan",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    // 1 FIR in stash (allocated to task) + 1 non-FIR equipped on PMC -> 0 safe to sell
    const stacks: RequiredItemInventoryStackDto[] = [
      { templateId: GASAN_TPL, count: 1, foundInRaid: true },
      { templateId: GASAN_TPL, count: 1, foundInRaid: false, equippedCount: 1 },
    ];
    const allocation = buildItemAllocations(index, statusMaps, stacks, null);
    expect(allocation.groups).toHaveLength(1);
    const group = allocation.groups[0];
    expect(group.equippedTotal).toBe(1);
    expect(group.equippedFir).toBe(0);

    const groupVerdict = evaluateGroupKeepVerdict(group, allocation, stacks);
    expect(groupVerdict.totalNeeded).toBe(1);
    expect(groupVerdict.inStashTotal).toBe(2);
    expect(groupVerdict.equippedTotal).toBe(1);
    expect(groupVerdict.equippedProtected).toBe(1);
    expect(groupVerdict.surplusTotal).toBe(0);
    expect(groupVerdict.verdict).toBe("keep");

    // Clamping guard when equippedCount exceeds stack count
    const overEquipped: RequiredItemInventoryStackDto[] = [
      { templateId: BOLTS_TPL, count: 1, foundInRaid: false, equippedCount: 4 },
    ];
    const clampedVerdict = evaluateItemKeepVerdict(BOLTS_TPL, allocation, overEquipped);
    expect(clampedVerdict.equippedTotal).toBe(1);
    expect(clampedVerdict.equippedProtected).toBe(1);
    expect(clampedVerdict.surplusTotal).toBe(0);
    expect(clampedVerdict.verdict).toBe("keep");
  });

  it("exposes baseWeaponEquipped and partEquippedByTpl accurately on GunsmithReadinessResult", () => {
    const entry: Pick<GunsmithTaskEntry, "objectives"> = {
      objectives: [
        {
          objectiveId: "obj-gs",
          conditionId: "c-gs",
          rootConditionId: "c-gs",
          taskId: "gs-test",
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
            targetItemTpls: [MP133_TPL],
            targetItemLabels: ["MP-133 12ga"],
            containsItemTpls: [GRIP_TPL, MUZZLE_TPL],
            containsItemLabels: ["Custom Grip", "Remington Tactical Choke"],
            requiredCategoryIds: [STOCK_CAT_ID],
            requiredCategoryLabels: ["Stock"],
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

    const stacks: RequiredItemInventoryStackDto[] = [
      { templateId: MP133_TPL, count: 1, foundInRaid: false, equippedCount: 1 },
      { templateId: GRIP_TPL, count: 1, foundInRaid: false, equippedCount: 1 },
      { templateId: GRIP_TPL, count: 1, foundInRaid: true, equippedCount: 0 },
    ];
    const categoryCounts: Record<string, RequiredItemCategoryCountDto> = {
      [STOCK_CAT_ID]: { total: 1, fir: 0 },
    };

    const readiness = computeGunsmithReadiness(entry, stacks, categoryCounts);
    expect(readiness.status).toBe("partial");
    expect(readiness.weaponOwned).toBe(true);
    expect(readiness.baseWeaponEquipped).toBe(1);
    expect(readiness.partOwnedByTpl).toEqual({
      [MP133_TPL]: 1,
      [GRIP_TPL]: 2,
      [MUZZLE_TPL]: 0,
    });
    expect(readiness.partEquippedByTpl).toEqual({
      [MP133_TPL]: 1,
      [GRIP_TPL]: 1,
      [MUZZLE_TPL]: 0,
    });
    expect(readiness.items).toEqual([
      { kind: "baseWeapon", tpl: MP133_TPL, requiredCount: 1, ownedCount: 1, equippedCount: 1 },
      { kind: "part", tpl: GRIP_TPL, requiredCount: 1, ownedCount: 2, equippedCount: 1 },
      { kind: "part", tpl: MUZZLE_TPL, requiredCount: 1, ownedCount: 0, equippedCount: 0 },
    ]);
  });
});

describe("Portable Settings Backup (settingsBackup)", () => {
  it("round-trips payload preserving normalized pins, preferences, and taskVisibility", () => {
    const built = buildSettingsBackupPayload({
      selectedProfileId: "pmc-1",
      activeProfile: { profileId: "pmc-1", nickname: "BearOps" },
      pinnedTaskIds: new Set([" q-1 ", "Q-1", "q-2"]),
      pinnedHideoutTargets: new Set([" 10 : 2 ", "10:02", "invalid", "5:0", "3:1"]),
      pinnedCraftIds: [" craft-a ", "CRAFT-A", "craft-b"],
      allocationPriority: "hideout_first",
      includeRepeatablesInItems: false,
      exportedAtUtc: "2026-12-10T12:00:00.000Z",
      taskVisibility: {
        christmasMode: "show",
        halloweenMode: "hide",
        mortarStrikesMode: "auto",
        otherEventsMode: "auto",
        showArenaTasks: false,
      },
    });

    expect(built.schema).toBe(BACKUP_SCHEMA);
    expect(built.version).toBe(BACKUP_VERSION);
    expect(built.profileId).toBe("pmc-1");
    expect(built.profileNickname).toBe("BearOps");
    expect(built.pins).toEqual({
      pinnedTaskIds: ["q-1", "q-2"],
      pinnedHideoutTargets: ["10:2", "3:1"],
      pinnedCraftIds: ["craft-a", "craft-b"],
    });
    expect(built.preferences).toEqual({
      allocationPriority: "hideout_first",
      includeRepeatablesInItems: false,
    });
    expect(built.taskVisibility).toEqual({
      christmasMode: "show",
      halloweenMode: "hide",
      mortarStrikesMode: "auto",
      otherEventsMode: "auto",
      showArenaTasks: false,
    });

    const parsed = parseSettingsBackupJson(JSON.stringify(built));
    expect(parsed.ok).toBe(true);
    if (!parsed.ok) return;
    expect(parsed.data).toEqual(built);
  });

  it("rejects invalid JSON, unsupported schema/version, and missing or invalid required fields", () => {
    const valid = buildSettingsBackupPayload({
      selectedProfileId: "pmc-1",
      pinnedTaskIds: ["q-1"],
      pinnedHideoutTargets: ["10:2"],
      pinnedCraftIds: ["c-1"],
      allocationPriority: "tasks_first",
      includeRepeatablesInItems: true,
      exportedAtUtc: "2026-12-10T12:00:00.000Z",
    });

    expect(parseSettingsBackupJson("{not-json")).toEqual({ ok: false, error: "invalid_json" });
    expect(parseSettingsBackupJson("[]")).toEqual({ ok: false, error: "invalid_payload" });

    expect(parseSettingsBackupJson(JSON.stringify({ ...valid, schema: "wrong-schema" }))).toEqual({
      ok: false,
      error: "unsupported_schema",
    });

    expect(parseSettingsBackupJson(JSON.stringify({ ...valid, version: 3 }))).toEqual({
      ok: false,
      error: "unsupported_version",
    });
    expect(parseSettingsBackupJson(JSON.stringify({ ...valid, version: "1" }))).toEqual({
      ok: false,
      error: "unsupported_version",
    });

    const { pins: _pins, ...missingPins } = valid;
    expect(parseSettingsBackupJson(JSON.stringify(missingPins))).toEqual({
      ok: false,
      error: "invalid_payload",
    });

    const { preferences: _prefs, ...missingPrefs } = valid;
    expect(parseSettingsBackupJson(JSON.stringify(missingPrefs))).toEqual({
      ok: false,
      error: "invalid_payload",
    });

    expect(
      parseSettingsBackupJson(
        JSON.stringify({
          ...valid,
          pins: { ...valid.pins, pinnedTaskIds: ["q-1", 42] },
        })
      )
    ).toEqual({ ok: false, error: "invalid_payload" });

    expect(
      parseSettingsBackupJson(
        JSON.stringify({
          ...valid,
          preferences: { ...valid.preferences, allocationPriority: "invalid" },
        })
      )
    ).toEqual({ ok: false, error: "invalid_payload" });

    expect(
      parseSettingsBackupJson(
        JSON.stringify({
          ...valid,
          preferences: { ...valid.preferences, includeRepeatablesInItems: "yes" },
        })
      )
    ).toEqual({ ok: false, error: "invalid_payload" });

    expect(
      parseSettingsBackupJson(
        JSON.stringify({
          ...valid,
          taskVisibility: { christmasMode: "invalid-mode" },
        })
      )
    ).toEqual({ ok: false, error: "invalid_payload" });
  });

  it("deduplicates, normalizes, and caps pin arrays at MAX_BACKUP_PINS_PER_LIST", () => {
    const manyTasks = Array.from({ length: 550 }, (_, idx) => `q-${idx}`);
    const manyHideout = Array.from({ length: 550 }, (_, idx) => `${idx}:1`);
    const manyCrafts = Array.from({ length: 550 }, (_, idx) => `craft-${idx}`);

    const rawJson = JSON.stringify({
      schema: BACKUP_SCHEMA,
      version: BACKUP_VERSION,
      exportedAtUtc: "2026-12-10T12:00:00.000Z",
      profileId: " pmc-cap ",
      pins: {
        pinnedTaskIds: [" dup-q ", "DUP-Q", "", ...manyTasks],
        pinnedHideoutTargets: [" 10 : 02 ", "10:2", "bad", "4:0", ...manyHideout],
        pinnedCraftIds: [" dup-c ", "DUP-C", "  ", ...manyCrafts],
      },
      preferences: {
        allocationPriority: "tasks_first",
        includeRepeatablesInItems: true,
      },
    });

    const parsed = parseSettingsBackupJson(rawJson);
    expect(parsed.ok).toBe(true);
    if (!parsed.ok) return;

    expect(parsed.data.profileId).toBe("pmc-cap");
    expect(parsed.data.pins.pinnedTaskIds).toHaveLength(MAX_BACKUP_PINS_PER_LIST);
    expect(parsed.data.pins.pinnedTaskIds[0]).toBe("dup-q");
    expect(parsed.data.pins.pinnedHideoutTargets).toHaveLength(MAX_BACKUP_PINS_PER_LIST);
    expect(parsed.data.pins.pinnedHideoutTargets[0]).toBe("10:2");
    expect(parsed.data.pins.pinnedCraftIds).toHaveLength(MAX_BACKUP_PINS_PER_LIST);
    expect(parsed.data.pins.pinnedCraftIds[0]).toBe("dup-c");
  });
});

describe("Operational Daily/Weekly Triage (repeatableTriage)", () => {
  const nowUnix = 1_700_000_000;

  function makeRepeatable(
    partial: Partial<RepeatableTaskDto> & Pick<RepeatableTaskDto, "taskId" | "title">
  ): RepeatableTaskDto {
    return {
      category: "Daily",
      traderId: PRAPOR_ID,
      traderName: "Prapor",
      status: TaskStatus.Started,
      endTimeUnix: nowUnix + 10000,
      xpReward: 5000,
      rewards: [],
      objectives: [],
      ...partial,
    };
  }

  it("marks isInstantTurnIn=true only when 100% of FIR item objectives are satisfied by inventoryStacks", () => {
    const index = makeIndex([]);
    const statusMaps = buildLiveStatusMaps([]);

    const rqReady = makeRepeatable({
      taskId: "rq-ready",
      title: "Ready Hand-In",
      objectives: [
        {
          objectiveId: "o1",
          conditionId: "c1",
          conditionType: "HandoverItem",
          text: "Hand over 2 Salewa (FIR)",
          map: null,
          requiredCount: 2,
          currentCount: 0,
          state: ObjectiveProgressState.InProgress,
          requiredItems: [
            {
              targetItemTpls: [SALEWA_TPL],
              targetItemLabels: ["Salewa"],
              quantity: 2,
              foundInRaid: true,
              targetMatch: "AnyOf",
            },
          ],
        },
        {
          objectiveId: "o2",
          conditionId: "c2",
          conditionType: "Elimination",
          text: "Already finished kills",
          map: null,
          requiredCount: 5,
          currentCount: 5,
          state: ObjectiveProgressState.Complete,
          requiredItems: [],
        },
      ],
    });

    const rqMissingFir = makeRepeatable({
      taskId: "rq-nonfir",
      title: "Missing FIR",
      objectives: [
        {
          objectiveId: "o-nonfir",
          conditionId: "c-nonfir",
          conditionType: "HandoverItem",
          text: "Hand over 1 Gas analyzer (FIR)",
          map: null,
          requiredCount: 1,
          currentCount: 0,
          state: ObjectiveProgressState.InProgress,
          requiredItems: [
            {
              targetItemTpls: [GASAN_TPL],
              targetItemLabels: ["Gas analyzer"],
              quantity: 1,
              foundInRaid: true,
              targetMatch: "AnyOf",
            },
          ],
        },
      ],
    });

    const rqMissingQty = makeRepeatable({
      taskId: "rq-qty",
      title: "Missing Quantity",
      objectives: [
        {
          objectiveId: "o-qty",
          conditionId: "c-qty",
          conditionType: "HandoverItem",
          text: "Hand over 4 Bolts (FIR)",
          map: null,
          requiredCount: 4,
          currentCount: 1,
          state: ObjectiveProgressState.InProgress,
          requiredItems: [
            {
              targetItemTpls: [BOLTS_TPL],
              targetItemLabels: ["Bolts"],
              quantity: 4,
              foundInRaid: true,
              targetMatch: "AnyOf",
            },
          ],
        },
      ],
    });

    const rqMissingDurability = makeRepeatable({
      taskId: "rq-dur",
      title: "Low Durability Armor",
      objectives: [
        {
          objectiveId: "o-dur",
          conditionId: "c-dur",
          conditionType: "HandoverItem",
          text: "Hand over Armor >= 80%",
          map: null,
          requiredCount: 1,
          currentCount: 0,
          state: ObjectiveProgressState.InProgress,
          requiredItems: [
            {
              targetItemTpls: [ARMOR_TPL],
              targetItemLabels: ["Body Armor"],
              quantity: 1,
              foundInRaid: true,
              targetMatch: "AnyOf",
              minDurability: 80,
            },
          ],
        },
      ],
    });

    const stacks: RequiredItemInventoryStackDto[] = [
      { templateId: SALEWA_TPL, count: 2, foundInRaid: true },
      { templateId: GASAN_TPL, count: 3, foundInRaid: false }, // non-FIR cannot satisfy FIR
      { templateId: BOLTS_TPL, count: 2, foundInRaid: true }, // need 3 remaining (4-1), only have 2
      { templateId: ARMOR_TPL, count: 1, foundInRaid: true, durabilityPercent: 60 }, // < 80%
    ];

    const triaged = evaluateRepeatableTasksTriage(
      [rqMissingFir, rqMissingQty, rqMissingDurability, rqReady],
      index,
      statusMaps,
      stacks,
      nowUnix
    );

    const byId = new Map(triaged.map((item) => [item.task.taskId, item]));
    expect(byId.get("rq-ready")?.isInstantTurnIn).toBe(true);
    expect(byId.get("rq-ready")?.readyObjectivesCount).toBe(2);
    expect(byId.get("rq-ready")?.totalObjectivesCount).toBe(2);

    expect(byId.get("rq-nonfir")?.isInstantTurnIn).toBe(false);
    expect(byId.get("rq-nonfir")?.readyObjectivesCount).toBe(0);

    expect(byId.get("rq-qty")?.isInstantTurnIn).toBe(false);
    expect(byId.get("rq-dur")?.isInstantTurnIn).toBe(false);

    // Increasing armor durability to 85% flips rq-dur to instant turn-in
    const repairedStacks: RequiredItemInventoryStackDto[] = [
      ...stacks.slice(0, 3),
      { templateId: ARMOR_TPL, count: 1, foundInRaid: true, durabilityPercent: 85 },
    ];
    const repairedTriage = evaluateRepeatableTasksTriage(
      [rqMissingDurability],
      index,
      statusMaps,
      repairedStacks,
      nowUnix
    );
    expect(repairedTriage[0]?.isInstantTurnIn).toBe(true);

    // Quest-local pool contention: two distinct objectives needing the same item fail simultaneous check
    const rqContended = makeRepeatable({
      taskId: "rq-contended",
      title: "Two Armor Objectives",
      objectives: [
        {
          objectiveId: "o-c1",
          conditionId: "c-c1",
          conditionType: "HandoverItem",
          text: "Hand over 1 Armor >= 80% (FIR)",
          map: null,
          requiredCount: 1,
          currentCount: 0,
          state: ObjectiveProgressState.InProgress,
          requiredItems: [
            {
              targetItemTpls: [ARMOR_TPL],
              targetItemLabels: ["Body Armor"],
              quantity: 1,
              foundInRaid: true,
              targetMatch: "AnyOf",
              minDurability: 80,
            },
          ],
        },
        {
          objectiveId: "o-c2",
          conditionId: "c-c2",
          conditionType: "HandoverItem",
          text: "Hand over 1 Armor (non-FIR)",
          map: null,
          requiredCount: 1,
          currentCount: 0,
          state: ObjectiveProgressState.InProgress,
          requiredItems: [
            {
              targetItemTpls: [ARMOR_TPL],
              targetItemLabels: ["Body Armor"],
              quantity: 1,
              foundInRaid: false,
              targetMatch: "AnyOf",
            },
          ],
        },
      ],
    });
    const singleArmorPool: RequiredItemInventoryStackDto[] = [
      { templateId: ARMOR_TPL, count: 1, foundInRaid: true, durabilityPercent: 90 },
    ];
    const contendedTriage = evaluateRepeatableTasksTriage(
      [rqContended],
      index,
      statusMaps,
      singleArmorPool,
      nowUnix
    );
    expect(contendedTriage[0]?.readyObjectivesCount).toBe(2);
    expect(contendedTriage[0]?.isInstantTurnIn).toBe(false);
  });

  it("computes synergyStoryTaskCount for concrete maps and AnyLocation against active story tasks", () => {
    const qCustoms1 = makeTask({
      taskId: "q-customs-1",
      title: "Customs Task 1",
      traderId: PRAPOR_ID,
      objectives: [
        {
          objectiveId: "oc1",
          conditionId: "cc1",
          rootConditionId: "cc1",
          taskId: "q-customs-1",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "Kill",
          targetTaskId: null,
          conditionText: "Eliminate scavs on Customs",
          requiredCount: 5,
          requiredItems: null,
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
      ],
    });
    const qCustoms2 = makeTask({
      taskId: "q-customs-2",
      title: "Customs Task 2",
      traderId: THERAPIST_ID,
      objectives: [
        {
          objectiveId: "oc2a",
          conditionId: "cc2a",
          rootConditionId: "cc2a",
          taskId: "q-customs-2",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "Explore",
          targetTaskId: null,
          conditionText: "Visit dorms",
          requiredCount: 1,
          requiredItems: null,
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
        {
          objectiveId: "oc2b",
          conditionId: "cc2b",
          rootConditionId: "cc2b",
          taskId: "q-customs-2",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "Extract",
          targetTaskId: null,
          conditionText: "Extract Customs",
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
    const qWoodsActive = makeTask({
      taskId: "q-woods-1",
      title: "Woods Task",
      traderId: PRAPOR_ID,
      objectives: [
        {
          objectiveId: "ow1",
          conditionId: "cw1",
          rootConditionId: "cw1",
          taskId: "q-woods-1",
          map: { id: "woods", name: "Woods", source: "LocationId" },
          taskType: "Explore",
          targetTaskId: null,
          conditionText: "Scout lumber mill",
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
    // Non-active tasks (AvailableForStart & Success) must NOT inflate synergy counts
    const qCustomsAvailable = makeTask({
      taskId: "q-customs-avail",
      title: "Not Accepted Yet",
      traderId: PRAPOR_ID,
      objectives: [
        {
          objectiveId: "oca",
          conditionId: "cca",
          rootConditionId: "cca",
          taskId: "q-customs-avail",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "Explore",
          targetTaskId: null,
          conditionText: "Visit big red",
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

    const index = makeIndex([qCustoms1, qCustoms2, qWoodsActive, qCustomsAvailable]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-customs-1",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-customs-2",
        status: TaskStatus.AvailableForFinish,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-woods-1",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-customs-avail",
        status: TaskStatus.AvailableForStart,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const rqCustoms = makeRepeatable({
      taskId: "rq-customs",
      title: "Customs Daily",
      objectives: [
        {
          objectiveId: "rqc-1",
          conditionId: "rc1",
          conditionType: "Elimination",
          text: "Eliminate 5 scavs on Customs",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          requiredCount: 5,
          currentCount: 0,
          state: ObjectiveProgressState.InProgress,
        },
      ],
    });

    const rqAnyLocation = makeRepeatable({
      taskId: "rq-any",
      title: "Any Location Weekly",
      category: "Weekly",
      objectives: [
        {
          objectiveId: "rqa-1",
          conditionId: "ra1",
          conditionType: "Elimination",
          text: "Eliminate 20 PMCs anywhere",
          map: { id: "any_location", name: "Any Location", source: "RuleBased" },
          requiredCount: 20,
          currentCount: 0,
          state: ObjectiveProgressState.InProgress,
        },
      ],
    });

    const triaged = evaluateRepeatableTasksTriage(
      [rqCustoms, rqAnyLocation],
      index,
      statusMaps,
      [],
      nowUnix
    );
    const byId = new Map(triaged.map((item) => [item.task.taskId, item]));

    const customsRes = byId.get("rq-customs")!;
    expect(customsRes.synergyStoryTaskCount).toBe(2);
    expect(customsRes.synergyMapIds).toEqual(["bigmap"]);
    expect(customsRes.synergyMapNames).toEqual(["Customs"]);
    expect(customsRes.primaryMapId).toBe("bigmap");

    const anyRes = byId.get("rq-any")!;
    expect(anyRes.synergyStoryTaskCount).toBe(3); // 2 Customs + 1 Woods active story tasks
    expect(anyRes.synergyMapIds).toEqual(["bigmap", "woods"]); // Customs (2) sorted before Woods (1)
    expect(anyRes.primaryMapId).toBe("bigmap");
  });

  it("flags isExpiringSoon within 7200s threshold and sorts isInstantTurnIn first", () => {
    const index = makeIndex([]);
    const statusMaps = buildLiveStatusMaps([]);

    const rqBoundarySoon = makeRepeatable({
      taskId: "rq-soon-boundary",
      title: "B Expiring at 7200s",
      endTimeUnix: nowUnix + EXPIRING_SOON_THRESHOLD_SECONDS,
      objectives: [
        {
          objectiveId: "o-soon",
          conditionId: "c-soon",
          conditionType: "Elimination",
          text: "Kill 3 scavs",
          map: null,
          requiredCount: 3,
          currentCount: 0,
          state: ObjectiveProgressState.InProgress,
        },
      ],
    });

    const rqJustOutside = makeRepeatable({
      taskId: "rq-outside",
      title: "C Expiring at 7201s",
      endTimeUnix: nowUnix + EXPIRING_SOON_THRESHOLD_SECONDS + 1,
      objectives: [
        {
          objectiveId: "o-out",
          conditionId: "c-out",
          conditionType: "Elimination",
          text: "Kill 3 scavs",
          map: null,
          requiredCount: 3,
          currentCount: 0,
          state: ObjectiveProgressState.InProgress,
        },
      ],
    });

    const rqExpired = makeRepeatable({
      taskId: "rq-expired",
      title: "D Already Expired",
      endTimeUnix: nowUnix - 60,
      objectives: [
        {
          objectiveId: "o-exp",
          conditionId: "c-exp",
          conditionType: "Elimination",
          text: "Kill 1 scav",
          map: null,
          requiredCount: 1,
          currentCount: 0,
          state: ObjectiveProgressState.InProgress,
        },
      ],
    });

    const rqInstantLaterExpiry = makeRepeatable({
      taskId: "rq-instant-later",
      title: "A Instant Turn-In",
      status: TaskStatus.AvailableForStart,
      endTimeUnix: nowUnix + 50_000,
      objectives: [
        {
          objectiveId: "o-inst",
          conditionId: "c-inst",
          conditionType: "HandoverItem",
          text: "Hand over 1 Salewa",
          map: null,
          requiredCount: 1,
          currentCount: 0,
          state: ObjectiveProgressState.InProgress,
          requiredItems: [
            {
              targetItemTpls: [SALEWA_TPL],
              targetItemLabels: ["Salewa"],
              quantity: 1,
              foundInRaid: true,
              targetMatch: "AnyOf",
            },
          ],
        },
      ],
    });

    const rqCompleted = makeRepeatable({
      taskId: "rq-done",
      title: "Completed Repeatable",
      status: TaskStatus.Success,
      endTimeUnix: nowUnix + 1000,
      objectives: [],
    });

    const stacks: RequiredItemInventoryStackDto[] = [
      { templateId: SALEWA_TPL, count: 1, foundInRaid: true },
    ];

    const triaged = evaluateRepeatableTasksTriage(
      [rqJustOutside, rqExpired, rqBoundarySoon, rqInstantLaterExpiry, rqCompleted],
      index,
      statusMaps,
      stacks,
      nowUnix
    );

    expect(triaged.map((t) => t.task.taskId)).toEqual([
      "rq-instant-later",
      "rq-soon-boundary",
      "rq-outside",
      "rq-expired",
    ]);

    const byId = new Map(triaged.map((t) => [t.task.taskId, t]));
    expect(byId.get("rq-soon-boundary")?.isExpiringSoon).toBe(true);
    expect(byId.get("rq-soon-boundary")?.remainingSeconds).toBe(7200);

    expect(byId.get("rq-outside")?.isExpiringSoon).toBe(false);
    expect(byId.get("rq-outside")?.remainingSeconds).toBe(7201);

    expect(byId.get("rq-expired")?.isExpiringSoon).toBe(false);
    expect(byId.get("rq-expired")?.remainingSeconds).toBe(0);

    expect(byId.get("rq-instant-later")?.isInstantTurnIn).toBe(true);
    expect(byId.get("rq-instant-later")?.isExpiringSoon).toBe(false);
  });
});
