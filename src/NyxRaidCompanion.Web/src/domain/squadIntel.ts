import {
  type FikaRaidSquadDto,
  type SquadMemberObjectiveDto,
  type SquadMemberProgressDto,
  type SquadMemberTaskDto,
  type SquadProgressResponseDto,
  TaskStatus,
} from "../types/api";
import { normalizeMapBucketId } from "./taskIndex";

export const MAX_SQUAD_MEMBERS = 5;

const TEAMMATE_PALETTE = [
  "#38bdf8", // sky
  "#a78bfa", // violet
  "#34d399", // emerald
  "#fb923c", // orange
  "#f472b6", // pink
  "#facc15", // amber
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
  const mapSpecific = objectives.filter(
    (o) =>
      o.mapIds.length === 0 ||
      o.mapIds.some((m) => (normalizeMapBucketId(m) ?? m).toLowerCase() === target)
  );
  return mapSpecific.length > 0 ? mapSpecific : [...objectives];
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

      const mapBuckets = getTaskMapBuckets(task);
      const isReadyToTurnIn =
        task.status === TaskStatus.AvailableForFinish || task.remainingObjectives.length === 0;

      // Record shared task metadata (for map-level chip rendering).
      const mapScopedObjs = selectedMapId
        ? filterObjectivesForMap(task.remainingObjectives, selectedMapId)
        : task.remainingObjectives;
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

      for (const mapId of mapBuckets) {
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

        // Deduplicated teammate-only tasks per map (skipping tasks already on the player's own board for selectedMapId).
        const isSelectedMap = selectedMapId && mapId.toLowerCase() === selectedMapId.toLowerCase();
        if (isSelectedMap && myTaskIdsOnSelectedMap?.has(task.taskId)) {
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
            remainingObjectives: filterObjectivesForMap(task.remainingObjectives, mapId),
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
  neededBy: string[];
  taskTitles: string[];
  coveredInPouchBy: string[];
  inStashBy: string[];
}

export interface SquadKeyCoverageResult {
  byTplLower: Map<string, SquadKeyCoverageEntry>;
  teammateOnlyKeysForMap: SquadTeammateOnlyKey[];
}

export function buildSquadKeyCoverage(
  squad: SquadProgressResponseDto | null,
  mapId?: string | null,
  myRequiredKeyTpls?: ReadonlySet<string>,
  options?: { activeOnly?: boolean }
): SquadKeyCoverageResult {
  const byTplLower = new Map<string, SquadKeyCoverageEntry>();
  const teammateOnlyKeysForMap: SquadTeammateOnlyKey[] = [];

  if (!squad || squad.members.length === 0) {
    return { byTplLower, teammateOnlyKeysForMap };
  }

  for (const member of squad.members) {
    for (const key of member.ownedKeys ?? []) {
      const tplLower = key.templateId.trim().toLowerCase();
      if (!tplLower) continue;
      let entry = byTplLower.get(tplLower);
      if (!entry) {
        entry = { coveredInPouchBy: [], inStashBy: [] };
        byTplLower.set(tplLower, entry);
      }
      if (
        (key.inPouchCount > 0 || key.carriedCount > 0) &&
        !entry.coveredInPouchBy.includes(member.nickname)
      ) {
        entry.coveredInPouchBy.push(member.nickname);
      } else if (key.inStashCount > 0 && !entry.inStashBy.includes(member.nickname)) {
        entry.inStashBy.push(member.nickname);
      }
    }
  }

  if (mapId) {
    const activeOnly = options?.activeOnly === true;
    const myLower = new Set(Array.from(myRequiredKeyTpls ?? [], (t) => t.trim().toLowerCase()));
    const mateKeys = new Map<
      string,
      { templateId: string; neededBy: Set<string>; taskTitles: Set<string> }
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
        if (!taskMatchesMap(task, mapId)) continue;
        for (const rawTpl of task.requiredKeyTpls ?? []) {
          const tpl = rawTpl.trim();
          const tplLower = tpl.toLowerCase();
          if (!tplLower || myLower.has(tplLower)) continue;
          let rec = mateKeys.get(tplLower);
          if (!rec) {
            rec = { templateId: tpl, neededBy: new Set(), taskTitles: new Set() };
            mateKeys.set(tplLower, rec);
          }
          rec.neededBy.add(member.nickname);
          rec.taskTitles.add(task.title);
        }
      }
    }

    for (const [tplLower, rec] of mateKeys.entries()) {
      const cov = byTplLower.get(tplLower);
      teammateOnlyKeysForMap.push({
        templateId: rec.templateId,
        neededBy: Array.from(rec.neededBy),
        taskTitles: Array.from(rec.taskTitles),
        coveredInPouchBy: cov ? [...cov.coveredInPouchBy] : [],
        inStashBy: cov ? [...cov.inStashBy] : [],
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
