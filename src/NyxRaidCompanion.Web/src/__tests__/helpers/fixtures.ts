import { type BuiltTaskIndex, buildTaskIndex } from "../../domain/taskIndex";
import type {
  AchievementEntryDto,
  AchievementProgressResponseDto,
  CarriedLoadoutItemDto,
  HideoutAreaProgressDto,
  HideoutCraftRecipeDto,
  HideoutProgressResponseDto,
  PmcLoadoutSnapshotDto,
  RaidBoardMetaDto,
  RaidBoardMetaMapDto,
  RaidBoardMetaTraderDto,
  RaidBoardVersionsResponseDto,
  RepeatableTaskDto,
  StoryChapterDto,
  StoryEvidenceItemDto,
  StoryIndexResponseDto,
  StoryStatusResponseDto,
  StoryStepDto,
  StoryTapeDto,
  TaskBranchDto,
  TaskConditionNodeDto,
  TaskStatusProfileDto,
  TaskStatusResponseDto,
  TaskStatusTraderInfoDto,
  TaskTreeIndexResponseDto,
  TaskTreeTraderDto,
  TaskWeaponAssemblyRequirementDto,
} from "../../types/api";
import { TaskStatus } from "../../types/api";

export const TEST_TRADER_IDS = {
  PRAPOR: "54cb50c76803fa8b248b4571",
  THERAPIST: "54cb57776803fa99248b456e",
  SKIER: "58330581ace78e27b8b10cee",
  PEACEKEEPER: "5935c25fb3acc3127c3d8cd9",
  MECHANIC: "5a7c2eca46aef81a7ca2145d",
  RAGMAN: "5ac3b934156ae10c4430e83c",
  JAEGER: "5c0647fdd443bc2504c2d371",
  FENCE: "579dc571d53a0658a154fbec",
  LIGHTKEEPER: "638f541a29ffd1183d187f57",
  BTR_DRIVER: "656f0f98d80a697f855d34b1",
  PLAYER: "67f7af56c117b6140af2a607",
} as const;

export const TEST_ITEM_TPLS = {
  ROUBLES: "5449016a4bdc2d6f028b456f",
  SALEWA: "544fb45d4bdc2dee738b4568",
  GASAN: "590a3efd86f77437d351a25b",
  MARKER: "5991b51486f77447b112d44f",
  BOLTS: "57347c5b245977448d35f6e1",
  WIRES: "5c06779c86f77426e00dd782",
  HOSE: "5e2af2bc86f7746d3f3c33fc",
  DOGTAG: "59f32bb586f774757e1e8442",
} as const;

export const DEFAULT_TEST_PROFILE: TaskStatusProfileDto = {
  profileId: "pmc-test-1",
  nickname: "NyxTester",
  side: "Usec",
  level: 15,
  experience: 120000,
};

const DEFAULT_TEST_MAPS: RaidBoardMetaMapDto[] = [
  { mapId: "bigmap", name: "Customs", order: 101, bannerUrl: null, isSynthetic: false },
  { mapId: "factory4_day", name: "Factory", order: 102, bannerUrl: null, isSynthetic: false },
  { mapId: "woods", name: "Woods", order: 103, bannerUrl: null, isSynthetic: false },
];

export function makeObjective(overrides: Partial<TaskConditionNodeDto> = {}): TaskConditionNodeDto {
  const conditionId = overrides.conditionId ?? "cond-1";
  return {
    objectiveId: overrides.objectiveId ?? "obj-1",
    conditionId,
    rootConditionId: overrides.rootConditionId ?? conditionId,
    taskId: overrides.taskId ?? "task-1",
    map: null,
    taskType: "Kill",
    targetTaskId: null,
    conditionText: "Complete objective",
    requiredCount: 1,
    requiredItems: null,
    completionState: "Unknown",
    conditionIndex: 0,
    parentId: null,
    visibilityConditionTargets: [],
    children: [],
    ...overrides,
  };
}

export function makeWeaponAssembly(
  overrides: Partial<TaskWeaponAssemblyRequirementDto> = {}
): TaskWeaponAssemblyRequirementDto {
  return {
    targetItemTpls: [],
    containsItemTpls: [],
    requiredCategoryIds: [],
    targetItemLabels: null,
    containsItemLabels: null,
    requiredCategoryLabels: null,
    durability: null,
    ergonomics: null,
    recoil: null,
    magazineCapacity: null,
    weight: null,
    width: null,
    height: null,
    baseAccuracy: null,
    effectiveDistance: null,
    muzzleVelocity: null,
    emptyTacticalSlot: null,
    ...overrides,
  };
}

export function makeTask(overrides: Partial<TaskBranchDto> = {}): TaskBranchDto {
  const taskId = overrides.taskId ?? "task-1";
  const resolvedTitle = overrides.title ?? overrides.taskName ?? taskId;
  return {
    taskId,
    taskName: overrides.taskName ?? resolvedTitle,
    title: resolvedTitle,
    traderId: TEST_TRADER_IDS.PRAPOR,
    minLevel: 1,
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
    ...overrides,
  };
}

export function makeTrader(
  overrides: Partial<RaidBoardMetaTraderDto> = {}
): RaidBoardMetaTraderDto {
  const name = overrides.name ?? "Prapor";
  return {
    traderId: TEST_TRADER_IDS.PRAPOR,
    name,
    slug: overrides.slug ?? name.toLowerCase().replace(/\s+/g, "-"),
    order: 0,
    avatarUrl: null,
    ...overrides,
  };
}

export function makeMeta(overrides: Partial<RaidBoardMetaDto> = {}): RaidBoardMetaDto {
  return {
    modVersion: "2.0.0-test",
    indexVersion: "idx-test-1",
    indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
    collectorTaskId: "5c51aac186f77432ea65c552",
    localeCode: "en",
    traders: [
      makeTrader({ traderId: TEST_TRADER_IDS.PRAPOR, name: "Prapor", slug: "prapor", order: 0 }),
      makeTrader({
        traderId: TEST_TRADER_IDS.THERAPIST,
        name: "Therapist",
        slug: "therapist",
        order: 1,
      }),
      makeTrader({
        traderId: TEST_TRADER_IDS.MECHANIC,
        name: "Mechanic",
        slug: "mechanic",
        order: 2,
      }),
    ],
    maps: DEFAULT_TEST_MAPS.map((m) => ({ ...m })),
    specialItemTpls: [],
    ...overrides,
  };
}

export interface TestIndexOverrides {
  index?: Partial<TaskTreeIndexResponseDto>;
  meta?: Partial<RaidBoardMetaDto>;
}

export interface TestIndexFixture {
  index: TaskTreeIndexResponseDto;
  meta: RaidBoardMetaDto;
  built: BuiltTaskIndex;
}

export function makeTestIndex(
  tasks: TaskBranchDto[] = [],
  overrides: TestIndexOverrides = {}
): TestIndexFixture {
  const indexVersion =
    overrides.index?.indexVersion ?? overrides.meta?.indexVersion ?? "idx-test-1";
  const meta = makeMeta({
    ...overrides.meta,
    indexVersion,
  });

  let traders: TaskTreeTraderDto[];
  if (overrides.index?.traders) {
    traders = overrides.index.traders;
  } else {
    const traderMap = new Map<string, TaskTreeTraderDto>();
    for (const metaTrader of meta.traders) {
      traderMap.set(metaTrader.traderId, {
        traderId: metaTrader.traderId,
        name: metaTrader.name,
        tasks: [],
      });
    }
    for (const task of tasks) {
      let bucket = traderMap.get(task.traderId);
      if (!bucket) {
        bucket = {
          traderId: task.traderId,
          name: task.traderId,
          tasks: [],
        };
        traderMap.set(task.traderId, bucket);
      }
      bucket.tasks.push(task);
    }
    traders = Array.from(traderMap.values());
  }

  const allTasksCount = traders.reduce((sum, t) => sum + t.tasks.length, 0);
  const leafCount = traders.reduce(
    (sum, t) => sum + t.tasks.reduce((tSum, q) => tSum + q.objectives.length, 0),
    0
  );

  const index: TaskTreeIndexResponseDto = {
    apiVersion: "2.0.0",
    indexVersion,
    generatedAtUtc: "2026-01-01T00:00:00Z",
    buildDurationMs: 1,
    stats: {
      traderCount: traders.length,
      taskCount: allTasksCount,
      leafCount,
      unresolvedLeafCount: 0,
    },
    traders,
    ...overrides.index,
  };

  const built = buildTaskIndex(index, meta);
  return { index, meta, built };
}

export function makeHideoutArea(
  overrides: Partial<HideoutAreaProgressDto> = {}
): HideoutAreaProgressDto {
  return {
    type: 0,
    name: "Vents",
    currentLevel: 0,
    maxLevel: 3,
    progress01: 0,
    isConstructing: false,
    currentStageDescription: "",
    nextStage: null,
    upcomingStages: [],
    canUpgradeNow: false,
    ...overrides,
  };
}

export function makeCraftRecipe(
  overrides: Partial<HideoutCraftRecipeDto> = {}
): HideoutCraftRecipeDto {
  return {
    recipeId: "recipe-1",
    areaType: 10,
    areaName: "Workbench",
    requiredAreaLevel: 1,
    endProductTpl: TEST_ITEM_TPLS.WIRES,
    endProductLabel: "Bundle of wires",
    count: 2,
    productionTimeSeconds: 3600,
    requiredTaskIds: [],
    ingredients: [],
    isLocked: false,
    isUnlocked: true,
    ...overrides,
  };
}

export function makeHideoutSnapshot(
  overrides: Partial<HideoutProgressResponseDto> = {}
): HideoutProgressResponseDto {
  return {
    apiVersion: "2.0.0",
    hideoutVersion: "ho-test-1",
    generatedAtUtc: "2026-01-01T00:00:00Z",
    profile: { ...DEFAULT_TEST_PROFILE },
    areas: [],
    hideoutFirPolicy: "all_fir",
    craftRecipes: [],
    activeCrafts: [],
    ...overrides,
  };
}

export function makeLoadoutItem(
  overrides: Partial<CarriedLoadoutItemDto> = {}
): CarriedLoadoutItemDto {
  return {
    templateId: TEST_ITEM_TPLS.MARKER,
    label: "MS2000 Marker",
    count: 1,
    firCount: 0,
    inSecuredContainerCount: 0,
    inSpecialSlotCount: 0,
    ...overrides,
  };
}

export function makeLiveLoadout(
  overrides: Partial<PmcLoadoutSnapshotDto> = {}
): PmcLoadoutSnapshotDto {
  return {
    equippedWeapons: [],
    equippedGear: [],
    carriedItems: [],
    taskRaidItems: [],
    taskStashItems: [],
    ...overrides,
  };
}

export function makeStoryStep(overrides: Partial<StoryStepDto> = {}): StoryStepDto {
  const chapterId = overrides.chapterId ?? "tour";
  return {
    stepId: overrides.stepId ?? `step-${chapterId}-1`,
    order: 1,
    chapterId,
    traderId: TEST_TRADER_IDS.PRAPOR,
    traderName: "Prapor",
    map: { id: "bigmap", name: "Customs", source: "LocationId" },
    isFinisher: false,
    isHidden: false,
    isOptional: false,
    title: "Tour Entry Step",
    objectives: [],
    startRequirements: [],
    failTriggers: [],
    notes: [],
    decisionForkId: null,
    advisoryIds: [],
    ...overrides,
  };
}

export function makeStoryChapter(overrides: Partial<StoryChapterDto> = {}): StoryChapterDto {
  const chapterId = overrides.chapterId ?? "tour";
  const name = overrides.name ?? "Tour";
  const steps = overrides.steps ?? [
    makeStoryStep({
      chapterId,
      stepId: `step-${chapterId}-1`,
      title: `${name} Entry Step`,
    }),
  ];
  return {
    chapterId,
    order: 1,
    name,
    description: `${name} chapter field briefing.`,
    noteCount: 0,
    failPointCount: 0,
    majorEvidenceIds: [],
    steps,
    ...overrides,
  };
}

export interface StoryFixtureOverrides {
  storyIndex?: Partial<StoryIndexResponseDto>;
  storyStatus?: Partial<StoryStatusResponseDto>;
}

export interface StoryFixture {
  storyIndex: StoryIndexResponseDto;
  storyStatus: StoryStatusResponseDto;
}

export function makeStoryFixture(overrides: StoryFixtureOverrides = {}): StoryFixture {
  const storyIndexVersion =
    overrides.storyIndex?.storyIndexVersion ??
    overrides.storyStatus?.storyIndexVersion ??
    "story-idx-1";

  const defaultChapter = makeStoryChapter({
    chapterId: "tour",
    order: 1,
    name: "Tour",
  });

  const storyIndex: StoryIndexResponseDto = {
    apiVersion: "2.0.0",
    storyIndexVersion,
    locale: "en",
    generatedAtUtc: "2026-01-01T00:00:00Z",
    chapters: [defaultChapter],
    endings: [
      {
        endingId: "savior",
        systemName: "Savior",
        title: "Savior",
        subtitle: "Expose TerraGroup with Mr. Kerman",
        finaleStepId: defaultChapter.steps[0]?.stepId ?? "step-tour-1",
        consequences: ["TerraGroup conspiracy exposed."],
        rewards: [],
      },
    ],
    evidenceCatalog: {
      majorGroupId: "grp-major",
      majorRequiredCount: 8,
      minorGroupId: "grp-minor",
      majorItems: [],
      minorItems: [],
    },
    tapes: [],
    decisionForks: [],
    sideTaskImpacts: [],
    traderUnlocks: [],
    locationUnlocks: [],
    advisories: [],
    ...overrides.storyIndex,
  };

  const storyStatus: StoryStatusResponseDto = {
    apiVersion: "2.0.0",
    storyIndexVersion,
    storyStatusVersion: "story-st-1",
    profileId: DEFAULT_TEST_PROFILE.profileId,
    unchanged: false,
    chapters: storyIndex.chapters.map((chapter) => ({
      chapterId: chapter.chapterId,
      status: TaskStatus.Started,
      completedSteps: 0,
      activeSteps: chapter.steps.length,
      failedSteps: 0,
      totalSteps: chapter.steps.length,
    })),
    stepStatuses: Object.fromEntries(
      storyIndex.chapters.flatMap((chapter) =>
        chapter.steps.map((step) => [
          step.stepId,
          {
            stepId: step.stepId,
            status: TaskStatus.Started,
            completedConditionIds: [],
            conditionProgress: {},
          },
        ])
      )
    ),
    variables: {},
    completableItems: {},
    unlockedNoteIds: [],
    unlockedLocations: ["bigmap"],
    endingStates: storyIndex.endings.map((ending) => ({
      endingId: ending.endingId,
      systemName: ending.systemName,
      state: "Achievable",
      reasons: [],
      estimatedRoubleCost: null,
      majorEvidenceMargin: null,
    })),
    evidenceStates: {},
    tapeStates: {},
    activeHazards: [],
    majorEvidenceDelivered: 0,
    majorEvidenceLost: 0,
    majorEvidenceRequired: storyIndex.evidenceCatalog.majorRequiredCount,
    minorEvidenceDelivered: 0,
    armoredCaseChoice: "Undecided",
    intelCenterLevel: 0,
    fenceStanding: 0,
    btrStanding: 0,
    ...overrides.storyStatus,
  };

  return { storyIndex, storyStatus };
}

export function makeTaskStatusSnapshot(
  overrides: Partial<TaskStatusResponseDto> = {}
): TaskStatusResponseDto {
  const tasks = overrides.tasks ?? [];
  return {
    apiVersion: "2.0.0",
    indexVersion: "idx-test-1",
    statusVersion: "st-test-1",
    generatedAtUtc: "2026-01-01T00:00:00Z",
    stats: {
      taskCount: tasks.length,
      objectiveCount: 0,
      completeObjectiveCount: 0,
      inProgressObjectiveCount: 0,
      unknownObjectiveCount: 0,
    },
    profile: { ...DEFAULT_TEST_PROFILE },
    traders: [],
    tasks,
    repeatableTasks: [],
    ...overrides,
  };
}

export function makeVersionsResponse(
  overrides: Partial<RaidBoardVersionsResponseDto> = {}
): RaidBoardVersionsResponseDto {
  return {
    apiVersion: "2.0.0",
    indexVersion: "idx-test-1",
    profileId: DEFAULT_TEST_PROFILE.profileId,
    statusVersion: "st-test-1",
    itemsVersion: "it-test-1",
    hideoutVersion: "ho-test-1",
    skillsVersion: "sk-test-1",
    achievementsVersion: "ach-test-1",
    settingsVersion: "set-test-1",
    storyIndexVersion: "story-idx-1",
    storyStatusVersion: "story-st-1",
    inRaid: false,
    inRaidLocation: null,
    inRaidCharacter: null,
    ...overrides,
  };
}

export function makeHandoverObjective(
  taskId: string,
  idx: number,
  tpls: string[],
  labels: string[],
  quantity: number,
  foundInRaid = true,
  mapId: string | null = null
): TaskConditionNodeDto {
  return makeObjective({
    objectiveId: `obj-${taskId}-${idx}`,
    conditionId: `cond-${taskId}-${idx}`,
    rootConditionId: `cond-${taskId}-${idx}`,
    taskId,
    map: mapId ? { id: mapId, name: mapId, source: "LocationId" } : null,
    taskType: "HandoverItem",
    conditionText: `Hand over ${labels.join(" / ")}`,
    requiredCount: quantity,
    conditionIndex: idx,
    requiredItems: [
      {
        targetItemTpls: tpls,
        targetItemLabels: labels,
        quantity,
        foundInRaid,
        targetMatch: tpls.length > 1 ? "AnyOf" : "Single",
      },
    ],
  });
}

export function makeTraderStatus(
  traderId: string,
  overrides: Partial<TaskStatusTraderInfoDto> = {}
): TaskStatusTraderInfoDto {
  return {
    traderId,
    loyaltyLevel: 1,
    salesSum: 0,
    standing: 0,
    nextResupply: 0,
    unlocked: true,
    disabled: false,
    ...overrides,
  };
}

export function makeRepeatableTask(
  overrides: Partial<RepeatableTaskDto> & Pick<RepeatableTaskDto, "taskId" | "title">
): RepeatableTaskDto {
  return {
    category: "Daily",
    traderId: TEST_TRADER_IDS.PRAPOR,
    traderName: "Prapor",
    status: TaskStatus.Started,
    endTimeUnix: 1_700_010_000,
    xpReward: 5000,
    rewards: [],
    objectives: [],
    ...overrides,
  };
}

export function makeAchievementEntry(
  overrides: Partial<AchievementEntryDto> & Pick<AchievementEntryDto, "achievementId" | "name">
): AchievementEntryDto {
  return {
    description: "",
    rarity: "Common",
    side: "Pmc",
    hidden: false,
    isCustom: false,
    index: 0,
    imageUrl: null,
    isUnlocked: false,
    unlockedAtUnix: null,
    progressPercent: 0,
    showConditions: true,
    showProgress: true,
    progressBarEnabled: false,
    conditions: [],
    rewards: [],
    ...overrides,
  };
}

export function makeAchievementsSnapshot(
  achievements: AchievementEntryDto[],
  overrides: Partial<AchievementProgressResponseDto> = {}
): AchievementProgressResponseDto {
  const unlocked = achievements.filter((a) => a.isUnlocked).length;
  return {
    apiVersion: "2.0.0",
    achievementsVersion: "ach-test-1",
    generatedAtUtc: "2026-01-01T00:00:00Z",
    profile: { ...DEFAULT_TEST_PROFILE },
    summary: {
      total: achievements.length,
      unlocked,
      commonTotal: achievements.filter((a) => a.rarity === "Common").length,
      commonUnlocked: achievements.filter((a) => a.rarity === "Common" && a.isUnlocked).length,
      rareTotal: achievements.filter((a) => a.rarity === "Rare").length,
      rareUnlocked: achievements.filter((a) => a.rarity === "Rare" && a.isUnlocked).length,
      legendaryTotal: achievements.filter((a) => a.rarity === "Legendary").length,
      legendaryUnlocked: achievements.filter((a) => a.rarity === "Legendary" && a.isUnlocked)
        .length,
    },
    achievements,
    ...overrides,
  };
}

/**
 * Shared 10-chapter, 4-ending, 9-major/36-minor evidence, 18-tape, 3-fork Story fixture
 * used across Story DAG layout and StoryView UI suites.
 */
export function makeRichStoryFixture(overrides: StoryFixtureOverrides = {}): StoryFixture {
  const majorItems: StoryEvidenceItemDto[] = Array.from({ length: 9 }, (_, i) => ({
    variableId: `var_major_${i + 1}`,
    itemTpl: `tpl_major_${i + 1}`,
    name: `Major Evidence #${i + 1}`,
    tier: "Major",
    isTape: i === 0 || i === 1,
    chapterId: i < 3 ? "batya" : "falling-skies",
    chapterName: i < 3 ? "Batya" : "Falling Skies",
    sourceStepId: i < 3 ? "step-batya-1" : "step-falling-skies-1",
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
            makeStoryStep({
              stepId: "step-batya-1",
              order: 1,
              chapterId: "batya",
              traderId: TEST_TRADER_IDS.PRAPOR,
              traderName: "Prapor",
              map: { id: "woods", name: "Woods", source: "LocationId" },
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
            }),
            makeStoryStep({
              stepId: "step-batya-hidden",
              order: 2,
              chapterId: "batya",
              traderId: TEST_TRADER_IDS.MECHANIC,
              traderName: "Mechanic",
              map: null,
              isFinisher: true,
              isHidden: true,
              title: "Hidden Batya Epilogue Step",
            }),
          ]
        : [
            makeStoryStep({
              stepId: `step-${id}-1`,
              order: 1,
              chapterId: id,
              traderId: TEST_TRADER_IDS.THERAPIST,
              traderName: "Therapist",
              map: { id: "bigmap", name: "Customs", source: "LocationId" },
              isFinisher: true,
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
            }),
          ],
  }));

  return makeStoryFixture({
    storyIndex: {
      chapters,
      endings: [
        {
          endingId: "savior",
          systemName: "Savior",
          title: "Savior",
          subtitle: "Expose TerraGroup with Mr. Kerman",
          finaleStepId: "step-terminal-1",
          consequences: ["TerraGroup conspiracy leaked globally."],
          rewards: [{ type: "Experience", label: "250,000 XP", amount: 250000 }],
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
          traderId: TEST_TRADER_IDS.PRAPOR,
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
          traderId: TEST_TRADER_IDS.MECHANIC,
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
          traderId: TEST_TRADER_IDS.PRAPOR,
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
          traderId: TEST_TRADER_IDS.MECHANIC,
          traderName: "Mechanic",
          chapterId: "tour",
          chapterName: "Tour",
          stepId: "step-tour-1",
          stepTitle: "Visit Customs Factory Zone",
        },
      ],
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
      ...overrides.storyIndex,
    },
    storyStatus: {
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
      variables: { var_armored_case: 2 },
      completableItems: { "item-arrs-tape": "InInventory" },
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
      ...overrides.storyStatus,
    },
  });
}
