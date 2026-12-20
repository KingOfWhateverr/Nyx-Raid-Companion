import { getBcp47LocaleTag } from "../i18n";
import type {
  CashBalancesDto,
  RequiredItemInventoryStackDto,
  TaskStatusTraderInfoDto,
  TraderItemOfferDto,
  TraderOfferCostItemDto,
} from "../types/api";
import { TaskStatus } from "../types/api";
import {
  type BuiltTaskIndex,
  getTaskDisplayTitle,
  getTaskStatus,
  isTaskFailedStatus,
  type LiveStatusMaps,
} from "./taskIndex";

const ROUBLES_TPL = "5449016a4bdc2d6f028b456f";
const DOLLARS_TPL = "5696686a4bdc2da3298b456a";
const EUROS_TPL = "569668774bdc2da2298b4568";
const DOGTAG_USEC_TPL = "59f32c3b86f77472a31742f0";
const DOGTAG_BEAR_TPL = "59f32bb586f774757e1e8442";
const DOGTAG_PARENT_TPL = "55818b224bdc2dde698b456f";

export type TraderOfferReadiness =
  | "available_now"
  | "insufficient_cash"
  | "missing_barter_mats"
  | "loyalty_locked"
  | "task_locked"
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
  taskMet: boolean;
  requiredTaskTitle: string | null;
  canAffordBarter: boolean;
  canAffordCash: boolean;
  canAfford: boolean;
  costSummaries: EvaluatedTraderOfferCost[];
  primaryCostText: string;
  traderColor: string;
}

export interface EvaluateTraderOffersOptions {
  traderOffers?: Record<string, TraderItemOfferDto[]> | null;
  taskIndex: BuiltTaskIndex;
  statusMaps?: LiveStatusMaps | null;
  traderStatusById?: ReadonlyMap<string, TaskStatusTraderInfoDto> | null;
  inventoryStacks?: readonly RequiredItemInventoryStackDto[] | null;
  cashBalances?: CashBalancesDto | null;
  localeCode?: string | null;
}

const READINESS_RANK: Record<TraderOfferReadiness, number> = {
  available_now: 0,
  insufficient_cash: 1,
  missing_barter_mats: 2,
  loyalty_locked: 3,
  task_locked: 4,
  trader_locked: 5,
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
  traderStatusById?: ReadonlyMap<string, TaskStatusTraderInfoDto> | null
): TaskStatusTraderInfoDto | undefined {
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

const CUSTOM_TRADER_PALETTE = [
  "#38bdf8",
  "#fb7185",
  "#c084fc",
  "#34d399",
  "#fbbf24",
  "#f472b6",
  "#818cf8",
  "#2dd4bf",
];

function hashTraderId(value: string): number {
  let h = 2166136261;
  for (let i = 0; i < value.length; i++) {
    h ^= value.charCodeAt(i);
    h = Math.imul(h, 16777619);
  }
  return h >>> 0;
}

function resolveTraderColor(traderId: string, taskIndex: BuiltTaskIndex): string {
  const direct = taskIndex.traderColorById.get(traderId);
  if (direct) {
    return direct;
  }
  const norm = traderId.trim().toLowerCase();
  for (const [id, color] of taskIndex.traderColorById.entries()) {
    if (id.trim().toLowerCase() === norm) {
      return color;
    }
  }
  if (!norm) {
    return "#64748b";
  }
  const idx = hashTraderId(norm) % CUSTOM_TRADER_PALETTE.length;
  return CUSTOM_TRADER_PALETTE[idx] ?? "#64748b";
}

function isTaskUnlockMet(
  requiredTaskId: string | null | undefined,
  requiredTaskStage: string | null | undefined,
  taskIndex: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined
): { taskMet: boolean; requiredTaskTitle: string | null } {
  const tid = requiredTaskId?.trim();
  if (!tid) {
    return { taskMet: true, requiredTaskTitle: null };
  }

  const task = taskIndex.taskById.get(tid);
  const requiredTaskTitle = task ? getTaskDisplayTitle(task) : tid;
  const status = getTaskStatus(tid, statusMaps);
  const stageLower = (requiredTaskStage ?? "").trim().toLowerCase();

  if (stageLower === "fail" || stageLower === "failed" || stageLower === "onfail") {
    return {
      taskMet: isTaskFailedStatus(status),
      requiredTaskTitle,
    };
  }

  if (stageLower === "started" || stageLower === "accept" || stageLower === "onaccept") {
    const taskMet =
      status === TaskStatus.Started ||
      status === TaskStatus.AvailableForFinish ||
      status === TaskStatus.Success;
    return { taskMet, requiredTaskTitle };
  }

  return {
    taskMet: status === TaskStatus.Success,
    requiredTaskTitle,
  };
}

type OfferCurrencyKind = "RUB" | "USD" | "EUR";

function resolveCostCurrencyKind(cost: TraderOfferCostItemDto): OfferCurrencyKind | null {
  const tpl = (cost.templateId ?? "").trim().toLowerCase();
  if (tpl === ROUBLES_TPL) return "RUB";
  if (tpl === DOLLARS_TPL) return "USD";
  if (tpl === EUROS_TPL) return "EUR";
  if (cost.isCurrency) {
    const lbl = (cost.label ?? "").trim().toLowerCase();
    if (lbl === "roubles") return "RUB";
    if (lbl === "dollars") return "USD";
    if (lbl === "euros") return "EUR";
  }
  return null;
}

function buildNormalizedCostSignature(
  costs: readonly TraderOfferCostItemDto[] | null | undefined
): string {
  if (!costs || costs.length === 0) {
    return "";
  }
  return [...costs]
    .map((cost) => {
      const tpl = (cost.templateId ?? "").trim().toLowerCase();
      const count = cost.count ?? 0;
      const dogtagLvl =
        cost.dogtagMinLevel != null && cost.dogtagMinLevel > 0 ? cost.dogtagMinLevel : "";
      const dogtagSide = (cost.dogtagSide ?? "").trim().toLowerCase();
      return `${tpl}:${count}:${dogtagLvl}:${dogtagSide}`;
    })
    .sort()
    .join("+");
}

function resolveStackDogtagSide(stack: RequiredItemInventoryStackDto): "usec" | "bear" | null {
  const rawSide = (stack as { dogtagSide?: string | null }).dogtagSide?.trim().toLowerCase();
  if (rawSide === "usec" || rawSide === "bear") {
    return rawSide;
  }
  const tpl = stack.templateId?.trim().toLowerCase();
  if (tpl === DOGTAG_USEC_TPL) return "usec";
  if (tpl === DOGTAG_BEAR_TPL) return "bear";
  return null;
}

function stackMatchesOfferCost(
  cost: TraderOfferCostItemDto,
  costTplLower: string,
  stack: RequiredItemInventoryStackDto,
  stackTplLower: string
): boolean {
  const isGenericDogtagTpl = costTplLower === DOGTAG_PARENT_TPL;
  const tplMatches = isGenericDogtagTpl
    ? stackTplLower === DOGTAG_USEC_TPL ||
      stackTplLower === DOGTAG_BEAR_TPL ||
      stack.dogtagLevel != null ||
      (stack as { dogtagSide?: string | null }).dogtagSide != null
    : stackTplLower === costTplLower;
  if (!tplMatches) {
    return false;
  }

  const minDogtagLevel =
    cost.dogtagMinLevel != null && cost.dogtagMinLevel > 0 ? cost.dogtagMinLevel : 0;
  if (minDogtagLevel > 0 && (stack.dogtagLevel ?? -1) < minDogtagLevel) {
    return false;
  }

  const requiredSide = cost.dogtagSide?.trim().toLowerCase();
  if (requiredSide === "usec" || requiredSide === "bear") {
    const stackSide = resolveStackDogtagSide(stack);
    if (stackSide !== requiredSide) {
      return false;
    }
  }

  return true;
}

function resolveOfferRoubleEquivalent(offer: TraderItemOfferDto): number | null {
  if (
    typeof offer.roubleEquivalent === "number" &&
    Number.isFinite(offer.roubleEquivalent) &&
    offer.roubleEquivalent > 0
  ) {
    return offer.roubleEquivalent;
  }
  if (!offer.isBarter && offer.costs?.length === 1) {
    const single = offer.costs[0];
    if (resolveCostCurrencyKind(single) === "RUB") {
      return single.count;
    }
  }
  return null;
}

function resolveOfferCurrencyRank(offer: TraderItemOfferDto): number {
  if (!offer.isBarter && offer.costs?.length === 1) {
    const kind = resolveCostCurrencyKind(offer.costs[0]);
    if (kind === "RUB") return 0;
    if (kind === "USD") return 1;
    if (kind === "EUR") return 2;
  }
  return 3;
}

function sumOfferRawCostCount(offer: TraderItemOfferDto): number {
  let sum = 0;
  for (const c of offer.costs ?? []) {
    sum += c.count ?? 0;
  }
  return sum;
}

export function compareEvaluatedOffers(a: EvaluatedTraderOffer, b: EvaluatedTraderOffer): number {
  const rankDiff = READINESS_RANK[a.readiness] - READINESS_RANK[b.readiness];
  if (rankDiff !== 0) return rankDiff;

  const barterDiff = (a.offer.isBarter ? 1 : 0) - (b.offer.isBarter ? 1 : 0);
  if (barterDiff !== 0) return barterDiff;

  if (a.offer.loyaltyLevel !== b.offer.loyaltyLevel) {
    return a.offer.loyaltyLevel - b.offer.loyaltyLevel;
  }

  const roubleA = resolveOfferRoubleEquivalent(a.offer);
  const roubleB = resolveOfferRoubleEquivalent(b.offer);
  const hasRoubleA = roubleA !== null ? 0 : 1;
  const hasRoubleB = roubleB !== null ? 0 : 1;
  if (hasRoubleA !== hasRoubleB) {
    return hasRoubleA - hasRoubleB;
  }
  if (roubleA !== null && roubleB !== null && roubleA !== roubleB) {
    return roubleA - roubleB;
  }

  const currRankDiff = resolveOfferCurrencyRank(a.offer) - resolveOfferCurrencyRank(b.offer);
  if (currRankDiff !== 0) return currRankDiff;

  const rawSumDiff = sumOfferRawCostCount(a.offer) - sumOfferRawCostCount(b.offer);
  if (rawSumDiff !== 0) return rawSumDiff;

  const traderDiff = a.offer.traderName.localeCompare(b.offer.traderName);
  if (traderDiff !== 0) return traderDiff;

  const assortDiff = a.offer.assortId.localeCompare(b.offer.assortId);
  if (assortDiff !== 0) return assortDiff;

  return buildNormalizedCostSignature(a.offer.costs).localeCompare(
    buildNormalizedCostSignature(b.offer.costs)
  );
}

export function evaluateTraderOffersForTpls(
  tpls: readonly string[],
  options: EvaluateTraderOffersOptions,
  cashBalancesOverride?: CashBalancesDto | null
): EvaluatedTraderOffer[] {
  const { traderOffers, taskIndex, statusMaps, traderStatusById, inventoryStacks, localeCode } =
    options;
  const effectiveCashBalances =
    cashBalancesOverride !== undefined ? cashBalancesOverride : options.cashBalances;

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
      const costSig = buildNormalizedCostSignature(offer.costs);
      const reqTaskId = (offer.requiredTaskId ?? "").trim().toLowerCase();
      const reqStage = (offer.requiredTaskStage ?? "").trim().toLowerCase();
      const dedupeKey = `${offer.assortId.trim().toLowerCase()}|${offer.traderId.trim().toLowerCase()}|${offer.itemTpl.trim().toLowerCase()}|${offer.loyaltyLevel}|${reqTaskId}|${reqStage}|${costSig}`;
      if (seenOfferKeys.has(dedupeKey)) continue;
      seenOfferKeys.add(dedupeKey);
      matchedOffers.push(offer);
    }
  }

  if (matchedOffers.length === 0) {
    return [];
  }

  const baseStacks = (inventoryStacks ?? []).filter(
    (s) => s.count > 0 && Boolean(s.templateId?.trim())
  );

  const evaluated: EvaluatedTraderOffer[] = matchedOffers.map((offer) => {
    const traderStatus = resolveTraderStatus(offer.traderId, traderStatusById);
    const traderUnlocked = traderStatus
      ? Boolean(traderStatus.unlocked && !traderStatus.disabled)
      : true;
    const currentLoyaltyLevel = traderStatus ? traderStatus.loyaltyLevel : 1;
    const loyaltyMet = currentLoyaltyLevel >= offer.loyaltyLevel;

    const { taskMet, requiredTaskTitle } = isTaskUnlockMet(
      offer.requiredTaskId,
      offer.requiredTaskStage,
      taskIndex,
      statusMaps
    );

    // Per-offer mutable stack & currency pools so multiple cost rows on the same offer
    // deduct claimed quantities instead of double-counting the same stack.
    const offerStackPool = baseStacks.map((stack, idx) => ({
      stack,
      tplLower: stack.templateId.trim().toLowerCase(),
      remaining: stack.count,
      idx,
    }));

    const cashPool: Record<OfferCurrencyKind, number> | null =
      effectiveCashBalances != null
        ? {
            RUB: Math.max(0, effectiveCashBalances.rub ?? 0),
            USD: Math.max(0, effectiveCashBalances.usd ?? 0),
            EUR: Math.max(0, effectiveCashBalances.eur ?? 0),
          }
        : null;

    const rawCosts = offer.costs ?? [];
    const costIndices = rawCosts.map((_, idx) => idx);
    // Claim stricter cost rows first (dogtag side + higher dogtag min level) while preserving output row order.
    costIndices.sort((idxA, idxB) => {
      const a = rawCosts[idxA];
      const b = rawCosts[idxB];
      const sideSpecA = a.dogtagSide?.trim() ? 1 : 0;
      const sideSpecB = b.dogtagSide?.trim() ? 1 : 0;
      if (sideSpecB !== sideSpecA) return sideSpecB - sideSpecA;
      const lvlA = a.dogtagMinLevel ?? 0;
      const lvlB = b.dogtagMinLevel ?? 0;
      if (lvlB !== lvlA) return lvlB - lvlA;
      return idxA - idxB;
    });

    const costSummaries: EvaluatedTraderOfferCost[] = new Array(rawCosts.length);

    for (const rowIdx of costIndices) {
      const cost = rawCosts[rowIdx];
      const costTplLower = (cost.templateId ?? "").trim().toLowerCase();
      const currencyKind = resolveCostCurrencyKind(cost);
      const isCurrencyRow = Boolean(cost.isCurrency || currencyKind !== null);
      const requiredCount = Math.max(0, cost.count ?? 0);

      let ownedCount = 0;
      let hasCurrencyStackMatch = false;

      if (currencyKind !== null && cashPool !== null) {
        const stackCandidates = costTplLower
          ? offerStackPool.filter(
              (entry) =>
                entry.remaining > 0 &&
                stackMatchesOfferCost(cost, costTplLower, entry.stack, entry.tplLower)
            )
          : [];
        const stackAvailable = stackCandidates.reduce((sum, e) => sum + e.remaining, 0);
        const cashAvailable = cashPool[currencyKind];
        ownedCount = Math.max(stackAvailable, cashAvailable);

        const toDeduct = Math.min(requiredCount, ownedCount);
        cashPool[currencyKind] = Math.max(0, cashPool[currencyKind] - toDeduct);
        let stackDeduct = Math.min(toDeduct, stackAvailable);
        for (const entry of stackCandidates) {
          if (stackDeduct <= 0) break;
          const take = Math.min(stackDeduct, entry.remaining);
          entry.remaining -= take;
          stackDeduct -= take;
        }
      } else if (costTplLower) {
        const matchingEntries = offerStackPool.filter(
          (entry) =>
            entry.remaining > 0 &&
            stackMatchesOfferCost(cost, costTplLower, entry.stack, entry.tplLower)
        );
        if (isCurrencyRow && matchingEntries.length > 0) {
          hasCurrencyStackMatch = true;
        }
        // Consume lowest qualifying dogtag level first so higher-level dogtags remain free for stricter rows
        matchingEntries.sort((a, b) => {
          const dogA = a.stack.dogtagLevel ?? -1;
          const dogB = b.stack.dogtagLevel ?? -1;
          if (dogA !== dogB) return dogA - dogB;
          return a.idx - b.idx;
        });

        ownedCount = matchingEntries.reduce((sum, entry) => sum + entry.remaining, 0);
        let toDeduct = Math.min(requiredCount, ownedCount);
        for (const entry of matchingEntries) {
          if (toDeduct <= 0) break;
          const take = Math.min(toDeduct, entry.remaining);
          entry.remaining -= take;
          toDeduct -= take;
        }
      }

      const met =
        isCurrencyRow && cashPool === null && !hasCurrencyStackMatch
          ? true
          : ownedCount >= requiredCount;

      costSummaries[rowIdx] = {
        cost,
        templateId: cost.templateId,
        label: cost.label?.trim() || cost.templateId,
        count: cost.count,
        isCurrency: isCurrencyRow,
        dogtagMinLevel: cost.dogtagMinLevel ?? null,
        dogtagSide: cost.dogtagSide ?? null,
        ownedCount,
        met,
        formattedText: formatSingleTraderOfferCost(cost, localeCode),
      };
    }

    const canAffordBarter = costSummaries.filter((c) => !c.isCurrency).every((c) => c.met === true);
    const canAffordCash = costSummaries.filter((c) => c.isCurrency).every((c) => c.met === true);
    const canAfford = canAffordBarter && canAffordCash;

    let readiness: TraderOfferReadiness;
    if (!traderUnlocked) {
      readiness = "trader_locked";
    } else if (!loyaltyMet) {
      readiness = "loyalty_locked";
    } else if (!taskMet) {
      readiness = "task_locked";
    } else if (!canAfford) {
      readiness = !canAffordBarter ? "missing_barter_mats" : "insufficient_cash";
    } else {
      readiness = "available_now";
    }

    const resolvedTraderName =
      offer.traderName?.trim() || taskIndex.traderById.get(offer.traderId)?.name || offer.traderId;
    const normalizedOffer =
      resolvedTraderName === offer.traderName
        ? offer
        : { ...offer, traderName: resolvedTraderName };

    return {
      offer: normalizedOffer,
      readiness,
      traderUnlocked,
      loyaltyMet,
      taskMet,
      requiredTaskTitle,
      canAffordBarter,
      canAffordCash,
      canAfford,
      costSummaries,
      primaryCostText: formatTraderOfferCostSummary(rawCosts, localeCode),
      traderColor: resolveTraderColor(offer.traderId, taskIndex),
    };
  });

  evaluated.sort(compareEvaluatedOffers);

  return evaluated;
}

export const evaluateTraderOffers = evaluateTraderOffersForTpls;
