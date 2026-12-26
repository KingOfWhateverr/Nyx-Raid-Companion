import { type MockInstance, vi } from "vitest";
import type {
  AchievementProgressResponseDto,
  EventVisibilityMode,
  HideoutProgressResponseDto,
  IndexBuildStateSnapshotDto,
  LocaleSettingsResponseDto,
  ManualRebuildResponseDto,
  PinnedTasksResponseDto,
  RaidBoardMetaDto,
  RaidBoardProfilesResponseDto,
  RaidBoardVersionsResponseDto,
  RebuildStatusResponseDto,
  RequiredItemInventoryResponseDto,
  SetLocaleResponseDto,
  SetProfileResponseDto,
  SkillProgressResponseDto,
  StoryIndexResponseDto,
  StoryStatusResponseDto,
  TaskNotesResponseDto,
  TaskStatusProfileDto,
  TaskStatusResponseDto,
  TaskTreeIndexResponseDto,
  TaskVisibilitySettingsDto,
  TaskVisibilityUpdateResponseDto,
} from "../../types/api";
import {
  DEFAULT_TEST_PROFILE,
  makeHideoutSnapshot,
  makeStoryFixture,
  makeTaskStatusSnapshot,
  makeTestIndex,
  makeVersionsResponse,
} from "./fixtures";

export interface Deferred<T> {
  promise: Promise<T>;
  resolve: (value: T | PromiseLike<T>) => void;
  reject: (reason?: unknown) => void;
}

export function createDeferred<T = void>(): Deferred<T> {
  let resolve!: (value: T | PromiseLike<T>) => void;
  let reject!: (reason?: unknown) => void;
  const promise = new Promise<T>((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, resolve, reject };
}

export function jsonResponse(
  payload: unknown,
  status = 200,
  headers?: Record<string, string>
): Response {
  return new Response(JSON.stringify(payload), {
    status,
    headers: {
      "Content-Type": "application/json",
      ...(headers ?? {}),
    },
  });
}

export interface MockApiCustomResponse {
  status: number;
  body?: unknown;
  headers?: Record<string, string>;
}

export interface MockApiRequestRecord {
  method: string;
  url: string;
  path: string;
  routeKey: string;
  searchParams: URLSearchParams;
  body: unknown;
  rawBody: string | null;
}

export type MockApiRouteResult = Response | MockApiCustomResponse | unknown;

export type MockApiRouteOverride =
  | MockApiRouteResult
  | ((req: MockApiRequestRecord) => MockApiRouteResult | Promise<MockApiRouteResult>);

export interface MockRaidBoardApiState {
  profile: TaskStatusProfileDto;
  meta: RaidBoardMetaDto;
  index: TaskTreeIndexResponseDto;
  versions: RaidBoardVersionsResponseDto;
  profiles: RaidBoardProfilesResponseDto;
  status: TaskStatusResponseDto;
  items: RequiredItemInventoryResponseDto;
  hideout: HideoutProgressResponseDto;
  skills: SkillProgressResponseDto;
  achievements: AchievementProgressResponseDto;
  storyIndex: StoryIndexResponseDto | null;
  storyStatus: StoryStatusResponseDto | null;
  taskVisibility: TaskVisibilitySettingsDto;
  localeSettings: LocaleSettingsResponseDto;
  pins: PinnedTasksResponseDto;
  notes: TaskNotesResponseDto;
  rebuildState: IndexBuildStateSnapshotDto;
}

export interface MockRaidBoardApiOptions {
  state?: Partial<MockRaidBoardApiState>;
  routes?: Record<string, MockApiRouteOverride>;
  onUnhandled?: (req: MockApiRequestRecord) => Response | Promise<Response>;
}

export interface MockRaidBoardApiHandle {
  state: MockRaidBoardApiState;
  requests: MockApiRequestRecord[];
  fetchSpy: MockInstance<typeof globalThis.fetch>;
  setRoute: (routeKey: string, override: MockApiRouteOverride) => void;
  clearRoute: (routeKey: string) => void;
  clearRequests: () => void;
  restore: () => void;
}

const API_PREFIX = "/raidboard/api/";

function normalizeRouteKey(input: string): string {
  const trimmed = input.trim();
  const methodMatch = /^(GET|POST|PUT|PATCH|DELETE)\s+(.+)$/i.exec(trimmed);
  if (methodMatch) {
    const method = methodMatch[1].toUpperCase();
    const pathPart = normalizePathKey(methodMatch[2]);
    return `${method} ${pathPart}`;
  }
  return normalizePathKey(trimmed);
}

function normalizePathKey(rawPath: string): string {
  const withoutQuery = rawPath.split("?")[0];
  if (withoutQuery.startsWith(API_PREFIX)) {
    return withoutQuery.slice(API_PREFIX.length);
  }
  if (withoutQuery.startsWith("/api/")) {
    return withoutQuery.slice("/api/".length);
  }
  return withoutQuery.replace(/^\/+/, "");
}

function isCustomResponse(value: unknown): value is MockApiCustomResponse {
  if (typeof value !== "object" || value === null || value instanceof Response) {
    return false;
  }
  const candidate = value as Record<string, unknown>;
  if (typeof candidate.status !== "number") {
    return false;
  }
  const allowedKeys = new Set(["status", "body", "headers"]);
  const keys = Object.keys(candidate);
  return keys.length > 0 && keys.every((k) => allowedKeys.has(k));
}

function toResponse(result: MockApiRouteResult): Response {
  if (result instanceof Response) {
    return result;
  }
  if (isCustomResponse(result)) {
    return jsonResponse(result.body ?? null, result.status, result.headers);
  }
  return jsonResponse(result);
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

function readStringArray(value: unknown): string[] | undefined {
  if (!Array.isArray(value)) return undefined;
  return value.filter((item): item is string => typeof item === "string");
}

function createDefaultApiState(
  overrides: Partial<MockRaidBoardApiState> = {}
): MockRaidBoardApiState {
  const profile: TaskStatusProfileDto = {
    ...DEFAULT_TEST_PROFILE,
    ...(overrides.profile ?? {}),
  };
  const { index, meta } = makeTestIndex();
  const story = makeStoryFixture({
    storyStatus: { profileId: profile.profileId },
  });
  const versions = makeVersionsResponse({
    indexVersion: meta.indexVersion,
    profileId: profile.profileId,
    storyIndexVersion: story.storyIndex.storyIndexVersion,
    storyStatusVersion: story.storyStatus.storyStatusVersion,
  });

  const base: MockRaidBoardApiState = {
    profile,
    meta,
    index,
    versions,
    profiles: {
      selectedProfileId: profile.profileId,
      profiles: [
        {
          profileId: profile.profileId,
          nickname: profile.nickname,
          side: profile.side,
          level: profile.level,
        },
      ],
    },
    status: makeTaskStatusSnapshot({
      indexVersion: meta.indexVersion,
      statusVersion: versions.statusVersion,
      profile,
    }),
    items: {
      apiVersion: "1.1.0",
      indexVersion: meta.indexVersion,
      itemsVersion: versions.itemsVersion,
      generatedAtUtc: "2026-01-01T00:00:00Z",
      profile,
      trackedTemplateCount: 0,
      items: [],
      categoryCounts: {},
      loadout: null,
      ownedKeys: [],
      cashBalances: { rub: 500000, usd: 1000, eur: 500 },
    },
    hideout: makeHideoutSnapshot({
      hideoutVersion: versions.hideoutVersion,
      profile,
    }),
    skills: {
      apiVersion: "1.1.0",
      indexVersion: meta.indexVersion,
      skillsVersion: versions.skillsVersion,
      generatedAtUtc: "2026-01-01T00:00:00Z",
      profile,
      groups: [],
    },
    achievements: {
      apiVersion: "1.1.0",
      achievementsVersion: versions.achievementsVersion,
      generatedAtUtc: "2026-01-01T00:00:00Z",
      profile,
      summary: {
        total: 0,
        unlocked: 0,
        commonTotal: 0,
        commonUnlocked: 0,
        rareTotal: 0,
        rareUnlocked: 0,
        legendaryTotal: 0,
        legendaryUnlocked: 0,
      },
      achievements: [],
    },
    storyIndex: story.storyIndex,
    storyStatus: story.storyStatus,
    taskVisibility: {
      christmasMode: "auto",
      halloweenMode: "auto",
      mortarStrikesMode: "auto",
      otherEventsMode: "auto",
      showArenaTasks: true,
      effective: {
        christmas: false,
        halloween: false,
        mortarStrikes: false,
        otherEvents: false,
        arena: true,
      },
      sptState: {
        automaticDetectionEnabled: true,
        christmasActive: false,
        halloweenActive: false,
        showNonSeasonalEventTasks: false,
      },
    },
    localeSettings: {
      ok: true,
      currentLocaleCode: "en",
      availableLocaleCodes: ["en"],
      enabledLocaleCodes: ["en"],
    },
    pins: {
      ok: true,
      profileId: profile.profileId,
      initialized: true,
      pinnedTaskIds: [],
      pinnedHideoutTargets: [],
      pinnedCraftIds: [],
      pinnedItemTpls: [],
      pinnedAchievementIds: [],
    },
    notes: {
      ok: true,
      profileId: profile.profileId,
      initialized: true,
      notes: {},
    },
    rebuildState: {
      state: "Ready",
      startedUtc: null,
      completedUtc: "2026-01-01T00:00:00Z",
      lastError: null,
    },
  };

  return {
    ...base,
    ...overrides,
  };
}

export function installMockRaidBoardApi(
  options: MockRaidBoardApiOptions = {}
): MockRaidBoardApiHandle {
  const state = createDefaultApiState(options.state);
  const requests: MockApiRequestRecord[] = [];
  const overrides = new Map<string, MockApiRouteOverride>();

  if (options.routes) {
    for (const [key, handler] of Object.entries(options.routes)) {
      overrides.set(normalizeRouteKey(key), handler);
    }
  }

  const handleDefaultRoute = (req: MockApiRequestRecord): Response | null => {
    const { method, routeKey, body } = req;

    if (method === "GET") {
      switch (routeKey) {
        case "meta":
          return jsonResponse(state.meta);
        case "profiles":
          return jsonResponse(state.profiles);
        case "index":
          return jsonResponse(state.index);
        case "versions":
          return jsonResponse(state.versions);
        case "status":
          return jsonResponse(state.status);
        case "items":
          return jsonResponse(state.items);
        case "hideout":
          return jsonResponse(state.hideout);
        case "skills":
          return jsonResponse(state.skills);
        case "achievements":
          return jsonResponse(state.achievements);
        case "story/index":
          if (!state.storyIndex) {
            return jsonResponse({ ok: false, error: "story_unavailable" }, 404);
          }
          return jsonResponse(state.storyIndex);
        case "story/status":
          if (!state.storyStatus) {
            return jsonResponse({ ok: false, error: "story_unavailable" }, 404);
          }
          return jsonResponse(state.storyStatus);
        case "settings/task-visibility":
          return jsonResponse(state.taskVisibility);
        case "settings/locale":
          return jsonResponse(state.localeSettings);
        case "settings/pins":
          return jsonResponse(state.pins);
        case "settings/notes":
          return jsonResponse(state.notes);
        case "admin/rebuild/status": {
          const res: RebuildStatusResponseDto = {
            ok: true,
            state: state.rebuildState,
          };
          return jsonResponse(res);
        }
        default:
          return null;
      }
    }

    if (method === "POST") {
      switch (routeKey) {
        case "settings/task-visibility": {
          if (isRecord(body)) {
            state.taskVisibility = {
              ...state.taskVisibility,
              ...(body as Partial<TaskVisibilitySettingsDto>),
            };
          }
          const sptState = state.taskVisibility.sptState ?? {
            automaticDetectionEnabled: true,
            christmasActive: false,
            halloweenActive: false,
            showNonSeasonalEventTasks: false,
          };
          const resolveEff = (mode: EventVisibilityMode | undefined, sptActive: boolean) =>
            mode === "show" ? true : mode === "hide" ? false : sptActive;
          const effective = {
            christmas: resolveEff(state.taskVisibility.christmasMode, sptState.christmasActive),
            halloween: resolveEff(state.taskVisibility.halloweenMode, sptState.halloweenActive),
            mortarStrikes: resolveEff(
              state.taskVisibility.mortarStrikesMode,
              sptState.showNonSeasonalEventTasks
            ),
            otherEvents: resolveEff(
              state.taskVisibility.otherEventsMode,
              sptState.showNonSeasonalEventTasks
            ),
            arena: state.taskVisibility.showArenaTasks,
          };
          state.taskVisibility = {
            ...state.taskVisibility,
            effective,
            sptState,
          };
          const res: TaskVisibilityUpdateResponseDto = {
            ok: true,
            kicked: true,
            christmasMode: state.taskVisibility.christmasMode ?? "auto",
            halloweenMode: state.taskVisibility.halloweenMode ?? "auto",
            mortarStrikesMode: state.taskVisibility.mortarStrikesMode ?? "auto",
            otherEventsMode: state.taskVisibility.otherEventsMode ?? "auto",
            showArenaTasks: state.taskVisibility.showArenaTasks,
            effective,
            sptState,
          };
          return jsonResponse(res);
        }
        case "settings/locale": {
          const localeCode =
            isRecord(body) && typeof body.localeCode === "string"
              ? body.localeCode
              : state.localeSettings.currentLocaleCode;
          state.localeSettings = {
            ...state.localeSettings,
            currentLocaleCode: localeCode,
          };
          const res: SetLocaleResponseDto = {
            ok: true,
            localeCode,
            kicked: true,
          };
          return jsonResponse(res);
        }
        case "settings/profile": {
          const nextProfileId =
            isRecord(body) && typeof body.profileId === "string"
              ? body.profileId
              : state.profile.profileId;
          const summary = state.profiles.profiles.find((p) => p.profileId === nextProfileId);
          state.profiles = {
            ...state.profiles,
            selectedProfileId: nextProfileId,
          };
          state.profile = {
            ...state.profile,
            profileId: nextProfileId,
            nickname: summary?.nickname ?? state.profile.nickname,
            side: summary?.side ?? state.profile.side,
            level: summary?.level ?? state.profile.level,
          };
          state.versions = {
            ...state.versions,
            profileId: nextProfileId,
          };
          state.status = {
            ...state.status,
            profile: state.profile,
          };
          const res: SetProfileResponseDto = {
            ok: true,
            profile: state.profile,
          };
          return jsonResponse(res);
        }
        case "settings/pins": {
          if (isRecord(body)) {
            const pinnedTaskIds = readStringArray(body.pinnedTaskIds);
            const pinnedHideoutTargets = readStringArray(body.pinnedHideoutTargets);
            const pinnedCraftIds = readStringArray(body.pinnedCraftIds);
            const pinnedCraftUnlockIds = readStringArray(body.pinnedCraftUnlockIds);
            const pinnedItemTpls = readStringArray(body.pinnedItemTpls);
            const pinnedAchievementIds = readStringArray(body.pinnedAchievementIds);
            const hasEndingPin = "pinnedEndingId" in body;
            const pinnedEndingId =
              typeof body.pinnedEndingId === "string" && body.pinnedEndingId.trim()
                ? body.pinnedEndingId.trim()
                : null;
            state.pins = {
              ...state.pins,
              ok: true,
              profileId: typeof body.profileId === "string" ? body.profileId : state.pins.profileId,
              ...(pinnedTaskIds !== undefined ? { pinnedTaskIds } : {}),
              ...(pinnedHideoutTargets !== undefined ? { pinnedHideoutTargets } : {}),
              ...(pinnedCraftIds !== undefined ? { pinnedCraftIds } : {}),
              ...(pinnedCraftUnlockIds !== undefined ? { pinnedCraftUnlockIds } : {}),
              ...(pinnedItemTpls !== undefined ? { pinnedItemTpls } : {}),
              ...(pinnedAchievementIds !== undefined ? { pinnedAchievementIds } : {}),
              ...(hasEndingPin ? { pinnedEndingId } : {}),
            };
          }
          return jsonResponse(state.pins);
        }
        case "settings/notes": {
          if (isRecord(body)) {
            const profileId =
              typeof body.profileId === "string" ? body.profileId : state.notes.profileId;
            if (isRecord(body.notes)) {
              const nextNotes: Record<string, string> = {};
              for (const [k, v] of Object.entries(body.notes)) {
                if (typeof v === "string" && v.trim()) {
                  nextNotes[k] = v;
                }
              }
              state.notes = { ok: true, profileId, initialized: true, notes: nextNotes };
            } else if (typeof body.taskId === "string") {
              const nextNotes = { ...state.notes.notes };
              if (typeof body.note === "string" && body.note.trim()) {
                nextNotes[body.taskId] = body.note;
              } else {
                delete nextNotes[body.taskId];
              }
              state.notes = { ok: true, profileId, initialized: true, notes: nextNotes };
            }
          }
          return jsonResponse(state.notes);
        }
        case "admin/rebuild": {
          const res: ManualRebuildResponseDto = {
            ok: true,
            started: true,
            state: state.rebuildState,
          };
          return jsonResponse(res);
        }
        default:
          return null;
      }
    }

    return null;
  };

  const fetchSpy = vi
    .spyOn(globalThis, "fetch")
    .mockImplementation(async (input: RequestInfo | URL, init?: RequestInit) => {
      const urlStr =
        typeof input === "string" ? input : input instanceof URL ? input.toString() : input.url;
      const parsed = new URL(urlStr, "http://localhost");
      const method = (
        init?.method ?? (typeof input === "object" && "method" in input ? input.method : "GET")
      ).toUpperCase();
      const rawBody = typeof init?.body === "string" ? init.body : null;
      let parsedBody: unknown = null;
      if (rawBody !== null) {
        try {
          parsedBody = JSON.parse(rawBody) as unknown;
        } catch {
          parsedBody = rawBody;
        }
      }
      const routeKey = normalizePathKey(parsed.pathname);
      const record: MockApiRequestRecord = {
        method,
        url: urlStr,
        path: parsed.pathname,
        routeKey,
        searchParams: parsed.searchParams,
        body: parsedBody,
        rawBody,
      };
      requests.push(record);

      const methodKey = `${method} ${routeKey}`;
      const override = overrides.has(methodKey)
        ? overrides.get(methodKey)
        : overrides.get(routeKey);

      if (override !== undefined) {
        const result = typeof override === "function" ? await override(record) : override;
        return toResponse(result);
      }

      const defaultRes = handleDefaultRoute(record);
      if (defaultRes) {
        return defaultRes;
      }

      if (options.onUnhandled) {
        return options.onUnhandled(record);
      }

      throw new Error(`Unhandled mock Raid Board API request: ${method} ${parsed.pathname}`);
    });

  return {
    state,
    requests,
    fetchSpy,
    setRoute(routeKey: string, override: MockApiRouteOverride) {
      overrides.set(normalizeRouteKey(routeKey), override);
    },
    clearRoute(routeKey: string) {
      overrides.delete(normalizeRouteKey(routeKey));
    },
    clearRequests() {
      requests.length = 0;
    },
    restore() {
      fetchSpy.mockRestore();
    },
  };
}
