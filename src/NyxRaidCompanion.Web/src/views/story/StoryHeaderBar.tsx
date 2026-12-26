import type { JSX } from "preact";
import { useMemo } from "preact/hooks";
import { IconPin } from "../../components/Icons";
import { translateWithFallback as tr } from "../../i18n";
import { useTranslation } from "../../i18n/useTranslation";
import { appStore, type StorySpoilerMode, useAppStore } from "../../state/store";
import type {
  StoryEndingLiveState,
  StoryIndexResponseDto,
  StoryStatusResponseDto,
} from "../../types/api";
import {
  endingToTicketRouteKey,
  getEndingStateCssClass,
  getEndingStateLabel,
  isStoryEvidenceRevealed,
  resolveActiveStoryChapter,
  resolvePinnedEnding,
  TICKET_ROUTE_ORDER,
} from "./storyHelpers";

interface StoryHeaderBarProps {
  storyIndex: StoryIndexResponseDto;
  storyStatus: StoryStatusResponseDto | null;
  spoilerMode?: StorySpoilerMode;
}

export function StoryHeaderBar({
  storyIndex,
  storyStatus,
  spoilerMode = "full",
}: StoryHeaderBarProps): JSX.Element {
  const { t } = useTranslation();
  const { pinnedEndingId, route } = useAppStore();
  const isOnIntelTab = route.storyTab === "evidence" || route.storyTab === "tapes";
  const activeChapter = useMemo(
    () => resolveActiveStoryChapter(storyIndex, storyStatus),
    [storyIndex, storyStatus]
  );

  const pinnedTarget = useMemo(
    () => resolvePinnedEnding(storyIndex, storyStatus, pinnedEndingId),
    [storyIndex, storyStatus, pinnedEndingId]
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

    const orderedEndings = [...storyIndex.endings].sort((a, b) => {
      const aKey = endingToTicketRouteKey(a);
      const bKey = endingToTicketRouteKey(b);
      const aRank = aKey ? TICKET_ROUTE_ORDER.indexOf(aKey) : 99;
      const bRank = bKey ? TICKET_ROUTE_ORDER.indexOf(bKey) : 99;
      return aRank - bRank;
    });

    let activeRouteMatch: { title: string; state: StoryEndingLiveState } | null = null;
    for (const ending of orderedEndings) {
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

  const showEvidenceCounter =
    spoilerMode === "full" || isStoryEvidenceRevealed(storyIndex, storyStatus);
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
        {pinnedTarget ? (
          <button
            type="button"
            class={`nrc-story-ending-pill is-pinned-goal ${getEndingStateCssClass(pinnedTarget.state)}`}
            onClick={() => appStore.setStoryTab("endings")}
            title={`${tr(t, "story.targetEndingLabel", "Target Ending")}: ${pinnedTarget.ending.title} (${getEndingStateLabel(pinnedTarget.state, t)})`}
          >
            <IconPin size={11} filled />
            <span class="nrc-story-ending-pill-name">{pinnedTarget.ending.title}</span>
            <span class="nrc-story-ending-pill-state">
              {getEndingStateLabel(pinnedTarget.state, t)}
            </span>
          </button>
        ) : (
          leadingEnding && (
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
          )
        )}

        {showEvidenceCounter &&
          (isOnIntelTab ? (
            <span class="nrc-story-telemetry-item is-static nrc-mono">
              {t("story.majorEvidenceCounter", {
                delivered: majorDelivered,
                required: majorRequired,
              })}
            </span>
          ) : (
            <button
              type="button"
              class="nrc-story-telemetry-item is-interactive nrc-mono"
              title={tr(t, "story.openIntelTooltip", "Open Intel & Lore")}
              onClick={() => appStore.setStoryTab("evidence")}
            >
              {t("story.majorEvidenceCounter", {
                delivered: majorDelivered,
                required: majorRequired,
              })}
            </button>
          ))}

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
    </section>
  );
}
