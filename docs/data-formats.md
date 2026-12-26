# Data formats and parsing notes

These are the data shapes the indexer actually reads and produces.

## How strict parsing is

- Either parse a task or objective well enough to index it, or treat it as broken.
- Keep unknown condition types visible.
- Do not let parse failures silently change ids, ordering, or resolution state.

## Raw SPT quest objects

Tasks come from the SPT quest database (`TemplateTable.Quests`, projected by `TaskDefinitionProjector.Project`):

- `taskId` comes directly from `quest.Id.ToString()` (it is not parsed from a `name` prefix).
- `taskName` preserves the invariant internal quest name (read from SPT 5.0's `ExtensionData` `QuestName` entry via
  `TaskIndexBuilder.TryGetLegacyQuestName`, falling back to `quest.Name` or `taskId`) alongside the localized `title` /
  `name` resolved via `SptDisplayNameResolver.TaskNameOrId`, so features like frontend Gunsmith part extraction
  (`extractGunsmithTasks`) still match `"Gunsmith - Part N"` under any language.
- `traderId` comes from `quest.TraderId.ToString()`.
- `dbLocation` comes from `quest.Location`.
- `conditions` supplies `AvailableForStart`, `AvailableForFinish`, and `Fail`.

## Event task chains

SPT's injected `QuestConfig.EventQuests` entries are offer gates, not a complete list of event tasks. The indexer
builds the full prerequisite graph first and marks each gate plus all of its descendants as one event component.
Overlapping gate closures are kept atomic so category filters cannot show only part of a chain.

Index and tree task DTOs may include an additive `event` object (`TaskEventMetadataDto`):

- `isOfferGate`: whether this task is one of the component's configured gates
- `gateTaskIds`: every gate that contributes to the component
- `categories`: normalized filter tokens such as `general`, `christmas`, `halloween`, or `mortarStrikes`

Index and tree task DTOs also include an optional `isModded` boolean (`false` omitted by default) derived from
vanilla EFT trader IDs and standard 24-hex MongoId checks so modded tasks can be tagged in the UI.

`data/event-tasks.json` version 3 is an overrides file. `additionalGates` adds mod- or user-defined gates and
`chainCategoryOverrides` changes the category of an injected chain. Existing version 2 files are never rewritten;
their task-id lists are read as category hints and combined with the live SPT gates in memory.

## Event visibility and settings

Event and Arena task visibility is stored in `data/task-visibility.json` (`TaskVisibilityStore`, clean
`schemaVersion: 1`, with no legacy `quest-visibility.json` or v1 boolean shims) and resolved against live SPT state by
`SptSeasonalEventVisibilityResolver`:

- **Configured fields**: `schemaVersion` (`1`), `christmasMode`, `halloweenMode`, `mortarStrikesMode`,
  `otherEventsMode`, and `showArenaTasks` (boolean, default `true`).
- **3-state event modes** (`EventVisibilityModes`): `"auto"` (default), `"show"`, or `"hide"`.
- **SPT-synced `auto` resolution**: `SptSeasonalEventVisibilityResolver` reads SPT's `SeasonalEventService` and
  `QuestConfig` (`sptState`: `automaticDetectionEnabled`, `christmasActive`, `halloweenActive`,
  `showNonSeasonalEventTasks`). When a category is set to `"auto"`, `christmasMode` follows `christmasActive`,
  `halloweenMode` follows `halloweenActive`, and `mortarStrikesMode` / `otherEventsMode` follow
  `showNonSeasonalEventTasks`.
- **Effective filtering**: `effective` (`christmas`, `halloween`, `mortarStrikes`, `otherEvents`, `arena`) is evaluated
  by `TaskIndexVisibilityFilter`, which requires every category on an indivisible event component to be enabled.

## Internal Versioning & Persisted Schemas

Version constants are centralized in `RaidBoardVersions` (`NyxRaidCompanion.Core`):

- **HTTP API contract (`RaidBoardVersions.ApiVersion = "1.1.0"`)**: Every versioned endpoint (`index`, `status`,
  `items`, `hideout`, `skills`, `achievements`) returns `"apiVersion": "1.1.0"`.
- **Index parser cache revision (`RaidBoardVersions.IndexParserRevision = "1.1.0"`)**: Included inside
  `TaskIndexBuilder.ComputeContentHash` so parser or tree projection upgrades invalidate `indexVersion` and browser
  `sessionStorage` caches cleanly.
- **Disk store & asset schemas (`RaidBoardVersions.Schemas`)**:
  - `data/pins.json`: `schemaVersion: 1` (`Schemas.Pins`)
  - `data/notes.json`: `schemaVersion: 1` (`Schemas.TaskNotes`)
  - `data/task-visibility.json`: `schemaVersion: 1` (`Schemas.TaskVisibility`)
  - `data/locale.json`: `schemaVersion: 1` (`Schemas.Locale`; legacy files without `schemaVersion` load cleanly)
  - `data/profile-selection.json`: `schemaVersion: 1` (`Schemas.ProfileSelection`; legacy files load cleanly)
  - `data/event-tasks.json` / `Assets/event-tasks.master.json`: `version: 3` (`Schemas.EventTasksCatalog`)
  - `Assets/task-map-overrides.json`: `version: 1` (`Schemas.TaskMapOverrides`; newer versions log a warning and load
    best-effort)
  - `Assets/task-keys.json`: `version: 1` (`Schemas.TaskKeys`; newer versions log a warning and load best-effort)

## Typed prerequisite and tree edges

The tree index endpoint (`/raidboard/api/index`, `apiVersion: "1.1.0"`) projects prerequisite and fail-link edges as
`TaskLinkDtoV2` entries in `leadsTo`, `unlockedBy`, and `linkedOtherTraderTasks`:

- `trigger`: inferred from `targetStatuses` by `TaskIndexTreeBuilder.InferTrigger`:
  - `OnComplete` (status `4`)
  - `OnAccept` (status `2` or `3`)
  - `OnFail` (status `5`)
  - `OnAcceptOrComplete` (statuses `2` and `4`)
  - `OnCompleteOrFail` (statuses `4` and `5`)
  - `OnAcceptCompleteOrFail` (statuses `2`, `4`, and `5`)
  - `Unknown` (when statuses are missing/empty or do not match the cases above)
- `sourceTaskId`, `targetTaskId`, optional `targetTraderId`, and optional `targetStatuses`
- `availableAfterSeconds` / `availableAfterSecondsMax`: optional integers (omitted when null) populated on
  prerequisite edges from matching `Quest` `startRequirements` (`availableAfter` plus optional `dispersion`, where
  `availableAfterSecondsMax` is emitted when `dispersion` defines a randomized unlock window `> availableAfterSeconds`)

## Objective rows

Objective rows come from flattening `conditions.AvailableForFinish` (and `conditions.Fail` for `failObjectives`) via
`ConditionFlattener`.

### Leaves and CounterCreator

- **Leaf**: a condition object that becomes one objective leaf row (`TaskIndexObjectiveLeafDto`).
- **CounterCreator**: emitted as the objective leaf itself (preserving wrapper structural fields such as `parentId`,
  `index`, and `visibilityConditions`), while mining `counter.conditions[]` children for:
  - primary child `conditionType` (preferring `Kills` when present; otherwise the first non-`Location` child, falling
    back to `CounterCreator`)
  - `botRoles` from `Kills` children (`savageRole`)
  - location, zone, and exit hints (`Location` child `target` mapped to `LocationId`, child `zoneId`/`exitName`, and
    primary child hints)
  - `requiredCount`, `requiredItems`, `weaponAssembly`, and `raidConstraints`
- Other non-`CounterCreator` containers with child conditions recurse into their children while inheriting location
  hints (`zoneId`, `locationId`, `target`, `exitName`).
- In the tree index (`/raidboard/api/index`), `TaskConditionNodeDto` emits `targetTaskId` strictly when
  `conditionType == "Quest"`, optional `killTargets` for structured bot-role/target tokens on `Kills`/`Shots` nodes,
  and an optional `exitName` field (trimmed, omitted when `null`) alongside `map`, `taskType`, `requiredCount`,
  `requiredItems`, `weaponAssembly`, and `raidConstraints`.

### Raid constraints (`TaskRaidConstraintsDto`)

Objective leaves (and `RepeatableTaskObjectiveDto` items) may include an additive `raidConstraints` object (omitted
when `null`) describing raid-prep and loadout requirements:

- `daytimeFrom` / `daytimeTo`: optional integer raid hour bounds (`0`-`23` / `24`, omitted when both are `0` or absent)
- `weaponTpls` / `weaponLabels`: optional distinct allowed weapon template IDs and localized display names
- `weaponModGroups` / `weaponModGroupLabels`: optional nested any-of mod groups (`string[][]`) from
  `weaponModsInclusive`
- `weaponModExclusiveGroups` / `weaponModExclusiveGroupLabels`: optional nested forbidden mod groups (`string[][]`)
  from `weaponModsExclusive`
- `equipmentGroups` / `equipmentGroupLabels`: optional nested any-of gear groups (`string[][]`) from
  `equipmentInclusive`
- `equipmentExclusiveGroups` / `equipmentExclusiveGroupLabels`: optional nested forbidden gear groups (`string[][]`)
  from `equipmentExclusive`
- `distance`: optional `TaskNumericComparisonDto` (`{ compareMethod, value }`) when `value > 0`
- `bodyParts` / `weaponCalibers`: optional lists of qualifying hit locations and ammunition calibers
- `healthEffects`: optional array of SPT health-effect condition objects
- `distanceMin` / `distanceMax`: optional lower and upper bounds, each a `TaskNumericComparisonDto`
- `exitStatuses`: optional list of qualifying raid exit statuses
- `plantTimeSeconds`: optional planting time in seconds
- `oneSessionOnly`: `true` when the objective must be completed in one raid, omitted when false

### Failure rules

The tree index includes normalized `failRules` (`TaskFailRuleDto[]`) alongside the `failConditions` trees.
`counterThreshold` gives the value that triggers a counter-based rule when the threshold exceeds one.

### Reward attribution (`TaskRewardDto`)

Alongside `type`, `label`, `amount`, `sourceItemTpl`, and `stage` (`"Started"` for on-accept unlocks), `TaskRewardDto`
includes optional fields (omitted when `null`):

- `targetTraderId`: target trader ID for standing rewards, resolved from `target` or `traderId` and falling back
  to the task's own trader
- `standingDelta`: signed reputation change from the reward's `value`
- `standingValue`: absolute reputation value for `TraderStandingReset` rewards
- `findInRaid`: optional boolean indicating Found-in-Raid item grants
- `targetTaskId`: optional task ID for `Quest` unlock rewards

### Pinned goals and watched items (`data/pins.json`)

Per-profile pins are stored in `data/pins.json` by `PinnedTasksStore` (`PinnedTasksDocumentDto`, schema version `1`):

- `schemaVersion`: `1`
- `byProfileId`: case-insensitive map of `profileId` to normalized `string[]` task IDs. IDs are trimmed,
  deduplicated case-insensitively, and capped at `500` per profile.
- `hideoutByProfileId`: case-insensitive map of `profileId` to normalized `"<areaType>:<level>"` Hideout stage keys
  (`areaType >= 0`, `level >= 1`). Keys are trimmed, deduplicated, and capped at `500` per profile.
- `craftsByProfileId`: case-insensitive map of `profileId` to normalized `string[]` Hideout craft recipe IDs.
  IDs are trimmed, deduplicated case-insensitively, and capped at `500` per profile.
- `craftUnlocksByProfileId`: case-insensitive map of `profileId` to normalized `string[]` locked Hideout craft recipe
  IDs whose unlock path (task or Hideout station level) the player is tracking, capped at `500` per profile.
- `pinnedItemTpls`: case-insensitive map of `profileId` to normalized `string[]` watched item template IDs, trimmed,
  deduplicated case-insensitively, and capped at `500` per profile.
- `achievementsByProfileId`: case-insensitive map of `profileId` to normalized `string[]` pinned achievement IDs,
  capped at `500` per profile.
- `endingByProfileId`: case-insensitive map of `profileId` to the player's pinned storyline ending ID (or `null`).
- `MaxProfiles = 64`: stores cap persisted profile entries at `64` profiles.

A saved empty pin list or notes map still sets `initialized` in the corresponding settings response.

### Portable client backup (`nyx-raid-companion-backup` v1)

In **Settings -> Advanced**, the Raid Board SPA supports exporting and importing `nyx-raid-companion-backup`
(`version: 1`) JSON files containing client Raid Board settings, view filters, server-stored profile pins
(`data/pins.json`, `MaxProfiles = 64`), and optional `notes` (`data/notes.json`, `MaxProfiles = 64`,
`Record<string, string>`) so players can migrate or back up configurations across browsers and SPT installs.

### Task key requirements (`Assets/task-keys.json`) & personal notes (`data/notes.json`)

- **`Assets/task-keys.json`** (`version: 1`): maps vanilla `taskId` entries to arrays of `{ tpl, mapId, room,
  optional }` key/keycard objects loaded by `TaskKeyCatalog`, projected onto `TaskBranchDto.requiredKeys` in
  `/raidboard/api/index`, and matched against PMC Secured Container / carried / stash inventory (`ownedKeys` in
  `/raidboard/api/items`). `OwnedKeyStatusDto` counts usable (`remainingUses == null || remainingUses > 0`) copies in
  `inPouchCount`, `carriedCount`, and `inStashCount`, and emits optional `pouchRemainingUses`, `carriedRemainingUses`,
  `stashRemainingUses`, and `exhaustedCount` for per-location key durability and `0/maxUses` dead copies. Remaining
  key uses are calculated from `upd.Key.NumberOfUsages` and `MaximumNumberOfUsage`.
- **`data/notes.json`** (`schemaVersion: 1`): stores `{ profiles: { "<profileId>": { "<taskId>": "<note>" } } }`
  managed by `TaskNotesStore`, trimming whitespace and capping at `MaxProfiles = 64` profiles, `500` notes per profile,
  and `1000` characters per note.

### Map exfils and trader offers (`/raidboard/api/meta`)

- **`MapExfilDto` (`maps[].exfils`)**: `exitName`, `displayName`, `passageRequirement`, `requiredItemTpl`,
  `requiredItemLabel`, `requiredItemCount` (preferring `CountPVE` when `> 0`, falling back to `Count`), `requiredSlot`,
  `requirementTip`, `requirements` (expanded multi-part requirements for `Reference` exfils such as Reserve Cliff
  Descent), `isTransit`, `targetMapId`, `targetMapName`, `eligibleForPmc`, and `eligibleForScav`.
- **`TraderItemOfferDto` (`traderOffers[tpl]`)**: `assortId`, `itemTpl`, `traderId`, `traderName`, `loyaltyLevel`,
  `isBarter`, `costs` (`TraderOfferCostItemDto[]`: `templateId`, `label`, `count`, `isCurrency`, optional
  `dogtagMinLevel`, optional `dogtagSide`), optional `requiredTaskId`, optional `requiredTaskStage`, and optional
  `buyRestrictionMax`. `roubleEquivalent` is optional and expresses cash costs in RUB. `bundleItemTpl` and
  `bundleItemLabel` identify the parent item when a requested mod is sold in a bundle. `SptTraderAssortOfferCatalog`
  indexes `TradersTable`, deduplicates offers, and caps results at 6 offers per tracked template.

### Required items and placement objectives

`ConditionFlattener` extracts `requiredItems` (`TaskItemRequirementDto`) for `HandoverItem`, `FindItem`, `CollectItem`,
`ItemHandover`, `ItemDelivery`, `PlaceBeacon`, `LeaveItemAtLocation`, `PlaceItem`, and `LeaveItemAtLocationCondition`.
Targets are read from `target` (or `item` / `items` fallbacks) and support strings, arrays, or wrapper objects
(`List`, `id`, `item`, `value`). Quantity is read from `value` ?? `count` ?? `amount`, and `PlaceBeacon` defaults to
quantity `1` when those fields are omitted.

## How condition ids are chosen

Every objective row is tied back to a condition id from the source data.

`ConditionIdResolver` checks ids in this order:

1. `id` (preferred)
2. `_id`
3. typed sub-object: `{conditionTypeCamel}.id`
4. `counter.id` for `CounterCreator` shapes

If none of those are present, parsing fails. The tracker does not invent replacement ids.

GUIDs are normalized to `D` format. Other ids are kept as-is after trimming. The chosen source is still tracked
through `IdSource`.

## Runtime map resolution

Map resolution combines live SPT `LocationTable` signals, flat overrides, task `location`, sibling inference, and
guarded English locale hints in `ObjectiveMapAssigner` and `TaskObjectiveMapFinalizer`:

1. **Synthetic categories**: `Arena*` -> `Arena`, `HandoverItem` / `ItemHandover` / `ItemDelivery` -> `HandIn`,
   `Skill` -> `Skill`, `Quest` -> `Quest`, `TraderLoyalty` / `TraderStanding` -> `Loyalty`,
   `WeaponAssembly` -> `Gunsmith`, `SellItemToTrader` -> `Sell`, `Equipment` -> `Equipment`, `HideoutArea` -> `Hideout`.
2. **Explicit condition locations**: `Location` conditions, `ExitStatus.target`, and non-quest-item `locationId`
   constraints.
3. **Flat overrides (`Assets/task-map-overrides.json`)**: `TaskMapOverrideCatalog` loads `TaskMapOverrideFileDto`
   (`version: 1`) with `scopedOverrides` (`"<taskId>:<conditionId>"`) taking precedence over `tokenOverrides`
   (zone ids, exfil names, boss roles, or task item template ids).
4. **Live SPT location signals (`SptLocationMapSignalCatalog`)**: lazily harvests `LocationTable` across playable maps
   for extracts (`Exits`, `SecretExits`, `AllExtracts`), boss and positive-count escort roles (`BossLocationSpawn`),
   and `LooseLoot` task-item templates (`Spawnpoints`, `SpawnpointsForced`), narrowing multi-map matches with a
   single `dbLocation` when present.
5. **Task-level `dbLocation`**: used when non-empty and not `"any"`.
6. **Parent and sibling inference**: propagates resolved maps through `parentId`, resolves `ExitStatus` from sibling
   `ExitName`, same-objective siblings, `visibilityConditions` prerequisites, adjacent objectives, or a multi-map
   allow-list (`MultipleMaps` with 3+ candidate maps), and infers un-zoned `Kills` when a task has a unique concrete
   map (unless text says `"any location"`).
7. **Guarded `LocaleHint`**: `TaskObjectiveMapFinalizer` fetches invariant English objective text via
   `SptDisplayNameResolver.TryGetEnglishGlobalLocaleValue`, and `MapLocaleTextMatcher` matches unambiguous single-map
   English names with word boundaries and `excluding` / `except` guards (skipped for non-quest-item `FindItem` /
   `CollectItem` without `zoneId`). When a locale hint resolves, `ExitStatus` / sibling inference runs again.
8. **Open-objective fallback**: remaining unresolved non-spatial objectives fall back to `AnyLocation`, while unresolved
   spatial or quest-item objectives (`PlaceBeacon`, `LeaveItemAtLocation`, `PlaceItem`, `LeaveItemAtLocationCondition`,
   `VisitPlace`, `InZone`, `ConditionInZone`, `ExitName`, quest-item `FindItem`/`CollectItem`, `ExitName`-bearing or
   concrete-map-scoped `ExitStatus`, and zone-scoped `Kills`) stay visibly `Unresolved`.

When multiple concrete maps remain valid, `MapRefDto` sets `id: null`, `name: null`, `source: "MultipleMaps"`, and
populates `ids` and `names`.

## Live progress responses

The Raid Board SPA polls `GET /raidboard/api/versions?profileId=<id>` for the unified
`RaidBoardVersionsResponseDto` (`apiVersion`, `indexVersion`, `profileId`, `statusVersion`, `itemsVersion`,
`hideoutVersion`, `skillsVersion`, `achievementsVersion`, `settingsVersion`, `inRaid`, `inRaidLocation`,
`inRaidCharacter`, `storyIndexVersion`, `storyStatusVersion`). Domain endpoints also support conditional requests:

- `api/story/status?knownStoryStatusVersion=...`
- `api/status?knownStatusVersion=...`
- `api/items?knownItemsVersion=...`
- `api/hideout?knownHideoutVersion=...`
- `api/skills?knownSkillsVersion=...`
- `api/achievements?knownAchievementsVersion=...`

When the supplied version still matches, the response includes `unchanged: true` and the current version/profile
metadata. Otherwise, the endpoint returns the full snapshot. A request prepares profile state once, so the version
comparison and full response always describe the same captured state.

Full hideout responses (`HideoutProgressResponseDto`) include `apiVersion`, `hideoutVersion`, `generatedAtUtc`,
`profile`, `areas`, optional `generator` (`HideoutGeneratorStatusDto`), optional `hideoutFirPolicy`
(`"all_fir" | "mixed" | "non_fir"`, omitted when `null`), optional `craftRecipes` (`HideoutCraftRecipeDto[]`, omitted
when `null`), and optional `activeCrafts` (`HideoutActiveCraftDto[]`, omitted when `null`). `hideoutVersion`
incorporates profile metadata, catalog/production versions, area levels and constructing `completeTimeUnix`,
`firByTpl`, `totalByTpl`, trader/skill progress, generator status, and `activeCrafts`:

- `HideoutAreaProgressDto`: `type`, `name`, `currentLevel`, `maxLevel`, `progress01`, `isConstructing`,
  `currentStageDescription`, `nextStage`, `upcomingStages`, optional `completeTimeUnix` (omitted when `null`), and
  `canUpgradeNow` (`bool`).
- `HideoutNextStageDto`: `level`, `description`, `requirements`, and optional `constructionTimeSeconds` (omitted when
  `null`).
- `HideoutRequirementDto`: `kind`, `display`, `required`, `current`, `isMet`, `requiresFoundInRaid`, optional
  `templateId` (so progress views join the typed Hideout catalog to profile inventory without parsing labels), and
  optional `areaType` (omitted when `null`, set on `Area` prerequisites).
- `HideoutCraftRecipeDto`: `recipeId`, `areaType`, `areaName`, `requiredAreaLevel`, `endProductTpl`, `endProductLabel`,
  `count`, `productionTimeSeconds`, `requiredTaskIds`, `ingredients` (`HideoutCraftIngredientDto[]`), `isLocked`, and
  `isUnlocked`. Both lock flags are omitted when false.
- `HideoutCraftIngredientDto`: `templateId`, `label`, `count`, `isTool`, `requiresFoundInRaid`, and `inStashCount`
  (counted from FiR stock when `requiresFoundInRaid` is `true`, otherwise total stash stock). The optional
  `inActiveCraftCount` counts units committed to active crafts and is omitted when zero.
- `HideoutActiveCraftDto`: `recipeId`, `areaType`, `areaName`, `endProductTpl`, `productLabel`, `count`,
  `startTimestampUnix`, `productionTimeSeconds`, `completeTimeUnix`, `isReadyToCollect`, `isContinuous`, `isScavCase`,
  and `isCultistCircle`. `isPaused` is omitted when false and `remainingSeconds` is the time left on a paused craft
  when available.

Full skill responses include `apiVersion`, `indexVersion`, `skillsVersion`, `generatedAtUtc`, and `profile` alongside
`groups`. Full achievement responses (`AchievementProgressResponseDto`) include `apiVersion`, `achievementsVersion`,
`generatedAtUtc`, `profile`, `summary` (`AchievementProgressSummaryDto` totals/unlocked across `common`, `rare`, and
`legendary` tiers), and `achievements` (`AchievementEntryDto[]` with `achievementId`, `name`, `description`, `rarity`,
`side`, `hidden`, `isCustom`, `index`, `imageUrl`, `isUnlocked`, `unlockedAtUnix`, `progressPercent`, `showConditions`,
`showProgress`, `progressBarEnabled`, `conditions` as `AchievementConditionProgressDto[]`, `rewards`, and
`isUnobtainable`). The `isUnobtainable` flag marks achievements that cannot currently be earned.
The unified `/raidboard/api/versions` endpoint supplies version metadata.

Full task status responses (`/raidboard/api/status`) include `profile.experience`, optional
`tasks[].availableAfterUnlockUnix`, and optional `repeatableTasks` (`RepeatableTaskDto[]`, omitted when `null`). Each
`RepeatableTaskDto` carries `taskId`, `category`, `traderId`, `traderName`, `title`, `status`, `endTimeUnix`,
`xpReward`, `rewards` (`TaskRewardDto[]`), and `objectives` (`RepeatableTaskObjectiveDto[]` with `objectiveId`,
`conditionId`, `conditionType`, `text`, `map`, `requiredCount`, `currentCount`, `state`, optional `requiredItems`, and
optional `raidConstraints`).

Full required-item inventory responses include `apiVersion`, `indexVersion`, `itemsVersion`, `generatedAtUtc`,
`profile`, `trackedTemplateCount`, `items`, optional `categoryCounts` (`Dictionary<string,
RequiredItemCategoryCountDto>`, omitted when `null`, where each entry is `{ total, fir }`), optional `loadout`
(`PmcLoadoutSnapshotDto`), optional `ownedKeys`, and optional `cashBalances` (`CashBalancesDto` with integer totals
`rub`, `usd`, and `eur`). `itemsVersion` incorporates profile metadata, tracked template IDs, `items`,
`categoryCounts`, `loadout`, `ownedKeys`, and `cashBalances`. The `items` array contains only tracked templates
with a nonzero inventory count.
Each entry is a qualifier-aware stack bucket (`RequiredItemInventoryStackDto`):

```text
{
  templateId, count, foundInRaid, dogtagLevel?, dogtagSide?,
  durabilityPercent?, isEncoded?, equippedCount?, carriedCount?
}
```

When nonzero, `equippedCount` (omitted when `0`) tracks how many units in that stack bucket are currently worn in PMC
equipment slots or attached to equipped weapons, without counting items stored in backpack/rig pockets or stash cargo.
`carriedCount` (omitted when `0`) tracks units in carried PMC containers. `dogtagSide` records the PMC faction for
qualifying dogtag stacks when known.

When present, `loadout` (`PmcLoadoutSnapshotDto`) exposes the selected PMC's live equipment, carried items, and task
inventories via `PmcLoadoutSnapshotExtractor`:

- `equippedWeapons` (`EquippedWeaponSnapshotDto[]`): `{ slotId, templateId, label, attachedMods }` ordered by slot
  (`FirstPrimaryWeapon`, `SecondPrimaryWeapon`, `Holster`, `Scabbard`), where `attachedMods` is a deduplicated
  `LoadoutItemRefDto[]` of attached weapon mods.
- `equippedGear` (`LoadoutItemRefDto[]`): `{ templateId, label, slotId? }` (`slotId` omitted when `null`) covering
  worn gear slots (`Headwear`, `FaceCover`, `Earpiece`, `Eyewear`, `ArmBand`, `ArmorVest`, `TacticalVest`, `Backpack`)
  plus mounted `mod_*` accessories under `Headwear`, `FaceCover`, or `Eyewear` (excluding armor plates/soft inserts).
- `carriedItems` (`CarriedLoadoutItemDto[]`): each entry has `templateId`, `label`, `count`, `firCount`, and
  `inSecuredContainerCount` for items in PMC pockets, backpack, secure container, rig cargo, and special slots.
  `inSpecialSlotCount` records the subset in special slots and is omitted when zero.
- `taskRaidItems` (`TaskInventoryItemDto[]`): `{ itemId, templateId, label }` for items in the PMC's in-raid task
  pouch (`Inventory.QuestRaidItems`).
- `taskStashItems` (`TaskInventoryItemDto[]`): `{ itemId, templateId, label }` for items in the PMC's off-raid
  task stash (`Inventory.QuestStashItems`).

An omitted tracked template has zero inventory. Tracked templates come from non-quest-item task requirements (including
`WeaponAssembly` and active repeatable tasks), player-facing Hideout upgrade stages, and unlocked Hideout production
recipes (`endProductTpl` plus `Item` and `Tool` ingredients). `count` comes from `upd.StackObjectsCount` (or one when
absent), `foundInRaid` comes from `upd.SpawnedInSession`, dogtag level comes from `upd.Dogtag.Level`, durability is
normalized as `upd.Repairable.Durability / effectiveMaxDurability` clamped to `[0, 100]` (using
`SptItemTemplateCatalog.TryGetTemplateMaxDurability` from `Properties.MaxDurability` / `Properties.Durability` first,
with `upd.Repairable.MaxDurability` as fallback), and encoded state comes from `upd.RecodableComponent.IsEncoded`.
The unified `/raidboard/api/versions` endpoint exposes the item version token.

The required-item workspace evaluates task qualifiers before counting or allocating a bucket. Task conditions
with `dogtagLevel`, non-default minimum/maximum durability, or `isEncoded: true` retain those constraints. SPT
also serializes `isEncoded: false` on ordinary item conditions; that default is intentionally treated as no encoded
constraint.

Inventory readiness uses objective state and progress before reporting remaining quantities:

- Completed tasks and objectives have zero outstanding units.
- Hand-in/delivery progress represents already-submitted stock, so it is subtracted before current inventory is
  allocated.
- Standalone Find/Collect progress may describe the same stock still in inventory. Readiness therefore uses the
  greater of task progress and allocated current stock instead of adding them together.
- A physical inventory unit is allocated at most once. Found-in-raid requirements reserve matching FiR stock first;
  standard requirements prefer non-FiR stock and then use unreserved FiR stock. Within each class, the allocator
  processes requirements with fewer eligible buckets, more qualifiers, and fewer accepted templates first, with
  stable source/key tie-breakers, and resolves overlapping `AnyOf` categories via a capacity-aware Edmonds-Karp
  bottleneck bipartite flow solver (`BipartiteFlowSolver`, see [architecture.md](architecture.md)).

Each item's detail pane reports its own total needed, matching stash quantity, needed-soon quantity, and already
handed-in quantity. "Needed soon" includes each trader branch's nearest incomplete task plus two dependent steps,
and the next upgrade stage for each Hideout area. The Tasks and Hideout source toggles can be combined. If the user
turns off the only active source, the client switches to the other source so one always remains enabled.

FiR and standard requirements with the same templates and qualifiers share one item row. Allocation still treats
them separately: FiR demand reserves FiR inventory first, while each usage row retains its own FiR indicator.

## Localization

Full 17-language SPT localization is supported across backend indexing and the Web SPA for SPT locale codes
`ch`, `cz`, `en`, `es`, `es-mx`, `fr`, `ge`, `hu`, `it`, `jp`, `kr`, `pl`, `po`, `ro`, `ru`, `sk`, and `tu`:

- **Active overlay and English fallback (`SptLocaleCatalog`)**: `LocaleSettingsStore` persists `data/locale.json`
  (initializing from SPT's `LocaleService.GetDesiredGameLocale()` when supported, or `"en"` otherwise).
  `SptLocaleCatalog` loads English (`en`) as the base dictionary and overlays non-empty entries from
  `LocaleService.GetLocaleDb(targetLocale)`
  per key, preserving per-key English fallback for modded or partially translated keys.
- **Invariant English lookups**: `SptLocaleCatalog.TryGetEnglishGlobalLocaleValue` exposes the un-overlaid English table
  so `TaskObjectiveMapFinalizer` (`MapLocaleTextMatcher`) and `GlobalLocaleFallbackScanner` remain language-independent.
- **Server phrases (`ServerPhraseCatalog`)**: synthetic map bucket names, reward descriptions, hideout/skill fallbacks,
  and fail-condition text are localized across all 17 languages.
- **Frontend `src/NyxRaidCompanion.Web/src/i18n/`**:
  - Complete translation tables (`translations/*.ts`) and BCP-47 formatting (`bcp47.ts`) for all 17 SPT locale codes.
  - Task status labels (`getTaskStatusLabel`: `Locked`, `Available`, `Unlock Delay`, `In Progress`,
    `Ready to Turn In`, `Completed`, `Failed`, `Failed (Retry)` in English).
  - Reward type labels (`formatRewardTypeLabel`) and `formatRewardDisplay`, which maps
    `TaskRewardDto.stage === "Started"` (and strips any legacy `" (On Accept)"` suffix) to a localized `"On Accept"`
    stage pill (`reward.onAccept`).
  - Distinct event category pills (`getEventBadgeDisplay`: `Christmas`, `Halloween`, `Mortar Strikes`, `Event`).
  - Gunsmith extraction (`extractGunsmithTasks`) matching invariant `task.taskName` (with `title` fallback) so
    localized titles display normally without breaking Gunsmith part detection.
