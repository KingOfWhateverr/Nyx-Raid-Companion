import type { JSX } from "preact";
import { createPortal } from "preact/compat";
import { useEffect, useLayoutEffect, useRef, useState } from "preact/hooks";
import {
  getAvailableCraftIngredientCount,
  type HideoutCraftSuggestion,
} from "../domain/hideoutIntel";
import { formatDurationSeconds } from "../domain/taskIndex";
import { formatNumber, type Translator } from "../i18n";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, useAppStore } from "../state/store";
import { useDialogFocusTrap } from "./focusTrap";
import { IconPin } from "./Icons";

function tr(
  t: Translator,
  key: string,
  englishFallback: string,
  params?: Record<string, string | number>
): string {
  const res = (t as unknown as (k: string, p?: Record<string, string | number>) => string)(
    key,
    params
  );
  if (res !== key) {
    return res;
  }
  if (!params) {
    return englishFallback;
  }
  return englishFallback.replace(/\{([a-zA-Z0-9_]+)\}/g, (full, k: string) =>
    Object.hasOwn(params, k) ? String(params[k]) : full
  );
}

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
const VIEWPORT_MARGIN = 8;
const ANCHOR_GAP = 4;
let nextCraftPopoverId = 0;

interface PopoverCoords {
  top: number;
  left: number;
  maxHeight: number;
}

function resolveCraftPopoverPortalTarget(anchor: HTMLElement | null): HTMLElement | null {
  if (!anchor) {
    return typeof document !== "undefined" ? document.body : null;
  }
  const appShell = anchor.closest(".nrc-app-shell");
  if (appShell instanceof HTMLElement) {
    return appShell;
  }
  let rootEl: HTMLElement = anchor;
  const doc = anchor.ownerDocument;
  while (
    rootEl.parentElement &&
    rootEl.parentElement !== doc.body &&
    rootEl.parentElement !== doc.documentElement
  ) {
    rootEl = rootEl.parentElement;
  }
  return rootEl;
}

function computePopoverCoords(
  anchor: HTMLElement | null,
  popover: HTMLElement | null
): PopoverCoords {
  const vw = typeof window !== "undefined" && window.innerWidth > 0 ? window.innerWidth : 1024;
  const vh = typeof window !== "undefined" && window.innerHeight > 0 ? window.innerHeight : 768;
  const maxHeight = Math.max(160, vh - VIEWPORT_MARGIN * 2);

  if (!anchor) {
    return { top: VIEWPORT_MARGIN, left: VIEWPORT_MARGIN, maxHeight };
  }

  const anchorRect = anchor.getBoundingClientRect();
  const popRect = popover?.getBoundingClientRect();
  const popWidth =
    popRect && popRect.width > 0 ? popRect.width : Math.min(340, vw - VIEWPORT_MARGIN * 2);
  const popHeight =
    popRect && popRect.height > 0 ? Math.min(popRect.height, maxHeight) : Math.min(220, maxHeight);

  let left = anchorRect.right - popWidth;
  if (left < VIEWPORT_MARGIN) {
    left = anchorRect.left;
  }
  left = Math.max(VIEWPORT_MARGIN, Math.min(left, vw - popWidth - VIEWPORT_MARGIN));

  let top = anchorRect.bottom + ANCHOR_GAP;
  if (top + popHeight > vh - VIEWPORT_MARGIN) {
    const aboveTop = anchorRect.top - ANCHOR_GAP - popHeight;
    if (aboveTop >= VIEWPORT_MARGIN || anchorRect.top > vh - anchorRect.bottom) {
      top = aboveTop;
    }
  }
  top = Math.max(VIEWPORT_MARGIN, Math.min(top, vh - popHeight - VIEWPORT_MARGIN));

  return { top, left, maxHeight };
}

export function CraftSuggestionsBadge({
  suggestions,
  compact = false,
  pinnedCraftIds,
}: CraftSuggestionsBadgeProps): JSX.Element | null {
  const { locale, t } = useTranslation();
  const state = useAppStore();
  const [open, setOpen] = useState(false);
  const [inDrawer, setInDrawer] = useState(false);
  const [coords, setCoords] = useState<PopoverCoords>({
    top: VIEWPORT_MARGIN,
    left: VIEWPORT_MARGIN,
    maxHeight: 600,
  });
  const anchorRef = useRef<HTMLSpanElement>(null);
  const popoverRef = useRef<HTMLDivElement>(null);
  const wasOpenRef = useRef(false);
  const suppressSelfCloseEventRef = useRef(false);
  const instanceIdRef = useRef<number | null>(null);
  if (instanceIdRef.current === null) {
    instanceIdRef.current = ++nextCraftPopoverId;
  }

  if (open && !wasOpenRef.current) {
    wasOpenRef.current = true;
    suppressSelfCloseEventRef.current = true;
  }

  useEffect(() => {
    const onCloseAll = (e: Event) => {
      if (suppressSelfCloseEventRef.current) {
        return;
      }
      const custom = e as CustomEvent<number | undefined>;
      if (custom.detail !== instanceIdRef.current) {
        setOpen(false);
      }
    };
    window.addEventListener(CLOSE_CRAFT_POPOVERS_EVENT, onCloseAll);
    return () => window.removeEventListener(CLOSE_CRAFT_POPOVERS_EVENT, onCloseAll);
  }, []);

  useDialogFocusTrap(open, popoverRef);

  useEffect(() => {
    if (open) {
      suppressSelfCloseEventRef.current = false;
    } else {
      wasOpenRef.current = false;
      suppressSelfCloseEventRef.current = false;
    }
  }, [open]);

  useLayoutEffect(() => {
    if (!open) return;

    setInDrawer(Boolean(anchorRef.current?.closest(".nrc-drawer")));
    const updatePosition = () => {
      setCoords(computePopoverCoords(anchorRef.current, popoverRef.current));
    };
    updatePosition();

    window.addEventListener("resize", updatePosition);
    window.addEventListener("scroll", updatePosition, true);
    return () => {
      window.removeEventListener("resize", updatePosition);
      window.removeEventListener("scroll", updatePosition, true);
    };
  }, [open, suggestions.length]);

  useEffect(() => {
    if (!open) return;

    const onOutsidePointer = (e: Event) => {
      const target = e.target as Node | null;
      if (target && (anchorRef.current?.contains(target) || popoverRef.current?.contains(target))) {
        return;
      }
      setOpen(false);
    };

    const onEscapeCapture = (e: KeyboardEvent) => {
      if (e.key !== "Escape") {
        return;
      }
      if (
        document.querySelector(".nrc-modal-backdrop, .nrc-search-backdrop, .nrc-shortcuts-backdrop")
      ) {
        return;
      }
      e.preventDefault();
      e.stopPropagation();
      e.stopImmediatePropagation?.();
      setOpen(false);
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

  const popoverNode = open ? (
    <div
      ref={popoverRef}
      tabIndex={-1}
      role="dialog"
      aria-label={t("craft.toggleAria")}
      class={`nrc-craft-popover is-portaled ${inDrawer ? "is-in-drawer" : ""}`}
      style={{
        top: `${coords.top}px`,
        left: `${coords.left}px`,
        maxHeight: `${coords.maxHeight}px`,
      }}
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
          <div key={s.recipeId} class={`nrc-craft-recipe-card ${s.canCraftNow ? "is-ready" : ""}`}>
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
                        setOpen(false);
                        appStore.openTaskDrawer(tid);
                      }}
                    >
                      {s.missingTaskTitles[idx] ?? tid}
                    </button>
                  ))}
                </span>
              ) : s.recipe.isLocked && !s.recipe.isUnlocked ? (
                <span class="nrc-craft-status is-task-locked">
                  {t("overview.craftQuestLocked")}
                </span>
              ) : null}
              {matchingActiveCraft?.isPaused && (
                <span class="nrc-craft-status is-blocked">{t("hideout.craftPaused")}</span>
              )}
              {s.hasBusyToolBlock && (
                <span class="nrc-craft-status is-blocked">
                  {tr(t, "craft.busyToolBlocked", "Tool in Active Craft")}
                </span>
              )}
            </div>

            {s.ingredients.length > 0 && (
              <ul class="nrc-craft-ing-list">
                {s.ingredients.map((ing, idx) => {
                  const availableCount = getAvailableCraftIngredientCount(ing);
                  const met = availableCount >= ing.count;
                  const isBusyToolBlocked =
                    Boolean(ing.isTool) &&
                    (ing.inActiveCraftCount ?? 0) > 0 &&
                    availableCount < ing.count;
                  return (
                    <li
                      key={`${s.recipeId}-${ing.templateId}-${idx}`}
                      class={`nrc-craft-ing-row ${met ? "is-met" : "is-missing"} ${isBusyToolBlocked ? "is-busy-tool" : ""}`}
                    >
                      <span class="nrc-craft-ing-name">
                        <span class="nrc-mono">{met ? "✓" : "·"}</span>
                        <span>{ing.label}</span>
                        {ing.isTool && <span class="nrc-craft-tool-tag">{t("craft.toolTag")}</span>}
                        {isBusyToolBlocked && (
                          <span class="nrc-craft-status is-blocked">
                            {tr(t, "craft.busyToolBlocked", "Tool in Active Craft")}
                          </span>
                        )}
                        {ing.requiresFoundInRaid && (
                          <span class="nrc-fir-badge">{t("common.fir")}</span>
                        )}
                      </span>
                      <span class={`nrc-mono ${met ? "nrc-ok-text" : "nrc-warn-text"}`}>
                        {formatNumber(availableCount, locale)} / {formatNumber(ing.count, locale)}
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
  ) : null;

  const portalTarget = open ? resolveCraftPopoverPortalTarget(anchorRef.current) : null;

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
        onKeyDown={(e) => {
          if (e.key === "Enter" || e.key === " ") {
            e.stopPropagation();
          }
        }}
        onClick={(e) => {
          e.stopPropagation();
          if (!open) {
            window.dispatchEvent(
              new CustomEvent(CLOSE_CRAFT_POPOVERS_EVENT, { detail: instanceIdRef.current })
            );
            setInDrawer(Boolean(anchorRef.current?.closest(".nrc-drawer")));
            setCoords(computePopoverCoords(anchorRef.current, popoverRef.current));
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

      {popoverNode && (portalTarget ? createPortal(popoverNode, portalTarget) : popoverNode)}
    </span>
  );
}
