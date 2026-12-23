import type { JSX } from "preact";
import type { BuiltTaskIndex } from "../domain/taskIndex";
import { useTranslation } from "../i18n/useTranslation";
import type { StoryTab } from "../state/router";
import { appStore, useAppStore } from "../state/store";
import { StoryChaptersTab } from "./story/StoryChaptersTab";
import { StoryEndingsTab } from "./story/StoryEndingsTab";
import { StoryEvidenceTab } from "./story/StoryEvidenceTab";
import { StoryHeaderBar } from "./story/StoryHeaderBar";
import { StoryTapesTab } from "./story/StoryTapesTab";
import { StoryWatchlistTab } from "./story/StoryWatchlistTab";
import { isStoryEvidenceRevealed } from "./story/storyHelpers";

interface StoryViewProps {
  storyTab: StoryTab;
  selectedChapterId: string | null;
  taskIndex: BuiltTaskIndex;
}

export function StoryView({ storyTab, selectedChapterId, taskIndex }: StoryViewProps): JSX.Element {
  const { t } = useTranslation();
  const state = useAppStore();
  const { storyIndex, storyStatus, storySpoilerMode } = state;

  if (!storyIndex) {
    return (
      <div class="nrc-story-view">
        <div class="nrc-empty-state">
          <strong>{t("story.unavailableTitle")}</strong>
          <p>{t("story.unavailableHint")}</p>
        </div>
      </div>
    );
  }

  const hazardsCount = storyStatus?.activeHazards?.length ?? 0;
  const criticalCount =
    storyStatus?.activeHazards?.filter((h) => h.severity === "Critical").length ?? 0;
  const showEvidenceCount =
    storySpoilerMode === "full" || isStoryEvidenceRevealed(storyIndex, storyStatus);

  const tabs: Array<{ id: StoryTab; label: string; count?: number; critical?: boolean }> = [
    { id: "chapters", label: t("story.tabChapters"), count: storyIndex.chapters.length },
    {
      id: "evidence",
      label: t("story.tabEvidence"),
      count: showEvidenceCount ? storyIndex.evidenceCatalog.majorItems.length : undefined,
    },
    { id: "tapes", label: t("story.tabTapes"), count: storyIndex.tapes.length },
    {
      id: "watchlist",
      label: t("story.tabWatchlist"),
      count: hazardsCount,
      critical: criticalCount > 0,
    },
    { id: "endings", label: t("story.tabEndings"), count: storyIndex.endings.length },
  ];

  return (
    <div class="nrc-story-shell">
      <div class="nrc-subtabs nrc-story-subtabs">
        <div class="nrc-story-subtabs-list" role="tablist" aria-label={t("story.tabsAria")}>
          {tabs.map((tab) => {
            const active = storyTab === tab.id;
            return (
              <button
                key={tab.id}
                type="button"
                role="tab"
                aria-selected={active}
                class={`nrc-subtab nrc-story-tab-btn ${active ? "is-active" : ""} ${tab.critical ? "is-critical" : ""}`}
                onClick={() => appStore.setStoryTab(tab.id)}
              >
                <span>{tab.label}</span>
                {tab.count !== undefined && (
                  <span class={`nrc-story-tab-count nrc-mono ${tab.critical ? "is-critical" : ""}`}>
                    {tab.count}
                  </span>
                )}
              </button>
            );
          })}
        </div>

        <div
          class="nrc-segmented nrc-story-spoiler-toggle"
          role="group"
          aria-label={t("story.spoilerToggleAria")}
        >
          <button
            type="button"
            class={`nrc-seg-btn ${storySpoilerMode === "progressive" ? "is-active" : ""}`}
            aria-pressed={storySpoilerMode === "progressive"}
            onClick={() => appStore.setStorySpoilerMode("progressive")}
          >
            {t("story.spoilerProgressive")}
          </button>
          <button
            type="button"
            class={`nrc-seg-btn ${storySpoilerMode === "full" ? "is-active" : ""}`}
            aria-pressed={storySpoilerMode === "full"}
            onClick={() => appStore.setStorySpoilerMode("full")}
          >
            {t("story.spoilerFull")}
          </button>
        </div>
      </div>

      <div class="nrc-story-view">
        <StoryHeaderBar
          storyIndex={storyIndex}
          storyStatus={storyStatus}
          spoilerMode={storySpoilerMode}
        />

        <div class="nrc-story-tab-body">
          {storyTab === "endings" && (
            <StoryEndingsTab
              storyIndex={storyIndex}
              storyStatus={storyStatus}
              spoilerMode={storySpoilerMode}
            />
          )}
          {storyTab === "chapters" && (
            <StoryChaptersTab
              storyIndex={storyIndex}
              storyStatus={storyStatus}
              taskIndex={taskIndex}
              selectedChapterId={selectedChapterId}
              spoilerMode={storySpoilerMode}
            />
          )}
          {storyTab === "evidence" && (
            <StoryEvidenceTab
              storyIndex={storyIndex}
              storyStatus={storyStatus}
              spoilerMode={storySpoilerMode}
            />
          )}
          {storyTab === "tapes" && (
            <StoryTapesTab
              storyIndex={storyIndex}
              storyStatus={storyStatus}
              spoilerMode={storySpoilerMode}
            />
          )}
          {storyTab === "watchlist" && (
            <StoryWatchlistTab storyStatus={storyStatus} taskIndex={taskIndex} />
          )}
        </div>
      </div>
    </div>
  );
}
