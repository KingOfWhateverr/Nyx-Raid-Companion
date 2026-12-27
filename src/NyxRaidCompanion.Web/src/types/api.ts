/**
 * TypeScript contracts matching the ASP.NET backend DTOs in
 * `src/NyxRaidCompanion.Core/Models/` and `src/NyxRaidCompanion.Server/Web/Endpoints/`.
 */

// ---------------------------------------------------------------------------
// Enums & Primitives
// ---------------------------------------------------------------------------

/** Serialized as string via JsonStringEnumConverter in C# (`MapSource`). */
export type MapSource =
  | "Unresolved"
  | "Resolved"
  | "Unknown"
  | "CatalogUnavailable"
  | "RuleBased"
  | "LocationId"
  | "ZoneId"
  | "Target"
  | "Alias"
  | "LocaleHint"
  | "ExitName"
  | "SiblingInference"
  | "MultipleMaps"
  | "ObjectiveSequenceInference";

/** Serialized as string via JsonStringEnumConverter in C# (`ObjectiveResolutionState`). */
export type ObjectiveResolutionState = "Unresolved" | "Resolved" | "Unknown";

/** Numeric EFT/SPT task status ids (`TaskStatus` enum in C#). */
export const TaskStatus = {
  Locked: 0,
  AvailableForStart: 1,
  Started: 2,
  AvailableForFinish: 3,
  Success: 4,
  Fail: 5,
  FailRestartable: 6,
  MarkedAsFailed: 7,
  Expired: 8,
  AvailableAfter: 9,
} as const;

export type TaskStatus = (typeof TaskStatus)[keyof typeof TaskStatus];

/** Numeric objective progress states (`ObjectiveProgressState` enum in C#). */
export const ObjectiveProgressState = {
  Complete: 0,
  InProgress: 1,
  Unknown: 2,
} as const;

export type ObjectiveProgressState =
  (typeof ObjectiveProgressState)[keyof typeof ObjectiveProgressState];

export interface MapRefDto {
  id: string | null;
  name: string | null;
  source: MapSource;
  ids?: string[] | null;
  names?: string[] | null;
}

export interface ApiErrorResponseDto {
  ok: false;
  error: string;
}

// ---------------------------------------------------------------------------
// Task Index Tree (/raidboard/api/index)
// ---------------------------------------------------------------------------

export interface TaskTreeIndexResponseDto {
  apiVersion: string;
  indexVersion: string;
  generatedAtUtc: string;
  buildDurationMs: number;
  stats: TaskTreeIndexStatsDto;
  traders: TaskTreeTraderDto[];
}

export interface TaskTreeIndexStatsDto {
  traderCount: number;
  taskCount: number;
  leafCount: number;
  unresolvedLeafCount: number;
}

export interface TaskTreeTraderDto {
  traderId: string;
  name: string | null;
  tasks: TaskBranchDto[];
}

export interface TaskBranchDto {
  taskId: string;
  taskName: string;
  title: string | null;
  traderId: string;
  minLevel: number | null;
  requiredSide: string;
  prerequisiteTaskIds: string[];
  startRequirements: TaskStartRequirementDto[];
  rewards: TaskRewardDto[];
  startingItems: TaskRewardDto[];
  failRewards: TaskRewardDto[];
  completionState: string;
  acceptDelaySecondsMin: number | null;
  acceptDelaySecondsMax: number | null;
  leadsTo: TaskLinkDtoV2[];
  unlockedBy: TaskLinkDtoV2[];
  linkedOtherTraderTasks: TaskLinkDtoV2[];
  objectives: TaskConditionNodeDto[];
  failConditions: TaskConditionNodeDto[];
  failRules: TaskFailRuleDto[];
  event?: TaskEventMetadataDto | null;
  isModded?: boolean;
  requiredKeys?: TaskKeyRequirementDto[] | null;
  description?: string | null;
  taskType?: string | null;
  chainId?: string | null;
  chainName?: string | null;
  storyImpacts?: StorySideTaskImpactDto[] | null;
  questPool?: TaskQuestPoolDto | null;
}

export interface TaskQuestPoolDto {
  poolId: string;
  traderId: string;
  loyaltyLevel: number;
  waveThreshold: number;
  poolTaskCount: number;
  isMember?: boolean;
}

export interface TaskKeyRequirementDto {
  templateId: string;
  label: string;
  mapId: string;
  room: string;
  optional?: boolean;
}

export interface OwnedKeyStatusDto {
  templateId: string;
  inPouchCount: number;
  inStashCount: number;
  carriedCount: number;
  remainingUses?: number | null;
  maxUses?: number | null;
  pouchRemainingUses?: number | null;
  carriedRemainingUses?: number | null;
  stashRemainingUses?: number | null;
  exhaustedCount?: number;
}

export interface TaskConditionNodeDto {
  objectiveId: string;
  conditionId: string;
  rootConditionId: string;
  taskId: string;
  map: MapRefDto | null;
  taskType: string | null;
  targetTaskId: string | null;
  conditionText: string | null;
  requiredCount: number | null;
  requiredItems: TaskItemRequirementDto[] | null;
  completionState: string;
  conditionIndex: number | null;
  parentId: string | null;
  visibilityConditionTargets: string[];
  children: TaskConditionNodeDto[];
  weaponAssembly?: TaskWeaponAssemblyRequirementDto | null;
  raidConstraints?: TaskRaidConstraintsDto | null;
  exitName?: string | null;
  killTargets?: string[] | null;
}

export interface TaskRaidConstraintsDto {
  daytimeFrom?: number | null;
  daytimeTo?: number | null;
  weaponTpls?: string[] | null;
  weaponLabels?: string[] | null;
  weaponCategoryLabel?: string | null;
  weaponModGroups?: string[][] | null;
  weaponModGroupLabels?: string[][] | null;
  weaponModExclusiveGroups?: string[][] | null;
  weaponModExclusiveGroupLabels?: string[][] | null;
  equipmentGroups?: string[][] | null;
  equipmentGroupLabels?: string[][] | null;
  equipmentExclusiveGroups?: string[][] | null;
  equipmentExclusiveGroupLabels?: string[][] | null;
  distance?: TaskNumericComparisonDto | null;
  bodyParts?: string[] | null;
  weaponCalibers?: string[] | null;
  healthEffects?: unknown[] | null;
  distanceMin?: TaskNumericComparisonDto | null;
  distanceMax?: TaskNumericComparisonDto | null;
  exitStatuses?: string[] | null;
  plantTimeSeconds?: number | null;
  oneSessionOnly?: boolean;
}

export interface TaskLinkDtoV2 {
  trigger: string;
  sourceTaskId: string;
  targetTaskId: string;
  targetTraderId: string | null;
  targetStatuses: number[] | null;
  availableAfterSeconds?: number | null;
  availableAfterSecondsMax?: number | null;
}

export interface TaskRewardDto {
  type: string;
  label: string | null;
  amount: number | null;
  sourceItemTpl?: string | null;
  stage?: string | null;
  targetTraderId?: string | null;
  standingDelta?: number | null;
  findInRaid?: boolean;
  targetTaskId?: string | null;
  standingValue?: number | null;
}

export interface TaskStartRequirementDto {
  kind: string;
  compareMethod?: string | null;
  value?: number | null;
  taskId?: string | null;
  traderId?: string | null;
  statuses?: number[] | null;
  availableAfterSecondsMin?: number | null;
  availableAfterSecondsMax?: number | null;
  targetId?: string | null;
  label?: string | null;
}

export interface TaskFailRuleDto {
  rootConditionId: string;
  rootConditionType: string | null;
  category: string;
  triggerKind: string;
  effectKind: string;
  effectScope: string;
  targetTaskId?: string | null;
  targetStatuses?: number[] | null;
  triggerConditionTypes?: string[] | null;
  targetIds?: string[] | null;
  killTargets?: string[] | null;
  killBotRoles?: string[] | null;
  exitStatuses?: string[] | null;
  locationIds?: string[] | null;
  zoneIds?: string[] | null;
  traderId?: string | null;
  compareMethod?: string | null;
  value?: number | null;
  oneSessionOnly?: boolean | null;
  isResetOnConditionFailed?: boolean | null;
  doNotResetIfCounterCompleted?: boolean | null;
  counterThreshold?: number | null;
}

export type TaskFailConditionRuleDto = TaskFailRuleDto;

export interface TaskEventMetadataDto {
  isOfferGate: boolean;
  gateTaskIds: string[];
  categories: string[];
}

export interface TaskNumericComparisonDto {
  compareMethod: string;
  value: number;
}

export interface TaskWeaponAssemblyRequirementDto {
  targetItemTpls: string[];
  containsItemTpls: string[];
  requiredCategoryIds: string[];
  targetItemLabels?: string[] | null;
  containsItemLabels?: string[] | null;
  requiredCategoryLabels?: string[] | null;
  durability: TaskNumericComparisonDto | null;
  ergonomics: TaskNumericComparisonDto | null;
  recoil: TaskNumericComparisonDto | null;
  magazineCapacity: TaskNumericComparisonDto | null;
  weight: TaskNumericComparisonDto | null;
  width: TaskNumericComparisonDto | null;
  height: TaskNumericComparisonDto | null;
  baseAccuracy: TaskNumericComparisonDto | null;
  effectiveDistance: TaskNumericComparisonDto | null;
  muzzleVelocity: TaskNumericComparisonDto | null;
  emptyTacticalSlot: TaskNumericComparisonDto | null;
}

export interface TaskItemRequirementDto {
  targetItemTpls: string[];
  targetItemLabels: string[] | null;
  quantity: number;
  foundInRaid: boolean;
  targetMatch: string;
  isTaskItem?: boolean | null;
  dogtagLevel?: number | null;
  minDurability?: number | null;
  maxDurability?: number | null;
  isEncoded?: boolean | null;
}

// ---------------------------------------------------------------------------
// Metadata (/raidboard/api/meta)
// ---------------------------------------------------------------------------

export interface TraderLoyaltyThresholdDto {
  loyaltyLevel: number;
  minLevel: number;
  minSalesSum: number;
  minStanding: number;
}

export interface RaidBoardMetaTraderDto {
  traderId: string;
  name: string;
  slug: string;
  order: number;
  avatarUrl?: string | null;
  loyaltyThresholds?: TraderLoyaltyThresholdDto[] | null;
}

export interface MapExfilRequirementDto {
  passageRequirement?: string | null;
  requiredItemTpl?: string | null;
  requiredItemLabel?: string | null;
  requiredItemCount?: number | null;
  requiredSlot?: string | null;
  requirementTip?: string | null;
}

export interface MapExfilDto {
  exitName: string;
  displayName: string;
  passageRequirement?: string | null;
  requiredItemTpl?: string | null;
  requiredItemLabel?: string | null;
  requiredItemCount?: number | null;
  requiredSlot?: string | null;
  requirementTip?: string | null;
  eligibleForPmc?: boolean | null;
  eligibleForScav?: boolean | null;
  requirements?: MapExfilRequirementDto[] | null;
  isTransit?: boolean;
  targetMapId?: string | null;
  targetMapName?: string | null;
}

export interface RaidBoardMetaMapDto {
  mapId: string;
  name: string;
  order: number;
  bannerUrl?: string | null;
  isSynthetic: boolean;
  exfils?: MapExfilDto[] | null;
}

export interface TraderOfferCostItemDto {
  templateId: string;
  label: string;
  count: number;
  isCurrency: boolean;
  dogtagMinLevel?: number | null;
  dogtagSide?: string | null;
}

export interface TraderItemOfferDto {
  isRotatingStock?: boolean;
  assortId: string;
  itemTpl: string;
  traderId: string;
  traderName: string;
  loyaltyLevel: number;
  isBarter: boolean;
  costs: TraderOfferCostItemDto[];
  requiredTaskId?: string | null;
  requiredTaskTitle?: string | null;
  requiredTaskIsEvent?: boolean;
  requiredTaskStage?: string | null;
  buyRestrictionMax?: number | null;
  roubleEquivalent?: number | null;
  bundleItemTpl?: string | null;
  bundleItemLabel?: string | null;
  isOutOfStock?: boolean;
  availableStock?: number | null;
}

export interface ItemHandbookEntryDto {
  icon: string | null;
  iconUrl: string | null;
  priceRub: number;
}

export interface MapBossSpawnDto {
  bossId: string;
  displayName: string;
  spawnChance: number;
  isNightOnly?: boolean;
  zone?: string | null;
}

export interface RaidBoardMetaDto {
  traderPurchasesAreFir?: boolean;
  tarkovTimeAcceleration?: number;
  serverTimeUtcMs?: number;
  mapBossSpawns?: Record<string, MapBossSpawnDto[]>;
  modVersion: string;
  indexVersion: string;
  indexState: IndexBuildStateSnapshotDto;
  collectorTaskId: string;
  localeCode?: string;
  pmcLevelCumulativeXp?: number[] | null;
  fleaMarketMinLevel?: number | null;
  traderPurchasesAreFoundInRaid?: boolean | null;
  traders: RaidBoardMetaTraderDto[];
  maps: RaidBoardMetaMapDto[];
  specialItemTpls: string[];
  traderOffers?: Record<string, TraderItemOfferDto[]> | null;
  itemHandbook?: Record<string, ItemHandbookEntryDto>;
  isFikaServer?: boolean;
  isRemoteClient?: boolean;
}

// ---------------------------------------------------------------------------
// Profiles (/raidboard/api/profiles & /raidboard/api/settings/profile)
// ---------------------------------------------------------------------------

export interface RaidBoardProfilesResponseDto {
  selectedProfileId: string;
  profiles: RaidBoardProfileSummaryDto[];
}

export interface RaidBoardProfileSummaryDto {
  profileId: string;
  nickname: string;
  side: string;
  level: number;
  isOnline?: boolean;
  fikaPresence?: string | null;
}

export interface SetProfileRequestDto {
  profileId: string;
}

export interface SetProfileResponseDto {
  ok: boolean;
  profile: TaskStatusProfileDto;
}

export interface PinnedTasksResponseDto {
  ok: boolean;
  profileId: string;
  initialized?: boolean;
  pinnedTaskIds: string[];
  pinnedHideoutTargets?: string[];
  pinnedCraftIds?: string[];
  pinnedCraftUnlockIds?: string[];
  pinnedItemTpls?: string[];
  pinnedAchievementIds?: string[];
  pinnedEndingId?: string | null;
}

// ---------------------------------------------------------------------------
// Unified Versions (/raidboard/api/versions)
// ---------------------------------------------------------------------------

export interface FikaSquadmateDto {
  profileId: string;
  nickname: string;
  isDead?: boolean;
  isTransiting?: boolean;
  isSpectator?: boolean;
}

export interface FikaRaidSquadDto {
  isHeadless?: boolean;
  matchStatus?: string | null;
  squadmates: FikaSquadmateDto[];
}

export interface SquadMemberNeededItemDto {
  templateId: string;
  label: string;
  remainingCount: number;
}

export interface SquadMemberObjectiveDto {
  conditionId: string;
  objectiveText: string;
  mapIds: string[];
  currentProgress: number;
  requiredCount: number;
  isComplete: boolean;
}

export interface SquadMemberTaskDto {
  taskId: string;
  title: string;
  traderId: string;
  status: TaskStatus;
  mapIds: string[];
  remainingObjectives: SquadMemberObjectiveDto[];
  requiredKeyTpls: string[];
  neededFirItems: SquadMemberNeededItemDto[];
  requiredKeys?: TaskKeyRequirementDto[] | null;
}

export interface SquadMemberProgressDto {
  profileId: string;
  nickname: string;
  side: string;
  level: number;
  fikaPresence?: string | null;
  inRaidLocation?: string | null;
  isDead?: boolean;
  isTransiting?: boolean;
  isSpectator?: boolean;
  activeTasks: SquadMemberTaskDto[];
  ownedKeys: OwnedKeyStatusDto[];
}

export interface SquadProgressResponseDto {
  apiVersion: string;
  squadVersion: string;
  generatedAtUtc: string;
  members: SquadMemberProgressDto[];
}

export interface RaidBoardVersionsResponseDto {
  inRaid?: boolean;
  inRaidLocation?: string | null;
  inRaidCharacter?: string | null;
  fikaRaid?: FikaRaidSquadDto | null;
  squadVersion?: string | null;
  apiVersion: string;
  indexVersion: string;
  profileId: string;
  statusVersion: string;
  itemsVersion: string;
  hideoutVersion: string;
  skillsVersion: string;
  achievementsVersion: string;
  settingsVersion?: string;
  storyIndexVersion?: string | null;
  storyStatusVersion?: string | null;
}

// ---------------------------------------------------------------------------
// Task Status (/raidboard/api/status)
// ---------------------------------------------------------------------------

export interface PrestigeConditionProgressDto {
  id: string;
  label: string;
  current: number;
  required: number;
  isMet: boolean;
}

export interface PrestigeRewardDto {
  type: string;
  label: string;
  amount?: number | null;
}

export interface PrestigeTierSummaryDto {
  level: number;
  id: string;
  title: string;
  iconUrl: string | null;
  conditionCount: number;
  rewards?: PrestigeRewardDto[] | null;
}

export interface PrestigeTierDto {
  level: number;
  id: string;
  name: string;
  iconUrl: string | null;
  conditions: PrestigeConditionProgressDto[];
  metCount: number;
  totalCount: number;
  rewards?: PrestigeRewardDto[] | null;
}

export interface ProfilePrestigeSummaryDto {
  currentLevel: number;
  currentIconUrl: string | null;
  nextTier: PrestigeTierDto | null;
  maxLevel: number;
  allTiers?: PrestigeTierSummaryDto[] | null;
}

export interface TaskStatusProfileDto {
  prestigeLevel?: number;
  prestige?: ProfilePrestigeSummaryDto | null;
  profileId: string;
  nickname: string;
  side: string;
  level: number;
  experience?: number;
  leagueRank?: number | null;
  leagueMaxRank?: number | null;
  leagueRankName?: string | null;
  unlockedLocations?: string[] | null;
}

export interface TaskStatusStatsDto {
  taskCount: number;
  objectiveCount: number;
  completeObjectiveCount: number;
  inProgressObjectiveCount: number;
  unknownObjectiveCount: number;
}

export interface TaskStatusTraderInfoDto {
  traderId: string;
  loyaltyLevel: number;
  salesSum: number;
  standing: number;
  nextResupply: number;
  unlocked: boolean;
  disabled: boolean;
}

export interface TaskStatusObjectiveProgressDto {
  current: number;
  required: number;
  percent: number;
}

export interface TaskStatusObjectiveQuantityDto {
  current: number;
  required: number;
}

export interface TaskStatusObjectiveDto {
  objectiveId: string;
  conditionId: string;
  state: ObjectiveProgressState;
  progress: TaskStatusObjectiveProgressDto | null;
  quantity: TaskStatusObjectiveQuantityDto | null;
}

export interface TaskStatusTaskDto {
  taskId: string;
  status: TaskStatus;
  completedConditionIds: string[];
  objectives: TaskStatusObjectiveDto[];
  availableAfterUnlockUnix?: number | null;
}

export interface RepeatableTaskObjectiveDto {
  objectiveId: string;
  conditionId: string;
  conditionType: string | null;
  text: string;
  map: MapRefDto | null;
  requiredCount: number;
  currentCount: number;
  state: ObjectiveProgressState;
  requiredItems?: TaskItemRequirementDto[] | null;
  raidConstraints?: TaskRaidConstraintsDto | null;
}

export interface RepeatableTaskDto {
  taskId: string;
  category: string;
  traderId: string;
  traderName: string;
  title: string;
  status: TaskStatus;
  endTimeUnix: number | null;
  xpReward: number;
  rewards: TaskRewardDto[];
  objectives: RepeatableTaskObjectiveDto[];
}

export interface TaskStatusUnchangedResponseDto {
  apiVersion: string;
  indexVersion: string;
  statusVersion: string;
  generatedAtUtc: string;
  unchanged: boolean;
  profile: TaskStatusProfileDto;
}

export interface TaskStatusResponseDto {
  apiVersion: string;
  indexVersion: string;
  statusVersion: string;
  generatedAtUtc: string;
  stats: TaskStatusStatsDto;
  profile: TaskStatusProfileDto;
  traders: TaskStatusTraderInfoDto[];
  tasks: TaskStatusTaskDto[];
  repeatableTasks?: RepeatableTaskDto[] | null;
}

export type TaskStatusApiResponse = TaskStatusResponseDto | TaskStatusUnchangedResponseDto;

// ---------------------------------------------------------------------------
// Required Items Inventory (/raidboard/api/items)
// ---------------------------------------------------------------------------

export interface RequiredItemInventoryStackDto {
  templateId: string;
  count: number;
  foundInRaid: boolean;
  dogtagLevel?: number | null;
  dogtagSide?: string | null;
  durabilityPercent?: number | null;
  isEncoded?: boolean | null;
  equippedCount?: number | null;
  carriedCount?: number;
}

export interface RequiredItemInventoryUnchangedResponseDto {
  apiVersion: string;
  indexVersion: string;
  itemsVersion: string;
  generatedAtUtc: string;
  unchanged: boolean;
  profile: TaskStatusProfileDto;
  trackedTemplateCount: number;
}

export interface RequiredItemCategoryCountDto {
  total: number;
  fir: number;
}

export interface LoadoutItemRefDto {
  templateId: string;
  label: string;
  slotId?: string | null;
}

export interface EquippedWeaponSnapshotDto {
  slotId: string;
  templateId: string;
  label: string;
  attachedMods: LoadoutItemRefDto[];
}

export interface CarriedLoadoutItemDto {
  templateId: string;
  label: string;
  count: number;
  firCount: number;
  inSecuredContainerCount: number;
  inSpecialSlotCount?: number;
}

export interface TaskInventoryItemDto {
  itemId: string;
  templateId: string;
  label: string;
}

export interface PmcLoadoutSnapshotDto {
  equippedWeapons: EquippedWeaponSnapshotDto[];
  equippedGear: LoadoutItemRefDto[];
  carriedItems: CarriedLoadoutItemDto[];
  taskRaidItems: TaskInventoryItemDto[];
  taskStashItems: TaskInventoryItemDto[];
}

export interface CashBalancesDto {
  rub: number;
  usd: number;
  eur: number;
}

export interface ScavInventoryItemDto {
  templateId: string;
  count: number;
  label?: string | null;
}

export interface StashWeaponDurabilityDto {
  templateId: string;
  durability: number;
  maxDurability: number;
}

export interface RequiredItemInventoryResponseDto {
  scavItems?: ScavInventoryItemDto[];
  categoryMatchedItemNames?: Record<string, string[]>;
  stashWeaponDurabilities?: StashWeaponDurabilityDto[];
  apiVersion: string;
  indexVersion: string;
  itemsVersion: string;
  generatedAtUtc: string;
  profile: TaskStatusProfileDto;
  trackedTemplateCount: number;
  items: RequiredItemInventoryStackDto[];
  categoryCounts?: Record<string, RequiredItemCategoryCountDto> | null;
  loadout?: PmcLoadoutSnapshotDto | null;
  ownedKeys?: OwnedKeyStatusDto[] | null;
  cashBalances?: CashBalancesDto | null;
}

export type RequiredItemInventoryApiResponse =
  | RequiredItemInventoryResponseDto
  | RequiredItemInventoryUnchangedResponseDto;

// ---------------------------------------------------------------------------
// Hideout Progress (/raidboard/api/hideout)
// ---------------------------------------------------------------------------

export type HideoutFirPolicy = "all_fir" | "mixed" | "non_fir";

export interface HideoutRequirementDto {
  kind: string;
  display: string;
  required: number | null;
  current: number | null;
  isMet: boolean;
  requiresFoundInRaid: boolean;
  templateId?: string | null;
  areaType?: number | null;
}

export interface HideoutNextStageDto {
  level: number;
  description: string;
  requirements: HideoutRequirementDto[];
  constructionTimeSeconds?: number | null;
}

export interface HideoutAreaProgressDto {
  type: number;
  name: string;
  currentLevel: number;
  maxLevel: number;
  progress01: number;
  isConstructing: boolean;
  currentStageDescription: string;
  nextStage: HideoutNextStageDto | null;
  upcomingStages: HideoutNextStageDto[];
  completeTimeUnix?: number | null;
  canUpgradeNow?: boolean;
}

export interface HideoutCraftIngredientDto {
  templateId: string;
  label: string;
  count: number;
  isTool: boolean;
  requiresFoundInRaid: boolean;
  inStashCount: number;
  inActiveCraftCount?: number;
}

export interface HideoutCraftRecipeDto {
  recipeId: string;
  areaType: number;
  areaName: string;
  requiredAreaLevel: number;
  endProductTpl: string;
  endProductLabel: string;
  count: number;
  productionTimeSeconds: number;
  requiredTaskIds: string[];
  ingredients: HideoutCraftIngredientDto[];
  isLocked?: boolean;
  isUnlocked?: boolean;
}

export interface HideoutActiveCraftDto {
  recipeId: string;
  areaType?: number | null;
  areaName: string;
  endProductTpl?: string | null;
  productLabel: string;
  count: number;
  startTimestampUnix?: number | null;
  productionTimeSeconds: number;
  completeTimeUnix?: number | null;
  isReadyToCollect: boolean;
  isContinuous: boolean;
  isScavCase: boolean;
  isCultistCircle: boolean;
  isPaused?: boolean;
  remainingSeconds?: number | null;
}

export interface HideoutProgressUnchangedResponseDto {
  apiVersion: string;
  hideoutVersion: string;
  generatedAtUtc: string;
  unchanged: boolean;
  profile: TaskStatusProfileDto;
}

export interface HideoutGeneratorStatusDto {
  level: number;
  isActive: boolean;
  fuelSlotsFilled: number;
  fuelSlotsTotal: number;
  fuelRemainingPercent?: number | null;
  fuelRemainingSeconds?: number | null;
}

export interface HideoutProgressResponseDto {
  apiVersion: string;
  hideoutVersion: string;
  generatedAtUtc: string;
  profile: TaskStatusProfileDto;
  areas: HideoutAreaProgressDto[];
  hideoutFirPolicy?: HideoutFirPolicy | string | null;
  craftRecipes?: HideoutCraftRecipeDto[] | null;
  activeCrafts?: HideoutActiveCraftDto[] | null;
  generator?: HideoutGeneratorStatusDto | null;
}

export type HideoutProgressApiResponse =
  | HideoutProgressResponseDto
  | HideoutProgressUnchangedResponseDto;

// ---------------------------------------------------------------------------
// Skill Progress (/raidboard/api/skills)
// ---------------------------------------------------------------------------

export interface SkillProgressTaskRequirementDto {
  taskId: string;
  taskTitle: string;
  traderName: string;
  objectiveId: string;
  requiredLevel: number;
  requiredTotalXp: number;
  conditionSection: string;
}

export interface SkillProgressGroupDto {
  skillId: string;
  skillName: string;
  currentXp: number;
  currentLevel: number;
  currentLevelStartXp: number;
  nextLevelXp: number;
  isElite: boolean;
  requirements: SkillProgressTaskRequirementDto[];
}

export interface SkillProgressUnchangedResponseDto {
  apiVersion: string;
  indexVersion: string;
  skillsVersion: string;
  generatedAtUtc: string;
  unchanged: boolean;
  profile: TaskStatusProfileDto;
}

export interface SkillProgressResponseDto {
  apiVersion: string;
  indexVersion: string;
  skillsVersion: string;
  generatedAtUtc: string;
  profile: TaskStatusProfileDto;
  groups: SkillProgressGroupDto[];
}

export type SkillProgressApiResponse = SkillProgressResponseDto | SkillProgressUnchangedResponseDto;

// ---------------------------------------------------------------------------
// Achievements Progress (/raidboard/api/achievements)
// ---------------------------------------------------------------------------

export interface AchievementConditionProgressDto {
  conditionId: string;
  conditionType: string;
  text: string;
  current: number;
  target: number;
  isComplete: boolean;
  mapId?: string | null;
  mapName?: string | null;
}

export interface AchievementEntryDto {
  achievementId: string;
  name: string;
  description: string;
  rarity: string;
  side: string;
  hidden: boolean;
  isCustom: boolean;
  index: number;
  imageUrl: string | null;
  isUnlocked: boolean;
  unlockedAtUnix: number | null;
  progressPercent: number;
  showConditions: boolean;
  showProgress: boolean;
  progressBarEnabled: boolean;
  conditions: AchievementConditionProgressDto[];
  rewards: TaskRewardDto[];
  isUnobtainable?: boolean;
}

export interface AchievementProgressSummaryDto {
  total: number;
  unlocked: number;
  commonTotal: number;
  commonUnlocked: number;
  rareTotal: number;
  rareUnlocked: number;
  legendaryTotal: number;
  legendaryUnlocked: number;
}

export interface AchievementProgressUnchangedResponseDto {
  apiVersion: string;
  achievementsVersion: string;
  generatedAtUtc: string;
  unchanged: true;
  profile: TaskStatusProfileDto;
}

export interface AchievementProgressResponseDto {
  apiVersion: string;
  achievementsVersion: string;
  generatedAtUtc: string;
  profile: TaskStatusProfileDto;
  summary: AchievementProgressSummaryDto;
  achievements: AchievementEntryDto[];
}

export type AchievementProgressApiResponse =
  | AchievementProgressResponseDto
  | AchievementProgressUnchangedResponseDto;

// ---------------------------------------------------------------------------
// Settings & Admin (/raidboard/api/settings/* & /raidboard/api/admin/*)
// ---------------------------------------------------------------------------

export type EventVisibilityMode = "auto" | "show" | "hide";

export interface TaskVisibilityEffectiveDto {
  christmas: boolean;
  halloween: boolean;
  mortarStrikes: boolean;
  otherEvents: boolean;
  arena: boolean;
}

export interface TaskVisibilitySptStateDto {
  automaticDetectionEnabled: boolean;
  christmasActive: boolean;
  halloweenActive: boolean;
  showNonSeasonalEventTasks: boolean;
}

export interface TaskVisibilitySettingsDto {
  christmasMode?: EventVisibilityMode;
  halloweenMode?: EventVisibilityMode;
  mortarStrikesMode?: EventVisibilityMode;
  otherEventsMode?: EventVisibilityMode;
  showArenaTasks: boolean;
  effective?: TaskVisibilityEffectiveDto;
  sptState?: TaskVisibilitySptStateDto;
}

export interface UpdateTaskVisibilityRequestDto {
  christmasMode?: EventVisibilityMode;
  halloweenMode?: EventVisibilityMode;
  mortarStrikesMode?: EventVisibilityMode;
  otherEventsMode?: EventVisibilityMode;
  showArenaTasks?: boolean;
}

export interface TaskVisibilityUpdateResponseDto {
  ok: boolean;
  kicked: boolean;
  /** Legacy wrapper kept optional for backward compatibility; server emits flat top-level fields. */
  settings?: TaskVisibilitySettingsDto;
  christmasMode?: EventVisibilityMode;
  halloweenMode?: EventVisibilityMode;
  mortarStrikesMode?: EventVisibilityMode;
  otherEventsMode?: EventVisibilityMode;
  showArenaTasks?: boolean;
  effective?: TaskVisibilityEffectiveDto;
  sptState?: TaskVisibilitySptStateDto;
}

export interface LocaleLanguageDto {
  code: string;
  name: string;
}

export interface LocaleSettingsResponseDto {
  ok: boolean;
  currentLocaleCode: string;
  availableLocaleCodes: string[];
  enabledLocaleCodes: string[];
  languages?: LocaleLanguageDto[];
}

export interface SetLocaleRequestDto {
  localeCode: string;
}

export interface SetLocaleResponseDto {
  ok: boolean;
  localeCode: string;
  kicked?: boolean;
}

export interface TaskNotesResponseDto {
  ok: boolean;
  profileId: string;
  initialized?: boolean;
  notes: Record<string, string>;
}

export type IndexBuildState = "NotStarted" | "Building" | "Ready" | "Failed" | "Error" | string;

export interface IndexBuildStateSnapshotDto {
  state: IndexBuildState;
  startedUtc: string | null;
  completedUtc: string | null;
  lastError: string | null;
}

export interface RebuildStatusResponseDto {
  ok: boolean;
  state: IndexBuildStateSnapshotDto;
}

export interface ManualRebuildResponseDto {
  ok: boolean;
  started: boolean;
  state: IndexBuildStateSnapshotDto;
}

// ---------------------------------------------------------------------------
// Storyline (/raidboard/api/story/index & /raidboard/api/story/status)
// ---------------------------------------------------------------------------

export type StoryFailTriggerKind =
  | "QuestCompleted"
  | "QuestFailed"
  | "VariableChoice"
  | "RaidExitFail"
  | "KillForbiddenTarget"
  | "SideTaskConflict"
  | "LightkeeperTrust"
  | "Other";

export type StoryFailTriggerSeverity =
  | "EndingLockout"
  | "EvidenceLoss"
  | "BranchCancel"
  | "Penalty"
  | "ResetAttempt";

export type StoryNoteStage = "Started" | "Success" | "Fail" | "Condition";

export type StoryEvidenceTier = "Major" | "Minor";

export type StoryAdvisorySeverity = "Critical" | "Warning" | "Tip";

export type StoryAdvisoryCategory =
  | "TapeOrder"
  | "InventorySpace"
  | "SideTaskLockout"
  | "NoDeathStreak"
  | "NoScavKill"
  | "PointOfNoReturn"
  | "PrematureLoot"
  | "TerminalReset";

export type StoryCompletableItemState = "Missing" | "InInventory" | "Completed";

export type StoryEvidenceLiveState =
  | "Missing"
  | "NeedsInteract"
  | "ReadyToDeliver"
  | "Delivered"
  | "Lost";

export type StoryTapeLiveState = "Missing" | "InInventory" | "Listened" | "Delivered";

export type StoryEndingLiveState =
  | "Achieved"
  | "ActiveRoute"
  | "Achievable"
  | "AtRisk"
  | "LockedOut";

export type StoryArmoredCaseChoice = "Undecided" | "GaveToPrapor" | "KeptForSelf";

export interface StoryIndexResponseDto {
  apiVersion: string;
  storyIndexVersion: string;
  locale: string;
  generatedAtUtc: string;
  chapters: StoryChapterDto[];
  endings: StoryEndingDto[];
  evidenceCatalog: StoryEvidenceCatalogDto;
  tapes: StoryTapeDto[];
  decisionForks: StoryDecisionForkDto[];
  sideTaskImpacts: StorySideTaskImpactDto[];
  traderUnlocks: StoryTraderUnlockDto[];
  locationUnlocks: StoryLocationUnlockDto[];
  advisories: StoryFieldAdvisoryDto[];
}

export interface StoryChapterDto {
  chapterId: string;
  order: number;
  name: string;
  description: string | null;
  noteCount: number;
  failPointCount: number;
  majorEvidenceIds: string[];
  steps: StoryStepDto[];
  imageUrl?: string | null;
}

export interface StoryStepDto {
  stepId: string;
  order: number;
  chapterId: string;
  traderId: string;
  traderName: string;
  map: MapRefDto | null;
  isFinisher: boolean;
  isHidden: boolean;
  isOptional: boolean;
  title: string;
  objectives: StoryObjectiveDto[];
  startRequirements: TaskStartRequirementDto[];
  failTriggers: StoryFailTriggerDto[];
  notes: StoryNoteDto[];
  decisionForkId: string | null;
  advisoryIds: string[];
}

export interface StoryObjectiveDto {
  conditionId: string;
  conditionType: string;
  text: string;
  hintText: string | null;
  targetId: string | null;
  targetName: string | null;
  requiredCount: number | null;
  isCompletableItem: boolean;
  isTape: boolean;
  variableGroupId: string | null;
  noteId: string | null;
  parentId: string | null;
  map: MapRefDto | null;
  requiredItems?: TaskItemRequirementDto[] | null;
  compareMethod?: string | null;
  showCounter?: boolean;
  isOptional?: boolean;
  requiredStatuses?: number[] | null;
  visibilityConditionIds?: string[] | null;
}

export interface StoryFailTriggerDto {
  conditionId: string;
  triggerKind: StoryFailTriggerKind;
  severity: StoryFailTriggerSeverity;
  sourceStepId: string;
  targetId: string | null;
  targetLabel: string | null;
  summary: string;
  affectedEndingIds: string[];
  affectedEvidenceIds: string[];
}

export interface StoryNoteDto {
  noteId: string;
  stage: StoryNoteStage;
  conditionId: string | null;
  text: string;
}

export interface StoryEndingDto {
  endingId: string;
  systemName: string;
  title: string;
  subtitle: string;
  finaleStepId: string;
  consequences: string[];
  rewards: TaskRewardDto[];
}

export interface StoryEvidenceCatalogDto {
  majorGroupId: string;
  majorRequiredCount: number;
  minorGroupId: string;
  majorItems: StoryEvidenceItemDto[];
  minorItems: StoryEvidenceItemDto[];
}

export interface StoryEvidenceItemDto {
  variableId: string;
  itemTpl: string;
  name: string;
  tier: StoryEvidenceTier;
  isTape: boolean;
  chapterId: string | null;
  chapterName: string | null;
  sourceStepId: string | null;
  missableWarning: string | null;
}

export interface StoryTapeDto {
  tapeId: string;
  name: string;
  chapterId: string | null;
  chapterName: string | null;
  stepIds: string[];
  isKermanEvidence: boolean;
  evidenceTier: StoryEvidenceTier | null;
  hazardSeverity: "Critical" | "Warning" | null;
  hazardNote: string | null;
  subtitles: StoryTapeSubtitleDto[];
}

export interface StoryTapeSubtitleDto {
  id: string;
  start: number;
  end: number;
  text: string;
}

export interface StoryDecisionForkDto {
  forkId: string;
  chapterId: string;
  stepId: string | null;
  traderId: string;
  traderName: string;
  title: string;
  isPointOfNoReturn: boolean;
  options: StoryDecisionOptionDto[];
}

export interface StoryDecisionOptionDto {
  optionId: string;
  label: string;
  confirmationText: string | null;
  variableId: string | null;
  variableValue: number | null;
  outcomeSummary: string;
  leadsToEndingIds: string[];
  locksOutEndingIds: string[];
}

export interface StorySideTaskImpactDto {
  sideTaskId: string;
  sideTaskTitle: string;
  impactKind: "FailsStoryStep" | "RequiredForStory" | "UnlocksStoryLocation";
  severity: "Critical" | "Warning" | "Info";
  chapterId: string;
  chapterName: string;
  affectedStepId: string | null;
  affectedEndingIds: string[];
  summary: string;
}

export interface StoryTraderUnlockDto {
  traderId: string;
  traderName: string;
  chapterId: string;
  chapterName: string;
  stepId: string;
  stepTitle: string;
}

export interface StoryLocationUnlockDto {
  mapId: string;
  mapName: string;
  sourceKind: "StoryStep" | "SideTask";
  chapterId: string | null;
  sourceId: string;
  sourceTitle: string;
}

export interface StoryFieldAdvisoryDto {
  advisoryId: string;
  chapterId: string | null;
  stepIds: string[];
  mapId: string | null;
  severity: StoryAdvisorySeverity;
  category: StoryAdvisoryCategory;
  title: string;
  message: string;
}

export interface StoryChapterLiveStatusDto {
  chapterId: string;
  status: number;
  completedSteps: number;
  activeSteps: number;
  failedSteps: number;
  totalSteps: number;
}

export interface StoryStepLiveStatusDto {
  stepId: string;
  status: number;
  completedConditionIds: string[];
  conditionProgress: Record<string, { current: number; target: number }>;
}

export interface StoryEndingLiveStatusDto {
  endingId: string;
  systemName: string;
  state: StoryEndingLiveState;
  reasons: string[];
  estimatedRoubleCost: number | null;
  majorEvidenceMargin: number | null;
}

export interface StoryActiveHazardDto {
  hazardId: string;
  severity: StoryAdvisorySeverity;
  category: string;
  chapterId: string | null;
  chapterName: string | null;
  stepId: string | null;
  mapId: string | null;
  relatedSideTaskId: string | null;
  title: string;
  message: string;
}

export interface StoryStatusResponseDto {
  apiVersion: string;
  storyIndexVersion: string;
  storyStatusVersion: string;
  profileId: string;
  unchanged: boolean;
  chapters: StoryChapterLiveStatusDto[];
  stepStatuses: Record<string, StoryStepLiveStatusDto>;
  variables: Record<string, number>;
  completableItems: Record<string, StoryCompletableItemState>;
  unlockedNoteIds: string[];
  unlockedLocations: string[];
  endingStates: StoryEndingLiveStatusDto[];
  evidenceStates: Record<string, StoryEvidenceLiveState>;
  tapeStates: Record<string, StoryTapeLiveState>;
  activeHazards: StoryActiveHazardDto[];
  majorEvidenceDelivered: number;
  majorEvidenceLost: number;
  majorEvidenceRequired: number;
  minorEvidenceDelivered: number;
  armoredCaseChoice: StoryArmoredCaseChoice;
  intelCenterLevel: number;
  fenceStanding: number;
  btrStanding: number;
}

export interface StoryStatusUnchangedResponseDto {
  apiVersion: string;
  storyIndexVersion: string;
  storyStatusVersion: string;
  profileId: string;
  unchanged: true;
}

export type StoryStatusApiResponse = StoryStatusResponseDto | StoryStatusUnchangedResponseDto;
