// @vitest-environment happy-dom

import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { TaskDetailDrawer } from "../components/TaskDetailDrawer";
import { buildLiveStatusMaps } from "../domain/taskIndex";
import { appStore, useAppStore } from "../state/store";
import { TaskTreeView } from "../views/TaskTreeView";
import { makeTask, makeTestIndex, TEST_TRADER_IDS } from "./helpers/fixtures";
import { cleanupMountedComponents, renderWithStore } from "./helpers/render";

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
});
