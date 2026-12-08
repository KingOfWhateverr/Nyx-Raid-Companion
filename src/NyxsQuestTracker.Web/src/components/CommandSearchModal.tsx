import type { JSX } from "preact";
import { useEffect, useMemo, useRef, useState } from "preact/hooks";
import {
  getQuestDisplayTitle,
  getQuestStatus,
  type BuiltQuestIndex,
  type LiveStatusMaps,
} from "../domain/questIndex";
import { appStore } from "../state/store";
import { IconSearch } from "./Icons";
import { QuestStatusBadge } from "./StatusViews";

interface CommandSearchModalProps {
  open: boolean;
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  onClose: () => void;
}

export function CommandSearchModal({
  open,
  questIndex,
  statusMaps,
  onClose,
}: CommandSearchModalProps): JSX.Element | null {
  const [query, setQuery] = useState("");
  const [activeIndex, setActiveIndex] = useState(0);
  const inputRef = useRef<HTMLInputElement>(null);

  useEffect(() => {
    if (open) {
      setQuery("");
      setActiveIndex(0);
      window.setTimeout(() => inputRef.current?.focus(), 10);
    }
  }, [open]);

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

  useEffect(() => {
    setActiveIndex(0);
  }, [matches.length, query]);

  if (!open) return null;

  const selectedQuest = matches[activeIndex] ?? matches[0] ?? null;

  const handleKeyDown = (e: KeyboardEvent) => {
    if (e.key === "Escape") {
      e.preventDefault();
      onClose();
      return;
    }
    if (e.key === "ArrowDown") {
      e.preventDefault();
      setActiveIndex((prev) => (matches.length ? (prev + 1) % matches.length : 0));
      return;
    }
    if (e.key === "ArrowUp") {
      e.preventDefault();
      setActiveIndex((prev) =>
        matches.length ? (prev - 1 + matches.length) % matches.length : 0
      );
      return;
    }
    if (e.key === "Enter" && selectedQuest) {
      e.preventDefault();
      if (e.shiftKey) {
        appStore.focusQuestPath(selectedQuest.questId);
      } else {
        appStore.openQuestDrawer(selectedQuest.questId);
      }
      onClose();
    }
  };

  return (
    <div class="nqt-modal-backdrop" onClick={onClose} role="dialog" aria-modal="true" aria-label="Search quests">
      <div class="nqt-command-modal" onClick={(e) => e.stopPropagation()} onKeyDown={handleKeyDown}>
        <div class="nqt-command-input-row">
          <IconSearch size={16} />
          <input
            ref={inputRef}
            type="text"
            class="nqt-command-input"
            placeholder="Search quest title, trader, map, item, or quest ID…"
            value={query}
            onInput={(e) => setQuery(e.currentTarget.value)}
          />
          <kbd class="nqt-kbd">Esc</kbd>
        </div>

        <div class="nqt-command-results" role="listbox">
          {matches.length === 0 ? (
            <div class="nqt-empty-inline">No quests match &ldquo;{query}&rdquo;.</div>
          ) : (
            matches.map((quest, idx) => {
              const trader = questIndex.traderById.get(quest.traderId);
              const color = questIndex.traderColorById.get(quest.traderId) ?? "#64748b";
              const status = getQuestStatus(quest.questId, statusMaps);
              const isKappa = questIndex.kappaRequiredIds.has(quest.questId);
              const active = idx === activeIndex;
              return (
                <div
                  key={quest.questId}
                  role="option"
                  aria-selected={active}
                  class={`nqt-command-item ${active ? "is-active" : ""}`}
                  onMouseEnter={() => setActiveIndex(idx)}
                  onClick={() => {
                    appStore.openQuestDrawer(quest.questId);
                    onClose();
                  }}
                >
                  <div class="nqt-command-item-main">
                    <span class="nqt-trader-dot" style={{ backgroundColor: color }} />
                    <span class="nqt-command-title">{getQuestDisplayTitle(quest)}</span>
                    {isKappa && <span class="nqt-tag nqt-tag-kappa">Kappa</span>}
                    {quest.isModded && <span class="nqt-tag nqt-tag-modded">Modded</span>}
                  </div>
                  <div class="nqt-command-item-meta">
                    <span class="nqt-text-secondary">{trader?.name ?? quest.traderId}</span>
                    {quest.minLevel !== null && (
                      <span class="nqt-mono nqt-text-muted">Lv {quest.minLevel}+</span>
                    )}
                    <QuestStatusBadge status={status} compact />
                    <button
                      type="button"
                      class="nqt-btn-ghost-xs"
                      title="Focus dependency path in Tree"
                      onClick={(e) => {
                        e.stopPropagation();
                        appStore.focusQuestPath(quest.questId);
                        onClose();
                      }}
                    >
                      Path
                    </button>
                  </div>
                </div>
              );
            })
          )}
        </div>

        <div class="nqt-command-footer">
          <span><kbd class="nqt-kbd">Enter</kbd> Open Details</span>
          <span><kbd class="nqt-kbd">Shift+Enter</kbd> Focus Path in Tree</span>
          <span><kbd class="nqt-kbd">↑ ↓</kbd> Navigate</span>
        </div>
      </div>
    </div>
  );
}
