import { useEffect, useState } from "preact/hooks";
import {
  ApiError,
  replaceQuestNotes as apiReplaceQuestNotes,
  saveQuestNote as apiSaveQuestNote,
  setProfile as apiSetProfile,
  triggerRebuild as apiTriggerRebuild,
  updateLocale as apiUpdateLocale,
  updateQuestVisibility as apiUpdateQuestVisibility,
  fetchAchievements,
  fetchAchievementsVersion,
  fetchHideout,
  fetchHideoutVersion,
  fetchIndexTree,
  fetchItems,
  fetchItemsVersion,
  fetchLocaleSettings,
  fetchMeta,
  fetchPinnedQuests,
  fetchProfiles,
  fetchQuestNotes,
  fetchQuestVisibility,
  fetchRebuildStatus,
  fetchSkills,
  fetchSkillsVersion,
  fetchStatus,
  fetchStatusVersion,
  updatePinnedQuests,
  updatePins,
} from "../api/client";
import { makeHideoutPinKey, parseHideoutPinKey } from "../domain/hideoutIntel";
import {
  buildItemLabelsByTpl,
  buildRecapBaseline,
  diffRecapBaselines,
  type PostRaidRecapEvent,
  type ProfileRecapBaseline,
} from "../domain/liveLoadout";
import {
  type BuiltQuestIndex,
  buildLiveStatusMaps,
  buildQuestIndex,
  type LiveStatusMaps,
} from "../domain/questIndex";
import type { QuestBoardBackupPayloadV1 } from "../domain/settingsBackup";
import type {
  AchievementProgressResponseDto,
  HideoutProgressResponseDto,
  IndexBuildStateSnapshotDto,
  LocaleSettingsResponseDto,
  OwnedKeyStatusDto,
  PmcLoadoutSnapshotDto,
  QuestBoardMetaDto,
  QuestBoardProfileSummaryDto,
  QuestStatusProfileDto,
  QuestStatusTraderInfoDto,
  QuestTreeIndexResponseDto,
  QuestVisibilitySettingsDto,
  RepeatableQuestDto,
  RequiredItemCategoryCountDto,
  RequiredItemInventoryStackDto,
  SkillProgressGroupDto,
  UpdateQuestVisibilityRequestDto,
} from "../types/api";
import {
  type AppView,
  type DashboardTab,
  parseRouteFromLocation,
  pushRoute,
  type RouteState,
  type TasksMode,
} from "./router";
import {
  ALLOC_PRIORITY_KEY,
  CRAFT_PINS_STORAGE_PREFIX,
  HIDEOUT_PINS_STORAGE_PREFIX,
  INCLUDE_REPEATABLES_KEY,
  INDEX_CACHE_PREFIX,
  NOTES_STORAGE_PREFIX,
  PINS_STORAGE_PREFIX,
  RECAP_BASELINE_PREFIX,
  RECAP_FEED_PREFIX,
} from "./storageVersions";

export type BootPhase =
  | "connecting"
  | "warming"
  | "loading_index"
  | "loading_live"
  | "ready"
  | "error";

export type SyncHealth = "live" | "syncing" | "paused" | "retrying";

export type AllocationPriorityMode = "quests_first" | "hideout_first";

export interface AppStoreState {
  bootPhase: BootPhase;
  bootMessage: string;
  bootError: string | null;
  warmingState: IndexBuildStateSnapshotDto | null;
  syncHealth: SyncHealth;
  lastSyncedAt: string | null;
  route: RouteState;

  meta: QuestBoardMetaDto | null;
  tree: QuestTreeIndexResponseDto | null;
  questIndex: BuiltQuestIndex | null;

  profiles: QuestBoardProfileSummaryDto[];
  selectedProfileId: string;
  activeProfile: QuestStatusProfileDto | null;

  statusVersion: string;
  itemsVersion: string;
  hideoutVersion: string;
  skillsVersion: string;
  achievementsVersion: string;

  traderStatusById: Map<string, QuestStatusTraderInfoDto>;
  statusMaps: LiveStatusMaps;
  repeatableQuests: RepeatableQuestDto[];
  inventoryStacks: RequiredItemInventoryStackDto[];
  categoryCounts: Record<string, RequiredItemCategoryCountDto>;
  loadout: PmcLoadoutSnapshotDto | null;
  ownedKeys: OwnedKeyStatusDto[];
  recapEvents: PostRaidRecapEvent[];
  unreadRecapCount: number;
  dismissedQuestRaidSignature: string | null;
  hideoutProgress: HideoutProgressResponseDto | null;
  skillGroups: SkillProgressGroupDto[];
  achievementsProgress: AchievementProgressResponseDto | null;
  raidPrepPinnedOnly: boolean;

  pinnedQuestIds: Set<string>;
  pinnedHideoutTargets: Set<string>;
  pinnedCraftIds: Set<string>;
  questNotes: Record<string, string>;
  allocationPriority: AllocationPriorityMode;
  includeRepeatablesInItems: boolean;

  questVisibility: QuestVisibilitySettingsDto | null;
  localeSettings: LocaleSettingsResponseDto | null;
  rebuildState: IndexBuildStateSnapshotDto | null;
  isUpdatingSettings: boolean;
}

const MAX_RECAP_FEED_EVENTS = 40;
const MAX_PINS_PER_PROFILE = 500;
const MAX_NOTE_LENGTH = 1000;
const POLL_INTERVAL_MS = 3500;
const WARMING_RETRY_MS = 2000;

function readStoredRecapBaseline(profileId: string): ProfileRecapBaseline | null {
  if (!profileId || typeof window === "undefined") return null;
  try {
    const raw = window.localStorage.getItem(`${RECAP_BASELINE_PREFIX}${profileId}`);
    if (!raw) return null;
    const parsed = JSON.parse(raw) as Partial<ProfileRecapBaseline>;
    if (
      parsed &&
      parsed.version === 1 &&
      parsed.profileId === profileId &&
      parsed.questStatuses &&
      typeof parsed.questStatuses === "object" &&
      parsed.objectiveProgress &&
      typeof parsed.objectiveProgress === "object" &&
      parsed.itemCounts &&
      typeof parsed.itemCounts === "object" &&
      Array.isArray(parsed.questRaidTpls)
    ) {
      const unlockedAchievementIds = Array.isArray(parsed.unlockedAchievementIds)
        ? parsed.unlockedAchievementIds.filter((id): id is string => typeof id === "string")
        : undefined;
      return {
        ...(parsed as ProfileRecapBaseline),
        ...(unlockedAchievementIds !== undefined ? { unlockedAchievementIds } : {}),
      };
    }
    return null;
  } catch {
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
  try {
    const raw = window.localStorage.getItem(`${RECAP_FEED_PREFIX}${profileId}`);
    if (!raw) return [];
    const parsed = JSON.parse(raw) as unknown;
    if (!Array.isArray(parsed)) return [];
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

function normalizePinList(questIds: readonly string[] | null | undefined): string[] {
  if (!questIds || questIds.length === 0) return [];
  const seen = new Set<string>();
  const normalized: string[] = [];
  for (const raw of questIds) {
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

function readLocalStringPins(prefix: string, profileId: string): string[] {
  if (!profileId || typeof window === "undefined") return [];
  try {
    const raw = window.localStorage.getItem(`${prefix}${profileId}`);
    if (!raw) return [];
    const parsed = JSON.parse(raw) as unknown;
    return Array.isArray(parsed) ? normalizePinList(parsed as string[]) : [];
  } catch {
    return [];
  }
}

function writeLocalStringPins(prefix: string, profileId: string, pins: readonly string[]): void {
  if (!profileId || typeof window === "undefined") return;
  try {
    window.localStorage.setItem(`${prefix}${profileId}`, JSON.stringify(normalizePinList(pins)));
  } catch {
    // Ignore storage write errors
  }
}

function readLocalPins(profileId: string): string[] {
  return readLocalStringPins(PINS_STORAGE_PREFIX, profileId);
}

function writeLocalPins(profileId: string, pins: readonly string[]): void {
  writeLocalStringPins(PINS_STORAGE_PREFIX, profileId, pins);
}

function readLocalCraftPins(profileId: string): string[] {
  return readLocalStringPins(CRAFT_PINS_STORAGE_PREFIX, profileId);
}

function writeLocalCraftPins(profileId: string, pins: readonly string[]): void {
  writeLocalStringPins(CRAFT_PINS_STORAGE_PREFIX, profileId, pins);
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

function resolvePinMerge(
  serverPins: readonly string[],
  localPins: readonly string[],
  writeLocal: (pins: readonly string[]) => void
): { nextSet: Set<string>; seedToServer?: string[] } {
  if (serverPins.length > 0) {
    writeLocal(serverPins);
    return { nextSet: new Set(serverPins) };
  }
  if (localPins.length > 0) {
    return { nextSet: new Set(localPins), seedToServer: [...localPins] };
  }
  writeLocal([]);
  return { nextSet: new Set() };
}

function normalizeHideoutPinList(targets: readonly string[] | null | undefined): string[] {
  if (!targets || targets.length === 0) return [];
  const seen = new Set<string>();
  const normalized: string[] = [];
  for (const raw of targets) {
    if (typeof raw !== "string") continue;
    const parsed = parseHideoutPinKey(raw);
    if (!parsed) continue;
    const canonical = makeHideoutPinKey(parsed.areaType, parsed.level);
    if (seen.has(canonical)) continue;
    seen.add(canonical);
    normalized.push(canonical);
    if (normalized.length >= MAX_PINS_PER_PROFILE) break;
  }
  return normalized;
}

function readLocalHideoutPins(profileId: string): string[] {
  if (!profileId || typeof window === "undefined") return [];
  try {
    const raw = window.localStorage.getItem(`${HIDEOUT_PINS_STORAGE_PREFIX}${profileId}`);
    if (!raw) return [];
    const parsed = JSON.parse(raw) as unknown;
    return Array.isArray(parsed) ? normalizeHideoutPinList(parsed as string[]) : [];
  } catch {
    return [];
  }
}

function writeLocalHideoutPins(profileId: string, targets: readonly string[]): void {
  if (!profileId || typeof window === "undefined") return;
  try {
    window.localStorage.setItem(
      `${HIDEOUT_PINS_STORAGE_PREFIX}${profileId}`,
      JSON.stringify(normalizeHideoutPinList(targets))
    );
  } catch {
    // Ignore storage write errors
  }
}

function readStoredAllocPriority(): AllocationPriorityMode {
  if (typeof window === "undefined") return "quests_first";
  try {
    const raw = window.localStorage.getItem(ALLOC_PRIORITY_KEY);
    return raw === "hideout_first" ? "hideout_first" : "quests_first";
  } catch {
    return "quests_first";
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

function normalizeQuestNotesMap(
  source: Record<string, string> | null | undefined
): Record<string, string> {
  if (!source || typeof source !== "object") return {};
  const result: Record<string, string> = {};
  let count = 0;
  for (const [rawQuestId, rawNote] of Object.entries(source)) {
    const questId = rawQuestId.trim();
    if (!questId || typeof rawNote !== "string") continue;
    const trimmed = rawNote.trim().slice(0, MAX_NOTE_LENGTH);
    if (!trimmed) continue;
    result[questId] = trimmed;
    count++;
    if (count >= MAX_PINS_PER_PROFILE) break;
  }
  return result;
}

function readLocalNotes(profileId: string): Record<string, string> {
  if (!profileId || typeof window === "undefined") return {};
  try {
    const raw = window.localStorage.getItem(`${NOTES_STORAGE_PREFIX}${profileId}`);
    if (!raw) return {};
    const parsed = JSON.parse(raw) as unknown;
    return parsed && typeof parsed === "object" && !Array.isArray(parsed)
      ? normalizeQuestNotesMap(parsed as Record<string, string>)
      : {};
  } catch {
    return {};
  }
}

function writeLocalNotes(profileId: string, notes: Record<string, string>): void {
  if (!profileId || typeof window === "undefined") return;
  try {
    window.localStorage.setItem(
      `${NOTES_STORAGE_PREFIX}${profileId}`,
      JSON.stringify(normalizeQuestNotesMap(notes))
    );
  } catch {
    // Ignore storage write errors
  }
}

function readCachedIndex(indexVersion: string): QuestTreeIndexResponseDto | null {
  if (!indexVersion) return null;
  try {
    const raw = window.sessionStorage.getItem(`${INDEX_CACHE_PREFIX}${indexVersion}`);
    if (!raw) return null;
    const parsed = JSON.parse(raw) as QuestTreeIndexResponseDto;
    if (parsed && parsed.indexVersion === indexVersion && Array.isArray(parsed.traders)) {
      return parsed;
    }
  } catch {
    // Ignore storage read/parse errors
  }
  return null;
}

function writeCachedIndex(indexVersion: string, tree: QuestTreeIndexResponseDto): void {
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

class AppStore {
  private state: AppStoreState;
  private listeners = new Set<() => void>();
  private pollTimer: number | null = null;
  private rebuildTimer: number | null = null;
  private started = false;
  private isPollingInFlight = false;
  private isRefreshingIndex = false;
  private lastPollTimeMs = 0;
  private pinMutationSeq = 0;
  private noteMutationSeq = 0;

  constructor() {
    this.state = {
      bootPhase: "connecting",
      bootMessage: "Connecting to SPT Quest Tracker…",
      bootError: null,
      warmingState: null,
      syncHealth: "syncing",
      lastSyncedAt: null,
      route:
        typeof window !== "undefined"
          ? parseRouteFromLocation()
          : {
              view: "dashboard",
              trader: null,
              map: null,
              quest: null,
              focus: null,
              tab: "overview",
              mode: "trader",
            },
      meta: null,
      tree: null,
      questIndex: null,
      profiles: [],
      selectedProfileId: "",
      activeProfile: null,
      statusVersion: "",
      itemsVersion: "",
      hideoutVersion: "",
      skillsVersion: "",
      achievementsVersion: "",
      traderStatusById: new Map(),
      statusMaps: buildLiveStatusMaps([]),
      repeatableQuests: [],
      inventoryStacks: [],
      categoryCounts: {},
      loadout: null,
      ownedKeys: [],
      recapEvents: [],
      unreadRecapCount: 0,
      dismissedQuestRaidSignature: null,
      hideoutProgress: null,
      skillGroups: [],
      achievementsProgress: null,
      raidPrepPinnedOnly: false,
      pinnedQuestIds: new Set(),
      pinnedHideoutTargets: new Set(),
      pinnedCraftIds: new Set(),
      questNotes: {},
      allocationPriority: readStoredAllocPriority(),
      includeRepeatablesInItems: readStoredIncludeRepeatables(),
      questVisibility: null,
      localeSettings: null,
      rebuildState: null,
      isUpdatingSettings: false,
    };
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
    this.state = { ...this.state, ...patch };
    for (const listener of this.listeners) {
      listener();
    }
  }

  start(): void {
    if (this.started || typeof window === "undefined") {
      return;
    }
    this.started = true;

    window.addEventListener("popstate", this.handlePopState);
    document.addEventListener("visibilitychange", this.handleVisibilityChange);
    window.addEventListener("focus", this.handleWindowFocus);

    void this.bootstrap();
  }

  destroy(): void {
    if (!this.started || typeof window === "undefined") {
      return;
    }
    this.started = false;
    window.removeEventListener("popstate", this.handlePopState);
    document.removeEventListener("visibilitychange", this.handleVisibilityChange);
    window.removeEventListener("focus", this.handleWindowFocus);
    this.clearPollTimer();
    this.clearRebuildTimer();
  }

  private handlePopState = (): void => {
    this.setState({ route: parseRouteFromLocation() });
  };

  private handleVisibilityChange = (): void => {
    if (document.visibilityState === "hidden") {
      this.clearPollTimer();
      if (this.state.bootPhase === "ready") {
        this.setState({ syncHealth: "paused" });
      }
    } else {
      if (this.state.bootPhase === "ready") {
        void this.pollTick(true);
      } else if (this.state.bootPhase === "warming") {
        void this.bootstrap();
      }
    }
  };

  private handleWindowFocus = (): void => {
    if (document.visibilityState !== "visible") return;
    if (this.state.bootPhase === "ready" && Date.now() - this.lastPollTimeMs >= 1000) {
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
    this.pollTimer = window.setTimeout(() => {
      void this.pollTick(false);
    }, delayMs);
  }

  private ensureDefaultRouteSelections(questIndex: BuiltQuestIndex): void {
    const route = this.state.route;
    let changed = false;
    let nextTrader = route.trader;
    let nextMap = route.map;

    if (nextTrader && !questIndex.traderById.has(nextTrader)) {
      nextTrader = null;
      changed = true;
    }
    if (!nextTrader && questIndex.traders.length > 0) {
      nextTrader = questIndex.traders[0].traderId;
      changed = true;
    }

    if (nextMap && !questIndex.mapById.has(nextMap)) {
      nextMap = null;
      changed = true;
    }
    if (!nextMap) {
      const firstRaidMap =
        questIndex.maps.find((m) => !m.isSynthetic) ?? questIndex.maps[0] ?? null;
      if (firstRaidMap) {
        nextMap = firstRaidMap.mapId;
        changed = true;
      }
    }

    if (changed) {
      const nextRoute = { ...route, trader: nextTrader, map: nextMap };
      pushRoute(nextRoute, { replace: true });
      this.setState({ route: nextRoute });
    }
  }

  async bootstrap(): Promise<void> {
    this.clearPollTimer();
    this.setState({
      bootPhase: "connecting",
      bootMessage: "Connecting to SPT server & loading metadata…",
      bootError: null,
      warmingState: null,
    });

    try {
      const [meta, profilesRes] = await Promise.all([fetchMeta(), fetchProfiles()]);

      if (meta.indexState?.state === "Building" && !meta.indexVersion) {
        this.setState({
          bootPhase: "warming",
          bootMessage: "SPT quest index is building…",
          warmingState: meta.indexState,
          meta,
        });
        this.scheduleWarmRetry();
        return;
      }

      const selectedProfileId =
        profilesRes.selectedProfileId || profilesRes.profiles[0]?.profileId || "";

      this.setState({
        meta,
        profiles: profilesRes.profiles ?? [],
        selectedProfileId,
        pinnedQuestIds: new Set(readLocalPins(selectedProfileId)),
        pinnedHideoutTargets: new Set(readLocalHideoutPins(selectedProfileId)),
        pinnedCraftIds: new Set(readLocalCraftPins(selectedProfileId)),
        recapEvents: readStoredRecapFeed(selectedProfileId),
        unreadRecapCount: 0,
        dismissedQuestRaidSignature: null,
        rebuildState: meta.indexState ?? null,
        bootPhase: "loading_index",
        bootMessage: `Loading quest catalog (${meta.indexVersion || "current"})…`,
      });

      const tree = await this.loadTreeWithCache(meta.indexVersion);
      const questIndex = buildQuestIndex(tree, meta);

      this.setState({
        tree,
        questIndex,
        bootPhase: "loading_live",
        bootMessage: "Syncing live profile status, stash, hideout, and skills…",
      });

      this.ensureDefaultRouteSelections(questIndex);

      await this.fetchAllLiveData(selectedProfileId, true);

      this.setState({
        bootPhase: "ready",
        bootMessage: "Ready",
        bootError: null,
        syncHealth: document.visibilityState === "hidden" ? "paused" : "live",
        lastSyncedAt: new Date().toISOString(),
      });

      this.scheduleNextPoll();
    } catch (err) {
      if (err instanceof ApiError && err.isWarmingUp) {
        this.setState({
          bootPhase: "warming",
          bootMessage: "SPT database is still warming up. Retrying automatically…",
          bootError: err.message,
          warmingState: err.indexState ?? null,
        });
        this.scheduleWarmRetry();
        return;
      }

      this.setState({
        bootPhase: "error",
        bootMessage: "Failed to initialize Quest Tracker",
        bootError: err instanceof Error ? err.message : "Unknown network error",
      });
    }
  }

  private scheduleWarmRetry(): void {
    this.clearPollTimer();
    if (!this.started || document.visibilityState === "hidden") {
      return;
    }
    this.pollTimer = window.setTimeout(() => {
      void this.bootstrap();
    }, WARMING_RETRY_MS);
  }

  private async loadTreeWithCache(indexVersion: string): Promise<QuestTreeIndexResponseDto> {
    const cached = readCachedIndex(indexVersion);
    if (cached) {
      return cached;
    }
    const fresh = await fetchIndexTree();
    writeCachedIndex(fresh.indexVersion || indexVersion, fresh);
    return fresh;
  }

  private async fetchAllLiveData(profileId: string, includeSettings: boolean): Promise<void> {
    const pid = profileId || undefined;
    const pinSeqAtStart = this.pinMutationSeq;
    const noteSeqAtStart = this.noteMutationSeq;
    const [
      statusRes,
      itemsRes,
      hideoutRes,
      skillsRes,
      achievementsRes,
      visibilityRes,
      localeRes,
      pinsRes,
      notesRes,
    ] = await Promise.all([
      fetchStatus(pid),
      fetchItems(pid).catch(() => null),
      fetchHideout(pid).catch(() => null),
      fetchSkills(pid).catch(() => null),
      fetchAchievements(pid).catch(() => null),
      includeSettings ? fetchQuestVisibility().catch(() => null) : Promise.resolve(null),
      includeSettings ? fetchLocaleSettings().catch(() => null) : Promise.resolve(null),
      fetchPinnedQuests(pid).catch(() => null),
      fetchQuestNotes(pid).catch(() => null),
    ]);

    const patch: Partial<AppStoreState> = {};

    if (statusRes && !("unchanged" in statusRes && statusRes.unchanged)) {
      const fullStatus = statusRes as Exclude<typeof statusRes, { unchanged: boolean }>;
      const traderStatusById = new Map<string, QuestStatusTraderInfoDto>();
      for (const t of fullStatus.traders ?? []) {
        if (t.traderId) traderStatusById.set(t.traderId, t);
      }
      patch.statusVersion = fullStatus.statusVersion;
      patch.activeProfile = fullStatus.profile;
      patch.traderStatusById = traderStatusById;
      patch.statusMaps = buildLiveStatusMaps(fullStatus.quests);
      patch.repeatableQuests = fullStatus.repeatableQuests ?? [];
    }

    if (itemsRes && !("unchanged" in itemsRes && itemsRes.unchanged)) {
      const fullItems = itemsRes as Exclude<typeof itemsRes, { unchanged: boolean }>;
      patch.itemsVersion = fullItems.itemsVersion;
      patch.inventoryStacks = fullItems.items ?? [];
      patch.categoryCounts = fullItems.categoryCounts ?? {};
      patch.loadout = fullItems.loadout ?? null;
      patch.ownedKeys = fullItems.ownedKeys ?? [];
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

    if (visibilityRes) {
      patch.questVisibility = visibilityRes;
    }

    if (localeRes) {
      patch.localeSettings = localeRes;
    }

    const effectiveProfileId =
      patch.activeProfile?.profileId ||
      pinsRes?.profileId ||
      profileId ||
      this.state.selectedProfileId;
    const sameProfile =
      !profileId || !this.state.selectedProfileId || this.state.selectedProfileId === profileId;
    const profileSwitched = Boolean(
      effectiveProfileId && effectiveProfileId !== this.state.selectedProfileId
    );

    if (effectiveProfileId && sameProfile && this.pinMutationSeq === pinSeqAtStart) {
      this.applyHydratedPinsToPatch(effectiveProfileId, pinsRes, patch);
    }

    if (effectiveProfileId && sameProfile && this.noteMutationSeq === noteSeqAtStart) {
      this.applyHydratedNotesToPatch(effectiveProfileId, notesRes, patch);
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
      patch.dismissedQuestRaidSignature = null;
    }

    const questIndex = this.state.questIndex;
    const mergedProfile = patch.activeProfile ?? this.state.activeProfile;
    const hasStatusReady = Boolean(
      (patch.statusVersion ?? this.state.statusVersion) && mergedProfile
    );
    const hasItemsReady = Boolean(itemsRes && !("unchanged" in itemsRes && itemsRes.unchanged));
    if (effectiveProfileId && questIndex && mergedProfile && hasStatusReady && hasItemsReady) {
      this.applyRecapDiffToPatch({
        profile: { ...mergedProfile, profileId: effectiveProfileId },
        questIndex,
        indexVersion: this.state.meta?.indexVersion ?? questIndex.indexVersion,
        statusMaps: patch.statusMaps ?? this.state.statusMaps,
        repeatableQuests: patch.repeatableQuests ?? this.state.repeatableQuests,
        inventoryStacks: patch.inventoryStacks ?? this.state.inventoryStacks,
        loadout: patch.loadout !== undefined ? patch.loadout : this.state.loadout,
        hideoutProgress: patch.hideoutProgress ?? this.state.hideoutProgress,
        achievementsProgress: patch.achievementsProgress ?? this.state.achievementsProgress,
        baseFeed,
        baseUnreadCount,
        patch,
      });
    }

    this.setState(patch);
  }

  private applyHydratedPinsToPatch(
    profileId: string,
    pinsRes: {
      ok?: boolean;
      pinnedQuestIds?: readonly string[];
      pinnedHideoutTargets?: readonly string[];
      pinnedCraftIds?: readonly string[];
    } | null,
    patch: Partial<AppStoreState>
  ): void {
    const localPins = readLocalPins(profileId);
    const localHideoutPins = readLocalHideoutPins(profileId);
    const localCraftPins = readLocalCraftPins(profileId);

    if (pinsRes?.ok) {
      const questMerge = resolvePinMerge(
        normalizePinList(pinsRes.pinnedQuestIds),
        localPins,
        (pins) => writeLocalPins(profileId, pins)
      );
      const hideoutMerge = resolvePinMerge(
        normalizeHideoutPinList(pinsRes.pinnedHideoutTargets),
        localHideoutPins,
        (pins) => writeLocalHideoutPins(profileId, pins)
      );
      const craftMerge = resolvePinMerge(
        normalizePinList(pinsRes.pinnedCraftIds ?? []),
        localCraftPins,
        (pins) => writeLocalCraftPins(profileId, pins)
      );

      patch.pinnedQuestIds = questMerge.nextSet;
      patch.pinnedHideoutTargets = hideoutMerge.nextSet;
      patch.pinnedCraftIds = craftMerge.nextSet;

      if (
        questMerge.seedToServer !== undefined ||
        hideoutMerge.seedToServer !== undefined ||
        craftMerge.seedToServer !== undefined
      ) {
        void updatePins({
          profileId,
          pinnedQuestIds: questMerge.seedToServer,
          pinnedHideoutTargets: hideoutMerge.seedToServer,
          pinnedCraftIds: craftMerge.seedToServer,
        }).catch(() => null);
      }
    } else {
      patch.pinnedQuestIds = new Set(localPins);
      patch.pinnedHideoutTargets = new Set(localHideoutPins);
      patch.pinnedCraftIds = new Set(localCraftPins);
    }
  }

  private applyHydratedNotesToPatch(
    profileId: string,
    notesRes: { ok?: boolean; notes?: Record<string, string> } | null,
    patch: Partial<AppStoreState>
  ): void {
    const localNotes = readLocalNotes(profileId);
    if (notesRes?.ok) {
      const serverNotes = normalizeQuestNotesMap(notesRes.notes);
      if (Object.keys(serverNotes).length > 0) {
        writeLocalNotes(profileId, serverNotes);
        patch.questNotes = serverNotes;
      } else if (Object.keys(localNotes).length > 0) {
        patch.questNotes = localNotes;
        void apiReplaceQuestNotes(localNotes, profileId).catch(() => null);
      } else {
        writeLocalNotes(profileId, {});
        patch.questNotes = {};
      }
    } else {
      patch.questNotes = localNotes;
    }
  }

  private applyRecapDiffToPatch(params: {
    profile: QuestStatusProfileDto;
    questIndex: BuiltQuestIndex;
    indexVersion: string;
    statusMaps: LiveStatusMaps;
    repeatableQuests: readonly RepeatableQuestDto[];
    inventoryStacks: readonly RequiredItemInventoryStackDto[];
    loadout: PmcLoadoutSnapshotDto | null;
    hideoutProgress: HideoutProgressResponseDto | null;
    achievementsProgress: AchievementProgressResponseDto | null;
    baseFeed: readonly PostRaidRecapEvent[];
    baseUnreadCount: number;
    patch: Partial<AppStoreState>;
  }): void {
    const profileId = params.profile.profileId;
    if (!profileId) return;

    const nextBaseline = buildRecapBaseline({
      profileId,
      indexVersion: params.indexVersion || params.questIndex.indexVersion,
      level: params.profile.level ?? 0,
      experience: params.profile.experience ?? 0,
      questIndex: params.questIndex,
      statusMaps: params.statusMaps,
      repeatableQuests: params.repeatableQuests,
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

    const itemLabelsByTpl = buildItemLabelsByTpl(params.questIndex, {
      repeatableQuests: params.repeatableQuests,
      loadout: params.loadout,
      hideoutProgress: params.hideoutProgress,
    });

    const newEvents = diffRecapBaselines(
      prevBaseline,
      nextBaseline,
      params.questIndex,
      params.statusMaps,
      params.repeatableQuests,
      itemLabelsByTpl,
      params.hideoutProgress,
      params.achievementsProgress
    );

    writeStoredRecapBaseline(profileId, nextBaseline);
    if (newEvents.length > 0) {
      const mergedFeed = [...newEvents, ...params.baseFeed].slice(0, MAX_RECAP_FEED_EVENTS);
      writeStoredRecapFeed(profileId, mergedFeed);
      params.patch.recapEvents = mergedFeed;
      params.patch.unreadRecapCount = params.baseUnreadCount + newEvents.length;
    }
  }

  private async refreshIndexOnly(): Promise<void> {
    if (this.isRefreshingIndex) return;
    this.isRefreshingIndex = true;
    try {
      const meta = await fetchMeta();
      const tree = await this.loadTreeWithCache(meta.indexVersion);
      const questIndex = buildQuestIndex(tree, meta);
      this.setState({
        meta,
        tree,
        questIndex,
        rebuildState: meta.indexState ?? null,
      });
      this.ensureDefaultRouteSelections(questIndex);
    } finally {
      this.isRefreshingIndex = false;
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
    this.lastPollTimeMs = Date.now();
    if (immediate) {
      this.setState({ syncHealth: "syncing" });
    }

    try {
      const pid = this.state.selectedProfileId || undefined;
      const [statusVer, itemsVer, hideoutVer, skillsVer, achievementsVer] = await Promise.all([
        fetchStatusVersion(pid),
        fetchItemsVersion(pid).catch(() => null),
        fetchHideoutVersion(pid).catch(() => null),
        fetchSkillsVersion(pid).catch(() => null),
        fetchAchievementsVersion(pid).catch(() => null),
      ]);

      // 1. Check if indexVersion changed (e.g. rebuild or visibility/locale toggle completed)
      const currentIdxVer = this.state.meta?.indexVersion ?? "";
      if (statusVer.indexVersion && statusVer.indexVersion !== currentIdxVer) {
        await this.refreshIndexOnly();
        const [visRes, locRes] = await Promise.all([
          fetchQuestVisibility().catch(() => null),
          fetchLocaleSettings().catch(() => null),
        ]);
        const settingsPatch: Partial<AppStoreState> = {};
        if (visRes) settingsPatch.questVisibility = visRes;
        if (locRes) settingsPatch.localeSettings = locRes;
        if (Object.keys(settingsPatch).length > 0) {
          this.setState(settingsPatch);
        }
      }

      const patch: Partial<AppStoreState> = {};
      const fetches: Promise<void>[] = [];

      // 2. Fetch status ONLY if version hash or profile changed
      const profileChanged = Boolean(
        statusVer.profile?.profileId &&
          this.state.activeProfile?.profileId &&
          statusVer.profile.profileId !== this.state.activeProfile.profileId
      );

      if (profileChanged) {
        patch.loadout = null;
        patch.ownedKeys = [];
        patch.inventoryStacks = [];
        patch.categoryCounts = {};
        patch.itemsVersion = "";
        patch.hideoutVersion = "";
        patch.achievementsVersion = "";
        patch.achievementsProgress = null;
      }

      const pinSeqAtStart = this.pinMutationSeq;
      const noteSeqAtStart = this.noteMutationSeq;
      let switchedPinsRes: Awaited<ReturnType<typeof fetchPinnedQuests>> | null = null;
      let switchedNotesRes: Awaited<ReturnType<typeof fetchQuestNotes>> | null = null;
      if (profileChanged && statusVer.profile?.profileId) {
        fetches.push(
          fetchPinnedQuests(statusVer.profile.profileId)
            .then((res) => {
              switchedPinsRes = res;
            })
            .catch(() => {})
        );
        fetches.push(
          fetchQuestNotes(statusVer.profile.profileId)
            .then((res) => {
              switchedNotesRes = res;
            })
            .catch(() => {})
        );
      }

      if (statusVer.statusVersion !== this.state.statusVersion || profileChanged) {
        fetches.push(
          fetchStatus(pid, profileChanged ? undefined : this.state.statusVersion).then((res) => {
            if ("unchanged" in res && res.unchanged) return;
            const full = res as Exclude<typeof res, { unchanged: boolean }>;
            const traderStatusById = new Map<string, QuestStatusTraderInfoDto>();
            for (const t of full.traders ?? []) {
              if (t.traderId) traderStatusById.set(t.traderId, t);
            }
            patch.statusVersion = full.statusVersion;
            patch.activeProfile = full.profile;
            patch.traderStatusById = traderStatusById;
            patch.statusMaps = buildLiveStatusMaps(full.quests);
            patch.repeatableQuests = full.repeatableQuests ?? [];
            if (profileChanged && full.profile?.profileId) {
              patch.selectedProfileId = full.profile.profileId;
              patch.pinnedQuestIds = new Set(readLocalPins(full.profile.profileId));
              patch.pinnedHideoutTargets = new Set(readLocalHideoutPins(full.profile.profileId));
              patch.pinnedCraftIds = new Set(readLocalCraftPins(full.profile.profileId));
              patch.questNotes = readLocalNotes(full.profile.profileId);
              patch.recapEvents = readStoredRecapFeed(full.profile.profileId);
              patch.unreadRecapCount = 0;
              patch.dismissedQuestRaidSignature = null;
            }
          })
        );
      }

      // 3. Fetch items ONLY if version hash or profile changed
      if (itemsVer && (itemsVer.itemsVersion !== this.state.itemsVersion || profileChanged)) {
        fetches.push(
          fetchItems(pid, profileChanged ? undefined : this.state.itemsVersion).then((res) => {
            if ("unchanged" in res && res.unchanged) return;
            const full = res as Exclude<typeof res, { unchanged: boolean }>;
            patch.itemsVersion = full.itemsVersion;
            patch.inventoryStacks = full.items ?? [];
            patch.categoryCounts = full.categoryCounts ?? {};
            patch.loadout = full.loadout ?? null;
            patch.ownedKeys = full.ownedKeys ?? [];
          })
        );
      }

      // 4. Fetch hideout ONLY if version hash or profile changed
      if (
        hideoutVer &&
        (hideoutVer.hideoutVersion !== this.state.hideoutVersion || profileChanged)
      ) {
        fetches.push(
          fetchHideout(pid, profileChanged ? undefined : this.state.hideoutVersion).then((res) => {
            if ("unchanged" in res && res.unchanged) return;
            const full = res as Exclude<typeof res, { unchanged: boolean }>;
            patch.hideoutVersion = full.hideoutVersion;
            patch.hideoutProgress = full;
          })
        );
      }

      // 5. Fetch skills ONLY if version hash changed
      if (skillsVer && skillsVer.skillsVersion !== this.state.skillsVersion) {
        fetches.push(
          fetchSkills(pid, this.state.skillsVersion).then((res) => {
            if ("unchanged" in res && res.unchanged) return;
            const full = res as Exclude<typeof res, { unchanged: boolean }>;
            patch.skillsVersion = full.skillsVersion;
            patch.skillGroups = full.groups ?? [];
          })
        );
      }

      // 6. Fetch achievements ONLY if version hash or profile changed
      if (
        achievementsVer &&
        (achievementsVer.achievementsVersion !== this.state.achievementsVersion || profileChanged)
      ) {
        fetches.push(
          fetchAchievements(pid, profileChanged ? undefined : this.state.achievementsVersion)
            .then((res) => {
              if ("unchanged" in res && res.unchanged) return;
              const full = res as Exclude<typeof res, { unchanged: boolean }>;
              patch.achievementsVersion = full.achievementsVersion;
              patch.achievementsProgress = full;
            })
            .catch(() => {})
        );
      }

      if (fetches.length > 0) {
        await Promise.all(fetches);
      }

      if (
        profileChanged &&
        patch.selectedProfileId &&
        switchedPinsRes &&
        this.pinMutationSeq === pinSeqAtStart
      ) {
        this.applyHydratedPinsToPatch(patch.selectedProfileId, switchedPinsRes, patch);
      }

      if (
        profileChanged &&
        patch.selectedProfileId &&
        switchedNotesRes &&
        this.noteMutationSeq === noteSeqAtStart
      ) {
        this.applyHydratedNotesToPatch(patch.selectedProfileId, switchedNotesRes, patch);
      }

      const questIndex = this.state.questIndex;
      const statusUpdated = Boolean(patch.statusVersion);
      const itemsUpdated = Boolean(patch.itemsVersion);
      const hideoutUpdated = Boolean(patch.hideoutVersion);
      const achievementsUpdated = Boolean(patch.achievementsVersion);
      const mergedProfile = patch.activeProfile ?? this.state.activeProfile;
      const mergedStatusVersion = patch.statusVersion ?? this.state.statusVersion;
      const mergedItemsVersion = patch.itemsVersion ?? this.state.itemsVersion;

      if (
        !profileChanged &&
        (statusUpdated || itemsUpdated || hideoutUpdated || achievementsUpdated) &&
        questIndex &&
        mergedProfile?.profileId &&
        mergedStatusVersion &&
        mergedItemsVersion
      ) {
        this.applyRecapDiffToPatch({
          profile: mergedProfile,
          questIndex,
          indexVersion: this.state.meta?.indexVersion ?? questIndex.indexVersion,
          statusMaps: patch.statusMaps ?? this.state.statusMaps,
          repeatableQuests: patch.repeatableQuests ?? this.state.repeatableQuests,
          inventoryStacks: patch.inventoryStacks ?? this.state.inventoryStacks,
          loadout: patch.loadout !== undefined ? patch.loadout : this.state.loadout,
          hideoutProgress: patch.hideoutProgress ?? this.state.hideoutProgress,
          achievementsProgress:
            patch.achievementsProgress !== undefined
              ? patch.achievementsProgress
              : this.state.achievementsProgress,
          baseFeed: this.state.recapEvents,
          baseUnreadCount: this.state.unreadRecapCount,
          patch,
        });
      } else if (
        profileChanged &&
        statusUpdated &&
        itemsUpdated &&
        questIndex &&
        mergedProfile?.profileId
      ) {
        this.applyRecapDiffToPatch({
          profile: mergedProfile,
          questIndex,
          indexVersion: this.state.meta?.indexVersion ?? questIndex.indexVersion,
          statusMaps: patch.statusMaps ?? this.state.statusMaps,
          repeatableQuests: patch.repeatableQuests ?? this.state.repeatableQuests,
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

      this.setState({
        ...patch,
        syncHealth: "live",
        lastSyncedAt: new Date().toISOString(),
      });
      this.scheduleNextPoll(POLL_INTERVAL_MS);
    } catch {
      this.setState({ syncHealth: "retrying" });
      this.scheduleNextPoll(5000);
    } finally {
      this.isPollingInFlight = false;
    }
  }

  // -------------------------------------------------------------------------
  // Navigation & Actions
  // -------------------------------------------------------------------------

  navigate(patch: Partial<RouteState>, options: { replace?: boolean } = {}): void {
    const nextRoute: RouteState = {
      ...this.state.route,
      ...patch,
    };
    pushRoute(nextRoute, options);
    this.setState({ route: nextRoute });
  }

  setView(view: AppView): void {
    this.navigate({ view });
  }

  setDashboardTab(tab: DashboardTab): void {
    this.navigate({ view: "dashboard", tab });
  }

  setProgressTab(tab: DashboardTab): void {
    this.setDashboardTab(tab);
  }

  setTasksMode(mode: TasksMode): void {
    this.navigate({ view: "tasks", mode });
  }

  setRaidPrepPinnedOnly(pinnedOnly: boolean): void {
    this.setState({ raidPrepPinnedOnly: Boolean(pinnedOnly) });
  }

  openRaidPrepForMap(mapId: string, options?: { pinnedOnly?: boolean }): void {
    const nextRoute: RouteState = {
      ...this.state.route,
      view: "dashboard",
      tab: "overview",
      map: mapId,
    };
    pushRoute(nextRoute);
    if (options?.pinnedOnly !== undefined) {
      this.setState({
        raidPrepPinnedOnly: Boolean(options.pinnedOnly),
        route: nextRoute,
      });
    } else {
      this.setState({ route: nextRoute });
    }
  }

  selectTrader(traderId: string): void {
    this.navigate({ trader: traderId });
  }

  selectMap(mapId: string): void {
    this.navigate({ map: mapId });
  }

  openQuestDrawer(questId: string): void {
    this.navigate({ quest: questId });
  }

  closeQuestDrawer(): void {
    if (!this.state.route.quest) return;
    this.navigate({ quest: null });
  }

  showQuestInTraderTree(questId: string): void {
    const quest = this.state.questIndex?.questById.get(questId);
    this.navigate({
      view: "tree",
      trader: quest?.traderId ?? this.state.route.trader,
      focus: null,
      quest: questId,
    });
  }

  focusQuestPath(questId: string): void {
    this.navigate({
      view: "tree",
      focus: questId,
    });
  }

  togglePinnedQuest(questId: string): void {
    const trimmed = questId.trim();
    if (!trimmed) return;

    this.pinMutationSeq++;
    const nextList = toggleStringInPinList(this.state.pinnedQuestIds, trimmed);
    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    writeLocalPins(profileId, nextList);
    this.setState({ pinnedQuestIds: new Set(nextList) });

    void updatePinnedQuests(nextList, profileId || undefined).catch(() => null);
  }

  clearPinnedQuests(): void {
    if (this.state.pinnedQuestIds.size === 0) return;

    this.pinMutationSeq++;
    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    writeLocalPins(profileId, []);
    this.setState({ pinnedQuestIds: new Set() });

    void updatePinnedQuests([], profileId || undefined).catch(() => null);
  }

  togglePinHideout(areaType: number, level: number): void {
    if (!Number.isInteger(areaType) || areaType < 0 || !Number.isInteger(level) || level < 1) {
      return;
    }

    const key = makeHideoutPinKey(areaType, level);
    this.pinMutationSeq++;
    const next = new Set(this.state.pinnedHideoutTargets);
    if (next.has(key)) {
      next.delete(key);
    } else {
      next.add(key);
    }

    const nextList = normalizeHideoutPinList(Array.from(next));
    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    writeLocalHideoutPins(profileId, nextList);
    this.setState({ pinnedHideoutTargets: new Set(nextList) });

    void updatePins({
      pinnedHideoutTargets: nextList,
      profileId: profileId || undefined,
    }).catch(() => null);
  }

  pinHideoutTargets(keys: readonly string[]): void {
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

    this.pinMutationSeq++;
    const nextList = normalizeHideoutPinList(Array.from(next));
    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    writeLocalHideoutPins(profileId, nextList);
    this.setState({ pinnedHideoutTargets: new Set(nextList) });

    void updatePins({
      pinnedHideoutTargets: nextList,
      profileId: profileId || undefined,
    }).catch(() => null);
  }

  clearPinnedHideoutTargets(): void {
    if (this.state.pinnedHideoutTargets.size === 0) return;

    this.pinMutationSeq++;
    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    writeLocalHideoutPins(profileId, []);
    this.setState({ pinnedHideoutTargets: new Set() });

    void updatePins({
      pinnedHideoutTargets: [],
      profileId: profileId || undefined,
    }).catch(() => null);
  }

  togglePinCraft(recipeId: string): void {
    const trimmed = recipeId.trim();
    if (!trimmed) return;

    this.pinMutationSeq++;
    const nextList = toggleStringInPinList(this.state.pinnedCraftIds, trimmed);
    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    writeLocalCraftPins(profileId, nextList);
    this.setState({ pinnedCraftIds: new Set(nextList) });

    void updatePins({
      pinnedCraftIds: nextList,
      profileId: profileId || undefined,
    }).catch(() => null);
  }

  clearPinnedCrafts(): void {
    if (this.state.pinnedCraftIds.size === 0) return;

    this.pinMutationSeq++;
    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    writeLocalCraftPins(profileId, []);
    this.setState({ pinnedCraftIds: new Set() });

    void updatePins({
      pinnedCraftIds: [],
      profileId: profileId || undefined,
    }).catch(() => null);
  }

  clearAllPinsForActiveProfile(): void {
    if (
      this.state.pinnedQuestIds.size === 0 &&
      this.state.pinnedHideoutTargets.size === 0 &&
      this.state.pinnedCraftIds.size === 0
    ) {
      return;
    }

    this.pinMutationSeq++;
    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    writeLocalPins(profileId, []);
    writeLocalHideoutPins(profileId, []);
    writeLocalCraftPins(profileId, []);
    this.setState({
      pinnedQuestIds: new Set(),
      pinnedHideoutTargets: new Set(),
      pinnedCraftIds: new Set(),
    });

    void updatePins({
      pinnedQuestIds: [],
      pinnedHideoutTargets: [],
      pinnedCraftIds: [],
      profileId: profileId || undefined,
    }).catch(() => null);
  }

  setQuestNote(questId: string, note: string): void {
    const trimmedQuestId = questId.trim();
    if (!trimmedQuestId) return;

    this.noteMutationSeq++;
    const normalizedNote = note.trim().slice(0, MAX_NOTE_LENGTH);
    const nextNotes = { ...this.state.questNotes };
    if (normalizedNote) {
      nextNotes[trimmedQuestId] = normalizedNote;
    } else {
      delete nextNotes[trimmedQuestId];
    }

    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    writeLocalNotes(profileId, nextNotes);
    this.setState({ questNotes: nextNotes });

    void apiSaveQuestNote(trimmedQuestId, normalizedNote, profileId || undefined).catch(() => null);
  }

  async importSettingsBackup(payload: QuestBoardBackupPayloadV1): Promise<void> {
    const nextQuestPins = normalizePinList(payload.pins.pinnedQuestIds);
    const nextHideoutPins = normalizeHideoutPinList(payload.pins.pinnedHideoutTargets);
    const nextCraftPins = normalizePinList(payload.pins.pinnedCraftIds);

    const profileId = this.state.selectedProfileId || this.state.activeProfile?.profileId || "";
    this.pinMutationSeq++;
    writeLocalPins(profileId, nextQuestPins);
    writeLocalHideoutPins(profileId, nextHideoutPins);
    writeLocalCraftPins(profileId, nextCraftPins);

    const nextNotes =
      payload.notes !== undefined ? normalizeQuestNotesMap(payload.notes) : undefined;
    if (nextNotes !== undefined) {
      this.noteMutationSeq++;
      writeLocalNotes(profileId, nextNotes);
    }

    const nextPriority: AllocationPriorityMode =
      payload.preferences.allocationPriority === "hideout_first" ? "hideout_first" : "quests_first";
    const nextIncludeRepeatables = Boolean(payload.preferences.includeRepeatablesInItems);
    writeStoredAllocPriority(nextPriority);
    writeStoredIncludeRepeatables(nextIncludeRepeatables);

    this.setState({
      pinnedQuestIds: new Set(nextQuestPins),
      pinnedHideoutTargets: new Set(nextHideoutPins),
      pinnedCraftIds: new Set(nextCraftPins),
      allocationPriority: nextPriority,
      includeRepeatablesInItems: nextIncludeRepeatables,
      ...(nextNotes !== undefined ? { questNotes: nextNotes } : {}),
    });

    await updatePins({
      profileId: profileId || undefined,
      pinnedQuestIds: nextQuestPins,
      pinnedHideoutTargets: nextHideoutPins,
      pinnedCraftIds: nextCraftPins,
    });

    if (nextNotes !== undefined) {
      await apiReplaceQuestNotes(nextNotes, profileId || undefined);
    }

    if (payload.questVisibility && Object.keys(payload.questVisibility).length > 0) {
      await this.saveQuestVisibility(payload.questVisibility);
    }
  }

  setAllocationPriority(mode: AllocationPriorityMode): void {
    const next: AllocationPriorityMode =
      mode === "hideout_first" ? "hideout_first" : "quests_first";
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

  dismissQuestRaidWarning(signature: string): void {
    this.setState({ dismissedQuestRaidSignature: signature || null });
  }

  async selectProfile(profileId: string): Promise<void> {
    if (!profileId || profileId === this.state.selectedProfileId) return;
    this.setState({
      selectedProfileId: profileId,
      pinnedQuestIds: new Set(readLocalPins(profileId)),
      pinnedHideoutTargets: new Set(readLocalHideoutPins(profileId)),
      pinnedCraftIds: new Set(readLocalCraftPins(profileId)),
      questNotes: readLocalNotes(profileId),
      repeatableQuests: [],
      categoryCounts: {},
      loadout: null,
      ownedKeys: [],
      achievementsProgress: null,
      recapEvents: readStoredRecapFeed(profileId),
      unreadRecapCount: 0,
      dismissedQuestRaidSignature: null,
      syncHealth: "syncing",
      statusVersion: "",
      itemsVersion: "",
      hideoutVersion: "",
      skillsVersion: "",
      achievementsVersion: "",
    });

    try {
      const res = await apiSetProfile(profileId);
      const resolvedId = res.profile.profileId;
      this.setState({
        activeProfile: res.profile,
        selectedProfileId: resolvedId,
        pinnedQuestIds: new Set(readLocalPins(resolvedId)),
        pinnedHideoutTargets: new Set(readLocalHideoutPins(resolvedId)),
        pinnedCraftIds: new Set(readLocalCraftPins(resolvedId)),
        questNotes: readLocalNotes(resolvedId),
        recapEvents: readStoredRecapFeed(resolvedId),
        unreadRecapCount: 0,
        dismissedQuestRaidSignature: null,
      });
      await this.fetchAllLiveData(resolvedId, false);
      this.setState({
        syncHealth: "live",
        lastSyncedAt: new Date().toISOString(),
      });
    } catch {
      this.setState({ syncHealth: "retrying" });
    }
  }

  private async refreshAllAfterIndexRebuild(): Promise<void> {
    this.setState({
      statusVersion: "",
      itemsVersion: "",
      hideoutVersion: "",
      skillsVersion: "",
      achievementsVersion: "",
    });
    await this.refreshIndexOnly();
    await this.fetchAllLiveData(this.state.selectedProfileId, true);
    this.setState({
      syncHealth: document.visibilityState === "hidden" ? "paused" : "live",
      lastSyncedAt: new Date().toISOString(),
    });
  }

  async selectLocale(localeCode: string): Promise<void> {
    const normalized = localeCode.trim();
    if (!normalized) return;
    if (normalized.toLowerCase() === getActiveLocale(this.state).toLowerCase()) {
      return;
    }

    const prevLocaleSettings = this.state.localeSettings;
    this.setState({
      isUpdatingSettings: true,
      syncHealth: "syncing",
      statusVersion: "",
      itemsVersion: "",
      hideoutVersion: "",
      skillsVersion: "",
      achievementsVersion: "",
      localeSettings: prevLocaleSettings
        ? { ...prevLocaleSettings, currentLocaleCode: normalized }
        : {
            ok: true,
            currentLocaleCode: normalized,
            availableLocaleCodes: [normalized],
            enabledLocaleCodes: [normalized],
          },
    });

    try {
      const res = await apiUpdateLocale(normalized);
      const appliedCode = res.localeCode || normalized;
      const latestLocale = this.state.localeSettings;
      if (latestLocale) {
        this.setState({
          localeSettings: { ...latestLocale, currentLocaleCode: appliedCode },
        });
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
        await this.refreshAllAfterIndexRebuild();
      }
    } catch (err) {
      this.setState({
        localeSettings: prevLocaleSettings,
        syncHealth: "retrying",
      });
      throw err;
    } finally {
      this.setState({ isUpdatingSettings: false });
    }
  }

  async saveQuestVisibility(settings: Partial<UpdateQuestVisibilityRequestDto>): Promise<void> {
    const prevVisibility = this.state.questVisibility;
    this.setState({
      isUpdatingSettings: true,
      questVisibility: prevVisibility ? { ...prevVisibility, ...settings } : prevVisibility,
    });

    try {
      const res = await apiUpdateQuestVisibility(settings);
      if (res.settings) {
        this.setState({ questVisibility: res.settings });
      } else if (res.christmasMode) {
        this.setState({
          questVisibility: {
            christmasMode: res.christmasMode,
            halloweenMode: res.halloweenMode ?? "auto",
            mortarStrikesMode: res.mortarStrikesMode ?? "auto",
            otherEventsMode: res.otherEventsMode ?? "auto",
            showArenaQuests: res.showArenaQuests ?? true,
            effective: res.effective,
            sptState: res.sptState,
            showChristmasEventQuests: res.showChristmasEventQuests,
            showHalloweenEventQuests: res.showHalloweenEventQuests,
            showMortarStrikesEventQuests: res.showMortarStrikesEventQuests,
            showAllEventQuests: res.showAllEventQuests,
          },
        });
      } else {
        const refreshed = await fetchQuestVisibility().catch(() => null);
        if (refreshed) {
          this.setState({ questVisibility: refreshed });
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
        await this.refreshAllAfterIndexRebuild();
      }
    } catch (err) {
      this.setState({ questVisibility: prevVisibility });
      throw err;
    } finally {
      this.setState({ isUpdatingSettings: false });
    }
  }

  async triggerIndexRebuild(): Promise<void> {
    this.setState({ isUpdatingSettings: true });
    try {
      const res = await apiTriggerRebuild();
      this.setState({ rebuildState: res.state });
      this.startRebuildPolling();
    } finally {
      this.setState({ isUpdatingSettings: false });
    }
  }

  async refreshRebuildStatus(): Promise<void> {
    const res = await fetchRebuildStatus();
    this.setState({ rebuildState: res.state });
    if (res.state.state === "Ready") {
      await this.refreshAllAfterIndexRebuild();
    }
  }

  private startRebuildPolling(): void {
    this.clearRebuildTimer();
    const poll = async () => {
      try {
        const res = await fetchRebuildStatus();
        this.setState({ rebuildState: res.state });
        if (res.state.state === "Building") {
          this.rebuildTimer = window.setTimeout(() => void poll(), 900);
          return;
        }
        if (res.state.state === "Ready") {
          await this.refreshAllAfterIndexRebuild();
        }
      } catch {
        // Ignore transient poll errors
      }
    };
    this.rebuildTimer = window.setTimeout(() => void poll(), 700);
  }
}

export const appStore = new AppStore();

export function getActiveLocale(state: Pick<AppStoreState, "localeSettings" | "meta">): string {
  return state.localeSettings?.currentLocaleCode || state.meta?.localeCode || "en";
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
