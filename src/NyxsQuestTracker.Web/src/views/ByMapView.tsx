import type { JSX } from "preact";
import { useMemo, useState } from "preact/hooks";
import { EventCategoryBadge, PinQuestButton, QuestStatusBadge } from "../components/StatusViews";
import {
  type BuiltQuestIndex,
  extractMapIdsFromRef,
  flattenObjectives,
  getObjectiveProgressSummary,
  getQuestDisplayTitle,
  getQuestStatus,
  isNonRaidMapId,
  isQuestActiveStatus,
  isQuestAvailableStatus,
  type LiveStatusMaps,
  normalizeMapBucketId,
} from "../domain/questIndex";
import { objectiveMatchesMap } from "../domain/raidPrep";
import { formatObjectiveTypeLabel } from "../i18n/labels";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, useAppStore } from "../state/store";
import type { QuestBoardMetaMapDto, QuestBranchDto } from "../types/api";
import { ObjectiveProgressState, QuestStatus } from "../types/api";

interface ByMapViewProps {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  selectedMapId: string | null;
}

export function ByMapView({ questIndex, statusMaps, selectedMapId }: ByMapViewProps): JSX.Element {
  const { locale, t } = useTranslation();
  const state = useAppStore();
  const pinnedQuestIds = state.pinnedQuestIds;
  const repeatableQuests = state.repeatableQuests;

  const [showSynthetic, setShowSynthetic] = useState(false);
  const [search, setSearch] = useState("");
  const [hideLockedQuests, setHideLockedQuests] = useState(true);
  const [hideCompletedQuests, setHideCompletedQuests] = useState(true);
  const [kappaOnly, setKappaOnly] = useState(false);
  const [moddedOnly, setModdedOnly] = useState(false);
  const [hasNoteOnly, setHasNoteOnly] = useState(false);
  const [pinnedOnly, setPinnedOnly] = useState(false);
  const questNotes = state.questNotes;

  const normalizedSelected =
    normalizeMapBucketId(selectedMapId) ??
    questIndex.maps.find((m) => !m.isSynthetic)?.mapId ??
    questIndex.maps[0]?.mapId ??
    "bigmap";

  // Count active, available, pinned, and repeatable objectives per map
  const mapObjectiveCounts = useMemo(() => {
    const counts = new Map<
      string,
      {
        activeObj: number;
        availableObj: number;
        totalQuests: number;
        pinnedQuests: Set<string>;
        repeatableQuests: Set<string>;
      }
    >();
    const ensureBucket = (mid: string) => {
      let bucket = counts.get(mid);
      if (!bucket) {
        bucket = {
          activeObj: 0,
          availableObj: 0,
          totalQuests: 0,
          pinnedQuests: new Set(),
          repeatableQuests: new Set(),
        };
        counts.set(mid, bucket);
      }
      return bucket;
    };

    for (const m of questIndex.maps) {
      ensureBucket(m.mapId);
    }

    for (const quest of questIndex.allQuests) {
      const status = getQuestStatus(quest.questId, statusMaps);
      const isActive = isQuestActiveStatus(status);
      const isAvail = isQuestAvailableStatus(status);
      const isPinned = pinnedQuestIds.has(quest.questId);
      const completedSet = statusMaps.completedConditionIdsByQuestId.get(quest.questId);
      const flat =
        questIndex.flattenedObjectivesByQuestId.get(quest.questId) ??
        flattenObjectives(quest.objectives);

      const touchedMapsForQuest = new Set<string>();
      for (const { node, isLeaf } of flat) {
        if (!isLeaf && !node.requiredItems?.length) continue;
        const mapIds = extractMapIdsFromRef(node.map);
        if (mapIds.length === 0) continue;

        const live = statusMaps.objectiveById.get(node.objectiveId);
        const objIncomplete =
          status !== QuestStatus.Success &&
          live?.state !== ObjectiveProgressState.Complete &&
          !(node.conditionId && completedSet?.has(node.conditionId));

        for (const mid of mapIds) {
          touchedMapsForQuest.add(mid);
          const bucket = ensureBucket(mid);
          if (objIncomplete) {
            if (isActive) bucket.activeObj++;
            else if (isAvail) bucket.availableObj++;
            if (isPinned && (isActive || isAvail)) {
              bucket.pinnedQuests.add(quest.questId);
            }
          }
        }
      }

      for (const mid of touchedMapsForQuest) {
        const bucket = ensureBucket(mid);
        bucket.totalQuests++;
      }
    }

    for (const rq of repeatableQuests) {
      if (!isQuestActiveStatus(rq.status) && !isQuestAvailableStatus(rq.status)) continue;
      const isPinned = pinnedQuestIds.has(rq.questId);
      for (const obj of rq.objectives) {
        if (obj.state === ObjectiveProgressState.Complete) continue;
        for (const mid of extractMapIdsFromRef(obj.map)) {
          const bucket = ensureBucket(mid);
          if (isQuestActiveStatus(rq.status)) {
            bucket.repeatableQuests.add(rq.questId);
            bucket.activeObj++;
          } else {
            bucket.availableObj++;
          }
          if (isPinned) {
            bucket.pinnedQuests.add(rq.questId);
          }
        }
      }
    }

    return counts;
  }, [questIndex, statusMaps, pinnedQuestIds, repeatableQuests]);

  const { raidMaps, nonRaidMaps } = useMemo(() => {
    const raid: QuestBoardMetaMapDto[] = [];
    const nonRaid: QuestBoardMetaMapDto[] = [];
    for (const m of questIndex.maps) {
      if (!m.isSynthetic) {
        raid.push(m);
      } else if (showSynthetic || m.mapId === normalizedSelected) {
        nonRaid.push(m);
      }
    }
    return { raidMaps: raid, nonRaidMaps: nonRaid };
  }, [questIndex.maps, showSynthetic, normalizedSelected]);

  const activeMapMeta = questIndex.mapById.get(normalizedSelected);
  const isRaidMap = !isNonRaidMapId(normalizedSelected);

  const { mapQuests, hiddenLockedCount } = useMemo(() => {
    const qLower = search.trim().toLowerCase();
    const result: QuestBranchDto[] = [];
    let lockedCount = 0;

    for (const quest of questIndex.allQuests) {
      const flat = questIndex.flattenedObjectivesByQuestId.get(quest.questId) ?? [];
      const hasMatch = flat.some(({ node }) => objectiveMatchesMap(node.map, normalizedSelected));
      if (!hasMatch) continue;

      const status = getQuestStatus(quest.questId, statusMaps);
      if (status === QuestStatus.Locked) {
        lockedCount++;
      }

      if (hideLockedQuests && status === QuestStatus.Locked) continue;
      if (hideCompletedQuests && status === QuestStatus.Success) continue;
      if (pinnedOnly && !pinnedQuestIds.has(quest.questId)) continue;
      if (kappaOnly && !questIndex.kappaRequiredIds.has(quest.questId)) continue;
      if (moddedOnly && !quest.isModded) continue;
      if (hasNoteOnly && !questNotes[quest.questId]) continue;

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

      result.push(quest);
    }

    result.sort((a, b) => {
      const pA = pinnedQuestIds.has(a.questId) ? 0 : 1;
      const pB = pinnedQuestIds.has(b.questId) ? 0 : 1;
      if (pA !== pB) return pA - pB;

      const sA = getQuestStatus(a.questId, statusMaps);
      const sB = getQuestStatus(b.questId, statusMaps);
      const prio = (s: QuestStatus) =>
        isQuestActiveStatus(s)
          ? 0
          : isQuestAvailableStatus(s)
            ? 1
            : s === QuestStatus.Success
              ? 3
              : 2;
      const pDiff = prio(sA) - prio(sB);
      if (pDiff !== 0) return pDiff;
      return (a.minLevel ?? 999) - (b.minLevel ?? 999);
    });

    return { mapQuests: result, hiddenLockedCount: lockedCount };
  }, [
    questIndex,
    normalizedSelected,
    statusMaps,
    search,
    hideLockedQuests,
    hideCompletedQuests,
    kappaOnly,
    moddedOnly,
    hasNoteOnly,
    questNotes,
    pinnedOnly,
    pinnedQuestIds,
  ]);

  const renderMapCard = (m: QuestBoardMetaMapDto) => {
    const c = mapObjectiveCounts.get(m.mapId) ?? {
      activeObj: 0,
      availableObj: 0,
      totalQuests: 0,
      pinnedQuests: new Set<string>(),
      repeatableQuests: new Set<string>(),
    };
    const active = m.mapId === normalizedSelected;
    const pinnedCount = c.pinnedQuests.size;
    const repCount = c.repeatableQuests.size;

    return (
      <button
        key={m.mapId}
        type="button"
        class={`nqt-map-card ${active ? "is-active" : ""} ${m.isSynthetic ? "is-synthetic" : ""}`}
        onClick={() => appStore.selectMap(m.mapId)}
      >
        {m.bannerUrl && (
          <img
            src={m.bannerUrl}
            alt=""
            class="nqt-map-card-banner"
            loading="lazy"
            onError={(e) => {
              e.currentTarget.style.display = "none";
            }}
          />
        )}
        <div class="nqt-map-card-overlay">
          <div class="nqt-map-card-top">
            <div class="nqt-map-card-name">{m.name}</div>
            {pinnedCount > 0 && (
              <span class="nqt-map-pin-pill nqt-mono">
                {t("pin.countBadge", { count: pinnedCount })}
              </span>
            )}
          </div>
          <div class="nqt-map-card-counts nqt-mono">
            {c.activeObj > 0 && (
              <span class="nqt-badge-active">{t("maps.activeBadge", { count: c.activeObj })}</span>
            )}
            {c.availableObj > 0 && (
              <span class="nqt-badge-avail">{t("maps.availBadge", { count: c.availableObj })}</span>
            )}
            {repCount > 0 && (
              <span class="nqt-badge-rep">{t("repeatable.countBadge", { count: repCount })}</span>
            )}
            {c.activeObj === 0 && c.availableObj === 0 && (
              <span class="nqt-text-muted">{t("maps.totalBadge", { count: c.totalQuests })}</span>
            )}
          </div>
        </div>
      </button>
    );
  };

  const activeMapName = activeMapMeta?.name ?? normalizedSelected;

  return (
    <div class="nqt-maps-view">
      {/* Map Selector Grid */}
      <section class="nqt-maps-header">
        <div class="nqt-maps-controls">
          <h2 class="nqt-view-title">{t("maps.title")}</h2>
          <label class="nqt-toggle-chip">
            <input
              type="checkbox"
              checked={showSynthetic}
              onChange={(e) => setShowSynthetic(e.currentTarget.checked)}
            />
            <span>{t("maps.showNonRaid")}</span>
          </label>
        </div>

        <h3 class="nqt-maps-group-title">{t("maps.raidLocations")}</h3>
        <div class="nqt-map-cards-grid">{raidMaps.map(renderMapCard)}</div>

        {nonRaidMaps.length > 0 && (
          <>
            <h3 class="nqt-maps-group-title">{t("maps.nonRaidCategories")}</h3>
            <div class="nqt-map-cards-grid">{nonRaidMaps.map(renderMapCard)}</div>
          </>
        )}
      </section>

      {/* Map Quests List */}
      <section class="nqt-map-quests-section">
        <div class="nqt-section-bar">
          <div class="nqt-tag-row">
            <h3>
              {hideCompletedQuests
                ? t("maps.uncompletedQuestsOnMap", {
                    map: activeMapName,
                    count: mapQuests.length,
                  })
                : t("maps.questsOnMap", {
                    map: activeMapName,
                    count: mapQuests.length,
                  })}
            </h3>
            {hideLockedQuests && hiddenLockedCount > 0 && (
              <span class="nqt-count-pill nqt-mono">
                {t("maps.lockedHiddenHint", { count: hiddenLockedCount })}
              </span>
            )}
          </div>

          {isRaidMap && (
            <button
              type="button"
              class="nqt-btn nqt-btn-primary nqt-btn-xs"
              onClick={() => appStore.openRaidPrepForMap(normalizedSelected)}
            >
              {t("maps.prepRaidBtn", { map: activeMapName })}
            </button>
          )}
        </div>

        <div class="nqt-map-filter-bar">
          <input
            type="search"
            class="nqt-input nqt-catalog-search"
            placeholder={t("traders.filterPlaceholder")}
            value={search}
            onInput={(e) => setSearch(e.currentTarget.value)}
          />
          <label class="nqt-toggle-chip">
            <input
              type="checkbox"
              checked={hideLockedQuests}
              onChange={(e) => setHideLockedQuests(e.currentTarget.checked)}
            />
            <span>{t("maps.hideLocked")}</span>
          </label>
          <label class="nqt-toggle-chip">
            <input
              type="checkbox"
              checked={hideCompletedQuests}
              onChange={(e) => setHideCompletedQuests(e.currentTarget.checked)}
            />
            <span>{t("maps.hideCompleted")}</span>
          </label>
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

        {mapQuests.length === 0 ? (
          <div class="nqt-empty-state">
            <strong>{t("maps.emptyFiltered", { map: activeMapName })}</strong>
            {(search ||
              hideLockedQuests ||
              hideCompletedQuests ||
              pinnedOnly ||
              kappaOnly ||
              moddedOnly ||
              hasNoteOnly) && (
              <div class="nqt-tag-row">
                <button
                  type="button"
                  class="nqt-btn nqt-btn-xs"
                  onClick={() => {
                    setSearch("");
                    setHideLockedQuests(false);
                    setHideCompletedQuests(false);
                    setPinnedOnly(false);
                    setKappaOnly(false);
                    setModdedOnly(false);
                    setHasNoteOnly(false);
                  }}
                >
                  {t("progress.resetFilters")}
                </button>
              </div>
            )}
          </div>
        ) : (
          <div class="nqt-quest-cards-grid">
            {mapQuests.map((quest) => {
              const trader = questIndex.traderById.get(quest.traderId);
              const color = questIndex.traderColorById.get(quest.traderId) ?? "#64748b";
              const status = getQuestStatus(quest.questId, statusMaps);
              const progress = getObjectiveProgressSummary(
                quest,
                statusMaps,
                questIndex.flattenedObjectivesByQuestId.get(quest.questId)
              );
              const mapObjs = (
                questIndex.flattenedObjectivesByQuestId.get(quest.questId) ?? []
              ).filter(
                ({ node, isLeaf }) => isLeaf && objectiveMatchesMap(node.map, normalizedSelected)
              );
              const isPinned = pinnedQuestIds.has(quest.questId);

              return (
                <div
                  key={quest.questId}
                  role="button"
                  tabIndex={0}
                  class="nqt-map-quest-card"
                  style={{ borderLeftColor: color }}
                  onClick={() => appStore.openQuestDrawer(quest.questId)}
                  onKeyDown={(e) => {
                    if (e.key === "Enter" || e.key === " ") {
                      e.preventDefault();
                      appStore.openQuestDrawer(quest.questId);
                    }
                  }}
                >
                  <div class="nqt-quest-row-top">
                    <span class="nqt-quest-row-title">{getQuestDisplayTitle(quest)}</span>
                    <div class="nqt-tag-row">
                      <PinQuestButton questId={quest.questId} pinned={isPinned} compact />
                      <QuestStatusBadge status={status} compact />
                    </div>
                  </div>
                  <div class="nqt-quest-row-meta">
                    <span style={{ color }}>{trader?.name ?? quest.traderId}</span>
                    {quest.minLevel !== null && (
                      <span class="nqt-mono nqt-text-muted">
                        {t("common.levelPlus", { level: quest.minLevel })}
                      </span>
                    )}
                    {questIndex.kappaRequiredIds.has(quest.questId) && (
                      <span class="nqt-tag nqt-tag-kappa">{t("common.kappa")}</span>
                    )}
                    {quest.isModded && (
                      <span class="nqt-tag nqt-tag-modded">{t("common.modded")}</span>
                    )}
                    {questNotes[quest.questId] && (
                      <span class="nqt-tag nqt-tag-note" title={questNotes[quest.questId]}>
                        {t("notes.badge")}
                      </span>
                    )}
                    <EventCategoryBadge event={quest.event} compact />
                  </div>
                  {mapObjs.length > 0 && (
                    <ul class="nqt-map-quest-objs">
                      {mapObjs.slice(0, 3).map(({ node }) => (
                        <li key={node.objectiveId}>
                          {node.conditionText || formatObjectiveTypeLabel(node.questType, locale)}
                        </li>
                      ))}
                      {mapObjs.length > 3 && (
                        <li class="nqt-text-muted">
                          {t("common.moreCount", { count: mapObjs.length - 3 })}
                        </li>
                      )}
                    </ul>
                  )}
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
            })}
          </div>
        )}
      </section>
    </div>
  );
}
