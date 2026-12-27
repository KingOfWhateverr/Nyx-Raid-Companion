import type { JSX } from "preact";
import { useEffect, useState } from "preact/hooks";
import {
  type ChoiceForkGroup,
  formatUnlockCountdown,
  getTaskUnlockRemainingSeconds,
  type TraderDerankWarning,
} from "../domain/progressionIntel";
import { summarizeConstraintGroups } from "../domain/raidPrep";
import { getTaskStatus, getTaskStatusCategory, getTaskStatusLabel } from "../domain/taskIndex";
import { formatTime, t, translateWithFallback } from "../i18n";
import { getEventBadgeDisplay } from "../i18n/labels";
import { useTranslation } from "../i18n/useTranslation";
import { type AppStoreState, appStore, getActiveLocale, useAppStore } from "../state/store";
import { type TaskEventMetadataDto, type TaskRaidConstraintsDto, TaskStatus } from "../types/api";
import { IconAlert, IconClock, IconPin, IconRefresh } from "./Icons";

export function FirBadge({ class: className }: { class?: string } = {}): JSX.Element {
  const { t } = useTranslation();
  const label = t("tooltip.fir");
  return (
    <span
      class={`nrc-fir-badge${className ? ` ${className}` : ""}`}
      role="img"
      title={label}
      aria-label={label}
      data-fir="true"
    >
      ✓
    </span>
  );
}

export function TaskStatusBadge({
  status,
  compact = false,
}: {
  status: TaskStatus;
  compact?: boolean;
}): JSX.Element {
  const { locale } = useTranslation();
  const cat = getTaskStatusCategory(status);
  const label = getTaskStatusLabel(status, locale);
  return <span class={`nrc-status-badge is-${cat} ${compact ? "is-compact" : ""}`}>{label}</span>;
}

export function EventCategoryBadge({
  event,
  compact = false,
}: {
  event: TaskEventMetadataDto | null | undefined;
  compact?: boolean;
}): JSX.Element | null {
  const { locale } = useTranslation();
  const badge = getEventBadgeDisplay(event, locale);
  if (!badge) return null;
  return (
    <span
      class={`nrc-tag nrc-tag-event ${badge.cssClass} ${compact ? "is-compact" : ""}`}
      title={badge.label}
    >
      {badge.label}
    </span>
  );
}

export function PinTaskButton({
  taskId,
  pinned,
  compact = false,
  showLabel = false,
}: {
  taskId: string;
  pinned: boolean;
  compact?: boolean;
  showLabel?: boolean;
}): JSX.Element {
  const { t: tr } = useTranslation();
  const state = useAppStore();
  const [confirmingRepin, setConfirmingRepin] = useState(false);

  const isCompleted = (() => {
    if (getTaskStatus(taskId, state.statusMaps) === TaskStatus.Success) return true;
    const rq = state.repeatableTasks.find((r) => r.taskId === taskId);
    return rq?.status === TaskStatus.Success;
  })();

  useEffect(() => {
    if (pinned || !isCompleted) {
      setConfirmingRepin(false);
    }
  }, [pinned, isCompleted]);

  const label = confirmingRepin
    ? translateWithFallback(tr, "pin.confirmCompletedShort", "Pin completed?")
    : pinned
      ? tr("pin.pinned")
      : tr("pin.pinQuest");
  const title = confirmingRepin
    ? translateWithFallback(
        tr,
        "pin.confirmCompletedTitle",
        "This task is already completed. Click again to confirm pinning."
      )
    : pinned
      ? tr("pin.unpinTitle")
      : tr("pin.pinTitle");

  return (
    <button
      type="button"
      class={`nrc-pin-btn ${pinned ? "is-pinned" : ""} ${confirmingRepin ? "is-confirming" : ""} ${compact ? "is-compact" : ""} ${showLabel || confirmingRepin ? "has-label" : ""}`}
      aria-pressed={pinned}
      aria-label={title}
      title={title}
      onKeyDown={(e) => {
        if (e.key === "Escape" && confirmingRepin) {
          e.stopPropagation();
          setConfirmingRepin(false);
          return;
        }
        if (e.key === "Enter" || e.key === " ") {
          e.stopPropagation();
        }
      }}
      onBlur={() => setConfirmingRepin(false)}
      onClick={(e) => {
        e.stopPropagation();
        if (!pinned && isCompleted) {
          if (!confirmingRepin) {
            setConfirmingRepin(true);
            return;
          }
          setConfirmingRepin(false);
          appStore.togglePinnedTask(taskId, { allowCompleted: true });
          return;
        }
        appStore.togglePinnedTask(taskId);
      }}
    >
      <IconPin size={compact ? 11 : 13} filled={pinned} />
      {(showLabel || confirmingRepin) && <span>{label}</span>}
    </button>
  );
}

export function RepeatableCategoryBadge({
  category,
  compact = false,
}: {
  category: string | null | undefined;
  compact?: boolean;
}): JSX.Element {
  const { t: tr } = useTranslation();
  const norm = (category ?? "").trim().toLowerCase();
  let cssClass = "is-other";
  let label = tr("repeatable.other");
  if (norm === "daily") {
    cssClass = "is-daily";
    label = tr("repeatable.daily");
  } else if (norm === "weekly") {
    cssClass = "is-weekly";
    label = tr("repeatable.weekly");
  } else if (norm === "scav") {
    cssClass = "is-scav";
    label = tr("repeatable.scav");
  }

  return (
    <span class={`nrc-tag nrc-tag-repeatable ${cssClass} ${compact ? "is-compact" : ""}`}>
      {label}
    </span>
  );
}

export function UnlockDelayBadge({
  unlockUnix,
  compact = false,
}: {
  unlockUnix: number | null | undefined;
  compact?: boolean;
}): JSX.Element | null {
  const { t: tr } = useTranslation();
  const [nowMs, setNowMs] = useState(() => Date.now());

  useEffect(() => {
    if (!unlockUnix || unlockUnix <= 0) return;
    if (getTaskUnlockRemainingSeconds(unlockUnix, Date.now()) <= 0) return;
    const timer = window.setInterval(() => setNowMs(Date.now()), 30000);
    return () => window.clearInterval(timer);
  }, [unlockUnix]);

  if (
    unlockUnix === null ||
    unlockUnix === undefined ||
    !Number.isFinite(unlockUnix) ||
    unlockUnix <= 0
  ) {
    return null;
  }

  const countdown = formatUnlockCountdown(unlockUnix, nowMs);
  const ready = !countdown;

  return (
    <span
      class={`nrc-tag nrc-tag-delay ${ready ? "is-ready" : ""} ${compact ? "is-compact" : ""}`}
      title={
        ready ? tr("timegate.readyToUnlock") : tr("timegate.unlocksIn", { duration: countdown })
      }
    >
      <IconClock size={compact ? 10 : 11} />
      <span>
        {ready ? tr("timegate.readyToUnlock") : tr("timegate.unlocksIn", { duration: countdown })}
      </span>
    </span>
  );
}

export function DerankRiskBadge({
  risks,
  compact = false,
}: {
  risks: readonly TraderDerankWarning[];
  compact?: boolean;
}): JSX.Element | null {
  const { t: tr } = useTranslation();
  if (!risks || risks.length === 0) return null;

  const title = risks
    .map(
      (r) =>
        `${r.traderName}: ${r.currentStanding.toFixed(2)} → ${r.projectedStanding.toFixed(2)} (LL${r.currentLoyaltyLevel} → LL${r.projectedLoyaltyLevel})`
    )
    .join(" | ");

  return (
    <span class={`nrc-tag nrc-tag-derank ${compact ? "is-compact" : ""}`} title={title}>
      <IconAlert size={compact ? 10 : 11} />
      <span>{tr("derank.badge")}</span>
    </span>
  );
}

export function ChoiceForkBadge({
  taskId,
  fork,
  compact = false,
  onOpenTask,
}: {
  taskId: string;
  fork: ChoiceForkGroup | null | undefined;
  compact?: boolean;
  onOpenTask?: (taskId: string) => void;
}): JSX.Element | null {
  const { t: tr } = useTranslation();
  if (!fork || fork.options.length <= 1) return null;

  const otherOptions = fork.options.filter((opt) => opt.taskId !== taskId);
  if (otherOptions.length === 0) return null;

  const title = tr("fork.failsTooltip", {
    quests: otherOptions.map((o) => `${o.title} (${o.traderName})`).join(", "),
  });

  return (
    <button
      type="button"
      class={`nrc-tag nrc-choice-fork-pill ${compact ? "is-compact" : ""}`}
      title={title}
      onKeyDown={(e) => {
        if (e.key === "Enter" || e.key === " ") {
          e.stopPropagation();
        }
      }}
      onClick={(e) => {
        e.stopPropagation();
        if (onOpenTask) {
          onOpenTask(taskId);
        } else {
          appStore.openTaskDrawer(taskId);
        }
      }}
    >
      <IconAlert size={compact ? 10 : 11} />
      <span>{tr("fork.choiceForkFails", { count: otherOptions.length })}</span>
    </button>
  );
}

export function formatHourPad(hour: number): string {
  const mod = ((Math.floor(hour) % 24) + 24) % 24;
  return `${String(mod).padStart(2, "0")}:00`;
}

function ConstraintListPopoverPill({
  kind,
  label,
  items,
}: {
  kind: string;
  label: string;
  items: readonly string[];
}): JSX.Element {
  const [pinned, setPinned] = useState(false);

  return (
    <span class={`nrc-constraint-popover-wrap ${pinned ? "is-pinned" : ""}`}>
      <button
        type="button"
        class={`nrc-tag nrc-tag-constraint nrc-constraint-popover-trigger is-${kind}`}
        aria-expanded={pinned}
        onClick={(e) => {
          e.stopPropagation();
          setPinned((prev) => !prev);
        }}
        onBlur={(e) => {
          const nextTarget = e.relatedTarget as Node | null;
          if (!nextTarget || !e.currentTarget.parentElement?.contains(nextTarget)) {
            setPinned(false);
          }
        }}
      >
        {label}
      </button>
      <div class="nrc-weapon-mods-popover" role="region" aria-label={label}>
        <div class="nrc-weapon-mods-head">
          <span>{label}</span>
        </div>
        <ul class="nrc-weapon-mods-list">
          {items.map((item) => (
            <li key={item}>{item}</li>
          ))}
        </ul>
      </div>
    </span>
  );
}

export function RaidConstraintsPills({
  constraints,
  daytimeFrom,
  daytimeTo,
}: {
  constraints?: TaskRaidConstraintsDto | null;
  daytimeFrom?: number | null;
  daytimeTo?: number | null;
}): JSX.Element | null {
  const { t: tr } = useTranslation();
  const pills: Array<{
    key: string;
    label: string;
    kind: string;
    title?: string;
    popoverItems?: string[];
  }> = [];

  const MAX_TOOLTIP_ITEMS = 25;
  const formatCappedTooltipLines = (items: readonly string[]): string | undefined => {
    if (items.length <= 2) return undefined;
    if (items.length <= MAX_TOOLTIP_ITEMS) {
      return items.map((i) => `• ${i}`).join("\n");
    }
    const visible = items.slice(0, MAX_TOOLTIP_ITEMS).map((i) => `• ${i}`);
    visible.push(`… (+${items.length - MAX_TOOLTIP_ITEMS})`);
    return visible.join("\n");
  };
  const formatTooltipList = (items: readonly string[]): string | undefined => {
    const unique = Array.from(new Set(items.map((i) => i.trim()).filter(Boolean)));
    return formatCappedTooltipLines(unique);
  };
  const formatGroupTooltipList = (groups: readonly (readonly string[])[]): string | undefined => {
    const combos = Array.from(
      new Set(
        groups
          .map((g) => Array.from(new Set(g.map((i) => i.trim()).filter(Boolean))).join(" + "))
          .filter(Boolean)
      )
    );
    return formatCappedTooltipLines(combos);
  };

  const fromH = daytimeFrom ?? constraints?.daytimeFrom;
  const toH = daytimeTo ?? constraints?.daytimeTo;
  if (typeof fromH === "number" && typeof toH === "number" && !(fromH === 0 && toH === 0)) {
    pills.push({
      key: "time",
      kind: "time",
      label: tr("constraint.timeWindow", {
        from: formatHourPad(fromH),
        to: formatHourPad(toH),
      }),
    });
  }

  if (constraints) {
    const weapons =
      constraints.weaponLabels && constraints.weaponLabels.length > 0
        ? constraints.weaponLabels
        : (constraints.weaponTpls ?? []);
    const cleanWeapons = Array.from(new Set(weapons.map((w) => w.trim()).filter(Boolean)));
    if (cleanWeapons.length > 0) {
      const weaponSummary =
        (cleanWeapons.length >= 2 && constraints.weaponCategoryLabel?.trim()) ||
        summarizeConstraintGroups(
          cleanWeapons.map((w) => [w]),
          2
        );
      pills.push({
        key: "weapon",
        kind: "weapon",
        label: tr("constraint.weapon", { value: weaponSummary }),
        title: cleanWeapons.length >= 2 ? undefined : formatTooltipList(cleanWeapons),
        popoverItems: cleanWeapons.length >= 2 ? cleanWeapons : undefined,
      });
    }

    const modGroups =
      constraints.weaponModGroupLabels && constraints.weaponModGroupLabels.length > 0
        ? constraints.weaponModGroupLabels
        : (constraints.weaponModGroups ?? []);
    const modSummary = summarizeConstraintGroups(modGroups, 2);
    if (modSummary) {
      pills.push({
        key: "mods",
        kind: "mod",
        label: tr("constraint.mods", { value: modSummary }),
        title: formatGroupTooltipList(modGroups),
      });
    }

    const modExclGroups =
      constraints.weaponModExclusiveGroupLabels &&
      constraints.weaponModExclusiveGroupLabels.length > 0
        ? constraints.weaponModExclusiveGroupLabels
        : (constraints.weaponModExclusiveGroups ?? []);
    const modExclSummary = summarizeConstraintGroups(modExclGroups, 2);
    if (modExclSummary) {
      pills.push({
        key: "no-mods",
        kind: "forbidden",
        label: tr("constraint.noMods", { value: modExclSummary }),
        title: formatGroupTooltipList(modExclGroups),
      });
    }

    const eqGroups =
      constraints.equipmentGroupLabels && constraints.equipmentGroupLabels.length > 0
        ? constraints.equipmentGroupLabels
        : (constraints.equipmentGroups ?? []);
    const eqSummary = summarizeConstraintGroups(eqGroups, 2);
    if (eqSummary) {
      pills.push({
        key: "gear",
        kind: "gear",
        label: tr("constraint.gear", { value: eqSummary }),
        title: formatGroupTooltipList(eqGroups),
      });
    }

    const eqExclGroups =
      constraints.equipmentExclusiveGroupLabels &&
      constraints.equipmentExclusiveGroupLabels.length > 0
        ? constraints.equipmentExclusiveGroupLabels
        : (constraints.equipmentExclusiveGroups ?? []);
    const eqExclSummary = summarizeConstraintGroups(eqExclGroups, 2);
    if (eqExclSummary) {
      pills.push({
        key: "no-gear",
        kind: "forbidden",
        label: tr("constraint.noGear", { value: eqExclSummary }),
        title: formatGroupTooltipList(eqExclGroups),
      });
    }

    if (constraints.distance && constraints.distance.value > 0) {
      pills.push({
        key: "distance",
        kind: "distance",
        label: tr("constraint.distance", {
          op: constraints.distance.compareMethod,
          value: constraints.distance.value,
        }),
      });
    }
  }

  if (pills.length === 0) return null;

  return (
    <>
      {pills.map((pill) =>
        pill.popoverItems && pill.popoverItems.length > 0 ? (
          <ConstraintListPopoverPill
            key={pill.key}
            kind={pill.kind}
            label={pill.label}
            items={pill.popoverItems}
          />
        ) : (
          <span
            key={pill.key}
            class={`nrc-tag nrc-tag-constraint is-${pill.kind}`}
            title={pill.title}
          >
            {pill.label}
          </span>
        )
      )}
    </>
  );
}

export function BootScreen({ state }: { state: AppStoreState }): JSX.Element {
  const locale = getActiveLocale(state);
  const isWarming = state.bootStage === "warming";
  const isError = state.bootStage === "error";

  const stepOrder = ["connecting", "loading_index", "loading_live"] as const;
  const activeStep =
    state.bootStage === "connecting" || state.bootStage === "warming"
      ? 0
      : state.bootStage === "loading_index"
        ? 1
        : 2;

  const localizedBootMessage = (() => {
    switch (state.bootStage) {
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
    <div class="nrc-boot-screen">
      <div class="nrc-boot-card">
        <div class="nrc-boot-header">
          <div class="nrc-brand-mark">NRC</div>
          <div>
            <h1 class="nrc-boot-title">{t(locale, "boot.title")}</h1>
            <p class="nrc-boot-subtitle">
              {isWarming
                ? t(locale, "boot.subtitleWarming")
                : isError
                  ? t(locale, "boot.subtitleError")
                  : t(locale, "boot.subtitleDefault")}
            </p>
          </div>
        </div>

        {!isError && (
          <div class="nrc-boot-steps" role="status" aria-label={t(locale, "boot.progressAria")}>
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
                  class={`nrc-boot-step ${done ? "is-done" : ""} ${current ? "is-current" : ""}`}
                >
                  <span class="nrc-boot-step-dot" />
                  <span>{label}</span>
                </div>
              );
            })}
          </div>
        )}

        <div class={`nrc-boot-message ${isError ? "is-error" : ""}`}>
          <p>{localizedBootMessage}</p>
          {state.warmingState?.state && (
            <p class="nrc-mono nrc-text-muted">
              {t(locale, "boot.indexState", { state: state.warmingState.state })}
              {state.warmingState.startedUtc
                ? t(locale, "boot.startedAt", {
                    time: formatTime(state.warmingState.startedUtc, locale),
                  })
                : ""}
            </p>
          )}
          {state.bootError && <p class="nrc-mono nrc-boot-error-detail">{state.bootError}</p>}
        </div>

        {(isWarming || isError) && (
          <div class="nrc-boot-actions">
            <button
              type="button"
              class="nrc-btn nrc-btn-primary"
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
