// @vitest-environment happy-dom

import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { App } from "../App";
import { TaskDetailDrawer } from "../components/TaskDetailDrawer";
import { buildLiveStatusMaps } from "../domain/taskIndex";
import { appStore, useAppStore } from "../state/store";
import { TaskStatus } from "../types/api";
import { TaskTreeView } from "../views/TaskTreeView";
import { makeTask, makeTestIndex, makeTrader, TEST_TRADER_IDS } from "./helpers/fixtures";
import {
  cleanupMountedComponents,
  findButtonByText,
  findCheckboxByLabel,
  mustQuery,
  renderWithStore,
} from "./helpers/render";

describe("TaskTreeView", () => {
  beforeEach(() => {
    window.localStorage.clear();
    window.history.replaceState(null, "", "/raidboard");
    appStore.resetForTest();
  });

  afterEach(() => {
    cleanupMountedComponents();
    appStore.destroy();
  });

  it("opens TaskDetailDrawer when clicking a task node without dragging and highlights task via showTaskInTraderTree", () => {
    const qDebut = makeTask({
      taskId: "q-debut",
      title: "Debut",
      traderId: TEST_TRADER_IDS.PRAPOR,
    });
    const { built: taskIndex, meta } = makeTestIndex([qDebut]);
    const statusMaps = buildLiveStatusMaps([]);

    function TreeWithDrawer() {
      const taskId = useAppStore().route.task;
      return (
        <>
          <TaskTreeView
            taskIndex={taskIndex}
            statusMaps={statusMaps}
            selectedTraderId={TEST_TRADER_IDS.PRAPOR}
            focusTaskId={null}
            selectedDrawerTaskId={taskId}
            onOpenSearch={() => {}}
          />
          <TaskDetailDrawer taskId={taskId} taskIndex={taskIndex} statusMaps={statusMaps} />
        </>
      );
    }

    const { container } = renderWithStore(
      <TreeWithDrawer />,
      { meta, taskIndex, statusMaps },
      { reset: true }
    );

    expect(container.querySelector(".nrc-drawer")).toBeNull();
    const node = container.querySelector(".nrc-dag-node");
    if (!node) throw new Error("Expected the Debut task node");
    const pointer = { bubbles: true, pointerId: 1, pointerType: "mouse", clientX: 30, clientY: 30 };

    act(() => {
      node.dispatchEvent(new PointerEvent("pointerdown", { ...pointer, buttons: 1 }));
      node.dispatchEvent(new PointerEvent("pointerup", pointer));
      node.dispatchEvent(new MouseEvent("click", { bubbles: true }));
    });

    expect(container.querySelector(".nrc-drawer .nrc-detail-title")?.textContent).toBe("Debut");

    // showTaskInTraderTree closes the drawer, switches to tree view, and highlights the task
    act(() => appStore.showTaskInTraderTree("q-debut"));
    expect(appStore.getState().route.view).toBe("tree");
    expect(appStore.getState().route.task).toBeNull();
    expect(appStore.getState().treeHighlightedTaskId).toBe("q-debut");

    // Rendering TaskTreeView in focus subgraph mode highlights the focused task path
    const qFollow = makeTask({
      taskId: "q-checking",
      title: "Checking",
      traderId: TEST_TRADER_IDS.PRAPOR,
      prerequisiteTaskIds: ["q-debut"],
    });
    const { built: chainIndex, meta: chainMeta } = makeTestIndex([qDebut, qFollow]);
    const focusMount = renderWithStore(
      <TaskTreeView
        taskIndex={chainIndex}
        statusMaps={statusMaps}
        selectedTraderId={TEST_TRADER_IDS.PRAPOR}
        focusTaskId="q-checking"
        selectedDrawerTaskId={null}
        onOpenSearch={() => {}}
      />,
      { meta: chainMeta, taskIndex: chainIndex, statusMaps },
      { reset: true }
    );
    expect(focusMount.container.querySelectorAll(".nrc-dag-node")).toHaveLength(2);
    expect(focusMount.container.textContent).toContain("Checking");
    focusMount.unmount();
  });

  it("suppresses accidental TaskDrawer open when drag-panning exceeds drag threshold", () => {
    const qDebut = makeTask({
      taskId: "q-debut",
      title: "Debut",
      traderId: TEST_TRADER_IDS.PRAPOR,
    });
    const { built: taskIndex, meta } = makeTestIndex([qDebut]);
    const statusMaps = buildLiveStatusMaps([]);
    const openDrawerSpy = vi.spyOn(appStore, "openTaskDrawer");

    const { container } = renderWithStore(
      <TaskTreeView
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        selectedTraderId={TEST_TRADER_IDS.PRAPOR}
        focusTaskId={null}
        selectedDrawerTaskId={null}
        onOpenSearch={() => {}}
      />,
      { meta, taskIndex, statusMaps },
      { reset: true }
    );

    const viewport = mustQuery<HTMLDivElement>(container, ".nrc-tree-viewport");
    const node = mustQuery<HTMLDivElement>(container, ".nrc-dag-node");

    // Drag > 5px across the node -> activates panning and suppresses click opening drawer
    act(() => {
      node.dispatchEvent(
        new PointerEvent("pointerdown", {
          bubbles: true,
          pointerId: 7,
          pointerType: "mouse",
          button: 0,
          buttons: 1,
          clientX: 40,
          clientY: 40,
        })
      );
      viewport.dispatchEvent(
        new PointerEvent("pointermove", {
          bubbles: true,
          pointerId: 7,
          pointerType: "mouse",
          buttons: 1,
          clientX: 70,
          clientY: 65,
        })
      );
    });

    expect(viewport.classList.contains("is-panning")).toBe(true);

    act(() => {
      viewport.dispatchEvent(
        new PointerEvent("pointerup", {
          bubbles: true,
          pointerId: 7,
          pointerType: "mouse",
          clientX: 70,
          clientY: 65,
        })
      );
      node.dispatchEvent(new MouseEvent("click", { bubbles: true }));
    });

    expect(viewport.classList.contains("is-panning")).toBe(false);
    expect(openDrawerSpy).not.toHaveBeenCalled();

    // Subsequent clean short click (< 5px) opens the task drawer
    act(() => {
      node.dispatchEvent(
        new PointerEvent("pointerdown", {
          bubbles: true,
          pointerId: 8,
          pointerType: "mouse",
          button: 0,
          buttons: 1,
          clientX: 40,
          clientY: 40,
        })
      );
      viewport.dispatchEvent(
        new PointerEvent("pointermove", {
          bubbles: true,
          pointerId: 8,
          pointerType: "mouse",
          buttons: 1,
          clientX: 42,
          clientY: 42,
        })
      );
      viewport.dispatchEvent(
        new PointerEvent("pointerup", {
          bubbles: true,
          pointerId: 8,
          pointerType: "mouse",
          clientX: 42,
          clientY: 42,
        })
      );
      node.dispatchEvent(new MouseEvent("click", { bubbles: true }));
    });

    expect(openDrawerSpy).toHaveBeenCalledWith("q-debut");
  });

  it("supports milestone preset chips (Kappa, Lightkeeper, Gunsmith, BTR, Pinned), keyboard canvas controls, and focusScope/includeDownstream toggles", () => {
    const collectorId = "5c51aac186f77432ea65c552";
    const qRoot = makeTask({
      taskId: "q-root",
      title: "Debut",
      traderId: TEST_TRADER_IDS.PRAPOR,
    });
    const qMid = makeTask({
      taskId: "q-mid",
      title: "Checking",
      traderId: TEST_TRADER_IDS.PRAPOR,
      prerequisiteTaskIds: ["q-root"],
    });
    const qDownstream = makeTask({
      taskId: "q-downstream",
      title: "BP Depot",
      traderId: TEST_TRADER_IDS.PRAPOR,
      prerequisiteTaskIds: ["q-mid"],
    });
    const qGunsmith = makeTask({
      taskId: "q-gunsmith-1",
      title: "Gunsmith - Part 1",
      traderId: TEST_TRADER_IDS.MECHANIC,
      chainName: "Gunsmith",
    });
    const qBtr = makeTask({
      taskId: "q-btr-1",
      title: "Shipping Delay",
      traderId: TEST_TRADER_IDS.BTR_DRIVER,
      prerequisiteTaskIds: ["q-mid"],
    });
    const qLabyrinth = makeTask({
      taskId: "q-lab-1",
      title: "Labyrinth Investigation",
      traderId: TEST_TRADER_IDS.MECHANIC,
      prerequisiteTaskIds: ["q-mid"],
    });
    const qLkUnlock = makeTask({
      taskId: "q-lk-unlock",
      title: "Knock-Knock",
      traderId: TEST_TRADER_IDS.MECHANIC,
      rewards: [
        {
          type: "TraderUnlock",
          label: "Lightkeeper",
          amount: null,
          targetTraderId: TEST_TRADER_IDS.LIGHTKEEPER,
        },
      ],
    });
    const qCollector = makeTask({
      taskId: collectorId,
      title: "Collector",
      traderId: TEST_TRADER_IDS.FENCE,
      prerequisiteTaskIds: ["q-mid"],
    });

    const { built: taskIndex, meta } = makeTestIndex(
      [qRoot, qMid, qDownstream, qGunsmith, qBtr, qLabyrinth, qLkUnlock, qCollector],
      {
        meta: {
          collectorTaskId: collectorId,
          traders: [
            makeTrader({ traderId: TEST_TRADER_IDS.PRAPOR, name: "Prapor", order: 0 }),
            makeTrader({ traderId: TEST_TRADER_IDS.MECHANIC, name: "Mechanic", order: 1 }),
            makeTrader({ traderId: TEST_TRADER_IDS.FENCE, name: "Fence", order: 2 }),
            makeTrader({ traderId: TEST_TRADER_IDS.BTR_DRIVER, name: "BTR Driver", order: 3 }),
            makeTrader({ traderId: TEST_TRADER_IDS.LIGHTKEEPER, name: "Lightkeeper", order: 4 }),
          ],
        },
      }
    );

    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-root", status: TaskStatus.Success, completedConditionIds: [], objectives: [] },
      { taskId: "q-mid", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      {
        taskId: "q-downstream",
        status: TaskStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      },
      { taskId: collectorId, status: TaskStatus.Locked, completedConditionIds: [], objectives: [] },
    ]);

    function ReactiveTree() {
      const s = useAppStore();
      return (
        <TaskTreeView
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          selectedTraderId={s.route.trader ?? TEST_TRADER_IDS.PRAPOR}
          focusTaskId={s.route.focus}
          selectedDrawerTaskId={s.route.task}
          onOpenSearch={() => {}}
        />
      );
    }

    const { container } = renderWithStore(
      <ReactiveTree />,
      {
        meta,
        taskIndex,
        statusMaps,
        pinnedTaskIds: new Set(["q-mid"]),
      },
      { reset: true }
    );

    // Give viewport non-zero dimensions so Fit (F) and Center (C) compute transforms
    const viewport = mustQuery<HTMLDivElement>(container, ".nrc-tree-viewport");
    Object.defineProperty(viewport, "clientWidth", { configurable: true, value: 1000 });
    Object.defineProperty(viewport, "clientHeight", { configurable: true, value: 700 });

    const readZoom = () =>
      Number.parseInt(mustQuery(container, ".nrc-zoom-readout").textContent ?? "0", 10);

    // Keyboard controls: +, -, F, C
    const initialZoom = readZoom();
    act(() => {
      window.dispatchEvent(new KeyboardEvent("keydown", { key: "+", bubbles: true }));
    });
    const zoomedIn = readZoom();
    expect(zoomedIn).toBeGreaterThan(initialZoom);

    act(() => {
      window.dispatchEvent(new KeyboardEvent("keydown", { key: "-", bubbles: true }));
    });
    expect(readZoom()).toBeLessThan(zoomedIn);

    act(() => {
      window.dispatchEvent(new KeyboardEvent("keydown", { key: "f", bubbles: true }));
    });
    expect(readZoom()).toBeGreaterThan(0);

    act(() => {
      window.dispatchEvent(new KeyboardEvent("keydown", { key: "c", bubbles: true }));
    });
    expect(readZoom()).toBeGreaterThan(0);

    // Milestone presets: Gunsmith -> navigates to Mechanic
    const presetStrip = mustQuery(container, ".nrc-preset-strip");
    act(() => findButtonByText(presetStrip, /Gunsmith/i).click());
    expect(appStore.getState().route.trader).toBe(TEST_TRADER_IDS.MECHANIC);

    // Labyrinth preset opens cross-trader Focus DAG including Labyrinth task + incomplete prereq
    act(() => findButtonByText(presetStrip, /Labyrinth/i).click());
    expect(
      Array.from(container.querySelectorAll(".nrc-dag-node-title"), (el) => el.textContent)
    ).toEqual(expect.arrayContaining(["Labyrinth Investigation", "Checking"]));

    // Lightkeeper preset focuses lightkeeperUnlockTaskId
    act(() => findButtonByText(presetStrip, /Lightkeeper/i).click());
    expect(appStore.getState().route.focus).toBe("q-lk-unlock");

    // Kappa preset focuses Collector
    act(() => findButtonByText(presetStrip, /Kappa/i).click());
    expect(appStore.getState().route.focus).toBe(collectorId);

    // Pinned preset switches to multi-focus subgraph on pinned task(s)
    act(() => findButtonByText(presetStrip, /Pinned/i).click());
    expect(appStore.getState().route.focus).toBeNull();
    // In remaining scope, completed ancestor q-root is excluded (only q-mid shown)
    expect(
      Array.from(container.querySelectorAll(".nrc-dag-node-title"), (el) => el.textContent)
    ).toEqual(["Checking"]);

    // Toggle focusScope to "All" -> completed ancestor q-root appears
    const allBtn = findButtonByText(container, /^All\s*\(/i);
    act(() => allBtn.click());
    expect(
      Array.from(container.querySelectorAll(".nrc-dag-node-title"), (el) => el.textContent)
    ).toEqual(expect.arrayContaining(["Debut", "Checking"]));

    // Toggle includeDownstream -> downstream task BP Depot appears
    const downstreamChk = findCheckboxByLabel(container, "Downstream");
    act(() => downstreamChk.click());
    expect(
      Array.from(container.querySelectorAll(".nrc-dag-node-title"), (el) => el.textContent)
    ).toContain("BP Depot");

    // Escape exits focus mode
    act(() => {
      window.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
    });
    expect(appStore.getState().route.focus).toBeNull();
  });

  it("docks Task Detail inspector non-modally when dockedInspector is enabled and floats camera controls in HUD", () => {
    const qDebut = makeTask({
      taskId: "q-debut",
      title: "Debut",
      traderId: TEST_TRADER_IDS.PRAPOR,
    });
    const { built: taskIndex, meta } = makeTestIndex([qDebut]);
    const statusMaps = buildLiveStatusMaps([]);

    const { container } = renderWithStore(
      <TaskTreeView
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        selectedTraderId={TEST_TRADER_IDS.PRAPOR}
        focusTaskId={null}
        selectedDrawerTaskId="q-debut"
        dockedInspector
        onOpenSearch={() => {}}
      />,
      {
        meta,
        taskIndex,
        statusMaps,
        route: { ...appStore.getState().route, view: "tree", task: "q-debut" },
      },
      { reset: true }
    );

    const inspector = mustQuery(container, ".nrc-tree-inspector");
    expect(inspector.textContent).toContain("Debut");
    expect(container.querySelector(".nrc-drawer-backdrop")).toBeNull();
    expect(mustQuery(container, ".nrc-tree-camera-hud").textContent).toContain("100%");

    // Legend toggle collapses and re-expands edge legend items
    const legendToggle = mustQuery<HTMLButtonElement>(container, ".nrc-tree-legend-toggle");
    expect(container.querySelectorAll(".nrc-legend-item").length).toBeGreaterThan(0);
    act(() => legendToggle.click());
    expect(container.querySelectorAll(".nrc-legend-item")).toHaveLength(0);

    // Escape closes docked inspector cleanly
    act(() => {
      window.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
    });
    expect(appStore.getState().route.task).toBeNull();
  });

  it("closes Activity popover on first Escape and docked Task Tree inspector on second Escape without deadlocking", () => {
    const qDebut = makeTask({
      taskId: "q-debut",
      title: "Debut",
      traderId: TEST_TRADER_IDS.PRAPOR,
    });
    const { built: taskIndex, meta } = makeTestIndex([qDebut]);
    const statusMaps = buildLiveStatusMaps([]);

    vi.spyOn(appStore, "start").mockImplementation(() => {});
    const originalMatchMedia = window.matchMedia;
    vi.spyOn(window, "matchMedia").mockImplementation((query: string) => ({
      matches: query.includes("min-width"),
      media: query,
      onchange: null,
      addListener: () => {},
      removeListener: () => {},
      addEventListener: () => {},
      removeEventListener: () => {},
      dispatchEvent: () => false,
    }));

    try {
      const { container } = renderWithStore(
        <App />,
        {
          bootPhase: "ready",
          meta,
          taskIndex,
          statusMaps,
          route: {
            ...appStore.getState().route,
            view: "tree",
            trader: TEST_TRADER_IDS.PRAPOR,
            task: "q-debut",
          },
        },
        { reset: true }
      );

      // Docked inspector is open at desktop width (non-modal)
      expect(container.querySelector(".nrc-tree-inspector")).not.toBeNull();
      expect(container.querySelector(".nrc-drawer-backdrop")).toBeNull();

      // Open Activity / Recap popover from TopBar while docked inspector is open
      const activityBtn = mustQuery<HTMLButtonElement>(container, ".nrc-recap-trigger");
      act(() => activityBtn.click());
      expect(container.querySelector(".nrc-recap-popover")).not.toBeNull();

      // First Escape closes Activity popover and keeps docked inspector open
      act(() => {
        window.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
      });
      expect(container.querySelector(".nrc-recap-popover")).toBeNull();
      expect(appStore.getState().route.task).toBe("q-debut");

      // Second Escape closes the docked inspector
      act(() => {
        window.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
      });
      expect(appStore.getState().route.task).toBeNull();
    } finally {
      if (originalMatchMedia) {
        window.matchMedia = originalMatchMedia;
      }
      vi.restoreAllMocks();
    }
  });

  it("resets loyalty tier filter back to All when re-clicking the already active trader tab", () => {
    const qLl1 = makeTask({
      taskId: "q-ragman-ll1",
      title: "Make ULTRA Great Again",
      traderId: TEST_TRADER_IDS.RAGMAN,
      questPool: {
        poolId: "ragman-ll1",
        traderId: TEST_TRADER_IDS.RAGMAN,
        loyaltyLevel: 1,
        waveThreshold: 0,
        poolTaskCount: 1,
        isMember: true,
      },
    });
    const qLl2 = makeTask({
      taskId: "q-ragman-ll2",
      title: "Ballet Lover",
      traderId: TEST_TRADER_IDS.RAGMAN,
      questPool: {
        poolId: "ragman-ll2",
        traderId: TEST_TRADER_IDS.RAGMAN,
        loyaltyLevel: 2,
        waveThreshold: 0,
        poolTaskCount: 1,
        isMember: true,
      },
    });
    const { built: taskIndex, meta } = makeTestIndex([qLl1, qLl2], {
      meta: {
        traders: [makeTrader({ traderId: TEST_TRADER_IDS.RAGMAN, name: "Ragman", order: 0 })],
      },
    });
    const statusMaps = buildLiveStatusMaps([]);

    const { container } = renderWithStore(
      <TaskTreeView
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        selectedTraderId={TEST_TRADER_IDS.RAGMAN}
        focusTaskId={null}
        selectedDrawerTaskId={null}
        onOpenSearch={() => {}}
      />,
      { meta, taskIndex, statusMaps },
      { reset: true }
    );

    const ll1Btn = findButtonByText(container, /^LL1$/);
    act(() => ll1Btn.click());
    expect(ll1Btn.getAttribute("aria-pressed")).toBe("true");
    // Tier buttons center/focus the chosen tier band while keeping all tiers visible on canvas
    expect(container.textContent).toContain("Make ULTRA Great Again");
    expect(container.textContent).toContain("Ballet Lover");
    expect(
      container.querySelector('[data-section-id="tier-ll1"]')?.classList.contains("is-focused-band")
    ).toBe(true);

    // Clicking the already-active Ragman trader tab resets back to All tiers
    const ragmanTab = mustQuery<HTMLButtonElement>(container, '[role="tab"].nrc-trader-pill');
    act(() => ragmanTab.click());
    expect(findButtonByText(container, /^All$/).getAttribute("aria-pressed")).toBe("true");
    expect(
      container.querySelector('[data-section-id="tier-ll1"]')?.classList.contains("is-focused-band")
    ).toBe(false);
    expect(container.textContent).toContain("Ballet Lover");
  });

  it("clears stale treeHighlightedTaskId when switching from Lightkeeper Focus preset to Gunsmith Trader preset and on trader tab click", () => {
    const qToTheLight = makeTask({
      taskId: "q-ttl-ga",
      title: "To the Light - Getting Acquainted",
      traderId: TEST_TRADER_IDS.MECHANIC,
    });
    const qGunsmith = makeTask({
      taskId: "q-gs-mp133",
      title: "Gunsmith - MP-133",
      traderId: TEST_TRADER_IDS.MECHANIC,
      taskType: "WeaponAssembly",
    });
    const { built: taskIndex, meta } = makeTestIndex([qToTheLight, qGunsmith], {
      meta: {
        traders: [
          makeTrader({ traderId: TEST_TRADER_IDS.MECHANIC, name: "Mechanic", order: 0 }),
          makeTrader({ traderId: "638f541a29ffd1183d187f57", name: "Lightkeeper", order: 1 }),
        ],
      },
    });
    const statusMaps = buildLiveStatusMaps([]);

    function Harness() {
      const s = useAppStore();
      return (
        <TaskTreeView
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          selectedTraderId={s.route.trader ?? TEST_TRADER_IDS.MECHANIC}
          focusTaskId={s.route.focus}
          selectedDrawerTaskId={s.route.task}
          onOpenSearch={() => {}}
        />
      );
    }

    const { container } = renderWithStore(
      <Harness />,
      {
        meta,
        taskIndex,
        statusMaps,
        route: {
          ...appStore.getState().route,
          view: "tree",
          trader: TEST_TRADER_IDS.MECHANIC,
          task: "q-gs-mp133",
        },
      },
      { reset: true }
    );

    const presetStrip = mustQuery(container, ".nrc-preset-strip");
    act(() => findButtonByText(presetStrip, /Lightkeeper/i).click());
    expect(appStore.getState().route.focus).toBe("q-ttl-ga");
    expect(appStore.getState().treeHighlightedTaskId).toBe("q-ttl-ga");

    // Switching straight from Lightkeeper focus preset to Gunsmith clears stale highlight
    act(() => findButtonByText(presetStrip, /Gunsmith/i).click());
    expect(appStore.getState().route.focus).toBeNull();
    expect(appStore.getState().treeHighlightedTaskId).toBeNull();

    // Clicking a trader tab closes any open task drawer and clears highlight
    act(() => appStore.applyTestState({ treeHighlightedTaskId: "q-gs-mp133" }));
    act(() => appStore.openTaskDrawer("q-gs-mp133"));
    const mechTab = findButtonByText(container, /Mechanic/);
    act(() => mechTab.click());
    expect(appStore.getState().treeHighlightedTaskId).toBeNull();
    expect(appStore.getState().route.task).toBeNull();
  });
});
