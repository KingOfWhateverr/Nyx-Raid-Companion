// @vitest-environment happy-dom

import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { App } from "../App";
import { CommandSearchModal } from "../components/CommandSearchModal";
import { TaskDetailDrawer } from "../components/TaskDetailDrawer";
import { buildLiveStatusMaps } from "../domain/taskIndex";
import { createTranslator } from "../i18n";
import { appStore } from "../state/store";
import type { RequiredItemInventoryStackDto, TraderItemOfferDto } from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import { RequiredItemsTab } from "../views/dashboard/RequiredItemsTab";
import {
  makeAchievementEntry,
  makeAchievementsSnapshot,
  makeHandoverObjective,
  makeHideoutArea,
  makeHideoutSnapshot,
  makeObjective,
  makeRepeatableTask,
  makeStoryFixture,
  makeStoryStep,
  makeTask,
  makeTestIndex,
  TEST_TRADER_IDS,
} from "./helpers/fixtures";
import { installMockRaidBoardApi } from "./helpers/mockApi";
import {
  cleanupMountedComponents,
  mountComponent,
  mustQuery,
  renderWithStore,
  waitForStoreCondition,
} from "./helpers/render";

describe("CommandSearchModal & global overlay keyboard layering", () => {
  beforeEach(() => {
    window.localStorage.clear();
    window.sessionStorage.clear();
    window.history.replaceState(null, "", "/raidboard");
    if (typeof HTMLElement !== "undefined" && !HTMLElement.prototype.scrollIntoView) {
      HTMLElement.prototype.scrollIntoView = () => {};
    }
    appStore.resetForTest();
  });

  afterEach(() => {
    cleanupMountedComponents();
    appStore.destroy();
    vi.restoreAllMocks();
  });

  it("reports an item needed solely by an active Storyline step as Keep (never Safe to Sell)", () => {
    const storyTpl = "59e3606886f77417674759a5";
    const {
      built: taskIndex,
      meta,
      index,
    } = makeTestIndex([], {
      meta: { itemHandbook: { [storyTpl]: { icon: null, iconUrl: null, priceRub: 45_000 } } },
    });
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
                    conditionId: "cond-drive",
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
                    map: null,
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
    const inventoryStacks: RequiredItemInventoryStackDto[] = [
      { templateId: storyTpl, count: 1, foundInRaid: true, equippedCount: 0 },
    ];

    const { container } = renderWithStore(
      <CommandSearchModal open taskIndex={taskIndex} statusMaps={statusMaps} onClose={() => {}} />,
      {
        meta,
        tree: index,
        taskIndex,
        storyIndex,
        storyStatus,
        inventoryStacks,
        hideoutProgress: makeHideoutSnapshot(),
      },
      { reset: true }
    );

    const input = mustQuery<HTMLInputElement>(container, "input.nrc-command-input");
    act(() => {
      input.value = "Encrypted Story Flash Drive";
      input.dispatchEvent(new Event("input", { bubbles: true }));
    });

    const itemRow = Array.from(container.querySelectorAll(".nrc-command-item")).find((el) =>
      el.textContent?.includes("Encrypted Story Flash Drive")
    );
    expect(itemRow?.querySelector(".nrc-verdict-pill.is-keep")).not.toBeNull();
    expect(itemRow?.querySelector(".nrc-verdict-pill.is-sell")).toBeNull();
    expect(itemRow?.textContent).not.toMatch(/Safe to Sell/i);
  });

  it("honors includeRepeatablesInItems toggle and pinned BTR task variants in item sell-safety verdicts", () => {
    const repTpl = "tpl-helix";
    const btrVar1Tpl = "tpl-btr-v1";
    const btrVar2Tpl = "tpl-btr-v2";

    const qBtr1 = makeTask({
      taskId: "q-btr-hw-1",
      title: "Hot Wheels",
      traderId: TEST_TRADER_IDS.BTR_DRIVER,
      objectives: [makeHandoverObjective("q-btr-hw-1", 0, [btrVar1Tpl], ["BTR Alpha Module"], 1)],
    });
    const qBtr2 = makeTask({
      taskId: "q-btr-hw-2",
      title: "Hot Wheels",
      traderId: TEST_TRADER_IDS.BTR_DRIVER,
      objectives: [makeHandoverObjective("q-btr-hw-2", 0, [btrVar2Tpl], ["BTR Bravo Module"], 1)],
    });
    const { built: taskIndex, meta, index } = makeTestIndex([qBtr1, qBtr2]);
    const statusMaps = buildLiveStatusMaps([]);
    const repeatableTasks = [
      makeRepeatableTask({
        taskId: "rep-helix",
        title: "Radiator Exchange",
        traderId: TEST_TRADER_IDS.MECHANIC,
        traderName: "Mechanic",
        endTimeUnix: 4_102_444_800,
        objectives: [
          {
            objectiveId: "o-rep",
            conditionId: "c-rep",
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
    ];
    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: repTpl, count: 1, foundInRaid: true },
      { templateId: btrVar1Tpl, count: 1, foundInRaid: true },
      { templateId: btrVar2Tpl, count: 1, foundInRaid: true },
    ];

    const { container } = renderWithStore(
      <CommandSearchModal open taskIndex={taskIndex} statusMaps={statusMaps} onClose={() => {}} />,
      {
        meta,
        tree: index,
        taskIndex,
        statusMaps,
        hideoutProgress: makeHideoutSnapshot(),
        inventoryStacks: stash,
        repeatableTasks,
        includeRepeatablesInItems: true,
        pinnedTaskIds: new Set(["q-btr-hw-2"]),
      },
      { reset: true }
    );

    const input = mustQuery<HTMLInputElement>(container, ".nrc-command-input");
    const typeQuery = (q: string) =>
      act(() => {
        input.value = q;
        input.dispatchEvent(new Event("input", { bubbles: true }));
      });

    typeQuery("Radiator Helix");
    expect(
      container.querySelector(".nrc-command-results .nrc-verdict-pill.is-keep")
    ).not.toBeNull();

    act(() => appStore.setIncludeRepeatablesInItems(false));
    expect(
      container.querySelector(".nrc-command-results .nrc-verdict-pill.is-sell")
    ).not.toBeNull();

    typeQuery("BTR Bravo Module");
    expect(
      container.querySelector(".nrc-command-results .nrc-verdict-pill.is-keep")
    ).not.toBeNull();

    typeQuery("BTR Alpha Module");
    expect(
      container.querySelector(".nrc-command-results .nrc-verdict-pill.is-sell")
    ).not.toBeNull();
  });

  it("ingests barter-cost items, ranks exact item matches ahead of incidental mentions, preserves combobox focus on ArrowDown, and opens zero-demand verdict card", () => {
    const boltsTpl = "tpl-bolts-demand";
    const plexTpl = "tpl-barter-plex";
    const qBolts = makeTask({
      taskId: "q-bolts",
      title: "Workbench Supplies",
      objectives: [makeHandoverObjective("q-bolts", 0, [boltsTpl], ["Bolts"], 3)],
    });
    const qMention = makeTask({
      taskId: "q-mention",
      title: "Warehouse Recon",
      objectives: [
        makeObjective({
          objectiveId: "o-mention",
          conditionId: "c-mention",
          taskId: "q-mention",
          taskType: "VisitPlace",
          conditionText: "Inspect the shattered plexiglass booth on Customs",
        }),
      ],
    });
    const traderOffers: Record<string, TraderItemOfferDto[]> = {
      "tpl-altyn": [
        {
          assortId: "off-plex",
          traderId: TEST_TRADER_IDS.PRAPOR,
          traderName: "Prapor",
          itemTpl: "tpl-altyn",
          loyaltyLevel: 3,
          isBarter: true,
          costs: [{ templateId: plexTpl, label: "Plexiglass", count: 4, isCurrency: false }],
        },
      ],
    };

    const {
      built: taskIndex,
      meta,
      index,
    } = makeTestIndex([qBolts, qMention], {
      meta: {
        traderOffers,
        itemHandbook: { [plexTpl]: { priceRub: 18_500, icon: null, iconUrl: null } },
      },
    });
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-bolts", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      {
        taskId: "q-mention",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: boltsTpl, count: 1, foundInRaid: true },
      { templateId: plexTpl, count: 2, foundInRaid: false },
    ];
    const hideout = makeHideoutSnapshot();
    const t = createTranslator("en");

    const { container } = renderWithStore(
      <div>
        <CommandSearchModal open taskIndex={taskIndex} statusMaps={statusMaps} onClose={() => {}} />
        <RequiredItemsTab
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          inventoryStacks={stash}
          hideoutProgress={hideout}
          locale="en"
          t={t}
        />
      </div>,
      {
        meta,
        tree: index,
        taskIndex,
        statusMaps,
        inventoryStacks: stash,
        hideoutProgress: hideout,
      },
      { reset: true }
    );

    const input = mustQuery<HTMLInputElement>(container, ".nrc-command-input");
    input.focus();
    act(() => {
      input.value = "Plexiglass";
      input.dispatchEvent(new Event("input", { bubbles: true }));
    });

    const option0 = mustQuery<HTMLElement>(container, "#nrc-command-option-0");
    const option1 = mustQuery<HTMLElement>(container, "#nrc-command-option-1");
    expect(option0.textContent).toContain("Plexiglass");
    expect(option0.textContent).toContain("Sell");
    expect(option1.textContent).toContain("Warehouse Recon");
    expect(input.getAttribute("aria-activedescendant")).toBe("nrc-command-option-0");

    act(() => {
      input.dispatchEvent(
        new KeyboardEvent("keydown", { key: "ArrowDown", bubbles: true, cancelable: true })
      );
    });
    expect(document.activeElement).toBe(input);
    expect(input.getAttribute("aria-activedescendant")).toBe("nrc-command-option-1");

    // Clicking zero-demand item opens Zero-Demand Item Verdict Detail Card (not Bolts)
    act(() => option0.click());
    const detailPane = mustQuery(container, ".nrc-items-tab .nrc-detail-pane");
    expect(detailPane.querySelector(".nrc-detail-title")?.textContent).toContain("Plexiglass");
    expect(detailPane.textContent).toContain(plexTpl);
    expect(detailPane.textContent).toContain("Safe to sell — not needed");
  });

  it("stops Enter propagation on focused result rows so single Enter activates only the focused entry", () => {
    const q1 = makeTask({ taskId: "q-first", title: "Alpha Recon" });
    const q2 = makeTask({
      taskId: "q-second",
      title: "Alpha Strike",
      traderId: TEST_TRADER_IDS.THERAPIST,
    });
    const { built: taskIndex, meta } = makeTestIndex([q1, q2]);
    const statusMaps = buildLiveStatusMaps([]);
    const openDrawerSpy = vi.spyOn(appStore, "openTaskDrawer");
    const onClose = vi.fn();

    const { container } = renderWithStore(
      <CommandSearchModal open taskIndex={taskIndex} statusMaps={statusMaps} onClose={onClose} />,
      { meta, taskIndex, statusMaps },
      { reset: true }
    );

    const input = mustQuery<HTMLInputElement>(container, ".nrc-command-input");
    act(() => {
      input.value = "Alpha";
      input.dispatchEvent(new Event("input", { bubbles: true }));
    });

    const rows = Array.from(container.querySelectorAll<HTMLElement>(".nrc-command-item"));
    expect(rows.length).toBeGreaterThanOrEqual(2);
    rows[1].focus();
    act(() => {
      rows[1].dispatchEvent(
        new KeyboardEvent("keydown", { key: "Enter", bubbles: true, cancelable: true })
      );
    });

    expect(openDrawerSpy).toHaveBeenCalledTimes(1);
    expect(openDrawerSpy).toHaveBeenCalledWith("q-second");
    expect(onClose).toHaveBeenCalledTimes(1);
  });

  it("layers Escape & '?' shortcuts cleanly across CommandSearchModal, KeyboardShortcutsModal, PostRaidRecapPopover, and TaskDetailDrawer", async () => {
    const qCustoms = makeTask({ taskId: "q-customs-raid", title: "BP Depot" });
    const { index, meta } = makeTestIndex([qCustoms]);
    installMockRaidBoardApi({ state: { index, meta } });

    const ready = waitForStoreCondition((s) => s.bootStage === "ready");
    const { container, unmount } = mountComponent(<App />);
    await ready;

    // 1. Open Drawer -> Recap Popover -> CommandSearchModal (closes Recap Popover)
    act(() => appStore.openTaskDrawer("q-customs-raid"));
    expect(container.querySelector(".nrc-drawer")).not.toBeNull();

    const recapBtn = mustQuery<HTMLButtonElement>(container, ".nrc-recap-trigger");
    act(() => recapBtn.click());
    expect(recapBtn.getAttribute("aria-expanded")).toBe("true");

    act(() => mustQuery<HTMLButtonElement>(container, ".nrc-search-trigger").click());
    expect(container.querySelector(".nrc-command-modal")).not.toBeNull();
    expect(recapBtn.getAttribute("aria-expanded")).toBe("false");

    // First Escape closes CommandSearchModal only; Drawer remains open
    act(() => {
      window.dispatchEvent(
        new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true })
      );
    });
    expect(container.querySelector(".nrc-command-modal")).toBeNull();
    expect(container.querySelector(".nrc-drawer")).not.toBeNull();

    // Second Escape closes Drawer
    act(() => {
      window.dispatchEvent(
        new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true })
      );
    });
    expect(container.querySelector(".nrc-drawer")).toBeNull();

    // 2. '?' inside <input> is ignored; outside <input> closes Recap Popover & toggles KeyboardShortcutsModal
    act(() => appStore.setView("tasks"));
    const searchInput = mustQuery<HTMLInputElement>(
      container,
      '.nrc-filter-bar input[type="search"]'
    );
    act(() => {
      searchInput.dispatchEvent(
        new KeyboardEvent("keydown", { key: "?", bubbles: true, cancelable: true })
      );
    });
    expect(container.querySelector(".nrc-shortcuts-modal")).toBeNull();

    act(() => appStore.openTaskDrawer("q-customs-raid"));
    const recapBtnAfterNav = mustQuery<HTMLButtonElement>(container, ".nrc-recap-trigger");
    act(() => recapBtnAfterNav.click());
    expect(recapBtnAfterNav.getAttribute("aria-expanded")).toBe("true");

    act(() => {
      document.body.dispatchEvent(
        new KeyboardEvent("keydown", { key: "?", bubbles: true, cancelable: true })
      );
    });
    expect(recapBtnAfterNav.getAttribute("aria-expanded")).toBe("false");
    expect(container.querySelector(".nrc-shortcuts-modal")).not.toBeNull();
    expect(container.querySelector(".nrc-drawer")).not.toBeNull();

    // Escape closes KeyboardShortcutsModal before Drawer
    act(() => {
      window.dispatchEvent(
        new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true })
      );
    });
    expect(container.querySelector(".nrc-shortcuts-modal")).toBeNull();
    expect(container.querySelector(".nrc-drawer")).not.toBeNull();

    // Second '?' toggles shortcuts modal open then closed
    act(() => {
      window.dispatchEvent(
        new KeyboardEvent("keydown", { key: "?", bubbles: true, cancelable: true })
      );
    });
    expect(container.querySelector(".nrc-shortcuts-modal")).not.toBeNull();
    act(() => {
      window.dispatchEvent(
        new KeyboardEvent("keydown", { key: "?", bubbles: true, cancelable: true })
      );
    });
    expect(container.querySelector(".nrc-shortcuts-modal")).toBeNull();
    unmount();

    // 3. Direct suppressEscape coordination between CommandSearchModal and TaskDetailDrawer
    const state = appStore.getState();
    let searchOpen = true;
    const coord = mountComponent(
      <div>
        <TaskDetailDrawer
          taskId="q-customs-raid"
          taskIndex={state.taskIndex!}
          statusMaps={state.statusMaps}
          suppressEscape={searchOpen}
        />
        <CommandSearchModal
          open={searchOpen}
          taskIndex={state.taskIndex!}
          statusMaps={state.statusMaps}
          onClose={() => {
            searchOpen = false;
          }}
        />
      </div>
    );
    act(() => {
      window.dispatchEvent(
        new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true })
      );
    });
    expect(searchOpen).toBe(false);
    expect(appStore.getState().route.task).toBe("q-customs-raid");
    coord.unmount();
  });

  it("wraps ArrowDown/ArrowUp across promoted Items -> Tasks, handles Shift+Enter vs Enter, activates operational/hideout/unlock/nav-skills entries, and keeps WatchItemButton isolated", () => {
    const quartzTpl = "tpl-quartz-item";
    const qQuartz = makeTask({
      taskId: "q-quartz-mention",
      title: "Radar Calibration",
      objectives: [
        makeObjective({
          objectiveId: "o-q",
          conditionId: "c-q",
          taskId: "q-quartz-mention",
          conditionText: "Locate quartz sensor array on Woods",
        }),
      ],
      rewards: [
        {
          type: "AssortmentUnlock",
          label: "Titanium Scope Mount",
          amount: null,
          stage: "Success",
        },
      ],
    });
    const {
      built: taskIndex,
      meta,
      index,
    } = makeTestIndex([qQuartz], {
      meta: {
        itemHandbook: { [quartzTpl]: { priceRub: 12_000, icon: null, iconUrl: null } },
        traderOffers: {
          "tpl-barter-target": [
            {
              assortId: "off-quartz",
              traderId: TEST_TRADER_IDS.PRAPOR,
              traderName: "Prapor",
              itemTpl: "tpl-barter-target",
              loyaltyLevel: 1,
              isBarter: true,
              costs: [{ templateId: quartzTpl, label: "Quartz", count: 1, isCurrency: false }],
            },
          ],
        },
      },
    });
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-quartz-mention",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const repeatableTasks = [
      makeRepeatableTask({
        taskId: "op-daily-bunker",
        title: "Bunker Sweep Daily",
        traderId: TEST_TRADER_IDS.PRAPOR,
        traderName: "Prapor",
        endTimeUnix: 4_102_444_800,
        objectives: [],
      }),
    ];
    const hideoutProgress = makeHideoutSnapshot({
      areas: [makeHideoutArea({ type: 10, name: "Workbench", currentLevel: 1, maxLevel: 3 })],
    });
    const achievementsProgress = makeAchievementsSnapshot([
      makeAchievementEntry({
        achievementId: "ach-zenith",
        name: "Zenith Mastery",
        rarity: "Legendary",
        rewards: [{ type: "CustomizationUnlock", label: "Zenith Uniform", amount: null }],
      }),
    ]);

    const onClose = vi.fn();
    const openDrawerSpy = vi.spyOn(appStore, "openTaskDrawer");
    const focusPathSpy = vi.spyOn(appStore, "focusTaskPath");
    const openOpSpy = vi.spyOn(appStore, "openOperationalTask");
    const openHideoutSpy = vi.spyOn(appStore, "openHideoutStation");
    const openAchSpy = vi.spyOn(appStore, "openAchievementInDossier");
    const openItemSpy = vi.spyOn(appStore, "openItemInStash");

    const togglePinItemSpy = vi.spyOn(appStore, "togglePinnedItem").mockImplementation(() => {});

    const { container } = renderWithStore(
      <CommandSearchModal open taskIndex={taskIndex} statusMaps={statusMaps} onClose={onClose} />,
      {
        meta,
        tree: index,
        taskIndex,
        statusMaps,
        repeatableTasks,
        hideoutProgress,
        achievementsProgress,
        selectedProfileId: "pmc-test-1",
        profiles: [{ profileId: "pmc-test-1", nickname: "NyxTester", side: "Usec", level: 15 }],
        inventoryStacks: [{ templateId: quartzTpl, count: 1, foundInRaid: true }],
      },
      { reset: true }
    );

    const input = mustQuery<HTMLInputElement>(container, ".nrc-command-input");
    const setQuery = (q: string) =>
      act(() => {
        input.value = q;
        input.dispatchEvent(new Event("input", { bubbles: true }));
      });
    const pressInputKey = (key: string, shiftKey = false) =>
      act(() => {
        input.dispatchEvent(
          new KeyboardEvent("keydown", { key, shiftKey, bubbles: true, cancelable: true })
        );
      });

    // 1. promoteItemsFirst: "Quartz" promotes Item (0) ahead of Task (1), ArrowUp wraps 0 -> 1, ArrowDown wraps 1 -> 0
    setQuery("Quartz");
    const options = Array.from(container.querySelectorAll<HTMLElement>('[role="option"]'));
    expect(options).toHaveLength(2);
    expect(options[0].textContent).toContain("Quartz");
    expect(options[1].textContent).toContain("Radar Calibration");
    expect(input.getAttribute("aria-activedescendant")).toBe("nrc-command-option-0");

    // Clicking WatchItemButton inside the item row pins the item WITHOUT opening stash or closing modal
    const watchBtn = mustQuery<HTMLButtonElement>(options[0], ".nrc-pin-btn");
    act(() => watchBtn.click());
    expect(togglePinItemSpy).toHaveBeenCalledWith(quartzTpl);
    expect(openItemSpy).not.toHaveBeenCalled();
    expect(onClose).not.toHaveBeenCalled();

    // ArrowUp wraps from 0 to last option (index 1: Task)
    pressInputKey("ArrowUp");
    expect(input.getAttribute("aria-activedescendant")).toBe("nrc-command-option-1");

    // Shift+Enter on Task calls focusTaskPath (not openTaskDrawer)
    pressInputKey("Enter", true);
    expect(focusPathSpy).toHaveBeenCalledWith("q-quartz-mention");
    expect(openDrawerSpy).not.toHaveBeenCalled();
    expect(onClose).toHaveBeenCalledTimes(1);

    // ArrowDown from last wraps back to 0, then ArrowDown -> 1, plain Enter opens TaskDrawer
    onClose.mockClear();
    pressInputKey("ArrowDown");
    expect(input.getAttribute("aria-activedescendant")).toBe("nrc-command-option-0");
    pressInputKey("ArrowDown");
    expect(input.getAttribute("aria-activedescendant")).toBe("nrc-command-option-1");
    pressInputKey("Enter", false);
    expect(openDrawerSpy).toHaveBeenCalledWith("q-quartz-mention");
    expect(onClose).toHaveBeenCalledTimes(1);

    // 2. Enter on operational entry
    onClose.mockClear();
    setQuery("Bunker Sweep Daily");
    pressInputKey("Enter");
    expect(openOpSpy).toHaveBeenCalledWith(TEST_TRADER_IDS.PRAPOR, "op-daily-bunker");
    expect(onClose).toHaveBeenCalledTimes(1);

    // 3. Enter on hideout station entry
    onClose.mockClear();
    setQuery("Workbench");
    pressInputKey("Enter");
    expect(openHideoutSpy).toHaveBeenCalledWith(10);
    expect(onClose).toHaveBeenCalledTimes(1);

    // 4. Enter on achievement unlock entry
    onClose.mockClear();
    setQuery("Zenith Uniform");
    pressInputKey("Enter");
    expect(openAchSpy).toHaveBeenCalledWith("ach-zenith");
    expect(onClose).toHaveBeenCalledTimes(1);

    // 5. Enter on legacy nav-skills entry normalizes route to dossier overview
    onClose.mockClear();
    setQuery("skills");
    pressInputKey("Enter");
    expect(appStore.getState().route.view).toBe("dossier");
    expect(appStore.getState().route.tab).toBe("overview");
    expect(onClose).toHaveBeenCalledTimes(1);
  });

  it("shows Squad Needs FiR callout badge when an active squadmate needs the searched item", () => {
    const salewaTpl = "544fb45d4bdc2dee738b4568";
    const qSalewa = makeTask({
      taskId: "q-shortage",
      title: "Shortage",
      traderId: TEST_TRADER_IDS.THERAPIST,
      objectives: [
        makeObjective({
          objectiveId: "o-s",
          conditionId: "c-s",
          taskId: "q-shortage",
          requiredItems: [
            {
              targetItemTpls: [salewaTpl],
              targetItemLabels: ["Salewa first aid kit"],
              quantity: 3,
              foundInRaid: true,
              targetMatch: "Exact",
            },
          ],
        }),
      ],
    });
    const { built: taskIndex, meta } = makeTestIndex([qSalewa]);
    const statusMaps = buildLiveStatusMaps([]);

    const { container } = renderWithStore(
      <CommandSearchModal open onClose={() => {}} taskIndex={taskIndex} statusMaps={statusMaps} />,
      {
        meta,
        taskIndex,
        statusMaps,
        squadProfileIds: ["p-alex"],
        squadProgress: {
          apiVersion: "1.0.0",
          squadVersion: "sv-1",
          generatedAtUtc: "2026-06-15T12:00:00Z",
          members: [
            {
              profileId: "p-alex",
              nickname: "Alex",
              side: "Usec",
              level: 18,
              activeTasks: [
                {
                  taskId: "q-shortage",
                  title: "Shortage",
                  traderId: TEST_TRADER_IDS.THERAPIST,
                  status: TaskStatus.Started,
                  mapIds: [],
                  remainingObjectives: [],
                  requiredKeyTpls: [],
                  neededFirItems: [
                    {
                      templateId: salewaTpl,
                      label: "Salewa first aid kit",
                      remainingCount: 2,
                    },
                  ],
                },
              ],
              ownedKeys: [],
            },
          ],
        },
      },
      { reset: true }
    );

    const input = mustQuery<HTMLInputElement>(container, ".nrc-command-input");
    act(() => {
      input.value = "Salewa";
      input.dispatchEvent(new Event("input", { bubbles: true }));
    });

    const squadNeeds = mustQuery(container, '[data-testid="search-squad-needs"]');
    expect(squadNeeds.textContent).toContain("Alex");
    expect(squadNeeds.textContent).toContain("Shortage");
    expect(squadNeeds.textContent).toContain("×2");
  });
});
