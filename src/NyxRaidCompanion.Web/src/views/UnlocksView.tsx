import type { JSX } from "preact";
import { useMemo, useState } from "preact/hooks";
import { PinQuestButton, QuestStatusBadge } from "../components/StatusViews";
import { buildUnlockSearchEntries, searchUnlockEntries } from "../domain/progressionIntel";
import {
  type BuiltQuestIndex,
  getQuestStatusCategory,
  type LiveStatusMaps,
} from "../domain/questIndex";
import { formatRewardTypeLabel } from "../i18n/labels";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, useAppStore } from "../state/store";
import { QuestStatus } from "../types/api";

interface UnlocksViewProps {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
}

function normalizeRarity(raw: string | undefined): "common" | "rare" | "legendary" | null {
  const norm = (raw ?? "").trim().toLowerCase();
  if (norm === "legendary") return "legendary";
  if (norm === "rare") return "rare";
  if (norm === "common") return "common";
  return null;
}

export function UnlocksView({ questIndex, statusMaps }: UnlocksViewProps): JSX.Element {
  const { locale, t } = useTranslation();
  const state = useAppStore();
  const pinnedQuestIds = state.pinnedQuestIds;

  const [search, setSearch] = useState("");
  const [statusFilter, setStatusFilter] = useState("all");
  const [traderFilter, setTraderFilter] = useState("all");
  const [rewardTypeFilter, setRewardTypeFilter] = useState("all");
  const [kappaOnly, setKappaOnly] = useState(false);
  const [pinnedOnly, setPinnedOnly] = useState(false);

  const allUnlockEntries = useMemo(
    () =>
      buildUnlockSearchEntries(questIndex, statusMaps, {
        achievementsProgress: state.achievementsProgress,
        locale,
      }),
    [questIndex, statusMaps, state.achievementsProgress, locale]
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
      if (rewardTypeFilter !== "all" && entry.rewardType !== rewardTypeFilter) return false;
      if (traderFilter !== "all" && entry.traderId !== traderFilter) return false;
      if (kappaOnly && !entry.kappaRequired) return false;
      if (pinnedOnly && (!entry.questId || !pinnedQuestIds.has(entry.questId))) return false;
      if (statusFilter !== "all" && getQuestStatusCategory(entry.questStatus) !== statusFilter) {
        return false;
      }
      return true;
    });
    return searchUnlockEntries(subset, search, 250);
  }, [
    allUnlockEntries,
    rewardTypeFilter,
    traderFilter,
    kappaOnly,
    pinnedOnly,
    pinnedQuestIds,
    statusFilter,
    search,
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
          {questIndex.traders.map((tItem) => (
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

        <span class="nrc-catalog-count nrc-mono nrc-text-muted">
          {t("catalog.unlocksCountReadout", {
            shown: filteredUnlocks.length,
            total: allUnlockEntries.length,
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
                      pinnedOnly) && (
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
                        }}
                      >
                        {t("dashboard.resetFilters")}
                      </button>
                    )}
                  </div>
                </td>
              </tr>
            ) : (
              filteredUnlocks.map((entry) => {
                const isAchievement = entry.sourceKind === "achievement";
                const color = entry.traderId
                  ? (questIndex.traderColorById.get(entry.traderId) ?? "#64748b")
                  : "#64748b";
                const isPinned = !isAchievement && pinnedQuestIds.has(entry.questId);
                const isOnAccept = entry.stage?.trim().toLowerCase() === "started";
                const achRarity = isAchievement ? normalizeRarity(entry.achievementRarity) : null;

                return (
                  <tr
                    key={entry.id}
                    class="nrc-table-row-clickable"
                    onClick={() =>
                      isAchievement
                        ? appStore.setDashboardTab("achievements")
                        : appStore.openQuestDrawer(entry.questId)
                    }
                  >
                    <td>
                      {isAchievement ? (
                        <span class="nrc-text-muted">—</span>
                      ) : (
                        <PinQuestButton questId={entry.questId} pinned={isPinned} compact />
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
                          <span>{entry.questTitle}</span>
                          {achRarity && (
                            <span class={`nrc-rarity-badge is-${achRarity}`}>
                              {rarityLabel(achRarity)}
                            </span>
                          )}
                        </div>
                      ) : (
                        <div class="nrc-tag-row">
                          <span>{entry.questTitle}</span>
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
                          class={`nrc-status-badge is-compact ${entry.questStatus === QuestStatus.Success ? "is-complete" : "is-locked"}`}
                        >
                          {entry.questStatus === QuestStatus.Success
                            ? t("achievements.statusUnlocked")
                            : t("achievements.statusLocked")}
                        </span>
                      ) : (
                        <QuestStatusBadge status={entry.questStatus} compact />
                      )}
                    </td>
                    <td class="nrc-text-right">
                      {isAchievement ? (
                        <button
                          type="button"
                          class="nrc-btn-ghost-xs"
                          onClick={(e) => {
                            e.stopPropagation();
                            appStore.setDashboardTab("achievements");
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
                            appStore.focusQuestPath(entry.questId);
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
    </div>
  );
}
