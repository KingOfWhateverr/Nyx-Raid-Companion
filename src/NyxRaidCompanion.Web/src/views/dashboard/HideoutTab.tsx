import type { JSX } from "preact";
import { useEffect, useMemo, useRef, useState } from "preact/hooks";
import { isCraftRecipePinned } from "../../components/CraftSuggestionsBadge";
import { IconPin } from "../../components/Icons";
import { TraderOffersBadge } from "../../components/TraderOffersBadge";
import { isStackedSplitViewport } from "../../domain/breakpoints";
import {
  computeHideoutUpgradeChain,
  evaluateCraftReadiness,
  getAvailableCraftIngredientCount,
  makeHideoutPinKey,
  parseHideoutPinKey,
} from "../../domain/hideoutIntel";
import {
  type BuiltTaskIndex,
  formatDurationSeconds,
  type LiveStatusMaps,
} from "../../domain/taskIndex";
import { evaluateTraderOffersForTpls } from "../../domain/traderOffers";
import { formatNumber, type Translator, translateWithFallback } from "../../i18n";
import { appStore, useAppStore } from "../../state/store";
import type { HideoutAreaProgressDto, HideoutProgressResponseDto } from "../../types/api";
import { clampPercent, formatCountdown } from "./dashboardUtils";

function remainingStages(area: HideoutAreaProgressDto) {
  if (area.upcomingStages?.length) return area.upcomingStages;
  if (area.nextStage) return [area.nextStage];
  return [];
}

function resolveFirPolicyBanner(
  policy: string,
  t: Translator
): { label: string; cssClass: string } | null {
  switch (policy) {
    case "non_fir":
      return { label: t("hideout.firPolicyNonFir"), cssClass: "is-non-fir" };
    case "mixed":
      return { label: t("hideout.firPolicyMixed"), cssClass: "is-mixed" };
    case "all_fir":
      return { label: t("hideout.firPolicyAllFir"), cssClass: "is-all-fir" };
    default:
      return null;
  }
}

function formatStationProgressLabel(
  area: HideoutAreaProgressDto,
  countdown: string,
  t: Translator
): string {
  if (area.isConstructing) {
    return countdown
      ? t("hideout.constructingTime", { duration: countdown })
      : t("dashboard.constructing");
  }
  return t("hideout.stageProgress", {
    current: area.currentLevel,
    max: area.maxLevel,
  });
}

function getChainStageTagClass(canUpgradeNow: boolean, isConstructing: boolean): string {
  if (canUpgradeNow) return "nrc-tag-handin";
  if (isConstructing) return "nrc-tag-timegate";
  return "";
}

function renderActiveCraftStatusBadge(
  isPaused: boolean,
  pausedRemaining: string,
  isReady: boolean,
  countdown: string,
  t: Translator
): JSX.Element | null {
  if (isPaused) {
    return (
      <span class="nrc-tag nrc-tag-timegate">
        {t("hideout.craftPaused")}
        {pausedRemaining ? ` · ${pausedRemaining}` : ""}
      </span>
    );
  }
  if (isReady) {
    return (
      <span class="nrc-status-badge is-complete is-compact">{t("hideout.readyToCollect")}</span>
    );
  }
  if (countdown) {
    return <span class="nrc-timegate-pill">{countdown}</span>;
  }
  return null;
}

export interface HideoutTabProps {
  hideoutProgress: HideoutProgressResponseDto | null;
  taskIndex?: BuiltTaskIndex | null;
  statusMaps?: LiveStatusMaps | null;
  locale: string;
  t: Translator;
}

type HideoutStatusFilter = "all" | "ready" | "constructing" | "in_progress" | "maxed" | "pinned";

function formatHideoutReqKind(kind: string, t: Translator): string {
  switch (kind.trim().toLowerCase()) {
    case "traderloyalty":
      return t("hideout.reqKindTraderLoyalty");
    case "traderunlock":
      return t("hideout.reqKindTraderUnlock");
    case "questcomplete":
    case "taskcomplete":
      return t("hideout.reqKindTaskComplete");
    case "item":
      return t("reward.item");
    case "skill":
      return t("reward.skill");
    case "area":
      return t("objectiveType.hideout");
    case "prestigelevel":
    case "prestige":
      return t("hideout.reqKindPrestigeLevel");
    case "hasitem":
      return t("hideout.reqKindHasItem");
    case "globalvariable":
    case "globalvariablevalue":
      return t("hideout.reqKindGlobalVariable");
    case "gameversion":
      return t("hideout.reqKindGameVersion");
    default:
      return kind;
  }
}

export function HideoutTab({
  hideoutProgress,
  taskIndex,
  statusMaps,
  locale,
  t,
}: HideoutTabProps): JSX.Element {
  const state = useAppStore();
  const effectiveTaskIndex = taskIndex ?? state.taskIndex;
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
  const detailPaneRef = useRef<HTMLDivElement>(null);
  const detailScrollRef = useRef<HTMLDivElement>(null);

  const hasActiveTimer = useMemo(
    () =>
      areas.some(
        (a) => a.isConstructing && Boolean(a.completeTimeUnix && a.completeTimeUnix > 0)
      ) ||
      activeCrafts.some(
        (c) =>
          !c.isReadyToCollect &&
          !c.isPaused &&
          Boolean(c.completeTimeUnix && c.completeTimeUnix > 0)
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

  const activeCraftAreaTypes = useMemo(() => {
    const set = new Set<number>();
    for (const craft of activeCrafts) {
      if (typeof craft.areaType === "number") {
        set.add(craft.areaType);
      }
    }
    return set;
  }, [activeCrafts]);

  const areaLevelByType = useMemo(() => {
    const map = new Map<number, number>();
    for (const area of areas) {
      map.set(area.type, area.currentLevel);
    }
    return map;
  }, [areas]);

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
      const keepVisible =
        a.type === selectedType ||
        a.type === state.selectedHideoutAreaType ||
        activeCraftAreaTypes.has(a.type);
      if (isAreaMaxed(a) && !keepVisible) {
        hiddenCount++;
      } else {
        visible.push(a);
      }
    }
    return { filteredAreas: visible, hiddenMaxedCount: hiddenCount };
  }, [
    areas,
    statusFilter,
    pinnedAreaTypes,
    hideCompleted,
    selectedType,
    state.selectedHideoutAreaType,
    activeCraftAreaTypes,
  ]);

  useEffect(() => {
    const targetAreaType = state.selectedHideoutAreaType;
    if (targetAreaType === null || areas.length === 0) return;

    const matchFiltered = filteredAreas.find((a) => a.type === targetAreaType);
    if (matchFiltered) {
      setSelectedType(matchFiltered.type);
      appStore.clearSelectedHideoutStation();
      return;
    }

    const matchAll = areas.find((a) => a.type === targetAreaType);
    if (matchAll) {
      setStatusFilter("all");
      if (isAreaMaxed(matchAll)) {
        setHideCompleted(false);
      }
      return;
    }

    appStore.clearSelectedHideoutStation();
  }, [state.selectedHideoutAreaType, areas, filteredAreas]);

  useEffect(() => {
    if (state.selectedHideoutAreaType !== null) {
      return;
    }
    if (selectedType !== null && filteredAreas.some((a) => a.type === selectedType)) {
      return;
    }
    setSelectedType(filteredAreas[0]?.type ?? null);
  }, [filteredAreas, selectedType, state.selectedHideoutAreaType]);

  const activeArea = filteredAreas.find((a) => a.type === selectedType) ?? filteredAreas[0] ?? null;

  useEffect(() => {
    if (detailScrollRef.current) {
      detailScrollRef.current.scrollTop = 0;
    }
  }, [activeArea?.type]);

  const handleSelectStation = (areaType: number) => {
    setSelectedType(areaType);
    if (isStackedSplitViewport()) {
      detailPaneRef.current?.scrollIntoView?.({ behavior: "smooth", block: "nearest" });
    }
  };

  const stationCrafts = useMemo(() => {
    if (!activeArea || !hideoutProgress?.craftRecipes?.length) {
      return { allCount: 0, recipes: [] };
    }
    const forStation = hideoutProgress.craftRecipes.filter((r) => r.areaType === activeArea.type);
    const q = craftSearch.trim().toLowerCase();

    const evaluated = forStation
      .map((recipe) => {
        const readiness = evaluateCraftReadiness(
          recipe,
          areaLevelByType,
          effectiveTaskIndex,
          effectiveStatusMaps
        );
        const missingTasks = readiness.missingTaskIds.map((taskId, idx) => ({
          taskId,
          title: readiness.missingTaskTitles[idx] ?? taskId,
        }));

        return {
          recipe,
          stationLocked: !readiness.stationReady,
          missingTasks,
          hasBusyToolBlock: readiness.hasBusyToolBlock,
          canCraftNow: readiness.canCraftNow,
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
    areaLevelByType,
    hideoutProgress?.craftRecipes,
    craftSearch,
    craftableNowOnly,
    unlockedLevelOnly,
    effectiveTaskIndex,
    effectiveStatusMaps,
  ]);

  if (areas.length === 0) {
    return (
      <div class="nrc-empty-state">
        <strong>{t("dashboard.noHideout")}</strong>
      </div>
    );
  }

  const firPolicyNorm = (hideoutProgress?.hideoutFirPolicy ?? "").trim().toLowerCase();
  const firPolicyBanner = resolveFirPolicyBanner(firPolicyNorm, t);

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

  const stages = activeArea ? remainingStages(activeArea) : [];
  const stageKeys = activeArea
    ? stages.map((stage) => makeHideoutPinKey(activeArea.type, stage.level))
    : [];
  const allPinned = stageKeys.every((key) => state.pinnedHideoutTargets.has(key));
  const pinNextButton = (area: HideoutAreaProgressDto, compact: boolean) => {
    const next = remainingStages(area)[0];
    if (!next) return null;
    const pinned = state.pinnedHideoutTargets.has(makeHideoutPinKey(area.type, next.level));
    const label = pinned
      ? translateWithFallback(t, "hideout.unpinNext", "Unpin Next (Lv {level})", {
          level: next.level,
        })
      : translateWithFallback(t, "hideout.pinNext", "Pin Next (Lv {level})", { level: next.level });
    return (
      <button
        type="button"
        class={pinned ? "nrc-pin-btn is-compact is-pinned" : "nrc-pin-btn is-compact"}
        title={`${area.name} · ${label}`}
        aria-label={`${area.name} · ${label}`}
        aria-pressed={pinned}
        style={
          pinned
            ? {
                color: "var(--nrc-gold-bright)",
                borderColor: "var(--nrc-gold)",
                background: "var(--nrc-gold-dim)",
              }
            : undefined
        }
        onClick={(e) => {
          e.stopPropagation();
          appStore.togglePinHideout(area.type, next.level);
        }}
      >
        <IconPin size={13} filled={pinned} />
        {!compact && label}
      </button>
    );
  };
  const [activeCraftsExpanded, setActiveCraftsExpanded] = useState(false);
  const [stationTab, setStationTab] = useState<"upgrades" | "crafts">("upgrades");

  const activeCraftSummary = useMemo(() => {
    let ready = 0;
    let running = 0;
    let nextCompleteUnix: number | null = null;
    for (const craft of activeCrafts) {
      const isReady =
        craft.isReadyToCollect ||
        (!craft.isPaused &&
          craft.completeTimeUnix != null &&
          craft.completeTimeUnix > 0 &&
          craft.completeTimeUnix <= nowUnix);
      if (isReady) {
        ready++;
      } else {
        running++;
        if (
          !craft.isPaused &&
          craft.completeTimeUnix != null &&
          craft.completeTimeUnix > nowUnix &&
          (nextCompleteUnix === null || craft.completeTimeUnix < nextCompleteUnix)
        ) {
          nextCompleteUnix = craft.completeTimeUnix;
        }
      }
    }
    return {
      ready,
      running,
      nextCountdown: nextCompleteUnix ? formatCountdown(nextCompleteUnix, nowUnix) : "",
    };
  }, [activeCrafts, nowUnix]);

  // Auto-default station detail tab to Crafts when maxed and has recipes
  useEffect(() => {
    if (!activeArea) return;
    const rem = remainingStages(activeArea);
    if (rem.length === 0 && stationCrafts.allCount > 0) {
      setStationTab("crafts");
    } else {
      setStationTab("upgrades");
    }
  }, [activeArea?.type, activeArea?.currentLevel, activeArea?.maxLevel, stationCrafts.allCount]);

  const toggleChainExpanded = (pinKey: string) => {
    setExpandedChains((prev) => ({ ...prev, [pinKey]: !prev[pinKey] }));
  };

  return (
    <div class="nrc-hideout-tab">
      {(firPolicyBanner || activeCrafts.length > 0) && (
        <div class="nrc-hideout-top-bar">
          <div class="nrc-hideout-top-strip">
            {firPolicyBanner && (
              <div class={`nrc-hideout-policy-pill ${firPolicyBanner.cssClass}`}>
                {firPolicyBanner.label}
              </div>
            )}

            {activeCrafts.length > 0 && (
              <div class="nrc-active-crafts-summary-bar">
                <span class="nrc-active-crafts-title">
                  {translateWithFallback(
                    t,
                    "hideout.activeCraftsSummary",
                    "Crafts: {ready} ready · {running} running",
                    {
                      ready: activeCraftSummary.ready,
                      running: activeCraftSummary.running,
                    }
                  )}
                </span>
                {activeCraftSummary.nextCountdown && (
                  <span class="nrc-tag nrc-mono">Next {activeCraftSummary.nextCountdown}</span>
                )}
                <button
                  type="button"
                  class="nrc-btn nrc-btn-xs"
                  aria-expanded={activeCraftsExpanded}
                  onClick={() => setActiveCraftsExpanded((v) => !v)}
                >
                  {activeCraftsExpanded
                    ? `${translateWithFallback(t, "story.collapseStep", "Hide")} ▾`
                    : `${translateWithFallback(t, "story.expandStep", "Show")} (${activeCrafts.length}) ▸`}
                </button>
              </div>
            )}
          </div>

          {activeCrafts.length > 0 && activeCraftsExpanded && (
            <div class="nrc-active-crafts">
              <div class="nrc-active-crafts-list">
                {activeCrafts.map((craft, idx) => {
                  const countdown = formatCountdown(craft.completeTimeUnix, nowUnix);
                  const pausedRemaining = formatDurationSeconds(craft.remainingSeconds);
                  const isReady =
                    craft.isReadyToCollect ||
                    (!craft.isPaused &&
                      craft.completeTimeUnix != null &&
                      craft.completeTimeUnix > 0 &&
                      craft.completeTimeUnix <= nowUnix);

                  return (
                    <div
                      key={`${craft.recipeId}-${idx}`}
                      class={`nrc-active-craft-chip ${isReady ? "is-ready" : ""}`}
                    >
                      <strong class="nrc-active-craft-product">
                        {craft.productLabel}
                        {craft.count > 1 && (
                          <span class="nrc-mono"> ×{formatNumber(craft.count, locale)}</span>
                        )}
                      </strong>
                      <span class="nrc-text-secondary nrc-text-xs">{craft.areaName}</span>
                      {craft.isScavCase && (
                        <span class="nrc-tag is-compact">{t("hideout.scavCase")}</span>
                      )}
                      {craft.isCultistCircle && (
                        <span class="nrc-tag is-compact">{t("hideout.cultistCircle")}</span>
                      )}
                      {craft.isContinuous && (
                        <span class="nrc-tag is-compact">{t("hideout.continuous")}</span>
                      )}
                      {renderActiveCraftStatusBadge(
                        Boolean(craft.isPaused),
                        pausedRemaining,
                        isReady,
                        countdown,
                        t
                      )}
                    </div>
                  );
                })}
              </div>
            </div>
          )}
        </div>
      )}

      <div class="nrc-split-shell nrc-hideout-split">
        <div class="nrc-list-pane">
          <div class="nrc-panel-head nrc-panel-head-row">
            <span>{t("dashboard.hideoutStations", { count: filteredAreas.length })}</span>
            <div class="nrc-tag-row">
              {hideCompleted && hiddenMaxedCount > 0 && (
                <span class="nrc-count-pill nrc-mono">
                  {t("hideout.maxedHiddenHint", { count: hiddenMaxedCount })}
                </span>
              )}
              <label class="nrc-toggle-chip">
                <input
                  type="checkbox"
                  checked={hideCompleted}
                  onChange={(e) => setHideCompleted(e.currentTarget.checked)}
                />
                <span>{t("hideout.hideCompleted")}</span>
              </label>
            </div>
          </div>
          <div class="nrc-hideout-filters" role="group" aria-label={t("dashboard.hideout")}>
            {filterOptions.map((opt) => (
              <button
                key={opt.id}
                type="button"
                aria-pressed={statusFilter === opt.id}
                class={`nrc-hideout-filter-btn ${statusFilter === opt.id ? "is-active" : ""}`}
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

          <div class="nrc-hideout-cards">
            {filteredAreas.length === 0 ? (
              <div class="nrc-empty-state">
                <p>
                  {hideCompleted && hiddenMaxedCount > 0
                    ? t("hideout.allMaxedEmpty")
                    : t("hideout.noMatchFilter")}
                </p>
                <div class="nrc-tag-row">
                  {hideCompleted && hiddenMaxedCount > 0 && (
                    <button
                      type="button"
                      class="nrc-btn nrc-btn-xs"
                      onClick={() => setHideCompleted(false)}
                    >
                      {t("hideout.showCompleted")}
                    </button>
                  )}
                  {statusFilter !== "all" && (
                    <button
                      type="button"
                      class="nrc-btn nrc-btn-xs"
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
                const next = remainingStages(area)[0];
                const hasPinned =
                  pinnedAreaTypes.has(area.type) &&
                  (!next ||
                    !state.pinnedHideoutTargets.has(makeHideoutPinKey(area.type, next.level)));
                return (
                  <div
                    key={area.type}
                    role="button"
                    tabIndex={0}
                    aria-pressed={active}
                    class={`nrc-hideout-card ${active ? "is-active" : ""} ${area.isConstructing ? "is-constructing" : ""} ${area.canUpgradeNow ? "is-ready" : ""}`}
                    onClick={() => handleSelectStation(area.type)}
                    onKeyDown={(e) => {
                      if (e.target !== e.currentTarget) return;
                      if (e.key === "Enter" || e.key === " ") {
                        e.preventDefault();
                        handleSelectStation(area.type);
                      }
                    }}
                  >
                    <div class="nrc-task-row-top">
                      <strong>{area.name}</strong>
                      <div class="nrc-tag-row">
                        {hasPinned && (
                          <span class="nrc-gold-text" title={t("pin.pinned")}>
                            <IconPin size={11} filled />
                          </span>
                        )}
                        {area.canUpgradeNow && (
                          <span class="nrc-status-badge is-complete is-compact">
                            {t("hideout.readyToBuild")}
                          </span>
                        )}
                        <span class="nrc-mono nrc-text-xs">
                          {t("common.levelShortRange", {
                            current: area.currentLevel,
                            max: area.maxLevel,
                          })}
                        </span>
                        {pinNextButton(area, true)}
                      </div>
                    </div>
                    <div class="nrc-progress-track is-thin">
                      <div
                        class={`nrc-progress-fill ${pct === 100 ? "is-complete" : ""}`}
                        style={{ width: `${pct}%` }}
                      />
                    </div>
                    <div class="nrc-text-xs nrc-text-muted">
                      {formatStationProgressLabel(area, countdown, t)}
                    </div>
                  </div>
                );
              })
            )}
          </div>
        </div>

        <div class="nrc-detail-pane" ref={detailPaneRef}>
          {!activeArea ? (
            <div class="nrc-empty-state">
              <strong>
                {hideCompleted && hiddenMaxedCount > 0
                  ? t("hideout.allMaxedEmpty")
                  : t("hideout.noMatchFilter")}
              </strong>
              <div class="nrc-tag-row">
                {hideCompleted && hiddenMaxedCount > 0 && (
                  <button
                    type="button"
                    class="nrc-btn nrc-btn-xs"
                    onClick={() => setHideCompleted(false)}
                  >
                    {t("hideout.showCompleted")}
                  </button>
                )}
                {statusFilter !== "all" && (
                  <button
                    type="button"
                    class="nrc-btn nrc-btn-xs"
                    onClick={() => setStatusFilter("all")}
                  >
                    {t("hideout.showAllFilters")}
                  </button>
                )}
              </div>
            </div>
          ) : (
            <div class="nrc-detail-pane-scroll" ref={detailScrollRef}>
              <div class="nrc-detail-hero">
                <div class="nrc-task-row-top">
                  <h3 class="nrc-detail-title">{activeArea.name}</h3>
                  <div class="nrc-tag-row">
                    {activeArea.canUpgradeNow && (
                      <span class="nrc-status-badge is-complete">{t("hideout.readyToBuild")}</span>
                    )}
                    {activeArea.isConstructing && (
                      <span class="nrc-timegate-pill">
                        {(() => {
                          const c = formatCountdown(activeArea.completeTimeUnix, nowUnix);
                          return c
                            ? t("hideout.constructingTime", { duration: c })
                            : t("dashboard.constructing");
                        })()}
                      </span>
                    )}
                    <span class="nrc-tag">
                      {t("common.levelRange", {
                        current: activeArea.currentLevel,
                        max: activeArea.maxLevel,
                      })}
                    </span>
                    {stages.length > 0 && (
                      <>
                        {pinNextButton(activeArea, false)}
                        <button
                          type="button"
                          class={
                            allPinned
                              ? "nrc-pin-btn is-compact is-pinned"
                              : "nrc-pin-btn is-compact"
                          }
                          aria-pressed={allPinned}
                          onClick={() =>
                            allPinned
                              ? appStore.unpinHideoutTargets(stageKeys)
                              : appStore.pinHideoutTargets(stageKeys)
                          }
                        >
                          {allPinned
                            ? translateWithFallback(t, "hideout.unpinAll", "Unpin All")
                            : translateWithFallback(
                                t,
                                "hideout.pinAllStages",
                                "Pin All Stages ({count})",
                                { count: stages.length }
                              )}
                        </button>
                      </>
                    )}
                  </div>
                </div>
                {activeArea.currentStageDescription && (
                  <p class="nrc-text-secondary nrc-text-sm">{activeArea.currentStageDescription}</p>
                )}
                {stationCrafts.allCount > 0 && (
                  <div class="nrc-segmented nrc-hideout-station-tabs" role="tablist">
                    <button
                      type="button"
                      role="tab"
                      aria-selected={stationTab === "upgrades"}
                      class={`nrc-seg-btn ${stationTab === "upgrades" ? "is-active" : ""}`}
                      onClick={() => setStationTab("upgrades")}
                    >
                      {translateWithFallback(t, "hideout.tabUpgrades", "Upgrades ({count})", {
                        count: stages.length,
                      })}
                    </button>
                    <button
                      type="button"
                      role="tab"
                      aria-selected={stationTab === "crafts"}
                      class={`nrc-seg-btn ${stationTab === "crafts" ? "is-active" : ""}`}
                      onClick={() => setStationTab("crafts")}
                    >
                      {translateWithFallback(t, "hideout.tabCrafts", "Crafts ({count})", {
                        count: stationCrafts.allCount,
                      })}
                    </button>
                  </div>
                )}
              </div>

              {(stationTab === "upgrades" || stationCrafts.allCount === 0) &&
                (() => {
                  if (stages.length === 0) {
                    return <p class="nrc-ok-text">{t("dashboard.maxStationLevel")}</p>;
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
                      <section
                        key={stage.level}
                        class="nrc-detail-section nrc-hideout-stage-section"
                      >
                        <div class="nrc-hideout-stage-head">
                          <div class="nrc-tag-row">
                            <h4 class="nrc-section-heading nrc-hideout-stage-title">
                              {t("dashboard.levelUpgrade", { level: stage.level })}
                            </h4>
                            {isNextStage && activeArea.canUpgradeNow && (
                              <span class="nrc-status-badge is-complete is-compact">
                                {t("hideout.readyToBuild")}
                              </span>
                            )}
                            {isNextStage && activeArea.isConstructing && (
                              <span class="nrc-timegate-pill">
                                {stageCountdown
                                  ? t("hideout.constructingTime", { duration: stageCountdown })
                                  : t("dashboard.constructing")}
                              </span>
                            )}
                            {stageDuration && (
                              <span class="nrc-tag nrc-mono">
                                {t("hideout.buildTime", { duration: stageDuration })}
                              </span>
                            )}
                          </div>

                          <button
                            type="button"
                            class={`nrc-pin-btn is-compact ${isStagePinned ? "is-pinned" : ""}`}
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
                          <p class="nrc-text-muted nrc-text-sm">{stage.description}</p>
                        )}

                        <div class="nrc-table-wrap">
                          <table class="nrc-table">
                            <thead>
                              <tr>
                                <th>{t("dashboard.colType")}</th>
                                <th>{t("dashboard.colRequirement")}</th>
                                <th>{t("dashboard.colProgress")}</th>
                                <th>{t("catalog.colStatus")}</th>
                              </tr>
                            </thead>
                            <tbody>
                              {stage.requirements.map((req, idx) => {
                                const itemOffers =
                                  req.kind.trim().toLowerCase() === "item" &&
                                  !req.isMet &&
                                  req.templateId &&
                                  effectiveTaskIndex
                                    ? evaluateTraderOffersForTpls([req.templateId], {
                                        traderOffers: state.meta?.traderOffers,
                                        taskIndex: effectiveTaskIndex,
                                        statusMaps: effectiveStatusMaps,
                                        traderStatusById: state.traderStatusById,
                                        inventoryStacks: state.inventoryStacks,
                                        cashBalances: state.cashBalances,
                                        localeCode: locale,
                                      })
                                    : [];
                                return (
                                  <tr key={`${stage.level}-${req.kind}-${idx}`}>
                                    <td>{formatHideoutReqKind(req.kind, t)}</td>
                                    <td>
                                      <div>
                                        {req.display}
                                        {req.requiresFoundInRaid && (
                                          <span class="nrc-fir-badge" title={t("tooltip.fir")}>
                                            {" "}
                                            {t("common.fir")}
                                          </span>
                                        )}
                                      </div>
                                      {itemOffers.length > 0 && (
                                        <div class="nrc-hideout-req-offers">
                                          <TraderOffersBadge
                                            offers={itemOffers}
                                            requiresFir={req.requiresFoundInRaid}
                                            compact
                                          />
                                        </div>
                                      )}
                                    </td>
                                    <td class="nrc-mono">
                                      {req.current !== null && req.required !== null
                                        ? `${formatNumber(req.current, locale)} / ${formatNumber(req.required, locale)}`
                                        : "—"}
                                    </td>
                                    <td>
                                      <span
                                        class={`nrc-status-badge is-compact ${req.isMet ? "is-complete" : "is-locked"}`}
                                      >
                                        {req.isMet ? t("dashboard.met") : t("dashboard.unmet")}
                                      </span>
                                    </td>
                                  </tr>
                                );
                              })}
                            </tbody>
                          </table>
                        </div>

                        {showUpgradeChain && (
                          <div class="nrc-hideout-chain">
                            <div class="nrc-hideout-chain-head">
                              <button
                                type="button"
                                class="nrc-raidprep-toggle nrc-hideout-chain-toggle"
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
                                  <span class="nrc-tag nrc-mono">
                                    {t("hideout.totalBuildTime", { duration: totalChainDuration })}
                                  </span>
                                )}
                              </button>

                              <button
                                type="button"
                                class={`nrc-btn nrc-btn-xs ${allChainPinned ? "is-highlight" : ""}`}
                                aria-pressed={allChainPinned}
                                onClick={() => {
                                  const chainKeys = chain.stagesToBuild.map((s) => s.pinKey);
                                  if (allChainPinned) {
                                    appStore.unpinHideoutTargets(chainKeys);
                                  } else {
                                    appStore.pinHideoutTargets(chainKeys);
                                  }
                                }}
                              >
                                {allChainPinned
                                  ? t("hideout.unpinChain")
                                  : t("hideout.pinFullChain")}
                              </button>
                            </div>

                            {chainExpanded && (
                              <div class="nrc-hideout-chain-body">
                                <div>
                                  <div class="nrc-hideout-chain-subhead">
                                    {t("hideout.chainStagesHeading")}
                                  </div>
                                  <div class="nrc-tag-row">
                                    {chain.stagesToBuild.map((s, idx) => {
                                      const sDur = formatDurationSeconds(s.constructionTimeSeconds);
                                      return (
                                        <span
                                          key={s.pinKey}
                                          class={`nrc-tag ${getChainStageTagClass(s.canUpgradeNow, s.isConstructing)}`}
                                        >
                                          <span class="nrc-mono">{idx + 1}.</span>
                                          <span>
                                            {s.areaName}{" "}
                                            {t("hideout.craftLevelTag", { level: s.level })}
                                          </span>
                                          {s.canUpgradeNow && <span>✓</span>}
                                          {s.isConstructing && (
                                            <span class="nrc-mono">
                                              {t("dashboard.constructing")}
                                            </span>
                                          )}
                                          {sDur && !s.isConstructing && (
                                            <span class="nrc-mono nrc-text-muted">({sDur})</span>
                                          )}
                                        </span>
                                      );
                                    })}
                                  </div>
                                </div>

                                {(chain.unmetTraderRequirements.length > 0 ||
                                  chain.unmetSkillRequirements.length > 0) && (
                                  <div>
                                    <div class="nrc-hideout-chain-subhead">
                                      {t("hideout.chainGateRequirements")}
                                    </div>
                                    <div class="nrc-tag-row">
                                      {chain.unmetTraderRequirements.map((gap) => (
                                        <span
                                          key={`trader-${gap.areaType}-${gap.level}-${gap.display}`}
                                          class="nrc-tag nrc-tag-derank"
                                        >
                                          {gap.current !== null && gap.required !== null
                                            ? t("hideout.chainGateProgress", {
                                                display: gap.display,
                                                current: gap.current,
                                                required: gap.required,
                                              })
                                            : gap.display}{" "}
                                          · {gap.areaName}{" "}
                                          {t("hideout.craftLevelTag", { level: gap.level })}
                                        </span>
                                      ))}
                                      {chain.unmetSkillRequirements.map((gap) => (
                                        <span
                                          key={`skill-${gap.areaType}-${gap.level}-${gap.display}`}
                                          class="nrc-tag nrc-tag-timegate"
                                        >
                                          {gap.current !== null && gap.required !== null
                                            ? t("hideout.chainGateProgress", {
                                                display: gap.display,
                                                current: gap.current,
                                                required: gap.required,
                                              })
                                            : gap.display}{" "}
                                          · {gap.areaName}{" "}
                                          {t("hideout.craftLevelTag", { level: gap.level })}
                                        </span>
                                      ))}
                                    </div>
                                  </div>
                                )}

                                {chain.items.length > 0 && (
                                  <div>
                                    <div class="nrc-hideout-chain-subhead">
                                      {t("hideout.chainItemsHeading")}
                                    </div>
                                    <div class="nrc-table-wrap">
                                      <table class="nrc-table">
                                        <thead>
                                          <tr>
                                            <th>{t("globalLoot.colItem")}</th>
                                            <th class="nrc-text-right">
                                              {t("globalLoot.colNeeded")}
                                            </th>
                                            <th class="nrc-text-right">
                                              {t("globalLoot.colInStash")}
                                            </th>
                                            <th class="nrc-text-right">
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
                                                    class="nrc-fir-badge"
                                                    title={t("tooltip.fir")}
                                                  >
                                                    {" "}
                                                    {t("common.fir")}
                                                  </span>
                                                )}
                                              </td>
                                              <td class="nrc-mono nrc-text-right">
                                                {formatNumber(item.needed, locale)}
                                              </td>
                                              <td class="nrc-mono nrc-text-right">
                                                {formatNumber(item.owned, locale)}
                                              </td>
                                              <td class="nrc-mono nrc-text-right">
                                                {item.shortage === 0 ? (
                                                  <span class="nrc-covered-badge">
                                                    {t("globalLoot.shortageDone")}
                                                  </span>
                                                ) : (
                                                  <span class="nrc-shortage-badge">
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

              {stationCrafts.allCount > 0 && stationTab === "crafts" && (
                <section class="nrc-detail-section nrc-station-crafts-section">
                  <div class="nrc-hideout-stage-head">
                    <h4 class="nrc-section-heading nrc-hideout-stage-title">
                      {t("hideout.stationCraftsTitle", { count: stationCrafts.allCount })}
                    </h4>
                  </div>

                  <div class="nrc-station-crafts-toolbar">
                    <input
                      type="search"
                      class="nrc-input"
                      placeholder={t("hideout.craftSearchPlaceholder")}
                      value={craftSearch}
                      onInput={(e) => setCraftSearch(e.currentTarget.value)}
                    />
                    <label class="nrc-toggle-chip">
                      <input
                        type="checkbox"
                        checked={craftableNowOnly}
                        onChange={(e) => setCraftableNowOnly(e.currentTarget.checked)}
                      />
                      <span>{t("hideout.craftableNowOnly")}</span>
                    </label>
                    <label class="nrc-toggle-chip">
                      <input
                        type="checkbox"
                        checked={unlockedLevelOnly}
                        onChange={(e) => setUnlockedLevelOnly(e.currentTarget.checked)}
                      />
                      <span>{t("hideout.unlockedLevelOnly")}</span>
                    </label>
                  </div>

                  {stationCrafts.recipes.length === 0 ? (
                    <div class="nrc-empty-inline">
                      <p class="nrc-text-muted nrc-text-sm">{t("hideout.noMatchingCrafts")}</p>
                      {(craftSearch || craftableNowOnly || unlockedLevelOnly) && (
                        <button
                          type="button"
                          class="nrc-btn nrc-btn-xs"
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
                    <div class="nrc-station-crafts-list">
                      {stationCrafts.recipes.map(
                        ({
                          recipe,
                          stationLocked,
                          missingTasks,
                          hasBusyToolBlock,
                          canCraftNow,
                        }) => {
                          const duration = formatDurationSeconds(recipe.productionTimeSeconds);
                          const isPinned = isCraftRecipePinned(
                            state.pinnedCraftIds,
                            recipe.recipeId
                          );
                          return (
                            <div
                              key={recipe.recipeId}
                              class={`nrc-station-craft-card ${canCraftNow ? "is-ready" : ""}`}
                            >
                              <div class="nrc-station-craft-head">
                                <div class="nrc-station-craft-title">
                                  <strong>{recipe.endProductLabel}</strong>
                                  {recipe.count > 1 && (
                                    <span class="nrc-mono nrc-text-secondary">
                                      ×{formatNumber(recipe.count, locale)}
                                    </span>
                                  )}
                                </div>
                                <div class="nrc-tag-row">
                                  {canCraftNow ? (
                                    <span class="nrc-status-badge is-complete is-compact">
                                      {t("overview.craftableNow")}
                                    </span>
                                  ) : hasBusyToolBlock &&
                                    !stationLocked &&
                                    missingTasks.length === 0 ? (
                                    <span class="nrc-craft-status is-blocked">
                                      {translateWithFallback(
                                        t,
                                        "craft.busyToolBlocked",
                                        "Tool in Active Craft"
                                      )}
                                    </span>
                                  ) : null}
                                  <span
                                    class={`nrc-craft-status ${stationLocked ? "is-blocked" : "is-ready"}`}
                                  >
                                    {stationLocked
                                      ? t("hideout.craftRequiresLevel", {
                                          level: recipe.requiredAreaLevel,
                                        })
                                      : t("hideout.craftLevelTag", {
                                          level: recipe.requiredAreaLevel,
                                        })}
                                  </span>
                                  {duration && <span class="nrc-tag nrc-mono">{duration}</span>}
                                  <button
                                    type="button"
                                    class={`nrc-pin-btn is-compact ${isPinned ? "is-pinned" : ""}`}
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

                              {missingTasks.length > 0 && (
                                <div class="nrc-craft-status-row">
                                  <span class="nrc-craft-status is-task-locked">
                                    <span>{t("craft.unlockedBy")}:</span>
                                    {missingTasks.map((mt) =>
                                      effectiveTaskIndex?.taskById.has(mt.taskId) ? (
                                        <button
                                          key={mt.taskId}
                                          type="button"
                                          class="nrc-link-btn nrc-craft-task-link"
                                          onClick={() => appStore.openTaskDrawer(mt.taskId)}
                                        >
                                          {mt.title}
                                        </button>
                                      ) : (
                                        <span key={mt.taskId}>{mt.title}</span>
                                      )
                                    )}
                                  </span>
                                </div>
                              )}

                              {(recipe.ingredients ?? []).length > 0 && (
                                <div class="nrc-station-craft-ings">
                                  {(recipe.ingredients ?? []).map((ing, idx) => {
                                    const availableCount = getAvailableCraftIngredientCount(ing);
                                    const met = availableCount >= ing.count;
                                    const isBusyTool = Boolean(
                                      ing.isTool &&
                                        ing.inStashCount >= ing.count &&
                                        availableCount < ing.count
                                    );
                                    return (
                                      <span
                                        key={`${recipe.recipeId}-${ing.templateId}-${idx}`}
                                        class={`nrc-station-ing-pill ${met ? "is-met" : "is-missing"}`}
                                      >
                                        <span>{ing.label}</span>
                                        <span
                                          class={`nrc-mono ${met ? "nrc-ok-text" : "nrc-warn-text"}`}
                                        >
                                          {formatNumber(availableCount, locale)}/
                                          {formatNumber(ing.count, locale)}
                                        </span>
                                        {ing.requiresFoundInRaid && (
                                          <span class="nrc-fir-badge" title={t("tooltip.fir")}>
                                            {t("common.fir")}
                                          </span>
                                        )}
                                        {ing.isTool && (
                                          <span class="nrc-craft-tool-tag">
                                            {isBusyTool
                                              ? translateWithFallback(
                                                  t,
                                                  "craft.busyToolBlocked",
                                                  "Tool in Active Craft"
                                                )
                                              : t("craft.toolTag")}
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
