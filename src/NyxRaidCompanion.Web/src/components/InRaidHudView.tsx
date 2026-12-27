import type { JSX } from "preact";
import { useMemo } from "preact/hooks";
import {
  buildGlobalPinnedLootList,
  buildUnlockedHideoutLootList,
  isHideoutNextStageAvailable,
} from "../domain/hideoutIntel";
import {
  buildItemAllocations,
  formatItemGroupTitle,
  isCurrencyTemplateId,
} from "../domain/itemAllocation";
import { analyzeTaskInventory, buildItemLabelsByTpl } from "../domain/liveLoadout";
import { buildLowercaseRecordMap } from "../domain/lookup";
import { buildRaidPrepSummary, extractActiveStoryMapItems } from "../domain/raidPrep";
import {
  buildSquadKeyCoverage,
  buildSquadMapSummary,
  filterSquadMembers,
} from "../domain/squadIntel";
import {
  type BuiltTaskIndex,
  type LiveStatusMaps,
  normalizeMapBucketId,
} from "../domain/taskIndex";
import { formatNumber, translateWithFallback as tr } from "../i18n";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, useAppStore } from "../state/store";
import type {
  HideoutProgressResponseDto,
  MapExfilDto,
  RequiredItemInventoryStackDto,
} from "../types/api";
import { getSeverityCssClass, getSeverityLabel } from "../views/story/storyHelpers";
import { IconAlert, IconClose } from "./Icons";
import { formatTaskInventoryActionLabel } from "./LiveAlertsBar";
import { FirBadge } from "./StatusViews";
import { TarkovClockPill } from "./TarkovClockPill";

interface InRaidHudViewProps {
  taskIndex: BuiltTaskIndex;
  statusMaps: LiveStatusMaps;
  inventoryStacks: readonly RequiredItemInventoryStackDto[];
  hideoutProgress: HideoutProgressResponseDto | null;
}

interface LootWatchItem {
  key: string;
  label: string;
  need: number;
  have: number;
  fir: boolean;
  sourceTag: string;
  iconUrl: string | null;
}

function formatExfilBadge(
  ex: MapExfilDto,
  locale: string,
  t: ReturnType<typeof useTranslation>["t"]
) {
  const req = (ex.passageRequirement ?? "").trim().toLowerCase();
  if (ex.isTransit) {
    return { cls: "nrc-tag-transit", label: t("raidPrep.badgeTransit") };
  }
  if (req === "transferitem") {
    const label =
      ex.requiredItemCount && ex.requiredItemCount > 0
        ? t("raidPrep.badgePaidVexWithFee", {
            fee: `₽${formatNumber(ex.requiredItemCount, locale)}`,
          })
        : t("raidPrep.badgePaidVex");
    return { cls: "nrc-tag-vex", label };
  }
  if (req === "scavcooperation") {
    return { cls: "nrc-tag-passage is-coop", label: t("raidPrep.badgeScavCoop") };
  }
  if (req === "emptyslot") {
    return { cls: "nrc-tag-passage is-slot", label: t("raidPrep.noBackpack") };
  }
  if (req === "train") {
    return { cls: "nrc-tag-passage is-train", label: t("raidPrep.badgeTrain") };
  }
  if (req === "worldevent") {
    return { cls: "nrc-tag-passage is-event", label: t("raidPrep.badgeWorldEvent") };
  }
  return null;
}

export function InRaidHudView({
  taskIndex,
  statusMaps,
  inventoryStacks,
  hideoutProgress,
}: InRaidHudViewProps): JSX.Element {
  const { locale, t } = useTranslation();
  const state = useAppStore();
  const isScavRaid = (state.inRaid ? state.inRaidCharacter : state.raidPrepMode) === "scav";
  const normalizedMapId =
    normalizeMapBucketId(state.inRaidLocation) ??
    normalizeMapBucketId(state.route.map) ??
    taskIndex.maps.find((m) => !m.isSynthetic)?.mapId ??
    "";
  const activeMap = normalizedMapId ? (taskIndex.mapById.get(normalizedMapId) ?? null) : null;
  const activeMapName =
    activeMap?.name ?? (normalizedMapId || tr(t, "inRaid.modeTitle", "In Raid"));

  const handbookByLowerTpl = useMemo(
    () => buildLowercaseRecordMap(state.meta?.itemHandbook),
    [state.meta?.itemHandbook]
  );

  const itemLabels = useMemo(
    () =>
      buildItemLabelsByTpl(taskIndex, {
        hideoutProgress,
        repeatableTasks: state.repeatableTasks,
        loadout: state.loadout,
      }),
    [taskIndex, hideoutProgress, state.repeatableTasks, state.loadout]
  );

  const raidPrep = useMemo(() => {
    if (!normalizedMapId || isScavRaid) return null;
    return buildRaidPrepSummary(normalizedMapId, taskIndex, statusMaps, inventoryStacks, {
      includeAvailable: false,
      repeatableTasks: state.repeatableTasks,
      ownedKeys: state.ownedKeys,
      mapExfils: activeMap?.exfils ?? null,
      loadout: state.loadout,
      cashBalances: state.cashBalances,
      localeCode: locale,
    });
  }, [
    normalizedMapId,
    isScavRaid,
    taskIndex,
    statusMaps,
    inventoryStacks,
    state.repeatableTasks,
    state.ownedKeys,
    activeMap?.exfils,
    state.loadout,
    state.cashBalances,
    locale,
  ]);

  const taskInventory = useMemo(() => {
    if (isScavRaid || !state.loadout) return null;
    return analyzeTaskInventory(state.loadout, taskIndex, statusMaps, state.repeatableTasks);
  }, [isScavRaid, state.loadout, taskIndex, statusMaps, state.repeatableTasks]);

  const mapStory = useMemo(() => {
    if (isScavRaid || !normalizedMapId || !state.storyIndex || !state.storyStatus) {
      return { steps: [], hazards: [] };
    }
    return extractActiveStoryMapItems(state.storyIndex, state.storyStatus, normalizedMapId);
  }, [isScavRaid, normalizedMapId, state.storyIndex, state.storyStatus]);

  const inRaidSquad = useMemo(() => {
    if (isScavRaid || !state.squadProgress) return null;
    // When actively in a Fika raid, FikaMatchBridge's live roster is authoritative
    // (a Solo Fika raid has squadmates: [], so never leak out-of-raid manual selections).
    if (state.inRaid && state.fikaRaid !== null) {
      return state.fikaRaid.squadmates.length > 0
        ? filterSquadMembers(
            state.squadProgress,
            state.fikaRaid.squadmates.map((m) => m.profileId)
          )
        : null;
    }
    const selfLower = state.selectedProfileId.trim().toLowerCase();
    const validIds = state.squadProfileIds.filter((id) => id.trim().toLowerCase() !== selfLower);
    return validIds.length > 0 ? filterSquadMembers(state.squadProgress, validIds) : null;
  }, [
    isScavRaid,
    state.squadProgress,
    state.inRaid,
    state.fikaRaid,
    state.squadProfileIds,
    state.selectedProfileId,
  ]);

  const myMapTaskIds = useMemo(
    () => new Set((raidPrep?.actionChecklist ?? []).map((g) => g.taskId)),
    [raidPrep?.actionChecklist]
  );

  const inRaidSquadSummary = useMemo(
    () =>
      buildSquadMapSummary(inRaidSquad, myMapTaskIds, normalizedMapId, {
        activeOnly: true,
      }),
    [inRaidSquad, myMapTaskIds, normalizedMapId]
  );

  const inRaidSquadKeyCoverage = useMemo(() => {
    const myKeyTpls = new Set((raidPrep?.requiredKeys ?? []).map((k) => k.templateId));
    return buildSquadKeyCoverage(inRaidSquad, normalizedMapId, myKeyTpls, {
      activeOnly: true,
      inRaid: true,
      taskIndex,
    });
  }, [inRaidSquad, normalizedMapId, raidPrep?.requiredKeys, taskIndex]);

  const squadUniqueTasksOnMap = useMemo(
    () =>
      normalizedMapId ? (inRaidSquadSummary.uniqueTasksByMapId.get(normalizedMapId) ?? []) : [],
    [inRaidSquadSummary, normalizedMapId]
  );

  const squadCoveredKeys = useMemo(() => {
    if (!raidPrep?.requiredKeys || raidPrep.requiredKeys.length === 0) return [];
    const covered: Array<{ label: string; coveredBy: string[] }> = [];
    for (const req of raidPrep.requiredKeys) {
      if (req.status === "ready_in_pouch" || req.status === "ready_carried") continue;
      const cov = inRaidSquadKeyCoverage.byTplLower.get(req.templateId.trim().toLowerCase());
      if (cov && cov.coveredInPouchBy.length > 0) {
        covered.push({ label: req.label, coveredBy: cov.coveredInPouchBy });
      }
    }
    return covered;
  }, [raidPrep?.requiredKeys, inRaidSquadKeyCoverage]);

  const { lootWatchlist, isUnlockedHideoutFallback } = useMemo(() => {
    const byKey = new Map<string, LootWatchItem>();
    let usingHideoutFallback = false;

    if (isScavRaid) {
      const areas = hideoutProgress?.areas ?? [];
      const visibleHideout = hideoutProgress
        ? {
            ...hideoutProgress,
            areas: areas.filter((a) => isHideoutNextStageAvailable(a, areas)),
          }
        : null;
      const alloc = buildItemAllocations(taskIndex, statusMaps, inventoryStacks, visibleHideout, {
        repeatableTasks: state.repeatableTasks,
        nextHideoutStageOnly: true,
        includeStory: true,
        storyIndex: state.storyIndex,
        storyStatus: state.storyStatus,
      });
      for (const group of alloc.itemGroups) {
        if (group.shortageTotal <= 0) continue;
        const tplLower = (group.targetItemTpls[0] ?? "").trim().toLowerCase();
        if (isCurrencyTemplateId(tplLower)) continue;
        const activeCommitments = group.commitments.filter((c) => {
          if (c.shortage <= 0) return false;
          if (c.source === "hideout") return true;
          if (c.source === "story") return c.foundInRaid;
          if (c.source === "task") return c.tier === "active" && c.foundInRaid;
          return false;
        });
        if (activeCommitments.length === 0) continue;
        const activeNeed = activeCommitments.reduce((sum, c) => sum + c.shortage, 0);
        if (activeNeed <= 0) continue;
        const firTaskNeeded = activeCommitments.some(
          (c) => c.foundInRaid && (c.source === "task" || c.source === "story")
        );
        const hasFirCommitment = activeCommitments.some((c) => c.foundInRaid);
        const displayLabel = formatItemGroupTitle(group, locale);
        const dedupeKey = `alloc:${displayLabel.toLowerCase()}:${firTaskNeeded ? "q" : "h"}:${hasFirCommitment ? "fir" : "any"}`;
        const existing = byKey.get(dedupeKey);
        if (existing) {
          existing.need += activeNeed;
        } else {
          byKey.set(dedupeKey, {
            key: dedupeKey,
            label: displayLabel,
            need: activeNeed,
            have: group.inStashTotal,
            fir: hasFirCommitment,
            sourceTag: firTaskNeeded
              ? t("dashboard.sourceQuestsShort")
              : t("dashboard.sourceHideoutShort"),
            iconUrl: handbookByLowerTpl.get(tplLower)?.iconUrl ?? null,
          });
        }
      }
    } else {
      for (const item of raidPrep?.taskItemsToExtract ?? []) {
        const key = item.key.trim().toLowerCase() || item.label.trim().toLowerCase();
        if (byKey.has(key)) continue;
        byKey.set(key, {
          key,
          label: item.label,
          need: item.totalNeeded,
          have: 0,
          fir: false,
          sourceTag: t("maps.questItemTag"),
          iconUrl: null,
        });
      }

      const pinnedItems = buildGlobalPinnedLootList(
        taskIndex,
        statusMaps,
        inventoryStacks,
        hideoutProgress,
        state.pinnedTaskIds,
        state.pinnedHideoutTargets,
        state.repeatableTasks,
        state.pinnedCraftIds,
        hideoutProgress
      );
      for (const item of pinnedItems) {
        if (item.shortage <= 0) continue;
        const tplLower = item.templateId.trim().toLowerCase();
        if (byKey.has(tplLower)) continue;
        byKey.set(tplLower, {
          key: tplLower,
          label: item.label,
          need: item.shortage,
          have: item.inStash,
          fir: item.requiresFoundInRaid,
          sourceTag: t("pin.pinned"),
          iconUrl: handbookByLowerTpl.get(tplLower)?.iconUrl ?? null,
        });
      }
    }

    const stashByTpl = new Map<string, number>();
    for (const s of inventoryStacks) {
      const k = s.templateId.trim().toLowerCase();
      stashByTpl.set(k, (stashByTpl.get(k) ?? 0) + s.count);
    }
    for (const rawTpl of state.pinnedItemTpls) {
      const tplLower = rawTpl.trim().toLowerCase();
      if (!tplLower || byKey.has(tplLower)) continue;
      byKey.set(tplLower, {
        key: tplLower,
        label: itemLabels.get(tplLower) ?? rawTpl,
        need: 1,
        have: stashByTpl.get(tplLower) ?? 0,
        fir: false,
        sourceTag: tr(t, "items.watch", "Watch"),
        iconUrl: handbookByLowerTpl.get(tplLower)?.iconUrl ?? null,
      });
    }

    // First-raid / unpinned PMC fallback: surface items needed for currently unlocked Hideout upgrades
    if (!isScavRaid && byKey.size === 0) {
      const unlockedHideout = buildUnlockedHideoutLootList(
        taskIndex,
        statusMaps,
        inventoryStacks,
        hideoutProgress
      );
      if (unlockedHideout.length > 0) {
        usingHideoutFallback = true;
        for (const item of unlockedHideout) {
          const stationTag =
            item.stationLabels.length > 1
              ? `${item.stationLabels[0]} +${item.stationLabels.length - 1}`
              : (item.stationLabels[0] ?? t("dashboard.sourceHideoutShort"));
          byKey.set(`hideout:${item.key}`, {
            key: `hideout:${item.key}`,
            label: item.label,
            need: item.need,
            have: item.have,
            fir: item.fir,
            sourceTag: stationTag,
            iconUrl: handbookByLowerTpl.get(item.key)?.iconUrl ?? null,
          });
        }
      }
    }

    return {
      lootWatchlist: Array.from(byKey.values()),
      isUnlockedHideoutFallback: usingHideoutFallback,
    };
  }, [
    isScavRaid,
    hideoutProgress,
    taskIndex,
    statusMaps,
    inventoryStacks,
    state.repeatableTasks,
    state.storyIndex,
    state.storyStatus,
    raidPrep?.taskItemsToExtract,
    state.pinnedTaskIds,
    state.pinnedHideoutTargets,
    state.pinnedCraftIds,
    state.pinnedItemTpls,
    handbookByLowerTpl,
    itemLabels,
    locale,
    t,
  ]);

  const bosses = (normalizedMapId ? state.meta?.mapBossSpawns?.[normalizedMapId] : null) ?? [];
  const rawExfils = activeMap?.exfils ?? [];
  const sortedExfils = useMemo(() => {
    const eligible = rawExfils.filter((ex) => {
      if (isScavRaid) {
        if (ex.eligibleForScav === false) return false;
        if (ex.eligibleForScav === true) return true;
        const req = (ex.passageRequirement ?? "").trim().toLowerCase();
        if (req === "transferitem" || req === "secrettransferitem") return false;
        if (/_(?:pmc|secret)_/i.test(ex.exitName)) return false;
        return true;
      }
      return ex.eligibleForPmc !== false;
    });
    const deduped: MapExfilDto[] = [];
    const seen = new Set<string>();
    for (const ex of eligible) {
      const labelKey = (ex.displayName || ex.exitName).trim().toLowerCase();
      const reqKey = (ex.passageRequirement ?? "none").trim().toLowerCase();
      const itemKey = (ex.requiredItemTpl ?? "").trim().toLowerCase();
      const transitTarget = ex.isTransit ? (ex.targetMapId ?? "").trim().toLowerCase() : "";
      const sig = `${labelKey}|${reqKey}|${itemKey}|${ex.isTransit ? 1 : 0}|${transitTarget}`;
      if (seen.has(sig)) continue;
      seen.add(sig);
      deduped.push(ex);
    }
    const score = (ex: MapExfilDto) => {
      if (ex.isTransit) return 2;
      const req = (ex.passageRequirement ?? "").trim().toLowerCase();
      return req && req !== "none" ? 0 : 1;
    };
    return deduped.sort((a, b) => score(a) - score(b));
  }, [rawExfils, isScavRaid]);

  const checkedKeys = state.inRaidCheckedKeys;
  const hasPouchRisk = Boolean(taskInventory && taskInventory.atRiskCount > 0);
  const loadoutConflicts = raidPrep?.loadoutConflicts ?? [];
  const hasHazards = hasPouchRisk || mapStory.hazards.length > 0 || loadoutConflicts.length > 0;

  return (
    <div class="nrc-inraid-hud" data-testid="in-raid-hud">
      <header class="nrc-inraid-hud-bar">
        <div class="nrc-inraid-hud-title">
          <span class="nrc-status-badge is-active">
            {tr(t, "inRaid.modeTitle", "In Raid")} ·{" "}
            {isScavRaid ? tr(t, "inRaid.scavBadge", "Scav") : tr(t, "inRaid.pmcBadge", "PMC")}
          </span>
          <h1 class="nrc-view-title">{activeMapName}</h1>
          <TarkovClockPill meta={state.meta} selectedMapId={normalizedMapId} />
          {bosses
            .filter((b) => b.spawnChance > 0)
            .slice(0, 3)
            .map((b) => (
              <span key={b.bossId} class="nrc-tag nrc-mono">
                {b.displayName} {b.spawnChance}%{b.isNightOnly ? " (night)" : ""}
              </span>
            ))}
          {state.fikaRaid && (
            <span class="nrc-tag nrc-fika-squad-pill" data-testid="fika-raid-squad-pill">
              <strong>{tr(t, "squad.fikaPillLabel", "Squad")}</strong>
              {state.fikaRaid.isHeadless && (
                <span class="nrc-fika-headless-tag">{tr(t, "squad.headlessTag", "Headless")}</span>
              )}
              {state.fikaRaid.squadmates.length > 0 ? (
                state.fikaRaid.squadmates.map((mate) => {
                  const statusLabel = mate.isDead
                    ? tr(t, "squad.statusKIA", "KIA")
                    : mate.isTransiting
                      ? tr(t, "squad.statusTransit", "Transit")
                      : mate.isSpectator
                        ? tr(t, "squad.statusSpectator", "Spec")
                        : null;
                  return (
                    <span
                      key={mate.profileId}
                      class={`nrc-fika-mate-chip ${mate.isDead ? "is-dead" : ""}`}
                    >
                      {mate.nickname}
                      {statusLabel ? ` (${statusLabel})` : ""}
                    </span>
                  );
                })
              ) : (
                <span class="nrc-text-muted">{tr(t, "squad.soloMatch", "Solo")}</span>
              )}
            </span>
          )}
        </div>
        <div class="nrc-tag-row">
          {checkedKeys.size > 0 && (
            <button
              type="button"
              class="nrc-btn nrc-btn-xs"
              onClick={() => appStore.clearInRaidChecks()}
            >
              {tr(t, "inRaid.resetChecks", "Reset checks")} ({checkedKeys.size})
            </button>
          )}
          <button
            type="button"
            class="nrc-btn nrc-btn-xs nrc-btn-secondary"
            onClick={() => appStore.setInRaidHudOpen(false)}
          >
            <IconClose size={13} />
            <span>{tr(t, "inRaid.exitBtn", "Exit In-Raid View")}</span>
          </button>
        </div>
      </header>

      <div class="nrc-inraid-grid">
        <div class="nrc-inraid-col">
          {hasHazards && (
            <section class="nrc-prep-card nrc-inraid-hazards-card" role="alert">
              <h2 class="nrc-prep-card-title nrc-inraid-hazard-title">
                <IconAlert size={14} />
                <span>{tr(t, "inRaid.hazardsHeading", "Watch Out")}</span>
              </h2>
              <ul class="nrc-prep-list">
                {hasPouchRisk &&
                  taskInventory?.raidItems.map((item) => (
                    <li key={item.itemId || item.templateId} class="nrc-inraid-hazard-row">
                      <strong>{item.label}</strong>
                      <span class={`nrc-tag nrc-live-alert-action is-${item.recommendedAction}`}>
                        {formatTaskInventoryActionLabel(
                          item.recommendedAction,
                          item.linkedTasks[0] ?? null,
                          t,
                          true
                        )}
                      </span>
                    </li>
                  ))}
                {mapStory.hazards.map((h) => (
                  <li key={h.hazardId} class="nrc-inraid-hazard-row">
                    <span class={`nrc-story-severity-pill ${getSeverityCssClass(h.severity)}`}>
                      {getSeverityLabel(h.severity, t)}
                    </span>
                    <strong>{h.title}</strong>
                    <span class="nrc-text-xs nrc-text-secondary">{h.message}</span>
                  </li>
                ))}
                {loadoutConflicts.map((c, idx) => (
                  <li key={`${c.kind}-${idx}`} class="nrc-inraid-hazard-row">
                    <span class="nrc-tag nrc-tag-forbidden">{t("maps.conflictBadge")}</span>
                    <span class="nrc-text-xs nrc-text-secondary">{c.summary}</span>
                  </li>
                ))}
              </ul>
            </section>
          )}

          {isScavRaid ? (
            <section class="nrc-prep-card">
              <h2 class="nrc-prep-card-title">
                {tr(t, "inRaid.lootWatchlistHeading", "Loot to Grab")} (
                {formatNumber(lootWatchlist.length, locale)})
              </h2>
              {lootWatchlist.length === 0 ? (
                <p class="nrc-text-muted nrc-text-sm">
                  {tr(t, "inRaid.noLootNeeded", "No tracked FIR loot needed right now.")}
                </p>
              ) : (
                <ul class="nrc-inraid-loot-list">
                  {lootWatchlist.map((item) => (
                    <li key={item.key} class="nrc-inraid-loot-row">
                      <div class="nrc-global-loot-item-cell">
                        {item.iconUrl && (
                          <img class="nrc-item-icon" src={item.iconUrl} alt="" loading="lazy" />
                        )}
                        <span class="nrc-global-loot-item-name">{item.label}</span>
                        {item.fir && <FirBadge />}
                        <span class="nrc-tag">{item.sourceTag}</span>
                      </div>
                      <span class="nrc-shortage-badge nrc-mono">
                        {t("dashboard.needCount", { count: formatNumber(item.need, locale) })}
                      </span>
                    </li>
                  ))}
                </ul>
              )}
            </section>
          ) : (
            <section class="nrc-prep-card">
              <div class="nrc-inraid-section-head">
                <h2 class="nrc-prep-card-title">
                  {tr(t, "inRaid.objectivesHeading", "Objectives")} (
                  {formatNumber(
                    (raidPrep?.actionChecklist.length ?? 0) + mapStory.steps.length,
                    locale
                  )}
                  )
                </h2>
                <span class="nrc-text-xs nrc-text-muted">
                  {tr(t, "inRaid.scratchHint", "Local checklist — clears when raid ends")}
                </span>
              </div>

              {mapStory.steps.length === 0 && (raidPrep?.actionChecklist.length ?? 0) === 0 ? (
                <p class="nrc-text-muted nrc-text-sm">
                  {tr(t, "inRaid.noObjectives", "No active objectives on this map.")}
                </p>
              ) : (
                <div class="nrc-inraid-objectives-stack">
                  {mapStory.steps.map((storyItem) => {
                    const checkKey = `story:${storyItem.stepId}`;
                    const checked = checkedKeys.has(checkKey);
                    return (
                      <div
                        key={storyItem.stepId}
                        class={`nrc-inraid-task-card ${checked ? "is-checked" : ""}`}
                      >
                        <div class="nrc-inraid-task-head">
                          <label class="nrc-inraid-check-label">
                            <input
                              type="checkbox"
                              checked={checked}
                              onChange={() => appStore.toggleInRaidCheck(checkKey)}
                            />
                            <strong>{storyItem.stepTitle}</strong>
                          </label>
                          <button
                            type="button"
                            class="nrc-link-chip"
                            onClick={() =>
                              appStore.openStoryChapter(storyItem.chapterId, "chapters")
                            }
                          >
                            {storyItem.chapterName}
                          </button>
                        </div>
                        {storyItem.objectives.length > 0 && (
                          <ul class="nrc-inraid-obj-list">
                            {storyItem.objectives.map((obj) => {
                              const objKey = `story-obj:${storyItem.stepId}:${obj.conditionId}`;
                              const objChecked = checked || checkedKeys.has(objKey);
                              return (
                                <li
                                  key={obj.conditionId}
                                  class={`nrc-inraid-check-row ${objChecked ? "is-checked" : ""}`}
                                >
                                  <label class="nrc-inraid-check-label">
                                    <input
                                      type="checkbox"
                                      checked={objChecked}
                                      onChange={() => appStore.toggleInRaidCheck(objKey)}
                                    />
                                    <span>{obj.text}</span>
                                  </label>
                                  {obj.showCounter !== false && obj.target > 1 && (
                                    <span class="nrc-mono nrc-text-xs nrc-text-muted">
                                      {formatNumber(obj.current, locale)}/
                                      {formatNumber(obj.target, locale)}
                                    </span>
                                  )}
                                </li>
                              );
                            })}
                          </ul>
                        )}
                      </div>
                    );
                  })}

                  {(raidPrep?.actionChecklist ?? []).map((group) => {
                    const sharedMates = inRaidSquadSummary.sharedByTaskId.get(group.taskId) ?? [];
                    return (
                      <div key={group.taskId} class="nrc-inraid-task-card">
                        <div class="nrc-inraid-task-head">
                          <div class="nrc-inraid-task-title-row">
                            {!group.isRepeatable && taskIndex.taskById.has(group.taskId) ? (
                              <button
                                type="button"
                                class="nrc-link-btn"
                                onClick={() => appStore.openTaskDrawer(group.taskId)}
                              >
                                <strong>{group.title}</strong>
                              </button>
                            ) : (
                              <strong>{group.title}</strong>
                            )}
                            {sharedMates.map((mate) => (
                              <span
                                key={mate.profileId}
                                class="nrc-squad-mate-chip"
                                style={{ borderColor: mate.color }}
                                title={mate.remainingObjectiveTexts.join(" · ") || undefined}
                              >
                                <span
                                  class="nrc-squad-chip-dot"
                                  style={{ backgroundColor: mate.color }}
                                />
                                +{mate.nickname}
                              </span>
                            ))}
                          </div>
                          <span class="nrc-text-xs nrc-text-muted">{group.traderName}</span>
                        </div>
                        <ul class="nrc-inraid-obj-list">
                          {group.objectives.map((obj) => {
                            const checkKey = `obj:${group.taskId}:${obj.objectiveId}`;
                            const checked = checkedKeys.has(checkKey);
                            return (
                              <li
                                key={obj.objectiveId}
                                class={`nrc-inraid-check-row ${checked ? "is-checked" : ""}`}
                              >
                                <label class="nrc-inraid-check-label">
                                  <input
                                    type="checkbox"
                                    checked={checked}
                                    onChange={() => appStore.toggleInRaidCheck(checkKey)}
                                  />
                                  <span>{obj.text}</span>
                                </label>
                                {obj.required > 1 && (
                                  <span class="nrc-mono nrc-text-xs nrc-text-muted">
                                    {formatNumber(obj.current, locale)}/
                                    {formatNumber(obj.required, locale)}
                                  </span>
                                )}
                              </li>
                            );
                          })}
                        </ul>
                      </div>
                    );
                  })}
                </div>
              )}

              {squadCoveredKeys.length > 0 && (
                <div class="nrc-inraid-squad-keys" data-testid="in-raid-squad-covered-keys">
                  {squadCoveredKeys.map((entry) => (
                    <span key={entry.label} class="nrc-tag nrc-squad-key-covered">
                      {entry.label}:{" "}
                      {tr(t, "squad.keyCoveredPouch", "Covered · {names} (Pouch)", {
                        names: entry.coveredBy.join(", "),
                      })}
                    </span>
                  ))}
                </div>
              )}
            </section>
          )}

          {!isScavRaid && squadUniqueTasksOnMap.length > 0 && (
            <details
              class="nrc-prep-card nrc-inraid-squad-card"
              open
              data-testid="in-raid-squad-tasks-card"
            >
              <summary class="nrc-prep-card-title nrc-squad-summary-title">
                {tr(t, "squad.inRaidTasksHeading", "Squad Tasks ({count})", {
                  count: formatNumber(squadUniqueTasksOnMap.length, locale),
                })}
              </summary>
              <div class="nrc-inraid-objectives-stack" style={{ marginTop: "8px" }}>
                {squadUniqueTasksOnMap.map((entry) => (
                  <div key={entry.taskId} class="nrc-inraid-task-card">
                    <div class="nrc-inraid-task-head">
                      <div class="nrc-inraid-task-title-row">
                        {taskIndex.taskById.has(entry.taskId) ? (
                          <button
                            type="button"
                            class="nrc-link-btn"
                            onClick={() => appStore.openTaskDrawer(entry.taskId)}
                          >
                            <strong>{entry.title}</strong>
                          </button>
                        ) : (
                          <strong>{entry.title}</strong>
                        )}
                        {entry.members.map((mate) => (
                          <span
                            key={mate.profileId}
                            class="nrc-squad-mate-chip"
                            style={{ borderColor: mate.color }}
                          >
                            <span
                              class="nrc-squad-chip-dot"
                              style={{ backgroundColor: mate.color }}
                            />
                            {mate.nickname}
                          </span>
                        ))}
                      </div>
                    </div>
                    {entry.members.map((mate) => (
                      <ul key={mate.profileId} class="nrc-inraid-obj-list">
                        {mate.remainingObjectives.map((obj) => {
                          const checkKey = `squad-obj:${entry.taskId}:${mate.profileId}:${obj.conditionId}`;
                          const checked = checkedKeys.has(checkKey);
                          return (
                            <li
                              key={obj.conditionId}
                              class={`nrc-inraid-check-row ${checked ? "is-checked" : ""}`}
                            >
                              <label class="nrc-inraid-check-label">
                                <input
                                  type="checkbox"
                                  checked={checked}
                                  onChange={() => appStore.toggleInRaidCheck(checkKey)}
                                />
                                <span>
                                  {entry.members.length > 1 ? `${mate.nickname}: ` : ""}
                                  {obj.objectiveText}
                                </span>
                              </label>
                              {obj.requiredCount > 1 && (
                                <span class="nrc-mono nrc-text-xs nrc-text-muted">
                                  {formatNumber(obj.currentProgress, locale)}/
                                  {formatNumber(obj.requiredCount, locale)}
                                </span>
                              )}
                            </li>
                          );
                        })}
                      </ul>
                    ))}
                  </div>
                ))}
              </div>
            </details>
          )}
        </div>

        <div class="nrc-inraid-col">
          {!isScavRaid && (
            <section class="nrc-prep-card">
              <div class="nrc-inraid-section-head">
                <h2 class="nrc-prep-card-title">
                  {tr(t, "inRaid.lootWatchlistHeading", "Loot to Grab")} (
                  {formatNumber(lootWatchlist.length, locale)})
                </h2>
                {isUnlockedHideoutFallback && (
                  <span class="nrc-text-xs nrc-text-muted">
                    {tr(
                      t,
                      "raidPrep.unlockedHideoutLootHint",
                      "Items needed for your next unlocked Hideout upgrades"
                    )}
                  </span>
                )}
              </div>
              {lootWatchlist.length === 0 ? (
                <p class="nrc-text-muted nrc-text-sm">
                  {tr(t, "inRaid.noLootNeeded", "No tracked FIR loot needed right now.")}
                </p>
              ) : (
                <ul class="nrc-inraid-loot-list">
                  {lootWatchlist.map((item) => (
                    <li key={item.key} class="nrc-inraid-loot-row">
                      <div class="nrc-global-loot-item-cell">
                        {item.iconUrl && (
                          <img class="nrc-item-icon" src={item.iconUrl} alt="" loading="lazy" />
                        )}
                        <span class="nrc-global-loot-item-name">{item.label}</span>
                        {item.fir && <FirBadge />}
                        <span class="nrc-tag">{item.sourceTag}</span>
                      </div>
                      <span class="nrc-shortage-badge nrc-mono">
                        {t("dashboard.needCount", { count: formatNumber(item.need, locale) })}
                      </span>
                    </li>
                  ))}
                </ul>
              )}
            </section>
          )}

          <section class="nrc-prep-card">
            <h2 class="nrc-prep-card-title">
              {tr(t, "inRaid.extractsHeading", "Extracts")} (
              {formatNumber(sortedExfils.length, locale)})
            </h2>
            {sortedExfils.length === 0 ? (
              <p class="nrc-text-muted nrc-text-sm">{t("common.none")}</p>
            ) : (
              <ul class="nrc-inraid-extract-list">
                {sortedExfils.map((ex) => {
                  const badge = formatExfilBadge(ex, locale, t);
                  return (
                    <li key={ex.exitName} class="nrc-inraid-extract-row">
                      <span class="nrc-global-loot-item-name">{ex.displayName || ex.exitName}</span>
                      {badge && <span class={`nrc-tag ${badge.cls}`}>{badge.label}</span>}
                    </li>
                  );
                })}
              </ul>
            )}
          </section>
        </div>
      </div>
    </div>
  );
}
