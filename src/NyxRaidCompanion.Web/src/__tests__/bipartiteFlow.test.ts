import { describe, expect, it } from "vitest";
import { BipartiteFlowSolver } from "../domain/bipartiteFlow";
import { buildItemAllocations } from "../domain/itemAllocation";
import { buildLiveStatusMaps } from "../domain/taskIndex";
import type { RequiredItemInventoryStackDto } from "../types/api";
import { TaskStatus } from "../types/api";
import { makeHandoverObjective, makeTask, makeTestIndex } from "./helpers/fixtures";

describe("BipartiteFlowSolver & bulk AnyOf rebalancing", () => {
  it("pushes 250,000-unit multi-hop augmenting flow with exact pool and claim totals", () => {
    const pools = [
      { tplLower: "tpl-a", remaining: 250_000 },
      { tplLower: "tpl-b", remaining: 250_000 },
      { tplLower: "tpl-c", remaining: 250_000 },
    ];

    interface Job {
      id: string;
      tpls: Set<string>;
    }
    const job1: Job = { id: "job-ab", tpls: new Set(["tpl-a", "tpl-b"]) };
    const job2: Job = { id: "job-bc", tpls: new Set(["tpl-b", "tpl-c"]) };
    const job3: Job = { id: "job-a-only", tpls: new Set(["tpl-a"]) };

    const solver = new BipartiteFlowSolver<(typeof pools)[number], Job>({
      pools,
      getEligibleTpls: (job) => job.tpls,
      canSatisfy: (pool, _idx, job) => job.tpls.has(pool.tplLower),
    });

    solver.consumeDirect(job1, 0, 250_000);
    solver.consumeDirect(job2, 1, 250_000);

    // Augmenting path: job3 -> pool 0 (job1) -> pool 1 (job2) -> pool 2 (free 250,000)
    const allocated = solver.augment(job3, 250_000);

    expect(allocated).toBe(250_000);
    expect(pools[0].remaining).toBe(0);
    expect(pools[1].remaining).toBe(0);
    expect(pools[2].remaining).toBe(0);
    expect(solver.getClaims(job3)?.get(0)).toBe(250_000);
    expect(solver.getClaims(job1)?.get(1)).toBe(250_000);
    expect(solver.getClaims(job2)?.get(2)).toBe(250_000);
  });

  it("rebalances 250,000-unit overlapping AnyOf allocations in buildItemAllocations", () => {
    const TPL_A = "tpl_ammo_a";
    const TPL_B = "tpl_ammo_b";

    const activeAnyOf = makeTask({
      taskId: "t-anyof",
      title: "Active AnyOf Bulk",
      objectives: [
        makeHandoverObjective("t-anyof", 0, [TPL_A, TPL_B], ["Ammo A", "Ammo B"], 250_000, false),
      ],
    });
    const availableStrictA = makeTask({
      taskId: "t-strict-a",
      title: "Available Strict A Bulk",
      objectives: [makeHandoverObjective("t-strict-a", 0, [TPL_A], ["Ammo A"], 250_000, false)],
    });

    const { built } = makeTestIndex([activeAnyOf, availableStrictA]);
    const statusMaps = buildLiveStatusMaps([
      { taskId: "t-anyof", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      {
        taskId: "t-strict-a",
        status: TaskStatus.AvailableForStart,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const inventory: RequiredItemInventoryStackDto[] = [
      { templateId: TPL_A, count: 250_000, foundInRaid: false },
      { templateId: TPL_B, count: 250_000, foundInRaid: false },
    ];

    const alloc = buildItemAllocations(built, statusMaps, inventory, null);

    expect(alloc.groups).toHaveLength(2);
    for (const group of alloc.groups) {
      expect(group.allocatedTotal).toBe(250_000);
      expect(group.shortageTotal).toBe(0);
    }
  });
});
