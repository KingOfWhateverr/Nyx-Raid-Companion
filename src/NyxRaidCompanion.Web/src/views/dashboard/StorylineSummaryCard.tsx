import type { JSX } from "preact";
import { useMemo } from "preact/hooks";
import { IconAlert, IconPin } from "../../components/Icons";
import { formatNumber, type Translator, translateWithFallback as tr } from "../../i18n";
import { appStore, type StorySpoilerMode, useAppStore } from "../../state/store";
import type {
  StoryEndingDto,
  StoryEndingLiveState,
  StoryIndexResponseDto,
  StoryStatusResponseDto,
} from "../../types/api";
import { TaskStatus } from "../../types/api";
import {
  endingToTicketRouteKey,
  getEndingStateCssClass,
  getEndingStateLabel,
  isStoryEvidenceRevealed,
  resolveActiveStoryChapter,
  resolvePinnedEnding,
  TICKET_ROUTE_ORDER,
} from "../story/storyHelpers";
import { clampPercent } from "./dashboardUtils";

export interface StorylineSummaryCardProps {
  storyIndex: StoryIndexResponseDto | null | undefined;
  storyStatus: StoryStatusResponseDto | null | undefined;
  spoilerMode: StorySpoilerMode;
  locale: string;
  t: Translator;
}

const ENDING_PRIORITY: Record<StoryEndingLiveState, number> = {
  Achieved: 0,
  ActiveRoute: 1,
  Achievable: 2,
  AtRisk: 3,
  LockedOut: 4,
};

function getEndingEvidenceTierRank(ending: StoryEndingDto): number {
  const routeKey = endingToTicketRouteKey(ending);
  if (!routeKey) return 99;
  const idx = TICKET_ROUTE_ORDER.indexOf(routeKey);
  return idx >= 0 ? idx : 99;
}

function selectLeadingEnding(
  storyIndex: StoryIndexResponseDto,
  storyStatus: StoryStatusResponseDto
): { ending: StoryEndingDto; state: StoryEndingLiveState } | null {
  const endings = Array.isArray(storyIndex.endings) ? storyIndex.endings : [];
  if (endings.length === 0) return null;

  const liveByKey = new Map<string, StoryEndingLiveState>();
  for (const entry of Array.isArray(storyStatus.endingStates) ? storyStatus.endingStates : []) {
    if (entry.endingId) liveByKey.set(entry.endingId.trim().toLowerCase(), entry.state);
    if (entry.systemName) liveByKey.set(entry.systemName.trim().toLowerCase(), entry.state);
  }

  let best: {
    ending: StoryEndingDto;
    state: StoryEndingLiveState;
    stateRank: number;
    tierRank: number;
  } | null = null;
  for (const ending of endings) {
    const state =
      liveByKey.get(ending.endingId.trim().toLowerCase()) ??
      liveByKey.get(ending.systemName.trim().toLowerCase()) ??
      "Achievable";
    const stateRank = ENDING_PRIORITY[state] ?? 9;
    const tierRank = getEndingEvidenceTierRank(ending);
    if (
      !best ||
      stateRank < best.stateRank ||
      (stateRank === best.stateRank && tierRank < best.tierRank)
    ) {
      best = { ending, state, stateRank, tierRank };
    }
  }

  return best ? { ending: best.ending, state: best.state } : null;
}

export function StorylineSummaryCard({
  storyIndex,
  storyStatus,
  spoilerMode,
  locale,
  t,
}: StorylineSummaryCardProps): JSX.Element | null {
  const { pinnedEndingId } = useAppStore();
  const hasStoryData = Boolean(
    storyIndex &&
      storyStatus &&
      Array.isArray(storyIndex.chapters) &&
      storyIndex.chapters.length > 0 &&
      Array.isArray(storyStatus.chapters)
  );

  const summary = useMemo(() => {
    if (!hasStoryData || !storyIndex || !storyStatus) {
      return null;
    }

    const totalChapters = storyIndex.chapters.length;
    const liveByChapterId = new Map(
      storyStatus.chapters.map((c) => [c.chapterId.trim().toLowerCase(), c])
    );

    let completedChapters = 0;
    let activeChapters = 0;
    for (const chapter of storyIndex.chapters) {
      const live = liveByChapterId.get(chapter.chapterId.trim().toLowerCase());
      if (!live) continue;
      if (live.status === TaskStatus.Success) {
        completedChapters++;
      } else if (
        live.activeSteps > 0 ||
        live.status === TaskStatus.Started ||
        live.status === TaskStatus.AvailableForFinish
      ) {
        activeChapters++;
      }
    }

    const chapterPct = clampPercent(completedChapters, totalChapters);
    const activeChapter = resolveActiveStoryChapter(storyIndex, storyStatus);
    const leadingEnding = selectLeadingEnding(storyIndex, storyStatus);

    return {
      totalChapters,
      completedChapters,
      activeChapters,
      chapterPct,
      activeChapter,
      leadingEnding,
    };
  }, [hasStoryData, storyIndex, storyStatus]);

  if (!summary || !storyIndex || !storyStatus) {
    return null;
  }

  const {
    totalChapters,
    completedChapters,
    activeChapters,
    chapterPct,
    activeChapter,
    leadingEnding,
  } = summary;

  const majorDelivered = storyStatus.majorEvidenceDelivered ?? 0;
  const majorRequired =
    storyStatus.majorEvidenceRequired || storyIndex.evidenceCatalog?.majorRequiredCount || 8;
  const majorTotal = storyIndex.evidenceCatalog?.majorItems?.length || 9;
  const majorLost = storyStatus.majorEvidenceLost ?? 0;

  const evidenceRevealed =
    spoilerMode === "full" || isStoryEvidenceRevealed(storyIndex, storyStatus);
  const pinnedTarget = resolvePinnedEnding(storyIndex, storyStatus, pinnedEndingId);
  const isEndingSpoilerGuarded =
    spoilerMode === "progressive" && !pinnedTarget && leadingEnding?.state !== "Achieved";

  const hazards = Array.isArray(storyStatus.activeHazards) ? storyStatus.activeHazards : [];
  const criticalHazardCount = hazards.filter((h) => h.severity === "Critical").length;
  const hazardsLabel = t("story.activeHazardsPill", { count: hazards.length }).replace(
    /^1\s+Warnings$/i,
    "1 Warning"
  );

  return (
    <section
      class="nrc-forecast-card nrc-story-summary-card"
      data-testid="overview-story-summary-card"
    >
      <div class="nrc-forecast-head">
        <div class="nrc-tag-row">
          <h3 class="nrc-section-heading">{t("overview.storyHeading")}</h3>
          {activeChapter && (
            <button
              type="button"
              class="nrc-link-chip"
              onClick={() => appStore.openStoryChapter(activeChapter.chapterId, "chapters")}
            >
              {activeChapter.name}
            </button>
          )}
        </div>
        <div class="nrc-tag-row">
          {hazards.length > 0 && (
            <button
              type="button"
              class={`nrc-story-stat-pill is-compact ${criticalHazardCount > 0 ? "is-critical" : "is-warning"}`}
              onClick={() => appStore.setStoryTab("watchlist")}
            >
              <IconAlert size={12} />
              <span>{hazardsLabel}</span>
            </button>
          )}
          <button
            type="button"
            class="nrc-btn nrc-btn-xs nrc-btn-primary"
            onClick={() => appStore.setView("story")}
          >
            {t("overview.openStory")}
          </button>
        </div>
      </div>

      <div class="nrc-story-summary-metrics">
        <div class="nrc-story-summary-metric">
          <div class="nrc-forecast-head nrc-mono nrc-text-sm">
            <strong>
              {t("overview.storyChaptersCompleted", {
                completed: formatNumber(completedChapters, locale),
                total: formatNumber(totalChapters, locale),
              })}
            </strong>
            {activeChapters > 0 && (
              <span class="nrc-ok-text">
                {t("overview.storyChaptersActive", {
                  count: formatNumber(activeChapters, locale),
                })}
              </span>
            )}
          </div>
          <div class="nrc-progress-track is-thin">
            <div
              class={`nrc-progress-fill ${chapterPct === 100 ? "is-complete" : "is-gold"}`}
              style={{ width: `${chapterPct}%` }}
            />
          </div>
        </div>

        {(evidenceRevealed || pinnedTarget) && (
          <div class="nrc-tag-row nrc-story-summary-pills">
            {evidenceRevealed && (
              <button
                type="button"
                class="nrc-story-stat-pill is-compact"
                onClick={() => appStore.setStoryTab("evidence")}
              >
                <span class="nrc-mono">
                  {t("overview.storyMajorEvidence", {
                    delivered: formatNumber(majorDelivered, locale),
                    required: formatNumber(majorRequired, locale),
                    total: formatNumber(majorTotal, locale),
                  })}
                </span>
              </button>
            )}

            {evidenceRevealed && majorLost > 0 && (
              <span class="nrc-tag is-danger nrc-mono">
                {t("story.evidenceLostCount", { count: formatNumber(majorLost, locale) })}
              </span>
            )}

            {pinnedTarget ? (
              <button
                type="button"
                class={`nrc-story-ending-pill is-pinned-goal ${getEndingStateCssClass(pinnedTarget.state)}`}
                onClick={() => appStore.setStoryTab("endings")}
                data-testid="overview-story-ending-badge"
              >
                <IconPin size={11} filled />
                <span class="nrc-story-ending-pill-name">
                  {tr(t, "story.targetEndingLabel", "Target Ending")}:
                </span>
                <span class="nrc-story-ending-pill-state">
                  {`${pinnedTarget.ending.title} · ${getEndingStateLabel(pinnedTarget.state, t)}`}
                </span>
              </button>
            ) : (
              evidenceRevealed &&
              leadingEnding && (
                <button
                  type="button"
                  class={`nrc-story-ending-pill ${isEndingSpoilerGuarded ? "" : getEndingStateCssClass(leadingEnding.state)}`}
                  onClick={() => appStore.setStoryTab("endings")}
                  data-testid="overview-story-ending-badge"
                >
                  <span class="nrc-story-ending-pill-name">
                    {leadingEnding.state === "Achieved"
                      ? t("overview.storyEndingAchievedLabel")
                      : t("overview.storyEndingLabel")}
                    :
                  </span>
                  <span class="nrc-story-ending-pill-state">
                    {isEndingSpoilerGuarded
                      ? t("overview.storyEndingHidden")
                      : `${leadingEnding.ending.title} · ${getEndingStateLabel(leadingEnding.state, t)}`}
                  </span>
                </button>
              )
            )}
          </div>
        )}
      </div>
    </section>
  );
}
