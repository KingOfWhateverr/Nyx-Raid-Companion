// @vitest-environment happy-dom

import { render } from "preact";
import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { App } from "../App";
import { CommandSearchModal, resolveSearchItemKeepVerdict } from "../components/CommandSearchModal";
import { CraftSuggestionsBadge } from "../components/CraftSuggestionsBadge";
import { RaidPrepPanel } from "../components/RaidPrepPanel";
import { TaskDetailContent } from "../components/TaskDetailContent";
import {
  buildGlobalPinnedLootList,
  evaluateItemKeepVerdict,
  findCraftSuggestionsForTpls,
} from "../domain/hideoutIntel";
import { buildItemAllocations, evaluateGunsmithTaskReadiness } from "../domain/itemAllocation";
import {
  buildChoiceForkMap,
  buildUnlockSearchEntries,
  collectTaskDerankRisks,
  computeTargetPathCost,
  getDirectedTaskConsequences,
  searchUnlockEntries,
} from "../domain/progressionIntel";
import { buildRaidPrepSummary } from "../domain/raidPrep";
import { evaluateRepeatableTasksTriage } from "../domain/repeatableTriage";
import { buildSettingsBackupPayload } from "../domain/settingsBackup";
import { buildLiveStatusMaps, buildTaskIndex } from "../domain/taskIndex";
import { evaluateTraderOffersForTpls } from "../domain/traderOffers";
import { appStore } from "../state/store";
import type {
  AchievementProgressResponseDto,
  HideoutProgressResponseDto,
  MapExfilDto,
  PmcLoadoutSnapshotDto,
  RaidBoardMetaDto,
  RaidBoardVersionsResponseDto,
  RepeatableTaskDto,
  RequiredItemInventoryStackDto,
  TaskBranchDto,
  TaskStatusTraderInfoDto,
  TaskTreeIndexResponseDto,
  TraderItemOfferDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import { buildRedactedDiagnosticsReport, SettingsView } from "../views/SettingsView";

const PRAPOR_ID = "54cb50c76803fa8b248b4571";
const THERAPIST_ID = "54cb57776803fa99248b456e";
const SKIER_ID = "58330581ace78e27b8b10cee";
const PEACEKEEPER_ID = "5935c25fb3acc3127c3d8cd9";
const MECHANIC_ID = "5a7c2eca46aef81a7ca2145d";

const ROUBLES_TPL = "5449016a4bdc2d6f028b456f";
const DOLLARS_TPL = "5696686a4bdc2da3298b456a";

function jsonResponse(payload: unknown, status = 200): Response {
  return new Response(JSON.stringify(payload), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

function makeTask(
  partial: Partial<TaskBranchDto> & Pick<TaskBranchDto, "taskId" | "traderId">
): TaskBranchDto {
  return {
    taskName: partial.taskName ?? partial.title ?? partial.taskId,
    title: partial.title ?? partial.taskId,
    minLevel: 1,
    requiredSide: "Pmc",
    prerequisiteTaskIds: [],
    startRequirements: [],
    rewards: [],
    startingItems: [],
    failRewards: [],
    completionState: "Unknown",
    acceptDelaySecondsMin: null,
    acceptDelaySecondsMax: null,
    leadsTo: [],
    unlockedBy: [],
    linkedOtherTraderTasks: [],
    objectives: [],
    failConditions: [],
    failRules: [],
    ...partial,
  };
}

function makeMetaAndTree(tasks: TaskBranchDto[]): {
  meta: RaidBoardMetaDto;
  tree: TaskTreeIndexResponseDto;
} {
  const traders = [
    { traderId: PRAPOR_ID, name: "Prapor", slug: "prapor", order: 1 },
    { traderId: THERAPIST_ID, name: "Therapist", slug: "therapist", order: 2 },
    { traderId: SKIER_ID, name: "Skier", slug: "skier", order: 3 },
    { traderId: PEACEKEEPER_ID, name: "Peacekeeper", slug: "peacekeeper", order: 4 },
    { traderId: MECHANIC_ID, name: "Mechanic", slug: "mechanic", order: 5 },
  ];

  const meta: RaidBoardMetaDto = {
    modVersion: "1.0.0-bc.1",
    indexVersion: "idx-wave-bc",
    indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
    collectorTaskId: "collector-none",
    localeCode: "en",
    traders,
    maps: [
      { mapId: "bigmap", name: "Customs", order: 1, isSynthetic: false },
      { mapId: "woods", name: "Woods", order: 2, isSynthetic: false },
    ],
    specialItemTpls: [],
  };

  const tree: TaskTreeIndexResponseDto = {
    apiVersion: "1.0.0",
    indexVersion: "idx-wave-bc",
    generatedAtUtc: "2026-12-13T00:00:00Z",
    buildDurationMs: 2,
    stats: {
      traderCount: traders.length,
      taskCount: tasks.length,
      leafCount: 0,
      unresolvedLeafCount: 0,
    },
    traders: traders.map((tr) => ({
      traderId: tr.traderId,
      name: tr.name,
      tasks: tasks.filter((t) => t.traderId === tr.traderId),
    })),
  };

  return { meta, tree };
}

describe("Wave B & Wave C Remediation Regressions", () => {
  let mountContainer: HTMLDivElement | null = null;

  beforeEach(() => {
    window.localStorage.clear();
    window.sessionStorage.clear();
    appStore.destroy();
    mountContainer = document.createElement("div");
    document.body.appendChild(mountContainer);
  });

  afterEach(() => {
    if (mountContainer) {
      render(null, mountContainer);
      mountContainer.remove();
      mountContainer = null;
    }
    appStore.destroy();
    vi.restoreAllMocks();
    vi.useRealTimers();
  });

  it("H-10 & H-11: mid-flight selectProfile during pollTick clears prior profile state, keeps 3.5s polling alive, and rolls back failed profile switches", async () => {
    vi.useFakeTimers();

    let serverSelectedProfileId = "pmc-a";
    let failSetProfile = false;
    let pendingVersionsResolve: ((res: Response) => void) | null = null;
    let holdNextVersions = false;

    const profiles = [
      { profileId: "pmc-a", nickname: "AlphaUsec", side: "Usec", level: 20, experience: 300000 },
      { profileId: "pmc-b", nickname: "BravoBear", side: "Bear", level: 8, experience: 40000 },
    ];

    const q1 = makeTask({ taskId: "q-valid", title: "Debut", traderId: PRAPOR_ID });
    const { meta, tree } = makeMetaAndTree([q1]);

    const fetchSpy = vi
      .spyOn(globalThis, "fetch")
      .mockImplementation((input: RequestInfo | URL, init?: RequestInit) => {
        const url = new URL(
          typeof input === "string" ? input : input.toString(),
          "http://localhost"
        );
        const path = url.pathname;
        const requestedProfileId = url.searchParams.get("profileId") || serverSelectedProfileId;
        const activeProf = profiles.find((p) => p.profileId === requestedProfileId) ?? profiles[0];

        if (path === "/raidboard/api/meta") {
          return Promise.resolve(jsonResponse(meta));
        }
        if (path === "/raidboard/api/profiles") {
          return Promise.resolve(
            jsonResponse({
              selectedProfileId: serverSelectedProfileId,
              profiles,
            })
          );
        }
        if (path === "/raidboard/api/index") {
          return Promise.resolve(jsonResponse(tree));
        }
        if (path === "/raidboard/api/versions") {
          const payload: RaidBoardVersionsResponseDto = {
            apiVersion: "1.0.0",
            indexVersion: tree.indexVersion,
            profileId: activeProf.profileId,
            statusVersion: `st-${activeProf.profileId}`,
            itemsVersion: `it-${activeProf.profileId}`,
            hideoutVersion: `ho-${activeProf.profileId}`,
            skillsVersion: `sk-${activeProf.profileId}`,
            achievementsVersion: `ach-${activeProf.profileId}`,
          };
          if (holdNextVersions) {
            holdNextVersions = false;
            return new Promise<Response>((resolve) => {
              pendingVersionsResolve = resolve;
            });
          }
          return Promise.resolve(jsonResponse(payload));
        }
        if (path === "/raidboard/api/status") {
          return Promise.resolve(
            jsonResponse({
              apiVersion: "1.0.0",
              indexVersion: tree.indexVersion,
              statusVersion: `st-${activeProf.profileId}`,
              generatedAtUtc: "2026-12-13T00:00:00Z",
              stats: {
                taskCount: 1,
                objectiveCount: 0,
                completeObjectiveCount: 0,
                inProgressObjectiveCount: 0,
                unknownObjectiveCount: 0,
              },
              profile: activeProf,
              traders: [],
              tasks: [
                {
                  taskId: "q-valid",
                  status: TaskStatus.Started,
                  completedConditionIds: [],
                  objectives: [],
                },
              ],
              repeatableTasks: [],
            })
          );
        }
        if (path === "/raidboard/api/items") {
          return Promise.resolve(
            jsonResponse({
              apiVersion: "1.0.0",
              indexVersion: tree.indexVersion,
              itemsVersion: `it-${activeProf.profileId}`,
              generatedAtUtc: "2026-12-13T00:00:00Z",
              profile: activeProf,
              trackedTemplateCount: 1,
              items:
                activeProf.profileId === "pmc-a"
                  ? [{ templateId: "tpl-alpha-secret", count: 7, foundInRaid: true }]
                  : [{ templateId: "tpl-bravo-only", count: 1, foundInRaid: false }],
              categoryCounts: {},
              loadout: null,
              ownedKeys: [],
            })
          );
        }
        if (path === "/raidboard/api/hideout") {
          return Promise.resolve(
            jsonResponse({
              apiVersion: "1.0.0",
              hideoutVersion: `ho-${activeProf.profileId}`,
              generatedAtUtc: "2026-12-13T00:00:00Z",
              profile: activeProf,
              areas: [],
            })
          );
        }
        if (path === "/raidboard/api/skills") {
          return Promise.resolve(
            jsonResponse({
              apiVersion: "1.0.0",
              indexVersion: tree.indexVersion,
              skillsVersion: `sk-${activeProf.profileId}`,
              generatedAtUtc: "2026-12-13T00:00:00Z",
              profile: activeProf,
              groups: [
                {
                  skillId: activeProf.profileId,
                  skillName: activeProf.nickname,
                  currentXp: 500,
                  currentLevel: 5,
                  currentLevelStartXp: 500,
                  nextLevelXp: 600,
                  isElite: false,
                  requirements: [],
                },
              ],
            })
          );
        }
        if (path === "/raidboard/api/achievements") {
          return Promise.resolve(
            jsonResponse({
              apiVersion: "1.0.0",
              achievementsVersion: `ach-${activeProf.profileId}`,
              generatedAtUtc: "2026-12-13T00:00:00Z",
              profile: activeProf,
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
            })
          );
        }
        if (path === "/raidboard/api/settings/task-visibility") {
          return Promise.resolve(jsonResponse({ showArenaTasks: true }));
        }
        if (path === "/raidboard/api/settings/locale") {
          return Promise.resolve(
            jsonResponse({
              ok: true,
              currentLocaleCode: "en",
              availableLocaleCodes: ["en"],
              enabledLocaleCodes: ["en"],
            })
          );
        }
        if (path === "/raidboard/api/settings/pins") {
          return Promise.resolve(
            jsonResponse({
              ok: true,
              initialized: true,
              profileId: activeProf.profileId,
              pinnedTaskIds: [],
              pinnedHideoutTargets: [],
              pinnedCraftIds: [],
            })
          );
        }
        if (path === "/raidboard/api/settings/notes") {
          return Promise.resolve(
            jsonResponse({
              ok: true,
              initialized: true,
              profileId: activeProf.profileId,
              notes: {},
            })
          );
        }
        if (path === "/raidboard/api/settings/profile" && init?.method === "POST") {
          if (failSetProfile) {
            return Promise.resolve(jsonResponse({ error: "disk_error" }, 500));
          }
          const body = JSON.parse(String(init.body));
          serverSelectedProfileId = body.profileId;
          return Promise.resolve(
            jsonResponse({ ok: true, selectedProfileId: serverSelectedProfileId })
          );
        }

        throw new Error(`Unexpected fetch path: ${path}`);
      });

    // Boot with an invalid ?task=bad_id query to also verify H-16 stale task param sanitization
    window.history.replaceState(null, "", "/raidboard?view=raid-prep&task=nonexistent-task");
    appStore.start();
    for (let i = 0; i < 30; i++) {
      await Promise.resolve();
      if (appStore.getState().bootPhase === "ready") break;
    }

    expect(appStore.getState().bootPhase).toBe("ready");
    expect(appStore.getState().route.task).toBeNull();
    expect(appStore.getState().inventoryStacks[0]?.templateId).toBe("tpl-alpha-secret");
    expect(appStore.getState().skillGroups[0]?.skillId).toBe("pmc-a");

    // 1. Trigger a 3.5s pollTick for pmc-a and hold its /api/versions response mid-flight
    holdNextVersions = true;
    await vi.advanceTimersByTimeAsync(3500);
    expect(pendingVersionsResolve).not.toBeNull();

    // 2. Switch to pmc-b while pmc-a's pollTick is in-flight
    const switchPromise = appStore.selectProfile("pmc-b");
    // Prior profile's private stash/skills must be cleared immediately before pmc-b finishes loading
    expect(appStore.getState().inventoryStacks).toEqual([]);

    // Resolve the stale pmc-a /api/versions request while selectProfile("pmc-b") completes
    pendingVersionsResolve!(
      jsonResponse({
        apiVersion: "1.0.0",
        indexVersion: tree.indexVersion,
        profileId: "pmc-a",
        statusVersion: "st-pmc-a",
        itemsVersion: "it-pmc-a",
        hideoutVersion: "ho-pmc-a",
        skillsVersion: "sk-pmc-a",
        achievementsVersion: "ach-pmc-a",
      })
    );
    await switchPromise;

    expect(appStore.getState().selectedProfileId).toBe("pmc-b");
    expect(appStore.getState().inventoryStacks[0]?.templateId).toBe("tpl-bravo-only");
    expect(appStore.getState().skillGroups[0]?.skillId).toBe("pmc-b");

    // 3. Verify 3.5s automatic polling is STILL armed after the mid-flight profile switch!
    fetchSpy.mockClear();
    await vi.advanceTimersByTimeAsync(3500);
    const postSwitchPolls = fetchSpy.mock.calls.map((c) => String(c[0]));
    expect(postSwitchPolls).toContain("/raidboard/api/versions?profileId=pmc-b");

    // 4. Failed POST /api/settings/profile rolls back selectedProfileId cleanly so retry isn't blocked
    failSetProfile = true;
    await appStore.selectProfile("pmc-a");
    expect(appStore.getState().selectedProfileId).toBe("pmc-b");
    expect(appStore.getState().activeProfile?.profileId).toBe("pmc-b");
  });

  it("H-11, H-14 & M-33: pins/notes are strictly server-authoritative (ignoring legacy localStorage), 409 note cap rejects cleanly, delayed backup import aborts on profile switch, and TaskDetailContent resets draft on profile switch", async () => {
    const q1 = makeTask({ taskId: "q-note-1", title: "Checking", traderId: PRAPOR_ID });
    const { meta, tree } = makeMetaAndTree([q1]);

    // Pre-seed legacy localStorage pin/note keys to verify server-authoritative hydration ignores them
    window.localStorage.setItem("nrc:pins:v2:pmc-a", JSON.stringify(["q-note-1"]));
    window.localStorage.setItem(
      "nrc:notes:v1:pmc-a",
      JSON.stringify({ "q-note-1": "Stale deleted local note" })
    );

    let noteCapExceeded = false;
    let activeProfileId = "pmc-a";

    vi.spyOn(globalThis, "fetch").mockImplementation(
      async (input: RequestInfo | URL, init?: RequestInit) => {
        const url = new URL(
          typeof input === "string" ? input : input.toString(),
          "http://localhost"
        );
        const path = url.pathname;
        const pid = url.searchParams.get("profileId") || activeProfileId;
        const profile = {
          profileId: pid,
          nickname: pid === "pmc-a" ? "Alpha" : "Bravo",
          side: "Usec",
          level: 12,
          experience: 80000,
        };

        if (path === "/raidboard/api/meta") return jsonResponse(meta);
        if (path === "/raidboard/api/profiles") {
          return jsonResponse({
            selectedProfileId: activeProfileId,
            profiles: [
              { profileId: "pmc-a", nickname: "Alpha", side: "Usec", level: 12 },
              { profileId: "pmc-b", nickname: "Bravo", side: "Bear", level: 15 },
            ],
          });
        }
        if (path === "/raidboard/api/index") return jsonResponse(tree);
        if (path === "/raidboard/api/status") {
          return jsonResponse({
            apiVersion: "1.0.0",
            indexVersion: tree.indexVersion,
            statusVersion: "st-1",
            generatedAtUtc: "2026-12-13T00:00:00Z",
            stats: {
              taskCount: 1,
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
            indexVersion: tree.indexVersion,
            itemsVersion: "it-1",
            generatedAtUtc: "2026-12-13T00:00:00Z",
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
            generatedAtUtc: "2026-12-13T00:00:00Z",
            profile,
            areas: [],
          });
        }
        if (path === "/raidboard/api/skills") {
          return jsonResponse({
            apiVersion: "1.0.0",
            indexVersion: tree.indexVersion,
            skillsVersion: "sk-1",
            generatedAtUtc: "2026-12-13T00:00:00Z",
            profile,
            groups: [],
          });
        }
        if (path === "/raidboard/api/achievements") {
          return jsonResponse({
            apiVersion: "1.0.0",
            achievementsVersion: "ach-1",
            generatedAtUtc: "2026-12-13T00:00:00Z",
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
          if (init?.method === "POST") {
            const body = JSON.parse(String(init.body));
            return jsonResponse({
              ok: true,
              initialized: true,
              profileId: body.profileId ?? activeProfileId,
              pinnedTaskIds: body.pinnedTaskIds ?? [],
              pinnedHideoutTargets: body.pinnedHideoutTargets ?? [],
              pinnedCraftIds: body.pinnedCraftIds ?? [],
            });
          }
          return jsonResponse({
            ok: true,
            initialized: true,
            profileId: pid,
            pinnedTaskIds: [],
            pinnedHideoutTargets: [],
            pinnedCraftIds: [],
          });
        }
        if (path === "/raidboard/api/settings/notes") {
          if (init?.method === "POST") {
            if (noteCapExceeded) {
              return jsonResponse({ ok: false, error: "note_limit_reached" }, 409);
            }
            const body = JSON.parse(String(init.body));
            const nextNotes =
              body.notes ??
              (typeof body.taskId === "string" && typeof body.note === "string" && body.note.trim()
                ? { [body.taskId]: body.note.trim() }
                : {});
            return jsonResponse({
              ok: true,
              initialized: true,
              profileId: body.profileId ?? activeProfileId,
              notes: nextNotes,
            });
          }
          return jsonResponse({
            ok: true,
            initialized: true,
            profileId: pid,
            notes: {},
          });
        }
        if (path === "/raidboard/api/settings/profile" && init?.method === "POST") {
          const body = JSON.parse(String(init.body));
          activeProfileId = body.profileId;
          return jsonResponse({ ok: true, selectedProfileId: activeProfileId });
        }

        throw new Error(`Unexpected fetch path: ${path}`);
      }
    );

    await appStore.bootstrap();

    // 1. Server-authoritative pins & notes ignore legacy localStorage and persist exclusively via /api/settings/{pins,notes}
    expect(appStore.getState().pinnedTaskIds.size).toBe(0);
    expect(appStore.getState().taskNotes).toEqual({});
    window.localStorage.clear();

    const saveRes = await appStore.setTaskNote("q-note-1", "Server authoritative note");
    expect(saveRes).toEqual({ ok: true });
    expect(appStore.getState().taskNotes).toEqual({ "q-note-1": "Server authoritative note" });
    expect(
      Object.keys(window.localStorage).some(
        (k) => k.startsWith("nrc:pins:") || k.startsWith("nrc:notes:")
      )
    ).toBe(false);
    await appStore.setTaskNote("q-note-1", "");
    expect(appStore.getState().taskNotes).toEqual({});

    // 2. M-33: Empty notes export includes explicit `notes: {}`
    const emptyBackup = buildSettingsBackupPayload({
      selectedProfileId: "pmc-a",
      activeProfile: { profileId: "pmc-a", nickname: "Alpha" },
      pinnedTaskIds: new Set(),
      pinnedHideoutTargets: new Set(),
      pinnedCraftIds: [],
      allocationPriority: "tasks_first",
      includeRepeatablesInItems: true,
      taskVisibility: null,
      taskNotes: {},
    });
    expect(emptyBackup.notes).toEqual({});

    // 3. H-14: 409 note_limit_reached resolves { ok: false, error: "note_limit_reached" } & rolls back optimistic note
    noteCapExceeded = true;
    const capRes = await appStore.setTaskNote("q-note-1", "501st note");
    expect(capRes).toEqual({ ok: false, error: "note_limit_reached" });
    expect(appStore.getState().taskNotes["q-note-1"]).toBeUndefined();
    noteCapExceeded = false;

    // 4. H-11: Delayed backup import started on pmc-a aborts without touching pmc-b if profile switches mid-read
    let resolveFileText: ((txt: string) => void) | null = null;
    const delayedFile = {
      text: () =>
        new Promise<string>((resolve) => {
          resolveFileText = resolve;
        }),
    } as unknown as File;

    const importPromise = appStore.importSettingsBackup(delayedFile);
    await appStore.selectProfile("pmc-b");
    const alphaBackupJson = JSON.stringify(
      buildSettingsBackupPayload({
        selectedProfileId: "pmc-a",
        activeProfile: { profileId: "pmc-a", nickname: "Alpha" },
        pinnedTaskIds: new Set(["q-note-1"]),
        pinnedHideoutTargets: new Set(),
        pinnedCraftIds: [],
        allocationPriority: "tasks_first",
        includeRepeatablesInItems: true,
        taskVisibility: null,
        taskNotes: { "q-note-1": "Alpha private note" },
      })
    );
    resolveFileText!(alphaBackupJson);
    const importRes = await importPromise;
    expect(importRes.ok).toBe(true);
    expect(appStore.getState().selectedProfileId).toBe("pmc-b");
    expect(appStore.getState().pinnedTaskIds.has("q-note-1")).toBe(false);
    expect(appStore.getState().taskNotes["q-note-1"]).toBeUndefined();

    // 5. H-11: TaskDetailContent clears unsaved noteDraft when selectedProfileId changes
    const taskIndex = appStore.getState().taskIndex!;
    const statusMaps = appStore.getState().statusMaps;
    await act(async () => {
      render(
        <TaskDetailContent
          task={q1}
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          onSelectTask={() => {}}
        />,
        mountContainer!
      );
    });
    const addNoteBtn = mountContainer!.querySelector(
      ".nrc-note-toggle-row button"
    ) as HTMLButtonElement;
    expect(addNoteBtn).not.toBeNull();
    await act(async () => {
      addNoteBtn.click();
    });
    const textarea = mountContainer!.querySelector("textarea") as HTMLTextAreaElement;
    expect(textarea).not.toBeNull();
    await act(async () => {
      textarea.value = "Unsaved Bravo draft";
      textarea.dispatchEvent(new Event("input", { bubbles: true }));
    });
    expect(textarea.value).toBe("Unsaved Bravo draft");

    await act(async () => {
      await appStore.selectProfile("pmc-a");
      render(
        <TaskDetailContent
          task={q1}
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          onSelectTask={() => {}}
        />,
        mountContainer!
      );
    });
    const addNoteBtnAfterSwitch = mountContainer!.querySelector(
      ".nrc-note-toggle-row button"
    ) as HTMLButtonElement;
    expect(addNoteBtnAfterSwitch).not.toBeNull();
    await act(async () => {
      addNoteBtnAfterSwitch.click();
    });
    const textareaAfterSwitch = mountContainer!.querySelector("textarea") as HTMLTextAreaElement;
    expect(textareaAfterSwitch.value).toBe("");
  });

  it("H-12 & H-13: pinned craft ingredients & Math.max tools feed Keep/Sell verdicts, constructing stage preserves next pinned stage, unlocked crafts omit Task Locked, and busy tools are counted once", async () => {
    const toolTpl = "tpl-leatherman";
    const matTpl = "tpl-uhmwpe";
    const stage3Tpl = "tpl-military-filter";
    const anyA = "tpl-med-a";
    const anyB = "tpl-med-b";

    const qAny = makeTask({
      taskId: "q-any-meds",
      title: "Med Supply",
      traderId: THERAPIST_ID,
      objectives: [
        {
          objectiveId: "o-any",
          conditionId: "c-any",
          rootConditionId: "c-any",
          taskId: "q-any-meds",
          map: null,
          taskType: "HandoverItem",
          targetTaskId: null,
          conditionText: "Hand over 3 medkits",
          requiredCount: 3,
          requiredItems: [
            {
              targetItemTpls: [anyA, anyB],
              targetItemLabels: ["Med A", "Med B"],
              quantity: 3,
              foundInRaid: true,
              targetMatch: "AnyOf",
            },
          ],
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
      ],
    });

    const { meta, tree } = makeMetaAndTree([qAny]);
    const index = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-any-meds",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const hideout: HideoutProgressResponseDto = {
      apiVersion: "1.0.0",
      hideoutVersion: "ho-h12",
      generatedAtUtc: "2026-12-13T00:00:00Z",
      profile: { profileId: "p1", nickname: "Nyx", side: "Usec", level: 25 },
      areas: [
        {
          type: 10,
          name: "Workbench",
          currentLevel: 1,
          maxLevel: 3,
          progress01: 0.5,
          isConstructing: true, // Level 2 is currently constructing (already paid!)
          currentStageDescription: "",
          nextStage: null,
          upcomingStages: [
            {
              level: 2,
              description: "Constructing Lv.2",
              requirements: [
                {
                  kind: "Item",
                  display: "Paid Lv.2 Item",
                  required: 2,
                  current: 2,
                  isMet: true,
                  requiresFoundInRaid: false,
                  templateId: "tpl-lv2-paid",
                },
              ],
            },
            {
              level: 3,
              description: "Upcoming Lv.3",
              requirements: [
                {
                  kind: "Item",
                  display: "Military power filter",
                  required: 2,
                  current: 0,
                  isMet: false,
                  requiresFoundInRaid: false,
                  templateId: stage3Tpl,
                },
              ],
            },
          ],
        },
      ],
      craftRecipes: [
        {
          recipeId: "craft-1",
          areaType: 10,
          areaName: "Workbench",
          requiredAreaLevel: 1,
          endProductTpl: "tpl-out-1",
          endProductLabel: "Craft Out 1",
          count: 1,
          productionTimeSeconds: 1800,
          requiredTaskIds: ["q-unlock"],
          isLocked: true,
          isUnlocked: true,
          ingredients: [
            {
              templateId: toolTpl,
              label: "Leatherman Multitool",
              count: 1,
              requiresFoundInRaid: false,
              inStashCount: 1,
              inActiveCraftCount: 1,
              isTool: true,
            },
            {
              templateId: matTpl,
              label: "UHMWPE Fabric",
              count: 2,
              requiresFoundInRaid: false,
              inStashCount: 1,
              isTool: false,
            },
          ],
        },
        {
          recipeId: "craft-2",
          areaType: 10,
          areaName: "Workbench",
          requiredAreaLevel: 1,
          endProductTpl: "tpl-out-2",
          endProductLabel: "Craft Out 2",
          count: 1,
          productionTimeSeconds: 1800,
          requiredTaskIds: [],
          isLocked: false,
          isUnlocked: true,
          ingredients: [
            {
              templateId: toolTpl,
              label: "Leatherman Multitool",
              count: 1,
              requiresFoundInRaid: false,
              inStashCount: 1,
              inActiveCraftCount: 1,
              isTool: true,
            },
          ],
        },
      ],
    };

    // Player owns 0 loose Leatherman (1 is busy in active craft!), 1 UHMWPE, 0 Military Filter, 0 Med A, 5 FIR Med B
    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: matTpl, count: 1, foundInRaid: false },
      { templateId: anyB, count: 5, foundInRaid: true },
    ];

    const pinnedCraftIds = new Set(["craft-1", "craft-2"]);
    const pinnedHideoutTargets = new Set(["10:3"]);

    const alloc = buildItemAllocations(index, statusMaps, stash, hideout, {
      pinnedCraftIds,
      pinnedHideoutTargets,
    });

    // 1. Pinned craft consumable material (1 owned vs 2 needed) MUST be "keep", NEVER "safe_to_sell"
    const matVerdict = evaluateItemKeepVerdict(matTpl, alloc, stash, {
      pinnedCraftIds,
      hideoutProgress: hideout,
    });
    expect(matVerdict.verdict).toBe("keep");
    expect(matVerdict.totalNeeded).toBe(2);
    const searchMatVerdict = resolveSearchItemKeepVerdict(matTpl, "UHMWPE Fabric", alloc, stash, {
      pinnedCraftIds,
      hideoutProgress: hideout,
    });
    expect(searchMatVerdict.verdict).toBe("keep");

    // 2. Reusable tool across 2 pinned crafts uses Math.max(1, 1) === 1 (NOT 1 + 1 = 2!)
    const toolGroup = alloc.itemGroups.find((g) => g.targetItemTpls.includes(toolTpl))!;
    expect(toolGroup).toBeDefined();
    expect(toolGroup.totalNeeded).toBe(1);

    // 3. Constructing Level 2 has 0 remainingNeeded (already paid), while pinned Level 3's Military Filter (2x) is preserved
    //    both in full upcomingStages AND when upcomingStages is pre-filtered to [Level 3] with isConstructing=true!
    const lv2Group = alloc.itemGroups.find((g) => g.targetItemTpls.includes("tpl-lv2-paid"));
    expect(lv2Group?.totalNeeded ?? 0).toBe(0);
    const stage3Group = alloc.itemGroups.find((g) => g.targetItemTpls.includes(stage3Tpl))!;
    expect(stage3Group).toBeDefined();
    expect(stage3Group.totalNeeded).toBe(2);

    const prefilteredHideout: HideoutProgressResponseDto = {
      ...hideout,
      areas: [
        {
          ...hideout.areas[0],
          upcomingStages: [hideout.areas[0].upcomingStages[1]], // Only Level 3 at stageIdx 0 while isConstructing=true!
        },
      ],
    };
    const scopedAlloc = buildItemAllocations(index, statusMaps, stash, prefilteredHideout, {
      pinnedOnly: true,
      pinnedHideoutTargets,
    });
    expect(
      scopedAlloc.itemGroups.find((g) => g.targetItemTpls.includes(stage3Tpl))?.totalNeeded
    ).toBe(2);

    // 4. Unowned AnyOf alternative (0 of anyA, 5 FIR of anyB) never attributes surplus copies to anyA
    const anyAVerdict = resolveSearchItemKeepVerdict(anyA, "Med A", alloc, stash);
    expect(anyAVerdict.inStashTotal).toBe(0);
    expect(anyAVerdict.surplusTotal).toBe(0);

    // 5. H-13: 1 tool busy in active craft (0 loose in stash) counts as 1 owned in GlobalPinnedLoot (not 2!),
    //    and 0 loose free for starting craft-2 right now
    const globalLoot = buildGlobalPinnedLootList(
      index,
      statusMaps,
      stash,
      hideout,
      new Set(),
      new Set(),
      [],
      pinnedCraftIds
    );
    const pinnedToolRow = globalLoot.find((row) => row.templateId === toolTpl)!;
    expect(pinnedToolRow).toBeDefined();
    expect(pinnedToolRow.needed).toBe(1);
    expect(pinnedToolRow.inStash).toBe(1);
    expect(pinnedToolRow.shortage).toBe(0);

    const craft2Suggestions = findCraftSuggestionsForTpls(
      ["tpl-out-2"],
      hideout,
      index,
      statusMaps
    );
    expect(craft2Suggestions).toHaveLength(1);
    expect(craft2Suggestions[0].canCraftNow).toBe(false);

    // 6. H-13 DOM: CraftSuggestionsBadge with isLocked=true, isUnlocked=true does NOT render "Task Locked"
    const craft1Suggestion = {
      ...craft2Suggestions[0],
      recipe: {
        ...hideout.craftRecipes![0],
        isLocked: true,
        isUnlocked: true,
      },
      recipeId: "craft-1",
      stationReady: true,
      taskUnlocked: true,
      isLocked: true,
      canCraftNow: true,
      ingredientsReadyCount: 2,
      ingredientsTotalCount: 2,
    };

    await act(async () => {
      render(<CraftSuggestionsBadge suggestions={[craft1Suggestion]} />, mountContainer!);
    });
    const trigger = mountContainer!.querySelector(".nrc-craft-pill") as HTMLButtonElement;
    expect(trigger).not.toBeNull();
    await act(async () => {
      trigger.click();
    });
    const popover = document.body.querySelector(".nrc-craft-popover");
    expect(popover).not.toBeNull();
    expect(popover!.textContent).not.toContain("Task Locked");
  });

  it("H-15, M-07 & M-25: RaidPrep pairs FindItem+HandoverItem with partial progress, suppresses keys for completed map legs, checks Scabbard in equippedWeapons, marks stash-only V-Ex in_stash, and distinguishes On PMC vs In Pouch", async () => {
    const flashTpl = "tpl-flash-drive";
    const redRebelTpl = "tpl-red-rebel";
    const paracordTpl = "tpl-paracord";

    const qMultiMap = makeTask({
      taskId: "q-multimap-keys",
      title: "Multi-Map Recon",
      traderId: SKIER_ID,
      requiredKeys: [
        {
          templateId: "tpl-dorms-key",
          label: "Dorm room 206 key",
          mapId: "bigmap",
          room: "2-story Dorms 206",
          optional: false,
        },
        {
          templateId: "tpl-zb014-key",
          label: "ZB-014 key",
          mapId: "woods",
          room: "ZB-014 bunker",
          optional: false,
        },
      ],
      objectives: [
        {
          objectiveId: "o-customs-done",
          conditionId: "c-customs-done",
          rootConditionId: "c-customs-done",
          taskId: "q-multimap-keys",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "VisitPlace",
          targetTaskId: null,
          conditionText: "Scout Dorms 206 on Customs",
          requiredCount: 1,
          requiredItems: null,
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
        {
          objectiveId: "o-woods-open",
          conditionId: "c-woods-open",
          rootConditionId: "c-woods-open",
          taskId: "q-multimap-keys",
          map: { id: "woods", name: "Woods", source: "LocationId" },
          taskType: "VisitPlace",
          targetTaskId: null,
          conditionText: "Scout ZB-014 on Woods",
          requiredCount: 1,
          requiredItems: null,
          completionState: "Unknown",
          conditionIndex: 1,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
        {
          objectiveId: "o-find-flash",
          conditionId: "c-find-flash",
          rootConditionId: "c-find-flash",
          taskId: "q-multimap-keys",
          map: { id: "woods", name: "Woods", source: "LocationId" },
          taskType: "FindItem",
          targetTaskId: null,
          conditionText: "Find 3 Flash drives in raid",
          requiredCount: 3,
          requiredItems: [
            {
              targetItemTpls: [flashTpl],
              targetItemLabels: ["Secure Flash drive"],
              quantity: 3,
              foundInRaid: true,
              targetMatch: "AnyOf",
            },
          ],
          completionState: "Unknown",
          conditionIndex: 2,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
        {
          objectiveId: "o-hand-flash",
          conditionId: "c-hand-flash",
          rootConditionId: "c-hand-flash",
          taskId: "q-multimap-keys",
          map: { id: "woods", name: "Woods", source: "LocationId" },
          taskType: "HandoverItem",
          targetTaskId: null,
          conditionText: "Hand over 3 Flash drives",
          requiredCount: 3,
          requiredItems: [
            {
              targetItemTpls: [flashTpl],
              targetItemLabels: ["Secure Flash drive"],
              quantity: 3,
              foundInRaid: true,
              targetMatch: "AnyOf",
            },
          ],
          completionState: "Unknown",
          conditionIndex: 3,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
      ],
    });

    const { meta, tree } = makeMetaAndTree([qMultiMap]);
    const index = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-multimap-keys",
        status: TaskStatus.Started,
        completedConditionIds: ["c-customs-done"],
        objectives: [
          {
            objectiveId: "o-customs-done",
            conditionId: "c-customs-done",
            state: ObjectiveProgressState.Complete,
            progress: { current: 1, required: 1, percent: 100 },
            quantity: null,
          },
          {
            objectiveId: "o-find-flash",
            conditionId: "c-find-flash",
            state: ObjectiveProgressState.InProgress,
            progress: { current: 2, required: 3, percent: 67 },
            quantity: { current: 2, required: 3 },
          },
          {
            objectiveId: "o-hand-flash",
            conditionId: "c-hand-flash",
            state: ObjectiveProgressState.InProgress,
            progress: { current: 2, required: 3, percent: 67 },
            quantity: { current: 2, required: 3 },
          },
        ],
      },
    ]);

    const woodsExfils: MapExfilDto[] = [
      {
        exitName: "Cliff_Descent",
        displayName: "Cliff Descent",
        passageRequirement: "WearsItem",
        requiredItemTpl: redRebelTpl,
        requiredItemLabel: "Red Rebel ice pick",
        requiredItemCount: 1,
        requiredSlot: "Scabbard",
      },
      {
        exitName: "Cliff_Descent",
        displayName: "Cliff Descent",
        passageRequirement: "TransferItem",
        requiredItemTpl: paracordTpl,
        requiredItemLabel: "Paracord",
        requiredItemCount: 1,
      },
      {
        exitName: "Woods_VEx",
        displayName: "Bridge V-Ex",
        passageRequirement: "TransferItem",
        requiredItemTpl: ROUBLES_TPL,
        requiredItemLabel: "Roubles",
        requiredItemCount: 5000,
      },
    ];

    // Server places Scabbard in equippedWeapons; Paracord carried in rig/special slot; V-Ex cash only in stash
    const loadout: PmcLoadoutSnapshotDto = {
      equippedWeapons: [
        {
          slotId: "Scabbard",
          templateId: redRebelTpl,
          label: "Red Rebel ice pick",
          attachedMods: [],
        },
      ],
      equippedGear: [],
      carriedItems: [
        {
          templateId: paracordTpl,
          label: "Paracord",
          count: 1,
          firCount: 0,
          inSecuredContainerCount: 0,
          inSpecialSlotCount: 1,
        },
      ],
      taskRaidItems: [],
      taskStashItems: [],
    };

    // 1. Customs leg is 100% complete -> Customs Raid Prep must NOT tell player to bring Dorms 206 key!
    const customsPrep = buildRaidPrepSummary("bigmap", index, statusMaps, [], {
      ownedKeys: [
        {
          templateId: "tpl-dorms-key",
          inStashCount: 1,
          carriedCount: 0,
          inPouchCount: 0,
        },
      ],
    });
    expect(customsPrep?.requiredKeys ?? []).toHaveLength(0);

    // 2. Woods leg has incomplete objectives -> ZB-014 key carried in rig (inPouchCount=0, carriedCount=1)
    //    and Scabbard in equippedWeapons satisfies WearsItem, while stash-only RUB marks V-Ex "in_stash"
    const woodsPrep = buildRaidPrepSummary("woods", index, statusMaps, [], {
      mapExfils: woodsExfils,
      loadout,
      cashBalances: { rub: 50000, usd: 0, eur: 0 },
      ownedKeys: [
        {
          templateId: "tpl-zb014-key",
          inStashCount: 0,
          carriedCount: 1,
          inPouchCount: 0,
        },
      ],
    })!;
    expect(woodsPrep.requiredKeys).toHaveLength(1);
    expect(woodsPrep.requiredKeys[0].carriedCount).toBe(1);
    expect(woodsPrep.requiredKeys[0].inPouchCount).toBe(0);

    const cliff = woodsPrep.exfilReadiness.find((e) => e.exitName === "Cliff_Descent")!;
    expect(cliff.status).toBe("ready");
    const vex = woodsPrep.exfilReadiness.find((e) => e.exitName === "Woods_VEx")!;
    expect(vex.status).toBe("in_stash");

    // 3. Mount RaidPrepPanel for Woods to verify paired FindItem+HandoverItem shows 0/1 (NOT 0/6!)
    //    and carried loose key renders "On PMC" instead of "In Pouch"
    (appStore as unknown as { setState: (p: unknown) => void }).setState({
      taskIndex: index,
      statusMaps,
      inventoryStacks: [],
      ownedKeys: [
        {
          templateId: "tpl-zb014-key",
          inStashCount: 0,
          carriedCount: 1,
          inPouchCount: 0,
        },
      ],
    });

    await act(async () => {
      render(
        <RaidPrepPanel
          taskIndex={index}
          statusMaps={statusMaps}
          inventoryStacks={[]}
          selectedMapId="woods"
          includeAvailable={false}
          onIncludeAvailableChange={() => {}}
          pinnedOnly={false}
          onPinnedOnlyChange={() => {}}
        />,
        mountContainer!
      );
    });

    expect(mountContainer!.textContent).toContain("1× Secure Flash drive");
    expect(mountContainer!.textContent).not.toContain("6× Secure Flash drive");
    expect(mountContainer!.textContent).toContain("On PMC");
    expect(mountContainer!.textContent).not.toContain("In Pouch");
  });

  it("M-22, M-23, M-26, M-27, M-28, M-29 & M-30: AnyOf augmenting paths, twin Gunsmith mods, fail-stage/dogtagSide/barter offers, directed forks & reset deranks, status-aware path cost, expired repeatables, and hidden achievement spoiler masking", () => {
    const itemX = "tpl-item-x";
    const itemY = "tpl-item-y";
    const twinMount = "tpl-twin-mount";
    const baseGunA = "tpl-gun-a";
    const baseGunB = "tpl-gun-b";
    const dogtagUsec = "59f32c3b86f77472a31742f0";

    const qAnyFirst = makeTask({
      taskId: "q-any-xy",
      title: "Any X or Y",
      traderId: PRAPOR_ID,
      objectives: [
        {
          objectiveId: "o-xy",
          conditionId: "c-xy",
          rootConditionId: "c-xy",
          taskId: "q-any-xy",
          map: null,
          taskType: "HandoverItem",
          targetTaskId: null,
          conditionText: "Hand over X or Y",
          requiredCount: 1,
          requiredItems: [
            {
              targetItemTpls: [itemX, itemY],
              targetItemLabels: ["Item X", "Item Y"],
              quantity: 1,
              foundInRaid: true,
              targetMatch: "AnyOf",
            },
          ],
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
      ],
    });

    const qExactX = makeTask({
      taskId: "q-exact-x",
      title: "Exact X",
      traderId: THERAPIST_ID,
      objectives: [
        {
          objectiveId: "o-x",
          conditionId: "c-x",
          rootConditionId: "c-x",
          taskId: "q-exact-x",
          map: null,
          taskType: "HandoverItem",
          targetTaskId: null,
          conditionText: "Hand over X",
          requiredCount: 1,
          requiredItems: [
            {
              targetItemTpls: [itemX],
              targetItemLabels: ["Item X"],
              quantity: 1,
              foundInRaid: true,
              targetMatch: "AnyOf",
            },
          ],
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
      ],
    });

    const qFailedTask = makeTask({
      taskId: "q-failed",
      title: "Failed Task",
      traderId: SKIER_ID,
      objectives: [
        {
          objectiveId: "o-fail-item",
          conditionId: "c-fail-item",
          rootConditionId: "c-fail-item",
          taskId: "q-failed",
          map: null,
          taskType: "HandoverItem",
          targetTaskId: null,
          conditionText: "Should not reserve items when failed",
          requiredCount: 5,
          requiredItems: [
            {
              targetItemTpls: [itemY],
              targetItemLabels: ["Item Y"],
              quantity: 5,
              foundInRaid: true,
              targetMatch: "AnyOf",
            },
          ],
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
      ],
    });

    // M-23: Gunsmith with 2x identical twin mounts and 2 separate WeaponAssembly objectives
    const qTwinGunsmith = makeTask({
      taskId: "q-gs-twin",
      title: "Gunsmith Twin",
      traderId: MECHANIC_ID,
      objectives: [
        {
          objectiveId: "o-gs-1",
          conditionId: "c-gs-1",
          rootConditionId: "c-gs-1",
          taskId: "q-gs-twin",
          map: null,
          taskType: "WeaponAssembly",
          targetTaskId: null,
          conditionText: "Assemble Gun A with 2x Twin Mount",
          requiredCount: 1,
          requiredItems: null,
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
          weaponAssembly: {
            targetItemTpls: [baseGunA],
            targetItemLabels: ["Gun A"],
            containsItemTpls: [twinMount, twinMount],
            containsItemLabels: ["Twin Mount", "Twin Mount"],
            requiredCategoryIds: [],
            durability: null,
            ergonomics: null,
            recoil: null,
            magazineCapacity: null,
            weight: null,
            width: null,
            height: null,
            baseAccuracy: null,
            effectiveDistance: null,
            muzzleVelocity: null,
            emptyTacticalSlot: null,
          },
        },
        {
          objectiveId: "o-gs-2",
          conditionId: "c-gs-2",
          rootConditionId: "c-gs-2",
          taskId: "q-gs-twin",
          map: null,
          taskType: "WeaponAssembly",
          targetTaskId: null,
          conditionText: "Assemble Gun B",
          requiredCount: 1,
          requiredItems: null,
          completionState: "Unknown",
          conditionIndex: 1,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
          weaponAssembly: {
            targetItemTpls: [baseGunB],
            targetItemLabels: ["Gun B"],
            containsItemTpls: [],
            containsItemLabels: [],
            requiredCategoryIds: [],
            durability: null,
            ergonomics: null,
            recoil: null,
            magazineCapacity: null,
            weight: null,
            width: null,
            height: null,
            baseAccuracy: null,
            effectiveDistance: null,
            muzzleVelocity: null,
            emptyTacticalSlot: null,
          },
        },
      ],
    });

    // M-27: Directed chain C --fails--> B --fails--> A (not a mutual clique!) + TraderStandingReset
    const qDirA = makeTask({
      taskId: "q-dir-a",
      title: "Directed A",
      traderId: PRAPOR_ID,
      failRules: [
        {
          rootConditionId: "fr-ba",
          rootConditionType: "Quest",
          category: "QuestConsequence",
          triggerKind: "QuestStatus",
          effectKind: "FailQuest",
          effectScope: "Quest",
          targetTaskId: "q-dir-b",
          targetStatuses: [4],
        },
      ],
    });
    const qDirB = makeTask({
      taskId: "q-dir-b",
      title: "Directed B",
      traderId: THERAPIST_ID,
      rewards: [
        {
          type: "TraderStandingReset",
          label: "Prapor reputation resets to 0.00",
          amount: null,
          targetTraderId: PRAPOR_ID,
          standingValue: 0,
        },
      ],
      failRules: [
        {
          rootConditionId: "fr-cb",
          rootConditionType: "Quest",
          category: "QuestConsequence",
          triggerKind: "QuestStatus",
          effectKind: "FailQuest",
          effectScope: "Quest",
          targetTaskId: "q-dir-c",
          targetStatuses: [4],
        },
      ],
    });
    const qDirC = makeTask({
      taskId: "q-dir-c",
      title: "Directed C",
      traderId: SKIER_ID,
    });

    // M-28: Target task unlocked on q-failed reaching [Fail] (status 5) -> 0 remaining prereqs!
    const qRecovery = makeTask({
      taskId: "q-recovery",
      title: "Compensation Task",
      traderId: SKIER_ID,
      acceptDelaySecondsMin: 7200,
      prerequisiteTaskIds: ["q-failed"],
      unlockedBy: [
        {
          trigger: "OnFail",
          sourceTaskId: "q-failed",
          targetTaskId: "q-recovery",
          targetTraderId: SKIER_ID,
          targetStatuses: [TaskStatus.Fail],
        },
      ],
    });

    const { meta, tree } = makeMetaAndTree([
      qAnyFirst,
      qExactX,
      qFailedTask,
      qTwinGunsmith,
      qDirA,
      qDirB,
      qDirC,
      qRecovery,
    ]);
    meta.traders[0].loyaltyThresholds = [
      { loyaltyLevel: 1, minLevel: 1, minStanding: 0, minSalesSum: 0 },
      { loyaltyLevel: 2, minLevel: 15, minStanding: 0.2, minSalesSum: 0 },
    ];

    const index = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-any-xy",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-exact-x",
        status: TaskStatus.AvailableForStart,
        completedConditionIds: [],
        objectives: [],
      },
      { taskId: "q-failed", status: TaskStatus.Fail, completedConditionIds: [], objectives: [] },
      {
        taskId: "q-gs-twin",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-recovery",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: itemX, count: 1, foundInRaid: true },
      { templateId: itemY, count: 1, foundInRaid: true },
      { templateId: baseGunA, count: 1, foundInRaid: false },
      { templateId: twinMount, count: 1, foundInRaid: false },
      {
        templateId: dogtagUsec,
        count: 1,
        foundInRaid: true,
        dogtagLevel: 25,
        dogtagSide: "BEAR",
      },
    ];

    // M-22: Augmenting-path allocation assigns Y -> {X|Y} and X -> {X} with 0 shortage, and Failed task claims 0!
    const alloc = buildItemAllocations(index, statusMaps, stash, null);
    const xyGroup = alloc.itemGroups.find((g) => g.key.includes(itemY))!;
    const xGroup = alloc.itemGroups.find(
      (g) => g.targetItemTpls.length === 1 && g.targetItemTpls[0] === itemX
    )!;
    expect(xyGroup.shortageTotal).toBe(0);
    expect(xGroup.shortageTotal).toBe(0);
    expect(alloc.itemGroups.some((g) => g.commitments.some((c) => c.taskId === "q-failed"))).toBe(
      false
    );

    // M-23: Twin mounts demand 2 units (1 shortage when 1 owned), and owning Gun A does NOT mark Gun B ready!
    const mountGroup = alloc.itemGroups.find((g) => g.targetItemTpls.includes(twinMount))!;
    expect(mountGroup.totalNeeded).toBe(2);
    expect(mountGroup.shortageTotal).toBe(1);
    const gsReadiness = evaluateGunsmithTaskReadiness(qTwinGunsmith, stash, {});
    expect(gsReadiness?.status).toBe("partial");
    expect(gsReadiness?.weaponOwned).toBe(false);
    expect(gsReadiness?.totalChecks).toBe(4);
    expect(gsReadiness?.ownedCount).toBe(2);

    // M-26: Trader offers fail-stage unlock, multi-row barter contention, dogtagSide mismatch, and roubleEquivalent sort
    const traderStatusById = new Map<string, TaskStatusTraderInfoDto>([
      [
        PRAPOR_ID,
        {
          traderId: PRAPOR_ID,
          unlocked: true,
          disabled: false,
          loyaltyLevel: 2,
          standing: 0.25,
          salesSum: 2_000_000,
          nextResupply: 0,
        },
      ],
      [
        PEACEKEEPER_ID,
        {
          traderId: PEACEKEEPER_ID,
          unlocked: true,
          disabled: false,
          loyaltyLevel: 2,
          standing: 0.3,
          salesSum: 20_000,
          nextResupply: 0,
        },
      ],
    ]);

    const offersByTpl: Record<string, TraderItemOfferDto[]> = {
      [twinMount]: [
        {
          assortId: "off-fail-unlocked",
          traderId: PRAPOR_ID,
          traderName: "Prapor",
          itemTpl: twinMount,
          loyaltyLevel: 1,
          requiredTaskId: "q-failed",
          requiredTaskStage: "fail",
          isBarter: false,
          roubleEquivalent: 12000,
          costs: [{ templateId: ROUBLES_TPL, label: "Roubles", count: 12000, isCurrency: true }],
        },
        {
          assortId: "off-usd-cheaper",
          traderId: PEACEKEEPER_ID,
          traderName: "Peacekeeper",
          itemTpl: twinMount,
          loyaltyLevel: 1,
          isBarter: false,
          roubleEquivalent: 8500,
          costs: [{ templateId: DOLLARS_TPL, label: "Dollars", count: 60, isCurrency: true }],
        },
      ],
      [baseGunB]: [
        {
          assortId: "off-dup-barter",
          traderId: PRAPOR_ID,
          traderName: "Prapor",
          itemTpl: baseGunB,
          loyaltyLevel: 1,
          isBarter: true,
          costs: [
            { templateId: itemX, label: "Item X", count: 1, isCurrency: false },
            { templateId: itemX, label: "Item X", count: 1, isCurrency: false },
          ],
        },
        {
          assortId: "off-usec-dogtag",
          traderId: PEACEKEEPER_ID,
          traderName: "Peacekeeper",
          itemTpl: baseGunB,
          loyaltyLevel: 1,
          isBarter: true,
          costs: [
            {
              templateId: dogtagUsec,
              label: "USEC Dogtag",
              count: 1,
              isCurrency: false,
              dogtagMinLevel: 15,
              dogtagSide: "USEC",
            },
          ],
        },
      ],
    };

    const mountOffers = evaluateTraderOffersForTpls([twinMount], {
      traderOffers: offersByTpl,
      taskIndex: index,
      statusMaps,
      traderStatusById,
      inventoryStacks: stash,
      cashBalances: { rub: 50000, usd: 500, eur: 0 },
    });
    expect(mountOffers).toHaveLength(2);
    // Cheaper roubleEquivalent ($60 = 8,500 RUB) sorts ahead of 12,000 RUB, and fail-stage offer is available_now!
    expect(mountOffers[0].offer.assortId).toBe("off-usd-cheaper");
    expect(mountOffers[1].offer.assortId).toBe("off-fail-unlocked");
    expect(mountOffers[1].readiness).toBe("available_now");

    const gunBOffers = evaluateTraderOffersForTpls([baseGunB], {
      traderOffers: offersByTpl,
      taskIndex: index,
      statusMaps,
      traderStatusById,
      inventoryStacks: stash,
      cashBalances: { rub: 50000, usd: 500, eur: 0 },
    });
    const dupBarter = gunBOffers.find((o) => o.offer.assortId === "off-dup-barter")!;
    expect(dupBarter.canAffordBarter).toBe(false); // 1 owned X cannot satisfy two 1x X cost rows!
    const dogtagOffer = gunBOffers.find((o) => o.offer.assortId === "off-usec-dogtag")!;
    expect(dogtagOffer.canAffordBarter).toBe(false); // BEAR dogtag cannot satisfy USEC dogtagSide!

    // M-27: Directed consequences (B fails A, C fails B -> B does NOT fail C!) + TraderStandingReset derank
    const bConseq = getDirectedTaskConsequences("q-dir-b", index);
    expect(bConseq.fails.map((c) => c.taskId)).toEqual(["q-dir-a"]);
    expect(bConseq.failsWhen.map((c) => c.taskId)).toEqual(["q-dir-c"]);
    const forkMap = buildChoiceForkMap(index, statusMaps, traderStatusById);
    const bDeranks = collectTaskDerankRisks(qDirB, index, traderStatusById, forkMap.get("q-dir-b"));
    expect(bDeranks).toHaveLength(1);
    expect(bDeranks[0].traderId).toBe(PRAPOR_ID);
    expect(bDeranks[0].projectedLoyaltyLevel).toBe(1);

    // M-28: q-recovery is already Started (acceptDelay already served) and q-failed satisfied [Fail] -> 0 prereqs, 0 wait!
    const pathCost = computeTargetPathCost(["q-recovery"], index, statusMaps, traderStatusById, 20);
    expect(pathCost.remainingTaskCount).toBe(1);
    expect(pathCost.criticalPathTimeGateSeconds).toBe(0);

    // M-29: Expired repeatable with 100% covered FIR items is marked isExpired=true and NOT isInstantTurnIn
    const expiredDaily: RepeatableTaskDto = {
      taskId: "rq-exp-1",
      category: "Daily",
      traderId: PRAPOR_ID,
      traderName: "Prapor",
      title: "Expired Daily",
      status: TaskStatus.Started,
      endTimeUnix: 900,
      xpReward: 2000,
      rewards: [],
      objectives: [
        {
          objectiveId: "rq-o-1",
          conditionId: "rq-c-1",
          conditionType: "HandoverItem",
          text: "Hand over 1 Item X",
          map: null,
          requiredCount: 1,
          currentCount: 0,
          state: ObjectiveProgressState.InProgress,
          requiredItems: [
            {
              targetItemTpls: [itemX],
              targetItemLabels: ["Item X"],
              quantity: 1,
              foundInRaid: true,
              targetMatch: "AnyOf",
            },
          ],
        },
      ],
    };
    const [triagedExpired] = evaluateRepeatableTasksTriage(
      [expiredDaily],
      index,
      statusMaps,
      stash,
      1000
    );
    expect(triagedExpired.isExpired).toBe(true);
    expect(triagedExpired.isInstantTurnIn).toBe(false);

    // M-30: Hidden locked achievements are excluded from Unlocks search so spoilers never leak
    const achDto: AchievementProgressResponseDto = {
      apiVersion: "1.0.0",
      achievementsVersion: "ach-m30",
      generatedAtUtc: "2026-12-13T00:00:00Z",
      profile: { profileId: "p1", nickname: "Nyx", side: "Usec", level: 20 },
      summary: {
        total: 2,
        unlocked: 1,
        commonTotal: 1,
        commonUnlocked: 1,
        rareTotal: 0,
        rareUnlocked: 0,
        legendaryTotal: 1,
        legendaryUnlocked: 0,
      },
      achievements: [
        {
          achievementId: "ach-secret-locked",
          name: "Ultra Secret Spoiler Title",
          description: "Top secret",
          rarity: "Legendary",
          side: "All",
          hidden: true,
          isCustom: false,
          index: 0,
          imageUrl: null,
          isUnlocked: false,
          unlockedAtUnix: null,
          progressPercent: 0,
          showConditions: false,
          showProgress: false,
          progressBarEnabled: false,
          conditions: [],
          rewards: [{ type: "Item", label: "Secret Armband", amount: 1 }],
        },
        {
          achievementId: "ach-secret-unlocked",
          name: "Earned Secret Title",
          description: "Unlocked secret",
          rarity: "Common",
          side: "All",
          hidden: true,
          isCustom: false,
          index: 1,
          imageUrl: null,
          isUnlocked: true,
          unlockedAtUnix: 1700000000,
          progressPercent: 100,
          showConditions: true,
          showProgress: false,
          progressBarEnabled: false,
          conditions: [],
          rewards: [{ type: "Item", label: "Visible Reward", amount: 1 }],
        },
      ],
    };
    const unlockEntries = buildUnlockSearchEntries(index, statusMaps, {
      achievementsProgress: achDto,
      locale: "en",
    });
    expect(searchUnlockEntries(unlockEntries, "Ultra Secret Spoiler", 10)).toHaveLength(0);
    expect(searchUnlockEntries(unlockEntries, "Secret Armband", 10)).toHaveLength(0);
    expect(searchUnlockEntries(unlockEntries, "Visible Reward", 10)).toHaveLength(1);
  });

  it("M-31: CommandSearchModal stops Enter propagation on focused result rows so single Enter activates only the focused entry", async () => {
    const q1 = makeTask({ taskId: "q-first", title: "Alpha Recon", traderId: PRAPOR_ID });
    const q2 = makeTask({ taskId: "q-second", title: "Alpha Strike", traderId: THERAPIST_ID });
    const { meta, tree } = makeMetaAndTree([q1, q2]);
    const index = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([]);

    (appStore as unknown as { setState: (p: unknown) => void }).setState({
      taskIndex: index,
      statusMaps,
    });

    const openDrawerSpy = vi.spyOn(appStore, "openTaskDrawer");
    const onClose = vi.fn();

    await act(async () => {
      render(
        <CommandSearchModal
          open={true}
          taskIndex={index}
          statusMaps={statusMaps}
          onClose={onClose}
        />,
        mountContainer!
      );
    });

    const input = mountContainer!.querySelector(".nrc-command-input") as HTMLInputElement;
    expect(input).not.toBeNull();

    await act(async () => {
      input.value = "Alpha";
      input.dispatchEvent(new Event("input", { bubbles: true }));
    });

    const rows = Array.from(mountContainer!.querySelectorAll<HTMLElement>(".nrc-command-item"));
    expect(rows.length).toBeGreaterThanOrEqual(2);

    // Focus the SECOND row directly while activeIndex is still 0, then press Enter on the second row:
    // stopPropagation prevents modal backdrop handleKeyDown from firing a second navigation to row 0!
    rows[1].focus();
    await act(async () => {
      rows[1].dispatchEvent(
        new KeyboardEvent("keydown", { key: "Enter", bubbles: true, cancelable: true })
      );
    });

    expect(openDrawerSpy).toHaveBeenCalledTimes(1);
    expect(openDrawerSpy).toHaveBeenCalledWith("q-second");
    expect(onClose).toHaveBeenCalledTimes(1);
  });

  it("Pre-bc.1 Polish: 0 -> 1 fresh-install PMC creation auto-discovers profile in pollTick, dismisses onboarding banner, and Copy Diagnostics redacts nickname & profileId", async () => {
    vi.useFakeTimers();

    const q1 = makeTask({ taskId: "q-debut", title: "Debut", traderId: PRAPOR_ID });
    const { meta, tree } = makeMetaAndTree([q1]);

    let serverProfiles: Array<{
      profileId: string;
      nickname: string;
      side: string;
      level: number;
      experience: number;
    }> = [];

    vi.spyOn(globalThis, "fetch").mockImplementation(async (input: RequestInfo | URL) => {
      const url = new URL(typeof input === "string" ? input : input.toString(), "http://localhost");
      const path = url.pathname;
      const activeProf = serverProfiles[0] ?? {
        profileId: "",
        nickname: "",
        side: "",
        level: 0,
        experience: 0,
      };

      if (path === "/raidboard/api/meta") return jsonResponse(meta);
      if (path === "/raidboard/api/profiles") {
        return jsonResponse({
          selectedProfileId: activeProf.profileId,
          profiles: serverProfiles,
        });
      }
      if (path === "/raidboard/api/index") return jsonResponse(tree);
      if (path === "/raidboard/api/versions") {
        return jsonResponse({
          apiVersion: "1.1.0",
          indexVersion: tree.indexVersion,
          profileId: activeProf.profileId,
          statusVersion: `st-${activeProf.profileId || "empty"}`,
          itemsVersion: `it-${activeProf.profileId || "empty"}`,
          hideoutVersion: `ho-${activeProf.profileId || "empty"}`,
          skillsVersion: `sk-${activeProf.profileId || "empty"}`,
          achievementsVersion: `ach-${activeProf.profileId || "empty"}`,
        });
      }
      if (path === "/raidboard/api/status") {
        return jsonResponse({
          apiVersion: "1.1.0",
          indexVersion: tree.indexVersion,
          statusVersion: `st-${activeProf.profileId || "empty"}`,
          generatedAtUtc: "2026-12-13T00:00:00Z",
          stats: {
            taskCount: 1,
            objectiveCount: 0,
            completeObjectiveCount: 0,
            inProgressObjectiveCount: 0,
            unknownObjectiveCount: 0,
          },
          profile: activeProf,
          traders: [],
          tasks: [],
          repeatableTasks: [],
        });
      }
      if (path === "/raidboard/api/items") {
        return jsonResponse({
          apiVersion: "1.1.0",
          indexVersion: tree.indexVersion,
          itemsVersion: `it-${activeProf.profileId || "empty"}`,
          generatedAtUtc: "2026-12-13T00:00:00Z",
          profile: activeProf,
          trackedTemplateCount: 0,
          items: [],
          categoryCounts: {},
          loadout: null,
          ownedKeys: [],
        });
      }
      if (path === "/raidboard/api/hideout") {
        return jsonResponse({
          apiVersion: "1.1.0",
          hideoutVersion: `ho-${activeProf.profileId || "empty"}`,
          generatedAtUtc: "2026-12-13T00:00:00Z",
          profile: activeProf,
          hideoutFirPolicy: "mixed",
          areas: [],
        });
      }
      if (path === "/raidboard/api/skills") {
        return jsonResponse({
          apiVersion: "1.1.0",
          indexVersion: tree.indexVersion,
          skillsVersion: `sk-${activeProf.profileId || "empty"}`,
          generatedAtUtc: "2026-12-13T00:00:00Z",
          profile: activeProf,
          groups: [],
        });
      }
      if (path === "/raidboard/api/achievements") {
        return jsonResponse({
          apiVersion: "1.1.0",
          achievementsVersion: `ach-${activeProf.profileId || "empty"}`,
          generatedAtUtc: "2026-12-13T00:00:00Z",
          profile: activeProf,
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
          availableLocaleCodes: ["en", "ru"],
          enabledLocaleCodes: ["en", "ru"],
        });
      }
      if (path === "/raidboard/api/settings/pins") {
        return jsonResponse({
          ok: true,
          initialized: true,
          profileId: activeProf.profileId,
          pinnedTaskIds: activeProf.profileId ? ["q-debut"] : [],
          pinnedHideoutTargets: [],
          pinnedCraftIds: [],
        });
      }
      if (path === "/raidboard/api/settings/notes") {
        return jsonResponse({
          ok: true,
          initialized: true,
          profileId: activeProf.profileId,
          notes: activeProf.profileId ? { "q-debut": "First wipe note" } : {},
        });
      }

      throw new Error(`Unexpected fetch path: ${path}`);
    });

    await act(async () => {
      render(<App />, mountContainer!);
    });
    for (let i = 0; i < 30; i++) {
      await act(async () => {
        await Promise.resolve();
      });
      if (appStore.getState().bootPhase === "ready") break;
    }

    // 1. With 0 SPT profiles, App renders the non-blocking waiting banner
    expect(appStore.getState().bootPhase).toBe("ready");
    expect(appStore.getState().profiles).toHaveLength(0);
    expect(mountContainer!.querySelector(".nrc-onboarding-banner")?.textContent).toContain(
      "Waiting for PMC Profile"
    );

    // 2. Player creates their first PMC in SPT Launcher + EFT while Raid Board is open
    serverProfiles = [
      {
        profileId: "6b18secretprofileid",
        nickname: "SecretBetaTester",
        side: "Bear",
        level: 4,
        experience: 6500,
      },
    ];

    await act(async () => {
      await vi.advanceTimersByTimeAsync(3500);
    });

    expect(appStore.getState().selectedProfileId).toBe("6b18secretprofileid");
    expect(appStore.getState().profiles).toHaveLength(1);
    expect(appStore.getState().profiles[0].nickname).toBe("SecretBetaTester");
    expect(appStore.getState().pinnedTaskIds.has("q-debut")).toBe(true);
    expect(appStore.getState().taskNotes["q-debut"]).toBe("First wipe note");
    expect(mountContainer!.querySelector(".nrc-onboarding-banner")).toBeNull();

    // 3. Copy Diagnostics produces complete technical state while strictly redacting nickname & profileId
    const writeTextMock = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, "clipboard", {
      value: { writeText: writeTextMock },
      configurable: true,
    });

    const report = buildRedactedDiagnosticsReport(appStore.getState());
    expect(report).toContain("Nyx Raid Companion: 1.0.0-bc.1");
    expect(report).toContain("BEAR Lv.4");
    expect(report).toContain("Hideout FIR: mixed");
    expect(report).not.toContain("SecretBetaTester");
    expect(report).not.toContain("6b18secretprofileid");

    await act(async () => {
      render(<SettingsView state={appStore.getState()} />, mountContainer!);
    });
    const copyBtn = Array.from(mountContainer!.querySelectorAll("button")).find((b) =>
      (b.textContent ?? "").includes("Copy Diagnostics")
    );
    expect(copyBtn).toBeDefined();
    await act(async () => {
      copyBtn!.click();
      await Promise.resolve();
    });
    expect(writeTextMock).toHaveBeenCalledWith(report);
    expect(mountContainer!.textContent).toContain("Diagnostics copied to clipboard.");
  });
});
