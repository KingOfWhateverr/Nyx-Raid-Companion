/**
 * Settings backup export/import codec (`BACKUP_SCHEMA` / `BACKUP_VERSION`).
 *
 * Restores are strictly scoped to user UI state (pins, notes, local preferences,
 * and task visibility flags) and never mutate SPT profile progress or game data.
 * All imported arrays and records are schema-validated, deduplicated, and clamped
 * to `MAX_BACKUP_PINS_PER_LIST` before persisting.
 */
import { BACKUP_SCHEMA, BACKUP_VERSION } from "../state/storageVersions";
import type { TaskVisibilitySettingsDto, UpdateTaskVisibilityRequestDto } from "../types/api";
import { makeHideoutPinKey, parseHideoutPinKey } from "./hideoutIntel";

export { BACKUP_SCHEMA, BACKUP_VERSION };
export const MAX_BACKUP_PINS_PER_LIST = 500;
const MAX_BACKUP_PIN_ID_LENGTH = 128;

export interface RaidBoardBackupPayload {
  schema: typeof BACKUP_SCHEMA;
  version: typeof BACKUP_VERSION;
  exportedAtUtc: string;
  profileId: string;
  profileNickname?: string;
  pins: {
    pinnedTaskIds: string[];
    pinnedHideoutTargets: string[];
    pinnedCraftIds: string[];
    pinnedCraftUnlockIds?: string[];
    pinnedItemTpls?: string[];
    pinnedAchievementIds?: string[];
    pinnedEndingId?: string | null;
  };
  preferences: {
    allocationPriority: "tasks_first" | "hideout_first";
    includeRepeatablesInItems: boolean;
    autoFocusRaidMap?: boolean;
    autoInRaidHud?: boolean;
    autoUnpinCompleted?: boolean;
    showArchivedAchievements?: boolean;
    storySpoilerMode?: "progressive" | "full";
  };
  taskVisibility?: UpdateTaskVisibilityRequestDto | null;
  notes?: Record<string, string>;
}

export type SettingsBackupParseError =
  | "invalid_json"
  | "unsupported_schema"
  | "unsupported_version"
  | "invalid_payload";

export type SettingsBackupParseResult =
  | { ok: true; data: RaidBoardBackupPayload }
  | { ok: false; error: SettingsBackupParseError };

export type SettingsBackupImportError = SettingsBackupParseError | "save_failed";

export type SettingsBackupImportResult =
  | { ok: true; data: RaidBoardBackupPayload }
  | { ok: false; error: SettingsBackupImportError };

export interface BuildSettingsBackupInput {
  selectedProfileId?: string;
  activeProfile?: { profileId?: string | null; nickname?: string | null } | null;
  pinnedTaskIds: ReadonlySet<string> | readonly string[];
  pinnedHideoutTargets: ReadonlySet<string> | readonly string[];
  pinnedCraftIds: ReadonlySet<string> | readonly string[];
  pinnedCraftUnlockIds?: ReadonlySet<string> | readonly string[];
  pinnedItemTpls?: ReadonlySet<string> | readonly string[];
  pinnedAchievementIds?: ReadonlySet<string> | readonly string[];
  pinnedEndingId?: string | null;
  allocationPriority: "tasks_first" | "hideout_first";
  includeRepeatablesInItems: boolean;
  autoFocusRaidMap?: boolean;
  autoInRaidHud?: boolean;
  autoUnpinCompleted?: boolean;
  showArchivedAchievements?: boolean;
  storySpoilerMode?: "progressive" | "full";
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
    const normalizedKey = makeHideoutPinKey(parsed.areaType, parsed.level);
    if (seen.has(normalizedKey)) continue;
    seen.add(normalizedKey);
    out.push(normalizedKey);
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

  if (raw.showArenaTasks !== undefined) {
    if (typeof raw.showArenaTasks !== "boolean") {
      return { ok: false };
    }
    out.showArenaTasks = raw.showArenaTasks;
  }

  return { ok: true, value: Object.keys(out).length > 0 ? out : null };
}

export function buildSettingsBackupPayload(
  state: BuildSettingsBackupInput
): RaidBoardBackupPayload {
  const profileId = (state.activeProfile?.profileId || state.selectedProfileId || "").trim();
  const profileNickname = state.activeProfile?.nickname?.trim();
  const normalizedNotes = normalizeNotesRecord(state.taskNotes) ?? {};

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
      ...(state.pinnedCraftUnlockIds && {
        pinnedCraftUnlockIds: normalizeStringPinArray(state.pinnedCraftUnlockIds),
      }),
      ...(state.pinnedItemTpls && {
        pinnedItemTpls: normalizeStringPinArray(state.pinnedItemTpls),
      }),
      ...(state.pinnedAchievementIds && {
        pinnedAchievementIds: normalizeStringPinArray(state.pinnedAchievementIds),
      }),
      ...(state.pinnedEndingId !== undefined && {
        pinnedEndingId:
          typeof state.pinnedEndingId === "string" && state.pinnedEndingId.trim().length > 0
            ? state.pinnedEndingId.trim()
            : null,
      }),
    },
    preferences: {
      allocationPriority:
        state.allocationPriority === "hideout_first" ? "hideout_first" : "tasks_first",
      includeRepeatablesInItems: Boolean(state.includeRepeatablesInItems),
      ...(state.autoFocusRaidMap !== undefined && { autoFocusRaidMap: state.autoFocusRaidMap }),
      ...(state.autoInRaidHud !== undefined && { autoInRaidHud: state.autoInRaidHud }),
      ...(state.autoUnpinCompleted !== undefined && {
        autoUnpinCompleted: state.autoUnpinCompleted,
      }),
      ...(state.showArchivedAchievements !== undefined && {
        showArchivedAchievements: state.showArchivedAchievements,
      }),
      ...(state.storySpoilerMode !== undefined && {
        storySpoilerMode: state.storySpoilerMode === "full" ? "full" : "progressive",
      }),
    },
    taskVisibility: extractVisibilityDto(state.taskVisibility),
    notes: normalizedNotes,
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

  if (parsed.version !== BACKUP_VERSION) {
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

  const rawTaskPins = parsed.pins.pinnedTaskIds;
  const rawHideoutPins = parsed.pins.pinnedHideoutTargets;
  const rawCraftPins = parsed.pins.pinnedCraftIds;
  const rawCraftUnlockPins = parsed.pins.pinnedCraftUnlockIds;
  const rawItemPins = parsed.pins.pinnedItemTpls;
  const rawAchievementPins = parsed.pins.pinnedAchievementIds;
  const rawEndingPin = parsed.pins.pinnedEndingId;
  if (
    !validateStringArray(rawTaskPins) ||
    !validateStringArray(rawHideoutPins) ||
    !validateStringArray(rawCraftPins) ||
    (rawCraftUnlockPins !== undefined && !validateStringArray(rawCraftUnlockPins)) ||
    (rawItemPins !== undefined && !validateStringArray(rawItemPins)) ||
    (rawAchievementPins !== undefined && !validateStringArray(rawAchievementPins)) ||
    (rawEndingPin !== undefined &&
      rawEndingPin !== null &&
      (typeof rawEndingPin !== "string" || rawEndingPin.trim().length > MAX_BACKUP_PIN_ID_LENGTH))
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
  } else if (rawPriority === "tasks_first") {
    normalizedPriority = "tasks_first";
  } else {
    return { ok: false, error: "invalid_payload" };
  }

  const {
    autoFocusRaidMap,
    autoInRaidHud,
    autoUnpinCompleted,
    showArchivedAchievements,
    storySpoilerMode,
  } = parsed.preferences;
  if (autoFocusRaidMap !== undefined && typeof autoFocusRaidMap !== "boolean") {
    return { ok: false, error: "invalid_payload" };
  }
  if (autoInRaidHud !== undefined && typeof autoInRaidHud !== "boolean") {
    return { ok: false, error: "invalid_payload" };
  }
  if (autoUnpinCompleted !== undefined && typeof autoUnpinCompleted !== "boolean") {
    return { ok: false, error: "invalid_payload" };
  }
  if (showArchivedAchievements !== undefined && typeof showArchivedAchievements !== "boolean") {
    return { ok: false, error: "invalid_payload" };
  }
  if (
    storySpoilerMode !== undefined &&
    storySpoilerMode !== "progressive" &&
    storySpoilerMode !== "full"
  ) {
    return { ok: false, error: "invalid_payload" };
  }

  const rawIncludeRepeatables = parsed.preferences.includeRepeatablesInItems;
  if (typeof rawIncludeRepeatables !== "boolean") {
    return { ok: false, error: "invalid_payload" };
  }

  const visParsed = parseTaskVisibilityField(parsed.taskVisibility);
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
    if (Object.keys(entries).length > MAX_BACKUP_PINS_PER_LIST) {
      return { ok: false, error: "invalid_payload" };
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
        ...(rawCraftUnlockPins !== undefined && {
          pinnedCraftUnlockIds: normalizeStringPinArray(rawCraftUnlockPins),
        }),
        ...(rawItemPins !== undefined && { pinnedItemTpls: normalizeStringPinArray(rawItemPins) }),
        ...(rawAchievementPins !== undefined && {
          pinnedAchievementIds: normalizeStringPinArray(rawAchievementPins),
        }),
        ...(rawEndingPin !== undefined && {
          pinnedEndingId:
            typeof rawEndingPin === "string" && rawEndingPin.trim().length > 0
              ? rawEndingPin.trim()
              : null,
        }),
      },
      preferences: {
        allocationPriority: normalizedPriority,
        includeRepeatablesInItems: rawIncludeRepeatables,
        ...(autoFocusRaidMap !== undefined && { autoFocusRaidMap }),
        ...(autoInRaidHud !== undefined && { autoInRaidHud }),
        ...(autoUnpinCompleted !== undefined && { autoUnpinCompleted }),
        ...(showArchivedAchievements !== undefined && { showArchivedAchievements }),
        ...(storySpoilerMode !== undefined && { storySpoilerMode }),
      },
      ...(visParsed.value !== undefined ? { taskVisibility: visParsed.value } : {}),
      ...(parsedNotes !== undefined ? { notes: parsedNotes } : {}),
    },
  };
}
