import { t } from "../i18n";
import type {
  AchievementProgressResponseDto,
  RepeatableTaskDto,
  RequiredItemInventoryStackDto,
  TaskBranchDto,
  TaskFailRuleDto,
  TaskRewardDto,
  TaskStatusTraderInfoDto,
  TraderLoyaltyThresholdDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import { CURRENCY_TEMPLATE_IDS } from "./eftIds";
import { lookupMapCI } from "./lookup";
import {
  BTR_DRIVER_TRADER_ID,
  type BuiltTaskIndex,
  classifyEdgeTrigger,
  extractGunsmithTasks,
  extractMapIdsFromRef,
  flattenObjectives,
  getIncomingFailRulesByTargetTaskId,
  getRecoveryTaskIdsByTraderId,
  getTaskDisplayTitle,
  getTaskStatus,
  getTrackableObjectives,
  isRepeatableTaskExpired,
  isTaskActiveStatus,
  isTaskAvailableStatus,
  isTaskFailedStatus,
  isTaskLinkSatisfied,
  type LiveStatusMaps,
  normalizeMapBucketId,
} from "./taskIndex";

export type ConsequenceTrigger = "OnAccept" | "OnComplete" | "OnAcceptOrComplete";

export interface DirectedTaskConsequence {
  taskId: string;
  title: string;
  traderId: string;
  traderName: string;
  trigger: ConsequenceTrigger;
  targetStatuses: number[];
}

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
  failsTaskIds?: string[];
  failsConsequences?: DirectedTaskConsequence[];
  failsWhenConsequences?: DirectedTaskConsequence[];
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
  levelMet: boolean;
  standingMet: boolean;
  salesMet: boolean;
  isUnlocked: boolean;
}

export interface XpMilestoneForecastInput {
  level: number;
  experience: number;
  pmcLevelCumulativeXp?: readonly number[] | null;
  taskIndex: BuiltTaskIndex;
  statusMaps: LiveStatusMaps | null | undefined;
  repeatableTasks?: readonly RepeatableTaskDto[] | null;
  traderStatusById?: ReadonlyMap<string, TaskStatusTraderInfoDto> | null;
  nowSec?: number;
  nowUnix?: number;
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

export interface TargetPathTimeGateEntry {
  taskId: string;
  taskTitle: string;
  traderId: string;
  traderName: string;
  availableAfterSeconds: number;
  availableAfterSecondsMax: number | null;
  isLiveCountdown: boolean;
}

export interface TargetPathCostBreakdown {
  targetTaskIds: string[];
  remainingTaskIds: string[];
  remainingTaskCount: number;
  maxMinLevel: number;
  levelDelta: number;
  criticalPathTimeGateSeconds: number;
  criticalPathTimeGateSecondsMax: number;
  timeGates: TargetPathTimeGateEntry[];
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

/** Floating-point tolerance for trader standing / sales / numeric requirement comparisons. */
const STANDING_EPSILON = 1e-6;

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
  "locationunlock",
  "traderdialogueunlock",
  "pockets",
  "skill",
  "achievement",
  "task",
  "taskunlock",
  "questunlock",
]);

function roundStanding(value: number): number {
  return Math.round(value * 10000) / 10000;
}

function findRecoveryTaskIdsForTrader(
  traderId: string,
  excludeTaskId: string,
  taskIndex: BuiltTaskIndex
): string[] {
  const candidates = lookupMapCI(getRecoveryTaskIdsByTraderId(taskIndex), traderId);
  if (!candidates || candidates.length === 0) {
    return [];
  }
  return candidates.filter((taskId) => taskId !== excludeTaskId);
}

function resolveLoyaltyThresholdForLevel(
  thresholds: readonly TraderLoyaltyThresholdDto[],
  level: number
): TraderLoyaltyThresholdDto | undefined {
  return thresholds.find((t) => t.loyaltyLevel === level);
}

interface ScopedStandingRewardEntry {
  reward: TaskRewardDto;
  defaultTraderId: string;
  source: "reward" | "fail";
}

interface TraderStandingProjection {
  traderId: string;
  resetStanding: number | null;
  signedDeltaSum: number;
  touchedByReward: boolean;
  touchedByFail: boolean;
  negativeFromReward: boolean;
  negativeFromFail: boolean;
}

function isStandingResetReward(reward: TaskRewardDto): boolean {
  const rType = reward.type.trim().toLowerCase();
  return (
    rType === "traderstandingreset" ||
    (typeof reward.standingValue === "number" && Number.isFinite(reward.standingValue))
  );
}

function resolveResetStandingValue(reward: TaskRewardDto): number | null {
  if (typeof reward.standingValue === "number" && Number.isFinite(reward.standingValue)) {
    return reward.standingValue;
  }
  if (
    reward.type.trim().toLowerCase() === "traderstandingreset" &&
    typeof reward.amount === "number" &&
    Number.isFinite(reward.amount)
  ) {
    return reward.amount;
  }
  return null;
}

function projectTraderStandingsFromRewards(
  entries: readonly ScopedStandingRewardEntry[],
  traderStatusById: ReadonlyMap<string, TaskStatusTraderInfoDto>
): Map<string, TraderStandingProjection> {
  const byTrader = new Map<string, TraderStandingProjection>();

  const ensureEntry = (traderId: string): TraderStandingProjection => {
    let proj = byTrader.get(traderId);
    if (!proj) {
      proj = {
        traderId,
        resetStanding: null,
        signedDeltaSum: 0,
        touchedByReward: false,
        touchedByFail: false,
        negativeFromReward: false,
        negativeFromFail: false,
      };
      byTrader.set(traderId, proj);
    }
    return proj;
  };

  for (const { reward, defaultTraderId, source } of entries) {
    const targetTraderId = reward.targetTraderId?.trim() || defaultTraderId;
    if (!targetTraderId) continue;

    if (isStandingResetReward(reward)) {
      const resetVal = resolveResetStandingValue(reward);
      if (resetVal === null) continue;
      const proj = ensureEntry(targetTraderId);
      // Apply absolute assignment and clear prior deltas before subsequent deltas in sequence
      proj.resetStanding = resetVal;
      proj.signedDeltaSum = 0;
      const currentStanding = lookupMapCI(traderStatusById, targetTraderId)?.standing ?? 0;
      if (source === "reward") {
        proj.touchedByReward = true;
        if (resetVal < currentStanding) proj.negativeFromReward = true;
      } else {
        proj.touchedByFail = true;
        if (resetVal < currentStanding) proj.negativeFromFail = true;
      }
      continue;
    }

    if (
      typeof reward.standingDelta === "number" &&
      Number.isFinite(reward.standingDelta) &&
      reward.standingDelta !== 0
    ) {
      const proj = ensureEntry(targetTraderId);
      proj.signedDeltaSum += reward.standingDelta;
      if (source === "reward") {
        proj.touchedByReward = true;
        if (reward.standingDelta < 0) proj.negativeFromReward = true;
      } else {
        proj.touchedByFail = true;
        if (reward.standingDelta < 0) proj.negativeFromFail = true;
      }
    }
  }

  return byTrader;
}

function computeDerankWarningsFromProjections(
  projections: ReadonlyMap<string, TraderStandingProjection>,
  excludeTaskId: string,
  taskIndex: BuiltTaskIndex,
  traderStatusById: ReadonlyMap<string, TaskStatusTraderInfoDto>,
  forcedSource?: "reward" | "fail"
): TraderDerankWarning[] {
  const warnings: TraderDerankWarning[] = [];

  for (const [traderId, proj] of projections.entries()) {
    const traderInfo = lookupMapCI(traderStatusById, traderId);
    if (!traderInfo || traderInfo.loyaltyLevel <= 1) {
      continue;
    }

    const traderMeta = lookupMapCI(taskIndex.traderById, traderId);
    const thresholds = [...(traderMeta?.loyaltyThresholds ?? [])].sort(
      (a, b) => a.loyaltyLevel - b.loyaltyLevel
    );
    if (thresholds.length === 0) {
      continue;
    }

    const currentStanding = traderInfo.standing;
    const currentLoyaltyLevel = traderInfo.loyaltyLevel;
    const baseStanding = proj.resetStanding !== null ? proj.resetStanding : currentStanding;
    const projectedStanding = roundStanding(baseStanding + proj.signedDeltaSum);
    const effectiveStandingDelta = roundStanding(projectedStanding - currentStanding);

    if (projectedStanding >= currentStanding - STANDING_EPSILON) {
      continue;
    }

    let projectedLoyaltyLevel = 1;
    for (const threshold of thresholds) {
      if (threshold.loyaltyLevel > currentLoyaltyLevel) continue;
      if (threshold.loyaltyLevel <= 1) {
        projectedLoyaltyLevel = Math.max(projectedLoyaltyLevel, threshold.loyaltyLevel);
        continue;
      }
      if (projectedStanding >= threshold.minStanding - STANDING_EPSILON) {
        projectedLoyaltyLevel = Math.max(projectedLoyaltyLevel, threshold.loyaltyLevel);
      }
    }

    if (projectedLoyaltyLevel < currentLoyaltyLevel) {
      const currentThreshold = resolveLoyaltyThresholdForLevel(thresholds, currentLoyaltyLevel);
      const source: "reward" | "fail" =
        forcedSource ??
        (proj.negativeFromReward
          ? "reward"
          : proj.negativeFromFail
            ? "fail"
            : proj.touchedByReward
              ? "reward"
              : "fail");

      warnings.push({
        traderId,
        traderName: traderMeta?.name ?? traderId,
        currentStanding,
        standingDelta: effectiveStandingDelta,
        projectedStanding,
        currentLoyaltyLevel,
        projectedLoyaltyLevel,
        requiredMinStanding: currentThreshold?.minStanding ?? 0,
        source,
        recoveryTaskIds: findRecoveryTaskIdsForTrader(traderId, excludeTaskId, taskIndex),
      });
    }
  }

  return warnings;
}

export function evaluateTraderDerankRisks(
  task: TaskBranchDto,
  taskIndex: BuiltTaskIndex,
  traderStatusById: ReadonlyMap<string, TaskStatusTraderInfoDto>,
  mode: "reward" | "fail" | "both" = "both",
  statusMaps?: LiveStatusMaps | null
): TraderDerankWarning[] {
  const selfStatus = statusMaps ? getTaskStatus(task.taskId, statusMaps) : null;
  if (selfStatus === TaskStatus.Success) {
    return [];
  }
  const selfAlreadyFailed = selfStatus !== null && isTaskFailedStatus(selfStatus);
  const selfPermanentlyFailed = selfAlreadyFailed && selfStatus !== TaskStatus.FailRestartable;

  const buckets: Array<{ source: "reward" | "fail"; rewards: readonly TaskRewardDto[] }> = [];
  if ((mode === "reward" || mode === "both") && !selfPermanentlyFailed) {
    buckets.push({ source: "reward", rewards: task.rewards ?? [] });
  }
  if ((mode === "fail" || mode === "both") && !selfAlreadyFailed) {
    buckets.push({ source: "fail", rewards: task.failRewards ?? [] });
  }

  const warnings: TraderDerankWarning[] = [];

  for (const bucket of buckets) {
    const entries: ScopedStandingRewardEntry[] = bucket.rewards.map((reward) => ({
      reward,
      defaultTraderId: task.traderId,
      source: bucket.source,
    }));
    const projections = projectTraderStandingsFromRewards(entries, traderStatusById);
    warnings.push(
      ...computeDerankWarningsFromProjections(
        projections,
        task.taskId,
        taskIndex,
        traderStatusById,
        bucket.source
      )
    );
  }

  return warnings;
}

export function collectTaskDerankRisks(
  task: TaskBranchDto,
  taskIndex: BuiltTaskIndex,
  traderStatusById: ReadonlyMap<string, TaskStatusTraderInfoDto>,
  choiceFork?: ChoiceForkGroup | null,
  statusMaps?: LiveStatusMaps | null
): TraderDerankWarning[] {
  const forkOption = choiceFork?.options.find((opt) => opt.taskId === task.taskId);
  if (!forkOption) {
    return evaluateTraderDerankRisks(task, taskIndex, traderStatusById, "both", statusMaps);
  }

  const effectiveSelfStatus = statusMaps
    ? getTaskStatus(task.taskId, statusMaps)
    : forkOption.status;
  if (
    effectiveSelfStatus === TaskStatus.Success ||
    (isTaskFailedStatus(effectiveSelfStatus) && effectiveSelfStatus !== TaskStatus.FailRestartable)
  ) {
    return [];
  }

  // When a choice fork is present, forkOption.derankRisks already sums all signed standing changes
  // (+ and -) and TraderStandingReset across choosing `task` AND all non-failed/non-completed rivals
  // failed by choosing `task`. Merge any direct self-fail risks without overriding combined choice math.
  const combined = [...forkOption.derankRisks];
  const seen = new Set(combined.map((w) => `${w.source}:${w.traderId}`));
  if (!isTaskFailedStatus(effectiveSelfStatus)) {
    for (const selfFailRisk of evaluateTraderDerankRisks(
      task,
      taskIndex,
      traderStatusById,
      "fail",
      statusMaps
    )) {
      const key = `${selfFailRisk.source}:${selfFailRisk.traderId}`;
      if (!seen.has(key)) {
        seen.add(key);
        combined.push(selfFailRisk);
      }
    }
  }
  return combined;
}

function classifyConsequenceRuleTrigger(rule: TaskFailRuleDto): {
  trigger: ConsequenceTrigger;
  targetStatuses: number[];
} {
  const statuses = (rule.targetStatuses ?? []).filter(
    (s): s is number => typeof s === "number" && Number.isFinite(s)
  );
  const hasAccept = statuses.includes(TaskStatus.Started);
  const hasComplete =
    statuses.includes(TaskStatus.Success) || statuses.includes(TaskStatus.AvailableForFinish);

  if (hasAccept && hasComplete) {
    return { trigger: "OnAcceptOrComplete", targetStatuses: statuses };
  }
  if (hasAccept) {
    return { trigger: "OnAccept", targetStatuses: statuses };
  }
  if (hasComplete) {
    return { trigger: "OnComplete", targetStatuses: statuses };
  }

  const kindLower = (rule.triggerKind ?? "").trim().toLowerCase();
  if (kindLower.includes("accept") || kindLower.includes("start")) {
    return { trigger: "OnAccept", targetStatuses: [TaskStatus.Started] };
  }
  return { trigger: "OnComplete", targetStatuses: [TaskStatus.Success] };
}

function mergeConsequenceTrigger(a: ConsequenceTrigger, b: ConsequenceTrigger): ConsequenceTrigger {
  if (a === b) return a;
  return "OnAcceptOrComplete";
}

interface DirectedEdgeMeta {
  triggerTaskId: string;
  victimTaskId: string;
  trigger: ConsequenceTrigger;
  targetStatuses: number[];
}

function mergeDirectedEdgeMeta(
  targetMap: Map<string, DirectedEdgeMeta>,
  key: string,
  triggerTaskId: string,
  victimTaskId: string,
  rule: TaskFailRuleDto
): DirectedEdgeMeta {
  const { trigger, targetStatuses } = classifyConsequenceRuleTrigger(rule);
  const prev = targetMap.get(key);
  const mergedStatuses = prev
    ? Array.from(new Set([...prev.targetStatuses, ...targetStatuses]))
    : targetStatuses;
  const edgeMeta: DirectedEdgeMeta = {
    triggerTaskId,
    victimTaskId,
    trigger: prev ? mergeConsequenceTrigger(prev.trigger, trigger) : trigger,
    targetStatuses: mergedStatuses,
  };
  targetMap.set(key, edgeMeta);
  return edgeMeta;
}

function buildDirectedConsequenceMaps(taskIndex: BuiltTaskIndex): {
  failsByTrigger: Map<string, Map<string, DirectedEdgeMeta>>;
  failsWhenByVictim: Map<string, Map<string, DirectedEdgeMeta>>;
} {
  // In EFT/SPT, victimTask.failRules with category TaskConsequence/QuestConsequence and
  // targetTaskId === triggerTask means: victimTask FAILS WHEN triggerTask reaches targetStatuses
  // (i.e., triggerTask --Fails--> victimTask, and victimTask --FailsWhen--> triggerTask).
  const failsByTrigger = new Map<string, Map<string, DirectedEdgeMeta>>();
  const failsWhenByVictim = new Map<string, Map<string, DirectedEdgeMeta>>();
  const incomingByTarget = getIncomingFailRulesByTargetTaskId(taskIndex);

  for (const [triggerTaskId, entries] of incomingByTarget.entries()) {
    if (!taskIndex.taskById.has(triggerTaskId)) {
      continue;
    }
    for (const { victimTaskId, rule } of entries) {
      let outMap = failsByTrigger.get(triggerTaskId);
      if (!outMap) {
        outMap = new Map();
        failsByTrigger.set(triggerTaskId, outMap);
      }
      const edgeMeta = mergeDirectedEdgeMeta(
        outMap,
        victimTaskId,
        triggerTaskId,
        victimTaskId,
        rule
      );

      let inMap = failsWhenByVictim.get(victimTaskId);
      if (!inMap) {
        inMap = new Map();
        failsWhenByVictim.set(victimTaskId, inMap);
      }
      inMap.set(triggerTaskId, edgeMeta);
    }
  }

  return { failsByTrigger, failsWhenByVictim };
}

export function getDirectedTaskConsequences(
  taskId: string,
  taskIndex: BuiltTaskIndex
): {
  fails: DirectedTaskConsequence[];
  failsWhen: DirectedTaskConsequence[];
} {
  const selfTask = lookupMapCI(taskIndex.taskById, taskId);
  const canonicalTaskId = selfTask?.taskId ?? taskId;

  // Outgoing edges (tasks failed by `taskId`) read directly from the O(1) reverse index.
  const outByVictim = new Map<string, DirectedEdgeMeta>();
  if (selfTask) {
    const incoming = lookupMapCI(getIncomingFailRulesByTargetTaskId(taskIndex), canonicalTaskId);
    for (const { victimTaskId, rule } of incoming ?? []) {
      if (victimTaskId === canonicalTaskId) continue;
      mergeDirectedEdgeMeta(outByVictim, victimTaskId, canonicalTaskId, victimTaskId, rule);
    }
  }

  // Incoming edges (tasks that fail `taskId`) read directly from `selfTask.failRules`.
  const inByTrigger = new Map<string, DirectedEdgeMeta>();
  for (const rule of selfTask?.failRules ?? []) {
    const cat = rule.category.trim().toLowerCase();
    if (cat !== "questconsequence" && cat !== "taskconsequence") continue;
    const triggerTaskId = rule.targetTaskId?.trim();
    if (
      !triggerTaskId ||
      triggerTaskId === canonicalTaskId ||
      !lookupMapCI(taskIndex.taskById, triggerTaskId)
    ) {
      continue;
    }
    mergeDirectedEdgeMeta(inByTrigger, triggerTaskId, triggerTaskId, canonicalTaskId, rule);
  }

  const toConsequenceList = (
    edges: Iterable<DirectedEdgeMeta>,
    pickOtherId: (e: DirectedEdgeMeta) => string
  ): DirectedTaskConsequence[] => {
    const out: DirectedTaskConsequence[] = [];
    for (const edge of edges) {
      const otherId = pickOtherId(edge);
      const otherTask = lookupMapCI(taskIndex.taskById, otherId);
      if (!otherTask) continue;
      out.push({
        taskId: otherId,
        title: getTaskDisplayTitle(otherTask),
        traderId: otherTask.traderId,
        traderName:
          lookupMapCI(taskIndex.traderById, otherTask.traderId)?.name ?? otherTask.traderId,
        trigger: edge.trigger,
        targetStatuses: edge.targetStatuses,
      });
    }
    out.sort((a, b) => a.traderName.localeCompare(b.traderName) || a.title.localeCompare(b.title));
    return out;
  };

  return {
    fails: toConsequenceList(outByVictim.values(), (e) => e.victimTaskId),
    failsWhen: toConsequenceList(inByTrigger.values(), (e) => e.triggerTaskId),
  };
}

export function buildChoiceForkMap(
  taskIndex: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  traderStatusById: ReadonlyMap<string, TaskStatusTraderInfoDto>
): Map<string, ChoiceForkGroup> {
  const { failsByTrigger, failsWhenByVictim } = buildDirectedConsequenceMaps(taskIndex);
  const optionCache = new Map<string, ChoiceForkOption>();

  const buildOptionForTask = (q: TaskBranchDto): ChoiceForkOption => {
    const cached = optionCache.get(q.taskId);
    if (cached) return cached;

    const traderMeta = lookupMapCI(taskIndex.traderById, q.traderId);
    const traderName = traderMeta?.name ?? q.traderId;
    const traderColor = lookupMapCI(taskIndex.traderColorById, q.traderId) ?? "#64748b";

    // Direct victims failed ONLY by accepting/completing `q` (never transitive neighbors!).
    const directVictimEdges = Array.from(failsByTrigger.get(q.taskId)?.values() ?? []);
    const failsConsequences: DirectedTaskConsequence[] = [];
    for (const edge of directVictimEdges) {
      const victim = lookupMapCI(taskIndex.taskById, edge.victimTaskId);
      if (!victim) continue;
      failsConsequences.push({
        taskId: victim.taskId,
        title: getTaskDisplayTitle(victim),
        traderId: victim.traderId,
        traderName: lookupMapCI(taskIndex.traderById, victim.traderId)?.name ?? victim.traderId,
        trigger: edge.trigger,
        targetStatuses: edge.targetStatuses,
      });
    }
    failsConsequences.sort(
      (a, b) => a.traderName.localeCompare(b.traderName) || a.title.localeCompare(b.title)
    );

    const directTriggerEdges = Array.from(failsWhenByVictim.get(q.taskId)?.values() ?? []);
    const failsWhenConsequences: DirectedTaskConsequence[] = [];
    for (const edge of directTriggerEdges) {
      const triggerTask = lookupMapCI(taskIndex.taskById, edge.triggerTaskId);
      if (!triggerTask) continue;
      failsWhenConsequences.push({
        taskId: triggerTask.taskId,
        title: getTaskDisplayTitle(triggerTask),
        traderId: triggerTask.traderId,
        traderName:
          lookupMapCI(taskIndex.traderById, triggerTask.traderId)?.name ?? triggerTask.traderId,
        trigger: edge.trigger,
        targetStatuses: edge.targetStatuses,
      });
    }
    failsWhenConsequences.sort(
      (a, b) => a.traderName.localeCompare(b.traderName) || a.title.localeCompare(b.title)
    );

    // Sum all signed standing changes (+ and -) and TraderStandingReset across `q.rewards`
    // AND `victim.failRewards` for all rivals directly failed by choosing `q`.
    const combinedRewardEntries: ScopedStandingRewardEntry[] = [];
    for (const reward of q.rewards ?? []) {
      combinedRewardEntries.push({
        reward,
        defaultTraderId: q.traderId,
        source: "reward",
      });
    }
    for (const edge of directVictimEdges) {
      const victim = taskIndex.taskById.get(edge.victimTaskId);
      if (!victim) continue;
      const victimStatus = getTaskStatus(victim.taskId, statusMaps);
      if (isTaskFailedStatus(victimStatus) || victimStatus === TaskStatus.Success) {
        continue;
      }
      for (const failReward of victim.failRewards ?? []) {
        combinedRewardEntries.push({
          reward: failReward,
          defaultTraderId: victim.traderId,
          source: "fail",
        });
      }
    }

    const projections = projectTraderStandingsFromRewards(combinedRewardEntries, traderStatusById);
    const standingDeltas: ChoiceForkStandingDelta[] = [];
    for (const [tid, proj] of projections.entries()) {
      const currentStanding = lookupMapCI(traderStatusById, tid)?.standing ?? 0;
      const netDelta =
        proj.resetStanding !== null
          ? roundStanding(proj.resetStanding + proj.signedDeltaSum - currentStanding)
          : roundStanding(proj.signedDeltaSum);
      if (netDelta !== 0 || proj.resetStanding !== null) {
        standingDeltas.push({
          traderId: tid,
          traderName: lookupMapCI(taskIndex.traderById, tid)?.name ?? tid,
          delta: netDelta,
        });
      }
    }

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

    const derankRisks = computeDerankWarningsFromProjections(
      projections,
      q.taskId,
      taskIndex,
      traderStatusById
    );

    const opt: ChoiceForkOption = {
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
      failsTaskIds: failsConsequences.map((c) => c.taskId),
      failsConsequences,
      failsWhenConsequences,
    };
    optionCache.set(q.taskId, opt);
    return opt;
  };

  const forkGroupByCanonicalKey = new Map<string, ChoiceForkGroup>();
  const forkByTaskId = new Map<string, ChoiceForkGroup>();

  for (const [triggerId, directVictimsMap] of failsByTrigger.entries()) {
    if (directVictimsMap.size === 0) continue;
    const forkMemberSet = new Set<string>([triggerId, ...directVictimsMap.keys()]);

    // Include a direct rival R that fails `triggerId` ONLY if R also directly fails every other
    // member of `forkMemberSet` (completing a true mutual clique, never pulling in 2-hop C -> B -> A!).
    for (const rivalId of failsWhenByVictim.get(triggerId)?.keys() ?? []) {
      if (forkMemberSet.has(rivalId)) continue;
      const rivalFails = failsByTrigger.get(rivalId);
      if (!rivalFails) continue;
      let failsEveryMember = true;
      for (const memberId of forkMemberSet) {
        if (!rivalFails.has(memberId)) {
          failsEveryMember = false;
          break;
        }
      }
      if (failsEveryMember) {
        forkMemberSet.add(rivalId);
      }
    }

    if (forkMemberSet.size < 2) continue;

    const rawForkTasks = Array.from(forkMemberSet)
      .map((id) => taskIndex.taskById.get(id))
      .filter((q): q is TaskBranchDto => q !== undefined)
      .sort((a, b) => {
        const ordA = taskIndex.traderById.get(a.traderId)?.order ?? 999;
        const ordB = taskIndex.traderById.get(b.traderId)?.order ?? 999;
        if (ordA !== ordB) return ordA - ordB;
        return getTaskDisplayTitle(a).localeCompare(getTaskDisplayTitle(b));
      });

    // Collapse duplicate BTR family variants (e.g. two internal "The Price of Independence" IDs)
    // so choice comparisons show one representative card per logical option.
    const seenFamilyOrKey = new Set<string>();
    const forkTasks: TaskBranchDto[] = [];
    for (const q of rawForkTasks) {
      const fam = taskIndex.btrFamilyByTaskId.get(q.taskId);
      const dedupeKey = fam
        ? `btr::${fam.familyKey}`
        : `title::${q.traderId.toLowerCase()}::${getTaskDisplayTitle(q).trim().toLowerCase()}`;
      if (seenFamilyOrKey.has(dedupeKey)) continue;
      seenFamilyOrKey.add(dedupeKey);
      forkTasks.push(q);
    }

    if (forkTasks.length < 2) continue;

    const sortedKey = [...forkTasks.map((q) => q.taskId)].sort().join("::");
    let group = forkGroupByCanonicalKey.get(sortedKey);
    if (!group) {
      const taskIds = forkTasks.map((q) => q.taskId);
      group = {
        forkId: sortedKey,
        taskIds,
        options: forkTasks.map(buildOptionForTask),
      };
      forkGroupByCanonicalKey.set(sortedKey, group);
    }

    forkByTaskId.set(triggerId, group);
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

  const nowSec = input.nowSec ?? input.nowUnix;
  for (const rq of input.repeatableTasks ?? []) {
    if (!rq.taskId || countedIds.has(rq.taskId)) continue;
    if (isRepeatableTaskExpired(rq, nowSec)) continue;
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
  const fleaLevel = input.taskIndex.fleaMarketMinLevel ?? 15;

  if (fleaLevel > currentLevel && fleaLevel <= table.length && projectedActiveLevel >= fleaLevel) {
    milestones.push({
      id: "flea-market",
      kind: "flea_market",
      label: "Flea Market",
      level: fleaLevel,
      scope: projectedReadyLevel >= fleaLevel ? "ready" : "active",
      levelMet: true,
      standingMet: true,
      salesMet: true,
      isUnlocked: true,
    });
  }

  for (const trader of input.taskIndex.traders) {
    const traderInfo = lookupMapCI(input.traderStatusById, trader.traderId);
    for (const threshold of trader.loyaltyThresholds ?? []) {
      if (threshold.loyaltyLevel <= 1) continue;
      if (threshold.minLevel > currentLevel && threshold.minLevel <= projectedActiveLevel) {
        const scope = threshold.minLevel <= projectedReadyLevel ? "ready" : "active";
        const projectedLevelForScope =
          scope === "ready" ? projectedReadyLevel : projectedActiveLevel;
        const levelMet = projectedLevelForScope >= threshold.minLevel;
        const standingMet = traderInfo
          ? traderInfo.standing >= threshold.minStanding - STANDING_EPSILON
          : true;
        const salesMet = traderInfo
          ? traderInfo.salesSum >= threshold.minSalesSum - STANDING_EPSILON
          : true;
        const isUnlocked = levelMet && standingMet && salesMet;

        milestones.push({
          id: `trader:${trader.traderId}:ll${threshold.loyaltyLevel}`,
          kind: "trader_loyalty",
          label: `${trader.name} LL${threshold.loyaltyLevel}`,
          level: threshold.minLevel,
          traderId: trader.traderId,
          traderName: trader.name,
          loyaltyLevel: threshold.loyaltyLevel,
          scope,
          levelMet,
          standingMet,
          salesMet,
          isUnlocked,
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

interface PrerequisiteEdgeInfo {
  sourceTaskId: string;
  availableAfterSeconds: number;
  availableAfterSecondsMax: number | null;
  trigger: string;
  targetStatuses: number[] | null;
}

function getTaskPrerequisiteEdges(
  task: TaskBranchDto,
  taskIndex: BuiltTaskIndex
): PrerequisiteEdgeInfo[] {
  const bySource = new Map<string, PrerequisiteEdgeInfo>();
  for (const link of task.unlockedBy ?? []) {
    if (!link.sourceTaskId || !taskIndex.taskById.has(link.sourceTaskId)) continue;
    const delay =
      typeof link.availableAfterSeconds === "number" &&
      Number.isFinite(link.availableAfterSeconds) &&
      link.availableAfterSeconds > 0
        ? link.availableAfterSeconds
        : 0;
    const delayMax =
      typeof link.availableAfterSecondsMax === "number" &&
      Number.isFinite(link.availableAfterSecondsMax) &&
      link.availableAfterSecondsMax > 0
        ? link.availableAfterSecondsMax
        : null;
    const prev = bySource.get(link.sourceTaskId);
    if (!prev) {
      bySource.set(link.sourceTaskId, {
        sourceTaskId: link.sourceTaskId,
        availableAfterSeconds: delay,
        availableAfterSecondsMax: delayMax,
        trigger: link.trigger || "OnComplete",
        targetStatuses: link.targetStatuses ?? null,
      });
    } else {
      if (delay > prev.availableAfterSeconds) {
        prev.availableAfterSeconds = delay;
      }
      if (delayMax !== null && (prev.availableAfterSecondsMax ?? 0) < delayMax) {
        prev.availableAfterSecondsMax = delayMax;
      }
    }
  }
  for (const pid of task.prerequisiteTaskIds ?? []) {
    if (pid && taskIndex.taskById.has(pid) && !bySource.has(pid)) {
      const srcTask = taskIndex.taskById.get(pid);
      const reverseLink = (srcTask?.leadsTo ?? []).find((l) => l.targetTaskId === task.taskId);
      const startReq = (task.startRequirements ?? []).find((r) => r.taskId === pid);
      const rawDelay =
        reverseLink?.availableAfterSeconds ?? startReq?.availableAfterSecondsMin ?? 0;
      const delay =
        typeof rawDelay === "number" && Number.isFinite(rawDelay) && rawDelay > 0 ? rawDelay : 0;
      const rawMax =
        reverseLink?.availableAfterSecondsMax ?? startReq?.availableAfterSecondsMax ?? null;
      const delayMax =
        typeof rawMax === "number" && Number.isFinite(rawMax) && rawMax > 0 ? rawMax : null;

      bySource.set(pid, {
        sourceTaskId: pid,
        availableAfterSeconds: delay,
        availableAfterSecondsMax: delayMax,
        trigger: reverseLink?.trigger || "OnComplete",
        targetStatuses: reverseLink?.targetStatuses ?? startReq?.statuses ?? null,
      });
    }
  }
  return Array.from(bySource.values());
}

export function computeKappaRemainingTaskIds(
  taskIndex: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined
): Set<string> {
  if (taskIndex.kappaRequiredIds.size === 0) {
    return new Set();
  }

  let seedTargets: string[];
  if (taskIndex.taskById.has(taskIndex.collectorTaskId)) {
    seedTargets = [taskIndex.collectorTaskId];
  } else {
    const kappaSet = taskIndex.kappaRequiredIds;
    const hasDownstreamInKappa = new Set<string>();
    for (const tid of kappaSet) {
      const task = taskIndex.taskById.get(tid);
      if (!task) continue;
      for (const edge of getTaskPrerequisiteEdges(task, taskIndex)) {
        if (kappaSet.has(edge.sourceTaskId)) {
          hasDownstreamInKappa.add(edge.sourceTaskId);
        }
      }
    }
    const sinks = Array.from(kappaSet).filter((tid) => !hasDownstreamInKappa.has(tid));
    seedTargets = sinks.length > 0 ? sinks : Array.from(kappaSet);
  }

  const reachableRemaining = collectRemainingPrerequisiteNodes(seedTargets, taskIndex, statusMaps);
  const result = new Set<string>();
  for (const tid of reachableRemaining) {
    if (taskIndex.kappaRequiredIds.has(tid)) {
      result.add(tid);
    }
  }
  return result;
}

export function computeKappaRemainingTasks(
  taskIndex: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined
): TaskBranchDto[] {
  const remainingIds = computeKappaRemainingTaskIds(taskIndex, statusMaps);
  if (remainingIds.size === 0) {
    return [];
  }
  return taskIndex.allTasks.filter((task) => remainingIds.has(task.taskId));
}

export function isKappaPrerequisiteRemaining(
  taskId: string,
  taskIndex: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined
): boolean {
  if (!taskId || !taskIndex.kappaRequiredIds.has(taskId)) {
    return false;
  }
  return computeKappaRemainingTaskIds(taskIndex, statusMaps).has(taskId);
}

export interface KappaTraderRequirement {
  traderId: string;
  traderName: string;
  kind: "loyalty" | "standing";
  compareMethod: string;
  requiredValue: number;
  currentValue: number;
  isMet: boolean;
}

export interface KappaCollectorItemEntry {
  objectiveId: string;
  tpl: string;
  label: string;
  required: number;
  handedIn: number;
  ownedFir: number;
  isComplete: boolean;
  isReady: boolean;
}

export interface KappaCollectorItemsSummary {
  total: number;
  completed: number;
  ownedFir: number;
  readyOrCompleted: number;
  entries?: KappaCollectorItemEntry[];
}

export interface KappaReadinessSummary {
  collectorTaskId: string;
  collectorCompleted: boolean;
  isModernCollector: boolean;
  levelRequired: number | null;
  playerLevel: number;
  levelMet: boolean;
  traderRequirements: KappaTraderRequirement[];
  remainingTaskIds: Set<string>;
  totalTaskCount: number;
  completedTaskCount: number;
  collectorItems: KappaCollectorItemsSummary;
  totalCriteriaMet: number;
  totalCriteria: number;
  progressPercent: number;
}

export type KappaInventoryInput =
  | ReadonlyMap<string, { total: number; fir: number } | number>
  | readonly RequiredItemInventoryStackDto[]
  | null
  | undefined;

const COLLECTOR_HANDOVER_TYPES = new Set([
  "handoveritem",
  "handover",
  "itemhandover",
  "itemdelivery",
]);

function buildFirCountByTpl(inventoryByTpl: KappaInventoryInput): Map<string, number> {
  const firByTpl = new Map<string, number>();
  if (!inventoryByTpl) {
    return firByTpl;
  }
  if (Array.isArray(inventoryByTpl)) {
    for (const stack of inventoryByTpl as readonly RequiredItemInventoryStackDto[]) {
      const tpl = stack.templateId?.trim().toLowerCase();
      if (!tpl || !stack.foundInRaid || stack.count <= 0) continue;
      firByTpl.set(tpl, (firByTpl.get(tpl) ?? 0) + stack.count);
    }
    return firByTpl;
  }
  for (const [rawTpl, val] of (
    inventoryByTpl as ReadonlyMap<string, { total: number; fir: number } | number>
  ).entries()) {
    const tpl = rawTpl.trim().toLowerCase();
    if (!tpl) continue;
    const firCount = typeof val === "number" ? val : (val?.fir ?? val?.total ?? 0);
    if (Number.isFinite(firCount) && firCount > 0) {
      firByTpl.set(tpl, (firByTpl.get(tpl) ?? 0) + firCount);
    }
  }
  return firByTpl;
}

/**
 * Evaluates Collector / Kappa readiness across both legacy and EFT 1.0 schemas.
 * In EFT 1.0, Collector shifted from a pure task-chain unlock to also requiring
 * explicit trader loyalty/standing gates (e.g. Fence rep) plus PMC level and FIR
 * handover items. When trader requirements are present (`isModernCollector`),
 * progress combines tasks, trader gates, and level into one unified denominator.
 */
export function computeKappaReadiness(
  taskIndex: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  traderStatusById?: ReadonlyMap<string, TaskStatusTraderInfoDto> | null,
  playerLevel = 1,
  inventoryByTpl?: KappaInventoryInput
): KappaReadinessSummary {
  const collectorTaskId = taskIndex.collectorTaskId;
  const collector = lookupMapCI(taskIndex.taskById, collectorTaskId) ?? null;
  const collectorCompleted =
    collector !== null && getTaskStatus(collectorTaskId, statusMaps) === TaskStatus.Success;

  const remainingTaskIds = computeKappaRemainingTaskIds(taskIndex, statusMaps);
  const totalTaskCount = taskIndex.kappaRequiredIds.size;
  const completedTaskCount = Math.max(0, totalTaskCount - remainingTaskIds.size);

  let levelRequired: number | null =
    collector && typeof collector.minLevel === "number" && collector.minLevel > 0
      ? collector.minLevel
      : null;
  let levelCompareMethod = ">=";

  const traderReqByKey = new Map<string, KappaTraderRequirement>();
  for (const req of collector?.startRequirements ?? []) {
    const kindLower = req.kind.trim().toLowerCase();
    if (kindLower === "level" && typeof req.value === "number" && Number.isFinite(req.value)) {
      if (levelRequired === null || req.value > levelRequired) {
        levelRequired = req.value;
        levelCompareMethod = req.compareMethod ?? ">=";
      }
      continue;
    }
    if (
      (kindLower === "traderloyalty" || kindLower === "traderstanding") &&
      typeof req.value === "number" &&
      Number.isFinite(req.value)
    ) {
      const traderId = req.traderId?.trim() || req.targetId?.trim() || "";
      if (!traderId) continue;
      const reqKind: "loyalty" | "standing" =
        kindLower === "traderloyalty" ? "loyalty" : "standing";
      const traderInfo = lookupMapCI(traderStatusById, traderId);
      const currentValue =
        reqKind === "loyalty" ? (traderInfo?.loyaltyLevel ?? 0) : (traderInfo?.standing ?? 0);
      const compareMethod = req.compareMethod ?? ">=";
      const isMet =
        collectorCompleted || isNumericRequirementMet(currentValue, compareMethod, req.value);
      const traderName =
        lookupMapCI(taskIndex.traderById, traderId)?.name ?? req.label?.trim() ?? traderId;
      const key = `${traderId.toLowerCase()}|${reqKind}`;
      const existing = traderReqByKey.get(key);
      if (!existing || req.value > existing.requiredValue) {
        traderReqByKey.set(key, {
          traderId,
          traderName,
          kind: reqKind,
          compareMethod,
          requiredValue: req.value,
          currentValue,
          isMet,
        });
      }
    }
  }

  const traderRequirements = Array.from(traderReqByKey.values()).sort((a, b) => {
    if (a.kind !== b.kind) return a.kind === "loyalty" ? -1 : 1;
    const ordA = taskIndex.traderById.get(a.traderId)?.order ?? 999;
    const ordB = taskIndex.traderById.get(b.traderId)?.order ?? 999;
    if (ordA !== ordB) return ordA - ordB;
    return a.traderName.localeCompare(b.traderName);
  });

  const isModernCollector = traderRequirements.length > 0;
  const effectivePlayerLevel = Math.max(1, playerLevel || 1);
  const levelMet =
    collectorCompleted ||
    levelRequired === null ||
    isNumericRequirementMet(effectivePlayerLevel, levelCompareMethod, levelRequired);

  // Compute Collector FIR handover items summary
  let itemsTotal = 0;
  let itemsCompleted = 0;
  let itemsOwnedFir = 0;
  const itemEntries: KappaCollectorItemEntry[] = [];

  if (collector) {
    const flat =
      taskIndex.flattenedObjectivesByTaskId.get(collector.taskId) ??
      flattenObjectives(collector.objectives);
    const trackable = getTrackableObjectives(flat);
    const handoverObjs = trackable.filter(
      (obj) =>
        COLLECTOR_HANDOVER_TYPES.has((obj.taskType ?? "").trim().toLowerCase()) &&
        (obj.requiredItems?.length ?? 0) > 0
    );
    const itemObjs =
      handoverObjs.length > 0
        ? handoverObjs
        : trackable.filter((obj) => (obj.requiredItems ?? []).some((req) => req.foundInRaid));

    const firRemainingByTpl = buildFirCountByTpl(inventoryByTpl);
    const completedConds = statusMaps?.completedConditionIdsByTaskId.get(collector.taskId);

    for (const obj of itemObjs) {
      const reqs = obj.requiredItems ?? [];
      if (reqs.length === 0) continue;
      const qty = Math.max(
        1,
        reqs.reduce((sum, r) => sum + Math.max(1, r.quantity || 1), 0)
      );
      itemsTotal += qty;

      const primaryReq = reqs[0];
      const primaryTpl = primaryReq?.targetItemTpls?.[0]?.trim() ?? "";
      const primaryLabel =
        primaryReq?.targetItemLabels?.[0]?.trim() ||
        obj.conditionText?.trim() ||
        primaryTpl ||
        obj.objectiveId;

      const liveObj = statusMaps?.objectiveById.get(obj.objectiveId);
      const isObjDone =
        collectorCompleted ||
        liveObj?.state === ObjectiveProgressState.Complete ||
        (Boolean(obj.conditionId) && Boolean(completedConds?.has(obj.conditionId)));

      if (isObjDone) {
        itemsCompleted += qty;
        itemEntries.push({
          objectiveId: obj.objectiveId,
          tpl: primaryTpl,
          label: primaryLabel,
          required: qty,
          handedIn: qty,
          ownedFir: 0,
          isComplete: true,
          isReady: true,
        });
        continue;
      }

      const partialDone = Math.min(
        qty,
        Math.max(0, liveObj?.quantity?.current ?? liveObj?.progress?.current ?? 0)
      );
      itemsCompleted += partialDone;
      let stillNeeded = Math.max(0, qty - partialDone);
      let coveredForObj = 0;

      for (const req of reqs) {
        if (stillNeeded <= 0) break;
        const reqQty = Math.min(stillNeeded, Math.max(1, req.quantity || 1));
        let coveredForReq = 0;
        for (const rawTpl of req.targetItemTpls ?? []) {
          if (coveredForReq >= reqQty) break;
          const tpl = rawTpl.trim().toLowerCase();
          if (!tpl) continue;
          const avail = firRemainingByTpl.get(tpl) ?? 0;
          if (avail <= 0) continue;
          const take = Math.min(avail, reqQty - coveredForReq);
          coveredForReq += take;
          firRemainingByTpl.set(tpl, avail - take);
        }
        itemsOwnedFir += coveredForReq;
        coveredForObj += coveredForReq;
        stillNeeded -= coveredForReq;
      }

      itemEntries.push({
        objectiveId: obj.objectiveId,
        tpl: primaryTpl,
        label: primaryLabel,
        required: qty,
        handedIn: partialDone,
        ownedFir: coveredForObj,
        isComplete: false,
        isReady: partialDone + coveredForObj >= qty,
      });
    }
  }

  itemEntries.sort((a, b) => a.label.localeCompare(b.label));

  const collectorItems: KappaCollectorItemsSummary = {
    total: itemsTotal,
    completed: itemsCompleted,
    ownedFir: itemsOwnedFir,
    readyOrCompleted: Math.min(itemsTotal, itemsCompleted + itemsOwnedFir),
    entries: itemEntries,
  };

  let totalCriteria: number;
  let totalCriteriaMet: number;

  if (isModernCollector) {
    const hasLevelCriterion = levelRequired !== null && levelRequired > 0;
    const metTraderCount = traderRequirements.filter((tr) => tr.isMet).length;
    totalCriteria = totalTaskCount + traderRequirements.length + (hasLevelCriterion ? 1 : 0);
    totalCriteriaMet = collectorCompleted
      ? totalCriteria
      : completedTaskCount + metTraderCount + (hasLevelCriterion && levelMet ? 1 : 0);
  } else {
    totalCriteria = totalTaskCount;
    totalCriteriaMet = completedTaskCount;
  }

  const progressPercent =
    totalCriteria > 0
      ? Math.max(0, Math.min(100, Math.round((totalCriteriaMet / totalCriteria) * 100)))
      : 0;

  return {
    collectorTaskId,
    collectorCompleted,
    isModernCollector,
    levelRequired,
    playerLevel: effectivePlayerLevel,
    levelMet,
    traderRequirements,
    remainingTaskIds,
    totalTaskCount,
    completedTaskCount,
    collectorItems,
    totalCriteriaMet,
    totalCriteria,
    progressPercent,
  };
}

function collectRemainingPrerequisiteNodes(
  targetTaskIds: readonly string[],
  taskIndex: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined
): Set<string> {
  const remaining = new Set<string>();
  const stack: string[] = [];

  for (const id of targetTaskIds) {
    if (!id || !taskIndex.taskById.has(id) || remaining.has(id)) continue;
    if (getTaskStatus(id, statusMaps) === TaskStatus.Success) continue;
    remaining.add(id);
    stack.push(id);
  }

  while (stack.length > 0) {
    const currId = stack.pop();
    if (!currId) continue;
    const task = taskIndex.taskById.get(currId);
    if (!task) continue;

    const currStatus = getTaskStatus(currId, statusMaps);
    if (
      currStatus === TaskStatus.AvailableForStart ||
      currStatus === TaskStatus.Started ||
      currStatus === TaskStatus.AvailableForFinish ||
      currStatus === TaskStatus.Success
    ) {
      continue;
    }

    for (const edge of getTaskPrerequisiteEdges(task, taskIndex)) {
      if (isTaskLinkSatisfied(edge, statusMaps, task)) {
        continue;
      }
      if (!remaining.has(edge.sourceTaskId)) {
        remaining.add(edge.sourceTaskId);
        stack.push(edge.sourceTaskId);
      }
    }
  }

  return remaining;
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
      return currentValue >= requiredValue - STANDING_EPSILON;
    case ">":
      return currentValue > requiredValue;
    case "<=":
      return currentValue <= requiredValue + STANDING_EPSILON;
    case "<":
      return currentValue < requiredValue;
    case "==":
    case "=":
      return Math.abs(currentValue - requiredValue) < STANDING_EPSILON;
    default:
      return currentValue >= requiredValue - STANDING_EPSILON;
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

/**
 * Computes the remaining level, trader loyalty/standing, and critical-path
 * time-gate cost to reach one or more target tasks.
 * Uses topological (Kahn) longest-path DP over uncompleted prerequisites so
 * parallel time-gated branches overlap rather than summing linearly, while
 * preserving min/max delay bounds for randomized cooldown gates.
 */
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
  const uncompletedIds = collectRemainingPrerequisiteNodes(validTargets, taskIndex, statusMaps);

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
  const outgoing = new Map<
    string,
    Array<{ targetId: string; edgeDelay: number; edgeDelayMax: number }>
  >();
  const incoming = new Map<
    string,
    Array<{ sourceId: string; edgeDelay: number; edgeDelayMax: number }>
  >();
  const maxIncomingEdgeDelayByTask = new Map<string, { min: number; max: number | null }>();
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
        const traderInfo = lookupMapCI(traderStatusById, req.traderId);
        const reqKind: "loyalty" | "standing" = kind === "traderloyalty" ? "loyalty" : "standing";
        if (reqKind === "loyalty") {
          const cmp = (req.compareMethod ?? ">=").trim();
          const effectiveLl = cmp === ">" ? Math.floor(req.value) + 1 : Math.ceil(req.value);
          if (effectiveLl > 1 && cmp !== "<" && cmp !== "<=") {
            const reqTraderMeta = lookupMapCI(taskIndex.traderById, req.traderId);
            const llThreshold = reqTraderMeta?.loyaltyThresholds
              ? resolveLoyaltyThresholdForLevel(reqTraderMeta.loyaltyThresholds, effectiveLl)
              : undefined;
            if (llThreshold && llThreshold.minLevel > maxMinLevel) {
              maxMinLevel = llThreshold.minLevel;
            }
          }
        }
        const currentValue =
          reqKind === "loyalty" ? (traderInfo?.loyaltyLevel ?? 0) : (traderInfo?.standing ?? 0);
        if (!isNumericRequirementMet(currentValue, req.compareMethod, req.value)) {
          const key = `${req.traderId.trim().toLowerCase()}|${reqKind}`;
          let acc = unmetMap.get(key);
          if (!acc) {
            acc = {
              traderId: req.traderId,
              traderName: lookupMapCI(taskIndex.traderById, req.traderId)?.name ?? req.traderId,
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

    if (task.questPool && task.questPool.loyaltyLevel > 1) {
      const poolTraderId = (task.questPool.traderId || task.traderId || "").trim();
      const requiredLl = task.questPool.loyaltyLevel;
      if (poolTraderId) {
        const traderMeta = lookupMapCI(taskIndex.traderById, poolTraderId);
        const threshold = traderMeta?.loyaltyThresholds
          ? resolveLoyaltyThresholdForLevel(traderMeta.loyaltyThresholds, requiredLl)
          : undefined;
        if (threshold && threshold.minLevel > maxMinLevel) {
          maxMinLevel = threshold.minLevel;
        }
        const traderInfo = lookupMapCI(traderStatusById, poolTraderId);
        const currentLl = traderInfo?.loyaltyLevel ?? 1;
        if (currentLl < requiredLl) {
          const key = `${poolTraderId.toLowerCase()}|loyalty`;
          let acc = unmetMap.get(key);
          if (!acc) {
            acc = {
              traderId: poolTraderId,
              traderName: traderMeta?.name ?? poolTraderId,
              kind: "loyalty",
              requiredValue: requiredLl,
              currentValue: currentLl,
              compareMethod: ">=",
              taskIds: new Set(),
            };
            unmetMap.set(key, acc);
          } else if (requiredLl > acc.requiredValue) {
            acc.requiredValue = requiredLl;
          }
          acc.taskIds.add(tid);
        }
      }
    }

    const targetStatus = getTaskStatus(tid, statusMaps);
    const targetStillTimeGated =
      targetStatus === TaskStatus.Locked || targetStatus === TaskStatus.AvailableAfter;

    for (const edge of getTaskPrerequisiteEdges(task, taskIndex)) {
      if (!uncompletedIds.has(edge.sourceTaskId) || edge.sourceTaskId === tid) {
        continue;
      }
      if (isTaskLinkSatisfied(edge, statusMaps, task)) {
        continue;
      }
      const effectiveEdgeDelay = targetStillTimeGated ? edge.availableAfterSeconds : 0;
      const effectiveEdgeDelayMax = targetStillTimeGated
        ? Math.max(effectiveEdgeDelay, edge.availableAfterSecondsMax ?? 0)
        : 0;
      if (targetStillTimeGated && (effectiveEdgeDelay > 0 || effectiveEdgeDelayMax > 0)) {
        const prevMax = maxIncomingEdgeDelayByTask.get(tid);
        const candidateMax =
          edge.availableAfterSecondsMax != null && edge.availableAfterSecondsMax > 0
            ? edge.availableAfterSecondsMax
            : null;
        if (!prevMax) {
          maxIncomingEdgeDelayByTask.set(tid, { min: effectiveEdgeDelay, max: candidateMax });
        } else {
          if (effectiveEdgeDelay > prevMax.min) prevMax.min = effectiveEdgeDelay;
          if (candidateMax !== null && (prevMax.max ?? 0) < candidateMax) {
            prevMax.max = candidateMax;
          }
        }
      }
      outgoing.get(edge.sourceTaskId)?.push({
        targetId: tid,
        edgeDelay: effectiveEdgeDelay,
        edgeDelayMax: effectiveEdgeDelayMax,
      });
      incoming.get(tid)?.push({
        sourceId: edge.sourceTaskId,
        edgeDelay: effectiveEdgeDelay,
        edgeDelayMax: effectiveEdgeDelayMax,
      });
      inDegree.set(tid, (inDegree.get(tid) ?? 0) + 1);
    }
  }

  const nowMs = nowUnixSeconds !== undefined ? nowUnixSeconds * 1000 : Date.now();

  const getNodeIntrinsicDelayRange = (
    tid: string
  ): { min: number; max: number; explicitMax: number | null; isLive: boolean } => {
    const task = taskIndex.taskById.get(tid);
    if (!task) return { min: 0, max: 0, explicitMax: null, isLive: false };
    const status = getTaskStatus(tid, statusMaps);
    if (status === TaskStatus.AvailableAfter) {
      const unlockUnix = statusMaps?.availableAfterUnlockUnixByTaskId.get(tid);
      if (unlockUnix && unlockUnix > 0) {
        const live = getTaskUnlockRemainingSeconds(unlockUnix, nowMs);
        return { min: live, max: live, explicitMax: null, isLive: true };
      }
      const minD = Math.max(0, task.acceptDelaySecondsMin ?? 0);
      const rawMax =
        task.acceptDelaySecondsMax != null && task.acceptDelaySecondsMax > 0
          ? task.acceptDelaySecondsMax
          : null;
      return {
        min: minD,
        max: Math.max(minD, rawMax ?? 0),
        explicitMax: rawMax,
        isLive: false,
      };
    }
    if (status === TaskStatus.Locked) {
      const minD = Math.max(0, task.acceptDelaySecondsMin ?? 0);
      const rawMax =
        task.acceptDelaySecondsMax != null && task.acceptDelaySecondsMax > 0
          ? task.acceptDelaySecondsMax
          : null;
      return {
        min: minD,
        max: Math.max(minD, rawMax ?? 0),
        explicitMax: rawMax,
        isLive: false,
      };
    }
    return { min: 0, max: 0, explicitMax: null, isLive: false };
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
  const dpMax = new Map<string, number>();
  const rankInTopo = new Map<string, number>();
  for (let idx = 0; idx < topoOrder.length; idx++) {
    rankInTopo.set(topoOrder[idx], idx);
  }

  let criticalPathTimeGateSeconds = 0;
  let criticalPathTimeGateSecondsMax = 0;
  const timeGates: TargetPathTimeGateEntry[] = [];

  for (const tid of topoOrder) {
    const nodeRange = getNodeIntrinsicDelayRange(tid);
    const inEdges = incoming.get(tid) ?? [];
    const tRank = rankInTopo.get(tid) ?? 0;

    let bestPredecessorPath = 0;
    let bestPredecessorPathMax = 0;
    let hasForwardPredecessor = false;
    for (const edge of inEdges) {
      // Ignore back-edges from broken cycles
      if ((rankInTopo.get(edge.sourceId) ?? 0) >= tRank) continue;
      hasForwardPredecessor = true;
      const candidatePath = (dp.get(edge.sourceId) ?? 0) + edge.edgeDelay;
      if (candidatePath > bestPredecessorPath) {
        bestPredecessorPath = candidatePath;
      }
      const candidatePathMax = (dpMax.get(edge.sourceId) ?? 0) + edge.edgeDelayMax;
      if (candidatePathMax > bestPredecessorPathMax) {
        bestPredecessorPathMax = candidatePathMax;
      }
    }

    // In SPT, node.acceptDelaySecondsMin duplicates incoming edge.availableAfterSeconds;
    // take max(bestIncomingPath, nodeDelay) so incoming edge delay and node delay never double-count.
    const totalToNode = hasForwardPredecessor
      ? Math.max(bestPredecessorPath, nodeRange.min)
      : nodeRange.min;
    const totalToNodeMax = hasForwardPredecessor
      ? Math.max(bestPredecessorPathMax, nodeRange.max)
      : nodeRange.max;
    dp.set(tid, totalToNode);
    dpMax.set(tid, totalToNodeMax);
    if (totalToNode > criticalPathTimeGateSeconds) {
      criticalPathTimeGateSeconds = totalToNode;
    }
    if (totalToNodeMax > criticalPathTimeGateSecondsMax) {
      criticalPathTimeGateSecondsMax = totalToNodeMax;
    }

    const edgeDelayInfo = maxIncomingEdgeDelayByTask.get(tid);
    const entryMin = nodeRange.isLive
      ? nodeRange.min
      : Math.max(nodeRange.min, edgeDelayInfo?.min ?? 0);
    const rawExplicitMax = nodeRange.isLive
      ? null
      : Math.max(nodeRange.explicitMax ?? 0, edgeDelayInfo?.max ?? 0);
    const entryMax = rawExplicitMax !== null && rawExplicitMax > entryMin ? rawExplicitMax : null;
    if (entryMin > 0 || entryMax !== null) {
      const task = taskIndex.taskById.get(tid);
      if (task) {
        timeGates.push({
          taskId: tid,
          taskTitle: getTaskDisplayTitle(task),
          traderId: task.traderId,
          traderName: taskIndex.traderById.get(task.traderId)?.name ?? task.traderId,
          availableAfterSeconds: entryMin,
          availableAfterSecondsMax: entryMax,
          isLiveCountdown: nodeRange.isLive,
        });
      }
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
    criticalPathTimeGateSecondsMax: Math.max(
      criticalPathTimeGateSeconds,
      criticalPathTimeGateSecondsMax
    ),
    timeGates,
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
  taskIndex?: BuiltTaskIndex | null,
  options?: { includeHiddenLocked?: boolean }
): UnlockSearchEntry[] {
  if (!achievementsProgress?.achievements?.length) {
    return [];
  }

  const includeHiddenLocked = options?.includeHiddenLocked === true;
  const entries: UnlockSearchEntry[] = [];
  const achievementLabel = t(locale, "reward.achievement");

  for (const ach of achievementsProgress.achievements) {
    if (ach.hidden && !ach.isUnlocked && !includeHiddenLocked) {
      continue;
    }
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
        (targetTraderId ? lookupMapCI(taskIndex?.traderById, targetTraderId)?.name : null) ??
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
    includeHiddenLocked?: boolean;
  }
): UnlockSearchEntry[] {
  const entries: UnlockSearchEntry[] = [];

  for (const task of taskIndex.allTasks) {
    const taskTitle = getTaskDisplayTitle(task);
    const traderName = lookupMapCI(taskIndex.traderById, task.traderId)?.name ?? task.traderId;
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
        taskIndex,
        { includeHiddenLocked: options.includeHiddenLocked }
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
