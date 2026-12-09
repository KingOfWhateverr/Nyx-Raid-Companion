import type { JSX } from "preact";
import { useMemo, useState } from "preact/hooks";
import { EventCategoryBadge, PinQuestButton, QuestStatusBadge } from "../components/StatusViews";
import { buildUnlockSearchEntries, searchUnlockEntries } from "../domain/progressionIntel";
import {
  type BuiltQuestIndex,
  extractMapIdsFromRef,
  formatMapRefLabel,
  getObjectiveProgressSummary,
  getQuestDisplayTitle,
  getQuestStatus,
  getQuestStatusCategory,
  type LiveStatusMaps,
} from "../domain/questIndex";
import { formatRewardTypeLabel, getQuestEventCategories } from "../i18n/labels";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, useAppStore } from "../state/store";
import type { QuestBranchDto } from "../types/api";
import { QuestStatus } from "../types/api";

interface CatalogViewProps {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
}

type CatalogMode = "quests" | "unlocks";
type SortColumn = "minLevel" | "title" | "trader" | "status";
type SortDir = "asc" | "desc";
type EventFilter = "all" | "any" | "christmas" | "halloween" | "mortarStrikes" | "other";

export function CatalogView({ questIndex, statusMaps }: CatalogViewProps): JSX.Element {
  const { locale, t } = useTranslation();
  const state = useAppStore();
  const pinnedQuestIds = state.pinnedQuestIds;

  const [catalogMode, setCatalogMode] = useState<CatalogMode>("quests");
  const [search, setSearch] = useState("");
  const [statusFilter, setStatusFilter] = useState("all");
  const [traderFilter, setTraderFilter] = useState("all");
  const [mapFilter, setMapFilter] = useState("all");
  const [eventFilter, setEventFilter] = useState<EventFilter>("all");
  const [rewardTypeFilter, setRewardTypeFilter] = useState("all");
  const [kappaOnly, setKappaOnly] = useState(false);
  const [moddedOnly, setModdedOnly] = useState(false);
  const [pinnedOnly, setPinnedOnly] = useState(false);
  const [sortBy, setSortBy] = useState<SortColumn>("minLevel");
  const [sortDir, setSortDir] = useState<SortDir>("asc");

  const toggleSort = (col: SortColumn) => {
    if (sortBy === col) {
      setSortDir((d) => (d === "asc" ? "desc" : "asc"));
    } else {
      setSortBy(col);
      setSortDir("asc");
    }
  };

  const rows = useMemo(() => {
    if (catalogMode !== "quests") return [];
    const qLower = search.trim().toLowerCase();
    const filtered: QuestBranchDto[] = [];

    for (const quest of questIndex.allQuests) {
      if (pinnedOnly && !pinnedQuestIds.has(quest.questId)) continue;
      const status = getQuestStatus(quest.questId, statusMaps);
      const cat = getQuestStatusCategory(status);
      if (statusFilter !== "all" && cat !== statusFilter) continue;
      if (traderFilter !== "all" && quest.traderId !== traderFilter) continue;
      if (kappaOnly && !questIndex.kappaRequiredIds.has(quest.questId)) continue;
      if (moddedOnly && !quest.isModded) continue;

      if (eventFilter !== "all") {
        if (!quest.event) continue;
        const cats = getQuestEventCategories(quest.event);
        if (eventFilter === "christmas" && !cats.includes("christmas")) continue;
        if (eventFilter === "halloween" && !cats.includes("halloween")) continue;
        if (eventFilter === "mortarStrikes" && !cats.includes("mortarStrikes")) continue;
        if (eventFilter === "other" && !cats.includes("event")) continue;
      }

      if (mapFilter !== "all") {
        const flat = questIndex.flattenedObjectivesByQuestId.get(quest.questId) ?? [];
        const matchesMap = flat.some(({ node }) =>
          extractMapIdsFromRef(node.map).some((id) => id.toLowerCase() === mapFilter.toLowerCase())
        );
        if (!matchesMap) continue;
      }

      if (qLower) {
        const title = getQuestDisplayTitle(quest).toLowerCase();
        const traderName = (questIndex.traderById.get(quest.traderId)?.name ?? "").toLowerCase();
        if (
          !title.includes(qLower) &&
          !quest.questId.toLowerCase().includes(qLower) &&
          !traderName.includes(qLower)
        ) {
          continue;
        }
      }

      filtered.push(quest);
    }

    const dir = sortDir === "asc" ? 1 : -1;
    filtered.sort((a, b) => {
      let cmp = 0;
      switch (sortBy) {
        case "minLevel":
          cmp = (a.minLevel ?? 999) - (b.minLevel ?? 999);
          break;
        case "title":
          cmp = getQuestDisplayTitle(a).localeCompare(getQuestDisplayTitle(b));
          break;
        case "trader": {
          const tA = questIndex.traderById.get(a.traderId);
          const tB = questIndex.traderById.get(b.traderId);
          cmp =
            (tA?.order ?? 999) - (tB?.order ?? 999) ||
            (tA?.name ?? "").localeCompare(tB?.name ?? "");
          break;
        }
        case "status":
          cmp = getQuestStatus(a.questId, statusMaps) - getQuestStatus(b.questId, statusMaps);
          break;
      }
      if (cmp !== 0) return cmp * dir;
      return getQuestDisplayTitle(a).localeCompare(getQuestDisplayTitle(b));
    });

    return filtered;
  }, [
    catalogMode,
    questIndex,
    statusMaps,
    search,
    statusFilter,
    traderFilter,
    mapFilter,
    eventFilter,
    kappaOnly,
    moddedOnly,
    pinnedOnly,
    pinnedQuestIds,
    sortBy,
    sortDir,
  ]);

  const allUnlockEntries = useMemo(
    () => buildUnlockSearchEntries(questIndex, statusMaps),
    [questIndex, statusMaps]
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
    if (catalogMode !== "unlocks") return [];
    const subset = allUnlockEntries.filter((entry) => {
      if (rewardTypeFilter !== "all" && entry.rewardType !== rewardTypeFilter) return false;
      if (traderFilter !== "all" && entry.traderId !== traderFilter) return false;
      if (kappaOnly && !entry.kappaRequired) return false;
      if (pinnedOnly && !pinnedQuestIds.has(entry.questId)) return false;
      if (statusFilter !== "all" && getQuestStatusCategory(entry.questStatus) !== statusFilter) {
        return false;
      }
      return true;
    });
    return searchUnlockEntries(subset, search, 250);
  }, [
    catalogMode,
    allUnlockEntries,
    rewardTypeFilter,
    traderFilter,
    kappaOnly,
    pinnedOnly,
    pinnedQuestIds,
    statusFilter,
    search,
  ]);

  const sortArrow = (col: SortColumn) => (sortBy === col ? (sortDir === "asc" ? " ▲" : " ▼") : "");

  return (
    <div class="nqt-catalog-view">
      <div class="nqt-catalog-toolbar">
        <div class="nqt-segmented" role="group">
          <button
            type="button"
            class={`nqt-seg-btn ${catalogMode === "quests" ? "is-active" : ""}`}
            onClick={() => setCatalogMode("quests")}
          >
            {t("catalog.modeQuests")}
          </button>
          <button
            type="button"
            class={`nqt-seg-btn ${catalogMode === "unlocks" ? "is-active" : ""}`}
            onClick={() => setCatalogMode("unlocks")}
          >
            {t("catalog.modeUnlocks")}
          </button>
        </div>

        <input
          type="search"
          class="nqt-input nqt-catalog-search"
          placeholder={
            catalogMode === "unlocks"
              ? t("catalog.unlockSearchPlaceholder")
              : t("catalog.searchPlaceholder")
          }
          value={search}
          onInput={(e) => setSearch(e.currentTarget.value)}
        />

        <select
          class="nqt-select"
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
          class="nqt-select"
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

        {catalogMode === "quests" ? (
          <>
            <select
              class="nqt-select"
              aria-label={t("catalog.mapAria")}
              value={mapFilter}
              onChange={(e) => setMapFilter(e.currentTarget.value)}
            >
              <option value="all">{t("catalog.allMaps")}</option>
              {questIndex.maps
                .filter((m) => !m.isSynthetic)
                .map((m) => (
                  <option key={m.mapId} value={m.mapId}>
                    {m.name}
                  </option>
                ))}
            </select>

            <select
              class="nqt-select"
              aria-label={t("catalog.eventAria")}
              value={eventFilter}
              onChange={(e) => setEventFilter(e.currentTarget.value as EventFilter)}
            >
              <option value="all">{t("catalog.eventAllQuests")}</option>
              <option value="any">{t("catalog.eventAny")}</option>
              <option value="christmas">{t("event.christmas")}</option>
              <option value="halloween">{t("event.halloween")}</option>
              <option value="mortarStrikes">{t("event.mortarStrikes")}</option>
              <option value="other">{t("catalog.eventOther")}</option>
            </select>
          </>
        ) : (
          <select
            class="nqt-select"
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
        )}

        <label class="nqt-toggle-chip">
          <input
            type="checkbox"
            checked={pinnedOnly}
            onChange={(e) => setPinnedOnly(e.currentTarget.checked)}
          />
          <span>{t("pin.pinnedOnly")}</span>
        </label>
        <label class="nqt-toggle-chip">
          <input
            type="checkbox"
            checked={kappaOnly}
            onChange={(e) => setKappaOnly(e.currentTarget.checked)}
          />
          <span>{t("common.kappa")}</span>
        </label>
        {catalogMode === "quests" && (
          <label class="nqt-toggle-chip">
            <input
              type="checkbox"
              checked={moddedOnly}
              onChange={(e) => setModdedOnly(e.currentTarget.checked)}
            />
            <span>{t("common.modded")}</span>
          </label>
        )}

        <span class="nqt-catalog-count nqt-mono nqt-text-muted">
          {catalogMode === "quests"
            ? t("catalog.countReadout", {
                shown: rows.length,
                total: questIndex.allQuests.length,
              })
            : t("catalog.unlocksCountReadout", {
                shown: filteredUnlocks.length,
                total: allUnlockEntries.length,
              })}
        </span>
      </div>

      <div class="nqt-table-wrap">
        {catalogMode === "quests" ? (
          <table class="nqt-table">
            <thead>
              <tr>
                <th>{t("catalog.colPin")}</th>
                <th>
                  <button type="button" class="nqt-th-btn" onClick={() => toggleSort("title")}>
                    {t("catalog.colQuest")}
                    {sortArrow("title")}
                  </button>
                </th>
                <th>
                  <button type="button" class="nqt-th-btn" onClick={() => toggleSort("trader")}>
                    {t("catalog.colTrader")}
                    {sortArrow("trader")}
                  </button>
                </th>
                <th>
                  <button type="button" class="nqt-th-btn" onClick={() => toggleSort("minLevel")}>
                    {t("catalog.colLevel")}
                    {sortArrow("minLevel")}
                  </button>
                </th>
                <th>
                  <button type="button" class="nqt-th-btn" onClick={() => toggleSort("status")}>
                    {t("catalog.colStatus")}
                    {sortArrow("status")}
                  </button>
                </th>
                <th>{t("catalog.colMaps")}</th>
                <th>{t("catalog.colObjectives")}</th>
                <th>{t("catalog.colTags")}</th>
                <th class="nqt-text-right">{t("catalog.colTree")}</th>
              </tr>
            </thead>
            <tbody>
              {rows.length === 0 ? (
                <tr>
                  <td colSpan={9} class="nqt-empty-cell">
                    {t("catalog.empty")}
                  </td>
                </tr>
              ) : (
                rows.map((quest) => {
                  const trader = questIndex.traderById.get(quest.traderId);
                  const color = questIndex.traderColorById.get(quest.traderId) ?? "#64748b";
                  const status = getQuestStatus(quest.questId, statusMaps);
                  const isPinned = pinnedQuestIds.has(quest.questId);
                  const progress = getObjectiveProgressSummary(
                    quest,
                    statusMaps,
                    questIndex.flattenedObjectivesByQuestId.get(quest.questId)
                  );
                  const maps = Array.from(
                    new Set(
                      (questIndex.flattenedObjectivesByQuestId.get(quest.questId) ?? [])
                        .map((o) => formatMapRefLabel(o.node.map, questIndex.mapById))
                        .filter(Boolean)
                    )
                  ).slice(0, 3);

                  return (
                    <tr
                      key={quest.questId}
                      class="nqt-table-row-clickable"
                      onClick={() => appStore.openQuestDrawer(quest.questId)}
                    >
                      <td>
                        <PinQuestButton questId={quest.questId} pinned={isPinned} compact />
                      </td>
                      <td>
                        <div class="nqt-catalog-quest-title">
                          <strong>{getQuestDisplayTitle(quest)}</strong>
                        </div>
                      </td>
                      <td class="nqt-nowrap">
                        <span class="nqt-trader-inline">
                          <span class="nqt-trader-dot" style={{ backgroundColor: color }} />
                          <span>{trader?.name ?? quest.traderId}</span>
                        </span>
                      </td>
                      <td class="nqt-mono">
                        {quest.minLevel !== null ? `${quest.minLevel}+` : "—"}
                      </td>
                      <td>
                        <QuestStatusBadge status={status} compact />
                      </td>
                      <td class="nqt-text-secondary">{maps.length > 0 ? maps.join(", ") : "—"}</td>
                      <td class="nqt-mono">
                        {progress.total > 0 ? (
                          <span class={status === QuestStatus.Success ? "nqt-ok-text" : ""}>
                            {progress.completed}/{progress.total}
                          </span>
                        ) : (
                          "—"
                        )}
                      </td>
                      <td>
                        <div class="nqt-tag-row">
                          {questIndex.kappaRequiredIds.has(quest.questId) && (
                            <span class="nqt-tag nqt-tag-kappa">{t("common.kappa")}</span>
                          )}
                          {quest.isModded && (
                            <span class="nqt-tag nqt-tag-modded">{t("common.modded")}</span>
                          )}
                          <EventCategoryBadge event={quest.event} compact />
                        </div>
                      </td>
                      <td class="nqt-text-right">
                        <button
                          type="button"
                          class="nqt-btn-ghost-xs"
                          onClick={(e) => {
                            e.stopPropagation();
                            appStore.focusQuestPath(quest.questId);
                          }}
                          title={t("catalog.pathTitle")}
                        >
                          {t("common.path")}
                        </button>
                      </td>
                    </tr>
                  );
                })
              )}
            </tbody>
          </table>
        ) : (
          <table class="nqt-table">
            <thead>
              <tr>
                <th>{t("catalog.colPin")}</th>
                <th>{t("catalog.colUnlock")}</th>
                <th>{t("catalog.colUnlockType")}</th>
                <th>{t("catalog.colUnlockQuest")}</th>
                <th>{t("catalog.colTrader")}</th>
                <th>{t("catalog.colStatus")}</th>
                <th class="nqt-text-right">{t("catalog.colTree")}</th>
              </tr>
            </thead>
            <tbody>
              {filteredUnlocks.length === 0 ? (
                <tr>
                  <td colSpan={7} class="nqt-empty-cell">
                    {t("catalog.emptyUnlocks")}
                  </td>
                </tr>
              ) : (
                filteredUnlocks.map((entry) => {
                  const color = questIndex.traderColorById.get(entry.traderId) ?? "#64748b";
                  const isPinned = pinnedQuestIds.has(entry.questId);
                  const isOnAccept = entry.stage?.trim().toLowerCase() === "started";

                  return (
                    <tr
                      key={entry.id}
                      class="nqt-table-row-clickable"
                      onClick={() => appStore.openQuestDrawer(entry.questId)}
                    >
                      <td>
                        <PinQuestButton questId={entry.questId} pinned={isPinned} compact />
                      </td>
                      <td>
                        <div class="nqt-tag-row">
                          <strong>{entry.label}</strong>
                          {isOnAccept && (
                            <span class="nqt-reward-stage">{t("reward.onAccept")}</span>
                          )}
                        </div>
                      </td>
                      <td>
                        <span class="nqt-reward-type">
                          {formatRewardTypeLabel(entry.rewardType, locale)}
                        </span>
                      </td>
                      <td>
                        <div class="nqt-tag-row">
                          <span>{entry.questTitle}</span>
                          {entry.kappaRequired && (
                            <span class="nqt-tag nqt-tag-kappa">{t("common.kappa")}</span>
                          )}
                        </div>
                      </td>
                      <td class="nqt-nowrap">
                        <span class="nqt-trader-inline">
                          <span class="nqt-trader-dot" style={{ backgroundColor: color }} />
                          <span>{entry.traderName}</span>
                        </span>
                      </td>
                      <td>
                        <QuestStatusBadge status={entry.questStatus} compact />
                      </td>
                      <td class="nqt-text-right">
                        <button
                          type="button"
                          class="nqt-btn-ghost-xs"
                          onClick={(e) => {
                            e.stopPropagation();
                            appStore.focusQuestPath(entry.questId);
                          }}
                          title={t("catalog.pathTitle")}
                        >
                          {t("detail.focusPath")}
                        </button>
                      </td>
                    </tr>
                  );
                })
              )}
            </tbody>
          </table>
        )}
      </div>
    </div>
  );
}
