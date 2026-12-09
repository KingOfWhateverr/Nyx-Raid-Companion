import type { JSX } from "preact";
import { useMemo, useState } from "preact/hooks";
import { PinQuestButton, QuestStatusBadge } from "../../components/StatusViews";
import { TraderAvatar } from "../../components/TraderBadge";
import { buildXpMilestoneForecast } from "../../domain/progressionIntel";
import {
  type BuiltQuestIndex,
  getQuestDisplayTitle,
  getQuestStatus,
  isQuestActiveStatus,
  type LiveStatusMaps,
} from "../../domain/questIndex";
import { rankRecommendedRaidMaps } from "../../domain/raidPrep";
import { formatNumber, type Translator } from "../../i18n";
import { useTranslation } from "../../i18n/useTranslation";
import { appStore } from "../../state/store";
import {
  QuestStatus,
  type QuestStatusProfileDto,
  type QuestStatusTraderInfoDto,
  type RepeatableQuestDto,
} from "../../types/api";
import { clampPercent } from "./progressUtils";

export interface OverviewTabProps {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  traderStatusById: Map<string, QuestStatusTraderInfoDto>;
  pmcLevelCumulativeXp?: readonly number[] | null;
  activeProfile?: QuestStatusProfileDto | null;
  repeatableQuests?: readonly RepeatableQuestDto[];
  pinnedQuestIds?: ReadonlySet<string>;
  t: Translator;
}

export function OverviewTab({
  questIndex,
  statusMaps,
  traderStatusById,
  pmcLevelCumulativeXp,
  activeProfile,
  repeatableQuests,
  pinnedQuestIds,
  t,
}: OverviewTabProps): JSX.Element {
  const { locale } = useTranslation();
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

  const xpForecast = useMemo(
    () =>
      buildXpMilestoneForecast({
        level: activeProfile?.level ?? 1,
        experience: activeProfile?.experience ?? 0,
        pmcLevelCumulativeXp,
        questIndex,
        statusMaps,
        repeatableQuests,
      }),
    [activeProfile, pmcLevelCumulativeXp, questIndex, statusMaps, repeatableQuests]
  );

  const recommendedMaps = useMemo(
    () =>
      rankRecommendedRaidMaps(questIndex, statusMaps, {
        pinnedQuestIds,
        repeatableQuests,
      })
        .filter((m) => m.score > 0 || m.activeQuestCount > 0 || m.availableQuestCount > 0)
        .slice(0, 3),
    [questIndex, statusMaps, pinnedQuestIds, repeatableQuests]
  );

  const pinnedQuests = useMemo(() => {
    if (!pinnedQuestIds || pinnedQuestIds.size === 0) return [];
    const list: Array<{
      questId: string;
      title: string;
      traderName: string;
      traderColor: string;
      status: QuestStatus;
    }> = [];
    for (const qid of pinnedQuestIds) {
      const q = questIndex.questById.get(qid);
      if (q) {
        list.push({
          questId: q.questId,
          title: getQuestDisplayTitle(q),
          traderName: questIndex.traderById.get(q.traderId)?.name ?? q.traderId,
          traderColor: questIndex.traderColorById.get(q.traderId) ?? "#64748b",
          status: getQuestStatus(q.questId, statusMaps),
        });
      } else {
        const rq = repeatableQuests?.find((r) => r.questId === qid);
        if (rq) {
          list.push({
            questId: rq.questId,
            title: rq.title,
            traderName: rq.traderName,
            traderColor: questIndex.traderColorById.get(rq.traderId) ?? "#64748b",
            status: rq.status,
          });
        }
      }
    }
    return list;
  }, [pinnedQuestIds, questIndex, statusMaps, repeatableQuests]);

  const collectorQuests = useMemo(() => {
    const list = questIndex.allQuests.filter((q) => questIndex.kappaRequiredIds.has(q.questId));
    if (kappaFilter === "remaining") {
      return list.filter((q) => getQuestStatus(q.questId, statusMaps) !== QuestStatus.Success);
    }
    return list;
  }, [questIndex, statusMaps, kappaFilter]);

  const levelPct = Math.round(xpForecast.currentLevelProgress01 * 100);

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

      {/* XP & Milestone Forecast + Pinned & Recommended Raid Command Center */}
      <div class="nqt-command-center-grid">
        <section class="nqt-forecast-card">
          <div class="nqt-forecast-head">
            <h3 class="nqt-section-heading">{t("progress.xpForecastTitle")}</h3>
            <span class="nqt-mono nqt-text-muted">
              {t("common.levelFull", { level: xpForecast.currentLevel })} ·{" "}
              {xpForecast.xpToNextLevel > 0
                ? t("progress.xpToNext", {
                    xp: formatNumber(xpForecast.xpToNextLevel, locale),
                    level: xpForecast.currentLevel + 1,
                  })
                : t("progress.xpMaxLevel")}
            </span>
          </div>

          <div class="nqt-progress-track">
            <div class="nqt-progress-fill is-gold" style={{ width: `${levelPct}%` }} />
          </div>

          <div class="nqt-forecast-rows nqt-mono">
            <div class="nqt-forecast-row">
              <span class="nqt-ok-text">{t("progress.readyTurnInXp")}</span>
              <span>
                {t("progress.xpQuestsSummary", {
                  count: xpForecast.readyQuestCount,
                  xp: formatNumber(xpForecast.readyXp, locale),
                  level: xpForecast.projectedReadyLevel,
                })}
              </span>
            </div>
            <div class="nqt-forecast-row">
              <span class="nqt-gold-text">{t("progress.activeInProgressXp")}</span>
              <span>
                {t("progress.xpQuestsSummary", {
                  count: xpForecast.inProgressQuestCount,
                  xp: formatNumber(xpForecast.inProgressXp, locale),
                  level: xpForecast.projectedActiveLevel,
                })}
              </span>
            </div>
          </div>

          {xpForecast.milestones.length > 0 && (
            <div class="nqt-forecast-milestones">
              <span class="nqt-text-muted nqt-text-xs">{t("progress.milestonesCrossed")}</span>
              <div class="nqt-tag-row">
                {xpForecast.milestones.map((m) => (
                  <span
                    key={m.id}
                    class={`nqt-tag ${m.scope === "ready" ? "nqt-tag-synergy" : "nqt-tag-kappa"}`}
                  >
                    {m.kind === "flea_market"
                      ? t("progress.milestoneFlea")
                      : `${m.label} (Lv ${m.level})`}{" "}
                    ·{" "}
                    {m.scope === "ready"
                      ? t("progress.milestoneReady")
                      : t("progress.milestoneActive")}
                  </span>
                ))}
              </div>
            </div>
          )}
        </section>

        <section class="nqt-forecast-card">
          <h3 class="nqt-section-heading">
            {t("progress.pinnedQuestsTitle", { count: pinnedQuests.length })}
          </h3>
          {pinnedQuests.length === 0 ? (
            <p class="nqt-text-muted nqt-text-sm">{t("progress.noPinnedQuests")}</p>
          ) : (
            <div class="nqt-mini-list">
              {pinnedQuests.slice(0, 6).map((pq) => {
                const isMainQuest = questIndex.questById.has(pq.questId);
                return (
                  <div
                    key={pq.questId}
                    role="button"
                    tabIndex={0}
                    class="nqt-mini-row"
                    onClick={() => {
                      if (isMainQuest) appStore.openQuestDrawer(pq.questId);
                    }}
                    onKeyDown={(e) => {
                      if ((e.key === "Enter" || e.key === " ") && isMainQuest) {
                        e.preventDefault();
                        appStore.openQuestDrawer(pq.questId);
                      }
                    }}
                  >
                    <span class="nqt-trader-dot" style={{ backgroundColor: pq.traderColor }} />
                    <span class="nqt-mini-row-title">{pq.title}</span>
                    <QuestStatusBadge status={pq.status} compact />
                    <PinQuestButton questId={pq.questId} pinned compact />
                  </div>
                );
              })}
            </div>
          )}
        </section>

        <section class="nqt-forecast-card">
          <h3 class="nqt-section-heading">{t("progress.recommendedMapsTitle")}</h3>
          {recommendedMaps.length === 0 ? (
            <p class="nqt-text-muted nqt-text-sm">{t("common.none")}</p>
          ) : (
            <div class="nqt-mini-list">
              {recommendedMaps.map((rec, idx) => (
                <button
                  key={rec.mapId}
                  type="button"
                  class="nqt-mini-row"
                  onClick={() => appStore.navigate({ view: "maps", map: rec.mapId })}
                >
                  <span class="nqt-rec-rank nqt-mono">#{idx + 1}</span>
                  <span class="nqt-mini-row-title">{rec.mapName}</span>
                  <span class="nqt-mono nqt-text-xs nqt-badge-active">
                    {t("maps.recObjectives", { count: rec.activeObjectiveCount })}
                  </span>
                  {rec.pinnedQuestCount > 0 && (
                    <span class="nqt-mono nqt-text-xs nqt-gold-text">
                      {t("pin.countBadge", { count: rec.pinnedQuestCount })}
                    </span>
                  )}
                </button>
              ))}
            </div>
          )}
        </section>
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
              const isPinned = Boolean(pinnedQuestIds?.has(quest.questId));
              return (
                <div
                  key={quest.questId}
                  role="button"
                  tabIndex={0}
                  class="nqt-kappa-card"
                  style={{ borderLeftColor: color }}
                  onClick={() => appStore.openQuestDrawer(quest.questId)}
                  onKeyDown={(e) => {
                    if (e.key === "Enter" || e.key === " ") {
                      e.preventDefault();
                      appStore.openQuestDrawer(quest.questId);
                    }
                  }}
                >
                  <div class="nqt-quest-row-top">
                    <span class="nqt-quest-row-title">{getQuestDisplayTitle(quest)}</span>
                    <div class="nqt-tag-row">
                      <PinQuestButton questId={quest.questId} pinned={isPinned} compact />
                      <QuestStatusBadge status={status} compact />
                    </div>
                  </div>
                  <div class="nqt-quest-row-meta">
                    <span style={{ color }}>{trader?.name ?? quest.traderId}</span>
                    {quest.minLevel !== null && (
                      <span class="nqt-mono nqt-text-muted">
                        {t("common.levelPlus", { level: quest.minLevel })}
                      </span>
                    )}
                  </div>
                </div>
              );
            })}
          </div>
        )}
      </section>
    </div>
  );
}
