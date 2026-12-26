import type { JSX } from "preact";
import { useCallback, useEffect, useMemo, useState } from "preact/hooks";
import { IconAlert } from "../../components/Icons";
import { buildLowercaseRecordMap } from "../../domain/lookup";
import { type Translator, translateWithFallback as tr } from "../../i18n";
import { useTranslation } from "../../i18n/useTranslation";
import { appStore, type StorySpoilerMode, useAppStore } from "../../state/store";
import type {
  StoryEvidenceItemDto,
  StoryEvidenceLiveState,
  StoryIndexResponseDto,
  StoryStatusResponseDto,
} from "../../types/api";
import { StoryTapesTab } from "./StoryTapesTab";
import {
  getEvidenceStateCssClass,
  getEvidenceStateLabel,
  isStoryEvidenceRevealed,
} from "./storyHelpers";

function formatEvidenceMarginLabel(margin: number, t: Translator): string {
  if (margin < 0) return t("story.evidenceMarginDeficit", { count: Math.abs(margin) });
  if (margin === 0) return t("story.evidenceMarginZero");
  return t("story.evidenceMarginSpare", { count: margin });
}

function getEvidenceMarginPillClass(margin: number): string {
  if (margin < 0) return "is-critical";
  if (margin === 0) return "is-warning";
  return "is-ok";
}

function resolveEvidenceWarningText(
  item: StoryEvidenceItemDto,
  sourceStepTitle: string | null,
  t: Translator
): string | null {
  if (!item.missableWarning) return null;
  if (sourceStepTitle) {
    return t("story.evidenceMissableStep", { step: sourceStepTitle });
  }
  return item.missableWarning;
}

interface StoryEvidenceTabProps {
  storyIndex: StoryIndexResponseDto;
  storyStatus: StoryStatusResponseDto | null;
  spoilerMode?: StorySpoilerMode;
  initialLoreSection?: "tapes" | "minor";
}

type EvidenceFilter = "all" | StoryEvidenceLiveState;
type LoreSection = "tapes" | "minor";

export function StoryEvidenceTab({
  storyIndex,
  storyStatus,
  spoilerMode = "full",
  initialLoreSection,
}: StoryEvidenceTabProps): JSX.Element {
  const { t } = useTranslation();
  const { focusedStoryTapeId } = useAppStore();
  const [filter, setFilter] = useState<EvidenceFilter>("all");
  const [loreSection, setLoreSection] = useState<LoreSection>(initialLoreSection ?? "tapes");
  const evidenceRevealed =
    spoilerMode === "full" || isStoryEvidenceRevealed(storyIndex, storyStatus);

  useEffect(() => {
    if (initialLoreSection) {
      setLoreSection(initialLoreSection);
    }
  }, [initialLoreSection]);

  useEffect(() => {
    if (focusedStoryTapeId) {
      setLoreSection("tapes");
    }
  }, [focusedStoryTapeId]);

  const catalog = storyIndex.evidenceCatalog;
  const majorTotal = catalog.majorItems.length;
  const minorTotal = catalog.minorItems.length;
  const majorRequired = storyStatus?.majorEvidenceRequired ?? catalog.majorRequiredCount ?? 8;
  const majorDelivered = storyStatus?.majorEvidenceDelivered ?? 0;
  const majorLost = storyStatus?.majorEvidenceLost ?? 0;
  const intelLevel = storyStatus?.intelCenterLevel ?? 0;
  const margin = majorTotal - majorLost - majorRequired;
  const progressPct =
    majorRequired > 0 ? Math.min(100, Math.round((majorDelivered / majorRequired) * 100)) : 0;

  const stepTitleByLowerId = useMemo(() => {
    const map = new Map<string, string>();
    for (const ch of storyIndex.chapters) {
      for (const step of ch.steps ?? []) {
        const key = step.stepId.trim().toLowerCase();
        if (key && step.title) {
          map.set(key, step.title);
        }
      }
    }
    return map;
  }, [storyIndex.chapters]);

  const evidenceStateByLowerId = useMemo(
    () => buildLowercaseRecordMap(storyStatus?.evidenceStates),
    [storyStatus?.evidenceStates]
  );

  const getItemState = useCallback(
    (item: StoryEvidenceItemDto): StoryEvidenceLiveState =>
      evidenceStateByLowerId.get(item.variableId.trim().toLowerCase()) ??
      evidenceStateByLowerId.get(item.itemTpl.trim().toLowerCase()) ??
      "Missing",
    [evidenceStateByLowerId]
  );

  const filteredMajor = useMemo(
    () => catalog.majorItems.filter((item) => filter === "all" || getItemState(item) === filter),
    [catalog.majorItems, filter, getItemState]
  );

  const groupedMinor = useMemo(() => {
    const groups = new Map<
      string,
      { chapterId: string | null; chapterName: string; items: StoryEvidenceItemDto[] }
    >();
    for (const item of catalog.minorItems) {
      const key = item.chapterId ?? "__other__";
      const existing = groups.get(key);
      if (existing) {
        existing.items.push(item);
      } else {
        groups.set(key, {
          chapterId: item.chapterId,
          chapterName: item.chapterName ?? item.chapterId ?? t("common.none"),
          items: [item],
        });
      }
    }
    return Array.from(groups.values());
  }, [catalog.minorItems, t]);

  const filterChips: Array<{ id: EvidenceFilter; label: string }> = [
    { id: "all", label: t("story.evidenceFilterAll") },
    { id: "Missing", label: t("story.evidenceStateMissing") },
    { id: "NeedsInteract", label: t("story.evidenceStateNeedsInteract") },
    { id: "ReadyToDeliver", label: t("story.evidenceStateReadyToDeliver") },
    { id: "Delivered", label: t("story.evidenceStateDelivered") },
    { id: "Lost", label: t("story.evidenceStateLost") },
  ];

  const marginLabel = formatEvidenceMarginLabel(margin, t);

  return (
    <div class="nrc-story-evidence-tab">
      {/* Gameplay-Required Tier: Major Evidence (8 of 9 required for Savior) */}
      <section class="nrc-story-intel-section">
        <div class="nrc-story-intel-tier-head">
          <div class="nrc-tag-row">
            <span class="nrc-tag nrc-tag-kappa">
              {tr(t, "story.tierRequiredBadge", "Required for Savior")}
            </span>
            <h2 class="nrc-section-heading">{t("story.evidenceHeading")}</h2>
          </div>
          <span class="nrc-text-xs nrc-text-muted">
            {tr(
              t,
              "story.majorEvidenceExplainer",
              "Collected across Chapters 04–10 and handed to Mr. Kerman in The Ticket (8 of 9 needed)."
            )}
          </span>
        </div>

        {!evidenceRevealed ? (
          <div class="nrc-empty-state" data-testid="story-evidence-progressive-gate">
            <strong>
              {tr(
                t,
                "story.evidenceProgressiveTitle",
                "Evidence tracking unlocks later in the story"
              )}
            </strong>
            <p>
              {tr(
                t,
                "story.evidenceProgressiveHint",
                "Evidence items appear here once you progress past Tour or find your first piece of evidence. Switch to All Spoilers to preview ahead."
              )}
            </p>
            <button
              type="button"
              class="nrc-btn nrc-btn-xs nrc-btn-primary"
              onClick={() => appStore.setStorySpoilerMode("full")}
            >
              {t("story.spoilerFull")}
            </button>
          </div>
        ) : (
          <>
            <div class="nrc-story-evidence-toolbar">
              <div class="nrc-story-evidence-summary-top">
                <span class="nrc-text-xs nrc-text-secondary nrc-mono">
                  {t("story.evidenceSummary", {
                    delivered: majorDelivered,
                    required: majorRequired,
                    total: majorTotal,
                  })}
                </span>
                <div class="nrc-tag-row">
                  <span class={`nrc-story-margin-pill ${getEvidenceMarginPillClass(margin)}`}>
                    {marginLabel}
                  </span>
                  {majorLost > 0 && (
                    <span class="nrc-story-margin-pill is-critical">
                      {t("story.evidenceLostCount", { count: majorLost })}
                    </span>
                  )}
                  <span class={`nrc-tag ${intelLevel >= 3 ? "is-ok" : "is-warning"}`}>
                    {intelLevel >= 3
                      ? t("story.intelCenterReady")
                      : t("story.intelCenterNeeded", { current: intelLevel })}
                  </span>
                </div>
              </div>

              <div class="nrc-progress-track is-thin">
                <div
                  class={`nrc-progress-fill ${majorDelivered >= majorRequired ? "is-complete" : ""}`}
                  style={{ width: `${progressPct}%` }}
                />
              </div>

              <div class="nrc-story-filter-chips" role="group">
                {filterChips.map((chip) => (
                  <button
                    key={chip.id}
                    type="button"
                    class={`nrc-btn nrc-btn-xs ${filter === chip.id ? "nrc-btn-primary" : ""}`}
                    aria-pressed={filter === chip.id}
                    onClick={() => setFilter(chip.id)}
                  >
                    {chip.label}
                  </button>
                ))}
              </div>
            </div>

            {filteredMajor.length === 0 ? (
              <p class="nrc-text-muted nrc-text-sm">{t("story.evidenceEmpty")}</p>
            ) : (
              <div class="nrc-story-major-table">
                {filteredMajor.map((item) => {
                  const liveState = getItemState(item);
                  const sourceStepTitle = item.sourceStepId
                    ? (stepTitleByLowerId.get(item.sourceStepId.trim().toLowerCase()) ?? null)
                    : null;
                  const warningText = resolveEvidenceWarningText(item, sourceStepTitle, t);

                  return (
                    <article
                      key={item.variableId}
                      class={`nrc-story-major-row ${getEvidenceStateCssClass(liveState)}`}
                      data-evidence-id={item.variableId}
                    >
                      <div class="nrc-story-major-row-main">
                        <span
                          class={`nrc-story-evidence-pill is-compact ${getEvidenceStateCssClass(liveState)}`}
                        >
                          {getEvidenceStateLabel(liveState, t)}
                        </span>
                        <strong class="nrc-story-evidence-name">{item.name}</strong>
                        <div class="nrc-tag-row">
                          {item.chapterId && (
                            <button
                              type="button"
                              class="nrc-link-chip"
                              onClick={() =>
                                appStore.openStoryChapter(
                                  item.chapterId ?? "",
                                  "chapters",
                                  item.sourceStepId ?? undefined
                                )
                              }
                            >
                              {item.chapterName ?? item.chapterId}
                            </button>
                          )}
                          {item.isTape && (
                            <button
                              type="button"
                              class="nrc-tag nrc-story-tape-chip"
                              onClick={() => {
                                setLoreSection("tapes");
                                appStore.openStoryTape(item.itemTpl || item.name);
                              }}
                            >
                              {t("story.evidenceTapeTag")}
                            </button>
                          )}
                        </div>
                      </div>
                      {warningText && (
                        <div class="nrc-story-evidence-warning">
                          <IconAlert size={12} />
                          <span>{warningText}</span>
                        </div>
                      )}
                    </article>
                  );
                })}
              </div>
            )}
          </>
        )}
      </section>

      {/* Optional Lore Tier: Audio Tapes & Minor Clues */}
      <section class="nrc-story-intel-section nrc-story-lore-section">
        <div class="nrc-story-intel-tier-head">
          <div class="nrc-tag-row">
            <span class="nrc-tag">{tr(t, "story.tierOptionalLoreBadge", "Optional Lore")}</span>
            <h2 class="nrc-section-heading">
              {tr(t, "story.optionalLoreHeading", "Audio Tapes & Minor Clues")}
            </h2>
          </div>
          <div
            class="nrc-segmented"
            role="group"
            aria-label={tr(t, "story.optionalLoreHeading", "Audio Tapes & Minor Clues")}
          >
            <button
              type="button"
              class={`nrc-seg-btn ${loreSection === "tapes" ? "is-active" : ""}`}
              aria-pressed={loreSection === "tapes"}
              onClick={() => setLoreSection("tapes")}
            >
              {t("story.tabTapes")} ({storyIndex.tapes.length})
            </button>
            <button
              type="button"
              class={`nrc-seg-btn ${loreSection === "minor" ? "is-active" : ""}`}
              aria-pressed={loreSection === "minor"}
              onClick={() => setLoreSection("minor")}
            >
              {t("story.evidenceTierMinor", { count: minorTotal })}
            </button>
          </div>
        </div>

        {loreSection === "tapes" ? (
          <StoryTapesTab
            storyIndex={storyIndex}
            storyStatus={storyStatus}
            spoilerMode={spoilerMode}
          />
        ) : (
          <div class="nrc-story-minor-groups">
            {groupedMinor.length === 0 ? (
              <p class="nrc-text-muted nrc-text-sm">{t("story.evidenceEmpty")}</p>
            ) : (
              groupedMinor.map((group) => (
                <details
                  key={group.chapterId ?? group.chapterName}
                  class="nrc-story-minor-group nrc-story-minor-disclosure"
                >
                  <summary class="nrc-story-minor-group-head">
                    <strong>
                      {group.chapterName} ({group.items.length})
                    </strong>
                    {group.chapterId && (
                      <button
                        type="button"
                        class="nrc-btn nrc-btn-xs"
                        onClick={(e) => {
                          e.preventDefault();
                          e.stopPropagation();
                          appStore.openStoryChapter(group.chapterId ?? "", "chapters");
                        }}
                      >
                        {t("story.jumpToChapter")}
                      </button>
                    )}
                  </summary>
                  <div class="nrc-story-minor-list">
                    {group.items.map((item) => {
                      const liveState = getItemState(item);
                      return (
                        <div key={item.variableId} class="nrc-story-minor-row">
                          <span class="nrc-story-minor-name">{item.name}</span>
                          <div class="nrc-tag-row">
                            {item.isTape && (
                              <span class="nrc-tag">{t("story.evidenceTapeTag")}</span>
                            )}
                            <span
                              class={`nrc-story-evidence-pill is-compact ${getEvidenceStateCssClass(liveState)}`}
                            >
                              {getEvidenceStateLabel(liveState, t)}
                            </span>
                          </div>
                        </div>
                      );
                    })}
                  </div>
                </details>
              ))
            )}
          </div>
        )}
      </section>
    </div>
  );
}
