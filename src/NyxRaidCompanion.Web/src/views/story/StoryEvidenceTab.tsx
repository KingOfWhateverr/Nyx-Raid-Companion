import type { JSX } from "preact";
import { useCallback, useMemo, useState } from "preact/hooks";
import { IconAlert } from "../../components/Icons";
import { buildLowercaseRecordMap } from "../../domain/lookup";
import { useTranslation } from "../../i18n/useTranslation";
import { appStore } from "../../state/store";
import type {
  StoryEvidenceItemDto,
  StoryEvidenceLiveState,
  StoryIndexResponseDto,
  StoryStatusResponseDto,
} from "../../types/api";
import { getEvidenceStateCssClass, getEvidenceStateLabel } from "./storyHelpers";

interface StoryEvidenceTabProps {
  storyIndex: StoryIndexResponseDto;
  storyStatus: StoryStatusResponseDto | null;
}

type EvidenceFilter = "all" | StoryEvidenceLiveState;

export function StoryEvidenceTab({ storyIndex, storyStatus }: StoryEvidenceTabProps): JSX.Element {
  const { t } = useTranslation();
  const [filter, setFilter] = useState<EvidenceFilter>("all");

  const catalog = storyIndex.evidenceCatalog;
  const majorTotal = catalog.majorItems.length;
  const majorRequired = storyStatus?.majorEvidenceRequired ?? catalog.majorRequiredCount ?? 8;
  const majorDelivered = storyStatus?.majorEvidenceDelivered ?? 0;
  const majorLost = storyStatus?.majorEvidenceLost ?? 0;
  const intelLevel = storyStatus?.intelCenterLevel ?? 0;
  const margin = majorTotal - majorLost - majorRequired;
  const progressPct =
    majorRequired > 0 ? Math.min(100, Math.round((majorDelivered / majorRequired) * 100)) : 0;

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
      if (filter !== "all" && getItemState(item) !== filter) continue;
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
  }, [catalog.minorItems, filter, getItemState, t]);

  const filterChips: Array<{ id: EvidenceFilter; label: string }> = [
    { id: "all", label: t("story.evidenceFilterAll") },
    { id: "Missing", label: t("story.evidenceStateMissing") },
    { id: "NeedsInteract", label: t("story.evidenceStateNeedsInteract") },
    { id: "ReadyToDeliver", label: t("story.evidenceStateReadyToDeliver") },
    { id: "Delivered", label: t("story.evidenceStateDelivered") },
    { id: "Lost", label: t("story.evidenceStateLost") },
  ];

  const marginLabel =
    margin < 0
      ? t("story.evidenceMarginDeficit", { count: Math.abs(margin) })
      : margin === 0
        ? t("story.evidenceMarginZero")
        : t("story.evidenceMarginSpare", { count: margin });

  return (
    <div class="nrc-story-evidence-tab">
      <section class="nrc-story-evidence-summary-card">
        <div class="nrc-story-evidence-summary-top">
          <div>
            <h2 class="nrc-section-heading">{t("story.evidenceHeading")}</h2>
            <p class="nrc-text-sm nrc-text-secondary">
              {t("story.evidenceSummary", {
                delivered: majorDelivered,
                required: majorRequired,
                total: majorTotal,
              })}
            </p>
          </div>
          <div class="nrc-tag-row">
            <span
              class={`nrc-story-margin-pill ${margin < 0 ? "is-critical" : margin === 0 ? "is-warning" : "is-ok"}`}
            >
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

        <div class="nrc-progress-track">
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
      </section>

      <section class="nrc-story-section">
        <h3 class="nrc-section-heading">
          {t("story.majorEvidenceHeading", { count: filteredMajor.length })}
        </h3>
        {filteredMajor.length === 0 ? (
          <p class="nrc-text-muted nrc-text-sm">{t("story.evidenceEmpty")}</p>
        ) : (
          <div class="nrc-story-evidence-grid">
            {filteredMajor.map((item) => {
              const liveState = getItemState(item);
              return (
                <article
                  key={item.variableId}
                  class={`nrc-story-evidence-card ${getEvidenceStateCssClass(liveState)}`}
                  data-evidence-id={item.variableId}
                >
                  <div class="nrc-story-evidence-card-head">
                    <strong>{item.name}</strong>
                    <span class={`nrc-story-evidence-pill ${getEvidenceStateCssClass(liveState)}`}>
                      {getEvidenceStateLabel(liveState, t)}
                    </span>
                  </div>
                  <div class="nrc-tag-row">
                    {item.chapterId && (
                      <button
                        type="button"
                        class="nrc-link-chip"
                        onClick={() => appStore.openStoryChapter(item.chapterId ?? "", "chapters")}
                      >
                        {item.chapterName ?? item.chapterId}
                      </button>
                    )}
                    {item.isTape && (
                      <button
                        type="button"
                        class="nrc-tag nrc-story-tape-chip"
                        onClick={() => appStore.setStoryTab("tapes")}
                      >
                        {t("story.evidenceTapeTag")}
                      </button>
                    )}
                    {item.missableWarning && (
                      <span class="nrc-tag is-warning">{t("story.evidenceMissable")}</span>
                    )}
                  </div>
                  {item.missableWarning && (
                    <div class="nrc-story-evidence-warning">
                      <IconAlert size={12} />
                      <span>{item.missableWarning}</span>
                    </div>
                  )}
                </article>
              );
            })}
          </div>
        )}
      </section>

      <details class="nrc-story-minor-section">
        <summary class="nrc-story-journal-summary">
          <strong>
            {t("story.minorEvidenceHeading", {
              count: groupedMinor.reduce((acc, g) => acc + g.items.length, 0),
            })}
          </strong>
        </summary>
        <div class="nrc-story-minor-groups">
          {groupedMinor.length === 0 ? (
            <p class="nrc-text-muted nrc-text-sm">{t("story.evidenceEmpty")}</p>
          ) : (
            groupedMinor.map((group) => (
              <div key={group.chapterId ?? group.chapterName} class="nrc-story-minor-group">
                <div class="nrc-story-minor-group-head">
                  <strong>{group.chapterName}</strong>
                  {group.chapterId && (
                    <button
                      type="button"
                      class="nrc-btn nrc-btn-xs"
                      onClick={() => appStore.openStoryChapter(group.chapterId ?? "", "chapters")}
                    >
                      {t("story.jumpToChapter")}
                    </button>
                  )}
                </div>
                <div class="nrc-story-minor-list">
                  {group.items.map((item) => {
                    const liveState = getItemState(item);
                    return (
                      <div key={item.variableId} class="nrc-story-minor-row">
                        <span class="nrc-story-minor-name">{item.name}</span>
                        <div class="nrc-tag-row">
                          {item.isTape && <span class="nrc-tag">{t("story.evidenceTapeTag")}</span>}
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
              </div>
            ))
          )}
        </div>
      </details>
    </div>
  );
}
