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
    <span class={`nrc-craft-wrap ${compact ? "is-compact" : ""}`}>
      <button
        type="button"
        class={`nrc-craft-pill ${anyCanCraft ? "is-ready" : "is-locked"} ${compact ? "is-compact" : ""}`}
        aria-expanded={open}
        aria-label={t("craft.toggleAria")}
        onClick={(e) => {
          e.stopPropagation();
          setOpen((v) => !v);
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

                  {!s.questUnlocked && s.missingQuestIds.length > 0 && (
                    <span class="nrc-craft-status is-quest-locked">
                      <span>{t("craft.unlockedBy")}:</span>
                      {s.missingQuestIds.map((qid, idx) => (
                        <button
                          key={qid}
                          type="button"
                          class="nrc-link-btn nrc-craft-quest-link"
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
