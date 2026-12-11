import { describe, expect, it } from "vitest";
import { layoutFocusSubgraph, layoutTraderTree } from "../domain/dagLayout";
import {
  buildLiveStatusMaps,
  buildQuestIndex,
  formatDurationSeconds,
  formatTriggerLabel,
} from "../domain/questIndex";
import type { QuestBoardMetaDto, QuestBranchDto, QuestTreeIndexResponseDto } from "../types/api";
import { QuestStatus } from "../types/api";

function makeQuest(
  partial: Partial<QuestBranchDto> & Pick<QuestBranchDto, "questId" | "traderId">
): QuestBranchDto {
  return {
    questName: partial.title ?? partial.questId,
    title: partial.title ?? partial.questId,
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
    objectives: [],
    failConditions: [],
    failRules: [],
    ...partial,
  };
}

function makeFixture(): {
  meta: QuestBoardMetaDto;
  tree: QuestTreeIndexResponseDto;
} {
  const praporId = "54cb50c76803fa8b248b4571";
  const therapistId = "54cb57776803fa99248b456e";
  const mechanicId = "5a7c2eca46aef81a7ca2145d";
  const lightkeeperId = "638f541a29ffd1183d187f57";
  const fenceId = "579dc571d53a0658a154fbec";

  const qDebut = makeQuest({
    questId: "q-debut",
    title: "Debut",
    traderId: praporId,
    minLevel: 1,
    leadsTo: [
      {
        trigger: "OnComplete",
        sourceQuestId: "q-debut",
        targetQuestId: "q-checking",
        targetTraderId: praporId,
        targetStatuses: [4],
      },
      {
        trigger: "OnAccept",
        sourceQuestId: "q-debut",
        targetQuestId: "q-gunsmith-1",
        targetTraderId: mechanicId,
        targetStatuses: [2],
        availableAfterSeconds: 900,
      },
    ],
  });

  const qChecking = makeQuest({
    questId: "q-checking",
    title: "Checking",
    traderId: praporId,
    minLevel: 2,
    prerequisiteQuestIds: ["q-debut"],
    unlockedBy: [
      {
        trigger: "OnComplete",
        sourceQuestId: "q-debut",
        targetQuestId: "q-checking",
        targetTraderId: praporId,
        targetStatuses: [4],
      },
    ],
  });

  // Disconnected Prapor branch
  const qBpDepot = makeQuest({
    questId: "q-bp-depot",
    title: "BP Depot",
    traderId: praporId,
    minLevel: 5,
  });

  const qGunsmith1 = makeQuest({
    questId: "q-gunsmith-1",
    title: "Gunsmith - Part 1",
    traderId: mechanicId,
    minLevel: 2,
    prerequisiteQuestIds: ["q-debut"],
    unlockedBy: [
      {
        trigger: "OnAccept",
        sourceQuestId: "q-debut",
        targetQuestId: "q-gunsmith-1",
        targetTraderId: mechanicId,
        targetStatuses: [2],
        availableAfterSeconds: 900,
      },
    ],
    leadsTo: [
      {
        trigger: "OnComplete",
        sourceQuestId: "q-gunsmith-1",
        targetQuestId: "q-info-source",
        targetTraderId: lightkeeperId,
        targetStatuses: [4],
        availableAfterSeconds: 36000,
      },
    ],
  });

  const qShortage = makeQuest({
    questId: "q-shortage",
    title: "Shortage",
    traderId: therapistId,
    minLevel: 1,
  });

  const qInfoSource = makeQuest({
    questId: "q-info-source",
    title: "Information Source",
    traderId: lightkeeperId,
    minLevel: 20,
    prerequisiteQuestIds: ["q-gunsmith-1"],
    unlockedBy: [
      {
        trigger: "OnComplete",
        sourceQuestId: "q-gunsmith-1",
        targetQuestId: "q-info-source",
        targetTraderId: lightkeeperId,
        targetStatuses: [4],
        availableAfterSeconds: 36000,
      },
    ],
  });

  // Fan-in Hub: Collector has 3+ cross-trader prereqs
  const qCollector = makeQuest({
    questId: "collector-id",
    title: "Collector",
    traderId: fenceId,
    minLevel: 48,
    prerequisiteQuestIds: ["q-checking", "q-shortage", "q-gunsmith-1"],
    unlockedBy: [
      {
        trigger: "OnComplete",
        sourceQuestId: "q-checking",
        targetQuestId: "collector-id",
        targetTraderId: fenceId,
        targetStatuses: [4],
      },
      {
        trigger: "OnComplete",
        sourceQuestId: "q-shortage",
        targetQuestId: "collector-id",
        targetTraderId: fenceId,
        targetStatuses: [4],
      },
      {
        trigger: "OnComplete",
        sourceQuestId: "q-gunsmith-1",
        targetQuestId: "collector-id",
        targetTraderId: fenceId,
        targetStatuses: [4],
      },
    ],
  });

  const meta: QuestBoardMetaDto = {
    modVersion: "4.1.0",
    indexVersion: "v-test",
    indexState: {
      state: "Ready",
      startedUtc: null,
      completedUtc: null,
      lastError: null,
    },
    collectorQuestId: "collector-id",
    traders: [
      { traderId: praporId, name: "Prapor", slug: "prapor", order: 0, avatarUrl: null },
      { traderId: therapistId, name: "Therapist", slug: "therapist", order: 1, avatarUrl: null },
      { traderId: mechanicId, name: "Mechanic", slug: "mechanic", order: 4, avatarUrl: null },
      {
        traderId: lightkeeperId,
        name: "Lightkeeper",
        slug: "lightkeeper",
        order: 9,
        avatarUrl: null,
      },
      { traderId: fenceId, name: "Fence", slug: "fence", order: 10, avatarUrl: null },
    ],
    maps: [],
    specialItemTpls: [],
  };

  const tree: QuestTreeIndexResponseDto = {
    apiVersion: "1.0.0",
    indexVersion: "v-test",
    generatedAtUtc: "2026-01-01T00:00:00Z",
    buildDurationMs: 10,
    stats: {
      traderCount: 5,
      questCount: 7,
      leafCount: 0,
      unresolvedLeafCount: 0,
    },
    traders: [
      { traderId: praporId, name: "Prapor", quests: [qDebut, qChecking, qBpDepot] },
      { traderId: therapistId, name: "Therapist", quests: [qShortage] },
      { traderId: mechanicId, name: "Mechanic", quests: [qGunsmith1] },
      { traderId: lightkeeperId, name: "Lightkeeper", quests: [qInfoSource] },
      { traderId: fenceId, name: "Fence", quests: [qCollector] },
    ],
  };

  return { meta, tree };
}

describe("questIndex & dagLayout", () => {
  it("formats timegates and triggers cleanly", () => {
    expect(formatDurationSeconds(36000)).toBe("10h");
    expect(formatDurationSeconds(54000)).toBe("15h");
    expect(formatDurationSeconds(900)).toBe("15m");
    expect(formatDurationSeconds(5400)).toBe("1h 30m");
    expect(formatTriggerLabel("OnComplete")).toBe("On Complete");
    expect(formatTriggerLabel("OnAccept")).toBe("On Accept");
    expect(formatTriggerLabel("OnFail")).toBe("On Fail");
    expect(formatTriggerLabel("OnAcceptOrComplete")).toBe("On Accept / Complete");
    expect(formatTriggerLabel("OnCompleteOrFail")).toBe("On Complete / Fail");
  });

  it("derives Kappa required quests and Lightkeeper chain dynamically from meta", () => {
    const { meta, tree } = makeFixture();
    const index = buildQuestIndex(tree, meta);

    expect(index.kappaRequiredIds.has("collector-id")).toBe(true);
    expect(index.kappaRequiredIds.has("q-checking")).toBe(true);
    expect(index.kappaRequiredIds.has("q-debut")).toBe(true);
    expect(index.kappaRequiredIds.has("q-shortage")).toBe(true);
    expect(index.kappaRequiredIds.has("q-gunsmith-1")).toBe(true);
    // BP Depot and Info Source are NOT prerequisites of Collector
    expect(index.kappaRequiredIds.has("q-bp-depot")).toBe(false);
    expect(index.kappaRequiredIds.has("q-info-source")).toBe(false);

    expect(index.lightkeeperTraderId).toBe("638f541a29ffd1183d187f57");
    expect(index.lightkeeperUnlockQuestId).toBe("q-info-source");
    expect(index.lightkeeperChainIds.has("q-debut")).toBe(true);
    expect(index.lightkeeperChainIds.has("q-gunsmith-1")).toBe(true);
  });

  it("lays out Mode A per-trader LR graph with portal chips and 3+ hub summary", () => {
    const { meta, tree } = makeFixture();
    const index = buildQuestIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      {
        questId: "q-checking",
        status: QuestStatus.Success,
        completedConditionIds: [],
        objectives: [],
      },
      {
        questId: "q-debut",
        status: QuestStatus.Success,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    // Prapor tree: 3 nodes (Debut -> Checking, plus disconnected BP Depot)
    const praporLayout = layoutTraderTree(index, "54cb50c76803fa8b248b4571", statusMaps);
    expect(praporLayout.mode).toBe("trader");
    expect(praporLayout.nodes).toHaveLength(3);
    expect(praporLayout.edges).toHaveLength(1); // Only Debut -> Checking same-trader edge!

    const debutNode = praporLayout.nodeById.get("q-debut")!;
    const checkingNode = praporLayout.nodeById.get("q-checking")!;
    const bpNode = praporLayout.nodeById.get("q-bp-depot")!;

    expect(checkingNode.x).toBeGreaterThan(debutNode.x);
    expect(bpNode.y).not.toBe(debutNode.y);

    // Debut has 1 outgoing cross-trader unlock -> Mechanic: Gunsmith - Part 1
    expect(debutNode.outgoingCrossTraders.mode).toBe("chips");
    expect(debutNode.outgoingCrossTraders.chips).toHaveLength(1);
    expect(debutNode.outgoingCrossTraders.chips[0].traderName).toBe("Mechanic");

    // Fence tree: Collector has 3 cross-trader prereqs -> emits Hub summary!
    const fenceLayout = layoutTraderTree(index, "579dc571d53a0658a154fbec", statusMaps);
    const collectorNode = fenceLayout.nodeById.get("collector-id")!;
    expect(collectorNode.incomingCrossTraders.mode).toBe("hub");
    expect(collectorNode.incomingCrossTraders.hub?.totalCount).toBe(3);
    expect(collectorNode.incomingCrossTraders.hub?.completedCount).toBe(1);
    expect(collectorNode.incomingCrossTraders.hub?.action).toBe("focus");
  });

  it("lays out Mode B focus subgraph with remaining vs all scope and cap guard", () => {
    const { meta, tree } = makeFixture();
    const index = buildQuestIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      {
        questId: "q-debut",
        status: QuestStatus.Success,
        completedConditionIds: [],
        objectives: [],
      },
      {
        questId: "q-gunsmith-1",
        status: QuestStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    // Focus Information Source with scope = 'remaining' (drops completed Debut, keeps Gunsmith-1 + Information Source)
    const remainingLayout = layoutFocusSubgraph(index, "q-info-source", statusMaps, {
      scope: "remaining",
    });
    expect(remainingLayout.mode).toBe("focus");
    expect(remainingLayout.nodeById.has("q-info-source")).toBe(true);
    expect(remainingLayout.nodeById.has("q-gunsmith-1")).toBe(true);
    expect(remainingLayout.nodeById.has("q-debut")).toBe(false);
    expect(remainingLayout.nodeById.get("q-info-source")!.x).toBeGreaterThan(
      remainingLayout.nodeById.get("q-gunsmith-1")!.x
    );
    expect(remainingLayout.edges[0].timegateLabel).toBe("10h");

    // Scope = 'all' includes Debut -> Gunsmith-1 -> Information Source across 3 traders
    const allLayout = layoutFocusSubgraph(index, "q-info-source", statusMaps, {
      scope: "all",
    });
    expect(allLayout.nodes).toHaveLength(3);
    expect(allLayout.nodeById.has("q-debut")).toBe(true);

    // Cap guard
    const capped = layoutFocusSubgraph(index, "q-info-source", statusMaps, {
      scope: "all",
      maxAncestors: 2,
    });
    expect(capped.truncatedByCap).toBe(true);
    expect(capped.nodes).toHaveLength(2);
    expect(capped.notice).toBeTruthy();
  });

  it("handles cyclic prerequisite data safely without hanging", () => {
    const praporId = "54cb50c76803fa8b248b4571";
    const qA = makeQuest({
      questId: "q-a",
      traderId: praporId,
      prerequisiteQuestIds: ["q-b"],
      unlockedBy: [
        {
          trigger: "OnComplete",
          sourceQuestId: "q-b",
          targetQuestId: "q-a",
          targetTraderId: praporId,
          targetStatuses: [4],
        },
      ],
    });
    const qB = makeQuest({
      questId: "q-b",
      traderId: praporId,
      prerequisiteQuestIds: ["q-a"],
      unlockedBy: [
        {
          trigger: "OnComplete",
          sourceQuestId: "q-a",
          targetQuestId: "q-b",
          targetTraderId: praporId,
          targetStatuses: [4],
        },
      ],
    });

    const tree: QuestTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "cycle",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, questCount: 2, leafCount: 0, unresolvedLeafCount: 0 },
      traders: [{ traderId: praporId, name: "Prapor", quests: [qA, qB] }],
    };

    const index = buildQuestIndex(tree, null);
    const layout = layoutTraderTree(index, praporId, null);
    expect(layout.nodes).toHaveLength(2);
    expect(layout.edges).toHaveLength(2);
    expect(layout.edges.some((e) => e.isBackEdge)).toBe(true);
  });
});
