import type { JSX } from "preact";
import { useEffect, useMemo, useState } from "preact/hooks";
import { isCraftRecipePinned } from "../../components/CraftSuggestionsBadge";
import { IconPin } from "../../components/Icons";
import { TraderOffersBadge } from "../../components/TraderOffersBadge";
import {
  computeHideoutUpgradeChain,
  makeHideoutPinKey,
  parseHideoutPinKey,
} from "../../domain/hideoutIntel";
import {
  type BuiltQuestIndex,
  formatDurationSeconds,
  getQuestDisplayTitle,
  getQuestStatus,
  type LiveStatusMaps,
} from "../../domain/questIndex";
import { evaluateTraderOffersForTpls } from "../../domain/traderOffers";
import { formatNumber, type Translator } from "../../i18n";
import { appStore, useAppStore } from "../../state/store";
import {
  type HideoutAreaProgressDto,
  type HideoutProgressResponseDto,
  QuestStatus,
} from "../../types/api";
import { clampPercent, formatCountdown } from "./progressUtils";

export interface HideoutTabProps {
  hideoutProgress: HideoutProgressResponseDto | null;
  questIndex?: BuiltQuestIndex | null;
  statusMaps?: LiveStatusMaps | null;
  locale: string;
  t: Translator;
}

type HideoutStatusFilter = "all" | "ready" | "constructing" | "in_progress" | "maxed" | "pinned";

export function HideoutTab({
  hideoutProgress,
  questIndex,
  statusMaps,
  locale,
  t,
}: HideoutTabProps): JSX.Element {
  const state = useAppStore();
  const effectiveQuestIndex = questIndex ?? state.questIndex;
  const effectiveStatusMaps = statusMaps ?? state.statusMaps;
  const areas = hideoutProgress?.areas ?? [];
  const activeCrafts = hideoutProgress?.activeCrafts ?? [];
  const [selectedType, setSelectedType] = useState<number | null>(null);
  const [statusFilter, setStatusFilter] = useState<HideoutStatusFilter>("all");
  const [hideCompleted, setHideCompleted] = useState(true);
  const [craftSearch, setCraftSearch] = useState("");
  const [craftableNowOnly, setCraftableNowOnly] = useState(false);
  const [unlockedLevelOnly, setUnlockedLevelOnly] = useState(false);
  const [expandedChains, setExpandedChains] = useState<Record<string, boolean>>({});
  const [nowUnix, setNowUnix] = useState(() => Math.floor(Date.now() / 1000));

  const hasActiveTimer = useMemo(
    () =>
      areas.some(
        (a) => a.isConstructing && Boolean(a.completeTimeUnix && a.completeTimeUnix > 0)
      ) ||
      activeCrafts.some(
        (c) => !c.isReadyToCollect && Boolean(c.completeTimeUnix && c.completeTimeUnix > 0)
      ),
    [areas, activeCrafts]
  );

  useEffect(() => {
    setNowUnix(Math.floor(Date.now() / 1000));
    if (!hasActiveTimer) {
      return;
    }
    const timer = window.setInterval(() => {
      setNowUnix(Math.floor(Date.now() / 1000));
    }, 1000);
    return () => window.clearInterval(timer);
  }, [hasActiveTimer]);

  const pinnedAreaTypes = useMemo(() => {
    const set = new Set<number>();
    for (const rawKey of state.pinnedHideoutTargets) {
      const parsed = parseHideoutPinKey(rawKey);
      if (parsed) {
        set.add(parsed.areaType);
      }
    }
    return set;
  }, [state.pinnedHideoutTargets]);

  const matchesFilter = (area: HideoutAreaProgressDto, filter: HideoutStatusFilter): boolean => {
    switch (filter) {
      case "ready":
        return Boolean(area.canUpgradeNow);
      case "constructing":
        return Boolean(area.isConstructing);
      case "in_progress":
        return area.currentLevel > 0 && area.currentLevel < area.maxLevel;
      case "maxed":
        return area.maxLevel > 0 && area.currentLevel >= area.maxLevel;
      case "pinned":
        return pinnedAreaTypes.has(area.type);
      default:
        return true;
    }
  };

  const filterCounts = useMemo(() => {
    let ready = 0;
    let constructing = 0;
    let inProgress = 0;
    let maxed = 0;
    let pinned = 0;
    for (const area of areas) {
      if (area.canUpgradeNow) ready++;
      if (area.isConstructing) constructing++;
      if (area.currentLevel > 0 && area.currentLevel < area.maxLevel) inProgress++;
      if (area.maxLevel > 0 && area.currentLevel >= area.maxLevel) maxed++;
      if (pinnedAreaTypes.has(area.type)) pinned++;
    }
    return {
      all: areas.length,
      ready,
      constructing,
      inProgress,
      maxed,
      pinned,
    };
  }, [areas, pinnedAreaTypes]);

  const isAreaMaxed = (area: HideoutAreaProgressDto): boolean =>
    area.maxLevel > 0 && area.currentLevel >= area.maxLevel;

  const { filteredAreas, hiddenMaxedCount } = useMemo(() => {
    const preHide = areas.filter((a) => matchesFilter(a, statusFilter));
    if (!hideCompleted || statusFilter === "maxed") {
      return { filteredAreas: preHide, hiddenMaxedCount: 0 };
    }
    const visible: HideoutAreaProgressDto[] = [];
    let hiddenCount = 0;
    for (const a of preHide) {
      if (isAreaMaxed(a)) {
        hiddenCount++;
      } else {
        visible.push(a);
      }
    }
    return { filteredAreas: visible, hiddenMaxedCount: hiddenCount };
  }, [areas, statusFilter, pinnedAreaTypes, hideCompleted]);

  useEffect(() => {
    if (selectedType !== null && filteredAreas.some((a) => a.type === selectedType)) {
      return;
    }
    setSelectedType(filteredAreas[0]?.type ?? null);
  }, [filteredAreas, selectedType]);

  const activeArea = filteredAreas.find((a) => a.type === selectedType) ?? filteredAreas[0] ?? null;

  const stationCrafts = useMemo(() => {
    if (!activeArea || !hideoutProgress?.craftRecipes?.length) {
      return { allCount: 0, recipes: [] };
    }
    const forStation = hideoutProgress.craftRecipes.filter((r) => r.areaType === activeArea.type);
    const q = craftSearch.trim().toLowerCase();

    const evaluated = forStation
      .map((recipe) => {
        const stationLocked = recipe.requiredAreaLevel > activeArea.currentLevel;
        const missingQuests: Array<{ questId: string; title: string }> = [];
        const seenQids = new Set<string>();
        for (const rawQid of recipe.requiredQuestIds ?? []) {
          const qid = rawQid.trim();
          if (!qid || seenQids.has(qid)) continue;
          if (getQuestStatus(qid, effectiveStatusMaps) !== QuestStatus.Success) {
            seenQids.add(qid);
            const quest = effectiveQuestIndex?.questById.get(qid);
            missingQuests.push({
              questId: qid,
              title: quest ? getQuestDisplayTitle(quest) : qid,
            });
          }
        }
        const questUnlocked = missingQuests.length === 0;
        const ingredients = recipe.ingredients ?? [];
        const ingredientsReady = ingredients.every((ing) => ing.inStashCount >= ing.count);
        const canCraftNow = !stationLocked && questUnlocked && ingredientsReady;

        return {
          recipe,
          stationLocked,
          missingQuests,
          questUnlocked,
          canCraftNow,
        };
      })
      .filter((entry) => {
        if (unlockedLevelOnly && entry.stationLocked) return false;
        if (craftableNowOnly && !entry.canCraftNow) return false;
        if (q) {
          const matchOut = entry.recipe.endProductLabel.toLowerCase().includes(q);
          const matchIng = (entry.recipe.ingredients ?? []).some((i) =>
            i.label.toLowerCase().includes(q)
          );
          if (!matchOut && !matchIng) return false;
        }
        return true;
      })
      .sort((a, b) => {
        if (a.canCraftNow !== b.canCraftNow) return a.canCraftNow ? -1 : 1;
        if (a.recipe.requiredAreaLevel !== b.recipe.requiredAreaLevel) {
          return a.recipe.requiredAreaLevel - b.recipe.requiredAreaLevel;
        }
        return a.recipe.endProductLabel.localeCompare(b.recipe.endProductLabel);
      });

    return { allCount: forStation.length, recipes: evaluated };
  }, [
    activeArea,
    hideoutProgress?.craftRecipes,
    craftSearch,
    craftableNowOnly,
    unlockedLevelOnly,
    effectiveQuestIndex,
    effectiveStatusMaps,
  ]);

  if (areas.length === 0) {
    return (
      <div class="nqt-empty-state">
        <strong>{t("progress.noHideout")}</strong>
      </div>
    );
  }

  const firPolicyNorm = (hideoutProgress?.hideoutFirPolicy ?? "").trim().toLowerCase();
  const firPolicyBanner =
    firPolicyNorm === "non_fir"
      ? { label: t("hideout.firPolicyNonFir"), cssClass: "is-non-fir" }
      : firPolicyNorm === "mixed"
        ? { label: t("hideout.firPolicyMixed"), cssClass: "is-mixed" }
        : firPolicyNorm === "all_fir"
          ? { label: t("hideout.firPolicyAllFir"), cssClass: "is-all-fir" }
          : null;

  const filterOptions: Array<{ id: HideoutStatusFilter; label: string }> = [
    { id: "all", label: t("hideout.filterAll", { count: filterCounts.all }) },
    { id: "ready", label: t("hideout.filterReady", { count: filterCounts.ready }) },
    {
      id: "constructing",
      label: t("hideout.filterConstructing", { count: filterCounts.constructing }),
    },
    {
      id: "in_progress",
      label: t("hideout.filterInProgress", { count: filterCounts.inProgress }),
    },
    { id: "maxed", label: t("hideout.filterMaxed", { count: filterCounts.maxed }) },
    { id: "pinned", label: t("hideout.filterPinned", { count: filterCounts.pinned }) },
  ];

  const toggleChainExpanded = (pinKey: string) => {
    setExpandedChains((prev) => ({ ...prev, [pinKey]: !prev[pinKey] }));
  };

  return (
    <div class="nqt-hideout-tab">
      {(firPolicyBanner || activeCrafts.length > 0) && (
        <div class="nqt-hideout-top-bar">
          {firPolicyBanner && (
            <div class={`nqt-hideout-policy-pill ${firPolicyBanner.cssClass}`}>
              {firPolicyBanner.label}
            </div>
          )}

          {activeCrafts.length > 0 && (
            <div class="nqt-active-crafts">
              <span class="nqt-active-crafts-title">
                {t("hideout.activeCraftsTitle", { count: activeCrafts.length })}
              </span>
              <div class="nqt-active-crafts-list">
                {activeCrafts.map((craft, idx) => {
                  const countdown = formatCountdown(craft.completeTimeUnix, nowUnix);
                  const isReady =
                    craft.isReadyToCollect ||
                    (craft.completeTimeUnix != null &&
                      craft.completeTimeUnix > 0 &&
                      craft.completeTimeUnix <= nowUnix);

                  return (
                    <div
                      key={`${craft.recipeId}-${idx}`}
                      class={`nqt-active-craft-chip ${isReady ? "is-ready" : ""}`}
                    >
                      <strong class="nqt-active-craft-product">
                        {craft.productLabel}
                        {craft.count > 1 && (
                          <span class="nqt-mono"> ×{formatNumber(craft.count, locale)}</span>
                        )}
                      </strong>
                      <span class="nqt-text-secondary nqt-text-xs">{craft.areaName}</span>
                      {craft.isScavCase && (
                        <span class="nqt-tag is-compact">{t("hideout.scavCase")}</span>
                      )}
                      {craft.isCultistCircle && (
                        <span class="nqt-tag is-compact">{t("hideout.cultistCircle")}</span>
                      )}
                      {craft.isContinuous && (
                        <span class="nqt-tag is-compact">{t("hideout.continuous")}</span>
                      )}
                      {isReady ? (
                        <span class="nqt-status-badge is-complete is-compact">
                          {t("hideout.readyToCollect")}
                        </span>
                      ) : countdown ? (
                        <span class="nqt-timegate-pill">{countdown}</span>
                      ) : null}
                    </div>
                  );
                })}
              </div>
            </div>
          )}
        </div>
      )}

      <div class="nqt-split-shell nqt-hideout-split">
        <div class="nqt-list-pane">
          <div class="nqt-panel-head nqt-panel-head-row">
            <span>{t("progress.hideoutStations", { count: filteredAreas.length })}</span>
            <div class="nqt-tag-row">
              {hideCompleted && hiddenMaxedCount > 0 && (
                <span class="nqt-count-pill nqt-mono">
                  {t("hideout.maxedHiddenHint", { count: hiddenMaxedCount })}
                </span>
              )}
              <label class="nqt-toggle-chip">
                <input
                  type="checkbox"
                  checked={hideCompleted}
                  onChange={(e) => setHideCompleted(e.currentTarget.checked)}
                />
                <span>{t("hideout.hideCompleted")}</span>
              </label>
            </div>
          </div>
          <div class="nqt-hideout-filters" role="group" aria-label={t("progress.hideout")}>
            {filterOptions.map((opt) => (
              <button
                key={opt.id}
                type="button"
                aria-pressed={statusFilter === opt.id}
                class={`nqt-hideout-filter-btn ${statusFilter === opt.id ? "is-active" : ""}`}
                onClick={() => {
                  if (opt.id === "maxed") {
                    setHideCompleted(false);
                  }
                  setStatusFilter(opt.id);
                }}
              >
                {opt.label}
              </button>
            ))}
          </div>

          <div class="nqt-hideout-cards">
            {filteredAreas.length === 0 ? (
              <div class="nqt-empty-state">
                <p>
                  {hideCompleted && hiddenMaxedCount > 0
                    ? t("hideout.allMaxedEmpty")
                    : t("hideout.noMatchFilter")}
                </p>
                <div class="nqt-tag-row">
                  {hideCompleted && hiddenMaxedCount > 0 && (
                    <button
                      type="button"
                      class="nqt-btn nqt-btn-xs"
                      onClick={() => setHideCompleted(false)}
                    >
                      {t("hideout.showCompleted")}
                    </button>
                  )}
                  {statusFilter !== "all" && (
                    <button
                      type="button"
                      class="nqt-btn nqt-btn-xs"
                      onClick={() => setStatusFilter("all")}
                    >
                      {t("hideout.showAllFilters")}
                    </button>
                  )}
                </div>
              </div>
            ) : (
              filteredAreas.map((area) => {
                const pct = clampPercent(area.progress01, 1);
                const active = area.type === activeArea?.type;
                const countdown = area.isConstructing
                  ? formatCountdown(area.completeTimeUnix, nowUnix)
                  : "";
                const hasPinned = pinnedAreaTypes.has(area.type);

                return (
                  <button
                    key={area.type}
                    type="button"
                    aria-pressed={active}
                    class={`nqt-hideout-card ${active ? "is-active" : ""} ${area.isConstructing ? "is-constructing" : ""} ${area.canUpgradeNow ? "is-ready" : ""}`}
                    onClick={() => setSelectedType(area.type)}
                  >
                    <div class="nqt-quest-row-top">
                      <strong>{area.name}</strong>
                      <div class="nqt-tag-row">
                        {hasPinned && (
                          <span class="nqt-gold-text" title={t("pin.pinned")}>
                            <IconPin size={11} filled />
                          </span>
                        )}
                        {area.canUpgradeNow && (
                          <span class="nqt-status-badge is-complete is-compact">
                            {t("hideout.readyToBuild")}
                          </span>
                        )}
                        <span class="nqt-mono nqt-text-xs">
                          {t("common.levelShortRange", {
                            current: area.currentLevel,
                            max: area.maxLevel,
                          })}
                        </span>
                      </div>
                    </div>
                    <div class="nqt-progress-track is-thin">
                      <div
                        class={`nqt-progress-fill ${pct === 100 ? "is-complete" : ""}`}
                        style={{ width: `${pct}%` }}
                      />
                    </div>
                    <div class="nqt-text-xs nqt-text-muted">
                      {area.isConstructing
                        ? countdown
                          ? t("hideout.constructingTime", { duration: countdown })
                          : t("progress.constructing")
                        : t("progress.pctComplete", { pct })}
                    </div>
                  </button>
                );
              })
            )}
          </div>
        </div>

        <div class="nqt-detail-pane">
          {!activeArea ? (
            <div class="nqt-empty-state">
              <strong>
                {hideCompleted && hiddenMaxedCount > 0
                  ? t("hideout.allMaxedEmpty")
                  : t("hideout.noMatchFilter")}
              </strong>
              <div class="nqt-tag-row">
                {hideCompleted && hiddenMaxedCount > 0 && (
                  <button
                    type="button"
                    class="nqt-btn nqt-btn-xs"
                    onClick={() => setHideCompleted(false)}
                  >
                    {t("hideout.showCompleted")}
                  </button>
                )}
                {statusFilter !== "all" && (
                  <button
                    type="button"
                    class="nqt-btn nqt-btn-xs"
                    onClick={() => setStatusFilter("all")}
                  >
                    {t("hideout.showAllFilters")}
                  </button>
                )}
              </div>
            </div>
          ) : (
            <div class="nqt-detail-pane-scroll">
              <div class="nqt-detail-hero">
                <div class="nqt-quest-row-top">
                  <h3 class="nqt-detail-title">{activeArea.name}</h3>
                  <div class="nqt-tag-row">
                    {activeArea.canUpgradeNow && (
                      <span class="nqt-status-badge is-complete">{t("hideout.readyToBuild")}</span>
                    )}
                    {activeArea.isConstructing && (
                      <span class="nqt-timegate-pill">
                        {(() => {
                          const c = formatCountdown(activeArea.completeTimeUnix, nowUnix);
                          return c
                            ? t("hideout.constructingTime", { duration: c })
                            : t("progress.constructing");
                        })()}
                      </span>
                    )}
                    <span class="nqt-tag">
                      {t("common.levelRange", {
                        current: activeArea.currentLevel,
                        max: activeArea.maxLevel,
                      })}
                    </span>
                  </div>
                </div>
                {activeArea.currentStageDescription && (
                  <p class="nqt-text-secondary nqt-text-sm">{activeArea.currentStageDescription}</p>
                )}
              </div>

              {(() => {
                const stages =
                  activeArea.upcomingStages.length > 0
                    ? activeArea.upcomingStages
                    : activeArea.nextStage
                      ? [activeArea.nextStage]
                      : [];

                if (stages.length === 0) {
                  return <p class="nqt-ok-text">{t("progress.maxStationLevel")}</p>;
                }

                return stages.map((stage, stageIdx) => {
                  const pinKey = makeHideoutPinKey(activeArea.type, stage.level);
                  const isStagePinned = state.pinnedHideoutTargets.has(pinKey);
                  const isNextStage = stage.level === activeArea.currentLevel + 1;
                  const stageCountdown =
                    isNextStage && activeArea.isConstructing
                      ? formatCountdown(activeArea.completeTimeUnix, nowUnix)
                      : "";
                  const stageDuration = formatDurationSeconds(stage.constructionTimeSeconds);

                  const chain = computeHideoutUpgradeChain(
                    activeArea.type,
                    stage.level,
                    hideoutProgress,
                    state.inventoryStacks,
                    { nowUnix }
                  );
                  const showUpgradeChain =
                    chain.stagesToBuild.length > 1 ||
                    (chain.stagesToBuild.length === 1 && stageIdx > 0);
                  const chainExpanded = Boolean(expandedChains[pinKey]);
                  const allChainPinned =
                    chain.stagesToBuild.length > 0 &&
                    chain.stagesToBuild.every((s) => state.pinnedHideoutTargets.has(s.pinKey));
                  const totalChainDuration = formatDurationSeconds(
                    chain.totalConstructionTimeSeconds
                  );

                  return (
                    <section key={stage.level} class="nqt-detail-section nqt-hideout-stage-section">
                      <div class="nqt-hideout-stage-head">
                        <div class="nqt-tag-row">
                          <h4 class="nqt-section-heading nqt-hideout-stage-title">
                            {t("progress.levelUpgrade", { level: stage.level })}
                          </h4>
                          {isNextStage && activeArea.canUpgradeNow && (
                            <span class="nqt-status-badge is-complete is-compact">
                              {t("hideout.readyToBuild")}
                            </span>
                          )}
                          {isNextStage && activeArea.isConstructing && (
                            <span class="nqt-timegate-pill">
                              {stageCountdown
                                ? t("hideout.constructingTime", { duration: stageCountdown })
                                : t("progress.constructing")}
                            </span>
                          )}
                          {stageDuration && (
                            <span class="nqt-tag nqt-mono">
                              {t("hideout.buildTime", { duration: stageDuration })}
                            </span>
                          )}
                        </div>

                        <button
                          type="button"
                          class={`nqt-pin-btn is-compact ${isStagePinned ? "is-pinned" : ""}`}
                          aria-pressed={isStagePinned}
                          onClick={() => appStore.togglePinHideout(activeArea.type, stage.level)}
                        >
                          <IconPin size={11} filled={isStagePinned} />
                          <span>
                            {isStagePinned ? t("hideout.stagePinned") : t("hideout.pinStage")}
                          </span>
                        </button>
                      </div>

                      {stage.description && (
                        <p class="nqt-text-muted nqt-text-sm">{stage.description}</p>
                      )}

                      <div class="nqt-table-wrap">
                        <table class="nqt-table">
                          <thead>
                            <tr>
                              <th>{t("progress.colType")}</th>
                              <th>{t("progress.colRequirement")}</th>
                              <th>{t("progress.colProgress")}</th>
                              <th>{t("catalog.colStatus")}</th>
                            </tr>
                          </thead>
                          <tbody>
                            {stage.requirements.map((req, idx) => {
                              const itemOffers =
                                req.kind.trim().toLowerCase() === "item" &&
                                !req.isMet &&
                                req.templateId &&
                                effectiveQuestIndex
                                  ? evaluateTraderOffersForTpls([req.templateId], {
                                      traderOffers: state.meta?.traderOffers,
                                      questIndex: effectiveQuestIndex,
                                      statusMaps: effectiveStatusMaps,
                                      traderStatusById: state.traderStatusById,
                                      inventoryStacks: state.inventoryStacks,
                                      localeCode: locale,
                                    })
                                  : [];
                              return (
                                <tr key={`${stage.level}-${req.kind}-${idx}`}>
                                  <td>{req.kind}</td>
                                  <td>
                                    <div>
                                      {req.display}
                                      {req.requiresFoundInRaid && (
                                        <span class="nqt-fir-badge" title={t("tooltip.fir")}>
                                          {" "}
                                          {t("common.fir")}
                                        </span>
                                      )}
                                    </div>
                                    {itemOffers.length > 0 && (
                                      <div class="nqt-hideout-req-offers">
                                        <TraderOffersBadge
                                          offers={itemOffers}
                                          requiresFir={req.requiresFoundInRaid}
                                          compact
                                        />
                                      </div>
                                    )}
                                  </td>
                                  <td class="nqt-mono">
                                    {req.current !== null && req.required !== null
                                      ? `${formatNumber(req.current, locale)} / ${formatNumber(req.required, locale)}`
                                      : "—"}
                                  </td>
                                  <td>
                                    <span
                                      class={`nqt-status-badge is-compact ${req.isMet ? "is-complete" : "is-locked"}`}
                                    >
                                      {req.isMet ? t("progress.met") : t("progress.unmet")}
                                    </span>
                                  </td>
                                </tr>
                              );
                            })}
                          </tbody>
                        </table>
                      </div>

                      {showUpgradeChain && (
                        <div class="nqt-hideout-chain">
                          <div class="nqt-hideout-chain-head">
                            <button
                              type="button"
                              class="nqt-raidprep-toggle nqt-hideout-chain-toggle"
                              aria-expanded={chainExpanded}
                              onClick={() => toggleChainExpanded(pinKey)}
                            >
                              <span>{chainExpanded ? "▾" : "▸"}</span>
                              <strong>
                                {t("hideout.fullChainTitle", {
                                  count: chain.stagesToBuild.length,
                                })}
                              </strong>
                              {totalChainDuration && (
                                <span class="nqt-tag nqt-mono">
                                  {t("hideout.totalBuildTime", { duration: totalChainDuration })}
                                </span>
                              )}
                            </button>

                            <button
                              type="button"
                              class={`nqt-btn nqt-btn-xs ${allChainPinned ? "is-highlight" : ""}`}
                              onClick={() =>
                                appStore.pinHideoutTargets(chain.stagesToBuild.map((s) => s.pinKey))
                              }
                            >
                              {allChainPinned
                                ? t("hideout.chainPinned")
                                : t("hideout.pinFullChain")}
                            </button>
                          </div>

                          {chainExpanded && (
                            <div class="nqt-hideout-chain-body">
                              <div>
                                <div class="nqt-hideout-chain-subhead">
                                  {t("hideout.chainStagesHeading")}
                                </div>
                                <div class="nqt-tag-row">
                                  {chain.stagesToBuild.map((s, idx) => {
                                    const sDur = formatDurationSeconds(s.constructionTimeSeconds);
                                    return (
                                      <span
                                        key={s.pinKey}
                                        class={`nqt-tag ${s.canUpgradeNow ? "nqt-tag-handin" : s.isConstructing ? "nqt-tag-timegate" : ""}`}
                                      >
                                        <span class="nqt-mono">{idx + 1}.</span>
                                        <span>
                                          {s.areaName} Lv.{s.level}
                                        </span>
                                        {s.canUpgradeNow && <span>✓</span>}
                                        {s.isConstructing && (
                                          <span class="nqt-mono">{t("progress.constructing")}</span>
                                        )}
                                        {sDur && !s.isConstructing && (
                                          <span class="nqt-mono nqt-text-muted">({sDur})</span>
                                        )}
                                      </span>
                                    );
                                  })}
                                </div>
                              </div>

                              {(chain.unmetTraderRequirements.length > 0 ||
                                chain.unmetSkillRequirements.length > 0) && (
                                <div>
                                  <div class="nqt-hideout-chain-subhead">
                                    {t("hideout.chainGateRequirements")}
                                  </div>
                                  <div class="nqt-tag-row">
                                    {chain.unmetTraderRequirements.map((gap) => (
                                      <span
                                        key={`trader-${gap.areaType}-${gap.level}-${gap.display}`}
                                        class="nqt-tag nqt-tag-derank"
                                      >
                                        {gap.current !== null && gap.required !== null
                                          ? t("hideout.chainGateProgress", {
                                              display: gap.display,
                                              current: gap.current,
                                              required: gap.required,
                                            })
                                          : gap.display}{" "}
                                        · {gap.areaName} Lv.{gap.level}
                                      </span>
                                    ))}
                                    {chain.unmetSkillRequirements.map((gap) => (
                                      <span
                                        key={`skill-${gap.areaType}-${gap.level}-${gap.display}`}
                                        class="nqt-tag nqt-tag-timegate"
                                      >
                                        {gap.current !== null && gap.required !== null
                                          ? t("hideout.chainGateProgress", {
                                              display: gap.display,
                                              current: gap.current,
                                              required: gap.required,
                                            })
                                          : gap.display}{" "}
                                        · {gap.areaName} Lv.{gap.level}
                                      </span>
                                    ))}
                                  </div>
                                </div>
                              )}

                              {chain.items.length > 0 && (
                                <div>
                                  <div class="nqt-hideout-chain-subhead">
                                    {t("hideout.chainItemsHeading")}
                                  </div>
                                  <div class="nqt-table-wrap">
                                    <table class="nqt-table">
                                      <thead>
                                        <tr>
                                          <th>{t("globalLoot.colItem")}</th>
                                          <th class="nqt-text-right">
                                            {t("globalLoot.colNeeded")}
                                          </th>
                                          <th class="nqt-text-right">
                                            {t("globalLoot.colInStash")}
                                          </th>
                                          <th class="nqt-text-right">
                                            {t("globalLoot.colShortage")}
                                          </th>
                                        </tr>
                                      </thead>
                                      <tbody>
                                        {chain.items.map((item) => (
                                          <tr
                                            key={`${item.templateId}-${item.requiresFoundInRaid ? 1 : 0}`}
                                          >
                                            <td>
                                              {item.label}
                                              {item.requiresFoundInRaid && (
                                                <span
                                                  class="nqt-fir-badge"
                                                  title={t("tooltip.fir")}
                                                >
                                                  {" "}
                                                  {t("common.fir")}
                                                </span>
                                              )}
                                            </td>
                                            <td class="nqt-mono nqt-text-right">
                                              {formatNumber(item.needed, locale)}
                                            </td>
                                            <td class="nqt-mono nqt-text-right">
                                              {formatNumber(item.owned, locale)}
                                            </td>
                                            <td class="nqt-mono nqt-text-right">
                                              {item.shortage === 0 ? (
                                                <span class="nqt-covered-badge">
                                                  {t("globalLoot.shortageDone")}
                                                </span>
                                              ) : (
                                                <span class="nqt-shortage-badge">
                                                  -{formatNumber(item.shortage, locale)}
                                                </span>
                                              )}
                                            </td>
                                          </tr>
                                        ))}
                                      </tbody>
                                    </table>
                                  </div>
                                </div>
                              )}
                            </div>
                          )}
                        </div>
                      )}
                    </section>
                  );
                });
              })()}

              {stationCrafts.allCount > 0 && (
                <section class="nqt-detail-section nqt-station-crafts-section">
                  <div class="nqt-hideout-stage-head">
                    <h4 class="nqt-section-heading nqt-hideout-stage-title">
                      {t("hideout.stationCraftsTitle", { count: stationCrafts.allCount })}
                    </h4>
                  </div>

                  <div class="nqt-station-crafts-toolbar">
                    <input
                      type="search"
                      class="nqt-input"
                      placeholder={t("hideout.craftSearchPlaceholder")}
                      value={craftSearch}
                      onInput={(e) => setCraftSearch(e.currentTarget.value)}
                    />
                    <label class="nqt-toggle-chip">
                      <input
                        type="checkbox"
                        checked={craftableNowOnly}
                        onChange={(e) => setCraftableNowOnly(e.currentTarget.checked)}
                      />
                      <span>{t("hideout.craftableNowOnly")}</span>
                    </label>
                    <label class="nqt-toggle-chip">
                      <input
                        type="checkbox"
                        checked={unlockedLevelOnly}
                        onChange={(e) => setUnlockedLevelOnly(e.currentTarget.checked)}
                      />
                      <span>{t("hideout.unlockedLevelOnly")}</span>
                    </label>
                  </div>

                  {stationCrafts.recipes.length === 0 ? (
                    <div class="nqt-empty-inline">
                      <p class="nqt-text-muted nqt-text-sm">{t("hideout.noMatchingCrafts")}</p>
                      {(craftSearch || craftableNowOnly || unlockedLevelOnly) && (
                        <button
                          type="button"
                          class="nqt-btn nqt-btn-xs"
                          onClick={() => {
                            setCraftSearch("");
                            setCraftableNowOnly(false);
                            setUnlockedLevelOnly(false);
                          }}
                        >
                          {t("hideout.resetCraftFilters")}
                        </button>
                      )}
                    </div>
                  ) : (
                    <div class="nqt-station-crafts-list">
                      {stationCrafts.recipes.map(
                        ({ recipe, stationLocked, missingQuests, canCraftNow }) => {
                          const duration = formatDurationSeconds(recipe.productionTimeSeconds);
                          const isPinned = isCraftRecipePinned(
                            state.pinnedCraftIds,
                            recipe.recipeId
                          );
                          return (
                            <div
                              key={recipe.recipeId}
                              class={`nqt-station-craft-card ${canCraftNow ? "is-ready" : ""}`}
                            >
                              <div class="nqt-station-craft-head">
                                <div class="nqt-station-craft-title">
                                  <strong>{recipe.endProductLabel}</strong>
                                  {recipe.count > 1 && (
                                    <span class="nqt-mono nqt-text-secondary">
                                      ×{formatNumber(recipe.count, locale)}
                                    </span>
                                  )}
                                </div>
                                <div class="nqt-tag-row">
                                  {canCraftNow && (
                                    <span class="nqt-status-badge is-complete is-compact">
                                      {t("overview.craftableNow")}
                                    </span>
                                  )}
                                  <span
                                    class={`nqt-craft-status ${stationLocked ? "is-blocked" : "is-ready"}`}
                                  >
                                    {stationLocked
                                      ? t("hideout.craftRequiresLevel", {
                                          level: recipe.requiredAreaLevel,
                                        })
                                      : t("hideout.craftLevelTag", {
                                          level: recipe.requiredAreaLevel,
                                        })}
                                  </span>
                                  {duration && <span class="nqt-tag nqt-mono">{duration}</span>}
                                  <button
                                    type="button"
                                    class={`nqt-pin-btn is-compact ${isPinned ? "is-pinned" : ""}`}
                                    aria-pressed={isPinned}
                                    onClick={() => appStore.togglePinCraft(recipe.recipeId)}
                                  >
                                    <IconPin size={10} filled={isPinned} />
                                    <span>
                                      {isPinned ? t("craft.pinned") : t("craft.pinCraft")}
                                    </span>
                                  </button>
                                </div>
                              </div>

                              {missingQuests.length > 0 && (
                                <div class="nqt-craft-status-row">
                                  <span class="nqt-craft-status is-quest-locked">
                                    <span>{t("craft.unlockedBy")}:</span>
                                    {missingQuests.map((mq) =>
                                      effectiveQuestIndex?.questById.has(mq.questId) ? (
                                        <button
                                          key={mq.questId}
                                          type="button"
                                          class="nqt-link-btn nqt-craft-quest-link"
                                          onClick={() => appStore.openQuestDrawer(mq.questId)}
                                        >
                                          {mq.title}
                                        </button>
                                      ) : (
                                        <span key={mq.questId}>{mq.title}</span>
                                      )
                                    )}
                                  </span>
                                </div>
                              )}

                              {(recipe.ingredients ?? []).length > 0 && (
                                <div class="nqt-station-craft-ings">
                                  {(recipe.ingredients ?? []).map((ing, idx) => {
                                    const met = ing.inStashCount >= ing.count;
                                    return (
                                      <span
                                        key={`${recipe.recipeId}-${ing.templateId}-${idx}`}
                                        class={`nqt-station-ing-pill ${met ? "is-met" : "is-missing"}`}
                                      >
                                        <span>{ing.label}</span>
                                        <span
                                          class={`nqt-mono ${met ? "nqt-ok-text" : "nqt-warn-text"}`}
                                        >
                                          {formatNumber(ing.inStashCount, locale)}/
                                          {formatNumber(ing.count, locale)}
                                        </span>
                                        {ing.requiresFoundInRaid && (
                                          <span class="nqt-fir-badge" title={t("tooltip.fir")}>
                                            {t("common.fir")}
                                          </span>
                                        )}
                                        {ing.isTool && (
                                          <span class="nqt-craft-tool-tag">
                                            {t("craft.toolTag")}
                                          </span>
                                        )}
                                      </span>
                                    );
                                  })}
                                </div>
                              )}
                            </div>
                          );
                        }
                      )}
                    </div>
                  )}
                </section>
              )}
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
