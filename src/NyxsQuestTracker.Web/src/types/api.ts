/**
 * TypeScript contracts matching the ASP.NET backend DTOs in
 * `src/NyxsQuestTracker.Core/Models/` and `src/NyxsQuestTracker.Server/Web/Endpoints/`.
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

/** Numeric EFT/SPT quest status ids (`QuestStatus` enum in C#). */
export const QuestStatus = {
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

export type QuestStatus = (typeof QuestStatus)[keyof typeof QuestStatus];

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
// Quest Index Tree (/questboard/api/index)
// ---------------------------------------------------------------------------

export interface QuestTreeIndexResponseDto {
  apiVersion: string;
  indexVersion: string;
  generatedAtUtc: string;
  buildDurationMs: number;
  stats: QuestTreeIndexStatsDto;
  traders: QuestTreeTraderDto[];
}

export interface QuestTreeIndexStatsDto {
  traderCount: number;
  questCount: number;
  leafCount: number;
  unresolvedLeafCount: number;
}

export interface QuestTreeTraderDto {
  traderId: string;
  name: string | null;
  quests: QuestBranchDto[];
}

export interface QuestBranchDto {
  questId: string;
  questName: string;
  title: string | null;
  traderId: string;
  minLevel: number | null;
  requiredSide: string;
  prerequisiteQuestIds: string[];
  startRequirements: QuestStartRequirementDto[];
  rewards: QuestRewardDto[];
  startingItems: QuestRewardDto[];
  failRewards: QuestRewardDto[];
  completionState: string;
  acceptDelaySecondsMin: number | null;
  acceptDelaySecondsMax: number | null;
  leadsTo: QuestLinkDtoV2[];
  unlockedBy: QuestLinkDtoV2[];
  linkedOtherTraderQuests: QuestLinkDtoV2[];
  objectives: QuestConditionNodeDto[];
  failConditions: QuestConditionNodeDto[];
  failRules: QuestFailRuleDto[];
  event?: QuestEventMetadataDto | null;
  isModded?: boolean;
  requiredKeys?: QuestKeyRequirementDto[] | null;
}

export interface QuestKeyRequirementDto {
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
}

export interface QuestConditionNodeDto {
  objectiveId: string;
  conditionId: string;
  rootConditionId: string;
  questId: string;
  map: MapRefDto | null;
  questType: string | null;
  targetQuestId: string | null;
  conditionText: string | null;
  requiredCount: number | null;
  requiredItems: QuestItemRequirementDto[] | null;
  completionState: string;
  conditionIndex: number | null;
  parentId: string | null;
  visibilityConditionTargets: string[];
  children: QuestConditionNodeDto[];
  weaponAssembly?: QuestWeaponAssemblyRequirementDto | null;
  raidConstraints?: QuestRaidConstraintsDto | null;
  exitName?: string | null;
}

export interface QuestRaidConstraintsDto {
  daytimeFrom?: number | null;
  daytimeTo?: number | null;
  weaponTpls?: string[] | null;
  weaponLabels?: string[] | null;
  weaponModGroups?: string[][] | null;
  weaponModGroupLabels?: string[][] | null;
  weaponModExclusiveGroups?: string[][] | null;
  weaponModExclusiveGroupLabels?: string[][] | null;
  equipmentGroups?: string[][] | null;
  equipmentGroupLabels?: string[][] | null;
  equipmentExclusiveGroups?: string[][] | null;
  equipmentExclusiveGroupLabels?: string[][] | null;
  distance?: QuestNumericComparisonDto | null;
}

export interface QuestLinkDtoV2 {
  trigger: string;
  sourceQuestId: string;
  targetQuestId: string;
  targetTraderId: string | null;
  targetStatuses: number[] | null;
  availableAfterSeconds?: number | null;
}

export interface QuestRewardDto {
  type: string;
  label: string | null;
  amount: number | null;
  sourceItemTpl?: string | null;
  stage?: string | null;
  targetTraderId?: string | null;
  standingDelta?: number | null;
}

export interface QuestStartRequirementDto {
  kind: string;
  compareMethod?: string | null;
  value?: number | null;
  questId?: string | null;
  traderId?: string | null;
  statuses?: number[] | null;
  availableAfterSecondsMin?: number | null;
  availableAfterSecondsMax?: number | null;
}

export interface QuestFailRuleDto {
  rootConditionId: string;
  rootConditionType: string | null;
  category: string;
  triggerKind: string;
  effectKind: string;
  effectScope: string;
  targetQuestId?: string | null;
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
}

export interface QuestEventMetadataDto {
  isOfferGate: boolean;
  gateQuestIds: string[];
  categories: string[];
}

export interface QuestNumericComparisonDto {
  compareMethod: string;
  value: number;
}

export interface QuestWeaponAssemblyRequirementDto {
  targetItemTpls: string[];
  containsItemTpls: string[];
  requiredCategoryIds: string[];
  targetItemLabels?: string[] | null;
  containsItemLabels?: string[] | null;
  requiredCategoryLabels?: string[] | null;
  durability: QuestNumericComparisonDto | null;
  ergonomics: QuestNumericComparisonDto | null;
  recoil: QuestNumericComparisonDto | null;
  magazineCapacity: QuestNumericComparisonDto | null;
  weight: QuestNumericComparisonDto | null;
  width: QuestNumericComparisonDto | null;
  height: QuestNumericComparisonDto | null;
  baseAccuracy: QuestNumericComparisonDto | null;
  effectiveDistance: QuestNumericComparisonDto | null;
  muzzleVelocity: QuestNumericComparisonDto | null;
  emptyTacticalSlot: QuestNumericComparisonDto | null;
}

export interface QuestItemRequirementDto {
  targetItemTpls: string[];
  targetItemLabels: string[] | null;
  quantity: number;
  foundInRaid: boolean;
  targetMatch: string;
  isQuestItem?: boolean | null;
  dogtagLevel?: number | null;
  minDurability?: number | null;
  maxDurability?: number | null;
  isEncoded?: boolean | null;
}

// ---------------------------------------------------------------------------
// Metadata (/questboard/api/meta)
// ---------------------------------------------------------------------------

export interface TraderLoyaltyThresholdDto {
  loyaltyLevel: number;
  minLevel: number;
  minSalesSum: number;
  minStanding: number;
}

export interface QuestBoardMetaTraderDto {
  traderId: string;
  name: string;
  slug: string;
  order: number;
  avatarUrl?: string | null;
  loyaltyThresholds?: TraderLoyaltyThresholdDto[] | null;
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
}

export interface QuestBoardMetaMapDto {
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
  assortId: string;
  itemTpl: string;
  traderId: string;
  traderName: string;
  loyaltyLevel: number;
  isBarter: boolean;
  costs: TraderOfferCostItemDto[];
  requiredQuestId?: string | null;
  requiredQuestStage?: string | null;
  buyRestrictionMax?: number | null;
}

export interface QuestBoardMetaDto {
  modVersion: string;
  indexVersion: string;
  indexState: IndexBuildStateSnapshotDto;
  collectorQuestId: string;
  localeCode?: string;
  pmcLevelCumulativeXp?: number[] | null;
  traders: QuestBoardMetaTraderDto[];
  maps: QuestBoardMetaMapDto[];
  specialItemTpls: string[];
  traderOffers?: Record<string, TraderItemOfferDto[]> | null;
}

// ---------------------------------------------------------------------------
// Profiles (/questboard/api/profiles & /questboard/api/settings/profile)
// ---------------------------------------------------------------------------

export interface QuestBoardProfilesResponseDto {
  selectedProfileId: string;
  profiles: QuestBoardProfileSummaryDto[];
}

export interface QuestBoardProfileSummaryDto {
  profileId: string;
  nickname: string;
  side: string;
  level: number;
}

export interface SetProfileRequestDto {
  profileId: string;
}

export interface SetProfileResponseDto {
  ok: boolean;
  profile: QuestStatusProfileDto;
}

export interface PinnedQuestsResponseDto {
  ok: boolean;
  profileId: string;
  pinnedQuestIds: string[];
  pinnedHideoutTargets?: string[];
  pinnedCraftIds?: string[];
}

// ---------------------------------------------------------------------------
// Quest Status (/questboard/api/status & /questboard/api/status/version)
// ---------------------------------------------------------------------------

export interface QuestStatusProfileDto {
  profileId: string;
  nickname: string;
  side: string;
  level: number;
  experience?: number;
}

export interface QuestStatusStatsDto {
  questCount: number;
  objectiveCount: number;
  completeObjectiveCount: number;
  inProgressObjectiveCount: number;
  unknownObjectiveCount: number;
}

export interface QuestStatusTraderInfoDto {
  traderId: string;
  loyaltyLevel: number;
  salesSum: number;
  standing: number;
  nextResupply: number;
  unlocked: boolean;
  disabled: boolean;
}

export interface QuestStatusObjectiveProgressDto {
  current: number;
  required: number;
  percent: number;
}

export interface QuestStatusObjectiveQuantityDto {
  current: number;
  required: number;
}

export interface QuestStatusObjectiveDto {
  objectiveId: string;
  conditionId: string;
  state: ObjectiveProgressState;
  progress: QuestStatusObjectiveProgressDto | null;
  quantity: QuestStatusObjectiveQuantityDto | null;
}

export interface QuestStatusQuestDto {
  questId: string;
  status: QuestStatus;
  completedConditionIds: string[];
  objectives: QuestStatusObjectiveDto[];
  availableAfterUnlockUnix?: number | null;
}

export interface RepeatableQuestObjectiveDto {
  objectiveId: string;
  conditionId: string;
  conditionType: string | null;
  text: string;
  map: MapRefDto | null;
  requiredCount: number;
  currentCount: number;
  state: ObjectiveProgressState;
  requiredItems?: QuestItemRequirementDto[] | null;
  raidConstraints?: QuestRaidConstraintsDto | null;
}

export interface RepeatableQuestDto {
  questId: string;
  category: string;
  traderId: string;
  traderName: string;
  title: string;
  status: QuestStatus;
  endTimeUnix: number | null;
  xpReward: number;
  rewards: QuestRewardDto[];
  objectives: RepeatableQuestObjectiveDto[];
}

export interface QuestStatusVersionResponseDto {
  apiVersion: string;
  indexVersion: string;
  statusVersion: string;
  generatedAtUtc: string;
  profile: QuestStatusProfileDto;
}

export interface QuestStatusUnchangedResponseDto {
  apiVersion: string;
  indexVersion: string;
  statusVersion: string;
  generatedAtUtc: string;
  unchanged: boolean;
  profile: QuestStatusProfileDto;
}

export interface QuestStatusResponseDto {
  apiVersion: string;
  indexVersion: string;
  statusVersion: string;
  generatedAtUtc: string;
  stats: QuestStatusStatsDto;
  profile: QuestStatusProfileDto;
  traders: QuestStatusTraderInfoDto[];
  quests: QuestStatusQuestDto[];
  repeatableQuests?: RepeatableQuestDto[] | null;
}

export type QuestStatusApiResponse = QuestStatusResponseDto | QuestStatusUnchangedResponseDto;

// ---------------------------------------------------------------------------
// Required Items Inventory (/questboard/api/items & /questboard/api/items/version)
// ---------------------------------------------------------------------------

export interface RequiredItemInventoryStackDto {
  templateId: string;
  count: number;
  foundInRaid: boolean;
  dogtagLevel?: number | null;
  durabilityPercent?: number | null;
  isEncoded?: boolean | null;
  equippedCount?: number | null;
}

export interface RequiredItemInventoryVersionResponseDto {
  apiVersion: string;
  indexVersion: string;
  itemsVersion: string;
  generatedAtUtc: string;
  profile: QuestStatusProfileDto;
  trackedTemplateCount: number;
}

export interface RequiredItemInventoryUnchangedResponseDto {
  apiVersion: string;
  indexVersion: string;
  itemsVersion: string;
  generatedAtUtc: string;
  unchanged: boolean;
  profile: QuestStatusProfileDto;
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
}

export interface QuestInventoryItemDto {
  itemId: string;
  templateId: string;
  label: string;
}

export interface PmcLoadoutSnapshotDto {
  equippedWeapons: EquippedWeaponSnapshotDto[];
  equippedGear: LoadoutItemRefDto[];
  carriedItems: CarriedLoadoutItemDto[];
  questRaidItems: QuestInventoryItemDto[];
  questStashItems: QuestInventoryItemDto[];
}

export interface RequiredItemInventoryResponseDto {
  apiVersion: string;
  indexVersion: string;
  itemsVersion: string;
  generatedAtUtc: string;
  profile: QuestStatusProfileDto;
  trackedTemplateCount: number;
  items: RequiredItemInventoryStackDto[];
  categoryCounts?: Record<string, RequiredItemCategoryCountDto> | null;
  loadout?: PmcLoadoutSnapshotDto | null;
  ownedKeys?: OwnedKeyStatusDto[] | null;
}

export type RequiredItemInventoryApiResponse =
  | RequiredItemInventoryResponseDto
  | RequiredItemInventoryUnchangedResponseDto;

// ---------------------------------------------------------------------------
// Hideout Progress (/questboard/api/hideout & /questboard/api/hideout/version)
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
  requiredQuestIds: string[];
  ingredients: HideoutCraftIngredientDto[];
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
}

export interface HideoutProgressVersionResponseDto {
  apiVersion: string;
  hideoutVersion: string;
  generatedAtUtc: string;
  profile: QuestStatusProfileDto;
}

export interface HideoutProgressUnchangedResponseDto {
  apiVersion: string;
  hideoutVersion: string;
  generatedAtUtc: string;
  unchanged: boolean;
  profile: QuestStatusProfileDto;
}

export interface HideoutProgressResponseDto {
  apiVersion: string;
  hideoutVersion: string;
  generatedAtUtc: string;
  profile: QuestStatusProfileDto;
  areas: HideoutAreaProgressDto[];
  hideoutFirPolicy?: HideoutFirPolicy | string | null;
  craftRecipes?: HideoutCraftRecipeDto[] | null;
  activeCrafts?: HideoutActiveCraftDto[] | null;
}

export type HideoutProgressApiResponse =
  | HideoutProgressResponseDto
  | HideoutProgressUnchangedResponseDto;

// ---------------------------------------------------------------------------
// Skill Progress (/questboard/api/skills & /questboard/api/skills/version)
// ---------------------------------------------------------------------------

export interface SkillRequirementProgressDto {
  questId: string;
  questTitle: string;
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
  requirements: SkillRequirementProgressDto[];
}

export interface SkillProgressVersionResponseDto {
  apiVersion: string;
  indexVersion: string;
  skillsVersion: string;
  generatedAtUtc: string;
  profile: QuestStatusProfileDto;
}

export interface SkillProgressUnchangedResponseDto {
  apiVersion: string;
  indexVersion: string;
  skillsVersion: string;
  generatedAtUtc: string;
  unchanged: boolean;
  profile: QuestStatusProfileDto;
}

export interface SkillProgressResponseDto {
  apiVersion: string;
  indexVersion: string;
  skillsVersion: string;
  generatedAtUtc: string;
  profile: QuestStatusProfileDto;
  groups: SkillProgressGroupDto[];
}

export type SkillProgressApiResponse = SkillProgressResponseDto | SkillProgressUnchangedResponseDto;

// ---------------------------------------------------------------------------
// Achievements Progress (/questboard/api/achievements & /questboard/api/achievements/version)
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
  rewards: QuestRewardDto[];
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

export interface AchievementProgressVersionResponseDto {
  apiVersion: string;
  achievementsVersion: string;
  generatedAtUtc: string;
  profile: QuestStatusProfileDto;
}

export interface AchievementProgressUnchangedResponseDto {
  apiVersion: string;
  achievementsVersion: string;
  generatedAtUtc: string;
  unchanged: true;
  profile: QuestStatusProfileDto;
}

export interface AchievementProgressResponseDto {
  apiVersion: string;
  achievementsVersion: string;
  generatedAtUtc: string;
  profile: QuestStatusProfileDto;
  summary: AchievementProgressSummaryDto;
  achievements: AchievementEntryDto[];
}

export type AchievementProgressApiResponse =
  | AchievementProgressResponseDto
  | AchievementProgressUnchangedResponseDto;

// ---------------------------------------------------------------------------
// Settings & Admin (/questboard/api/settings/* & /questboard/api/admin/*)
// ---------------------------------------------------------------------------

export type EventVisibilityMode = "auto" | "show" | "hide";

export interface QuestVisibilityEffectiveDto {
  christmas: boolean;
  halloween: boolean;
  mortarStrikes: boolean;
  otherEvents: boolean;
  arena: boolean;
}

export interface QuestVisibilitySptStateDto {
  automaticDetectionEnabled: boolean;
  christmasActive: boolean;
  halloweenActive: boolean;
  showNonSeasonalEventQuests: boolean;
}

export interface QuestVisibilitySettingsDto {
  christmasMode?: EventVisibilityMode;
  halloweenMode?: EventVisibilityMode;
  mortarStrikesMode?: EventVisibilityMode;
  otherEventsMode?: EventVisibilityMode;
  showArenaQuests: boolean;
  effective?: QuestVisibilityEffectiveDto;
  sptState?: QuestVisibilitySptStateDto;
  showAllEventQuests?: boolean;
  showChristmasEventQuests?: boolean;
  showHalloweenEventQuests?: boolean;
  showMortarStrikesEventQuests?: boolean;
}

export interface UpdateQuestVisibilityRequestDto {
  christmasMode?: EventVisibilityMode;
  halloweenMode?: EventVisibilityMode;
  mortarStrikesMode?: EventVisibilityMode;
  otherEventsMode?: EventVisibilityMode;
  showArenaQuests?: boolean;
  showAllEventQuests?: boolean;
  showChristmasEventQuests?: boolean;
  showHalloweenEventQuests?: boolean;
  showMortarStrikesEventQuests?: boolean;
}

export interface QuestVisibilityUpdateResponseDto {
  ok: boolean;
  kicked: boolean;
  settings?: QuestVisibilitySettingsDto;
  christmasMode?: EventVisibilityMode;
  halloweenMode?: EventVisibilityMode;
  mortarStrikesMode?: EventVisibilityMode;
  otherEventsMode?: EventVisibilityMode;
  showArenaQuests?: boolean;
  effective?: QuestVisibilityEffectiveDto;
  sptState?: QuestVisibilitySptStateDto;
  showChristmasEventQuests?: boolean;
  showHalloweenEventQuests?: boolean;
  showMortarStrikesEventQuests?: boolean;
  showAllEventQuests?: boolean;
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

export interface QuestNotesResponseDto {
  ok: boolean;
  profileId: string;
  notes: Record<string, string>;
}

export interface IndexBuildStateSnapshotDto {
  state: string;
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
