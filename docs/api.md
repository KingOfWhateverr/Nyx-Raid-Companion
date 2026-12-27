# HTTP API

Raid Board endpoints are registered under `/raidboard` via ASP.NET controllers in the SPT host. The common local
base URL is:

```text
https://127.0.0.1:6969/raidboard
```

## Request conventions

- Send `Accept: application/json` for JSON responses.
- Send `Content-Type: application/json` when a POST includes a JSON body.
- JSON request bodies are limited to 4 MiB.
- `/raidboard/api/index` is GET-only. `/raidboard/api/admin/rebuild` is POST-only and returns
  `405 Method Not Allowed` for GET.
- Responses containing live profile or index state use `Cache-Control: no-store`.
- Embedded SPA assets (`app.css`, `app.js`) are served with immutable caching and `ETag` / `304` validation. Image
  requests (`/raidboard/assets/traders/*`, `/raidboard/assets/maps/*`, `/raidboard/assets/handbook/*`,
  `/raidboard/assets/achievements/*`, `/raidboard/assets/prestige/*`, etc.) use
  `Cache-Control: public, max-age=300, must-revalidate` with `Last-Modified` and weak `W/"..."` `ETag` validators
  derived from `(Length, LastWriteUtc)`.
- All versioned HTTP API responses (`index`, `status`, `items`, `hideout`, `skills`, `achievements`, `story/index`,
  `story/status`) report the unified contract `apiVersion: "1.1.0"` (`RaidBoardVersions.ApiVersion`).

## Main routes

| Method | Route | Purpose |
| --- | --- | --- |
| GET | `/raidboard` | Serve the Raid Board SPA HTML shell from embedded resources. |
| GET | `/raidboard/ping` | Verify that the Raid Board routes are available. |
| GET | `/raidboard/assets/app.css` | Read the embedded Raid Board CSS bundle. |
| GET | `/raidboard/assets/app.js` | Read the embedded Raid Board JavaScript bundle. |
| GET | `/raidboard/assets/maps/{bannerFile}` | Read a configured map banner asset. |
| GET | `/raidboard/assets/traders/{traderId}` | Read a configured trader avatar asset. |
| GET | `/raidboard/assets/achievements/{iconFile}` | Read a configured achievement icon asset. |
| GET | `/raidboard/assets/prestige/{prestigeId}` | Read a configured Prestige tier icon asset. |
| GET | `/raidboard/assets/tasks/{taskId}` | Read a task image asset resolved by `TaskImageResolver`. |
| GET | `/raidboard/assets/handbook/{iconFile}` | Read a handbook category icon. |
| GET | `/raidboard/assets/factions/{side}` | Read the `usec` or `bear` faction crest. |
| GET | `/raidboard/assets/hideout/{iconName}` | Read a Hideout station or module icon. |
| GET | `/raidboard/api/meta` | Read UI metadata (supports `?profileId=`). |
| GET | `/raidboard/api/index` | Read the tree-shaped task index (supports `?profileId=`). |
| POST | `/raidboard/api/admin/rebuild` | Invalidate caches and queue an index rebuild (`202 Accepted`). |
| GET | `/raidboard/api/admin/rebuild/status` | Read index rebuild state. |
| GET | `/raidboard/api/profiles` | Read available profiles (with Fika online flags when active) and the selected profile. |
| GET | `/raidboard/api/versions?profileId=...` | Read the unified profile, squad, raid, and index version tokens. |
| GET | `/raidboard/api/squad?profileIds=...` | Read active task, objective, key, and FiR loot progress for up to 5 squadmates. |
| GET | `/raidboard/api/status` | Read task progress for the selected profile (supports `?knownStatusVersion=`). |
| GET | `/raidboard/api/items` | Read profile inventory and loadout data (supports `?knownItemsVersion=`). |
| GET | `/raidboard/api/hideout` | Read hideout progress for the selected profile (supports `?knownHideoutVersion=`). |
| GET | `/raidboard/api/skills` | Read skill progress for the selected profile (supports `?knownSkillsVersion=`). |
| GET | `/raidboard/api/achievements` | Read achievement progress (supports `?knownAchievementsVersion=`). |
| GET | `/raidboard/api/story/index` | Read the EFT 1.0 storyline catalog (chapters, endings, forks, evidence, tapes, advisories). |
| GET | `/raidboard/api/story/status` | Read live storyline status, ending viability, and active hazards (supports `?knownStoryStatusVersion=`). |
| GET/POST | `/raidboard/api/settings/task-visibility` | Read or update event and Arena task visibility (legacy alias `/raidboard/api/settings/quest-visibility` also supported). |
| GET/POST | `/raidboard/api/settings/locale` | Read or update the active display locale across the 17 SPT languages. |
| GET/POST | `/raidboard/api/settings/pins` | Read or update per-profile pins in `data/pins.json`. |
| GET/POST | `/raidboard/api/settings/notes` | Read or update per-profile task notes in `data/notes.json`. |
| POST | `/raidboard/api/settings/profile` | Persist the profile selected in the settings dropdown. |

Both `/raidboard/api/meta` and `/raidboard/api/index` accept `?profileId=<id>` and default to the resolved selected
profile when omitted. Metadata includes `modVersion`, `indexVersion`, `localeCode`, `indexState`, `collectorTaskId`,
`pmcLevelCumulativeXp`, `fleaMarketMinLevel`, `traderPurchasesAreFir`, `tarkovTimeAcceleration`, `serverTimeUtcMs`,
`traders`, `maps`, `mapBossSpawns`, `specialItemTpls`, `traderOffers`, and `itemHandbook`.

Nyx keeps the selected profile until the user changes it. If the stored profile is unavailable, Nyx uses profile
activity to establish an initial fallback.

## Version polling

`GET /raidboard/api/versions?profileId=<id>` returns `RaidBoardVersionsResponseDto` with `apiVersion`,
`indexVersion`, `profileId`, `statusVersion`, `itemsVersion`, `hideoutVersion`, `skillsVersion`,
`achievementsVersion`, `settingsVersion` (profile-scoped pins revision, notes revision, and task visibility revision),
`inRaid`, `inRaidLocation`, `inRaidCharacter`, `fikaRaid`, `squadVersion` (when `&squadIds=` is supplied),
`storyIndexVersion`, and `storyStatusVersion`. Domain endpoints also accept their corresponding `known*Version` query
parameter and return `unchanged: true` when it matches. Server-wide mutation endpoints (`/raidboard/api/admin/rebuild`,
`POST /raidboard/api/settings/locale`, `POST /raidboard/api/settings/task-visibility`, and
`POST /raidboard/api/settings/profile`) are restricted to the local host (`403 host_only_setting` for remote LAN/VPN
callers).

## Cold-build and error statuses

- `/raidboard/api/meta`, `/raidboard/api/versions`, `/raidboard/api/index`, `/raidboard/api/story/*`, and progress
  endpoints (`/raidboard/api/status`, `/raidboard/api/items`, `/raidboard/api/hideout`, `/raidboard/api/skills`,
  `/raidboard/api/achievements`) return `503 Service Unavailable` (`index_unavailable_building`) during cold index
  build or database initialization, and `500 Internal Server Error` (`index_build_failed`) on uncached build failures.

## Settings endpoints

Shared error responses for profile-scoped settings endpoints (`/raidboard/api/settings/pins`,
`/raidboard/api/settings/notes`, `/raidboard/api/settings/profile`) across both `GET` and `POST`:

- `503 Service Unavailable` (`settings_store_unavailable`) on transient disk read locks or corrupt store reads
- `400 Bad Request` (`invalid_profile_id`) on non-string `profileId`
- `404 Not Found` (`profile_not_found`) on unknown explicit `profileId`

### Task visibility (`/raidboard/api/settings/task-visibility`)

- **GET** returns the configured modes (`christmasMode`, `halloweenMode`, `mortarStrikesMode`, `otherEventsMode` as
  `"auto"`, `"show"`, or `"hide"`, plus `showArenaTasks`), resolved `effective` flags (`christmas`, `halloween`,
  `mortarStrikes`, `otherEvents`, `arena`), and live `sptState` (`automaticDetectionEnabled`, `christmasActive`,
  `halloweenActive`, `showNonSeasonalEventTasks`).
- **POST** accepts `christmasMode`, `halloweenMode`, `mortarStrikesMode`, `otherEventsMode`, and `showArenaTasks`,
  saves `data/task-visibility.json` using clean `schemaVersion: 1` (no legacy `quest-visibility.json` or v1 boolean
  shims), starts an async index rebuild (`settings.task_visibility`), and returns `{ ok, kicked, ...snapshot }`.
  Invalid mode values return `400` (`invalid_visibility_mode`).

### Locale (`/raidboard/api/settings/locale`)

- **GET** returns `ok`, `currentLocaleCode`, `availableLocaleCodes`, `enabledLocaleCodes` (all discovered SPT codes are
  enabled), and `languages` (`{ code, name }` entries discovered by `SptGlobalLocaleDiscovery` across SPT's 17 locales).
- **POST** accepts `{ "localeCode": "<code>" }`, validates via `SptGlobalLocaleDiscovery`, persists `data/locale.json`,
  refreshes `SptLocaleCatalog`, invalidates `TraderTaskAssortUnlockIndex`, `TraderTaskServiceUnlockIndex`,
  `HideoutTaskProductionUnlockIndex`, `SptTraderAssortOfferCatalog`, `StoryIndexProvider`, and `SptAchievementCatalog`,
  clears `RaidBoardSnapshotCache`, and triggers an async index rebuild (`settings.locale`), returning
  `{ ok: true, localeCode, kicked }`. Unsupported codes return `400` (`unsupported_locale`).

### Admin rebuild (`/raidboard/api/admin/rebuild` & `/status`)

- **POST `/raidboard/api/admin/rebuild`** refreshes `SptLocaleCatalog`, invalidates all cached catalogs and providers
  (`HandbookAssetAndPriceCatalog`, `HideoutCatalogFileService`, `HideoutProductionCatalogFileService`,
  `HideoutTaskProductionUnlockIndex`, `SptTraderAssortOfferCatalog`, `TraderTaskAssortUnlockIndex`,
  `TraderTaskServiceUnlockIndex`, `SptLocationMapSignalCatalog`, `SptItemTemplateCatalog`, `StoryAdvisoriesCatalog`,
  `EventTaskCatalogFileService`, `StoryIndexProvider`, `SptAchievementCatalog`, `TaskSkillRequirementCatalog`,
  `TaskKeyCatalog`, `TaskMapOverrideCatalog`, and `SptMapExfilCatalog`), clears `RaidBoardSnapshotCache`, kicks off an
  async index rebuild (`"manual"`), and returns `202` with `{ ok: true, started, state }`.
- **GET `/raidboard/api/admin/rebuild/status`** returns `{ ok: true, state }` (`Cache-Control: no-store`).

### Pinned goals and watched items (`/raidboard/api/settings/pins`)

- **GET** accepts an optional `?profileId=<id>` query parameter (defaulting to the resolved selected profile) and
  returns `{ ok: true, profileId, pinnedTaskIds, pinnedHideoutTargets, pinnedCraftIds, pinnedCraftUnlockIds,
  pinnedItemTpls, pinnedAchievementIds, pinnedEndingId, initialized }` (`Cache-Control: no-store`). The `initialized`
  flag records whether pins have been saved for the profile, including an explicitly empty selection.
- **POST** accepts `{ "pinnedTaskIds"?: string[], "pinnedHideoutTargets"?: string[], "pinnedCraftIds"?: string[],
  "pinnedCraftUnlockIds"?: string[], "pinnedItemTpls"?: string[], "pinnedAchievementIds"?: string[],
  "pinnedEndingId"?: string | null, "profileId"?: string }` (accepting legacy `pinnedQuestIds` as an input alias;
  defaulting `profileId` to the resolved selected profile when omitted; at least one pin field must be supplied, and
  omitting any field preserves the existing value for that profile). String arrays (`pinnedTaskIds`, `pinnedCraftIds`,
  `pinnedCraftUnlockIds`, `pinnedItemTpls`, `pinnedAchievementIds`) are trimmed and deduplicated case-insensitively
  (capped at 500 per profile); `pinnedHideoutTargets` accept `"<areaType>:<level>"` strings (`areaType >= 0`,
  `level >= 1`), trimmed, normalized, deduplicated, and capped at 500 per profile; `pinnedEndingId` stores the pinned
  storyline ending ID or `null`. Persists `data/pins.json` and returns the full updated pin snapshot with
  `initialized: true`. Invalid JSON (`invalid_json`), invalid fields (`invalid_pinned_task_ids`,
  `invalid_pinned_hideout_targets`, `invalid_pinned_craft_ids`, `invalid_pinned_craft_unlock_ids`,
  `invalid_pinned_item_tpls`, `invalid_pinned_achievement_ids`, `invalid_pinned_ending_id`), or an unresolved profile
  (`no_profile_selected`) return `400`.

### Client settings backup (`nyx-raid-companion-backup` v1)

**Settings -> Advanced** provides a portable client-side JSON export/import (`nyx-raid-companion-backup`,
`version: 1`) for backing up and restoring Raid Board UI preferences alongside server-stored profile pins
(`data/pins.json`, `MaxProfiles = 64`, synced via `/raidboard/api/settings/pins`) and optional per-task notes
(`data/notes.json`, `MaxProfiles = 64`, synced via `/raidboard/api/settings/notes`).

### Per-task notes (`/raidboard/api/settings/notes`)

- **GET** accepts an optional `?profileId=<id>` query parameter (defaulting to the resolved selected profile) and
  returns `{ ok: true, profileId, notes, initialized }` (`notes` is a `Record<string, string>`,
  `Cache-Control: no-store`). The `initialized` flag records whether notes have been saved for the profile,
  including an explicitly empty map.
- **POST** accepts either a single-task update `{ "taskId": string, "note"?: string | null, "profileId"?: string }`
  (accepting legacy `questId` as an input alias; trimmed, capped at `1000` characters; blank or `null` deletes the note)
  or a bulk map replacement `{ "notes": Record<string, string>, "profileId"?: string }` (up to `500` notes per profile,
  used by Settings backup restore). Persists `data/notes.json` and returns
  `{ ok: true, profileId, notes, initialized: true }`. Adding a new note when the profile already has 500 notes
  returns `409` with `{ ok: false, error: "note_limit_reached" }`. Existing notes can still be edited or deleted.
  Invalid JSON (`invalid_json`), invalid `taskId` (`invalid_task_id`), invalid `note` (`invalid_note`),
  an invalid `notes` map (`invalid_notes_map`), or an unresolved profile (`no_profile_selected`) return `400`.

## Additive response fields

Recent progression, raid-prep, and item-planning endpoints expose additive fields while keeping existing shapes
compatible:

- **`GET /raidboard/api/index`**:
  - `traders[].tasks[]` (`TaskBranchDto`): includes optional `description`, `taskType`, `chainId`, `chainName`,
    `storyImpacts`, and `questPool` (EFT 1.0 loyalty-tier pool metadata), alongside `requiredKeys`
    (`TaskKeyRequirementDto[]`: `templateId`, `label`, `mapId`, `room`, `optional?`, mapped from
    `Assets/task-keys.json` and omitted when null or empty).
  - `traders[].tasks[].rewards[]` (`TaskRewardDto`): includes optional `findInRaid` and `targetTaskId` alongside
    `targetTraderId`, `standingDelta`, `standingValue`, `sourceItemTpl`, and `stage`.
  - `TaskConditionNodeDto`: `targetTaskId` is emitted strictly when `conditionType == "Quest"`; optional `killTargets`
    emits structured bot-role/target tokens on `Kills`/`Shots` nodes.
  - `TaskLinkDtoV2` (`leadsTo`, `unlockedBy`, `linkedOtherTraderTasks`): includes optional `availableAfterSecondsMax`
    when EFT `dispersion` defines a randomized unlock window (`> availableAfterSeconds`), and supports
    `"OnAcceptCompleteOrFail"` (`[2, 4, 5]`).
  - Condition nodes may carry a `TaskRaidConstraintsDto` in `raidConstraints`. Optional fields include `bodyParts`,
    `weaponCalibers`, `healthEffects`, `distanceMin` and `distanceMax` (each `{ compareMethod, value }`),
    `exitStatuses`, `plantTimeSeconds`, and `oneSessionOnly`. Repeatable task objectives use the same DTO.
  - `traders[].tasks[].failRules[]` may include `counterThreshold`, the counter value that triggers the failure rule.
- **`GET /raidboard/api/meta`**:
  - `pmcLevelCumulativeXp`: array of cumulative PMC XP thresholds ordered by level (index `0` = level 1) for XP and
    level-milestone forecasting.
  - `fleaMarketMinLevel`, `traderPurchasesAreFir`, `tarkovTimeAcceleration`, and `serverTimeUtcMs`: global gameplay
    constants and server clock metadata for Tarkov time display and FiR/flea indicators.
  - `mapBossSpawns`: per-map boss spawn rates and escort data indexed from `LocationTable`.
  - `traders[].loyaltyThresholds`: array of `{ loyaltyLevel, minLevel, minSalesSum, minStanding }` objects per trader.
  - `maps[].exfils`: array of `MapExfilDto` objects (`exitName`, `displayName`, `passageRequirement`,
    `requiredItemTpl`, `requiredItemLabel`, `requiredItemCount`, `requiredSlot`, `requirementTip`, `requirements`,
    `isTransit`, `targetMapId`, `targetMapName`, `eligibleForPmc`, `eligibleForScav`) for concrete maps (empty array
    for synthetic map buckets).
  - `traderOffers`: dictionary keyed by item template ID (`string -> TraderItemOfferDto[]`) exposing live trader cash
    and barter offers (`assortId`, `itemTpl`, `traderId`, `traderName`, `loyaltyLevel`, `isBarter`, `costs`,
    `requiredTaskId?`, `requiredTaskStage?`, `buyRestrictionMax?`) filtered to tracked templates across tasks
    (including `requiredKeys`), Hideout upgrades, and Hideout production recipes (`endProductTpl` plus
    `Item`/`Tool`/`Resource` ingredients). `roubleEquivalent` gives the RUB equivalent for cash offers.
    `bundleItemTpl` and `bundleItemLabel` identify the parent item when a mod is sold as part of a bundle.
  - `itemHandbook`: dictionary keyed by tracked item template ID exposing handbook category icon metadata
    (`icon`, `iconUrl` pointing to `/raidboard/assets/handbook/{iconFile}`, and `priceRub`).
- **`GET /raidboard/api/status`**:
  - `profile`: includes `experience` (`long`, defaulting to `0`), `prestigeLevel`, `prestige` (tier metadata and icon
    URLs), `leagueRank` / `leagueRankName`, and `unlockedLocations`.
  - `tasks[].availableAfterUnlockUnix`: optional Unix timestamp in seconds (omitted when `null`) indicating when a
    delayed `AvailableAfter` (`9`) task becomes available.
  - `repeatableTasks`: optional array (omitted when `null`) of active/available repeatable tasks (`RepeatableTaskDto`
    with `taskId`, `category`, `traderId`, `traderName`, `title`, `status`, `endTimeUnix`, `xpReward`, `rewards`, and
    `objectives`).
- **`GET /raidboard/api/items`**:
  - `trackedTemplateCount`: count of tracked item templates across non-task-item task requirements (including
    `weaponAssembly`, curated task keys, and active repeatable tasks), Hideout upgrade `Item` requirements, and
    unlocked Hideout production recipes (`endProductTpl` plus `Item` and `Tool` ingredients).
  - `items[]` (`RequiredItemInventoryStackDto`): qualifier-aware inventory stack buckets. Includes optional
    `equippedCount` (integer omitted when `0`, tracking items currently worn in PMC equipment slots or attached to
    equipped weapons without counting backpack/rig pockets/stash cargo) and optional `carriedCount` (integer omitted
    when `0`, tracking items in carried PMC containers). `dogtagSide` identifies the dogtag's faction when known.
  - `cashBalances`: optional `{ rub, usd, eur }` totals for the selected profile.
  - `categoryCounts`: optional map (omitted when `null`) of required item category IDs to `{ total, fir }` inventory
    counts (`RequiredItemCategoryCountDto`), used for Gunsmith category checks.
  - `loadout`: optional `PmcLoadoutSnapshotDto` object (omitted when `null`) with `equippedWeapons`, `equippedGear`,
    `carriedItems`, `taskRaidItems`, and `taskStashItems` extracted from the selected PMC's equipped slots, carried
    containers, in-raid task pouch, and task stash. `carriedItems[]` (`CarriedLoadoutItemDto`) includes
    `inSpecialSlotCount` when the count of items in PMC special slots is nonzero.
  - `ownedKeys`: optional array of `OwnedKeyStatusDto` objects (omitted when `null`) summarizing tracked key and
    keycard counts. `inPouchCount`, `carriedCount`, and `inStashCount` count usable
    (`remainingUses == null || remainingUses > 0`) copies only; optional `pouchRemainingUses`,
    `carriedRemainingUses`, `stashRemainingUses`, and `exhaustedCount` report per-location key durability and
    `0/maxUses` dead copies alongside `remainingUses?` and `maxUses?`.
  - `itemsVersion`: SHA-256 hash over profile metadata, tracked template IDs, inventory `items` (including
    `equippedCount`, `carriedCount`, and `dogtagSide`), `categoryCounts`, the normalized `loadout` snapshot,
    `ownedKeys`, and `cashBalances`. These values trigger fresh snapshots when they change on conditional
    `?knownItemsVersion=` polls.
- **`GET /raidboard/api/hideout`**:
  - `generator`: optional `HideoutGeneratorStatusDto` reporting generator active state, fuel slot status, remaining
    burn time, and solar power efficiency multiplier.
  - `hideoutFirPolicy`: optional `"all_fir" | "mixed" | "non_fir"` string (omitted when `null`) summarizing whether
    non-currency Hideout upgrade item requirements require Found-in-Raid status.
  - `areas[].canUpgradeNow`: boolean indicating whether the station is idle and all `nextStage` requirements are met.
  - `areas[].completeTimeUnix`: optional Unix timestamp in seconds (omitted when `null`) populated while
    `isConstructing` is `true` and a positive completion time is present.
  - `areas[].nextStage.constructionTimeSeconds` / `areas[].upcomingStages[].constructionTimeSeconds`: optional
    integer construction duration in seconds (omitted when `null`).
  - `areas[].nextStage.requirements[].areaType` / `areas[].upcomingStages[].requirements[].areaType`: optional
    integer prerequisite station type ID (omitted when `null`) populated on `kind: "Area"` requirements.
  - `craftRecipes`: optional array of `HideoutCraftRecipeDto` objects (omitted when `null`) exposing
    non-continuous Hideout recipes (`recipeId`, `areaType`, `areaName`, `requiredAreaLevel`, `endProductTpl`,
    `endProductLabel`, `count`, `productionTimeSeconds`, `requiredTaskIds`, `ingredients`, `isLocked`, `isUnlocked`).
    Each `HideoutCraftIngredientDto` can include `inActiveCraftCount` for units committed to active crafts.
  - `activeCrafts`: optional array of `HideoutActiveCraftDto` objects (omitted when `null`) exposing in-progress and
    ready-to-collect Hideout crafts (`recipeId`, `areaType`, `areaName`, `endProductTpl`, `productLabel`, `count`,
    `startTimestampUnix`, `productionTimeSeconds`, `completeTimeUnix`, `isReadyToCollect`, `isContinuous`,
    `isScavCase`, `isCultistCircle`, `isPaused`, `remainingSeconds`).
- **`GET /raidboard/api/achievements`**:
  - Supports `?profileId=<id>` and conditional `?knownAchievementsVersion=<hash>` (`unchanged: true` when matching).
  - Full responses (`AchievementProgressResponseDto`) return `apiVersion`, `achievementsVersion`, `generatedAtUtc`,
    `profile`, `summary` (`AchievementProgressSummaryDto`: `total`, `unlocked`, `commonTotal`, `commonUnlocked`,
    `rareTotal`, `rareUnlocked`, `legendaryTotal`, `legendaryUnlocked`), and `achievements` (`AchievementEntryDto[]`
    with `achievementId`, `name`, `description`, `rarity`, `side`, `hidden`, `isCustom`, `index`, `imageUrl`,
    `isUnlocked`, `unlockedAtUnix`, `progressPercent`, `showConditions`, `showProgress`, `progressBarEnabled`,
    `conditions`, `rewards`, `isUnobtainable`). `isUnobtainable` marks achievements that cannot currently be earned.
