// @vitest-environment happy-dom

import { render } from "preact";
import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { RaidPrepPanel } from "../components/RaidPrepPanel";
import { TaskDetailContent } from "../components/TaskDetailContent";
import { buildItemAllocations, collectActiveStoryItemRequirements } from "../domain/itemAllocation";
import { extractActiveStoryMapItems } from "../domain/raidPrep";
import { buildLiveStatusMaps, buildTaskIndex } from "../domain/taskIndex";
import { t as translate } from "../i18n";
import { appStore } from "../state/store";
import type {
  RaidBoardMetaDto,
  RequiredItemInventoryStackDto,
  StoryChapterDto,
  StoryIndexResponseDto,
  StoryStatusResponseDto,
  TaskBranchDto,
  TaskStatusTraderInfoDto,
  TaskTreeIndexResponseDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import { ByTraderView } from "../views/ByTraderView";
import { DashboardOverviewTab } from "../views/dashboard/DashboardOverviewTab";
import { OverviewTab } from "../views/dashboard/OverviewTab";
import { RequiredItemsTab } from "../views/dashboard/RequiredItemsTab";

const PRAPOR_ID = "54cb50c76803fa8b248b4571";
const MECHANIC_ID = "5a7c2eca46aef81a7ca2145d";
const BLUE_FOLDERS_TPL = "65815f0e647e3d7246384e14";
const BITCOIN_TPL = "59faff1d86f7746c51718c9c";
const TOOLSET_TPL = "590c2e1186f77425357b6124";
const SALEWA_TPL = "544fb45d4bdc2dee738b4568";

function makeStoryIndex(): StoryIndexResponseDto {
  const chapters: StoryChapterDto[] = [
    {
      chapterId: "tour",
      order: 1,
      name: "Tour",
      description: "Opening tour chapter.",
      noteCount: 1,
      failPointCount: 0,
      majorEvidenceIds: [],
      steps: [
        {
          stepId: "step-tour-1",
          order: 1,
          chapterId: "tour",
          traderId: PRAPOR_ID,
          traderName: "Prapor",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          isFinisher: true,
          isHidden: false,
          isOptional: false,
          title: "Complete Tour",
          objectives: [
            {
              conditionId: "cond-tour-done",
              conditionType: "HandoverItem",
              text: "Hand over Toolset",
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
              requiredItems: [
                {
                  targetItemTpls: [TOOLSET_TPL],
                  targetItemLabels: ["Toolset"],
                  quantity: 1,
                  foundInRaid: false,
                  targetMatch: "Single",
                },
              ],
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
    {
      chapterId: "batya",
      order: 2,
      name: "Batya",
      description: "Investigate the Batya squad.",
      noteCount: 2,
      failPointCount: 1,
      majorEvidenceIds: ["var_major_1"],
      steps: [
        {
          stepId: "step-batya-interchange",
          order: 1,
          chapterId: "batya",
          traderId: MECHANIC_ID,
          traderName: "Mechanic",
          map: null,
          isFinisher: false,
          isHidden: false,
          isOptional: false,
          title: "Recover Interchange ARRS Signal",
          objectives: [
            {
              conditionId: "cond-batya-done",
              conditionType: "VisitPlace",
              text: "Already visited checkpoint",
              hintText: null,
              targetId: null,
              targetName: null,
              requiredCount: 1,
              isCompletableItem: false,
              isTape: false,
              variableGroupId: null,
              noteId: null,
              parentId: null,
              map: { id: "interchange", name: "Interchange", source: "LocationId" },
            },
            {
              conditionId: "cond-batya-arrs",
              conditionType: "CompletableItem",
              text: "Locate the ARRS audio cassette at ULTRA",
              hintText: "Listen in stash before handing in.",
              targetId: "item-arrs",
              targetName: "ARRS Tape",
              requiredCount: 1,
              isCompletableItem: true,
              isTape: true,
              variableGroupId: null,
              noteId: null,
              parentId: null,
              map: { id: "interchange", name: "Interchange", source: "LocationId" },
            },
            {
              conditionId: "cond-batya-folders",
              conditionType: "HandoverItem",
              text: "Hand over 3 Blue Folders",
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
              requiredItems: [
                {
                  targetItemTpls: [BLUE_FOLDERS_TPL],
                  targetItemLabels: ["TerraGroup 'Blue Folders' materials"],
                  quantity: 3,
                  foundInRaid: true,
                  targetMatch: "Single",
                },
              ],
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
    {
      chapterId: "labyrinth-story",
      order: 3,
      name: "Labyrinth",
      description: "Descend into the Labyrinth.",
      noteCount: 1,
      failPointCount: 0,
      majorEvidenceIds: [],
      steps: [
        {
          stepId: "step-labyrinth-axmc",
          order: 1,
          chapterId: "labyrinth-story",
          traderId: MECHANIC_ID,
          traderName: "Mechanic",
          map: { id: "labyrinth", name: "Labyrinth", source: "LocationId" },
          isFinisher: false,
          isHidden: false,
          isOptional: false,
          title: "Secure Labyrinth Vault",
          objectives: [
            {
              conditionId: "cond-labyrinth-extract",
              conditionType: "Exploration",
              text: "Extract the AXMC prototype from Labyrinth",
              hintText: "Bring a large backpack.",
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
          startRequirements: [],
          failTriggers: [],
          notes: [],
          decisionForkId: null,
          advisoryIds: [],
        },
      ],
    },
    {
      chapterId: "ticket",
      order: 4,
      name: "The Ticket",
      description: "Pay for passage or expose TerraGroup.",
      noteCount: 1,
      failPointCount: 1,
      majorEvidenceIds: [],
      steps: [
        {
          stepId: "step-ticket-btc",
          order: 1,
          chapterId: "ticket",
          traderId: MECHANIC_ID,
          traderName: "Mechanic",
          map: { id: "terminal", name: "Terminal", source: "LocationId" },
          isFinisher: true,
          isHidden: false,
          isOptional: false,
          title: "Fund the Escape",
          objectives: [
            {
              conditionId: "cond-ticket-btc",
              conditionType: "HandoverItem",
              text: "Hand over 40 Physical Bitcoin",
              hintText: null,
              targetId: null,
              targetName: null,
              requiredCount: 40,
              isCompletableItem: false,
              isTape: false,
              variableGroupId: null,
              noteId: null,
              parentId: null,
              map: null,
              requiredItems: [
                {
                  targetItemTpls: [BITCOIN_TPL],
                  targetItemLabels: ["Physical Bitcoin"],
                  quantity: 40,
                  foundInRaid: false,
                  targetMatch: "Single",
                },
              ],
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
    // Pad to 10 chapters total
    ...Array.from({ length: 6 }, (_, i) => ({
      chapterId: `chapter-pad-${i + 5}`,
      order: i + 5,
      name: `Chapter ${i + 5}`,
      description: null,
      noteCount: 0,
      failPointCount: 0,
      majorEvidenceIds: [],
      steps: [],
    })),
  ];

  return {
    apiVersion: "2.0.0",
    storyIndexVersion: "story-5a-1",
    locale: "en",
    generatedAtUtc: "2026-12-22T00:00:00Z",
    chapters,
    endings: [
      {
        endingId: "savior",
        systemName: "Savior",
        title: "Savior",
        subtitle: "Expose TerraGroup",
        finaleStepId: "step-ticket-btc",
        consequences: ["Truth revealed."],
        rewards: [],
      },
      {
        endingId: "survivor",
        systemName: "Survivor",
        title: "Survivor",
        subtitle: "Pay for passage",
        finaleStepId: "step-ticket-btc",
        consequences: ["Paid passage."],
        rewards: [],
      },
    ],
    evidenceCatalog: {
      majorGroupId: "major",
      majorRequiredCount: 8,
      minorGroupId: "minor",
      majorItems: Array.from({ length: 9 }, (_, i) => ({
        variableId: `var_major_${i + 1}`,
        itemTpl: `tpl_major_${i + 1}`,
        name: `Major Evidence #${i + 1}`,
        tier: "Major",
        isTape: false,
        chapterId: "batya",
        chapterName: "Batya",
        sourceStepId: null,
        missableWarning: null,
      })),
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

function makeStoryStatus(overrides: Partial<StoryStatusResponseDto> = {}): StoryStatusResponseDto {
  return {
    apiVersion: "2.0.0",
    storyIndexVersion: "story-5a-1",
    storyStatusVersion: "story-st-5a-1",
    profileId: "profile-5a",
    unchanged: false,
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
    stepStatuses: {
      "step-tour-1": {
        stepId: "step-tour-1",
        status: TaskStatus.Success,
        completedConditionIds: ["cond-tour-done"],
        conditionProgress: {},
      },
      "step-batya-interchange": {
        stepId: "step-batya-interchange",
        status: TaskStatus.Started,
        completedConditionIds: ["cond-batya-done"],
        conditionProgress: {
          "cond-batya-folders": { current: 1, target: 3 },
        },
      },
      "step-labyrinth-axmc": {
        stepId: "step-labyrinth-axmc",
        status: TaskStatus.Started,
        completedConditionIds: [],
        conditionProgress: {},
      },
      "step-ticket-btc": {
        stepId: "step-ticket-btc",
        status: TaskStatus.AvailableForFinish,
        completedConditionIds: [],
        conditionProgress: {},
      },
    },
    variables: {},
    completableItems: {},
    unlockedNoteIds: [],
    unlockedLocations: ["bigmap", "interchange", "labyrinth", "terminal"],
    endingStates: [
      {
        endingId: "savior",
        systemName: "Savior",
        state: "ActiveRoute",
        reasons: ["Working with Mr. Kerman"],
        estimatedRoubleCost: null,
        majorEvidenceMargin: 1,
      },
      {
        endingId: "survivor",
        systemName: "Survivor",
        state: "Achievable",
        reasons: [],
        estimatedRoubleCost: 300000000,
        majorEvidenceMargin: null,
      },
    ],
    evidenceStates: {},
    tapeStates: {},
    activeHazards: [
      {
        hazardId: "haz-interchange-arrs",
        severity: "Critical",
        category: "TapeOrder",
        chapterId: "batya",
        chapterName: "Batya",
        stepId: "step-batya-interchange",
        mapId: "interchange",
        relatedSideTaskId: null,
        title: "Play ARRS Tape Before Turning In",
        message: "Listen to the ARRS tape in stash before completing Batya report.",
      },
      {
        hazardId: "haz-labyrinth-axmc",
        severity: "Warning",
        category: "InventorySpace",
        chapterId: "labyrinth-story",
        chapterName: "Labyrinth",
        stepId: "step-labyrinth-axmc",
        mapId: "labyrinth",
        relatedSideTaskId: null,
        title: "Reserve 2x6 / 20+ Free Backpack Slots",
        message: "Bring a raid bag with 20+ free slots for the AXMC extraction.",
      },
      {
        hazardId: "haz-terminal-reset",
        severity: "Critical",
        category: "TerminalReset",
        chapterId: "ticket",
        chapterName: "The Ticket",
        stepId: "step-ticket-btc",
        mapId: "terminal",
        relatedSideTaskId: null,
        title: "Non-Survived Terminal Exit Resets Attempt",
        message: "Dying or running through Terminal resets the finale attempt.",
      },
    ],
    majorEvidenceDelivered: 5,
    majorEvidenceLost: 0,
    majorEvidenceRequired: 8,
    minorEvidenceDelivered: 12,
    armoredCaseChoice: "KeptForSelf",
    intelCenterLevel: 3,
    fenceStanding: 4.0,
    btrStanding: 1.5,
    ...overrides,
  };
}

function makeTaskIndexFixtures() {
  const meta: RaidBoardMetaDto = {
    modVersion: "2.0.0",
    indexVersion: "idx-5a-1",
    indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
    collectorTaskId: "collector-1",
    localeCode: "en",
    traders: [
      { traderId: PRAPOR_ID, name: "Prapor", slug: "prapor", order: 1 },
      { traderId: MECHANIC_ID, name: "Mechanic", slug: "mechanic", order: 2 },
    ],
    maps: [
      { mapId: "interchange", name: "Interchange", order: 1, isSynthetic: false },
      { mapId: "labyrinth", name: "Labyrinth", order: 2, isSynthetic: false },
      { mapId: "terminal", name: "Terminal", order: 3, isSynthetic: false },
    ],
    specialItemTpls: [],
  };

  const punisherTask: TaskBranchDto = {
    taskId: "task-punisher-1",
    taskName: "Shoreline Sweep",
    title: "Shoreline Sweep",
    traderId: PRAPOR_ID,
    minLevel: 17,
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
    objectives: [
      {
        objectiveId: "obj-salewa",
        conditionId: "cond-salewa",
        rootConditionId: "cond-salewa",
        taskId: "task-punisher-1",
        map: { id: "interchange", name: "Interchange", source: "LocationId" },
        taskType: "HandoverItem",
        targetTaskId: null,
        conditionText: "Hand over Salewa first aid kit",
        requiredCount: 2,
        requiredItems: [
          {
            targetItemTpls: [SALEWA_TPL],
            targetItemLabels: ["Salewa first aid kit"],
            quantity: 2,
            foundInRaid: true,
            targetMatch: "Single",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ],
    failConditions: [],
    failRules: [],
    chainId: "chain-punisher",
    chainName: "The Punisher",
  };

  const plainTask: TaskBranchDto = {
    ...punisherTask,
    taskId: "task-plain",
    taskName: "Debut",
    title: "Debut",
    objectives: [],
    chainId: null,
    chainName: null,
  };

  const tree: TaskTreeIndexResponseDto = {
    apiVersion: "2.0.0",
    indexVersion: "idx-5a-1",
    generatedAtUtc: "2026-12-22T00:00:00Z",
    buildDurationMs: 5,
    stats: { traderCount: 2, taskCount: 2, leafCount: 1, unresolvedLeafCount: 0 },
    traders: [
      { traderId: PRAPOR_ID, name: "Prapor", tasks: [punisherTask, plainTask] },
      { traderId: MECHANIC_ID, name: "Mechanic", tasks: [] },
    ],
  };

  const taskIndex = buildTaskIndex(tree, meta);
  const statusMaps = buildLiveStatusMaps([
    {
      taskId: "task-punisher-1",
      status: TaskStatus.Started,
      completedConditionIds: [],
      objectives: [
        {
          objectiveId: "obj-salewa",
          conditionId: "cond-salewa",
          state: ObjectiveProgressState.InProgress,
          progress: { current: 0, required: 2, percent: 0 },
          quantity: { current: 0, required: 2 },
        },
      ],
    },
    {
      taskId: "task-plain",
      status: TaskStatus.Started,
      completedConditionIds: [],
      objectives: [],
    },
  ]);

  const traderStatusById = new Map<string, TaskStatusTraderInfoDto>([
    [
      PRAPOR_ID,
      {
        traderId: PRAPOR_ID,
        loyaltyLevel: 2,
        salesSum: 500000,
        standing: 0.4,
        nextResupply: 0,
        unlocked: true,
        disabled: false,
      },
    ],
    [
      MECHANIC_ID,
      {
        traderId: MECHANIC_ID,
        loyaltyLevel: 2,
        salesSum: 500000,
        standing: 0.4,
        nextResupply: 0,
        unlocked: true,
        disabled: false,
      },
    ],
  ]);

  return { meta, tree, taskIndex, statusMaps, traderStatusById, punisherTask, plainTask };
}

function patchStoreState(patch: Partial<ReturnType<typeof appStore.getState>>): void {
  const internal = appStore as unknown as {
    setState: (p: Partial<ReturnType<typeof appStore.getState>>) => void;
  };
  internal.setState(patch);
}

describe("Milestone 5A — Cross-Board Storyline Integration", () => {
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

  it("1. extractActiveStoryMapItems filters active steps, skips completed objectives, and matches normalized map hazards", () => {
    const storyIndex = makeStoryIndex();
    const storyStatus = makeStoryStatus();

    // Interchange: matches objective.map even though step.map is null; skips completed cond-batya-done
    const interchange = extractActiveStoryMapItems(storyIndex, storyStatus, "Interchange");
    expect(interchange.mapId.toLowerCase()).toBe("interchange");
    expect(interchange.steps).toHaveLength(1);
    expect(interchange.steps[0].chapterId).toBe("batya");
    expect(interchange.steps[0].chapterName).toBe("Batya");
    expect(interchange.steps[0].stepTitle).toBe("Recover Interchange ARRS Signal");
    expect(interchange.steps[0].traderName).toBe("Mechanic");
    expect(interchange.steps[0].objectives.map((o) => o.conditionId)).toEqual(["cond-batya-arrs"]);
    expect(interchange.hazards.map((h) => h.hazardId)).toEqual(["haz-interchange-arrs"]);

    // Labyrinth: matches step.map with objective.map === null + inventory-space hazard
    const labyrinth = extractActiveStoryMapItems(storyIndex, storyStatus, "labyrinth");
    expect(labyrinth.steps).toHaveLength(1);
    expect(labyrinth.steps[0].objectives).toHaveLength(1);
    expect(labyrinth.hazards.map((h) => h.hazardId)).toEqual(["haz-labyrinth-axmc"]);

    // Terminal: matches AvailableForFinish step + non-Survived reset hazard
    const terminal = extractActiveStoryMapItems(storyIndex, storyStatus, "terminal");
    expect(terminal.steps).toHaveLength(1);
    expect(terminal.steps[0].status).toBe(TaskStatus.AvailableForFinish);
    expect(terminal.hazards.map((h) => h.hazardId)).toEqual(["haz-terminal-reset"]);

    // Customs (Tour completed): Success step is excluded
    const customs = extractActiveStoryMapItems(storyIndex, storyStatus, "Customs");
    expect(customs.steps).toHaveLength(0);
    expect(customs.hazards).toHaveLength(0);

    // Null inputs return safely
    expect(extractActiveStoryMapItems(null, null, "interchange")).toEqual({
      mapId: "interchange",
      steps: [],
      hazards: [],
    });
  });

  it("2. RaidPrepPanel renders Story toggle pill, Active Storyline Briefing, pre-raid hazards, and chapter jump links", () => {
    const { meta, taskIndex, statusMaps } = makeTaskIndexFixtures();
    const storyIndex = makeStoryIndex();
    const storyStatus = makeStoryStatus();
    const openChapterSpy = vi.spyOn(appStore, "openStoryChapter");

    patchStoreState({
      meta,
      taskIndex,
      statusMaps,
      storyIndex,
      storyStatus,
      raidPrepMode: "pmc",
    });

    // Test on Labyrinth where there are 0 regular side tasks — Story briefing MUST still appear!
    act(() => {
      render(
        <RaidPrepPanel
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          inventoryStacks={[]}
          selectedMapId="labyrinth"
          includeAvailable={false}
          onIncludeAvailableChange={() => {}}
          pinnedOnly={false}
          onPinnedOnlyChange={() => {}}
        />,
        container
      );
    });

    const toggle = container.querySelector(
      '[data-testid="raidprep-story-toggle"] input[type="checkbox"]'
    ) as HTMLInputElement | null;
    expect(toggle).not.toBeNull();
    expect(toggle?.checked).toBe(true);

    const briefing = container.querySelector('[data-testid="raidprep-story-briefing"]');
    expect(briefing).not.toBeNull();
    expect(briefing?.textContent).toContain("Active Storyline Briefing");
    expect(briefing?.textContent).toContain("Reserve 2x6 / 20+ Free Backpack Slots");
    expect(briefing?.textContent).toContain("Secure Labyrinth Vault");
    expect(briefing?.textContent).toContain("Extract the AXMC prototype from Labyrinth");

    // Click chapter jump button -> navigates to ?view=story&storyTab=chapters&chapter=labyrinth-story
    const chapterBtn = Array.from(briefing?.querySelectorAll("button") ?? []).find((b) =>
      b.textContent?.includes("Secure Labyrinth Vault")
    );
    expect(chapterBtn).toBeDefined();
    act(() => {
      chapterBtn?.click();
    });
    expect(openChapterSpy).toHaveBeenCalledWith("labyrinth-story", "chapters");
    expect(window.location.search).toBe("?view=story&storyTab=chapters&chapter=labyrinth-story");

    // Unchecking the Story toggle hides the Active Storyline Briefing
    act(() => {
      if (toggle) {
        toggle.checked = false;
        toggle.dispatchEvent(new Event("change", { bubbles: true }));
      }
    });
    expect(container.querySelector('[data-testid="raidprep-story-briefing"]')).toBeNull();
  });

  it("3. RequiredItemsTab includes active Story items, exposes Story source toggle, shows live stash counts & chapter badge link", () => {
    const { meta, taskIndex, statusMaps } = makeTaskIndexFixtures();
    const storyIndex = makeStoryIndex();
    const storyStatus = makeStoryStatus();
    const openChapterSpy = vi.spyOn(appStore, "openStoryChapter");

    const inventoryStacks: RequiredItemInventoryStackDto[] = [
      { templateId: BLUE_FOLDERS_TPL, count: 1, foundInRaid: true },
      { templateId: BITCOIN_TPL, count: 12, foundInRaid: false },
      { templateId: SALEWA_TPL, count: 2, foundInRaid: true },
    ];

    // Unit check: collectActiveStoryItemRequirements ignores completed Tour step (Toolset)
    // and subtracts partial progress (1/3 handed over -> 2 remaining Blue Folders, 40 Physical Bitcoin)
    const storyReqs = collectActiveStoryItemRequirements(storyIndex, storyStatus);
    expect(storyReqs.map((r) => r.requirement.targetItemTpls[0])).toEqual([
      BLUE_FOLDERS_TPL,
      BITCOIN_TPL,
    ]);
    expect(storyReqs[0].remainingNeeded).toBe(2);
    expect(storyReqs[1].remainingNeeded).toBe(40);

    const storyAlloc = buildItemAllocations(taskIndex, statusMaps, inventoryStacks, null, {
      sourceFilter: "story",
      storyIndex,
      storyStatus,
    });
    expect(storyAlloc.groups).toHaveLength(2);
    const blueFoldersGroup = storyAlloc.groups.find((g) =>
      g.targetItemTpls.includes(BLUE_FOLDERS_TPL)
    );
    expect(blueFoldersGroup?.hasStorySource).toBe(true);
    expect(blueFoldersGroup?.inStashFir).toBe(1);
    expect(blueFoldersGroup?.shortageTotal).toBe(1);

    patchStoreState({
      meta,
      taskIndex,
      statusMaps,
      inventoryStacks,
      storyIndex,
      storyStatus,
    });

    act(() => {
      render(
        <RequiredItemsTab
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          inventoryStacks={inventoryStacks}
          hideoutProgress={null}
          locale="en"
          t={(key, params) => translate("en", key, params)}
        />,
        container
      );
    });

    // Story source toggle appears alongside Tasks / Hideout and Story items are visible by default in "All"
    const storyBtn = container.querySelector(
      '[data-testid="items-source-story"]'
    ) as HTMLButtonElement | null;
    expect(storyBtn).not.toBeNull();
    expect(storyBtn?.textContent).toBe("Story");
    expect(container.textContent).toContain("TerraGroup 'Blue Folders' materials");
    expect(container.textContent).toContain("Physical Bitcoin");
    expect(container.textContent).toContain("Salewa first aid kit");

    // Click Story filter -> isolates only Story items (hides Salewa side task)
    act(() => {
      storyBtn?.click();
    });
    expect(container.textContent).toContain("Physical Bitcoin");
    expect(container.textContent).toContain("TerraGroup 'Blue Folders' materials");
    expect(container.textContent).not.toContain("Salewa first aid kit");

    // Detail Story badge links straight to chapter in Story view
    const detailBadge = container.querySelector(
      '[data-testid="item-detail-story-badge"]'
    ) as HTMLButtonElement | null;
    expect(detailBadge).not.toBeNull();
    act(() => {
      detailBadge?.click();
    });
    expect(openChapterSpy).toHaveBeenCalled();
    expect(window.location.search).toMatch(/^\?view=story&storyTab=chapters&chapter=/);
  });

  it("4. OverviewTab & DashboardOverviewTab render 1.0 Storyline Summary Card respecting storySpoilerMode", () => {
    const { meta, taskIndex, statusMaps } = makeTaskIndexFixtures();
    const storyIndex = makeStoryIndex();
    const storyStatus = makeStoryStatus();
    const setViewSpy = vi.spyOn(appStore, "setView");

    patchStoreState({
      meta,
      taskIndex,
      statusMaps,
      storyIndex,
      storyStatus,
      storySpoilerMode: "progressive",
    });

    // Progressive mode: hides unachieved ending title
    act(() => {
      render(
        <OverviewTab
          skillGroups={[]}
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          t={(key, params) => translate("en", key, params)}
        />,
        container
      );
    });

    const card = container.querySelector('[data-testid="overview-story-summary-card"]');
    expect(card).not.toBeNull();
    expect(card?.textContent).toContain("Chapters 1 / 10");
    expect(card?.textContent).toContain("3 active");
    expect(card?.textContent).toContain("Kerman Evidence: 5 / 8 (of 9)");
    expect(card?.textContent).toContain("3 Active Hazards");

    const endingBadge = container.querySelector('[data-testid="overview-story-ending-badge"]');
    expect(endingBadge?.textContent).toContain("Hidden (Safe Mode)");
    expect(endingBadge?.textContent).not.toContain("Savior");

    // Clicking "Open Story" jumps to ?view=story
    const openStoryBtn = Array.from(card?.querySelectorAll("button") ?? []).find((b) =>
      b.textContent?.includes("Open Story")
    );
    expect(openStoryBtn).toBeDefined();
    act(() => {
      openStoryBtn?.click();
    });
    expect(setViewSpy).toHaveBeenCalledWith("story");
    expect(window.location.search).toBe("?view=story");

    // Full spoiler mode: shows leading ending title + state
    act(() => {
      patchStoreState({ storySpoilerMode: "full" });
    });
    const fullEndingBadge = container.querySelector('[data-testid="overview-story-ending-badge"]');
    expect(fullEndingBadge?.textContent).toContain("Savior");
    expect(fullEndingBadge?.textContent).toContain("Active Route");

    // Progressive mode still reveals Achieved ending
    act(() => {
      patchStoreState({
        storySpoilerMode: "progressive",
        storyStatus: makeStoryStatus({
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
        }),
      });
    });
    const achievedBadge = container.querySelector('[data-testid="overview-story-ending-badge"]');
    expect(achievedBadge?.textContent).toContain("Achieved Ending");
    expect(achievedBadge?.textContent).toContain("Savior");

    // Also renders cleanly in DashboardOverviewTab
    act(() => {
      render(
        <DashboardOverviewTab
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          t={(key, params) => translate("en", key, params)}
        />,
        container
      );
    });
    expect(container.querySelector('[data-testid="overview-story-summary-card"]')).not.toBeNull();
  });

  it("5. TaskDetailContent shows official BSG chainName badge and ByTraderView filters tasks by chainName", () => {
    const { meta, taskIndex, statusMaps, traderStatusById, punisherTask, plainTask } =
      makeTaskIndexFixtures();

    patchStoreState({
      meta,
      taskIndex,
      statusMaps,
      traderStatusById,
    });

    // Task with chainName renders compact badge
    act(() => {
      render(
        <TaskDetailContent
          task={punisherTask}
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          onSelectTask={() => {}}
        />,
        container
      );
    });

    const chainBadge = container.querySelector('[data-testid="task-detail-chain-badge"]');
    expect(chainBadge).not.toBeNull();
    expect(chainBadge?.textContent).toBe("Chain: The Punisher");

    // Task without chainName omits badge
    act(() => {
      render(
        <TaskDetailContent
          task={plainTask}
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          onSelectTask={() => {}}
        />,
        container
      );
    });
    expect(container.querySelector('[data-testid="task-detail-chain-badge"]')).toBeNull();

    // ByTraderView search filter matches by chainName ("Punisher") even though title is "Shoreline Sweep"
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

    const searchInput = container.querySelector(
      '.nrc-filter-bar input[type="search"]'
    ) as HTMLInputElement | null;
    expect(searchInput).not.toBeNull();

    act(() => {
      if (searchInput) {
        searchInput.value = "punisher";
        searchInput.dispatchEvent(new Event("input", { bubbles: true }));
      }
    });

    const taskTitles = Array.from(container.querySelectorAll(".nrc-task-row-title")).map(
      (el) => el.textContent
    );
    expect(taskTitles).toEqual(["Shoreline Sweep"]);
  });
});
