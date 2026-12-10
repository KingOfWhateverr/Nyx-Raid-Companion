import { getBcp47LocaleTag, t } from "../i18n";
import type {
  MapRefDto,
  QuestBoardMetaDto,
  QuestBoardMetaMapDto,
  QuestBoardMetaTraderDto,
  QuestBranchDto,
  QuestConditionNodeDto,
  QuestLinkDtoV2,
  QuestRewardDto,
  QuestStatusObjectiveDto,
  QuestStatusQuestDto,
  QuestStatusTraderInfoDto,
  QuestTreeIndexResponseDto,
} from "../types/api";
import { ObjectiveProgressState, QuestStatus } from "../types/api";

export type QuestStatusCategory = "complete" | "active" | "available" | "failed" | "locked";

export interface FlattenedObjective {
  node: QuestConditionNodeDto;
  depth: number;
  isLeaf: boolean;
}

export interface LiveStatusMaps {
  questStatusById: Map<string, QuestStatus>;
  questDataById: Map<string, QuestStatusQuestDto>;
  objectiveById: Map<string, QuestStatusObjectiveDto>;
  completedConditionIdsByQuestId: Map<string, Set<string>>;
  availableAfterUnlockUnixByQuestId: Map<string, number>;
}

export interface BtrVariantFamily {
  familyKey: string;
  questName: string;
  summaryQuestId: string;
  questIds: string[];
}

export interface BuiltQuestIndex {
  indexVersion: string;
  collectorQuestId: string;
  questById: Map<string, QuestBranchDto>;
  allQuests: QuestBranchDto[];
  traders: QuestBoardMetaTraderDto[];
  traderById: Map<string, QuestBoardMetaTraderDto>;
  traderColorById: Map<string, string>;
  maps: QuestBoardMetaMapDto[];
  mapById: Map<string, QuestBoardMetaMapDto>;
  specialItemTplSet: Set<string>;
  dependentsByQuestId: Map<string, string[]>;
  kappaRequiredIds: Set<string>;
  kappaChainIds: Set<string>;
  lightkeeperTraderId: string | null;
  lightkeeperUnlockQuestId: string | null;
  lightkeeperChainIds: Set<string>;
  btrFamilyByQuestId: Map<string, BtrVariantFamily>;
  flattenedObjectivesByQuestId: Map<string, FlattenedObjective[]>;
}

const KNOWN_TRADER_COLORS: Record<string, string> = {
  prapor: "#f97316",
  therapist: "#22c55e",
  skier: "#06b6d4",
  peacekeeper: "#3b82f6",
  mechanic: "#a855f7",
  ragman: "#ec4899",
  jaeger: "#eab308",
  fence: "#9ca3af",
  lightkeeper: "#14b8a6",
  "btr-driver": "#ef4444",
  ref: "#84cc16",
};

const MODDED_TRADER_PALETTE = [
  "#38bdf8",
  "#fb7185",
  "#c084fc",
  "#34d399",
  "#fbbf24",
  "#f472b6",
  "#818cf8",
  "#2dd4bf",
];

const NON_RAID_MAP_IDS = new Set([
  "any",
  "__unresolved__",
  "any_location",
  "skill_progress",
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

export const BTR_DRIVER_TRADER_ID = "656f0f98d80a697f855d34b1";
export const LIGHTKEEPER_TRADER_ID = "638f541a29ffd1183d187f57";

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
  if (lower === "sandbox_high" || lower === "sandbox") {
    return "sandbox";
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

export function getQuestDisplayTitle(
  quest: Pick<QuestBranchDto, "questId" | "title" | "questName">
): string {
  const title = quest.title?.trim();
  if (title) {
    return title;
  }
  const name = quest.questName?.trim();
  if (name) {
    return name;
  }
  return quest.questId || "(Unknown quest)";
}

export function flattenObjectives(
  roots: readonly QuestConditionNodeDto[] | null | undefined
): FlattenedObjective[] {
  if (!roots || roots.length === 0) {
    return [];
  }
  const out: FlattenedObjective[] = [];
  const visit = (node: QuestConditionNodeDto, depth: number) => {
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
): QuestConditionNodeDto[] {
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

function resolveTraderColor(trader: QuestBoardMetaTraderDto): string {
  const bySlug = KNOWN_TRADER_COLORS[trader.slug.toLowerCase()];
  if (bySlug) {
    return bySlug;
  }
  const idx = hashString(trader.traderId) % MODDED_TRADER_PALETTE.length;
  return MODDED_TRADER_PALETTE[idx] ?? "#64748b";
}

function collectAncestorSet(
  startIds: string[],
  questById: Map<string, QuestBranchDto>,
  includeStart: boolean
): Set<string> {
  const result = new Set<string>();
  const visited = new Set<string>();
  const stack: string[] = [...startIds];

  if (includeStart) {
    for (const id of startIds) {
      if (questById.has(id)) {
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

    const quest = questById.get(currentId);
    if (!quest) {
      continue;
    }

    const prereqIds = new Set<string>();
    for (const pid of quest.prerequisiteQuestIds ?? []) {
      if (pid) prereqIds.add(pid);
    }
    for (const edge of quest.unlockedBy ?? []) {
      if (edge.sourceQuestId) prereqIds.add(edge.sourceQuestId);
    }

    for (const pid of prereqIds) {
      if (!questById.has(pid)) {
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

function buildTraderFallbackList(tree: QuestTreeIndexResponseDto): QuestBoardMetaTraderDto[] {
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

function detectLightkeeperInfo(
  traders: QuestBoardMetaTraderDto[],
  questById: Map<string, QuestBranchDto>,
  allQuests: QuestBranchDto[]
): {
  lightkeeperTraderId: string | null;
  lightkeeperUnlockQuestId: string | null;
  lightkeeperChainIds: Set<string>;
} {
  const lkTrader =
    traders.find((t) => t.traderId.toLowerCase() === LIGHTKEEPER_TRADER_ID) ??
    traders.find((t) => t.slug.toLowerCase() === "lightkeeper") ??
    traders.find((t) => t.name.toLowerCase() === "lightkeeper") ??
    null;

  if (!lkTrader) {
    return {
      lightkeeperTraderId: null,
      lightkeeperUnlockQuestId: null,
      lightkeeperChainIds: new Set<string>(),
    };
  }

  const lkQuests = allQuests.filter((q) => q.traderId === lkTrader.traderId);
  if (lkQuests.length === 0) {
    return {
      lightkeeperTraderId: lkTrader.traderId,
      lightkeeperUnlockQuestId: null,
      lightkeeperChainIds: new Set<string>(),
    };
  }

  const lkQuestIdSet = new Set(lkQuests.map((q) => q.questId));
  // Root Lightkeeper quests are those with no same-trader Lightkeeper prerequisite
  const lkRoots = lkQuests.filter((q) => {
    const prereqs = new Set<string>(q.prerequisiteQuestIds ?? []);
    for (const edge of q.unlockedBy ?? []) {
      if (edge.sourceQuestId) prereqs.add(edge.sourceQuestId);
    }
    for (const pid of prereqs) {
      if (lkQuestIdSet.has(pid)) {
        return false;
      }
    }
    return true;
  });

  const candidateRoots = lkRoots.length > 0 ? lkRoots : [lkQuests[0]];
  let bestRoot = candidateRoots[0];
  let bestChain = collectAncestorSet([bestRoot.questId], questById, true);

  for (let i = 1; i < candidateRoots.length; i++) {
    const candidate = candidateRoots[i];
    const chain = collectAncestorSet([candidate.questId], questById, true);
    if (chain.size > bestChain.size) {
      bestRoot = candidate;
      bestChain = chain;
    }
  }

  const fullLkChain = collectAncestorSet(
    lkQuests.map((q) => q.questId),
    questById,
    true
  );

  return {
    lightkeeperTraderId: lkTrader.traderId,
    lightkeeperUnlockQuestId: bestRoot.questId,
    lightkeeperChainIds: fullLkChain,
  };
}

export function buildQuestIndex(
  tree: QuestTreeIndexResponseDto,
  meta?: QuestBoardMetaDto | null
): BuiltQuestIndex {
  const traders = [...(meta?.traders?.length ? meta.traders : buildTraderFallbackList(tree))].sort(
    (a, b) => a.order - b.order || a.name.localeCompare(b.name)
  );
  const traderById = new Map<string, QuestBoardMetaTraderDto>();
  const traderColorById = new Map<string, string>();
  const traderOrderMap = new Map<string, number>();

  for (const trader of traders) {
    traderById.set(trader.traderId, trader);
    traderColorById.set(trader.traderId, resolveTraderColor(trader));
    traderOrderMap.set(trader.traderId, trader.order);
  }

  const maps = [...(meta?.maps ?? [])].sort(
    (a, b) => a.order - b.order || a.name.localeCompare(b.name)
  );
  const mapById = new Map<string, QuestBoardMetaMapDto>();
  for (const map of maps) {
    mapById.set(map.mapId, map);
  }

  const specialItemTplSet = new Set<string>(
    (meta?.specialItemTpls ?? []).map((tpl) => tpl.trim().toLowerCase()).filter(Boolean)
  );

  const questById = new Map<string, QuestBranchDto>();
  const allQuestsRaw: QuestBranchDto[] = [];
  const flattenedObjectivesByQuestId = new Map<string, FlattenedObjective[]>();

  for (const trader of tree.traders) {
    if (!traderById.has(trader.traderId)) {
      const name = trader.name?.trim() || trader.traderId;
      const fallback: QuestBoardMetaTraderDto = {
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

    for (const quest of trader.quests) {
      if (!quest.questId || questById.has(quest.questId)) {
        continue;
      }
      questById.set(quest.questId, quest);
      allQuestsRaw.push(quest);
      flattenedObjectivesByQuestId.set(quest.questId, flattenObjectives(quest.objectives));
    }
  }

  const allQuests = [...allQuestsRaw].sort((a, b) => {
    const orderDiff =
      (traderOrderMap.get(a.traderId) ?? 999) - (traderOrderMap.get(b.traderId) ?? 999);
    if (orderDiff !== 0) return orderDiff;
    const lvlA = a.minLevel ?? 999;
    const lvlB = b.minLevel ?? 999;
    if (lvlA !== lvlB) return lvlA - lvlB;
    return getQuestDisplayTitle(a).localeCompare(getQuestDisplayTitle(b));
  });

  const dependentsByQuestId = new Map<string, string[]>();
  for (const q of allQuests) {
    dependentsByQuestId.set(q.questId, []);
  }
  for (const q of allQuests) {
    const seenPrereqs = new Set<string>();
    for (const pid of q.prerequisiteQuestIds ?? []) {
      if (pid && questById.has(pid) && !seenPrereqs.has(pid)) {
        seenPrereqs.add(pid);
        dependentsByQuestId.get(pid)?.push(q.questId);
      }
    }
    for (const edge of q.unlockedBy ?? []) {
      if (
        edge.sourceQuestId &&
        questById.has(edge.sourceQuestId) &&
        !seenPrereqs.has(edge.sourceQuestId)
      ) {
        seenPrereqs.add(edge.sourceQuestId);
        dependentsByQuestId.get(edge.sourceQuestId)?.push(q.questId);
      }
    }
  }

  const collectorQuestId = meta?.collectorQuestId || "5c51aac186f77432ea65c552";
  const kappaChainIds = collectAncestorSet([collectorQuestId], questById, true);
  // Required quests for Kappa = Collector + all its prerequisites
  const kappaRequiredIds = new Set<string>(kappaChainIds);

  const lk = detectLightkeeperInfo(traders, questById, allQuests);

  // BTR variant family detection (same QuestName across BTR Driver variants)
  const btrGroups = new Map<string, QuestBranchDto[]>();
  for (const q of allQuests) {
    if (q.traderId.toLowerCase() === BTR_DRIVER_TRADER_ID && q.questName?.trim()) {
      const key = q.questName.trim();
      const list = btrGroups.get(key) ?? [];
      list.push(q);
      btrGroups.set(key, list);
    }
  }
  const btrFamilyByQuestId = new Map<string, BtrVariantFamily>();
  for (const [questName, members] of btrGroups.entries()) {
    if (members.length <= 1) continue;
    const questIds = members.map((m) => m.questId);
    const family: BtrVariantFamily = {
      familyKey: `btr-family::${questName}`,
      questName,
      summaryQuestId: questIds[0],
      questIds,
    };
    for (const qid of questIds) {
      btrFamilyByQuestId.set(qid, family);
    }
  }

  return {
    indexVersion: tree.indexVersion,
    collectorQuestId,
    questById,
    allQuests,
    traders,
    traderById,
    traderColorById,
    maps,
    mapById,
    specialItemTplSet,
    dependentsByQuestId,
    kappaRequiredIds,
    kappaChainIds,
    lightkeeperTraderId: lk.lightkeeperTraderId,
    lightkeeperUnlockQuestId: lk.lightkeeperUnlockQuestId,
    lightkeeperChainIds: lk.lightkeeperChainIds,
    btrFamilyByQuestId,
    flattenedObjectivesByQuestId,
  };
}

export function buildLiveStatusMaps(
  quests: readonly QuestStatusQuestDto[] | null | undefined
): LiveStatusMaps {
  const questStatusById = new Map<string, QuestStatus>();
  const questDataById = new Map<string, QuestStatusQuestDto>();
  const objectiveById = new Map<string, QuestStatusObjectiveDto>();
  const completedConditionIdsByQuestId = new Map<string, Set<string>>();
  const availableAfterUnlockUnixByQuestId = new Map<string, number>();

  for (const q of quests ?? []) {
    if (!q.questId) continue;
    questStatusById.set(q.questId, q.status);
    questDataById.set(q.questId, q);
    completedConditionIdsByQuestId.set(
      q.questId,
      new Set((q.completedConditionIds ?? []).filter(Boolean))
    );
    if (
      typeof q.availableAfterUnlockUnix === "number" &&
      Number.isFinite(q.availableAfterUnlockUnix) &&
      q.availableAfterUnlockUnix > 0
    ) {
      availableAfterUnlockUnixByQuestId.set(q.questId, q.availableAfterUnlockUnix);
    }
    for (const obj of q.objectives ?? []) {
      if (obj.objectiveId) {
        objectiveById.set(obj.objectiveId, obj);
      }
    }
  }

  return {
    questStatusById,
    questDataById,
    objectiveById,
    completedConditionIdsByQuestId,
    availableAfterUnlockUnixByQuestId,
  };
}

export function getQuestStatus(
  questId: string,
  statusMaps: LiveStatusMaps | Map<string, QuestStatus> | null | undefined
): QuestStatus {
  if (!statusMaps) {
    return QuestStatus.Locked;
  }
  if (statusMaps instanceof Map) {
    return statusMaps.get(questId) ?? QuestStatus.Locked;
  }
  return statusMaps.questStatusById.get(questId) ?? QuestStatus.Locked;
}

export function isQuestFailedStatus(status: QuestStatus): boolean {
  return (
    status === QuestStatus.Fail ||
    status === QuestStatus.FailRestartable ||
    status === QuestStatus.MarkedAsFailed ||
    status === QuestStatus.Expired
  );
}

export function isQuestActiveStatus(status: QuestStatus): boolean {
  return status === QuestStatus.Started || status === QuestStatus.AvailableForFinish;
}

export function isQuestAvailableStatus(status: QuestStatus): boolean {
  return status === QuestStatus.AvailableForStart || status === QuestStatus.AvailableAfter;
}

export function getQuestStatusLabel(status: QuestStatus, localeCode?: string | null): string {
  switch (status) {
    case QuestStatus.Success:
      return t(localeCode, "status.completed");
    case QuestStatus.AvailableForFinish:
      return t(localeCode, "status.readyToTurnIn");
    case QuestStatus.Started:
      return t(localeCode, "status.inProgress");
    case QuestStatus.AvailableForStart:
      return t(localeCode, "status.available");
    case QuestStatus.AvailableAfter:
      return t(localeCode, "status.timeGated");
    case QuestStatus.FailRestartable:
      return t(localeCode, "status.failedRetry");
    case QuestStatus.Fail:
    case QuestStatus.MarkedAsFailed:
    case QuestStatus.Expired:
      return t(localeCode, "status.failed");
    default:
      return t(localeCode, "status.locked");
  }
}

export function getQuestStatusCategory(status: QuestStatus): QuestStatusCategory {
  if (status === QuestStatus.Success) return "complete";
  if (isQuestActiveStatus(status)) return "active";
  if (isQuestAvailableStatus(status)) return "available";
  if (isQuestFailedStatus(status)) return "failed";
  return "locked";
}

export function getObjectiveProgressSummary(
  quest: QuestBranchDto,
  statusMaps: LiveStatusMaps | null | undefined,
  flattened?: readonly FlattenedObjective[]
): { completed: number; total: number; percent: number } {
  const flat = flattened ?? flattenObjectives(quest.objectives);
  const trackable = getTrackableObjectives(flat);
  const total = trackable.length;
  if (total === 0) {
    const status = getQuestStatus(quest.questId, statusMaps);
    return {
      completed: status === QuestStatus.Success ? 1 : 0,
      total: 0,
      percent: status === QuestStatus.Success ? 100 : 0,
    };
  }

  const questStatus = getQuestStatus(quest.questId, statusMaps);
  if (questStatus === QuestStatus.Success) {
    return { completed: total, total, percent: 100 };
  }

  const completedConditionIds = statusMaps?.completedConditionIdsByQuestId.get(quest.questId);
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

export function formatTriggerLabel(
  trigger: string | null | undefined,
  localeCode?: string | null
): string {
  switch ((trigger ?? "").trim()) {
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
    default:
      return t(localeCode, "trigger.prerequisite");
  }
}

export type EdgeTriggerKind = "complete" | "accept" | "fail" | "mixed";

export function classifyEdgeTrigger(trigger: string | null | undefined): EdgeTriggerKind {
  switch ((trigger ?? "").trim()) {
    case "OnAccept":
      return "accept";
    case "OnFail":
      return "fail";
    case "OnAcceptOrComplete":
    case "OnCompleteOrFail":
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
  mapById?: Map<string, QuestBoardMetaMapDto>
): string {
  if (!map) return "";
  if (map.names && map.names.length > 0) {
    const clean = map.names.filter(Boolean);
    if (clean.length > 0) return clean.join(" / ");
  }
  if (map.name?.trim()) {
    return map.name.trim();
  }
  const ids = extractMapIdsFromRef(map);
  if (ids.length > 0 && mapById) {
    return ids.map((id) => mapById.get(id)?.name ?? id).join(" / ");
  }
  return ids.join(" / ");
}

export function resolveBtrActiveFamilyMember(
  family: BtrVariantFamily,
  statusMaps: LiveStatusMaps | null | undefined
): string | null {
  let bestId: string | null = null;
  let bestRank = 0;
  let positiveCount = 0;
  let ambiguous = false;

  const rankOf = (s: QuestStatus): number => {
    switch (s) {
      case QuestStatus.Started:
        return 60;
      case QuestStatus.AvailableForFinish:
        return 50;
      case QuestStatus.Success:
        return 40;
      case QuestStatus.Fail:
      case QuestStatus.FailRestartable:
      case QuestStatus.MarkedAsFailed:
      case QuestStatus.Expired:
        return 30;
      case QuestStatus.AvailableForStart:
      case QuestStatus.AvailableAfter:
        return 20;
      default:
        return 0;
    }
  };

  for (const qid of family.questIds) {
    const st = getQuestStatus(qid, statusMaps);
    if (st > 0) positiveCount++;
    const rank = rankOf(st);
    if (rank > bestRank) {
      bestRank = rank;
      bestId = qid;
      ambiguous = false;
    } else if (rank > 0 && rank === bestRank) {
      ambiguous = true;
    }
  }

  if (bestRank >= 30 && !ambiguous) return bestId;
  if (positiveCount === 1) return bestId;
  return null;
}

export interface GunsmithQuestEntry {
  quest: QuestBranchDto;
  title: string;
  partNumber: number | null;
  objectives: QuestConditionNodeDto[];
}

export function extractGunsmithQuests(index: BuiltQuestIndex): GunsmithQuestEntry[] {
  const raw: GunsmithQuestEntry[] = [];
  const gunsmithPartRe = /^gunsmith\s*-\s*part\s*(\d+)/i;

  for (const quest of index.allQuests) {
    const invariantName = quest.questName?.trim() ?? "";
    const title = getQuestDisplayTitle(quest);
    const matchesInvariant = invariantName.toLowerCase().startsWith("gunsmith - ");
    const matchesTitle = title.toLowerCase().startsWith("gunsmith - ");
    if (!matchesInvariant && !matchesTitle) {
      continue;
    }

    const match = gunsmithPartRe.exec(invariantName) ?? gunsmithPartRe.exec(title);
    const partNumber = match ? Number.parseInt(match[1], 10) : null;
    const flat =
      index.flattenedObjectivesByQuestId.get(quest.questId) ?? flattenObjectives(quest.objectives);
    raw.push({
      quest,
      title,
      partNumber: Number.isFinite(partNumber) ? partNumber : null,
      objectives: getTrackableObjectives(flat),
    });
  }

  // Sort topologically by Gunsmith prerequisites, tie-breaking by minLevel then partNumber
  const entryMap = new Map(raw.map((e) => [e.quest.questId, e]));
  const inDegree = new Map<string, number>();
  const children = new Map<string, string[]>();
  for (const e of raw) {
    inDegree.set(e.quest.questId, 0);
    children.set(e.quest.questId, []);
  }

  for (const e of raw) {
    const seen = new Set<string>();
    const stack = [...(e.quest.prerequisiteQuestIds ?? [])];
    const visited = new Set<string>();
    while (stack.length > 0) {
      const pid = stack.pop();
      if (!pid || visited.has(pid)) continue;
      visited.add(pid);
      if (pid !== e.quest.questId && entryMap.has(pid) && !seen.has(pid)) {
        seen.add(pid);
        inDegree.set(e.quest.questId, (inDegree.get(e.quest.questId) ?? 0) + 1);
        children.get(pid)?.push(e.quest.questId);
      }
      const parent = index.questById.get(pid);
      if (parent) {
        for (const grand of parent.prerequisiteQuestIds ?? []) {
          stack.push(grand);
        }
      }
    }
  }

  const compareEntries = (a: GunsmithQuestEntry, b: GunsmithQuestEntry): number => {
    const lvlA = a.quest.minLevel ?? Number.MAX_SAFE_INTEGER;
    const lvlB = b.quest.minLevel ?? Number.MAX_SAFE_INTEGER;
    if (lvlA !== lvlB) return lvlA - lvlB;
    const pA = a.partNumber ?? Number.MAX_SAFE_INTEGER;
    const pB = b.partNumber ?? Number.MAX_SAFE_INTEGER;
    if (pA !== pB) return pA - pB;
    return a.title.localeCompare(b.title);
  };

  const remaining = new Set(raw.map((e) => e.quest.questId));
  const ordered: GunsmithQuestEntry[] = [];

  while (remaining.size > 0) {
    const ready = Array.from(remaining)
      .filter((id) => (inDegree.get(id) ?? 0) === 0)
      .map((id) => entryMap.get(id))
      .filter((e): e is GunsmithQuestEntry => e !== undefined)
      .sort(compareEntries);

    const next =
      ready.length > 0
        ? ready[0]
        : Array.from(remaining)
            .map((id) => entryMap.get(id))
            .filter((e): e is GunsmithQuestEntry => e !== undefined)
            .sort(compareEntries)[0];
    if (!next) break;

    remaining.delete(next.quest.questId);
    ordered.push(next);

    for (const childId of children.get(next.quest.questId) ?? []) {
      if (remaining.has(childId)) {
        inDegree.set(childId, Math.max(0, (inDegree.get(childId) ?? 0) - 1));
      }
    }
  }

  return ordered;
}

export function dedupeLinks(links: readonly QuestLinkDtoV2[] | null | undefined): QuestLinkDtoV2[] {
  const map = new Map<string, QuestLinkDtoV2>();
  for (const link of links ?? []) {
    if (!link.sourceQuestId || !link.targetQuestId) continue;
    const key = `${link.sourceQuestId}->${link.targetQuestId}`;
    if (!map.has(key)) {
      map.set(key, link);
    }
  }
  return Array.from(map.values());
}

export function formatRewardAmount(reward: QuestRewardDto, localeCode?: string | null): string {
  if (reward.amount === null || reward.amount === undefined) {
    return "";
  }
  const tpl = reward.sourceItemTpl?.trim().toLowerCase();
  const label = reward.label?.toLowerCase() ?? "";
  const formatted = new Intl.NumberFormat(getBcp47LocaleTag(localeCode)).format(reward.amount);
  if (tpl === "5449016a4bdc2d6f028b456f" || (!tpl && label.includes("roubles"))) {
    return `₽${formatted}`;
  }
  if (tpl === "5696686a4bdc2da3298b456a" || (!tpl && label.includes("dollars"))) {
    return `$${formatted}`;
  }
  if (tpl === "569668774bdc2da2298b4568" || (!tpl && label.includes("euros"))) {
    return `€${formatted}`;
  }
  return formatted;
}

export function isTraderLocked(
  traderId: string,
  traderStatusById?: ReadonlyMap<string, QuestStatusTraderInfoDto> | null
): boolean {
  if (!traderId || !traderStatusById) {
    return false;
  }
  const info = traderStatusById.get(traderId);
  if (!info) {
    return false;
  }
  return !info.unlocked || info.disabled;
}

export function findTraderUnlockQuest(
  traderId: string,
  questIndex: BuiltQuestIndex,
  _traderStatusById?: ReadonlyMap<string, QuestStatusTraderInfoDto> | null,
  statusMaps?: LiveStatusMaps | null
): QuestBranchDto | null {
  const targetId = traderId.trim().toLowerCase();
  if (!targetId) {
    return null;
  }

  const trader =
    questIndex.traderById.get(traderId) ??
    questIndex.traders.find((t) => t.traderId.toLowerCase() === targetId);
  const normalizedTraderName = trader?.name?.trim().toLowerCase() ?? "";

  let fallbackFailed: QuestBranchDto | null = null;
  for (const quest of questIndex.allQuests) {
    const matches = (quest.rewards ?? []).some((reward) => {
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
      ? isQuestFailedStatus(getQuestStatus(quest.questId, statusMaps))
      : quest.completionState?.trim().toLowerCase() === "fail";
    if (!isFailed) {
      return quest;
    }
    if (!fallbackFailed) {
      fallbackFailed = quest;
    }
  }

  return fallbackFailed;
}

export type TraderAccessKind = "unlocked" | "trader_locked" | "quests_locked";

export interface TraderAccessInfo {
  kind: TraderAccessKind;
  unlockLevel: number | null;
  unlockQuestId: string | null;
  unlockQuestTitle: string | null;
  activeOrAvailableCount: number;
  completedCount: number;
  lockedQuestCount: number;
}

const KNOWN_TRADER_UNLOCK_QUEST_FALLBACKS: Record<string, readonly string[]> = {
  // Jaeger <- Introduction
  "5c0647fdd443bc2504c2d371": ["5d2495a886f77425cd51e403"],
};

function isPrerequisiteQuestMet(
  quest: QuestBranchDto,
  prereqId: string,
  statusMaps: LiveStatusMaps | null | undefined
): boolean {
  const status = getQuestStatus(prereqId, statusMaps);
  const edge = (quest.unlockedBy ?? []).find((e) => e.sourceQuestId === prereqId);
  const targetStatuses =
    edge?.targetStatuses && edge.targetStatuses.length > 0
      ? edge.targetStatuses
      : (quest.startRequirements ?? []).find(
          (r) => r.questId === prereqId && r.statuses && r.statuses.length > 0
        )?.statuses;
  if (targetStatuses && targetStatuses.length > 0) {
    return targetStatuses.includes(status);
  }
  return status === QuestStatus.Success;
}

function getUnmetPrerequisites(
  quest: QuestBranchDto,
  traderId: string,
  questIndex: BuiltQuestIndex,
  statusMaps: LiveStatusMaps | null | undefined
): Array<{ questId: string; quest: QuestBranchDto | null; isCrossTrader: boolean }> {
  const seen = new Set<string>();
  const unmet: Array<{ questId: string; quest: QuestBranchDto | null; isCrossTrader: boolean }> =
    [];
  const normTraderId = traderId.trim().toLowerCase();

  for (const rawPid of quest.prerequisiteQuestIds ?? []) {
    const pid = rawPid.trim();
    if (!pid || seen.has(pid)) continue;
    seen.add(pid);
    if (isPrerequisiteQuestMet(quest, pid, statusMaps)) continue;
    const prereqQuest = questIndex.questById.get(pid) ?? null;
    const isCrossTrader = prereqQuest
      ? prereqQuest.traderId.trim().toLowerCase() !== normTraderId
      : false;
    unmet.push({ questId: pid, quest: prereqQuest, isCrossTrader });
  }

  unmet.sort((a, b) => {
    if (a.isCrossTrader !== b.isCrossTrader) return a.isCrossTrader ? -1 : 1;
    const lvlA = a.quest?.minLevel ?? Number.MAX_SAFE_INTEGER;
    const lvlB = b.quest?.minLevel ?? Number.MAX_SAFE_INTEGER;
    if (lvlA !== lvlB) return lvlA - lvlB;
    const titleA = a.quest ? getQuestDisplayTitle(a.quest) : a.questId;
    const titleB = b.quest ? getQuestDisplayTitle(b.quest) : b.questId;
    return titleA.localeCompare(titleB);
  });

  return unmet;
}

export function getTraderAccessState(
  traderId: string,
  traderQuests: readonly QuestBranchDto[],
  questIndex: BuiltQuestIndex,
  statusMaps: LiveStatusMaps,
  traderStatusById: ReadonlyMap<string, QuestStatusTraderInfoDto>,
  playerLevel: number
): TraderAccessInfo {
  let activeOrAvailableCount = 0;
  let completedCount = 0;
  let lockedQuestCount = 0;

  for (const quest of traderQuests) {
    const cat = getQuestStatusCategory(getQuestStatus(quest.questId, statusMaps));
    if (cat === "active" || cat === "available") {
      activeOrAvailableCount++;
    } else if (cat === "complete") {
      completedCount++;
    } else if (cat === "locked") {
      lockedQuestCount++;
    }
  }

  const normTraderId = traderId.trim().toLowerCase();
  const traderStatus =
    traderStatusById.get(traderId) ??
    Array.from(traderStatusById.values()).find(
      (info) => info.traderId.trim().toLowerCase() === normTraderId
    );
  const traderLocked = traderStatus ? !traderStatus.unlocked || traderStatus.disabled : false;

  if (traderLocked) {
    let unlockQuest = findTraderUnlockQuest(traderId, questIndex, traderStatusById, statusMaps);
    if (!unlockQuest) {
      for (const fallbackId of KNOWN_TRADER_UNLOCK_QUEST_FALLBACKS[normTraderId] ?? []) {
        const candidate = questIndex.questById.get(fallbackId);
        if (candidate) {
          unlockQuest = candidate;
          break;
        }
      }
    }
    if (
      !unlockQuest &&
      questIndex.lightkeeperTraderId?.trim().toLowerCase() === normTraderId &&
      questIndex.lightkeeperUnlockQuestId
    ) {
      const lkRoot = questIndex.questById.get(questIndex.lightkeeperUnlockQuestId);
      if (lkRoot) {
        const unmet = getUnmetPrerequisites(lkRoot, traderId, questIndex, statusMaps);
        unlockQuest = unmet[0]?.quest ?? lkRoot;
      }
    }

    const unlockLevel =
      unlockQuest?.minLevel != null && unlockQuest.minLevel > playerLevel
        ? unlockQuest.minLevel
        : null;

    return {
      kind: "trader_locked",
      unlockLevel,
      unlockQuestId: unlockQuest?.questId ?? null,
      unlockQuestTitle: unlockQuest ? getQuestDisplayTitle(unlockQuest) : null,
      activeOrAvailableCount,
      completedCount,
      lockedQuestCount,
    };
  }

  if (activeOrAvailableCount === 0 && completedCount === 0 && lockedQuestCount > 0) {
    const traderQuestIdSet = new Set(traderQuests.map((q) => q.questId));
    const rootsRaw = traderQuests.filter(
      (q) => !(q.prerequisiteQuestIds ?? []).some((pid) => traderQuestIdSet.has(pid))
    );
    const candidates = (rootsRaw.length > 0 ? rootsRaw : [...traderQuests]).map((quest) => ({
      quest,
      unmet: getUnmetPrerequisites(quest, traderId, questIndex, statusMaps),
    }));

    candidates.sort((a, b) => {
      const lvlDiff = (a.quest.minLevel ?? 0) - (b.quest.minLevel ?? 0);
      if (lvlDiff !== 0) return lvlDiff;
      const unmetDiff = a.unmet.length - b.unmet.length;
      if (unmetDiff !== 0) return unmetDiff;
      return getQuestDisplayTitle(a.quest).localeCompare(getQuestDisplayTitle(b.quest));
    });

    const earliest = candidates[0];
    if (earliest) {
      const { quest: root, unmet } = earliest;
      const unlockLevel =
        root.minLevel != null && root.minLevel > playerLevel ? root.minLevel : null;

      if (unmet.length > 0) {
        const primaryUnmet = unmet[0];
        return {
          kind: "quests_locked",
          unlockLevel,
          unlockQuestId: primaryUnmet.quest?.questId ?? primaryUnmet.questId,
          unlockQuestTitle: primaryUnmet.quest
            ? getQuestDisplayTitle(primaryUnmet.quest)
            : primaryUnmet.questId,
          activeOrAvailableCount,
          completedCount,
          lockedQuestCount,
        };
      }

      return {
        kind: "quests_locked",
        unlockLevel,
        unlockQuestId: root.questId,
        unlockQuestTitle: getQuestDisplayTitle(root),
        activeOrAvailableCount,
        completedCount,
        lockedQuestCount,
      };
    }
  }

  return {
    kind: "unlocked",
    unlockLevel: null,
    unlockQuestId: null,
    unlockQuestTitle: null,
    activeOrAvailableCount,
    completedCount,
    lockedQuestCount,
  };
}
