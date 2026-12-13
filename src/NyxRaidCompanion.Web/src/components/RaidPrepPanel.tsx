import type { JSX } from "preact";
import { useMemo } from "preact/hooks";
import {
  evaluateRaidLoadout,
  type LoadoutCheckStatus,
  type RaidLoadoutEvaluation,
} from "../domain/liveLoadout";
import {
  buildChoiceForkMap,
  collectQuestDerankRisks,
  formatUnlockCountdown,
  getChoiceComparisonForQuest,
} from "../domain/progressionIntel";
import {
  type BuiltQuestIndex,
  extractMapIdsFromRef,
  flattenObjectives,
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
  type RaidPrepExfilRequirement,
} from "../domain/raidPrep";
import { evaluateTraderOffersForTpls } from "../domain/traderOffers";
import { formatNumber } from "../i18n";
import { formatObjectiveTypeLabel } from "../i18n/labels";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, useAppStore } from "../state/store";
import type { RequiredItemInventoryStackDto } from "../types/api";
import { ObjectiveProgressState, QuestStatus } from "../types/api";
import {
  ChoiceForkBadge,
  DerankRiskBadge,
  formatHourPad,
  PinQuestButton,
  QuestStatusBadge,
  RaidConstraintsPills,
  RepeatableCategoryBadge,
} from "./StatusViews";
import { TraderOffersBadge } from "./TraderOffersBadge";

export interface RaidPrepPanelProps {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  inventoryStacks: readonly RequiredItemInventoryStackDto[];
  selectedMapId: string | null;
  includeAvailable: boolean;
  onIncludeAvailableChange: (includeAvailable: boolean) => void;
  pinnedOnly: boolean;
  onPinnedOnlyChange: (pinnedOnly: boolean) => void;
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

export function RaidPrepPanel({
  questIndex,
  statusMaps,
  inventoryStacks,
  selectedMapId,
  includeAvailable,
  onIncludeAvailableChange,
  pinnedOnly,
  onPinnedOnlyChange,
}: RaidPrepPanelProps): JSX.Element | null {
  const { locale, t } = useTranslation();
  const state = useAppStore();
  const pinnedQuestIds = state.pinnedQuestIds;
  const repeatableQuests = state.repeatableQuests;

  const choiceForkMap = useMemo(
    () => buildChoiceForkMap(questIndex, statusMaps, state.traderStatusById),
    [questIndex, statusMaps, state.traderStatusById]
  );

  const raidMaps = useMemo(
    () => questIndex.maps.filter((m) => !m.isSynthetic && !isNonRaidMapId(m.mapId)),
    [questIndex.maps]
  );

  const rawNormalized = normalizeMapBucketId(selectedMapId);
  const activeRaidMap =
    (rawNormalized
      ? raidMaps.find((m) => m.mapId.toLowerCase() === rawNormalized.toLowerCase())
      : null) ??
    raidMaps[0] ??
    null;

  const normalizedSelected = activeRaidMap?.mapId ?? "";

  const mapObjectiveCounts = useMemo(() => {
    const counts = new Map<
      string,
      {
        activeObj: number;
        availableObj: number;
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
          pinnedQuests: new Set(),
          repeatableQuests: new Set(),
        };
        counts.set(mid, bucket);
      }
      return bucket;
    };

    for (const m of raidMaps) {
      ensureBucket(m.mapId);
    }

    for (const quest of questIndex.allQuests) {
      const status = getQuestStatus(quest.questId, statusMaps);
      const isActive = isQuestActiveStatus(status);
      const isAvail = isQuestAvailableStatus(status);
      if (!isActive && !isAvail) continue;

      const isPinned = pinnedQuestIds.has(quest.questId);
      const completedSet = statusMaps.completedConditionIdsByQuestId.get(quest.questId);
      const flat =
        questIndex.flattenedObjectivesByQuestId.get(quest.questId) ??
        flattenObjectives(quest.objectives);

      for (const { node, isLeaf } of flat) {
        if (!isLeaf && !node.requiredItems?.length) continue;
        const mapIds = extractMapIdsFromRef(node.map);
        if (mapIds.length === 0) continue;

        const live = statusMaps.objectiveById.get(node.objectiveId);
        const objIncomplete =
          status !== QuestStatus.Success &&
          live?.state !== ObjectiveProgressState.Complete &&
          !(node.conditionId && completedSet?.has(node.conditionId));
        if (!objIncomplete) continue;

        for (const mid of mapIds) {
          if (isNonRaidMapId(mid)) continue;
          const bucket = ensureBucket(mid);
          if (isActive) bucket.activeObj++;
          else if (isAvail) bucket.availableObj++;
          if (isPinned) {
            bucket.pinnedQuests.add(quest.questId);
          }
        }
      }
    }

    for (const rq of repeatableQuests) {
      if (!isQuestActiveStatus(rq.status) && !isQuestAvailableStatus(rq.status)) continue;
      const isPinned = pinnedQuestIds.has(rq.questId);
      for (const obj of rq.objectives) {
        if (obj.state === ObjectiveProgressState.Complete) continue;
        for (const mid of extractMapIdsFromRef(obj.map)) {
          if (isNonRaidMapId(mid)) continue;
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
  }, [raidMaps, questIndex, statusMaps, pinnedQuestIds, repeatableQuests]);

  const raidPrep = useMemo(() => {
    if (!normalizedSelected) return null;
    return buildRaidPrepSummary(normalizedSelected, questIndex, statusMaps, inventoryStacks, {
      includeAvailable,
      pinnedOnly,
      pinnedQuestIds,
      repeatableQuests,
      ownedKeys: state.ownedKeys,
    });
  }, [
    normalizedSelected,
    questIndex,
    statusMaps,
    inventoryStacks,
    includeAvailable,
    pinnedOnly,
    pinnedQuestIds,
    repeatableQuests,
    state.ownedKeys,
  ]);

  const loadoutEval: RaidLoadoutEvaluation | null = useMemo(() => {
    if (!normalizedSelected) return null;
    return evaluateRaidLoadout(
      normalizedSelected,
      questIndex,
      statusMaps,
      inventoryStacks,
      state.loadout,
      {
        includeAvailable,
        pinnedOnly,
        pinnedQuestIds,
        repeatableQuests,
      }
    );
  }, [
    normalizedSelected,
    questIndex,
    statusMaps,
    inventoryStacks,
    state.loadout,
    includeAvailable,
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

  const firLootItems = useMemo(() => {
    if (!normalizedSelected) return [];
    const mapItems = new Map<
      string,
      {
        key: string;
        label: string;
        totalNeeded: number;
        quests: Array<{ questId: string; title: string; isRepeatable?: boolean }>;
      }
    >();

    for (const quest of questIndex.allQuests) {
      const status = getQuestStatus(quest.questId, statusMaps);
      const included =
        isQuestActiveStatus(status) || (includeAvailable && isQuestAvailableStatus(status));
      if (!included) continue;
      if (pinnedOnly && !pinnedQuestIds.has(quest.questId)) continue;

      const completedSet = statusMaps.completedConditionIdsByQuestId.get(quest.questId);
      const flat =
        questIndex.flattenedObjectivesByQuestId.get(quest.questId) ??
        flattenObjectives(quest.objectives);
      for (const { node } of flat) {
        if (!objectiveMatchesMap(node.map, normalizedSelected)) continue;
        const live = statusMaps.objectiveById.get(node.objectiveId);
        if (
          live?.state === ObjectiveProgressState.Complete ||
          (node.conditionId && completedSet?.has(node.conditionId))
        ) {
          continue;
        }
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

    for (const rq of repeatableQuests) {
      const included =
        isQuestActiveStatus(rq.status) || (includeAvailable && isQuestAvailableStatus(rq.status));
      if (!included) continue;
      if (pinnedOnly && !pinnedQuestIds.has(rq.questId)) continue;

      for (const obj of rq.objectives) {
        if (!objectiveMatchesMap(obj.map, normalizedSelected)) continue;
        if (obj.state === ObjectiveProgressState.Complete) continue;
        const qType = (obj.conditionType ?? "").trim().toLowerCase();
        if (!FIND_EXTRACT_TYPES.has(qType)) continue;

        for (const req of obj.requiredItems ?? []) {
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
          if (!existing.quests.some((q) => q.questId === rq.questId)) {
            existing.quests.push({
              questId: rq.questId,
              title: rq.title,
              isRepeatable: true,
            });
          }
          mapItems.set(key, existing);
        }
      }
    }

    return Array.from(mapItems.values()).sort((a, b) => a.label.localeCompare(b.label));
  }, [
    normalizedSelected,
    questIndex,
    statusMaps,
    includeAvailable,
    pinnedOnly,
    pinnedQuestIds,
    repeatableQuests,
  ]);

  if (!activeRaidMap || !normalizedSelected) {
    return null;
  }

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

  const activeMapName = activeRaidMap.name ?? normalizedSelected;
  const totalLootCount = (raidPrep?.questItemsToExtract.length ?? 0) + firLootItems.length;
  const hasPrepObjectives = Boolean(
    raidPrep &&
      (raidPrep.bringIntoRaid.length > 0 ||
        raidPrep.requiredKeys.length > 0 ||
        raidPrep.loadoutRequirements.length > 0 ||
        raidPrep.exfilRequirements.length > 0 ||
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
    <section class="nrc-raidprep-panel">
      {/* Compact Raid Map Selector Strip */}
      <div
        class="nrc-raidprep-map-strip"
        role="group"
        aria-label={t("dashboard.raidPrepMapStripAria")}
      >
        {raidMaps.map((m) => {
          const c = mapObjectiveCounts.get(m.mapId) ?? {
            activeObj: 0,
            availableObj: 0,
            pinnedQuests: new Set<string>(),
            repeatableQuests: new Set<string>(),
          };
          const isActive = m.mapId === normalizedSelected;
          const isDimmed = c.activeObj === 0 && c.availableObj === 0;
          const pinnedCount = c.pinnedQuests.size;
          const repCount = c.repeatableQuests.size;

          return (
            <button
              key={m.mapId}
              type="button"
              class={`nrc-raidprep-map-pill ${isActive ? "is-active" : ""} ${isDimmed ? "is-dimmed" : ""}`}
              aria-pressed={isActive}
              onClick={() => appStore.selectMap(m.mapId)}
            >
              <span class="nrc-raidprep-map-name">{m.name}</span>
              <span class="nrc-raidprep-map-badges nrc-mono">
                {c.activeObj > 0 && (
                  <span class="nrc-badge-active">
                    {t("maps.activeBadge", { count: c.activeObj })}
                  </span>
                )}
                {c.availableObj > 0 && (
                  <span class="nrc-badge-avail">
                    {t("maps.availBadge", { count: c.availableObj })}
                  </span>
                )}
                {pinnedCount > 0 && (
                  <span class="nrc-map-pin-pill">
                    {t("pin.countBadge", { count: pinnedCount })}
                  </span>
                )}
                {repCount > 0 && (
                  <span class="nrc-badge-rep">
                    {t("repeatable.countBadge", { count: repCount })}
                  </span>
                )}
              </span>
            </button>
          );
        })}
      </div>

      {/* Raid Prep Header (always expanded) */}
      <div class="nrc-raidprep-head">
        <div class="nrc-raidprep-title">
          <strong>{t("maps.raidPrepTitle", { map: activeMapName })}</strong>
          {raidPrep && (
            <span class="nrc-mono nrc-text-muted">
              {includeAvailable
                ? t("maps.raidPrepCountActiveAvail", { count: raidPrep.questCount })
                : t("maps.raidPrepCountActive", { count: raidPrep.questCount })}
            </span>
          )}
        </div>

        <div class="nrc-filter-toggles">
          <label class="nrc-toggle-chip">
            <input
              type="checkbox"
              checked={pinnedOnly}
              onChange={(e) => onPinnedOnlyChange(e.currentTarget.checked)}
            />
            <span>{t("pin.pinnedOnly")}</span>
          </label>
          {pinnedQuestIds.size > 0 && (
            <button
              type="button"
              class="nrc-btn nrc-btn-xs"
              onClick={() => appStore.clearPinnedQuests()}
            >
              {t("pin.clearPins", { count: pinnedQuestIds.size })}
            </button>
          )}
          <label class="nrc-toggle-chip">
            <input
              type="checkbox"
              checked={includeAvailable}
              onChange={(e) => onIncludeAvailableChange(e.currentTarget.checked)}
            />
            <span>{t("maps.includeAvailable")}</span>
          </label>
        </div>
      </div>

      <div class="nrc-raidprep-body">
        {!loadoutEval?.hasLoadoutData && !hasPrepObjectives ? (
          <p class="nrc-text-muted">
            {t("maps.noIncomplete", { map: activeMapName })}
            {!includeAvailable && t("maps.noIncompleteHint")}
          </p>
        ) : (
          <div class="nrc-raidprep-grid">
            {/* Pre-Raid Loadout Checker */}
            {loadoutEval && (
              <div class="nrc-prep-card nrc-prep-card-wide nrc-loadout-checker">
                <div class="nrc-loadout-head">
                  <h3 class="nrc-prep-card-title">{t("loadout.title")}</h3>
                  {(() => {
                    const badge = overallLoadoutBadge(loadoutEval.overallStatus);
                    return (
                      <span class={`nrc-loadout-overall-pill ${badge.cssClass}`}>
                        {badge.label}
                      </span>
                    );
                  })()}
                </div>

                {!loadoutEval.hasLoadoutData ? (
                  <p class="nrc-text-muted nrc-text-sm">{t("loadout.unavailableHint")}</p>
                ) : (
                  <>
                    <div class="nrc-loadout-equipped-strip">
                      <span class="nrc-loadout-strip-label">{t("loadout.equippedTitle")}</span>
                      {loadoutEval.equippedWeapons.length === 0 &&
                      loadoutEval.equippedGear.length === 0 ? (
                        <span class="nrc-text-muted nrc-text-xs">{t("loadout.noneEquipped")}</span>
                      ) : (
                        <div class="nrc-tag-row">
                          {loadoutEval.equippedWeapons.map((w) => {
                            const modTitle =
                              w.attachedMods.length > 0
                                ? w.attachedMods.map((m) => m.label).join(", ")
                                : undefined;
                            return (
                              <span
                                key={w.slotId || w.templateId}
                                class="nrc-tag nrc-loadout-weapon-chip"
                                title={modTitle}
                              >
                                <span>{w.label}</span>
                                {w.attachedMods.length > 0 && (
                                  <span class="nrc-loadout-mod-count nrc-mono">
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
                              class="nrc-tag"
                              title={g.slotId ?? undefined}
                            >
                              {g.label}
                            </span>
                          ))}
                        </div>
                      )}
                    </div>

                    {sortedLoadoutChecks.length === 0 ? (
                      <p class="nrc-text-muted nrc-text-sm">{t("loadout.noChecks")}</p>
                    ) : (
                      <div class="nrc-loadout-checks">
                        {sortedLoadoutChecks.map((check) => {
                          const badge = checkStatusBadge(check.status);
                          const canOpenQuest = questIndex.questById.has(check.questId);
                          const isCountCheck =
                            check.kind === "bring_item" ||
                            check.kind === "quest_item" ||
                            check.kind === "exfil_fee";

                          return (
                            <div key={check.id} class={`nrc-loadout-check-row is-${check.status}`}>
                              <span class={`nrc-loadout-status-badge ${badge.cssClass}`}>
                                {badge.label}
                              </span>

                              <div class="nrc-loadout-check-body">
                                <div class="nrc-loadout-check-top">
                                  {canOpenQuest ? (
                                    <button
                                      type="button"
                                      class="nrc-link-btn"
                                      onClick={() => appStore.openQuestDrawer(check.questId)}
                                    >
                                      <strong>{check.questTitle}</strong>
                                    </button>
                                  ) : (
                                    <strong>{check.questTitle}</strong>
                                  )}
                                  <span class="nrc-text-muted nrc-text-xs">{check.traderName}</span>
                                  {check.kind === "exfil_fee" && (
                                    <span class="nrc-tag nrc-tag-vex" title={t("tooltip.vex")}>
                                      {t("raidPrep.vexFeeTag")}
                                    </span>
                                  )}
                                  <span class="nrc-loadout-check-label">{check.label}</span>
                                </div>

                                <div class="nrc-loadout-check-meta">
                                  <span class="nrc-text-secondary nrc-text-xs">{check.detail}</span>

                                  {isCountCheck && typeof check.neededCount === "number" && (
                                    <div class="nrc-tag-row nrc-mono">
                                      <span class="nrc-tag">
                                        {t("loadout.packedCount", {
                                          packed: formatNumber(check.packedCount ?? 0, locale),
                                          needed: formatNumber(check.neededCount, locale),
                                        })}
                                      </span>
                                      {(check.inSecuredContainerCount ?? 0) > 0 && (
                                        <span class="nrc-tag nrc-tag-synergy">
                                          {t("loadout.securedCount", {
                                            count: formatNumber(
                                              check.inSecuredContainerCount ?? 0,
                                              locale
                                            ),
                                          })}
                                        </span>
                                      )}
                                      {(check.inStashCount ?? 0) > 0 && (
                                        <span class="nrc-tag">
                                          {t("loadout.inStashCount", {
                                            count: formatNumber(check.inStashCount ?? 0, locale),
                                          })}
                                        </span>
                                      )}
                                      {(check.inQuestStashCount ?? 0) > 0 && (
                                        <span class="nrc-tag">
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
                                    <div class="nrc-tag-row">
                                      {check.matchedItems && check.matchedItems.length > 0 && (
                                        <span class="nrc-tag nrc-tag-synergy">
                                          {t("loadout.matchedLabel", {
                                            items: check.matchedItems.join(" + "),
                                          })}
                                        </span>
                                      )}
                                      {check.missingItems && check.missingItems.length > 0 && (
                                        <span class="nrc-tag nrc-tag-timegate">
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
                                      <div class="nrc-tag-row">
                                        <span class="nrc-tag nrc-tag-forbidden">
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
                  <div class="nrc-prep-card nrc-prep-card-wide nrc-synergy-card">
                    <h3 class="nrc-prep-card-title">{t("maps.synergiesTitle")}</h3>

                    {raidPrep.daytimeWindows.length > 0 && (
                      <div
                        class={`nrc-time-banner ${raidPrep.hasTimeWindowConflict ? "is-conflict" : ""}`}
                      >
                        <span>
                          {t("maps.timeWindowBanner", {
                            windows: raidPrep.daytimeWindows
                              .map((w) => `${formatHourPad(w.from)}–${formatHourPad(w.to)}`)
                              .join(" · "),
                          })}
                        </span>
                        {raidPrep.hasTimeWindowConflict && (
                          <span class="nrc-warn-text nrc-mono">
                            {t("maps.timeWindowConflictBanner")}
                          </span>
                        )}
                      </div>
                    )}

                    {raidPrep.loadoutConflicts.length > 0 && (
                      <div class="nrc-synergy-list">
                        {raidPrep.loadoutConflicts.map((conflict, idx) => (
                          <div key={`${conflict.kind}-${idx}`} class="nrc-conflict-row">
                            <span class="nrc-tag nrc-tag-derank">{t("maps.conflictBadge")}</span>
                            <span>{conflict.summary}</span>
                          </div>
                        ))}
                      </div>
                    )}

                    {raidPrep.synergyClusters.length > 0 && (
                      <div class="nrc-synergy-list">
                        {raidPrep.synergyClusters.map((cluster) => (
                          <div key={cluster.id} class="nrc-synergy-row">
                            <span class="nrc-tag nrc-tag-synergy">{t("maps.synergyBadge")}</span>
                            <strong>{cluster.summary}</strong>
                            <span class="nrc-text-muted nrc-text-xs">
                              {cluster.questTitles.join(" · ")}
                            </span>
                          </div>
                        ))}
                      </div>
                    )}
                  </div>
                )}

                {/* Bring Into Raid */}
                <div class="nrc-prep-card">
                  <h3 class="nrc-prep-card-title">
                    {t("maps.bringIntoRaid", { count: raidPrep.bringIntoRaid.length })}
                  </h3>
                  {raidPrep.bringIntoRaid.length === 0 ? (
                    <p class="nrc-text-muted nrc-text-sm">{t("maps.noBringItems")}</p>
                  ) : (
                    <ul class="nrc-prep-list">
                      {raidPrep.bringIntoRaid.map((item) => {
                        const itemOffers =
                          !item.isExfilFee && item.tpl
                            ? evaluateTraderOffersForTpls([item.tpl], {
                                traderOffers: state.meta?.traderOffers,
                                questIndex,
                                statusMaps,
                                traderStatusById: state.traderStatusById,
                                inventoryStacks,
                                localeCode: locale,
                              })
                            : [];
                        return (
                          <li key={item.key} class="nrc-prep-item">
                            <div class="nrc-prep-item-top">
                              <span class="nrc-prep-item-label">
                                <strong class="nrc-mono">
                                  {formatNumber(item.totalNeeded, locale)}×
                                </strong>{" "}
                                {item.label}
                                {item.isExfilFee && (
                                  <span class="nrc-tag nrc-tag-vex" title={t("tooltip.vex")}>
                                    {item.exfilNames && item.exfilNames.length > 0
                                      ? t("raidPrep.vexFeeWithNames", {
                                          exfils: item.exfilNames.join(", "),
                                        })
                                      : item.note || t("raidPrep.vexFeeTag")}
                                  </span>
                                )}
                                {item.isSpecialItem && (
                                  <span class="nrc-tag nrc-tag-event is-event">
                                    {t("event.special")}
                                  </span>
                                )}
                              </span>
                              {item.tpl && (
                                <span
                                  class={`nrc-mono nrc-text-xs ${item.inStashCount >= item.totalNeeded ? "nrc-ok-text" : "nrc-warn-text"}`}
                                >
                                  {t("maps.stashCount", {
                                    count: formatNumber(item.inStashCount, locale),
                                  })}
                                </span>
                              )}
                            </div>
                            <div class="nrc-prep-item-quests">
                              {item.quests.map((q) => {
                                const canOpen = questIndex.questById.has(q.questId);
                                return canOpen ? (
                                  <button
                                    key={q.questId}
                                    type="button"
                                    class="nrc-link-chip"
                                    onClick={() => appStore.openQuestDrawer(q.questId)}
                                  >
                                    {q.title} ({formatNumber(q.count, locale)}×)
                                  </button>
                                ) : (
                                  <span key={q.questId} class="nrc-tag">
                                    {q.title} ({formatNumber(q.count, locale)}×)
                                  </span>
                                );
                              })}
                            </div>
                            {itemOffers.length > 0 && (
                              <div class="nrc-prep-item-offers">
                                <TraderOffersBadge offers={itemOffers} compact />
                              </div>
                            )}
                          </li>
                        );
                      })}
                    </ul>
                  )}
                </div>

                {/* Keys to Bring */}
                <div class="nrc-prep-card">
                  <h3 class="nrc-prep-card-title">
                    {t("keys.title", { count: raidPrep.requiredKeys.length })}
                  </h3>
                  {raidPrep.requiredKeys.length === 0 ? (
                    <p class="nrc-text-muted nrc-text-sm">{t("keys.none")}</p>
                  ) : (
                    <ul class="nrc-prep-list nrc-keys-list">
                      {raidPrep.requiredKeys.map((req) => {
                        const keyOffers =
                          req.status === "missing"
                            ? evaluateTraderOffersForTpls([req.templateId], {
                                traderOffers: state.meta?.traderOffers,
                                questIndex,
                                statusMaps,
                                traderStatusById: state.traderStatusById,
                                inventoryStacks,
                                localeCode: locale,
                              })
                            : [];
                        const statusPill =
                          req.status === "ready_in_pouch"
                            ? { className: "is-pouch", text: t("keys.statusInPouch") }
                            : req.status === "in_stash"
                              ? {
                                  className: "is-stash",
                                  text: t("keys.statusInStash", {
                                    count: formatNumber(req.inStashCount, locale),
                                  }),
                                }
                              : { className: "is-missing", text: t("keys.statusMissing") };

                        return (
                          <li key={req.templateId} class="nrc-prep-item">
                            <div class="nrc-prep-item-top">
                              <span class="nrc-prep-item-label">
                                <span>{req.label}</span>
                                {req.room && (
                                  <span class="nrc-text-muted nrc-text-xs"> · {req.room}</span>
                                )}
                                {req.optional && <span class="nrc-tag">{t("keys.optional")}</span>}
                              </span>
                              <div class="nrc-tag-row">
                                {req.remainingUses !== null && req.maxUses !== null && (
                                  <span class="nrc-mono nrc-text-xs nrc-text-muted">
                                    {t("keys.usesRemaining", {
                                      remaining: formatNumber(req.remainingUses, locale),
                                      max: formatNumber(req.maxUses, locale),
                                    })}
                                  </span>
                                )}
                                <span
                                  class={`nrc-tag nrc-key-status-badge ${statusPill.className}`}
                                >
                                  {statusPill.text}
                                </span>
                              </div>
                            </div>
                            <div class="nrc-prep-item-quests">
                              {req.quests.map((q) =>
                                questIndex.questById.has(q.questId) ? (
                                  <button
                                    key={q.questId}
                                    type="button"
                                    class="nrc-link-chip"
                                    onClick={() => appStore.openQuestDrawer(q.questId)}
                                  >
                                    {q.title}
                                  </button>
                                ) : (
                                  <span key={q.questId} class="nrc-tag">
                                    {q.title}
                                  </span>
                                )
                              )}
                            </div>
                            {keyOffers.length > 0 && (
                              <div class="nrc-prep-item-offers">
                                <TraderOffersBadge offers={keyOffers} compact />
                              </div>
                            )}
                          </li>
                        );
                      })}
                    </ul>
                  )}
                </div>

                {/* Required Gear & Weapons */}
                <div class="nrc-prep-card">
                  <h3 class="nrc-prep-card-title">
                    {t("maps.requiredGear", { count: raidPrep.loadoutRequirements.length })}
                  </h3>
                  {raidPrep.loadoutRequirements.length === 0 ? (
                    <p class="nrc-text-muted nrc-text-sm">{t("maps.noRequiredGear")}</p>
                  ) : (
                    <ul class="nrc-prep-list">
                      {raidPrep.loadoutRequirements.map((req, idx) => (
                        <li key={`${req.kind}-${idx}`} class="nrc-prep-item">
                          <div class="nrc-prep-item-top">
                            <span class="nrc-prep-item-label">
                              <span class="nrc-tag">{constraintKindLabel(req.kind)}</span>{" "}
                              <span>{req.summary}</span>
                            </span>
                          </div>
                          <div class="nrc-prep-item-quests">
                            {req.quests.map((q) => {
                              const canOpen = questIndex.questById.has(q.questId);
                              return canOpen ? (
                                <button
                                  key={q.questId}
                                  type="button"
                                  class="nrc-link-chip"
                                  onClick={() => appStore.openQuestDrawer(q.questId)}
                                >
                                  {q.title}
                                </button>
                              ) : (
                                <span key={q.questId} class="nrc-tag">
                                  {q.title}
                                </span>
                              );
                            })}
                          </div>
                        </li>
                      ))}
                    </ul>
                  )}
                </div>

                {/* Loot / Acquire In Raid */}
                <div class="nrc-prep-card">
                  <h3 class="nrc-prep-card-title">
                    {t("maps.lootInRaid", { count: totalLootCount })}
                  </h3>
                  {totalLootCount === 0 ? (
                    <p class="nrc-text-muted nrc-text-sm">{t("maps.noLootItems")}</p>
                  ) : (
                    <ul class="nrc-prep-list">
                      {raidPrep.questItemsToExtract.map((item) => (
                        <li key={`qi-${item.key}`} class="nrc-prep-item">
                          <div class="nrc-prep-item-top">
                            <span class="nrc-prep-item-label">
                              <strong class="nrc-mono">
                                {formatNumber(item.totalNeeded, locale)}×
                              </strong>{" "}
                              {item.label}{" "}
                              <span class="nrc-tag nrc-tag-kappa">{t("maps.questItemTag")}</span>
                            </span>
                          </div>
                          <div class="nrc-prep-item-quests">
                            {item.quests.map((q) => {
                              const canOpen = questIndex.questById.has(q.questId);
                              return canOpen ? (
                                <button
                                  key={q.questId}
                                  type="button"
                                  class="nrc-link-chip"
                                  onClick={() => appStore.openQuestDrawer(q.questId)}
                                >
                                  {q.title}
                                </button>
                              ) : (
                                <span key={q.questId} class="nrc-tag">
                                  {q.title}
                                </span>
                              );
                            })}
                          </div>
                        </li>
                      ))}
                      {firLootItems.map((item) => (
                        <li key={`fir-${item.key}`} class="nrc-prep-item">
                          <div class="nrc-prep-item-top">
                            <span class="nrc-prep-item-label">
                              <strong class="nrc-mono">
                                {formatNumber(item.totalNeeded, locale)}×
                              </strong>{" "}
                              {item.label}{" "}
                              <span class="nrc-fir-badge" title={t("tooltip.fir")}>
                                {t("maps.firLootTag")}
                              </span>
                            </span>
                          </div>
                          <div class="nrc-prep-item-quests">
                            {item.quests.map((q) =>
                              q.isRepeatable || !questIndex.questById.has(q.questId) ? (
                                <span key={q.questId} class="nrc-tag">
                                  {q.title}
                                </span>
                              ) : (
                                <button
                                  key={q.questId}
                                  type="button"
                                  class="nrc-link-chip"
                                  onClick={() => appStore.openQuestDrawer(q.questId)}
                                >
                                  {q.title}
                                </button>
                              )
                            )}
                          </div>
                        </li>
                      ))}
                    </ul>
                  )}
                </div>

                {/* Required Exfils & Transits */}
                <div class="nrc-prep-card">
                  <h3 class="nrc-prep-card-title">
                    {t("raidPrep.requiredExfilsTitle", {
                      count: raidPrep.exfilRequirements.length,
                    })}
                  </h3>
                  {raidPrep.exfilRequirements.length === 0 ? (
                    <p class="nrc-text-muted nrc-text-sm">{t("raidPrep.noExfilRequirements")}</p>
                  ) : (
                    <ul class="nrc-prep-list">
                      {raidPrep.exfilRequirements.map((exfil: RaidPrepExfilRequirement) => {
                        const hasDistinctRawName =
                          Boolean(exfil.exitName) &&
                          exfil.exitName.trim().toLowerCase() !==
                            exfil.displayName.trim().toLowerCase();
                        const feeLabel =
                          exfil.requiredItemCount > 0 && exfil.requiredItemLabel
                            ? `${formatNumber(exfil.requiredItemCount, locale)} ${exfil.requiredItemLabel}`
                            : "";
                        const reqLower = (exfil.passageRequirement ?? "").trim().toLowerCase();
                        const slot = exfil.requiredSlot?.trim() || "";
                        let passageTag: string | null = null;
                        let passageClass = "";

                        if (reqLower === "empty" || (slot && reqLower === "requiredslot")) {
                          if (reqLower === "empty" && slot.toLowerCase() === "backpack") {
                            passageTag = t("raidPrep.noBackpack");
                          } else if (reqLower === "empty" && slot) {
                            passageTag = t("raidPrep.emptySlot", { slot });
                          } else if (reqLower === "empty") {
                            passageTag = t("raidPrep.badgeEmptySlot");
                          } else {
                            passageTag = t("raidPrep.requiredSlot", { slot });
                          }
                          passageClass = "is-slot";
                        } else if (slot) {
                          passageTag = t("raidPrep.requiredSlot", { slot });
                          passageClass = "is-slot";
                        } else if (reqLower === "scavcooperation") {
                          passageTag = t("raidPrep.badgeScavCoop");
                          passageClass = "is-coop";
                        } else if (reqLower === "train") {
                          passageTag = t("raidPrep.badgeTrain");
                          passageClass = "is-train";
                        } else if (reqLower === "timer") {
                          passageTag = t("raidPrep.badgeTimer");
                          passageClass = "is-timer";
                        } else if (reqLower === "worldevent") {
                          passageTag = t("raidPrep.badgeWorldEvent");
                          passageClass = "is-event";
                        } else if (
                          reqLower &&
                          reqLower !== "none" &&
                          reqLower !== "transferitem" &&
                          reqLower !== "transit"
                        ) {
                          passageTag = exfil.passageRequirement;
                        }

                        return (
                          <li key={exfil.key} class="nrc-prep-item">
                            <div class="nrc-prep-item-top">
                              <span class="nrc-prep-item-label nrc-exfil-item-label">
                                <strong>{exfil.displayName}</strong>
                                {hasDistinctRawName && (
                                  <span class="nrc-mono nrc-text-xs nrc-text-muted">
                                    ({exfil.exitName})
                                  </span>
                                )}
                              </span>
                              <span class="nrc-tag-row">
                                {exfil.isPaidVex && (
                                  <span class="nrc-tag nrc-tag-vex" title={t("tooltip.vex")}>
                                    {feeLabel
                                      ? t("raidPrep.badgePaidVexWithFee", { fee: feeLabel })
                                      : t("raidPrep.badgePaidVex")}
                                  </span>
                                )}
                                {exfil.isTransit && (
                                  <span class="nrc-tag nrc-tag-transit">
                                    {t("raidPrep.badgeTransit")}
                                  </span>
                                )}
                                {passageTag && (
                                  <span class={`nrc-tag nrc-tag-passage ${passageClass}`}>
                                    {passageTag}
                                  </span>
                                )}
                              </span>
                            </div>
                            {exfil.requirementTip && (
                              <p class="nrc-text-muted nrc-text-xs nrc-exfil-tip">
                                {exfil.requirementTip}
                              </p>
                            )}
                            {exfil.questIds.length > 0 && (
                              <div class="nrc-prep-item-quests">
                                {exfil.questIds.map((qid, qIdx) => {
                                  const title = exfil.questTitles[qIdx] ?? qid;
                                  return questIndex.questById.has(qid) ? (
                                    <button
                                      key={qid}
                                      type="button"
                                      class="nrc-link-chip"
                                      onClick={() => appStore.openQuestDrawer(qid)}
                                    >
                                      {title}
                                    </button>
                                  ) : (
                                    <span key={qid} class="nrc-tag">
                                      {title}
                                    </span>
                                  );
                                })}
                              </div>
                            )}
                          </li>
                        );
                      })}
                    </ul>
                  )}
                </div>

                {/* Action Checklist (Active + optional Available + Active/Available Repeatables) */}
                <div class="nrc-prep-card nrc-prep-card-wide">
                  <h3 class="nrc-prep-card-title">
                    {t("maps.actionChecklist", { count: raidPrep.actionChecklist.length })}
                  </h3>
                  {raidPrep.actionChecklist.length === 0 ? (
                    <p class="nrc-text-muted nrc-text-sm">{t("maps.noActionObjs")}</p>
                  ) : (
                    <div class="nrc-checklist-groups">
                      {raidPrep.actionChecklist.map((group) => {
                        const expiry = group.isRepeatable
                          ? formatUnlockCountdown(group.endTimeUnix)
                          : "";
                        const questObj = !group.isRepeatable
                          ? questIndex.questById.get(group.questId)
                          : undefined;
                        const fork = questObj
                          ? getChoiceComparisonForQuest(questObj.questId, choiceForkMap)
                          : null;
                        const derankRisks = questObj
                          ? collectQuestDerankRisks(
                              questObj,
                              questIndex,
                              state.traderStatusById,
                              fork
                            )
                          : [];
                        const hasWarnings = Boolean(fork || derankRisks.length > 0);
                        return (
                          <div
                            key={group.questId}
                            class={`nrc-checklist-quest ${group.isRepeatable ? "is-repeatable" : ""}`}
                          >
                            <div class="nrc-checklist-quest-head">
                              {group.isRepeatable ? (
                                <span class="nrc-trader-inline">
                                  <span
                                    class="nrc-trader-dot"
                                    style={{ backgroundColor: group.traderColor }}
                                  />
                                  <strong>{group.title}</strong>
                                </span>
                              ) : (
                                <button
                                  type="button"
                                  class="nrc-link-btn"
                                  onClick={() => appStore.openQuestDrawer(group.questId)}
                                >
                                  <span
                                    class="nrc-trader-dot"
                                    style={{ backgroundColor: group.traderColor }}
                                  />
                                  <strong>{group.title}</strong>
                                </button>
                              )}
                              <span class="nrc-text-muted nrc-text-xs">{group.traderName}</span>
                              {group.isRepeatable && (
                                <RepeatableCategoryBadge
                                  category={group.repeatableCategory}
                                  compact
                                />
                              )}
                              {expiry && (
                                <span class="nrc-timegate-pill">
                                  {t("repeatable.expiresIn", { duration: expiry })}
                                </span>
                              )}
                              <QuestStatusBadge status={group.status} compact />
                              <span class="nrc-checklist-pin">
                                <PinQuestButton
                                  questId={group.questId}
                                  pinned={pinnedQuestIds.has(group.questId)}
                                  compact
                                />
                              </span>
                            </div>
                            {hasWarnings && (
                              <div class="nrc-quest-warning-row">
                                <ChoiceForkBadge questId={group.questId} fork={fork} compact />
                                <DerankRiskBadge risks={derankRisks} compact />
                              </div>
                            )}
                            <ul class="nrc-checklist-objs">
                              {group.objectives.map((obj) => (
                                <li key={obj.objectiveId} class="nrc-checklist-obj">
                                  <span class="nrc-tag">
                                    {formatObjectiveTypeLabel(obj.questType, locale)}
                                  </span>
                                  <div class="nrc-checklist-obj-body">
                                    <span class="nrc-checklist-obj-text">{obj.text}</span>
                                    <div class="nrc-obj-tags">
                                      <RaidConstraintsPills
                                        constraints={obj.raidConstraints}
                                        daytimeFrom={obj.daytimeFrom}
                                        daytimeTo={obj.daytimeTo}
                                      />
                                    </div>
                                  </div>
                                  {obj.required > 1 && (
                                    <span class="nrc-mono nrc-text-muted">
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
              <div class="nrc-prep-card nrc-prep-card-wide">
                <p class="nrc-text-muted">
                  {t("maps.noIncomplete", { map: activeMapName })}
                  {!includeAvailable && t("maps.noIncompleteHint")}
                </p>
              </div>
            )}
          </div>
        )}
      </div>
    </section>
  );
}
