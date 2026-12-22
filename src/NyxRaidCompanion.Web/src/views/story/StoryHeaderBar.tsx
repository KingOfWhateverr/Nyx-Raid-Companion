import type { JSX } from "preact";
import { useMemo } from "preact/hooks";
import { useTranslation } from "../../i18n/useTranslation";
import type { StorySpoilerMode } from "../../state/store";
import { appStore } from "../../state/store";
import type {
  StoryEndingLiveState,
  StoryIndexResponseDto,
  StoryStatusResponseDto,
} from "../../types/api";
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

  const leadingEnding = useMemo<{ title: string; state: StoryEndingLiveState } | null>(() => {
    const endingLiveById = new Map<
      string,
      NonNullable<StoryStatusResponseDto["endingStates"]>[number]
    >();
    for (const e of storyStatus?.endingStates ?? []) {
      const idKey = e.endingId?.trim().toLowerCase();
      if (idKey) endingLiveById.set(idKey, e);
      const sysKey = e.systemName?.trim().toLowerCase();
      if (sysKey) endingLiveById.set(sysKey, e);
    }

    let activeRouteMatch: { title: string; state: StoryEndingLiveState } | null = null;
    for (const ending of storyIndex.endings) {
      const live =
        endingLiveById.get(ending.endingId.trim().toLowerCase()) ??
        endingLiveById.get(ending.systemName.trim().toLowerCase());
      if (!live) continue;
      if (live.state === "Achieved") {
        return { title: ending.title, state: live.state };
      }
      if (live.state === "ActiveRoute" && !activeRouteMatch) {
        activeRouteMatch = { title: ending.title, state: live.state };
      }
    }
    return activeRouteMatch;
  }, [storyIndex.endings, storyStatus?.endingStates]);

  const majorDelivered = storyStatus?.majorEvidenceDelivered ?? 0;
  const majorRequired =
    storyStatus?.majorEvidenceRequired ?? storyIndex.evidenceCatalog.majorRequiredCount ?? 8;
  const armoredCaseChoice = storyStatus?.armoredCaseChoice;
  const armoredCaseLabel =
    armoredCaseChoice === "KeptForSelf"
      ? t("story.armoredCaseKept")
      : armoredCaseChoice === "GaveToPrapor"
        ? t("story.armoredCasePrapor")
        : null;

  return (
    <section class="nrc-story-header-bar">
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

      <div class="nrc-story-header-telemetry">
        {leadingEnding && (
          <button
            type="button"
            class={`nrc-story-ending-pill ${getEndingStateCssClass(leadingEnding.state)}`}
            onClick={() => appStore.setStoryTab("endings")}
            title={`${leadingEnding.title}: ${getEndingStateLabel(leadingEnding.state, t)}`}
          >
            <span class="nrc-story-ending-pill-name">{leadingEnding.title}</span>
            <span class="nrc-story-ending-pill-state">
              {getEndingStateLabel(leadingEnding.state, t)}
            </span>
          </button>
        )}

        <button
          type="button"
          class="nrc-story-telemetry-item nrc-mono"
          onClick={() => appStore.setStoryTab("evidence")}
        >
          {t("story.majorEvidenceCounter", {
            delivered: majorDelivered,
            required: majorRequired,
          })}
        </button>

        {armoredCaseLabel && (
          <button
            type="button"
            class="nrc-story-telemetry-item"
            onClick={() => appStore.setStoryTab("endings")}
          >
            {armoredCaseLabel}
          </button>
        )}
      </div>

      <div class="nrc-story-header-controls">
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
