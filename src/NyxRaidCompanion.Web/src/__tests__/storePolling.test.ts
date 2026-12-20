// @vitest-environment happy-dom

import { h, render } from "preact";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { TopBar } from "../components/TopBar";
import { parseSettingsBackupJson } from "../domain/settingsBackup";
import { ALLOC_PRIORITY_KEY, BACKUP_SCHEMA, BACKUP_VERSION } from "../state/storageVersions";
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
  for (let i = 0; i < 60; i++) {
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

  it("U-07: cold-boot /api/meta 503 index_unavailable_building enters warming phase and retries after 2s", async () => {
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
    expect(appStore.getState().bootPhase).toBe("warming");

    // 2s retry hits TimeoutError -> stays warming
    await vi.advanceTimersByTimeAsync(2000);
    for (let i = 0; i < 10; i++) await Promise.resolve();
    expect(appStore.getState().bootPhase).toBe("warming");

    // Next 2s retry succeeds -> ready
    await vi.advanceTimersByTimeAsync(2000);
    for (let i = 0; i < 20; i++) {
      await Promise.resolve();
      if (appStore.getState().bootPhase === "ready") break;
    }
    expect(appStore.getState().bootPhase).toBe("ready");
    expect(metaAttempts).toBe(3);
  });

  it("F-33 & U-29: settingsVersion change in pollTick re-fetches pins, notes, and visibility", async () => {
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

  it("F-05 & F-19: pin write rejection rolls back optimistic Set and note write waits for 200 OK", async () => {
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

  it("F-45 & U-19: pre-PMC mode blocks pin/note writes and sets discoveredProfileBannerNickname when first PMC appears", async () => {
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

  it("F-01 & F-46: backup import preserves existing notes when notes field is omitted and rejects >500 notes", async () => {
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

  it("U-02: openTaskDrawer/closeTaskDrawer uses history.back() when opened in-app and replaceState when deep-linked", async () => {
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

  it("F-08: automatic 3.5s polling stays alive when triggerIndexRebuild finishes while a pollTick is in-flight", async () => {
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
