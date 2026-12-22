// @vitest-environment happy-dom

import { afterEach, beforeEach, describe, expect, it } from "vitest";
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
import { cleanupMountedComponents, renderWithStore } from "./helpers/render";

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
});
