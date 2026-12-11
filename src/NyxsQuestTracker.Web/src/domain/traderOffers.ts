import { getBcp47LocaleTag } from "../i18n";
import type {
  QuestStatusTraderInfoDto,
  RequiredItemInventoryStackDto,
  TraderItemOfferDto,
  TraderOfferCostItemDto,
} from "../types/api";
import { QuestStatus } from "../types/api";
import {
  type BuiltQuestIndex,
  getQuestDisplayTitle,
  getQuestStatus,
  type LiveStatusMaps,
} from "./questIndex";

const ROUBLES_TPL = "5449016a4bdc2d6f028b456f";
const DOLLARS_TPL = "5696686a4bdc2da3298b456a";
const EUROS_TPL = "569668774bdc2da2298b4568";

export type TraderOfferReadiness =
  | "available_now"
  | "missing_barter_mats"
  | "loyalty_locked"
  | "quest_locked"
  | "trader_locked";

export interface EvaluatedTraderOfferCost {
  cost: TraderOfferCostItemDto;
  templateId: string;
  label: string;
  count: number;
  isCurrency: boolean;
  dogtagMinLevel: number | null;
  dogtagSide: string | null;
  ownedCount: number;
  met: boolean;
  formattedText: string;
}

export interface EvaluatedTraderOffer {
  offer: TraderItemOfferDto;
  readiness: TraderOfferReadiness;
  traderUnlocked: boolean;
  loyaltyMet: boolean;
  questMet: boolean;
  requiredQuestTitle: string | null;
  canAffordBarter: boolean;
  costSummaries: EvaluatedTraderOfferCost[];
  primaryCostText: string;
  traderColor: string;
}

export interface EvaluateTraderOffersOptions {
  traderOffers?: Record<string, TraderItemOfferDto[]> | null;
  questIndex: BuiltQuestIndex;
  statusMaps?: LiveStatusMaps | null;
  traderStatusById?: ReadonlyMap<string, QuestStatusTraderInfoDto> | null;
  inventoryStacks?: readonly RequiredItemInventoryStackDto[] | null;
  localeCode?: string | null;
}

const READINESS_RANK: Record<TraderOfferReadiness, number> = {
  available_now: 0,
  missing_barter_mats: 1,
  loyalty_locked: 2,
  quest_locked: 3,
  trader_locked: 4,
};

const normalizedOfferMapCache = new WeakMap<
  Record<string, TraderItemOfferDto[]>,
  Map<string, TraderItemOfferDto[]>
>();

function getNormalizedOffersMap(
  traderOffers: Record<string, TraderItemOfferDto[]>
): Map<string, TraderItemOfferDto[]> {
  const cached = normalizedOfferMapCache.get(traderOffers);
  if (cached) {
    return cached;
  }
  const map = new Map<string, TraderItemOfferDto[]>();
  for (const [rawKey, offers] of Object.entries(traderOffers)) {
    if (!Array.isArray(offers) || offers.length === 0) continue;
    const normKey = rawKey.trim().toLowerCase();
    if (!normKey) continue;
    const existing = map.get(normKey);
    if (existing) {
      existing.push(...offers);
    } else {
      map.set(normKey, [...offers]);
    }
  }
  normalizedOfferMapCache.set(traderOffers, map);
  return map;
}

function formatSingleTraderOfferCost(
  cost: TraderOfferCostItemDto,
  localeCode?: string | null
): string {
  const formattedCount = new Intl.NumberFormat(getBcp47LocaleTag(localeCode)).format(cost.count);
  const tpl = (cost.templateId ?? "").trim().toLowerCase();
  const label = cost.label?.trim() || cost.templateId;
  const labelLower = label.toLowerCase();

  if (tpl === ROUBLES_TPL || (cost.isCurrency && labelLower === "roubles")) {
    return `₽${formattedCount}`;
  }
  if (tpl === DOLLARS_TPL || (cost.isCurrency && labelLower === "dollars")) {
    return `$${formattedCount}`;
  }
  if (tpl === EUROS_TPL || (cost.isCurrency && labelLower === "euros")) {
    return `€${formattedCount}`;
  }

  const hasLevelTag = /\blv\.?\s*\d+|\blevel\s*\d+/i.test(label);
  const dogtagSuffix =
    cost.dogtagMinLevel != null && cost.dogtagMinLevel > 0 && !hasLevelTag
      ? ` (Lv ${cost.dogtagMinLevel}+)`
      : "";
  return `${formattedCount}× ${label}${dogtagSuffix}`;
}

export function formatTraderOfferCostSummary(
  costs: readonly TraderOfferCostItemDto[],
  localeCode?: string | null
): string {
  if (!costs || costs.length === 0) {
    return "";
  }
  return costs.map((cost) => formatSingleTraderOfferCost(cost, localeCode)).join(" + ");
}

function resolveTraderStatus(
  traderId: string,
  traderStatusById?: ReadonlyMap<string, QuestStatusTraderInfoDto> | null
): QuestStatusTraderInfoDto | undefined {
  if (!traderStatusById || traderStatusById.size === 0) {
    return undefined;
  }
  const direct = traderStatusById.get(traderId);
  if (direct) {
    return direct;
  }
  const norm = traderId.trim().toLowerCase();
  for (const info of traderStatusById.values()) {
    if (info.traderId.trim().toLowerCase() === norm) {
      return info;
    }
  }
  return undefined;
}

function resolveTraderColor(traderId: string, questIndex: BuiltQuestIndex): string {
  const direct = questIndex.traderColorById.get(traderId);
  if (direct) {
    return direct;
  }
  const norm = traderId.trim().toLowerCase();
  for (const [id, color] of questIndex.traderColorById.entries()) {
    if (id.trim().toLowerCase() === norm) {
      return color;
    }
  }
  return "#64748b";
}

function isQuestUnlockMet(
  requiredQuestId: string | null | undefined,
  requiredQuestStage: string | null | undefined,
  questIndex: BuiltQuestIndex,
  statusMaps: LiveStatusMaps | null | undefined
): { questMet: boolean; requiredQuestTitle: string | null } {
  const qid = requiredQuestId?.trim();
  if (!qid) {
    return { questMet: true, requiredQuestTitle: null };
  }

  const quest = questIndex.questById.get(qid);
  const requiredQuestTitle = quest ? getQuestDisplayTitle(quest) : qid;
  const status = getQuestStatus(qid, statusMaps);
  const stageLower = (requiredQuestStage ?? "").trim().toLowerCase();

  if (stageLower === "started" || stageLower === "accept" || stageLower === "onaccept") {
    const questMet =
      status === QuestStatus.Started ||
      status === QuestStatus.AvailableForFinish ||
      status === QuestStatus.Success;
    return { questMet, requiredQuestTitle };
  }

  return {
    questMet: status === QuestStatus.Success,
    requiredQuestTitle,
  };
}

function indexInventoryStacksByTpl(
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined
): Map<string, RequiredItemInventoryStackDto[]> {
  const byTpl = new Map<string, RequiredItemInventoryStackDto[]>();
  for (const stack of inventoryStacks ?? []) {
    if (stack.count <= 0) continue;
    const tpl = stack.templateId?.trim().toLowerCase();
    if (!tpl) continue;
    const bucket = byTpl.get(tpl);
    if (bucket) {
      bucket.push(stack);
    } else {
      byTpl.set(tpl, [stack]);
    }
  }
  return byTpl;
}

function countMatchingCostInStacks(
  cost: TraderOfferCostItemDto,
  stacksByTpl: ReadonlyMap<string, readonly RequiredItemInventoryStackDto[]>
): number {
  const tpl = cost.templateId?.trim().toLowerCase();
  if (!tpl) return 0;
  const stacks = stacksByTpl.get(tpl);
  if (!stacks || stacks.length === 0) return 0;

  const minDogtagLevel =
    cost.dogtagMinLevel != null && cost.dogtagMinLevel > 0 ? cost.dogtagMinLevel : 0;

  let owned = 0;
  for (const stack of stacks) {
    if (minDogtagLevel > 0 && (stack.dogtagLevel ?? -1) < minDogtagLevel) {
      continue;
    }
    owned += stack.count;
  }
  return owned;
}

export function evaluateTraderOffersForTpls(
  tpls: readonly string[],
  options: EvaluateTraderOffersOptions
): EvaluatedTraderOffer[] {
  const { traderOffers, questIndex, statusMaps, traderStatusById, inventoryStacks, localeCode } =
    options;
  if (!traderOffers || tpls.length === 0) {
    return [];
  }

  const normalizedTpls = Array.from(
    new Set(tpls.map((t) => t.trim().toLowerCase()).filter(Boolean))
  );
  if (normalizedTpls.length === 0) {
    return [];
  }

  const offersMap = getNormalizedOffersMap(traderOffers);
  if (offersMap.size === 0) {
    return [];
  }

  const seenOfferKeys = new Set<string>();
  const matchedOffers: TraderItemOfferDto[] = [];

  for (const tpl of normalizedTpls) {
    const list = offersMap.get(tpl);
    if (!list || list.length === 0) continue;
    for (const offer of list) {
      const dedupeKey = `${offer.assortId.trim().toLowerCase()}|${offer.traderId.trim().toLowerCase()}|${offer.itemTpl.trim().toLowerCase()}`;
      if (seenOfferKeys.has(dedupeKey)) continue;
      seenOfferKeys.add(dedupeKey);
      matchedOffers.push(offer);
    }
  }

  if (matchedOffers.length === 0) {
    return [];
  }

  const stacksByTpl = indexInventoryStacksByTpl(inventoryStacks);
  const evaluated: EvaluatedTraderOffer[] = matchedOffers.map((offer) => {
    const traderStatus = resolveTraderStatus(offer.traderId, traderStatusById);
    const traderUnlocked = traderStatus
      ? Boolean(traderStatus.unlocked && !traderStatus.disabled)
      : true;
    const currentLoyaltyLevel = traderStatus ? traderStatus.loyaltyLevel : 1;
    const loyaltyMet = currentLoyaltyLevel >= offer.loyaltyLevel;

    const { questMet, requiredQuestTitle } = isQuestUnlockMet(
      offer.requiredQuestId,
      offer.requiredQuestStage,
      questIndex,
      statusMaps
    );

    const rawCosts = offer.costs ?? [];
    const costSummaries: EvaluatedTraderOfferCost[] = rawCosts.map((cost) => {
      const ownedCount = countMatchingCostInStacks(cost, stacksByTpl);
      return {
        cost,
        templateId: cost.templateId,
        label: cost.label?.trim() || cost.templateId,
        count: cost.count,
        isCurrency: cost.isCurrency,
        dogtagMinLevel: cost.dogtagMinLevel ?? null,
        dogtagSide: cost.dogtagSide ?? null,
        ownedCount,
        met: ownedCount >= cost.count,
        formattedText: formatSingleTraderOfferCost(cost, localeCode),
      };
    });

    const canAffordBarter = offer.isBarter ? costSummaries.every((c) => c.met) : true;

    let readiness: TraderOfferReadiness;
    if (!traderUnlocked) {
      readiness = "trader_locked";
    } else if (!loyaltyMet) {
      readiness = "loyalty_locked";
    } else if (!questMet) {
      readiness = "quest_locked";
    } else if (offer.isBarter && !canAffordBarter) {
      readiness = "missing_barter_mats";
    } else {
      readiness = "available_now";
    }

    const resolvedTraderName =
      offer.traderName?.trim() || questIndex.traderById.get(offer.traderId)?.name || offer.traderId;
    const normalizedOffer =
      resolvedTraderName === offer.traderName
        ? offer
        : { ...offer, traderName: resolvedTraderName };

    return {
      offer: normalizedOffer,
      readiness,
      traderUnlocked,
      loyaltyMet,
      questMet,
      requiredQuestTitle,
      canAffordBarter,
      costSummaries,
      primaryCostText: formatTraderOfferCostSummary(rawCosts, localeCode),
      traderColor: resolveTraderColor(offer.traderId, questIndex),
    };
  });

  evaluated.sort((a, b) => {
    const rankDiff = READINESS_RANK[a.readiness] - READINESS_RANK[b.readiness];
    if (rankDiff !== 0) return rankDiff;

    const barterDiff = (a.offer.isBarter ? 1 : 0) - (b.offer.isBarter ? 1 : 0);
    if (barterDiff !== 0) return barterDiff;

    if (a.offer.loyaltyLevel !== b.offer.loyaltyLevel) {
      return a.offer.loyaltyLevel - b.offer.loyaltyLevel;
    }

    if (
      !a.offer.isBarter &&
      !b.offer.isBarter &&
      a.offer.costs.length === 1 &&
      b.offer.costs.length === 1 &&
      a.offer.costs[0].templateId.trim().toLowerCase() ===
        b.offer.costs[0].templateId.trim().toLowerCase()
    ) {
      const costDiff = a.offer.costs[0].count - b.offer.costs[0].count;
      if (costDiff !== 0) return costDiff;
    }

    const traderDiff = a.offer.traderName.localeCompare(b.offer.traderName);
    if (traderDiff !== 0) return traderDiff;

    return a.offer.assortId.localeCompare(b.offer.assortId);
  });

  return evaluated;
}
