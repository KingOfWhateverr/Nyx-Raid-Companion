import { afterEach, describe, expect, it, vi } from "vitest";
import { updatePinnedQuests, updatePins } from "../api/client";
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
import { buildLiveStatusMaps, buildQuestIndex } from "../domain/questIndex";
import { appStore } from "../state/store";
import type {
  HideoutProgressResponseDto,
  QuestBoardMetaDto,
  QuestBranchDto,
  QuestTreeIndexResponseDto,
  RepeatableQuestDto,
  RequiredItemInventoryStackDto,
} from "../types/api";
import { ObjectiveProgressState, QuestStatus } from "../types/api";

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

function makeQuest(
  questId: string,
  title: string,
  traderId: string,
  objectives: QuestBranchDto["objectives"]
): QuestBranchDto {
  return {
    questId,
    questName: title,
    title,
    traderId,
    minLevel: 1,
    requiredSide: "Pmc",
    prerequisiteQuestIds: [],
    startRequirements: [],
    rewards: [],
    startingItems: [],
    failRewards: [],
    completionState: "Unknown",
    acceptDelaySecondsMin: null,
    acceptDelaySecondsMax: null,
    leadsTo: [],
    unlockedBy: [],
    linkedOtherTraderQuests: [],
    objectives,
    failConditions: [],
    failRules: [],
  };
}

function makeTestIndex(quests: QuestBranchDto[]) {
  const meta: QuestBoardMetaDto = {
    modVersion: "4.1.0",
    indexVersion: "hideout-intel-1",
    indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
    collectorQuestId: "collector",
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
  const tree: QuestTreeIndexResponseDto = {
    apiVersion: "1.0.0",
    indexVersion: "hideout-intel-1",
    generatedAtUtc: "2026-01-01T00:00:00Z",
    buildDurationMs: 1,
    stats: {
      traderCount: 2,
      questCount: quests.length,
      leafCount: quests.length,
      unresolvedLeafCount: 0,
    },
    traders: [
      {
        traderId: THERAPIST_ID,
        name: "Therapist",
        quests: quests.filter((q) => q.traderId === THERAPIST_ID),
      },
      {
        traderId: MECHANIC_ID,
        name: "Mechanic",
        quests: quests.filter((q) => q.traderId === MECHANIC_ID),
      },
    ],
  };
  return buildQuestIndex(tree, meta);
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

    // Same TPL split cleanly into FIR (owned=1, shortage=1) vs non-FIR (owned=3, shortage=0)
    const firHose = chain.items.find((i) => i.templateId === HOSE_TPL && i.requiresFoundInRaid)!;
    const nonFirHose = chain.items.find(
      (i) => i.templateId === HOSE_TPL && !i.requiresFoundInRaid
    )!;
    expect(firHose).toMatchObject({ needed: 2, owned: 1, shortage: 1 });
    expect(nonFirHose).toMatchObject({ needed: 1, owned: 3, shortage: 0 });

    // No-op paths: already built, unknown station, null hideout
    expect(computeHideoutUpgradeChain(2, 0, hideout, stash).stagesToBuild).toEqual([]);
    expect(computeHideoutUpgradeChain(999, 1, hideout, stash).stagesToBuild).toEqual([]);
    expect(computeHideoutUpgradeChain(3, 1, null, stash).totalConstructionTimeSeconds).toBe(0);
  });

  it("evaluates item keep/surplus/safe_to_sell verdicts accurately across quest and hideout needs", () => {
    const qGas = makeQuest("q-gasan", "Sanitary Standards", THERAPIST_ID, [
      {
        objectiveId: "o-gasan",
        conditionId: "c-gasan",
        rootConditionId: "c-gasan",
        questId: "q-gasan",
        map: null,
        questType: "HandoverItem",
        targetQuestId: null,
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
        questId: "q-gasan",
        status: QuestStatus.Started,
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
    expect(surplusVerdict.questNeeded).toBe(2);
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
    expect(keepVerdict.surplusNonFir).toBe(1); // 2 non-FIR > 1 nonFirNeeded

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

    // Safe to sell when all commitments have remainingNeeded === 0 (quest already completed)
    const completedStatusMaps = buildLiveStatusMaps([
      {
        questId: "q-gasan",
        status: QuestStatus.Success,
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

  it("finds and ranks craft suggestions with station, quest unlock, and ingredient readiness", () => {
    const qUnlock = makeQuest("q-unlock-craft", "Signal - Part 3", MECHANIC_ID, []);
    const index = makeTestIndex([qUnlock]);
    const statusMaps = buildLiveStatusMaps([
      {
        questId: "q-unlock-craft",
        status: QuestStatus.Started,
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
          requiredQuestIds: ["q-unlock-craft"],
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
          requiredQuestIds: [],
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
    expect(suggestions[0].questUnlocked).toBe(true);
    expect(suggestions[0].canCraftNow).toBe(true);
    expect(suggestions[0].ingredientsReadyCount).toBe(1);
    expect(suggestions[0].ingredientsTotalCount).toBe(1);

    expect(suggestions[1].recipeId).toBe("r-salewa-blocked");
    expect(suggestions[1].stationCurrentLevel).toBe(1);
    expect(suggestions[1].stationReady).toBe(false);
    expect(suggestions[1].questUnlocked).toBe(false);
    expect(suggestions[1].missingQuestTitles).toEqual(["Signal - Part 3"]);
    expect(suggestions[1].canCraftNow).toBe(false);
  });

  it("distinguishes missing ingredients, quest-locked stations, completed quest unlocks, and suggestion ranking", () => {
    const qDone = makeQuest("q-done-unlock", "Completed Unlock", MECHANIC_ID, []);
    const qLocked = makeQuest("q-still-locked", "Wet Job - Part 2", THERAPIST_ID, []);
    const index = makeTestIndex([qDone, qLocked]);
    const statusMaps = buildLiveStatusMaps([
      {
        questId: "q-done-unlock",
        status: QuestStatus.Success,
        completedConditionIds: [],
        objectives: [],
      },
      {
        questId: "q-still-locked",
        status: QuestStatus.AvailableForStart,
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
          recipeId: "r-quest-locked",
          areaType: 7,
          areaName: "Medstation",
          requiredAreaLevel: 1,
          endProductTpl: HOSE_TPL,
          endProductLabel: "Corrugated hose",
          count: 1,
          productionTimeSeconds: 300,
          requiredQuestIds: ["q-still-locked", "q-unknown-id"],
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
          requiredQuestIds: ["q-done-unlock"],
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
          requiredQuestIds: [],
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
      "r-quest-locked",
      "r-needs-level",
    ]);

    expect(ranked[0]).toMatchObject({
      recipeId: "r-missing-ing",
      stationReady: true,
      questUnlocked: true,
      ingredientsReadyCount: 1,
      ingredientsTotalCount: 2,
      canCraftNow: false,
    });
    expect(ranked[1]).toMatchObject({
      recipeId: "r-quest-locked",
      stationReady: true,
      questUnlocked: false,
      missingQuestIds: ["q-still-locked", "q-unknown-id"],
      missingQuestTitles: ["Wet Job - Part 2", "q-unknown-id"],
      ingredientsReadyCount: 1,
      ingredientsTotalCount: 1,
      canCraftNow: false,
    });
    expect(ranked[2]).toMatchObject({
      recipeId: "r-needs-level",
      stationCurrentLevel: 2,
      requiredAreaLevel: 3,
      stationReady: false,
      questUnlocked: true,
      canCraftNow: false,
    });

    // Empty/unmatched tpl returns []
    expect(findCraftSuggestionsForItem("non-existent-tpl", hideout, index, statusMaps)).toEqual([]);
  });

  it("builds a global pinned scavenging checklist combining Hideout stages, quests, and repeatables", () => {
    const qShortage = makeQuest("q-shortage", "Shortage", THERAPIST_ID, [
      {
        objectiveId: "o-find-sal",
        conditionId: "c-find-sal",
        rootConditionId: "c-find-sal",
        questId: "q-shortage",
        map: null,
        questType: "FindItem",
        targetQuestId: null,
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
        questId: "q-shortage",
        map: null,
        questType: "HandoverItem",
        targetQuestId: null,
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

    const qPlant = makeQuest("q-plant", "BP Depot", THERAPIST_ID, [
      {
        objectiveId: "o-marker",
        conditionId: "c-marker",
        rootConditionId: "c-marker",
        questId: "q-plant",
        map: { id: "bigmap", name: "Customs", source: "LocationId" },
        questType: "PlaceBeacon",
        targetQuestId: null,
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
        questId: "q-shortage",
        status: QuestStatus.Started,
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
        questId: "q-plant",
        status: QuestStatus.AvailableForStart,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const repeatables: RepeatableQuestDto[] = [
      {
        questId: "rep-wires",
        category: "Daily",
        traderId: MECHANIC_ID,
        traderName: "Mechanic",
        title: "Daily Wires",
        status: QuestStatus.Started,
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
          requiredQuestIds: [],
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
      "quest:rep-wires",
    ]);

    // Salewa paired Find+Handover: 3 - 1 handed over = 2 needed (Medstation Lv.1 constructing skipped!)
    const salewa = list.find((i) => i.templateId === SALEWA_TPL)!;
    expect(salewa.needed).toBe(2);
    expect(salewa.inStash).toBe(1);
    expect(salewa.shortage).toBe(1);
    expect(salewa.craftSuggestions).toHaveLength(1);

    // Marker from available Customs quest includes mapId: "bigmap"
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

  it("splits FIR vs non-FIR demand for the same item, ignores completed/locked pinned quests, and sorts currencies last", () => {
    const qFirHose = makeQuest("q-fir-hose", "FIR Hose Quest", THERAPIST_ID, [
      {
        objectiveId: "o-hose",
        conditionId: "c-hose",
        rootConditionId: "c-hose",
        questId: "q-fir-hose",
        map: null,
        questType: "HandoverItem",
        targetQuestId: null,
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
    const qDone = makeQuest("q-done-pin", "Done Quest", THERAPIST_ID, [
      {
        objectiveId: "o-done-pin",
        conditionId: "c-done-pin",
        rootConditionId: "c-done-pin",
        questId: "q-done-pin",
        map: null,
        questType: "HandoverItem",
        targetQuestId: null,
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
    const qLocked = makeQuest("q-locked-pin", "Locked Quest", MECHANIC_ID, [
      {
        objectiveId: "o-locked-pin",
        conditionId: "c-locked-pin",
        rootConditionId: "c-locked-pin",
        questId: "q-locked-pin",
        map: null,
        questType: "HandoverItem",
        targetQuestId: null,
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
        questId: "q-fir-hose",
        status: QuestStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        questId: "q-done-pin",
        status: QuestStatus.Success,
        completedConditionIds: ["c-done-pin"],
        objectives: [],
      },
      {
        questId: "q-locked-pin",
        status: QuestStatus.Locked,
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
    // - FIR quest needs 2 FIR -> inStash = 1, shortage = 1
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
      new Set(["Q-FIR-HOSE", "q-done-pin", "q-locked-pin"]), // Mixed-case quest ID
      new Set(["6:1"])
    );

    // Completed & locked pinned quests excluded -> no Wires or Bolts rows
    expect(list.some((i) => i.templateId === WIRES_TPL)).toBe(false);
    expect(list.some((i) => i.templateId === BOLTS_TPL)).toBe(false);

    const firHose = list.find((i) => i.templateId === HOSE_TPL && i.requiresFoundInRaid)!;
    const nonFirHose = list.find((i) => i.templateId === HOSE_TPL && !i.requiresFoundInRaid)!;
    const roubles = list.find((i) => i.templateId === ROUBLES_TPL)!;

    expect(firHose).toMatchObject({ needed: 2, inStash: 1, shortage: 1 });
    expect(nonFirHose).toMatchObject({ needed: 2, inStash: 3, shortage: 0 });
    expect(nonFirHose.sources[0].canUpgradeNow).toBe(true);
    expect(roubles).toMatchObject({
      isCurrency: true,
      needed: 50000,
      inStash: 10000,
      shortage: 40000,
    });

    // Non-currency shortage (FIR Hose) ranks before currency shortage (Roubles), which ranks before 0-shortage items
    expect(list.map((i) => `${i.templateId}:${i.requiresFoundInRaid}`)).toEqual([
      `${HOSE_TPL}:true`,
      `${ROUBLES_TPL}:false`,
      `${HOSE_TPL}:false`,
    ]);
  });

  it("persists dual pins via updatePins/updatePinnedQuests and appStore Hideout pin actions", async () => {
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
          pinnedQuestIds: parsedBody.pinnedQuestIds ?? [],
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

    await updatePinnedQuests(["q-1"], "pmc-test", ["10:2"]);
    expect(fetchMock).toHaveBeenCalledTimes(2);
    const [, secondInit] = fetchMock.mock.calls[1];
    expect(JSON.parse(String(secondInit?.body))).toEqual({
      profileId: "pmc-test",
      pinnedQuestIds: ["q-1"],
      pinnedHideoutTargets: ["10:2"],
    });

    // Exercise appStore dual pin methods
    appStore.clearPinnedHideoutTargets();
    appStore.togglePinHideout(10, 2);
    expect(appStore.getState().pinnedHideoutTargets.has("10:2")).toBe(true);

    appStore.pinHideoutTargets(["5:1", "10:2", "invalid", "-1:1", "0:1"]);
    expect(Array.from(appStore.getState().pinnedHideoutTargets)).toEqual(["10:2", "5:1", "0:1"]);

    appStore.togglePinHideout(10, 2);
    expect(Array.from(appStore.getState().pinnedHideoutTargets)).toEqual(["5:1", "0:1"]);

    appStore.clearPinnedHideoutTargets();
    expect(appStore.getState().pinnedHideoutTargets.size).toBe(0);
  });

  it("aggregates multi-TPL stash stacks in evaluateGroupKeepVerdict even when first TPL is missing", () => {
    const medTplMissing = "tpl-med-ifak";
    const medTplOwned = "tpl-med-afak";
    const medTplEmpty = "tpl-med-ai2";

    const qMeds = makeQuest("q-meds-group", "Field Medicine", THERAPIST_ID, [
      {
        objectiveId: "o-meds",
        conditionId: "c-meds",
        rootConditionId: "c-meds",
        questId: "q-meds-group",
        map: null,
        questType: "HandoverItem",
        targetQuestId: null,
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
        questId: "q-meds-group",
        status: QuestStatus.Started,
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
    expect(verdict.verdict).toBe("keep");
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
          requiredQuestIds: [],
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
          requiredQuestIds: [],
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
    const qNeed = makeQuest("q-need-salewa", "Shortage", THERAPIST_ID, [
      {
        objectiveId: "o-sal",
        conditionId: "c-sal",
        rootConditionId: "c-sal",
        questId: "q-need-salewa",
        map: null,
        questType: "HandoverItem",
        targetQuestId: null,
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
        questId: "q-need-salewa",
        status: QuestStatus.Started,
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
          requiredQuestIds: [],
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
          requiredQuestIds: [],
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
      questIndex: index,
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
      neededForQuestIds: ["q-need-salewa"],
    });
  });
});
