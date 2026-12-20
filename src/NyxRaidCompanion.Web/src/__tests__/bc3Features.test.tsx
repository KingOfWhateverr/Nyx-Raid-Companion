// @vitest-environment happy-dom

import { render } from "preact";
import { act } from "preact/test-utils";
import { afterEach, expect, it, vi } from "vitest";
import { computeTarkovTimes, isHourInWindow } from "../components/TarkovClockPill";
import { TaskDetailDrawer } from "../components/TaskDetailDrawer";
import { TraderOffersBadge } from "../components/TraderOffersBadge";
import { layoutMultiFocusSubgraph } from "../domain/dagLayout";
import { buildItemAllocations } from "../domain/itemAllocation";
import { buildLiveStatusMaps, buildTaskIndex } from "../domain/taskIndex";
import { appStore, useAppStore } from "../state/store";
import type { HideoutProgressResponseDto, TaskBranchDto } from "../types/api";
import { TaskTreeView } from "../views/TaskTreeView";

const ROUBLES_TPL = "5449016a4bdc2d6f028b456f";
const GENERATED_AT = "2026-01-01T00:00:00Z";

function task(taskId: string, traderId: string, prerequisiteTaskIds: string[] = []): TaskBranchDto {
  return {
    taskId,
    traderId,
    taskName: taskId,
    title: taskId,
    minLevel: 1,
    requiredSide: "Pmc",
    prerequisiteTaskIds,
    startRequirements: [],
    rewards: [],
    startingItems: [],
    failRewards: [],
    completionState: "Unknown",
    acceptDelaySecondsMin: null,
    acceptDelaySecondsMax: null,
    leadsTo: [],
    unlockedBy: [],
    linkedOtherTraderTasks: [],
    objectives: [],
    failConditions: [],
    failRules: [],
  };
}

function makeIndex(...tasks: TaskBranchDto[]) {
  const traders = ["Prapor", "Therapist"].map((name) => ({
    traderId: name,
    name,
    tasks: tasks.filter((entry) => entry.traderId === name),
  }));
  return buildTaskIndex(
    {
      apiVersion: "1.0.0",
      indexVersion: "bc3",
      generatedAtUtc: GENERATED_AT,
      buildDurationMs: 1,
      stats: {
        traderCount: traders.length,
        taskCount: tasks.length,
        leafCount: 0,
        unresolvedLeafCount: 0,
      },
      traders,
    },
    null
  );
}

let root: HTMLDivElement | undefined;

function mountRoot() {
  root = document.createElement("div");
  document.body.append(root);
  return root;
}

afterEach(() => {
  if (root) {
    const mounted = root;
    act(() => render(null, mounted));
    mounted.remove();
    root = undefined;
  }
  vi.restoreAllMocks();
});

it("includes cross-trader prerequisites for both pinned tasks in the focus graph", () => {
  const index = makeIndex(
    task("Prapor prerequisite", "Prapor"),
    task("Therapist prerequisite", "Therapist"),
    task("Prapor pin", "Prapor", ["Therapist prerequisite"]),
    task("Therapist pin", "Therapist", ["Prapor prerequisite"]),
    task("Unrelated", "Prapor")
  );
  const pins = ["Prapor pin", "Therapist pin"];
  const layout = layoutMultiFocusSubgraph(index, pins, buildLiveStatusMaps([]));

  expect(layout.nodes.map((node) => node.taskId).sort()).toEqual([
    "Prapor pin",
    "Prapor prerequisite",
    "Therapist pin",
    "Therapist prerequisite",
  ]);
  expect(
    layout.nodes
      .filter((node) => node.isFocusTarget)
      .map((node) => node.taskId)
      .sort()
  ).toEqual(pins);
  expect(layout.edges.map((edge) => [edge.sourceTaskId, edge.targetTaskId]).sort()).toEqual([
    ["Prapor prerequisite", "Therapist pin"],
    ["Therapist prerequisite", "Prapor pin"],
  ]);
});

it("allocates all 147,000 roubles needed across Hideout upgrades from a 1,000,000 rouble stash", () => {
  const hideout: HideoutProgressResponseDto = {
    apiVersion: "1.0.0",
    hideoutVersion: "bc3",
    generatedAtUtc: GENERATED_AT,
    profile: { profileId: "pmc", nickname: "Nyx", side: "Usec", level: 10 },
    areas: [
      { type: 1, name: "Ventilation", cost: 100_000 },
      { type: 2, name: "Security", cost: 47_000 },
    ].map(({ type, name, cost }) => ({
      type,
      name,
      currentLevel: 0,
      maxLevel: 1,
      progress01: 0,
      isConstructing: false,
      currentStageDescription: "",
      nextStage: null,
      upcomingStages: [
        {
          level: 1,
          description: "Level 1",
          requirements: [
            {
              kind: "Item",
              display: "Roubles",
              required: cost,
              current: 1_000_000,
              isMet: true,
              requiresFoundInRaid: false,
              templateId: ROUBLES_TPL,
            },
          ],
        },
      ],
    })),
  };
  const { currencyGroups } = buildItemAllocations(
    makeIndex(),
    null,
    [{ templateId: ROUBLES_TPL, count: 1_000_000, foundInRaid: false }],
    hideout
  );

  expect(currencyGroups).toHaveLength(1);
  expect(currencyGroups[0]).toMatchObject({
    isCurrency: true,
    inStashTotal: 1_000_000,
    hideoutNeeded: 147_000,
    totalNeeded: 147_000,
    allocatedTotal: 147_000,
    shortageTotal: 0,
  });
});

it("advances Tarkov time at 7× speed and wraps both clocks across midnight", () => {
  expect(computeTarkovTimes(Date.parse("2026-01-01T03:00:00Z"))).toEqual({
    left: { hours: 0, minutes: 0 },
    right: { hours: 12, minutes: 0 },
  });
  expect(computeTarkovTimes(Date.parse("2026-01-01T05:01:00Z"))).toEqual({
    left: { hours: 14, minutes: 7 },
    right: { hours: 2, minutes: 7 },
  });
});

it("includes late evening and early morning in a 22:00–05:00 window", () => {
  expect([21.99, 22, 23.5, 0, 4.99, 5, 12].map((hour) => isHourInWindow(hour, 22, 5))).toEqual([
    false,
    true,
    true,
    true,
    true,
    false,
    false,
  ]);
  expect(isHourInWindow(13, 12, 16)).toBe(true);
  expect(isHourInWindow(16, 12, 16)).toBe(false);
});

it.each([false, true])(
  "renders passive Can Buy and Live Stock with traderPurchasesAreFir=%s",
  (traderPurchasesAreFir) => {
    const container = mountRoot();
    vi.spyOn(appStore, "getState").mockReturnValue({
      ...appStore.getState(),
      meta: {
        modVersion: "bc3",
        indexVersion: "bc3",
        indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
        collectorTaskId: "collector",
        traders: [],
        maps: [],
        specialItemTpls: [],
        traderPurchasesAreFir,
      },
    });

    act(() =>
      render(
        <TraderOffersBadge
          tpls={["marker"]}
          requiresFir
          evaluateOptions={{
            taskIndex: makeIndex(),
            cashBalances: { rub: 20_000, usd: 0, eur: 0 },
            traderOffers: {
              marker: [
                {
                  assortId: "marker-offer",
                  itemTpl: "marker",
                  traderId: "Prapor",
                  traderName: "Prapor",
                  loyaltyLevel: 1,
                  isBarter: false,
                  isRotatingStock: true,
                  costs: [
                    { templateId: ROUBLES_TPL, label: "Roubles", count: 17_000, isCurrency: true },
                  ],
                },
              ],
            },
          }}
        />,
        container
      )
    );

    const readiness = container.querySelector(".nrc-offer-status-pill");
    expect(readiness?.textContent).toBe("Can Buy");
    expect(readiness?.tagName).toBe("SPAN");
    expect(container.querySelector("button, a, [role='button']")).toBeNull();
    expect(container.querySelector(".nrc-trader-offer-trader .nrc-tag")?.textContent).toBe(
      "Live Stock"
    );
    expect(Boolean(container.querySelector(".nrc-trader-offers-fir-note"))).toBe(
      !traderPurchasesAreFir
    );
  }
);

it("opens Task Details when a task tree node is clicked without dragging", () => {
  const container = mountRoot();
  const taskIndex = makeIndex(task("Debut", "Prapor"));
  const statusMaps = buildLiveStatusMaps([]);
  const previousRoute = appStore.getState().route;

  function TreeWithDrawer() {
    const taskId = useAppStore().route.task;
    return (
      <>
        <TaskTreeView
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          selectedTraderId="Prapor"
          focusTaskId={null}
          selectedDrawerTaskId={taskId}
          onOpenSearch={() => {}}
        />
        <TaskDetailDrawer taskId={taskId} taskIndex={taskIndex} statusMaps={statusMaps} />
      </>
    );
  }

  try {
    act(() => render(<TreeWithDrawer />, container));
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
  } finally {
    act(() => appStore.navigate(previousRoute, { replace: true }));
  }
});
