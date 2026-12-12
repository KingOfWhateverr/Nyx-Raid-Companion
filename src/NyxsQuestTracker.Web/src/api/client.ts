import type {
  AchievementProgressApiResponse,
  AchievementProgressVersionResponseDto,
  HideoutProgressApiResponse,
  HideoutProgressVersionResponseDto,
  IndexBuildStateSnapshotDto,
  LocaleSettingsResponseDto,
  ManualRebuildResponseDto,
  PinnedQuestsResponseDto,
  QuestBoardMetaDto,
  QuestBoardProfilesResponseDto,
  QuestNotesResponseDto,
  QuestStatusApiResponse,
  QuestStatusVersionResponseDto,
  QuestTreeIndexResponseDto,
  QuestVisibilitySettingsDto,
  QuestVisibilityUpdateResponseDto,
  RebuildStatusResponseDto,
  RequiredItemInventoryApiResponse,
  RequiredItemInventoryVersionResponseDto,
  SetLocaleResponseDto,
  SetProfileResponseDto,
  SkillProgressApiResponse,
  SkillProgressVersionResponseDto,
  UpdateQuestVisibilityRequestDto,
} from "../types/api";

const BASE = "/questboard";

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
      this.status === 503 ||
      this.errorCode === "index_unavailable_building" ||
      this.indexState?.state === "Building"
    );
  }
}

async function requestJson<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await fetch(`${BASE}${path}`, {
    cache: "no-store",
    ...init,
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
      };
      if (parsed && typeof parsed === "object") {
        errorCode = parsed.error;
        indexState = parsed.state;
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

export function fetchMeta(): Promise<QuestBoardMetaDto> {
  return requestJson<QuestBoardMetaDto>("/api/meta");
}

export function fetchProfiles(): Promise<QuestBoardProfilesResponseDto> {
  return requestJson<QuestBoardProfilesResponseDto>("/api/profiles");
}

export function fetchIndexTree(): Promise<QuestTreeIndexResponseDto> {
  return requestJson<QuestTreeIndexResponseDto>("/api/index");
}

export function fetchStatus(
  profileId?: string,
  knownStatusVersion?: string
): Promise<QuestStatusApiResponse> {
  return requestJson<QuestStatusApiResponse>(
    withProfileQuery("/api/status", { profileId, knownStatusVersion })
  );
}

export function fetchStatusVersion(profileId?: string): Promise<QuestStatusVersionResponseDto> {
  return requestJson<QuestStatusVersionResponseDto>(
    withProfileQuery("/api/status/version", { profileId })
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

export function fetchItemsVersion(
  profileId?: string
): Promise<RequiredItemInventoryVersionResponseDto> {
  return requestJson<RequiredItemInventoryVersionResponseDto>(
    withProfileQuery("/api/items/version", { profileId })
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

export function fetchHideoutVersion(
  profileId?: string
): Promise<HideoutProgressVersionResponseDto> {
  return requestJson<HideoutProgressVersionResponseDto>(
    withProfileQuery("/api/hideout/version", { profileId })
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

export function fetchSkillsVersion(profileId?: string): Promise<SkillProgressVersionResponseDto> {
  return requestJson<SkillProgressVersionResponseDto>(
    withProfileQuery("/api/skills/version", { profileId })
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

export function fetchAchievementsVersion(
  profileId?: string
): Promise<AchievementProgressVersionResponseDto> {
  return requestJson<AchievementProgressVersionResponseDto>(
    withProfileQuery("/api/achievements/version", { profileId })
  );
}

export function fetchQuestVisibility(): Promise<QuestVisibilitySettingsDto> {
  return requestJson<QuestVisibilitySettingsDto>("/api/settings/quest-visibility");
}

export function updateQuestVisibility(
  settings: Partial<UpdateQuestVisibilityRequestDto>
): Promise<QuestVisibilityUpdateResponseDto> {
  return requestJson<QuestVisibilityUpdateResponseDto>("/api/settings/quest-visibility", {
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

export function fetchPinnedQuests(profileId?: string): Promise<PinnedQuestsResponseDto> {
  return requestJson<PinnedQuestsResponseDto>(
    withProfileQuery("/api/settings/pins", { profileId })
  );
}

export interface UpdatePinsPayload {
  pinnedQuestIds?: readonly string[];
  pinnedHideoutTargets?: readonly string[];
  pinnedCraftIds?: readonly string[];
  profileId?: string;
}

export type UpdatePinsRequestDto = UpdatePinsPayload;

export function updatePins(payload: UpdatePinsPayload): Promise<PinnedQuestsResponseDto> {
  const body: Record<string, unknown> = {};
  if (payload.profileId) {
    body.profileId = payload.profileId;
  }
  if (payload.pinnedQuestIds !== undefined) {
    body.pinnedQuestIds = Array.from(payload.pinnedQuestIds);
  }
  if (payload.pinnedHideoutTargets !== undefined) {
    body.pinnedHideoutTargets = Array.from(payload.pinnedHideoutTargets);
  }
  if (payload.pinnedCraftIds !== undefined) {
    body.pinnedCraftIds = Array.from(payload.pinnedCraftIds);
  }
  return requestJson<PinnedQuestsResponseDto>("/api/settings/pins", {
    method: "POST",
    headers: JSON_POST_HEADERS,
    body: JSON.stringify(body),
  });
}

export function updatePinnedQuests(
  pinnedQuestIds: readonly string[],
  profileId?: string,
  pinnedHideoutTargets?: readonly string[],
  pinnedCraftIds?: readonly string[]
): Promise<PinnedQuestsResponseDto> {
  return updatePins({
    profileId,
    pinnedQuestIds,
    pinnedHideoutTargets,
    pinnedCraftIds,
  });
}

export function fetchQuestNotes(profileId?: string): Promise<QuestNotesResponseDto> {
  return requestJson<QuestNotesResponseDto>(withProfileQuery("/api/settings/notes", { profileId }));
}

export function saveQuestNote(
  questId: string,
  note: string,
  profileId?: string
): Promise<QuestNotesResponseDto> {
  const body: Record<string, string> = { questId, note };
  if (profileId) {
    body.profileId = profileId;
  }
  return requestJson<QuestNotesResponseDto>("/api/settings/notes", {
    method: "POST",
    headers: JSON_POST_HEADERS,
    body: JSON.stringify(body),
  });
}

export function replaceQuestNotes(
  notes: Record<string, string>,
  profileId?: string
): Promise<QuestNotesResponseDto> {
  const body: Record<string, unknown> = { notes };
  if (profileId) {
    body.profileId = profileId;
  }
  return requestJson<QuestNotesResponseDto>("/api/settings/notes", {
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
