import { afterEach, describe, expect, it, vi } from "vitest";
import { updatePinnedTasks, updatePins } from "../api/client";
import {
  buildDashboardCraftingAvailability,
  buildGlobalPinnedLootList,
  computeHideoutUpgradeChain,
  evaluateGroupKeepVerdict,
  evaluateItemKeepVerdict,
  findCraftSuggestionsForItem,
  makeHideoutPinKey,
  parseHideoutPinKey,
} from "../domain/hideoutIntel";
import { buildItemAllocations } from "../domain/itemAllocation";
import { buildLiveStatusMaps, buildTaskIndex } from "../domain/taskIndex";
import { appStore } from "../state/store";
import type {
  HideoutProgressResponseDto,
  RaidBoardMetaDto,
  RepeatableTaskDto,
  RequiredItemInventoryStackDto,
  TaskBranchDto,
  TaskTreeIndexResponseDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";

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

    // F-45: Hideout pin mutations are intentionally a no-op before a PMC profile is hydrated
    (appStore as unknown as { setState: (p: unknown) => void }).setState({
      selectedProfileId: "",
      activeProfile: null,
      pinnedHideoutTargets: new Set<string>(),
    });
    appStore.togglePinHideout(10, 2);
    expect(appStore.getState().pinnedHideoutTargets.has("10:2")).toBe(false);

    // Seed an active PMC profile and exercise appStore dual pin methods
    (appStore as unknown as { setState: (p: unknown) => void }).setState({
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
    (appStore as unknown as { setState: (p: unknown) => void }).setState({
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
});
