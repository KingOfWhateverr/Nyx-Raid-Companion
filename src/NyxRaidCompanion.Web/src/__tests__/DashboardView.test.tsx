// @vitest-environment happy-dom

import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { GlobalPinnedLootPanel } from "../components/GlobalPinnedLootPanel";
import { buildLiveStatusMaps } from "../domain/taskIndex";
import { createTranslator } from "../i18n";
import { appStore, useAppStore } from "../state/store";
import type {
  RequiredItemCategoryCountDto,
  RequiredItemInventoryStackDto,
  TaskStatusProfileDto,
  TaskStatusTraderInfoDto,
  TraderItemOfferDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import { DashboardView } from "../views/DashboardView";
import { AchievementsTab } from "../views/dashboard/AchievementsTab";
import { GunsmithTab } from "../views/dashboard/GunsmithTab";
import { HideoutTab } from "../views/dashboard/HideoutTab";
import { OverviewTab } from "../views/dashboard/OverviewTab";
import { RequiredItemsTab } from "../views/dashboard/RequiredItemsTab";
import { TradersKappaTab } from "../views/dashboard/TradersKappaTab";
import {
  makeAchievementEntry,
  makeAchievementsSnapshot,
  makeCraftRecipe,
  makeHandoverObjective,
  makeHideoutArea,
  makeHideoutSnapshot,
  makeObjective,
  makeRepeatableTask,
  makeStoryFixture,
  makeStoryStep,
  makeTask,
  makeTestIndex,
  makeTrader,
  makeTraderStatus,
  makeWeaponAssembly,
  TEST_ITEM_TPLS,
  TEST_TRADER_IDS,
} from "./helpers/fixtures";
import { installMockRaidBoardApi } from "./helpers/mockApi";
import {
  cleanupMountedComponents,
  findButtonByText,
  findCheckboxByLabel,
  mountComponent,
  mustQuery,
  renderWithStore,
} from "./helpers/render";

const t = createTranslator("en");

describe("DashboardView & dashboard tabs", () => {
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

  it("ranks active Story maps first without dimming them in DashboardView raid-prep mode and displays XP dossier forecast", () => {
    const { built: taskIndex, meta } = makeTestIndex([], {
      meta: {
        pmcLevelCumulativeXp: [0, 1000, 4000],
        maps: [
          { mapId: "bigmap", name: "Customs", order: 1, bannerUrl: null, isSynthetic: false },
          { mapId: "sandbox", name: "Ground Zero", order: 2, bannerUrl: null, isSynthetic: false },
        ],
      },
    });
    const statusMaps = buildLiveStatusMaps([]);
    const { storyIndex, storyStatus } = makeStoryFixture({
      storyIndex: {
        chapters: [
          {
            chapterId: "tour",
            order: 1,
            name: "Tour",
            description: "Escape Ground Zero",
            noteCount: 0,
            failPointCount: 0,
            majorEvidenceIds: [],
            steps: [
              makeStoryStep({
                stepId: "step-tour-gz",
                chapterId: "tour",
                map: { id: "sandbox", name: "Ground Zero", source: "LocationId" },
                title: "Escape Ground Zero",
              }),
            ],
          },
        ],
      },
      storyStatus: {
        stepStatuses: {
          "step-tour-gz": {
            stepId: "step-tour-gz",
            status: TaskStatus.Started,
            completedConditionIds: [],
            conditionProgress: {},
          },
        },
      },
    });

    const { container } = renderWithStore(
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
      {
        meta,
        taskIndex,
        statusMaps,
        storyIndex,
        storyStatus,
        raidPrepMode: "pmc",
        raidPrepPinnedOnly: false,
        activeProfile: {
          profileId: "pmc-1",
          nickname: "Rookie",
          side: "Usec",
          level: 1,
          experience: 250,
        },
        route: { ...appStore.getState().route, view: "raid-prep", map: null },
      },
      { reset: true }
    );

    const pills = Array.from(container.querySelectorAll(".nrc-raidprep-map-pill"));
    const gzPill = pills.find((el) => el.textContent?.includes("Ground Zero"));
    const customsPill = pills.find((el) => el.textContent?.includes("Customs"));

    expect(gzPill?.classList.contains("is-active")).toBe(true);
    expect(gzPill?.classList.contains("is-dimmed")).toBe(false);
    expect(gzPill?.querySelector('[data-testid="map-pill-story-badge"]')?.textContent).toContain(
      "Story 1"
    );
    expect(customsPill?.classList.contains("is-dimmed")).toBe(true);
    expect(container.querySelector(".nrc-dossier-strip")).toBeNull();

    // Switching raidPrepMode to Scav mounts ScavRunPanel inside DashboardView
    act(() => appStore.setRaidPrepMode("scav"));
    expect(container.textContent).toContain("Scav");

    // Rendering DashboardView in stash & profile modes routes cleanly across tabs
    const dashMount = mountComponent(
      <DashboardView
        mode="stash"
        tab="items"
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        traderStatusById={new Map()}
        inventoryStacks={[]}
        hideoutProgress={makeHideoutSnapshot()}
        skillGroups={[]}
      />
    );
    expect(dashMount.container.querySelector(".nrc-dashboard-view")).not.toBeNull();
    for (const [mode, tab] of [
      ["stash", "hideout"],
      ["stash", "gunsmith"],
      ["dossier", "overview"],
      ["dossier", "kappa"],
      ["dossier", "achievements"],
    ] as const) {
      dashMount.rerender(
        <DashboardView
          mode={mode}
          tab={tab}
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          traderStatusById={new Map()}
          inventoryStacks={[]}
          hideoutProgress={makeHideoutSnapshot()}
          skillGroups={[]}
        />
      );
      expect(dashMount.container.querySelector(".nrc-dashboard-view")).not.toBeNull();
    }
    dashMount.unmount();
  });

  it("renders OverviewTab Prestige 1-6 ladder, conditional LeagueRank pill, configurable Flea Market milestone, pinned crafts, and operational readiness pills", () => {
    const nowUnix = Math.floor(Date.now() / 1000);
    const qXp = makeTask({
      taskId: "q-xp-push",
      title: "Customs Sweep",
      rewards: [{ type: "Experience", label: "XP", amount: 75_000 }],
      objectives: [
        makeObjective({
          objectiveId: "o-c",
          conditionId: "c-c",
          taskId: "q-xp-push",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
        }),
      ],
    });
    const pmcLevelCumulativeXp = Array.from({ length: 20 }, (_, i) => i * 10_000);
    const { built: taskIndex, meta } = makeTestIndex([qXp], {
      meta: { fleaMarketMinLevel: 10 },
    });
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-xp-push",
        status: TaskStatus.AvailableForFinish,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const hideout = makeHideoutSnapshot({
      hideoutFirPolicy: "mixed",
      areas: [makeHideoutArea({ type: 10, name: "Workbench", currentLevel: 1 })],
      activeCrafts: [
        {
          recipeId: "craft-active-now",
          areaType: 10,
          areaName: "Workbench",
          endProductTpl: TEST_ITEM_TPLS.WIRES,
          productLabel: "Wires",
          count: 2,
          startTimestampUnix: nowUnix - 600,
          productionTimeSeconds: 1800,
          completeTimeUnix: nowUnix + 1200,
          isReadyToCollect: false,
          isContinuous: false,
          isScavCase: false,
          isCultistCircle: false,
        },
        {
          recipeId: "craft-ready-now",
          areaType: 10,
          areaName: "Workbench",
          endProductTpl: TEST_ITEM_TPLS.BOLTS,
          productLabel: "Bolts",
          count: 2,
          startTimestampUnix: nowUnix - 2000,
          productionTimeSeconds: 1200,
          completeTimeUnix: nowUnix - 800,
          isReadyToCollect: true,
          isContinuous: false,
          isScavCase: false,
          isCultistCircle: false,
        },
      ],
      craftRecipes: [
        makeCraftRecipe({
          recipeId: "craft-salewa",
          areaType: 7,
          areaName: "Medstation",
          endProductTpl: TEST_ITEM_TPLS.SALEWA,
          endProductLabel: "Salewa first aid kit",
        }),
      ],
    });
    const stacks: RequiredItemInventoryStackDto[] = [
      { templateId: TEST_ITEM_TPLS.GASAN, count: 1, foundInRaid: true },
    ];
    const rqInstant = makeRepeatableTask({
      taskId: "rq-instant",
      title: "Immediate Customs Supply",
      endTimeUnix: nowUnix + 3600,
      objectives: [
        {
          objectiveId: "rq-o1",
          conditionId: "rq-c1",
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
    const rqCombat = makeRepeatableTask({
      taskId: "rq-combat",
      category: "Weekly",
      title: "Customs Scav Sweep",
      endTimeUnix: nowUnix + 86_400,
      objectives: [
        {
          objectiveId: "rq-o2",
          conditionId: "rq-c2",
          conditionType: "Elimination",
          text: "Eliminate 10 Scavs on Customs",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          requiredCount: 10,
          currentCount: 2,
          state: ObjectiveProgressState.InProgress,
        },
      ],
    });

    const profileWithLeague: TaskStatusProfileDto = {
      profileId: "p1",
      nickname: "Nyx",
      side: "Usec",
      level: 9,
      experience: 85_000,
      prestigeLevel: 2,
      leagueRank: 4,
      leagueMaxRank: 10,
      leagueRankName: "Gold IV",
      prestige: {
        currentLevel: 2,
        currentIconUrl: null,
        maxLevel: 6,
        nextTier: {
          level: 3,
          id: "prestige-3",
          name: "Prestige 3",
          iconUrl: null,
          metCount: 1,
          totalCount: 2,
          conditions: [
            { id: "c1", label: "PMC Level", current: 9, required: 55, isMet: false },
            { id: "c2", label: "Kappa", current: 1, required: 1, isMet: true },
          ],
          rewards: [
            { type: "Customization", label: "Prestige 3 Dogtag", amount: 1 },
            { type: "Item", label: "Prestige Poster", amount: 2 },
          ],
        },
        allTiers: [1, 2, 3, 4, 5, 6].map((lvl) => ({
          level: lvl,
          id: `prestige-${lvl}`,
          title: `Prestige ${lvl}`,
          iconUrl: null,
          conditionCount: 6,
          rewards: [{ type: "Customization", label: `Tier ${lvl} Crest`, amount: 1 }],
        })),
      },
    };

    const mounted = renderWithStore(
      <OverviewTab
        skillGroups={[]}
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        pmcLevelCumulativeXp={pmcLevelCumulativeXp}
        activeProfile={profileWithLeague}
        hideoutProgress={hideout}
        inventoryStacks={stacks}
        repeatableTasks={[rqCombat, rqInstant]}
        pinnedTaskIds={new Set(["q-xp-push"])}
        pinnedHideoutTargets={new Set(["10:2"])}
        pinnedCraftIds={new Set(["craft-salewa"])}
        t={t}
      />,
      {
        meta,
        taskIndex,
        statusMaps,
        inventoryStacks: stacks,
        pinnedTaskIds: new Set(["q-xp-push"]),
        pinnedHideoutTargets: new Set(["10:2"]),
        pinnedCraftIds: new Set(["craft-salewa"]),
      },
      { reset: true }
    );

    const text = mounted.container.textContent ?? "";
    expect(text).toContain("Prestige 2 / 6");
    expect(text).toContain("Prestige 3 Dogtag");
    expect(text).toContain("2× Prestige Poster");
    expect(text).toContain("Prestige Ladder (6 Tiers)");
    expect(mounted.container.querySelector(".nrc-league-rank-pill")?.textContent).toContain(
      "Gold IV (4/10)"
    );
    expect(mustQuery(mounted.container, ".nrc-forecast-milestones").textContent).toContain(
      "Flea Market (Lv 10)"
    );
    expect(text).toContain("Pinned Tasks & Hideout (3)");
    expect(text).toContain("Pinned Crafts (1)");
    expect(text).toContain("Salewa first aid kit");

    const opsRows = Array.from(mounted.container.querySelectorAll(".nrc-ops-row"));
    expect(opsRows).toHaveLength(2);
    expect(opsRows[0].classList.contains("is-instant")).toBe(true);
    expect(opsRows[0].textContent).toContain("Immediate Customs Supply");
    expect(opsRows[0].textContent).toContain("Instant Turn-In");
    expect(mustQuery(opsRows[0], ".nrc-ops-synergy-btn").textContent?.trim()).toBe(
      "Map Synergy (+1) · Customs"
    );
    expect(mustQuery(opsRows[0], ".nrc-ops-expiring-pill").textContent).toContain(
      "Expiring Soon · "
    );
    expect(opsRows[1].querySelector(".nrc-ops-expiring-pill")).toBeNull();

    // Omitting leagueRank hides the LeagueRank pill
    mounted.rerender(
      <OverviewTab
        skillGroups={[]}
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        activeProfile={{
          ...profileWithLeague,
          leagueRank: null,
          leagueMaxRank: null,
          leagueRankName: null,
        }}
        inventoryStacks={stacks}
        t={t}
      />
    );
    expect(mounted.container.querySelector(".nrc-league-rank-pill")).toBeNull();
  });

  it("handles RequiredItemsTab scopes, Shortage/Surplus exclusion, Shared disable, Story source reset, Accepted Items expand, FIR offers, and equipped pills", () => {
    const armbandTpls = Array.from({ length: 14 }, (_, idx) => `tpl-armband-${idx + 1}`);
    const armbandLabels = Array.from({ length: 14 }, (_, idx) => `Armband Variant ${idx + 1}`);
    const storyTpl = "65815f0e647e3d7246384e14";

    const qActive = makeTask({
      taskId: "q-active",
      title: "BP Depot",
      objectives: [
        makeHandoverObjective("q-active", 0, [TEST_ITEM_TPLS.HOSE], ["Corrugated hose"], 2, true),
        makeHandoverObjective("q-active", 1, armbandTpls, armbandLabels, 3, true),
        makeHandoverObjective("q-active", 2, [TEST_ITEM_TPLS.GASAN], ["Gas analyzer"], 1, true),
      ],
    });
    const qLocked = makeTask({
      taskId: "q-locked",
      title: "Later Chain Task",
      objectives: [
        makeHandoverObjective("q-locked", 0, [TEST_ITEM_TPLS.BOLTS], ["Screw nuts"], 2, false),
      ],
    });
    const qPinnedLocked = makeTask({
      taskId: "q-pinned-locked",
      title: "Pinned Future Task",
      objectives: [
        makeHandoverObjective(
          "q-pinned-locked",
          0,
          [TEST_ITEM_TPLS.SALEWA],
          ["Salewa first aid kit"],
          2,
          true
        ),
      ],
    });

    const traderOffers: Record<string, TraderItemOfferDto[]> = {
      [TEST_ITEM_TPLS.HOSE]: [
        {
          assortId: "offer-hose",
          itemTpl: TEST_ITEM_TPLS.HOSE,
          traderId: TEST_TRADER_IDS.THERAPIST,
          traderName: "Therapist",
          loyaltyLevel: 1,
          isBarter: false,
          costs: [
            {
              templateId: TEST_ITEM_TPLS.ROUBLES,
              label: "Roubles",
              count: 24_500,
              isCurrency: true,
            },
          ],
        },
      ],
    };
    const { built: taskIndex, meta } = makeTestIndex([qActive, qLocked, qPinnedLocked], {
      meta: { traderOffers },
    });
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-active", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      { taskId: "q-locked", status: TaskStatus.Locked, completedConditionIds: [], objectives: [] },
      {
        taskId: "q-pinned-locked",
        status: TaskStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const wbStage2 = {
      level: 2,
      description: "Workbench Lv2",
      requirements: [
        {
          kind: "Item",
          display: "Corrugated hose",
          required: 2,
          current: 1,
          isMet: false,
          requiresFoundInRaid: false,
          templateId: TEST_ITEM_TPLS.HOSE,
        },
      ],
    };
    const hideout = makeHideoutSnapshot({
      hideoutFirPolicy: "mixed",
      areas: [
        makeHideoutArea({
          type: 10,
          name: "Workbench",
          currentLevel: 1,
          nextStage: wbStage2,
          upcomingStages: [wbStage2],
        }),
      ],
    });
    const stacks: RequiredItemInventoryStackDto[] = [
      { templateId: TEST_ITEM_TPLS.GASAN, count: 1, foundInRaid: true },
      { templateId: TEST_ITEM_TPLS.GASAN, count: 2, foundInRaid: false },
      { templateId: TEST_ITEM_TPLS.GASAN, count: 1, foundInRaid: false, equippedCount: 1 },
      { templateId: TEST_ITEM_TPLS.HOSE, count: 1, foundInRaid: true },
      { templateId: armbandTpls[0], count: 1, foundInRaid: true, equippedCount: 1 },
      { templateId: armbandTpls[1], count: 1, foundInRaid: true },
    ];
    const { storyIndex, storyStatus } = makeStoryFixture({
      storyIndex: {
        chapters: [
          {
            chapterId: "batya",
            order: 1,
            name: "Batya",
            description: "Field chapter",
            noteCount: 0,
            failPointCount: 0,
            majorEvidenceIds: [],
            steps: [
              makeStoryStep({
                stepId: "step-batya-1",
                chapterId: "batya",
                objectives: [
                  {
                    conditionId: "cond-folders",
                    conditionType: "HandoverItem",
                    text: "Hand over Blue Folders",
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
                    requiredItems: [
                      {
                        targetItemTpls: [storyTpl],
                        targetItemLabels: ["TerraGroup 'Blue Folders' materials"],
                        quantity: 2,
                        foundInRaid: true,
                        targetMatch: "Exact",
                      },
                    ],
                  },
                ],
              }),
            ],
          },
        ],
      },
      storyStatus: {
        stepStatuses: {
          "step-batya-1": {
            stepId: "step-batya-1",
            status: TaskStatus.Started,
            completedConditionIds: [],
            conditionProgress: {},
          },
        },
      },
    });
    const openChapterSpy = vi.spyOn(appStore, "openStoryChapter");

    const { container } = renderWithStore(
      <RequiredItemsTab
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        inventoryStacks={stacks}
        hideoutProgress={hideout}
        locale="en"
        t={t}
      />,
      {
        meta,
        taskIndex,
        statusMaps,
        inventoryStacks: stacks,
        hideoutProgress: hideout,
        storyIndex,
        storyStatus,
        pinnedTaskIds: new Set(["q-pinned-locked"]),
        traderStatusById: new Map([
          [
            TEST_TRADER_IDS.THERAPIST,
            makeTraderStatus(TEST_TRADER_IDS.THERAPIST, { loyaltyLevel: 2 }),
          ],
        ]),
      },
      { reset: true }
    );

    const getTitles = () =>
      Array.from(
        container.querySelectorAll(".nrc-item-row .nrc-task-row-title"),
        (el) => el.textContent?.trim() ?? ""
      );

    // Lookahead slider: Next Tier (1) -> Max Upgrade (4) -> Pinned Only -> Reset Filters
    expect(getTitles()).toContain("Corrugated hose");
    expect(getTitles()).toContain("Salewa first aid kit");
    expect(getTitles()).not.toContain("Screw nuts");

    act(() => findButtonByText(container, "Max Upgrade").click());
    expect(getTitles()).toContain("Screw nuts");

    // Selecting Story source filters to Story items, detail badge jumps to chapter, switching to Pinned resets filter
    const storyPill = mustQuery<HTMLButtonElement>(container, '[data-testid="items-source-story"]');
    act(() => storyPill.click());
    expect(getTitles()).toEqual(["TerraGroup 'Blue Folders' materials"]);
    act(() =>
      mustQuery<HTMLButtonElement>(container, '[data-testid="item-detail-story-badge"]').click()
    );
    expect(openChapterSpy).toHaveBeenCalledWith("batya", "chapters");

    act(() => findButtonByText(container, "Pinned Only").click());
    expect(container.querySelector('[data-testid="items-source-story"]')).toBeNull();
    expect(getTitles()).toEqual(["Salewa first aid kit"]);

    act(() => findButtonByText(container, "Reset Filters").click());
    expect(container.textContent).not.toContain("Reset Filters");

    // Mutual exclusion: Shortage Only <-> Surplus / Safe to Sell
    act(() => findButtonByText(container, /^Filters/).click());
    const shortageChk = findCheckboxByLabel(container, "Shortage Only");
    const surplusChk = findCheckboxByLabel(container, "Surplus / Safe to Sell");
    act(() => shortageChk.click());
    expect(shortageChk.checked).toBe(true);
    expect(surplusChk.checked).toBe(false);
    act(() => surplusChk.click());
    expect(surplusChk.checked).toBe(true);
    expect(shortageChk.checked).toBe(false);
    expect(getTitles()).toContain("Gas analyzer");

    // Shared checkbox disables when source=Tasks
    act(() => findButtonByText(container, "Reset Filters").click());
    const sharedChk = findCheckboxByLabel(container, "Shared (Task + Hideout)");
    act(() => sharedChk.click());
    expect(getTitles()).toEqual(["Corrugated hose"]);
    act(() => findButtonByText(container, /^Tasks$/).click());
    expect(sharedChk.disabled).toBe(true);
    expect(sharedChk.checked).toBe(false);
    act(() => findButtonByText(container, "Reset Filters").click());

    // Multi-TPL Accepted Items expand (8 -> 14) + equipped pill on accepted chip
    const listPane = mustQuery(container, ".nrc-items-list-pane");
    act(() => findButtonByText(listPane, /^Armband/).click());
    expect(container.querySelectorAll(".nrc-accepted-chip")).toHaveLength(8);
    expect(container.querySelectorAll(".nrc-accepted-chip.is-owned")).toHaveLength(2);
    expect(mustQuery(container, ".nrc-accepted-chip .nrc-equipped-pill").textContent?.trim()).toBe(
      "1 on PMC"
    );
    act(() => findButtonByText(container, "Show all 14 accepted items").click());
    expect(container.querySelectorAll(".nrc-accepted-chip")).toHaveLength(14);

    // Equipped-on-PMC surplus protection note on Gas analyzer
    act(() => findButtonByText(listPane, /^Gas analyzer/).click());
    expect(mustQuery(container, ".nrc-verdict-protected-note").textContent?.trim()).toBe(
      "1 equipped on PMC — protected from sell advice"
    );

    // Corrugated hose TraderOffersBadge with FIR warning note
    act(() => findButtonByText(listPane, /^Corrugated hose/).click());
    const offersCard = mustQuery(container, ".nrc-trader-offers-card");
    expect(offersCard.textContent).toContain("Therapist");
    expect(offersCard.textContent).toContain("₽24,500");
    expect(mustQuery(offersCard, ".nrc-trader-offers-fir-note").textContent).toContain(
      "not FIR hand-ins"
    );

    // Repeatable item demand responds to includeRepeatablesInItems toggle
    const repTpl = "tpl-helix-req";
    act(() =>
      appStore.applyTestState({
        includeRepeatablesInItems: true,
        repeatableTasks: [
          makeRepeatableTask({
            taskId: "rep-helix",
            title: "Radiator Exchange",
            endTimeUnix: 4_102_444_800,
            objectives: [
              {
                objectiveId: "o-rep-h",
                conditionId: "c-rep-h",
                conditionType: "HandoverItem",
                text: "Hand over 2 Radiator Helix",
                map: null,
                requiredCount: 2,
                currentCount: 0,
                state: ObjectiveProgressState.InProgress,
                requiredItems: [
                  {
                    targetItemTpls: [repTpl],
                    targetItemLabels: ["Radiator Helix"],
                    quantity: 2,
                    foundInRaid: true,
                    targetMatch: "Exact",
                  },
                ],
              },
            ],
          }),
        ],
      })
    );
    expect(getTitles()).toContain("Radiator Helix");
    act(() => appStore.setIncludeRepeatablesInItems(false));
    expect(getTitles()).not.toContain("Radiator Helix");
  });

  it("handles HideoutTab Hide Completed default, craft search, Pin Craft -> GlobalPinnedLootPanel, EFT 1.0 requirement kinds, and busy-tool crafts", async () => {
    installMockRaidBoardApi();
    await appStore.bootstrap();

    const { built: taskIndex, meta } = makeTestIndex([]);
    const statusMaps = buildLiveStatusMaps([]);
    const hideout = makeHideoutSnapshot({
      hideoutFirPolicy: "mixed",
      areas: [
        makeHideoutArea({
          type: 10,
          name: "Workbench",
          currentLevel: 1,
          maxLevel: 3,
          progress01: 0.33,
          nextStage: {
            level: 2,
            description: "Stage 2",
            requirements: [
              {
                kind: "PrestigeLevel",
                display: "Prestige 1",
                required: 1,
                current: 0,
                isMet: false,
                requiresFoundInRaid: false,
              },
              {
                kind: "HasItem",
                display: "Special Token",
                required: 1,
                current: 0,
                isMet: false,
                requiresFoundInRaid: false,
              },
              {
                kind: "GlobalVariable",
                display: "Story Flag",
                required: 1,
                current: 1,
                isMet: true,
                requiresFoundInRaid: false,
              },
              {
                kind: "GameVersion",
                display: "Unheard Edition",
                required: 1,
                current: 1,
                isMet: true,
                requiresFoundInRaid: false,
              },
            ],
          },
        }),
        makeHideoutArea({ type: 1, name: "Security", currentLevel: 3, maxLevel: 3, progress01: 1 }),
      ],
      craftRecipes: [
        makeCraftRecipe({
          recipeId: "craft-salewa",
          endProductTpl: TEST_ITEM_TPLS.SALEWA,
          endProductLabel: "Salewa first aid kit",
          count: 1,
          ingredients: [
            {
              templateId: "tpl-car",
              label: "Car first aid kit",
              count: 1,
              isTool: false,
              requiresFoundInRaid: false,
              inStashCount: 0,
            },
            {
              templateId: "tpl-band",
              label: "Aseptic bandage",
              count: 2,
              isTool: false,
              requiresFoundInRaid: false,
              inStashCount: 1,
            },
          ],
        }),
        makeCraftRecipe({
          recipeId: "craft-wires",
          endProductTpl: TEST_ITEM_TPLS.WIRES,
          endProductLabel: "Wires",
          count: 8,
          ingredients: [
            {
              templateId: "tpl-tool",
              label: "Multitool",
              count: 1,
              isTool: true,
              requiresFoundInRaid: false,
              inStashCount: 1,
              inActiveCraftCount: 1,
            },
            {
              templateId: "tpl-cord",
              label: "Powercord",
              count: 2,
              isTool: false,
              requiresFoundInRaid: false,
              inStashCount: 2,
            },
          ],
        }),
      ],
    });

    appStore.applyTestState({
      meta,
      taskIndex,
      statusMaps,
      hideoutProgress: hideout,
      pinnedCraftIds: new Set(),
    });

    function Harness() {
      useAppStore();
      return (
        <div>
          <GlobalPinnedLootPanel
            taskIndex={taskIndex}
            statusMaps={statusMaps}
            inventoryStacks={[]}
            hideoutProgress={hideout}
          />
          <HideoutTab
            hideoutProgress={hideout}
            taskIndex={taskIndex}
            statusMaps={statusMaps}
            locale="en"
            t={t}
          />
        </div>
      );
    }

    const { container } = mountComponent(<Harness />);

    // EFT 1.0 requirement kinds localized
    for (const label of ["Prestige Level", "Carry Item", "Story", "Game Edition"]) {
      expect(container.textContent).toContain(label);
    }

    // Hide Completed default ON hides maxed Security without showing redundant maxed-hidden counter
    const hideCompletedChk = findCheckboxByLabel(container, "Hide Completed");
    expect(hideCompletedChk.checked).toBe(true);
    expect(container.textContent).not.toContain("1 maxed hidden");
    const hideLockedChk = findCheckboxByLabel(container, "Hide Locked");
    expect(hideLockedChk.checked).toBe(false);
    const cardNames = () =>
      Array.from(container.querySelectorAll(".nrc-hideout-card strong"), (el) =>
        el.textContent?.trim()
      );
    expect(cardNames()).toEqual(["Workbench"]);
    act(() => hideCompletedChk.click());
    expect(cardNames()).toEqual(["Workbench", "Security"]);

    // Composable Hide Locked hides Workbench (unmet Prestige/Carry requirements) while leaving unlocked Security
    act(() => hideLockedChk.click());
    expect(cardNames()).toEqual(["Security"]);
    act(() => hideLockedChk.click());
    expect(cardNames()).toEqual(["Workbench", "Security"]);
    const workbenchCard = Array.from(
      container.querySelectorAll<HTMLElement>(".nrc-hideout-card")
    ).find((el) => el.textContent?.includes("Workbench"));
    act(() => workbenchCard?.click());

    // Station Crafts tab + search + busy tool indicator
    act(() => findButtonByText(container, /^Crafts \(2\)$/).click());
    const craftSearch = mustQuery<HTMLInputElement>(
      container,
      '.nrc-station-crafts-toolbar input[type="search"]'
    );
    act(() => {
      craftSearch.value = "powercord";
      craftSearch.dispatchEvent(new Event("input", { bubbles: true }));
    });
    const wiresCard = mustQuery(container, ".nrc-station-craft-card");
    expect(wiresCard.textContent).toContain("Wires");
    expect(wiresCard.classList.contains("is-ready")).toBe(false);
    expect(wiresCard.textContent).toContain("Tool in Active Craft");

    // Clear search and Pin Craft -> updates appStore and GlobalPinnedLootPanel
    act(() => {
      craftSearch.value = "";
      craftSearch.dispatchEvent(new Event("input", { bubbles: true }));
    });
    expect(container.querySelector(".nrc-global-loot-panel")).toBeNull();
    const salewaCard = Array.from(container.querySelectorAll(".nrc-station-craft-card")).find((c) =>
      c.textContent?.includes("Salewa first aid kit")
    )!;
    act(() => findButtonByText(salewaCard, "Pin Craft").click());

    expect(appStore.getState().pinnedCraftIds.has("craft-salewa")).toBe(true);
    const lootPanel = mustQuery(container, ".nrc-global-loot-panel");
    expect(mustQuery(lootPanel, ".nrc-global-craft-chip").textContent).toContain(
      "Workbench · Salewa first aid kit"
    );
    expect(lootPanel.textContent).toContain("Car first aid kit");
  });

  it("renders GunsmithTab Next Up fallback, missing part offers, Hardware Owned, equipped pills, sequential duplicate rows, bundle preset label, and Gunsmith Master group", () => {
    const mp133Tpl = "54491c4f4bdc2db1078b456c";
    const railTpl = "tpl-25-inch-rail";
    const tacCatId = "cat-tactical";

    const gs1 = makeTask({
      taskId: "gs-1",
      title: "Gunsmith - Part 1",
      traderId: TEST_TRADER_IDS.MECHANIC,
      taskType: "WeaponAssembly",
    });
    const gs2 = makeTask({
      taskId: "gs-2",
      title: "Gunsmith - Part 2",
      traderId: TEST_TRADER_IDS.MECHANIC,
      prerequisiteTaskIds: ["gs-1"],
      taskType: "WeaponAssembly",
      objectives: [
        makeObjective({
          objectiveId: "o-gs2",
          conditionId: "c-gs2",
          taskId: "gs-2",
          taskType: "WeaponAssembly",
          conditionText: "Modify MP-133",
          weaponAssembly: makeWeaponAssembly({
            targetItemTpls: [mp133Tpl],
            targetItemLabels: ["MP-133 12ga"],
            containsItemTpls: [railTpl, railTpl],
            containsItemLabels: ["M-LOK 2.5 inch rail", "M-LOK 2.5 inch rail"],
            requiredCategoryIds: [tacCatId, tacCatId],
            requiredCategoryLabels: ["Tactical device", "Tactical device"],
          }),
        }),
      ],
    });
    const gs3 = makeTask({
      taskId: "gs-3",
      title: "Gunsmith - Part 3",
      traderId: TEST_TRADER_IDS.MECHANIC,
      prerequisiteTaskIds: ["gs-2"],
      taskType: "WeaponAssembly",
    });
    const gsm1 = makeTask({
      taskId: "gsm-1",
      title: "Gunsmith Master - Part 1",
      traderId: TEST_TRADER_IDS.MECHANIC,
      taskType: "WeaponAssembly",
    });

    const traderOffers: Record<string, TraderItemOfferDto[]> = {
      [mp133Tpl]: [
        {
          assortId: "off-mp",
          itemTpl: mp133Tpl,
          traderId: TEST_TRADER_IDS.PRAPOR,
          traderName: "Prapor",
          loyaltyLevel: 1,
          isBarter: false,
          costs: [
            {
              templateId: TEST_ITEM_TPLS.ROUBLES,
              label: "Roubles",
              count: 22_000,
              isCurrency: true,
            },
          ],
        },
      ],
      [railTpl]: [
        {
          assortId: "off-rail",
          itemTpl: railTpl,
          traderId: TEST_TRADER_IDS.MECHANIC,
          traderName: "Mechanic",
          loyaltyLevel: 1,
          isBarter: false,
          bundleItemTpl: "tpl-preset",
          bundleItemLabel: "M4A1 SOPMOD II Preset",
          costs: [
            {
              templateId: TEST_ITEM_TPLS.ROUBLES,
              label: "Roubles",
              count: 4_800,
              isCurrency: true,
            },
          ],
        },
      ],
    };
    const { built: taskIndex } = makeTestIndex([gs1, gs2, gs3, gsm1], { meta: { traderOffers } });

    // Locked Next Up fallback (gs1 done, gs2 & gs3 locked) + missing part offers
    const { built: lockedIndex, meta: lockedMeta } = makeTestIndex([gs1, gs2, gs3], {
      meta: { traderOffers },
    });
    const lockedStatus = buildLiveStatusMaps([
      { taskId: "gs-1", status: TaskStatus.Success, completedConditionIds: [], objectives: [] },
      { taskId: "gs-2", status: TaskStatus.Locked, completedConditionIds: [], objectives: [] },
      { taskId: "gs-3", status: TaskStatus.Locked, completedConditionIds: [], objectives: [] },
    ]);
    const mounted = renderWithStore(
      <GunsmithTab
        taskIndex={lockedIndex}
        statusMaps={lockedStatus}
        inventoryStacks={[]}
        categoryCounts={{}}
        t={t}
      />,
      {
        meta: lockedMeta,
        taskIndex: lockedIndex,
        statusMaps: lockedStatus,
        cashBalances: { rub: 100_000, usd: 0, eur: 0 },
      },
      { reset: true }
    );
    expect(mounted.container.textContent).toContain("Gunsmith - Part 2");
    expect(mounted.container.textContent).not.toContain("Gunsmith - Part 3");
    expect(mounted.container.textContent).toContain("Next Up");
    expect(mounted.container.textContent).toContain("M4A1 SOPMOD II Preset");
    expect(mounted.container.textContent).toContain("₽22,000");

    // Active gs-2 + available Gunsmith Master with 1 equipped MP-133, 1 rail, 1 tactical category -> sequential 1/1 then 0/1 rows & equipped pill
    const activeStatus = buildLiveStatusMaps([
      { taskId: "gs-1", status: TaskStatus.Success, completedConditionIds: [], objectives: [] },
      { taskId: "gs-2", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      {
        taskId: "gsm-1",
        status: TaskStatus.AvailableForStart,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const partialStacks: RequiredItemInventoryStackDto[] = [
      { templateId: mp133Tpl, count: 1, foundInRaid: false, equippedCount: 1 },
      { templateId: railTpl, count: 1, foundInRaid: false, equippedCount: 1 },
    ];
    const partialCats: Record<string, RequiredItemCategoryCountDto> = {
      [tacCatId]: { total: 1, fir: 0 },
    };
    mounted.rerender(
      <GunsmithTab
        taskIndex={taskIndex}
        statusMaps={activeStatus}
        inventoryStacks={partialStacks}
        categoryCounts={partialCats}
        t={t}
      />
    );
    expect(mounted.container.textContent).toContain("Gunsmith Master");
    expect(
      Array.from(
        mounted.container.querySelectorAll(".nrc-gunsmith-check-row .nrc-equipped-pill"),
        (el) => el.textContent?.trim()
      )
    ).toEqual(["on PMC (1 equipped)", "on PMC (1 equipped)"]);

    // Full hardware owned -> Hardware Owned (1) filter
    const fullStacks: RequiredItemInventoryStackDto[] = [
      { templateId: mp133Tpl, count: 1, foundInRaid: false },
      { templateId: railTpl, count: 2, foundInRaid: false },
    ];
    const fullCats: Record<string, RequiredItemCategoryCountDto> = {
      [tacCatId]: { total: 2, fir: 0 },
    };
    mounted.rerender(
      <GunsmithTab
        taskIndex={taskIndex}
        statusMaps={activeStatus}
        inventoryStacks={fullStacks}
        categoryCounts={fullCats}
        t={t}
      />
    );
    const hwBtn = findButtonByText(mounted.container, "Owned (1)");
    act(() => hwBtn.click());
    expect(hwBtn.getAttribute("aria-pressed")).toBe("true");
  });

  it("renders TradersKappaTab Collector checklist, Fence 3.0 threshold, Next-LL gaps, and Playable Now vs Locked Chain Kappa groups", () => {
    const collectorId = "5c51aac186f77432ea65c552";
    const qPlayable = makeTask({
      taskId: "q-playable",
      title: "Debut",
      traderId: TEST_TRADER_IDS.PRAPOR,
    });
    const qLocked = makeTask({
      taskId: "q-locked",
      title: "Punisher - Part 1",
      traderId: TEST_TRADER_IDS.PRAPOR,
      prerequisiteTaskIds: ["q-playable"],
    });
    const qCollector = makeTask({
      taskId: collectorId,
      title: "Collector",
      traderId: TEST_TRADER_IDS.FENCE,
      minLevel: 40,
      prerequisiteTaskIds: ["q-locked"],
      startRequirements: [
        { kind: "Level", compareMethod: ">=", value: 40 },
        { kind: "TraderLoyalty", traderId: TEST_TRADER_IDS.PRAPOR, compareMethod: ">=", value: 4 },
        {
          kind: "TraderLoyalty",
          traderId: TEST_TRADER_IDS.PEACEKEEPER,
          compareMethod: ">=",
          value: 4,
        },
        {
          kind: "TraderStanding",
          traderId: TEST_TRADER_IDS.FENCE,
          compareMethod: ">=",
          value: 3.0,
        },
      ],
      objectives: [
        makeHandoverObjective(collectorId, 0, ["tpl-firesteel"], ["Old firesteel"], 1, true),
        makeHandoverObjective(collectorId, 1, ["tpl-axe"], ["Antique axe"], 1, true),
      ],
    });

    const { built: taskIndex, meta } = makeTestIndex([qPlayable, qLocked, qCollector], {
      meta: {
        collectorTaskId: collectorId,
        traders: [
          makeTrader({
            traderId: TEST_TRADER_IDS.PRAPOR,
            name: "Prapor",
            order: 0,
            loyaltyThresholds: [
              { loyaltyLevel: 1, minLevel: 1, minSalesSum: 0, minStanding: 0 },
              { loyaltyLevel: 2, minLevel: 15, minSalesSum: 750_000, minStanding: 0.2 },
            ],
          }),
          makeTrader({
            traderId: TEST_TRADER_IDS.PEACEKEEPER,
            name: "Peacekeeper",
            order: 1,
            loyaltyThresholds: [
              { loyaltyLevel: 1, minLevel: 1, minSalesSum: 0, minStanding: 0 },
              { loyaltyLevel: 2, minLevel: 10, minSalesSum: 11_000, minStanding: 0 },
            ],
          }),
          makeTrader({ traderId: TEST_TRADER_IDS.FENCE, name: "Fence", order: 2 }),
        ],
      },
    });
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-playable",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      { taskId: "q-locked", status: TaskStatus.Locked, completedConditionIds: [], objectives: [] },
      { taskId: collectorId, status: TaskStatus.Locked, completedConditionIds: [], objectives: [] },
    ]);
    const traderStatusById = new Map<string, TaskStatusTraderInfoDto>([
      [
        TEST_TRADER_IDS.PRAPOR,
        makeTraderStatus(TEST_TRADER_IDS.PRAPOR, {
          loyaltyLevel: 1,
          salesSum: 120_000,
          standing: 0.1,
        }),
      ],
      [
        TEST_TRADER_IDS.PEACEKEEPER,
        makeTraderStatus(TEST_TRADER_IDS.PEACEKEEPER, {
          loyaltyLevel: 1,
          salesSum: 5_000,
          standing: 0.1,
        }),
      ],
      [
        TEST_TRADER_IDS.FENCE,
        makeTraderStatus(TEST_TRADER_IDS.FENCE, { loyaltyLevel: 1, standing: 1.85 }),
      ],
    ]);
    const stacks: RequiredItemInventoryStackDto[] = [
      { templateId: "tpl-axe", count: 1, foundInRaid: true },
    ];

    const { container } = renderWithStore(
      <TradersKappaTab
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        traderStatusById={traderStatusById}
        t={t}
      />,
      {
        meta,
        taskIndex,
        statusMaps,
        traderStatusById,
        inventoryStacks: stacks,
        activeProfile: { profileId: "p1", nickname: "Nyx", side: "Usec", level: 32 },
      },
      { reset: true }
    );

    const checklistText = mustQuery(container, ".nrc-collector-reqs-card").textContent ?? "";
    expect(checklistText).toContain("Collector Requirements");
    expect(checklistText).toContain("PMC Lv 32/40");
    expect(checklistText).toContain("Fence Rep 1.85/3.00");
    expect(checklistText).toContain("Collector Items: 1/2 FIR");
    expect(container.textContent).toContain("Collector: 3.00 · Max Rep: 6.00");

    // Clicking Collector Items chip expands the inline Collector FIR item checklist
    const itemsToggle = mustQuery<HTMLButtonElement>(container, ".nrc-collector-items-toggle");
    expect(itemsToggle.getAttribute("aria-expanded")).toBe("false");
    act(() => itemsToggle.click());
    expect(itemsToggle.getAttribute("aria-expanded")).toBe("true");
    expect(container.querySelectorAll(".nrc-collector-item-row")).toHaveLength(2);
    expect(container.textContent).toContain("Antique axe");
    expect(container.textContent).toContain("Old firesteel");

    const gapTexts = Array.from(
      container.querySelectorAll(".nrc-trader-ll-gap"),
      (el) => el.textContent ?? ""
    );
    expect(gapTexts.some((txt) => txt.includes("Next LL2:") && txt.includes("₽750k"))).toBe(true);
    expect(gapTexts.some((txt) => txt.includes("Next LL2:") && txt.includes("$11k"))).toBe(true);

    // Modern / compact Collector lists show locked tasks expanded by default on 1 screen
    const kappaGroups = Array.from(container.querySelectorAll(".nrc-kappa-group"));
    expect(kappaGroups).toHaveLength(2);
    expect(kappaGroups[0].textContent).toContain("Playable Now (1)");
    expect(kappaGroups[0].textContent).toContain("Debut");
    const lockedToggle = findButtonByText(kappaGroups[1], "Hide Locked / Upcoming");
    expect(lockedToggle.getAttribute("aria-expanded")).toBe("true");
    expect(kappaGroups[1].querySelectorAll(".nrc-kappa-card")).toHaveLength(2);
    expect(kappaGroups[1].textContent).toContain("Punisher - Part 1");
    act(() => lockedToggle.click());
    expect(lockedToggle.getAttribute("aria-expanded")).toBe("false");
    expect(kappaGroups[1].querySelectorAll(".nrc-kappa-card")).toHaveLength(0);
  });

  it("renders AchievementsTab non-classic Mythic rarity filter, single sort control, and Archived Event badge", () => {
    const { built: taskIndex } = makeTestIndex([]);
    const snapshot = makeAchievementsSnapshot([
      makeAchievementEntry({
        achievementId: "ach-unlocked",
        name: "First Raid",
        isUnlocked: true,
        unlockedAtUnix: 1_700_000_000,
        progressPercent: 100,
        rewards: [
          {
            type: "CustomizationDirect",
            label: "Hideout Customization: Predator Upper",
            amount: null,
          },
        ],
      }),
      makeAchievementEntry({
        achievementId: "ach-old",
        name: "Winter Miracle",
        isUnobtainable: true,
        index: 1,
      }),
      makeAchievementEntry({
        achievementId: "ach-mythic",
        name: "Terminal Survivor",
        rarity: "Mythic",
        index: 2,
        conditions: [
          {
            conditionId: "cond-block",
            conditionType: "Block",
            text: "Block",
            current: 0,
            target: 1,
            isComplete: false,
            mapId: null,
            mapName: null,
          },
        ],
      }),
    ]);

    const { container } = mountComponent(
      <AchievementsTab achievementsProgress={snapshot} taskIndex={taskIndex} locale="en" t={t} />
    );

    expect(
      mustQuery(container, '[data-achievement-id="ach-mythic"] .nrc-rarity-badge').textContent
    ).toBe("Mythic");
    // Internal Block sentinel conditions are never displayed as checklist rows
    expect(
      mustQuery(container, '[data-achievement-id="ach-mythic"]').querySelector(".nrc-ach-conds")
    ).toBeNull();
    const raritySelect = mustQuery<HTMLSelectElement>(
      container,
      'select[aria-label="All Rarities"]'
    );
    expect(Array.from(raritySelect.options, (o) => o.value)).toContain("mythic");

    const sortButtonsCount = Array.from(container.querySelectorAll("button")).filter((btn) =>
      btn.textContent?.includes("Closest to Complete")
    ).length;
    expect(sortButtonsCount).toBe(1);
    // Archived Event achievements are hidden by default until enabled in Settings
    expect(container.textContent).not.toContain("Winter Miracle");
    // No redundant double "Hideout: Hideout Customization:" prefix
    expect(container.textContent).not.toContain("Hideout: Hideout");

    act(() => appStore.setShowArchivedAchievements(true));
    expect(container.textContent).toContain("Winter Miracle");
    expect(container.textContent).toContain("Archived Event");

    // Pinning an achievement and filtering by Pinned Only works
    act(() => appStore.applyTestState({ pinnedAchievementIds: new Set(["ach-mythic"]) }));
    const pinnedOnlyChk = Array.from(container.querySelectorAll("label.nrc-toggle-chip"))
      .find((el) => el.textContent?.includes("Pinned Only"))
      ?.querySelector<HTMLInputElement>("input");
    expect(pinnedOnlyChk).toBeDefined();
    act(() => pinnedOnlyChk?.click());
    expect(container.querySelectorAll(".nrc-ach-card")).toHaveLength(1);
    expect(container.textContent).toContain("Terminal Survivor");
  });

  it("prioritizes standard LL1 Gunsmith builds over Gunsmith Master Part 1 for Next Up and collapses >4 achievement criteria", () => {
    const gsMp133 = makeTask({
      taskId: "gs-mp133",
      title: "Gunsmith - MP-133",
      traderId: TEST_TRADER_IDS.MECHANIC,
      taskType: "WeaponAssembly",
      minLevel: 1,
      questPool: {
        poolId: "pool-mech-ll1",
        traderId: TEST_TRADER_IDS.MECHANIC,
        loyaltyLevel: 1,
        waveThreshold: 0,
        poolTaskCount: 8,
        isMember: true,
      },
    });
    const gsm1 = makeTask({
      taskId: "gsm-1",
      title: "Gunsmith Master - Part 1",
      traderId: TEST_TRADER_IDS.MECHANIC,
      taskType: "WeaponAssembly",
      minLevel: 1,
      questPool: {
        poolId: "pool-mech-ll4",
        traderId: TEST_TRADER_IDS.MECHANIC,
        loyaltyLevel: 4,
        waveThreshold: 4,
        poolTaskCount: 8,
        isMember: true,
      },
    });
    const { built: taskIndex } = makeTestIndex([gsm1, gsMp133]);
    const statusMaps = buildLiveStatusMaps([
      { taskId: "gsm-1", status: TaskStatus.Locked, completedConditionIds: [], objectives: [] },
      { taskId: "gs-mp133", status: TaskStatus.Locked, completedConditionIds: [], objectives: [] },
    ]);

    const gsMount = mountComponent(
      <GunsmithTab taskIndex={taskIndex} statusMaps={statusMaps} inventoryStacks={[]} t={t} />
    );
    expect(gsMount.container.textContent).toContain("Gunsmith - MP-133");
    expect(gsMount.container.textContent).not.toContain("Gunsmith Master - Part 1");
    expect(gsMount.container.textContent).toContain("Next Up");
    gsMount.unmount();

    const traveler = makeAchievementEntry({
      achievementId: "ach-traveler",
      name: "Traveler",
      rarity: "Seasonal",
      conditions: Array.from({ length: 6 }, (_, i) => ({
        conditionId: `c-${i + 1}`,
        conditionType: "VisitPlace",
        text: `Visit Map ${i + 1}`,
        current: 0,
        target: 1,
        isComplete: false,
        mapId: null,
        mapName: null,
      })),
    });
    const achMount = mountComponent(
      <AchievementsTab
        achievementsProgress={makeAchievementsSnapshot([traveler])}
        taskIndex={taskIndex}
        locale="en"
        t={t}
      />
    );
    expect(achMount.container.querySelector(".nrc-ach-summary-rarities")?.textContent).toContain(
      "Seasonal 0/1"
    );
    expect(achMount.container.querySelectorAll(".nrc-ach-cond-row")).toHaveLength(4);
    act(() => findButtonByText(achMount.container, "Show all 6 criteria").click());
    expect(achMount.container.querySelectorAll(".nrc-ach-cond-row")).toHaveLength(6);
    achMount.unmount();

    // GunsmithTab scrubs raw 24-hex_name taskName from Wiki link href
    const qHexGunsmith = makeTask({
      taskId: "5ac23c6186f7741247042bad",
      taskName: "5ac23c6186f7741247042bad_name",
      title: "Gunsmith - MP-133",
      traderId: TEST_TRADER_IDS.MECHANIC,
      taskType: "WeaponAssembly",
    });
    const { built: hexIndex, meta: hexMeta } = makeTestIndex([qHexGunsmith], {
      meta: {
        traders: [
          makeTrader({ traderId: TEST_TRADER_IDS.MECHANIC, name: "Mechanic", order: 0 }),
          makeTrader({
            traderId: "656f0f98d80a697f855d34b1",
            name: "BTR Driver",
            slug: "btr-driver",
            order: 1,
          }),
        ],
      },
    });
    const hexStatus = buildLiveStatusMaps([
      {
        taskId: "5ac23c6186f7741247042bad",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const wikiMount = renderWithStore(
      <GunsmithTab taskIndex={hexIndex} statusMaps={hexStatus} inventoryStacks={[]} t={t} />,
      { meta: hexMeta, taskIndex: hexIndex, statusMaps: hexStatus },
      { reset: true }
    );
    const wikiLink = mustQuery<HTMLAnchorElement>(wikiMount.container, 'a[href*="fandom.com"]');
    expect(wikiLink.href).toContain("Gunsmith_-_MP-133");
    expect(wikiLink.href).not.toContain("5ac23c6186f7741247042bad");
    wikiMount.unmount();

    // TradersKappaTab renders "Meet BTR Driver in raid" instead of repeating "Locked" twice
    const btrTraderMap = new Map([
      [
        "656f0f98d80a697f855d34b1",
        makeTraderStatus("656f0f98d80a697f855d34b1", { unlocked: false }),
      ],
    ]);
    const btrMount = renderWithStore(
      <TradersKappaTab
        taskIndex={hexIndex}
        statusMaps={hexStatus}
        traderStatusById={btrTraderMap}
        t={t}
      />,
      { meta: hexMeta, taskIndex: hexIndex, statusMaps: hexStatus, traderStatusById: btrTraderMap },
      { reset: true }
    );
    expect(btrMount.container.textContent).toContain("Meet BTR Driver in raid");
    btrMount.unmount();
  });

  it("hides Squad bar when solo and shows Squad overlap badge + map sorting with 2+ profiles", () => {
    const qCustoms = makeTask({
      taskId: "q-customs",
      title: "Checking",
      traderId: TEST_TRADER_IDS.PRAPOR,
      objectives: [
        makeObjective({
          objectiveId: "o-c",
          conditionId: "c-c",
          taskId: "q-customs",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
        }),
      ],
    });
    const { built: taskIndex, meta } = makeTestIndex([qCustoms], {
      meta: {
        maps: [
          { mapId: "bigmap", name: "Customs", order: 1, bannerUrl: null, isSynthetic: false },
          { mapId: "woods", name: "Woods", order: 2, bannerUrl: null, isSynthetic: false },
        ],
      },
    });
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-customs",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    // Solo (1 profile) -> Squad selector bar must not render.
    const soloMount = renderWithStore(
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
      {
        meta,
        taskIndex,
        statusMaps,
        selectedProfileId: "p-me",
        profiles: [{ profileId: "p-me", nickname: "Nyx", side: "Usec", level: 25 }],
      },
      { reset: true }
    );
    expect(soloMount.container.querySelector('[data-testid="squad-selector-bar"]')).toBeNull();
    soloMount.unmount();

    // Multi-profile with squad overlap on Woods -> Squad bar & Woods Squad +2 badge appear, Squad Overlap ranks Woods first.
    const coopMount = renderWithStore(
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
      {
        meta,
        taskIndex,
        statusMaps,
        selectedProfileId: "p-me",
        profiles: [
          { profileId: "p-me", nickname: "Nyx", side: "Usec", level: 25, isOnline: true },
          { profileId: "p-alex", nickname: "Alex", side: "Bear", level: 22, isOnline: true },
        ],
        squadProfileIds: ["p-alex"],
        squadMapSort: "squad_overlap",
        squadProgress: {
          apiVersion: "1.0.0",
          squadVersion: "sv-1",
          generatedAtUtc: "2026-06-15T12:00:00Z",
          members: [
            {
              profileId: "p-alex",
              nickname: "Alex",
              side: "Bear",
              level: 22,
              activeTasks: [
                {
                  taskId: "q-w1",
                  title: "Introduction",
                  traderId: TEST_TRADER_IDS.MECHANIC,
                  status: TaskStatus.Started,
                  mapIds: ["woods"],
                  remainingObjectives: [],
                  requiredKeyTpls: [],
                  neededFirItems: [],
                },
                {
                  taskId: "q-w2",
                  title: "Search Mission",
                  traderId: TEST_TRADER_IDS.PRAPOR,
                  status: TaskStatus.Started,
                  mapIds: ["woods"],
                  remainingObjectives: [],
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

    const squadBar = mustQuery(coopMount.container, '[data-testid="squad-selector-bar"]');
    expect(squadBar.textContent).toContain("Alex");
    const squadBadge = mustQuery(coopMount.container, '[data-testid="map-pill-squad-badge"]');
    expect(squadBadge.textContent).toContain("Squad +2");
    const mapNames = Array.from(
      coopMount.container.querySelectorAll(".nrc-raidprep-ranked-strip .nrc-raidprep-map-name"),
      (el) => el.textContent?.trim()
    );
    expect(mapNames[0]).toBe("Woods");
    coopMount.unmount();
  });
});
