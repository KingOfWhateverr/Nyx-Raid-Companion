import { describe, expect, it } from "vitest";
import { buildChoiceForkMap, collectTaskDerankRisks } from "../domain/progressionIntel";
import { buildLiveStatusMaps, buildTaskIndex } from "../domain/taskIndex";
import { evaluateTraderOffersForTpls, formatTraderOfferCostSummary } from "../domain/traderOffers";
import type {
  RaidBoardMetaDto,
  RequiredItemInventoryStackDto,
  TaskBranchDto,
  TaskStatusTraderInfoDto,
  TaskTreeIndexResponseDto,
  TraderItemOfferDto,
} from "../types/api";
import { TaskStatus } from "../types/api";
import { makeTestIndex } from "./helpers/fixtures";

const PRAPOR_ID = "54cb50c76803fa8b248b4571";
const THERAPIST_ID = "54cb57776803fa99248b456e";
const SKIER_ID = "58330581ace78e27b8b10cee";
const PEACEKEEPER_ID = "5935c25fb3acc3127c3d8cd9";
const MECHANIC_ID = "5a7c2eca46aef81a7ca2145d";
const JAEGER_ID = "5c0647fdd443bc2504c2d371";

const ROUBLES_TPL = "5449016a4bdc2d6f028b456f";
const DOLLARS_TPL = "5696686a4bdc2da3298b456a";
const EUROS_TPL = "569668774bdc2da2298b4568";
const HDD_TPL = "590c311186f77424d1667482";
const DOGTAG_BEAR_TPL = "59f32bb586f774757e1e8442";
const CPU_TPL = "573477e124597737dd42e191";
const TARGET_ITEM_TPL = "5991b51486f77447b112d44f";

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

function makeTraderStatus(
  traderId: string,
  loyaltyLevel: number,
  standing: number,
  unlocked = true,
  disabled = false
): TaskStatusTraderInfoDto {
  return {
    traderId,
    loyaltyLevel,
    salesSum: 1_000_000,
    standing,
    nextResupply: 0,
    unlocked,
    disabled,
  };
}

function makeBaseIndex() {
  const qPraporStart = makeTask({
    taskId: "q-bp-depot",
    title: "BP Depot",
    traderId: PRAPOR_ID,
  });
  const qMechanicDone = makeTask({
    taskId: "q-gunsmith-1",
    title: "Gunsmith - Part 1",
    traderId: MECHANIC_ID,
  });
  const qSkierLocked = makeTask({
    taskId: "q-skier-lock",
    title: "Informed Means Armed",
    traderId: SKIER_ID,
  });

  const meta: RaidBoardMetaDto = {
    modVersion: "4.1.0",
    indexVersion: "offers-test-1",
    indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
    collectorTaskId: "collector",
    traders: [
      { traderId: PRAPOR_ID, name: "Prapor", slug: "prapor", order: 0 },
      { traderId: THERAPIST_ID, name: "Therapist", slug: "therapist", order: 1 },
      { traderId: SKIER_ID, name: "Skier", slug: "skier", order: 2 },
      { traderId: PEACEKEEPER_ID, name: "Peacekeeper", slug: "peacekeeper", order: 3 },
      { traderId: MECHANIC_ID, name: "Mechanic", slug: "mechanic", order: 4 },
      { traderId: JAEGER_ID, name: "Jaeger", slug: "jaeger", order: 5 },
    ],
    maps: [],
    specialItemTpls: [],
  };

  const tree: TaskTreeIndexResponseDto = {
    apiVersion: "1.0.0",
    indexVersion: "offers-test-1",
    generatedAtUtc: "2026-01-01T00:00:00Z",
    buildDurationMs: 1,
    stats: { traderCount: 6, taskCount: 3, leafCount: 0, unresolvedLeafCount: 0 },
    traders: [
      { traderId: PRAPOR_ID, name: "Prapor", tasks: [qPraporStart] },
      { traderId: MECHANIC_ID, name: "Mechanic", tasks: [qMechanicDone] },
      { traderId: SKIER_ID, name: "Skier", tasks: [qSkierLocked] },
    ],
  };

  return buildTaskIndex(tree, meta);
}

describe("traderOffers domain", () => {
  describe("formatTraderOfferCostSummary", () => {
    it("formats Roubles, Dollars, and Euros using TPL or currency flags with locale grouping", () => {
      expect(
        formatTraderOfferCostSummary(
          [{ templateId: ROUBLES_TPL, label: "Рубли", count: 45000, isCurrency: true }],
          "en"
        )
      ).toBe("₽45,000");

      expect(
        formatTraderOfferCostSummary(
          [{ templateId: ROUBLES_TPL, label: "Rubel", count: 45000, isCurrency: true }],
          "ge"
        )
      ).toBe("₽45.000");

      expect(
        formatTraderOfferCostSummary(
          [{ templateId: "custom-usd", label: "Dollars", count: 320, isCurrency: true }],
          "en"
        )
      ).toBe("$320");

      expect(
        formatTraderOfferCostSummary(
          [{ templateId: EUROS_TPL, label: "Euros", count: 1200, isCurrency: true }],
          "en"
        )
      ).toBe("€1,200");

      expect(formatTraderOfferCostSummary([], "en")).toBe("");
    });

    it("formats item barter counts, multi-cost combinations, and dogtag min-level suffixes", () => {
      expect(
        formatTraderOfferCostSummary(
          [{ templateId: HDD_TPL, label: "HDD", count: 2, isCurrency: false }],
          "en"
        )
      ).toBe("2× HDD");

      expect(
        formatTraderOfferCostSummary(
          [
            {
              templateId: DOGTAG_BEAR_TPL,
              label: "BEAR Dogtag",
              count: 3,
              isCurrency: false,
              dogtagMinLevel: 15,
              dogtagSide: "Bear",
            },
            {
              templateId: CPU_TPL,
              label: "PC CPU",
              count: 1,
              isCurrency: false,
            },
          ],
          "en"
        )
      ).toBe("3× BEAR Dogtag (Lv 15+) + 1× PC CPU");

      // Avoids duplicating level tag when label already includes Lv/Level
      expect(
        formatTraderOfferCostSummary(
          [
            {
              templateId: DOGTAG_BEAR_TPL,
              label: "BEAR Dogtag Lv.20",
              count: 1,
              isCurrency: false,
              dogtagMinLevel: 20,
            },
          ],
          "en"
        )
      ).toBe("1× BEAR Dogtag Lv.20");
    });
  });

  describe("evaluateTraderOffersForTpls", () => {
    it("classifies readiness states and sorts consistently by readiness, cash-before-barter, LL, and price", () => {
      const taskIndex = makeBaseIndex();
      const statusMaps = buildLiveStatusMaps([
        {
          taskId: "q-bp-depot",
          status: TaskStatus.Started,
          completedConditionIds: [],
          objectives: [],
        },
        {
          taskId: "q-gunsmith-1",
          status: TaskStatus.Success,
          completedConditionIds: [],
          objectives: [],
        },
        {
          taskId: "q-skier-lock",
          status: TaskStatus.AvailableForStart,
          completedConditionIds: [],
          objectives: [],
        },
      ]);

      const traderStatusById = new Map<string, TaskStatusTraderInfoDto>([
        [PRAPOR_ID, makeTraderStatus(PRAPOR_ID, 2, 0.3, true, false)],
        [THERAPIST_ID, makeTraderStatus(THERAPIST_ID, 2, 0.3, true, false)],
        [SKIER_ID, makeTraderStatus(SKIER_ID, 2, 0.3, true, false)],
        [PEACEKEEPER_ID, makeTraderStatus(PEACEKEEPER_ID, 1, 0.0, true, false)],
        [MECHANIC_ID, makeTraderStatus(MECHANIC_ID, 2, 0.25, true, false)],
        [JAEGER_ID, makeTraderStatus(JAEGER_ID, 4, 0.8, false, false)], // trader_locked
      ]);

      const inventoryStacks: RequiredItemInventoryStackDto[] = [
        // 2x HDD non-FIR -> enough for 2x HDD barter (barter ignores FIR!)
        { templateId: HDD_TPL, count: 2, foundInRaid: false },
        // Only 1x CPU -> missing_barter_mats for 3x CPU barter
        { templateId: CPU_TPL, count: 1, foundInRaid: true },
      ];

      const offers: TraderItemOfferDto[] = [
        // 5) trader_locked (Jaeger unlocked=false, even though LL4 & cash)
        {
          assortId: "assort-jaeger",
          itemTpl: TARGET_ITEM_TPL,
          traderId: JAEGER_ID,
          traderName: "Jaeger",
          loyaltyLevel: 1,
          isBarter: false,
          costs: [{ templateId: ROUBLES_TPL, label: "Roubles", count: 12000, isCurrency: true }],
        },
        // 4) task_locked (Skier requires q-skier-lock Completed, currently only AvailableForStart)
        {
          assortId: "assort-skier",
          itemTpl: TARGET_ITEM_TPL,
          traderId: SKIER_ID,
          traderName: "Skier",
          loyaltyLevel: 1,
          isBarter: false,
          costs: [{ templateId: ROUBLES_TPL, label: "Roubles", count: 14000, isCurrency: true }],
          requiredTaskId: "q-skier-lock",
        },
        // 3) loyalty_locked (Peacekeeper is LL1, offer needs LL3)
        {
          assortId: "assort-pk",
          itemTpl: TARGET_ITEM_TPL,
          traderId: PEACEKEEPER_ID,
          traderName: "Peacekeeper",
          loyaltyLevel: 3,
          isBarter: false,
          costs: [{ templateId: DOLLARS_TPL, label: "Dollars", count: 150, isCurrency: true }],
        },
        // 2) missing_barter_mats (Therapist LL2, needs 3x CPU, only 1 in stash)
        {
          assortId: "assort-therapist-barter",
          itemTpl: TARGET_ITEM_TPL,
          traderId: THERAPIST_ID,
          traderName: "Therapist",
          loyaltyLevel: 2,
          isBarter: true,
          costs: [{ templateId: CPU_TPL, label: "PC CPU", count: 3, isCurrency: false }],
        },
        // 1c) available_now barter (Mechanic LL2, needs q-gunsmith-1 Success [met] + 2x HDD [met])
        {
          assortId: "assort-mech-barter",
          itemTpl: TARGET_ITEM_TPL,
          traderId: MECHANIC_ID,
          traderName: "Mechanic",
          loyaltyLevel: 1,
          isBarter: true,
          costs: [{ templateId: HDD_TPL, label: "HDD", count: 2, isCurrency: false }],
          requiredTaskId: "q-gunsmith-1",
        },
        // 1b) available_now cash expensive (Prapor LL1 ₽25,000, requires q-bp-depot Started [met via stage="Started"])
        {
          assortId: "assort-prapor-expensive",
          itemTpl: TARGET_ITEM_TPL,
          traderId: PRAPOR_ID,
          traderName: "Prapor",
          loyaltyLevel: 1,
          isBarter: false,
          costs: [{ templateId: ROUBLES_TPL, label: "Roubles", count: 25000, isCurrency: true }],
          requiredTaskId: "q-bp-depot",
          requiredTaskStage: "Started",
        },
        // 1a) available_now cash cheapest (Therapist LL1 ₽16,500)
        {
          assortId: "assort-therapist-cheap",
          itemTpl: TARGET_ITEM_TPL,
          traderId: THERAPIST_ID,
          traderName: "Therapist",
          loyaltyLevel: 1,
          isBarter: false,
          costs: [{ templateId: ROUBLES_TPL, label: "Roubles", count: 16500, isCurrency: true }],
        },
      ];

      const evaluated = evaluateTraderOffersForTpls([TARGET_ITEM_TPL], {
        traderOffers: { [TARGET_ITEM_TPL]: offers },
        taskIndex,
        statusMaps,
        traderStatusById,
        inventoryStacks,
        localeCode: "en",
      });

      expect(evaluated.map((e) => [e.offer.assortId, e.readiness])).toEqual([
        ["assort-therapist-cheap", "available_now"],
        ["assort-prapor-expensive", "available_now"],
        ["assort-mech-barter", "available_now"],
        ["assort-therapist-barter", "missing_barter_mats"],
        ["assort-pk", "loyalty_locked"],
        ["assort-skier", "task_locked"],
        ["assort-jaeger", "trader_locked"],
      ]);

      const skierOffer = evaluated.find((e) => e.offer.assortId === "assort-skier")!;
      expect(skierOffer.taskMet).toBe(false);
      expect(skierOffer.requiredTaskTitle).toBe("Informed Means Armed");

      const praporOffer = evaluated.find((e) => e.offer.assortId === "assort-prapor-expensive")!;
      expect(praporOffer.taskMet).toBe(true);
      expect(praporOffer.primaryCostText).toBe("₽25,000");

      const mechOffer = evaluated.find((e) => e.offer.assortId === "assort-mech-barter")!;
      expect(mechOffer.canAffordBarter).toBe(true);
      expect(mechOffer.costSummaries[0]).toMatchObject({
        ownedCount: 2,
        count: 2,
        met: true,
        formattedText: "2× HDD",
      });
    });

    it("enforces dogtagMinLevel while ignoring FIR on barter inventory matching, and deduplicates multi-TPL queries", () => {
      const taskIndex = makeBaseIndex();
      const statusMaps = buildLiveStatusMaps([]);
      const traderStatusById = new Map<string, TaskStatusTraderInfoDto>([
        [PRAPOR_ID, makeTraderStatus(PRAPOR_ID, 2, 0.25, true, false)],
        [THERAPIST_ID, makeTraderStatus(THERAPIST_ID, 2, 0.25, true, false)],
      ]);

      const sharedOffer: TraderItemOfferDto = {
        assortId: "assort-dogtag-barter",
        itemTpl: "tpl-armor-a",
        traderId: PRAPOR_ID,
        traderName: "",
        loyaltyLevel: 1,
        isBarter: true,
        costs: [
          {
            templateId: DOGTAG_BEAR_TPL,
            label: "BEAR Dogtag",
            count: 2,
            isCurrency: false,
            dogtagMinLevel: 15,
            dogtagSide: "Bear",
          },
        ],
      };

      const stacksInsufficientTags: RequiredItemInventoryStackDto[] = [
        // Lv 10 dogtag (too low), Lv 15 non-FIR (counts!), Lv 20 FIR (missing 2nd valid tag? Wait: 1x Lv15 + 1x Lv20 = 2 valid!)
        { templateId: DOGTAG_BEAR_TPL, count: 3, foundInRaid: true, dogtagLevel: 10 },
        { templateId: DOGTAG_BEAR_TPL, count: 1, foundInRaid: false, dogtagLevel: null },
        { templateId: DOGTAG_BEAR_TPL, count: 1, foundInRaid: false, dogtagLevel: 15 },
      ];

      // Only 1 qualifying tag (Lv 15 non-FIR) vs 2 needed -> missing_barter_mats
      const firstPass = evaluateTraderOffersForTpls(["TPL-ARMOR-A", "tpl-armor-b", "tpl-armor-a"], {
        traderOffers: {
          "tpl-armor-a": [sharedOffer],
          // Same assortId+traderId+itemTpl appearing under second TPL bucket should dedupe
          "tpl-armor-b": [sharedOffer],
        },
        taskIndex,
        statusMaps,
        traderStatusById,
        inventoryStacks: stacksInsufficientTags,
        localeCode: "en",
      });

      expect(firstPass).toHaveLength(1);
      expect(firstPass[0].offer.traderName).toBe("Prapor");
      expect(firstPass[0].readiness).toBe("missing_barter_mats");
      expect(firstPass[0].canAffordBarter).toBe(false);
      expect(firstPass[0].costSummaries[0].ownedCount).toBe(1);
      expect(firstPass[0].costSummaries[0].met).toBe(false);
      expect(firstPass[0].primaryCostText).toBe("2× BEAR Dogtag (Lv 15+)");

      // Adding a 2nd non-FIR Lv 22 tag fulfills the barter despite foundInRaid: false
      const secondPass = evaluateTraderOffersForTpls(["tpl-armor-a"], {
        traderOffers: { "tpl-armor-a": [sharedOffer] },
        taskIndex,
        statusMaps,
        traderStatusById,
        inventoryStacks: [
          ...stacksInsufficientTags,
          { templateId: DOGTAG_BEAR_TPL, count: 1, foundInRaid: false, dogtagLevel: 22 },
        ],
        localeCode: "en",
      });

      expect(secondPass[0].readiness).toBe("available_now");
      expect(secondPass[0].canAffordBarter).toBe(true);
      expect(secondPass[0].costSummaries[0].ownedCount).toBe(2);
      expect(secondPass[0].costSummaries[0].met).toBe(true);
    });
  });

  describe("collectTaskDerankRisks", () => {
    it("combines direct reward/fail derank risks with choice-fork victim fail-reward derank risks", () => {
      const qSkierChem4 = makeTask({
        taskId: "q-chem4",
        title: "Chemical - Part 4",
        traderId: SKIER_ID,
        rewards: [
          {
            type: "TraderStanding",
            label: "Prapor -0.25",
            amount: null,
            targetTraderId: PRAPOR_ID,
            standingDelta: -0.25,
          },
        ],
        failRules: [
          {
            rootConditionId: "fr-1",
            rootConditionType: "Task",
            category: "TaskConsequence",
            triggerKind: "TaskStatus",
            effectKind: "FailTask",
            effectScope: "Task",
            targetTaskId: "q-out-of-curiosity",
            targetStatuses: [4],
          },
        ],
      });

      const qTherapistOutOfCuriosity = makeTask({
        taskId: "q-out-of-curiosity",
        title: "Out of Curiosity",
        traderId: THERAPIST_ID,
        // Failing Out of Curiosity (e.g. by completing Chemical - Part 4) triggers Therapist rep loss
        failRewards: [
          {
            type: "TraderStanding",
            label: "Therapist -0.20",
            amount: null,
            targetTraderId: THERAPIST_ID,
            standingDelta: -0.2,
          },
        ],
        failRules: [
          {
            rootConditionId: "fr-2",
            rootConditionType: "Task",
            category: "TaskConsequence",
            triggerKind: "TaskStatus",
            effectKind: "FailTask",
            effectScope: "Task",
            targetTaskId: "q-chem4",
            targetStatuses: [4],
          },
        ],
      });

      const meta: RaidBoardMetaDto = {
        modVersion: "4.1.0",
        indexVersion: "collect-derank-1",
        indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
        collectorTaskId: "collector",
        traders: [
          {
            traderId: PRAPOR_ID,
            name: "Prapor",
            slug: "prapor",
            order: 0,
            loyaltyThresholds: [
              { loyaltyLevel: 1, minLevel: 1, minSalesSum: 0, minStanding: 0 },
              { loyaltyLevel: 2, minLevel: 15, minSalesSum: 750000, minStanding: 0.2 },
            ],
          },
          {
            traderId: THERAPIST_ID,
            name: "Therapist",
            slug: "therapist",
            order: 1,
            loyaltyThresholds: [
              { loyaltyLevel: 1, minLevel: 1, minSalesSum: 0, minStanding: 0 },
              { loyaltyLevel: 2, minLevel: 13, minSalesSum: 400000, minStanding: 0.15 },
              { loyaltyLevel: 3, minLevel: 24, minSalesSum: 900000, minStanding: 0.3 },
            ],
          },
          {
            traderId: SKIER_ID,
            name: "Skier",
            slug: "skier",
            order: 2,
            loyaltyThresholds: [
              { loyaltyLevel: 1, minLevel: 1, minSalesSum: 0, minStanding: 0 },
              { loyaltyLevel: 2, minLevel: 15, minSalesSum: 800000, minStanding: 0.2 },
            ],
          },
        ],
        maps: [],
        specialItemTpls: [],
      };

      const tree: TaskTreeIndexResponseDto = {
        apiVersion: "1.0.0",
        indexVersion: "collect-derank-1",
        generatedAtUtc: "2026-01-01T00:00:00Z",
        buildDurationMs: 1,
        stats: { traderCount: 3, taskCount: 2, leafCount: 0, unresolvedLeafCount: 0 },
        traders: [
          { traderId: THERAPIST_ID, name: "Therapist", tasks: [qTherapistOutOfCuriosity] },
          { traderId: SKIER_ID, name: "Skier", tasks: [qSkierChem4] },
        ],
      };

      const taskIndex = buildTaskIndex(tree, meta);
      const statusMaps = buildLiveStatusMaps([
        {
          taskId: "q-chem4",
          status: TaskStatus.Started,
          completedConditionIds: [],
          objectives: [],
        },
        {
          taskId: "q-out-of-curiosity",
          status: TaskStatus.Started,
          completedConditionIds: [],
          objectives: [],
        },
      ]);

      const traderStatusById = new Map<string, TaskStatusTraderInfoDto>([
        [PRAPOR_ID, makeTraderStatus(PRAPOR_ID, 2, 0.25)],
        [THERAPIST_ID, makeTraderStatus(THERAPIST_ID, 3, 0.32)],
        [SKIER_ID, makeTraderStatus(SKIER_ID, 2, 0.25)],
      ]);

      const forkMap = buildChoiceForkMap(taskIndex, statusMaps, traderStatusById);
      const chemFork = forkMap.get("q-chem4")!;
      expect(chemFork).toBeDefined();

      // Without choiceFork: only direct reward risk on Prapor
      const directOnly = collectTaskDerankRisks(qSkierChem4, taskIndex, traderStatusById, null);
      expect(directOnly).toHaveLength(1);
      expect(directOnly[0]).toMatchObject({
        traderId: PRAPOR_ID,
        source: "reward",
        currentLoyaltyLevel: 2,
        projectedLoyaltyLevel: 1,
      });

      // With choiceFork: includes direct reward risk on Prapor AND victim fail risk on Therapist!
      const combined = collectTaskDerankRisks(qSkierChem4, taskIndex, traderStatusById, chemFork);
      expect(combined).toHaveLength(2);
      expect(combined.find((r) => r.traderId === PRAPOR_ID)).toMatchObject({
        source: "reward",
        currentLoyaltyLevel: 2,
        projectedLoyaltyLevel: 1,
      });
      expect(combined.find((r) => r.traderId === THERAPIST_ID)).toMatchObject({
        source: "fail",
        currentLoyaltyLevel: 3,
        projectedLoyaltyLevel: 1,
        projectedStanding: 0.12,
      });
    });

    it("supports fail-stage unlocks, roubleEquivalent sorting, duplicate barter contention, dogtagSide mismatch, insufficient_cash, and custom trader consistent colors", () => {
      const mountTpl = "tpl-twin-mount";
      const gunTpl = "tpl-gun-b";
      const itemXTpl = "tpl-item-x";
      const usecDogtagTpl = "59f32c3b86f77472a31742f0";
      const painterId = "668aaff35fd574b6dcc4a686";
      const camoTpl = "tpl-painter-camo";

      const qFailed = makeTask({ taskId: "q-failed", title: "Failed Task", traderId: SKIER_ID });
      const { built: taskIndex } = makeTestIndex([qFailed]);
      const statusMaps = buildLiveStatusMaps([
        { taskId: "q-failed", status: TaskStatus.Fail, completedConditionIds: [], objectives: [] },
      ]);
      const traderStatusById = new Map<string, TaskStatusTraderInfoDto>([
        [PRAPOR_ID, makeTraderStatus(PRAPOR_ID, 2, 0.25)],
        [PEACEKEEPER_ID, makeTraderStatus(PEACEKEEPER_ID, 2, 0.3)],
      ]);
      const stash: RequiredItemInventoryStackDto[] = [
        { templateId: itemXTpl, count: 1, foundInRaid: true },
        {
          templateId: usecDogtagTpl,
          count: 1,
          foundInRaid: true,
          dogtagLevel: 25,
          dogtagSide: "BEAR",
        },
      ];

      const offersByTpl: Record<string, TraderItemOfferDto[]> = {
        [mountTpl]: [
          {
            assortId: "off-fail-unlocked",
            traderId: PRAPOR_ID,
            traderName: "Prapor",
            itemTpl: mountTpl,
            loyaltyLevel: 1,
            requiredTaskId: "q-failed",
            requiredTaskStage: "fail",
            isBarter: false,
            roubleEquivalent: 12_000,
            costs: [{ templateId: ROUBLES_TPL, label: "Roubles", count: 12_000, isCurrency: true }],
          },
          {
            assortId: "off-usd-cheaper",
            traderId: PEACEKEEPER_ID,
            traderName: "Peacekeeper",
            itemTpl: mountTpl,
            loyaltyLevel: 1,
            isBarter: false,
            roubleEquivalent: 8_500,
            costs: [{ templateId: DOLLARS_TPL, label: "Dollars", count: 60, isCurrency: true }],
          },
        ],
        [gunTpl]: [
          {
            assortId: "off-dup-barter",
            traderId: PRAPOR_ID,
            traderName: "Prapor",
            itemTpl: gunTpl,
            loyaltyLevel: 1,
            isBarter: true,
            costs: [
              { templateId: itemXTpl, label: "Item X", count: 1, isCurrency: false },
              { templateId: itemXTpl, label: "Item X", count: 1, isCurrency: false },
            ],
          },
          {
            assortId: "off-usec-dogtag",
            traderId: PEACEKEEPER_ID,
            traderName: "Peacekeeper",
            itemTpl: gunTpl,
            loyaltyLevel: 1,
            isBarter: true,
            costs: [
              {
                templateId: usecDogtagTpl,
                label: "USEC Dogtag",
                count: 1,
                isCurrency: false,
                dogtagMinLevel: 15,
                dogtagSide: "USEC",
              },
            ],
          },
          {
            assortId: "off-hybrid-cash",
            traderId: PEACEKEEPER_ID,
            traderName: "Peacekeeper",
            itemTpl: gunTpl,
            loyaltyLevel: 1,
            isBarter: true,
            costs: [
              { templateId: itemXTpl, label: "Item X", count: 1, isCurrency: false },
              { templateId: DOLLARS_TPL, label: "Dollars", count: 500, isCurrency: true },
            ],
          },
        ],
        [camoTpl]: [
          {
            assortId: "off-painter",
            traderId: painterId,
            traderName: "Painter",
            itemTpl: camoTpl,
            loyaltyLevel: 1,
            isBarter: false,
            costs: [{ templateId: ROUBLES_TPL, label: "Roubles", count: 12_000, isCurrency: true }],
          },
        ],
      };

      const mountOffers = evaluateTraderOffersForTpls([mountTpl], {
        traderOffers: offersByTpl,
        taskIndex,
        statusMaps,
        traderStatusById,
        inventoryStacks: stash,
        cashBalances: { rub: 50_000, usd: 500, eur: 0 },
      });
      expect(mountOffers.map((o) => o.offer.assortId)).toEqual([
        "off-usd-cheaper",
        "off-fail-unlocked",
      ]);
      expect(mountOffers[1].readiness).toBe("available_now");

      // Low cash balances -> insufficient_cash for both cash and hybrid barter+cash offers
      const lowCashMount = evaluateTraderOffersForTpls([mountTpl], {
        traderOffers: offersByTpl,
        taskIndex,
        statusMaps,
        traderStatusById,
        inventoryStacks: stash,
        cashBalances: { rub: 1_000, usd: 10, eur: 0 },
      });
      expect(lowCashMount.every((o) => o.readiness === "insufficient_cash")).toBe(true);

      const gunOffers = evaluateTraderOffersForTpls([gunTpl], {
        traderOffers: offersByTpl,
        taskIndex,
        statusMaps,
        traderStatusById,
        inventoryStacks: stash,
        cashBalances: { rub: 50_000, usd: 100, eur: 0 },
      });
      expect(gunOffers.find((o) => o.offer.assortId === "off-dup-barter")?.canAffordBarter).toBe(
        false
      );
      expect(gunOffers.find((o) => o.offer.assortId === "off-usec-dogtag")?.canAffordBarter).toBe(
        false
      );
      expect(gunOffers.find((o) => o.offer.assortId === "off-hybrid-cash")).toMatchObject({
        readiness: "insufficient_cash",
        canAffordBarter: true,
        canAffordCash: false,
      });

      // 0-task custom trader receives a consistent non-fallback palette color regardless of case/whitespace
      const painterA = evaluateTraderOffersForTpls([camoTpl], {
        traderOffers: offersByTpl,
        taskIndex,
        traderStatusById: new Map(),
        inventoryStacks: [],
        cashBalances: { rub: 50_000, usd: 0, eur: 0 },
      });
      const painterMixed = evaluateTraderOffersForTpls([camoTpl], {
        traderOffers: {
          [camoTpl]: [{ ...offersByTpl[camoTpl][0], traderId: ` ${painterId.toUpperCase()} ` }],
        },
        taskIndex,
        traderStatusById: new Map(),
        inventoryStacks: [],
        cashBalances: { rub: 50_000, usd: 0, eur: 0 },
      });
      expect(painterA[0].traderColor).toMatch(/^#[0-9a-f]{6}$/i);
      expect(painterA[0].traderColor.toLowerCase()).not.toBe("#7a828a");
      expect(painterMixed[0].traderColor).toBe(painterA[0].traderColor);
    });

    it("hides locked seasonal event offers when the event task is not indexed and falls back to server requiredTaskTitle", () => {
      const taskIndex = makeBaseIndex();
      const statusMaps = buildLiveStatusMaps([]);
      const traderStatusById = new Map<string, TaskStatusTraderInfoDto>([
        [SKIER_ID, makeTraderStatus(SKIER_ID, 4, 0.8, true, false)],
      ]);

      const offersByTpl: Record<string, TraderItemOfferDto[]> = {
        [TARGET_ITEM_TPL]: [
          {
            assortId: "assort-halloween-locked",
            itemTpl: TARGET_ITEM_TPL,
            traderId: SKIER_ID,
            traderName: "Skier",
            loyaltyLevel: 2,
            isBarter: true,
            requiredTaskId: "6abbae9ee591db528505e3e9",
            requiredTaskTitle: "Halloween: Prototyping",
            requiredTaskIsEvent: true,
            costs: [{ templateId: CPU_TPL, label: "PC CPU", count: 1, isCurrency: false }],
          },
          {
            assortId: "assort-normal-unindexed",
            itemTpl: TARGET_ITEM_TPL,
            traderId: SKIER_ID,
            traderName: "Skier",
            loyaltyLevel: 2,
            isBarter: false,
            requiredTaskId: "688999999999999999999999",
            requiredTaskTitle: "Custom Mod Quest",
            requiredTaskIsEvent: false,
            costs: [{ templateId: ROUBLES_TPL, label: "Roubles", count: 15000, isCurrency: true }],
          },
        ],
      };

      const evaluated = evaluateTraderOffersForTpls([TARGET_ITEM_TPL], {
        traderOffers: offersByTpl,
        taskIndex,
        statusMaps,
        traderStatusById,
        inventoryStacks: [],
        cashBalances: { rub: 50_000, usd: 0, eur: 0 },
      });

      expect(evaluated).toHaveLength(1);
      expect(evaluated[0].offer.assortId).toBe("assort-normal-unindexed");
      expect(evaluated[0].requiredTaskTitle).toBe("Custom Mod Quest");
    });

    it("marks isOutOfStock offers as out_of_stock and sorts them after in-stock and locked offers", () => {
      const taskIndex = makeBaseIndex();
      const statusMaps = buildLiveStatusMaps([]);
      const traderStatusById = new Map<string, TaskStatusTraderInfoDto>([
        [PRAPOR_ID, makeTraderStatus(PRAPOR_ID, 4, 0.8, true, false)],
        [THERAPIST_ID, makeTraderStatus(THERAPIST_ID, 4, 0.8, true, false)],
      ]);
      const offersByTpl: Record<string, TraderItemOfferDto[]> = {
        [TARGET_ITEM_TPL]: [
          {
            assortId: "assort-oos-cheap",
            itemTpl: TARGET_ITEM_TPL,
            traderId: PRAPOR_ID,
            traderName: "Prapor",
            loyaltyLevel: 1,
            isBarter: false,
            isOutOfStock: true,
            availableStock: 0,
            costs: [{ templateId: ROUBLES_TPL, label: "Roubles", count: 5000, isCurrency: true }],
          },
          {
            assortId: "assort-instock",
            itemTpl: TARGET_ITEM_TPL,
            traderId: THERAPIST_ID,
            traderName: "Therapist",
            loyaltyLevel: 1,
            isBarter: false,
            isOutOfStock: false,
            availableStock: 2,
            costs: [{ templateId: ROUBLES_TPL, label: "Roubles", count: 12000, isCurrency: true }],
          },
        ],
      };

      const evaluated = evaluateTraderOffersForTpls([TARGET_ITEM_TPL], {
        traderOffers: offersByTpl,
        taskIndex,
        statusMaps,
        traderStatusById,
        inventoryStacks: [],
        cashBalances: { rub: 50_000, usd: 0, eur: 0 },
      });

      expect(evaluated.map((e) => [e.offer.assortId, e.readiness])).toEqual([
        ["assort-instock", "available_now"],
        ["assort-oos-cheap", "out_of_stock"],
      ]);
    });
  });
});
