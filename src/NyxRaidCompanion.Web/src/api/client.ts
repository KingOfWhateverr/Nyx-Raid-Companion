import type {
  AchievementProgressApiResponse,
  HideoutProgressApiResponse,
  IndexBuildStateSnapshotDto,
  LocaleSettingsResponseDto,
  ManualRebuildResponseDto,
  PinnedTasksResponseDto,
  RaidBoardMetaDto,
  RaidBoardProfilesResponseDto,
  RaidBoardVersionsResponseDto,
  RebuildStatusResponseDto,
  RequiredItemInventoryApiResponse,
  SetLocaleResponseDto,
  SetProfileResponseDto,
  SkillProgressApiResponse,
  SquadProgressResponseDto,
  StoryIndexResponseDto,
  StoryStatusApiResponse,
  TaskNotesResponseDto,
  TaskStatusApiResponse,
  TaskTreeIndexResponseDto,
  TaskVisibilitySettingsDto,
  TaskVisibilityUpdateResponseDto,
  UpdateTaskVisibilityRequestDto,
} from "../types/api";

const BASE = "/raidboard";

const JSON_HEADERS: Record<string, string> = {
  Accept: "application/json",
};

const JSON_POST_HEADERS: Record<string, string> = {
  Accept: "application/json",
  "Content-Type": "application/json",
};

export class ApiError extends Error {
  readonly status: number;
  readonly errorCode?: string;
  readonly indexState?: IndexBuildStateSnapshotDto;

  constructor(
    message: string,
    status: number,
    errorCode?: string,
    indexState?: IndexBuildStateSnapshotDto
  ) {
    super(message);
    this.name = "ApiError";
    this.status = status;
    this.errorCode = errorCode;
    this.indexState = indexState;
  }

  get isWarmingUp(): boolean {
    return (
      (this.status === 503 && this.errorCode !== "settings_store_unavailable") ||
      this.errorCode === "index_unavailable_building" ||
      this.indexState?.state === "Building"
    );
  }
}

export function isRequestTimeoutError(err: unknown): boolean {
  if (!err || typeof err !== "object") {
    return false;
  }
  const candidate = err as { name?: unknown; message?: unknown };
  if (candidate.name === "TimeoutError") {
    return true;
  }
  if (candidate.name === "AbortError") {
    return typeof candidate.message === "string" && /timed?\s*out/i.test(candidate.message);
  }
  return false;
}

const REQUEST_TIMEOUT_MS = 15000;

async function requestJson<T>(path: string, init?: RequestInit): Promise<T> {
  const signal =
    init?.signal ??
    (typeof AbortSignal !== "undefined" && "timeout" in AbortSignal
      ? AbortSignal.timeout(REQUEST_TIMEOUT_MS)
      : undefined);

  const response = await fetch(`${BASE}${path}`, {
    cache: "no-store",
    ...init,
    ...(signal ? { signal } : {}),
    headers: {
      ...JSON_HEADERS,
      ...(init?.headers ?? {}),
    },
  });

  if (!response.ok) {
    let errorCode: string | undefined;
    let indexState: IndexBuildStateSnapshotDto | undefined;
    try {
      const parsed = (await response.json()) as {
        error?: string;
        state?: IndexBuildStateSnapshotDto;
        indexState?: IndexBuildStateSnapshotDto;
      };
      if (parsed && typeof parsed === "object") {
        errorCode = parsed.error;
        indexState = parsed.state ?? parsed.indexState;
      }
    } catch {
      // Ignore non-JSON error bodies
    }

    const message = errorCode
      ? `${errorCode} (HTTP ${response.status})`
      : `Request failed with HTTP ${response.status}`;
    throw new ApiError(message, response.status, errorCode, indexState);
  }

  return (await response.json()) as T;
}

function withProfileQuery(path: string, params: Record<string, string | undefined | null>): string {
  const search = new URLSearchParams();
  for (const [key, value] of Object.entries(params)) {
    if (value !== undefined && value !== null && value !== "") {
      search.set(key, value);
    }
  }
  const qs = search.toString();
  return qs ? `${path}?${qs}` : path;
}

export function fetchMeta(profileId?: string): Promise<RaidBoardMetaDto> {
  return requestJson<RaidBoardMetaDto>(withProfileQuery("/api/meta", { profileId }));
}

export function fetchProfiles(): Promise<RaidBoardProfilesResponseDto> {
  return requestJson<RaidBoardProfilesResponseDto>("/api/profiles");
}

export function fetchIndexTree(profileId?: string): Promise<TaskTreeIndexResponseDto> {
  return requestJson<TaskTreeIndexResponseDto>(withProfileQuery("/api/index", { profileId }));
}

export function fetchVersions(
  profileId?: string,
  options?: { squadIds?: readonly string[]; squadIncludeAvailable?: boolean }
): Promise<RaidBoardVersionsResponseDto> {
  const squadIdsParam =
    options?.squadIds && options.squadIds.length > 0 ? options.squadIds.join(",") : undefined;
  return requestJson<RaidBoardVersionsResponseDto>(
    withProfileQuery("/api/versions", {
      profileId,
      squadIds: squadIdsParam,
      squadIncludeAvailable: squadIdsParam && options?.squadIncludeAvailable ? "true" : undefined,
    })
  );
}

export function fetchSquadProgress(
  profileIds: readonly string[],
  options?: { excludeProfileId?: string; includeAvailable?: boolean }
): Promise<SquadProgressResponseDto> {
  return requestJson<SquadProgressResponseDto>(
    withProfileQuery("/api/squad", {
      profileId: options?.excludeProfileId,
      profileIds: profileIds.join(","),
      includeAvailable: options?.includeAvailable ? "true" : undefined,
    })
  );
}

export function fetchStatus(
  profileId?: string,
  knownStatusVersion?: string
): Promise<TaskStatusApiResponse> {
  return requestJson<TaskStatusApiResponse>(
    withProfileQuery("/api/status", { profileId, knownStatusVersion })
  );
}

export function fetchItems(
  profileId?: string,
  knownItemsVersion?: string
): Promise<RequiredItemInventoryApiResponse> {
  return requestJson<RequiredItemInventoryApiResponse>(
    withProfileQuery("/api/items", { profileId, knownItemsVersion })
  );
}

export function fetchHideout(
  profileId?: string,
  knownHideoutVersion?: string
): Promise<HideoutProgressApiResponse> {
  return requestJson<HideoutProgressApiResponse>(
    withProfileQuery("/api/hideout", { profileId, knownHideoutVersion })
  );
}

export function fetchSkills(
  profileId?: string,
  knownSkillsVersion?: string
): Promise<SkillProgressApiResponse> {
  return requestJson<SkillProgressApiResponse>(
    withProfileQuery("/api/skills", { profileId, knownSkillsVersion })
  );
}

export function fetchAchievements(
  profileId?: string,
  knownAchievementsVersion?: string
): Promise<AchievementProgressApiResponse> {
  return requestJson<AchievementProgressApiResponse>(
    withProfileQuery("/api/achievements", { profileId, knownAchievementsVersion })
  );
}

export async function fetchStoryIndex(profileId?: string): Promise<StoryIndexResponseDto | null> {
  try {
    return await requestJson<StoryIndexResponseDto>(
      withProfileQuery("/api/story/index", { profileId })
    );
  } catch (err) {
    if (err instanceof ApiError && (err.status === 404 || err.status === 501)) {
      return null;
    }
    throw err;
  }
}

export async function fetchStoryStatus(
  profileId?: string,
  knownStoryStatusVersion?: string
): Promise<StoryStatusApiResponse | null> {
  try {
    return await requestJson<StoryStatusApiResponse>(
      withProfileQuery("/api/story/status", { profileId, knownStoryStatusVersion })
    );
  } catch (err) {
    if (err instanceof ApiError && (err.status === 404 || err.status === 501)) {
      return null;
    }
    throw err;
  }
}

export function fetchTaskVisibility(): Promise<TaskVisibilitySettingsDto> {
  return requestJson<TaskVisibilitySettingsDto>("/api/settings/task-visibility");
}

export function updateTaskVisibility(
  settings: Partial<UpdateTaskVisibilityRequestDto>
): Promise<TaskVisibilityUpdateResponseDto> {
  return requestJson<TaskVisibilityUpdateResponseDto>("/api/settings/task-visibility", {
    method: "POST",
    headers: JSON_POST_HEADERS,
    body: JSON.stringify(settings),
  });
}

export function fetchLocaleSettings(): Promise<LocaleSettingsResponseDto> {
  return requestJson<LocaleSettingsResponseDto>("/api/settings/locale");
}

export function updateLocale(localeCode: string): Promise<SetLocaleResponseDto> {
  return requestJson<SetLocaleResponseDto>("/api/settings/locale", {
    method: "POST",
    headers: JSON_POST_HEADERS,
    body: JSON.stringify({ localeCode }),
  });
}

export function setProfile(profileId: string): Promise<SetProfileResponseDto> {
  return requestJson<SetProfileResponseDto>("/api/settings/profile", {
    method: "POST",
    headers: JSON_POST_HEADERS,
    body: JSON.stringify({ profileId }),
  });
}

export function fetchPinnedTasks(profileId?: string): Promise<PinnedTasksResponseDto> {
  return requestJson<PinnedTasksResponseDto>(withProfileQuery("/api/settings/pins", { profileId }));
}

export interface UpdatePinsPayload {
  pinnedTaskIds?: readonly string[];
  pinnedHideoutTargets?: readonly string[];
  pinnedCraftIds?: readonly string[];
  pinnedCraftUnlockIds?: readonly string[];
  pinnedItemTpls?: readonly string[];
  pinnedAchievementIds?: readonly string[];
  pinnedEndingId?: string | null;
  profileId?: string;
}

export function updatePins(payload: UpdatePinsPayload): Promise<PinnedTasksResponseDto> {
  const body: Record<string, unknown> = {};
  if (payload.profileId) {
    body.profileId = payload.profileId;
  }
  if (payload.pinnedTaskIds !== undefined) {
    body.pinnedTaskIds = Array.from(payload.pinnedTaskIds);
  }
  if (payload.pinnedHideoutTargets !== undefined) {
    body.pinnedHideoutTargets = Array.from(payload.pinnedHideoutTargets);
  }
  if (payload.pinnedItemTpls !== undefined) {
    body.pinnedItemTpls = Array.from(payload.pinnedItemTpls);
  }
  if (payload.pinnedAchievementIds !== undefined) {
    body.pinnedAchievementIds = Array.from(payload.pinnedAchievementIds);
  }
  if (payload.pinnedEndingId !== undefined) {
    body.pinnedEndingId = payload.pinnedEndingId;
  }
  if (payload.pinnedCraftIds !== undefined) {
    body.pinnedCraftIds = Array.from(payload.pinnedCraftIds);
  }
  if (payload.pinnedCraftUnlockIds !== undefined) {
    body.pinnedCraftUnlockIds = Array.from(payload.pinnedCraftUnlockIds);
  }
  return requestJson<PinnedTasksResponseDto>("/api/settings/pins", {
    method: "POST",
    headers: JSON_POST_HEADERS,
    body: JSON.stringify(body),
  });
}

export function updatePinnedTasks(
  pinnedTaskIds: readonly string[],
  profileId?: string,
  pinnedHideoutTargets?: readonly string[],
  pinnedCraftIds?: readonly string[]
): Promise<PinnedTasksResponseDto> {
  return updatePins({
    profileId,
    pinnedTaskIds,
    pinnedHideoutTargets,
    pinnedCraftIds,
  });
}

export function fetchTaskNotes(profileId?: string): Promise<TaskNotesResponseDto> {
  return requestJson<TaskNotesResponseDto>(withProfileQuery("/api/settings/notes", { profileId }));
}

export function saveTaskNote(
  taskId: string,
  note: string,
  profileId?: string
): Promise<TaskNotesResponseDto> {
  const body: Record<string, string> = { taskId, note };
  if (profileId) {
    body.profileId = profileId;
  }
  return requestJson<TaskNotesResponseDto>("/api/settings/notes", {
    method: "POST",
    headers: JSON_POST_HEADERS,
    body: JSON.stringify(body),
  });
}

export function replaceTaskNotes(
  notes: Record<string, string>,
  profileId?: string
): Promise<TaskNotesResponseDto> {
  const body: Record<string, unknown> = { notes };
  if (profileId) {
    body.profileId = profileId;
  }
  return requestJson<TaskNotesResponseDto>("/api/settings/notes", {
    method: "POST",
    headers: JSON_POST_HEADERS,
    body: JSON.stringify(body),
  });
}

export function triggerRebuild(): Promise<ManualRebuildResponseDto> {
  return requestJson<ManualRebuildResponseDto>("/api/admin/rebuild", {
    method: "POST",
    headers: JSON_HEADERS,
  });
}

export function fetchRebuildStatus(): Promise<RebuildStatusResponseDto> {
  return requestJson<RebuildStatusResponseDto>("/api/admin/rebuild/status");
}
