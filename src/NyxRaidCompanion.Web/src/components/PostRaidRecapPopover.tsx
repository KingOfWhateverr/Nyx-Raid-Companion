import type { JSX } from "preact";
import type { PostRaidRecapEvent } from "../domain/liveLoadout";
import type { BuiltTaskIndex } from "../domain/taskIndex";
import { formatNumber, formatTime, type Translator } from "../i18n";
import { useTranslation } from "../i18n/useTranslation";
import { IconClose } from "./Icons";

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
  compact = false,
}: {
  events: readonly PostRaidRecapEvent[];
  taskIndex: BuiltTaskIndex | null;
  onOpenTask: (taskId: string) => void;
  compact?: boolean;
}): JSX.Element {
  const { locale, t } = useTranslation();

  return (
    <div class={`nrc-recap-list ${compact ? "is-compact" : ""}`}>
      {events.map((event) => {
        const badge = getRecapEventBadge(event, t, locale);
        const taskId = event.taskId ?? (event as { questId?: string }).questId;
        const canOpenTask = Boolean(taskId && taskIndex?.taskById.has(taskId));

        return (
          <div key={event.id} class="nrc-recap-row">
            <span class={`nrc-recap-delta-tag nrc-mono ${badge.tone}`}>{badge.label}</span>
            <div class="nrc-recap-row-body">
              <div class="nrc-recap-row-top">
                {canOpenTask && taskId ? (
                  <button
                    type="button"
                    class="nrc-link-btn nrc-recap-task-link"
                    onClick={() => onOpenTask(taskId)}
                  >
                    {event.title}
                  </button>
                ) : (
                  <span class="nrc-recap-row-title">{event.title}</span>
                )}
                <span class="nrc-recap-time nrc-mono nrc-text-muted">
                  {formatTime(event.timestampUtc, locale)}
                </span>
              </div>
              {event.detail && (
                <div class="nrc-recap-row-detail nrc-text-secondary">{event.detail}</div>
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

  return (
    <div class="nrc-recap-popover" role="dialog" aria-label={t("recap.title")}>
      <div class="nrc-recap-popover-head">
        <strong>{t("recap.title")}</strong>
        <div class="nrc-recap-popover-actions">
          {events.length > 0 && (
            <button type="button" class="nrc-btn nrc-btn-xs" onClick={onClear}>
              {t("recap.clear")}
            </button>
          )}
          <button
            type="button"
            class="nrc-icon-btn nrc-recap-close-btn"
            onClick={onClose}
            aria-label={t("recap.closeAria")}
            title={t("recap.closeAria")}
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
          <RecapEventList events={events} taskIndex={taskIndex} onOpenTask={onOpenTask} />
        )}
      </div>
    </div>
  );
}
