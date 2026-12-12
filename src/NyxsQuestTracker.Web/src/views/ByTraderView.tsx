import type { JSX } from "preact";
import { useEffect, useMemo, useState } from "preact/hooks";
import { IconLock } from "../components/Icons";
import { QuestDetailContent } from "../components/QuestDetailContent";
import {
  ChoiceForkBadge,
  DerankRiskBadge,
  EventCategoryBadge,
  PinQuestButton,
  QuestStatusBadge,
  RaidConstraintsPills,
  RepeatableCategoryBadge,
} from "../components/StatusViews";
import { describeTraderAccess, TraderAvatar } from "../components/TraderBadge";
import { findHandInReadyObjectives } from "../domain/liveLoadout";
import {
  buildChoiceForkMap,
  collectQuestDerankRisks,
  formatUnlockCountdown,
  getChoiceComparisonForQuest,
} from "../domain/progressionIntel";
import {
  type BuiltQuestIndex,
  formatMapRefLabel,
  formatRewardAmount,
  getObjectiveProgressSummary,
  getQuestDisplayTitle,
  getQuestStatus,
  getQuestStatusCategory,
  getTraderAccessState,
  isQuestActiveStatus,
  isQuestAvailableStatus,
  type LiveStatusMaps,
  resolveBtrActiveFamilyMember,
  type TraderAccessInfo,
} from "../domain/questIndex";
import {
  evaluateRepeatableQuestsTriage,
  type RepeatableQuestTriageItem,
} from "../domain/repeatableTriage";
import { formatNumber } from "../i18n";
import { formatRewardDisplay } from "../i18n/labels";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, useAppStore } from "../state/store";
import type { QuestBranchDto, QuestStatusTraderInfoDto } from "../types/api";
import { ObjectiveProgressState, QuestStatus } from "../types/api";

interface ByTraderViewProps {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  traderStatusById: Map<string, QuestStatusTraderInfoDto>;
  selectedTraderId: string | null;
}

type StatusFilter = "all" | "active" | "available" | "complete" | "locked" | "failed";

export function ByTraderView({
  questIndex,
  statusMaps,
  traderStatusById,
  selectedTraderId,
}: ByTraderViewProps): JSX.Element {
  const { locale, t } = useTranslation();
  const state = useAppStore();
  const pinnedQuestIds = state.pinnedQuestIds;
  const repeatableQuests = state.repeatableQuests;

  const activeTraderId =
    selectedTraderId && questIndex.traderById.has(selectedTraderId)
      ? selectedTraderId
      : (questIndex.traders[0]?.traderId ?? "");

  const [statusFilter, setStatusFilter] = useState<StatusFilter>("all");
  const [search, setSearch] = useState("");
  const [kappaOnly, setKappaOnly] = useState(false);
  const [moddedOnly, setModdedOnly] = useState(false);
  const [hasNoteOnly, setHasNoteOnly] = useState(false);
  const [hideCompleted, setHideCompleted] = useState(true);
  const [hideLocked, setHideLocked] = useState(true);
  const [selectedQuestId, setSelectedQuestId] = useState<string | null>(null);
  const questNotes = state.questNotes;
  const playerLevel = state.activeProfile?.level ?? 1;

  const traderCountsAndQuests = useMemo(() => {
    const countsMap = new Map<string, { total: number; complete: number; active: number }>();
    const questsMap = new Map<string, QuestBranchDto[]>();
    for (const trader of questIndex.traders) {
      countsMap.set(trader.traderId, { total: 0, complete: 0, active: 0 });
      questsMap.set(trader.traderId, []);
    }
    for (const q of questIndex.allQuests) {
      const b = countsMap.get(q.traderId);
      if (b) {
        b.total++;
        const s = getQuestStatus(q.questId, statusMaps);
        if (s === QuestStatus.Success) b.complete++;
        else if (isQuestActiveStatus(s)) b.active++;
      }
      questsMap.get(q.traderId)?.push(q);
    }
    return { countsMap, questsMap };
  }, [questIndex, statusMaps]);

  const traderCounts = traderCountsAndQuests.countsMap;

  const traderAccessById = useMemo(() => {
    const map = new Map<
      string,
      { access: TraderAccessInfo; display: ReturnType<typeof describeTraderAccess> }
    >();
    for (const trader of questIndex.traders) {
      const quests = traderCountsAndQuests.questsMap.get(trader.traderId) ?? [];
      const access = getTraderAccessState(
        trader.traderId,
        quests,
        questIndex,
        statusMaps,
        traderStatusById,
        playerLevel
      );
      map.set(trader.traderId, {
        access,
        display: describeTraderAccess(trader.traderId, access, questIndex, t),
      });
    }
    return map;
  }, [questIndex, traderCountsAndQuests.questsMap, statusMaps, traderStatusById, playerLevel, t]);

  const traderRepeatables = useMemo(() => {
    return repeatableQuests.filter((rq) => rq.traderId === activeTraderId);
  }, [repeatableQuests, activeTraderId]);

  const hasRepeatableTimer = useMemo(
    () => traderRepeatables.some((rq) => Boolean(rq.endTimeUnix && rq.endTimeUnix > 0)),
    [traderRepeatables]
  );
  const [nowUnix, setNowUnix] = useState(() => Math.floor(Date.now() / 1000));

  useEffect(() => {
    setNowUnix(Math.floor(Date.now() / 1000));
    if (!hasRepeatableTimer) return;
    const timer = window.setInterval(() => {
      setNowUnix(Math.floor(Date.now() / 1000));
    }, 30000);
    return () => window.clearInterval(timer);
  }, [hasRepeatableTimer]);

  const { sortedTraderRepeatables, repeatableTriageById } = useMemo(() => {
    const map = new Map<string, RepeatableQuestTriageItem>();
    const triaged = evaluateRepeatableQuestsTriage(
      traderRepeatables,
      questIndex,
      statusMaps,
      state.inventoryStacks,
      nowUnix
    );
    for (const item of triaged) {
      map.set(item.quest.questId, item);
    }
    const ordered: typeof traderRepeatables = triaged.map((item) => item.quest);
    const seenIds = new Set(ordered.map((rq) => rq.questId));
    for (const rq of traderRepeatables) {
      if (!seenIds.has(rq.questId)) {
        ordered.push(rq);
      }
    }
    return { sortedTraderRepeatables: ordered, repeatableTriageById: map };
  }, [traderRepeatables, questIndex, statusMaps, state.inventoryStacks, nowUnix]);

  const handInSummary = useMemo(
    () =>
      findHandInReadyObjectives(questIndex, statusMaps, state.inventoryStacks, state.loadout, {
        repeatableQuests,
      }),
    [questIndex, statusMaps, state.inventoryStacks, state.loadout, repeatableQuests]
  );

  const choiceForkMap = useMemo(
    () => buildChoiceForkMap(questIndex, statusMaps, traderStatusById),
    [questIndex, statusMaps, traderStatusById]
  );

  const { filteredQuests, totalLockedForTrader, totalCompletedForTrader } = useMemo(() => {
    const qLower = search.trim().toLowerCase();
    const seenBtrFamilies = new Set<string>();
    const list: QuestBranchDto[] = [];

    for (const quest of questIndex.allQuests) {
      if (quest.traderId !== activeTraderId) continue;

      // Collapse BTR variant duplicates cleanly
      const fam = questIndex.btrFamilyByQuestId.get(quest.questId);
      if (fam) {
        if (seenBtrFamilies.has(fam.familyKey)) continue;
        seenBtrFamilies.add(fam.familyKey);
        const resolvedId = resolveBtrActiveFamilyMember(fam, statusMaps) ?? fam.summaryQuestId;
        const resolvedQuest = questIndex.questById.get(resolvedId) ?? quest;
        list.push(resolvedQuest);
        continue;
      }

      list.push(quest);
    }

    let lockedCount = 0;
    let completedCount = 0;
    for (const q of list) {
      const st = getQuestStatus(q.questId, statusMaps);
      if (st === QuestStatus.Locked) lockedCount++;
      else if (st === QuestStatus.Success) completedCount++;
    }

    const filtered = list.filter((quest) => {
      const status = getQuestStatus(quest.questId, statusMaps);
      const cat = getQuestStatusCategory(status);
      if (hideCompleted && status === QuestStatus.Success) return false;
      if (hideLocked && status === QuestStatus.Locked) return false;
      if (statusFilter !== "all" && cat !== statusFilter) return false;
      if (kappaOnly && !questIndex.kappaRequiredIds.has(quest.questId)) return false;
      if (moddedOnly && !quest.isModded) return false;
      if (hasNoteOnly && !questNotes[quest.questId]) return false;
      if (qLower) {
        const title = getQuestDisplayTitle(quest).toLowerCase();
        if (!title.includes(qLower) && !quest.questId.toLowerCase().includes(qLower)) {
          return false;
        }
      }
      return true;
    });

    return {
      filteredQuests: filtered,
      totalLockedForTrader: lockedCount,
      totalCompletedForTrader: completedCount,
    };
  }, [
    questIndex,
    activeTraderId,
    statusMaps,
    statusFilter,
    search,
    kappaOnly,
    moddedOnly,
    hasNoteOnly,
    questNotes,
    hideCompleted,
    hideLocked,
  ]);

  // Keep selectedQuestId valid inside active trader list
  useEffect(() => {
    if (selectedQuestId && filteredQuests.some((q) => q.questId === selectedQuestId)) {
      return;
    }
    const firstActive =
      filteredQuests.find((q) => isQuestActiveStatus(getQuestStatus(q.questId, statusMaps))) ??
      filteredQuests.find((q) => isQuestAvailableStatus(getQuestStatus(q.questId, statusMaps))) ??
      filteredQuests[0] ??
      null;
    setSelectedQuestId(firstActive?.questId ?? null);
  }, [filteredQuests, selectedQuestId, statusMaps]);

  const selectedQuest = selectedQuestId
    ? (questIndex.questById.get(selectedQuestId) ?? null)
    : null;

  const activeTraderName = questIndex.traderById.get(activeTraderId)?.name ?? activeTraderId;
  const activeAccessEntry = traderAccessById.get(activeTraderId);
  const activeAccess = activeAccessEntry?.access ?? {
    kind: "unlocked" as const,
    unlockLevel: null,
    unlockQuestId: null,
    unlockQuestTitle: null,
    activeOrAvailableCount: 0,
    completedCount: 0,
    lockedQuestCount: 0,
  };
  const activeDisplay =
    activeAccessEntry?.display ?? describeTraderAccess(activeTraderId, activeAccess, questIndex, t);
  const activeUnlockQuestId =
    activeAccess.unlockQuestId && questIndex.questById.has(activeAccess.unlockQuestId)
      ? activeAccess.unlockQuestId
      : null;

  return (
    <div class="nqt-split-shell nqt-bytrader-layout">
      {/* Left Trader Rail */}
      <aside class="nqt-trader-rail" aria-label={t("traders.railAria")}>
        <div class="nqt-panel-head">{t("traders.railTitle")}</div>
        <div class="nqt-trader-rail-list">
          {questIndex.traders.map((trader) => {
            const color = questIndex.traderColorById.get(trader.traderId) ?? "#64748b";
            const counts = traderCounts.get(trader.traderId) ?? {
              total: 0,
              complete: 0,
              active: 0,
            };
            const pct = counts.total > 0 ? Math.round((counts.complete / counts.total) * 100) : 0;
            const info = traderStatusById.get(trader.traderId);
            const accessDisplay = traderAccessById.get(trader.traderId)?.display;
            const hardLocked = Boolean(accessDisplay?.isHardLocked);
            const questsLocked = Boolean(accessDisplay?.isQuestsLocked);
            const active = trader.traderId === activeTraderId;
            const readyCount = handInSummary.byTraderId.get(trader.traderId) ?? 0;

            return (
              <button
                key={trader.traderId}
                type="button"
                aria-pressed={active}
                class={`nqt-trader-rail-item ${active ? "is-active" : ""} ${hardLocked ? "is-locked" : questsLocked ? "is-quests-locked" : ""}`}
                style={{ borderLeftColor: active ? color : "transparent" }}
                title={hardLocked || questsLocked ? accessDisplay?.detailText : undefined}
                onClick={() => appStore.selectTrader(trader.traderId)}
              >
                <TraderAvatar
                  traderId={trader.traderId}
                  name={trader.name}
                  avatarUrl={trader.avatarUrl}
                  color={color}
                  size={30}
                  locked={hardLocked}
                />
                <div class="nqt-trader-rail-info">
                  <div class="nqt-trader-rail-top">
                    <span class="nqt-trader-rail-name">{trader.name}</span>
                    {hardLocked ? (
                      <span class="nqt-ll-badge is-locked">
                        <IconLock size={10} /> {accessDisplay?.badgeText ?? t("status.locked")}
                      </span>
                    ) : (
                      <div class="nqt-tag-row">
                        {questsLocked && accessDisplay && (
                          <span class="nqt-tasks-locked-pill is-quests-locked">
                            {accessDisplay.badgeText}
                          </span>
                        )}
                        {info && (
                          <span
                            class="nqt-ll-badge"
                            title={
                              info.loyaltyLevel >= 4
                                ? t("progress.llMax")
                                : t("tooltip.loyaltyLevel", { level: info.loyaltyLevel })
                            }
                          >
                            {info.loyaltyLevel >= 4 ? "♛" : `LL${info.loyaltyLevel}`}
                          </span>
                        )}
                      </div>
                    )}
                  </div>
                  <div class="nqt-progress-track is-thin">
                    <div
                      class="nqt-progress-fill"
                      style={{ width: `${pct}%`, backgroundColor: color }}
                    />
                  </div>
                  <div class="nqt-trader-rail-meta nqt-mono">
                    <span>
                      {t("traders.doneCount", {
                        complete: counts.complete,
                        total: counts.total,
                      })}
                    </span>
                    {counts.active > 0 && (
                      <span class="nqt-count-active">
                        {t("traders.activeCount", { count: counts.active })}
                      </span>
                    )}
                    {readyCount > 0 && (
                      <span class="nqt-tag nqt-tag-handin is-compact">
                        {t("handIn.traderReadyCount", { count: readyCount })}
                      </span>
                    )}
                  </div>
                </div>
              </button>
            );
          })}
        </div>
      </aside>

      {/* Center Quest List */}
      <section class="nqt-list-pane" aria-label={t("traders.listAria")}>
        {(activeDisplay.isHardLocked || activeDisplay.isQuestsLocked) && (
          <div
            class={`nqt-trader-locked-banner ${activeDisplay.isQuestsLocked ? "is-quests-locked" : ""}`}
          >
            <div class="nqt-trader-locked-banner-title">
              <IconLock size={13} />
              <strong>
                {activeDisplay.isHardLocked
                  ? t("traders.lockedBannerTitle", { trader: activeTraderName })
                  : t("traders.tasksLockedTitle", { trader: activeTraderName })}
              </strong>
            </div>
            {activeUnlockQuestId ? (
              <div class="nqt-trader-locked-banner-actions">
                <button
                  type="button"
                  class="nqt-link-btn"
                  onClick={() => appStore.openQuestDrawer(activeUnlockQuestId)}
                >
                  {activeDisplay.isPureLevelGate && activeAccess.unlockLevel !== null
                    ? t("traders.tasksLevelRequirement", {
                        quest: activeAccess.unlockQuestTitle ?? activeUnlockQuestId,
                        level: activeAccess.unlockLevel,
                      })
                    : t("traders.unlockedByQuest", {
                        quest: activeAccess.unlockQuestTitle ?? activeUnlockQuestId,
                      })}
                </button>
                <button
                  type="button"
                  class="nqt-btn-ghost-xs"
                  onClick={() => appStore.focusQuestPath(activeUnlockQuestId)}
                >
                  {t("detail.focusPath")}
                </button>
              </div>
            ) : activeDisplay.detailText ? (
              <div class="nqt-text-xs nqt-text-secondary">{activeDisplay.detailText}</div>
            ) : null}
          </div>
        )}

        <div class="nqt-filter-bar">
          <input
            type="search"
            class="nqt-input"
            placeholder={t("traders.filterPlaceholder")}
            value={search}
            onInput={(e) => setSearch(e.currentTarget.value)}
          />
          <select
            class="nqt-select"
            aria-label={t("traders.statusAria")}
            value={statusFilter}
            onChange={(e) => setStatusFilter(e.currentTarget.value as StatusFilter)}
          >
            <option value="all">{t("traders.allStatuses")}</option>
            <option value="active">{t("status.active")}</option>
            <option value="available">{t("status.available")}</option>
            <option value="locked">{t("status.locked")}</option>
            <option value="complete">{t("status.completed")}</option>
            <option value="failed">{t("status.failed")}</option>
          </select>
          <div class="nqt-filter-toggles">
            <label class="nqt-toggle-chip">
              <input
                type="checkbox"
                checked={hideCompleted}
                onChange={(e) => setHideCompleted(e.currentTarget.checked)}
              />
              <span>{t("traders.hideCompleted")}</span>
            </label>
            <label class="nqt-toggle-chip">
              <input
                type="checkbox"
                checked={hideLocked}
                onChange={(e) => setHideLocked(e.currentTarget.checked)}
              />
              <span>{t("traders.hideLocked")}</span>
            </label>
            <label class="nqt-toggle-chip">
              <input
                type="checkbox"
                checked={kappaOnly}
                onChange={(e) => setKappaOnly(e.currentTarget.checked)}
              />
              <span>{t("common.kappa")}</span>
            </label>
            <label class="nqt-toggle-chip">
              <input
                type="checkbox"
                checked={moddedOnly}
                onChange={(e) => setModdedOnly(e.currentTarget.checked)}
              />
              <span>{t("common.modded")}</span>
            </label>
            <label class="nqt-toggle-chip">
              <input
                type="checkbox"
                checked={hasNoteOnly}
                onChange={(e) => setHasNoteOnly(e.currentTarget.checked)}
              />
              <span>{t("notes.hasNoteFilter")}</span>
            </label>
          </div>
        </div>

        <div class="nqt-quest-list-scroll">
          {traderRepeatables.length > 0 && (
            <div class="nqt-repeatable-section">
              <div class="nqt-repeatable-head">
                {t("repeatable.heading", { count: traderRepeatables.length })}
              </div>
              {sortedTraderRepeatables.map((rq) => {
                const expiry = formatUnlockCountdown(rq.endTimeUnix, nowUnix * 1000);
                const isPinned = pinnedQuestIds.has(rq.questId);
                const triage = repeatableTriageById.get(rq.questId);
                const hasHandInReady = handInSummary.byQuestId.has(rq.questId);
                const targetMapId = triage?.primaryMapId ?? null;
                return (
                  <div
                    key={rq.questId}
                    class={`nqt-repeatable-card ${triage?.isInstantTurnIn ? "is-instant" : ""}`}
                  >
                    <div class="nqt-quest-row-top">
                      <span class="nqt-quest-row-title">{rq.title}</span>
                      <div class="nqt-tag-row">
                        {triage?.isInstantTurnIn ? (
                          <span class="nqt-tag nqt-tag-handin is-compact">
                            {t("ops.instantTurnIn")}
                          </span>
                        ) : (
                          hasHandInReady && (
                            <span class="nqt-tag nqt-tag-handin is-compact">
                              {t("handIn.badge")}
                            </span>
                          )
                        )}
                        {triage && triage.synergyStoryQuestCount > 0 && targetMapId && (
                          <button
                            type="button"
                            class="nqt-tag nqt-tag-synergy is-compact nqt-ops-synergy-btn"
                            title={t("ops.mapSynergyTitle", {
                              map: triage.synergyMapNames[0] ?? targetMapId,
                            })}
                            onClick={() => appStore.openRaidPrepForMap(targetMapId)}
                          >
                            {t("ops.mapSynergy", { count: triage.synergyStoryQuestCount })}
                            {triage.synergyMapNames[0] ? ` · ${triage.synergyMapNames[0]}` : ""}
                          </button>
                        )}
                        <PinQuestButton questId={rq.questId} pinned={isPinned} compact />
                        <RepeatableCategoryBadge category={rq.category} compact />
                        <QuestStatusBadge status={rq.status} compact />
                      </div>
                    </div>
                    <div class="nqt-quest-row-meta nqt-mono">
                      {triage?.isExpiringSoon && expiry ? (
                        <span class="nqt-ops-expiring-pill">
                          {t("ops.expiringSoon", { duration: expiry })}
                        </span>
                      ) : expiry ? (
                        <span class="nqt-timegate-pill">
                          {t("repeatable.expiresIn", { duration: expiry })}
                        </span>
                      ) : rq.endTimeUnix ? (
                        <span class="nqt-text-muted">{t("repeatable.expired")}</span>
                      ) : null}
                      {rq.xpReward > 0 && (
                        <span class="nqt-ok-text">
                          {t("repeatable.xpReward", { xp: formatNumber(rq.xpReward, locale) })}
                        </span>
                      )}
                    </div>
                    {rq.objectives.length > 0 && (
                      <div class="nqt-repeatable-objs">
                        {rq.objectives.map((obj) => {
                          const reqCount = Math.max(1, obj.requiredCount || 1);
                          const curCount = Math.min(reqCount, Math.max(0, obj.currentCount || 0));
                          const pct =
                            obj.state === ObjectiveProgressState.Complete
                              ? 100
                              : Math.min(100, Math.round((curCount / reqCount) * 100));
                          const mapLbl = formatMapRefLabel(obj.map, questIndex.mapById);
                          return (
                            <div key={obj.objectiveId} class="nqt-repeatable-obj">
                              <div class="nqt-repeatable-obj-top">
                                <span>{obj.text}</span>
                                <span class="nqt-mono nqt-text-muted">
                                  {formatNumber(curCount, locale)}/{formatNumber(reqCount, locale)}
                                </span>
                              </div>
                              <div class="nqt-obj-tags">
                                {mapLbl && <span class="nqt-tag">{mapLbl}</span>}
                                <RaidConstraintsPills constraints={obj.raidConstraints} />
                              </div>
                              <div class="nqt-progress-track is-thin">
                                <div
                                  class={`nqt-progress-fill ${pct >= 100 ? "is-complete" : ""}`}
                                  style={{ width: `${pct}%` }}
                                />
                              </div>
                            </div>
                          );
                        })}
                      </div>
                    )}
                    {rq.rewards.length > 0 && (
                      <div class="nqt-repeatable-rewards">
                        {rq.rewards.slice(0, 4).map((r, idx) => {
                          const disp = formatRewardDisplay(r, locale);
                          const amt = formatRewardAmount(r, locale);
                          return (
                            <span key={`${r.type}-${idx}`} class="nqt-tag">
                              {amt ? `${amt} ` : ""}
                              {disp.label}
                            </span>
                          );
                        })}
                      </div>
                    )}
                  </div>
                );
              })}
            </div>
          )}

          {filteredQuests.length === 0 ? (
            activeAccess.kind !== "unlocked" || (hideLocked && totalLockedForTrader > 0) ? (
              <div class="nqt-trader-tasks-locked-card">
                <div class="nqt-trader-locked-banner-title">
                  <IconLock size={15} />
                  <strong>
                    {activeDisplay.isHardLocked
                      ? t("traders.lockedBannerTitle", { trader: activeTraderName })
                      : t("traders.tasksLockedTitle", { trader: activeTraderName })}
                  </strong>
                </div>
                <p class="nqt-text-secondary nqt-text-sm nqt-trader-tasks-locked-desc">
                  {activeDisplay.isPureLevelGate && activeAccess.unlockLevel !== null
                    ? t("traders.tasksLevelRequirement", {
                        quest: activeAccess.unlockQuestTitle ?? "",
                        level: activeAccess.unlockLevel,
                      })
                    : activeAccess.unlockQuestTitle
                      ? t("traders.unlockViaQuest", { quest: activeAccess.unlockQuestTitle })
                      : t("traders.tasksLockedGeneric", { count: totalLockedForTrader })}
                </p>
                <div class="nqt-trader-locked-card-actions">
                  {activeUnlockQuestId && (
                    <button
                      type="button"
                      class="nqt-btn nqt-btn-xs"
                      onClick={() => appStore.openQuestDrawer(activeUnlockQuestId)}
                    >
                      {activeAccess.unlockQuestTitle ?? activeUnlockQuestId}
                    </button>
                  )}
                  {totalLockedForTrader > 0 && (hideLocked || statusFilter !== "all") && (
                    <button
                      type="button"
                      class="nqt-btn nqt-btn-primary nqt-btn-xs"
                      onClick={() => {
                        setHideLocked(false);
                        setStatusFilter("all");
                      }}
                    >
                      {t("traders.showAllLocked", {
                        count: formatNumber(totalLockedForTrader, locale),
                      })}
                    </button>
                  )}
                </div>
              </div>
            ) : (
              <div class="nqt-empty-state">
                <strong>{t("traders.emptyTitle")}</strong>
                <p>{t("traders.emptyHint")}</p>
                <div class="nqt-tag-row">
                  {hideCompleted && totalCompletedForTrader > 0 && (
                    <button
                      type="button"
                      class="nqt-btn nqt-btn-xs"
                      onClick={() => setHideCompleted(false)}
                    >
                      {t("traders.showCompleted")}
                    </button>
                  )}
                  {(statusFilter !== "all" || search || kappaOnly || moddedOnly || hasNoteOnly) && (
                    <button
                      type="button"
                      class="nqt-btn nqt-btn-xs"
                      onClick={() => {
                        setStatusFilter("all");
                        setSearch("");
                        setKappaOnly(false);
                        setModdedOnly(false);
                        setHasNoteOnly(false);
                      }}
                    >
                      {t("progress.resetFilters")}
                    </button>
                  )}
                </div>
              </div>
            )
          ) : (
            filteredQuests.map((quest) => {
              const status = getQuestStatus(quest.questId, statusMaps);
              const progress = getObjectiveProgressSummary(
                quest,
                statusMaps,
                questIndex.flattenedObjectivesByQuestId.get(quest.questId)
              );
              const isSelected = quest.questId === selectedQuestId;
              const isKappa = questIndex.kappaRequiredIds.has(quest.questId);
              const isPinned = pinnedQuestIds.has(quest.questId);
              const fork = getChoiceComparisonForQuest(quest.questId, choiceForkMap);
              const derankRisks = collectQuestDerankRisks(
                quest,
                questIndex,
                traderStatusById,
                fork
              );
              const mapLabels = Array.from(
                new Set(
                  (questIndex.flattenedObjectivesByQuestId.get(quest.questId) ?? [])
                    .map((o) => formatMapRefLabel(o.node.map, questIndex.mapById))
                    .filter(Boolean)
                )
              ).slice(0, 2);

              return (
                <div
                  key={quest.questId}
                  role="button"
                  tabIndex={0}
                  class={`nqt-quest-row ${isSelected ? "is-active" : ""}`}
                  onClick={() => setSelectedQuestId(quest.questId)}
                  onKeyDown={(e) => {
                    if (e.key === "Enter" || e.key === " ") {
                      e.preventDefault();
                      setSelectedQuestId(quest.questId);
                    }
                  }}
                >
                  <div class="nqt-quest-row-top">
                    <span class="nqt-quest-row-title">{getQuestDisplayTitle(quest)}</span>
                    <div class="nqt-tag-row">
                      {handInSummary.byQuestId.has(quest.questId) && (
                        <span class="nqt-tag nqt-tag-handin is-compact">{t("handIn.badge")}</span>
                      )}
                      <PinQuestButton questId={quest.questId} pinned={isPinned} compact />
                      <QuestStatusBadge status={status} compact />
                    </div>
                  </div>
                  <div class="nqt-quest-row-meta">
                    {quest.minLevel !== null && (
                      <span class="nqt-mono nqt-text-muted">
                        {t("common.levelPlus", { level: quest.minLevel })}
                      </span>
                    )}
                    {mapLabels.length > 0 && (
                      <span class="nqt-text-secondary">{mapLabels.join(", ")}</span>
                    )}
                    {isKappa && <span class="nqt-tag nqt-tag-kappa">{t("common.kappa")}</span>}
                    {quest.isModded && (
                      <span class="nqt-tag nqt-tag-modded">{t("common.modded")}</span>
                    )}
                    {questNotes[quest.questId] && (
                      <span class="nqt-tag nqt-tag-note" title={questNotes[quest.questId]}>
                        {t("notes.badge")}
                      </span>
                    )}
                    <EventCategoryBadge event={quest.event} compact />
                    <ChoiceForkBadge questId={quest.questId} fork={fork} compact />
                    <DerankRiskBadge risks={derankRisks} compact />
                  </div>
                  {progress.total > 0 && (
                    <div class="nqt-quest-row-progress">
                      <div class="nqt-progress-track is-thin">
                        <div
                          class={`nqt-progress-fill ${status === QuestStatus.Success ? "is-complete" : ""}`}
                          style={{ width: `${progress.percent}%` }}
                        />
                      </div>
                      <span class="nqt-mono nqt-text-muted">
                        {progress.completed}/{progress.total}
                      </span>
                    </div>
                  )}
                </div>
              );
            })
          )}
        </div>
      </section>

      {/* Right Split Detail Pane */}
      <section class="nqt-detail-pane" aria-label={t("traders.detailAria")}>
        {selectedQuest ? (
          <div class="nqt-detail-pane-scroll">
            <QuestDetailContent
              quest={selectedQuest}
              questIndex={questIndex}
              statusMaps={statusMaps}
              onSelectQuest={(nextId) => {
                const target = questIndex.questById.get(nextId);
                if (target && target.traderId === activeTraderId) {
                  setSelectedQuestId(nextId);
                } else {
                  appStore.openQuestDrawer(nextId);
                }
              }}
            />
          </div>
        ) : (
          <div class="nqt-empty-state">
            <strong>{t("traders.selectTitle")}</strong>
            <p>{t("traders.selectHint")}</p>
          </div>
        )}
      </section>
    </div>
  );
}
