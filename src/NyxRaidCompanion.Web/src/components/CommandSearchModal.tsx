import type { JSX } from "preact";
import { useEffect, useMemo, useRef, useState } from "preact/hooks";
import {
  evaluateItemKeepVerdict,
  hasKeepVerdictDemandForTpl,
  hasKeepVerdictStashForTpl,
  type ItemKeepVerdict,
  type KeepVerdictOptions,
  type PreparedKeepVerdictReservation,
  prepareKeepVerdictReservation,
  projectItemKeepVerdict,
} from "../domain/hideoutIntel";
import { buildItemAllocations, type ItemAllocationResult } from "../domain/itemAllocation";
import { buildItemLabelsByTpl } from "../domain/liveLoadout";
import { buildUnlockSearchEntries, searchUnlockEntries } from "../domain/progressionIntel";
import {
  buildSquadFirNeedsByTpl,
  filterSquadMembers,
  getEffectiveSquadIds,
} from "../domain/squadIntel";
import {
  type BuiltTaskIndex,
  extractMapIdsFromRef,
  getTaskDisplayTitle,
  getTaskStatus,
  isNonRaidMapId,
  isTaskActiveStatus,
  isTaskAvailableStatus,
  type LiveStatusMaps,
} from "../domain/taskIndex";
import { evaluateTraderOffersForTpls } from "../domain/traderOffers";
import { formatNumber, type Translator, translateWithFallback as tr } from "../i18n";
import { formatRewardTypeLabel } from "../i18n/labels";
import { useTranslation } from "../i18n/useTranslation";
import type { AppView, DashboardTab } from "../state/router";
import { appStore, useAppStore } from "../state/store";
import {
  ObjectiveProgressState,
  type RaidBoardMetaDto,
  type RepeatableTaskDto,
  type RequiredItemInventoryStackDto,
  TaskStatus,
} from "../types/api";
import { useDialogFocusTrap } from "./focusTrap";
import { IconPin, IconSearch } from "./Icons";
import { EventCategoryBadge, RepeatableCategoryBadge, TaskStatusBadge } from "./StatusViews";
import { TraderOffersBadge } from "./TraderOffersBadge";

export function addCatalogLabels(labelMap: Map<string, string>, meta: RaidBoardMetaDto | null) {
  for (const [, offers] of Object.entries(meta?.traderOffers ?? {})) {
    if (!Array.isArray(offers)) continue;
    for (const offer of offers) {
      const bundleTpl = offer.bundleItemTpl?.trim().toLowerCase();
      const bundleLabel = offer.bundleItemLabel?.trim();
      if (bundleTpl && bundleLabel && !labelMap.has(bundleTpl)) {
        labelMap.set(bundleTpl, bundleLabel);
      }
      for (const cost of offer.costs ?? []) {
        const costTpl = cost.templateId?.trim().toLowerCase();
        const costLabel = cost.label?.trim();
        if (costTpl && costLabel && !labelMap.has(costTpl)) {
          labelMap.set(costTpl, costLabel);
        }
      }
    }
  }
  for (const [id, entry] of Object.entries(meta?.itemHandbook ?? {})) {
    const tpl = id.trim().toLowerCase();
    if (!tpl || !entry || labelMap.has(tpl)) continue;
    const name = "name" in entry && typeof entry.name === "string" ? entry.name.trim() : "";
    labelMap.set(tpl, name || tpl);
  }
}

export function WatchItemButton({
  tpl,
  label,
  pinned,
  compact = false,
  t,
}: {
  tpl: string;
  label: string;
  pinned: boolean;
  compact?: boolean;
  t: Translator;
}) {
  const action = pinned ? tr(t, "items.unwatch", "Unwatch") : tr(t, "items.watch", "Watch");
  return (
    <button
      type="button"
      class={pinned ? "nrc-pin-btn is-compact is-pinned" : "nrc-pin-btn is-compact"}
      title={`${action} · ${label}`}
      aria-label={`${action} · ${label}`}
      aria-pressed={pinned}
      onClick={(e) => {
        e.stopPropagation();
        appStore.togglePinnedItem(tpl);
      }}
    >
      <IconPin size={13} filled={pinned} />
      {!compact && action}
    </button>
  );
}
interface CommandSearchModalProps {
  open: boolean;
  taskIndex: BuiltTaskIndex;
  statusMaps: LiveStatusMaps;
  onClose: () => void;
}

interface SearchCatalogEntry {
  tpl: string;
  label: string;
  tplLower: string;
  labelLower: string;
  haystack: string;
}

export function resolveSearchItemKeepVerdict(
  tpl: string,
  _label: string,
  fullAllocation: ItemAllocationResult,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  options?: KeepVerdictOptions,
  prepared?: PreparedKeepVerdictReservation | null
): ItemKeepVerdict {
  if (prepared) {
    return projectItemKeepVerdict(prepared, tpl);
  }
  const resolvedOptions: KeepVerdictOptions | undefined =
    options && options.hideoutLoaded === undefined && "hideoutProgress" in options
      ? {
          ...options,
          hideoutLoaded: options.hideoutProgress !== null && options.hideoutProgress !== undefined,
        }
      : options;
  return evaluateItemKeepVerdict(tpl, fullAllocation, inventoryStacks, resolvedOptions);
}

type SearchScope = "all" | "tasks" | "items" | "hideout" | "unlocks" | "ops";
const ALL_SCOPE_TASK_CAP = 8;

export function CommandSearchModal({
  open,
  taskIndex,
  statusMaps,
  onClose,
}: CommandSearchModalProps): JSX.Element | null {
  const { locale, t } = useTranslation();
  const state = useAppStore();
  const [query, setQuery] = useState("");
  const [searchScope, setSearchScope] = useState<SearchScope>("all");
  const [showAllTasksInAllScope, setShowAllTasksInAllScope] = useState(false);
  const [activeIndex, setActiveIndex] = useState(0);
  const [keyboardNavSeq, setKeyboardNavSeq] = useState(0);
  const modalRef = useRef<HTMLDivElement>(null);
  const inputRef = useRef<HTMLInputElement>(null);
  const listRef = useRef<HTMLDivElement>(null);
  const wasOpenRef = useRef(false);

  useDialogFocusTrap(open, modalRef, inputRef);

  useEffect(() => {
    if (open && !wasOpenRef.current) {
      wasOpenRef.current = true;
      setQuery("");
      setSearchScope("all");
      setShowAllTasksInAllScope(false);
      setActiveIndex(0);
      setKeyboardNavSeq(0);
    } else if (!open && wasOpenRef.current) {
      wasOpenRef.current = false;
    }
  }, [open]);

  useEffect(() => {
    if (!open) return;
    const onWindowKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        e.preventDefault();
        e.stopPropagation();
        e.stopImmediatePropagation?.();
        onClose();
      }
    };
    window.addEventListener("keydown", onWindowKeyDown, true);
    return () => window.removeEventListener("keydown", onWindowKeyDown, true);
  }, [open, onClose]);

  useEffect(() => {
    if (!open || keyboardNavSeq === 0) return;
    const activeEl = listRef.current?.querySelector(".nrc-command-item.is-active");
    if (activeEl instanceof HTMLElement) {
      activeEl.scrollIntoView({ block: "nearest" });
    }
  }, [open, activeIndex, keyboardNavSeq]);

  const allUnlockEntries = useMemo(
    () =>
      open
        ? buildUnlockSearchEntries(taskIndex, statusMaps, {
            achievementsProgress: state.achievementsProgress,
            locale,
          })
        : [],
    [open, taskIndex, statusMaps, state.achievementsProgress, locale]
  );

  const taskSearchResults = useMemo(() => {
    if (!open) return { tasks: [], topScore: 0 };
    const q = query.trim().toLowerCase();
    const list = taskIndex.allTasks;
    if (!q) {
      // Show active tasks first, then available, up to 24
      const defaultTasks = [...list]
        .sort((a, b) => {
          const statusA = getTaskStatus(a.taskId, statusMaps);
          const statusB = getTaskStatus(b.taskId, statusMaps);
          const getStatusPriority = (s: TaskStatus): number => {
            if (s === TaskStatus.Started || s === TaskStatus.AvailableForFinish) return 0;
            if (s === TaskStatus.AvailableForStart || s === TaskStatus.AvailableAfter) return 1;
            return 2;
          };
          const priorityDiff = getStatusPriority(statusA) - getStatusPriority(statusB);
          if (priorityDiff !== 0) return priorityDiff;
          return (a.minLevel ?? 999) - (b.minLevel ?? 999);
        })
        .slice(0, 24);
      return { tasks: defaultTasks, topScore: 0 };
    }

    const scored: Array<{ task: (typeof list)[number]; score: number }> = [];
    for (const task of list) {
      const title = getTaskDisplayTitle(task).toLowerCase();
      const traderName = (taskIndex.traderById.get(task.traderId)?.name ?? "").toLowerCase();
      const idLower = task.taskId.toLowerCase();

      if (title === q) {
        scored.push({ task, score: 100 });
        continue;
      }
      if (title.startsWith(q)) {
        scored.push({ task, score: 80 });
        continue;
      }
      if (title.includes(q)) {
        scored.push({ task, score: 60 });
        continue;
      }
      if (traderName.includes(q) || idLower.includes(q)) {
        scored.push({ task, score: 40 });
        continue;
      }
      const flat = taskIndex.flattenedObjectivesByTaskId.get(task.taskId) ?? [];
      const hasObjMatch = flat.some(
        ({ node }) =>
          node.conditionText?.toLowerCase().includes(q) ||
          node.map?.name?.toLowerCase().includes(q) ||
          node.requiredItems?.some((r) =>
            r.targetItemLabels?.some((l) => l.toLowerCase().includes(q))
          )
      );
      if (hasObjMatch) {
        scored.push({ task, score: 20 });
      }
    }

    scored.sort((a, b) => b.score - a.score || (a.task.minLevel ?? 99) - (b.task.minLevel ?? 99));
    const topSlice = scored.slice(0, 30);
    return {
      tasks: topSlice.map((s) => s.task),
      topScore: topSlice[0]?.score ?? 0,
    };
  }, [open, query, taskIndex, statusMaps]);

  const matches = taskSearchResults.tasks;

  const fullAllocation = useMemo(() => {
    if (!open) return null;
    return buildItemAllocations(
      taskIndex,
      statusMaps,
      state.inventoryStacks,
      state.hideoutProgress,
      {
        priorityMode: state.allocationPriority,
        sourceFilter: "all",
        nextHideoutStageOnly: false,
        includeRepeatables: state.includeRepeatablesInItems,
        repeatableTasks: state.repeatableTasks,
        includeStory: true,
        storyIndex: state.storyIndex,
        storyStatus: state.storyStatus,
        pinnedOnly: false,
        pinnedTaskIds: state.pinnedTaskIds,
        pinnedHideoutTargets: state.pinnedHideoutTargets,
        pinnedCraftIds: state.pinnedCraftIds,
      }
    );
  }, [
    open,
    taskIndex,
    statusMaps,
    state.inventoryStacks,
    state.hideoutProgress,
    state.allocationPriority,
    state.includeRepeatablesInItems,
    state.repeatableTasks,
    state.storyIndex,
    state.storyStatus,
    state.pinnedTaskIds,
    state.pinnedHideoutTargets,
    state.pinnedCraftIds,
  ]);

  const itemCatalog = useMemo<SearchCatalogEntry[]>(() => {
    if (!open) return [];
    const labelMap = buildItemLabelsByTpl(taskIndex, {
      repeatableTasks: state.repeatableTasks,
      loadout: state.loadout,
      hideoutProgress: state.hideoutProgress,
    });
    if (fullAllocation) {
      for (const group of fullAllocation.groups) {
        for (let i = 0; i < group.targetItemTpls.length; i++) {
          const tpl = group.targetItemTpls[i]?.trim().toLowerCase();
          const label = group.targetItemLabels[i]?.trim() || group.title.trim();
          if (tpl && label && !labelMap.has(tpl)) {
            labelMap.set(tpl, label);
          }
        }
      }
    }
    addCatalogLabels(labelMap, state.meta);
    return Array.from(labelMap.entries()).map(([tpl, label]) => {
      const labelLower = label.toLowerCase();
      const tplLower = tpl.toLowerCase();
      return {
        tpl,
        label,
        labelLower,
        tplLower,
        haystack: `${labelLower} ${tplLower}`,
      };
    });
  }, [
    open,
    taskIndex,
    state.repeatableTasks,
    state.loadout,
    state.hideoutProgress,
    state.meta,
    fullAllocation,
  ]);

  const preparedKeepVerdict = useMemo(() => {
    if (!open || !fullAllocation) return null;
    return prepareKeepVerdictReservation(fullAllocation, state.inventoryStacks, {
      pinnedCraftIds: state.pinnedCraftIds,
      pinnedTaskIds: state.pinnedTaskIds,
      hideoutProgress: state.hideoutProgress,
      hideoutLoaded: state.hideoutProgress !== null,
    });
  }, [
    open,
    fullAllocation,
    state.inventoryStacks,
    state.pinnedCraftIds,
    state.pinnedTaskIds,
    state.hideoutProgress,
  ]);

  const itemMatches = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q || !fullAllocation || !preparedKeepVerdict || itemCatalog.length === 0) return [];
    const tokens = q.split(/\s+/).filter(Boolean);
    const scored: Array<{
      type: "item";
      tpl: string;
      label: string;
      score: number;
    }> = [];

    for (const entry of itemCatalog) {
      if (!tokens.every((tok) => entry.haystack.includes(tok))) {
        continue;
      }
      let score = 0;
      if (entry.labelLower === q || entry.tplLower === q) score += 1000;
      else if (entry.labelLower.startsWith(q)) score += 500;
      else if (tokens.every((tok) => entry.labelLower.includes(tok))) score += 250;
      if (hasKeepVerdictDemandForTpl(preparedKeepVerdict, entry.tplLower)) score += 80;
      if (hasKeepVerdictStashForTpl(preparedKeepVerdict, entry.tplLower)) score += 40;
      scored.push({ type: "item", tpl: entry.tpl, label: entry.label, score });
    }

    scored.sort((a, b) => b.score - a.score || a.label.localeCompare(b.label));
    return scored.slice(0, 8).map((entry) => ({
      ...entry,
      verdict: resolveSearchItemKeepVerdict(
        entry.tpl,
        entry.label,
        fullAllocation,
        state.inventoryStacks,
        {
          pinnedCraftIds: state.pinnedCraftIds,
          pinnedTaskIds: state.pinnedTaskIds,
          hideoutProgress: state.hideoutProgress,
          hideoutLoaded: state.hideoutProgress !== null,
        },
        preparedKeepVerdict
      ),
      traderOffers: evaluateTraderOffersForTpls([entry.tpl], {
        traderOffers: state.meta?.traderOffers,
        taskIndex,
        statusMaps,
        traderStatusById: state.traderStatusById,
        inventoryStacks: state.inventoryStacks,
        cashBalances: state.cashBalances,
        localeCode: locale,
      }),
    }));
  }, [
    query,
    fullAllocation,
    preparedKeepVerdict,
    itemCatalog,
    state.inventoryStacks,
    state.pinnedCraftIds,
    state.pinnedTaskIds,
    state.hideoutProgress,
    state.meta?.traderOffers,
    taskIndex,
    statusMaps,
    state.traderStatusById,
    state.cashBalances,
    locale,
  ]);

  const pinnedItemTplSet = useMemo(
    () => new Set(Array.from(state.pinnedItemTpls, (tpl) => tpl.trim().toLowerCase())),
    [state.pinnedItemTpls]
  );

  const squadFirNeedsByTpl = useMemo(() => {
    const effectiveIds = getEffectiveSquadIds(
      state.selectedProfileId,
      state.squadProfileIds,
      state.fikaRaid
    );
    return buildSquadFirNeedsByTpl(filterSquadMembers(state.squadProgress, effectiveIds));
  }, [state.squadProgress, state.selectedProfileId, state.squadProfileIds, state.fikaRaid]);

  const unlockMatches = useMemo(() => {
    if (!open || !query.trim()) return [];
    return searchUnlockEntries(allUnlockEntries, query, 5);
  }, [open, allUnlockEntries, query]);

  const operationalMatches = useMemo(() => {
    if (!open) return [];
    const q = query.trim().toLowerCase();
    if (!q) return [];
    const tokens = q.split(/\s+/).filter(Boolean);
    const activeRepeatables = (state.repeatableTasks ?? []).filter(
      (rq) => isTaskActiveStatus(rq.status) || isTaskAvailableStatus(rq.status)
    );
    const scored: Array<{ task: RepeatableTaskDto; primaryMapId: string | null; score: number }> =
      [];
    for (const rq of activeRepeatables) {
      const titleLower = rq.title.toLowerCase();
      const traderLower = (rq.traderName ?? "").toLowerCase();
      const catLower = (rq.category ?? "").toLowerCase();
      const objText = rq.objectives
        .map((o) => `${o.text ?? ""} ${o.map?.name ?? ""}`)
        .join(" ")
        .toLowerCase();
      const haystack = `${titleLower} ${traderLower} ${catLower} ${rq.taskId.toLowerCase()} ${objText}`;
      if (!tokens.every((tok) => haystack.includes(tok))) continue;

      let score = 0;
      if (titleLower === q) score += 100;
      else if (titleLower.startsWith(q)) score += 80;
      else if (titleLower.includes(q)) score += 60;
      else score += 30;
      if (isTaskActiveStatus(rq.status)) score += 20;

      let primaryMapId: string | null = null;
      let fallbackMapId: string | null = null;
      for (const obj of rq.objectives ?? []) {
        const mid = extractMapIdsFromRef(obj.map).find((id) => !isNonRaidMapId(id));
        if (!mid) continue;
        if (!fallbackMapId) {
          fallbackMapId = mid;
        }
        if (obj.state !== ObjectiveProgressState.Complete) {
          primaryMapId = mid;
          break;
        }
      }
      scored.push({ task: rq, primaryMapId: primaryMapId ?? fallbackMapId, score });
    }
    scored.sort((a, b) => b.score - a.score || a.task.title.localeCompare(b.task.title));
    return scored.slice(0, 6);
  }, [open, query, state.repeatableTasks]);

  const hideoutMatches = useMemo(() => {
    if (!open) return [];
    const q = query.trim().toLowerCase();
    if (!q || !state.hideoutProgress) return [];
    const tokens = q.split(/\s+/).filter(Boolean);
    const scored: Array<{
      id: string;
      kind: "area" | "craft";
      areaType: number;
      areaName: string;
      title: string;
      subtitle: string;
      score: number;
    }> = [];

    for (const area of state.hideoutProgress.areas ?? []) {
      const nameLower = area.name.toLowerCase();
      const descLower = (area.currentStageDescription ?? "").toLowerCase();
      const haystack = `${nameLower} ${descLower} hideout`;
      if (!tokens.every((tok) => haystack.includes(tok))) continue;
      let score = 100;
      if (nameLower === q) score += 100;
      else if (nameLower.startsWith(q)) score += 80;
      else if (nameLower.includes(q)) score += 60;
      scored.push({
        id: `area-${area.type}`,
        kind: "area",
        areaType: area.type,
        areaName: area.name,
        title: area.name,
        subtitle: t("hideout.stageProgress", { current: area.currentLevel, max: area.maxLevel }),
        score,
      });
    }

    for (const recipe of state.hideoutProgress.craftRecipes ?? []) {
      const productLower = recipe.endProductLabel.toLowerCase();
      const areaLower = recipe.areaName.toLowerCase();
      const ingText = (recipe.ingredients ?? [])
        .map((i) => i.label)
        .join(" ")
        .toLowerCase();
      const haystack = `${productLower} ${areaLower} ${ingText} craft`;
      if (!tokens.every((tok) => haystack.includes(tok))) continue;
      let score = 0;
      if (productLower === q) score += 90;
      else if (productLower.startsWith(q)) score += 70;
      else if (productLower.includes(q)) score += 50;
      else score += 20;
      scored.push({
        id: `craft-${recipe.recipeId}`,
        kind: "craft",
        areaType: recipe.areaType,
        areaName: recipe.areaName,
        title: recipe.endProductLabel,
        subtitle: t("craft.stationLevel", {
          area: recipe.areaName,
          level: recipe.requiredAreaLevel,
        }),
        score,
      });
    }

    scored.sort((a, b) => b.score - a.score || a.title.localeCompare(b.title));
    return scored.slice(0, 6);
  }, [open, query, state.hideoutProgress, t]);

  const navMatches = useMemo(() => {
    if (!open) return [];
    const q = query.trim().toLowerCase();
    if (q.length < 2) return [];
    const shortcuts: Array<{
      id: string;
      label: string;
      keywords: string;
      action: () => void;
    }> = [
      {
        id: "nav-raid-prep",
        label: t("topbar.navRaidPrep"),
        keywords: "raid prep maps loadout",
        action: () => appStore.setView("raid-prep" as AppView),
      },
      {
        id: "nav-tasks",
        label: t("topbar.navTasks"),
        keywords: "tasks quests traders unlocks",
        action: () => appStore.setView("tasks" as AppView),
      },
      {
        id: "nav-tree",
        label: t("topbar.navTree"),
        keywords: "task tree graph dependencies",
        action: () => appStore.setView("tree" as AppView),
      },
      {
        id: "nav-items",
        label: `${t("topbar.navStashHideout")} · ${t("dashboard.tabItems")}`,
        keywords: "stash required items sell keep",
        action: () => appStore.setDashboardTab("items" as DashboardTab),
      },
      {
        id: "nav-hideout",
        label: `${t("topbar.navStashHideout")} · ${t("dashboard.tabHideout")}`,
        keywords: "stash hideout stations crafts",
        action: () => appStore.setDashboardTab("hideout" as DashboardTab),
      },
      {
        id: "nav-gunsmith",
        label: `${t("topbar.navStashHideout")} · ${t("dashboard.tabGunsmith")}`,
        keywords: "stash gunsmith builds weapon",
        action: () => appStore.setDashboardTab("gunsmith" as DashboardTab),
      },
      {
        id: "nav-overview",
        label: `${t("topbar.navDossier")} · ${t("dashboard.tabOverview")}`,
        keywords: "dossier overview xp level",
        action: () => appStore.setDashboardTab("overview" as DashboardTab),
      },
      // Legacy shortcut: Skills now live inside Profile Overview, and setDashboardTab("skills")
      // normalizes cleanly to the Overview tab while keeping "skills" searchable.
      {
        id: "nav-skills",
        label: `${t("topbar.navDossier")} · ${t("dashboard.tabSkills")}`,
        keywords: "dossier skills",
        action: () => appStore.setDashboardTab("skills" as DashboardTab),
      },
      {
        id: "nav-achievements",
        label: `${t("topbar.navDossier")} · ${t("dashboard.tabAchievements")}`,
        keywords: "dossier achievements",
        action: () => appStore.setDashboardTab("achievements" as DashboardTab),
      },
      {
        id: "nav-kappa",
        label: `${t("topbar.navDossier")} · ${t("dashboard.tabTradersKappa")}`,
        keywords: "dossier traders kappa collector",
        action: () => appStore.setDashboardTab("kappa" as DashboardTab),
      },
      {
        id: "nav-settings",
        label: t("topbar.navSettings"),
        keywords: "settings profile backup language",
        action: () => appStore.setView("settings" as AppView),
      },
    ];

    return shortcuts
      .filter((s) => s.label.toLowerCase().includes(q) || s.keywords.toLowerCase().includes(q))
      .slice(0, 4);
  }, [open, query, t]);

  const promoteItemsFirst = useMemo(() => {
    if (!query.trim() || itemMatches.length === 0) {
      return false;
    }
    const topItemScore = itemMatches[0]?.score ?? 0;
    const rawTaskTop = taskSearchResults.topScore;
    const comparableTaskScore =
      rawTaskTop >= 100
        ? 900
        : rawTaskTop >= 80
          ? 450
          : rawTaskTop >= 60
            ? 200
            : rawTaskTop >= 40
              ? 100
              : rawTaskTop > 0
                ? 50
                : 0;
    return topItemScore > comparableTaskScore;
  }, [query, itemMatches, taskSearchResults.topScore]);

  const hasNonTaskMatches =
    operationalMatches.length > 0 ||
    hideoutMatches.length > 0 ||
    itemMatches.length > 0 ||
    unlockMatches.length > 0;
  const effectiveScope: SearchScope =
    searchScope === "tasks" && matches.length === 0
      ? "all"
      : searchScope === "items" && itemMatches.length === 0
        ? "all"
        : searchScope === "hideout" && hideoutMatches.length === 0
          ? "all"
          : searchScope === "unlocks" && unlockMatches.length === 0
            ? "all"
            : searchScope === "ops" && operationalMatches.length === 0
              ? "all"
              : searchScope;

  const taskCapActive =
    effectiveScope === "all" &&
    hasNonTaskMatches &&
    !showAllTasksInAllScope &&
    matches.length > ALL_SCOPE_TASK_CAP;
  const visibleTasks =
    effectiveScope === "all" || effectiveScope === "tasks"
      ? taskCapActive
        ? matches.slice(0, ALL_SCOPE_TASK_CAP)
        : matches
      : [];
  const visibleOperational =
    effectiveScope === "all" || effectiveScope === "ops" ? operationalMatches : [];
  const visibleHideout =
    effectiveScope === "all" || effectiveScope === "hideout" ? hideoutMatches : [];
  const visibleItems = effectiveScope === "all" || effectiveScope === "items" ? itemMatches : [];
  const visibleUnlocks =
    effectiveScope === "all" || effectiveScope === "unlocks" ? unlockMatches : [];
  const visibleNav = effectiveScope === "all" ? navMatches : [];

  const totalItems =
    visibleTasks.length +
    visibleOperational.length +
    visibleHideout.length +
    visibleItems.length +
    visibleUnlocks.length +
    visibleNav.length;

  useEffect(() => {
    setActiveIndex(0);
  }, [totalItems, query, effectiveScope]);

  useEffect(() => {
    setShowAllTasksInAllScope(false);
  }, [query]);

  if (!open) return null;

  const openOperationalTask = (rq: RepeatableTaskDto, primaryMapId: string | null) => {
    if (primaryMapId) {
      appStore.openRaidPrepForMap(primaryMapId, {
        pinnedOnly: state.raidPrepPinnedOnly && state.pinnedTaskIds.has(rq.taskId),
        includeAvailable: isTaskAvailableStatus(rq.status) ? true : undefined,
      });
    } else if (rq.traderId) {
      appStore.openOperationalTask(rq.traderId, rq.taskId);
    } else {
      appStore.navigate({
        view: "tasks",
        mode: "trader",
        trader: rq.traderId || state.route.trader,
        task: null,
      });
    }
    onClose();
  };

  type ActiveEntry =
    | { kind: "task"; taskId: string }
    | { kind: "operational"; task: RepeatableTaskDto; primaryMapId: string | null }
    | { kind: "hideout"; areaType: number }
    | { kind: "item"; tpl: string }
    | { kind: "unlock"; taskId: string; isAchievement: boolean; achievementId?: string }
    | { kind: "nav"; action: () => void };

  const itemsStartIndex = promoteItemsFirst
    ? 0
    : visibleTasks.length + visibleOperational.length + visibleHideout.length;
  const tasksStartIndex = promoteItemsFirst ? visibleItems.length : 0;
  const operationalStartIndex = tasksStartIndex + visibleTasks.length;
  const hideoutStartIndex = operationalStartIndex + visibleOperational.length;
  const unlocksStartIndex =
    visibleTasks.length + visibleOperational.length + visibleHideout.length + visibleItems.length;
  const navStartIndex = unlocksStartIndex + visibleUnlocks.length;

  const clampedActiveIndex =
    totalItems > 0 ? Math.min(Math.max(0, activeIndex), totalItems - 1) : 0;
  const activeOptionId = totalItems > 0 ? `nrc-command-option-${clampedActiveIndex}` : undefined;

  const resolveActiveEntry = (): ActiveEntry | null => {
    if (totalItems === 0) return null;
    if (
      clampedActiveIndex >= itemsStartIndex &&
      clampedActiveIndex < itemsStartIndex + visibleItems.length
    ) {
      const item = visibleItems[clampedActiveIndex - itemsStartIndex];
      return item ? { kind: "item", tpl: item.tpl } : null;
    }
    if (
      clampedActiveIndex >= tasksStartIndex &&
      clampedActiveIndex < tasksStartIndex + visibleTasks.length
    ) {
      return {
        kind: "task",
        taskId: visibleTasks[clampedActiveIndex - tasksStartIndex]?.taskId ?? "",
      };
    }
    if (
      clampedActiveIndex >= operationalStartIndex &&
      clampedActiveIndex < operationalStartIndex + visibleOperational.length
    ) {
      const op = visibleOperational[clampedActiveIndex - operationalStartIndex];
      return op ? { kind: "operational", task: op.task, primaryMapId: op.primaryMapId } : null;
    }
    if (
      clampedActiveIndex >= hideoutStartIndex &&
      clampedActiveIndex < hideoutStartIndex + visibleHideout.length
    ) {
      const ho = visibleHideout[clampedActiveIndex - hideoutStartIndex];
      return ho ? { kind: "hideout", areaType: ho.areaType } : null;
    }
    if (
      clampedActiveIndex >= unlocksStartIndex &&
      clampedActiveIndex < unlocksStartIndex + visibleUnlocks.length
    ) {
      const unlock = visibleUnlocks[clampedActiveIndex - unlocksStartIndex];
      return unlock
        ? {
            kind: "unlock",
            taskId: unlock.taskId,
            isAchievement: unlock.sourceKind === "achievement",
            achievementId: unlock.achievementId,
          }
        : null;
    }
    if (
      clampedActiveIndex >= navStartIndex &&
      clampedActiveIndex < navStartIndex + visibleNav.length
    ) {
      const nav = visibleNav[clampedActiveIndex - navStartIndex];
      return nav ? { kind: "nav", action: nav.action } : null;
    }
    return null;
  };

  const handleKeyDown = (e: KeyboardEvent) => {
    if (e.key === "Escape") {
      e.preventDefault();
      e.stopPropagation();
      onClose();
      return;
    }
    if (e.key === "Tab") {
      e.preventDefault();
      inputRef.current?.focus();
      return;
    }
    if (e.key === "ArrowDown") {
      e.preventDefault();
      setActiveIndex((prev) => (totalItems ? (prev + 1) % totalItems : 0));
      setKeyboardNavSeq((seq) => seq + 1);
      return;
    }
    if (e.key === "ArrowUp") {
      e.preventDefault();
      setActiveIndex((prev) => (totalItems ? (prev - 1 + totalItems) % totalItems : 0));
      setKeyboardNavSeq((seq) => seq + 1);
      return;
    }
    if (e.key === "Enter" && totalItems > 0) {
      if (e.defaultPrevented || e.target !== inputRef.current) {
        return;
      }
      e.preventDefault();
      const activeEntry = resolveActiveEntry();
      if (!activeEntry) return;
      if (activeEntry.kind === "operational") {
        openOperationalTask(activeEntry.task, activeEntry.primaryMapId);
        return;
      }
      if (activeEntry.kind === "hideout") {
        appStore.openHideoutStation(activeEntry.areaType);
        onClose();
        return;
      }
      if (activeEntry.kind === "item") {
        appStore.openItemInStash(activeEntry.tpl);
        onClose();
        return;
      }
      if (activeEntry.kind === "nav") {
        activeEntry.action();
        onClose();
        return;
      }
      if (activeEntry.kind === "unlock" && activeEntry.isAchievement) {
        if (activeEntry.achievementId) {
          appStore.openAchievementInDossier(activeEntry.achievementId);
        } else {
          appStore.setDashboardTab("achievements");
        }
        onClose();
        return;
      }
      if (activeEntry.taskId) {
        if (e.shiftKey) {
          appStore.focusTaskPath(activeEntry.taskId);
        } else {
          appStore.openTaskDrawer(activeEntry.taskId);
        }
        onClose();
      }
    }
  };

  const renderVerdictPill = (verdict: ItemKeepVerdict) => {
    if (verdict.hideoutPending) {
      return (
        <span class="nrc-verdict-pill is-pending is-keep">
          {tr(t, "verdict.hideoutPending", "Hideout Pending")}
        </span>
      );
    }
    const label =
      verdict.verdict === "keep"
        ? t("verdict.chipKeep")
        : verdict.verdict === "surplus"
          ? t("verdict.chipSurplus", { count: formatNumber(verdict.surplusTotal, locale) })
          : t("verdict.chipSell");
    const cls = verdict.verdict === "safe_to_sell" ? "is-sell" : `is-${verdict.verdict}`;
    return <span class={`nrc-verdict-pill ${cls}`}>{label}</span>;
  };

  const renderItemsSection = () => {
    if (visibleItems.length === 0) return null;
    return (
      <>
        <div class="nrc-command-section-head">{t("search.itemsHeading")}</div>
        {visibleItems.map((item, iIdx) => {
          const combinedIdx = itemsStartIndex + iIdx;
          const active = combinedIdx === clampedActiveIndex;
          const squadNeeds = squadFirNeedsByTpl.get(item.tpl.trim().toLowerCase()) ?? [];
          return (
            <div
              key={`item-${item.tpl}`}
              id={`nrc-command-option-${combinedIdx}`}
              role="option"
              tabIndex={-1}
              aria-selected={active}
              class={`nrc-command-item ${item.traderOffers.length > 0 || squadNeeds.length > 0 ? "has-offers" : ""} ${active ? "is-active" : ""}`}
              onMouseEnter={() => setActiveIndex(combinedIdx)}
              onClick={() => {
                appStore.openItemInStash(item.tpl);
                onClose();
              }}
              onKeyDown={(e) => {
                if (e.target !== e.currentTarget) return;
                if (e.key === "Enter" || e.key === " ") {
                  e.preventDefault();
                  e.stopPropagation();
                  appStore.openItemInStash(item.tpl);
                  onClose();
                }
              }}
            >
              <div class="nrc-command-item-main">
                {renderVerdictPill(item.verdict)}
                <span class="nrc-command-title">{item.label}</span>
              </div>
              <div class="nrc-command-item-meta">
                {item.tpl && (
                  <WatchItemButton
                    tpl={item.tpl}
                    label={item.label}
                    pinned={pinnedItemTplSet.has(item.tpl.trim().toLowerCase())}
                    compact
                    t={t}
                  />
                )}
                {item.verdict.equippedTotal > 0 && (
                  <span class="nrc-equipped-pill nrc-mono">
                    {t("item.equippedOnPmc", {
                      count: formatNumber(item.verdict.equippedTotal, locale),
                    })}
                  </span>
                )}
                {item.verdict.totalNeeded > 0 && (
                  <span class="nrc-mono nrc-text-muted">
                    {t("dashboard.needCount", {
                      count: formatNumber(item.verdict.totalNeeded, locale),
                    })}
                  </span>
                )}
                {item.verdict.inStashTotal > 0 && (
                  <span class="nrc-mono nrc-text-secondary">
                    {t("dashboard.stashCount", {
                      count: formatNumber(item.verdict.inStashTotal, locale),
                    })}
                  </span>
                )}
              </div>
              {squadNeeds.length > 0 && (
                <div class="nrc-command-squad-needs" data-testid="search-squad-needs">
                  <span class="nrc-squad-needs-label">
                    {tr(t, "squad.searchNeedsLabel", "Squad Needs:")}
                  </span>
                  {squadNeeds.slice(0, 3).map((need) => (
                    <span
                      key={`${need.profileId}-${need.taskId}`}
                      class="nrc-squad-mate-chip"
                      style={{ borderColor: need.color }}
                    >
                      <span class="nrc-squad-chip-dot" style={{ backgroundColor: need.color }} />
                      {need.nickname} ({need.taskTitle} ×{formatNumber(need.remaining, locale)}{" "}
                      {t("common.fir")})
                    </span>
                  ))}
                  {squadNeeds.length > 3 && (
                    <span class="nrc-tag nrc-mono">
                      +{formatNumber(squadNeeds.length - 3, locale)}
                    </span>
                  )}
                </div>
              )}
              {item.traderOffers.length > 0 && (
                <div class="nrc-command-item-offers">
                  <TraderOffersBadge
                    offers={item.traderOffers}
                    cashBalances={state.cashBalances}
                    requiresFir={item.verdict.firNeeded > 0}
                    compact
                    maxVisible={2}
                    onOpenTask={(tid) => {
                      appStore.openTaskDrawer(tid);
                      onClose();
                    }}
                  />
                </div>
              )}
            </div>
          );
        })}
      </>
    );
  };

  return (
    <div
      class="nrc-modal-backdrop nrc-search-backdrop"
      onClick={(e) => {
        if (e.target === e.currentTarget) {
          onClose();
        }
      }}
      onKeyDown={handleKeyDown}
      role="dialog"
      aria-modal="true"
      aria-label={t("search.dialogAria")}
    >
      <div ref={modalRef} tabIndex={-1} class="nrc-command-modal">
        <div class="nrc-command-input-row">
          <IconSearch size={16} />
          <input
            ref={inputRef}
            type="text"
            role="combobox"
            aria-expanded="true"
            aria-autocomplete="list"
            aria-controls="nrc-command-listbox"
            aria-activedescendant={activeOptionId}
            class="nrc-command-input"
            placeholder={t("search.placeholder")}
            value={query}
            onInput={(e) => setQuery(e.currentTarget.value)}
          />
          <kbd class="nrc-kbd">Esc</kbd>
        </div>

        {query.trim().length > 0 && hasNonTaskMatches && (
          <div class="nrc-command-scope-bar" role="group" aria-label={t("search.dialogAria")}>
            {(
              [
                {
                  id: "all" as const,
                  label: tr(t, "search.scopeAll", "All"),
                  count:
                    matches.length +
                    itemMatches.length +
                    hideoutMatches.length +
                    unlockMatches.length +
                    operationalMatches.length,
                },
                {
                  id: "tasks" as const,
                  label: tr(t, "search.scopeTasks", "Tasks"),
                  count: matches.length,
                },
                {
                  id: "items" as const,
                  label: tr(t, "search.scopeItems", "Items"),
                  count: itemMatches.length,
                },
                {
                  id: "hideout" as const,
                  label: tr(t, "search.scopeHideout", "Hideout"),
                  count: hideoutMatches.length,
                },
                {
                  id: "unlocks" as const,
                  label: tr(t, "search.scopeUnlocks", "Unlocks"),
                  count: unlockMatches.length,
                },
                {
                  id: "ops" as const,
                  label: tr(t, "search.scopeOps", "Dailies"),
                  count: operationalMatches.length,
                },
              ] as const
            )
              .filter((scope) => scope.id === "all" || scope.count > 0)
              .map((scope) => (
                <button
                  key={scope.id}
                  type="button"
                  class={`nrc-command-scope-pill ${effectiveScope === scope.id ? "is-active" : ""}`}
                  aria-pressed={effectiveScope === scope.id}
                  onClick={() => {
                    setSearchScope(scope.id);
                    inputRef.current?.focus();
                  }}
                >
                  <span>{scope.label}</span>
                  <span class="nrc-mono">{formatNumber(scope.count, locale)}</span>
                </button>
              ))}
          </div>
        )}

        <div id="nrc-command-listbox" class="nrc-command-results" role="listbox" ref={listRef}>
          {totalItems === 0 ? (
            <div class="nrc-empty-inline">
              {tr(t, "search.noResultsAll", 'No tasks, items, or stations match "{query}".', {
                query,
              })}
            </div>
          ) : (
            <>
              {promoteItemsFirst && renderItemsSection()}

              {promoteItemsFirst && visibleTasks.length > 0 && (
                <div class="nrc-command-section-head">{t("topbar.navTasks")}</div>
              )}

              {visibleTasks.map((task, idx) => {
                const trader = taskIndex.traderById.get(task.traderId);
                const color = taskIndex.traderColorById.get(task.traderId) ?? "#64748b";
                const status = getTaskStatus(task.taskId, statusMaps);
                const isKappa = taskIndex.kappaRequiredIds.has(task.taskId);
                const combinedIdx = tasksStartIndex + idx;
                const active = combinedIdx === clampedActiveIndex;
                return (
                  <div
                    key={task.taskId}
                    id={`nrc-command-option-${combinedIdx}`}
                    role="option"
                    tabIndex={-1}
                    aria-selected={active}
                    class={`nrc-command-item ${active ? "is-active" : ""}`}
                    onMouseEnter={() => setActiveIndex(combinedIdx)}
                    onClick={() => {
                      appStore.openTaskDrawer(task.taskId);
                      onClose();
                    }}
                    onKeyDown={(e) => {
                      if (e.target !== e.currentTarget) return;
                      if (e.key === "Enter" || e.key === " ") {
                        e.preventDefault();
                        e.stopPropagation();
                        if (e.key === "Enter" && e.shiftKey) {
                          appStore.focusTaskPath(task.taskId);
                        } else {
                          appStore.openTaskDrawer(task.taskId);
                        }
                        onClose();
                      }
                    }}
                  >
                    <div class="nrc-command-item-main">
                      <span class="nrc-trader-dot" style={{ backgroundColor: color }} />
                      <span class="nrc-command-title">{getTaskDisplayTitle(task)}</span>
                      {isKappa && <span class="nrc-tag nrc-tag-kappa">{t("common.kappa")}</span>}
                      {task.isModded && (
                        <span class="nrc-tag nrc-tag-modded">{t("common.modded")}</span>
                      )}
                      <EventCategoryBadge event={task.event} compact />
                    </div>
                    <div class="nrc-command-item-meta">
                      <span class="nrc-text-secondary">{trader?.name ?? task.traderId}</span>
                      {task.minLevel !== null && (
                        <span class="nrc-mono nrc-text-muted">
                          {t("common.levelPlus", { level: task.minLevel })}
                        </span>
                      )}
                      <TaskStatusBadge status={status} compact />
                      <button
                        type="button"
                        tabIndex={-1}
                        class="nrc-btn-ghost-xs"
                        title={t("search.focusPathTitle")}
                        onClick={(e) => {
                          e.stopPropagation();
                          appStore.focusTaskPath(task.taskId);
                          onClose();
                        }}
                      >
                        {t("common.path")}
                      </button>
                    </div>
                  </div>
                );
              })}

              {taskCapActive && (
                <div class="nrc-command-more-row">
                  <button
                    type="button"
                    class="nrc-btn nrc-btn-xs"
                    onClick={() => {
                      setShowAllTasksInAllScope(true);
                      inputRef.current?.focus();
                    }}
                  >
                    {tr(t, "search.showAllTasks", "Show all {count} tasks", {
                      count: formatNumber(matches.length, locale),
                    })}
                  </button>
                </div>
              )}

              {visibleOperational.length > 0 && (
                <>
                  <div class="nrc-command-section-head">{t("search.operationalHeading")}</div>
                  {visibleOperational.map((op, oIdx) => {
                    const combinedIdx = operationalStartIndex + oIdx;
                    const active = combinedIdx === clampedActiveIndex;
                    return (
                      <div
                        key={`op-${op.task.taskId}`}
                        id={`nrc-command-option-${combinedIdx}`}
                        role="option"
                        tabIndex={-1}
                        aria-selected={active}
                        class={`nrc-command-item ${active ? "is-active" : ""}`}
                        onMouseEnter={() => setActiveIndex(combinedIdx)}
                        onClick={() => openOperationalTask(op.task, op.primaryMapId)}
                        onKeyDown={(e) => {
                          if (e.target !== e.currentTarget) return;
                          if (e.key === "Enter" || e.key === " ") {
                            e.preventDefault();
                            e.stopPropagation();
                            openOperationalTask(op.task, op.primaryMapId);
                          }
                        }}
                      >
                        <div class="nrc-command-item-main">
                          <RepeatableCategoryBadge category={op.task.category} compact />
                          <span class="nrc-command-title">{op.task.title}</span>
                        </div>
                        <div class="nrc-command-item-meta">
                          <span class="nrc-text-secondary">{op.task.traderName}</span>
                          {op.primaryMapId && (
                            <span class="nrc-tag">
                              {taskIndex.mapById.get(op.primaryMapId)?.name ?? op.primaryMapId}
                            </span>
                          )}
                          <TaskStatusBadge status={op.task.status} compact />
                        </div>
                      </div>
                    );
                  })}
                </>
              )}

              {visibleHideout.length > 0 && (
                <>
                  <div class="nrc-command-section-head">{t("search.hideoutHeading")}</div>
                  {visibleHideout.map((ho, hIdx) => {
                    const combinedIdx = hideoutStartIndex + hIdx;
                    const active = combinedIdx === clampedActiveIndex;
                    return (
                      <div
                        key={ho.id}
                        id={`nrc-command-option-${combinedIdx}`}
                        role="option"
                        tabIndex={-1}
                        aria-selected={active}
                        class={`nrc-command-item ${active ? "is-active" : ""}`}
                        onMouseEnter={() => setActiveIndex(combinedIdx)}
                        onClick={() => {
                          appStore.openHideoutStation(ho.areaType);
                          onClose();
                        }}
                        onKeyDown={(e) => {
                          if (e.target !== e.currentTarget) return;
                          if (e.key === "Enter" || e.key === " ") {
                            e.preventDefault();
                            e.stopPropagation();
                            appStore.openHideoutStation(ho.areaType);
                            onClose();
                          }
                        }}
                      >
                        <div class="nrc-command-item-main">
                          <span class="nrc-reward-type">
                            {ho.kind === "craft"
                              ? t("dashboard.craftSourceTag")
                              : t("objectiveType.hideout")}
                          </span>
                          <span class="nrc-command-title">{ho.title}</span>
                        </div>
                        <div class="nrc-command-item-meta">
                          <span class="nrc-text-secondary nrc-mono">{ho.subtitle}</span>
                        </div>
                      </div>
                    );
                  })}
                </>
              )}

              {!promoteItemsFirst && renderItemsSection()}

              {visibleUnlocks.length > 0 && (
                <>
                  <div class="nrc-command-section-head">{t("search.unlocksHeading")}</div>
                  {visibleUnlocks.map((unlock, uIdx) => {
                    const combinedIdx = unlocksStartIndex + uIdx;
                    const active = combinedIdx === clampedActiveIndex;
                    const color = taskIndex.traderColorById.get(unlock.traderId) ?? "#64748b";
                    const isOnAccept = unlock.stage?.trim().toLowerCase() === "started";
                    const isAchievement = unlock.sourceKind === "achievement";

                    return (
                      <div
                        key={unlock.id}
                        id={`nrc-command-option-${combinedIdx}`}
                        role="option"
                        tabIndex={-1}
                        aria-selected={active}
                        class={`nrc-command-item ${active ? "is-active" : ""}`}
                        onMouseEnter={() => setActiveIndex(combinedIdx)}
                        onClick={() => {
                          if (isAchievement) {
                            if (unlock.achievementId) {
                              appStore.openAchievementInDossier(unlock.achievementId);
                            } else {
                              appStore.setDashboardTab("achievements");
                            }
                          } else {
                            appStore.openTaskDrawer(unlock.taskId);
                          }
                          onClose();
                        }}
                        onKeyDown={(e) => {
                          if (e.target !== e.currentTarget) return;
                          if (e.key === "Enter" || e.key === " ") {
                            e.preventDefault();
                            e.stopPropagation();
                            if (isAchievement) {
                              if (unlock.achievementId) {
                                appStore.openAchievementInDossier(unlock.achievementId);
                              } else {
                                appStore.setDashboardTab("achievements");
                              }
                            } else if (e.key === "Enter" && e.shiftKey) {
                              appStore.focusTaskPath(unlock.taskId);
                            } else {
                              appStore.openTaskDrawer(unlock.taskId);
                            }
                            onClose();
                          }
                        }}
                      >
                        <div class="nrc-command-item-main">
                          <span class="nrc-reward-type">
                            {formatRewardTypeLabel(unlock.rewardType, locale)}
                          </span>
                          <span class="nrc-command-title">{unlock.label}</span>
                          {isOnAccept && (
                            <span class="nrc-reward-stage">{t("reward.onAccept")}</span>
                          )}
                        </div>
                        <div class="nrc-command-item-meta">
                          <span class="nrc-trader-inline nrc-text-secondary">
                            <span class="nrc-trader-dot" style={{ backgroundColor: color }} />
                            <span>{unlock.taskTitle}</span>
                          </span>
                          <TaskStatusBadge status={unlock.taskStatus} compact />
                          {!isAchievement && unlock.taskId && (
                            <button
                              type="button"
                              tabIndex={-1}
                              class="nrc-btn-ghost-xs"
                              title={t("search.focusPathTitle")}
                              onClick={(e) => {
                                e.stopPropagation();
                                appStore.focusTaskPath(unlock.taskId);
                                onClose();
                              }}
                            >
                              {t("common.path")}
                            </button>
                          )}
                        </div>
                      </div>
                    );
                  })}
                </>
              )}
              {visibleNav.length > 0 && (
                <>
                  <div class="nrc-command-section-head">{t("topbar.navLabel")}</div>
                  {visibleNav.map((nav, nIdx) => {
                    const combinedIdx = navStartIndex + nIdx;
                    const active = combinedIdx === clampedActiveIndex;
                    return (
                      <div
                        key={nav.id}
                        id={`nrc-command-option-${combinedIdx}`}
                        role="option"
                        tabIndex={-1}
                        aria-selected={active}
                        class={`nrc-command-item ${active ? "is-active" : ""}`}
                        onMouseEnter={() => setActiveIndex(combinedIdx)}
                        onClick={() => {
                          nav.action();
                          onClose();
                        }}
                        onKeyDown={(e) => {
                          if (e.target !== e.currentTarget) return;
                          if (e.key === "Enter" || e.key === " ") {
                            e.preventDefault();
                            e.stopPropagation();
                            nav.action();
                            onClose();
                          }
                        }}
                      >
                        <div class="nrc-command-item-main">
                          <span class="nrc-command-title">{nav.label}</span>
                        </div>
                      </div>
                    );
                  })}
                </>
              )}
            </>
          )}
        </div>

        <div class="nrc-command-footer">
          <span>
            <kbd class="nrc-kbd">Enter</kbd> {t("search.footerOpen")}
          </span>
          <span>
            <kbd class="nrc-kbd">Shift+Enter</kbd> {t("search.footerFocus")}
          </span>
          <span>
            <kbd class="nrc-kbd">↑ ↓</kbd> {t("search.footerNav")}
          </span>
        </div>
      </div>
    </div>
  );
}
