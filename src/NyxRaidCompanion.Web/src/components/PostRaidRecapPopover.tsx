import type { JSX } from "preact";
import { useRef } from "preact/hooks";
import type { PostRaidRecapEvent } from "../domain/liveLoadout";
import type { BuiltTaskIndex } from "../domain/taskIndex";
import { formatNumber, formatTime, type Translator } from "../i18n";
import { useTranslation } from "../i18n/useTranslation";
import { appStore } from "../state/store";
import { useDialogFocusTrap } from "./focusTrap";
import { IconClose } from "./Icons";

function tr(t: Translator, key: string, fallback: string) {
  const value = t(key as Parameters<Translator>[0]);
  return value && value !== key ? value : fallback;
}

function sourceLabel(event: PostRaidRecapEvent, t: Translator) {
  const source =
    event.source ??
    (event.kind.startsWith("hideout_") || event.kind === "craft_ready"
      ? "hideout"
      : event.kind === "task_raid_item"
        ? "stash"
        : event.kind.startsWith("task_") || event.kind.startsWith("objective_")
          ? "task"
          : "stash");
  switch (source) {
    case "hideout":
      return tr(t, "recap.sourceHideout", "Hideout");
    case "task":
      return tr(t, "recap.sourceTask", "Task");
    case "stash":
      return tr(t, "recap.sourceStash", "Stash");
    default:
      return tr(t, "recap.sourceRaid", "Raid");
  }
}

const RECAP_I18N_FALLBACKS: Record<string, string> = {
  "recap.titleLevelUp": "Reached Level {level}",
  "recap.detailLevelUp": "PMC level {prev} → {next}",
  "recap.detailXpGained": "{prev} → {next} XP",
  "recap.detailTaskCompletedWithTrader": "{trader} · Completed",
  "recap.detailTaskReadyWithTrader": "{trader} · Ready to Turn In",
  "recap.detailTaskFailedWithTrader": "{trader} · Failed",
  "recap.detailTaskStartedWithTrader": "{trader} · Accepted",
  "recap.detailTaskUnlockedWithTrader": "{trader} · Unlocked",
  "recap.detailObjectiveProgress": "{text} ({current}/{required})",
  "recap.detailItemAcquired": "+{delta} Found in Raid ({total} FIR total)",
  "recap.detailTaskRaidItem": "Picked up in in-raid task inventory",
  "recap.detailHideoutUpgraded": "Lv.{prev} → Lv.{next}",
  "recap.detailCraftReadyWithArea": "{area} · Ready to Collect",
  "recap.detailAchievementWithRarity": "Achievement Unlocked · {rarity}",
  "recap.detailAchievement": "Achievement Unlocked",
};

function formatRecapParams(
  params: Record<string, string | number> | undefined,
  locale: string
): Record<string, string | number> | undefined {
  if (!params) return undefined;
  const formatted: Record<string, string | number> = {};
  for (const [k, v] of Object.entries(params)) {
    formatted[k] = typeof v === "number" && Number.isFinite(v) ? formatNumber(v, locale) : v;
  }
  return formatted;
}

function resolveRecapI18nText(
  t: Translator,
  locale: string,
  key: string | undefined,
  params: Record<string, string | number> | undefined,
  fallbackText: string | undefined
): string {
  if (!key) {
    return fallbackText ?? "";
  }
  const formattedParams = formatRecapParams(params, locale);
  const res = (t as unknown as (k: string, p?: Record<string, string | number>) => string)(
    key,
    formattedParams
  );
  if (res !== key) {
    return res;
  }

  // Compose from already-translated tokens when available before falling back to English template
  if (key === "recap.detailTaskCompletedWithTrader" && formattedParams?.trader) {
    return `${formattedParams.trader} · ${t("recap.kindCompleted")}`;
  }
  if (key === "recap.detailTaskReadyWithTrader" && formattedParams?.trader) {
    return `${formattedParams.trader} · ${t("recap.kindReady")}`;
  }
  if (key === "recap.detailTaskFailedWithTrader" && formattedParams?.trader) {
    return `${formattedParams.trader} · ${t("recap.kindFailed")}`;
  }
  if (key === "recap.detailTaskStartedWithTrader" && formattedParams?.trader) {
    return `${formattedParams.trader} · ${t("recap.kindStarted")}`;
  }
  if (key === "recap.detailTaskUnlockedWithTrader" && formattedParams?.trader) {
    return `${formattedParams.trader} · ${t("recap.kindUnlocked")}`;
  }
  if (key === "recap.detailCraftReadyWithArea" && formattedParams?.area) {
    return `${formattedParams.area} · ${t("hideout.readyToCollect")}`;
  }

  const template = RECAP_I18N_FALLBACKS[key];
  if (!template) {
    return fallbackText ?? "";
  }
  if (!formattedParams) {
    return template;
  }
  return template.replace(/\{([a-zA-Z0-9_]+)\}/g, (full, k: string) =>
    Object.hasOwn(formattedParams, k) ? String(formattedParams[k]) : full
  );
}

export function getRecapEventBadge(
  event: PostRaidRecapEvent,
  t: Translator,
  locale: string
): { label: string; tone: string } {
  switch (event.kind) {
    case "level_up":
      return { label: t("recap.kindLevelUp"), tone: "is-gold" };
    case "achievement_unlocked":
      return { label: t("recap.kindAchievementUnlocked"), tone: "is-gold" };
    case "xp_gained":
      return {
        label:
          event.delta && event.delta > 0
            ? t("recap.kindXp", { xp: formatNumber(event.delta, locale) })
            : event.title,
        tone: "is-gold",
      };
    case "task_completed":
      return { label: t("recap.kindCompleted"), tone: "is-complete" };
    case "task_ready":
      return { label: t("recap.kindReady"), tone: "is-handin" };
    case "task_failed":
      return { label: t("recap.kindFailed"), tone: "is-failed" };
    case "task_started":
      return { label: t("recap.kindStarted"), tone: "is-active" };
    case "task_unlocked":
      return { label: t("recap.kindUnlocked"), tone: "is-available" };
    case "objective_completed":
      return { label: t("recap.kindObjDone"), tone: "is-complete" };
    case "objective_progress":
      return {
        label:
          event.delta && event.delta > 0
            ? t("recap.kindProgressDelta", { delta: formatNumber(event.delta, locale) })
            : t("recap.kindProgress"),
        tone: "is-active",
      };
    case "item_acquired":
      return {
        label:
          event.delta && event.delta > 0
            ? t("recap.kindFirDelta", { delta: formatNumber(event.delta, locale) })
            : t("recap.kindFir"),
        tone: "is-gold",
      };
    case "task_raid_item":
      return { label: t("recap.kindQuestItem"), tone: "is-warn" };
    case "hideout_upgraded":
      return { label: t("recap.kindHideoutUpgraded"), tone: "is-complete" };
    case "hideout_ready":
      return { label: t("recap.kindHideoutReady"), tone: "is-handin" };
    case "craft_ready":
      return { label: t("recap.kindCraftReady"), tone: "is-gold" };
    default: {
      const legacyKind = String(event.kind);
      if (legacyKind === "quest_completed") {
        return { label: t("recap.kindCompleted"), tone: "is-complete" };
      }
      if (legacyKind === "quest_ready") {
        return { label: t("recap.kindReady"), tone: "is-handin" };
      }
      if (legacyKind === "quest_failed") {
        return { label: t("recap.kindFailed"), tone: "is-failed" };
      }
      if (legacyKind === "quest_started") {
        return { label: t("recap.kindStarted"), tone: "is-active" };
      }
      if (legacyKind === "quest_unlocked") {
        return { label: t("recap.kindUnlocked"), tone: "is-available" };
      }
      if (legacyKind === "quest_raid_item") {
        return { label: t("recap.kindQuestItem"), tone: "is-warn" };
      }
      return {
        label: event.title || t("recap.kindProgress"),
        tone: "is-active",
      };
    }
  }
}

export function RecapEventList({
  events,
  taskIndex,
  onOpenTask,
  onClose,
  compact = false,
}: {
  events: readonly PostRaidRecapEvent[];
  taskIndex: BuiltTaskIndex | null;
  onOpenTask: (taskId: string) => void;
  onClose?: () => void;
  compact?: boolean;
}): JSX.Element {
  const { locale, t } = useTranslation();

  return (
    <div class={`nrc-recap-list ${compact ? "is-compact" : ""}`}>
      {events.map((event) => {
        const badge = getRecapEventBadge(event, t, locale);
        const taskId = event.taskId ?? (event as { questId?: string }).questId;
        const canOpenTask = Boolean(taskId && taskIndex?.taskById.has(taskId));
        const hasAreaType =
          typeof event.areaType === "number" &&
          Number.isInteger(event.areaType) &&
          event.areaType >= 0;
        const achievementId = event.achievementId?.trim() || null;
        const operationalTraderId = !canOpenTask && taskId ? event.traderId?.trim() || null : null;

        const displayTitle = resolveRecapI18nText(
          t,
          locale,
          event.titleI18nKey,
          event.titleI18nParams,
          event.title
        );
        const displayDetail =
          event.i18nKey || event.detail
            ? resolveRecapI18nText(t, locale, event.i18nKey, event.i18nParams, event.detail)
            : "";

        return (
          <div key={event.id} class="nrc-recap-row">
            <span class={`nrc-recap-delta-tag nrc-mono ${badge.tone}`}>{badge.label}</span>
            <div class="nrc-recap-row-body">
              <div class="nrc-recap-row-top">
                <span class="nrc-tag is-compact nrc-recap-source">{sourceLabel(event, t)}</span>
                {canOpenTask && taskId ? (
                  <button
                    type="button"
                    class="nrc-link-btn nrc-recap-task-link"
                    onClick={() => onOpenTask(taskId)}
                  >
                    {displayTitle}
                  </button>
                ) : hasAreaType && event.areaType !== undefined ? (
                  <button
                    type="button"
                    class="nrc-link-btn nrc-recap-nav-link"
                    onClick={() => {
                      appStore.openHideoutStation(event.areaType as number);
                      onClose?.();
                    }}
                  >
                    {displayTitle}
                  </button>
                ) : achievementId ? (
                  <button
                    type="button"
                    class="nrc-link-btn nrc-recap-nav-link"
                    onClick={() => {
                      appStore.openAchievementInDossier(achievementId);
                      onClose?.();
                    }}
                  >
                    {displayTitle}
                  </button>
                ) : operationalTraderId && taskId ? (
                  <button
                    type="button"
                    class="nrc-link-btn nrc-recap-nav-link"
                    onClick={() => {
                      appStore.openOperationalTask(operationalTraderId, taskId);
                      onClose?.();
                    }}
                  >
                    {displayTitle}
                  </button>
                ) : (
                  <span class="nrc-recap-row-title">{displayTitle}</span>
                )}
                <span class="nrc-recap-time nrc-mono nrc-text-muted">
                  {formatTime(event.timestampUtc, locale)}
                </span>
              </div>
              {displayDetail && (
                <div class="nrc-recap-row-detail nrc-text-secondary">{displayDetail}</div>
              )}
            </div>
          </div>
        );
      })}
    </div>
  );
}

interface PostRaidRecapPopoverProps {
  events: readonly PostRaidRecapEvent[];
  taskIndex: BuiltTaskIndex | null;
  onClose: () => void;
  onOpenTask: (taskId: string) => void;
  onClear: () => void;
}

export function PostRaidRecapPopover({
  events,
  taskIndex,
  onClose,
  onOpenTask,
  onClear,
}: PostRaidRecapPopoverProps): JSX.Element {
  const { t } = useTranslation();
  const popoverRef = useRef<HTMLDivElement>(null);
  const closeBtnRef = useRef<HTMLButtonElement>(null);

  useDialogFocusTrap(true, popoverRef, closeBtnRef);

  return (
    <div
      ref={popoverRef}
      tabIndex={-1}
      class="nrc-recap-popover"
      role="dialog"
      aria-label={tr(t, "recap.activityHeading", "Recent Activity")}
    >
      <div class="nrc-recap-popover-head">
        <strong>{tr(t, "recap.activityHeading", "Recent Activity")}</strong>
        <div class="nrc-recap-popover-actions">
          {events.length > 0 && (
            <button type="button" class="nrc-btn nrc-btn-xs" onClick={onClear}>
              {t("recap.clear")}
            </button>
          )}
          <button
            ref={closeBtnRef}
            type="button"
            class="nrc-icon-btn nrc-recap-close-btn"
            onClick={onClose}
            aria-label={tr(t, "recap.closeActivity", "Close Recent Activity")}
            title={tr(t, "recap.closeActivity", "Close Recent Activity")}
          >
            <IconClose size={14} />
          </button>
        </div>
      </div>

      <div class="nrc-recap-popover-body">
        {events.length === 0 ? (
          <div class="nrc-recap-empty">
            <strong>{t("recap.emptyTitle")}</strong>
            <p class="nrc-text-muted nrc-text-sm">{t("recap.emptyHint")}</p>
          </div>
        ) : (
          <RecapEventList
            events={events}
            taskIndex={taskIndex}
            onOpenTask={onOpenTask}
            onClose={onClose}
          />
        )}
      </div>
    </div>
  );
}
