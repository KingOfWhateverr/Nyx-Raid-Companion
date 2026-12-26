import type { JSX } from "preact";
import { useEffect, useMemo, useRef, useState } from "preact/hooks";
import { IconAlert, IconCritical, IconInfo, IconPin } from "../../components/Icons";
import { FirBadge, TaskStatusBadge } from "../../components/StatusViews";
import { buildLowercaseRecordMap } from "../../domain/lookup";
import {
  type BuiltTaskIndex,
  extractMapIdsFromRef,
  formatMapRefLabel,
  isNonRaidMapId,
  normalizeMapBucketId,
} from "../../domain/taskIndex";
import { formatNumber, type Translator, translateWithFallback as tr } from "../../i18n";
import { useTranslation } from "../../i18n/useTranslation";
import { appStore, type StorySpoilerMode, useAppStore } from "../../state/store";
import type {
  StoryChapterLiveStatusDto,
  StoryEndingLiveState,
  StoryFieldAdvisoryDto,
  StoryIndexResponseDto,
  StoryStatusResponseDto,
  StoryStepDto,
  TaskStatus,
} from "../../types/api";
import { TaskStatus as TaskStatusEnum } from "../../types/api";
import {
  evaluateTerminalEntryChecklist,
  findEndingForTicketRoute,
  findTicketRouteForStepId,
  getAdvisoryCategoryLabel,
  getDisplayStoryTraderName,
  getEndingStateCssClass,
  getEndingStateLabel,
  getFailTriggerSeverityLabel,
  getLocalizedFailTriggerSummary,
  getLocalizedStoryAdvisory,
  getLocalizedTerminalItemNote,
  getSeverityCssClass,
  getSeverityLabel,
  isLightkeeperRecoveryStep,
  partitionTicketChapterSteps,
  resolveActiveStoryChapter,
  resolveDefaultTicketRoute,
  resolvePinnedEnding,
  TICKET_CASE_KEPT_TALK_ID,
  TICKET_CASE_PRAPOR_TALK_ID,
  TICKET_ROUTE_ORDER,
  type TicketRouteFilter,
  type TicketRouteKey,
} from "./storyHelpers";

function getStoryStepStatusClass(status: TaskStatus): string {
  if (status === TaskStatusEnum.Success) return "is-complete";
  if (status === TaskStatusEnum.Started || status === TaskStatusEnum.AvailableForFinish) {
    return "is-active";
  }
  if (status === TaskStatusEnum.Fail) return "is-failed";
  return "";
}

const LARGE_LOCKED_OBJECTIVE_THRESHOLD = 8;

const TICKET_ROUTE_DEFAULT_TITLES: Record<TicketRouteKey, string> = {
  savior: "Savior",
  fallen: "Fallen",
  debtor: "Debtor",
  survivor: "Survivor",
};

function isRedundantFirHint(hintText: string | null | undefined, hasFirItem: boolean): boolean {
  const trimmed = hintText?.trim();
  if (!trimmed) return false;
  if (/^items?\s+must\s+(have\s+the\s+)?found\s+in\s+raid/i.test(trimmed)) return true;
  return hasFirItem && /found\s+in\s+raid/i.test(trimmed);
}

function getCompletableStateLabel(state: string, t: Translator): string {
  if (state === "InInventory") return t("story.completableInInventory");
  if (state === "Completed") return t("story.completableCompleted");
  return t("story.completableMissing");
}

interface StoryChaptersTabProps {
  storyIndex: StoryIndexResponseDto;
  storyStatus: StoryStatusResponseDto | null;
  taskIndex: BuiltTaskIndex;
  selectedChapterId: string | null;
  spoilerMode: StorySpoilerMode;
  initialWarningsOpen?: boolean;
}

function renderSeverityIcon(severity: string, label: string): JSX.Element {
  if (severity === "Critical") {
    return (
      <span class="nrc-story-sev-icon is-critical" role="img" title={label} aria-label={label}>
        <IconCritical size={14} />
      </span>
    );
  }
  if (severity === "Tip") {
    return (
      <span class="nrc-story-sev-icon is-tip" role="img" title={label} aria-label={label}>
        <IconInfo size={13} />
      </span>
    );
  }
  return (
    <span class="nrc-story-sev-icon is-warning" role="img" title={label} aria-label={label}>
      <IconAlert size={14} />
    </span>
  );
}

function renderStepStatusGlyph(status: TaskStatus, label: string): JSX.Element {
  switch (status) {
    case TaskStatusEnum.Success:
      return (
        <span
          class="nrc-obj-glyph nrc-story-step-glyph is-complete"
          role="img"
          title={label}
          aria-label={label}
        >
          ✓
        </span>
      );
    case TaskStatusEnum.Started:
    case TaskStatusEnum.AvailableForFinish:
      return (
        <span
          class="nrc-obj-glyph nrc-story-step-glyph is-active"
          role="img"
          title={label}
          aria-label={label}
        >
          ◐
        </span>
      );
    case TaskStatusEnum.AvailableForStart:
      return (
        <span
          class="nrc-obj-glyph nrc-story-step-glyph is-available"
          role="img"
          title={label}
          aria-label={label}
        >
          ○
        </span>
      );
    case TaskStatusEnum.Fail:
    case TaskStatusEnum.FailRestartable:
      return (
        <span
          class="nrc-obj-glyph nrc-story-step-glyph is-failed"
          role="img"
          title={label}
          aria-label={label}
        >
          ✕
        </span>
      );
    default:
      return (
        <span
          class="nrc-obj-glyph nrc-story-step-glyph is-locked"
          role="img"
          title={label}
          aria-label={label}
        >
          ·
        </span>
      );
  }
}

function getStepStatusTooltip(status: TaskStatus, t: Translator): string {
  switch (status) {
    case TaskStatusEnum.Success:
      return t("status.completed");
    case TaskStatusEnum.Started:
    case TaskStatusEnum.AvailableForFinish:
      return t("status.inProgress");
    case TaskStatusEnum.AvailableForStart:
      return t("status.available");
    case TaskStatusEnum.Fail:
    case TaskStatusEnum.FailRestartable:
      return t("status.failed");
    default:
      return t("status.locked");
  }
}

export function StoryChaptersTab({
  storyIndex,
  storyStatus,
  taskIndex,
  selectedChapterId,
  spoilerMode,
  initialWarningsOpen = false,
}: StoryChaptersTabProps): JSX.Element {
  const { locale, t } = useTranslation();
  const { focusedStoryStepId, pinnedEndingId, inventoryStacks, storyResetNonce } = useAppStore();
  const focusedStepLower = focusedStoryStepId?.trim().toLowerCase() || null;
  const detailScrollRef = useRef<HTMLElement | null>(null);
  const prevChapterIdRef = useRef<string | null>(null);
  const [warningsOpen, setWarningsOpen] = useState(initialWarningsOpen);

  useEffect(() => {
    if (initialWarningsOpen) {
      setWarningsOpen(true);
    }
  }, [initialWarningsOpen]);

  const orderedChapters = useMemo(
    () => [...storyIndex.chapters].sort((a, b) => a.order - b.order),
    [storyIndex.chapters]
  );

  const chapterLiveById = useMemo(() => {
    const map = new Map<string, StoryChapterLiveStatusDto>();
    for (const ch of storyStatus?.chapters ?? []) {
      const key = ch.chapterId.trim().toLowerCase();
      if (key) map.set(key, ch);
    }
    return map;
  }, [storyStatus]);

  const stepStatusByLowerId = useMemo(
    () => buildLowercaseRecordMap(storyStatus?.stepStatuses),
    [storyStatus?.stepStatuses]
  );

  const completableItemsByLowerId = useMemo(
    () => buildLowercaseRecordMap(storyStatus?.completableItems),
    [storyStatus?.completableItems]
  );

  const advisoryById = useMemo(() => {
    const map = new Map<string, StoryFieldAdvisoryDto>();
    for (const adv of storyIndex.advisories) {
      const key = adv.advisoryId.trim().toLowerCase();
      if (key) map.set(key, adv);
    }
    return map;
  }, [storyIndex.advisories]);

  const endingTitleById = useMemo(() => {
    const map = new Map<string, string>();
    for (const ending of storyIndex.endings) {
      map.set(ending.endingId.trim().toLowerCase(), ending.title);
      map.set(ending.systemName.trim().toLowerCase(), ending.title);
    }
    return map;
  }, [storyIndex.endings]);

  const endingLiveStateByKey = useMemo(() => {
    const map = new Map<string, StoryEndingLiveState>();
    for (const live of storyStatus?.endingStates ?? []) {
      if (live.endingId) map.set(live.endingId.trim().toLowerCase(), live.state);
      if (live.systemName) map.set(live.systemName.trim().toLowerCase(), live.state);
    }
    return map;
  }, [storyStatus?.endingStates]);

  const pinnedEnding = useMemo(
    () => resolvePinnedEnding(storyIndex, storyStatus, pinnedEndingId),
    [storyIndex, storyStatus, pinnedEndingId]
  );

  const unlockedNoteSet = useMemo(
    () =>
      new Set(
        (storyStatus?.unlockedNoteIds ?? []).map((id) => id.trim().toLowerCase()).filter(Boolean)
      ),
    [storyStatus?.unlockedNoteIds]
  );

  const activeChapter = useMemo(() => {
    if (selectedChapterId) {
      const target = selectedChapterId.trim().toLowerCase();
      const found = orderedChapters.find((c) => c.chapterId.trim().toLowerCase() === target);
      if (found) return found;
    }
    return resolveActiveStoryChapter(storyIndex, storyStatus) ?? orderedChapters[0] ?? null;
  }, [selectedChapterId, orderedChapters, storyIndex, storyStatus]);

  const orderedSteps = useMemo(() => {
    if (!activeChapter) return [];
    return [...activeChapter.steps].sort((a, b) => a.order - b.order);
  }, [activeChapter]);

  const chapterNotes = useMemo(() => {
    if (!activeChapter) return [];
    return orderedSteps.flatMap((step) =>
      step.notes.map((note) => ({
        stepTitle: step.title,
        note,
        unlocked: unlockedNoteSet.has(note.noteId.trim().toLowerCase()),
      }))
    );
  }, [activeChapter, orderedSteps, unlockedNoteSet]);

  const unlockedNotesCount = chapterNotes.filter((n) => n.unlocked).length;
  const [expandedCompletedSteps, setExpandedCompletedSteps] = useState<Set<string>>(
    () => new Set()
  );
  const [expandedLargeSteps, setExpandedLargeSteps] = useState<Set<string>>(() => new Set());
  const [manualTicketRoute, setManualTicketRoute] = useState<TicketRouteFilter | null>(null);
  const [recoveryOpen, setRecoveryOpen] = useState(false);
  const pendingRecoveryScrollRef = useRef<string | null>(null);
  const stepRefs = useRef<Map<string, HTMLElement>>(new Map());

  useEffect(() => {
    if (!recoveryOpen || !pendingRecoveryScrollRef.current) return;
    const targetId = pendingRecoveryScrollRef.current;
    pendingRecoveryScrollRef.current = null;
    const raf1 = window.requestAnimationFrame(() => {
      const el = stepRefs.current.get(targetId);
      el?.scrollIntoView?.({ behavior: "auto", block: "center" });
    });
    return () => window.cancelAnimationFrame(raf1);
  }, [recoveryOpen]);

  useEffect(() => {
    setExpandedCompletedSteps(new Set());
    setExpandedLargeSteps(new Set());
    setManualTicketRoute(null);
    setRecoveryOpen(false);
  }, [activeChapter?.chapterId]);

  useEffect(() => {
    setManualTicketRoute(null);
  }, [focusedStepLower, pinnedEndingId]);

  const ticketPartition = useMemo(
    () => partitionTicketChapterSteps(activeChapter?.chapterId ?? "", orderedSteps),
    [activeChapter?.chapterId, orderedSteps]
  );

  const activeTicketRoute: TicketRouteFilter = useMemo(() => {
    if (!ticketPartition.isTicketLayout) return "savior";
    const focusedRoute = findTicketRouteForStepId(ticketPartition, focusedStoryStepId);
    if (focusedRoute) return focusedRoute;
    if (manualTicketRoute !== null) return manualTicketRoute;
    return resolveDefaultTicketRoute(
      ticketPartition,
      storyIndex,
      storyStatus,
      pinnedEndingId,
      focusedStoryStepId,
      stepStatusByLowerId
    );
  }, [
    ticketPartition,
    focusedStoryStepId,
    manualTicketRoute,
    storyIndex,
    storyStatus,
    pinnedEndingId,
    stepStatusByLowerId,
  ]);

  const alternatePathStepIds = useMemo(() => {
    const stepById = new Map<string, StoryStepDto>();
    for (const s of orderedSteps) {
      stepById.set(s.stepId.trim().toLowerCase(), s);
    }
    const alternates = new Set<string>();
    for (const step of orderedSteps) {
      if (step.isOptional) continue;
      const selfLower = step.stepId.trim().toLowerCase();
      for (const trigger of step.failTriggers) {
        const targetLower = trigger.targetId?.trim().toLowerCase();
        if (!targetLower || targetLower === selfLower) continue;
        const targetStep = stepById.get(targetLower);
        if (!targetStep || targetStep.isOptional) continue;
        const isMutualFailure = targetStep.failTriggers.some(
          (trItem) => trItem.targetId?.trim().toLowerCase() === selfLower
        );
        if (isMutualFailure || (step.isFinisher && targetStep.isFinisher)) {
          alternates.add(selfLower);
          alternates.add(targetLower);
        }
      }
    }
    const finishers = orderedSteps.filter((s) => s.isFinisher && !s.isOptional);
    if (finishers.length > 1) {
      for (const fin of finishers) {
        alternates.add(fin.stepId.trim().toLowerCase());
      }
    }
    return alternates;
  }, [orderedSteps]);

  const getStepStatusById = (stepId: string): TaskStatus => {
    const live =
      storyStatus?.stepStatuses[stepId] ?? stepStatusByLowerId.get(stepId.trim().toLowerCase());
    return (live?.status ?? TaskStatusEnum.Locked) as TaskStatus;
  };

  const getStepStatus = (step: StoryStepDto): TaskStatus => getStepStatusById(step.stepId);

  const activeChapterLiveStatus = (
    activeChapter
      ? chapterLiveById.get(activeChapter.chapterId.trim().toLowerCase())?.status
      : undefined
  ) as TaskStatus | undefined;
  const isActiveChapterCompleted = activeChapterLiveStatus === TaskStatusEnum.Success;

  const isStepClosedByFailTrigger = (step: StoryStepDto): boolean =>
    step.failTriggers.some(
      (trItem) =>
        Boolean(trItem.targetId) &&
        getStepStatusById(trItem.targetId ?? "") === TaskStatusEnum.Success
    );

  const isStepFocused = (step: StoryStepDto): boolean =>
    focusedStepLower !== null && step.stepId.trim().toLowerCase() === focusedStepLower;

  const isStepVisible = (step: StoryStepDto): boolean => {
    const stepStatus = getStepStatus(step);
    const focused = isStepFocused(step);
    const hasCriticalSafetyWarning =
      step.advisoryIds.some((advId) => advisoryById.has(advId.trim().toLowerCase())) ||
      step.failTriggers.some(
        (trigger) => trigger.severity === "EndingLockout" || trigger.severity === "EvidenceLoss"
      );
    const hideInProgressive =
      spoilerMode === "progressive" &&
      step.isHidden &&
      stepStatus === TaskStatusEnum.Locked &&
      !hasCriticalSafetyWarning &&
      !focused;
    return !hideInProgressive;
  };

  const { mainSteps, collapsedRecoverySteps } = useMemo(() => {
    const main: StoryStepDto[] = [];
    const recovery: StoryStepDto[] = [];
    for (const step of orderedSteps) {
      const st = getStepStatus(step);
      const focused = isStepFocused(step);
      if (isLightkeeperRecoveryStep(step) && st === TaskStatusEnum.Locked && !focused) {
        recovery.push(step);
      } else {
        main.push(step);
      }
    }
    return { mainSteps: main, collapsedRecoverySteps: recovery };
  }, [orderedSteps, storyStatus?.stepStatuses, stepStatusByLowerId, focusedStepLower]);

  useEffect(() => {
    if (!focusedStepLower) return;
    const matchedStep = orderedSteps.find(
      (s) => s.stepId.trim().toLowerCase() === focusedStepLower
    );
    if (!matchedStep) return;
    const raf = window.requestAnimationFrame(() => {
      const target = stepRefs.current.get(matchedStep.stepId);
      target?.scrollIntoView?.({ behavior: "smooth", block: "center" });
    });
    return () => window.cancelAnimationFrame(raf);
  }, [focusedStepLower, orderedSteps]);

  const currentActiveStepId = useMemo(() => {
    // Pick the latest in-progress step so switching to an active chapter lands on current work.
    for (let i = orderedSteps.length - 1; i >= 0; i--) {
      const step = orderedSteps[i];
      const live =
        storyStatus?.stepStatuses[step.stepId] ??
        stepStatusByLowerId.get(step.stepId.trim().toLowerCase());
      const st = (live?.status ?? TaskStatusEnum.Locked) as TaskStatus;
      if (st === TaskStatusEnum.Started || st === TaskStatusEnum.AvailableForFinish) {
        return step.stepId;
      }
    }
    return null;
  }, [orderedSteps, storyStatus?.stepStatuses, stepStatusByLowerId]);

  const lastStoryResetNonceRef = useRef(storyResetNonce);
  useEffect(() => {
    if (storyResetNonce === lastStoryResetNonceRef.current) return;
    lastStoryResetNonceRef.current = storyResetNonce;
    const raf = window.requestAnimationFrame(() => {
      const scrollHost = detailScrollRef.current?.closest(".nrc-story-view");
      if (scrollHost) scrollHost.scrollTop = 0;
      if (detailScrollRef.current) detailScrollRef.current.scrollTop = 0;
      window.scrollTo?.({ top: 0, behavior: "auto" });
    });
    return () => window.cancelAnimationFrame(raf);
  }, [storyResetNonce]);

  useEffect(() => {
    const nextChapterId = activeChapter?.chapterId ?? null;
    if (prevChapterIdRef.current === nextChapterId) return;
    const isInitialMount = prevChapterIdRef.current === null;
    prevChapterIdRef.current = nextChapterId;
    if (isInitialMount || focusedStepLower) return;

    const raf = window.requestAnimationFrame(() => {
      if (currentActiveStepId) {
        const target = stepRefs.current.get(currentActiveStepId);
        if (target?.scrollIntoView) {
          target.scrollIntoView({ behavior: "auto", block: "center" });
          return;
        }
      }
      const scrollHost = detailScrollRef.current?.closest(".nrc-story-view");
      if (scrollHost) {
        scrollHost.scrollTop = 0;
      }
      if (detailScrollRef.current) {
        detailScrollRef.current.scrollTop = 0;
      }
    });
    return () => window.cancelAnimationFrame(raf);
  }, [activeChapter?.chapterId, currentActiveStepId, focusedStepLower]);

  const sortedActiveHazards = useMemo(() => {
    const order: Record<string, number> = { Critical: 0, Warning: 1, Tip: 2 };
    const activeChapterLower = activeChapter?.chapterId?.trim().toLowerCase() ?? null;
    return [...(storyStatus?.activeHazards ?? [])]
      .filter((h) => {
        if (!activeChapterLower) return true;
        const hCh = h.chapterId?.trim().toLowerCase();
        return Boolean(hCh && hCh === activeChapterLower);
      })
      .sort((a, b) => (order[a.severity] ?? 9) - (order[b.severity] ?? 9));
  }, [storyStatus?.activeHazards, activeChapter?.chapterId]);

  const toggleCompletedStep = (stepId: string) => {
    setExpandedCompletedSteps((prev) => {
      const next = new Set(prev);
      if (next.has(stepId)) next.delete(stepId);
      else next.add(stepId);
      return next;
    });
  };

  const toggleLargeStep = (stepId: string) => {
    setExpandedLargeSteps((prev) => {
      const next = new Set(prev);
      if (next.has(stepId)) next.delete(stepId);
      else next.add(stepId);
      return next;
    });
  };

  const renderStepCard = (
    step: StoryStepDto,
    stepBadgeLabel: string,
    branchBadge?: string | null,
    suppressAdvisoryIds?: ReadonlySet<string>,
    isInDecisionFork = false
  ): JSX.Element | null => {
    if (!isStepVisible(step)) {
      return null;
    }

    const live =
      storyStatus?.stepStatuses[step.stepId] ??
      stepStatusByLowerId.get(step.stepId.trim().toLowerCase());
    const stepStatus = (live?.status ?? TaskStatusEnum.Locked) as TaskStatus;
    const completedCondSet = new Set(
      (live?.completedConditionIds ?? []).map((id) => id.trim().toLowerCase())
    );
    const conditionProgressByLower = buildLowercaseRecordMap(live?.conditionProgress);

    const stepAdvisories: StoryFieldAdvisoryDto[] = [];
    for (const advId of step.advisoryIds) {
      const normAdv = advId.trim().toLowerCase();
      if (suppressAdvisoryIds?.has(normAdv)) continue;
      const adv = advisoryById.get(normAdv);
      if (adv) stepAdvisories.push(adv);
    }

    const isFocusedStep = isStepFocused(step);
    const stepIdLower = step.stepId.trim().toLowerCase();
    const resolvedBranchBadge =
      branchBadge ??
      (stepIdLower === TICKET_CASE_KEPT_TALK_ID
        ? tr(t, "story.ticketBranchKeptCase", "Armored Case → Kept")
        : stepIdLower === TICKET_CASE_PRAPOR_TALK_ID
          ? tr(t, "story.ticketBranchPraporCase", "Armored Case → Prapor")
          : null);
    const resolvedBranchTitle =
      stepIdLower === TICKET_CASE_KEPT_TALK_ID || stepIdLower === TICKET_CASE_PRAPOR_TALK_ID
        ? tr(
            t,
            "story.ticketArmoredCaseTooltip",
            "Depends on your Armored Case decision in Falling Skies"
          )
        : undefined;

    const stepMapIds = extractMapIdsFromRef(step.map).filter((id) => !isNonRaidMapId(id));
    const stepMapLabel = formatMapRefLabel(step.map, taskIndex.mapById);
    const displayTrader = getDisplayStoryTraderName(step.traderId, step.traderName);
    const hasInlineMeta = Boolean(displayTrader) || stepMapIds.length > 0 || Boolean(stepMapLabel);
    const isCompletedStep = stepStatus === TaskStatusEnum.Success;
    const isFailedStep =
      stepStatus === TaskStatusEnum.Fail || stepStatus === TaskStatusEnum.FailRestartable;
    const isSkippedOrClosedStep =
      !isCompletedStep &&
      (isFailedStep ||
        isActiveChapterCompleted ||
        (stepStatus === TaskStatusEnum.Locked && isStepClosedByFailTrigger(step)));
    const isCollapsibleFinished = isCompletedStep || isSkippedOrClosedStep;
    const stepStatusLabel =
      isSkippedOrClosedStep && !isFailedStep
        ? tr(t, "story.stepSkipped", "Skipped")
        : getStepStatusTooltip(stepStatus, t);
    const isCollapsed =
      isCollapsibleFinished && !isFocusedStep && !expandedCompletedSteps.has(step.stepId);

    if (isCollapsed) {
      const collapsedStatusClass = isCompletedStep
        ? "is-complete"
        : isFailedStep
          ? "is-failed"
          : "is-skipped";
      return (
        <article
          key={step.stepId}
          ref={(el) => {
            if (el) stepRefs.current.set(step.stepId, el);
            else stepRefs.current.delete(step.stepId);
          }}
          class={`nrc-story-step-card ${collapsedStatusClass} is-collapsed-complete`}
          data-step-id={step.stepId}
        >
          <div class="nrc-story-step-collapsed-row">
            <div class="nrc-story-step-title-group">
              {renderStepStatusGlyph(stepStatus, stepStatusLabel)}
              <span class="nrc-story-step-num nrc-mono">{stepBadgeLabel}</span>
              <h3 class="nrc-story-step-title">{step.title}</h3>
            </div>
            <div class="nrc-tag-row">
              {step.isOptional && !isCompletedStep && (
                <span class="nrc-tag">{t("story.stepOptional")}</span>
              )}
              <button
                type="button"
                class="nrc-btn nrc-btn-xs"
                aria-expanded={false}
                onClick={() => toggleCompletedStep(step.stepId)}
              >
                {tr(t, "story.expandStep", "Show")}
              </button>
            </div>
          </div>
        </article>
      );
    }

    // Curated advisories already explain step-specific hazards in plain language; suppress
    // auto-generated EvidenceLoss triggers when a Warning/Critical advisory covers the step,
    // suppress repetitive boilerplate BranchCanceled boxes on The Ticket or inside side-by-side
    // Decision Forks, and suppress future-tense warnings once a step or its chapter is finished.
    const suppressFutureBanners = isCompletedStep || isSkippedOrClosedStep;
    const visibleStepAdvisories = suppressFutureBanners ? [] : stepAdvisories;
    const hasCuratedWarningOrCritical = visibleStepAdvisories.some(
      (adv) => adv.severity === "Critical" || adv.severity === "Warning"
    );
    const rawTriggers = suppressFutureBanners
      ? []
      : visibleStepAdvisories.length > 0
        ? step.failTriggers.filter(
            (trigger) =>
              trigger.severity === "EvidenceLoss" &&
              (!hasCuratedWarningOrCritical || /\bevidence\b/i.test(trigger.summary))
          )
        : step.failTriggers;
    const visibleFailTriggers = rawTriggers.filter((trigger) => {
      if (
        (ticketPartition.isTicketLayout || isInDecisionFork) &&
        trigger.severity === "BranchCancel"
      ) {
        return false;
      }
      return true;
    });

    const visibleObjectives = step.objectives.filter((obj) => {
      const isActiveStep =
        stepStatus === TaskStatusEnum.Started || stepStatus === TaskStatusEnum.AvailableForFinish;
      if (!isActiveStep || spoilerMode === "full") {
        return true;
      }
      const normCondId = obj.conditionId.trim().toLowerCase();
      if (completedCondSet.has(normCondId)) {
        return true;
      }
      const visIds = obj.visibilityConditionIds ?? [];
      return (
        visIds.length === 0 ||
        visIds.every((reqId) => completedCondSet.has(reqId.trim().toLowerCase()))
      );
    });

    const isAlternatePath = alternatePathStepIds.has(stepIdLower);
    const isLargeLockedStep =
      stepStatus === TaskStatusEnum.Locked &&
      !isFocusedStep &&
      visibleObjectives.length >= LARGE_LOCKED_OBJECTIVE_THRESHOLD;
    const areObjectivesCollapsed = isLargeLockedStep && !expandedLargeSteps.has(step.stepId);

    const isSingleEchoObjective =
      visibleObjectives.length === 1 &&
      visibleObjectives[0].text.trim().toLowerCase() === step.title.trim().toLowerCase();

    return (
      <article
        key={step.stepId}
        ref={(el) => {
          if (el) stepRefs.current.set(step.stepId, el);
          else stepRefs.current.delete(step.stepId);
        }}
        class={`nrc-story-step-card ${getStoryStepStatusClass(stepStatus)} ${isFocusedStep ? "is-focused-target" : ""}`}
        data-step-id={step.stepId}
      >
        <div class="nrc-story-step-head">
          <div class="nrc-story-step-heading-block">
            <div class="nrc-story-step-title-group">
              {renderStepStatusGlyph(stepStatus, stepStatusLabel)}
              <span class="nrc-story-step-num nrc-mono">{stepBadgeLabel}</span>
              <h3 class="nrc-story-step-title">{step.title}</h3>
            </div>
            {hasInlineMeta && (
              <div class="nrc-story-step-meta nrc-text-xs">
                {displayTrader && <span class="nrc-story-step-trader">{displayTrader}</span>}
                {displayTrader && (stepMapIds.length > 0 || stepMapLabel) && (
                  <span class="nrc-story-meta-sep" aria-hidden="true">
                    ·
                  </span>
                )}
                {stepMapIds.length > 0 ? (
                  stepMapIds.map((mid, idx) => (
                    <span key={mid} class="nrc-story-step-map-wrap">
                      {idx > 0 && (
                        <span class="nrc-story-meta-sep" aria-hidden="true">
                          ,
                        </span>
                      )}
                      <button
                        type="button"
                        class="nrc-story-meta-link"
                        onClick={() => appStore.openRaidPrepForMap(mid)}
                      >
                        {taskIndex.mapById.get(mid)?.name ?? mid}
                      </button>
                    </span>
                  ))
                ) : stepMapLabel ? (
                  <span>{stepMapLabel}</span>
                ) : null}
              </div>
            )}
          </div>
          <div class="nrc-tag-row">
            {resolvedBranchBadge && (
              <span class="nrc-tag nrc-story-branch-tag" title={resolvedBranchTitle}>
                {resolvedBranchBadge}
              </span>
            )}
            {step.isOptional && <span class="nrc-tag">{t("story.stepOptional")}</span>}
            {isAlternatePath && (
              <span class="nrc-tag nrc-story-alt-tag">
                {tr(t, "story.stepAlternatePath", "Alternate Path")}
              </span>
            )}
            {step.isFinisher && (
              <span class="nrc-tag nrc-tag-kappa">{t("story.stepFinisher")}</span>
            )}
            {step.isHidden && <span class="nrc-tag">{t("story.stepHidden")}</span>}
            {step.decisionForkId && (
              <button
                type="button"
                class="nrc-tag nrc-story-fork-tag"
                onClick={() => appStore.setStoryTab("endings")}
              >
                {t("story.decisionForkBadge")}
              </button>
            )}
            {isCollapsibleFinished && (
              <button
                type="button"
                class="nrc-btn nrc-btn-xs"
                aria-expanded={true}
                onClick={() => toggleCompletedStep(step.stepId)}
              >
                {tr(t, "story.collapseStep", "Hide")}
              </button>
            )}
          </div>
        </div>

        {/* Terminal Entry Loadout & Loss-Risk Check */}
        {(() => {
          if (spoilerMode === "progressive" && stepStatus === TaskStatusEnum.Locked) return null;
          const entryItems = evaluateTerminalEntryChecklist(step, inventoryStacks);
          if (entryItems.length === 0) return null;
          return (
            <div class="nrc-story-terminal-entry-card" data-testid="terminal-entry-checklist">
              <div class="nrc-story-terminal-entry-head">
                <strong>
                  {tr(t, "story.terminalEntryHeading", "Terminal Entry Items — Bring to Shoreline")}
                </strong>
              </div>
              <ul class="nrc-story-terminal-entry-list">
                {entryItems.map((item) => {
                  const statusLabel =
                    item.status === "packed"
                      ? tr(t, "story.terminalItemPacked", "Packed on PMC")
                      : item.status === "in_stash"
                        ? tr(t, "story.terminalItemStash", "In Stash — Pack")
                        : tr(t, "story.terminalItemMissing", "Missing");
                  const riskLabel =
                    item.risk === "irreplaceable"
                      ? tr(t, "story.terminalRiskIrreplaceable", "Irreplaceable — Do Not Lose")
                      : item.risk === "recraftable"
                        ? tr(t, "story.terminalRiskRecraftable", "Re-craftable")
                        : item.risk === "rebuyable"
                          ? tr(t, "story.terminalRiskRebuyable", "Re-buyable")
                          : tr(t, "story.terminalRiskKeyItem", "Key Item");
                  return (
                    <li
                      key={item.id}
                      class={`nrc-story-terminal-entry-row is-${item.status} ${item.risk === "irreplaceable" ? "is-irreplaceable" : ""}`}
                    >
                      <div class="nrc-story-terminal-entry-main">
                        <strong>{item.label}</strong>
                        <span class="nrc-tag-row">
                          <span
                            class={`nrc-tag is-compact ${item.risk === "irreplaceable" ? "is-danger" : ""}`}
                          >
                            {riskLabel}
                          </span>
                          <span class={`nrc-tag is-compact nrc-terminal-status is-${item.status}`}>
                            {statusLabel}
                          </span>
                        </span>
                      </div>
                      <p class="nrc-text-xs nrc-text-secondary">
                        {getLocalizedTerminalItemNote(item.id, item.note, t)}
                      </p>
                    </li>
                  );
                })}
              </ul>
            </div>
          );
        })()}

        {/* Pinned high-visibility Fail-Point & Advisory Banners — ALWAYS visible even in Progressive mode */}
        {visibleFailTriggers.map((trigger) => {
          const isSevere =
            trigger.severity === "EndingLockout" || trigger.severity === "EvidenceLoss";
          const endingNames = (trigger.affectedEndingIds ?? [])
            .map((id) => endingTitleById.get(id.toLowerCase()) ?? id)
            .filter(Boolean);
          const sevLabel = getFailTriggerSeverityLabel(trigger.severity, t);
          return (
            <div
              key={trigger.conditionId}
              class={`nrc-story-warning-banner ${isSevere ? "is-critical" : "is-warning"}`}
              role="alert"
            >
              <div class="nrc-story-warning-head">
                {renderSeverityIcon(isSevere ? "Critical" : "Warning", sevLabel)}
                <strong>{t("story.failBannerTitle")}</strong>
                <span class="nrc-story-severity-pill is-compact">{sevLabel}</span>
                {endingNames.length > 0 && (
                  <span class="nrc-text-xs">
                    {t("story.affectedEndings", {
                      endings: endingNames.join(", "),
                    })}
                  </span>
                )}
              </div>
              <p class="nrc-story-warning-body">
                {getLocalizedFailTriggerSummary(trigger, activeChapter?.name ?? "", t)}
              </p>
            </div>
          );
        })}

        {visibleStepAdvisories.map((adv) => {
          const localizedAdv = getLocalizedStoryAdvisory(adv.advisoryId, adv.title, adv.message, t);
          return (
            <div
              key={adv.advisoryId}
              class={`nrc-story-warning-banner ${getSeverityCssClass(adv.severity)}`}
              role={adv.severity === "Critical" ? "alert" : "note"}
            >
              <div class="nrc-story-warning-head">
                {renderSeverityIcon(adv.severity, getSeverityLabel(adv.severity, t))}
                <strong>{localizedAdv.title}</strong>
              </div>
              <p class="nrc-story-warning-body">{localizedAdv.message}</p>
            </div>
          );
        })}

        {areObjectivesCollapsed ? (
          <div class="nrc-story-obj-collapse-bar">
            <button
              type="button"
              class="nrc-btn nrc-btn-xs"
              aria-expanded={false}
              onClick={() => toggleLargeStep(step.stepId)}
            >
              {tr(t, "story.showObjectivesCount", "Show {count} objectives", {
                count: visibleObjectives.length,
              })}
            </button>
          </div>
        ) : (
          visibleObjectives.length > 0 &&
          (() => {
            const renderedRows = visibleObjectives
              .map((obj, idx) => {
                const normCondId = obj.conditionId.trim().toLowerCase();
                const isComplete =
                  stepStatus === TaskStatusEnum.Success || completedCondSet.has(normCondId);
                const prog = conditionProgressByLower.get(normCondId);
                const normTargetId = (obj.targetId ?? "").trim().toLowerCase();
                const completableState = obj.isCompletableItem
                  ? (completableItemsByLowerId.get(normTargetId) ??
                    completableItemsByLowerId.get(normCondId) ??
                    "Missing")
                  : null;

                const objMapIds = extractMapIdsFromRef(obj.map).filter((id) => !isNonRaidMapId(id));
                const matchesSingleStepMap =
                  stepMapIds.length === 1 &&
                  objMapIds.length === 1 &&
                  objMapIds[0].toLowerCase() === stepMapIds[0].toLowerCase();
                const objMapLabel = matchesSingleStepMap
                  ? null
                  : formatMapRefLabel(obj.map, taskIndex.mapById);

                const hasFirItem = Boolean(obj.requiredItems?.some((item) => item.foundInRaid));
                const isFirHint = isRedundantFirHint(obj.hintText, hasFirItem);
                const showFirBadge = hasFirItem || isFirHint;
                const displayHint = isFirHint ? null : obj.hintText;

                const effectiveTarget = prog ? prog.target : (obj.requiredCount ?? 0);
                let effectiveCurrent = 0;
                if (prog) {
                  effectiveCurrent = prog.current;
                } else if (isComplete) {
                  effectiveCurrent = effectiveTarget;
                }
                const showProgressCounter = obj.showCounter !== false && effectiveTarget > 1;
                const hasObjTags = Boolean(
                  objMapLabel || completableState || obj.isTape || obj.isOptional
                );

                // Suppress verbatim title repetition when a single objective just mirrors step.title.
                if (isSingleEchoObjective) {
                  if (!displayHint && !showFirBadge && !showProgressCounter && !hasObjTags) {
                    return null;
                  }
                  return (
                    <div
                      key={obj.conditionId || idx}
                      class={`nrc-story-obj-row is-compact-echo ${isComplete ? "is-complete" : ""}`}
                    >
                      <div class="nrc-story-obj-body">
                        {displayHint && <div class="nrc-story-obj-hint">{displayHint}</div>}
                        {(hasObjTags || showFirBadge) && (
                          <div class="nrc-tag-row">
                            {showFirBadge && <FirBadge />}
                            {obj.isOptional && (
                              <span class="nrc-tag">{t("story.stepOptional")}</span>
                            )}
                            {objMapLabel && <span class="nrc-tag">{objMapLabel}</span>}
                            {completableState && (
                              <span
                                class={`nrc-story-completable-pill is-${completableState.toLowerCase()}`}
                              >
                                {getCompletableStateLabel(completableState, t)}
                              </span>
                            )}
                            {obj.isTape && (
                              <button
                                type="button"
                                class="nrc-tag nrc-story-tape-chip"
                                onClick={() => {
                                  const matchedTape =
                                    storyIndex.tapes.find(
                                      (tp) =>
                                        (obj.targetId &&
                                          tp.tapeId.toLowerCase() ===
                                            obj.targetId.trim().toLowerCase()) ||
                                        tp.stepIds.some(
                                          (sid) =>
                                            sid.trim().toLowerCase() ===
                                            step.stepId.trim().toLowerCase()
                                        )
                                    ) ?? null;
                                  appStore.openStoryTape(
                                    matchedTape?.tapeId ?? obj.targetId ?? null
                                  );
                                }}
                              >
                                {t("story.evidenceTapeTag")}
                              </button>
                            )}
                          </div>
                        )}
                      </div>
                      {showProgressCounter && (
                        <span class="nrc-mono nrc-text-xs nrc-text-muted nrc-story-obj-progress">
                          {formatNumber(effectiveCurrent, locale)}/
                          {formatNumber(effectiveTarget, locale)}
                        </span>
                      )}
                    </div>
                  );
                }

                const hasSubRowTags = Boolean(objMapLabel || completableState || obj.isTape);

                return (
                  <div
                    key={obj.conditionId || idx}
                    class={`nrc-story-obj-row ${isComplete ? "is-complete" : ""}`}
                  >
                    <span class={`nrc-obj-glyph ${isComplete ? "is-complete" : ""}`}>
                      {isComplete ? "✓" : "·"}
                    </span>
                    <div class="nrc-story-obj-body">
                      <div class="nrc-story-obj-text-line">
                        {obj.isOptional && (
                          <span class="nrc-tag is-compact nrc-story-opt-prefix">
                            {t("story.stepOptional")}
                          </span>
                        )}
                        <span class="nrc-story-obj-text">{obj.text}</span>
                        {showFirBadge && <FirBadge />}
                      </div>
                      {displayHint && <div class="nrc-story-obj-hint">{displayHint}</div>}
                      {hasSubRowTags && (
                        <div class="nrc-tag-row">
                          {objMapLabel && <span class="nrc-tag">{objMapLabel}</span>}
                          {completableState && (
                            <span
                              class={`nrc-story-completable-pill is-${completableState.toLowerCase()}`}
                            >
                              {getCompletableStateLabel(completableState, t)}
                            </span>
                          )}
                          {obj.isTape && (
                            <button
                              type="button"
                              class="nrc-tag nrc-story-tape-chip"
                              onClick={() => {
                                const matchedTape =
                                  storyIndex.tapes.find(
                                    (tp) =>
                                      (obj.targetId &&
                                        tp.tapeId.toLowerCase() ===
                                          obj.targetId.trim().toLowerCase()) ||
                                      tp.stepIds.some(
                                        (sid) =>
                                          sid.trim().toLowerCase() ===
                                          step.stepId.trim().toLowerCase()
                                      )
                                  ) ?? null;
                                appStore.openStoryTape(matchedTape?.tapeId ?? obj.targetId ?? null);
                              }}
                            >
                              {t("story.evidenceTapeTag")}
                            </button>
                          )}
                        </div>
                      )}
                    </div>
                    {showProgressCounter && (
                      <span class="nrc-mono nrc-text-xs nrc-text-muted nrc-story-obj-progress">
                        {formatNumber(effectiveCurrent, locale)}/
                        {formatNumber(effectiveTarget, locale)}
                      </span>
                    )}
                  </div>
                );
              })
              .filter((row): row is JSX.Element => row !== null);

            if (renderedRows.length === 0) return null;

            return (
              <div class="nrc-story-obj-list">
                {isLargeLockedStep && (
                  <div class="nrc-story-obj-collapse-bar is-expanded">
                    <button
                      type="button"
                      class="nrc-btn nrc-btn-xs"
                      aria-expanded={true}
                      onClick={() => toggleLargeStep(step.stepId)}
                    >
                      {tr(t, "story.hideObjectives", "Hide objectives")}
                    </button>
                  </div>
                )}
                {renderedRows}
              </div>
            );
          })()
        )}
      </article>
    );
  };

  return (
    <div class="nrc-story-chapters-layout">
      <aside class="nrc-story-chapter-rail" aria-label={t("story.chaptersRailAria")}>
        <div class="nrc-panel-head">
          {t("story.chaptersHeading", { count: orderedChapters.length })}
        </div>
        <div class="nrc-story-chapter-rail-list">
          {orderedChapters.map((chapter) => {
            const live = chapterLiveById.get(chapter.chapterId.trim().toLowerCase());
            const status = (live?.status ?? TaskStatusEnum.Locked) as TaskStatus;
            const isSelected = activeChapter?.chapterId === chapter.chapterId;

            let completed = live?.completedSteps ?? 0;
            let total = live?.totalSteps ?? chapter.steps.length;
            let greenPct = total > 0 ? Math.round((completed / total) * 100) : 0;
            let skippedPct = 0;

            if (status === TaskStatusEnum.Success && chapter.steps.length > 0) {
              // Exclude unchosen alternate branches and untouched Lightkeeper recovery steps
              // from completed-chapter denominators; fill any genuinely missed optional steps
              // with a subtle muted-red tail so completed bars never leave a dead empty gap.
              const nonRecoverySteps = chapter.steps.filter(
                (s) =>
                  !(isLightkeeperRecoveryStep(s) && getStepStatus(s) !== TaskStatusEnum.Success)
              );
              const doneSteps = nonRecoverySteps.filter(
                (s) => getStepStatus(s) === TaskStatusEnum.Success
              ).length;
              const missedOptionalSteps = nonRecoverySteps.filter(
                (s) => s.isOptional && getStepStatus(s) !== TaskStatusEnum.Success
              ).length;
              if (doneSteps > 0) {
                completed = doneSteps;
                total = doneSteps + missedOptionalSteps;
                greenPct = total > 0 ? Math.round((completed / total) * 100) : 100;
                skippedPct = missedOptionalSteps > 0 ? Math.max(0, 100 - greenPct) : 0;
              } else {
                // Fallback when unit tests pass chapter summary without per-step statuses
                greenPct = 100;
              }
            }

            return (
              <button
                key={chapter.chapterId}
                type="button"
                aria-pressed={isSelected}
                class={`nrc-story-chapter-item ${isSelected ? "is-active" : ""}`}
                onClick={() => appStore.setStoryTab("chapters", chapter.chapterId)}
              >
                <div class="nrc-story-chapter-item-top">
                  <span class="nrc-story-chapter-order nrc-mono">
                    {String(chapter.order + 1).padStart(2, "0")}
                  </span>
                  <span class="nrc-story-chapter-name">{chapter.name}</span>
                  <TaskStatusBadge status={status} compact />
                </div>
                <div class="nrc-progress-track is-thin is-segmented">
                  <div
                    class={`nrc-progress-fill ${status === TaskStatusEnum.Success ? "is-complete" : ""}`}
                    style={{ width: `${greenPct}%` }}
                  />
                  {skippedPct > 0 && (
                    <div class="nrc-progress-fill is-skipped" style={{ width: `${skippedPct}%` }} />
                  )}
                </div>
                <div class="nrc-story-chapter-item-meta nrc-mono">
                  <span>
                    {completed}/{total}
                  </span>
                </div>
              </button>
            );
          })}
        </div>
      </aside>

      <section class="nrc-story-chapter-detail" ref={detailScrollRef}>
        {sortedActiveHazards.length > 0 && (
          <details
            class={`nrc-story-warnings-bar ${sortedActiveHazards.some((h) => h.severity === "Critical") ? "is-critical" : ""}`}
            open={warningsOpen}
            onToggle={(e) => setWarningsOpen((e.currentTarget as HTMLDetailsElement).open)}
          >
            <summary class="nrc-story-warnings-summary">
              <span class="nrc-story-warning-head">
                <IconAlert size={14} />
                <strong>
                  {tr(t, "story.activeWarningsCount", "{count} active warnings", {
                    count: formatNumber(sortedActiveHazards.length, locale),
                  })}
                </strong>
              </span>
              <span class="nrc-text-xs nrc-text-muted">
                {warningsOpen
                  ? tr(t, "story.hideWarnings", "Hide")
                  : tr(t, "story.showWarnings", "Review")}
              </span>
            </summary>
            <div class="nrc-story-warnings-bar-list">
              {sortedActiveHazards.map((hazard) => {
                const normalizedMapId = normalizeMapBucketId(hazard.mapId);
                const mapName = normalizedMapId
                  ? (taskIndex.mapById.get(normalizedMapId)?.name ?? normalizedMapId)
                  : null;
                const canOpenMap = Boolean(normalizedMapId && !isNonRaidMapId(normalizedMapId));
                const chapterId = hazard.chapterId;
                const canOpenChapter = Boolean(chapterId && chapterId.toLowerCase() !== "general");
                const canOpenSideTask = Boolean(
                  hazard.relatedSideTaskId && taskIndex.taskById.has(hazard.relatedSideTaskId)
                );
                const localizedHazard = getLocalizedStoryAdvisory(
                  hazard.hazardId,
                  hazard.title,
                  hazard.message,
                  t
                );
                return (
                  <article
                    key={hazard.hazardId}
                    class={`nrc-story-hazard-card ${getSeverityCssClass(hazard.severity)}`}
                    data-hazard-id={hazard.hazardId}
                  >
                    <div class="nrc-story-hazard-head">
                      <div class="nrc-story-warning-head">
                        {renderSeverityIcon(hazard.severity, getSeverityLabel(hazard.severity, t))}
                        <strong>{localizedHazard.title}</strong>
                        <span class="nrc-tag">{getAdvisoryCategoryLabel(hazard.category, t)}</span>
                      </div>
                      <div class="nrc-tag-row">
                        {canOpenChapter && chapterId && (
                          <button
                            type="button"
                            class="nrc-btn nrc-btn-xs"
                            onClick={() => appStore.openStoryChapter(chapterId, "chapters")}
                          >
                            {hazard.chapterName || t("story.jumpToChapter")}
                          </button>
                        )}
                        {canOpenMap && normalizedMapId && (
                          <button
                            type="button"
                            class="nrc-map-chip"
                            onClick={() => appStore.openRaidPrepForMap(normalizedMapId)}
                          >
                            {mapName}
                          </button>
                        )}
                        {canOpenSideTask && hazard.relatedSideTaskId && (
                          <button
                            type="button"
                            class="nrc-btn nrc-btn-xs nrc-btn-primary"
                            onClick={() => appStore.openTaskDrawer(hazard.relatedSideTaskId ?? "")}
                          >
                            {t("story.watchlistOpenTask")}
                          </button>
                        )}
                      </div>
                    </div>
                    <p class="nrc-story-warning-body">{localizedHazard.message}</p>
                  </article>
                );
              })}
            </div>
          </details>
        )}
        {activeChapter && (
          <>
            <header class={`nrc-story-chapter-hero ${activeChapter.imageUrl ? "has-banner" : ""}`}>
              {activeChapter.imageUrl && (
                <div
                  class="nrc-story-chapter-hero-bg"
                  style={{ backgroundImage: `url("${activeChapter.imageUrl}")` }}
                  aria-hidden="true"
                />
              )}
              <div class="nrc-story-chapter-hero-content">
                <div class="nrc-story-chapter-hero-top">
                  <h2>{activeChapter.name}</h2>
                  <div class="nrc-tag-row">
                    {currentActiveStepId && (
                      <button
                        type="button"
                        class="nrc-btn nrc-btn-xs"
                        onClick={() => {
                          const target = stepRefs.current.get(currentActiveStepId);
                          target?.scrollIntoView?.({ behavior: "smooth", block: "center" });
                        }}
                      >
                        {tr(t, "story.jumpToCurrentStep", "Current step")}
                      </button>
                    )}
                    {(() => {
                      const live = chapterLiveById.get(
                        activeChapter.chapterId.trim().toLowerCase()
                      );
                      const status = (live?.status ?? TaskStatusEnum.Locked) as TaskStatus;
                      return <TaskStatusBadge status={status} />;
                    })()}
                  </div>
                </div>
                {activeChapter.description && (
                  <p class="nrc-text-sm nrc-text-secondary">{activeChapter.description}</p>
                )}
                {(() => {
                  // Build progress ticks 1:1 from the exact rendered visible timeline:
                  // - Standard chapters: single steps + collapsed single diamond per Decision Fork + R1/R2 recovery sub-ticks
                  // - The Ticket: active Armored Case opening + Kerman RFID (non-Survivor) + active/Leading/Pinned route + R1/R2 recovery sub-ticks
                  type HeroTick = {
                    key: string;
                    scrollKey: string;
                    label: string;
                    title: string;
                    isComplete: boolean;
                    isActive: boolean;
                    isCritConsequence: boolean;
                    isWarnConsequence: boolean;
                    isRecovery: boolean;
                  };

                  const evalStepConsequence = (st: StoryStepDto) => {
                    const stAdvs = st.advisoryIds
                      .map((id) => advisoryById.get(id.trim().toLowerCase()))
                      .filter((a): a is StoryFieldAdvisoryDto => Boolean(a));
                    const isCrit =
                      Boolean(st.decisionForkId) ||
                      stAdvs.some((a) => a.severity === "Critical") ||
                      st.failTriggers.some(
                        (trItem) =>
                          trItem.severity === "EndingLockout" || trItem.severity === "EvidenceLoss"
                      );
                    const isWarn =
                      !isCrit &&
                      (stAdvs.some((a) => a.severity === "Warning") ||
                        st.failTriggers.some(
                          (trItem) =>
                            trItem.severity === "Penalty" || trItem.severity === "ResetAttempt"
                        ));
                    return { isCrit, isWarn };
                  };

                  const mainTicks: HeroTick[] = [];
                  const recoveryTicks: HeroTick[] = [];

                  if (ticketPartition.isTicketLayout) {
                    const hasAnyAct = (steps: readonly StoryStepDto[]) =>
                      steps.some(
                        (step) =>
                          getStepStatus(step) !== TaskStatusEnum.Locked || isStepFocused(step)
                      );
                    const caseChoice = storyStatus?.armoredCaseChoice ?? "Undecided";
                    let openingSeq: StoryStepDto[];
                    if (
                      caseChoice === "KeptForSelf" &&
                      ticketPartition.openingPraporCase.length > 0 &&
                      !hasAnyAct(ticketPartition.openingPraporCase)
                    ) {
                      openingSeq = [
                        ...ticketPartition.openingStart,
                        ...ticketPartition.openingKeptCase,
                        ...ticketPartition.openingConverge,
                      ].sort((a, b) => a.order - b.order);
                    } else if (
                      caseChoice === "GaveToPrapor" &&
                      ticketPartition.openingKeptCase.length > 0 &&
                      !hasAnyAct(ticketPartition.openingKeptCase)
                    ) {
                      openingSeq = [
                        ...ticketPartition.openingStart,
                        ...ticketPartition.openingPraporCase,
                        ...ticketPartition.openingConverge,
                      ].sort((a, b) => a.order - b.order);
                    } else {
                      openingSeq = [
                        ...ticketPartition.openingStart,
                        ...ticketPartition.openingKeptCase,
                        ...ticketPartition.openingPraporCase,
                        ...ticketPartition.openingConverge,
                      ].sort((a, b) => a.order - b.order);
                    }

                    const routeStepsSeq: StoryStepDto[] =
                      activeTicketRoute === "all"
                        ? TICKET_ROUTE_ORDER.flatMap((rk) => ticketPartition.routes[rk])
                        : ticketPartition.routes[activeTicketRoute];
                    const combinedMain = [
                      ...openingSeq,
                      ...(activeTicketRoute === "survivor" ? [] : ticketPartition.rfidShared),
                      ...routeStepsSeq,
                    ].filter(isStepVisible);

                    combinedMain.forEach((st, idx) => {
                      const stStatus = getStepStatus(st);
                      const { isCrit, isWarn } = evalStepConsequence(st);
                      mainTicks.push({
                        key: st.stepId,
                        scrollKey: st.stepId,
                        label: `#${idx + 1}`,
                        title: st.title,
                        isComplete: stStatus === TaskStatusEnum.Success,
                        isActive:
                          stStatus === TaskStatusEnum.Started ||
                          stStatus === TaskStatusEnum.AvailableForFinish,
                        isCritConsequence: isCrit,
                        isWarnConsequence: isWarn,
                        isRecovery: false,
                      });
                    });

                    const recSteps = ticketPartition.recovery.filter(isStepVisible);
                    recSteps.forEach((st, idx) => {
                      const stStatus = getStepStatus(st);
                      recoveryTicks.push({
                        key: st.stepId,
                        scrollKey: st.stepId,
                        label: `R${idx + 1}`,
                        title: st.title,
                        isComplete: stStatus === TaskStatusEnum.Success,
                        isActive:
                          stStatus === TaskStatusEnum.Started ||
                          stStatus === TaskStatusEnum.AvailableForFinish,
                        isCritConsequence: true,
                        isWarnConsequence: false,
                        isRecovery: true,
                      });
                    });
                  } else {
                    const visibleMain = mainSteps.filter(isStepVisible);
                    let num = 1;
                    for (let i = 0; i < visibleMain.length; i++) {
                      const cur = visibleMain[i];
                      const next = visibleMain[i + 1];
                      if (next) {
                        const curAdvSet = new Set(
                          cur.advisoryIds.map((id) => id.trim().toLowerCase())
                        );
                        const sharedPointOfNoReturn = next.advisoryIds
                          .map((id) => id.trim().toLowerCase())
                          .filter((id) => curAdvSet.has(id))
                          .map((id) => advisoryById.get(id))
                          .filter(
                            (a): a is StoryFieldAdvisoryDto =>
                              Boolean(a) && a?.category === "PointOfNoReturn"
                          );
                        const bothAlt =
                          alternatePathStepIds.has(cur.stepId.trim().toLowerCase()) &&
                          alternatePathStepIds.has(next.stepId.trim().toLowerCase());
                        const sameFork =
                          Boolean(cur.decisionForkId && next.decisionForkId) &&
                          cur.decisionForkId === next.decisionForkId;
                        if ((sharedPointOfNoReturn.length > 0 && bothAlt) || sameFork) {
                          const statusA = getStepStatus(cur);
                          const statusB = getStepStatus(next);
                          const forkDone =
                            statusA === TaskStatusEnum.Success ||
                            statusB === TaskStatusEnum.Success;
                          const forkActive =
                            !forkDone &&
                            (statusA === TaskStatusEnum.Started ||
                              statusA === TaskStatusEnum.AvailableForFinish ||
                              statusB === TaskStatusEnum.Started ||
                              statusB === TaskStatusEnum.AvailableForFinish);
                          mainTicks.push({
                            key: `fork-${cur.stepId}-${next.stepId}`,
                            scrollKey: `fork-${cur.stepId}-${next.stepId}`,
                            label: `#${num}`,
                            title: `${t("story.decisionForkBadge")}: ${cur.title} / ${next.title}`,
                            isComplete: forkDone,
                            isActive: forkActive,
                            isCritConsequence: true,
                            isWarnConsequence: false,
                            isRecovery: false,
                          });
                          num++;
                          i++;
                          continue;
                        }
                      }
                      const stStatus = getStepStatus(cur);
                      const { isCrit, isWarn } = evalStepConsequence(cur);
                      mainTicks.push({
                        key: cur.stepId,
                        scrollKey: cur.stepId,
                        label: `#${num}`,
                        title: cur.title,
                        isComplete: stStatus === TaskStatusEnum.Success,
                        isActive:
                          stStatus === TaskStatusEnum.Started ||
                          stStatus === TaskStatusEnum.AvailableForFinish,
                        isCritConsequence: isCrit,
                        isWarnConsequence: isWarn,
                        isRecovery: false,
                      });
                      num++;
                    }

                    const recSteps = collapsedRecoverySteps.filter(isStepVisible);
                    recSteps.forEach((st, idx) => {
                      const stStatus = getStepStatus(st);
                      recoveryTicks.push({
                        key: st.stepId,
                        scrollKey: st.stepId,
                        label: `R${idx + 1}`,
                        title: st.title,
                        isComplete: stStatus === TaskStatusEnum.Success,
                        isActive:
                          stStatus === TaskStatusEnum.Started ||
                          stStatus === TaskStatusEnum.AvailableForFinish,
                        isCritConsequence: true,
                        isWarnConsequence: false,
                        isRecovery: true,
                      });
                    });
                  }

                  if (mainTicks.length === 0 && recoveryTicks.length === 0) return null;
                  const doneCount = mainTicks.filter((tk) => tk.isComplete).length;
                  const totalTickSlots =
                    mainTicks.length + (recoveryTicks.length > 0 ? 1 + recoveryTicks.length : 0);
                  let lastCompletedIdx = -1;
                  for (let idx = 0; idx < mainTicks.length; idx++) {
                    if (mainTicks[idx]?.isComplete) {
                      lastCompletedIdx = idx;
                    }
                  }
                  const completedTrackPct =
                    lastCompletedIdx < 0
                      ? 0
                      : totalTickSlots <= 1
                        ? 100
                        : (lastCompletedIdx / (totalTickSlots - 1)) * 100;
                  const allMainComplete = mainTicks.length > 0 && doneCount === mainTicks.length;

                  const handleTickClick = (tk: HeroTick) => {
                    if (tk.isRecovery) {
                      if (!recoveryOpen) {
                        pendingRecoveryScrollRef.current = tk.scrollKey;
                        setRecoveryOpen(true);
                      } else {
                        const el = stepRefs.current.get(tk.scrollKey);
                        el?.scrollIntoView?.({ behavior: "auto", block: "center" });
                      }
                      return;
                    }
                    const el = stepRefs.current.get(tk.scrollKey);
                    el?.scrollIntoView?.({ behavior: "smooth", block: "center" });
                  };

                  return (
                    <div class="nrc-story-hero-progress">
                      <div
                        class="nrc-story-hero-ticks"
                        role="group"
                        aria-label={activeChapter.name}
                      >
                        <div class="nrc-story-hero-track-bg">
                          <div
                            class={`nrc-story-hero-track-fill is-complete ${allMainComplete ? "is-all-complete" : ""}`}
                            style={{ width: `${completedTrackPct}%` }}
                          />
                        </div>
                        <div class="nrc-story-hero-tick-row">
                          {mainTicks.map((tk) => {
                            const statusClass = tk.isComplete
                              ? "is-complete"
                              : tk.isActive
                                ? "is-active"
                                : "is-locked";
                            const consequenceClass = tk.isCritConsequence
                              ? "is-consequence-critical"
                              : tk.isWarnConsequence
                                ? "is-consequence-warning"
                                : "";
                            const noteSuffix = tk.isCritConsequence
                              ? ` · ${t("story.severityCritical")}`
                              : tk.isWarnConsequence
                                ? ` · ${t("story.severityWarning")}`
                                : "";
                            return (
                              <button
                                key={tk.key}
                                type="button"
                                class={`nrc-story-hero-tick ${statusClass} ${consequenceClass}`.trim()}
                                title={`${tk.label} ${tk.title}${noteSuffix}`}
                                aria-label={`${tk.label} ${tk.title}${noteSuffix}`}
                                onClick={() => handleTickClick(tk)}
                              />
                            );
                          })}
                          {recoveryTicks.length > 0 && (
                            <span class="nrc-story-hero-tick-sep" aria-hidden="true" />
                          )}
                          {recoveryTicks.map((tk) => (
                            <button
                              key={tk.key}
                              type="button"
                              class={`nrc-story-hero-tick is-recovery ${tk.isComplete ? "is-complete" : ""}`}
                              title={`${tk.label} ${tk.title} · ${t("story.severityCritical")}`}
                              aria-label={`${tk.label} ${tk.title} · ${t("story.severityCritical")}`}
                              onClick={() => handleTickClick(tk)}
                            />
                          ))}
                        </div>
                      </div>
                      <span class="nrc-mono nrc-text-xs nrc-story-hero-progress-count">
                        {formatNumber(doneCount, locale)}/{formatNumber(mainTicks.length, locale)}
                      </span>
                    </div>
                  );
                })()}
              </div>
            </header>

            {ticketPartition.isTicketLayout
              ? (() => {
                  const hasAnyActivity = (steps: readonly StoryStepDto[]) =>
                    steps.some(
                      (step) => getStepStatus(step) !== TaskStatusEnum.Locked || isStepFocused(step)
                    );

                  const armoredCaseChoice = storyStatus?.armoredCaseChoice ?? "Undecided";
                  let inlineOpeningSteps: StoryStepDto[];
                  let collapsedCaseSteps: StoryStepDto[] = [];
                  let collapsedCaseBranchLabel = "";

                  if (
                    armoredCaseChoice === "KeptForSelf" &&
                    ticketPartition.openingPraporCase.length > 0 &&
                    !hasAnyActivity(ticketPartition.openingPraporCase)
                  ) {
                    inlineOpeningSteps = [
                      ...ticketPartition.openingStart,
                      ...ticketPartition.openingKeptCase,
                      ...ticketPartition.openingConverge,
                    ].sort((a, b) => a.order - b.order);
                    collapsedCaseSteps = ticketPartition.openingPraporCase;
                    collapsedCaseBranchLabel = tr(
                      t,
                      "story.ticketBranchPraporCase",
                      "Armored Case → Prapor"
                    );
                  } else if (
                    armoredCaseChoice === "GaveToPrapor" &&
                    ticketPartition.openingKeptCase.length > 0 &&
                    !hasAnyActivity(ticketPartition.openingKeptCase)
                  ) {
                    inlineOpeningSteps = [
                      ...ticketPartition.openingStart,
                      ...ticketPartition.openingPraporCase,
                      ...ticketPartition.openingConverge,
                    ].sort((a, b) => a.order - b.order);
                    collapsedCaseSteps = ticketPartition.openingKeptCase;
                    collapsedCaseBranchLabel = tr(
                      t,
                      "story.ticketBranchKeptCase",
                      "Armored Case → Kept"
                    );
                  } else {
                    inlineOpeningSteps = [
                      ...ticketPartition.openingStart,
                      ...ticketPartition.openingKeptCase,
                      ...ticketPartition.openingPraporCase,
                      ...ticketPartition.openingConverge,
                    ].sort((a, b) => a.order - b.order);
                  }

                  const visibleOpeningSteps = inlineOpeningSteps.filter(isStepVisible);
                  const visibleRfidSteps = ticketPartition.rfidShared.filter(isStepVisible);
                  const penaltyInline = hasAnyActivity(ticketPartition.rfidPenaltyFallback);
                  const visiblePenaltySteps =
                    ticketPartition.rfidPenaltyFallback.filter(isStepVisible);

                  const activeRecoverySteps = ticketPartition.recovery.filter(
                    (step) => getStepStatus(step) !== TaskStatusEnum.Locked || isStepFocused(step)
                  );
                  const tuckedRecoverySteps = ticketPartition.recovery.filter(
                    (step) => getStepStatus(step) === TaskStatusEnum.Locked && !isStepFocused(step)
                  );

                  const selectedEnding =
                    activeTicketRoute === "all"
                      ? null
                      : findEndingForTicketRoute(storyIndex, activeTicketRoute);
                  const selectedRouteIsPinned =
                    activeTicketRoute !== "all" && pinnedEnding?.routeKey === activeTicketRoute;

                  let seq = 0;
                  const nextNum = () => `#${++seq}`;

                  const renderRfidBlock = () => {
                    if (visibleRfidSteps.length === 0 && visiblePenaltySteps.length === 0) {
                      return null;
                    }
                    return (
                      <div class="nrc-story-section-block">
                        <div class="nrc-story-section-divider">
                          <span>
                            {tr(t, "story.ticketRfidHeading", "Kerman RFID Keycard Setup")}
                          </span>
                        </div>
                        <div class="nrc-story-steps-timeline">
                          {visibleRfidSteps.map((step) => renderStepCard(step, nextNum()))}
                          {penaltyInline &&
                            visiblePenaltySteps.map((step, idx) =>
                              renderStepCard(step, `F${idx + 1}`)
                            )}
                        </div>
                        {!penaltyInline && visiblePenaltySteps.length > 0 && (
                          <details class="nrc-story-branch-disclosure">
                            <summary class="nrc-story-journal-summary">
                              <strong>
                                {tr(
                                  t,
                                  "story.ticketPenaltyFallbackHeading",
                                  "Penalty Fallback ({count}) — only if Labs RFID step fails twice",
                                  { count: visiblePenaltySteps.length }
                                )}
                              </strong>
                            </summary>
                            <div class="nrc-story-recovery-body">
                              {visiblePenaltySteps.map((step, idx) =>
                                renderStepCard(step, `F${idx + 1}`)
                              )}
                            </div>
                          </details>
                        )}
                      </div>
                    );
                  };

                  const renderRouteBlock = (routeKey: TicketRouteKey, showDivider: boolean) => {
                    const routeSteps = ticketPartition.routes[routeKey].filter(isStepVisible);
                    if (routeSteps.length === 0) return null;
                    const ending = findEndingForTicketRoute(storyIndex, routeKey);
                    const routeTitle = ending?.title ?? TICKET_ROUTE_DEFAULT_TITLES[routeKey];
                    const liveState = ending
                      ? (endingLiveStateByKey.get(ending.endingId.trim().toLowerCase()) ??
                        endingLiveStateByKey.get(ending.systemName.trim().toLowerCase()) ??
                        "Achievable")
                      : "Achievable";

                    return (
                      <div
                        key={routeKey}
                        class="nrc-story-section-block"
                        data-ticket-route={routeKey}
                      >
                        {showDivider && (
                          <div class="nrc-story-section-divider">
                            <span>{routeTitle}</span>
                            <span
                              class={`nrc-story-state-badge is-compact ${getEndingStateCssClass(liveState)}`}
                            >
                              {getEndingStateLabel(liveState, t)}
                            </span>
                          </div>
                        )}
                        <div class="nrc-story-steps-timeline">
                          {routeSteps.map((step) => renderStepCard(step, nextNum()))}
                        </div>
                      </div>
                    );
                  };

                  return (
                    <>
                      <div class="nrc-story-section-block">
                        <div class="nrc-story-section-divider">
                          <span>
                            {tr(t, "story.ticketOpeningHeading", "Opening & Armored Case")}
                          </span>
                        </div>
                        <div class="nrc-story-steps-timeline">
                          {visibleOpeningSteps.map((step) => renderStepCard(step, nextNum()))}
                          {activeRecoverySteps.map((step, idx) =>
                            renderStepCard(step, `R${idx + 1}`)
                          )}
                        </div>
                        {collapsedCaseSteps.length > 0 && (
                          <details class="nrc-story-branch-disclosure">
                            <summary class="nrc-story-journal-summary">
                              <strong>
                                {tr(
                                  t,
                                  "story.ticketOtherCaseBranch",
                                  "Other Armored Case Path ({branch} · {count})",
                                  {
                                    branch: collapsedCaseBranchLabel,
                                    count: collapsedCaseSteps.length,
                                  }
                                )}
                              </strong>
                            </summary>
                            <div class="nrc-story-recovery-body">
                              {collapsedCaseSteps.map((step, idx) =>
                                renderStepCard(step, `C${idx + 1}`)
                              )}
                            </div>
                          </details>
                        )}
                      </div>

                      <div
                        class="nrc-story-route-bar"
                        role="region"
                        aria-label={tr(t, "story.ticketRoutesHeading", "Ending Routes")}
                      >
                        <div class="nrc-story-route-bar-head">
                          <span class="nrc-story-subhead">
                            {tr(t, "story.ticketRoutesHeading", "Ending Routes")}
                          </span>
                          {selectedEnding && (
                            <button
                              type="button"
                              class={`nrc-btn nrc-btn-xs nrc-story-pin-btn ${selectedRouteIsPinned ? "is-pinned" : ""}`}
                              aria-pressed={selectedRouteIsPinned}
                              onClick={() => appStore.togglePinnedEnding(selectedEnding.endingId)}
                            >
                              <IconPin size={12} filled={selectedRouteIsPinned} />
                              <span>
                                {selectedRouteIsPinned
                                  ? tr(t, "story.pinnedEnding", "Pinned")
                                  : tr(t, "story.pinEnding", "Pin Goal")}
                              </span>
                            </button>
                          )}
                        </div>
                        <div class="nrc-story-route-pills" role="tablist">
                          {TICKET_ROUTE_ORDER.map((routeKey) => {
                            const ending = findEndingForTicketRoute(storyIndex, routeKey);
                            const routeTitle =
                              ending?.title ?? TICKET_ROUTE_DEFAULT_TITLES[routeKey];
                            const liveState = ending
                              ? (endingLiveStateByKey.get(ending.endingId.trim().toLowerCase()) ??
                                endingLiveStateByKey.get(ending.systemName.trim().toLowerCase()) ??
                                "Achievable")
                              : "Achievable";
                            const routeSteps =
                              ticketPartition.routes[routeKey].filter(isStepVisible);
                            const doneCount = routeSteps.filter(
                              (step) => getStepStatus(step) === TaskStatusEnum.Success
                            ).length;
                            const isSelected = activeTicketRoute === routeKey;
                            const isPinnedRoute = pinnedEnding?.routeKey === routeKey;

                            return (
                              <button
                                key={routeKey}
                                type="button"
                                role="tab"
                                aria-selected={isSelected}
                                class={`nrc-story-route-pill ${isSelected ? "is-active" : ""} ${isPinnedRoute ? "is-pinned-goal" : ""} ${getEndingStateCssClass(liveState)}`}
                                onClick={() => setManualTicketRoute(routeKey)}
                              >
                                {isPinnedRoute && <IconPin size={11} filled />}
                                <span class="nrc-story-route-pill-name">{routeTitle}</span>
                                <span class="nrc-story-route-pill-count nrc-mono">
                                  {doneCount}/{routeSteps.length}
                                </span>
                              </button>
                            );
                          })}
                          <button
                            type="button"
                            role="tab"
                            aria-selected={activeTicketRoute === "all"}
                            class={`nrc-story-route-pill ${activeTicketRoute === "all" ? "is-active" : ""}`}
                            onClick={() => setManualTicketRoute("all")}
                          >
                            <span class="nrc-story-route-pill-name">
                              {tr(t, "story.ticketRouteAll", "All Routes")}
                            </span>
                          </button>
                        </div>
                      </div>

                      {activeTicketRoute === "survivor" ? (
                        renderRouteBlock("survivor", true)
                      ) : activeTicketRoute === "all" ? (
                        <>
                          {renderRfidBlock()}
                          {TICKET_ROUTE_ORDER.map((routeKey) => renderRouteBlock(routeKey, true))}
                        </>
                      ) : (
                        <>
                          {renderRfidBlock()}
                          {renderRouteBlock(activeTicketRoute, true)}
                        </>
                      )}

                      {tuckedRecoverySteps.length > 0 && (
                        <details
                          class="nrc-story-recovery-group"
                          open={recoveryOpen}
                          onToggle={(e) =>
                            setRecoveryOpen((e.currentTarget as HTMLDetailsElement).open)
                          }
                        >
                          <summary class="nrc-story-journal-summary">
                            <strong>
                              {tr(
                                t,
                                "story.recoveryStepsHeading",
                                "Recovery Steps ({count}) — only if Lightkeeper trust is broken",
                                { count: tuckedRecoverySteps.length }
                              )}
                            </strong>
                          </summary>
                          <div class="nrc-story-recovery-body">
                            {tuckedRecoverySteps.map((step, idx) =>
                              renderStepCard(step, `R${idx + 1}`)
                            )}
                          </div>
                        </details>
                      )}
                    </>
                  );
                })()
              : (() => {
                  const visibleMainSteps = mainSteps.filter(isStepVisible);
                  const timelineItems: Array<
                    | { kind: "single"; step: StoryStepDto; num: number }
                    | {
                        kind: "fork";
                        steps: StoryStepDto[];
                        num: number;
                        sharedAdvisories: StoryFieldAdvisoryDto[];
                      }
                  > = [];
                  let displayNum = 1;
                  for (let i = 0; i < visibleMainSteps.length; i++) {
                    const current = visibleMainSteps[i];
                    const next = visibleMainSteps[i + 1];
                    if (next) {
                      const curAdvSet = new Set(
                        current.advisoryIds.map((id) => id.trim().toLowerCase())
                      );
                      const sharedAdvisories = next.advisoryIds
                        .map((id) => id.trim().toLowerCase())
                        .filter((id) => curAdvSet.has(id))
                        .map((id) => advisoryById.get(id))
                        .filter(
                          (a): a is StoryFieldAdvisoryDto =>
                            Boolean(a) && a?.category === "PointOfNoReturn"
                        );
                      const bothAlternate =
                        alternatePathStepIds.has(current.stepId.trim().toLowerCase()) &&
                        alternatePathStepIds.has(next.stepId.trim().toLowerCase());
                      const sameFork =
                        Boolean(current.decisionForkId && next.decisionForkId) &&
                        current.decisionForkId === next.decisionForkId;

                      if ((sharedAdvisories.length > 0 && bothAlternate) || sameFork) {
                        timelineItems.push({
                          kind: "fork",
                          steps: [current, next],
                          num: displayNum++,
                          sharedAdvisories,
                        });
                        i++;
                        continue;
                      }
                    }
                    timelineItems.push({ kind: "single", step: current, num: displayNum++ });
                  }

                  return (
                    <>
                      <div class="nrc-story-steps-timeline">
                        {timelineItems.map((entry) => {
                          if (entry.kind === "single") {
                            return renderStepCard(entry.step, `#${entry.num}`);
                          }
                          const suppressSet = new Set(
                            entry.sharedAdvisories.map((a) => a.advisoryId.trim().toLowerCase())
                          );
                          const chosenForkStep =
                            entry.steps.find((s) => getStepStatus(s) === TaskStatusEnum.Success) ??
                            null;
                          const isForkResolved =
                            Boolean(chosenForkStep) || isActiveChapterCompleted;
                          const forkKey = `fork-${entry.steps.map((s) => s.stepId).join("-")}`;
                          return (
                            <section
                              key={forkKey}
                              class={`nrc-story-fork-group ${isForkResolved ? "is-resolved" : ""}`}
                              ref={(el) => {
                                if (el) stepRefs.current.set(forkKey, el);
                                else stepRefs.current.delete(forkKey);
                              }}
                            >
                              <div class="nrc-story-fork-group-head">
                                <span class="nrc-story-step-num nrc-mono">#{entry.num}</span>
                                <strong>{t("story.decisionForkBadge")}</strong>
                                {!isForkResolved && (
                                  <span class="nrc-text-xs nrc-text-muted">
                                    {tr(t, "story.chooseOnePath", "Choose one path")}
                                  </span>
                                )}
                              </div>
                              {!isForkResolved &&
                                entry.sharedAdvisories.map((adv) => {
                                  const localizedAdv = getLocalizedStoryAdvisory(
                                    adv.advisoryId,
                                    adv.title,
                                    adv.message,
                                    t
                                  );
                                  return (
                                    <div
                                      key={adv.advisoryId}
                                      class={`nrc-story-warning-banner ${getSeverityCssClass(adv.severity)}`}
                                      role={adv.severity === "Critical" ? "alert" : "note"}
                                    >
                                      <div class="nrc-story-warning-head">
                                        {renderSeverityIcon(
                                          adv.severity,
                                          getSeverityLabel(adv.severity, t)
                                        )}
                                        <strong>{localizedAdv.title}</strong>
                                      </div>
                                      <p class="nrc-story-warning-body">{localizedAdv.message}</p>
                                    </div>
                                  );
                                })}
                              <div class="nrc-story-fork-options">
                                {entry.steps.map((forkStep, fIdx) => (
                                  <div key={forkStep.stepId} class="nrc-story-fork-option-col">
                                    {fIdx > 0 && (
                                      <div class="nrc-story-fork-or nrc-mono" aria-hidden="true">
                                        {t("common.or").toUpperCase()}
                                      </div>
                                    )}
                                    {renderStepCard(
                                      forkStep,
                                      `#${entry.num}${String.fromCharCode(65 + fIdx)}`,
                                      null,
                                      suppressSet,
                                      true
                                    )}
                                  </div>
                                ))}
                              </div>
                            </section>
                          );
                        })}
                      </div>

                      {collapsedRecoverySteps.length > 0 && (
                        <details
                          class="nrc-story-recovery-group"
                          open={recoveryOpen}
                          onToggle={(e) =>
                            setRecoveryOpen((e.currentTarget as HTMLDetailsElement).open)
                          }
                        >
                          <summary class="nrc-story-journal-summary">
                            <strong>
                              {tr(
                                t,
                                "story.recoveryStepsHeading",
                                "Recovery Steps ({count}) — only if Lightkeeper trust is broken",
                                { count: collapsedRecoverySteps.length }
                              )}
                            </strong>
                          </summary>
                          <div class="nrc-story-recovery-body">
                            {collapsedRecoverySteps.map((step, idx) =>
                              renderStepCard(step, `R${idx + 1}`)
                            )}
                          </div>
                        </details>
                      )}
                    </>
                  );
                })()}

            <details class="nrc-story-journal">
              <summary class="nrc-story-journal-summary">
                <strong>
                  {t("story.journalHeading", {
                    unlocked: unlockedNotesCount,
                    total: chapterNotes.length,
                  })}
                </strong>
              </summary>
              <div class="nrc-story-journal-body">
                {chapterNotes.length === 0 ? (
                  <p class="nrc-text-muted nrc-text-sm">{t("story.journalEmpty")}</p>
                ) : (
                  chapterNotes.map(({ stepTitle, note, unlocked }) => {
                    const showText = unlocked || spoilerMode === "full";
                    return (
                      <div
                        key={note.noteId}
                        class={`nrc-story-journal-entry ${unlocked ? "is-unlocked" : "is-locked"}`}
                      >
                        <div class="nrc-story-journal-entry-head">
                          <strong>{stepTitle}</strong>
                          <span class="nrc-tag">{note.stage}</span>
                        </div>
                        <p class="nrc-text-sm nrc-text-secondary">
                          {showText ? note.text : t("story.journalLocked")}
                        </p>
                      </div>
                    );
                  })
                )}
              </div>
            </details>
          </>
        )}
      </section>
    </div>
  );
}
