import type { JSX } from "preact";
import { useEffect, useMemo, useState } from "preact/hooks";
import { CraftSuggestionsBadge } from "../../components/CraftSuggestionsBadge";
import { PinQuestButton, QuestStatusBadge } from "../../components/StatusViews";
import { TraderOffersBadge } from "../../components/TraderOffersBadge";
import { findCraftSuggestionsForTpls } from "../../domain/hideoutIntel";
import {
  computeGunsmithReadiness,
  type GunsmithReadinessResult,
} from "../../domain/itemAllocation";
import {
  type BuiltQuestIndex,
  extractGunsmithQuests,
  getQuestDisplayTitle,
  getQuestStatus,
  isQuestActiveStatus,
  isQuestAvailableStatus,
  type LiveStatusMaps,
} from "../../domain/questIndex";
import { evaluateTraderOffersForTpls } from "../../domain/traderOffers";
import { formatNumber, type Translator } from "../../i18n";
import { useTranslation } from "../../i18n/useTranslation";
import { appStore, useAppStore } from "../../state/store";
import {
  ObjectiveProgressState,
  type QuestNumericComparisonDto,
  QuestStatus,
  type QuestWeaponAssemblyRequirementDto,
  type RequiredItemCategoryCountDto,
  type RequiredItemInventoryStackDto,
} from "../../types/api";

function formatComp(c: QuestNumericComparisonDto | null, unit = ""): string {
  if (!c || c.value <= 0) return "";
  return `${c.compareMethod} ${c.value}${unit}`;
}

interface BuildSpecConstraint {
  key: string;
  label: string;
  value: string;
}

function extractTargetBuildSpecs(
  spec: QuestWeaponAssemblyRequirementDto,
  t: Translator
): BuildSpecConstraint[] {
  const rows: BuildSpecConstraint[] = [];
  const add = (key: string, label: string, comp: QuestNumericComparisonDto | null, unit = "") => {
    const val = formatComp(comp, unit);
    if (val) rows.push({ key, label, value: val });
  };

  add("dur", t("detail.specDurability"), spec.durability, "%");
  add("ergo", t("detail.specErgonomics"), spec.ergonomics);
  add("recoil", t("progress.recoilSum"), spec.recoil);
  add(
    "range",
    t("progress.gunsmithEffectiveDistance"),
    spec.effectiveDistance,
    ` ${t("detail.unitMeters")}`
  );
  add("acc", t("progress.gunsmithBaseAccuracy"), spec.baseAccuracy);
  add("weight", t("detail.specWeight"), spec.weight, ` ${t("detail.unitKg")}`);
  if (spec.width && spec.height && spec.width.value > 0 && spec.height.value > 0) {
    rows.push({
      key: "size",
      label: t("progress.maxSize"),
      value: t("detail.unitCells", {
        op: spec.width.compareMethod,
        w: spec.width.value,
        h: spec.height.value,
      }),
    });
  }
  add("mag", t("progress.magCapacity"), spec.magazineCapacity, ` ${t("detail.unitRounds")}`);
  add("vel", t("detail.specMuzzleVelocity"), spec.muzzleVelocity, ` ${t("detail.unitMps")}`);
  add("tac", t("detail.specEmptyTactical"), spec.emptyTacticalSlot);

  return rows;
}

function ReadinessBadge({
  readiness,
  t,
}: {
  readiness: GunsmithReadinessResult;
  t: Translator;
}): JSX.Element {
  const label =
    readiness.status === "ready"
      ? t("progress.readinessOwned", {
          owned: readiness.ownedCount,
          total: readiness.totalChecks,
        })
      : readiness.status === "partial"
        ? t("progress.readinessPartial", {
            owned: readiness.ownedCount,
            total: readiness.totalChecks,
          })
        : t("progress.readinessMissing", {
            owned: readiness.ownedCount,
            total: readiness.totalChecks,
          });

  return <span class={`nqt-readiness-badge is-${readiness.status} nqt-mono`}>{label}</span>;
}

export interface GunsmithTabProps {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  inventoryStacks?: readonly RequiredItemInventoryStackDto[];
  categoryCounts?: Readonly<Record<string, RequiredItemCategoryCountDto>>;
  t: Translator;
}

type ReadinessFilter = "all" | "ready" | "missing";

export function GunsmithTab({
  questIndex,
  statusMaps,
  inventoryStacks,
  categoryCounts,
  t,
}: GunsmithTabProps): JSX.Element {
  const { locale } = useTranslation();
  const state = useAppStore();
  const gunsmithQuests = useMemo(() => extractGunsmithQuests(questIndex), [questIndex]);
  const [readinessFilter, setReadinessFilter] = useState<ReadinessFilter>("all");
  const [hideCompleted, setHideCompleted] = useState(true);
  const [hideLocked, setHideLocked] = useState(true);
  const [selectedId, setSelectedId] = useState<string | null>(null);

  const assortmentUnlockByTpl = useMemo(() => {
    const map = new Map<string, { questId: string; questTitle: string }>();
    for (const q of questIndex.allQuests) {
      const qTitle = getQuestDisplayTitle(q);
      for (const reward of q.rewards ?? []) {
        if (reward.type.trim().toLowerCase() !== "assortmentunlock") continue;
        const tpl = reward.sourceItemTpl?.trim().toLowerCase();
        if (tpl && !map.has(tpl)) {
          map.set(tpl, { questId: q.questId, questTitle: qTitle });
        }
      }
    }
    return map;
  }, [questIndex]);

  const enriched = useMemo(() => {
    return gunsmithQuests.map((entry) => ({
      entry,
      status: getQuestStatus(entry.quest.questId, statusMaps),
      readiness: computeGunsmithReadiness(entry, inventoryStacks, categoryCounts),
    }));
  }, [gunsmithQuests, statusMaps, inventoryStacks, categoryCounts]);

  const { nextUpQuestId, hiddenLockedCount } = useMemo(() => {
    if (!hideLocked) {
      return { nextUpQuestId: null as string | null, hiddenLockedCount: 0 };
    }
    const hasActiveOrAvailable = enriched.some(
      (item) => isQuestActiveStatus(item.status) || isQuestAvailableStatus(item.status)
    );
    const lockedItems = enriched.filter((item) => item.status === QuestStatus.Locked);
    if (lockedItems.length === 0) {
      return { nextUpQuestId: null as string | null, hiddenLockedCount: 0 };
    }
    if (hasActiveOrAvailable) {
      return { nextUpQuestId: null as string | null, hiddenLockedCount: lockedItems.length };
    }
    const sortedLocked = [...lockedItems].sort((a, b) => {
      const pA = a.entry.partNumber ?? Number.MAX_SAFE_INTEGER;
      const pB = b.entry.partNumber ?? Number.MAX_SAFE_INTEGER;
      if (pA !== pB) return pA - pB;
      return (a.entry.quest.minLevel ?? 999) - (b.entry.quest.minLevel ?? 999);
    });
    const nextUp = sortedLocked[0]?.entry.quest.questId ?? null;
    return {
      nextUpQuestId: nextUp,
      hiddenLockedCount: Math.max(0, lockedItems.length - (nextUp ? 1 : 0)),
    };
  }, [enriched, hideLocked]);

  const visibilityFiltered = useMemo(() => {
    return enriched.filter((item) => {
      if (hideCompleted && item.status === QuestStatus.Success) return false;
      if (
        hideLocked &&
        item.status === QuestStatus.Locked &&
        item.entry.quest.questId !== nextUpQuestId
      ) {
        return false;
      }
      return true;
    });
  }, [enriched, hideCompleted, hideLocked, nextUpQuestId]);

  const counts = useMemo(() => {
    let all = 0;
    let ready = 0;
    let missing = 0;
    for (const item of visibilityFiltered) {
      all++;
      if (item.readiness.status === "ready") ready++;
      else missing++;
    }
    return { all, ready, missing };
  }, [visibilityFiltered]);

  const filtered = useMemo(() => {
    return visibilityFiltered.filter((item) => {
      if (readinessFilter === "ready" && item.readiness.status !== "ready") return false;
      if (readinessFilter === "missing" && item.readiness.status === "ready") return false;
      return true;
    });
  }, [visibilityFiltered, readinessFilter]);

  useEffect(() => {
    if (selectedId && filtered.some((e) => e.entry.quest.questId === selectedId)) {
      return;
    }
    const firstActive =
      filtered.find((e) => isQuestActiveStatus(e.status)) ??
      filtered.find((e) => isQuestAvailableStatus(e.status)) ??
      filtered[0];
    setSelectedId(firstActive?.entry.quest.questId ?? null);
  }, [filtered, selectedId]);

  const activeItem =
    filtered.find((e) => e.entry.quest.questId === selectedId) ?? filtered[0] ?? null;

  const activeChainIdx = activeItem
    ? enriched.findIndex((e) => e.entry.quest.questId === activeItem.entry.quest.questId)
    : -1;
  const prevChainItem = activeChainIdx > 0 ? enriched[activeChainIdx - 1] : null;
  const nextChainItem =
    activeChainIdx >= 0 && activeChainIdx < enriched.length - 1
      ? enriched[activeChainIdx + 1]
      : null;

  const navigateToChainItem = (target: (typeof enriched)[number] | null) => {
    if (!target) return;
    if (hideCompleted && target.status === QuestStatus.Success) {
      setHideCompleted(false);
    }
    if (
      hideLocked &&
      target.status === QuestStatus.Locked &&
      target.entry.quest.questId !== nextUpQuestId
    ) {
      setHideLocked(false);
    }
    if (readinessFilter !== "all") {
      setReadinessFilter("all");
    }
    setSelectedId(target.entry.quest.questId);
  };

  if (gunsmithQuests.length === 0) {
    return (
      <div class="nqt-empty-state">
        <strong>{t("progress.noGunsmith")}</strong>
      </div>
    );
  }

  return (
    <div class="nqt-split-shell nqt-gunsmith-split">
      <div class="nqt-list-pane">
        <div class="nqt-panel-head">{t("progress.gunsmithBuilds", { count: filtered.length })}</div>
        <div class="nqt-filter-bar">
          <div class="nqt-segmented" role="group" aria-label={t("progress.tabGunsmith")}>
            <button
              type="button"
              class={`nqt-seg-btn ${readinessFilter === "all" ? "is-active" : ""}`}
              aria-pressed={readinessFilter === "all"}
              onClick={() => setReadinessFilter("all")}
            >
              {t("progress.gunsmithAll", { count: counts.all })}
            </button>
            <button
              type="button"
              class={`nqt-seg-btn ${readinessFilter === "ready" ? "is-active" : ""}`}
              aria-pressed={readinessFilter === "ready"}
              onClick={() => setReadinessFilter("ready")}
            >
              {t("progress.gunsmithHardwareOwned", { count: counts.ready })}
            </button>
            <button
              type="button"
              class={`nqt-seg-btn ${readinessFilter === "missing" ? "is-active" : ""}`}
              aria-pressed={readinessFilter === "missing"}
              onClick={() => setReadinessFilter("missing")}
            >
              {t("progress.gunsmithMissingParts", { count: counts.missing })}
            </button>
          </div>
          <div class="nqt-filter-toggles">
            <label class="nqt-toggle-chip">
              <input
                type="checkbox"
                checked={hideCompleted}
                onChange={(e) => setHideCompleted(e.currentTarget.checked)}
              />
              <span>{t("progress.gunsmithHideCompleted")}</span>
            </label>
            <label class="nqt-toggle-chip">
              <input
                type="checkbox"
                checked={hideLocked}
                onChange={(e) => setHideLocked(e.currentTarget.checked)}
              />
              <span>{t("progress.gunsmithHideLocked")}</span>
            </label>
          </div>
        </div>

        <div class="nqt-quest-list-scroll">
          {filtered.length === 0 ? (
            <div class="nqt-empty-state">
              <strong>{t("progress.gunsmithEmptyFiltered")}</strong>
              <div class="nqt-tag-row">
                {(hideCompleted || hideLocked || readinessFilter !== "all") && (
                  <button
                    type="button"
                    class="nqt-btn nqt-btn-xs"
                    onClick={() => {
                      setHideCompleted(false);
                      setHideLocked(false);
                      setReadinessFilter("all");
                    }}
                  >
                    {t("progress.gunsmithShowAll")}
                  </button>
                )}
              </div>
            </div>
          ) : (
            filtered.map(({ entry, status, readiness }) => {
              const active = entry.quest.questId === activeItem?.entry.quest.questId;
              const isNextUp = entry.quest.questId === nextUpQuestId;
              return (
                <button
                  key={entry.quest.questId}
                  type="button"
                  aria-pressed={active}
                  class={`nqt-quest-row ${active ? "is-active" : ""}`}
                  onClick={() => setSelectedId(entry.quest.questId)}
                >
                  <div class="nqt-quest-row-top">
                    <span class="nqt-quest-row-title">{entry.title}</span>
                    <div class="nqt-tag-row">
                      {isNextUp && (
                        <span class="nqt-tag nqt-tag-timegate is-compact">
                          {t("progress.gunsmithNextUp")}
                        </span>
                      )}
                      <QuestStatusBadge status={status} compact />
                    </div>
                  </div>
                  <div class="nqt-quest-row-meta nqt-mono">
                    <span>
                      {entry.quest.minLevel !== null
                        ? t("common.levelPlus", { level: entry.quest.minLevel })
                        : "Lv —"}
                    </span>
                    <ReadinessBadge readiness={readiness} t={t} />
                  </div>
                </button>
              );
            })
          )}
        </div>

        {hideLocked && hiddenLockedCount > 0 && (
          <div class="nqt-gunsmith-list-footer nqt-text-muted nqt-text-xs">
            <span>
              {nextUpQuestId
                ? t("progress.gunsmithNextUpNote", { count: hiddenLockedCount })
                : t("progress.gunsmithLockedHiddenNote", { count: hiddenLockedCount })}
            </span>
          </div>
        )}
      </div>

      <div class="nqt-detail-pane">
        {!activeItem ? (
          <div class="nqt-empty-state">
            <strong>{t("progress.gunsmithEmptyFiltered")}</strong>
            {(hideCompleted || hideLocked || readinessFilter !== "all") && (
              <div class="nqt-tag-row">
                <button
                  type="button"
                  class="nqt-btn nqt-btn-xs"
                  onClick={() => {
                    setHideCompleted(false);
                    setHideLocked(false);
                    setReadinessFilter("all");
                  }}
                >
                  {t("progress.gunsmithShowAll")}
                </button>
              </div>
            )}
          </div>
        ) : (
          <div class="nqt-detail-pane-scroll">
            {/* Build Sheet Header */}
            <div class="nqt-detail-hero">
              <div class="nqt-quest-row-top">
                <div class="nqt-tag-row">
                  <h3 class="nqt-detail-title">{activeItem.entry.title}</h3>
                  {activeItem.entry.quest.minLevel !== null && (
                    <span class="nqt-tag nqt-mono">
                      {t("common.levelPlus", { level: activeItem.entry.quest.minLevel })}
                    </span>
                  )}
                </div>
                <div class="nqt-tag-row">
                  {activeItem.entry.quest.questId === nextUpQuestId && (
                    <span class="nqt-tag nqt-tag-timegate">{t("progress.gunsmithNextUp")}</span>
                  )}
                  <ReadinessBadge readiness={activeItem.readiness} t={t} />
                  <QuestStatusBadge status={activeItem.status} />
                </div>
              </div>

              <div class="nqt-gunsmith-header-bar">
                <div class="nqt-detail-actions">
                  <PinQuestButton
                    questId={activeItem.entry.quest.questId}
                    pinned={state.pinnedQuestIds.has(activeItem.entry.quest.questId)}
                    showLabel
                  />
                  <button
                    type="button"
                    class="nqt-btn nqt-btn-secondary"
                    onClick={() => appStore.openQuestDrawer(activeItem.entry.quest.questId)}
                  >
                    {t("progress.gunsmithOpenQuest")}
                  </button>
                  <button
                    type="button"
                    class="nqt-btn nqt-btn-primary"
                    onClick={() => appStore.focusQuestPath(activeItem.entry.quest.questId)}
                  >
                    {t("detail.focusPath")}
                  </button>
                </div>

                <div class="nqt-gunsmith-nav">
                  <button
                    type="button"
                    class="nqt-btn nqt-btn-xs"
                    disabled={!prevChainItem}
                    title={prevChainItem?.entry.title}
                    onClick={() => navigateToChainItem(prevChainItem)}
                  >
                    {t("progress.gunsmithPrevPart")}
                  </button>
                  <button
                    type="button"
                    class="nqt-btn nqt-btn-xs"
                    disabled={!nextChainItem}
                    title={nextChainItem?.entry.title}
                    onClick={() => navigateToChainItem(nextChainItem)}
                  >
                    {t("progress.gunsmithNextPart")}
                  </button>
                </div>
              </div>
            </div>

            {activeItem.entry.objectives.map((obj, idx) => {
              const live = statusMaps.objectiveById.get(obj.objectiveId);
              const done =
                activeItem.status === QuestStatus.Success ||
                live?.state === ObjectiveProgressState.Complete;
              const spec = obj.weaponAssembly;
              const objReadiness = spec
                ? computeGunsmithReadiness({ objectives: [obj] }, inventoryStacks, categoryCounts)
                : null;
              const specConstraints = spec ? extractTargetBuildSpecs(spec, t) : [];

              const weaponTpls = spec?.targetItemTpls ?? [];
              const weaponLabels =
                spec?.targetItemLabels && spec.targetItemLabels.length > 0
                  ? spec.targetItemLabels
                  : weaponTpls;
              const partTpls = spec?.containsItemTpls ?? [];
              const partLabels =
                spec?.containsItemLabels && spec.containsItemLabels.length > 0
                  ? spec.containsItemLabels
                  : partTpls;
              const catIds = spec?.requiredCategoryIds ?? [];
              const catLabels =
                spec?.requiredCategoryLabels && spec.requiredCategoryLabels.length > 0
                  ? spec.requiredCategoryLabels
                  : catIds;

              return (
                <div key={obj.objectiveId || idx} class="nqt-gunsmith-sheet">
                  <div class="nqt-obj-card">
                    <div class="nqt-obj-top">
                      <span class={`nqt-obj-glyph ${done ? "is-complete" : ""}`}>
                        {done ? "✓" : "·"}
                      </span>
                      <div class="nqt-obj-text">
                        {obj.conditionText || t("progress.buildWeaponFallback")}
                      </div>
                    </div>
                  </div>

                  {spec && (
                    <>
                      {/* Section 1: Required Hardware Checklist */}
                      <section class="nqt-gunsmith-section">
                        <h4 class="nqt-section-heading">{t("progress.gunsmithHardwareHeading")}</h4>

                        <div class="nqt-gunsmith-checklist">
                          {weaponLabels.length > 0 && (
                            <div class="nqt-gunsmith-group">
                              <div class="nqt-gunsmith-group-label">
                                {t("progress.gunsmithBaseWeapon")}
                              </div>
                              <div class="nqt-gunsmith-check-items">
                                {weaponLabels.map((lbl, wIdx) => {
                                  const tpl = weaponTpls[wIdx] ?? "";
                                  const owned =
                                    tpl && objReadiness
                                      ? (objReadiness.partOwnedByTpl[tpl] ?? 0)
                                      : 0;
                                  const equipped =
                                    tpl && objReadiness
                                      ? (objReadiness.partEquippedByTpl[tpl] ?? 0)
                                      : 0;
                                  const hasIt = owned > 0;
                                  const craftSuggestions = tpl
                                    ? findCraftSuggestionsForTpls(
                                        [tpl],
                                        state.hideoutProgress,
                                        questIndex,
                                        statusMaps
                                      )
                                    : [];
                                  const unlockQuest = tpl
                                    ? assortmentUnlockByTpl.get(tpl.trim().toLowerCase())
                                    : undefined;
                                  const traderOffers =
                                    !hasIt && tpl
                                      ? evaluateTraderOffersForTpls([tpl], {
                                          traderOffers: state.meta?.traderOffers,
                                          questIndex,
                                          statusMaps,
                                          traderStatusById: state.traderStatusById,
                                          inventoryStacks: inventoryStacks ?? state.inventoryStacks,
                                          localeCode: locale,
                                        })
                                      : [];

                                  return (
                                    <div
                                      key={`w-${tpl || lbl}-${wIdx}`}
                                      class={`nqt-gunsmith-check-row ${hasIt ? "is-owned" : "is-missing"}`}
                                    >
                                      <span class="nqt-gunsmith-check-main">
                                        <span class="nqt-mono">{hasIt ? "✓" : "·"}</span>
                                        <strong>{lbl}</strong>
                                      </span>
                                      <div class="nqt-tag-row">
                                        {!hasIt && craftSuggestions.length > 0 && (
                                          <CraftSuggestionsBadge
                                            suggestions={craftSuggestions}
                                            compact
                                          />
                                        )}
                                        {!hasIt && unlockQuest && (
                                          <button
                                            type="button"
                                            class="nqt-link-chip"
                                            onClick={() =>
                                              appStore.openQuestDrawer(unlockQuest.questId)
                                            }
                                          >
                                            {t("progress.gunsmithUnlockVia", {
                                              quest: unlockQuest.questTitle,
                                            })}
                                          </button>
                                        )}
                                        {equipped > 0 && (
                                          <span class="nqt-equipped-pill nqt-mono">
                                            {t("progress.gunsmithEquippedPill", {
                                              count: formatNumber(equipped, locale),
                                            })}
                                          </span>
                                        )}
                                        <span
                                          class={`nqt-stash-tag nqt-mono ${hasIt ? "is-owned" : "is-missing"}`}
                                        >
                                          {t("progress.gunsmithOwnedRatio", {
                                            owned: formatNumber(owned, locale),
                                            needed: formatNumber(1, locale),
                                          })}
                                        </span>
                                      </div>
                                      {!hasIt && traderOffers.length > 0 && (
                                        <div class="nqt-gunsmith-check-offers">
                                          <TraderOffersBadge offers={traderOffers} compact />
                                        </div>
                                      )}
                                    </div>
                                  );
                                })}
                              </div>
                            </div>
                          )}

                          {partLabels.length > 0 && (
                            <div class="nqt-gunsmith-group">
                              <div class="nqt-gunsmith-group-label">
                                {t("progress.gunsmithAttachments")}
                              </div>
                              <div class="nqt-gunsmith-check-items">
                                {partLabels.map((lbl, pIdx) => {
                                  const tpl = partTpls[pIdx] ?? "";
                                  const owned =
                                    tpl && objReadiness
                                      ? (objReadiness.partOwnedByTpl[tpl] ?? 0)
                                      : 0;
                                  const equipped =
                                    tpl && objReadiness
                                      ? (objReadiness.partEquippedByTpl[tpl] ?? 0)
                                      : 0;
                                  const hasIt = owned > 0;
                                  const craftSuggestions =
                                    !hasIt && tpl
                                      ? findCraftSuggestionsForTpls(
                                          [tpl],
                                          state.hideoutProgress,
                                          questIndex,
                                          statusMaps
                                        )
                                      : [];
                                  const unlockQuest =
                                    !hasIt && tpl
                                      ? assortmentUnlockByTpl.get(tpl.trim().toLowerCase())
                                      : undefined;
                                  const traderOffers =
                                    !hasIt && tpl
                                      ? evaluateTraderOffersForTpls([tpl], {
                                          traderOffers: state.meta?.traderOffers,
                                          questIndex,
                                          statusMaps,
                                          traderStatusById: state.traderStatusById,
                                          inventoryStacks: inventoryStacks ?? state.inventoryStacks,
                                          localeCode: locale,
                                        })
                                      : [];

                                  return (
                                    <div
                                      key={`p-${tpl || lbl}-${pIdx}`}
                                      class={`nqt-gunsmith-check-row ${hasIt ? "is-owned" : "is-missing"}`}
                                    >
                                      <span class="nqt-gunsmith-check-main">
                                        <span class="nqt-mono">{hasIt ? "✓" : "·"}</span>
                                        <span>{lbl}</span>
                                      </span>
                                      <div class="nqt-tag-row">
                                        {craftSuggestions.length > 0 && (
                                          <CraftSuggestionsBadge
                                            suggestions={craftSuggestions}
                                            compact
                                          />
                                        )}
                                        {unlockQuest && (
                                          <button
                                            type="button"
                                            class="nqt-link-chip"
                                            onClick={() =>
                                              appStore.openQuestDrawer(unlockQuest.questId)
                                            }
                                          >
                                            {t("progress.gunsmithUnlockVia", {
                                              quest: unlockQuest.questTitle,
                                            })}
                                          </button>
                                        )}
                                        {equipped > 0 && (
                                          <span class="nqt-equipped-pill nqt-mono">
                                            {t("progress.gunsmithEquippedPill", {
                                              count: formatNumber(equipped, locale),
                                            })}
                                          </span>
                                        )}
                                        <span
                                          class={`nqt-stash-tag nqt-mono ${hasIt ? "is-owned" : "is-missing"}`}
                                        >
                                          {t("progress.gunsmithOwnedRatio", {
                                            owned: formatNumber(owned, locale),
                                            needed: formatNumber(1, locale),
                                          })}
                                        </span>
                                      </div>
                                      {!hasIt && traderOffers.length > 0 && (
                                        <div class="nqt-gunsmith-check-offers">
                                          <TraderOffersBadge offers={traderOffers} compact />
                                        </div>
                                      )}
                                    </div>
                                  );
                                })}
                              </div>
                            </div>
                          )}

                          {catLabels.length > 0 && (
                            <div class="nqt-gunsmith-group">
                              <div class="nqt-gunsmith-group-label">
                                {t("progress.gunsmithCategories")}
                              </div>
                              <div class="nqt-gunsmith-check-items">
                                {catLabels.map((lbl, cIdx) => {
                                  const catId = catIds[cIdx] ?? "";
                                  const owned =
                                    catId && objReadiness
                                      ? (objReadiness.categoryOwnedById[catId] ?? 0)
                                      : 0;
                                  const hasIt = owned > 0;
                                  return (
                                    <div
                                      key={`c-${catId || lbl}-${cIdx}`}
                                      class={`nqt-gunsmith-check-row ${hasIt ? "is-owned" : "is-missing"}`}
                                    >
                                      <span class="nqt-gunsmith-check-main">
                                        <span class="nqt-mono">{hasIt ? "✓" : "·"}</span>
                                        <span>{lbl}</span>
                                      </span>
                                      <span
                                        class={`nqt-stash-tag nqt-mono ${hasIt ? "is-owned" : "is-missing"}`}
                                      >
                                        {t("progress.gunsmithOwnedRatio", {
                                          owned: formatNumber(owned, locale),
                                          needed: formatNumber(1, locale),
                                        })}
                                      </span>
                                    </div>
                                  );
                                })}
                              </div>
                            </div>
                          )}
                        </div>
                      </section>

                      {/* Section 2: Target Build Specifications */}
                      <section class="nqt-gunsmith-section">
                        <h4 class="nqt-section-heading">{t("progress.gunsmithSpecsHeading")}</h4>
                        <p class="nqt-gunsmith-stats-note nqt-text-xs">
                          {t("progress.gunsmithStatsNotice")}
                        </p>

                        {specConstraints.length === 0 ? (
                          <p class="nqt-text-muted nqt-text-sm">{t("progress.gunsmithNoSpecs")}</p>
                        ) : (
                          <div class="nqt-gunsmith-specs-grid">
                            {specConstraints.map((row) => (
                              <div key={row.key} class="nqt-gunsmith-spec-card">
                                <span class="nqt-spec-label">{row.label}</span>
                                <strong class="nqt-spec-val nqt-mono">{row.value}</strong>
                              </div>
                            ))}
                          </div>
                        )}
                      </section>
                    </>
                  )}
                </div>
              );
            })}
          </div>
        )}
      </div>
    </div>
  );
}
