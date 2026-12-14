import type { JSX } from "preact";
import { useEffect, useMemo, useRef, useState } from "preact/hooks";
import { findCraftSuggestionsForTpls } from "../domain/hideoutIntel";
import { computeGunsmithReadiness, type GunsmithReadinessResult } from "../domain/itemAllocation";
import { findHandInReadyObjectives } from "../domain/liveLoadout";
import {
  computeTargetPathCost,
  evaluateTraderDerankRisks,
  getChoiceComparisonForTask,
} from "../domain/progressionIntel";
import {
  type BuiltTaskIndex,
  extractMapIdsFromRef,
  flattenObjectives,
  formatDurationSeconds,
  formatMapRefLabel,
  formatRewardAmount,
  formatTriggerLabel,
  getTaskDisplayTitle,
  getTaskStatus,
  getTrackableObjectives,
  isNonRaidMapId,
  type LiveStatusMaps,
} from "../domain/taskIndex";
import { type EvaluatedTraderOffer, evaluateTraderOffersForTpls } from "../domain/traderOffers";
import { formatNumber, type Translator, t as translate } from "../i18n";
import { formatObjectiveTypeLabel, formatRewardDisplay } from "../i18n/labels";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, useAppStore } from "../state/store";
import type {
  CashBalancesDto,
  ItemHandbookEntryDto,
  TaskBranchDto,
  TaskConditionNodeDto,
  TaskFailRuleDto,
  TaskNumericComparisonDto,
  TaskRewardDto,
  TaskWeaponAssemblyRequirementDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import { CraftSuggestionsBadge } from "./CraftSuggestionsBadge";
import { IconAlert, IconClock, IconCrosshair, IconTree } from "./Icons";
import {
  DerankRiskBadge,
  EventCategoryBadge,
  PinTaskButton,
  RaidConstraintsPills,
  TaskStatusBadge,
  TimeGateBadge,
} from "./StatusViews";
import { TraderAvatar } from "./TraderBadge";
import { TraderOffersBadge } from "./TraderOffersBadge";

interface TaskDetailContentProps {
  task: TaskBranchDto;
  taskIndex: BuiltTaskIndex;
  statusMaps: LiveStatusMaps;
  onSelectTask: (taskId: string) => void;
}

function HandbookItemIcon({
  iconUrl,
  alt = "",
}: {
  iconUrl?: string | null;
  alt?: string;
}): JSX.Element | null {
  const [failed, setFailed] = useState(false);
  useEffect(() => {
    setFailed(false);
  }, [iconUrl]);
  if (!iconUrl || failed) return null;
  return (
    <img
      src={iconUrl}
      alt={alt}
      class="nrc-item-icon"
      loading="lazy"
      onError={() => setFailed(true)}
    />
  );
}

function formatComparisonOp(compareMethod: string, t: Translator): string {
  switch (compareMethod) {
    case ">=":
      return t("detail.compAtLeast");
    case ">":
      return t("detail.compMoreThan");
    case "<=":
      return t("detail.compAtMost");
    case "<":
      return t("detail.compLessThan");
    case "==":
    case "=":
      return t("detail.compExactly");
    default:
      return compareMethod;
  }
}

function formatComparison(
  comp: TaskNumericComparisonDto | null | undefined,
  t: Translator,
  suffix = ""
): string {
  if (!comp) return "";
  const op = formatComparisonOp(comp.compareMethod, t);
  return `${op} ${comp.value}${suffix}`;
}

export function WeaponAssemblyCard({
  spec,
  readiness,
  t,
  resolveOffers,
  cashBalances,
}: {
  spec: TaskWeaponAssemblyRequirementDto;
  readiness?: GunsmithReadinessResult | null;
  t: Translator;
  resolveOffers?: (tpls: readonly string[]) => EvaluatedTraderOffer[];
  cashBalances?: CashBalancesDto | null;
}): JSX.Element | null {
  const rows: Array<{ key: string; label: string; value: JSX.Element | string; wide?: boolean }> =
    [];

  const weaponLabels =
    spec.targetItemLabels && spec.targetItemLabels.length > 0
      ? spec.targetItemLabels
      : spec.targetItemTpls;
  const weaponOffers =
    resolveOffers && spec.targetItemTpls && spec.targetItemTpls.length > 0
      ? resolveOffers(spec.targetItemTpls)
      : [];
  if (weaponLabels.length > 0) {
    rows.push({
      key: "weapon",
      label: t("detail.specWeapon"),
      wide: weaponOffers.length > 0,
      value: (
        <div class="nrc-spec-part-list">
          <span class="nrc-spec-chip-wrap">
            <span>{weaponLabels.join(` ${t("common.or")} `)}</span>
            {readiness && (
              <span class={`nrc-stash-tag ${readiness.weaponOwned ? "is-owned" : "is-missing"}`}>
                {readiness.weaponOwned
                  ? `✓ ${t("dashboard.inStashTag")}`
                  : `· ${t("dashboard.missingTag")}`}
              </span>
            )}
          </span>
          {weaponOffers.length > 0 && (
            <TraderOffersBadge offers={weaponOffers} cashBalances={cashBalances} compact />
          )}
        </div>
      ),
    });
  }
  if (spec.durability && spec.durability.value > 0) {
    rows.push({
      key: "durability",
      label: t("detail.specDurability"),
      value: formatComparison(spec.durability, t, "%"),
    });
  }
  if (spec.ergonomics && spec.ergonomics.value > 0) {
    rows.push({
      key: "ergonomics",
      label: t("detail.specErgonomics"),
      value: formatComparison(spec.ergonomics, t),
    });
  }
  if (spec.recoil && spec.recoil.value > 0) {
    rows.push({
      key: "recoil",
      label: t("detail.specRecoil"),
      value: formatComparison(spec.recoil, t),
    });
  }
  if (spec.magazineCapacity && spec.magazineCapacity.value > 0) {
    rows.push({
      key: "mag",
      label: t("detail.specMagazine"),
      value: formatComparison(spec.magazineCapacity, t, ` ${t("detail.unitRds")}`),
    });
  }
  if (spec.weight && spec.weight.value > 0) {
    rows.push({
      key: "weight",
      label: t("detail.specWeight"),
      value: formatComparison(spec.weight, t, ` ${t("detail.unitKg")}`),
    });
  }
  if (spec.width && spec.height && spec.width.value > 0 && spec.height.value > 0) {
    rows.push({
      key: "size",
      label: t("detail.specDimensions"),
      value: t("detail.unitCells", {
        op: spec.width.compareMethod,
        w: spec.width.value,
        h: spec.height.value,
      }),
    });
  }
  if (spec.effectiveDistance && spec.effectiveDistance.value > 0) {
    rows.push({
      key: "range",
      label: t("detail.specSightingRange"),
      value: formatComparison(spec.effectiveDistance, t, ` ${t("detail.unitMeters")}`),
    });
  }
  if (spec.muzzleVelocity && spec.muzzleVelocity.value > 0) {
    rows.push({
      key: "velocity",
      label: t("detail.specMuzzleVelocity"),
      value: formatComparison(spec.muzzleVelocity, t, ` ${t("detail.unitMps")}`),
    });
  }
  if (spec.emptyTacticalSlot && spec.emptyTacticalSlot.value > 0) {
    rows.push({
      key: "tactical",
      label: t("detail.specEmptyTactical"),
      value: formatComparison(spec.emptyTacticalSlot, t),
    });
  }

  const partTpls = spec.containsItemTpls ?? [];
  const partLabels =
    spec.containsItemLabels && spec.containsItemLabels.length > 0
      ? spec.containsItemLabels
      : partTpls;
  if (partLabels.length > 0) {
    const partEntries = partLabels.map((lbl, idx) => {
      const tpl = partTpls[idx];
      const offers = resolveOffers && tpl ? resolveOffers([tpl]) : [];
      return { lbl, tpl, idx, offers };
    });
    const hasAnyPartOffers = partEntries.some((entry) => entry.offers.length > 0);
    rows.push({
      key: "parts",
      label: t("detail.specRequiredParts"),
      wide: hasAnyPartOffers,
      value: (
        <div class={hasAnyPartOffers ? "nrc-spec-part-list" : "nrc-spec-chip-wrap"}>
          {partEntries.map(({ lbl, tpl, idx, offers }) => {
            const ownedCount = tpl && readiness ? (readiness.partOwnedByTpl[tpl] ?? 0) : null;
            const owned = ownedCount !== null && ownedCount > 0;
            const chip = (
              <span
                key={`${tpl ?? lbl}-${idx}`}
                class={`nrc-stash-tag ${ownedCount === null ? "" : owned ? "is-owned" : "is-missing"}`}
              >
                {ownedCount !== null && (owned ? "✓ " : "· ")}
                {lbl}
              </span>
            );
            if (!hasAnyPartOffers) {
              return chip;
            }
            return (
              <div key={`${tpl ?? lbl}-${idx}`} class="nrc-spec-part-entry">
                {chip}
                {offers.length > 0 && (
                  <TraderOffersBadge offers={offers} cashBalances={cashBalances} compact />
                )}
              </div>
            );
          })}
        </div>
      ),
    });
  }

  const catIds = spec.requiredCategoryIds ?? [];
  const catLabels =
    spec.requiredCategoryLabels && spec.requiredCategoryLabels.length > 0
      ? spec.requiredCategoryLabels
      : catIds;
  if (catLabels.length > 0) {
    rows.push({
      key: "cats",
      label: t("detail.specRequiredCategories"),
      value: (
        <span class="nrc-spec-chip-wrap">
          {catLabels.map((lbl, idx) => {
            const catId = catIds[idx];
            const ownedCount =
              catId && readiness ? (readiness.categoryOwnedById[catId] ?? 0) : null;
            const owned = ownedCount !== null && ownedCount > 0;
            return (
              <span
                key={`${catId ?? lbl}-${idx}`}
                class={`nrc-stash-tag ${ownedCount === null ? "" : owned ? "is-owned" : "is-missing"}`}
              >
                {ownedCount !== null && (owned ? "✓ " : "· ")}
                {lbl}
              </span>
            );
          })}
        </span>
      ),
    });
  }

  if (rows.length === 0) return null;

  return (
    <div class="nrc-gunsmith-specs">
      {rows.map((row) => (
        <div key={row.key} class={`nrc-spec-row ${row.wide ? "is-wide" : ""}`}>
          <span class="nrc-spec-label">{row.label}</span>
          <span class="nrc-spec-val nrc-mono">{row.value}</span>
        </div>
      ))}
    </div>
  );
}

function formatFailRuleLine(
  rule: TaskFailRuleDto,
  taskIndex: BuiltTaskIndex,
  t: Translator
): { badge: string; text: string; targetTaskId?: string | null } {
  const catLower = rule.category.toLowerCase();
  if ((catLower === "taskconsequence" || catLower === "questconsequence") && rule.targetTaskId) {
    const targetQ = taskIndex.taskById.get(rule.targetTaskId);
    const targetName = targetQ ? getTaskDisplayTitle(targetQ) : rule.targetTaskId;
    const isCompleteOnly =
      rule.targetStatuses &&
      rule.targetStatuses.length > 0 &&
      rule.targetStatuses.every((s) => s === TaskStatus.Success);
    return {
      badge: t("detail.failBadgeChoice"),
      text: isCompleteOnly
        ? t("detail.failChoiceComplete", { quest: targetName })
        : t("detail.failChoiceStatus", { quest: targetName }),
      targetTaskId: rule.targetTaskId,
    };
  }

  switch (rule.triggerKind) {
    case "Kill":
      return {
        badge: t("detail.failBadgeKill"),
        text: t("detail.failKillText", {
          targets: (rule.killBotRoles ?? rule.killTargets ?? [t("detail.failKillDefault")]).join(
            ", "
          ),
        }),
      };
    case "Extract":
      return {
        badge: t("detail.failBadgeExtract"),
        text:
          rule.exitStatuses && rule.exitStatuses.length > 0
            ? t("detail.failExtractStatuses", {
                statuses: rule.exitStatuses.join(", "),
              })
            : t("detail.failExtractSurvive"),
      };
    case "Standing": {
      const traderName = rule.traderId
        ? (taskIndex.traderById.get(rule.traderId)?.name ?? rule.traderId)
        : t("objectiveType.merchant");
      return {
        badge: t("detail.failBadgeStanding"),
        text: t("detail.failStandingText", {
          trader: traderName,
          op: rule.compareMethod ?? "<",
          value: rule.value ?? "?",
        }),
      };
    }
    case "UseItem":
      return {
        badge: t("detail.failBadgeUseItem"),
        text: t("detail.failUseItemText"),
      };
    case "Shots":
      return {
        badge: t("detail.failBadgeShots"),
        text: t("detail.failShotsText"),
      };
    default:
      return {
        badge: (rule.triggerKind || t("detail.failBadgeDefault")).toUpperCase(),
        text: rule.rootConditionType || t("detail.failDefaultText"),
      };
  }
}

function RewardList({
  rewards,
  taskIndex,
  handbookByTpl,
  locale,
  t,
  onSelectTask,
}: {
  rewards: readonly TaskRewardDto[];
  taskIndex: BuiltTaskIndex;
  handbookByTpl: ReadonlyMap<string, ItemHandbookEntryDto>;
  locale: string;
  t: Translator;
  onSelectTask: (taskId: string) => void;
}): JSX.Element {
  if (rewards.length === 0) {
    return <p class="nrc-text-muted nrc-text-sm">{t("common.none")}</p>;
  }

  return (
    <ul class="nrc-reward-list">
      {rewards.map((reward, idx) => {
        const amt = formatRewardAmount(reward, locale);
        const display = formatRewardDisplay(reward, locale);
        const sourceItemTpl = reward.sourceItemTpl;
        const iconUrl = sourceItemTpl
          ? handbookByTpl.get(sourceItemTpl.trim().toLowerCase())?.iconUrl
          : null;
        const unlockTaskId = reward.targetTaskId ?? sourceItemTpl;
        const isSpecial =
          Boolean(sourceItemTpl) &&
          taskIndex.specialItemTplSet.has((sourceItemTpl ?? "").toLowerCase());
        const typeLower = reward.type.toLowerCase();
        const isTaskUnlock =
          (typeLower === "task" || typeLower === "taskunlock" || typeLower === "questunlock") &&
          Boolean(unlockTaskId) &&
          taskIndex.taskById.has(unlockTaskId ?? "");

        return (
          <li key={`${reward.type}-${idx}`} class="nrc-reward-item">
            <span class={`nrc-reward-type ${isSpecial ? "is-special" : ""}`}>
              {display.typeLabel}
            </span>
            {display.isOnAccept && <span class="nrc-reward-stage">{t("reward.onAccept")}</span>}
            <HandbookItemIcon iconUrl={iconUrl} />
            {amt && <span class="nrc-reward-amt nrc-mono">{amt}</span>}
            {isTaskUnlock && unlockTaskId ? (
              <button type="button" class="nrc-link-btn" onClick={() => onSelectTask(unlockTaskId)}>
                {display.label}
              </button>
            ) : (
              <span class="nrc-reward-label">{display.label}</span>
            )}
          </li>
        );
      })}
    </ul>
  );
}

export function TaskDetailContent({
  task,
  taskIndex,
  statusMaps,
  onSelectTask,
}: TaskDetailContentProps): JSX.Element {
  const { locale, t } = useTranslation();
  const state = useAppStore();
  const isPinned = state.pinnedTaskIds.has(task.taskId);
  const playerLevel = state.activeProfile?.level ?? 1;

  const savedNote = state.taskNotes[task.taskId] ?? "";
  const [noteDraft, setNoteDraft] = useState(savedNote);
  const [isNoteExpanded, setIsNoteExpanded] = useState(Boolean(savedNote));
  const [noteStatus, setNoteStatus] = useState<{
    kind: "saved" | "error";
    message: string;
  } | null>(null);
  const [imgFailed, setImgFailed] = useState(false);
  const [briefingExpanded, setBriefingExpanded] = useState(false);
  const activeContextKey = `${state.selectedProfileId}::${task.taskId}`;
  const prevContextKeyRef = useRef(activeContextKey);
  const latestContextKeyRef = useRef(activeContextKey);
  latestContextKeyRef.current = activeContextKey;
  const savingNoteRef = useRef(false);

  useEffect(() => {
    const contextKey = `${state.selectedProfileId}::${task.taskId}`;
    const contextChanged = prevContextKeyRef.current !== contextKey;
    prevContextKeyRef.current = contextKey;

    if (contextChanged) {
      savingNoteRef.current = false;
      setNoteDraft(savedNote);
      setIsNoteExpanded(Boolean(savedNote));
      setNoteStatus(null);
      return;
    }

    if (!savingNoteRef.current) {
      setNoteDraft(savedNote);
      if (savedNote) {
        setIsNoteExpanded(true);
      }
    }
  }, [task.taskId, savedNote, state.selectedProfileId]);

  useEffect(() => {
    setImgFailed(false);
    setBriefingExpanded(false);
  }, [task.taskId]);

  const handbookByTpl = useMemo(() => {
    const map = new Map<string, ItemHandbookEntryDto>();
    for (const [tpl, entry] of Object.entries(state.meta?.itemHandbook ?? {})) {
      const norm = tpl.trim().toLowerCase();
      if (norm && entry) map.set(norm, entry);
    }
    return map;
  }, [state.meta?.itemHandbook]);

  const ownedKeyByTpl = useMemo(() => {
    const map = new Map<string, (typeof state.ownedKeys)[number]>();
    for (const k of state.ownedKeys ?? []) {
      if (k.templateId) map.set(k.templateId.toLowerCase(), k);
    }
    return map;
  }, [state.ownedKeys]);

  const title = getTaskDisplayTitle(task);
  const trader = taskIndex.traderById.get(task.traderId);
  const traderColor = taskIndex.traderColorById.get(task.traderId) ?? "#64748b";
  const status = getTaskStatus(task.taskId, statusMaps);
  const isKappa = taskIndex.kappaRequiredIds.has(task.taskId);
  const isCollector = task.taskId.toLowerCase() === taskIndex.collectorTaskId.toLowerCase();
  const unlockUnix =
    status === TaskStatus.AvailableAfter
      ? statusMaps.availableAfterUnlockUnixByTaskId.get(task.taskId)
      : null;

  const flattened =
    taskIndex.flattenedObjectivesByTaskId.get(task.taskId) ?? flattenObjectives(task.objectives);
  const trackable = getTrackableObjectives(flattened);
  const completedSet = statusMaps.completedConditionIdsByTaskId.get(task.taskId);

  const acceptDelay = formatDurationSeconds(
    task.acceptDelaySecondsMin ?? task.acceptDelaySecondsMax
  );

  const derankRisks = useMemo(
    () => evaluateTraderDerankRisks(task, taskIndex, state.traderStatusById, "both"),
    [task, taskIndex, state.traderStatusById]
  );

  const pathCost = useMemo(() => {
    if (status !== TaskStatus.Locked) return null;
    return computeTargetPathCost(
      [task.taskId],
      taskIndex,
      statusMaps,
      state.traderStatusById,
      playerLevel
    );
  }, [status, task.taskId, taskIndex, statusMaps, state.traderStatusById, playerLevel]);

  const choiceFork = useMemo(
    () => getChoiceComparisonForTask(task.taskId, taskIndex, statusMaps, state.traderStatusById),
    [task.taskId, taskIndex, statusMaps, state.traderStatusById]
  );

  const handInSummary = useMemo(
    () =>
      findHandInReadyObjectives(taskIndex, statusMaps, state.inventoryStacks, state.loadout, {
        repeatableTasks: state.repeatableTasks,
      }),
    [taskIndex, statusMaps, state.inventoryStacks, state.loadout, state.repeatableTasks]
  );
  const taskHandInAlerts = handInSummary.byTaskId.get(task.taskId) ?? [];
  const handInObjectiveIds = useMemo(
    () => new Set(taskHandInAlerts.map((a) => a.objectiveId)),
    [taskHandInAlerts]
  );

  // Prerequisites & follow-ups
  const prereqLinks = task.unlockedBy ?? [];
  const followUpLinks = task.leadsTo ?? [];

  const nonTaskStartReqs = (task.startRequirements ?? []).filter(
    (r) => r.kind.toLowerCase() !== "task" && r.kind.toLowerCase() !== "quest"
  );

  const renderObjectiveItem = (obj: TaskConditionNodeDto, idx: number) => {
    const live = statusMaps.objectiveById.get(obj.objectiveId);
    const isComplete =
      status === TaskStatus.Success ||
      live?.state === ObjectiveProgressState.Complete ||
      (obj.conditionId && completedSet?.has(obj.conditionId));
    const isInProgress = !isComplete && live?.state === ObjectiveProgressState.InProgress;

    const current = live?.progress?.current ?? live?.quantity?.current ?? 0;
    const required = live?.progress?.required ?? live?.quantity?.required ?? obj.requiredCount ?? 0;
    const percent = isComplete
      ? 100
      : (live?.progress?.percent ??
        (required > 0 ? Math.min(100, Math.round((current / required) * 100)) : 0));

    const mapIds = extractMapIdsFromRef(obj.map);
    const mapLabel = formatMapRefLabel(obj.map, taskIndex.mapById);
    const assemblyReadiness = obj.weaponAssembly
      ? computeGunsmithReadiness({ objectives: [obj] }, state.inventoryStacks, state.categoryCounts)
      : null;

    return (
      <div
        key={obj.objectiveId || `${obj.conditionId}-${idx}`}
        class={`nrc-obj-card ${isComplete ? "is-complete" : isInProgress ? "is-active" : ""}`}
      >
        <div class="nrc-obj-top">
          <span
            class={`nrc-obj-glyph ${isComplete ? "is-complete" : isInProgress ? "is-active" : ""}`}
          >
            {isComplete ? "✓" : isInProgress ? "◐" : "·"}
          </span>
          <div class="nrc-obj-body">
            <div class="nrc-obj-text">
              <span class="nrc-text-muted nrc-mono">{idx + 1}.</span>{" "}
              <span>{obj.conditionText?.trim() || t("detail.completeObjective")}</span>
            </div>
            <div class="nrc-obj-tags">
              {obj.taskType && (
                <span class="nrc-tag">{formatObjectiveTypeLabel(obj.taskType, locale)}</span>
              )}
              {mapIds.length > 0 ? (
                mapIds.map((mid) => (
                  <button
                    key={mid}
                    type="button"
                    class="nrc-map-chip"
                    onClick={() =>
                      isNonRaidMapId(mid)
                        ? appStore.navigate({ view: "tasks", mode: "map", map: mid, task: null })
                        : appStore.openRaidPrepForMap(mid)
                    }
                    title={t("detail.openInMapTitle")}
                  >
                    {taskIndex.mapById.get(mid)?.name ?? mid}
                  </button>
                ))
              ) : mapLabel ? (
                <span class="nrc-tag">{mapLabel}</span>
              ) : null}
              <RaidConstraintsPills constraints={obj.raidConstraints} />
              {handInObjectiveIds.has(obj.objectiveId) && (
                <span class="nrc-tag nrc-tag-handin is-compact">{t("handIn.readyInStash")}</span>
              )}
            </div>
          </div>
          {required > 0 && (
            <div class="nrc-obj-count nrc-mono">
              {isComplete
                ? `${formatNumber(required, locale)}/${formatNumber(required, locale)}`
                : `${formatNumber(current, locale)}/${formatNumber(required, locale)}`}
            </div>
          )}
        </div>

        {required > 1 && (
          <div class="nrc-progress-track">
            <div
              class={`nrc-progress-fill ${isComplete ? "is-complete" : ""}`}
              style={{ width: `${percent}%` }}
            />
          </div>
        )}

        {obj.requiredItems && obj.requiredItems.length > 0 && (
          <div class="nrc-obj-items">
            {obj.requiredItems.map((req, rIdx) => {
              const label =
                req.targetItemLabels?.filter(Boolean).join(" / ") || req.targetItemTpls.join(" / ");
              let itemIconUrl: string | null = null;
              for (const tpl of req.targetItemTpls ?? []) {
                const icon = handbookByTpl.get(tpl.trim().toLowerCase())?.iconUrl;
                if (icon) {
                  itemIconUrl = icon;
                  break;
                }
              }
              const craftSuggestions =
                !isComplete && req.foundInRaid && req.targetItemTpls.length > 0 && !req.isTaskItem
                  ? findCraftSuggestionsForTpls(
                      req.targetItemTpls,
                      state.hideoutProgress,
                      taskIndex,
                      statusMaps
                    )
                  : [];
              const traderOffers =
                !isComplete && req.targetItemTpls.length > 0 && !req.isTaskItem
                  ? evaluateTraderOffersForTpls(req.targetItemTpls, {
                      traderOffers: state.meta?.traderOffers,
                      taskIndex,
                      statusMaps,
                      traderStatusById: state.traderStatusById,
                      inventoryStacks: state.inventoryStacks,
                      cashBalances: state.cashBalances,
                      localeCode: locale,
                    })
                  : [];
              return (
                <div
                  key={rIdx}
                  class={`nrc-obj-item-entry ${traderOffers.length > 0 ? "has-offers" : ""}`}
                >
                  <span class="nrc-item-pill">
                    <HandbookItemIcon iconUrl={itemIconUrl} />
                    <strong class="nrc-mono">{formatNumber(req.quantity, locale)}×</strong> {label}
                    {req.foundInRaid && (
                      <span class="nrc-fir-badge" title={t("tooltip.fir")}>
                        {t("common.fir")}
                      </span>
                    )}
                    {req.dogtagLevel ? (
                      <span class="nrc-mono">
                        {t("common.levelPlus", { level: req.dogtagLevel })}
                      </span>
                    ) : null}
                    {req.isEncoded ? <span class="nrc-mono">{t("common.encoded")}</span> : null}
                  </span>
                  {craftSuggestions.length > 0 && (
                    <CraftSuggestionsBadge suggestions={craftSuggestions} compact />
                  )}
                  {traderOffers.length > 0 && (
                    <div class="nrc-obj-item-offers">
                      <TraderOffersBadge
                        offers={traderOffers}
                        cashBalances={state.cashBalances}
                        requiresFir={req.foundInRaid}
                        compact
                      />
                    </div>
                  )}
                </div>
              );
            })}
          </div>
        )}

        {obj.weaponAssembly && (
          <WeaponAssemblyCard
            spec={obj.weaponAssembly}
            readiness={assemblyReadiness}
            t={t}
            cashBalances={state.cashBalances}
            resolveOffers={
              !isComplete
                ? (tpls) =>
                    evaluateTraderOffersForTpls(tpls, {
                      traderOffers: state.meta?.traderOffers,
                      taskIndex,
                      statusMaps,
                      traderStatusById: state.traderStatusById,
                      inventoryStacks: state.inventoryStacks,
                      cashBalances: state.cashBalances,
                      localeCode: locale,
                    })
                : undefined
            }
          />
        )}
      </div>
    );
  };

  return (
    <div class="nrc-detail-content">
      <div class="nrc-detail-hero">
        <div class="nrc-detail-trader-row">
          <TraderAvatar
            traderId={task.traderId}
            name={trader?.name ?? task.traderId}
            avatarUrl={trader?.avatarUrl}
            color={traderColor}
            size={34}
          />
          <div class="nrc-detail-title-wrap">
            <h2 class="nrc-detail-title">{title}</h2>
            <div class="nrc-detail-meta">
              <span style={{ color: traderColor, fontWeight: 600 }}>
                {trader?.name ?? task.traderId}
              </span>
              <span class="nrc-mono nrc-text-muted">{task.taskId}</span>
            </div>
          </div>
        </div>

        <div class="nrc-detail-badges">
          <TaskStatusBadge status={status} />
          {taskHandInAlerts.length > 0 && (
            <span class="nrc-tag nrc-tag-handin">{t("handIn.readyInStash")}</span>
          )}
          <TimeGateBadge unlockUnix={unlockUnix} />
          <DerankRiskBadge risks={derankRisks} />
          {task.minLevel !== null && (
            <span class="nrc-tag">{t("common.levelPlus", { level: task.minLevel })}</span>
          )}
          {task.requiredSide && task.requiredSide.toLowerCase() !== "pmc" && (
            <span class="nrc-tag">{task.requiredSide.toUpperCase()}</span>
          )}
          {isCollector ? (
            <span class="nrc-tag nrc-tag-kappa">{t("common.collector")}</span>
          ) : isKappa ? (
            <span class="nrc-tag nrc-tag-kappa">{t("common.kappa")}</span>
          ) : null}
          {task.isModded && <span class="nrc-tag nrc-tag-modded">{t("common.modded")}</span>}
          <EventCategoryBadge event={task.event} />
          {acceptDelay && (
            <span class="nrc-tag nrc-tag-timegate">
              <IconClock size={11} /> {t("detail.delay", { duration: acceptDelay })}
            </span>
          )}
        </div>

        <div class="nrc-detail-actions">
          <PinTaskButton taskId={task.taskId} pinned={isPinned} showLabel />
          <button
            type="button"
            class="nrc-btn nrc-btn-secondary"
            onClick={() => appStore.showTaskInTraderTree(task.taskId)}
          >
            <IconTree size={14} />
            <span>{t("detail.showInTree")}</span>
          </button>
          <button
            type="button"
            class="nrc-btn nrc-btn-primary"
            onClick={() => appStore.focusTaskPath(task.taskId)}
          >
            <IconCrosshair size={14} />
            <span>{t("detail.focusPath")}</span>
          </button>
        </div>

        {!imgFailed && (
          <div class="nrc-task-briefing-photo-wrap">
            <img
              src={`/raidboard/assets/tasks/${encodeURIComponent(task.taskId)}`}
              alt={title}
              class="nrc-task-briefing-photo"
              loading="lazy"
              onError={() => setImgFailed(true)}
            />
          </div>
        )}
      </div>

      {task.description?.trim() && (
        <section class="nrc-detail-section nrc-task-briefing-section">
          <button
            type="button"
            class="nrc-btn nrc-btn-xs"
            aria-expanded={briefingExpanded}
            onClick={() => setBriefingExpanded((v) => !v)}
          >
            {briefingExpanded ? t("raidPrep.briefingHide") : t("raidPrep.briefingShow")}
          </button>
          {briefingExpanded && (
            <p class="nrc-task-briefing-text nrc-text-secondary nrc-text-sm">
              {task.description.trim()}
            </p>
          )}
        </section>
      )}

      {!isNoteExpanded && !savedNote ? (
        <div class="nrc-note-toggle-row">
          <button type="button" class="nrc-btn nrc-btn-xs" onClick={() => setIsNoteExpanded(true)}>
            {t("notes.addPrompt")}
          </button>
        </div>
      ) : (
        <section class="nrc-detail-section nrc-note-panel">
          <div class="nrc-detail-key-main">
            <h3 class="nrc-section-heading">{t("notes.heading")}</h3>
            {noteStatus && (
              <span
                class={`nrc-text-xs ${noteStatus.kind === "saved" ? "nrc-ok-text" : "nrc-warn-text"}`}
                role={noteStatus.kind === "error" ? "alert" : "status"}
              >
                {noteStatus.message}
              </span>
            )}
          </div>
          <textarea
            class="nrc-note-textarea"
            maxLength={1000}
            rows={3}
            placeholder={t("notes.placeholder")}
            value={noteDraft}
            onInput={(e) => {
              setNoteDraft(e.currentTarget.value);
              setNoteStatus(null);
            }}
          />
          <div class="nrc-note-footer">
            <span class="nrc-mono nrc-text-xs nrc-text-muted">
              {t("notes.charCount", {
                count: formatNumber(noteDraft.length, locale),
                max: formatNumber(1000, locale),
              })}
            </span>
            <div class="nrc-tag-row">
              {(savedNote || noteDraft.trim()) && (
                <button
                  type="button"
                  class="nrc-btn nrc-btn-xs"
                  onClick={() => {
                    const saveContext = `${state.selectedProfileId}::${task.taskId}`;
                    savingNoteRef.current = true;
                    setNoteStatus(null);
                    void (async () => {
                      const res = await appStore.setTaskNote(task.taskId, "");
                      if (latestContextKeyRef.current !== saveContext) {
                        return;
                      }
                      savingNoteRef.current = false;
                      if (res.ok) {
                        setNoteDraft("");
                        setIsNoteExpanded(false);
                        setNoteStatus(null);
                      } else {
                        setNoteStatus({
                          kind: "error",
                          message:
                            res.error === "note_limit_reached"
                              ? translate(locale, "notes.limitReached")
                              : translate(locale, "notes.saveFailed"),
                        });
                      }
                    })();
                  }}
                >
                  {t("notes.clear")}
                </button>
              )}
              <button
                type="button"
                class="nrc-btn nrc-btn-primary nrc-btn-xs"
                disabled={noteDraft.trim() === savedNote.trim()}
                onClick={() => {
                  const trimmed = noteDraft.trim();
                  const saveContext = `${state.selectedProfileId}::${task.taskId}`;
                  savingNoteRef.current = true;
                  setNoteDraft(trimmed);
                  setNoteStatus(null);
                  void (async () => {
                    const res = await appStore.setTaskNote(task.taskId, trimmed);
                    if (latestContextKeyRef.current !== saveContext) {
                      return;
                    }
                    savingNoteRef.current = false;
                    if (res.ok) {
                      if (!trimmed) {
                        setIsNoteExpanded(false);
                        setNoteStatus(null);
                      } else {
                        setNoteStatus({
                          kind: "saved",
                          message: translate(locale, "notes.saved"),
                        });
                      }
                    } else {
                      setIsNoteExpanded(true);
                      setNoteStatus({
                        kind: "error",
                        message:
                          res.error === "note_limit_reached"
                            ? translate(locale, "notes.limitReached")
                            : translate(locale, "notes.saveFailed"),
                      });
                    }
                  })();
                }}
              >
                {t("notes.save")}
              </button>
            </div>
          </div>
        </section>
      )}

      {/* Shortest-Path Cost strip when Locked */}
      {pathCost && (
        <section class="nrc-detail-section nrc-path-cost-strip">
          <h3 class="nrc-section-heading">{t("pathCost.heading")}</h3>
          <div class="nrc-chip-wrap nrc-mono">
            <span class="nrc-tag">
              {t("pathCost.summary", {
                count: pathCost.remainingTaskCount,
                level: pathCost.maxMinLevel || playerLevel,
                hours: Math.round((pathCost.criticalPathTimeGateSeconds / 3600) * 10) / 10,
              })}
            </span>
            {pathCost.levelDelta > 0 && (
              <span class="nrc-tag nrc-tag-timegate">
                {t("pathCost.levelDelta", { delta: pathCost.levelDelta })}
              </span>
            )}
            {pathCost.criticalPathTimeGateSeconds > 0 && (
              <span class="nrc-tag nrc-tag-timegate">
                {t("pathCost.timeGate", {
                  duration: formatDurationSeconds(pathCost.criticalPathTimeGateSeconds),
                })}
              </span>
            )}
            {pathCost.unmetTraderRequirements.map((req) => (
              <span key={`${req.traderId}-${req.kind}`} class="nrc-tag nrc-tag-derank">
                {req.kind === "loyalty"
                  ? t("pathCost.unmetTraderLl", {
                      trader: req.traderName,
                      current: req.currentValue,
                      required: req.requiredValue,
                    })
                  : t("pathCost.unmetTraderRep", {
                      trader: req.traderName,
                      current: req.currentValue.toFixed(2),
                      required: req.requiredValue.toFixed(2),
                    })}
              </span>
            ))}
          </div>
        </section>
      )}

      {/* LL Drop Risk Warning Panel */}
      {derankRisks.length > 0 && (
        <section class="nrc-detail-section nrc-derank-panel">
          <h3 class="nrc-section-heading nrc-derank-title">
            <IconAlert size={13} /> {t("derank.panelTitle")}
          </h3>
          <div class="nrc-derank-list">
            {derankRisks.map((risk) => (
              <div key={`${risk.source}-${risk.traderId}`} class="nrc-derank-item">
                <div class="nrc-derank-item-head">
                  <span class="nrc-fail-badge">
                    {risk.source === "reward" ? t("derank.sourceReward") : t("derank.sourceFail")}
                  </span>
                  <span class="nrc-mono">
                    {t("derank.shiftDetail", {
                      trader: risk.traderName,
                      fromRep: risk.currentStanding.toFixed(2),
                      toRep: risk.projectedStanding.toFixed(2),
                      delta: risk.standingDelta.toFixed(2),
                      fromLl: risk.currentLoyaltyLevel,
                      toLl: risk.projectedLoyaltyLevel,
                      minRep: risk.requiredMinStanding.toFixed(2),
                    })}
                  </span>
                </div>
                {risk.recoveryTaskIds.length > 0 && (
                  <div class="nrc-derank-recovery">
                    <span class="nrc-text-muted nrc-text-xs">{t("derank.recoveryLabel")}</span>
                    {risk.recoveryTaskIds.map((rid) => {
                      const rq = taskIndex.taskById.get(rid);
                      return (
                        <button
                          key={rid}
                          type="button"
                          class="nrc-link-chip"
                          onClick={() => onSelectTask(rid)}
                        >
                          {rq ? getTaskDisplayTitle(rq) : rid}
                        </button>
                      );
                    })}
                  </div>
                )}
              </div>
            ))}
          </div>
        </section>
      )}

      {/* Choice Fork Comparison */}
      {choiceFork && choiceFork.options.length > 1 && (
        <section class="nrc-detail-section">
          <h3 class="nrc-section-heading">{t("fork.heading")}</h3>
          <div class="nrc-fork-grid">
            {choiceFork.options.map((opt) => {
              const isCurrent = opt.taskId === task.taskId;
              return (
                <button
                  key={opt.taskId}
                  type="button"
                  class={`nrc-fork-card ${isCurrent ? "is-current" : ""}`}
                  style={{ borderTopColor: opt.traderColor }}
                  onClick={() => onSelectTask(opt.taskId)}
                >
                  <div class="nrc-fork-card-head">
                    <strong class="nrc-fork-title">{opt.title}</strong>
                    {isCurrent && <span class="nrc-tag nrc-tag-kappa">{t("fork.current")}</span>}
                  </div>
                  <div class="nrc-fork-card-meta">
                    <span style={{ color: opt.traderColor }}>{opt.traderName}</span>
                    <TaskStatusBadge status={opt.status} compact />
                    <DerankRiskBadge risks={opt.derankRisks} compact />
                  </div>
                  {opt.standingDeltas.length > 0 && (
                    <div class="nrc-fork-deltas nrc-mono">
                      {opt.standingDeltas.map((sd) => (
                        <span
                          key={sd.traderId}
                          class={sd.delta < 0 ? "nrc-warn-text" : "nrc-ok-text"}
                        >
                          {sd.traderName}{" "}
                          {sd.delta > 0 ? `+${sd.delta.toFixed(2)}` : sd.delta.toFixed(2)}
                        </span>
                      ))}
                    </div>
                  )}
                  <div class="nrc-fork-foot nrc-mono nrc-text-muted">
                    <span>{t("fork.rewardsCount", { count: opt.rewards.length })}</span>
                    <span>
                      {opt.unlocksTaskIds.length > 0
                        ? t("fork.downstreamUnlocks", { count: opt.unlocksTaskIds.length })
                        : t("fork.noDownstream")}
                    </span>
                  </div>
                </button>
              );
            })}
          </div>
        </section>
      )}

      {nonTaskStartReqs.length > 0 && (
        <section class="nrc-detail-section">
          <h3 class="nrc-section-heading">{t("detail.startRequirements")}</h3>
          <div class="nrc-chip-wrap">
            {nonTaskStartReqs.map((req, idx) => {
              const label =
                req.kind === "Level"
                  ? t("detail.playerLevelReq", {
                      op: req.compareMethod ?? ">=",
                      value: req.value ?? "",
                    })
                  : req.kind === "TraderLoyalty"
                    ? t("detail.traderLlReq", {
                        trader:
                          taskIndex.traderById.get(req.traderId ?? "")?.name ?? req.traderId ?? "",
                        op: req.compareMethod ?? ">=",
                        value: req.value ?? "",
                      })
                    : req.kind === "TraderStanding"
                      ? t("detail.traderRepReq", {
                          trader:
                            taskIndex.traderById.get(req.traderId ?? "")?.name ??
                            req.traderId ??
                            "",
                          op: req.compareMethod ?? ">=",
                          value: req.value ?? "",
                        })
                      : `${req.kind} ${req.value ?? ""}`;
              return (
                <span key={idx} class="nrc-tag">
                  {label}
                </span>
              );
            })}
          </div>
        </section>
      )}

      {task.requiredKeys && task.requiredKeys.length > 0 && (
        <section class="nrc-detail-section">
          <h3 class="nrc-section-heading">
            {t("keys.detailHeading", { count: task.requiredKeys.length })}
          </h3>
          <div class="nrc-detail-keys-list">
            {task.requiredKeys.map((keyReq, idx) => {
              const owned = ownedKeyByTpl.get(keyReq.templateId.toLowerCase());
              const inPouchCount = owned?.inPouchCount ?? 0;
              const carriedCount = owned?.carriedCount ?? 0;
              const inStash = owned?.inStashCount ?? 0;
              const isReady = inPouchCount > 0 || carriedCount > 0;
              const statusPill =
                inPouchCount > 0
                  ? { className: "is-pouch", text: translate(locale, "keys.statusInPouch") }
                  : carriedCount > 0
                    ? {
                        className: "is-carried is-pouch",
                        text: translate(locale, "keys.statusCarried"),
                      }
                    : inStash > 0
                      ? {
                          className: "is-stash",
                          text: translate(locale, "keys.statusInStash", {
                            count: formatNumber(inStash, locale),
                          }),
                        }
                      : { className: "is-missing", text: translate(locale, "keys.statusMissing") };
              const keyOffers =
                !isReady && inStash === 0
                  ? evaluateTraderOffersForTpls([keyReq.templateId], {
                      traderOffers: state.meta?.traderOffers,
                      taskIndex,
                      statusMaps,
                      traderStatusById: state.traderStatusById,
                      inventoryStacks: state.inventoryStacks,
                      cashBalances: state.cashBalances,
                      localeCode: locale,
                    })
                  : [];
              const mapLabel =
                (keyReq.mapId ? taskIndex.mapById.get(keyReq.mapId)?.name : null) ?? keyReq.mapId;

              return (
                <div key={`${keyReq.templateId}-${idx}`} class="nrc-detail-key-row">
                  <div class="nrc-detail-key-main">
                    <div class="nrc-tag-row">
                      <strong>{keyReq.label}</strong>
                      {keyReq.room && (
                        <span class="nrc-text-xs nrc-text-secondary">{keyReq.room}</span>
                      )}
                      {mapLabel && <span class="nrc-tag">{mapLabel}</span>}
                      {keyReq.optional && <span class="nrc-tag">{t("keys.optional")}</span>}
                    </div>
                    <div class="nrc-tag-row">
                      {owned?.remainingUses !== null &&
                        owned?.remainingUses !== undefined &&
                        owned?.maxUses !== null &&
                        owned?.maxUses !== undefined && (
                          <span class="nrc-mono nrc-text-xs nrc-text-muted">
                            {t("keys.usesRemaining", {
                              remaining: formatNumber(owned.remainingUses, locale),
                              max: formatNumber(owned.maxUses, locale),
                            })}
                          </span>
                        )}
                      <span class={`nrc-tag nrc-key-status-badge ${statusPill.className}`}>
                        {statusPill.text}
                      </span>
                    </div>
                  </div>
                  {keyOffers.length > 0 && (
                    <TraderOffersBadge
                      offers={keyOffers}
                      cashBalances={state.cashBalances}
                      compact
                    />
                  )}
                </div>
              );
            })}
          </div>
        </section>
      )}

      <section class="nrc-detail-section">
        <h3 class="nrc-section-heading">
          {t("detail.objectivesHeading", { count: trackable.length })}
        </h3>
        {trackable.length === 0 ? (
          <p class="nrc-text-muted nrc-text-sm">{t("detail.noObjectives")}</p>
        ) : (
          <div class="nrc-obj-list">
            {trackable.map((obj, idx) => renderObjectiveItem(obj, idx))}
          </div>
        )}
      </section>

      {(task.failRules.length > 0 || task.failConditions.length > 0) && (
        <section class="nrc-detail-section">
          <h3 class="nrc-section-heading">{t("detail.failRulesHeading")}</h3>
          <ul class="nrc-fail-list">
            {task.failRules.map((rule, idx) => {
              const formatted = formatFailRuleLine(rule, taskIndex, t);
              const targetTaskId = formatted.targetTaskId;
              return (
                <li key={`${rule.rootConditionId}-${idx}`} class="nrc-fail-item">
                  <span class="nrc-fail-badge">{formatted.badge}</span>
                  {targetTaskId ? (
                    <button
                      type="button"
                      class="nrc-link-btn"
                      onClick={() => onSelectTask(targetTaskId)}
                    >
                      {formatted.text}
                    </button>
                  ) : (
                    <span>{formatted.text}</span>
                  )}
                </li>
              );
            })}
            {task.failRules.length === 0 &&
              task.failConditions.map((fc, idx) => (
                <li key={idx} class="nrc-fail-item">
                  <span class="nrc-fail-badge">{t("detail.failBadgeDefault")}</span>
                  <span>{fc.conditionText || t("detail.failConditionFallback")}</span>
                </li>
              ))}
          </ul>
        </section>
      )}

      <div class="nrc-detail-links-grid">
        <section class="nrc-detail-section">
          <h3 class="nrc-section-heading">
            {t("detail.prerequisitesHeading", { count: prereqLinks.length })}
          </h3>
          {prereqLinks.length === 0 ? (
            <p class="nrc-text-muted nrc-text-sm">{t("detail.noPrerequisites")}</p>
          ) : (
            <div class="nrc-task-link-list">
              {prereqLinks.map((link) => {
                const src = taskIndex.taskById.get(link.sourceTaskId);
                const srcTrader = src ? taskIndex.traderById.get(src.traderId) : null;
                const srcColor = src
                  ? (taskIndex.traderColorById.get(src.traderId) ?? "#64748b")
                  : "#64748b";
                const srcStatus = getTaskStatus(link.sourceTaskId, statusMaps);
                const delay = formatDurationSeconds(link.availableAfterSeconds);
                return (
                  <button
                    key={`${link.sourceTaskId}-${link.trigger}`}
                    type="button"
                    class="nrc-task-link-card"
                    onClick={() => onSelectTask(link.sourceTaskId)}
                  >
                    <span class="nrc-trader-dot" style={{ backgroundColor: srcColor }} />
                    <span class="nrc-task-link-title">
                      {src ? getTaskDisplayTitle(src) : link.sourceTaskId}
                    </span>
                    <span class="nrc-text-muted nrc-text-xs">{srcTrader?.name}</span>
                    <span class="nrc-trigger-pill">{formatTriggerLabel(link.trigger, locale)}</span>
                    {delay && <span class="nrc-timegate-pill">+{delay}</span>}
                    <TaskStatusBadge status={srcStatus} compact />
                  </button>
                );
              })}
            </div>
          )}
        </section>

        <section class="nrc-detail-section">
          <h3 class="nrc-section-heading">
            {t("detail.unlocksHeading", { count: followUpLinks.length })}
          </h3>
          {followUpLinks.length === 0 ? (
            <p class="nrc-text-muted nrc-text-sm">{t("detail.noUnlocks")}</p>
          ) : (
            <div class="nrc-task-link-list">
              {followUpLinks.map((link) => {
                const dst = taskIndex.taskById.get(link.targetTaskId);
                const dstTrader = dst ? taskIndex.traderById.get(dst.traderId) : null;
                const dstColor = dst
                  ? (taskIndex.traderColorById.get(dst.traderId) ?? "#64748b")
                  : "#64748b";
                const dstStatus = getTaskStatus(link.targetTaskId, statusMaps);
                const delay = formatDurationSeconds(link.availableAfterSeconds);
                return (
                  <button
                    key={`${link.targetTaskId}-${link.trigger}`}
                    type="button"
                    class="nrc-task-link-card"
                    onClick={() => onSelectTask(link.targetTaskId)}
                  >
                    <span class="nrc-trader-dot" style={{ backgroundColor: dstColor }} />
                    <span class="nrc-task-link-title">
                      {dst ? getTaskDisplayTitle(dst) : link.targetTaskId}
                    </span>
                    <span class="nrc-text-muted nrc-text-xs">{dstTrader?.name}</span>
                    <span class="nrc-trigger-pill">{formatTriggerLabel(link.trigger, locale)}</span>
                    {delay && <span class="nrc-timegate-pill">+{delay}</span>}
                    <TaskStatusBadge status={dstStatus} compact />
                  </button>
                );
              })}
            </div>
          )}
        </section>
      </div>

      {task.startingItems.length > 0 && (
        <section class="nrc-detail-section">
          <h3 class="nrc-section-heading">{t("detail.startingEquipment")}</h3>
          <RewardList
            rewards={task.startingItems}
            taskIndex={taskIndex}
            handbookByTpl={handbookByTpl}
            locale={locale}
            t={t}
            onSelectTask={onSelectTask}
          />
        </section>
      )}

      <section class="nrc-detail-section">
        <h3 class="nrc-section-heading">{t("detail.rewards")}</h3>
        <RewardList
          rewards={task.rewards}
          taskIndex={taskIndex}
          handbookByTpl={handbookByTpl}
          locale={locale}
          t={t}
          onSelectTask={onSelectTask}
        />
      </section>
    </div>
  );
}
