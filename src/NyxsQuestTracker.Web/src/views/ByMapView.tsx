import type { JSX } from "preact";
import { useMemo, useState } from "preact/hooks";
import { GlobalPinnedLootPanel } from "../components/GlobalPinnedLootPanel";
import {
  EventCategoryBadge,
  formatHourPad,
  PinQuestButton,
  QuestStatusBadge,
  RaidConstraintsPills,
  RepeatableCategoryBadge,
} from "../components/StatusViews";
import {
  evaluateRaidLoadout,
  type LoadoutCheckStatus,
  type RaidLoadoutEvaluation,
} from "../domain/liveLoadout";
import { formatUnlockCountdown } from "../domain/progressionIntel";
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
import {
  buildRaidPrepSummary,
  objectiveMatchesMap,
  type RaidPrepConstraintKind,
  rankRecommendedRaidMaps,
} from "../domain/raidPrep";
import { formatNumber } from "../i18n";
import { formatObjectiveTypeLabel } from "../i18n/labels";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, useAppStore } from "../state/store";
import type {
  QuestBoardMetaMapDto,
  QuestBranchDto,
  RequiredItemInventoryStackDto,
} from "../types/api";
import { ObjectiveProgressState, QuestStatus } from "../types/api";

interface ByMapViewProps {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  inventoryStacks: readonly RequiredItemInventoryStackDto[];
  selectedMapId: string | null;
}

const FIND_EXTRACT_TYPES = new Set([
  "finditem",
  "collectitem",
  "handoveritem",
  "itemhandover",
  "itemdelivery",
]);

const LOADOUT_CHECK_STATUS_ORDER: Record<LoadoutCheckStatus, number> = {
  forbidden_equipped: 0,
  missing: 1,
  partial: 2,
  pack_from_stash: 3,
  ready: 4,
};

export function ByMapView({
  questIndex,
  statusMaps,
  inventoryStacks,
  selectedMapId,
}: ByMapViewProps): JSX.Element {
  const { locale, t } = useTranslation();
  const state = useAppStore();
  const pinnedQuestIds = state.pinnedQuestIds;
  const repeatableQuests = state.repeatableQuests;

  const [showSynthetic, setShowSynthetic] = useState(false);
  const [includeAvailableInPrep, setIncludeAvailableInPrep] = useState(false);
  const [pinnedOnly, setPinnedOnly] = useState(false);
  const [prepExpanded, setPrepExpanded] = useState(true);
  const [hideCompletedQuests, setHideCompletedQuests] = useState(true);

  const normalizedSelected =
    normalizeMapBucketId(selectedMapId) ??
    questIndex.maps.find((m) => !m.isSynthetic)?.mapId ??
    questIndex.maps[0]?.mapId ??
    "bigmap";

  const recommendedMaps = useMemo(
    () =>
      rankRecommendedRaidMaps(questIndex, statusMaps, {
        pinnedQuestIds,
        repeatableQuests,
        includeAvailable: includeAvailableInPrep,
      })
        .filter((m) => m.score > 0 || m.activeQuestCount > 0 || m.availableQuestCount > 0)
        .slice(0, 4),
    [questIndex, statusMaps, pinnedQuestIds, repeatableQuests, includeAvailableInPrep]
  );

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
          status !== QuestStatus.Success && live?.state !== ObjectiveProgressState.Complete;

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

  const raidPrep = useMemo(() => {
    if (!isRaidMap) return null;
    return buildRaidPrepSummary(normalizedSelected, questIndex, statusMaps, inventoryStacks, {
      includeAvailable: includeAvailableInPrep,
      pinnedOnly,
      pinnedQuestIds,
      repeatableQuests,
    });
  }, [
    isRaidMap,
    normalizedSelected,
    questIndex,
    statusMaps,
    inventoryStacks,
    includeAvailableInPrep,
    pinnedOnly,
    pinnedQuestIds,
    repeatableQuests,
  ]);

  const loadoutEval: RaidLoadoutEvaluation | null = useMemo(() => {
    if (!isRaidMap) return null;
    return evaluateRaidLoadout(
      normalizedSelected,
      questIndex,
      statusMaps,
      inventoryStacks,
      state.loadout,
      {
        includeAvailable: includeAvailableInPrep,
        pinnedOnly,
        pinnedQuestIds,
        repeatableQuests,
      }
    );
  }, [
    isRaidMap,
    normalizedSelected,
    questIndex,
    statusMaps,
    inventoryStacks,
    state.loadout,
    includeAvailableInPrep,
    pinnedOnly,
    pinnedQuestIds,
    repeatableQuests,
  ]);

  const sortedLoadoutChecks = useMemo(() => {
    if (!loadoutEval) return [];
    return [...loadoutEval.checks].sort(
      (a, b) =>
        LOADOUT_CHECK_STATUS_ORDER[a.status] - LOADOUT_CHECK_STATUS_ORDER[b.status] ||
        a.questTitle.localeCompare(b.questTitle) ||
        a.label.localeCompare(b.label)
    );
  }, [loadoutEval]);

  // Also collect map-scoped FIR loot items (non-quest-inventory) for Loot / Acquire In Raid
  const firLootItems = useMemo(() => {
    if (!isRaidMap) return [];
    const mapItems = new Map<
      string,
      {
        key: string;
        label: string;
        totalNeeded: number;
        quests: Array<{ questId: string; title: string }>;
      }
    >();

    for (const quest of questIndex.allQuests) {
      const status = getQuestStatus(quest.questId, statusMaps);
      const included =
        isQuestActiveStatus(status) || (includeAvailableInPrep && isQuestAvailableStatus(status));
      if (!included) continue;
      if (pinnedOnly && !pinnedQuestIds.has(quest.questId)) continue;

      const flat =
        questIndex.flattenedObjectivesByQuestId.get(quest.questId) ??
        flattenObjectives(quest.objectives);
      for (const { node } of flat) {
        if (!objectiveMatchesMap(node.map, normalizedSelected)) continue;
        const live = statusMaps.objectiveById.get(node.objectiveId);
        if (live?.state === ObjectiveProgressState.Complete) continue;
        const qType = (node.questType ?? "").trim().toLowerCase();
        if (!FIND_EXTRACT_TYPES.has(qType)) continue;

        for (const req of node.requiredItems ?? []) {
          if (!req.foundInRaid || req.isQuestItem === true) continue;
          const label =
            req.targetItemLabels?.filter(Boolean).join(" / ") || req.targetItemTpls.join(" / ");
          if (!label) continue;
          const key = label.toLowerCase();
          const needed = Math.max(1, req.quantity || 1);
          const existing = mapItems.get(key) ?? {
            key,
            label,
            totalNeeded: 0,
            quests: [],
          };
          existing.totalNeeded += needed;
          if (!existing.quests.some((q) => q.questId === quest.questId)) {
            existing.quests.push({
              questId: quest.questId,
              title: getQuestDisplayTitle(quest),
            });
          }
          mapItems.set(key, existing);
        }
      }
    }

    return Array.from(mapItems.values()).sort((a, b) => a.label.localeCompare(b.label));
  }, [
    isRaidMap,
    questIndex,
    statusMaps,
    normalizedSelected,
    includeAvailableInPrep,
    pinnedOnly,
    pinnedQuestIds,
  ]);

  const mapQuests = useMemo(() => {
    const result: QuestBranchDto[] = [];
    for (const quest of questIndex.allQuests) {
      const status = getQuestStatus(quest.questId, statusMaps);
      if (hideCompletedQuests && status === QuestStatus.Success) continue;
      if (pinnedOnly && !pinnedQuestIds.has(quest.questId)) continue;

      const flat = questIndex.flattenedObjectivesByQuestId.get(quest.questId) ?? [];
      const hasMatch = flat.some(({ node }) => objectiveMatchesMap(node.map, normalizedSelected));
      if (hasMatch) {
        result.push(quest);
      }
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
    return result;
  }, [questIndex, normalizedSelected, statusMaps, hideCompletedQuests, pinnedOnly, pinnedQuestIds]);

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

  const constraintKindLabel = (kind: RaidPrepConstraintKind) => {
    switch (kind) {
      case "Weapon":
        return t("maps.constraintWeapon");
      case "Key":
        return t("maps.constraintKey");
      case "Equipment":
        return t("maps.constraintEquipment");
      default:
        return t("maps.constraintSpecial");
    }
  };

  const overallLoadoutBadge = (status: RaidLoadoutEvaluation["overallStatus"]) => {
    switch (status) {
      case "ready":
        return { label: t("loadout.overallReady"), cssClass: "is-ready" };
      case "attention":
        return { label: t("loadout.overallPack"), cssClass: "is-pack" };
      case "missing":
        return { label: t("loadout.overallMissing"), cssClass: "is-missing" };
      case "forbidden":
        return { label: t("loadout.overallForbidden"), cssClass: "is-forbidden" };
      case "unavailable":
        return { label: t("loadout.overallUnavailable"), cssClass: "is-unavailable" };
    }
  };

  const checkStatusBadge = (status: LoadoutCheckStatus) => {
    switch (status) {
      case "ready":
        return { label: t("loadout.statusReady"), cssClass: "is-ready" };
      case "pack_from_stash":
        return { label: t("loadout.statusPackFromStash"), cssClass: "is-pack" };
      case "partial":
        return { label: t("loadout.statusPartial"), cssClass: "is-partial" };
      case "missing":
        return { label: t("loadout.statusMissing"), cssClass: "is-missing" };
      case "forbidden_equipped":
        return { label: t("loadout.statusForbidden"), cssClass: "is-forbidden" };
    }
  };

  const activeMapName = activeMapMeta?.name ?? normalizedSelected;
  const totalLootCount = (raidPrep?.questItemsToExtract.length ?? 0) + firLootItems.length;
  const hasPrepObjectives = Boolean(
    raidPrep &&
      (raidPrep.bringIntoRaid.length > 0 ||
        raidPrep.loadoutRequirements.length > 0 ||
        totalLootCount > 0 ||
        raidPrep.actionChecklist.length > 0)
  );
  const hasSynergyOrConflict = Boolean(
    raidPrep &&
      (raidPrep.synergyClusters.length > 0 ||
        raidPrep.loadoutConflicts.length > 0 ||
        raidPrep.daytimeWindows.length > 0 ||
        raidPrep.hasTimeWindowConflict)
  );

  return (
    <div class="nqt-maps-view">
      {/* Recommended Next Raid Strip */}
      {recommendedMaps.length > 0 && (
        <section class="nqt-rec-strip" aria-label={t("maps.recommendedTitle")}>
          <div class="nqt-rec-strip-label">{t("maps.recommendedTitle")}</div>
          <div class="nqt-rec-chips">
            {recommendedMaps.map((rec, idx) => {
              const isSelected = rec.mapId === normalizedSelected;
              return (
                <button
                  key={rec.mapId}
                  type="button"
                  class={`nqt-rec-chip ${isSelected ? "is-active" : ""}`}
                  onClick={() => appStore.selectMap(rec.mapId)}
                >
                  <span class="nqt-rec-rank nqt-mono">#{idx + 1}</span>
                  <span class="nqt-rec-name">{rec.mapName}</span>
                  <span class="nqt-rec-meta nqt-mono">
                    {rec.activeObjectiveCount > 0 && (
                      <span class="nqt-badge-active">
                        {t("maps.recObjectives", { count: rec.activeObjectiveCount })}
                      </span>
                    )}
                    {rec.pinnedQuestCount > 0 && (
                      <span class="nqt-gold-text">
                        {t("pin.countBadge", { count: rec.pinnedQuestCount })}
                      </span>
                    )}
                    {rec.kappaQuestCount > 0 && (
                      <span class="nqt-tag nqt-tag-kappa is-compact">
                        {rec.kappaQuestCount} {t("common.kappaShort")}
                      </span>
                    )}
                    {rec.synergyCount > 0 && (
                      <span class="nqt-ok-text">
                        {t("maps.recSynergies", { count: rec.synergyCount })}
                      </span>
                    )}
                    {rec.hasConflict && <span class="nqt-warn-text">{t("maps.recConflict")}</span>}
                  </span>
                </button>
              );
            })}
          </div>
        </section>
      )}

      {/* Global Pinned Loot Goals (Hideout + Quests) */}
      <GlobalPinnedLootPanel
        questIndex={questIndex}
        statusMaps={statusMaps}
        inventoryStacks={inventoryStacks}
        hideoutProgress={state.hideoutProgress}
      />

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

      {/* Collapsible Raid Prep Summary */}
      {isRaidMap && (
        <section class="nqt-raidprep-panel">
          <div class="nqt-raidprep-head">
            <button
              type="button"
              class="nqt-raidprep-toggle"
              onClick={() => setPrepExpanded((v) => !v)}
              aria-expanded={prepExpanded}
            >
              <span>{prepExpanded ? "▾" : "▸"}</span>
              <strong>{t("maps.raidPrepTitle", { map: activeMapName })}</strong>
              {raidPrep && (
                <span class="nqt-mono nqt-text-muted">
                  {includeAvailableInPrep
                    ? t("maps.raidPrepCountActiveAvail", { count: raidPrep.questCount })
                    : t("maps.raidPrepCountActive", { count: raidPrep.questCount })}
                </span>
              )}
            </button>
            <div class="nqt-filter-toggles">
              <label class="nqt-toggle-chip">
                <input
                  type="checkbox"
                  checked={pinnedOnly}
                  onChange={(e) => setPinnedOnly(e.currentTarget.checked)}
                />
                <span>{t("pin.pinnedOnly")}</span>
              </label>
              {pinnedQuestIds.size > 0 && (
                <button
                  type="button"
                  class="nqt-btn nqt-btn-xs"
                  onClick={() => appStore.clearPinnedQuests()}
                >
                  {t("pin.clearPins", { count: pinnedQuestIds.size })}
                </button>
              )}
              <label class="nqt-toggle-chip">
                <input
                  type="checkbox"
                  checked={includeAvailableInPrep}
                  onChange={(e) => setIncludeAvailableInPrep(e.currentTarget.checked)}
                />
                <span>{t("maps.includeAvailable")}</span>
              </label>
            </div>
          </div>

          {prepExpanded && (
            <div class="nqt-raidprep-body">
              {!loadoutEval?.hasLoadoutData && !hasPrepObjectives ? (
                <p class="nqt-text-muted">
                  {t("maps.noIncomplete", { map: activeMapName })}
                  {!includeAvailableInPrep && t("maps.noIncompleteHint")}
                </p>
              ) : (
                <div class="nqt-raidprep-grid">
                  {/* Pre-Raid Loadout Checker ("Am I Dressed Right?") */}
                  {loadoutEval && (
                    <div class="nqt-prep-card nqt-prep-card-wide nqt-loadout-checker">
                      <div class="nqt-loadout-head">
                        <h3 class="nqt-prep-card-title">{t("loadout.title")}</h3>
                        {(() => {
                          const badge = overallLoadoutBadge(loadoutEval.overallStatus);
                          return (
                            <span class={`nqt-loadout-overall-pill ${badge.cssClass}`}>
                              {badge.label}
                            </span>
                          );
                        })()}
                      </div>

                      {!loadoutEval.hasLoadoutData ? (
                        <p class="nqt-text-muted nqt-text-sm">{t("loadout.unavailableHint")}</p>
                      ) : (
                        <>
                          <div class="nqt-loadout-equipped-strip">
                            <span class="nqt-loadout-strip-label">
                              {t("loadout.equippedTitle")}
                            </span>
                            {loadoutEval.equippedWeapons.length === 0 &&
                            loadoutEval.equippedGear.length === 0 ? (
                              <span class="nqt-text-muted nqt-text-xs">
                                {t("loadout.noneEquipped")}
                              </span>
                            ) : (
                              <div class="nqt-tag-row">
                                {loadoutEval.equippedWeapons.map((w) => {
                                  const modTitle =
                                    w.attachedMods.length > 0
                                      ? w.attachedMods.map((m) => m.label).join(", ")
                                      : undefined;
                                  return (
                                    <span
                                      key={w.slotId || w.templateId}
                                      class="nqt-tag nqt-loadout-weapon-chip"
                                      title={modTitle}
                                    >
                                      <span>{w.label}</span>
                                      {w.attachedMods.length > 0 && (
                                        <span class="nqt-loadout-mod-count nqt-mono">
                                          {t("loadout.modCount", {
                                            count: formatNumber(w.attachedMods.length, locale),
                                          })}
                                        </span>
                                      )}
                                    </span>
                                  );
                                })}
                                {loadoutEval.equippedGear.map((g, idx) => (
                                  <span
                                    key={`${g.slotId ?? "gear"}-${g.templateId}-${idx}`}
                                    class="nqt-tag"
                                    title={g.slotId ?? undefined}
                                  >
                                    {g.label}
                                  </span>
                                ))}
                              </div>
                            )}
                          </div>

                          {sortedLoadoutChecks.length === 0 ? (
                            <p class="nqt-text-muted nqt-text-sm">{t("loadout.noChecks")}</p>
                          ) : (
                            <div class="nqt-loadout-checks">
                              {sortedLoadoutChecks.map((check) => {
                                const badge = checkStatusBadge(check.status);
                                const canOpenQuest = questIndex.questById.has(check.questId);
                                const isCountCheck =
                                  check.kind === "bring_item" || check.kind === "quest_item";

                                return (
                                  <div
                                    key={check.id}
                                    class={`nqt-loadout-check-row is-${check.status}`}
                                  >
                                    <span class={`nqt-loadout-status-badge ${badge.cssClass}`}>
                                      {badge.label}
                                    </span>

                                    <div class="nqt-loadout-check-body">
                                      <div class="nqt-loadout-check-top">
                                        {canOpenQuest ? (
                                          <button
                                            type="button"
                                            class="nqt-link-btn"
                                            onClick={() => appStore.openQuestDrawer(check.questId)}
                                          >
                                            <strong>{check.questTitle}</strong>
                                          </button>
                                        ) : (
                                          <strong>{check.questTitle}</strong>
                                        )}
                                        <span class="nqt-text-muted nqt-text-xs">
                                          {check.traderName}
                                        </span>
                                        <span class="nqt-loadout-check-label">{check.label}</span>
                                      </div>

                                      <div class="nqt-loadout-check-meta">
                                        <span class="nqt-text-secondary nqt-text-xs">
                                          {check.detail}
                                        </span>

                                        {isCountCheck && typeof check.neededCount === "number" && (
                                          <div class="nqt-tag-row nqt-mono">
                                            <span class="nqt-tag">
                                              {t("loadout.packedCount", {
                                                packed: formatNumber(
                                                  check.packedCount ?? 0,
                                                  locale
                                                ),
                                                needed: formatNumber(check.neededCount, locale),
                                              })}
                                            </span>
                                            {(check.inSecuredContainerCount ?? 0) > 0 && (
                                              <span class="nqt-tag nqt-tag-synergy">
                                                {t("loadout.securedCount", {
                                                  count: formatNumber(
                                                    check.inSecuredContainerCount ?? 0,
                                                    locale
                                                  ),
                                                })}
                                              </span>
                                            )}
                                            {(check.inStashCount ?? 0) > 0 && (
                                              <span class="nqt-tag">
                                                {t("loadout.inStashCount", {
                                                  count: formatNumber(
                                                    check.inStashCount ?? 0,
                                                    locale
                                                  ),
                                                })}
                                              </span>
                                            )}
                                            {(check.inQuestStashCount ?? 0) > 0 && (
                                              <span class="nqt-tag">
                                                {t("loadout.inQuestStashCount", {
                                                  count: formatNumber(
                                                    check.inQuestStashCount ?? 0,
                                                    locale
                                                  ),
                                                })}
                                              </span>
                                            )}
                                          </div>
                                        )}

                                        {(check.kind === "weapon_mod" ||
                                          check.kind === "equipment" ||
                                          check.kind === "weapon") && (
                                          <div class="nqt-tag-row">
                                            {check.matchedItems &&
                                              check.matchedItems.length > 0 && (
                                                <span class="nqt-tag nqt-tag-synergy">
                                                  {t("loadout.matchedLabel", {
                                                    items: check.matchedItems.join(" + "),
                                                  })}
                                                </span>
                                              )}
                                            {check.missingItems &&
                                              check.missingItems.length > 0 && (
                                                <span class="nqt-tag nqt-tag-timegate">
                                                  {t("loadout.missingLabel", {
                                                    items: check.missingItems.join(", "),
                                                  })}
                                                </span>
                                              )}
                                          </div>
                                        )}

                                        {(check.kind === "forbidden_mod" ||
                                          check.kind === "forbidden_gear") &&
                                          check.offendingItems &&
                                          check.offendingItems.length > 0 && (
                                            <div class="nqt-tag-row">
                                              <span class="nqt-tag nqt-tag-forbidden">
                                                {t("loadout.unequipLabel", {
                                                  items: check.offendingItems.join(", "),
                                                })}
                                              </span>
                                            </div>
                                          )}
                                      </div>
                                    </div>
                                  </div>
                                );
                              })}
                            </div>
                          )}
                        </>
                      )}
                    </div>
                  )}

                  {/* Double-Dip Synergies & Loadout Conflicts */}
                  {raidPrep && hasPrepObjectives ? (
                    <>
                      {hasSynergyOrConflict && (
                        <div class="nqt-prep-card nqt-prep-card-wide nqt-synergy-card">
                          <h3 class="nqt-prep-card-title">{t("maps.synergiesTitle")}</h3>

                          {raidPrep.daytimeWindows.length > 0 && (
                            <div
                              class={`nqt-time-banner ${raidPrep.hasTimeWindowConflict ? "is-conflict" : ""}`}
                            >
                              <span>
                                {t("maps.timeWindowBanner", {
                                  windows: raidPrep.daytimeWindows
                                    .map((w) => `${formatHourPad(w.from)}–${formatHourPad(w.to)}`)
                                    .join(" · "),
                                })}
                              </span>
                              {raidPrep.hasTimeWindowConflict && (
                                <span class="nqt-warn-text nqt-mono">
                                  {t("maps.timeWindowConflictBanner")}
                                </span>
                              )}
                            </div>
                          )}

                          {raidPrep.loadoutConflicts.length > 0 && (
                            <div class="nqt-synergy-list">
                              {raidPrep.loadoutConflicts.map((conflict, idx) => (
                                <div key={`${conflict.kind}-${idx}`} class="nqt-conflict-row">
                                  <span class="nqt-tag nqt-tag-derank">
                                    {t("maps.conflictBadge")}
                                  </span>
                                  <span>{conflict.summary}</span>
                                </div>
                              ))}
                            </div>
                          )}

                          {raidPrep.synergyClusters.length > 0 && (
                            <div class="nqt-synergy-list">
                              {raidPrep.synergyClusters.map((cluster) => (
                                <div key={cluster.id} class="nqt-synergy-row">
                                  <span class="nqt-tag nqt-tag-synergy">
                                    {t("maps.synergyBadge")}
                                  </span>
                                  <strong>{cluster.summary}</strong>
                                  <span class="nqt-text-muted nqt-text-xs">
                                    {cluster.questTitles.join(" · ")}
                                  </span>
                                </div>
                              ))}
                            </div>
                          )}
                        </div>
                      )}

                      {/* Bring Into Raid (Plantables / Markers) */}
                      <div class="nqt-prep-card">
                        <h3 class="nqt-prep-card-title">
                          {t("maps.bringIntoRaid", { count: raidPrep.bringIntoRaid.length })}
                        </h3>
                        {raidPrep.bringIntoRaid.length === 0 ? (
                          <p class="nqt-text-muted nqt-text-sm">{t("maps.noBringItems")}</p>
                        ) : (
                          <ul class="nqt-prep-list">
                            {raidPrep.bringIntoRaid.map((item) => (
                              <li key={item.key} class="nqt-prep-item">
                                <div class="nqt-prep-item-top">
                                  <span class="nqt-prep-item-label">
                                    <strong class="nqt-mono">
                                      {formatNumber(item.totalNeeded, locale)}×
                                    </strong>{" "}
                                    {item.label}
                                    {item.isSpecialItem && (
                                      <span class="nqt-tag nqt-tag-event is-event">
                                        {t("event.special")}
                                      </span>
                                    )}
                                  </span>
                                  {item.tpl && (
                                    <span
                                      class={`nqt-mono nqt-text-xs ${item.inStashCount >= item.totalNeeded ? "nqt-ok-text" : "nqt-warn-text"}`}
                                    >
                                      {t("maps.stashCount", {
                                        count: formatNumber(item.inStashCount, locale),
                                      })}
                                    </span>
                                  )}
                                </div>
                                <div class="nqt-prep-item-quests">
                                  {item.quests.map((q) => (
                                    <button
                                      key={q.questId}
                                      type="button"
                                      class="nqt-link-chip"
                                      onClick={() => appStore.openQuestDrawer(q.questId)}
                                    >
                                      {q.title} ({formatNumber(q.count, locale)}×)
                                    </button>
                                  ))}
                                </div>
                              </li>
                            ))}
                          </ul>
                        )}
                      </div>

                      {/* Required Gear & Weapons */}
                      <div class="nqt-prep-card">
                        <h3 class="nqt-prep-card-title">
                          {t("maps.requiredGear", { count: raidPrep.loadoutRequirements.length })}
                        </h3>
                        {raidPrep.loadoutRequirements.length === 0 ? (
                          <p class="nqt-text-muted nqt-text-sm">{t("maps.noRequiredGear")}</p>
                        ) : (
                          <ul class="nqt-prep-list">
                            {raidPrep.loadoutRequirements.map((req, idx) => (
                              <li key={`${req.kind}-${idx}`} class="nqt-prep-item">
                                <div class="nqt-prep-item-top">
                                  <span class="nqt-prep-item-label">
                                    <span class="nqt-tag">{constraintKindLabel(req.kind)}</span>{" "}
                                    <span>{req.summary}</span>
                                  </span>
                                </div>
                                <div class="nqt-prep-item-quests">
                                  {req.quests.map((q) => (
                                    <button
                                      key={q.questId}
                                      type="button"
                                      class="nqt-link-chip"
                                      onClick={() => appStore.openQuestDrawer(q.questId)}
                                    >
                                      {q.title}
                                    </button>
                                  ))}
                                </div>
                              </li>
                            ))}
                          </ul>
                        )}
                      </div>

                      {/* Loot / Acquire In Raid */}
                      <div class="nqt-prep-card">
                        <h3 class="nqt-prep-card-title">
                          {t("maps.lootInRaid", { count: totalLootCount })}
                        </h3>
                        {totalLootCount === 0 ? (
                          <p class="nqt-text-muted nqt-text-sm">{t("maps.noLootItems")}</p>
                        ) : (
                          <ul class="nqt-prep-list">
                            {raidPrep.questItemsToExtract.map((item) => (
                              <li key={`qi-${item.key}`} class="nqt-prep-item">
                                <div class="nqt-prep-item-top">
                                  <span class="nqt-prep-item-label">
                                    <strong class="nqt-mono">
                                      {formatNumber(item.totalNeeded, locale)}×
                                    </strong>{" "}
                                    {item.label}{" "}
                                    <span class="nqt-tag nqt-tag-kappa">
                                      {t("maps.questItemTag")}
                                    </span>
                                  </span>
                                </div>
                                <div class="nqt-prep-item-quests">
                                  {item.quests.map((q) => (
                                    <button
                                      key={q.questId}
                                      type="button"
                                      class="nqt-link-chip"
                                      onClick={() => appStore.openQuestDrawer(q.questId)}
                                    >
                                      {q.title}
                                    </button>
                                  ))}
                                </div>
                              </li>
                            ))}
                            {firLootItems.map((item) => (
                              <li key={`fir-${item.key}`} class="nqt-prep-item">
                                <div class="nqt-prep-item-top">
                                  <span class="nqt-prep-item-label">
                                    <strong class="nqt-mono">
                                      {formatNumber(item.totalNeeded, locale)}×
                                    </strong>{" "}
                                    {item.label}{" "}
                                    <span class="nqt-fir-badge">{t("maps.firLootTag")}</span>
                                  </span>
                                </div>
                                <div class="nqt-prep-item-quests">
                                  {item.quests.map((q) => (
                                    <button
                                      key={q.questId}
                                      type="button"
                                      class="nqt-link-chip"
                                      onClick={() => appStore.openQuestDrawer(q.questId)}
                                    >
                                      {q.title}
                                    </button>
                                  ))}
                                </div>
                              </li>
                            ))}
                          </ul>
                        )}
                      </div>

                      {/* Action Checklist (includes Main + Daily/Weekly Operational Quests) */}
                      <div class="nqt-prep-card nqt-prep-card-wide">
                        <h3 class="nqt-prep-card-title">
                          {t("maps.actionChecklist", { count: raidPrep.actionChecklist.length })}
                        </h3>
                        {raidPrep.actionChecklist.length === 0 ? (
                          <p class="nqt-text-muted nqt-text-sm">{t("maps.noActionObjs")}</p>
                        ) : (
                          <div class="nqt-checklist-groups">
                            {raidPrep.actionChecklist.map((group) => {
                              const expiry = group.isRepeatable
                                ? formatUnlockCountdown(group.endTimeUnix)
                                : "";
                              return (
                                <div
                                  key={group.questId}
                                  class={`nqt-checklist-quest ${group.isRepeatable ? "is-repeatable" : ""}`}
                                >
                                  <div class="nqt-checklist-quest-head">
                                    {group.isRepeatable ? (
                                      <span class="nqt-trader-inline">
                                        <span
                                          class="nqt-trader-dot"
                                          style={{ backgroundColor: group.traderColor }}
                                        />
                                        <strong>{group.title}</strong>
                                      </span>
                                    ) : (
                                      <button
                                        type="button"
                                        class="nqt-link-btn"
                                        onClick={() => appStore.openQuestDrawer(group.questId)}
                                      >
                                        <span
                                          class="nqt-trader-dot"
                                          style={{ backgroundColor: group.traderColor }}
                                        />
                                        <strong>{group.title}</strong>
                                      </button>
                                    )}
                                    <span class="nqt-text-muted nqt-text-xs">
                                      {group.traderName}
                                    </span>
                                    {group.isRepeatable && (
                                      <RepeatableCategoryBadge
                                        category={group.repeatableCategory}
                                        compact
                                      />
                                    )}
                                    {expiry && (
                                      <span class="nqt-timegate-pill">
                                        {t("repeatable.expiresIn", { duration: expiry })}
                                      </span>
                                    )}
                                    <QuestStatusBadge status={group.status} compact />
                                    <span class="nqt-checklist-pin">
                                      <PinQuestButton
                                        questId={group.questId}
                                        pinned={pinnedQuestIds.has(group.questId)}
                                        compact
                                      />
                                    </span>
                                  </div>
                                  <ul class="nqt-checklist-objs">
                                    {group.objectives.map((obj) => (
                                      <li key={obj.objectiveId} class="nqt-checklist-obj">
                                        <span class="nqt-tag">
                                          {formatObjectiveTypeLabel(obj.questType, locale)}
                                        </span>
                                        <div class="nqt-checklist-obj-body">
                                          <span class="nqt-checklist-obj-text">{obj.text}</span>
                                          <div class="nqt-obj-tags">
                                            <RaidConstraintsPills
                                              constraints={obj.raidConstraints}
                                              daytimeFrom={obj.daytimeFrom}
                                              daytimeTo={obj.daytimeTo}
                                            />
                                          </div>
                                        </div>
                                        {obj.required > 1 && (
                                          <span class="nqt-mono nqt-text-muted">
                                            {formatNumber(obj.current, locale)}/
                                            {formatNumber(obj.required, locale)}
                                          </span>
                                        )}
                                      </li>
                                    ))}
                                  </ul>
                                </div>
                              );
                            })}
                          </div>
                        )}
                      </div>
                    </>
                  ) : (
                    <div class="nqt-prep-card nqt-prep-card-wide">
                      <p class="nqt-text-muted">
                        {t("maps.noIncomplete", { map: activeMapName })}
                        {!includeAvailableInPrep && t("maps.noIncompleteHint")}
                      </p>
                    </div>
                  )}
                </div>
              )}
            </div>
          )}
        </section>
      )}

      {/* Map Quests List */}
      <section class="nqt-map-quests-section">
        <div class="nqt-section-bar">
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
          <label class="nqt-toggle-chip">
            <input
              type="checkbox"
              checked={hideCompletedQuests}
              onChange={(e) => setHideCompletedQuests(e.currentTarget.checked)}
            />
            <span>{t("maps.hideCompleted")}</span>
          </label>
        </div>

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
      </section>
    </div>
  );
}
