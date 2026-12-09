import type { JSX } from "preact";
import { useMemo, useState } from "preact/hooks";
import { QuestStatusBadge } from "../../components/StatusViews";
import { TraderAvatar } from "../../components/TraderBadge";
import {
  type BuiltQuestIndex,
  getQuestDisplayTitle,
  getQuestStatus,
  isQuestActiveStatus,
  type LiveStatusMaps,
} from "../../domain/questIndex";
import type { Translator } from "../../i18n";
import { appStore } from "../../state/store";
import { QuestStatus, type QuestStatusTraderInfoDto } from "../../types/api";
import { clampPercent } from "./progressUtils";

export interface OverviewTabProps {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  traderStatusById: Map<string, QuestStatusTraderInfoDto>;
  t: Translator;
}

export function OverviewTab({
  questIndex,
  statusMaps,
  traderStatusById,
  t,
}: OverviewTabProps): JSX.Element {
  const [kappaFilter, setKappaFilter] = useState<"remaining" | "all">("remaining");

  const summary = useMemo(() => {
    let total = 0;
    let complete = 0;
    let active = 0;
    let available = 0;
    let kappaTotal = 0;
    let kappaComplete = 0;

    const byTrader = new Map<string, { total: number; complete: number; active: number }>();
    for (const tr of questIndex.traders) {
      byTrader.set(tr.traderId, { total: 0, complete: 0, active: 0 });
    }

    for (const q of questIndex.allQuests) {
      total++;
      const status = getQuestStatus(q.questId, statusMaps);
      const isDone = status === QuestStatus.Success;
      if (isDone) complete++;
      else if (isQuestActiveStatus(status)) active++;
      else if (status === QuestStatus.AvailableForStart || status === QuestStatus.AvailableAfter) {
        available++;
      }

      if (questIndex.kappaRequiredIds.has(q.questId)) {
        kappaTotal++;
        if (isDone) kappaComplete++;
      }

      const tb = byTrader.get(q.traderId);
      if (tb) {
        tb.total++;
        if (isDone) tb.complete++;
        else if (isQuestActiveStatus(status)) tb.active++;
      }
    }

    return {
      total,
      complete,
      active,
      available,
      overallPct: clampPercent(complete, total),
      kappaTotal,
      kappaComplete,
      kappaPct: clampPercent(kappaComplete, kappaTotal),
      byTrader,
    };
  }, [questIndex, statusMaps]);

  const collectorQuests = useMemo(() => {
    const list = questIndex.allQuests.filter((q) => questIndex.kappaRequiredIds.has(q.questId));
    if (kappaFilter === "remaining") {
      return list.filter((q) => getQuestStatus(q.questId, statusMaps) !== QuestStatus.Success);
    }
    return list;
  }, [questIndex, statusMaps, kappaFilter]);

  return (
    <div class="nqt-overview-tab">
      {/* Top KPI Cards */}
      <div class="nqt-kpi-grid">
        <div class="nqt-kpi-card">
          <span class="nqt-kpi-label">{t("progress.overallCompletion")}</span>
          <strong class="nqt-kpi-value nqt-mono">
            {summary.complete} / {summary.total}{" "}
            <span class="nqt-text-muted">({summary.overallPct}%)</span>
          </strong>
          <div class="nqt-progress-track">
            <div
              class="nqt-progress-fill is-complete"
              style={{ width: `${summary.overallPct}%` }}
            />
          </div>
        </div>

        <div class="nqt-kpi-card">
          <span class="nqt-kpi-label">{t("progress.kappaChain")}</span>
          <strong class="nqt-kpi-value nqt-mono">
            {summary.kappaComplete} / {summary.kappaTotal}{" "}
            <span class="nqt-text-muted">({summary.kappaPct}%)</span>
          </strong>
          <div class="nqt-progress-track">
            <div class="nqt-progress-fill is-gold" style={{ width: `${summary.kappaPct}%` }} />
          </div>
        </div>

        <div class="nqt-kpi-card">
          <span class="nqt-kpi-label">{t("progress.activeAndAvailable")}</span>
          <strong class="nqt-kpi-value nqt-mono">
            <span class="nqt-ok-text">
              {t("progress.activeSummary", { count: summary.active })}
            </span>{" "}
            ·{" "}
            <span class="nqt-gold-text">
              {t("progress.availableSummary", { count: summary.available })}
            </span>
          </strong>
          {questIndex.questById.has(questIndex.collectorQuestId) && (
            <button
              type="button"
              class="nqt-btn nqt-btn-xs"
              onClick={() => appStore.focusQuestPath(questIndex.collectorQuestId)}
            >
              {t("progress.focusKappaPath")}
            </button>
          )}
        </div>
      </div>

      {/* Per-Trader Progress Grid */}
      <section class="nqt-section-block">
        <h3 class="nqt-section-heading">{t("progress.traderProgress")}</h3>
        <div class="nqt-trader-progress-grid">
          {questIndex.traders.map((trader) => {
            const color = questIndex.traderColorById.get(trader.traderId) ?? "#64748b";
            const stats = summary.byTrader.get(trader.traderId) ?? {
              total: 0,
              complete: 0,
              active: 0,
            };
            const pct = clampPercent(stats.complete, stats.total);
            const info = traderStatusById.get(trader.traderId);

            return (
              <button
                key={trader.traderId}
                type="button"
                class="nqt-trader-prog-card"
                onClick={() => appStore.navigate({ view: "traders", trader: trader.traderId })}
              >
                <div class="nqt-trader-prog-head">
                  <TraderAvatar
                    traderId={trader.traderId}
                    name={trader.name}
                    avatarUrl={trader.avatarUrl}
                    color={color}
                    size={36}
                  />
                  <div class="nqt-trader-prog-title">
                    <strong>{trader.name}</strong>
                    <div class="nqt-mono nqt-text-xs nqt-text-muted">
                      {info
                        ? `${info.loyaltyLevel >= 4 ? t("progress.llMax") : `LL${info.loyaltyLevel}`} · ${t("progress.traderRep", { rep: info.standing.toFixed(2) })}`
                        : t("progress.traderStatusFallback")}
                    </div>
                  </div>
                  <span class="nqt-mono nqt-trader-prog-pct">{pct}%</span>
                </div>
                <div class="nqt-progress-track">
                  <div
                    class="nqt-progress-fill"
                    style={{ width: `${pct}%`, backgroundColor: color }}
                  />
                </div>
                <div class="nqt-trader-prog-foot nqt-mono">
                  <span>
                    {t("progress.completedRatio", {
                      complete: stats.complete,
                      total: stats.total,
                    })}
                  </span>
                  {info && !info.unlocked ? (
                    <span class="nqt-text-muted">{t("status.locked")}</span>
                  ) : stats.active > 0 ? (
                    <span class="nqt-count-active">
                      {t("traders.activeCount", { count: stats.active })}
                    </span>
                  ) : null}
                </div>
              </button>
            );
          })}
        </div>
      </section>

      {/* Collector Checklist */}
      <section class="nqt-section-block">
        <div class="nqt-section-bar">
          <h3>
            {kappaFilter === "remaining"
              ? t("progress.kappaRequiredQuestsRemaining", { count: collectorQuests.length })
              : t("progress.kappaRequiredQuests", { count: collectorQuests.length })}
          </h3>
          <div class="nqt-segmented">
            <button
              type="button"
              class={`nqt-seg-btn ${kappaFilter === "remaining" ? "is-active" : ""}`}
              onClick={() => setKappaFilter("remaining")}
            >
              {t("progress.remaining")}
            </button>
            <button
              type="button"
              class={`nqt-seg-btn ${kappaFilter === "all" ? "is-active" : ""}`}
              onClick={() => setKappaFilter("all")}
            >
              {t("tree.allWithCount", { count: summary.kappaTotal })}
            </button>
          </div>
        </div>

        {collectorQuests.length === 0 ? (
          <div class="nqt-empty-state">
            <strong>{t("progress.allKappaDone")}</strong>
          </div>
        ) : (
          <div class="nqt-kappa-grid">
            {collectorQuests.map((quest) => {
              const trader = questIndex.traderById.get(quest.traderId);
              const color = questIndex.traderColorById.get(quest.traderId) ?? "#64748b";
              const status = getQuestStatus(quest.questId, statusMaps);
              return (
                <button
                  key={quest.questId}
                  type="button"
                  class="nqt-kappa-card"
                  style={{ borderLeftColor: color }}
                  onClick={() => appStore.openQuestDrawer(quest.questId)}
                >
                  <div class="nqt-quest-row-top">
                    <span class="nqt-quest-row-title">{getQuestDisplayTitle(quest)}</span>
                    <QuestStatusBadge status={status} compact />
                  </div>
                  <div class="nqt-quest-row-meta">
                    <span style={{ color }}>{trader?.name ?? quest.traderId}</span>
                    {quest.minLevel !== null && (
                      <span class="nqt-mono nqt-text-muted">
                        {t("common.levelPlus", { level: quest.minLevel })}
                      </span>
                    )}
                  </div>
                </button>
              );
            })}
          </div>
        )}
      </section>
    </div>
  );
}
