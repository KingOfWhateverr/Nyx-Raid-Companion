// @vitest-environment happy-dom

import { render } from "preact";
import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { App } from "../App";
import { CommandSearchModal, resolveSearchItemKeepVerdict } from "../components/CommandSearchModal";
import { CraftSuggestionsBadge } from "../components/CraftSuggestionsBadge";
import { RaidPrepPanel } from "../components/RaidPrepPanel";
import { TaskDetailContent } from "../components/TaskDetailContent";
import { TraderOffersBadge } from "../components/TraderOffersBadge";
import {
  computeHideoutUpgradeChain,
  evaluateCraftReadiness,
  evaluateItemKeepVerdict,
  findCraftSuggestionsForTpls,
  getAvailableCraftIngredientCount,
} from "../domain/hideoutIntel";
import {
  buildItemAllocations,
  computeGunsmithReadiness,
  evaluateGunsmithSpecPartRows,
} from "../domain/itemAllocation";
import { evaluateRaidLoadout } from "../domain/liveLoadout";
import {
  buildChoiceForkMap,
  buildXpMilestoneForecast,
  collectTaskDerankRisks,
  computeKappaRemainingTaskIds,
} from "../domain/progressionIntel";
import {
  buildRaidPrepSummary,
  inferEliminationTargets,
  isBringIntoRaidObjectiveType,
} from "../domain/raidPrep";
import { BTR_DRIVER_TRADER_ID, buildLiveStatusMaps, buildTaskIndex } from "../domain/taskIndex";
import { evaluateTraderOffersForTpls } from "../domain/traderOffers";
import { createTranslator, getBcp47LocaleTag } from "../i18n";
import { appStore } from "../state/store";
import type {
  HideoutAreaProgressDto,
  HideoutCraftRecipeDto,
  HideoutProgressResponseDto,
  MapExfilDto,
  OwnedKeyStatusDto,
  PmcLoadoutSnapshotDto,
  RaidBoardMetaDto,
  RaidBoardMetaTraderDto,
  RepeatableTaskDto,
  RequiredItemInventoryStackDto,
  TaskBranchDto,
  TaskConditionNodeDto,
  TaskStatusTraderInfoDto,
  TaskTreeIndexResponseDto,
  TraderItemOfferDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import { ByMapView } from "../views/ByMapView";
import { DashboardOverviewTab } from "../views/dashboard/DashboardOverviewTab";
import { GunsmithTab } from "../views/dashboard/GunsmithTab";
import { HideoutTab } from "../views/dashboard/HideoutTab";
import { RequiredItemsTab } from "../views/dashboard/RequiredItemsTab";

const PRAPOR_ID = "54cb50c76803fa8b248b4571";
const THERAPIST_ID = "54cb57776803fa99248b456e";
const SKIER_ID = "58330581ace78e27b8b10cee";
const PEACEKEEPER_ID = "5935c25fb3acc3127c3d8cd9";
const MECHANIC_ID = "5a7c2eca46aef81a7ca2145d";

const ROUBLES_TPL = "5449016a4bdc2d6f028b456f";
const DOLLARS_TPL = "5696686a4bdc2da3298b456a";

function jsonResponse(payload: unknown, status = 200): Response {
  return new Response(JSON.stringify(payload), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

function makeObjective(
  partial: Partial<TaskConditionNodeDto> & Pick<TaskConditionNodeDto, "objectiveId" | "taskId">
): TaskConditionNodeDto {
  return {
    conditionId: partial.conditionId ?? `cond-${partial.objectiveId}`,
    rootConditionId:
      partial.rootConditionId ?? partial.conditionId ?? `cond-${partial.objectiveId}`,
    map: null,
    taskType: "HandoverItem",
    targetTaskId: null,
    conditionText: "",
    requiredCount: 1,
    requiredItems: null,
    completionState: "Unknown",
    conditionIndex: 0,
    parentId: null,
    visibilityConditionTargets: [],
    children: [],
    ...partial,
  };
}

function makeTask(
  partial: Partial<TaskBranchDto> & Pick<TaskBranchDto, "taskId" | "traderId">
): TaskBranchDto {
  return {
    taskName: partial.taskName ?? partial.title ?? partial.taskId,
    title: partial.title ?? partial.taskId,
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
    ...partial,
  };
}

function makeMetaAndTree(
  tasks: TaskBranchDto[],
  overrides?: {
    collectorTaskId?: string;
    traderOffers?: Record<string, TraderItemOfferDto[]>;
    itemHandbook?: RaidBoardMetaDto["itemHandbook"];
    traders?: RaidBoardMetaTraderDto[];
    customsExfils?: MapExfilDto[];
    fleaMarketMinLevel?: number;
    traderPurchasesAreFoundInRaid?: boolean;
  }
): {
  meta: RaidBoardMetaDto;
  tree: TaskTreeIndexResponseDto;
} {
  const defaultTraders: RaidBoardMetaTraderDto[] = [
    {
      traderId: PRAPOR_ID,
      name: "Prapor",
      slug: "prapor",
      order: 1,
      loyaltyThresholds: [
        { loyaltyLevel: 1, minLevel: 1, minStanding: 0, minSalesSum: 0 },
        { loyaltyLevel: 2, minLevel: 15, minStanding: 0.2, minSalesSum: 1_000_000 },
      ],
    },
    {
      traderId: THERAPIST_ID,
      name: "Therapist",
      slug: "therapist",
      order: 2,
      loyaltyThresholds: [
        { loyaltyLevel: 1, minLevel: 1, minStanding: 0, minSalesSum: 0 },
        { loyaltyLevel: 2, minLevel: 13, minStanding: 0.15, minSalesSum: 400_000 },
      ],
    },
    { traderId: SKIER_ID, name: "Skier", slug: "skier", order: 3 },
    { traderId: PEACEKEEPER_ID, name: "Peacekeeper", slug: "peacekeeper", order: 4 },
    { traderId: MECHANIC_ID, name: "Mechanic", slug: "mechanic", order: 5 },
    { traderId: BTR_DRIVER_TRADER_ID, name: "BTR Driver", slug: "btr-driver", order: 6 },
  ];
  const traders = overrides?.traders ?? defaultTraders;

  const meta: RaidBoardMetaDto = {
    modVersion: "1.0.0-bc.1",
    indexVersion: "idx-pre-tester",
    indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
    collectorTaskId: overrides?.collectorTaskId ?? "collector-none",
    localeCode: "en",
    traders,
    maps: [
      {
        mapId: "bigmap",
        name: "Customs",
        order: 1,
        isSynthetic: false,
        exfils: overrides?.customsExfils,
      },
      { mapId: "woods", name: "Woods", order: 2, isSynthetic: false },
    ],
    specialItemTpls: ["5991b51486f77447b112d44f"],
    fleaMarketMinLevel: overrides?.fleaMarketMinLevel,
    traderPurchasesAreFoundInRaid: overrides?.traderPurchasesAreFoundInRaid,
    traderOffers: overrides?.traderOffers,
    itemHandbook: overrides?.itemHandbook,
  };

  const tree: TaskTreeIndexResponseDto = {
    apiVersion: "1.0.0",
    indexVersion: "idx-pre-tester",
    generatedAtUtc: "2026-12-19T00:00:00Z",
    buildDurationMs: 2,
    stats: {
      traderCount: traders.length,
      taskCount: tasks.length,
      leafCount: 0,
      unresolvedLeafCount: 0,
    },
    traders: traders.map((tr) => ({
      traderId: tr.traderId,
      name: tr.name,
      tasks: tasks.filter((t) => t.traderId === tr.traderId),
    })),
  };

  return { meta, tree };
}

function makeEmptyLoadout(partial?: Partial<PmcLoadoutSnapshotDto>): PmcLoadoutSnapshotDto {
  return {
    equippedWeapons: [],
    equippedGear: [],
    carriedItems: [],
    taskRaidItems: [],
    taskStashItems: [],
    ...partial,
  };
}

describe("Pre-Tester Remediation Regressions (Waves 1–4)", () => {
  let mountContainer: HTMLDivElement | null = null;
  const t = createTranslator("en");

  beforeEach(() => {
    window.localStorage.clear();
    window.sessionStorage.clear();
    appStore.destroy();
    mountContainer = document.createElement("div");
    document.body.appendChild(mountContainer);
  });

  afterEach(() => {
    if (mountContainer) {
      render(null, mountContainer);
      mountContainer.remove();
      mountContainer = null;
    }
    appStore.destroy();
    vi.restoreAllMocks();
    vi.useRealTimers();
  });

  it("F-09, F-10 & F-11: positive raidConstraints reserve 1x quest gear (while negated gear does not), AnyOf {A, B} reserves 1 sibling, and hideoutLoaded=false clamps to hideoutPending keep", () => {
    const mp153Tpl = "tpl-mp153";
    const ushankaTpl = "tpl-ushanka";
    const scavVestTpl = "tpl-scav-vest";
    const forbiddenNvgTpl = "tpl-gpnvg18";
    const forbiddenThermalTpl = "tpl-flir";
    const medATpl = "tpl-salewa";
    const medBTpl = "tpl-ifak";
    const looseLootTpl = "tpl-bolts";

    const qSetup = makeTask({
      taskId: "q-setup",
      title: "Setup",
      traderId: SKIER_ID,
      objectives: [
        makeObjective({
          objectiveId: "obj-setup-kills",
          taskId: "q-setup",
          taskType: "Kills",
          conditionText: "Eliminate 15 PMCs on Customs wearing specific gear",
          requiredCount: 15,
          raidConstraints: {
            weaponTpls: [mp153Tpl],
            weaponLabels: ["MP-153 12ga semi-automatic shotgun"],
            equipmentGroups: [[ushankaTpl, scavVestTpl]],
            equipmentGroupLabels: [["Ushanka ear flap hat", "Scav Vest"]],
            equipmentExclusiveGroups: [[forbiddenNvgTpl]],
            equipmentExclusiveGroupLabels: [["GPNVG-18 Night Vision"]],
            weaponModExclusiveGroups: [[forbiddenThermalTpl]],
            weaponModExclusiveGroupLabels: [["FLIR RS-32 2.25-9x 35mm 60Hz thermal riflescope"]],
          },
        }),
      ],
    });

    const qAnyOfMeds = makeTask({
      taskId: "q-anyof-meds",
      title: "Field Triage",
      traderId: THERAPIST_ID,
      objectives: [
        makeObjective({
          objectiveId: "obj-anyof-meds",
          taskId: "q-anyof-meds",
          taskType: "HandoverItem",
          conditionText: "Hand over 1 medical kit",
          requiredCount: 1,
          requiredItems: [
            {
              targetItemTpls: [medATpl, medBTpl],
              targetItemLabels: ["Salewa", "IFAK"],
              quantity: 1,
              foundInRaid: false,
              targetMatch: "AnyOf",
            },
          ],
        }),
      ],
    });

    const { meta, tree } = makeMetaAndTree([qSetup, qAnyOfMeds]);
    const index = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-setup",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-anyof-meds",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: mp153Tpl, count: 1, foundInRaid: false },
      { templateId: ushankaTpl, count: 1, foundInRaid: false },
      { templateId: scavVestTpl, count: 2, foundInRaid: false },
      { templateId: forbiddenNvgTpl, count: 1, foundInRaid: false },
      { templateId: forbiddenThermalTpl, count: 1, foundInRaid: false },
      { templateId: medATpl, count: 1, foundInRaid: false },
      { templateId: medBTpl, count: 1, foundInRaid: false },
      { templateId: looseLootTpl, count: 3, foundInRaid: true },
    ];

    const alloc = buildItemAllocations(index, statusMaps, stash, null);

    // F-09: Positive quest gear/weapons reserve 1 copy and never receive safe_to_sell
    const mp153Verdict = evaluateItemKeepVerdict(mp153Tpl, alloc, stash);
    expect(mp153Verdict.verdict).toBe("keep");
    expect(mp153Verdict.totalNeeded).toBe(1);
    expect(mp153Verdict.surplusTotal).toBe(0);
    expect(mp153Verdict.linkedNames).toContain("Setup");

    const ushankaVerdict = evaluateItemKeepVerdict(ushankaTpl, alloc, stash);
    expect(ushankaVerdict.verdict).toBe("keep");
    expect(ushankaVerdict.totalNeeded).toBe(1);
    expect(ushankaVerdict.surplusTotal).toBe(0);

    const vestVerdict = evaluateItemKeepVerdict(scavVestTpl, alloc, stash);
    expect(vestVerdict.verdict).toBe("surplus");
    expect(vestVerdict.totalNeeded).toBe(1);
    expect(vestVerdict.surplusTotal).toBe(1);

    // F-09: Negated forbidden gear/mods do NOT reserve copies
    const nvgVerdict = evaluateItemKeepVerdict(forbiddenNvgTpl, alloc, stash);
    expect(nvgVerdict.verdict).toBe("safe_to_sell");
    expect(nvgVerdict.totalNeeded).toBe(0);
    expect(nvgVerdict.surplusTotal).toBe(1);

    const thermalVerdict = evaluateItemKeepVerdict(forbiddenThermalTpl, alloc, stash);
    expect(thermalVerdict.verdict).toBe("safe_to_sell");
    expect(thermalVerdict.totalNeeded).toBe(0);
    expect(thermalVerdict.surplusTotal).toBe(1);

    // F-10: Per-TPL evaluateItemKeepVerdict on AnyOf {A, B} (1 needed, 1 A + 1 B owned)
    // reserves 1 canonical sibling ("keep") and marks at most 1 sibling sellable ("surplus")
    const verdictA = evaluateItemKeepVerdict(medATpl, alloc, stash);
    const verdictB = evaluateItemKeepVerdict(medBTpl, alloc, stash);
    expect(verdictA.verdict).toBe("keep");
    expect(verdictA.surplusTotal).toBe(0);
    expect(verdictB.verdict).toBe("surplus");
    expect(verdictB.surplusTotal).toBe(1);
    expect(verdictA.surplusTotal + verdictB.surplusTotal).toBe(1);

    // F-11: hideoutLoaded: false sets hideoutPending: true, clamps verdict to "keep", and zeroes surplusTotal
    const loadedLooseVerdict = evaluateItemKeepVerdict(looseLootTpl, alloc, stash, {
      hideoutLoaded: true,
    });
    expect(loadedLooseVerdict.verdict).toBe("safe_to_sell");
    expect(loadedLooseVerdict.surplusTotal).toBe(3);

    const pendingVerdict = evaluateItemKeepVerdict(looseLootTpl, alloc, stash, {
      hideoutLoaded: false,
    });
    expect(pendingVerdict.hideoutPending).toBe(true);
    expect(pendingVerdict.verdict).toBe("keep");
    expect(pendingVerdict.surplusTotal).toBe(0);
    expect(pendingVerdict.surplusFir).toBe(0);
    expect(pendingVerdict.surplusNonFir).toBe(0);

    const searchPendingVerdict = resolveSearchItemKeepVerdict(looseLootTpl, "Bolts", alloc, stash, {
      hideoutProgress: null,
    });
    expect(searchPendingVerdict.hideoutPending).toBe(true);
    expect(searchPendingVerdict.verdict).toBe("keep");
    expect(searchPendingVerdict.surplusTotal).toBe(0);
  });

  it("F-12 & F-41: CommandSearchModal and RequiredItemsTab honor includeRepeatablesInItems and pinnedTaskIds across BTR variant families", async () => {
    const repOnlyTpl = "tpl-helix";
    const btrVar1Tpl = "tpl-btr-v1";
    const btrVar2Tpl = "tpl-btr-v2";

    const qBtr1 = makeTask({
      taskId: "q-btr-hw-1",
      taskName: "Hot Wheels",
      title: "Hot Wheels",
      traderId: BTR_DRIVER_TRADER_ID,
      minLevel: 20,
      objectives: [
        makeObjective({
          objectiveId: "o-btr-1",
          taskId: "q-btr-hw-1",
          taskType: "HandoverItem",
          conditionText: "Hand over Variant 1 Module",
          requiredItems: [
            {
              targetItemTpls: [btrVar1Tpl],
              targetItemLabels: ["BTR Alpha Module"],
              quantity: 1,
              foundInRaid: true,
              targetMatch: "Single",
            },
          ],
        }),
      ],
    });
    const qBtr2 = makeTask({
      taskId: "q-btr-hw-2",
      taskName: "Hot Wheels",
      title: "Hot Wheels",
      traderId: BTR_DRIVER_TRADER_ID,
      minLevel: 20,
      objectives: [
        makeObjective({
          objectiveId: "o-btr-2",
          taskId: "q-btr-hw-2",
          taskType: "HandoverItem",
          conditionText: "Hand over Variant 2 Module",
          requiredItems: [
            {
              targetItemTpls: [btrVar2Tpl],
              targetItemLabels: ["BTR Bravo Module"],
              quantity: 1,
              foundInRaid: true,
              targetMatch: "Single",
            },
          ],
        }),
      ],
    });

    const { meta, tree } = makeMetaAndTree([qBtr1, qBtr2]);
    const index = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([]);

    const hideout: HideoutProgressResponseDto = {
      apiVersion: "1.0.0",
      hideoutVersion: "ho-ready",
      generatedAtUtc: "2026-12-19T00:00:00Z",
      profile: { profileId: "p1", nickname: "Nyx", side: "Usec", level: 15 },
      areas: [],
    };

    const repeatableTasks: RepeatableTaskDto[] = [
      {
        taskId: "rep-helix-daily",
        category: "Daily",
        traderId: MECHANIC_ID,
        traderName: "Mechanic",
        title: "Radiator Exchange",
        status: TaskStatus.Started,
        endTimeUnix: 4_102_444_800,
        xpReward: 5000,
        rewards: [],
        objectives: [
          {
            objectiveId: "rep-o-helix",
            conditionId: "rep-c-helix",
            conditionType: "HandoverItem",
            text: "Hand over 2 Radiator Helix",
            map: null,
            requiredCount: 2,
            currentCount: 0,
            state: ObjectiveProgressState.InProgress,
            requiredItems: [
              {
                targetItemTpls: [repOnlyTpl],
                targetItemLabels: ["Radiator Helix"],
                quantity: 2,
                foundInRaid: true,
                targetMatch: "Single",
              },
            ],
          },
        ],
      },
    ];

    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: repOnlyTpl, count: 1, foundInRaid: true },
      { templateId: btrVar1Tpl, count: 1, foundInRaid: true },
      { templateId: btrVar2Tpl, count: 1, foundInRaid: true },
    ];

    (appStore as unknown as { setState: (p: unknown) => void }).setState({
      meta,
      tree,
      taskIndex: index,
      statusMaps,
      hideoutProgress: hideout,
      inventoryStacks: stash,
      repeatableTasks,
      includeRepeatablesInItems: true,
      pinnedTaskIds: new Set(["q-btr-hw-2"]),
    });

    await act(async () => {
      render(
        <div>
          <CommandSearchModal
            open={true}
            taskIndex={index}
            statusMaps={statusMaps}
            onClose={() => {}}
          />
          <RequiredItemsTab
            taskIndex={index}
            statusMaps={statusMaps}
            inventoryStacks={stash}
            hideoutProgress={hideout}
            locale="en"
            t={t}
          />
        </div>,
        mountContainer!
      );
    });

    const input = mountContainer!.querySelector<HTMLInputElement>(".nrc-command-input")!;
    expect(input).not.toBeNull();

    // 1. With includeRepeatablesInItems=true, Radiator Helix shows Keep in CommandSearchModal and appears in RequiredItemsTab
    await act(async () => {
      input.value = "Radiator Helix";
      input.dispatchEvent(new Event("input", { bubbles: true }));
    });
    expect(
      mountContainer!.querySelector(".nrc-command-results .nrc-verdict-pill.is-keep")
    ).not.toBeNull();
    expect(mountContainer!.querySelector(".nrc-items-list-pane")?.textContent).toContain(
      "Radiator Helix"
    );
    // Pinned locked BTR variant 2 ("BTR Bravo Module") is also included in "now" scope via pinnedTaskIds
    expect(mountContainer!.querySelector(".nrc-items-list-pane")?.textContent).toContain(
      "BTR Bravo Module"
    );
    expect(mountContainer!.querySelector(".nrc-items-list-pane")?.textContent).not.toContain(
      "BTR Alpha Module"
    );

    // 2. When includeRepeatablesInItems=false, CommandSearchModal drops repeatable demand (-> Sell) and RequiredItemsTab omits Radiator Helix
    await act(async () => {
      appStore.setIncludeRepeatablesInItems(false);
    });
    expect(
      mountContainer!.querySelector(".nrc-command-results .nrc-verdict-pill.is-sell")
    ).not.toBeNull();
    expect(mountContainer!.querySelector(".nrc-items-list-pane")?.textContent).not.toContain(
      "Radiator Helix"
    );

    // 3. Pinned BTR variant 2 ("BTR Bravo Module") evaluates as Keep while unpinned sibling ("BTR Alpha Module") is Sell
    await act(async () => {
      input.value = "BTR Bravo Module";
      input.dispatchEvent(new Event("input", { bubbles: true }));
    });
    expect(
      mountContainer!.querySelector(".nrc-command-results .nrc-verdict-pill.is-keep")
    ).not.toBeNull();

    await act(async () => {
      input.value = "BTR Alpha Module";
      input.dispatchEvent(new Event("input", { bubbles: true }));
    });
    expect(
      mountContainer!.querySelector(".nrc-command-results .nrc-verdict-pill.is-sell")
    ).not.toBeNull();
  });

  it("F-04 & F-26: busy tools subtract inActiveCraftCount across evaluateCraftReadiness, HideoutTab, and CraftSuggestionsBadge, while quest-start unlocked recipes (isLocked && isUnlocked) evaluate canCraftNow=true", async () => {
    const toolTpl = "tpl-leatherman";
    const flashDriveTpl = "tpl-v3-flash";
    const wireTpl = "tpl-wires";

    const qGettingAcquainted = makeTask({
      taskId: "q-getting-acquainted",
      title: "Getting Acquainted",
      traderId: MECHANIC_ID,
    });
    const { meta, tree } = makeMetaAndTree([qGettingAcquainted]);
    const index = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-getting-acquainted",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const busyToolRecipe: HideoutCraftRecipeDto = {
      recipeId: "craft-busy-wires",
      areaType: 10,
      areaName: "Workbench",
      requiredAreaLevel: 1,
      endProductTpl: wireTpl,
      endProductLabel: "Bundle of wires",
      count: 2,
      productionTimeSeconds: 1800,
      requiredTaskIds: [],
      isLocked: false,
      isUnlocked: true,
      ingredients: [
        {
          templateId: toolTpl,
          label: "Leatherman Multitool",
          count: 1,
          requiresFoundInRaid: false,
          inStashCount: 1,
          inActiveCraftCount: 1,
          isTool: true,
        },
      ],
    };

    const questStartSchemeRecipe: HideoutCraftRecipeDto = {
      recipeId: "craft-v3-flash",
      areaType: 11,
      areaName: "Intelligence Center",
      requiredAreaLevel: 2,
      endProductTpl: flashDriveTpl,
      endProductLabel: "V3 Flash Drive",
      count: 1,
      productionTimeSeconds: 3600,
      requiredTaskIds: ["q-getting-acquainted"],
      isLocked: true,
      isUnlocked: true,
      ingredients: [
        {
          templateId: "tpl-regular-flash",
          label: "Secure Flash drive",
          count: 1,
          requiresFoundInRaid: false,
          inStashCount: 1,
          isTool: false,
        },
      ],
    };

    const lockedSchemeRecipe: HideoutCraftRecipeDto = {
      ...questStartSchemeRecipe,
      recipeId: "craft-v3-locked",
      isUnlocked: false,
    };

    // F-04 domain checks
    expect(getAvailableCraftIngredientCount(busyToolRecipe.ingredients[0])).toBe(0);
    const areaLevels = new Map<number, number>([
      [10, 1],
      [11, 2],
    ]);
    const evalBusy = evaluateCraftReadiness(busyToolRecipe, areaLevels, index, statusMaps);
    expect(evalBusy.canCraftNow).toBe(false);
    expect(evalBusy.hasBusyToolBlock).toBe(true);
    expect(evalBusy.ingredientsReadyCount).toBe(0);

    // F-26 domain checks: Started originating task + (isLocked: true, isUnlocked: true) -> canCraftNow: true
    const evalQuestStart = evaluateCraftReadiness(
      questStartSchemeRecipe,
      areaLevels,
      index,
      statusMaps
    );
    expect(evalQuestStart.taskUnlocked).toBe(true);
    expect(evalQuestStart.isLocked).toBe(false);
    expect(evalQuestStart.missingTaskIds).toEqual([]);
    expect(evalQuestStart.canCraftNow).toBe(true);

    const evalStillLocked = evaluateCraftReadiness(
      lockedSchemeRecipe,
      areaLevels,
      index,
      statusMaps
    );
    expect(evalStillLocked.taskUnlocked).toBe(false);
    expect(evalStillLocked.canCraftNow).toBe(false);

    // F-04 DOM checks across HideoutTab & CraftSuggestionsBadge
    const workbenchArea: HideoutAreaProgressDto = {
      type: 10,
      name: "Workbench",
      currentLevel: 1,
      maxLevel: 3,
      progress01: 0.33,
      isConstructing: false,
      currentStageDescription: "Workbench Lv.1",
      nextStage: null,
      upcomingStages: [],
    };
    const hideout: HideoutProgressResponseDto = {
      apiVersion: "1.0.0",
      hideoutVersion: "ho-f04",
      generatedAtUtc: "2026-12-19T00:00:00Z",
      profile: { profileId: "p1", nickname: "Nyx", side: "Usec", level: 20 },
      areas: [workbenchArea],
      craftRecipes: [busyToolRecipe],
    };

    (appStore as unknown as { setState: (p: unknown) => void }).setState({
      taskIndex: index,
      statusMaps,
      hideoutProgress: hideout,
    });

    const wireSuggestions = findCraftSuggestionsForTpls([wireTpl], hideout, index, statusMaps);
    expect(wireSuggestions).toHaveLength(1);
    expect(wireSuggestions[0].canCraftNow).toBe(false);
    expect(wireSuggestions[0].hasBusyToolBlock).toBe(true);

    await act(async () => {
      render(
        <div>
          <HideoutTab
            hideoutProgress={hideout}
            taskIndex={index}
            statusMaps={statusMaps}
            locale="en"
            t={t}
          />
          <CraftSuggestionsBadge suggestions={wireSuggestions} />
        </div>,
        mountContainer!
      );
    });

    const craftCard = mountContainer!.querySelector(".nrc-station-craft-card");
    expect(craftCard).not.toBeNull();
    expect(craftCard!.classList.contains("is-ready")).toBe(false);
    expect(craftCard!.textContent).not.toContain("Craftable Now");
    expect(craftCard!.textContent).toContain("Tool in Active Craft");
    expect(craftCard!.textContent).toContain("0/1");

    const badgeBtn = mountContainer!.querySelector<HTMLButtonElement>(".nrc-craft-pill")!;
    expect(badgeBtn.classList.contains("is-locked")).toBe(true);
    expect(badgeBtn.textContent).not.toContain("Craft Now");

    await act(async () => {
      badgeBtn.click();
    });
    const popover = document.querySelector(".nrc-craft-popover");
    expect(popover).not.toBeNull();
    expect(popover!.textContent).toContain("Tool in Active Craft");
    expect(popover!.textContent).toContain("0 / 1");
  });

  it("F-07, F-17, F-18, F-44 & U-04: Plant/LeaveItemAtLocationCondition/non-FIR UseItem pack into raid, stack-qualified carriedCount blocks low-durability borrowing, 0/40 keys & blocked exfils block ready, and inferEliminationTargets maps tokens safely", async () => {
    // F-17: Objective type predicate
    expect(isBringIntoRaidObjectiveType("Plant")).toBe(true);
    expect(isBringIntoRaidObjectiveType("LeaveItemAtLocationCondition")).toBe(true);
    expect(isBringIntoRaidObjectiveType("UseItem", false)).toBe(true);
    expect(isBringIntoRaidObjectiveType("UseItem")).toBe(true);
    expect(isBringIntoRaidObjectiveType("UseItem", true)).toBe(false);

    // F-44: Structured killTargets tokens and unmatched non-English text
    expect(inferEliminationTargets(["Savage"])).toEqual([
      { key: "scav", label: "Scav eliminations" },
    ]);
    expect(inferEliminationTargets(["bossBully", "followerBully"])).toEqual([
      { key: "boss:reshala", label: "Reshala / Guard eliminations" },
    ]);
    expect(inferEliminationTargets(null, "Убейте 5 диких на Таможне")).toEqual([]);
    expect(inferEliminationTargets([], "タモジュニャでスカブを5人倒す")).toEqual([]);

    const markerTpl = "5991b51486f77447b112d44f";
    const sv98Tpl = "tpl-sv98";
    const surv12Tpl = "tpl-surv12";
    const firInjectorTpl = "tpl-fir-stim";
    const dorm206KeyTpl = "tpl-dorm-206-key";
    const backpackTpl = "tpl-raid-backpack";

    const customsExfils: MapExfilDto[] = [
      {
        exitName: "Sewer Manhole",
        displayName: "Sewer Manhole",
        requirements: [
          {
            passageRequirement: "Empty",
            requiredItemTpl: null,
            requiredItemLabel: null,
            requiredItemCount: 0,
            requiredSlot: "Backpack",
            requirementTip: "No backpack allowed",
          },
        ],
      },
    ];

    const qRaidWork = makeTask({
      taskId: "q-raid-work",
      title: "Customs Deployment",
      traderId: PRAPOR_ID,
      requiredKeys: [
        {
          templateId: dorm206KeyTpl,
          label: "Dorm room 206 key",
          mapId: "bigmap",
          room: "2-story Dorms 206",
          optional: false,
        },
      ],
      objectives: [
        makeObjective({
          objectiveId: "o-plant",
          taskId: "q-raid-work",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "Plant",
          conditionText: "Plant MS2000 Marker",
          requiredItems: [
            {
              targetItemTpls: [markerTpl],
              targetItemLabels: ["MS2000 Marker"],
              quantity: 1,
              foundInRaid: false,
              targetMatch: "Single",
            },
          ],
        }),
        makeObjective({
          objectiveId: "o-leave-cond",
          taskId: "q-raid-work",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "LeaveItemAtLocationCondition",
          conditionText: "Stash SV-98 (>= 80% durability)",
          requiredItems: [
            {
              targetItemTpls: [sv98Tpl],
              targetItemLabels: ["SV-98"],
              quantity: 1,
              foundInRaid: false,
              minDurability: 80,
              targetMatch: "Single",
            },
          ],
        }),
        makeObjective({
          objectiveId: "o-use-nonfir",
          taskId: "q-raid-work",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "UseItem",
          conditionText: "Use Surv12 field surgical kit",
          requiredItems: [
            {
              targetItemTpls: [surv12Tpl],
              targetItemLabels: ["Surv12 kit"],
              quantity: 1,
              foundInRaid: false,
              targetMatch: "Single",
            },
          ],
        }),
        makeObjective({
          objectiveId: "o-use-fir",
          taskId: "q-raid-work",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "UseItem",
          conditionText: "Find and use FIR injector in raid",
          requiredItems: [
            {
              targetItemTpls: [firInjectorTpl],
              targetItemLabels: ["FIR Stim"],
              quantity: 1,
              foundInRaid: true,
              targetMatch: "Single",
            },
          ],
        }),
        makeObjective({
          objectiveId: "o-exfil-manhole",
          taskId: "q-raid-work",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "ExitName",
          exitName: "Sewer Manhole",
          conditionText: "Extract via Sewer Manhole",
        }),
      ],
    });

    const { meta, tree } = makeMetaAndTree([qRaidWork], { customsExfils });
    const index = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-raid-work",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    // F-18: Player carries a 20% durability SV-98 on PMC while a 95% durability SV-98 sits in stash (carriedCount: 0)
    const stacks: RequiredItemInventoryStackDto[] = [
      { templateId: markerTpl, count: 1, carriedCount: 1, foundInRaid: false },
      { templateId: surv12Tpl, count: 1, carriedCount: 1, foundInRaid: false },
      {
        templateId: sv98Tpl,
        count: 1,
        carriedCount: 1,
        foundInRaid: false,
        durabilityPercent: 20,
      },
      {
        templateId: sv98Tpl,
        count: 1,
        carriedCount: 0,
        foundInRaid: false,
        durabilityPercent: 95,
      },
    ];

    const loadoutWithLowDurabilityGun = makeEmptyLoadout({
      carriedItems: [
        {
          templateId: markerTpl,
          label: "MS2000 Marker",
          count: 1,
          firCount: 0,
          inSecuredContainerCount: 1,
        },
        {
          templateId: surv12Tpl,
          label: "Surv12 kit",
          count: 1,
          firCount: 0,
          inSecuredContainerCount: 1,
        },
        {
          templateId: sv98Tpl,
          label: "SV-98",
          count: 1,
          firCount: 0,
          inSecuredContainerCount: 0,
        },
      ],
    });

    // F-07: Exhausted 0/40 key (inPouchCount: 0, exhaustedCount: 1)
    const exhaustedKeys: OwnedKeyStatusDto[] = [
      {
        templateId: dorm206KeyTpl,
        inPouchCount: 0,
        inStashCount: 0,
        carriedCount: 0,
        exhaustedCount: 1,
        remainingUses: 0,
        maxUses: 40,
      },
    ];

    const prep = buildRaidPrepSummary("bigmap", index, statusMaps, stacks, {
      ownedKeys: exhaustedKeys,
      loadout: loadoutWithLowDurabilityGun,
    })!;
    expect(prep).not.toBeNull();

    // F-17: Plant, LeaveItemAtLocationCondition, and non-FIR UseItem are packed; FIR UseItem is excluded
    expect(prep.bringIntoRaid.map((b) => b.tpl).sort()).toEqual(
      [markerTpl, surv12Tpl, sv98Tpl].sort()
    );

    // F-07: Exhausted 0/40 key is reported missing + isExhaustedOnly: true (never ready_in_pouch)
    expect(prep.requiredKeys).toHaveLength(1);
    expect(prep.requiredKeys[0].status).toBe("missing");
    expect(prep.requiredKeys[0].isExhaustedOnly).toBe(true);
    expect(prep.requiredKeys[0].statusKind).toBe("exhausted");
    expect(prep.requiredKeys[0].remainingUses).toBe(0);

    // Render RaidPrepPanel to verify DOM displays Exhausted and never green "In Pouch"
    (appStore as unknown as { setState: (p: unknown) => void }).setState({
      meta,
      taskIndex: index,
      statusMaps,
      inventoryStacks: stacks,
      ownedKeys: exhaustedKeys,
      loadout: loadoutWithLowDurabilityGun,
    });
    await act(async () => {
      render(
        <RaidPrepPanel
          taskIndex={index}
          statusMaps={statusMaps}
          inventoryStacks={stacks}
          selectedMapId="bigmap"
          includeAvailable={false}
          onIncludeAvailableChange={() => {}}
          pinnedOnly={false}
          onPinnedOnlyChange={() => {}}
        />,
        mountContainer!
      );
    });
    expect(mountContainer!.textContent).toContain("Exhausted");
    expect(mountContainer!.textContent).not.toContain("In Pouch");

    // F-18: SV-98 check is pack_from_stash (packedCount: 0, inStashCount: 1), NOT ready
    const evalLowDur = evaluateRaidLoadout(
      "bigmap",
      index,
      statusMaps,
      stacks,
      loadoutWithLowDurabilityGun
    );
    const sv98Check = evalLowDur.checks.find((c) => c.objectiveId === "o-leave-cond")!;
    expect(sv98Check).toBeDefined();
    expect(sv98Check.status).toBe("pack_from_stash");
    expect(sv98Check.packedCount).toBe(0);
    expect(sv98Check.inStashCount).toBe(1);

    // U-04: Even when all carried items are 100% ready, missing mandatory key prevents overallStatus === "ready"
    const allItemsCarriedStacks: RequiredItemInventoryStackDto[] = [
      { templateId: markerTpl, count: 1, carriedCount: 1, foundInRaid: false },
      { templateId: surv12Tpl, count: 1, carriedCount: 1, foundInRaid: false },
      {
        templateId: sv98Tpl,
        count: 1,
        carriedCount: 1,
        foundInRaid: false,
        durabilityPercent: 95,
      },
    ];
    const evalMissingKey = evaluateRaidLoadout(
      "bigmap",
      index,
      statusMaps,
      allItemsCarriedStacks,
      loadoutWithLowDurabilityGun,
      { plan: prep }
    );
    expect(evalMissingKey.checks.every((c) => c.status === "ready")).toBe(true);
    expect(evalMissingKey.missingMandatoryKeyCount).toBe(1);
    expect(evalMissingKey.overallStatus).toBe("missing");

    // U-04: When mandatory key IS ready in pouch, but required Sewer Manhole exfil is blocked by an equipped backpack,
    // evaluateRaidLoadout reports blockedRequiredExfilCount: 1 and overallStatus: "missing" (never "ready")
    const loadoutBlockingManhole = makeEmptyLoadout({
      ...loadoutWithLowDurabilityGun,
      equippedGear: [
        { templateId: backpackTpl, label: "6Sh118 raid backpack", slotId: "Backpack" },
      ],
    });
    const readyKeys: OwnedKeyStatusDto[] = [
      {
        templateId: dorm206KeyTpl,
        inPouchCount: 1,
        inStashCount: 0,
        carriedCount: 0,
        exhaustedCount: 0,
        remainingUses: 40,
        pouchRemainingUses: 40,
        maxUses: 40,
      },
    ];
    const prepBlockedExfil = buildRaidPrepSummary(
      "bigmap",
      index,
      statusMaps,
      allItemsCarriedStacks,
      {
        ownedKeys: readyKeys,
        loadout: loadoutBlockingManhole,
      }
    )!;
    const evalBlockedExfil = evaluateRaidLoadout(
      "bigmap",
      index,
      statusMaps,
      allItemsCarriedStacks,
      loadoutBlockingManhole,
      { plan: prepBlockedExfil }
    );
    expect(evalBlockedExfil.missingMandatoryKeyCount).toBe(0);
    expect(evalBlockedExfil.blockedRequiredExfilCount).toBe(1);
    expect(evalBlockedExfil.overallStatus).toBe("missing");
  });

  it("F-20, F-34, F-35, F-16/F-36, F-37, F-43 & F-52: insufficient_cash offers, sequential duplicate Gunsmith rows & bundle labels, choice-fork rival derank guards, OnFail/OnAccept Kappa exclusions, Trader LL forecast gates, and pt-BR locale tag", async () => {
    // F-52: Portuguese SPT locale ("po") maps to BCP-47 "pt-BR"
    expect(getBcp47LocaleTag("po")).toBe("pt-BR");

    const partRailTpl = "tpl-25-inch-rail";
    const baseM4Tpl = "tpl-m4a1";
    const tacCatId = "cat-tactical-device";
    const barterItemTpl = "tpl-barter-cordura";

    // Build tasks covering Gunsmith (F-34/F-35), Choice Fork (F-16/F-36), Kappa OnFail/OnAccept (F-37), and XP Forecast (F-43)
    const qGunsmith = makeTask({
      taskId: "q-gs-dup",
      taskName: "Gunsmith - Part 4",
      title: "Gunsmith - Part 4",
      traderId: MECHANIC_ID,
      objectives: [
        makeObjective({
          objectiveId: "o-gs-dup",
          taskId: "q-gs-dup",
          taskType: "WeaponAssembly",
          conditionText: "Modify M4A1 with 2x rails and 2x tactical devices",
          weaponAssembly: {
            targetItemTpls: [baseM4Tpl],
            targetItemLabels: ["ADAR / M4A1"],
            containsItemTpls: [partRailTpl, partRailTpl],
            containsItemLabels: ["M-LOK 2.5 inch rail", "M-LOK 2.5 inch rail"],
            requiredCategoryIds: [tacCatId, tacCatId],
            requiredCategoryLabels: ["Tactical device", "Tactical device"],
            durability: null,
            ergonomics: null,
            recoil: null,
            muzzleVelocity: null,
            weight: null,
            magazineCapacity: null,
            width: null,
            height: null,
            effectiveDistance: null,
            emptyTacticalSlot: null,
            baseAccuracy: null,
          },
        }),
      ],
    });

    const qChoicePrapor = makeTask({
      taskId: "q-fork-prapor",
      title: "Chemical - Part 4",
      traderId: PRAPOR_ID,
      rewards: [{ type: "Experience", label: "XP", amount: 20_000 }],
      failRules: [
        {
          rootConditionId: "fr-p",
          rootConditionType: "Quest",
          category: "TaskConsequence",
          triggerKind: "Complete",
          effectKind: "Fail",
          effectScope: "Task",
          targetTaskId: "q-fork-therapist",
          targetStatuses: [TaskStatus.Success],
        },
      ],
    });

    const qChoiceTherapist = makeTask({
      taskId: "q-fork-therapist",
      title: "Out of Curiosity",
      traderId: THERAPIST_ID,
      failRewards: [
        {
          type: "TraderStanding",
          label: "Therapist standing",
          amount: null,
          targetTraderId: THERAPIST_ID,
          standingDelta: -0.25,
        },
      ],
      failRules: [
        {
          rootConditionId: "fr-t",
          rootConditionType: "Quest",
          category: "TaskConsequence",
          triggerKind: "Complete",
          effectKind: "Fail",
          effectScope: "Task",
          targetTaskId: "q-fork-prapor",
          targetStatuses: [TaskStatus.Success],
        },
      ],
    });

    const qFailedAncestor = makeTask({
      taskId: "q-failed-ancestor",
      title: "Supply Plans",
      traderId: THERAPIST_ID,
    });
    const qStartedAncestor = makeTask({
      taskId: "q-started-ancestor",
      title: "Accept Trigger Ancestor",
      traderId: SKIER_ID,
    });
    const qUnmetCompleteAncestor = makeTask({
      taskId: "q-unmet-complete-ancestor",
      title: "Incomplete Standard Ancestor",
      traderId: PRAPOR_ID,
    });
    const qKappaGate = makeTask({
      taskId: "q-kappa-gate",
      title: "Kappa Recovery Gate",
      traderId: SKIER_ID,
      minLevel: 25,
      prerequisiteTaskIds: ["q-failed-ancestor", "q-started-ancestor", "q-unmet-complete-ancestor"],
      unlockedBy: [
        {
          sourceTaskId: "q-failed-ancestor",
          targetTaskId: "q-kappa-gate",
          targetTraderId: SKIER_ID,
          trigger: "OnFail",
          targetStatuses: [TaskStatus.Fail],
        },
        {
          sourceTaskId: "q-started-ancestor",
          targetTaskId: "q-kappa-gate",
          targetTraderId: SKIER_ID,
          trigger: "OnAccept",
          targetStatuses: [TaskStatus.Started],
        },
        {
          sourceTaskId: "q-unmet-complete-ancestor",
          targetTaskId: "q-kappa-gate",
          targetTraderId: SKIER_ID,
          trigger: "OnComplete",
          targetStatuses: [TaskStatus.Success],
        },
      ],
    });
    const qCollector = makeTask({
      taskId: "collector-1",
      title: "Collector",
      traderId: MECHANIC_ID,
      minLevel: 48,
      prerequisiteTaskIds: ["q-kappa-gate"],
      unlockedBy: [
        {
          sourceTaskId: "q-kappa-gate",
          targetTaskId: "collector-1",
          targetTraderId: MECHANIC_ID,
          trigger: "OnComplete",
          targetStatuses: [TaskStatus.Success],
        },
      ],
    });

    const traderOffers: Record<string, TraderItemOfferDto[]> = {
      [partRailTpl]: [
        {
          assortId: "off-rail-cash",
          traderId: MECHANIC_ID,
          traderName: "Mechanic",
          itemTpl: partRailTpl,
          loyaltyLevel: 1,
          isBarter: false,
          bundleItemTpl: "tpl-sopmod-preset",
          bundleItemLabel: "M4A1 SOPMOD II Preset",
          costs: [
            {
              templateId: ROUBLES_TPL,
              label: "Roubles",
              count: 150_000,
              isCurrency: true,
            },
          ],
        },
        {
          assortId: "off-rail-hybrid",
          traderId: PEACEKEEPER_ID,
          traderName: "Peacekeeper",
          itemTpl: partRailTpl,
          loyaltyLevel: 1,
          isBarter: true,
          costs: [
            {
              templateId: barterItemTpl,
              label: "Cordura polyamide fabric",
              count: 1,
              isCurrency: false,
            },
            {
              templateId: DOLLARS_TPL,
              label: "Dollars",
              count: 500,
              isCurrency: true,
            },
          ],
        },
      ],
    };

    const { meta, tree } = makeMetaAndTree(
      [
        qGunsmith,
        qChoicePrapor,
        qChoiceTherapist,
        qFailedAncestor,
        qStartedAncestor,
        qUnmetCompleteAncestor,
        qKappaGate,
        qCollector,
      ],
      { collectorTaskId: "collector-1", traderOffers }
    );
    const index = buildTaskIndex(tree, meta);

    const traderStatusById = new Map<string, TaskStatusTraderInfoDto>([
      [
        PRAPOR_ID,
        {
          traderId: PRAPOR_ID,
          unlocked: true,
          disabled: false,
          nextResupply: 0,
          loyaltyLevel: 1,
          standing: 0.1,
          salesSum: 400_000,
        },
      ],
      [
        THERAPIST_ID,
        {
          traderId: THERAPIST_ID,
          unlocked: true,
          disabled: false,
          nextResupply: 0,
          loyaltyLevel: 2,
          standing: 0.2,
          salesSum: 500_000,
        },
      ],
      [
        PEACEKEEPER_ID,
        {
          traderId: PEACEKEEPER_ID,
          unlocked: true,
          disabled: false,
          nextResupply: 0,
          loyaltyLevel: 1,
          standing: 0.1,
          salesSum: 0,
        },
      ],
      [
        MECHANIC_ID,
        {
          traderId: MECHANIC_ID,
          unlocked: true,
          disabled: false,
          nextResupply: 0,
          loyaltyLevel: 1,
          standing: 0.1,
          salesSum: 0,
        },
      ],
    ]);

    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: baseM4Tpl, count: 1, foundInRaid: false },
      { templateId: partRailTpl, count: 1, foundInRaid: false },
      { templateId: barterItemTpl, count: 1, foundInRaid: false },
    ];

    // F-20: evaluateTraderOffersForTpls emits "insufficient_cash" for both cash and hybrid barter+cash offers when cashBalances is short
    const evaluatedOffers = evaluateTraderOffersForTpls([partRailTpl], {
      traderOffers,
      taskIndex: index,
      traderStatusById,
      inventoryStacks: stash,
      cashBalances: { rub: 25_000, usd: 100, eur: 0 },
    });
    expect(evaluatedOffers).toHaveLength(2);
    const cashOffer = evaluatedOffers.find((o) => o.offer.assortId === "off-rail-cash")!;
    const hybridOffer = evaluatedOffers.find((o) => o.offer.assortId === "off-rail-hybrid")!;
    expect(cashOffer.readiness).toBe("insufficient_cash");
    expect(cashOffer.canAffordBarter).toBe(true);
    expect(cashOffer.canAffordCash).toBe(false);
    expect(hybridOffer.readiness).toBe("insufficient_cash");
    expect(hybridOffer.canAffordBarter).toBe(true);
    expect(hybridOffer.canAffordCash).toBe(false);

    // F-34 & F-35: evaluateGunsmithSpecPartRows consumes duplicate attachment & category counts sequentially (1/1 then 0/1)
    const categoryCounts = { [tacCatId]: { total: 1, fir: 0 } };
    const spec = qGunsmith.objectives[0].weaponAssembly!;
    const rowEval = evaluateGunsmithSpecPartRows(spec, stash, categoryCounts);
    expect(rowEval.partRows.map((r) => [r.allocatedCount, r.requiredCount, r.satisfied])).toEqual([
      [1, 1, true],
      [0, 1, false],
    ]);
    expect(
      rowEval.categoryRows.map((r) => [r.allocatedCount, r.requiredCount, r.satisfied])
    ).toEqual([
      [1, 1, true],
      [0, 1, false],
    ]);
    const gsReadiness = computeGunsmithReadiness(
      { task: qGunsmith, objectives: qGunsmith.objectives },
      stash,
      categoryCounts
    );
    expect(gsReadiness.status).toBe("partial");
    expect(gsReadiness.ownedCount).toBe(3); // 1 base weapon + 1 of 2 rails + 1 of 2 tactical categories
    expect(gsReadiness.totalChecks).toBe(5);

    const activeStatusMaps = buildLiveStatusMaps([
      { taskId: "q-gs-dup", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      {
        taskId: "q-fork-prapor",
        status: TaskStatus.AvailableForFinish,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-fork-therapist",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-failed-ancestor",
        status: TaskStatus.Fail,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-started-ancestor",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-unmet-complete-ancestor",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-kappa-gate",
        status: TaskStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    // Render GunsmithTab + TaskDetailContent to verify sequential 1/1 -> 0/1 pills and F-35 bundleItemLabel badge
    (appStore as unknown as { setState: (p: unknown) => void }).setState({
      meta,
      taskIndex: index,
      statusMaps: activeStatusMaps,
      traderStatusById,
      inventoryStacks: stash,
      categoryCounts,
      cashBalances: { rub: 500_000, usd: 1_000, eur: 0 },
    });
    await act(async () => {
      render(
        <div>
          <GunsmithTab
            taskIndex={index}
            statusMaps={activeStatusMaps}
            inventoryStacks={stash}
            categoryCounts={categoryCounts}
            t={t}
          />
          <TaskDetailContent
            task={qGunsmith}
            taskIndex={index}
            statusMaps={activeStatusMaps}
            onSelectTask={() => {}}
          />
        </div>,
        mountContainer!
      );
    });
    expect(mountContainer!.textContent).toContain("M4A1 SOPMOD II Preset");
    const specTags = Array.from(
      mountContainer!.querySelectorAll(".nrc-gunsmith-specs .nrc-stash-tag")
    ).map((el) => el.textContent?.trim());
    expect(specTags).toContain("✓ M-LOK 2.5 inch rail (1/1)");
    expect(specTags).toContain("· M-LOK 2.5 inch rail (0/1)");
    expect(specTags).toContain("✓ Tactical device (1/1)");
    expect(specTags).toContain("· Tactical device (0/1)");

    // F-16: Active choice fork includes rival qChoiceTherapist's failRewards (-0.25 Therapist -> LL2 drops to LL1)
    const activeForkMap = buildChoiceForkMap(index, activeStatusMaps, traderStatusById);
    const activeDeranks = collectTaskDerankRisks(
      qChoicePrapor,
      index,
      traderStatusById,
      activeForkMap.get("q-fork-prapor"),
      activeStatusMaps
    );
    expect(activeDeranks).toHaveLength(1);
    expect(activeDeranks[0].traderId).toBe(THERAPIST_ID);
    expect(activeDeranks[0].currentLoyaltyLevel).toBe(2);
    expect(activeDeranks[0].projectedLoyaltyLevel).toBe(1);

    // F-36: When rival qChoiceTherapist is already Fail or Success, its failRewards are NOT re-counted
    for (const settledRivalStatus of [TaskStatus.Fail, TaskStatus.Success]) {
      const settledMaps = buildLiveStatusMaps([
        {
          taskId: "q-fork-prapor",
          status: TaskStatus.Started,
          completedConditionIds: [],
          objectives: [],
        },
        {
          taskId: "q-fork-therapist",
          status: settledRivalStatus,
          completedConditionIds: [],
          objectives: [],
        },
      ]);
      const settledForkMap = buildChoiceForkMap(index, settledMaps, traderStatusById);
      const settledDeranks = collectTaskDerankRisks(
        qChoicePrapor,
        index,
        traderStatusById,
        settledForkMap.get("q-fork-prapor"),
        settledMaps
      );
      expect(settledDeranks).toEqual([]);
    }

    // F-37: computeKappaRemainingTaskIds excludes ancestors whose OnFail / OnAccept edges are already satisfied
    const kappaRemaining = computeKappaRemainingTaskIds(index, activeStatusMaps);
    expect(kappaRemaining.has("collector-1")).toBe(true);
    expect(kappaRemaining.has("q-kappa-gate")).toBe(true);
    expect(kappaRemaining.has("q-unmet-complete-ancestor")).toBe(true);
    expect(kappaRemaining.has("q-failed-ancestor")).toBe(false);
    expect(kappaRemaining.has("q-started-ancestor")).toBe(false);

    // F-43: buildXpMilestoneForecast marks Prapor LL2 levelMet=true, isUnlocked=false when standing/sales are short
    const pmcLevelCumulativeXp = Array.from({ length: 20 }, (_, i) => i * 10_000);
    const forecast = buildXpMilestoneForecast({
      level: 14,
      experience: 135_000, // Lv 14 (130,000..140,000); +20,000 ready XP from q-fork-prapor -> 155,000 (Lv 16)
      pmcLevelCumulativeXp,
      taskIndex: index,
      statusMaps: activeStatusMaps,
      traderStatusById,
    });
    expect(forecast.projectedReadyLevel).toBe(16);
    const praporLl2 = forecast.milestones.find((m) => m.id === `trader:${PRAPOR_ID}:ll2`)!;
    expect(praporLl2).toBeDefined();
    expect(praporLl2.levelMet).toBe(true);
    expect(praporLl2.standingMet).toBe(false);
    expect(praporLl2.salesMet).toBe(false);
    expect(praporLl2.isUnlocked).toBe(false);
  });

  it("U-01, U-03, U-08, U-11, U-18 & U-28: CommandSearchModal barter-cost ingestion, item-first ranking & combobox focus, Zero-Demand Detail Card, Overview deduplication + craft pins, ByMapView Operational Tasks, and ? shortcut toggle", async () => {
    const boltsTpl = "tpl-bolts-demand";
    const plexBarterTpl = "tpl-barter-plex";

    const qBolts = makeTask({
      taskId: "q-bolts",
      title: "Workbench Supplies",
      traderId: MECHANIC_ID,
      objectives: [
        makeObjective({
          objectiveId: "o-bolts",
          taskId: "q-bolts",
          taskType: "HandoverItem",
          conditionText: "Hand over 3 Bolts",
          requiredItems: [
            {
              targetItemTpls: [boltsTpl],
              targetItemLabels: ["Bolts"],
              quantity: 3,
              foundInRaid: true,
              targetMatch: "Single",
            },
          ],
        }),
      ],
    });

    const qIncidentalMention = makeTask({
      taskId: "q-incidental-plex",
      title: "Warehouse Recon",
      traderId: PRAPOR_ID,
      objectives: [
        makeObjective({
          objectiveId: "o-incidental-plex",
          taskId: "q-incidental-plex",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          taskType: "VisitPlace",
          conditionText: "Inspect the shattered plexiglass booth on Customs",
        }),
      ],
    });

    const traderOffers: Record<string, TraderItemOfferDto[]> = {
      "tpl-altyn-faceshield": [
        {
          assortId: "off-plex-barter",
          traderId: PRAPOR_ID,
          traderName: "Prapor",
          itemTpl: "tpl-altyn-faceshield",
          loyaltyLevel: 3,
          isBarter: true,
          costs: [
            {
              templateId: plexBarterTpl,
              label: "Plexiglass",
              count: 4,
              isCurrency: false,
            },
          ],
        },
      ],
    };

    const { meta, tree } = makeMetaAndTree([qBolts, qIncidentalMention], {
      traderOffers,
      itemHandbook: {
        [plexBarterTpl]: { priceRub: 18_500, icon: null, iconUrl: null },
      },
    });
    const index = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-bolts", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      {
        taskId: "q-incidental-plex",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: boltsTpl, count: 1, foundInRaid: true },
      { templateId: plexBarterTpl, count: 2, foundInRaid: false },
    ];

    const hideout: HideoutProgressResponseDto = {
      apiVersion: "1.0.0",
      hideoutVersion: "ho-u01",
      generatedAtUtc: "2026-12-19T00:00:00Z",
      profile: {
        profileId: "pmc-1",
        nickname: "Nyx",
        side: "Usec",
        level: 20,
        experience: 250_000,
      },
      areas: [
        {
          type: 10,
          name: "Workbench",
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
          endProductTpl: "tpl-salewa",
          endProductLabel: "Salewa first aid kit",
          count: 1,
          productionTimeSeconds: 1800,
          requiredTaskIds: [],
          ingredients: [],
        },
      ],
    };

    const repeatableTasks: RepeatableTaskDto[] = [
      {
        taskId: "rep-customs-patrol",
        category: "Daily",
        traderId: PRAPOR_ID,
        traderName: "Prapor",
        title: "Customs Perimeter Sweep",
        status: TaskStatus.Started,
        endTimeUnix: 4_102_444_800,
        xpReward: 4800,
        rewards: [],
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
      },
    ];

    (appStore as unknown as { setState: (p: unknown) => void }).setState({
      meta,
      tree,
      taskIndex: index,
      statusMaps,
      hideoutProgress: hideout,
      inventoryStacks: stash,
      repeatableTasks,
      pinnedTaskIds: new Set(["q-bolts"]),
      pinnedHideoutTargets: new Set(["10:2"]),
      pinnedCraftIds: new Set(["craft-salewa"]),
    });

    // 1. U-01: CommandSearchModal ingests meta.traderOffers barter cost item ("Plexiglass"),
    //    ranks exact item match ahead of incidental objective-mention task, and keeps focus on <input> across ArrowDown
    await act(async () => {
      render(
        <div>
          <CommandSearchModal
            open={true}
            taskIndex={index}
            statusMaps={statusMaps}
            onClose={() => {}}
          />
          <RequiredItemsTab
            taskIndex={index}
            statusMaps={statusMaps}
            inventoryStacks={stash}
            hideoutProgress={hideout}
            locale="en"
            t={t}
          />
        </div>,
        mountContainer!
      );
    });

    const input = mountContainer!.querySelector<HTMLInputElement>(".nrc-command-input")!;
    input.focus();
    expect(document.activeElement).toBe(input);

    await act(async () => {
      input.value = "Plexiglass";
      input.dispatchEvent(new Event("input", { bubbles: true }));
    });

    const option0 = mountContainer!.querySelector("#nrc-command-option-0")!;
    const option1 = mountContainer!.querySelector("#nrc-command-option-1")!;
    expect(option0).not.toBeNull();
    expect(option1).not.toBeNull();
    expect(option0.textContent).toContain("Plexiglass");
    expect(option0.textContent).toContain("Sell");
    expect(option1.textContent).toContain("Warehouse Recon");
    expect(input.getAttribute("aria-activedescendant")).toBe("nrc-command-option-0");

    await act(async () => {
      input.dispatchEvent(
        new KeyboardEvent("keydown", { key: "ArrowDown", bubbles: true, cancelable: true })
      );
    });
    expect(document.activeElement).toBe(input);
    expect(input.getAttribute("aria-activedescendant")).toBe("nrc-command-option-1");

    // Clicking the zero-demand item row opens Zero-Demand Item Verdict Detail Card instead of filteredGroups[0] ("Bolts")
    await act(async () => {
      (option0 as HTMLElement).click();
    });
    const detailPane = mountContainer!.querySelector(".nrc-items-tab .nrc-detail-pane")!;
    expect(detailPane.querySelector(".nrc-detail-title")?.textContent).toContain("Plexiglass");
    expect(detailPane.textContent).toContain(plexBarterTpl);
    expect(detailPane.textContent).toContain("0 Task / Hideout Needs — Safe to Sell");
    expect(detailPane.querySelector(".nrc-detail-title")?.textContent).not.toContain("Bolts");

    // 2. U-03 & U-11: DashboardOverviewTab omits duplicate GlobalPinnedLootPanel / Recommended Next Raids and counts pinnedCraftIds in Pinned total
    await act(async () => {
      render(
        <DashboardOverviewTab
          taskIndex={index}
          statusMaps={statusMaps}
          hideoutProgress={hideout}
          inventoryStacks={stash}
          repeatableTasks={repeatableTasks}
          t={t}
        />,
        mountContainer!
      );
    });
    expect(mountContainer!.querySelector(".nrc-global-loot-panel")).toBeNull();
    expect(mountContainer!.textContent).not.toContain("Recommended Next Raids");
    expect(mountContainer!.textContent).toContain("Pinned Tasks & Hideout (3)");
    expect(mountContainer!.textContent).toContain("Pinned Crafts (1)");
    expect(mountContainer!.textContent).toContain("3 pinned");
    expect(mountContainer!.textContent).toContain("Salewa first aid kit");

    // 3. U-08: ByMapView renders matching Operational Tasks on Customs
    await act(async () => {
      render(
        <ByMapView taskIndex={index} statusMaps={statusMaps} selectedMapId="bigmap" />,
        mountContainer!
      );
    });
    const opsSection = mountContainer!.querySelector(".nrc-map-ops-section");
    expect(opsSection).not.toBeNull();
    expect(opsSection!.textContent).toContain("Operational Tasks on Customs (1)");
    expect(opsSection!.textContent).toContain("Customs Perimeter Sweep");

    // 4. U-18 & U-28: App closes PostRaidRecapPopover on '?' and toggles KeyboardShortcutsModal closed on second '?'
    render(null, mountContainer!);
    appStore.destroy();

    vi.spyOn(globalThis, "fetch").mockImplementation(async (reqInput: RequestInfo | URL) => {
      const url = new URL(
        typeof reqInput === "string" ? reqInput : reqInput.toString(),
        "http://localhost"
      );
      const path = url.pathname;
      const profile = {
        profileId: "pmc-1",
        nickname: "Nyx",
        side: "Usec",
        level: 20,
        experience: 250_000,
      };
      if (path === "/raidboard/api/meta") return jsonResponse(meta);
      if (path === "/raidboard/api/profiles") {
        return jsonResponse({ selectedProfileId: "pmc-1", profiles: [profile] });
      }
      if (path === "/raidboard/api/index") return jsonResponse(tree);
      if (path === "/raidboard/api/status") {
        return jsonResponse({
          apiVersion: "1.0.0",
          indexVersion: tree.indexVersion,
          statusVersion: "st-1",
          generatedAtUtc: "2026-12-19T00:00:00Z",
          stats: {
            taskCount: 2,
            objectiveCount: 2,
            completeObjectiveCount: 0,
            inProgressObjectiveCount: 2,
            unknownObjectiveCount: 0,
          },
          profile,
          traders: [],
          tasks: [],
          repeatableTasks: [],
        });
      }
      if (path === "/raidboard/api/items") {
        return jsonResponse({
          apiVersion: "1.0.0",
          indexVersion: tree.indexVersion,
          itemsVersion: "it-1",
          generatedAtUtc: "2026-12-19T00:00:00Z",
          profile,
          trackedTemplateCount: 0,
          items: stash,
          categoryCounts: {},
          loadout: null,
          ownedKeys: [],
        });
      }
      if (path === "/raidboard/api/hideout") return jsonResponse(hideout);
      if (path === "/raidboard/api/skills") {
        return jsonResponse({
          apiVersion: "1.0.0",
          indexVersion: tree.indexVersion,
          skillsVersion: "sk-1",
          generatedAtUtc: "2026-12-19T00:00:00Z",
          profile,
          groups: [],
        });
      }
      if (path === "/raidboard/api/achievements") {
        return jsonResponse({
          apiVersion: "1.0.0",
          achievementsVersion: "ach-1",
          generatedAtUtc: "2026-12-19T00:00:00Z",
          profile,
          summary: {
            total: 0,
            unlocked: 0,
            commonTotal: 0,
            commonUnlocked: 0,
            rareTotal: 0,
            rareUnlocked: 0,
            legendaryTotal: 0,
            legendaryUnlocked: 0,
          },
          achievements: [],
        });
      }
      if (path === "/raidboard/api/settings/pins") {
        return jsonResponse({
          ok: true,
          profileId: "pmc-1",
          pinnedTaskIds: [],
          pinnedHideoutTargets: [],
          pinnedCraftIds: [],
        });
      }
      if (path === "/raidboard/api/settings/notes") {
        return jsonResponse({ ok: true, profileId: "pmc-1", notes: {} });
      }
      if (path === "/raidboard/api/settings/task-visibility") {
        return jsonResponse({ showArenaTasks: true });
      }
      if (path === "/raidboard/api/settings/locale") {
        return jsonResponse({
          ok: true,
          currentLocaleCode: "en",
          availableLocaleCodes: ["en"],
          enabledLocaleCodes: ["en"],
        });
      }
      return jsonResponse({ ok: true });
    });

    await act(async () => {
      render(<App />, mountContainer!);
    });
    for (let i = 0; i < 20 && appStore.getState().bootPhase !== "ready"; i++) {
      await act(async () => {
        await Promise.resolve();
      });
    }
    expect(appStore.getState().bootPhase).toBe("ready");

    const recapBtn = mountContainer!.querySelector<HTMLButtonElement>(".nrc-recap-trigger")!;
    await act(async () => {
      recapBtn.click();
    });
    expect(recapBtn.getAttribute("aria-expanded")).toBe("true");

    // First '?' opens KeyboardShortcutsModal AND closes PostRaidRecapPopover (U-18)
    await act(async () => {
      window.dispatchEvent(
        new KeyboardEvent("keydown", { key: "?", bubbles: true, cancelable: true })
      );
    });
    expect(recapBtn.getAttribute("aria-expanded")).toBe("false");
    expect(mountContainer!.querySelector(".nrc-shortcuts-modal")).not.toBeNull();

    // Second '?' toggles KeyboardShortcutsModal closed (U-28)
    await act(async () => {
      window.dispatchEvent(
        new KeyboardEvent("keydown", { key: "?", bubbles: true, cancelable: true })
      );
    });
    expect(mountContainer!.querySelector(".nrc-shortcuts-modal")).toBeNull();
  });

  it("C-06: evaluateTraderOffersForTpls assigns a deterministic non-fallback palette color for a 0-task custom trader", () => {
    const painterId = "668aaff35fd574b6dcc4a686";
    const camoTpl = "tpl-painter-camo";
    const traderOffers: Record<string, TraderItemOfferDto[]> = {
      [camoTpl]: [
        {
          assortId: "off-painter-1",
          traderId: painterId,
          traderName: "Painter",
          itemTpl: camoTpl,
          loyaltyLevel: 1,
          isBarter: false,
          costs: [{ templateId: ROUBLES_TPL, label: "Roubles", count: 12_000, isCurrency: true }],
        },
      ],
    };

    const { meta, tree } = makeMetaAndTree([], { traderOffers });
    const index = buildTaskIndex(tree, meta);
    expect(index.traderColorById.has(painterId)).toBe(false);

    const first = evaluateTraderOffersForTpls([camoTpl], {
      traderOffers,
      taskIndex: index,
      traderStatusById: new Map(),
      inventoryStacks: [],
      cashBalances: { rub: 50_000, usd: 0, eur: 0 },
    });
    const second = evaluateTraderOffersForTpls([camoTpl], {
      traderOffers,
      taskIndex: index,
      traderStatusById: new Map(),
      inventoryStacks: [],
      cashBalances: { rub: 50_000, usd: 0, eur: 0 },
    });

    expect(first).toHaveLength(1);
    expect(first[0].traderColor).toMatch(/^#[0-9a-f]{6}$/i);
    expect(first[0].traderColor.toLowerCase()).not.toBe("#7a828a");
    expect(second[0].traderColor).toBe(first[0].traderColor);

    const mixedCaseOffers: Record<string, TraderItemOfferDto[]> = {
      [camoTpl]: [
        {
          ...traderOffers[camoTpl][0],
          traderId: ` ${painterId.toUpperCase()} `,
        },
      ],
    };
    const normalized = evaluateTraderOffersForTpls([camoTpl], {
      traderOffers: mixedCaseOffers,
      taskIndex: index,
      traderStatusById: new Map(),
      inventoryStacks: [],
      cashBalances: { rub: 50_000, usd: 0, eur: 0 },
    });
    expect(normalized[0].traderColor).toBe(first[0].traderColor);
  });

  it("M-04: buildXpMilestoneForecast and DashboardOverviewTab use configurable fleaMarketMinLevel and suppress milestones beyond max level", async () => {
    const pmcLevelCumulativeXp = Array.from({ length: 20 }, (_, i) => i * 10_000);
    const qFleaPush = makeTask({
      taskId: "q-flea-push",
      title: "XP Push",
      traderId: PRAPOR_ID,
      rewards: [{ type: "Experience", label: "XP", amount: 75_000 }],
    });
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-flea-push",
        status: TaskStatus.AvailableForFinish,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    // 1. Custom fleaMarketMinLevel: 10 (crossed from Lv 9 -> Lv 16; no hardcoded Lv 15 milestone)
    const { meta: metaLv10, tree: treeLv10 } = makeMetaAndTree([qFleaPush], {
      fleaMarketMinLevel: 10,
    });
    const indexLv10 = buildTaskIndex(treeLv10, metaLv10);
    expect(indexLv10.fleaMarketMinLevel).toBe(10);

    const forecastLv10 = buildXpMilestoneForecast({
      level: 9,
      experience: 85_000, // Lv 9 -> +75,000 = 160,000 (Lv 17, crosses both 10 and 15)
      pmcLevelCumulativeXp,
      taskIndex: indexLv10,
      statusMaps,
    });
    expect(forecastLv10.projectedReadyLevel).toBe(17);
    const fleaMilestonesLv10 = forecastLv10.milestones.filter((m) => m.id === "flea-market");
    expect(fleaMilestonesLv10).toHaveLength(1);
    expect(fleaMilestonesLv10[0].level).toBe(10);
    expect(fleaMilestonesLv10[0].scope).toBe("ready");
    expect(forecastLv10.milestones.some((m) => m.kind === "flea_market" && m.level === 15)).toBe(
      false
    );

    // 2. Hardcore fleaMarketMinLevel: 99 (> pmcLevelCumulativeXp.length) suppresses Flea Market cleanly
    const { meta: metaLv99, tree: treeLv99 } = makeMetaAndTree([qFleaPush], {
      fleaMarketMinLevel: 99,
    });
    const indexLv99 = buildTaskIndex(treeLv99, metaLv99);
    const forecastLv99 = buildXpMilestoneForecast({
      level: 9,
      experience: 85_000,
      pmcLevelCumulativeXp,
      taskIndex: indexLv99,
      statusMaps,
    });
    expect(forecastLv99.milestones.some((m) => m.id === "flea-market")).toBe(false);

    // 3. DashboardOverviewTab renders interpolated "Flea Market (Lv 10)"
    try {
      (appStore as unknown as { setState: (p: unknown) => void }).setState({
        meta: metaLv10,
        taskIndex: indexLv10,
        statusMaps,
      });

      await act(async () => {
        render(
          <DashboardOverviewTab
            taskIndex={indexLv10}
            statusMaps={statusMaps}
            pmcLevelCumulativeXp={pmcLevelCumulativeXp}
            activeProfile={{
              profileId: "pmc-1",
              nickname: "Nyx",
              side: "Usec",
              level: 9,
              experience: 85_000,
            }}
            t={t}
          />,
          mountContainer!
        );
      });

      const milestoneSection = mountContainer!.querySelector(".nrc-forecast-milestones");
      expect(milestoneSection).not.toBeNull();
      expect(milestoneSection!.textContent).toContain("Flea Market (Lv 10)");
      expect(milestoneSection!.textContent).not.toContain("Flea Market (Lv 15)");
    } finally {
      appStore.destroy();
    }
  });

  it("M-06: computeHideoutUpgradeChain marks a 0-requirement next stage canUpgradeNow: true when area.canUpgradeNow is undefined", () => {
    const hideout: HideoutProgressResponseDto = {
      apiVersion: "1.0.0",
      hideoutVersion: "ho-m06",
      generatedAtUtc: "2026-12-19T00:00:00Z",
      profile: {
        profileId: "pmc-1",
        nickname: "Nyx",
        side: "Usec",
        level: 1,
        experience: 0,
      },
      areas: [
        {
          type: 20,
          name: "Cultist Circle",
          currentLevel: 0,
          maxLevel: 1,
          progress01: 0,
          isConstructing: false,
          currentStageDescription: "",
          nextStage: null,
          upcomingStages: [
            {
              level: 1,
              description: "Zero-requirement stage",
              constructionTimeSeconds: 60,
              requirements: [],
            },
          ],
        },
        {
          type: 21,
          name: "Explicit Blocked Station",
          currentLevel: 0,
          maxLevel: 1,
          progress01: 0,
          isConstructing: false,
          currentStageDescription: "",
          canUpgradeNow: false,
          nextStage: null,
          upcomingStages: [
            {
              level: 1,
              description: "Server-blocked stage",
              constructionTimeSeconds: 60,
              requirements: [],
            },
          ],
        },
      ],
      craftRecipes: [],
    };

    const readyChain = computeHideoutUpgradeChain(20, 1, hideout, []);
    expect(readyChain.stagesToBuild).toHaveLength(1);
    expect(readyChain.stagesToBuild[0].canUpgradeNow).toBe(true);

    const blockedChain = computeHideoutUpgradeChain(21, 1, hideout, []);
    expect(blockedChain.stagesToBuild).toHaveLength(1);
    expect(blockedChain.stagesToBuild[0].canUpgradeNow).toBe(false);
  });

  it("M-09: TraderOffersBadge suppresses nonFirWarning when meta.traderPurchasesAreFoundInRaid is true and displays it when false or omitted", async () => {
    const salewaTpl = "tpl-salewa-fir";
    const traderOffers: Record<string, TraderItemOfferDto[]> = {
      [salewaTpl]: [
        {
          assortId: "off-salewa-1",
          traderId: THERAPIST_ID,
          traderName: "Therapist",
          itemTpl: salewaTpl,
          loyaltyLevel: 1,
          isBarter: false,
          costs: [{ templateId: ROUBLES_TPL, label: "Roubles", count: 24_500, isCurrency: true }],
        },
      ],
    };

    const { meta: baseMeta, tree } = makeMetaAndTree([], { traderOffers });
    const index = buildTaskIndex(tree, baseMeta);
    const evaluatedOffers = evaluateTraderOffersForTpls([salewaTpl], {
      traderOffers,
      taskIndex: index,
      traderStatusById: new Map(),
      inventoryStacks: [],
      cashBalances: { rub: 100_000, usd: 0, eur: 0 },
    });
    expect(evaluatedOffers).toHaveLength(1);

    const setMeta = (metaOverride: RaidBoardMetaDto | null) => {
      (appStore as unknown as { setState: (p: unknown) => void }).setState({
        meta: metaOverride,
      });
    };

    try {
      // 1. Omitted -> shows nonFirWarning
      setMeta(baseMeta);
      await act(async () => {
        render(<TraderOffersBadge offers={evaluatedOffers} requiresFir />, mountContainer!);
      });
      expect(mountContainer!.querySelector(".nrc-trader-offers-fir-note")?.textContent).toBe(
        t("traderOffer.nonFirWarning")
      );

      // 2. Explicitly false -> shows nonFirWarning
      setMeta({ ...baseMeta, traderPurchasesAreFoundInRaid: false });
      await act(async () => {
        render(<TraderOffersBadge offers={evaluatedOffers} requiresFir />, mountContainer!);
      });
      expect(mountContainer!.querySelector(".nrc-trader-offers-fir-note")?.textContent).toBe(
        t("traderOffer.nonFirWarning")
      );

      // 3. Explicitly true -> suppresses nonFirWarning
      setMeta({ ...baseMeta, traderPurchasesAreFoundInRaid: true });
      await act(async () => {
        render(<TraderOffersBadge offers={evaluatedOffers} requiresFir />, mountContainer!);
      });
      expect(mountContainer!.querySelector(".nrc-trader-offers-fir-note")).toBeNull();
      expect(mountContainer!.textContent).not.toContain(t("traderOffer.nonFirWarning"));
    } finally {
      appStore.destroy();
    }
  });
});
