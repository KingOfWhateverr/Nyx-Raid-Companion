import { describe, expect, it } from "vitest";
import {
  layoutFocusSubgraph,
  layoutMultiFocusSubgraph,
  layoutTraderTree,
} from "../domain/dagLayout";
import {
  buildLiveStatusMaps,
  buildTaskIndex,
  formatDurationSeconds,
  formatTriggerLabel,
} from "../domain/taskIndex";
import type { RaidBoardMetaDto, TaskBranchDto, TaskTreeIndexResponseDto } from "../types/api";
import { TaskStatus } from "../types/api";

function makeTask(
  partial: Partial<TaskBranchDto> & Pick<TaskBranchDto, "taskId" | "traderId">
): TaskBranchDto {
  return {
    taskName: partial.title ?? partial.taskId,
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

function makeFixture(): {
  meta: RaidBoardMetaDto;
  tree: TaskTreeIndexResponseDto;
} {
  const praporId = "54cb50c76803fa8b248b4571";
  const therapistId = "54cb57776803fa99248b456e";
  const mechanicId = "5a7c2eca46aef81a7ca2145d";
  const lightkeeperId = "638f541a29ffd1183d187f57";
  const fenceId = "579dc571d53a0658a154fbec";

  const qDebut = makeTask({
    taskId: "q-debut",
    title: "Debut",
    traderId: praporId,
    minLevel: 1,
    leadsTo: [
      {
        trigger: "OnComplete",
        sourceTaskId: "q-debut",
        targetTaskId: "q-checking",
        targetTraderId: praporId,
        targetStatuses: [4],
      },
      {
        trigger: "OnAccept",
        sourceTaskId: "q-debut",
        targetTaskId: "q-gunsmith-1",
        targetTraderId: mechanicId,
        targetStatuses: [2],
        availableAfterSeconds: 900,
      },
    ],
  });

  const qChecking = makeTask({
    taskId: "q-checking",
    title: "Checking",
    traderId: praporId,
    minLevel: 2,
    prerequisiteTaskIds: ["q-debut"],
    unlockedBy: [
      {
        trigger: "OnComplete",
        sourceTaskId: "q-debut",
        targetTaskId: "q-checking",
        targetTraderId: praporId,
        targetStatuses: [4],
      },
    ],
  });

  // Disconnected Prapor branch
  const qBpDepot = makeTask({
    taskId: "q-bp-depot",
    title: "BP Depot",
    traderId: praporId,
    minLevel: 5,
  });

  const qGunsmith1 = makeTask({
    taskId: "q-gunsmith-1",
    title: "Gunsmith - Part 1",
    traderId: mechanicId,
    minLevel: 2,
    prerequisiteTaskIds: ["q-debut"],
    unlockedBy: [
      {
        trigger: "OnAccept",
        sourceTaskId: "q-debut",
        targetTaskId: "q-gunsmith-1",
        targetTraderId: mechanicId,
        targetStatuses: [2],
        availableAfterSeconds: 900,
      },
    ],
    leadsTo: [
      {
        trigger: "OnComplete",
        sourceTaskId: "q-gunsmith-1",
        targetTaskId: "q-info-source",
        targetTraderId: lightkeeperId,
        targetStatuses: [4],
        availableAfterSeconds: 36000,
      },
    ],
  });

  const qShortage = makeTask({
    taskId: "q-shortage",
    title: "Shortage",
    traderId: therapistId,
    minLevel: 1,
  });

  const qInfoSource = makeTask({
    taskId: "q-info-source",
    title: "Information Source",
    traderId: lightkeeperId,
    minLevel: 20,
    prerequisiteTaskIds: ["q-gunsmith-1"],
    unlockedBy: [
      {
        trigger: "OnComplete",
        sourceTaskId: "q-gunsmith-1",
        targetTaskId: "q-info-source",
        targetTraderId: lightkeeperId,
        targetStatuses: [4],
        availableAfterSeconds: 36000,
      },
    ],
  });

  // Fan-in Hub: Collector has 3+ cross-trader prereqs
  const qCollector = makeTask({
    taskId: "collector-id",
    title: "Collector",
    traderId: fenceId,
    minLevel: 48,
    prerequisiteTaskIds: ["q-checking", "q-shortage", "q-gunsmith-1"],
    unlockedBy: [
      {
        trigger: "OnComplete",
        sourceTaskId: "q-checking",
        targetTaskId: "collector-id",
        targetTraderId: fenceId,
        targetStatuses: [4],
      },
      {
        trigger: "OnComplete",
        sourceTaskId: "q-shortage",
        targetTaskId: "collector-id",
        targetTraderId: fenceId,
        targetStatuses: [4],
      },
      {
        trigger: "OnComplete",
        sourceTaskId: "q-gunsmith-1",
        targetTaskId: "collector-id",
        targetTraderId: fenceId,
        targetStatuses: [4],
      },
    ],
  });

  const meta: RaidBoardMetaDto = {
    modVersion: "4.1.0",
    indexVersion: "v-test",
    indexState: {
      state: "Ready",
      startedUtc: null,
      completedUtc: null,
      lastError: null,
    },
    collectorTaskId: "collector-id",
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

  const tree: TaskTreeIndexResponseDto = {
    apiVersion: "1.0.0",
    indexVersion: "v-test",
    generatedAtUtc: "2026-01-01T00:00:00Z",
    buildDurationMs: 10,
    stats: {
      traderCount: 5,
      taskCount: 7,
      leafCount: 0,
      unresolvedLeafCount: 0,
    },
    traders: [
      { traderId: praporId, name: "Prapor", tasks: [qDebut, qChecking, qBpDepot] },
      { traderId: therapistId, name: "Therapist", tasks: [qShortage] },
      { traderId: mechanicId, name: "Mechanic", tasks: [qGunsmith1] },
      { traderId: lightkeeperId, name: "Lightkeeper", tasks: [qInfoSource] },
      { traderId: fenceId, name: "Fence", tasks: [qCollector] },
    ],
  };

  return { meta, tree };
}

describe("taskIndex & dagLayout", () => {
  it("formats unlock delays and triggers cleanly", () => {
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

  it("derives Kappa required tasks and Lightkeeper chain dynamically from meta", () => {
    const { meta, tree } = makeFixture();
    const index = buildTaskIndex(tree, meta);

    expect(index.kappaRequiredIds.has("collector-id")).toBe(true);
    expect(index.kappaRequiredIds.has("q-checking")).toBe(true);
    expect(index.kappaRequiredIds.has("q-debut")).toBe(true);
    expect(index.kappaRequiredIds.has("q-shortage")).toBe(true);
    expect(index.kappaRequiredIds.has("q-gunsmith-1")).toBe(true);
    // BP Depot and Info Source are NOT prerequisites of Collector
    expect(index.kappaRequiredIds.has("q-bp-depot")).toBe(false);
    expect(index.kappaRequiredIds.has("q-info-source")).toBe(false);

    expect(index.lightkeeperTraderId).toBe("638f541a29ffd1183d187f57");
    expect(index.lightkeeperUnlockTaskId).toBe("q-info-source");
    expect(index.lightkeeperChainIds.has("q-debut")).toBe(true);
    expect(index.lightkeeperChainIds.has("q-gunsmith-1")).toBe(true);
  });

  it("lays out Mode A per-trader LR graph with portal chips and 3+ hub summary", () => {
    const { meta, tree } = makeFixture();
    const index = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-checking",
        status: TaskStatus.Success,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-debut",
        status: TaskStatus.Success,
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
    const index = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-debut",
        status: TaskStatus.Success,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-gunsmith-1",
        status: TaskStatus.Started,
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
    expect(remainingLayout.edges[0].delayLabel).toBe("10h");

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
    const qA = makeTask({
      taskId: "q-a",
      traderId: praporId,
      prerequisiteTaskIds: ["q-b"],
      unlockedBy: [
        {
          trigger: "OnComplete",
          sourceTaskId: "q-b",
          targetTaskId: "q-a",
          targetTraderId: praporId,
          targetStatuses: [4],
        },
      ],
    });
    const qB = makeTask({
      taskId: "q-b",
      traderId: praporId,
      prerequisiteTaskIds: ["q-a"],
      unlockedBy: [
        {
          trigger: "OnComplete",
          sourceTaskId: "q-a",
          targetTaskId: "q-b",
          targetTraderId: praporId,
          targetStatuses: [4],
        },
      ],
    });

    const tree: TaskTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "cycle",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, taskCount: 2, leafCount: 0, unresolvedLeafCount: 0 },
      traders: [{ traderId: praporId, name: "Prapor", tasks: [qA, qB] }],
    };

    const index = buildTaskIndex(tree, null);
    const layout = layoutTraderTree(index, praporId, null);
    expect(layout.nodes).toHaveLength(2);
    expect(layout.edges).toHaveLength(2);
    expect(layout.edges.some((e) => e.isBackEdge)).toBe(true);
  });

  it("includes cross-trader prerequisites for multiple pinned tasks in layoutMultiFocusSubgraph", () => {
    const praporId = "Prapor";
    const therapistId = "Therapist";
    const tasks = [
      makeTask({ taskId: "Prapor prerequisite", traderId: praporId }),
      makeTask({ taskId: "Therapist prerequisite", traderId: therapistId }),
      makeTask({
        taskId: "Prapor pin",
        traderId: praporId,
        prerequisiteTaskIds: ["Therapist prerequisite"],
      }),
      makeTask({
        taskId: "Therapist pin",
        traderId: therapistId,
        prerequisiteTaskIds: ["Prapor prerequisite"],
      }),
      makeTask({ taskId: "Unrelated", traderId: praporId }),
    ];

    const index = buildTaskIndex(
      {
        apiVersion: "1.0.0",
        indexVersion: "multi-focus",
        generatedAtUtc: "2026-01-01T00:00:00Z",
        buildDurationMs: 1,
        stats: { traderCount: 2, taskCount: tasks.length, leafCount: 0, unresolvedLeafCount: 0 },
        traders: [praporId, therapistId].map((id) => ({
          traderId: id,
          name: id,
          tasks: tasks.filter((t) => t.traderId === id),
        })),
      },
      null
    );

    const pins = ["Prapor pin", "Therapist pin"];
    const layout = layoutMultiFocusSubgraph(index, pins, buildLiveStatusMaps([]));

    expect(layout.nodes.map((n) => n.taskId).sort()).toEqual([
      "Prapor pin",
      "Prapor prerequisite",
      "Therapist pin",
      "Therapist prerequisite",
    ]);
    expect(
      layout.nodes
        .filter((n) => n.isFocusTarget)
        .map((n) => n.taskId)
        .sort()
    ).toEqual(pins);
    expect(layout.edges.map((e) => [e.sourceTaskId, e.targetTaskId]).sort()).toEqual([
      ["Prapor prerequisite", "Therapist pin"],
      ["Therapist prerequisite", "Prapor pin"],
    ]);
  });

  it("organizes EFT 1.0 pool traders into Loyalty-Tier wave bands plus a Chains DAG band and supports tierFilter", () => {
    const therapistId = "54cb57776803fa99248b456e";
    const qStart = makeTask({
      taskId: "q-start",
      title: "First in Line",
      traderId: therapistId,
      questPool: {
        poolId: "pool-ll1",
        traderId: therapistId,
        loyaltyLevel: 1,
        waveThreshold: 0,
        poolTaskCount: 3,
      },
    });
    const qWave1 = makeTask({
      taskId: "q-wave1",
      title: "Shortage",
      traderId: therapistId,
      questPool: {
        poolId: "pool-ll1",
        traderId: therapistId,
        loyaltyLevel: 1,
        waveThreshold: 1,
        poolTaskCount: 3,
      },
    });
    const qWave2 = makeTask({
      taskId: "q-wave2",
      title: "Pharmacist",
      traderId: therapistId,
      questPool: {
        poolId: "pool-ll1",
        traderId: therapistId,
        loyaltyLevel: 1,
        waveThreshold: 2,
        poolTaskCount: 3,
      },
    });
    const qLl2 = makeTask({
      taskId: "q-ll2",
      title: "All Is Revealed",
      traderId: therapistId,
      questPool: {
        poolId: "pool-ll2",
        traderId: therapistId,
        loyaltyLevel: 2,
        waveThreshold: 0,
        poolTaskCount: 1,
      },
    });
    const qChain1 = makeTask({
      taskId: "q-hcp1",
      title: "Health Care Privacy - Part 1",
      traderId: therapistId,
      // Pool-gated notMember chain starter stays in Chains, not LL1 pool
      questPool: {
        poolId: "pool-ll1",
        traderId: therapistId,
        loyaltyLevel: 1,
        waveThreshold: 2,
        poolTaskCount: 3,
        isMember: false,
      },
      // Cross-band Pool -> Chains prereq should NOT cut a vertical edge through LL2
      prerequisiteTaskIds: ["q-start"],
    });
    const qChain2 = makeTask({
      taskId: "q-hcp2",
      title: "Health Care Privacy - Part 2",
      traderId: therapistId,
      prerequisiteTaskIds: ["q-hcp1"],
    });

    const tasks = [qStart, qWave1, qWave2, qLl2, qChain1, qChain2];
    const index = buildTaskIndex(
      {
        apiVersion: "1.1.0",
        indexVersion: "tiered-test",
        generatedAtUtc: "2026-01-01T00:00:00Z",
        buildDurationMs: 1,
        stats: { traderCount: 1, taskCount: tasks.length, leafCount: 0, unresolvedLeafCount: 0 },
        traders: [{ traderId: therapistId, name: "Therapist", tasks }],
      },
      null
    );
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-start", status: TaskStatus.Success, completedConditionIds: [], objectives: [] },
    ]);

    const allLayout = layoutTraderTree(index, therapistId, statusMaps, {
      poolVariables: { "pool-ll1": 1 },
    });
    expect(allLayout.availableTiers).toEqual(["all", "ll1", "ll2", "chains"]);
    expect(allLayout.sections?.map((s) => s.id)).toEqual(["tier-ll1", "tier-ll2", "tier-chains"]);
    expect(allLayout.sections?.[0].completedCount).toBe(1);
    expect(allLayout.sections?.[0].totalCount).toBe(3);

    // Wave columns flow left-to-right: Start < 1 done < 2 done
    const startNode = allLayout.nodeById.get("q-start")!;
    const wave1Node = allLayout.nodeById.get("q-wave1")!;
    const wave2Node = allLayout.nodeById.get("q-wave2")!;
    expect(wave1Node.x).toBeGreaterThan(startNode.x);
    expect(wave2Node.x).toBeGreaterThan(wave1Node.x);

    // Chains band keeps notMember starter + follow-up together and draws only intra-band edge
    const hcp1 = allLayout.nodeById.get("q-hcp1")!;
    const hcp2 = allLayout.nodeById.get("q-hcp2")!;
    expect(hcp2.x).toBeGreaterThan(hcp1.x);
    expect(allLayout.edges).toHaveLength(1);
    expect(allLayout.edges[0].sourceTaskId).toBe("q-hcp1");
    expect(allLayout.edges[0].targetTaskId).toBe("q-hcp2");

    // tierFilter isolates a single tier cleanly (notMember stays in chains, not ll1)
    const ll1Only = layoutTraderTree(index, therapistId, statusMaps, { tierFilter: "ll1" });
    expect(ll1Only.nodes.map((n) => n.taskId).sort()).toEqual(["q-start", "q-wave1", "q-wave2"]);
    expect(ll1Only.sections?.map((s) => s.id)).toEqual(["tier-ll1"]);
    const chainsOnly = layoutTraderTree(index, therapistId, statusMaps, { tierFilter: "chains" });
    expect(chainsOnly.nodes.map((n) => n.taskId).sort()).toEqual(["q-hcp1", "q-hcp2"]);
  });

  it("synthesizes Trader LL and Wave milestone nodes upstream of locked loyalty-tier tasks in Focus DAG", () => {
    const ragmanId = "5ac3b934156ae10c4430e83c";
    const balletLover = makeTask({
      taskId: "q-ballet-lover",
      title: "Ballet Lover",
      traderId: ragmanId,
      questPool: {
        poolId: "pool-rag-ll2",
        traderId: ragmanId,
        loyaltyLevel: 2,
        waveThreshold: 2,
        poolTaskCount: 10,
      },
    });
    const index = buildTaskIndex(
      {
        apiVersion: "1.1.0",
        indexVersion: "focus-milestone-test",
        generatedAtUtc: "2026-01-01T00:00:00Z",
        buildDurationMs: 1,
        stats: { traderCount: 1, taskCount: 1, leafCount: 0, unresolvedLeafCount: 0 },
        traders: [{ traderId: ragmanId, name: "Ragman", tasks: [balletLover] }],
      },
      {
        modVersion: "2.0.0",
        indexVersion: "focus-milestone-test",
        indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
        collectorTaskId: "collector",
        traders: [
          {
            traderId: ragmanId,
            name: "Ragman",
            slug: "ragman",
            order: 0,
            avatarUrl: null,
            loyaltyThresholds: [
              { loyaltyLevel: 1, minLevel: 1, minSalesSum: 0, minStanding: 0 },
              { loyaltyLevel: 2, minLevel: 12, minSalesSum: 0, minStanding: 0.5 },
            ],
          },
        ],
        maps: [],
        specialItemTpls: [],
      }
    );
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-ballet-lover",
        status: TaskStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const ll1Status = new Map([
      [
        ragmanId,
        {
          traderId: ragmanId,
          loyaltyLevel: 1,
          salesSum: 0,
          standing: 0.2,
          nextResupply: 0,
          unlocked: true,
          disabled: false,
        },
      ],
    ]);

    // At Ragman LL1 with 0/2 LL2 done: Ragman LL2 -> Ragman LL2 · Complete 2 -> Ballet Lover
    const lockedLayout = layoutMultiFocusSubgraph(index, ["q-ballet-lover"], statusMaps, {
      scope: "remaining",
      traderStatusById: ll1Status,
      poolVariables: { "pool-rag-ll2": 0 },
    });
    expect(lockedLayout.nodes).toHaveLength(3);
    const llNode = lockedLayout.nodeById.get(`milestone:ll:${ragmanId}:2`)!;
    const waveNode = lockedLayout.nodeById.get("milestone:wave:pool-rag-ll2:2")!;
    const taskNode = lockedLayout.nodeById.get("q-ballet-lover")!;
    expect(llNode.milestone).toMatchObject({
      kind: "trader_loyalty",
      loyaltyLevel: 2,
      requiredLevel: 12,
      requiredStanding: 0.5,
      isMet: false,
    });
    expect(waveNode.milestone).toMatchObject({
      kind: "pool_wave",
      loyaltyLevel: 2,
      requiredCount: 2,
      currentCount: 0,
      isMet: false,
    });
    expect(llNode.x).toBeLessThan(waveNode.x);
    expect(waveNode.x).toBeLessThan(taskNode.x);
    expect(lockedLayout.edges.map((e) => e.id).sort()).toEqual([
      `milestone:ll:${ragmanId}:2->milestone:wave:pool-rag-ll2:2`,
      "milestone:wave:pool-rag-ll2:2->q-ballet-lover",
    ]);

    // Once Ragman reaches LL2, remaining scope drops the satisfied LL2 node while keeping wave 1/2
    const ll2Status = new Map([
      [ragmanId, { ...ll1Status.get(ragmanId)!, loyaltyLevel: 2, standing: 0.55 }],
    ]);
    const remainingAtLl2 = layoutMultiFocusSubgraph(index, ["q-ballet-lover"], statusMaps, {
      scope: "remaining",
      traderStatusById: ll2Status,
      poolVariables: { "pool-rag-ll2": 1 },
    });
    expect(remainingAtLl2.nodes.map((n) => n.taskId).sort()).toEqual([
      "milestone:wave:pool-rag-ll2:2",
      "q-ballet-lover",
    ]);

    // All scope keeps both met LL2 and unmet wave milestone nodes
    const allAtLl2 = layoutMultiFocusSubgraph(index, ["q-ballet-lover"], statusMaps, {
      scope: "all",
      traderStatusById: ll2Status,
      poolVariables: { "pool-rag-ll2": 1 },
    });
    expect(allAtLl2.nodes).toHaveLength(3);
    expect(allAtLl2.nodeById.get(`milestone:ll:${ragmanId}:2`)?.milestone?.isMet).toBe(true);
  });
});
