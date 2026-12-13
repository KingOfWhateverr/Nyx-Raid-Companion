import type { JSX } from "preact";
import { useEffect, useMemo, useRef, useState } from "preact/hooks";
import { CraftSuggestionsBadge } from "../../components/CraftSuggestionsBadge";
import { TraderOffersBadge } from "../../components/TraderOffersBadge";
import {
  buildPinnedCraftSummaries,
  evaluateGroupKeepVerdict,
  findCraftSuggestionsForTpls,
  type ItemKeepVerdict,
  makeHideoutPinKey,
} from "../../domain/hideoutIntel";
import {
  type AllocationSourceTier,
  buildItemAllocations,
  getStackEquippedCount,
  type ItemAllocationCommitment,
  type ItemAllocationGroup,
  isCurrencyTemplateId,
  isHandInObjectiveType,
  stackMatchesQualifiers,
} from "../../domain/itemAllocation";
import type { BuiltTaskIndex, LiveStatusMaps } from "../../domain/taskIndex";
import { evaluateTraderOffersForTpls } from "../../domain/traderOffers";
import { formatNumber, type Translator } from "../../i18n";
import { appStore, useAppStore } from "../../state/store";
import {
  type HideoutAreaProgressDto,
  type HideoutProgressResponseDto,
  type ItemHandbookEntryDto,
  type RequiredItemInventoryStackDto,
  TaskStatus,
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

type ItemsScope = "now" | "all" | "pinned";
type ItemsSource = "all" | "tasks" | "hideout";
type ItemsTypeFilter = "all" | "items" | "currency";
type ItemsSortMode = "default" | "rub_value";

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

function resolveGroupHandbookInfo(
  group: Pick<ItemAllocationGroup, "targetItemTpls">,
  handbookByTpl: ReadonlyMap<string, ItemHandbookEntryDto>
): { iconUrl: string | null; priceRub: number } {
  let iconUrl: string | null = null;
  let priceRub = 0;
  for (const rawTpl of group.targetItemTpls) {
    const entry = handbookByTpl.get(rawTpl.trim().toLowerCase());
    if (!entry) continue;
    if (!iconUrl && entry.iconUrl) {
      iconUrl = entry.iconUrl;
    }
    if (priceRub <= 0 && entry.priceRub > 0) {
      priceRub = entry.priceRub;
    }
    if (iconUrl && priceRub > 0) break;
  }
  return { iconUrl, priceRub };
}

function isStageConstructibleOrUnlocked(area: HideoutAreaProgressDto, stageIdx: number): boolean {
  if (stageIdx !== 0 || area.isConstructing) {
    return false;
  }
  const stages =
    area.upcomingStages && area.upcomingStages.length > 0
      ? area.upcomingStages
      : area.nextStage
        ? [area.nextStage]
        : [];
  const stage = stages[0];
  if (!stage) return false;
  return stage.requirements.every((req) => req.kind.trim().toLowerCase() !== "area" || req.isMet);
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
    allocatedTotal += c.allocatedFromStash;
    shortageTotal += c.shortage;
    if (c.tier === "active") {
      activeNeeded += c.remainingNeeded;
      activeAllocated += c.allocatedFromStash;
      activeShortage += c.shortage;
    }
  }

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
    totalNeeded,
    firNeeded,
    nonFirNeeded,
    taskNeeded,
    hideoutNeeded,
    isContended: taskNeeded > 0 && hideoutNeeded > 0 && shortageTotal > 0,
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

  const [search, setSearch] = useState("");
  const [scope, setScope] = useState<ItemsScope>("now");
  const [sourceFilter, setSourceFilter] = useState<ItemsSource>("all");
  const [typeFilter, setTypeFilter] = useState<ItemsTypeFilter>("all");
  const [firOnly, setFirOnly] = useState(false);
  const [shortageOnly, setShortageOnly] = useState(false);
  const [surplusOnly, setSurplusOnly] = useState(false);
  const [sharedOnly, setSharedOnly] = useState(false);
  const [sortMode, setSortMode] = useState<ItemsSortMode>("default");
  const [selectedKey, setSelectedKey] = useState<string | null>(null);
  const [acceptedExpanded, setAcceptedExpanded] = useState(false);
  const [acceptedSearch, setAcceptedSearch] = useState("");
  const listScrollRef = useRef<HTMLDivElement>(null);

  const handleSourceChange = (nextSource: ItemsSource) => {
    setSourceFilter(nextSource);
    if (nextSource !== "all") {
      setSharedOnly(false);
    }
  };

  const resetFilters = () => {
    setScope("now");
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
    scope !== "now" ||
    sourceFilter !== "all" ||
    typeFilter !== "all" ||
    firOnly ||
    shortageOnly ||
    surplusOnly ||
    sharedOnly ||
    sortMode !== "default" ||
    search.trim().length > 0;

  const stashCountsByTpl = useMemo(() => {
    const map = new Map<
      string,
      { total: number; fir: number; equipped: number; equippedFir: number }
    >();
    for (const stack of inventoryStacks) {
      const tpl = stack.templateId?.trim().toLowerCase();
      if (!tpl || stack.count <= 0) continue;
      const cur = map.get(tpl) ?? { total: 0, fir: 0, equipped: 0, equippedFir: 0 };
      cur.total += stack.count;
      const eq = getStackEquippedCount(stack);
      cur.equipped += eq;
      if (stack.foundInRaid) {
        cur.fir += stack.count;
        cur.equippedFir += eq;
      }
      map.set(tpl, cur);
    }
    return map;
  }, [inventoryStacks]);

  const scopedHideoutProgress = useMemo<HideoutProgressResponseDto | null>(() => {
    if (sourceFilter === "tasks" || !hideoutProgress) {
      return null;
    }
    if (scope === "all") {
      return hideoutProgress;
    }
    const filteredAreas = hideoutProgress.areas.map((area) => {
      const stages =
        area.upcomingStages && area.upcomingStages.length > 0
          ? area.upcomingStages
          : area.nextStage
            ? [area.nextStage]
            : [];
      const keptStages = stages.filter((stage, idx) => {
        const pinKey = makeHideoutPinKey(area.type, stage.level);
        const isPinnedStage = pinnedHideoutTargets.has(pinKey);
        const isConstructingStage = area.isConstructing && idx === 0;
        if (isConstructingStage) return false;
        if (scope === "pinned") {
          return isPinnedStage;
        }
        // scope === "now": next unlocked/constructible stage OR pinned stage
        return isPinnedStage || isStageConstructibleOrUnlocked(area, idx);
      });
      return {
        ...area,
        nextStage: keptStages[0] ?? null,
        upcomingStages: keptStages,
      };
    });

    return {
      ...hideoutProgress,
      areas: filteredAreas,
    };
  }, [sourceFilter, hideoutProgress, scope, pinnedHideoutTargets]);

  const baseAllocation = useMemo(
    () =>
      buildItemAllocations(taskIndex, statusMaps, inventoryStacks, scopedHideoutProgress, {
        priorityMode: allocationPriority,
        sourceFilter,
        nextHideoutStageOnly: false,
        includeRepeatables,
        repeatableTasks,
        pinnedOnly: scope === "pinned",
        pinnedTaskIds,
        pinnedHideoutTargets,
      }),
    [
      taskIndex,
      statusMaps,
      inventoryStacks,
      scopedHideoutProgress,
      allocationPriority,
      sourceFilter,
      includeRepeatables,
      repeatableTasks,
      scope,
      pinnedTaskIds,
      pinnedHideoutTargets,
    ]
  );

  const fullAllocation = useMemo(
    () =>
      buildItemAllocations(taskIndex, statusMaps, inventoryStacks, hideoutProgress, {
        priorityMode: allocationPriority,
        sourceFilter: "all",
        nextHideoutStageOnly: false,
        includeRepeatables: true,
        repeatableTasks,
        pinnedOnly: false,
      }),
    [taskIndex, statusMaps, inventoryStacks, hideoutProgress, allocationPriority, repeatableTasks]
  );

  const pinnedCraftSummaries = useMemo(
    () => buildPinnedCraftSummaries(pinnedCraftIds, hideoutProgress, taskIndex, statusMaps),
    [pinnedCraftIds, hideoutProgress, taskIndex, statusMaps]
  );

  const scopedGroups = useMemo(() => {
    const groupByKey = new Map<string, ItemAllocationGroup>();
    const singleTplGroupKey = new Map<string, string>();

    for (const g of baseAllocation.groups) {
      const keptCommitments = g.commitments.filter((c) => {
        if (c.remainingNeeded <= 0) return false;
        if (scope !== "now") return true;
        if (c.source === "hideout") return true;
        return (
          c.tier === "active" ||
          c.tier === "available" ||
          (c.taskId !== null && pinnedTaskIds.has(c.taskId) && c.taskStatus !== TaskStatus.Success)
        );
      });
      if (keptCommitments.length === 0) continue;

      const rebuilt = recomputeGroupFromCommitments(g, keptCommitments);
      groupByKey.set(rebuilt.key, rebuilt);
      if (
        rebuilt.targetItemTpls.length === 1 &&
        rebuilt.qualifiers.dogtagLevel === null &&
        rebuilt.qualifiers.minDurability === null &&
        rebuilt.qualifiers.maxDurability === null &&
        !rebuilt.qualifiers.isEncoded
      ) {
        singleTplGroupKey.set(rebuilt.targetItemTpls[0].trim().toLowerCase(), rebuilt.key);
      }
    }

    // Merge pinned craft ingredients when hideout/crafts are in scope
    if (sourceFilter !== "tasks" && pinnedCraftSummaries.length > 0) {
      const craftModifiedKeys = new Set<string>();

      for (const craft of pinnedCraftSummaries) {
        for (let idx = 0; idx < (craft.recipe.ingredients ?? []).length; idx++) {
          const ing = craft.recipe.ingredients[idx];
          const tpl = ing.templateId?.trim();
          if (!tpl || ing.count <= 0) continue;
          const normTpl = tpl.toLowerCase();
          const sig = `Single||||0|${normTpl}`;
          const existingKey = singleTplGroupKey.get(normTpl) ?? (groupByKey.has(sig) ? sig : null);

          let targetGroup: ItemAllocationGroup;
          if (existingKey && groupByKey.has(existingKey)) {
            targetGroup = groupByKey.get(existingKey) as ItemAllocationGroup;
          } else {
            const stash = stashCountsByTpl.get(normTpl) ?? {
              total: Math.max(0, ing.inStashCount ?? 0),
              fir: 0,
              equipped: 0,
              equippedFir: 0,
            };
            targetGroup = recomputeGroupFromCommitments(
              {
                key: sig,
                title: ing.label?.trim() || tpl,
                isCurrency: isCurrencyTemplateId(tpl),
                targetItemTpls: [tpl],
                targetItemLabels: [ing.label?.trim() || tpl],
                qualifiers: {
                  dogtagLevel: null,
                  minDurability: null,
                  maxDurability: null,
                  isEncoded: false,
                },
                inStashTotal: stash.total,
                inStashFir: stash.fir,
                equippedTotal: stash.equipped,
                equippedFir: stash.equippedFir,
              },
              []
            );
            groupByKey.set(sig, targetGroup);
            singleTplGroupKey.set(normTpl, sig);
          }

          targetGroup.commitments.push({
            id: `craft|${craft.recipeId}|${normTpl}|${idx}`,
            groupKey: targetGroup.key,
            source: "hideout",
            tier: "hideout",
            taskId: null,
            taskTitle: `${craft.areaName}: ${craft.title}`,
            traderId: null,
            traderName: t("dashboard.craftSourceTag"),
            objectiveId: `craft:${craft.recipeId}:${idx}`,
            objectiveType: "Craft",
            isKappaRequired: false,
            isNextHideoutStage: true,
            foundInRaid: ing.requiresFoundInRaid === true,
            totalRequired: ing.count,
            alreadyHandedOver: 0,
            remainingNeeded: ing.count,
            allocatedFromStash: 0,
            shortage: ing.count,
            taskStatus: null,
          });
          craftModifiedKeys.add(targetGroup.key);
        }
      }

      for (const key of craftModifiedKeys) {
        const grp = groupByKey.get(key);
        if (!grp) continue;
        // Re-allocate stash across this group's commitments (FIR commitments take FIR first)
        let remFir = grp.inStashFir;
        let remNonFir = Math.max(0, grp.inStashTotal - grp.inStashFir);
        const sorted = [...grp.commitments].sort((a, b) => {
          if (a.foundInRaid !== b.foundInRaid) return a.foundInRaid ? -1 : 1;
          return 0;
        });
        for (const c of sorted) {
          let take = 0;
          if (c.foundInRaid) {
            take = Math.min(c.remainingNeeded, remFir);
            remFir -= take;
          } else {
            const takeNonFir = Math.min(c.remainingNeeded, remNonFir);
            remNonFir -= takeNonFir;
            const takeFir = Math.min(c.remainingNeeded - takeNonFir, remFir);
            remFir -= takeFir;
            take = takeNonFir + takeFir;
          }
          c.allocatedFromStash = take;
          c.shortage = Math.max(0, c.remainingNeeded - take);
        }
        groupByKey.set(key, recomputeGroupFromCommitments(grp, grp.commitments));
      }
    }

    return Array.from(groupByKey.values()).sort((a, b) => {
      if (a.isCurrency !== b.isCurrency) return a.isCurrency ? -1 : 1;
      if (b.shortageTotal !== a.shortageTotal) return b.shortageTotal - a.shortageTotal;
      return a.title.localeCompare(b.title);
    });
  }, [
    baseAllocation.groups,
    scope,
    pinnedTaskIds,
    sourceFilter,
    pinnedCraftSummaries,
    stashCountsByTpl,
    t,
  ]);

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

  const { verdictByKey, surplusValueByKey } = useMemo(() => {
    const verdicts = new Map<string, ItemKeepVerdict>();
    const values = new Map<string, number>();
    for (const group of scopedGroups) {
      const verdict = evaluateGroupKeepVerdict(group, fullAllocation, inventoryStacks);
      verdicts.set(group.key, verdict);
      if (verdict.surplusTotal > 0) {
        const { priceRub } = resolveGroupHandbookInfo(group, handbookByTpl);
        values.set(group.key, verdict.surplusTotal * priceRub);
      } else {
        values.set(group.key, 0);
      }
    }
    return { verdictByKey: verdicts, surplusValueByKey: values };
  }, [scopedGroups, fullAllocation, inventoryStacks, handbookByTpl]);

  const surplusGroupKeys = useMemo(() => {
    if (!surplusOnly) return null;
    const keys = new Set<string>();
    for (const group of scopedGroups) {
      const verdict = verdictByKey.get(group.key);
      if (
        verdict &&
        (verdict.surplusTotal > 0 ||
          (verdict.verdict === "safe_to_sell" && verdict.inStashTotal > 0))
      ) {
        keys.add(group.key);
      }
    }
    return keys;
  }, [surplusOnly, scopedGroups, verdictByKey]);

  const filteredGroups = useMemo(() => {
    const q = search.trim().toLowerCase();
    const list = scopedGroups.filter((g) => {
      if (typeFilter === "items" && g.isCurrency) return false;
      if (typeFilter === "currency" && !g.isCurrency) return false;
      if (firOnly && !g.hasFirRequirement) return false;
      if (shortageOnly && g.shortageTotal <= 0) return false;
      if (surplusOnly && surplusGroupKeys && !surplusGroupKeys.has(g.key)) return false;
      if (sharedOnly && sourceFilter === "all" && !g.isContended) return false;
      if (q) {
        const matchTitle = g.title.toLowerCase().includes(q);
        const matchLabels = g.targetItemLabels.some((l) => l.toLowerCase().includes(q));
        const matchCommit = g.commitments.some((c) => c.taskTitle.toLowerCase().includes(q));
        if (!matchTitle && !matchLabels && !matchCommit) return false;
      }
      return true;
    });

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
  }, [
    scopedGroups,
    search,
    typeFilter,
    firOnly,
    shortageOnly,
    surplusOnly,
    surplusGroupKeys,
    sharedOnly,
    sourceFilter,
    sortMode,
    surplusValueByKey,
    verdictByKey,
  ]);

  const hasMatchesInAllScope = useMemo(() => {
    if (scope !== "now" || filteredGroups.length > 0) return false;
    const q = search.trim().toLowerCase();
    return fullAllocation.groups.some((g) => {
      if (sourceFilter === "tasks" && !g.hasTaskSource) return false;
      if (sourceFilter === "hideout" && !g.hasHideoutSource) return false;
      if (typeFilter === "items" && g.isCurrency) return false;
      if (typeFilter === "currency" && !g.isCurrency) return false;
      if (firOnly && !g.hasFirRequirement) return false;
      if (shortageOnly && g.shortageTotal <= 0) return false;
      if (sharedOnly && sourceFilter === "all" && !g.isContended) return false;
      if (q) {
        const matchTitle = g.title.toLowerCase().includes(q);
        const matchLabels = g.targetItemLabels.some((l) => l.toLowerCase().includes(q));
        const matchCommit = g.commitments.some((c) => c.taskTitle.toLowerCase().includes(q));
        if (!matchTitle && !matchLabels && !matchCommit) return false;
      }
      return true;
    });
  }, [
    scope,
    filteredGroups.length,
    fullAllocation.groups,
    sourceFilter,
    typeFilter,
    firOnly,
    shortageOnly,
    sharedOnly,
    search,
  ]);

  useEffect(() => {
    const targetTpl = state.selectedItemTpl;
    if (!targetTpl) return;
    const normTarget = targetTpl.trim().toLowerCase();
    if (!normTarget) {
      appStore.clearSelectedItem();
      return;
    }

    const matchesTarget = (g: ItemAllocationGroup) =>
      g.targetItemTpls.some((tpl) => tpl.trim().toLowerCase() === normTarget);

    const matchInFiltered = filteredGroups.find(matchesTarget);
    if (matchInFiltered) {
      setSelectedKey(matchInFiltered.key);
      appStore.clearSelectedItem();
      return;
    }

    const matchInScoped = scopedGroups.find(matchesTarget);
    if (matchInScoped) {
      setSearch("");
      setTypeFilter("all");
      setFirOnly(false);
      setShortageOnly(false);
      setSurplusOnly(false);
      setSharedOnly(false);
      return;
    }

    const matchInFull = fullAllocation.groups.find(matchesTarget);
    if (matchInFull) {
      setScope("all");
      setSourceFilter("all");
      setSearch("");
      setTypeFilter("all");
      setFirOnly(false);
      setShortageOnly(false);
      setSurplusOnly(false);
      setSharedOnly(false);
      return;
    }

    appStore.clearSelectedItem();
  }, [state.selectedItemTpl, filteredGroups, scopedGroups, fullAllocation.groups]);

  useEffect(() => {
    if (state.selectedItemTpl) {
      return;
    }
    if (selectedKey && filteredGroups.some((g) => g.key === selectedKey)) {
      return;
    }
    setSelectedKey(filteredGroups[0]?.key ?? null);
  }, [filteredGroups, selectedKey, state.selectedItemTpl]);

  const activeGroup: ItemAllocationGroup | null =
    filteredGroups.find((g) => g.key === selectedKey) ?? filteredGroups[0] ?? null;

  useEffect(() => {
    setAcceptedExpanded(false);
    setAcceptedSearch("");
  }, [activeGroup?.key]);

  const keepVerdict = useMemo(() => {
    if (!activeGroup) return null;
    return evaluateGroupKeepVerdict(activeGroup, fullAllocation, inventoryStacks);
  }, [activeGroup, fullAllocation, inventoryStacks]);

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
      localeCode: locale,
    });
  }, [
    activeGroup,
    state.meta?.traderOffers,
    taskIndex,
    statusMaps,
    state.traderStatusById,
    inventoryStacks,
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
      for (const stack of inventoryStacks) {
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
      { label: string; owned: number; equipped: number; seenTpls: Set<string> }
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
          owned: ownedForTpl,
          equipped: eqForTpl,
          seenTpls: new Set([normTpl]),
        });
      }
    }

    const entries = Array.from(byLabel.values())
      .map(({ label, owned, equipped }) => ({ label, owned, equipped }))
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
  }, [activeGroup, inventoryStacks]);

  const isNonFirHideoutPolicy =
    (hideoutProgress?.hideoutFirPolicy ?? "").trim().toLowerCase() === "non_fir";

  const isHandInReadyGroup = (group: ItemAllocationGroup): boolean =>
    group.hasActiveRequirement &&
    group.activeShortage === 0 &&
    group.activeNeeded > 0 &&
    group.inStashTotal > 0 &&
    group.commitments.some(
      (c) =>
        c.tier === "active" &&
        isHandInObjectiveType(c.objectiveType) &&
        c.remainingNeeded > 0 &&
        c.shortage === 0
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

  return (
    <div class="nrc-items-tab">
      <div class="nrc-filter-bar nrc-items-toolbar-stack">
        {/* Row 1: Search, Scope, Source, Allocation Priority & Reset */}
        <div class="nrc-items-toolbar-row">
          <input
            type="search"
            class="nrc-input"
            placeholder={t("dashboard.itemsSearchPlaceholder")}
            value={search}
            onInput={(e) => setSearch(e.currentTarget.value)}
          />

          <div class="nrc-segmented" role="group" aria-label={t("dashboard.scopeNow")}>
            <button
              type="button"
              class={`nrc-seg-btn ${scope === "now" ? "is-active" : ""}`}
              aria-pressed={scope === "now"}
              onClick={() => setScope("now")}
            >
              {t("dashboard.scopeNow")}
            </button>
            <button
              type="button"
              class={`nrc-seg-btn ${scope === "all" ? "is-active" : ""}`}
              aria-pressed={scope === "all"}
              onClick={() => setScope("all")}
            >
              {t("dashboard.scopeAll")}
            </button>
            <button
              type="button"
              class={`nrc-seg-btn ${scope === "pinned" ? "is-active" : ""}`}
              aria-pressed={scope === "pinned"}
              onClick={() => setScope("pinned")}
            >
              {t("dashboard.scopePinned")}
            </button>
          </div>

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
          </div>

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

          <select
            class="nrc-select"
            aria-label={t("items.sortDefault")}
            value={sortMode}
            onChange={(e) => setSortMode(e.currentTarget.value as ItemsSortMode)}
          >
            <option value="default">{t("items.sortDefault")}</option>
            <option value="rub_value">{t("items.sortRubValue")}</option>
          </select>

          {hasFilterOverrides && (
            <button type="button" class="nrc-btn nrc-btn-xs" onClick={resetFilters}>
              {t("dashboard.resetFilters")}
            </button>
          )}
        </div>

        {/* Row 2: Type & Flags */}
        <div class="nrc-items-toolbar-row">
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
            <label class={`nrc-toggle-chip ${sourceFilter === "hideout" ? "is-disabled" : ""}`}>
              <input
                type="checkbox"
                checked={includeRepeatables}
                disabled={sourceFilter === "hideout"}
                onChange={(e) => appStore.setIncludeRepeatablesInItems(e.currentTarget.checked)}
              />
              <span>{t("dashboard.includeRepeatables")}</span>
            </label>
            {isNonFirHideoutPolicy && (
              <span class="nrc-hideout-policy-pill is-non-fir">
                {t("dashboard.nonFirHideoutPill")}
              </span>
            )}
          </div>
        </div>
      </div>

      <div class="nrc-split-shell nrc-items-split">
        <div class="nrc-list-pane nrc-items-list-pane">
          <div class="nrc-task-list-scroll" ref={listScrollRef}>
            {filteredGroups.length === 0 ? (
              <div class="nrc-empty-state">
                <strong>{t("dashboard.noItemsMatch")}</strong>
                <p>{surplusOnly ? t("dashboard.surplusEmptyHint") : t("dashboard.noItemsHint")}</p>
                <div class="nrc-tag-row">
                  {scope === "now" && hasMatchesInAllScope && (
                    <button
                      type="button"
                      class="nrc-btn nrc-btn-primary nrc-btn-xs"
                      onClick={() => setScope("all")}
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
              filteredGroups.map((group) => {
                const coveredPct = clampPercent(group.allocatedTotal, group.totalNeeded, 100);
                const active = group.key === activeGroup?.key;
                const handbookInfo = resolveGroupHandbookInfo(group, handbookByTpl);
                const surplusValueRub = surplusValueByKey.get(group.key) ?? 0;

                return (
                  <button
                    key={group.key}
                    type="button"
                    class={`nrc-item-row ${active ? "is-active" : ""} ${group.shortageTotal === 0 ? "is-covered" : ""}`}
                    onClick={() => setSelectedKey(group.key)}
                  >
                    <div class="nrc-task-row-top">
                      <span class="nrc-task-row-title">
                        <ItemIcon iconUrl={handbookInfo.iconUrl} />
                        {group.title}
                      </span>
                      <div class="nrc-tag-row">
                        {isHandInReadyGroup(group) && (
                          <span class="nrc-tag nrc-tag-handin is-compact">
                            {t("handIn.readyLabel")}
                          </span>
                        )}
                        {group.isContended && (
                          <span class="nrc-contended-badge" title={t("dashboard.sharedTooltip")}>
                            {t("dashboard.sharedBadge")}
                          </span>
                        )}
                        {group.hasFirRequirement && (
                          <span class="nrc-fir-badge" title={t("tooltip.fir")}>
                            {t("common.fir")}
                          </span>
                        )}
                        {group.shortageTotal > 0 ? (
                          <span class="nrc-shortage-badge nrc-mono">
                            -{formatNumber(group.shortageTotal, locale)}
                          </span>
                        ) : (
                          <span class="nrc-covered-badge">{t("dashboard.ready")}</span>
                        )}
                      </div>
                    </div>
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
              })
            )}
          </div>
        </div>

        <div class="nrc-detail-pane">
          {!activeGroup ? (
            <div class="nrc-empty-state">
              <strong>{t("dashboard.selectItem")}</strong>
            </div>
          ) : (
            <div class="nrc-detail-pane-scroll">
              <div class="nrc-item-detail-head">
                <div>
                  <h3 class="nrc-detail-title">
                    <ItemIcon
                      iconUrl={resolveGroupHandbookInfo(activeGroup, handbookByTpl).iconUrl}
                    />
                    {activeGroup.title}
                  </h3>
                  {activeGroup.isContended && (
                    <p class="nrc-warn-text nrc-text-sm nrc-mono">
                      {t("dashboard.contendedSplit", {
                        quest: formatNumber(activeGroup.taskNeeded, locale),
                        hideout: formatNumber(activeGroup.hideoutNeeded, locale),
                        stash: formatNumber(activeGroup.inStashFir, locale),
                      })}
                    </p>
                  )}
                </div>
                <div class="nrc-tag-row">
                  {isHandInReadyGroup(activeGroup) && (
                    <span class="nrc-tag nrc-tag-handin">{t("handIn.readyLabel")}</span>
                  )}
                  {activeGroup.isContended && (
                    <span class="nrc-contended-badge" title={t("dashboard.sharedTooltip")}>
                      {t("dashboard.sharedBadge")}
                    </span>
                  )}
                  {activeGroup.hasFirRequirement && (
                    <span class="nrc-fir-badge" title={t("tooltip.fir")}>
                      {t("common.fir")}
                    </span>
                  )}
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

              {(keepVerdict || craftSuggestions.length > 0 || traderOffers.length > 0) && (
                <div class="nrc-item-intel-row">
                  {keepVerdict && (
                    <div
                      class={`nrc-verdict-banner is-${keepVerdict.verdict === "safe_to_sell" ? "sell" : keepVerdict.verdict}`}
                    >
                      <div class="nrc-verdict-head">
                        <span class="nrc-verdict-kicker">{t("verdict.heading")}</span>
                        <strong class="nrc-verdict-title">
                          {keepVerdict.verdict === "keep"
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
                            needed: formatNumber(keepVerdict.totalNeeded, locale),
                            firNeeded: formatNumber(keepVerdict.firNeeded, locale),
                            nonFirNeeded: formatNumber(keepVerdict.nonFirNeeded, locale),
                            stash: formatNumber(keepVerdict.inStashTotal, locale),
                            stashFir: formatNumber(keepVerdict.inStashFir, locale),
                            stashNonFir: formatNumber(keepVerdict.inStashNonFir, locale),
                          })}
                        </span>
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
                        {scope === "now" && keepVerdict.totalNeeded > activeGroup.totalNeeded && (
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

                  {(craftSuggestions.length > 0 || traderOffers.length > 0) && (
                    <div class="nrc-item-craft-slot nrc-item-source-slot">
                      {craftSuggestions.length > 0 && (
                        <CraftSuggestionsBadge suggestions={craftSuggestions} />
                      )}
                      {traderOffers.length > 0 && (
                        <TraderOffersBadge
                          offers={traderOffers}
                          requiresFir={Boolean(activeGroup && activeGroup.firNeeded > 0)}
                        />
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
                      <th>{t("dashboard.colPriority")}</th>
                      <th>{t("dashboard.colRequirement")}</th>
                      <th>{t("dashboard.colSource")}</th>
                      <th>{t("dashboard.colFir")}</th>
                      <th>{t("dashboard.colNeeded")}</th>
                      <th>{t("dashboard.colCovered")}</th>
                      <th>{t("dashboard.colShortage")}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {activeGroup.commitments.map((c) => {
                      const commitmentTaskId = c.taskId;
                      return (
                        <tr key={c.id}>
                          <td>
                            <span class={`nrc-tier-pill is-${c.tier}`}>{tierLabel(c.tier)}</span>
                          </td>
                          <td>
                            {commitmentTaskId && !c.isRepeatable ? (
                              <button
                                type="button"
                                class="nrc-link-btn"
                                onClick={() => appStore.openTaskDrawer(commitmentTaskId)}
                              >
                                {c.taskTitle}
                              </button>
                            ) : (
                              <span>{c.taskTitle}</span>
                            )}
                          </td>
                          <td>{c.source === "hideout" ? c.traderName : c.traderName}</td>
                          <td>
                            {c.foundInRaid ? (
                              <span class="nrc-fir-badge" title={t("tooltip.fir")}>
                                {t("common.fir")}
                              </span>
                            ) : (
                              "—"
                            )}
                          </td>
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
