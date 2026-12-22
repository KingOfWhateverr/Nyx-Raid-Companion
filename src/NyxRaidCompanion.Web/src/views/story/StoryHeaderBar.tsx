import type { JSX } from "preact";
import { useMemo } from "preact/hooks";
import { IconAlert } from "../../components/Icons";
import { useTranslation } from "../../i18n/useTranslation";
import type { StorySpoilerMode } from "../../state/store";
import { appStore } from "../../state/store";
import type { StoryIndexResponseDto, StoryStatusResponseDto } from "../../types/api";
import {
  getEndingStateCssClass,
  getEndingStateLabel,
  resolveActiveStoryChapter,
} from "./storyHelpers";

interface StoryHeaderBarProps {
  storyIndex: StoryIndexResponseDto;
  storyStatus: StoryStatusResponseDto | null;
  spoilerMode: StorySpoilerMode;
}

export function StoryHeaderBar({
  storyIndex,
  storyStatus,
  spoilerMode,
}: StoryHeaderBarProps): JSX.Element {
  const { t } = useTranslation();
  const activeChapter = useMemo(
    () => resolveActiveStoryChapter(storyIndex, storyStatus),
    [storyIndex, storyStatus]
  );
  const endingLiveById = useMemo(() => {
    const map = new Map<string, NonNullable<StoryStatusResponseDto["endingStates"]>[number]>();
    for (const e of storyStatus?.endingStates ?? []) {
      const idKey = e.endingId?.trim().toLowerCase();
      if (idKey) map.set(idKey, e);
      const sysKey = e.systemName?.trim().toLowerCase();
      if (sysKey) map.set(sysKey, e);
    }
    return map;
  }, [storyStatus?.endingStates]);

  const majorDelivered = storyStatus?.majorEvidenceDelivered ?? 0;
  const majorRequired =
    storyStatus?.majorEvidenceRequired ?? storyIndex.evidenceCatalog.majorRequiredCount ?? 8;
  const hazards = storyStatus?.activeHazards ?? [];
  const criticalHazardCount = hazards.filter((h) => h.severity === "Critical").length;

  return (
    <section class="nrc-story-header-bar">
      <div class="nrc-story-header-main">
        <div class="nrc-story-active-chapter">
          <span class="nrc-story-header-label">{t("story.activeChapterLabel")}</span>
          {activeChapter ? (
            <button
              type="button"
              class="nrc-story-chapter-jump"
              onClick={() => appStore.openStoryChapter(activeChapter.chapterId, "chapters")}
            >
              <strong>{activeChapter.name}</strong>
            </button>
          ) : (
            <span class="nrc-text-muted">{t("story.noActiveChapter")}</span>
          )}
        </div>

        <div class="nrc-story-ending-pills">
          {storyIndex.endings.map((ending) => {
            const live =
              endingLiveById.get(ending.endingId.trim().toLowerCase()) ??
              endingLiveById.get(ending.systemName.trim().toLowerCase());
            const liveState = live?.state ?? "Achievable";
            return (
              <button
                key={ending.endingId}
                type="button"
                class={`nrc-story-ending-pill ${getEndingStateCssClass(liveState)}`}
                onClick={() => appStore.setStoryTab("endings")}
                title={`${ending.title}: ${getEndingStateLabel(liveState, t)}`}
              >
                <span class="nrc-story-ending-pill-name">{ending.title}</span>
                <span class="nrc-story-ending-pill-state">{getEndingStateLabel(liveState, t)}</span>
              </button>
            );
          })}
        </div>
      </div>

      <div class="nrc-story-header-controls">
        <button
          type="button"
          class="nrc-story-stat-pill"
          onClick={() => appStore.setStoryTab("evidence")}
        >
          <span class="nrc-mono">
            {t("story.majorEvidenceCounter", {
              delivered: majorDelivered,
              required: majorRequired,
            })}
          </span>
        </button>

        <button
          type="button"
          class={`nrc-story-stat-pill ${criticalHazardCount > 0 ? "is-critical" : hazards.length > 0 ? "is-warning" : "is-clear"}`}
          onClick={() => appStore.setStoryTab("watchlist")}
        >
          {hazards.length > 0 && <IconAlert size={13} />}
          <span>
            {hazards.length > 0
              ? t("story.activeHazardsPill", { count: hazards.length })
              : t("story.noHazardsPill")}
          </span>
        </button>

        <div
          class="nrc-segmented nrc-story-spoiler-toggle"
          role="group"
          aria-label={t("story.spoilerToggleAria")}
        >
          <button
            type="button"
            class={`nrc-seg-btn ${spoilerMode === "progressive" ? "is-active" : ""}`}
            aria-pressed={spoilerMode === "progressive"}
            onClick={() => appStore.setStorySpoilerMode("progressive")}
          >
            {t("story.spoilerProgressive")}
          </button>
          <button
            type="button"
            class={`nrc-seg-btn ${spoilerMode === "full" ? "is-active" : ""}`}
            aria-pressed={spoilerMode === "full"}
            onClick={() => appStore.setStorySpoilerMode("full")}
          >
            {t("story.spoilerFull")}
          </button>
        </div>
      </div>
    </section>
  );
}
