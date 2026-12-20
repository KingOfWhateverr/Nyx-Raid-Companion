import type { JSX } from "preact";
import { useMemo, useState } from "preact/hooks";
import {
  compareEvaluatedOffers,
  type EvaluatedTraderOffer,
  type EvaluateTraderOffersOptions,
  evaluateTraderOffersForTpls,
  type TraderOfferReadiness,
} from "../domain/traderOffers";
import { formatNumber, type Translator } from "../i18n";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, useAppStore } from "../state/store";
import type { CashBalancesDto } from "../types/api";

const ROUBLES_TPL = "5449016a4bdc2d6f028b456f";
const DOLLARS_TPL = "5696686a4bdc2da3298b456a";
const EUROS_TPL = "569668774bdc2da2298b4568";

export interface TraderOffersBadgeProps {
  offers?: readonly EvaluatedTraderOffer[];
  tpls?: readonly string[];
  evaluateOptions?: EvaluateTraderOffersOptions;
  cashBalances?: CashBalancesDto | null;
  requiresFir?: boolean;
  compact?: boolean;
  maxVisible?: number;
  onOpenTask?: (taskId: string) => void;
}

function tr(
  t: Translator,
  key: string,
  englishFallback: string,
  params?: Record<string, string | number>
): string {
  const res = (t as unknown as (k: string, p?: Record<string, string | number>) => string)(
    key,
    params
  );
  if (res !== key) {
    return res;
  }
  if (!params) {
    return englishFallback;
  }
  return englishFallback.replace(/\{([a-zA-Z0-9_]+)\}/g, (full, k: string) =>
    Object.hasOwn(params, k) ? String(params[k]) : full
  );
}

function resolveCurrencyBalance(
  templateId: string,
  label: string,
  isCurrency: boolean,
  cashBalances: CashBalancesDto
): number | null {
  const tpl = templateId.trim().toLowerCase();
  const lbl = label.trim().toLowerCase();
  if (tpl === ROUBLES_TPL || (isCurrency && lbl === "roubles")) {
    return Math.max(0, cashBalances.rub ?? 0);
  }
  if (tpl === DOLLARS_TPL || (isCurrency && lbl === "dollars")) {
    return Math.max(0, cashBalances.usd ?? 0);
  }
  if (tpl === EUROS_TPL || (isCurrency && lbl === "euros")) {
    return Math.max(0, cashBalances.eur ?? 0);
  }
  return null;
}

function applyCashBalancesToEvaluatedOffers(
  offers: readonly EvaluatedTraderOffer[],
  cashBalances: CashBalancesDto | null | undefined
): readonly EvaluatedTraderOffer[] {
  if (!cashBalances || offers.length === 0) {
    return offers;
  }

  let changed = false;
  const reconciled = offers.map((item) => {
    const hasCurrencyCost =
      !item.offer.isBarter ||
      item.costSummaries.some(
        (c) => resolveCurrencyBalance(c.templateId, c.label, c.isCurrency, cashBalances) !== null
      );
    if (!hasCurrencyCost) {
      return item;
    }
    const pool: CashBalancesDto = {
      rub: Math.max(0, cashBalances.rub ?? 0),
      usd: Math.max(0, cashBalances.usd ?? 0),
      eur: Math.max(0, cashBalances.eur ?? 0),
    };
    let rowChanged = false;
    const nextCosts = item.costSummaries.map((c) => {
      const bal = resolveCurrencyBalance(c.templateId, c.label, c.isCurrency, pool);
      if (bal === null) {
        return c;
      }
      const ownedCount = Math.max(c.ownedCount, bal);
      const met = ownedCount >= c.count;
      const toDeduct = Math.min(c.count, bal);
      const tpl = c.templateId.trim().toLowerCase();
      const lbl = c.label.trim().toLowerCase();
      if (tpl === ROUBLES_TPL || (c.isCurrency && lbl === "roubles")) {
        pool.rub = Math.max(0, pool.rub - toDeduct);
      } else if (tpl === DOLLARS_TPL || (c.isCurrency && lbl === "dollars")) {
        pool.usd = Math.max(0, pool.usd - toDeduct);
      } else if (tpl === EUROS_TPL || (c.isCurrency && lbl === "euros")) {
        pool.eur = Math.max(0, pool.eur - toDeduct);
      }
      if (ownedCount === c.ownedCount && met === c.met) {
        return c;
      }
      rowChanged = true;
      return { ...c, ownedCount, met };
    });

    const canAffordBarter = nextCosts.filter((c) => !c.isCurrency).every((c) => c.met);
    const canAffordCash = nextCosts.filter((c) => c.isCurrency).every((c) => c.met);
    const canAfford = canAffordBarter && canAffordCash;
    const nextReadiness: TraderOfferReadiness = !item.traderUnlocked
      ? "trader_locked"
      : !item.loyaltyMet
        ? "loyalty_locked"
        : !item.taskMet
          ? "task_locked"
          : !canAfford
            ? !canAffordBarter
              ? "missing_barter_mats"
              : "insufficient_cash"
            : "available_now";

    if (
      !rowChanged &&
      canAffordBarter === item.canAffordBarter &&
      canAffordCash === item.canAffordCash &&
      nextReadiness === item.readiness
    ) {
      return item;
    }
    changed = true;
    return {
      ...item,
      costSummaries: nextCosts,
      canAffordBarter,
      canAffordCash,
      canAfford,
      readiness: nextReadiness,
    };
  });

  if (!changed) {
    return offers;
  }
  return [...reconciled].sort(compareEvaluatedOffers);
}

function getReadinessDisplay(
  item: EvaluatedTraderOffer,
  t: Translator
): { label: string; cssClass: string } {
  const readiness: TraderOfferReadiness = item.readiness;
  switch (readiness) {
    case "available_now":
      return {
        label: item.offer.isBarter
          ? t("traderOffer.barterReady")
          : tr(t, "traderOffer.canBuy", "Can Buy"),
        cssClass: "is-ready",
      };
    case "insufficient_cash":
      return {
        label: tr(t, "traderOffer.insufficientCash", "Insufficient Cash"),
        cssClass: "is-insufficient-cash is-warn",
      };
    case "missing_barter_mats":
      return {
        label: t("traderOffer.needsMats"),
        cssClass: "is-warn",
      };
    case "loyalty_locked":
      return {
        label: t("traderOffer.needsLl", { level: item.offer.loyaltyLevel }),
        cssClass: "is-locked",
      };
    case "task_locked":
      return {
        label: t("traderOffer.questLocked"),
        cssClass: "is-task-locked",
      };
    case "trader_locked":
      return {
        label: t("traderOffer.traderLocked"),
        cssClass: "is-locked",
      };
  }
}

function getRowCardClass(readiness: TraderOfferReadiness): string {
  switch (readiness) {
    case "available_now":
      return "is-ready";
    case "insufficient_cash":
      return "is-insufficient-cash is-warn";
    case "missing_barter_mats":
      return "is-warn";
    case "task_locked":
      return "is-task-locked";
    case "loyalty_locked":
    case "trader_locked":
      return "is-locked";
  }
}

export function TraderOffersBadge({
  offers: providedOffers,
  tpls,
  evaluateOptions,
  cashBalances,
  requiresFir = false,
  compact = false,
  maxVisible = 3,
  onOpenTask,
}: TraderOffersBadgeProps): JSX.Element | null {
  const { locale, t } = useTranslation();
  const { meta } = useAppStore();
  const traderPurchasesAreFir =
    meta?.traderPurchasesAreFir === true || meta?.traderPurchasesAreFoundInRaid === true;
  const [expanded, setExpanded] = useState(false);

  const offers = useMemo(() => {
    if (providedOffers !== undefined) {
      return applyCashBalancesToEvaluatedOffers(providedOffers, cashBalances);
    }
    if (tpls && tpls.length > 0 && evaluateOptions) {
      return evaluateTraderOffersForTpls(
        tpls,
        {
          ...evaluateOptions,
          cashBalances: cashBalances !== undefined ? cashBalances : evaluateOptions.cashBalances,
        },
        cashBalances
      );
    }
    return [];
  }, [providedOffers, tpls, evaluateOptions, cashBalances]);

  if (!offers || offers.length === 0) {
    return null;
  }

  const cap = Math.max(1, maxVisible);
  const visibleOffers = expanded ? offers : offers.slice(0, cap);
  const hiddenCount = Math.max(0, offers.length - visibleOffers.length);

  return (
    <div class={`nrc-trader-offers-card ${compact ? "is-compact" : ""}`}>
      {!compact && (
        <div class="nrc-trader-offers-head">
          <span>{t("traderOffer.heading", { count: formatNumber(offers.length, locale) })}</span>
        </div>
      )}

      <div class="nrc-trader-offers-list">
        {visibleOffers.map((item) => {
          const { offer } = item;
          const readinessDisplay = getReadinessDisplay(item, t);
          const reqTaskId = offer.requiredTaskId?.trim() || null;
          const barterTitle =
            offer.isBarter && item.costSummaries.length > 0
              ? item.costSummaries
                  .map(
                    (c) =>
                      `${c.formattedText} (${formatNumber(c.ownedCount, locale)}/${formatNumber(c.count, locale)})`
                  )
                  .join(" + ")
              : item.primaryCostText;

          return (
            <div
              key={`${offer.traderId}|${offer.assortId}|${offer.itemTpl}`}
              class={`nrc-trader-offer-row ${getRowCardClass(item.readiness)}`}
            >
              <div class="nrc-trader-offer-main">
                <span class="nrc-trader-offer-trader">
                  <span class="nrc-trader-dot" style={{ backgroundColor: item.traderColor }} />
                  <strong>{offer.traderName}</strong>
                  {offer.isRotatingStock && (
                    <span class="nrc-tag nrc-text-xs">
                      {tr(t, "traderOffer.liveStock", "Live Stock")}
                    </span>
                  )}
                  <span
                    class={`nrc-trader-offer-ll nrc-mono ${item.loyaltyMet ? "is-met" : "is-unmet"}`}
                  >
                    {t("traderOffer.llTag", { level: offer.loyaltyLevel })}
                  </span>
                </span>

                <span class="nrc-trader-offer-cost">
                  <span class={`nrc-trader-offer-type ${offer.isBarter ? "is-barter" : "is-cash"}`}>
                    {offer.isBarter ? t("traderOffer.barterTag") : t("traderOffer.cashTag")}
                  </span>
                  {item.primaryCostText && (
                    <span class="nrc-mono nrc-trader-offer-price" title={barterTitle}>
                      {item.primaryCostText}
                    </span>
                  )}
                </span>
              </div>

              <div class="nrc-trader-offer-meta">
                <span class={`nrc-tag nrc-offer-status-pill ${readinessDisplay.cssClass}`}>
                  {readinessDisplay.label}
                </span>

                {offer.buyRestrictionMax != null && offer.buyRestrictionMax > 0 && (
                  <span class="nrc-trader-offer-limit nrc-mono">
                    {t("traderOffer.limitPerReset", {
                      max: formatNumber(offer.buyRestrictionMax, locale),
                    })}
                  </span>
                )}

                {!item.taskMet && reqTaskId && (
                  <button
                    type="button"
                    class="nrc-link-chip nrc-trader-offer-task"
                    onKeyDown={(e) => {
                      if (e.key === "Enter" || e.key === " ") {
                        e.stopPropagation();
                      }
                    }}
                    onClick={(e) => {
                      e.stopPropagation();
                      if (onOpenTask) {
                        onOpenTask(reqTaskId);
                      } else {
                        appStore.openTaskDrawer(reqTaskId);
                      }
                    }}
                  >
                    {item.requiredTaskTitle ?? reqTaskId}
                  </button>
                )}
              </div>

              {!compact && offer.isBarter && item.costSummaries.length > 0 && (
                <div class="nrc-trader-offer-mats">
                  {item.costSummaries.map((cost, idx) => (
                    <span
                      key={`${offer.assortId}-${cost.templateId}-${idx}`}
                      class={`nrc-trader-offer-mat-pill nrc-mono ${cost.met ? "is-met" : "is-missing"}`}
                    >
                      <span>{cost.label}</span>
                      <span>
                        {formatNumber(cost.ownedCount, locale)}/{formatNumber(cost.count, locale)}
                      </span>
                    </span>
                  ))}
                </div>
              )}
            </div>
          );
        })}
      </div>

      {offers.length > cap && (
        <button
          type="button"
          class="nrc-trader-offers-more"
          onKeyDown={(e) => {
            if (e.key === "Enter" || e.key === " ") {
              e.stopPropagation();
            }
          }}
          onClick={(e) => {
            e.stopPropagation();
            setExpanded((v) => !v);
          }}
        >
          {expanded
            ? t("traderOffer.showFewer")
            : t("traderOffer.showMore", { count: formatNumber(hiddenCount, locale) })}
        </button>
      )}

      {requiresFir && !traderPurchasesAreFir && (
        <div class="nrc-trader-offers-fir-note">{t("traderOffer.nonFirWarning")}</div>
      )}
    </div>
  );
}
