import type { JSX } from "preact";
import { useMemo, useState } from "preact/hooks";
import { IconLock } from "../../components/Icons";
import { PinQuestButton, QuestStatusBadge } from "../../components/StatusViews";
import { TraderAvatar } from "../../components/TraderBadge";
import {
  type BuiltQuestIndex,
  findTraderUnlockQuest,
  getQuestDisplayTitle,
  getQuestStatus,
  isQuestActiveStatus,
  isTraderLocked,
  type LiveStatusMaps,
} from "../../domain/questIndex";
import type { Translator } from "../../i18n";
import { appStore } from "../../state/store";
import type { QuestStatusTraderInfoDto } from "../../types/api";
import { QuestStatus } from "../../types/api";
import { clampPercent } from "../progress/progressUtils";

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
  const [kappaFilter, setKappaFilter] = useState<"remaining" | "all">("remaining");

  const { byTrader, kappaTotal } = useMemo(() => {
    const map = new Map<string, { total: number; complete: number; active: number }>();
    for (const tr of questIndex.traders) {
      map.set(tr.traderId, { total: 0, complete: 0, active: 0 });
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
    }

    return { byTrader: map, kappaTotal: kappaCount };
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
      {/* Per-Trader Progress Grid */}
      <section class="nqt-section-block">
        <h3 class="nqt-section-heading">{t("progress.traderProgress")}</h3>
        <div class="nqt-trader-progress-grid">
          {questIndex.traders.map((trader) => {
            const color = questIndex.traderColorById.get(trader.traderId) ?? "#64748b";
            const stats = byTrader.get(trader.traderId) ?? {
              total: 0,
              complete: 0,
              active: 0,
            };
            const pct = clampPercent(stats.complete, stats.total);
            const info = traderStatusById.get(trader.traderId);
            const locked = isTraderLocked(trader.traderId, traderStatusById);
            const unlockQuest = locked
              ? findTraderUnlockQuest(trader.traderId, questIndex, traderStatusById, statusMaps)
              : null;

            return (
              <button
                key={trader.traderId}
                type="button"
                class={`nqt-trader-prog-card ${locked ? "is-locked" : ""}`}
                onClick={() =>
                  appStore.navigate({ view: "tasks", mode: "trader", trader: trader.traderId })
                }
              >
                <div class="nqt-trader-prog-head">
                  <TraderAvatar
                    traderId={trader.traderId}
                    name={trader.name}
                    avatarUrl={trader.avatarUrl}
                    color={color}
                    size={36}
                    locked={locked}
                  />
                  <div class="nqt-trader-prog-title">
                    <strong>{trader.name}</strong>
                    <div class="nqt-mono nqt-text-xs nqt-text-muted">
                      {locked ? (
                        <span class="nqt-ll-badge is-locked">
                          <IconLock size={10} /> {t("status.locked")}
                        </span>
                      ) : info ? (
                        `${info.loyaltyLevel >= 4 ? t("progress.llMax") : `LL${info.loyaltyLevel}`} · ${t("progress.traderRep", { rep: info.standing.toFixed(2) })}`
                      ) : (
                        t("progress.traderStatusFallback")
                      )}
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
                  {locked ? (
                    <span class="nqt-text-muted">
                      {unlockQuest
                        ? t("traders.unlockedByQuest", { quest: getQuestDisplayTitle(unlockQuest) })
                        : t("status.locked")}
                    </span>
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
              {t("tree.allWithCount", { count: kappaTotal })}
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
