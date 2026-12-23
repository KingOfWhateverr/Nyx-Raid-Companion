import { PLAYER_SELF_TRADER_ID } from "../../domain/eftIds";
import { formatNumber, type Translator } from "../../i18n";
import type {
  StoryAdvisoryCategory,
  StoryAdvisorySeverity,
  StoryChapterDto,
  StoryEndingLiveState,
  StoryEvidenceLiveState,
  StoryFailTriggerSeverity,
  StoryIndexResponseDto,
  StoryStatusResponseDto,
  StoryTapeLiveState,
} from "../../types/api";
import { TaskStatus } from "../../types/api";

export const STORY_PLAYER_TRADER_ID = PLAYER_SELF_TRADER_ID;

export function getDisplayStoryTraderName(
  traderId: string | null | undefined,
  traderName: string | null | undefined
): string | null {
  if ((traderId ?? "").trim().toLowerCase() === STORY_PLAYER_TRADER_ID) {
    return null;
  }
  const trimmed = (traderName ?? "").trim();
  return trimmed.length > 0 ? trimmed : null;
}

export function formatTapeTimestamp(seconds: number): string {
  if (!Number.isFinite(seconds) || seconds < 0) return "00:00";
  const total = Math.floor(seconds);
  const mins = Math.floor(total / 60);
  const secs = total % 60;
  return `${String(mins).padStart(2, "0")}:${String(secs).padStart(2, "0")}`;
}

export function formatRubCost(amount: number, locale: string): string {
  return `₽${formatNumber(amount, locale)}`;
}

export function getEndingStateLabel(state: StoryEndingLiveState, t: Translator): string {
  switch (state) {
    case "Achieved":
      return t("story.endingStateAchieved");
    case "ActiveRoute":
      return t("story.endingStateActiveRoute");
    case "Achievable":
      return t("story.endingStateAchievable");
    case "AtRisk":
      return t("story.endingStateAtRisk");
    case "LockedOut":
      return t("story.endingStateLockedOut");
  }
}

export function getEndingStateCssClass(state: StoryEndingLiveState): string {
  switch (state) {
    case "Achieved":
      return "is-achieved";
    case "ActiveRoute":
      return "is-active-route";
    case "Achievable":
      return "is-achievable";
    case "AtRisk":
      return "is-at-risk";
    case "LockedOut":
      return "is-locked-out";
  }
}

export function getEvidenceStateLabel(state: StoryEvidenceLiveState, t: Translator): string {
  switch (state) {
    case "Missing":
      return t("story.evidenceStateMissing");
    case "NeedsInteract":
      return t("story.evidenceStateNeedsInteract");
    case "ReadyToDeliver":
      return t("story.evidenceStateReadyToDeliver");
    case "Delivered":
      return t("story.evidenceStateDelivered");
    case "Lost":
      return t("story.evidenceStateLost");
  }
}

export function getEvidenceStateCssClass(state: StoryEvidenceLiveState): string {
  switch (state) {
    case "Delivered":
      return "is-delivered";
    case "ReadyToDeliver":
      return "is-ready";
    case "NeedsInteract":
      return "is-needs-interact";
    case "Lost":
      return "is-lost";
    default:
      return "is-missing";
  }
}

export function getTapeStateLabel(state: StoryTapeLiveState, t: Translator): string {
  switch (state) {
    case "Missing":
      return t("story.tapeStateMissing");
    case "InInventory":
      return t("story.tapeStateInInventory");
    case "Listened":
      return t("story.tapeStateListened");
    case "Delivered":
      return t("story.tapeStateDelivered");
  }
}

export function getTapeStateCssClass(state: StoryTapeLiveState): string {
  switch (state) {
    case "Delivered":
      return "is-delivered";
    case "Listened":
      return "is-listened";
    case "InInventory":
      return "is-in-inventory";
    default:
      return "is-missing";
  }
}

export function getSeverityLabel(severity: StoryAdvisorySeverity | "Info", t: Translator): string {
  switch (severity) {
    case "Critical":
      return t("story.severityCritical");
    case "Warning":
      return t("story.severityWarning");
    case "Tip":
      return t("story.severityTip");
    default:
      return t("story.severityInfo");
  }
}

export function getSeverityCssClass(severity: StoryAdvisorySeverity | "Info"): string {
  switch (severity) {
    case "Critical":
      return "is-critical";
    case "Warning":
      return "is-warning";
    default:
      return "is-tip";
  }
}

export function getFailTriggerSeverityLabel(
  severity: StoryFailTriggerSeverity,
  t: Translator
): string {
  switch (severity) {
    case "EndingLockout":
      return t("story.triggerEndingLockout");
    case "EvidenceLoss":
      return t("story.triggerEvidenceLoss");
    case "ResetAttempt":
      return t("story.triggerResetAttempt");
    case "BranchCancel":
      return t("story.triggerBranchCancel");
    case "Penalty":
      return t("story.severityWarning");
  }
}

export function getAdvisoryCategoryLabel(
  category: StoryAdvisoryCategory | string,
  t: Translator
): string {
  switch (category) {
    case "SideTaskLockout":
      return t("story.categorySideTaskLockout");
    case "TapeOrder":
      return t("story.categoryTapeOrder");
    case "NoScavKill":
      return t("story.categoryNoScavKill");
    case "NoDeathStreak":
      return t("story.categoryNoDeathStreak");
    case "PrematureLoot":
      return t("story.categoryPrematureLoot");
    case "PointOfNoReturn":
      return t("story.categoryPointOfNoReturn");
    case "TerminalReset":
      return t("story.categoryTerminalReset");
    case "InventorySpace":
      return t("story.categoryInventorySpace");
    case "EvidenceLoss":
      return t("story.triggerEvidenceLoss");
    case "EndingLockout":
      return t("story.triggerEndingLockout");
    default:
      return category;
  }
}

export function resolveActiveStoryChapter(
  storyIndex: StoryIndexResponseDto,
  storyStatus: StoryStatusResponseDto | null
): StoryChapterDto | null {
  const ordered = [...storyIndex.chapters].sort((a, b) => a.order - b.order);
  if (ordered.length === 0) return null;
  if (!storyStatus) return ordered[0];

  const liveById = new Map(storyStatus.chapters.map((c) => [c.chapterId.trim().toLowerCase(), c]));
  const active = ordered.find((ch) => {
    const live = liveById.get(ch.chapterId.trim().toLowerCase());
    return (
      (live && live.activeSteps > 0) ||
      live?.status === TaskStatus.Started ||
      live?.status === TaskStatus.AvailableForFinish
    );
  });
  if (active) return active;

  const available = ordered.find(
    (ch) => liveById.get(ch.chapterId.trim().toLowerCase())?.status === TaskStatus.AvailableForStart
  );
  if (available) return available;

  return ordered[0];
}

/**
 * Returns true once the player has progressed past Tour / intro into evidence-bearing
 * story chapters, made the Armored Case choice, or collected/delivered/lost any evidence
 * or Kerman evidence tape. Used to avoid spoiling Mr. Kerman's evidence hunt at Level 1
 * in Progressive Safe Mode.
 */
export function isStoryEvidenceRevealed(
  storyIndex: StoryIndexResponseDto,
  storyStatus: StoryStatusResponseDto | null
): boolean {
  if (!storyStatus) return false;
  if (
    storyStatus.armoredCaseChoice === "KeptForSelf" ||
    storyStatus.armoredCaseChoice === "GaveToPrapor"
  ) {
    return true;
  }
  if (
    (storyStatus.majorEvidenceDelivered ?? 0) > 0 ||
    (storyStatus.minorEvidenceDelivered ?? 0) > 0 ||
    (storyStatus.majorEvidenceLost ?? 0) > 0
  ) {
    return true;
  }
  for (const state of Object.values(storyStatus.evidenceStates ?? {})) {
    if (state && state !== "Missing") return true;
  }
  const kermanTapeIds = new Set(
    (storyIndex.tapes ?? [])
      .filter((tape) => tape.isKermanEvidence)
      .map((tape) => tape.tapeId.trim().toLowerCase())
  );
  for (const [tapeId, state] of Object.entries(storyStatus.tapeStates ?? {})) {
    if (state && state !== "Missing" && kermanTapeIds.has(tapeId.trim().toLowerCase())) {
      return true;
    }
  }
  const chapterById = new Map(
    (storyIndex.chapters ?? []).map((ch) => [ch.chapterId.trim().toLowerCase(), ch])
  );
  for (const chLive of storyStatus.chapters ?? []) {
    const chMeta = chapterById.get(chLive.chapterId.trim().toLowerCase());
    if (!chMeta) continue;
    const isPostIntroChapter = chMeta.order >= 1 || (chMeta.majorEvidenceIds?.length ?? 0) > 0;
    if (!isPostIntroChapter) continue;
    if (
      chLive.activeSteps > 0 ||
      chLive.completedSteps > 0 ||
      chLive.status === TaskStatus.Started ||
      chLive.status === TaskStatus.AvailableForFinish ||
      chLive.status === TaskStatus.Success
    ) {
      return true;
    }
  }
  return false;
}
