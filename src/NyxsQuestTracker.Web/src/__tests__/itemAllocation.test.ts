import { describe, expect, it } from "vitest";
import { buildItemAllocations, computeGunsmithReadiness } from "../domain/itemAllocation";
import { buildLiveStatusMaps, buildQuestIndex } from "../domain/questIndex";
import type {
  HideoutProgressResponseDto,
  QuestBoardMetaDto,
  QuestBranchDto,
  QuestTreeIndexResponseDto,
  RepeatableQuestDto,
  RequiredItemCategoryCountDto,
  RequiredItemInventoryStackDto,
} from "../types/api";
import { ObjectiveProgressState, QuestStatus } from "../types/api";

const THERAPIST_ID = "54cb57776803fa99248b456e";
const SALEWA_TPL = "544fb45d4bdc2dee738b4568";
const GASAN_TPL = "590a3efd86f77437d351a25b";
const ROUBLES_TPL = "5449016a4bdc2d6f028b456f";
const DOGTAG_TPL = "59f32bb586f774757e1e8442";

function makeItemQuest(
  questId: string,
  title: string,
  objectives: QuestBranchDto["objectives"]
): QuestBranchDto {
  return {
    questId,
    questName: title,
    title,
    traderId: THERAPIST_ID,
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
    objectives,
    failConditions: [],
    failRules: [],
  };
}

describe("itemAllocation engine", () => {
  it("deduplicates paired FindItem + HandoverItem per quest without double-counting", () => {
    const qPaired = makeItemQuest("q-shortage", "Shortage", [
      {
        objectiveId: "obj-find",
        conditionId: "c-find",
        rootConditionId: "c-find",
        questId: "q-shortage",
        map: null,
        questType: "FindItem",
        targetQuestId: null,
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
        questId: "q-shortage",
        map: null,
        questType: "HandoverItem",
        targetQuestId: null,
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

    const tree: QuestTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "items-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, questCount: 1, leafCount: 2, unresolvedLeafCount: 0 },
      traders: [{ traderId: THERAPIST_ID, name: "Therapist", quests: [qPaired] }],
    };

    const index = buildQuestIndex(tree, null);
    // 1 Salewa already handed over, 1 FIR Salewa currently in stash
    const statusMaps = buildLiveStatusMaps([
      {
        questId: "q-shortage",
        status: QuestStatus.Started,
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
    // Total quest need = max(3, 3) = 3; minus 1 handed over = 2 remaining (NOT 6!)
    expect(salewa.totalNeeded).toBe(2);
    expect(salewa.allocatedTotal).toBe(1);
    expect(salewa.shortageTotal).toBe(1);
  });

  it("allocates stash by priority Active -> Available -> Locked -> Hideout and preserves FIR stacks", () => {
    const qLockedNonFir = makeItemQuest("q-locked-nonfir", "Locked Non-FIR", [
      {
        objectiveId: "o1",
        conditionId: "c1",
        rootConditionId: "c1",
        questId: "q-locked-nonfir",
        map: null,
        questType: "HandoverItem",
        targetQuestId: null,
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

    const qActiveNonFir = makeItemQuest("q-active-nonfir", "Active Non-FIR", [
      {
        objectiveId: "o2",
        conditionId: "c2",
        rootConditionId: "c2",
        questId: "q-active-nonfir",
        map: null,
        questType: "HandoverItem",
        targetQuestId: null,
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

    const qActiveFir = makeItemQuest("q-active-fir", "Active FIR", [
      {
        objectiveId: "o3",
        conditionId: "c3",
        rootConditionId: "c3",
        questId: "q-active-fir",
        map: null,
        questType: "HandoverItem",
        targetQuestId: null,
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

    const qAvailFir = makeItemQuest("q-avail-fir", "Available FIR", [
      {
        objectiveId: "o4",
        conditionId: "c4",
        rootConditionId: "c4",
        questId: "q-avail-fir",
        map: null,
        questType: "HandoverItem",
        targetQuestId: null,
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

    const tree: QuestTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "prio-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, questCount: 4, leafCount: 4, unresolvedLeafCount: 0 },
      traders: [
        {
          traderId: THERAPIST_ID,
          name: "Therapist",
          quests: [qLockedNonFir, qActiveNonFir, qActiveFir, qAvailFir],
        },
      ],
    };

    const index = buildQuestIndex(tree, null);
    const statusMaps = buildLiveStatusMaps([
      {
        questId: "q-active-nonfir",
        status: QuestStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        questId: "q-active-fir",
        status: QuestStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        questId: "q-avail-fir",
        status: QuestStatus.AvailableForStart,
        completedConditionIds: [],
        objectives: [],
      },
      {
        questId: "q-locked-nonfir",
        status: QuestStatus.Locked,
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

    const cActiveFir = group.commitments.find((c) => c.questId === "q-active-fir")!;
    const cActiveNonFir = group.commitments.find((c) => c.questId === "q-active-nonfir")!;
    const cAvailFir = group.commitments.find((c) => c.questId === "q-avail-fir")!;
    const cLocked = group.commitments.find((c) => c.questId === "q-locked-nonfir")!;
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
    const qMoneyAndTags = makeItemQuest("q-tags", "Tags & Cash", [
      {
        objectiveId: "o-cash",
        conditionId: "c-cash",
        rootConditionId: "c-cash",
        questId: "q-tags",
        map: null,
        questType: "HandoverItem",
        targetQuestId: null,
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
        questId: "q-tags",
        map: null,
        questType: "HandoverItem",
        targetQuestId: null,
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

    const meta: QuestBoardMetaDto = {
      modVersion: "4.1.0",
      indexVersion: "tag-1",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorQuestId: "collector",
      traders: [
        { traderId: THERAPIST_ID, name: "Therapist", slug: "therapist", order: 1, avatarUrl: null },
      ],
      maps: [],
      specialItemTpls: [],
    };
    const tree: QuestTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "tag-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, questCount: 1, leafCount: 2, unresolvedLeafCount: 0 },
      traders: [{ traderId: THERAPIST_ID, name: "Therapist", quests: [qMoneyAndTags] }],
    };

    const index = buildQuestIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      { questId: "q-tags", status: QuestStatus.Started, completedConditionIds: [], objectives: [] },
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
    const qCrisis = makeItemQuest("q-private-clinic", "Private Clinic", [
      {
        objectiveId: "o-ledx",
        conditionId: "c-ledx",
        rootConditionId: "c-ledx",
        questId: "q-private-clinic",
        map: null,
        questType: "HandoverItem",
        targetQuestId: null,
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

    const tree: QuestTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "contend-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, questCount: 1, leafCount: 1, unresolvedLeafCount: 0 },
      traders: [{ traderId: THERAPIST_ID, name: "Therapist", quests: [qCrisis] }],
    };
    const index = buildQuestIndex(tree, null);
    const statusMaps = buildLiveStatusMaps([
      {
        questId: "q-private-clinic",
        status: QuestStatus.Started,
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
      priorityMode: "quests_first",
    });
    const qGroup = questsFirst.itemGroups[0];
    expect(qGroup.isContended).toBe(true);
    expect(qGroup.questNeeded).toBe(1);
    expect(qGroup.hideoutNeeded).toBe(1);
    expect(qGroup.shortageTotal).toBe(1);
    expect(qGroup.commitments.find((c) => c.source === "quest")!.allocatedFromStash).toBe(1);
    expect(qGroup.commitments.find((c) => c.source === "hideout")!.allocatedFromStash).toBe(0);

    const hideoutFirst = buildItemAllocations(index, statusMaps, stash, hideout, {
      priorityMode: "hideout_first",
    });
    const hGroup = hideoutFirst.itemGroups[0];
    expect(hGroup.isContended).toBe(true);
    expect(hGroup.commitments.find((c) => c.source === "hideout")!.allocatedFromStash).toBe(1);
    expect(hGroup.commitments.find((c) => c.source === "quest")!.allocatedFromStash).toBe(0);
  });

  it("supports includeRepeatables opt-out and pinnedOnly filtering", () => {
    const qPinned = makeItemQuest("q-pinned", "Pinned Quest", [
      {
        objectiveId: "o-pin",
        conditionId: "c-pin",
        rootConditionId: "c-pin",
        questId: "q-pinned",
        map: null,
        questType: "HandoverItem",
        targetQuestId: null,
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
    const qUnpinned = makeItemQuest("q-unpinned", "Unpinned Quest", [
      {
        objectiveId: "o-unpin",
        conditionId: "c-unpin",
        rootConditionId: "c-unpin",
        questId: "q-unpinned",
        map: null,
        questType: "HandoverItem",
        targetQuestId: null,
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

    const tree: QuestTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "opts-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, questCount: 2, leafCount: 2, unresolvedLeafCount: 0 },
      traders: [{ traderId: THERAPIST_ID, name: "Therapist", quests: [qPinned, qUnpinned] }],
    };
    const index = buildQuestIndex(tree, null);
    const statusMaps = buildLiveStatusMaps([
      {
        questId: "q-pinned",
        status: QuestStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        questId: "q-unpinned",
        status: QuestStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const repeatables: RepeatableQuestDto[] = [
      {
        questId: "rep-daily-items",
        category: "Daily",
        traderId: THERAPIST_ID,
        traderName: "Therapist",
        title: "Daily Meds",
        status: QuestStatus.Started,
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
      repeatableQuests: repeatables,
    });
    const salewaWithRep = withRep.itemGroups.find((g) => g.targetItemTpls.includes(SALEWA_TPL))!;
    expect(salewaWithRep.totalNeeded).toBe(3);
    expect(salewaWithRep.commitments.some((c) => c.isRepeatable)).toBe(true);

    // includeRepeatables: false excludes repeatable quest demand (total 2)
    const withoutRep = buildItemAllocations(index, statusMaps, stash, null, {
      includeRepeatables: false,
      repeatableQuests: repeatables,
    });
    const salewaWithoutRep = withoutRep.itemGroups.find((g) =>
      g.targetItemTpls.includes(SALEWA_TPL)
    )!;
    expect(salewaWithoutRep.totalNeeded).toBe(2);
    expect(salewaWithoutRep.commitments.some((c) => c.isRepeatable)).toBe(false);

    // pinnedOnly: true filters out q-unpinned and unpinned repeatables
    const pinnedOnly = buildItemAllocations(index, statusMaps, stash, null, {
      pinnedOnly: true,
      pinnedQuestIds: new Set(["q-pinned"]),
      includeRepeatables: true,
      repeatableQuests: repeatables,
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
          questId: "q-gs-1",
          map: null,
          questType: "WeaponAssembly",
          targetQuestId: null,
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

    const qSalewa = makeItemQuest("q-salewa", "Medical Prep", [
      {
        objectiveId: "o-sal",
        conditionId: "c-sal",
        rootConditionId: "c-sal",
        questId: "q-salewa",
        map: null,
        questType: "HandoverItem",
        targetQuestId: null,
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

    const tree: QuestTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "filters-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, questCount: 1, leafCount: 1, unresolvedLeafCount: 0 },
      traders: [{ traderId: THERAPIST_ID, name: "Therapist", quests: [qSalewa] }],
    };
    const index = buildQuestIndex(tree, null);
    const statusMaps = buildLiveStatusMaps([
      {
        questId: "q-salewa",
        status: QuestStatus.Started,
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

    // sourceFilter: "hideout" skips quests and populates hideoutAreaType/hideoutStageLevel
    const hideoutOnly = buildItemAllocations(index, statusMaps, stash, hideout, {
      sourceFilter: "hideout",
    });
    expect(hideoutOnly.groups.some((g) => g.hasQuestSource)).toBe(false);
    expect(hideoutOnly.groups).toHaveLength(2);
    const boltsCommit = hideoutOnly.groups.find((g) => g.targetItemTpls.includes(boltsTpl))!
      .commitments[0];
    expect(boltsCommit.hideoutAreaType).toBe(10);
    expect(boltsCommit.hideoutStageLevel).toBe(1);
    expect(boltsCommit.isNextHideoutStage).toBe(true);

    // sourceFilter: "quests" skips hideout commitments
    const questsOnly = buildItemAllocations(index, statusMaps, stash, hideout, {
      sourceFilter: "quests",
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

    // pinnedOnly: true filters quests by pinnedQuestIds AND hideout stages by pinnedHideoutTargets
    const pinnedMixed = buildItemAllocations(index, statusMaps, stash, hideout, {
      pinnedOnly: true,
      pinnedQuestIds: new Set(),
      pinnedHideoutTargets: new Set(["10:2"]),
    });
    expect(pinnedMixed.groups).toHaveLength(1);
    expect(pinnedMixed.groups[0].targetItemTpls).toEqual([wiresTpl]);
    expect(pinnedMixed.groups[0].commitments[0].hideoutStageLevel).toBe(2);

    // sourceFilter: "all" + nextHideoutStageOnly: true keeps quests + Lv.1 hideout stage only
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
      pinnedQuestIds: new Set(["q-salewa"]),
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
    expect(sharedSalewa.hasQuestSource).toBe(true);
    expect(sharedSalewa.hasHideoutSource).toBe(true);
    expect(sharedSalewa.questNeeded).toBe(2);
    expect(sharedSalewa.hideoutNeeded).toBe(1);
  });
});
