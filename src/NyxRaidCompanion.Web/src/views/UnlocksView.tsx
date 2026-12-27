import type { JSX } from "preact";
import { useEffect, useMemo, useState } from "preact/hooks";
import { PinTaskButton, TaskStatusBadge } from "../components/StatusViews";
import { buildUnlockSearchEntries, searchUnlockEntries } from "../domain/progressionIntel";
import {
  type BuiltTaskIndex,
  getTaskStatusCategory,
  isTaskActiveStatus,
  type LiveStatusMaps,
} from "../domain/taskIndex";
import { formatNumber, translateWithFallback as tr } from "../i18n";
import { formatRewardTypeLabel } from "../i18n/labels";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, useAppStore } from "../state/store";
import { TaskStatus } from "../types/api";

interface UnlocksViewProps {
  taskIndex: BuiltTaskIndex;
  statusMaps: LiveStatusMaps;
}

function normalizeRarity(raw: string | undefined): "common" | "rare" | "legendary" | null {
  const norm = (raw ?? "").trim().toLowerCase();
  if (norm === "legendary") return "legendary";
  if (norm === "rare") return "rare";
  if (norm === "common") return "common";
  return null;
}

export function UnlocksView({ taskIndex, statusMaps }: UnlocksViewProps): JSX.Element {
  const { locale, t } = useTranslation();
  const state = useAppStore();
  const pinnedTaskIds = state.pinnedTaskIds;

  const [search, setSearch] = useState("");
  const [statusFilter, setStatusFilter] = useState("all");
  const [traderFilter, setTraderFilter] = useState("all");
  const [rewardTypeFilter, setRewardTypeFilter] = useState("all");
  const [kappaOnly, setKappaOnly] = useState(false);
  const [pinnedOnly, setPinnedOnly] = useState(false);
  const [hideUnlocked, setHideUnlocked] = useState(false);
  const [visibleLimit, setVisibleLimit] = useState(150);

  useEffect(() => {
    setVisibleLimit(150);
  }, [search, statusFilter, traderFilter, rewardTypeFilter, kappaOnly, pinnedOnly, hideUnlocked]);

  const allUnlockEntries = useMemo(
    () =>
      buildUnlockSearchEntries(taskIndex, statusMaps, {
        achievementsProgress: state.achievementsProgress,
        locale,
      }),
    [taskIndex, statusMaps, state.achievementsProgress, locale]
  );

  const rewardTypeOptions = useMemo(() => {
    const types = new Set<string>();
    for (const entry of allUnlockEntries) {
      if (entry.rewardType) types.add(entry.rewardType);
    }
    return Array.from(types).sort((a, b) =>
      formatRewardTypeLabel(a, locale).localeCompare(formatRewardTypeLabel(b, locale))
    );
  }, [allUnlockEntries, locale]);

  const filteredUnlocks = useMemo(() => {
    const subset = allUnlockEntries.filter((entry) => {
      if (
        hideUnlocked &&
        (entry.taskStatus === TaskStatus.Success ||
          (entry.stage?.trim().toLowerCase() === "started" && isTaskActiveStatus(entry.taskStatus)))
      ) {
        return false;
      }
      if (rewardTypeFilter !== "all" && entry.rewardType !== rewardTypeFilter) return false;
      if (traderFilter !== "all" && entry.traderId !== traderFilter) return false;
      if (kappaOnly && !entry.kappaRequired) return false;
      if (pinnedOnly && (!entry.taskId || !pinnedTaskIds.has(entry.taskId))) return false;
      if (statusFilter !== "all" && getTaskStatusCategory(entry.taskStatus) !== statusFilter) {
        return false;
      }
      return true;
    });
    return searchUnlockEntries(subset, search, Math.max(1, subset.length));
  }, [
    allUnlockEntries,
    hideUnlocked,
    rewardTypeFilter,
    traderFilter,
    kappaOnly,
    pinnedOnly,
    pinnedTaskIds,
    statusFilter,
    search,
  ]);

  const visibleUnlocks = useMemo(
    () => filteredUnlocks.slice(0, visibleLimit),
    [filteredUnlocks, visibleLimit]
  );
  const remainingUnlocks = Math.max(0, filteredUnlocks.length - visibleUnlocks.length);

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

  return (
    <div class="nrc-catalog-view">
      <div class="nrc-catalog-toolbar">
        <input
          type="search"
          class="nrc-input nrc-catalog-search"
          placeholder={t("catalog.unlockSearchPlaceholder")}
          value={search}
          onInput={(e) => setSearch(e.currentTarget.value)}
        />

        <select
          class="nrc-select"
          aria-label={t("catalog.statusAria")}
          value={statusFilter}
          onChange={(e) => setStatusFilter(e.currentTarget.value)}
        >
          <option value="all">{t("traders.allStatuses")}</option>
          <option value="active">{t("status.active")}</option>
          <option value="available">{t("status.available")}</option>
          <option value="locked">{t("status.locked")}</option>
          <option value="complete">{t("status.completed")}</option>
          <option value="failed">{t("status.failed")}</option>
        </select>

        <select
          class="nrc-select"
          aria-label={t("catalog.traderAria")}
          value={traderFilter}
          onChange={(e) => setTraderFilter(e.currentTarget.value)}
        >
          <option value="all">{t("catalog.allTraders")}</option>
          {taskIndex.traders.map((tItem) => (
            <option key={tItem.traderId} value={tItem.traderId}>
              {tItem.name}
            </option>
          ))}
        </select>

        <select
          class="nrc-select"
          aria-label={t("catalog.colUnlockType")}
          value={rewardTypeFilter}
          onChange={(e) => setRewardTypeFilter(e.currentTarget.value)}
        >
          <option value="all">{t("catalog.allRewardTypes")}</option>
          {rewardTypeOptions.map((rt) => (
            <option key={rt} value={rt}>
              {formatRewardTypeLabel(rt, locale)}
            </option>
          ))}
        </select>

        <label class="nrc-toggle-chip">
          <input
            type="checkbox"
            checked={pinnedOnly}
            onChange={(e) => setPinnedOnly(e.currentTarget.checked)}
          />
          <span>{t("pin.pinnedOnly")}</span>
        </label>

        <label class="nrc-toggle-chip">
          <input
            type="checkbox"
            checked={kappaOnly}
            onChange={(e) => setKappaOnly(e.currentTarget.checked)}
          />
          <span>{t("common.kappa")}</span>
        </label>

        <label class="nrc-toggle-chip">
          <input
            type="checkbox"
            checked={hideUnlocked}
            onChange={(e) => setHideUnlocked(e.currentTarget.checked)}
          />
          <span>{t("catalog.hideUnlocked")}</span>
        </label>

        <span class="nrc-catalog-count nrc-mono nrc-text-muted">
          {visibleUnlocks.length < filteredUnlocks.length
            ? t("catalog.unlocksCountReadout", {
                shown: formatNumber(visibleUnlocks.length, locale),
                total: formatNumber(filteredUnlocks.length, locale),
              })
            : tr(t, "catalog.unlocksTotalReadout", "{total} unlocks", {
                total: formatNumber(filteredUnlocks.length, locale),
              })}
        </span>
      </div>

      <div class="nrc-table-wrap">
        <table class="nrc-table">
          <thead>
            <tr>
              <th>{t("catalog.colPin")}</th>
              <th>{t("catalog.colUnlock")}</th>
              <th>{t("catalog.colUnlockType")}</th>
              <th>{t("catalog.colUnlockQuest")}</th>
              <th>{t("catalog.colTrader")}</th>
              <th>{t("catalog.colStatus")}</th>
              <th class="nrc-text-right">{t("catalog.colTree")}</th>
            </tr>
          </thead>
          <tbody>
            {filteredUnlocks.length === 0 ? (
              <tr>
                <td colSpan={7} class="nrc-empty-cell">
                  <div class="nrc-empty-inline">
                    <p>{t("catalog.emptyUnlocks")}</p>
                    {(search ||
                      statusFilter !== "all" ||
                      traderFilter !== "all" ||
                      rewardTypeFilter !== "all" ||
                      kappaOnly ||
                      pinnedOnly ||
                      hideUnlocked) && (
                      <button
                        type="button"
                        class="nrc-btn nrc-btn-xs"
                        onClick={() => {
                          setSearch("");
                          setStatusFilter("all");
                          setTraderFilter("all");
                          setRewardTypeFilter("all");
                          setKappaOnly(false);
                          setPinnedOnly(false);
                          setHideUnlocked(false);
                        }}
                      >
                        {t("dashboard.resetFilters")}
                      </button>
                    )}
                  </div>
                </td>
              </tr>
            ) : (
              visibleUnlocks.map((entry) => {
                const isAchievement = entry.sourceKind === "achievement";
                const color = entry.traderId
                  ? (taskIndex.traderColorById.get(entry.traderId) ?? "#64748b")
                  : "#64748b";
                const isPinned = !isAchievement && pinnedTaskIds.has(entry.taskId);
                const isOnAccept = entry.stage?.trim().toLowerCase() === "started";
                const achRarity = isAchievement ? normalizeRarity(entry.achievementRarity) : null;

                return (
                  <tr
                    key={entry.id}
                    class="nrc-table-row-clickable"
                    onClick={() =>
                      isAchievement && entry.achievementId
                        ? appStore.openAchievementInDossier(entry.achievementId)
                        : isAchievement
                          ? appStore.setDashboardTab("achievements")
                          : appStore.openTaskDrawer(entry.taskId)
                    }
                  >
                    <td>
                      {isAchievement ? (
                        <span class="nrc-text-muted">—</span>
                      ) : (
                        <PinTaskButton taskId={entry.taskId} pinned={isPinned} compact />
                      )}
                    </td>
                    <td>
                      <div class="nrc-tag-row">
                        <strong>{entry.label}</strong>
                        {isOnAccept && <span class="nrc-reward-stage">{t("reward.onAccept")}</span>}
                      </div>
                    </td>
                    <td>
                      <span class="nrc-reward-type">
                        {formatRewardTypeLabel(entry.rewardType, locale)}
                      </span>
                    </td>
                    <td>
                      {isAchievement ? (
                        <div class="nrc-tag-row">
                          <span class="nrc-tag nrc-tag-kappa">
                            {t("unlocks.sourceAchievement")}
                          </span>
                          <span>{entry.taskTitle}</span>
                          {achRarity && (
                            <span class={`nrc-rarity-badge is-${achRarity}`}>
                              {rarityLabel(achRarity)}
                            </span>
                          )}
                        </div>
                      ) : (
                        <div class="nrc-tag-row">
                          <span>{entry.taskTitle}</span>
                          {entry.kappaRequired && (
                            <span class="nrc-tag nrc-tag-kappa">{t("common.kappa")}</span>
                          )}
                        </div>
                      )}
                    </td>
                    <td class="nrc-nowrap">
                      {isAchievement && !entry.traderId ? (
                        <span class="nrc-text-secondary">{entry.traderName}</span>
                      ) : (
                        <span class="nrc-trader-inline">
                          <span class="nrc-trader-dot" style={{ backgroundColor: color }} />
                          <span>{entry.traderName}</span>
                        </span>
                      )}
                    </td>
                    <td>
                      {isAchievement ? (
                        <span
                          class={`nrc-status-badge is-compact ${entry.taskStatus === TaskStatus.Success ? "is-complete" : "is-locked"}`}
                        >
                          {entry.taskStatus === TaskStatus.Success
                            ? t("achievements.statusUnlocked")
                            : t("achievements.statusLocked")}
                        </span>
                      ) : (
                        <TaskStatusBadge status={entry.taskStatus} compact />
                      )}
                    </td>
                    <td class="nrc-text-right">
                      {isAchievement ? (
                        <button
                          type="button"
                          class="nrc-btn-ghost-xs"
                          onClick={(e) => {
                            e.stopPropagation();
                            if (entry.achievementId) {
                              appStore.openAchievementInDossier(entry.achievementId);
                            } else {
                              appStore.setDashboardTab("achievements");
                            }
                          }}
                        >
                          {t("dashboard.tabAchievements")}
                        </button>
                      ) : (
                        <button
                          type="button"
                          class="nrc-btn-ghost-xs"
                          onClick={(e) => {
                            e.stopPropagation();
                            appStore.focusTaskPath(entry.taskId);
                          }}
                          title={t("catalog.pathTitle")}
                        >
                          {t("detail.focusPath")}
                        </button>
                      )}
                    </td>
                  </tr>
                );
              })
            )}
          </tbody>
        </table>
      </div>

      {remainingUnlocks > 0 && (
        <div class="nrc-catalog-load-more">
          <button
            type="button"
            class="nrc-btn nrc-btn-secondary nrc-btn-xs"
            onClick={() => setVisibleLimit((prev) => prev + 150)}
          >
            {t("catalog.showMoreUnlocks", {
              count: formatNumber(remainingUnlocks, locale),
            })}
          </button>
        </div>
      )}
    </div>
  );
}
