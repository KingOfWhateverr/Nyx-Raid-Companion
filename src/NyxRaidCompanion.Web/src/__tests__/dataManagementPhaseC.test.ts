// @vitest-environment happy-dom

import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ApiError, fetchStoryIndex, fetchStoryStatus } from "../api/client";
import { buildSettingsBackupPayload, parseSettingsBackupJson } from "../domain/settingsBackup";
import {
  BACKUP_SCHEMA,
  BACKUP_VERSION,
  RECAP_FEED_PREFIX,
  STORY_INDEX_CACHE_PREFIX,
} from "../state/storageVersions";
import { appStore, readCachedStoryIndex } from "../state/store";
import type { RaidBoardVersionsResponseDto, StoryIndexResponseDto } from "../types/api";

const PRAPOR_ID = "54cb50c76803fa8b248b4571";

function jsonResponse(payload: unknown, status = 200): Response {
  return new Response(JSON.stringify(payload), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

function makeVersions(
  overrides: Partial<RaidBoardVersionsResponseDto> = {}
): RaidBoardVersionsResponseDto {
  return {
    apiVersion: "1.0.0",
    indexVersion: "idx-c-1",
    profileId: "pmc-a",
    statusVersion: "st-a-1",
    itemsVersion: "it-a-1",
    hideoutVersion: "ho-a-1",
    skillsVersion: "sk-a-1",
    achievementsVersion: "ach-a-1",
    ...overrides,
  };
}

function makeValidStoryIndex(version = "story-v1"): StoryIndexResponseDto {
  return {
    apiVersion: "2.0.0",
    storyIndexVersion: version,
    locale: "en",
    generatedAtUtc: "2026-12-22T00:00:00Z",
    chapters: [],
    endings: [],
    evidenceCatalog: {
      majorGroupId: "major",
      majorRequiredCount: 8,
      minorGroupId: "minor",
      majorItems: [],
      minorItems: [],
    },
    tapes: [],
    decisionForks: [],
    sideTaskImpacts: [],
    traderUnlocks: [],
    locationUnlocks: [],
    advisories: [],
  };
}

interface MockServerOptions {
  getVersions?: () => RaidBoardVersionsResponseDto;
  override?: (
    path: string,
    url: URL,
    init?: RequestInit
  ) => Response | Promise<Response> | undefined;
}

function createMockServer(options: MockServerOptions = {}) {
  const getVersions = options.getVersions ?? (() => makeVersions());
  return vi
    .spyOn(globalThis, "fetch")
    .mockImplementation(async (input: RequestInfo | URL, init) => {
      const urlStr = typeof input === "string" ? input : input.toString();
      const url = new URL(urlStr, "http://localhost");
      const path = url.pathname;
      const requestedProfileId = url.searchParams.get("profileId") || "pmc-a";

      if (options.override) {
        const overridden = options.override(path, url, init);
        if (overridden !== undefined) {
          return overridden;
        }
      }

      const profile = {
        profileId: requestedProfileId,
        nickname: requestedProfileId === "pmc-b" ? "Bravo" : "Alpha",
        side: "Usec",
        level: requestedProfileId === "pmc-b" ? 22 : 15,
        experience: 120000,
      };

      if (path === "/raidboard/api/meta") {
        return jsonResponse({
          modVersion: "2.0.0",
          indexVersion: "idx-c-1",
          indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
          collectorTaskId: "collector-1",
          localeCode: "en",
          traders: [{ traderId: PRAPOR_ID, name: "Prapor", slug: "prapor", order: 1 }],
          maps: [{ mapId: "bigmap", name: "Customs", order: 1, isSynthetic: false }],
          specialItemTpls: [],
        });
      }
      if (path === "/raidboard/api/profiles") {
        return jsonResponse({
          selectedProfileId: "pmc-a",
          profiles: [
            { profileId: "pmc-a", nickname: "Alpha", side: "Usec", level: 15 },
            { profileId: "pmc-b", nickname: "Bravo", side: "Bear", level: 22 },
            { profileId: "pmc-c", nickname: "Charlie", side: "Usec", level: 30 },
          ],
        });
      }
      if (path === "/raidboard/api/index") {
        return jsonResponse({
          apiVersion: "1.0.0",
          indexVersion: "idx-c-1",
          generatedAtUtc: "2026-12-22T00:00:00Z",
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
          indexVersion: "idx-c-1",
          statusVersion: `st-${requestedProfileId}-1`,
          generatedAtUtc: "2026-12-22T00:00:00Z",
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
          indexVersion: "idx-c-1",
          itemsVersion: `it-${requestedProfileId}-1`,
          generatedAtUtc: "2026-12-22T00:00:00Z",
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
          hideoutVersion: `ho-${requestedProfileId}-1`,
          generatedAtUtc: "2026-12-22T00:00:00Z",
          profile,
          areas: [],
        });
      }
      if (path === "/raidboard/api/skills") {
        return jsonResponse({
          apiVersion: "1.0.0",
          indexVersion: "idx-c-1",
          skillsVersion: `sk-${requestedProfileId}-1`,
          generatedAtUtc: "2026-12-22T00:00:00Z",
          profile,
          groups: [],
        });
      }
      if (path === "/raidboard/api/achievements") {
        return jsonResponse({
          apiVersion: "1.0.0",
          achievementsVersion: `ach-${requestedProfileId}-1`,
          generatedAtUtc: "2026-12-22T00:00:00Z",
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
      if (path === "/raidboard/api/story/index") {
        return new Response(null, { status: 404 });
      }
      if (path === "/raidboard/api/story/status") {
        return new Response(null, { status: 404 });
      }
      if (path === "/raidboard/api/settings/task-visibility") {
        return jsonResponse({
          christmasMode: "auto",
          halloweenMode: "auto",
          mortarStrikesMode: "auto",
          otherEventsMode: "auto",
          showArenaTasks: true,
        });
      }
      if (path === "/raidboard/api/settings/locale") {
        return jsonResponse({
          ok: true,
          currentLocaleCode: "en",
          availableLocaleCodes: ["en", "de"],
          enabledLocaleCodes: ["en", "de"],
        });
      }
      if (path === "/raidboard/api/settings/pins") {
        return jsonResponse({
          ok: true,
          profileId: requestedProfileId,
          pinnedTaskIds: requestedProfileId === "pmc-a" ? ["q-alpha-1"] : [],
          pinnedHideoutTargets: [],
          pinnedCraftIds: [],
          pinnedItemTpls: [],
        });
      }
      if (path === "/raidboard/api/settings/notes") {
        return jsonResponse({
          ok: true,
          profileId: requestedProfileId,
          notes: {},
        });
      }
      if (path === "/raidboard/api/settings/profile" && init?.method === "POST") {
        const body = JSON.parse(String(init.body)) as { profileId: string };
        return jsonResponse({
          ok: true,
          profile: {
            profileId: body.profileId,
            nickname: body.profileId === "pmc-b" ? "Bravo" : "Charlie",
            side: "Bear",
            level: 22,
            experience: 200000,
          },
        });
      }

      throw new Error(`Unexpected fetch path: ${path}`);
    });
}

async function flushMicrotasks(count = 20): Promise<void> {
  for (let i = 0; i < count; i++) {
    await Promise.resolve();
  }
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

describe("Phase C: Data management & handling hardening", () => {
  beforeEach(() => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date(2026, 11, 22, 12, 0, 0));
    window.localStorage.clear();
    window.sessionStorage.clear();
    window.history.replaceState(null, "", "/raidboard?view=raid-prep");
    appStore.destroy();
  });

  afterEach(() => {
    appStore.destroy();
    vi.restoreAllMocks();
    vi.useRealTimers();
  });

  it("1. startRebuildPolling retry exhaustion sets syncHealth='retrying' and reschedules normal polling even when syncHealth was 'live', and handles Idle state cleanly", async () => {
    let rebuildStatusMode: "fail" | "idle" = "fail";
    let rebuildStatusCalls = 0;

    const fetchSpy = createMockServer({
      override: (path, _url, init) => {
        if (path === "/raidboard/api/admin/rebuild" && init?.method === "POST") {
          return jsonResponse({
            ok: true,
            started: true,
            state: { state: "Building", startedUtc: null, completedUtc: null, lastError: null },
          });
        }
        if (path === "/raidboard/api/admin/rebuild/status") {
          rebuildStatusCalls++;
          if (rebuildStatusMode === "fail") {
            return jsonResponse({ ok: false, error: "server_unavailable" }, 500);
          }
          return jsonResponse({
            ok: true,
            state: { state: "Idle", startedUtc: null, completedUtc: null, lastError: null },
          });
        }
        return undefined;
      },
    });

    await startAndHydrateStore();
    expect(appStore.getState().syncHealth).toBe("live");

    // triggerIndexRebuild keeps syncHealth === "live" (not "syncing"), which used to bypass the broken gate!
    await appStore.triggerIndexRebuild();
    expect(appStore.getState().syncHealth).toBe("live");

    // Initial poll at 700ms + 6 retries at 1500ms each = 7 failed attempts -> exhaustion
    await vi.advanceTimersByTimeAsync(700);
    for (let i = 0; i < 6; i++) {
      await vi.advanceTimersByTimeAsync(1500);
    }
    await flushMicrotasks();

    expect(rebuildStatusCalls).toBe(7);
    expect(appStore.getState().syncHealth).toBe("retrying");

    // Normal polling must resume 5s after retry exhaustion
    fetchSpy.mockClear();
    await vi.advanceTimersByTimeAsync(5000);
    await flushMicrotasks();
    const calledPathsAfterExhaustion = fetchSpy.mock.calls.map(
      (call) => new URL(String(call[0]), "http://localhost").pathname
    );
    expect(calledPathsAfterExhaustion).toContain("/raidboard/api/versions");
    expect(appStore.getState().syncHealth).toBe("live");

    // Now test unexpected "Idle" state stops rebuild polling and resumes normal polling cleanly
    rebuildStatusMode = "idle";
    rebuildStatusCalls = 0;
    await appStore.triggerIndexRebuild();
    await vi.advanceTimersByTimeAsync(700);
    await flushMicrotasks();
    expect(rebuildStatusCalls).toBe(1);

    fetchSpy.mockClear();
    await vi.advanceTimersByTimeAsync(3500);
    await flushMicrotasks();
    const calledPathsAfterIdle = fetchSpy.mock.calls.map(
      (call) => new URL(String(call[0]), "http://localhost").pathname
    );
    expect(calledPathsAfterIdle).not.toContain("/raidboard/api/admin/rebuild/status");
    expect(calledPathsAfterIdle).toContain("/raidboard/api/versions");
  });

  it("2. in-flight pollTick does not overwrite selectLocale / saveTaskVisibility, and failed selectLocale preserves cached version strings", async () => {
    let holdNextVersions = false;
    let resolveVersions: ((res: Response) => void) | null = null;
    let failNextLocalePost = false;
    let serverShowArenaTasks = true;
    let serverLocale = "en";

    createMockServer({
      getVersions: () => makeVersions({ settingsVersion: "set-stale-2" }),
      override: (path, _url, init) => {
        if (path === "/raidboard/api/versions" && holdNextVersions) {
          holdNextVersions = false;
          return new Promise<Response>((resolve) => {
            resolveVersions = resolve;
          });
        }
        if (path === "/raidboard/api/settings/locale") {
          if (init?.method === "POST") {
            if (failNextLocalePost) {
              failNextLocalePost = false;
              return jsonResponse({ ok: false, error: "locale_failed" }, 500);
            }
            const body = JSON.parse(String(init.body)) as { localeCode: string };
            serverLocale = body.localeCode;
            return jsonResponse({ ok: true, localeCode: serverLocale, kicked: false });
          }
          return jsonResponse({
            ok: true,
            currentLocaleCode: serverLocale,
            availableLocaleCodes: ["en", "de"],
            enabledLocaleCodes: ["en", "de"],
          });
        }
        if (path === "/raidboard/api/settings/task-visibility") {
          if (init?.method === "POST") {
            const body = JSON.parse(String(init.body)) as Record<string, unknown>;
            serverShowArenaTasks = Boolean(body.showArenaTasks ?? true);
            return jsonResponse({
              ok: true,
              kicked: false,
              settings: {
                christmasMode: "auto",
                halloweenMode: "auto",
                mortarStrikesMode: "auto",
                otherEventsMode: "auto",
                showArenaTasks: serverShowArenaTasks,
              },
            });
          }
          return jsonResponse({
            christmasMode: "auto",
            halloweenMode: "auto",
            mortarStrikesMode: "auto",
            otherEventsMode: "auto",
            showArenaTasks: serverShowArenaTasks,
          });
        }
        return undefined;
      },
    });

    await startAndHydrateStore();
    expect(appStore.getState().statusVersion).toBe("st-pmc-a-1");
    expect(appStore.getState().itemsVersion).toBe("it-pmc-a-1");

    // Failed selectLocale must NOT wipe cached version strings
    failNextLocalePost = true;
    await expect(appStore.selectLocale("de")).rejects.toThrow();
    expect(appStore.getState().localeSettings?.currentLocaleCode).toBe("en");
    expect(appStore.getState().statusVersion).toBe("st-pmc-a-1");
    expect(appStore.getState().itemsVersion).toBe("it-pmc-a-1");
    expect(appStore.getState().hideoutVersion).toBe("ho-pmc-a-1");
    expect(appStore.getState().skillsVersion).toBe("sk-pmc-a-1");
    expect(appStore.getState().achievementsVersion).toBe("ach-pmc-a-1");

    // Start an in-flight pollTick that would return stale taskVisibility (showArenaTasks: true)
    holdNextVersions = true;
    const stalePollPromise = appStore.pollTick(false);
    await flushMicrotasks(5);
    expect(resolveVersions).not.toBeNull();

    // Mutate taskVisibility to showArenaTasks: false while pollTick is in-flight
    await appStore.saveTaskVisibility({ showArenaTasks: false });
    expect(appStore.getState().taskVisibility?.showArenaTasks).toBe(false);

    // Resolve stale pollTick — must abort without overwriting taskVisibility
    resolveVersions!(jsonResponse(makeVersions({ settingsVersion: "set-stale-2" })));
    await stalePollPromise;
    expect(appStore.getState().taskVisibility?.showArenaTasks).toBe(false);

    // Same guard for selectLocale while a pollTick is in-flight
    holdNextVersions = true;
    resolveVersions = null;
    const staleLocalePoll = appStore.pollTick(false);
    await flushMicrotasks(5);
    expect(resolveVersions).not.toBeNull();

    await appStore.selectLocale("de");
    expect(appStore.getState().localeSettings?.currentLocaleCode).toBe("de");

    resolveVersions!(jsonResponse(makeVersions({ indexVersion: "idx-c-old" })));
    await staleLocalePoll;
    expect(appStore.getState().localeSettings?.currentLocaleCode).toBe("de");
  });

  it("3. rapid selectProfile(B) -> selectProfile(C fail) rolls back to last real committed profile A, and refreshIndexOnly ignores stale profile results", async () => {
    let resolveSetProfileB: ((res: Response) => void) | null = null;
    let resolveMetaForStaleA: ((res: Response) => void) | null = null;
    let holdNextMetaForA = false;

    createMockServer({
      override: (path, url, init) => {
        if (path === "/raidboard/api/settings/profile" && init?.method === "POST") {
          const body = JSON.parse(String(init.body)) as { profileId: string };
          if (body.profileId === "pmc-b") {
            return new Promise<Response>((resolve) => {
              resolveSetProfileB = resolve;
            });
          }
          if (body.profileId === "pmc-c") {
            return jsonResponse({ ok: false, error: "profile_not_found" }, 500);
          }
        }
        if (
          path === "/raidboard/api/meta" &&
          holdNextMetaForA &&
          url.searchParams.get("profileId") === "pmc-a"
        ) {
          holdNextMetaForA = false;
          return new Promise<Response>((resolve) => {
            resolveMetaForStaleA = resolve;
          });
        }
        return undefined;
      },
    });

    await startAndHydrateStore();
    expect(appStore.getState().activeProfile?.profileId).toBe("pmc-a");
    expect(appStore.getState().pinnedTaskIds.has("q-alpha-1")).toBe(true);

    // Seed chapter & operational task to verify profile switch clears them
    appStore.openStoryChapter("tour");
    appStore.openOperationalTask(PRAPOR_ID, "op-1");
    expect(appStore.getState().route.chapter).toBe("tour");
    expect(appStore.getState().selectedOperationalTaskId).toBe("op-1");

    // Start selectProfile("pmc-b") — wipes activeProfile to null while pending
    const switchB = appStore.selectProfile("pmc-b");
    await flushMicrotasks(5);
    expect(appStore.getState().activeProfile).toBeNull();
    expect(appStore.getState().route.chapter).toBeNull();
    expect(appStore.getState().selectedOperationalTaskId).toBeNull();
    expect(resolveSetProfileB).not.toBeNull();

    // Immediately call selectProfile("pmc-c") which fails on the server
    await appStore.selectProfile("pmc-c");

    // Must roll back to last real committed profile A (not the wiped empty state from B!)
    expect(appStore.getState().activeProfile?.profileId).toBe("pmc-a");
    expect(appStore.getState().selectedProfileId).toBe("pmc-a");
    expect(appStore.getState().pinnedTaskIds.has("q-alpha-1")).toBe(true);
    expect(appStore.getState().syncHealth).toBe("retrying");

    // Resolving old B response afterwards must be ignored
    resolveSetProfileB!(
      jsonResponse({
        ok: true,
        profile: { profileId: "pmc-b", nickname: "Bravo", side: "Bear", level: 22 },
      })
    );
    await switchB;
    expect(appStore.getState().activeProfile?.profileId).toBe("pmc-a");

    // Now test refreshIndexOnly ignoring stale profile A metadata after switching to B
    holdNextMetaForA = true;
    const staleRefreshPromise = (
      appStore as unknown as {
        refreshIndexOnly: (profileId?: string, forceFresh?: boolean) => Promise<void>;
      }
    ).refreshIndexOnly("pmc-a", true);
    await flushMicrotasks(5);
    expect(resolveMetaForStaleA).not.toBeNull();

    // Switch to pmc-b cleanly
    const switchB2 = appStore.selectProfile("pmc-b");
    await flushMicrotasks(5);
    resolveSetProfileB!(
      jsonResponse({
        ok: true,
        profile: { profileId: "pmc-b", nickname: "Bravo", side: "Bear", level: 22 },
      })
    );
    await switchB2;
    expect(appStore.getState().activeProfile?.profileId).toBe("pmc-b");
    expect(appStore.getState().meta?.indexVersion).toBe("idx-c-1");

    // Resolve stale meta for pmc-a with a distinct stale indexVersion — must NOT commit onto pmc-b
    resolveMetaForStaleA!(
      jsonResponse({
        modVersion: "2.0.0",
        indexVersion: "idx-stale-from-a",
        indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
        collectorTaskId: "collector-1",
        localeCode: "en",
        traders: [{ traderId: PRAPOR_ID, name: "Prapor", slug: "prapor", order: 1 }],
        maps: [{ mapId: "bigmap", name: "Customs", order: 1, isSynthetic: false }],
        specialItemTpls: [],
      })
    );
    await staleRefreshPromise;
    expect(appStore.getState().meta?.indexVersion).toBe("idx-c-1");
  });

  it("4. cross-domain pin write failure sets pinsNeedsRetry and next pollTick resyncs authoritative pins; raidPrepPinnedOnly rolls back on failure", async () => {
    let serverPinnedTasks = ["q-alpha-1"];
    let serverPinnedHideout: string[] = [];
    let failTaskPinPost = false;

    createMockServer({
      override: (path, _url, init) => {
        if (path === "/raidboard/api/settings/pins" && init?.method === "POST") {
          const body = JSON.parse(String(init.body)) as {
            pinnedTaskIds?: string[];
            pinnedHideoutTargets?: string[];
          };
          if (body.pinnedTaskIds !== undefined && failTaskPinPost) {
            return jsonResponse({ ok: false, error: "disk_error" }, 500);
          }
          if (body.pinnedTaskIds !== undefined) {
            serverPinnedTasks = body.pinnedTaskIds;
          }
          if (body.pinnedHideoutTargets !== undefined) {
            serverPinnedHideout = body.pinnedHideoutTargets;
          }
          return jsonResponse({
            ok: true,
            profileId: "pmc-a",
            pinnedTaskIds: serverPinnedTasks,
            pinnedHideoutTargets: serverPinnedHideout,
            pinnedCraftIds: [],
            pinnedItemTpls: [],
          });
        }
        if (path === "/raidboard/api/settings/pins") {
          return jsonResponse({
            ok: true,
            profileId: "pmc-a",
            pinnedTaskIds: serverPinnedTasks,
            pinnedHideoutTargets: serverPinnedHideout,
            pinnedCraftIds: [],
            pinnedItemTpls: [],
          });
        }
        return undefined;
      },
    });

    await startAndHydrateStore();
    expect(Array.from(appStore.getState().pinnedTaskIds)).toEqual(["q-alpha-1"]);

    // Part A: raidPrepPinnedOnly rollback when clearPinnedTasks fails
    appStore.setRaidPrepPinnedOnly(true);
    failTaskPinPost = true;
    appStore.clearPinnedTasks();
    expect(appStore.getState().raidPrepPinnedOnly).toBe(false);
    expect(appStore.getState().pinnedTaskIds.size).toBe(0);
    await flushMicrotasks();
    expect(appStore.getState().raidPrepPinnedOnly).toBe(true);
    expect(Array.from(appStore.getState().pinnedTaskIds)).toEqual(["q-alpha-1"]);
    expect(appStore.getState().syncHealth).toBe("retrying");

    // Part B: overlapping cross-domain pin failure (task pin fails, hideout pin succeeds)
    // Because mutationSeq advances, task pin failure cannot directly roll back -> must set pinsNeedsRetry
    appStore.togglePinnedTask("q-unsaved-phantom");
    appStore.togglePinHideout(10, 1);
    await flushMicrotasks();

    // Optimistic phantom task pin is still in local set until next poll resyncs via pinsNeedsRetry
    expect(appStore.getState().pinnedHideoutTargets.has("10:1")).toBe(true);

    // Next pollTick must re-fetch /api/settings/pins even though settingsVersion didn't change
    await appStore.pollTick(false);
    expect(Array.from(appStore.getState().pinnedTaskIds)).toEqual(["q-alpha-1"]);
    expect(appStore.getState().pinnedTaskIds.has("q-unsaved-phantom")).toBe(false);
    expect(appStore.getState().pinnedHideoutTargets.has("10:1")).toBe(true);
    expect(appStore.getState().syncHealth).toBe("live");
  });

  it("5. readCachedStoryIndex uses sessionStorage and rejects corrupt payloads missing evidenceCatalog.majorItems / tapes / advisories", () => {
    const version = "story-cache-v1";
    const key = `${STORY_INDEX_CACHE_PREFIX}${version}`;

    // Valid payload in sessionStorage succeeds
    const valid = makeValidStoryIndex(version);
    window.sessionStorage.setItem(key, JSON.stringify(valid));
    expect(readCachedStoryIndex(version)).toEqual(valid);

    // Payload stored only in localStorage is NOT read (moved to sessionStorage)
    window.sessionStorage.clear();
    window.localStorage.setItem(key, JSON.stringify(valid));
    expect(readCachedStoryIndex(version)).toBeNull();
    window.localStorage.clear();

    // Missing evidenceCatalog.majorItems -> rejected and removed from sessionStorage
    const missingMajor = {
      ...valid,
      evidenceCatalog: { minorItems: [] },
    };
    window.sessionStorage.setItem(key, JSON.stringify(missingMajor));
    expect(readCachedStoryIndex(version)).toBeNull();
    expect(window.sessionStorage.getItem(key)).toBeNull();

    // Missing tapes -> rejected and removed
    const { tapes: _omittedTapes, ...missingTapes } = valid;
    window.sessionStorage.setItem(key, JSON.stringify(missingTapes));
    expect(readCachedStoryIndex(version)).toBeNull();
    expect(window.sessionStorage.getItem(key)).toBeNull();

    // Missing advisories -> rejected and removed
    const { advisories: _omittedAdvisories, ...missingAdvisories } = valid;
    window.sessionStorage.setItem(key, JSON.stringify(missingAdvisories));
    expect(readCachedStoryIndex(version)).toBeNull();
    expect(window.sessionStorage.getItem(key)).toBeNull();

    // Missing decisionForks -> rejected and removed
    const { decisionForks: _omittedForks, ...missingForks } = valid;
    window.sessionStorage.setItem(key, JSON.stringify(missingForks));
    expect(readCachedStoryIndex(version)).toBeNull();
    expect(window.sessionStorage.getItem(key)).toBeNull();
  });

  it("6. settingsBackup round-trips optional storySpoilerMode (v1 compatible) and importSettingsBackup fails cleanly on server error", async () => {
    // Round-trip with storySpoilerMode = "full"
    const exported = buildSettingsBackupPayload({
      selectedProfileId: "pmc-a",
      activeProfile: { profileId: "pmc-a", nickname: "Alpha" },
      pinnedTaskIds: new Set(["q-1"]),
      pinnedHideoutTargets: new Set(),
      pinnedCraftIds: new Set(),
      allocationPriority: "hideout_first",
      includeRepeatablesInItems: false,
      autoFocusRaidMap: true,
      storySpoilerMode: "full",
      taskVisibility: null,
      taskNotes: { "q-1": "Bring key" },
    });
    expect(exported.version).toBe(1);
    expect(exported.preferences.storySpoilerMode).toBe("full");

    const parsedWithSpoiler = parseSettingsBackupJson(JSON.stringify(exported));
    expect(parsedWithSpoiler.ok).toBe(true);
    if (!parsedWithSpoiler.ok) return;
    expect(parsedWithSpoiler.data.preferences.storySpoilerMode).toBe("full");

    // Backward-compatible with v1 backup omitting storySpoilerMode
    const legacyV1Json = JSON.stringify({
      schema: BACKUP_SCHEMA,
      version: BACKUP_VERSION,
      exportedAtUtc: "2026-12-22T00:00:00Z",
      profileId: "pmc-a",
      pins: { pinnedTaskIds: ["q-legacy"], pinnedHideoutTargets: [], pinnedCraftIds: [] },
      preferences: { allocationPriority: "tasks_first", includeRepeatablesInItems: true },
    });
    const parsedLegacy = parseSettingsBackupJson(legacyV1Json);
    expect(parsedLegacy.ok).toBe(true);
    if (!parsedLegacy.ok) return;
    expect(parsedLegacy.data.preferences.storySpoilerMode).toBeUndefined();

    // Rejects invalid storySpoilerMode value
    const invalidSpoilerJson = JSON.stringify({
      schema: BACKUP_SCHEMA,
      version: BACKUP_VERSION,
      exportedAtUtc: "2026-12-22T00:00:00Z",
      profileId: "pmc-a",
      pins: { pinnedTaskIds: [], pinnedHideoutTargets: [], pinnedCraftIds: [] },
      preferences: {
        allocationPriority: "tasks_first",
        includeRepeatablesInItems: true,
        storySpoilerMode: "spoil_everything",
      },
    });
    expect(parseSettingsBackupJson(invalidSpoilerJson)).toEqual({
      ok: false,
      error: "invalid_payload",
    });

    // Store import wires storySpoilerMode on success, and fails without committing on server failure
    let failPinsSave = true;
    createMockServer({
      override: (path, _url, init) => {
        if (path === "/raidboard/api/settings/pins" && init?.method === "POST") {
          if (failPinsSave) {
            return jsonResponse({ ok: false, error: "save_error" }, 500);
          }
          const body = JSON.parse(String(init.body)) as { pinnedTaskIds?: string[] };
          return jsonResponse({
            ok: true,
            profileId: "pmc-a",
            pinnedTaskIds: body.pinnedTaskIds ?? [],
            pinnedHideoutTargets: [],
            pinnedCraftIds: [],
          });
        }
        if (path === "/raidboard/api/settings/notes" && init?.method === "POST") {
          const body = JSON.parse(String(init.body)) as { notes?: Record<string, string> };
          return jsonResponse({
            ok: true,
            profileId: "pmc-a",
            notes: body.notes ?? {},
          });
        }
        return undefined;
      },
    });

    await startAndHydrateStore();
    appStore.setStorySpoilerMode("progressive");

    const failedImport = await appStore.importSettingsBackup(parsedWithSpoiler.data, "pmc-a");
    expect(failedImport).toEqual({ ok: false, error: "save_failed" });
    expect(appStore.getState().syncHealth).toBe("retrying");
    expect(appStore.getState().pinnedTaskIds.has("q-1")).toBe(false);
    expect(appStore.getState().storySpoilerMode).toBe("progressive");

    failPinsSave = false;
    const okImport = await appStore.importSettingsBackup(parsedWithSpoiler.data, "pmc-a");
    expect(okImport.ok).toBe(true);
    expect(appStore.getState().storySpoilerMode).toBe("full");
    expect(appStore.getState().pinnedTaskIds.has("q-1")).toBe(true);
  });

  it("7. story 503 propagates instead of returning null, storyIndexVersion change refreshes /api/meta, and deep-linked ?map=Customs resolves to bigmap", async () => {
    // Verify fetchStoryIndex / fetchStoryStatus propagate 503 as ApiError
    const story503Spy = vi
      .spyOn(globalThis, "fetch")
      .mockResolvedValue(jsonResponse({ ok: false, error: "index_unavailable_building" }, 503));
    await expect(fetchStoryIndex("pmc-a")).rejects.toBeInstanceOf(ApiError);
    await expect(fetchStoryStatus("pmc-a")).rejects.toBeInstanceOf(ApiError);
    story503Spy.mockRestore();

    // Verify start() syncs full route (?view=raid-prep&map=Customs) and ensureDefaultRouteSelections normalizes Customs -> bigmap
    window.history.replaceState(null, "", "/raidboard?view=raid-prep&map=Customs");
    window.localStorage.setItem(`${RECAP_FEED_PREFIX}pmc-a`, "{corrupt-json");

    let currentVersions = makeVersions({ storyIndexVersion: "story-v1" });
    let currentStoryIndex = makeValidStoryIndex("story-v1");
    const fetchSpy = createMockServer({
      getVersions: () => currentVersions,
      override: (path) => {
        if (path === "/raidboard/api/story/index") {
          return jsonResponse(currentStoryIndex);
        }
        return undefined;
      },
    });

    await startAndHydrateStore();
    expect(appStore.getState().route.map).toBe("bigmap");
    expect(appStore.getState().storyIndexVersion).toBe("story-v1");
    // Corrupt recap feed JSON was cleaned up on read
    expect(window.localStorage.getItem(`${RECAP_FEED_PREFIX}pmc-a`)).toBeNull();

    // Bump storyIndexVersion in /api/versions -> pollTick must refresh both /api/story/index AND /api/meta
    fetchSpy.mockClear();
    currentStoryIndex = makeValidStoryIndex("story-v2");
    currentVersions = makeVersions({ storyIndexVersion: "story-v2" });
    await appStore.pollTick(false);
    const calledPaths = fetchSpy.mock.calls.map(
      (call) => new URL(String(call[0]), "http://localhost").pathname
    );
    expect(calledPaths).toContain("/raidboard/api/story/index");
    expect(calledPaths).toContain("/raidboard/api/meta");
    expect(appStore.getState().storyIndexVersion).toBe("story-v2");
  });

  it("8. zero-profile boot skips /api/settings/pins and /api/settings/notes, and bootPhase='error' recovers automatically", async () => {
    let failMetaOnce = true;
    const fetchSpy = createMockServer({
      override: (path) => {
        if (path === "/raidboard/api/meta" && failMetaOnce) {
          failMetaOnce = false;
          return jsonResponse({ ok: false, error: "internal_error" }, 500);
        }
        if (path === "/raidboard/api/profiles") {
          return jsonResponse({ selectedProfileId: "", profiles: [] });
        }
        if (path === "/raidboard/api/status") {
          return jsonResponse({
            apiVersion: "1.0.0",
            indexVersion: "idx-c-1",
            statusVersion: "",
            generatedAtUtc: "2026-12-22T00:00:00Z",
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
        return undefined;
      },
    });

    appStore.start();
    await flushMicrotasks();
    expect(appStore.getState().bootPhase).toBe("error");

    // Automatic recovery timer fires after 5s and boots cleanly
    fetchSpy.mockClear();
    await vi.advanceTimersByTimeAsync(5000);
    await flushMicrotasks(40);
    expect(appStore.getState().bootPhase).toBe("ready");

    const calledPaths = fetchSpy.mock.calls.map(
      (call) => new URL(String(call[0]), "http://localhost").pathname
    );
    expect(calledPaths).not.toContain("/raidboard/api/settings/pins");
    expect(calledPaths).not.toContain("/raidboard/api/settings/notes");
  });

  it("9. poll-detected profileChanged with failing fetchStatus clears activeProfile to null instead of leaving stale header", async () => {
    let currentVersions = makeVersions({ profileId: "pmc-a" });
    let failStatusForB = false;

    createMockServer({
      getVersions: () => currentVersions,
      override: (path, url) => {
        if (
          path === "/raidboard/api/status" &&
          failStatusForB &&
          url.searchParams.get("profileId") === "pmc-b"
        ) {
          return jsonResponse({ ok: false, error: "status_unavailable" }, 500);
        }
        return undefined;
      },
    });

    await startAndHydrateStore();
    expect(appStore.getState().activeProfile?.profileId).toBe("pmc-a");

    // Server switches active profile to pmc-b, but /api/status fails on that tick
    failStatusForB = true;
    currentVersions = makeVersions({ profileId: "pmc-b", statusVersion: "st-pmc-b-1" });
    await appStore.pollTick(false);

    expect(appStore.getState().activeProfile).toBeNull();
    expect(appStore.getState().syncHealth).toBe("retrying");
  });
});
