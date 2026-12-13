import type { JSX } from "preact";
import { useEffect, useRef, useState } from "preact/hooks";
import type { HideoutCraftSuggestion } from "../domain/hideoutIntel";
import { formatDurationSeconds } from "../domain/taskIndex";
import { formatNumber } from "../i18n";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, useAppStore } from "../state/store";
import { IconPin } from "./Icons";

export function isCraftRecipePinned(
  pinnedCraftIds: ReadonlySet<string> | null | undefined,
  recipeId: string
): boolean {
  if (!pinnedCraftIds || pinnedCraftIds.size === 0 || !recipeId) {
    return false;
  }
  if (pinnedCraftIds.has(recipeId)) {
    return true;
  }
  const lower = recipeId.trim().toLowerCase();
  for (const id of pinnedCraftIds) {
    if (id.trim().toLowerCase() === lower) {
      return true;
    }
  }
  return false;
}

export interface CraftSuggestionsBadgeProps {
  suggestions: readonly HideoutCraftSuggestion[];
  compact?: boolean;
  pinnedCraftIds?: ReadonlySet<string>;
}

const CLOSE_CRAFT_POPOVERS_EVENT = "nrc:close-craft-popovers";
let nextCraftPopoverId = 0;

export function CraftSuggestionsBadge({
  suggestions,
  compact = false,
  pinnedCraftIds,
}: CraftSuggestionsBadgeProps): JSX.Element | null {
  const { locale, t } = useTranslation();
  const state = useAppStore();
  const [open, setOpen] = useState(false);
  const anchorRef = useRef<HTMLSpanElement>(null);
  const instanceIdRef = useRef<number | null>(null);
  if (instanceIdRef.current === null) {
    instanceIdRef.current = ++nextCraftPopoverId;
  }

  useEffect(() => {
    const onCloseAll = (e: Event) => {
      const custom = e as CustomEvent<number | undefined>;
      if (custom.detail !== instanceIdRef.current) {
        setOpen(false);
      }
    };
    window.addEventListener(CLOSE_CRAFT_POPOVERS_EVENT, onCloseAll);
    return () => window.removeEventListener(CLOSE_CRAFT_POPOVERS_EVENT, onCloseAll);
  }, []);

  useEffect(() => {
    if (!open) return;

    const onOutsidePointer = (e: Event) => {
      const target = e.target as Node | null;
      if (anchorRef.current && target && anchorRef.current.contains(target)) {
        return;
      }
      setOpen(false);
    };

    const onEscapeCapture = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        e.preventDefault();
        e.stopPropagation();
        e.stopImmediatePropagation?.();
        setOpen(false);
      }
    };

    window.addEventListener("mousedown", onOutsidePointer);
    window.addEventListener("pointerdown", onOutsidePointer);
    window.addEventListener("keydown", onEscapeCapture, true);
    return () => {
      window.removeEventListener("mousedown", onOutsidePointer);
      window.removeEventListener("pointerdown", onOutsidePointer);
      window.removeEventListener("keydown", onEscapeCapture, true);
    };
  }, [open]);

  if (!suggestions || suggestions.length === 0) {
    return null;
  }

  const activePinnedCraftIds = pinnedCraftIds ?? state.pinnedCraftIds;
  const anyCanCraft = suggestions.some((s) => s.canCraftNow);
  const pillLabel = anyCanCraft ? t("craft.craftNow") : t("craft.craftable");
  const activeCrafts = state.hideoutProgress?.activeCrafts ?? [];

  return (
    <span
      ref={anchorRef}
      class={`nrc-craft-wrap nrc-craft-popover-anchor ${compact ? "is-compact" : ""}`}
    >
      <button
        type="button"
        class={`nrc-craft-pill ${anyCanCraft ? "is-ready" : "is-locked"} ${compact ? "is-compact" : ""}`}
        aria-expanded={open}
        aria-label={t("craft.toggleAria")}
        onClick={(e) => {
          e.stopPropagation();
          if (!open) {
            window.dispatchEvent(
              new CustomEvent(CLOSE_CRAFT_POPOVERS_EVENT, { detail: instanceIdRef.current })
            );
            setOpen(true);
          } else {
            setOpen(false);
          }
        }}
      >
        <span>{pillLabel}</span>
        {suggestions.length > 1 && (
          <span class="nrc-mono nrc-craft-count">({suggestions.length})</span>
        )}
      </button>

      {open && (
        <div
          role="dialog"
          aria-label={t("craft.toggleAria")}
          class="nrc-craft-popover"
          onClick={(e) => e.stopPropagation()}
          onKeyDown={(e) => e.stopPropagation()}
        >
          {suggestions.map((s) => {
            const duration = formatDurationSeconds(s.productionTimeSeconds);
            const isPinned = isCraftRecipePinned(activePinnedCraftIds, s.recipeId);
            const matchingActiveCraft = activeCrafts.find(
              (c) => c.recipeId?.trim().toLowerCase() === s.recipeId.trim().toLowerCase()
            );
            return (
              <div
                key={s.recipeId}
                class={`nrc-craft-recipe-card ${s.canCraftNow ? "is-ready" : ""}`}
              >
                <div class="nrc-craft-recipe-head">
                  <strong>
                    {t("craft.stationLevel", {
                      area: s.areaName,
                      level: s.requiredAreaLevel,
                    })}
                  </strong>
                  <div class="nrc-tag-row nrc-mono">
                    <span class="nrc-tag">
                      {t("craft.recipeCount", { count: formatNumber(s.count, locale) })}
                    </span>
                    {duration && <span class="nrc-tag">{duration}</span>}
                    <button
                      type="button"
                      class={`nrc-pin-btn is-compact ${isPinned ? "is-pinned" : ""}`}
                      aria-pressed={isPinned}
                      onClick={(e) => {
                        e.stopPropagation();
                        appStore.togglePinCraft(s.recipeId);
                      }}
                    >
                      <IconPin size={10} filled={isPinned} />
                      <span>{isPinned ? t("craft.pinned") : t("craft.pinCraft")}</span>
                    </button>
                  </div>
                </div>

                <div class="nrc-craft-status-row">
                  {s.stationReady ? (
                    <span class="nrc-craft-status is-ready">{t("craft.stationReady")}</span>
                  ) : (
                    <span class="nrc-craft-status is-blocked">
                      {t("craft.needsStation", {
                        area: s.areaName,
                        level: s.requiredAreaLevel,
                        current: s.stationCurrentLevel,
                      })}
                    </span>
                  )}

                  {!s.taskUnlocked && s.missingTaskIds.length > 0 ? (
                    <span class="nrc-craft-status is-task-locked">
                      <span>{t("craft.unlockedBy")}:</span>
                      {s.missingTaskIds.map((tid, idx) => (
                        <button
                          key={tid}
                          type="button"
                          class="nrc-link-btn nrc-craft-task-link"
                          onClick={(e) => {
                            e.stopPropagation();
                            appStore.openTaskDrawer(tid);
                          }}
                        >
                          {s.missingTaskTitles[idx] ?? tid}
                        </button>
                      ))}
                    </span>
                  ) : s.recipe.isLocked ? (
                    <span class="nrc-craft-status is-task-locked">
                      {t("overview.craftQuestLocked")}
                    </span>
                  ) : null}
                  {matchingActiveCraft?.isPaused && (
                    <span class="nrc-craft-status is-blocked">{t("hideout.craftPaused")}</span>
                  )}
                </div>

                {s.ingredients.length > 0 && (
                  <ul class="nrc-craft-ing-list">
                    {s.ingredients.map((ing, idx) => {
                      const met = ing.inStashCount >= ing.count;
                      return (
                        <li
                          key={`${s.recipeId}-${ing.templateId}-${idx}`}
                          class={`nrc-craft-ing-row ${met ? "is-met" : "is-missing"}`}
                        >
                          <span class="nrc-craft-ing-name">
                            <span class="nrc-mono">{met ? "✓" : "·"}</span>
                            <span>{ing.label}</span>
                            {ing.isTool && (
                              <span class="nrc-craft-tool-tag">{t("craft.toolTag")}</span>
                            )}
                            {ing.requiresFoundInRaid && (
                              <span class="nrc-fir-badge">{t("common.fir")}</span>
                            )}
                          </span>
                          <span class={`nrc-mono ${met ? "nrc-ok-text" : "nrc-warn-text"}`}>
                            {formatNumber(ing.inStashCount, locale)} /{" "}
                            {formatNumber(ing.count, locale)}
                          </span>
                        </li>
                      );
                    })}
                  </ul>
                )}
              </div>
            );
          })}
        </div>
      )}
    </span>
  );
}
