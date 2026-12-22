// @vitest-environment happy-dom

import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { buildLiveStatusMaps } from "../domain/taskIndex";
import { appStore } from "../state/store";
import { TaskStatus } from "../types/api";
import { UnlocksView } from "../views/UnlocksView";
import {
  makeAchievementEntry,
  makeAchievementsSnapshot,
  makeTask,
  makeTestIndex,
  TEST_TRADER_IDS,
} from "./helpers/fixtures";
import {
  cleanupMountedComponents,
  findButtonByText,
  findCheckboxByLabel,
  mountComponent,
} from "./helpers/render";

function setSelectValue(select: HTMLSelectElement, value: string): void {
  act(() => {
    select.value = value;
    select.dispatchEvent(new Event("change", { bubbles: true }));
  });
}

function setCheckbox(input: HTMLInputElement, checked: boolean): void {
  act(() => {
    input.checked = checked;
    input.dispatchEvent(new Event("change", { bubbles: true }));
  });
}

function setSearchInput(input: HTMLInputElement, value: string): void {
  act(() => {
    input.value = value;
    input.dispatchEvent(new Event("input", { bubbles: true }));
  });
}

describe("UnlocksView", () => {
  beforeEach(() => {
    appStore.resetForTest();
  });

  afterEach(() => {
    cleanupMountedComponents();
    vi.restoreAllMocks();
  });

  function createFixture() {
    const collector = makeTask({
      taskId: "5c51aac186f77432ea65c552",
      title: "Collector",
      traderId: TEST_TRADER_IDS.FENCE,
      prerequisiteTaskIds: ["q-active-onaccept", "q-completed"],
    });
    const qActiveOnAccept = makeTask({
      taskId: "q-active-onaccept",
      title: "Gunsmith Part 1",
      traderId: TEST_TRADER_IDS.MECHANIC,
      rewards: [
        {
          type: "AssortmentUnlock",
          label: "MP-133 Tactical Choke",
          amount: null,
          stage: "Started",
          sourceItemTpl: "tpl-choke",
        },
        {
          type: "ProductionScheme",
          label: "Workbench M855A1 Craft",
          amount: null,
          stage: "Success",
          sourceItemTpl: "tpl-m855a1",
        },
      ],
    });
    const qAvailableOnAccept = makeTask({
      taskId: "q-avail-onaccept",
      title: "Debut",
      traderId: TEST_TRADER_IDS.PRAPOR,
      rewards: [
        {
          type: "AssortmentUnlock",
          label: "PP-19-01 Vityaz",
          amount: null,
          stage: "Started",
          sourceItemTpl: "tpl-vityaz",
        },
      ],
    });
    const qCompleted = makeTask({
      taskId: "q-completed",
      title: "Shortage",
      traderId: TEST_TRADER_IDS.THERAPIST,
      rewards: [
        {
          type: "AssortmentUnlock",
          label: "Salewa First Aid Kit",
          amount: null,
          stage: "Success",
          sourceItemTpl: "tpl-salewa",
        },
      ],
    });
    const qLocked = makeTask({
      taskId: "q-locked",
      title: "Silent Caliber",
      traderId: TEST_TRADER_IDS.PRAPOR,
      rewards: [
        {
          type: "CustomizationUnlock",
          label: "USEC Commando Jacket",
          amount: null,
          stage: "Success",
        },
      ],
    });

    const { built } = makeTestIndex([
      collector,
      qActiveOnAccept,
      qAvailableOnAccept,
      qCompleted,
      qLocked,
    ]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-active-onaccept",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-avail-onaccept",
        status: TaskStatus.AvailableForStart,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-completed",
        status: TaskStatus.Success,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-locked",
        status: TaskStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const achievementsProgress = makeAchievementsSnapshot([
      makeAchievementEntry({
        achievementId: "ach-master",
        name: "Master of Ultra",
        rarity: "Legendary",
        isUnlocked: false,
        rewards: [
          {
            type: "CustomizationUnlock",
            label: "Adik Tracksuit",
            amount: null,
          },
        ],
      }),
      makeAchievementEntry({
        achievementId: "ach-rare-done",
        name: "Killer7",
        rarity: "Rare",
        isUnlocked: true,
        rewards: [
          {
            type: "AssortmentUnlock",
            label: "Killer7 Patch",
            amount: null,
          },
        ],
      }),
    ]);

    return { built, statusMaps, achievementsProgress };
  }

  it("filters by reward type, status, trader, Kappa, pinned, search, and hideUnlocked (including On Accept rule)", () => {
    const { built, statusMaps, achievementsProgress } = createFixture();
    appStore.applyTestState({
      taskIndex: built,
      statusMaps,
      achievementsProgress,
      pinnedTaskIds: new Set(["q-active-onaccept"]),
    });

    const mounted = mountComponent(<UnlocksView taskIndex={built} statusMaps={statusMaps} />);
    const getRowTexts = () =>
      Array.from(mounted.container.querySelectorAll("tbody tr")).map((r) => r.textContent ?? "");

    // Initial render includes all 5 task unlocks + 2 achievement unlocks = 7 rows
    expect(getRowTexts()).toHaveLength(7);
    expect(mounted.container.textContent).toContain("On Accept");

    // 1. hideUnlocked hides completed tasks/achievements AND "On Accept" (stage=Started) unlocks on active tasks,
    //    while keeping "On Accept" unlocks on AvailableForStart tasks and Success-stage unlocks on active tasks!
    const hideUnlockedCheckbox = findCheckboxByLabel(mounted.container, "Hide Unlocked");
    setCheckbox(hideUnlockedCheckbox, true);
    const afterHideUnlocked = getRowTexts().join("\n");
    expect(afterHideUnlocked).not.toContain("MP-133 Tactical Choke"); // Started stage + Active task => already unlocked!
    expect(afterHideUnlocked).not.toContain("Salewa First Aid Kit"); // Completed task => unlocked
    expect(afterHideUnlocked).not.toContain("Killer7 Patch"); // Unlocked achievement => unlocked
    expect(afterHideUnlocked).toContain("Workbench M855A1 Craft"); // Success stage + Active task => still locked
    expect(afterHideUnlocked).toContain("PP-19-01 Vityaz"); // Started stage + Available task => not accepted yet
    expect(afterHideUnlocked).toContain("USEC Commando Jacket");
    expect(afterHideUnlocked).toContain("Adik Tracksuit");
    setCheckbox(hideUnlockedCheckbox, false);

    // 2. Trader filter (Prapor)
    const selects = Array.from(mounted.container.querySelectorAll<HTMLSelectElement>("select"));
    const [statusSelect, traderSelect, rewardTypeSelect] = selects;
    setSelectValue(traderSelect, TEST_TRADER_IDS.PRAPOR);
    expect(getRowTexts()).toHaveLength(2);
    expect(getRowTexts().join("\n")).toContain("PP-19-01 Vityaz");
    expect(getRowTexts().join("\n")).toContain("USEC Commando Jacket");
    setSelectValue(traderSelect, "all");

    // 3. Reward type filter (ProductionScheme)
    setSelectValue(rewardTypeSelect, "ProductionScheme");
    expect(getRowTexts()).toHaveLength(1);
    expect(getRowTexts()[0]).toContain("Workbench M855A1 Craft");
    setSelectValue(rewardTypeSelect, "all");

    // 4. Status filter (complete)
    setSelectValue(statusSelect, "complete");
    expect(getRowTexts().join("\n")).toContain("Salewa First Aid Kit");
    expect(getRowTexts().join("\n")).toContain("Killer7 Patch");
    setSelectValue(statusSelect, "all");

    // 5. Kappa filter
    const kappaCheckbox = findCheckboxByLabel(mounted.container, "Kappa");
    setCheckbox(kappaCheckbox, true);
    const kappaText = getRowTexts().join("\n");
    expect(kappaText).toContain("MP-133 Tactical Choke");
    expect(kappaText).toContain("Salewa First Aid Kit");
    expect(kappaText).not.toContain("PP-19-01 Vityaz");
    setCheckbox(kappaCheckbox, false);

    // 6. Pinned only filter
    const pinnedCheckbox = findCheckboxByLabel(mounted.container, "Pinned");
    setCheckbox(pinnedCheckbox, true);
    expect(getRowTexts()).toHaveLength(2);
    expect(getRowTexts().join("\n")).toContain("Gunsmith Part 1");

    // 7. Search with zero matches renders empty state + Reset filters button
    const searchInput = mounted.container.querySelector<HTMLInputElement>('input[type="search"]')!;
    setSearchInput(searchInput, "nonexistent-unlock-xyz");
    expect(mounted.container.querySelector(".nrc-empty-cell")).not.toBeNull();
    const resetBtn = findButtonByText(mounted.container, /reset/i);
    act(() => {
      resetBtn.click();
    });
    expect(getRowTexts()).toHaveLength(7);
  });

  it("navigates to achievement dossier on achievement row click and opens task drawer/path for task rows", () => {
    const { built, statusMaps, achievementsProgress } = createFixture();
    appStore.applyTestState({
      taskIndex: built,
      statusMaps,
      achievementsProgress,
    });

    const openAchSpy = vi.spyOn(appStore, "openAchievementInDossier");
    const openDrawerSpy = vi.spyOn(appStore, "openTaskDrawer");
    const focusPathSpy = vi.spyOn(appStore, "focusTaskPath");

    const mounted = mountComponent(<UnlocksView taskIndex={built} statusMaps={statusMaps} />);
    const rows = Array.from(mounted.container.querySelectorAll<HTMLTableRowElement>("tbody tr"));

    const achRow = rows.find((r) => r.textContent?.includes("Adik Tracksuit"))!;
    expect(achRow).toBeDefined();
    expect(achRow.textContent).toContain("Legendary");

    act(() => {
      achRow.click();
    });
    expect(openAchSpy).toHaveBeenCalledWith("ach-master");
    expect(appStore.getState().route.view).toBe("dossier");
    expect(appStore.getState().route.tab).toBe("achievements");
    expect(appStore.getState().selectedAchievementId).toBe("ach-master");

    // Clicking the achievement row's action button also navigates cleanly
    const achBtn = achRow.querySelector<HTMLButtonElement>("button.nrc-btn-ghost-xs")!;
    act(() => {
      achBtn.click();
    });
    expect(openAchSpy).toHaveBeenCalledTimes(2);

    // Clicking a task row opens the task drawer
    const taskRow = rows.find((r) => r.textContent?.includes("Workbench M855A1 Craft"))!;
    act(() => {
      taskRow.click();
    });
    expect(openDrawerSpy).toHaveBeenCalledWith("q-active-onaccept");

    // Clicking the Focus Path button inside a task row invokes focusTaskPath without triggering row click
    openDrawerSpy.mockClear();
    const focusBtn = taskRow.querySelector<HTMLButtonElement>("button.nrc-btn-ghost-xs")!;
    act(() => {
      focusBtn.click();
    });
    expect(focusPathSpy).toHaveBeenCalledWith("q-active-onaccept");
    expect(openDrawerSpy).not.toHaveBeenCalled();
  });

  it("paginates at 150 rows and expands via the Show More button", () => {
    const manyTasks = Array.from({ length: 162 }, (_, i) =>
      makeTask({
        taskId: `q-bulk-${i + 1}`,
        title: `Bulk Quest ${i + 1}`,
        traderId: TEST_TRADER_IDS.PRAPOR,
        rewards: [
          {
            type: "AssortmentUnlock",
            label: `Bulk Item ${String(i + 1).padStart(3, "0")}`,
            amount: null,
            stage: "Success",
          },
        ],
      })
    );
    const { built } = makeTestIndex(manyTasks);
    const statusMaps = buildLiveStatusMaps([]);
    appStore.applyTestState({ taskIndex: built, statusMaps });

    const mounted = mountComponent(<UnlocksView taskIndex={built} statusMaps={statusMaps} />);

    expect(mounted.container.querySelectorAll("tbody tr")).toHaveLength(150);
    const loadMoreBtn = mounted.container.querySelector<HTMLButtonElement>(
      ".nrc-catalog-load-more button"
    );
    expect(loadMoreBtn).not.toBeNull();
    expect(loadMoreBtn?.textContent).toContain("12");

    act(() => {
      loadMoreBtn?.click();
    });

    expect(mounted.container.querySelectorAll("tbody tr")).toHaveLength(162);
    expect(mounted.container.querySelector(".nrc-catalog-load-more")).toBeNull();
  });
});
