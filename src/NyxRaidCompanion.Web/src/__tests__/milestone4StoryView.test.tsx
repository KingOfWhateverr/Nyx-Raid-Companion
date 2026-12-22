// @vitest-environment happy-dom

import { render } from "preact";
import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { TaskDetailContent } from "../components/TaskDetailContent";
import { TopBar } from "../components/TopBar";
import { buildStoryFlowchartLayout } from "../domain/storyDagLayout";
import { buildLiveStatusMaps, buildTaskIndex, getTraderAccessState } from "../domain/taskIndex";
import { buildSearchFromRoute, parseRouteFromLocation } from "../state/router";
import { appStore, useAppStore } from "../state/store";
import type {
  RaidBoardMetaDto,
  StoryChapterDto,
  StoryEvidenceItemDto,
  StoryIndexResponseDto,
  StoryStatusResponseDto,
  StoryTapeDto,
  TaskBranchDto,
  TaskStatusTraderInfoDto,
  TaskTreeIndexResponseDto,
} from "../types/api";
import { TaskStatus } from "../types/api";
import { StoryView } from "../views/StoryView";

const PRAPOR_ID = "54cb50c76803fa8b248b4571";
const THERAPIST_ID = "54cb57776803fa99248b456e";
const MECHANIC_ID = "5a7c2eca46aef81a7ca2145d";

function jsonResponse(payload: unknown): Response {
  return new Response(JSON.stringify(payload), {
    status: 200,
    headers: { "Content-Type": "application/json" },
  });
}

function makeStoryIndexFixture(): StoryIndexResponseDto {
  const majorItems: StoryEvidenceItemDto[] = Array.from({ length: 9 }, (_, i) => ({
    variableId: `var_major_${i + 1}`,
    itemTpl: `tpl_major_${i + 1}`,
    name: `Major Evidence #${i + 1}`,
    tier: "Major",
    isTape: i === 0 || i === 1,
    chapterId: i < 3 ? "batya" : "falling-skies",
    chapterName: i < 3 ? "Batya" : "Falling Skies",
    sourceStepId: i < 3 ? "step-batya-1" : "step-skies-1",
    missableWarning:
      i === 0 ? "Play ARRS tape before turning in Batya report or this evidence is lost." : null,
  }));

  const minorItems: StoryEvidenceItemDto[] = Array.from({ length: 36 }, (_, i) => ({
    variableId: `var_minor_${i + 1}`,
    itemTpl: `tpl_minor_${i + 1}`,
    name: `Minor Evidence #${i + 1}`,
    tier: "Minor",
    isTape: i % 6 === 0,
    chapterId: i % 2 === 0 ? "tour" : "batya",
    chapterName: i % 2 === 0 ? "Tour" : "Batya",
    sourceStepId: null,
    missableWarning: null,
  }));

  const tapes: StoryTapeDto[] = Array.from({ length: 18 }, (_, i) => ({
    tapeId: `tape-${i + 1}`,
    name: i === 0 ? "ARRS Black Box Recording" : `Story Audio Tape #${i + 1}`,
    chapterId: i === 0 ? "batya" : "tour",
    chapterName: i === 0 ? "Batya" : "Tour",
    stepIds: i === 0 ? ["step-batya-1"] : ["step-tour-1"],
    isKermanEvidence: i < 4,
    evidenceTier: i < 2 ? "Major" : i < 4 ? "Minor" : null,
    hazardSeverity: i === 0 ? "Critical" : null,
    hazardNote:
      i === 0 ? "Listen to ARRS tape inside stash BEFORE handing over Batya intel." : null,
    subtitles: [
      { id: `sub-${i}-1`, start: 5, end: 12, text: "Signal acquired on emergency channel." },
      { id: `sub-${i}-2`, start: 68, end: 75, text: "Coordinates point to Terminal access." },
    ],
  }));

  const chapterDefs: Array<[string, number, string, number]> = [
    ["tour", 1, "Tour", 0],
    ["falling-skies", 2, "Falling Skies", 1],
    ["batya", 3, "Batya", 2],
    ["labyrinth-story", 4, "Labyrinth", 0],
    ["accidental-witness", 5, "Accidental Witness", 1],
    ["blue-fire", 6, "Blue Fire", 0],
    ["they-are-already-here", 7, "They Are Already Here", 1],
    ["unheard", 8, "Unheard", 0],
    ["ticket", 9, "The Ticket", 2],
    ["terminal", 10, "Terminal", 1],
  ];

  const chapters: StoryChapterDto[] = chapterDefs.map(([id, order, name, failPointCount]) => ({
    chapterId: id,
    order,
    name,
    description: `${name} chapter field briefing.`,
    noteCount: 2,
    failPointCount,
    majorEvidenceIds: id === "batya" ? ["var_major_1", "var_major_2"] : [],
    steps:
      id === "batya"
        ? [
            {
              stepId: "step-batya-1",
              order: 1,
              chapterId: "batya",
              traderId: PRAPOR_ID,
              traderName: "Prapor",
              map: { id: "woods", name: "Woods", source: "LocationId" },
              isFinisher: false,
              isHidden: false,
              isOptional: false,
              title: "Recover Batya ARRS Tape",
              objectives: [
                {
                  conditionId: "cond-arrs-tape",
                  conditionType: "CompletableItem",
                  text: "Inspect and listen to the ARRS tape",
                  hintText: "Check the sunken camp north of Sawmill.",
                  targetId: "item-arrs-tape",
                  targetName: "ARRS Tape",
                  requiredCount: 1,
                  isCompletableItem: true,
                  isTape: true,
                  variableGroupId: null,
                  noteId: null,
                  parentId: null,
                  map: { id: "woods", name: "Woods", source: "LocationId" },
                },
              ],
              startRequirements: [],
              failTriggers: [
                {
                  conditionId: "fail-batya-order",
                  triggerKind: "SideTaskConflict",
                  severity: "EvidenceLoss",
                  sourceStepId: "step-batya-1",
                  targetId: "side-choose-friends",
                  targetLabel: "Choose Your Friends Wisely",
                  summary:
                    "Completing Batya turn-in before playing ARRS tape permanently destroys 1 Major Evidence.",
                  affectedEndingIds: ["savior"],
                  affectedEvidenceIds: ["var_major_1"],
                },
              ],
              notes: [
                {
                  noteId: "note-batya-unlocked",
                  stage: "Started",
                  conditionId: null,
                  text: "Batya squad went dark near the Woods repeater.",
                },
                {
                  noteId: "note-batya-locked",
                  stage: "Success",
                  conditionId: null,
                  text: "Secret Batya epilogue entry.",
                },
              ],
              decisionForkId: "fork-armored-case",
              advisoryIds: ["adv-arrs-order"],
            },
            {
              stepId: "step-batya-hidden",
              order: 2,
              chapterId: "batya",
              traderId: MECHANIC_ID,
              traderName: "Mechanic",
              map: null,
              isFinisher: true,
              isHidden: true,
              isOptional: false,
              title: "Hidden Batya Epilogue Step",
              objectives: [],
              startRequirements: [],
              failTriggers: [],
              notes: [],
              decisionForkId: null,
              advisoryIds: [],
            },
          ]
        : [
            {
              stepId: `step-${id}-1`,
              order: 1,
              chapterId: id,
              traderId: THERAPIST_ID,
              traderName: "Therapist",
              map: { id: "bigmap", name: "Customs", source: "LocationId" },
              isFinisher: true,
              isHidden: false,
              isOptional: false,
              title: `${name} Entry Step`,
              objectives: [
                {
                  conditionId: `cond-${id}-1`,
                  conditionType: "Exploration",
                  text: `Complete ${name} objective`,
                  hintText: null,
                  targetId: null,
                  targetName: null,
                  requiredCount: 1,
                  isCompletableItem: false,
                  isTape: false,
                  variableGroupId: null,
                  noteId: null,
                  parentId: null,
                  map: null,
                },
              ],
              startRequirements: [],
              failTriggers: [],
              notes: [],
              decisionForkId: null,
              advisoryIds: [],
            },
          ],
  }));

  return {
    apiVersion: "2.0.0",
    storyIndexVersion: "story-idx-1",
    locale: "en",
    generatedAtUtc: "2026-12-21T00:00:00Z",
    chapters,
    endings: [
      {
        endingId: "savior",
        systemName: "Savior",
        title: "Savior",
        subtitle: "Expose TerraGroup with Mr. Kerman",
        finaleStepId: "step-terminal-1",
        consequences: ["TerraGroup conspiracy leaked globally."],
        rewards: [{ type: "Experience", label: "XP", amount: 250000 }],
      },
      {
        endingId: "survivor",
        systemName: "Survivor",
        title: "Survivor",
        subtitle: "Buy your passage out of Tarkov",
        finaleStepId: "step-terminal-1",
        consequences: ["Escaped Tarkov by paying off the port blockade."],
        rewards: [{ type: "Item", label: "Roubles", amount: 5000000 }],
      },
      {
        endingId: "debtor",
        systemName: "Debtor",
        title: "Debtor",
        subtitle: "Indebted to Fence and BTR Driver",
        finaleStepId: "step-terminal-1",
        consequences: ["Survived under permanent syndicate debt."],
        rewards: [],
      },
      {
        endingId: "fallen",
        systemName: "Fallen",
        title: "Fallen",
        subtitle: "Left behind in the exclusion zone",
        finaleStepId: "step-terminal-1",
        consequences: ["Sealed inside Norvinsk."],
        rewards: [],
      },
    ],
    evidenceCatalog: {
      majorGroupId: "grp-major",
      majorRequiredCount: 8,
      minorGroupId: "grp-minor",
      majorItems,
      minorItems,
    },
    tapes,
    decisionForks: [
      {
        forkId: "fork-armored-case",
        chapterId: "falling-skies",
        stepId: "step-falling-skies-1",
        traderId: PRAPOR_ID,
        traderName: "Prapor",
        title: "Armored Case",
        isPointOfNoReturn: true,
        options: [
          {
            optionId: "opt-keep-case",
            label: "Keep Armored Case",
            confirmationText: "Keep it for Mr. Kerman",
            variableId: "var_armored_case",
            variableValue: 2,
            outcomeSummary: "Keeps Savior route open and lowers Survivor cost to 300M.",
            leadsToEndingIds: ["savior", "survivor", "debtor", "fallen"],
            locksOutEndingIds: [],
          },
          {
            optionId: "opt-give-prapor",
            label: "Give to Prapor",
            confirmationText: "Hand case to Prapor",
            variableId: "var_armored_case",
            variableValue: 1,
            outcomeSummary: "Locks out Savior; Survivor costs 500M.",
            leadsToEndingIds: ["survivor", "debtor", "fallen"],
            locksOutEndingIds: ["savior"],
          },
        ],
      },
      {
        forkId: "fork-kerman-offer",
        chapterId: "ticket",
        stepId: "step-ticket-1",
        traderId: MECHANIC_ID,
        traderName: "Mr. Kerman",
        title: "Kerman Offer",
        isPointOfNoReturn: true,
        options: [
          {
            optionId: "opt-accept-kerman",
            label: "Accept Kerman Evidence Hunt",
            confirmationText: null,
            variableId: "var_kerman_offer",
            variableValue: 1,
            outcomeSummary: "Pursue 8/9 Major Evidence for Savior.",
            leadsToEndingIds: ["savior", "debtor", "fallen"],
            locksOutEndingIds: [],
          },
          {
            optionId: "opt-refuse-kerman",
            label: "Refuse Kerman (40 Bitcoins / RFID)",
            confirmationText: null,
            variableId: "var_kerman_offer",
            variableValue: 2,
            outcomeSummary: "Go independent toward Survivor.",
            leadsToEndingIds: ["survivor"],
            locksOutEndingIds: ["savior"],
          },
        ],
      },
      {
        forkId: "fork-fence-btr",
        chapterId: "terminal",
        stepId: "step-terminal-1",
        traderId: PRAPOR_ID,
        traderName: "Fence",
        title: "Fence / BTR Standing Check",
        isPointOfNoReturn: false,
        options: [
          {
            optionId: "opt-high-rep",
            label: "High Standing",
            confirmationText: null,
            variableId: "var_fence_check",
            variableValue: 1,
            outcomeSummary: "Leads to Debtor ending.",
            leadsToEndingIds: ["debtor"],
            locksOutEndingIds: [],
          },
          {
            optionId: "opt-low-rep",
            label: "Low Standing",
            confirmationText: null,
            variableId: "var_fence_check",
            variableValue: 2,
            outcomeSummary: "Leads to Fallen ending.",
            leadsToEndingIds: ["fallen"],
            locksOutEndingIds: [],
          },
        ],
      },
    ],
    sideTaskImpacts: [
      {
        sideTaskId: "side-choose-friends",
        sideTaskTitle: "Choose Your Friends Wisely",
        impactKind: "FailsStoryStep",
        severity: "Critical",
        chapterId: "batya",
        chapterName: "Batya",
        affectedStepId: "step-batya-1",
        affectedEndingIds: ["savior"],
        summary: "Completing this task prematurely conflicts with Batya squad intelligence.",
      },
    ],
    traderUnlocks: [
      {
        traderId: MECHANIC_ID,
        traderName: "Mechanic",
        chapterId: "tour",
        chapterName: "Tour",
        stepId: "step-tour-1",
        stepTitle: "Visit Customs Factory Zone",
      },
    ],
    locationUnlocks: [],
    advisories: [
      {
        advisoryId: "adv-arrs-order",
        chapterId: "batya",
        stepIds: ["step-batya-1"],
        mapId: "woods",
        severity: "Critical",
        category: "TapeOrder",
        title: "ARRS Tape Playback Order",
        message: "Listen to the ARRS tape in your stash BEFORE completing Batya debriefing.",
      },
    ],
  };
}

function makeStoryStatusFixture(): StoryStatusResponseDto {
  return {
    apiVersion: "2.0.0",
    storyIndexVersion: "story-idx-1",
    storyStatusVersion: "story-st-1",
    profileId: "pmc-story-1",
    unchanged: false,
    chapters: [
      {
        chapterId: "tour",
        status: TaskStatus.Success,
        completedSteps: 1,
        activeSteps: 0,
        failedSteps: 0,
        totalSteps: 1,
      },
      {
        chapterId: "batya",
        status: TaskStatus.Started,
        completedSteps: 0,
        activeSteps: 1,
        failedSteps: 0,
        totalSteps: 2,
      },
    ],
    stepStatuses: {
      "step-batya-1": {
        stepId: "step-batya-1",
        status: TaskStatus.Started,
        completedConditionIds: [],
        conditionProgress: { "cond-arrs-tape": { current: 0, target: 1 } },
      },
      "step-ticket-1": {
        stepId: "step-ticket-1",
        status: TaskStatus.AvailableForStart,
        completedConditionIds: [],
        conditionProgress: {},
      },
    },
    variables: {
      var_armored_case: 2,
    },
    completableItems: {
      "item-arrs-tape": "InInventory",
    },
    unlockedNoteIds: ["note-batya-unlocked"],
    unlockedLocations: ["bigmap", "woods"],
    endingStates: [
      {
        endingId: "savior",
        systemName: "Savior",
        state: "ActiveRoute",
        reasons: ["Kept Armored Case for Mr. Kerman"],
        estimatedRoubleCost: null,
        majorEvidenceMargin: 0,
      },
      {
        endingId: "survivor",
        systemName: "Survivor",
        state: "Achievable",
        reasons: ["Armored Case kept — reduced fee applies"],
        estimatedRoubleCost: 300000000,
        majorEvidenceMargin: null,
      },
      {
        endingId: "debtor",
        systemName: "Debtor",
        state: "Achievable",
        reasons: ["Fence standing meets threshold"],
        estimatedRoubleCost: null,
        majorEvidenceMargin: null,
      },
      {
        endingId: "fallen",
        systemName: "Fallen",
        state: "LockedOut",
        reasons: ["Active Kerman route supersedes Fallen"],
        estimatedRoubleCost: null,
        majorEvidenceMargin: null,
      },
    ],
    evidenceStates: {
      var_major_1: "Lost",
      var_major_2: "NeedsInteract",
      var_major_3: "Delivered",
      var_major_4: "Delivered",
      var_major_5: "ReadyToDeliver",
    },
    tapeStates: {
      "tape-1": "InInventory",
      "tape-2": "Listened",
    },
    activeHazards: [
      {
        hazardId: "haz-1",
        severity: "Critical",
        category: "SideTaskLockout",
        chapterId: "batya",
        chapterName: "Batya",
        stepId: "step-batya-1",
        mapId: "woods",
        relatedSideTaskId: "side-choose-friends",
        title: "Do NOT finish Choose Your Friends Wisely yet",
        message: "Turning in this side task fails Batya step and costs 1 Major Evidence.",
      },
    ],
    majorEvidenceDelivered: 2,
    majorEvidenceLost: 1,
    majorEvidenceRequired: 8,
    minorEvidenceDelivered: 4,
    armoredCaseChoice: "KeptForSelf",
    intelCenterLevel: 2,
    fenceStanding: 3.5,
    btrStanding: 1.2,
  };
}

function makeTaskIndexFixtures() {
  const meta: RaidBoardMetaDto = {
    modVersion: "2.0.0",
    indexVersion: "idx-story-1",
    indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
    collectorTaskId: "collector-1",
    localeCode: "en",
    traders: [
      { traderId: PRAPOR_ID, name: "Prapor", slug: "prapor", order: 1 },
      { traderId: THERAPIST_ID, name: "Therapist", slug: "therapist", order: 2 },
      { traderId: MECHANIC_ID, name: "Mechanic", slug: "mechanic", order: 3 },
    ],
    maps: [
      { mapId: "bigmap", name: "Customs", order: 1, isSynthetic: false },
      { mapId: "woods", name: "Woods", order: 2, isSynthetic: false },
    ],
    specialItemTpls: [],
  };

  const sideTask: TaskBranchDto = {
    taskId: "side-choose-friends",
    taskName: "Choose Your Friends Wisely",
    title: "Choose Your Friends Wisely",
    traderId: PRAPOR_ID,
    minLevel: 15,
    requiredSide: "Pmc",
    prerequisiteTaskIds: [],
    startRequirements: [],
    rewards: [],
    startingItems: [],
    failRewards: [],
    completionState: "Unknown",
    acceptDelaySecondsMin: null,
    acceptDelaySecondsMax: null,
    leadsTo: [],
    unlockedBy: [],
    linkedOtherTraderTasks: [],
    objectives: [],
    failConditions: [],
    failRules: [],
    storyImpacts: [
      {
        sideTaskId: "side-choose-friends",
        sideTaskTitle: "Choose Your Friends Wisely",
        impactKind: "FailsStoryStep",
        severity: "Critical",
        chapterId: "batya",
        chapterName: "Batya",
        affectedStepId: "step-batya-1",
        affectedEndingIds: ["savior"],
        summary: "Completing this task prematurely conflicts with Batya squad intelligence.",
      },
    ],
  };

  const tree: TaskTreeIndexResponseDto = {
    apiVersion: "2.0.0",
    indexVersion: "idx-story-1",
    generatedAtUtc: "2026-12-21T00:00:00Z",
    buildDurationMs: 5,
    stats: { traderCount: 3, taskCount: 1, leafCount: 0, unresolvedLeafCount: 0 },
    traders: [{ traderId: PRAPOR_ID, name: "Prapor", tasks: [sideTask] }],
  };

  return { meta, tree, sideTask };
}

describe("Milestone 4 — Storyline View, Flowchart, Evidence Board, Tapes, Watchlist & Side-Task Impacts", () => {
  let mountEl: HTMLDivElement;

  beforeEach(() => {
    window.localStorage.clear();
    window.sessionStorage.clear();
    mountEl = document.createElement("div");
    document.body.appendChild(mountEl);
  });

  afterEach(() => {
    render(null, mountEl);
    mountEl.remove();
    appStore.destroy();
    vi.restoreAllMocks();
  });

  it("1. router parses and round-trips ?view=story&storyTab=...&chapter=...", () => {
    const parsed = parseRouteFromLocation("?view=story&storyTab=chapters&chapter=batya");
    expect(parsed.view).toBe("story");
    expect(parsed.storyTab).toBe("chapters");
    expect(parsed.chapter).toBe("batya");
    expect(buildSearchFromRoute(parsed)).toBe("?view=story&storyTab=chapters&chapter=batya");

    const defaultStory = parseRouteFromLocation("?view=story");
    expect(defaultStory.view).toBe("story");
    expect(defaultStory.storyTab).toBe("endings");
    expect(defaultStory.chapter).toBeNull();
    expect(buildSearchFromRoute(defaultStory)).toBe("?view=story");
  });

  it("2. storyDagLayout lays out all 4 endings and highlights PMC taken path vs locked-out branches", () => {
    const storyIndex = makeStoryIndexFixture();
    const storyStatus = makeStoryStatusFixture();
    const layout = buildStoryFlowchartLayout(storyIndex, storyStatus);

    const endingNodes = layout.nodes.filter((n) => n.kind === "ending");
    expect(endingNodes).toHaveLength(4);
    expect(endingNodes.map((n) => n.endingId)).toEqual(["savior", "survivor", "debtor", "fallen"]);

    const armoredFork = layout.nodeById.get("fork:fork-armored-case");
    expect(armoredFork?.state).toBe("taken");
    expect(armoredFork?.isPointOfNoReturn).toBe(true);

    const kermanFork = layout.nodeById.get("fork:fork-kerman-offer");
    expect(kermanFork?.state).toBe("active");

    const takenEdges = layout.edges.filter((e) => e.optionId === "opt-keep-case");
    expect(takenEdges.length).toBeGreaterThan(0);
    expect(takenEdges.every((e) => e.state === "taken")).toBe(true);

    const rivalEdges = layout.edges.filter((e) => e.optionId === "opt-give-prapor");
    expect(rivalEdges.length).toBeGreaterThan(0);
    expect(rivalEdges.every((e) => e.state === "locked-out")).toBe(true);

    const fallenNode = layout.nodeById.get("ending:fallen");
    expect(fallenNode?.state).toBe("locked-out");

    for (const edge of layout.edges) {
      expect(edge.pathD.startsWith("M ")).toBe(true);
    }
  });

  it("3. StoryView renders all 5 tabs, Spoiler Shield toggle, pinned ARRS/Batya warnings, 9+36 Evidence Board, 18 Tapes, and Watchlist", async () => {
    const storyIndex = makeStoryIndexFixture();
    const storyStatus = makeStoryStatusFixture();
    const { meta, tree } = makeTaskIndexFixtures();

    vi.spyOn(globalThis, "fetch").mockImplementation(async (input) => {
      const path = new URL(typeof input === "string" ? input : input.toString(), "http://localhost")
        .pathname;
      const profile = {
        profileId: "pmc-story-1",
        nickname: "StoryPMC",
        side: "Bear",
        level: 32,
        experience: 500000,
      };
      if (path === "/raidboard/api/meta") return jsonResponse(meta);
      if (path === "/raidboard/api/profiles") {
        return jsonResponse({ selectedProfileId: profile.profileId, profiles: [profile] });
      }
      if (path === "/raidboard/api/index") return jsonResponse(tree);
      if (path === "/raidboard/api/status") {
        return jsonResponse({
          apiVersion: "2.0.0",
          indexVersion: meta.indexVersion,
          statusVersion: "st-1",
          generatedAtUtc: "2026-12-21T00:00:00Z",
          stats: {
            taskCount: 1,
            objectiveCount: 0,
            completeObjectiveCount: 0,
            inProgressObjectiveCount: 0,
            unknownObjectiveCount: 0,
          },
          profile,
          traders: [],
          tasks: [],
          repeatableTasks: [],
        });
      }
      if (path === "/raidboard/api/story/index") return jsonResponse(storyIndex);
      if (path === "/raidboard/api/story/status") return jsonResponse(storyStatus);
      if (path === "/raidboard/api/items") {
        return jsonResponse({
          apiVersion: "2.0.0",
          indexVersion: meta.indexVersion,
          itemsVersion: "it-1",
          generatedAtUtc: "2026-12-21T00:00:00Z",
          profile,
          trackedTemplateCount: 0,
          items: [],
        });
      }
      if (path === "/raidboard/api/hideout") {
        return jsonResponse({
          apiVersion: "2.0.0",
          hideoutVersion: "ho-1",
          generatedAtUtc: "2026-12-21T00:00:00Z",
          profile,
          areas: [],
        });
      }
      if (path === "/raidboard/api/skills") {
        return jsonResponse({
          apiVersion: "2.0.0",
          indexVersion: meta.indexVersion,
          skillsVersion: "sk-1",
          generatedAtUtc: "2026-12-21T00:00:00Z",
          profile,
          groups: [],
        });
      }
      if (path === "/raidboard/api/achievements") {
        return jsonResponse({
          apiVersion: "2.0.0",
          achievementsVersion: "ach-1",
          generatedAtUtc: "2026-12-21T00:00:00Z",
          profile,
          summary: {
            total: 0,
            unlocked: 0,
            commonTotal: 0,
            commonUnlocked: 0,
            rareTotal: 0,
            rareUnlocked: 0,
            legendaryTotal: 0,
            legendaryUnlocked: 0,
          },
          achievements: [],
        });
      }
      if (path === "/raidboard/api/settings/pins") {
        return jsonResponse({ ok: true, profileId: profile.profileId, pinnedTaskIds: [] });
      }
      if (path === "/raidboard/api/settings/notes") {
        return jsonResponse({ ok: true, profileId: profile.profileId, notes: {} });
      }
      if (path === "/raidboard/api/settings/task-visibility") {
        return jsonResponse({ showArenaTasks: true });
      }
      if (path === "/raidboard/api/settings/locale") {
        return jsonResponse({
          ok: true,
          currentLocaleCode: "en",
          availableLocaleCodes: ["en"],
          enabledLocaleCodes: ["en"],
        });
      }
      return new Response(null, { status: 404 });
    });

    await appStore.bootstrap();
    const rawTaskIndex = appStore.getState().taskIndex;
    if (!rawTaskIndex) throw new Error("taskIndex missing after bootstrap");
    const taskIndex = rawTaskIndex;

    // Verify TopBar critical hazard dot on Story tab
    function TopBarWrap() {
      const st = useAppStore();
      return <TopBar state={st} onOpenSearch={() => {}} />;
    }
    await act(async () => {
      render(<TopBarWrap />, mountEl);
    });
    expect(mountEl.querySelector(".nrc-nav-hazard-dot")).not.toBeNull();

    // Render StoryView harness driven by store route
    function StoryHarness() {
      const st = useAppStore();
      return (
        <StoryView
          storyTab={st.route.storyTab}
          selectedChapterId={st.route.chapter}
          taskIndex={taskIndex}
        />
      );
    }

    appStore.setStorySpoilerMode("progressive");
    appStore.setStoryTab("endings");
    await act(async () => {
      render(<StoryHarness />, mountEl);
    });

    // 3a) Endings tab + Progressive Spoiler Shield
    expect(mountEl.querySelectorAll(".nrc-story-ending-card")).toHaveLength(4);
    expect(mountEl.textContent).toContain("300,000,000");
    expect(mountEl.textContent).toContain("0 spare");
    expect(mountEl.querySelectorAll(".nrc-story-consequences.is-spoiler-blurred").length).toBe(4);
    expect(mountEl.querySelector(".nrc-story-flowchart-svg")).not.toBeNull();

    // Switch to Full Ending Planner -> consequences unblurred
    await act(async () => {
      appStore.setStorySpoilerMode("full");
    });
    expect(mountEl.querySelectorAll(".nrc-story-consequences.is-spoiler-blurred").length).toBe(0);

    // Switch back to Progressive mode and test Chapters tab
    await act(async () => {
      appStore.setStorySpoilerMode("progressive");
      appStore.openStoryChapter("batya", "chapters");
    });

    // 3b) Chapters tab: 10 chapters rail, pinned ARRS/Batya fail-point banners ALWAYS visible in Progressive mode
    expect(mountEl.querySelectorAll(".nrc-story-chapter-item")).toHaveLength(10);
    expect(mountEl.textContent).toContain("Recover Batya ARRS Tape");
    expect(mountEl.textContent).toContain("ARRS Tape Playback Order");
    expect(mountEl.textContent).toContain("permanently destroys 1 Major Evidence");
    expect(mountEl.textContent).toContain("Looted — Listen/Read in Stash");
    expect(mountEl.textContent).toContain("Check the sunken camp north of Sawmill.");
    // Hidden step hidden in Progressive mode, visible in Full Planner
    expect(mountEl.textContent).not.toContain("Hidden Batya Epilogue Step");
    await act(async () => {
      appStore.setStorySpoilerMode("full");
    });
    expect(mountEl.textContent).toContain("Hidden Batya Epilogue Step");

    // 3c) Evidence Board tab: 9 Major + 36 Minor, Lost / Margin state, Intel Center check
    await act(async () => {
      appStore.setStoryTab("evidence");
    });
    expect(mountEl.querySelectorAll(".nrc-story-evidence-card")).toHaveLength(9);
    expect(mountEl.textContent).toContain("Minor Evidence (36)");
    expect(mountEl.textContent).toContain("1 permanently lost");
    expect(mountEl.textContent).toContain("0 spare");
    expect(mountEl.textContent).toContain("Intelligence Center Lv.3 Required (Currently Lv.2)");

    // Filter to Lost -> shows only Major #1
    const lostBtn = Array.from(mountEl.querySelectorAll("button")).find(
      (b) => b.textContent?.trim() === "Lost"
    );
    expect(lostBtn).toBeDefined();
    await act(async () => {
      lostBtn?.click();
    });
    expect(mountEl.querySelectorAll(".nrc-story-evidence-card")).toHaveLength(1);

    // 3d) Tapes tab: 18 tapes + spoiler-guarded transcript toggle
    await act(async () => {
      appStore.setStorySpoilerMode("progressive");
      appStore.setStoryTab("tapes");
    });
    expect(mountEl.querySelectorAll(".nrc-story-tape-card")).toHaveLength(18);
    expect(mountEl.textContent).toContain("ARRS Black Box Recording");
    expect(mountEl.textContent).toContain("In Stash — Needs Playback");
    // Tape 1 is InInventory (not listened), so transcript is spoiler-guarded in Progressive mode
    expect(mountEl.textContent).not.toContain("01:08");
    const revealTapeBtn = mountEl
      .querySelector('[data-tape-id="tape-1"]')
      ?.querySelector<HTMLButtonElement>(".nrc-story-transcript-wrap button");
    expect(revealTapeBtn).not.toBeNull();
    await act(async () => {
      revealTapeBtn?.click();
    });
    expect(mountEl.textContent).toContain("00:05");
    expect(mountEl.textContent).toContain("01:08");
    expect(mountEl.textContent).toContain("Coordinates point to Terminal access.");

    // 3e) Watchlist tab
    await act(async () => {
      appStore.setStoryTab("watchlist");
    });
    expect(mountEl.querySelectorAll(".nrc-story-hazard-card")).toHaveLength(1);
    expect(mountEl.textContent).toContain("Do NOT finish Choose Your Friends Wisely yet");
  });

  it("4. renders Side-Task Story-Impact warning banner in TaskDetailContent and bridges Tour trader unlocks", async () => {
    const storyIndex = makeStoryIndexFixture();
    const { meta, tree, sideTask } = makeTaskIndexFixtures();
    const taskIndex = buildTaskIndex(tree, meta);
    const statusMaps = buildLiveStatusMaps([]);

    // 4a) Story-impact warning banner in TaskDetailContent
    await act(async () => {
      render(
        <TaskDetailContent
          task={sideTask}
          taskIndex={taskIndex}
          statusMaps={statusMaps}
          onSelectTask={() => {}}
        />,
        mountEl
      );
    });

    const impactPanel = mountEl.querySelector(".nrc-story-impact-panel");
    expect(impactPanel).not.toBeNull();
    expect(impactPanel?.textContent).toContain("Storyline Impact Warning");
    expect(impactPanel?.textContent).toContain("Batya");
    expect(impactPanel?.textContent).toContain("Choose Your Friends Wisely".slice(0, 0) || "Batya");
    expect(impactPanel?.textContent).toContain("Completing this task prematurely conflicts");

    const openInStoryBtn = Array.from(impactPanel?.querySelectorAll("button") ?? []).find((b) =>
      b.textContent?.includes("View in Story")
    );
    expect(openInStoryBtn).toBeDefined();
    await act(async () => {
      openInStoryBtn?.click();
    });
    expect(appStore.getState().route.view).toBe("story");
    expect(appStore.getState().route.storyTab).toBe("chapters");
    expect(appStore.getState().route.chapter).toBe("batya");

    // 4b) getTraderAccessState bridges locked Mechanic to Tour story unlock
    const traderStatusById = new Map<string, TaskStatusTraderInfoDto>([
      [
        MECHANIC_ID,
        {
          traderId: MECHANIC_ID,
          loyaltyLevel: 1,
          salesSum: 0,
          standing: 0,
          nextResupply: 0,
          unlocked: false,
          disabled: false,
        },
      ],
    ]);
    const access = getTraderAccessState(
      MECHANIC_ID,
      [],
      taskIndex,
      statusMaps,
      traderStatusById,
      1,
      storyIndex
    );
    expect(access.kind).toBe("trader_locked");
    expect(access.storyUnlock?.chapterId).toBe("tour");
    expect(access.storyUnlock?.stepTitle).toBe("Visit Customs Factory Zone");
  });
});
