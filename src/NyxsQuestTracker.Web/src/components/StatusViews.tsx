import type { JSX } from "preact";
import {
  getQuestStatusCategory,
  getQuestStatusLabel,
} from "../domain/questIndex";
import { formatTime, t } from "../i18n";
import { getEventBadgeDisplay } from "../i18n/labels";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, getActiveLocale, type AppStoreState } from "../state/store";
import type { QuestEventMetadataDto } from "../types/api";
import { QuestStatus } from "../types/api";
import { IconRefresh } from "./Icons";

export function QuestStatusBadge({
  status,
  compact = false,
}: {
  status: QuestStatus;
  compact?: boolean;
}): JSX.Element {
  const { locale } = useTranslation();
  const cat = getQuestStatusCategory(status);
  const label = getQuestStatusLabel(status, locale);
  return (
    <span
      class={`nqt-status-badge is-${cat} ${compact ? "is-compact" : ""}`}
    >
      {label}
    </span>
  );
}

export function EventCategoryBadge({
  event,
  compact = false,
}: {
  event: QuestEventMetadataDto | null | undefined;
  compact?: boolean;
}): JSX.Element | null {
  const { locale } = useTranslation();
  const badge = getEventBadgeDisplay(event, locale);
  if (!badge) return null;
  return (
    <span
      class={`nqt-tag nqt-tag-event ${badge.cssClass} ${compact ? "is-compact" : ""}`}
      title={badge.label}
    >
      {badge.label}
    </span>
  );
}

export function BootScreen({ state }: { state: AppStoreState }): JSX.Element {
  const locale = getActiveLocale(state);
  const isWarming = state.bootPhase === "warming";
  const isError = state.bootPhase === "error";

  const stepOrder = ["connecting", "loading_index", "loading_live"] as const;
  const activeStep =
    state.bootPhase === "connecting" || state.bootPhase === "warming"
      ? 0
      : state.bootPhase === "loading_index"
        ? 1
        : 2;

  const localizedBootMessage = (() => {
    switch (state.bootPhase) {
      case "connecting":
        return t(locale, "boot.msgConnecting");
      case "warming":
        return t(locale, "boot.msgWarming");
      case "loading_index":
        return t(locale, "boot.msgLoadingIndex", {
          version: state.meta?.indexVersion || "current",
        });
      case "loading_live":
        return t(locale, "boot.msgLoadingLive");
      case "error":
        return t(locale, "boot.msgError");
      default:
        return state.bootMessage;
    }
  })();

  return (
    <div class="nqt-boot-screen">
      <div class="nqt-boot-card">
        <div class="nqt-boot-header">
          <div class="nqt-brand-mark">NQT</div>
          <div>
            <h1 class="nqt-boot-title">{t(locale, "boot.title")}</h1>
            <p class="nqt-boot-subtitle">
              {isWarming
                ? t(locale, "boot.subtitleWarming")
                : isError
                  ? t(locale, "boot.subtitleError")
                  : t(locale, "boot.subtitleDefault")}
            </p>
          </div>
        </div>

        {!isError && (
          <div class="nqt-boot-steps" aria-label={t(locale, "boot.progressAria")}>
            {stepOrder.map((step, idx) => {
              const done = idx < activeStep;
              const current = idx === activeStep;
              const label =
                step === "connecting"
                  ? t(locale, "boot.stepMetadata")
                  : step === "loading_index"
                    ? t(locale, "boot.stepIndex")
                    : t(locale, "boot.stepLive");
              return (
                <div
                  key={step}
                  class={`nqt-boot-step ${done ? "is-done" : ""} ${current ? "is-current" : ""}`}
                >
                  <span class="nqt-boot-step-dot" />
                  <span>{label}</span>
                </div>
              );
            })}
          </div>
        )}

        <div class={`nqt-boot-message ${isError ? "is-error" : ""}`}>
          <p>{localizedBootMessage}</p>
          {state.warmingState?.state && (
            <p class="nqt-mono nqt-text-muted">
              {t(locale, "boot.indexState", { state: state.warmingState.state })}
              {state.warmingState.startedUtc
                ? t(locale, "boot.startedAt", {
                    time: formatTime(state.warmingState.startedUtc, locale),
                  })
                : ""}
            </p>
          )}
          {state.bootError && (
            <p class="nqt-mono nqt-boot-error-detail">{state.bootError}</p>
          )}
        </div>

        {(isWarming || isError) && (
          <div class="nqt-boot-actions">
            <button
              type="button"
              class="nqt-btn nqt-btn-primary"
              onClick={() => void appStore.bootstrap()}
            >
              <IconRefresh size={14} />
              <span>{t(locale, "boot.retryNow")}</span>
            </button>
          </div>
        )}
      </div>
    </div>
  );
}
