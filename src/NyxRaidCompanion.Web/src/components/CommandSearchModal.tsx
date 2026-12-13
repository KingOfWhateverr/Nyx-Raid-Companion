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
  type BuiltQuestIndex,
  getQuestDisplayTitle,
  getQuestStatus,
  type LiveStatusMaps,
} from "../domain/questIndex";
import { evaluateTraderOffersForTpls } from "../domain/traderOffers";
import { formatNumber } from "../i18n";
import { formatRewardTypeLabel } from "../i18n/labels";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, useAppStore } from "../state/store";
import type { RequiredItemInventoryStackDto } from "../types/api";
import { IconSearch } from "./Icons";
import { EventCategoryBadge, QuestStatusBadge } from "./StatusViews";
import { TraderOffersBadge } from "./TraderOffersBadge";

interface CommandSearchModalProps {
  open: boolean;
  questIndex: BuiltQuestIndex;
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
  questIndex,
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
    () => buildUnlockSearchEntries(questIndex, statusMaps),
    [questIndex, statusMaps]
  );

  const matches = useMemo(() => {
    const q = query.trim().toLowerCase();
    const list = questIndex.allQuests;
    if (!q) {
      // Show active quests first, then available, up to 24
      return [...list]
        .sort((a, b) => {
          const sA = getQuestStatus(a.questId, statusMaps);
          const sB = getQuestStatus(b.questId, statusMaps);
          const prio = (s: number) => (s === 2 || s === 3 ? 0 : s === 1 || s === 9 ? 1 : 2);
          const pDiff = prio(sA) - prio(sB);
          if (pDiff !== 0) return pDiff;
          return (a.minLevel ?? 999) - (b.minLevel ?? 999);
        })
        .slice(0, 24);
    }

    const scored: Array<{ quest: (typeof list)[number]; score: number }> = [];
    for (const quest of list) {
      const title = getQuestDisplayTitle(quest).toLowerCase();
      const traderName = (questIndex.traderById.get(quest.traderId)?.name ?? "").toLowerCase();
      const idLower = quest.questId.toLowerCase();

      if (title === q) {
        scored.push({ quest, score: 100 });
        continue;
      }
      if (title.startsWith(q)) {
        scored.push({ quest, score: 80 });
        continue;
      }
      if (title.includes(q)) {
        scored.push({ quest, score: 60 });
        continue;
      }
      if (traderName.includes(q) || idLower.includes(q)) {
        scored.push({ quest, score: 40 });
        continue;
      }
      const flat = questIndex.flattenedObjectivesByQuestId.get(quest.questId) ?? [];
      const hasObjMatch = flat.some(
        ({ node }) =>
          node.conditionText?.toLowerCase().includes(q) ||
          node.map?.name?.toLowerCase().includes(q) ||
          node.requiredItems?.some((r) =>
            r.targetItemLabels?.some((l) => l.toLowerCase().includes(q))
          )
      );
      if (hasObjMatch) {
        scored.push({ quest, score: 20 });
      }
    }

    scored.sort((a, b) => b.score - a.score || (a.quest.minLevel ?? 99) - (b.quest.minLevel ?? 99));
    return scored.slice(0, 30).map((s) => s.quest);
  }, [query, questIndex, statusMaps]);

  const fullAllocation = useMemo(() => {
    if (!open) return null;
    return buildItemAllocations(
      questIndex,
      statusMaps,
      state.inventoryStacks,
      state.hideoutProgress,
      {
        priorityMode: state.allocationPriority,
        sourceFilter: "all",
        nextHideoutStageOnly: false,
        includeRepeatables: true,
        repeatableQuests: state.repeatableQuests,
        pinnedOnly: false,
      }
    );
  }, [
    open,
    questIndex,
    statusMaps,
    state.inventoryStacks,
    state.hideoutProgress,
    state.allocationPriority,
    state.repeatableQuests,
  ]);

  const itemCatalog = useMemo(() => {
    if (!open) return [];
    const labelMap = buildItemLabelsByTpl(questIndex, {
      repeatableQuests: state.repeatableQuests,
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
    questIndex,
    state.repeatableQuests,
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
        questIndex,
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
    questIndex,
    statusMaps,
    state.traderStatusById,
    locale,
  ]);

  const unlockMatches = useMemo(() => {
    if (!query.trim()) return [];
    return searchUnlockEntries(allUnlockEntries, query, 5);
  }, [allUnlockEntries, query]);

  const totalItems = matches.length + itemMatches.length + unlockMatches.length;

  useEffect(() => {
    setActiveIndex(0);
  }, [totalItems, query]);

  if (!open) return null;

  const activeEntry =
    activeIndex < matches.length
      ? { kind: "quest" as const, questId: matches[activeIndex]?.questId ?? "" }
      : activeIndex < matches.length + itemMatches.length
        ? { kind: "item" as const }
        : {
            kind: "unlock" as const,
            questId:
              unlockMatches[activeIndex - matches.length - itemMatches.length]?.questId ?? "",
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
      if (activeEntry.kind === "item") {
        appStore.setDashboardTab("items");
        onClose();
        return;
      }
      if (activeEntry.questId) {
        if (e.shiftKey) {
          appStore.focusQuestPath(activeEntry.questId);
        } else {
          appStore.openQuestDrawer(activeEntry.questId);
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
          {matches.length === 0 && itemMatches.length === 0 && unlockMatches.length === 0 ? (
            <div class="nrc-empty-inline">{t("search.noMatches", { query })}</div>
          ) : (
            <>
              {matches.map((quest, idx) => {
                const trader = questIndex.traderById.get(quest.traderId);
                const color = questIndex.traderColorById.get(quest.traderId) ?? "#64748b";
                const status = getQuestStatus(quest.questId, statusMaps);
                const isKappa = questIndex.kappaRequiredIds.has(quest.questId);
                const active = idx === activeIndex;
                return (
                  <div
                    key={quest.questId}
                    role="option"
                    tabIndex={-1}
                    aria-selected={active}
                    class={`nrc-command-item ${active ? "is-active" : ""}`}
                    onMouseEnter={() => setActiveIndex(idx)}
                    onClick={() => {
                      appStore.openQuestDrawer(quest.questId);
                      onClose();
                    }}
                    onKeyDown={(e) => {
                      if (e.key === "Enter" || e.key === " ") {
                        e.preventDefault();
                        appStore.openQuestDrawer(quest.questId);
                        onClose();
                      }
                    }}
                  >
                    <div class="nrc-command-item-main">
                      <span class="nrc-trader-dot" style={{ backgroundColor: color }} />
                      <span class="nrc-command-title">{getQuestDisplayTitle(quest)}</span>
                      {isKappa && <span class="nrc-tag nrc-tag-kappa">{t("common.kappa")}</span>}
                      {quest.isModded && (
                        <span class="nrc-tag nrc-tag-modded">{t("common.modded")}</span>
                      )}
                      <EventCategoryBadge event={quest.event} compact />
                    </div>
                    <div class="nrc-command-item-meta">
                      <span class="nrc-text-secondary">{trader?.name ?? quest.traderId}</span>
                      {quest.minLevel !== null && (
                        <span class="nrc-mono nrc-text-muted">
                          {t("common.levelPlus", { level: quest.minLevel })}
                        </span>
                      )}
                      <QuestStatusBadge status={status} compact />
                      <button
                        type="button"
                        class="nrc-btn-ghost-xs"
                        title={t("search.focusPathTitle")}
                        onClick={(e) => {
                          e.stopPropagation();
                          appStore.focusQuestPath(quest.questId);
                          onClose();
                        }}
                      >
                        {t("common.path")}
                      </button>
                    </div>
                  </div>
                );
              })}

              {itemMatches.length > 0 && (
                <>
                  <div class="nrc-command-section-head">{t("search.itemsHeading")}</div>
                  {itemMatches.map((item, iIdx) => {
                    const combinedIdx = matches.length + iIdx;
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
                          appStore.setDashboardTab("items");
                          onClose();
                        }}
                        onKeyDown={(e) => {
                          if (e.key === "Enter" || e.key === " ") {
                            e.preventDefault();
                            appStore.setDashboardTab("items");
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
                              onOpenQuest={(qid) => {
                                appStore.openQuestDrawer(qid);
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
                    const combinedIdx = matches.length + itemMatches.length + uIdx;
                    const active = combinedIdx === activeIndex;
                    const color = questIndex.traderColorById.get(unlock.traderId) ?? "#64748b";
                    const isOnAccept = unlock.stage?.trim().toLowerCase() === "started";

                    return (
                      <div
                        key={unlock.id}
                        role="option"
                        tabIndex={-1}
                        aria-selected={active}
                        class={`nrc-command-item ${active ? "is-active" : ""}`}
                        onMouseEnter={() => setActiveIndex(combinedIdx)}
                        onClick={() => {
                          appStore.openQuestDrawer(unlock.questId);
                          onClose();
                        }}
                        onKeyDown={(e) => {
                          if (e.key === "Enter" || e.key === " ") {
                            e.preventDefault();
                            appStore.openQuestDrawer(unlock.questId);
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
                            <span>{unlock.questTitle}</span>
                          </span>
                          <QuestStatusBadge status={unlock.questStatus} compact />
                          <button
                            type="button"
                            class="nrc-btn-ghost-xs"
                            title={t("search.focusPathTitle")}
                            onClick={(e) => {
                              e.stopPropagation();
                              appStore.focusQuestPath(unlock.questId);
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
