// @vitest-environment happy-dom

import { render } from "preact";
import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { RaidPrepPanel } from "../components/RaidPrepPanel";
import { TaskDetailContent } from "../components/TaskDetailContent";
import { buildLiveStatusMaps, buildTaskIndex } from "../domain/taskIndex";
import { appStore } from "../state/store";
import type {
  RaidBoardMetaDto,
  StoryIndexResponseDto,
  StoryStatusResponseDto,
  TaskBranchDto,
  TaskStatusTraderInfoDto,
  TaskTreeIndexResponseDto,
} from "../types/api";
import { TaskStatus } from "../types/api";
import { ByTraderView } from "../views/ByTraderView";
import { DashboardView } from "../views/DashboardView";

const PRAPOR_ID = "54cb50c76803fa8b248b4571";
const THERAPIST_ID = "54cb57776803fa99248b456e";
const PLAYER_TRADER_ID = "67f7af56c117b6140af2a607";

function patchStoreState(patch: Partial<ReturnType<typeof appStore.getState>>): void {
  const internal = appStore as unknown as {
    setState: (p: Partial<ReturnType<typeof appStore.getState>>) => void;
  };
  internal.setState(patch);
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

function makeFixtures() {
  const meta: RaidBoardMetaDto = {
    modVersion: "2.0.0",
    indexVersion: "idx-c4-1",
    indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
    collectorTaskId: "collector-1",
    localeCode: "en",
    pmcLevelCumulativeXp: [0, 1000, 4000],
    traders: [
      { traderId: PRAPOR_ID, name: "Prapor", slug: "prapor", order: 1 },
      { traderId: THERAPIST_ID, name: "Therapist", slug: "therapist", order: 2 },
    ],
    maps: [
      { mapId: "bigmap", name: "Customs", order: 1, isSynthetic: false },
      { mapId: "sandbox", name: "Ground Zero", order: 2, isSynthetic: false },
    ],
    specialItemTpls: [],
  };

  const lockedStoryGatedTask = makeTask({
    taskId: "task-story-gated",
    title: "Debut",
    traderId: PRAPOR_ID,
    minLevel: 2,
    chainName: "Opening Line",
    startRequirements: [
      {
        kind: "UnlockRequirement",
        label: "Further story progress required",
      },
      {
        kind: "UnlockRequirement",
        label: "Complete Tour or Escape",
        availableAfterSecondsMin: 7200,
      },
    ],
  });

  const therapistTask = makeTask({
    taskId: "task-therapist-1",
    title: "Shortage",
    traderId: THERAPIST_ID,
    minLevel: 1,
  });

  const tree: TaskTreeIndexResponseDto = {
    apiVersion: "2.0.0",
    indexVersion: "idx-c4-1",
    generatedAtUtc: "2026-12-22T00:00:00Z",
    buildDurationMs: 5,
    stats: { traderCount: 2, taskCount: 2, leafCount: 0, unresolvedLeafCount: 0 },
    traders: [
      { traderId: PRAPOR_ID, name: "Prapor", tasks: [lockedStoryGatedTask] },
      { traderId: THERAPIST_ID, name: "Therapist", tasks: [therapistTask] },
    ],
  };

  const taskIndex = buildTaskIndex(tree, meta);
  const statusMaps = buildLiveStatusMaps([
    {
      taskId: "task-story-gated",
      status: TaskStatus.Locked,
      completedConditionIds: [],
      objectives: [],
    },
    {
      taskId: "task-therapist-1",
      status: TaskStatus.Locked,
      completedConditionIds: [],
      objectives: [],
    },
  ]);

  const traderStatusById = new Map<string, TaskStatusTraderInfoDto>([
    [
      PRAPOR_ID,
      {
        traderId: PRAPOR_ID,
        loyaltyLevel: 1,
        salesSum: 0,
        standing: 0,
        nextResupply: 0,
        unlocked: false,
        disabled: false,
      },
    ],
    [
      THERAPIST_ID,
      {
        traderId: THERAPIST_ID,
        loyaltyLevel: 1,
        salesSum: 0,
        standing: 0,
        nextResupply: 0,
        unlocked: false,
        disabled: false,
      },
    ],
  ]);

  const storyIndex: StoryIndexResponseDto = {
    apiVersion: "2.0.0",
    storyIndexVersion: "story-c4-1",
    locale: "en",
    generatedAtUtc: "2026-12-22T00:00:00Z",
    chapters: [
      {
        chapterId: "tour",
        order: 1,
        name: "Tour",
        description: "Survive Ground Zero and contact the traders.",
        noteCount: 0,
        failPointCount: 0,
        majorEvidenceIds: [],
        steps: [
          {
            stepId: "step-tour-gz",
            order: 1,
            chapterId: "tour",
            traderId: PLAYER_TRADER_ID,
            traderName: "trader_player",
            map: { id: "sandbox", name: "Ground Zero", source: "LocationId" },
            isFinisher: false,
            isHidden: false,
            isOptional: false,
            title: "Escape Ground Zero",
            objectives: [
              {
                conditionId: "cond-tour-survive",
                conditionType: "CounterCreator",
                text: "Survive and extract from Ground Zero",
                hintText: null,
                targetId: null,
                targetName: null,
                requiredCount: 1,
                isCompletableItem: false,
                isTape: false,
                variableGroupId: null,
                noteId: null,
                parentId: null,
                map: { id: "sandbox", name: "Ground Zero", source: "LocationId" },
              },
            ],
            startRequirements: [],
            failTriggers: [],
            notes: [],
            decisionForkId: null,
            advisoryIds: [],
          },
        ],
      },
    ],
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
    traderUnlocks: [
      {
        traderId: PRAPOR_ID,
        traderName: "Prapor",
        chapterId: "tour",
        chapterName: "Tour",
        stepId: "step-tour-gz",
        stepTitle: "Escape Ground Zero",
      },
    ],
    locationUnlocks: [],
    advisories: [],
  };

  const storyStatus: StoryStatusResponseDto = {
    apiVersion: "2.0.0",
    storyIndexVersion: "story-c4-1",
    storyStatusVersion: "story-st-c4-1",
    profileId: "profile-c4",
    unchanged: false,
    chapters: [
      {
        chapterId: "tour",
        status: TaskStatus.Started,
        completedSteps: 0,
        activeSteps: 1,
        failedSteps: 0,
        totalSteps: 1,
      },
    ],
    stepStatuses: {
      "step-tour-gz": {
        stepId: "step-tour-gz",
        status: TaskStatus.Started,
        completedConditionIds: [],
        conditionProgress: {},
      },
    },
    variables: {},
    completableItems: {},
    unlockedNoteIds: [],
    unlockedLocations: ["sandbox"],
    endingStates: [],
    evidenceStates: {},
    tapeStates: {},
    activeHazards: [],
    majorEvidenceDelivered: 0,
    majorEvidenceLost: 0,
    majorEvidenceRequired: 8,
    minorEvidenceDelivered: 0,
    armoredCaseChoice: "Undecided",
    intelCenterLevel: 0,
    fenceStanding: 0,
    btrStanding: 0,
  };

  return {
    meta,
    taskIndex,
    statusMaps,
    traderStatusById,
    lockedStoryGatedTask,
    storyIndex,
    storyStatus,
  };
}

describe("Commit 4 — UI Bug-Fix & Cohesive Theme Overhaul Regressions", () => {
  let container: HTMLDivElement;
  let initialSnapshot: ReturnType<typeof appStore.getState>;

  beforeEach(() => {
    container = document.createElement("div");
    document.body.appendChild(container);
    initialSnapshot = { ...appStore.getState() };
    window.history.replaceState(null, "", "/raidboard");
  });

  afterEach(() => {
    render(null, container);
    container.remove();
    patchStoreState(initialSnapshot);
    vi.restoreAllMocks();
  });

  it("1. TaskDetailContent renders req.label for UnlockRequirement cleanly and never leaks raw UnlockRequirement", () => {
    const { meta, taskIndex, statusMaps, traderStatusById, lockedStoryGatedTask } = makeFixtures();

    patchStoreState({
      meta,
      taskIndex,
      statusMaps,
      traderStatusById,
    });

    act(() => {
      render(
        <TaskDetailContent
          task={lockedStoryGatedTask}
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          onSelectTask={() => {}}
        />,
        container
      );
    });

    const text = container.textContent ?? "";
    expect(text).toContain("Further story progress required");
    expect(text).toContain("Complete Tour or Escape · Delay 2h");
    expect(text).not.toContain("UnlockRequirement");

    // Passive metadata sits cleanly in .nrc-detail-meta rather than heavy bordered chips
    const detailMeta = container.querySelector(".nrc-detail-meta");
    expect(detailMeta?.textContent).toContain("Prapor");
    expect(detailMeta?.textContent).toContain("Lv 2+");
    expect(detailMeta?.textContent).toContain("Chain: Opening Line");
  });

  it("2. RaidPrepPanel hides 0-task contradiction when Story steps exist and strips trader_player / Multi-Step clutter", () => {
    const { meta, taskIndex, statusMaps, traderStatusById, storyIndex, storyStatus } =
      makeFixtures();

    patchStoreState({
      meta,
      taskIndex,
      statusMaps,
      traderStatusById,
      storyIndex,
      storyStatus,
      raidPrepMode: "pmc",
    });

    act(() => {
      render(
        <RaidPrepPanel
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          inventoryStacks={[]}
          selectedMapId="sandbox"
          includeAvailable={false}
          onIncludeAvailableChange={() => {}}
          pinnedOnly={false}
          onPinnedOnlyChange={() => {}}
        />,
        container
      );
    });

    const text = container.textContent ?? "";
    expect(text).toContain("Story · 1 active");
    expect(text).not.toContain("0 active tasks");
    expect(text).not.toContain("No active or available tasks");
    expect(text).toContain("Escape Ground Zero");
    expect(text).toContain("Survive and extract from Ground Zero");

    const briefing = container.querySelector('[data-testid="raidprep-story-briefing"]');
    expect(briefing).not.toBeNull();
    expect(briefing?.textContent).not.toContain("trader_player");
    expect(briefing?.textContent).not.toContain("Multi-Step");
  });

  it("3. ByTraderView renders Locked Trader Briefing in detail pane without duplicate banners or Select a task void", () => {
    const { meta, taskIndex, statusMaps, traderStatusById, storyIndex, storyStatus } =
      makeFixtures();
    const openStorySpy = vi.spyOn(appStore, "openStoryChapter");

    patchStoreState({
      meta,
      taskIndex,
      statusMaps,
      traderStatusById,
      storyIndex,
      storyStatus,
      activeProfile: {
        profileId: "profile-c4",
        nickname: "Rookie",
        side: "Usec",
        level: 1,
        experience: 0,
      },
    });

    act(() => {
      render(
        <ByTraderView
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          traderStatusById={traderStatusById}
          selectedTraderId={PRAPOR_ID}
        />,
        container
      );
    });

    // No duplicate top banner in the middle list pane while Locked Trader Briefing is active
    expect(container.querySelector(".nrc-trader-locked-banner")).toBeNull();

    // Right detail pane shows Locked Trader Briefing instead of "Select a task"
    const detailPane = container.querySelector(".nrc-detail-pane");
    expect(detailPane?.textContent).not.toContain("Select a task");
    const briefing = detailPane?.querySelector('[data-testid="locked-trader-briefing"]');
    expect(briefing).not.toBeNull();
    expect(briefing?.textContent).toContain("Prapor is currently locked");
    expect(briefing?.textContent).toContain("Unlocked via Story (Tour: Escape Ground Zero)");

    // Clicking "View in Story" opens the Tour chapter
    const viewStoryBtn = Array.from(briefing?.querySelectorAll("button") ?? []).find((b) =>
      b.textContent?.includes("View in Story")
    );
    expect(viewStoryBtn).toBeDefined();
    act(() => {
      viewStoryBtn?.click();
    });
    expect(openStorySpy).toHaveBeenCalledWith("tour", "chapters");

    // Clicking "Show all 1 locked tasks" reveals the task and replaces briefing with TaskDetailContent
    const showLockedBtn = Array.from(briefing?.querySelectorAll("button") ?? []).find((b) =>
      b.textContent?.includes("Show all 1 locked tasks")
    );
    expect(showLockedBtn).toBeDefined();
    act(() => {
      showLockedBtn?.click();
    });

    expect(container.querySelector('[data-testid="locked-trader-briefing"]')).toBeNull();
    expect(container.querySelector(".nrc-detail-pane")?.textContent).toContain("Debut");
  });

  it("4. DashboardView shows Story badge on ranked map pill, treats Story map as active, and deduplicates dossier Lv badge", () => {
    const { meta, taskIndex, statusMaps, traderStatusById, storyIndex, storyStatus } =
      makeFixtures();

    patchStoreState({
      meta,
      taskIndex,
      statusMaps,
      traderStatusById,
      storyIndex,
      storyStatus,
      raidPrepMode: "pmc",
      raidPrepPinnedOnly: false,
      activeProfile: {
        profileId: "profile-c4",
        nickname: "Rookie",
        side: "Usec",
        level: 1,
        experience: 250,
      },
      route: {
        ...appStore.getState().route,
        view: "raid-prep",
        map: null,
      },
    });

    act(() => {
      render(
        <DashboardView
          mode="raid-prep"
          tab="overview"
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          traderStatusById={traderStatusById}
          inventoryStacks={[]}
          hideoutProgress={null}
          skillGroups={[]}
        />,
        container
      );
    });

    // Ground Zero (with storyCount = 1) should be ranked first, auto-selected as active, not dimmed, and display Story badge
    const mapPills = Array.from(container.querySelectorAll(".nrc-raidprep-map-pill"));
    const gzPill = mapPills.find((el) => el.textContent?.includes("Ground Zero"));
    expect(gzPill).toBeDefined();
    expect(gzPill?.classList.contains("is-active")).toBe(true);
    expect(gzPill?.classList.contains("is-dimmed")).toBe(false);

    const storyBadge = gzPill?.querySelector('[data-testid="map-pill-story-badge"]');
    expect(storyBadge).not.toBeNull();
    expect(storyBadge?.textContent).toContain("Story 1");

    // Dossier strip should not repeat the TopBar's standalone "Lv 1" badge, while keeping XP forecast intact
    const dossierStrip = container.querySelector(".nrc-dossier-strip");
    expect(dossierStrip?.querySelector(".nrc-dossier-strip-xp strong")).toBeNull();
    expect(dossierStrip?.textContent).toContain("750 XP to Lv 2");
  });
});
