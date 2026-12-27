import type { JSX } from "preact";
import { useEffect, useMemo, useRef, useState } from "preact/hooks";
import { CraftSuggestionsBadge } from "../../components/CraftSuggestionsBadge";
import { PinTaskButton, TaskStatusBadge } from "../../components/StatusViews";
import { TraderOffersBadge } from "../../components/TraderOffersBadge";
import { isStackedSplitViewport } from "../../domain/breakpoints";
import { findCraftSuggestionsForTpls } from "../../domain/hideoutIntel";
import {
  computeGunsmithReadiness,
  evaluateGunsmithSpecPartRows,
  type GunsmithReadinessResult,
} from "../../domain/itemAllocation";
import {
  type BuiltTaskIndex,
  extractGunsmithTasks,
  formatDurationRangeSeconds,
  formatRewardAmount,
  type GunsmithGroup,
  getTaskDisplayTitle,
  getTaskStatus,
  isTaskActiveStatus,
  isTaskAvailableStatus,
  type LiveStatusMaps,
} from "../../domain/taskIndex";
import { type EvaluatedTraderOffer, evaluateTraderOffersForTpls } from "../../domain/traderOffers";
import { formatNumber, type Translator, translateWithFallback } from "../../i18n";
import { formatRewardDisplay } from "../../i18n/labels";
import { useTranslation } from "../../i18n/useTranslation";
import { appStore, useAppStore } from "../../state/store";
import {
  ObjectiveProgressState,
  type RequiredItemCategoryCountDto,
  type RequiredItemInventoryStackDto,
  type TaskNumericComparisonDto,
  TaskStatus,
  type TaskWeaponAssemblyRequirementDto,
} from "../../types/api";

function formatNumericComparison(c: TaskNumericComparisonDto | null, unit = ""): string {
  if (!c || c.value <= 0) return "";
  return `${c.compareMethod} ${c.value}${unit}`;
}

interface BuildSpecConstraint {
  key: string;
  label: string;
  value: string;
}

function extractTargetBuildSpecs(
  spec: TaskWeaponAssemblyRequirementDto,
  t: Translator
): BuildSpecConstraint[] {
  const rows: BuildSpecConstraint[] = [];
  const add = (key: string, label: string, comp: TaskNumericComparisonDto | null, unit = "") => {
    const val = formatNumericComparison(comp, unit);
    if (val) rows.push({ key, label, value: val });
  };

  add("dur", t("detail.specDurability"), spec.durability, "%");
  add("ergo", t("detail.specErgonomics"), spec.ergonomics);
  add("recoil", t("dashboard.recoilSum"), spec.recoil);
  add(
    "range",
    t("dashboard.gunsmithEffectiveDistance"),
    spec.effectiveDistance,
    ` ${t("detail.unitMeters")}`
  );
  add("acc", t("dashboard.gunsmithBaseAccuracy"), spec.baseAccuracy);
  add("weight", t("detail.specWeight"), spec.weight, ` ${t("detail.unitKg")}`);
  if (spec.width && spec.height && spec.width.value > 0 && spec.height.value > 0) {
    rows.push({
      key: "size",
      label: t("dashboard.maxSize"),
      value: t("detail.unitCells", {
        op: spec.width.compareMethod,
        w: spec.width.value,
        h: spec.height.value,
      }),
    });
  }
  add("mag", t("dashboard.magCapacity"), spec.magazineCapacity, ` ${t("detail.unitRounds")}`);
  add("vel", t("detail.specMuzzleVelocity"), spec.muzzleVelocity, ` ${t("detail.unitMps")}`);
  add("tac", t("detail.specEmptyTactical"), spec.emptyTacticalSlot);

  return rows;
}

function ReadinessBadge({
  readiness,
  t,
}: {
  readiness: GunsmithReadinessResult;
  t: Translator;
}): JSX.Element {
  const label =
    readiness.status === "ready"
      ? t("dashboard.readinessOwned", {
          owned: readiness.ownedCount,
          total: readiness.totalChecks,
        })
      : readiness.status === "partial"
        ? t("dashboard.readinessPartial", {
            owned: readiness.ownedCount,
            total: readiness.totalChecks,
          })
        : t("dashboard.readinessMissing", {
            owned: readiness.ownedCount,
            total: readiness.totalChecks,
          });

  return <span class={`nrc-readiness-badge is-${readiness.status} nrc-mono`}>{label}</span>;
}

function GunsmithOffersBlock({
  offers,
  locale,
  t,
}: {
  offers: readonly EvaluatedTraderOffer[];
  locale: string;
  t: Translator;
}): JSX.Element | null {
  if (offers.length === 0) return null;
  const allOutOfStock = offers.every((o) => o.readiness === "out_of_stock");
  const bundleOffers = offers.filter(
    (o) => o.readiness !== "out_of_stock" && Boolean(o.offer.bundleItemLabel?.trim())
  );
  const firstOffer = offers[0];
  const summaryPrice = firstOffer?.primaryCostText ? ` · ${firstOffer.primaryCostText}` : "";
  const summaryText = allOutOfStock
    ? `${translateWithFallback(t, "traderOffer.outOfStock", "Out of Stock")} · ${formatNumber(offers.length, locale)}${summaryPrice}`
    : offers.length === 1
      ? translateWithFallback(t, "detail.gunsmithBuySingle", "Buy · 1 offer{price}", {
          price: summaryPrice,
        })
      : translateWithFallback(t, "detail.gunsmithBuyMultiple", "Buy · {count} offers{price}", {
          count: formatNumber(offers.length, locale),
          price: summaryPrice,
        });
  return (
    <details class="nrc-gunsmith-offers-details">
      <summary class="nrc-gunsmith-offers-summary nrc-mono">
        <span>{summaryText}</span>
      </summary>
      <div class="nrc-gunsmith-check-offers">
        {bundleOffers.length > 0 && (
          <div class="nrc-tag-row">
            {bundleOffers.slice(0, 2).map((o) => (
              <span
                key={`bundle-${o.offer.traderId}-${o.offer.assortId}`}
                class="nrc-tag nrc-tag-synergy is-compact"
              >
                {o.offer.traderName} LL{formatNumber(o.offer.loyaltyLevel, locale)}:{" "}
                {o.offer.bundleItemLabel}
                {o.primaryCostText ? ` (${o.primaryCostText})` : ""}
              </span>
            ))}
          </div>
        )}
        <TraderOffersBadge offers={offers} compact />
      </div>
    </details>
  );
}

function formatGunsmithGroupLabel(group: GunsmithGroup, t: Translator): string {
  switch (group) {
    case "gunsmith_master":
      return t("dashboard.gunsmithGroupMaster");
    case "other":
      return t("dashboard.gunsmithGroupOther");
    default:
      return t("dashboard.gunsmithGroupStandard");
  }
}

export interface GunsmithTabProps {
  taskIndex: BuiltTaskIndex;
  statusMaps: LiveStatusMaps;
  inventoryStacks?: readonly RequiredItemInventoryStackDto[];
  categoryCounts?: Readonly<Record<string, RequiredItemCategoryCountDto>>;
  t: Translator;
}

type ReadinessFilter = "all" | "ready" | "missing";

export function GunsmithTab({
  taskIndex,
  statusMaps,
  inventoryStacks,
  categoryCounts,
  t,
}: GunsmithTabProps): JSX.Element {
  const { locale } = useTranslation();
  const state = useAppStore();
  const gunsmithTasks = useMemo(() => extractGunsmithTasks(taskIndex), [taskIndex]);
  const [readinessFilter, setReadinessFilter] = useState<ReadinessFilter>("all");
  const [hideCompleted, setHideCompleted] = useState(true);
  const [hideLocked, setHideLocked] = useState(true);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const detailPaneRef = useRef<HTMLDivElement>(null);
  const detailScrollRef = useRef<HTMLDivElement>(null);

  const assortmentUnlockByTpl = useMemo(() => {
    const map = new Map<string, { taskId: string; taskTitle: string }>();
    for (const q of taskIndex.allTasks) {
      const qTitle = getTaskDisplayTitle(q);
      for (const reward of q.rewards ?? []) {
        if (reward.type.trim().toLowerCase() !== "assortmentunlock") continue;
        const tpl = reward.sourceItemTpl?.trim().toLowerCase();
        if (tpl && !map.has(tpl)) {
          map.set(tpl, { taskId: q.taskId, taskTitle: qTitle });
        }
      }
    }
    return map;
  }, [taskIndex]);

  const enriched = useMemo(() => {
    return gunsmithTasks.map((entry) => ({
      entry,
      status: getTaskStatus(entry.task.taskId, statusMaps),
      readiness: computeGunsmithReadiness(entry, inventoryStacks, categoryCounts, statusMaps),
    }));
  }, [gunsmithTasks, statusMaps, inventoryStacks, categoryCounts]);

  const { nextUpTaskId, hiddenLockedCount } = useMemo(() => {
    if (!hideLocked) {
      return { nextUpTaskId: null as string | null, hiddenLockedCount: 0 };
    }
    const hasActiveOrAvailable = enriched.some(
      (item) => isTaskActiveStatus(item.status) || isTaskAvailableStatus(item.status)
    );
    const lockedItems = enriched.filter((item) => item.status === TaskStatus.Locked);
    if (lockedItems.length === 0) {
      return { nextUpTaskId: null as string | null, hiddenLockedCount: 0 };
    }
    if (hasActiveOrAvailable) {
      return { nextUpTaskId: null as string | null, hiddenLockedCount: lockedItems.length };
    }
    const groupRank = (g: GunsmithGroup): number =>
      g === "gunsmith" ? 0 : g === "gunsmith_master" ? 1 : 2;
    const sortedLocked = [...lockedItems].sort((a, b) => {
      const gDiff = groupRank(a.entry.group) - groupRank(b.entry.group);
      if (gDiff !== 0) return gDiff;
      const llA = a.entry.task.questPool?.loyaltyLevel ?? 99;
      const llB = b.entry.task.questPool?.loyaltyLevel ?? 99;
      if (llA !== llB) return llA - llB;
      const waveA = a.entry.task.questPool?.waveThreshold ?? 999;
      const waveB = b.entry.task.questPool?.waveThreshold ?? 999;
      if (waveA !== waveB) return waveA - waveB;
      const pA = a.entry.partNumber ?? Number.MAX_SAFE_INTEGER;
      const pB = b.entry.partNumber ?? Number.MAX_SAFE_INTEGER;
      if (pA !== pB) return pA - pB;
      return (a.entry.task.minLevel ?? 999) - (b.entry.task.minLevel ?? 999);
    });
    const nextUp = sortedLocked[0]?.entry.task.taskId ?? null;
    return {
      nextUpTaskId: nextUp,
      hiddenLockedCount: Math.max(0, lockedItems.length - (nextUp ? 1 : 0)),
    };
  }, [enriched, hideLocked]);

  const visibilityFiltered = useMemo(() => {
    return enriched.filter((item) => {
      if (hideCompleted && item.status === TaskStatus.Success) return false;
      if (
        hideLocked &&
        item.status === TaskStatus.Locked &&
        item.entry.task.taskId !== nextUpTaskId
      ) {
        return false;
      }
      return true;
    });
  }, [enriched, hideCompleted, hideLocked, nextUpTaskId]);

  const counts = useMemo(() => {
    let all = 0;
    let ready = 0;
    let missing = 0;
    for (const item of visibilityFiltered) {
      all++;
      if (item.readiness.status === "ready") ready++;
      else missing++;
    }
    return { all, ready, missing };
  }, [visibilityFiltered]);

  const filtered = useMemo(() => {
    return visibilityFiltered.filter((item) => {
      if (readinessFilter === "ready" && item.readiness.status !== "ready") return false;
      if (readinessFilter === "missing" && item.readiness.status === "ready") return false;
      return true;
    });
  }, [visibilityFiltered, readinessFilter]);

  useEffect(() => {
    if (selectedId && filtered.some((e) => e.entry.task.taskId === selectedId)) {
      return;
    }
    const firstActive =
      filtered.find((e) => isTaskActiveStatus(e.status)) ??
      filtered.find((e) => isTaskAvailableStatus(e.status)) ??
      filtered[0];
    setSelectedId(firstActive?.entry.task.taskId ?? null);
  }, [filtered, selectedId]);

  const activeItem =
    filtered.find((e) => e.entry.task.taskId === selectedId) ?? filtered[0] ?? null;

  useEffect(() => {
    if (detailScrollRef.current) {
      detailScrollRef.current.scrollTop = 0;
    }
  }, [activeItem?.entry.task.taskId]);

  const handleSelectTask = (taskId: string) => {
    setSelectedId(taskId);
    if (isStackedSplitViewport()) {
      detailPaneRef.current?.scrollIntoView?.({ behavior: "smooth", block: "nearest" });
    }
  };

  const activeChainIdx = activeItem
    ? enriched.findIndex((e) => e.entry.task.taskId === activeItem.entry.task.taskId)
    : -1;
  const prevChainItem = activeChainIdx > 0 ? enriched[activeChainIdx - 1] : null;
  const nextChainItem =
    activeChainIdx >= 0 && activeChainIdx < enriched.length - 1
      ? enriched[activeChainIdx + 1]
      : null;

  const task = activeItem?.entry.task;
  const rawTaskName = task?.taskName?.trim() ?? "";
  const cleanTaskName = /^[0-9a-f]{24}(?:[_\s]name)?$/i.test(rawTaskName) ? "" : rawTaskName;
  const wikiTitle =
    activeItem?.entry.group === "gunsmith_master" && activeItem.entry.partNumber
      ? `Gunsmith Master - Part ${activeItem.entry.partNumber}`
      : activeItem?.entry.group === "gunsmith" && activeItem.entry.partNumber
        ? `Gunsmith - Part ${activeItem.entry.partNumber}`
        : cleanTaskName || activeItem?.entry.title;
  const followUps = (task?.leadsTo ?? []).flatMap((link) => {
    const target = enriched.find((item) => item.entry.task.taskId === link.targetTaskId);
    return target ? [{ link, target }] : [];
  });
  const rewards = (task?.rewards ?? []).flatMap((reward, index) => {
    const kind = reward.type.trim().toLowerCase();
    const display = formatRewardDisplay(reward, locale);
    if (display.isOnAccept || ["task", "taskunlock", "questunlock"].includes(kind)) return [];
    const amount = formatRewardAmount(reward, locale);
    const text =
      kind === "experience"
        ? `${amount} ${display.typeLabel}`
        : /^[₽$€]/.test(amount)
          ? amount
          : [amount && `${amount} ×`, display.label].filter(Boolean).join(" ");
    return [{ index, text }];
  });

  const navigateToChainItem = (target: (typeof enriched)[number] | null) => {
    if (!target) return;
    if (hideCompleted && target.status === TaskStatus.Success) {
      setHideCompleted(false);
    }
    if (
      hideLocked &&
      target.status === TaskStatus.Locked &&
      target.entry.task.taskId !== nextUpTaskId
    ) {
      setHideLocked(false);
    }
    if (readinessFilter !== "all") {
      setReadinessFilter("all");
    }
    setSelectedId(target.entry.task.taskId);
  };

  if (gunsmithTasks.length === 0) {
    return (
      <div class="nrc-empty-state">
        <strong>{t("dashboard.noGunsmith")}</strong>
      </div>
    );
  }

  return (
    <div class="nrc-split-shell nrc-gunsmith-split">
      <div class="nrc-list-pane">
        <div class="nrc-panel-head">
          {t("dashboard.gunsmithBuilds", { count: filtered.length })}
        </div>
        <div class="nrc-filter-bar">
          <div class="nrc-segmented" role="group" aria-label={t("dashboard.tabGunsmith")}>
            <button
              type="button"
              class={`nrc-seg-btn ${readinessFilter === "all" ? "is-active" : ""}`}
              aria-pressed={readinessFilter === "all"}
              onClick={() => setReadinessFilter("all")}
            >
              {t("dashboard.gunsmithAll", { count: counts.all })}
            </button>
            <button
              type="button"
              class={`nrc-seg-btn ${readinessFilter === "ready" ? "is-active" : ""}`}
              aria-pressed={readinessFilter === "ready"}
              onClick={() => setReadinessFilter("ready")}
            >
              {t("dashboard.gunsmithHardwareOwned", { count: counts.ready })}
            </button>
            <button
              type="button"
              class={`nrc-seg-btn ${readinessFilter === "missing" ? "is-active" : ""}`}
              aria-pressed={readinessFilter === "missing"}
              onClick={() => setReadinessFilter("missing")}
            >
              {t("dashboard.gunsmithMissingParts", { count: counts.missing })}
            </button>
          </div>
          <div class="nrc-filter-toggles">
            <label class="nrc-toggle-chip">
              <input
                type="checkbox"
                checked={hideCompleted}
                onChange={(e) => setHideCompleted(e.currentTarget.checked)}
              />
              <span>{t("dashboard.gunsmithHideCompleted")}</span>
            </label>
            <label class="nrc-toggle-chip">
              <input
                type="checkbox"
                checked={hideLocked}
                onChange={(e) => setHideLocked(e.currentTarget.checked)}
              />
              <span>{t("dashboard.gunsmithHideLocked")}</span>
            </label>
          </div>
        </div>

        <div class="nrc-task-list-scroll">
          {filtered.length === 0 ? (
            <div class="nrc-empty-state">
              <strong>{t("dashboard.gunsmithEmptyFiltered")}</strong>
              <div class="nrc-tag-row">
                {(hideCompleted || hideLocked || readinessFilter !== "all") && (
                  <button
                    type="button"
                    class="nrc-btn nrc-btn-xs"
                    onClick={() => {
                      setHideCompleted(false);
                      setHideLocked(false);
                      setReadinessFilter("all");
                    }}
                  >
                    {t("dashboard.gunsmithShowAll")}
                  </button>
                )}
              </div>
            </div>
          ) : (
            filtered.map(({ entry, status, readiness }) => {
              const active = entry.task.taskId === activeItem?.entry.task.taskId;
              const isNextUp = entry.task.taskId === nextUpTaskId;
              return (
                <button
                  key={entry.task.taskId}
                  type="button"
                  aria-pressed={active}
                  class={`nrc-task-row ${active ? "is-active" : ""}`}
                  onClick={() => handleSelectTask(entry.task.taskId)}
                >
                  <div class="nrc-task-row-top">
                    <span class="nrc-task-row-title">{entry.title}</span>
                    <div class="nrc-tag-row">
                      {isNextUp && (
                        <span class="nrc-tag nrc-tag-delay is-compact">
                          {t("dashboard.gunsmithNextUp")}
                        </span>
                      )}
                      <TaskStatusBadge status={status} compact />
                    </div>
                  </div>
                  <div class="nrc-task-row-meta nrc-mono">
                    <span
                      class={`nrc-tag is-compact ${
                        entry.group === "gunsmith_master" ? "nrc-tag-kappa" : ""
                      }`}
                    >
                      {formatGunsmithGroupLabel(entry.group, t)}
                    </span>
                    <span>
                      {entry.task.minLevel !== null
                        ? t("common.levelPlus", { level: entry.task.minLevel })
                        : "Lv —"}
                    </span>
                    <ReadinessBadge readiness={readiness} t={t} />
                  </div>
                </button>
              );
            })
          )}
          {hideLocked && hiddenLockedCount > 0 && (
            <div class="nrc-gunsmith-list-footer nrc-text-muted nrc-text-xs">
              <span>
                {nextUpTaskId
                  ? t("dashboard.gunsmithNextUpNote", { count: hiddenLockedCount })
                  : t("dashboard.gunsmithLockedHiddenNote", { count: hiddenLockedCount })}
              </span>
            </div>
          )}
        </div>
      </div>

      <div class="nrc-detail-pane" ref={detailPaneRef}>
        {!activeItem ? (
          <div class="nrc-empty-state">
            <strong>{t("dashboard.gunsmithEmptyFiltered")}</strong>
            {(hideCompleted || hideLocked || readinessFilter !== "all") && (
              <div class="nrc-tag-row">
                <button
                  type="button"
                  class="nrc-btn nrc-btn-xs"
                  onClick={() => {
                    setHideCompleted(false);
                    setHideLocked(false);
                    setReadinessFilter("all");
                  }}
                >
                  {t("dashboard.gunsmithShowAll")}
                </button>
              </div>
            )}
          </div>
        ) : (
          <div class="nrc-detail-pane-scroll" ref={detailScrollRef}>
            {/* Build Sheet Header */}
            <div class="nrc-detail-hero">
              <div class="nrc-task-row-top">
                <div class="nrc-tag-row">
                  <h3 class="nrc-detail-title">{activeItem.entry.title}</h3>
                  <div class="nrc-gunsmith-nav">
                    <button
                      type="button"
                      class="nrc-btn nrc-btn-xs"
                      disabled={!prevChainItem}
                      title={prevChainItem?.entry.title}
                      onClick={() => navigateToChainItem(prevChainItem)}
                    >
                      {t("dashboard.gunsmithPrevPart")}
                    </button>
                    <button
                      type="button"
                      class="nrc-btn nrc-btn-xs"
                      disabled={!nextChainItem}
                      title={nextChainItem?.entry.title}
                      onClick={() => navigateToChainItem(nextChainItem)}
                    >
                      {t("dashboard.gunsmithNextPart")}
                    </button>
                  </div>
                  <span
                    class={`nrc-tag ${
                      activeItem.entry.group === "gunsmith_master" ? "nrc-tag-kappa" : ""
                    }`}
                  >
                    {formatGunsmithGroupLabel(activeItem.entry.group, t)}
                  </span>
                  {activeItem.entry.task.minLevel !== null && (
                    <span class="nrc-tag nrc-mono">
                      {t("common.levelPlus", { level: activeItem.entry.task.minLevel })}
                    </span>
                  )}
                </div>
                <div class="nrc-tag-row">
                  {activeItem.entry.task.taskId === nextUpTaskId && (
                    <span class="nrc-tag nrc-tag-delay">{t("dashboard.gunsmithNextUp")}</span>
                  )}
                  <ReadinessBadge readiness={activeItem.readiness} t={t} />
                  <TaskStatusBadge status={activeItem.status} />
                </div>
              </div>

              <div class="nrc-gunsmith-header-bar">
                <div class="nrc-detail-actions">
                  <PinTaskButton
                    taskId={activeItem.entry.task.taskId}
                    pinned={state.pinnedTaskIds.has(activeItem.entry.task.taskId)}
                    showLabel
                  />
                  <button
                    type="button"
                    class="nrc-btn nrc-btn-secondary"
                    onClick={() => appStore.openTaskDrawer(activeItem.entry.task.taskId)}
                  >
                    {t("dashboard.gunsmithOpenQuest")}
                  </button>
                  <button
                    type="button"
                    class="nrc-btn nrc-btn-primary"
                    onClick={() => appStore.focusTaskPath(activeItem.entry.task.taskId)}
                  >
                    {t("detail.focusPath")}
                  </button>
                  {task && !task.isModded && wikiTitle && (
                    <a
                      class="nrc-btn nrc-btn-secondary nrc-wiki-link"
                      href={`https://escapefromtarkov.fandom.com/wiki/${encodeURIComponent(wikiTitle.replace(/\s+/g, "_"))}`}
                      target="_blank"
                      rel="noopener noreferrer"
                      title={translateWithFallback(
                        t,
                        "detail.wikiTooltip",
                        "The live wiki may differ from SPT 5.0 or mod overrides."
                      )}
                    >
                      {translateWithFallback(t, "detail.wikiLink", "Wiki ↗")}
                    </a>
                  )}
                </div>
              </div>
            </div>

            {activeItem.entry.objectives.map((obj, idx) => {
              const live = statusMaps.objectiveById.get(obj.objectiveId);
              const done =
                activeItem.status === TaskStatus.Success ||
                live?.state === ObjectiveProgressState.Complete;
              const spec = obj.weaponAssembly;
              const objReadiness = spec
                ? computeGunsmithReadiness({ objectives: [obj] }, inventoryStacks, categoryCounts)
                : null;
              const specRows = spec
                ? evaluateGunsmithSpecPartRows(
                    spec,
                    objReadiness ?? inventoryStacks,
                    categoryCounts
                  )
                : null;
              const partRows =
                activeItem.readiness.partRowEvaluationsByObjectiveId?.[obj.objectiveId] ??
                specRows?.partRows ??
                [];
              const categoryRows =
                activeItem.readiness.categoryRowEvaluationsByObjectiveId?.[obj.objectiveId] ??
                specRows?.categoryRows ??
                [];
              const specConstraints = spec ? extractTargetBuildSpecs(spec, t) : [];

              const weaponTpls = spec?.targetItemTpls ?? [];
              const weaponLabels =
                spec?.targetItemLabels && spec.targetItemLabels.length > 0
                  ? spec.targetItemLabels
                  : weaponTpls;
              const isMultiWeaponOrGroup = weaponLabels.length > 1;
              const anyBaseWeaponOwned = Boolean(objReadiness?.weaponOwned);

              return (
                <div key={obj.objectiveId || idx} class="nrc-gunsmith-sheet">
                  <div class="nrc-obj-card">
                    <div class="nrc-obj-top">
                      <span class={`nrc-obj-glyph ${done ? "is-complete" : ""}`}>
                        {done ? "✓" : "·"}
                      </span>
                      <div class="nrc-obj-text">
                        {obj.conditionText || t("dashboard.buildWeaponFallback")}
                      </div>
                    </div>
                  </div>

                  {spec && (
                    <div class="nrc-gunsmith-workbench">
                      <section class="nrc-gunsmith-section nrc-gunsmith-parts-col">
                        <h4 class="nrc-section-heading">
                          {t("dashboard.gunsmithHardwareHeading")}
                        </h4>

                        <div class="nrc-gunsmith-checklist">
                          {weaponLabels.length > 0 && (
                            <div class="nrc-gunsmith-group">
                              <div class="nrc-gunsmith-group-label">
                                {t("dashboard.gunsmithBaseWeapon")}
                                {isMultiWeaponOrGroup
                                  ? ` (${translateWithFallback(t, "dashboard.gunsmithAnyOne", "any 1")})`
                                  : ""}
                              </div>
                              <div class="nrc-gunsmith-check-items">
                                {weaponLabels.map((lbl, wIdx) => {
                                  const tpl = weaponTpls[wIdx] ?? "";
                                  const owned =
                                    tpl && objReadiness
                                      ? (objReadiness.partOwnedByTpl[tpl] ?? 0)
                                      : 0;
                                  const equipped =
                                    tpl && objReadiness
                                      ? (objReadiness.partEquippedByTpl[tpl] ?? 0)
                                      : 0;
                                  const hasIt = owned > 0;
                                  const currentDurability = (
                                    state.stashWeaponDurabilities ?? []
                                  ).reduce<number | null>(
                                    (best, weapon) =>
                                      weapon.templateId.toLowerCase() === tpl.toLowerCase()
                                        ? Math.max(best ?? 0, weapon.durability)
                                        : best,
                                    null
                                  );
                                  // Stash stacks already normalize against the template's original maximum.
                                  const durability =
                                    currentDurability === null
                                      ? null
                                      : ((inventoryStacks ?? state.inventoryStacks ?? []).reduce<
                                          number | null
                                        >(
                                          (best, stack) =>
                                            stack.templateId.toLowerCase() === tpl.toLowerCase() &&
                                            stack.count > (stack.carriedCount ?? 0) &&
                                            stack.durabilityPercent != null
                                              ? Math.max(best ?? 0, stack.durabilityPercent)
                                              : best,
                                          null
                                        ) ?? currentDurability);
                                  const minDurability = spec.durability?.value ?? 0;
                                  const meetsDurability =
                                    durability !== null && durability >= minDurability;
                                  const groupSatisfied = isMultiWeaponOrGroup
                                    ? anyBaseWeaponOwned
                                    : hasIt;
                                  const isAlternativeSatisfied =
                                    isMultiWeaponOrGroup && groupSatisfied && !hasIt;
                                  const craftSuggestions =
                                    !groupSatisfied && tpl
                                      ? findCraftSuggestionsForTpls(
                                          [tpl],
                                          state.hideoutProgress,
                                          taskIndex,
                                          statusMaps
                                        )
                                      : [];
                                  const unlockTask =
                                    !groupSatisfied && tpl
                                      ? assortmentUnlockByTpl.get(tpl.trim().toLowerCase())
                                      : undefined;
                                  const traderOffers =
                                    !groupSatisfied && tpl
                                      ? evaluateTraderOffersForTpls([tpl], {
                                          traderOffers: state.meta?.traderOffers,
                                          taskIndex,
                                          statusMaps,
                                          traderStatusById: state.traderStatusById,
                                          inventoryStacks: inventoryStacks ?? state.inventoryStacks,
                                          cashBalances: state.cashBalances,
                                          localeCode: locale,
                                        })
                                      : [];

                                  return (
                                    <div key={`w-${tpl || lbl}-${wIdx}`}>
                                      {isMultiWeaponOrGroup && wIdx > 0 && (
                                        <div class="nrc-gunsmith-or-divider nrc-mono nrc-text-xs nrc-text-muted">
                                          {t("common.or").toUpperCase()}
                                        </div>
                                      )}
                                      <div
                                        class={`nrc-gunsmith-check-row ${
                                          hasIt
                                            ? "is-owned"
                                            : isAlternativeSatisfied
                                              ? "is-owned is-alternative-satisfied"
                                              : "is-missing"
                                        }`}
                                      >
                                        <span class="nrc-gunsmith-check-main">
                                          <span class="nrc-mono">
                                            {hasIt ? "✓" : isAlternativeSatisfied ? "○" : "·"}
                                          </span>
                                          <strong>{lbl}</strong>
                                        </span>
                                        <div class="nrc-tag-row">
                                          {durability !== null && (
                                            <span
                                              class={`nrc-tag is-compact nrc-mono ${meetsDurability ? "" : "nrc-warn-text"}`}
                                            >
                                              {formatNumber(Math.floor(durability), locale)}% dur
                                              {minDurability > 0 &&
                                                (meetsDurability
                                                  ? " ✓"
                                                  : ` (below ${formatNumber(minDurability, locale)}% min)`)}
                                            </span>
                                          )}
                                          {isAlternativeSatisfied && (
                                            <span class="nrc-tag is-compact">
                                              {translateWithFallback(
                                                t,
                                                "dashboard.gunsmithAlternativeSatisfied",
                                                "Alternative satisfied"
                                              )}
                                            </span>
                                          )}
                                          {!groupSatisfied && craftSuggestions.length > 0 && (
                                            <CraftSuggestionsBadge
                                              suggestions={craftSuggestions}
                                              compact
                                            />
                                          )}
                                          {!groupSatisfied && unlockTask && (
                                            <button
                                              type="button"
                                              class="nrc-link-chip"
                                              onClick={() =>
                                                appStore.openTaskDrawer(unlockTask.taskId)
                                              }
                                            >
                                              {t("dashboard.gunsmithUnlockVia", {
                                                quest: unlockTask.taskTitle,
                                              })}
                                            </button>
                                          )}
                                          {equipped > 0 && (
                                            <span class="nrc-equipped-pill nrc-mono">
                                              {t("dashboard.gunsmithEquippedPill", {
                                                count: formatNumber(equipped, locale),
                                              })}
                                            </span>
                                          )}
                                          <span
                                            class={`nrc-stash-tag nrc-mono ${
                                              hasIt
                                                ? "is-owned"
                                                : isAlternativeSatisfied
                                                  ? ""
                                                  : "is-missing"
                                            }`}
                                          >
                                            {t("dashboard.gunsmithOwnedRatio", {
                                              owned: formatNumber(owned, locale),
                                              needed: formatNumber(1, locale),
                                            })}
                                          </span>
                                        </div>
                                        {!groupSatisfied && traderOffers.length > 0 && (
                                          <GunsmithOffersBlock
                                            offers={traderOffers}
                                            locale={locale}
                                            t={t}
                                          />
                                        )}
                                      </div>
                                    </div>
                                  );
                                })}
                              </div>
                            </div>
                          )}

                          {partRows.length > 0 && (
                            <div class="nrc-gunsmith-group">
                              <div class="nrc-gunsmith-group-label">
                                {t("dashboard.gunsmithAttachments")}
                              </div>
                              <div class="nrc-gunsmith-check-items">
                                {partRows.map((row) => {
                                  const tpl = row.tpl;
                                  const hasIt = row.satisfied;
                                  const craftSuggestions =
                                    !hasIt && tpl
                                      ? findCraftSuggestionsForTpls(
                                          [tpl],
                                          state.hideoutProgress,
                                          taskIndex,
                                          statusMaps
                                        )
                                      : [];
                                  const unlockTask =
                                    !hasIt && tpl
                                      ? assortmentUnlockByTpl.get(tpl.trim().toLowerCase())
                                      : undefined;
                                  const traderOffers =
                                    !hasIt && tpl
                                      ? evaluateTraderOffersForTpls([tpl], {
                                          traderOffers: state.meta?.traderOffers,
                                          taskIndex,
                                          statusMaps,
                                          traderStatusById: state.traderStatusById,
                                          inventoryStacks: inventoryStacks ?? state.inventoryStacks,
                                          cashBalances: state.cashBalances,
                                          localeCode: locale,
                                        })
                                      : [];

                                  return (
                                    <div
                                      key={`p-${tpl || row.label}-${row.index}`}
                                      class={`nrc-gunsmith-check-row ${hasIt ? "is-owned" : "is-missing"}`}
                                    >
                                      <span class="nrc-gunsmith-check-main">
                                        <span class="nrc-mono">{hasIt ? "✓" : "·"}</span>
                                        <span>{row.label}</span>
                                      </span>
                                      <div class="nrc-tag-row">
                                        {craftSuggestions.length > 0 && (
                                          <CraftSuggestionsBadge
                                            suggestions={craftSuggestions}
                                            compact
                                          />
                                        )}
                                        {unlockTask && (
                                          <button
                                            type="button"
                                            class="nrc-link-chip"
                                            onClick={() =>
                                              appStore.openTaskDrawer(unlockTask.taskId)
                                            }
                                          >
                                            {t("dashboard.gunsmithUnlockVia", {
                                              quest: unlockTask.taskTitle,
                                            })}
                                          </button>
                                        )}
                                        {row.allocatedEquippedCount > 0 && (
                                          <span class="nrc-equipped-pill nrc-mono">
                                            {t("dashboard.gunsmithEquippedPill", {
                                              count: formatNumber(
                                                row.allocatedEquippedCount,
                                                locale
                                              ),
                                            })}
                                          </span>
                                        )}
                                        <span
                                          class={`nrc-stash-tag nrc-mono ${hasIt ? "is-owned" : "is-missing"}`}
                                        >
                                          {t("dashboard.gunsmithOwnedRatio", {
                                            owned: formatNumber(row.allocatedCount, locale),
                                            needed: formatNumber(row.requiredCount, locale),
                                          })}
                                        </span>
                                      </div>
                                      {!hasIt && traderOffers.length > 0 && (
                                        <GunsmithOffersBlock
                                          offers={traderOffers}
                                          locale={locale}
                                          t={t}
                                        />
                                      )}
                                    </div>
                                  );
                                })}
                              </div>
                            </div>
                          )}

                          {categoryRows.length > 0 && (
                            <div class="nrc-gunsmith-group">
                              <div class="nrc-gunsmith-group-label">
                                {t("dashboard.gunsmithCategories")}
                              </div>
                              <div class="nrc-gunsmith-check-items">
                                {categoryRows.map((row) => {
                                  const hasIt = row.satisfied;
                                  const matches =
                                    state.categoryMatchedItemNames?.[row.categoryId] ??
                                    state.categoryMatchedItemNames?.[row.categoryId.toLowerCase()];
                                  return (
                                    <div
                                      key={`c-${row.categoryId || row.label}-${row.index}`}
                                      class={`nrc-gunsmith-check-row ${hasIt ? "is-owned" : "is-missing"}`}
                                    >
                                      <span class="nrc-gunsmith-check-main">
                                        <span class="nrc-mono">{hasIt ? "✓" : "·"}</span>
                                        <span>
                                          {row.label}
                                          {matches?.length ? ` — ${matches.join(", ")}` : ""}
                                        </span>
                                      </span>
                                      <span
                                        class={`nrc-stash-tag nrc-mono ${hasIt ? "is-owned" : "is-missing"}`}
                                      >
                                        {t("dashboard.gunsmithOwnedRatio", {
                                          owned: formatNumber(row.allocatedCount, locale),
                                          needed: formatNumber(row.requiredCount, locale),
                                        })}
                                      </span>
                                    </div>
                                  );
                                })}
                              </div>
                            </div>
                          )}
                        </div>
                      </section>

                      <div class="nrc-gunsmith-specs-col">
                        <section class="nrc-gunsmith-section">
                          <h4 class="nrc-section-heading">{t("dashboard.gunsmithSpecsHeading")}</h4>

                          {specConstraints.length === 0 ? (
                            <p class="nrc-text-muted nrc-text-sm">
                              {t("dashboard.gunsmithNoSpecs")}
                            </p>
                          ) : (
                            <div class="nrc-gunsmith-specs-grid">
                              {specConstraints.map((row) => (
                                <div key={row.key} class="nrc-gunsmith-spec-card">
                                  <span class="nrc-spec-label">{row.label}</span>
                                  <strong class="nrc-spec-val nrc-mono">{row.value}</strong>
                                </div>
                              ))}
                            </div>
                          )}
                        </section>

                        {idx === activeItem.entry.objectives.length - 1 &&
                          (rewards.length > 0 || followUps.length > 0) && (
                            <section class="nrc-gunsmith-section">
                              <h4 class="nrc-section-heading">Rewards &amp; Next</h4>
                              <div class="nrc-tag-row">
                                {rewards.map(({ index, text }) => (
                                  <span key={index} class="nrc-tag is-compact">
                                    {text}
                                  </span>
                                ))}
                                {followUps.map(({ link, target }) => {
                                  const delay = formatDurationRangeSeconds(
                                    link.availableAfterSeconds ??
                                      target.entry.task.acceptDelaySecondsMin,
                                    link.availableAfterSecondsMax ??
                                      target.entry.task.acceptDelaySecondsMax
                                  );
                                  return (
                                    <button
                                      type="button"
                                      key={link.targetTaskId}
                                      class="nrc-link-chip"
                                      onClick={() => navigateToChainItem(target)}
                                    >
                                      Next: {target.entry.title}
                                      {delay && ` · ${delay}`}
                                    </button>
                                  );
                                })}
                              </div>
                            </section>
                          )}
                      </div>
                    </div>
                  )}
                </div>
              );
            })}
            <p class="nrc-text-muted nrc-text-xs">{t("dashboard.gunsmithStatsNotice")}</p>
          </div>
        )}
      </div>
    </div>
  );
}
