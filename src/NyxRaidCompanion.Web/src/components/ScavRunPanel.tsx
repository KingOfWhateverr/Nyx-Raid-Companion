import { useMemo, useState } from "preact/hooks";
import { BITCOIN_TPL, GPU_TPL, LEDX_TPL, SUGAR_TPL } from "../domain/eftIds";
import { isHideoutNextStageAvailable } from "../domain/hideoutIntel";
import { buildItemAllocations, formatItemGroupTitle } from "../domain/itemAllocation";
import { buildItemLabelsByTpl } from "../domain/liveLoadout";
import { buildLowercaseRecordMap } from "../domain/lookup";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, useAppStore } from "../state/store";
import type { RaidPrepPanelProps } from "./RaidPrepPanel";

const commonNames: Record<string, string> = {
  [BITCOIN_TPL]: "Physical Bitcoin",
  [LEDX_TPL]: "LEDX Skin Transilluminator",
  [GPU_TPL]: "Graphics card (GPU)",
  [SUGAR_TPL]: "Pack of sugar",
};

type LootRow = {
  upgrade: string;
  key: string;
  title: string;
  have: number;
  need: number;
  fir: boolean;
  isStory?: boolean;
};

export function ScavRunPanel({
  taskIndex,
  statusMaps,
  inventoryStacks,
}: Pick<RaidPrepPanelProps, "taskIndex" | "statusMaps" | "inventoryStacks">) {
  const { locale } = useTranslation();
  const {
    hideoutProgress,
    pinnedItemTpls,
    meta,
    loadout,
    repeatableTasks,
    scavItems,
    storyIndex,
    storyStatus,
  } = useAppStore();
  const [query, setQuery] = useState("");
  const [upcoming, setUpcoming] = useState(false);
  const [locked, setLocked] = useState(false);
  const [byUpgrade, setByUpgrade] = useState(false);
  const [watch, setWatch] = useState("");
  const handbook = meta?.itemHandbook;
  const handbookByLowerTpl = useMemo(() => buildLowercaseRecordMap(handbook), [handbook]);
  const labels = useMemo(() => {
    const names = buildItemLabelsByTpl(taskIndex, { hideoutProgress, repeatableTasks, loadout });
    for (const item of scavItems)
      if (item.label) names.set(item.templateId.toLowerCase(), item.label);
    for (const [tpl, entry] of Object.entries(handbook ?? {})) {
      const name = "name" in entry && typeof entry.name === "string" ? entry.name : "";
      names.set(
        tpl.toLowerCase(),
        name || names.get(tpl.toLowerCase()) || commonNames[tpl.toLowerCase()] || tpl
      );
    }
    return names;
  }, [taskIndex, hideoutProgress, repeatableTasks, loadout, handbook, scavItems]);
  const watched = new Set([...pinnedItemTpls].map((tpl) => tpl.toLowerCase()));
  const stash = new Map<string, number>();
  for (const item of inventoryStacks) {
    const tpl = item.templateId.toLowerCase();
    if (watched.has(tpl)) stash.set(tpl, (stash.get(tpl) ?? 0) + item.count);
  }
  const term = watch.trim().toLowerCase();
  const matches = term
    ? Object.keys(handbook ?? {})
        .filter((id) => {
          const tpl = id.toLowerCase();
          return (
            !watched.has(tpl) &&
            [labels.get(tpl), commonNames[tpl], tpl].some((value) =>
              value?.toLowerCase().includes(term)
            )
          );
        })
        .slice(0, 10)
    : [];
  function itemLabel(id: string) {
    const tpl = id.trim().toLowerCase();
    const icon = handbookByLowerTpl.get(tpl)?.iconUrl;
    return (
      <span class="nrc-tag-row">
        {icon && <img src={icon} width={28} height={28} style={{ objectFit: "contain" }} alt="" />}
        {labels.get(tpl) || commonNames[tpl] || id}
      </span>
    );
  }
  const { tasks, hideout, needed } = useMemo(() => {
    const areas = hideoutProgress?.areas ?? [];
    const visibleHideout =
      locked || !hideoutProgress
        ? hideoutProgress
        : {
            ...hideoutProgress,
            areas: areas.filter((area) => isHideoutNextStageAvailable(area, areas)),
          };
    const { itemGroups } = buildItemAllocations(
      taskIndex,
      statusMaps,
      inventoryStacks,
      visibleHideout,
      {
        repeatableTasks,
        nextHideoutStageOnly: !locked,
        includeStory: true,
        storyIndex,
        storyStatus,
      }
    );
    const tasks: LootRow[] = [],
      hideout: LootRow[] = [];
    const needed = new Map<string, string>();
    const rows = new Map<string, LootRow>();
    for (const group of itemGroups) {
      const displayTitle = formatItemGroupTitle(group, locale);
      for (const c of group.commitments) {
        if (c.source === "task" && !c.foundInRaid) continue;
        if (c.source === "task" && !upcoming && c.tier !== "active") continue;
        if (c.shortage > 0 && group.shortageTotal > 0)
          for (const tpl of group.targetItemTpls) needed.set(tpl.toLowerCase(), displayTitle);
        const upgrade = byUpgrade && c.source === "hideout" ? c.taskTitle : "";
        const bucket = c.source === "hideout" ? "hideout" : "task";
        const key = `${bucket}:${displayTitle.toLowerCase()}:${c.foundInRaid}:${c.source === "story"}:${upgrade}`;
        let row = rows.get(key);
        if (!row) {
          row = {
            key,
            upgrade,
            title: displayTitle,
            have: 0,
            need: 0,
            fir: c.foundInRaid,
            isStory: c.source === "story",
          };
          rows.set(key, row);
          (bucket === "task" ? tasks : hideout).push(row);
        }
        row.have += c.allocatedFromStash;
        row.need += c.remainingNeeded;
      }
    }
    return { tasks, hideout, needed };
  }, [
    taskIndex,
    statusMaps,
    inventoryStacks,
    hideoutProgress,
    locked,
    byUpgrade,
    repeatableTasks,
    upcoming,
    storyIndex,
    storyStatus,
    locale,
  ]);
  const resolveScavAlertName = (tpl: string, rawTemplateId: string): string | null => {
    const neededName = needed.get(tpl);
    if (neededName) return neededName;
    if (!watched.has(tpl)) return null;
    return labels.get(tpl) || commonNames[tpl] || rawTemplateId;
  };
  let totalAlertUnits = 0;
  const alerts = scavItems.flatMap((item) => {
    if (item.count <= 0) return [];
    const name = resolveScavAlertName(item.templateId.toLowerCase(), item.templateId);
    if (!name) return [];
    totalAlertUnits += item.count;
    return [`${item.count}× ${item.label || name}`];
  });
  const isPluralAlert = alerts.length > 1 || totalAlertUnits > 1;
  const search = query.trim().toLowerCase();
  function section(title: string, items: LootRow[]) {
    const rows = items.filter(
      (row) => row.have < row.need && row.title.toLowerCase().includes(search)
    );
    const groups = new Map<string, LootRow[]>();
    for (const row of rows) {
      const list = groups.get(row.upgrade) ?? [];
      list.push(row);
      groups.set(row.upgrade, list);
    }
    return (
      <section class="nrc-prep-card">
        <div class="nrc-prep-item-top">
          <h3 class="nrc-prep-card-title">{title}</h3>
          <small>Have / Need</small>
        </div>
        {rows.length ? (
          Array.from(groups, ([upgrade, list]) => (
            <div key={upgrade}>
              {upgrade && <h4>{upgrade}</h4>}
              <ul class="nrc-prep-list">
                {list.map((row) => (
                  <li key={row.key} class="nrc-prep-item nrc-prep-item-top">
                    <span>
                      {row.title}{" "}
                      {row.isStory && <span class="nrc-tag nrc-story-source-badge">Story</span>}{" "}
                      {row.fir && <span class="nrc-tag">FIR</span>}
                    </span>
                    <strong class="nrc-mono">
                      {row.have} / {row.need}
                    </strong>
                  </li>
                ))}
              </ul>
            </div>
          ))
        ) : (
          <p class="nrc-text-muted">{search ? "No matches" : "Nothing needed"}</p>
        )}
      </section>
    );
  }
  return (
    <div class="nrc-raidprep-grid nrc-scav-run">
      {alerts.length > 0 && (
        <div
          class="nrc-prep-card nrc-prep-card-wide nrc-gold-text nrc-scav-alert-banner"
          role="status"
        >
          <span class="nrc-tag nrc-gold-text">Scav Spawn Alert</span>
          <span>
            Your Scav spawned with {alerts.join(", ")} — extract to keep{" "}
            {isPluralAlert ? "them" : "it"}!
          </span>
        </div>
      )}
      <div class="nrc-filter-toggles nrc-prep-card-wide">
        <input
          class="nrc-input"
          type="search"
          aria-label="Search loot"
          placeholder="Search loot"
          value={query}
          onInput={(e) => setQuery(e.currentTarget.value)}
        />
        <div class="nrc-segmented">
          {[false, true].map((group) => (
            <button
              key={String(group)}
              type="button"
              aria-pressed={group === byUpgrade}
              class={group === byUpgrade ? "nrc-seg-btn is-active" : "nrc-seg-btn"}
              onClick={() => setByUpgrade(group)}
            >
              {group ? "By Upgrade" : "By Item"}
            </button>
          ))}
        </div>
        <label class="nrc-toggle-chip">
          <input
            type="checkbox"
            checked={upcoming}
            onChange={(e) => setUpcoming(e.currentTarget.checked)}
          />
          Include upcoming tasks
        </label>
        <label class="nrc-toggle-chip">
          <input
            type="checkbox"
            checked={locked}
            onChange={(e) => setLocked(e.currentTarget.checked)}
          />
          Include locked hideout modules
        </label>
      </div>
      <section class="nrc-prep-card nrc-prep-card-wide">
        <div class="nrc-prep-item-top">
          <h3 class="nrc-prep-card-title">Watched Items</h3>
          <input
            type="search"
            class="nrc-input"
            placeholder="+ Watch Item"
            aria-label="Watch Item"
            value={watch}
            onInput={(e) => setWatch(e.currentTarget.value)}
            onKeyDown={(e) => {
              if (e.key === "Escape") setWatch("");
            }}
          />
        </div>
        {term && (
          <div class="nrc-prep-list" style={{ maxHeight: "15rem", overflowY: "auto" }}>
            {matches.length ? (
              matches.map((tpl) => (
                <button
                  class="nrc-btn nrc-prep-item-top"
                  key={tpl}
                  type="button"
                  onClick={() => {
                    appStore.togglePinnedItem(tpl);
                    setWatch("");
                  }}
                >
                  {itemLabel(tpl)}
                  <span>+ Watch</span>
                </button>
              ))
            ) : (
              <small>No matches</small>
            )}
          </div>
        )}
        <ul class="nrc-prep-list">
          {[...pinnedItemTpls].map((tpl) => (
            <li class="nrc-prep-item nrc-prep-item-top" key={tpl}>
              {itemLabel(tpl)}
              <span class="nrc-tag-row">
                {stash.get(tpl.toLowerCase()) ?? 0} in stash
                <button
                  type="button"
                  class="nrc-btn nrc-btn-xs"
                  onClick={() => appStore.togglePinnedItem(tpl)}
                >
                  Unpin
                </button>
              </span>
            </li>
          ))}
        </ul>
      </section>
      {section("FIR Task Loot", tasks)}
      {section("Hideout Loot", hideout)}
    </div>
  );
}
