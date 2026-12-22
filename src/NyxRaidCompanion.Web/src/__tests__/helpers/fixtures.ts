import { type BuiltTaskIndex, buildTaskIndex } from "../../domain/taskIndex";
import type {
  CarriedLoadoutItemDto,
  HideoutAreaProgressDto,
  HideoutCraftRecipeDto,
  HideoutProgressResponseDto,
  PmcLoadoutSnapshotDto,
  RaidBoardMetaDto,
  RaidBoardMetaMapDto,
  RaidBoardMetaTraderDto,
  RaidBoardVersionsResponseDto,
  StoryChapterDto,
  StoryIndexResponseDto,
  StoryStatusResponseDto,
  StoryStepDto,
  TaskBranchDto,
  TaskConditionNodeDto,
  TaskStatusProfileDto,
  TaskStatusResponseDto,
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
