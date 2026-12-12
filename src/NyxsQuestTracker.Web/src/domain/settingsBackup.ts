import { BACKUP_SCHEMA, BACKUP_VERSION } from "../state/storageVersions";
import type { QuestVisibilitySettingsDto, UpdateQuestVisibilityRequestDto } from "../types/api";
import { makeHideoutPinKey, parseHideoutPinKey } from "./hideoutIntel";

export { BACKUP_SCHEMA, BACKUP_VERSION };
export const MAX_BACKUP_PINS_PER_LIST = 500;

export interface QuestBoardBackupPayloadV1 {
  schema: typeof BACKUP_SCHEMA;
  version: typeof BACKUP_VERSION;
  exportedAtUtc: string;
  profileId: string;
  profileNickname?: string;
  pins: {
    pinnedQuestIds: string[];
    pinnedHideoutTargets: string[];
    pinnedCraftIds: string[];
  };
  preferences: {
    allocationPriority: "quests_first" | "hideout_first";
    includeRepeatablesInItems: boolean;
  };
  questVisibility?: UpdateQuestVisibilityRequestDto | null;
  notes?: Record<string, string>;
}

export type SettingsBackupParseError =
  | "invalid_json"
  | "unsupported_schema"
  | "unsupported_version"
  | "invalid_payload";

export type SettingsBackupParseResult =
  | { ok: true; data: QuestBoardBackupPayloadV1 }
  | { ok: false; error: SettingsBackupParseError };

export interface BuildSettingsBackupInput {
  selectedProfileId?: string;
  activeProfile?: { profileId?: string | null; nickname?: string | null } | null;
  pinnedQuestIds: ReadonlySet<string> | readonly string[];
  pinnedHideoutTargets: ReadonlySet<string> | readonly string[];
  pinnedCraftIds: ReadonlySet<string> | readonly string[];
  allocationPriority: "quests_first" | "hideout_first";
  includeRepeatablesInItems: boolean;
  questVisibility?: QuestVisibilitySettingsDto | UpdateQuestVisibilityRequestDto | null;
  questNotes?: Record<string, string>;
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
  vis: QuestVisibilitySettingsDto | UpdateQuestVisibilityRequestDto | null | undefined
): UpdateQuestVisibilityRequestDto | null {
  if (!vis) return null;
  const out: UpdateQuestVisibilityRequestDto = {};

  if (isEventVisibilityMode(vis.christmasMode)) out.christmasMode = vis.christmasMode;
  if (isEventVisibilityMode(vis.halloweenMode)) out.halloweenMode = vis.halloweenMode;
  if (isEventVisibilityMode(vis.mortarStrikesMode)) out.mortarStrikesMode = vis.mortarStrikesMode;
  if (isEventVisibilityMode(vis.otherEventsMode)) out.otherEventsMode = vis.otherEventsMode;
  if (typeof vis.showArenaQuests === "boolean") out.showArenaQuests = vis.showArenaQuests;

  if (Object.keys(out).length === 0) {
    if (typeof vis.showChristmasEventQuests === "boolean") {
      out.showChristmasEventQuests = vis.showChristmasEventQuests;
    }
    if (typeof vis.showHalloweenEventQuests === "boolean") {
      out.showHalloweenEventQuests = vis.showHalloweenEventQuests;
    }
    if (typeof vis.showMortarStrikesEventQuests === "boolean") {
      out.showMortarStrikesEventQuests = vis.showMortarStrikesEventQuests;
    }
    if (typeof vis.showAllEventQuests === "boolean") {
      out.showAllEventQuests = vis.showAllEventQuests;
    }
  }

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
  for (const [rawQuestId, rawNote] of Object.entries(source)) {
    const questId = rawQuestId.trim();
    if (!questId || typeof rawNote !== "string") continue;
    const note = rawNote.trim().slice(0, 1000);
    if (!note) continue;
    normalized[questId] = note;
    count++;
    if (count >= MAX_BACKUP_PINS_PER_LIST) break;
  }
  return normalized;
}

function parseQuestVisibilityField(
  raw: unknown
): { ok: true; value: UpdateQuestVisibilityRequestDto | null | undefined } | { ok: false } {
  if (raw === undefined || raw === null) {
    return { ok: true, value: raw };
  }
  if (!isPlainRecord(raw)) {
    return { ok: false };
  }

  const out: UpdateQuestVisibilityRequestDto = {};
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

  const boolKeys = [
    "showArenaQuests",
    "showAllEventQuests",
    "showChristmasEventQuests",
    "showHalloweenEventQuests",
    "showMortarStrikesEventQuests",
  ] as const;
  for (const key of boolKeys) {
    if (raw[key] !== undefined) {
      if (typeof raw[key] !== "boolean") {
        return { ok: false };
      }
      out[key] = raw[key];
    }
  }

  return { ok: true, value: Object.keys(out).length > 0 ? out : null };
}

export function buildSettingsBackupPayload(
  state: BuildSettingsBackupInput
): QuestBoardBackupPayloadV1 {
  const profileId = (state.activeProfile?.profileId || state.selectedProfileId || "").trim();
  const profileNickname = state.activeProfile?.nickname?.trim();
  const normalizedNotes = normalizeNotesRecord(state.questNotes);

  return {
    schema: BACKUP_SCHEMA,
    version: BACKUP_VERSION,
    exportedAtUtc: state.exportedAtUtc ?? new Date().toISOString(),
    profileId,
    ...(profileNickname ? { profileNickname } : {}),
    pins: {
      pinnedQuestIds: normalizeStringPinArray(state.pinnedQuestIds),
      pinnedHideoutTargets: normalizeHideoutTargetArray(state.pinnedHideoutTargets),
      pinnedCraftIds: normalizeStringPinArray(state.pinnedCraftIds),
    },
    preferences: {
      allocationPriority:
        state.allocationPriority === "hideout_first" ? "hideout_first" : "quests_first",
      includeRepeatablesInItems: Boolean(state.includeRepeatablesInItems),
    },
    questVisibility: extractVisibilityDto(state.questVisibility),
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

  const rawQuestPins = parsed.pins.pinnedQuestIds;
  const rawHideoutPins = parsed.pins.pinnedHideoutTargets;
  const rawCraftPins = parsed.pins.pinnedCraftIds;
  if (
    !validateStringArray(rawQuestPins) ||
    !validateStringArray(rawHideoutPins) ||
    !validateStringArray(rawCraftPins)
  ) {
    return { ok: false, error: "invalid_payload" };
  }

  if (!isPlainRecord(parsed.preferences)) {
    return { ok: false, error: "invalid_payload" };
  }

  const rawPriority = parsed.preferences.allocationPriority;
  if (rawPriority !== "quests_first" && rawPriority !== "hideout_first") {
    return { ok: false, error: "invalid_payload" };
  }

  const rawIncludeRepeatables = parsed.preferences.includeRepeatablesInItems;
  if (typeof rawIncludeRepeatables !== "boolean") {
    return { ok: false, error: "invalid_payload" };
  }

  const visParsed = parseQuestVisibilityField(parsed.questVisibility);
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
        pinnedQuestIds: normalizeStringPinArray(rawQuestPins),
        pinnedHideoutTargets: normalizeHideoutTargetArray(rawHideoutPins),
        pinnedCraftIds: normalizeStringPinArray(rawCraftPins),
      },
      preferences: {
        allocationPriority: rawPriority,
        includeRepeatablesInItems: rawIncludeRepeatables,
      },
      ...(visParsed.value !== undefined ? { questVisibility: visParsed.value } : {}),
      ...(parsedNotes !== undefined ? { notes: parsedNotes } : {}),
    },
  };
}
