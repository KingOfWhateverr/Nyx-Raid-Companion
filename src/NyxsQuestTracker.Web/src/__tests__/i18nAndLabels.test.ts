import { describe, expect, it } from "vitest";
import { buildAchievementUnlockSearchEntries } from "../domain/progressionIntel";
import {
  buildLiveStatusMaps,
  buildQuestIndex,
  extractGunsmithQuests,
  findTraderUnlockQuest,
  formatRewardAmount,
  formatTriggerLabel,
  getQuestStatusLabel,
  isTraderLocked,
} from "../domain/questIndex";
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
  QuestBranchDto,
  QuestStatusTraderInfoDto,
  QuestTreeIndexResponseDto,
} from "../types/api";
import { QuestStatus } from "../types/api";

function makeQuest(
  partial: Partial<QuestBranchDto> & Pick<QuestBranchDto, "questId" | "traderId">
): QuestBranchDto {
  return {
    questName: partial.questName ?? partial.title ?? partial.questId,
    title: partial.title ?? partial.questId,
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

  it("uses unified canonical quest status and trigger labels", () => {
    expect(getQuestStatusLabel(QuestStatus.Locked, "en")).toBe("Locked");
    expect(getQuestStatusLabel(QuestStatus.AvailableForStart, "en")).toBe("Available");
    expect(getQuestStatusLabel(QuestStatus.AvailableAfter, "en")).toBe("Time-Gated");
    expect(getQuestStatusLabel(QuestStatus.Started, "en")).toBe("In Progress");
    expect(getQuestStatusLabel(QuestStatus.AvailableForFinish, "en")).toBe("Ready to Turn In");
    expect(getQuestStatusLabel(QuestStatus.Success, "en")).toBe("Completed");
    expect(getQuestStatusLabel(QuestStatus.Fail, "en")).toBe("Failed");
    expect(getQuestStatusLabel(QuestStatus.FailRestartable, "en")).toBe("Failed (Retry)");

    expect(getQuestStatusLabel(QuestStatus.Success, "ru")).toBe("Завершён");
    expect(formatTriggerLabel("OnComplete", "en")).toBe("On Complete");
    expect(formatTriggerLabel("OnAccept", "fr")).toBe("À l'acceptation");
  });

  it("extracts Gunsmith quests using invariant questName even under localized titles", () => {
    const mechanicId = "5a7c2eca46aef81a7ca2145d";
    const q1 = makeQuest({
      questId: "gs-1",
      questName: "Gunsmith - Part 1",
      title: "Оружейник. Часть 1",
      traderId: mechanicId,
      minLevel: 2,
    });
    const q14 = makeQuest({
      questId: "gs-14",
      questName: "Gunsmith - Part 14",
      title: "ガンスミス - パート14",
      traderId: mechanicId,
      minLevel: 27,
      prerequisiteQuestIds: ["gs-1"],
    });
    const qOther = makeQuest({
      questId: "other-1",
      questName: "Signal - Part 1",
      title: "Signal - Part 1",
      traderId: mechanicId,
      minLevel: 12,
    });

    const tree: QuestTreeIndexResponseDto = {
      apiVersion: "2",
      indexVersion: "gs-i18n",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, questCount: 3, leafCount: 0, unresolvedLeafCount: 0 },
      traders: [{ traderId: mechanicId, name: "Mechanic", quests: [q14, qOther, q1] }],
    };

    const index = buildQuestIndex(tree, null);
    const gunsmiths = extractGunsmithQuests(index);

    expect(gunsmiths).toHaveLength(2);
    expect(gunsmiths[0].quest.questId).toBe("gs-1");
    expect(gunsmiths[0].partNumber).toBe(1);
    expect(gunsmiths[0].title).toBe("Оружейник. Часть 1");
    expect(gunsmiths[1].quest.questId).toBe("gs-14");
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
    expect(formatRewardTypeLabel("CustomizationDirect", "en")).toBe("Clothing Unlock");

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
      { isOfferGate: false, gateQuestIds: [], categories: ["christmas"] },
      "en"
    );
    expect(xmas?.label).toBe("Christmas");
    expect(xmas?.cssClass).toBe("is-christmas");

    const multi = getEventBadgeDisplay(
      {
        isOfferGate: false,
        gateQuestIds: [],
        categories: ["christmas", "halloween"],
      },
      "en"
    );
    expect(multi?.label).toBe("Christmas · Halloween");

    const mortar = getEventBadgeDisplay(
      { isOfferGate: false, gateQuestIds: [], categories: ["mortarStrikes"] },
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

    const traderStatusById = new Map<string, QuestStatusTraderInfoDto>([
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

    const qIntroFailed = makeQuest({
      questId: "q-intro-failed",
      questName: "Introduction (Failed)",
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
    const qIntroActive = makeQuest({
      questId: "q-intro-ok",
      questName: "Introduction",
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
    const qLkByName = makeQuest({
      questId: "q-lk-unlock",
      questName: "Knock-Knock",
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

    const tree: QuestTreeIndexResponseDto = {
      apiVersion: "2",
      indexVersion: "trader-unlock-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, questCount: 3, leafCount: 0, unresolvedLeafCount: 0 },
      traders: [
        {
          traderId: "5a7c2eca46aef81a7ca2145d",
          name: "Mechanic",
          quests: [qIntroFailed, qIntroActive, qLkByName],
        },
      ],
    };

    const index = buildQuestIndex(tree, {
      modVersion: "4.1.0",
      indexVersion: "trader-unlock-1",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorQuestId: "collector",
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
        questId: "q-intro-failed",
        status: QuestStatus.Fail,
        completedConditionIds: [],
        objectives: [],
      },
      {
        questId: "q-intro-ok",
        status: QuestStatus.AvailableForStart,
        completedConditionIds: [],
        objectives: [],
      },
    ]);

    expect(findTraderUnlockQuest(jaegerId, index, traderStatusById, statusMaps)?.questId).toBe(
      "q-intro-ok"
    );
    expect(findTraderUnlockQuest(lkId, index, traderStatusById, statusMaps)?.questId).toBe(
      "q-lk-unlock"
    );
    expect(findTraderUnlockQuest(refId, index, traderStatusById, statusMaps)).toBeNull();
  });

  it("builds achievement unlock search entries while filtering non-unlock currency rewards", () => {
    const ragmanId = "5ac3b934156ae10c4430e83c";
    const tree: QuestTreeIndexResponseDto = {
      apiVersion: "2",
      indexVersion: "ach-unlock-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 1, questCount: 0, leafCount: 0, unresolvedLeafCount: 0 },
      traders: [{ traderId: ragmanId, name: "Ragman", quests: [] }],
    };
    const index = buildQuestIndex(tree, null);

    const achievementsProgress: AchievementProgressResponseDto = {
      apiVersion: "1",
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
      questTitle: "Stylish One",
      traderId: ragmanId,
      traderName: "Ragman",
      questStatus: QuestStatus.Success,
      rewardType: "CustomizationUnlock",
      label: "Adik Tracksuit",
      sourceKind: "achievement",
      achievementId: "ach-style",
      achievementRarity: "Legendary",
    });
    expect(entries[1]).toMatchObject({
      questTitle: "Collector Master",
      traderName: "Achievement",
      questStatus: QuestStatus.Locked,
      rewardType: "Item",
      label: "T H I C C Item Case",
      sourceKind: "achievement",
      achievementId: "ach-case",
      achievementRarity: "Rare",
    });

    expect(buildAchievementUnlockSearchEntries(null, "en", index)).toEqual([]);
  });
});
