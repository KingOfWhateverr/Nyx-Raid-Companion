import type { JSX } from "preact";
import { useEffect, useMemo, useState } from "preact/hooks";
import { QuestStatusBadge } from "../components/StatusViews";
import { TraderAvatar } from "../components/TraderBadge";
import {
  buildItemAllocations,
  type AllocationSourceTier,
  type ItemAllocationGroup,
} from "../domain/itemAllocation";
import {
  extractGunsmithQuests,
  getQuestDisplayTitle,
  getQuestStatus,
  isQuestActiveStatus,
  type BuiltQuestIndex,
  type LiveStatusMaps,
} from "../domain/questIndex";
import { formatNumber, type Translator } from "../i18n";
import { useTranslation } from "../i18n/useTranslation";
import type { ProgressTab } from "../state/router";
import { appStore } from "../state/store";
import type {
  HideoutProgressResponseDto,
  QuestNumericComparisonDto,
  QuestStatusTraderInfoDto,
  QuestWeaponAssemblyRequirementDto,
  RequiredItemInventoryStackDto,
  SkillProgressGroupDto,
} from "../types/api";
import { ObjectiveProgressState, QuestStatus } from "../types/api";

interface ProgressViewProps {
  tab: ProgressTab;
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  traderStatusById: Map<string, QuestStatusTraderInfoDto>;
  inventoryStacks: readonly RequiredItemInventoryStackDto[];
  hideoutProgress: HideoutProgressResponseDto | null;
  skillGroups: readonly SkillProgressGroupDto[];
}

export function ProgressView({
  tab,
  questIndex,
  statusMaps,
  traderStatusById,
  inventoryStacks,
  hideoutProgress,
  skillGroups,
}: ProgressViewProps): JSX.Element {
  const { locale, t } = useTranslation();

  const progressTabs: Array<{ id: ProgressTab; label: string }> = [
    { id: "overview", label: t("progress.tabOverview") },
    { id: "items", label: t("progress.tabItems") },
    { id: "gunsmith", label: t("progress.tabGunsmith") },
    { id: "hideout", label: t("progress.tabHideout") },
    { id: "skills", label: t("progress.tabSkills") },
  ];

  return (
    <div class="nqt-progress-view">
      <div class="nqt-subtabs" role="tablist" aria-label={t("progress.tabsAria")}>
        {progressTabs.map((item) => (
          <button
            key={item.id}
            type="button"
            role="tab"
            aria-selected={tab === item.id}
            class={`nqt-subtab ${tab === item.id ? "is-active" : ""}`}
            onClick={() => appStore.setProgressTab(item.id)}
          >
            {item.label}
          </button>
        ))}
      </div>

      <div class="nqt-progress-body">
        {tab === "overview" && (
          <OverviewKappaTab
            questIndex={questIndex}
            statusMaps={statusMaps}
            traderStatusById={traderStatusById}
            t={t}
          />
        )}
        {tab === "items" && (
          <ItemsAllocationTab
            questIndex={questIndex}
            statusMaps={statusMaps}
            inventoryStacks={inventoryStacks}
            hideoutProgress={hideoutProgress}
            locale={locale}
            t={t}
          />
        )}
        {tab === "gunsmith" && (
          <GunsmithTab
            questIndex={questIndex}
            statusMaps={statusMaps}
            t={t}
          />
        )}
        {tab === "hideout" && (
          <HideoutTab
            hideoutProgress={hideoutProgress}
            locale={locale}
            t={t}
          />
        )}
        {tab === "skills" && (
          <SkillsTab
            skillGroups={skillGroups}
            statusMaps={statusMaps}
            locale={locale}
            t={t}
          />
        )}
      </div>
    </div>
  );
}

// ---------------------------------------------------------------------------
// 1. Overview & Kappa
// ---------------------------------------------------------------------------

function OverviewKappaTab({
  questIndex,
  statusMaps,
  traderStatusById,
  t,
}: {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  traderStatusById: Map<string, QuestStatusTraderInfoDto>;
  t: Translator;
}): JSX.Element {
  const [kappaFilter, setKappaFilter] = useState<"remaining" | "all">("remaining");

  const summary = useMemo(() => {
    let total = 0;
    let complete = 0;
    let active = 0;
    let available = 0;
    let kappaTotal = 0;
    let kappaComplete = 0;

    const byTrader = new Map<
      string,
      { total: number; complete: number; active: number }
    >();
    for (const tr of questIndex.traders) {
      byTrader.set(tr.traderId, { total: 0, complete: 0, active: 0 });
    }

    for (const q of questIndex.allQuests) {
      total++;
      const status = getQuestStatus(q.questId, statusMaps);
      const isDone = status === QuestStatus.Success;
      if (isDone) complete++;
      else if (isQuestActiveStatus(status)) active++;
      else if (
        status === QuestStatus.AvailableForStart ||
        status === QuestStatus.AvailableAfter
      ) {
        available++;
      }

      if (questIndex.kappaRequiredIds.has(q.questId)) {
        kappaTotal++;
        if (isDone) kappaComplete++;
      }

      const tb = byTrader.get(q.traderId);
      if (tb) {
        tb.total++;
        if (isDone) tb.complete++;
        else if (isQuestActiveStatus(status)) tb.active++;
      }
    }

    return {
      total,
      complete,
      active,
      available,
      overallPct: total > 0 ? Math.round((complete / total) * 100) : 0,
      kappaTotal,
      kappaComplete,
      kappaPct: kappaTotal > 0 ? Math.round((kappaComplete / kappaTotal) * 100) : 0,
      byTrader,
    };
  }, [questIndex, statusMaps]);

  const collectorQuests = useMemo(() => {
    const list = questIndex.allQuests.filter((q) =>
      questIndex.kappaRequiredIds.has(q.questId)
    );
    if (kappaFilter === "remaining") {
      return list.filter(
        (q) => getQuestStatus(q.questId, statusMaps) !== QuestStatus.Success
      );
    }
    return list;
  }, [questIndex, statusMaps, kappaFilter]);

  return (
    <div class="nqt-overview-tab">
      {/* Top KPI Cards */}
      <div class="nqt-kpi-grid">
        <div class="nqt-kpi-card">
          <span class="nqt-kpi-label">{t("progress.overallCompletion")}</span>
          <strong class="nqt-kpi-value nqt-mono">
            {summary.complete} / {summary.total}{" "}
            <span class="nqt-text-muted">({summary.overallPct}%)</span>
          </strong>
          <div class="nqt-progress-track">
            <div
              class="nqt-progress-fill is-complete"
              style={{ width: `${summary.overallPct}%` }}
            />
          </div>
        </div>

        <div class="nqt-kpi-card">
          <span class="nqt-kpi-label">{t("progress.kappaChain")}</span>
          <strong class="nqt-kpi-value nqt-mono">
            {summary.kappaComplete} / {summary.kappaTotal}{" "}
            <span class="nqt-text-muted">({summary.kappaPct}%)</span>
          </strong>
          <div class="nqt-progress-track">
            <div
              class="nqt-progress-fill is-gold"
              style={{ width: `${summary.kappaPct}%` }}
            />
          </div>
        </div>

        <div class="nqt-kpi-card">
          <span class="nqt-kpi-label">{t("progress.activeAndAvailable")}</span>
          <strong class="nqt-kpi-value nqt-mono">
            <span class="nqt-ok-text">
              {t("progress.activeSummary", { count: summary.active })}
            </span>{" "}
            ·{" "}
            <span class="nqt-gold-text">
              {t("progress.availableSummary", { count: summary.available })}
            </span>
          </strong>
          {questIndex.questById.has(questIndex.collectorQuestId) && (
            <button
              type="button"
              class="nqt-btn nqt-btn-xs"
              onClick={() => appStore.focusQuestPath(questIndex.collectorQuestId)}
            >
              {t("progress.focusKappaPath")}
            </button>
          )}
        </div>
      </div>

      {/* Per-Trader Progress Grid */}
      <section class="nqt-section-block">
        <h3 class="nqt-section-heading">{t("progress.traderProgress")}</h3>
        <div class="nqt-trader-progress-grid">
          {questIndex.traders.map((trader) => {
            const color = questIndex.traderColorById.get(trader.traderId) ?? "#64748b";
            const stats = summary.byTrader.get(trader.traderId) ?? {
              total: 0,
              complete: 0,
              active: 0,
            };
            const pct =
              stats.total > 0 ? Math.round((stats.complete / stats.total) * 100) : 0;
            const info = traderStatusById.get(trader.traderId);

            return (
              <button
                key={trader.traderId}
                type="button"
                class="nqt-trader-prog-card"
                onClick={() =>
                  appStore.navigate({ view: "traders", trader: trader.traderId })
                }
              >
                <div class="nqt-trader-prog-head">
                  <TraderAvatar
                    traderId={trader.traderId}
                    name={trader.name}
                    avatarUrl={trader.avatarUrl}
                    color={color}
                    size={36}
                  />
                  <div class="nqt-trader-prog-title">
                    <strong>{trader.name}</strong>
                    <div class="nqt-mono nqt-text-xs nqt-text-muted">
                      {info
                        ? `${info.loyaltyLevel >= 4 ? t("progress.llMax") : `LL${info.loyaltyLevel}`} · ${t("progress.traderRep", { rep: info.standing.toFixed(2) })}`
                        : t("progress.traderStatusFallback")}
                    </div>
                  </div>
                  <span class="nqt-mono nqt-trader-prog-pct">{pct}%</span>
                </div>
                <div class="nqt-progress-track">
                  <div
                    class="nqt-progress-fill"
                    style={{ width: `${pct}%`, backgroundColor: color }}
                  />
                </div>
                <div class="nqt-trader-prog-foot nqt-mono">
                  <span>
                    {t("progress.completedRatio", {
                      complete: stats.complete,
                      total: stats.total,
                    })}
                  </span>
                  {info && !info.unlocked ? (
                    <span class="nqt-text-muted">{t("status.locked")}</span>
                  ) : stats.active > 0 ? (
                    <span class="nqt-count-active">
                      {t("traders.activeCount", { count: stats.active })}
                    </span>
                  ) : null}
                </div>
              </button>
            );
          })}
        </div>
      </section>

      {/* Collector Checklist */}
      <section class="nqt-section-block">
        <div class="nqt-section-bar">
          <h3>
            {kappaFilter === "remaining"
              ? t("progress.kappaRequiredQuestsRemaining", { count: collectorQuests.length })
              : t("progress.kappaRequiredQuests", { count: collectorQuests.length })}
          </h3>
          <div class="nqt-segmented">
            <button
              type="button"
              class={`nqt-seg-btn ${kappaFilter === "remaining" ? "is-active" : ""}`}
              onClick={() => setKappaFilter("remaining")}
            >
              {t("progress.remaining")}
            </button>
            <button
              type="button"
              class={`nqt-seg-btn ${kappaFilter === "all" ? "is-active" : ""}`}
              onClick={() => setKappaFilter("all")}
            >
              {t("tree.allWithCount", { count: summary.kappaTotal })}
            </button>
          </div>
        </div>

        {collectorQuests.length === 0 ? (
          <div class="nqt-empty-state">
            <strong>{t("progress.allKappaDone")}</strong>
          </div>
        ) : (
          <div class="nqt-kappa-grid">
            {collectorQuests.map((quest) => {
              const trader = questIndex.traderById.get(quest.traderId);
              const color = questIndex.traderColorById.get(quest.traderId) ?? "#64748b";
              const status = getQuestStatus(quest.questId, statusMaps);
              return (
                <button
                  key={quest.questId}
                  type="button"
                  class="nqt-kappa-card"
                  style={{ borderLeftColor: color }}
                  onClick={() => appStore.openQuestDrawer(quest.questId)}
                >
                  <div class="nqt-quest-row-top">
                    <span class="nqt-quest-row-title">{getQuestDisplayTitle(quest)}</span>
                    <QuestStatusBadge status={status} compact />
                  </div>
                  <div class="nqt-quest-row-meta">
                    <span style={{ color }}>{trader?.name ?? quest.traderId}</span>
                    {quest.minLevel !== null && (
                      <span class="nqt-mono nqt-text-muted">
                        {t("common.levelPlus", { level: quest.minLevel })}
                      </span>
                    )}
                  </div>
                </button>
              );
            })}
          </div>
        )}
      </section>
    </div>
  );
}

// ---------------------------------------------------------------------------
// 2. Items & Allocation
// ---------------------------------------------------------------------------

function ItemsAllocationTab({
  questIndex,
  statusMaps,
  inventoryStacks,
  hideoutProgress,
  locale,
  t,
}: {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  inventoryStacks: readonly RequiredItemInventoryStackDto[];
  hideoutProgress: HideoutProgressResponseDto | null;
  locale: string;
  t: Translator;
}): JSX.Element {
  const [search, setSearch] = useState("");
  const [kindFilter, setKindFilter] = useState<"all" | "items" | "currency">("all");
  const [activeOnly, setActiveOnly] = useState(false);
  const [remainingOnly, setRemainingOnly] = useState(true);
  const [kappaOnly, setKappaOnly] = useState(false);
  const [firOnly, setFirOnly] = useState(false);
  const [includeHideout, setIncludeHideout] = useState(true);
  const [shortageOnly, setShortageOnly] = useState(false);
  const [selectedKey, setSelectedKey] = useState<string | null>(null);

  const allocation = useMemo(
    () =>
      buildItemAllocations(
        questIndex,
        statusMaps,
        inventoryStacks,
        includeHideout ? hideoutProgress : null
      ),
    [questIndex, statusMaps, inventoryStacks, hideoutProgress, includeHideout]
  );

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
      if (q) {
        const matchTitle = g.title.toLowerCase().includes(q);
        const matchLabels = g.targetItemLabels.some((l) => l.toLowerCase().includes(q));
        const matchCommit = g.commitments.some((c) =>
          c.questTitle.toLowerCase().includes(q)
        );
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
  ]);

  useEffect(() => {
    if (selectedKey && filteredGroups.some((g) => g.key === selectedKey)) {
      return;
    }
    setSelectedKey(filteredGroups[0]?.key ?? null);
  }, [filteredGroups, selectedKey]);

  const activeGroup: ItemAllocationGroup | null =
    filteredGroups.find((g) => g.key === selectedKey) ?? filteredGroups[0] ?? null;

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
        <div class="nqt-filter-toggles">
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
              onChange={(e) => setIncludeHideout(e.currentTarget.checked)}
            />
            <span>{t("progress.hideout")}</span>
          </label>
          <label class="nqt-toggle-chip">
            <input
              type="checkbox"
              checked={shortageOnly}
              onChange={(e) => setShortageOnly(e.currentTarget.checked)}
            />
            <span>{t("progress.shortageOnly")}</span>
          </label>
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
                const coveredPct =
                  group.totalNeeded > 0
                    ? Math.min(100, Math.round((group.allocatedTotal / group.totalNeeded) * 100))
                    : 100;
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
                </div>
                <div class="nqt-tag-row">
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
                  <strong class="nqt-mono">
                    {formatNumber(activeGroup.totalNeeded, locale)}
                  </strong>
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

              <h4 class="nqt-section-heading">{t("progress.allocationBreakdown")}</h4>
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
                    {activeGroup.commitments.map((c) => (
                      <tr key={c.id}>
                        <td>
                          <span class={`nqt-tier-pill is-${c.tier}`}>
                            {tierLabel(c.tier)}
                          </span>
                        </td>
                        <td>
                          {c.questId ? (
                            <button
                              type="button"
                              class="nqt-link-btn"
                              onClick={() => appStore.openQuestDrawer(c.questId!)}
                            >
                              {c.questTitle}
                            </button>
                          ) : (
                            <span>{c.questTitle}</span>
                          )}
                        </td>
                        <td>
                          {c.source === "hideout" ? t("progress.hideout") : c.traderName}
                        </td>
                        <td>
                          {c.foundInRaid ? (
                            <span class="nqt-fir-badge">{t("common.fir")}</span>
                          ) : (
                            "—"
                          )}
                        </td>
                        <td class="nqt-mono">
                          {formatNumber(c.remainingNeeded, locale)}
                        </td>
                        <td class="nqt-mono nqt-ok-text">
                          {formatNumber(c.allocatedFromStash, locale)}
                        </td>
                        <td
                          class={`nqt-mono ${c.shortage > 0 ? "nqt-warn-text" : "nqt-text-muted"}`}
                        >
                          {formatNumber(c.shortage, locale)}
                        </td>
                      </tr>
                    ))}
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

// ---------------------------------------------------------------------------
// 3. Gunsmith
// ---------------------------------------------------------------------------

function formatComp(c: QuestNumericComparisonDto | null, unit = ""): string {
  if (!c || c.value <= 0) return "";
  return `${c.compareMethod} ${c.value}${unit}`;
}

function renderWeaponRows(
  spec: QuestWeaponAssemblyRequirementDto,
  t: Translator
): Array<[string, string]> {
  const rows: Array<[string, string]> = [];
  const weaponLabels =
    spec.targetItemLabels && spec.targetItemLabels.length > 0
      ? spec.targetItemLabels
      : spec.targetItemTpls;
  if (weaponLabels.length > 0) {
    rows.push([t("detail.specWeapon"), weaponLabels.join(` ${t("common.or")} `)]);
  }
  const add = (label: string, comp: QuestNumericComparisonDto | null, unit = "") => {
    const val = formatComp(comp, unit);
    if (val) rows.push([label, val]);
  };
  add(t("detail.specDurability"), spec.durability, "%");
  add(t("detail.specErgonomics"), spec.ergonomics);
  add(t("progress.recoilSum"), spec.recoil);
  add(t("progress.magCapacity"), spec.magazineCapacity, ` ${t("detail.unitRounds")}`);
  add(t("detail.specWeight"), spec.weight, ` ${t("detail.unitKg")}`);
  if (spec.width && spec.height && spec.width.value > 0 && spec.height.value > 0) {
    rows.push([
      t("progress.maxSize"),
      t("detail.unitCells", {
        op: spec.width.compareMethod,
        w: spec.width.value,
        h: spec.height.value,
      }),
    ]);
  }
  add(t("detail.specSightingRange"), spec.effectiveDistance, ` ${t("detail.unitMeters")}`);
  add(t("detail.specMuzzleVelocity"), spec.muzzleVelocity, ` ${t("detail.unitMps")}`);
  add(t("detail.specEmptyTactical"), spec.emptyTacticalSlot);
  const partLabels =
    spec.containsItemLabels && spec.containsItemLabels.length > 0
      ? spec.containsItemLabels
      : spec.containsItemTpls;
  if (partLabels.length > 0) {
    rows.push([t("detail.specRequiredParts"), partLabels.join(", ")]);
  }
  const catLabels =
    spec.requiredCategoryLabels && spec.requiredCategoryLabels.length > 0
      ? spec.requiredCategoryLabels
      : spec.requiredCategoryIds;
  if (catLabels.length > 0) {
    rows.push([t("detail.specRequiredCategories"), catLabels.join(", ")]);
  }
  return rows;
}

function GunsmithTab({
  questIndex,
  statusMaps,
  t,
}: {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  t: Translator;
}): JSX.Element {
  const gunsmithQuests = useMemo(
    () => extractGunsmithQuests(questIndex),
    [questIndex]
  );
  const [selectedId, setSelectedId] = useState<string | null>(null);

  useEffect(() => {
    if (selectedId && gunsmithQuests.some((e) => e.quest.questId === selectedId)) {
      return;
    }
    const firstActive =
      gunsmithQuests.find((e) =>
        isQuestActiveStatus(getQuestStatus(e.quest.questId, statusMaps))
      ) ?? gunsmithQuests[0];
    setSelectedId(firstActive?.quest.questId ?? null);
  }, [gunsmithQuests, selectedId, statusMaps]);

  const activeEntry =
    gunsmithQuests.find((e) => e.quest.questId === selectedId) ?? gunsmithQuests[0] ?? null;

  if (gunsmithQuests.length === 0) {
    return (
      <div class="nqt-empty-state">
        <strong>{t("progress.noGunsmith")}</strong>
      </div>
    );
  }

  return (
    <div class="nqt-split-shell nqt-gunsmith-split">
      <div class="nqt-list-pane">
        <div class="nqt-panel-head">
          {t("progress.gunsmithBuilds", { count: gunsmithQuests.length })}
        </div>
        <div class="nqt-quest-list-scroll">
          {gunsmithQuests.map((entry) => {
            const status = getQuestStatus(entry.quest.questId, statusMaps);
            const active = entry.quest.questId === activeEntry?.quest.questId;
            return (
              <button
                key={entry.quest.questId}
                type="button"
                class={`nqt-quest-row ${active ? "is-active" : ""}`}
                onClick={() => setSelectedId(entry.quest.questId)}
              >
                <div class="nqt-quest-row-top">
                  <span class="nqt-quest-row-title">{entry.title}</span>
                  <QuestStatusBadge status={status} compact />
                </div>
                <div class="nqt-quest-row-meta nqt-mono">
                  <span>
                    {entry.quest.minLevel !== null
                      ? t("common.levelPlus", { level: entry.quest.minLevel })
                      : "Lv —"}
                  </span>
                </div>
              </button>
            );
          })}
        </div>
      </div>

      <div class="nqt-detail-pane">
        {activeEntry && (
          <div class="nqt-detail-pane-scroll">
            <div class="nqt-detail-hero">
              <div class="nqt-quest-row-top">
                <h3 class="nqt-detail-title">{activeEntry.title}</h3>
                <QuestStatusBadge
                  status={getQuestStatus(activeEntry.quest.questId, statusMaps)}
                />
              </div>
              <div class="nqt-detail-actions">
                <button
                  type="button"
                  class="nqt-btn nqt-btn-secondary"
                  onClick={() => appStore.openQuestDrawer(activeEntry.quest.questId)}
                >
                  {t("progress.openFullDossier")}
                </button>
                <button
                  type="button"
                  class="nqt-btn nqt-btn-primary"
                  onClick={() => appStore.focusQuestPath(activeEntry.quest.questId)}
                >
                  {t("detail.focusPath")}
                </button>
              </div>
            </div>

            {activeEntry.objectives.map((obj, idx) => {
              const live = statusMaps.objectiveById.get(obj.objectiveId);
              const done =
                getQuestStatus(activeEntry.quest.questId, statusMaps) === QuestStatus.Success ||
                live?.state === ObjectiveProgressState.Complete;
              const specRows = obj.weaponAssembly
                ? renderWeaponRows(obj.weaponAssembly, t)
                : [];

              return (
                <div key={obj.objectiveId || idx} class="nqt-obj-card">
                  <div class="nqt-obj-top">
                    <span class={`nqt-obj-glyph ${done ? "is-complete" : ""}`}>
                      {done ? "✓" : "·"}
                    </span>
                    <div class="nqt-obj-text">
                      {obj.conditionText || t("progress.buildWeaponFallback")}
                    </div>
                  </div>
                  {specRows.length > 0 && (
                    <div class="nqt-gunsmith-specs">
                      {specRows.map(([k, v]) => (
                        <div key={k} class="nqt-spec-row">
                          <span class="nqt-spec-label">{k}</span>
                          <span class="nqt-spec-val nqt-mono">{v}</span>
                        </div>
                      ))}
                    </div>
                  )}
                </div>
              );
            })}
          </div>
        )}
      </div>
    </div>
  );
}

// ---------------------------------------------------------------------------
// 4. Hideout
// ---------------------------------------------------------------------------

function HideoutTab({
  hideoutProgress,
  locale,
  t,
}: {
  hideoutProgress: HideoutProgressResponseDto | null;
  locale: string;
  t: Translator;
}): JSX.Element {
  const areas = hideoutProgress?.areas ?? [];
  const [selectedType, setSelectedType] = useState<number | null>(null);

  useEffect(() => {
    if (selectedType !== null && areas.some((a) => a.type === selectedType)) {
      return;
    }
    setSelectedType(areas[0]?.type ?? null);
  }, [areas, selectedType]);

  const activeArea = areas.find((a) => a.type === selectedType) ?? areas[0] ?? null;

  if (areas.length === 0) {
    return (
      <div class="nqt-empty-state">
        <strong>{t("progress.noHideout")}</strong>
      </div>
    );
  }

  return (
    <div class="nqt-split-shell nqt-hideout-split">
      <div class="nqt-list-pane">
        <div class="nqt-panel-head">
          {t("progress.hideoutStations", { count: areas.length })}
        </div>
        <div class="nqt-hideout-cards">
          {areas.map((area) => {
            const pct = Math.round(Math.max(0, Math.min(1, area.progress01)) * 100);
            const active = area.type === activeArea?.type;
            return (
              <button
                key={area.type}
                type="button"
                class={`nqt-hideout-card ${active ? "is-active" : ""} ${area.isConstructing ? "is-constructing" : ""}`}
                onClick={() => setSelectedType(area.type)}
              >
                <div class="nqt-quest-row-top">
                  <strong>{area.name}</strong>
                  <span class="nqt-mono nqt-text-xs">
                    {t("common.levelShortRange", {
                      current: area.currentLevel,
                      max: area.maxLevel,
                    })}
                  </span>
                </div>
                <div class="nqt-progress-track is-thin">
                  <div
                    class={`nqt-progress-fill ${pct === 100 ? "is-complete" : ""}`}
                    style={{ width: `${pct}%` }}
                  />
                </div>
                <div class="nqt-text-xs nqt-text-muted">
                  {area.isConstructing
                    ? t("progress.constructing")
                    : t("progress.pctComplete", { pct })}
                </div>
              </button>
            );
          })}
        </div>
      </div>

      <div class="nqt-detail-pane">
        {activeArea && (
          <div class="nqt-detail-pane-scroll">
            <div class="nqt-detail-hero">
              <div class="nqt-quest-row-top">
                <h3 class="nqt-detail-title">{activeArea.name}</h3>
                <span class="nqt-tag">
                  {t("common.levelRange", {
                    current: activeArea.currentLevel,
                    max: activeArea.maxLevel,
                  })}
                </span>
              </div>
              {activeArea.currentStageDescription && (
                <p class="nqt-text-secondary nqt-text-sm">
                  {activeArea.currentStageDescription}
                </p>
              )}
            </div>

            {(() => {
              const stages =
                activeArea.upcomingStages.length > 0
                  ? activeArea.upcomingStages
                  : activeArea.nextStage
                    ? [activeArea.nextStage]
                    : [];

              if (stages.length === 0) {
                return <p class="nqt-ok-text">{t("progress.maxStationLevel")}</p>;
              }

              return stages.map((stage) => (
                <section key={stage.level} class="nqt-detail-section">
                  <h4 class="nqt-section-heading">
                    {t("progress.levelUpgrade", { level: stage.level })}
                  </h4>
                  {stage.description && (
                    <p class="nqt-text-muted nqt-text-sm">{stage.description}</p>
                  )}
                  <div class="nqt-table-wrap">
                    <table class="nqt-table">
                      <thead>
                        <tr>
                          <th>{t("progress.colType")}</th>
                          <th>{t("progress.colRequirement")}</th>
                          <th>{t("progress.colProgress")}</th>
                          <th>{t("catalog.colStatus")}</th>
                        </tr>
                      </thead>
                      <tbody>
                        {stage.requirements.map((req, idx) => (
                          <tr key={idx}>
                            <td>{req.kind}</td>
                            <td>
                              {req.display}
                              {req.requiresFoundInRaid && (
                                <span class="nqt-fir-badge"> {t("common.fir")}</span>
                              )}
                            </td>
                            <td class="nqt-mono">
                              {req.current !== null && req.required !== null
                                ? `${formatNumber(req.current, locale)} / ${formatNumber(req.required, locale)}`
                                : "—"}
                            </td>
                            <td>
                              <span
                                class={`nqt-status-badge is-compact ${req.isMet ? "is-complete" : "is-locked"}`}
                              >
                                {req.isMet ? t("progress.met") : t("progress.unmet")}
                              </span>
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                </section>
              ));
            })()}
          </div>
        )}
      </div>
    </div>
  );
}

// ---------------------------------------------------------------------------
// 5. Skills
// ---------------------------------------------------------------------------

function SkillsTab({
  skillGroups,
  statusMaps,
  locale,
  t,
}: {
  skillGroups: readonly SkillProgressGroupDto[];
  statusMaps: LiveStatusMaps;
  locale: string;
  t: Translator;
}): JSX.Element {
  const [selectedSkillId, setSelectedSkillId] = useState<string | null>(null);

  useEffect(() => {
    if (selectedSkillId && skillGroups.some((g) => g.skillId === selectedSkillId)) {
      return;
    }
    setSelectedSkillId(skillGroups[0]?.skillId ?? null);
  }, [skillGroups, selectedSkillId]);

  const activeSkill =
    skillGroups.find((g) => g.skillId === selectedSkillId) ?? skillGroups[0] ?? null;

  if (skillGroups.length === 0) {
    return (
      <div class="nqt-empty-state">
        <strong>{t("progress.noSkills")}</strong>
      </div>
    );
  }

  const levelPercent = (g: SkillProgressGroupDto) => {
    if (g.isElite) return 100;
    const span = Math.max(1, g.nextLevelXp - g.currentLevelStartXp);
    return Math.max(
      0,
      Math.min(100, Math.round(((g.currentXp - g.currentLevelStartXp) / span) * 100))
    );
  };

  return (
    <div class="nqt-split-shell nqt-skills-split">
      <div class="nqt-list-pane">
        <div class="nqt-panel-head">
          {t("progress.skillsHeading", { count: skillGroups.length })}
        </div>
        <div class="nqt-quest-list-scroll">
          {skillGroups.map((g) => {
            const pct = levelPercent(g);
            const maxReq = g.requirements.reduce(
              (mx, r) => Math.max(mx, r.requiredLevel),
              0
            );
            const active = g.skillId === activeSkill?.skillId;
            return (
              <button
                key={g.skillId}
                type="button"
                class={`nqt-quest-row ${active ? "is-active" : ""}`}
                onClick={() => setSelectedSkillId(g.skillId)}
              >
                <div class="nqt-quest-row-top">
                  <span class="nqt-quest-row-title">{g.skillName}</span>
                  <span class="nqt-mono nqt-text-xs">
                    {g.isElite
                      ? t("progress.elite")
                      : t("common.levelShort", { level: g.currentLevel })}
                  </span>
                </div>
                <div class="nqt-progress-track is-thin">
                  <div class="nqt-progress-fill" style={{ width: `${pct}%` }} />
                </div>
                <div class="nqt-quest-row-meta nqt-text-xs nqt-text-muted">
                  <span>
                    {t("progress.questRequirementsCount", {
                      count: g.requirements.length,
                    })}
                  </span>
                  {maxReq > 0 && (
                    <span class="nqt-mono">
                      {t("progress.maxReqLv", { level: maxReq })}
                    </span>
                  )}
                </div>
              </button>
            );
          })}
        </div>
      </div>

      <div class="nqt-detail-pane">
        {activeSkill && (
          <div class="nqt-detail-pane-scroll">
            <div class="nqt-detail-hero">
              <div class="nqt-quest-row-top">
                <h3 class="nqt-detail-title">{activeSkill.skillName}</h3>
                <span class="nqt-tag">
                  {activeSkill.isElite
                    ? t("progress.elite")
                    : t("common.levelFull", { level: activeSkill.currentLevel })}
                </span>
              </div>
              <div class="nqt-item-stats-grid">
                <div class="nqt-kpi-mini">
                  <span>{t("progress.currentLevel")}</span>
                  <strong class="nqt-mono">{activeSkill.currentLevel}</strong>
                </div>
                <div class="nqt-kpi-mini">
                  <span>{t("progress.totalXp")}</span>
                  <strong class="nqt-mono">
                    {formatNumber(activeSkill.currentXp, locale)}
                  </strong>
                </div>
                <div class="nqt-kpi-mini">
                  <span>{t("progress.nextLevelXp")}</span>
                  <strong class="nqt-mono">
                    {activeSkill.isElite
                      ? t("progress.elite")
                      : formatNumber(activeSkill.nextLevelXp, locale)}
                  </strong>
                </div>
              </div>
            </div>

            <div class="nqt-table-wrap">
              <table class="nqt-table">
                <thead>
                  <tr>
                    <th>{t("catalog.colQuest")}</th>
                    <th>{t("catalog.colTrader")}</th>
                    <th>{t("progress.colRequiredLevel")}</th>
                    <th>{t("catalog.colStatus")}</th>
                    <th>{t("progress.colXpProgress")}</th>
                  </tr>
                </thead>
                <tbody>
                  {activeSkill.requirements.map((req, idx) => {
                    const status = getQuestStatus(req.questId, statusMaps);
                    const pct =
                      req.requiredTotalXp > 0
                        ? Math.min(
                            100,
                            Math.round((activeSkill.currentXp / req.requiredTotalXp) * 100)
                          )
                        : 100;

                    return (
                      <tr key={`${req.questId}-${idx}`}>
                        <td>
                          <button
                            type="button"
                            class="nqt-link-btn"
                            onClick={() => appStore.openQuestDrawer(req.questId)}
                          >
                            {req.questTitle}
                          </button>
                        </td>
                        <td>{req.traderName}</td>
                        <td class="nqt-mono">
                          {t("common.levelShort", { level: req.requiredLevel })}
                        </td>
                        <td>
                          <QuestStatusBadge status={status} compact />
                        </td>
                        <td>
                          <div class="nqt-quest-row-progress">
                            <div class="nqt-progress-track is-thin">
                              <div
                                class={`nqt-progress-fill ${pct >= 100 ? "is-complete" : ""}`}
                                style={{ width: `${pct}%` }}
                              />
                            </div>
                            <span class="nqt-mono nqt-text-xs">{pct}%</span>
                          </div>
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
  );
}
