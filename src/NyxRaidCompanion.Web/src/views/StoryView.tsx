import type { JSX } from "preact";
import { useEffect, useRef } from "preact/hooks";
import type { BuiltTaskIndex } from "../domain/taskIndex";
import { translateWithFallback as tr } from "../i18n";
import { useTranslation } from "../i18n/useTranslation";
import type { StoryTab } from "../state/router";
import { appStore, useAppStore } from "../state/store";
import { StoryChaptersTab } from "./story/StoryChaptersTab";
import { StoryEndingsTab } from "./story/StoryEndingsTab";
import { StoryEvidenceTab } from "./story/StoryEvidenceTab";
import { StoryHeaderBar } from "./story/StoryHeaderBar";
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
  const scrollHostRef = useRef<HTMLDivElement | null>(null);

  const normalizedTab: "chapters" | "evidence" | "endings" =
    storyTab === "endings"
      ? "endings"
      : storyTab === "evidence" || storyTab === "tapes"
        ? "evidence"
        : "chapters";

  useEffect(() => {
    if (scrollHostRef.current) {
      scrollHostRef.current.scrollTop = 0;
    }
    if (typeof window !== "undefined" && typeof window.scrollTo === "function") {
      window.scrollTo(0, 0);
    }
  }, [normalizedTab]);

  if (!storyIndex) {
    return (
      <div class="nrc-story-view" ref={scrollHostRef}>
        <div class="nrc-empty-state">
          <strong>{t("story.unavailableTitle")}</strong>
          <p>{t("story.unavailableHint")}</p>
        </div>
      </div>
    );
  }

  const criticalCount =
    storyStatus?.activeHazards?.filter((h) => h.severity === "Critical").length ?? 0;
  const showEvidenceCount =
    storySpoilerMode === "full" || isStoryEvidenceRevealed(storyIndex, storyStatus);

  const tabs: Array<{
    id: "chapters" | "evidence" | "endings";
    label: string;
    count?: number;
    critical?: boolean;
  }> = [
    {
      id: "chapters",
      label: t("story.tabChapters"),
      count: storyIndex.chapters.length,
      critical: criticalCount > 0,
    },
    {
      id: "evidence",
      label: tr(t, "story.tabIntel", "Intel & Lore"),
      count: showEvidenceCount ? storyIndex.evidenceCatalog.majorItems.length : undefined,
    },
    { id: "endings", label: t("story.tabEndings"), count: storyIndex.endings.length },
  ];

  return (
    <div class="nrc-story-shell">
      <div class="nrc-subtabs nrc-story-subtabs">
        <div class="nrc-story-subtabs-list" role="tablist" aria-label={t("story.tabsAria")}>
          {tabs.map((tab) => {
            const active = normalizedTab === tab.id;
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

      <div class="nrc-story-view" ref={scrollHostRef}>
        <StoryHeaderBar
          storyIndex={storyIndex}
          storyStatus={storyStatus}
          spoilerMode={storySpoilerMode}
        />

        <div class="nrc-story-tab-body">
          {normalizedTab === "endings" && (
            <StoryEndingsTab
              storyIndex={storyIndex}
              storyStatus={storyStatus}
              spoilerMode={storySpoilerMode}
            />
          )}
          {normalizedTab === "chapters" && (
            <StoryChaptersTab
              storyIndex={storyIndex}
              storyStatus={storyStatus}
              taskIndex={taskIndex}
              selectedChapterId={selectedChapterId}
              spoilerMode={storySpoilerMode}
              initialWarningsOpen={storyTab === "watchlist"}
            />
          )}
          {normalizedTab === "evidence" && (
            <StoryEvidenceTab
              storyIndex={storyIndex}
              storyStatus={storyStatus}
              spoilerMode={storySpoilerMode}
              initialLoreSection={storyTab === "tapes" ? "tapes" : undefined}
            />
          )}
        </div>
      </div>
    </div>
  );
}
