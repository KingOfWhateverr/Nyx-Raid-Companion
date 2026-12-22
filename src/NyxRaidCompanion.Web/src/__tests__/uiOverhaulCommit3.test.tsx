// @vitest-environment happy-dom

import { render } from "preact";
import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import {
  buildStoryFlowchartLayout,
  STORY_ENDING_NODE_HEIGHT,
  STORY_ENDING_NODE_WIDTH,
  STORY_FORK_NODE_HEIGHT,
  STORY_FORK_NODE_WIDTH,
} from "../domain/storyDagLayout";
import { buildTaskIndex } from "../domain/taskIndex";
import type {
  RaidBoardMetaDto,
  StoryAdvisoryCategory,
  StoryIndexResponseDto,
  StoryStatusResponseDto,
  TaskTreeIndexResponseDto,
} from "../types/api";
import { TaskStatus } from "../types/api";
import { StoryChaptersTab } from "../views/story/StoryChaptersTab";
import { StoryEndingsTab } from "../views/story/StoryEndingsTab";
import { StoryEvidenceTab } from "../views/story/StoryEvidenceTab";
import { StoryHeaderBar } from "../views/story/StoryHeaderBar";
import { StoryTapesTab } from "../views/story/StoryTapesTab";
import { StoryWatchlistTab } from "../views/story/StoryWatchlistTab";

const PRAPOR_ID = "54cb50c76803fa8b248b4571";
const PLAYER_TRADER_ID = "67f7af56c117b6140af2a607";

function makeCommit3Fixtures(): {
  storyIndex: StoryIndexResponseDto;
  storyStatus: StoryStatusResponseDto;
  taskIndex: ReturnType<typeof buildTaskIndex>;
} {
  const meta: RaidBoardMetaDto = {
    modVersion: "2.0.0",
    indexVersion: "idx-c3-1",
    indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
    collectorTaskId: "collector-1",
    localeCode: "en",
    traders: [{ traderId: PRAPOR_ID, name: "Prapor", slug: "prapor", order: 1 }],
    maps: [
      { mapId: "woods", name: "Woods", order: 1, isSynthetic: false },
      { mapId: "bigmap", name: "Customs", order: 2, isSynthetic: false },
    ],
    specialItemTpls: [],
  };
  const tree: TaskTreeIndexResponseDto = {
    apiVersion: "2.0.0",
    indexVersion: "idx-c3-1",
    generatedAtUtc: "2026-12-22T00:00:00Z",
    buildDurationMs: 1,
    stats: { traderCount: 1, taskCount: 0, leafCount: 0, unresolvedLeafCount: 0 },
    traders: [],
  };
  const taskIndex = buildTaskIndex(tree, meta);

  const storyIndex: StoryIndexResponseDto = {
    apiVersion: "2.0.0",
    storyIndexVersion: "story-c3-1",
    locale: "en",
    generatedAtUtc: "2026-12-22T00:00:00Z",
    chapters: [
      {
        chapterId: "tour",
        order: 0,
        name: "Tour",
        description: "Opening chapter.",
        noteCount: 0,
        failPointCount: 1,
        majorEvidenceIds: ["var_m1"],
        steps: [
          {
            stepId: "step-tour-0",
            order: 0,
            chapterId: "tour",
            traderId: PLAYER_TRADER_ID,
            traderName: "trader_player",
            map: { id: "woods", name: "Woods", source: "LocationId" },
            isFinisher: false,
            isHidden: false,
            isOptional: false,
            title: "Retrieve the Armored Case from Crash Site",
            objectives: [
              {
                conditionId: "cond-zero",
                conditionType: "Exploration",
                text: "Inspect the crash perimeter",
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
                conditionId: "cond-one",
                conditionType: "Exploration",
                text: "Recover flight recorder",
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
                conditionId: "cond-multi",
                conditionType: "Elimination",
                text: "Secure 3 signal beacons",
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
            startRequirements: [],
            failTriggers: [
              {
                conditionId: "ft-lockout",
                triggerKind: "VariableChoice",
                severity: "EndingLockout",
                sourceStepId: "step-tour-0",
                targetId: null,
                targetLabel: null,
                summary: "Handing over the case locks out the Savior ending.",
                affectedEndingIds: ["savior"],
                affectedEvidenceIds: [],
              },
              {
                conditionId: "ft-evidence",
                triggerKind: "SideTaskConflict",
                severity: "EvidenceLoss",
                sourceStepId: "step-tour-0",
                targetId: null,
                targetLabel: null,
                summary: "Loses one major evidence item.",
                affectedEndingIds: [],
                affectedEvidenceIds: ["var_m1"],
              },
              {
                conditionId: "ft-reset",
                triggerKind: "RaidExitFail",
                severity: "ResetAttempt",
                sourceStepId: "step-tour-0",
                targetId: null,
                targetLabel: null,
                summary: "Dying resets the attempt.",
                affectedEndingIds: [],
                affectedEvidenceIds: [],
              },
              {
                conditionId: "ft-cancel",
                triggerKind: "QuestFailed",
                severity: "BranchCancel",
                sourceStepId: "step-tour-0",
                targetId: null,
                targetLabel: null,
                summary: "Cancels the active sub-branch.",
                affectedEndingIds: [],
                affectedEvidenceIds: [],
              },
            ],
            notes: [],
            decisionForkId: "fork-1",
            advisoryIds: [],
          },
          {
            stepId: "step-tour-1",
            order: 1,
            chapterId: "tour",
            traderId: PRAPOR_ID,
            traderName: "",
            map: null,
            isFinisher: true,
            isHidden: false,
            isOptional: false,
            title: "Report Back to Base",
            objectives: [],
            startRequirements: [],
            failTriggers: [],
            notes: [],
            decisionForkId: null,
            advisoryIds: [],
          },
        ],
      },
      {
        chapterId: "falling-skies",
        order: 1,
        name: "Falling Skies",
        description: "Second chapter.",
        noteCount: 0,
        failPointCount: 0,
        majorEvidenceIds: [],
        steps: [],
      },
    ],
    endings: [
      {
        endingId: "savior",
        systemName: "Savior",
        title: "Savior",
        subtitle: "Expose TerraGroup globally",
        finaleStepId: "step-tour-1",
        consequences: ["TerraGroup secrets exposed to the world."],
        rewards: [{ type: "Experience", label: "250,000 XP", amount: 250000 }],
      },
      {
        endingId: "survivor",
        systemName: "Survivor",
        title: "Survivor",
        subtitle: "Pay for maritime extraction",
        finaleStepId: "step-tour-1",
        consequences: ["Escaped Norvinsk via private vessel."],
        rewards: [{ type: "Item", label: "Golden Dogtag", amount: 1 }],
      },
      {
        endingId: "debtor",
        systemName: "Debtor",
        title: "Debtor",
        subtitle: "Indebted to the syndicate",
        finaleStepId: "step-tour-1",
        consequences: ["Bound to Fence and BTR Driver."],
        rewards: [],
      },
      {
        endingId: "fallen",
        systemName: "Fallen",
        title: "Fallen",
        subtitle: "Sealed inside Tarkov",
        finaleStepId: "step-tour-1",
        consequences: ["Left behind when quarantine closes."],
        rewards: [],
      },
    ],
    evidenceCatalog: {
      majorGroupId: "grp-major",
      majorRequiredCount: 8,
      minorGroupId: "grp-minor",
      majorItems: Array.from({ length: 9 }, (_, i) => ({
        variableId: `var_m${i + 1}`,
        itemTpl: `tpl_m${i + 1}`,
        name: `Major Evidence ${i + 1}`,
        tier: "Major",
        isTape: i === 0,
        chapterId: "tour",
        chapterName: "Tour",
        sourceStepId: i === 0 ? "step-tour-0" : null,
        missableWarning: i === 0 ? "Finish this step before its branch closes." : null,
      })),
      minorItems: Array.from({ length: 4 }, (_, i) => ({
        variableId: `var_min${i + 1}`,
        itemTpl: `tpl_min${i + 1}`,
        name: `Minor Note ${i + 1}`,
        tier: "Minor",
        isTape: false,
        chapterId: "tour",
        chapterName: "Tour",
        sourceStepId: null,
        missableWarning: null,
      })),
    },
    tapes: [
      {
        tapeId: "tape-1",
        name: "Black Box Tape",
        chapterId: "tour",
        chapterName: "Tour",
        stepIds: ["step-tour-0"],
        isKermanEvidence: true,
        evidenceTier: "Major",
        hazardSeverity: null,
        hazardNote: null,
        subtitles: [
          { id: "s1", start: 4, end: 10, text: "Mayday on channel 9." },
          { id: "s2", start: 65, end: 72, text: "Crash site coordinates confirmed." },
        ],
      },
      {
        tapeId: "tape-2",
        name: "Repeater Log",
        chapterId: "tour",
        chapterName: "Tour",
        stepIds: ["step-tour-1"],
        isKermanEvidence: false,
        evidenceTier: null,
        hazardSeverity: null,
        hazardNote: null,
        subtitles: [],
      },
    ],
    decisionForks: [
      {
        forkId: "fork-1",
        chapterId: "tour",
        stepId: "step-tour-0",
        traderId: PRAPOR_ID,
        traderName: "Prapor",
        title: "Retrieve the Armored Case from the Crash Site",
        isPointOfNoReturn: true,
        options: [
          {
            optionId: "opt-keep",
            label: "Keep the Armored Case for Mr. Kerman",
            confirmationText: null,
            variableId: "var_case",
            variableValue: 2,
            outcomeSummary: "Keeps Savior route open",
            leadsToEndingIds: ["savior", "survivor", "debtor", "fallen"],
            locksOutEndingIds: [],
          },
          {
            optionId: "opt-give",
            label: "Hand Over the Armored Case to Prapor",
            confirmationText: null,
            variableId: "var_case",
            variableValue: 1,
            outcomeSummary: "Locks out Savior",
            leadsToEndingIds: ["survivor", "debtor", "fallen"],
            locksOutEndingIds: ["savior"],
          },
        ],
      },
      {
        forkId: "fork-2",
        chapterId: "falling-skies",
        stepId: "step-tour-1",
        traderId: PRAPOR_ID,
        traderName: "Mr. Kerman",
        title: "Decide Whether to Cooperate With Mr. Kerman",
        isPointOfNoReturn: true,
        options: [
          {
            optionId: "opt-accept",
            label: "Accept Kerman Evidence Hunt",
            confirmationText: null,
            variableId: "var_kerman",
            variableValue: 1,
            outcomeSummary: "Continue toward Savior",
            leadsToEndingIds: ["savior", "debtor", "fallen"],
            locksOutEndingIds: ["survivor"],
          },
          {
            optionId: "opt-refuse",
            label: "Refuse Kerman and Go Independent",
            confirmationText: null,
            variableId: "var_kerman",
            variableValue: 2,
            outcomeSummary: "Commits to Survivor",
            leadsToEndingIds: ["survivor"],
            locksOutEndingIds: ["savior", "debtor", "fallen"],
          },
        ],
      },
    ],
    sideTaskImpacts: [],
    traderUnlocks: [],
    locationUnlocks: [],
    advisories: [],
  };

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

  const storyStatus: StoryStatusResponseDto = {
    apiVersion: "2.0.0",
    storyIndexVersion: "story-c3-1",
    storyStatusVersion: "st-c3-1",
    profileId: "pmc-c3",
    unchanged: false,
    chapters: [
      {
        chapterId: "tour",
        status: TaskStatus.Started,
        completedSteps: 0,
        activeSteps: 1,
        failedSteps: 0,
        totalSteps: 2,
      },
    ],
    stepStatuses: {
      "step-tour-0": {
        stepId: "step-tour-0",
        status: TaskStatus.Started,
        completedConditionIds: [],
        conditionProgress: {
          "cond-zero": { current: 0, target: 0 },
          "cond-one": { current: 0, target: 1 },
          "cond-multi": { current: 1, target: 3 },
        },
      },
    },
    variables: {},
    completableItems: {},
    unlockedNoteIds: [],
    unlockedLocations: ["woods"],
    endingStates: [
      {
        endingId: "savior",
        systemName: "Savior",
        state: "Achievable",
        reasons: ["Armored Case choice pending"],
        estimatedRoubleCost: null,
        majorEvidenceMargin: 1,
      },
      {
        endingId: "survivor",
        systemName: "Survivor",
        state: "Achievable",
        reasons: ["All routes still open"],
        estimatedRoubleCost: 500000000,
        majorEvidenceMargin: null,
      },
      {
        endingId: "debtor",
        systemName: "Debtor",
        state: "Achievable",
        reasons: [],
        estimatedRoubleCost: null,
        majorEvidenceMargin: null,
      },
      {
        endingId: "fallen",
        systemName: "Fallen",
        state: "Achievable",
        reasons: [],
        estimatedRoubleCost: null,
        majorEvidenceMargin: null,
      },
    ],
    evidenceStates: {},
    tapeStates: { "tape-1": "Listened" },
    activeHazards: allCategories.map((category, idx) => ({
      hazardId: `haz-${idx}`,
      severity: idx === 0 ? "Critical" : "Warning",
      category,
      chapterId: "tour",
      chapterName: "Tour",
      stepId: "step-tour-0",
      mapId: "woods",
      relatedSideTaskId: null,
      title: `Hazard ${idx + 1}`,
      message: `Advisory message ${idx + 1}`,
    })),
    majorEvidenceDelivered: 0,
    majorEvidenceLost: 0,
    majorEvidenceRequired: 8,
    minorEvidenceDelivered: 0,
    armoredCaseChoice: "KeptForSelf",
    intelCenterLevel: 1,
    fenceStanding: 0,
    btrStanding: 0,
  };

  return { storyIndex, storyStatus, taskIndex };
}

describe("Commit 3 — Storyline Flowchart, Spoiler Curtain, Chapters, Evidence, Tapes & Watchlist", () => {
  let mountEl: HTMLDivElement;

  beforeEach(() => {
    mountEl = document.createElement("div");
    document.body.appendChild(mountEl);
  });

  afterEach(() => {
    render(null, mountEl);
    mountEl.remove();
  });

  it("1. storyDagLayout widens nodes, reserves edge label bounds, and produces zero overlaps or canvas clipping", () => {
    const { storyIndex, storyStatus } = makeCommit3Fixtures();
    const layout = buildStoryFlowchartLayout(storyIndex, storyStatus);

    expect(STORY_FORK_NODE_WIDTH).toBe(276);
    expect(STORY_FORK_NODE_HEIGHT).toBe(96);
    expect(STORY_ENDING_NODE_WIDTH).toBe(248);
    expect(STORY_ENDING_NODE_HEIGHT).toBe(82);

    // Every node stays inside [0, width] x [0, height]
    for (const node of layout.nodes) {
      expect(node.x).toBeGreaterThanOrEqual(0);
      expect(node.y).toBeGreaterThanOrEqual(0);
      expect(node.x + node.width).toBeLessThanOrEqual(layout.width);
      expect(node.y + node.height).toBeLessThanOrEqual(layout.height);
    }

    // Every edge label stays inside [0, width] x [0, height] and never overlaps any node
    for (const edge of layout.edges) {
      const left = edge.labelPoint.x - edge.labelWidth / 2;
      const right = edge.labelPoint.x + edge.labelWidth / 2;
      const top = edge.labelPoint.y - edge.labelHeight / 2;
      const bottom = edge.labelPoint.y + edge.labelHeight / 2;

      expect(left).toBeGreaterThanOrEqual(0);
      expect(top).toBeGreaterThanOrEqual(0);
      expect(right).toBeLessThanOrEqual(layout.width);
      expect(bottom).toBeLessThanOrEqual(layout.height);

      for (const node of layout.nodes) {
        const overlapsX = right > node.x && left < node.x + node.width;
        const overlapsY = bottom > node.y && top < node.y + node.height;
        expect(overlapsX && overlapsY).toBe(false);
      }
    }

    // No two edge labels overlap each other
    for (let i = 0; i < layout.edges.length; i++) {
      for (let j = i + 1; j < layout.edges.length; j++) {
        const a = layout.edges[i];
        const b = layout.edges[j];
        const overlapsX =
          a.labelPoint.x + a.labelWidth / 2 > b.labelPoint.x - b.labelWidth / 2 &&
          a.labelPoint.x - a.labelWidth / 2 < b.labelPoint.x + b.labelWidth / 2;
        const overlapsY =
          a.labelPoint.y + a.labelHeight / 2 > b.labelPoint.y - b.labelHeight / 2 &&
          a.labelPoint.y - a.labelHeight / 2 < b.labelPoint.y + b.labelHeight / 2;
        expect(overlapsX && overlapsY).toBe(false);
      }
    }
  });

  it("2. StoryEndingsTab hides rewards & consequences behind a single spoiler curtain in Progressive Safe Mode and reveals both on click", async () => {
    const { storyIndex, storyStatus } = makeCommit3Fixtures();
    await act(async () => {
      render(
        <StoryEndingsTab
          storyIndex={storyIndex}
          storyStatus={storyStatus}
          spoilerMode="progressive"
        />,
        mountEl
      );
    });

    const saviorCard = mountEl.querySelector('[data-ending-id="savior"]');
    expect(saviorCard).not.toBeNull();
    // Both rewards AND consequences are concealed behind the curtain
    expect(saviorCard?.querySelector(".nrc-story-spoiler-curtain")).not.toBeNull();
    expect(saviorCard?.textContent).not.toContain("250,000 XP");
    expect(saviorCard?.textContent).not.toContain("TerraGroup secrets exposed");
    expect(saviorCard?.textContent).toContain("Rewards and consequences hidden");

    // Clicking reveal exposes both rewards and consequences cleanly
    const revealBtn = saviorCard?.querySelector<HTMLButtonElement>(
      ".nrc-story-spoiler-curtain button"
    );
    expect(revealBtn).not.toBeNull();
    await act(async () => {
      revealBtn?.click();
    });
    expect(saviorCard?.querySelector(".nrc-story-spoiler-curtain")).toBeNull();
    expect(saviorCard?.textContent).toContain("250,000 XP");
    expect(saviorCard?.textContent).toContain("TerraGroup secrets exposed");

    // Flowchart renders edge labels AFTER nodes in DOM order and puts PONR in node footer
    const stageChildren = Array.from(
      mountEl.querySelector(".nrc-story-flowchart-stage")?.children ?? []
    );
    const lastNodeIdx = stageChildren.reduce(
      (acc, el, i) => (el.classList.contains("nrc-story-dag-node") ? i : acc),
      -1
    );
    const firstLabelIdx = stageChildren.findIndex((el) =>
      el.classList.contains("nrc-story-dag-edge-label")
    );
    expect(lastNodeIdx).toBeGreaterThan(-1);
    expect(firstLabelIdx).toBeGreaterThan(lastNodeIdx);
    expect(mountEl.querySelector(".nrc-story-dag-node-top .nrc-story-ponr-inline")).toBeNull();
    expect(
      mountEl.querySelector(".nrc-story-dag-node-footer .nrc-story-ponr-inline")
    ).not.toBeNull();
  });

  it("3. StoryHeaderBar omits duplicate Achievable ending pills and duplicate hazard button", async () => {
    const { storyIndex, storyStatus } = makeCommit3Fixtures();
    await act(async () => {
      render(
        <StoryHeaderBar
          storyIndex={storyIndex}
          storyStatus={storyStatus}
          spoilerMode="progressive"
        />,
        mountEl
      );
    });

    expect(mountEl.querySelectorAll(".nrc-story-ending-pill")).toHaveLength(0);
    expect(mountEl.textContent).not.toContain("Active Hazards");
    expect(mountEl.textContent).toContain("Tour");
    expect(mountEl.textContent).toContain("Major Evidence: 0/8");
    expect(mountEl.textContent).toContain("Armored Case: Kept");
  });

  it("4. StoryChaptersTab renders 1-based numbering, omits 0/0 & 0/1 progress, omits trader_player/empty trader, and localizes FailTrigger.severity", async () => {
    const { storyIndex, storyStatus, taskIndex } = makeCommit3Fixtures();
    await act(async () => {
      render(
        <StoryChaptersTab
          storyIndex={storyIndex}
          storyStatus={storyStatus}
          taskIndex={taskIndex}
          selectedChapterId="tour"
          spoilerMode="progressive"
        />,
        mountEl
      );
    });

    // 1-based chapter orders (01, 02 — never 00)
    const chapterOrders = Array.from(mountEl.querySelectorAll(".nrc-story-chapter-order")).map(
      (el) => el.textContent?.trim()
    );
    expect(chapterOrders).toEqual(["01", "02"]);

    // 1-based step orders (#1, #2 — never #0)
    const stepNums = Array.from(mountEl.querySelectorAll(".nrc-story-step-num")).map((el) =>
      el.textContent?.trim()
    );
    expect(stepNums).toEqual(["#1", "#2"]);

    // Progress counters: 1/3 rendered, 0/0 and 0/1 omitted inside objectives list
    const objListText = mountEl.querySelector(".nrc-story-obj-list")?.textContent ?? "";
    const progressBadges = Array.from(mountEl.querySelectorAll(".nrc-story-obj-progress")).map(
      (el) => el.textContent?.trim()
    );
    expect(progressBadges).toEqual(["1/3"]);
    expect(objListText).not.toContain("0/0");
    expect(objListText).not.toContain("0/1");

    // Empty and trader_player trader tags omitted
    expect(mountEl.querySelectorAll(".nrc-story-step-trader")).toHaveLength(0);
    expect(mountEl.textContent).not.toContain("trader_player");

    // FailTrigger.severity localized (never raw PascalCase enum tokens)
    expect(mountEl.textContent).toContain("Ending Lockout");
    expect(mountEl.textContent).toContain("Evidence Loss");
    expect(mountEl.textContent).toContain("Attempt Reset");
    expect(mountEl.textContent).toContain("Branch Canceled");
    expect(mountEl.textContent).not.toContain("EndingLockout");
    expect(mountEl.textContent).not.toContain("EvidenceLoss");
    expect(mountEl.textContent).not.toContain("ResetAttempt");
    expect(mountEl.textContent).not.toContain("BranchCancel");
  });

  it("5. StoryWatchlistTab renders localized category labels for all advisory categories", async () => {
    const { storyStatus, taskIndex } = makeCommit3Fixtures();
    await act(async () => {
      render(<StoryWatchlistTab storyStatus={storyStatus} taskIndex={taskIndex} />, mountEl);
    });

    expect(mountEl.textContent).toContain("Side-Task Lockout");
    expect(mountEl.textContent).toContain("Playback Order");
    expect(mountEl.textContent).toContain("No Scav Kills");
    expect(mountEl.textContent).toContain("No-Death Streak");
    expect(mountEl.textContent).toContain("Premature Loot");
    expect(mountEl.textContent).toContain("Point of No Return");
    expect(mountEl.textContent).toContain("Terminal Reset");
    expect(mountEl.textContent).toContain("Inventory Space");

    expect(mountEl.textContent).not.toContain("SideTaskLockout");
    expect(mountEl.textContent).not.toContain("TapeOrder");
    expect(mountEl.textContent).not.toContain("NoScavKill");
    expect(mountEl.textContent).not.toContain("NoDeathStreak");
    expect(mountEl.textContent).not.toContain("PrematureLoot");
    expect(mountEl.textContent).not.toContain("PointOfNoReturn");
    expect(mountEl.textContent).not.toContain("TerminalReset");
    expect(mountEl.textContent).not.toContain("InventorySpace");
  });

  it("6. StoryEvidenceTab switches cleanly between Major, Minor, and All tiers and resolves missable step titles", async () => {
    const { storyIndex, storyStatus } = makeCommit3Fixtures();
    await act(async () => {
      render(<StoryEvidenceTab storyIndex={storyIndex} storyStatus={storyStatus} />, mountEl);
    });

    // Default: Major tier (9 cards) with resolved source step title instead of generic boilerplate
    expect(mountEl.querySelectorAll(".nrc-story-evidence-card")).toHaveLength(9);
    expect(mountEl.querySelectorAll(".nrc-story-minor-row")).toHaveLength(0);
    expect(mountEl.textContent).toContain(
      "Complete before branch closes: Retrieve the Armored Case from Crash Site"
    );
    expect(mountEl.textContent).not.toContain("Finish this step before its branch closes.");

    // Switch to Minor tier
    const minorBtn = Array.from(mountEl.querySelectorAll<HTMLButtonElement>("button")).find(
      (b) => b.textContent?.trim() === "Minor (4)"
    );
    expect(minorBtn).toBeDefined();
    await act(async () => {
      minorBtn?.click();
    });
    expect(mountEl.querySelectorAll(".nrc-story-evidence-card")).toHaveLength(0);
    expect(mountEl.querySelectorAll(".nrc-story-minor-row")).toHaveLength(4);

    // Switch to All tier
    const allBtn = Array.from(mountEl.querySelectorAll<HTMLButtonElement>("button")).find(
      (b) => b.textContent?.trim() === "All (13)"
    );
    expect(allBtn).toBeDefined();
    await act(async () => {
      allBtn?.click();
    });
    expect(mountEl.querySelectorAll(".nrc-story-evidence-card")).toHaveLength(9);
    expect(mountEl.querySelectorAll(".nrc-story-minor-row")).toHaveLength(4);
  });

  it("7. StoryTapesTab expands a tape card to full width when transcript is opened", async () => {
    const { storyIndex, storyStatus } = makeCommit3Fixtures();
    await act(async () => {
      render(
        <StoryTapesTab
          storyIndex={storyIndex}
          storyStatus={storyStatus}
          spoilerMode="progressive"
        />,
        mountEl
      );
    });

    const tapeCard = mountEl.querySelector('[data-tape-id="tape-1"]');
    expect(tapeCard?.classList.contains("is-expanded")).toBe(false);

    const toggleBtn = tapeCard?.querySelector<HTMLButtonElement>(
      ".nrc-story-transcript-wrap button"
    );
    expect(toggleBtn).not.toBeNull();
    await act(async () => {
      toggleBtn?.click();
    });

    expect(tapeCard?.classList.contains("is-expanded")).toBe(true);
    expect(tapeCard?.textContent).toContain("01:05");
  });
});
