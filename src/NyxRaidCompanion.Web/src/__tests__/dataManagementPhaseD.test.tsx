// @vitest-environment happy-dom

import { render } from "preact";
import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { CommandSearchModal } from "../components/CommandSearchModal";
import { RaidPrepPanel } from "../components/RaidPrepPanel";
import { ScavRunPanel } from "../components/ScavRunPanel";
import { buildItemAllocations } from "../domain/itemAllocation";
import { computeKappaReadiness } from "../domain/progressionIntel";
import { extractActiveStoryMapItems, rankRecommendedRaidMaps } from "../domain/raidPrep";
import { buildStoryFlowchartLayout } from "../domain/storyDagLayout";
import { buildLiveStatusMaps, buildTaskIndex, getTaskStatus } from "../domain/taskIndex";
import { createTranslator } from "../i18n";
import { appStore } from "../state/store";
import type {
  HideoutProgressResponseDto,
  RaidBoardMetaDto,
  RequiredItemInventoryStackDto,
  StoryIndexResponseDto,
  StoryStatusResponseDto,
  TaskBranchDto,
  TaskStatusTraderInfoDto,
  TaskTreeIndexResponseDto,
} from "../types/api";
import { TaskStatus } from "../types/api";
import { DashboardView } from "../views/DashboardView";
import { RequiredItemsTab } from "../views/dashboard/RequiredItemsTab";
import { SettingsView } from "../views/SettingsView";
import { StoryChaptersTab } from "../views/story/StoryChaptersTab";
import { StoryEndingsTab } from "../views/story/StoryEndingsTab";
import { StoryEvidenceTab } from "../views/story/StoryEvidenceTab";
import { StoryHeaderBar } from "../views/story/StoryHeaderBar";
import { StoryTapesTab } from "../views/story/StoryTapesTab";

const PRAPOR_ID = "54cb50c76803fa8b248b4571";
const STORY_ONLY_TPL = "59e3606886f77417674759a5"; // Story-only item
const SHARED_TPL = "5d1b36a186f7742523398433"; // Shared between Story & Task/Hideout

function setStoreState(patch: Partial<ReturnType<typeof appStore.getState>>): void {
  (appStore as unknown as { setState: (p: Record<string, unknown>) => void }).setState(patch);
}

function makeBaseMeta(): RaidBoardMetaDto {
  return {
    modVersion: "2.0.0",
    indexVersion: "idx-d-1",
    indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
    collectorTaskId: "collector-1",
    localeCode: "en",
    traders: [{ traderId: PRAPOR_ID, name: "Prapor", slug: "prapor", order: 1 }],
    maps: [
      { mapId: "bigmap", name: "Customs", order: 1, isSynthetic: false },
      { mapId: "woods", name: "Woods", order: 2, isSynthetic: false },
    ],
    specialItemTpls: [],
    itemHandbook: {
      [STORY_ONLY_TPL]: { icon: null, iconUrl: null, priceRub: 45000 },
      [SHARED_TPL]: { icon: null, iconUrl: null, priceRub: 90000 },
    },
  };
}

function makeBaseTree(tasks: TaskBranchDto[] = []): TaskTreeIndexResponseDto {
  return {
    apiVersion: "1.0.0",
    indexVersion: "idx-d-1",
    generatedAtUtc: "2026-12-22T00:00:00Z",
    buildDurationMs: 4,
    stats: {
      traderCount: 1,
      taskCount: tasks.length,
      leafCount: 0,
      unresolvedLeafCount: 0,
    },
    traders: [{ traderId: PRAPOR_ID, name: "Prapor", tasks }],
  };
}

function makeStoryFixture(): {
  storyIndex: StoryIndexResponseDto;
  storyStatus: StoryStatusResponseDto;
} {
  const storyIndex: StoryIndexResponseDto = {
    apiVersion: "2.0.0",
    storyIndexVersion: "story-d-1",
    locale: "en",
    generatedAtUtc: "2026-12-22T00:00:00Z",
    chapters: [
      {
        chapterId: "batya",
        order: 1,
        name: "Batya",
        description: "Batya field chapter.",
        noteCount: 1,
        failPointCount: 1,
        majorEvidenceIds: ["var_major_1"],
        steps: [
          {
            stepId: "step-batya-1",
            order: 1,
            chapterId: "batya",
            traderId: PRAPOR_ID,
            traderName: "Prapor",
            map: { id: "woods", name: "Woods", source: "LocationId" },
            isFinisher: false,
            isHidden: false,
            isOptional: false,
            title: "Deliver Story Drive",
            objectives: [
              {
                conditionId: "cond-story-drive",
                conditionType: "HandoverItem",
                text: "Hand over Encrypted Story Flash Drive",
                hintText: null,
                targetId: STORY_ONLY_TPL,
                targetName: "Encrypted Story Flash Drive",
                requiredCount: 1,
                isCompletableItem: false,
                isTape: false,
                variableGroupId: null,
                noteId: null,
                parentId: null,
                map: { id: "woods", name: "Woods", source: "LocationId" },
                requiredItems: [
                  {
                    targetItemTpls: [STORY_ONLY_TPL],
                    targetItemLabels: ["Encrypted Story Flash Drive"],
                    quantity: 1,
                    foundInRaid: true,
                    targetMatch: "Single",
                  },
                ],
              },
            ],
            startRequirements: [],
            failTriggers: [],
            notes: [
              {
                noteId: "note-batya-1",
                stage: "Started",
                conditionId: null,
                text: "Encrypted note text.",
              },
            ],
            advisoryIds: [],
            decisionForkId: "fork-batya",
          },
        ],
      },
    ],
    endings: [
      {
        endingId: "savior",
        systemName: "Ending_Savior_Canonical",
        title: "Savior",
        subtitle: "Expose TerraGroup",
        rewards: [],
        consequences: ["Kerman broadcasts the full TerraGroup dossier."],
        finaleStepId: "step-savior-final",
      },
    ],
    evidenceCatalog: {
      majorGroupId: "major",
      majorRequiredCount: 8,
      minorGroupId: "minor",
      majorItems: [
        {
          variableId: "Var_Major_1",
          itemTpl: "Tpl_Major_1",
          name: "Batya Report",
          tier: "Major",
          isTape: false,
          chapterId: "batya",
          chapterName: "Batya",
          sourceStepId: "step-batya-1",
          missableWarning: null,
        },
      ],
      minorItems: [],
    },
    tapes: [
      {
        tapeId: "Tape-Arrs-1",
        name: "ARRS Black Box Recording",
        chapterId: "batya",
        chapterName: "Batya",
        stepIds: ["step-batya-1"],
        isKermanEvidence: true,
        evidenceTier: "Major",
        hazardSeverity: null,
        hazardNote: null,
        subtitles: [
          { id: "sub-1", start: 5, end: 12, text: "Emergency beacon coordinates locked." },
        ],
      },
    ],
    decisionForks: [
      {
        forkId: "fork-batya",
        chapterId: "batya",
        stepId: "STEP-BATYA-1",
        traderId: PRAPOR_ID,
        traderName: "Prapor",
        title: "Batya Choice",
        isPointOfNoReturn: true,
        options: [
          {
            optionId: "opt-keep",
            label: "Keep Intel",
            confirmationText: null,
            outcomeSummary: "Keeps Savior path open",
            variableId: "var-keep",
            variableValue: 1,
            leadsToEndingIds: ["savior"],
            locksOutEndingIds: [],
          },
        ],
      },
    ],
    sideTaskImpacts: [],
    traderUnlocks: [],
    locationUnlocks: [],
    advisories: [],
  };

  const storyStatus: StoryStatusResponseDto = {
    apiVersion: "2.0.0",
    storyIndexVersion: "story-d-1",
    storyStatusVersion: "story-st-1",
    unchanged: false,
    profileId: "pmc-alpha",
    intelCenterLevel: 3,
    unlockedLocations: ["woods"],
    fenceStanding: 0,
    btrStanding: 0,
    armoredCaseChoice: "Undecided",
    majorEvidenceDelivered: 2,
    majorEvidenceRequired: 8,
    majorEvidenceLost: 0,
    minorEvidenceDelivered: 0,
    chapters: [
      {
        chapterId: "batya",
        status: TaskStatus.Started,
        completedSteps: 0,
        activeSteps: 1,
        failedSteps: 0,
        totalSteps: 1,
      },
    ],
    stepStatuses: {
      "step-batya-1": {
        stepId: "step-batya-1",
        status: TaskStatus.Started,
        completedConditionIds: [],
        conditionProgress: {
          "COND-STORY-DRIVE": { current: 0, target: 1 },
        },
      },
    },
    variables: {},
    unlockedNoteIds: ["NOTE-BATYA-1"],
    completableItems: {},
    evidenceStates: {
      var_major_1: "ReadyToDeliver",
    },
    tapeStates: {
      "tape-arrs-1": "InInventory",
    },
    endingStates: [
      {
        // Intentionally mismatch endingId so systemName fallback is exercised
        endingId: "legacy-id-mismatch",
        systemName: "ending_savior_canonical",
        state: "ActiveRoute",
        estimatedRoubleCost: null,
        majorEvidenceMargin: 1,
        reasons: ["Active route via Batya."],
      },
    ],
    activeHazards: [
      {
        hazardId: "haz-general",
        severity: "Warning",
        category: "General",
        title: "General Woods Caution",
        message: "Watch out for snipers near Woods perimeter.",
        chapterId: "general",
        chapterName: "General",
        stepId: null,
        mapId: "woods",
        relatedSideTaskId: null,
      },
      {
        hazardId: "haz-batya",
        severity: "Critical",
        category: "EvidenceLoss",
        title: "Play ARRS Tape First",
        message: "Do not hand in Batya report before listening to the tape.",
        chapterId: "batya",
        chapterName: "Batya",
        stepId: "step-batya-1",
        mapId: "woods",
        relatedSideTaskId: null,
      },
    ],
  };

  return { storyIndex, storyStatus };
}

describe("Phase D: Storyline sell-safety, parity, case-insensitive lookups & memoization", () => {
  let container: HTMLDivElement;

  beforeEach(() => {
    window.localStorage.clear();
    window.sessionStorage.clear();
    appStore.destroy();
    container = document.createElement("div");
    document.body.appendChild(container);
  });

  afterEach(() => {
    render(null, container);
    container.remove();
    appStore.destroy();
    vi.restoreAllMocks();
  });

  it("1. CommandSearchModal reports an item needed solely by an active Storyline step as Keep (not Safe to Sell)", async () => {
    const meta = makeBaseMeta();
    const tree = makeBaseTree([]);
    const taskIndex = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([]);
    const { storyIndex, storyStatus } = makeStoryFixture();
    const inventoryStacks: RequiredItemInventoryStackDto[] = [
      {
        templateId: STORY_ONLY_TPL,
        count: 1,
        foundInRaid: true,
        equippedCount: 0,
      },
    ];

    setStoreState({
      meta,
      tree,
      storyIndex,
      storyStatus,
      inventoryStacks,
      hideoutProgress: {
        apiVersion: "1.0.0",
        hideoutVersion: "ho-1",
        generatedAtUtc: "2026-12-22T00:00:00Z",
        profile: { profileId: "pmc-alpha", nickname: "Alpha", side: "Usec", level: 15 },
        areas: [],
      },
    });

    await act(async () => {
      render(
        <CommandSearchModal
          open
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          onClose={() => {}}
        />,
        container
      );
    });

    const input = container.querySelector<HTMLInputElement>("input.nrc-command-input");
    expect(input).not.toBeNull();

    await act(async () => {
      input!.value = "Encrypted Story Flash Drive";
      input!.dispatchEvent(new Event("input", { bubbles: true }));
    });

    const itemRow = Array.from(container.querySelectorAll(".nrc-command-item")).find((el) =>
      el.textContent?.includes("Encrypted Story Flash Drive")
    );
    expect(itemRow).toBeDefined();
    expect(itemRow?.querySelector(".nrc-verdict-pill.is-keep")).not.toBeNull();
    expect(itemRow?.querySelector(".nrc-verdict-pill.is-sell")).toBeNull();
    expect(itemRow?.textContent).not.toMatch(/Safe to Sell/i);
  });

  it("2. ScavRunPanel surfaces an active Storyline item in Scav Spawn Alerts and Task/Story loot with Story badge", async () => {
    const meta = makeBaseMeta();
    const tree = makeBaseTree([]);
    const taskIndex = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([]);
    const { storyIndex, storyStatus } = makeStoryFixture();

    setStoreState({
      meta,
      tree,
      storyIndex,
      storyStatus,
      inventoryStacks: [],
      hideoutProgress: {
        apiVersion: "1.0.0",
        hideoutVersion: "ho-1",
        generatedAtUtc: "2026-12-22T00:00:00Z",
        profile: { profileId: "pmc-alpha", nickname: "Alpha", side: "Usec", level: 15 },
        areas: [],
      },
      scavItems: [
        {
          templateId: STORY_ONLY_TPL,
          label: "Encrypted Story Flash Drive",
          count: 1,
        },
      ],
    });

    await act(async () => {
      render(
        <ScavRunPanel taskIndex={taskIndex} statusMaps={statusMaps} inventoryStacks={[]} />,
        container
      );
    });

    const alertBanner = container.querySelector('[role="status"]');
    expect(alertBanner).not.toBeNull();
    expect(alertBanner?.textContent).toContain("Scav Spawn Alert");
    expect(alertBanner?.textContent).toContain("Encrypted Story Flash Drive");

    const sections = Array.from(container.querySelectorAll("section.nrc-prep-card"));
    const taskLootSection = sections.find((sec) => sec.textContent?.includes("FIR Task Loot"));
    const hideoutLootSection = sections.find((sec) => sec.textContent?.includes("Hideout Loot"));
    expect(taskLootSection?.textContent).toContain("Encrypted Story Flash Drive");
    expect(taskLootSection?.querySelector(".nrc-story-source-badge")?.textContent).toBe("Story");
    expect(hideoutLootSection?.textContent).not.toContain("Encrypted Story Flash Drive");
  });

  it("3. itemAllocation marks Story + Task and Story + Hideout items as contended, and RequiredItemsTab resets Story filter in pinned scope", async () => {
    const meta = makeBaseMeta();
    const sideTask: TaskBranchDto = {
      taskId: "q-side-fuel",
      traderId: PRAPOR_ID,
      title: "Side Fuel Task",
      taskName: "Side Fuel Task",
      minLevel: 1,
      requiredSide: "Any",
      prerequisiteTaskIds: [],
      startRequirements: [],
      rewards: [],
      startingItems: [],
      failRewards: [],
      completionState: "Started",
      acceptDelaySecondsMin: null,
      acceptDelaySecondsMax: null,
      leadsTo: [],
      unlockedBy: [],
      linkedOtherTraderTasks: [],
      failConditions: [],
      failRules: [],
      objectives: [
        {
          objectiveId: "obj-side-fuel",
          conditionId: "cond-side-fuel",
          rootConditionId: "cond-side-fuel",
          taskId: "q-side-fuel",
          map: null,
          taskType: "HandoverItem",
          targetTaskId: null,
          conditionText: "Hand over Metal Fuel Tank",
          requiredCount: 1,
          requiredItems: [
            {
              targetItemTpls: [SHARED_TPL],
              targetItemLabels: ["Metal Fuel Tank"],
              quantity: 1,
              foundInRaid: true,
              targetMatch: "Single",
            },
          ],
          completionState: "InProgress",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
        },
      ],
    };
    const tree = makeBaseTree([sideTask]);
    const taskIndex = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-side-fuel",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const { storyIndex, storyStatus } = makeStoryFixture();
    // Make the active Story step require SHARED_TPL too
    storyIndex.chapters[0].steps[0].objectives[0].requiredItems = [
      {
        targetItemTpls: [SHARED_TPL],
        targetItemLabels: ["Metal Fuel Tank"],
        quantity: 1,
        foundInRaid: true,
        targetMatch: "Single",
      },
    ];

    // Story + Task with 1 item in stash (total needed = 2, shortage = 1) => contended
    const storyPlusTask = buildItemAllocations(
      taskIndex,
      statusMaps,
      [{ templateId: SHARED_TPL, count: 1, foundInRaid: true, equippedCount: 0 }],
      null,
      {
        includeStory: true,
        storyIndex,
        storyStatus,
      }
    );
    const taskGroup = storyPlusTask.groups.find((g) => g.targetItemTpls.includes(SHARED_TPL));
    expect(taskGroup).toBeDefined();
    expect(taskGroup?.taskNeeded).toBe(1);
    expect(taskGroup?.storyNeeded).toBe(1);
    expect(taskGroup?.isContended).toBe(true);

    // Story + Hideout (no side tasks) => contended
    const emptyTaskIndex = buildTaskIndex(makeBaseTree([]), meta);
    const hideoutProgress: HideoutProgressResponseDto = {
      apiVersion: "1.0.0",
      hideoutVersion: "ho-1",
      generatedAtUtc: "2026-12-22T00:00:00Z",
      profile: { profileId: "pmc-alpha", nickname: "Alpha", side: "Usec", level: 15 },
      areas: [
        {
          type: 4,
          name: "Generator",
          currentLevel: 0,
          maxLevel: 3,
          progress01: 0,
          currentStageDescription: "",
          isConstructing: false,
          canUpgradeNow: false,
          nextStage: {
            level: 1,
            description: "Generator Level 1",
            constructionTimeSeconds: 0,
            requirements: [
              {
                kind: "Item",
                templateId: SHARED_TPL,
                display: "Metal Fuel Tank",
                required: 1,
                current: 0,
                requiresFoundInRaid: false,
                isMet: false,
              },
            ],
          },
          upcomingStages: [
            {
              level: 1,
              description: "Generator Level 1",
              constructionTimeSeconds: 0,
              requirements: [
                {
                  kind: "Item",
                  templateId: SHARED_TPL,
                  display: "Metal Fuel Tank",
                  required: 1,
                  current: 0,
                  requiresFoundInRaid: false,
                  isMet: false,
                },
              ],
            },
          ],
        },
      ],
    };
    const storyPlusHideout = buildItemAllocations(
      emptyTaskIndex,
      buildLiveStatusMaps([]),
      [{ templateId: SHARED_TPL, count: 1, foundInRaid: true, equippedCount: 0 }],
      hideoutProgress,
      {
        includeStory: true,
        storyIndex,
        storyStatus,
      }
    );
    const hideoutGroup = storyPlusHideout.groups.find((g) => g.targetItemTpls.includes(SHARED_TPL));
    expect(hideoutGroup).toBeDefined();
    expect(hideoutGroup?.hideoutNeeded).toBe(1);
    expect(hideoutGroup?.storyNeeded).toBe(1);
    expect(hideoutGroup?.isContended).toBe(true);

    // RequiredItemsTab: selecting Story source then switching to Pinned scope resets sourceFilter to "all" and hides Story pill
    setStoreState({
      meta,
      tree,
      storyIndex,
      storyStatus,
      hideoutProgress,
      pinnedTaskIds: new Set(["q-side-fuel"]),
    });
    const t = createTranslator("en");
    await act(async () => {
      render(
        <RequiredItemsTab
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          inventoryStacks={[]}
          hideoutProgress={hideoutProgress}
          locale="en"
          t={t}
        />,
        container
      );
    });

    const storyPill = container.querySelector<HTMLButtonElement>(
      '[data-testid="items-source-story"]'
    );
    expect(storyPill).not.toBeNull();
    await act(async () => {
      storyPill!.click();
    });
    expect(storyPill!.getAttribute("aria-pressed")).toBe("true");

    const pinnedBtn = Array.from(
      container.querySelectorAll<HTMLButtonElement>(".nrc-items-scope-tabs button")
    ).find((b) => b.textContent?.includes("Pinned"));
    expect(pinnedBtn).toBeDefined();
    await act(async () => {
      pinnedBtn!.click();
    });

    expect(container.querySelector('[data-testid="items-source-story"]')).toBeNull();
    // Pinned side task item should be visible (not empty due to stuck "story" filter)
    expect(container.textContent).toContain("Metal Fuel Tank");
  });

  it("4. StoryHeaderBar resolves ending via systemName fallback and StoryEndingsTab / StoryTapesTab reset local reveal sets on profileId or spoilerMode change", async () => {
    const { storyIndex, storyStatus } = makeStoryFixture();

    // 4a. StoryHeaderBar resolves "Active Route" via systemName fallback even when endingId mismatches
    await act(async () => {
      render(
        <StoryHeaderBar
          storyIndex={storyIndex}
          storyStatus={storyStatus}
          spoilerMode="progressive"
        />,
        container
      );
    });
    const endingPill = container.querySelector(".nrc-story-ending-pill");
    expect(endingPill).not.toBeNull();
    expect(endingPill?.classList.contains("is-active-route")).toBe(true);
    expect(endingPill?.textContent).toContain("Active Route");

    // 4b. StoryEndingsTab resets revealedEndingIds on profileId change & spoilerMode change
    await act(async () => {
      render(
        <StoryEndingsTab
          storyIndex={storyIndex}
          storyStatus={storyStatus}
          spoilerMode="progressive"
        />,
        container
      );
    });
    expect(container.querySelector(".nrc-story-consequences.is-spoiler-blurred")).not.toBeNull();
    const revealEndingBtn = Array.from(
      container.querySelectorAll<HTMLButtonElement>("button")
    ).find((b) => /reveal/i.test(b.textContent ?? ""));
    expect(revealEndingBtn).toBeDefined();
    await act(async () => {
      revealEndingBtn!.click();
    });
    expect(container.querySelector(".nrc-story-consequences.is-spoiler-blurred")).toBeNull();

    // Switching profileId resets local reveal state back to blurred
    const statusProfileB: StoryStatusResponseDto = { ...storyStatus, profileId: "pmc-bravo" };
    await act(async () => {
      render(
        <StoryEndingsTab
          storyIndex={storyIndex}
          storyStatus={statusProfileB}
          spoilerMode="progressive"
        />,
        container
      );
    });
    expect(container.querySelector(".nrc-story-consequences.is-spoiler-blurred")).not.toBeNull();

    // Reveal again, then switch spoilerMode full -> progressive -> must remain reset/blurred
    const revealAgainBtn = Array.from(container.querySelectorAll<HTMLButtonElement>("button")).find(
      (b) => /reveal/i.test(b.textContent ?? "")
    );
    await act(async () => {
      revealAgainBtn!.click();
    });
    expect(container.querySelector(".nrc-story-consequences.is-spoiler-blurred")).toBeNull();
    await act(async () => {
      render(
        <StoryEndingsTab storyIndex={storyIndex} storyStatus={statusProfileB} spoilerMode="full" />,
        container
      );
    });
    await act(async () => {
      render(
        <StoryEndingsTab
          storyIndex={storyIndex}
          storyStatus={statusProfileB}
          spoilerMode="progressive"
        />,
        container
      );
    });
    expect(container.querySelector(".nrc-story-consequences.is-spoiler-blurred")).not.toBeNull();

    // 4c. StoryTapesTab resets revealedSpoilerTapeIds and expandedTapeIds on profileId & spoilerMode change
    await act(async () => {
      render(
        <StoryTapesTab
          storyIndex={storyIndex}
          storyStatus={storyStatus}
          spoilerMode="progressive"
        />,
        container
      );
    });
    expect(container.querySelector(".nrc-story-transcript-lines")).toBeNull();
    const revealTapeBtn = Array.from(container.querySelectorAll<HTMLButtonElement>("button")).find(
      (b) => /reveal/i.test(b.textContent ?? "")
    );
    expect(revealTapeBtn).toBeDefined();
    await act(async () => {
      revealTapeBtn!.click();
    });
    expect(container.querySelector(".nrc-story-transcript-lines")).not.toBeNull();

    // Switching profileId resets both revealed and expanded sets
    await act(async () => {
      render(
        <StoryTapesTab
          storyIndex={storyIndex}
          storyStatus={statusProfileB}
          spoilerMode="progressive"
        />,
        container
      );
    });
    expect(container.querySelector(".nrc-story-transcript-lines")).toBeNull();
  });

  it("5. RaidPrepPanel omits chapter-jump button for hazard.chapterId='general' and DashboardView does not dim maps with active story steps/hazards", async () => {
    const meta = makeBaseMeta();
    const tree = makeBaseTree([]);
    const taskIndex = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([]);
    const { storyIndex, storyStatus } = makeStoryFixture();

    setStoreState({
      meta,
      tree,
      storyIndex,
      storyStatus,
      raidPrepMode: "pmc",
    });

    await act(async () => {
      render(
        <RaidPrepPanel
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          inventoryStacks={[]}
          selectedMapId="woods"
          includeAvailable={false}
          onIncludeAvailableChange={() => {}}
          pinnedOnly={false}
          onPinnedOnlyChange={() => {}}
        />,
        container
      );
    });

    const generalHazardCard = container.querySelector('[data-hazard-id="haz-general"]');
    expect(generalHazardCard).not.toBeNull();
    expect(generalHazardCard?.querySelector("button")).toBeNull();

    const batyaHazardCard = container.querySelector('[data-hazard-id="haz-batya"]');
    expect(batyaHazardCard).not.toBeNull();
    expect(batyaHazardCard?.querySelector("button")?.textContent).toContain("Batya");

    // Verify ranked map strip in DashboardView does NOT dim Woods (active story step + hazard) while dimming Customs (0 tasks, 0 story)
    const ranked = rankRecommendedRaidMaps(taskIndex, statusMaps, { storyIndex, storyStatus });
    const woodsRanked = ranked.find((r) => r.mapId === "woods");
    const customsRanked = ranked.find((r) => r.mapId === "bigmap");
    expect(woodsRanked?.storyCount).toBeGreaterThan(0);
    expect(customsRanked?.storyCount ?? 0).toBe(0);

    await act(async () => {
      render(
        <DashboardView
          mode="raid-prep"
          tab="overview"
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          traderStatusById={new Map()}
          inventoryStacks={[]}
          hideoutProgress={null}
          skillGroups={[]}
        />,
        container
      );
    });

    const pills = Array.from(
      container.querySelectorAll<HTMLButtonElement>(".nrc-raidprep-ranked-strip button")
    );
    const woodsPill = pills.find((p) => p.textContent?.includes("Woods"));
    const customsPill = pills.find((p) => p.textContent?.includes("Customs"));
    expect(woodsPill?.classList.contains("is-dimmed")).toBe(false);
    expect(customsPill?.classList.contains("is-dimmed")).toBe(true);
  });

  it("6. SettingsView enables Clear All Pins when only pinnedItemTpls is non-empty and displays an error when backup import returns save_failed", async () => {
    setStoreState({
      selectedProfileId: "pmc-alpha",
      activeProfile: { profileId: "pmc-alpha", nickname: "Alpha", side: "Usec", level: 15 },
      pinnedTaskIds: new Set(),
      pinnedHideoutTargets: new Set(),
      pinnedCraftIds: new Set(),
      pinnedItemTpls: new Set([STORY_ONLY_TPL]),
    });

    await act(async () => {
      render(<SettingsView state={appStore.getState()} />, container);
    });

    const clearBtn = Array.from(container.querySelectorAll<HTMLButtonElement>("button")).find((b) =>
      /Clear All/i.test(b.textContent ?? "")
    );
    expect(clearBtn).toBeDefined();
    expect(clearBtn?.disabled).toBe(false);

    // Mock importSettingsBackup returning { ok: false, error: "save_failed" }
    vi.spyOn(appStore, "importSettingsBackup").mockResolvedValue({
      ok: false,
      error: "save_failed",
    });

    const fileInput = container.querySelector<HTMLInputElement>('input[type="file"]');
    expect(fileInput).not.toBeNull();
    const validBackupJson = JSON.stringify({
      schema: "nyx-raid-companion-backup",
      version: 1,
      exportedAtUtc: "2026-12-22T00:00:00Z",
      profileId: "pmc-alpha",
      pins: { pinnedTaskIds: ["q-1"], pinnedHideoutTargets: [], pinnedCraftIds: [] },
      preferences: { allocationPriority: "tasks_first", includeRepeatablesInItems: true },
    });
    const fakeFile = {
      name: "backup.json",
      text: async () => validBackupJson,
    } as unknown as File;
    Object.defineProperty(fileInput, "files", {
      value: [fakeFile],
      configurable: true,
    });

    await act(async () => {
      fileInput!.dispatchEvent(new Event("change", { bubbles: true }));
      await Promise.resolve();
      await Promise.resolve();
    });

    const feedback = container.querySelector(".nrc-backup-feedback");
    expect(feedback).not.toBeNull();
    expect(feedback?.classList.contains("is-error")).toBe(true);
    expect(feedback?.classList.contains("is-success")).toBe(false);
    expect(feedback?.textContent).toContain("Failed to apply backup");
  });

  it("7. Case-insensitive ID lookups work across story DAG, conditionProgress, Story tabs, and task/trader status maps", async () => {
    const meta = makeBaseMeta();
    const collectorTask: TaskBranchDto = {
      taskId: "Collector-1",
      traderId: PRAPOR_ID.toUpperCase(),
      title: "Collector",
      taskName: "Collector",
      minLevel: 20,
      requiredSide: "Any",
      prerequisiteTaskIds: [],
      startRequirements: [
        {
          kind: "TraderLoyalty",
          traderId: PRAPOR_ID.toUpperCase(),
          compareMethod: ">=",
          value: 2,
        },
      ],
      rewards: [],
      startingItems: [],
      failRewards: [],
      completionState: "Started",
      acceptDelaySecondsMin: null,
      acceptDelaySecondsMax: null,
      leadsTo: [],
      unlockedBy: [],
      linkedOtherTraderTasks: [],
      failConditions: [],
      failRules: [],
      objectives: [],
    };
    const tree = makeBaseTree([collectorTask]);
    const taskIndex = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "collector-1",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    expect(getTaskStatus("COLLECTOR-1", statusMaps)).toBe(TaskStatus.Started);

    const traderStatusById = new Map<string, TaskStatusTraderInfoDto>([
      [
        PRAPOR_ID.toLowerCase(),
        {
          traderId: PRAPOR_ID.toLowerCase(),
          unlocked: true,
          disabled: false,
          loyaltyLevel: 2,
          standing: 0.5,
          salesSum: 1000000,
          nextResupply: 0,
        },
      ],
    ]);
    const kappa = computeKappaReadiness(taskIndex, statusMaps, traderStatusById, 20, []);
    expect(kappa.traderRequirements[0]?.isMet).toBe(true);

    const { storyIndex, storyStatus } = makeStoryFixture();
    // storyDagLayout matches fork.stepId="STEP-BATYA-1" against stepStatuses["step-batya-1"]
    const dag = buildStoryFlowchartLayout(storyIndex, storyStatus);
    const forkNode = dag.nodes.find((n) => n.forkId === "fork-batya");
    expect(forkNode?.state).toBe("active");

    // raidPrep extractActiveStoryMapItems matches COND-STORY-DRIVE against cond-story-drive
    storyStatus.stepStatuses["step-batya-1"].conditionProgress = {
      "COND-STORY-DRIVE": { current: 1, target: 2 },
    };
    const mapStory = extractActiveStoryMapItems(storyIndex, storyStatus, "woods");
    expect(mapStory.steps[0]?.objectives[0]?.current).toBe(1);
    expect(mapStory.steps[0]?.objectives[0]?.target).toBe(2);

    // StoryChaptersTab, StoryEvidenceTab, and StoryTapesTab resolve mixed-case IDs
    await act(async () => {
      render(
        <StoryChaptersTab
          storyIndex={storyIndex}
          storyStatus={storyStatus}
          taskIndex={taskIndex}
          selectedChapterId="BATYA"
          spoilerMode="progressive"
        />,
        container
      );
    });
    expect(container.textContent).toContain("1/2");
    expect(container.textContent).toContain("Encrypted note text.");

    await act(async () => {
      render(<StoryEvidenceTab storyIndex={storyIndex} storyStatus={storyStatus} />, container);
    });
    expect(container.querySelector(".nrc-story-evidence-card.is-ready")).not.toBeNull();

    await act(async () => {
      render(
        <StoryTapesTab
          storyIndex={storyIndex}
          storyStatus={storyStatus}
          spoilerMode="progressive"
        />,
        container
      );
    });
    expect(container.querySelector(".nrc-story-tape-card.is-in-inventory")).not.toBeNull();
  });
});
