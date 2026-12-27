import type { JSX } from "preact";
import { useMemo } from "preact/hooks";
import { IconAlert } from "../../components/Icons";
import { type BuiltTaskIndex, isNonRaidMapId, normalizeMapBucketId } from "../../domain/taskIndex";
import { translateWithFallback as tr } from "../../i18n";
import { useTranslation } from "../../i18n/useTranslation";
import { appStore } from "../../state/store";
import type { StoryStatusResponseDto } from "../../types/api";
import {
  getAdvisoryCategoryLabel,
  getLocalizedStoryAdvisory,
  getSeverityCssClass,
  getSeverityLabel,
} from "./storyHelpers";

interface StoryWatchlistTabProps {
  storyStatus: StoryStatusResponseDto | null;
  taskIndex: BuiltTaskIndex;
}

const SEVERITY_ORDER: Record<string, number> = {
  Critical: 0,
  Warning: 1,
  Tip: 2,
};

export function StoryWatchlistTab({ storyStatus, taskIndex }: StoryWatchlistTabProps): JSX.Element {
  const { t } = useTranslation();

  const sortedHazards = useMemo(() => {
    const list = [...(storyStatus?.activeHazards ?? [])];
    list.sort((a, b) => (SEVERITY_ORDER[a.severity] ?? 9) - (SEVERITY_ORDER[b.severity] ?? 9));
    return list;
  }, [storyStatus?.activeHazards]);

  return (
    <div class="nrc-story-watchlist-tab">
      <div class="nrc-story-section-head">
        <div>
          <h2 class="nrc-section-heading">{t("story.watchlistHeading")}</h2>
          <p class="nrc-text-xs nrc-text-muted">
            {tr(
              t,
              "story.watchlistIntro",
              "Monitors your active chapters for point-of-no-return choices, tape-order traps, and side tasks that can lock out endings."
            )}
          </p>
        </div>
      </div>

      {sortedHazards.length === 0 ? (
        <div class="nrc-empty-state">
          <strong>{t("story.watchlistEmptyTitle")}</strong>
          <p>{t("story.watchlistEmptyHint")}</p>
        </div>
      ) : (
        <div class="nrc-story-watchlist-list">
          {sortedHazards.map((hazard) => {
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
                    <IconAlert size={15} />
                    <strong>{localizedHazard.title}</strong>
                    <span class={`nrc-story-severity-pill ${getSeverityCssClass(hazard.severity)}`}>
                      {getSeverityLabel(hazard.severity, t)}
                    </span>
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
      )}
    </div>
  );
}
