import type { JSX } from "preact";
import { useEffect, useMemo, useState } from "preact/hooks";
import { CraftSuggestionsBadge } from "../../components/CraftSuggestionsBadge";
import { TraderOffersBadge } from "../../components/TraderOffersBadge";
import {
  buildPinnedCraftSummaries,
  evaluateGroupKeepVerdict,
  findCraftSuggestionsForTpls,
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
import type { BuiltQuestIndex, LiveStatusMaps } from "../../domain/questIndex";
import { evaluateTraderOffersForTpls } from "../../domain/traderOffers";
import { formatNumber, type Translator } from "../../i18n";
import { appStore, useAppStore } from "../../state/store";
import {
  type HideoutAreaProgressDto,
  type HideoutProgressResponseDto,
  QuestStatus,
  type RequiredItemInventoryStackDto,
} from "../../types/api";
import { clampPercent } from "./progressUtils";

export interface RequiredItemsTabProps {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  inventoryStacks: readonly RequiredItemInventoryStackDto[];
  hideoutProgress: HideoutProgressResponseDto | null;
  locale: string;
  t: Translator;
}

type ItemsScope = "now" | "all" | "pinned";
type ItemsSource = "all" | "quests" | "hideout";
type ItemsTypeFilter = "all" | "items" | "currency";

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
  let questNeeded = 0;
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
    if (c.source === "quest") questNeeded += c.remainingNeeded;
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
    hasQuestSource: commitments.some((c) => c.source === "quest"),
    hasHideoutSource: commitments.some((c) => c.source === "hideout"),
    totalNeeded,
    firNeeded,
    nonFirNeeded,
    questNeeded,
    hideoutNeeded,
    isContended: questNeeded > 0 && hideoutNeeded > 0 && shortageTotal > 0,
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
  questIndex,
  statusMaps,
  inventoryStacks,
  hideoutProgress,
  locale,
  t,
}: RequiredItemsTabProps): JSX.Element {
  const state = useAppStore();
  const allocationPriority = state.allocationPriority;
  const includeRepeatables = state.includeRepeatablesInItems;
  const repeatableQuests = state.repeatableQuests;
  const pinnedQuestIds = state.pinnedQuestIds;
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
  const [selectedKey, setSelectedKey] = useState<string | null>(null);
  const [acceptedExpanded, setAcceptedExpanded] = useState(false);
  const [acceptedSearch, setAcceptedSearch] = useState("");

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
    if (sourceFilter === "quests" || !hideoutProgress) {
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
      buildItemAllocations(questIndex, statusMaps, inventoryStacks, scopedHideoutProgress, {
        priorityMode: allocationPriority,
        sourceFilter,
        nextHideoutStageOnly: false,
        includeRepeatables,
        repeatableQuests,
        pinnedOnly: scope === "pinned",
        pinnedQuestIds,
        pinnedHideoutTargets,
      }),
    [
      questIndex,
      statusMaps,
      inventoryStacks,
      scopedHideoutProgress,
      allocationPriority,
      sourceFilter,
      includeRepeatables,
      repeatableQuests,
      scope,
      pinnedQuestIds,
      pinnedHideoutTargets,
    ]
  );

  const fullAllocation = useMemo(
    () =>
      buildItemAllocations(questIndex, statusMaps, inventoryStacks, hideoutProgress, {
        priorityMode: allocationPriority,
        sourceFilter: "all",
        nextHideoutStageOnly: false,
        includeRepeatables: true,
        repeatableQuests,
        pinnedOnly: false,
      }),
    [questIndex, statusMaps, inventoryStacks, hideoutProgress, allocationPriority, repeatableQuests]
  );

  const pinnedCraftSummaries = useMemo(
    () => buildPinnedCraftSummaries(pinnedCraftIds, hideoutProgress, questIndex, statusMaps),
    [pinnedCraftIds, hideoutProgress, questIndex, statusMaps]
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
          (c.questId !== null &&
            pinnedQuestIds.has(c.questId) &&
            c.questStatus !== QuestStatus.Success)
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
    if (sourceFilter !== "quests" && pinnedCraftSummaries.length > 0) {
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
            questId: null,
            questTitle: `${craft.areaName}: ${craft.title}`,
            traderId: null,
            traderName: t("progress.craftSourceTag"),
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
            questStatus: null,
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
    pinnedQuestIds,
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

  const surplusGroupKeys = useMemo(() => {
    if (!surplusOnly) return null;
    const keys = new Set<string>();
    for (const group of scopedGroups) {
      const verdict = evaluateGroupKeepVerdict(group, fullAllocation, inventoryStacks);
      if (
        verdict.surplusTotal > 0 ||
        (verdict.verdict === "safe_to_sell" && verdict.inStashTotal > 0)
      ) {
        keys.add(group.key);
      }
    }
    return keys;
  }, [surplusOnly, scopedGroups, fullAllocation, inventoryStacks]);

  const filteredGroups = useMemo(() => {
    const q = search.trim().toLowerCase();
    return scopedGroups.filter((g) => {
      if (typeFilter === "items" && g.isCurrency) return false;
      if (typeFilter === "currency" && !g.isCurrency) return false;
      if (firOnly && !g.hasFirRequirement) return false;
      if (shortageOnly && g.shortageTotal <= 0) return false;
      if (surplusOnly && surplusGroupKeys && !surplusGroupKeys.has(g.key)) return false;
      if (sharedOnly && sourceFilter === "all" && !g.isContended) return false;
      if (q) {
        const matchTitle = g.title.toLowerCase().includes(q);
        const matchLabels = g.targetItemLabels.some((l) => l.toLowerCase().includes(q));
        const matchCommit = g.commitments.some((c) => c.questTitle.toLowerCase().includes(q));
        if (!matchTitle && !matchLabels && !matchCommit) return false;
      }
      return true;
    });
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
  ]);

  useEffect(() => {
    if (selectedKey && filteredGroups.some((g) => g.key === selectedKey)) {
      return;
    }
    setSelectedKey(filteredGroups[0]?.key ?? null);
  }, [filteredGroups, selectedKey]);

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
      questIndex,
      statusMaps
    );
  }, [activeGroup, hideoutProgress, questIndex, statusMaps]);

  const traderOffers = useMemo(() => {
    if (!activeGroup || activeGroup.targetItemTpls.length === 0) return [];
    return evaluateTraderOffersForTpls(activeGroup.targetItemTpls, {
      traderOffers: state.meta?.traderOffers,
      questIndex,
      statusMaps,
      traderStatusById: state.traderStatusById,
      inventoryStacks,
      localeCode: locale,
    });
  }, [
    activeGroup,
    state.meta?.traderOffers,
    questIndex,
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
        return t("progress.tierActive");
      case "available":
        return t("progress.tierAvailable");
      case "locked":
        return t("progress.tierLocked");
      case "hideout":
        return t("progress.tierHideout");
    }
  };

  return (
    <div class="nqt-items-tab">
      <div class="nqt-filter-bar nqt-items-toolbar-stack">
        {/* Row 1: Search, Scope, Source, Allocation Priority & Reset */}
        <div class="nqt-items-toolbar-row">
          <input
            type="search"
            class="nqt-input"
            placeholder={t("progress.itemsSearchPlaceholder")}
            value={search}
            onInput={(e) => setSearch(e.currentTarget.value)}
          />

          <div class="nqt-segmented" role="group" aria-label={t("progress.scopeNow")}>
            <button
              type="button"
              class={`nqt-seg-btn ${scope === "now" ? "is-active" : ""}`}
              aria-pressed={scope === "now"}
              onClick={() => setScope("now")}
            >
              {t("progress.scopeNow")}
            </button>
            <button
              type="button"
              class={`nqt-seg-btn ${scope === "all" ? "is-active" : ""}`}
              aria-pressed={scope === "all"}
              onClick={() => setScope("all")}
            >
              {t("progress.scopeAll")}
            </button>
            <button
              type="button"
              class={`nqt-seg-btn ${scope === "pinned" ? "is-active" : ""}`}
              aria-pressed={scope === "pinned"}
              onClick={() => setScope("pinned")}
            >
              {t("progress.scopePinned")}
            </button>
          </div>

          <div class="nqt-segmented" role="group" aria-label={t("progress.sourceAll")}>
            <button
              type="button"
              class={`nqt-seg-btn ${sourceFilter === "all" ? "is-active" : ""}`}
              aria-pressed={sourceFilter === "all"}
              onClick={() => handleSourceChange("all")}
            >
              {t("progress.sourceAll")}
            </button>
            <button
              type="button"
              class={`nqt-seg-btn ${sourceFilter === "quests" ? "is-active" : ""}`}
              aria-pressed={sourceFilter === "quests"}
              onClick={() => handleSourceChange("quests")}
            >
              {t("progress.sourceQuestsShort")}
            </button>
            <button
              type="button"
              class={`nqt-seg-btn ${sourceFilter === "hideout" ? "is-active" : ""}`}
              aria-pressed={sourceFilter === "hideout"}
              onClick={() => handleSourceChange("hideout")}
            >
              {t("progress.sourceHideoutShort")}
            </button>
          </div>

          <div class="nqt-segmented" role="group" aria-label={t("progress.priorityQuestsFirst")}>
            <button
              type="button"
              class={`nqt-seg-btn ${allocationPriority === "quests_first" ? "is-active" : ""}`}
              aria-pressed={allocationPriority === "quests_first"}
              onClick={() => appStore.setAllocationPriority("quests_first")}
            >
              {t("progress.priorityQuestsFirst")}
            </button>
            <button
              type="button"
              class={`nqt-seg-btn ${allocationPriority === "hideout_first" ? "is-active" : ""}`}
              aria-pressed={allocationPriority === "hideout_first"}
              onClick={() => appStore.setAllocationPriority("hideout_first")}
            >
              {t("progress.priorityHideoutFirst")}
            </button>
          </div>

          {hasFilterOverrides && (
            <button type="button" class="nqt-btn nqt-btn-xs" onClick={resetFilters}>
              {t("progress.resetFilters")}
            </button>
          )}
        </div>

        {/* Row 2: Type & Flags */}
        <div class="nqt-items-toolbar-row">
          <div class="nqt-segmented" role="group" aria-label={t("progress.colType")}>
            <button
              type="button"
              class={`nqt-seg-btn ${typeFilter === "all" ? "is-active" : ""}`}
              aria-pressed={typeFilter === "all"}
              onClick={() => setTypeFilter("all")}
            >
              {t("progress.itemsFilterAll", { count: scopedTypeCounts.all })}
            </button>
            <button
              type="button"
              class={`nqt-seg-btn ${typeFilter === "items" ? "is-active" : ""}`}
              aria-pressed={typeFilter === "items"}
              onClick={() => setTypeFilter("items")}
            >
              {t("progress.itemsFilterItems", { count: scopedTypeCounts.items })}
            </button>
            <button
              type="button"
              class={`nqt-seg-btn ${typeFilter === "currency" ? "is-active" : ""}`}
              aria-pressed={typeFilter === "currency"}
              onClick={() => setTypeFilter("currency")}
            >
              {t("progress.itemsFilterCurrency", { count: scopedTypeCounts.currency })}
            </button>
          </div>

          <div class="nqt-filter-toggles">
            <label class="nqt-toggle-chip" title={t("tooltip.fir")}>
              <input
                type="checkbox"
                checked={firOnly}
                onChange={(e) => setFirOnly(e.currentTarget.checked)}
              />
              <span>{t("progress.firOnly")}</span>
            </label>
            <label class="nqt-toggle-chip">
              <input
                type="checkbox"
                checked={shortageOnly}
                onChange={(e) => {
                  const checked = e.currentTarget.checked;
                  setShortageOnly(checked);
                  if (checked) setSurplusOnly(false);
                }}
              />
              <span>{t("progress.shortageOnly")}</span>
            </label>
            <label class="nqt-toggle-chip">
              <input
                type="checkbox"
                checked={surplusOnly}
                onChange={(e) => {
                  const checked = e.currentTarget.checked;
                  setSurplusOnly(checked);
                  if (checked) setShortageOnly(false);
                }}
              />
              <span>{t("progress.surplusOnly")}</span>
            </label>
            <label
              class={`nqt-toggle-chip ${sourceFilter !== "all" ? "is-disabled" : ""}`}
              title={t("progress.sharedTooltip")}
            >
              <input
                type="checkbox"
                checked={sharedOnly}
                disabled={sourceFilter !== "all"}
                onChange={(e) => setSharedOnly(e.currentTarget.checked)}
              />
              <span>{t("progress.sharedOnly")}</span>
            </label>
            <label class={`nqt-toggle-chip ${sourceFilter === "hideout" ? "is-disabled" : ""}`}>
              <input
                type="checkbox"
                checked={includeRepeatables}
                disabled={sourceFilter === "hideout"}
                onChange={(e) => appStore.setIncludeRepeatablesInItems(e.currentTarget.checked)}
              />
              <span>{t("progress.includeRepeatables")}</span>
            </label>
            {isNonFirHideoutPolicy && (
              <span class="nqt-hideout-policy-pill is-non-fir">
                {t("progress.nonFirHideoutPill")}
              </span>
            )}
          </div>
        </div>
      </div>

      <div class="nqt-split-shell nqt-items-split">
        <div class="nqt-list-pane nqt-items-list-pane">
          <div class="nqt-quest-list-scroll">
            {filteredGroups.length === 0 ? (
              <div class="nqt-empty-state">
                <strong>{t("progress.noItemsMatch")}</strong>
                <p>{surplusOnly ? t("progress.surplusEmptyHint") : t("progress.noItemsHint")}</p>
                {hasFilterOverrides && (
                  <button type="button" class="nqt-btn nqt-btn-xs" onClick={resetFilters}>
                    {t("progress.resetFilters")}
                  </button>
                )}
              </div>
            ) : (
              filteredGroups.map((group) => {
                const coveredPct = clampPercent(group.allocatedTotal, group.totalNeeded, 100);
                const active = group.key === activeGroup?.key;

                return (
                  <button
                    key={group.key}
                    type="button"
                    class={`nqt-item-row ${active ? "is-active" : ""} ${group.shortageTotal === 0 ? "is-covered" : ""}`}
                    onClick={() => setSelectedKey(group.key)}
                  >
                    <div class="nqt-quest-row-top">
                      <span class="nqt-quest-row-title">{group.title}</span>
                      <div class="nqt-tag-row">
                        {isHandInReadyGroup(group) && (
                          <span class="nqt-tag nqt-tag-handin is-compact">
                            {t("handIn.readyLabel")}
                          </span>
                        )}
                        {group.isContended && (
                          <span class="nqt-contended-badge" title={t("progress.sharedTooltip")}>
                            {t("progress.sharedBadge")}
                          </span>
                        )}
                        {group.hasFirRequirement && (
                          <span class="nqt-fir-badge" title={t("tooltip.fir")}>
                            {t("common.fir")}
                          </span>
                        )}
                        {group.shortageTotal > 0 ? (
                          <span class="nqt-shortage-badge nqt-mono">
                            -{formatNumber(group.shortageTotal, locale)}
                          </span>
                        ) : (
                          <span class="nqt-covered-badge">{t("progress.ready")}</span>
                        )}
                      </div>
                    </div>
                    <div class="nqt-item-row-metrics nqt-mono">
                      <span>
                        {t("progress.needCount", {
                          count: formatNumber(group.totalNeeded, locale),
                        })}
                      </span>
                      <span>
                        {t("progress.stashCount", {
                          count: formatNumber(group.inStashTotal, locale),
                        })}
                        {group.inStashFir > 0
                          ? t("progress.stashFirSuffix", {
                              count: formatNumber(group.inStashFir, locale),
                            })
                          : ""}
                      </span>
                    </div>
                    {group.isContended && (
                      <div class="nqt-contended-split nqt-mono">
                        {t("progress.contendedSplit", {
                          quest: formatNumber(group.questNeeded, locale),
                          hideout: formatNumber(group.hideoutNeeded, locale),
                          stash: formatNumber(group.inStashFir, locale),
                        })}
                      </div>
                    )}
                    <div class="nqt-progress-track is-thin">
                      <div
                        class={`nqt-progress-fill ${group.shortageTotal === 0 ? "is-complete" : ""}`}
                        style={{ width: `${coveredPct}%` }}
                      />
                    </div>
                  </button>
                );
              })
            )}
          </div>
        </div>

        <div class="nqt-detail-pane">
          {!activeGroup ? (
            <div class="nqt-empty-state">
              <strong>{t("progress.selectItem")}</strong>
            </div>
          ) : (
            <div class="nqt-detail-pane-scroll">
              <div class="nqt-item-detail-head">
                <div>
                  <h3 class="nqt-detail-title">{activeGroup.title}</h3>
                  {activeGroup.isContended && (
                    <p class="nqt-warn-text nqt-text-sm nqt-mono">
                      {t("progress.contendedSplit", {
                        quest: formatNumber(activeGroup.questNeeded, locale),
                        hideout: formatNumber(activeGroup.hideoutNeeded, locale),
                        stash: formatNumber(activeGroup.inStashFir, locale),
                      })}
                    </p>
                  )}
                </div>
                <div class="nqt-tag-row">
                  {isHandInReadyGroup(activeGroup) && (
                    <span class="nqt-tag nqt-tag-handin">{t("handIn.readyLabel")}</span>
                  )}
                  {activeGroup.isContended && (
                    <span class="nqt-contended-badge" title={t("progress.sharedTooltip")}>
                      {t("progress.sharedBadge")}
                    </span>
                  )}
                  {activeGroup.hasFirRequirement && (
                    <span class="nqt-fir-badge" title={t("tooltip.fir")}>
                      {t("common.fir")}
                    </span>
                  )}
                  {activeGroup.qualifiers.dogtagLevel ? (
                    <span class="nqt-tag">
                      {t("progress.dogtagLv", { level: activeGroup.qualifiers.dogtagLevel })}
                    </span>
                  ) : null}
                  {activeGroup.qualifiers.isEncoded && (
                    <span class="nqt-tag">{t("common.encoded")}</span>
                  )}
                </div>
              </div>

              {acceptedItemsSummary && (
                <div class="nqt-accepted-items-box">
                  <div class="nqt-accepted-items-head">
                    <span class="nqt-section-heading nqt-accepted-items-title">
                      {t("progress.acceptedItemsHeading", {
                        total: formatNumber(acceptedItemsSummary.totalCount, locale),
                        owned: formatNumber(acceptedItemsSummary.totalOwnedUnits, locale),
                      })}
                    </span>
                    {acceptedItemsSummary.totalCount > acceptedItemsSummary.defaultLimit && (
                      <button
                        type="button"
                        class="nqt-btn nqt-btn-xs"
                        onClick={() => setAcceptedExpanded((v) => !v)}
                      >
                        {acceptedExpanded
                          ? t("progress.acceptedShowFewer")
                          : t("progress.acceptedShowAll", {
                              count: formatNumber(acceptedItemsSummary.totalCount, locale),
                            })}
                      </button>
                    )}
                  </div>

                  {acceptedExpanded && acceptedItemsSummary.totalCount > 16 && (
                    <input
                      type="search"
                      class="nqt-input nqt-accepted-search"
                      placeholder={t("progress.acceptedSearchPlaceholder")}
                      value={acceptedSearch}
                      onInput={(e) => setAcceptedSearch(e.currentTarget.value)}
                    />
                  )}

                  <div class="nqt-accepted-chips">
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
                          class={`nqt-accepted-chip ${entry.owned > 0 ? "is-owned" : ""}`}
                        >
                          <span>{entry.label}</span>
                          {entry.owned > 0 && (
                            <span class="nqt-accepted-owned-badge nqt-mono">
                              ×{formatNumber(entry.owned, locale)}
                            </span>
                          )}
                          {entry.equipped > 0 && (
                            <span class="nqt-equipped-pill nqt-mono">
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

              <div class="nqt-item-stats-grid">
                <div class="nqt-kpi-mini">
                  <span>{t("progress.totalNeeded")}</span>
                  <strong class="nqt-mono">{formatNumber(activeGroup.totalNeeded, locale)}</strong>
                </div>
                <div class="nqt-kpi-mini">
                  <span>{t("progress.inStashFirTotal")}</span>
                  <strong class="nqt-mono">
                    {formatNumber(activeGroup.inStashFir, locale)} /{" "}
                    {formatNumber(activeGroup.inStashTotal, locale)}
                  </strong>
                  {activeGroup.equippedTotal > 0 && (
                    <span class="nqt-equipped-pill nqt-mono">
                      {t("item.equippedOnPmc", {
                        count: formatNumber(activeGroup.equippedTotal, locale),
                      })}
                    </span>
                  )}
                </div>
                <div class="nqt-kpi-mini">
                  <span>{t("progress.allocated")}</span>
                  <strong class="nqt-mono nqt-ok-text">
                    {formatNumber(activeGroup.allocatedTotal, locale)}
                  </strong>
                </div>
                <div class="nqt-kpi-mini">
                  <span>{t("progress.shortage")}</span>
                  <strong
                    class={`nqt-mono ${activeGroup.shortageTotal > 0 ? "nqt-warn-text" : "nqt-ok-text"}`}
                  >
                    {formatNumber(activeGroup.shortageTotal, locale)}
                  </strong>
                </div>
              </div>

              {(keepVerdict || craftSuggestions.length > 0 || traderOffers.length > 0) && (
                <div class="nqt-item-intel-row">
                  {keepVerdict && (
                    <div
                      class={`nqt-verdict-banner is-${keepVerdict.verdict === "safe_to_sell" ? "sell" : keepVerdict.verdict}`}
                    >
                      <div class="nqt-verdict-head">
                        <span class="nqt-verdict-kicker">{t("verdict.heading")}</span>
                        <strong class="nqt-verdict-title">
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
                          <span class="nqt-equipped-pill nqt-mono">
                            {t("item.equippedOnPmc", {
                              count: formatNumber(keepVerdict.equippedTotal, locale),
                            })}
                          </span>
                        )}
                      </div>
                      <div class="nqt-verdict-meta nqt-mono">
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
                          <span class="nqt-verdict-protected-note">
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
                      </div>
                    </div>
                  )}

                  {(craftSuggestions.length > 0 || traderOffers.length > 0) && (
                    <div class="nqt-item-craft-slot nqt-item-source-slot">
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

              <h4 class="nqt-section-heading">
                {allocationPriority === "hideout_first"
                  ? t("progress.allocationBreakdownHideout")
                  : t("progress.allocationBreakdown")}
              </h4>
              <div class="nqt-table-wrap">
                <table class="nqt-table">
                  <thead>
                    <tr>
                      <th>{t("progress.colPriority")}</th>
                      <th>{t("progress.colRequirement")}</th>
                      <th>{t("progress.colSource")}</th>
                      <th>{t("progress.colFir")}</th>
                      <th>{t("progress.colNeeded")}</th>
                      <th>{t("progress.colCovered")}</th>
                      <th>{t("progress.colShortage")}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {activeGroup.commitments.map((c) => {
                      const commitmentQuestId = c.questId;
                      return (
                        <tr key={c.id}>
                          <td>
                            <span class={`nqt-tier-pill is-${c.tier}`}>{tierLabel(c.tier)}</span>
                          </td>
                          <td>
                            {commitmentQuestId && !c.isRepeatable ? (
                              <button
                                type="button"
                                class="nqt-link-btn"
                                onClick={() => appStore.openQuestDrawer(commitmentQuestId)}
                              >
                                {c.questTitle}
                              </button>
                            ) : (
                              <span>{c.questTitle}</span>
                            )}
                          </td>
                          <td>{c.source === "hideout" ? c.traderName : c.traderName}</td>
                          <td>
                            {c.foundInRaid ? (
                              <span class="nqt-fir-badge" title={t("tooltip.fir")}>
                                {t("common.fir")}
                              </span>
                            ) : (
                              "—"
                            )}
                          </td>
                          <td class="nqt-mono">{formatNumber(c.remainingNeeded, locale)}</td>
                          <td class="nqt-mono nqt-ok-text">
                            {formatNumber(c.allocatedFromStash, locale)}
                          </td>
                          <td
                            class={`nqt-mono ${c.shortage > 0 ? "nqt-warn-text" : "nqt-text-muted"}`}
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
