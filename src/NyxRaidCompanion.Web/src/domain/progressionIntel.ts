import { t } from "../i18n";
import type {
  AchievementProgressResponseDto,
  QuestBranchDto,
  QuestRewardDto,
  QuestStatusTraderInfoDto,
  RepeatableQuestDto,
  TraderLoyaltyThresholdDto,
} from "../types/api";
import { QuestStatus } from "../types/api";
import {
  BTR_DRIVER_TRADER_ID,
  type BuiltQuestIndex,
  classifyEdgeTrigger,
  extractGunsmithQuests,
  extractMapIdsFromRef,
  flattenObjectives,
  getQuestDisplayTitle,
  getQuestStatus,
  isQuestActiveStatus,
  isQuestAvailableStatus,
  type LiveStatusMaps,
  normalizeMapBucketId,
} from "./questIndex";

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
  recoveryQuestIds: string[];
}

export interface ChoiceForkStandingDelta {
  traderId: string;
  traderName: string;
  delta: number;
}

export interface ChoiceForkOption {
  questId: string;
  title: string;
  traderId: string;
  traderName: string;
  traderColor: string;
  status: QuestStatus;
  rewards: QuestRewardDto[];
  standingDeltas: ChoiceForkStandingDelta[];
  unlocksQuestIds: string[];
  derankRisks: TraderDerankWarning[];
}

export interface ChoiceForkGroup {
  forkId: string;
  questIds: string[];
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
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps | null | undefined;
  repeatableQuests?: readonly RepeatableQuestDto[] | null;
}

export interface XpMilestoneForecast {
  currentLevel: number;
  currentExperience: number;
  currentLevelXpStart: number;
  nextLevelXp: number;
  xpToNextLevel: number;
  currentLevelProgress01: number;
  readyXp: number;
  readyQuestCount: number;
  projectedReadyXp: number;
  projectedReadyLevel: number;
  inProgressXp: number;
  inProgressQuestCount: number;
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
  questIds: string[];
}

export interface TargetPathCostBreakdown {
  targetQuestIds: string[];
  remainingQuestIds: string[];
  remainingQuestCount: number;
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
  targetQuestIds: string[];
  chainQuestIds: Set<string>;
}

export interface UnlockSearchEntry {
  id: string;
  questId: string;
  questTitle: string;
  traderId: string;
  traderName: string;
  questStatus: QuestStatus;
  rewardType: string;
  label: string;
  sourceItemTpl: string | null;
  stage: string | null;
  targetTraderId: string | null;
  kappaRequired: boolean;
  sourceKind?: "quest" | "achievement";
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
]);

const RECOVERY_TITLE_PATTERN =
  /\b(trust\s+regain|no\s+offen[cs]e|compensation|loyalty\s+buyout|make\s+amends|bribe|reputation)\b/i;

const FAILED_QUEST_STATUSES = new Set<number>([
  QuestStatus.Fail,
  QuestStatus.FailRestartable,
  QuestStatus.MarkedAsFailed,
  QuestStatus.Expired,
]);

function roundStanding(value: number): number {
  return Math.round(value * 10000) / 10000;
}

function findRecoveryQuestIdsForTrader(
  traderId: string,
  excludeQuestId: string,
  questIndex: BuiltQuestIndex
): string[] {
  const targetLower = traderId.toLowerCase();
  const matches: string[] = [];

  for (const candidate of questIndex.allQuests) {
    if (candidate.questId === excludeQuestId) continue;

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
        return (req.statuses ?? []).some((st) => FAILED_QUEST_STATUSES.has(st));
      }) ||
      (candidate.unlockedBy ?? []).some((edge) => classifyEdgeTrigger(edge.trigger) === "fail") ||
      (candidate.failRules ?? []).some(
        (rule) => rule.category.trim().toLowerCase() === "questconsequence"
      );

    const title = getQuestDisplayTitle(candidate);
    const hasRecoveryTitle =
      RECOVERY_TITLE_PATTERN.test(title) || RECOVERY_TITLE_PATTERN.test(candidate.questName ?? "");

    if (hasRestoreRewardType || hasStandingOrFailReq || hasRecoveryTitle) {
      matches.push(candidate.questId);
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
  quest: QuestBranchDto,
  questIndex: BuiltQuestIndex,
  traderStatusById: ReadonlyMap<string, QuestStatusTraderInfoDto>,
  mode: "reward" | "fail" | "both" = "both"
): TraderDerankWarning[] {
  const buckets: Array<{ source: "reward" | "fail"; rewards: readonly QuestRewardDto[] }> = [];
  if (mode === "reward" || mode === "both") {
    buckets.push({ source: "reward", rewards: quest.rewards ?? [] });
  }
  if (mode === "fail" || mode === "both") {
    buckets.push({ source: "fail", rewards: quest.failRewards ?? [] });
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
      const targetTraderId = reward.targetTraderId?.trim() || quest.traderId;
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

      const traderMeta = questIndex.traderById.get(traderId);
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
          recoveryQuestIds: findRecoveryQuestIdsForTrader(traderId, quest.questId, questIndex),
        });
      }
    }
  }

  return warnings;
}

export function collectQuestDerankRisks(
  quest: QuestBranchDto,
  questIndex: BuiltQuestIndex,
  traderStatusById: ReadonlyMap<string, QuestStatusTraderInfoDto>,
  choiceFork?: ChoiceForkGroup | null
): TraderDerankWarning[] {
  const direct = evaluateTraderDerankRisks(quest, questIndex, traderStatusById, "both");
  const forkOption = choiceFork?.options.find((opt) => opt.questId === quest.questId);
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
  questIndex: BuiltQuestIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  traderStatusById: ReadonlyMap<string, QuestStatusTraderInfoDto>
): Map<string, ChoiceForkGroup> {
  const adjacency = new Map<string, Set<string>>();
  // triggeredByQuestId -> set of questIds that fail when triggeredByQuestId completes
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

  for (const quest of questIndex.allQuests) {
    for (const rule of quest.failRules ?? []) {
      if (rule.category.trim().toLowerCase() !== "questconsequence") continue;
      const targetId = rule.targetQuestId?.trim();
      if (!targetId || targetId === quest.questId || !questIndex.questById.has(targetId)) {
        continue;
      }
      addUndirectedEdge(quest.questId, targetId);

      let victims = consequenceVictimsByTrigger.get(targetId);
      if (!victims) {
        victims = new Set();
        consequenceVictimsByTrigger.set(targetId, victims);
      }
      victims.add(quest.questId);
    }
  }

  const visited = new Set<string>();
  const forkByQuestId = new Map<string, ChoiceForkGroup>();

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

    const componentQuests = component
      .map((id) => questIndex.questById.get(id))
      .filter((q): q is QuestBranchDto => q !== undefined)
      .sort((a, b) => {
        const ordA = questIndex.traderById.get(a.traderId)?.order ?? 999;
        const ordB = questIndex.traderById.get(b.traderId)?.order ?? 999;
        if (ordA !== ordB) return ordA - ordB;
        return getQuestDisplayTitle(a).localeCompare(getQuestDisplayTitle(b));
      });

    if (componentQuests.length < 2) continue;

    const componentIdSet = new Set(componentQuests.map((q) => q.questId));
    const options: ChoiceForkOption[] = componentQuests.map((q) => {
      const traderMeta = questIndex.traderById.get(q.traderId);
      const traderName = traderMeta?.name ?? q.traderId;
      const traderColor = questIndex.traderColorById.get(q.traderId) ?? "#64748b";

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
          traderName: questIndex.traderById.get(tid)?.name ?? tid,
          delta: roundStanding(delta),
        })
      );

      const unlocksSet = new Set<string>();
      for (const link of q.leadsTo ?? []) {
        if (
          link.targetQuestId &&
          questIndex.questById.has(link.targetQuestId) &&
          classifyEdgeTrigger(link.trigger) !== "fail"
        ) {
          unlocksSet.add(link.targetQuestId);
        }
      }

      const derankRisks = evaluateTraderDerankRisks(q, questIndex, traderStatusById, "reward");
      const seenDerankKeys = new Set(derankRisks.map((w) => `${w.source}:${w.traderId}`));

      // Also check failRewards on rival quests in this fork that fail if q completes
      for (const victimId of consequenceVictimsByTrigger.get(q.questId) ?? []) {
        if (!componentIdSet.has(victimId) || victimId === q.questId) continue;
        const victim = questIndex.questById.get(victimId);
        if (!victim) continue;
        for (const w of evaluateTraderDerankRisks(victim, questIndex, traderStatusById, "fail")) {
          const key = `${w.source}:${w.traderId}`;
          if (!seenDerankKeys.has(key)) {
            seenDerankKeys.add(key);
            derankRisks.push(w);
          }
        }
      }

      return {
        questId: q.questId,
        title: getQuestDisplayTitle(q),
        traderId: q.traderId,
        traderName,
        traderColor,
        status: getQuestStatus(q.questId, statusMaps),
        rewards: q.rewards,
        standingDeltas,
        unlocksQuestIds: Array.from(unlocksSet),
        derankRisks,
      };
    });

    const questIds = componentQuests.map((q) => q.questId);
    const group: ChoiceForkGroup = {
      forkId: [...questIds].sort().join("::"),
      questIds,
      options,
    };

    for (const qid of questIds) {
      forkByQuestId.set(qid, group);
    }
  }

  return forkByQuestId;
}

export function getChoiceComparisonForQuest(
  questId: string,
  forkMap: ReadonlyMap<string, ChoiceForkGroup>
): ChoiceForkGroup | null;
export function getChoiceComparisonForQuest(
  questId: string,
  questIndex: BuiltQuestIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  traderStatusById: ReadonlyMap<string, QuestStatusTraderInfoDto>
): ChoiceForkGroup | null;
export function getChoiceComparisonForQuest(
  questId: string,
  forkMapOrIndex: ReadonlyMap<string, ChoiceForkGroup> | BuiltQuestIndex,
  statusMaps?: LiveStatusMaps | null | undefined,
  traderStatusById?: ReadonlyMap<string, QuestStatusTraderInfoDto>
): ChoiceForkGroup | null {
  if (forkMapOrIndex instanceof Map) {
    return forkMapOrIndex.get(questId) ?? null;
  }
  const map = buildChoiceForkMap(
    forkMapOrIndex as BuiltQuestIndex,
    statusMaps,
    traderStatusById ?? new Map()
  );
  return map.get(questId) ?? null;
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

function extractQuestXpReward(quest: QuestBranchDto): number {
  let xp = 0;
  for (const r of quest.rewards ?? []) {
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
  let readyQuestCount = 0;
  let inProgressXp = 0;
  let inProgressQuestCount = 0;
  const countedIds = new Set<string>();

  for (const quest of input.questIndex.allQuests) {
    const status = getQuestStatus(quest.questId, input.statusMaps);
    if (status === QuestStatus.AvailableForFinish) {
      countedIds.add(quest.questId);
      readyQuestCount++;
      readyXp += extractQuestXpReward(quest);
    } else if (status === QuestStatus.Started) {
      countedIds.add(quest.questId);
      inProgressQuestCount++;
      inProgressXp += extractQuestXpReward(quest);
    }
  }

  for (const rq of input.repeatableQuests ?? []) {
    if (!rq.questId || countedIds.has(rq.questId)) continue;
    if (rq.status === QuestStatus.AvailableForFinish) {
      countedIds.add(rq.questId);
      readyQuestCount++;
      readyXp += Math.max(0, rq.xpReward || 0);
    } else if (rq.status === QuestStatus.Started) {
      countedIds.add(rq.questId);
      inProgressQuestCount++;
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

  for (const trader of input.questIndex.traders) {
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
    readyQuestCount,
    projectedReadyXp,
    projectedReadyLevel,
    inProgressXp,
    inProgressQuestCount,
    projectedActiveXp,
    projectedActiveLevel,
    milestones,
  };
}

function getQuestPrerequisiteEdges(
  quest: QuestBranchDto,
  questIndex: BuiltQuestIndex
): Array<{ sourceQuestId: string; availableAfterSeconds: number }> {
  const bySource = new Map<string, number>();
  for (const link of quest.unlockedBy ?? []) {
    if (!link.sourceQuestId || !questIndex.questById.has(link.sourceQuestId)) continue;
    const delay =
      typeof link.availableAfterSeconds === "number" &&
      Number.isFinite(link.availableAfterSeconds) &&
      link.availableAfterSeconds > 0
        ? link.availableAfterSeconds
        : 0;
    const prev = bySource.get(link.sourceQuestId) ?? 0;
    bySource.set(link.sourceQuestId, Math.max(prev, delay));
  }
  for (const pid of quest.prerequisiteQuestIds ?? []) {
    if (pid && questIndex.questById.has(pid) && !bySource.has(pid)) {
      bySource.set(pid, 0);
    }
  }
  return Array.from(bySource.entries()).map(([sourceQuestId, availableAfterSeconds]) => ({
    sourceQuestId,
    availableAfterSeconds,
  }));
}

function collectAncestorClosure(
  targetQuestIds: readonly string[],
  questIndex: BuiltQuestIndex
): Set<string> {
  const closure = new Set<string>();
  const stack: string[] = [];

  for (const id of targetQuestIds) {
    if (id && questIndex.questById.has(id) && !closure.has(id)) {
      closure.add(id);
      stack.push(id);
    }
  }

  while (stack.length > 0) {
    const currId = stack.pop();
    if (!currId) continue;
    const quest = questIndex.questById.get(currId);
    if (!quest) continue;

    for (const edge of getQuestPrerequisiteEdges(quest, questIndex)) {
      if (!closure.has(edge.sourceQuestId)) {
        closure.add(edge.sourceQuestId);
        stack.push(edge.sourceQuestId);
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

export function getQuestUnlockRemainingSeconds(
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
  const remaining = getQuestUnlockRemainingSeconds(unlockUnix, nowMs);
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
  targetQuestIds: readonly string[],
  questIndex: BuiltQuestIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  traderStatusById: ReadonlyMap<string, QuestStatusTraderInfoDto>,
  playerLevel: number,
  nowUnixSeconds?: number
): TargetPathCostBreakdown {
  const validTargets = Array.from(
    new Set(targetQuestIds.filter((id) => Boolean(id) && questIndex.questById.has(id)))
  );
  const fullClosure = collectAncestorClosure(validTargets, questIndex);

  const uncompletedIds = new Set<string>();
  for (const qid of fullClosure) {
    if (getQuestStatus(qid, statusMaps) !== QuestStatus.Success) {
      uncompletedIds.add(qid);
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
      questIds: Set<string>;
    }
  >();

  // Build DAG over uncompleted nodes for critical-path time-gate calculation
  const outgoing = new Map<string, Array<{ targetId: string; edgeDelay: number }>>();
  const incoming = new Map<string, Array<{ sourceId: string; edgeDelay: number }>>();
  const inDegree = new Map<string, number>();

  for (const qid of uncompletedIds) {
    outgoing.set(qid, []);
    incoming.set(qid, []);
    inDegree.set(qid, 0);
  }

  for (const qid of uncompletedIds) {
    const quest = questIndex.questById.get(qid);
    if (!quest) continue;

    if (quest.minLevel !== null && quest.minLevel > maxMinLevel) {
      maxMinLevel = quest.minLevel;
    }

    for (const req of quest.startRequirements ?? []) {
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
              traderName: questIndex.traderById.get(req.traderId)?.name ?? req.traderId,
              kind: reqKind,
              requiredValue: req.value,
              currentValue,
              compareMethod: req.compareMethod ?? ">=",
              questIds: new Set(),
            };
            unmetMap.set(key, acc);
          } else if (req.value > acc.requiredValue) {
            acc.requiredValue = req.value;
            acc.compareMethod = req.compareMethod ?? acc.compareMethod;
          }
          acc.questIds.add(qid);
        }
      }
    }

    for (const edge of getQuestPrerequisiteEdges(quest, questIndex)) {
      if (!uncompletedIds.has(edge.sourceQuestId) || edge.sourceQuestId === qid) {
        continue;
      }
      outgoing.get(edge.sourceQuestId)?.push({
        targetId: qid,
        edgeDelay: edge.availableAfterSeconds,
      });
      incoming.get(qid)?.push({
        sourceId: edge.sourceQuestId,
        edgeDelay: edge.availableAfterSeconds,
      });
      inDegree.set(qid, (inDegree.get(qid) ?? 0) + 1);
    }
  }

  const nowMs = nowUnixSeconds !== undefined ? nowUnixSeconds * 1000 : Date.now();

  const getNodeIntrinsicDelay = (qid: string): number => {
    const quest = questIndex.questById.get(qid);
    if (!quest) return 0;
    const status = getQuestStatus(qid, statusMaps);
    if (status === QuestStatus.AvailableAfter) {
      const unlockUnix = statusMaps?.availableAfterUnlockUnixByQuestId.get(qid);
      if (unlockUnix && unlockUnix > 0) {
        return getQuestUnlockRemainingSeconds(unlockUnix, nowMs);
      }
    }
    return Math.max(0, quest.acceptDelaySecondsMin ?? 0);
  };

  // Cycle-safe topological ordering over uncompleted nodes
  const topoOrder: string[] = [];
  const queue: string[] = [];
  const remainingNodes = new Set(uncompletedIds);

  for (const qid of uncompletedIds) {
    if ((inDegree.get(qid) ?? 0) === 0) {
      queue.push(qid);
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
  for (const qid of topoOrder) {
    const nodeDelay = getNodeIntrinsicDelay(qid);
    const inEdges = incoming.get(qid) ?? [];
    const qRank = rankInTopo.get(qid) ?? 0;

    let bestPredecessorPath = 0;
    let hasForwardPredecessor = false;
    for (const edge of inEdges) {
      // Ignore back-edges from broken cycles
      if ((rankInTopo.get(edge.sourceId) ?? 0) >= qRank) continue;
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
    dp.set(qid, totalToNode);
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
      questIds: Array.from(entry.questIds),
    }))
    .sort((a, b) => a.traderName.localeCompare(b.traderName) || a.kind.localeCompare(b.kind));

  return {
    targetQuestIds: validTargets,
    remainingQuestIds: Array.from(uncompletedIds),
    remainingQuestCount: uncompletedIds.size,
    maxMinLevel,
    levelDelta: Math.max(0, maxMinLevel - playerLevel),
    criticalPathTimeGateSeconds,
    unmetTraderRequirements,
  };
}

export function resolveMilestonePreset(
  preset: MilestonePresetId,
  questIndex: BuiltQuestIndex,
  options?: {
    pinnedQuestIds?: ReadonlySet<string>;
    statusMaps?: LiveStatusMaps | null;
  }
): MilestonePresetResolution {
  switch (preset) {
    case "kappa": {
      const targetQuestIds = questIndex.questById.has(questIndex.collectorQuestId)
        ? [questIndex.collectorQuestId]
        : Array.from(questIndex.kappaChainIds);
      return {
        preset,
        targetQuestIds,
        chainQuestIds: new Set(questIndex.kappaChainIds),
      };
    }

    case "lightkeeper": {
      const lkQuests = questIndex.lightkeeperTraderId
        ? questIndex.allQuests
            .filter((q) => q.traderId === questIndex.lightkeeperTraderId)
            .map((q) => q.questId)
        : [];
      const targetQuestIds =
        lkQuests.length > 0
          ? lkQuests
          : questIndex.lightkeeperUnlockQuestId &&
              questIndex.questById.has(questIndex.lightkeeperUnlockQuestId)
            ? [questIndex.lightkeeperUnlockQuestId]
            : [];
      return {
        preset,
        targetQuestIds,
        chainQuestIds: new Set(questIndex.lightkeeperChainIds),
      };
    }

    case "gunsmith": {
      const targetQuestIds = extractGunsmithQuests(questIndex).map((e) => e.quest.questId);
      return {
        preset,
        targetQuestIds,
        chainQuestIds: collectAncestorClosure(targetQuestIds, questIndex),
      };
    }

    case "btr": {
      const btrTrader =
        questIndex.traders.find(
          (t) =>
            t.traderId.toLowerCase() === BTR_DRIVER_TRADER_ID ||
            t.slug.toLowerCase() === "btr-driver"
        ) ?? null;
      const btrTraderId = btrTrader?.traderId ?? BTR_DRIVER_TRADER_ID;
      const targetQuestIds = questIndex.allQuests
        .filter((q) => q.traderId.toLowerCase() === btrTraderId.toLowerCase())
        .map((q) => q.questId);
      return {
        preset,
        targetQuestIds,
        chainQuestIds: collectAncestorClosure(targetQuestIds, questIndex),
      };
    }

    case "labyrinth": {
      const targetQuestIds: string[] = [];
      for (const quest of questIndex.allQuests) {
        const flat =
          questIndex.flattenedObjectivesByQuestId.get(quest.questId) ??
          flattenObjectives(quest.objectives);
        const hasLabyrinthMap = flat.some(({ node }) =>
          extractMapIdsFromRef(node.map).some(
            (id) => (normalizeMapBucketId(id) ?? id).toLowerCase() === "labyrinth"
          )
        );
        const titleMatches =
          /\blabyrinth\b/i.test(getQuestDisplayTitle(quest)) ||
          /\blabyrinth\b/i.test(quest.questName ?? "");
        if (hasLabyrinthMap || titleMatches) {
          targetQuestIds.push(quest.questId);
        }
      }
      return {
        preset,
        targetQuestIds,
        chainQuestIds: collectAncestorClosure(targetQuestIds, questIndex),
      };
    }

    case "pinned": {
      const targetQuestIds = Array.from(options?.pinnedQuestIds ?? []).filter((id) =>
        questIndex.questById.has(id)
      );
      return {
        preset,
        targetQuestIds,
        chainQuestIds: collectAncestorClosure(targetQuestIds, questIndex),
      };
    }
  }
}

function isUnlockRewardEntry(reward: QuestRewardDto): boolean {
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
  questIndex?: BuiltQuestIndex | null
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
        (targetTraderId ? questIndex?.traderById.get(targetTraderId)?.name : null) ??
        achievementLabel;

      entries.push({
        id: `ach::${ach.achievementId}::${idx}::${reward.type}`,
        questId: "",
        questTitle: achTitle,
        traderId: targetTraderId ?? "",
        traderName,
        questStatus: ach.isUnlocked ? QuestStatus.Success : QuestStatus.Locked,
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
  questIndex: BuiltQuestIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  options?: {
    achievementsProgress?: AchievementProgressResponseDto | null;
    locale?: string | null;
  }
): UnlockSearchEntry[] {
  const entries: UnlockSearchEntry[] = [];

  for (const quest of questIndex.allQuests) {
    const questTitle = getQuestDisplayTitle(quest);
    const traderName = questIndex.traderById.get(quest.traderId)?.name ?? quest.traderId;
    const questStatus = getQuestStatus(quest.questId, statusMaps);
    const kappaRequired = questIndex.kappaRequiredIds.has(quest.questId);

    for (let idx = 0; idx < (quest.rewards ?? []).length; idx++) {
      const reward = quest.rewards[idx];
      if (!isUnlockRewardEntry(reward)) {
        continue;
      }

      const label = reward.label?.trim() || reward.sourceItemTpl?.trim() || reward.type;
      if (!label) continue;

      entries.push({
        id: `${quest.questId}::${idx}::${reward.type}`,
        questId: quest.questId,
        questTitle,
        traderId: quest.traderId,
        traderName,
        questStatus,
        rewardType: reward.type,
        label,
        sourceItemTpl: reward.sourceItemTpl ?? null,
        stage: reward.stage ?? null,
        targetTraderId: reward.targetTraderId ?? null,
        kappaRequired,
        sourceKind: "quest",
      });
    }
  }

  if (options?.achievementsProgress) {
    entries.push(
      ...buildAchievementUnlockSearchEntries(
        options.achievementsProgress,
        options.locale,
        questIndex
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
        return a.label.localeCompare(b.label) || a.questTitle.localeCompare(b.questTitle);
      })
      .slice(0, limit);
  }

  const scored: Array<{ entry: UnlockSearchEntry; score: number }> = [];

  for (const entry of entries) {
    const labelLower = entry.label.toLowerCase();
    const questLower = entry.questTitle.toLowerCase();
    const traderLower = entry.traderName.toLowerCase();
    const typeLower = entry.rewardType.toLowerCase();
    const tplLower = (entry.sourceItemTpl ?? "").toLowerCase();
    const achLower = (entry.achievementId ?? "").toLowerCase();
    const rarityLower = (entry.achievementRarity ?? "").toLowerCase();

    const haystack = `${labelLower} ${questLower} ${traderLower} ${typeLower} ${tplLower} ${achLower} ${rarityLower}`;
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
    if (isQuestActiveStatus(entry.questStatus) || isQuestAvailableStatus(entry.questStatus)) {
      score += 10;
    }

    scored.push({ entry, score });
  }

  scored.sort(
    (a, b) =>
      b.score - a.score ||
      a.entry.label.localeCompare(b.entry.label) ||
      a.entry.questTitle.localeCompare(b.entry.questTitle)
  );

  return scored.slice(0, limit).map((item) => item.entry);
}
