import type { JSX } from "preact";
import { useEffect, useMemo, useRef, useState } from "preact/hooks";
import { IconAlert } from "../../components/Icons";
import { TaskStatusBadge } from "../../components/StatusViews";
import { buildLowercaseRecordMap } from "../../domain/lookup";
import {
  type BuiltTaskIndex,
  extractMapIdsFromRef,
  formatMapRefLabel,
  isNonRaidMapId,
} from "../../domain/taskIndex";
import { formatNumber, type Translator, translateWithFallback as tr } from "../../i18n";
import { useTranslation } from "../../i18n/useTranslation";
import { appStore, type StorySpoilerMode, useAppStore } from "../../state/store";
import type {
  StoryChapterLiveStatusDto,
  StoryFieldAdvisoryDto,
  StoryIndexResponseDto,
  StoryStatusResponseDto,
  StoryStepDto,
  TaskStatus,
} from "../../types/api";
import { TaskStatus as TaskStatusEnum } from "../../types/api";
import {
  getDisplayStoryTraderName,
  getFailTriggerSeverityLabel,
  getSeverityCssClass,
  getSeverityLabel,
  resolveActiveStoryChapter,
} from "./storyHelpers";

function getStoryStepStatusClass(status: TaskStatus): string {
  if (status === TaskStatusEnum.Success) return "is-complete";
  if (status === TaskStatusEnum.Started || status === TaskStatusEnum.AvailableForFinish) {
    return "is-active";
  }
  if (status === TaskStatusEnum.Fail) return "is-failed";
  return "";
}

const LIGHTKEEPER_RECOVERY_STEP_IDS = new Set([
  "68f4d98bd2016ca1a60461a4",
  "68f4d9a36fecaa2fae0019fb",
]);

const LARGE_LOCKED_OBJECTIVE_THRESHOLD = 8;

function isRecoveryStep(step: StoryStepDto): boolean {
  return (
    LIGHTKEEPER_RECOVERY_STEP_IDS.has(step.stepId.trim().toLowerCase()) ||
    /^restore access to lightkeeper/i.test(step.title.trim())
  );
}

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
}

export function StoryChaptersTab({
  storyIndex,
  storyStatus,
  taskIndex,
  selectedChapterId,
  spoilerMode,
}: StoryChaptersTabProps): JSX.Element {
  const { locale, t } = useTranslation();
  const { focusedStoryStepId } = useAppStore();
  const focusedStepLower = focusedStoryStepId?.trim().toLowerCase() || null;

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
  const stepRefs = useRef<Map<string, HTMLElement>>(new Map());

  useEffect(() => {
    setExpandedCompletedSteps(new Set());
    setExpandedLargeSteps(new Set());
  }, [activeChapter?.chapterId]);

  const alternatePathStepIds = useMemo(() => {
    const stepIdsInChapter = new Set(orderedSteps.map((s) => s.stepId.trim().toLowerCase()));
    const alternates = new Set<string>();
    for (const step of orderedSteps) {
      const selfLower = step.stepId.trim().toLowerCase();
      for (const trigger of step.failTriggers) {
        const targetLower = trigger.targetId?.trim().toLowerCase();
        if (targetLower && targetLower !== selfLower && stepIdsInChapter.has(targetLower)) {
          alternates.add(selfLower);
          alternates.add(targetLower);
        }
      }
    }
    const finishers = orderedSteps.filter((s) => s.isFinisher);
    if (finishers.length > 1) {
      for (const fin of finishers) {
        alternates.add(fin.stepId.trim().toLowerCase());
      }
    }
    return alternates;
  }, [orderedSteps]);

  const { mainSteps, collapsedRecoverySteps } = useMemo(() => {
    const main: StoryStepDto[] = [];
    const recovery: StoryStepDto[] = [];
    for (const step of orderedSteps) {
      const live =
        storyStatus?.stepStatuses[step.stepId] ??
        stepStatusByLowerId.get(step.stepId.trim().toLowerCase());
      const st = (live?.status ?? TaskStatusEnum.Locked) as TaskStatus;
      const isFocused =
        focusedStepLower !== null && step.stepId.trim().toLowerCase() === focusedStepLower;
      if (isRecoveryStep(step) && st === TaskStatusEnum.Locked && !isFocused) {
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
    for (const step of orderedSteps) {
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

  const renderStepCard = (step: StoryStepDto): JSX.Element | null => {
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
      const adv = advisoryById.get(advId.trim().toLowerCase());
      if (adv) stepAdvisories.push(adv);
    }

    const isFocusedStep =
      focusedStepLower !== null && step.stepId.trim().toLowerCase() === focusedStepLower;
    const hasSafetyWarnings = step.failTriggers.length > 0 || stepAdvisories.length > 0;
    const hideInProgressive =
      spoilerMode === "progressive" &&
      step.isHidden &&
      stepStatus === TaskStatusEnum.Locked &&
      !hasSafetyWarnings &&
      !isFocusedStep;

    if (hideInProgressive) {
      return null;
    }

    const stepMapIds = extractMapIdsFromRef(step.map).filter((id) => !isNonRaidMapId(id));
    const stepMapLabel = formatMapRefLabel(step.map, taskIndex.mapById);
    const displayTrader = getDisplayStoryTraderName(step.traderId, step.traderName);
    const hasInlineMeta = Boolean(displayTrader) || stepMapIds.length > 0 || Boolean(stepMapLabel);
    const isCompletedStep = stepStatus === TaskStatusEnum.Success;
    const isCollapsed =
      isCompletedStep && !isFocusedStep && !expandedCompletedSteps.has(step.stepId);

    if (isCollapsed) {
      return (
        <article
          key={step.stepId}
          ref={(el) => {
            if (el) stepRefs.current.set(step.stepId, el);
            else stepRefs.current.delete(step.stepId);
          }}
          class="nrc-story-step-card is-complete is-collapsed-complete"
          data-step-id={step.stepId}
        >
          <div class="nrc-story-step-collapsed-row">
            <div class="nrc-story-step-title-group">
              <span class="nrc-ok-text nrc-mono" aria-hidden="true">
                ✓
              </span>
              <span class="nrc-story-step-num nrc-mono">#{step.order + 1}</span>
              <h3 class="nrc-story-step-title">{step.title}</h3>
            </div>
            <div class="nrc-tag-row">
              <TaskStatusBadge status={stepStatus} compact />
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

    // Curated advisories already explain step-specific hazards in plain language; only keep
    // auto-generated EvidenceLoss triggers alongside them so cards never double-stack alerts.
    const visibleFailTriggers =
      stepAdvisories.length > 0
        ? step.failTriggers.filter((trigger) => trigger.severity === "EvidenceLoss")
        : step.failTriggers;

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

    const isAlternatePath = alternatePathStepIds.has(step.stepId.trim().toLowerCase());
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
              <span class="nrc-story-step-num nrc-mono">#{step.order + 1}</span>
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
            <TaskStatusBadge status={stepStatus} compact />
            {isCompletedStep && (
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

        {/* Pinned high-visibility Fail-Point & Advisory Banners — ALWAYS visible even in Progressive mode */}
        {visibleFailTriggers.map((trigger) => {
          const isSevere =
            trigger.severity === "EndingLockout" || trigger.severity === "EvidenceLoss";
          const endingNames = trigger.affectedEndingIds
            .map((id) => endingTitleById.get(id.toLowerCase()) ?? id)
            .filter(Boolean);
          return (
            <div
              key={trigger.conditionId}
              class={`nrc-story-warning-banner ${isSevere ? "is-critical" : "is-warning"}`}
              role="alert"
            >
              <div class="nrc-story-warning-head">
                <IconAlert size={14} />
                <strong>{t("story.failBannerTitle")}</strong>
                <span class="nrc-story-severity-pill is-compact">
                  {getFailTriggerSeverityLabel(trigger.severity, t)}
                </span>
                {endingNames.length > 0 && (
                  <span class="nrc-text-xs">
                    {t("story.affectedEndings", {
                      endings: endingNames.join(", "),
                    })}
                  </span>
                )}
              </div>
              <p class="nrc-story-warning-body">{trigger.summary}</p>
            </div>
          );
        })}

        {stepAdvisories.map((adv) => (
          <div
            key={adv.advisoryId}
            class={`nrc-story-warning-banner ${getSeverityCssClass(adv.severity)}`}
            role={adv.severity === "Critical" ? "alert" : "note"}
          >
            <div class="nrc-story-warning-head">
              <IconAlert size={14} />
              <strong>{adv.title}</strong>
              <span class="nrc-story-severity-pill is-compact">
                {getSeverityLabel(adv.severity, t)}
              </span>
            </div>
            <p class="nrc-story-warning-body">{adv.message}</p>
          </div>
        ))}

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
                            {showFirBadge && (
                              <span class="nrc-fir-badge" title={t("tooltip.fir")}>
                                FIR
                              </span>
                            )}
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
                                onClick={() => appStore.setStoryTab("tapes")}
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
                        <span class="nrc-story-obj-text">{obj.text}</span>
                        {showFirBadge && (
                          <span class="nrc-fir-badge" title={t("tooltip.fir")}>
                            FIR
                          </span>
                        )}
                      </div>
                      {displayHint && <div class="nrc-story-obj-hint">{displayHint}</div>}
                      {hasObjTags && (
                        <div class="nrc-tag-row">
                          {obj.isOptional && <span class="nrc-tag">{t("story.stepOptional")}</span>}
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
                              onClick={() => appStore.setStoryTab("tapes")}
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
            const total = live?.totalSteps ?? chapter.steps.length;
            const completed = live?.completedSteps ?? 0;
            const pct = total > 0 ? Math.round((completed / total) * 100) : 0;
            const status = (live?.status ?? TaskStatusEnum.Locked) as TaskStatus;
            const isSelected = activeChapter?.chapterId === chapter.chapterId;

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
                <div class="nrc-progress-track is-thin">
                  <div
                    class={`nrc-progress-fill ${status === TaskStatusEnum.Success ? "is-complete" : ""}`}
                    style={{ width: `${pct}%` }}
                  />
                </div>
                <div class="nrc-story-chapter-item-meta nrc-mono">
                  <span>
                    {completed}/{total}
                  </span>
                  {chapter.failPointCount > 0 && (
                    <span class="nrc-story-fail-count">
                      <IconAlert size={11} />{" "}
                      {t("story.failPointsBadge", { count: chapter.failPointCount })}
                    </span>
                  )}
                </div>
              </button>
            );
          })}
        </div>
      </aside>

      <section class="nrc-story-chapter-detail">
        {activeChapter && (
          <>
            <header class="nrc-story-chapter-hero">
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
                    const live = chapterLiveById.get(activeChapter.chapterId.trim().toLowerCase());
                    const status = (live?.status ?? TaskStatusEnum.Locked) as TaskStatus;
                    return <TaskStatusBadge status={status} />;
                  })()}
                </div>
              </div>
              {activeChapter.description && (
                <p class="nrc-text-sm nrc-text-secondary">{activeChapter.description}</p>
              )}
            </header>

            <div class="nrc-story-steps-timeline">{mainSteps.map(renderStepCard)}</div>

            {collapsedRecoverySteps.length > 0 && (
              <details class="nrc-story-recovery-group">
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
                  {collapsedRecoverySteps.map(renderStepCard)}
                </div>
              </details>
            )}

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
