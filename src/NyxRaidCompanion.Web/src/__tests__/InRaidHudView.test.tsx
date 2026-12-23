// @vitest-environment happy-dom

import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { InRaidHudView } from "../components/InRaidHudView";
import { buildLiveStatusMaps } from "../domain/taskIndex";
import { appStore } from "../state/store";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import {
  makeHandoverObjective,
  makeHideoutArea,
  makeHideoutSnapshot,
  makeObjective,
  makeStoryFixture,
  makeStoryStep,
  makeTask,
  makeTestIndex,
  TEST_ITEM_TPLS,
  TEST_TRADER_IDS,
} from "./helpers/fixtures";
import {
  cleanupMountedComponents,
  findButtonByText,
  mustQuery,
  renderWithStore,
} from "./helpers/render";

describe("InRaidHudView", () => {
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

  it("renders PMC In-Raid HUD with hazards, story + map objectives, local scratch checks, FIR loot, and sorted extracts", () => {
    const qCustoms = makeTask({
      taskId: "q-customs-1",
      title: "Checking",
      traderId: TEST_TRADER_IDS.PRAPOR,
      objectives: [
        makeObjective({
          objectiveId: "o-truck",
          conditionId: "c-truck",
          taskId: "q-customs-1",
          taskType: "Exploration",
          conditionText: "Grab Bronze Pocket Watch from tanker",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
        }),
        makeObjective({
          objectiveId: "o-scavs",
          conditionId: "c-scavs",
          taskId: "q-customs-1",
          taskType: "Elimination",
          conditionText: "Eliminate 5 Scavs on Customs",
          requiredCount: 5,
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
        }),
      ],
    });
    const qPinned = makeTask({
      taskId: "q-pinned-loot",
      title: "Shortage",
      traderId: TEST_TRADER_IDS.THERAPIST,
      objectives: [
        makeHandoverObjective(
          "q-pinned-loot",
          0,
          [TEST_ITEM_TPLS.SALEWA],
          ["Salewa first aid kit"],
          3,
          true
        ),
      ],
    });

    const { built: taskIndex, meta } = makeTestIndex([qCustoms, qPinned], {
      meta: {
        maps: [
          {
            mapId: "bigmap",
            name: "Customs",
            order: 1,
            bannerUrl: null,
            isSynthetic: false,
            exfils: [
              { exitName: "ZB-1011", displayName: "ZB-1011", passageRequirement: "None" },
              {
                exitName: "Dorms V-Ex",
                displayName: "Dorms V-Ex",
                passageRequirement: "TransferItem",
                requiredItemCount: 5000,
              },
              {
                exitName: "Transit to Factory",
                displayName: "Transit to Factory",
                isTransit: true,
              },
            ],
          },
        ],
        mapBossSpawns: {
          bigmap: [
            {
              bossId: "bossBully",
              displayName: "Reshala",
              spawnChance: 35,
              isNightOnly: false,
            },
          ],
        },
      },
    });
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-customs-1",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [
          {
            objectiveId: "o-truck",
            conditionId: "c-truck",
            state: ObjectiveProgressState.InProgress,
            progress: { current: 0, required: 1, percent: 0 },
            quantity: null,
          },
          {
            objectiveId: "o-scavs",
            conditionId: "c-scavs",
            state: ObjectiveProgressState.InProgress,
            progress: { current: 2, required: 5, percent: 40 },
            quantity: null,
          },
        ],
      },
      {
        taskId: "q-pinned-loot",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const { storyIndex, storyStatus } = makeStoryFixture({
      storyIndex: {
        chapters: [
          {
            chapterId: "tour",
            order: 0,
            name: "Tour",
            description: "Tour",
            noteCount: 0,
            failPointCount: 1,
            majorEvidenceIds: [],
            steps: [
              makeStoryStep({
                stepId: "step-customs-1",
                chapterId: "tour",
                map: { id: "bigmap", name: "Customs", source: "LocationId" },
                title: "Check Dorms Radio",
              }),
            ],
          },
        ],
      },
      storyStatus: {
        stepStatuses: {
          "step-customs-1": {
            stepId: "step-customs-1",
            status: TaskStatus.Started,
            completedConditionIds: [],
            conditionProgress: {},
          },
        },
        activeHazards: [
          {
            hazardId: "haz-customs",
            severity: "Critical",
            category: "TapeOrder",
            chapterId: "tour",
            chapterName: "Tour",
            stepId: "step-customs-1",
            mapId: "bigmap",
            relatedSideTaskId: null,
            title: "Play tape before looting drive",
            message: "Listen in stash first.",
          },
        ],
      },
    });

    const { container } = renderWithStore(
      <InRaidHudView
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        inventoryStacks={[]}
        hideoutProgress={null}
      />,
      {
        meta,
        taskIndex,
        statusMaps,
        storyIndex,
        storyStatus,
        inRaid: true,
        inRaidHudOpen: true,
        inRaidLocation: "bigmap",
        inRaidCharacter: "pmc",
        pinnedTaskIds: new Set(["q-pinned-loot"]),
        pinnedItemTpls: new Set([TEST_ITEM_TPLS.GASAN]),
      },
      { reset: true }
    );

    expect(container.textContent).toContain("Customs");
    expect(container.textContent).toContain("PMC");
    expect(container.textContent).toContain("Reshala 35%");
    expect(container.textContent).toContain("Play tape before looting drive");
    expect(container.textContent).toContain("Check Dorms Radio");
    expect(container.textContent).toContain("Grab Bronze Pocket Watch from tanker");
    expect(container.textContent).toContain("2/5");
    expect(container.textContent).toContain("Salewa first aid kit");

    // Extracts sorted: special/paid first, standard next, transits last
    const extractNames = Array.from(
      container.querySelectorAll(".nrc-inraid-extract-row .nrc-global-loot-item-name"),
      (el) => el.textContent?.trim()
    );
    expect(extractNames).toEqual(["Dorms V-Ex", "ZB-1011", "Transit to Factory"]);

    // Scratch checkbox toggles local checked state and Reset checks clears all ticks
    const firstCheckbox = mustQuery<HTMLInputElement>(
      container,
      '.nrc-inraid-task-card input[type="checkbox"]'
    );
    expect(firstCheckbox.checked).toBe(false);
    act(() => firstCheckbox.click());
    expect(appStore.getState().inRaidCheckedKeys.size).toBe(1);
    const resetBtn = findButtonByText(container, /Reset checks/);
    act(() => resetBtn.click());
    expect(appStore.getState().inRaidCheckedKeys.size).toBe(0);

    // Exit button closes In-Raid View
    act(() => findButtonByText(container, "Exit In-Raid View").click());
    expect(appStore.getState().inRaidHudOpen).toBe(false);
  });

  it("pivots to FIR task/hideout loot and extracts in Scav mode", () => {
    const qFir = makeTask({
      taskId: "q-fir-gasan",
      title: "Sanitary Standards",
      traderId: TEST_TRADER_IDS.THERAPIST,
      objectives: [
        makeHandoverObjective("q-fir-gasan", 0, [TEST_ITEM_TPLS.GASAN], ["Gas analyzer"], 2, true),
      ],
    });
    const { built: taskIndex, meta } = makeTestIndex([qFir], {
      meta: {
        maps: [
          {
            mapId: "interchange",
            name: "Interchange",
            order: 1,
            bannerUrl: null,
            isSynthetic: false,
            exfils: [
              { exitName: "Emercom Checkpoint", displayName: "Emercom Checkpoint" },
              {
                exitName: "Scav Camp",
                displayName: "Scav Camp",
                passageRequirement: "ScavCooperation",
              },
            ],
          },
        ],
      },
    });
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-fir-gasan",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const workbenchStage1 = {
      level: 1,
      constructionTimeSeconds: 0,
      description: "",
      requirements: [
        {
          kind: "Item",
          display: "Bolts",
          templateId: TEST_ITEM_TPLS.BOLTS,
          current: 0,
          required: 2,
          isMet: false,
          requiresFoundInRaid: false,
        },
      ],
    };
    const hideout = makeHideoutSnapshot({
      areas: [
        makeHideoutArea({
          type: 10,
          name: "Workbench",
          currentLevel: 0,
          maxLevel: 3,
          nextStage: workbenchStage1,
          upcomingStages: [workbenchStage1],
        }),
      ],
    });

    const { container } = renderWithStore(
      <InRaidHudView
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        inventoryStacks={[]}
        hideoutProgress={hideout}
      />,
      {
        meta,
        taskIndex,
        statusMaps,
        hideoutProgress: hideout,
        inRaid: true,
        inRaidHudOpen: true,
        inRaidLocation: "interchange",
        inRaidCharacter: "scav",
      },
      { reset: true }
    );

    expect(container.textContent).toContain("Scav");
    expect(container.textContent).toContain("Interchange");
    expect(container.textContent).toContain("Gas analyzer");
    expect(container.textContent).toContain("Bolts");
    expect(container.textContent).toContain("Scav Camp");
    expect(container.textContent).toContain("Emercom Checkpoint");
    // Scav mode omits PMC local scratch objective checklist
    expect(container.querySelector(".nrc-inraid-objectives-stack")).toBeNull();
  });
});
