// @vitest-environment happy-dom

import { h, render } from "preact";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ApiError, fetchStoryIndex, fetchStoryStatus } from "../api/client";
import { TopBar } from "../components/TopBar";
import { buildSettingsBackupPayload, parseSettingsBackupJson } from "../domain/settingsBackup";
import {
  ALLOC_PRIORITY_KEY,
  BACKUP_SCHEMA,
  BACKUP_VERSION,
  RECAP_FEED_PREFIX,
  STORY_INDEX_CACHE_PREFIX,
} from "../state/storageVersions";
import {
  appStore,
  createAppStore,
  normalizeAllocationPriority,
  readCachedStoryIndex,
} from "../state/store";
import {
  type RaidBoardVersionsResponseDto,
  type StoryIndexResponseDto,
  TaskStatus,
} from "../types/api";
import {
  makeStoryFixture,
  makeTask,
  makeTestIndex,
  makeVersionsResponse,
  TEST_TRADER_IDS,
} from "./helpers/fixtures";
import {
  createDeferred,
  installMockRaidBoardApi,
  type MockApiRequestRecord,
  jsonResponse as mockJsonResponse,
} from "./helpers/mockApi";
import { flushMicrotasks, waitForStoreCondition } from "./helpers/render";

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
  for (let i = 0; i < 60; i++) {
    await Promise.resolve();
    if (appStore.getState().bootStage === "ready") {
      return;
    }
  }
  throw new Error(`Store did not reach ready phase (current=${appStore.getState().bootStage})`);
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

  it("cold-boot /api/meta 503 index_unavailable_building enters warming phase and retries after 2s", async () => {
    let metaAttempts = 0;
    const versions = makeVersions();
    const statusRef = { value: "st-1" };
    const baseSpy = createMockFetch(() => versions, statusRef);
    const origImpl = baseSpy.getMockImplementation()!;
    baseSpy.mockImplementation(async (input: RequestInfo | URL, init?: RequestInit) => {
      const path = new URL(typeof input === "string" ? input : input.toString(), "http://localhost")
        .pathname;
      if (path === "/raidboard/api/meta") {
        metaAttempts++;
        if (metaAttempts === 1) {
          return new Response(
            JSON.stringify({
              ok: false,
              error: "index_unavailable_building",
              state: { state: "Building", startedUtc: null, completedUtc: null, lastError: null },
            }),
            { status: 503, headers: { "Content-Type": "application/json" } }
          );
        }
        if (metaAttempts === 2) {
          const timeoutErr = new DOMException("The operation timed out.", "TimeoutError");
          throw timeoutErr;
        }
      }
      return origImpl(input, init);
    });

    appStore.start();
    for (let i = 0; i < 10; i++) await Promise.resolve();
    expect(appStore.getState().bootStage).toBe("warming");

    // 2s retry hits TimeoutError -> stays warming
    await vi.advanceTimersByTimeAsync(2000);
    for (let i = 0; i < 10; i++) await Promise.resolve();
    expect(appStore.getState().bootStage).toBe("warming");

    // Next 2s retry succeeds -> ready
    await vi.advanceTimersByTimeAsync(2000);
    for (let i = 0; i < 20; i++) {
      await Promise.resolve();
      if (appStore.getState().bootStage === "ready") break;
    }
    expect(appStore.getState().bootStage).toBe("ready");
    expect(metaAttempts).toBe(3);
  });

  it("settingsVersion change in pollTick re-fetches pins, notes, and visibility", async () => {
    const statusRef = { value: "st-1" };
    let currentVersions = makeVersions({ settingsVersion: "set-1" });
    let serverPins = ["q-initial"];
    let serverNotes: Record<string, string> = { "q-initial": "Initial note" };

    const fetchSpy = createMockFetch(() => currentVersions, statusRef);
    const origImpl = fetchSpy.getMockImplementation()!;
    fetchSpy.mockImplementation(async (input: RequestInfo | URL, init?: RequestInit) => {
      const path = new URL(typeof input === "string" ? input : input.toString(), "http://localhost")
        .pathname;
      if (path === "/raidboard/api/settings/pins") {
        return jsonResponse({
          ok: true,
          profileId: "pmc-poll-1",
          pinnedTaskIds: serverPins,
          pinnedHideoutTargets: [],
          pinnedCraftIds: [],
        });
      }
      if (path === "/raidboard/api/settings/notes") {
        return jsonResponse({
          ok: true,
          profileId: "pmc-poll-1",
          notes: serverNotes,
        });
      }
      return origImpl(input, init);
    });

    await startAndHydrateStore();
    expect(Array.from(appStore.getState().pinnedTaskIds)).toEqual(["q-initial"]);

    // First poll syncs settingsVersion "set-1"
    await appStore.pollTick(false);
    expect(appStore.getState().settingsVersion).toBe("set-1");

    // Another tab changes pins & notes -> settingsVersion bumps to "set-2"
    serverPins = ["q-initial", "q-from-other-tab"];
    serverNotes = { "q-initial": "Updated from other tab" };
    currentVersions = makeVersions({ settingsVersion: "set-2" });
    fetchSpy.mockClear();

    await appStore.pollTick(false);
    const calledPaths = fetchSpy.mock.calls.map(
      (c) => new URL(String(c[0]), "http://localhost").pathname
    );
    expect(calledPaths).toContain("/raidboard/api/settings/pins");
    expect(calledPaths).toContain("/raidboard/api/settings/notes");
    expect(calledPaths).toContain("/raidboard/api/settings/task-visibility");
    expect(appStore.getState().settingsVersion).toBe("set-2");
    expect(Array.from(appStore.getState().pinnedTaskIds)).toEqual([
      "q-initial",
      "q-from-other-tab",
    ]);
    expect(appStore.getState().taskNotes["q-initial"]).toBe("Updated from other tab");
  });

  it("pin write rejection rolls back optimistic Set and note write waits for 200 OK", async () => {
    const statusRef = { value: "st-1" };
    const versions = makeVersions();
    let failPinPost = false;
    let failNotePost = false;

    const fetchSpy = createMockFetch(() => versions, statusRef);
    const origImpl = fetchSpy.getMockImplementation()!;
    fetchSpy.mockImplementation(async (input: RequestInfo | URL, init?: RequestInit) => {
      const path = new URL(typeof input === "string" ? input : input.toString(), "http://localhost")
        .pathname;
      if (path === "/raidboard/api/settings/pins" && init?.method === "POST") {
        if (failPinPost) {
          return new Response(JSON.stringify({ ok: false, error: "write_failed" }), {
            status: 500,
            headers: { "Content-Type": "application/json" },
          });
        }
        const body = JSON.parse(String(init.body));
        return jsonResponse({
          ok: true,
          profileId: "pmc-poll-1",
          pinnedTaskIds: body.pinnedTaskIds ?? [],
          pinnedHideoutTargets: body.pinnedHideoutTargets ?? [],
          pinnedCraftIds: body.pinnedCraftIds ?? [],
        });
      }
      if (path === "/raidboard/api/settings/notes" && init?.method === "POST") {
        if (failNotePost) {
          return new Response(JSON.stringify({ ok: false, error: "disk_full" }), {
            status: 500,
            headers: { "Content-Type": "application/json" },
          });
        }
        const body = JSON.parse(String(init.body));
        return jsonResponse({
          ok: true,
          profileId: "pmc-poll-1",
          notes: body.taskId ? { [body.taskId]: body.note } : (body.notes ?? {}),
        });
      }
      return origImpl(input, init);
    });

    await startAndHydrateStore();

    // Pin rollback on 500
    failPinPost = true;
    appStore.togglePinnedTask("q-fail-pin");
    expect(appStore.getState().pinnedTaskIds.has("q-fail-pin")).toBe(true);
    for (let i = 0; i < 10; i++) await Promise.resolve();
    expect(appStore.getState().pinnedTaskIds.has("q-fail-pin")).toBe(false);
    expect(appStore.getState().syncHealth).toBe("retrying");

    // Note save waits for 200 OK; 500 keeps saved taskNotes unchanged so Save stays enabled
    failNotePost = true;
    const failedNote = await appStore.setTaskNote("q-1", "Unsaved draft");
    expect(failedNote.ok).toBe(false);
    expect(appStore.getState().taskNotes["q-1"]).toBeUndefined();
    expect(appStore.getState().syncHealth).toBe("retrying");

    failNotePost = false;
    const savedNote = await appStore.setTaskNote("q-1", "Persisted note");
    expect(savedNote.ok).toBe(true);
    expect(appStore.getState().taskNotes["q-1"]).toBe("Persisted note");
  });

  it("pre-PMC mode blocks pin/note writes and sets discoveredProfileBannerNickname when first PMC appears", async () => {
    const statusRef = { value: "" };
    let hasPmc = false;
    const fetchSpy = createMockFetch(
      () =>
        makeVersions({
          profileId: hasPmc ? "pmc-poll-1" : "",
          statusVersion: hasPmc ? "st-1" : "",
        }),
      statusRef
    );
    const origImpl = fetchSpy.getMockImplementation()!;
    fetchSpy.mockImplementation(async (input: RequestInfo | URL, init?: RequestInit) => {
      const path = new URL(typeof input === "string" ? input : input.toString(), "http://localhost")
        .pathname;
      if (!hasPmc && path === "/raidboard/api/profiles") {
        return jsonResponse({ selectedProfileId: "", profiles: [] });
      }
      if (!hasPmc && path === "/raidboard/api/status") {
        return jsonResponse({
          apiVersion: "1.0.0",
          indexVersion: "idx-poll-1",
          statusVersion: "",
          generatedAtUtc: "2026-06-15T12:00:00Z",
          stats: {
            taskCount: 0,
            objectiveCount: 0,
            completeObjectiveCount: 0,
            inProgressObjectiveCount: 0,
            unknownObjectiveCount: 0,
          },
          profile: { profileId: "", nickname: "", side: "", level: 0 },
          traders: [],
          tasks: [],
          repeatableTasks: [],
        });
      }
      return origImpl(input, init);
    });

    await startAndHydrateStore();
    expect(appStore.getState().profiles).toHaveLength(0);

    // Pre-PMC mutations are strict no-ops
    appStore.togglePinnedTask("q-phantom");
    appStore.togglePinHideout(10, 2);
    appStore.togglePinCraft("craft-phantom");
    const noteRes = await appStore.setTaskNote("q-phantom", "Should not save");
    expect(noteRes).toEqual({ ok: false, error: "no_profile" });
    expect(appStore.getState().pinnedTaskIds.size).toBe(0);
    expect(appStore.getState().pinnedHideoutTargets.size).toBe(0);
    expect(appStore.getState().pinnedCraftIds.size).toBe(0);

    // First PMC is created in SPT -> pollTick discovers it and sets banner nickname
    hasPmc = true;
    statusRef.value = "st-1";
    await appStore.pollTick(false);
    expect(appStore.getState().profiles).toHaveLength(1);
    expect(appStore.getState().discoveredProfileBannerNickname).toBe("PollTester");

    appStore.dismissDiscoveredProfileBanner();
    expect(appStore.getState().discoveredProfileBannerNickname).toBeNull();
  });

  it("backup import preserves existing notes when notes field is omitted and rejects >500 notes", async () => {
    const oversizedNotes: Record<string, string> = {};
    for (let i = 0; i < 501; i++) {
      oversizedNotes[`q-${i}`] = `note ${i}`;
    }
    const oversizedJson = JSON.stringify({
      schema: BACKUP_SCHEMA,
      version: BACKUP_VERSION,
      exportedAtUtc: "2026-06-15T12:00:00Z",
      profileId: "pmc-poll-1",
      pins: { pinnedTaskIds: [], pinnedHideoutTargets: [], pinnedCraftIds: [] },
      preferences: { allocationPriority: "tasks_first", includeRepeatablesInItems: true },
      notes: oversizedNotes,
    });
    expect(parseSettingsBackupJson(oversizedJson)).toEqual({
      ok: false,
      error: "invalid_payload",
    });

    const statusRef = { value: "st-1" };
    const versions = makeVersions();
    let notesPostCount = 0;
    const fetchSpy = createMockFetch(() => versions, statusRef);
    const origImpl = fetchSpy.getMockImplementation()!;
    fetchSpy.mockImplementation(async (input: RequestInfo | URL, init?: RequestInit) => {
      const path = new URL(typeof input === "string" ? input : input.toString(), "http://localhost")
        .pathname;
      if (path === "/raidboard/api/settings/pins" && init?.method === "POST") {
        const body = JSON.parse(String(init.body));
        return jsonResponse({
          ok: true,
          profileId: "pmc-poll-1",
          pinnedTaskIds: body.pinnedTaskIds ?? [],
          pinnedHideoutTargets: body.pinnedHideoutTargets ?? [],
          pinnedCraftIds: body.pinnedCraftIds ?? [],
        });
      }
      if (path === "/raidboard/api/settings/notes") {
        if (init?.method === "POST") {
          notesPostCount++;
        }
        return jsonResponse({
          ok: true,
          profileId: "pmc-poll-1",
          notes: { "q-keep": "Existing note must survive" },
        });
      }
      return origImpl(input, init);
    });

    await startAndHydrateStore();
    expect(appStore.getState().taskNotes).toEqual({ "q-keep": "Existing note must survive" });

    const parsedNoNotes = parseSettingsBackupJson(
      JSON.stringify({
        schema: BACKUP_SCHEMA,
        version: BACKUP_VERSION,
        exportedAtUtc: "2026-06-15T12:00:00Z",
        profileId: "pmc-poll-1",
        pins: { pinnedTaskIds: ["q-imported"], pinnedHideoutTargets: [], pinnedCraftIds: [] },
        preferences: { allocationPriority: "hideout_first", includeRepeatablesInItems: false },
      })
    );
    expect(parsedNoNotes.ok).toBe(true);
    if (!parsedNoNotes.ok) return;
    expect(parsedNoNotes.data.notes).toBeUndefined();

    await appStore.importSettingsBackup(parsedNoNotes.data, "pmc-poll-1");
    expect(notesPostCount).toBe(0);
    expect(appStore.getState().taskNotes).toEqual({ "q-keep": "Existing note must survive" });
    expect(Array.from(appStore.getState().pinnedTaskIds)).toEqual(["q-imported"]);
  });

  it("openTaskDrawer/closeTaskDrawer uses history.back() when opened in-app and replaceState when deep-linked", async () => {
    const backSpy = vi.spyOn(window.history, "back").mockImplementation(() => {
      window.history.replaceState(null, "", "/raidboard?view=raid-prep");
      window.dispatchEvent(new PopStateEvent("popstate"));
    });
    const replaceSpy = vi.spyOn(window.history, "replaceState");

    window.history.replaceState(null, "", "/raidboard?view=raid-prep");
    const statusRef = { value: "st-1" };
    createMockFetch(() => makeVersions(), statusRef);
    await startAndHydrateStore();

    replaceSpy.mockClear();
    appStore.openTaskDrawer("q-first");
    expect(appStore.getState().route.task).toBe("q-first");

    // Switching inside an already-open drawer replaces in place instead of stacking history
    appStore.openTaskDrawer("q-second");
    expect(appStore.getState().route.task).toBe("q-second");
    expect(replaceSpy).toHaveBeenCalledTimes(1);

    // Closing calls history.back() so Browser Back won't reopen the dismissed drawer
    appStore.closeTaskDrawer();
    expect(backSpy).toHaveBeenCalledTimes(1);
    expect(appStore.getState().route.task).toBeNull();
  });

  it("automatic 3.5s polling stays alive when triggerIndexRebuild finishes while a pollTick is in-flight", async () => {
    const statusRef = { value: "st-1" };
    let holdNextVersions = false;
    let resolveVersions: ((res: Response) => void) | null = null;

    const fetchSpy = createMockFetch(() => makeVersions(), statusRef);
    const origImpl = fetchSpy.getMockImplementation()!;
    fetchSpy.mockImplementation((input: RequestInfo | URL, init?: RequestInit) => {
      const path = new URL(typeof input === "string" ? input : input.toString(), "http://localhost")
        .pathname;
      if (path === "/raidboard/api/versions" && holdNextVersions) {
        holdNextVersions = false;
        return new Promise<Response>((resolve) => {
          resolveVersions = resolve;
        });
      }
      if (path === "/raidboard/api/admin/rebuild" && init?.method === "POST") {
        return Promise.resolve(
          jsonResponse({
            ok: true,
            started: true,
            state: { state: "Building", startedUtc: null, completedUtc: null, lastError: null },
          })
        );
      }
      if (path === "/raidboard/api/admin/rebuild/status") {
        return Promise.resolve(
          jsonResponse({
            ok: true,
            state: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
          })
        );
      }
      return origImpl(input, init);
    });

    await startAndHydrateStore();

    // Start a 3.5s scheduled pollTick and hold its /api/versions response mid-flight
    holdNextVersions = true;
    await vi.advanceTimersByTimeAsync(3500);
    expect(resolveVersions).not.toBeNull();

    // Trigger rebuild -> rebuild finishes (increments refreshAllSeq)
    await appStore.triggerIndexRebuild();
    await vi.advanceTimersByTimeAsync(700);
    for (let i = 0; i < 20; i++) await Promise.resolve();

    // Now the stale pollTick resolves and exits early due to refreshAllSeq mismatch
    resolveVersions!(jsonResponse(makeVersions()));
    for (let i = 0; i < 10; i++) await Promise.resolve();

    // Automatic 3.5s polling MUST still fire!
    fetchSpy.mockClear();
    await vi.advanceTimersByTimeAsync(3500);
    const calledUrls = fetchSpy.mock.calls.map((c) => String(c[0]));
    expect(calledUrls).toContain("/raidboard/api/versions?profileId=pmc-poll-1");
  });
});

describe("Store concurrency, rollback, caching & active raid navigation", () => {
  beforeEach(() => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date(2026, 11, 22, 12, 0, 0));
    window.localStorage.clear();
    window.sessionStorage.clear();
    window.history.replaceState(null, "", "/raidboard?view=raid-prep");
    appStore.resetForTest();
  });

  afterEach(() => {
    appStore.destroy();
    vi.restoreAllMocks();
    vi.useRealTimers();
  });

  async function startReady(): Promise<void> {
    const readyPromise = waitForStoreCondition((s) => s.bootStage === "ready");
    appStore.start();
    await readyPromise;
  }

  it("exhausts rebuild polling retries cleanly (sets syncHealth='retrying', resumes normal polling) and stops on unexpected Idle state", async () => {
    let rebuildMode: "fail" | "idle" = "fail";
    let rebuildStatusCalls = 0;

    const api = installMockRaidBoardApi({
      routes: {
        "POST admin/rebuild": {
          ok: true,
          started: true,
          state: { state: "Building", startedUtc: null, completedUtc: null, lastError: null },
        },
        "GET admin/rebuild/status": () => {
          rebuildStatusCalls++;
          if (rebuildMode === "fail") {
            return { status: 500, body: { ok: false, error: "server_unavailable" } };
          }
          return {
            ok: true,
            state: { state: "Idle", startedUtc: null, completedUtc: null, lastError: null },
          };
        },
      },
    });

    await startReady();
    expect(appStore.getState().syncHealth).toBe("live");

    await appStore.triggerIndexRebuild();
    expect(appStore.getState().syncHealth).toBe("live");

    await vi.advanceTimersByTimeAsync(700);
    for (let i = 0; i < 6; i++) {
      await vi.advanceTimersByTimeAsync(1500);
    }
    await flushMicrotasks(12);

    expect(rebuildStatusCalls).toBe(7);
    expect(appStore.getState().syncHealth).toBe("retrying");

    api.clearRequests();
    await vi.advanceTimersByTimeAsync(5000);
    await flushMicrotasks(12);
    expect(api.requests.some((r) => r.routeKey === "versions")).toBe(true);
    expect(appStore.getState().syncHealth).toBe("live");

    rebuildMode = "idle";
    rebuildStatusCalls = 0;
    await appStore.triggerIndexRebuild();
    await vi.advanceTimersByTimeAsync(700);
    await flushMicrotasks(12);
    expect(rebuildStatusCalls).toBe(1);

    api.clearRequests();
    await vi.advanceTimersByTimeAsync(3500);
    await flushMicrotasks(12);
    expect(api.requests.some((r) => r.routeKey === "admin/rebuild/status")).toBe(false);
    expect(api.requests.some((r) => r.routeKey === "versions")).toBe(true);
  });

  it("prevents in-flight pollTick from overwriting selectLocale/saveTaskVisibility and preserves cached versions on failed selectLocale", async () => {
    let failLocalePost = false;
    let versionsDeferred = createDeferred<Response>();
    let holdNextVersions = false;

    const api = installMockRaidBoardApi({
      state: {
        localeSettings: {
          ok: true,
          currentLocaleCode: "en",
          availableLocaleCodes: ["en", "de"],
          enabledLocaleCodes: ["en", "de"],
        },
      },
      routes: {
        "GET versions": () => {
          if (holdNextVersions) {
            holdNextVersions = false;
            versionsDeferred = createDeferred<Response>();
            return versionsDeferred.promise;
          }
          return api.state.versions;
        },
        "POST settings/locale": (req: MockApiRequestRecord) => {
          if (failLocalePost) {
            failLocalePost = false;
            return { status: 500, body: { ok: false, error: "locale_failed" } };
          }
          const body = req.body as { localeCode: string };
          api.state.localeSettings = {
            ...api.state.localeSettings,
            currentLocaleCode: body.localeCode,
          };
          return { ok: true, localeCode: body.localeCode, kicked: false };
        },
        "POST settings/task-visibility": (req: MockApiRequestRecord) => {
          const body = req.body as Record<string, unknown>;
          api.state.taskVisibility = {
            ...api.state.taskVisibility,
            showArenaTasks: Boolean(body.showArenaTasks ?? true),
          };
          return { ok: true, kicked: false, ...api.state.taskVisibility };
        },
      },
    });

    await startReady();
    const initialVersions = {
      status: appStore.getState().statusVersion,
      items: appStore.getState().itemsVersion,
      hideout: appStore.getState().hideoutVersion,
      skills: appStore.getState().skillsVersion,
      achievements: appStore.getState().achievementsVersion,
    };

    // Failed selectLocale must NOT wipe cached version strings
    failLocalePost = true;
    await expect(appStore.selectLocale("de")).rejects.toThrow();
    expect(appStore.getState().localeSettings?.currentLocaleCode).toBe("en");
    expect(appStore.getState().statusVersion).toBe(initialVersions.status);
    expect(appStore.getState().itemsVersion).toBe(initialVersions.items);
    expect(appStore.getState().hideoutVersion).toBe(initialVersions.hideout);
    expect(appStore.getState().skillsVersion).toBe(initialVersions.skills);
    expect(appStore.getState().achievementsVersion).toBe(initialVersions.achievements);

    // Stale pollTick must not overwrite saveTaskVisibility
    holdNextVersions = true;
    const stalePoll = appStore.pollTick(false);
    await flushMicrotasks();

    await appStore.saveTaskVisibility({ showArenaTasks: false });
    expect(appStore.getState().taskVisibility?.showArenaTasks).toBe(false);

    versionsDeferred.resolve(
      mockJsonResponse(makeVersionsResponse({ settingsVersion: "set-stale-2" }))
    );
    await stalePoll;
    expect(appStore.getState().taskVisibility?.showArenaTasks).toBe(false);

    // Stale pollTick must not overwrite selectLocale
    holdNextVersions = true;
    const staleLocalePoll = appStore.pollTick(false);
    await flushMicrotasks();

    await appStore.selectLocale("de");
    expect(appStore.getState().localeSettings?.currentLocaleCode).toBe("de");

    versionsDeferred.resolve(mockJsonResponse(makeVersionsResponse({ indexVersion: "idx-old" })));
    await staleLocalePoll;
    expect(appStore.getState().localeSettings?.currentLocaleCode).toBe("de");
  });

  it("rolls back rapid profile switch failure to committed profile A, clears prior profile state mid-flight, keeps polling alive, and ignores stale catalog metadata", async () => {
    const { index, meta } = makeTestIndex([makeTask({ taskId: "q-valid", title: "Debut" })]);
    const profiles = [
      { profileId: "pmc-a", nickname: "Alpha", side: "Usec", level: 15, experience: 120_000 },
      { profileId: "pmc-b", nickname: "Bravo", side: "Bear", level: 22, experience: 200_000 },
      { profileId: "pmc-c", nickname: "Charlie", side: "Usec", level: 30, experience: 300_000 },
    ];
    let setProfileBDeferred: ReturnType<typeof createDeferred<Response>> | null = null;
    let holdNextMetaForA = false;
    let metaForADeferred: ReturnType<typeof createDeferred<Response>> | null = null;
    let currentVersions = makeVersionsResponse({
      profileId: "pmc-a",
      indexVersion: meta.indexVersion,
    });

    const api = installMockRaidBoardApi({
      state: {
        profile: profiles[0],
        meta,
        index,
        versions: currentVersions,
        profiles: { selectedProfileId: "pmc-a", profiles },
        pins: {
          ok: true,
          profileId: "pmc-a",
          initialized: true,
          pinnedTaskIds: ["q-alpha-1"],
          pinnedHideoutTargets: [],
          pinnedCraftIds: [],
          pinnedItemTpls: [],
        },
      },
      routes: {
        "GET versions": () => currentVersions,
        "GET items": (req: MockApiRequestRecord) => {
          const pid = req.searchParams.get("profileId") || "pmc-a";
          return {
            ...api.state.items,
            itemsVersion: `it-${pid}`,
            profile: profiles.find((p) => p.profileId === pid) ?? profiles[0],
            items:
              pid === "pmc-a"
                ? [{ templateId: "tpl-alpha-secret", count: 7, foundInRaid: true }]
                : [{ templateId: "tpl-bravo-only", count: 1, foundInRaid: false }],
          };
        },
        "GET status": (req: MockApiRequestRecord) => {
          const pid = req.searchParams.get("profileId") || "pmc-a";
          return {
            ...api.state.status,
            statusVersion: `st-${pid}`,
            profile: profiles.find((p) => p.profileId === pid) ?? profiles[0],
          };
        },
        "GET meta": (req: MockApiRequestRecord) => {
          if (holdNextMetaForA && req.searchParams.get("profileId") === "pmc-a") {
            holdNextMetaForA = false;
            metaForADeferred = createDeferred<Response>();
            return metaForADeferred.promise;
          }
          return meta;
        },
        "POST settings/profile": (req: MockApiRequestRecord) => {
          const body = req.body as { profileId: string };
          if (body.profileId === "pmc-b") {
            setProfileBDeferred = createDeferred<Response>();
            return setProfileBDeferred.promise;
          }
          if (body.profileId === "pmc-c") {
            return { status: 500, body: { ok: false, error: "profile_not_found" } };
          }
          return { ok: true, profile: profiles[0] };
        },
      },
    });

    // Stale ?task=nonexistent-task param is sanitized on boot
    window.history.replaceState(null, "", "/raidboard?view=raid-prep&task=nonexistent-task");
    await startReady();
    expect(appStore.getState().route.task).toBeNull();
    expect(appStore.getState().activeProfile?.profileId).toBe("pmc-a");
    expect(appStore.getState().pinnedTaskIds.has("q-alpha-1")).toBe(true);
    expect(appStore.getState().inventoryStacks[0]?.templateId).toBe("tpl-alpha-secret");

    appStore.openStoryChapter("tour");
    appStore.openOperationalTask(TEST_TRADER_IDS.PRAPOR, "op-1");

    // Start switching to B -> clears private profile data & contextual route immediately
    const switchB = appStore.selectProfile("pmc-b");
    await flushMicrotasks();
    expect(appStore.getState().activeProfile).toBeNull();
    expect(appStore.getState().inventoryStacks).toEqual([]);
    expect(appStore.getState().route.chapter).toBeNull();
    expect(appStore.getState().selectedOperationalTaskId).toBeNull();

    // Immediately attempt switch to C which fails -> rolls back to committed profile A
    await appStore.selectProfile("pmc-c");
    expect(appStore.getState().activeProfile?.profileId).toBe("pmc-a");
    expect(appStore.getState().selectedProfileId).toBe("pmc-a");
    expect(appStore.getState().pinnedTaskIds.has("q-alpha-1")).toBe(true);
    expect(appStore.getState().syncHealth).toBe("retrying");

    // Late resolution of old B request is ignored
    setProfileBDeferred!.resolve(mockJsonResponse({ ok: true, profile: profiles[1] }));
    await switchB;
    expect(appStore.getState().activeProfile?.profileId).toBe("pmc-a");

    // Trigger stale refreshIndexOnly for pmc-a via pollTick with bumped indexVersion, then switch to pmc-b
    holdNextMetaForA = true;
    currentVersions = makeVersionsResponse({
      profileId: "pmc-a",
      indexVersion: "idx-trigger-stale",
    });
    const stalePoll = appStore.pollTick(false);
    await flushMicrotasks(8);
    expect(metaForADeferred).not.toBeNull();

    currentVersions = makeVersionsResponse({ profileId: "pmc-b", indexVersion: meta.indexVersion });
    const switchB2 = appStore.selectProfile("pmc-b");
    await flushMicrotasks();
    setProfileBDeferred!.resolve(mockJsonResponse({ ok: true, profile: profiles[1] }));
    await switchB2;
    expect(appStore.getState().activeProfile?.profileId).toBe("pmc-b");
    expect(appStore.getState().inventoryStacks[0]?.templateId).toBe("tpl-bravo-only");

    // Resolving stale pmc-a meta with distinct indexVersion must NOT commit onto pmc-b
    metaForADeferred!.resolve(mockJsonResponse({ ...meta, indexVersion: "idx-stale-from-a" }));
    await stalePoll;
    expect(appStore.getState().meta?.indexVersion).toBe(meta.indexVersion);

    // 3.5s automatic polling remains armed for pmc-b
    api.clearRequests();
    await vi.advanceTimersByTimeAsync(3500);
    expect(
      api.requests.some((r) => r.url.includes("/raidboard/api/versions?profileId=pmc-b"))
    ).toBe(true);
  });

  it("rolls back raidPrepPinnedOnly on pin clear failure, resyncs pins via pinsNeedsRetry, rejects 409 note cap, ignores legacy localStorage, and aborts delayed backup import on profile switch", async () => {
    let failTaskPinPost = false;
    let noteCapExceeded = false;
    const profiles = [
      { profileId: "pmc-a", nickname: "Alpha", side: "Usec", level: 12, experience: 80_000 },
      { profileId: "pmc-b", nickname: "Bravo", side: "Bear", level: 15, experience: 100_000 },
    ];

    window.localStorage.setItem("nrc:pins:v2:pmc-a", JSON.stringify(["q-stale-local"]));
    window.localStorage.setItem(
      "nrc:notes:v1:pmc-a",
      JSON.stringify({ "q-note-1": "Stale deleted local note" })
    );

    const api = installMockRaidBoardApi({
      state: {
        profile: profiles[0],
        profiles: { selectedProfileId: "pmc-a", profiles },
        pins: {
          ok: true,
          profileId: "pmc-a",
          initialized: true,
          pinnedTaskIds: ["q-alpha-1"],
          pinnedHideoutTargets: [],
          pinnedCraftIds: [],
          pinnedItemTpls: [],
        },
      },
      routes: {
        "POST settings/pins": (req: MockApiRequestRecord) => {
          const body = req.body as {
            pinnedTaskIds?: string[];
            pinnedHideoutTargets?: string[];
          };
          if (body.pinnedTaskIds !== undefined && failTaskPinPost) {
            return { status: 500, body: { ok: false, error: "disk_error" } };
          }
          if (body.pinnedTaskIds !== undefined) {
            api.state.pins = { ...api.state.pins, pinnedTaskIds: body.pinnedTaskIds };
          }
          if (body.pinnedHideoutTargets !== undefined) {
            api.state.pins = { ...api.state.pins, pinnedHideoutTargets: body.pinnedHideoutTargets };
          }
          return api.state.pins;
        },
        "POST settings/notes": (req: MockApiRequestRecord) => {
          if (noteCapExceeded) {
            return { status: 409, body: { ok: false, error: "note_limit_reached" } };
          }
          const body = req.body as {
            taskId?: string;
            note?: string;
            notes?: Record<string, string>;
          };
          const nextNotes =
            body.notes ??
            (body.taskId && body.note?.trim() ? { [body.taskId]: body.note.trim() } : {});
          api.state.notes = {
            ok: true,
            profileId: api.state.profile.profileId,
            initialized: true,
            notes: nextNotes,
          };
          return api.state.notes;
        },
      },
    });

    await startReady();

    // Server-stored pins/notes ignore legacy localStorage
    expect(Array.from(appStore.getState().pinnedTaskIds)).toEqual(["q-alpha-1"]);
    expect(appStore.getState().taskNotes).toEqual({});

    // raidPrepPinnedOnly rolls back on clearPinnedTasks failure
    appStore.setRaidPrepPinnedOnly(true);
    failTaskPinPost = true;
    appStore.clearPinnedTasks();
    expect(appStore.getState().raidPrepPinnedOnly).toBe(false);
    await flushMicrotasks(12);
    expect(appStore.getState().raidPrepPinnedOnly).toBe(true);
    expect(Array.from(appStore.getState().pinnedTaskIds)).toEqual(["q-alpha-1"]);
    expect(appStore.getState().syncHealth).toBe("retrying");

    // Overlapping cross-domain pin failure sets pinsNeedsRetry and next pollTick resyncs
    appStore.togglePinnedTask("q-unsaved-phantom");
    appStore.togglePinHideout(10, 1);
    await flushMicrotasks(12);
    expect(appStore.getState().pinnedHideoutTargets.has("10:1")).toBe(true);

    await appStore.pollTick(false);
    expect(Array.from(appStore.getState().pinnedTaskIds)).toEqual(["q-alpha-1"]);
    expect(appStore.getState().pinnedHideoutTargets.has("10:1")).toBe(true);
    expect(appStore.getState().syncHealth).toBe("live");
    failTaskPinPost = false;

    // 409 note_limit_reached rejects and rolls back optimistic note
    noteCapExceeded = true;
    const capRes = await appStore.setTaskNote("q-note-1", "501st note");
    expect(capRes).toEqual({ ok: false, error: "note_limit_reached" });
    expect(appStore.getState().taskNotes["q-note-1"]).toBeUndefined();
    noteCapExceeded = false;

    // Delayed backup import started on pmc-a aborts if profile switches to pmc-b mid-read
    const fileTextDeferred = createDeferred<string>();
    const delayedFile = { text: () => fileTextDeferred.promise } as unknown as File;
    const importPromise = appStore.importSettingsBackup(delayedFile);
    await appStore.selectProfile("pmc-b");
    fileTextDeferred.resolve(
      JSON.stringify(
        buildSettingsBackupPayload({
          selectedProfileId: "pmc-a",
          pinnedTaskIds: ["q-leaked"],
          pinnedHideoutTargets: [],
          pinnedCraftIds: [],
          allocationPriority: "tasks_first",
          includeRepeatablesInItems: true,
          taskNotes: { "q-leaked": "Alpha private note" },
        })
      )
    );
    await importPromise;
    expect(appStore.getState().selectedProfileId).toBe("pmc-b");
    expect(appStore.getState().pinnedTaskIds.has("q-leaked")).toBe(false);
    expect(appStore.getState().taskNotes["q-leaked"]).toBeUndefined();
  });

  it("caches storyIndex in sessionStorage and rejects corrupt payloads missing required sections", () => {
    const version = "story-cache-v1";
    const key = `${STORY_INDEX_CACHE_PREFIX}${version}`;
    const valid: StoryIndexResponseDto = makeStoryFixture({
      storyIndex: { storyIndexVersion: version },
    }).storyIndex;

    window.sessionStorage.setItem(key, JSON.stringify(valid));
    expect(readCachedStoryIndex(version)).toEqual(valid);

    window.sessionStorage.clear();
    window.localStorage.setItem(key, JSON.stringify(valid));
    expect(readCachedStoryIndex(version)).toBeNull();
    window.localStorage.clear();

    const corruptPayloads: unknown[] = [
      { ...valid, evidenceCatalog: { minorItems: [] } },
      (({ tapes: _t, ...rest }) => rest)(valid),
      (({ advisories: _a, ...rest }) => rest)(valid),
      (({ decisionForks: _d, ...rest }) => rest)(valid),
    ];
    for (const payload of corruptPayloads) {
      window.sessionStorage.setItem(key, JSON.stringify(payload));
      expect(readCachedStoryIndex(version)).toBeNull();
      expect(window.sessionStorage.getItem(key)).toBeNull();
    }
  });

  it("applies storySpoilerMode on successful backup import and aborts cleanly without committing on server failure", async () => {
    let failPinsSave = true;
    installMockRaidBoardApi({
      routes: {
        "POST settings/pins": (req: MockApiRequestRecord) => {
          if (failPinsSave) {
            return { status: 500, body: { ok: false, error: "save_error" } };
          }
          const body = req.body as { pinnedTaskIds?: string[] };
          return {
            ok: true,
            profileId: "pmc-test-1",
            pinnedTaskIds: body.pinnedTaskIds ?? [],
            pinnedHideoutTargets: [],
            pinnedCraftIds: [],
          };
        },
      },
    });

    await startReady();
    appStore.setStorySpoilerMode("progressive");

    const backup = buildSettingsBackupPayload({
      selectedProfileId: "pmc-test-1",
      pinnedTaskIds: ["q-1"],
      pinnedHideoutTargets: [],
      pinnedCraftIds: [],
      allocationPriority: "hideout_first",
      includeRepeatablesInItems: false,
      storySpoilerMode: "full",
      taskNotes: { "q-1": "Bring key" },
    });

    const failed = await appStore.importSettingsBackup(backup, "pmc-test-1");
    expect(failed).toEqual({ ok: false, error: "save_failed" });
    expect(appStore.getState().syncHealth).toBe("retrying");
    expect(appStore.getState().pinnedTaskIds.has("q-1")).toBe(false);
    expect(appStore.getState().storySpoilerMode).toBe("progressive");

    failPinsSave = false;
    const ok = await appStore.importSettingsBackup(backup, "pmc-test-1");
    expect(ok.ok).toBe(true);
    expect(appStore.getState().storySpoilerMode).toBe("full");
    expect(appStore.getState().pinnedTaskIds.has("q-1")).toBe(true);
  });

  it("propagates Story 503 as ApiError, refreshes /api/meta on storyIndexVersion bump, normalizes ?map=Customs, and cleans corrupt recap JSON", async () => {
    const spy503 = vi
      .spyOn(globalThis, "fetch")
      .mockResolvedValue(mockJsonResponse({ ok: false, error: "index_unavailable_building" }, 503));
    await expect(fetchStoryIndex("pmc-test-1")).rejects.toBeInstanceOf(ApiError);
    await expect(fetchStoryStatus("pmc-test-1")).rejects.toBeInstanceOf(ApiError);
    spy503.mockRestore();

    window.history.replaceState(null, "", "/raidboard?view=raid-prep&map=Customs");
    window.localStorage.setItem(`${RECAP_FEED_PREFIX}pmc-test-1`, "{corrupt-json");

    const api = installMockRaidBoardApi();
    await startReady();
    expect(appStore.getState().route.map).toBe("bigmap");
    expect(appStore.getState().storyIndexVersion).toBe("story-idx-1");
    expect(window.localStorage.getItem(`${RECAP_FEED_PREFIX}pmc-test-1`)).toBeNull();

    api.clearRequests();
    api.state.storyIndex = makeStoryFixture({
      storyIndex: { storyIndexVersion: "story-idx-2" },
    }).storyIndex;
    api.state.versions = { ...api.state.versions, storyIndexVersion: "story-idx-2" };
    await appStore.pollTick(false);
    expect(api.requests.some((r) => r.routeKey === "story/index")).toBe(true);
    expect(api.requests.some((r) => r.routeKey === "meta")).toBe(true);
    expect(appStore.getState().storyIndexVersion).toBe("story-idx-2");
  });

  it("skips pins/notes on zero-profile boot, recovers automatically from bootStage='error', clears activeProfile on failing poll profileChanged, and handles active raid jump/auto-switch", async () => {
    let failMetaOnce = true;
    const api = installMockRaidBoardApi({
      state: {
        profiles: { selectedProfileId: "", profiles: [] },
        status: {
          apiVersion: "1.1.0",
          indexVersion: "idx-test-1",
          statusVersion: "",
          generatedAtUtc: "2026-01-01T00:00:00Z",
          stats: {
            taskCount: 0,
            objectiveCount: 0,
            completeObjectiveCount: 0,
            inProgressObjectiveCount: 0,
            unknownObjectiveCount: 0,
          },
          profile: { profileId: "", nickname: "", side: "", level: 0 },
          traders: [],
          tasks: [],
          repeatableTasks: [],
        },
      },
      routes: {
        "GET meta": () => {
          if (failMetaOnce) {
            failMetaOnce = false;
            return { status: 500, body: { ok: false, error: "internal_error" } };
          }
          return api.state.meta;
        },
      },
    });

    const errPromise = waitForStoreCondition((s) => s.bootStage === "error");
    appStore.start();
    await errPromise;
    expect(appStore.getState().bootStage).toBe("error");

    api.clearRequests();
    const readyPromise = waitForStoreCondition((s) => s.bootStage === "ready");
    await vi.advanceTimersByTimeAsync(5000);
    await readyPromise;
    expect(api.requests.some((r) => r.routeKey === "settings/pins")).toBe(false);
    expect(api.requests.some((r) => r.routeKey === "settings/notes")).toBe(false);

    // Poll-detected profileChanged with failing /api/status clears activeProfile to null
    appStore.applyTestState({
      selectedProfileId: "pmc-a",
      activeProfile: { profileId: "pmc-a", nickname: "Alpha", side: "Usec", level: 10 },
    });
    api.state.versions = { ...api.state.versions, profileId: "pmc-b", statusVersion: "st-pmc-b" };
    api.setRoute("GET status", (req: MockApiRequestRecord) =>
      req.searchParams.get("profileId") === "pmc-b"
        ? { status: 500, body: { ok: false, error: "status_unavailable" } }
        : api.state.status
    );
    await appStore.pollTick(false);
    expect(appStore.getState().activeProfile).toBeNull();
    expect(appStore.getState().syncHealth).toBe("retrying");

    // Active raid navigation normalizes sandbox_high -> sandbox and respects autoFocusRaidMap
    const initialRoute = appStore.getState().route;
    appStore.applyTestState({
      inRaid: true,
      inRaidLocation: "sandbox_high",
      inRaidCharacter: "scav",
      autoFocusRaidMap: false,
    });
    expect(appStore.getState().route).toEqual(initialRoute);

    appStore.jumpToActiveRaid();
    expect(appStore.getState()).toMatchObject({
      route: { view: "raid-prep", map: "sandbox" },
      raidPrepMode: "scav",
    });

    appStore.applyTestState({
      inRaid: false,
      autoFocusRaidMap: true,
      raidPrepMode: "pmc",
      route: initialRoute,
    });
    appStore.applyTestState({ inRaid: true });
    expect(appStore.getState().raidPrepMode).toBe("scav");
    appStore.setRaidPrepMode("pmc");
    appStore.applyTestState({ inRaid: true });
    expect(appStore.getState().raidPrepMode).toBe("pmc");
  });

  it("handles selectLocale with kicked rebuild, saveTaskVisibility optimistic update + rollback + kicked rebuild, and Building->Failed rebuild polling", async () => {
    let rebuildState: "Building" | "Ready" | "Failed" = "Building";
    let failVisPost = false;
    let visKicked = true;

    const api = installMockRaidBoardApi({
      state: {
        localeSettings: {
          ok: true,
          currentLocaleCode: "en",
          availableLocaleCodes: ["en", "ru"],
          enabledLocaleCodes: ["en", "ru"],
        },
      },
      routes: {
        "POST settings/locale": (req: MockApiRequestRecord) => {
          const body = req.body as { localeCode: string };
          api.state.localeSettings = {
            ...api.state.localeSettings,
            currentLocaleCode: body.localeCode,
          };
          return { ok: true, localeCode: body.localeCode, kicked: true };
        },
        "POST settings/task-visibility": (req: MockApiRequestRecord) => {
          if (failVisPost) {
            return { status: 500, body: { ok: false, error: "vis_error" } };
          }
          const body = req.body as Record<string, unknown>;
          api.state.taskVisibility = {
            ...api.state.taskVisibility,
            ...body,
          };
          return { ok: true, kicked: visKicked, ...api.state.taskVisibility };
        },
        "POST admin/rebuild": {
          ok: true,
          started: true,
          state: {
            state: "Building",
            startedUtc: "2026-12-22T12:00:00Z",
            completedUtc: null,
            lastError: null,
          },
        },
        "GET admin/rebuild/status": () => ({
          ok: true,
          state: {
            state: rebuildState,
            startedUtc: "2026-12-22T12:00:00Z",
            completedUtc: rebuildState === "Ready" ? "2026-12-22T12:00:02Z" : null,
            lastError: rebuildState === "Failed" ? "index_corrupt" : null,
          },
        }),
      },
    });

    const isolated = createAppStore();
    try {
      const ready = waitForStoreCondition((s) => s.bootStage === "ready", isolated);
      isolated.start();
      await ready;

      // 1. selectLocale with kicked=true enters Building and polls until Ready
      await isolated.selectLocale("ru");
      expect(isolated.getState().localeSettings?.currentLocaleCode).toBe("ru");
      expect(isolated.getState().rebuildState?.state).toBe("Building");

      // First poll sees Building -> schedules 900ms follow-up
      await vi.advanceTimersByTimeAsync(700);
      await flushMicrotasks(8);
      expect(isolated.getState().rebuildState?.state).toBe("Building");

      // Second poll sees Ready -> refreshes all snapshots and restores syncHealth="live"
      rebuildState = "Ready";
      await vi.advanceTimersByTimeAsync(900);
      await flushMicrotasks(16);
      expect(isolated.getState().rebuildState?.state).toBe("Ready");
      expect(isolated.getState().syncHealth).toBe("live");

      // 2. saveTaskVisibility error rolls back optimistic state and rethrows
      failVisPost = true;
      await expect(isolated.saveTaskVisibility({ christmasMode: "show" })).rejects.toThrow();
      expect(isolated.getState().taskVisibility?.christmasMode).toBe("auto");
      failVisPost = false;

      // 3. saveTaskVisibility with kicked=true triggers rebuild polling (Building -> Failed)
      visKicked = true;
      rebuildState = "Building";
      await isolated.saveTaskVisibility({ halloweenMode: "hide" });
      expect(isolated.getState().taskVisibility?.halloweenMode).toBe("hide");
      expect(isolated.getState().rebuildState?.state).toBe("Building");

      // Transition to Failed during polling -> sets syncHealth="retrying" when syncing and stops rebuild poll
      isolated.applyTestState({ syncHealth: "syncing" });
      rebuildState = "Failed";
      await vi.advanceTimersByTimeAsync(700);
      await flushMicrotasks(12);
      expect(isolated.getState().rebuildState?.state).toBe("Failed");
      expect(isolated.getState().rebuildState?.lastError).toBe("index_corrupt");
      expect(isolated.getState().syncHealth).toBe("retrying");

      // Normal polling resumes after Failed rebuild
      api.clearRequests();
      await vi.advanceTimersByTimeAsync(3500);
      await flushMicrotasks(12);
      expect(api.requests.some((r) => r.routeKey === "versions")).toBe(true);
    } finally {
      isolated.destroy();
    }
  });

  it("handles importSettingsBackup partial failures (notes save failure and taskVisibility save failure)", async () => {
    let failNotesPost = true;
    let failVisibilityPost = false;

    installMockRaidBoardApi({
      routes: {
        "POST settings/notes": (req: MockApiRequestRecord) => {
          if (failNotesPost) {
            return { status: 500, body: { ok: false, error: "notes_io_error" } };
          }
          const body = req.body as { notes?: Record<string, string> };
          return {
            ok: true,
            profileId: "pmc-test-1",
            initialized: true,
            notes: body.notes ?? {},
          };
        },
        "POST settings/task-visibility": () => {
          if (failVisibilityPost) {
            return { status: 500, body: { ok: false, error: "vis_io_error" } };
          }
          return {
            ok: true,
            kicked: false,
            christmasMode: "show",
            halloweenMode: "auto",
            mortarStrikesMode: "auto",
            otherEventsMode: "auto",
            showArenaTasks: false,
          };
        },
      },
    });

    await startReady();

    const backupWithNotesAndVis = buildSettingsBackupPayload({
      selectedProfileId: "pmc-test-1",
      pinnedTaskIds: ["q-partial-1"],
      pinnedHideoutTargets: [],
      pinnedCraftIds: [],
      allocationPriority: "hideout_first",
      includeRepeatablesInItems: false,
      taskNotes: { "q-partial-1": "Must survive" },
      taskVisibility: {
        christmasMode: "show",
        showArenaTasks: false,
      },
    });

    // Case 1: pins save succeeds, notes replace fails -> returns save_failed, syncHealth="retrying", pins applied, notes unchanged
    const notesFail = await appStore.importSettingsBackup(backupWithNotesAndVis, "pmc-test-1");
    expect(notesFail).toEqual({ ok: false, error: "save_failed" });
    expect(appStore.getState().syncHealth).toBe("retrying");
    expect(appStore.getState().pinnedTaskIds.has("q-partial-1")).toBe(true);
    expect(appStore.getState().taskNotes["q-partial-1"]).toBeUndefined();

    // Case 2: pins & notes succeed, taskVisibility save fails -> returns save_failed, syncHealth="retrying", notes applied
    failNotesPost = false;
    failVisibilityPost = true;
    const visFail = await appStore.importSettingsBackup(backupWithNotesAndVis, "pmc-test-1");
    expect(visFail).toEqual({ ok: false, error: "save_failed" });
    expect(appStore.getState().syncHealth).toBe("retrying");
    expect(appStore.getState().taskNotes["q-partial-1"]).toBe("Must survive");
    expect(appStore.getState().allocationPriority).toBe("hideout_first");
  });

  it("auto-opens In-Raid View on raidStarted when autoInRaidHud is enabled and resets checks/HUD on raidEnded", async () => {
    vi.useFakeTimers();
    let inRaid = false;
    let inRaidLocation: string | null = null;

    installMockRaidBoardApi({
      routes: {
        "GET versions": () =>
          makeVersionsResponse({
            inRaid,
            inRaidLocation,
            inRaidCharacter: "pmc",
          }),
      },
    });

    await startReady();
    appStore.setAutoInRaidHud(true);
    appStore.toggleInRaidCheck("obj:q1:o1");
    expect(appStore.getState().inRaidHudOpen).toBe(false);
    expect(appStore.getState().inRaidCheckedKeys.size).toBe(1);

    // Raid starts -> auto-opens In-Raid View and clears stale scratch checks
    inRaid = true;
    inRaidLocation = "bigmap";
    await vi.advanceTimersByTimeAsync(3500);
    await flushMicrotasks(12);
    expect(appStore.getState().inRaid).toBe(true);
    expect(appStore.getState().inRaidHudOpen).toBe(true);
    expect(appStore.getState().inRaidCheckedKeys.size).toBe(0);

    // User ticks a mid-raid scratch objective
    appStore.toggleInRaidCheck("obj:q1:o2");
    expect(appStore.getState().inRaidCheckedKeys.has("obj:q1:o2")).toBe(true);

    // Raid ends -> closes In-Raid View and clears scratch checks (poll interval is slower in-raid)
    inRaid = false;
    inRaidLocation = null;
    await vi.advanceTimersByTimeAsync(16_000);
    await flushMicrotasks(12);
    expect(appStore.getState().inRaid).toBe(false);
    expect(appStore.getState().inRaidHudOpen).toBe(false);
    expect(appStore.getState().inRaidCheckedKeys.size).toBe(0);
  });

  it("auto-unpins completed tasks, built hideout stages, unlocked craft unlocks, and unlocked achievements while preserving standalone item pins", async () => {
    const qDone = makeTask({ taskId: "q-done", title: "Finished Quest" });
    const qActive = makeTask({ taskId: "q-active", title: "Active Quest" });
    const { index, meta } = makeTestIndex([qDone, qActive]);

    installMockRaidBoardApi({
      state: {
        meta,
        index,
        versions: makeVersionsResponse({
          indexVersion: meta.indexVersion,
          statusVersion: "st-auto-1",
          hideoutVersion: "hd-auto-1",
          achievementsVersion: "ach-auto-1",
        }),
        status: {
          apiVersion: "1.1.0",
          indexVersion: meta.indexVersion,
          statusVersion: "st-auto-1",
          generatedAtUtc: "2026-01-01T00:00:00Z",
          profile: { profileId: "pmc-test-1", nickname: "Tester", side: "Usec", level: 20 },
          stats: {
            taskCount: 2,
            objectiveCount: 0,
            completeObjectiveCount: 0,
            inProgressObjectiveCount: 0,
            unknownObjectiveCount: 0,
          },
          traders: [],
          tasks: [
            {
              taskId: "q-done",
              status: TaskStatus.Success,
              completedConditionIds: [],
              objectives: [],
            },
            {
              taskId: "q-active",
              status: TaskStatus.Started,
              completedConditionIds: [],
              objectives: [],
            },
          ],
          repeatableTasks: [],
        },
        hideout: {
          apiVersion: "1.1.0",
          hideoutVersion: "hd-auto-1",
          generatedAtUtc: "2026-01-01T00:00:00Z",
          profile: { profileId: "pmc-test-1", nickname: "Tester", side: "Usec", level: 20 },
          areas: [
            {
              type: 10,
              name: "Workbench",
              currentLevel: 2,
              maxLevel: 3,
              progress01: 0.66,
              isConstructing: false,
              currentStageDescription: "",
              nextStage: null,
              upcomingStages: [],
            },
          ],
          craftRecipes: [
            {
              recipeId: "craft-unlocked-now",
              areaType: 10,
              areaName: "Workbench",
              requiredAreaLevel: 2,
              productionTimeSeconds: 1800,
              endProductTpl: "tpl-ammo",
              endProductLabel: "Ammo",
              count: 60,
              isLocked: false,
              requiredTaskIds: [],
              ingredients: [],
            },
          ],
          activeCrafts: [],
        },
        achievements: {
          apiVersion: "1.1.0",
          achievementsVersion: "ach-auto-1",
          generatedAtUtc: "2026-01-01T00:00:00Z",
          profile: { profileId: "pmc-test-1", nickname: "Tester", side: "Usec", level: 20 },
          summary: {
            total: 1,
            unlocked: 1,
            commonTotal: 1,
            commonUnlocked: 1,
            rareTotal: 0,
            rareUnlocked: 0,
            legendaryTotal: 0,
            legendaryUnlocked: 0,
          },
          achievements: [
            {
              achievementId: "ach-done",
              index: 0,
              name: "Welcome to Tarkov",
              description: "Die once.",
              rarity: "Common",
              side: "All",
              hidden: false,
              showConditions: true,
              showProgress: false,
              isCustom: false,
              isUnobtainable: false,
              isUnlocked: true,
              unlockedAtUnix: 1700000000,
              progressPercent: 100,
              progressBarEnabled: false,
              imageUrl: null,
              conditions: [],
              rewards: [],
            },
          ],
        },
        pins: {
          ok: true,
          profileId: "pmc-test-1",
          initialized: true,
          pinnedTaskIds: ["q-done", "q-active"],
          pinnedHideoutTargets: ["10:2", "10:3"],
          pinnedCraftIds: ["craft-unlocked-now"],
          pinnedCraftUnlockIds: ["craft-unlocked-now"],
          pinnedItemTpls: ["tpl-standalone-item"],
          pinnedAchievementIds: ["ach-done"],
          pinnedEndingId: null,
        },
      },
    });

    await startReady();
    await flushMicrotasks(12);

    const st = appStore.getState();
    // Completed objectives auto-unpinned:
    expect(st.pinnedTaskIds.has("q-done")).toBe(false);
    expect(st.pinnedTaskIds.has("q-active")).toBe(true);
    expect(st.pinnedHideoutTargets.has("10:2")).toBe(false);
    expect(st.pinnedHideoutTargets.has("10:3")).toBe(true);
    expect(st.pinnedCraftUnlockIds.has("craft-unlocked-now")).toBe(false);
    expect(st.pinnedAchievementIds.has("ach-done")).toBe(false);
    // Standalone item pins and active craft ingredient pins are NEVER auto-unpinned:
    expect(st.pinnedItemTpls.has("tpl-standalone-item")).toBe(true);
    expect(st.pinnedCraftIds.has("craft-unlocked-now")).toBe(true);
  });

  it("isolates remote client profile/locale locally and resets checklist on Fika map transit", async () => {
    const store = createAppStore();
    const { index, meta } = makeTestIndex([makeTask({ taskId: "q-1" })], {
      meta: { isFikaServer: true, isRemoteClient: true },
    });

    window.localStorage.setItem("nrc:selectedProfileId:v1", "pmc-b");
    const api = installMockRaidBoardApi({
      state: {
        profile: { profileId: "pmc-b", nickname: "Guest", side: "Bear", level: 15 },
        meta,
        index,
        profiles: {
          selectedProfileId: "pmc-a",
          profiles: [
            { profileId: "pmc-a", nickname: "Host", side: "Usec", level: 20, isOnline: true },
            { profileId: "pmc-b", nickname: "Guest", side: "Bear", level: 15, isOnline: true },
          ],
        },
        versions: makeVersionsResponse({
          indexVersion: meta.indexVersion,
          profileId: "pmc-b",
          inRaid: true,
          inRaidLocation: "bigmap",
          inRaidCharacter: "pmc",
          fikaRaid: {
            isHeadless: true,
            matchStatus: "in_game",
            squadmates: [{ profileId: "pmc-a", nickname: "Host" }],
          },
        }),
      },
      routes: {
        "GET status": (req: MockApiRequestRecord) => {
          const requestedPid = req.searchParams.get("profileId") ?? "pmc-b";
          const isHost = requestedPid === "pmc-a";
          return {
            apiVersion: "1.0.0",
            indexVersion: meta.indexVersion,
            statusVersion: `st-${requestedPid}`,
            generatedAtUtc: "2026-06-15T12:00:00Z",
            stats: {
              taskCount: 0,
              objectiveCount: 0,
              completeObjectiveCount: 0,
              inProgressObjectiveCount: 0,
              unknownObjectiveCount: 0,
            },
            profile: isHost
              ? { profileId: "pmc-a", nickname: "Host", side: "Usec", level: 20 }
              : { profileId: "pmc-b", nickname: "Guest", side: "Bear", level: 15 },
            traders: [],
            tasks: [],
            repeatableTasks: [],
          };
        },
      },
    });

    await store.bootstrap();

    // LocalStorage profile wins over host's server default on bootstrap, and initial in-raid state hydrates.
    expect(store.getState().selectedProfileId).toBe("pmc-b");
    expect(store.getState().inRaid).toBe(true);
    expect(store.getState().inRaidLocation).toBe("bigmap");
    expect(store.getState().fikaRaid?.isHeadless).toBe(true);

    // Remote client switching locale updates browser UI override without POST /api/settings/locale.
    await store.selectLocale("fr");
    expect(store.getState().uiLocaleOverride).toBe("fr");
    expect(
      api.requests.some((r) => r.method === "POST" && r.path === "/raidboard/api/settings/locale")
    ).toBe(false);

    // Map transit resets scratch checklist while keeping In-Raid HUD open.
    store.toggleInRaidCheck("obj-1");
    expect(store.getState().inRaidCheckedKeys.size).toBe(1);
    store.applyTestState({ inRaid: true, inRaidLocation: "woods" });
    expect(store.getState().inRaidCheckedKeys.size).toBe(0);
    expect(store.getState().route.map).toBe("woods");

    // Remote client switching profile does NOT POST /api/settings/profile (avoids clobbering host),
    // and prunes the newly selected profile ID out of squadProfileIds so self never stays in squad.
    store.setSquadProfileIds(["pmc-a"]);
    expect(store.getState().squadProfileIds).toContain("pmc-a");
    await store.selectProfile("pmc-a");
    expect(store.getState().selectedProfileId).toBe("pmc-a");
    expect(store.getState().squadProfileIds).not.toContain("pmc-a");
    expect(
      api.requests.some((r) => r.method === "POST" && r.path === "/raidboard/api/settings/profile")
    ).toBe(false);

    api.restore();
    store.destroy();
  });
});
