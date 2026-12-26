// @vitest-environment happy-dom

import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { CraftSuggestionsBadge } from "../components/CraftSuggestionsBadge";
import { TaskDetailContent } from "../components/TaskDetailContent";
import { TaskDetailDrawer } from "../components/TaskDetailDrawer";
import { TraderOffersBadge } from "../components/TraderOffersBadge";
import type { HideoutCraftSuggestion } from "../domain/hideoutIntel";
import { CaseInsensitiveMap } from "../domain/lookup";
import { buildLiveStatusMaps } from "../domain/taskIndex";
import { evaluateTraderOffersForTpls } from "../domain/traderOffers";
import { createTranslator } from "../i18n";
import { appStore, useAppStore } from "../state/store";
import type { TaskLinkDtoV2, TraderItemOfferDto } from "../types/api";
import { TaskStatus } from "../types/api";
import {
  makeCraftRecipe,
  makeObjective,
  makeTask,
  makeTestIndex,
  makeWeaponAssembly,
  TEST_ITEM_TPLS,
  TEST_TRADER_IDS,
} from "./helpers/fixtures";
import { installMockRaidBoardApi } from "./helpers/mockApi";
import {
  cleanupMountedComponents,
  findButtonByText,
  flushMicrotasks,
  mountComponent,
  renderWithStore,
} from "./helpers/render";

describe("TaskDetailContent, TraderOffersBadge & CraftSuggestionsBadge", () => {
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

  it("renders UnlockRequirement labels cleanly with delay, shows chainName when present, and displays passive metadata", () => {
    const gated = makeTask({
      taskId: "task-story-gated",
      title: "Debut",
      minLevel: 2,
      chainName: "Opening Line",
      startRequirements: [
        { kind: "UnlockRequirement", label: "Further story progress required" },
        {
          kind: "UnlockRequirement",
          label: "Complete Tour or Escape",
          availableAfterSecondsMin: 7200,
        },
      ],
    });
    const plain = makeTask({ taskId: "task-plain", title: "Plain Task", chainName: null });
    const { built: taskIndex, meta } = makeTestIndex([gated, plain]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "task-story-gated",
        status: TaskStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "task-plain",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const mounted = renderWithStore(
      <TaskDetailContent
        task={gated}
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        onSelectTask={() => {}}
      />,
      { meta, taskIndex, statusMaps },
      { reset: true }
    );

    const text = mounted.container.textContent ?? "";
    expect(text).toContain("Further story progress required");
    expect(text).toContain("Complete Tour or Escape · 2h unlock wait");
    expect(text).not.toContain("UnlockRequirement");
    expect(
      mounted.container.querySelector('[data-testid="task-detail-chain-badge"]')?.textContent
    ).toBe("Chain: Opening Line");

    const detailMeta = mounted.container.querySelector(".nrc-detail-meta");
    expect(detailMeta?.textContent).toContain("Prapor");
    expect(detailMeta?.textContent).toContain("Lv 2+");

    mounted.rerender(
      <TaskDetailContent
        task={plain}
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        onSelectTask={() => {}}
      />
    );
    expect(mounted.container.querySelector('[data-testid="task-detail-chain-badge"]')).toBeNull();
  });

  it("keeps 3 accepted items inline, collapses 4+ behind a disclosure toggle, and simplifies Unlocks triggers", () => {
    const labels = ["A-2607", "ER Bayonet", "SP-8", "Cultist knife"];
    const links: TaskLinkDtoV2[] = ["OnComplete", "OnAcceptCompleteOrFail", "OnCompleteOrFail"].map(
      (trigger) => ({
        trigger,
        sourceTaskId: "task-main",
        targetTaskId: trigger,
        targetTraderId: TEST_TRADER_IDS.PRAPOR,
        targetStatuses: null,
      })
    );
    const mainTask = makeTask({
      taskId: "task-main",
      title: "Main Task",
      leadsTo: links,
      objectives: [labels.slice(0, 3), labels].map((itemLabels, index) =>
        makeObjective({
          objectiveId: `obj-${index}`,
          conditionId: `c-${index}`,
          taskId: "task-main",
          taskType: "Plant",
          conditionIndex: index,
          requiredItems: [
            {
              targetItemTpls: itemLabels.map((l) => l.toLowerCase()),
              targetItemLabels: itemLabels,
              quantity: 1,
              foundInRaid: false,
              targetMatch: "AnyOf",
            },
          ],
        })
      ),
    });
    const followUps = links.map((l) => makeTask({ taskId: l.targetTaskId, title: l.targetTaskId }));
    const { built: taskIndex, meta } = makeTestIndex([mainTask, ...followUps]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "task-main",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      ...followUps.map((f) => ({
        taskId: f.taskId,
        status: TaskStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      })),
    ]);

    const { container } = renderWithStore(
      <TaskDetailContent
        task={mainTask}
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        onSelectTask={() => {}}
      />,
      { meta, taskIndex, statusMaps },
      { reset: true }
    );

    const [shortList, longList] = container.querySelectorAll(".nrc-obj-items");
    expect(shortList?.querySelector("details")).toBeNull();
    expect(shortList?.textContent).toContain("SP-8");

    const details = longList?.querySelector("details");
    const toggle = details?.querySelector("summary");
    expect(toggle?.textContent).toBe("Show accepted items (4)");
    expect(details?.open).toBe(false);
    act(() => toggle?.click());
    expect(details?.open).toBe(true);
    expect(Array.from(details?.querySelectorAll("li") ?? [], (li) => li.textContent)).toEqual(
      [...labels].sort((a, b) => a.localeCompare(b))
    );

    const rows = Array.from(container.querySelectorAll(".nrc-unlock-row"));
    expect(rows[0]?.closest("section")?.querySelector("h3")?.textContent).toBe("Unlocks (3)");
    expect(rows.map((row) => row.querySelector(".nrc-trigger-pill")?.textContent ?? null)).toEqual([
      null,
      "On Accept",
      "On Finish",
    ]);
    for (const row of rows) {
      expect(row.querySelector(":scope > .nrc-tag-row:last-child")?.textContent).toContain(
        "Locked"
      );
    }
  });

  it("renders briefing photo, collapsible Trader Briefing, required keys with trader offer, saves personal note, and clears unsaved draft on profile switch", async () => {
    const unknownKeyTpl = "593962ca86f774068014d9af";
    const task = makeTask({
      taskId: "q-check",
      title: "Background Check",
      description: "Eliminate threats near the fuel tankers and extract safely.",
      requiredKeys: [
        {
          templateId: unknownKeyTpl,
          label: "Unknown key",
          mapId: "bigmap",
          room: "Rusted shack",
          optional: false,
        },
      ],
    });
    const {
      built: taskIndex,
      meta,
      index,
    } = makeTestIndex([task], {
      meta: {
        traderOffers: {
          [unknownKeyTpl]: [
            {
              assortId: "offer-unk",
              itemTpl: unknownKeyTpl,
              traderId: TEST_TRADER_IDS.THERAPIST,
              traderName: "Therapist",
              loyaltyLevel: 1,
              isBarter: false,
              costs: [
                {
                  templateId: TEST_ITEM_TPLS.ROUBLES,
                  label: "Roubles",
                  count: 2500,
                  isCurrency: true,
                },
              ],
            },
          ],
        },
      },
    });
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-check", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
    ]);

    installMockRaidBoardApi({
      state: {
        meta,
        index,
        profiles: {
          selectedProfileId: "pmc-a",
          profiles: [
            { profileId: "pmc-a", nickname: "Alpha", side: "Usec", level: 12 },
            { profileId: "pmc-b", nickname: "Bravo", side: "Bear", level: 15 },
          ],
        },
      },
    });

    await appStore.bootstrap();

    function DetailHarness() {
      useAppStore();
      return (
        <TaskDetailContent
          task={task}
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          onSelectTask={() => {}}
        />
      );
    }

    const { container } = mountComponent(<DetailHarness />);

    // Briefing photo is collapsed inside Show Trader Briefing so Objectives stay above the fold
    expect(container.querySelector(".nrc-task-briefing-photo")).toBeNull();
    expect(container.textContent).toContain("Required Keys (1)");
    expect(container.textContent).toContain("Therapist");

    const briefingBtn = container.querySelector<HTMLButtonElement>(
      ".nrc-task-briefing-section .nrc-detail-toggle-row > button"
    )!;
    const addNoteBtn = container.querySelector<HTMLButtonElement>(".nrc-note-panel button")!;
    expect(briefingBtn.textContent).toBe("Show Trader Briefing");
    expect(addNoteBtn.textContent).toBe("Add Personal Note");
    act(() => {
      briefingBtn.click();
      addNoteBtn.click();
    });
    expect(
      container.querySelector<HTMLImageElement>(".nrc-task-briefing-photo")?.getAttribute("src")
    ).toBe("/raidboard/assets/tasks/q-check");
    expect(container.querySelector(".nrc-task-briefing-text")?.textContent).toContain(
      "Eliminate threats near the fuel tankers"
    );

    const textarea = container.querySelector<HTMLTextAreaElement>("textarea.nrc-note-textarea")!;
    act(() => {
      textarea.value = "Check Dorm 205 jacket";
      textarea.dispatchEvent(new Event("input", { bubbles: true }));
    });
    await act(async () => {
      findButtonByText(container, /^Save$/).click();
      await flushMicrotasks();
    });
    expect(appStore.getState().taskNotes["q-check"]).toBe("Check Dorm 205 jacket");

    // Draft edits clear when switching active profile (editor remains open after save)
    const editArea = container.querySelector<HTMLTextAreaElement>("textarea.nrc-note-textarea")!;
    act(() => {
      editArea.value = "Unsaved Alpha draft";
      editArea.dispatchEvent(new Event("input", { bubbles: true }));
    });
    expect(editArea.value).toBe("Unsaved Alpha draft");

    await act(async () => {
      await appStore.selectProfile("pmc-b");
    });
    act(() => findButtonByText(container, "Add Personal Note").click());
    expect(container.querySelector<HTMLTextAreaElement>("textarea.nrc-note-textarea")?.value).toBe(
      ""
    );
  });

  it("renders Side-Task Storyline Impact Warning banner and navigates to the impacted Story chapter", () => {
    const sideTask = makeTask({
      taskId: "side-choose-friends",
      title: "Choose Your Friends Wisely",
      storyImpacts: [
        {
          sideTaskId: "side-choose-friends",
          sideTaskTitle: "Choose Your Friends Wisely",
          impactKind: "FailsStoryStep",
          severity: "Critical",
          chapterId: "batya",
          chapterName: "Batya",
          affectedStepId: "step-batya-1",
          affectedEndingIds: ["savior"],
          summary: "Completing this task prematurely conflicts with Batya squad intelligence.",
        },
      ],
    });
    const { built: taskIndex, meta } = makeTestIndex([sideTask]);
    const statusMaps = buildLiveStatusMaps([]);

    const { container } = renderWithStore(
      <TaskDetailContent
        task={sideTask}
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        onSelectTask={() => {}}
      />,
      { meta, taskIndex, statusMaps },
      { reset: true }
    );

    const impactPanel = container.querySelector(".nrc-story-impact-panel");
    expect(impactPanel).not.toBeNull();
    expect(impactPanel?.textContent).toContain("Storyline Impact Warning");
    expect(impactPanel?.textContent).toContain("Batya");
    expect(impactPanel?.textContent).toContain("Completing this task prematurely conflicts");

    act(() => findButtonByText(impactPanel!, "View in Story").click());
    expect(appStore.getState().route).toMatchObject({
      view: "story",
      storyTab: "chapters",
      chapter: "batya",
    });
  });

  it.each([
    { label: "omitted", metaPatch: {}, expectFirNote: true },
    {
      label: "traderPurchasesAreFir=false",
      metaPatch: { traderPurchasesAreFir: false },
      expectFirNote: true,
    },
    {
      label: "traderPurchasesAreFir=true",
      metaPatch: { traderPurchasesAreFir: true },
      expectFirNote: false,
    },
    {
      label: "traderPurchasesAreFoundInRaid=false",
      metaPatch: { traderPurchasesAreFoundInRaid: false },
      expectFirNote: true,
    },
    {
      label: "traderPurchasesAreFoundInRaid=true",
      metaPatch: { traderPurchasesAreFoundInRaid: true },
      expectFirNote: false,
    },
  ])(
    "renders passive TraderOffersBadge pills and toggles nonFirWarning when $label",
    ({ metaPatch, expectFirNote }) => {
      const t = createTranslator("en");
      const { built: taskIndex, meta } = makeTestIndex([], { meta: metaPatch });
      const traderOffers: Record<string, TraderItemOfferDto[]> = {
        marker: [
          {
            assortId: "marker-offer",
            itemTpl: "marker",
            traderId: TEST_TRADER_IDS.PRAPOR,
            traderName: "Prapor",
            loyaltyLevel: 1,
            isBarter: false,
            isRotatingStock: true,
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
      const offers = evaluateTraderOffersForTpls(["marker"], {
        traderOffers,
        taskIndex,
        cashBalances: { rub: 20_000, usd: 0, eur: 0 },
      });

      const { container } = renderWithStore(
        <TraderOffersBadge offers={offers} requiresFir />,
        { meta },
        { reset: true }
      );

      const readiness = container.querySelector(".nrc-offer-status-pill");
      expect(readiness?.textContent).toBe("Can Buy");
      expect(readiness?.tagName).toBe("SPAN");
      expect(container.querySelector("button, a, [role='button']")).toBeNull();
      expect(container.textContent).not.toContain("Live Stock");

      const firNote = container.querySelector(".nrc-trader-offers-fir-note");
      if (expectFirNote) {
        expect(firNote?.textContent).toBe(t("traderOffer.nonFirWarning"));
      } else {
        expect(firNote).toBeNull();
      }
    }
  );

  it("handles CraftSuggestionsBadge unlocked recipes, busy-tool state, and Escape without closing TaskDetailDrawer", () => {
    const task = makeTask({ taskId: "q-customs", title: "BP Depot" });
    const { built: taskIndex, meta } = makeTestIndex([task]);
    const statusMaps = buildLiveStatusMaps([]);

    const unlockedSuggestion: HideoutCraftSuggestion = {
      recipe: makeCraftRecipe({
        recipeId: "craft-1",
        isLocked: true,
        isUnlocked: true,
        requiredTaskIds: ["q-unlock"],
      }),
      recipeId: "craft-1",
      areaType: 10,
      areaName: "Workbench",
      requiredAreaLevel: 1,
      stationCurrentLevel: 1,
      stationReady: true,
      taskUnlocked: true,
      missingTaskIds: [],
      missingTaskTitles: [],
      ingredientsReadyCount: 2,
      ingredientsTotalCount: 2,
      hasBusyToolBlock: false,
      canCraftNow: true,
      endProductTpl: TEST_ITEM_TPLS.WIRES,
      endProductLabel: "Bundle of wires",
      count: 2,
      productionTimeSeconds: 1800,
      ingredients: [],
    };

    const busySuggestion: HideoutCraftSuggestion = {
      ...unlockedSuggestion,
      recipeId: "craft-busy",
      hasBusyToolBlock: true,
      canCraftNow: false,
      ingredientsReadyCount: 0,
      ingredientsTotalCount: 1,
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
      ],
    };

    function DrawerAndCraftHarness() {
      const s = useAppStore();
      return (
        <div>
          <CraftSuggestionsBadge suggestions={[unlockedSuggestion]} />
          <TaskDetailDrawer taskId={s.route.task} taskIndex={taskIndex} statusMaps={statusMaps} />
        </div>
      );
    }

    const { container } = renderWithStore(
      <DrawerAndCraftHarness />,
      { meta, taskIndex, statusMaps },
      { reset: true }
    );
    act(() => appStore.openTaskDrawer("q-customs"));
    expect(container.querySelector(".nrc-drawer")).not.toBeNull();

    act(() => container.querySelector<HTMLButtonElement>(".nrc-craft-pill")!.click());
    const popover = document.body.querySelector(".nrc-craft-popover");
    expect(popover).not.toBeNull();
    expect(popover?.textContent).not.toContain("Task Locked");

    // Pressing Escape closes the craft popover while keeping TaskDetailDrawer open
    act(() => {
      window.dispatchEvent(
        new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true })
      );
    });
    expect(document.body.querySelector(".nrc-craft-popover")).toBeNull();
    expect(container.querySelector(".nrc-drawer")).not.toBeNull();
    expect(appStore.getState().route.task).toBe("q-customs");

    // Busy tool suggestion renders locked pill and Tool in Active Craft in popover
    const busyMount = mountComponent(<CraftSuggestionsBadge suggestions={[busySuggestion]} />);
    const busyBtn = busyMount.container.querySelector<HTMLButtonElement>(".nrc-craft-pill")!;
    expect(busyBtn.classList.contains("is-locked")).toBe(true);
    expect(busyBtn.textContent).not.toContain("Craft Now");
    act(() => busyBtn.click());
    const busyPopover = document.body.querySelector(".nrc-craft-popover");
    expect(busyPopover?.textContent).toContain("Tool in Active Craft");
    expect(busyPopover?.textContent).toContain("0 / 1");
  });

  it("renders sequential duplicate Gunsmith attachment & category stash tags (1/1 then 0/1) in TaskDetailContent", () => {
    const baseM4Tpl = "tpl-m4a1";
    const railTpl = "tpl-25-inch-rail";
    const tacCatId = "cat-tactical-device";
    const qGunsmith = makeTask({
      taskId: "q-gs-dup",
      title: "Gunsmith - Part 4",
      traderId: TEST_TRADER_IDS.MECHANIC,
      objectives: [
        makeObjective({
          objectiveId: "o-gs-dup",
          conditionId: "c-gs-dup",
          taskId: "q-gs-dup",
          taskType: "WeaponAssembly",
          conditionText: "Modify M4A1 with 2x rails and 2x tactical devices",
          weaponAssembly: makeWeaponAssembly({
            targetItemTpls: [baseM4Tpl],
            targetItemLabels: ["M4A1"],
            containsItemTpls: [railTpl, railTpl],
            containsItemLabels: ["M-LOK 2.5 inch rail", "M-LOK 2.5 inch rail"],
            requiredCategoryIds: [tacCatId, tacCatId],
            requiredCategoryLabels: ["Tactical device", "Tactical device"],
          }),
        }),
      ],
    });
    const { built: taskIndex, meta } = makeTestIndex([qGunsmith]);
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-gs-dup", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
    ]);

    const { container } = renderWithStore(
      <TaskDetailContent
        task={qGunsmith}
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        onSelectTask={() => {}}
      />,
      {
        meta,
        taskIndex,
        statusMaps,
        inventoryStacks: [
          { templateId: baseM4Tpl, count: 1, foundInRaid: false },
          { templateId: railTpl, count: 1, foundInRaid: false },
        ],
        categoryCounts: { [tacCatId]: { total: 1, fir: 0 } },
      },
      { reset: true }
    );

    const specTags = Array.from(
      container.querySelectorAll(".nrc-gunsmith-specs .nrc-stash-tag"),
      (el) => el.textContent?.trim()
    );
    expect(specTags).toContain("✓ M-LOK 2.5 inch rail (1/1)");
    expect(specTags).toContain("· M-LOK 2.5 inch rail (0/1)");
    expect(specTags).toContain("✓ Tactical device (1/1)");
    expect(specTags).toContain("· Tactical device (0/1)");
  });

  it("renders rewards, start requirements, raid constraints, choice fork comparison, modded badge, and barter/locked TraderOffersBadge states", () => {
    const barterTpl = "tpl-cordura";
    const targetTpl = "tpl-mod-rail";
    const qRich = makeTask({
      taskId: "q-rich",
      title: "Rich Briefing Task",
      isModded: true,
      minLevel: 12,
      startRequirements: [
        { kind: "Level", compareMethod: ">=", value: 12 },
        { kind: "TraderLoyalty", traderId: TEST_TRADER_IDS.PRAPOR, compareMethod: ">=", value: 2 },
      ],
      rewards: [
        { type: "Experience", label: "XP", amount: 12_500 },
        { type: "Item", label: "Salewa", amount: 2 },
        {
          type: "TraderStanding",
          label: "Prapor +0.04",
          amount: null,
          targetTraderId: TEST_TRADER_IDS.PRAPOR,
          standingDelta: 0.04,
        },
        {
          type: "OfferUnlock",
          label: "BP 7.62x39",
          amount: null,
          targetTraderId: TEST_TRADER_IDS.PRAPOR,
        },
      ],
      failRules: [
        {
          rootConditionId: "fr-1",
          rootConditionType: "Quest",
          category: "TaskConsequence",
          triggerKind: "Complete",
          effectKind: "Fail",
          effectScope: "Task",
          targetTaskId: "q-rival",
          targetStatuses: [TaskStatus.Success],
        },
        {
          rootConditionId: "fr-retired",
          rootConditionType: "Quest",
          category: "TaskConsequence",
          triggerKind: "TaskStatus",
          effectKind: "FailThisTask",
          effectScope: "Task",
          targetTaskId: "596a101f86f7741ddb481582",
          targetStatuses: [TaskStatus.Success],
        },
      ],
      objectives: [
        makeObjective({
          objectiveId: "o-rich-kill",
          conditionId: "c-rich-kill",
          taskId: "q-rich",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "Kills",
          conditionText: "Eliminate 5 PMCs at night",
          requiredCount: 5,
          raidConstraints: {
            daytimeFrom: 22,
            daytimeTo: 5,
            weaponLabels: ["AKM"],
            equipmentGroupLabels: [["Ushanka"]],
            equipmentExclusiveGroupLabels: [["Body Armor"]],
          },
        }),
      ],
    });
    const qRival = makeTask({
      taskId: "q-rival",
      title: "Rival Task",
      traderId: TEST_TRADER_IDS.THERAPIST,
      failRules: [
        {
          rootConditionId: "fr-2",
          rootConditionType: "Quest",
          category: "TaskConsequence",
          triggerKind: "Complete",
          effectKind: "Fail",
          effectScope: "Task",
          targetTaskId: "q-rich",
          targetStatuses: [TaskStatus.Success],
        },
      ],
    });
    const traderOffers: Record<string, TraderItemOfferDto[]> = {
      [targetTpl]: [
        {
          assortId: "off-barter-locked",
          itemTpl: targetTpl,
          traderId: TEST_TRADER_IDS.PRAPOR,
          traderName: "Prapor",
          loyaltyLevel: 3,
          requiredTaskId: "q-rival",
          isBarter: true,
          bundleItemTpl: "tpl-preset",
          bundleItemLabel: "SOPMOD Preset",
          costs: [{ templateId: barterTpl, label: "Cordura", count: 2, isCurrency: false }],
        },
        {
          assortId: "off-cash-short",
          itemTpl: targetTpl,
          traderId: TEST_TRADER_IDS.THERAPIST,
          traderName: "Therapist",
          loyaltyLevel: 1,
          isBarter: false,
          costs: [
            {
              templateId: TEST_ITEM_TPLS.ROUBLES,
              label: "Roubles",
              count: 500_000,
              isCurrency: true,
            },
          ],
        },
      ],
    };

    const { built: taskIndex, meta } = makeTestIndex([qRich, qRival], { meta: { traderOffers } });
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-rich", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      { taskId: "q-rival", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
    ]);
    const traderStatusById = new Map([
      [
        TEST_TRADER_IDS.PRAPOR,
        {
          traderId: TEST_TRADER_IDS.PRAPOR,
          loyaltyLevel: 1,
          salesSum: 0,
          standing: 0,
          nextResupply: 0,
          unlocked: true,
          disabled: false,
        },
      ],
      [
        TEST_TRADER_IDS.THERAPIST,
        {
          traderId: TEST_TRADER_IDS.THERAPIST,
          loyaltyLevel: 1,
          salesSum: 0,
          standing: 0,
          nextResupply: 0,
          unlocked: true,
          disabled: false,
        },
      ],
    ]);

    const offers = evaluateTraderOffersForTpls([targetTpl], {
      traderOffers,
      taskIndex,
      statusMaps,
      traderStatusById,
      inventoryStacks: [{ templateId: barterTpl, count: 1, foundInRaid: false }],
      cashBalances: { rub: 10_000, usd: 0, eur: 0 },
    });

    const { container } = renderWithStore(
      <div>
        <TaskDetailContent
          task={qRich}
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          onSelectTask={() => {}}
        />
        <TraderOffersBadge offers={offers} />
      </div>,
      {
        meta,
        taskIndex,
        statusMaps,
        traderStatusById,
        cashBalances: { rub: 10_000, usd: 0, eur: 0 },
      },
      { reset: true }
    );

    const text = container.textContent ?? "";
    expect(text).toContain("Rich Briefing Task");
    expect(text).toContain("12,500");
    expect(text).toContain("BP 7.62x39");
    expect(text).toContain("AKM");
    expect(text).toContain("Ushanka");
    expect(text).toContain("Rival Task");
    expect(text).not.toContain("596a101f86f7741ddb481582");
    expect(text).toContain("Insufficient Cash");
    expect(text).toContain("Needs LL3");
    expect(text).toContain("Cordura");
  });

  it("summarizes multi-item requirements by category, badges craftable station/lock inside accepted items, and decouples note from briefing", () => {
    const qMeds = makeTask({
      taskId: "q-meds-multi",
      title: "First Aid",
      traderId: TEST_TRADER_IDS.THERAPIST,
      description: "Bring me any three found in raid medical items.",
      objectives: [
        makeObjective({
          objectiveId: "o-meds",
          conditionId: "c-meds",
          taskId: "q-meds-multi",
          taskType: "HandoverItem",
          conditionText: "Hand over any found in raid medicine items",
          requiredCount: 3,
          requiredItems: [
            {
              targetItemTpls: ["tpl-salewa", "tpl-ifak", "tpl-cheese", "tpl-balm"],
              targetItemLabels: ["Salewa", "IFAK", "AI-2 medkit", "Golden Star balm"],
              quantity: 3,
              foundInRaid: true,
              targetMatch: "AnyOf",
            },
          ],
        }),
      ],
    });
    const { built: taskIndex, meta } = makeTestIndex([qMeds]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-meds-multi",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const hideoutProgress = {
      apiVersion: "1.1.0",
      hideoutVersion: "h-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      profile: { profileId: "p-1", nickname: "Tester", side: "Usec", level: 10 },
      areas: [
        {
          type: 7,
          name: "Medstation",
          currentLevel: 1,
          maxLevel: 3,
          progress01: 0.33,
          isConstructing: false,
          currentStageDescription: "",
          nextStage: null,
          upcomingStages: [],
        },
      ],
      craftRecipes: [
        {
          recipeId: "craft-salewa",
          areaType: 7,
          areaName: "Medstation",
          requiredAreaLevel: 1,
          productionTimeSeconds: 1800,
          endProductTpl: "tpl-salewa",
          endProductLabel: "Salewa",
          count: 1,
          isLocked: false,
          requiredTaskIds: [],
          ingredients: [],
        },
        {
          recipeId: "craft-ifak",
          areaType: 7,
          areaName: "Medstation",
          requiredAreaLevel: 2,
          productionTimeSeconds: 2400,
          endProductTpl: "tpl-ifak",
          endProductLabel: "IFAK",
          count: 1,
          isLocked: false,
          requiredTaskIds: [],
          ingredients: [],
        },
      ],
      activeCrafts: [],
    };

    const { container } = renderWithStore(
      <TaskDetailContent
        task={qMeds}
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        onSelectTask={() => {}}
      />,
      { meta, taskIndex, statusMaps, hideoutProgress },
      { reset: true }
    );

    const pill = container.querySelector(".nrc-item-pill")!;
    expect(pill.textContent).toContain("3×");
    expect(pill.textContent).toContain("medicine items");
    expect(pill.textContent).toContain("(4 accepted)");
    expect(pill.textContent).not.toContain("+2 more");
    // No redundant bottom Craftable (N) pill for large multi-item dropdowns
    expect(container.querySelector(".nrc-craft-pill")).toBeNull();

    // Accepted items dropdown shows Medstation Lv.1 (ready) and Medstation Lv.2 (locked)
    const rows = Array.from(container.querySelectorAll(".nrc-accepted-item-row"));
    expect(rows).toHaveLength(4);
    expect(rows[0].textContent).toContain("Salewa");
    expect(rows[0].querySelector(".nrc-accepted-craft-badge.is-ready")?.textContent).toContain(
      "Medstation Lv.1"
    );
    expect(rows[1].textContent).toContain("IFAK");
    expect(rows[1].querySelector(".nrc-accepted-craft-badge.is-locked")?.textContent).toContain(
      "Medstation Lv.2"
    );

    // Personal Note and Trader Briefing toggle independently with Hide button
    const addNoteBtn = Array.from(container.querySelectorAll("button")).find((b) =>
      b.textContent?.includes("Add Personal Note")
    )!;
    act(() => addNoteBtn.click());
    expect(container.querySelector(".nrc-note-textarea")).not.toBeNull();
    const hideNoteBtn = Array.from(
      container.querySelectorAll<HTMLButtonElement>(".nrc-note-panel button")
    ).find((b) => b.textContent?.trim() === "Hide")!;
    act(() => hideNoteBtn.click());
    expect(container.querySelector(".nrc-note-textarea")).toBeNull();
  });

  it("extracts category labels for 'from the X category', colon-delimited, and bare 'items' fallback objectives", () => {
    const fourTpls = ["tpl-1", "tpl-2", "tpl-3", "tpl-4"];
    const qCategories = makeTask({
      taskId: "q-categories",
      title: "Scavenger & Plates",
      traderId: TEST_TRADER_IDS.PRAPOR,
      objectives: [
        makeObjective({
          objectiveId: "obj-from",
          conditionId: "c-from",
          taskId: "q-categories",
          taskType: "HandoverItem",
          conditionText: "Hand over any found in raid items from the Food category",
          requiredCount: 5,
          requiredItems: [
            {
              targetItemTpls: fourTpls,
              targetItemLabels: ["A", "B", "C", "D"],
              quantity: 5,
              foundInRaid: true,
              targetMatch: "AnyOf",
            },
          ],
        }),
        makeObjective({
          objectiveId: "obj-colon",
          conditionId: "c-colon",
          taskId: "q-categories",
          taskType: "FindItem",
          conditionText: "Find the item in raid: any Kalashnikov AK-74 assault rifle",
          requiredCount: 2,
          requiredItems: [
            {
              targetItemTpls: fourTpls,
              targetItemLabels: ["A", "B", "C", "D"],
              quantity: 2,
              foundInRaid: true,
              targetMatch: "AnyOf",
            },
          ],
        }),
        makeObjective({
          objectiveId: "obj-plates",
          conditionId: "c-plates",
          taskId: "q-categories",
          taskType: "HandoverItem",
          conditionText: "Hand over the found in raid items: Class 4 or higher ballistic plates",
          requiredCount: 2,
          requiredItems: [
            {
              targetItemTpls: fourTpls,
              targetItemLabels: ["A", "B", "C", "D"],
              quantity: 2,
              foundInRaid: true,
              targetMatch: "AnyOf",
            },
          ],
        }),
        makeObjective({
          objectiveId: "obj-bare",
          conditionId: "c-bare",
          taskId: "q-categories",
          taskType: "HandoverItem",
          conditionText: "Hand over the items",
          requiredCount: 1,
          requiredItems: [
            {
              targetItemTpls: fourTpls,
              targetItemLabels: ["A", "B", "C", "D"],
              quantity: 1,
              foundInRaid: false,
              targetMatch: "AnyOf",
            },
          ],
        }),
      ],
    });

    const { built: taskIndex, meta } = makeTestIndex([qCategories]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-categories",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const { container } = renderWithStore(
      <TaskDetailContent
        task={qCategories}
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        onSelectTask={() => {}}
      />,
      { meta, taskIndex, statusMaps, taskNotes: { "q-categories": "Bring backpack" } },
      { reset: true }
    );

    const pillTexts = Array.from(container.querySelectorAll(".nrc-item-pill"), (p) =>
      p.textContent?.trim()
    );
    expect(pillTexts[0]).toContain("Food (4 accepted)");
    expect(pillTexts[1]).toContain("Kalashnikov AK-74 assault rifle (4 accepted)");
    expect(pillTexts[2]).toContain("Class 4 or higher ballistic plates (4 accepted)");
    expect(pillTexts[3]).toContain("accepted items (4 accepted)");

    // Saved personal note starts expanded and can still be collapsed via Hide
    expect(container.querySelector(".nrc-note-textarea")).not.toBeNull();
    const hideBtn = Array.from(
      container.querySelectorAll<HTMLButtonElement>(".nrc-note-panel button")
    ).find((b) => b.textContent?.trim() === "Hide")!;
    act(() => hideBtn.click());
    expect(container.querySelector(".nrc-note-textarea")).toBeNull();
  });

  it("dedupes doubled BTR choice forks & fail rules, humanizes kill-rule bot roles, inlines single items, links achievement rewards, drops redundant reward prefixes, and uses compact Gunsmith offers", () => {
    const qFriends = makeTask({
      taskId: "q-friends",
      title: "Choose Your Friends Wisely",
      traderId: TEST_TRADER_IDS.SKIER,
      acceptDelaySecondsMin: 3600,
      storyImpacts: [
        {
          sideTaskId: "q-friends",
          sideTaskTitle: "Choose Your Friends Wisely",
          chapterId: "batya",
          chapterName: "Batya",
          affectedStepId: "step-1",
          affectedEndingIds: ["savior"],
          impactKind: "FailsStoryStep",
          severity: "Critical",
          summary: "Completing this can lock Batya.",
        },
      ],
      failRules: [
        {
          rootConditionId: "f-choice-1",
          rootConditionType: "Quest",
          category: "TaskConsequence",
          triggerKind: "TaskStatus",
          effectKind: "Fail",
          effectScope: "Task",
          targetTaskId: "q-indep-a",
          targetStatuses: [TaskStatus.Success],
        },
        {
          rootConditionId: "f-choice-2",
          rootConditionType: "Quest",
          category: "TaskConsequence",
          triggerKind: "TaskStatus",
          effectKind: "Fail",
          effectScope: "Task",
          targetTaskId: "q-indep-b",
          targetStatuses: [TaskStatus.Success],
        },
        {
          rootConditionId: "f-kill-all",
          rootConditionType: "CounterCreator",
          category: "KillRule",
          triggerKind: "Kill",
          effectKind: "Fail",
          effectScope: "Task",
          killTargets: ["Savage"],
          killBotRoles: [
            "assault",
            "savage",
            "marksman",
            "bossBoar",
            "bossTagilla",
            "followerBully",
          ],
        },
      ],
      startRequirements: [
        {
          kind: "TraderLoyalty",
          traderId: TEST_TRADER_IDS.SKIER,
          compareMethod: ">=",
          value: 2,
        },
      ],
      unlockedBy: [
        {
          trigger: "OnComplete",
          sourceTaskId: "q-prereq",
          targetTaskId: "q-friends",
          targetTraderId: TEST_TRADER_IDS.SKIER,
          targetStatuses: [TaskStatus.Success],
          availableAfterSeconds: 3600,
        },
      ],
      objectives: [
        makeObjective({
          objectiveId: "obj-single-key",
          conditionId: "c-key",
          taskId: "q-friends",
          taskType: "FindItem",
          conditionText: "Obtain the key to the fuel tanker truck",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          requiredCount: 1,
          requiredItems: [
            {
              targetItemTpls: ["tpl-machinery-key"],
              targetItemLabels: ["Machinery key"],
              quantity: 1,
              foundInRaid: false,
              targetMatch: "AnyOf",
            },
          ],
        }),
        makeObjective({
          objectiveId: "obj-gunsmith",
          conditionId: "c-gunsmith",
          taskId: "q-friends",
          taskType: "WeaponAssembly",
          conditionText: "Modify a T-5000M",
          requiredCount: 1,
          weaponAssembly: {
            targetItemTpls: ["tpl-t5000"],
            targetItemLabels: ["ORSIS T-5000M"],
            containsItemTpls: [],
            containsItemLabels: [],
            requiredCategoryIds: [],
            requiredCategoryLabels: [],
            durability: null,
            ergonomics: null,
            recoil: null,
            magazineCapacity: null,
            weight: null,
            width: null,
            height: null,
            baseAccuracy: null,
            effectiveDistance: null,
            muzzleVelocity: null,
            emptyTacticalSlot: null,
          },
        }),
      ],
      rewards: [
        { type: "Experience", amount: 10000, label: "10,000 EXP" },
        {
          type: "TraderStanding",
          targetTraderId: TEST_TRADER_IDS.SKIER,
          amount: 0.25,
          label: "Skier Rep +0.25",
        },
        { type: "Item", sourceItemTpl: TEST_ITEM_TPLS.ROUBLES, label: "Roubles", amount: 50000 },
        {
          type: "Achievement",
          sourceItemTpl: "ach-all-wheel-drive",
          amount: null,
          label: "Unlocks achievement All-Wheel Drive",
        },
      ],
    });
    const qIndepA = makeTask({
      taskId: "q-indep-a",
      title: "The Price of Independence",
      traderId: TEST_TRADER_IDS.PRAPOR,
      failRules: [
        {
          rootConditionId: "f-a",
          rootConditionType: "Quest",
          category: "TaskConsequence",
          triggerKind: "TaskStatus",
          effectKind: "Fail",
          effectScope: "Task",
          targetTaskId: "q-friends",
          targetStatuses: [TaskStatus.Success],
        },
      ],
    });
    const qIndepB = makeTask({
      taskId: "q-indep-b",
      title: "The Price of Independence",
      traderId: TEST_TRADER_IDS.PRAPOR,
      failRules: [
        {
          rootConditionId: "f-b",
          rootConditionType: "Quest",
          category: "TaskConsequence",
          triggerKind: "TaskStatus",
          effectKind: "Fail",
          effectScope: "Task",
          targetTaskId: "q-friends",
          targetStatuses: [TaskStatus.Success],
        },
      ],
    });
    const qPrereq = makeTask({ taskId: "q-prereq", title: "Killer Argument" });

    const { built: taskIndex, meta } = makeTestIndex([qFriends, qIndepA, qIndepB, qPrereq], {
      meta: {
        traderOffers: {
          "tpl-t5000": [
            {
              traderId: TEST_TRADER_IDS.SKIER,
              traderName: "Skier",
              assortId: "a-t5000",
              itemTpl: "tpl-t5000",
              loyaltyLevel: 2,
              isBarter: false,
              costs: [
                {
                  templateId: TEST_ITEM_TPLS.ROUBLES,
                  label: "Roubles",
                  count: 91857,
                  isCurrency: true,
                },
              ],
            },
          ],
        },
      },
    });
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-friends", status: TaskStatus.Locked, completedConditionIds: [], objectives: [] },
      { taskId: "q-prereq", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
    ]);

    const openAchSpy = vi.spyOn(appStore, "openAchievementInDossier").mockImplementation(() => {});
    try {
      const { container } = renderWithStore(
        <TaskDetailContent
          task={qFriends}
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          onSelectTask={() => {}}
        />,
        { meta, taskIndex, statusMaps },
        { reset: true }
      );

      // 1. Doubled "The Price of Independence" collapses to 1 card in Branching Choice and 1 row in Can Fail If
      const forkTitles = Array.from(container.querySelectorAll(".nrc-fork-title"), (el) =>
        el.textContent?.trim()
      ).sort();
      expect(forkTitles).toEqual(["Choose Your Friends Wisely", "The Price of Independence"]);
      const failTexts = Array.from(container.querySelectorAll(".nrc-fail-item"), (el) =>
        el.textContent?.trim()
      );
      expect(failTexts.filter((txt) => txt?.includes("The Price of Independence"))).toHaveLength(1);

      // 2. Kill rule bot roles are translated to plain English instead of raw BSG role strings
      const killRuleText = failTexts.find((txt) => txt?.includes("any Scav, Boss, or Guard"));
      expect(killRuleText).toBeDefined();
      expect(container.textContent).not.toContain("bossBoar");
      expect(container.textContent).not.toContain("followerBully");

      // 3. Shortened Story Risk badge
      expect(container.textContent).toContain("Story Risk");
      expect(container.textContent).not.toContain("Can Fail Story Step");

      // 4. Single concise item is inlined into .nrc-obj-tags instead of a separate .nrc-obj-items row
      const inlinePill = container.querySelector(".nrc-obj-tags .nrc-item-pill.is-inline");
      expect(inlinePill?.textContent).toContain("1×");
      expect(inlinePill?.textContent).toContain("Machinery key");
      expect(container.querySelector(".nrc-obj-items")).toBeNull();

      // 5. Compact Gunsmith offer summary
      const offerSummary = container.querySelector(".nrc-gunsmith-offers-summary");
      expect(offerSummary?.textContent).toContain("Buy · 1 offer");
      expect(offerSummary?.textContent).toContain("91,857");

      // 6. Unified Requirements & clear time badges (omits duplicate +1h on single prereq)
      expect(container.textContent).toContain("Requirements (2)");
      expect(container.textContent).toContain("1h unlock wait");
      expect(container.textContent).toContain("~1h total wait");
      const prereqRowText = container.querySelector(".nrc-rel-item")?.textContent ?? "";
      expect(prereqRowText).not.toContain("+1h");
      expect(prereqRowText).not.toContain("1h wait");

      // 7. Redundant reward prefix pills (XP, Trader Rep, Item) omitted; Achievement reward is clickable
      const rewardTags = Array.from(
        container.querySelectorAll(".nrc-reward-item .nrc-reward-type"),
        (el) => el.textContent?.trim()
      );
      expect(rewardTags).not.toContain("XP");
      expect(rewardTags).not.toContain("Trader Rep");
      expect(rewardTags).not.toContain("Item");
      expect(rewardTags).toContain("Achievement");

      const achBtn = container.querySelector<HTMLButtonElement>(".nrc-reward-item .nrc-link-btn");
      expect(achBtn?.textContent).toContain("All-Wheel Drive");
      act(() => achBtn?.click());
      expect(openAchSpy).toHaveBeenCalledWith("ach-all-wheel-drive");
    } finally {
      openAchSpy.mockRestore();
    }
  });

  it("renders live met/unmet Requirements chips, omits empty Unlocks, drops Purchase Unlock badge, inlines up to 2 concise items, renders gold checkmark FIR badges, and suppresses trader offers on FIR objectives unless traderPurchasesAreFir", () => {
    const task = makeTask({
      taskId: "q-detail-layout",
      taskName: "Detail Layout",
      title: "Detail Layout",
      traderId: TEST_TRADER_IDS.PRAPOR,
      minLevel: 20,
      startRequirements: [
        { kind: "Level", compareMethod: ">=", value: 15 },
        { kind: "TraderLoyalty", traderId: TEST_TRADER_IDS.PRAPOR, compareMethod: ">=", value: 4 },
      ],
      rewards: [
        {
          stage: "Success",
          type: "AssortmentUnlock",
          amount: 1,
          label: "Unlock purchase of BP ammo at Prapor LL4",
        },
      ],
      objectives: [
        makeObjective({
          conditionId: "obj-fir-cap",
          taskType: "FindItem",
          conditionText: "Find Tagilla's BOSS cap in raid",
          requiredItems: [
            {
              targetItemTpls: ["tpl-boss-cap"],
              targetItemLabels: ["BOSS cap"],
              quantity: 1,
              foundInRaid: true,
              targetMatch: "Exact",
            },
          ],
          map: { id: "factory", name: "Factory", source: "Resolved" },
        }),
        makeObjective({
          conditionId: "obj-two-keys",
          taskType: "FindItem",
          conditionText: "Find keys",
          requiredItems: [
            {
              targetItemTpls: ["tpl-key-a", "tpl-key-b"],
              targetItemLabels: ["Dorm 206 key", "Machinery key"],
              quantity: 1,
              foundInRaid: false,
              targetMatch: "AnyOf",
            },
          ],
          map: { id: "customs", name: "Customs", source: "Resolved" },
        }),
      ],
    });

    const { built: taskIndex, meta } = makeTestIndex([task]);
    const traderMeta = {
      ...meta,
      traderPurchasesAreFir: false,
      traderOffers: {
        "tpl-boss-cap": [
          {
            assortId: "fence-cap-1",
            itemTpl: "tpl-boss-cap",
            traderId: "579dc571d53a0658a154fbec",
            traderName: "Fence",
            loyaltyLevel: 1,
            isBarter: false,
            costs: [
              {
                templateId: "5449016a4bdc2d6f028b456f",
                label: "Roubles",
                count: 13532,
                isCurrency: true,
              },
            ],
          },
        ],
      },
    };
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-detail-layout",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const traderStatusById = new CaseInsensitiveMap([
      [
        TEST_TRADER_IDS.PRAPOR,
        {
          traderId: TEST_TRADER_IDS.PRAPOR,
          loyaltyLevel: 3,
          standing: 0.45,
          salesSum: 1_500_000,
          nextResupply: 0,
          unlocked: true,
          disabled: false,
        },
      ],
    ]);

    const { container, unmount } = renderWithStore(
      <TaskDetailContent
        task={taskIndex.taskById.get("q-detail-layout")!}
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        onSelectTask={() => {}}
      />,
      {
        meta: traderMeta,
        taskIndex,
        statusMaps,
        traderStatusById,
        activeProfile: {
          profileId: "pmc-1",
          nickname: "Operator",
          side: "Usec",
          level: 28,
        },
      },
      { reset: true }
    );

    // 1. Live met/unmet Requirements chips (Lv 28 >= 15 met ✓; Prapor LL 3 < 4 unmet ✗)
    expect(container.textContent).toContain("Requirements (2)");
    const metChips = container.querySelectorAll(".nrc-req-chip.is-met");
    const unmetChips = container.querySelectorAll(".nrc-req-chip.is-unmet");
    expect(metChips.length).toBe(1);
    expect(unmetChips.length).toBe(1);
    expect(metChips[0]?.textContent).toContain("✓");
    expect(unmetChips[0]?.textContent).toContain("✗");

    // 2. Empty Unlocks section is omitted completely
    expect(container.textContent).not.toContain("Unlocks (0)");
    expect(container.textContent).not.toContain("End of chain");

    // 3. Purchase Unlock prefix badge is omitted on AssortmentUnlock rewards
    const rewardTypes = Array.from(
      container.querySelectorAll(".nrc-reward-item .nrc-reward-type"),
      (el) => el.textContent?.trim()
    );
    expect(rewardTypes).not.toContain("Purchase Unlock");
    expect(container.textContent).toContain("Unlock purchase of BP ammo at Prapor LL4");

    // 4. Gold checkmark FIR badge and suppressed Fence offer when traderPurchasesAreFir === false
    const firBadge = container.querySelector(".nrc-fir-badge");
    expect(firBadge?.textContent).toBe("✓");
    expect(firBadge?.getAttribute("data-fir")).toBe("true");
    expect(container.textContent).not.toContain("13,532");
    expect(container.textContent).not.toContain("Bought/bartered items aren't FIR");

    // 5. Up to 2 concise items inline in .nrc-obj-tags
    const inlineTwo = container.querySelectorAll(".nrc-obj-tags .nrc-item-pill.is-inline");
    expect(inlineTwo.length).toBe(2);
    unmount();

    // When traderPurchasesAreFir === true (mod override), trader offer IS shown on FIR objective
    const firModMount = renderWithStore(
      <TaskDetailContent
        task={taskIndex.taskById.get("q-detail-layout")!}
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        onSelectTask={() => {}}
      />,
      {
        meta: { ...traderMeta, traderPurchasesAreFir: true },
        taskIndex,
        statusMaps,
        traderStatusById,
      },
      { reset: true }
    );
    expect(firModMount.container.textContent).toContain("13,532");
    firModMount.unmount();
  });

  it("condenses 3+ bosses and 3+ maps into popovers, links task requirements, omits On Complete & Hideout badges, and confirms re-pinning completed tasks", () => {
    const qPreA = makeTask({
      taskId: "q-pre-a",
      title: "Alpha Prereq",
      traderId: TEST_TRADER_IDS.PRAPOR,
    });
    const qPreB = makeTask({
      taskId: "q-pre-b",
      title: "Beta Prereq",
      traderId: TEST_TRADER_IDS.PRAPOR,
    });
    const qMain = makeTask({
      taskId: "q-main-condensed",
      title: "Boss & Multi-Map Hunt",
      traderId: TEST_TRADER_IDS.RAGMAN,
      unlockedBy: [
        {
          trigger: "OnComplete",
          sourceTaskId: "q-pre-a",
          targetTaskId: "q-main-condensed",
          targetTraderId: TEST_TRADER_IDS.PRAPOR,
          targetStatuses: null,
          availableAfterSeconds: null,
          availableAfterSecondsMax: null,
        },
      ],
      startRequirements: [
        {
          kind: "UnlockRequirement",
          compareMethod: null,
          value: null,
          traderId: null,
          targetId: "q-pre-a,q-pre-b",
          label: "Complete Alpha Prereq or Beta Prereq",
        },
      ],
      objectives: [
        makeObjective({
          objectiveId: "o-multi-map",
          conditionId: "c-multi-map",
          taskId: "q-main-condensed",
          taskType: "Elimination",
          conditionText: "Eliminate any Boss",
          requiredCount: 5,
          map: {
            id: "customs",
            name: "Customs",
            source: "MultipleMaps",
            ids: ["customs", "woods", "shoreline"],
            names: ["Customs", "Woods", "Shoreline"],
          },
          killTargets: ["bossBully", "bossKojaniy", "bossSanitar"],
        }),
      ],
      rewards: [
        {
          type: "HideoutCustomization",
          label: "Hideout Customization: Laminate",
          amount: null,
          sourceItemTpl: null,
          stage: "Success",
        },
      ],
    });
    const { built: taskIndex, meta } = makeTestIndex([qPreA, qPreB, qMain], {
      meta: {
        mapBossSpawns: {
          customs: [{ bossId: "bossBully", displayName: "Reshala", spawnChance: 50 }],
          woods: [{ bossId: "bossKojaniy", displayName: "Shturman", spawnChance: 50 }],
          shoreline: [{ bossId: "bossSanitar", displayName: "Sanitar", spawnChance: 50 }],
        },
      },
    });
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-main-condensed",
        status: TaskStatus.Success,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-pre-a",
        status: TaskStatus.Success,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const onSelectTask = vi.fn();
    const togglePinSpy = vi.spyOn(appStore, "togglePinnedTask").mockImplementation(() => {});
    try {
      const { container, unmount } = renderWithStore(
        <TaskDetailContent
          task={taskIndex.taskById.get("q-main-condensed")!}
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          onSelectTask={onSelectTask}
        />,
        { meta, taskIndex, statusMaps },
        { reset: true }
      );

      // 1. Condensed Boss Spawns (3) and Multiple Maps (3) pills
      expect(container.textContent).toContain("Boss Spawns (3)");
      expect(container.textContent).toContain("Multiple Maps (3)");

      // 2. On Complete trigger badge omitted on prerequisite rows
      expect(container.textContent).not.toContain("On Complete");

      // 3. AnyQuests requirement renders clickable task buttons for Alpha Prereq & Beta Prereq
      const reqBtn = Array.from(
        container.querySelectorAll<HTMLButtonElement>(".nrc-req-chip-links button")
      ).find((b) => b.textContent?.includes("Beta Prereq"));
      expect(reqBtn).toBeDefined();
      act(() => reqBtn?.click());
      expect(onSelectTask).toHaveBeenCalledWith("q-pre-b");

      // 4. Redundant Hideout reward type badge omitted on Hideout Customization
      const rewardBadges = Array.from(
        container.querySelectorAll(".nrc-reward-item .nrc-reward-type"),
        (el) => el.textContent?.trim()
      );
      expect(rewardBadges).not.toContain("Hideout");
      expect(container.textContent).toContain("Hideout Customization: Laminate");

      // 5. Re-pinning an already-completed task requires confirmation click
      const pinBtn = container.querySelector<HTMLButtonElement>(
        ".nrc-detail-actions .nrc-pin-btn"
      )!;
      act(() => pinBtn.click());
      expect(togglePinSpy).not.toHaveBeenCalled();
      expect(pinBtn.textContent).toContain("Pin completed?");
      act(() => pinBtn.click());
      expect(togglePinSpy).toHaveBeenCalledWith("q-main-condensed", { allowCompleted: true });

      unmount();
    } finally {
      togglePinSpy.mockRestore();
    }
  });
});
