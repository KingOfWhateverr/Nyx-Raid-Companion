// @vitest-environment happy-dom

import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { App } from "../App";
import { PostRaidRecapPopover } from "../components/PostRaidRecapPopover";
import { computeTarkovTimes, isHourInWindow } from "../components/TarkovClockPill";
import { TopBar } from "../components/TopBar";
import type { PostRaidRecapEvent } from "../domain/liveLoadout";
import { buildLiveStatusMaps } from "../domain/taskIndex";
import { appStore, useAppStore } from "../state/store";
import type { TaskStatusTraderInfoDto } from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import { ByTraderView } from "../views/ByTraderView";
import {
  makeObjective,
  makeRepeatableTask,
  makeStoryFixture,
  makeStoryStep,
  makeTask,
  makeTestIndex,
  makeTrader,
  makeTraderStatus,
  TEST_ITEM_TPLS,
  TEST_TRADER_IDS,
} from "./helpers/fixtures";
import { installMockRaidBoardApi } from "./helpers/mockApi";
import {
  cleanupMountedComponents,
  findButtonByText,
  mountComponent,
  mustQuery,
  renderWithStore,
  waitForStoreCondition,
} from "./helpers/render";

describe("ByTraderView, TopBar, PostRaidRecapPopover & TarkovClockPill", () => {
  beforeEach(() => {
    window.localStorage.clear();
    window.sessionStorage.clear();
    window.history.replaceState(null, "", "/raidboard");
    appStore.resetForTest();
  });

  afterEach(() => {
    cleanupMountedComponents();
    appStore.destroy();
    vi.restoreAllMocks();
    vi.useRealTimers();
  });

  it("renders Locked Trader Briefing in detail pane with Story unlock link and Show all locked tasks toggle", () => {
    const qDebut = makeTask({
      taskId: "q-debut",
      title: "Debut",
      traderId: TEST_TRADER_IDS.PRAPOR,
    });
    const { built: taskIndex, meta } = makeTestIndex([qDebut]);
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-debut", status: TaskStatus.Locked, completedConditionIds: [], objectives: [] },
    ]);
    const traderStatusById = new Map<string, TaskStatusTraderInfoDto>([
      [TEST_TRADER_IDS.PRAPOR, makeTraderStatus(TEST_TRADER_IDS.PRAPOR, { unlocked: false })],
    ]);
    const { storyIndex, storyStatus } = makeStoryFixture({
      storyIndex: {
        chapters: [
          {
            chapterId: "tour",
            order: 1,
            name: "Tour",
            description: "Tour",
            noteCount: 0,
            failPointCount: 0,
            majorEvidenceIds: [],
            steps: [
              makeStoryStep({
                stepId: "step-tour-gz",
                chapterId: "tour",
                title: "Escape Ground Zero",
              }),
            ],
          },
        ],
        traderUnlocks: [
          {
            traderId: TEST_TRADER_IDS.PRAPOR,
            traderName: "Prapor",
            chapterId: "tour",
            chapterName: "Tour",
            stepId: "step-tour-gz",
            stepTitle: "Escape Ground Zero",
          },
        ],
      },
    });
    const openStorySpy = vi.spyOn(appStore, "openStoryChapter");

    const { container } = renderWithStore(
      <ByTraderView
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        traderStatusById={traderStatusById}
        selectedTraderId={TEST_TRADER_IDS.PRAPOR}
      />,
      {
        meta,
        taskIndex,
        statusMaps,
        traderStatusById,
        storyIndex,
        storyStatus,
        activeProfile: {
          profileId: "p1",
          nickname: "Rookie",
          side: "Usec",
          level: 1,
          experience: 0,
        },
      },
      { reset: true }
    );

    expect(container.querySelector(".nrc-trader-locked-banner")).toBeNull();
    const detailPane = mustQuery(container, ".nrc-detail-pane");
    expect(detailPane.textContent).not.toContain("Select a task");
    const briefing = mustQuery(detailPane, '[data-testid="locked-trader-briefing"]');
    expect(briefing.textContent).toContain("Prapor is currently locked");
    expect(briefing.textContent).toContain("Unlocked via Story (Tour: Escape Ground Zero)");

    act(() => findButtonByText(briefing, "View in Story").click());
    expect(openStorySpy).toHaveBeenCalledWith("tour", "chapters");

    act(() => findButtonByText(briefing, "Show all 1 locked tasks").click());
    expect(container.querySelector('[data-testid="locked-trader-briefing"]')).toBeNull();
    expect(detailPane.textContent).toContain("Debut");
  });

  it("renders level-locked trader tasks card (Ragman Lv 15+) and reveals tasks on Show all locked tasks", () => {
    const qRag1 = makeTask({
      taskId: "q-rag-1",
      title: "Only Business",
      traderId: TEST_TRADER_IDS.RAGMAN,
      minLevel: 15,
    });
    const qRag2 = makeTask({
      taskId: "q-rag-2",
      title: "Make ULTRA Great Again",
      traderId: TEST_TRADER_IDS.RAGMAN,
      minLevel: 15,
      prerequisiteTaskIds: ["q-rag-1"],
    });
    const { built: taskIndex, meta } = makeTestIndex([qRag1, qRag2], {
      meta: {
        traders: [makeTrader({ traderId: TEST_TRADER_IDS.RAGMAN, name: "Ragman", order: 0 })],
      },
    });
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-rag-1", status: TaskStatus.Locked, completedConditionIds: [], objectives: [] },
      { taskId: "q-rag-2", status: TaskStatus.Locked, completedConditionIds: [], objectives: [] },
    ]);
    const traderStatusById = new Map([
      [TEST_TRADER_IDS.RAGMAN, makeTraderStatus(TEST_TRADER_IDS.RAGMAN)],
    ]);

    const { container } = renderWithStore(
      <ByTraderView
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        traderStatusById={traderStatusById}
        selectedTraderId={TEST_TRADER_IDS.RAGMAN}
      />,
      {
        meta,
        taskIndex,
        statusMaps,
        traderStatusById,
        activeProfile: { profileId: "p1", nickname: "Nyx", side: "Usec", level: 5 },
      },
      { reset: true }
    );

    expect(mustQuery(container, ".nrc-tasks-locked-pill").textContent).toContain("Tasks Lv 15+");
    const lockedCard = mustQuery(container, ".nrc-trader-tasks-locked-card");
    expect(lockedCard.textContent).toContain("Ragman tasks are currently locked");
    expect(lockedCard.textContent).toContain("Only Business");

    act(() => findButtonByText(lockedCard, "Show all 2 locked tasks").click());
    expect(container.querySelector(".nrc-trader-tasks-locked-card")).toBeNull();
    expect(container.textContent).toContain("Make ULTRA Great Again");
  });

  it("filters ByTraderView by chainName and Has Note, and renders Operational Tasks readiness pills", () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date("2026-06-01T12:00:00Z"));
    try {
      const nowUnix = Math.floor(Date.now() / 1000);
      const qPunisher = makeTask({
        taskId: "q-punisher",
        title: "Shoreline Sweep",
        chainId: "chain-punisher",
        chainName: "The Punisher",
        objectives: [
          makeObjective({
            objectiveId: "o-c",
            conditionId: "c-c",
            taskId: "q-punisher",
            map: { id: "bigmap", name: "Customs", source: "LocationId" },
          }),
        ],
      });
      const qPlain = makeTask({ taskId: "q-plain", title: "Debut" });
      const { built: taskIndex, meta } = makeTestIndex([qPunisher, qPlain]);
      const statusMaps = buildLiveStatusMaps([
        {
          taskId: "q-punisher",
          status: TaskStatus.Started,
          completedConditionIds: [],
          objectives: [],
        },
        {
          taskId: "q-plain",
          status: TaskStatus.Started,
          completedConditionIds: [],
          objectives: [],
        },
      ]);
      const traderStatusById = new Map([
        [TEST_TRADER_IDS.PRAPOR, makeTraderStatus(TEST_TRADER_IDS.PRAPOR)],
      ]);

      const rqInstant = makeRepeatableTask({
        taskId: "rq-instant",
        title: "Immediate Customs Supply",
        endTimeUnix: nowUnix + 3600,
        objectives: [
          {
            objectiveId: "o-r1",
            conditionId: "c-r1",
            conditionType: "HandoverItem",
            text: "Hand over 1 Gas analyzer",
            map: { id: "bigmap", name: "Customs", source: "LocationId" },
            requiredCount: 1,
            currentCount: 0,
            state: ObjectiveProgressState.InProgress,
            requiredItems: [
              {
                targetItemTpls: [TEST_ITEM_TPLS.GASAN],
                targetItemLabels: ["Gas analyzer"],
                quantity: 1,
                foundInRaid: true,
                targetMatch: "AnyOf",
              },
            ],
          },
        ],
      });
      const rqLater = makeRepeatableTask({
        taskId: "rq-later",
        category: "Weekly",
        title: "Customs Scav Sweep",
        endTimeUnix: nowUnix + 86_400,
        objectives: [
          {
            objectiveId: "o-r2",
            conditionId: "c-r2",
            conditionType: "Elimination",
            text: "Eliminate 10 Scavs",
            map: { id: "bigmap", name: "Customs", source: "LocationId" },
            requiredCount: 10,
            currentCount: 0,
            state: ObjectiveProgressState.InProgress,
          },
        ],
      });

      const { container } = renderWithStore(
        <ByTraderView
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          traderStatusById={traderStatusById}
          selectedTraderId={TEST_TRADER_IDS.PRAPOR}
        />,
        {
          meta,
          taskIndex,
          statusMaps,
          traderStatusById,
          inventoryStacks: [{ templateId: TEST_ITEM_TPLS.GASAN, count: 1, foundInRaid: true }],
          repeatableTasks: [rqLater, rqInstant],
          taskNotes: { "q-punisher": "Check Dorm 205 jacket" },
        },
        { reset: true }
      );

      // Search matches chainName ("punisher") even though title is "Shoreline Sweep"
      const searchInput = mustQuery<HTMLInputElement>(
        container,
        '.nrc-filter-bar input[type="search"]'
      );
      act(() => {
        searchInput.value = "punisher";
        searchInput.dispatchEvent(new Event("input", { bubbles: true }));
      });
      expect(
        Array.from(container.querySelectorAll(".nrc-task-row-title"), (el) => el.textContent)
      ).toEqual(["Shoreline Sweep"]);

      // Clear search and test Has Note filter
      act(() => {
        searchInput.value = "";
        searchInput.dispatchEvent(new Event("input", { bubbles: true }));
      });
      const hasNoteLabel = Array.from(container.querySelectorAll("label.nrc-toggle-chip")).find(
        (lbl) => lbl.textContent?.includes("Has Note")
      );
      const hasNoteChk = hasNoteLabel?.querySelector<HTMLInputElement>("input");
      expect(hasNoteChk).toBeDefined();
      act(() => hasNoteChk?.click());
      expect(container.querySelectorAll(".nrc-task-row")).toHaveLength(1);
      expect(container.querySelector(".nrc-task-row")?.textContent).toContain("Shoreline Sweep");
      expect(container.querySelector(".nrc-tag-note")?.textContent?.trim()).toBe("Note");

      // Disable Has Note so Operational Tasks section renders unfiltered
      act(() => hasNoteChk?.click());

      // Operational Tasks readiness pills sorted Instant Turn-In first
      const repCards = Array.from(container.querySelectorAll(".nrc-repeatable-card"));
      expect(repCards).toHaveLength(2);
      expect(repCards[0].classList.contains("is-instant")).toBe(true);
      expect(repCards[0].textContent).toContain("Instant Turn-In");
      expect(mustQuery(repCards[0], ".nrc-ops-synergy-btn").textContent?.trim()).toBe(
        "Map Synergy (+1) · Customs"
      );
      expect(mustQuery(repCards[0], ".nrc-ops-expiring-pill").textContent).toContain(
        "Expiring Soon · "
      );
      expect(repCards[1].querySelector(".nrc-ops-expiring-pill")).toBeNull();
    } finally {
      vi.useRealTimers();
    }
  });

  it("renders TopBar nav tabs, faction crest & cash strip, safe PostRaidRecapPopover event kinds, Tarkov 7x clock math, and 0->1 profile onboarding banner dismissal", async () => {
    // 1. Tarkov clock 7x speed & midnight wrap
    expect(computeTarkovTimes(Date.parse("2026-01-01T03:00:00Z"))).toEqual({
      left: { hours: 0, minutes: 0 },
      right: { hours: 12, minutes: 0 },
    });
    expect(computeTarkovTimes(Date.parse("2026-01-01T05:01:00Z"))).toEqual({
      left: { hours: 14, minutes: 7 },
      right: { hours: 2, minutes: 7 },
    });
    expect([21.99, 22, 23.5, 0, 4.99, 5, 12].map((h) => isHourInWindow(h, 22, 5))).toEqual([
      false,
      true,
      true,
      true,
      true,
      false,
      false,
    ]);
    expect(isHourInWindow(13, 12, 16)).toBe(true);
    expect(isHourInWindow(16, 12, 16)).toBe(false);

    // 2. TopBar nav tabs + faction crest + cash strip
    const { built: taskIndex, meta } = makeTestIndex([
      makeTask({ taskId: "q-customs", title: "Customs Sweep" }),
      makeTask({ taskId: "q-rival", title: "Supply Plans" }),
    ]);
    appStore.resetForTest({
      meta,
      taskIndex,
      activeProfile: { profileId: "pmc-1", nickname: "Nyx", side: "Usec", level: 10 },
      cashBalances: { rub: 1_500_000, usd: 4200, eur: 850 },
    });
    function TopBarWrap() {
      const s = useAppStore();
      return <TopBar state={s} onOpenSearch={() => {}} />;
    }
    const topBar = mountComponent(<TopBarWrap />);
    // Without storyline chapters (e.g. SPT 4.1), Story nav tab is hidden cleanly.
    expect(
      Array.from(topBar.container.querySelectorAll(".nrc-nav-tab"), (el) => el.textContent?.trim())
    ).toEqual(["Raid Prep", "Tasks", "Task Tree", "Stash & Hideout", "Profile"]);
    // With storyline chapters (SPT 5.0), Story nav tab appears in position 2.
    appStore.resetForTest({
      meta,
      taskIndex,
      activeProfile: { profileId: "pmc-1", nickname: "Nyx", side: "Usec", level: 10 },
      cashBalances: { rub: 1_500_000, usd: 4200, eur: 850 },
      storyIndex: {
        apiVersion: "1.1.0",
        storyIndexVersion: "story-1",
        locale: "en",
        generatedAtUtc: "2026-04-01T00:00:00Z",
        chapters: [
          {
            chapterId: "ch-1",
            order: 1,
            name: "Tour",
            description: null,
            noteCount: 0,
            failPointCount: 0,
            majorEvidenceIds: [],
            imageUrl: null,
            steps: [],
          },
        ],
        endings: [],
        decisionForks: [],
        sideTaskImpacts: [],
        traderUnlocks: [],
        locationUnlocks: [],
        evidenceCatalog: {
          majorGroupId: "major",
          majorRequiredCount: 8,
          minorGroupId: "minor",
          majorItems: [],
          minorItems: [],
        },
        tapes: [],
        advisories: [],
      },
    });
    topBar.rerender(<TopBarWrap />);
    expect(
      Array.from(topBar.container.querySelectorAll(".nrc-nav-tab"), (el) => el.textContent?.trim())
    ).toEqual(["Raid Prep", "Story", "Tasks", "Task Tree", "Stash & Hideout", "Profile"]);
    expect(
      topBar.container.querySelector(".nrc-settings-trigger")?.getAttribute("aria-label")
    ).toBe("Settings");
    expect(
      topBar.container
        .querySelector<HTMLImageElement>(".nrc-profile-faction-crest")
        ?.getAttribute("src")
    ).toBe("/raidboard/assets/factions/usec");
    expect(topBar.container.querySelector(".nrc-profile-cash-strip")?.textContent).toContain(
      "1,500,000"
    );
    topBar.unmount();

    // 3. PostRaidRecapPopover renders standard, legacy quest_*, and unknown event kinds safely
    const onOpenTask = vi.fn();
    const events = [
      {
        id: "e1",
        timestampUtc: "2026-04-01T12:00:00Z",
        kind: "task_completed",
        title: "Customs Sweep",
        taskId: "q-customs",
      },
      {
        id: "e2",
        timestampUtc: "2026-04-01T12:01:00Z",
        kind: "quest_ready",
        title: "Supply Plans",
        questId: "q-rival",
      },
      {
        id: "e3",
        timestampUtc: "2026-04-01T12:02:00Z",
        kind: "future_unknown_kind",
        title: "Future Event",
        detail: "Safe fallback",
      },
    ] as unknown as PostRaidRecapEvent[];
    const recap = mountComponent(
      <PostRaidRecapPopover
        events={events}
        taskIndex={taskIndex}
        onClose={() => {}}
        onOpenTask={onOpenTask}
        onClear={() => {}}
      />
    );
    const rows = Array.from(recap.container.querySelectorAll(".nrc-recap-row"));
    expect(rows.map((r) => mustQuery(r, ".nrc-recap-delta-tag").textContent?.trim())).toEqual([
      "Completed",
      "Ready to Turn In",
      "Future Event",
    ]);
    expect(rows[2].textContent).toContain("Safe fallback");
    const links = Array.from(
      recap.container.querySelectorAll<HTMLButtonElement>(".nrc-recap-task-link")
    );
    act(() => {
      links[0].click();
      links[1].click();
    });
    expect(onOpenTask).toHaveBeenNthCalledWith(1, "q-customs");
    expect(onOpenTask).toHaveBeenNthCalledWith(2, "q-rival");
    recap.unmount();

    // 4. App 0 -> 1 fresh-install PMC auto-discovery dismisses onboarding banner
    vi.useFakeTimers();
    appStore.resetForTest();
    let serverProfiles: Array<{
      profileId: string;
      nickname: string;
      side: string;
      level: number;
      experience: number;
    }> = [];
    const api = installMockRaidBoardApi({
      routes: {
        "GET profiles": () => ({
          selectedProfileId: serverProfiles[0]?.profileId ?? "",
          profiles: serverProfiles,
        }),
        "GET versions": () => ({
          ...api.state.versions,
          profileId: serverProfiles[0]?.profileId ?? "",
          statusVersion: `st-${serverProfiles[0]?.profileId || "empty"}`,
        }),
        "GET status": () => ({
          ...api.state.status,
          profile: serverProfiles[0] ?? { profileId: "", nickname: "", side: "", level: 0 },
        }),
        "GET settings/pins": () => ({
          ok: true,
          initialized: true,
          profileId: serverProfiles[0]?.profileId ?? "",
          pinnedTaskIds: serverProfiles.length ? ["q-debut"] : [],
          pinnedHideoutTargets: [],
          pinnedCraftIds: [],
          pinnedItemTpls: [],
        }),
        "GET settings/notes": () => ({
          ok: true,
          initialized: true,
          profileId: serverProfiles[0]?.profileId ?? "",
          notes: serverProfiles.length ? { "q-debut": "First wipe note" } : {},
        }),
      },
    });

    const ready = waitForStoreCondition((s) => s.bootStage === "ready");
    const appMount = mountComponent(<App />);
    await act(async () => {
      await ready;
    });

    expect(appStore.getState().profiles).toHaveLength(0);
    expect(appMount.container.querySelector(".nrc-onboarding-banner")?.textContent).toContain(
      "Waiting for PMC Profile"
    );

    serverProfiles = [
      { profileId: "pmc-first-1", nickname: "FirstPMC", side: "Bear", level: 4, experience: 6500 },
    ];
    await act(async () => {
      await vi.advanceTimersByTimeAsync(3500);
    });

    expect(appStore.getState().selectedProfileId).toBe("pmc-first-1");
    expect(appStore.getState().pinnedTaskIds.has("q-debut")).toBe(true);
    expect(appStore.getState().taskNotes["q-debut"]).toBe("First wipe note");
    expect(appMount.container.querySelector(".nrc-onboarding-banner")).toBeNull();
  });

  it("auto-clears conflicting filters for same-trader and cross-trader prerequisites inside ByTraderView", () => {
    const qPraporPre = makeTask({
      taskId: "q-prapor-pre",
      title: "Debut",
      traderId: TEST_TRADER_IDS.PRAPOR,
    });
    const qTherapistPre = makeTask({
      taskId: "q-therapist-pre",
      title: "Shortage",
      traderId: TEST_TRADER_IDS.THERAPIST,
    });
    const qMain = makeTask({
      taskId: "q-prapor-main",
      title: "Checking",
      traderId: TEST_TRADER_IDS.PRAPOR,
      prerequisiteTaskIds: ["q-prapor-pre", "q-therapist-pre"],
      unlockedBy: [
        {
          sourceTaskId: "q-prapor-pre",
          targetTaskId: "q-prapor-main",
          targetTraderId: TEST_TRADER_IDS.PRAPOR,
          targetStatuses: [TaskStatus.Success],
          trigger: "OnComplete",
        },
        {
          sourceTaskId: "q-therapist-pre",
          targetTaskId: "q-prapor-main",
          targetTraderId: TEST_TRADER_IDS.PRAPOR,
          targetStatuses: [TaskStatus.Success],
          trigger: "OnComplete",
        },
      ],
    });

    const { built: taskIndex, meta } = makeTestIndex([qPraporPre, qTherapistPre, qMain]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-prapor-pre",
        status: TaskStatus.Success,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-therapist-pre",
        status: TaskStatus.Success,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-prapor-main",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const traderStatusById = new Map([
      [TEST_TRADER_IDS.PRAPOR, makeTraderStatus(TEST_TRADER_IDS.PRAPOR)],
      [TEST_TRADER_IDS.THERAPIST, makeTraderStatus(TEST_TRADER_IDS.THERAPIST)],
    ]);

    const openDrawerSpy = vi.spyOn(appStore, "openTaskDrawer");

    function ReactiveByTrader() {
      const route = useAppStore().route;
      return (
        <ByTraderView
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          traderStatusById={traderStatusById}
          selectedTraderId={route.trader ?? TEST_TRADER_IDS.PRAPOR}
        />
      );
    }

    const { container } = renderWithStore(
      <ReactiveByTrader />,
      {
        meta,
        taskIndex,
        statusMaps,
        traderStatusById,
        taskNotes: { "q-prapor-main": "Bring machinery key" },
      },
      { reset: true }
    );

    // Apply conflicting filters: search="Checking" + Has Note + default hideCompleted=true
    const searchInput = mustQuery<HTMLInputElement>(
      container,
      '.nrc-filter-bar input[type="search"]'
    );
    act(() => {
      searchInput.value = "Checking";
      searchInput.dispatchEvent(new Event("input", { bubbles: true }));
    });
    const hasNoteLabel = Array.from(container.querySelectorAll("label.nrc-toggle-chip")).find(
      (lbl) => lbl.textContent?.includes("Has Note")
    )!;
    act(() => hasNoteLabel.querySelector<HTMLInputElement>("input")?.click());

    // Initially only "Checking" is visible (completed "Debut" is hidden by hideCompleted + search + hasNote)
    expect(container.querySelectorAll(".nrc-task-row")).toHaveLength(1);
    const detailPane = mustQuery(container, ".nrc-detail-pane");
    expect(detailPane.querySelector(".nrc-detail-title")?.textContent).toContain("Checking");

    // 1. Clicking same-trader prerequisite ("Debut", Prapor) auto-clears conflicting filters & selects it in detail pane
    const sameTraderBtn = findButtonByText(detailPane, /Debut/);
    act(() => sameTraderBtn.click());
    expect(openDrawerSpy).not.toHaveBeenCalled();
    expect(searchInput.value).toBe("");
    expect(detailPane.querySelector(".nrc-detail-title")?.textContent).toContain("Debut");
    expect(container.querySelectorAll(".nrc-task-row")).toHaveLength(2);

    // Re-select Checking and re-apply hideCompleted to test cross-trader jump into ByTraderView
    act(() => {
      const checkingRow = Array.from(container.querySelectorAll<HTMLElement>(".nrc-task-row")).find(
        (row) => row.textContent?.includes("Checking")
      )!;
      checkingRow.click();
    });
    const hideCompletedLabel = Array.from(container.querySelectorAll("label.nrc-toggle-chip")).find(
      (lbl) => lbl.textContent?.includes("Hide Completed")
    )!;
    act(() => hideCompletedLabel.querySelector<HTMLInputElement>("input")?.click());

    // 2. Clicking cross-trader prerequisite ("Shortage", Therapist) switches trader & selects it right in detail pane
    const crossTraderBtn = findButtonByText(detailPane, /Shortage/);
    act(() => crossTraderBtn.click());
    expect(openDrawerSpy).not.toHaveBeenCalled();
    expect(appStore.getState().route.trader).toBe(TEST_TRADER_IDS.THERAPIST);
    expect(detailPane.querySelector(".nrc-detail-title")?.textContent).toContain("Shortage");
  });

  it("auto-clears conflicting filters when deep-linking to an operational task via selectedOperationalTaskId", () => {
    const nowUnix = Math.floor(Date.now() / 1000);
    const qNormal = makeTask({
      taskId: "q-prapor-1",
      title: "Debut",
      traderId: TEST_TRADER_IDS.PRAPOR,
    });
    const { built: taskIndex, meta } = makeTestIndex([qNormal]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-prapor-1",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const traderStatusById = new Map([
      [TEST_TRADER_IDS.PRAPOR, makeTraderStatus(TEST_TRADER_IDS.PRAPOR)],
    ]);
    const rqDone = makeRepeatableTask({
      taskId: "op-completed-1",
      title: "Completed Scav Patrol",
      traderId: TEST_TRADER_IDS.PRAPOR,
      status: TaskStatus.Success,
      endTimeUnix: nowUnix + 7200,
    });

    if (!HTMLElement.prototype.scrollIntoView) {
      HTMLElement.prototype.scrollIntoView = () => {};
    }

    const { container } = renderWithStore(
      <ByTraderView
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        traderStatusById={traderStatusById}
        selectedTraderId={TEST_TRADER_IDS.PRAPOR}
      />,
      {
        meta,
        taskIndex,
        statusMaps,
        traderStatusById,
        repeatableTasks: [rqDone],
      },
      { reset: true }
    );

    // Enable Kappa + search filters (and default hideCompleted hides Success repeatables)
    const searchInput = mustQuery<HTMLInputElement>(
      container,
      '.nrc-filter-bar input[type="search"]'
    );
    act(() => {
      searchInput.value = "Debut";
      searchInput.dispatchEvent(new Event("input", { bubbles: true }));
    });
    const kappaLabel = Array.from(container.querySelectorAll("label.nrc-toggle-chip")).find((lbl) =>
      lbl.textContent?.includes("Kappa")
    )!;
    act(() => kappaLabel.querySelector<HTMLInputElement>("input")?.click());
    expect(container.querySelectorAll(".nrc-repeatable-card")).toHaveLength(0);

    // Deep-link to the hidden completed operational task -> ByTraderView clears conflicting filters & reveals it
    act(() => {
      appStore.openOperationalTask(TEST_TRADER_IDS.PRAPOR, "op-completed-1");
    });

    expect(searchInput.value).toBe("");
    const repCards = Array.from(container.querySelectorAll(".nrc-repeatable-card"));
    expect(repCards).toHaveLength(1);
    expect(repCards[0].textContent).toContain("Completed Scav Patrol");
    expect(appStore.getState().selectedOperationalTaskId).toBeNull();
  });

  it("trims [PVE ZONE] suffixes while keeping raw titles searchable, defaults to first unlocked trader, sorts naturally, and shows empty filter reset on locked traders", () => {
    const qPraporLocked = makeTask({
      taskId: "q-prapor-locked",
      title: "Debut",
      traderId: TEST_TRADER_IDS.PRAPOR,
    });
    const qPart10 = makeTask({
      taskId: "q-part-10",
      title: "Easy Money - Part 10 [PVE ZONE]",
      traderId: TEST_TRADER_IDS.THERAPIST,
    });
    const qPart2 = makeTask({
      taskId: "q-part-2",
      title: "Easy Money - Part 2 [PVE ZONE]",
      traderId: TEST_TRADER_IDS.THERAPIST,
    });
    const { built: taskIndex, meta } = makeTestIndex([qPraporLocked, qPart10, qPart2], {
      meta: {
        traders: [
          makeTrader({ traderId: TEST_TRADER_IDS.PRAPOR, name: "Prapor", order: 0 }),
          makeTrader({ traderId: TEST_TRADER_IDS.THERAPIST, name: "Therapist", order: 1 }),
        ],
      },
    });
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-prapor-locked",
        status: TaskStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-part-10",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      { taskId: "q-part-2", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
    ]);
    const traderStatusById = new Map([
      [TEST_TRADER_IDS.PRAPOR, makeTraderStatus(TEST_TRADER_IDS.PRAPOR, { unlocked: false })],
      [TEST_TRADER_IDS.THERAPIST, makeTraderStatus(TEST_TRADER_IDS.THERAPIST, { unlocked: true })],
    ]);

    const mounted = renderWithStore(
      <ByTraderView
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        traderStatusById={traderStatusById}
        selectedTraderId={null}
      />,
      { meta, taskIndex, statusMaps, traderStatusById },
      { reset: true }
    );

    // Defaults to Therapist (first unlocked trader with active work), strips [PVE ZONE], and sorts Part 2 before Part 10
    expect(
      Array.from(mounted.container.querySelectorAll(".nrc-task-row-title"), (el) =>
        el.textContent?.trim()
      )
    ).toEqual(["Easy Money - Part 2", "Easy Money - Part 10"]);

    // Searching "PVE ZONE" still matches raw BSG title
    const searchInput = mustQuery<HTMLInputElement>(
      mounted.container,
      '.nrc-filter-bar input[type="search"]'
    );
    act(() => {
      searchInput.value = "pve zone";
      searchInput.dispatchEvent(new Event("input", { bubbles: true }));
    });
    expect(mounted.container.querySelectorAll(".nrc-task-row")).toHaveLength(2);

    // Switching explicitly to locked Prapor with an unmatched search shows "No tasks match filters" + Reset Filters
    mounted.rerender(
      <ByTraderView
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        traderStatusById={traderStatusById}
        selectedTraderId={TEST_TRADER_IDS.PRAPOR}
      />
    );
    act(() => {
      searchInput.value = "nonexistent-search-xyz";
      searchInput.dispatchEvent(new Event("input", { bubbles: true }));
    });
    expect(mounted.container.textContent).toContain("No tasks match filters");
    expect(findButtonByText(mounted.container, "Reset Filters")).toBeDefined();

    // Trader rail shows current trader Rep beside LLN for unlocked traders
    const traderStatusWithRep = new Map([
      [
        TEST_TRADER_IDS.THERAPIST,
        makeTraderStatus(TEST_TRADER_IDS.THERAPIST, {
          unlocked: true,
          loyaltyLevel: 3,
          standing: 0.65,
        }),
      ],
    ]);
    mounted.rerender(
      <ByTraderView
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        traderStatusById={traderStatusWithRep}
        selectedTraderId={TEST_TRADER_IDS.THERAPIST}
      />
    );
    const therapistItem = Array.from(
      mounted.container.querySelectorAll(".nrc-trader-rail button")
    ).find((el) => el.textContent?.includes("Therapist"));
    expect(therapistItem?.textContent).toContain("LL3");
    expect(therapistItem?.textContent).toContain("Rep 0.65");
  });
});
