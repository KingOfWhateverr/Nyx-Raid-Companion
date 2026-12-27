import { PLAYER_SELF_TRADER_ID } from "../../domain/eftIds";
import { formatNumber, type Translator, translateWithFallback as tr } from "../../i18n";
import type {
  StoryAdvisoryCategory,
  StoryAdvisorySeverity,
  StoryChapterDto,
  StoryEndingDto,
  StoryEndingLiveState,
  StoryEvidenceLiveState,
  StoryFailTriggerSeverity,
  StoryIndexResponseDto,
  StoryStatusResponseDto,
  StoryStepDto,
  StoryTapeLiveState,
} from "../../types/api";
import { TaskStatus } from "../../types/api";

export const STORY_PLAYER_TRADER_ID = PLAYER_SELF_TRADER_ID;
export const TICKET_CHAPTER_ID = "68da33fe00868edcb6025ac4";

export type TicketRouteKey = "savior" | "fallen" | "debtor" | "survivor";
export type TicketRouteFilter = TicketRouteKey | "all";

export const TICKET_ROUTE_ORDER: readonly TicketRouteKey[] = [
  "savior",
  "fallen",
  "debtor",
  "survivor",
];

export const STORY_ENDING_IDS: Record<TicketRouteKey, string> = {
  savior: "68a6e8f1a7455e5e23099ad8",
  fallen: "68a6e8e4a8d0bee0b5324d96",
  debtor: "68a6028ef4c23ebbbc49da4b",
  survivor: "68a6e8c834a37e244710d516",
};

export const LIGHTKEEPER_RECOVERY_STEP_IDS = new Set([
  "68f4d98bd2016ca1a60461a4",
  "68f4d9a36fecaa2fae0019fb",
]);

export const TICKET_CASE_KEPT_TALK_ID = "68e1a9e8ac971c444c06fad7";
export const TICKET_CASE_PRAPOR_TALK_ID = "68d82d29d34befa7d30b8771";

const TICKET_OPENING_START_IDS = new Set(["68e19fee596a40531902e73c"]);
const TICKET_OPENING_KEPT_CASE_IDS = new Set([
  TICKET_CASE_KEPT_TALK_ID,
  "67bc801c7801bf5c41017b6d",
  "67bc86024e7dbc3aa202431b",
]);
const TICKET_OPENING_PRAPOR_CASE_IDS = new Set([
  TICKET_CASE_PRAPOR_TALK_ID,
  "68d922a310451b42200b33bf",
  "67bc646c6e34475fea09d2a5",
  "67bc6acd21692c74e700bc66",
  "68f4de9df50153689f033320",
  "67bc79321d99d6ebe5014b5a",
  "67bc798e612537def10eac17",
  "67bc7abc7801bf5c41017b68",
  "68dac755bf449210f60f0e6e",
]);
const TICKET_OPENING_CONVERGE_IDS = new Set([
  "68e2d8d52a2449612b06ac9b",
  "68e2ecfeb88d405a420774f5",
  "68fbdbae729bd58bc80974f1",
  "67bc8c817801bf5c41017b73",
]);
const TICKET_RFID_SHARED_IDS = new Set([
  "67bc93e6adb794ecb40f574d",
  "67bc9970a23671dbdd023d38",
  "67bc9d70adb794ecb40f5755",
  "67bdafa17c1ef7a64804319c",
]);
const TICKET_RFID_PENALTY_IDS = new Set([
  "67bc9e3e7801bf5c41017b82",
  "68e6a5b42a3fa47e9100c196",
  "67bc9eda1d99d6ebe5014b65",
  "67bca04f21692c74e700bc72",
]);

const TICKET_ROUTE_STEP_IDS: Record<TicketRouteKey, ReadonlySet<string>> = {
  savior: new Set([
    "68e7e20801bd936405037bee",
    "67bdeeee884b40ea9d08b5c4",
    "68e90a73a3d110355b03e3a2",
    "68ea9b0b8bfb4ae0aa04ddf9",
    "68f03d79d0745b2b100be32c",
    "67bdf2cecf0cc29475092199",
    "69247ccc803723e83c0439fd",
    "6924820dbf8cf5498b05dac0",
    "68e9156369a053d132045c56",
    "67bdf8c066ca1d79a202463a",
    "692d64d15848ea322008ffd1",
  ]),
  fallen: new Set([
    "67c1b1ce6ca792f90f09e4f3",
    "67c1b3c2b4221784e8006959",
    "68ec01b3a97b336a99013e24",
    "67c862bd9f9b7ef9090651d8",
  ]),
  debtor: new Set([
    "68f16d504a7305f74f0c746b",
    "67c87a7228d3adac2e09a16f",
    "67c87ac69abbc3d84b085b7a",
    "67c88292964e366a96023a40",
    "67c8846ac2ca1d06400680a0",
    "67c9877aff0329206209cb67",
  ]),
  survivor: new Set([
    "67bf0b433a42164a550e8635",
    "67c0970d2669b12ac6034baa",
    "67c08f0268e50a07b10d25a6",
  ]),
};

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

export function isLightkeeperRecoveryStep(step: StoryStepDto): boolean {
  return (
    LIGHTKEEPER_RECOVERY_STEP_IDS.has(step.stepId.trim().toLowerCase()) ||
    /^restore access to lightkeeper/i.test(step.title.trim())
  );
}

export function endingToTicketRouteKey(
  ending: Pick<StoryEndingDto, "endingId" | "systemName" | "title"> | null | undefined
): TicketRouteKey | null {
  if (!ending) return null;
  const idLower = ending.endingId.trim().toLowerCase();
  for (const key of TICKET_ROUTE_ORDER) {
    if (idLower === STORY_ENDING_IDS[key] || idLower === key) {
      return key;
    }
  }
  const titleLower = ending.title.trim().toLowerCase();
  if (titleLower === "savior") return "savior";
  if (titleLower === "fallen") return "fallen";
  if (titleLower === "debtor") return "debtor";
  if (titleLower === "survivor") return "survivor";
  const sysLower = ending.systemName.trim().toLowerCase();
  if (sysLower.includes("humanity") || sysLower === "savior") return "savior";
  if (sysLower.includes("darkness") || sysLower === "fallen") return "fallen";
  if (sysLower.includes("yourself") || sysLower === "debtor") return "debtor";
  if (sysLower.includes("survived") || sysLower === "survivor") return "survivor";
  return null;
}

export function findEndingForTicketRoute(
  storyIndex: StoryIndexResponseDto,
  route: TicketRouteKey
): StoryEndingDto | null {
  return storyIndex.endings.find((ending) => endingToTicketRouteKey(ending) === route) ?? null;
}

export function resolvePinnedEnding(
  storyIndex: StoryIndexResponseDto | null | undefined,
  storyStatus: StoryStatusResponseDto | null | undefined,
  pinnedEndingId: string | null | undefined
): { ending: StoryEndingDto; state: StoryEndingLiveState; routeKey: TicketRouteKey | null } | null {
  const target = pinnedEndingId?.trim().toLowerCase();
  if (!target || !storyIndex?.endings?.length) return null;

  const matched = storyIndex.endings.find(
    (ending) =>
      ending.endingId.trim().toLowerCase() === target ||
      ending.systemName.trim().toLowerCase() === target ||
      ending.title.trim().toLowerCase() === target ||
      endingToTicketRouteKey(ending) === target
  );
  if (!matched) return null;

  const liveByKey = new Map<string, StoryEndingLiveState>();
  for (const entry of storyStatus?.endingStates ?? []) {
    if (entry.endingId) liveByKey.set(entry.endingId.trim().toLowerCase(), entry.state);
    if (entry.systemName) liveByKey.set(entry.systemName.trim().toLowerCase(), entry.state);
  }
  const state =
    liveByKey.get(matched.endingId.trim().toLowerCase()) ??
    liveByKey.get(matched.systemName.trim().toLowerCase()) ??
    "Achievable";
  return {
    ending: matched,
    state,
    routeKey: endingToTicketRouteKey(matched),
  };
}

export interface TicketChapterPartition {
  isTicketLayout: boolean;
  openingStart: StoryStepDto[];
  openingKeptCase: StoryStepDto[];
  openingPraporCase: StoryStepDto[];
  openingConverge: StoryStepDto[];
  rfidShared: StoryStepDto[];
  rfidPenaltyFallback: StoryStepDto[];
  routes: Record<TicketRouteKey, StoryStepDto[]>;
  recovery: StoryStepDto[];
}

export function partitionTicketChapterSteps(
  chapterId: string,
  orderedSteps: readonly StoryStepDto[]
): TicketChapterPartition {
  const result: TicketChapterPartition = {
    isTicketLayout: false,
    openingStart: [],
    openingKeptCase: [],
    openingPraporCase: [],
    openingConverge: [],
    rfidShared: [],
    rfidPenaltyFallback: [],
    routes: {
      savior: [],
      fallen: [],
      debtor: [],
      survivor: [],
    },
    recovery: [],
  };

  if (chapterId.trim().toLowerCase() !== TICKET_CHAPTER_ID) {
    return result;
  }

  let matchedRouteStepCount = 0;
  for (const step of orderedSteps) {
    const id = step.stepId.trim().toLowerCase();
    if (isLightkeeperRecoveryStep(step)) {
      result.recovery.push(step);
    } else if (TICKET_OPENING_START_IDS.has(id)) {
      result.openingStart.push(step);
    } else if (TICKET_OPENING_KEPT_CASE_IDS.has(id)) {
      result.openingKeptCase.push(step);
    } else if (TICKET_OPENING_PRAPOR_CASE_IDS.has(id)) {
      result.openingPraporCase.push(step);
    } else if (TICKET_OPENING_CONVERGE_IDS.has(id)) {
      result.openingConverge.push(step);
    } else if (TICKET_RFID_SHARED_IDS.has(id)) {
      result.rfidShared.push(step);
    } else if (TICKET_RFID_PENALTY_IDS.has(id)) {
      result.rfidPenaltyFallback.push(step);
    } else {
      let assigned = false;
      for (const routeKey of TICKET_ROUTE_ORDER) {
        if (TICKET_ROUTE_STEP_IDS[routeKey].has(id)) {
          result.routes[routeKey].push(step);
          matchedRouteStepCount++;
          assigned = true;
          break;
        }
      }
      if (!assigned) {
        result.openingConverge.push(step);
      }
    }
  }

  result.isTicketLayout = matchedRouteStepCount > 0;
  return result;
}

export function findTicketRouteForStepId(
  partition: TicketChapterPartition,
  stepId: string | null | undefined
): TicketRouteKey | null {
  const lower = stepId?.trim().toLowerCase();
  if (!lower) return null;
  for (const key of TICKET_ROUTE_ORDER) {
    if (partition.routes[key].some((step) => step.stepId.trim().toLowerCase() === lower)) {
      return key;
    }
  }
  return null;
}

export function resolveDefaultTicketRoute(
  partition: TicketChapterPartition,
  storyIndex: StoryIndexResponseDto,
  storyStatus: StoryStatusResponseDto | null,
  pinnedEndingId: string | null | undefined,
  focusedStepId: string | null | undefined,
  stepStatusByLowerId: ReadonlyMap<string, { status: number }>
): TicketRouteKey {
  const focusedRoute = findTicketRouteForStepId(partition, focusedStepId);
  if (focusedRoute) return focusedRoute;

  const pinned = resolvePinnedEnding(storyIndex, storyStatus, pinnedEndingId);
  if (pinned?.routeKey) return pinned.routeKey;

  const liveByKey = new Map<string, StoryEndingLiveState>();
  for (const entry of storyStatus?.endingStates ?? []) {
    if (entry.endingId) liveByKey.set(entry.endingId.trim().toLowerCase(), entry.state);
    if (entry.systemName) liveByKey.set(entry.systemName.trim().toLowerCase(), entry.state);
  }
  for (const preferredState of ["Achieved", "ActiveRoute"] as const) {
    for (const key of TICKET_ROUTE_ORDER) {
      const ending = findEndingForTicketRoute(storyIndex, key);
      if (!ending) continue;
      const st =
        liveByKey.get(ending.endingId.trim().toLowerCase()) ??
        liveByKey.get(ending.systemName.trim().toLowerCase());
      if (st === preferredState) return key;
    }
  }

  for (const key of TICKET_ROUTE_ORDER) {
    const hasProgress = partition.routes[key].some((step) => {
      const st = stepStatusByLowerId.get(step.stepId.trim().toLowerCase())?.status;
      return (
        st === TaskStatus.Started ||
        st === TaskStatus.AvailableForFinish ||
        st === TaskStatus.Success
      );
    });
    if (hasProgress) return key;
  }

  return "savior";
}

export interface TerminalEntryItemSpec {
  id: string;
  tpls: readonly string[];
  defaultLabel: string;
  risk: "irreplaceable" | "recraftable" | "rebuyable" | "key_item";
  note: string;
}

export interface EvaluatedTerminalEntryItem extends TerminalEntryItemSpec {
  label: string;
  packedCount: number;
  stashCount: number;
  status: "packed" | "in_stash" | "missing";
}

const TERMINAL_ENTRY_ITEMS_BY_STEP_ID: Record<string, readonly TerminalEntryItemSpec[]> = {
  // Savior finale
  "67bdf8c066ca1d79a202463a": [
    {
      id: "alpha-1-case",
      tpls: ["67c033719dacd7c19f0f9f46", "68f77d874ea3f761790e8c05"],
      defaultLabel: "Secure container Alpha-1 with TerraGroup evidence",
      risk: "irreplaceable",
      note: "Do not lose — confiscated on Terminal entry and must be recovered from the armory before extracting.",
    },
    {
      id: "kerman-rfid",
      tpls: ["67c033fd0610e91bea056998"],
      defaultLabel: "Reprogrammed RFID card (Mr. Kerman)",
      risk: "recraftable",
      note: "Required for the Shoreline intercom. Can be re-crafted at Intelligence Center if lost.",
    },
  ],
  // Fallen finale
  "67c862bd9f9b7ef9090651d8": [
    {
      id: "prapor-rfid",
      tpls: ["67c04a6f9152fbdfa306cc66"],
      defaultLabel: "Reprogrammed RFID card (Prapor)",
      risk: "recraftable",
      note: "Required for the Shoreline intercom. Can be rewritten onto another blank RFID card if lost.",
    },
  ],
  // Debtor finale
  "67c9877aff0329206209cb67": [
    {
      id: "lightkeeper-rfid",
      tpls: ["67c04a6f9152fbdfa306cc66", "67c033fd0610e91bea056998"],
      defaultLabel: "RFID card from Lightkeeper",
      risk: "key_item",
      note: "Bring Lightkeeper's RFID card to the Shoreline Terminal intercom.",
    },
  ],
  // Survivor finale
  "67c08f0268e50a07b10d25a6": [
    {
      id: "prapor-letter",
      tpls: ["68f213f8ea61d1803707cf7a"],
      defaultLabel: "Letter from Prapor for Terminal Checkpoint",
      risk: "rebuyable",
      note: "Required for the Shoreline checkpoint intercom. Can be bought again from Prapor if lost.",
    },
  ],
};

export function evaluateTerminalEntryChecklist(
  step: StoryStepDto,
  inventoryStacks: ReadonlyArray<{
    templateId: string;
    totalCount?: number;
    pmcEquippedCount?: number;
    securedContainerCount?: number;
    specialSlotCount?: number;
  }>,
  itemLabelsByTpl?: ReadonlyMap<string, string>
): EvaluatedTerminalEntryItem[] {
  const stepLower = step.stepId.trim().toLowerCase();
  const specs = TERMINAL_ENTRY_ITEMS_BY_STEP_ID[stepLower];
  if (!specs || specs.length === 0) return [];

  const stackByTpl = new Map<string, (typeof inventoryStacks)[number]>();
  for (const st of inventoryStacks) {
    stackByTpl.set(st.templateId.trim().toLowerCase(), st);
  }

  // Also include any HasItem objective TPLs on the step itself if not already listed
  const hasItemTpls = new Map<string, string>();
  for (const obj of step.objectives) {
    if (obj.conditionType === "HasItem" && obj.targetId) {
      hasItemTpls.set(obj.targetId.trim().toLowerCase(), obj.targetName || obj.text);
    }
    for (const ri of obj.requiredItems ?? []) {
      for (let i = 0; i < ri.targetItemTpls.length; i++) {
        const tpl = ri.targetItemTpls[i]?.trim().toLowerCase();
        const lbl = ri.targetItemLabels?.[i];
        if (tpl && lbl) hasItemTpls.set(tpl, lbl);
      }
    }
  }

  return specs.map((spec) => {
    let packedCount = 0;
    let totalCount = 0;
    let resolvedLabel = spec.defaultLabel;
    for (const rawTpl of spec.tpls) {
      const lower = rawTpl.trim().toLowerCase();
      const stack = stackByTpl.get(lower);
      if (stack) {
        const packed =
          (stack.pmcEquippedCount ?? 0) +
          (stack.securedContainerCount ?? 0) +
          (stack.specialSlotCount ?? 0);
        packedCount += packed;
        totalCount += stack.totalCount ?? 0;
      }
      const foundLabel = itemLabelsByTpl?.get(lower) ?? hasItemTpls.get(lower);
      if (foundLabel) {
        resolvedLabel = foundLabel;
      }
    }
    const stashCount = Math.max(0, totalCount - packedCount);
    const status: EvaluatedTerminalEntryItem["status"] =
      packedCount > 0 ? "packed" : stashCount > 0 ? "in_stash" : "missing";
    return {
      ...spec,
      label: resolvedLabel,
      packedCount,
      stashCount,
      status,
    };
  });
}

export function getActiveTerminalEntryChecklist(
  storyIndex: StoryIndexResponseDto | null | undefined,
  storyStatus: StoryStatusResponseDto | null | undefined,
  inventoryStacks: ReadonlyArray<{
    templateId: string;
    totalCount?: number;
    pmcEquippedCount?: number;
    securedContainerCount?: number;
    specialSlotCount?: number;
  }>,
  itemLabelsByTpl?: ReadonlyMap<string, string>
): Array<{ step: StoryStepDto; items: EvaluatedTerminalEntryItem[] }> {
  if (!storyIndex || !storyStatus) return [];
  const stepStatusLower = new Map<string, number>();
  for (const [k, v] of Object.entries(storyStatus.stepStatuses ?? {})) {
    stepStatusLower.set(k.trim().toLowerCase(), v.status);
  }
  const out: Array<{ step: StoryStepDto; items: EvaluatedTerminalEntryItem[] }> = [];
  for (const ch of storyIndex.chapters) {
    for (const step of ch.steps) {
      const idLower = step.stepId.trim().toLowerCase();
      if (!TERMINAL_ENTRY_ITEMS_BY_STEP_ID[idLower]) continue;
      const st = stepStatusLower.get(idLower);
      if (st === TaskStatus.Started || st === TaskStatus.AvailableForFinish) {
        const items = evaluateTerminalEntryChecklist(step, inventoryStacks, itemLabelsByTpl);
        if (items.length > 0) {
          out.push({ step, items });
        }
      }
    }
  }
  return out;
}

export function getLocalizedStoryAdvisory(
  advisoryId: string | null | undefined,
  fallbackTitle: string,
  fallbackMessage: string,
  t: Translator
): { title: string; message: string } {
  const id = advisoryId?.trim().toLowerCase();
  if (!id) return { title: fallbackTitle, message: fallbackMessage };
  return {
    title: tr(t, `story.advisory.${id}.title`, fallbackTitle),
    message: tr(t, `story.advisory.${id}.message`, fallbackMessage),
  };
}

export function getLocalizedTerminalItemNote(
  itemId: string,
  fallbackNote: string,
  t: Translator
): string {
  return tr(t, `story.terminalItem.${itemId}.note`, fallbackNote);
}

export function getLocalizedFailTriggerSummary(
  trigger: {
    targetLabel?: string | null;
    summary: string;
  },
  chapterName: string,
  t: Translator
): string {
  const raw = trigger.summary;
  if (raw === "Killing a Scav fails this step.") {
    return tr(t, "story.failTrigger.killScav", raw);
  }
  if (raw === "Two unsuccessful runs trigger a penalty.") {
    return tr(t, "story.failTrigger.raidPenalty", raw);
  }
  if (raw === "An unsuccessful raid resets this attempt.") {
    return tr(t, "story.failTrigger.raidReset", raw);
  }
  if (raw === "Choosing the alternate option closes this branch.") {
    return tr(t, "story.failTrigger.variableChoice", raw);
  }
  if (raw === "This condition can close the branch.") {
    return tr(t, "story.failTrigger.other", raw);
  }
  if (raw.startsWith("Losing Lightkeeper's trust closes this step in ")) {
    return tr(t, "story.failTrigger.lightkeeperTrust", raw, { chapter: chapterName });
  }
  if (trigger.targetLabel && raw.startsWith("Failing ") && raw.includes(" closes this step in ")) {
    return tr(t, "story.failTrigger.questFailed", raw, {
      task: trigger.targetLabel,
      chapter: chapterName,
    });
  }
  if (
    trigger.targetLabel &&
    raw.startsWith("Completing ") &&
    raw.includes(" closes this step in ")
  ) {
    return tr(t, "story.failTrigger.questCompleted", raw, {
      task: trigger.targetLabel,
      chapter: chapterName,
    });
  }
  return raw;
}
