import type { JSX } from "preact";
import { useEffect, useMemo, useRef, useState } from "preact/hooks";
import { IconPin, IconTrophy } from "../../components/Icons";
import { type BuiltTaskIndex, formatRewardAmount } from "../../domain/taskIndex";
import {
  formatDateTime,
  formatNumber,
  type Translator,
  translateWithFallback as tr,
} from "../../i18n";
import { formatRewardDisplay } from "../../i18n/labels";
import { appStore, useAppStore } from "../../state/store";
import type { AchievementEntryDto, AchievementProgressResponseDto } from "../../types/api";
import { clampPercent, filterVisibleAchievements } from "./dashboardUtils";

export interface AchievementsTabProps {
  achievementsProgress?: AchievementProgressResponseDto | null;
  taskIndex: BuiltTaskIndex;
  locale: string;
  t: Translator;
}

type AchievementStatusFilter = "all" | "in_progress" | "unlocked" | "locked";
type AchievementRarityFilter = string;
type AchievementSortMode = "default" | "progress_desc";

const CLASSIC_RARITIES = new Set(["common", "rare", "legendary"]);

function normalizeRarity(raw: string | null | undefined): string {
  const norm = (raw ?? "").trim().toLowerCase();
  if (!norm) return "common";
  return norm;
}

function formatCustomRarityDisplay(raw: string): string {
  const trimmed = raw.trim();
  if (!trimmed) return "";
  return trimmed.charAt(0).toUpperCase() + trimmed.slice(1);
}

function isAchievementInProgress(ach: AchievementEntryDto): boolean {
  if (ach.isUnlocked) return false;
  if (ach.progressPercent > 0) return true;
  return ach.conditions.some((c) => c.current > 0 || c.isComplete);
}

function AchievementIcon({
  imageUrl,
  name,
}: {
  imageUrl: string | null;
  name: string;
}): JSX.Element {
  const [imgFailed, setImgFailed] = useState(false);

  if (imageUrl && !imgFailed) {
    return (
      <img
        src={imageUrl}
        alt={name}
        class="nrc-ach-icon"
        loading="lazy"
        onError={() => setImgFailed(true)}
      />
    );
  }

  return <IconTrophy size={22} class="nrc-ach-icon-fallback" />;
}

export function AchievementsTab({
  achievementsProgress: achievementsProp,
  taskIndex,
  locale,
  t,
}: AchievementsTabProps): JSX.Element {
  const state = useAppStore();
  const achievementsProgress =
    achievementsProp !== undefined ? achievementsProp : state.achievementsProgress;

  const [search, setSearch] = useState("");
  const [statusFilter, setStatusFilter] = useState<AchievementStatusFilter>("all");
  const [rarityFilter, setRarityFilter] = useState<AchievementRarityFilter>("all");
  const [sortMode, setSortMode] = useState<AchievementSortMode>("default");
  const [hideUnlocked, setHideUnlocked] = useState(false);
  const [hideLocked, setHideLocked] = useState(false);
  const [revealHidden, setRevealHidden] = useState(false);
  const [rewardsOnly, setRewardsOnly] = useState(false);
  const [customOnly, setCustomOnly] = useState(false);
  const [pinnedOnly, setPinnedOnly] = useState(false);
  const [confirmingAchPinId, setConfirmingAchPinId] = useState<string | null>(null);
  const [highlightedId, setHighlightedId] = useState<string | null>(null);
  const [highlightTrigger, setHighlightTrigger] = useState(0);
  const [expandedCriteriaIds, setExpandedCriteriaIds] = useState<Set<string>>(() => new Set());
  const gridRef = useRef<HTMLDivElement>(null);

  const pinnedAchievementIdsLower = useMemo(
    () =>
      new Set(
        Array.from(state.pinnedAchievementIds, (id) => id.trim().toLowerCase()).filter(Boolean)
      ),
    [state.pinnedAchievementIds]
  );

  const hasFilterOverrides =
    search.trim().length > 0 ||
    statusFilter !== "all" ||
    rarityFilter !== "all" ||
    sortMode !== "default" ||
    hideUnlocked ||
    hideLocked ||
    revealHidden ||
    rewardsOnly ||
    customOnly ||
    pinnedOnly;

  const resetFilters = () => {
    setSearch("");
    setStatusFilter("all");
    setRarityFilter("all");
    setSortMode("default");
    setHideUnlocked(false);
    setHideLocked(false);
    setRevealHidden(false);
    setRewardsOnly(false);
    setCustomOnly(false);
    setPinnedOnly(false);
  };

  const {
    achievements: visibleBaseAchievements,
    summary,
    extraRarities: extraRarityCounts,
  } = useMemo(
    () => filterVisibleAchievements(achievementsProgress, state.showArchivedAchievements),
    [achievementsProgress, state.showArchivedAchievements]
  );

  const allAchievements = useMemo(() => {
    const list = [...visibleBaseAchievements];
    list.sort((a, b) => a.index - b.index || a.name.localeCompare(b.name));
    return list;
  }, [visibleBaseAchievements]);

  useEffect(() => {
    const targetId = state.selectedAchievementId;
    if (!targetId) return;
    if (achievementsProgress === null) return;
    if (allAchievements.length === 0) {
      appStore.clearSelectedAchievement();
      return;
    }

    const match = allAchievements.find(
      (a) => a.achievementId.toLowerCase() === targetId.toLowerCase()
    );
    if (match) {
      setHighlightedId(match.achievementId);
      setSearch("");
      setStatusFilter("all");
      setRarityFilter("all");
      setHideUnlocked(false);
      setHideLocked(false);
      setRewardsOnly(false);
      setCustomOnly(false);
    } else {
      setHighlightedId(targetId);
    }
    setHighlightTrigger((n) => n + 1);
    appStore.clearSelectedAchievement();
  }, [state.selectedAchievementId, achievementsProgress, allAchievements]);

  const filteredAchievements = useMemo(() => {
    const qLower = search.trim().toLowerCase();
    const list = allAchievements.filter((ach) => {
      if (pinnedOnly && !pinnedAchievementIdsLower.has(ach.achievementId.trim().toLowerCase())) {
        return false;
      }
      if (hideUnlocked && ach.isUnlocked) return false;
      if (rewardsOnly && ach.rewards.length === 0) return false;
      if (customOnly && !ach.isCustom) return false;

      const rarity = normalizeRarity(ach.rarity);
      if (rarityFilter !== "all" && rarity !== rarityFilter) return false;

      const inProgress = isAchievementInProgress(ach);
      if (hideLocked && !ach.isUnlocked && !inProgress) return false;
      if (statusFilter === "unlocked" && !ach.isUnlocked) return false;
      if (statusFilter === "in_progress" && !inProgress) return false;
      if (statusFilter === "locked" && (ach.isUnlocked || inProgress)) return false;

      if (qLower) {
        const isMasked =
          ach.hidden && !ach.isUnlocked && !revealHidden && ach.achievementId !== highlightedId;
        const visibleText = isMasked
          ? t("achievements.hiddenLabel").toLowerCase()
          : [
              ach.name,
              ach.description,
              ach.achievementId,
              ...ach.conditions.map((c) => `${c.text} ${c.mapName ?? ""}`),
              ...ach.rewards.map((r) => r.label ?? ""),
            ]
              .join(" ")
              .toLowerCase();
        if (!visibleText.includes(qLower)) return false;
      }

      return true;
    });

    if (sortMode === "progress_desc") {
      return [...list].sort((a, b) => {
        if (a.isUnlocked !== b.isUnlocked) return a.isUnlocked ? 1 : -1;
        if (b.progressPercent !== a.progressPercent) return b.progressPercent - a.progressPercent;
        return a.index - b.index || a.name.localeCompare(b.name);
      });
    }

    return list;
  }, [
    allAchievements,
    search,
    statusFilter,
    rarityFilter,
    sortMode,
    hideUnlocked,
    hideLocked,
    revealHidden,
    highlightedId,
    rewardsOnly,
    customOnly,
    pinnedOnly,
    pinnedAchievementIdsLower,
    t,
  ]);

  useEffect(() => {
    if (!highlightedId || !gridRef.current) return;
    const card = Array.from(
      gridRef.current.querySelectorAll<HTMLElement>("[data-achievement-id]")
    ).find((el) => el.dataset.achievementId === highlightedId);
    card?.scrollIntoView?.({ block: "nearest", behavior: "smooth" });
  }, [highlightedId, highlightTrigger, filteredAchievements.length]);

  const extraRarities = useMemo(() => {
    const map = new Map<string, string>();
    for (const ach of allAchievements) {
      const key = normalizeRarity(ach.rarity);
      if (!CLASSIC_RARITIES.has(key) && !map.has(key)) {
        map.set(key, formatCustomRarityDisplay(ach.rarity || key));
      }
    }
    return Array.from(map.entries())
      .map(([key, display]) => ({ key, display }))
      .sort((a, b) => a.display.localeCompare(b.display));
  }, [allAchievements]);

  const rarityLabel = (rarityKey: string, rawRarity?: string | null): string => {
    switch (rarityKey) {
      case "legendary":
        return t("achievements.rarityLegendary");
      case "rare":
        return t("achievements.rarityRare");
      case "common":
        return t("achievements.rarityCommon");
      default:
        return formatCustomRarityDisplay(rawRarity || rarityKey);
    }
  };

  const overallPct = clampPercent(summary.unlocked, summary.total);

  return (
    <div class="nrc-achievements-tab">
      {/* Compact Progress Strip */}
      <div class="nrc-ach-summary-strip">
        <div class="nrc-ach-summary-main">
          <span class="nrc-kpi-label">{t("dashboard.achievementsSummaryLabel")}</span>
          <strong class="nrc-mono">
            {t("achievements.unlockedCount", {
              unlocked: formatNumber(summary.unlocked, locale),
              total: formatNumber(summary.total, locale),
            })}{" "}
            <span class="nrc-text-muted">({overallPct}%)</span>
          </strong>
          <div class="nrc-progress-track is-thin nrc-ach-summary-bar">
            <div class="nrc-progress-fill is-gold" style={{ width: `${overallPct}%` }} />
          </div>
        </div>
        <div class="nrc-ach-summary-rarities nrc-mono nrc-text-xs">
          <span class="nrc-rarity-badge is-common">
            {t("achievements.rarityCommon")} {formatNumber(summary.commonUnlocked, locale)}/
            {formatNumber(summary.commonTotal, locale)}
          </span>
          <span class="nrc-rarity-badge is-rare">
            {t("achievements.rarityRare")} {formatNumber(summary.rareUnlocked, locale)}/
            {formatNumber(summary.rareTotal, locale)}
          </span>
          <span class="nrc-rarity-badge is-legendary">
            {t("achievements.rarityLegendary")} {formatNumber(summary.legendaryUnlocked, locale)}/
            {formatNumber(summary.legendaryTotal, locale)}
          </span>
          {extraRarityCounts.map((r) => (
            <span
              key={r.key}
              class={`nrc-rarity-badge is-${r.key === "seasonal" ? "seasonal" : "other"}`}
            >
              {r.display} {formatNumber(r.unlocked, locale)}/{formatNumber(r.total, locale)}
            </span>
          ))}
        </div>
      </div>

      {/* Filter Bar */}
      <div class="nrc-catalog-toolbar">
        <input
          type="search"
          class="nrc-input nrc-catalog-search"
          placeholder={t("achievements.searchPlaceholder")}
          value={search}
          onInput={(e) => setSearch(e.currentTarget.value)}
        />

        <select
          class="nrc-select"
          aria-label={t("achievements.statusAll")}
          value={statusFilter}
          onChange={(e) => setStatusFilter(e.currentTarget.value as AchievementStatusFilter)}
        >
          <option value="all">{t("achievements.statusAll")}</option>
          <option value="in_progress">{t("achievements.statusInProgress")}</option>
          <option value="unlocked">{t("achievements.statusUnlocked")}</option>
          <option value="locked">{t("achievements.statusLocked")}</option>
        </select>

        <select
          class="nrc-select"
          aria-label={t("achievements.rarityAll")}
          value={rarityFilter}
          onChange={(e) => setRarityFilter(e.currentTarget.value as AchievementRarityFilter)}
        >
          <option value="all">{t("achievements.rarityAll")}</option>
          <option value="common">{t("achievements.rarityCommon")}</option>
          <option value="rare">{t("achievements.rarityRare")}</option>
          <option value="legendary">{t("achievements.rarityLegendary")}</option>
          {extraRarities.map((r) => (
            <option key={r.key} value={r.key}>
              {r.display}
            </option>
          ))}
        </select>

        <div class="nrc-segmented" role="group" aria-label={t("achievements.sortLabel")}>
          <button
            type="button"
            class={`nrc-seg-btn ${sortMode === "default" ? "is-active" : ""}`}
            aria-pressed={sortMode === "default"}
            onClick={() => setSortMode("default")}
          >
            {t("achievements.sortDefault")}
          </button>
          <button
            type="button"
            class={`nrc-seg-btn ${sortMode === "progress_desc" ? "is-active" : ""}`}
            aria-pressed={sortMode === "progress_desc"}
            onClick={() => setSortMode("progress_desc")}
          >
            {t("achievements.sortClosest")}
          </button>
        </div>

        <label class="nrc-toggle-chip">
          <input
            type="checkbox"
            checked={hideUnlocked}
            onChange={(e) => setHideUnlocked(e.currentTarget.checked)}
          />
          <span>{t("achievements.hideUnlocked")}</span>
        </label>

        <label class="nrc-toggle-chip">
          <input
            type="checkbox"
            checked={hideLocked}
            onChange={(e) => {
              const checked = e.currentTarget.checked;
              setHideLocked(checked);
              if (checked && statusFilter === "locked") {
                setStatusFilter("all");
              }
            }}
          />
          <span>{tr(t, "tasks.hideLocked", "Hide Locked")}</span>
        </label>

        <label class="nrc-toggle-chip">
          <input
            type="checkbox"
            checked={revealHidden}
            onChange={(e) => setRevealHidden(e.currentTarget.checked)}
          />
          <span>{t("achievements.revealHidden")}</span>
        </label>

        <label class="nrc-toggle-chip">
          <input
            type="checkbox"
            checked={rewardsOnly}
            onChange={(e) => setRewardsOnly(e.currentTarget.checked)}
          />
          <span>{t("achievements.rewardsOnly")}</span>
        </label>

        <label class="nrc-toggle-chip">
          <input
            type="checkbox"
            checked={customOnly}
            onChange={(e) => setCustomOnly(e.currentTarget.checked)}
          />
          <span>{t("achievements.customOnly")}</span>
        </label>

        <label class="nrc-toggle-chip">
          <input
            type="checkbox"
            checked={pinnedOnly}
            onChange={(e) => setPinnedOnly(e.currentTarget.checked)}
          />
          <span>
            {t("pin.pinnedOnly")}
            {pinnedAchievementIdsLower.size > 0 ? ` (${pinnedAchievementIdsLower.size})` : ""}
          </span>
        </label>

        <span class="nrc-catalog-count nrc-mono nrc-text-muted">
          {t("achievements.countReadout", {
            shown: formatNumber(filteredAchievements.length, locale),
            total: formatNumber(allAchievements.length, locale),
          })}
        </span>
      </div>

      {/* Achievement Card Grid */}
      {filteredAchievements.length === 0 ? (
        <div class="nrc-empty-state">
          <strong>{t("achievements.emptyFiltered")}</strong>
          {hasFilterOverrides && (
            <div class="nrc-tag-row">
              <button type="button" class="nrc-btn nrc-btn-xs" onClick={resetFilters}>
                {t("dashboard.resetFilters")}
              </button>
            </div>
          )}
        </div>
      ) : (
        <div class="nrc-ach-grid" ref={gridRef}>
          {filteredAchievements.map((ach) => {
            const rarity = normalizeRarity(ach.rarity);
            const inProgress = isAchievementInProgress(ach);
            const isHighlighted = highlightedId === ach.achievementId;
            const isMasked = ach.hidden && !ach.isUnlocked && !revealHidden && !isHighlighted;
            const displayTitle = isMasked
              ? t("achievements.hiddenLabel")
              : ach.name || ach.achievementId;
            const visibleConditions = ach.conditions.filter(
              (c) =>
                c.conditionType.trim().toLowerCase() !== "block" &&
                (!ach.description?.trim() ||
                  c.text.trim().toLowerCase() !== ach.description.trim().toLowerCase())
            );
            const displayDesc = isMasked ? t("achievements.hiddenHint") : ach.description;
            const unlockedDateText =
              ach.isUnlocked && ach.unlockedAtUnix && ach.unlockedAtUnix > 0
                ? formatDateTime(new Date(ach.unlockedAtUnix * 1000), locale)
                : "";

            const statusBadge = ach.isUnlocked
              ? { label: t("achievements.statusUnlocked"), cls: "is-complete" }
              : inProgress
                ? { label: t("achievements.statusInProgress"), cls: "is-active" }
                : { label: t("achievements.statusLocked"), cls: "is-locked" };

            return (
              <article
                key={ach.achievementId}
                data-achievement-id={ach.achievementId}
                class={`nrc-ach-card ${ach.isUnlocked ? "is-unlocked" : inProgress ? "is-in-progress" : "is-locked"} ${isHighlighted ? "is-highlighted" : ""}`}
              >
                <div class="nrc-ach-head">
                  <div class="nrc-ach-icon-wrap">
                    <AchievementIcon
                      imageUrl={isMasked ? null : ach.imageUrl}
                      name={displayTitle}
                    />
                  </div>
                  <div class="nrc-ach-title-col">
                    <div class="nrc-ach-title-row">
                      <strong class="nrc-ach-title">{displayTitle}</strong>
                      {(() => {
                        const isPinned = pinnedAchievementIdsLower.has(
                          ach.achievementId.trim().toLowerCase()
                        );
                        const isConfirming = confirmingAchPinId === ach.achievementId;
                        const pinLabel = isConfirming
                          ? tr(
                              t,
                              "pin.confirmUnlockedAchTitle",
                              "Already unlocked — click again to confirm pinning"
                            )
                          : isPinned
                            ? tr(t, "pin.unpinAchievementTitle", "Unpin achievement")
                            : tr(t, "pin.pinAchievementTitle", "Pin achievement");
                        return (
                          <button
                            type="button"
                            class={`nrc-pin-btn is-compact ${isPinned ? "is-pinned" : ""} ${isConfirming ? "is-confirming has-label" : ""}`}
                            aria-pressed={isPinned}
                            aria-label={pinLabel}
                            title={pinLabel}
                            onBlur={() => {
                              if (isConfirming) setConfirmingAchPinId(null);
                            }}
                            onClick={() => {
                              if (!isPinned && ach.isUnlocked) {
                                if (!isConfirming) {
                                  setConfirmingAchPinId(ach.achievementId);
                                  return;
                                }
                                setConfirmingAchPinId(null);
                                appStore.togglePinnedAchievement(ach.achievementId, {
                                  allowCompleted: true,
                                });
                                return;
                              }
                              setConfirmingAchPinId(null);
                              appStore.togglePinnedAchievement(ach.achievementId);
                            }}
                          >
                            <IconPin size={12} filled={isPinned} />
                            {isConfirming && (
                              <span>{tr(t, "pin.confirmUnlockedShort", "Pin unlocked?")}</span>
                            )}
                          </button>
                        );
                      })()}
                    </div>
                    <div class="nrc-tag-row">
                      <span
                        class={`nrc-rarity-badge is-${CLASSIC_RARITIES.has(rarity) ? rarity : rarity === "seasonal" ? "seasonal" : "other"}`}
                      >
                        {rarityLabel(rarity, ach.rarity)}
                      </span>
                      {ach.hidden && <span class="nrc-tag is-compact">Hidden</span>}
                      {ach.isCustom && (
                        <span class="nrc-tag nrc-tag-modded">{t("achievements.customBadge")}</span>
                      )}
                      {ach.isUnobtainable && (
                        <span class="nrc-tag nrc-tag-derank">
                          {t("achievements.unobtainableBadge")}
                        </span>
                      )}
                      <span class={`nrc-status-badge is-compact ${statusBadge.cls}`}>
                        {statusBadge.label}
                      </span>
                      {unlockedDateText && (
                        <span class="nrc-mono nrc-text-xs nrc-text-muted">
                          {t("achievements.unlockedAt", { date: unlockedDateText })}
                        </span>
                      )}
                    </div>
                  </div>
                </div>

                {displayDesc && <p class="nrc-ach-desc nrc-text-secondary">{displayDesc}</p>}

                {!isMasked &&
                  visibleConditions.length > 0 &&
                  (() => {
                    const isCriteriaExpanded =
                      isHighlighted || expandedCriteriaIds.has(ach.achievementId);
                    const hasManyCriteria = visibleConditions.length > 4;
                    const displayedConditions =
                      hasManyCriteria && !isCriteriaExpanded
                        ? visibleConditions.slice(0, 4)
                        : visibleConditions;
                    return (
                      <div class="nrc-ach-conds">
                        {displayedConditions.map((cond) => {
                          const target = Math.max(1, cond.target || 1);
                          const current = ach.isUnlocked
                            ? target
                            : Math.min(target, Math.max(0, cond.current || 0));
                          const pct =
                            ach.isUnlocked || cond.isComplete
                              ? 100
                              : Math.min(100, Math.round((current / target) * 100));
                          return (
                            <div key={cond.conditionId} class="nrc-ach-cond-row">
                              <div class="nrc-ach-cond-top">
                                <span
                                  class={cond.isComplete || ach.isUnlocked ? "nrc-ok-text" : ""}
                                >
                                  {cond.text || cond.conditionType}
                                </span>
                                <div class="nrc-tag-row nrc-mono">
                                  {cond.mapName && <span class="nrc-tag">{cond.mapName}</span>}
                                  {target > 1 && (
                                    <span class="nrc-text-xs nrc-text-muted">
                                      {formatNumber(current, locale)}/{formatNumber(target, locale)}
                                    </span>
                                  )}
                                </div>
                              </div>
                              {target > 1 && (
                                <div class="nrc-progress-track is-thin">
                                  <div
                                    class={`nrc-progress-fill ${ach.isUnlocked || cond.isComplete ? "is-complete" : ""}`}
                                    style={{ width: `${pct}%` }}
                                  />
                                </div>
                              )}
                            </div>
                          );
                        })}
                        {hasManyCriteria && (
                          <button
                            type="button"
                            class="nrc-btn-ghost-xs"
                            aria-expanded={isCriteriaExpanded}
                            onClick={() =>
                              setExpandedCriteriaIds((prev) => {
                                const next = new Set(prev);
                                if (next.has(ach.achievementId)) next.delete(ach.achievementId);
                                else next.add(ach.achievementId);
                                return next;
                              })
                            }
                          >
                            {isCriteriaExpanded
                              ? t("dashboard.acceptedShowFewer")
                              : tr(t, "achievements.showAllCriteria", "Show all {count} criteria", {
                                  count: formatNumber(visibleConditions.length, locale),
                                })}
                          </button>
                        )}
                      </div>
                    );
                  })()}

                {!isMasked &&
                  ach.conditions.length === 0 &&
                  ach.progressBarEnabled &&
                  !ach.isUnlocked &&
                  ach.progressPercent > 0 && (
                    <div class="nrc-ach-conds">
                      <div class="nrc-progress-track is-thin">
                        <div
                          class="nrc-progress-fill"
                          style={{ width: `${Math.min(100, Math.round(ach.progressPercent))}%` }}
                        />
                      </div>
                    </div>
                  )}

                {!isMasked && ach.rewards.length > 0 && (
                  <div class="nrc-ach-rewards">
                    <span class="nrc-ach-rewards-heading">{t("achievements.rewardsHeading")}</span>
                    <div class="nrc-tag-row">
                      {ach.rewards.map((reward, idx) => {
                        const disp = formatRewardDisplay(reward, locale);
                        const amt = formatRewardAmount(reward, locale);
                        const taskTpl = (reward.targetTaskId ?? reward.sourceItemTpl)?.trim();
                        const typeLower = reward.type.toLowerCase();
                        const isTaskUnlock =
                          (typeLower === "task" ||
                            typeLower === "taskunlock" ||
                            typeLower === "questunlock") &&
                          Boolean(taskTpl) &&
                          taskIndex.taskById.has(taskTpl ?? "");
                        const labelStartsWithType =
                          Boolean(disp.typeLabel) &&
                          disp.label
                            .trim()
                            .toLowerCase()
                            .startsWith(disp.typeLabel.trim().toLowerCase());
                        return isTaskUnlock && taskTpl ? (
                          <button
                            key={`${reward.type}-${idx}`}
                            type="button"
                            class="nrc-link-chip nrc-ach-reward-pill"
                            onClick={() => appStore.openTaskDrawer(taskTpl)}
                          >
                            {!labelStartsWithType && `${disp.typeLabel}: `}
                            {amt ? `${amt} ` : ""}
                            {disp.label}
                          </button>
                        ) : (
                          <span key={`${reward.type}-${idx}`} class="nrc-tag nrc-ach-reward-pill">
                            {!labelStartsWithType && (
                              <>
                                <span class="nrc-text-muted">{disp.typeLabel}:</span>{" "}
                              </>
                            )}
                            {amt ? `${amt} ` : ""}
                            {disp.label}
                          </span>
                        );
                      })}
                    </div>
                  </div>
                )}
              </article>
            );
          })}
        </div>
      )}
    </div>
  );
}
