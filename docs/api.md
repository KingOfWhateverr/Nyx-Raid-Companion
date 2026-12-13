# HTTP API

Raid Board endpoints are registered under `/raidboard` via ASP.NET controllers in the SPT host. The common local
base URL is:

```text
https://127.0.0.1:6969/raidboard
```

## Request conventions

- Send `Accept: application/json` for JSON responses.
- Send `Content-Type: application/json` when a POST includes a JSON body.
- JSON request bodies are limited to 1 MiB.
- GET requests are read-only. Options that rebuild indexes or write diagnostic files require POST; requesting
  those options with GET returns `400` and `post_required_for_mutation`.
- Responses containing live profile or index state use `Cache-Control: no-store`.
- Embedded SPA assets (`app.css`, `app.js`) and resolved asset endpoints (`tasks`, `handbook`, `factions`, `hideout`)
  use immutable caching with `ETag`; map banners, trader avatars, and achievement icons use public `ETag` /
  `Last-Modified` caching.
- All versioned HTTP API responses (`index`, `status`, `items`, `hideout`, `skills`, `achievements`) report the
  unified contract `apiVersion: "1.1.0"` (`RaidBoardVersions.ApiVersion`).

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
| GET | `/raidboard/assets/tasks/{taskId}` | Read a task image asset resolved by `TaskImageResolver`. |
| GET | `/raidboard/assets/handbook/{iconFile}` | Read a handbook category icon asset resolved by `HandbookAssetAndPriceCatalog`. |
| GET | `/raidboard/assets/factions/{side}` | Read a PMC faction crest asset (`usec` or `bear`) resolved by `TaskImageResolver`. |
| GET | `/raidboard/assets/hideout/{iconName}` | Read a hideout station or module icon asset resolved by `HandbookAssetAndPriceCatalog`. |
| GET | `/raidboard/api/meta` | Read UI metadata (`modVersion`, `indexVersion`, `localeCode`, `indexState`, `collectorTaskId`, `pmcLevelCumulativeXp`, `traders`, `maps`, `specialItemTpls`, `traderOffers`, `itemHandbook`). |
| GET | `/raidboard/api/index` | Read the tree-shaped task index (`apiVersion: "1.1.0"`). |
| POST | `/raidboard/api/admin/rebuild` | Invalidate catalog/snapshot caches and start a background index rebuild (`202 Accepted`). |
| GET | `/raidboard/api/admin/rebuild/status` | Read index rebuild state. |
| GET | `/raidboard/api/profiles` | Read available profiles and the selected profile. |
| GET | `/raidboard/api/versions?profileId=...` | Read the unified profile and index version tokens. |
| GET | `/raidboard/api/status` | Read task progress for the selected profile (supports `?knownStatusVersion=`). |
| GET | `/raidboard/api/items` | Read qualifier-aware selected-profile inventory stacks, optional category counts, and optional live PMC loadout/task-pouch state (supports `?knownItemsVersion=`). |
| GET | `/raidboard/api/hideout` | Read hideout progress for the selected profile (supports `?knownHideoutVersion=`). |
| GET | `/raidboard/api/skills` | Read skill progress for the selected profile (supports `?knownSkillsVersion=`). |
| GET | `/raidboard/api/achievements` | Read achievement catalog, summary counts, and live condition progress for the selected profile (supports `?knownAchievementsVersion=`). |
| GET/POST | `/raidboard/api/settings/task-visibility` | Read or update 3-state event (`auto`/`show`/`hide`) and Arena task visibility settings. |
| GET/POST | `/raidboard/api/settings/locale` | Read or update the active display locale across the 17 SPT languages. |
| GET/POST | `/raidboard/api/settings/pins` | Read or update per-profile pinned task IDs, Hideout targets, and craft IDs persisted in `data/pins.json`. |
| GET/POST | `/raidboard/api/settings/notes` | Read or update per-profile personal task notes persisted in `data/notes.json`. |
| POST | `/raidboard/api/settings/profile` | Persist the profile selected in the settings dropdown. Nyx keeps that selection until another profile is chosen manually; activity is used only to establish an initial fallback when the stored profile is unavailable. |

## Version polling

`GET /raidboard/api/versions?profileId=<id>` returns `RaidBoardVersionsResponseDto` with `apiVersion`,
`indexVersion`, `profileId`, `statusVersion`, `itemsVersion`, `hideoutVersion`, `skillsVersion`, and
`achievementsVersion`. Domain endpoints also accept their corresponding `known*Version` query parameter and return
`unchanged: true` when it matches.

## Settings endpoints

### Task visibility (`/raidboard/api/settings/task-visibility`)

- **GET** returns the configured modes (`christmasMode`, `halloweenMode`, `mortarStrikesMode`, `otherEventsMode` as
  `"auto"`, `"show"`, or `"hide"`, plus `showArenaTasks`), resolved `effective` flags (`christmas`, `halloween`,
  `mortarStrikes`, `otherEvents`, `arena`), and live `sptState` (`automaticDetectionEnabled`, `christmasActive`,
  `halloweenActive`, `showNonSeasonalEventTasks`).
- **POST** accepts `christmasMode`, `halloweenMode`, `mortarStrikesMode`, `otherEventsMode`, and `showArenaTasks`
  (accepting legacy `showArenaQuests` as an input alias), saves `data/task-visibility.json`, starts an async index
  rebuild (`settings.task_visibility`), and returns `{ ok, kicked, ...snapshot }`. Invalid mode values return `400`
  (`invalid_visibility_mode`).
- The HTTP contract accepts v2 mode fields; `TaskVisibilityStore` auto-migrates v1 disk settings and legacy
  `data/quest-visibility.json` files to `data/task-visibility.json`.

### Locale (`/raidboard/api/settings/locale`)

- **GET** returns `ok`, `currentLocaleCode`, `availableLocaleCodes`, `enabledLocaleCodes` (all discovered SPT codes are
  enabled), and `languages` (`{ code, name }` entries discovered by `SptGlobalLocaleDiscovery` across SPT's 17 locales).
- **POST** accepts `{ "localeCode": "<code>" }`, validates via `SptGlobalLocaleDiscovery`, persists `data/locale.json`,
  refreshes `SptLocaleCatalog`, invalidates `TraderTaskAssortUnlockIndex`, `TraderTaskServiceUnlockIndex`,
  `HideoutTaskProductionUnlockIndex`, `SptTraderAssortOfferCatalog`, and `SptAchievementCatalog`, clears
  `RaidBoardSnapshotCache`, and triggers an async index rebuild (`settings.locale`), returning
  `{ ok: true, localeCode, kicked }`. Unsupported codes return `400` (`unsupported_locale`).

### Admin rebuild (`/raidboard/api/admin/rebuild` & `/status`)

- **POST `/raidboard/api/admin/rebuild`** invalidates `HideoutCatalogFileService`, `HideoutProductionCatalogFileService`,
  `SptTraderAssortOfferCatalog`, and `SptAchievementCatalog`, clears `RaidBoardSnapshotCache`, kicks off an async
  index rebuild (`"manual"`), and returns `202` with `{ ok: true, started, state }`.
- **GET `/raidboard/api/admin/rebuild/status`** returns `{ ok: true, state }` (`Cache-Control: no-store`).

### Pinned tasks, Hideout stages, and crafts (`/raidboard/api/settings/pins`)

- **GET** accepts an optional `?profileId=<id>` query parameter (defaulting to the resolved selected profile) and
  returns `{ ok: true, profileId, pinnedTaskIds, pinnedHideoutTargets, pinnedCraftIds }` (`Cache-Control: no-store`).
- **POST** accepts `{ "pinnedTaskIds"?: string[], "pinnedHideoutTargets"?: string[], "pinnedCraftIds"?: string[],
  "profileId"?: string }` (accepting legacy `pinnedQuestIds` as an input alias; defaulting `profileId` to the resolved
  selected profile when omitted; at least one of `pinnedTaskIds`, `pinnedHideoutTargets`, or `pinnedCraftIds` must be
  supplied, and omitting any array preserves the existing list for that profile). `pinnedTaskIds` and `pinnedCraftIds`
  are trimmed and deduplicated case-insensitively (capped at 500 per profile); `pinnedHideoutTargets` accept
  `"<areaType>:<level>"` strings (`areaType >= 0`, `level >= 1`), trimmed, normalized, deduplicated, and capped at 500
  per profile. Persists `data/pins.json` and returns
  `{ ok: true, profileId, pinnedTaskIds, pinnedHideoutTargets, pinnedCraftIds }`. Invalid JSON (`invalid_json`), invalid
  `pinnedTaskIds` or missing all three arrays (`invalid_pinned_task_ids`), invalid `pinnedHideoutTargets`
  (`invalid_pinned_hideout_targets`), invalid `pinnedCraftIds` (`invalid_pinned_craft_ids`), or an unresolved profile
  (`no_profile_selected`) return `400`.

### Client settings backup (`nyx-raid-companion-backup` v2)

The **Settings** tab provides a portable client-side JSON export/import (`nyx-raid-companion-backup`, version `2`
export with backward-compatible version `1` import) for backing up and restoring Raid Board UI preferences, profile
pins (syncing via `/raidboard/api/settings/pins`), and optional per-task notes (syncing via
`/raidboard/api/settings/notes`).

### Per-task notes (`/raidboard/api/settings/notes`)

- **GET** accepts an optional `?profileId=<id>` query parameter (defaulting to the resolved selected profile) and
  returns `{ ok: true, profileId, notes }` (`Record<string, string>`, `Cache-Control: no-store`).
- **POST** accepts either a single-task update `{ "taskId": string, "note"?: string | null, "profileId"?: string }`
  (accepting legacy `questId` as an input alias; trimmed, capped at `1000` characters; blank or `null` deletes the note)
  or a bulk map replacement `{ "notes": Record<string, string>, "profileId"?: string }` (up to `500` notes per profile,
  used by Settings backup restore). Persists `data/notes.json` and returns `{ ok: true, profileId, notes }`. Invalid
  JSON (`invalid_json`), invalid `taskId` (`invalid_task_id`), invalid `note` (`invalid_note`), invalid `notes` map
  (`invalid_notes_map`), or an unresolved profile (`no_profile_selected`) return `400`.

## Additive response fields

Recent progression, raid-prep, and item-planning endpoints expose additive fields while keeping existing shapes
compatible:

- **`GET /raidboard/api/index`**:
  - `traders[].tasks[].requiredKeys`: optional array of `TaskKeyRequirementDto` (`templateId`, `label`, `mapId`, `room`,
    `optional?`; omitted when null/empty) mapped from `Assets/task-keys.json`.
- **`GET /raidboard/api/meta`**:
  - `pmcLevelCumulativeXp`: array of cumulative PMC XP thresholds ordered by level (index `0` = level 1) for XP and
    level-milestone forecasting.
  - `traders[].loyaltyThresholds`: array of `{ loyaltyLevel, minLevel, minSalesSum, minStanding }` objects per trader.
  - `maps[].exfils`: array of `MapExfilDto` objects (`exitName`, `displayName`, `passageRequirement`,
    `requiredItemTpl`, `requiredItemLabel`, `requiredItemCount`, `requiredSlot`, `requirementTip`, `eligibleForPmc`)
    for concrete maps (empty array for synthetic map buckets).
  - `traderOffers`: dictionary keyed by item template ID (`string -> TraderItemOfferDto[]`) exposing live trader cash
    and barter offers (`assortId`, `itemTpl`, `traderId`, `traderName`, `loyaltyLevel`, `isBarter`, `costs`,
    `requiredTaskId?`, `requiredTaskStage?`, `buyRestrictionMax?`) filtered to tracked templates across tasks
    (including `requiredKeys`), Hideout upgrades, and Hideout production recipes (`endProductTpl` plus
    `Item`/`Tool`/`Resource` ingredients).
  - `itemHandbook`: dictionary keyed by tracked item template ID exposing handbook category icon metadata
    (`icon`, `iconUrl` pointing to `/raidboard/assets/handbook/{iconFile}`, and `priceRub`).
- **`GET /raidboard/api/status`**:
  - `profile.experience`: selected profile's cumulative PMC experience (`long`, defaulting to `0`).
  - `tasks[].availableAfterUnlockUnix`: optional Unix timestamp in seconds (omitted when `null`) indicating when a
    time-gated `AvailableAfter` (`9`) task becomes available.
  - `repeatableTasks`: optional array (omitted when `null`) of active/available repeatable tasks (`RepeatableTaskDto`
    with `taskId`, `category`, `traderId`, `traderName`, `title`, `status`, `endTimeUnix`, `xpReward`, `rewards`, and
    `objectives`).
- **`GET /raidboard/api/items`**:
  - `trackedTemplateCount`: count of tracked item templates across non-task-item task requirements (including
    `weaponAssembly`, curated task keys, and active repeatable tasks), Hideout upgrade `Item` requirements, and
    unlocked Hideout production recipes (`endProductTpl` plus `Item` and `Tool` ingredients).
  - `items[]` (`RequiredItemInventoryStackDto`): qualifier-aware inventory stack buckets. Includes optional
    `equippedCount` (integer omitted when `0`), tracking items currently worn in PMC equipment slots or attached to
    equipped weapons without counting backpack/rig pockets/stash cargo.
  - `categoryCounts`: optional map (omitted when `null`) of required item category IDs to `{ total, fir }` inventory
    counts (`RequiredItemCategoryCountDto`), used for Gunsmith category checks.
  - `loadout`: optional `PmcLoadoutSnapshotDto` object (omitted when `null`) with `equippedWeapons`, `equippedGear`,
    `carriedItems`, `taskRaidItems`, and `taskStashItems` extracted from the selected PMC's equipped slots, carried
    containers, in-raid task pouch, and task stash.
  - `ownedKeys`: optional array of `OwnedKeyStatusDto` objects (omitted when `null`) summarizing tracked key and
    keycard counts (`inPouchCount`, `inStashCount`, `carriedCount`, `remainingUses?`, `maxUses?`).
  - `itemsVersion`: SHA-256 hash over profile metadata, tracked template IDs, inventory `items` (including
    `equippedCount`), `categoryCounts`, the canonicalized `loadout` snapshot (including equipped weapons/mods, gear,
    carried containers, `taskRaidItems`, and `taskStashItems`), and `ownedKeys` so loadout, key placement, key-use, or
    task-pouch edits trigger fresh snapshots on conditional `?knownItemsVersion=` polls.
- **`GET /raidboard/api/hideout`**:
  - `hideoutFirPolicy`: optional `"all_fir" | "mixed" | "non_fir"` string (omitted when `null`) summarizing whether
    non-currency Hideout upgrade item requirements require Found-in-Raid status.
  - `areas[].canUpgradeNow`: boolean indicating whether the station is idle and all `nextStage` requirements are met.
  - `areas[].completeTimeUnix`: optional Unix timestamp in seconds (omitted when `null`) populated while
    `isConstructing` is `true` and a positive completion time is present.
  - `areas[].nextStage.constructionTimeSeconds` / `areas[].upcomingStages[].constructionTimeSeconds`: optional
    integer construction duration in seconds (omitted when `null`).
  - `areas[].nextStage.requirements[].areaType` / `areas[].upcomingStages[].requirements[].areaType`: optional
    integer prerequisite station type ID (omitted when `null`) populated on `kind: "Area"` requirements.
  - `craftRecipes`: optional array of `HideoutCraftRecipeDto` objects (omitted when `null`) exposing unlocked,
    non-continuous Hideout recipes (`recipeId`, `areaType`, `areaName`, `requiredAreaLevel`, `endProductTpl`,
    `endProductLabel`, `count`, `productionTimeSeconds`, `requiredTaskIds`, `ingredients`).
  - `activeCrafts`: optional array of `HideoutActiveCraftDto` objects (omitted when `null`) exposing in-progress and
    ready-to-collect Hideout crafts (`recipeId`, `areaType`, `areaName`, `endProductTpl`, `productLabel`, `count`,
    `startTimestampUnix`, `productionTimeSeconds`, `completeTimeUnix`, `isReadyToCollect`, `isContinuous`,
    `isScavCase`, `isCultistCircle`).
- **`GET /raidboard/api/achievements`**:
  - Supports `?profileId=<id>` and conditional `?knownAchievementsVersion=<hash>` (`unchanged: true` when matching).
  - Full responses (`AchievementProgressResponseDto`) return `apiVersion`, `achievementsVersion`, `generatedAtUtc`,
    `profile`, `summary` (`AchievementProgressSummaryDto`: `total`, `unlocked`, `commonTotal`, `commonUnlocked`,
    `rareTotal`, `rareUnlocked`, `legendaryTotal`, `legendaryUnlocked`), and `achievements` (`AchievementEntryDto[]`
    with `achievementId`, `name`, `description`, `rarity`, `side`, `hidden`, `isCustom`, `index`, `imageUrl`,
    `isUnlocked`, `unlockedAtUnix`, `progressPercent`, `showConditions`, `showProgress`, `progressBarEnabled`,
    `conditions`, `rewards`).
