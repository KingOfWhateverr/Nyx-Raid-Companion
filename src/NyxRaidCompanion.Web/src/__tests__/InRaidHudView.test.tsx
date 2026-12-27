// @vitest-environment happy-dom

import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { InRaidHudView } from "../components/InRaidHudView";
import { TopBar } from "../components/TopBar";
import { buildLiveStatusMaps } from "../domain/taskIndex";
import { appStore } from "../state/store";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import {
  makeHandoverObjective,
  makeHideoutArea,
  makeHideoutSnapshot,
  makeLiveLoadout,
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
          requiresFoundInRaid: true,
        },
      ],
    };
    const hideout = makeHideoutSnapshot({
      hideoutFirPolicy: "AlwaysFir",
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
                stepId: "step-interchange-1",
                chapterId: "tour",
                map: { id: "interchange", name: "Interchange", source: "LocationId" },
                title: "PMC Story Step",
              }),
            ],
          },
        ],
      },
      storyStatus: {
        activeHazards: [
          {
            hazardId: "haz-pmc-only",
            severity: "Critical",
            category: "TapeOrder",
            chapterId: "tour",
            chapterName: "Tour",
            stepId: "step-interchange-1",
            mapId: "interchange",
            relatedSideTaskId: null,
            title: "PMC-only story hazard",
            message: "Should not leak into Scav HUD.",
          },
        ],
      },
    });
    const pmcLoadoutWithTaskItem = makeLiveLoadout({
      taskRaidItems: [
        {
          itemId: "raid-item-1",
          templateId: "590a358486f77429692b2790",
          label: "Bronze Pocket Watch",
        },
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
        storyIndex,
        storyStatus,
        loadout: pmcLoadoutWithTaskItem,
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
    // Scav mode omits PMC local scratch objective checklist, PMC pouch risk, and PMC Story hazards
    expect(container.querySelector(".nrc-inraid-objectives-stack")).toBeNull();
    expect(container.querySelector(".nrc-inraid-hazards-card")).toBeNull();
    expect(container.textContent).not.toContain("Bronze Pocket Watch");
    expect(container.textContent).not.toContain("PMC-only story hazard");
    // Hideout shortage that requires FIR still renders its FIR badge in Scav mode
    const boltsRow = Array.from(container.querySelectorAll(".nrc-inraid-loot-row")).find((el) =>
      el.textContent?.includes("Bolts")
    );
    expect(boltsRow).toBeDefined();
    expect(boltsRow?.querySelector(".nrc-fir-badge")).not.toBeNull();
  });

  it("exits In-Raid HUD on explicit view/route navigation while preserving it for task drawer and raid auto-focus, and suppresses TopBar active tabs", () => {
    const qDebut = makeTask({
      taskId: "q-debut",
      title: "Debut",
      traderId: TEST_TRADER_IDS.PRAPOR,
    });
    const { built: taskIndex, meta } = makeTestIndex([qDebut]);
    const statusMaps = buildLiveStatusMaps([]);

    const { container, rerender } = renderWithStore(
      <TopBar state={appStore.getState()} onOpenSearch={() => {}} />,
      {
        meta,
        taskIndex,
        statusMaps,
        inRaid: true,
        inRaidHudOpen: true,
        inRaidLocation: "bigmap",
        inRaidCharacter: "pmc",
        route: { ...appStore.getState().route, view: "raid-prep" },
      },
      { reset: true }
    );
    rerender(<TopBar state={appStore.getState()} onOpenSearch={() => {}} />);

    // While HUD is open, primary nav tabs and Settings button suppress .is-active / aria-current
    expect(container.querySelector(".nrc-nav-tab.is-active")).toBeNull();
    expect(container.querySelector('.nrc-nav-tab[aria-current="page"]')).toBeNull();
    expect(container.querySelector(".nrc-settings-trigger.is-active")).toBeNull();
    expect(container.querySelector(".nrc-in-raid-badge.is-active")).not.toBeNull();

    // Opening Task Detail Drawer from HUD keeps inRaidHudOpen true
    act(() => appStore.openTaskDrawer("q-debut"));
    expect(appStore.getState().route.task).toBe("q-debut");
    expect(appStore.getState().inRaidHudOpen).toBe(true);

    // Jumping to Tree from the drawer exits HUD
    act(() => appStore.showTaskInTraderTree("q-debut"));
    expect(appStore.getState().route.view).toBe("tree");
    expect(appStore.getState().inRaidHudOpen).toBe(false);

    // Re-open HUD, then click TopBar primary nav tab -> exits HUD cleanly
    act(() => appStore.setInRaidHudOpen(true));
    expect(appStore.getState().inRaidHudOpen).toBe(true);
    rerender(<TopBar state={appStore.getState()} onOpenSearch={() => {}} />);
    act(() => findButtonByText(container, "Tasks").click());
    expect(appStore.getState().route.view).toBe("tasks");
    expect(appStore.getState().inRaidHudOpen).toBe(false);

    // Re-open HUD, then openItemInStash / openRaidPrepForMap / setView("settings") each exit HUD
    act(() => appStore.setInRaidHudOpen(true));
    act(() => appStore.openItemInStash(TEST_ITEM_TPLS.SALEWA));
    expect(appStore.getState().inRaidHudOpen).toBe(false);

    act(() => appStore.setInRaidHudOpen(true));
    act(() => appStore.openRaidPrepForMap("bigmap"));
    expect(appStore.getState().inRaidHudOpen).toBe(false);

    act(() => appStore.setInRaidHudOpen(true));
    act(() => appStore.setView("settings"));
    expect(appStore.getState().inRaidHudOpen).toBe(false);

    // Starting a new raid with autoInRaidHud + autoFocusRaidMap keeps HUD open while focusing map
    appStore.applyTestState({
      inRaid: false,
      inRaidHudOpen: false,
      autoInRaidHud: true,
      autoFocusRaidMap: true,
    });
    act(() => {
      appStore.applyTestState({
        inRaid: true,
        inRaidLocation: "bigmap",
        inRaidCharacter: "pmc",
      });
    });
    expect(appStore.getState().inRaidHudOpen).toBe(true);
    expect(appStore.getState().route.view).toBe("raid-prep");
    expect(appStore.getState().route.map).toBe("bigmap");
  });

  it("populates PMC Loot to Grab with unlocked starter Hideout upgrades on first raid when no quest or pinned loot exists", () => {
    const { built: taskIndex, meta } = makeTestIndex([], {
      meta: {
        maps: [
          {
            mapId: "sandbox",
            name: "Ground Zero",
            order: 0,
            bannerUrl: null,
            isSynthetic: false,
            exfils: [{ exitName: "Emercom Checkpoint", displayName: "Emercom Checkpoint" }],
          },
        ],
      },
    });
    const statusMaps = buildLiveStatusMaps([]);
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
        {
          kind: "Item",
          display: "Roubles",
          templateId: "5449016a4bdc2d6f028b456f",
          current: 0,
          required: 25000,
          isMet: false,
          requiresFoundInRaid: false,
        },
      ],
    };
    const lockedGeneratorStage1 = {
      level: 1,
      constructionTimeSeconds: 0,
      description: "",
      requirements: [
        {
          kind: "Area",
          display: "Security Lv.1",
          areaType: 1,
          current: 0,
          required: 1,
          isMet: false,
          requiresFoundInRaid: false,
        },
        {
          kind: "Item",
          display: "Spark plug",
          templateId: "590a3c0a86f774385a33c450",
          current: 0,
          required: 1,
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
        makeHideoutArea({
          type: 4,
          name: "Generator",
          currentLevel: 0,
          maxLevel: 3,
          nextStage: lockedGeneratorStage1,
          upcomingStages: [lockedGeneratorStage1],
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
        inRaidLocation: "sandbox",
        inRaidCharacter: "pmc",
      },
      { reset: true }
    );

    expect(container.textContent).toContain("Ground Zero");
    expect(container.textContent).toContain("Items needed for your next unlocked Hideout upgrades");
    expect(container.textContent).toContain("Bolts");
    expect(container.textContent).toContain("Workbench Lv.1");
    expect(container.textContent).not.toContain("Spark plug");
    expect(container.textContent).not.toContain("Roubles");
  });

  it("allows opening In-Raid View manually outside an active raid using Raid Prep map and PMC/Scav mode", () => {
    const { built: taskIndex, meta } = makeTestIndex([], {
      meta: {
        maps: [
          {
            mapId: "bigmap",
            name: "Customs",
            order: 1,
            bannerUrl: null,
            isSynthetic: false,
            exfils: [{ exitName: "ZB-1011", displayName: "ZB-1011" }],
          },
        ],
      },
    });
    const statusMaps = buildLiveStatusMaps([]);
    appStore.resetForTest({
      meta,
      taskIndex,
      statusMaps,
      inRaid: false,
      inRaidHudOpen: false,
      raidPrepMode: "scav",
      route: { ...appStore.getState().route, view: "raid-prep", map: "bigmap" },
    });

    act(() => appStore.setInRaidHudOpen(true));
    expect(appStore.getState().inRaidHudOpen).toBe(true);

    const { container } = renderWithStore(
      <InRaidHudView
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        inventoryStacks={[]}
        hideoutProgress={null}
      />,
      appStore.getState()
    );
    expect(container.textContent).toContain("Customs");
    expect(container.textContent).toContain("Scav");
    expect(container.textContent).toContain("ZB-1011");

    act(() => findButtonByText(container, "Exit In-Raid View").click());
    expect(appStore.getState().inRaidHudOpen).toBe(false);
  });

  it("filters Scav In-Raid View to active FIR task loot & Scav-eligible extracts, and renders Story sub-objectives in PMC mode", () => {
    const qActiveFir = makeTask({
      taskId: "q-active-fir",
      title: "Active FIR Task",
      traderId: TEST_TRADER_IDS.THERAPIST,
      objectives: [
        makeHandoverObjective("q-active-fir", 0, [TEST_ITEM_TPLS.GASAN], ["Gas analyzer"], 1, true),
      ],
    });
    const qLockedFutureFir = makeTask({
      taskId: "q-locked-collector",
      title: "Collector",
      traderId: TEST_TRADER_IDS.FENCE,
      objectives: [
        makeHandoverObjective(
          "q-locked-collector",
          0,
          [TEST_ITEM_TPLS.HOSE],
          ["Corrugated hose"],
          1,
          true
        ),
      ],
    });
    const { built: taskIndex, meta } = makeTestIndex([qActiveFir, qLockedFutureFir], {
      meta: {
        maps: [
          {
            mapId: "bigmap",
            name: "Customs",
            order: 1,
            bannerUrl: null,
            isSynthetic: false,
            exfils: [
              {
                exitName: "ex_customs_pmc_auto",
                displayName: "Dorms V-Ex",
                passageRequirement: "TransferItem",
                eligibleForPmc: true,
                eligibleForScav: false,
              },
              {
                exitName: "ex_customs_scav_admin",
                displayName: "Administration Gate",
                eligibleForPmc: false,
                eligibleForScav: true,
              },
            ],
          },
        ],
      },
    });
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-active-fir",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const scavView = renderWithStore(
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
        inRaid: false,
        inRaidHudOpen: true,
        raidPrepMode: "scav",
        route: { ...appStore.getState().route, view: "raid-prep", map: "bigmap" },
      },
      { reset: true }
    );
    expect(scavView.container.textContent).toContain("Gas analyzer");
    expect(scavView.container.textContent).not.toContain("Corrugated hose");
    expect(scavView.container.textContent).toContain("Administration Gate");
    expect(scavView.container.textContent).not.toContain("Dorms V-Ex");
    scavView.unmount();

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
                stepId: "step-tour-customs",
                chapterId: "tour",
                map: { id: "bigmap", name: "Customs", source: "LocationId" },
                title: "Talk to Ragman",
                objectives: [
                  {
                    conditionId: "cond-visit-3",
                    conditionType: "CounterCreator",
                    text: "Survive and extract from Customs or visit Customs 3 times",
                    hintText: null,
                    targetId: null,
                    targetName: null,
                    requiredCount: 3,
                    isCompletableItem: false,
                    isTape: false,
                    variableGroupId: null,
                    noteId: null,
                    parentId: null,
                    map: { id: "bigmap", name: "Customs", source: "LocationId" },
                    requiredItems: [],
                    showCounter: true,
                  },
                ],
              }),
            ],
          },
        ],
      },
      storyStatus: {
        stepStatuses: {
          "step-tour-customs": {
            stepId: "step-tour-customs",
            status: TaskStatus.Started,
            completedConditionIds: [],
            conditionProgress: {
              "cond-visit-3": { current: 1, target: 3 },
            },
          },
        },
      },
    });

    const pmcView = renderWithStore(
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
        inRaid: false,
        inRaidHudOpen: true,
        raidPrepMode: "pmc",
        route: { ...appStore.getState().route, view: "raid-prep", map: "bigmap" },
      },
      { reset: true }
    );
    expect(pmcView.container.textContent).toContain(
      "Survive and extract from Customs or visit Customs 3 times"
    );
    expect(pmcView.container.textContent).toContain("1/3");
    expect(pmcView.container.textContent).toContain("Dorms V-Ex");
    expect(pmcView.container.textContent).not.toContain("Administration Gate");
  });

  it("deduplicates identical display-name extracts while preserving distinct transits and applying Scav fallback filters", () => {
    const { built: taskIndex, meta } = makeTestIndex([], {
      meta: {
        maps: [
          {
            mapId: "bigmap",
            name: "Customs",
            order: 1,
            bannerUrl: null,
            isSynthetic: false,
            exfils: [
              // Identical Scav extracts with two exit IDs sharing one displayName -> dedupe to 1
              {
                exitName: "ex_customs_pmc_rail_milbase",
                displayName: "Railroad to Reserve",
                eligibleForPmc: true,
                eligibleForScav: true,
              },
              {
                exitName: "ex_customs_scav_rail_milbase",
                displayName: "Railroad to Reserve",
                eligibleForPmc: false,
                eligibleForScav: true,
              },
              // Distinct transits sharing a generic label must NOT be collapsed
              {
                exitName: "tr_customs_a",
                displayName: "Transit",
                isTransit: true,
                targetMapId: "factory4_day",
                eligibleForScav: true,
              },
              {
                exitName: "tr_customs_b",
                displayName: "Transit",
                isTransit: true,
                targetMapId: "woods",
                eligibleForScav: true,
              },
              // Fallback filtering when eligibleForScav is omitted: V-Ex, _pmc_, _secret_ excluded
              {
                exitName: "fallback_vex",
                displayName: "Paid V-Ex",
                passageRequirement: "TransferItem",
              },
              {
                exitName: "ex_customs_pmc_zb1011",
                displayName: "ZB-1011",
              },
              {
                exitName: "ex_customs_secret_boat",
                displayName: "Smugglers' Boat",
              },
            ],
          },
        ],
      },
    });
    const statusMaps = buildLiveStatusMaps([]);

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
        inRaid: false,
        inRaidHudOpen: true,
        raidPrepMode: "scav",
        route: { ...appStore.getState().route, view: "raid-prep", map: "bigmap" },
      },
      { reset: true }
    );

    const extractNames = Array.from(
      container.querySelectorAll(".nrc-inraid-extract-row .nrc-global-loot-item-name"),
      (el) => el.textContent?.trim()
    );
    expect(extractNames.filter((n) => n === "Railroad to Reserve")).toHaveLength(1);
    expect(extractNames.filter((n) => n === "Transit")).toHaveLength(2);
    expect(extractNames).not.toContain("Paid V-Ex");
    expect(extractNames).not.toContain("ZB-1011");
    expect(extractNames).not.toContain("Smugglers' Boat");
  });

  it("renders compact Fika Squad pill with headless badge and teammate status in header", () => {
    const { built: taskIndex, meta } = makeTestIndex([], {
      meta: {
        maps: [{ mapId: "bigmap", name: "Customs", order: 1, bannerUrl: null, isSynthetic: false }],
      },
    });
    const statusMaps = buildLiveStatusMaps([]);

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
        inRaid: true,
        inRaidHudOpen: true,
        inRaidLocation: "bigmap",
        inRaidCharacter: "pmc",
        fikaRaid: {
          isHeadless: true,
          matchStatus: "in_game",
          squadmates: [
            { profileId: "p-alex", nickname: "Alex" },
            { profileId: "p-sam", nickname: "Sam", isDead: true },
          ],
        },
      },
      { reset: true }
    );

    const pill = mustQuery(container, '[data-testid="fika-raid-squad-pill"]');
    expect(pill.textContent).toContain("Headless");
    expect(pill.textContent).toContain("Alex");
    expect(pill.textContent).toContain("Sam (KIA)");
  });

  it("renders collapsible In-Raid Squad Tasks card with scratch checkboxes", () => {
    const { built: taskIndex, meta } = makeTestIndex([], {
      meta: {
        maps: [{ mapId: "bigmap", name: "Customs", order: 1, bannerUrl: null, isSynthetic: false }],
      },
    });
    const statusMaps = buildLiveStatusMaps([]);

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
        inRaid: true,
        inRaidHudOpen: true,
        inRaidLocation: "bigmap",
        inRaidCharacter: "pmc",
        fikaRaid: {
          isHeadless: false,
          matchStatus: "in_game",
          squadmates: [{ profileId: "p-alex", nickname: "Alex" }],
        },
        squadProgress: {
          apiVersion: "1.0.0",
          squadVersion: "sv-1",
          generatedAtUtc: "2026-06-15T12:00:00Z",
          members: [
            {
              profileId: "p-alex",
              nickname: "Alex",
              side: "Usec",
              level: 25,
              activeTasks: [
                {
                  taskId: "q-mate-customs",
                  title: "Operation Aquarius",
                  traderId: TEST_TRADER_IDS.THERAPIST,
                  status: TaskStatus.Started,
                  mapIds: ["bigmap"],
                  remainingObjectives: [
                    {
                      conditionId: "c-water",
                      objectiveText: "Find water in Dorms 206",
                      mapIds: ["bigmap"],
                      currentProgress: 0,
                      requiredCount: 1,
                      isComplete: false,
                    },
                  ],
                  requiredKeyTpls: [],
                  neededFirItems: [],
                },
              ],
              ownedKeys: [],
            },
          ],
        },
      },
      { reset: true }
    );

    const card = mustQuery(container, '[data-testid="in-raid-squad-tasks-card"]');
    expect(card.textContent).toContain("Operation Aquarius");
    expect(card.textContent).toContain("Find water in Dorms 206");
    const chk = mustQuery<HTMLInputElement>(card, 'input[type="checkbox"]');
    expect(chk.checked).toBe(false);
    act(() => chk.click());
    expect(appStore.getState().inRaidCheckedKeys.size).toBe(1);
  });

  it("isolates solo Fika raids from out-of-raid manual squadProfileIds", () => {
    const { built: taskIndex, meta } = makeTestIndex([], {
      meta: {
        maps: [{ mapId: "bigmap", name: "Customs", order: 1, bannerUrl: null, isSynthetic: false }],
      },
    });
    const statusMaps = buildLiveStatusMaps([]);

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
        inRaid: true,
        inRaidHudOpen: true,
        inRaidLocation: "bigmap",
        inRaidCharacter: "pmc",
        squadProfileIds: ["p-out-of-raid-friend"],
        fikaRaid: {
          isHeadless: false,
          matchStatus: "in_game",
          squadmates: [],
        },
        squadProgress: {
          apiVersion: "1.0.0",
          squadVersion: "sv-solo",
          generatedAtUtc: "2026-06-15T12:00:00Z",
          members: [
            {
              profileId: "p-out-of-raid-friend",
              nickname: "IdleFriend",
              side: "Usec",
              level: 25,
              activeTasks: [
                {
                  taskId: "q-idle-friend-customs",
                  title: "Operation Aquarius",
                  traderId: TEST_TRADER_IDS.THERAPIST,
                  status: TaskStatus.Started,
                  mapIds: ["bigmap"],
                  remainingObjectives: [
                    {
                      conditionId: "c-water",
                      objectiveText: "Find water in Dorms 206",
                      mapIds: ["bigmap"],
                      currentProgress: 0,
                      requiredCount: 1,
                      isComplete: false,
                    },
                  ],
                  requiredKeyTpls: [],
                  neededFirItems: [],
                },
              ],
              ownedKeys: [],
            },
          ],
        },
      },
      { reset: true }
    );

    expect(container.querySelector('[data-testid="in-raid-squad-tasks-card"]')).toBeNull();
    expect(container.textContent).not.toContain("IdleFriend");
  });
});
