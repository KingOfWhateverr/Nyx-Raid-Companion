import type { JSX } from "preact";
import { useCallback, useEffect, useMemo, useState } from "preact/hooks";
import { IconAlert } from "../../components/Icons";
import { buildLowercaseRecordMap } from "../../domain/lookup";
import { useTranslation } from "../../i18n/useTranslation";
import type { StorySpoilerMode } from "../../state/store";
import { appStore } from "../../state/store";
import type {
  StoryIndexResponseDto,
  StoryStatusResponseDto,
  StoryTapeLiveState,
} from "../../types/api";
import { formatTapeTimestamp, getTapeStateCssClass, getTapeStateLabel } from "./storyHelpers";

interface StoryTapesTabProps {
  storyIndex: StoryIndexResponseDto;
  storyStatus: StoryStatusResponseDto | null;
  spoilerMode: StorySpoilerMode;
}

type TapeFilter = "all" | StoryTapeLiveState;

export function StoryTapesTab({
  storyIndex,
  storyStatus,
  spoilerMode,
}: StoryTapesTabProps): JSX.Element {
  const { t } = useTranslation();
  const [search, setSearch] = useState("");
  const [statusFilter, setStatusFilter] = useState<TapeFilter>("all");
  const [expandedTapeIds, setExpandedTapeIds] = useState<Set<string>>(() => new Set());
  const [revealedSpoilerTapeIds, setRevealedSpoilerTapeIds] = useState<Set<string>>(
    () => new Set()
  );

  useEffect(() => {
    setRevealedSpoilerTapeIds(new Set());
    setExpandedTapeIds(new Set());
  }, [storyStatus?.profileId, spoilerMode]);

  const tapeStateByLowerId = useMemo(
    () => buildLowercaseRecordMap(storyStatus?.tapeStates),
    [storyStatus?.tapeStates]
  );

  const getTapeState = useCallback(
    (tapeId: string): StoryTapeLiveState =>
      tapeStateByLowerId.get(tapeId.trim().toLowerCase()) ?? "Missing",
    [tapeStateByLowerId]
  );

  const filteredTapes = useMemo(() => {
    const q = search.trim().toLowerCase();
    return storyIndex.tapes.filter((tape) => {
      const liveState = getTapeState(tape.tapeId);
      if (statusFilter !== "all" && liveState !== statusFilter) return false;
      if (q) {
        const hay = `${tape.name} ${tape.chapterName ?? ""} ${tape.hazardNote ?? ""}`.toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });
  }, [storyIndex.tapes, search, statusFilter, getTapeState]);

  const toggleTranscript = (tapeId: string) => {
    setExpandedTapeIds((prev) => {
      const next = new Set(prev);
      if (next.has(tapeId)) next.delete(tapeId);
      else next.add(tapeId);
      return next;
    });
  };

  const revealSpoiler = (tapeId: string) => {
    setRevealedSpoilerTapeIds((prev) => {
      const next = new Set(prev);
      next.add(tapeId);
      return next;
    });
    setExpandedTapeIds((prev) => {
      const next = new Set(prev);
      next.add(tapeId);
      return next;
    });
  };

  const filters: Array<{ id: TapeFilter; label: string }> = [
    { id: "all", label: t("story.evidenceFilterAll") },
    { id: "Missing", label: t("story.tapeStateMissing") },
    { id: "InInventory", label: t("story.tapeStateInInventory") },
    { id: "Listened", label: t("story.tapeStateListened") },
    { id: "Delivered", label: t("story.tapeStateDelivered") },
  ];

  return (
    <div class="nrc-story-tapes-tab">
      <div class="nrc-story-tapes-toolbar">
        <h2 class="nrc-section-heading">
          {t("story.tapesHeading", { count: filteredTapes.length })}
        </h2>
        <div class="nrc-story-tapes-controls">
          <input
            type="search"
            class="nrc-input"
            placeholder={t("story.tapesSearchPlaceholder")}
            value={search}
            onInput={(e) => setSearch(e.currentTarget.value)}
          />
          <div class="nrc-story-filter-chips" role="group">
            {filters.map((f) => (
              <button
                key={f.id}
                type="button"
                class={`nrc-btn nrc-btn-xs ${statusFilter === f.id ? "nrc-btn-primary" : ""}`}
                aria-pressed={statusFilter === f.id}
                onClick={() => setStatusFilter(f.id)}
              >
                {f.label}
              </button>
            ))}
          </div>
        </div>
      </div>

      {filteredTapes.length === 0 ? (
        <div class="nrc-empty-state">
          <p>{t("story.tapesEmpty")}</p>
        </div>
      ) : (
        <div class="nrc-story-tapes-list">
          {filteredTapes.map((tape) => {
            const liveState = getTapeState(tape.tapeId);
            const isExpanded = expandedTapeIds.has(tape.tapeId);
            const isHeard = liveState === "Listened" || liveState === "Delivered";
            const spoilerGuarded =
              spoilerMode === "progressive" && !isHeard && !revealedSpoilerTapeIds.has(tape.tapeId);

            const showTranscript = isExpanded && !spoilerGuarded;

            return (
              <article
                key={tape.tapeId}
                class={`nrc-story-tape-card ${getTapeStateCssClass(liveState)} ${showTranscript ? "is-expanded" : ""}`}
                data-tape-id={tape.tapeId}
              >
                <div class="nrc-story-tape-head">
                  <div>
                    <h3 class="nrc-story-tape-title">{tape.name}</h3>
                    <div class="nrc-tag-row">
                      {tape.chapterId && (
                        <button
                          type="button"
                          class="nrc-link-chip"
                          onClick={() =>
                            appStore.openStoryChapter(tape.chapterId ?? "", "chapters")
                          }
                        >
                          {tape.chapterName ?? tape.chapterId}
                        </button>
                      )}
                      {tape.isKermanEvidence && (
                        <span class="nrc-tag nrc-tag-kappa">
                          {tape.evidenceTier === "Major"
                            ? t("story.tapeKermanMajor")
                            : t("story.tapeKermanMinor")}
                        </span>
                      )}
                    </div>
                  </div>
                  <span class={`nrc-story-tape-pill ${getTapeStateCssClass(liveState)}`}>
                    {getTapeStateLabel(liveState, t)}
                  </span>
                </div>

                {tape.hazardNote && (
                  <div
                    class={`nrc-story-warning-banner ${tape.hazardSeverity === "Critical" ? "is-critical" : "is-warning"}`}
                  >
                    <div class="nrc-story-warning-head">
                      <IconAlert size={13} />
                      <span>{tape.hazardNote}</span>
                    </div>
                  </div>
                )}

                <div class="nrc-story-transcript-wrap">
                  {tape.subtitles.length > 0 ? (
                    <>
                      {spoilerGuarded ? (
                        <button
                          type="button"
                          class="nrc-btn nrc-btn-xs"
                          onClick={() => revealSpoiler(tape.tapeId)}
                        >
                          {t("story.tapeTranscriptSpoiler")}
                        </button>
                      ) : (
                        <button
                          type="button"
                          class="nrc-btn nrc-btn-xs"
                          aria-expanded={isExpanded}
                          onClick={() => toggleTranscript(tape.tapeId)}
                        >
                          {isExpanded
                            ? t("story.tapeTranscriptHide")
                            : t("story.tapeTranscriptShow", { count: tape.subtitles.length })}
                        </button>
                      )}

                      {showTranscript && (
                        <div class="nrc-story-transcript-lines">
                          {tape.subtitles.map((line) => (
                            <div key={line.id} class="nrc-story-transcript-line">
                              <span class="nrc-mono nrc-story-transcript-ts">
                                {formatTapeTimestamp(line.start)}
                              </span>
                              <span>{line.text}</span>
                            </div>
                          ))}
                        </div>
                      )}
                    </>
                  ) : (
                    <span class="nrc-text-xs nrc-text-muted">{t("story.tapeNoTranscript")}</span>
                  )}
                </div>
              </article>
            );
          })}
        </div>
      )}
    </div>
  );
}
