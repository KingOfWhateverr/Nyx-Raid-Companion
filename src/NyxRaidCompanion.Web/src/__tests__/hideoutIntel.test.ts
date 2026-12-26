import { afterEach, describe, expect, it, vi } from "vitest";
import { updatePinnedTasks, updatePins } from "../api/client";
import { resolveSearchItemKeepVerdict } from "../components/CommandSearchModal";
import {
  buildDashboardCraftingAvailability,
  buildGlobalPinnedLootList,
  buildUnlockedHideoutLootList,
  computeHideoutStageDistance,
  computeHideoutUpgradeChain,
  evaluateCraftReadiness,
  evaluateGroupKeepVerdict,
  evaluateItemKeepVerdict,
  filterHideoutProgressByLookahead,
  findCraftSuggestionsForItem,
  findCraftSuggestionsForTpls,
  getAvailableCraftIngredientCount,
  hasKeepVerdictDemandForTpl,
  hasKeepVerdictStashForTpl,
  isHideoutNextStageAvailable,
  makeHideoutPinKey,
  parseHideoutPinKey,
  prepareKeepVerdictReservation,
  projectGroupKeepVerdict,
  projectItemKeepVerdict,
} from "../domain/hideoutIntel";
import { buildItemAllocations } from "../domain/itemAllocation";
import { buildLiveStatusMaps, buildTaskIndex } from "../domain/taskIndex";
import { appStore } from "../state/store";
import type {
  HideoutAreaProgressDto,
  HideoutCraftRecipeDto,
  HideoutProgressResponseDto,
  HideoutRequirementDto,
  RaidBoardMetaDto,
  RepeatableTaskDto,
  RequiredItemInventoryStackDto,
  TaskBranchDto,
  TaskTreeIndexResponseDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import {
  makeCraftRecipe,
  makeHandoverObjective,
  makeHideoutArea,
  makeHideoutSnapshot,
  makeObjective,
  makeTask as makeSharedTask,
  makeTestIndex as makeSharedTestIndex,
  TEST_TRADER_IDS,
} from "./helpers/fixtures";

const THERAPIST_ID = "54cb57776803fa99248b456e";
const MECHANIC_ID = "5a7c2eca46aef81a7ca2145d";

const ROUBLES_TPL = "5449016a4bdc2d6f028b456f";
const BOLTS_TPL = "57347c5b245977448d35f6e1";
const HOSE_TPL = "5e2af2bc86f7746d3f3c33fc";
const WIRES_TPL = "5c06779c86f77426e00dd782";
const SALEWA_TPL = "544fb45d4bdc2dee738b4568";
const GASAN_TPL = "590a3efd86f77437d351a25b";
const TOOL_TPL = "590c2e1186f77425357b6124";
const MARKER_TPL = "5991b51486f77447b112d44f";

function makeTask(
  taskId: string,
  title: string,
  traderId: string,
  objectives: TaskBranchDto["objectives"]
): TaskBranchDto {
  return {
    taskId,
    taskName: title,
    title,
    traderId,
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
    objectives,
    failConditions: [],
    failRules: [],
  };
}

function makeTestIndex(tasks: TaskBranchDto[]) {
  const meta: RaidBoardMetaDto = {
    modVersion: "4.1.0",
    indexVersion: "hideout-intel-1",
    indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
    collectorTaskId: "collector",
    traders: [
      { traderId: THERAPIST_ID, name: "Therapist", slug: "therapist", order: 0, avatarUrl: null },
      { traderId: MECHANIC_ID, name: "Mechanic", slug: "mechanic", order: 1, avatarUrl: null },
    ],
    maps: [
      { mapId: "bigmap", name: "Customs", order: 101, bannerUrl: null, isSynthetic: false },
      { mapId: "woods", name: "Woods", order: 102, bannerUrl: null, isSynthetic: false },
    ],
    specialItemTpls: [],
  };
  const tree: TaskTreeIndexResponseDto = {
    apiVersion: "1.0.0",
    indexVersion: "hideout-intel-1",
    generatedAtUtc: "2026-01-01T00:00:00Z",
    buildDurationMs: 1,
    stats: {
      traderCount: 2,
      taskCount: tasks.length,
      leafCount: tasks.length,
      unresolvedLeafCount: 0,
    },
    traders: [
      {
        traderId: THERAPIST_ID,
        name: "Therapist",
        tasks: tasks.filter((q) => q.traderId === THERAPIST_ID),
      },
      {
        traderId: MECHANIC_ID,
        name: "Mechanic",
        tasks: tasks.filter((q) => q.traderId === MECHANIC_ID),
      },
    ],
  };
  return buildTaskIndex(tree, meta);
}

describe("hideoutIntel domain engine", () => {
  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it("formats and strictly parses hideout pin keys", () => {
    expect(makeHideoutPinKey(0, 1)).toBe("0:1");
    expect(makeHideoutPinKey(10, 3)).toBe("10:3");

    expect(parseHideoutPinKey("0:1")).toEqual({ areaType: 0, level: 1 });
    expect(parseHideoutPinKey(" 10 : 3 ")).toEqual({ areaType: 10, level: 3 });

    expect(parseHideoutPinKey("")).toBeNull();
    expect(parseHideoutPinKey("-1:1")).toBeNull();
    expect(parseHideoutPinKey("1:0")).toBeNull();
    expect(parseHideoutPinKey("1.5:2")).toBeNull();
    expect(parseHideoutPinKey("1abc:2")).toBeNull();
    expect(parseHideoutPinKey("1:2:3")).toBeNull();
    expect(parseHideoutPinKey("1:")).toBeNull();
    expect(parseHideoutPinKey(":2")).toBeNull();
  });

  it("computes topological hideout upgrade chains, aggregates items/requirements, handles constructing stages and cycles", () => {
    const hideout: HideoutProgressResponseDto = {
      apiVersion: "1.0.0",
      hideoutVersion: "hv-chain",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      profile: { profileId: "p1", nickname: "Nyx", side: "Usec", level: 15 },
      areas: [
        {
          type: 0, // Vents
          name: "Vents",
          currentLevel: 0,
          maxLevel: 3,
          progress01: 0,
          isConstructing: false,
          currentStageDescription: "",
          canUpgradeNow: true,
          nextStage: null,
          upcomingStages: [
            {
              level: 1,
              description: "Vents Lv1",
              constructionTimeSeconds: 600,
              requirements: [
                {
                  kind: "Item",
                  display: "Roubles",
                  required: 25000,
                  current: 50000,
                  isMet: true,
                  requiresFoundInRaid: false,
                  templateId: ROUBLES_TPL,
                },
              ],
            },
          ],
        },
        {
          type: 5, // Heating
          name: "Heating",
          currentLevel: 0,
          maxLevel: 3,
          progress01: 0,
          isConstructing: true, // Constructing Lv1 -> skip item reqs, use remaining completeTimeUnix
          completeTimeUnix: 2500,
          currentStageDescription: "",
          canUpgradeNow: false,
          nextStage: null,
          upcomingStages: [
            {
              level: 1,
              description: "Heating Lv1",
              constructionTimeSeconds: 3600,
              requirements: [
                {
                  kind: "Item",
                  display: "Bolts",
                  required: 99, // Must be skipped since already constructing!
                  current: 0,
                  isMet: false,
                  requiresFoundInRaid: false,
                  templateId: BOLTS_TPL,
                },
              ],
            },
          ],
        },
        {
          type: 10, // Workbench
          name: "Workbench",
          currentLevel: 1,
          maxLevel: 3,
          progress01: 0.33,
          isConstructing: false,
          currentStageDescription: "",
          canUpgradeNow: false,
          nextStage: null,
          upcomingStages: [
            {
              level: 2,
              description: "Workbench Lv2",
              constructionTimeSeconds: 3600,
              requirements: [
                {
                  kind: "Area",
                  display: "Heating Lv.1",
                  required: 1,
                  current: 0,
                  isMet: false,
                  requiresFoundInRaid: false,
                  areaType: 5,
                },
                {
                  kind: "Area",
                  display: "Vents Lv.1",
                  required: 1,
                  current: 0,
                  isMet: false,
                  requiresFoundInRaid: false,
                  areaType: 0,
                },
                {
                  kind: "Item",
                  display: "Bolts",
                  required: 4,
                  current: 2,
                  isMet: false,
                  requiresFoundInRaid: false,
                  templateId: BOLTS_TPL,
                },
                {
                  kind: "Item",
                  display: "Corrugated hose",
                  required: 2,
                  current: 1,
                  isMet: false,
                  requiresFoundInRaid: true,
                  templateId: HOSE_TPL,
                },
                {
                  kind: "TraderLoyalty",
                  display: "Mechanic LL2",
                  required: 2,
                  current: 1,
                  isMet: false,
                  requiresFoundInRaid: false,
                },
              ],
            },
            {
              level: 3,
              description: "Workbench Lv3",
              constructionTimeSeconds: 7200,
              requirements: [
                {
                  kind: "Item",
                  display: "Bolts",
                  required: 3,
                  current: 2,
                  isMet: false,
                  requiresFoundInRaid: false,
                  templateId: BOLTS_TPL,
                },
                {
                  kind: "Skill",
                  display: "Weapon Maintenance Lv.3",
                  required: 3,
                  current: 1,
                  isMet: false,
                  requiresFoundInRaid: false,
                },
              ],
            },
          ],
        },
      ],
    };

    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: ROUBLES_TPL, count: 50000, foundInRaid: false },
      { templateId: BOLTS_TPL, count: 3, foundInRaid: false },
      { templateId: HOSE_TPL, count: 1, foundInRaid: true },
      { templateId: HOSE_TPL, count: 5, foundInRaid: false }, // Non-FIR hose must NOT satisfy FIR hose req!
    ];

    const chain = computeHideoutUpgradeChain(10, 3, hideout, stash, { nowUnix: 2000 });

    // Dependency order: Heating Lv.1 & Vents Lv.1 before Workbench Lv.2 before Workbench Lv.3
    expect(chain.stagesToBuild.map((s) => s.pinKey)).toEqual(["5:1", "0:1", "10:2", "10:3"]);
    expect(chain.stagesToBuild[0].isConstructing).toBe(true);
    expect(chain.stagesToBuild[1].canUpgradeNow).toBe(true);
    expect(chain.stagesToBuild[2].canUpgradeNow).toBe(false);

    // Remaining time: Heating Lv.1 (2500 - 2000 = 500) + Vents Lv.1 (600) + WB2 (3600) + WB3 (7200) = 11900
    expect(chain.totalConstructionTimeSeconds).toBe(11900);

    // Bolts aggregated across WB2 (4) + WB3 (3) = 7 (Heating Lv.1 constructing skipped!), owned = 3, shortage = 4
    const bolts = chain.items.find((i) => i.templateId === BOLTS_TPL)!;
    expect(bolts.needed).toBe(7);
    expect(bolts.owned).toBe(3);
    expect(bolts.shortage).toBe(4);
    expect(bolts.isCurrency).toBe(false);

    // FIR Hose counts ONLY firInStash (1), NOT the 5 non-FIR hoses
    const hose = chain.items.find((i) => i.templateId === HOSE_TPL)!;
    expect(hose.requiresFoundInRaid).toBe(true);
    expect(hose.needed).toBe(2);
    expect(hose.owned).toBe(1);
    expect(hose.shortage).toBe(1);

    // Roubles marked isCurrency: true and satisfied
    const roubles = chain.items.find((i) => i.templateId === ROUBLES_TPL)!;
    expect(roubles.isCurrency).toBe(true);
    expect(roubles.owned).toBe(50000);
    expect(roubles.shortage).toBe(0);

    expect(chain.unmetTraderRequirements).toHaveLength(1);
    expect(chain.unmetTraderRequirements[0].display).toBe("Mechanic LL2");
    expect(chain.unmetSkillRequirements).toHaveLength(1);
    expect(chain.unmetSkillRequirements[0].display).toBe("Weapon Maintenance Lv.3");

    // Cycle guard smoke test: A Lv1 <-> B Lv1 must terminate cleanly
    const cyclicHideout: HideoutProgressResponseDto = {
      ...hideout,
      areas: [
        {
          type: 1,
          name: "Area A",
          currentLevel: 0,
          maxLevel: 1,
          progress01: 0,
          isConstructing: false,
          currentStageDescription: "",
          nextStage: null,
          upcomingStages: [
            {
              level: 1,
              description: "",
              requirements: [
                {
                  kind: "Area",
                  display: "Area B Lv.1",
                  required: 1,
                  current: 0,
                  isMet: false,
                  requiresFoundInRaid: false,
                  areaType: 2,
                },
              ],
            },
          ],
        },
        {
          type: 2,
          name: "Area B",
          currentLevel: 0,
          maxLevel: 1,
          progress01: 0,
          isConstructing: false,
          currentStageDescription: "",
          nextStage: null,
          upcomingStages: [
            {
              level: 1,
              description: "",
              requirements: [
                {
                  kind: "Area",
                  display: "Area A Lv.1",
                  required: 1,
                  current: 0,
                  isMet: false,
                  requiresFoundInRaid: false,
                  areaType: 1,
                },
              ],
            },
          ],
        },
      ],
    };
    const cyclicChain = computeHideoutUpgradeChain(1, 1, cyclicHideout, []);
    expect(cyclicChain.stagesToBuild.map((s) => s.pinKey)).toEqual(["2:1", "1:1"]);
  });

  it("handles transitive prerequisites, FIR/non-FIR item splits, gap deduplication, past timers, and no-op chains", () => {
    const hideout: HideoutProgressResponseDto = {
      apiVersion: "1.0.0",
      hideoutVersion: "hv-edge",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      profile: { profileId: "p1", nickname: "Nyx", side: "Usec", level: 15 },
      areas: [
        {
          type: 1,
          name: "Generator",
          currentLevel: 0,
          maxLevel: 1,
          progress01: 0,
          isConstructing: true,
          completeTimeUnix: 1500, // In the past relative to nowUnix: 2000 -> clamps to 0
          currentStageDescription: "",
          nextStage: {
            level: 1,
            description: "Gen Lv1",
            constructionTimeSeconds: 900,
            requirements: [],
          },
          upcomingStages: [], // Exercises nextStage fallback when upcomingStages is empty
        },
        {
          type: 2,
          name: "Illumination",
          currentLevel: 0,
          maxLevel: 2,
          progress01: 0,
          isConstructing: false,
          currentStageDescription: "",
          nextStage: null,
          upcomingStages: [
            {
              level: 1,
              description: "Illum Lv1",
              constructionTimeSeconds: 300,
              requirements: [
                {
                  kind: "Area",
                  display: "Generator Lv.1",
                  required: 1,
                  current: 0,
                  isMet: false,
                  requiresFoundInRaid: false,
                  areaType: 1,
                },
                {
                  kind: "Item",
                  display: "Corrugated hose",
                  required: 1,
                  current: 1,
                  isMet: true,
                  requiresFoundInRaid: false,
                  templateId: HOSE_TPL,
                },
                {
                  kind: "TraderLoyalty",
                  display: "Mechanic LL2",
                  required: 2,
                  current: 1,
                  isMet: false,
                  requiresFoundInRaid: false,
                },
              ],
            },
            {
              level: 2,
              description: "Illum Lv2",
              constructionTimeSeconds: 600,
              requirements: [
                {
                  kind: "Item",
                  display: "Corrugated hose",
                  required: 2,
                  current: 1,
                  isMet: false,
                  requiresFoundInRaid: true,
                  templateId: HOSE_TPL,
                },
                {
                  kind: "TraderLoyalty",
                  display: "Mechanic LL2", // Duplicate gap across stages must dedupe
                  required: 2,
                  current: 1,
                  isMet: false,
                  requiresFoundInRaid: false,
                },
              ],
            },
          ],
        },
        {
          type: 3,
          name: "Intelligence Center",
          currentLevel: 0,
          maxLevel: 1,
          progress01: 0,
          isConstructing: false,
          currentStageDescription: "",
          nextStage: null,
          upcomingStages: [
            {
              level: 1,
              description: "Intel Lv1",
              constructionTimeSeconds: 1200,
              requirements: [
                {
                  kind: "Area",
                  display: "Illumination Lv.2",
                  required: 2,
                  current: 0,
                  isMet: false,
                  requiresFoundInRaid: false,
                  areaType: 2,
                },
              ],
            },
          ],
        },
      ],
    };

    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: HOSE_TPL, count: 1, foundInRaid: true },
      { templateId: HOSE_TPL, count: 2, foundInRaid: false },
    ];

    const chain = computeHideoutUpgradeChain(3, 1, hideout, stash, { nowUnix: 2000 });
    expect(chain.stagesToBuild.map((s) => s.pinKey)).toEqual(["1:1", "2:1", "2:2", "3:1"]);
    expect(chain.stagesToBuild[0].constructionTimeSeconds).toBe(0);
    expect(chain.totalConstructionTimeSeconds).toBe(2100);
    expect(chain.unmetTraderRequirements).toHaveLength(1);

    // Same TPL split cleanly into FIR (owned=1, shortage=1) vs non-FIR (owned=2 after reserving 1 FIR, shortage=0)
    const firHose = chain.items.find((i) => i.templateId === HOSE_TPL && i.requiresFoundInRaid)!;
    const nonFirHose = chain.items.find(
      (i) => i.templateId === HOSE_TPL && !i.requiresFoundInRaid
    )!;
    expect(firHose).toMatchObject({ needed: 2, owned: 1, shortage: 1 });
    expect(nonFirHose).toMatchObject({ needed: 1, owned: 2, shortage: 0 });

    // No-op paths: already built, unknown station, null hideout
    expect(computeHideoutUpgradeChain(2, 0, hideout, stash).stagesToBuild).toEqual([]);
    expect(computeHideoutUpgradeChain(999, 1, hideout, stash).stagesToBuild).toEqual([]);
    expect(computeHideoutUpgradeChain(3, 1, null, stash).totalConstructionTimeSeconds).toBe(0);
  });

  it("evaluates item keep/surplus/safe_to_sell verdicts accurately across task and hideout needs", () => {
    const qGas = makeTask("q-gasan", "Sanitary Standards", THERAPIST_ID, [
      {
        objectiveId: "o-gasan",
        conditionId: "c-gasan",
        rootConditionId: "c-gasan",
        taskId: "q-gasan",
        map: null,
        taskType: "HandoverItem",
        targetTaskId: null,
        conditionText: "Hand over 2 FIR Gas Analyzer",
        requiredCount: 2,
        requiredItems: [
          {
            targetItemTpls: [GASAN_TPL],
            targetItemLabels: ["Gas analyzer"],
            quantity: 2,
            foundInRaid: true,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);

    const index = makeTestIndex([qGas]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-gasan",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const hideout: HideoutProgressResponseDto = {
      apiVersion: "1.0.0",
      hideoutVersion: "hv-verdict",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      profile: { profileId: "p1", nickname: "Nyx", side: "Usec", level: 15 },
      areas: [
        {
          type: 10,
          name: "Workbench",
          currentLevel: 0,
          maxLevel: 2,
          progress01: 0,
          isConstructing: false,
          currentStageDescription: "",
          nextStage: null,
          upcomingStages: [
            {
              level: 1,
              description: "",
              requirements: [
                {
                  kind: "Item",
                  display: "Gas analyzer",
                  required: 1,
                  current: 0,
                  isMet: false,
                  requiresFoundInRaid: false,
                  templateId: GASAN_TPL,
                },
              ],
            },
          ],
        },
      ],
    };

    // Total needed: 2 FIR (Quest) + 1 Non-FIR (Hideout) = 3
    // Stash: 3 FIR + 2 Non-FIR = 5 total
    const surplusStash: RequiredItemInventoryStackDto[] = [
      { templateId: GASAN_TPL, count: 3, foundInRaid: true },
      { templateId: GASAN_TPL, count: 2, foundInRaid: false },
    ];
    const allocSurplus = buildItemAllocations(index, statusMaps, surplusStash, hideout);
    const surplusVerdict = evaluateItemKeepVerdict(
      GASAN_TPL.toUpperCase(),
      allocSurplus,
      surplusStash
    );
    expect(surplusVerdict.verdict).toBe("surplus");
    expect(surplusVerdict.totalNeeded).toBe(3);
    expect(surplusVerdict.taskNeeded).toBe(2);
    expect(surplusVerdict.hideoutNeeded).toBe(1);
    expect(surplusVerdict.firNeeded).toBe(2);
    expect(surplusVerdict.nonFirNeeded).toBe(1);
    expect(surplusVerdict.inStashTotal).toBe(5);
    expect(surplusVerdict.inStashFir).toBe(3);
    expect(surplusVerdict.surplusTotal).toBe(2);
    expect(surplusVerdict.surplusFir).toBe(1);
    expect(surplusVerdict.surplusNonFir).toBe(1);
    expect(surplusVerdict.linkedNames).toEqual(["Sanitary Standards", "Workbench Lv.1"]);

    // Keep verdict when stash <= totalNeeded
    const keepStash: RequiredItemInventoryStackDto[] = [
      { templateId: GASAN_TPL, count: 1, foundInRaid: true },
      { templateId: GASAN_TPL, count: 2, foundInRaid: false },
    ];
    const allocKeep = buildItemAllocations(index, statusMaps, keepStash, hideout);
    const keepVerdict = evaluateItemKeepVerdict(GASAN_TPL, allocKeep, keepStash);
    expect(keepVerdict.verdict).toBe("keep");
    expect(keepVerdict.surplusTotal).toBe(0);
    expect(keepVerdict.surplusFir).toBe(0);
    expect(keepVerdict.surplusNonFir).toBe(0); // F-40: mixed FIR shortfall clamps surplusNonFir alongside surplusTotal

    // Safe to sell when no remaining commitments need the item
    const safeVerdict = evaluateItemKeepVerdict(WIRES_TPL, allocSurplus, [
      { templateId: WIRES_TPL, count: 4, foundInRaid: true },
    ]);
    expect(safeVerdict.verdict).toBe("safe_to_sell");
    expect(safeVerdict.totalNeeded).toBe(0);
    expect(safeVerdict.surplusTotal).toBe(4);
    expect(safeVerdict.linkedNames).toEqual([]);

    // Keep verdict when stash is strictly below totalNeeded (0 in stash vs 3 needed)
    const emptyKeepVerdict = evaluateItemKeepVerdict(GASAN_TPL, allocSurplus, []);
    expect(emptyKeepVerdict.verdict).toBe("keep");
    expect(emptyKeepVerdict.inStashTotal).toBe(0);
    expect(emptyKeepVerdict.surplusTotal).toBe(0);

    // Safe to sell when all commitments have remainingNeeded === 0 (task already completed)
    const completedStatusMaps = buildLiveStatusMaps([
      {
        taskId: "q-gasan",
        status: TaskStatus.Success,
        completedConditionIds: ["c-gasan"],
        objectives: [],
      },
    ]);
    const hideoutDone: HideoutProgressResponseDto = { ...hideout, areas: [] };
    const allocCompleted = buildItemAllocations(
      index,
      completedStatusMaps,
      surplusStash,
      hideoutDone
    );
    const completedSafeVerdict = evaluateItemKeepVerdict(GASAN_TPL, allocCompleted, surplusStash);
    expect(completedSafeVerdict.verdict).toBe("safe_to_sell");
    expect(completedSafeVerdict.totalNeeded).toBe(0);
    expect(completedSafeVerdict.linkedNames).toEqual([]);
    expect(completedSafeVerdict.surplusTotal).toBe(5);

    // Safe to sell with empty stash and zero demand
    expect(evaluateItemKeepVerdict(WIRES_TPL, allocCompleted, []).verdict).toBe("safe_to_sell");
  });

  it("finds and ranks craft suggestions with station, task unlock, and ingredient readiness", () => {
    const qUnlock = makeTask("q-unlock-craft", "Signal - Part 3", MECHANIC_ID, []);
    const index = makeTestIndex([qUnlock]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-unlock-craft",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const hideout: HideoutProgressResponseDto = {
      apiVersion: "1.0.0",
      hideoutVersion: "hv-crafts",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      profile: { profileId: "p1", nickname: "Nyx", side: "Usec", level: 20 },
      areas: [
        {
          type: 7,
          name: "Medstation",
          currentLevel: 2,
          maxLevel: 3,
          progress01: 0.66,
          isConstructing: false,
          currentStageDescription: "",
          nextStage: null,
          upcomingStages: [],
        },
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
          recipeId: "r-salewa-blocked",
          areaType: 10,
          areaName: "Workbench",
          requiredAreaLevel: 2,
          endProductTpl: SALEWA_TPL,
          endProductLabel: "Salewa",
          count: 1,
          productionTimeSeconds: 900,
          requiredTaskIds: ["q-unlock-craft"],
          ingredients: [
            {
              templateId: TOOL_TPL,
              label: "Multitool",
              count: 1,
              isTool: true,
              requiresFoundInRaid: false,
              inStashCount: 1,
            },
          ],
        },
        {
          recipeId: "r-salewa-ready",
          areaType: 7,
          areaName: "Medstation",
          requiredAreaLevel: 1,
          endProductTpl: SALEWA_TPL.toUpperCase(),
          endProductLabel: "Salewa",
          count: 2,
          productionTimeSeconds: 1800,
          requiredTaskIds: [],
          ingredients: [
            {
              templateId: WIRES_TPL,
              label: "Wires",
              count: 2,
              isTool: false,
              requiresFoundInRaid: false,
              inStashCount: 3,
            },
          ],
        },
      ],
    };

    const suggestions = findCraftSuggestionsForItem(SALEWA_TPL, hideout, index, statusMaps);
    expect(suggestions).toHaveLength(2);
    expect(suggestions[0].recipeId).toBe("r-salewa-ready");
    expect(suggestions[0].stationCurrentLevel).toBe(2);
    expect(suggestions[0].stationReady).toBe(true);
    expect(suggestions[0].taskUnlocked).toBe(true);
    expect(suggestions[0].canCraftNow).toBe(true);
    expect(suggestions[0].ingredientsReadyCount).toBe(1);
    expect(suggestions[0].ingredientsTotalCount).toBe(1);

    expect(suggestions[1].recipeId).toBe("r-salewa-blocked");
    expect(suggestions[1].stationCurrentLevel).toBe(1);
    expect(suggestions[1].stationReady).toBe(false);
    expect(suggestions[1].taskUnlocked).toBe(false);
    expect(suggestions[1].missingTaskTitles).toEqual(["Signal - Part 3"]);
    expect(suggestions[1].canCraftNow).toBe(false);
  });

  it("distinguishes missing ingredients, task-locked stations, completed task unlocks, and suggestion ranking", () => {
    const qDone = makeTask("q-done-unlock", "Completed Unlock", MECHANIC_ID, []);
    const qLocked = makeTask("q-still-locked", "Wet Job - Part 2", THERAPIST_ID, []);
    const index = makeTestIndex([qDone, qLocked]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-done-unlock",
        status: TaskStatus.Success,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-still-locked",
        status: TaskStatus.AvailableForStart,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const hideout: HideoutProgressResponseDto = {
      apiVersion: "1.0.0",
      hideoutVersion: "hv-craft-rank",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      profile: { profileId: "p1", nickname: "Nyx", side: "Usec", level: 20 },
      areas: [
        {
          type: 7,
          name: "Medstation",
          currentLevel: 2,
          maxLevel: 3,
          progress01: 0.66,
          isConstructing: false,
          currentStageDescription: "",
          nextStage: null,
          upcomingStages: [],
        },
      ],
      craftRecipes: [
        {
          recipeId: "r-task-locked",
          areaType: 7,
          areaName: "Medstation",
          requiredAreaLevel: 1,
          endProductTpl: HOSE_TPL,
          endProductLabel: "Corrugated hose",
          count: 1,
          productionTimeSeconds: 300,
          requiredTaskIds: ["q-still-locked", "q-unknown-id"],
          ingredients: [
            {
              templateId: BOLTS_TPL,
              label: "Bolts",
              count: 1,
              isTool: false,
              requiresFoundInRaid: false,
              inStashCount: 5,
            },
          ],
        },
        {
          recipeId: "r-missing-ing",
          areaType: 7,
          areaName: "Medstation",
          requiredAreaLevel: 2,
          endProductTpl: HOSE_TPL,
          endProductLabel: "Corrugated hose",
          count: 1,
          productionTimeSeconds: 1200,
          requiredTaskIds: ["q-done-unlock"],
          ingredients: [
            {
              templateId: WIRES_TPL,
              label: "Wires",
              count: 2,
              isTool: false,
              requiresFoundInRaid: false,
              inStashCount: 3,
            },
            {
              templateId: BOLTS_TPL,
              label: "Bolts",
              count: 4,
              isTool: false,
              requiresFoundInRaid: false,
              inStashCount: 1,
            },
          ],
        },
        {
          recipeId: "r-needs-level",
          areaType: 7,
          areaName: "Medstation",
          requiredAreaLevel: 3,
          endProductTpl: HOSE_TPL,
          endProductLabel: "Corrugated hose",
          count: 1,
          productionTimeSeconds: 600,
          requiredTaskIds: [],
          ingredients: [
            {
              templateId: WIRES_TPL,
              label: "Wires",
              count: 1,
              isTool: false,
              requiresFoundInRaid: false,
              inStashCount: 10,
            },
          ],
        },
      ],
    };

    const ranked = findCraftSuggestionsForItem(HOSE_TPL, hideout, index, statusMaps);
    expect(ranked.map((s) => s.recipeId)).toEqual([
      "r-missing-ing",
      "r-task-locked",
      "r-needs-level",
    ]);

    expect(ranked[0]).toMatchObject({
      recipeId: "r-missing-ing",
      stationReady: true,
      taskUnlocked: true,
      ingredientsReadyCount: 1,
      ingredientsTotalCount: 2,
      canCraftNow: false,
    });
    expect(ranked[1]).toMatchObject({
      recipeId: "r-task-locked",
      stationReady: true,
      taskUnlocked: false,
      missingTaskIds: ["q-still-locked", "q-unknown-id"],
      missingTaskTitles: ["Wet Job - Part 2", "q-unknown-id"],
      ingredientsReadyCount: 1,
      ingredientsTotalCount: 1,
      canCraftNow: false,
    });
    expect(ranked[2]).toMatchObject({
      recipeId: "r-needs-level",
      stationCurrentLevel: 2,
      requiredAreaLevel: 3,
      stationReady: false,
      taskUnlocked: true,
      canCraftNow: false,
    });

    // Empty/unmatched tpl returns []
    expect(findCraftSuggestionsForItem("non-existent-tpl", hideout, index, statusMaps)).toEqual([]);
  });

  it("builds a global pinned scavenging checklist combining Hideout stages, tasks, and repeatables", () => {
    const qShortage = makeTask("q-shortage", "Shortage", THERAPIST_ID, [
      {
        objectiveId: "o-find-sal",
        conditionId: "c-find-sal",
        rootConditionId: "c-find-sal",
        taskId: "q-shortage",
        map: null,
        taskType: "FindItem",
        targetTaskId: null,
        conditionText: "Find 3 Salewa",
        requiredCount: 3,
        requiredItems: [
          {
            targetItemTpls: [SALEWA_TPL],
            targetItemLabels: ["Salewa"],
            quantity: 3,
            foundInRaid: true,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
      {
        objectiveId: "o-ho-sal",
        conditionId: "c-ho-sal",
        rootConditionId: "c-ho-sal",
        taskId: "q-shortage",
        map: null,
        taskType: "HandoverItem",
        targetTaskId: null,
        conditionText: "Hand over 3 Salewa",
        requiredCount: 3,
        requiredItems: [
          {
            targetItemTpls: [SALEWA_TPL],
            targetItemLabels: ["Salewa"],
            quantity: 3,
            foundInRaid: true,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 1,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);

    const qPlant = makeTask("q-plant", "BP Depot", THERAPIST_ID, [
      {
        objectiveId: "o-marker",
        conditionId: "c-marker",
        rootConditionId: "c-marker",
        taskId: "q-plant",
        map: { id: "bigmap", name: "Customs", source: "LocationId" },
        taskType: "PlaceBeacon",
        targetTaskId: null,
        conditionText: "Mark tankers",
        requiredCount: 4,
        requiredItems: [
          {
            targetItemTpls: [MARKER_TPL],
            targetItemLabels: ["MS2000 Marker"],
            quantity: 4,
            foundInRaid: false,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);

    const index = makeTestIndex([qShortage, qPlant]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-shortage",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [
          {
            objectiveId: "o-ho-sal",
            conditionId: "c-ho-sal",
            state: ObjectiveProgressState.InProgress,
            progress: { current: 1, required: 3, percent: 33 },
            quantity: null,
          },
        ],
      },
      {
        taskId: "q-plant",
        status: TaskStatus.AvailableForStart,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const repeatables: RepeatableTaskDto[] = [
      {
        taskId: "rep-wires",
        category: "Daily",
        traderId: MECHANIC_ID,
        traderName: "Mechanic",
        title: "Daily Wires",
        status: TaskStatus.Started,
        endTimeUnix: null,
        xpReward: 2000,
        rewards: [],
        objectives: [
          {
            objectiveId: "rep-o-wires",
            conditionId: "rep-c-wires",
            conditionType: "HandoverItem",
            text: "Hand over 2 FIR Wires",
            map: null,
            requiredCount: 2,
            currentCount: 0,
            state: ObjectiveProgressState.InProgress,
            requiredItems: [
              {
                targetItemTpls: [WIRES_TPL],
                targetItemLabels: ["Wires"],
                quantity: 2,
                foundInRaid: true,
                targetMatch: "AnyOf",
              },
            ],
          },
        ],
      },
    ];

    const hideout: HideoutProgressResponseDto = {
      apiVersion: "1.0.0",
      hideoutVersion: "hv-global",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      profile: { profileId: "p1", nickname: "Nyx", side: "Usec", level: 15 },
      areas: [
        {
          type: 5,
          name: "Heating",
          currentLevel: 1, // Completed Lv.1 -> "5:1" must be skipped!
          maxLevel: 3,
          progress01: 0.33,
          isConstructing: false,
          currentStageDescription: "",
          nextStage: null,
          upcomingStages: [],
        },
        {
          type: 7,
          name: "Medstation",
          currentLevel: 0,
          maxLevel: 3,
          progress01: 0,
          isConstructing: true, // Constructing Lv.1 -> "7:1" must be skipped!
          currentStageDescription: "",
          nextStage: {
            level: 1,
            description: "",
            requirements: [
              {
                kind: "Item",
                display: "Salewa",
                required: 10,
                current: 0,
                isMet: false,
                requiresFoundInRaid: false,
                templateId: SALEWA_TPL,
              },
            ],
          },
          upcomingStages: [],
        },
        {
          type: 10,
          name: "Workbench",
          currentLevel: 1,
          maxLevel: 3,
          progress01: 0.33,
          isConstructing: false,
          currentStageDescription: "",
          canUpgradeNow: false,
          nextStage: null,
          upcomingStages: [
            {
              level: 2,
              description: "",
              requirements: [
                {
                  kind: "Item",
                  display: "Wires",
                  required: 3,
                  current: 1,
                  isMet: false,
                  requiresFoundInRaid: true,
                  templateId: WIRES_TPL,
                },
                {
                  kind: "Item",
                  display: "Bolts",
                  required: 2,
                  current: 2,
                  isMet: true,
                  requiresFoundInRaid: false,
                  templateId: BOLTS_TPL,
                },
              ],
            },
          ],
        },
      ],
      craftRecipes: [
        {
          recipeId: "r-salewa",
          areaType: 7,
          areaName: "Medstation",
          requiredAreaLevel: 1,
          endProductTpl: SALEWA_TPL,
          endProductLabel: "Salewa",
          count: 1,
          productionTimeSeconds: 600,
          requiredTaskIds: [],
          ingredients: [],
        },
      ],
    };

    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: WIRES_TPL, count: 1, foundInRaid: true },
      { templateId: BOLTS_TPL, count: 2, foundInRaid: false },
      { templateId: SALEWA_TPL, count: 1, foundInRaid: true },
    ];

    const list = buildGlobalPinnedLootList(
      index,
      statusMaps,
      stash,
      hideout,
      new Set(["q-shortage", "q-plant", "rep-wires"]),
      new Set(["5:1", "7:1", "10:2"]),
      repeatables
    );

    // Wires FIR needed by BOTH Workbench Lv.2 (3) + Daily Wires (2) = 5, inStash = 1, shortage = 4
    const wires = list.find((i) => i.templateId === WIRES_TPL)!;
    expect(wires.needed).toBe(5);
    expect(wires.inStash).toBe(1);
    expect(wires.shortage).toBe(4);
    expect(wires.sources.map((s) => `${s.kind}:${s.id}`)).toEqual([
      "hideout:10:2",
      "task:rep-wires",
    ]);

    // Salewa paired Find+Handover: 3 - 1 handed over = 2 needed (Medstation Lv.1 constructing skipped!)
    const salewa = list.find((i) => i.templateId === SALEWA_TPL)!;
    expect(salewa.needed).toBe(2);
    expect(salewa.inStash).toBe(1);
    expect(salewa.shortage).toBe(1);
    expect(salewa.craftSuggestions).toHaveLength(1);

    // Marker from available Customs task includes mapId: "bigmap"
    const marker = list.find((i) => i.templateId === MARKER_TPL)!;
    expect(marker.needed).toBe(4);
    expect(marker.shortage).toBe(4);
    expect(marker.sources[0].mapId).toBe("bigmap");

    // Bolts has shortage 0 -> sorted after shortages, and craftSuggestions is [] when shortage === 0
    const bolts = list.find((i) => i.templateId === BOLTS_TPL)!;
    expect(bolts.shortage).toBe(0);
    expect(bolts.craftSuggestions).toEqual([]);
    expect(list[list.length - 1].templateId).toBe(BOLTS_TPL);
    // Wires (Hideout + Quest shortage) is ranked first!
    expect(list[0].templateId).toBe(WIRES_TPL);
  });

  it("splits FIR vs non-FIR demand for the same item, includes pinned locked tasks, ignores completed/failed pinned tasks, and sorts currencies last", () => {
    const qFirHose = makeTask("q-fir-hose", "FIR Hose Quest", THERAPIST_ID, [
      {
        objectiveId: "o-hose",
        conditionId: "c-hose",
        rootConditionId: "c-hose",
        taskId: "q-fir-hose",
        map: null,
        taskType: "HandoverItem",
        targetTaskId: null,
        conditionText: "Hand over 2 FIR Hoses",
        requiredCount: 2,
        requiredItems: [
          {
            targetItemTpls: [HOSE_TPL],
            targetItemLabels: ["Corrugated hose"],
            quantity: 2,
            foundInRaid: true,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);
    const qDone = makeTask("q-done-pin", "Done Quest", THERAPIST_ID, [
      {
        objectiveId: "o-done-pin",
        conditionId: "c-done-pin",
        rootConditionId: "c-done-pin",
        taskId: "q-done-pin",
        map: null,
        taskType: "HandoverItem",
        targetTaskId: null,
        conditionText: "Hand over 5 Wires",
        requiredCount: 5,
        requiredItems: [
          {
            targetItemTpls: [WIRES_TPL],
            targetItemLabels: ["Wires"],
            quantity: 5,
            foundInRaid: true,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);
    const qLocked = makeTask("q-locked-pin", "Locked Quest", MECHANIC_ID, [
      {
        objectiveId: "o-locked-pin",
        conditionId: "c-locked-pin",
        rootConditionId: "c-locked-pin",
        taskId: "q-locked-pin",
        map: null,
        taskType: "HandoverItem",
        targetTaskId: null,
        conditionText: "Hand over 5 Bolts",
        requiredCount: 5,
        requiredItems: [
          {
            targetItemTpls: [BOLTS_TPL],
            targetItemLabels: ["Bolts"],
            quantity: 5,
            foundInRaid: false,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);

    const index = makeTestIndex([qFirHose, qDone, qLocked]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-fir-hose",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-done-pin",
        status: TaskStatus.Success,
        completedConditionIds: ["c-done-pin"],
        objectives: [],
      },
      {
        taskId: "q-locked-pin",
        status: TaskStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const hideout: HideoutProgressResponseDto = {
      apiVersion: "1.0.0",
      hideoutVersion: "hv-split",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      profile: { profileId: "p1", nickname: "Nyx", side: "Usec", level: 15 },
      areas: [
        {
          type: 6,
          name: "Lavatory",
          currentLevel: 0,
          maxLevel: 3,
          progress01: 0,
          isConstructing: false,
          currentStageDescription: "",
          canUpgradeNow: true,
          nextStage: null,
          upcomingStages: [
            {
              level: 1,
              description: "",
              requirements: [
                {
                  kind: "Item",
                  display: "Corrugated hose",
                  required: 2,
                  current: 2,
                  isMet: true,
                  requiresFoundInRaid: false,
                  templateId: HOSE_TPL,
                },
                {
                  kind: "Item",
                  display: "Roubles",
                  required: 50000,
                  current: 10000,
                  isMet: false,
                  requiresFoundInRaid: false,
                  templateId: ROUBLES_TPL,
                },
              ],
            },
          ],
        },
      ],
    };

    // 1 FIR + 2 non-FIR Hoses:
    // - FIR task needs 2 FIR -> inStash = 1, shortage = 1
    // - Non-FIR hideout needs 2 -> inStash = 3, shortage = 0
    // - Roubles needs 50000 -> inStash = 10000, shortage = 40000 (currency ranks after item shortages)
    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: HOSE_TPL, count: 1, foundInRaid: true },
      { templateId: HOSE_TPL, count: 2, foundInRaid: false },
      { templateId: ROUBLES_TPL, count: 10000, foundInRaid: false },
    ];

    const list = buildGlobalPinnedLootList(
      index,
      statusMaps,
      stash,
      hideout,
      new Set(["Q-FIR-HOSE", "q-done-pin", "q-locked-pin"]), // Mixed-case task ID
      new Set(["6:1"])
    );

    // Completed pinned task excluded -> no Wires row; pinned locked task included -> Bolts row present!
    expect(list.some((i) => i.templateId === WIRES_TPL)).toBe(false);
    const bolts = list.find((i) => i.templateId === BOLTS_TPL)!;
    expect(bolts).toBeDefined();
    expect(bolts).toMatchObject({ needed: 5, inStash: 0, shortage: 5, requiresFoundInRaid: false });
    expect(bolts.sources.map((s) => `${s.kind}:${s.id}`)).toEqual(["task:q-locked-pin"]);

    const firHose = list.find((i) => i.templateId === HOSE_TPL && i.requiresFoundInRaid)!;
    const nonFirHose = list.find((i) => i.templateId === HOSE_TPL && !i.requiresFoundInRaid)!;
    const roubles = list.find((i) => i.templateId === ROUBLES_TPL)!;

    expect(firHose).toMatchObject({ needed: 2, inStash: 1, shortage: 1 });
    expect(nonFirHose).toMatchObject({ needed: 2, inStash: 2, shortage: 0 });
    expect(nonFirHose.sources[0].canUpgradeNow).toBe(true);
    expect(roubles).toMatchObject({
      isCurrency: true,
      needed: 50000,
      inStash: 10000,
      shortage: 40000,
    });

    // Non-currency shortages (Bolts, FIR Hose) rank before currency shortage (Roubles), which ranks before 0-shortage items
    expect(list.map((i) => `${i.templateId}:${i.requiresFoundInRaid}`)).toEqual([
      `${BOLTS_TPL}:false`,
      `${HOSE_TPL}:true`,
      `${ROUBLES_TPL}:false`,
      `${HOSE_TPL}:false`,
    ]);
  });

  it("persists dual pins via updatePins/updatePinnedTasks and appStore Hideout pin actions", async () => {
    const storageMap = new Map<string, string>();
    const mockLocalStorage = {
      getItem: (key: string) => storageMap.get(key) ?? null,
      setItem: (key: string, val: string) => {
        storageMap.set(key, val);
      },
      removeItem: (key: string) => {
        storageMap.delete(key);
      },
      clear: () => {
        storageMap.clear();
      },
      key: () => null,
      length: 0,
    };

    const fetchMock = vi.fn(async (_url: string, init?: RequestInit) => {
      const parsedBody = init?.body ? JSON.parse(String(init.body)) : {};
      return new Response(
        JSON.stringify({
          ok: true,
          profileId: parsedBody.profileId ?? "pmc-test",
          pinnedTaskIds: parsedBody.pinnedTaskIds ?? [],
          pinnedHideoutTargets: parsedBody.pinnedHideoutTargets ?? [],
        }),
        { status: 200, headers: { "Content-Type": "application/json" } }
      );
    });

    vi.stubGlobal("window", { localStorage: mockLocalStorage });
    vi.stubGlobal("fetch", fetchMock);

    await updatePins({
      profileId: "pmc-test",
      pinnedHideoutTargets: ["10:2", "5:1"],
    });
    expect(fetchMock).toHaveBeenCalledTimes(1);
    const [, firstInit] = fetchMock.mock.calls[0];
    expect(JSON.parse(String(firstInit?.body))).toEqual({
      profileId: "pmc-test",
      pinnedHideoutTargets: ["10:2", "5:1"],
    });

    await updatePinnedTasks(["q-1"], "pmc-test", ["10:2"]);
    expect(fetchMock).toHaveBeenCalledTimes(2);
    const [, secondInit] = fetchMock.mock.calls[1];
    expect(JSON.parse(String(secondInit?.body))).toEqual({
      profileId: "pmc-test",
      pinnedTaskIds: ["q-1"],
      pinnedHideoutTargets: ["10:2"],
    });

    // Hideout pin mutations are intentionally a no-op before a PMC profile is hydrated
    appStore.applyTestState({
      selectedProfileId: "",
      activeProfile: null,
      pinnedHideoutTargets: new Set<string>(),
    });
    appStore.togglePinHideout(10, 2);
    expect(appStore.getState().pinnedHideoutTargets.has("10:2")).toBe(false);

    // Seed an active PMC profile and exercise appStore dual pin methods
    appStore.applyTestState({
      selectedProfileId: "pmc-test",
      activeProfile: {
        profileId: "pmc-test",
        nickname: "Tester",
        side: "Usec",
        level: 10,
        experience: 1000,
      },
    });
    appStore.clearPinnedHideoutTargets();
    appStore.togglePinHideout(10, 2);
    expect(appStore.getState().pinnedHideoutTargets.has("10:2")).toBe(true);

    appStore.pinHideoutTargets(["5:1", "10:2", "invalid", "-1:1", "0:1"]);
    expect(Array.from(appStore.getState().pinnedHideoutTargets)).toEqual(["10:2", "5:1", "0:1"]);

    appStore.togglePinHideout(10, 2);
    expect(Array.from(appStore.getState().pinnedHideoutTargets)).toEqual(["5:1", "0:1"]);

    appStore.clearPinnedHideoutTargets();
    expect(appStore.getState().pinnedHideoutTargets.size).toBe(0);
    appStore.applyTestState({
      selectedProfileId: "",
      activeProfile: null,
    });
  });

  it("aggregates multi-TPL stash stacks in evaluateGroupKeepVerdict even when first TPL is missing", () => {
    const medTplMissing = "tpl-med-ifak";
    const medTplOwned = "tpl-med-afak";
    const medTplEmpty = "tpl-med-ai2";

    const qMeds = makeTask("q-meds-group", "Field Medicine", THERAPIST_ID, [
      {
        objectiveId: "o-meds",
        conditionId: "c-meds",
        rootConditionId: "c-meds",
        taskId: "q-meds-group",
        map: null,
        taskType: "HandoverItem",
        targetTaskId: null,
        conditionText: "Hand over 3 FIR medkits",
        requiredCount: 3,
        requiredItems: [
          {
            targetItemTpls: [medTplMissing, medTplOwned, medTplEmpty],
            targetItemLabels: ["IFAK", "AFAK", "AI-2"],
            quantity: 3,
            foundInRaid: true,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);

    const index = makeTestIndex([qMeds]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-meds-group",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    // First TPL (IFAK) has 0 in stash, second TPL (AFAK) has 2 non-FIR in stash
    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: medTplOwned, count: 2, foundInRaid: false },
    ];

    const allocation = buildItemAllocations(index, statusMaps, stash, null);
    expect(allocation.groups).toHaveLength(1);
    const group = allocation.groups[0];
    expect(group.inStashTotal).toBe(2);
    expect(group.inStashFir).toBe(0);

    const verdict = evaluateGroupKeepVerdict(group, allocation, stash);
    expect(verdict.inStashTotal).toBe(2);
    expect(verdict.inStashFir).toBe(0);
    expect(verdict.inStashNonFir).toBe(2);
    expect(verdict.firNeeded).toBe(3);
    expect(verdict.nonFirNeeded).toBe(0);
    expect(verdict.surplusNonFir).toBe(2);
    expect(verdict.surplusTotal).toBe(2);
    expect(verdict.verdict).toBe("surplus");
  });

  it("includes pinnedCraftIds in buildGlobalPinnedLootList without double-counting reusable tools", () => {
    const index = makeTestIndex([]);
    const statusMaps = buildLiveStatusMaps([]);
    const hideout: HideoutProgressResponseDto = {
      apiVersion: "1.0.0",
      hideoutVersion: "hv-pinned-craft",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      profile: { profileId: "p1", nickname: "Nyx", side: "Usec", level: 15 },
      areas: [
        {
          type: 7,
          name: "Medstation",
          currentLevel: 2,
          maxLevel: 3,
          progress01: 0.66,
          isConstructing: false,
          currentStageDescription: "",
          nextStage: null,
          upcomingStages: [],
        },
        {
          type: 10,
          name: "Workbench",
          currentLevel: 2,
          maxLevel: 3,
          progress01: 0.66,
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
          endProductTpl: SALEWA_TPL,
          endProductLabel: "Salewa",
          count: 1,
          productionTimeSeconds: 600,
          requiredTaskIds: [],
          ingredients: [
            {
              templateId: WIRES_TPL,
              label: "Wires",
              count: 2,
              isTool: false,
              requiresFoundInRaid: false,
              inStashCount: 1,
            },
            {
              templateId: TOOL_TPL,
              label: "Multitool",
              count: 1,
              isTool: true,
              requiresFoundInRaid: false,
              inStashCount: 0,
            },
          ],
        },
        {
          recipeId: "craft-gasan",
          areaType: 10,
          areaName: "Workbench",
          requiredAreaLevel: 1,
          endProductTpl: GASAN_TPL,
          endProductLabel: "Gas analyzer",
          count: 1,
          productionTimeSeconds: 900,
          requiredTaskIds: [],
          ingredients: [
            {
              templateId: WIRES_TPL,
              label: "Wires",
              count: 3,
              isTool: false,
              requiresFoundInRaid: false,
              inStashCount: 1,
            },
            {
              templateId: TOOL_TPL,
              label: "Multitool",
              count: 1,
              isTool: true,
              requiresFoundInRaid: false,
              inStashCount: 0,
            },
          ],
        },
      ],
    };

    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: WIRES_TPL, count: 1, foundInRaid: false },
    ];

    const list = buildGlobalPinnedLootList(
      index,
      statusMaps,
      stash,
      hideout,
      new Set(),
      new Set(),
      [],
      new Set(["craft-salewa", "craft-gasan"])
    );

    // Consumable Wires sums across both crafts (2 + 3 = 5, 1 in stash -> shortage 4)
    const wires = list.find((i) => i.templateId === WIRES_TPL)!;
    expect(wires).toBeDefined();
    expect(wires.needed).toBe(5);
    expect(wires.inStash).toBe(1);
    expect(wires.shortage).toBe(4);
    expect(wires.sources.map((s) => `${s.kind}:${s.id}`)).toEqual([
      "craft:craft-gasan",
      "craft:craft-salewa",
    ]);

    // Reusable Multitool takes max(1, 1) = 1 instead of double-counting to 2!
    const tool = list.find((i) => i.templateId === TOOL_TPL)!;
    expect(tool).toBeDefined();
    expect(tool.needed).toBe(1);
    expect(tool.inStash).toBe(0);
    expect(tool.shortage).toBe(1);
    expect(tool.sources.every((s) => s.kind === "craft" && s.isTool === true)).toBe(true);
  });

  it("summarizes active, ready-to-collect, pinned, and shortage-solving crafts in buildDashboardCraftingAvailability", () => {
    const qNeed = makeTask("q-need-salewa", "Shortage", THERAPIST_ID, [
      {
        objectiveId: "o-sal",
        conditionId: "c-sal",
        rootConditionId: "c-sal",
        taskId: "q-need-salewa",
        map: null,
        taskType: "HandoverItem",
        targetTaskId: null,
        conditionText: "Hand over 2 FIR Salewas",
        requiredCount: 2,
        requiredItems: [
          {
            targetItemTpls: [SALEWA_TPL],
            targetItemLabels: ["Salewa"],
            quantity: 2,
            foundInRaid: true,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);

    const index = makeTestIndex([qNeed]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-need-salewa",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const hideout: HideoutProgressResponseDto = {
      apiVersion: "1.0.0",
      hideoutVersion: "hv-dash-craft",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      profile: { profileId: "p1", nickname: "Nyx", side: "Usec", level: 15 },
      areas: [
        {
          type: 7,
          name: "Medstation",
          currentLevel: 2,
          maxLevel: 3,
          progress01: 0.66,
          isConstructing: false,
          currentStageDescription: "",
          nextStage: null,
          upcomingStages: [],
        },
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
      activeCrafts: [
        {
          recipeId: "active-ready",
          areaType: 7,
          areaName: "Medstation",
          endProductTpl: SALEWA_TPL,
          productLabel: "Salewa",
          count: 1,
          startTimestampUnix: 1000,
          productionTimeSeconds: 600,
          completeTimeUnix: 1600,
          isReadyToCollect: false,
          isContinuous: false,
          isScavCase: false,
          isCultistCircle: false,
        },
        {
          recipeId: "active-running",
          areaType: 10,
          areaName: "Workbench",
          endProductTpl: WIRES_TPL,
          productLabel: "Wires",
          count: 8,
          startTimestampUnix: 1500,
          productionTimeSeconds: 1800,
          completeTimeUnix: 3300,
          isReadyToCollect: false,
          isContinuous: false,
          isScavCase: false,
          isCultistCircle: false,
        },
      ],
      craftRecipes: [
        {
          recipeId: "craft-salewa-need",
          areaType: 7,
          areaName: "Medstation",
          requiredAreaLevel: 1,
          endProductTpl: SALEWA_TPL,
          endProductLabel: "Salewa",
          count: 1,
          productionTimeSeconds: 600,
          requiredTaskIds: [],
          ingredients: [
            {
              templateId: BOLTS_TPL,
              label: "Bolts",
              count: 1,
              isTool: false,
              requiresFoundInRaid: false,
              inStashCount: 2,
            },
          ],
        },
        {
          recipeId: "craft-pinned-gasan",
          areaType: 10,
          areaName: "Workbench",
          requiredAreaLevel: 2,
          endProductTpl: GASAN_TPL,
          endProductLabel: "Gas analyzer",
          count: 1,
          productionTimeSeconds: 1200,
          requiredTaskIds: [],
          ingredients: [
            {
              templateId: WIRES_TPL,
              label: "Wires",
              count: 2,
              isTool: false,
              requiresFoundInRaid: false,
              inStashCount: 0,
            },
          ],
        },
      ],
    };

    const availability = buildDashboardCraftingAvailability({
      hideoutProgress: hideout,
      taskIndex: index,
      statusMaps,
      inventoryStacks: [{ templateId: BOLTS_TPL, count: 2, foundInRaid: false }],
      pinnedCraftIds: new Set(["craft-pinned-gasan", "active-running"]),
      nowUnix: 2000,
    });

    expect(availability.readyToCollectCount).toBe(1);
    expect(availability.inProgressCount).toBe(1);
    expect(availability.activeCrafts[0]).toMatchObject({
      recipeId: "active-ready",
      isReadyToCollect: true,
    });
    expect(availability.activeCrafts[1]).toMatchObject({
      recipeId: "active-running",
      isReadyToCollect: false,
      isPinned: true,
    });

    expect(availability.pinnedCount).toBe(1);
    expect(availability.pinnedCrafts[0]).toMatchObject({
      recipeId: "craft-pinned-gasan",
      stationUnlocked: false,
      stationLocked: true,
      missingIngredientCount: 1,
    });

    expect(availability.craftableForNeedsCount).toBe(1);
    expect(availability.readyForNeeds).toHaveLength(1);
    expect(availability.readyForNeeds[0]).toMatchObject({
      recipeId: "craft-salewa-need",
      canCraftNow: true,
      shortageCount: 2,
      neededForTaskIds: ["q-need-salewa"],
    });
  });

  it("accounts for FIR-to-non-FIR overflow, equipped deduction order, and FIR shortfalls in keep verdicts", () => {
    // 1. 0 FIR needed + 2 non-FIR needed, stash holds 3 FIR + 0 non-FIR -> 2 FIR cover non-FIR, only 1 FIR surplus!
    const qNonFir = makeTask("q-nonfir-hose", "Hose Delivery", THERAPIST_ID, [
      {
        objectiveId: "o-nfh",
        conditionId: "c-nfh",
        rootConditionId: "c-nfh",
        taskId: "q-nonfir-hose",
        map: null,
        taskType: "HandoverItem",
        targetTaskId: null,
        conditionText: "Hand over 2 hoses",
        requiredCount: 2,
        requiredItems: [
          {
            targetItemTpls: [HOSE_TPL],
            targetItemLabels: ["Corrugated hose"],
            quantity: 2,
            foundInRaid: false,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);
    const idx1 = makeTestIndex([qNonFir]);
    const sm1 = buildLiveStatusMaps([
      {
        taskId: "q-nonfir-hose",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const firOnlyStash: RequiredItemInventoryStackDto[] = [
      { templateId: HOSE_TPL, count: 3, foundInRaid: true },
    ];
    const alloc1 = buildItemAllocations(idx1, sm1, firOnlyStash, null);
    const v1 = evaluateItemKeepVerdict(HOSE_TPL, alloc1, firOnlyStash);
    expect(v1.verdict).toBe("surplus");
    expect(v1.surplusFir).toBe(1);
    expect(v1.surplusNonFir).toBe(0);
    expect(v1.surplusTotal).toBe(1);

    // 2. 1 non-FIR needed, stash has 1 FIR + 1 non-FIR (with 1 equipped) -> non-FIR used for non-FIR need,
    //    equippedProtected deducts the remaining 1 raw FIR surplus -> verdict keep, surplusFir === 0
    const qNeedOne = makeTask("q-need-one", "Need 1 Hose", THERAPIST_ID, [
      {
        objectiveId: "o-n1",
        conditionId: "c-n1",
        rootConditionId: "c-n1",
        taskId: "q-need-one",
        map: null,
        taskType: "HandoverItem",
        targetTaskId: null,
        conditionText: "Hand over 1 hose",
        requiredCount: 1,
        requiredItems: [
          {
            targetItemTpls: [HOSE_TPL],
            targetItemLabels: ["Corrugated hose"],
            quantity: 1,
            foundInRaid: false,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);
    const idx2 = makeTestIndex([qNeedOne]);
    const sm2 = buildLiveStatusMaps([
      {
        taskId: "q-need-one",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const mixedEquippedStash: RequiredItemInventoryStackDto[] = [
      { templateId: HOSE_TPL, count: 1, foundInRaid: true },
      { templateId: HOSE_TPL, count: 1, foundInRaid: false, equippedCount: 1 },
    ];
    const alloc2 = buildItemAllocations(idx2, sm2, mixedEquippedStash, null);
    const v2 = evaluateItemKeepVerdict(HOSE_TPL, alloc2, mixedEquippedStash);
    expect(v2.verdict).toBe("keep");
    expect(v2.equippedProtected).toBe(1);
    expect(v2.surplusFir).toBe(0);
    expect(v2.surplusNonFir).toBe(0);
    expect(v2.surplusTotal).toBe(0);
  });

  it("handles tool+consumable overlap with Math.max, active-craft tool credit, and AvailableAfter vs Failed pinned tasks", () => {
    const qTimeGated = makeTask("q-timegated", "Time-Gated Future", MECHANIC_ID, [
      {
        objectiveId: "o-tg",
        conditionId: "c-tg",
        rootConditionId: "c-tg",
        taskId: "q-timegated",
        map: null,
        taskType: "HandoverItem",
        targetTaskId: null,
        conditionText: "Hand over 2 Wires",
        requiredCount: 2,
        requiredItems: [
          {
            targetItemTpls: [WIRES_TPL],
            targetItemLabels: ["Wires"],
            quantity: 2,
            foundInRaid: false,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);
    const qFailed = makeTask("q-failed-pin", "Failed Task", MECHANIC_ID, [
      {
        objectiveId: "o-fp",
        conditionId: "c-fp",
        rootConditionId: "c-fp",
        taskId: "q-failed-pin",
        map: null,
        taskType: "HandoverItem",
        targetTaskId: null,
        conditionText: "Hand over 4 Gas Analyzers",
        requiredCount: 4,
        requiredItems: [
          {
            targetItemTpls: [GASAN_TPL],
            targetItemLabels: ["Gas analyzer"],
            quantity: 4,
            foundInRaid: false,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ]);

    const index = makeTestIndex([qTimeGated, qFailed]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-timegated",
        status: TaskStatus.AvailableAfter,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-failed-pin",
        status: TaskStatus.Fail,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const hideout: HideoutProgressResponseDto = {
      apiVersion: "1.0.0",
      hideoutVersion: "hv-tool-credit",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      profile: { profileId: "p1", nickname: "Nyx", side: "Usec", level: 15 },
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
          upcomingStages: [
            {
              level: 2,
              description: "",
              requirements: [
                {
                  kind: "Item",
                  display: "Multitool",
                  required: 1, // Consumable hideout upgrade also uses TOOL_TPL!
                  current: 0,
                  isMet: false,
                  requiresFoundInRaid: false,
                  templateId: TOOL_TPL,
                },
              ],
            },
          ],
        },
      ],
      craftRecipes: [
        {
          recipeId: "craft-with-active-tool",
          areaType: 10,
          areaName: "Workbench",
          requiredAreaLevel: 1,
          endProductTpl: BOLTS_TPL,
          endProductLabel: "Bolts",
          count: 2,
          productionTimeSeconds: 600,
          requiredTaskIds: [],
          ingredients: [
            {
              templateId: TOOL_TPL,
              label: "Multitool",
              count: 1,
              isTool: true,
              requiresFoundInRaid: false,
              inStashCount: 0,
              inActiveCraftCount: 1, // Tool currently sitting inside active craft!
            },
          ],
        },
      ],
    };

    const list = buildGlobalPinnedLootList(
      index,
      statusMaps,
      [], // TOOL_TPL absent from stash inventoryStacks because it is inside the active craft
      hideout,
      new Set(["q-timegated", "q-failed-pin"]),
      new Set(["10:2"]),
      [],
      new Set(["craft-with-active-tool"])
    );

    // Failed pinned task is excluded
    expect(list.some((i) => i.templateId === GASAN_TPL)).toBe(false);
    // AvailableAfter pinned task is included
    expect(list.find((i) => i.templateId === WIRES_TPL)).toMatchObject({
      needed: 2,
      shortage: 2,
    });
    // Multitool: max(1 tool, 1 consumable) = 1 needed, credited 1 from inActiveCraftCount -> shortage 0!
    const tool = list.find((i) => i.templateId === TOOL_TPL)!;
    expect(tool).toBeDefined();
    expect(tool.needed).toBe(1);
    expect(tool.inStash).toBe(1);
    expect(tool.shortage).toBe(0);
  });

  it("matches evaluateItemKeepVerdict and evaluateGroupKeepVerdict with two-stage reservation projections across AnyOf, FIR, qualifiers, equipped, raid gear, and zero-demand items", () => {
    const TPL_IFAK = "590c678286f77426c9660122";
    const TPL_DOGTAG = "59f32c3b86f77472a31742f0";
    const TPL_GEAR = "5b432b965acfc47a8774094e";
    const TPL_UNUSED = "unused_junk_tpl";

    const tAnyOf = makeSharedTask({
      taskId: "t-meds-anyof",
      title: "Med Choice",
      objectives: [
        makeHandoverObjective(
          "t-meds-anyof",
          0,
          [SALEWA_TPL, TPL_IFAK],
          ["Salewa", "IFAK"],
          2,
          true
        ),
      ],
    });
    const tStrictSalewa = makeSharedTask({
      taskId: "t-salewa-only",
      title: "Shortage",
      objectives: [makeHandoverObjective("t-salewa-only", 0, [SALEWA_TPL], ["Salewa"], 1, false)],
    });
    const tDogtag = makeSharedTask({
      taskId: "t-dogtag",
      title: "Punisher Tags",
      objectives: [
        makeObjective({
          objectiveId: "o3",
          conditionId: "c3",
          taskId: "t-dogtag",
          taskType: "HandoverItem",
          conditionText: "Hand over Lv15+ dogtags",
          requiredItems: [
            {
              targetItemTpls: [TPL_DOGTAG],
              targetItemLabels: ["USEC Dogtag"],
              quantity: 1,
              foundInRaid: true,
              targetMatch: "Exact",
              dogtagLevel: 15,
            },
          ],
        }),
      ],
    });
    const tGear = makeSharedTask({
      taskId: "t-gear",
      title: "Setup Gear",
      objectives: [
        makeObjective({
          objectiveId: "o4",
          conditionId: "c4",
          taskId: "t-gear",
          taskType: "Kill",
          conditionText: "Eliminate PMCs wearing Ushanka",
          raidConstraints: {
            equipmentGroups: [[TPL_GEAR]],
            equipmentGroupLabels: [["Ushanka"]],
          },
        }),
      ],
    });

    const { built } = makeSharedTestIndex([tAnyOf, tStrictSalewa, tDogtag, tGear]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "t-meds-anyof",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "t-salewa-only",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      { taskId: "t-dogtag", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      { taskId: "t-gear", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
    ]);
    const inventory: RequiredItemInventoryStackDto[] = [
      { templateId: SALEWA_TPL, count: 2, foundInRaid: true },
      { templateId: SALEWA_TPL, count: 1, foundInRaid: false, equippedCount: 1 },
      { templateId: TPL_IFAK, count: 3, foundInRaid: true },
      { templateId: TPL_DOGTAG, count: 1, foundInRaid: true, dogtagLevel: 20 },
      { templateId: TPL_DOGTAG, count: 2, foundInRaid: true, dogtagLevel: 5 },
      { templateId: TPL_GEAR, count: 2, foundInRaid: false },
      { templateId: TPL_UNUSED, count: 4, foundInRaid: false },
    ];

    const alloc = buildItemAllocations(built, statusMaps, inventory, null);

    for (const hideoutLoaded of [true, false]) {
      const prepared = prepareKeepVerdictReservation(alloc, inventory, { hideoutLoaded });
      for (const tpl of [SALEWA_TPL, TPL_IFAK, TPL_DOGTAG, TPL_GEAR, TPL_UNUSED, "missing_tpl"]) {
        const expected = evaluateItemKeepVerdict(tpl, alloc, inventory, { hideoutLoaded });
        const projected = projectItemKeepVerdict(prepared, tpl);
        const viaSearch = resolveSearchItemKeepVerdict(
          tpl,
          tpl,
          alloc,
          inventory,
          { hideoutLoaded },
          prepared
        );

        expect(projected).toEqual(expected);
        expect(viaSearch).toEqual(expected);
        expect(hasKeepVerdictDemandForTpl(prepared, tpl.toLowerCase())).toBe(
          expected.totalNeeded > 0
        );
        expect(hasKeepVerdictStashForTpl(prepared, tpl.toLowerCase())).toBe(
          expected.inStashTotal > 0
        );
      }

      for (const group of alloc.groups) {
        expect(projectGroupKeepVerdict(prepared, group)).toEqual(
          evaluateGroupKeepVerdict(group, alloc, inventory, { hideoutLoaded })
        );
      }
    }
  });

  it("protects equipped-on-PMC items from sell advice, clamps over-equipped counts, and tracks group equipped totals", () => {
    const armorTpl = "5c0e530286f7747fa1419862";
    const { built: emptyBuilt } = makeSharedTestIndex([]);
    const emptyStatus = buildLiveStatusMaps([]);

    // Single equipped copy (0 task need) -> protected as "keep"
    const singleStacks: RequiredItemInventoryStackDto[] = [
      { templateId: armorTpl, count: 1, foundInRaid: false, equippedCount: 1 },
    ];
    const singleVerdict = evaluateItemKeepVerdict(
      armorTpl,
      buildItemAllocations(emptyBuilt, emptyStatus, singleStacks, null),
      singleStacks
    );
    expect(singleVerdict).toMatchObject({
      surplusTotal: 0,
      surplusFir: 0,
      surplusNonFir: 0,
      equippedTotal: 1,
      equippedProtected: 1,
      verdict: "keep",
    });

    // count=2, equippedCount=1 -> only the 1 unequipped extra is surplus vs 2 safe_to_sell when unequipped
    const twoStacks: RequiredItemInventoryStackDto[] = [
      { templateId: armorTpl, count: 2, foundInRaid: false, equippedCount: 1 },
    ];
    expect(
      evaluateItemKeepVerdict(
        armorTpl,
        buildItemAllocations(emptyBuilt, emptyStatus, twoStacks, null),
        twoStacks
      )
    ).toMatchObject({ inStashTotal: 2, surplusTotal: 1, equippedProtected: 1, verdict: "surplus" });

    const unequippedStacks: RequiredItemInventoryStackDto[] = [
      { templateId: armorTpl, count: 2, foundInRaid: false, equippedCount: 0 },
    ];
    expect(
      evaluateItemKeepVerdict(
        armorTpl,
        buildItemAllocations(emptyBuilt, emptyStatus, unequippedStacks, null),
        unequippedStacks
      )
    ).toMatchObject({ surplusTotal: 2, equippedProtected: 0, verdict: "safe_to_sell" });

    // Task demand + equipped non-FIR extra + over-equipped clamping guard
    const qGasan = makeSharedTask({
      taskId: "q-gasan",
      title: "Sanitary Standards",
      traderId: THERAPIST_ID,
      objectives: [makeHandoverObjective("q-gasan", 0, [GASAN_TPL], ["Gas analyzer"], 1, true)],
    });
    const { built } = makeSharedTestIndex([qGasan]);
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-gasan", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
    ]);
    const gasanStacks: RequiredItemInventoryStackDto[] = [
      { templateId: GASAN_TPL, count: 1, foundInRaid: true },
      { templateId: GASAN_TPL, count: 1, foundInRaid: false, equippedCount: 1 },
    ];
    const alloc = buildItemAllocations(built, statusMaps, gasanStacks, null);
    expect(alloc.groups[0]).toMatchObject({ equippedTotal: 1, equippedFir: 0 });
    expect(evaluateGroupKeepVerdict(alloc.groups[0], alloc, gasanStacks)).toMatchObject({
      totalNeeded: 1,
      inStashTotal: 2,
      equippedProtected: 1,
      surplusTotal: 0,
      verdict: "keep",
    });

    const overEquipped: RequiredItemInventoryStackDto[] = [
      { templateId: BOLTS_TPL, count: 1, foundInRaid: false, equippedCount: 4 },
    ];
    expect(evaluateItemKeepVerdict(BOLTS_TPL, alloc, overEquipped)).toMatchObject({
      equippedTotal: 1,
      equippedProtected: 1,
      surplusTotal: 0,
      verdict: "keep",
    });
  });

  it("checks Hideout station availability prerequisites and 0-requirement upgrade chains", () => {
    const unmetReq = (
      kind: string,
      display: string,
      required: number,
      current: number
    ): HideoutRequirementDto => ({
      kind,
      display,
      required,
      current,
      isMet: false,
      requiresFoundInRaid: false,
    });
    const makeNextArea = (
      type: number,
      name: string,
      currentLevel: number,
      requirements: HideoutRequirementDto[] = []
    ): HideoutAreaProgressDto =>
      makeHideoutArea({
        type,
        name,
        currentLevel,
        nextStage: { level: currentLevel + 1, description: "", requirements },
      });

    // Vents Lv.2 is blocked when Skill or TraderLoyalty prerequisites are unmet,
    // and becomes available once non-item prerequisites are met (item shortages do not block it).
    const ventsBlocked = makeNextArea(0, "Vents", 1, [
      unmetReq("skill", "Strength", 2, 0),
      unmetReq("trader", "Mechanic loyalty", 2, 1),
    ]);
    expect(isHideoutNextStageAvailable(ventsBlocked, [ventsBlocked])).toBe(false);

    const ventsReady = makeNextArea(0, "Vents", 1, [
      { ...unmetReq("skill", "Strength", 2, 2), isMet: true },
      { ...unmetReq("trader", "Mechanic loyalty", 2, 2), isMet: true },
      { ...unmetReq("Item", "Wires", 14, 0), templateId: "tpl-wires" },
    ]);
    expect(isHideoutNextStageAvailable(ventsReady, [ventsReady])).toBe(true);

    // Multi-station DAG distance & lookahead filtering:
    // Illumination Lv.3 (dist 1) -> Security Lv.3 (dist 2) -> Generator Lv.3 (dist 3) -> Solar Power Lv.1 (dist 4)
    const illumArea = makeHideoutArea({
      type: 5,
      name: "Illumination",
      currentLevel: 2,
      maxLevel: 3,
      nextStage: {
        level: 3,
        description: "",
        requirements: [{ ...unmetReq("Item", "Lamp", 12, 0), templateId: "tpl-lamp" }],
      },
    });
    const secArea = makeHideoutArea({
      type: 1,
      name: "Security",
      currentLevel: 2,
      maxLevel: 3,
      nextStage: {
        level: 3,
        description: "",
        requirements: [{ ...unmetReq("Area", "Illumination", 3, 2), areaType: 5 }],
      },
    });
    const genArea = makeHideoutArea({
      type: 4,
      name: "Generator",
      currentLevel: 2,
      maxLevel: 3,
      nextStage: {
        level: 3,
        description: "",
        requirements: [{ ...unmetReq("Area", "Security", 3, 2), areaType: 1 }],
      },
    });
    const solarArea = makeHideoutArea({
      type: 18,
      name: "Solar Power",
      currentLevel: 0,
      maxLevel: 1,
      nextStage: {
        level: 1,
        description: "",
        requirements: [{ ...unmetReq("Area", "Generator", 3, 2), areaType: 4 }],
      },
    });
    const medstationSkillBlocked = makeHideoutArea({
      type: 7,
      name: "Medstation",
      currentLevel: 2,
      maxLevel: 3,
      nextStage: {
        level: 3,
        description: "",
        requirements: [unmetReq("Skill", "Vitality Lv.3", 3, 1)],
      },
    });
    const gearRackLlBlocked = makeHideoutArea({
      type: 26,
      name: "Gear Rack",
      currentLevel: 1,
      maxLevel: 3,
      upcomingStages: [
        {
          level: 2,
          description: "",
          requirements: [unmetReq("TraderLoyalty", "Ragman LL3", 3, 2)],
        },
        {
          level: 3,
          description: "",
          requirements: [unmetReq("TraderLoyalty", "Ragman LL4", 4, 2)],
        },
      ],
      nextStage: {
        level: 2,
        description: "",
        requirements: [unmetReq("TraderLoyalty", "Ragman LL3", 3, 2)],
      },
    });
    const dagSnap = makeHideoutSnapshot({
      areas: [illumArea, secArea, genArea, solarArea, medstationSkillBlocked, gearRackLlBlocked],
    });

    expect(computeHideoutStageDistance(5, 3, dagSnap)).toBe(1);
    expect(computeHideoutStageDistance(1, 3, dagSnap)).toBe(2);
    expect(computeHideoutStageDistance(4, 3, dagSnap)).toBe(3);
    expect(computeHideoutStageDistance(18, 1, dagSnap)).toBe(4);
    expect(computeHideoutStageDistance(7, 3, dagSnap)).toBe(2); // Skill gap = 2 -> dist 2
    expect(computeHideoutStageDistance(26, 2, dagSnap)).toBe(2); // 1 LL gap -> dist 2
    expect(computeHideoutStageDistance(26, 3, dagSnap)).toBe(3); // 2 LL gap + prev Lv.2 dist 2 -> dist 3

    const keptLevels = (steps: number) => {
      const filtered = filterHideoutProgressByLookahead(dagSnap, { lookaheadSteps: steps })!;
      return filtered.areas.flatMap((a) => {
        const stages =
          a.upcomingStages && a.upcomingStages.length > 0
            ? a.upcomingStages
            : a.nextStage
              ? [a.nextStage]
              : [];
        return stages.map((s) => `${a.name}:${s.level}`);
      });
    };
    expect(keptLevels(1)).toEqual(["Illumination:3"]);
    expect(keptLevels(2)).toEqual(["Illumination:3", "Security:3", "Medstation:3", "Gear Rack:2"]);
    expect(keptLevels(3)).toEqual([
      "Illumination:3",
      "Security:3",
      "Generator:3",
      "Medstation:3",
      "Gear Rack:2",
      "Gear Rack:3",
    ]);
    expect(keptLevels(4)).toContain("Solar Power:1");

    // Solar Power requires both Generator Lv.3 and Workbench Lv.3 (verify server PascalCase "Area" too)
    const generator = makeNextArea(4, "Generator", 2);
    const workbench = makeNextArea(10, "Workbench", 2);
    const solar = makeNextArea(18, "Solar Power", 0, [
      { ...unmetReq("Area", "Generator", 3, 2), areaType: 4 },
      { ...unmetReq("area", "Workbench", 3, 2), areaType: 10 },
    ]);
    const gen3 = { ...generator, currentLevel: 3 };
    const wb3 = { ...workbench, currentLevel: 3 };
    expect(isHideoutNextStageAvailable(solar, [solar, generator, workbench])).toBe(false);
    expect(isHideoutNextStageAvailable(solar, [solar, gen3, workbench])).toBe(false);
    expect(isHideoutNextStageAvailable(solar, [solar, generator, wb3])).toBe(false);
    expect(isHideoutNextStageAvailable(solar, [solar, gen3, wb3])).toBe(true);

    // Unmet GameVersion or PrestigeLevel requirements block availability
    const prestigeArea = makeNextArea(28, "Prestige Stash", 0, [
      unmetReq("PrestigeLevel", "Prestige level", 1, 0),
    ]);
    expect(isHideoutNextStageAvailable(prestigeArea, [prestigeArea])).toBe(false);

    // buildUnlockedHideoutLootList surfaces only unlocked non-currency items, multi-station first
    const emptyIdx = makeTestIndex([]);
    const emptyStatus = buildLiveStatusMaps([]);
    const starterHideout = makeHideoutSnapshot({
      areas: [
        makeHideoutArea({
          type: 10,
          name: "Workbench",
          currentLevel: 0,
          maxLevel: 3,
          nextStage: {
            level: 1,
            constructionTimeSeconds: 0,
            description: "",
            requirements: [
              {
                kind: "Item",
                display: "Bolts",
                templateId: "57347c5b245977448d35f6e1",
                current: 0,
                required: 2,
                isMet: false,
                requiresFoundInRaid: false,
              },
              {
                kind: "Item",
                display: "Roubles",
                templateId: "5449016a4bdc2d6f028b456f",
                current: 0,
                required: 25000,
                isMet: false,
                requiresFoundInRaid: false,
              },
            ],
          },
          upcomingStages: [
            {
              level: 1,
              constructionTimeSeconds: 0,
              description: "",
              requirements: [
                {
                  kind: "Item",
                  display: "Bolts",
                  templateId: "57347c5b245977448d35f6e1",
                  current: 0,
                  required: 2,
                  isMet: false,
                  requiresFoundInRaid: false,
                },
                {
                  kind: "Item",
                  display: "Roubles",
                  templateId: "5449016a4bdc2d6f028b456f",
                  current: 0,
                  required: 25000,
                  isMet: false,
                  requiresFoundInRaid: false,
                },
              ],
            },
          ],
        }),
        makeHideoutArea({
          type: 6,
          name: "Water Collector",
          currentLevel: 0,
          maxLevel: 3,
          nextStage: {
            level: 1,
            constructionTimeSeconds: 0,
            description: "",
            requirements: [
              {
                kind: "Item",
                display: "Bolts",
                templateId: "57347c5b245977448d35f6e1",
                current: 0,
                required: 5,
                isMet: false,
                requiresFoundInRaid: false,
              },
              {
                kind: "Item",
                display: "Duct tape",
                templateId: "57347c1124597737fb1379e3",
                current: 0,
                required: 3,
                isMet: false,
                requiresFoundInRaid: false,
              },
            ],
          },
          upcomingStages: [
            {
              level: 1,
              constructionTimeSeconds: 0,
              description: "",
              requirements: [
                {
                  kind: "Item",
                  display: "Bolts",
                  templateId: "57347c5b245977448d35f6e1",
                  current: 0,
                  required: 5,
                  isMet: false,
                  requiresFoundInRaid: false,
                },
                {
                  kind: "Item",
                  display: "Duct tape",
                  templateId: "57347c1124597737fb1379e3",
                  current: 0,
                  required: 3,
                  isMet: false,
                  requiresFoundInRaid: false,
                },
              ],
            },
          ],
        }),
        makeHideoutArea({
          type: 4,
          name: "Generator",
          currentLevel: 0,
          maxLevel: 3,
          nextStage: {
            level: 1,
            constructionTimeSeconds: 0,
            description: "",
            requirements: [
              {
                kind: "Area",
                display: "Security Lv.1",
                areaType: 1,
                current: 0,
                required: 1,
                isMet: false,
                requiresFoundInRaid: false,
              },
              {
                kind: "Item",
                display: "Spark plug",
                templateId: "590a3c0a86f774385a33c450",
                current: 0,
                required: 1,
                isMet: false,
                requiresFoundInRaid: false,
              },
            ],
          },
          upcomingStages: [
            {
              level: 1,
              constructionTimeSeconds: 0,
              description: "",
              requirements: [
                {
                  kind: "Area",
                  display: "Security Lv.1",
                  areaType: 1,
                  current: 0,
                  required: 1,
                  isMet: false,
                  requiresFoundInRaid: false,
                },
                {
                  kind: "Item",
                  display: "Spark plug",
                  templateId: "590a3c0a86f774385a33c450",
                  current: 0,
                  required: 1,
                  isMet: false,
                  requiresFoundInRaid: false,
                },
              ],
            },
          ],
        }),
      ],
    });
    const starterLoot = buildUnlockedHideoutLootList(emptyIdx, emptyStatus, [], starterHideout);
    expect(starterLoot.map((i) => i.label)).toEqual(["Bolts", "Duct tape"]);
    expect(starterLoot[0].need).toBe(7);
    expect(starterLoot[0].stationLabels).toEqual(["Water Collector Lv.1", "Workbench Lv.1"]);

    // 0-requirement next stage defaults canUpgradeNow: true when undefined, but respects explicit false
    const chainSnapshot = makeHideoutSnapshot({
      areas: [
        makeHideoutArea({
          type: 20,
          name: "Cultist Circle",
          maxLevel: 1,
          canUpgradeNow: undefined,
          upcomingStages: [
            { level: 1, description: "Free", constructionTimeSeconds: 60, requirements: [] },
          ],
        }),
        makeHideoutArea({
          type: 21,
          name: "Blocked Station",
          maxLevel: 1,
          canUpgradeNow: false,
          upcomingStages: [
            { level: 1, description: "Blocked", constructionTimeSeconds: 60, requirements: [] },
          ],
        }),
      ],
    });
    expect(
      computeHideoutUpgradeChain(20, 1, chainSnapshot, []).stagesToBuild[0].canUpgradeNow
    ).toBe(true);
    expect(
      computeHideoutUpgradeChain(21, 1, chainSnapshot, []).stagesToBuild[0].canUpgradeNow
    ).toBe(false);
  });

  it("reserves positive raidConstraints gear, reserves one AnyOf sibling, clamps hideoutLoaded=false to hideoutPending keep, and honors pinned craft materials", () => {
    const mp153Tpl = "tpl-mp153";
    const scavVestTpl = "tpl-scav-vest";
    const forbiddenNvgTpl = "tpl-gpnvg18";
    const medATpl = "tpl-med-a";
    const medBTpl = "tpl-med-b";
    const matTpl = "tpl-uhmwpe";
    const unusedTpl = "tpl-unused";

    const qSetup = makeSharedTask({
      taskId: "q-setup",
      title: "Setup",
      traderId: TEST_TRADER_IDS.SKIER,
      objectives: [
        makeObjective({
          objectiveId: "o-setup",
          conditionId: "c-setup",
          taskId: "q-setup",
          taskType: "Kills",
          raidConstraints: {
            weaponTpls: [mp153Tpl],
            weaponLabels: ["MP-153"],
            equipmentGroups: [[scavVestTpl]],
            equipmentGroupLabels: [["Scav Vest"]],
            equipmentExclusiveGroups: [[forbiddenNvgTpl]],
            equipmentExclusiveGroupLabels: [["GPNVG-18"]],
          },
        }),
      ],
    });
    const qAnyOf = makeSharedTask({
      taskId: "q-anyof",
      title: "Field Triage",
      traderId: THERAPIST_ID,
      objectives: [
        makeHandoverObjective("q-anyof", 0, [medATpl, medBTpl], ["Med A", "Med B"], 1, false),
      ],
    });

    const { built } = makeSharedTestIndex([qSetup, qAnyOf]);
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-setup", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      { taskId: "q-anyof", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
    ]);
    const stash: RequiredItemInventoryStackDto[] = [
      { templateId: mp153Tpl, count: 1, foundInRaid: false },
      { templateId: scavVestTpl, count: 2, foundInRaid: false },
      { templateId: forbiddenNvgTpl, count: 1, foundInRaid: false },
      { templateId: medATpl, count: 1, foundInRaid: false },
      { templateId: medBTpl, count: 1, foundInRaid: false },
      { templateId: matTpl, count: 1, foundInRaid: false },
      { templateId: unusedTpl, count: 3, foundInRaid: true },
    ];
    const hideout = makeHideoutSnapshot({
      craftRecipes: [
        makeCraftRecipe({
          recipeId: "craft-pinned-mat",
          ingredients: [
            {
              templateId: matTpl,
              label: "UHMWPE",
              count: 2,
              requiresFoundInRaid: false,
              inStashCount: 1,
              isTool: false,
            },
          ],
        }),
      ],
    });
    const pinnedCraftIds = new Set(["craft-pinned-mat"]);

    const alloc = buildItemAllocations(built, statusMaps, stash, hideout, { pinnedCraftIds });

    expect(evaluateItemKeepVerdict(mp153Tpl, alloc, stash)).toMatchObject({
      verdict: "keep",
      totalNeeded: 1,
      surplusTotal: 0,
    });
    expect(evaluateItemKeepVerdict(mp153Tpl, alloc, stash).linkedNames).toContain("Setup");
    expect(evaluateItemKeepVerdict(scavVestTpl, alloc, stash)).toMatchObject({
      verdict: "surplus",
      totalNeeded: 1,
      surplusTotal: 1,
    });
    expect(evaluateItemKeepVerdict(forbiddenNvgTpl, alloc, stash)).toMatchObject({
      verdict: "safe_to_sell",
      totalNeeded: 0,
      surplusTotal: 1,
    });

    // AnyOf {A, B} reserves canonical sibling A and leaves at most 1 sibling sellable
    const vA = evaluateItemKeepVerdict(medATpl, alloc, stash);
    const vB = evaluateItemKeepVerdict(medBTpl, alloc, stash);
    expect(vA).toMatchObject({ verdict: "keep", surplusTotal: 0 });
    expect(vB).toMatchObject({ verdict: "surplus", surplusTotal: 1 });

    // hideoutLoaded: false clamps safe_to_sell to hideoutPending keep
    expect(evaluateItemKeepVerdict(unusedTpl, alloc, stash, { hideoutLoaded: true }).verdict).toBe(
      "safe_to_sell"
    );
    expect(
      evaluateItemKeepVerdict(unusedTpl, alloc, stash, { hideoutLoaded: false })
    ).toMatchObject({
      hideoutPending: true,
      verdict: "keep",
      surplusTotal: 0,
    });
    expect(
      resolveSearchItemKeepVerdict(unusedTpl, "Unused", alloc, stash, { hideoutProgress: null })
    ).toMatchObject({
      hideoutPending: true,
      verdict: "keep",
    });

    // Pinned craft consumable material is keep (not safe_to_sell)
    expect(
      resolveSearchItemKeepVerdict(matTpl, "UHMWPE", alloc, stash, {
        pinnedCraftIds,
        hideoutProgress: hideout,
      })
    ).toMatchObject({ verdict: "keep", totalNeeded: 2 });

    // Unowned AnyOf alternative never attributes surplus copies
    const singleBStash: RequiredItemInventoryStackDto[] = [
      { templateId: medBTpl, count: 5, foundInRaid: false },
    ];
    const singleBAlloc = buildItemAllocations(built, statusMaps, singleBStash, null);
    expect(
      resolveSearchItemKeepVerdict(medATpl, "Med A", singleBAlloc, singleBStash)
    ).toMatchObject({
      inStashTotal: 0,
      surplusTotal: 0,
    });
  });

  it("matches evaluateGroupKeepVerdict for multi-TPL medicine non-FIR surplus and applies conservative multi-group fallback", () => {
    const augmentinTpl = "5d1b3a5d86f774252167ba22";
    const screwNutsTpl = "57347c77245977448d35f6e2";

    const qMeds = makeSharedTask({
      taskId: "q-meds",
      title: "Medicine Supply",
      traderId: THERAPIST_ID,
      objectives: [
        makeHandoverObjective(
          "q-meds",
          0,
          [augmentinTpl, SALEWA_TPL],
          ["Augmentin", "Salewa"],
          3,
          true
        ),
      ],
    });
    const qBolts = makeSharedTask({
      taskId: "q-bolts",
      title: "Need Bolts",
      traderId: MECHANIC_ID,
      objectives: [makeHandoverObjective("q-bolts", 0, [BOLTS_TPL], ["Bolts"], 4, true)],
    });
    const qBundle = makeSharedTask({
      taskId: "q-bundle",
      title: "Hardware Bundle",
      traderId: MECHANIC_ID,
      objectives: [
        makeHandoverObjective(
          "q-bundle",
          0,
          [BOLTS_TPL, screwNutsTpl],
          ["Bolts", "Screw nuts"],
          1,
          false
        ),
      ],
    });

    const { built } = makeSharedTestIndex([qMeds, qBolts, qBundle]);
    const statusMaps = buildLiveStatusMaps([
      { taskId: "q-meds", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      { taskId: "q-bolts", status: TaskStatus.Started, completedConditionIds: [], objectives: [] },
      { taskId: "q-bundle", status: TaskStatus.Locked, completedConditionIds: [], objectives: [] },
    ]);
    const stacks: RequiredItemInventoryStackDto[] = [
      { templateId: augmentinTpl, count: 2, foundInRaid: false },
      { templateId: BOLTS_TPL, count: 2, foundInRaid: true },
      { templateId: screwNutsTpl, count: 6, foundInRaid: false },
    ];
    const alloc = buildItemAllocations(built, statusMaps, stacks, null);

    const medGroup = alloc.itemGroups.find((g) => g.targetItemTpls.includes(augmentinTpl))!;
    const groupVerdict = evaluateGroupKeepVerdict(medGroup, alloc, stacks);
    const searchVerdict = resolveSearchItemKeepVerdict(augmentinTpl, "Augmentin", alloc, stacks);
    expect(groupVerdict.verdict).toBe("surplus");
    expect(searchVerdict).toEqual(groupVerdict);
    expect(searchVerdict).toMatchObject({
      totalNeeded: 3,
      firNeeded: 3,
      inStashNonFir: 2,
      surplusTotal: 2,
    });

    // Multi-group conservative fallback: Bolts is keep (5 needed > 2 stash)
    expect(resolveSearchItemKeepVerdict(BOLTS_TPL, "Bolts", alloc, stacks)).toMatchObject({
      verdict: "keep",
      surplusTotal: 0,
    });
  });

  it("subtracts inActiveCraftCount for busy tools, unlocks quest-start schemes (isLocked && isUnlocked), and surfaces active/ready/shortage crafts in dashboard availability", () => {
    const qStart = makeSharedTask({
      taskId: "q-getting-acquainted",
      title: "Getting Acquainted",
      traderId: MECHANIC_ID,
    });
    const qShortage = makeSharedTask({
      taskId: "q-need-wires",
      title: "Need Wires",
      traderId: MECHANIC_ID,
      objectives: [makeHandoverObjective("q-need-wires", 0, [WIRES_TPL], ["Wires"], 2, true)],
    });
    const { built } = makeSharedTestIndex([qStart, qShortage]);
    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-getting-acquainted",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-need-wires",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const busyToolRecipe: HideoutCraftRecipeDto = makeCraftRecipe({
      recipeId: "craft-busy",
      endProductTpl: "tpl-out-busy",
      ingredients: [
        {
          templateId: TOOL_TPL,
          label: "Multitool",
          count: 1,
          requiresFoundInRaid: false,
          inStashCount: 1,
          inActiveCraftCount: 1,
          isTool: true,
        },
      ],
    });
    const questStartRecipe: HideoutCraftRecipeDto = makeCraftRecipe({
      recipeId: "craft-quest-start",
      areaType: 11,
      areaName: "Intelligence Center",
      requiredAreaLevel: 2,
      requiredTaskIds: ["q-getting-acquainted"],
      isLocked: true,
      isUnlocked: true,
      ingredients: [
        {
          templateId: BOLTS_TPL,
          label: "Bolts",
          count: 1,
          requiresFoundInRaid: false,
          inStashCount: 1,
          isTool: false,
        },
      ],
    });
    const lockedRecipe: HideoutCraftRecipeDto = {
      ...questStartRecipe,
      recipeId: "craft-locked",
      isUnlocked: false,
    };
    const shortageRecipe: HideoutCraftRecipeDto = makeCraftRecipe({
      recipeId: "craft-shortage-wires",
      areaType: 10,
      requiredAreaLevel: 1,
      endProductTpl: WIRES_TPL,
      endProductLabel: "Wires",
      count: 2,
      ingredients: [
        {
          templateId: BOLTS_TPL,
          label: "Bolts",
          count: 1,
          requiresFoundInRaid: false,
          inStashCount: 5,
          isTool: false,
        },
      ],
    });

    expect(getAvailableCraftIngredientCount(busyToolRecipe.ingredients[0])).toBe(0);
    const areaLevels = new Map<number, number>([
      [10, 1],
      [11, 2],
    ]);

    expect(evaluateCraftReadiness(busyToolRecipe, areaLevels, built, statusMaps)).toMatchObject({
      canCraftNow: false,
      hasBusyToolBlock: true,
      ingredientsReadyCount: 0,
    });
    expect(evaluateCraftReadiness(questStartRecipe, areaLevels, built, statusMaps)).toMatchObject({
      taskUnlocked: true,
      isLocked: false,
      missingTaskIds: [],
      canCraftNow: true,
    });
    expect(evaluateCraftReadiness(lockedRecipe, areaLevels, built, statusMaps)).toMatchObject({
      taskUnlocked: false,
      canCraftNow: false,
    });

    const nowUnix = 1_700_000_000;
    const hideout = makeHideoutSnapshot({
      areas: [makeHideoutArea({ type: 10, name: "Workbench", currentLevel: 1 })],
      craftRecipes: [busyToolRecipe, shortageRecipe],
      activeCrafts: [
        {
          recipeId: "active-1",
          areaType: 10,
          areaName: "Workbench",
          endProductTpl: "tpl-a",
          productLabel: "In Progress Item",
          count: 1,
          startTimestampUnix: nowUnix - 600,
          productionTimeSeconds: 1800,
          completeTimeUnix: nowUnix + 1200,
          isReadyToCollect: false,
          isContinuous: false,
          isScavCase: false,
          isCultistCircle: false,
        },
        {
          recipeId: "ready-1",
          areaType: 10,
          areaName: "Workbench",
          endProductTpl: "tpl-b",
          productLabel: "Ready Item",
          count: 1,
          startTimestampUnix: nowUnix - 2000,
          productionTimeSeconds: 1200,
          completeTimeUnix: nowUnix - 800,
          isReadyToCollect: true,
          isContinuous: false,
          isScavCase: false,
          isCultistCircle: false,
        },
      ],
    });

    const suggestions = findCraftSuggestionsForTpls(["tpl-out-busy"], hideout, built, statusMaps);
    expect(suggestions).toHaveLength(1);
    expect(suggestions[0]).toMatchObject({ canCraftNow: false, hasBusyToolBlock: true });

    const avail = buildDashboardCraftingAvailability({
      hideoutProgress: hideout,
      taskIndex: built,
      statusMaps,
      inventoryStacks: [{ templateId: BOLTS_TPL, count: 5, foundInRaid: false }],
      nowUnix,
    });
    expect(avail.inProgressCount).toBe(1);
    expect(avail.readyToCollectCount).toBe(1);
    expect(
      avail.readyForNeeds.find((r) => r.recipeId === "craft-shortage-wires")?.shortageCount
    ).toBeGreaterThan(0);
  });
});
