import type { JSX } from "preact";
import {
  getQuestStatusCategory,
  getQuestStatusLabel,
} from "../domain/questIndex";
import { appStore, type AppStoreState } from "../state/store";
import { QuestStatus } from "../types/api";
import { IconRefresh } from "./Icons";

export function QuestStatusBadge({
  status,
  compact = false,
}: {
  status: QuestStatus;
  compact?: boolean;
}): JSX.Element {
  const cat = getQuestStatusCategory(status);
  const label = getQuestStatusLabel(status);
  return (
    <span
      class={`nqt-status-badge is-${cat} ${compact ? "is-compact" : ""}`}
    >
      {label}
    </span>
  );
}

export function BootScreen({ state }: { state: AppStoreState }): JSX.Element {
  const isWarming = state.bootPhase === "warming";
  const isError = state.bootPhase === "error";

  const stepOrder = ["connecting", "loading_index", "loading_live"] as const;
  const activeStep =
    state.bootPhase === "connecting" || state.bootPhase === "warming"
      ? 0
      : state.bootPhase === "loading_index"
        ? 1
        : 2;

  return (
    <div class="nqt-boot-screen">
      <div class="nqt-boot-card">
        <div class="nqt-boot-header">
          <div class="nqt-brand-mark">NQT</div>
          <div>
            <h1 class="nqt-boot-title">Nyx&apos;s Quest Tracker</h1>
            <p class="nqt-boot-subtitle">
              {isWarming
                ? "SPT server database is warming up"
                : isError
                  ? "Connection interrupted"
                  : "Initializing tactical quest board"}
            </p>
          </div>
        </div>

        {!isError && (
          <div class="nqt-boot-steps" aria-label="Startup progress">
            {stepOrder.map((step, idx) => {
              const done = idx < activeStep;
              const current = idx === activeStep;
              const label =
                step === "connecting"
                  ? "Metadata & Profiles"
                  : step === "loading_index"
                    ? "Quest Tree Index"
                    : "Live Profile Sync";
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
          <p>{state.bootMessage}</p>
          {state.warmingState?.state && (
            <p class="nqt-mono nqt-text-muted">
              Index State: {state.warmingState.state}
              {state.warmingState.startedUtc
                ? ` · Started ${new Date(state.warmingState.startedUtc).toLocaleTimeString()}`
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
              <span>Retry Now</span>
            </button>
          </div>
        )}
      </div>
    </div>
  );
}
