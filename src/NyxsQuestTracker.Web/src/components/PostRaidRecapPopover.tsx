import type { JSX } from "preact";
import type { PostRaidRecapEvent, PostRaidRecapEventKind } from "../domain/liveLoadout";
import type { BuiltQuestIndex } from "../domain/questIndex";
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
    case "quest_completed":
      return { label: t("recap.kindCompleted"), tone: "is-complete" };
    case "quest_ready":
      return { label: t("recap.kindReady"), tone: "is-handin" };
    case "quest_failed":
      return { label: t("recap.kindFailed"), tone: "is-failed" };
    case "quest_started":
      return { label: t("recap.kindStarted"), tone: "is-active" };
    case "quest_unlocked":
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
    case "quest_raid_item":
      return { label: t("recap.kindQuestItem"), tone: "is-warn" };
    case "hideout_upgraded":
      return { label: t("recap.kindHideoutUpgraded"), tone: "is-complete" };
    case "hideout_ready":
      return { label: t("recap.kindHideoutReady"), tone: "is-handin" };
    case "craft_ready":
      return { label: t("recap.kindCraftReady"), tone: "is-gold" };
  }
}

export function getRecapKindDefaultTone(kind: PostRaidRecapEventKind): string {
  switch (kind) {
    case "quest_completed":
    case "objective_completed":
    case "hideout_upgraded":
      return "is-complete";
    case "quest_ready":
    case "hideout_ready":
      return "is-handin";
    case "craft_ready":
    case "achievement_unlocked":
      return "is-gold";
    case "quest_failed":
      return "is-failed";
    case "quest_raid_item":
      return "is-warn";
    default:
      return "is-active";
  }
}

export function RecapEventList({
  events,
  questIndex,
  onOpenQuest,
  compact = false,
}: {
  events: readonly PostRaidRecapEvent[];
  questIndex: BuiltQuestIndex | null;
  onOpenQuest: (questId: string) => void;
  compact?: boolean;
}): JSX.Element {
  const { locale, t } = useTranslation();

  return (
    <div class={`nqt-recap-list ${compact ? "is-compact" : ""}`}>
      {events.map((event) => {
        const badge = getRecapEventBadge(event, t, locale);
        const canOpenQuest = Boolean(event.questId && questIndex?.questById.has(event.questId));
        const questId = event.questId;

        return (
          <div key={event.id} class="nqt-recap-row">
            <span class={`nqt-recap-delta-tag nqt-mono ${badge.tone}`}>{badge.label}</span>
            <div class="nqt-recap-row-body">
              <div class="nqt-recap-row-top">
                {canOpenQuest && questId ? (
                  <button
                    type="button"
                    class="nqt-link-btn nqt-recap-quest-link"
                    onClick={() => onOpenQuest(questId)}
                  >
                    {event.title}
                  </button>
                ) : (
                  <span class="nqt-recap-row-title">{event.title}</span>
                )}
                <span class="nqt-recap-time nqt-mono nqt-text-muted">
                  {formatTime(event.timestampUtc, locale)}
                </span>
              </div>
              {event.detail && (
                <div class="nqt-recap-row-detail nqt-text-secondary">{event.detail}</div>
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
  questIndex: BuiltQuestIndex | null;
  onClose: () => void;
  onOpenQuest: (questId: string) => void;
  onClear: () => void;
}

export function PostRaidRecapPopover({
  events,
  questIndex,
  onClose,
  onOpenQuest,
  onClear,
}: PostRaidRecapPopoverProps): JSX.Element {
  const { t } = useTranslation();

  return (
    <div class="nqt-recap-popover" role="dialog" aria-label={t("recap.title")}>
      <div class="nqt-recap-popover-head">
        <strong>{t("recap.title")}</strong>
        <div class="nqt-recap-popover-actions">
          {events.length > 0 && (
            <button type="button" class="nqt-btn nqt-btn-xs" onClick={onClear}>
              {t("recap.clear")}
            </button>
          )}
          <button
            type="button"
            class="nqt-icon-btn nqt-recap-close-btn"
            onClick={onClose}
            aria-label={t("recap.closeAria")}
            title={t("recap.closeAria")}
          >
            <IconClose size={14} />
          </button>
        </div>
      </div>

      <div class="nqt-recap-popover-body">
        {events.length === 0 ? (
          <div class="nqt-recap-empty">
            <strong>{t("recap.emptyTitle")}</strong>
            <p class="nqt-text-muted nqt-text-sm">{t("recap.emptyHint")}</p>
          </div>
        ) : (
          <RecapEventList events={events} questIndex={questIndex} onOpenQuest={onOpenQuest} />
        )}
      </div>
    </div>
  );
}
