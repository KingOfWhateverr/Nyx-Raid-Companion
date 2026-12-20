// @vitest-environment happy-dom

import { render } from "preact";
import { act } from "preact/test-utils";
import { afterEach, describe, expect, it } from "vitest";
import { TaskDetailContent } from "../components/TaskDetailContent";
import { isHideoutNextStageAvailable } from "../domain/hideoutIntel";
import { evaluateRaidLoadout } from "../domain/liveLoadout";
import {
  BACKUP_SCHEMA,
  buildSettingsBackupPayload,
  parseSettingsBackupJson,
} from "../domain/settingsBackup";
import { buildLiveStatusMaps, buildTaskIndex } from "../domain/taskIndex";
import { appStore } from "../state/store";
import type {
  HideoutAreaProgressDto,
  HideoutRequirementDto,
  TaskBranchDto,
  TaskConditionNodeDto,
  TaskLinkDtoV2,
} from "../types/api";
import { TaskStatus } from "../types/api";

const GENERATED_AT = "2026-12-20T00:00:00Z";
const TRADER_ID = "skier";
const CUSTOMS = { id: "bigmap", name: "Customs", source: "LocationId" } as const;

function makeArea(
  type: number,
  name: string,
  currentLevel: number,
  requirements: HideoutRequirementDto[] = []
): HideoutAreaProgressDto {
  return {
    type,
    name,
    currentLevel,
    maxLevel: 3,
    progress01: 0,
    isConstructing: false,
    currentStageDescription: "",
    canUpgradeNow: false,
    nextStage: { level: currentLevel + 1, description: "", requirements },
    upcomingStages: [],
  };
}

function unmetRequirement(
  kind: string,
  display: string,
  required: number,
  current: number
): HideoutRequirementDto {
  return { kind, display, required, current, isMet: false, requiresFoundInRaid: false };
}

function makeTask(taskId: string, overrides: Partial<TaskBranchDto> = {}): TaskBranchDto {
  return {
    taskId,
    taskName: taskId,
    title: taskId,
    traderId: TRADER_ID,
    minLevel: 1,
    requiredSide: "Pmc",
    prerequisiteTaskIds: [],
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
    ...overrides,
  };
}

function makeObjective(
  taskId: string,
  conditionIndex: number,
  requiredItems: NonNullable<TaskConditionNodeDto["requiredItems"]>
): TaskConditionNodeDto {
  const id = `${taskId}-objective-${conditionIndex}`;
  return {
    objectiveId: id,
    conditionId: id,
    rootConditionId: id,
    taskId,
    map: CUSTOMS,
    taskType: "Plant",
    targetTaskId: null,
    conditionText: `Plant an item at spot ${conditionIndex + 1}`,
    requiredCount: 1,
    requiredItems,
    completionState: "Unknown",
    conditionIndex,
    parentId: null,
    visibilityConditionTargets: [],
    children: [],
  };
}

function makeIndex(tasks: TaskBranchDto[]) {
  return buildTaskIndex(
    {
      apiVersion: "1.0.0",
      indexVersion: "bc4",
      generatedAtUtc: GENERATED_AT,
      buildDurationMs: 1,
      stats: {
        traderCount: 1,
        taskCount: tasks.length,
        leafCount: tasks.reduce((count, task) => count + task.objectives.length, 0),
        unresolvedLeafCount: 0,
      },
      traders: [{ traderId: TRADER_ID, name: "Skier", tasks }],
    },
    {
      modVersion: "1.0.0-bc.4",
      indexVersion: "bc4",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorTaskId: "collector",
      traders: [{ traderId: TRADER_ID, name: "Skier", slug: "skier", order: 0, avatarUrl: null }],
      maps: [
        { mapId: CUSTOMS.id, name: CUSTOMS.name, order: 0, bannerUrl: null, isSynthetic: false },
      ],
      specialItemTpls: [],
    }
  );
}

function taskStatus(taskId: string, status: TaskStatus) {
  return { taskId, status, completedConditionIds: [], objectives: [] };
}

describe("isHideoutNextStageAvailable", () => {
  it("offers Vents Lv.2 after Lv.1 even with unmet Strength and trader loyalty requirements", () => {
    const vents = makeArea(0, "Vents", 1, [
      unmetRequirement("skill", "Strength", 2, 0),
      unmetRequirement("trader", "Mechanic loyalty", 2, 1),
    ]);

    expect(isHideoutNextStageAvailable(vents, [vents])).toBe(true);
  });

  it("keeps Solar Power unavailable until both prerequisite stations meet their levels", () => {
    const generator = makeArea(4, "Generator", 2);
    const workbench = makeArea(10, "Workbench", 2);
    const solar = makeArea(18, "Solar Power", 0, [
      { ...unmetRequirement("area", "Generator", 3, 2), areaType: generator.type },
      { ...unmetRequirement("area", "Workbench", 3, 2), areaType: workbench.type },
    ]);
    const upgradedGenerator = { ...generator, currentLevel: 3 };
    const upgradedWorkbench = { ...workbench, currentLevel: 3 };

    expect(isHideoutNextStageAvailable(solar, [solar, generator, workbench])).toBe(false);
    expect(isHideoutNextStageAvailable(solar, [solar, upgradedGenerator, workbench])).toBe(false);
    expect(isHideoutNextStageAvailable(solar, [solar, generator, upgradedWorkbench])).toBe(false);
    expect(isHideoutNextStageAvailable(solar, [solar, upgradedGenerator, upgradedWorkbench])).toBe(
      true
    );
  });
});

it("evaluateRaidLoadout combines three Cultist knife plants on one task into a 0/3 check", () => {
  const taskId = "cultist-knife-plants";
  const knife = {
    targetItemTpls: ["cultist-knife"],
    targetItemLabels: ["Cultist knife"],
    quantity: 1,
    foundInRaid: false,
    targetMatch: "AnyOf" as const,
  };
  const task = makeTask(taskId, {
    objectives: [0, 1, 2].map((index) => makeObjective(taskId, index, [knife])),
  });
  const evaluation = evaluateRaidLoadout(
    CUSTOMS.id,
    makeIndex([task]),
    buildLiveStatusMaps([taskStatus(taskId, TaskStatus.Started)]),
    [],
    {
      equippedWeapons: [],
      equippedGear: [],
      carriedItems: [],
      taskRaidItems: [],
      taskStashItems: [],
    }
  );

  expect(evaluation.checks).toMatchObject([
    {
      taskId,
      kind: "bring_item",
      label: "Cultist knife",
      status: "missing",
      neededCount: 3,
      detail: "0/3 owned",
    },
  ]);
});

describe("TaskDetailContent", () => {
  const root = document.createElement("div");

  afterEach(() => {
    act(() => render(null, root));
    root.remove();
  });

  function renderDetail(task: TaskBranchDto, followUps: TaskBranchDto[] = []) {
    document.body.append(root);
    act(() => {
      render(
        <TaskDetailContent
          task={task}
          taskIndex={makeIndex([task, ...followUps])}
          statusMaps={buildLiveStatusMaps([
            taskStatus(task.taskId, TaskStatus.Started),
            ...followUps.map((followUp) => taskStatus(followUp.taskId, TaskStatus.Locked)),
          ])}
          onSelectTask={() => {}}
        />,
        root
      );
    });
  }

  it("keeps three accepted items inline and collapses a longer list behind a toggle", () => {
    const taskId = "accepted-items";
    const itemLabels = ["A-2607", "ER Bayonet", "SP-8", "Cultist knife"];
    const objectives = [itemLabels.slice(0, 3), itemLabels].map((labels, index) =>
      makeObjective(taskId, index, [
        {
          targetItemTpls: labels.map((label) => label.toLowerCase()),
          targetItemLabels: labels,
          quantity: 1,
          foundInRaid: false,
          targetMatch: "AnyOf",
        },
      ])
    );
    renderDetail(makeTask(taskId, { objectives }));

    const [shortList, longList] = root.querySelectorAll(".nrc-obj-items");
    expect(shortList?.querySelector("details")).toBeNull();
    expect(shortList?.textContent).toContain("SP-8");
    const details = longList?.querySelector("details");
    const toggle = details?.querySelector("summary");
    expect(toggle?.textContent).toBe("Show accepted items (4)");
    expect(details?.open).toBe(false);

    toggle?.click();
    expect(details?.open).toBe(true);
    expect(Array.from(details?.querySelectorAll("li") ?? [], (item) => item.textContent)).toEqual(
      itemLabels
    );
  });

  it("places the Briefing and Note controls side by side in the same row", () => {
    const description = "Check the marked locations.";
    renderDetail(makeTask("briefing-and-note", { description }));

    const buttons = root.querySelectorAll<HTMLButtonElement>(".nrc-detail-toggle-row > button");
    expect(Array.from(buttons, (button) => button.textContent)).toEqual([
      "Show Trader Briefing",
      "Add Personal Note",
    ]);
    act(() => {
      buttons[0]?.click();
      buttons[1]?.click();
    });
    expect(root.querySelector(".nrc-task-briefing-section")?.textContent).toBe(description);
    expect(root.querySelector(".nrc-note-panel textarea")).not.toBeNull();
  });

  it("simplifies Unlocks triggers and places each status at the end of its row", () => {
    const taskId = "unlocks";
    const links: TaskLinkDtoV2[] = ["OnComplete", "OnAcceptCompleteOrFail", "OnCompleteOrFail"].map(
      (trigger) => ({
        trigger,
        sourceTaskId: taskId,
        targetTaskId: trigger,
        targetTraderId: TRADER_ID,
        targetStatuses: null,
      })
    );
    renderDetail(
      makeTask(taskId, { leadsTo: links }),
      links.map((link) => makeTask(link.targetTaskId))
    );

    const rows = Array.from(root.querySelectorAll(".nrc-unlock-row"));
    expect(rows[0]?.closest("section")?.querySelector("h3")?.textContent).toBe("Unlocks (3)");
    expect(rows.map((row) => row.querySelector(".nrc-trigger-pill")?.textContent ?? null)).toEqual([
      null,
      "On Accept",
      "On Finish",
    ]);
    for (const row of rows) {
      const trailing = row.querySelector<HTMLElement>(":scope > .nrc-tag-row:last-child");
      expect(trailing?.lastElementChild?.textContent?.trim()).toContain("Locked");
      expect(trailing?.style.marginInlineStart).toBe("auto");
      expect(trailing?.style.justifyContent).toBe("flex-end");
    }
  });
});

describe("active raid navigation", () => {
  it("round-trips the auto-switch preference", () => {
    const backup = buildSettingsBackupPayload({ ...appStore.getState(), autoFocusRaidMap: true });
    expect(parseSettingsBackupJson(JSON.stringify(backup))).toMatchObject({
      ok: true,
      data: { preferences: { autoFocusRaidMap: true } },
    });
  });

  it("opens Scav Raid Prep on the normalized active map", () => {
    const initial = appStore.getState();
    const store = appStore as unknown as { setState(patch: Partial<typeof initial>): void };
    const url = window.location.href;
    try {
      store.setState({
        inRaid: true,
        inRaidLocation: "sandbox_high",
        inRaidCharacter: "scav",
        autoFocusRaidMap: false,
      });
      expect(appStore.getState().route).toEqual(initial.route);
      appStore.jumpToActiveRaid();
      expect(appStore.getState()).toMatchObject({
        route: { view: "raid-prep", map: "sandbox" },
        raidPrepMode: "scav",
      });
      store.setState({
        inRaid: false,
        autoFocusRaidMap: true,
        raidPrepMode: "pmc",
        route: initial.route,
      });
      store.setState({ inRaid: true });
      expect(appStore.getState().raidPrepMode).toBe("scav");
      appStore.setRaidPrepMode("pmc");
      store.setState({ inRaid: true });
      expect(appStore.getState().raidPrepMode).toBe("pmc");
    } finally {
      store.setState(initial);
      window.history.replaceState(null, "", url);
    }
  });
});

describe("settingsBackup item pins", () => {
  it("round-trips item pins together with the other pin lists and preferences", () => {
    const backup = buildSettingsBackupPayload({
      selectedProfileId: "pmc-bc4",
      pinnedTaskIds: ["task-a"],
      pinnedHideoutTargets: ["0:2"],
      pinnedCraftIds: ["craft-a"],
      pinnedItemTpls: new Set([" knife-tpl ", "KNIFE-TPL", "", "marker-tpl"]),
      allocationPriority: "hideout_first",
      includeRepeatablesInItems: true,
      exportedAtUtc: GENERATED_AT,
    });

    expect(backup.pins.pinnedItemTpls).toEqual(["knife-tpl", "marker-tpl"]);
    expect(parseSettingsBackupJson(JSON.stringify(backup))).toEqual({ ok: true, data: backup });
  });

  it("accepts legacy version 1 backups with no item pin list", () => {
    const legacyBackup = {
      schema: BACKUP_SCHEMA,
      version: 1,
      exportedAtUtc: GENERATED_AT,
      profileId: "pmc-bc3",
      pins: {
        pinnedTaskIds: ["task-a"],
        pinnedHideoutTargets: ["0:2"],
        pinnedCraftIds: ["craft-a"],
      },
      preferences: { allocationPriority: "tasks_first", includeRepeatablesInItems: false },
    };

    expect(parseSettingsBackupJson(JSON.stringify(legacyBackup))).toStrictEqual({
      ok: true,
      data: legacyBackup,
    });
  });
});
