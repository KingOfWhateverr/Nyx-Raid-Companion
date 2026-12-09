import type { JSX } from "preact";
import { useMemo, useState } from "preact/hooks";
import { EventCategoryBadge, QuestStatusBadge } from "../components/StatusViews";
import {
  extractMapIdsFromRef,
  formatMapRefLabel,
  getObjectiveProgressSummary,
  getQuestDisplayTitle,
  getQuestStatus,
  getQuestStatusCategory,
  type BuiltQuestIndex,
  type LiveStatusMaps,
} from "../domain/questIndex";
import { getQuestEventCategories } from "../i18n/labels";
import { useTranslation } from "../i18n/useTranslation";
import { appStore } from "../state/store";
import type { QuestBranchDto } from "../types/api";
import { QuestStatus } from "../types/api";

interface CatalogViewProps {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
}

type SortColumn = "minLevel" | "title" | "trader" | "status";
type SortDir = "asc" | "desc";
type EventFilter = "all" | "any" | "christmas" | "halloween" | "mortarStrikes" | "other";

export function CatalogView({
  questIndex,
  statusMaps,
}: CatalogViewProps): JSX.Element {
  const { t } = useTranslation();
  const [search, setSearch] = useState("");
  const [statusFilter, setStatusFilter] = useState("all");
  const [traderFilter, setTraderFilter] = useState("all");
  const [mapFilter, setMapFilter] = useState("all");
  const [eventFilter, setEventFilter] = useState<EventFilter>("all");
  const [kappaOnly, setKappaOnly] = useState(false);
  const [moddedOnly, setModdedOnly] = useState(false);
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
    const qLower = search.trim().toLowerCase();
    const filtered: QuestBranchDto[] = [];

    for (const quest of questIndex.allQuests) {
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
          extractMapIdsFromRef(node.map).some(
            (id) => id.toLowerCase() === mapFilter.toLowerCase()
          )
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
          cmp = (tA?.order ?? 999) - (tB?.order ?? 999) || (tA?.name ?? "").localeCompare(tB?.name ?? "");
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
    questIndex,
    statusMaps,
    search,
    statusFilter,
    traderFilter,
    mapFilter,
    eventFilter,
    kappaOnly,
    moddedOnly,
    sortBy,
    sortDir,
  ]);

  const sortArrow = (col: SortColumn) =>
    sortBy === col ? (sortDir === "asc" ? " ▲" : " ▼") : "";

  return (
    <div class="nqt-catalog-view">
      <div class="nqt-catalog-toolbar">
        <input
          type="search"
          class="nqt-input nqt-catalog-search"
          placeholder={t("catalog.searchPlaceholder")}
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

        <span class="nqt-catalog-count nqt-mono nqt-text-muted">
          {t("catalog.countReadout", {
            shown: rows.length,
            total: questIndex.allQuests.length,
          })}
        </span>
      </div>

      <div class="nqt-table-wrap">
        <table class="nqt-table">
          <thead>
            <tr>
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
                <td colSpan={8} class="nqt-empty-cell">
                  {t("catalog.empty")}
                </td>
              </tr>
            ) : (
              rows.map((quest) => {
                const trader = questIndex.traderById.get(quest.traderId);
                const color = questIndex.traderColorById.get(quest.traderId) ?? "#64748b";
                const status = getQuestStatus(quest.questId, statusMaps);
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
                    <td class="nqt-text-secondary">
                      {maps.length > 0 ? maps.join(", ") : "—"}
                    </td>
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
      </div>
    </div>
  );
}
