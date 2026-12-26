// @vitest-environment happy-dom

import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { TopBar } from "../components/TopBar";
import { buildLiveStatusMaps } from "../domain/taskIndex";
import { createTranslator } from "../i18n";
import { appStore, useAppStore } from "../state/store";
import type {
  StoryAdvisoryCategory,
  StoryIndexResponseDto,
  StoryStatusResponseDto,
} from "../types/api";
import { TaskStatus } from "../types/api";
import { OverviewTab } from "../views/dashboard/OverviewTab";
import { StorylineSummaryCard } from "../views/dashboard/StorylineSummaryCard";
import { StoryView } from "../views/StoryView";
import { StoryChaptersTab } from "../views/story/StoryChaptersTab";
import { StoryEndingsTab } from "../views/story/StoryEndingsTab";
import { StoryEvidenceTab } from "../views/story/StoryEvidenceTab";
import { StoryHeaderBar } from "../views/story/StoryHeaderBar";
import { StoryTapesTab } from "../views/story/StoryTapesTab";
import { StoryWatchlistTab } from "../views/story/StoryWatchlistTab";
import {
  makeRichStoryFixture,
  makeStoryFixture,
  makeStoryStep,
  makeTestIndex,
  TEST_TRADER_IDS,
} from "./helpers/fixtures";
import {
  cleanupMountedComponents,
  findButtonByText,
  mountComponent,
  renderWithStore,
} from "./helpers/render";

describe("StoryView & Storyline tabs", () => {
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
  });

  it("renders TopBar hazard dot and navigates across all 5 StoryView tabs with spoiler shield", () => {
    const { built: taskIndex, meta } = makeTestIndex([]);
    const { storyIndex, storyStatus } = makeRichStoryFixture();

    appStore.resetForTest({
      meta,
      taskIndex,
      storyIndex,
      storyStatus,
      storySpoilerMode: "progressive",
    });

    function TopBarWrap() {
      const st = useAppStore();
      return <TopBar state={st} onOpenSearch={() => {}} />;
    }
    const topBar = mountComponent(<TopBarWrap />);
    expect(topBar.container.querySelector(".nrc-nav-hazard-dot")).toBeNull();
    topBar.unmount();

    function StoryHarness() {
      const st = useAppStore();
      return (
        <StoryView
          storyTab={st.route.storyTab}
          selectedChapterId={st.route.chapter}
          taskIndex={taskIndex}
        />
      );
    }

    act(() => appStore.setStoryTab("endings"));
    const { container } = mountComponent(<StoryHarness />);

    // Endings tab
    expect(container.querySelectorAll(".nrc-story-ending-card")).toHaveLength(4);
    expect(container.textContent).toContain("300,000,000");
    expect(container.textContent).toContain("0 spare");
    expect(container.querySelectorAll(".nrc-story-consequences.is-spoiler-blurred")).toHaveLength(
      4
    );
    expect(container.querySelector(".nrc-story-flowchart-svg")).not.toBeNull();

    act(() => appStore.setStorySpoilerMode("full"));
    expect(container.querySelectorAll(".nrc-story-consequences.is-spoiler-blurred")).toHaveLength(
      0
    );

    // Chapters tab: 10 chapters, pinned fail-point banner visible in Progressive mode, hidden step gated by mode
    act(() => {
      appStore.setStorySpoilerMode("progressive");
      appStore.openStoryChapter("batya", "chapters");
    });
    expect(container.querySelectorAll(".nrc-story-chapter-item")).toHaveLength(10);
    expect(container.textContent).toContain("Recover Batya ARRS Tape");
    expect(container.textContent).toContain("ARRS Tape Playback Order");
    expect(container.textContent).toContain("permanently destroys 1 Major Evidence");
    expect(container.textContent).toContain("Looted — Listen/Read in Stash");
    expect(container.textContent).toContain("Check the sunken camp north of Sawmill.");
    expect(container.textContent).not.toContain("Hidden Batya Epilogue Step");

    act(() => appStore.setStorySpoilerMode("full"));
    expect(container.textContent).toContain("Hidden Batya Epilogue Step");

    // Intel & Lore tab: 9 Major rows + Optional Lore (18 Audio Tapes & 36 Minor Clues), Lost filter, Intel Center Lv.3 warning
    act(() => appStore.setStoryTab("evidence"));
    expect(container.querySelectorAll(".nrc-story-major-row")).toHaveLength(9);
    expect(container.textContent).toContain("Required for Savior");
    expect(container.textContent).toContain("Optional Lore");
    expect(container.textContent).toContain("Minor (36)");
    expect(container.textContent).toContain("1 permanently lost");
    expect(container.textContent).toContain("0 spare");
    expect(container.textContent).toContain("Intelligence Center Lv.3 Required (Currently Lv.2)");

    act(() => findButtonByText(container, /^Lost$/).click());
    expect(container.querySelectorAll(".nrc-story-major-row")).toHaveLength(1);

    // Legacy 'tapes' deep-link routes to Intel & Lore with Audio Tapes open: 18 tapes + spoiler-guarded transcript reveal
    act(() => {
      appStore.setStorySpoilerMode("progressive");
      appStore.setStoryTab("tapes");
    });
    expect(container.querySelectorAll(".nrc-story-tape-card")).toHaveLength(18);
    expect(container.textContent).toContain("ARRS Black Box Recording");
    expect(container.textContent).toContain("In Stash — Needs Playback");
    expect(container.textContent).not.toContain("01:08");

    const tapeCard = container.querySelector('[data-tape-id="tape-1"]');
    expect(tapeCard?.classList.contains("is-expanded")).toBe(false);
    const revealTapeBtn = tapeCard?.querySelector<HTMLButtonElement>(
      ".nrc-story-transcript-wrap button"
    );
    expect(revealTapeBtn).not.toBeNull();
    act(() => revealTapeBtn!.click());
    expect(tapeCard?.classList.contains("is-expanded")).toBe(true);
    expect(container.textContent).toContain("00:05");
    expect(container.textContent).toContain("01:08");
    expect(container.textContent).toContain("Coordinates point to Terminal access.");

    // Legacy 'watchlist' deep-link opens Chapters with the collapsible Active Warnings bar expanded
    act(() => appStore.setStoryTab("watchlist"));
    expect(container.querySelectorAll(".nrc-story-hazard-card")).toHaveLength(1);
    expect(container.textContent).toContain("Do NOT finish Choose Your Friends Wisely yet");

    // Empty watchlist state
    const emptyWatchlist = mountComponent(
      <StoryWatchlistTab
        storyStatus={{ ...storyStatus, activeHazards: [] }}
        taskIndex={taskIndex}
      />
    );
    expect(emptyWatchlist.container.querySelectorAll(".nrc-story-hazard-card")).toHaveLength(0);
    emptyWatchlist.unmount();

    // StoryTapesTab renders hazard note & empty-subtitle tape cleanly
    const noSubTapes = mountComponent(
      <StoryTapesTab
        storyIndex={{
          ...storyIndex,
          tapes: [
            storyIndex.tapes[0],
            {
              ...storyIndex.tapes[1],
              subtitles: [],
              hazardSeverity: "Warning",
              hazardNote: "Play in stash.",
            },
          ],
        }}
        storyStatus={storyStatus}
        spoilerMode="progressive"
      />
    );
    expect(noSubTapes.container.textContent).toContain("Play in stash.");
    noSubTapes.unmount();
  });

  it("hides rewards & consequences behind spoiler curtain in StoryEndingsTab and resets reveal state on profile or spoilerMode change", () => {
    const { storyIndex, storyStatus } = makeRichStoryFixture();

    const mounted = mountComponent(
      <StoryEndingsTab
        storyIndex={storyIndex}
        storyStatus={storyStatus}
        spoilerMode="progressive"
      />
    );
    const saviorCard = mounted.container.querySelector('[data-ending-id="savior"]')!;
    expect(saviorCard.querySelector(".nrc-story-spoiler-curtain")).not.toBeNull();
    expect(saviorCard.textContent).not.toContain("250,000 XP");
    expect(saviorCard.textContent).not.toContain("TerraGroup conspiracy leaked globally.");
    expect(saviorCard.textContent).toContain("Hidden in Spoiler-Free mode");

    act(() => {
      saviorCard.querySelector<HTMLButtonElement>(".nrc-story-spoiler-curtain button")!.click();
    });
    expect(saviorCard.querySelector(".nrc-story-spoiler-curtain")).toBeNull();
    expect(saviorCard.textContent).toContain("250,000 XP");
    expect(saviorCard.textContent).toContain("TerraGroup conspiracy leaked globally.");

    // Profile switch resets local revealed ending state back to blurred/curtained
    const profileBStatus: StoryStatusResponseDto = { ...storyStatus, profileId: "pmc-bravo" };
    mounted.rerender(
      <StoryEndingsTab
        storyIndex={storyIndex}
        storyStatus={profileBStatus}
        spoilerMode="progressive"
      />
    );
    expect(
      mounted.container.querySelector('[data-ending-id="savior"] .nrc-story-spoiler-curtain')
    ).not.toBeNull();

    // Reveal again, switch full -> progressive -> must remain reset
    act(() => {
      mounted.container
        .querySelector<HTMLButtonElement>(
          '[data-ending-id="savior"] .nrc-story-spoiler-curtain button'
        )!
        .click();
    });
    mounted.rerender(
      <StoryEndingsTab storyIndex={storyIndex} storyStatus={profileBStatus} spoilerMode="full" />
    );
    mounted.rerender(
      <StoryEndingsTab
        storyIndex={storyIndex}
        storyStatus={profileBStatus}
        spoilerMode="progressive"
      />
    );
    expect(
      mounted.container.querySelector('[data-ending-id="savior"] .nrc-story-spoiler-curtain')
    ).not.toBeNull();
  });

  it("resets StoryTapesTab revealed/expanded transcript state when profileId changes", () => {
    const { storyIndex, storyStatus } = makeRichStoryFixture();
    const mounted = mountComponent(
      <StoryTapesTab storyIndex={storyIndex} storyStatus={storyStatus} spoilerMode="progressive" />
    );
    expect(mounted.container.querySelector(".nrc-story-transcript-lines")).toBeNull();

    const revealBtn = mounted.container.querySelector<HTMLButtonElement>(
      '[data-tape-id="tape-1"] .nrc-story-transcript-wrap button'
    );
    act(() => revealBtn!.click());
    expect(mounted.container.querySelector(".nrc-story-transcript-lines")).not.toBeNull();

    mounted.rerender(
      <StoryTapesTab
        storyIndex={storyIndex}
        storyStatus={{ ...storyStatus, profileId: "pmc-bravo" }}
        spoilerMode="progressive"
      />
    );
    expect(mounted.container.querySelector(".nrc-story-transcript-lines")).toBeNull();
  });

  it("resolves StoryHeaderBar active route via systemName fallback and displays chapter/evidence/case metadata", () => {
    const { storyIndex, storyStatus } = makeStoryFixture({
      storyIndex: {
        endings: [
          {
            endingId: "savior",
            systemName: "Ending_Savior_Canonical",
            title: "Savior",
            subtitle: "Expose TerraGroup",
            finaleStepId: "step-tour-1",
            consequences: [],
            rewards: [],
          },
        ],
      },
      storyStatus: {
        stepStatuses: {},
        armoredCaseChoice: "KeptForSelf",
        majorEvidenceDelivered: 0,
        majorEvidenceRequired: 8,
        endingStates: [
          {
            endingId: "legacy-id-mismatch",
            systemName: "ending_savior_canonical",
            state: "ActiveRoute",
            reasons: [],
            estimatedRoubleCost: null,
            majorEvidenceMargin: 1,
          },
        ],
      },
    });

    const { container } = mountComponent(
      <StoryHeaderBar storyIndex={storyIndex} storyStatus={storyStatus} spoilerMode="progressive" />
    );
    const endingPill = container.querySelector(".nrc-story-ending-pill");
    expect(endingPill?.classList.contains("is-active-route")).toBe(true);
    expect(endingPill?.textContent).toContain("Active Route");
    expect(container.textContent).toContain("Tour");
    expect(container.textContent).toContain("Major Evidence: 0/8");
    expect(container.textContent).toContain("Armored Case: Kept");
  });

  it("renders 1-based chapter/step numbering, omits 0/0 & 0/1 progress and trader_player, and localizes fail triggers & watchlist categories", () => {
    const { built: taskIndex } = makeTestIndex([]);
    const allCategories: StoryAdvisoryCategory[] = [
      "SideTaskLockout",
      "TapeOrder",
      "NoScavKill",
      "NoDeathStreak",
      "PrematureLoot",
      "PointOfNoReturn",
      "TerminalReset",
      "InventorySpace",
    ];
    const { storyIndex, storyStatus } = makeStoryFixture({
      storyIndex: {
        chapters: [
          {
            chapterId: "tour",
            order: 0,
            name: "Tour",
            description: "Opening",
            noteCount: 0,
            failPointCount: 1,
            majorEvidenceIds: [],
            steps: [
              makeStoryStep({
                stepId: "step-0",
                order: 0,
                chapterId: "tour",
                traderId: TEST_TRADER_IDS.PLAYER,
                traderName: "trader_player",
                title: "Retrieve the Armored Case",
                objectives: [
                  {
                    conditionId: "c-zero",
                    conditionType: "Exploration",
                    text: "Inspect perimeter",
                    hintText: null,
                    targetId: null,
                    targetName: null,
                    requiredCount: 0,
                    isCompletableItem: false,
                    isTape: false,
                    variableGroupId: null,
                    noteId: null,
                    parentId: null,
                    map: null,
                  },
                  {
                    conditionId: "c-one",
                    conditionType: "Exploration",
                    text: "Recover recorder",
                    hintText: null,
                    targetId: null,
                    targetName: null,
                    requiredCount: 1,
                    isCompletableItem: false,
                    isTape: false,
                    variableGroupId: null,
                    noteId: null,
                    parentId: null,
                    map: null,
                  },
                  {
                    conditionId: "c-multi",
                    conditionType: "Elimination",
                    text: "Secure 3 beacons",
                    hintText: null,
                    targetId: null,
                    targetName: null,
                    requiredCount: 3,
                    isCompletableItem: false,
                    isTape: false,
                    variableGroupId: null,
                    noteId: null,
                    parentId: null,
                    map: null,
                  },
                ],
                failTriggers: [
                  {
                    conditionId: "f1",
                    triggerKind: "VariableChoice",
                    severity: "EndingLockout",
                    sourceStepId: "step-0",
                    targetId: null,
                    targetLabel: null,
                    summary: "Locks Savior.",
                    affectedEndingIds: ["savior"],
                    affectedEvidenceIds: [],
                  },
                  {
                    conditionId: "f2",
                    triggerKind: "SideTaskConflict",
                    severity: "EvidenceLoss",
                    sourceStepId: "step-0",
                    targetId: null,
                    targetLabel: null,
                    summary: "Loses evidence.",
                    affectedEndingIds: [],
                    affectedEvidenceIds: [],
                  },
                  {
                    conditionId: "f3",
                    triggerKind: "RaidExitFail",
                    severity: "ResetAttempt",
                    sourceStepId: "step-0",
                    targetId: null,
                    targetLabel: null,
                    summary: "Resets attempt.",
                    affectedEndingIds: [],
                    affectedEvidenceIds: [],
                  },
                  {
                    conditionId: "f4",
                    triggerKind: "QuestFailed",
                    severity: "BranchCancel",
                    sourceStepId: "step-0",
                    targetId: null,
                    targetLabel: null,
                    summary: "Cancels branch.",
                    affectedEndingIds: [],
                    affectedEvidenceIds: [],
                  },
                ],
              }),
              makeStoryStep({
                stepId: "step-1",
                order: 1,
                chapterId: "tour",
                traderId: TEST_TRADER_IDS.PRAPOR,
                traderName: "",
                title: "Report Back",
              }),
            ],
          },
          {
            chapterId: "falling-skies",
            order: 1,
            name: "Falling Skies",
            description: "Second",
            noteCount: 0,
            failPointCount: 0,
            majorEvidenceIds: [],
            steps: [],
          },
        ],
      },
      storyStatus: {
        stepStatuses: {
          "step-0": {
            stepId: "step-0",
            status: TaskStatus.Started,
            completedConditionIds: [],
            conditionProgress: {
              "c-zero": { current: 0, target: 0 },
              "c-one": { current: 0, target: 1 },
              "c-multi": { current: 1, target: 3 },
            },
          },
        },
        activeHazards: allCategories.map((category, idx) => ({
          hazardId: `haz-${idx}`,
          severity: idx === 0 ? "Critical" : "Warning",
          category,
          chapterId: "tour",
          chapterName: "Tour",
          stepId: "step-0",
          mapId: "woods",
          relatedSideTaskId: null,
          title: `Hazard ${idx + 1}`,
          message: `Advisory ${idx + 1}`,
        })),
      },
    });

    const chapters = mountComponent(
      <StoryChaptersTab
        storyIndex={storyIndex}
        storyStatus={storyStatus}
        taskIndex={taskIndex}
        selectedChapterId="tour"
        spoilerMode="progressive"
      />
    );
    expect(
      Array.from(chapters.container.querySelectorAll(".nrc-story-chapter-order"), (el) =>
        el.textContent?.trim()
      )
    ).toEqual(["01", "02"]);
    expect(
      Array.from(chapters.container.querySelectorAll(".nrc-story-step-num"), (el) =>
        el.textContent?.trim()
      )
    ).toEqual(["#1", "#2"]);
    expect(
      Array.from(chapters.container.querySelectorAll(".nrc-story-obj-progress"), (el) =>
        el.textContent?.trim()
      )
    ).toEqual(["1/3"]);
    const objListText = chapters.container.querySelector(".nrc-story-obj-list")?.textContent ?? "";
    expect(objListText).not.toContain("0/0");
    expect(objListText).not.toContain("0/1");
    expect(chapters.container.querySelectorAll(".nrc-story-step-trader")).toHaveLength(0);
    expect(chapters.container.textContent).not.toContain("trader_player");

    for (const localized of [
      "Ending Lockout",
      "Evidence Loss",
      "Attempt Reset",
      "Can Close Step",
    ]) {
      expect(chapters.container.textContent).toContain(localized);
    }
    for (const raw of ["EndingLockout", "EvidenceLoss", "ResetAttempt", "BranchCancel"]) {
      expect(chapters.container.textContent).not.toContain(raw);
    }

    const watchlist = mountComponent(
      <StoryWatchlistTab storyStatus={storyStatus} taskIndex={taskIndex} />
    );
    for (const localized of [
      "Side-Task Lockout",
      "Playback Order",
      "No Scav Kills",
      "No-Death Streak",
      "Premature Loot",
      "Point of No Return",
      "Terminal Reset",
      "Inventory Space",
    ]) {
      expect(watchlist.container.textContent).toContain(localized);
    }
    for (const raw of allCategories) {
      expect(watchlist.container.textContent).not.toContain(raw);
    }
  });

  it("switches StoryEvidenceTab tiers, resolves missable source step titles, and handles mixed-case IDs across Story tabs", () => {
    const { built: taskIndex } = makeTestIndex([]);
    const { storyIndex, storyStatus } = makeStoryFixture({
      storyIndex: {
        chapters: [
          {
            chapterId: "batya",
            order: 1,
            name: "Batya",
            description: "Field chapter",
            noteCount: 1,
            failPointCount: 0,
            majorEvidenceIds: ["var_major_1"],
            steps: [
              makeStoryStep({
                stepId: "step-batya-1",
                chapterId: "batya",
                title: "Retrieve the Armored Case from Crash Site",
                objectives: [
                  {
                    conditionId: "cond-drive",
                    conditionType: "HandoverItem",
                    text: "Hand over Flash Drive",
                    hintText: null,
                    targetId: null,
                    targetName: null,
                    requiredCount: 2,
                    isCompletableItem: false,
                    isTape: false,
                    variableGroupId: null,
                    noteId: null,
                    parentId: null,
                    map: null,
                  },
                ],
                notes: [
                  {
                    noteId: "note-batya-1",
                    stage: "Started",
                    conditionId: null,
                    text: "Encrypted note text.",
                  },
                ],
              }),
            ],
          },
        ],
        evidenceCatalog: {
          majorGroupId: "grp-major",
          majorRequiredCount: 8,
          minorGroupId: "grp-minor",
          majorItems: [
            {
              variableId: "Var_Major_1",
              itemTpl: "tpl_m1",
              name: "Batya Report",
              tier: "Major",
              isTape: false,
              chapterId: "batya",
              chapterName: "Batya",
              sourceStepId: "step-batya-1",
              missableWarning: "Finish this step before its branch closes.",
            },
          ],
          minorItems: Array.from({ length: 4 }, (_, i) => ({
            variableId: `var_min_${i + 1}`,
            itemTpl: `tpl_min_${i + 1}`,
            name: `Minor Note ${i + 1}`,
            tier: "Minor",
            isTape: false,
            chapterId: "batya",
            chapterName: "Batya",
            sourceStepId: null,
            missableWarning: null,
          })),
        },
        tapes: [
          {
            tapeId: "Tape-Arrs-1",
            name: "ARRS Recording",
            chapterId: "batya",
            chapterName: "Batya",
            stepIds: ["step-batya-1"],
            isKermanEvidence: true,
            evidenceTier: "Major",
            hazardSeverity: null,
            hazardNote: null,
            subtitles: [{ id: "s1", start: 5, end: 12, text: "Beacon locked." }],
          },
        ],
      },
      storyStatus: {
        stepStatuses: {
          "step-batya-1": {
            stepId: "step-batya-1",
            status: TaskStatus.Started,
            completedConditionIds: [],
            conditionProgress: { "COND-DRIVE": { current: 1, target: 2 } },
          },
        },
        unlockedNoteIds: ["NOTE-BATYA-1"],
        evidenceStates: { var_major_1: "ReadyToDeliver" },
        tapeStates: { "tape-arrs-1": "InInventory" },
      },
    });

    const evidence = mountComponent(
      <StoryEvidenceTab storyIndex={storyIndex} storyStatus={storyStatus} />
    );
    expect(evidence.container.querySelector(".nrc-story-major-row.is-ready")).not.toBeNull();
    expect(evidence.container.textContent).toContain(
      "Complete before branch closes: Retrieve the Armored Case from Crash Site"
    );
    expect(evidence.container.textContent).not.toContain(
      "Finish this step before its branch closes."
    );

    // Switch Optional Lore subsection to Minor Clues (4)
    act(() => findButtonByText(evidence.container, /^Minor \(4\)$/).click());
    expect(evidence.container.querySelectorAll(".nrc-story-major-row")).toHaveLength(1);
    expect(evidence.container.querySelectorAll(".nrc-story-minor-row")).toHaveLength(4);

    // Switch Optional Lore subsection back to Audio Tapes (1)
    act(() => findButtonByText(evidence.container, /^Audio Tapes \(1\)$/).click());
    expect(evidence.container.querySelectorAll(".nrc-story-tape-card")).toHaveLength(1);
    expect(evidence.container.querySelectorAll(".nrc-story-minor-row")).toHaveLength(0);

    const chapters = mountComponent(
      <StoryChaptersTab
        storyIndex={storyIndex}
        storyStatus={storyStatus}
        taskIndex={taskIndex}
        selectedChapterId="BATYA"
        spoilerMode="progressive"
      />
    );
    expect(chapters.container.textContent).toContain("1/2");
    expect(chapters.container.textContent).toContain("Encrypted note text.");

    const tapes = mountComponent(
      <StoryTapesTab storyIndex={storyIndex} storyStatus={storyStatus} spoilerMode="progressive" />
    );
    expect(tapes.container.querySelector(".nrc-story-tape-card.is-in-inventory")).not.toBeNull();
  });

  it("renders OverviewTab StorylineSummaryCard respecting storySpoilerMode and Achieved endings", () => {
    const { built: taskIndex, meta } = makeTestIndex([]);
    const statusMaps = buildLiveStatusMaps([]);
    const { storyIndex, storyStatus } = makeRichStoryFixture({
      storyStatus: {
        chapters: [
          {
            chapterId: "tour",
            status: TaskStatus.Success,
            completedSteps: 1,
            activeSteps: 0,
            failedSteps: 0,
            totalSteps: 1,
          },
          {
            chapterId: "batya",
            status: TaskStatus.Started,
            completedSteps: 0,
            activeSteps: 1,
            failedSteps: 0,
            totalSteps: 1,
          },
          {
            chapterId: "labyrinth-story",
            status: TaskStatus.Started,
            completedSteps: 0,
            activeSteps: 1,
            failedSteps: 0,
            totalSteps: 1,
          },
          {
            chapterId: "ticket",
            status: TaskStatus.AvailableForFinish,
            completedSteps: 0,
            activeSteps: 1,
            failedSteps: 0,
            totalSteps: 1,
          },
        ],
        majorEvidenceDelivered: 5,
        majorEvidenceRequired: 8,
        activeHazards: [
          {
            hazardId: "h1",
            severity: "Critical",
            category: "TapeOrder",
            chapterId: "batya",
            chapterName: "Batya",
            stepId: "step-batya-1",
            mapId: "woods",
            relatedSideTaskId: null,
            title: "H1",
            message: "M1",
          },
          {
            hazardId: "h2",
            severity: "Warning",
            category: "InventorySpace",
            chapterId: "labyrinth-story",
            chapterName: "Labyrinth",
            stepId: null,
            mapId: "labyrinth",
            relatedSideTaskId: null,
            title: "H2",
            message: "M2",
          },
          {
            hazardId: "h3",
            severity: "Critical",
            category: "TerminalReset",
            chapterId: "ticket",
            chapterName: "The Ticket",
            stepId: null,
            mapId: "terminal",
            relatedSideTaskId: null,
            title: "H3",
            message: "M3",
          },
        ],
      },
    });
    const setViewSpy = vi.spyOn(appStore, "setView");
    const t = createTranslator("en");

    const { container } = renderWithStore(
      <OverviewTab skillGroups={[]} taskIndex={taskIndex} statusMaps={statusMaps} t={t} />,
      { meta, taskIndex, statusMaps, storyIndex, storyStatus, storySpoilerMode: "progressive" },
      { reset: true }
    );

    const card = container.querySelector('[data-testid="overview-story-summary-card"]')!;
    expect(card.textContent).toContain("Chapters 1 / 10");
    expect(card.textContent).toContain("3 active");
    expect(card.textContent).toContain("Kerman Evidence: 5 / 8 (of 9)");
    expect(card.textContent).toContain("3 Warnings");

    const badge = container.querySelector('[data-testid="overview-story-ending-badge"]')!;
    expect(badge.textContent).toContain("Hidden (Spoiler-Free)");
    expect(badge.textContent).not.toContain("Savior");

    act(() => findButtonByText(card, "Open Story").click());
    expect(setViewSpy).toHaveBeenCalledWith("story");

    act(() => appStore.applyTestState({ storySpoilerMode: "full" }));
    expect(
      container.querySelector('[data-testid="overview-story-ending-badge"]')?.textContent
    ).toContain("Savior");
    expect(
      container.querySelector('[data-testid="overview-story-ending-badge"]')?.textContent
    ).toContain("Active Route");

    // Progressive mode still reveals an Achieved ending
    act(() =>
      appStore.applyTestState({
        storySpoilerMode: "progressive",
        storyStatus: {
          ...storyStatus,
          endingStates: [
            {
              endingId: "savior",
              systemName: "Savior",
              state: "Achieved",
              reasons: [],
              estimatedRoubleCost: null,
              majorEvidenceMargin: 1,
            },
          ],
        },
      })
    );
    const achievedBadge = container.querySelector('[data-testid="overview-story-ending-badge"]')!;
    expect(achievedBadge.textContent).toContain("Achieved Ending");
    expect(achievedBadge.textContent).toContain("Savior");
  });

  it("auto-collapses completed story steps with Show/Hide toggle and renders Current step jump button", () => {
    const { built: taskIndex, meta } = makeTestIndex([]);
    const { storyIndex, storyStatus } = makeStoryFixture({
      storyIndex: {
        chapters: [
          {
            chapterId: "tour",
            order: 0,
            name: "Tour",
            description: "Opening chapter",
            noteCount: 0,
            failPointCount: 0,
            majorEvidenceIds: [],
            steps: [
              makeStoryStep({
                stepId: "step-done",
                order: 0,
                chapterId: "tour",
                title: "Escape Ground Zero",
                objectives: [
                  {
                    conditionId: "c-done",
                    conditionType: "Exploration",
                    text: "Extract from Ground Zero",
                    hintText: null,
                    targetId: null,
                    targetName: null,
                    requiredCount: 1,
                    isCompletableItem: false,
                    isTape: false,
                    variableGroupId: null,
                    noteId: null,
                    parentId: null,
                    map: null,
                  },
                ],
              }),
              makeStoryStep({
                stepId: "step-active",
                order: 1,
                chapterId: "tour",
                title: "Talk to Therapist",
              }),
            ],
          },
        ],
      },
      storyStatus: {
        stepStatuses: {
          "step-done": {
            stepId: "step-done",
            status: TaskStatus.Success,
            completedConditionIds: ["c-done"],
            conditionProgress: {},
          },
          "step-active": {
            stepId: "step-active",
            status: TaskStatus.Started,
            completedConditionIds: [],
            conditionProgress: {},
          },
        },
      },
    });

    const { container } = renderWithStore(
      <StoryChaptersTab
        storyIndex={storyIndex}
        storyStatus={storyStatus}
        taskIndex={taskIndex}
        selectedChapterId="tour"
        spoilerMode="progressive"
      />,
      { meta, taskIndex, storyIndex, storyStatus },
      { reset: true }
    );

    const doneCard = container.querySelector('[data-step-id="step-done"]')!;
    expect(doneCard.classList.contains("is-collapsed-complete")).toBe(true);
    expect(doneCard.textContent).not.toContain("Extract from Ground Zero");

    // Expanding completed step reveals its objective rows
    act(() => findButtonByText(doneCard, /^Show$/).click());
    expect(container.querySelector('[data-step-id="step-done"]')?.textContent).toContain(
      "Extract from Ground Zero"
    );

    // Current step jump button is rendered in chapter hero
    expect(findButtonByText(container, "Current step")).toBeDefined();
  });

  it("hides visibility-gated objectives in progressive mode, suppresses counters when showCounter is false, and tags optional objectives", () => {
    const { built: taskIndex, meta } = makeTestIndex([]);
    const { storyIndex, storyStatus } = makeStoryFixture({
      storyIndex: {
        chapters: [
          {
            chapterId: "tour",
            order: 0,
            name: "Tour",
            description: "Tour",
            noteCount: 0,
            failPointCount: 0,
            majorEvidenceIds: [],
            steps: [
              makeStoryStep({
                stepId: "step-ragman",
                order: 0,
                chapterId: "tour",
                title: "Talk to Ragman",
                objectives: [
                  {
                    conditionId: "talk",
                    conditionType: "GlobalVariableValue",
                    text: "Talk to Ragman",
                    hintText: null,
                    targetId: "var-1",
                    targetName: "var-1",
                    requiredCount: 1,
                    isCompletableItem: false,
                    isTape: false,
                    variableGroupId: null,
                    noteId: null,
                    parentId: null,
                    map: { id: "interchange", name: "Interchange", source: "LocationId" },
                    showCounter: false,
                  },
                  {
                    conditionId: "recon",
                    conditionType: "Quest",
                    text: "Survive and extract from Interchange",
                    hintText: null,
                    targetId: "helper-q",
                    targetName: "helper-q",
                    requiredCount: 1,
                    isCompletableItem: false,
                    isTape: false,
                    variableGroupId: null,
                    noteId: null,
                    parentId: null,
                    map: { id: "interchange", name: "Interchange", source: "LocationId" },
                    visibilityConditionIds: ["talk"],
                  },
                  {
                    conditionId: "report",
                    conditionType: "GlobalVariableValue",
                    text: "Tell Ragman what you found during the recon",
                    hintText: null,
                    targetId: "var-1",
                    targetName: "var-1",
                    requiredCount: 3,
                    isCompletableItem: false,
                    isTape: false,
                    variableGroupId: null,
                    noteId: null,
                    parentId: null,
                    map: { id: "interchange", name: "Interchange", source: "LocationId" },
                    showCounter: false,
                    visibilityConditionIds: ["recon"],
                  },
                  {
                    conditionId: "visit",
                    conditionType: "CounterCreator",
                    text: "Visit Interchange",
                    hintText: null,
                    targetId: null,
                    targetName: null,
                    requiredCount: 3,
                    isCompletableItem: false,
                    isTape: false,
                    variableGroupId: null,
                    noteId: null,
                    parentId: null,
                    map: { id: "interchange", name: "Interchange", source: "Target" },
                    isOptional: true,
                    showCounter: true,
                    visibilityConditionIds: ["talk"],
                  },
                ],
              }),
            ],
          },
        ],
      },
      storyStatus: {
        stepStatuses: {
          "step-ragman": {
            stepId: "step-ragman",
            status: TaskStatus.Started,
            completedConditionIds: ["talk"],
            conditionProgress: {
              talk: { current: 1, target: 1 },
              recon: { current: 0, target: 1 },
              report: { current: 0, target: 1 },
              visit: { current: 0, target: 3 },
            },
          },
        },
      },
    });

    const prog = renderWithStore(
      <StoryChaptersTab
        storyIndex={storyIndex}
        storyStatus={storyStatus}
        taskIndex={taskIndex}
        selectedChapterId="tour"
        spoilerMode="progressive"
      />,
      { meta, taskIndex, storyIndex, storyStatus },
      { reset: true }
    );

    const objList = prog.container.querySelector(".nrc-story-obj-list")!;
    expect(objList.textContent).toContain("Talk to Ragman");
    expect(objList.textContent).toContain("Survive and extract from Interchange");
    expect(objList.textContent).toContain("Visit Interchange");
    expect(objList.textContent).toContain("Optional");
    expect(objList.textContent).toContain("0/3");
    // Gated follow-up objective is hidden in progressive mode until recon completes
    expect(objList.textContent).not.toContain("Tell Ragman what you found during the recon");
    prog.unmount();

    // Full Ending Planner mode shows gated objective without any bogus counter
    const full = renderWithStore(
      <StoryChaptersTab
        storyIndex={storyIndex}
        storyStatus={storyStatus}
        taskIndex={taskIndex}
        selectedChapterId="tour"
        spoilerMode="full"
      />,
      { meta, taskIndex, storyIndex, storyStatus },
      { reset: true }
    );
    const fullObjList = full.container.querySelector(".nrc-story-obj-list")!;
    expect(fullObjList.textContent).toContain("Tell Ragman what you found during the recon");
    expect(fullObjList.textContent).not.toContain("1/3");
    full.unmount();
  });

  it("gates Story Evidence during Tour in Progressive Safe Mode and reveals it in Full Ending Planner", () => {
    const { built: taskIndex, meta } = makeTestIndex([]);
    const { storyIndex, storyStatus } = makeStoryFixture({
      storyIndex: {
        chapters: [
          {
            chapterId: "tour",
            order: 0,
            name: "Tour",
            description: "Tour",
            noteCount: 0,
            failPointCount: 0,
            majorEvidenceIds: [],
            steps: [],
          },
          {
            chapterId: "ticket",
            order: 1,
            name: "The Ticket",
            description: "Ticket",
            noteCount: 0,
            failPointCount: 0,
            majorEvidenceIds: ["ev-1"],
            steps: [],
          },
        ],
        evidenceCatalog: {
          majorGroupId: "maj",
          majorRequiredCount: 8,
          minorGroupId: "min",
          majorItems: [
            {
              variableId: "ev-1",
              itemTpl: "tpl-ev-1",
              name: "ARRS Specs",
              tier: "Major",
              isTape: false,
              chapterId: "ticket",
              chapterName: "The Ticket",
              sourceStepId: null,
              missableWarning: null,
            },
          ],
          minorItems: [],
        },
      },
      storyStatus: {
        chapters: [
          {
            chapterId: "tour",
            status: TaskStatus.Started,
            completedSteps: 0,
            activeSteps: 1,
            failedSteps: 0,
            totalSteps: 1,
          },
          {
            chapterId: "ticket",
            status: TaskStatus.Locked,
            completedSteps: 0,
            activeSteps: 0,
            failedSteps: 0,
            totalSteps: 1,
          },
        ],
        armoredCaseChoice: "Undecided",
        majorEvidenceDelivered: 0,
        majorEvidenceLost: 0,
        minorEvidenceDelivered: 0,
        evidenceStates: { "ev-1": "Missing" },
      },
    });

    // Progressive Safe Mode hides Major Evidence in HeaderBar and shows gate on Evidence tab
    const header = renderWithStore(
      <StoryHeaderBar
        storyIndex={storyIndex}
        storyStatus={storyStatus}
        spoilerMode="progressive"
      />,
      { meta, taskIndex, storyIndex, storyStatus },
      { reset: true }
    );
    expect(header.container.textContent).not.toContain("Major Evidence");
    header.unmount();

    const gated = renderWithStore(
      <StoryEvidenceTab
        storyIndex={storyIndex}
        storyStatus={storyStatus}
        spoilerMode="progressive"
      />,
      { meta, taskIndex, storyIndex, storyStatus },
      { reset: true }
    );
    expect(
      gated.container.querySelector('[data-testid="story-evidence-progressive-gate"]')
    ).not.toBeNull();
    expect(gated.container.textContent).not.toContain("ARRS Specs");
    gated.unmount();

    // Full Ending Planner reveals evidence items immediately
    const fullEv = renderWithStore(
      <StoryEvidenceTab storyIndex={storyIndex} storyStatus={storyStatus} spoilerMode="full" />,
      { meta, taskIndex, storyIndex, storyStatus },
      { reset: true }
    );
    expect(fullEv.container.textContent).toContain("ARRS Specs");
    fullEv.unmount();

    // Endings tab is positioned last after Chapters, Evidence Board, Audio Tapes, and Warnings
    const view = renderWithStore(
      <StoryView storyTab="chapters" selectedChapterId={null} taskIndex={taskIndex} />,
      { meta, taskIndex, storyIndex, storyStatus, storySpoilerMode: "progressive" },
      { reset: true }
    );
    const tabLabels = Array.from(
      view.container.querySelectorAll('[role="tab"]'),
      (el) => el.textContent?.trim() ?? ""
    );
    expect(tabLabels[0]).toContain("Chapters");
    expect(tabLabels[tabLabels.length - 1]).toContain("Endings");
    view.unmount();

    // Decision & Ending Flowchart is spoiler-gated during Tour in Progressive mode
    const endings = renderWithStore(
      <StoryEndingsTab
        storyIndex={storyIndex}
        storyStatus={storyStatus}
        spoilerMode="progressive"
      />,
      { meta, taskIndex, storyIndex, storyStatus },
      { reset: true }
    );
    expect(
      endings.container.querySelector('[data-testid="story-flowchart-spoiler-gate"]')
    ).not.toBeNull();
    expect(endings.container.querySelector(".nrc-story-flowchart-svg")).toBeNull();
    endings.unmount();
  });

  it("cleans up StoryChaptersTab FIR badges, redundant maps, single-objective echoes, curated advisories, alternate paths, recovery grouping, and large locked steps", () => {
    const { built: taskIndex, meta } = makeTestIndex([]);
    const { storyIndex, storyStatus } = makeStoryFixture({
      storyIndex: {
        advisories: [
          {
            advisoryId: "adv-case",
            chapterId: "ticket",
            stepIds: ["step-alt-b"],
            mapId: null,
            severity: "Critical",
            category: "PointOfNoReturn",
            title: "Decide who keeps the case",
            message: "Permanent choice.",
          },
        ],
        chapters: [
          {
            chapterId: "ticket",
            order: 0,
            name: "The Ticket",
            description: "Main chapter",
            noteCount: 0,
            failPointCount: 2,
            majorEvidenceIds: [],
            steps: [
              makeStoryStep({
                stepId: "step-fir",
                order: 0,
                chapterId: "ticket",
                title: "Hand over any weapon to Mechanic",
                map: { id: "factory4_day", name: "Factory", source: "LocationId" },
                objectives: [
                  {
                    conditionId: "c-fir",
                    conditionType: "HandoverItem",
                    text: "Hand over any weapon to Mechanic",
                    hintText: "Items must have the Found in Raid mark",
                    targetId: null,
                    targetName: null,
                    requiredCount: 2,
                    isCompletableItem: false,
                    isTape: false,
                    variableGroupId: null,
                    noteId: null,
                    parentId: null,
                    map: null,
                    requiredItems: [
                      {
                        targetItemTpls: ["tpl-weapon"],
                        targetItemLabels: ["Any weapon"],
                        quantity: 2,
                        foundInRaid: true,
                        targetMatch: "Exact",
                      },
                    ],
                  },
                  {
                    conditionId: "c-visit",
                    conditionType: "CounterCreator",
                    text: "Visit Factory",
                    hintText: null,
                    targetId: null,
                    targetName: null,
                    requiredCount: 3,
                    isCompletableItem: false,
                    isTape: false,
                    variableGroupId: null,
                    noteId: null,
                    parentId: null,
                    map: { id: "factory4_day", name: "Factory", source: "Target" },
                  },
                ],
              }),
              makeStoryStep({
                stepId: "step-echo",
                order: 1,
                chapterId: "ticket",
                title: "Wait for Mr. Kerman",
                objectives: [
                  {
                    conditionId: "c-echo",
                    conditionType: "Quest",
                    text: "Wait for Mr. Kerman",
                    hintText: null,
                    targetId: null,
                    targetName: null,
                    requiredCount: 1,
                    isCompletableItem: false,
                    isTape: false,
                    variableGroupId: null,
                    noteId: null,
                    parentId: null,
                    map: null,
                  },
                ],
              }),
              makeStoryStep({
                stepId: "step-alt-a",
                order: 2,
                chapterId: "ticket",
                title: "Give case to Prapor",
                isFinisher: true,
              }),
              makeStoryStep({
                stepId: "step-alt-b",
                order: 3,
                chapterId: "ticket",
                title: "Keep case for yourself",
                isFinisher: true,
                advisoryIds: ["adv-case"],
                failTriggers: [
                  {
                    conditionId: "f-branch",
                    triggerKind: "QuestCompleted",
                    severity: "BranchCancel",
                    sourceStepId: "step-alt-b",
                    targetId: "step-alt-a",
                    targetLabel: "Give case to Prapor",
                    summary: "Completing Give case to Prapor closes this step in The Ticket.",
                    affectedEndingIds: [],
                    affectedEvidenceIds: [],
                  },
                ],
              }),
              makeStoryStep({
                stepId: "68f4d98bd2016ca1a60461a4",
                order: 4,
                chapterId: "ticket",
                title: "Restore access to Lightkeeper (First attempt)",
              }),
              makeStoryStep({
                stepId: "step-large",
                order: 5,
                chapterId: "ticket",
                title: "Terminal Escape — Savior Route",
                isFinisher: true,
                objectives: Array.from({ length: 10 }, (_, idx) => ({
                  conditionId: `c-large-${idx}`,
                  conditionType: "CounterCreator",
                  text: `Terminal objective ${idx + 1}`,
                  hintText: null,
                  targetId: null,
                  targetName: null,
                  requiredCount: 1,
                  isCompletableItem: false,
                  isTape: false,
                  variableGroupId: null,
                  noteId: null,
                  parentId: null,
                  map: null,
                })),
              }),
            ],
          },
        ],
      },
      storyStatus: {
        stepStatuses: {
          "step-fir": {
            stepId: "step-fir",
            status: TaskStatus.Started,
            completedConditionIds: [],
            conditionProgress: {},
          },
        },
      },
    });

    const { container } = renderWithStore(
      <StoryChaptersTab
        storyIndex={storyIndex}
        storyStatus={storyStatus}
        taskIndex={taskIndex}
        selectedChapterId="ticket"
        spoilerMode="progressive"
      />,
      { meta, taskIndex, storyIndex, storyStatus },
      { reset: true }
    );

    // FIR badge renders Tarkov gold checkmark replacing BSG's clunky gold hint sentence, and matching single-map pill is omitted on objective row
    const firCard = container.querySelector('[data-step-id="step-fir"]')!;
    const firBadge = firCard.querySelector(".nrc-fir-badge");
    expect(firBadge?.textContent).toBe("✓");
    expect(firBadge?.getAttribute("data-fir")).toBe("true");
    expect(firBadge?.getAttribute("title")).toBe("Found in raid");
    expect(firCard.textContent).not.toContain("Items must have the Found in Raid mark");
    expect(firCard.querySelectorAll(".nrc-story-obj-row .nrc-tag")).toHaveLength(0);

    // Verbatim single-objective echo with no extra info omits redundant objective list
    const echoCard = container.querySelector('[data-step-id="step-echo"]')!;
    expect(echoCard.querySelector(".nrc-story-obj-list")).toBeNull();

    // Alternate Path badge on mutually exclusive siblings + curated advisory suppresses redundant Watch Out
    const altACard = container.querySelector('[data-step-id="step-alt-a"]')!;
    const altBCard = container.querySelector('[data-step-id="step-alt-b"]')!;
    expect(altACard.textContent).toContain("Alternate Path");
    expect(altBCard.textContent).toContain("Alternate Path");
    expect(altBCard.textContent).toContain("Decide who keeps the case");
    expect(altBCard.textContent).not.toContain("Watch Out");

    // Inactive Lightkeeper recovery step tucked into collapsed disclosure
    const recoveryGroup = container.querySelector(".nrc-story-recovery-group")!;
    expect(recoveryGroup).not.toBeNull();
    expect(recoveryGroup.textContent).toContain("Recovery Steps (1)");
    expect(
      container.querySelector('.nrc-story-steps-timeline [data-step-id="68f4d98bd2016ca1a60461a4"]')
    ).toBeNull();

    // Large locked step collapses objectives behind toggle and expands on click
    const largeCard = container.querySelector('[data-step-id="step-large"]')!;
    expect(largeCard.textContent).toContain("Show 10 objectives");
    expect(largeCard.textContent).not.toContain("Terminal objective 1");
    act(() => findButtonByText(largeCard, "Show 10 objectives").click());
    expect(largeCard.textContent).toContain("Terminal objective 1");
    expect(largeCard.textContent).toContain("Hide objectives");
  });

  it("supports ending pinning across Endings, HeaderBar, Overview, and The Ticket route switcher with clean numbering and hidden-step gating", () => {
    const { built: taskIndex, meta } = makeTestIndex([]);
    const statusMaps = buildLiveStatusMaps([]);
    const ticketId = "68da33fe00868edcb6025ac4";
    const { storyIndex, storyStatus } = makeStoryFixture({
      storyIndex: {
        endings: [
          {
            endingId: "68a6e8f1a7455e5e23099ad8",
            systemName: "EscapedFromTarkovForHumanity",
            title: "Savior",
            subtitle: "Expose TerraGroup",
            finaleStepId: "67bdf8c066ca1d79a202463a",
            consequences: [],
            rewards: [],
          },
          {
            endingId: "68a6e8e4a8d0bee0b5324d96",
            systemName: "EscapedFromTarkovToFallInTheDarkness",
            title: "Fallen",
            subtitle: "Prapor hash codes",
            finaleStepId: "67c862bd9f9b7ef9090651d8",
            consequences: [],
            rewards: [],
          },
          {
            endingId: "68a6028ef4c23ebbbc49da4b",
            systemName: "YouDidntEscapeFromYourself",
            title: "Debtor",
            subtitle: "Lightkeeper route",
            finaleStepId: "67c9877aff0329206209cb67",
            consequences: [],
            rewards: [],
          },
          {
            endingId: "68a6e8c834a37e244710d516",
            systemName: "EscapedFromTarkovAndSurvived",
            title: "Survivor",
            subtitle: "Prapor checkpoint",
            finaleStepId: "67c08f0268e50a07b10d25a6",
            consequences: [],
            rewards: [],
          },
        ],
        chapters: [
          {
            chapterId: ticketId,
            order: 0,
            name: "The Ticket",
            description: "Main hub chapter",
            noteCount: 0,
            failPointCount: 2,
            majorEvidenceIds: [],
            steps: [
              makeStoryStep({
                stepId: "68e19fee596a40531902e73c",
                order: 0,
                chapterId: ticketId,
                title: "Construct the Intelligence Center",
              }),
              makeStoryStep({
                stepId: "68e1a9e8ac971c444c06fad7",
                order: 1,
                chapterId: ticketId,
                title: "Talk to Mr. Kerman",
              }),
              makeStoryStep({
                stepId: "68d82d29d34befa7d30b8771",
                order: 2,
                chapterId: ticketId,
                title: "Talk to Mr. Kerman",
              }),
              makeStoryStep({
                stepId: "68f4d98bd2016ca1a60461a4",
                order: 3,
                chapterId: ticketId,
                title: "Restore access to Lightkeeper (First attempt)",
              }),
              makeStoryStep({
                stepId: "67bc93e6adb794ecb40f574d",
                order: 4,
                chapterId: ticketId,
                title: "Obtain a blank RFID card",
              }),
              makeStoryStep({
                stepId: "67bc9eda1d99d6ebe5014b65",
                order: 5,
                chapterId: ticketId,
                title: "Hand over the Physical Bitcoins to Mechanic",
              }),
              makeStoryStep({
                stepId: "67bdf8c066ca1d79a202463a",
                order: 6,
                chapterId: ticketId,
                title: "Terminal Escape — Savior Route",
                isFinisher: true,
              }),
              makeStoryStep({
                stepId: "692d64d15848ea322008ffd1",
                order: 7,
                chapterId: ticketId,
                title: "Secure container Alpha-1 with TerraGroup evidence",
                isHidden: true,
                failTriggers: [
                  {
                    conditionId: "f-hidden-branch",
                    triggerKind: "VariableChoice",
                    severity: "BranchCancel",
                    sourceStepId: "692d64d15848ea322008ffd1",
                    targetId: null,
                    targetLabel: null,
                    summary: "Choosing the alternate option closes this branch.",
                    affectedEndingIds: [],
                    affectedEvidenceIds: [],
                  },
                ],
              }),
              makeStoryStep({
                stepId: "67c862bd9f9b7ef9090651d8",
                order: 8,
                chapterId: ticketId,
                title: "Terminal Escape — Fallen Route",
                isFinisher: true,
              }),
              makeStoryStep({
                stepId: "67c9877aff0329206209cb67",
                order: 9,
                chapterId: ticketId,
                title: "Terminal Escape — Debtor Route",
                isFinisher: true,
              }),
              makeStoryStep({
                stepId: "67c08f0268e50a07b10d25a6",
                order: 10,
                chapterId: ticketId,
                title: "Terminal Escape — Survivor Route",
                isFinisher: true,
              }),
            ],
          },
        ],
      },
      storyStatus: {
        stepStatuses: {},
        armoredCaseChoice: "KeptForSelf",
        endingStates: [
          {
            endingId: "68a6e8f1a7455e5e23099ad8",
            systemName: "EscapedFromTarkovForHumanity",
            state: "Achievable",
            reasons: [],
            estimatedRoubleCost: null,
            majorEvidenceMargin: 1,
          },
          {
            endingId: "68a6028ef4c23ebbbc49da4b",
            systemName: "YouDidntEscapeFromYourself",
            state: "AtRisk",
            reasons: [],
            estimatedRoubleCost: null,
            majorEvidenceMargin: null,
          },
        ],
      },
    });

    const togglePinSpy = vi.spyOn(appStore, "togglePinnedEnding").mockImplementation((id) => {
      const current = appStore.getState().pinnedEndingId;
      appStore.applyTestState({ pinnedEndingId: current === id ? null : id });
    });

    // 1. Pin Debtor from StoryEndingsTab -> updates card state, HeaderBar, Overview, and Ticket default route
    const endingsMount = renderWithStore(
      <StoryEndingsTab
        storyIndex={storyIndex}
        storyStatus={storyStatus}
        spoilerMode="progressive"
      />,
      { meta, taskIndex, statusMaps, storyIndex, storyStatus, selectedProfileId: "pmc-1" },
      { reset: true }
    );
    const debtorCard = endingsMount.container.querySelector(
      '[data-ending-id="68a6028ef4c23ebbbc49da4b"]'
    )!;
    act(() => debtorCard.querySelector<HTMLButtonElement>(".nrc-story-pin-btn")!.click());
    expect(togglePinSpy).toHaveBeenCalledWith("68a6028ef4c23ebbbc49da4b");
    expect(debtorCard.classList.contains("is-pinned-goal")).toBe(true);
    endingsMount.unmount();

    // 2. StoryHeaderBar and OverviewTab StorylineSummaryCard show pinned target ending
    const header = mountComponent(
      <StoryHeaderBar storyIndex={storyIndex} storyStatus={storyStatus} spoilerMode="progressive" />
    );
    expect(header.container.textContent).toContain("Debtor");
    expect(header.container.textContent).toContain("At Risk");
    header.unmount();

    const t = createTranslator("en");
    const overview = mountComponent(
      <OverviewTab skillGroups={[]} taskIndex={taskIndex} statusMaps={statusMaps} t={t} />
    );
    expect(
      overview.container.querySelector('[data-testid="overview-story-ending-badge"]')?.textContent
    ).toContain("Target Ending:Debtor · At Risk");
    overview.unmount();

    // 3. The Ticket opens straight to pinned Debtor route, collapses unchosen Prapor opening branch & Penalty Fallback, hides generic-BranchCancel hidden step, and uses sequential numbering
    const ticketMount = mountComponent(
      <StoryChaptersTab
        storyIndex={storyIndex}
        storyStatus={storyStatus}
        taskIndex={taskIndex}
        selectedChapterId={ticketId}
        spoilerMode="progressive"
      />
    );
    expect(ticketMount.container.textContent).toContain("Armored Case → Kept");
    expect(ticketMount.container.textContent).toContain("Other Armored Case Path");
    expect(ticketMount.container.textContent).toContain("Kerman RFID Keycard Setup");
    expect(ticketMount.container.textContent).toContain("Penalty Fallback (1)");
    expect(ticketMount.container.textContent).toContain("Terminal Escape — Debtor Route");
    expect(ticketMount.container.textContent).not.toContain("Terminal Escape — Savior Route");
    expect(ticketMount.container.textContent).not.toContain("Terminal Escape — Survivor Route");
    // Recovery step labeled R1 (no numbering gap in main timeline)
    expect(
      ticketMount.container.querySelector(".nrc-story-recovery-group .nrc-story-step-num")
        ?.textContent
    ).toBe("R1");
    expect(
      Array.from(
        ticketMount.container.querySelectorAll(
          ".nrc-story-section-block > .nrc-story-steps-timeline > .nrc-story-step-card .nrc-story-step-num"
        ),
        (el) => el.textContent?.trim()
      )
    ).toEqual(["#1", "#2", "#3", "#4"]);

    // Switching to Survivor hides Kerman RFID setup and shows Survivor route
    act(() => findButtonByText(ticketMount.container, /Survivor/).click());
    expect(ticketMount.container.textContent).not.toContain("Kerman RFID Keycard Setup");
    expect(ticketMount.container.textContent).toContain("Terminal Escape — Survivor Route");

    // Switching to Savior keeps hidden generic BranchCancel step hidden in Spoiler-Free mode
    act(() => findButtonByText(ticketMount.container, /Savior/).click());
    expect(ticketMount.container.textContent).toContain("Terminal Escape — Savior Route");
    expect(ticketMount.container.textContent).not.toContain(
      "Secure container Alpha-1 with TerraGroup evidence"
    );

    // Switching to All Routes displays all four ending routes
    act(() => findButtonByText(ticketMount.container, /All Routes/).click());
    expect(ticketMount.container.textContent).toContain("Terminal Escape — Savior Route");
    expect(ticketMount.container.textContent).toContain("Terminal Escape — Fallen Route");
    expect(ticketMount.container.textContent).toContain("Terminal Escape — Debtor Route");
    expect(ticketMount.container.textContent).toContain("Terminal Escape — Survivor Route");
    ticketMount.unmount();
  });

  it("sorts Audio Tapes naturally by chapter and number, and omits fail-point badges from StoryChaptersTab rail", () => {
    const { built: taskIndex, meta } = makeTestIndex([]);
    const statusMaps = buildLiveStatusMaps([]);
    const { storyIndex, storyStatus } = makeStoryFixture({
      storyIndex: {
        chapters: [
          {
            chapterId: "ch-bf",
            order: 0,
            name: "Blue Fire",
            description: null,
            noteCount: 0,
            failPointCount: 1,
            majorEvidenceIds: [],
            steps: [makeStoryStep({ stepId: "s-bf", chapterId: "ch-bf", title: "Step BF" })],
          },
          {
            chapterId: "ch-ah",
            order: 1,
            name: "They Are Already Here",
            description: null,
            noteCount: 0,
            failPointCount: 4,
            majorEvidenceIds: [],
            steps: [makeStoryStep({ stepId: "s-ah", chapterId: "ch-ah", title: "Step AH" })],
          },
        ],
        tapes: [
          {
            tapeId: "t-ah-2",
            name: "Cult victim audio tape #2",
            chapterId: "ch-ah",
            chapterName: "They Are Already Here",
            stepIds: [],
            isKermanEvidence: false,
            evidenceTier: null,
            hazardSeverity: null,
            hazardNote: null,
            subtitles: [],
          },
          {
            tapeId: "t-bf-3",
            name: "Rus Post audio tape 11.05 / 003",
            chapterId: "ch-bf",
            chapterName: "Blue Fire",
            stepIds: [],
            isKermanEvidence: false,
            evidenceTier: null,
            hazardSeverity: null,
            hazardNote: null,
            subtitles: [],
          },
          {
            tapeId: "t-ah-1",
            name: "Cult victim audio tape #1",
            chapterId: "ch-ah",
            chapterName: "They Are Already Here",
            stepIds: [],
            isKermanEvidence: false,
            evidenceTier: null,
            hazardSeverity: null,
            hazardNote: null,
            subtitles: [],
          },
          {
            tapeId: "t-bf-1",
            name: "Rus Post audio tape 11.05 / 001",
            chapterId: "ch-bf",
            chapterName: "Blue Fire",
            stepIds: [],
            isKermanEvidence: false,
            evidenceTier: null,
            hazardSeverity: null,
            hazardNote: null,
            subtitles: [],
          },
        ],
      },
    });

    const tapesMount = renderWithStore(
      <StoryTapesTab storyIndex={storyIndex} storyStatus={storyStatus} spoilerMode="full" />,
      { meta, taskIndex, statusMaps, storyIndex, storyStatus },
      { reset: true }
    );
    const renderedTitles = Array.from(
      tapesMount.container.querySelectorAll(".nrc-story-tape-title"),
      (el) => el.textContent?.trim()
    );
    expect(renderedTitles).toEqual([
      "Rus Post audio tape 11.05 / 001",
      "Rus Post audio tape 11.05 / 003",
      "Cult victim audio tape #1",
      "Cult victim audio tape #2",
    ]);
    tapesMount.unmount();

    const chaptersMount = renderWithStore(
      <StoryChaptersTab
        storyIndex={storyIndex}
        storyStatus={storyStatus}
        taskIndex={taskIndex}
        selectedChapterId="ch-bf"
        spoilerMode="progressive"
      />,
      { meta, taskIndex, statusMaps, storyIndex, storyStatus },
      { reset: true }
    );
    expect(chaptersMount.container.querySelectorAll(".nrc-story-fail-count")).toHaveLength(0);
    chaptersMount.unmount();
  });

  it("renders 3 consolidated Story tabs, suppresses BranchCancel auto-banners on The Ticket, and folds Endings rewards/epilogue into disclosures", () => {
    const { built: taskIndex, meta } = makeTestIndex([]);
    const statusMaps = buildLiveStatusMaps([]);
    const ticketId = "68da33fe00868edcb6025ac4";
    const { storyIndex, storyStatus } = makeStoryFixture({
      storyIndex: {
        chapters: [
          {
            chapterId: ticketId,
            order: 2,
            name: "The Ticket",
            description: null,
            noteCount: 0,
            failPointCount: 2,
            majorEvidenceIds: [],
            steps: [
              makeStoryStep({
                stepId: "67c9877aff0329206209cb67",
                chapterId: ticketId,
                title: "Speak with Mr. Kerman",
                order: 0,
                failTriggers: [
                  {
                    conditionId: "tr-branch",
                    triggerKind: "VariableChoice",
                    sourceStepId: "67c9877aff0329206209cb67",
                    targetId: "var-branch",
                    targetLabel: "Branch",
                    severity: "BranchCancel",
                    summary: "Choosing another route cancels this step.",
                    affectedEndingIds: ["savior"],
                    affectedEvidenceIds: [],
                  },
                  {
                    conditionId: "tr-lock",
                    triggerKind: "VariableChoice",
                    sourceStepId: "67c9877aff0329206209cb67",
                    targetId: "var-lock",
                    targetLabel: "Debtor Lock",
                    severity: "EndingLockout",
                    summary: "Point of no return for Debtor.",
                    affectedEndingIds: ["debtor"],
                    affectedEvidenceIds: [],
                  },
                ],
              }),
            ],
          },
        ],
      },
    });

    const viewMount = renderWithStore(
      <StoryView storyTab="chapters" selectedChapterId={ticketId} taskIndex={taskIndex} />,
      { meta, taskIndex, statusMaps, storyIndex, storyStatus, storySpoilerMode: "full" },
      { reset: true }
    );

    // 1. Consolidated 3-tab navigation: Chapters · Intel & Lore · Endings
    const tabLabels = Array.from(
      viewMount.container.querySelectorAll('.nrc-subtabs [role="tab"]'),
      (el) => el.textContent?.trim().replace(/\d+$/, "")
    );
    expect(tabLabels).toEqual(["Chapters", "Intel & Lore", "Endings"]);

    // 2. Boilerplate BranchCancel trigger is suppressed on The Ticket, while real EndingLockout remains
    expect(viewMount.container.textContent).not.toContain(
      "Choosing another route cancels this step."
    );
    expect(viewMount.container.textContent).toContain("Point of no return for Debtor.");

    // 3. Endings rewards & epilogue are tucked inside <details> disclosures
    viewMount.rerender(
      <StoryView storyTab="endings" selectedChapterId={ticketId} taskIndex={taskIndex} />
    );
    const disclosures = viewMount.container.querySelectorAll(".nrc-story-ending-disclosure");
    expect(disclosures.length).toBeGreaterThan(0);
    expect(viewMount.container.textContent).toContain("Read epilogue");
    viewMount.unmount();
  });

  it("renders chapter banner, consequence ticks, side-by-side decision fork, icon-only alerts, aligned glyphs, inline optional prefix, tape deep-link, static vs interactive Major Evidence, horizontal flowchart wheel scroll, and deterministic Savior→Fallen→Debtor→Survivor ranking", () => {
    const t = createTranslator("en");
    const { built: taskIndex, meta } = makeTestIndex([]);
    const statusMaps = buildLiveStatusMaps([]);
    const { storyIndex, storyStatus } = makeStoryFixture({
      storyIndex: {
        advisories: [
          {
            advisoryId: "adv-warn",
            chapterId: "falling-skies",
            stepIds: ["fs-2"],
            mapId: "woods",
            severity: "Warning",
            category: "PrematureLoot",
            title: "Bring a backpack",
            message: "Make room before looting.",
          },
          {
            advisoryId: "adv-case-fork",
            chapterId: "falling-skies",
            stepIds: ["fs-14", "fs-15"],
            mapId: null,
            severity: "Critical",
            category: "PointOfNoReturn",
            title: "Decide who keeps the armored case",
            message: "Permanent choice.",
          },
        ],
        chapters: [
          {
            chapterId: "falling-skies",
            order: 1,
            name: "Falling Skies",
            description: "Investigate the crash",
            noteCount: 0,
            failPointCount: 1,
            majorEvidenceIds: [],
            imageUrl: "/raidboard/assets/tasks/falling-skies",
            steps: [
              makeStoryStep({
                stepId: "fs-1",
                order: 1,
                chapterId: "falling-skies",
                title: "Locate the fallen plane",
                objectives: [
                  {
                    conditionId: "obj-fs-1",
                    conditionType: "CompletableItem",
                    text: "Listen to the crash recording",
                    hintText: null,
                    targetId: "tape-crash-1",
                    targetName: "Crash Site Recording",
                    requiredCount: 1,
                    isCompletableItem: true,
                    isTape: true,
                    variableGroupId: null,
                    noteId: null,
                    parentId: null,
                    isOptional: true,
                    requiredItems: [],
                    map: null,
                  },
                ],
              }),
              makeStoryStep({
                stepId: "fs-2",
                order: 2,
                chapterId: "falling-skies",
                title: "Check the crash site",
                advisoryIds: ["adv-warn"],
              }),
              makeStoryStep({
                stepId: "fs-14",
                order: 3,
                chapterId: "falling-skies",
                title: "Hand armored case to Prapor",
                isFinisher: true,
                decisionForkId: "fork-case",
                advisoryIds: ["adv-case-fork"],
                failTriggers: [
                  {
                    conditionId: "ft-14",
                    triggerKind: "VariableChoice",
                    sourceStepId: "fs-14",
                    targetId: "fs-15",
                    targetLabel: "Keep the armored case",
                    severity: "BranchCancel",
                    summary: "Cancels if kept.",
                    affectedEndingIds: [],
                    affectedEvidenceIds: [],
                  },
                ],
              }),
              makeStoryStep({
                stepId: "fs-15",
                order: 4,
                chapterId: "falling-skies",
                title: "Keep the armored case",
                isFinisher: true,
                advisoryIds: ["adv-case-fork"],
                failTriggers: [
                  {
                    conditionId: "ft-15",
                    triggerKind: "VariableChoice",
                    sourceStepId: "fs-15",
                    targetId: "fs-14",
                    targetLabel: "Hand armored case to Prapor",
                    severity: "BranchCancel",
                    summary: "Cancels if handed to Prapor.",
                    affectedEndingIds: [],
                    affectedEvidenceIds: [],
                  },
                ],
              }),
            ],
          },
        ],
        tapes: [
          {
            tapeId: "tape-crash-1",
            name: "Crash Site Recording",
            chapterId: "falling-skies",
            chapterName: "Falling Skies",
            stepIds: ["fs-1"],
            isKermanEvidence: false,
            evidenceTier: "Minor",
            hazardSeverity: null,
            hazardNote: null,
            subtitles: [],
          },
        ],
        // Intentionally out-of-order endings to verify deterministic Savior→Fallen→Debtor→Survivor ranking
        endings: [
          {
            endingId: "68a6e8c834a37e244710d516",
            systemName: "EscapedFromTarkovAndSurvived",
            title: "Survivor",
            subtitle: "",
            finaleStepId: "fin-surv",
            consequences: [],
            rewards: [],
          },
          {
            endingId: "68a6028ef4c23ebbbc49da4b",
            systemName: "YouDidntEscapeFromYourself",
            title: "Debtor",
            subtitle: "",
            finaleStepId: "fin-debt",
            consequences: [],
            rewards: [],
          },
          {
            endingId: "68a6e8e4a8d0bee0b5324d96",
            systemName: "EscapedFromTarkovToFallInTheDarkness",
            title: "Fallen",
            subtitle: "",
            finaleStepId: "fin-fall",
            consequences: [],
            rewards: [],
          },
          {
            endingId: "68a6e8f1a7455e5e23099ad8",
            systemName: "EscapedFromTarkovForHumanity",
            title: "Savior",
            subtitle: "",
            finaleStepId: "fin-sav",
            consequences: [],
            rewards: [],
          },
        ],
      },
      storyStatus: {
        chapters: [
          {
            chapterId: "falling-skies",
            status: TaskStatus.Started,
            completedSteps: 1,
            activeSteps: 1,
            failedSteps: 0,
            totalSteps: 4,
          },
        ],
        stepStatuses: {
          "fs-1": {
            stepId: "fs-1",
            status: TaskStatus.Success,
            completedConditionIds: [],
            conditionProgress: {},
          },
          "fs-2": {
            stepId: "fs-2",
            status: TaskStatus.Started,
            completedConditionIds: [],
            conditionProgress: {},
          },
          "fs-14": {
            stepId: "fs-14",
            status: TaskStatus.Locked,
            completedConditionIds: [],
            conditionProgress: {},
          },
          "fs-15": {
            stepId: "fs-15",
            status: TaskStatus.Locked,
            completedConditionIds: [],
            conditionProgress: {},
          },
        },
        endingStates: [
          {
            endingId: "68a6e8c834a37e244710d516",
            systemName: "EscapedFromTarkovAndSurvived",
            state: "Achievable",
            majorEvidenceMargin: 1,
            estimatedRoubleCost: 300_000_000,
            reasons: [],
          },
          {
            endingId: "68a6028ef4c23ebbbc49da4b",
            systemName: "YouDidntEscapeFromYourself",
            state: "Achievable",
            majorEvidenceMargin: 1,
            estimatedRoubleCost: 0,
            reasons: [],
          },
          {
            endingId: "68a6e8e4a8d0bee0b5324d96",
            systemName: "EscapedFromTarkovToFallInTheDarkness",
            state: "Achievable",
            majorEvidenceMargin: 1,
            estimatedRoubleCost: 0,
            reasons: [],
          },
          {
            endingId: "68a6e8f1a7455e5e23099ad8",
            systemName: "EscapedFromTarkovForHumanity",
            state: "Achievable",
            majorEvidenceMargin: 1,
            estimatedRoubleCost: 0,
            reasons: [],
          },
        ],
      },
    });

    const openTapeSpy = vi.spyOn(appStore, "openStoryTape");
    try {
      const chaptersMount = renderWithStore(
        <StoryView storyTab="chapters" selectedChapterId="falling-skies" taskIndex={taskIndex} />,
        { meta, taskIndex, statusMaps, storyIndex, storyStatus, storySpoilerMode: "full" },
        { reset: true }
      );

      // 1. Native chapter banner + consequence tick progress bar (Decision Fork #3A/#3B collapsed to 1 shared tick)
      const heroBanner = chaptersMount.container.querySelector<HTMLElement>(
        ".nrc-story-chapter-hero-bg"
      );
      expect(heroBanner?.style.backgroundImage).toContain("/raidboard/assets/tasks/falling-skies");
      const ticks = chaptersMount.container.querySelectorAll(".nrc-story-hero-tick");
      expect(ticks.length).toBe(3);
      expect(ticks[0]?.className).toContain("is-complete");
      expect(ticks[1]?.className).toContain("is-consequence-warning");
      expect(ticks[2]?.className).toContain("is-consequence-critical");

      // 2. Side-by-side Decision Fork with shared Critical advisory (rendered once, not duplicated) + 3A / 3B badges
      const forkGroup = chaptersMount.container.querySelector(".nrc-story-fork-group");
      expect(forkGroup).not.toBeNull();
      expect(forkGroup?.querySelectorAll(":scope > .nrc-story-warning-banner")).toHaveLength(1);
      const forkNums = Array.from(
        forkGroup?.querySelectorAll(".nrc-story-fork-options .nrc-story-step-num") ?? [],
        (el) => el.textContent?.trim()
      );
      expect(forkNums).toEqual(["#3A", "#3B"]);

      // 3. Icon-only severity markers (no CRITICAL / WARNING text pills inside advisory boxes)
      const advHeads = Array.from(
        chaptersMount.container.querySelectorAll(".nrc-story-warning-head"),
        (el) => el.textContent ?? ""
      );
      expect(advHeads.some((txt) => /\bCRITICAL\b|\bWARNING\b/.test(txt))).toBe(false);
      expect(
        chaptersMount.container.querySelector(".nrc-story-sev-icon.is-critical")
      ).not.toBeNull();
      expect(
        chaptersMount.container.querySelector(".nrc-story-sev-icon.is-warning")
      ).not.toBeNull();

      // 4. Aligned step status glyphs replace per-step TaskStatusBadge pills
      expect(
        chaptersMount.container.querySelectorAll(".nrc-story-step-card .nrc-story-step-glyph")
          .length
      ).toBeGreaterThanOrEqual(4);
      expect(
        chaptersMount.container.querySelectorAll(".nrc-story-step-card .nrc-status-badge")
      ).toHaveLength(0);

      // 5. StoryHeaderBar Major Evidence is an interactive button on Chapters BEFORE switching to Intel & Lore
      expect(
        chaptersMount.container.querySelector("button.nrc-story-telemetry-item.is-interactive")
      ).not.toBeNull();

      // 6. Inline Optional prefix + direct Audio Tape deep-link (expand completed step #1 first)
      const step1 = chaptersMount.container.querySelector('[data-step-id="fs-1"]')!;
      act(() => findButtonByText(step1, /Show/i).click());
      const optBadge = step1.querySelector(".nrc-story-obj-text-line .nrc-story-opt-prefix");
      expect(optBadge?.textContent?.trim()).toBe("Optional");
      const tapeBtn = step1.querySelector<HTMLButtonElement>(".nrc-story-tape-chip");
      expect(tapeBtn).not.toBeNull();
      act(() => tapeBtn?.click());
      expect(openTapeSpy).toHaveBeenCalledWith("tape-crash-1");

      // After navigating to Intel & Lore, redundant Major Evidence pill is omitted from StoryHeaderBar
      // and consolidated into the single Evidence Board header card
      act(() => appStore.setStoryTab("evidence"));
      chaptersMount.rerender(
        <StoryView storyTab="evidence" selectedChapterId="falling-skies" taskIndex={taskIndex} />
      );
      expect(
        chaptersMount.container.querySelector(".nrc-story-header-bar .nrc-story-telemetry-item")
      ).toBeNull();
      expect(
        chaptersMount.container.querySelector(".nrc-story-evidence-header-card")
      ).not.toBeNull();

      // 7. Endings flowchart translates vertical wheel delta into horizontal scrollLeft
      chaptersMount.rerender(
        <StoryView storyTab="endings" selectedChapterId="falling-skies" taskIndex={taskIndex} />
      );
      const viewport = chaptersMount.container.querySelector<HTMLElement>(
        ".nrc-story-flowchart-viewport"
      );
      expect(viewport).not.toBeNull();
      if (viewport) {
        Object.defineProperty(viewport, "scrollWidth", { value: 1200, configurable: true });
        Object.defineProperty(viewport, "clientWidth", { value: 600, configurable: true });
        viewport.scrollLeft = 0;
        act(() => {
          viewport.dispatchEvent(new WheelEvent("wheel", { deltaY: 120, cancelable: true }));
        });
        expect(viewport.scrollLeft).toBeGreaterThan(0);
      }
      chaptersMount.unmount();

      // 8. Overview StorylineSummaryCard drops "1.0" and ranks Savior → Fallen → Debtor → Survivor deterministically
      const summaryAll = renderWithStore(
        <StorylineSummaryCard
          storyIndex={storyIndex}
          storyStatus={storyStatus}
          spoilerMode="full"
          locale="en"
          t={t}
        />,
        { meta, taskIndex, storyIndex, storyStatus },
        { reset: true }
      );
      expect(summaryAll.container.textContent).toContain("Storyline Progress");
      expect(summaryAll.container.textContent).not.toContain("1.0 Storyline Progress");
      expect(
        summaryAll.container.querySelector('[data-testid="overview-story-ending-badge"]')
          ?.textContent
      ).toContain("Savior · Achievable");
      summaryAll.unmount();

      // If Savior becomes LockedOut, deterministic fallback selects Fallen (not Survivor/Debtor)
      const saviorLockedStatus: StoryStatusResponseDto = {
        ...storyStatus,
        endingStates: storyStatus.endingStates.map((e) =>
          e.endingId === "68a6e8f1a7455e5e23099ad8" ? { ...e, state: "LockedOut" as const } : e
        ),
      };
      const summaryFallen = renderWithStore(
        <StorylineSummaryCard
          storyIndex={storyIndex}
          storyStatus={saviorLockedStatus}
          spoilerMode="full"
          locale="en"
          t={t}
        />,
        { meta, taskIndex, storyIndex, storyStatus: saviorLockedStatus },
        { reset: true }
      );
      expect(
        summaryFallen.container.querySelector('[data-testid="overview-story-ending-badge"]')
          ?.textContent
      ).toContain("Fallen · Achievable");
      summaryFallen.unmount();
    } finally {
      openTapeSpy.mockRestore();
    }
  });

  it("cleans up completed chapter progress bars, auto-collapses closed/failed steps, and suppresses resolved decision-fork banners", () => {
    const { built: taskIndex, meta } = makeTestIndex([]);
    const base = makeStoryFixture();
    const storyIndex: StoryIndexResponseDto = {
      ...base.storyIndex,
      storyIndexVersion: "completed-cleanup-1",
      chapters: [
        {
          chapterId: "ch-clean",
          order: 0,
          name: "Falling Skies",
          description: "Completed chapter with resolved fork and skipped optional",
          steps: [
            makeStoryStep({
              stepId: "s-1",
              chapterId: "ch-clean",
              order: 0,
              title: "Step 1",
            }),
            makeStoryStep({
              stepId: "s-opt",
              chapterId: "ch-clean",
              order: 1,
              title: "Missed Optional Clue",
              isOptional: true,
              failTriggers: [
                {
                  conditionId: "ft-opt",
                  triggerKind: "QuestCompleted",
                  sourceStepId: "s-opt",
                  targetId: "s-1",
                  targetLabel: "Step 1",
                  severity: "BranchCancel",
                  summary: "Completing Step 1 closes this step.",
                  affectedEndingIds: [],
                  affectedEvidenceIds: [],
                },
              ],
              advisoryIds: ["adv-opt"],
            }),
            makeStoryStep({
              stepId: "s-fork-a",
              chapterId: "ch-clean",
              order: 2,
              title: "Give Case to Prapor",
              isFinisher: true,
              decisionForkId: "fork-case",
              failTriggers: [
                {
                  conditionId: "ft-fa",
                  triggerKind: "QuestCompleted",
                  sourceStepId: "s-fork-a",
                  targetId: "s-fork-b",
                  targetLabel: "Keep Case for Yourself",
                  severity: "BranchCancel",
                  summary: "Choosing the alternate option closes this branch.",
                  affectedEndingIds: [],
                  affectedEvidenceIds: [],
                },
              ],
              advisoryIds: ["adv-fork"],
            }),
            makeStoryStep({
              stepId: "s-fork-b",
              chapterId: "ch-clean",
              order: 3,
              title: "Keep Case for Yourself",
              isFinisher: true,
              decisionForkId: "fork-case",
              failTriggers: [
                {
                  conditionId: "ft-fb",
                  triggerKind: "QuestCompleted",
                  sourceStepId: "s-fork-b",
                  targetId: "s-fork-a",
                  targetLabel: "Give Case to Prapor",
                  severity: "BranchCancel",
                  summary: "Choosing the alternate option closes this branch.",
                  affectedEndingIds: [],
                  affectedEvidenceIds: [],
                },
              ],
              advisoryIds: ["adv-fork"],
            }),
          ],
          noteCount: 0,
          failPointCount: 1,
          majorEvidenceIds: [],
          imageUrl: null,
        },
      ],
      advisories: [
        {
          advisoryId: "adv-opt",
          chapterId: "ch-clean",
          severity: "Warning",
          category: "PointOfNoReturn",
          title: "Collect clue first",
          message: "Finish before continuing.",
          stepIds: ["s-opt"],
          mapId: null,
        },
        {
          advisoryId: "adv-fork",
          chapterId: "ch-clean",
          severity: "Critical",
          category: "PointOfNoReturn",
          title: "Decide who keeps the armored case",
          message: "Permanent choice.",
          stepIds: ["s-fork-a", "s-fork-b"],
          mapId: null,
        },
      ],
    };

    const storyStatus: StoryStatusResponseDto = {
      ...base.storyStatus,
      storyIndexVersion: "completed-cleanup-1",
      storyStatusVersion: "completed-cleanup-st-1",
      armoredCaseChoice: "KeptForSelf",
      chapters: [
        {
          chapterId: "ch-clean",
          status: TaskStatus.Success,
          completedSteps: 2,
          activeSteps: 0,
          failedSteps: 2,
          totalSteps: 4,
        },
      ],
      stepStatuses: {
        "s-1": {
          stepId: "s-1",
          status: TaskStatus.Success,
          completedConditionIds: [],
          conditionProgress: {},
        },
        "s-opt": {
          stepId: "s-opt",
          status: TaskStatus.Fail,
          completedConditionIds: [],
          conditionProgress: {},
        },
        "s-fork-a": {
          stepId: "s-fork-a",
          status: TaskStatus.Fail,
          completedConditionIds: [],
          conditionProgress: {},
        },
        "s-fork-b": {
          stepId: "s-fork-b",
          status: TaskStatus.Success,
          completedConditionIds: [],
          conditionProgress: {},
        },
      },
      activeHazards: [],
    };

    const { container, unmount } = renderWithStore(
      <StoryView storyTab="chapters" selectedChapterId="ch-clean" taskIndex={taskIndex} />,
      { meta, taskIndex, storyIndex, storyStatus },
      { reset: true }
    );

    // Chapter rail excludes unchosen fork branch (2 done + 1 missed optional = 2/3) and fills tail with .is-skipped
    const railItem = container.querySelector(".nrc-story-chapter-item");
    expect(railItem?.querySelector(".nrc-story-chapter-item-meta")?.textContent?.trim()).toBe(
      "2/3"
    );
    expect(railItem?.querySelector(".nrc-progress-fill.is-skipped")).not.toBeNull();

    // Failed optional step & unchosen fork sibling auto-collapse with Show toggle
    const optCard = container.querySelector('[data-step-id="s-opt"]');
    const forkACard = container.querySelector('[data-step-id="s-fork-a"]');
    expect(optCard?.classList.contains("is-collapsed-complete")).toBe(true);
    expect(forkACard?.classList.contains("is-collapsed-complete")).toBe(true);

    // Resolved decision fork hides the red "Decide who keeps the armored case" prompt
    const forkGroup = container.querySelector(".nrc-story-fork-group");
    expect(forkGroup?.classList.contains("is-resolved")).toBe(true);
    expect(forkGroup?.textContent).not.toContain("Decide who keeps the armored case");

    // Expanding the failed optional step or unchosen fork sibling suppresses future-tense Watch Out banners
    act(() => findButtonByText(optCard!, /Show/i).click());
    expect(container.querySelector('[data-step-id="s-opt"]')?.textContent).not.toContain(
      "Collect clue first"
    );
    act(() => findButtonByText(forkACard!, /Show/i).click());
    expect(container.querySelector('[data-step-id="s-fork-a"]')?.textContent).not.toContain(
      "Choosing the alternate option closes this branch."
    );
    unmount();
  });
});
