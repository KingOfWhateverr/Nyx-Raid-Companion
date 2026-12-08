import type { JSX } from "preact";
import { useEffect, useMemo, useState } from "preact/hooks";
import { QuestStatusBadge } from "../components/StatusViews";
import { TraderAvatar } from "../components/TraderBadge";
import {
  buildItemAllocations,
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

const PROGRESS_TABS: Array<{ id: ProgressTab; label: string }> = [
  { id: "overview", label: "Overview & Kappa" },
  { id: "items", label: "Items & Allocation" },
  { id: "gunsmith", label: "Gunsmith" },
  { id: "hideout", label: "Hideout" },
  { id: "skills", label: "Skills" },
];

export function ProgressView({
  tab,
  questIndex,
  statusMaps,
  traderStatusById,
  inventoryStacks,
  hideoutProgress,
  skillGroups,
}: ProgressViewProps): JSX.Element {
  return (
    <div class="nqt-progress-view">
      <div class="nqt-subtabs" role="tablist" aria-label="Progress sections">
        {PROGRESS_TABS.map((item) => (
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
          />
        )}
        {tab === "items" && (
          <ItemsAllocationTab
            questIndex={questIndex}
            statusMaps={statusMaps}
            inventoryStacks={inventoryStacks}
            hideoutProgress={hideoutProgress}
          />
        )}
        {tab === "gunsmith" && (
          <GunsmithTab questIndex={questIndex} statusMaps={statusMaps} />
        )}
        {tab === "hideout" && <HideoutTab hideoutProgress={hideoutProgress} />}
        {tab === "skills" && (
          <SkillsTab skillGroups={skillGroups} statusMaps={statusMaps} />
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
}: {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  traderStatusById: Map<string, QuestStatusTraderInfoDto>;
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
    for (const t of questIndex.traders) {
      byTrader.set(t.traderId, { total: 0, complete: 0, active: 0 });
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
          <span class="nqt-kpi-label">Overall Quest Completion</span>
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
          <span class="nqt-kpi-label">Kappa (Collector) Prerequisite Chain</span>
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
          <span class="nqt-kpi-label">Active &amp; Available</span>
          <strong class="nqt-kpi-value nqt-mono">
            <span class="nqt-ok-text">{summary.active} Active</span> ·{" "}
            <span class="nqt-gold-text">{summary.available} Available</span>
          </strong>
          {questIndex.questById.has(questIndex.collectorQuestId) && (
            <button
              type="button"
              class="nqt-btn nqt-btn-xs"
              onClick={() => appStore.focusQuestPath(questIndex.collectorQuestId)}
            >
              Focus Collector Path
            </button>
          )}
        </div>
      </div>

      {/* Per-Trader Progress Grid */}
      <section class="nqt-section-block">
        <h3 class="nqt-section-heading">Trader Progress</h3>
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
                        ? `${info.loyaltyLevel >= 4 ? "LL4 (Max)" : `LL${info.loyaltyLevel}`} · Rep ${info.standing.toFixed(2)}`
                        : "Trader status"}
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
                    {stats.complete}/{stats.total} completed
                  </span>
                  {info && !info.unlocked ? (
                    <span class="nqt-text-muted">Locked</span>
                  ) : stats.active > 0 ? (
                    <span class="nqt-count-active">{stats.active} active</span>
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
            Kappa Required Quests ({collectorQuests.length}
            {kappaFilter === "remaining" ? " remaining" : ""})
          </h3>
          <div class="nqt-segmented">
            <button
              type="button"
              class={`nqt-seg-btn ${kappaFilter === "remaining" ? "is-active" : ""}`}
              onClick={() => setKappaFilter("remaining")}
            >
              Remaining
            </button>
            <button
              type="button"
              class={`nqt-seg-btn ${kappaFilter === "all" ? "is-active" : ""}`}
              onClick={() => setKappaFilter("all")}
            >
              All ({summary.kappaTotal})
            </button>
          </div>
        </div>

        {collectorQuests.length === 0 ? (
          <div class="nqt-empty-state">
            <strong>All Kappa prerequisites completed!</strong>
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
                      <span class="nqt-mono nqt-text-muted">Lv {quest.minLevel}+</span>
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
}: {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  inventoryStacks: readonly RequiredItemInventoryStackDto[];
  hideoutProgress: HideoutProgressResponseDto | null;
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

  return (
    <div class="nqt-items-tab">
      <div class="nqt-filter-bar nqt-items-toolbar">
        <input
          type="search"
          class="nqt-input"
          placeholder="Search items or quests…"
          value={search}
          onInput={(e) => setSearch(e.currentTarget.value)}
        />
        <div class="nqt-segmented">
          <button
            type="button"
            class={`nqt-seg-btn ${kindFilter === "all" ? "is-active" : ""}`}
            onClick={() => setKindFilter("all")}
          >
            All ({allocation.groups.length})
          </button>
          <button
            type="button"
            class={`nqt-seg-btn ${kindFilter === "items" ? "is-active" : ""}`}
            onClick={() => setKindFilter("items")}
          >
            Items ({allocation.itemGroups.length})
          </button>
          <button
            type="button"
            class={`nqt-seg-btn ${kindFilter === "currency" ? "is-active" : ""}`}
            onClick={() => setKindFilter("currency")}
          >
            Currency ({allocation.currencyGroups.length})
          </button>
        </div>
        <div class="nqt-filter-toggles">
          <label class="nqt-toggle-chip">
            <input
              type="checkbox"
              checked={activeOnly}
              onChange={(e) => setActiveOnly(e.currentTarget.checked)}
            />
            <span>Active Only</span>
          </label>
          <label class="nqt-toggle-chip">
            <input
              type="checkbox"
              checked={remainingOnly}
              onChange={(e) => setRemainingOnly(e.currentTarget.checked)}
            />
            <span>Remaining Only</span>
          </label>
          <label class="nqt-toggle-chip">
            <input
              type="checkbox"
              checked={kappaOnly}
              onChange={(e) => setKappaOnly(e.currentTarget.checked)}
            />
            <span>Kappa</span>
          </label>
          <label class="nqt-toggle-chip">
            <input
              type="checkbox"
              checked={firOnly}
              onChange={(e) => setFirOnly(e.currentTarget.checked)}
            />
            <span>FIR Only</span>
          </label>
          <label class="nqt-toggle-chip">
            <input
              type="checkbox"
              checked={includeHideout}
              onChange={(e) => setIncludeHideout(e.currentTarget.checked)}
            />
            <span>Hideout</span>
          </label>
          <label class="nqt-toggle-chip">
            <input
              type="checkbox"
              checked={shortageOnly}
              onChange={(e) => setShortageOnly(e.currentTarget.checked)}
            />
            <span>Shortage Only</span>
          </label>
        </div>
      </div>

      <div class="nqt-split-shell nqt-items-split">
        <div class="nqt-list-pane nqt-items-list-pane">
          <div class="nqt-quest-list-scroll">
            {filteredGroups.length === 0 ? (
              <div class="nqt-empty-state">
                <strong>No items match filters</strong>
                <p>Try clearing Shortage Only or FIR filters.</p>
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
                        {group.hasFirRequirement && <span class="nqt-fir-badge">FIR</span>}
                        {group.shortageTotal > 0 ? (
                          <span class="nqt-shortage-badge nqt-mono">
                            -{group.shortageTotal.toLocaleString()}
                          </span>
                        ) : (
                          <span class="nqt-covered-badge">Ready</span>
                        )}
                      </div>
                    </div>
                    <div class="nqt-item-row-metrics nqt-mono">
                      <span>Need {group.totalNeeded.toLocaleString()}</span>
                      <span>
                        Stash {group.inStashTotal.toLocaleString()}
                        {group.inStashFir > 0 ? ` (${group.inStashFir} FIR)` : ""}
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
              <strong>Select an item</strong>
            </div>
          ) : (
            <div class="nqt-detail-pane-scroll">
              <div class="nqt-item-detail-head">
                <div>
                  <h3 class="nqt-detail-title">{activeGroup.title}</h3>
                  {activeGroup.targetItemLabels.length > 1 && (
                    <p class="nqt-text-muted nqt-text-sm">
                      Accepted: {activeGroup.targetItemLabels.join(" / ")}
                    </p>
                  )}
                </div>
                <div class="nqt-tag-row">
                  {activeGroup.hasFirRequirement && <span class="nqt-fir-badge">FIR</span>}
                  {activeGroup.qualifiers.dogtagLevel ? (
                    <span class="nqt-tag">Dogtag Lv {activeGroup.qualifiers.dogtagLevel}+</span>
                  ) : null}
                  {activeGroup.qualifiers.isEncoded && <span class="nqt-tag">Encoded</span>}
                </div>
              </div>

              <div class="nqt-item-stats-grid">
                <div class="nqt-kpi-mini">
                  <span>Total Needed</span>
                  <strong class="nqt-mono">{activeGroup.totalNeeded.toLocaleString()}</strong>
                </div>
                <div class="nqt-kpi-mini">
                  <span>In Stash (FIR / Total)</span>
                  <strong class="nqt-mono">
                    {activeGroup.inStashFir.toLocaleString()} /{" "}
                    {activeGroup.inStashTotal.toLocaleString()}
                  </strong>
                </div>
                <div class="nqt-kpi-mini">
                  <span>Allocated</span>
                  <strong class="nqt-mono nqt-ok-text">
                    {activeGroup.allocatedTotal.toLocaleString()}
                  </strong>
                </div>
                <div class="nqt-kpi-mini">
                  <span>Shortage</span>
                  <strong
                    class={`nqt-mono ${activeGroup.shortageTotal > 0 ? "nqt-warn-text" : "nqt-ok-text"}`}
                  >
                    {activeGroup.shortageTotal.toLocaleString()}
                  </strong>
                </div>
              </div>

              <h4 class="nqt-section-heading">
                Allocation Breakdown (Priority: Active → Available → Locked → Hideout)
              </h4>
              <div class="nqt-table-wrap">
                <table class="nqt-table">
                  <thead>
                    <tr>
                      <th>Priority</th>
                      <th>Requirement</th>
                      <th>Source</th>
                      <th>FIR</th>
                      <th>Needed</th>
                      <th>Covered</th>
                      <th>Shortage</th>
                    </tr>
                  </thead>
                  <tbody>
                    {activeGroup.commitments.map((c) => (
                      <tr key={c.id}>
                        <td>
                          <span class={`nqt-tier-pill is-${c.tier}`}>{c.tier}</span>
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
                        <td>{c.traderName}</td>
                        <td>{c.foundInRaid ? <span class="nqt-fir-badge">FIR</span> : "—"}</td>
                        <td class="nqt-mono">{c.remainingNeeded.toLocaleString()}</td>
                        <td class="nqt-mono nqt-ok-text">
                          {c.allocatedFromStash.toLocaleString()}
                        </td>
                        <td
                          class={`nqt-mono ${c.shortage > 0 ? "nqt-warn-text" : "nqt-text-muted"}`}
                        >
                          {c.shortage.toLocaleString()}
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

function renderWeaponRows(spec: QuestWeaponAssemblyRequirementDto): Array<[string, string]> {
  const rows: Array<[string, string]> = [];
  const weaponLabels =
    spec.targetItemLabels && spec.targetItemLabels.length > 0
      ? spec.targetItemLabels
      : spec.targetItemTpls;
  if (weaponLabels.length > 0) {
    rows.push(["Weapon", weaponLabels.join(" or ")]);
  }
  const add = (label: string, comp: QuestNumericComparisonDto | null, unit = "") => {
    const val = formatComp(comp, unit);
    if (val) rows.push([label, val]);
  };
  add("Durability", spec.durability, "%");
  add("Ergonomics", spec.ergonomics);
  add("Recoil Sum", spec.recoil);
  add("Magazine Capacity", spec.magazineCapacity, " rounds");
  add("Weight", spec.weight, " kg");
  if (spec.width && spec.height && spec.width.value > 0 && spec.height.value > 0) {
    rows.push([
      "Max Size",
      `${spec.width.compareMethod} ${spec.width.value} × ${spec.height.value} cells`,
    ]);
  }
  add("Sighting Range", spec.effectiveDistance, " m");
  add("Muzzle Velocity", spec.muzzleVelocity, " m/s");
  add("Empty Tactical Slots", spec.emptyTacticalSlot);
  const partLabels =
    spec.containsItemLabels && spec.containsItemLabels.length > 0
      ? spec.containsItemLabels
      : spec.containsItemTpls;
  if (partLabels.length > 0) {
    rows.push(["Required Parts", partLabels.join(", ")]);
  }
  const catLabels =
    spec.requiredCategoryLabels && spec.requiredCategoryLabels.length > 0
      ? spec.requiredCategoryLabels
      : spec.requiredCategoryIds;
  if (catLabels.length > 0) {
    rows.push(["Required Categories", catLabels.join(", ")]);
  }
  return rows;
}

function GunsmithTab({
  questIndex,
  statusMaps,
}: {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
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
        <strong>No Gunsmith quests found</strong>
      </div>
    );
  }

  return (
    <div class="nqt-split-shell nqt-gunsmith-split">
      <div class="nqt-list-pane">
        <div class="nqt-panel-head">Gunsmith Builds ({gunsmithQuests.length})</div>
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
                    {entry.quest.minLevel !== null ? `Lv ${entry.quest.minLevel}+` : "Lv —"}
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
                  Open Full Dossier
                </button>
                <button
                  type="button"
                  class="nqt-btn nqt-btn-primary"
                  onClick={() => appStore.focusQuestPath(activeEntry.quest.questId)}
                >
                  Focus Path
                </button>
              </div>
            </div>

            {activeEntry.objectives.map((obj, idx) => {
              const live = statusMaps.objectiveById.get(obj.objectiveId);
              const done =
                getQuestStatus(activeEntry.quest.questId, statusMaps) === QuestStatus.Success ||
                live?.state === ObjectiveProgressState.Complete;
              const specRows = obj.weaponAssembly
                ? renderWeaponRows(obj.weaponAssembly)
                : [];

              return (
                <div key={obj.objectiveId || idx} class="nqt-obj-card">
                  <div class="nqt-obj-top">
                    <span class={`nqt-obj-glyph ${done ? "is-complete" : ""}`}>
                      {done ? "✓" : "·"}
                    </span>
                    <div class="nqt-obj-text">
                      {obj.conditionText || "Build & hand over weapon"}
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
}: {
  hideoutProgress: HideoutProgressResponseDto | null;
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
        <strong>No hideout progress available</strong>
      </div>
    );
  }

  return (
    <div class="nqt-split-shell nqt-hideout-split">
      <div class="nqt-list-pane">
        <div class="nqt-panel-head">Hideout Stations ({areas.length})</div>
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
                    Lv {area.currentLevel}/{area.maxLevel}
                  </span>
                </div>
                <div class="nqt-progress-track is-thin">
                  <div
                    class={`nqt-progress-fill ${pct === 100 ? "is-complete" : ""}`}
                    style={{ width: `${pct}%` }}
                  />
                </div>
                <div class="nqt-text-xs nqt-text-muted">
                  {area.isConstructing ? "Constructing…" : `${pct}% complete`}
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
                  Level {activeArea.currentLevel} / {activeArea.maxLevel}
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
                return (
                  <p class="nqt-ok-text">Maximum station level reached.</p>
                );
              }

              return stages.map((stage) => (
                <section key={stage.level} class="nqt-detail-section">
                  <h4 class="nqt-section-heading">Level {stage.level} Upgrade</h4>
                  {stage.description && (
                    <p class="nqt-text-muted nqt-text-sm">{stage.description}</p>
                  )}
                  <div class="nqt-table-wrap">
                    <table class="nqt-table">
                      <thead>
                        <tr>
                          <th>Type</th>
                          <th>Requirement</th>
                          <th>Progress</th>
                          <th>Status</th>
                        </tr>
                      </thead>
                      <tbody>
                        {stage.requirements.map((req, idx) => (
                          <tr key={idx}>
                            <td>{req.kind}</td>
                            <td>
                              {req.display}
                              {req.requiresFoundInRaid && (
                                <span class="nqt-fir-badge"> FIR</span>
                              )}
                            </td>
                            <td class="nqt-mono">
                              {req.current !== null && req.required !== null
                                ? `${req.current.toLocaleString()} / ${req.required.toLocaleString()}`
                                : "—"}
                            </td>
                            <td>
                              <span
                                class={`nqt-status-badge is-compact ${req.isMet ? "is-complete" : "is-locked"}`}
                              >
                                {req.isMet ? "Met" : "Unmet"}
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
}: {
  skillGroups: readonly SkillProgressGroupDto[];
  statusMaps: LiveStatusMaps;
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
        <strong>No quest skill requirements found</strong>
      </div>
    );
  }

  const levelPercent = (g: SkillProgressGroupDto) => {
    if (g.isElite) return 100;
    const span = Math.max(1, g.nextLevelXp - g.currentLevelStartXp);
    return Math.max(0, Math.min(100, Math.round(((g.currentXp - g.currentLevelStartXp) / span) * 100)));
  };

  return (
    <div class="nqt-split-shell nqt-skills-split">
      <div class="nqt-list-pane">
        <div class="nqt-panel-head">Skills With Quest Gates ({skillGroups.length})</div>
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
                    {g.isElite ? "Elite" : `Lv ${g.currentLevel}`}
                  </span>
                </div>
                <div class="nqt-progress-track is-thin">
                  <div class="nqt-progress-fill" style={{ width: `${pct}%` }} />
                </div>
                <div class="nqt-quest-row-meta nqt-text-xs nqt-text-muted">
                  <span>{g.requirements.length} quest requirements</span>
                  {maxReq > 0 && <span class="nqt-mono">Max Req Lv {maxReq}</span>}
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
                  {activeSkill.isElite ? "Elite" : `Level ${activeSkill.currentLevel}`}
                </span>
              </div>
              <div class="nqt-item-stats-grid">
                <div class="nqt-kpi-mini">
                  <span>Current Level</span>
                  <strong class="nqt-mono">{activeSkill.currentLevel}</strong>
                </div>
                <div class="nqt-kpi-mini">
                  <span>Total XP</span>
                  <strong class="nqt-mono">{activeSkill.currentXp.toLocaleString()}</strong>
                </div>
                <div class="nqt-kpi-mini">
                  <span>Next Level XP</span>
                  <strong class="nqt-mono">
                    {activeSkill.isElite
                      ? "Elite"
                      : activeSkill.nextLevelXp.toLocaleString()}
                  </strong>
                </div>
              </div>
            </div>

            <div class="nqt-table-wrap">
              <table class="nqt-table">
                <thead>
                  <tr>
                    <th>Quest</th>
                    <th>Trader</th>
                    <th>Required Level</th>
                    <th>Status</th>
                    <th>XP Progress</th>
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
                        <td class="nqt-mono">Lv {req.requiredLevel}</td>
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
