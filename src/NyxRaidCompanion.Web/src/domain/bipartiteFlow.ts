/**
 * Capacity-Aware Edmonds-Karp Bottleneck Bipartite b-Matching Solver
 *
 * Why augmenting paths beat greedy assignment on overlapping `AnyOf` item categories:
 * Suppose Task A accepts `{Salewa, IFAK}` (needs 1) and Task B strictly requires `{Salewa}`
 * (needs 1), while the player owns 1x Salewa and 1x IFAK. A pure greedy pass that assigns
 * the Salewa to Task A leaves Task B falsely reporting a shortage even though both tasks can
 * be satisfied by reassigning Task A from Salewa to the free IFAK.
 *
 * Residual-graph augmenting path (pushed in bulk by bottleneck capacity `delta`):
 *
 *   [Task B (needs d)] ──eligible──▶ (Pool: Salewa, rem=0)
 *                                          │
 *                                 claimed (c > 0) by Task A
 *                                          ▼
 *                                      [Task A] ──relocate──▶ (Pool: IFAK, rem=r > 0)
 *
 *   delta = min(d, c, r)
 *   Result: Task A shifts `delta` from Salewa -> IFAK, Task B claims `delta` on Salewa,
 *   and IFAK.remaining decreases by `delta` — all in ONE shortest-path BFS instead of
 *   pushing 1 unit per BFS (crucial for large currency or ammo quantities like 250,000 RUB).
 */

export interface FlowPoolNode {
  tplLower: string;
  remaining: number;
}

export interface BipartiteFlowOptions<TPool extends FlowPoolNode, TCommitment> {
  /** Mutable array of stash stack entries; `remaining` is decremented in place as units match. */
  pools: readonly TPool[];
  /** Returns deduplicated lowercase template IDs eligible for a commitment. */
  getEligibleTpls: (commitment: TCommitment) => Iterable<string>;
  /** Exact eligibility check (FIR, qualifiers, dogtag level, durability, etc.). */
  canSatisfy: (pool: TPool, poolIdx: number, commitment: TCommitment) => boolean;
  /**
   * Optional comparator for root pools searched by `augment`.
   * Defaults to ascending pool index order (`poolIdxA - poolIdxB`).
   */
  compareRootPools?: (commitment: TCommitment, poolIdxA: number, poolIdxB: number) => number;
  /**
   * Optional comparator for candidate replacement pools when relocating an existing holder.
   * Defaults to ascending pool index order (`poolIdxA - poolIdxB`).
   */
  compareRelocationPools?: (holder: TCommitment, poolIdxA: number, poolIdxB: number) => number;
  /** Optional hook invoked whenever `pools[poolIdx].remaining` decreases by `delta` (> 0). */
  onPoolConsumed?: (poolIdx: number, delta: number) => void;
}

interface AugmentParent<TCommitment> {
  prevPoolIdx: number;
  holder: TCommitment;
}

export class BipartiteFlowSolver<TPool extends FlowPoolNode, TCommitment> {
  readonly poolIndicesByTpl: ReadonlyMap<string, readonly number[]>;

  private readonly pools: readonly TPool[];
  private readonly getEligibleTpls: (commitment: TCommitment) => Iterable<string>;
  private readonly canSatisfy: (pool: TPool, poolIdx: number, commitment: TCommitment) => boolean;
  private readonly compareRootPools?: (
    commitment: TCommitment,
    poolIdxA: number,
    poolIdxB: number
  ) => number;
  private readonly compareRelocationPools?: (
    holder: TCommitment,
    poolIdxA: number,
    poolIdxB: number
  ) => number;
  private readonly onPoolConsumed?: (poolIdx: number, delta: number) => void;

  private readonly claimedMap = new Map<TCommitment, Map<number, number>>();
  private readonly holdersByPoolIdx = new Map<number, Set<TCommitment>>();

  constructor(options: BipartiteFlowOptions<TPool, TCommitment>) {
    this.pools = options.pools;
    this.getEligibleTpls = options.getEligibleTpls;
    this.canSatisfy = options.canSatisfy;
    this.compareRootPools = options.compareRootPools;
    this.compareRelocationPools = options.compareRelocationPools;
    this.onPoolConsumed = options.onPoolConsumed;

    const index = new Map<string, number[]>();
    for (let i = 0; i < this.pools.length; i++) {
      const tpl = this.pools[i].tplLower;
      const bucket = index.get(tpl);
      if (bucket) bucket.push(i);
      else index.set(tpl, [i]);
    }
    this.poolIndicesByTpl = index;
  }

  get claimedByCommitment(): ReadonlyMap<TCommitment, ReadonlyMap<number, number>> {
    return this.claimedMap;
  }

  getClaims(commitment: TCommitment): ReadonlyMap<number, number> | undefined {
    return this.claimedMap.get(commitment);
  }

  /**
   * Collects eligible pool indices for `commitment` using the TPL adjacency index,
   * avoiding any linear scan over unrelated stash stacks.
   */
  getEligiblePoolIndices(
    commitment: TCommitment,
    options?: {
      onlyRemaining?: boolean;
      excludeVisited?: ReadonlySet<number>;
      comparator?: (poolIdxA: number, poolIdxB: number) => number;
    }
  ): number[] {
    const onlyRemaining = options?.onlyRemaining === true;
    const excludeVisited = options?.excludeVisited;
    const out: number[] = [];
    let tplCount = 0;

    for (const tpl of this.getEligibleTpls(commitment)) {
      tplCount++;
      const bucket = this.poolIndicesByTpl.get(tpl);
      if (!bucket) continue;
      for (let i = 0; i < bucket.length; i++) {
        const poolIdx = bucket[i];
        if (excludeVisited?.has(poolIdx)) continue;
        const pool = this.pools[poolIdx];
        if (onlyRemaining && pool.remaining <= 0) continue;
        if (this.canSatisfy(pool, poolIdx, commitment)) {
          out.push(poolIdx);
        }
      }
    }

    if (out.length > 1) {
      if (options?.comparator) {
        out.sort(options.comparator);
      } else if (tplCount > 1) {
        // Single-TPL buckets are already in ascending pool index order; multi-TPL merges need sorting.
        out.sort((a, b) => a - b);
      }
    }
    return out;
  }

  recordClaim(commitment: TCommitment, poolIdx: number, delta: number): void {
    if (delta === 0) return;
    let map = this.claimedMap.get(commitment);
    if (!map) {
      map = new Map<number, number>();
      this.claimedMap.set(commitment, map);
    }
    const next = (map.get(poolIdx) ?? 0) + delta;
    if (next <= 0) {
      map.delete(poolIdx);
      this.holdersByPoolIdx.get(poolIdx)?.delete(commitment);
    } else {
      map.set(poolIdx, next);
      let holders = this.holdersByPoolIdx.get(poolIdx);
      if (!holders) {
        holders = new Set<TCommitment>();
        this.holdersByPoolIdx.set(poolIdx, holders);
      }
      holders.add(commitment);
    }
  }

  consumeDirect(commitment: TCommitment, poolIdx: number, delta: number): void {
    if (delta <= 0) return;
    this.pools[poolIdx].remaining -= delta;
    this.onPoolConsumed?.(poolIdx, delta);
    this.recordClaim(commitment, poolIdx, delta);
  }

  /**
   * Attempts to allocate up to `maxUnits` for `commitment` by draining any free eligible
   * root pools and then running Edmonds-Karp bottleneck augmenting-path BFS until either
   * `maxUnits` are satisfied or no augmenting path remains.
   */
  augment(commitment: TCommitment, maxUnits: number): number {
    if (maxUnits <= 0) return 0;

    const rootComparator = this.compareRootPools
      ? (a: number, b: number) => this.compareRootPools?.(commitment, a, b) ?? a - b
      : undefined;
    const roots = this.getEligiblePoolIndices(commitment, { comparator: rootComparator });
    if (roots.length === 0) {
      return 0;
    }

    let remainingNeed = maxUnits;
    let totalAllocated = 0;

    // Drain any free root pools directly in deterministic root order before running BFS.
    for (let i = 0; i < roots.length; i++) {
      const rootIdx = roots[i];
      const pool = this.pools[rootIdx];
      if (pool.remaining > 0) {
        const delta = Math.min(remainingNeed, pool.remaining);
        this.consumeDirect(commitment, rootIdx, delta);
        remainingNeed -= delta;
        totalAllocated += delta;
        if (remainingNeed <= 0) {
          return totalAllocated;
        }
      }
    }

    while (remainingNeed > 0) {
      const visitedPool = new Set<number>();
      const visitedHolders = new Set<TCommitment>();
      visitedHolders.add(commitment);
      const parentByPoolIdx = new Map<number, AugmentParent<TCommitment>>();
      const queue: number[] = [];

      for (let i = 0; i < roots.length; i++) {
        const rootIdx = roots[i];
        visitedPool.add(rootIdx);
        queue.push(rootIdx);
      }

      let head = 0;
      let freeLeafIdx: number | null = null;

      while (head < queue.length && freeLeafIdx === null) {
        const currPoolIdx = queue[head++];
        const holders = this.holdersByPoolIdx.get(currPoolIdx);
        if (!holders || holders.size === 0) continue;

        for (const holder of holders) {
          if (visitedHolders.has(holder)) continue;
          const claimed = this.claimedMap.get(holder)?.get(currPoolIdx) ?? 0;
          if (claimed <= 0) continue;
          // Once a holder is expanded, every eligible pool it can move to is marked visited,
          // so expanding the same holder again from another pool cannot reach any new pool.
          visitedHolders.add(holder);

          const relocComparator = this.compareRelocationPools
            ? (a: number, b: number) => this.compareRelocationPools?.(holder, a, b) ?? a - b
            : undefined;
          const nextPoolIndices = this.getEligiblePoolIndices(holder, {
            excludeVisited: visitedPool,
            comparator: relocComparator,
          });

          for (let j = 0; j < nextPoolIndices.length; j++) {
            const nextPoolIdx = nextPoolIndices[j];
            visitedPool.add(nextPoolIdx);
            parentByPoolIdx.set(nextPoolIdx, { prevPoolIdx: currPoolIdx, holder });
            if (this.pools[nextPoolIdx].remaining > 0) {
              freeLeafIdx = nextPoolIdx;
              break;
            }
            queue.push(nextPoolIdx);
          }

          if (freeLeafIdx !== null) {
            break;
          }
        }
      }

      if (freeLeafIdx === null) {
        break;
      }

      // Compute exact bottleneck capacity along the augmenting path and push all `delta` units at once.
      let delta = Math.min(remainingNeed, this.pools[freeLeafIdx].remaining);
      let scanIdx = freeLeafIdx;
      while (parentByPoolIdx.has(scanIdx)) {
        const step = parentByPoolIdx.get(scanIdx);
        if (!step) break;
        const edgeClaimed = this.claimedMap.get(step.holder)?.get(step.prevPoolIdx) ?? 0;
        if (edgeClaimed < delta) {
          delta = edgeClaimed;
        }
        scanIdx = step.prevPoolIdx;
      }

      if (delta <= 0) {
        break;
      }

      this.pools[freeLeafIdx].remaining -= delta;
      this.onPoolConsumed?.(freeLeafIdx, delta);

      let cursorIdx = freeLeafIdx;
      while (parentByPoolIdx.has(cursorIdx)) {
        const step = parentByPoolIdx.get(cursorIdx);
        if (!step) break;
        this.recordClaim(step.holder, step.prevPoolIdx, -delta);
        this.recordClaim(step.holder, cursorIdx, delta);
        cursorIdx = step.prevPoolIdx;
      }
      this.recordClaim(commitment, cursorIdx, delta);

      remainingNeed -= delta;
      totalAllocated += delta;
    }

    return totalAllocated;
  }
}
