import { useEffect, useState } from "preact/hooks";
import {
  ApiError,
  replaceTaskNotes as apiReplaceTaskNotes,
  saveTaskNote as apiSaveTaskNote,
  setProfile as apiSetProfile,
  triggerRebuild as apiTriggerRebuild,
  updateLocale as apiUpdateLocale,
  updateTaskVisibility as apiUpdateTaskVisibility,
  fetchAchievements,
  fetchHideout,
  fetchIndexTree,
  fetchItems,
  fetchLocaleSettings,
  fetchMeta,
  fetchPinnedTasks,
  fetchProfiles,
  fetchRebuildStatus,
  fetchSkills,
  fetchSquadProgress,
  fetchStatus,
  fetchStoryIndex,
  fetchStoryStatus,
  fetchTaskNotes,
  fetchTaskVisibility,
  fetchVersions,
  isRequestTimeoutError,
  updatePinnedTasks,
  updatePins,
} from "../api/client";
import { OPERATIONAL_SECTION_SENTINEL } from "../domain/eftIds";
import {
  evaluateCraftReadiness,
  makeHideoutPinKey,
  parseHideoutPinKey,
} from "../domain/hideoutIntel";
import {
  buildItemLabelsByTpl,
  buildRecapBaseline,
  diffRecapBaselines,
  type PostRaidRecapEvent,
  type ProfileRecapBaseline,
  type RecapItemCountEntry,
  type RecapObjectiveProgressEntry,
} from "../domain/liveLoadout";
import { CaseInsensitiveMap } from "../domain/lookup";
import {
  parseSettingsBackupJson,
  type RaidBoardBackupPayload,
  type SettingsBackupImportResult,
} from "../domain/settingsBackup";
import { getEffectiveSquadIds, MAX_SQUAD_MEMBERS } from "../domain/squadIntel";
import {
  type BuiltTaskIndex,
  buildLiveStatusMaps,
  buildTaskIndex,
  type LiveStatusMaps,
  normalizeMapBucketId,
  pickDefaultTraderId,
} from "../domain/taskIndex";
import { normalizeSptLocaleCode } from "../i18n";
import {
  type AchievementProgressResponseDto,
  type CashBalancesDto,
  type FikaRaidSquadDto,
  type HideoutProgressResponseDto,
  type IndexBuildStateSnapshotDto,
  type LocaleSettingsResponseDto,
  type OwnedKeyStatusDto,
  type PinnedTasksResponseDto,
  type PmcLoadoutSnapshotDto,
  type RaidBoardMetaDto,
  type RaidBoardProfileSummaryDto,
  type RepeatableTaskDto,
  type RequiredItemCategoryCountDto,
  type RequiredItemInventoryStackDto,
  type ScavInventoryItemDto,
  type SkillProgressGroupDto,
  type SquadProgressResponseDto,
  type StashWeaponDurabilityDto,
  type StoryIndexResponseDto,
  type StoryStatusResponseDto,
  type TaskNotesResponseDto,
  TaskStatus,
  type TaskStatusProfileDto,
  type TaskStatusTraderInfoDto,
  type TaskTreeIndexResponseDto,
  type TaskVisibilitySettingsDto,
  type UpdateTaskVisibilityRequestDto,
} from "../types/api";
import {
  type AppView,
  type DashboardTab,
  getDefaultTabForView,
  getViewForDashboardTab,
  parseRouteFromLocation,
  pushRoute,
  type RouteState,
  type StoryTab,
  type TasksMode,
} from "./router";
import {
  ALLOC_PRIORITY_KEY,
  AUTO_FOCUS_RAID_MAP_KEY,
  AUTO_IN_RAID_HUD_KEY,
  AUTO_UNPIN_COMPLETED_KEY,
  INCLUDE_REPEATABLES_KEY,
  INDEX_CACHE_PREFIX,
  RECAP_BASELINE_PREFIX,
  RECAP_FEED_PREFIX,
  SELECTED_PROFILE_KEY,
  SHOW_ARCHIVED_ACHIEVEMENTS_KEY,
  SHOW_INTERNAL_IDS_KEY,
  SQUAD_MAP_SORT_KEY,
  SQUAD_PROFILE_IDS_KEY,
  STORY_INDEX_CACHE_PREFIX,
  STORY_SPOILER_MODE_KEY,
  THEME_STORAGE_KEY,
  UI_LOCALE_OVERRIDE_KEY,
} from "./storageVersions";

export type BootStage =
  | "connecting"
  | "warming"
  | "loading_index"
  | "loading_live"
  | "ready"
  | "error";

export type SyncHealth = "live" | "syncing" | "paused" | "retrying";

export type AllocationPriorityMode = "tasks_first" | "hideout_first";

export type StorySpoilerMode = "progressive" | "full";

export type SquadMapSortMode = "my_tasks" | "squad_overlap";

export type Theme = "dark" | "light" | "system";

function readPreference(key: string): string | null {
  try {
    return window.localStorage.getItem(key);
  } catch {
    return null;
  }
}

function writePreference(key: string, value: string): void {
  try {
    window.localStorage.setItem(key, value);
  } catch {
    // Preferences still apply when storage is unavailable.
  }
}

export interface AppStoreState {
  theme: Theme;
  showInternalIds: boolean;
  showArchivedAchievements: boolean;
  focusedStoryStepId: string | null;
  focusedStoryTapeId: string | null;
  inRaid: boolean;
  inRaidLocation: string | null;
  inRaidCharacter: "pmc" | "scav" | null;
  fikaRaid: FikaRaidSquadDto | null;
  inRaidHudOpen: boolean;
  inRaidCheckedKeys: ReadonlySet<string>;
  raidPrepMode: "pmc" | "scav";
  autoFocusRaidMap: boolean;
  autoInRaidHud: boolean;
  autoUnpinCompleted: boolean;
  scavItems: ScavInventoryItemDto[];
  categoryMatchedItemNames: Record<string, string[]>;
  stashWeaponDurabilities: StashWeaponDurabilityDto[];
  bootStage: BootStage;
  bootMessage: string;
  bootError: string | null;
  warmingState: IndexBuildStateSnapshotDto | null;
  syncHealth: SyncHealth;
  lastSyncedAt: string | null;
  route: RouteState;

  meta: RaidBoardMetaDto | null;
  tree: TaskTreeIndexResponseDto | null;
  taskIndex: BuiltTaskIndex | null;

  profiles: RaidBoardProfileSummaryDto[];
  selectedProfileId: string;
  activeProfile: TaskStatusProfileDto | null;
  discoveredProfileBannerNickname: string | null;

  statusVersion: string;
  itemsVersion: string;
  hideoutVersion: string;
  skillsVersion: string;
  achievementsVersion: string;
  settingsVersion: string;
  storyIndexVersion: string;
  storyStatusVersion: string;
  squadVersion: string;
  squadProfileIds: string[];
  squadProgress: SquadProgressResponseDto | null;
  squadMapSort: SquadMapSortMode;

  storyIndex: StoryIndexResponseDto | null;
  storyStatus: StoryStatusResponseDto | null;
  storySpoilerMode: StorySpoilerMode;

  traderStatusById: Map<string, TaskStatusTraderInfoDto>;
  statusMaps: LiveStatusMaps;
  repeatableTasks: RepeatableTaskDto[];
  inventoryStacks: RequiredItemInventoryStackDto[];
  categoryCounts: Record<string, RequiredItemCategoryCountDto>;
  loadout: PmcLoadoutSnapshotDto | null;
  ownedKeys: OwnedKeyStatusDto[];
  cashBalances: CashBalancesDto | null;
  recapEvents: PostRaidRecapEvent[];
  unreadRecapCount: number;
  dismissedTaskRaidSignature: string | null;
  hideoutProgress: HideoutProgressResponseDto | null;
  skillGroups: SkillProgressGroupDto[];
  achievementsProgress: AchievementProgressResponseDto | null;
  raidPrepPinnedOnly: boolean;
  includeAvailableInPrep: boolean;
  pinnedRailCollapsed: boolean;

  selectedItemTpl: string | null;
  selectedHideoutAreaType: number | null;
  selectedAchievementId: string | null;
  selectedOperationalTaskId: string | null;
  selectedTraderTaskId: string | null;
  treeHighlightedTaskId: string | null;
  treeResetNonce: number;
  storyResetNonce: number;

  pinnedTaskIds: Set<string>;
  pinnedHideoutTargets: Set<string>;
  pinnedCraftIds: Set<string>;
  pinnedCraftUnlockIds: Set<string>;
  pinnedItemTpls: Set<string>;
  pinnedAchievementIds: Set<string>;
  pinnedEndingId: string | null;
  taskNotes: Record<string, string>;
  allocationPriority: AllocationPriorityMode;
  includeRepeatablesInItems: boolean;

  taskVisibility: TaskVisibilitySettingsDto | null;
  localeSettings: LocaleSettingsResponseDto | null;
  uiLocaleOverride: string | null;
  rebuildState: IndexBuildStateSnapshotDto | null;
  isUpdatingSettings: boolean;
}

const MAX_RECAP_FEED_EVENTS = 40;
const MAX_PINS_PER_PROFILE = 500;
const MAX_NOTE_LENGTH = 1000;
const POLL_INTERVAL_MS = 3500;
const IN_RAID_POLL_INTERVAL_MS = 15000;
const POLL_RETRY_BASE_MS = 5000;
const POLL_RETRY_MAX_MS = 30000;
const WARMING_RETRY_MS = 2000;
const REBUILD_RETRY_MAX = 6;
const REBUILD_RETRY_BACKOFF_MS = 1500;

type ProfileSnapshot = Pick<
  AppStoreState,
  | "selectedProfileId"
  | "activeProfile"
  | "statusVersion"
  | "itemsVersion"
  | "hideoutVersion"
  | "skillsVersion"
  | "achievementsVersion"
  | "settingsVersion"
  | "storyStatusVersion"
  | "storyStatus"
  | "traderStatusById"
  | "statusMaps"
  | "repeatableTasks"
  | "inventoryStacks"
  | "inRaid"
  | "inRaidLocation"
  | "inRaidCharacter"
  | "fikaRaid"
  | "scavItems"
  | "categoryMatchedItemNames"
  | "stashWeaponDurabilities"
  | "categoryCounts"
  | "loadout"
  | "ownedKeys"
  | "cashBalances"
  | "hideoutProgress"
  | "skillGroups"
  | "achievementsProgress"
  | "pinnedTaskIds"
  | "pinnedHideoutTargets"
  | "pinnedCraftIds"
  | "pinnedCraftUnlockIds"
  | "pinnedItemTpls"
  | "pinnedAchievementIds"
  | "pinnedEndingId"
  | "taskNotes"
  | "recapEvents"
  | "unreadRecapCount"
  | "dismissedTaskRaidSignature"
>;

function routesEqual(a: RouteState, b: RouteState): boolean {
  return (
    a.view === b.view &&
    a.trader === b.trader &&
    a.map === b.map &&
    a.task === b.task &&
    a.focus === b.focus &&
    a.tab === b.tab &&
    a.mode === b.mode &&
    a.storyTab === b.storyTab &&
    a.chapter === b.chapter &&
    (a.profile ?? null) === (b.profile ?? null)
  );
}

const HTML_LANG_BY_LOCALE: Record<string, string> = {
  ch: "zh-CN",
  cz: "cs",
  en: "en",
  es: "es",
  "es-mx": "es-MX",
  fr: "fr",
  ge: "de",
  hu: "hu",
  it: "it",
  jp: "ja",
  kr: "ko",
  pl: "pl",
  po: "pt-BR",
  ro: "ro",
  ru: "ru",
  sk: "sk",
  tu: "tr",
};

export function resolveHtmlLangTag(localeCode: string | null | undefined): string {
  const spt = normalizeSptLocaleCode(localeCode);
  return HTML_LANG_BY_LOCALE[spt] ?? "en";
}

export function syncDocumentLang(localeCode: string | null | undefined): void {
  if (typeof document === "undefined" || !document.documentElement) {
    return;
  }
  const nextLang = resolveHtmlLangTag(localeCode);
  if (document.documentElement.lang !== nextLang) {
    document.documentElement.lang = nextLang;
  }
}

export function normalizeAllocationPriority(raw: unknown): AllocationPriorityMode {
  if (raw === "hideout_first") return "hideout_first";
  if (raw === "tasks_first" || raw === "quests_first") return "tasks_first";
  return "tasks_first";
}

function isPlainRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

function isStringArray(value: unknown): value is string[] {
  return Array.isArray(value) && value.every((item) => typeof item === "string");
}

function isFileLike(value: File | RaidBoardBackupPayload): value is File {
  return typeof (value as File).text === "function" && !("schema" in value);
}

function parseNumberRecord<T extends number = number>(raw: unknown): Record<string, T> | null {
  if (!isPlainRecord(raw)) return null;
  const out: Record<string, T> = {};
  for (const [key, val] of Object.entries(raw)) {
    if (typeof val !== "number" || !Number.isFinite(val)) {
      return null;
    }
    out[key] = val as T;
  }
  return out;
}

function parseObjectiveProgressRecord(
  raw: unknown
): Record<string, RecapObjectiveProgressEntry> | null {
  if (!isPlainRecord(raw)) return null;
  const out: Record<string, RecapObjectiveProgressEntry> = {};
  for (const [key, val] of Object.entries(raw)) {
    if (!isPlainRecord(val)) return null;
    if (
      typeof val.current !== "number" ||
      !Number.isFinite(val.current) ||
      typeof val.required !== "number" ||
      !Number.isFinite(val.required) ||
      typeof val.complete !== "boolean"
    ) {
      return null;
    }
    out[key] = {
      current: val.current,
      required: val.required,
      complete: val.complete,
    };
  }
  return out;
}

function parseItemCountsRecord(raw: unknown): Record<string, RecapItemCountEntry> | null {
  if (!isPlainRecord(raw)) return null;
  const out: Record<string, RecapItemCountEntry> = {};
  for (const [key, val] of Object.entries(raw)) {
    if (!isPlainRecord(val)) return null;
    if (
      typeof val.total !== "number" ||
      !Number.isFinite(val.total) ||
      typeof val.fir !== "number" ||
      !Number.isFinite(val.fir)
    ) {
      return null;
    }
    out[key] = {
      total: val.total,
      fir: val.fir,
    };
  }
  return out;
}

function readStoredRecapBaseline(profileId: string): ProfileRecapBaseline | null {
  if (!profileId || typeof window === "undefined") return null;
  const storageKey = `${RECAP_BASELINE_PREFIX}${profileId}`;
  try {
    const raw = window.localStorage.getItem(storageKey);
    if (!raw) return null;
    const parsed: unknown = JSON.parse(raw);
    if (!isPlainRecord(parsed)) {
      window.localStorage.removeItem(storageKey);
      return null;
    }
    if (
      parsed.version !== 2 ||
      parsed.profileId !== profileId ||
      (parsed.indexVersion !== undefined && typeof parsed.indexVersion !== "string") ||
      (parsed.capturedAtUtc !== undefined && typeof parsed.capturedAtUtc !== "string") ||
      (parsed.level !== undefined &&
        (typeof parsed.level !== "number" || !Number.isFinite(parsed.level))) ||
      (parsed.experience !== undefined &&
        (typeof parsed.experience !== "number" || !Number.isFinite(parsed.experience))) ||
      !isStringArray(parsed.taskRaidTpls)
    ) {
      window.localStorage.removeItem(storageKey);
      return null;
    }

    const taskStatuses = parseNumberRecord<TaskStatus>(parsed.taskStatuses);
    const objectiveProgress = parseObjectiveProgressRecord(parsed.objectiveProgress);
    const itemCounts = parseItemCountsRecord(parsed.itemCounts);
    if (!taskStatuses || !objectiveProgress || !itemCounts) {
      window.localStorage.removeItem(storageKey);
      return null;
    }

    let hideoutLevels: Record<string, number> | undefined;
    if (parsed.hideoutLevels !== undefined) {
      const validated = parseNumberRecord(parsed.hideoutLevels);
      if (!validated) {
        window.localStorage.removeItem(storageKey);
        return null;
      }
      hideoutLevels = validated;
    }

    let hideoutReadyKeys: string[] | undefined;
    if (parsed.hideoutReadyKeys !== undefined) {
      if (!isStringArray(parsed.hideoutReadyKeys)) {
        window.localStorage.removeItem(storageKey);
        return null;
      }
      hideoutReadyKeys = [...parsed.hideoutReadyKeys];
    }

    let readyCraftIds: string[] | undefined;
    if (parsed.readyCraftIds !== undefined) {
      if (!isStringArray(parsed.readyCraftIds)) {
        window.localStorage.removeItem(storageKey);
        return null;
      }
      readyCraftIds = [...parsed.readyCraftIds];
    }

    let unlockedAchievementIds: string[] | undefined;
    if (parsed.unlockedAchievementIds !== undefined) {
      if (!isStringArray(parsed.unlockedAchievementIds)) {
        window.localStorage.removeItem(storageKey);
        return null;
      }
      unlockedAchievementIds = [...parsed.unlockedAchievementIds];
    }

    return {
      version: 2,
      profileId,
      indexVersion: typeof parsed.indexVersion === "string" ? parsed.indexVersion : "",
      capturedAtUtc: typeof parsed.capturedAtUtc === "string" ? parsed.capturedAtUtc : "",
      level: typeof parsed.level === "number" ? parsed.level : 0,
      experience: typeof parsed.experience === "number" ? parsed.experience : 0,
      taskStatuses,
      objectiveProgress,
      itemCounts,
      taskRaidTpls: [...parsed.taskRaidTpls],
      ...(hideoutLevels !== undefined ? { hideoutLevels } : {}),
      ...(hideoutReadyKeys !== undefined ? { hideoutReadyKeys } : {}),
      ...(readyCraftIds !== undefined ? { readyCraftIds } : {}),
      ...(unlockedAchievementIds !== undefined ? { unlockedAchievementIds } : {}),
    };
  } catch {
    try {
      window.localStorage.removeItem(storageKey);
    } catch {
      // Ignore storage removal errors
    }
    return null;
  }
}

function writeStoredRecapBaseline(profileId: string, baseline: ProfileRecapBaseline): void {
  if (!profileId || typeof window === "undefined") return;
  try {
    window.localStorage.setItem(`${RECAP_BASELINE_PREFIX}${profileId}`, JSON.stringify(baseline));
  } catch {
    // Ignore storage write errors
  }
}

function readStoredRecapFeed(profileId: string): PostRaidRecapEvent[] {
  if (!profileId || typeof window === "undefined") return [];
  const storageKey = `${RECAP_FEED_PREFIX}${profileId}`;
  try {
    const raw = window.localStorage.getItem(storageKey);
    if (!raw) return [];
    const parsed = JSON.parse(raw) as unknown;
    if (!Array.isArray(parsed)) {
      window.localStorage.removeItem(storageKey);
      return [];
    }
    return parsed
      .filter((entry): entry is PostRaidRecapEvent => {
        if (!entry || typeof entry !== "object") return false;
        const candidate = entry as Partial<PostRaidRecapEvent>;
        return (
          typeof candidate.id === "string" &&
          typeof candidate.kind === "string" &&
          typeof candidate.title === "string" &&
          typeof candidate.timestampUtc === "string"
        );
      })
      .slice(0, MAX_RECAP_FEED_EVENTS);
  } catch {
    try {
      window.localStorage.removeItem(storageKey);
    } catch {
      // Ignore storage removal errors
    }
    return [];
  }
}

function writeStoredRecapFeed(profileId: string, events: readonly PostRaidRecapEvent[]): void {
  if (!profileId || typeof window === "undefined") return;
  try {
    window.localStorage.setItem(
      `${RECAP_FEED_PREFIX}${profileId}`,
      JSON.stringify(events.slice(0, MAX_RECAP_FEED_EVENTS))
    );
  } catch {
    // Ignore storage write errors
  }
}

function normalizePinList(taskIds: readonly string[] | null | undefined): string[] {
  if (!taskIds || taskIds.length === 0) return [];
  const seen = new Set<string>();
  const normalized: string[] = [];
  for (const raw of taskIds) {
    if (typeof raw !== "string") continue;
    const trimmed = raw.trim();
    if (!trimmed) continue;
    const key = trimmed.toLowerCase();
    if (seen.has(key)) continue;
    seen.add(key);
    normalized.push(trimmed);
    if (normalized.length >= MAX_PINS_PER_PROFILE) break;
  }
  return normalized;
}

function toggleStringInPinList(current: ReadonlySet<string>, value: string): string[] {
  const next = new Set(current);
  if (next.has(value)) {
    next.delete(value);
  } else {
    const lower = value.toLowerCase();
    let removedMatch = false;
    for (const existing of next) {
      if (existing.toLowerCase() === lower) {
        next.delete(existing);
        removedMatch = true;
      }
    }
    if (!removedMatch) {
      next.add(value);
    }
  }
  return normalizePinList(Array.from(next));
}

function normalizeHideoutPinList(targets: readonly string[] | null | undefined): string[] {
  if (!targets || targets.length === 0) return [];
  const seen = new Set<string>();
  const normalized: string[] = [];
  for (const raw of targets) {
    if (typeof raw !== "string") continue;
    const parsed = parseHideoutPinKey(raw);
    if (!parsed) continue;
    const normalizedKey = makeHideoutPinKey(parsed.areaType, parsed.level);
    if (seen.has(normalizedKey)) continue;
    seen.add(normalizedKey);
    normalized.push(normalizedKey);
    if (normalized.length >= MAX_PINS_PER_PROFILE) break;
  }
  return normalized;
}

function readStoredAllocPriority(): AllocationPriorityMode {
  if (typeof window === "undefined") return "tasks_first";
  try {
    const raw = window.localStorage.getItem(ALLOC_PRIORITY_KEY);
    return normalizeAllocationPriority(raw);
  } catch {
    return "tasks_first";
  }
}

function writeStoredAllocPriority(mode: AllocationPriorityMode): void {
  if (typeof window === "undefined") return;
  try {
    window.localStorage.setItem(ALLOC_PRIORITY_KEY, mode);
  } catch {
    // Ignore storage write errors
  }
}

function readStoredIncludeRepeatables(): boolean {
  if (typeof window === "undefined") return true;
  try {
    const raw = window.localStorage.getItem(INCLUDE_REPEATABLES_KEY);
    if (raw === "false" || raw === "0") return false;
    return true;
  } catch {
    return true;
  }
}

function writeStoredIncludeRepeatables(include: boolean): void {
  if (typeof window === "undefined") return;
  try {
    window.localStorage.setItem(INCLUDE_REPEATABLES_KEY, include ? "true" : "false");
  } catch {
    // Ignore storage write errors
  }
}

function normalizeTaskNotesMap(
  source: Record<string, string> | null | undefined
): Record<string, string> {
  if (!source || typeof source !== "object") return {};
  const result: Record<string, string> = {};
  let count = 0;
  for (const [rawTaskId, rawNote] of Object.entries(source)) {
    const taskId = rawTaskId.trim();
    if (!taskId || typeof rawNote !== "string") continue;
    const trimmed = rawNote.trim().slice(0, MAX_NOTE_LENGTH);
    if (!trimmed) continue;
    result[taskId] = trimmed;
    count++;
    if (count >= MAX_PINS_PER_PROFILE) break;
  }
  return result;
}

function removeCachedIndex(indexVersion: string): void {
  if (!indexVersion || typeof window === "undefined") return;
  try {
    window.sessionStorage.removeItem(`${INDEX_CACHE_PREFIX}${indexVersion}`);
  } catch {
    // Ignore storage removal errors
  }
}

function readCachedIndex(indexVersion: string): TaskTreeIndexResponseDto | null {
  if (!indexVersion || typeof window === "undefined") return null;
  try {
    const raw = window.sessionStorage.getItem(`${INDEX_CACHE_PREFIX}${indexVersion}`);
    if (!raw) return null;
    const parsed: unknown = JSON.parse(raw);
    if (
      isPlainRecord(parsed) &&
      parsed.indexVersion === indexVersion &&
      Array.isArray(parsed.traders) &&
      parsed.traders.every(
        (t) => isPlainRecord(t) && Array.isArray((t as { tasks?: unknown }).tasks)
      )
    ) {
      return parsed as unknown as TaskTreeIndexResponseDto;
    }
    removeCachedIndex(indexVersion);
  } catch {
    removeCachedIndex(indexVersion);
  }
  return null;
}

function writeCachedIndex(indexVersion: string, tree: TaskTreeIndexResponseDto): void {
  if (!indexVersion) return;
  try {
    const keysToRemove: string[] = [];
    for (let i = 0; i < window.sessionStorage.length; i++) {
      const k = window.sessionStorage.key(i);
      if (k?.startsWith(INDEX_CACHE_PREFIX) && k !== `${INDEX_CACHE_PREFIX}${indexVersion}`) {
        keysToRemove.push(k);
      }
    }
    for (const k of keysToRemove) {
      window.sessionStorage.removeItem(k);
    }
    window.sessionStorage.setItem(`${INDEX_CACHE_PREFIX}${indexVersion}`, JSON.stringify(tree));
  } catch {
    // Graceful fallback if sessionStorage quota is exceeded (e.g. large modded DBs)
  }
}

function readStoredStorySpoilerMode(): StorySpoilerMode {
  return readPreference(STORY_SPOILER_MODE_KEY) === "full" ? "full" : "progressive";
}

function readStoredSquadProfileIds(): string[] {
  const raw = readPreference(SQUAD_PROFILE_IDS_KEY);
  if (!raw) return [];
  try {
    const parsed: unknown = JSON.parse(raw);
    if (!Array.isArray(parsed)) return [];
    const seen = new Set<string>();
    const out: string[] = [];
    for (const item of parsed) {
      if (typeof item !== "string") continue;
      const trimmed = item.trim();
      if (!trimmed) continue;
      const lower = trimmed.toLowerCase();
      if (seen.has(lower)) continue;
      seen.add(lower);
      out.push(trimmed);
      if (out.length >= MAX_SQUAD_MEMBERS) break;
    }
    return out;
  } catch {
    return [];
  }
}

function writeStoredSquadProfileIds(ids: readonly string[]): void {
  writePreference(SQUAD_PROFILE_IDS_KEY, JSON.stringify(ids.slice(0, MAX_SQUAD_MEMBERS)));
}

function readStoredSquadMapSort(): SquadMapSortMode {
  return readPreference(SQUAD_MAP_SORT_KEY) === "squad_overlap" ? "squad_overlap" : "my_tasks";
}

export function readCachedStoryIndex(storyIndexVersion: string): StoryIndexResponseDto | null {
  if (!storyIndexVersion || typeof window === "undefined") return null;
  const key = `${STORY_INDEX_CACHE_PREFIX}${storyIndexVersion}`;
  try {
    const raw = window.sessionStorage.getItem(key);
    if (!raw) return null;
    const parsed: unknown = JSON.parse(raw);
    if (
      isPlainRecord(parsed) &&
      parsed.storyIndexVersion === storyIndexVersion &&
      Array.isArray(parsed.chapters) &&
      Array.isArray(parsed.endings) &&
      isPlainRecord(parsed.evidenceCatalog) &&
      Array.isArray(parsed.evidenceCatalog.majorItems) &&
      Array.isArray(parsed.evidenceCatalog.minorItems) &&
      Array.isArray(parsed.tapes) &&
      Array.isArray(parsed.decisionForks) &&
      Array.isArray(parsed.advisories)
    ) {
      return parsed as unknown as StoryIndexResponseDto;
    }
    window.sessionStorage.removeItem(key);
  } catch {
    try {
      window.sessionStorage.removeItem(key);
    } catch {
      // Ignore storage removal errors
    }
  }
  return null;
}

function writeCachedStoryIndex(storyIndexVersion: string, index: StoryIndexResponseDto): void {
  if (!storyIndexVersion || typeof window === "undefined") return;
  const targetKey = `${STORY_INDEX_CACHE_PREFIX}${storyIndexVersion}`;
  try {
    const keysToRemove: string[] = [];
    for (let i = 0; i < window.sessionStorage.length; i++) {
      const k = window.sessionStorage.key(i);
      if (k?.startsWith(STORY_INDEX_CACHE_PREFIX) && k !== targetKey) {
        keysToRemove.push(k);
      }
    }
    for (const k of keysToRemove) {
      window.sessionStorage.removeItem(k);
    }
    window.sessionStorage.setItem(targetKey, JSON.stringify(index));
  } catch {
    // Graceful fallback if sessionStorage quota is exceeded
  }
}

type EmptyProfileStatePatch = Pick<
  AppStoreState,
  | "activeProfile"
  | "discoveredProfileBannerNickname"
  | "selectedOperationalTaskId"
  | "selectedTraderTaskId"
  | "statusVersion"
  | "itemsVersion"
  | "hideoutVersion"
  | "skillsVersion"
  | "achievementsVersion"
  | "settingsVersion"
  | "storyStatusVersion"
  | "storyStatus"
  | "traderStatusById"
  | "statusMaps"
  | "repeatableTasks"
  | "inventoryStacks"
  | "scavItems"
  | "categoryMatchedItemNames"
  | "stashWeaponDurabilities"
  | "categoryCounts"
  | "loadout"
  | "ownedKeys"
  | "cashBalances"
  | "hideoutProgress"
  | "skillGroups"
  | "achievementsProgress"
  | "pinnedTaskIds"
  | "pinnedHideoutTargets"
  | "pinnedCraftIds"
  | "pinnedCraftUnlockIds"
  | "pinnedItemTpls"
  | "pinnedAchievementIds"
  | "pinnedEndingId"
  | "taskNotes"
>;

function createEmptyProfileStatePatch(): EmptyProfileStatePatch {
  return {
    activeProfile: null,
    discoveredProfileBannerNickname: null,
    selectedOperationalTaskId: null,
    selectedTraderTaskId: null,
    statusVersion: "",
    itemsVersion: "",
    hideoutVersion: "",
    skillsVersion: "",
    achievementsVersion: "",
    settingsVersion: "",
    storyStatusVersion: "",
    storyStatus: null,
    traderStatusById: new CaseInsensitiveMap(),
    statusMaps: buildLiveStatusMaps([]),
    repeatableTasks: [],
    inventoryStacks: [],
    scavItems: [],
    categoryMatchedItemNames: {},
    stashWeaponDurabilities: [],
    categoryCounts: {},
    loadout: null,
    ownedKeys: [],
    cashBalances: null,
    hideoutProgress: null,
    skillGroups: [],
    achievementsProgress: null,
    pinnedTaskIds: new Set(),
    pinnedHideoutTargets: new Set(),
    pinnedCraftIds: new Set(),
    pinnedCraftUnlockIds: new Set(),
    pinnedItemTpls: new Set(),
    pinnedAchievementIds: new Set(),
    pinnedEndingId: null,
    taskNotes: {},
  };
}

/**
 * Central state and sync coordinator for the Raid Board SPA.
 *
 * Concurrency & generation guards:
 * - `bootstrapGeneration`, `pollGeneration`, `refreshGeneration`, `refreshAllSeq`,
 *   `profileSelectionSeq`, and `rebuildPollGeneration` are incrementing counters checked
 *   after every `await` so stale responses from superseded polls, profile switches,
 *   index rebuilds, or `destroy()` calls are silently discarded.
 * - `pinWriteChain` / `noteWriteChain` serialize optimistic pin and note mutations in
 *   FIFO order while `pinMutationSeq` / `noteMutationSeq` prevent older responses or
 *   concurrent polls from overwriting newer optimistic edits.
 *
 * Profile switching (`selectProfile`):
 * - Clears profile-scoped state immediately via `createEmptyProfileStatePatch()` while
 *   keeping `lastCommittedProfileSnapshot` for rollback. If `apiSetProfile` fails before
 *   `switchedOnServer` flips true, the store rolls back to the previous snapshot; once
 *   the server has switched profiles, subsequent live-fetch failures keep the new profile
 *   and mark `syncHealth: "retrying"` so the next poll completes hydration.
 *
 * Polling (`pollTick`):
 * - Polls `/api/versions` (3.5s out of raid, 15s in raid, paused when tab hidden) and
 *   fetches only domains whose version changed, plus full resync on index rebuild,
 *   server-side profile change, or raid exit (triggering post-raid recap diffs).
 */
function createInitialAppStoreState(): AppStoreState {
  const theme = readPreference(THEME_STORAGE_KEY);
  return {
    theme: theme === "light" || theme === "system" ? theme : "dark",
    showInternalIds: readPreference(SHOW_INTERNAL_IDS_KEY) === "true",
    showArchivedAchievements: readPreference(SHOW_ARCHIVED_ACHIEVEMENTS_KEY) === "true",
    focusedStoryStepId: null,
    focusedStoryTapeId: null,
    bootStage: "connecting",
    bootMessage: "Connecting to Nyx Raid Companion…",
    bootError: null,
    warmingState: null,
    syncHealth: "syncing",
    lastSyncedAt: null,
    route:
      typeof window !== "undefined"
        ? parseRouteFromLocation()
        : {
            view: "raid-prep",
            trader: null,
            map: null,
            task: null,
            focus: null,
            tab: "overview",
            mode: "trader",
            storyTab: "chapters",
            chapter: null,
          },
    meta: null,
    tree: null,
    taskIndex: null,
    profiles: [],
    selectedProfileId: "",
    activeProfile: null,
    discoveredProfileBannerNickname: null,
    statusVersion: "",
    itemsVersion: "",
    hideoutVersion: "",
    skillsVersion: "",
    achievementsVersion: "",
    settingsVersion: "",
    storyIndexVersion: "",
    storyStatusVersion: "",
    squadVersion: "",
    squadProfileIds: readStoredSquadProfileIds(),
    squadProgress: null,
    squadMapSort: readStoredSquadMapSort(),
    storyIndex: null,
    storyStatus: null,
    storySpoilerMode: readStoredStorySpoilerMode(),
    traderStatusById: new CaseInsensitiveMap(),
    statusMaps: buildLiveStatusMaps([]),
    repeatableTasks: [],
    inventoryStacks: [],
    inRaid: false,
    inRaidLocation: null,
    inRaidCharacter: null,
    fikaRaid: null,
    inRaidHudOpen: false,
    inRaidCheckedKeys: new Set(),
    scavItems: [],
    categoryMatchedItemNames: {},
    stashWeaponDurabilities: [],
    categoryCounts: {},
    loadout: null,
    ownedKeys: [],
    cashBalances: null,
    recapEvents: [],
    unreadRecapCount: 0,
    dismissedTaskRaidSignature: null,
    hideoutProgress: null,
    skillGroups: [],
    achievementsProgress: null,
    raidPrepPinnedOnly: false,
    raidPrepMode: "pmc",
    autoFocusRaidMap: readPreference(AUTO_FOCUS_RAID_MAP_KEY) !== "false",
    autoInRaidHud: readPreference(AUTO_IN_RAID_HUD_KEY) !== "false",
    autoUnpinCompleted: readPreference(AUTO_UNPIN_COMPLETED_KEY) !== "false",
    includeAvailableInPrep: false,
    pinnedRailCollapsed: false,
    selectedItemTpl: null,
    selectedHideoutAreaType: null,
    selectedAchievementId: null,
    selectedOperationalTaskId: null,
    selectedTraderTaskId: null,
    treeHighlightedTaskId: null,
    treeResetNonce: 0,
    storyResetNonce: 0,
    pinnedTaskIds: new Set(),
    pinnedHideoutTargets: new Set(),
    pinnedCraftIds: new Set(),
    pinnedCraftUnlockIds: new Set(),
    pinnedItemTpls: new Set(),
    pinnedAchievementIds: new Set(),
    pinnedEndingId: null,
    taskNotes: {},
    allocationPriority: readStoredAllocPriority(),
    includeRepeatablesInItems: readStoredIncludeRepeatables(),
    taskVisibility: null,
    localeSettings: null,
    uiLocaleOverride: readPreference(UI_LOCALE_OVERRIDE_KEY),
    rebuildState: null,
    isUpdatingSettings: false,
  };
}

export class AppStore {
  private state: AppStoreState;
  private listeners = new Set<() => void>();
  private pollTimer: number | null = null;
  private rebuildTimer: number | null = null;
  private rebuildPollGeneration = 0;
  private started = false;
  private isPollingInFlight = false;
  private pollGeneration = 0;
  private pendingRaidExitSeq: number | null = null;
  private refreshIndexPromise: Promise<void> | null = null;
  private refreshIndexProfileId: string | undefined = undefined;
  private refreshIndexProfileSeq: number | undefined = undefined;
  private refreshGeneration = 0;
  private refreshAllSeq = 0;
  private bootstrapGeneration = 0;
  private pollFailureCount = 0;
  private bootErrorRetryCount = 0;
  private lastPollTimeMs = 0;
  private pinMutationSeq = 0;
  private pinWriteChain: Promise<void> = Promise.resolve();
  private noteMutationSeq = 0;
  private noteWriteChain: Promise<void> = Promise.resolve();
  private profileSelectionSeq = 0;
  private lastCommittedProfileSnapshot: ProfileSnapshot | null = null;
  private drawerOpenedInApp = false;
  private pinsNeedsRetry = false;
  private notesNeedsRetry = false;
  private manualCompletedPins = new Set<string>();

  private captureProfileSnapshot(): ProfileSnapshot {
    return {
      selectedProfileId: this.state.selectedProfileId,
      activeProfile: this.state.activeProfile,
      statusVersion: this.state.statusVersion,
      itemsVersion: this.state.itemsVersion,
      hideoutVersion: this.state.hideoutVersion,
      skillsVersion: this.state.skillsVersion,
      achievementsVersion: this.state.achievementsVersion,
      settingsVersion: this.state.settingsVersion,
      storyStatusVersion: this.state.storyStatusVersion,
      storyStatus: this.state.storyStatus,
      traderStatusById: this.state.traderStatusById,
      statusMaps: this.state.statusMaps,
      repeatableTasks: this.state.repeatableTasks,
      inventoryStacks: this.state.inventoryStacks,
      inRaid: this.state.inRaid,
      inRaidLocation: this.state.inRaidLocation,
      inRaidCharacter: this.state.inRaidCharacter,
      fikaRaid: this.state.fikaRaid,
      scavItems: this.state.scavItems,
      categoryMatchedItemNames: this.state.categoryMatchedItemNames,
      stashWeaponDurabilities: this.state.stashWeaponDurabilities,
      categoryCounts: this.state.categoryCounts,
      loadout: this.state.loadout,
      ownedKeys: this.state.ownedKeys,
      cashBalances: this.state.cashBalances,
      hideoutProgress: this.state.hideoutProgress,
      skillGroups: this.state.skillGroups,
      achievementsProgress: this.state.achievementsProgress,
      pinnedTaskIds: this.state.pinnedTaskIds,
      pinnedHideoutTargets: this.state.pinnedHideoutTargets,
      pinnedCraftIds: this.state.pinnedCraftIds,
      pinnedCraftUnlockIds: this.state.pinnedCraftUnlockIds,
      pinnedItemTpls: this.state.pinnedItemTpls,
      pinnedAchievementIds: this.state.pinnedAchievementIds,
      pinnedEndingId: this.state.pinnedEndingId,
      taskNotes: this.state.taskNotes,
      recapEvents: this.state.recapEvents,
      unreadRecapCount: this.state.unreadRecapCount,
      dismissedTaskRaidSignature: this.state.dismissedTaskRaidSignature,
    };
  }

  private nextPollRetryDelayMs(): number {
    const delay = Math.min(POLL_RETRY_BASE_MS * 2 ** this.pollFailureCount, POLL_RETRY_MAX_MS);
    this.pollFailureCount = Math.min(this.pollFailureCount + 1, 10);
    return delay;
  }

  private runPinWrite<T>(work: () => Promise<T>): Promise<T> {
    const next = this.pinWriteChain.then(() => work());
    this.pinWriteChain = next.then(
      () => undefined,
      () => undefined
    );
    return next;
  }

  private commitPinMutation(
    profileId: string,
    optimisticPatch: Partial<
      Pick<
        AppStoreState,
        | "pinnedTaskIds"
        | "pinnedHideoutTargets"
        | "pinnedCraftIds"
        | "pinnedCraftUnlockIds"
        | "pinnedItemTpls"
        | "pinnedAchievementIds"
        | "pinnedEndingId"
        | "raidPrepPinnedOnly"
      >
    >,
    work: () => Promise<PinnedTasksResponseDto>
  ): void {
    const mutationSeq = ++this.pinMutationSeq;
    const targetProfileSeq = this.profileSelectionSeq;
    const rollbackPatch: Partial<AppStoreState> = {};
    if ("pinnedTaskIds" in optimisticPatch) {
      rollbackPatch.pinnedTaskIds = new Set(this.state.pinnedTaskIds);
    }
    if ("pinnedHideoutTargets" in optimisticPatch) {
      rollbackPatch.pinnedHideoutTargets = new Set(this.state.pinnedHideoutTargets);
    }
    if ("pinnedCraftIds" in optimisticPatch) {
      rollbackPatch.pinnedCraftIds = new Set(this.state.pinnedCraftIds);
    }
    if ("pinnedCraftUnlockIds" in optimisticPatch) {
      rollbackPatch.pinnedCraftUnlockIds = new Set(this.state.pinnedCraftUnlockIds);
    }
    if ("pinnedItemTpls" in optimisticPatch) {
      rollbackPatch.pinnedItemTpls = new Set(this.state.pinnedItemTpls);
    }
    if ("pinnedAchievementIds" in optimisticPatch) {
      rollbackPatch.pinnedAchievementIds = new Set(this.state.pinnedAchievementIds);
    }
    if ("pinnedEndingId" in optimisticPatch) {
      rollbackPatch.pinnedEndingId = this.state.pinnedEndingId;
    }
    if ("raidPrepPinnedOnly" in optimisticPatch) {
      rollbackPatch.raidPrepPinnedOnly = this.state.raidPrepPinnedOnly;
    }

    this.setState(optimisticPatch);

    void this.runPinWrite(async () => {
      try {
        const res = await work();
        if (!res?.ok) {
          throw new Error("pin_save_failed");
        }
        if (this.profileSelectionSeq === targetProfileSeq && this.pinMutationSeq === mutationSeq) {
          const profileMatches = !res.profileId || res.profileId === profileId;
          if (profileMatches) {
            const reconciled: Partial<AppStoreState> = {};
            if ("pinnedTaskIds" in optimisticPatch && Array.isArray(res.pinnedTaskIds)) {
              reconciled.pinnedTaskIds = new Set(normalizePinList(res.pinnedTaskIds));
            }
            if (
              "pinnedHideoutTargets" in optimisticPatch &&
              Array.isArray(res.pinnedHideoutTargets)
            ) {
              reconciled.pinnedHideoutTargets = new Set(
                normalizeHideoutPinList(res.pinnedHideoutTargets)
              );
            }
            if ("pinnedCraftIds" in optimisticPatch && Array.isArray(res.pinnedCraftIds)) {
              reconciled.pinnedCraftIds = new Set(normalizePinList(res.pinnedCraftIds));
            }
            if (
              "pinnedCraftUnlockIds" in optimisticPatch &&
              Array.isArray(res.pinnedCraftUnlockIds)
            ) {
              reconciled.pinnedCraftUnlockIds = new Set(normalizePinList(res.pinnedCraftUnlockIds));
            }
            if ("pinnedItemTpls" in optimisticPatch && Array.isArray(res.pinnedItemTpls)) {
              reconciled.pinnedItemTpls = new Set(normalizePinList(res.pinnedItemTpls));
            }
            if (
              "pinnedAchievementIds" in optimisticPatch &&
              Array.isArray(res.pinnedAchievementIds)
            ) {
              reconciled.pinnedAchievementIds = new Set(normalizePinList(res.pinnedAchievementIds));
            }
            if ("pinnedEndingId" in optimisticPatch && res.pinnedEndingId !== undefined) {
              const trimmedEnding =
                typeof res.pinnedEndingId === "string" ? res.pinnedEndingId.trim() : "";
              reconciled.pinnedEndingId = trimmedEnding || null;
            }
            if (Object.keys(reconciled).length > 0) {
              this.setState(reconciled);
            }
          }
        }
      } catch {
        if (this.profileSelectionSeq !== targetProfileSeq) {
          return;
        }
        this.pinsNeedsRetry = true;
        if (this.pinMutationSeq === mutationSeq) {
          this.setState({
            ...rollbackPatch,
            syncHealth: "retrying",
          });
        } else {
          this.setState({ syncHealth: "retrying" });
        }
      }
    });
  }

  private runNoteWrite<T>(work: () => Promise<T>): Promise<T> {
    const next = this.noteWriteChain.then(() => work());
    this.noteWriteChain = next.then(
      () => undefined,
      () => undefined
    );
    return next;
  }

  private readonly lightScheme =
    typeof window !== "undefined"
      ? window.matchMedia?.("(prefers-color-scheme: light)")
      : undefined;

  private applyTheme = (): void => {
    if (typeof document === "undefined" || !document.documentElement?.dataset) return;
    const { theme } = this.state;
    document.documentElement.dataset.theme =
      theme === "system" ? (this.lightScheme?.matches ? "light" : "dark") : theme;
  };

  setTheme(theme: Theme): void {
    writePreference(THEME_STORAGE_KEY, theme);
    this.setState({ theme });
    this.applyTheme();
  }

  setShowInternalIds(enabled: boolean): void {
    writePreference(SHOW_INTERNAL_IDS_KEY, String(enabled));
    this.setState({ showInternalIds: enabled });
  }

  constructor() {
    this.state = createInitialAppStoreState();
    this.applyTheme();
    syncDocumentLang(getActiveLocale(this.state));
  }

  /** Test helper: apply a partial state patch through normal store notification. */
  applyTestState(patch: Partial<AppStoreState>): void {
    this.setState(patch);
  }

  /**
   * Test helper: tear down active timers/listeners and reset state to a clean
   * initial snapshot (optionally merged with `patch`) without side-effect jumps.
   */
  resetForTest(patch?: Partial<AppStoreState>): void {
    this.destroy();
    if (typeof window === "undefined") {
      this.bootstrapGeneration++;
      this.pollGeneration++;
      this.rebuildPollGeneration++;
      this.isPollingInFlight = false;
      this.pollFailureCount = 0;
      this.bootErrorRetryCount = 0;
      this.drawerOpenedInApp = false;
      this.pinsNeedsRetry = false;
      this.notesNeedsRetry = false;
    }
    this.pendingRaidExitSeq = null;
    this.refreshIndexPromise = null;
    this.refreshIndexProfileId = undefined;
    this.refreshIndexProfileSeq = undefined;
    this.refreshGeneration++;
    this.refreshAllSeq++;
    this.lastPollTimeMs = 0;
    this.pinMutationSeq++;
    this.pinWriteChain = Promise.resolve();
    this.noteMutationSeq++;
    this.noteWriteChain = Promise.resolve();
    this.profileSelectionSeq++;
    this.manualCompletedPins.clear();
    this.state = patch
      ? { ...createInitialAppStoreState(), ...patch }
      : createInitialAppStoreState();
    this.lastCommittedProfileSnapshot =
      this.state.activeProfile !== null ? this.captureProfileSnapshot() : null;
    this.applyTheme();
    syncDocumentLang(getActiveLocale(this.state));
    for (const listener of this.listeners) {
      listener();
    }
  }

  getState(): AppStoreState {
    return this.state;
  }

  subscribe(listener: () => void): () => void {
    this.listeners.add(listener);
    return () => {
      this.listeners.delete(listener);
    };
  }

  private setState(patch: Partial<AppStoreState>): void {
    const raidStarted = patch.inRaid === true && !this.state.inRaid;
    const raidTransited =
      patch.inRaid === true &&
      this.state.inRaid &&
      patch.inRaidLocation !== undefined &&
      patch.inRaidLocation !== this.state.inRaidLocation;
    const raidEnded = patch.inRaid === false && this.state.inRaid;
    const profileSwitched =
      patch.selectedProfileId !== undefined &&
      patch.selectedProfileId !== this.state.selectedProfileId;
    if (profileSwitched) {
      this.manualCompletedPins.clear();
    }
    const nextPatch: Partial<AppStoreState> = { ...patch };
    if (raidStarted || raidTransited) {
      nextPatch.inRaidCheckedKeys = new Set();
      if (raidStarted && this.state.autoInRaidHud && patch.inRaidHudOpen === undefined) {
        nextPatch.inRaidHudOpen = true;
      }
    } else if (raidEnded || profileSwitched) {
      if (patch.inRaidHudOpen === undefined) {
        nextPatch.inRaidHudOpen = false;
      }
      if (patch.inRaidCheckedKeys === undefined) {
        nextPatch.inRaidCheckedKeys = new Set();
      }
      if (patch.fikaRaid === undefined) {
        nextPatch.fikaRaid = null;
      }
    }
    this.state = { ...this.state, ...nextPatch };
    if (this.state.activeProfile !== null) {
      this.lastCommittedProfileSnapshot = this.captureProfileSnapshot();
    }
    if ("localeSettings" in patch || "meta" in patch || "uiLocaleOverride" in patch) {
      syncDocumentLang(getActiveLocale(this.state));
    }
    for (const listener of this.listeners) {
      listener();
    }
    if ((raidStarted || raidTransited) && this.state.autoFocusRaidMap) {
      const isInitialBoot = this.state.bootStage === "loading_live";
      if (!isInitialBoot || (this.state.route.view === "raid-prep" && !this.state.route.task)) {
        this.jumpToActiveRaid({ preserveInRaidHud: true, replace: isInitialBoot });
      }
    }
  }

  start(): void {
    if (this.started || typeof window === "undefined") {
      return;
    }
    this.started = true;
    this.applyTheme();
    this.lightScheme?.addEventListener?.("change", this.applyTheme);
    syncDocumentLang(getActiveLocale(this.state));

    const currentRoute = parseRouteFromLocation();
    if (!routesEqual(currentRoute, this.state.route)) {
      this.setState({ route: currentRoute });
    }

    window.addEventListener("popstate", this.handlePopState);
    document.addEventListener("visibilitychange", this.handleVisibilityChange);
    window.addEventListener("focus", this.handleWindowFocus);

    void this.bootstrap();
  }

  destroy(): void {
    if (typeof window === "undefined") {
      return;
    }
    this.bootstrapGeneration++;
    this.pollGeneration++;
    this.isPollingInFlight = false;
    this.clearPollTimer();
    this.clearRebuildTimer();
    this.pollFailureCount = 0;
    this.bootErrorRetryCount = 0;
    this.lastCommittedProfileSnapshot = null;
    this.drawerOpenedInApp = false;
    this.pinsNeedsRetry = false;
    this.notesNeedsRetry = false;
    if (!this.started) {
      return;
    }
    this.started = false;
    this.lightScheme?.removeEventListener?.("change", this.applyTheme);
    window.removeEventListener("popstate", this.handlePopState);
    document.removeEventListener("visibilitychange", this.handleVisibilityChange);
    window.removeEventListener("focus", this.handleWindowFocus);
  }

  private handlePopState = (): void => {
    const nextRoute = parseRouteFromLocation();
    if (nextRoute.task === null) {
      this.drawerOpenedInApp = false;
    }
    const routeTargetChanged =
      nextRoute.view !== this.state.route.view ||
      nextRoute.tab !== this.state.route.tab ||
      nextRoute.mode !== this.state.route.mode ||
      nextRoute.storyTab !== this.state.route.storyTab ||
      nextRoute.chapter !== this.state.route.chapter ||
      nextRoute.trader !== this.state.route.trader ||
      nextRoute.map !== this.state.route.map ||
      nextRoute.focus !== this.state.route.focus;
    this.setState(
      routeTargetChanged && this.state.inRaidHudOpen
        ? { route: nextRoute, inRaidHudOpen: false }
        : { route: nextRoute }
    );
  };

  private handleVisibilityChange = (): void => {
    if (document.visibilityState === "hidden") {
      this.clearPollTimer();
      if (this.state.bootStage === "ready") {
        this.setState({ syncHealth: "paused" });
      }
    } else {
      if (this.state.bootStage === "ready") {
        this.pollFailureCount = 0;
        void this.pollTick(true);
      } else if (this.state.bootStage === "warming" || this.state.bootStage === "error") {
        this.bootErrorRetryCount = 0;
        void this.bootstrap();
      }
    }
  };

  private handleWindowFocus = (): void => {
    if (document.visibilityState !== "visible") return;
    if (this.state.bootStage === "ready" && Date.now() - this.lastPollTimeMs >= 1000) {
      void this.pollTick(true);
    }
  };

  private clearPollTimer(): void {
    if (this.pollTimer !== null) {
      window.clearTimeout(this.pollTimer);
      this.pollTimer = null;
    }
  }

  private clearRebuildTimer(): void {
    this.rebuildPollGeneration++;
    if (this.rebuildTimer !== null) {
      window.clearTimeout(this.rebuildTimer);
      this.rebuildTimer = null;
    }
  }

  private scheduleNextPoll(delayMs = POLL_INTERVAL_MS): void {
    this.clearPollTimer();
    if (!this.started || document.visibilityState === "hidden") {
      return;
    }
    this.pollTimer = window.setTimeout(
      () => {
        this.pollTimer = null;
        void this.pollTick(false);
      },
      this.state.inRaid && delayMs === POLL_INTERVAL_MS ? IN_RAID_POLL_INTERVAL_MS : delayMs
    );
  }

  private ensureDefaultRouteSelections(taskIndex: BuiltTaskIndex): void {
    const route = this.state.route;
    let changed = false;
    let nextTrader = route.trader;
    let nextMap = route.map;
    let nextTask = route.task;

    if (nextTrader && !taskIndex.traderById.has(nextTrader)) {
      nextTrader = null;
      changed = true;
    }
    const shouldSeedTrader =
      (route.view === "tasks" && route.mode === "trader") || route.view === "tree";
    if (
      !nextTrader &&
      shouldSeedTrader &&
      taskIndex.traders.length > 0 &&
      this.state.traderStatusById.size > 0
    ) {
      nextTrader = pickDefaultTraderId(
        taskIndex,
        this.state.statusMaps,
        this.state.traderStatusById
      );
      changed = true;
    }

    if (nextMap && !taskIndex.mapById.has(nextMap)) {
      const normalizedMap = normalizeMapBucketId(nextMap);
      if (normalizedMap && taskIndex.mapById.has(normalizedMap)) {
        nextMap = normalizedMap;
        changed = true;
      } else {
        nextMap = null;
        changed = true;
      }
    }

    if (nextTask && !taskIndex.taskById.has(nextTask)) {
      nextTask = null;
      changed = true;
    }

    if (changed) {
      const nextRoute: RouteState = {
        ...route,
        trader: nextTrader,
        map: nextMap,
        task: nextTask,
      };
      pushRoute(nextRoute, { replace: true });
      this.setState({ route: nextRoute });
    }
  }

  async bootstrap(): Promise<void> {
    const bootGen = ++this.bootstrapGeneration;
    const requireStarted = this.started;
    const isStaleBootstrap = () =>
      this.bootstrapGeneration !== bootGen || (requireStarted && !this.started);

    this.clearPollTimer();
    this.setState({
      bootStage: "connecting",
      bootMessage: "Connecting to SPT server & loading metadata…",
      bootError: null,
      warmingState: null,
    });

    try {
      const routeProfile = this.state.route.profile?.trim() || "";
      const storedProfile = readPreference(SELECTED_PROFILE_KEY)?.trim() || "";
      const initialProfileHint =
        routeProfile || this.state.selectedProfileId || storedProfile || undefined;
      const [initialMeta, profilesRes] = await Promise.all([
        fetchMeta(initialProfileHint),
        fetchProfiles(),
      ]);
      if (isStaleBootstrap()) return;

      const availableProfiles = profilesRes.profiles ?? [];
      const canonicalByLower = new Map(
        availableProfiles.map((p) => [p.profileId.trim().toLowerCase(), p.profileId])
      );
      const matchedRouteProfile = routeProfile
        ? (canonicalByLower.get(routeProfile.toLowerCase()) ?? "")
        : "";
      const matchedStoredProfile = storedProfile
        ? (canonicalByLower.get(storedProfile.toLowerCase()) ?? "")
        : "";
      const selectedProfileId =
        matchedRouteProfile ||
        matchedStoredProfile ||
        profilesRes.selectedProfileId ||
        availableProfiles[0]?.profileId ||
        "";

      if (selectedProfileId) {
        writePreference(SELECTED_PROFILE_KEY, selectedProfileId);
      }

      const needsRefetchMeta =
        Boolean(selectedProfileId) &&
        selectedProfileId !== initialProfileHint &&
        (!profilesRes.selectedProfileId || selectedProfileId !== profilesRes.selectedProfileId);

      const meta = needsRefetchMeta ? await fetchMeta(selectedProfileId) : initialMeta;
      if (isStaleBootstrap()) return;

      if (meta.isRemoteClient !== true && this.state.uiLocaleOverride !== null) {
        try {
          window.localStorage.removeItem(UI_LOCALE_OVERRIDE_KEY);
        } catch {
          // Ignore storage errors
        }
      }

      const prunedSquadIds =
        availableProfiles.length > 0
          ? this.state.squadProfileIds.filter((id) => {
              const lower = id.trim().toLowerCase();
              return (
                lower !== selectedProfileId.trim().toLowerCase() && canonicalByLower.has(lower)
              );
            })
          : this.state.squadProfileIds;
      if (prunedSquadIds.length !== this.state.squadProfileIds.length) {
        writeStoredSquadProfileIds(prunedSquadIds);
      }

      if (meta.indexState?.state === "Building" && !meta.indexVersion) {
        this.setState({
          bootStage: "warming",
          bootMessage: "SPT task index is building…",
          warmingState: meta.indexState,
          meta,
        });
        this.scheduleWarmRetry();
        return;
      }

      this.setState({
        meta,
        ...(meta.isRemoteClient !== true ? { uiLocaleOverride: null } : {}),
        squadProfileIds: prunedSquadIds,
        profiles: profilesRes.profiles ?? [],
        selectedProfileId,
        discoveredProfileBannerNickname: null,
        settingsVersion: "",
        pinnedTaskIds: new Set(),
        pinnedHideoutTargets: new Set(),
        pinnedCraftIds: new Set(),
        pinnedItemTpls: new Set(),
        pinnedAchievementIds: new Set(),
        pinnedEndingId: null,
        taskNotes: {},
        recapEvents: readStoredRecapFeed(selectedProfileId),
        unreadRecapCount: 0,
        dismissedTaskRaidSignature: null,
        rebuildState: meta.indexState ?? null,
        bootStage: "loading_index",
        bootMessage: `Loading task catalog (${meta.indexVersion || "current"})…`,
      });

      const { tree, taskIndex } = await this.loadTreeAndBuildIndex(meta, selectedProfileId);
      if (isStaleBootstrap()) return;

      this.setState({
        tree,
        taskIndex,
        bootStage: "loading_live",
        bootMessage: "Syncing live profile status, stash, hideout, and skills…",
      });

      this.ensureDefaultRouteSelections(taskIndex);

      const liveResult = await this.fetchAllLiveData(selectedProfileId, true);
      if (isStaleBootstrap()) return;

      this.bootErrorRetryCount = 0;
      this.pollFailureCount = 0;
      this.setState({
        bootStage: "ready",
        bootMessage: "Ready",
        bootError: null,
        syncHealth:
          document.visibilityState === "hidden"
            ? "paused"
            : liveResult.settingsFetchFailed
              ? "retrying"
              : "live",
        lastSyncedAt: new Date().toISOString(),
      });

      if (meta.indexState?.state === "Building") {
        this.startRebuildPolling();
      }
      if (
        getEffectiveSquadIds(selectedProfileId, this.state.squadProfileIds, this.state.fikaRaid)
          .length > 0
      ) {
        void this.syncSquadNow();
      }
      this.scheduleNextPoll();
    } catch (err) {
      if (isStaleBootstrap()) return;

      if ((err instanceof ApiError && err.isWarmingUp) || isRequestTimeoutError(err)) {
        this.setState({
          bootStage: "warming",
          bootMessage: "SPT database is still warming up. Retrying automatically…",
          bootError: err instanceof Error ? err.message : null,
          warmingState: err instanceof ApiError ? (err.indexState ?? null) : null,
        });
        this.scheduleWarmRetry();
        return;
      }

      this.setState({
        bootStage: "error",
        bootMessage: "Failed to initialize Nyx Raid Companion",
        bootError: err instanceof Error ? err.message : "Unknown network error",
      });
      this.scheduleBootErrorRetry();
    }
  }

  private scheduleWarmRetry(): void {
    this.clearPollTimer();
    if (!this.started || document.visibilityState === "hidden") {
      return;
    }
    this.pollTimer = window.setTimeout(() => {
      this.pollTimer = null;
      void this.bootstrap();
    }, WARMING_RETRY_MS);
  }

  private scheduleBootErrorRetry(): void {
    this.clearPollTimer();
    if (!this.started || document.visibilityState === "hidden") {
      return;
    }
    const delayMs = Math.min(POLL_RETRY_BASE_MS * 2 ** this.bootErrorRetryCount, POLL_RETRY_MAX_MS);
    this.bootErrorRetryCount = Math.min(this.bootErrorRetryCount + 1, 10);
    this.pollTimer = window.setTimeout(() => {
      this.pollTimer = null;
      void this.bootstrap();
    }, delayMs);
  }

  private async loadTreeWithCache(
    indexVersion: string,
    profileId?: string
  ): Promise<TaskTreeIndexResponseDto> {
    const cached = readCachedIndex(indexVersion);
    if (cached) {
      return cached;
    }
    const fresh = await fetchIndexTree(profileId || undefined);
    writeCachedIndex(fresh.indexVersion || indexVersion, fresh);
    return fresh;
  }

  private async loadTreeAndBuildIndex(
    meta: RaidBoardMetaDto,
    profileId?: string
  ): Promise<{ tree: TaskTreeIndexResponseDto; taskIndex: BuiltTaskIndex }> {
    const hadCached = Boolean(readCachedIndex(meta.indexVersion));
    let tree = await this.loadTreeWithCache(meta.indexVersion, profileId);
    try {
      const taskIndex = buildTaskIndex(tree, meta);
      return { tree, taskIndex };
    } catch (err) {
      if (!hadCached) {
        throw err;
      }
      removeCachedIndex(meta.indexVersion);
      tree = await fetchIndexTree(profileId || undefined);
      writeCachedIndex(tree.indexVersion || meta.indexVersion, tree);
      const taskIndex = buildTaskIndex(tree, meta);
      return { tree, taskIndex };
    }
  }

  private async loadStoryIndexWithCache(
    expectedVersion?: string | null,
    profileId?: string
  ): Promise<StoryIndexResponseDto | null> {
    if (expectedVersion) {
      if (this.state.storyIndex?.storyIndexVersion === expectedVersion) {
        return this.state.storyIndex;
      }
      const cached = readCachedStoryIndex(expectedVersion);
      if (cached) {
        return cached;
      }
    }
    const fresh = await fetchStoryIndex(profileId || undefined);
    if (fresh?.storyIndexVersion) {
      writeCachedStoryIndex(fresh.storyIndexVersion, fresh);
    }
    return fresh;
  }

  private async fetchAllLiveData(
    profileId: string,
    includeSettings: boolean,
    expectedProfileSeq = this.profileSelectionSeq,
    expectedRefreshSeq = this.refreshAllSeq
  ): Promise<{ settingsFetchFailed: boolean }> {
    const pid = profileId || undefined;
    const pinSeqAtStart = this.pinMutationSeq;
    const noteSeqAtStart = this.noteMutationSeq;
    const [
      statusRes,
      itemsRes,
      hideoutRes,
      skillsRes,
      achievementsRes,
      storyIndexRes,
      storyStatusRes,
      visibilityRes,
      localeRes,
      pinsRes,
      notesRes,
      versionsRes,
    ] = await Promise.all([
      fetchStatus(pid),
      fetchItems(pid).catch(() => null),
      fetchHideout(pid).catch(() => null),
      fetchSkills(pid).catch(() => null),
      fetchAchievements(pid).catch(() => null),
      this.loadStoryIndexWithCache(this.state.storyIndexVersion || null, pid).catch(() => null),
      fetchStoryStatus(pid).catch(() => null),
      includeSettings ? fetchTaskVisibility().catch(() => null) : Promise.resolve(null),
      includeSettings ? fetchLocaleSettings().catch(() => null) : Promise.resolve(null),
      pid ? fetchPinnedTasks(pid).catch(() => null) : Promise.resolve(null),
      pid ? fetchTaskNotes(pid).catch(() => null) : Promise.resolve(null),
      fetchVersions(pid).catch(() => null),
    ]);

    if (
      this.profileSelectionSeq !== expectedProfileSeq ||
      this.refreshAllSeq !== expectedRefreshSeq
    ) {
      return { settingsFetchFailed: false };
    }

    const patch: Partial<AppStoreState> = {};

    if (statusRes && !("unchanged" in statusRes && statusRes.unchanged)) {
      const fullStatus = statusRes as Exclude<typeof statusRes, { unchanged: boolean }>;
      const traderStatusById = new CaseInsensitiveMap<TaskStatusTraderInfoDto>();
      for (const t of fullStatus.traders ?? []) {
        if (t.traderId) traderStatusById.set(t.traderId, t);
      }
      patch.statusVersion = fullStatus.statusVersion;
      patch.activeProfile = fullStatus.profile;
      patch.traderStatusById = traderStatusById;
      patch.statusMaps = buildLiveStatusMaps(fullStatus.tasks);
      patch.repeatableTasks = fullStatus.repeatableTasks ?? [];
    }

    if (itemsRes && !("unchanged" in itemsRes && itemsRes.unchanged)) {
      const fullItems = itemsRes as Exclude<typeof itemsRes, { unchanged: boolean }>;
      patch.itemsVersion = fullItems.itemsVersion;
      patch.inventoryStacks = fullItems.items ?? [];
      patch.scavItems = fullItems.scavItems ?? [];
      patch.categoryMatchedItemNames = fullItems.categoryMatchedItemNames ?? {};
      patch.stashWeaponDurabilities = fullItems.stashWeaponDurabilities ?? [];
      patch.categoryCounts = fullItems.categoryCounts ?? {};
      patch.loadout = fullItems.loadout ?? null;
      patch.ownedKeys = fullItems.ownedKeys ?? [];
      patch.cashBalances = fullItems.cashBalances ?? null;
      if (!patch.loadout || patch.loadout.taskRaidItems.length === 0) {
        patch.dismissedTaskRaidSignature = null;
      }
    }

    if (hideoutRes && !("unchanged" in hideoutRes && hideoutRes.unchanged)) {
      const fullHideout = hideoutRes as Exclude<typeof hideoutRes, { unchanged: boolean }>;
      patch.hideoutVersion = fullHideout.hideoutVersion;
      patch.hideoutProgress = fullHideout;
    }

    if (skillsRes && !("unchanged" in skillsRes && skillsRes.unchanged)) {
      const fullSkills = skillsRes as Exclude<typeof skillsRes, { unchanged: boolean }>;
      patch.skillsVersion = fullSkills.skillsVersion;
      patch.skillGroups = fullSkills.groups ?? [];
    }

    if (achievementsRes && !("unchanged" in achievementsRes && achievementsRes.unchanged)) {
      const fullAchievements = achievementsRes as Exclude<
        typeof achievementsRes,
        { unchanged: boolean }
      >;
      patch.achievementsVersion = fullAchievements.achievementsVersion;
      patch.achievementsProgress = fullAchievements;
    }

    if (storyIndexRes) {
      patch.storyIndex = storyIndexRes;
      patch.storyIndexVersion = storyIndexRes.storyIndexVersion;
    }

    if (storyStatusRes && !("unchanged" in storyStatusRes && storyStatusRes.unchanged)) {
      const fullStoryStatus = storyStatusRes as StoryStatusResponseDto;
      patch.storyStatus = fullStoryStatus;
      patch.storyStatusVersion = fullStoryStatus.storyStatusVersion;
    }

    if (visibilityRes) {
      patch.taskVisibility = visibilityRes;
    }

    if (localeRes) {
      patch.localeSettings = localeRes;
    }

    if (versionsRes) {
      const inRaid = versionsRes.inRaid ?? false;
      const inRaidLocation = inRaid ? (versionsRes.inRaidLocation ?? null) : null;
      const character = inRaid ? versionsRes.inRaidCharacter?.trim().toLowerCase() : null;
      const inRaidCharacter = character === "pmc" || character === "scav" ? character : null;
      const fikaRaid = inRaid ? (versionsRes.fikaRaid ?? null) : null;
      if (inRaid !== this.state.inRaid || inRaidLocation !== this.state.inRaidLocation) {
        patch.inRaid = inRaid;
        patch.inRaidLocation = inRaidLocation;
      }
      if (inRaidCharacter !== this.state.inRaidCharacter) {
        patch.inRaidCharacter = inRaidCharacter;
      }
      if (fikaRaid !== this.state.fikaRaid) {
        patch.fikaRaid = fikaRaid;
      }
    }

    const effectiveProfileId =
      patch.activeProfile?.profileId ||
      statusRes?.profile?.profileId ||
      profileId ||
      this.state.selectedProfileId;
    const sameProfile =
      !profileId || !this.state.selectedProfileId || this.state.selectedProfileId === profileId;
    const profileSwitched = Boolean(
      effectiveProfileId && effectiveProfileId !== this.state.selectedProfileId
    );
    if (profileSwitched && patch.activeProfile?.profileId) {
      patch.selectedProfileId = patch.activeProfile.profileId;
    }

    let settingsFetchFailed = false;
    if (effectiveProfileId && sameProfile) {
      if (this.pinMutationSeq === pinSeqAtStart) {
        if (this.applyHydratedPinsToPatch(effectiveProfileId, pinsRes, patch)) {
          this.pinsNeedsRetry = false;
        } else {
          this.pinsNeedsRetry = true;
          settingsFetchFailed = true;
        }
      }

      if (this.noteMutationSeq === noteSeqAtStart) {
        if (this.applyHydratedNotesToPatch(effectiveProfileId, notesRes, patch)) {
          this.notesNeedsRetry = false;
        } else {
          this.notesNeedsRetry = true;
          settingsFetchFailed = true;
        }
      }
    } else if (!effectiveProfileId) {
      this.pinsNeedsRetry = false;
      this.notesNeedsRetry = false;
    }

    const storedFeed = effectiveProfileId ? readStoredRecapFeed(effectiveProfileId) : [];
    const baseFeed = profileSwitched
      ? storedFeed
      : this.state.recapEvents.length > 0
        ? this.state.recapEvents
        : storedFeed;
    const baseUnreadCount = profileSwitched ? 0 : this.state.unreadRecapCount;
    if (profileSwitched) {
      patch.recapEvents = storedFeed;
      patch.unreadRecapCount = 0;
      patch.dismissedTaskRaidSignature = null;
    }

    const taskIndex = this.state.taskIndex;
    const mergedProfile = patch.activeProfile ?? this.state.activeProfile;
    const hasStatusReady = Boolean(
      (patch.statusVersion ?? this.state.statusVersion) && mergedProfile
    );
    const hasItemsReady = Boolean(itemsRes && !("unchanged" in itemsRes && itemsRes.unchanged));
    if (effectiveProfileId && taskIndex && mergedProfile && hasStatusReady && hasItemsReady) {
      this.applyRecapDiffToPatch({
        profile: { ...mergedProfile, profileId: effectiveProfileId },
        taskIndex,
        indexVersion: this.state.meta?.indexVersion ?? taskIndex.indexVersion,
        statusMaps: patch.statusMaps ?? this.state.statusMaps,
        repeatableTasks: patch.repeatableTasks ?? this.state.repeatableTasks,
        inventoryStacks: patch.inventoryStacks ?? this.state.inventoryStacks,
        loadout: patch.loadout !== undefined ? patch.loadout : this.state.loadout,
        hideoutProgress: patch.hideoutProgress ?? this.state.hideoutProgress,
        achievementsProgress: patch.achievementsProgress ?? this.state.achievementsProgress,
        baseFeed,
        baseUnreadCount,
        patch,
      });
    }

    if (settingsFetchFailed && document.visibilityState !== "hidden") {
      patch.syncHealth = "retrying";
    }

    this.setState(patch);
    this.pruneCompletedPinsIfEnabled(effectiveProfileId);
    return { settingsFetchFailed };
  }

  private pruneCompletedPinsIfEnabled(overrideProfileId?: string): void {
    if (!this.state.autoUnpinCompleted) return;
    const profileId =
      overrideProfileId ||
      this.state.selectedProfileId ||
      this.state.activeProfile?.profileId ||
      "";
    if (!profileId) return;

    const optimisticPatch: Partial<
      Pick<
        AppStoreState,
        | "pinnedTaskIds"
        | "pinnedHideoutTargets"
        | "pinnedCraftUnlockIds"
        | "pinnedAchievementIds"
        | "raidPrepPinnedOnly"
      >
    > = {};
    const apiPayload: {
      pinnedTaskIds?: string[];
      pinnedHideoutTargets?: string[];
      pinnedCraftUnlockIds?: string[];
      pinnedAchievementIds?: string[];
      profileId: string;
    } = { profileId };
    let changed = false;

    // 1. Prune completed tasks (story/side + repeatables).
    if (
      this.state.pinnedTaskIds.size > 0 &&
      (this.state.statusMaps.taskStatusById.size > 0 || this.state.repeatableTasks.length > 0)
    ) {
      const repStatusById = new Map<string, TaskStatus>();
      for (const rq of this.state.repeatableTasks) {
        repStatusById.set(rq.taskId.trim().toLowerCase(), rq.status);
      }
      const nextTasks: string[] = [];
      let taskRemoved = false;
      for (const tid of this.state.pinnedTaskIds) {
        const keyLower = tid.trim().toLowerCase();
        const isManual = this.manualCompletedPins.has(`task:${keyLower}`);
        const status = this.state.statusMaps.taskStatusById.get(tid) ?? repStatusById.get(keyLower);
        if (!isManual && status === TaskStatus.Success) {
          taskRemoved = true;
        } else {
          nextTasks.push(tid);
        }
      }
      if (taskRemoved) {
        const normalized = normalizePinList(nextTasks);
        optimisticPatch.pinnedTaskIds = new Set(normalized);
        apiPayload.pinnedTaskIds = normalized;
        if (normalized.length === 0 && this.state.raidPrepPinnedOnly) {
          optimisticPatch.raidPrepPinnedOnly = false;
        }
        changed = true;
      }
    }

    // 2. Prune built hideout targets.
    const areas = this.state.hideoutProgress?.areas;
    if (this.state.pinnedHideoutTargets.size > 0 && areas && areas.length > 0) {
      const areaLevelByType = new Map<number, number>();
      for (const area of areas) {
        areaLevelByType.set(area.type, area.currentLevel);
      }
      const nextHideout: string[] = [];
      let hideoutRemoved = false;
      for (const key of this.state.pinnedHideoutTargets) {
        const parsed = parseHideoutPinKey(key);
        const isManual = this.manualCompletedPins.has(`hideout:${key}`);
        const currentLvl = parsed ? areaLevelByType.get(parsed.areaType) : undefined;
        if (!isManual && parsed && currentLvl !== undefined && currentLvl >= parsed.level) {
          hideoutRemoved = true;
        } else {
          nextHideout.push(key);
        }
      }
      if (hideoutRemoved) {
        const normalized = normalizeHideoutPinList(nextHideout);
        optimisticPatch.pinnedHideoutTargets = new Set(normalized);
        apiPayload.pinnedHideoutTargets = normalized;
        changed = true;
      }
    }

    // 3. Prune unlocked craft-unlock pins (never touches standalone pinnedItemTpls or pinnedCraftIds).
    const craftRecipes = this.state.hideoutProgress?.craftRecipes;
    if (
      this.state.pinnedCraftUnlockIds.size > 0 &&
      craftRecipes &&
      craftRecipes.length > 0 &&
      areas &&
      areas.length > 0
    ) {
      const areaLevelByType = new Map<number, number>();
      for (const area of areas) {
        areaLevelByType.set(area.type, area.currentLevel);
      }
      const recipeByLower = new Map(craftRecipes.map((r) => [r.recipeId.trim().toLowerCase(), r]));
      const nextUnlocks: string[] = [];
      let unlockRemoved = false;
      for (const rid of this.state.pinnedCraftUnlockIds) {
        const keyLower = rid.trim().toLowerCase();
        const isManual = this.manualCompletedPins.has(`craftUnlock:${keyLower}`);
        const recipe = recipeByLower.get(keyLower);
        if (!isManual && recipe) {
          const readiness = evaluateCraftReadiness(
            recipe,
            areaLevelByType,
            this.state.taskIndex,
            this.state.statusMaps
          );
          if (
            readiness.stationReady &&
            readiness.missingTaskIds.length === 0 &&
            !readiness.isLocked
          ) {
            unlockRemoved = true;
            continue;
          }
        }
        nextUnlocks.push(rid);
      }
      if (unlockRemoved) {
        const normalized = normalizePinList(nextUnlocks);
        optimisticPatch.pinnedCraftUnlockIds = new Set(normalized);
        apiPayload.pinnedCraftUnlockIds = normalized;
        changed = true;
      }
    }

    // 4. Prune unlocked achievements.
    const achievements = this.state.achievementsProgress?.achievements;
    if (this.state.pinnedAchievementIds.size > 0 && achievements && achievements.length > 0) {
      const unlockedByLower = new Set<string>();
      for (const ach of achievements) {
        if (ach.isUnlocked) {
          unlockedByLower.add(ach.achievementId.trim().toLowerCase());
        }
      }
      const nextAch: string[] = [];
      let achRemoved = false;
      for (const aid of this.state.pinnedAchievementIds) {
        const keyLower = aid.trim().toLowerCase();
        const isManual = this.manualCompletedPins.has(`ach:${keyLower}`);
        if (!isManual && unlockedByLower.has(keyLower)) {
          achRemoved = true;
        } else {
          nextAch.push(aid);
        }
      }
      if (achRemoved) {
        const normalized = normalizePinList(nextAch);
        optimisticPatch.pinnedAchievementIds = new Set(normalized);
        apiPayload.pinnedAchievementIds = normalized;
        changed = true;
      }
    }

    if (!changed) return;
    this.commitPinMutation(profileId, optimisticPatch, () => updatePins(apiPayload));
  }

  private applyHydratedPinsToPatch(
    profileId: string,
    pinsRes: Partial<PinnedTasksResponseDto> | null,
    patch: Partial<AppStoreState>
  ): boolean {
    const profileMatches = !pinsRes?.profileId || pinsRes.profileId === profileId;
    if (pinsRes?.ok && profileMatches) {
      const nextPinnedTaskIds = new Set(normalizePinList(pinsRes.pinnedTaskIds));
      patch.pinnedTaskIds = nextPinnedTaskIds;
      patch.pinnedHideoutTargets = new Set(normalizeHideoutPinList(pinsRes.pinnedHideoutTargets));
      patch.pinnedCraftIds = new Set(normalizePinList(pinsRes.pinnedCraftIds ?? []));
      patch.pinnedCraftUnlockIds = new Set(normalizePinList(pinsRes.pinnedCraftUnlockIds ?? []));
      patch.pinnedItemTpls = new Set(normalizePinList(pinsRes.pinnedItemTpls ?? []));
      patch.pinnedAchievementIds = new Set(normalizePinList(pinsRes.pinnedAchievementIds ?? []));
      if (pinsRes.pinnedEndingId !== undefined) {
        const trimmedEnding =
          typeof pinsRes.pinnedEndingId === "string" ? pinsRes.pinnedEndingId.trim() : "";
        patch.pinnedEndingId = trimmedEnding || null;
      }
      if (nextPinnedTaskIds.size === 0 && this.state.raidPrepPinnedOnly) {
        patch.raidPrepPinnedOnly = false;
      }
      return true;
    }
    return false;
  }

  private applyHydratedNotesToPatch(
    profileId: string,
    notesRes: Partial<TaskNotesResponseDto> | null,
    patch: Partial<AppStoreState>
  ): boolean {
    const profileMatches = !notesRes?.profileId || notesRes.profileId === profileId;
    if (notesRes?.ok && profileMatches && isPlainRecord(notesRes.notes)) {
      patch.taskNotes = normalizeTaskNotesMap(notesRes.notes);
      return true;
    }
    return false;
  }

  private applyRecapDiffToPatch(params: {
    profile: TaskStatusProfileDto;
    taskIndex: BuiltTaskIndex;
    indexVersion: string;
    statusMaps: LiveStatusMaps;
    repeatableTasks: readonly RepeatableTaskDto[];
    inventoryStacks: readonly RequiredItemInventoryStackDto[];
    loadout: PmcLoadoutSnapshotDto | null;
    hideoutProgress: HideoutProgressResponseDto | null;
    achievementsProgress: AchievementProgressResponseDto | null;
    raidEnded?: boolean;
    baseFeed: readonly PostRaidRecapEvent[];
    baseUnreadCount: number;
    patch: Partial<AppStoreState>;
  }): void {
    const profileId = params.profile.profileId;
    if (!profileId) return;

    const nextBaseline = buildRecapBaseline({
      profileId,
      indexVersion: params.indexVersion || params.taskIndex.indexVersion,
      level: params.profile.level ?? 0,
      experience: params.profile.experience ?? 0,
      taskIndex: params.taskIndex,
      statusMaps: params.statusMaps,
      repeatableTasks: params.repeatableTasks,
      inventoryStacks: params.inventoryStacks,
      loadout: params.loadout,
      hideoutProgress: params.hideoutProgress,
      achievementsProgress: params.achievementsProgress,
    });

    const prevBaseline = readStoredRecapBaseline(profileId);
    if (!prevBaseline) {
      writeStoredRecapBaseline(profileId, nextBaseline);
      return;
    }

    const itemLabelsByTpl = buildItemLabelsByTpl(params.taskIndex, {
      repeatableTasks: params.repeatableTasks,
      loadout: params.loadout,
      hideoutProgress: params.hideoutProgress,
    });

    const newEvents = diffRecapBaselines(
      prevBaseline,
      nextBaseline,
      params.taskIndex,
      params.statusMaps,
      params.repeatableTasks,
      itemLabelsByTpl,
      params.hideoutProgress,
      params.achievementsProgress,
      getActiveLocale(this.state)
    );

    writeStoredRecapBaseline(profileId, nextBaseline);
    if (newEvents.length > 0) {
      for (const event of newEvents) {
        if (params.raidEnded) event.source = "raid";
        else if (event.kind.startsWith("hideout_") || event.kind === "craft_ready")
          event.source = "hideout";
        else if (event.kind === "task_raid_item") event.source = "stash";
        else if (event.kind.startsWith("task_") || event.kind.startsWith("objective_"))
          event.source = "task";
        else event.source = "stash";
      }
      const mergedFeed = [...newEvents, ...params.baseFeed].slice(0, MAX_RECAP_FEED_EVENTS);
      writeStoredRecapFeed(profileId, mergedFeed);
      params.patch.recapEvents = mergedFeed;
      params.patch.unreadRecapCount = Math.min(
        MAX_RECAP_FEED_EVENTS,
        params.baseUnreadCount + newEvents.length
      );
    }
  }

  private async refreshIndexOnly(
    profileId?: string,
    forceFresh = false,
    expectedProfileSeq = this.profileSelectionSeq
  ): Promise<void> {
    const targetPid = (profileId ?? this.state.selectedProfileId) || undefined;
    if (
      !forceFresh &&
      this.refreshIndexPromise !== null &&
      this.refreshIndexProfileId === targetPid &&
      this.refreshIndexProfileSeq === expectedProfileSeq
    ) {
      await this.refreshIndexPromise;
      return;
    }

    const gen = ++this.refreshGeneration;
    this.refreshIndexProfileId = targetPid;
    this.refreshIndexProfileSeq = expectedProfileSeq;

    const promise = (async () => {
      const meta = await fetchMeta(targetPid);
      if (this.refreshGeneration !== gen || this.profileSelectionSeq !== expectedProfileSeq) {
        return;
      }
      const { tree, taskIndex } = await this.loadTreeAndBuildIndex(meta, targetPid);
      if (this.refreshGeneration !== gen || this.profileSelectionSeq !== expectedProfileSeq) {
        return;
      }
      this.setState({
        meta,
        tree,
        taskIndex,
        rebuildState: meta.indexState ?? null,
      });
      this.ensureDefaultRouteSelections(taskIndex);
    })();

    this.refreshIndexPromise = promise;
    try {
      await promise;
    } finally {
      if (this.refreshIndexPromise === promise) {
        this.refreshIndexPromise = null;
        this.refreshIndexProfileId = undefined;
        this.refreshIndexProfileSeq = undefined;
      }
    }
  }

  async pollTick(immediate: boolean): Promise<void> {
    if (!this.started || document.visibilityState === "hidden") {
      return;
    }
    if (this.isPollingInFlight) {
      return;
    }

    this.isPollingInFlight = true;
    const pollGen = ++this.pollGeneration;
    this.lastPollTimeMs = Date.now();
    const pollProfileSeq = this.profileSelectionSeq;
    const pollRefreshSeq = this.refreshAllSeq;
    let scheduledNext = false;
    if (immediate) {
      this.setState({ syncHealth: "syncing" });
    }

    try {
      const pid = this.state.selectedProfileId || undefined;
      const effectiveSquadIds = getEffectiveSquadIds(
        this.state.selectedProfileId,
        this.state.squadProfileIds,
        this.state.fikaRaid
      );
      const versions = await fetchVersions(pid, {
        squadIds: effectiveSquadIds,
        squadIncludeAvailable: this.state.includeAvailableInPrep,
      });
      if (
        this.pollGeneration !== pollGen ||
        this.profileSelectionSeq !== pollProfileSeq ||
        this.refreshAllSeq !== pollRefreshSeq
      ) {
        return;
      }

      const patch: Partial<AppStoreState> = {};

      // 1. Check if indexVersion changed or if rebuildState finished with identical indexVersion
      const currentIdxVer = this.state.meta?.indexVersion ?? "";
      let forceCatalogResync = Boolean(
        versions.indexVersion && versions.indexVersion !== currentIdxVer
      );

      if (forceCatalogResync) {
        await this.refreshIndexOnly(versions.profileId || pid, false, pollProfileSeq);
        const [visRes, locRes] = await Promise.all([
          fetchTaskVisibility().catch(() => null),
          fetchLocaleSettings().catch(() => null),
        ]);
        if (this.profileSelectionSeq !== pollProfileSeq || this.refreshAllSeq !== pollRefreshSeq) {
          return;
        }
        const catalogPatch: Partial<AppStoreState> = {
          statusVersion: "",
          itemsVersion: "",
          hideoutVersion: "",
          skillsVersion: "",
          achievementsVersion: "",
        };
        if (visRes) catalogPatch.taskVisibility = visRes;
        if (locRes) catalogPatch.localeSettings = locRes;
        this.setState(catalogPatch);
      } else if (this.state.rebuildState?.state === "Building") {
        const rebuildRes = await fetchRebuildStatus().catch(() => null);
        if (this.profileSelectionSeq !== pollProfileSeq || this.refreshAllSeq !== pollRefreshSeq) {
          return;
        }
        if (rebuildRes?.state && rebuildRes.state.state !== "Building") {
          patch.rebuildState = rebuildRes.state;
          if (rebuildRes.state.state === "Ready") {
            forceCatalogResync = true;
            await this.refreshIndexOnly(versions.profileId || pid, true, pollProfileSeq);
            if (
              this.profileSelectionSeq !== pollProfileSeq ||
              this.refreshAllSeq !== pollRefreshSeq
            ) {
              return;
            }
            this.setState({
              statusVersion: "",
              itemsVersion: "",
              hideoutVersion: "",
              skillsVersion: "",
              achievementsVersion: "",
            });
          }
        }
      }

      const fetches: Promise<void>[] = [];
      let domainFetchFailed = false;

      // 2. Fetch status on version, catalog, or profile changes and raid exit
      const currentActivePid = this.state.activeProfile?.profileId ?? "";
      const profileChanged = Boolean(versions.profileId && versions.profileId !== currentActivePid);
      if (profileChanged) {
        Object.assign(patch, createEmptyProfileStatePatch());
        if (versions.profileId) {
          patch.selectedProfileId = versions.profileId;
          writePreference(SELECTED_PROFILE_KEY, versions.profileId);
          patch.recapEvents = readStoredRecapFeed(versions.profileId);
          patch.unreadRecapCount = 0;
        }
      }
      const inRaid = versions.inRaid ?? false;
      const inRaidLocation = inRaid ? (versions.inRaidLocation ?? null) : null;
      const character = inRaid ? versions.inRaidCharacter?.trim().toLowerCase() : null;
      const inRaidCharacter = character === "pmc" || character === "scav" ? character : null;
      if (profileChanged || inRaidCharacter !== this.state.inRaidCharacter) {
        patch.inRaidCharacter = inRaidCharacter;
      }
      const fikaRaid = inRaid ? (versions.fikaRaid ?? null) : null;
      if (
        profileChanged ||
        ((fikaRaid !== null || this.state.fikaRaid !== null) &&
          JSON.stringify(fikaRaid) !== JSON.stringify(this.state.fikaRaid))
      ) {
        patch.fikaRaid = fikaRaid;
      }
      const raidEnded =
        !profileChanged &&
        !inRaid &&
        (this.state.inRaid || this.pendingRaidExitSeq === pollProfileSeq);
      if (
        profileChanged ||
        inRaid !== this.state.inRaid ||
        inRaidLocation !== this.state.inRaidLocation
      ) {
        patch.inRaid = inRaid;
        patch.inRaidLocation = inRaidLocation;
      }
      const forceProgressSync = forceCatalogResync || raidEnded;
      const profileMissingFromList = Boolean(
        versions.profileId && !this.state.profiles.some((p) => p.profileId === versions.profileId)
      );
      const effectivePid =
        ((profileChanged || profileMissingFromList) && versions.profileId
          ? versions.profileId
          : pid) || undefined;

      const pinSeqAtStart = this.pinMutationSeq;
      const noteSeqAtStart = this.noteMutationSeq;
      const settingsVersionChanged = Boolean(
        versions.settingsVersion && versions.settingsVersion !== this.state.settingsVersion
      );
      const shouldFetchPins = Boolean(
        effectivePid && (profileChanged || settingsVersionChanged || this.pinsNeedsRetry)
      );
      const shouldFetchNotes = Boolean(
        effectivePid && (profileChanged || settingsVersionChanged || this.notesNeedsRetry)
      );
      const shouldFetchVisibility = settingsVersionChanged;

      let fetchedPinsRes: Awaited<ReturnType<typeof fetchPinnedTasks>> | null = null;
      let fetchedNotesRes: Awaited<ReturnType<typeof fetchTaskNotes>> | null = null;
      let fetchedVisRes: TaskVisibilitySettingsDto | null = null;
      let pinsFetchFailed = false;
      let notesFetchFailed = false;
      let visibilityFetchFailed = false;
      let refreshedProfilesList: RaidBoardProfileSummaryDto[] | null = null;

      if (profileChanged || profileMissingFromList) {
        fetches.push(
          fetchProfiles()
            .then((res) => {
              if (Array.isArray(res?.profiles)) {
                refreshedProfilesList = res.profiles;
              }
            })
            .catch(() => {})
        );
      }
      if (shouldFetchPins && effectivePid) {
        fetches.push(
          fetchPinnedTasks(effectivePid)
            .then((res) => {
              fetchedPinsRes = res;
            })
            .catch(() => {
              pinsFetchFailed = true;
              domainFetchFailed = true;
            })
        );
      }
      if (shouldFetchNotes && effectivePid) {
        fetches.push(
          fetchTaskNotes(effectivePid)
            .then((res) => {
              fetchedNotesRes = res;
            })
            .catch(() => {
              notesFetchFailed = true;
              domainFetchFailed = true;
            })
        );
      }
      if (shouldFetchVisibility) {
        fetches.push(
          fetchTaskVisibility()
            .then((res) => {
              fetchedVisRes = res;
            })
            .catch(() => {
              visibilityFetchFailed = true;
              domainFetchFailed = true;
            })
        );
      }

      if (
        versions.statusVersion !== this.state.statusVersion ||
        profileChanged ||
        forceProgressSync
      ) {
        fetches.push(
          fetchStatus(
            effectivePid,
            profileChanged || forceProgressSync ? undefined : this.state.statusVersion
          )
            .then((res) => {
              if ("unchanged" in res && res.unchanged) return;
              const full = res as Exclude<typeof res, { unchanged: boolean }>;
              const traderStatusById = new CaseInsensitiveMap<TaskStatusTraderInfoDto>();
              for (const t of full.traders ?? []) {
                if (t.traderId) traderStatusById.set(t.traderId, t);
              }
              patch.statusVersion = full.statusVersion;
              patch.activeProfile = full.profile;
              patch.traderStatusById = traderStatusById;
              patch.statusMaps = buildLiveStatusMaps(full.tasks);
              patch.repeatableTasks = full.repeatableTasks ?? [];
              if (profileChanged && full.profile?.profileId) {
                patch.selectedProfileId = full.profile.profileId;
                writePreference(SELECTED_PROFILE_KEY, full.profile.profileId);
                patch.recapEvents = readStoredRecapFeed(full.profile.profileId);
                patch.unreadRecapCount = 0;
                patch.dismissedTaskRaidSignature = null;
              }
            })
            .catch(() => {
              domainFetchFailed = true;
            })
        );
      }

      // 3. Fetch items on version, catalog, or profile changes and raid exit
      if (
        (versions.itemsVersion &&
          (versions.itemsVersion !== this.state.itemsVersion || profileChanged)) ||
        forceProgressSync
      ) {
        fetches.push(
          fetchItems(
            effectivePid,
            profileChanged || forceProgressSync ? undefined : this.state.itemsVersion
          )
            .then((res) => {
              if ("unchanged" in res && res.unchanged) return;
              const full = res as Exclude<typeof res, { unchanged: boolean }>;
              patch.itemsVersion = full.itemsVersion;
              patch.inventoryStacks = full.items ?? [];
              patch.scavItems = full.scavItems ?? [];
              patch.categoryMatchedItemNames = full.categoryMatchedItemNames ?? {};
              patch.stashWeaponDurabilities = full.stashWeaponDurabilities ?? [];
              patch.categoryCounts = full.categoryCounts ?? {};
              patch.loadout = full.loadout ?? null;
              patch.ownedKeys = full.ownedKeys ?? [];
              patch.cashBalances = full.cashBalances ?? null;
              if (!patch.loadout || patch.loadout.taskRaidItems.length === 0) {
                patch.dismissedTaskRaidSignature = null;
              }
            })
            .catch(() => {
              domainFetchFailed = true;
            })
        );
      }

      // 4. Fetch hideout on version, catalog, or profile changes and raid exit
      if (
        (versions.hideoutVersion &&
          (versions.hideoutVersion !== this.state.hideoutVersion || profileChanged)) ||
        forceProgressSync
      ) {
        fetches.push(
          fetchHideout(
            effectivePid,
            profileChanged || forceProgressSync ? undefined : this.state.hideoutVersion
          )
            .then((res) => {
              if ("unchanged" in res && res.unchanged) return;
              const full = res as Exclude<typeof res, { unchanged: boolean }>;
              patch.hideoutVersion = full.hideoutVersion;
              patch.hideoutProgress = full;
            })
            .catch(() => {
              domainFetchFailed = true;
            })
        );
      }

      // 5. Fetch skills on version, catalog, or profile changes and raid exit
      if (
        (versions.skillsVersion &&
          (versions.skillsVersion !== this.state.skillsVersion || profileChanged)) ||
        forceProgressSync
      ) {
        fetches.push(
          fetchSkills(
            effectivePid,
            profileChanged || forceProgressSync ? undefined : this.state.skillsVersion
          )
            .then((res) => {
              if ("unchanged" in res && res.unchanged) return;
              const full = res as Exclude<typeof res, { unchanged: boolean }>;
              patch.skillsVersion = full.skillsVersion;
              patch.skillGroups = full.groups ?? [];
            })
            .catch(() => {
              domainFetchFailed = true;
            })
        );
      }

      // 6. Fetch achievements on version, catalog, or profile changes and raid exit
      if (
        forceProgressSync ||
        (versions.achievementsVersion &&
          (versions.achievementsVersion !== this.state.achievementsVersion || profileChanged))
      ) {
        fetches.push(
          fetchAchievements(
            effectivePid,
            profileChanged || forceProgressSync ? undefined : this.state.achievementsVersion
          )
            .then((res) => {
              if ("unchanged" in res && res.unchanged) return;
              const full = res as Exclude<typeof res, { unchanged: boolean }>;
              patch.achievementsVersion = full.achievementsVersion;
              patch.achievementsProgress = full;
            })
            .catch(() => {
              domainFetchFailed = true;
            })
        );
      }

      // 7. Fetch Storyline index & live status when their versions change
      if (
        versions.storyIndexVersion &&
        (versions.storyIndexVersion !== this.state.storyIndexVersion || forceCatalogResync)
      ) {
        const targetStoryIdxVersion = versions.storyIndexVersion;
        const shouldRefreshMetaForStory =
          !forceCatalogResync && versions.storyIndexVersion !== this.state.storyIndexVersion;
        fetches.push(
          this.loadStoryIndexWithCache(
            forceCatalogResync ? null : targetStoryIdxVersion,
            effectivePid
          )
            .then((res) => {
              if (!res) return;
              patch.storyIndex = res;
              patch.storyIndexVersion = res.storyIndexVersion || targetStoryIdxVersion;
            })
            .catch(() => {
              domainFetchFailed = true;
            })
        );
        if (shouldRefreshMetaForStory) {
          fetches.push(
            fetchMeta(effectivePid)
              .then((meta) => {
                patch.meta = meta;
              })
              .catch(() => {
                domainFetchFailed = true;
              })
          );
        }
      }

      if (
        versions.storyStatusVersion &&
        (versions.storyStatusVersion !== this.state.storyStatusVersion ||
          profileChanged ||
          forceProgressSync)
      ) {
        fetches.push(
          fetchStoryStatus(
            effectivePid,
            profileChanged || forceProgressSync ? undefined : this.state.storyStatusVersion
          )
            .then((res) => {
              if (!res || ("unchanged" in res && res.unchanged)) return;
              const full = res as StoryStatusResponseDto;
              patch.storyStatus = full;
              patch.storyStatusVersion = full.storyStatusVersion;
            })
            .catch(() => {
              domainFetchFailed = true;
            })
        );
      }

      // 8. Fetch compact squad progress snapshot ONLY when squadmates are active & squadVersion changed
      const mergedSquadIds = getEffectiveSquadIds(
        effectivePid || this.state.selectedProfileId,
        this.state.squadProfileIds,
        fikaRaid
      );
      if (mergedSquadIds.length === 0) {
        if (this.state.squadProgress !== null || this.state.squadVersion !== "") {
          patch.squadProgress = null;
          patch.squadVersion = "";
        }
      } else if (
        (versions.squadVersion && versions.squadVersion !== this.state.squadVersion) ||
        this.state.squadProgress === null ||
        forceProgressSync
      ) {
        fetches.push(
          fetchSquadProgress(mergedSquadIds, {
            excludeProfileId: effectivePid,
            includeAvailable: this.state.includeAvailableInPrep,
          })
            .then((res) => {
              patch.squadProgress = res;
              patch.squadVersion = res.squadVersion || versions.squadVersion || "";
            })
            .catch(() => {
              // Squad sync is non-blocking; retry next poll without breaking solo data.
            })
        );
      }

      if (fetches.length > 0) {
        await Promise.all(fetches);
      }

      if (
        this.pollGeneration !== pollGen ||
        this.profileSelectionSeq !== pollProfileSeq ||
        this.refreshAllSeq !== pollRefreshSeq
      ) {
        return;
      }

      if (profileChanged && (this.state.route.chapter !== null || this.state.route.profile)) {
        const nextRoute: RouteState = {
          ...this.state.route,
          chapter: null,
          ...(this.state.route.profile && patch.selectedProfileId
            ? { profile: patch.selectedProfileId }
            : {}),
        };
        pushRoute(nextRoute, { replace: true });
        patch.route = nextRoute;
      }

      const liveProfile = "activeProfile" in patch ? patch.activeProfile : this.state.activeProfile;
      const baseProfiles = refreshedProfilesList ?? this.state.profiles;
      if (refreshedProfilesList !== null) {
        patch.profiles = refreshedProfilesList;
      }
      if (liveProfile?.profileId) {
        const existingIdx = baseProfiles.findIndex((p) => p.profileId === liveProfile.profileId);
        if (existingIdx === -1) {
          patch.profiles = [
            ...baseProfiles,
            {
              profileId: liveProfile.profileId,
              nickname: liveProfile.nickname,
              side: liveProfile.side,
              level: liveProfile.level,
            },
          ];
        } else {
          const existing = baseProfiles[existingIdx];
          if (
            existing.nickname !== liveProfile.nickname ||
            existing.side !== liveProfile.side ||
            existing.level !== liveProfile.level
          ) {
            const nextProfiles = [...baseProfiles];
            nextProfiles[existingIdx] = {
              ...existing,
              nickname: liveProfile.nickname,
              side: liveProfile.side,
              level: liveProfile.level,
            };
            patch.profiles = nextProfiles;
          }
        }
      }

      const nextProfiles = patch.profiles ?? this.state.profiles;
      if (nextProfiles.length > 0 && this.state.squadProfileIds.length > 0) {
        const validSet = new Set(nextProfiles.map((p) => p.profileId.trim().toLowerCase()));
        const activeSelfLower = (patch.selectedProfileId || this.state.selectedProfileId)
          .trim()
          .toLowerCase();
        const cleanedSquad = this.state.squadProfileIds.filter((id) => {
          const lower = id.trim().toLowerCase();
          return lower !== activeSelfLower && validSet.has(lower);
        });
        if (cleanedSquad.length !== this.state.squadProfileIds.length) {
          writeStoredSquadProfileIds(cleanedSquad);
          patch.squadProfileIds = cleanedSquad;
        }
      }
      if (this.state.profiles.length === 0 && nextProfiles.length > 0) {
        const discovered =
          (liveProfile?.profileId
            ? nextProfiles.find((p) => p.profileId === liveProfile.profileId)
            : undefined) ?? nextProfiles[0];
        patch.discoveredProfileBannerNickname =
          liveProfile?.nickname || discovered?.nickname || discovered?.profileId || null;
      }

      const targetSettingsPid = patch.selectedProfileId || effectivePid || "";
      if (shouldFetchPins && targetSettingsPid) {
        if (this.pinMutationSeq === pinSeqAtStart) {
          if (this.applyHydratedPinsToPatch(targetSettingsPid, fetchedPinsRes, patch)) {
            this.pinsNeedsRetry = false;
          } else {
            this.pinsNeedsRetry = true;
            pinsFetchFailed = true;
            domainFetchFailed = true;
          }
        }
      }

      if (shouldFetchNotes && targetSettingsPid) {
        if (this.noteMutationSeq === noteSeqAtStart) {
          if (this.applyHydratedNotesToPatch(targetSettingsPid, fetchedNotesRes, patch)) {
            this.notesNeedsRetry = false;
          } else {
            this.notesNeedsRetry = true;
            notesFetchFailed = true;
            domainFetchFailed = true;
          }
        }
      }

      if (shouldFetchVisibility && fetchedVisRes) {
        patch.taskVisibility = fetchedVisRes;
      }

      if (
        versions.settingsVersion &&
        versions.settingsVersion !== this.state.settingsVersion &&
        !pinsFetchFailed &&
        !notesFetchFailed &&
        !visibilityFetchFailed &&
        (!shouldFetchPins || this.pinMutationSeq === pinSeqAtStart) &&
        (!shouldFetchNotes || this.noteMutationSeq === noteSeqAtStart)
      ) {
        patch.settingsVersion = versions.settingsVersion;
      }

      if (!domainFetchFailed) {
        const taskIndex = this.state.taskIndex;
        const statusUpdated = Boolean(patch.statusVersion);
        const itemsUpdated = Boolean(patch.itemsVersion);
        const hideoutUpdated = Boolean(patch.hideoutVersion);
        const achievementsUpdated = Boolean(patch.achievementsVersion);
        const mergedProfile =
          "activeProfile" in patch ? patch.activeProfile : this.state.activeProfile;
        const mergedStatusVersion = patch.statusVersion ?? this.state.statusVersion;
        const mergedItemsVersion = patch.itemsVersion ?? this.state.itemsVersion;

        if (
          !profileChanged &&
          (statusUpdated || itemsUpdated || hideoutUpdated || achievementsUpdated) &&
          taskIndex &&
          mergedProfile?.profileId &&
          mergedStatusVersion &&
          mergedItemsVersion
        ) {
          this.applyRecapDiffToPatch({
            profile: mergedProfile,
            taskIndex,
            indexVersion: this.state.meta?.indexVersion ?? taskIndex.indexVersion,
            statusMaps: patch.statusMaps ?? this.state.statusMaps,
            repeatableTasks: patch.repeatableTasks ?? this.state.repeatableTasks,
            inventoryStacks: patch.inventoryStacks ?? this.state.inventoryStacks,
            loadout: patch.loadout !== undefined ? patch.loadout : this.state.loadout,
            hideoutProgress: patch.hideoutProgress ?? this.state.hideoutProgress,
            achievementsProgress:
              patch.achievementsProgress !== undefined
                ? patch.achievementsProgress
                : this.state.achievementsProgress,
            raidEnded,
            baseFeed: this.state.recapEvents,
            baseUnreadCount: this.state.unreadRecapCount,
            patch,
          });
        } else if (
          profileChanged &&
          statusUpdated &&
          itemsUpdated &&
          taskIndex &&
          mergedProfile?.profileId
        ) {
          this.applyRecapDiffToPatch({
            profile: mergedProfile,
            taskIndex,
            indexVersion: this.state.meta?.indexVersion ?? taskIndex.indexVersion,
            statusMaps: patch.statusMaps ?? this.state.statusMaps,
            repeatableTasks: patch.repeatableTasks ?? this.state.repeatableTasks,
            inventoryStacks: patch.inventoryStacks ?? this.state.inventoryStacks,
            loadout: patch.loadout !== undefined ? patch.loadout : this.state.loadout,
            hideoutProgress: patch.hideoutProgress ?? this.state.hideoutProgress,
            achievementsProgress:
              patch.achievementsProgress !== undefined
                ? patch.achievementsProgress
                : this.state.achievementsProgress,
            baseFeed: patch.recapEvents ?? readStoredRecapFeed(mergedProfile.profileId),
            baseUnreadCount: 0,
            patch,
          });
        }
      }

      // Retry the full raid diff if any domain failed before the baseline could advance.
      this.pendingRaidExitSeq = domainFetchFailed && raidEnded ? pollProfileSeq : null;
      if (domainFetchFailed) {
        this.setState({
          ...patch,
          syncHealth: "retrying",
        });
        this.scheduleNextPoll(this.nextPollRetryDelayMs());
        scheduledNext = true;
        return;
      }

      this.pollFailureCount = 0;
      const now = new Date();
      const prevDate = this.state.lastSyncedAt ? new Date(this.state.lastSyncedAt) : null;
      const sameDisplayedMinute =
        prevDate !== null &&
        !Number.isNaN(prevDate.getTime()) &&
        prevDate.getFullYear() === now.getFullYear() &&
        prevDate.getMonth() === now.getMonth() &&
        prevDate.getDate() === now.getDate() &&
        prevDate.getHours() === now.getHours() &&
        prevDate.getMinutes() === now.getMinutes();

      if (
        Object.keys(patch).length > 0 ||
        this.state.syncHealth !== "live" ||
        immediate ||
        !sameDisplayedMinute
      ) {
        this.setState({
          ...patch,
          syncHealth: "live",
          lastSyncedAt: now.toISOString(),
        });
      }
      if (
        "statusMaps" in patch ||
        "hideoutProgress" in patch ||
        "achievementsProgress" in patch ||
        "pinnedTaskIds" in patch ||
        "pinnedHideoutTargets" in patch ||
        "pinnedCraftUnlockIds" in patch ||
        "pinnedAchievementIds" in patch
      ) {
        this.pruneCompletedPinsIfEnabled(targetSettingsPid || undefined);
      }
      this.scheduleNextPoll(POLL_INTERVAL_MS);
      scheduledNext = true;
    } catch {
      if (this.pollGeneration === pollGen && this.profileSelectionSeq === pollProfileSeq) {
        this.setState({ syncHealth: "retrying" });
      }
      if (this.pollGeneration === pollGen) {
        this.scheduleNextPoll(this.nextPollRetryDelayMs());
        scheduledNext = true;
      }
    } finally {
      if (this.pollGeneration === pollGen) {
        this.isPollingInFlight = false;
        if (
          !scheduledNext &&
          this.started &&
          this.state.bootStage === "ready" &&
          (document.visibilityState as DocumentVisibilityState) !== "hidden" &&
          this.pollTimer === null
        ) {
          this.scheduleNextPoll(POLL_INTERVAL_MS);
        }
      }
    }
  }

  // -------------------------------------------------------------------------
  // Navigation & Actions
  // -------------------------------------------------------------------------

  navigate(
    patch: Partial<RouteState>,
    options: { replace?: boolean; preserveInRaidHud?: boolean } = {}
  ): void {
    const nextRoute: RouteState = {
      ...this.state.route,
      ...patch,
    };
    if (nextRoute.task === null) {
      this.drawerOpenedInApp = false;
    }
    pushRoute(nextRoute, options);
    const shouldExitInRaidHud = !options.preserveInRaidHud && this.state.inRaidHudOpen;
    this.setState(
      shouldExitInRaidHud ? { route: nextRoute, inRaidHudOpen: false } : { route: nextRoute }
    );
  }

  setView(view: AppView): void {
    const focusPatch: Partial<RouteState> = view === "tree" ? {} : { focus: null };
    const traderPatch: Partial<RouteState> =
      ((view === "tasks" && this.state.route.mode === "trader") || view === "tree") &&
      !this.state.route.trader &&
      this.state.taskIndex &&
      this.state.taskIndex.traders.length > 0 &&
      this.state.traderStatusById.size > 0
        ? {
            trader: pickDefaultTraderId(
              this.state.taskIndex,
              this.state.statusMaps,
              this.state.traderStatusById
            ),
          }
        : {};
    if (
      view === "stash" &&
      this.state.route.tab !== "items" &&
      this.state.route.tab !== "hideout" &&
      this.state.route.tab !== "crafting" &&
      this.state.route.tab !== "gunsmith"
    ) {
      this.navigate({
        view,
        tab: getDefaultTabForView("stash"),
        task: null,
        ...focusPatch,
      });
      return;
    }
    if (
      view === "dossier" &&
      this.state.route.tab !== "overview" &&
      this.state.route.tab !== "achievements" &&
      this.state.route.tab !== "kappa"
    ) {
      this.navigate({
        view,
        tab: getDefaultTabForView("dossier"),
        task: null,
        ...focusPatch,
      });
      return;
    }
    this.navigate({ view, task: null, ...focusPatch, ...traderPatch });
  }

  selectPrimaryNavTab(view: AppView): void {
    const defaultTraderPatch: Partial<RouteState> =
      (view === "tasks" || view === "tree") &&
      !this.state.route.trader &&
      this.state.taskIndex &&
      this.state.taskIndex.traders.length > 0 &&
      this.state.traderStatusById.size > 0
        ? {
            trader: pickDefaultTraderId(
              this.state.taskIndex,
              this.state.statusMaps,
              this.state.traderStatusById
            ),
          }
        : {};

    switch (view) {
      case "raid-prep":
        this.navigate({ view: "raid-prep", task: null, focus: null });
        return;
      case "story":
        this.setState({
          focusedStoryStepId: null,
          focusedStoryTapeId: null,
          storyResetNonce: this.state.storyResetNonce + 1,
        });
        this.navigate({
          view: "story",
          storyTab: "chapters",
          chapter: null,
          task: null,
          focus: null,
        });
        return;
      case "tasks":
        this.navigate({
          view: "tasks",
          mode: "trader",
          task: null,
          focus: null,
          ...defaultTraderPatch,
        });
        return;
      case "tree":
        this.setState({
          treeHighlightedTaskId: null,
          treeResetNonce: this.state.treeResetNonce + 1,
        });
        this.navigate({
          view: "tree",
          focus: null,
          task: null,
          ...defaultTraderPatch,
        });
        return;
      case "stash":
        this.navigate({ view: "stash", tab: "items", task: null, focus: null });
        return;
      case "dossier":
        this.navigate({ view: "dossier", tab: "overview", task: null, focus: null });
        return;
      case "settings":
        this.navigate({ view: "settings", task: null, focus: null });
        return;
    }
  }

  setDashboardTab(tab: DashboardTab): void {
    this.navigate({
      view: getViewForDashboardTab(tab),
      tab: tab === "skills" ? "overview" : tab,
      task: null,
      focus: null,
    });
  }

  setTasksMode(mode: TasksMode): void {
    const traderPatch: Partial<RouteState> =
      mode === "trader" &&
      !this.state.route.trader &&
      this.state.taskIndex &&
      this.state.taskIndex.traders.length > 0 &&
      this.state.traderStatusById.size > 0
        ? {
            trader: pickDefaultTraderId(
              this.state.taskIndex,
              this.state.statusMaps,
              this.state.traderStatusById
            ),
          }
        : {};
    this.navigate({ view: "tasks", mode, task: null, focus: null, ...traderPatch });
  }

  setStorySpoilerMode(mode: StorySpoilerMode): void {
    const next: StorySpoilerMode = mode === "full" ? "full" : "progressive";
    writePreference(STORY_SPOILER_MODE_KEY, next);
    this.setState({ storySpoilerMode: next });
  }

  setStoryTab(storyTab: StoryTab, chapter?: string | null): void {
    this.navigate({
      view: "story",
      storyTab,
      ...(chapter !== undefined ? { chapter } : {}),
      task: null,
      focus: null,
    });
  }

  openStoryChapter(
    chapterId: string,
    storyTab: StoryTab = "chapters",
    stepId?: string | null
  ): void {
    const trimmed = chapterId.trim();
    const trimmedStep = stepId?.trim() || null;
    this.setState({ focusedStoryStepId: trimmedStep });
    this.navigate({
      view: "story",
      storyTab,
      chapter: trimmed || null,
      task: null,
      focus: null,
    });
  }

  clearFocusedStoryStep(): void {
    if (this.state.focusedStoryStepId !== null) {
      this.setState({ focusedStoryStepId: null });
    }
  }

  openStoryTape(tapeId?: string | null): void {
    const trimmed = tapeId?.trim() || null;
    this.setState({ focusedStoryTapeId: trimmed });
    this.navigate({
      view: "story",
      storyTab: "tapes",
      task: null,
      focus: null,
    });
  }

  clearFocusedStoryTape(): void {
    if (this.state.focusedStoryTapeId !== null) {
      this.setState({ focusedStoryTapeId: null });
    }
  }

  setShowArchivedAchievements(enabled: boolean): void {
    writePreference(SHOW_ARCHIVED_ACHIEVEMENTS_KEY, String(enabled));
    this.setState({ showArchivedAchievements: enabled });
  }

  setAutoFocusRaidMap(enabled: boolean): void {
    writePreference(AUTO_FOCUS_RAID_MAP_KEY, String(enabled));
    this.setState({ autoFocusRaidMap: enabled });
  }

  setAutoInRaidHud(enabled: boolean): void {
    writePreference(AUTO_IN_RAID_HUD_KEY, String(enabled));
    this.setState({ autoInRaidHud: enabled });
  }

  setAutoUnpinCompleted(enabled: boolean): void {
    writePreference(AUTO_UNPIN_COMPLETED_KEY, String(enabled));
    this.setState({ autoUnpinCompleted: enabled });
    if (enabled) {
      this.pruneCompletedPinsIfEnabled();
    }
  }

  setInRaidHudOpen(open: boolean): void {
    this.setState({ inRaidHudOpen: Boolean(open) });
  }

  toggleInRaidHud(): void {
    if (!this.state.inRaid) return;
    const nextOpen = !this.state.inRaidHudOpen;
    if (nextOpen) {
      this.jumpToActiveRaid({ preserveInRaidHud: true });
    }
    this.setState({ inRaidHudOpen: nextOpen });
  }

  toggleInRaidCheck(key: string): void {
    const trimmed = key.trim();
    if (!trimmed) return;
    const next = new Set(this.state.inRaidCheckedKeys);
    if (next.has(trimmed)) {
      next.delete(trimmed);
    } else {
      next.add(trimmed);
    }
    this.setState({ inRaidCheckedKeys: next });
  }

  clearInRaidChecks(): void {
    if (this.state.inRaidCheckedKeys.size === 0) return;
    this.setState({ inRaidCheckedKeys: new Set() });
  }

  setRaidPrepMode(mode: "pmc" | "scav"): void {
    this.setState({ raidPrepMode: mode });
  }

  jumpToActiveRaid(options?: { preserveInRaidHud?: boolean; replace?: boolean }): void {
    const mapId = normalizeMapBucketId(this.state.inRaidLocation);
    if (!mapId) return;
    this.setRaidPrepMode(this.state.inRaidCharacter === "scav" ? "scav" : "pmc");
    this.openRaidPrepForMap(mapId, {
      preserveInRaidHud: options?.preserveInRaidHud,
      replace: options?.replace,
    });
  }

  setRaidPrepPinnedOnly(pinnedOnly: boolean): void {
    this.setState({ raidPrepPinnedOnly: Boolean(pinnedOnly) });
  }

  setIncludeAvailableInPrep(includeAvailable: boolean): void {
    const next = Boolean(includeAvailable);
    if (next === this.state.includeAvailableInPrep) return;
    this.setState({ includeAvailableInPrep: next, squadVersion: "" });
    void this.syncSquadNow();
  }

  setSquadMapSort(mode: SquadMapSortMode): void {
    const next: SquadMapSortMode = mode === "squad_overlap" ? "squad_overlap" : "my_tasks";
    writePreference(SQUAD_MAP_SORT_KEY, next);
    this.setState({ squadMapSort: next });
  }

  toggleSquadMember(profileId: string): void {
    const trimmed = profileId.trim();
    if (!trimmed) return;
    const lower = trimmed.toLowerCase();
    if (lower === this.state.selectedProfileId.trim().toLowerCase()) return;
    const exists = this.state.squadProfileIds.some((id) => id.toLowerCase() === lower);
    const next = exists
      ? this.state.squadProfileIds.filter((id) => id.toLowerCase() !== lower)
      : [...this.state.squadProfileIds, trimmed].slice(0, MAX_SQUAD_MEMBERS);
    this.setSquadProfileIds(next);
  }

  setSquadProfileIds(ids: readonly string[]): void {
    const selfLower = this.state.selectedProfileId.trim().toLowerCase();
    const seen = new Set<string>();
    const normalized: string[] = [];
    for (const raw of ids) {
      const trimmed = raw.trim();
      if (!trimmed) continue;
      const lower = trimmed.toLowerCase();
      if (lower === selfLower || seen.has(lower)) continue;
      seen.add(lower);
      normalized.push(trimmed);
      if (normalized.length >= MAX_SQUAD_MEMBERS) break;
    }
    writeStoredSquadProfileIds(normalized);
    const effective = getEffectiveSquadIds(
      this.state.selectedProfileId,
      normalized,
      this.state.fikaRaid
    );
    this.setState({
      squadProfileIds: normalized,
      squadVersion: "",
      ...(effective.length === 0 ? { squadProgress: null } : {}),
    });
    if (effective.length > 0) {
      void this.syncSquadNow();
    }
  }

  clearSquad(): void {
    this.setSquadProfileIds([]);
  }

  private async syncSquadNow(): Promise<void> {
    const effective = getEffectiveSquadIds(
      this.state.selectedProfileId,
      this.state.squadProfileIds,
      this.state.fikaRaid
    );
    if (effective.length === 0) {
      if (this.state.squadProgress !== null || this.state.squadVersion !== "") {
        this.setState({ squadProgress: null, squadVersion: "" });
      }
      return;
    }
    const targetProfileSeq = this.profileSelectionSeq;
    const targetIdsKey = effective.join(",");
    try {
      const res = await fetchSquadProgress(effective, {
        excludeProfileId: this.state.selectedProfileId || undefined,
        includeAvailable: this.state.includeAvailableInPrep,
      });
      if (this.profileSelectionSeq !== targetProfileSeq) return;
      const currentEffective = getEffectiveSquadIds(
        this.state.selectedProfileId,
        this.state.squadProfileIds,
        this.state.fikaRaid
      ).join(",");
      if (currentEffective !== targetIdsKey) return;
      this.setState({
        squadProgress: res,
        squadVersion: res.squadVersion || "",
      });
    } catch {
      // Non-fatal; next poll cycle will retry.
    }
  }

  setPinnedRailCollapsed(collapsed: boolean): void {
    this.setState({ pinnedRailCollapsed: Boolean(collapsed) });
  }

  togglePinnedRailCollapsed(): void {
    this.setState({ pinnedRailCollapsed: !this.state.pinnedRailCollapsed });
  }

  openRaidPrepForMap(
    mapId: string,
    options?: {
      pinnedOnly?: boolean;
      includeAvailable?: boolean;
      preserveInRaidHud?: boolean;
      replace?: boolean;
    }
  ): void {
    this.drawerOpenedInApp = false;
    const nextRoute: RouteState = {
      ...this.state.route,
      view: "raid-prep",
      tab: "overview",
      map: mapId,
      task: null,
      focus: null,
    };
    pushRoute(nextRoute, { replace: options?.replace });
    const patch: Partial<AppStoreState> = { route: nextRoute };
    if (!options?.preserveInRaidHud && this.state.inRaidHudOpen) {
      patch.inRaidHudOpen = false;
    }
    if (options?.pinnedOnly !== undefined) {
      patch.raidPrepPinnedOnly = Boolean(options.pinnedOnly);
    }
    if (options?.includeAvailable !== undefined) {
      patch.includeAvailableInPrep = Boolean(options.includeAvailable);
    }
    this.setState(patch);
  }

  openItemInStash(itemTpl: string): void {
    const trimmed = itemTpl.trim();
    if (!trimmed) return;
    this.setState({ selectedItemTpl: trimmed });
    this.navigate({ view: "stash", tab: "items", task: null, focus: null });
  }

  clearSelectedItem(): void {
    if (this.state.selectedItemTpl !== null) {
      this.setState({ selectedItemTpl: null });
    }
  }

  openHideoutStation(areaType: number): void {
    if (!Number.isInteger(areaType) || areaType < 0) return;
    this.setState({ selectedHideoutAreaType: areaType });
    this.navigate({ view: "stash", tab: "hideout", task: null, focus: null });
  }

  clearSelectedHideoutStation(): void {
    if (this.state.selectedHideoutAreaType !== null) {
      this.setState({ selectedHideoutAreaType: null });
    }
  }

  openAchievementInDossier(achievementId: string): void {
    const trimmed = achievementId.trim();
    if (!trimmed) return;
    this.setState({ selectedAchievementId: trimmed });
    this.navigate({ view: "dossier", tab: "achievements", task: null, focus: null });
  }

  clearSelectedAchievement(): void {
    if (this.state.selectedAchievementId !== null) {
      this.setState({ selectedAchievementId: null });
    }
  }

  openOperationalTask(traderId: string, repeatableTaskId?: string | null): void {
    const trimmedTrader = traderId.trim();
    if (!trimmedTrader) return;
    const trimmedRepId = repeatableTaskId?.trim() || OPERATIONAL_SECTION_SENTINEL;
    this.setState({ selectedOperationalTaskId: trimmedRepId });
    this.navigate({
      view: "tasks",
      mode: "trader",
      trader: trimmedTrader,
      task: null,
      focus: null,
    });
  }

  clearSelectedOperationalTask(): void {
    if (this.state.selectedOperationalTaskId !== null) {
      this.setState({ selectedOperationalTaskId: null });
    }
  }

  openTaskInTrader(traderId: string, taskId: string): void {
    const trimmedTrader = traderId.trim();
    const trimmedTask = taskId.trim();
    if (!trimmedTrader || !trimmedTask) return;
    this.setState({ selectedTraderTaskId: trimmedTask });
    this.navigate({
      view: "tasks",
      mode: "trader",
      trader: trimmedTrader,
      task: null,
      focus: null,
    });
  }

  clearSelectedTraderTask(): void {
    if (this.state.selectedTraderTaskId !== null) {
      this.setState({ selectedTraderTaskId: null });
    }
  }

  selectTrader(traderId: string): void {
    this.navigate({ trader: traderId });
  }

  selectMap(mapId: string): void {
    this.navigate({ map: mapId });
  }

  openTaskDrawer(taskId: string): void {
    if (this.state.route.task === taskId) return;
    if (this.state.route.task === null) {
      this.drawerOpenedInApp = true;
      this.navigate({ task: taskId }, { preserveInRaidHud: true });
    } else {
      this.navigate({ task: taskId }, { replace: true, preserveInRaidHud: true });
    }
  }

  closeTaskDrawer(): void {
    if (!this.state.route.task) return;
    const nextRoute: RouteState = {
      ...this.state.route,
      task: null,
    };
    if (this.drawerOpenedInApp) {
      this.drawerOpenedInApp = false;
      this.setState({ route: nextRoute });
      if (typeof window !== "undefined") {
        window.history.back();
      }
      return;
    }
    pushRoute(nextRoute, { replace: true });
    this.setState({ route: nextRoute });
  }

  dismissDiscoveredProfileBanner(): void {
    if (this.state.discoveredProfileBannerNickname !== null) {
      this.setState({ discoveredProfileBannerNickname: null });
    }
  }

  showTaskInTraderTree(taskId: string): void {
    const task = this.state.taskIndex?.taskById.get(taskId);
    this.setState({ treeHighlightedTaskId: taskId });
    this.navigate({
      view: "tree",
      trader: task?.traderId ?? this.state.route.trader,
      focus: null,
      task: null,
    });
  }

  focusTaskPath(taskId: string): void {
    this.setState({ treeHighlightedTaskId: taskId });
    this.navigate({
      view: "tree",
      focus: taskId,
      task: null,
    });
  }

  clearTreeHighlight(): void {
    if (this.state.treeHighlightedTaskId !== null) {
      this.setState({ treeHighlightedTaskId: null });
    }
  }

  togglePinnedTask(taskId: string, options?: { allowCompleted?: boolean }): void {
    const trimmed = taskId.trim();
    if (!trimmed) return;
    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    if (!profileId) return;

    const key = `task:${trimmed.toLowerCase()}`;
    const wasPinned = Array.from(this.state.pinnedTaskIds).some(
      (id) => id.toLowerCase() === trimmed.toLowerCase()
    );
    if (wasPinned) {
      this.manualCompletedPins.delete(key);
    } else if (options?.allowCompleted) {
      this.manualCompletedPins.add(key);
    }

    const nextList = toggleStringInPinList(this.state.pinnedTaskIds, trimmed);
    const optimisticPatch: Partial<Pick<AppStoreState, "pinnedTaskIds" | "raidPrepPinnedOnly">> = {
      pinnedTaskIds: new Set(nextList),
    };
    if (nextList.length === 0 && this.state.raidPrepPinnedOnly) {
      optimisticPatch.raidPrepPinnedOnly = false;
    }
    this.commitPinMutation(profileId, optimisticPatch, () =>
      updatePinnedTasks(nextList, profileId)
    );
  }

  clearPinnedTasks(): void {
    if (this.state.pinnedTaskIds.size === 0) return;
    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    if (!profileId) return;

    const optimisticPatch: Partial<Pick<AppStoreState, "pinnedTaskIds" | "raidPrepPinnedOnly">> = {
      pinnedTaskIds: new Set(),
    };
    if (this.state.raidPrepPinnedOnly) {
      optimisticPatch.raidPrepPinnedOnly = false;
    }
    this.commitPinMutation(profileId, optimisticPatch, () => updatePinnedTasks([], profileId));
  }

  togglePinHideout(areaType: number, level: number, options?: { allowCompleted?: boolean }): void {
    if (!Number.isInteger(areaType) || areaType < 0 || !Number.isInteger(level) || level < 1) {
      return;
    }
    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    if (!profileId) return;

    const key = makeHideoutPinKey(areaType, level);
    const next = new Set(this.state.pinnedHideoutTargets);
    if (next.has(key)) {
      next.delete(key);
      this.manualCompletedPins.delete(`hideout:${key}`);
    } else {
      next.add(key);
      if (options?.allowCompleted) {
        this.manualCompletedPins.add(`hideout:${key}`);
      }
    }

    const nextList = normalizeHideoutPinList(Array.from(next));
    this.commitPinMutation(profileId, { pinnedHideoutTargets: new Set(nextList) }, () =>
      updatePins({
        pinnedHideoutTargets: nextList,
        profileId,
      })
    );
  }

  pinHideoutTargets(keys: readonly string[]): void {
    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    if (!profileId) return;

    const validToAdd = normalizeHideoutPinList(keys);
    if (validToAdd.length === 0) return;

    const next = new Set(this.state.pinnedHideoutTargets);
    let changed = false;
    for (const key of validToAdd) {
      if (!next.has(key)) {
        next.add(key);
        changed = true;
      }
    }
    if (!changed) return;

    const nextList = normalizeHideoutPinList(Array.from(next));
    this.commitPinMutation(profileId, { pinnedHideoutTargets: new Set(nextList) }, () =>
      updatePins({
        pinnedHideoutTargets: nextList,
        profileId,
      })
    );
  }

  unpinHideoutTargets(keys: readonly string[]): void {
    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    if (!profileId) return;

    const toRemove = new Set(normalizeHideoutPinList(keys));
    if (toRemove.size === 0) return;

    const next = new Set(this.state.pinnedHideoutTargets);
    let changed = false;
    for (const key of toRemove) {
      if (next.delete(key)) {
        changed = true;
      }
    }
    if (!changed) return;

    const nextList = normalizeHideoutPinList(Array.from(next));
    this.commitPinMutation(profileId, { pinnedHideoutTargets: new Set(nextList) }, () =>
      updatePins({
        pinnedHideoutTargets: nextList,
        profileId,
      })
    );
  }

  clearPinnedHideoutTargets(): void {
    if (this.state.pinnedHideoutTargets.size === 0) return;
    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    if (!profileId) return;

    this.commitPinMutation(profileId, { pinnedHideoutTargets: new Set() }, () =>
      updatePins({
        pinnedHideoutTargets: [],
        profileId,
      })
    );
  }

  togglePinCraft(recipeId: string): void {
    const trimmed = recipeId.trim();
    if (!trimmed) return;
    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    if (!profileId) return;

    const nextList = toggleStringInPinList(this.state.pinnedCraftIds, trimmed);
    this.commitPinMutation(profileId, { pinnedCraftIds: new Set(nextList) }, () =>
      updatePins({
        pinnedCraftIds: nextList,
        profileId,
      })
    );
  }

  togglePinCraftUnlock(recipeId: string, options?: { allowCompleted?: boolean }): void {
    const trimmed = recipeId.trim();
    if (!trimmed) return;
    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    if (!profileId) return;

    const key = `craftUnlock:${trimmed.toLowerCase()}`;
    const wasPinned = Array.from(this.state.pinnedCraftUnlockIds).some(
      (id) => id.toLowerCase() === trimmed.toLowerCase()
    );
    if (wasPinned) {
      this.manualCompletedPins.delete(key);
    } else if (options?.allowCompleted) {
      this.manualCompletedPins.add(key);
    }

    const nextList = toggleStringInPinList(this.state.pinnedCraftUnlockIds, trimmed);
    this.commitPinMutation(profileId, { pinnedCraftUnlockIds: new Set(nextList) }, () =>
      updatePins({
        pinnedCraftUnlockIds: nextList,
        profileId,
      })
    );
  }

  togglePinnedItem(tpl: string): void {
    const trimmed = tpl.trim();
    if (!trimmed) return;
    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    if (!profileId) return;

    const nextList = toggleStringInPinList(this.state.pinnedItemTpls, trimmed);
    this.commitPinMutation(profileId, { pinnedItemTpls: new Set(nextList) }, () =>
      updatePins({ pinnedItemTpls: nextList, profileId })
    );
  }

  togglePinnedAchievement(achievementId: string, options?: { allowCompleted?: boolean }): void {
    const trimmed = achievementId.trim();
    if (!trimmed) return;
    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    if (!profileId) return;

    const key = `ach:${trimmed.toLowerCase()}`;
    const wasPinned = Array.from(this.state.pinnedAchievementIds).some(
      (id) => id.toLowerCase() === trimmed.toLowerCase()
    );
    if (wasPinned) {
      this.manualCompletedPins.delete(key);
    } else if (options?.allowCompleted) {
      this.manualCompletedPins.add(key);
    }

    const nextList = toggleStringInPinList(this.state.pinnedAchievementIds, trimmed);
    this.commitPinMutation(profileId, { pinnedAchievementIds: new Set(nextList) }, () =>
      updatePins({ pinnedAchievementIds: nextList, profileId })
    );
  }

  togglePinnedEnding(endingId: string): void {
    const trimmed = endingId.trim();
    if (!trimmed) return;
    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    if (!profileId) return;

    const current = this.state.pinnedEndingId?.trim() || null;
    const nextEndingId =
      current && current.toLowerCase() === trimmed.toLowerCase() ? null : trimmed;
    this.commitPinMutation(profileId, { pinnedEndingId: nextEndingId }, () =>
      updatePins({ pinnedEndingId: nextEndingId, profileId })
    );
  }

  clearPinnedCrafts(): void {
    if (this.state.pinnedCraftIds.size === 0) return;
    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    if (!profileId) return;

    this.commitPinMutation(profileId, { pinnedCraftIds: new Set() }, () =>
      updatePins({
        pinnedCraftIds: [],
        profileId,
      })
    );
  }

  clearAllPinsForActiveProfile(): void {
    if (
      this.state.pinnedTaskIds.size === 0 &&
      this.state.pinnedHideoutTargets.size === 0 &&
      this.state.pinnedCraftIds.size === 0 &&
      this.state.pinnedCraftUnlockIds.size === 0 &&
      this.state.pinnedItemTpls.size === 0 &&
      this.state.pinnedAchievementIds.size === 0 &&
      !this.state.pinnedEndingId
    ) {
      return;
    }
    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    if (!profileId) return;

    this.commitPinMutation(
      profileId,
      {
        pinnedTaskIds: new Set(),
        pinnedHideoutTargets: new Set(),
        pinnedCraftIds: new Set(),
        pinnedCraftUnlockIds: new Set(),
        pinnedItemTpls: new Set(),
        pinnedAchievementIds: new Set(),
        pinnedEndingId: null,
      },
      () =>
        updatePins({
          pinnedTaskIds: [],
          pinnedHideoutTargets: [],
          pinnedCraftIds: [],
          pinnedCraftUnlockIds: [],
          pinnedItemTpls: [],
          pinnedAchievementIds: [],
          pinnedEndingId: null,
          profileId,
        })
    );
  }

  setTaskNote(taskId: string, note: string): Promise<{ ok: boolean; error?: string }> {
    const trimmedTaskId = taskId.trim();
    if (!trimmedTaskId) {
      return Promise.resolve({ ok: false, error: "invalid_task_id" });
    }
    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    if (!profileId) {
      return Promise.resolve({ ok: false, error: "no_profile" });
    }

    const mutationSeq = ++this.noteMutationSeq;
    const targetProfileSeq = this.profileSelectionSeq;
    const normalizedNote = note.trim().slice(0, MAX_NOTE_LENGTH);

    return this.runNoteWrite(async () => {
      try {
        const res = await apiSaveTaskNote(trimmedTaskId, normalizedNote, profileId);
        if (!res?.ok) {
          if (this.profileSelectionSeq === targetProfileSeq) {
            this.notesNeedsRetry = true;
            this.setState({ syncHealth: "retrying" });
          }
          return { ok: false, error: "save_failed" };
        }
        if (this.profileSelectionSeq !== targetProfileSeq) {
          return { ok: true };
        }
        const profileMatches = !res.profileId || res.profileId === profileId;
        if (profileMatches && this.noteMutationSeq === mutationSeq) {
          if (isPlainRecord(res.notes)) {
            this.notesNeedsRetry = false;
            this.setState({ taskNotes: normalizeTaskNotesMap(res.notes) });
          } else {
            const nextNotes = { ...this.state.taskNotes };
            if (normalizedNote) {
              nextNotes[trimmedTaskId] = normalizedNote;
            } else {
              delete nextNotes[trimmedTaskId];
            }
            this.setState({ taskNotes: nextNotes });
          }
        }
        return { ok: true };
      } catch (err) {
        const errorCode =
          err instanceof ApiError
            ? (err.errorCode ?? err.message)
            : err instanceof Error
              ? err.message
              : "network_error";
        const isNoteLimitError =
          err instanceof ApiError && (err.status === 409 || err.errorCode === "note_limit_reached");
        if (this.profileSelectionSeq === targetProfileSeq) {
          this.notesNeedsRetry = true;
          if (!isNoteLimitError) {
            this.setState({ syncHealth: "retrying" });
          }
        }
        return { ok: false, error: errorCode };
      }
    });
  }

  replaceTaskNotes(
    notes: Record<string, string>,
    profileId?: string
  ): Promise<{ ok: boolean; error?: string }> {
    const targetProfileId =
      (profileId ?? this.state.selectedProfileId) || this.state.activeProfile?.profileId || "";
    if (!targetProfileId) {
      return Promise.resolve({ ok: false, error: "no_profile" });
    }

    const mutationSeq = ++this.noteMutationSeq;
    const targetProfileSeq = this.profileSelectionSeq;
    const normalized = normalizeTaskNotesMap(notes);

    return this.runNoteWrite(async () => {
      try {
        const res = await apiReplaceTaskNotes(normalized, targetProfileId);
        if (!res?.ok) {
          if (this.profileSelectionSeq === targetProfileSeq) {
            this.notesNeedsRetry = true;
            this.setState({ syncHealth: "retrying" });
          }
          return { ok: false, error: "save_failed" };
        }
        if (this.profileSelectionSeq !== targetProfileSeq) {
          return { ok: true };
        }
        const profileMatches = !res.profileId || res.profileId === targetProfileId;
        if (
          profileMatches &&
          this.noteMutationSeq === mutationSeq &&
          (this.state.selectedProfileId === targetProfileId || !this.state.selectedProfileId)
        ) {
          const reconciled = isPlainRecord(res.notes)
            ? normalizeTaskNotesMap(res.notes)
            : normalized;
          this.notesNeedsRetry = false;
          this.setState({ taskNotes: reconciled });
        }
        return { ok: true };
      } catch (err) {
        const errorCode =
          err instanceof ApiError
            ? (err.errorCode ?? err.message)
            : err instanceof Error
              ? err.message
              : "network_error";
        const isNoteLimitError =
          err instanceof ApiError && (err.status === 409 || err.errorCode === "note_limit_reached");
        if (this.profileSelectionSeq === targetProfileSeq) {
          this.notesNeedsRetry = true;
          if (!isNoteLimitError) {
            this.setState({ syncHealth: "retrying" });
          }
        }
        return { ok: false, error: errorCode };
      }
    });
  }

  async importSettingsBackup(
    fileOrPayload: File | RaidBoardBackupPayload,
    expectedProfileId?: string
  ): Promise<SettingsBackupImportResult> {
    const targetProfileId =
      (expectedProfileId ?? this.state.selectedProfileId) ||
      this.state.activeProfile?.profileId ||
      "";
    const targetSeq = this.profileSelectionSeq;

    let payload: RaidBoardBackupPayload;
    if (isFileLike(fileOrPayload)) {
      const raw = await fileOrPayload.text();
      const parsed = parseSettingsBackupJson(raw);
      if (!parsed.ok) {
        return parsed;
      }
      payload = parsed.data;
    } else {
      payload = fileOrPayload;
    }

    const isStillTargetProfile = () =>
      this.profileSelectionSeq === targetSeq &&
      (this.state.selectedProfileId === targetProfileId || !this.state.selectedProfileId);

    // 1. Apply and reconcile pins immediately
    const nextTaskPins = normalizePinList(payload.pins.pinnedTaskIds);
    const nextHideoutPins = normalizeHideoutPinList(payload.pins.pinnedHideoutTargets);
    const nextCraftPins = normalizePinList(payload.pins.pinnedCraftIds);
    const nextCraftUnlockPins = payload.pins.pinnedCraftUnlockIds
      ? normalizePinList(payload.pins.pinnedCraftUnlockIds)
      : undefined;
    const nextItemPins = payload.pins.pinnedItemTpls
      ? normalizePinList(payload.pins.pinnedItemTpls)
      : undefined;
    const nextAchievementPins = payload.pins.pinnedAchievementIds
      ? normalizePinList(payload.pins.pinnedAchievementIds)
      : undefined;
    const nextEndingPin =
      payload.pins.pinnedEndingId !== undefined
        ? typeof payload.pins.pinnedEndingId === "string" && payload.pins.pinnedEndingId.trim()
          ? payload.pins.pinnedEndingId.trim()
          : null
        : undefined;

    this.pinMutationSeq++;
    let pinsRes: PinnedTasksResponseDto | null = null;
    try {
      pinsRes = await this.runPinWrite(() =>
        updatePins({
          profileId: targetProfileId || undefined,
          pinnedTaskIds: nextTaskPins,
          pinnedHideoutTargets: nextHideoutPins,
          pinnedCraftIds: nextCraftPins,
          ...(nextCraftUnlockPins && { pinnedCraftUnlockIds: nextCraftUnlockPins }),
          ...(nextItemPins && { pinnedItemTpls: nextItemPins }),
          ...(nextAchievementPins && { pinnedAchievementIds: nextAchievementPins }),
          ...(nextEndingPin !== undefined && { pinnedEndingId: nextEndingPin }),
        })
      );
    } catch {
      pinsRes = null;
    }
    this.pinMutationSeq++;

    if (!pinsRes?.ok) {
      if (isStillTargetProfile()) {
        this.pinsNeedsRetry = true;
        this.setState({ syncHealth: "retrying" });
      }
      return { ok: false, error: "save_failed" };
    }

    const pinsProfileMatches =
      !pinsRes.profileId || !targetProfileId || pinsRes.profileId === targetProfileId;
    const reconciledTaskPins =
      pinsProfileMatches && Array.isArray(pinsRes.pinnedTaskIds)
        ? normalizePinList(pinsRes.pinnedTaskIds)
        : nextTaskPins;
    const reconciledHideoutPins =
      pinsProfileMatches && Array.isArray(pinsRes.pinnedHideoutTargets)
        ? normalizeHideoutPinList(pinsRes.pinnedHideoutTargets)
        : nextHideoutPins;
    const reconciledCraftPins =
      pinsProfileMatches && Array.isArray(pinsRes.pinnedCraftIds)
        ? normalizePinList(pinsRes.pinnedCraftIds)
        : nextCraftPins;
    const reconciledCraftUnlockPins =
      pinsProfileMatches && Array.isArray(pinsRes.pinnedCraftUnlockIds)
        ? normalizePinList(pinsRes.pinnedCraftUnlockIds)
        : nextCraftUnlockPins;
    const reconciledItemPins =
      pinsProfileMatches && Array.isArray(pinsRes.pinnedItemTpls)
        ? normalizePinList(pinsRes.pinnedItemTpls)
        : nextItemPins;
    const reconciledAchievementPins =
      pinsProfileMatches && Array.isArray(pinsRes.pinnedAchievementIds)
        ? normalizePinList(pinsRes.pinnedAchievementIds)
        : nextAchievementPins;
    const reconciledEndingPin =
      pinsProfileMatches && pinsRes.pinnedEndingId !== undefined
        ? typeof pinsRes.pinnedEndingId === "string" && pinsRes.pinnedEndingId.trim()
          ? pinsRes.pinnedEndingId.trim()
          : null
        : nextEndingPin;

    if (isStillTargetProfile()) {
      this.setState({
        pinnedTaskIds: new Set(reconciledTaskPins),
        pinnedHideoutTargets: new Set(reconciledHideoutPins),
        pinnedCraftIds: new Set(reconciledCraftPins),
        ...(reconciledCraftUnlockPins && {
          pinnedCraftUnlockIds: new Set(reconciledCraftUnlockPins),
        }),
        ...(reconciledItemPins && { pinnedItemTpls: new Set(reconciledItemPins) }),
        ...(reconciledAchievementPins && {
          pinnedAchievementIds: new Set(reconciledAchievementPins),
        }),
        ...(reconciledEndingPin !== undefined && { pinnedEndingId: reconciledEndingPin }),
      });
    }

    // 2. Apply and reconcile notes ONLY when backup explicitly includes a notes map
    if (payload.notes !== undefined) {
      const nextNotes = normalizeTaskNotesMap(payload.notes);
      this.noteMutationSeq++;
      let notesRes: TaskNotesResponseDto | null = null;
      try {
        notesRes = await this.runNoteWrite(() =>
          apiReplaceTaskNotes(nextNotes, targetProfileId || undefined)
        );
      } catch {
        notesRes = null;
      }
      this.noteMutationSeq++;

      if (!notesRes?.ok) {
        if (isStillTargetProfile()) {
          this.notesNeedsRetry = true;
          this.setState({ syncHealth: "retrying" });
        }
        return { ok: false, error: "save_failed" };
      }

      const notesProfileMatches =
        !notesRes.profileId || !targetProfileId || notesRes.profileId === targetProfileId;
      const reconciledNotes =
        notesProfileMatches && isPlainRecord(notesRes.notes)
          ? normalizeTaskNotesMap(notesRes.notes)
          : nextNotes;

      if (isStillTargetProfile()) {
        this.setState({ taskNotes: reconciledNotes });
      }
    }

    // 3. Apply and reconcile local UI preferences immediately
    const nextPriority = normalizeAllocationPriority(payload.preferences.allocationPriority);
    const nextIncludeRepeatables = Boolean(payload.preferences.includeRepeatablesInItems);
    if (isStillTargetProfile()) {
      if (payload.preferences.autoFocusRaidMap !== undefined) {
        this.setAutoFocusRaidMap(payload.preferences.autoFocusRaidMap);
      }
      if (payload.preferences.autoInRaidHud !== undefined) {
        this.setAutoInRaidHud(payload.preferences.autoInRaidHud);
      }
      if (payload.preferences.autoUnpinCompleted !== undefined) {
        this.setAutoUnpinCompleted(payload.preferences.autoUnpinCompleted);
      }
      if (payload.preferences.showArchivedAchievements !== undefined) {
        this.setShowArchivedAchievements(payload.preferences.showArchivedAchievements);
      }
      if (payload.preferences.storySpoilerMode !== undefined) {
        this.setStorySpoilerMode(payload.preferences.storySpoilerMode);
      }
      writeStoredAllocPriority(nextPriority);
      writeStoredIncludeRepeatables(nextIncludeRepeatables);
      this.setState({
        allocationPriority: nextPriority,
        includeRepeatablesInItems: nextIncludeRepeatables,
      });
    }

    // 4. Apply task visibility settings if present (host-only when accessed over LAN/VPN)
    if (
      this.state.meta?.isRemoteClient !== true &&
      payload.taskVisibility &&
      Object.keys(payload.taskVisibility).length > 0
    ) {
      try {
        await this.saveTaskVisibility(payload.taskVisibility);
      } catch {
        this.setState({ syncHealth: "retrying" });
        return { ok: false, error: "save_failed" };
      }
    }

    return { ok: true, data: payload };
  }

  setAllocationPriority(mode: AllocationPriorityMode): void {
    const next = normalizeAllocationPriority(mode);
    writeStoredAllocPriority(next);
    this.setState({ allocationPriority: next });
  }

  setIncludeRepeatablesInItems(include: boolean): void {
    const next = Boolean(include);
    writeStoredIncludeRepeatables(next);
    this.setState({ includeRepeatablesInItems: next });
  }

  markRecapRead(): void {
    if (this.state.unreadRecapCount === 0) return;
    this.setState({ unreadRecapCount: 0 });
  }

  clearRecapEvents(): void {
    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    if (profileId) {
      writeStoredRecapFeed(profileId, []);
    }
    this.setState({ recapEvents: [], unreadRecapCount: 0 });
  }

  dismissTaskRaidWarning(signature: string): void {
    this.setState({ dismissedTaskRaidSignature: signature || null });
  }

  async selectProfile(profileId: string): Promise<void> {
    const next = profileId.trim();
    if (!next) return;
    if (next === this.state.selectedProfileId && this.state.activeProfile?.profileId === next) {
      return;
    }

    this.clearPollTimer();

    if (this.state.activeProfile !== null) {
      this.lastCommittedProfileSnapshot = this.captureProfileSnapshot();
    }
    const prevSnapshot = this.lastCommittedProfileSnapshot ?? this.captureProfileSnapshot();

    let routePatch: Partial<AppStoreState> = {};
    if (this.state.route.chapter !== null || this.state.route.profile) {
      const nextRoute: RouteState = {
        ...this.state.route,
        chapter: null,
        ...(this.state.route.profile ? { profile: next } : {}),
      };
      pushRoute(nextRoute, { replace: true });
      routePatch = { route: nextRoute };
    }

    writePreference(SELECTED_PROFILE_KEY, next);
    const isRemoteClient = this.state.meta?.isRemoteClient === true;

    const nextLower = next.toLowerCase();
    const prunedSquadIds = this.state.squadProfileIds.filter(
      (id) => id.trim().toLowerCase() !== nextLower
    );
    if (prunedSquadIds.length !== this.state.squadProfileIds.length) {
      writeStoredSquadProfileIds(prunedSquadIds);
    }
    const filteredSquadProgress =
      this.state.squadProgress && prunedSquadIds.length > 0
        ? {
            ...this.state.squadProgress,
            members: this.state.squadProgress.members.filter(
              (m) => m.profileId.trim().toLowerCase() !== nextLower
            ),
          }
        : null;

    const switchSeq = ++this.profileSelectionSeq;
    this.pinsNeedsRetry = false;
    this.notesNeedsRetry = false;
    this.setState({
      ...routePatch,
      ...createEmptyProfileStatePatch(),
      selectedProfileId: next,
      squadProfileIds: prunedSquadIds,
      squadVersion: "",
      squadProgress:
        filteredSquadProgress && filteredSquadProgress.members.length > 0
          ? filteredSquadProgress
          : null,
      inRaid: false,
      inRaidLocation: null,
      inRaidCharacter: null,
      fikaRaid: null,
      selectedItemTpl: null,
      selectedHideoutAreaType: null,
      selectedAchievementId: null,
      treeHighlightedTaskId: null,
      recapEvents: readStoredRecapFeed(next),
      unreadRecapCount: 0,
      dismissedTaskRaidSignature: null,
      syncHealth: "syncing",
    });

    let switchedOnServer = false;
    let pollDelayMs = POLL_INTERVAL_MS;
    try {
      let resolvedId = next;
      let resolvedProfile: TaskStatusProfileDto | null = null;
      if (isRemoteClient) {
        // Remote co-op clients switch profile strictly inside their own browser session
        // without overwriting the host's server-wide default profile selection.
        switchedOnServer = true;
        const summary = this.state.profiles.find((p) => p.profileId === next);
        if (summary) {
          resolvedProfile = {
            profileId: summary.profileId,
            nickname: summary.nickname,
            side: summary.side,
            level: summary.level,
          };
        }
      } else {
        const res = await apiSetProfile(next);
        switchedOnServer = true;
        if (this.profileSelectionSeq !== switchSeq) {
          return;
        }
        resolvedId = res.profile?.profileId || next;
        resolvedProfile = res.profile;
      }

      if (resolvedId) {
        writePreference(SELECTED_PROFILE_KEY, resolvedId);
      }
      this.setState({
        ...(resolvedProfile ? { activeProfile: resolvedProfile } : {}),
        selectedProfileId: resolvedId,
        recapEvents: readStoredRecapFeed(resolvedId),
        unreadRecapCount: 0,
        dismissedTaskRaidSignature: null,
      });

      await this.refreshIndexOnly(resolvedId, true, switchSeq);
      if (this.profileSelectionSeq !== switchSeq) {
        return;
      }

      const liveResult = await this.fetchAllLiveData(resolvedId, false, switchSeq);
      if (this.profileSelectionSeq !== switchSeq) {
        return;
      }
      if (
        getEffectiveSquadIds(resolvedId, this.state.squadProfileIds, this.state.fikaRaid).length > 0
      ) {
        void this.syncSquadNow();
      }
      this.pollFailureCount = 0;
      this.setState({
        syncHealth:
          document.visibilityState === "hidden"
            ? "paused"
            : liveResult.settingsFetchFailed
              ? "retrying"
              : "live",
        lastSyncedAt: new Date().toISOString(),
      });
    } catch {
      pollDelayMs = 5000;
      if (this.profileSelectionSeq === switchSeq) {
        if (!switchedOnServer) {
          this.profileSelectionSeq++;
          this.setState({
            ...prevSnapshot,
            syncHealth: "retrying",
          });
        } else {
          this.setState({ syncHealth: "retrying" });
        }
        this.scheduleNextPoll(pollDelayMs);
      }
    } finally {
      if (
        this.started &&
        this.state.bootStage === "ready" &&
        (document.visibilityState as DocumentVisibilityState) !== "hidden" &&
        !this.isPollingInFlight &&
        this.pollTimer === null
      ) {
        this.scheduleNextPoll(pollDelayMs);
      }
    }
  }

  private async refreshAllAfterIndexRebuild(): Promise<void> {
    const refreshSeq = ++this.refreshAllSeq;
    const expectedProfileSeq = this.profileSelectionSeq;
    const pid = this.state.selectedProfileId;
    this.setState({
      statusVersion: "",
      itemsVersion: "",
      hideoutVersion: "",
      skillsVersion: "",
      achievementsVersion: "",
      storyIndexVersion: "",
      storyStatusVersion: "",
    });
    await this.refreshIndexOnly(pid, true, expectedProfileSeq);
    if (this.refreshAllSeq !== refreshSeq || this.profileSelectionSeq !== expectedProfileSeq) {
      return;
    }
    const liveResult = await this.fetchAllLiveData(pid, true, expectedProfileSeq, refreshSeq);
    if (this.refreshAllSeq !== refreshSeq || this.profileSelectionSeq !== expectedProfileSeq) {
      return;
    }
    this.pollFailureCount = 0;
    this.setState({
      syncHealth:
        document.visibilityState === "hidden"
          ? "paused"
          : liveResult.settingsFetchFailed
            ? "retrying"
            : "live",
      lastSyncedAt: new Date().toISOString(),
    });
    if (this.started) {
      this.scheduleNextPoll();
    }
  }

  async selectLocale(localeCode: string): Promise<void> {
    const rawTrimmed = localeCode.trim();
    if (!rawTrimmed) return;
    const isRemote = this.state.meta?.isRemoteClient === true;

    // Remote co-op clients switch browser UI language locally without mutating the host server's
    // game-data locale or triggering a server-wide index rebuild.
    if (isRemote) {
      const normalizedRemote = normalizeSptLocaleCode(rawTrimmed);
      if (normalizedRemote.toLowerCase() === getActiveLocale(this.state).toLowerCase()) {
        return;
      }
      writePreference(UI_LOCALE_OVERRIDE_KEY, normalizedRemote);
      this.setState({ uiLocaleOverride: normalizedRemote });
      return;
    }

    const normalized = rawTrimmed;
    const currentServerLocale =
      this.state.localeSettings?.currentLocaleCode || this.state.meta?.localeCode || "en";
    if (
      this.state.uiLocaleOverride === null &&
      normalized.toLowerCase() === currentServerLocale.toLowerCase()
    ) {
      return;
    }

    try {
      window.localStorage.removeItem(UI_LOCALE_OVERRIDE_KEY);
    } catch {
      // Ignore storage errors
    }

    this.refreshAllSeq++;
    this.clearPollTimer();
    const prevLocaleSettings = this.state.localeSettings;
    this.setState({
      isUpdatingSettings: true,
      syncHealth: "syncing",
      uiLocaleOverride: null,
      localeSettings: prevLocaleSettings
        ? { ...prevLocaleSettings, currentLocaleCode: normalized }
        : {
            ok: true,
            currentLocaleCode: normalized,
            availableLocaleCodes: [normalized],
            enabledLocaleCodes: [normalized],
          },
    });

    let committed = false;
    try {
      const res = await apiUpdateLocale(normalized);
      committed = true;
      const appliedCode = res.localeCode || normalized;
      const latestLocale = this.state.localeSettings;
      this.setState({
        statusVersion: "",
        itemsVersion: "",
        hideoutVersion: "",
        skillsVersion: "",
        achievementsVersion: "",
        storyIndexVersion: "",
        storyStatusVersion: "",
        ...(latestLocale
          ? { localeSettings: { ...latestLocale, currentLocaleCode: appliedCode } }
          : {}),
      });

      if (res.kicked) {
        this.setState({
          rebuildState: {
            state: "Building",
            startedUtc: new Date().toISOString(),
            completedUtc: null,
            lastError: null,
          },
        });
        this.startRebuildPolling();
      } else {
        try {
          await this.refreshAllAfterIndexRebuild();
        } catch {
          this.setState({ syncHealth: "retrying" });
          this.scheduleNextPoll(WARMING_RETRY_MS);
        }
      }
    } catch (err) {
      if (!committed) {
        this.setState({
          localeSettings: prevLocaleSettings,
          syncHealth: "retrying",
        });
        this.scheduleNextPoll(5000);
        throw err;
      }
      this.setState({ syncHealth: "retrying" });
      this.scheduleNextPoll(WARMING_RETRY_MS);
    } finally {
      this.setState({ isUpdatingSettings: false });
    }
  }

  async saveTaskVisibility(settings: Partial<UpdateTaskVisibilityRequestDto>): Promise<void> {
    this.refreshAllSeq++;
    this.clearPollTimer();
    const prevVisibility = this.state.taskVisibility;
    this.setState({
      isUpdatingSettings: true,
      taskVisibility: prevVisibility ? { ...prevVisibility, ...settings } : prevVisibility,
    });

    let committed = false;
    try {
      const res = await apiUpdateTaskVisibility(settings);
      committed = true;
      if (res.settings) {
        this.setState({ taskVisibility: res.settings });
      } else if (res.christmasMode) {
        this.setState({
          taskVisibility: {
            christmasMode: res.christmasMode,
            halloweenMode: res.halloweenMode ?? "auto",
            mortarStrikesMode: res.mortarStrikesMode ?? "auto",
            otherEventsMode: res.otherEventsMode ?? "auto",
            showArenaTasks: res.showArenaTasks ?? true,
            effective: res.effective,
            sptState: res.sptState,
          },
        });
      } else {
        const refreshed = await fetchTaskVisibility().catch(() => null);
        if (refreshed) {
          this.setState({ taskVisibility: refreshed });
        }
      }

      if (res.kicked) {
        this.setState({
          rebuildState: {
            state: "Building",
            startedUtc: new Date().toISOString(),
            completedUtc: null,
            lastError: null,
          },
        });
        this.startRebuildPolling();
      } else {
        try {
          await this.refreshAllAfterIndexRebuild();
        } catch {
          this.setState({ syncHealth: "retrying" });
          this.scheduleNextPoll(WARMING_RETRY_MS);
        }
      }
    } catch (err) {
      if (!committed) {
        this.setState({ taskVisibility: prevVisibility });
        this.scheduleNextPoll(5000);
        throw err;
      }
      this.setState({ syncHealth: "retrying" });
      this.scheduleNextPoll(WARMING_RETRY_MS);
    } finally {
      this.setState({ isUpdatingSettings: false });
    }
  }

  async triggerIndexRebuild(): Promise<void> {
    this.refreshAllSeq++;
    this.clearPollTimer();
    this.setState({ isUpdatingSettings: true });
    try {
      const res = await apiTriggerRebuild();
      this.setState({ rebuildState: res.state });
      this.startRebuildPolling();
    } catch (err) {
      this.scheduleNextPoll(5000);
      throw err;
    } finally {
      this.setState({ isUpdatingSettings: false });
    }
  }

  async refreshRebuildStatus(): Promise<void> {
    const res = await fetchRebuildStatus();
    this.setState({ rebuildState: res.state });
    if (res.state.state === "Ready") {
      await this.refreshAllAfterIndexRebuild();
    } else if (res.state.state === "Building") {
      this.startRebuildPolling();
    } else if (res.state.state === "Failed" || res.state.state === "Error") {
      if (this.state.syncHealth === "syncing") {
        this.setState({
          syncHealth: document.visibilityState === "hidden" ? "paused" : "retrying",
        });
      }
    }
  }

  private startRebuildPolling(): void {
    this.clearRebuildTimer();
    const pollGen = this.rebuildPollGeneration;
    let retryCount = 0;
    const poll = async () => {
      if (this.rebuildPollGeneration !== pollGen) return;
      try {
        const res = await fetchRebuildStatus();
        if (this.rebuildPollGeneration !== pollGen) return;
        retryCount = 0;
        this.setState({ rebuildState: res.state });
        if (res.state.state === "Building") {
          if (this.rebuildPollGeneration === pollGen) {
            this.rebuildTimer = window.setTimeout(() => {
              this.rebuildTimer = null;
              void poll();
            }, 900);
          }
          return;
        }
        if (res.state.state === "Ready") {
          try {
            await this.refreshAllAfterIndexRebuild();
          } catch {
            this.setState({ syncHealth: "retrying" });
            this.scheduleNextPoll(WARMING_RETRY_MS);
          }
          return;
        }
        if (res.state.state === "Failed" || res.state.state === "Error") {
          if (this.state.syncHealth === "syncing") {
            this.setState({
              syncHealth: document.visibilityState === "hidden" ? "paused" : "retrying",
            });
          }
          this.scheduleNextPoll(POLL_INTERVAL_MS);
          return;
        }
        // Any other state (e.g. "Idle"): stop rebuild polling and resume normal polling cleanly.
        if (this.state.syncHealth === "syncing") {
          this.setState({
            syncHealth: document.visibilityState === "hidden" ? "paused" : "live",
          });
        }
        this.scheduleNextPoll(POLL_INTERVAL_MS);
      } catch {
        if (this.rebuildPollGeneration !== pollGen) return;
        if (retryCount < REBUILD_RETRY_MAX) {
          retryCount++;
          this.rebuildTimer = window.setTimeout(() => {
            this.rebuildTimer = null;
            void poll();
          }, REBUILD_RETRY_BACKOFF_MS);
        } else {
          this.setState({ syncHealth: "retrying" });
          this.scheduleNextPoll(5000);
        }
      }
    };
    this.rebuildTimer = window.setTimeout(() => {
      this.rebuildTimer = null;
      void poll();
    }, 700);
  }
}

export function createAppStore(): AppStore {
  return new AppStore();
}

export const appStore = new AppStore();

export function getActiveLocale(
  state: Pick<AppStoreState, "localeSettings" | "meta"> & { uiLocaleOverride?: string | null }
): string {
  return (
    state.uiLocaleOverride ||
    state.localeSettings?.currentLocaleCode ||
    state.meta?.localeCode ||
    "en"
  );
}

export function useAppStore(): AppStoreState {
  const [snapshot, setSnapshot] = useState<AppStoreState>(() => appStore.getState());

  useEffect(() => {
    setSnapshot(appStore.getState());
    return appStore.subscribe(() => {
      setSnapshot(appStore.getState());
    });
  }, []);

  return snapshot;
}

export function useActiveLocale(): string {
  const state = useAppStore();
  return getActiveLocale(state);
}
