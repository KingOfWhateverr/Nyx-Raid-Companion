import type { JSX } from "preact";
import { useMemo } from "preact/hooks";
import { IconAlert } from "../../components/Icons";
import { type BuiltTaskIndex, isNonRaidMapId } from "../../domain/taskIndex";
import { useTranslation } from "../../i18n/useTranslation";
import { appStore } from "../../state/store";
import type { StoryStatusResponseDto } from "../../types/api";
import { getSeverityCssClass, getSeverityLabel } from "./storyHelpers";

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
        <h2 class="nrc-section-heading">{t("story.watchlistHeading")}</h2>
      </div>

      {sortedHazards.length === 0 ? (
        <div class="nrc-empty-state">
          <strong>{t("story.watchlistEmptyTitle")}</strong>
          <p>{t("story.watchlistEmptyHint")}</p>
        </div>
      ) : (
        <div class="nrc-story-watchlist-list">
          {sortedHazards.map((hazard) => {
            const mapName = hazard.mapId
              ? (taskIndex.mapById.get(hazard.mapId)?.name ?? hazard.mapId)
              : null;
            const canOpenMap = Boolean(hazard.mapId && !isNonRaidMapId(hazard.mapId));
            const canOpenSideTask = Boolean(
              hazard.relatedSideTaskId && taskIndex.taskById.has(hazard.relatedSideTaskId)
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
                    <strong>{hazard.title}</strong>
                    <span class={`nrc-story-severity-pill ${getSeverityCssClass(hazard.severity)}`}>
                      {getSeverityLabel(hazard.severity, t)}
                    </span>
                    <span class="nrc-tag">{hazard.category}</span>
                  </div>
                  <div class="nrc-tag-row">
                    {hazard.chapterId && (
                      <button
                        type="button"
                        class="nrc-btn nrc-btn-xs"
                        onClick={() => appStore.openStoryChapter(hazard.chapterId, "chapters")}
                      >
                        {hazard.chapterName || t("story.jumpToChapter")}
                      </button>
                    )}
                    {canOpenMap && hazard.mapId && (
                      <button
                        type="button"
                        class="nrc-map-chip"
                        onClick={() => appStore.openRaidPrepForMap(hazard.mapId ?? "")}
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
                <p class="nrc-story-warning-body">{hazard.message}</p>
              </article>
            );
          })}
        </div>
      )}
    </div>
  );
}
