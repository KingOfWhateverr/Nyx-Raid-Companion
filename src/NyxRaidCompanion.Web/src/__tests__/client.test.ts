import { afterEach, describe, expect, it, vi } from "vitest";
import {
  ApiError,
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
  fetchStatus,
  fetchStoryIndex,
  fetchStoryStatus,
  fetchTaskNotes,
  fetchTaskVisibility,
  fetchVersions,
  isRequestTimeoutError,
  replaceTaskNotes,
  saveTaskNote,
  setProfile,
  triggerRebuild,
  updateLocale,
  updatePinnedTasks,
  updatePins,
  updateTaskVisibility,
} from "../api/client";
import { installMockRaidBoardApi, jsonResponse } from "./helpers/mockApi";

describe("api/client", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  describe("ApiError.isWarmingUp", () => {
    it("returns true for HTTP 503 warming/generic responses and false for settings_store_unavailable", () => {
      const building503 = new ApiError(
        "index_unavailable_building (HTTP 503)",
        503,
        "index_unavailable_building"
      );
      const warmingCode = new ApiError("index_warming_up (HTTP 503)", 503, "index_warming_up");
      const generic503 = new ApiError("Service Unavailable", 503);
      const emptyCode503 = new ApiError("Service Unavailable", 503, "");
      const settingsStore503 = new ApiError(
        "settings_store_unavailable (HTTP 503)",
        503,
        "settings_store_unavailable"
      );

      expect(building503.isWarmingUp).toBe(true);
      expect(warmingCode.isWarmingUp).toBe(true);
      expect(generic503.isWarmingUp).toBe(true);
      expect(emptyCode503.isWarmingUp).toBe(true);
      expect(settingsStore503.isWarmingUp).toBe(false);
    });

    it("returns true when errorCode is index_unavailable_building or indexState is Building", () => {
      const byCode = new ApiError("building", 500, "index_unavailable_building");
      const byState = new ApiError("building", 500, "other_error", {
        state: "Building",
        startedUtc: "2026-01-01T00:00:00Z",
        completedUtc: null,
        lastError: null,
      });

      expect(byCode.isWarmingUp).toBe(true);
      expect(byState.isWarmingUp).toBe(true);
    });

    it("returns false for non-503 errors without building code or state", () => {
      const serverErr = new ApiError("internal_error (HTTP 500)", 500, "internal_error", {
        state: "Ready",
        startedUtc: null,
        completedUtc: "2026-01-01T00:00:00Z",
        lastError: null,
      });
      const notFound = new ApiError("Request failed with HTTP 404", 404);

      expect(serverErr.isWarmingUp).toBe(false);
      expect(notFound.isWarmingUp).toBe(false);
    });
  });

  describe("isRequestTimeoutError", () => {
    it("recognizes TimeoutError and timeout-flavored AbortError", () => {
      const timeoutErr = Object.assign(new Error("signal timed out"), { name: "TimeoutError" });
      const abortTimeout = Object.assign(new Error("The operation timed out"), {
        name: "AbortError",
      });
      const abortTimeOutSpaced = Object.assign(new Error("Request time out after 15s"), {
        name: "AbortError",
      });

      expect(isRequestTimeoutError(timeoutErr)).toBe(true);
      expect(isRequestTimeoutError(abortTimeout)).toBe(true);
      expect(isRequestTimeoutError(abortTimeOutSpaced)).toBe(true);
    });

    it("returns false for user aborts, network TypeErrors, and non-objects", () => {
      const userAbort = Object.assign(new Error("The user aborted a request"), {
        name: "AbortError",
      });
      const networkErr = new TypeError("Failed to fetch");

      expect(isRequestTimeoutError(userAbort)).toBe(false);
      expect(isRequestTimeoutError(networkErr)).toBe(false);
      expect(isRequestTimeoutError(null)).toBe(false);
      expect(isRequestTimeoutError(undefined)).toBe(false);
      expect(isRequestTimeoutError("TimeoutError")).toBe(false);
    });
  });

  describe("error response parsing", () => {
    it("throws a clean ApiError with fallback message for non-JSON HTML 500 responses", async () => {
      const api = installMockRaidBoardApi({
        routes: {
          "GET meta": new Response("<html><body><h1>500 Server Error</h1></body></html>", {
            status: 500,
            headers: { "Content-Type": "text/html" },
          }),
        },
      });

      try {
        await expect(fetchMeta()).rejects.toSatisfy((err: unknown) => {
          expect(err).toBeInstanceOf(ApiError);
          const apiErr = err as ApiError;
          expect(apiErr.status).toBe(500);
          expect(apiErr.errorCode).toBeUndefined();
          expect(apiErr.indexState).toBeUndefined();
          expect(apiErr.message).toBe("Request failed with HTTP 500");
          expect(apiErr.isWarmingUp).toBe(false);
          return true;
        });
      } finally {
        api.restore();
      }
    });

    it("throws a clean ApiError with fallback message for plain-text 502 responses", async () => {
      const api = installMockRaidBoardApi({
        routes: {
          "GET profiles": new Response("Bad Gateway", {
            status: 502,
            headers: { "Content-Type": "text/plain" },
          }),
        },
      });

      try {
        await expect(fetchProfiles()).rejects.toMatchObject({
          name: "ApiError",
          status: 502,
          message: "Request failed with HTTP 502",
          errorCode: undefined,
        });
      } finally {
        api.restore();
      }
    });

    it("extracts error code and indexState from structured JSON 503 warming payloads", async () => {
      const api = installMockRaidBoardApi({
        routes: {
          "GET meta": jsonResponse(
            {
              error: "index_unavailable_building",
              indexState: {
                state: "Building",
                startedUtc: "2026-01-01T00:00:00Z",
                completedUtc: null,
                lastError: null,
              },
            },
            503
          ),
        },
      });

      try {
        await expect(fetchMeta()).rejects.toSatisfy((err: unknown) => {
          expect(err).toBeInstanceOf(ApiError);
          const apiErr = err as ApiError;
          expect(apiErr.status).toBe(503);
          expect(apiErr.errorCode).toBe("index_unavailable_building");
          expect(apiErr.indexState?.state).toBe("Building");
          expect(apiErr.isWarmingUp).toBe(true);
          expect(apiErr.message).toBe("index_unavailable_building (HTTP 503)");
          return true;
        });
      } finally {
        api.restore();
      }
    });
  });

  describe("story endpoints graceful 404/501 fallback", () => {
    it("returns null on HTTP 501 Not Implemented for fetchStoryIndex and fetchStoryStatus", async () => {
      const api = installMockRaidBoardApi({
        routes: {
          "GET story/index": jsonResponse({ error: "not_implemented" }, 501),
          "GET story/status": jsonResponse({ error: "not_implemented" }, 501),
        },
      });

      try {
        await expect(fetchStoryIndex("pmc-1")).resolves.toBeNull();
        await expect(fetchStoryStatus("pmc-1", "st-1")).resolves.toBeNull();
      } finally {
        api.restore();
      }
    });

    it("returns null on HTTP 404 and rethrows HTTP 500 for story endpoints", async () => {
      const api = installMockRaidBoardApi({
        routes: {
          "GET story/index": jsonResponse({ error: "missing" }, 404),
          "GET story/status": jsonResponse({ error: "boom" }, 500),
        },
      });

      try {
        await expect(fetchStoryIndex()).resolves.toBeNull();
        await expect(fetchStoryStatus("pmc-1")).rejects.toMatchObject({
          name: "ApiError",
          status: 500,
          errorCode: "boom",
        });
      } finally {
        api.restore();
      }
    });
  });

  describe("query param serialization and request wrappers", () => {
    it("strips undefined and empty-string query params while preserving non-empty params", async () => {
      const api = installMockRaidBoardApi();

      try {
        await fetchMeta(undefined);
        await fetchMeta("");
        await fetchMeta("pmc-alpha");
        await fetchStatus("", "");
        await fetchStatus("pmc-alpha", "st-42");
        await fetchItems("pmc-alpha", "");
        await fetchHideout(undefined, "ho-7");
        await fetchSkills("pmc-alpha", "sk-3");
        await fetchAchievements("pmc-alpha", "ach-9");
        await fetchIndexTree("pmc-alpha");
        await fetchVersions("pmc-alpha");
        await fetchPinnedTasks("pmc-alpha");
        await fetchTaskNotes("pmc-alpha");
        await fetchStoryIndex("pmc-alpha");
        await fetchStoryStatus("pmc-alpha", "story-v2");

        const urls = api.requests.map((r) => r.url);
        expect(urls).toEqual([
          "/raidboard/api/meta",
          "/raidboard/api/meta",
          "/raidboard/api/meta?profileId=pmc-alpha",
          "/raidboard/api/status",
          "/raidboard/api/status?profileId=pmc-alpha&knownStatusVersion=st-42",
          "/raidboard/api/items?profileId=pmc-alpha",
          "/raidboard/api/hideout?knownHideoutVersion=ho-7",
          "/raidboard/api/skills?profileId=pmc-alpha&knownSkillsVersion=sk-3",
          "/raidboard/api/achievements?profileId=pmc-alpha&knownAchievementsVersion=ach-9",
          "/raidboard/api/index?profileId=pmc-alpha",
          "/raidboard/api/versions?profileId=pmc-alpha",
          "/raidboard/api/settings/pins?profileId=pmc-alpha",
          "/raidboard/api/settings/notes?profileId=pmc-alpha",
          "/raidboard/api/story/index?profileId=pmc-alpha",
          "/raidboard/api/story/status?profileId=pmc-alpha&knownStoryStatusVersion=story-v2",
        ]);
      } finally {
        api.restore();
      }
    });

    it("serializes settings, pins, notes, and rebuild POST payloads accurately", async () => {
      const api = installMockRaidBoardApi();

      try {
        await fetchTaskVisibility();
        await updateTaskVisibility({ showArenaTasks: false });
        await fetchLocaleSettings();
        await updateLocale("ru");
        await setProfile("pmc-test-1");
        await updatePins({
          profileId: "pmc-test-1",
          pinnedTaskIds: ["t-1"],
          pinnedHideoutTargets: ["10:2"],
          pinnedItemTpls: ["tpl-1"],
          pinnedCraftIds: ["c-1"],
        });
        await updatePinnedTasks(["t-2"], undefined, ["10:3"], ["c-2"]);
        await saveTaskNote("t-1", "Bring key", "pmc-test-1");
        await replaceTaskNotes({ "t-1": "Updated note" }, "pmc-test-1");
        await triggerRebuild();
        await fetchRebuildStatus();

        const pinReq = api.requests.find(
          (r) => r.method === "POST" && r.routeKey === "settings/pins"
        );
        expect(pinReq?.body).toEqual({
          profileId: "pmc-test-1",
          pinnedTaskIds: ["t-1"],
          pinnedHideoutTargets: ["10:2"],
          pinnedItemTpls: ["tpl-1"],
          pinnedCraftIds: ["c-1"],
        });

        const noteReq = api.requests.find(
          (r) => r.method === "POST" && r.routeKey === "settings/notes"
        );
        expect(noteReq?.body).toEqual({
          taskId: "t-1",
          note: "Bring key",
          profileId: "pmc-test-1",
        });

        const rebuildReq = api.requests.find(
          (r) => r.method === "POST" && r.routeKey === "admin/rebuild"
        );
        expect(rebuildReq).toBeDefined();
      } finally {
        api.restore();
      }
    });
  });
});
