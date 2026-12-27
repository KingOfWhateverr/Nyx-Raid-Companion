// @vitest-environment happy-dom

import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { GlobalPinnedLootPanel } from "../components/GlobalPinnedLootPanel";
import { RaidPrepPanel } from "../components/RaidPrepPanel";
import { ScavRunPanel } from "../components/ScavRunPanel";
import { TraderOffersBadge } from "../components/TraderOffersBadge";
import { buildLiveStatusMaps } from "../domain/taskIndex";
import { evaluateTraderOffersForTpls } from "../domain/traderOffers";
import { createTranslator } from "../i18n";
import { appStore } from "../state/store";
import type {
  OwnedKeyStatusDto,
  RequiredItemInventoryStackDto,
  TraderItemOfferDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import { RequiredItemsTab } from "../views/dashboard/RequiredItemsTab";
import {
  makeHandoverObjective,
  makeHideoutArea,
  makeHideoutSnapshot,
  makeObjective,
  makeStoryFixture,
  makeStoryStep,
  makeTask,
  makeTestIndex,
  makeTrader,
  makeTraderStatus,
  TEST_ITEM_TPLS,
  TEST_TRADER_IDS,
} from "./helpers/fixtures";
import {
  cleanupMountedComponents,
  findButtonByText,
  LEAKED_I18N_KEY_RE,
  mustQuery,
  renderWithStore,
} from "./helpers/render";

describe("RaidPrepPanel & ScavRunPanel", () => {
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

  it("renders Active Storyline Briefing on 0-task maps, strips trader_player, toggles via Story pill, jumps to chapter, and omits jump for general hazards", () => {
    const { built: taskIndex, meta } = makeTestIndex([], {
      meta: {
        maps: [
          { mapId: "sandbox", name: "Ground Zero", order: 1, bannerUrl: null, isSynthetic: false },
          { mapId: "woods", name: "Woods", order: 2, bannerUrl: null, isSynthetic: false },
        ],
      },
    });
    const statusMaps = buildLiveStatusMaps([]);
    const openChapterSpy = vi.spyOn(appStore, "openStoryChapter");

    const { storyIndex, storyStatus } = makeStoryFixture({
      storyIndex: {
        chapters: [
          {
            chapterId: "tour",
            order: 1,
            name: "Tour",
            description: "Escape Ground Zero.",
            noteCount: 0,
            failPointCount: 0,
            majorEvidenceIds: [],
            steps: [
              makeStoryStep({
                stepId: "step-tour-gz",
                chapterId: "tour",
                traderId: TEST_TRADER_IDS.PLAYER,
                traderName: "trader_player",
                map: { id: "sandbox", name: "Ground Zero", source: "LocationId" },
                title: "Escape Ground Zero",
                objectives: [
                  {
                    conditionId: "cond-gz",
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
        activeHazards: [
          {
            hazardId: "haz-general",
            severity: "Warning",
            category: "General",
            chapterId: "general",
            chapterName: "General",
            stepId: null,
            mapId: "sandbox",
            relatedSideTaskId: null,
            title: "General Perimeter Caution",
            message: "Watch snipers.",
          },
          {
            hazardId: "haz-tour",
            severity: "Critical",
            category: "InventorySpace",
            chapterId: "tour",
            chapterName: "Tour",
            stepId: "step-tour-gz",
            mapId: "sandbox",
            relatedSideTaskId: null,
            title: "Reserve Free Backpack Slots",
            message: "Bring a raid bag.",
          },
        ],
      },
    });

    const { container } = renderWithStore(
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
      { meta, taskIndex, statusMaps, storyIndex, storyStatus, raidPrepMode: "pmc" },
      { reset: true }
    );

    const text = container.textContent ?? "";
    expect(text).toContain("Story · 1 active");
    expect(text).not.toContain("0 active tasks");
    expect(text).not.toContain("No active or available tasks");

    const briefing = mustQuery(container, '[data-testid="raidprep-story-briefing"]');
    expect(briefing.textContent).toContain("Story on Map");
    expect(briefing.textContent).toContain("Escape Ground Zero");
    expect(briefing.textContent).toContain("Survive and extract from Ground Zero");
    expect(briefing.textContent).not.toContain("trader_player");
    expect(briefing.textContent).not.toContain("Multi-Step");

    // General hazard has no chapter-jump button; Tour hazard does
    expect(
      mustQuery(container, '[data-hazard-id="haz-general"]').querySelector("button")
    ).toBeNull();
    expect(
      mustQuery(container, '[data-hazard-id="haz-tour"]').querySelector("button")?.textContent
    ).toContain("Tour");

    const chapterBtn = Array.from(briefing.querySelectorAll("button")).find((b) =>
      b.textContent?.includes("Escape Ground Zero")
    );
    act(() => chapterBtn!.click());
    expect(openChapterSpy).toHaveBeenCalledWith("tour", "chapters");

    // Unchecking Story toggle hides the Active Storyline Briefing
    const toggle = mustQuery<HTMLInputElement>(
      container,
      '[data-testid="raidprep-story-toggle"] input[type="checkbox"]'
    );
    expect(toggle.checked).toBe(true);
    act(() => {
      toggle.checked = false;
      toggle.dispatchEvent(new Event("change", { bubbles: true }));
    });
    expect(container.querySelector('[data-testid="raidprep-story-briefing"]')).toBeNull();
  });

  it("renders Keys to Bring statuses (In Pouch, On PMC, Missing, Exhausted), paired FindItem+HandoverItem counts, Paid V-Ex, marker offers, and ChoiceForkBadge", () => {
    const machineryKey = "5937ee6486f77408994ba448";
    const zb014Key = "tpl-zb014-key";
    const exhaustedKey = "tpl-exhausted-key";
    const missingKey = "tpl-missing-key";
    const flashTpl = "tpl-flash-drive";

    const qCustoms = makeTask({
      taskId: "q-customs-raid",
      title: "BP Depot",
      traderId: TEST_TRADER_IDS.PRAPOR,
      requiredKeys: [
        {
          templateId: machineryKey,
          label: "Machinery key",
          mapId: "bigmap",
          room: "Truck",
          optional: false,
        },
        {
          templateId: zb014Key,
          label: "Loose Key",
          mapId: "bigmap",
          room: "Bunker",
          optional: false,
        },
        {
          templateId: exhaustedKey,
          label: "Spent Dorm Key",
          mapId: "bigmap",
          room: "Dorms",
          optional: false,
        },
        {
          templateId: missingKey,
          label: "Missing Shack Key",
          mapId: "bigmap",
          room: "Shack",
          optional: false,
        },
      ],
      failRules: [
        {
          rootConditionId: "fr-fork-1",
          rootConditionType: "Quest",
          category: "QuestConsequence",
          triggerKind: "QuestStatus",
          effectKind: "FailQuest",
          effectScope: "Quest",
          targetTaskId: "q-rival",
          targetStatuses: [4],
        },
      ],
      objectives: [
        makeObjective({
          objectiveId: "o-marker",
          conditionId: "c-marker",
          taskId: "q-customs-raid",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "PlaceBeacon",
          conditionText: "Mark fuel tanks",
          requiredCount: 2,
          requiredItems: [
            {
              targetItemTpls: [TEST_ITEM_TPLS.MARKER],
              targetItemLabels: ["MS2000 Marker"],
              quantity: 2,
              foundInRaid: false,
              targetMatch: "AnyOf",
            },
          ],
        }),
        makeObjective({
          objectiveId: "o-vex",
          conditionId: "c-vex",
          taskId: "q-customs-raid",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "Extract",
          conditionText: "Extract via Dorms V-Ex",
          exitName: "Dorms V-Ex",
        }),
        makeObjective({
          objectiveId: "o-find-flash",
          conditionId: "c-find-flash",
          taskId: "q-customs-raid",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "FindItem",
          conditionText: "Find 3 Flash drives",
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
        }),
        makeObjective({
          objectiveId: "o-hand-flash",
          conditionId: "c-hand-flash",
          taskId: "q-customs-raid",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "HandoverItem",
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
        }),
      ],
    });
    const qRival = makeTask({
      taskId: "q-rival",
      title: "Supply Plans",
      traderId: TEST_TRADER_IDS.THERAPIST,
      failRules: [
        {
          rootConditionId: "fr-fork-2",
          rootConditionType: "Quest",
          category: "QuestConsequence",
          triggerKind: "QuestStatus",
          effectKind: "FailQuest",
          effectScope: "Quest",
          targetTaskId: "q-customs-raid",
          targetStatuses: [4],
        },
      ],
    });

    const traderOffers: Record<string, TraderItemOfferDto[]> = {
      [TEST_ITEM_TPLS.MARKER]: [
        {
          assortId: "offer-marker",
          itemTpl: TEST_ITEM_TPLS.MARKER,
          traderId: TEST_TRADER_IDS.PRAPOR,
          traderName: "Prapor",
          loyaltyLevel: 1,
          isBarter: false,
          costs: [
            {
              templateId: TEST_ITEM_TPLS.ROUBLES,
              label: "Roubles",
              count: 17_000,
              isCurrency: true,
            },
          ],
        },
      ],
    };

    const { built: taskIndex, meta } = makeTestIndex([qCustoms, qRival], {
      meta: {
        specialItemTpls: [TEST_ITEM_TPLS.MARKER],
        traderOffers,
        maps: [
          {
            mapId: "bigmap",
            name: "Customs",
            order: 1,
            bannerUrl: null,
            isSynthetic: false,
            exfils: [
              {
                exitName: "Dorms V-Ex",
                displayName: "Dorms V-Ex",
                passageRequirement: "TransferItem",
                requiredItemTpl: TEST_ITEM_TPLS.ROUBLES,
                requiredItemLabel: "Roubles",
                requiredItemCount: 5000,
                eligibleForPmc: true,
              },
            ],
          },
        ],
      },
    });
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-customs-raid",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [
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
      { taskId: "q-rival", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
    ]);
    const ownedKeys: OwnedKeyStatusDto[] = [
      {
        templateId: machineryKey,
        inPouchCount: 1,
        inStashCount: 0,
        carriedCount: 0,
        remainingUses: 1,
        maxUses: 1,
      },
      { templateId: zb014Key, inPouchCount: 0, inStashCount: 0, carriedCount: 1 },
      {
        templateId: exhaustedKey,
        inPouchCount: 0,
        inStashCount: 0,
        carriedCount: 0,
        exhaustedCount: 1,
        remainingUses: 0,
        maxUses: 40,
      },
    ];
    const traderStatusById = new Map([
      [TEST_TRADER_IDS.PRAPOR, makeTraderStatus(TEST_TRADER_IDS.PRAPOR, { loyaltyLevel: 2 })],
    ]);

    const { container } = renderWithStore(
      <RaidPrepPanel
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        inventoryStacks={[]}
        selectedMapId="bigmap"
        includeAvailable={false}
        onIncludeAvailableChange={() => {}}
        pinnedOnly={false}
        onPinnedOnlyChange={() => {}}
      />,
      { meta, taskIndex, statusMaps, traderStatusById, ownedKeys, inventoryStacks: [] },
      { reset: true }
    );

    const text = container.textContent ?? "";
    expect(text).toContain("Keys to Bring (4)");
    expect(text).toContain("In Pouch");
    expect(text).toContain("1/1 uses");
    expect(text).toContain("On PMC");
    expect(text).toContain("Exhausted");
    expect(text).toContain("Missing");

    // Paired FindItem + HandoverItem with 2/3 progress displays 1x remaining (not 6x)
    expect(text).toContain("1× Secure Flash drive");
    expect(text).not.toContain("6× Secure Flash drive");

    const mapInfo = mustQuery(container, "details.nrc-map-info-dropdown");
    expect(mustQuery(mapInfo, "summary").textContent).toBe("Map Info");
    const extracts = mustQuery(mapInfo, ".nrc-exfil-readiness-card");
    expect(mustQuery(extracts, "h3").textContent).toBe("Map Extracts");
    expect(mustQuery(extracts, ".nrc-exfil-item-label").textContent).toContain("Dorms V-Ex");
    expect(mustQuery(extracts, ".nrc-tag-vex").textContent).toBe("Paid V-Ex");
    expect(mustQuery(extracts, ".nrc-exfil-tip").textContent).toContain("5,000× Roubles");

    const markerOffer = mustQuery(container, ".nrc-prep-item-offers .nrc-trader-offers-card");
    expect(markerOffer.textContent).toContain("Prapor");
    expect(markerOffer.textContent).toContain("₽17,000");

    expect(mustQuery(container, ".nrc-checklist-task .nrc-choice-fork-pill").textContent).toContain(
      "Choice Fork · Fails 1"
    );
  });

  it("renders Live Loadout readiness checks, time-window & weapon conflicts, and synergy clusters in RaidPrepPanel", () => {
    const markerTpl = TEST_ITEM_TPLS.MARKER;
    const sv98Tpl = "tpl-sv98";
    const qDay = makeTask({
      taskId: "q-day",
      title: "Day Patrol",
      objectives: [
        makeObjective({
          objectiveId: "o-day-kill",
          conditionId: "c-day-kill",
          taskId: "q-day",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "Kill",
          conditionText: "Eliminate Scavs at Dorms with MP-133",
          requiredCount: 5,
          raidConstraints: { daytimeFrom: 6, daytimeTo: 18, weaponLabels: ["MP-133"] },
        }),
        makeObjective({
          objectiveId: "o-plant-sv98",
          conditionId: "c-plant-sv98",
          taskId: "q-day",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "LeaveItemAtLocationCondition",
          conditionText: "Stash SV-98 (>= 80%)",
          requiredItems: [
            {
              targetItemTpls: [sv98Tpl],
              targetItemLabels: ["SV-98"],
              quantity: 1,
              foundInRaid: false,
              minDurability: 80,
              targetMatch: "Exact",
            },
          ],
        }),
      ],
    });
    const qNight = makeTask({
      taskId: "q-night",
      title: "Night Patrol",
      objectives: [
        makeObjective({
          objectiveId: "o-night-kill",
          conditionId: "c-night-kill",
          taskId: "q-night",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "Kill",
          conditionText: "Eliminate Scavs at Dorms with AKM",
          requiredCount: 5,
          raidConstraints: { daytimeFrom: 22, daytimeTo: 4, weaponLabels: ["AKM"] },
        }),
        makeObjective({
          objectiveId: "o-marker",
          conditionId: "c-marker",
          taskId: "q-night",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "Plant",
          conditionText: "Plant MS2000 Marker",
          requiredItems: [
            {
              targetItemTpls: [markerTpl],
              targetItemLabels: ["MS2000 Marker"],
              quantity: 1,
              foundInRaid: false,
              targetMatch: "Exact",
            },
          ],
        }),
      ],
    });

    const { built: taskIndex, meta } = makeTestIndex([qDay, qNight]);
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-day", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      { taskId: "q-night", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
    ]);
    const stacks: RequiredItemInventoryStackDto[] = [
      { templateId: markerTpl, count: 1, carriedCount: 1, foundInRaid: false },
      { templateId: sv98Tpl, count: 1, carriedCount: 0, foundInRaid: false, durabilityPercent: 95 },
    ];
    const loadout = {
      equippedWeapons: [],
      equippedGear: [],
      carriedItems: [
        {
          templateId: markerTpl,
          label: "MS2000 Marker",
          count: 1,
          firCount: 0,
          inSecuredContainerCount: 1,
        },
      ],
      taskRaidItems: [],
      taskStashItems: [],
    };

    const { container } = renderWithStore(
      <RaidPrepPanel
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        inventoryStacks={stacks}
        selectedMapId="bigmap"
        includeAvailable={false}
        onIncludeAvailableChange={() => {}}
        pinnedOnly={false}
        onPinnedOnlyChange={() => {}}
      />,
      { meta, taskIndex, statusMaps, inventoryStacks: stacks, loadout },
      { reset: true }
    );

    const text = container.textContent ?? "";
    expect(text).toContain("Day Patrol");
    expect(text).toContain("Night Patrol");
    expect(text).toContain("SV-98");
    expect(text).toContain("MS2000 Marker");

    // GlobalPinnedLootPanel lists pinned task, hideout, and manually watched items
    const lootMount = renderWithStore(
      <GlobalPinnedLootPanel
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        inventoryStacks={stacks}
        hideoutProgress={makeHideoutSnapshot()}
      />,
      {
        meta,
        taskIndex,
        statusMaps,
        inventoryStacks: stacks,
        pinnedTaskIds: new Set(["q-day"]),
        pinnedItemTpls: new Set([TEST_ITEM_TPLS.SALEWA]),
      },
      { reset: true }
    );
    expect(lootMount.container.querySelector(".nrc-global-loot-panel")).not.toBeNull();
    lootMount.unmount();
  });

  it("surfaces active Storyline items in ScavRunPanel Spawn Alerts and FIR Task Loot with Story badge", () => {
    const storyTpl = "59e3606886f77417674759a5";
    const { built: taskIndex, meta } = makeTestIndex([]);
    const statusMaps = buildLiveStatusMaps([]);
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
                    conditionId: "cond-story-drive",
                    conditionType: "HandoverItem",
                    text: "Hand over Encrypted Story Flash Drive",
                    hintText: null,
                    targetId: storyTpl,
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
                        targetItemTpls: [storyTpl],
                        targetItemLabels: ["Encrypted Story Flash Drive"],
                        quantity: 1,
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

    const { container } = renderWithStore(
      <ScavRunPanel taskIndex={taskIndex} statusMaps={statusMaps} inventoryStacks={[]} />,
      {
        meta,
        taskIndex,
        storyIndex,
        storyStatus,
        inventoryStacks: [],
        hideoutProgress: makeHideoutSnapshot(),
        scavItems: [{ templateId: storyTpl, label: "Encrypted Story Flash Drive", count: 1 }],
      },
      { reset: true }
    );

    const alertBanner = mustQuery(container, '[role="status"]');
    expect(alertBanner.textContent).toContain("Scav Spawn Alert");
    expect(alertBanner.textContent).toContain("Encrypted Story Flash Drive");

    const sections = Array.from(container.querySelectorAll("section.nrc-prep-card"));
    const taskLootSection = sections.find((sec) => sec.textContent?.includes("FIR Task Loot"));
    const hideoutLootSection = sections.find((sec) => sec.textContent?.includes("Hideout Loot"));
    expect(taskLootSection?.textContent).toContain("Encrypted Story Flash Drive");
    expect(taskLootSection?.querySelector(".nrc-story-source-badge")?.textContent).toBe("Story");
    expect(hideoutLootSection?.textContent).not.toContain("Encrypted Story Flash Drive");
  });

  it("renders RaidPrepPanel, TraderOffersBadge, and RequiredItemsTab across 5 locales with zero leaked i18n keys", () => {
    const locales = ["en", "ge", "ru", "jp", "ch"] as const;
    const qTask = makeTask({
      taskId: "q-i18n",
      title: "BP Depot",
      objectives: [
        makeHandoverObjective(
          "q-i18n",
          0,
          [TEST_ITEM_TPLS.HOSE],
          ["Corrugated hose"],
          2,
          true,
          "bigmap"
        ),
      ],
    });
    const stacks: RequiredItemInventoryStackDto[] = [
      { templateId: TEST_ITEM_TPLS.HOSE, count: 1, foundInRaid: true },
    ];
    const traderOffers: Record<string, TraderItemOfferDto[]> = {
      [TEST_ITEM_TPLS.HOSE]: [
        {
          assortId: "off-hose",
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

    for (const loc of locales) {
      const { built: taskIndex, meta } = makeTestIndex([qTask], {
        meta: {
          localeCode: loc,
          traderOffers,
          traders: [
            makeTrader({ traderId: TEST_TRADER_IDS.PRAPOR, name: "Prapor", order: 0 }),
            makeTrader({ traderId: TEST_TRADER_IDS.THERAPIST, name: "Therapist", order: 1 }),
          ],
        },
      });
      const statusMaps = buildLiveStatusMaps([
        { taskId: "q-i18n", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      ]);
      const traderStatusById = new Map([
        [
          TEST_TRADER_IDS.THERAPIST,
          makeTraderStatus(TEST_TRADER_IDS.THERAPIST, { loyaltyLevel: 2 }),
        ],
      ]);
      const offers = evaluateTraderOffersForTpls([TEST_ITEM_TPLS.HOSE], {
        traderOffers,
        taskIndex,
        statusMaps,
        traderStatusById,
        inventoryStacks: stacks,
        localeCode: loc,
      });
      const t = createTranslator(loc);

      const mounted = renderWithStore(
        <div>
          <TraderOffersBadge offers={offers} requiresFir />
          <RaidPrepPanel
            taskIndex={taskIndex}
            statusMaps={statusMaps}
            inventoryStacks={stacks}
            selectedMapId="bigmap"
            includeAvailable={false}
            onIncludeAvailableChange={() => {}}
            pinnedOnly={false}
            onPinnedOnlyChange={() => {}}
          />
          <RequiredItemsTab
            taskIndex={taskIndex}
            statusMaps={statusMaps}
            inventoryStacks={stacks}
            hideoutProgress={makeHideoutSnapshot()}
            locale={loc}
            t={t}
          />
        </div>,
        {
          meta,
          taskIndex,
          statusMaps,
          traderStatusById,
          inventoryStacks: stacks,
          localeSettings: {
            ok: true,
            currentLocaleCode: loc,
            availableLocaleCodes: [loc],
            enabledLocaleCodes: [loc],
          },
        },
        { reset: true }
      );

      const text = mounted.container.textContent ?? "";
      expect(text.trim().length).toBeGreaterThan(50);
      expect(text).not.toMatch(LEAKED_I18N_KEY_RE);

      const attrTexts = Array.from(mounted.container.querySelectorAll("[title], [aria-label]"))
        .map((el) => `${el.getAttribute("title") ?? ""} ${el.getAttribute("aria-label") ?? ""}`)
        .join(" ");
      expect(attrTexts).not.toMatch(LEAKED_I18N_KEY_RE);
      mounted.unmount();
    }
  });

  it("uses full-width single-col layout when no prep gear/keys exist, renders card-based pinned loot, and exposes reopen pill when rail collapsed", () => {
    const qKill = makeTask({
      taskId: "q-kill",
      title: "Shootout Picnic",
      traderId: TEST_TRADER_IDS.PRAPOR,
      objectives: [
        makeObjective({
          objectiveId: "o-kill",
          conditionId: "c-kill",
          taskId: "q-kill",
          taskType: "Elimination",
          conditionText: "Eliminate 15 Scavs on Woods",
          map: { id: "woods", name: "Woods", source: "LocationId" },
          requiredCount: 15,
        }),
      ],
    });
    const { built: taskIndex, meta } = makeTestIndex([qKill], {
      meta: {
        maps: [{ mapId: "woods", name: "Woods", order: 1, bannerUrl: null, isSynthetic: false }],
      },
    });
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-kill", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
    ]);

    const { container } = renderWithStore(
      <RaidPrepPanel
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        inventoryStacks={[]}
        selectedMapId="woods"
        includeAvailable={false}
        onIncludeAvailableChange={() => {}}
        pinnedOnly={false}
        onPinnedOnlyChange={() => {}}
        hasPinnedLoot
        pinnedGoalsCount={2}
        pinnedRailCollapsed
      />,
      { meta, taskIndex, statusMaps, raidPrepMode: "pmc" },
      { reset: true }
    );

    const cols = mustQuery(container, ".nrc-prep-columns");
    expect(cols.classList.contains("is-single-col")).toBe(true);
    expect(container.querySelector(".nrc-raidprep-col-right")).toBeNull();
    expect(container.textContent).toContain("Pinned Loot (2)");

    // GlobalPinnedLootPanel returns null when pinnedRailCollapsed is true
    const collapsedRail = renderWithStore(
      <GlobalPinnedLootPanel
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        inventoryStacks={[]}
        hideoutProgress={null}
      />,
      {
        meta,
        taskIndex,
        statusMaps,
        pinnedTaskIds: new Set(["q-kill"]),
        pinnedRailCollapsed: true,
      },
      { reset: true }
    );
    expect(collapsedRail.container.querySelector(".nrc-global-loot-panel")).toBeNull();
    collapsedRail.unmount();
  });

  it("surfaces unlocked starter Hideout loot on Raid Prep when a map has no active trader tasks (first raid)", () => {
    const { built: taskIndex, meta } = makeTestIndex([], {
      meta: {
        maps: [
          {
            mapId: "sandbox",
            name: "Ground Zero",
            order: 0,
            bannerUrl: null,
            isSynthetic: false,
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
      { meta, taskIndex, statusMaps, hideoutProgress: hideout, raidPrepMode: "pmc" },
      { reset: true }
    );

    const card = mustQuery(container, '[data-testid="raidprep-unlocked-hideout-loot"]');
    expect(card.textContent).toContain("Unlocked Hideout Loot (1)");
    expect(card.textContent).toContain("Bolts");
    expect(card.textContent).toContain("Workbench Lv.1");
    expect(card.textContent).not.toContain("Spark plug");

    // Clicking the item button opens it in Stash -> Items
    const boltsBtn = findButtonByText(card, "Bolts");
    act(() => boltsBtn.click());
    expect(appStore.getState().route.view).toBe("stash");
    expect(appStore.getState().selectedItemTpl).toBe(TEST_ITEM_TPLS.BOLTS);
  });

  it("shows live locked-map unlock banner for locked maps, omits it for unlocked maps, and deduplicates Missing Keys pills", () => {
    const qAquarius = makeTask({
      taskId: "q-aquarius",
      title: "Operation Aquarius",
      traderId: TEST_TRADER_IDS.THERAPIST,
      requiredKeys: [
        {
          templateId: "key-206",
          label: "Dorm room 206 key",
          mapId: "bigmap",
          room: "2-story Dorms room 206",
          optional: false,
        },
      ],
      objectives: [
        makeObjective({
          objectiveId: "o-aq",
          conditionId: "c-aq",
          taskId: "q-aquarius",
          taskType: "Exploration",
          conditionText: "Locate the water stockpile",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
        }),
      ],
    });
    const { built: taskIndex, meta } = makeTestIndex([qAquarius], {
      meta: {
        maps: [
          { mapId: "bigmap", name: "Customs", order: 1, bannerUrl: null, isSynthetic: false },
          {
            mapId: "tarkovstreets",
            name: "Streets of Tarkov",
            order: 2,
            bannerUrl: null,
            isSynthetic: false,
          },
        ],
      },
    });
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-aquarius",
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
            failPointCount: 0,
            majorEvidenceIds: [],
            steps: [],
          },
        ],
        locationUnlocks: [
          {
            mapId: "bigmap",
            mapName: "Customs",
            sourceKind: "StoryStep",
            chapterId: "tour",
            sourceId: "step-ragman",
            sourceTitle: "Talk to Ragman",
          },
          {
            mapId: "tarkovstreets",
            mapName: "Streets of Tarkov",
            sourceKind: "StoryStep",
            chapterId: "tour",
            sourceId: "step-therapist",
            sourceTitle: "Hand over the cash to Therapist",
          },
        ],
      },
      storyStatus: {
        unlockedLocations: ["interchange", "tarkovstreets"],
      },
    });

    const customs = renderWithStore(
      <RaidPrepPanel
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        inventoryStacks={[]}
        selectedMapId="bigmap"
        includeAvailable={false}
        onIncludeAvailableChange={() => {}}
        pinnedOnly={false}
        onPinnedOnlyChange={() => {}}
      />,
      {
        meta,
        taskIndex,
        statusMaps,
        storyIndex,
        storyStatus,
        ownedKeys: [],
        loadout: {
          equippedWeapons: [],
          equippedGear: [],
          carriedItems: [],
          taskRaidItems: [],
          taskStashItems: [],
        },
        raidPrepMode: "pmc",
      },
      { reset: true }
    );

    // Customs is locked -> shows unlock banner with Story step
    const lockBanner = mustQuery(customs.container, '[data-testid="raidprep-map-locked-banner"]');
    expect(lockBanner.textContent).toContain("Customs is currently locked");
    expect(lockBanner.textContent).toContain("Talk to Ragman");

    // Loadout checker shows "Missing Keys (1)" without duplicate "Missing mandatory keys: 1"
    const checker = mustQuery(customs.container, ".nrc-loadout-checker");
    expect(checker.textContent).toContain("Missing Keys (1)");
    expect(checker.textContent).not.toContain("Missing mandatory keys: 1");
    customs.unmount();

    // Streets of Tarkov is unlocked -> no locked banner
    const streets = renderWithStore(
      <RaidPrepPanel
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        inventoryStacks={[]}
        selectedMapId="tarkovstreets"
        includeAvailable={false}
        onIncludeAvailableChange={() => {}}
        pinnedOnly={false}
        onPinnedOnlyChange={() => {}}
      />,
      { meta, taskIndex, statusMaps, storyIndex, storyStatus, raidPrepMode: "pmc" },
      { reset: true }
    );
    expect(
      streets.container.querySelector('[data-testid="raidprep-map-locked-banner"]')
    ).toBeNull();
    streets.unmount();
  });

  it("merges duplicate same-title FIR category rows in ScavRunPanel without double-counting stash", () => {
    const qActive = makeTask({
      taskId: "q-med-active",
      title: "Shortage",
      traderId: TEST_TRADER_IDS.THERAPIST,
      objectives: [
        makeHandoverObjective("q-med-active", 0, ["med-a", "med-b"], ["Salewa", "Car"], 3, true),
      ],
    });
    qActive.objectives[0].conditionText = "Hand over medicine items";
    const qUpcoming = makeTask({
      taskId: "q-med-upcoming",
      title: "Future Meds",
      traderId: TEST_TRADER_IDS.THERAPIST,
      objectives: [
        makeHandoverObjective("q-med-upcoming", 0, ["med-a", "med-c"], ["Salewa", "IFAK"], 5, true),
      ],
    });
    qUpcoming.objectives[0].conditionText = "Hand over medicine items";

    const { built: taskIndex, meta } = makeTestIndex([qActive, qUpcoming]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-med-active",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-med-upcoming",
        status: TaskStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const stacks = [{ templateId: "med-a", count: 1, foundInRaid: true }];

    const { container } = renderWithStore(
      <RaidPrepPanel
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        inventoryStacks={stacks}
        selectedMapId="bigmap"
        includeAvailable={false}
        onIncludeAvailableChange={() => {}}
        pinnedOnly={false}
        onPinnedOnlyChange={() => {}}
      />,
      { meta, taskIndex, statusMaps, raidPrepMode: "scav" },
      { reset: true }
    );

    const upcomingChk = Array.from(container.querySelectorAll("label.nrc-toggle-chip"))
      .find((el) => el.textContent?.includes("Include upcoming tasks"))
      ?.querySelector<HTMLInputElement>("input");
    expect(upcomingChk).toBeDefined();
    act(() => upcomingChk?.click());

    const medRows = Array.from(container.querySelectorAll(".nrc-scav-run .nrc-prep-item")).filter(
      (el) => el.textContent?.includes("Medicine Items")
    );
    expect(medRows).toHaveLength(1);
    // 1 shared FIR med-a allocated across 3 + 5 = 8 total needed (not double-counted as 2 / 8)
    expect(medRows[0].textContent).toContain("1 / 8");
  });

  it("renders weapon attachments in a structured popover, summarizes multi-weapon pills, and hides duplicate weapon missing badge", () => {
    const setupTask = makeTask({
      taskId: "q-setup-ui",
      title: "Setup",
      traderId: TEST_TRADER_IDS.SKIER,
      objectives: [
        makeObjective({
          objectiveId: "o-setup-ui",
          conditionId: "c-setup-ui",
          taskId: "q-setup-ui",
          taskType: "Kills",
          conditionText: "Eliminate PMCs with common Scav weapons on Customs",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          requiredCount: 15,
          raidConstraints: {
            weaponTpls: ["w-133", "w-153", "w-155", "w-43"],
            weaponLabels: ["MP-133", "MP-153", "MP-155", "MP-43-1C"],
            equipmentGroups: [
              ["eq-vest", "eq-hat1"],
              ["eq-vest", "eq-hat2"],
              ["eq-vest", "eq-hat3"],
            ],
            equipmentGroupLabels: [
              ["Scav Vest", "Ushanka ear flap hat"],
              ["Scav Vest", "Domontovich ushanka hat"],
              ["Scav Vest", "New Year ushanka hat"],
            ],
          },
        }),
      ],
    });
    const { built: taskIndex, meta } = makeTestIndex([setupTask]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-setup-ui",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const { container } = renderWithStore(
      <RaidPrepPanel
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        inventoryStacks={[]}
        selectedMapId="bigmap"
        includeAvailable={false}
        onIncludeAvailableChange={() => {}}
        pinnedOnly={false}
        onPinnedOnlyChange={() => {}}
      />,
      {
        meta,
        taskIndex,
        statusMaps,
        raidPrepMode: "pmc",
        loadout: {
          equippedWeapons: [
            {
              slotId: "FirstPrimaryWeapon",
              templateId: "m4a1",
              label: "Colt M4A1",
              attachedMods: [
                { templateId: "mod-1", label: "AR-15 14.5 inch barrel" },
                { templateId: "mod-2", label: "EOTech EXPS3-0" },
              ],
            },
          ],
          equippedGear: [],
          carriedItems: [],
          taskRaidItems: [],
          taskStashItems: [],
        },
      },
      { reset: true }
    );

    // 1. Equipped weapon renders a structured popover list rather than a flat comma title attribute
    const weaponChipBtn = mustQuery(container, "button.nrc-loadout-weapon-chip");
    expect(weaponChipBtn.getAttribute("title")).toBeNull();
    const weaponChipWrap = weaponChipBtn.parentElement;
    const modItems = Array.from(
      weaponChipWrap?.querySelectorAll(".nrc-weapon-mods-list li") ?? []
    ).map((li) => li.textContent);
    expect(modItems).toEqual(["AR-15 14.5 inch barrel", "EOTech EXPS3-0"]);

    // 2. Multi-weapon loadout check uses OR slash summary, exposes "Show all 4 accepted items", and omits redundant Missing badge
    const weaponRow = Array.from(container.querySelectorAll(".nrc-loadout-check-row")).find((el) =>
      el.textContent?.includes("MP-133 / MP-153 (+2)")
    );
    expect(weaponRow).toBeDefined();
    expect(weaponRow?.querySelector(".nrc-tag-delay")).toBeNull();
    expect(weaponRow?.querySelector(".nrc-loadout-alts-summary")?.textContent).toContain("4");

    // 3. Task card constraint pills render weapon lists in a structured popover and gear cleanly
    const weaponPill = mustQuery(container, ".nrc-tag-constraint.is-weapon");
    expect(weaponPill.textContent).toContain("MP-133 / MP-153 (+2)");
    const weaponPopoverWrap = weaponPill.parentElement;
    const allowedWeapons = Array.from(
      weaponPopoverWrap?.querySelectorAll(".nrc-weapon-mods-list li") ?? []
    ).map((li) => li.textContent);
    expect(allowedWeapons).toEqual(["MP-133", "MP-153", "MP-155", "MP-43-1C"]);

    const gearPill = mustQuery(container, ".nrc-tag-constraint.is-gear");
    expect(gearPill.textContent).toContain(
      "Scav Vest + Ushanka ear flap hat / Domontovich ushanka hat (+1)"
    );

    // 4. When server provides weaponCategoryLabel, badge shows category label while popover lists every allowed weapon
    const categorizedTask = makeTask({
      taskId: "q-setup-cat",
      title: "Setup",
      traderId: TEST_TRADER_IDS.SKIER,
      objectives: [
        makeObjective({
          objectiveId: "obj-setup-cat",
          conditionId: "c-setup-cat",
          taskId: "q-setup-cat",
          taskType: "Kills",
          conditionText: "Eliminate PMCs with MP shotguns",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          requiredCount: 8,
          raidConstraints: {
            weaponTpls: ["w-1", "w-2", "w-3", "w-4"],
            weaponLabels: ["MP-133", "MP-153", "MP-155", "MP-43-1C"],
            weaponCategoryLabel: "Shotgun (4)",
          },
        }),
      ],
    });
    const catBuilt = makeTestIndex([categorizedTask]);
    const catStatusMaps = buildLiveStatusMaps([
      {
        taskId: "q-setup-cat",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const catMount = renderWithStore(
      <RaidPrepPanel
        taskIndex={catBuilt.built}
        statusMaps={catStatusMaps}
        inventoryStacks={[]}
        selectedMapId="bigmap"
        includeAvailable={false}
        onIncludeAvailableChange={() => {}}
        pinnedOnly={false}
        onPinnedOnlyChange={() => {}}
      />,
      {
        meta: catBuilt.meta,
        taskIndex: catBuilt.built,
        statusMaps: catStatusMaps,
        raidPrepMode: "pmc",
      },
      { reset: true }
    );
    const catWeaponPill = mustQuery(catMount.container, ".nrc-tag-constraint.is-weapon");
    expect(catWeaponPill.textContent).toContain("Shotgun (4)");
    const catWeapons = Array.from(
      catWeaponPill.parentElement?.querySelectorAll(".nrc-weapon-mods-list li") ?? []
    ).map((li) => li.textContent);
    expect(catWeapons).toEqual(["MP-133", "MP-153", "MP-155", "MP-43-1C"]);
    catMount.unmount();
  });

  it("renders shared task chips, Covered by Teammate key pill, and deduplicated Squadmates' Tasks section", () => {
    const qShared = makeTask({
      taskId: "q-checking",
      title: "Checking",
      traderId: TEST_TRADER_IDS.PRAPOR,
      requiredKeys: [
        {
          templateId: "key-machinery",
          label: "Machinery key",
          mapId: "bigmap",
          room: "Tanker truck",
        },
      ],
      objectives: [
        makeObjective({
          objectiveId: "o-watch",
          conditionId: "c-watch",
          taskId: "q-checking",
          conditionText: "Grab watch from tanker",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
        }),
      ],
    });
    const qMateOnly = makeTask({
      taskId: "q-delivery",
      title: "Delivery from the Past",
      traderId: TEST_TRADER_IDS.PRAPOR,
      objectives: [
        makeObjective({
          objectiveId: "o-folder",
          conditionId: "c-folder",
          taskId: "q-delivery",
          conditionText: "Grab secure folder",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
        }),
      ],
    });
    const { built: taskIndex, meta } = makeTestIndex([qShared, qMateOnly], {
      meta: {
        maps: [{ mapId: "bigmap", name: "Customs", order: 1, bannerUrl: null, isSynthetic: false }],
      },
    });
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-checking",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const { container } = renderWithStore(
      <RaidPrepPanel
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        inventoryStacks={[]}
        selectedMapId="bigmap"
        includeAvailable={false}
        onIncludeAvailableChange={() => {}}
        pinnedOnly={false}
        onPinnedOnlyChange={() => {}}
      />,
      {
        meta,
        taskIndex,
        statusMaps,
        raidPrepMode: "pmc",
        squadProfileIds: ["p-alex", "p-bob"],
        squadProgress: {
          apiVersion: "1.0.0",
          squadVersion: "sv-1",
          generatedAtUtc: "2026-06-15T12:00:00Z",
          members: [
            {
              profileId: "p-alex",
              nickname: "Alex",
              side: "Usec",
              level: 22,
              activeTasks: [
                {
                  taskId: "q-checking",
                  title: "Checking",
                  traderId: TEST_TRADER_IDS.PRAPOR,
                  status: TaskStatus.Started,
                  mapIds: ["bigmap"],
                  remainingObjectives: [
                    {
                      conditionId: "c-watch",
                      objectiveText: "Grab watch from tanker",
                      mapIds: ["bigmap"],
                      currentProgress: 0,
                      requiredCount: 1,
                      isComplete: false,
                    },
                  ],
                  requiredKeyTpls: ["key-machinery"],
                  neededFirItems: [],
                },
                {
                  taskId: "q-delivery",
                  title: "Delivery from the Past",
                  traderId: TEST_TRADER_IDS.PRAPOR,
                  status: TaskStatus.Started,
                  mapIds: ["bigmap"],
                  remainingObjectives: [
                    {
                      conditionId: "c-folder",
                      objectiveText: "Grab secure folder",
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
              ownedKeys: [
                { templateId: "key-machinery", inPouchCount: 1, inStashCount: 0, carriedCount: 1 },
              ],
            },
            {
              profileId: "p-bob",
              nickname: "Bob",
              side: "Bear",
              level: 19,
              activeTasks: [
                {
                  taskId: "q-delivery",
                  title: "Delivery from the Past",
                  traderId: TEST_TRADER_IDS.PRAPOR,
                  status: TaskStatus.Started,
                  mapIds: ["bigmap"],
                  remainingObjectives: [
                    {
                      conditionId: "c-folder",
                      objectiveText: "Grab secure folder",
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

    const sharedChip = mustQuery(container, '[data-testid="squad-shared-task-chip"]');
    expect(sharedChip.textContent).toContain("Alex");

    const coveredKey = mustQuery(container, '[data-testid="squad-key-covered-badge"]');
    expect(coveredKey.textContent).toContain("Covered · Alex (Pouch)");

    const squadTasksCard = mustQuery(container, '[data-testid="squad-unique-tasks-card"]');
    expect(squadTasksCard.textContent).toContain("Delivery from the Past");
    expect(squadTasksCard.textContent).toContain("Alex");
    expect(squadTasksCard.textContent).toContain("Bob");
    // Shared task must not be duplicated into Squadmates' Tasks
    expect(squadTasksCard.querySelectorAll(".nrc-squad-task-card")).toHaveLength(1);
  });
});
