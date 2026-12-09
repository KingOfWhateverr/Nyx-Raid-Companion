import { describe, expect, it } from "vitest";
import {
  buildQuestIndex,
  extractGunsmithQuests,
  formatRewardAmount,
  formatTriggerLabel,
  getQuestStatusLabel,
} from "../domain/questIndex";
import {
  getBcp47LocaleTag,
  LOCALE_DICTIONARIES,
  SPT_LOCALE_CODES,
  t,
} from "../i18n";
import {
  formatObjectiveTypeLabel,
  formatRewardDisplay,
  formatRewardTypeLabel,
  getEventBadgeDisplay,
} from "../i18n/labels";
import en from "../i18n/translations/en";
import type { QuestBranchDto, QuestTreeIndexResponseDto } from "../types/api";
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
          expect(
            value.includes(ph),
            `Placeholder ${ph} missing in ${code}.${key}`
          ).toBe(true);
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
    expect(getQuestStatusLabel(QuestStatus.AvailableForFinish, "en")).toBe(
      "Ready to Turn In"
    );
    expect(getQuestStatusLabel(QuestStatus.Success, "en")).toBe("Completed");
    expect(getQuestStatusLabel(QuestStatus.Fail, "en")).toBe("Failed");
    expect(getQuestStatusLabel(QuestStatus.FailRestartable, "en")).toBe(
      "Failed (Retry)"
    );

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
      traders: [
        { traderId: mechanicId, name: "Mechanic", quests: [q14, qOther, q1] },
      ],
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
});
