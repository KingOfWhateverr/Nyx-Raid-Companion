import { t } from "../i18n";
import type {
  AchievementProgressResponseDto,
  RepeatableTaskDto,
  TaskBranchDto,
  TaskRewardDto,
  TaskStatusTraderInfoDto,
  TraderLoyaltyThresholdDto,
} from "../types/api";
import { TaskStatus } from "../types/api";
import {
  BTR_DRIVER_TRADER_ID,
  type BuiltTaskIndex,
  classifyEdgeTrigger,
  extractGunsmithTasks,
  extractMapIdsFromRef,
  flattenObjectives,
  getTaskDisplayTitle,
  getTaskStatus,
  isTaskActiveStatus,
  isTaskAvailableStatus,
  type LiveStatusMaps,
  normalizeMapBucketId,
} from "./taskIndex";

export interface TraderDerankWarning {
  traderId: string;
  traderName: string;
  currentStanding: number;
  standingDelta: number;
  projectedStanding: number;
  currentLoyaltyLevel: number;
  projectedLoyaltyLevel: number;
  requiredMinStanding: number;
  source: "reward" | "fail";
  recoveryTaskIds: string[];
}

export interface ChoiceForkStandingDelta {
  traderId: string;
  traderName: string;
  delta: number;
}

export interface ChoiceForkOption {
  taskId: string;
  title: string;
  traderId: string;
  traderName: string;
  traderColor: string;
  status: TaskStatus;
  rewards: TaskRewardDto[];
  standingDeltas: ChoiceForkStandingDelta[];
  unlocksTaskIds: string[];
  derankRisks: TraderDerankWarning[];
}

export interface ChoiceForkGroup {
  forkId: string;
  taskIds: string[];
  options: ChoiceForkOption[];
}

export interface XpMilestoneCrossing {
  id: string;
  kind: "flea_market" | "trader_loyalty";
  label: string;
  level: number;
  traderId?: string;
  traderName?: string;
  loyaltyLevel?: number;
  scope: "ready" | "active";
}

export interface XpMilestoneForecastInput {
  level: number;
  experience: number;
  pmcLevelCumulativeXp?: readonly number[] | null;
  taskIndex: BuiltTaskIndex;
  statusMaps: LiveStatusMaps | null | undefined;
  repeatableTasks?: readonly RepeatableTaskDto[] | null;
}

export interface XpMilestoneForecast {
  currentLevel: number;
  currentExperience: number;
  currentLevelXpStart: number;
  nextLevelXp: number;
  xpToNextLevel: number;
  currentLevelProgress01: number;
  readyXp: number;
  readyTaskCount: number;
  projectedReadyXp: number;
  projectedReadyLevel: number;
  inProgressXp: number;
  inProgressTaskCount: number;
  projectedActiveXp: number;
  projectedActiveLevel: number;
  milestones: XpMilestoneCrossing[];
}

export interface UnmetTraderRequirement {
  traderId: string;
  traderName: string;
  kind: "loyalty" | "standing";
  requiredValue: number;
  currentValue: number;
  compareMethod: string;
  taskIds: string[];
}

export interface TargetPathCostBreakdown {
  targetTaskIds: string[];
  remainingTaskIds: string[];
  remainingTaskCount: number;
  maxMinLevel: number;
  levelDelta: number;
  criticalPathTimeGateSeconds: number;
  unmetTraderRequirements: UnmetTraderRequirement[];
}

export type MilestonePresetId =
  | "kappa"
  | "lightkeeper"
  | "gunsmith"
  | "btr"
  | "labyrinth"
  | "pinned";

export interface MilestonePresetResolution {
  preset: MilestonePresetId;
  targetTaskIds: string[];
  chainTaskIds: Set<string>;
}

export interface UnlockSearchEntry {
  id: string;
  taskId: string;
  taskTitle: string;
  traderId: string;
  traderName: string;
  taskStatus: TaskStatus;
  rewardType: string;
  label: string;
  sourceItemTpl: string | null;
  stage: string | null;
  targetTraderId: string | null;
  kappaRequired: boolean;
  sourceKind?: "task" | "achievement";
  achievementId?: string;
  achievementRarity?: string;
}

const CURRENCY_TEMPLATE_IDS = new Set([
  "5449016a4bdc2d6f028b456f", // Roubles
  "5696686a4bdc2da3298b456a", // Dollars
  "569668774bdc2da2298b4568", // Euros
  "59faff1d86f7746c51718c9c", // Physical Bitcoin
  "5d235b4d86f7742e017bc88a", // GP coin
]);

const PRIMARY_UNLOCK_REWARD_TYPES = new Set([
  "assortmentunlock",
  "productionscheme",
  "traderserviceunlock",
  "serviceunlock",
  "customizationunlock",
  "customizationdirect",
  "customizationoffer",
  "customization",
  "traderunlock",
  "pockets",
  "skill",
  "achievement",
  "task",
  "taskunlock",
  "questunlock",
]);

const RECOVERY_TITLE_PATTERN =
  /\b(trust\s+regain|no\s+offen[cs]e|compensation|loyalty\s+buyout|make\s+amends|bribe|reputation)\b/i;

const FAILED_TASK_STATUSES = new Set<number>([
  TaskStatus.Fail,
  TaskStatus.FailRestartable,
  TaskStatus.MarkedAsFailed,
  TaskStatus.Expired,
]);

function roundStanding(value: number): number {
  return Math.round(value * 10000) / 10000;
}

function findRecoveryTaskIdsForTrader(
  traderId: string,
  excludeTaskId: string,
  taskIndex: BuiltTaskIndex
): string[] {
  const targetLower = traderId.toLowerCase();
  const matches: string[] = [];

  for (const candidate of taskIndex.allTasks) {
    if (candidate.taskId === excludeTaskId) continue;

    let restoresPositiveRep = false;
    let hasRestoreRewardType = false;

    for (const reward of candidate.rewards) {
      const rewardTrader = (reward.targetTraderId?.trim() || candidate.traderId).toLowerCase();
      if (rewardTrader !== targetLower) continue;

      const rType = reward.type.trim().toLowerCase();
      if (rType === "traderstandingrestore") {
        hasRestoreRewardType = true;
      }
      if (
        (rType === "traderstandingrestore" || rType === "traderstanding") &&
        typeof reward.standingDelta === "number" &&
        reward.standingDelta > 0
      ) {
        restoresPositiveRep = true;
      }
    }

    if (!restoresPositiveRep) continue;

    const hasStandingOrFailReq =
      (candidate.startRequirements ?? []).some((req) => {
        const kind = req.kind.trim().toLowerCase();
        if (kind === "traderstanding" || kind === "traderloyalty") return true;
        return (req.statuses ?? []).some((st) => FAILED_TASK_STATUSES.has(st));
      }) ||
      (candidate.unlockedBy ?? []).some((edge) => classifyEdgeTrigger(edge.trigger) === "fail") ||
      (candidate.failRules ?? []).some((rule) => {
        const cat = rule.category.trim().toLowerCase();
        return cat === "questconsequence" || cat === "taskconsequence";
      });

    const title = getTaskDisplayTitle(candidate);
    const hasRecoveryTitle =
      RECOVERY_TITLE_PATTERN.test(title) || RECOVERY_TITLE_PATTERN.test(candidate.taskName ?? "");

    if (hasRestoreRewardType || hasStandingOrFailReq || hasRecoveryTitle) {
      matches.push(candidate.taskId);
    }
  }

  return matches;
}

function resolveLoyaltyThresholdForLevel(
  thresholds: readonly TraderLoyaltyThresholdDto[],
  level: number
): TraderLoyaltyThresholdDto | undefined {
  return thresholds.find((t) => t.loyaltyLevel === level);
}

export function evaluateTraderDerankRisks(
  task: TaskBranchDto,
  taskIndex: BuiltTaskIndex,
  traderStatusById: ReadonlyMap<string, TaskStatusTraderInfoDto>,
  mode: "reward" | "fail" | "both" = "both"
): TraderDerankWarning[] {
  const buckets: Array<{ source: "reward" | "fail"; rewards: readonly TaskRewardDto[] }> = [];
  if (mode === "reward" || mode === "both") {
    buckets.push({ source: "reward", rewards: task.rewards ?? [] });
  }
  if (mode === "fail" || mode === "both") {
    buckets.push({ source: "fail", rewards: task.failRewards ?? [] });
  }

  const warnings: TraderDerankWarning[] = [];

  for (const bucket of buckets) {
    const deltaByTrader = new Map<string, number>();
    for (const reward of bucket.rewards) {
      if (
        typeof reward.standingDelta !== "number" ||
        !Number.isFinite(reward.standingDelta) ||
        reward.standingDelta >= 0
      ) {
        continue;
      }
      const targetTraderId = reward.targetTraderId?.trim() || task.traderId;
      if (!targetTraderId) continue;
      deltaByTrader.set(
        targetTraderId,
        (deltaByTrader.get(targetTraderId) ?? 0) + reward.standingDelta
      );
    }

    for (const [traderId, standingDelta] of deltaByTrader.entries()) {
      const traderInfo = traderStatusById.get(traderId);
      if (!traderInfo || traderInfo.loyaltyLevel <= 1) {
        continue;
      }

      const traderMeta = taskIndex.traderById.get(traderId);
      const thresholds = [...(traderMeta?.loyaltyThresholds ?? [])].sort(
        (a, b) => a.loyaltyLevel - b.loyaltyLevel
      );
      if (thresholds.length === 0) {
        continue;
      }

      const currentStanding = traderInfo.standing;
      const currentLoyaltyLevel = traderInfo.loyaltyLevel;
      const projectedStanding = roundStanding(currentStanding + standingDelta);

      let projectedLoyaltyLevel = 1;
      for (const threshold of thresholds) {
        if (threshold.loyaltyLevel > currentLoyaltyLevel) continue;
        if (threshold.loyaltyLevel <= 1) {
          projectedLoyaltyLevel = Math.max(projectedLoyaltyLevel, threshold.loyaltyLevel);
          continue;
        }
        if (projectedStanding >= threshold.minStanding - 1e-6) {
          projectedLoyaltyLevel = Math.max(projectedLoyaltyLevel, threshold.loyaltyLevel);
        }
      }

      if (projectedLoyaltyLevel < currentLoyaltyLevel) {
        const currentThreshold = resolveLoyaltyThresholdForLevel(thresholds, currentLoyaltyLevel);
        warnings.push({
          traderId,
          traderName: traderMeta?.name ?? traderId,
          currentStanding,
          standingDelta: roundStanding(standingDelta),
          projectedStanding,
          currentLoyaltyLevel,
          projectedLoyaltyLevel,
          requiredMinStanding: currentThreshold?.minStanding ?? 0,
          source: bucket.source,
          recoveryTaskIds: findRecoveryTaskIdsForTrader(traderId, task.taskId, taskIndex),
        });
      }
    }
  }

  return warnings;
}

export function collectTaskDerankRisks(
  task: TaskBranchDto,
  taskIndex: BuiltTaskIndex,
  traderStatusById: ReadonlyMap<string, TaskStatusTraderInfoDto>,
  choiceFork?: ChoiceForkGroup | null
): TraderDerankWarning[] {
  const direct = evaluateTraderDerankRisks(task, taskIndex, traderStatusById, "both");
  const forkOption = choiceFork?.options.find((opt) => opt.taskId === task.taskId);
  if (!forkOption || forkOption.derankRisks.length === 0) {
    return direct;
  }
  const merged = [...direct];
  const seen = new Set(direct.map((w) => `${w.source}:${w.traderId}`));
  for (const risk of forkOption.derankRisks) {
    const key = `${risk.source}:${risk.traderId}`;
    if (!seen.has(key)) {
      seen.add(key);
      merged.push(risk);
    }
  }
  return merged;
}

export function buildChoiceForkMap(
  taskIndex: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  traderStatusById: ReadonlyMap<string, TaskStatusTraderInfoDto>
): Map<string, ChoiceForkGroup> {
  const adjacency = new Map<string, Set<string>>();
  // triggeredByTaskId -> set of taskIds that fail when triggeredByTaskId completes
  const consequenceVictimsByTrigger = new Map<string, Set<string>>();

  const addUndirectedEdge = (a: string, b: string) => {
    if (!a || !b || a === b) return;
    let setA = adjacency.get(a);
    if (!setA) {
      setA = new Set();
      adjacency.set(a, setA);
    }
    setA.add(b);

    let setB = adjacency.get(b);
    if (!setB) {
      setB = new Set();
      adjacency.set(b, setB);
    }
    setB.add(a);
  };

  for (const task of taskIndex.allTasks) {
    for (const rule of task.failRules ?? []) {
      const cat = rule.category.trim().toLowerCase();
      if (cat !== "questconsequence" && cat !== "taskconsequence") continue;
      const targetId = rule.targetTaskId?.trim();
      if (!targetId || targetId === task.taskId || !taskIndex.taskById.has(targetId)) {
        continue;
      }
      addUndirectedEdge(task.taskId, targetId);

      let victims = consequenceVictimsByTrigger.get(targetId);
      if (!victims) {
        victims = new Set();
        consequenceVictimsByTrigger.set(targetId, victims);
      }
      victims.add(task.taskId);
    }
  }

  const visited = new Set<string>();
  const forkByTaskId = new Map<string, ChoiceForkGroup>();

  for (const startId of adjacency.keys()) {
    if (visited.has(startId)) continue;

    const component: string[] = [];
    const queue = [startId];
    visited.add(startId);

    while (queue.length > 0) {
      const curr = queue.shift();
      if (!curr) continue;
      component.push(curr);
      for (const next of adjacency.get(curr) ?? []) {
        if (!visited.has(next)) {
          visited.add(next);
          queue.push(next);
        }
      }
    }

    if (component.length < 2) continue;

    const componentTasks = component
      .map((id) => taskIndex.taskById.get(id))
      .filter((q): q is TaskBranchDto => q !== undefined)
      .sort((a, b) => {
        const ordA = taskIndex.traderById.get(a.traderId)?.order ?? 999;
        const ordB = taskIndex.traderById.get(b.traderId)?.order ?? 999;
        if (ordA !== ordB) return ordA - ordB;
        return getTaskDisplayTitle(a).localeCompare(getTaskDisplayTitle(b));
      });

    if (componentTasks.length < 2) continue;

    const componentIdSet = new Set(componentTasks.map((q) => q.taskId));
    const options: ChoiceForkOption[] = componentTasks.map((q) => {
      const traderMeta = taskIndex.traderById.get(q.traderId);
      const traderName = traderMeta?.name ?? q.traderId;
      const traderColor = taskIndex.traderColorById.get(q.traderId) ?? "#64748b";

      const standingByTrader = new Map<string, number>();
      for (const reward of q.rewards ?? []) {
        if (
          typeof reward.standingDelta === "number" &&
          Number.isFinite(reward.standingDelta) &&
          reward.standingDelta !== 0
        ) {
          const targetId = reward.targetTraderId?.trim() || q.traderId;
          standingByTrader.set(
            targetId,
            (standingByTrader.get(targetId) ?? 0) + reward.standingDelta
          );
        }
      }

      const standingDeltas: ChoiceForkStandingDelta[] = Array.from(standingByTrader.entries()).map(
        ([tid, delta]) => ({
          traderId: tid,
          traderName: taskIndex.traderById.get(tid)?.name ?? tid,
          delta: roundStanding(delta),
        })
      );

      const unlocksSet = new Set<string>();
      for (const link of q.leadsTo ?? []) {
        if (
          link.targetTaskId &&
          taskIndex.taskById.has(link.targetTaskId) &&
          classifyEdgeTrigger(link.trigger) !== "fail"
        ) {
          unlocksSet.add(link.targetTaskId);
        }
      }

      const derankRisks = evaluateTraderDerankRisks(q, taskIndex, traderStatusById, "reward");
      const seenDerankKeys = new Set(derankRisks.map((w) => `${w.source}:${w.traderId}`));

      // Also check failRewards on rival tasks in this fork that fail if q completes
      for (const victimId of consequenceVictimsByTrigger.get(q.taskId) ?? []) {
        if (!componentIdSet.has(victimId) || victimId === q.taskId) continue;
        const victim = taskIndex.taskById.get(victimId);
        if (!victim) continue;
        for (const w of evaluateTraderDerankRisks(victim, taskIndex, traderStatusById, "fail")) {
          const key = `${w.source}:${w.traderId}`;
          if (!seenDerankKeys.has(key)) {
            seenDerankKeys.add(key);
            derankRisks.push(w);
          }
        }
      }

      return {
        taskId: q.taskId,
        title: getTaskDisplayTitle(q),
        traderId: q.traderId,
        traderName,
        traderColor,
        status: getTaskStatus(q.taskId, statusMaps),
        rewards: q.rewards,
        standingDeltas,
        unlocksTaskIds: Array.from(unlocksSet),
        derankRisks,
      };
    });

    const taskIds = componentTasks.map((q) => q.taskId);
    const group: ChoiceForkGroup = {
      forkId: [...taskIds].sort().join("::"),
      taskIds,
      options,
    };

    for (const tid of taskIds) {
      forkByTaskId.set(tid, group);
    }
  }

  return forkByTaskId;
}

export function getChoiceComparisonForTask(
  taskId: string,
  forkMap: ReadonlyMap<string, ChoiceForkGroup>
): ChoiceForkGroup | null;
export function getChoiceComparisonForTask(
  taskId: string,
  taskIndex: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  traderStatusById: ReadonlyMap<string, TaskStatusTraderInfoDto>
): ChoiceForkGroup | null;
export function getChoiceComparisonForTask(
  taskId: string,
  forkMapOrIndex: ReadonlyMap<string, ChoiceForkGroup> | BuiltTaskIndex,
  statusMaps?: LiveStatusMaps | null | undefined,
  traderStatusById?: ReadonlyMap<string, TaskStatusTraderInfoDto>
): ChoiceForkGroup | null {
  if (forkMapOrIndex instanceof Map) {
    return forkMapOrIndex.get(taskId) ?? null;
  }
  const map = buildChoiceForkMap(
    forkMapOrIndex as BuiltTaskIndex,
    statusMaps,
    traderStatusById ?? new Map()
  );
  return map.get(taskId) ?? null;
}

function resolveLevelFromCumulativeXp(
  xp: number,
  cumulativeTable: readonly number[],
  fallbackLevel: number
): number {
  if (cumulativeTable.length === 0) {
    return Math.max(1, fallbackLevel);
  }
  let resolved = 1;
  for (let i = 0; i < cumulativeTable.length; i++) {
    if (xp >= cumulativeTable[i]) {
      resolved = i + 1;
    } else {
      break;
    }
  }
  return resolved;
}

function extractTaskXpReward(task: TaskBranchDto): number {
  let xp = 0;
  for (const r of task.rewards ?? []) {
    if (
      r.type.trim().toLowerCase() === "experience" &&
      typeof r.amount === "number" &&
      Number.isFinite(r.amount) &&
      r.amount > 0
    ) {
      xp += r.amount;
    }
  }
  return xp;
}

export function buildXpMilestoneForecast(input: XpMilestoneForecastInput): XpMilestoneForecast {
  const table = input.pmcLevelCumulativeXp ?? [];
  const rawLevel = Math.max(1, input.level || 1);
  const rawExp = Math.max(0, input.experience || 0);

  let currentLevel = rawLevel;
  let currentExperience = rawExp;
  let currentLevelXpStart = 0;
  let nextLevelXp = 0;
  let currentLevelProgress01 = 0;

  if (table.length > 0) {
    if (rawExp <= 0 && rawLevel > 1) {
      currentLevel = Math.min(rawLevel, table.length);
      currentExperience = table[currentLevel - 1] ?? 0;
    } else {
      currentLevel = resolveLevelFromCumulativeXp(rawExp, table, rawLevel);
    }

    currentLevelXpStart = table[Math.min(currentLevel - 1, table.length - 1)] ?? 0;
    nextLevelXp = currentLevel < table.length ? table[currentLevel] : currentLevelXpStart;
    const span = nextLevelXp - currentLevelXpStart;
    if (span > 0) {
      currentLevelProgress01 = Math.min(
        1,
        Math.max(0, (currentExperience - currentLevelXpStart) / span)
      );
    } else {
      currentLevelProgress01 = currentLevel >= table.length ? 1 : 0;
    }
  }

  let readyXp = 0;
  let readyTaskCount = 0;
  let inProgressXp = 0;
  let inProgressTaskCount = 0;
  const countedIds = new Set<string>();

  for (const task of input.taskIndex.allTasks) {
    const status = getTaskStatus(task.taskId, input.statusMaps);
    if (status === TaskStatus.AvailableForFinish) {
      countedIds.add(task.taskId);
      readyTaskCount++;
      readyXp += extractTaskXpReward(task);
    } else if (status === TaskStatus.Started) {
      countedIds.add(task.taskId);
      inProgressTaskCount++;
      inProgressXp += extractTaskXpReward(task);
    }
  }

  for (const rq of input.repeatableTasks ?? []) {
    if (!rq.taskId || countedIds.has(rq.taskId)) continue;
    if (rq.status === TaskStatus.AvailableForFinish) {
      countedIds.add(rq.taskId);
      readyTaskCount++;
      readyXp += Math.max(0, rq.xpReward || 0);
    } else if (rq.status === TaskStatus.Started) {
      countedIds.add(rq.taskId);
      inProgressTaskCount++;
      inProgressXp += Math.max(0, rq.xpReward || 0);
    }
  }

  const projectedReadyXp = currentExperience + readyXp;
  const projectedReadyLevel = resolveLevelFromCumulativeXp(projectedReadyXp, table, currentLevel);
  const projectedActiveXp = currentExperience + readyXp + inProgressXp;
  const projectedActiveLevel = resolveLevelFromCumulativeXp(
    projectedActiveXp,
    table,
    projectedReadyLevel
  );

  const milestones: XpMilestoneCrossing[] = [];

  if (currentLevel < 15 && projectedActiveLevel >= 15) {
    milestones.push({
      id: "flea-market",
      kind: "flea_market",
      label: "Flea Market",
      level: 15,
      scope: projectedReadyLevel >= 15 ? "ready" : "active",
    });
  }

  for (const trader of input.taskIndex.traders) {
    for (const threshold of trader.loyaltyThresholds ?? []) {
      if (threshold.loyaltyLevel <= 1) continue;
      if (threshold.minLevel > currentLevel && threshold.minLevel <= projectedActiveLevel) {
        milestones.push({
          id: `trader:${trader.traderId}:ll${threshold.loyaltyLevel}`,
          kind: "trader_loyalty",
          label: `${trader.name} LL${threshold.loyaltyLevel}`,
          level: threshold.minLevel,
          traderId: trader.traderId,
          traderName: trader.name,
          loyaltyLevel: threshold.loyaltyLevel,
          scope: threshold.minLevel <= projectedReadyLevel ? "ready" : "active",
        });
      }
    }
  }

  milestones.sort((a, b) => {
    if (a.level !== b.level) return a.level - b.level;
    if (a.kind !== b.kind) return a.kind === "flea_market" ? -1 : 1;
    return a.label.localeCompare(b.label);
  });

  return {
    currentLevel,
    currentExperience,
    currentLevelXpStart,
    nextLevelXp,
    xpToNextLevel: Math.max(0, nextLevelXp - currentExperience),
    currentLevelProgress01,
    readyXp,
    readyTaskCount,
    projectedReadyXp,
    projectedReadyLevel,
    inProgressXp,
    inProgressTaskCount,
    projectedActiveXp,
    projectedActiveLevel,
    milestones,
  };
}

function getTaskPrerequisiteEdges(
  task: TaskBranchDto,
  taskIndex: BuiltTaskIndex
): Array<{ sourceTaskId: string; availableAfterSeconds: number }> {
  const bySource = new Map<string, number>();
  for (const link of task.unlockedBy ?? []) {
    if (!link.sourceTaskId || !taskIndex.taskById.has(link.sourceTaskId)) continue;
    const delay =
      typeof link.availableAfterSeconds === "number" &&
      Number.isFinite(link.availableAfterSeconds) &&
      link.availableAfterSeconds > 0
        ? link.availableAfterSeconds
        : 0;
    const prev = bySource.get(link.sourceTaskId) ?? 0;
    bySource.set(link.sourceTaskId, Math.max(prev, delay));
  }
  for (const pid of task.prerequisiteTaskIds ?? []) {
    if (pid && taskIndex.taskById.has(pid) && !bySource.has(pid)) {
      bySource.set(pid, 0);
    }
  }
  return Array.from(bySource.entries()).map(([sourceTaskId, availableAfterSeconds]) => ({
    sourceTaskId,
    availableAfterSeconds,
  }));
}

function collectAncestorClosure(
  targetTaskIds: readonly string[],
  taskIndex: BuiltTaskIndex
): Set<string> {
  const closure = new Set<string>();
  const stack: string[] = [];

  for (const id of targetTaskIds) {
    if (id && taskIndex.taskById.has(id) && !closure.has(id)) {
      closure.add(id);
      stack.push(id);
    }
  }

  while (stack.length > 0) {
    const currId = stack.pop();
    if (!currId) continue;
    const task = taskIndex.taskById.get(currId);
    if (!task) continue;

    for (const edge of getTaskPrerequisiteEdges(task, taskIndex)) {
      if (!closure.has(edge.sourceTaskId)) {
        closure.add(edge.sourceTaskId);
        stack.push(edge.sourceTaskId);
      }
    }
  }

  return closure;
}

function isNumericRequirementMet(
  currentValue: number,
  compareMethod: string | null | undefined,
  requiredValue: number
): boolean {
  switch ((compareMethod ?? ">=").trim()) {
    case ">=":
      return currentValue >= requiredValue - 1e-6;
    case ">":
      return currentValue > requiredValue;
    case "<=":
      return currentValue <= requiredValue + 1e-6;
    case "<":
      return currentValue < requiredValue;
    case "==":
    case "=":
      return Math.abs(currentValue - requiredValue) < 1e-6;
    default:
      return currentValue >= requiredValue - 1e-6;
  }
}

export function getTaskUnlockRemainingSeconds(
  unlockUnix: number | null | undefined,
  nowMs: number = Date.now()
): number {
  if (
    unlockUnix === null ||
    unlockUnix === undefined ||
    !Number.isFinite(unlockUnix) ||
    unlockUnix <= 0
  ) {
    return 0;
  }
  return Math.max(0, Math.floor(unlockUnix) - Math.floor(nowMs / 1000));
}

export function formatUnlockCountdown(
  unlockUnix: number | null | undefined,
  nowMs: number = Date.now()
): string {
  const remaining = getTaskUnlockRemainingSeconds(unlockUnix, nowMs);
  if (remaining <= 0) {
    return "";
  }
  if (remaining >= 86400) {
    const days = Math.floor(remaining / 86400);
    const hours = Math.floor((remaining % 86400) / 3600);
    return hours > 0 ? `${days}d ${hours}h` : `${days}d`;
  }
  if (remaining >= 3600) {
    const hours = Math.floor(remaining / 3600);
    const mins = Math.floor((remaining % 3600) / 60);
    return mins > 0 ? `${hours}h ${mins}m` : `${hours}h`;
  }
  if (remaining >= 60) {
    const mins = Math.floor(remaining / 60);
    const secs = remaining % 60;
    return secs > 0 ? `${mins}m ${secs}s` : `${mins}m`;
  }
  return `${remaining}s`;
}

export function computeTargetPathCost(
  targetTaskIds: readonly string[],
  taskIndex: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  traderStatusById: ReadonlyMap<string, TaskStatusTraderInfoDto>,
  playerLevel: number,
  nowUnixSeconds?: number
): TargetPathCostBreakdown {
  const validTargets = Array.from(
    new Set(targetTaskIds.filter((id) => Boolean(id) && taskIndex.taskById.has(id)))
  );
  const fullClosure = collectAncestorClosure(validTargets, taskIndex);

  const uncompletedIds = new Set<string>();
  for (const tid of fullClosure) {
    if (getTaskStatus(tid, statusMaps) !== TaskStatus.Success) {
      uncompletedIds.add(tid);
    }
  }

  let maxMinLevel = 0;
  const unmetMap = new Map<
    string,
    {
      traderId: string;
      traderName: string;
      kind: "loyalty" | "standing";
      requiredValue: number;
      currentValue: number;
      compareMethod: string;
      taskIds: Set<string>;
    }
  >();

  // Build DAG over uncompleted nodes for critical-path time-gate calculation
  const outgoing = new Map<string, Array<{ targetId: string; edgeDelay: number }>>();
  const incoming = new Map<string, Array<{ sourceId: string; edgeDelay: number }>>();
  const inDegree = new Map<string, number>();

  for (const tid of uncompletedIds) {
    outgoing.set(tid, []);
    incoming.set(tid, []);
    inDegree.set(tid, 0);
  }

  for (const tid of uncompletedIds) {
    const task = taskIndex.taskById.get(tid);
    if (!task) continue;

    if (task.minLevel !== null && task.minLevel > maxMinLevel) {
      maxMinLevel = task.minLevel;
    }

    for (const req of task.startRequirements ?? []) {
      const kind = req.kind.trim().toLowerCase();
      if (kind === "level" && typeof req.value === "number" && req.value > maxMinLevel) {
        maxMinLevel = req.value;
      } else if (
        (kind === "traderloyalty" || kind === "traderstanding") &&
        req.traderId &&
        typeof req.value === "number"
      ) {
        const traderInfo = traderStatusById.get(req.traderId);
        const reqKind: "loyalty" | "standing" = kind === "traderloyalty" ? "loyalty" : "standing";
        const currentValue =
          reqKind === "loyalty" ? (traderInfo?.loyaltyLevel ?? 0) : (traderInfo?.standing ?? 0);
        if (!isNumericRequirementMet(currentValue, req.compareMethod, req.value)) {
          const key = `${req.traderId}|${reqKind}`;
          let acc = unmetMap.get(key);
          if (!acc) {
            acc = {
              traderId: req.traderId,
              traderName: taskIndex.traderById.get(req.traderId)?.name ?? req.traderId,
              kind: reqKind,
              requiredValue: req.value,
              currentValue,
              compareMethod: req.compareMethod ?? ">=",
              taskIds: new Set(),
            };
            unmetMap.set(key, acc);
          } else if (req.value > acc.requiredValue) {
            acc.requiredValue = req.value;
            acc.compareMethod = req.compareMethod ?? acc.compareMethod;
          }
          acc.taskIds.add(tid);
        }
      }
    }

    for (const edge of getTaskPrerequisiteEdges(task, taskIndex)) {
      if (!uncompletedIds.has(edge.sourceTaskId) || edge.sourceTaskId === tid) {
        continue;
      }
      outgoing.get(edge.sourceTaskId)?.push({
        targetId: tid,
        edgeDelay: edge.availableAfterSeconds,
      });
      incoming.get(tid)?.push({
        sourceId: edge.sourceTaskId,
        edgeDelay: edge.availableAfterSeconds,
      });
      inDegree.set(tid, (inDegree.get(tid) ?? 0) + 1);
    }
  }

  const nowMs = nowUnixSeconds !== undefined ? nowUnixSeconds * 1000 : Date.now();

  const getNodeIntrinsicDelay = (tid: string): number => {
    const task = taskIndex.taskById.get(tid);
    if (!task) return 0;
    const status = getTaskStatus(tid, statusMaps);
    if (status === TaskStatus.AvailableAfter) {
      const unlockUnix = statusMaps?.availableAfterUnlockUnixByTaskId.get(tid);
      if (unlockUnix && unlockUnix > 0) {
        return getTaskUnlockRemainingSeconds(unlockUnix, nowMs);
      }
    }
    return Math.max(0, task.acceptDelaySecondsMin ?? 0);
  };

  // Cycle-safe topological ordering over uncompleted nodes
  const topoOrder: string[] = [];
  const queue: string[] = [];
  const remainingNodes = new Set(uncompletedIds);

  for (const tid of uncompletedIds) {
    if ((inDegree.get(tid) ?? 0) === 0) {
      queue.push(tid);
    }
  }

  while (remainingNodes.size > 0) {
    let curr = queue.shift();
    if (!curr) {
      // Break any cycle deterministically by picking lowest inDegree node
      let bestId: string | null = null;
      let bestDeg = Number.MAX_SAFE_INTEGER;
      for (const candidate of remainingNodes) {
        const deg = inDegree.get(candidate) ?? 0;
        if (deg < bestDeg) {
          bestDeg = deg;
          bestId = candidate;
        }
      }
      if (!bestId) break;
      curr = bestId;
    }

    if (!remainingNodes.has(curr)) continue;
    remainingNodes.delete(curr);
    topoOrder.push(curr);

    for (const outEdge of outgoing.get(curr) ?? []) {
      if (!remainingNodes.has(outEdge.targetId)) continue;
      const nextDeg = Math.max(0, (inDegree.get(outEdge.targetId) ?? 0) - 1);
      inDegree.set(outEdge.targetId, nextDeg);
      if (nextDeg === 0) {
        queue.push(outEdge.targetId);
      }
    }
  }

  const dp = new Map<string, number>();
  const rankInTopo = new Map<string, number>();
  for (let idx = 0; idx < topoOrder.length; idx++) {
    rankInTopo.set(topoOrder[idx], idx);
  }

  let criticalPathTimeGateSeconds = 0;
  for (const tid of topoOrder) {
    const nodeDelay = getNodeIntrinsicDelay(tid);
    const inEdges = incoming.get(tid) ?? [];
    const tRank = rankInTopo.get(tid) ?? 0;

    let bestPredecessorPath = 0;
    let hasForwardPredecessor = false;
    for (const edge of inEdges) {
      // Ignore back-edges from broken cycles
      if ((rankInTopo.get(edge.sourceId) ?? 0) >= tRank) continue;
      hasForwardPredecessor = true;
      const candidatePath = (dp.get(edge.sourceId) ?? 0) + edge.edgeDelay;
      if (candidatePath > bestPredecessorPath) {
        bestPredecessorPath = candidatePath;
      }
    }

    // In SPT, node.acceptDelaySecondsMin duplicates incoming edge.availableAfterSeconds;
    // take max(bestIncomingPath, nodeDelay) so incoming edge delay and node delay never double-count.
    const totalToNode = hasForwardPredecessor
      ? Math.max(bestPredecessorPath, nodeDelay)
      : nodeDelay;
    dp.set(tid, totalToNode);
    if (totalToNode > criticalPathTimeGateSeconds) {
      criticalPathTimeGateSeconds = totalToNode;
    }
  }

  const unmetTraderRequirements: UnmetTraderRequirement[] = Array.from(unmetMap.values())
    .map((entry) => ({
      traderId: entry.traderId,
      traderName: entry.traderName,
      kind: entry.kind,
      requiredValue: entry.requiredValue,
      currentValue: entry.currentValue,
      compareMethod: entry.compareMethod,
      taskIds: Array.from(entry.taskIds),
    }))
    .sort((a, b) => a.traderName.localeCompare(b.traderName) || a.kind.localeCompare(b.kind));

  return {
    targetTaskIds: validTargets,
    remainingTaskIds: Array.from(uncompletedIds),
    remainingTaskCount: uncompletedIds.size,
    maxMinLevel,
    levelDelta: Math.max(0, maxMinLevel - playerLevel),
    criticalPathTimeGateSeconds,
    unmetTraderRequirements,
  };
}

export function resolveMilestonePreset(
  preset: MilestonePresetId,
  taskIndex: BuiltTaskIndex,
  options?: {
    pinnedTaskIds?: ReadonlySet<string>;
    statusMaps?: LiveStatusMaps | null;
  }
): MilestonePresetResolution {
  switch (preset) {
    case "kappa": {
      const targetTaskIds = taskIndex.taskById.has(taskIndex.collectorTaskId)
        ? [taskIndex.collectorTaskId]
        : Array.from(taskIndex.kappaChainIds);
      return {
        preset,
        targetTaskIds,
        chainTaskIds: new Set(taskIndex.kappaChainIds),
      };
    }

    case "lightkeeper": {
      const lkTasks = taskIndex.lightkeeperTraderId
        ? taskIndex.allTasks
            .filter((q) => q.traderId === taskIndex.lightkeeperTraderId)
            .map((q) => q.taskId)
        : [];
      const targetTaskIds =
        lkTasks.length > 0
          ? lkTasks
          : taskIndex.lightkeeperUnlockTaskId &&
              taskIndex.taskById.has(taskIndex.lightkeeperUnlockTaskId)
            ? [taskIndex.lightkeeperUnlockTaskId]
            : [];
      return {
        preset,
        targetTaskIds,
        chainTaskIds: new Set(taskIndex.lightkeeperChainIds),
      };
    }

    case "gunsmith": {
      const targetTaskIds = extractGunsmithTasks(taskIndex).map((e) => e.task.taskId);
      return {
        preset,
        targetTaskIds,
        chainTaskIds: collectAncestorClosure(targetTaskIds, taskIndex),
      };
    }

    case "btr": {
      const btrTrader =
        taskIndex.traders.find(
          (t) =>
            t.traderId.toLowerCase() === BTR_DRIVER_TRADER_ID ||
            t.slug.toLowerCase() === "btr-driver"
        ) ?? null;
      const btrTraderId = btrTrader?.traderId ?? BTR_DRIVER_TRADER_ID;
      const targetTaskIds = taskIndex.allTasks
        .filter((q) => q.traderId.toLowerCase() === btrTraderId.toLowerCase())
        .map((q) => q.taskId);
      return {
        preset,
        targetTaskIds,
        chainTaskIds: collectAncestorClosure(targetTaskIds, taskIndex),
      };
    }

    case "labyrinth": {
      const targetTaskIds: string[] = [];
      for (const task of taskIndex.allTasks) {
        const flat =
          taskIndex.flattenedObjectivesByTaskId.get(task.taskId) ??
          flattenObjectives(task.objectives);
        const hasLabyrinthMap = flat.some(({ node }) =>
          extractMapIdsFromRef(node.map).some(
            (id) => (normalizeMapBucketId(id) ?? id).toLowerCase() === "labyrinth"
          )
        );
        const titleMatches =
          /\blabyrinth\b/i.test(getTaskDisplayTitle(task)) ||
          /\blabyrinth\b/i.test(task.taskName ?? "");
        if (hasLabyrinthMap || titleMatches) {
          targetTaskIds.push(task.taskId);
        }
      }
      return {
        preset,
        targetTaskIds,
        chainTaskIds: collectAncestorClosure(targetTaskIds, taskIndex),
      };
    }

    case "pinned": {
      const targetTaskIds = Array.from(options?.pinnedTaskIds ?? []).filter((id) =>
        taskIndex.taskById.has(id)
      );
      return {
        preset,
        targetTaskIds,
        chainTaskIds: collectAncestorClosure(targetTaskIds, taskIndex),
      };
    }
  }
}

function isUnlockRewardEntry(reward: TaskRewardDto): boolean {
  const rewardTypeLower = reward.type.trim().toLowerCase();
  const tplLower = reward.sourceItemTpl?.trim().toLowerCase() ?? "";

  const isPrimaryUnlock = PRIMARY_UNLOCK_REWARD_TYPES.has(rewardTypeLower);
  const isNonCurrencyItem =
    rewardTypeLower === "item" && (!tplLower || !CURRENCY_TEMPLATE_IDS.has(tplLower));

  return isPrimaryUnlock || isNonCurrencyItem;
}

export function buildAchievementUnlockSearchEntries(
  achievementsProgress: AchievementProgressResponseDto | null | undefined,
  locale?: string | null,
  taskIndex?: BuiltTaskIndex | null
): UnlockSearchEntry[] {
  if (!achievementsProgress?.achievements?.length) {
    return [];
  }

  const entries: UnlockSearchEntry[] = [];
  const achievementLabel = t(locale, "reward.achievement");

  for (const ach of achievementsProgress.achievements) {
    const achTitle = ach.name?.trim() || ach.achievementId;
    for (let idx = 0; idx < (ach.rewards ?? []).length; idx++) {
      const reward = ach.rewards[idx];
      if (!isUnlockRewardEntry(reward)) {
        continue;
      }

      const label = reward.label?.trim() || reward.sourceItemTpl?.trim() || reward.type;
      if (!label) continue;

      const targetTraderId = reward.targetTraderId?.trim() || null;
      const traderName =
        (targetTraderId ? taskIndex?.traderById.get(targetTraderId)?.name : null) ??
        achievementLabel;

      entries.push({
        id: `ach::${ach.achievementId}::${idx}::${reward.type}`,
        taskId: "",
        taskTitle: achTitle,
        traderId: targetTraderId ?? "",
        traderName,
        taskStatus: ach.isUnlocked ? TaskStatus.Success : TaskStatus.Locked,
        rewardType: reward.type,
        label,
        sourceItemTpl: reward.sourceItemTpl ?? null,
        stage: reward.stage ?? null,
        targetTraderId,
        kappaRequired: false,
        sourceKind: "achievement",
        achievementId: ach.achievementId,
        achievementRarity: ach.rarity,
      });
    }
  }

  return entries;
}

export function buildUnlockSearchEntries(
  taskIndex: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  options?: {
    achievementsProgress?: AchievementProgressResponseDto | null;
    locale?: string | null;
  }
): UnlockSearchEntry[] {
  const entries: UnlockSearchEntry[] = [];

  for (const task of taskIndex.allTasks) {
    const taskTitle = getTaskDisplayTitle(task);
    const traderName = taskIndex.traderById.get(task.traderId)?.name ?? task.traderId;
    const taskStatus = getTaskStatus(task.taskId, statusMaps);
    const kappaRequired = taskIndex.kappaRequiredIds.has(task.taskId);

    for (let idx = 0; idx < (task.rewards ?? []).length; idx++) {
      const reward = task.rewards[idx];
      if (!isUnlockRewardEntry(reward)) {
        continue;
      }

      const label = reward.label?.trim() || reward.sourceItemTpl?.trim() || reward.type;
      if (!label) continue;

      entries.push({
        id: `${task.taskId}::${idx}::${reward.type}`,
        taskId: task.taskId,
        taskTitle,
        traderId: task.traderId,
        traderName,
        taskStatus,
        rewardType: reward.type,
        label,
        sourceItemTpl: reward.sourceItemTpl ?? null,
        stage: reward.stage ?? null,
        targetTraderId: reward.targetTraderId ?? null,
        kappaRequired,
        sourceKind: "task",
      });
    }
  }

  if (options?.achievementsProgress) {
    entries.push(
      ...buildAchievementUnlockSearchEntries(
        options.achievementsProgress,
        options.locale,
        taskIndex
      )
    );
  }

  return entries;
}

export function searchUnlockEntries(
  entries: readonly UnlockSearchEntry[],
  query: string,
  limit = 60
): UnlockSearchEntry[] {
  const normQuery = query.trim().toLowerCase();
  const tokens = normQuery.split(/\s+/).filter(Boolean);

  if (tokens.length === 0) {
    return [...entries]
      .sort((a, b) => {
        const aPrimary = PRIMARY_UNLOCK_REWARD_TYPES.has(a.rewardType.toLowerCase()) ? 1 : 0;
        const bPrimary = PRIMARY_UNLOCK_REWARD_TYPES.has(b.rewardType.toLowerCase()) ? 1 : 0;
        if (bPrimary !== aPrimary) return bPrimary - aPrimary;
        if (a.kappaRequired !== b.kappaRequired) return a.kappaRequired ? -1 : 1;
        return a.label.localeCompare(b.label) || a.taskTitle.localeCompare(b.taskTitle);
      })
      .slice(0, limit);
  }

  const scored: Array<{ entry: UnlockSearchEntry; score: number }> = [];

  for (const entry of entries) {
    const labelLower = entry.label.toLowerCase();
    const taskLower = entry.taskTitle.toLowerCase();
    const traderLower = entry.traderName.toLowerCase();
    const typeLower = entry.rewardType.toLowerCase();
    const tplLower = (entry.sourceItemTpl ?? "").toLowerCase();
    const achLower = (entry.achievementId ?? "").toLowerCase();
    const rarityLower = (entry.achievementRarity ?? "").toLowerCase();

    const haystack = `${labelLower} ${taskLower} ${traderLower} ${typeLower} ${tplLower} ${achLower} ${rarityLower}`;
    let matchedAll = true;
    for (const token of tokens) {
      if (!haystack.includes(token)) {
        matchedAll = false;
        break;
      }
    }
    if (!matchedAll) continue;

    let score = 0;
    if (labelLower === normQuery) score += 1000;
    else if (labelLower.startsWith(normQuery)) score += 500;
    if (tokens.every((t) => labelLower.includes(t))) score += 250;
    if (PRIMARY_UNLOCK_REWARD_TYPES.has(typeLower)) score += 100;
    if (entry.kappaRequired) score += 20;
    if (isTaskActiveStatus(entry.taskStatus) || isTaskAvailableStatus(entry.taskStatus)) {
      score += 10;
    }

    scored.push({ entry, score });
  }

  scored.sort(
    (a, b) =>
      b.score - a.score ||
      a.entry.label.localeCompare(b.entry.label) ||
      a.entry.taskTitle.localeCompare(b.entry.taskTitle)
  );

  return scored.slice(0, limit).map((item) => item.entry);
}
