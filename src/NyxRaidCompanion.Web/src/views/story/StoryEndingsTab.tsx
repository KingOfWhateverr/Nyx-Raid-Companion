import type { JSX } from "preact";
import { useEffect, useMemo, useState } from "preact/hooks";
import { IconLock, IconPin } from "../../components/Icons";
import { buildStoryFlowchartLayout, type StoryDagVisualState } from "../../domain/storyDagLayout";
import { formatRewardAmount } from "../../domain/taskIndex";
import { type Translator, translateWithFallback as tr } from "../../i18n";
import { formatRewardDisplay } from "../../i18n/labels";
import { useTranslation } from "../../i18n/useTranslation";
import { appStore, type StorySpoilerMode, useAppStore } from "../../state/store";
import type { StoryIndexResponseDto, StoryStatusResponseDto } from "../../types/api";
import {
  endingToTicketRouteKey,
  formatRubCost,
  getEndingStateCssClass,
  getEndingStateLabel,
  isStoryEvidenceRevealed,
  resolvePinnedEnding,
  TICKET_ROUTE_ORDER,
} from "./storyHelpers";

function formatEvidenceMarginText(margin: number | null, t: Translator): string | null {
  if (margin === null) return null;
  if (margin < 0) return t("story.evidenceMarginDeficit", { count: Math.abs(margin) });
  if (margin === 0) return t("story.evidenceMarginZero");
  return t("story.evidenceMarginSpare", { count: margin });
}

function getEvidenceMarginToneClass(margin: number | null): string {
  if (margin !== null && margin < 0) return "is-danger";
  if (margin === 0) return "is-warning";
  return "is-ok";
}

function getStoryEdgeArrowMarker(state: StoryDagVisualState): string {
  if (state === "taken") return "url(#nrc-story-arrow-taken)";
  if (state === "active") return "url(#nrc-story-arrow-active)";
  return "url(#nrc-story-arrow-default)";
}

interface StoryEndingsTabProps {
  storyIndex: StoryIndexResponseDto;
  storyStatus: StoryStatusResponseDto | null;
  spoilerMode: StorySpoilerMode;
}

export function StoryEndingsTab({
  storyIndex,
  storyStatus,
  spoilerMode,
}: StoryEndingsTabProps): JSX.Element {
  const { locale, t } = useTranslation();
  const { pinnedEndingId } = useAppStore();
  const [revealedEndingIds, setRevealedEndingIds] = useState<Set<string>>(() => new Set());
  const [flowchartRevealed, setFlowchartRevealed] = useState(false);

  const pinnedEnding = useMemo(
    () => resolvePinnedEnding(storyIndex, storyStatus, pinnedEndingId),
    [storyIndex, storyStatus, pinnedEndingId]
  );
  const pinnedEndingIdLower = pinnedEnding?.ending.endingId.trim().toLowerCase() ?? null;

  useEffect(() => {
    setRevealedEndingIds(new Set());
    setFlowchartRevealed(false);
  }, [storyStatus?.profileId, spoilerMode]);

  const evidenceRevealed =
    spoilerMode === "full" || isStoryEvidenceRevealed(storyIndex, storyStatus);
  const flowchartSpoilerGuarded =
    spoilerMode === "progressive" && !evidenceRevealed && !flowchartRevealed;

  const endingLiveById = useMemo(() => {
    const map = new Map<string, NonNullable<StoryStatusResponseDto["endingStates"]>[number]>();
    for (const live of storyStatus?.endingStates ?? []) {
      map.set(live.endingId.toLowerCase(), live);
      if (live.systemName) {
        map.set(live.systemName.toLowerCase(), live);
      }
    }
    return map;
  }, [storyStatus]);

  const orderedEndings = useMemo(() => {
    return [...storyIndex.endings].sort((a, b) => {
      const aKey = endingToTicketRouteKey(a);
      const bKey = endingToTicketRouteKey(b);
      const aRank = aKey ? TICKET_ROUTE_ORDER.indexOf(aKey) : 99;
      const bRank = bKey ? TICKET_ROUTE_ORDER.indexOf(bKey) : 99;
      return aRank - bRank;
    });
  }, [storyIndex.endings]);

  const flowchart = useMemo(
    () => buildStoryFlowchartLayout(storyIndex, storyStatus),
    [storyIndex, storyStatus]
  );

  const toggleRevealEnding = (endingId: string) => {
    setRevealedEndingIds((prev) => {
      const next = new Set(prev);
      if (next.has(endingId)) {
        next.delete(endingId);
      } else {
        next.add(endingId);
      }
      return next;
    });
  };

  return (
    <div class="nrc-story-endings-tab">
      <section class="nrc-story-section">
        <div class="nrc-story-section-head">
          <h2 class="nrc-section-heading nrc-story-endings-heading">{t("story.endingsHeading")}</h2>
        </div>

        <div class="nrc-story-endings-grid">
          {orderedEndings.map((ending) => {
            const live =
              endingLiveById.get(ending.endingId.toLowerCase()) ??
              endingLiveById.get(ending.systemName.toLowerCase()) ??
              null;
            const liveState = live?.state ?? "Achievable";
            const isSpoilerGuarded =
              spoilerMode === "progressive" &&
              liveState !== "Achieved" &&
              !revealedEndingIds.has(ending.endingId);

            const margin = live?.majorEvidenceMargin ?? null;
            const marginText =
              evidenceRevealed || !isSpoilerGuarded ? formatEvidenceMarginText(margin, t) : null;

            const hasSpoilerDetails = ending.rewards.length > 0 || ending.consequences.length > 0;
            const canToggleSpoiler = spoilerMode === "progressive" && liveState !== "Achieved";
            const isPinned = pinnedEndingIdLower === ending.endingId.trim().toLowerCase();

            return (
              <article
                key={ending.endingId}
                class={`nrc-story-ending-card ${getEndingStateCssClass(liveState)} ${isPinned ? "is-pinned-goal" : ""}`}
                data-ending-id={ending.endingId}
              >
                <div class="nrc-story-ending-card-head">
                  <div class="nrc-story-ending-title-wrap">
                    <h3 class="nrc-story-ending-title">{ending.title}</h3>
                    {ending.subtitle && !isSpoilerGuarded && (
                      <p class="nrc-story-ending-subtitle nrc-text-xs nrc-text-secondary">
                        {ending.subtitle}
                      </p>
                    )}
                  </div>
                  <div class="nrc-tag-row">
                    <button
                      type="button"
                      class={`nrc-btn nrc-btn-xs nrc-story-pin-btn ${isPinned ? "is-pinned" : ""}`}
                      aria-pressed={isPinned}
                      aria-label={
                        isPinned
                          ? tr(t, "story.unpinEndingAria", "Unpin {ending} target ending", {
                              ending: ending.title,
                            })
                          : tr(t, "story.pinEndingAria", "Pin {ending} as target ending", {
                              ending: ending.title,
                            })
                      }
                      title={
                        isPinned
                          ? tr(t, "story.pinnedEnding", "Pinned Goal")
                          : tr(t, "story.pinEnding", "Pin Goal")
                      }
                      onClick={() => appStore.togglePinnedEnding(ending.endingId)}
                    >
                      <IconPin size={12} filled={isPinned} />
                      <span>
                        {isPinned
                          ? tr(t, "story.pinnedEnding", "Pinned")
                          : tr(t, "story.pinEnding", "Pin Goal")}
                      </span>
                    </button>
                    <span class={`nrc-story-state-badge ${getEndingStateCssClass(liveState)}`}>
                      {getEndingStateLabel(liveState, t)}
                    </span>
                  </div>
                </div>

                {(live?.estimatedRoubleCost !== null && live?.estimatedRoubleCost !== undefined) ||
                marginText ? (
                  <div class="nrc-story-ending-metrics nrc-mono">
                    {live?.estimatedRoubleCost !== null &&
                      live?.estimatedRoubleCost !== undefined && (
                        <span class="nrc-tag">
                          {t("story.estimatedCost", {
                            cost: formatRubCost(live.estimatedRoubleCost, locale),
                          })}
                        </span>
                      )}
                    {marginText && (
                      <span class={`nrc-tag ${getEvidenceMarginToneClass(margin)}`}>
                        {t("story.evidenceMargin", { margin: marginText })}
                      </span>
                    )}
                  </div>
                ) : null}

                {live && live.reasons.length > 0 && (
                  <div class="nrc-story-ending-block">
                    <div class="nrc-story-subhead">{t("story.reasonsHeading")}</div>
                    <ul class="nrc-story-bullet-list">
                      {live.reasons.map((reason, idx) => (
                        <li key={idx}>{reason}</li>
                      ))}
                    </ul>
                  </div>
                )}

                {hasSpoilerDetails && isSpoilerGuarded ? (
                  <div class="nrc-story-ending-block nrc-story-spoiler-curtain nrc-story-consequences is-spoiler-blurred">
                    <div class="nrc-story-spoiler-curtain-copy">
                      <IconLock size={14} />
                      <span>{t("story.endingSpoilerCurtain")}</span>
                    </div>
                    <button
                      type="button"
                      class="nrc-btn nrc-btn-xs"
                      onClick={() => toggleRevealEnding(ending.endingId)}
                    >
                      {t("story.spoilerReveal")}
                    </button>
                  </div>
                ) : (
                  <div class="nrc-story-ending-disclosures">
                    {ending.rewards.length > 0 && (
                      <details class="nrc-story-ending-disclosure">
                        <summary class="nrc-story-ending-disclosure-summary">
                          <span>
                            {t("story.rewardsHeading")} ({ending.rewards.length})
                          </span>
                        </summary>
                        <div class="nrc-tag-row nrc-story-ending-disclosure-body">
                          {ending.rewards.map((reward, idx) => {
                            const display = formatRewardDisplay(reward, locale);
                            const amt = formatRewardAmount(reward, locale);
                            return (
                              <span key={`${reward.type}-${idx}`} class="nrc-tag">
                                {amt ? `${amt} ` : ""}
                                {display.label}
                              </span>
                            );
                          })}
                        </div>
                      </details>
                    )}

                    {ending.consequences.length > 0 && (
                      <details class="nrc-story-ending-disclosure">
                        <summary class="nrc-story-ending-disclosure-summary">
                          <span>{tr(t, "story.readEpilogue", "Read epilogue")}</span>
                        </summary>
                        <div class="nrc-story-consequences nrc-story-ending-disclosure-body">
                          <ul class="nrc-story-bullet-list">
                            {ending.consequences.map((line, idx) => (
                              <li key={idx}>{line}</li>
                            ))}
                          </ul>
                        </div>
                      </details>
                    )}

                    {canToggleSpoiler && (
                      <button
                        type="button"
                        class="nrc-btn nrc-btn-xs"
                        onClick={() => toggleRevealEnding(ending.endingId)}
                      >
                        {t("story.spoilerHide")}
                      </button>
                    )}
                  </div>
                )}
              </article>
            );
          })}
        </div>
      </section>

      {flowchart.nodes.length > 0 && (
        <section class="nrc-story-section nrc-story-flowchart-section">
          <div class="nrc-story-section-head">
            <h2 class="nrc-section-heading nrc-story-endings-heading">
              {tr(t, "story.flowchartTitle", "Storyline Decision & Ending Path")}
            </h2>
            {!flowchartSpoilerGuarded ? (
              <div class="nrc-story-flowchart-legend">
                <span class="nrc-story-legend-chip is-taken">{t("story.legendTaken")}</span>
                <span class="nrc-story-legend-chip is-active">{t("story.legendActive")}</span>
                <span class="nrc-story-legend-chip is-available">{t("story.legendAvailable")}</span>
                <span class="nrc-story-legend-chip is-locked-out">
                  {t("story.legendLockedOut")}
                </span>
                {spoilerMode === "progressive" && !evidenceRevealed && (
                  <button
                    type="button"
                    class="nrc-btn nrc-btn-xs"
                    onClick={() => setFlowchartRevealed(false)}
                  >
                    {t("story.spoilerHide")}
                  </button>
                )}
              </div>
            ) : null}
          </div>

          {flowchartSpoilerGuarded ? (
            <div
              class="nrc-story-spoiler-curtain"
              data-testid="story-flowchart-spoiler-notice"
              style={{ padding: "24px 16px" }}
            >
              <div class="nrc-story-spoiler-curtain-copy">
                <IconLock size={14} />
                <span>{t("story.endingSpoilerCurtain")}</span>
              </div>
              <button
                type="button"
                class="nrc-btn nrc-btn-xs"
                onClick={() => setFlowchartRevealed(true)}
              >
                {t("story.spoilerReveal")}
              </button>
            </div>
          ) : (
            <div
              class="nrc-story-flowchart-viewport"
              role="region"
              aria-label={t("story.flowchartAria")}
              onWheel={(e) => {
                const el = e.currentTarget;
                if (el.scrollWidth <= el.clientWidth) return;
                if (Math.abs(e.deltaY) > Math.abs(e.deltaX) && !e.ctrlKey && !e.metaKey) {
                  const atLeft = el.scrollLeft <= 0 && e.deltaY < 0;
                  const atRight =
                    el.scrollLeft + el.clientWidth >= el.scrollWidth - 1 && e.deltaY > 0;
                  if (atLeft || atRight) return;
                  e.preventDefault();
                  const step =
                    e.deltaMode === 1
                      ? e.deltaY * 32
                      : e.deltaMode === 2
                        ? e.deltaY * el.clientWidth
                        : e.deltaY;
                  el.scrollLeft += step;
                }
              }}
            >
              <div
                class="nrc-story-flowchart-stage"
                style={{
                  width: `${flowchart.width}px`,
                  height: `${flowchart.height}px`,
                }}
              >
                <svg
                  class="nrc-story-flowchart-svg"
                  width={flowchart.width}
                  height={flowchart.height}
                  viewBox={`0 0 ${flowchart.width} ${flowchart.height}`}
                  aria-hidden="true"
                >
                  <defs>
                    <marker
                      id="nrc-story-arrow-taken"
                      viewBox="0 0 10 10"
                      refX="8.5"
                      refY="5"
                      markerWidth="7"
                      markerHeight="7"
                      orient="auto-start-reverse"
                    >
                      <path d="M 0 1.5 L 8.5 5 L 0 8.5 z" />
                    </marker>
                    <marker
                      id="nrc-story-arrow-active"
                      viewBox="0 0 10 10"
                      refX="8.5"
                      refY="5"
                      markerWidth="6.5"
                      markerHeight="6.5"
                      orient="auto-start-reverse"
                    >
                      <path d="M 0 1.5 L 8.5 5 L 0 8.5 z" />
                    </marker>
                    <marker
                      id="nrc-story-arrow-default"
                      viewBox="0 0 10 10"
                      refX="8.5"
                      refY="5"
                      markerWidth="6"
                      markerHeight="6"
                      orient="auto-start-reverse"
                    >
                      <path d="M 0 1.5 L 8.5 5 L 0 8.5 z" />
                    </marker>
                  </defs>

                  {flowchart.edges.map((edge) => {
                    const marker = getStoryEdgeArrowMarker(edge.state);
                    return (
                      <g key={edge.id} class={`nrc-story-dag-edge is-${edge.state}`}>
                        <path d={edge.pathD} class="nrc-story-dag-edge-path" marker-end={marker} />
                      </g>
                    );
                  })}
                </svg>

                {flowchart.nodes.map((node) => {
                  const clickableChapter = node.chapterId;
                  const isPinnedNode =
                    node.kind === "ending" &&
                    pinnedEnding !== null &&
                    (node.id.trim().toLowerCase() === pinnedEndingIdLower ||
                      node.title.trim().toLowerCase() ===
                        pinnedEnding.ending.title.trim().toLowerCase() ||
                      (pinnedEnding.routeKey !== null &&
                        endingToTicketRouteKey({
                          endingId: node.id,
                          systemName: node.id,
                          title: node.title,
                        }) === pinnedEnding.routeKey));
                  return (
                    <button
                      key={node.id}
                      type="button"
                      class={`nrc-story-dag-node is-${node.kind} is-${node.state} ${isPinnedNode ? "is-pinned-goal" : ""}`}
                      style={{
                        left: `${node.x}px`,
                        top: `${node.y}px`,
                        width: `${node.width}px`,
                        height: `${node.height}px`,
                      }}
                      disabled={!clickableChapter}
                      onClick={() => {
                        if (clickableChapter) {
                          appStore.openStoryChapter(clickableChapter, "chapters");
                        }
                      }}
                      title={
                        clickableChapter
                          ? `${node.title} — ${t("story.jumpToChapter")}`
                          : node.title
                      }
                    >
                      <div class="nrc-story-dag-node-top">
                        <strong class="nrc-story-dag-node-title">
                          {isPinnedNode && (
                            <IconPin size={11} filled class="nrc-story-dag-pin-icon" />
                          )}{" "}
                          {node.title}
                        </strong>
                        {node.kind === "ending" && node.endingLiveState && (
                          <span
                            class={`nrc-story-state-badge is-compact ${getEndingStateCssClass(node.endingLiveState)}`}
                          >
                            {getEndingStateLabel(node.endingLiveState, t)}
                          </span>
                        )}
                      </div>
                      {(node.subtitle || node.isPointOfNoReturn) && (
                        <div class="nrc-story-dag-node-footer nrc-text-xs">
                          {node.subtitle && (
                            <span class="nrc-story-dag-node-sub">{node.subtitle}</span>
                          )}
                          {node.isPointOfNoReturn && (
                            <span class="nrc-story-ponr-inline" title={t("story.pointOfNoReturn")}>
                              <span class="nrc-story-ponr-dot" aria-hidden="true" />
                              <span>{t("story.pointOfNoReturn")}</span>
                            </span>
                          )}
                        </div>
                      )}
                    </button>
                  );
                })}

                {flowchart.edges.map((edge) => (
                  <div
                    key={`lbl-${edge.id}`}
                    class={`nrc-story-dag-edge-label is-${edge.state}`}
                    style={{
                      left: `${edge.labelPoint.x}px`,
                      top: `${edge.labelPoint.y}px`,
                    }}
                    title={edge.outcomeSummary || edge.label}
                  >
                    {edge.label}
                  </div>
                ))}
              </div>
            </div>
          )}
        </section>
      )}
    </div>
  );
}
