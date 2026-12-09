import type { JSX } from "preact";
import { useEffect, useMemo, useState } from "preact/hooks";
import { CraftSuggestionsBadge } from "../../components/CraftSuggestionsBadge";
import { evaluateItemKeepVerdict, findCraftSuggestionsForItem } from "../../domain/hideoutIntel";
import {
  type AllocationSourceTier,
  buildItemAllocations,
  type ItemAllocationGroup,
  isHandInObjectiveType,
} from "../../domain/itemAllocation";
import type { BuiltQuestIndex, LiveStatusMaps } from "../../domain/questIndex";
import { formatNumber, type Translator } from "../../i18n";
import { appStore, useAppStore } from "../../state/store";
import type { HideoutProgressResponseDto, RequiredItemInventoryStackDto } from "../../types/api";
import { clampPercent } from "./progressUtils";

export interface RequiredItemsTabProps {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  inventoryStacks: readonly RequiredItemInventoryStackDto[];
  hideoutProgress: HideoutProgressResponseDto | null;
  locale: string;
  t: Translator;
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

  const [search, setSearch] = useState("");
  const [kindFilter, setKindFilter] = useState<"all" | "items" | "currency">("all");
  const [sourceFilter, setSourceFilter] = useState<"all" | "quests" | "hideout">("all");
  const [nextHideoutStageOnly, setNextHideoutStageOnly] = useState(false);
  const [activeOnly, setActiveOnly] = useState(false);
  const [remainingOnly, setRemainingOnly] = useState(true);
  const [kappaOnly, setKappaOnly] = useState(false);
  const [firOnly, setFirOnly] = useState(false);
  const [shortageOnly, setShortageOnly] = useState(false);
  const [contendedOnly, setContendedOnly] = useState(false);
  const [pinnedOnly, setPinnedOnly] = useState(false);
  const [selectedKey, setSelectedKey] = useState<string | null>(null);

  const includeHideout = sourceFilter !== "quests";

  const allocation = useMemo(
    () =>
      buildItemAllocations(
        questIndex,
        statusMaps,
        inventoryStacks,
        includeHideout ? hideoutProgress : null,
        {
          priorityMode: allocationPriority,
          sourceFilter,
          nextHideoutStageOnly,
          includeRepeatables,
          repeatableQuests,
          pinnedOnly,
          pinnedQuestIds,
          pinnedHideoutTargets,
        }
      ),
    [
      questIndex,
      statusMaps,
      inventoryStacks,
      hideoutProgress,
      includeHideout,
      allocationPriority,
      sourceFilter,
      nextHideoutStageOnly,
      includeRepeatables,
      repeatableQuests,
      pinnedOnly,
      pinnedQuestIds,
      pinnedHideoutTargets,
    ]
  );

  const isAllocationUnfiltered =
    sourceFilter === "all" && !nextHideoutStageOnly && !pinnedOnly && includeRepeatables;

  const fullAllocation = useMemo(() => {
    if (isAllocationUnfiltered) {
      return allocation;
    }
    return buildItemAllocations(questIndex, statusMaps, inventoryStacks, hideoutProgress, {
      priorityMode: allocationPriority,
      sourceFilter: "all",
      nextHideoutStageOnly: false,
      includeRepeatables: true,
      repeatableQuests,
      pinnedOnly: false,
    });
  }, [
    isAllocationUnfiltered,
    allocation,
    questIndex,
    statusMaps,
    inventoryStacks,
    hideoutProgress,
    allocationPriority,
    repeatableQuests,
  ]);

  const filteredGroups = useMemo(() => {
    const q = search.trim().toLowerCase();
    return allocation.groups.filter((g) => {
      if (kindFilter === "items" && g.isCurrency) return false;
      if (kindFilter === "currency" && !g.isCurrency) return false;
      if (activeOnly && !g.hasActiveRequirement) return false;
      if (remainingOnly && g.totalNeeded <= 0) return false;
      if (kappaOnly && !g.hasKappaRequirement) return false;
      if (firOnly && !g.hasFirRequirement) return false;
      if (shortageOnly && g.shortageTotal <= 0) return false;
      if (contendedOnly && !g.isContended) return false;
      if (q) {
        const matchTitle = g.title.toLowerCase().includes(q);
        const matchLabels = g.targetItemLabels.some((l) => l.toLowerCase().includes(q));
        const matchCommit = g.commitments.some((c) => c.questTitle.toLowerCase().includes(q));
        if (!matchTitle && !matchLabels && !matchCommit) return false;
      }
      return true;
    });
  }, [
    allocation.groups,
    search,
    kindFilter,
    activeOnly,
    remainingOnly,
    kappaOnly,
    firOnly,
    shortageOnly,
    contendedOnly,
  ]);

  useEffect(() => {
    if (selectedKey && filteredGroups.some((g) => g.key === selectedKey)) {
      return;
    }
    setSelectedKey(filteredGroups[0]?.key ?? null);
  }, [filteredGroups, selectedKey]);

  const activeGroup: ItemAllocationGroup | null =
    filteredGroups.find((g) => g.key === selectedKey) ?? filteredGroups[0] ?? null;

  const activePrimaryTpl = activeGroup?.targetItemTpls[0] ?? "";

  const keepVerdict = useMemo(() => {
    if (!activePrimaryTpl) return null;
    return evaluateItemKeepVerdict(activePrimaryTpl, fullAllocation, inventoryStacks);
  }, [activePrimaryTpl, fullAllocation, inventoryStacks]);

  const craftSuggestions = useMemo(() => {
    if (!activePrimaryTpl) return [];
    return findCraftSuggestionsForItem(activePrimaryTpl, hideoutProgress, questIndex, statusMaps);
  }, [activePrimaryTpl, hideoutProgress, questIndex, statusMaps]);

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
      <div class="nqt-filter-bar nqt-items-toolbar">
        <input
          type="search"
          class="nqt-input"
          placeholder={t("progress.itemsSearchPlaceholder")}
          value={search}
          onInput={(e) => setSearch(e.currentTarget.value)}
        />
        <div class="nqt-segmented">
          <button
            type="button"
            class={`nqt-seg-btn ${kindFilter === "all" ? "is-active" : ""}`}
            onClick={() => setKindFilter("all")}
          >
            {t("progress.itemsFilterAll", { count: allocation.groups.length })}
          </button>
          <button
            type="button"
            class={`nqt-seg-btn ${kindFilter === "items" ? "is-active" : ""}`}
            onClick={() => setKindFilter("items")}
          >
            {t("progress.itemsFilterItems", { count: allocation.itemGroups.length })}
          </button>
          <button
            type="button"
            class={`nqt-seg-btn ${kindFilter === "currency" ? "is-active" : ""}`}
            onClick={() => setKindFilter("currency")}
          >
            {t("progress.itemsFilterCurrency", { count: allocation.currencyGroups.length })}
          </button>
        </div>

        <div class="nqt-segmented">
          <button
            type="button"
            class={`nqt-seg-btn ${sourceFilter === "all" ? "is-active" : ""}`}
            onClick={() => setSourceFilter("all")}
          >
            {t("progress.sourceAll")}
          </button>
          <button
            type="button"
            class={`nqt-seg-btn ${sourceFilter === "quests" ? "is-active" : ""}`}
            onClick={() => setSourceFilter("quests")}
          >
            {t("progress.sourceQuests")}
          </button>
          <button
            type="button"
            class={`nqt-seg-btn ${sourceFilter === "hideout" ? "is-active" : ""}`}
            onClick={() => setSourceFilter("hideout")}
          >
            {t("progress.sourceHideout")}
          </button>
        </div>

        <div class="nqt-segmented">
          <button
            type="button"
            class={`nqt-seg-btn ${allocationPriority === "quests_first" ? "is-active" : ""}`}
            onClick={() => appStore.setAllocationPriority("quests_first")}
          >
            {t("progress.priorityQuestsFirst")}
          </button>
          <button
            type="button"
            class={`nqt-seg-btn ${allocationPriority === "hideout_first" ? "is-active" : ""}`}
            onClick={() => appStore.setAllocationPriority("hideout_first")}
          >
            {t("progress.priorityHideoutFirst")}
          </button>
        </div>

        <div class="nqt-filter-toggles">
          <label class="nqt-toggle-chip">
            <input
              type="checkbox"
              checked={includeRepeatables}
              onChange={(e) => appStore.setIncludeRepeatablesInItems(e.currentTarget.checked)}
            />
            <span>{t("progress.includeRepeatables")}</span>
          </label>
          <label class="nqt-toggle-chip">
            <input
              type="checkbox"
              checked={contendedOnly}
              onChange={(e) => setContendedOnly(e.currentTarget.checked)}
            />
            <span>{t("progress.contendedOnly")}</span>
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
              checked={activeOnly}
              onChange={(e) => setActiveOnly(e.currentTarget.checked)}
            />
            <span>{t("progress.activeOnly")}</span>
          </label>
          <label class="nqt-toggle-chip">
            <input
              type="checkbox"
              checked={remainingOnly}
              onChange={(e) => setRemainingOnly(e.currentTarget.checked)}
            />
            <span>{t("progress.remainingOnly")}</span>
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
              checked={firOnly}
              onChange={(e) => setFirOnly(e.currentTarget.checked)}
            />
            <span>{t("progress.firOnly")}</span>
          </label>
          <label class="nqt-toggle-chip">
            <input
              type="checkbox"
              checked={includeHideout}
              onChange={(e) => setSourceFilter(e.currentTarget.checked ? "all" : "quests")}
            />
            <span>{t("progress.hideout")}</span>
          </label>
          <label class="nqt-toggle-chip">
            <input
              type="checkbox"
              checked={nextHideoutStageOnly}
              onChange={(e) => setNextHideoutStageOnly(e.currentTarget.checked)}
            />
            <span>{t("progress.nextStageOnly")}</span>
          </label>
          <label class="nqt-toggle-chip">
            <input
              type="checkbox"
              checked={shortageOnly}
              onChange={(e) => setShortageOnly(e.currentTarget.checked)}
            />
            <span>{t("progress.shortageOnly")}</span>
          </label>
          {isNonFirHideoutPolicy && (
            <span class="nqt-hideout-policy-pill is-non-fir">
              {t("progress.nonFirHideoutPill")}
            </span>
          )}
        </div>
      </div>

      <div class="nqt-split-shell nqt-items-split">
        <div class="nqt-list-pane nqt-items-list-pane">
          <div class="nqt-quest-list-scroll">
            {filteredGroups.length === 0 ? (
              <div class="nqt-empty-state">
                <strong>{t("progress.noItemsMatch")}</strong>
                <p>{t("progress.noItemsHint")}</p>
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
                          <span class="nqt-contended-badge">{t("progress.contendedBadge")}</span>
                        )}
                        {group.hasFirRequirement && (
                          <span class="nqt-fir-badge">{t("common.fir")}</span>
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
                  {activeGroup.targetItemLabels.length > 1 && (
                    <p class="nqt-text-muted nqt-text-sm">
                      {t("progress.acceptedLabels", {
                        labels: activeGroup.targetItemLabels.join(" / "),
                      })}
                    </p>
                  )}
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
                    <span class="nqt-contended-badge">{t("progress.contendedBadge")}</span>
                  )}
                  {activeGroup.hasFirRequirement && (
                    <span class="nqt-fir-badge">{t("common.fir")}</span>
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

              {(keepVerdict || craftSuggestions.length > 0) && (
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

                  {craftSuggestions.length > 0 && (
                    <div class="nqt-item-craft-slot">
                      <CraftSuggestionsBadge suggestions={craftSuggestions} />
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
                          <td>{c.source === "hideout" ? t("progress.hideout") : c.traderName}</td>
                          <td>
                            {c.foundInRaid ? (
                              <span class="nqt-fir-badge">{t("common.fir")}</span>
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
