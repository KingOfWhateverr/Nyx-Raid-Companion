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
- Embedded SPA assets (`app.css`, `app.js`) use immutable caching with `ETag`; map banners and trader avatars use
  public `ETag` / `Last-Modified` caching.

## Main routes

| Method | Route | Purpose |
| --- | --- | --- |
| GET | `/questboard` | Serve the Quest Board SPA HTML shell from embedded resources. |
| GET | `/questboard/ping` | Verify that the Quest Board routes are available. |
| GET | `/questboard/assets/app.css` | Read the embedded Quest Board CSS bundle (alias: `/questboard/css/site.css`). |
| GET | `/questboard/assets/app.js` | Read the embedded Quest Board JavaScript bundle (alias: `/questboard/js/{asset}` for `app.js`). |
| GET | `/questboard/assets/map-banner/{mapId}` | Read a configured map banner asset. |
| GET | `/questboard/assets/trader-avatar/{traderId}` | Read a configured trader avatar asset. |
| GET | `/questboard/api/meta` | Read UI metadata (`modVersion`, `indexVersion`, `localeCode`, `indexState`, `collectorQuestId`, `pmcLevelCumulativeXp`, `traders`, `maps`, `specialItemTpls`). |
| GET/POST | `/questboard/api/index` | Read the tree-shaped quest index (`apiVersion: "2"`). POST is required for `rebuild` or `file`/`writeFile`. |
| GET/POST | `/questboard/api/v1/index` | Read the flat v1 quest index. POST is required for `rebuild`. |
| POST | `/questboard/api/admin/rebuild` | Start a background index rebuild. |
| GET | `/questboard/api/admin/rebuild/status` | Read index rebuild state. |
| GET | `/questboard/api/profiles` | Read available profiles and the selected profile. |
| GET | `/questboard/api/status/version` | Read the current quest status version. |
| GET | `/questboard/api/status` | Read quest progress for the selected profile. |
| GET | `/questboard/api/items/version` | Read selected-profile required-item inventory metadata (`itemsVersion` includes loadout and quest-pouch state). |
| GET | `/questboard/api/items` | Read qualifier-aware selected-profile inventory stacks, optional category counts, and optional live PMC loadout/quest-pouch state. |
| GET | `/questboard/api/hideout/version` | Read the current hideout progress version. |
| GET | `/questboard/api/hideout` | Read hideout progress for the selected profile. |
| GET | `/questboard/api/skills/version` | Read the current skill progress version. |
| GET | `/questboard/api/skills` | Read skill progress for the selected profile. |
| GET/POST | `/questboard/api/settings/quest-visibility` | Read or update 3-state event (`auto`/`show`/`hide`) and Arena quest visibility settings. |
| GET/POST | `/questboard/api/settings/locale` | Read or update the active display locale across the 17 SPT languages. |
| GET/POST | `/questboard/api/settings/pins` | Read or update per-profile pinned quest IDs and Hideout targets persisted in `data/pins.json`. |
| POST | `/questboard/api/settings/profile` | Persist the profile selected in the settings dropdown. Nyx keeps that selection until another profile is chosen manually; activity is used only to establish an initial fallback when the stored profile is unavailable. |

Debug routes are registered and return `200` only when `enableDebugEndpoints` is `true` in the runtime settings file
(`data/settings.json`); otherwise they return `404`. Debug options that write files also require POST. The debug
routes are:

- `GET/POST /questboard/debug/raw-quest-db`
- `GET/POST /questboard/debug/location-hints`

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
  refreshes `SptLocaleCatalog`, invalidates `TraderQuestAssortUnlockIndex`, `TraderQuestServiceUnlockIndex`, and
  `HideoutQuestProductionUnlockIndex`, clears `QuestBoardSnapshotCache`, and triggers an async index rebuild
  (`settings.locale`), returning `{ ok: true, localeCode, kicked }`. Unsupported codes return `400`
  (`unsupported_locale`).

### Pinned quests and Hideout stages (`/questboard/api/settings/pins`)

- **GET** accepts an optional `?profileId=<id>` query parameter (defaulting to the resolved selected profile) and
  returns `{ ok: true, profileId, pinnedQuestIds, pinnedHideoutTargets }` (`Cache-Control: no-store`).
- **POST** accepts `{ "pinnedQuestIds"?: string[], "pinnedHideoutTargets"?: string[], "profileId"?: string }`
  (defaulting `profileId` to the resolved selected profile when omitted; at least one of `pinnedQuestIds` or
  `pinnedHideoutTargets` must be supplied, and omitting one preserves the existing list for that profile).
  `pinnedQuestIds` are trimmed and deduplicated case-insensitively (capped at 500 per profile);
  `pinnedHideoutTargets` accept `"<areaType>:<level>"` strings (`areaType >= 0`, `level >= 1`), trimmed, normalized,
  deduplicated, and capped at 500 per profile. Persists `data/pins.json` and returns
  `{ ok: true, profileId, pinnedQuestIds, pinnedHideoutTargets }`. Invalid JSON (`invalid_json`), invalid
  `pinnedQuestIds` or missing both arrays (`invalid_pinned_quest_ids`), invalid `pinnedHideoutTargets`
  (`invalid_pinned_hideout_targets`), or an unresolved profile (`no_profile_selected`) return `400`.

## Additive response fields

Recent progression, raid-prep, and item-planning endpoints expose additive fields while keeping existing shapes
compatible:

- **`GET /questboard/api/meta`**:
  - `pmcLevelCumulativeXp`: array of cumulative PMC XP thresholds ordered by level (index `0` = level 1) for XP and
    level-milestone forecasting.
  - `traders[].loyaltyThresholds`: array of `{ loyaltyLevel, minLevel, minSalesSum, minStanding }` objects per trader.
- **`GET /questboard/api/status`**:
  - `profile.experience`: selected profile's cumulative PMC experience (`long`, defaulting to `0`).
  - `quests[].availableAfterUnlockUnix`: optional Unix timestamp in seconds (omitted when `null`) indicating when a
    time-gated `AvailableAfter` (`9`) quest becomes available.
  - `repeatableQuests`: optional array (omitted when `null`) of active/available repeatable quests (`RepeatableQuestDto`
    with `questId`, `category`, `traderId`, `traderName`, `title`, `status`, `endTimeUnix`, `xpReward`, `rewards`, and
    `objectives`).
- **`GET /questboard/api/items`** (and `itemsVersion` via `/questboard/api/items/version`):
  - `categoryCounts`: optional map (omitted when `null`) of required item category IDs to `{ total, fir }` inventory
    counts (`RequiredItemCategoryCountDto`), used for Gunsmith category checks.
  - `loadout`: optional `PmcLoadoutSnapshotDto` object (omitted when `null`) with `equippedWeapons`, `equippedGear`,
    `carriedItems`, `questRaidItems`, and `questStashItems` extracted from the selected PMC's equipped slots, carried
    containers, in-raid quest pouch, and quest stash.
  - `itemsVersion`: SHA-256 hash over profile metadata, tracked template IDs, inventory `items`, `categoryCounts`, and
    the canonicalized `loadout` snapshot (including equipped weapons/mods, gear, carried containers, `questRaidItems`,
    and `questStashItems`) so loadout or quest-pouch edits trigger fresh snapshots on conditional `?knownItemsVersion=`
    polls.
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
