import { describe, expect, it } from "vitest";
import { buildAchievementUnlockSearchEntries } from "../domain/progressionIntel";
import {
  buildLiveStatusMaps,
  buildTaskIndex,
  extractGunsmithTasks,
  findTraderUnlockTask,
  formatRewardAmount,
  formatTriggerLabel,
  getTaskStatusLabel,
  getTraderAccessState,
  isTraderLocked,
} from "../domain/taskIndex";
import { getBcp47LocaleTag, LOCALE_DICTIONARIES, SPT_LOCALE_CODES, t } from "../i18n";
import {
  formatObjectiveTypeLabel,
  formatRewardDisplay,
  formatRewardTypeLabel,
  getEventBadgeDisplay,
} from "../i18n/labels";
import en from "../i18n/translations/en";
import type {
  AchievementProgressResponseDto,
  TaskBranchDto,
  TaskStatusTraderInfoDto,
  TaskTreeIndexResponseDto,
} from "../types/api";
import { TaskStatus } from "../types/api";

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

describe("i18n & canonical labeling", () => {
  it("provides complete non-empty translations for all 17 SPT locale codes", () => {
    expect(SPT_LOCALE_CODES).toHaveLength(17);
    const enKeys = Object.keys(en) as Array<keyof typeof en>;

    for (const code of SPT_LOCALE_CODES) {
      const dict = LOCALE_DICTIONARIES[code];
      expect(dict, `Missing dictionary for ${code}`).toBeDefined();
      for (const key of enKeys) {
        const value = dict[key];
        expect(typeof value, `Missing key ${key} in ${code}`).toBe("string");
        expect(value.trim().length, `Empty key ${key} in ${code}`).toBeGreaterThan(0);

        const enPlaceholders = en[key].match(/\{[a-zA-Z0-9_]+\}/g) ?? [];
        for (const ph of enPlaceholders) {
          expect(value.includes(ph), `Placeholder ${ph} missing in ${code}.${key}`).toBe(true);
        }
      }
    }

    // Unknown locale falls back cleanly to English
    expect(t("xx-unknown", "status.completed")).toBe("Completed");
    expect(getBcp47LocaleTag("jp")).toBe("ja-JP");
    expect(getBcp47LocaleTag("ge")).toBe("de-DE");
  });

  it("uses unified canonical task status and trigger labels", () => {
    expect(getTaskStatusLabel(TaskStatus.Locked, "en")).toBe("Locked");
    expect(getTaskStatusLabel(TaskStatus.AvailableForStart, "en")).toBe("Available");
    expect(getTaskStatusLabel(TaskStatus.AvailableAfter, "en")).toBe("Unlock Delay");
    expect(getTaskStatusLabel(TaskStatus.Started, "en")).toBe("In Progress");
    expect(getTaskStatusLabel(TaskStatus.AvailableForFinish, "en")).toBe("Ready to Turn In");
    expect(getTaskStatusLabel(TaskStatus.Success, "en")).toBe("Completed");
    expect(getTaskStatusLabel(TaskStatus.Fail, "en")).toBe("Failed");
    expect(getTaskStatusLabel(TaskStatus.FailRestartable, "en")).toBe("Failed (Retry)");

    expect(getTaskStatusLabel(TaskStatus.Success, "ru")).toBe("Завершён");
    expect(formatTriggerLabel("OnComplete", "en")).toBe("On Complete");
    expect(formatTriggerLabel("OnAccept", "fr")).toBe("À l'acceptation");
  });

  it("extracts Gunsmith tasks using invariant taskName even under localized titles", () => {
    const mechanicId = "5a7c2eca46aef81a7ca2145d";
    const q1 = makeTask({
      taskId: "gs-1",
      taskName: "Gunsmith - Part 1",
      title: "Оружейник. Часть 1",
      traderId: mechanicId,
      minLevel: 2,
    });
    const q14 = makeTask({
      taskId: "gs-14",
      taskName: "Gunsmith - Part 14",
      title: "ガンスミス - パート14",
      traderId: mechanicId,
      minLevel: 27,
      prerequisiteTaskIds: ["gs-1"],
    });
    const qOther = makeTask({
      taskId: "other-1",
      taskName: "Signal - Part 1",
      title: "Signal - Part 1",
      traderId: mechanicId,
      minLevel: 12,
    });

    const tree: TaskTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "gs-i18n",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, taskCount: 3, leafCount: 0, unresolvedLeafCount: 0 },
      traders: [{ traderId: mechanicId, name: "Mechanic", tasks: [q14, qOther, q1] }],
    };

    const index = buildTaskIndex(tree, null);
    const gunsmiths = extractGunsmithTasks(index);

    expect(gunsmiths).toHaveLength(2);
    expect(gunsmiths[0].task.taskId).toBe("gs-1");
    expect(gunsmiths[0].partNumber).toBe(1);
    expect(gunsmiths[0].title).toBe("Оружейник. Часть 1");
    expect(gunsmiths[1].task.taskId).toBe("gs-14");
    expect(gunsmiths[1].partNumber).toBe(14);
    expect(gunsmiths[1].title).toBe("ガンスミス - パート14");
  });

  it("formats currency rewards by TPL with locale-aware number formatting", () => {
    const roubles = {
      type: "Item",
      label: "Рубли",
      amount: 15000,
      sourceItemTpl: "5449016a4bdc2d6f028b456f",
    };
    const dollars = {
      type: "Item",
      label: "Dollars",
      amount: 2500,
      sourceItemTpl: "5696686a4bdc2da3298b456a",
    };
    const euros = {
      type: "Item",
      label: "Евро",
      amount: 1200,
      sourceItemTpl: "569668774bdc2da2298b4568",
    };

    expect(formatRewardAmount(roubles, "en")).toBe("₽15,000");
    expect(formatRewardAmount(dollars, "en")).toBe("$2,500");
    expect(formatRewardAmount(euros, "ge")).toBe("€1.200");
  });

  it("formats canonical reward types, On Accept stage pills, event badges, and objective types", () => {
    expect(formatRewardTypeLabel("AssortmentUnlock", "en")).toBe("Purchase Unlock");
    expect(formatRewardTypeLabel("ProductionScheme", "en")).toBe("Craft Unlock");
    expect(formatRewardTypeLabel("TraderStanding", "en")).toBe("Trader Rep");
    expect(formatRewardTypeLabel("CustomizationDirect", "en")).toBe("Hideout");
    expect(formatRewardTypeLabel("CustomizationUnlock", "en")).toBe("Clothing Unlock");

    const startedDisplay = formatRewardDisplay(
      {
        type: "AssortmentUnlock",
        label: "AK-74N (Prapor LL2) (On Accept)",
        sourceItemTpl: null,
        stage: "Started",
      },
      "en"
    );
    expect(startedDisplay.typeLabel).toBe("Purchase Unlock");
    expect(startedDisplay.label).toBe("AK-74N (Prapor LL2)");
    expect(startedDisplay.isOnAccept).toBe(true);

    const xmas = getEventBadgeDisplay(
      { isOfferGate: false, gateTaskIds: [], categories: ["christmas"] },
      "en"
    );
    expect(xmas?.label).toBe("Christmas");
    expect(xmas?.cssClass).toBe("is-christmas");

    const multi = getEventBadgeDisplay(
      {
        isOfferGate: false,
        gateTaskIds: [],
        categories: ["christmas", "halloween"],
      },
      "en"
    );
    expect(multi?.label).toBe("Christmas · Halloween");

    const mortar = getEventBadgeDisplay(
      { isOfferGate: false, gateTaskIds: [], categories: ["mortarStrikes"] },
      "en"
    );
    expect(mortar?.label).toBe("Mortar Strikes");
    expect(mortar?.cssClass).toBe("is-mortar");

    expect(formatObjectiveTypeLabel("WeaponAssembly", "en")).toBe("Weapon Build");
    expect(formatObjectiveTypeLabel("HandoverItem", "en")).toBe("Hand-In");
    expect(formatObjectiveTypeLabel("PlaceBeacon", "en")).toBe("Plant / Mark");
  });

  it("detects locked/disabled traders and finds their unlocking quest by targetTraderId or fallback name", () => {
    const praporId = "54cb50c76803fa8b248b4571";
    const jaegerId = "5c0647fdd443bc2504c2d371";
    const lkId = "638f541a29ffd1183d187f57";
    const refId = "6617beeaa9cfa777ca915b7c";

    const traderStatusById = new Map<string, TaskStatusTraderInfoDto>([
      [
        praporId,
        {
          traderId: praporId,
          unlocked: true,
          disabled: false,
          loyaltyLevel: 2,
          standing: 0.25,
          salesSum: 500000,
          nextResupply: 0,
        },
      ],
      [
        jaegerId,
        {
          traderId: jaegerId,
          unlocked: false,
          disabled: false,
          loyaltyLevel: 1,
          standing: 0.2,
          salesSum: 0,
          nextResupply: 0,
        },
      ],
      [
        lkId,
        {
          traderId: lkId,
          unlocked: true,
          disabled: true,
          loyaltyLevel: 1,
          standing: 0,
          salesSum: 0,
          nextResupply: 0,
        },
      ],
    ]);

    expect(isTraderLocked(praporId, traderStatusById)).toBe(false);
    expect(isTraderLocked(jaegerId, traderStatusById)).toBe(true);
    expect(isTraderLocked(lkId, traderStatusById)).toBe(true);
    expect(isTraderLocked("unknown-trader", traderStatusById)).toBe(false);
    expect(isTraderLocked(jaegerId, null)).toBe(false);

    const qIntroFailed = makeTask({
      taskId: "q-intro-failed",
      taskName: "Introduction (Failed)",
      title: "Introduction (Failed)",
      traderId: "5a7c2eca46aef81a7ca2145d",
      completionState: "Fail",
      rewards: [
        {
          type: "TraderUnlock",
          label: "Trader Unlock: Jaeger",
          amount: null,
          sourceItemTpl: null,
          targetTraderId: jaegerId,
        },
      ],
    });
    const qIntroActive = makeTask({
      taskId: "q-intro-ok",
      taskName: "Introduction",
      title: "Introduction",
      traderId: "5a7c2eca46aef81a7ca2145d",
      rewards: [
        {
          type: "TraderUnlock",
          label: "Trader Unlock",
          amount: null,
          sourceItemTpl: null,
          targetTraderId: jaegerId,
        },
      ],
    });
    const qLkByName = makeTask({
      taskId: "q-lk-unlock",
      taskName: "Knock-Knock",
      title: "Knock-Knock",
      traderId: "5a7c2eca46aef81a7ca2145d",
      rewards: [
        {
          type: "TraderUnlock",
          label: "Unlock trader Lightkeeper",
          amount: null,
          sourceItemTpl: null,
          targetTraderId: null,
        },
      ],
    });

    const tree: TaskTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "trader-unlock-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, taskCount: 3, leafCount: 0, unresolvedLeafCount: 0 },
      traders: [
        {
          traderId: "5a7c2eca46aef81a7ca2145d",
          name: "Mechanic",
          tasks: [qIntroFailed, qIntroActive, qLkByName],
        },
      ],
    };

    const index = buildTaskIndex(tree, {
      modVersion: "4.1.0",
      indexVersion: "trader-unlock-1",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorTaskId: "collector",
      traders: [
        { traderId: praporId, name: "Prapor", slug: "prapor", order: 0, avatarUrl: null },
        { traderId: jaegerId, name: "Jaeger", slug: "jaeger", order: 6, avatarUrl: null },
        { traderId: lkId, name: "Lightkeeper", slug: "lightkeeper", order: 8, avatarUrl: null },
        { traderId: refId, name: "Ref", slug: "ref", order: 9, avatarUrl: null },
      ],
      maps: [],
      specialItemTpls: [],
    });

    const statusMaps = buildLiveStatusMaps([
      {
        taskId: "q-intro-failed",
        status: TaskStatus.Fail,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-intro-ok",
        status: TaskStatus.AvailableForStart,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    expect(findTraderUnlockTask(jaegerId, index, traderStatusById, statusMaps)?.taskId).toBe(
      "q-intro-ok"
    );
    expect(findTraderUnlockTask(lkId, index, traderStatusById, statusMaps)?.taskId).toBe(
      "q-lk-unlock"
    );
    expect(findTraderUnlockTask(refId, index, traderStatusById, statusMaps)).toBeNull();
  });

  it("builds achievement unlock search entries while filtering non-unlock currency rewards", () => {
    const ragmanId = "5ac3b934156ae10c4430e83c";
    const tree: TaskTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "ach-unlock-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, taskCount: 0, leafCount: 0, unresolvedLeafCount: 0 },
      traders: [{ traderId: ragmanId, name: "Ragman", tasks: [] }],
    };
    const index = buildTaskIndex(tree, null);

    const achievementsProgress: AchievementProgressResponseDto = {
      apiVersion: "1.0.0",
      achievementsVersion: "av-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      profile: { profileId: "pmc-1", nickname: "Nyx", side: "Usec", level: 25 },
      summary: {
        total: 2,
        unlocked: 1,
        commonTotal: 1,
        commonUnlocked: 1,
        rareTotal: 1,
        rareUnlocked: 0,
        legendaryTotal: 0,
        legendaryUnlocked: 0,
      },
      achievements: [
        {
          achievementId: "ach-style",
          name: "Stylish One",
          description: "Kill Killa 50 times",
          rarity: "Legendary",
          side: "Pmc",
          hidden: false,
          isCustom: false,
          index: 0,
          imageUrl: null,
          isUnlocked: true,
          unlockedAtUnix: 1700000000,
          progressPercent: 100,
          showConditions: true,
          showProgress: true,
          progressBarEnabled: true,
          conditions: [],
          rewards: [
            {
              type: "CustomizationUnlock",
              label: "Adik Tracksuit",
              amount: null,
              sourceItemTpl: null,
              targetTraderId: ragmanId,
            },
            {
              type: "Item",
              label: "Roubles",
              amount: 100000,
              sourceItemTpl: "5449016a4bdc2d6f028b456f",
            },
          ],
        },
        {
          achievementId: "ach-case",
          name: "Collector Master",
          description: "Unlock special item",
          rarity: "Rare",
          side: "All",
          hidden: false,
          isCustom: true,
          index: 1,
          imageUrl: null,
          isUnlocked: false,
          unlockedAtUnix: null,
          progressPercent: 50,
          showConditions: true,
          showProgress: true,
          progressBarEnabled: false,
          conditions: [],
          rewards: [
            {
              type: "Item",
              label: "T H I C C Item Case",
              amount: 1,
              sourceItemTpl: "5c0a840b86f7742ffa4f2482",
            },
          ],
        },
      ],
    };

    const entries = buildAchievementUnlockSearchEntries(achievementsProgress, "en", index);
    expect(entries).toHaveLength(2);
    expect(entries[0]).toMatchObject({
      taskTitle: "Stylish One",
      traderId: ragmanId,
      traderName: "Ragman",
      taskStatus: TaskStatus.Success,
      rewardType: "CustomizationUnlock",
      label: "Adik Tracksuit",
      sourceKind: "achievement",
      achievementId: "ach-style",
      achievementRarity: "Legendary",
    });
    expect(entries[1]).toMatchObject({
      taskTitle: "Collector Master",
      traderName: "Achievement",
      taskStatus: TaskStatus.Locked,
      rewardType: "Item",
      label: "T H I C C Item Case",
      sourceKind: "achievement",
      achievementId: "ach-case",
      achievementRarity: "Rare",
    });

    expect(buildAchievementUnlockSearchEntries(null, "en", index)).toEqual([]);
  });

  it("classifies trader access across trader_locked, tasks_locked (level/prereq), and unlocked states", () => {
    const skierId = "58330581ace78e27b8b10cee";
    const peacekeeperId = "5935c25fb3acc3127c3d8cd9";
    const ragmanId = "5ac3b934156ae10c4430e83c";
    const jaegerId = "5c0647fdd443bc2504c2d371";
    const mechanicId = "5a7c2eca46aef81a7ca2145d";

    const qIntro = makeTask({
      taskId: "5d2495a886f77425cd51e403",
      taskName: "Introduction",
      title: "Introduction",
      traderId: mechanicId,
      minLevel: 2,
    });
    const qJaegerFirst = makeTask({
      taskId: "q-jaeger-1",
      taskName: "Acquaintance",
      title: "Acquaintance",
      traderId: jaegerId,
      minLevel: 2,
    });
    const qRagmanFirst = makeTask({
      taskId: "q-ragman-only-business",
      taskName: "Only Business",
      title: "Only Business",
      traderId: ragmanId,
      minLevel: 15,
    });
    const qSkierFftw1 = makeTask({
      taskId: "q-fftw-1",
      taskName: "Friend from the West - Part 1",
      title: "Friend from the West - Part 1",
      traderId: skierId,
      minLevel: 9,
    });
    const qSkierFftw2 = makeTask({
      taskId: "q-fftw-2",
      taskName: "Friend from the West - Part 2",
      title: "Friend from the West - Part 2",
      traderId: skierId,
      minLevel: 9,
      prerequisiteTaskIds: ["q-fftw-1"],
    });
    const qPkFishingGear = makeTask({
      taskId: "q-pk-fishing",
      taskName: "Fishing Gear",
      title: "Fishing Gear",
      traderId: peacekeeperId,
      minLevel: 10,
      prerequisiteTaskIds: ["q-fftw-2"],
    });

    const tree: TaskTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "trader-access-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 5, taskCount: 6, leafCount: 0, unresolvedLeafCount: 0 },
      traders: [
        { traderId: mechanicId, name: "Mechanic", tasks: [qIntro] },
        { traderId: jaegerId, name: "Jaeger", tasks: [qJaegerFirst] },
        { traderId: ragmanId, name: "Ragman", tasks: [qRagmanFirst] },
        { traderId: skierId, name: "Skier", tasks: [qSkierFftw1, qSkierFftw2] },
        { traderId: peacekeeperId, name: "Peacekeeper", tasks: [qPkFishingGear] },
      ],
    };
    const index = buildTaskIndex(tree, null);

    const statusMapsLocked = buildLiveStatusMaps([
      {
        taskId: "5d2495a886f77425cd51e403",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-jaeger-1",
        status: TaskStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-ragman-only-business",
        status: TaskStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-fftw-1",
        status: TaskStatus.Started,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-fftw-2",
        status: TaskStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      },
      {
        taskId: "q-pk-fishing",
        status: TaskStatus.Locked,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    const traderStatuses = new Map<string, TaskStatusTraderInfoDto>([
      [
        jaegerId,
        {
          traderId: jaegerId,
          loyaltyLevel: 1,
          salesSum: 0,
          standing: 0,
          nextResupply: 0,
          unlocked: false,
          disabled: false,
        },
      ],
      [
        ragmanId,
        {
          traderId: ragmanId,
          loyaltyLevel: 1,
          salesSum: 0,
          standing: 0,
          nextResupply: 0,
          unlocked: true,
          disabled: false,
        },
      ],
      [
        peacekeeperId,
        {
          traderId: peacekeeperId,
          loyaltyLevel: 1,
          salesSum: 0,
          standing: 0,
          nextResupply: 0,
          unlocked: true,
          disabled: false,
        },
      ],
    ]);

    // 1. trader_locked: Jaeger (unlocked: false) resolves Introduction
    const jaegerAccess = getTraderAccessState(
      jaegerId,
      [qJaegerFirst],
      index,
      statusMapsLocked,
      traderStatuses,
      1
    );
    expect(jaegerAccess).toMatchObject({
      kind: "trader_locked",
      unlockTaskId: "5d2495a886f77425cd51e403",
      unlockTaskTitle: "Introduction",
      unlockLevel: 2,
    });

    // 2. tasks_locked (level gate): Ragman Only Business at player level 1 -> Lv 15
    const ragmanLocked = getTraderAccessState(
      ragmanId,
      [qRagmanFirst],
      index,
      statusMapsLocked,
      traderStatuses,
      1
    );
    expect(ragmanLocked).toMatchObject({
      kind: "tasks_locked",
      unlockLevel: 15,
      unlockTaskId: "q-ragman-only-business",
      unlockTaskTitle: "Only Business",
      lockedTaskCount: 1,
    });

    // 3. tasks_locked (task prereq): Peacekeeper Fishing Gear gated by Skier Friend from the West - Part 2
    const pkLocked = getTraderAccessState(
      peacekeeperId,
      [qPkFishingGear],
      index,
      statusMapsLocked,
      traderStatuses,
      12
    );
    expect(pkLocked).toMatchObject({
      kind: "tasks_locked",
      unlockTaskId: "q-fftw-2",
      unlockTaskTitle: "Friend from the West - Part 2",
      unlockLevel: null,
      lockedTaskCount: 1,
    });

    // 4. unlocked: once Ragman's first task becomes AvailableForStart at level 15
    const statusMapsUnlocked = buildLiveStatusMaps([
      {
        taskId: "q-ragman-only-business",
        status: TaskStatus.AvailableForStart,
        completedConditionIds: [],
        objectives: [],
      },
    ]);
    const ragmanUnlocked = getTraderAccessState(
      ragmanId,
      [qRagmanFirst],
      index,
      statusMapsUnlocked,
      traderStatuses,
      15
    );
    expect(ragmanUnlocked).toMatchObject({
      kind: "unlocked",
      unlockLevel: null,
      unlockTaskId: null,
      activeOrAvailableCount: 1,
    });
  });

  it("maps Portuguese SPT locale to pt-BR and formats EFT 1.0 condition and reward labels", () => {
    expect(getBcp47LocaleTag("po")).toBe("pt-BR");

    expect(formatObjectiveTypeLabel("CompletableItem", "en")).toBe("Item Condition");
    expect(formatObjectiveTypeLabel("LocationTrigger", "en")).toBe("Location Trigger");
    expect(formatObjectiveTypeLabel("HasItem", "en")).toBe("Carry Item");
    expect(formatObjectiveTypeLabel("SearchAndDestroy", "en")).toBe("Search & Destroy");
    expect(formatObjectiveTypeLabel("PrestigeLevel", "en")).toBe("Prestige Level");
    expect(formatObjectiveTypeLabel("GlobalVariableValue", "en")).toBe("World State");
    expect(formatRewardTypeLabel("LocationUnlock", "en")).toBe("Location Unlock");
    expect(formatRewardTypeLabel("TraderDialogueUnlock", "en")).toBe("Dialogue Unlock");
  });
});
