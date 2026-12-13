import type { JSX } from "preact";
import { useMemo, useState } from "preact/hooks";
import { IconLock } from "../../components/Icons";
import { PinQuestButton, QuestStatusBadge } from "../../components/StatusViews";
import { describeTraderAccess, TraderAvatar } from "../../components/TraderBadge";
import {
  type BuiltQuestIndex,
  getQuestDisplayTitle,
  getQuestStatus,
  getTraderAccessState,
  isQuestActiveStatus,
  isQuestAvailableStatus,
  type LiveStatusMaps,
} from "../../domain/questIndex";
import type { Translator } from "../../i18n";
import { appStore, useAppStore } from "../../state/store";
import type {
  QuestBranchDto,
  QuestStatusTraderInfoDto,
  RaidBoardMetaTraderDto,
} from "../../types/api";
import { QuestStatus } from "../../types/api";
import { clampPercent, computeNextLoyaltyGap, formatTraderSalesCompact } from "./dashboardUtils";

export interface TradersKappaTabProps {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  traderStatusById: Map<string, QuestStatusTraderInfoDto>;
  pinnedQuestIds?: ReadonlySet<string>;
  t: Translator;
}

export function TradersKappaTab({
  questIndex,
  statusMaps,
  traderStatusById,
  pinnedQuestIds,
  t,
}: TradersKappaTabProps): JSX.Element {
  const state = useAppStore();
  const playerLevel = state.activeProfile?.level ?? 1;
  const [kappaFilter, setKappaFilter] = useState<"remaining" | "all">("remaining");

  const traderMetaById = useMemo(() => {
    const map = new Map<string, RaidBoardMetaTraderDto>();
    for (const metaTrader of questIndex.traders) {
      map.set(metaTrader.traderId, metaTrader);
    }
    for (const metaTrader of state.meta?.traders ?? []) {
      map.set(metaTrader.traderId, metaTrader);
    }
    return map;
  }, [questIndex.traders, state.meta?.traders]);

  const { byTrader, questsByTraderId, kappaTotal } = useMemo(() => {
    const map = new Map<string, { total: number; complete: number; active: number }>();
    const qMap = new Map<string, QuestBranchDto[]>();
    for (const tr of questIndex.traders) {
      map.set(tr.traderId, { total: 0, complete: 0, active: 0 });
      qMap.set(tr.traderId, []);
    }
    let kappaCount = 0;

    for (const q of questIndex.allQuests) {
      const status = getQuestStatus(q.questId, statusMaps);
      const isDone = status === QuestStatus.Success;
      if (questIndex.kappaRequiredIds.has(q.questId)) {
        kappaCount++;
      }

      const tb = map.get(q.traderId);
      if (tb) {
        tb.total++;
        if (isDone) tb.complete++;
        else if (isQuestActiveStatus(status)) tb.active++;
      }
      qMap.get(q.traderId)?.push(q);
    }

    return { byTrader: map, questsByTraderId: qMap, kappaTotal: kappaCount };
  }, [questIndex, statusMaps]);

  const collectorQuests = useMemo(() => {
    const list = questIndex.allQuests.filter((q) => questIndex.kappaRequiredIds.has(q.questId));
    if (kappaFilter === "remaining") {
      return list.filter((q) => getQuestStatus(q.questId, statusMaps) !== QuestStatus.Success);
    }
    return list;
  }, [questIndex, statusMaps, kappaFilter]);

  const { playableKappaQuests, lockedKappaQuests } = useMemo(() => {
    if (kappaFilter !== "remaining") {
      return { playableKappaQuests: [] as QuestBranchDto[], lockedKappaQuests: collectorQuests };
    }
    const playable: QuestBranchDto[] = [];
    const locked: QuestBranchDto[] = [];
    for (const q of collectorQuests) {
      const status = getQuestStatus(q.questId, statusMaps);
      if (isQuestActiveStatus(status) || isQuestAvailableStatus(status)) {
        playable.push(q);
      } else {
        locked.push(q);
      }
    }
    playable.sort((a, b) => {
      const sA = getQuestStatus(a.questId, statusMaps);
      const sB = getQuestStatus(b.questId, statusMaps);
      const actA = isQuestActiveStatus(sA) ? 0 : 1;
      const actB = isQuestActiveStatus(sB) ? 0 : 1;
      if (actA !== actB) return actA - actB;
      return (a.minLevel ?? 999) - (b.minLevel ?? 999);
    });
    locked.sort((a, b) => (a.minLevel ?? 999) - (b.minLevel ?? 999));
    return { playableKappaQuests: playable, lockedKappaQuests: locked };
  }, [collectorQuests, kappaFilter, statusMaps]);

  const renderKappaCard = (quest: QuestBranchDto, isPlayable: boolean) => {
    const trader = questIndex.traderById.get(quest.traderId);
    const color = questIndex.traderColorById.get(quest.traderId) ?? "#64748b";
    const status = getQuestStatus(quest.questId, statusMaps);
    const isPinned = Boolean(pinnedQuestIds?.has(quest.questId));
    return (
      <div
        key={quest.questId}
        role="button"
        tabIndex={0}
        class={`nrc-kappa-card ${isPlayable ? "is-playable" : ""}`}
        style={{ borderLeftColor: color }}
        onClick={() => appStore.openQuestDrawer(quest.questId)}
        onKeyDown={(e) => {
          if (e.key === "Enter" || e.key === " ") {
            e.preventDefault();
            appStore.openQuestDrawer(quest.questId);
          }
        }}
      >
        <div class="nrc-quest-row-top">
          <span class="nrc-quest-row-title">{getQuestDisplayTitle(quest)}</span>
          <div class="nrc-tag-row">
            <button
              type="button"
              class="nrc-btn-ghost-xs"
              title={t("search.focusPathTitle")}
              onClick={(e) => {
                e.stopPropagation();
                appStore.focusQuestPath(quest.questId);
              }}
            >
              {t("detail.focusPath")}
            </button>
            <PinQuestButton questId={quest.questId} pinned={isPinned} compact />
            <QuestStatusBadge status={status} compact />
          </div>
        </div>
        <div class="nrc-quest-row-meta">
          <span style={{ color }}>{trader?.name ?? quest.traderId}</span>
          {quest.minLevel !== null && (
            <span class="nrc-mono nrc-text-muted">
              {t("common.levelPlus", { level: quest.minLevel })}
            </span>
          )}
          {isPlayable && (
            <span class="nrc-tag nrc-tag-synergy">{t("dashboard.kappaPlayableBadge")}</span>
          )}
        </div>
      </div>
    );
  };

  return (
    <div class="nrc-overview-tab">
      {/* Per-Trader Progress Grid */}
      <section class="nrc-section-block">
        <h3 class="nrc-section-heading">{t("dashboard.traderProgress")}</h3>
        <div class="nrc-trader-progress-grid">
          {questIndex.traders.map((trader) => {
            const color = questIndex.traderColorById.get(trader.traderId) ?? "#64748b";
            const stats = byTrader.get(trader.traderId) ?? {
              total: 0,
              complete: 0,
              active: 0,
            };
            const pct = clampPercent(stats.complete, stats.total);
            const info = traderStatusById.get(trader.traderId);
            const traderMeta = traderMetaById.get(trader.traderId) ?? trader;
            const access = getTraderAccessState(
              trader.traderId,
              questsByTraderId.get(trader.traderId) ?? [],
              questIndex,
              statusMaps,
              traderStatusById,
              playerLevel
            );
            const accessDisplay = describeTraderAccess(trader.traderId, access, questIndex, t);
            const loyaltyGap = !accessDisplay.isHardLocked
              ? computeNextLoyaltyGap(info, traderMeta.loyaltyThresholds, playerLevel)
              : null;
            const salesCurrencyKey = traderMeta.slug || trader.traderId;

            return (
              <button
                key={trader.traderId}
                type="button"
                class={`nrc-trader-prog-card ${accessDisplay.isHardLocked ? "is-locked" : accessDisplay.isQuestsLocked ? "is-quests-locked" : ""}`}
                onClick={() =>
                  appStore.navigate({ view: "tasks", mode: "trader", trader: trader.traderId })
                }
              >
                <div class="nrc-trader-prog-head">
                  <TraderAvatar
                    traderId={trader.traderId}
                    name={trader.name}
                    avatarUrl={trader.avatarUrl}
                    color={color}
                    size={36}
                    locked={accessDisplay.isHardLocked}
                  />
                  <div class="nrc-trader-prog-title">
                    <strong>{trader.name}</strong>
                    <div class="nrc-mono nrc-text-xs nrc-text-muted nrc-trader-prog-sub">
                      {accessDisplay.isHardLocked ? (
                        <span class="nrc-ll-badge is-locked">
                          <IconLock size={10} /> {accessDisplay.badgeText}
                        </span>
                      ) : (
                        <>
                          <span title={t("tooltip.llAbbr")}>
                            {info
                              ? `${info.loyaltyLevel >= 4 ? t("dashboard.llMax") : `LL${info.loyaltyLevel}`} · ${t("dashboard.traderRep", { rep: info.standing.toFixed(2) })}`
                              : t("dashboard.traderStatusFallback")}
                          </span>
                          {accessDisplay.isQuestsLocked && (
                            <span class="nrc-tasks-locked-pill is-quests-locked">
                              {accessDisplay.badgeText}
                            </span>
                          )}
                        </>
                      )}
                    </div>
                  </div>
                  <span class="nrc-mono nrc-trader-prog-pct">{pct}%</span>
                </div>
                <div class="nrc-progress-track">
                  <div
                    class="nrc-progress-fill"
                    style={{ width: `${pct}%`, backgroundColor: color }}
                  />
                </div>
                {loyaltyGap && info && (
                  <div
                    class="nrc-trader-ll-gap nrc-mono nrc-text-xs"
                    title={
                      loyaltyGap.isMaxLevel
                        ? t("dashboard.llMax")
                        : t("dashboard.nextLoyaltyTooltip", {
                            level: loyaltyGap.nextLoyaltyLevel,
                            reqLevel: loyaltyGap.requiredLevel,
                            curLevel: playerLevel,
                            reqSales: formatTraderSalesCompact(
                              loyaltyGap.requiredSalesSum,
                              salesCurrencyKey
                            ),
                            curSales: formatTraderSalesCompact(info.salesSum, salesCurrencyKey),
                            reqRep: loyaltyGap.requiredStanding.toFixed(2),
                            curRep: info.standing.toFixed(2),
                          })
                    }
                  >
                    {loyaltyGap.isMaxLevel ? (
                      <span class="nrc-ok-text">{t("dashboard.nextLoyaltyMax")}</span>
                    ) : (
                      <>
                        <span class="nrc-text-muted">
                          {t("dashboard.nextLoyaltyLine", { level: loyaltyGap.nextLoyaltyLevel })}
                        </span>{" "}
                        <span class={loyaltyGap.levelMet ? "nrc-ok-text" : "nrc-gold-text"}>
                          {t("dashboard.nextLoyaltyLv", { level: loyaltyGap.requiredLevel })}
                        </span>
                        {" · "}
                        <span class={loyaltyGap.salesMet ? "nrc-ok-text" : "nrc-gold-text"}>
                          {formatTraderSalesCompact(loyaltyGap.requiredSalesSum, salesCurrencyKey)}
                        </span>
                        {" · "}
                        <span class={loyaltyGap.standingMet ? "nrc-ok-text" : "nrc-gold-text"}>
                          {t("dashboard.nextLoyaltyRep", {
                            rep: loyaltyGap.requiredStanding.toFixed(2),
                          })}
                        </span>
                      </>
                    )}
                  </div>
                )}
                <div class="nrc-trader-prog-foot nrc-mono">
                  <span>
                    {t("dashboard.completedRatio", {
                      complete: stats.complete,
                      total: stats.total,
                    })}
                  </span>
                  {accessDisplay.isHardLocked ? (
                    <span class="nrc-text-muted">{accessDisplay.detailText}</span>
                  ) : accessDisplay.isQuestsLocked ? (
                    <span class="nrc-quests-locked-foot">{accessDisplay.detailText}</span>
                  ) : stats.active > 0 ? (
                    <span class="nrc-count-active">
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
      <section class="nrc-section-block">
        <div class="nrc-section-bar">
          <h3>
            {kappaFilter === "remaining"
              ? t("dashboard.kappaRequiredQuestsRemaining", { count: collectorQuests.length })
              : t("dashboard.kappaRequiredQuests", { count: collectorQuests.length })}
          </h3>
          <div class="nrc-segmented" role="group" aria-label={t("dashboard.kappaChain")}>
            <button
              type="button"
              class={`nrc-seg-btn ${kappaFilter === "remaining" ? "is-active" : ""}`}
              aria-pressed={kappaFilter === "remaining"}
              onClick={() => setKappaFilter("remaining")}
            >
              {t("dashboard.remaining")}
            </button>
            <button
              type="button"
              class={`nrc-seg-btn ${kappaFilter === "all" ? "is-active" : ""}`}
              aria-pressed={kappaFilter === "all"}
              onClick={() => setKappaFilter("all")}
            >
              {t("tree.allWithCount", { count: kappaTotal })}
            </button>
          </div>
        </div>

        {collectorQuests.length === 0 ? (
          <div class="nrc-empty-state">
            <strong>{t("dashboard.allKappaDone")}</strong>
          </div>
        ) : kappaFilter === "remaining" ? (
          <div class="nrc-kappa-groups">
            {playableKappaQuests.length > 0 && (
              <div class="nrc-kappa-group">
                <h4 class="nrc-kappa-group-head">
                  {t("dashboard.kappaPlayableNow", { count: playableKappaQuests.length })}
                </h4>
                <div class="nrc-kappa-grid">
                  {playableKappaQuests.map((quest) => renderKappaCard(quest, true))}
                </div>
              </div>
            )}
            {lockedKappaQuests.length > 0 && (
              <div class="nrc-kappa-group">
                <h4 class="nrc-kappa-group-head">
                  {t("dashboard.kappaLockedChain", { count: lockedKappaQuests.length })}
                </h4>
                <div class="nrc-kappa-grid">
                  {lockedKappaQuests.map((quest) => renderKappaCard(quest, false))}
                </div>
              </div>
            )}
          </div>
        ) : (
          <div class="nrc-kappa-grid">
            {collectorQuests.map((quest) => {
              const st = getQuestStatus(quest.questId, statusMaps);
              return renderKappaCard(quest, isQuestActiveStatus(st) || isQuestAvailableStatus(st));
            })}
          </div>
        )}
      </section>
    </div>
  );
}
