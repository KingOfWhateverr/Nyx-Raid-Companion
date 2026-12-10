import type { JSX } from "preact";
import { useState } from "preact/hooks";
import type { HideoutCraftSuggestion } from "../domain/hideoutIntel";
import { formatDurationSeconds } from "../domain/questIndex";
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

export function CraftSuggestionsBadge({
  suggestions,
  compact = false,
  pinnedCraftIds,
}: CraftSuggestionsBadgeProps): JSX.Element | null {
  const { locale, t } = useTranslation();
  const state = useAppStore();
  const [open, setOpen] = useState(false);

  if (!suggestions || suggestions.length === 0) {
    return null;
  }

  const activePinnedCraftIds = pinnedCraftIds ?? state.pinnedCraftIds;
  const anyCanCraft = suggestions.some((s) => s.canCraftNow);
  const pillLabel = anyCanCraft ? t("craft.craftNow") : t("craft.craftable");

  return (
    <span class={`nqt-craft-wrap ${compact ? "is-compact" : ""}`}>
      <button
        type="button"
        class={`nqt-craft-pill ${anyCanCraft ? "is-ready" : "is-locked"} ${compact ? "is-compact" : ""}`}
        aria-expanded={open}
        aria-label={t("craft.toggleAria")}
        onClick={(e) => {
          e.stopPropagation();
          setOpen((v) => !v);
        }}
      >
        <span>{pillLabel}</span>
        {suggestions.length > 1 && (
          <span class="nqt-mono nqt-craft-count">({suggestions.length})</span>
        )}
      </button>

      {open && (
        <div
          role="dialog"
          aria-label={t("craft.toggleAria")}
          class="nqt-craft-popover"
          onClick={(e) => e.stopPropagation()}
          onKeyDown={(e) => {
            if (e.key === "Escape") {
              e.stopPropagation();
              setOpen(false);
            }
          }}
        >
          {suggestions.map((s) => {
            const duration = formatDurationSeconds(s.productionTimeSeconds);
            const isPinned = isCraftRecipePinned(activePinnedCraftIds, s.recipeId);
            return (
              <div
                key={s.recipeId}
                class={`nqt-craft-recipe-card ${s.canCraftNow ? "is-ready" : ""}`}
              >
                <div class="nqt-craft-recipe-head">
                  <strong>
                    {t("craft.stationLevel", {
                      area: s.areaName,
                      level: s.requiredAreaLevel,
                    })}
                  </strong>
                  <div class="nqt-tag-row nqt-mono">
                    <span class="nqt-tag">
                      {t("craft.recipeCount", { count: formatNumber(s.count, locale) })}
                    </span>
                    {duration && <span class="nqt-tag">{duration}</span>}
                    <button
                      type="button"
                      class={`nqt-pin-btn is-compact ${isPinned ? "is-pinned" : ""}`}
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

                <div class="nqt-craft-status-row">
                  {s.stationReady ? (
                    <span class="nqt-craft-status is-ready">{t("craft.stationReady")}</span>
                  ) : (
                    <span class="nqt-craft-status is-blocked">
                      {t("craft.needsStation", {
                        area: s.areaName,
                        level: s.requiredAreaLevel,
                        current: s.stationCurrentLevel,
                      })}
                    </span>
                  )}

                  {!s.questUnlocked && s.missingQuestIds.length > 0 && (
                    <span class="nqt-craft-status is-quest-locked">
                      <span>{t("craft.unlockedBy")}:</span>
                      {s.missingQuestIds.map((qid, idx) => (
                        <button
                          key={qid}
                          type="button"
                          class="nqt-link-btn nqt-craft-quest-link"
                          onClick={(e) => {
                            e.stopPropagation();
                            appStore.openQuestDrawer(qid);
                          }}
                        >
                          {s.missingQuestTitles[idx] ?? qid}
                        </button>
                      ))}
                    </span>
                  )}
                </div>

                {s.ingredients.length > 0 && (
                  <ul class="nqt-craft-ing-list">
                    {s.ingredients.map((ing, idx) => {
                      const met = ing.inStashCount >= ing.count;
                      return (
                        <li
                          key={`${s.recipeId}-${ing.templateId}-${idx}`}
                          class={`nqt-craft-ing-row ${met ? "is-met" : "is-missing"}`}
                        >
                          <span class="nqt-craft-ing-name">
                            <span class="nqt-mono">{met ? "✓" : "·"}</span>
                            <span>{ing.label}</span>
                            {ing.isTool && (
                              <span class="nqt-craft-tool-tag">{t("craft.toolTag")}</span>
                            )}
                            {ing.requiresFoundInRaid && (
                              <span class="nqt-fir-badge">{t("common.fir")}</span>
                            )}
                          </span>
                          <span class={`nqt-mono ${met ? "nqt-ok-text" : "nqt-warn-text"}`}>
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
