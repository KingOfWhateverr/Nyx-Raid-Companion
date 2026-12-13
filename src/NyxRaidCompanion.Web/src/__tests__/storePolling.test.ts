// @vitest-environment happy-dom

import { h, render } from "preact";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { TopBar } from "../components/TopBar";
import { ALLOC_PRIORITY_KEY } from "../state/storageVersions";
import { appStore, normalizeAllocationPriority } from "../state/store";
import type { RaidBoardVersionsResponseDto } from "../types/api";

const PRAPOR_ID = "54cb50c76803fa8b248b4571";

function jsonResponse(payload: unknown): Response {
  return new Response(JSON.stringify(payload), {
    status: 200,
    headers: { "Content-Type": "application/json" },
  });
}

function makeVersions(
  overrides: Partial<RaidBoardVersionsResponseDto> = {}
): RaidBoardVersionsResponseDto {
  return {
    apiVersion: "1.0.0",
    indexVersion: "idx-poll-1",
    profileId: "pmc-poll-1",
    statusVersion: "st-1",
    itemsVersion: "it-1",
    hideoutVersion: "ho-1",
    skillsVersion: "sk-1",
    achievementsVersion: "ach-1",
    ...overrides,
  };
}

function createMockFetch(
  getVersions: () => RaidBoardVersionsResponseDto,
  statusVersionRef: { value: string }
) {
  return vi.spyOn(globalThis, "fetch").mockImplementation(async (input: RequestInfo | URL) => {
    const urlStr = typeof input === "string" ? input : input.toString();
    const path = new URL(urlStr, "http://localhost").pathname;
    const profile = {
      profileId: "pmc-poll-1",
      nickname: "PollTester",
      side: "Usec",
      level: 15,
      experience: 120000,
    };

    if (path === "/raidboard/api/meta") {
      return jsonResponse({
        modVersion: "1.0.0",
        indexVersion: "idx-poll-1",
        indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
        collectorTaskId: "collector-1",
        localeCode: "en",
        traders: [{ traderId: PRAPOR_ID, name: "Prapor", slug: "prapor", order: 1 }],
        maps: [{ mapId: "customs", name: "Customs", order: 1, isSynthetic: false }],
        specialItemTpls: [],
      });
    }
    if (path === "/raidboard/api/profiles") {
      return jsonResponse({
        selectedProfileId: profile.profileId,
        profiles: [
          {
            profileId: profile.profileId,
            nickname: profile.nickname,
            side: profile.side,
            level: profile.level,
          },
        ],
      });
    }
    if (path === "/raidboard/api/index") {
      return jsonResponse({
        apiVersion: "1.0.0",
        indexVersion: "idx-poll-1",
        generatedAtUtc: "2026-06-15T12:00:00Z",
        buildDurationMs: 5,
        stats: { traderCount: 1, taskCount: 0, leafCount: 0, unresolvedLeafCount: 0 },
        traders: [{ traderId: PRAPOR_ID, name: "Prapor", tasks: [] }],
      });
    }
    if (path === "/raidboard/api/versions") {
      return jsonResponse(getVersions());
    }
    if (path === "/raidboard/api/status") {
      return jsonResponse({
        apiVersion: "1.0.0",
        indexVersion: "idx-poll-1",
        statusVersion: statusVersionRef.value,
        generatedAtUtc: "2026-06-15T12:00:00Z",
        stats: {
          taskCount: 0,
          objectiveCount: 0,
          completeObjectiveCount: 0,
          inProgressObjectiveCount: 0,
          unknownObjectiveCount: 0,
        },
        profile,
        traders: [],
        tasks: [],
        repeatableTasks: [],
      });
    }
    if (path === "/raidboard/api/items") {
      return jsonResponse({
        apiVersion: "1.0.0",
        indexVersion: "idx-poll-1",
        itemsVersion: "it-1",
        generatedAtUtc: "2026-06-15T12:00:00Z",
        profile,
        trackedTemplateCount: 0,
        items: [],
        categoryCounts: {},
        loadout: null,
        ownedKeys: [],
      });
    }
    if (path === "/raidboard/api/hideout") {
      return jsonResponse({
        apiVersion: "1.0.0",
        hideoutVersion: "ho-1",
        generatedAtUtc: "2026-06-15T12:00:00Z",
        profile,
        areas: [],
      });
    }
    if (path === "/raidboard/api/skills") {
      return jsonResponse({
        apiVersion: "1.0.0",
        indexVersion: "idx-poll-1",
        skillsVersion: "sk-1",
        generatedAtUtc: "2026-06-15T12:00:00Z",
        profile,
        groups: [],
      });
    }
    if (path === "/raidboard/api/achievements") {
      return jsonResponse({
        apiVersion: "1.0.0",
        achievementsVersion: "ach-1",
        generatedAtUtc: "2026-06-15T12:00:00Z",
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
      });
    }
    if (path === "/raidboard/api/settings/task-visibility") {
      return jsonResponse({ showArenaTasks: true });
    }
    if (path === "/raidboard/api/settings/locale") {
      return jsonResponse({
        ok: true,
        currentLocaleCode: "en",
        availableLocaleCodes: ["en"],
        enabledLocaleCodes: ["en"],
      });
    }
    if (path === "/raidboard/api/settings/pins") {
      return jsonResponse({
        ok: true,
        profileId: profile.profileId,
        pinnedTaskIds: [],
        pinnedHideoutTargets: [],
        pinnedCraftIds: [],
      });
    }
    if (path === "/raidboard/api/settings/notes") {
      return jsonResponse({
        ok: true,
        profileId: profile.profileId,
        notes: {},
      });
    }

    throw new Error(`Unexpected fetch path: ${path}`);
  });
}

async function startAndHydrateStore(): Promise<void> {
  appStore.start();
  for (let i = 0; i < 20; i++) {
    await Promise.resolve();
    if (appStore.getState().bootPhase === "ready") {
      return;
    }
  }
  throw new Error(`Store did not reach ready phase (current=${appStore.getState().bootPhase})`);
}

describe("AppStore unified version polling & idle re-render suppression", () => {
  beforeEach(() => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date(2026, 5, 15, 12, 30, 10));
    window.localStorage.clear();
    window.sessionStorage.clear();
    appStore.destroy();
  });

  afterEach(() => {
    appStore.destroy();
    vi.restoreAllMocks();
    vi.useRealTimers();
  });

  it("pollTick(false) issues a single GET /raidboard/api/versions and suppresses idle setState within the same minute", async () => {
    const versions = makeVersions();
    const statusRef = { value: "st-1" };
    const fetchSpy = createMockFetch(() => versions, statusRef);

    await startAndHydrateStore();
    const initialSyncedAt = appStore.getState().lastSyncedAt;
    expect(appStore.getState().syncHealth).toBe("live");
    expect(initialSyncedAt).toBeTruthy();

    fetchSpy.mockClear();
    const listener = vi.fn();
    const unsub = appStore.subscribe(listener);

    // Advance by the 3.5s poll interval within the same local minute (12:30:10 -> 12:30:13.500)
    await vi.advanceTimersByTimeAsync(3500);

    const calledUrls = fetchSpy.mock.calls.map((call) => String(call[0]));
    expect(calledUrls).toEqual(["/raidboard/api/versions?profileId=pmc-poll-1"]);
    expect(
      calledUrls.some((url) => /\/(status|items|hideout|skills|achievements)\/version/.test(url))
    ).toBe(false);

    expect(listener).not.toHaveBeenCalled();
    expect(appStore.getState().lastSyncedAt).toBe(initialSyncedAt);

    unsub();
  });

  it("notifies subscribers when the local minute rolls over during idle polling", async () => {
    const versions = makeVersions();
    const statusRef = { value: "st-1" };
    const fetchSpy = createMockFetch(() => versions, statusRef);

    await startAndHydrateStore();
    const initialSyncedAt = appStore.getState().lastSyncedAt;

    fetchSpy.mockClear();
    const listener = vi.fn();
    const unsub = appStore.subscribe(listener);

    // Advance into the next local minute (12:30:10 + 50_000ms = 12:31:00)
    vi.setSystemTime(new Date(2026, 5, 15, 12, 31, 0));
    await appStore.pollTick(false);

    expect(fetchSpy).toHaveBeenCalledTimes(1);
    expect(String(fetchSpy.mock.calls[0][0])).toBe("/raidboard/api/versions?profileId=pmc-poll-1");
    expect(listener).toHaveBeenCalledTimes(1);
    expect(appStore.getState().lastSyncedAt).not.toBe(initialSyncedAt);
    expect(appStore.getState().syncHealth).toBe("live");

    unsub();
  });

  it("fetches only changed domain snapshots and notifies subscribers when a version changes", async () => {
    const statusRef = { value: "st-1" };
    let currentVersions = makeVersions();
    const fetchSpy = createMockFetch(() => currentVersions, statusRef);

    await startAndHydrateStore();

    fetchSpy.mockClear();
    const listener = vi.fn();
    const unsub = appStore.subscribe(listener);

    statusRef.value = "st-2";
    currentVersions = makeVersions({ statusVersion: "st-2" });

    // Trigger pollTick within the same minute
    vi.setSystemTime(new Date(2026, 5, 15, 12, 30, 20));
    await appStore.pollTick(false);

    const calledUrls = fetchSpy.mock.calls.map((call) => String(call[0]));
    expect(calledUrls).toEqual([
      "/raidboard/api/versions?profileId=pmc-poll-1",
      "/raidboard/api/status?profileId=pmc-poll-1&knownStatusVersion=st-1",
    ]);
    expect(listener).toHaveBeenCalledTimes(1);
    expect(appStore.getState().statusVersion).toBe("st-2");

    unsub();
  });

  it("formats TopBar sync tooltip timestamp at HH:MM granularity without seconds and handles invalid dates", () => {
    const container = document.createElement("div");
    const sampleDate = new Date(2026, 5, 15, 14, 5, 42);
    const expectedHhMm = new Intl.DateTimeFormat("en-US", {
      hour: "2-digit",
      minute: "2-digit",
    }).format(sampleDate);

    render(
      h(TopBar, {
        state: {
          ...appStore.getState(),
          lastSyncedAt: sampleDate.toISOString(),
        },
        onOpenSearch: () => {},
      }),
      container
    );

    const syncPill = container.querySelector(".nrc-sync-pill");
    expect(syncPill).not.toBeNull();
    const title = syncPill?.getAttribute("title") ?? "";
    expect(title).toContain(expectedHhMm);
    expect(title).not.toContain(":42");

    render(
      h(TopBar, {
        state: {
          ...appStore.getState(),
          lastSyncedAt: "invalid-date-string",
        },
        onOpenSearch: () => {},
      }),
      container
    );

    const fallbackTitle = container.querySelector(".nrc-sync-pill")?.getAttribute("title") ?? "";
    expect(fallbackTitle).toBeTruthy();
  });

  it("normalizes legacy quests_first allocationPriority from localStorage and helper to tasks_first", async () => {
    expect(normalizeAllocationPriority("quests_first")).toBe("tasks_first");
    expect(normalizeAllocationPriority("tasks_first")).toBe("tasks_first");
    expect(normalizeAllocationPriority("hideout_first")).toBe("hideout_first");
    expect(normalizeAllocationPriority("unexpected")).toBe("tasks_first");

    vi.resetModules();
    window.localStorage.setItem(ALLOC_PRIORITY_KEY, "quests_first");
    const freshStoreMod = await import("../state/store");
    expect(freshStoreMod.appStore.getState().allocationPriority).toBe("tasks_first");
    freshStoreMod.appStore.destroy();
  });
});
