import {
  type FikaRaidSquadDto,
  type OwnedKeyStatusDto,
  type SquadMemberObjectiveDto,
  type SquadMemberProgressDto,
  type SquadMemberTaskDto,
  type SquadProgressResponseDto,
  type TaskKeyRequirementDto,
  TaskStatus,
} from "../types/api";
import { type BuiltTaskIndex, normalizeMapBucketId } from "./taskIndex";

export const MAX_SQUAD_MEMBERS = 5;

const TEAMMATE_PALETTE = [
  "#38bdf8", // sky
  "#a78bfa", // violet
  "#34d399", // emerald
  "#fb923c", // orange
  "#f472b6", // pink
  "#d97706", // dark-safe & light-safe amber
] as const;

export function getTeammateColor(profileId: string): string {
  const normalized = profileId.trim().toLowerCase();
  if (!normalized) return TEAMMATE_PALETTE[0];
  let hash = 0;
  for (let i = 0; i < normalized.length; i++) {
    hash = (hash * 31 + normalized.charCodeAt(i)) >>> 0;
  }
  return TEAMMATE_PALETTE[hash % TEAMMATE_PALETTE.length];
}

export function getEffectiveSquadIds(
  selectedProfileId: string,
  squadProfileIds: readonly string[],
  fikaRaid: FikaRaidSquadDto | null
): string[] {
  const selfLower = selectedProfileId.trim().toLowerCase();
  const seen = new Set<string>();
  const out: string[] = [];

  const push = (raw: string | null | undefined) => {
    const trimmed = (raw ?? "").trim();
    if (!trimmed) return;
    const lower = trimmed.toLowerCase();
    if (lower === selfLower || seen.has(lower)) return;
    seen.add(lower);
    out.push(trimmed);
  };

  if (fikaRaid?.squadmates) {
    for (const mate of fikaRaid.squadmates) {
      push(mate.profileId);
      if (out.length >= MAX_SQUAD_MEMBERS) return out;
    }
  }

  for (const id of squadProfileIds) {
    push(id);
    if (out.length >= MAX_SQUAD_MEMBERS) break;
  }

  return out;
}

export interface SquadSharedTaskMember {
  profileId: string;
  nickname: string;
  color: string;
  status: TaskStatus;
  remainingCount: number;
  remainingObjectiveTexts: string[];
  isReadyToTurnIn: boolean;
}

export interface SquadUniqueTaskEntry {
  taskId: string;
  title: string;
  traderId: string;
  requiredKeyTpls: string[];
  members: Array<{
    profileId: string;
    nickname: string;
    color: string;
    status: TaskStatus;
    remainingObjectives: SquadMemberObjectiveDto[];
  }>;
}

export interface SquadMapMetrics {
  mapId: string;
  totalTaskAssignments: number;
  uniqueTaskCount: number;
  memberCount: number;
  memberNicknames: string[];
}

export interface SquadMapSummary {
  byMapId: Map<string, SquadMapMetrics>;
  sharedByTaskId: Map<string, SquadSharedTaskMember[]>;
  uniqueTasksByMapId: Map<string, SquadUniqueTaskEntry[]>;
}

function taskMatchesMap(task: SquadMemberTaskDto, mapId: string): boolean {
  const target = mapId.toLowerCase();
  if (task.mapIds.some((m) => (normalizeMapBucketId(m) ?? m).toLowerCase() === target)) {
    return true;
  }
  return task.remainingObjectives.some((o) =>
    o.mapIds.some((m) => (normalizeMapBucketId(m) ?? m).toLowerCase() === target)
  );
}

function getTaskMapBuckets(task: SquadMemberTaskDto): string[] {
  const buckets = new Set<string>();
  for (const raw of task.mapIds) {
    const norm = normalizeMapBucketId(raw) ?? raw;
    if (norm) buckets.add(norm);
  }
  for (const obj of task.remainingObjectives) {
    for (const raw of obj.mapIds) {
      const norm = normalizeMapBucketId(raw) ?? raw;
      if (norm) buckets.add(norm);
    }
  }
  return Array.from(buckets);
}

function filterObjectivesForMap(
  objectives: readonly SquadMemberObjectiveDto[],
  mapId: string
): SquadMemberObjectiveDto[] {
  const target = mapId.toLowerCase();
  return objectives.filter(
    (o) =>
      o.mapIds.length === 0 ||
      o.mapIds.some((m) => (normalizeMapBucketId(m) ?? m).toLowerCase() === target)
  );
}

export function buildSquadMapSummary(
  squad: SquadProgressResponseDto | null,
  myTaskIdsOnSelectedMap?: ReadonlySet<string>,
  selectedMapId?: string | null,
  options?: { activeOnly?: boolean }
): SquadMapSummary {
  const byMapId = new Map<string, SquadMapMetrics>();
  const sharedByTaskId = new Map<string, SquadSharedTaskMember[]>();
  const uniqueTasksByMapId = new Map<string, SquadUniqueTaskEntry[]>();

  if (!squad || squad.members.length === 0) {
    return { byMapId, sharedByTaskId, uniqueTasksByMapId };
  }

  const activeOnly = options?.activeOnly === true;
  const normalizedSelectedMap = selectedMapId
    ? (normalizeMapBucketId(selectedMapId) ?? selectedMapId)
    : null;
  const mapUniqueTaskIds = new Map<string, Set<string>>();
  const mapMembers = new Map<string, Map<string, string>>();
  const uniqueEntriesByMapAndTask = new Map<string, Map<string, SquadUniqueTaskEntry>>();

  for (const member of squad.members) {
    const color = getTeammateColor(member.profileId);
    for (const task of member.activeTasks) {
      if (
        activeOnly &&
        task.status !== TaskStatus.Started &&
        task.status !== TaskStatus.AvailableForFinish
      ) {
        continue;
      }

      const isReadyToTurnIn =
        task.status === TaskStatus.AvailableForFinish ||
        (task.remainingObjectives.length === 0 && task.mapIds.length === 0);

      // Record shared task metadata only when relevant to selectedMapId (and skip turn-in-only tasks in activeOnly/In-Raid View).
      const matchesSelectedMap =
        !normalizedSelectedMap ||
        (isReadyToTurnIn ? !activeOnly : taskMatchesMap(task, normalizedSelectedMap));
      if (matchesSelectedMap && !(activeOnly && isReadyToTurnIn)) {
        const mapScopedObjs = normalizedSelectedMap
          ? filterObjectivesForMap(task.remainingObjectives, normalizedSelectedMap)
          : [...task.remainingObjectives];
        if (isReadyToTurnIn || mapScopedObjs.length > 0 || !normalizedSelectedMap) {
          const sharedEntry: SquadSharedTaskMember = {
            profileId: member.profileId,
            nickname: member.nickname,
            color,
            status: task.status,
            remainingCount: mapScopedObjs.length,
            remainingObjectiveTexts: mapScopedObjs.map((o) => o.objectiveText),
            isReadyToTurnIn,
          };
          const existingShared = sharedByTaskId.get(task.taskId) ?? [];
          if (!existingShared.some((e) => e.profileId === member.profileId)) {
            existingShared.push(sharedEntry);
            sharedByTaskId.set(task.taskId, existingShared);
          }
        }
      }

      // Turn-in-ready tasks have zero remaining in-raid work — never inflate map overlap or render 0-objective cards.
      if (isReadyToTurnIn) {
        continue;
      }

      const mapBuckets = getTaskMapBuckets(task);
      for (const mapId of mapBuckets) {
        const mapObjectives = filterObjectivesForMap(task.remainingObjectives, mapId);
        if (task.remainingObjectives.length > 0 && mapObjectives.length === 0) {
          continue;
        }

        let taskSet = mapUniqueTaskIds.get(mapId);
        if (!taskSet) {
          taskSet = new Set();
          mapUniqueTaskIds.set(mapId, taskSet);
        }
        taskSet.add(task.taskId);

        let memberMap = mapMembers.get(mapId);
        if (!memberMap) {
          memberMap = new Map();
          mapMembers.set(mapId, memberMap);
        }
        memberMap.set(member.profileId, member.nickname);

        const prev = byMapId.get(mapId);
        byMapId.set(mapId, {
          mapId,
          totalTaskAssignments: (prev?.totalTaskAssignments ?? 0) + 1,
          uniqueTaskCount: taskSet.size,
          memberCount: memberMap.size,
          memberNicknames: Array.from(memberMap.values()),
        });

        // Deduplicated teammate-only tasks per map (skipping tasks already on the player's own board for selectedMapId
        // and tasks with zero remaining objective rows to display).
        const isSelectedMap =
          normalizedSelectedMap && mapId.toLowerCase() === normalizedSelectedMap.toLowerCase();
        if (
          (isSelectedMap && myTaskIdsOnSelectedMap?.has(task.taskId)) ||
          mapObjectives.length === 0
        ) {
          continue;
        }

        let mapEntries = uniqueEntriesByMapAndTask.get(mapId);
        if (!mapEntries) {
          mapEntries = new Map();
          uniqueEntriesByMapAndTask.set(mapId, mapEntries);
        }
        let entry = mapEntries.get(task.taskId);
        if (!entry) {
          entry = {
            taskId: task.taskId,
            title: task.title,
            traderId: task.traderId,
            requiredKeyTpls: [...task.requiredKeyTpls],
            members: [],
          };
          mapEntries.set(task.taskId, entry);
        }
        if (!entry.members.some((m) => m.profileId === member.profileId)) {
          entry.members.push({
            profileId: member.profileId,
            nickname: member.nickname,
            color,
            status: task.status,
            remainingObjectives: mapObjectives,
          });
        }
      }
    }
  }

  for (const [mapId, entries] of uniqueEntriesByMapAndTask.entries()) {
    uniqueTasksByMapId.set(
      mapId,
      Array.from(entries.values()).sort(
        (a, b) => b.members.length - a.members.length || a.title.localeCompare(b.title)
      )
    );
  }

  return { byMapId, sharedByTaskId, uniqueTasksByMapId };
}

export interface SquadKeyCoverageEntry {
  coveredInPouchBy: string[];
  inStashBy: string[];
}

export interface SquadTeammateOnlyKey {
  templateId: string;
  label?: string;
  neededBy: string[];
  taskTitles: string[];
  coveredInPouchBy: string[];
  inStashBy: string[];
}

export interface SquadKeyCoverageResult {
  byTplLower: Map<string, SquadKeyCoverageEntry>;
  teammateOnlyKeysForMap: SquadTeammateOnlyKey[];
}

function hasPositiveKeyUses(
  key: OwnedKeyStatusDto,
  locationUses: number | null | undefined
): boolean {
  if (key.maxUses !== null && key.maxUses !== undefined && key.maxUses > 0) {
    const effective = locationUses ?? key.remainingUses;
    if (effective !== null && effective !== undefined && effective <= 0) {
      return false;
    }
  }
  return true;
}

function hasUsablePouchOrCarriedKey(key: OwnedKeyStatusDto): boolean {
  const inPouchUsable = key.inPouchCount > 0 && hasPositiveKeyUses(key, key.pouchRemainingUses);
  const carriedUsable = key.carriedCount > 0 && hasPositiveKeyUses(key, key.carriedRemainingUses);
  return inPouchUsable || carriedUsable;
}

function hasUsableStashKey(key: OwnedKeyStatusDto): boolean {
  return key.inStashCount > 0 && hasPositiveKeyUses(key, key.stashRemainingUses);
}

function resolveTaskMapScopedKeys(
  task: SquadMemberTaskDto,
  mapIdLower: string,
  taskIndex?: BuiltTaskIndex | null
): Array<{ templateId: string; label?: string }> {
  const catalogKeys: readonly TaskKeyRequirementDto[] | null | undefined =
    task.requiredKeys ?? taskIndex?.taskById.get(task.taskId)?.requiredKeys;

  if (catalogKeys && catalogKeys.length > 0) {
    const scoped: Array<{ templateId: string; label?: string }> = [];
    for (const k of catalogKeys) {
      if (k.optional || !k.templateId?.trim()) continue;
      if (k.mapId?.trim()) {
        const keyMapNorm = (normalizeMapBucketId(k.mapId) ?? k.mapId.trim()).toLowerCase();
        if (keyMapNorm !== mapIdLower) continue;
      }
      scoped.push({ templateId: k.templateId.trim(), label: k.label?.trim() || undefined });
    }
    return scoped;
  }

  return (task.requiredKeyTpls ?? [])
    .map((t) => t.trim())
    .filter(Boolean)
    .map((templateId) => ({ templateId }));
}

export function buildSquadKeyCoverage(
  squad: SquadProgressResponseDto | null,
  mapId?: string | null,
  myRequiredKeyTpls?: ReadonlySet<string>,
  options?: {
    activeOnly?: boolean;
    inRaid?: boolean;
    taskIndex?: BuiltTaskIndex | null;
    localOwnedKeys?: readonly OwnedKeyStatusDto[] | null;
    localNickname?: string;
  }
): SquadKeyCoverageResult {
  const byTplLower = new Map<string, SquadKeyCoverageEntry>();
  const teammateOnlyKeysForMap: SquadTeammateOnlyKey[] = [];

  if (!squad || squad.members.length === 0) {
    return { byTplLower, teammateOnlyKeysForMap };
  }

  const inRaid = options?.inRaid === true;
  for (const member of squad.members) {
    if (inRaid && (member.isDead || member.isSpectator)) {
      continue;
    }
    for (const key of member.ownedKeys ?? []) {
      const tplLower = key.templateId.trim().toLowerCase();
      if (!tplLower) continue;
      let entry = byTplLower.get(tplLower);
      if (!entry) {
        entry = { coveredInPouchBy: [], inStashBy: [] };
        byTplLower.set(tplLower, entry);
      }
      const inPouch = hasUsablePouchOrCarriedKey(key);
      if (inPouch && !entry.coveredInPouchBy.includes(member.nickname)) {
        entry.coveredInPouchBy.push(member.nickname);
      }
      if (!inPouch && hasUsableStashKey(key) && !entry.inStashBy.includes(member.nickname)) {
        entry.inStashBy.push(member.nickname);
      }
    }
  }

  if (mapId) {
    const normalizedMap = (normalizeMapBucketId(mapId) ?? mapId).toLowerCase();
    const activeOnly = options?.activeOnly === true;
    const myLower = new Set(Array.from(myRequiredKeyTpls ?? [], (t) => t.trim().toLowerCase()));
    const mateKeys = new Map<
      string,
      { templateId: string; label?: string; neededBy: Set<string>; taskTitles: Set<string> }
    >();

    for (const member of squad.members) {
      for (const task of member.activeTasks) {
        if (
          activeOnly &&
          task.status !== TaskStatus.Started &&
          task.status !== TaskStatus.AvailableForFinish
        ) {
          continue;
        }
        if (
          task.status === TaskStatus.AvailableForFinish ||
          (task.remainingObjectives.length === 0 && task.mapIds.length === 0)
        ) {
          continue;
        }
        if (!taskMatchesMap(task, normalizedMap)) continue;
        for (const scopedKey of resolveTaskMapScopedKeys(task, normalizedMap, options?.taskIndex)) {
          const tplLower = scopedKey.templateId.toLowerCase();
          if (!tplLower || myLower.has(tplLower)) continue;
          let rec = mateKeys.get(tplLower);
          if (!rec) {
            rec = {
              templateId: scopedKey.templateId,
              label: scopedKey.label,
              neededBy: new Set(),
              taskTitles: new Set(),
            };
            mateKeys.set(tplLower, rec);
          } else if (!rec.label && scopedKey.label) {
            rec.label = scopedKey.label;
          }
          rec.neededBy.add(member.nickname);
          rec.taskTitles.add(task.title);
        }
      }
    }

    const localOwnedByLower = new Map<string, OwnedKeyStatusDto>();
    for (const k of options?.localOwnedKeys ?? []) {
      const lower = k.templateId.trim().toLowerCase();
      if (lower) localOwnedByLower.set(lower, k);
    }
    const localName = options?.localNickname?.trim() || "You";

    for (const [tplLower, rec] of mateKeys.entries()) {
      const cov = byTplLower.get(tplLower);
      const coveredInPouchBy = cov ? [...cov.coveredInPouchBy] : [];
      const inStashBy = cov ? [...cov.inStashBy] : [];
      const localKey = localOwnedByLower.get(tplLower);
      if (localKey) {
        if (hasUsablePouchOrCarriedKey(localKey) && !coveredInPouchBy.includes(localName)) {
          coveredInPouchBy.unshift(localName);
        } else if (hasUsableStashKey(localKey) && !inStashBy.includes(localName)) {
          inStashBy.unshift(localName);
        }
      }

      teammateOnlyKeysForMap.push({
        templateId: rec.templateId,
        ...(rec.label ? { label: rec.label } : {}),
        neededBy: Array.from(rec.neededBy),
        taskTitles: Array.from(rec.taskTitles),
        coveredInPouchBy,
        inStashBy,
      });
    }
  }

  return { byTplLower, teammateOnlyKeysForMap };
}

export interface SquadFirNeedEntry {
  profileId: string;
  nickname: string;
  color: string;
  taskId: string;
  taskTitle: string;
  remaining: number;
}

export function buildSquadFirNeedsByTpl(
  squad: SquadProgressResponseDto | null
): Map<string, SquadFirNeedEntry[]> {
  const byTpl = new Map<string, SquadFirNeedEntry[]>();
  if (!squad || squad.members.length === 0) {
    return byTpl;
  }

  for (const member of squad.members) {
    const color = getTeammateColor(member.profileId);
    for (const task of member.activeTasks) {
      if (task.status !== TaskStatus.Started && task.status !== TaskStatus.AvailableForFinish) {
        continue;
      }
      for (const item of task.neededFirItems ?? []) {
        if (item.remainingCount <= 0) continue;
        const tplLower = item.templateId.trim().toLowerCase();
        if (!tplLower) continue;
        const list = byTpl.get(tplLower) ?? [];
        list.push({
          profileId: member.profileId,
          nickname: member.nickname,
          color,
          taskId: task.taskId,
          taskTitle: task.title,
          remaining: item.remainingCount,
        });
        byTpl.set(tplLower, list);
      }
    }
  }

  return byTpl;
}

export function filterSquadMembers(
  squad: SquadProgressResponseDto | null,
  allowedProfileIds: readonly string[]
): SquadProgressResponseDto | null {
  if (!squad || allowedProfileIds.length === 0) return null;
  const allow = new Set(allowedProfileIds.map((id) => id.trim().toLowerCase()));
  const filtered: SquadMemberProgressDto[] = squad.members.filter((m) =>
    allow.has(m.profileId.trim().toLowerCase())
  );
  if (filtered.length === 0) return null;
  return { ...squad, members: filtered };
}
