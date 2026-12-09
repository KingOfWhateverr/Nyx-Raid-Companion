import { describe, expect, it } from "vitest";
import { buildItemAllocations } from "../domain/itemAllocation";
import { buildLiveStatusMaps, buildQuestIndex } from "../domain/questIndex";
import type {
  HideoutProgressResponseDto,
  QuestBoardMetaDto,
  QuestBranchDto,
  QuestTreeIndexResponseDto,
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
      apiVersion: "2",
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
      apiVersion: "2",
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
      apiVersion: "1",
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
      apiVersion: "2",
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
});
