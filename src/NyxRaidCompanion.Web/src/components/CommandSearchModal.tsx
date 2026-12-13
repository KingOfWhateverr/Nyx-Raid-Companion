import type { JSX } from "preact";
import { useEffect, useMemo, useRef, useState } from "preact/hooks";
import {
  evaluateGroupKeepVerdict,
  evaluateItemKeepVerdict,
  type ItemKeepVerdict,
} from "../domain/hideoutIntel";
import {
  buildItemAllocations,
  type ItemAllocationGroup,
  type ItemAllocationResult,
} from "../domain/itemAllocation";
import { buildItemLabelsByTpl } from "../domain/liveLoadout";
import { buildUnlockSearchEntries, searchUnlockEntries } from "../domain/progressionIntel";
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
import { formatNumber } from "../i18n";
import { formatRewardTypeLabel } from "../i18n/labels";
import { useTranslation } from "../i18n/useTranslation";
import type { AppView, DashboardTab } from "../state/router";
import { appStore, useAppStore } from "../state/store";
import type { RepeatableTaskDto, RequiredItemInventoryStackDto } from "../types/api";
import { IconSearch } from "./Icons";
import { EventCategoryBadge, RepeatableCategoryBadge, TaskStatusBadge } from "./StatusViews";
import { TraderOffersBadge } from "./TraderOffersBadge";

interface CommandSearchModalProps {
  open: boolean;
  taskIndex: BuiltTaskIndex;
  statusMaps: LiveStatusMaps;
  onClose: () => void;
}

export function resolveSearchItemKeepVerdict(
  tpl: string,
  label: string,
  fullAllocation: ItemAllocationResult,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined
): ItemKeepVerdict {
  const normTpl = tpl.trim().toLowerCase();
  const normLabel = label.trim().toLowerCase();
  const matchingGroups: ItemAllocationGroup[] = [];

  if (normTpl) {
    for (const group of fullAllocation.groups) {
      if (group.targetItemTpls.some((t) => t.trim().toLowerCase() === normTpl)) {
        matchingGroups.push(group);
      }
    }
  }

  if (matchingGroups.length === 0) {
    return evaluateItemKeepVerdict(tpl, fullAllocation, inventoryStacks);
  }

  if (matchingGroups.length === 1) {
    return evaluateGroupKeepVerdict(matchingGroups[0], fullAllocation, inventoryStacks);
  }

  const prioritized = [...matchingGroups].sort((a, b) => {
    const aExact = a.title.trim().toLowerCase() === normLabel ? 0 : 1;
    const bExact = b.title.trim().toLowerCase() === normLabel ? 0 : 1;
    if (aExact !== bExact) return aExact - bExact;
    const aSingle = a.targetItemTpls.length === 1 ? 0 : 1;
    const bSingle = b.targetItemTpls.length === 1 ? 0 : 1;
    if (aSingle !== bSingle) return aSingle - bSingle;
    return b.totalNeeded - a.totalNeeded;
  });

  const verdicts = prioritized.map((g) =>
    evaluateGroupKeepVerdict(g, fullAllocation, inventoryStacks)
  );
  const primary = verdicts[0];

  // Conservative multi-group fallback: never advise selling if any matching group needs to keep copies.
  const keepMatch = verdicts.find((v) => v.verdict === "keep");
  if (keepMatch && primary.verdict !== "keep") {
    return keepMatch;
  }

  const surplusMatches = verdicts.filter((v) => v.verdict === "surplus");
  if (surplusMatches.length > 0 && primary.verdict === "safe_to_sell") {
    return surplusMatches.reduce((best, cur) =>
      cur.surplusTotal < best.surplusTotal ? cur : best
    );
  }

  return primary;
}

export function CommandSearchModal({
  open,
  taskIndex,
  statusMaps,
  onClose,
}: CommandSearchModalProps): JSX.Element | null {
  const { locale, t } = useTranslation();
  const state = useAppStore();
  const [query, setQuery] = useState("");
  const [activeIndex, setActiveIndex] = useState(0);
  const [keyboardNavSeq, setKeyboardNavSeq] = useState(0);
  const inputRef = useRef<HTMLInputElement>(null);
  const listRef = useRef<HTMLDivElement>(null);
  const prevFocusedRef = useRef<HTMLElement | null>(null);
  const wasOpenRef = useRef(false);

  useEffect(() => {
    if (open && !wasOpenRef.current) {
      wasOpenRef.current = true;
      prevFocusedRef.current =
        document.activeElement instanceof HTMLElement ? document.activeElement : null;
      setQuery("");
      setActiveIndex(0);
      setKeyboardNavSeq(0);
      const timer = window.setTimeout(() => inputRef.current?.focus(), 10);
      return () => window.clearTimeout(timer);
    }
    if (!open && wasOpenRef.current) {
      wasOpenRef.current = false;
      const prev = prevFocusedRef.current;
      prevFocusedRef.current = null;
      if (prev?.isConnected) {
        window.setTimeout(() => {
          const drawerEl = document.querySelector(".nrc-drawer-backdrop");
          if (prev.isConnected && (!drawerEl || drawerEl.contains(prev))) {
            prev.focus();
          }
        }, 0);
      }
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
    () => buildUnlockSearchEntries(taskIndex, statusMaps),
    [taskIndex, statusMaps]
  );

  const matches = useMemo(() => {
    const q = query.trim().toLowerCase();
    const list = taskIndex.allTasks;
    if (!q) {
      // Show active tasks first, then available, up to 24
      return [...list]
        .sort((a, b) => {
          const sA = getTaskStatus(a.taskId, statusMaps);
          const sB = getTaskStatus(b.taskId, statusMaps);
          const prio = (s: number) => (s === 2 || s === 3 ? 0 : s === 1 || s === 9 ? 1 : 2);
          const pDiff = prio(sA) - prio(sB);
          if (pDiff !== 0) return pDiff;
          return (a.minLevel ?? 999) - (b.minLevel ?? 999);
        })
        .slice(0, 24);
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
    return scored.slice(0, 30).map((s) => s.task);
  }, [query, taskIndex, statusMaps]);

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
        includeRepeatables: true,
        repeatableTasks: state.repeatableTasks,
        pinnedOnly: false,
      }
    );
  }, [
    open,
    taskIndex,
    statusMaps,
    state.inventoryStacks,
    state.hideoutProgress,
    state.allocationPriority,
    state.repeatableTasks,
  ]);

  const itemCatalog = useMemo(() => {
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
    return Array.from(labelMap.entries()).map(([tpl, label]) => ({ tpl, label }));
  }, [
    open,
    taskIndex,
    state.repeatableTasks,
    state.loadout,
    state.hideoutProgress,
    fullAllocation,
  ]);

  const itemMatches = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q || !fullAllocation || itemCatalog.length === 0) return [];
    const tokens = q.split(/\s+/).filter(Boolean);
    const scored: Array<{
      type: "item";
      tpl: string;
      label: string;
      verdict: ItemKeepVerdict;
      score: number;
    }> = [];

    for (const entry of itemCatalog) {
      const labelLower = entry.label.toLowerCase();
      const tplLower = entry.tpl.toLowerCase();
      const haystack = `${labelLower} ${tplLower}`;
      if (!tokens.every((tok) => haystack.includes(tok))) {
        continue;
      }
      const verdict = resolveSearchItemKeepVerdict(
        entry.tpl,
        entry.label,
        fullAllocation,
        state.inventoryStacks
      );
      let score = 0;
      if (labelLower === q || tplLower === q) score += 1000;
      else if (labelLower.startsWith(q)) score += 500;
      else if (tokens.every((tok) => labelLower.includes(tok))) score += 250;
      if (verdict.totalNeeded > 0) score += 80;
      if (verdict.inStashTotal > 0) score += 40;
      scored.push({ type: "item", tpl: entry.tpl, label: entry.label, verdict, score });
    }

    scored.sort((a, b) => b.score - a.score || a.label.localeCompare(b.label));
    return scored.slice(0, 8).map((entry) => ({
      ...entry,
      traderOffers: evaluateTraderOffersForTpls([entry.tpl], {
        traderOffers: state.meta?.traderOffers,
        taskIndex,
        statusMaps,
        traderStatusById: state.traderStatusById,
        inventoryStacks: state.inventoryStacks,
        localeCode: locale,
      }),
    }));
  }, [
    query,
    fullAllocation,
    itemCatalog,
    state.inventoryStacks,
    state.meta?.traderOffers,
    taskIndex,
    statusMaps,
    state.traderStatusById,
    locale,
  ]);

  const unlockMatches = useMemo(() => {
    if (!query.trim()) return [];
    return searchUnlockEntries(allUnlockEntries, query, 5);
  }, [allUnlockEntries, query]);

  const operationalMatches = useMemo(() => {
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
      for (const obj of rq.objectives ?? []) {
        const mid = extractMapIdsFromRef(obj.map).find((id) => !isNonRaidMapId(id));
        if (mid) {
          primaryMapId = mid;
          break;
        }
      }
      scored.push({ task: rq, primaryMapId, score });
    }
    scored.sort((a, b) => b.score - a.score || a.task.title.localeCompare(b.task.title));
    return scored.slice(0, 6);
  }, [query, state.repeatableTasks]);

  const hideoutMatches = useMemo(() => {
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
  }, [query, state.hideoutProgress, t]);

  const navMatches = useMemo(() => {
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
  }, [query, t]);

  const totalItems =
    matches.length +
    operationalMatches.length +
    hideoutMatches.length +
    itemMatches.length +
    unlockMatches.length +
    navMatches.length;

  useEffect(() => {
    setActiveIndex(0);
  }, [totalItems, query]);

  if (!open) return null;

  const openOperationalTask = (rq: RepeatableTaskDto, primaryMapId: string | null) => {
    if (primaryMapId) {
      appStore.openRaidPrepForMap(primaryMapId);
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

  const resolveActiveEntry = (): ActiveEntry | null => {
    let offset = 0;
    if (activeIndex < offset + matches.length) {
      return { kind: "task", taskId: matches[activeIndex - offset]?.taskId ?? "" };
    }
    offset += matches.length;
    if (activeIndex < offset + operationalMatches.length) {
      const op = operationalMatches[activeIndex - offset];
      return op ? { kind: "operational", task: op.task, primaryMapId: op.primaryMapId } : null;
    }
    offset += operationalMatches.length;
    if (activeIndex < offset + hideoutMatches.length) {
      const ho = hideoutMatches[activeIndex - offset];
      return ho ? { kind: "hideout", areaType: ho.areaType } : null;
    }
    offset += hideoutMatches.length;
    if (activeIndex < offset + itemMatches.length) {
      const item = itemMatches[activeIndex - offset];
      return item ? { kind: "item", tpl: item.tpl } : null;
    }
    offset += itemMatches.length;
    if (activeIndex < offset + unlockMatches.length) {
      const unlock = unlockMatches[activeIndex - offset];
      return unlock
        ? {
            kind: "unlock",
            taskId: unlock.taskId,
            isAchievement: unlock.sourceKind === "achievement",
            achievementId: unlock.achievementId,
          }
        : null;
    }
    offset += unlockMatches.length;
    if (activeIndex < offset + navMatches.length) {
      const nav = navMatches[activeIndex - offset];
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
    const label =
      verdict.verdict === "keep"
        ? t("verdict.chipKeep")
        : verdict.verdict === "surplus"
          ? t("verdict.chipSurplus", { count: formatNumber(verdict.surplusTotal, locale) })
          : t("verdict.chipSell");
    const cls = verdict.verdict === "safe_to_sell" ? "is-sell" : `is-${verdict.verdict}`;
    return <span class={`nrc-verdict-pill ${cls}`}>{label}</span>;
  };

  return (
    <div
      class="nrc-modal-backdrop"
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
      <div class="nrc-command-modal">
        <div class="nrc-command-input-row">
          <IconSearch size={16} />
          <input
            ref={inputRef}
            type="text"
            class="nrc-command-input"
            placeholder={t("search.placeholder")}
            value={query}
            onInput={(e) => setQuery(e.currentTarget.value)}
          />
          <kbd class="nrc-kbd">Esc</kbd>
        </div>

        <div class="nrc-command-results" role="listbox" ref={listRef}>
          {totalItems === 0 ? (
            <div class="nrc-empty-inline">{t("search.noMatches", { query })}</div>
          ) : (
            <>
              {matches.map((task, idx) => {
                const trader = taskIndex.traderById.get(task.traderId);
                const color = taskIndex.traderColorById.get(task.traderId) ?? "#64748b";
                const status = getTaskStatus(task.taskId, statusMaps);
                const isKappa = taskIndex.kappaRequiredIds.has(task.taskId);
                const active = idx === activeIndex;
                return (
                  <div
                    key={task.taskId}
                    role="option"
                    tabIndex={-1}
                    aria-selected={active}
                    class={`nrc-command-item ${active ? "is-active" : ""}`}
                    onMouseEnter={() => setActiveIndex(idx)}
                    onClick={() => {
                      appStore.openTaskDrawer(task.taskId);
                      onClose();
                    }}
                    onKeyDown={(e) => {
                      if (e.key === "Enter" || e.key === " ") {
                        e.preventDefault();
                        appStore.openTaskDrawer(task.taskId);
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

              {operationalMatches.length > 0 && (
                <>
                  <div class="nrc-command-section-head">{t("search.operationalHeading")}</div>
                  {operationalMatches.map((op, oIdx) => {
                    const combinedIdx = matches.length + oIdx;
                    const active = combinedIdx === activeIndex;
                    return (
                      <div
                        key={`op-${op.task.taskId}`}
                        role="option"
                        tabIndex={-1}
                        aria-selected={active}
                        class={`nrc-command-item ${active ? "is-active" : ""}`}
                        onMouseEnter={() => setActiveIndex(combinedIdx)}
                        onClick={() => openOperationalTask(op.task, op.primaryMapId)}
                        onKeyDown={(e) => {
                          if (e.key === "Enter" || e.key === " ") {
                            e.preventDefault();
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

              {hideoutMatches.length > 0 && (
                <>
                  <div class="nrc-command-section-head">{t("search.hideoutHeading")}</div>
                  {hideoutMatches.map((ho, hIdx) => {
                    const combinedIdx = matches.length + operationalMatches.length + hIdx;
                    const active = combinedIdx === activeIndex;
                    return (
                      <div
                        key={ho.id}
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
                          if (e.key === "Enter" || e.key === " ") {
                            e.preventDefault();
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

              {itemMatches.length > 0 && (
                <>
                  <div class="nrc-command-section-head">{t("search.itemsHeading")}</div>
                  {itemMatches.map((item, iIdx) => {
                    const combinedIdx =
                      matches.length + operationalMatches.length + hideoutMatches.length + iIdx;
                    const active = combinedIdx === activeIndex;
                    return (
                      <div
                        key={`item-${item.tpl}`}
                        role="option"
                        tabIndex={-1}
                        aria-selected={active}
                        class={`nrc-command-item ${item.traderOffers.length > 0 ? "has-offers" : ""} ${active ? "is-active" : ""}`}
                        onMouseEnter={() => setActiveIndex(combinedIdx)}
                        onClick={() => {
                          appStore.openItemInStash(item.tpl);
                          onClose();
                        }}
                        onKeyDown={(e) => {
                          if (e.key === "Enter" || e.key === " ") {
                            e.preventDefault();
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
                        {item.traderOffers.length > 0 && (
                          <div class="nrc-command-item-offers">
                            <TraderOffersBadge
                              offers={item.traderOffers}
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
              )}

              {unlockMatches.length > 0 && (
                <>
                  <div class="nrc-command-section-head">{t("search.unlocksHeading")}</div>
                  {unlockMatches.map((unlock, uIdx) => {
                    const combinedIdx =
                      matches.length +
                      operationalMatches.length +
                      hideoutMatches.length +
                      itemMatches.length +
                      uIdx;
                    const active = combinedIdx === activeIndex;
                    const color = taskIndex.traderColorById.get(unlock.traderId) ?? "#64748b";
                    const isOnAccept = unlock.stage?.trim().toLowerCase() === "started";
                    const isAchievement = unlock.sourceKind === "achievement";

                    return (
                      <div
                        key={unlock.id}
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
                          if (e.key === "Enter" || e.key === " ") {
                            e.preventDefault();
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
                          <button
                            type="button"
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
                        </div>
                      </div>
                    );
                  })}
                </>
              )}
              {navMatches.length > 0 && (
                <>
                  <div class="nrc-command-section-head">{t("topbar.navLabel")}</div>
                  {navMatches.map((nav, nIdx) => {
                    const combinedIdx =
                      matches.length +
                      operationalMatches.length +
                      hideoutMatches.length +
                      itemMatches.length +
                      unlockMatches.length +
                      nIdx;
                    const active = combinedIdx === activeIndex;
                    return (
                      <div
                        key={nav.id}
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
                          if (e.key === "Enter" || e.key === " ") {
                            e.preventDefault();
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
