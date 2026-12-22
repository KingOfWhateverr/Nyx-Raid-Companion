import { describe, expect, it, vi } from "vitest";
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

  it("cleans up zeroed holders on negative recordClaim delta and ignores zero-delta claims", () => {
    const pools = [
      { tplLower: "tpl-a", remaining: 10 },
      { tplLower: "tpl-b", remaining: 10 },
    ];
    const job1 = { id: "j1", tpls: new Set(["tpl-a", "tpl-b"]) };
    const job2 = { id: "j2", tpls: new Set(["tpl-a"]) };

    const solver = new BipartiteFlowSolver<(typeof pools)[number], typeof job1>({
      pools,
      getEligibleTpls: (j) => j.tpls,
      canSatisfy: (pool, _idx, j) => j.tpls.has(pool.tplLower),
    });

    solver.consumeDirect(job1, 0, 10);
    expect(solver.getClaims(job1)?.get(0)).toBe(10);

    // Zero delta is a strict no-op
    solver.recordClaim(job1, 0, 0);
    expect(solver.getClaims(job1)?.get(0)).toBe(10);

    // Negative delta reducing claim to 0 removes pool 0 from job1's claims and holdersByPoolIdx
    solver.recordClaim(job1, 0, -10);
    expect(solver.getClaims(job1)?.has(0)).toBe(false);
    expect(solver.claimedByCommitment.get(job1)?.size).toBe(0);

    // With pool 0 remaining=0 and job1 removed as holder, augmenting job2 finds no holder to relocate
    expect(solver.augment(job2, 5)).toBe(0);
    expect(pools[1].remaining).toBe(10);
  });

  it("runs multi-iteration bottleneck augmenting paths with partial saturation and residual shortage while invoking onPoolConsumed", () => {
    // Pool 0 (A, rem=0) held by h1 (3 units) and h2 (4 units).
    // h1 can relocate to Pool 1 (B, rem=2) -> bottleneck = min(3, 2) = 2
    // h2 can relocate to Pool 2 (C, rem=3) -> bottleneck = min(4, 3) = 3
    // Newcomer needs 8 units of A -> total allocated across 2 BFS iterations = 2 + 3 = 5, residual shortage = 3!
    const pools = [
      { tplLower: "tpl-a", remaining: 7 },
      { tplLower: "tpl-b", remaining: 2 },
      { tplLower: "tpl-c", remaining: 3 },
    ];
    interface Job {
      id: string;
      tpls: Set<string>;
    }
    const h1: Job = { id: "h1", tpls: new Set(["tpl-a", "tpl-b"]) };
    const h2: Job = { id: "h2", tpls: new Set(["tpl-a", "tpl-c"]) };
    const newcomer: Job = { id: "newcomer", tpls: new Set(["tpl-a"]) };

    const consumedEvents: Array<[number, number]> = [];
    const onPoolConsumed = vi.fn((poolIdx: number, delta: number) => {
      consumedEvents.push([poolIdx, delta]);
    });

    const solver = new BipartiteFlowSolver<(typeof pools)[number], Job>({
      pools,
      getEligibleTpls: (j) => j.tpls,
      canSatisfy: (pool, _idx, j) => j.tpls.has(pool.tplLower),
      onPoolConsumed,
    });

    solver.consumeDirect(h1, 0, 3);
    solver.consumeDirect(h2, 0, 4);
    expect(pools[0].remaining).toBe(0);

    const allocated = solver.augment(newcomer, 8);
    expect(allocated).toBe(5);
    expect(pools[0].remaining).toBe(0);
    expect(pools[1].remaining).toBe(0);
    expect(pools[2].remaining).toBe(0);
    expect(solver.getClaims(newcomer)?.get(0)).toBe(5);
    expect(solver.getClaims(h1)?.get(0)).toBe(1);
    expect(solver.getClaims(h1)?.get(1)).toBe(2);
    expect(solver.getClaims(h2)?.get(0)).toBe(1);
    expect(solver.getClaims(h2)?.get(2)).toBe(3);

    expect(consumedEvents).toEqual([
      [0, 3],
      [0, 4],
      [1, 2],
      [2, 3],
    ]);
  });

  it("applies compareRootPools and compareRelocationPools for deterministic pool tie-breaking", () => {
    const pools = [
      { tplLower: "tpl-a", remaining: 1, tag: "fir" },
      { tplLower: "tpl-a", remaining: 1, tag: "non-fir" },
      { tplLower: "tpl-b", remaining: 1, tag: "fir" },
      { tplLower: "tpl-b", remaining: 1, tag: "non-fir" },
    ];
    interface Job {
      id: string;
      tpls: Set<string>;
    }
    const holder: Job = { id: "holder", tpls: new Set(["tpl-a", "tpl-b"]) };
    const strict: Job = { id: "strict", tpls: new Set(["tpl-a"]) };

    // Prefer non-FIR (higher index) first in both root and relocation comparators
    const solver = new BipartiteFlowSolver<(typeof pools)[number], Job>({
      pools,
      getEligibleTpls: (j) => j.tpls,
      canSatisfy: (pool, _idx, j) => j.tpls.has(pool.tplLower),
      compareRootPools: (_c, a, b) => b - a,
      compareRelocationPools: (_h, a, b) => b - a,
    });

    // Direct augment for holder picks pool 1 (non-fir tpl-a) or pool 3 (non-fir tpl-b) first -> pool 3!
    expect(solver.augment(holder, 1)).toBe(1);
    expect(solver.getClaims(holder)?.get(3)).toBe(1);

    // Exhaust both tpl-a pools on holder, then strict needs tpl-a -> holder relocates to pool 2 (only free tpl-b)
    solver.consumeDirect(holder, 0, 1);
    solver.consumeDirect(holder, 1, 1);
    expect(solver.augment(strict, 1)).toBe(1);
    // compareRootPools puts pool 1 ahead of pool 0, so strict takes pool 1
    expect(solver.getClaims(strict)?.get(1)).toBe(1);
    expect(solver.getClaims(holder)?.get(2)).toBe(1);
    expect(solver.getClaims(holder)?.get(0)).toBe(1);
  });
});
