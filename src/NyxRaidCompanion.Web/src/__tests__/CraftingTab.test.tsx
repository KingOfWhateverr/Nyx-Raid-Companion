// @vitest-environment happy-dom

import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { buildLiveStatusMaps } from "../domain/taskIndex";
import { createTranslator } from "../i18n";
import { appStore } from "../state/store";
import type { HideoutProgressResponseDto } from "../types/api";
import { TaskStatus } from "../types/api";
import { CraftingTab } from "../views/dashboard/CraftingTab";
import { RequiredItemsTab } from "../views/dashboard/RequiredItemsTab";
import {
  makeCraftRecipe,
  makeHideoutArea,
  makeHideoutSnapshot,
  makeTask,
  makeTestIndex,
  TEST_TRADER_IDS,
} from "./helpers/fixtures";
import { cleanupMountedComponents, findButtonByText, renderWithStore } from "./helpers/render";

const t = createTranslator("en");

function makeHideoutCraftingFixture(): HideoutProgressResponseDto {
  const base = makeHideoutSnapshot({
    areas: [
      makeHideoutArea({
        type: 10,
        name: "Workbench",
        currentLevel: 1,
        maxLevel: 3,
        canUpgradeNow: false,
        nextStage: {
          level: 2,
          description: "Workbench Lv.2",
          constructionTimeSeconds: 10800,
          requirements: [
            {
              kind: "Item",
              templateId: "tpl-bolts",
              display: "4× Screw nuts",
              required: 4,
              current: 1,
              isMet: false,
              requiresFoundInRaid: true,
            },
          ],
        },
        upcomingStages: [
          {
            level: 3,
            description: "Workbench Lv.3",
            constructionTimeSeconds: 21600,
            requirements: [
              {
                kind: "Item",
                templateId: "tpl-thermite",
                display: "2× Can of thermite",
                required: 2,
                current: 0,
                isMet: false,
                requiresFoundInRaid: true,
              },
            ],
          },
        ],
      }),
      makeHideoutArea({
        type: 7,
        name: "Medstation",
        currentLevel: 2,
        maxLevel: 3,
        canUpgradeNow: true,
      }),
    ],
    activeCrafts: [
      {
        recipeId: "craft-running-1",
        areaType: 10,
        areaName: "Workbench",
        endProductTpl: "tpl-ammo",
        productLabel: "5.45x39mm PP gs",
        count: 120,
        productionTimeSeconds: 3600,
        isReadyToCollect: false,
        isContinuous: false,
        isScavCase: false,
        isCultistCircle: false,
        isPaused: false,
        completeTimeUnix: Math.floor(Date.now() / 1000) + 1800,
      },
      {
        recipeId: "craft-ready-1",
        areaType: 7,
        areaName: "Medstation",
        endProductTpl: "tpl-ifak",
        productLabel: "IFAK tactical first aid kit",
        count: 1,
        productionTimeSeconds: 1800,
        isReadyToCollect: true,
        isContinuous: false,
        isScavCase: false,
        isCultistCircle: false,
        isPaused: false,
      },
    ],
    craftRecipes: [
      makeCraftRecipe({
        recipeId: "craft-salewa",
        areaType: 7,
        areaName: "Medstation",
        requiredAreaLevel: 1,
        endProductTpl: "tpl-salewa",
        endProductLabel: "Salewa first aid kit",
        count: 1,
        productionTimeSeconds: 1500,
        ingredients: [
          {
            templateId: "tpl-bandage",
            label: "Aseptic bandage",
            count: 1,
            inStashCount: 2,
            isTool: false,
            requiresFoundInRaid: false,
          },
        ],
      }),
      makeCraftRecipe({
        recipeId: "craft-station-only-locked",
        areaType: 10,
        areaName: "Workbench",
        requiredAreaLevel: 3,
        endProductTpl: "tpl-fmj",
        endProductLabel: ".338 Lapua Magnum FMJ",
        count: 20,
        productionTimeSeconds: 14400,
        isLocked: false,
        isUnlocked: true,
        requiredTaskIds: [],
        ingredients: [
          {
            templateId: "tpl-hawk",
            label: "Gunpowder Hawk",
            count: 2,
            inStashCount: 0,
            isTool: false,
            requiresFoundInRaid: false,
          },
        ],
      }),
      makeCraftRecipe({
        recipeId: "craft-bp-locked",
        areaType: 10,
        areaName: "Workbench",
        requiredAreaLevel: 3,
        endProductTpl: "tpl-bp",
        endProductLabel: "7.62x39mm BP gzh",
        count: 120,
        productionTimeSeconds: 18000,
        isLocked: true,
        isUnlocked: false,
        requiredTaskIds: ["q-grenadier"],
        ingredients: [
          {
            templateId: "tpl-hawk",
            label: "Gunpowder Hawk",
            count: 2,
            inStashCount: 0,
            isTool: false,
            requiresFoundInRaid: false,
          },
        ],
      }),
    ],
  });

  return {
    ...base,
    generator: {
      level: 2,
      isActive: true,
      fuelSlotsFilled: 2,
      fuelSlotsTotal: 4,
      fuelRemainingPercent: 75,
      fuelRemainingSeconds: 54000,
    },
  };
}

describe("CraftingTab & merged RequiredItemsTab Source column", () => {
  beforeEach(() => {
    window.localStorage.clear();
    window.sessionStorage.clear();
    appStore.resetForTest();
  });

  afterEach(() => {
    cleanupMountedComponents();
    appStore.destroy();
    vi.restoreAllMocks();
  });

  it("renders Generator status, Current Crafts, and independent Pin Craft vs Pin Unlock unlock-path tracking", () => {
    const grenadierTask = makeTask({
      taskId: "q-grenadier",
      taskName: "Grenadier",
      title: "Grenadier",
      traderId: TEST_TRADER_IDS.PRAPOR,
      minLevel: 20,
    });
    const { built: taskIndex, meta } = makeTestIndex([grenadierTask]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-grenadier",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const hideoutProgress = makeHideoutCraftingFixture();

    const toggleCraftSpy = vi.spyOn(appStore, "togglePinCraft").mockImplementation(() => {});
    const toggleUnlockSpy = vi.spyOn(appStore, "togglePinCraftUnlock").mockImplementation(() => {});
    const focusPathSpy = vi.spyOn(appStore, "focusTaskPath").mockImplementation(() => {});

    try {
      const { container, rerender, unmount } = renderWithStore(
        <CraftingTab
          hideoutProgress={hideoutProgress}
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          locale="en"
          t={t}
        />,
        {
          meta,
          taskIndex,
          statusMaps,
          hideoutProgress,
          pinnedCraftIds: new Set(),
          pinnedCraftUnlockIds: new Set(["craft-bp-locked"]),
        },
        { reset: true }
      );

      // 1. Generator status card shows level, Power On, fuel tanks, and 75% fuel
      expect(container.textContent).toContain("Generator");
      expect(container.textContent).toContain("Power On");
      expect(container.textContent).toContain("Fuel: 2/4 tanks");
      expect(container.textContent).toContain("75%");

      // 2. Current Crafts live panel shows running + ready crafts
      expect(container.textContent).toContain("Current Crafts (2)");
      expect(container.textContent).toContain("5.45x39mm PP gs");
      expect(container.textContent).toContain("IFAK tactical first aid kit");

      // 3. Pinned Craft Unlocks panel shows Workbench Lv.1 -> Lv.3 upgrade path AND Grenadier task prerequisite
      const unlockPanel = container.querySelector(".nrc-crafting-unlocks-section");
      expect(unlockPanel).not.toBeNull();
      expect(unlockPanel?.textContent).toContain("Pinned Craft Unlocks (1)");
      expect(unlockPanel?.textContent).toContain("7.62x39mm BP gzh");
      expect(unlockPanel?.textContent).toContain("Workbench Lv.1 → Lv.3");
      expect(unlockPanel?.textContent).toContain("Grenadier");
      expect(unlockPanel?.textContent).toContain("Pin Station Upgrades");

      // Clicking Focus Path jumps to Grenadier's task path
      act(() => findButtonByText(unlockPanel as Element, /Focus Path/i).click());
      expect(focusPathSpy).toHaveBeenCalledWith("q-grenadier");

      // 4. Station-only locked crafts (isLocked: false on DTO, but requiredAreaLevel > currentLevel)
      // MUST be classified as Locked and offer independent Pin Unlock + Pin Mats buttons
      const fmjCard = Array.from(
        container.querySelectorAll<HTMLElement>(".nrc-station-craft-card")
      ).find((el) => el.textContent?.includes(".338 Lapua Magnum FMJ"));
      expect(fmjCard).toBeDefined();
      expect(fmjCard?.textContent).toContain("Pin Unlock");
      expect(fmjCard?.textContent).toContain("Pin Mats");
      act(() => findButtonByText(fmjCard as Element, /^Pin Unlock$/i).click());
      expect(toggleUnlockSpy).toHaveBeenCalledWith("craft-station-only-locked");

      // Filtering to Locked shows station-only locked craft and hides unlocked Salewa
      act(() => findButtonByText(container, /^Locked$/i).click());
      expect(container.textContent).toContain(".338 Lapua Magnum FMJ");
      expect(container.textContent).not.toContain("Salewa first aid kit");

      // Filtering to Unlocked shows Salewa and hides station-only locked craft
      act(() => findButtonByText(container, /^Unlocked$/i).click());
      expect(container.textContent).toContain("Salewa first aid kit");
      expect(container.textContent).not.toContain(".338 Lapua Magnum FMJ");

      // Reset filter to All for remaining assertions
      act(() => findButtonByText(container, /^All$/i).click());

      // Recipe cards allow independent Pin Craft
      const salewaCard = Array.from(
        container.querySelectorAll<HTMLElement>(".nrc-station-craft-card")
      ).find((el) => el.textContent?.includes("Salewa first aid kit"));
      expect(salewaCard).toBeDefined();
      act(() => findButtonByText(salewaCard as Element, /Pin Craft/i).click());
      expect(toggleCraftSpy).toHaveBeenCalledWith("craft-salewa");

      // 5. Once a pinned-unlock recipe becomes unlocked, it offers "Pin Craft Ingredients" transition
      act(() =>
        appStore.applyTestState({
          pinnedCraftUnlockIds: new Set(["craft-salewa"]),
        })
      );
      rerender(
        <CraftingTab
          hideoutProgress={hideoutProgress}
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          locale="en"
          t={t}
        />
      );
      expect(container.textContent).toContain("Pin Craft Ingredients");
      act(() => findButtonByText(container, /Pin Craft Ingredients/i).click());
      expect(toggleCraftSpy).toHaveBeenCalledWith("craft-salewa");
      expect(toggleUnlockSpy).toHaveBeenCalledWith("craft-salewa");

      unmount();
    } finally {
      toggleCraftSpy.mockRestore();
      toggleUnlockSpy.mockRestore();
      focusPathSpy.mockRestore();
    }
  });

  it("merges Priority and Source into a single Source column in RequiredItemsTab without duplicate Hideout text", () => {
    const { built: taskIndex, meta } = makeTestIndex([]);
    const statusMaps = buildLiveStatusMaps([]);
    const baseFixture = makeHideoutCraftingFixture();
    const hideoutProgress: HideoutProgressResponseDto = {
      ...baseFixture,
      areas: baseFixture.areas.map((a) => (a.type === 10 ? { ...a, canUpgradeNow: true } : a)),
    };

    const { container, unmount } = renderWithStore(
      <RequiredItemsTab
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        inventoryStacks={[]}
        hideoutProgress={hideoutProgress}
        locale="en"
        t={t}
      />,
      {
        meta,
        taskIndex,
        statusMaps,
        hideoutProgress,
        selectedItemTpl: "tpl-bolts",
      },
      { reset: true }
    );

    const firstRowBtn = container.querySelector<HTMLButtonElement>(".nrc-item-row");
    if (firstRowBtn) {
      act(() => firstRowBtn.click());
    }

    const headers = Array.from(
      container.querySelectorAll<HTMLElement>(".nrc-table thead th"),
      (el) => el.textContent?.trim()
    );
    expect(headers).toEqual(["Source", "Requirement", "FIR", "Needed", "Covered", "Shortage"]);
    expect(headers).not.toContain("Priority");

    // Hideout demand row shows Hideout badge once in Source cell (not duplicated in a separate column)
    const firstSourceCell = container.querySelector(".nrc-table tbody td");
    expect(firstSourceCell?.textContent?.trim()).toBe("Hideout");

    // Gold checkmark FIR badge renders in the FIR column
    const firCellBadge = container.querySelector(".nrc-table tbody .nrc-fir-badge");
    expect(firCellBadge?.textContent).toBe("✓");
    unmount();
  });

  it("hides locked recipes and empty station category chips when Hide Locked is toggled in CraftingTab", () => {
    const { built: taskIndex, meta } = makeTestIndex([]);
    const statusMaps = buildLiveStatusMaps([]);
    const hideoutProgress = makeHideoutCraftingFixture();

    const { container, unmount } = renderWithStore(
      <CraftingTab
        hideoutProgress={hideoutProgress}
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        locale="en"
        t={t}
      />,
      { meta, taskIndex, statusMaps, hideoutProgress },
      { reset: true }
    );

    // By default Hide Locked is OFF: both Medstation (unlocked) and Workbench (locked) chips appear
    const hideLockedChk = Array.from(container.querySelectorAll<HTMLInputElement>("input")).find(
      (i) => i.closest("label")?.textContent?.includes("Hide Locked")
    );
    expect(hideLockedChk).toBeDefined();
    expect(hideLockedChk?.checked).toBe(false);
    const chipBar = container.querySelector(".nrc-crafting-station-chips");
    expect(chipBar?.textContent).toContain("Medstation");
    expect(chipBar?.textContent).toContain("Workbench");

    // Toggling Hide Locked hides locked Workbench recipes AND removes the empty Workbench station chip
    act(() => hideLockedChk?.click());
    expect(chipBar?.textContent).toContain("Medstation");
    expect(chipBar?.textContent).not.toContain("Workbench");
    expect(container.textContent).toContain("Salewa first aid kit");
    expect(container.textContent).not.toContain("7.62x39mm BP gzh");
    unmount();
  });

  it("places tool items first in craft ingredient lists with the TOOL badge as a prefix", () => {
    const { built: taskIndex, meta } = makeTestIndex([]);
    const statusMaps = buildLiveStatusMaps([]);
    const base = makeHideoutCraftingFixture();
    const hideoutProgress: HideoutProgressResponseDto = {
      ...base,
      craftRecipes: [
        makeCraftRecipe({
          recipeId: "craft-tool-order",
          areaType: 7,
          areaName: "Medstation",
          requiredAreaLevel: 1,
          endProductTpl: "tpl-bandage",
          endProductLabel: "Test Craft With Tool",
          ingredients: [
            {
              templateId: "tpl-mat-1",
              label: "Gunpowder Kite",
              count: 2,
              inStashCount: 0,
              requiresFoundInRaid: false,
              isTool: false,
            },
            {
              templateId: "tpl-tool-1",
              label: "Set of files Master",
              count: 1,
              inStashCount: 0,
              requiresFoundInRaid: false,
              isTool: true,
            },
          ],
        }),
      ],
    };

    const { container, unmount } = renderWithStore(
      <CraftingTab
        hideoutProgress={hideoutProgress}
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        locale="en"
        t={t}
      />,
      { meta, taskIndex, statusMaps, hideoutProgress },
      { reset: true }
    );

    const pills = Array.from(container.querySelectorAll<HTMLElement>(".nrc-station-ing-pill"));
    expect(pills.length).toBe(2);
    // Tool item comes first
    expect(pills[0]?.textContent).toContain("Set of files Master");
    expect(pills[1]?.textContent).toContain("Gunpowder Kite");
    // TOOL badge is the first child (prefix) inside the tool pill
    expect(pills[0]?.firstElementChild?.classList.contains("nrc-craft-tool-tag")).toBe(true);
    unmount();
  });
});
