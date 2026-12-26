import type { JSX } from "preact";
import { translateWithFallback as tr } from "../i18n";
import { useTranslation } from "../i18n/useTranslation";
import { appStore } from "../state/store";
import type { StorySideTaskImpactDto } from "../types/api";
import { IconAlert } from "./Icons";

interface StoryImpactBadgeProps {
  impacts: readonly StorySideTaskImpactDto[] | null | undefined;
  compact?: boolean;
}

export function StoryImpactBadge({
  impacts,
  compact = false,
}: StoryImpactBadgeProps): JSX.Element | null {
  const { t } = useTranslation();
  if (!impacts || impacts.length === 0) return null;

  const primary =
    impacts.find((i) => i.severity === "Critical") ??
    impacts.find((i) => i.severity === "Warning") ??
    impacts[0];
  const isCritical = primary.severity === "Critical";

  return (
    <button
      type="button"
      class={`nrc-story-impact-pill ${isCritical ? "is-critical" : ""} ${compact ? "is-compact" : ""}`}
      title={`${primary.chapterName}: ${primary.summary}`}
      onClick={(e) => {
        e.stopPropagation();
        appStore.openStoryChapter(primary.chapterId, "chapters");
      }}
    >
      <IconAlert size={compact ? 10 : 12} />
      <span>{t("story.impactPill")}</span>
    </button>
  );
}

interface StoryImpactBannerProps {
  impacts: readonly StorySideTaskImpactDto[] | null | undefined;
}

export function StoryImpactBanner({ impacts }: StoryImpactBannerProps): JSX.Element | null {
  const { t } = useTranslation();
  if (!impacts || impacts.length === 0) return null;

  const hasCritical = impacts.some((i) => i.severity === "Critical");

  const getKindLabel = (kind: StorySideTaskImpactDto["impactKind"]): string => {
    switch (kind) {
      case "FailsStoryStep":
        return tr(t, "story.impactKindStoryRisk", "Story Risk");
      case "RequiredForStory":
        return t("story.impactKindRequiredForStory");
      case "UnlocksStoryLocation":
        return t("story.impactKindUnlocksStoryLocation");
    }
  };

  return (
    <section
      class={`nrc-detail-section nrc-story-impact-panel ${hasCritical ? "is-critical" : ""}`}
      role="alert"
    >
      <h3 class="nrc-section-heading nrc-derank-title">
        <IconAlert size={13} /> {t("story.impactBannerHeading")}
      </h3>
      <div class="nrc-story-impact-list">
        {impacts.map((impact, idx) => (
          <div
            key={`${impact.sideTaskId}-${impact.chapterId}-${idx}`}
            class="nrc-story-impact-item"
          >
            <div class="nrc-story-impact-item-head">
              <div class="nrc-tag-row">
                <span class="nrc-fail-badge">{getKindLabel(impact.impactKind)}</span>
                <strong>{impact.chapterName}</strong>
              </div>
              <button
                type="button"
                class="nrc-btn nrc-btn-xs nrc-btn-primary"
                onClick={() => appStore.openStoryChapter(impact.chapterId, "chapters")}
              >
                {t("story.openInStory")}
              </button>
            </div>
            <p class="nrc-story-warning-body">{impact.summary}</p>
          </div>
        ))}
      </div>
    </section>
  );
}
