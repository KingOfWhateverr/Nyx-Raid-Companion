import dagre from "@dagrejs/dagre";
import { describe, expect, it } from "vitest";
import type { RaidBoardMetaDto, TaskLinkDtoV2, TaskTreeIndexResponseDto } from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";

describe("NyxRaidCompanion.Web pipeline smoke test", () => {
  it("computes a valid DAG layout with @dagrejs/dagre", () => {
    const graph = new dagre.graphlib.Graph();
    graph.setGraph({ rankdir: "LR", nodesep: 20, ranksep: 40 });
    graph.setDefaultEdgeLabel(() => ({}));

    graph.setNode("debut", { label: "Debut", width: 160, height: 48 });
    graph.setNode("checking", { label: "Checking", width: 160, height: 48 });
    graph.setEdge("debut", "checking");

    dagre.layout(graph);

    const debut = graph.node("debut");
    const checking = graph.node("checking");

    expect(debut).toBeDefined();
    expect(checking).toBeDefined();
    expect(checking.x).toBeGreaterThan(debut.x);
  });

  it("validates core API type contracts and enum values", () => {
    const link: TaskLinkDtoV2 = {
      trigger: "Complete",
      sourceTaskId: "q1",
      targetTaskId: "q2",
      targetTraderId: null,
      targetStatuses: [TaskStatus.Success],
      availableAfterSeconds: 3600,
    };

    const meta: RaidBoardMetaDto = {
      modVersion: "1.0.0",
      indexVersion: "idx-1",
      indexState: {
        state: "Ready",
        startedUtc: null,
        completedUtc: null,
        lastError: null,
      },
      collectorTaskId: "5c51aac186f77432ea65c552",
      traders: [],
      maps: [],
      specialItemTpls: [],
    };

    const indexSample: Pick<TaskTreeIndexResponseDto, "apiVersion" | "stats"> = {
      apiVersion: "1.0.0",
      stats: {
        traderCount: 1,
        taskCount: 2,
        leafCount: 4,
        unresolvedLeafCount: 0,
      },
    };

    expect(link.availableAfterSeconds).toBe(3600);
    expect(meta.collectorTaskId).toBe("5c51aac186f77432ea65c552");
    expect(indexSample.stats.taskCount).toBe(2);
    expect(TaskStatus.Started).toBe(2);
    expect(ObjectiveProgressState.Complete).toBe(0);
  });
});
