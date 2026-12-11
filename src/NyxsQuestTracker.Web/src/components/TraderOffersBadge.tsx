import type { JSX } from "preact";
import { useState } from "preact/hooks";
import type { EvaluatedTraderOffer, TraderOfferReadiness } from "../domain/traderOffers";
import { formatNumber, type Translator } from "../i18n";
import { useTranslation } from "../i18n/useTranslation";
import { appStore } from "../state/store";

export interface TraderOffersBadgeProps {
  offers: readonly EvaluatedTraderOffer[];
  requiresFir?: boolean;
  compact?: boolean;
  maxVisible?: number;
  onOpenQuest?: (questId: string) => void;
}

function getReadinessDisplay(
  item: EvaluatedTraderOffer,
  t: Translator
): { label: string; cssClass: string } {
  const readiness: TraderOfferReadiness = item.readiness;
  switch (readiness) {
    case "available_now":
      return {
        label: item.offer.isBarter ? t("traderOffer.barterReady") : t("traderOffer.buyNow"),
        cssClass: "is-ready",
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
    case "quest_locked":
      return {
        label: t("traderOffer.questLocked"),
        cssClass: "is-quest-locked",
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
    case "missing_barter_mats":
      return "is-warn";
    case "quest_locked":
      return "is-quest-locked";
    case "loyalty_locked":
    case "trader_locked":
      return "is-locked";
  }
}

export function TraderOffersBadge({
  offers,
  requiresFir = false,
  compact = false,
  maxVisible = 3,
  onOpenQuest,
}: TraderOffersBadgeProps): JSX.Element | null {
  const { locale, t } = useTranslation();
  const [expanded, setExpanded] = useState(false);

  if (!offers || offers.length === 0) {
    return null;
  }

  const cap = Math.max(1, maxVisible);
  const visibleOffers = expanded ? offers : offers.slice(0, cap);
  const hiddenCount = Math.max(0, offers.length - visibleOffers.length);

  return (
    <div class={`nqt-trader-offers-card ${compact ? "is-compact" : ""}`}>
      {!compact && (
        <div class="nqt-trader-offers-head">
          <span>{t("traderOffer.heading", { count: formatNumber(offers.length, locale) })}</span>
        </div>
      )}

      <div class="nqt-trader-offers-list">
        {visibleOffers.map((item) => {
          const { offer } = item;
          const readinessDisplay = getReadinessDisplay(item, t);
          const reqQuestId = offer.requiredQuestId?.trim() || null;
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
              class={`nqt-trader-offer-row ${getRowCardClass(item.readiness)}`}
            >
              <div class="nqt-trader-offer-main">
                <span class="nqt-trader-offer-trader">
                  <span class="nqt-trader-dot" style={{ backgroundColor: item.traderColor }} />
                  <strong>{offer.traderName}</strong>
                  <span
                    class={`nqt-trader-offer-ll nqt-mono ${item.loyaltyMet ? "is-met" : "is-unmet"}`}
                  >
                    {t("traderOffer.llTag", { level: offer.loyaltyLevel })}
                  </span>
                </span>

                <span class="nqt-trader-offer-cost">
                  <span class={`nqt-trader-offer-type ${offer.isBarter ? "is-barter" : "is-cash"}`}>
                    {offer.isBarter ? t("traderOffer.barterTag") : t("traderOffer.cashTag")}
                  </span>
                  {item.primaryCostText && (
                    <span class="nqt-mono nqt-trader-offer-price" title={barterTitle}>
                      {item.primaryCostText}
                    </span>
                  )}
                </span>
              </div>

              <div class="nqt-trader-offer-meta">
                <span class={`nqt-trader-offer-status ${readinessDisplay.cssClass}`}>
                  {readinessDisplay.label}
                </span>

                {offer.buyRestrictionMax != null && offer.buyRestrictionMax > 0 && (
                  <span class="nqt-trader-offer-limit nqt-mono">
                    {t("traderOffer.limitPerReset", {
                      max: formatNumber(offer.buyRestrictionMax, locale),
                    })}
                  </span>
                )}

                {!item.questMet && reqQuestId && (
                  <button
                    type="button"
                    class="nqt-link-chip nqt-trader-offer-quest"
                    onClick={(e) => {
                      e.stopPropagation();
                      if (onOpenQuest) {
                        onOpenQuest(reqQuestId);
                      } else {
                        appStore.openQuestDrawer(reqQuestId);
                      }
                    }}
                  >
                    {item.requiredQuestTitle ?? reqQuestId}
                  </button>
                )}
              </div>

              {!compact && offer.isBarter && item.costSummaries.length > 0 && (
                <div class="nqt-trader-offer-mats">
                  {item.costSummaries.map((cost, idx) => (
                    <span
                      key={`${offer.assortId}-${cost.templateId}-${idx}`}
                      class={`nqt-trader-offer-mat-pill nqt-mono ${cost.met ? "is-met" : "is-missing"}`}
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
          class="nqt-trader-offers-more"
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

      {requiresFir && (
        <div class="nqt-trader-offers-fir-note">{t("traderOffer.nonFirWarning")}</div>
      )}
    </div>
  );
}
