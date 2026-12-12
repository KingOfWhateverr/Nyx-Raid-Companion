# HTTP API

Quest Board endpoints are registered under `/questboard` via ASP.NET controllers in the SPT host. The common local
base URL is:

```text
https://127.0.0.1:6969/questboard
```

## Request conventions

- Send `Accept: application/json` for JSON responses.
- Send `Content-Type: application/json` when a POST includes a JSON body.
- JSON request bodies are limited to 1 MiB.
- GET requests are read-only. Options that rebuild indexes or write diagnostic files require POST; requesting
  those options with GET returns `400` and `post_required_for_mutation`.
- Responses containing live profile or index state use `Cache-Control: no-store`.
- Embedded SPA assets (`app.css`, `app.js`) use immutable caching with `ETag`; map banners, trader avatars, and
  achievement icons use public `ETag` / `Last-Modified` caching.
- All versioned HTTP API responses (`index`, `status`, `items`, `hideout`, `skills`, `achievements`) report the
  unified contract `apiVersion: "1.0.0"` (`QuestBoardVersions.ApiVersion`).

## Main routes

| Method | Route | Purpose |
| --- | --- | --- |
| GET | `/questboard` | Serve the Quest Board SPA HTML shell from embedded resources. |
| GET | `/questboard/ping` | Verify that the Quest Board routes are available. |
| GET | `/questboard/assets/app.css` | Read the embedded Quest Board CSS bundle (alias: `/questboard/css/site.css`). |
| GET | `/questboard/assets/app.js` | Read the embedded Quest Board JavaScript bundle (alias: `/questboard/js/{asset}` for `app.js`). |
| GET | `/questboard/assets/map-banner/{mapId}` | Read a configured map banner asset. |
| GET | `/questboard/assets/trader-avatar/{traderId}` | Read a configured trader avatar asset. |
| GET | `/questboard/assets/achievement-icon/{achievementId}` | Read a configured achievement icon asset. |
| GET | `/questboard/api/meta` | Read UI metadata (`modVersion`, `indexVersion`, `localeCode`, `indexState`, `collectorQuestId`, `pmcLevelCumulativeXp`, `traders`, `maps`, `specialItemTpls`, `traderOffers`). |
| GET/POST | `/questboard/api/index` | Read the tree-shaped quest index (`apiVersion: "1.0.0"`). POST is required for `rebuild`. |
| POST | `/questboard/api/admin/rebuild` | Invalidate catalog/snapshot caches and start a background index rebuild (`202 Accepted`). |
| GET | `/questboard/api/admin/rebuild/status` | Read index rebuild state. |
| GET | `/questboard/api/profiles` | Read available profiles and the selected profile. |
| GET | `/questboard/api/status/version` | Read the current quest status version. |
| GET | `/questboard/api/status` | Read quest progress for the selected profile (supports `?knownStatusVersion=`). |
| GET | `/questboard/api/items/version` | Read selected-profile required-item inventory metadata (`itemsVersion` and `trackedTemplateCount`). |
| GET | `/questboard/api/items` | Read qualifier-aware selected-profile inventory stacks, optional category counts, and optional live PMC loadout/quest-pouch state (supports `?knownItemsVersion=`). |
| GET | `/questboard/api/hideout/version` | Read the current hideout progress version. |
| GET | `/questboard/api/hideout` | Read hideout progress for the selected profile (supports `?knownHideoutVersion=`). |
| GET | `/questboard/api/skills/version` | Read the current skill progress version. |
| GET | `/questboard/api/skills` | Read skill progress for the selected profile (supports `?knownSkillsVersion=`). |
| GET | `/questboard/api/achievements/version` | Read the current achievement progress version. |
| GET | `/questboard/api/achievements` | Read achievement catalog, summary counts, and live condition progress for the selected profile (supports `?knownAchievementsVersion=`). |
| GET/POST | `/questboard/api/settings/quest-visibility` | Read or update 3-state event (`auto`/`show`/`hide`) and Arena quest visibility settings. |
| GET/POST | `/questboard/api/settings/locale` | Read or update the active display locale across the 17 SPT languages. |
| GET/POST | `/questboard/api/settings/pins` | Read or update per-profile pinned quest IDs, Hideout targets, and craft IDs persisted in `data/pins.json`. |
| POST | `/questboard/api/settings/profile` | Persist the profile selected in the settings dropdown. Nyx keeps that selection until another profile is chosen manually; activity is used only to establish an initial fallback when the stored profile is unavailable. |

## Settings endpoints

### Quest visibility (`/questboard/api/settings/quest-visibility`)

- **GET** returns the configured modes (`christmasMode`, `halloweenMode`, `mortarStrikesMode`, `otherEventsMode` as
  `"auto"`, `"show"`, or `"hide"`, plus `showArenaQuests`), resolved `effective` flags (`christmas`, `halloween`,
  `mortarStrikes`, `otherEvents`, `arena`), live `sptState` (`automaticDetectionEnabled`, `christmasActive`,
  `halloweenActive`, `showNonSeasonalEventQuests`), and legacy compatibility booleans derived from `effective`.
- **POST** accepts `christmasMode`, `halloweenMode`, `mortarStrikesMode`, `otherEventsMode` (or legacy boolean keys)
  and `showArenaQuests`, saves `data/quest-visibility.json`, starts an async index rebuild (`settings.quest_visibility`),
  and returns `{ ok, kicked, ...snapshot }`. Invalid mode values return `400` (`invalid_visibility_mode`).

### Locale (`/questboard/api/settings/locale`)

- **GET** returns `ok`, `currentLocaleCode`, `availableLocaleCodes`, `enabledLocaleCodes` (all discovered SPT codes are
  enabled), and `languages` (`{ code, name }` entries discovered by `SptGlobalLocaleDiscovery` across SPT's 17 locales).
- **POST** accepts `{ "localeCode": "<code>" }`, validates via `SptGlobalLocaleDiscovery`, persists `data/locale.json`,
  refreshes `SptLocaleCatalog`, invalidates `TraderQuestAssortUnlockIndex`, `TraderQuestServiceUnlockIndex`,
  `HideoutQuestProductionUnlockIndex`, `SptTraderAssortOfferCatalog`, and `SptAchievementCatalog`, clears
  `QuestBoardSnapshotCache`, and triggers an async index rebuild (`settings.locale`), returning
  `{ ok: true, localeCode, kicked }`. Unsupported codes return `400` (`unsupported_locale`).

### Admin rebuild (`/questboard/api/admin/rebuild` & `/status`)

- **POST `/questboard/api/admin/rebuild`** invalidates `HideoutCatalogFileService`, `HideoutProductionCatalogFileService`,
  `SptTraderAssortOfferCatalog`, and `SptAchievementCatalog`, clears `QuestBoardSnapshotCache`, kicks off an async
  index rebuild (`"manual"`), and returns `202` with `{ ok: true, started, state }`.
- **GET `/questboard/api/admin/rebuild/status`** returns `{ ok: true, state }` (`Cache-Control: no-store`).

### Pinned quests, Hideout stages, and crafts (`/questboard/api/settings/pins`)

- **GET** accepts an optional `?profileId=<id>` query parameter (defaulting to the resolved selected profile) and
  returns `{ ok: true, profileId, pinnedQuestIds, pinnedHideoutTargets, pinnedCraftIds }` (`Cache-Control: no-store`).
- **POST** accepts `{ "pinnedQuestIds"?: string[], "pinnedHideoutTargets"?: string[], "pinnedCraftIds"?: string[],
  "profileId"?: string }` (defaulting `profileId` to the resolved selected profile when omitted; at least one of
  `pinnedQuestIds`, `pinnedHideoutTargets`, or `pinnedCraftIds` must be supplied, and omitting any array preserves the
  existing list for that profile). `pinnedQuestIds` and `pinnedCraftIds` are trimmed and deduplicated
  case-insensitively (capped at 500 per profile); `pinnedHideoutTargets` accept `"<areaType>:<level>"` strings
  (`areaType >= 0`, `level >= 1`), trimmed, normalized, deduplicated, and capped at 500 per profile. Persists
  `data/pins.json` and returns `{ ok: true, profileId, pinnedQuestIds, pinnedHideoutTargets, pinnedCraftIds }`. Invalid
  JSON (`invalid_json`), invalid `pinnedQuestIds` or missing all three arrays (`invalid_pinned_quest_ids`), invalid
  `pinnedHideoutTargets` (`invalid_pinned_hideout_targets`), invalid `pinnedCraftIds` (`invalid_pinned_craft_ids`), or
  an unresolved profile (`no_profile_selected`) return `400`.

### Client settings backup (`nyxs-quest-tracker-backup` v1)

The **Settings** tab provides a portable client-side JSON export/import (`nyxs-quest-tracker-backup`, version `1`) for
backing up and restoring Quest Board UI preferences, profile pins (syncing via `/questboard/api/settings/pins`), and
optional per-quest notes (syncing via `/questboard/api/settings/notes`).

### Per-quest notes (`/questboard/api/settings/notes`)

- **GET** accepts an optional `?profileId=<id>` query parameter (defaulting to the resolved selected profile) and
  returns `{ ok: true, profileId, notes }` (`Record<string, string>`, `Cache-Control: no-store`).
- **POST** accepts either a single-quest update `{ "questId": string, "note"?: string | null, "profileId"?: string }`
  (trimmed, capped at `1000` characters; blank or `null` deletes the note) or a bulk map replacement
  `{ "notes": Record<string, string>, "profileId"?: string }` (up to `500` notes per profile, used by Settings backup
  restore). Persists `data/notes.json` and returns `{ ok: true, profileId, notes }`. Invalid JSON (`invalid_json`),
  invalid `questId` (`invalid_quest_id`), invalid `note` (`invalid_note`), invalid `notes` map (`invalid_notes_map`), or
  an unresolved profile (`no_profile_selected`) return `400`.

## Additive response fields

Recent progression, raid-prep, and item-planning endpoints expose additive fields while keeping existing shapes
compatible:

- **`GET /questboard/api/index`**:
  - `traders[].quests[].requiredKeys`: optional array of `QuestKeyRequirementDto` (`templateId`, `label`, `mapId`,
    `room`, `optional?`; omitted when null/empty) mapped from `Assets/quest-keys.json`.
- **`GET /questboard/api/meta`**:
  - `pmcLevelCumulativeXp`: array of cumulative PMC XP thresholds ordered by level (index `0` = level 1) for XP and
    level-milestone forecasting.
  - `traders[].loyaltyThresholds`: array of `{ loyaltyLevel, minLevel, minSalesSum, minStanding }` objects per trader.
  - `maps[].exfils`: array of `MapExfilDto` objects (`exitName`, `displayName`, `passageRequirement`,
    `requiredItemTpl`, `requiredItemLabel`, `requiredItemCount`, `requiredSlot`, `requirementTip`, `eligibleForPmc`)
    for concrete maps (empty array for synthetic map buckets).
  - `traderOffers`: dictionary keyed by item template ID (`string -> TraderItemOfferDto[]`) exposing live trader cash
    and barter offers (`assortId`, `itemTpl`, `traderId`, `traderName`, `loyaltyLevel`, `isBarter`, `costs`,
    `requiredQuestId?`, `requiredQuestStage?`, `buyRestrictionMax?`) filtered to tracked templates across quests
    (including `requiredKeys`), Hideout upgrades, and Hideout production recipes (`endProductTpl` plus
    `Item`/`Tool`/`Resource` ingredients).
- **`GET /questboard/api/status`**:
  - `profile.experience`: selected profile's cumulative PMC experience (`long`, defaulting to `0`).
  - `quests[].availableAfterUnlockUnix`: optional Unix timestamp in seconds (omitted when `null`) indicating when a
    time-gated `AvailableAfter` (`9`) quest becomes available.
  - `repeatableQuests`: optional array (omitted when `null`) of active/available repeatable quests (`RepeatableQuestDto`
    with `questId`, `category`, `traderId`, `traderName`, `title`, `status`, `endTimeUnix`, `xpReward`, `rewards`, and
    `objectives`).
- **`GET /questboard/api/items`** (and `itemsVersion` / `trackedTemplateCount` via `/questboard/api/items/version`):
  - `trackedTemplateCount`: count of tracked item templates across non-quest-item quest requirements (including
    `weaponAssembly`, curated quest keys, and active repeatable quests), Hideout upgrade `Item` requirements, and
    unlocked Hideout production recipes (`endProductTpl` plus `Item` and `Tool` ingredients).
  - `items[]` (`RequiredItemInventoryStackDto`): qualifier-aware inventory stack buckets. Includes optional
    `equippedCount` (integer omitted when `0`), tracking items currently worn in PMC equipment slots or attached to
    equipped weapons without counting backpack/rig pockets/stash cargo.
  - `categoryCounts`: optional map (omitted when `null`) of required item category IDs to `{ total, fir }` inventory
    counts (`RequiredItemCategoryCountDto`), used for Gunsmith category checks.
  - `loadout`: optional `PmcLoadoutSnapshotDto` object (omitted when `null`) with `equippedWeapons`, `equippedGear`,
    `carriedItems`, `questRaidItems`, and `questStashItems` extracted from the selected PMC's equipped slots, carried
    containers, in-raid quest pouch, and quest stash.
  - `ownedKeys`: optional array of `OwnedKeyStatusDto` objects (omitted when `null`) summarizing tracked key and
    keycard counts (`inPouchCount`, `inStashCount`, `carriedCount`, `remainingUses?`, `maxUses?`).
  - `itemsVersion`: SHA-256 hash over profile metadata, tracked template IDs, inventory `items` (including
    `equippedCount`), `categoryCounts`, the canonicalized `loadout` snapshot (including equipped weapons/mods, gear,
    carried containers, `questRaidItems`, and `questStashItems`), and `ownedKeys` so loadout, key placement, key-use,
    or quest-pouch edits trigger fresh snapshots on conditional `?knownItemsVersion=` polls.
- **`GET /questboard/api/hideout`** (and `hideoutVersion` via `/questboard/api/hideout/version`):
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
    `endProductLabel`, `count`, `productionTimeSeconds`, `requiredQuestIds`, `ingredients`).
  - `activeCrafts`: optional array of `HideoutActiveCraftDto` objects (omitted when `null`) exposing in-progress and
    ready-to-collect Hideout crafts (`recipeId`, `areaType`, `areaName`, `endProductTpl`, `productLabel`, `count`,
    `startTimestampUnix`, `productionTimeSeconds`, `completeTimeUnix`, `isReadyToCollect`, `isContinuous`,
    `isScavCase`, `isCultistCircle`).
- **`GET /questboard/api/achievements`** (and `achievementsVersion` via `/questboard/api/achievements/version`):
  - Supports `?profileId=<id>` and conditional `?knownAchievementsVersion=<hash>` (`unchanged: true` when matching).
  - Full responses (`AchievementProgressResponseDto`) return `apiVersion`, `achievementsVersion`, `generatedAtUtc`,
    `profile`, `summary` (`AchievementProgressSummaryDto`: `total`, `unlocked`, `commonTotal`, `commonUnlocked`,
    `rareTotal`, `rareUnlocked`, `legendaryTotal`, `legendaryUnlocked`), and `achievements` (`AchievementEntryDto[]`
    with `achievementId`, `name`, `description`, `rarity`, `side`, `hidden`, `isCustom`, `index`, `imageUrl`,
    `isUnlocked`, `unlockedAtUnix`, `progressPercent`, `showConditions`, `showProgress`, `progressBarEnabled`,
    `conditions`, `rewards`).
