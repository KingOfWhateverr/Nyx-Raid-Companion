import { describe, expect, it } from "vitest";
import { buildLiveStatusMaps, buildQuestIndex } from "../domain/questIndex";
import { buildRaidPrepSummary } from "../domain/raidPrep";
import type {
  QuestBoardMetaDto,
  QuestBranchDto,
  QuestTreeIndexResponseDto,
  RequiredItemInventoryStackDto,
} from "../types/api";
import { ObjectiveProgressState, QuestStatus } from "../types/api";

function makeRaidPrepFixture() {
  const praporId = "54cb50c76803fa8b248b4571";
  const markerTpl = "5991b51486f77447b112d44f";
  const wifiTpl = "5b4391a586f7745321235ab2";

  const quests: QuestBranchDto[] = [
    {
      questId: "q-bp-depot",
      questName: "BP Depot",
      title: "BP Depot",
      traderId: praporId,
      minLevel: 5,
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
      objectives: [
        {
          objectiveId: "obj-bp-1",
          conditionId: "c1",
          rootConditionId: "c1",
          questId: "q-bp-depot",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          questType: "PlaceBeacon",
          targetQuestId: null,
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
          questId: "q-bp-depot",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          questType: "PlaceBeacon",
          targetQuestId: null,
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
      questId: "q-checking",
      questName: "Checking",
      title: "Checking",
      traderId: praporId,
      minLevel: 2,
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
      objectives: [
        {
          objectiveId: "obj-watch",
          conditionId: "c-watch",
          rootConditionId: "c-watch",
          questId: "q-checking",
          map: {
            id: null,
            name: null,
            source: "MultipleMaps",
            ids: ["bigmap", "factory4_night"],
            names: ["Customs", "Factory"],
          },
          questType: "FindItem",
          targetQuestId: null,
          conditionText: "Obtain the Bronze pocket watch (Requires Machinery key)",
          requiredCount: 1,
          requiredItems: [
            {
              targetItemTpls: ["590de7e986f7741b096e5f63"],
              targetItemLabels: ["Bronze pocket watch"],
              quantity: 1,
              foundInRaid: false,
              targetMatch: "AnyOf",
              isQuestItem: true,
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
          questId: "q-checking",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          questType: "Kill",
          targetQuestId: null,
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
      questId: "q-upcoming",
      questName: "Upcoming Plant",
      title: "Upcoming Plant",
      traderId: praporId,
      minLevel: 7,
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
      objectives: [
        {
          objectiveId: "obj-wifi",
          conditionId: "c-wifi",
          rootConditionId: "c-wifi",
          questId: "q-upcoming",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          questType: "LeaveItemAtLocation",
          targetQuestId: null,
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

  const meta: QuestBoardMetaDto = {
    modVersion: "4.1.0",
    indexVersion: "raidprep-1",
    indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
    collectorQuestId: "collector",
    traders: [{ traderId: praporId, name: "Prapor", slug: "prapor", order: 0, avatarUrl: null }],
    maps: [
      { mapId: "bigmap", name: "Customs", order: 101, bannerUrl: null, isSynthetic: false },
      { mapId: "factory4_day", name: "Factory", order: 102, bannerUrl: null, isSynthetic: false },
      { mapId: "any_location", name: "Any Location", order: 0, bannerUrl: null, isSynthetic: true },
    ],
    specialItemTpls: [markerTpl],
  };

  const tree: QuestTreeIndexResponseDto = {
    apiVersion: "2",
    indexVersion: "raidprep-1",
    generatedAtUtc: "2026-01-01T00:00:00Z",
    buildDurationMs: 1,
    stats: { traderCount: 1, questCount: 3, leafCount: 5, unresolvedLeafCount: 0 },
    traders: [{ traderId: praporId, name: "Prapor", quests }],
  };

  const index = buildQuestIndex(tree, meta);
  const statusMaps = buildLiveStatusMaps([
    {
      questId: "q-bp-depot",
      status: QuestStatus.Started,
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
      questId: "q-checking",
      status: QuestStatus.Started,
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
      questId: "q-upcoming",
      status: QuestStatus.AvailableForStart,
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
  it("groups active raid prep items, quest-item extracts, constraints, and action checklist", () => {
    const { index, statusMaps, stash } = makeRaidPrepFixture();

    const prep = buildRaidPrepSummary("bigmap", index, statusMaps, stash, {
      includeAvailable: false,
    });
    expect(prep).not.toBeNull();
    expect(prep!.questCount).toBe(2);

    // Bring into raid: only incomplete obj-bp-1 (2x MS2000 Marker), NOT completed obj-bp-done, NOT available q-upcoming
    expect(prep!.bringIntoRaid).toHaveLength(1);
    expect(prep!.bringIntoRaid[0].label).toBe("MS2000 Marker");
    expect(prep!.bringIntoRaid[0].totalNeeded).toBe(2);
    expect(prep!.bringIntoRaid[0].inStashCount).toBe(4);
    expect(prep!.bringIntoRaid[0].isSpecialItem).toBe(true);

    // Quest items to extract
    expect(prep!.questItemsToExtract).toHaveLength(1);
    expect(prep!.questItemsToExtract[0].label).toBe("Bronze pocket watch");

    // Special constraints (Special Item + Key mention)
    expect(prep!.specialConstraints.some((c) => c.kind === "Key")).toBe(true);
    expect(prep!.specialConstraints.some((c) => c.kind === "Special Item")).toBe(true);

    // Action checklist grouped by quest with live kill counts
    expect(prep!.actionChecklist).toHaveLength(2);
    const checkingGroup = prep!.actionChecklist.find((g) => g.questId === "q-checking")!;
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
    expect(factoryPrep!.questItemsToExtract).toHaveLength(1);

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
});
