import { getBcp47LocaleTag, LOCALE_DICTIONARIES, normalizeSptLocaleCode, t } from "../i18n";
import type {
  MapRefDto,
  RaidBoardMetaDto,
  RaidBoardMetaMapDto,
  RaidBoardMetaTraderDto,
  RepeatableTaskDto,
  StoryIndexResponseDto,
  StoryTraderUnlockDto,
  TaskBranchDto,
  TaskConditionNodeDto,
  TaskFailRuleDto,
  TaskLinkDtoV2,
  TaskRewardDto,
  TaskStatusObjectiveDto,
  TaskStatusTaskDto,
  TaskStatusTraderInfoDto,
  TaskTreeIndexResponseDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import {
  BTR_DRIVER_TRADER_ID,
  COLLECTOR_TASK_ID,
  DOLLARS_TPL,
  EUROS_TPL,
  JAEGER_INTRODUCTION_TASK_ID,
  JAEGER_TRADER_ID,
  LIGHTKEEPER_TRADER_ID,
  ROUBLES_TPL,
} from "./eftIds";
import { CaseInsensitiveMap, lookupMapCI } from "./lookup";

export type TaskStatusCategory = "complete" | "active" | "available" | "failed" | "locked";

export interface FlattenedObjective {
  node: TaskConditionNodeDto;
  depth: number;
  isLeaf: boolean;
}

export interface LiveStatusMaps {
  taskStatusById: Map<string, TaskStatus>;
  taskDataById: Map<string, TaskStatusTaskDto>;
  objectiveById: Map<string, TaskStatusObjectiveDto>;
  completedConditionIdsByTaskId: Map<string, Set<string>>;
  availableAfterUnlockUnixByTaskId: Map<string, number>;
}

export interface BtrVariantFamily {
  familyKey: string;
  taskName: string;
  summaryTaskId: string;
  taskIds: string[];
}

export interface IncomingFailRuleEntry {
  victimTaskId: string;
  rule: TaskFailRuleDto;
}

export interface BuiltTaskIndex {
  indexVersion: string;
  collectorTaskId: string;
  fleaMarketMinLevel: number;
  taskById: Map<string, TaskBranchDto>;
  allTasks: TaskBranchDto[];
  traders: RaidBoardMetaTraderDto[];
  traderById: Map<string, RaidBoardMetaTraderDto>;
  traderColorById: Map<string, string>;
  maps: RaidBoardMetaMapDto[];
  mapById: Map<string, RaidBoardMetaMapDto>;
  specialItemTplSet: Set<string>;
  dependentsByTaskId: Map<string, string[]>;
  kappaRequiredIds: Set<string>;
  kappaChainIds: Set<string>;
  lightkeeperTraderId: string | null;
  lightkeeperUnlockTaskId: string | null;
  lightkeeperChainIds: Set<string>;
  btrFamilyByTaskId: Map<string, BtrVariantFamily>;
  flattenedObjectivesByTaskId: Map<string, FlattenedObjective[]>;
  incomingFailRulesByTargetTaskId?: Map<string, IncomingFailRuleEntry[]>;
  recoveryTaskIdsByTraderId?: Map<string, string[]>;
}

const KNOWN_TRADER_COLORS: Record<string, string> = {
  prapor: "#c47644",
  therapist: "#5e9968",
  skier: "#5496a4",
  peacekeeper: "#5c84b4",
  mechanic: "#8d74ad",
  ragman: "#b06a82",
  jaeger: "#b89342",
  fence: "#868c92",
  lightkeeper: "#4e968c",
  "btr-driver": "#b85a52",
  ref: "#7e9b4e",
  "mr-kerman": "#c8a052",
  voevoda: "#548f74",
  taran: "#6e77a8",
  survivor: "#6290ad",
  "radio-station": "#b86d7a",
  story: "#c8ae74",
};

const MODDED_TRADER_PALETTE = [
  "#6290ad",
  "#b86d7a",
  "#8d74ad",
  "#548f74",
  "#c8a052",
  "#b06a82",
  "#6e77a8",
  "#4e968c",
];

const NON_RAID_MAP_IDS = new Set([
  "any",
  "__unresolved__",
  "__task__",
  "any_location",
  "skill_progress",
  "task_progress",
  "quest_progress",
  "loyalty_progress",
  "gunsmith_progress",
  "sell_progress",
  "equipment_progress",
  "no_map",
  "hideout",
  "arena",
  "hand_in",
]);

export { BTR_DRIVER_TRADER_ID, LIGHTKEEPER_TRADER_ID };

const PLAYABLE_RAID_MAP_IDS = new Set([
  "bigmap",
  "factory4_day",
  "woods",
  "interchange",
  "shoreline",
  "rezervbase",
  "lighthouse",
  "tarkovstreets",
  "laboratory",
  "sandbox",
  "terminal",
  "labyrinth",
  "icebreaker",
]);

export function normalizeMapBucketId(mapId: string | null | undefined): string | null {
  if (!mapId) {
    return null;
  }
  const trimmed = mapId.trim();
  if (!trimmed) {
    return null;
  }
  const lower = trimmed.toLowerCase();
  if (lower === "factory4_night" || lower === "factory4_day") {
    return "factory4_day";
  }
  if (
    lower === "sandbox_high" ||
    lower === "sandbox_start" ||
    lower === "sandbox" ||
    lower === "groundzero" ||
    lower === "ground zero"
  ) {
    return "sandbox";
  }
  if (
    lower === "laboratory_dark" ||
    lower === "laboratory" ||
    lower === "labs" ||
    lower === "lab"
  ) {
    return "laboratory";
  }
  if (lower === "reserve" || lower === "reservebase") {
    return "rezervbase";
  }
  if (lower === "customs" || lower === "custom") {
    return "bigmap";
  }
  if (lower === "streets" || lower === "streets of tarkov") {
    return "tarkovstreets";
  }
  if (lower === "terminal_ui") {
    return "terminal";
  }
  if (PLAYABLE_RAID_MAP_IDS.has(lower)) {
    return lower;
  }
  return trimmed;
}

export function isNonRaidMapId(mapId: string | null | undefined): boolean {
  const norm = normalizeMapBucketId(mapId);
  if (!norm) {
    return true;
  }
  return NON_RAID_MAP_IDS.has(norm.toLowerCase());
}

const TRAILING_PVE_ZONE_RE = /\s*\[PVE\s+ZONE\]\s*$/i;

export function getTaskDisplayTitle(
  task: Pick<TaskBranchDto, "taskId" | "title" | "taskName">
): string {
  const title = task.title?.trim().replace(TRAILING_PVE_ZONE_RE, "").trim();
  if (title) {
    return title;
  }
  const name = task.taskName?.trim().replace(TRAILING_PVE_ZONE_RE, "").trim();
  if (name) {
    return name;
  }
  return task.taskId || "(Unknown task)";
}

export function flattenObjectives(
  roots: readonly TaskConditionNodeDto[] | null | undefined
): FlattenedObjective[] {
  if (!roots || roots.length === 0) {
    return [];
  }
  const out: FlattenedObjective[] = [];
  const visit = (node: TaskConditionNodeDto, depth: number) => {
    const children = node.children ?? [];
    out.push({
      node,
      depth,
      isLeaf: children.length === 0,
    });
    for (const child of children) {
      visit(child, depth + 1);
    }
  };
  for (const root of roots) {
    visit(root, 0);
  }
  return out;
}

export function getTrackableObjectives(
  flattened: readonly FlattenedObjective[]
): TaskConditionNodeDto[] {
  const leaves = flattened.filter((entry) => entry.isLeaf && entry.node.objectiveId);
  if (leaves.length > 0) {
    return leaves.map((entry) => entry.node);
  }
  return flattened.filter((entry) => entry.node.objectiveId).map((entry) => entry.node);
}

function hashString(value: string): number {
  let h = 2166136261;
  for (let i = 0; i < value.length; i++) {
    h ^= value.charCodeAt(i);
    h = Math.imul(h, 16777619);
  }
  return h >>> 0;
}

function resolveTraderColor(trader: RaidBoardMetaTraderDto): string {
  const bySlug = KNOWN_TRADER_COLORS[trader.slug.toLowerCase()];
  if (bySlug) {
    return bySlug;
  }
  const idx = hashString(trader.traderId) % MODDED_TRADER_PALETTE.length;
  return MODDED_TRADER_PALETTE[idx] ?? "#7a828a";
}

function collectAncestorSet(
  startIds: string[],
  taskById: Map<string, TaskBranchDto>,
  includeStart: boolean
): Set<string> {
  const result = new Set<string>();
  const visited = new Set<string>();
  const stack: string[] = [...startIds];

  if (includeStart) {
    for (const id of startIds) {
      if (taskById.has(id)) {
        result.add(id);
      }
    }
  }

  while (stack.length > 0) {
    const currentId = stack.pop();
    if (!currentId || visited.has(currentId)) {
      continue;
    }
    visited.add(currentId);

    const task = taskById.get(currentId);
    if (!task) {
      continue;
    }

    const prereqIds = new Set<string>();
    for (const pid of task.prerequisiteTaskIds ?? []) {
      if (pid) prereqIds.add(pid);
    }
    for (const edge of task.unlockedBy ?? []) {
      if (edge.sourceTaskId) prereqIds.add(edge.sourceTaskId);
    }

    for (const pid of prereqIds) {
      if (!taskById.has(pid)) {
        continue;
      }
      result.add(pid);
      if (!visited.has(pid)) {
        stack.push(pid);
      }
    }
  }

  return result;
}

function buildTraderFallbackList(tree: TaskTreeIndexResponseDto): RaidBoardMetaTraderDto[] {
  return tree.traders.map((trader, index) => {
    const name = trader.name?.trim() || trader.traderId;
    const slug =
      name
        .toLowerCase()
        .replace(/[^a-z0-9]+/g, "-")
        .replace(/^-+|-+$/g, "") || "trader";
    return {
      traderId: trader.traderId,
      name,
      slug,
      order: index,
      avatarUrl: null,
    };
  });
}

const LIGHTKEEPER_UNLOCK_TITLE_RE =
  /^(?:to\s+the\s+light(?:\s*[-–—:]\s*getting\s+acquainted)?|getting\s+acquainted)$/i;

function isLightkeeperUnlockTask(task: TaskBranchDto, lkTraderId: string | null): boolean {
  const lkIdLower = (lkTraderId ?? LIGHTKEEPER_TRADER_ID).toLowerCase();
  const hasTraderUnlock = (task.rewards ?? []).some((reward) => {
    if (reward.type.trim().toLowerCase() !== "traderunlock") return false;
    const rewardTargetId = reward.targetTraderId?.trim().toLowerCase();
    if (rewardTargetId) {
      return rewardTargetId === lkIdLower;
    }
    return (reward.label ?? "").toLowerCase().includes("lightkeeper");
  });
  if (hasTraderUnlock) {
    return true;
  }
  const internalName = task.taskName?.trim() ?? "";
  const title = getTaskDisplayTitle(task);
  return LIGHTKEEPER_UNLOCK_TITLE_RE.test(internalName) || LIGHTKEEPER_UNLOCK_TITLE_RE.test(title);
}

function detectLightkeeperInfo(
  traders: RaidBoardMetaTraderDto[],
  taskById: Map<string, TaskBranchDto>,
  allTasks: TaskBranchDto[]
): {
  lightkeeperTraderId: string | null;
  lightkeeperUnlockTaskId: string | null;
  lightkeeperChainIds: Set<string>;
} {
  const lkTrader =
    traders.find((t) => t.traderId.toLowerCase() === LIGHTKEEPER_TRADER_ID) ??
    traders.find((t) => t.slug.toLowerCase() === "lightkeeper") ??
    traders.find((t) => t.name.toLowerCase() === "lightkeeper") ??
    null;

  const lkTraderId = lkTrader?.traderId ?? null;
  const unlockTasks = allTasks.filter(
    (q) => q.traderId !== lkTraderId && isLightkeeperUnlockTask(q, lkTraderId)
  );

  let bestUnlockTask: TaskBranchDto | null = null;
  let bestUnlockChainSize = -1;
  for (const candidate of unlockTasks) {
    const isToTheLight =
      LIGHTKEEPER_UNLOCK_TITLE_RE.test(candidate.taskName?.trim() ?? "") ||
      LIGHTKEEPER_UNLOCK_TITLE_RE.test(getTaskDisplayTitle(candidate));
    const chainSize = collectAncestorSet([candidate.taskId], taskById, true).size;
    const prevIsToTheLight =
      bestUnlockTask !== null &&
      (LIGHTKEEPER_UNLOCK_TITLE_RE.test(bestUnlockTask.taskName?.trim() ?? "") ||
        LIGHTKEEPER_UNLOCK_TITLE_RE.test(getTaskDisplayTitle(bestUnlockTask)));
    if (
      !bestUnlockTask ||
      (isToTheLight && !prevIsToTheLight) ||
      (isToTheLight === prevIsToTheLight && chainSize > bestUnlockChainSize)
    ) {
      bestUnlockTask = candidate;
      bestUnlockChainSize = chainSize;
    }
  }

  if (!lkTrader && !bestUnlockTask) {
    return {
      lightkeeperTraderId: null,
      lightkeeperUnlockTaskId: null,
      lightkeeperChainIds: new Set<string>(),
    };
  }

  const lkTasks = lkTrader ? allTasks.filter((q) => q.traderId === lkTrader.traderId) : [];
  const unlockSeedIds = unlockTasks.map((q) => q.taskId);

  if (lkTasks.length === 0) {
    return {
      lightkeeperTraderId: lkTrader?.traderId ?? null,
      lightkeeperUnlockTaskId: bestUnlockTask?.taskId ?? null,
      lightkeeperChainIds: collectAncestorSet(unlockSeedIds, taskById, true),
    };
  }

  const lkTaskIdSet = new Set(lkTasks.map((q) => q.taskId));
  // Root Lightkeeper tasks are those with no same-trader Lightkeeper prerequisite
  const lkRoots = lkTasks.filter((q) => {
    const prereqs = new Set<string>(q.prerequisiteTaskIds ?? []);
    for (const edge of q.unlockedBy ?? []) {
      if (edge.sourceTaskId) prereqs.add(edge.sourceTaskId);
    }
    for (const pid of prereqs) {
      if (lkTaskIdSet.has(pid)) {
        return false;
      }
    }
    return true;
  });

  const candidateRoots = lkRoots.length > 0 ? lkRoots : [lkTasks[0]];
  let bestRoot = candidateRoots[0];
  let bestChain = collectAncestorSet([bestRoot.taskId], taskById, true);

  for (let i = 1; i < candidateRoots.length; i++) {
    const candidate = candidateRoots[i];
    const chain = collectAncestorSet([candidate.taskId], taskById, true);
    if (chain.size > bestChain.size) {
      bestRoot = candidate;
      bestChain = chain;
    }
  }

  const fullLkChain = collectAncestorSet(
    [...lkTasks.map((q) => q.taskId), ...unlockSeedIds],
    taskById,
    true
  );

  // In EFT 1.0, Lightkeeper tasks do not carry direct task prerequisites back to
  // Mechanic's unlock chain ("To the Light - Getting Acquainted"), while Arena
  // crossover quests (e.g. "Surprise Gift") link back to Ref instead. Prefer the
  // explicit unlock task whenever bestRoot does not already descend from it.
  const unlockTaskLinkedIntoLkRoot =
    bestUnlockTask !== null && bestChain.has(bestUnlockTask.taskId);
  const unlockTaskId =
    bestUnlockTask && !unlockTaskLinkedIntoLkRoot ? bestUnlockTask.taskId : bestRoot.taskId;

  return {
    lightkeeperTraderId: lkTrader?.traderId ?? null,
    lightkeeperUnlockTaskId: unlockTaskId,
    lightkeeperChainIds: fullLkChain,
  };
}

const RECOVERY_TITLE_PATTERN =
  /\b(trust\s+regain|no\s+offen[cs]e|compensation|loyalty\s+buyout|make\s+amends|bribe|reputation)\b/i;

const incomingFailRulesFallbackCache = new WeakMap<
  BuiltTaskIndex,
  Map<string, IncomingFailRuleEntry[]>
>();
const recoveryTasksFallbackCache = new WeakMap<BuiltTaskIndex, Map<string, string[]>>();

function buildIncomingFailRulesByTargetTaskId(
  allTasks: readonly TaskBranchDto[]
): Map<string, IncomingFailRuleEntry[]> {
  const byTarget = new CaseInsensitiveMap<IncomingFailRuleEntry[]>();
  for (const victimTask of allTasks) {
    for (const rule of victimTask.failRules ?? []) {
      const cat = rule.category.trim().toLowerCase();
      if (cat !== "questconsequence" && cat !== "taskconsequence") continue;
      const targetTaskId = rule.targetTaskId?.trim();
      if (!targetTaskId || targetTaskId === victimTask.taskId) continue;
      let list = byTarget.get(targetTaskId);
      if (!list) {
        list = [];
        byTarget.set(targetTaskId, list);
      }
      list.push({ victimTaskId: victimTask.taskId, rule });
    }
  }
  return byTarget;
}

function buildRecoveryTaskIdsByTraderId(allTasks: readonly TaskBranchDto[]): Map<string, string[]> {
  const byTrader = new CaseInsensitiveMap<string[]>();

  for (const candidate of allTasks) {
    const rewards = candidate.rewards ?? [];
    if (rewards.length === 0) continue;

    // Group per reward trader so both restore-type and positive standing delta on the same trader match.
    const perTrader = new Map<
      string,
      { restoresPositiveRep: boolean; hasRestoreRewardType: boolean }
    >();
    for (const reward of rewards) {
      const rewardTrader = (reward.targetTraderId?.trim() || candidate.traderId).toLowerCase();
      if (!rewardTrader) continue;
      const rType = reward.type.trim().toLowerCase();
      const isRestoreType = rType === "traderstandingrestore";
      const isPositiveDelta =
        (isRestoreType || rType === "traderstanding") &&
        typeof reward.standingDelta === "number" &&
        reward.standingDelta > 0;
      if (!isRestoreType && !isPositiveDelta) continue;
      const prev = perTrader.get(rewardTrader) ?? {
        restoresPositiveRep: false,
        hasRestoreRewardType: false,
      };
      if (isRestoreType) prev.hasRestoreRewardType = true;
      if (isPositiveDelta) prev.restoresPositiveRep = true;
      perTrader.set(rewardTrader, prev);
    }

    if (perTrader.size === 0) continue;

    let hasStandingOrFailReq: boolean | null = null;
    let hasRecoveryTitle: boolean | null = null;

    for (const [traderLower, flags] of perTrader.entries()) {
      if (!flags.restoresPositiveRep) continue;
      if (!flags.hasRestoreRewardType) {
        if (hasStandingOrFailReq === null) {
          hasStandingOrFailReq =
            (candidate.startRequirements ?? []).some((req) => {
              const kind = req.kind.trim().toLowerCase();
              if (kind === "traderstanding" || kind === "traderloyalty") return true;
              return (req.statuses ?? []).some((st) => isTaskFailedStatus(st as TaskStatus));
            }) ||
            (candidate.unlockedBy ?? []).some(
              (edge) => classifyEdgeTrigger(edge.trigger) === "fail"
            ) ||
            (candidate.failRules ?? []).some((rule) => {
              const cat = rule.category.trim().toLowerCase();
              return cat === "questconsequence" || cat === "taskconsequence";
            });
        }
        if (!hasStandingOrFailReq && hasRecoveryTitle === null) {
          const title = getTaskDisplayTitle(candidate);
          hasRecoveryTitle =
            RECOVERY_TITLE_PATTERN.test(title) ||
            RECOVERY_TITLE_PATTERN.test(candidate.taskName ?? "");
        }
        if (!hasStandingOrFailReq && !hasRecoveryTitle) {
          continue;
        }
      }

      let list = byTrader.get(traderLower);
      if (!list) {
        list = [];
        byTrader.set(traderLower, list);
      }
      list.push(candidate.taskId);
    }
  }

  return byTrader;
}

export function getIncomingFailRulesByTargetTaskId(
  index: BuiltTaskIndex
): ReadonlyMap<string, readonly IncomingFailRuleEntry[]> {
  if (index.incomingFailRulesByTargetTaskId) {
    return index.incomingFailRulesByTargetTaskId;
  }
  let cached = incomingFailRulesFallbackCache.get(index);
  if (!cached) {
    cached = buildIncomingFailRulesByTargetTaskId(index.allTasks);
    incomingFailRulesFallbackCache.set(index, cached);
  }
  return cached;
}

export function getRecoveryTaskIdsByTraderId(
  index: BuiltTaskIndex
): ReadonlyMap<string, readonly string[]> {
  if (index.recoveryTaskIdsByTraderId) {
    return index.recoveryTaskIdsByTraderId;
  }
  let cached = recoveryTasksFallbackCache.get(index);
  if (!cached) {
    cached = buildRecoveryTaskIdsByTraderId(index.allTasks);
    recoveryTasksFallbackCache.set(index, cached);
  }
  return cached;
}

export function buildTaskIndex(
  tree: TaskTreeIndexResponseDto,
  meta?: RaidBoardMetaDto | null
): BuiltTaskIndex {
  const traders = [...(meta?.traders?.length ? meta.traders : buildTraderFallbackList(tree))].sort(
    (a, b) => a.order - b.order || a.name.localeCompare(b.name)
  );
  const traderById = new CaseInsensitiveMap<RaidBoardMetaTraderDto>();
  const traderColorById = new CaseInsensitiveMap<string>();
  const traderOrderMap = new Map<string, number>();

  for (const trader of traders) {
    traderById.set(trader.traderId, trader);
    traderColorById.set(trader.traderId, resolveTraderColor(trader));
    traderOrderMap.set(trader.traderId, trader.order);
  }

  const maps = [...(meta?.maps ?? [])].sort(
    (a, b) => a.order - b.order || a.name.localeCompare(b.name)
  );
  const mapById = new CaseInsensitiveMap<RaidBoardMetaMapDto>();
  for (const map of maps) {
    mapById.set(map.mapId, map);
  }

  const specialItemTplSet = new Set<string>(
    (meta?.specialItemTpls ?? []).map((tpl) => tpl.trim().toLowerCase()).filter(Boolean)
  );

  const taskById = new CaseInsensitiveMap<TaskBranchDto>();
  const allTasksRaw: TaskBranchDto[] = [];
  const flattenedObjectivesByTaskId = new Map<string, FlattenedObjective[]>();

  for (const trader of tree.traders) {
    if (!traderById.has(trader.traderId)) {
      const name = trader.name?.trim() || trader.traderId;
      const fallback: RaidBoardMetaTraderDto = {
        traderId: trader.traderId,
        name,
        slug: name.toLowerCase().replace(/[^a-z0-9]+/g, "-"),
        order: traders.length,
        avatarUrl: null,
      };
      traders.push(fallback);
      traderById.set(trader.traderId, fallback);
      traderColorById.set(trader.traderId, resolveTraderColor(fallback));
      traderOrderMap.set(trader.traderId, fallback.order);
    }

    for (const task of trader.tasks) {
      if (!task.taskId || taskById.has(task.taskId)) {
        continue;
      }
      taskById.set(task.taskId, task);
      allTasksRaw.push(task);
      flattenedObjectivesByTaskId.set(task.taskId, flattenObjectives(task.objectives));
    }
  }

  const allTasks = [...allTasksRaw].sort((a, b) => {
    const orderDiff =
      (traderOrderMap.get(a.traderId) ?? 999) - (traderOrderMap.get(b.traderId) ?? 999);
    if (orderDiff !== 0) return orderDiff;
    const lvlA = a.minLevel ?? 999;
    const lvlB = b.minLevel ?? 999;
    if (lvlA !== lvlB) return lvlA - lvlB;
    return getTaskDisplayTitle(a).localeCompare(getTaskDisplayTitle(b));
  });

  const dependentsByTaskId = new Map<string, string[]>();
  for (const q of allTasks) {
    dependentsByTaskId.set(q.taskId, []);
  }
  for (const q of allTasks) {
    const seenPrereqs = new Set<string>();
    for (const pid of q.prerequisiteTaskIds ?? []) {
      if (pid && taskById.has(pid) && !seenPrereqs.has(pid)) {
        seenPrereqs.add(pid);
        dependentsByTaskId.get(pid)?.push(q.taskId);
      }
    }
    for (const edge of q.unlockedBy ?? []) {
      if (
        edge.sourceTaskId &&
        taskById.has(edge.sourceTaskId) &&
        !seenPrereqs.has(edge.sourceTaskId)
      ) {
        seenPrereqs.add(edge.sourceTaskId);
        dependentsByTaskId.get(edge.sourceTaskId)?.push(q.taskId);
      }
    }
  }

  const collectorTaskId = meta?.collectorTaskId || COLLECTOR_TASK_ID;
  const fleaMarketMinLevel =
    typeof meta?.fleaMarketMinLevel === "number" &&
    Number.isFinite(meta.fleaMarketMinLevel) &&
    meta.fleaMarketMinLevel > 0
      ? meta.fleaMarketMinLevel
      : 15;
  const kappaChainIds = collectAncestorSet([collectorTaskId], taskById, true);
  // Required tasks for Kappa = Collector + all its prerequisites
  const kappaRequiredIds = new Set<string>(kappaChainIds);

  const lk = detectLightkeeperInfo(traders, taskById, allTasks);

  // BTR variant family detection (same TaskName across BTR Driver variants)
  const btrGroups = new Map<string, TaskBranchDto[]>();
  for (const q of allTasks) {
    if (q.traderId.toLowerCase() === BTR_DRIVER_TRADER_ID && q.taskName?.trim()) {
      const key = q.taskName.trim();
      const list = btrGroups.get(key) ?? [];
      list.push(q);
      btrGroups.set(key, list);
    }
  }
  const btrFamilyByTaskId = new Map<string, BtrVariantFamily>();
  for (const [taskName, members] of btrGroups.entries()) {
    if (members.length <= 1) continue;
    const taskIds = members.map((m) => m.taskId);
    const family: BtrVariantFamily = {
      familyKey: `btr-family::${taskName}`,
      taskName,
      summaryTaskId: taskIds[0],
      taskIds,
    };
    for (const tid of taskIds) {
      btrFamilyByTaskId.set(tid, family);
    }
  }

  const incomingFailRulesByTargetTaskId = buildIncomingFailRulesByTargetTaskId(allTasks);
  const recoveryTaskIdsByTraderId = buildRecoveryTaskIdsByTraderId(allTasks);

  return {
    indexVersion: tree.indexVersion,
    collectorTaskId,
    fleaMarketMinLevel,
    taskById,
    allTasks,
    traders,
    traderById,
    traderColorById,
    maps,
    mapById,
    specialItemTplSet,
    dependentsByTaskId,
    kappaRequiredIds,
    kappaChainIds,
    lightkeeperTraderId: lk.lightkeeperTraderId,
    lightkeeperUnlockTaskId: lk.lightkeeperUnlockTaskId,
    lightkeeperChainIds: lk.lightkeeperChainIds,
    btrFamilyByTaskId,
    flattenedObjectivesByTaskId,
    incomingFailRulesByTargetTaskId,
    recoveryTaskIdsByTraderId,
  };
}

export function buildLiveStatusMaps(
  tasks: readonly TaskStatusTaskDto[] | null | undefined
): LiveStatusMaps {
  const taskStatusById = new CaseInsensitiveMap<TaskStatus>();
  const taskDataById = new CaseInsensitiveMap<TaskStatusTaskDto>();
  const objectiveById = new CaseInsensitiveMap<TaskStatusObjectiveDto>();
  const completedConditionIdsByTaskId = new CaseInsensitiveMap<Set<string>>();
  const availableAfterUnlockUnixByTaskId = new CaseInsensitiveMap<number>();

  for (const q of tasks ?? []) {
    if (!q.taskId) continue;
    taskStatusById.set(q.taskId, q.status);
    taskDataById.set(q.taskId, q);
    completedConditionIdsByTaskId.set(
      q.taskId,
      new Set((q.completedConditionIds ?? []).filter(Boolean))
    );
    if (
      typeof q.availableAfterUnlockUnix === "number" &&
      Number.isFinite(q.availableAfterUnlockUnix) &&
      q.availableAfterUnlockUnix > 0
    ) {
      availableAfterUnlockUnixByTaskId.set(q.taskId, q.availableAfterUnlockUnix);
    }
    for (const obj of q.objectives ?? []) {
      if (obj.objectiveId) {
        objectiveById.set(obj.objectiveId, obj);
      }
    }
  }

  return {
    taskStatusById,
    taskDataById,
    objectiveById,
    completedConditionIdsByTaskId,
    availableAfterUnlockUnixByTaskId,
  };
}

export function getTaskStatus(
  taskId: string,
  statusMaps: LiveStatusMaps | Map<string, TaskStatus> | null | undefined
): TaskStatus {
  if (!statusMaps) {
    return TaskStatus.Locked;
  }
  if (statusMaps instanceof Map) {
    return lookupMapCI(statusMaps, taskId) ?? TaskStatus.Locked;
  }
  return lookupMapCI(statusMaps.taskStatusById, taskId) ?? TaskStatus.Locked;
}

export function isTaskFailedStatus(status: TaskStatus): boolean {
  return (
    status === TaskStatus.Fail ||
    status === TaskStatus.FailRestartable ||
    status === TaskStatus.MarkedAsFailed ||
    status === TaskStatus.Expired
  );
}

export function isTaskActiveStatus(status: TaskStatus): boolean {
  return status === TaskStatus.Started || status === TaskStatus.AvailableForFinish;
}

export function isTaskAvailableStatus(status: TaskStatus): boolean {
  return status === TaskStatus.AvailableForStart || status === TaskStatus.AvailableAfter;
}

export function isRepeatableTaskExpired(
  task: Pick<RepeatableTaskDto, "status" | "endTimeUnix">,
  nowSec?: number
): boolean {
  if (task.status === TaskStatus.Expired) {
    return true;
  }
  const rawEnd =
    task.endTimeUnix ?? (task as { endTimestampUnix?: number | null }).endTimestampUnix ?? null;
  if (typeof rawEnd === "number" && Number.isFinite(rawEnd) && rawEnd > 0) {
    const effectiveNow =
      typeof nowSec === "number" && Number.isFinite(nowSec)
        ? Math.floor(nowSec)
        : Math.floor(Date.now() / 1000);
    return Math.floor(rawEnd) <= effectiveNow;
  }
  return false;
}

export function getTaskStatusLabel(status: TaskStatus, localeCode?: string | null): string {
  switch (status) {
    case TaskStatus.Success:
      return t(localeCode, "status.completed");
    case TaskStatus.AvailableForFinish:
      return t(localeCode, "status.readyToTurnIn");
    case TaskStatus.Started:
      return t(localeCode, "status.inProgress");
    case TaskStatus.AvailableForStart:
      return t(localeCode, "status.available");
    case TaskStatus.AvailableAfter:
      return t(localeCode, "status.timeGated");
    case TaskStatus.FailRestartable:
      return t(localeCode, "status.failedRetry");
    case TaskStatus.Fail:
    case TaskStatus.MarkedAsFailed:
    case TaskStatus.Expired:
      return t(localeCode, "status.failed");
    default:
      return t(localeCode, "status.locked");
  }
}

export function getTaskStatusCategory(status: TaskStatus): TaskStatusCategory {
  if (status === TaskStatus.Success) return "complete";
  if (isTaskActiveStatus(status)) return "active";
  if (isTaskAvailableStatus(status)) return "available";
  if (isTaskFailedStatus(status)) return "failed";
  return "locked";
}

export function getObjectiveProgressSummary(
  task: TaskBranchDto,
  statusMaps: LiveStatusMaps | null | undefined,
  flattened?: readonly FlattenedObjective[]
): { completed: number; total: number; percent: number } {
  const flat = flattened ?? flattenObjectives(task.objectives);
  const trackable = getTrackableObjectives(flat);
  const total = trackable.length;
  if (total === 0) {
    const status = getTaskStatus(task.taskId, statusMaps);
    return {
      completed: status === TaskStatus.Success ? 1 : 0,
      total: 0,
      percent: status === TaskStatus.Success ? 100 : 0,
    };
  }

  const taskStatus = getTaskStatus(task.taskId, statusMaps);
  if (taskStatus === TaskStatus.Success) {
    return { completed: total, total, percent: 100 };
  }

  const completedConditionIds = statusMaps?.completedConditionIdsByTaskId.get(task.taskId);
  let completed = 0;
  for (const obj of trackable) {
    const liveObj = statusMaps?.objectiveById.get(obj.objectiveId);
    if (
      liveObj?.state === ObjectiveProgressState.Complete ||
      (obj.conditionId && completedConditionIds?.has(obj.conditionId))
    ) {
      completed++;
    }
  }

  return {
    completed,
    total,
    percent: Math.round((completed / total) * 100),
  };
}

export function formatDurationSeconds(seconds: number | null | undefined): string {
  if (seconds === null || seconds === undefined || !Number.isFinite(seconds) || seconds <= 0) {
    return "";
  }
  const rounded = Math.round(seconds);
  if (rounded >= 3600) {
    const hours = Math.floor(rounded / 3600);
    const mins = Math.floor((rounded % 3600) / 60);
    return mins > 0 ? `${hours}h ${mins}m` : `${hours}h`;
  }
  if (rounded >= 60) {
    const mins = Math.floor(rounded / 60);
    const secs = rounded % 60;
    return secs > 0 ? `${mins}m ${secs}s` : `${mins}m`;
  }
  return `${rounded}s`;
}

export function formatDurationRangeSeconds(
  minSeconds: number | null | undefined,
  maxSeconds?: number | null
): string {
  const minVal =
    typeof minSeconds === "number" && Number.isFinite(minSeconds) && minSeconds > 0
      ? minSeconds
      : 0;
  const maxVal =
    typeof maxSeconds === "number" && Number.isFinite(maxSeconds) && maxSeconds > 0
      ? maxSeconds
      : 0;

  if (maxVal > minVal) {
    if (minVal <= 0) {
      return formatDurationSeconds(maxVal);
    }
    const minFormatted = formatDurationSeconds(minVal);
    const maxFormatted = formatDurationSeconds(maxVal);
    if (!minFormatted) {
      return maxFormatted;
    }
    return minFormatted === maxFormatted ? minFormatted : `${minFormatted}–${maxFormatted}`;
  }

  return formatDurationSeconds(minSeconds);
}

function resolveTriggerFromTargetStatuses(
  trigger: string | null | undefined,
  targetStatuses?: readonly number[] | null
): string {
  const trimmed = (trigger ?? "").trim();
  if (
    trimmed === "OnAcceptCompleteOrFail" ||
    trimmed === "OnAcceptOrComplete" ||
    trimmed === "OnCompleteOrFail" ||
    trimmed === "OnAccept" ||
    trimmed === "OnFail"
  ) {
    return trimmed;
  }

  if (targetStatuses && targetStatuses.length > 0) {
    const hasAccept =
      targetStatuses.includes(TaskStatus.Started) ||
      targetStatuses.includes(TaskStatus.AvailableForFinish);
    const hasComplete = targetStatuses.includes(TaskStatus.Success);
    const hasFail = targetStatuses.some((st) => isTaskFailedStatus(st as TaskStatus));

    if ((hasAccept && hasComplete && hasFail) || (hasAccept && hasFail)) {
      return "OnAcceptCompleteOrFail";
    }
    if (hasAccept && hasComplete) {
      return "OnAcceptOrComplete";
    }
    if (hasComplete && hasFail) {
      return "OnCompleteOrFail";
    }
    if (hasFail) {
      return "OnFail";
    }
    if (hasAccept) {
      return "OnAccept";
    }
    if (hasComplete) {
      return "OnComplete";
    }
  }

  return trimmed;
}

export function formatTriggerLabel(
  trigger: string | null | undefined,
  localeCode?: string | null,
  targetStatuses?: readonly number[] | null
): string {
  switch (resolveTriggerFromTargetStatuses(trigger, targetStatuses)) {
    case "OnComplete":
    case "Complete":
      return t(localeCode, "trigger.onComplete");
    case "OnAccept":
      return t(localeCode, "trigger.onAccept");
    case "OnFail":
      return t(localeCode, "trigger.onFail");
    case "OnAcceptOrComplete":
      return t(localeCode, "trigger.onAcceptOrComplete");
    case "OnCompleteOrFail":
      return t(localeCode, "trigger.onCompleteOrFail");
    case "OnAcceptCompleteOrFail": {
      const code = normalizeSptLocaleCode(localeCode);
      const dict = LOCALE_DICTIONARIES[code] as Record<string, string | undefined>;
      const enDict = LOCALE_DICTIONARIES.en as Record<string, string | undefined>;
      const translated =
        dict?.["trigger.onAcceptCompleteOrFail"] ?? enDict?.["trigger.onAcceptCompleteOrFail"];
      if (translated) {
        return translated;
      }
      if (code === "en") {
        return "On Accept / Complete / Fail";
      }
      return `${t(localeCode, "trigger.onAcceptOrComplete")} / ${t(localeCode, "trigger.onFail")}`;
    }
    default:
      return t(localeCode, "trigger.prerequisite");
  }
}

export type EdgeTriggerKind = "complete" | "accept" | "fail" | "mixed";

export function classifyEdgeTrigger(
  trigger: string | null | undefined,
  targetStatuses?: readonly number[] | null
): EdgeTriggerKind {
  switch (resolveTriggerFromTargetStatuses(trigger, targetStatuses)) {
    case "OnAccept":
      return "accept";
    case "OnFail":
      return "fail";
    case "OnAcceptOrComplete":
    case "OnCompleteOrFail":
    case "OnAcceptCompleteOrFail":
      return "mixed";
    default:
      return "complete";
  }
}

export function extractMapIdsFromRef(map: MapRefDto | null | undefined): string[] {
  if (!map) return [];
  const result = new Set<string>();
  if (map.ids && map.ids.length > 0) {
    for (const id of map.ids) {
      const norm = normalizeMapBucketId(id);
      if (norm) result.add(norm);
    }
  } else if (map.id) {
    const norm = normalizeMapBucketId(map.id);
    if (norm) result.add(norm);
  }
  return Array.from(result);
}

export function formatMapRefLabel(
  map: MapRefDto | null | undefined,
  mapById?: Map<string, RaidBoardMetaMapDto>
): string {
  if (!map) return "";
  const dedupeNames = (items: readonly string[]): string[] => {
    const seen = new Set<string>();
    const out: string[] = [];
    for (const raw of items) {
      const trimmed = raw?.trim();
      if (!trimmed) continue;
      const key = trimmed.toLowerCase();
      if (seen.has(key)) continue;
      seen.add(key);
      out.push(trimmed);
    }
    return out;
  };
  if (map.names && map.names.length > 0) {
    const clean = dedupeNames(map.names);
    if (clean.length > 0) return clean.join(" / ");
  }
  if (map.name?.trim()) {
    return map.name.trim();
  }
  const ids = extractMapIdsFromRef(map);
  if (ids.length > 0 && mapById) {
    return dedupeNames(ids.map((id) => lookupMapCI(mapById, id)?.name ?? id)).join(" / ");
  }
  return dedupeNames(ids).join(" / ");
}

/**
 * Picks the single active/completed member of a BTR Driver variant family (same
 * task name across mutually exclusive branch IDs) by status priority, returning
 * `null` when all variants are still locked or tied so callers can collapse to
 * the primary summary variant.
 */
export function resolveBtrActiveFamilyMember(
  family: BtrVariantFamily,
  statusMaps: LiveStatusMaps | null | undefined
): string | null {
  let bestId: string | null = null;
  let bestRank = 0;
  let positiveCount = 0;
  let ambiguous = false;

  const rankOf = (s: TaskStatus): number => {
    switch (s) {
      case TaskStatus.Started:
        return 60;
      case TaskStatus.AvailableForFinish:
        return 50;
      case TaskStatus.Success:
        return 40;
      case TaskStatus.AvailableForStart:
      case TaskStatus.AvailableAfter:
        return 30;
      case TaskStatus.Fail:
      case TaskStatus.FailRestartable:
      case TaskStatus.MarkedAsFailed:
      case TaskStatus.Expired:
        return 10;
      default:
        return 0;
    }
  };

  for (const tid of family.taskIds) {
    const st = getTaskStatus(tid, statusMaps);
    if (st > 0) positiveCount++;
    const rank = rankOf(st);
    if (rank > bestRank) {
      bestRank = rank;
      bestId = tid;
      ambiguous = false;
    } else if (rank > 0 && rank === bestRank) {
      ambiguous = true;
    }
  }

  if (bestRank >= 30 && !ambiguous) return bestId;
  if (positiveCount === 1 && bestRank >= 30) return bestId;
  return null;
}

/**
 * Returns true when a BTR Driver variant or mutually exclusive choice sibling
 * should be hidden from active prep/allocation lists because another variant in
 * the same family is active/chosen, pinned, or acts as the default summary card.
 */
export function isInactiveBtrChoiceTask(
  task: TaskBranchDto,
  index: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  pinnedTaskIds?: ReadonlySet<string> | null
): boolean {
  const status = getTaskStatus(task.taskId, statusMaps);
  if (isTaskActiveStatus(status) || status === TaskStatus.Success) {
    return false;
  }
  if (isTaskFailedStatus(status)) {
    return true;
  }

  const btrFamily = index.btrFamilyByTaskId.get(task.taskId);
  if (btrFamily) {
    const activeMember = resolveBtrActiveFamilyMember(btrFamily, statusMaps);
    if (activeMember) {
      return task.taskId !== activeMember;
    }
    if (pinnedTaskIds && btrFamily.taskIds.some((id) => pinnedTaskIds.has(id))) {
      return !pinnedTaskIds.has(task.taskId);
    }
    return task.taskId !== btrFamily.summaryTaskId;
  }

  const isBtrTask = task.traderId.trim().toLowerCase() === BTR_DRIVER_TRADER_ID;
  const checkConsequenceTrigger = (
    targetTaskId: string,
    targetStatuses: readonly number[] | null | undefined,
    treatStartedAsChosen: boolean
  ): boolean => {
    const siblingStatus = getTaskStatus(targetTaskId, statusMaps);
    if (treatStartedAsChosen) {
      if (isTaskActiveStatus(siblingStatus) || siblingStatus === TaskStatus.Success) {
        return true;
      }
    }
    if (targetStatuses && targetStatuses.length > 0) {
      if (targetStatuses.includes(siblingStatus)) {
        return true;
      }
      if (
        targetStatuses.includes(TaskStatus.Started) &&
        (siblingStatus === TaskStatus.AvailableForFinish || siblingStatus === TaskStatus.Success)
      ) {
        return true;
      }
      if (
        isTaskFailedStatus(siblingStatus) &&
        targetStatuses.some((st) => isTaskFailedStatus(st as TaskStatus))
      ) {
        return true;
      }
      return false;
    }
    return siblingStatus === TaskStatus.Success;
  };

  for (const rule of task.failRules ?? []) {
    const cat = rule.category.trim().toLowerCase();
    if (cat !== "questconsequence" && cat !== "taskconsequence") continue;
    const siblingId = rule.targetTaskId?.trim();
    if (!siblingId || siblingId === task.taskId) continue;
    const sibling = lookupMapCI(index.taskById, siblingId);
    const isBtrChoicePair =
      isBtrTask || sibling?.traderId.trim().toLowerCase() === BTR_DRIVER_TRADER_ID;
    if (checkConsequenceTrigger(siblingId, rule.targetStatuses, isBtrChoicePair)) {
      return true;
    }
  }

  if (isBtrTask) {
    const incoming = getIncomingFailRulesByTargetTaskId(index).get(task.taskId);
    if (incoming && incoming.length > 0) {
      const checkedVictims = new Set<string>();
      for (const entry of incoming) {
        if (entry.victimTaskId === task.taskId || checkedVictims.has(entry.victimTaskId)) {
          continue;
        }
        checkedVictims.add(entry.victimTaskId);
        const siblingStatus = getTaskStatus(entry.victimTaskId, statusMaps);
        if (isTaskActiveStatus(siblingStatus) || siblingStatus === TaskStatus.Success) {
          return true;
        }
      }
    }
  }

  return false;
}

export type GunsmithGroup = "gunsmith" | "gunsmith_master" | "other";

export interface GunsmithTaskEntry {
  task: TaskBranchDto;
  title: string;
  partNumber: number | null;
  group: GunsmithGroup;
  objectives: TaskConditionNodeDto[];
}

export function extractGunsmithTasks(index: BuiltTaskIndex): GunsmithTaskEntry[] {
  const raw: GunsmithTaskEntry[] = [];
  const gunsmithWordRe = /\bgunsmith\b/i;
  const gunsmithMasterRe = /\bgunsmith\s+master\b/i;
  const partNumberRe = /\bpart\s*(\d+)\b/i;

  for (const task of index.allTasks) {
    const internalName = task.taskName?.trim() ?? "";
    const title = getTaskDisplayTitle(task);
    const flat =
      index.flattenedObjectivesByTaskId.get(task.taskId) ?? flattenObjectives(task.objectives);

    const isWeaponAssemblyType = (task.taskType ?? "").trim().toLowerCase() === "weaponassembly";
    const hasWeaponAssemblyObj = flat.some(({ node }) => node.weaponAssembly != null);
    const matchesGunsmithName = gunsmithWordRe.test(internalName) || gunsmithWordRe.test(title);

    if (!isWeaponAssemblyType && !hasWeaponAssemblyObj && !matchesGunsmithName) {
      continue;
    }

    // Mods such as QCAdjustments (gunsmith.replace_tasks) can strip WeaponAssembly conditions
    // and replace them with combat kill tasks while keeping the Gunsmith title/type.
    // Skip those replaced tasks so the Gunsmith workbench does not render hollow 0/0 builds.
    if (!hasWeaponAssemblyObj && flat.length > 0) {
      continue;
    }

    const isMaster = gunsmithMasterRe.test(internalName) || gunsmithMasterRe.test(title);
    const group: GunsmithGroup = isMaster
      ? "gunsmith_master"
      : matchesGunsmithName
        ? "gunsmith"
        : "other";

    const match = partNumberRe.exec(internalName) ?? partNumberRe.exec(title);
    const partNumber = match ? Number.parseInt(match[1], 10) : null;
    raw.push({
      task,
      title,
      partNumber: Number.isFinite(partNumber) ? partNumber : null,
      group,
      objectives: getTrackableObjectives(flat),
    });
  }

  const sortBucket = (
    bucket: GunsmithTaskEntry[],
    preferPartNumberFirst: boolean
  ): GunsmithTaskEntry[] => {
    if (bucket.length <= 1) return bucket;
    const entryMap = new Map(bucket.map((e) => [e.task.taskId, e]));
    const inDegree = new Map<string, number>();
    const children = new Map<string, string[]>();
    for (const e of bucket) {
      inDegree.set(e.task.taskId, 0);
      children.set(e.task.taskId, []);
    }

    for (const e of bucket) {
      const seen = new Set<string>();
      const stack = [...(e.task.prerequisiteTaskIds ?? [])];
      const visited = new Set<string>();
      while (stack.length > 0) {
        const pid = stack.pop();
        if (!pid || visited.has(pid)) continue;
        visited.add(pid);
        if (pid !== e.task.taskId && entryMap.has(pid) && !seen.has(pid)) {
          seen.add(pid);
          inDegree.set(e.task.taskId, (inDegree.get(e.task.taskId) ?? 0) + 1);
          children.get(pid)?.push(e.task.taskId);
        }
        const parent = index.taskById.get(pid);
        if (parent) {
          for (const grand of parent.prerequisiteTaskIds ?? []) {
            stack.push(grand);
          }
        }
      }
    }

    // Gunsmith parts share prerequisite chains and minLevel progression, so level
    // breaks ties before part number; Gunsmith Master tasks unlock in parallel at
    // similar levels, so part number is preferred first for readable numeric order.
    const compareEntries = (a: GunsmithTaskEntry, b: GunsmithTaskEntry): number => {
      const lvlA = a.task.minLevel ?? Number.MAX_SAFE_INTEGER;
      const lvlB = b.task.minLevel ?? Number.MAX_SAFE_INTEGER;
      const poolLlA = a.task.questPool?.loyaltyLevel ?? Number.MAX_SAFE_INTEGER;
      const poolLlB = b.task.questPool?.loyaltyLevel ?? Number.MAX_SAFE_INTEGER;
      const poolWaveA = a.task.questPool?.waveThreshold ?? Number.MAX_SAFE_INTEGER;
      const poolWaveB = b.task.questPool?.waveThreshold ?? Number.MAX_SAFE_INTEGER;
      const pA = a.partNumber ?? Number.MAX_SAFE_INTEGER;
      const pB = b.partNumber ?? Number.MAX_SAFE_INTEGER;
      if (preferPartNumberFirst) {
        if (pA !== pB) return pA - pB;
        if (lvlA !== lvlB) return lvlA - lvlB;
        if (poolLlA !== poolLlB) return poolLlA - poolLlB;
        if (poolWaveA !== poolWaveB) return poolWaveA - poolWaveB;
      } else {
        if (lvlA !== lvlB) return lvlA - lvlB;
        if (poolLlA !== poolLlB) return poolLlA - poolLlB;
        if (poolWaveA !== poolWaveB) return poolWaveA - poolWaveB;
        if (pA !== pB) return pA - pB;
      }
      return a.title.localeCompare(b.title, undefined, { numeric: true, sensitivity: "base" });
    };

    const remaining = new Set(bucket.map((e) => e.task.taskId));
    const ordered: GunsmithTaskEntry[] = [];

    while (remaining.size > 0) {
      const ready = Array.from(remaining)
        .filter((id) => (inDegree.get(id) ?? 0) === 0)
        .map((id) => entryMap.get(id))
        .filter((e): e is GunsmithTaskEntry => e !== undefined)
        .sort(compareEntries);

      const next =
        ready.length > 0
          ? ready[0]
          : Array.from(remaining)
              .map((id) => entryMap.get(id))
              .filter((e): e is GunsmithTaskEntry => e !== undefined)
              .sort(compareEntries)[0];
      if (!next) break;

      remaining.delete(next.task.taskId);
      ordered.push(next);

      for (const childId of children.get(next.task.taskId) ?? []) {
        if (remaining.has(childId)) {
          inDegree.set(childId, Math.max(0, (inDegree.get(childId) ?? 0) - 1));
        }
      }
    }

    return ordered;
  };

  return [
    ...sortBucket(
      raw.filter((e) => e.group === "gunsmith"),
      false
    ),
    ...sortBucket(
      raw.filter((e) => e.group === "gunsmith_master"),
      true
    ),
    ...sortBucket(
      raw.filter((e) => e.group === "other"),
      false
    ),
  ];
}

export function dedupeLinks(links: readonly TaskLinkDtoV2[] | null | undefined): TaskLinkDtoV2[] {
  const map = new Map<string, TaskLinkDtoV2>();
  for (const link of links ?? []) {
    if (!link.sourceTaskId || !link.targetTaskId) continue;
    const key = `${link.sourceTaskId}->${link.targetTaskId}`;
    if (!map.has(key)) {
      map.set(key, link);
    }
  }
  return Array.from(map.values());
}

export function formatRewardAmount(reward: TaskRewardDto, localeCode?: string | null): string {
  if (reward.amount === null || reward.amount === undefined) {
    return "";
  }
  const tpl = reward.sourceItemTpl?.trim().toLowerCase();
  const label = reward.label?.toLowerCase() ?? "";
  const formatted = new Intl.NumberFormat(getBcp47LocaleTag(localeCode)).format(reward.amount);
  if (tpl === ROUBLES_TPL || (!tpl && label.includes("roubles"))) {
    return `₽${formatted}`;
  }
  if (tpl === DOLLARS_TPL || (!tpl && label.includes("dollars"))) {
    return `$${formatted}`;
  }
  if (tpl === EUROS_TPL || (!tpl && label.includes("euros"))) {
    return `€${formatted}`;
  }
  return formatted;
}

export function isTraderLocked(
  traderId: string,
  traderStatusById?: ReadonlyMap<string, TaskStatusTraderInfoDto> | null
): boolean {
  if (!traderId || !traderStatusById) {
    return false;
  }
  const info = lookupMapCI(traderStatusById, traderId);
  if (!info) {
    return false;
  }
  return !info.unlocked || info.disabled;
}

export function findStoryTraderUnlock(
  traderId: string,
  storyIndex?: StoryIndexResponseDto | null
): StoryTraderUnlockDto | null {
  const targetId = traderId.trim().toLowerCase();
  if (!targetId || !storyIndex?.traderUnlocks?.length) {
    return null;
  }
  return storyIndex.traderUnlocks.find((u) => u.traderId.trim().toLowerCase() === targetId) ?? null;
}

export function findTraderUnlockTask(
  traderId: string,
  taskIndex: BuiltTaskIndex,
  _traderStatusById?: ReadonlyMap<string, TaskStatusTraderInfoDto> | null,
  statusMaps?: LiveStatusMaps | null,
  storyIndex?: StoryIndexResponseDto | null
): TaskBranchDto | null {
  const targetId = traderId.trim().toLowerCase();
  if (!targetId) {
    return null;
  }

  const trader = lookupMapCI(taskIndex.traderById, traderId);
  const normalizedTraderName = trader?.name?.trim().toLowerCase() ?? "";

  let fallbackFailed: TaskBranchDto | null = null;
  for (const task of taskIndex.allTasks) {
    const matches = (task.rewards ?? []).some((reward) => {
      if (reward.type.trim().toLowerCase() !== "traderunlock") {
        return false;
      }
      const rewardTargetId = reward.targetTraderId?.trim().toLowerCase();
      if (rewardTargetId) {
        return rewardTargetId === targetId;
      }
      if (!normalizedTraderName) {
        return false;
      }
      return (reward.label ?? "").trim().toLowerCase().includes(normalizedTraderName);
    });

    if (!matches) {
      continue;
    }

    const isFailed = statusMaps
      ? isTaskFailedStatus(getTaskStatus(task.taskId, statusMaps))
      : task.completionState?.trim().toLowerCase() === "fail";
    if (!isFailed) {
      return task;
    }
    if (!fallbackFailed) {
      fallbackFailed = task;
    }
  }

  if (fallbackFailed) {
    return fallbackFailed;
  }

  const storyUnlock = findStoryTraderUnlock(traderId, storyIndex);
  if (storyUnlock?.stepId) {
    return lookupMapCI(taskIndex.taskById, storyUnlock.stepId) ?? null;
  }

  return null;
}

export type TraderAccessKind = "unlocked" | "trader_locked" | "tasks_locked";

export interface TraderAccessInfo {
  kind: TraderAccessKind;
  unlockLevel: number | null;
  unlockTaskId: string | null;
  unlockTaskTitle: string | null;
  storyUnlock?: StoryTraderUnlockDto | null;
  activeOrAvailableCount: number;
  completedCount: number;
  lockedTaskCount: number;
}

const KNOWN_TRADER_UNLOCK_TASK_FALLBACKS: Record<string, readonly string[]> = {
  // Jaeger <- Introduction
  [JAEGER_TRADER_ID]: [JAEGER_INTRODUCTION_TASK_ID],
};

export function isTaskLinkSatisfied(
  link: Pick<TaskLinkDtoV2, "sourceTaskId" | "trigger" | "targetStatuses">,
  statusMaps: LiveStatusMaps | Map<string, TaskStatus> | null | undefined,
  targetTask?: Pick<TaskBranchDto, "startRequirements"> | null
): boolean {
  const status = getTaskStatus(link.sourceTaskId, statusMaps);
  const targetStatuses =
    link.targetStatuses && link.targetStatuses.length > 0
      ? link.targetStatuses
      : (targetTask?.startRequirements ?? []).find(
          (r) => r.taskId === link.sourceTaskId && r.statuses && r.statuses.length > 0
        )?.statuses;

  if (targetStatuses && targetStatuses.length > 0) {
    if (targetStatuses.includes(status)) {
      return true;
    }
    if (
      isTaskFailedStatus(status) &&
      targetStatuses.some((st) => isTaskFailedStatus(st as TaskStatus))
    ) {
      return true;
    }
    if (
      (status === TaskStatus.AvailableForFinish || status === TaskStatus.Success) &&
      targetStatuses.includes(TaskStatus.Started)
    ) {
      return true;
    }
    if (status === TaskStatus.Success && targetStatuses.includes(TaskStatus.AvailableForFinish)) {
      return true;
    }
    if (
      status === TaskStatus.Started &&
      (link.trigger ?? "").trim() === "OnAcceptCompleteOrFail" &&
      targetStatuses.includes(TaskStatus.AvailableForFinish)
    ) {
      return true;
    }
    return false;
  }

  switch ((link.trigger ?? "").trim()) {
    case "OnFail":
      return isTaskFailedStatus(status);
    case "OnAccept":
    case "OnAcceptOrComplete":
      return (
        status === TaskStatus.Started ||
        status === TaskStatus.AvailableForFinish ||
        status === TaskStatus.Success
      );
    case "OnCompleteOrFail":
      return status === TaskStatus.Success || isTaskFailedStatus(status);
    case "OnAcceptCompleteOrFail":
      return (
        status === TaskStatus.Started ||
        status === TaskStatus.AvailableForFinish ||
        status === TaskStatus.Success ||
        isTaskFailedStatus(status)
      );
    default:
      return status === TaskStatus.Success;
  }
}

export function isPrerequisiteTaskMet(
  task: TaskBranchDto,
  prereqId: string,
  statusMaps: LiveStatusMaps | Map<string, TaskStatus> | null | undefined
): boolean {
  const edge = (task.unlockedBy ?? []).find((e) => e.sourceTaskId === prereqId);
  if (edge) {
    return isTaskLinkSatisfied(edge, statusMaps, task);
  }
  return isTaskLinkSatisfied(
    {
      sourceTaskId: prereqId,
      trigger: "OnComplete",
      targetStatuses: null,
    },
    statusMaps,
    task
  );
}

function getUnmetPrerequisites(
  task: TaskBranchDto,
  traderId: string,
  taskIndex: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined
): Array<{ taskId: string; task: TaskBranchDto | null; isCrossTrader: boolean }> {
  const seen = new Set<string>();
  const unmet: Array<{ taskId: string; task: TaskBranchDto | null; isCrossTrader: boolean }> = [];
  const normTraderId = traderId.trim().toLowerCase();

  for (const rawPid of task.prerequisiteTaskIds ?? []) {
    const pid = rawPid.trim();
    if (!pid || seen.has(pid)) continue;
    seen.add(pid);
    if (isPrerequisiteTaskMet(task, pid, statusMaps)) continue;
    const prereqTask = lookupMapCI(taskIndex.taskById, pid) ?? null;
    const isCrossTrader = prereqTask
      ? prereqTask.traderId.trim().toLowerCase() !== normTraderId
      : false;
    unmet.push({ taskId: pid, task: prereqTask, isCrossTrader });
  }

  unmet.sort((a, b) => {
    if (a.isCrossTrader !== b.isCrossTrader) return a.isCrossTrader ? -1 : 1;
    const lvlA = a.task?.minLevel ?? Number.MAX_SAFE_INTEGER;
    const lvlB = b.task?.minLevel ?? Number.MAX_SAFE_INTEGER;
    if (lvlA !== lvlB) return lvlA - lvlB;
    const titleA = a.task ? getTaskDisplayTitle(a.task) : a.taskId;
    const titleB = b.task ? getTaskDisplayTitle(b.task) : b.taskId;
    return titleA.localeCompare(titleB);
  });

  return unmet;
}

export function getTraderAccessState(
  traderId: string,
  traderTasks: readonly TaskBranchDto[],
  taskIndex: BuiltTaskIndex,
  statusMaps: LiveStatusMaps,
  traderStatusById: ReadonlyMap<string, TaskStatusTraderInfoDto>,
  playerLevel: number,
  storyIndex?: StoryIndexResponseDto | null
): TraderAccessInfo {
  let activeOrAvailableCount = 0;
  let completedCount = 0;
  let lockedTaskCount = 0;

  for (const task of traderTasks) {
    const cat = getTaskStatusCategory(getTaskStatus(task.taskId, statusMaps));
    if (cat === "active" || cat === "available") {
      activeOrAvailableCount++;
    } else if (cat === "complete") {
      completedCount++;
    } else if (cat === "locked") {
      lockedTaskCount++;
    }
  }

  const normTraderId = traderId.trim().toLowerCase();
  const traderStatus = lookupMapCI(traderStatusById, traderId);
  const traderLocked = traderStatus ? !traderStatus.unlocked || traderStatus.disabled : false;

  if (traderLocked) {
    const storyUnlock = findStoryTraderUnlock(traderId, storyIndex);
    let unlockTask = findTraderUnlockTask(
      traderId,
      taskIndex,
      traderStatusById,
      statusMaps,
      storyIndex
    );
    if (!unlockTask) {
      for (const fallbackId of KNOWN_TRADER_UNLOCK_TASK_FALLBACKS[normTraderId] ?? []) {
        const candidate = lookupMapCI(taskIndex.taskById, fallbackId);
        if (candidate) {
          unlockTask = candidate;
          break;
        }
      }
    }
    if (
      !unlockTask &&
      taskIndex.lightkeeperTraderId?.trim().toLowerCase() === normTraderId &&
      taskIndex.lightkeeperUnlockTaskId
    ) {
      const lkRoot = lookupMapCI(taskIndex.taskById, taskIndex.lightkeeperUnlockTaskId);
      if (lkRoot) {
        if (lkRoot.traderId.trim().toLowerCase() !== normTraderId) {
          unlockTask = lkRoot;
        } else {
          const unmet = getUnmetPrerequisites(lkRoot, traderId, taskIndex, statusMaps);
          unlockTask = unmet[0]?.task ?? lkRoot;
        }
      }
    }

    const unlockLevel =
      unlockTask?.minLevel != null && unlockTask.minLevel > playerLevel
        ? unlockTask.minLevel
        : null;

    return {
      kind: "trader_locked",
      unlockLevel,
      unlockTaskId: unlockTask?.taskId ?? null,
      unlockTaskTitle: unlockTask
        ? getTaskDisplayTitle(unlockTask)
        : storyUnlock
          ? `${storyUnlock.chapterName}: ${storyUnlock.stepTitle}`
          : null,
      ...(storyUnlock ? { storyUnlock } : {}),
      activeOrAvailableCount,
      completedCount,
      lockedTaskCount,
    };
  }

  if (activeOrAvailableCount === 0 && completedCount === 0 && lockedTaskCount > 0) {
    const traderTaskIdSet = new Set(traderTasks.map((q) => q.taskId));
    const rootsRaw = traderTasks.filter(
      (q) => !(q.prerequisiteTaskIds ?? []).some((pid) => traderTaskIdSet.has(pid))
    );
    const candidates = (rootsRaw.length > 0 ? rootsRaw : [...traderTasks]).map((task) => ({
      task,
      unmet: getUnmetPrerequisites(task, traderId, taskIndex, statusMaps),
    }));

    candidates.sort((a, b) => {
      const lvlDiff = (a.task.minLevel ?? 0) - (b.task.minLevel ?? 0);
      if (lvlDiff !== 0) return lvlDiff;
      const unmetDiff = a.unmet.length - b.unmet.length;
      if (unmetDiff !== 0) return unmetDiff;
      return getTaskDisplayTitle(a.task).localeCompare(getTaskDisplayTitle(b.task));
    });

    const earliest = candidates[0];
    if (earliest) {
      const { task: root, unmet } = earliest;
      const unlockLevel =
        root.minLevel != null && root.minLevel > playerLevel ? root.minLevel : null;

      if (unmet.length > 0) {
        const primaryUnmet = unmet[0];
        return {
          kind: "tasks_locked",
          unlockLevel,
          unlockTaskId: primaryUnmet.task?.taskId ?? primaryUnmet.taskId,
          unlockTaskTitle: primaryUnmet.task
            ? getTaskDisplayTitle(primaryUnmet.task)
            : primaryUnmet.taskId,
          activeOrAvailableCount,
          completedCount,
          lockedTaskCount,
        };
      }

      return {
        kind: "tasks_locked",
        unlockLevel,
        unlockTaskId: root.taskId,
        unlockTaskTitle: getTaskDisplayTitle(root),
        activeOrAvailableCount,
        completedCount,
        lockedTaskCount,
      };
    }
  }

  return {
    kind: "unlocked",
    unlockLevel: null,
    unlockTaskId: null,
    unlockTaskTitle: null,
    activeOrAvailableCount,
    completedCount,
    lockedTaskCount,
  };
}

export function pickDefaultTraderId(
  taskIndex: BuiltTaskIndex,
  statusMaps?: LiveStatusMaps | null,
  traderStatusById?: ReadonlyMap<string, TaskStatusTraderInfoDto> | null
): string {
  if (taskIndex.traders.length === 0) {
    return "";
  }

  const hasPlayableByTrader = new Set<string>();
  const hasAnyTasksByTrader = new Set<string>();
  for (const task of taskIndex.allTasks) {
    const tLower = task.traderId.trim().toLowerCase();
    hasAnyTasksByTrader.add(tLower);
    const st = getTaskStatus(task.taskId, statusMaps);
    if (isTaskActiveStatus(st) || isTaskAvailableStatus(st)) {
      hasPlayableByTrader.add(tLower);
    }
  }

  for (const trader of taskIndex.traders) {
    if (isTraderLocked(trader.traderId, traderStatusById)) continue;
    if (hasPlayableByTrader.has(trader.traderId.trim().toLowerCase())) {
      return trader.traderId;
    }
  }

  for (const trader of taskIndex.traders) {
    if (isTraderLocked(trader.traderId, traderStatusById)) continue;
    if (hasAnyTasksByTrader.has(trader.traderId.trim().toLowerCase())) {
      return trader.traderId;
    }
  }

  for (const trader of taskIndex.traders) {
    if (!isTraderLocked(trader.traderId, traderStatusById)) {
      return trader.traderId;
    }
  }

  return taskIndex.traders[0]?.traderId ?? "";
}
