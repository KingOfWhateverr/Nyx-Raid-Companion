// @vitest-environment happy-dom

import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { buildLiveStatusMaps } from "../domain/taskIndex";
import { appStore } from "../state/store";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import { ByMapView } from "../views/ByMapView";
import {
  makeObjective,
  makeRepeatableTask,
  makeTask,
  makeTestIndex,
  TEST_TRADER_IDS,
} from "./helpers/fixtures";
import {
  cleanupMountedComponents,
  findButtonByText,
  findCheckboxByLabel,
  mustQuery,
  renderWithStore,
} from "./helpers/render";

describe("ByMapView", () => {
  beforeEach(() => {
    window.localStorage.clear();
    appStore.resetForTest();
  });

  afterEach(() => {
    cleanupMountedComponents();
    appStore.destroy();
  });

  it("renders map-scoped tasks and matching Operational Tasks for the selected map", () => {
    const customsTask = makeTask({
      taskId: "q-customs-1",
      title: "Warehouse Recon",
      objectives: [
        makeObjective({
          objectiveId: "o-1",
          conditionId: "c-1",
          taskId: "q-customs-1",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "VisitPlace",
          conditionText: "Inspect the warehouse booth on Customs",
        }),
      ],
    });
    const { built: taskIndex, meta } = makeTestIndex([customsTask]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-customs-1",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const repeatableTasks = [
      makeRepeatableTask({
        taskId: "rep-customs-patrol",
        title: "Customs Perimeter Sweep",
        traderId: TEST_TRADER_IDS.PRAPOR,
        endTimeUnix: 4_102_444_800,
        objectives: [
          {
            objectiveId: "rep-o-1",
            conditionId: "rep-c-1",
            conditionType: "Kills",
            text: "Eliminate 6 Scavs on Customs",
            map: { id: "bigmap", name: "Customs", source: "LocationId" },
            requiredCount: 6,
            currentCount: 2,
            state: ObjectiveProgressState.InProgress,
          },
        ],
      }),
    ];

    const { container } = renderWithStore(
      <ByMapView taskIndex={taskIndex} statusMaps={statusMaps} selectedMapId="bigmap" />,
      { meta, taskIndex, statusMaps, repeatableTasks },
      { reset: true }
    );

    expect(container.textContent).toContain("Warehouse Recon");
    const opsSection = container.querySelector(".nrc-map-ops-section");
    expect(opsSection).not.toBeNull();
    expect(opsSection?.textContent).toContain("Operational Tasks on Customs (1)");
    expect(opsSection?.textContent).toContain("Customs Perimeter Sweep");
  });

  it("toggles synthetic non-raid maps, renders map card badges, reveals hidden locked tasks, and combines map filters", () => {
    const collectorId = "5c51aac186f77432ea65c552";
    const qActive = makeTask({
      taskId: "q-active-kappa",
      title: "Customs Kappa Run",
      isModded: true,
      objectives: [
        makeObjective({
          objectiveId: "o-ak",
          conditionId: "c-ak",
          taskId: "q-active-kappa",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          conditionText: "Survive Customs",
        }),
      ],
    });
    const qLocked = makeTask({
      taskId: "q-locked-customs",
      title: "Locked Dorms Sweep",
      objectives: [
        makeObjective({
          objectiveId: "o-lc",
          conditionId: "c-lc",
          taskId: "q-locked-customs",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          conditionText: "Eliminate targets in Dorms",
        }),
      ],
    });
    const qCompleted = makeTask({
      taskId: "q-done-customs",
      title: "Completed Customs Job",
      objectives: [
        makeObjective({
          objectiveId: "o-dc",
          conditionId: "c-dc",
          taskId: "q-done-customs",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
        }),
      ],
    });
    const qAnyMap = makeTask({
      taskId: "q-any-synthetic",
      title: "Anywhere Turn-In",
      objectives: [
        makeObjective({
          objectiveId: "o-any",
          conditionId: "c-any",
          taskId: "q-any-synthetic",
          map: { id: "any", name: "Any Location", source: "LocationId" },
        }),
      ],
    });
    const qCollector = makeTask({
      taskId: collectorId,
      title: "Collector",
      traderId: TEST_TRADER_IDS.FENCE,
      prerequisiteTaskIds: ["q-active-kappa"],
    });

    const { built: taskIndex, meta } = makeTestIndex(
      [qActive, qLocked, qCompleted, qAnyMap, qCollector],
      {
        meta: {
          collectorTaskId: collectorId,
          maps: [
            { mapId: "bigmap", name: "Customs", order: 101, bannerUrl: null, isSynthetic: false },
            { mapId: "woods", name: "Woods", order: 102, bannerUrl: null, isSynthetic: false },
            { mapId: "any", name: "Any Location", order: 901, bannerUrl: null, isSynthetic: true },
          ],
        },
      }
    );

    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-active-kappa",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-locked-customs",
        status: TaskStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-done-customs",
        status: TaskStatus.Success,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-any-synthetic",
        status: TaskStatus.AvailableForStart,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const openRaidPrepSpy = vi.spyOn(appStore, "openRaidPrepForMap");
    const openDrawerSpy = vi.spyOn(appStore, "openTaskDrawer");

    const { container } = renderWithStore(
      <ByMapView taskIndex={taskIndex} statusMaps={statusMaps} selectedMapId="bigmap" />,
      {
        meta,
        taskIndex,
        statusMaps,
        pinnedTaskIds: new Set(["q-active-kappa"]),
        taskNotes: { "q-active-kappa": "Take Dorms keys" },
      },
      { reset: true }
    );

    // 1. Synthetic maps are hidden by default; toggling Show Non-Raid reveals them
    expect(container.querySelectorAll(".nrc-map-card.is-synthetic")).toHaveLength(0);
    const showSyntheticChk = findCheckboxByLabel(container, "Non-Raid");
    act(() => showSyntheticChk.click());
    expect(container.querySelectorAll(".nrc-map-card.is-synthetic")).toHaveLength(1);
    expect(container.textContent).toContain("Any Location");

    // 2. Customs map card displays active + pinned badges
    const customsCard = Array.from(container.querySelectorAll(".nrc-map-card")).find((c) =>
      c.textContent?.includes("Customs")
    )!;
    expect(customsCard.querySelector(".nrc-badge-active")?.textContent).toContain("1");
    expect(customsCard.querySelector(".nrc-map-pin-pill")?.textContent).toContain("1");

    // 3. Locked task is hidden by default with hiddenLockedCount pill; unchecking Hide Locked reveals it
    expect(mustQuery(container, ".nrc-count-pill").textContent).toContain("1");
    expect(container.textContent).not.toContain("Locked Dorms Sweep");

    const hideLockedChk = findCheckboxByLabel(container, "Hide Locked");
    act(() => hideLockedChk.click());
    expect(container.textContent).toContain("Locked Dorms Sweep");

    // Unchecking Hide Completed reveals completed task
    const hideCompletedChk = findCheckboxByLabel(container, "Hide Completed");
    act(() => hideCompletedChk.click());
    expect(container.textContent).toContain("Completed Customs Job");

    // 4. Combining Kappa + Modded + Has Note + Pinned narrows strictly to Customs Kappa Run
    act(() => findCheckboxByLabel(container, "Kappa").click());
    act(() => findCheckboxByLabel(container, "Modded").click());
    act(() => findCheckboxByLabel(container, "Has Note").click());
    act(() => findCheckboxByLabel(container, "Pinned").click());
    expect(container.querySelectorAll(".nrc-map-task-card")).toHaveLength(1);
    expect(container.querySelector(".nrc-map-task-card")?.textContent).toContain(
      "Customs Kappa Run"
    );

    // Clicking card opens TaskDrawer, clicking Prep Raid opens Raid Prep for bigmap
    act(() => mustQuery<HTMLElement>(container, ".nrc-map-task-card").click());
    expect(openDrawerSpy).toHaveBeenCalledWith("q-active-kappa");

    act(() => findButtonByText(container, /Prep Raid/i).click());
    expect(openRaidPrepSpy).toHaveBeenCalledWith("bigmap");

    // Search returning zero tasks renders empty state with Reset Filters button
    const searchInput = mustQuery<HTMLInputElement>(container, 'input[type="search"]');
    act(() => {
      searchInput.value = "does-not-exist-xyz";
      searchInput.dispatchEvent(new Event("input", { bubbles: true }));
    });
    expect(container.querySelector(".nrc-empty-state")).not.toBeNull();
    act(() => findButtonByText(container, /Reset/i).click());
    expect(container.querySelectorAll(".nrc-map-task-card")).toHaveLength(3);
  });
});
