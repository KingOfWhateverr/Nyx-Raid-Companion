import { BACKUP_SCHEMA, BACKUP_VERSION } from "../state/storageVersions";
import type { TaskVisibilitySettingsDto, UpdateTaskVisibilityRequestDto } from "../types/api";
import { makeHideoutPinKey, parseHideoutPinKey } from "./hideoutIntel";

export { BACKUP_SCHEMA, BACKUP_VERSION };
export const MAX_BACKUP_PINS_PER_LIST = 500;

export interface RaidBoardBackupPayloadV2 {
  schema: typeof BACKUP_SCHEMA;
  version: typeof BACKUP_VERSION;
  exportedAtUtc: string;
  profileId: string;
  profileNickname?: string;
  pins: {
    pinnedTaskIds: string[];
    pinnedHideoutTargets: string[];
    pinnedCraftIds: string[];
  };
  preferences: {
    allocationPriority: "tasks_first" | "hideout_first";
    includeRepeatablesInItems: boolean;
  };
  taskVisibility?: UpdateTaskVisibilityRequestDto | null;
  notes?: Record<string, string>;
}

export type RaidBoardBackupPayload = RaidBoardBackupPayloadV2;

export type SettingsBackupParseError =
  | "invalid_json"
  | "unsupported_schema"
  | "unsupported_version"
  | "invalid_payload";

export type SettingsBackupParseResult =
  | { ok: true; data: RaidBoardBackupPayloadV2 }
  | { ok: false; error: SettingsBackupParseError };

export interface BuildSettingsBackupInput {
  selectedProfileId?: string;
  activeProfile?: { profileId?: string | null; nickname?: string | null } | null;
  pinnedTaskIds: ReadonlySet<string> | readonly string[];
  pinnedHideoutTargets: ReadonlySet<string> | readonly string[];
  pinnedCraftIds: ReadonlySet<string> | readonly string[];
  allocationPriority: "tasks_first" | "hideout_first";
  includeRepeatablesInItems: boolean;
  taskVisibility?: TaskVisibilitySettingsDto | UpdateTaskVisibilityRequestDto | null;
  taskNotes?: Record<string, string>;
  exportedAtUtc?: string;
}

function isPlainRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

function isEventVisibilityMode(value: unknown): value is "auto" | "show" | "hide" {
  return value === "auto" || value === "show" || value === "hide";
}

function normalizeStringPinArray(values: Iterable<string>): string[] {
  const seen = new Set<string>();
  const out: string[] = [];
  for (const raw of values) {
    const trimmed = raw.trim();
    if (!trimmed) continue;
    const key = trimmed.toLowerCase();
    if (seen.has(key)) continue;
    seen.add(key);
    out.push(trimmed);
    if (out.length >= MAX_BACKUP_PINS_PER_LIST) break;
  }
  return out;
}

function normalizeHideoutTargetArray(values: Iterable<string>): string[] {
  const seen = new Set<string>();
  const out: string[] = [];
  for (const raw of values) {
    const parsed = parseHideoutPinKey(raw);
    if (!parsed) continue;
    const canonical = makeHideoutPinKey(parsed.areaType, parsed.level);
    if (seen.has(canonical)) continue;
    seen.add(canonical);
    out.push(canonical);
    if (out.length >= MAX_BACKUP_PINS_PER_LIST) break;
  }
  return out;
}

function extractVisibilityDto(
  vis: TaskVisibilitySettingsDto | UpdateTaskVisibilityRequestDto | null | undefined
): UpdateTaskVisibilityRequestDto | null {
  if (!vis) return null;
  const out: UpdateTaskVisibilityRequestDto = {};

  if (isEventVisibilityMode(vis.christmasMode)) out.christmasMode = vis.christmasMode;
  if (isEventVisibilityMode(vis.halloweenMode)) out.halloweenMode = vis.halloweenMode;
  if (isEventVisibilityMode(vis.mortarStrikesMode)) out.mortarStrikesMode = vis.mortarStrikesMode;
  if (isEventVisibilityMode(vis.otherEventsMode)) out.otherEventsMode = vis.otherEventsMode;
  if (typeof vis.showArenaTasks === "boolean") out.showArenaTasks = vis.showArenaTasks;

  return Object.keys(out).length > 0 ? out : null;
}

function validateStringArray(value: unknown): value is string[] {
  return Array.isArray(value) && value.every((item) => typeof item === "string");
}

function normalizeNotesRecord(
  source: Record<string, string> | undefined
): Record<string, string> | undefined {
  if (!source) return undefined;
  const normalized: Record<string, string> = {};
  let count = 0;
  for (const [rawTaskId, rawNote] of Object.entries(source)) {
    const taskId = rawTaskId.trim();
    if (!taskId || typeof rawNote !== "string") continue;
    const note = rawNote.trim().slice(0, 1000);
    if (!note) continue;
    normalized[taskId] = note;
    count++;
    if (count >= MAX_BACKUP_PINS_PER_LIST) break;
  }
  return normalized;
}

function parseTaskVisibilityField(
  raw: unknown
): { ok: true; value: UpdateTaskVisibilityRequestDto | null | undefined } | { ok: false } {
  if (raw === undefined || raw === null) {
    return { ok: true, value: raw };
  }
  if (!isPlainRecord(raw)) {
    return { ok: false };
  }

  const out: UpdateTaskVisibilityRequestDto = {};
  const modeKeys = [
    "christmasMode",
    "halloweenMode",
    "mortarStrikesMode",
    "otherEventsMode",
  ] as const;
  for (const key of modeKeys) {
    if (raw[key] !== undefined) {
      if (!isEventVisibilityMode(raw[key])) {
        return { ok: false };
      }
      out[key] = raw[key];
    }
  }

  const rawShowArena = raw.showArenaTasks !== undefined ? raw.showArenaTasks : raw.showArenaQuests;
  if (rawShowArena !== undefined) {
    if (typeof rawShowArena !== "boolean") {
      return { ok: false };
    }
    out.showArenaTasks = rawShowArena;
  }

  return { ok: true, value: Object.keys(out).length > 0 ? out : null };
}

export function buildSettingsBackupPayload(
  state: BuildSettingsBackupInput
): RaidBoardBackupPayloadV2 {
  const profileId = (state.activeProfile?.profileId || state.selectedProfileId || "").trim();
  const profileNickname = state.activeProfile?.nickname?.trim();
  const normalizedNotes = normalizeNotesRecord(state.taskNotes);

  return {
    schema: BACKUP_SCHEMA,
    version: BACKUP_VERSION,
    exportedAtUtc: state.exportedAtUtc ?? new Date().toISOString(),
    profileId,
    ...(profileNickname ? { profileNickname } : {}),
    pins: {
      pinnedTaskIds: normalizeStringPinArray(state.pinnedTaskIds),
      pinnedHideoutTargets: normalizeHideoutTargetArray(state.pinnedHideoutTargets),
      pinnedCraftIds: normalizeStringPinArray(state.pinnedCraftIds),
    },
    preferences: {
      allocationPriority:
        state.allocationPriority === "hideout_first" ? "hideout_first" : "tasks_first",
      includeRepeatablesInItems: Boolean(state.includeRepeatablesInItems),
    },
    taskVisibility: extractVisibilityDto(state.taskVisibility),
    ...(normalizedNotes && Object.keys(normalizedNotes).length > 0
      ? { notes: normalizedNotes }
      : {}),
  };
}

export function parseSettingsBackupJson(raw: string): SettingsBackupParseResult {
  if (typeof raw !== "string") {
    return { ok: false, error: "invalid_json" };
  }

  let parsed: unknown;
  try {
    parsed = JSON.parse(raw);
  } catch {
    return { ok: false, error: "invalid_json" };
  }

  if (!isPlainRecord(parsed)) {
    return { ok: false, error: "invalid_payload" };
  }

  if (parsed.schema !== BACKUP_SCHEMA) {
    return { ok: false, error: "unsupported_schema" };
  }

  if (parsed.version !== 1 && parsed.version !== BACKUP_VERSION) {
    return { ok: false, error: "unsupported_version" };
  }

  if (typeof parsed.exportedAtUtc !== "string" || !parsed.exportedAtUtc.trim()) {
    return { ok: false, error: "invalid_payload" };
  }

  if (typeof parsed.profileId !== "string") {
    return { ok: false, error: "invalid_payload" };
  }

  if (
    parsed.profileNickname !== undefined &&
    parsed.profileNickname !== null &&
    typeof parsed.profileNickname !== "string"
  ) {
    return { ok: false, error: "invalid_payload" };
  }

  if (!isPlainRecord(parsed.pins)) {
    return { ok: false, error: "invalid_payload" };
  }

  const rawTaskPins =
    parsed.version === 1
      ? (parsed.pins.pinnedTaskIds ?? parsed.pins.pinnedQuestIds)
      : (parsed.pins.pinnedTaskIds ?? parsed.pins.pinnedQuestIds);
  const rawHideoutPins = parsed.pins.pinnedHideoutTargets;
  const rawCraftPins = parsed.pins.pinnedCraftIds;
  if (
    !validateStringArray(rawTaskPins) ||
    !validateStringArray(rawHideoutPins) ||
    !validateStringArray(rawCraftPins)
  ) {
    return { ok: false, error: "invalid_payload" };
  }

  if (!isPlainRecord(parsed.preferences)) {
    return { ok: false, error: "invalid_payload" };
  }

  const rawPriority = parsed.preferences.allocationPriority;
  let normalizedPriority: "tasks_first" | "hideout_first";
  if (rawPriority === "hideout_first") {
    normalizedPriority = "hideout_first";
  } else if (rawPriority === "tasks_first" || rawPriority === "quests_first") {
    normalizedPriority = "tasks_first";
  } else {
    return { ok: false, error: "invalid_payload" };
  }

  const rawIncludeRepeatables = parsed.preferences.includeRepeatablesInItems;
  if (typeof rawIncludeRepeatables !== "boolean") {
    return { ok: false, error: "invalid_payload" };
  }

  const rawVisibility =
    parsed.taskVisibility !== undefined ? parsed.taskVisibility : parsed.questVisibility;
  const visParsed = parseTaskVisibilityField(rawVisibility);
  if (!visParsed.ok) {
    return { ok: false, error: "invalid_payload" };
  }

  let parsedNotes: Record<string, string> | undefined;
  if (parsed.notes !== undefined && parsed.notes !== null) {
    if (!isPlainRecord(parsed.notes)) {
      return { ok: false, error: "invalid_payload" };
    }
    const entries: Record<string, string> = {};
    for (const [k, v] of Object.entries(parsed.notes)) {
      if (typeof v !== "string") {
        return { ok: false, error: "invalid_payload" };
      }
      entries[k] = v;
    }
    parsedNotes = normalizeNotesRecord(entries) ?? {};
  }

  const profileNickname =
    typeof parsed.profileNickname === "string" && parsed.profileNickname.trim()
      ? parsed.profileNickname.trim()
      : undefined;

  return {
    ok: true,
    data: {
      schema: BACKUP_SCHEMA,
      version: BACKUP_VERSION,
      exportedAtUtc: parsed.exportedAtUtc.trim(),
      profileId: parsed.profileId.trim(),
      ...(profileNickname ? { profileNickname } : {}),
      pins: {
        pinnedTaskIds: normalizeStringPinArray(rawTaskPins),
        pinnedHideoutTargets: normalizeHideoutTargetArray(rawHideoutPins),
        pinnedCraftIds: normalizeStringPinArray(rawCraftPins),
      },
      preferences: {
        allocationPriority: normalizedPriority,
        includeRepeatablesInItems: rawIncludeRepeatables,
      },
      ...(visParsed.value !== undefined ? { taskVisibility: visParsed.value } : {}),
      ...(parsedNotes !== undefined ? { notes: parsedNotes } : {}),
    },
  };
}
