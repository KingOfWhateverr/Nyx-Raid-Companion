import type { JSX } from "preact";
import { memo } from "preact/compat";
import { useCallback, useEffect, useMemo, useRef, useState } from "preact/hooks";
import { addCatalogLabels, WatchItemButton } from "../../components/CommandSearchModal";
import { CraftSuggestionsBadge } from "../../components/CraftSuggestionsBadge";
import { FirBadge } from "../../components/StatusViews";
import { TraderOffersBadge } from "../../components/TraderOffersBadge";
import { isStackedSplitViewport } from "../../domain/breakpoints";
import {
  evaluateGroupKeepVerdict,
  filterHideoutProgressByLookahead,
  findCraftSuggestionsForTpls,
  type ItemKeepVerdict,
  prepareKeepVerdictReservation,
  projectGroupKeepVerdict,
  projectItemKeepVerdict,
} from "../../domain/hideoutIntel";
import {
  type AllocationSourceTier,
  buildItemAllocations,
  collectActiveStoryItemRequirements,
  formatItemGroupTitle,
  getStackEquippedCount,
  type ItemAllocationCommitment,
  type ItemAllocationGroup,
  isHandInObjectiveType,
  stackMatchesQualifiers,
} from "../../domain/itemAllocation";
import { buildItemLabelsByTpl } from "../../domain/liveLoadout";
import type { BuiltTaskIndex, LiveStatusMaps } from "../../domain/taskIndex";
import { evaluateTraderOffersForTpls } from "../../domain/traderOffers";
import { formatNumber, type Translator, translateWithFallback } from "../../i18n";
import { appStore, useAppStore } from "../../state/store";
import type {
  HideoutProgressResponseDto,
  ItemHandbookEntryDto,
  RequiredItemInventoryStackDto,
} from "../../types/api";
import { clampPercent } from "./dashboardUtils";

export interface RequiredItemsTabProps {
  taskIndex: BuiltTaskIndex;
  statusMaps: LiveStatusMaps;
  inventoryStacks: readonly RequiredItemInventoryStackDto[];
  hideoutProgress: HideoutProgressResponseDto | null;
  locale: string;
  t: Translator;
}

type LookaheadSteps = 1 | 2 | 3 | 4;
type ItemsSource = "all" | "tasks" | "hideout" | "story";
type ItemsTypeFilter = "all" | "items" | "currency";
type ItemsSortMode = "default" | "rub_value";

const PAGE_SIZE = 80;

function ItemIcon({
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

function resolveGroupIconUrl(
  group: ItemAllocationGroup,
  handbookByTpl: ReadonlyMap<string, ItemHandbookEntryDto>
): string | null {
  for (const tpl of group.targetItemTpls) {
    const iconUrl = handbookByTpl.get(tpl.trim().toLowerCase())?.iconUrl;
    if (iconUrl) return iconUrl;
  }
  return null;
}

function hasSurplus(verdict: ItemKeepVerdict): boolean {
  return (
    verdict.surplusTotal > 0 || (verdict.verdict === "safe_to_sell" && verdict.inStashTotal > 0)
  );
}

function estimateSurplusValue(
  group: ItemAllocationGroup,
  surplusTotal: number,
  stacksByTpl: ReadonlyMap<string, readonly RequiredItemInventoryStackDto[]>,
  handbookByTpl: ReadonlyMap<string, ItemHandbookEntryDto>
): number {
  if (surplusTotal <= 0) return 0;
  const tplSet = new Set(group.targetItemTpls.map((tpl) => tpl.trim().toLowerCase()));
  if (tplSet.size === 1) {
    const [tpl] = tplSet;
    return surplusTotal * (handbookByTpl.get(tpl)?.priceRub ?? 0);
  }

  // AnyOf verdicts report a shared count. Weight the estimate by matching, unequipped stock.
  let ownedCount = 0;
  let ownedValue = 0;
  for (const tpl of tplSet) {
    for (const stack of stacksByTpl.get(tpl) ?? []) {
      if (!stackMatchesQualifiers(tplSet, group.qualifiers, stack)) continue;
      const count = Math.max(0, stack.count - getStackEquippedCount(stack));
      const price = handbookByTpl.get(tpl)?.priceRub ?? 0;
      ownedCount += count;
      ownedValue += count * price;
    }
  }
  return ownedCount > 0 ? (surplusTotal * ownedValue) / ownedCount : 0;
}

function recomputeGroupFromCommitments(
  base: Pick<
    ItemAllocationGroup,
    | "key"
    | "title"
    | "isCurrency"
    | "targetItemTpls"
    | "targetItemLabels"
    | "qualifiers"
    | "inStashTotal"
    | "inStashFir"
    | "equippedTotal"
    | "equippedFir"
  >,
  commitments: readonly ItemAllocationCommitment[]
): ItemAllocationGroup {
  let totalNeeded = 0;
  let firNeeded = 0;
  let nonFirNeeded = 0;
  let taskNeeded = 0;
  let hideoutNeeded = 0;
  let storyNeeded = 0;
  let allocatedTotal = 0;
  let shortageTotal = 0;
  let activeNeeded = 0;
  let activeAllocated = 0;
  let activeShortage = 0;

  for (const c of commitments) {
    totalNeeded += c.remainingNeeded;
    if (c.foundInRaid) firNeeded += c.remainingNeeded;
    else nonFirNeeded += c.remainingNeeded;
    if (c.source === "task") taskNeeded += c.remainingNeeded;
    else if (c.source === "hideout") hideoutNeeded += c.remainingNeeded;
    else if (c.source === "story") storyNeeded += c.remainingNeeded;
    allocatedTotal += c.allocatedFromStash;
    shortageTotal += c.shortage;
    if (c.tier === "active") {
      activeNeeded += c.remainingNeeded;
      activeAllocated += c.allocatedFromStash;
      activeShortage += c.shortage;
    }
  }

  const contendingSourceCount =
    (taskNeeded > 0 ? 1 : 0) + (hideoutNeeded > 0 ? 1 : 0) + (storyNeeded > 0 ? 1 : 0);

  return {
    key: base.key,
    title: base.title,
    isCurrency: base.isCurrency,
    targetItemTpls: base.targetItemTpls,
    targetItemLabels: base.targetItemLabels,
    qualifiers: base.qualifiers,
    hasFirRequirement: commitments.some((c) => c.foundInRaid && c.remainingNeeded > 0),
    hasKappaRequirement: commitments.some((c) => c.isKappaRequired),
    hasActiveRequirement: commitments.some((c) => c.tier === "active" && c.remainingNeeded > 0),
    hasTaskSource: commitments.some((c) => c.source === "task"),
    hasHideoutSource: commitments.some((c) => c.source === "hideout"),
    hasStorySource: commitments.some((c) => c.source === "story"),
    totalNeeded,
    firNeeded,
    nonFirNeeded,
    taskNeeded,
    hideoutNeeded,
    storyNeeded,
    isContended: contendingSourceCount >= 2 && shortageTotal > 0,
    inStashTotal: base.inStashTotal,
    inStashFir: base.inStashFir,
    equippedTotal: base.equippedTotal,
    equippedFir: base.equippedFir,
    allocatedTotal,
    shortageTotal,
    activeNeeded,
    activeAllocated,
    activeShortage,
    commitments: [...commitments],
  };
}

const isHandInReadyGroup = (group: ItemAllocationGroup): boolean =>
  group.inStashTotal > 0 &&
  !group.commitments.some(
    (c) => (c.source === "task" || c.source === "story") && c.tier === "active" && c.shortage > 0
  ) &&
  group.commitments.some(
    (c) =>
      (c.source === "task" || c.source === "story") &&
      c.tier === "active" &&
      isHandInObjectiveType(c.objectiveType) &&
      c.remainingNeeded > 0
  );

const ItemRow = memo(function ItemRow({
  group,
  active,
  iconUrl,
  surplusValueRub,
  handleSelectRow,
  locale,
  t,
}: {
  group: ItemAllocationGroup;
  active: boolean;
  iconUrl: string | null;
  surplusValueRub: number;
  handleSelectRow: (key: string) => void;
  locale: string;
  t: Translator;
}) {
  const coveredPct = clampPercent(group.allocatedTotal, group.totalNeeded, 100);
  return (
    <button
      type="button"
      class={`nrc-item-row ${active ? "is-active" : ""} ${group.shortageTotal === 0 ? "is-covered" : ""}`}
      onClick={() => handleSelectRow(group.key)}
    >
      <div class="nrc-task-row-top nrc-item-row-head">
        <span class="nrc-task-row-title nrc-item-row-title">
          <ItemIcon iconUrl={iconUrl} />
          <span class="nrc-item-row-name">{formatItemGroupTitle(group, locale)}</span>
        </span>
        {group.shortageTotal > 0 ? (
          <span class="nrc-shortage-badge nrc-mono">
            -{formatNumber(group.shortageTotal, locale)}
          </span>
        ) : (
          <span class="nrc-covered-badge">{t("dashboard.ready")}</span>
        )}
      </div>
      {(group.hasStorySource ||
        isHandInReadyGroup(group) ||
        group.isContended ||
        group.hasFirRequirement) && (
        <div class="nrc-tag-row nrc-item-row-badges">
          {group.hasStorySource && (
            <span class="nrc-tag nrc-story-source-badge is-compact">
              {t("dashboard.sourceStoryShort")}
            </span>
          )}
          {isHandInReadyGroup(group) && (
            <span class="nrc-tag nrc-tag-handin is-compact">{t("handIn.readyLabel")}</span>
          )}
          {group.isContended && (
            <span class="nrc-contended-badge" title={t("dashboard.sharedTooltip")}>
              {t("dashboard.sharedBadge")}
            </span>
          )}
          {group.hasFirRequirement && <FirBadge />}
        </div>
      )}
      <div class="nrc-item-row-metrics nrc-mono">
        <span>
          {t("dashboard.needCount", {
            count: formatNumber(group.totalNeeded, locale),
          })}
        </span>
        <span>
          {group.firNeeded === 0
            ? t("items.stashGeneric", {
                count: formatNumber(group.inStashTotal, locale),
              })
            : `${t("dashboard.stashCount", {
                count: formatNumber(group.inStashTotal, locale),
              })}${t("dashboard.stashFirSuffix", {
                count: formatNumber(group.inStashFir, locale),
              })}`}
        </span>
        {surplusValueRub > 0 && (
          <span class="nrc-ok-text">
            {t("items.surplusValueEst", {
              value: `₽${formatNumber(Math.round(surplusValueRub), locale)}`,
            })}
          </span>
        )}
      </div>
      {group.isContended && (
        <div class="nrc-contended-split nrc-mono">
          {t("dashboard.contendedSplit", {
            quest: formatNumber(group.taskNeeded, locale),
            hideout: formatNumber(group.hideoutNeeded, locale),
            stash: formatNumber(group.inStashFir, locale),
          })}
          {(group.storyNeeded ?? 0) > 0 &&
            ` · ${t("dashboard.sourceStoryShort")}: ${formatNumber(group.storyNeeded ?? 0, locale)}`}
        </div>
      )}
      <div class="nrc-progress-track is-thin">
        <div
          class={`nrc-progress-fill ${group.shortageTotal === 0 ? "is-complete" : ""}`}
          style={{ width: `${coveredPct}%` }}
        />
      </div>
    </button>
  );
});

export function RequiredItemsTab({
  taskIndex,
  statusMaps,
  inventoryStacks,
  hideoutProgress,
  locale,
  t,
}: RequiredItemsTabProps): JSX.Element {
  const state = useAppStore();
  const allocationPriority = state.allocationPriority;
  const includeRepeatables = state.includeRepeatablesInItems;
  const repeatableTasks = state.repeatableTasks;
  const pinnedTaskIds = state.pinnedTaskIds;
  const pinnedHideoutTargets = state.pinnedHideoutTargets;
  const pinnedCraftIds = state.pinnedCraftIds;
  const storyIndex = state.storyIndex;
  const storyStatus = state.storyStatus;

  const hasActiveStoryItems = useMemo(
    () => collectActiveStoryItemRequirements(storyIndex, storyStatus).length > 0,
    [storyIndex, storyStatus]
  );

  const [search, setSearch] = useState("");
  const [watchQuery, setWatchQuery] = useState<string | null>(null);
  const [lookaheadSteps, setLookaheadSteps] = useState<LookaheadSteps>(1);
  const [pinnedScope, setPinnedScope] = useState(false);
  const [sourceFilter, setSourceFilter] = useState<ItemsSource>("all");
  const [typeFilter, setTypeFilter] = useState<ItemsTypeFilter>("all");
  const [firOnly, setFirOnly] = useState(false);
  const [shortageOnly, setShortageOnly] = useState(false);
  const [surplusOnly, setSurplusOnly] = useState(false);
  const [sharedOnly, setSharedOnly] = useState(false);
  const [sortMode, setSortMode] = useState<ItemsSortMode>("default");
  const [selectedKey, setSelectedKey] = useState<string | null>(null);
  const [selectedZeroDemandTpl, setSelectedZeroDemandTpl] = useState<string | null>(null);
  const [repeatableFallbackGroup, setRepeatableFallbackGroup] =
    useState<ItemAllocationGroup | null>(null);
  const [acceptedExpanded, setAcceptedExpanded] = useState(false);
  const [acceptedSearch, setAcceptedSearch] = useState("");
  const listScrollRef = useRef<HTMLDivElement>(null);
  const detailPaneRef = useRef<HTMLDivElement>(null);
  const detailScrollRef = useRef<HTMLDivElement>(null);

  const isMaxScope = !pinnedScope && lookaheadSteps >= 4;
  const isLookaheadLimited = !pinnedScope && lookaheadSteps < 4;

  const handleSelectLookahead = (steps: LookaheadSteps) => {
    setPinnedScope(false);
    setLookaheadSteps(steps);
  };

  const handleTogglePinnedScope = () => {
    setPinnedScope((prev) => {
      const next = !prev;
      if (next && sourceFilter === "story") {
        setSourceFilter("all");
      }
      return next;
    });
  };

  useEffect(() => {
    if (pinnedScope && sourceFilter === "story") {
      setSourceFilter("all");
    }
  }, [pinnedScope, sourceFilter]);

  const handleSourceChange = (nextSource: ItemsSource) => {
    if (pinnedScope && nextSource === "story") {
      setSourceFilter("all");
      return;
    }
    setSourceFilter(nextSource);
    if (nextSource !== "all") {
      setSharedOnly(false);
    }
  };

  const resetFilters = () => {
    setLookaheadSteps(1);
    setPinnedScope(false);
    setSourceFilter("all");
    setTypeFilter("all");
    setFirOnly(false);
    setShortageOnly(false);
    setSurplusOnly(false);
    setSharedOnly(false);
    setSortMode("default");
    setSearch("");
  };

  const hasFilterOverrides =
    lookaheadSteps !== 1 ||
    pinnedScope ||
    sourceFilter !== "all" ||
    typeFilter !== "all" ||
    firOnly ||
    shortageOnly ||
    surplusOnly ||
    sharedOnly ||
    sortMode !== "default" ||
    search.trim().length > 0;

  const scopedHideoutProgress = useMemo<HideoutProgressResponseDto | null>(
    () =>
      filterHideoutProgressByLookahead(hideoutProgress, {
        lookaheadSteps: isMaxScope ? 4 : lookaheadSteps,
        pinnedScope,
        pinnedHideoutTargets,
      }),
    [hideoutProgress, isMaxScope, pinnedScope, lookaheadSteps, pinnedHideoutTargets]
  );

  const fullAllocation = useMemo(
    () =>
      buildItemAllocations(taskIndex, statusMaps, inventoryStacks, hideoutProgress, {
        priorityMode: allocationPriority,
        sourceFilter: "all",
        nextHideoutStageOnly: false,
        includeRepeatables,
        repeatableTasks,
        includeStory: true,
        storyIndex,
        storyStatus,
        pinnedOnly: false,
        pinnedTaskIds,
        pinnedCraftIds,
      }),
    [
      taskIndex,
      statusMaps,
      inventoryStacks,
      hideoutProgress,
      allocationPriority,
      includeRepeatables,
      repeatableTasks,
      storyIndex,
      storyStatus,
      pinnedTaskIds,
      pinnedCraftIds,
    ]
  );

  const hideoutLoaded = hideoutProgress !== null;

  // Compute only the active sourceFilter allocation so hidden sources neither consume stock nor do wasted work.
  const effectiveSourceFilter: ItemsSource =
    pinnedScope && sourceFilter === "story" ? "all" : sourceFilter;

  const scopedAllocation = useMemo(() => {
    if (isMaxScope && effectiveSourceFilter === "all") {
      return fullAllocation;
    }
    return buildItemAllocations(taskIndex, statusMaps, inventoryStacks, scopedHideoutProgress, {
      priorityMode: allocationPriority,
      sourceFilter: effectiveSourceFilter,
      includeRepeatables,
      repeatableTasks,
      includeStory: true,
      storyIndex,
      storyStatus,
      lookaheadSteps: pinnedScope ? undefined : lookaheadSteps,
      traderStatusById: state.traderStatusById,
      playerLevel: state.activeProfile?.level ?? null,
      poolVariables: storyStatus?.variables ?? null,
      pinnedOnly: pinnedScope,
      pinnedTaskIds,
      pinnedHideoutTargets,
      pinnedCraftIds,
    });
  }, [
    taskIndex,
    statusMaps,
    inventoryStacks,
    scopedHideoutProgress,
    allocationPriority,
    effectiveSourceFilter,
    includeRepeatables,
    repeatableTasks,
    storyIndex,
    storyStatus,
    isMaxScope,
    pinnedScope,
    lookaheadSteps,
    state.traderStatusById,
    state.activeProfile?.level,
    pinnedTaskIds,
    pinnedHideoutTargets,
    pinnedCraftIds,
    fullAllocation,
  ]);
  const scopedGroups = useMemo(
    () =>
      scopedAllocation.groups
        .filter((group) => group.totalNeeded > 0)
        .map((group) =>
          recomputeGroupFromCommitments(
            group,
            group.commitments.filter((c) => c.remainingNeeded > 0)
          )
        ),
    [scopedAllocation]
  );

  const scopedTypeCounts = useMemo(() => {
    let items = 0;
    let currency = 0;
    for (const g of scopedGroups) {
      if (g.isCurrency) currency++;
      else items++;
    }
    return { all: scopedGroups.length, items, currency };
  }, [scopedGroups]);

  const handbookByTpl = useMemo(() => {
    const map = new Map<string, ItemHandbookEntryDto>();
    for (const [tpl, entry] of Object.entries(state.meta?.itemHandbook ?? {})) {
      const norm = tpl.trim().toLowerCase();
      if (norm && entry) map.set(norm, entry);
    }
    return map;
  }, [state.meta?.itemHandbook]);

  const preparedKeepVerdict = useMemo(
    () =>
      prepareKeepVerdictReservation(fullAllocation, inventoryStacks, {
        hideoutLoaded,
        taskIndex,
        statusMaps,
      }),
    [fullAllocation, inventoryStacks, hideoutLoaded, taskIndex, statusMaps]
  );
  const stacksByTpl = preparedKeepVerdict.rawStacksByTpl;
  const { verdictByKey, surplusValueByKey } = useMemo(() => {
    const verdicts = new Map<string, ItemKeepVerdict>();
    const values = new Map<string, number>();
    for (const group of fullAllocation.groups) {
      const verdict = projectGroupKeepVerdict(preparedKeepVerdict, group);
      verdicts.set(group.key, verdict);
      values.set(
        group.key,
        estimateSurplusValue(group, verdict.surplusTotal, stacksByTpl, handbookByTpl)
      );
    }
    return { verdictByKey: verdicts, surplusValueByKey: values };
  }, [preparedKeepVerdict, fullAllocation.groups, stacksByTpl, handbookByTpl]);

  const query = search.trim().toLowerCase();
  const matchesGroupFilters = useCallback(
    (group: ItemAllocationGroup, verdict?: ItemKeepVerdict) => {
      if (typeFilter === "items" && group.isCurrency) return false;
      if (typeFilter === "currency" && !group.isCurrency) return false;
      if (firOnly && !group.hasFirRequirement) return false;
      if (shortageOnly && group.shortageTotal <= 0) return false;
      if (surplusOnly && (!verdict || !hasSurplus(verdict))) return false;
      if (sharedOnly && sourceFilter === "all" && !group.isContended) return false;
      return (
        !query ||
        group.title.toLowerCase().includes(query) ||
        group.targetItemLabels.some((label) => label.toLowerCase().includes(query)) ||
        group.commitments.some(
          (c) =>
            c.taskTitle.toLowerCase().includes(query) ||
            (c.storyChapterName ?? "").toLowerCase().includes(query)
        )
      );
    },
    [typeFilter, firOnly, shortageOnly, surplusOnly, sharedOnly, sourceFilter, query]
  );

  const filteredGroups = useMemo(() => {
    const list = scopedGroups.filter((group) =>
      matchesGroupFilters(group, verdictByKey.get(group.key))
    );

    if (sortMode === "rub_value") {
      return [...list].sort((a, b) => {
        const valA = surplusValueByKey.get(a.key) ?? 0;
        const valB = surplusValueByKey.get(b.key) ?? 0;
        if (valB !== valA) return valB - valA;
        const surpA = verdictByKey.get(a.key)?.surplusTotal ?? 0;
        const surpB = verdictByKey.get(b.key)?.surplusTotal ?? 0;
        if (surpB !== surpA) return surpB - surpA;
        return a.title.localeCompare(b.title);
      });
    }

    return list;
  }, [scopedGroups, matchesGroupFilters, sortMode, surplusValueByKey, verdictByKey]);

  const hasMatchesInAllScope = useMemo(() => {
    if (!isLookaheadLimited || filteredGroups.length > 0) return false;
    const allScopeAllocation =
      sourceFilter === "all"
        ? fullAllocation
        : buildItemAllocations(taskIndex, statusMaps, inventoryStacks, hideoutProgress, {
            priorityMode: allocationPriority,
            sourceFilter,
            nextHideoutStageOnly: false,
            includeRepeatables,
            repeatableTasks,
            includeStory: true,
            storyIndex,
            storyStatus,
            pinnedTaskIds,
            pinnedCraftIds,
          });
    return allScopeAllocation.groups.some((group) => {
      const commitments = group.commitments.filter((c) => c.remainingNeeded > 0);
      if (commitments.length === 0) return false;
      const projected = recomputeGroupFromCommitments(group, commitments);
      const verdict = verdictByKey.get(group.key);
      return matchesGroupFilters(projected, verdict);
    });
  }, [
    isLookaheadLimited,
    filteredGroups.length,
    sourceFilter,
    includeRepeatables,
    fullAllocation,
    taskIndex,
    statusMaps,
    inventoryStacks,
    hideoutProgress,
    verdictByKey,
    allocationPriority,
    repeatableTasks,
    storyIndex,
    storyStatus,
    pinnedTaskIds,
    pinnedCraftIds,
    matchesGroupFilters,
  ]);

  useEffect(() => {
    const targetTpl = state.selectedItemTpl;
    if (!targetTpl) return;
    const trimmed = targetTpl.trim();
    const normalized = trimmed.toLowerCase();
    if (normalized) {
      const matchesTarget = (group: ItemAllocationGroup) =>
        group.targetItemTpls.some((tpl) => tpl.trim().toLowerCase() === normalized);
      const visibleMatch = filteredGroups.find(matchesTarget);
      if (visibleMatch) {
        setSelectedZeroDemandTpl(null);
        setRepeatableFallbackGroup(null);
        setSelectedKey(visibleMatch.key);
      } else {
        const scopedMatch = scopedGroups.find(matchesTarget);
        const fullMatch =
          scopedMatch ??
          fullAllocation.groups.find((group) => matchesTarget(group) && group.totalNeeded > 0);
        if (fullMatch) {
          if (!scopedMatch) {
            setPinnedScope(false);
            setLookaheadSteps(4);
            setSourceFilter("all");
          }
          setSearch("");
          setTypeFilter("all");
          setFirOnly(false);
          setShortageOnly(false);
          setSurplusOnly(false);
          setSharedOnly(false);
          setSelectedZeroDemandTpl(null);
          setRepeatableFallbackGroup(null);
          setSelectedKey(fullMatch.key);
        } else {
          let repOnlyMatch: ItemAllocationGroup | null = null;
          if (!includeRepeatables && repeatableTasks.length > 0) {
            const withRep = buildItemAllocations(
              taskIndex,
              statusMaps,
              inventoryStacks,
              hideoutProgress,
              {
                priorityMode: allocationPriority,
                sourceFilter: "all",
                nextHideoutStageOnly: false,
                includeRepeatables: true,
                repeatableTasks,
                pinnedOnly: false,
                pinnedTaskIds,
                pinnedCraftIds,
              }
            );
            repOnlyMatch =
              withRep.groups.find((group) => matchesTarget(group) && group.totalNeeded > 0) ?? null;
          }

          if (repOnlyMatch) {
            setSelectedZeroDemandTpl(null);
            setRepeatableFallbackGroup(repOnlyMatch);
            setSelectedKey(repOnlyMatch.key);
          } else {
            setRepeatableFallbackGroup(null);
            setSelectedZeroDemandTpl(trimmed);
          }
        }
      }
    }
    appStore.clearSelectedItem();
  }, [
    state.selectedItemTpl,
    filteredGroups,
    scopedGroups,
    fullAllocation.groups,
    includeRepeatables,
    repeatableTasks,
    taskIndex,
    statusMaps,
    inventoryStacks,
    hideoutProgress,
    allocationPriority,
    pinnedTaskIds,
    pinnedCraftIds,
  ]);

  useEffect(() => {
    if (includeRepeatables && repeatableFallbackGroup) {
      setRepeatableFallbackGroup(null);
    }
  }, [includeRepeatables, repeatableFallbackGroup]);

  useEffect(() => {
    if (state.selectedItemTpl || selectedZeroDemandTpl || repeatableFallbackGroup) {
      return;
    }
    if (selectedKey && filteredGroups.some((g) => g.key === selectedKey)) {
      return;
    }
    setSelectedKey(filteredGroups[0]?.key ?? null);
  }, [
    filteredGroups,
    selectedKey,
    state.selectedItemTpl,
    selectedZeroDemandTpl,
    repeatableFallbackGroup,
  ]);

  const activeGroup: ItemAllocationGroup | null = selectedZeroDemandTpl
    ? null
    : (filteredGroups.find((g) => g.key === selectedKey) ??
      repeatableFallbackGroup ??
      filteredGroups[0] ??
      null);

  const [rowLimit, setRowLimit] = useState(PAGE_SIZE);
  const selectedIndex = filteredGroups.findIndex((group) => group.key === activeGroup?.key);
  const visibleCount = Math.max(rowLimit, (Math.floor(selectedIndex / PAGE_SIZE) + 1) * PAGE_SIZE);

  const isViewingRepeatableFallback = Boolean(
    repeatableFallbackGroup &&
      activeGroup?.key === repeatableFallbackGroup.key &&
      !includeRepeatables
  );

  const selectedDetailIdentity = selectedZeroDemandTpl
    ? `zero:${selectedZeroDemandTpl}`
    : (activeGroup?.key ?? null);

  useEffect(() => {
    setAcceptedExpanded(false);
    setAcceptedSearch("");
    if (detailScrollRef.current) {
      detailScrollRef.current.scrollTop = 0;
    }
  }, [selectedDetailIdentity]);

  const handleSelectRow = useCallback((groupKey: string) => {
    setSelectedZeroDemandTpl(null);
    setRepeatableFallbackGroup(null);
    setSelectedKey(groupKey);
    if (isStackedSplitViewport()) {
      detailPaneRef.current?.scrollIntoView?.({ behavior: "smooth", block: "nearest" });
    }
  }, []);

  const keepVerdict = useMemo(() => {
    if (!activeGroup) return null;
    return (
      verdictByKey.get(activeGroup.key) ??
      evaluateGroupKeepVerdict(activeGroup, fullAllocation, inventoryStacks, { hideoutLoaded })
    );
  }, [activeGroup, verdictByKey, fullAllocation, inventoryStacks, hideoutLoaded]);

  const activeGroupSurplusVariants = useMemo(() => {
    if (!activeGroup || activeGroup.targetItemTpls.length <= 1 || !keepVerdict) {
      return [];
    }
    if (keepVerdict.surplusTotal <= 0) {
      return [];
    }
    const labelByNormTpl = new Map<string, string>();
    for (let i = 0; i < activeGroup.targetItemTpls.length; i++) {
      const norm = activeGroup.targetItemTpls[i]?.trim().toLowerCase();
      if (!norm || labelByNormTpl.has(norm)) continue;
      labelByNormTpl.set(norm, activeGroup.targetItemLabels[i]?.trim() || norm);
    }
    const results: Array<{ label: string; surplusTotal: number }> = [];
    for (const [normTpl, label] of labelByNormTpl.entries()) {
      const itemVerdict = projectItemKeepVerdict(preparedKeepVerdict, normTpl);
      if (itemVerdict.surplusTotal > 0) {
        results.push({ label, surplusTotal: itemVerdict.surplusTotal });
      }
    }
    return results;
  }, [activeGroup, keepVerdict, preparedKeepVerdict]);

  const itemLabelsByTpl = useMemo(() => {
    if (!selectedZeroDemandTpl && !pinnedScope) return null;
    const labels = buildItemLabelsByTpl(taskIndex, {
      repeatableTasks,
      loadout: state.loadout,
      hideoutProgress,
    });
    addCatalogLabels(labels, state.meta);
    return labels;
  }, [
    selectedZeroDemandTpl,
    pinnedScope,
    taskIndex,
    repeatableTasks,
    state.loadout,
    hideoutProgress,
    state.meta,
  ]);

  const pinnedItemTplSet = useMemo(
    () =>
      new Set(Array.from(state.pinnedItemTpls, (tpl) => tpl.trim().toLowerCase()).filter(Boolean)),
    [state.pinnedItemTpls]
  );

  const watchMatches = useMemo(() => {
    const q = watchQuery?.trim().toLowerCase();
    if (!q || !pinnedScope || !itemLabelsByTpl) return [];
    return Array.from(itemLabelsByTpl)
      .filter(
        ([tpl, label]) =>
          !pinnedItemTplSet.has(tpl.trim().toLowerCase()) &&
          (label.toLowerCase().includes(q) || tpl.includes(q))
      )
      .slice(0, 8);
  }, [watchQuery, pinnedScope, itemLabelsByTpl, pinnedItemTplSet]);

  const zeroDemandDetail = useMemo(() => {
    if (!selectedZeroDemandTpl) return null;
    const normTpl = selectedZeroDemandTpl.trim().toLowerCase();
    const handbookEntry = handbookByTpl.get(normTpl) ?? null;
    const displayName = itemLabelsByTpl?.get(normTpl) || selectedZeroDemandTpl;

    const verdict = projectItemKeepVerdict(preparedKeepVerdict, selectedZeroDemandTpl);
    const offers = evaluateTraderOffersForTpls([selectedZeroDemandTpl], {
      traderOffers: state.meta?.traderOffers,
      taskIndex,
      statusMaps,
      traderStatusById: state.traderStatusById,
      inventoryStacks,
      cashBalances: state.cashBalances,
      localeCode: locale,
    });
    const crafts = findCraftSuggestionsForTpls(
      [selectedZeroDemandTpl],
      hideoutProgress,
      taskIndex,
      statusMaps
    );
    const unitPriceRub = handbookEntry?.priceRub ?? 0;
    const sellableValueRub =
      verdict.surplusTotal > 0 && unitPriceRub > 0 ? verdict.surplusTotal * unitPriceRub : 0;

    return {
      tpl: selectedZeroDemandTpl,
      displayName,
      iconUrl: handbookEntry?.iconUrl ?? null,
      unitPriceRub,
      sellableValueRub,
      verdict,
      offers,
      crafts,
    };
  }, [
    selectedZeroDemandTpl,
    handbookByTpl,
    itemLabelsByTpl,
    state.meta?.traderOffers,
    state.traderStatusById,
    state.cashBalances,
    preparedKeepVerdict,
    inventoryStacks,
    hideoutProgress,
    taskIndex,
    statusMaps,
    locale,
  ]);

  const craftSuggestions = useMemo(() => {
    if (!activeGroup || activeGroup.targetItemTpls.length === 0) return [];
    return findCraftSuggestionsForTpls(
      activeGroup.targetItemTpls,
      hideoutProgress,
      taskIndex,
      statusMaps
    );
  }, [activeGroup, hideoutProgress, taskIndex, statusMaps]);

  const traderOffers = useMemo(() => {
    if (!activeGroup || activeGroup.targetItemTpls.length === 0) return [];
    return evaluateTraderOffersForTpls(activeGroup.targetItemTpls, {
      traderOffers: state.meta?.traderOffers,
      taskIndex,
      statusMaps,
      traderStatusById: state.traderStatusById,
      inventoryStacks,
      cashBalances: state.cashBalances,
      localeCode: locale,
    });
  }, [
    activeGroup,
    state.meta?.traderOffers,
    taskIndex,
    statusMaps,
    state.traderStatusById,
    inventoryStacks,
    state.cashBalances,
    locale,
  ]);

  const acceptedItemsSummary = useMemo(() => {
    if (!activeGroup || activeGroup.targetItemTpls.length <= 1) {
      return null;
    }

    const ownedByTpl = new Map<string, number>();
    const equippedByTpl = new Map<string, number>();
    const uniqueNormTpls = Array.from(
      new Set(activeGroup.targetItemTpls.map((tpl) => tpl.trim().toLowerCase()).filter(Boolean))
    );
    for (const normTpl of uniqueNormTpls) {
      const tplSet = new Set([normTpl]);
      let sum = 0;
      let eqSum = 0;
      for (const stack of stacksByTpl.get(normTpl) ?? []) {
        if (stack.count <= 0) continue;
        if (stackMatchesQualifiers(tplSet, activeGroup.qualifiers, stack)) {
          sum += stack.count;
          eqSum += getStackEquippedCount(stack);
        }
      }
      ownedByTpl.set(normTpl, sum);
      equippedByTpl.set(normTpl, Math.min(sum, eqSum));
    }

    const byLabel = new Map<
      string,
      { label: string; tpl: string; owned: number; equipped: number; seenTpls: Set<string> }
    >();
    for (let i = 0; i < activeGroup.targetItemTpls.length; i++) {
      const rawTpl = activeGroup.targetItemTpls[i]?.trim();
      if (!rawTpl) continue;
      const normTpl = rawTpl.toLowerCase();
      const label = (activeGroup.targetItemLabels[i] ?? "").trim() || rawTpl;
      const labelKey = label.toLowerCase();
      const ownedForTpl = ownedByTpl.get(normTpl) ?? 0;
      const eqForTpl = equippedByTpl.get(normTpl) ?? 0;

      const existing = byLabel.get(labelKey);
      if (existing) {
        if (!existing.seenTpls.has(normTpl)) {
          existing.seenTpls.add(normTpl);
          existing.owned += ownedForTpl;
          existing.equipped += eqForTpl;
        }
      } else {
        byLabel.set(labelKey, {
          label,
          tpl: rawTpl,
          owned: ownedForTpl,
          equipped: eqForTpl,
          seenTpls: new Set([normTpl]),
        });
      }
    }

    const entries = Array.from(byLabel.values())
      .map(({ label, tpl, owned, equipped }) => ({ label, tpl, owned, equipped }))
      .sort((a, b) => {
        const aOwned = a.owned > 0 ? 1 : 0;
        const bOwned = b.owned > 0 ? 1 : 0;
        if (bOwned !== aOwned) return bOwned - aOwned;
        if (b.owned !== a.owned) return b.owned - a.owned;
        return a.label.localeCompare(b.label);
      });

    const ownedVariants = entries.filter((e) => e.owned > 0).length;
    const totalOwnedUnits = entries.reduce((sum, e) => sum + e.owned, 0);
    const defaultLimit = Math.max(8, Math.min(12, ownedVariants));

    return {
      entries,
      totalCount: entries.length,
      totalOwnedUnits,
      defaultLimit,
    };
  }, [activeGroup, stacksByTpl]);

  const isNonFirHideoutPolicy =
    (hideoutProgress?.hideoutFirPolicy ?? "").trim().toLowerCase() === "non_fir";

  const warnAboutTraderFir = Boolean(
    activeGroup?.firNeeded &&
      !state.meta?.traderPurchasesAreFir &&
      !state.meta?.traderPurchasesAreFoundInRaid
  );
  const hasHideoutFirDemand = Boolean(
    activeGroup?.commitments.some(
      (c) => c.source === "hideout" && c.foundInRaid && c.remainingNeeded > 0
    ) || hideoutProgress?.hideoutFirPolicy === "all_fir"
  );

  const tierLabel = (tier: AllocationSourceTier) => {
    switch (tier) {
      case "active":
        return t("dashboard.tierActive");
      case "available":
        return t("dashboard.tierAvailable");
      case "locked":
        return t("dashboard.tierLocked");
      case "hideout":
        return t("dashboard.tierHideout");
    }
  };

  const [filtersOpen, setFiltersOpen] = useState(false);
  const activeSecondaryFilterCount =
    (typeFilter !== "all" ? 1 : 0) +
    (firOnly ? 1 : 0) +
    (shortageOnly ? 1 : 0) +
    (surplusOnly ? 1 : 0) +
    (sharedOnly ? 1 : 0) +
    (allocationPriority !== "tasks_first" ? 1 : 0);

  return (
    <div class="nrc-items-tab">
      <div class="nrc-filter-bar nrc-items-toolbar-stack">
        {/* Primary Toolbar: Search, Source, Sort & Collapsible Filters */}
        <div class="nrc-items-toolbar-row nrc-items-toolbar-primary">
          <input
            type="search"
            class="nrc-input nrc-items-search-input"
            placeholder={t("dashboard.itemsSearchPlaceholder")}
            value={search}
            onInput={(e) => setSearch(e.currentTarget.value)}
          />

          <div class="nrc-segmented" role="group" aria-label={t("dashboard.sourceAll")}>
            <button
              type="button"
              class={`nrc-seg-btn ${sourceFilter === "all" ? "is-active" : ""}`}
              aria-pressed={sourceFilter === "all"}
              onClick={() => handleSourceChange("all")}
            >
              {t("dashboard.sourceAll")}
            </button>
            <button
              type="button"
              class={`nrc-seg-btn ${sourceFilter === "tasks" ? "is-active" : ""}`}
              aria-pressed={sourceFilter === "tasks"}
              onClick={() => handleSourceChange("tasks")}
            >
              {t("dashboard.sourceQuestsShort")}
            </button>
            <button
              type="button"
              class={`nrc-seg-btn ${sourceFilter === "hideout" ? "is-active" : ""}`}
              aria-pressed={sourceFilter === "hideout"}
              onClick={() => handleSourceChange("hideout")}
            >
              {t("dashboard.sourceHideoutShort")}
            </button>
            {!pinnedScope && (hasActiveStoryItems || sourceFilter === "story") && (
              <button
                type="button"
                class={`nrc-seg-btn ${sourceFilter === "story" ? "is-active" : ""}`}
                aria-pressed={sourceFilter === "story"}
                onClick={() => handleSourceChange("story")}
                data-testid="items-source-story"
              >
                {t("dashboard.sourceStoryShort")}
              </button>
            )}
          </div>

          <select
            class="nrc-select"
            aria-label={t("items.sortDefault")}
            value={sortMode}
            onChange={(e) => setSortMode(e.currentTarget.value as ItemsSortMode)}
          >
            <option value="default">{t("items.sortDefault")}</option>
            <option value="rub_value">{t("items.sortRubValue")}</option>
          </select>

          <button
            type="button"
            class={`nrc-btn nrc-btn-xs ${filtersOpen || activeSecondaryFilterCount > 0 ? "is-highlight" : ""}`}
            aria-expanded={filtersOpen}
            onClick={() => setFiltersOpen((v) => !v)}
          >
            {activeSecondaryFilterCount > 0
              ? `${t("items.filtersBtnCount", { count: activeSecondaryFilterCount })} ${filtersOpen ? "▾" : "▸"}`
              : `${t("items.filtersBtn")} ${filtersOpen ? "▾" : "▸"}`}
          </button>

          {isNonFirHideoutPolicy && (
            <span class="nrc-hideout-policy-pill is-non-fir">
              {t("dashboard.nonFirHideoutPill")}
            </span>
          )}

          {hasFilterOverrides && (
            <button type="button" class="nrc-btn nrc-btn-xs" onClick={resetFilters}>
              {t("dashboard.resetFilters")}
            </button>
          )}
        </div>

        {/* Collapsible Secondary Filters: Priority, Type & Flags */}
        {filtersOpen && (
          <div class="nrc-items-toolbar-row nrc-items-filters-drawer">
            <div class="nrc-segmented" role="group" aria-label={t("dashboard.priorityQuestsFirst")}>
              <button
                type="button"
                class={`nrc-seg-btn ${allocationPriority === "tasks_first" ? "is-active" : ""}`}
                aria-pressed={allocationPriority === "tasks_first"}
                onClick={() => appStore.setAllocationPriority("tasks_first")}
              >
                {t("dashboard.priorityQuestsFirst")}
              </button>
              <button
                type="button"
                class={`nrc-seg-btn ${allocationPriority === "hideout_first" ? "is-active" : ""}`}
                aria-pressed={allocationPriority === "hideout_first"}
                onClick={() => appStore.setAllocationPriority("hideout_first")}
              >
                {t("dashboard.priorityHideoutFirst")}
              </button>
            </div>

            <div class="nrc-segmented" role="group" aria-label={t("dashboard.colType")}>
              <button
                type="button"
                class={`nrc-seg-btn ${typeFilter === "all" ? "is-active" : ""}`}
                aria-pressed={typeFilter === "all"}
                onClick={() => setTypeFilter("all")}
              >
                {t("dashboard.itemsFilterAll", { count: scopedTypeCounts.all })}
              </button>
              <button
                type="button"
                class={`nrc-seg-btn ${typeFilter === "items" ? "is-active" : ""}`}
                aria-pressed={typeFilter === "items"}
                onClick={() => setTypeFilter("items")}
              >
                {t("dashboard.itemsFilterItems", { count: scopedTypeCounts.items })}
              </button>
              <button
                type="button"
                class={`nrc-seg-btn ${typeFilter === "currency" ? "is-active" : ""}`}
                aria-pressed={typeFilter === "currency"}
                onClick={() => setTypeFilter("currency")}
              >
                {t("dashboard.itemsFilterCurrency", { count: scopedTypeCounts.currency })}
              </button>
            </div>

            <div class="nrc-filter-toggles">
              <label class="nrc-toggle-chip" title={t("tooltip.fir")}>
                <input
                  type="checkbox"
                  checked={firOnly}
                  onChange={(e) => setFirOnly(e.currentTarget.checked)}
                />
                <span>{t("dashboard.firOnly")}</span>
              </label>
              <label class="nrc-toggle-chip">
                <input
                  type="checkbox"
                  checked={shortageOnly}
                  onChange={(e) => {
                    const checked = e.currentTarget.checked;
                    setShortageOnly(checked);
                    if (checked) setSurplusOnly(false);
                  }}
                />
                <span>{t("dashboard.shortageOnly")}</span>
              </label>
              <label class="nrc-toggle-chip">
                <input
                  type="checkbox"
                  checked={surplusOnly}
                  onChange={(e) => {
                    const checked = e.currentTarget.checked;
                    setSurplusOnly(checked);
                    if (checked) setShortageOnly(false);
                  }}
                />
                <span>{t("dashboard.surplusOnly")}</span>
              </label>
              <label
                class={`nrc-toggle-chip ${sourceFilter !== "all" ? "is-disabled" : ""}`}
                title={t("dashboard.sharedTooltip")}
              >
                <input
                  type="checkbox"
                  checked={sharedOnly}
                  disabled={sourceFilter !== "all"}
                  onChange={(e) => setSharedOnly(e.currentTarget.checked)}
                />
                <span>{t("dashboard.sharedOnly")}</span>
              </label>
              <label
                class={`nrc-toggle-chip ${sourceFilter === "hideout" || sourceFilter === "story" ? "is-disabled" : ""}`}
              >
                <input
                  type="checkbox"
                  checked={includeRepeatables}
                  disabled={sourceFilter === "hideout" || sourceFilter === "story"}
                  onChange={(e) => appStore.setIncludeRepeatablesInItems(e.currentTarget.checked)}
                />
                <span>{t("dashboard.includeRepeatables")}</span>
              </label>
            </div>
          </div>
        )}
      </div>

      <div class="nrc-split-shell nrc-items-split">
        <div class="nrc-list-pane nrc-items-list-pane">
          <div class="nrc-items-scope-header">
            {(() => {
              const stepLabels: Record<LookaheadSteps, string> = {
                1: translateWithFallback(t, "items.lookaheadStep1", "Next Tier"),
                2: translateWithFallback(t, "items.lookaheadStep2", "+2 Steps"),
                3: translateWithFallback(t, "items.lookaheadStep3", "+3 Steps"),
                4: translateWithFallback(t, "items.lookaheadStepMax", "Max Upgrade"),
              };
              const stepHints: Record<LookaheadSteps, string> = {
                1: translateWithFallback(
                  t,
                  "items.lookaheadHint1",
                  "Buildable next stages · Active & next-wave tasks"
                ),
                2: translateWithFallback(
                  t,
                  "items.lookaheadHint2",
                  "Up to 2 steps away · Full current LL task pools"
                ),
                3: translateWithFallback(
                  t,
                  "items.lookaheadHint3",
                  "Up to 3 steps away · Next trader LL task pools"
                ),
                4: translateWithFallback(
                  t,
                  "items.lookaheadHintMax",
                  "All remaining Hideout stages & tasks"
                ),
              };
              const activeScopeHint = pinnedScope
                ? translateWithFallback(
                    t,
                    "items.lookaheadHintPinned",
                    "Only pinned tasks, Hideout stages & crafts"
                  )
                : stepHints[lookaheadSteps];
              const sliderPct = ((lookaheadSteps - 1) / 3) * 100;
              return (
                <div class={`nrc-items-lookahead ${pinnedScope ? "is-pinned-override" : ""}`}>
                  <div class="nrc-items-lookahead-head">
                    <div class="nrc-items-lookahead-title">
                      <label class="nrc-items-lookahead-label" for="nrc-items-lookahead-range">
                        {translateWithFallback(t, "items.lookaheadLabel", "Lookahead")}
                      </label>
                      <span class="nrc-items-lookahead-value nrc-mono">
                        {pinnedScope ? t("dashboard.scopePinned") : stepLabels[lookaheadSteps]}
                      </span>
                    </div>
                    <button
                      type="button"
                      class={`nrc-btn nrc-btn-xs nrc-items-pinned-btn ${pinnedScope ? "is-highlight" : ""}`}
                      aria-pressed={pinnedScope}
                      onClick={handleTogglePinnedScope}
                    >
                      {locale.startsWith("en") ? (
                        <>
                          Pinned
                          <span class="nrc-sr-only"> Only</span>
                        </>
                      ) : (
                        t("dashboard.scopePinned")
                      )}
                    </button>
                  </div>
                  <input
                    id="nrc-items-lookahead-range"
                    type="range"
                    min={1}
                    max={4}
                    step={1}
                    value={lookaheadSteps}
                    aria-label={translateWithFallback(
                      t,
                      "items.lookaheadAria",
                      "Upgrade lookahead depth"
                    )}
                    aria-valuetext={stepLabels[lookaheadSteps]}
                    class="nrc-lookahead-slider"
                    style={{ "--nrc-slider-pct": `${sliderPct}%` } as JSX.CSSProperties}
                    onInput={(e) => {
                      const val = Number(e.currentTarget.value);
                      if (val === 1 || val === 2 || val === 3 || val === 4) {
                        handleSelectLookahead(val);
                      }
                    }}
                  />
                  <div
                    class="nrc-items-lookahead-ticks"
                    role="group"
                    aria-label={t("dashboard.tabItems")}
                  >
                    {([1, 2, 3, 4] as const).map((step) => {
                      const isActive = !pinnedScope && lookaheadSteps === step;
                      return (
                        <button
                          key={step}
                          type="button"
                          class={`nrc-lookahead-tick ${isActive ? "is-active" : ""}`}
                          aria-pressed={isActive}
                          onClick={() => handleSelectLookahead(step)}
                        >
                          {stepLabels[step]}
                        </button>
                      );
                    })}
                  </div>
                  <div class="nrc-items-lookahead-hint">{activeScopeHint}</div>
                </div>
              );
            })()}
          </div>
          <div class="nrc-task-list-scroll" ref={listScrollRef}>
            {pinnedScope && (
              <section class="nrc-detail-section">
                <div class="nrc-task-row-top">
                  <strong>
                    {translateWithFallback(t, "items.watched", "Watched Items")} (
                    {state.pinnedItemTpls.size})
                  </strong>
                  <button
                    type="button"
                    class="nrc-btn nrc-btn-xs"
                    aria-expanded={watchQuery !== null}
                    onClick={() => setWatchQuery(watchQuery === null ? "" : null)}
                  >
                    {translateWithFallback(t, "items.addWatch", "+ Watch Item")}
                  </button>
                </div>
                {watchQuery !== null && (
                  <>
                    <input
                      type="search"
                      class="nrc-input"
                      aria-label={t("dashboard.itemsSearchPlaceholder")}
                      placeholder={t("dashboard.itemsSearchPlaceholder")}
                      value={watchQuery}
                      onInput={(e) => setWatchQuery(e.currentTarget.value)}
                    />
                    {watchMatches.map(([tpl, label]) => (
                      <button
                        type="button"
                        class="nrc-btn nrc-btn-xs"
                        key={tpl}
                        style={{ width: "100%", justifyContent: "start" }}
                        onClick={() => {
                          appStore.togglePinnedItem(tpl);
                          setWatchQuery(null);
                        }}
                      >
                        <ItemIcon iconUrl={handbookByTpl.get(tpl.trim().toLowerCase())?.iconUrl} />+{" "}
                        {label}
                      </button>
                    ))}
                    {watchQuery.trim() && !watchMatches.length && (
                      <p class="nrc-text-muted">{t("dashboard.noItemsMatch")}</p>
                    )}
                  </>
                )}
                {Array.from(state.pinnedItemTpls, (tpl) => {
                  const normTpl = tpl.trim().toLowerCase();
                  const label = itemLabelsByTpl?.get(normTpl) || tpl;
                  return (
                    <div key={tpl} class="nrc-mini-row">
                      <button
                        type="button"
                        class="nrc-btn nrc-btn-xs nrc-mini-row-title"
                        onClick={() => appStore.openItemInStash(tpl)}
                      >
                        <ItemIcon iconUrl={handbookByTpl.get(normTpl)?.iconUrl} />
                        {label}
                      </button>
                      <WatchItemButton tpl={tpl} label={label} pinned compact t={t} />
                    </div>
                  );
                })}
              </section>
            )}

            {filteredGroups.length === 0 &&
            !(pinnedScope && state.pinnedItemTpls.size > 0 && !search) ? (
              <div class="nrc-empty-state">
                <strong>{t("dashboard.noItemsMatch")}</strong>
                <p>{surplusOnly ? t("dashboard.surplusEmptyHint") : t("dashboard.noItemsHint")}</p>
                <div class="nrc-tag-row">
                  {isLookaheadLimited && hasMatchesInAllScope && (
                    <button
                      type="button"
                      class="nrc-btn nrc-btn-primary nrc-btn-xs"
                      onClick={() => handleSelectLookahead(4)}
                    >
                      {t("items.switchToAllRemaining")}
                    </button>
                  )}
                  {hasFilterOverrides && (
                    <button type="button" class="nrc-btn nrc-btn-xs" onClick={resetFilters}>
                      {t("dashboard.resetFilters")}
                    </button>
                  )}
                </div>
              </div>
            ) : (
              filteredGroups
                .slice(0, visibleCount)
                .map((group) => (
                  <ItemRow
                    key={group.key}
                    group={group}
                    active={group.key === activeGroup?.key}
                    iconUrl={resolveGroupIconUrl(group, handbookByTpl)}
                    surplusValueRub={surplusValueByKey.get(group.key) ?? 0}
                    handleSelectRow={handleSelectRow}
                    locale={locale}
                    t={t}
                  />
                ))
            )}
            {visibleCount < filteredGroups.length && (
              <button
                type="button"
                class="nrc-seg-btn"
                onClick={() => setRowLimit(visibleCount + PAGE_SIZE)}
              >
                {t("traderOffer.showMore", {
                  count: formatNumber(filteredGroups.length - visibleCount, locale),
                })}
              </button>
            )}
          </div>
        </div>

        <div class="nrc-detail-pane" ref={detailPaneRef}>
          {zeroDemandDetail ? (
            <div class="nrc-detail-pane-scroll" ref={detailScrollRef}>
              <div class="nrc-item-detail-head">
                <div>
                  <h3 class="nrc-detail-title">
                    <ItemIcon iconUrl={zeroDemandDetail.iconUrl} />
                    {zeroDemandDetail.displayName}
                  </h3>
                  <p class="nrc-text-muted nrc-text-xs nrc-mono">{zeroDemandDetail.tpl}</p>
                </div>
                <div class="nrc-tag-row">
                  <WatchItemButton
                    tpl={zeroDemandDetail.tpl}
                    label={zeroDemandDetail.displayName}
                    pinned={pinnedItemTplSet.has(zeroDemandDetail.tpl.trim().toLowerCase())}
                    t={t}
                  />
                  {zeroDemandDetail.crafts.length > 0 && (
                    <CraftSuggestionsBadge suggestions={zeroDemandDetail.crafts} compact />
                  )}
                  {zeroDemandDetail.unitPriceRub > 0 && (
                    <span class="nrc-tag nrc-mono">
                      ₽{formatNumber(Math.round(zeroDemandDetail.unitPriceRub), locale)}
                    </span>
                  )}
                  <button
                    type="button"
                    class="nrc-btn nrc-btn-xs"
                    onClick={() => setSelectedZeroDemandTpl(null)}
                  >
                    {t("alert.dismiss")}
                  </button>
                </div>
              </div>

              <div class="nrc-item-stats-grid">
                <div class="nrc-kpi-mini">
                  <span>{t("dashboard.totalNeeded")}</span>
                  <strong class="nrc-mono nrc-ok-text">0</strong>
                </div>
                <div class="nrc-kpi-mini">
                  <span>{t("dashboard.inStashFirTotal")}</span>
                  <strong class="nrc-mono">
                    {formatNumber(zeroDemandDetail.verdict.inStashFir, locale)} /{" "}
                    {formatNumber(zeroDemandDetail.verdict.inStashTotal, locale)}
                  </strong>
                  {zeroDemandDetail.verdict.equippedTotal > 0 && (
                    <span class="nrc-equipped-pill nrc-mono">
                      {t("item.equippedOnPmc", {
                        count: formatNumber(zeroDemandDetail.verdict.equippedTotal, locale),
                      })}
                    </span>
                  )}
                </div>
                {zeroDemandDetail.unitPriceRub > 0 && (
                  <div class="nrc-kpi-mini">
                    <span>
                      {translateWithFallback(t, "items.handbookValueLabel", "Handbook Value")}
                    </span>
                    <strong class="nrc-mono">
                      ₽{formatNumber(Math.round(zeroDemandDetail.unitPriceRub), locale)}
                    </strong>
                  </div>
                )}
                {zeroDemandDetail.sellableValueRub > 0 && (
                  <div class="nrc-kpi-mini">
                    <span>
                      {translateWithFallback(t, "items.sellableValueLabel", "Est. Sellable Value")}
                    </span>
                    <strong class="nrc-mono nrc-ok-text">
                      ₽{formatNumber(Math.round(zeroDemandDetail.sellableValueRub), locale)}
                    </strong>
                  </div>
                )}
              </div>

              <div class="nrc-item-intel-row">
                <div
                  class={`nrc-verdict-banner is-${
                    zeroDemandDetail.verdict.hideoutPending ||
                    zeroDemandDetail.verdict.verdict === "keep"
                      ? "keep"
                      : zeroDemandDetail.verdict.verdict === "safe_to_sell"
                        ? "sell"
                        : zeroDemandDetail.verdict.verdict
                  }`}
                >
                  <div class="nrc-verdict-head">
                    <span class="nrc-verdict-kicker">{t("verdict.heading")}</span>
                    <strong class="nrc-verdict-title">
                      {zeroDemandDetail.verdict.hideoutPending
                        ? translateWithFallback(
                            t,
                            "verdict.hideoutPending",
                            "Hideout Pending — Waiting for Hideout data before evaluating sell safety"
                          )
                        : zeroDemandDetail.verdict.equippedProtected > 0 &&
                            zeroDemandDetail.verdict.surplusTotal === 0
                          ? translateWithFallback(
                              t,
                              "verdict.equippedProtectedOnly",
                              "Equipped / Protected — All owned copies are currently equipped on your PMC"
                            )
                          : translateWithFallback(
                              t,
                              "verdict.zeroDemandSafeToSell",
                              "0 Task / Hideout Needs — Safe to Sell"
                            )}
                    </strong>
                    {zeroDemandDetail.verdict.equippedTotal > 0 && (
                      <span class="nrc-equipped-pill nrc-mono">
                        {t("item.equippedOnPmc", {
                          count: formatNumber(zeroDemandDetail.verdict.equippedTotal, locale),
                        })}
                      </span>
                    )}
                  </div>
                  <div class="nrc-verdict-meta nrc-mono">
                    <span>
                      {t("verdict.breakdown", {
                        needed: formatNumber(zeroDemandDetail.verdict.totalNeeded, locale),
                        firNeeded: formatNumber(zeroDemandDetail.verdict.firNeeded, locale),
                        nonFirNeeded: formatNumber(zeroDemandDetail.verdict.nonFirNeeded, locale),
                        stash: formatNumber(zeroDemandDetail.verdict.inStashTotal, locale),
                        stashFir: formatNumber(zeroDemandDetail.verdict.inStashFir, locale),
                        stashNonFir: formatNumber(zeroDemandDetail.verdict.inStashNonFir, locale),
                      })}
                    </span>
                    {zeroDemandDetail.verdict.equippedProtected > 0 && (
                      <span class="nrc-verdict-protected-note">
                        {t("verdict.equippedProtectedNote", {
                          count: formatNumber(zeroDemandDetail.verdict.equippedProtected, locale),
                        })}
                      </span>
                    )}
                    {(zeroDemandDetail.verdict.surplusFir > 0 ||
                      zeroDemandDetail.verdict.surplusNonFir > 0) && (
                      <span>
                        {t("verdict.surplusBreakdown", {
                          surplusFir: formatNumber(zeroDemandDetail.verdict.surplusFir, locale),
                          surplusNonFir: formatNumber(
                            zeroDemandDetail.verdict.surplusNonFir,
                            locale
                          ),
                        })}
                      </span>
                    )}
                  </div>
                </div>

                {zeroDemandDetail.offers.length > 0 && (
                  <TraderOffersBadge offers={zeroDemandDetail.offers} />
                )}
              </div>
            </div>
          ) : !activeGroup ? (
            <div class="nrc-empty-state">
              <strong>{t("dashboard.selectItem")}</strong>
            </div>
          ) : (
            <div class="nrc-detail-pane-scroll" ref={detailScrollRef}>
              {isViewingRepeatableFallback && (
                <div class="nrc-verdict-banner is-keep">
                  <div class="nrc-verdict-head">
                    <strong class="nrc-verdict-title">
                      {translateWithFallback(
                        t,
                        "items.operationalDemandHiddenHint",
                        "This item is currently only needed by active Operational Tasks (Dailies/Weeklies)."
                      )}
                    </strong>
                    <button
                      type="button"
                      class="nrc-btn nrc-btn-primary nrc-btn-xs"
                      onClick={() => appStore.setIncludeRepeatablesInItems(true)}
                    >
                      {translateWithFallback(
                        t,
                        "items.enableRepeatablesAction",
                        "Enable Dailies/Weeklies to include operational demand"
                      )}
                    </button>
                  </div>
                </div>
              )}
              <div class="nrc-item-detail-head">
                <div>
                  <h3 class="nrc-detail-title">
                    <ItemIcon iconUrl={resolveGroupIconUrl(activeGroup, handbookByTpl)} />
                    {formatItemGroupTitle(activeGroup, locale)}
                  </h3>
                  {activeGroup.isContended && (
                    <p class="nrc-warn-text nrc-text-sm nrc-mono">
                      {t("dashboard.contendedSplit", {
                        quest: formatNumber(activeGroup.taskNeeded, locale),
                        hideout: formatNumber(activeGroup.hideoutNeeded, locale),
                        stash: formatNumber(activeGroup.inStashFir, locale),
                      })}
                      {(activeGroup.storyNeeded ?? 0) > 0 &&
                        ` · ${t("dashboard.sourceStoryShort")}: ${formatNumber(activeGroup.storyNeeded ?? 0, locale)}`}
                    </p>
                  )}
                </div>
                <div class="nrc-tag-row">
                  {activeGroup.targetItemTpls.length === 1 && (
                    <WatchItemButton
                      tpl={activeGroup.targetItemTpls[0]}
                      label={activeGroup.targetItemLabels[0] || activeGroup.title}
                      pinned={pinnedItemTplSet.has(
                        activeGroup.targetItemTpls[0].trim().toLowerCase()
                      )}
                      t={t}
                    />
                  )}
                  {craftSuggestions.length > 0 && (
                    <CraftSuggestionsBadge suggestions={craftSuggestions} compact />
                  )}
                  {(() => {
                    const storyCommitment = activeGroup.commitments.find(
                      (c) => c.source === "story" && c.storyChapterId
                    );
                    if (!storyCommitment?.storyChapterId) return null;
                    const chapterId = storyCommitment.storyChapterId;
                    const chapterName =
                      storyCommitment.storyChapterName || t("dashboard.sourceStoryShort");
                    return (
                      <button
                        type="button"
                        class="nrc-tag nrc-story-source-badge is-interactive"
                        title={t("dashboard.storyChapterTooltip", { chapter: chapterName })}
                        onClick={() => appStore.openStoryChapter(chapterId, "chapters")}
                        data-testid="item-detail-story-badge"
                      >
                        {t("dashboard.sourceStoryShort")}
                      </button>
                    );
                  })()}
                  {isHandInReadyGroup(activeGroup) && (
                    <span class="nrc-tag nrc-tag-handin">{t("handIn.readyLabel")}</span>
                  )}
                  {activeGroup.isContended && (
                    <span class="nrc-contended-badge" title={t("dashboard.sharedTooltip")}>
                      {t("dashboard.sharedBadge")}
                    </span>
                  )}
                  {activeGroup.hasFirRequirement && <FirBadge />}
                  {activeGroup.qualifiers.dogtagLevel ? (
                    <span class="nrc-tag">
                      {t("dashboard.dogtagLv", { level: activeGroup.qualifiers.dogtagLevel })}
                    </span>
                  ) : null}
                  {activeGroup.qualifiers.isEncoded && (
                    <span class="nrc-tag">{t("common.encoded")}</span>
                  )}
                </div>
              </div>

              {acceptedItemsSummary && (
                <div class="nrc-accepted-items-box">
                  <div class="nrc-accepted-items-head">
                    <span class="nrc-section-heading nrc-accepted-items-title">
                      {t("dashboard.acceptedItemsHeading", {
                        total: formatNumber(acceptedItemsSummary.totalCount, locale),
                        owned: formatNumber(acceptedItemsSummary.totalOwnedUnits, locale),
                      })}
                    </span>
                    {acceptedItemsSummary.totalCount > acceptedItemsSummary.defaultLimit && (
                      <button
                        type="button"
                        class="nrc-btn nrc-btn-xs"
                        onClick={() => setAcceptedExpanded((v) => !v)}
                      >
                        {acceptedExpanded
                          ? t("dashboard.acceptedShowFewer")
                          : t("dashboard.acceptedShowAll", {
                              count: formatNumber(acceptedItemsSummary.totalCount, locale),
                            })}
                      </button>
                    )}
                  </div>

                  {acceptedExpanded && acceptedItemsSummary.totalCount > 16 && (
                    <input
                      type="search"
                      class="nrc-input nrc-accepted-search"
                      placeholder={t("dashboard.acceptedSearchPlaceholder")}
                      value={acceptedSearch}
                      onInput={(e) => setAcceptedSearch(e.currentTarget.value)}
                    />
                  )}

                  <div class="nrc-accepted-chips">
                    {(() => {
                      const filterQ = acceptedExpanded ? acceptedSearch.trim().toLowerCase() : "";
                      const baseList = acceptedExpanded
                        ? acceptedItemsSummary.entries.filter(
                            (e) => !filterQ || e.label.toLowerCase().includes(filterQ)
                          )
                        : acceptedItemsSummary.entries.slice(0, acceptedItemsSummary.defaultLimit);
                      return baseList.map((entry) => (
                        <span
                          key={entry.label}
                          class={`nrc-accepted-chip ${entry.owned > 0 ? "is-owned" : ""}`}
                        >
                          <span>{entry.label}</span>
                          {entry.owned > 0 && (
                            <span class="nrc-accepted-owned-badge nrc-mono">
                              ×{formatNumber(entry.owned, locale)}
                            </span>
                          )}
                          {entry.equipped > 0 && (
                            <span class="nrc-equipped-pill nrc-mono">
                              {t("item.equippedOnPmc", {
                                count: formatNumber(entry.equipped, locale),
                              })}
                            </span>
                          )}
                          <WatchItemButton
                            tpl={entry.tpl}
                            label={entry.label}
                            pinned={pinnedItemTplSet.has(entry.tpl.trim().toLowerCase())}
                            compact
                            t={t}
                          />
                        </span>
                      ));
                    })()}
                  </div>
                </div>
              )}

              <div class="nrc-item-stats-grid">
                <div class="nrc-kpi-mini">
                  <span>{t("dashboard.totalNeeded")}</span>
                  <strong class="nrc-mono">{formatNumber(activeGroup.totalNeeded, locale)}</strong>
                </div>
                <div class="nrc-kpi-mini">
                  <span>{t("dashboard.inStashFirTotal")}</span>
                  <strong class="nrc-mono">
                    {formatNumber(activeGroup.inStashFir, locale)} /{" "}
                    {formatNumber(activeGroup.inStashTotal, locale)}
                  </strong>
                  {activeGroup.equippedTotal > 0 && (
                    <span class="nrc-equipped-pill nrc-mono">
                      {t("item.equippedOnPmc", {
                        count: formatNumber(activeGroup.equippedTotal, locale),
                      })}
                    </span>
                  )}
                </div>
                <div class="nrc-kpi-mini">
                  <span>{t("dashboard.allocated")}</span>
                  <strong class="nrc-mono nrc-ok-text">
                    {formatNumber(activeGroup.allocatedTotal, locale)}
                  </strong>
                </div>
                <div class="nrc-kpi-mini">
                  <span>{t("dashboard.shortage")}</span>
                  <strong
                    class={`nrc-mono ${activeGroup.shortageTotal > 0 ? "nrc-warn-text" : "nrc-ok-text"}`}
                  >
                    {formatNumber(activeGroup.shortageTotal, locale)}
                  </strong>
                </div>
              </div>

              {(keepVerdict || traderOffers.length > 0) && (
                <div class="nrc-item-intel-row">
                  {keepVerdict && (
                    <div
                      class={`nrc-verdict-banner is-${
                        keepVerdict.hideoutPending
                          ? "keep"
                          : keepVerdict.verdict === "safe_to_sell"
                            ? "sell"
                            : keepVerdict.verdict
                      }`}
                    >
                      <div class="nrc-verdict-head">
                        <span class="nrc-verdict-kicker">
                          {activeGroup.isCurrency
                            ? translateWithFallback(t, "verdict.currencyHeading", "Cash Reserve")
                            : t("verdict.heading")}
                        </span>
                        <strong class="nrc-verdict-title">
                          {keepVerdict.hideoutPending
                            ? translateWithFallback(
                                t,
                                "verdict.hideoutPending",
                                "Hideout Pending — Waiting for Hideout data before evaluating sell safety"
                              )
                            : activeGroup.isCurrency
                              ? keepVerdict.verdict === "keep"
                                ? translateWithFallback(
                                    t,
                                    "verdict.keepCurrency",
                                    "Keep — needed for tasks & Hideout"
                                  )
                                : translateWithFallback(
                                    t,
                                    "verdict.surplusCurrency",
                                    "Balance covers all tracked requirements"
                                  )
                              : keepVerdict.verdict === "keep"
                                ? t("verdict.keepAll")
                                : keepVerdict.verdict === "surplus"
                                  ? t("verdict.surplusCount", {
                                      count: formatNumber(keepVerdict.surplusTotal, locale),
                                    })
                                  : keepVerdict.inStashTotal > 0
                                    ? t("verdict.safeToSellCount", {
                                        count: formatNumber(keepVerdict.inStashTotal, locale),
                                      })
                                    : t("verdict.safeToSellNone")}
                        </strong>
                        {keepVerdict.equippedTotal > 0 && (
                          <span class="nrc-equipped-pill nrc-mono">
                            {t("item.equippedOnPmc", {
                              count: formatNumber(keepVerdict.equippedTotal, locale),
                            })}
                          </span>
                        )}
                      </div>
                      <div class="nrc-verdict-meta nrc-mono">
                        <span>
                          {t("verdict.breakdown", {
                            needed: formatNumber(
                              activeGroup.targetItemTpls.length > 1
                                ? activeGroup.totalNeeded
                                : keepVerdict.totalNeeded,
                              locale
                            ),
                            firNeeded: formatNumber(
                              activeGroup.targetItemTpls.length > 1
                                ? activeGroup.firNeeded
                                : keepVerdict.firNeeded,
                              locale
                            ),
                            nonFirNeeded: formatNumber(
                              activeGroup.targetItemTpls.length > 1
                                ? activeGroup.nonFirNeeded
                                : keepVerdict.nonFirNeeded,
                              locale
                            ),
                            stash: formatNumber(keepVerdict.inStashTotal, locale),
                            stashFir: formatNumber(keepVerdict.inStashFir, locale),
                            stashNonFir: formatNumber(keepVerdict.inStashNonFir, locale),
                          })}
                        </span>
                        {activeGroupSurplusVariants.length > 0 && (
                          <span>
                            {translateWithFallback(
                              t,
                              "verdict.surplusVariants",
                              "Surplus items: {items}",
                              {
                                items: activeGroupSurplusVariants
                                  .map((v) => `${formatNumber(v.surplusTotal, locale)}× ${v.label}`)
                                  .join(", "),
                              }
                            )}
                          </span>
                        )}
                        {activeGroup.targetItemTpls.length > 1 &&
                          keepVerdict.totalNeeded > activeGroup.totalNeeded && (
                            <span class="nrc-text-secondary">
                              {translateWithFallback(
                                t,
                                "verdict.variantSpecificDemandNote",
                                "+{count} needed across specific variants in other tasks or Hideout stages",
                                {
                                  count: formatNumber(
                                    keepVerdict.totalNeeded - activeGroup.totalNeeded,
                                    locale
                                  ),
                                }
                              )}
                            </span>
                          )}
                        {keepVerdict.equippedProtected > 0 && (
                          <span class="nrc-verdict-protected-note">
                            {t("verdict.equippedProtectedNote", {
                              count: formatNumber(keepVerdict.equippedProtected, locale),
                            })}
                          </span>
                        )}
                        {(keepVerdict.surplusFir > 0 || keepVerdict.surplusNonFir > 0) && (
                          <span>
                            {t("verdict.surplusBreakdown", {
                              surplusFir: formatNumber(keepVerdict.surplusFir, locale),
                              surplusNonFir: formatNumber(keepVerdict.surplusNonFir, locale),
                            })}
                          </span>
                        )}
                        {(surplusValueByKey.get(activeGroup.key) ?? 0) > 0 && (
                          <span class="nrc-ok-text">
                            {t("items.surplusValueEst", {
                              value: `₽${formatNumber(
                                Math.round(surplusValueByKey.get(activeGroup.key) ?? 0),
                                locale
                              )}`,
                            })}
                          </span>
                        )}
                        {isLookaheadLimited &&
                          activeGroup.targetItemTpls.length <= 1 &&
                          keepVerdict.totalNeeded > activeGroup.totalNeeded && (
                            <span class="nrc-text-secondary">
                              {t("items.futureNeedCallout", {
                                count: formatNumber(
                                  keepVerdict.totalNeeded - activeGroup.totalNeeded,
                                  locale
                                ),
                              })}
                            </span>
                          )}
                      </div>
                    </div>
                  )}

                  {traderOffers.length > 0 && (
                    <div>
                      <TraderOffersBadge
                        offers={traderOffers}
                        requiresFir={warnAboutTraderFir && !hasHideoutFirDemand}
                      />
                      {warnAboutTraderFir && hasHideoutFirDemand && (
                        <p class="nrc-trader-offers-fir-note">
                          {translateWithFallback(
                            t,
                            "traderOffer.firRequirementWarning",
                            "Trader purchases and barters do not count as found in raid for these requirements."
                          )}
                        </p>
                      )}
                    </div>
                  )}
                </div>
              )}

              <h4 class="nrc-section-heading">
                {allocationPriority === "hideout_first"
                  ? t("dashboard.allocationBreakdownHideout")
                  : t("dashboard.allocationBreakdown")}
              </h4>
              <div class="nrc-table-wrap">
                <table class="nrc-table">
                  <thead>
                    <tr>
                      <th>{t("dashboard.colSource")}</th>
                      <th>{t("dashboard.colRequirement")}</th>
                      <th>{t("dashboard.colFir")}</th>
                      <th>{t("dashboard.colNeeded")}</th>
                      <th>{t("dashboard.colCovered")}</th>
                      <th>{t("dashboard.colShortage")}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {activeGroup.commitments.map((c) => {
                      const commitmentTaskId = c.taskId;
                      const isStory = c.source === "story";
                      const isHideout = c.source === "hideout";
                      const isCraft = commitmentTaskId?.startsWith("craft:");
                      const title = isCraft ? `${c.traderName}: ${c.taskTitle}` : c.taskTitle;
                      const badgeText = isStory
                        ? t("dashboard.sourceStoryShort")
                        : isCraft
                          ? t("dashboard.craftSourceTag")
                          : tierLabel(c.tier);
                      const sourceDetail = isStory
                        ? c.storyChapterName && c.storyChapterName !== c.traderName
                          ? `${c.traderName} · ${c.storyChapterName}`
                          : c.storyChapterName || c.traderName
                        : isHideout || isCraft
                          ? null
                          : c.traderName;
                      return (
                        <tr key={c.id}>
                          <td>
                            <span class="nrc-tag-row">
                              <span
                                class={`nrc-tier-pill ${isStory ? "is-story" : `is-${c.tier}`}`}
                              >
                                {badgeText}
                              </span>
                              {sourceDetail && (
                                <span class="nrc-text-secondary nrc-text-xs">{sourceDetail}</span>
                              )}
                            </span>
                          </td>
                          <td>
                            {isStory && c.storyChapterId ? (
                              <button
                                type="button"
                                class="nrc-link-btn"
                                onClick={() =>
                                  appStore.openStoryChapter(c.storyChapterId ?? "", "chapters")
                                }
                              >
                                {title}
                              </button>
                            ) : commitmentTaskId && !c.isRepeatable && !isCraft ? (
                              <button
                                type="button"
                                class="nrc-link-btn"
                                onClick={() => appStore.openTaskDrawer(commitmentTaskId)}
                              >
                                {title}
                              </button>
                            ) : (
                              <span>{title}</span>
                            )}
                          </td>
                          <td>{c.foundInRaid ? <FirBadge /> : "—"}</td>
                          <td class="nrc-mono">{formatNumber(c.remainingNeeded, locale)}</td>
                          <td class="nrc-mono nrc-ok-text">
                            {formatNumber(c.allocatedFromStash, locale)}
                          </td>
                          <td
                            class={`nrc-mono ${c.shortage > 0 ? "nrc-warn-text" : "nrc-text-muted"}`}
                          >
                            {formatNumber(c.shortage, locale)}
                          </td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
