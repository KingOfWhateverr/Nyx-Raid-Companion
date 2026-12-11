import type { JSX } from "preact";
import { useMemo, useState } from "preact/hooks";
import { IconTrophy } from "../../components/Icons";
import { type BuiltQuestIndex, formatRewardAmount } from "../../domain/questIndex";
import { formatDateTime, formatNumber, type Translator } from "../../i18n";
import { formatRewardDisplay } from "../../i18n/labels";
import { appStore, useAppStore } from "../../state/store";
import type { AchievementEntryDto, AchievementProgressResponseDto } from "../../types/api";
import { clampPercent } from "../progress/progressUtils";

export interface AchievementsTabProps {
  achievementsProgress?: AchievementProgressResponseDto | null;
  questIndex: BuiltQuestIndex;
  locale: string;
  t: Translator;
}

type AchievementStatusFilter = "all" | "in_progress" | "unlocked" | "locked";
type AchievementRarityFilter = "all" | "common" | "rare" | "legendary";
type AchievementSortMode = "default" | "progress_desc";

function normalizeRarity(raw: string | null | undefined): "common" | "rare" | "legendary" {
  const norm = (raw ?? "").trim().toLowerCase();
  if (norm === "legendary") return "legendary";
  if (norm === "rare") return "rare";
  return "common";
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
        class="nqt-ach-icon"
        loading="lazy"
        onError={() => setImgFailed(true)}
      />
    );
  }

  return <IconTrophy size={22} class="nqt-ach-icon-fallback" />;
}

export function AchievementsTab({
  achievementsProgress: achievementsProp,
  questIndex,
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
  const [revealHidden, setRevealHidden] = useState(false);
  const [rewardsOnly, setRewardsOnly] = useState(false);
  const [customOnly, setCustomOnly] = useState(false);

  const hasFilterOverrides =
    search.trim().length > 0 ||
    statusFilter !== "all" ||
    rarityFilter !== "all" ||
    hideUnlocked ||
    rewardsOnly ||
    customOnly;

  const resetFilters = () => {
    setSearch("");
    setStatusFilter("all");
    setRarityFilter("all");
    setHideUnlocked(false);
    setRewardsOnly(false);
    setCustomOnly(false);
  };

  const summary = achievementsProgress?.summary ?? {
    total: 0,
    unlocked: 0,
    commonTotal: 0,
    commonUnlocked: 0,
    rareTotal: 0,
    rareUnlocked: 0,
    legendaryTotal: 0,
    legendaryUnlocked: 0,
  };

  const allAchievements = useMemo(() => {
    const list = [...(achievementsProgress?.achievements ?? [])];
    list.sort((a, b) => a.index - b.index || a.name.localeCompare(b.name));
    return list;
  }, [achievementsProgress]);

  const filteredAchievements = useMemo(() => {
    const qLower = search.trim().toLowerCase();
    const list = allAchievements.filter((ach) => {
      if (hideUnlocked && ach.isUnlocked) return false;
      if (rewardsOnly && ach.rewards.length === 0) return false;
      if (customOnly && !ach.isCustom) return false;

      const rarity = normalizeRarity(ach.rarity);
      if (rarityFilter !== "all" && rarity !== rarityFilter) return false;

      const inProgress = isAchievementInProgress(ach);
      if (statusFilter === "unlocked" && !ach.isUnlocked) return false;
      if (statusFilter === "in_progress" && !inProgress) return false;
      if (statusFilter === "locked" && (ach.isUnlocked || inProgress)) return false;

      if (qLower) {
        const isMasked = ach.hidden && !ach.isUnlocked && !revealHidden;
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
    revealHidden,
    rewardsOnly,
    customOnly,
    t,
  ]);

  const rarityLabel = (rarity: "common" | "rare" | "legendary"): string => {
    switch (rarity) {
      case "legendary":
        return t("achievements.rarityLegendary");
      case "rare":
        return t("achievements.rarityRare");
      default:
        return t("achievements.rarityCommon");
    }
  };

  const overallPct = clampPercent(summary.unlocked, summary.total);
  const commonPct = clampPercent(summary.commonUnlocked, summary.commonTotal);
  const rarePct = clampPercent(summary.rareUnlocked, summary.rareTotal);
  const legendaryPct = clampPercent(summary.legendaryUnlocked, summary.legendaryTotal);

  return (
    <div class="nqt-achievements-tab">
      {/* Summary KPI Cards */}
      <div class="nqt-kpi-grid">
        <div class="nqt-kpi-card">
          <span class="nqt-kpi-label">{t("dashboard.achievementsSummaryLabel")}</span>
          <strong class="nqt-kpi-value nqt-mono">
            {t("achievements.unlockedCount", {
              unlocked: formatNumber(summary.unlocked, locale),
              total: formatNumber(summary.total, locale),
            })}{" "}
            <span class="nqt-text-muted">({overallPct}%)</span>
          </strong>
          <div class="nqt-progress-track">
            <div class="nqt-progress-fill is-gold" style={{ width: `${overallPct}%` }} />
          </div>
        </div>

        <div class="nqt-kpi-card">
          <span class="nqt-kpi-label">{t("achievements.rarityCommon")}</span>
          <strong class="nqt-kpi-value nqt-mono">
            {t("achievements.unlockedCount", {
              unlocked: formatNumber(summary.commonUnlocked, locale),
              total: formatNumber(summary.commonTotal, locale),
            })}{" "}
            <span class="nqt-text-muted">({commonPct}%)</span>
          </strong>
          <div class="nqt-progress-track">
            <div class="nqt-progress-fill" style={{ width: `${commonPct}%` }} />
          </div>
        </div>

        <div class="nqt-kpi-card">
          <span class="nqt-kpi-label">{t("achievements.rarityRare")}</span>
          <strong class="nqt-kpi-value nqt-mono">
            {t("achievements.unlockedCount", {
              unlocked: formatNumber(summary.rareUnlocked, locale),
              total: formatNumber(summary.rareTotal, locale),
            })}{" "}
            <span class="nqt-text-muted">({rarePct}%)</span>
          </strong>
          <div class="nqt-progress-track">
            <div class="nqt-progress-fill" style={{ width: `${rarePct}%` }} />
          </div>
        </div>

        <div class="nqt-kpi-card">
          <span class="nqt-kpi-label">{t("achievements.rarityLegendary")}</span>
          <strong class="nqt-kpi-value nqt-mono">
            {t("achievements.unlockedCount", {
              unlocked: formatNumber(summary.legendaryUnlocked, locale),
              total: formatNumber(summary.legendaryTotal, locale),
            })}{" "}
            <span class="nqt-text-muted">({legendaryPct}%)</span>
          </strong>
          <div class="nqt-progress-track">
            <div class="nqt-progress-fill is-gold" style={{ width: `${legendaryPct}%` }} />
          </div>
        </div>
      </div>

      {/* Filter Bar */}
      <div class="nqt-catalog-toolbar">
        <input
          type="search"
          class="nqt-input nqt-catalog-search"
          placeholder={t("achievements.searchPlaceholder")}
          value={search}
          onInput={(e) => setSearch(e.currentTarget.value)}
        />

        <select
          class="nqt-select"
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
          class="nqt-select"
          aria-label={t("achievements.rarityAll")}
          value={rarityFilter}
          onChange={(e) => setRarityFilter(e.currentTarget.value as AchievementRarityFilter)}
        >
          <option value="all">{t("achievements.rarityAll")}</option>
          <option value="common">{t("achievements.rarityCommon")}</option>
          <option value="rare">{t("achievements.rarityRare")}</option>
          <option value="legendary">{t("achievements.rarityLegendary")}</option>
        </select>

        <div class="nqt-segmented" role="group" aria-label={t("achievements.sortLabel")}>
          <button
            type="button"
            class={`nqt-seg-btn ${sortMode === "default" ? "is-active" : ""}`}
            aria-pressed={sortMode === "default"}
            onClick={() => setSortMode("default")}
          >
            {t("achievements.sortDefault")}
          </button>
          <button
            type="button"
            class={`nqt-seg-btn ${sortMode === "progress_desc" ? "is-active" : ""}`}
            aria-pressed={sortMode === "progress_desc"}
            onClick={() => setSortMode("progress_desc")}
          >
            {t("achievements.sortClosest")}
          </button>
        </div>

        <label class="nqt-toggle-chip">
          <input
            type="checkbox"
            checked={hideUnlocked}
            onChange={(e) => setHideUnlocked(e.currentTarget.checked)}
          />
          <span>{t("achievements.hideUnlocked")}</span>
        </label>

        <div class="nqt-segmented" role="group" aria-label={t("achievements.sortLabel")}>
          <button
            type="button"
            class={`nqt-seg-btn ${sortMode === "default" ? "is-active" : ""}`}
            aria-pressed={sortMode === "default"}
            onClick={() => setSortMode("default")}
          >
            {t("achievements.sortDefault")}
          </button>
          <button
            type="button"
            class={`nqt-seg-btn ${sortMode === "progress_desc" ? "is-active" : ""}`}
            aria-pressed={sortMode === "progress_desc"}
            onClick={() => setSortMode("progress_desc")}
          >
            {t("achievements.sortClosest")}
          </button>
        </div>

        <label class="nqt-toggle-chip">
          <input
            type="checkbox"
            checked={revealHidden}
            onChange={(e) => setRevealHidden(e.currentTarget.checked)}
          />
          <span>{t("achievements.revealHidden")}</span>
        </label>

        <div class="nqt-segmented" role="group" aria-label={t("achievements.sortLabel")}>
          <button
            type="button"
            class={`nqt-seg-btn ${sortMode === "default" ? "is-active" : ""}`}
            aria-pressed={sortMode === "default"}
            onClick={() => setSortMode("default")}
          >
            {t("achievements.sortDefault")}
          </button>
          <button
            type="button"
            class={`nqt-seg-btn ${sortMode === "progress_desc" ? "is-active" : ""}`}
            aria-pressed={sortMode === "progress_desc"}
            onClick={() => setSortMode("progress_desc")}
          >
            {t("achievements.sortClosest")}
          </button>
        </div>

        <label class="nqt-toggle-chip">
          <input
            type="checkbox"
            checked={rewardsOnly}
            onChange={(e) => setRewardsOnly(e.currentTarget.checked)}
          />
          <span>{t("achievements.rewardsOnly")}</span>
        </label>

        <div class="nqt-segmented" role="group" aria-label={t("achievements.sortLabel")}>
          <button
            type="button"
            class={`nqt-seg-btn ${sortMode === "default" ? "is-active" : ""}`}
            aria-pressed={sortMode === "default"}
            onClick={() => setSortMode("default")}
          >
            {t("achievements.sortDefault")}
          </button>
          <button
            type="button"
            class={`nqt-seg-btn ${sortMode === "progress_desc" ? "is-active" : ""}`}
            aria-pressed={sortMode === "progress_desc"}
            onClick={() => setSortMode("progress_desc")}
          >
            {t("achievements.sortClosest")}
          </button>
        </div>

        <label class="nqt-toggle-chip">
          <input
            type="checkbox"
            checked={customOnly}
            onChange={(e) => setCustomOnly(e.currentTarget.checked)}
          />
          <span>{t("achievements.customOnly")}</span>
        </label>

        <span class="nqt-catalog-count nqt-mono nqt-text-muted">
          {t("achievements.countReadout", {
            shown: formatNumber(filteredAchievements.length, locale),
            total: formatNumber(allAchievements.length, locale),
          })}
        </span>
      </div>

      {/* Achievement Card Grid */}
      {filteredAchievements.length === 0 ? (
        <div class="nqt-empty-state">
          <strong>{t("achievements.emptyFiltered")}</strong>
          {hasFilterOverrides && (
            <div class="nqt-tag-row">
              <button type="button" class="nqt-btn nqt-btn-xs" onClick={resetFilters}>
                {t("progress.resetFilters")}
              </button>
            </div>
          )}
        </div>
      ) : (
        <div class="nqt-ach-grid">
          {filteredAchievements.map((ach) => {
            const rarity = normalizeRarity(ach.rarity);
            const isMasked = ach.hidden && !ach.isUnlocked && !revealHidden;
            const inProgress = isAchievementInProgress(ach);
            const displayTitle = isMasked
              ? t("achievements.hiddenLabel")
              : ach.name || ach.achievementId;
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
                class={`nqt-ach-card ${ach.isUnlocked ? "is-unlocked" : inProgress ? "is-in-progress" : "is-locked"}`}
              >
                <div class="nqt-ach-head">
                  <div class="nqt-ach-icon-wrap">
                    <AchievementIcon
                      imageUrl={isMasked ? null : ach.imageUrl}
                      name={displayTitle}
                    />
                  </div>
                  <div class="nqt-ach-title-col">
                    <div class="nqt-ach-title-row">
                      <strong class="nqt-ach-title">{displayTitle}</strong>
                    </div>
                    <div class="nqt-tag-row">
                      <span class={`nqt-rarity-badge is-${rarity}`}>{rarityLabel(rarity)}</span>
                      {ach.isCustom && (
                        <span class="nqt-tag nqt-tag-modded">{t("achievements.customBadge")}</span>
                      )}
                      <span class={`nqt-status-badge is-compact ${statusBadge.cls}`}>
                        {statusBadge.label}
                      </span>
                      {unlockedDateText && (
                        <span class="nqt-mono nqt-text-xs nqt-text-muted">
                          {t("achievements.unlockedAt", { date: unlockedDateText })}
                        </span>
                      )}
                    </div>
                  </div>
                </div>

                {displayDesc && <p class="nqt-ach-desc nqt-text-secondary">{displayDesc}</p>}

                {!isMasked && ach.conditions.length > 0 && (
                  <div class="nqt-ach-conds">
                    {ach.conditions.map((cond) => {
                      const target = Math.max(1, cond.target || 1);
                      const current = ach.isUnlocked
                        ? target
                        : Math.min(target, Math.max(0, cond.current || 0));
                      const pct =
                        ach.isUnlocked || cond.isComplete
                          ? 100
                          : Math.min(100, Math.round((current / target) * 100));
                      return (
                        <div key={cond.conditionId} class="nqt-ach-cond-row">
                          <div class="nqt-ach-cond-top">
                            <span class={cond.isComplete || ach.isUnlocked ? "nqt-ok-text" : ""}>
                              {cond.text || cond.conditionType}
                            </span>
                            <div class="nqt-tag-row nqt-mono">
                              {cond.mapName && <span class="nqt-tag">{cond.mapName}</span>}
                              {target > 1 && (
                                <span class="nqt-text-xs nqt-text-muted">
                                  {formatNumber(current, locale)}/{formatNumber(target, locale)}
                                </span>
                              )}
                            </div>
                          </div>
                          {target > 1 && (
                            <div class="nqt-progress-track is-thin">
                              <div
                                class={`nqt-progress-fill ${ach.isUnlocked || cond.isComplete ? "is-complete" : ""}`}
                                style={{ width: `${pct}%` }}
                              />
                            </div>
                          )}
                        </div>
                      );
                    })}
                  </div>
                )}

                {!isMasked &&
                  ach.conditions.length === 0 &&
                  ach.progressBarEnabled &&
                  !ach.isUnlocked &&
                  ach.progressPercent > 0 && (
                    <div class="nqt-ach-conds">
                      <div class="nqt-progress-track is-thin">
                        <div
                          class="nqt-progress-fill"
                          style={{ width: `${Math.min(100, Math.round(ach.progressPercent))}%` }}
                        />
                      </div>
                    </div>
                  )}

                {!isMasked && ach.rewards.length > 0 && (
                  <div class="nqt-ach-rewards">
                    <span class="nqt-ach-rewards-heading">{t("achievements.rewardsHeading")}</span>
                    <div class="nqt-tag-row">
                      {ach.rewards.map((reward, idx) => {
                        const disp = formatRewardDisplay(reward, locale);
                        const amt = formatRewardAmount(reward, locale);
                        const questTpl = reward.sourceItemTpl?.trim();
                        const isQuestUnlock =
                          reward.type.toLowerCase() === "questunlock" &&
                          Boolean(questTpl) &&
                          questIndex.questById.has(questTpl ?? "");
                        return isQuestUnlock && questTpl ? (
                          <button
                            key={`${reward.type}-${idx}`}
                            type="button"
                            class="nqt-link-chip"
                            onClick={() => appStore.openQuestDrawer(questTpl)}
                          >
                            {disp.typeLabel}: {amt ? `${amt} ` : ""}
                            {disp.label}
                          </button>
                        ) : (
                          <span key={`${reward.type}-${idx}`} class="nqt-tag">
                            <span class="nqt-text-muted">{disp.typeLabel}:</span>{" "}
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
