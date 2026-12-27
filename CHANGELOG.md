# Changelog

All notable changes to Nyx Raid Companion are documented in this file.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [2.0.1] - 2026-12-27 (SPT `5.0.0`)

Project Fika `3.0.0` co-op & multi-user **Squad Task Progress** release alongside expanded **SPT `5.0.0`** mod
compatibility integrations (`~5.0.0`). Zero third-party DLL dependencies required.

### Project Fika 3.0.0 Co-op & Squad Task Progress

- **Project Fika 3.0.0 Co-op Foundation:** Added zero-dependency runtime detection for `FikaServer` (`MatchService` and
  `PresenceService`) supporting host players, remote LAN/VPN teammates, and dedicated headless hosts. Unified live raid
  state resolution across Fika matches (PMC and Scav character IDs, map transits, and headless status), SPT 5.0
  `ProfileActivityService`, and fallback raid state while automatically filtering out `UnitTest` headless accounts.
- **Per-Browser Isolation & Host-Only Guardrails:** Isolated selected PMC profile (`localStorage` + `?profile=`) and UI
  display language per browser for remote LAN/VPN clients without mutating the host's server-wide defaults, guarded
  host-only settings (`POST /api/admin/rebuild`, `settings/locale`, `settings/task-visibility`, and `settings/profile`)
  with `403 host_only_setting` while recognizing same-machine LAN/VPN host bindings, and upgraded server snapshot/index
  caches to 16-entry LRU pools for concurrent co-op polling.
- **Multi-User Squad Task Progress:** Added `GET /raidboard/api/squad` (up to 5 teammates, version-gated via
  `squadVersion` in `/api/versions` with zero extra network calls when solo) and squad overlays across Raid Prep,
  **In-Raid View**, and `Ctrl+K` Quick Search:
  - Single-line **Squad** selector bar with live Fika online dots, **My Tasks** / **Squad Overlap** map sorting, and
    `Squad +N` map badges (completely hidden on single-profile installs).
  - Shared task teammate chips, map-scoped pouch/stash key coverage (**Covered · Name (Pouch)** / **Name (Stash)**
    checking positive remaining key uses and alive in-raid status), deduplicated **Squadmates' Tasks** cards, collapsible
    **In-Raid View** squad task checklists, and `Ctrl+K` **Squad Needs** FiR item callouts across all 17 SPT languages
    (`1,458` keys per locale).

### SPT 5.0.0 Mod Compatibility Interfacing

- **Hideout Craft Modifier (`HCM 2.0.0`):** Added per-profile `ProfileScope.Views` recipe reader so live `/hcm` craft
  recipe, ingredient, duration, and quest-unlock edits sync immediately without restarting SPT.
- **VisitAPI Framework (`1.4.1`) & Astral Divide (`1.0.0`):** Indexed custom `VisitAPI` quest zones and enabled safe
  multi-segment quest/storyline pack banner routes (`/files/quest/icon/<Pack>/<Banner>.png`).
- **TimeGates (`1.1.0`):** Added in-place craft and storyline wait-gate checksums plus a live `ConfigChanged` listener
  so `/timegates` saves refresh Hideout, Story, and Task timers automatically.
- **TraderScarcity (`1.0.0`):** Added **Out of Stock** offer detection, localized badges across all 17 languages, stock
  priority sorting, and live trader resupply revision tracking.
- **Norvinsk Greenhouse (`0.10.3`):** Filtered synthetic `Gym` recipes out of the Crafting browser (while keeping
  Nutrition Unit crafts), fixed Generator-off pause detection for `needFuelForAllProductionTime` recipes, and surfaced
  live crop beds (`Greenhouse — Bed 1–6`), propagation bench runs, and `Greenhouse Lv.1–3` construction timers under
  **Current Crafts**.
- **QCAdjustments (`5.1.2`) & Add Missing Quest Weapon Requirements (`4.0.0`):** Synthesized localized kill-objective
  text when `DynamicLocale` replaces Gunsmith tasks (preventing hollow `0/0` Gunsmith cards), formatted `exUsec` /
  `pmcBot` role labels cleanly (`Rogues` / `Raiders`), and capped mega-expanded weapon/mod whitelists in inventory
  tracking and hover tooltips.
- **Screenshots & Docs:** Refreshed all 9 `1440×900` release screenshots in `docs/images/` and updated API and
  developer documentation.

## [2.0.0] - 2026-12-26 (SPT `5.0.0`)

First stable **SPT `5.0.0`** (`~5.0.0`) release of Nyx Raid Companion, promoting all `2.0.0-beta.1` through
`2.0.0-beta.3` features to `main`. SPT `4.1.x` players should continue using the `spt-4.1` branch (`v1.x`).

### Highlights Since `v1.0.0-beta.1`

- **EFT 1.0 Main Storyline Engine:** Tracks all 10 chapters, 4 endings (`Savior`, `Survivor`, `Debtor`, `Fallen`),
  Kerman's evidence board (`8/9` spare-margin tracking), 18 audio tapes, 4 decision forks, Terminal carry-in checklists,
  and side-task traps across a streamlined 3-tab Story view (**Chapters**, **Intel & Lore**, **Endings**).
- **Dedicated In-Raid View & Raid Prep Overhaul:** Compact PMC and Scav **In-Raid View** with session scratch
  checklist, extracts/transits, pouch key checks, sticky Pinned Loot rail, live trader barters, weapon-category badges,
  and scrollable weapon-mod popovers.
- **EFT 1.0 Task Tree, Crafting & Lookahead:** Loyalty-tier (`LL1`–`LL4`) Task Tree grouping, Focus DAGs with clickable
  LL/wave milestones, 1-screen **Kappa / Collector** checklist, dedicated **Crafting** tab with generator/active crafts
  and `Pin Craft` vs. `Pin Unlock`, and a 4-stop prerequisite-depth stash lookahead slider.
- **17-Language Audit, Branding & Release Pipeline:** Complete 17-locale translation audit (`1,434` keys per locale)
  with non-English and CJK layout safeguards, refreshed flat-vector logo thumbnail (`docs/images/forge-thumbnail.png`),
  GitHub-native [README.md](./README.md), and automated custom release pages with `CHANGELOG.md` fallback and
  VirusTotal scan links in `.github/workflows/release.yml`.

## [2.0.0-beta.3] - 2026-12-26 (SPT `5.0.0`)

Major Raid Prep, In-Raid View, Task Tree, Storyline, Crafting, Lookahead, Profile, and 17-language polish release
ahead of `2.0.0`.

### Dedicated In-Raid View & Raid Prep Overhaul

- **Dedicated In-Raid View:** Added a stripped-down **In-Raid View** built for a second monitor in both PMC and Scav
  modes, with active map tasks, extracts and transits, pouch key checks, a session-only scratch checklist, manual
  toggle, and automatic switching when a raid begins.
- **Raid Prep Overhaul:** Reworked Raid Prep chrome with a sticky **Pinned Loot** rail, map unlock indicators,
  deduplicated **Missing Keys**, live trader assort refreshes (updating alongside Fence instead of waiting on cached
  assorts), clean multi-weapon category badges with full hover lists, scrollable hover popovers for equipped weapon
  mods, and cleaner Gunsmith and kill-rule formatting.

### EFT 1.0 Task Tree, Focus DAGs & 1-Screen Kappa

- **Loyalty-Tier (`LL1`–`LL4`) Task Tree:** Indexed EFT 1.0 `questVariables` loyalty-tier pool metadata and grouped
  trader trees by `LL1`–`LL4` plus an ordered **Quest Chains & Cross-Trader** section. Clicking `LL1`–`LL4` or
  `Chains` smoothly pans and centers on that tier without hiding neighboring tiers, while clicking the active trader
  resets the view.
- **Focus DAG Milestones & Presets:** Added clickable Trader LL and wave milestone nodes upstream in Focus DAG paths,
  cross-trader Focus DAG presets for **Kappa**, **Lightkeeper**, **Gunsmith**, and **The Labyrinth**, smooth curved
  arrows without overshoot, and vertical wheel scrolling with click-and-drag panning.
- **1-Screen Kappa / Collector Checklist:** Consolidated all EFT 1.0 **Collector** requirements (`Level`, `7× LL4`,
  `Fence 3.0`, prerequisite tasks, and the expandable `44`-item FiR checklist) onto one view under **Profile ->
  Traders & Kappa**, and updated trader cards with inline rep progress and `Needs Rep` states.

### EFT 1.0 Storyline Redesign

- **3-Tab Story Layout:** Streamlined Story into **Chapters**, **Intel & Lore** (combining Kerman's Evidence Board,
  audio tapes, and advisories with a consolidated header), and **Endings**, with progressive evidence spoiler guards
  and clickable audio-tape jumps from chapter steps straight to **Intel & Lore**.
- **Chapter & Ending Polish:** Added chapter hero banners with segmented consequence progress bars, auto-collapsed
  completed and skipped steps, cleaner Decision Fork layouts, **Terminal** entry carry-in checklists, live
  `GlobalVariableValue` and `visibilityConditions` evaluation, **The Ticket** route switcher, ranked leading-ending
  fallback (`Savior -> Survivor -> Debtor -> Fallen`), and pinnable ending goals.

### Stash, Hideout, Crafting & Achievements

- **Hideout Crafting Tab:** Added a dedicated **Stash & Hideout -> Crafting** sub-tab showing generator status, active
  and ready-to-collect crafts, tool-first ingredient ordering with `TOOL` prefix badges, and separate **Pin Craft** vs.
  **Pin Unlock** tracking.
- **4-Step Lookahead Slider:** Replaced the binary stash lookahead toggle with a 4-stop slider (`Next Tier`, `+2 Steps`,
  `+3 Steps`, `Max Upgrade`) backed by prerequisite-depth calculation across Hideout stages, loyalty tiers, skills, and
  EFT 1.0 quest pools.
- **Hideout, Profile & Achievements Polish:** Added a **Total Items Needed** dropdown in Hideout, foldable **Prestige**
  progress ladder in **Profile -> Overview**, Gunsmith **Next Up** ordering, composable **Hide Locked** toggles across
  Hideout, Crafting (hiding empty station chips), and Achievements, pinnable achievements with clickable task-reward
  links, an **Archived / Unobtainable Achievements** filter in Settings, consistent rarity coloring (Rare = purple,
  Legendary = amber, Seasonal = pearlescent), and configurable **Auto-unpin completed objectives** (preserving
  standalone watched items).

### Themes, TopBar, Localization & Release Infrastructure

- **TopBar, Themes & Startup Shell:** Enforced single-line TopBar layout with default sub-tab reset on click, refined
  steel-gradient Dark and smooth cool slate-blue Light themes, added an instant zero-flash startup shell, and moved
  **Backup & Pins** under **Settings -> Advanced**.
- **Full 17-Language Audit & Layout Safeguards:** Audited and updated all 16 non-English SPT locales (`1,434` keys per
  locale with 100% key and placeholder parity), localized story advisories, fail triggers, Terminal item notes, Scav
  Run, and Tarkov Clock strings, and added `:not(:lang(en))` and CJK responsive layout safeguards.
- **CI, Contract Testing & VirusTotal Releases:** Added automated VirusTotal uploads and scan links to GitHub Release
  notes, golden C#-to-TypeScript wire-contract snapshot tests, full SPT DI container graph validation, Linux CI
  support, codebase readability cleanup, synchronized `docs/*.md`, refreshed v2 screenshots, and a polished
  GitHub-native [README.md](./README.md).

## [2.0.0-beta.2] - 2026-12-22 (SPT `5.0.0`)

Targets stable **SPT `5.0.0`** (`~5.0.0`) with deterministic Release builds, privacy hardening, and resilience fixes.

### SPT 5.0.0 Pinning, Naming & Release Hardening

- **Stable SPT `5.0.0` SDK:** Bumped `SPTushonka.*` references and lockfiles from `5.0.0-pre.202612220019` to stable
  `5.0.0`, and extended `scripts/validate-version-consistency.ps1` to validate all NuGet `packages.lock.json` pins.
- **Deterministic Privacy-Safe Release Binaries:** Enabled `<Deterministic>`, `<ContinuousIntegrationBuild>`, and
  `<PathMap>` on Release builds so compiled DLLs never embed local build-machine paths, backed by an automated PE path
  scan in `scripts/package-mod.ps1`.
- **Standardized Metadata & Naming:** Standardized author attribution to `KingOfWhateverr` and moved `ModGuid` to
  standard lowercase reverse-DNS (`com.kingofwhateverr.nyxraidcompanion`).
- **CI & Docs:** Upgraded GitHub Actions workflows to Node 24 actions (`checkout@v7`, `setup-dotnet@v6`,
  `setup-node@v7`, `upload-artifact@v7`, `action-gh-release@v3`), enabled archive validation on all CI runs, resolved
  the `glob@10.5.0` devDependency deprecation, and refreshed contributor/API/data-format docs.

### Resilience & UX Fixes

- **Store Retry Backoff & `503` Guards:** Added 5-second retry backoff on `PinnedTasksStore` and `TaskNotesStore` so
  corrupt or locked files do not hammer disk on polling, mapped `UnauthorizedAccessException` to `503` across all
  settings endpoints, and added cold-startup `503 index_unavailable_building` guards to `/raidboard/api/story/*`,
  `/api/hideout`, and `/api/achievements`.
- **Settings Diagnostics & Localization:** Redacted local user home paths from `rebuild.lastError` in **Copy
  Diagnostics**, fixed localized `"Failed"` rebuild state rendering across all 17 locales, and added watched item pin
  counts to the **Settings** pin summary.

## [2.0.0-beta.1] - 2026-12-22 (Branch `development-5.0` / SPT `5.0.0-pre`)

First public beta for SPT 5.0 (`5.0.0-pre.202612220019` / EFT 1.X). SPT 4.1.x users should continue using
`1.0.0-beta.1` from branch `spt-4.1`.

### EFT 1.0 Main Storyline Support

- **Storyline Engine & APIs (`/raidboard/api/story/index`, `/raidboard/api/story/status`):** Indexes all 10 EFT 1.0
  storyline chapters, 4 endings (`Savior`, `Survivor`, `Debtor`, `Fallen`), 12 `ConfirmationKey` points of no return
  across 4 decision forks, 9 Major + 36 Minor Mr. Kerman evidence items (`8/9` spare-margin tracking), 18 audio tapes
  with `mm:ss` subtitles, 451 journal notes, and 17 curated fail-point & tape-order advisories
  (`Assets/storyline-advisories.json`).
- **Dedicated Story View (`1`–`7` TopBar navigation):** Interactive `@dagrejs/dagre` ending decision graph, chapter step
  breakdown with pinned fail-point/tape-order alerts, Kerman evidence board, spoiler-guarded tape transcript viewer,
  live Watchlist, and **Safe Mode** (default) / **Full Ending Planner** toggle.
- **Cross-Board Story Integration:** Active Storyline map steps & pre-raid hazards in **Raid Prep**, Story item
  commitments & sell-safety across **Stash**, **Scav Run**, and **`Ctrl+K` Search**, side-task `storyImpacts` badges on
  conflicting tasks (*Choose Your Friends Wisely*, *Hangover*, *Make Amends*), and a Storyline summary card on
  **Profile -> Overview**.

### SPT 5.0 / EFT 1.X Progression & Database Parity

- **SPT 5.0 SDK (`5.0.0-pre.202612220019`):** Supports `WithheldQuests`, `RetiredQuests`, `HiddenVariableGates`,
  `SharedAssortUnlocks`, `QuestLocationUnlocks`, `FixedRepeatableQuests`, `questChains.json` metadata, and 5 new
  condition types (`CompletableItem`, `LocationTrigger`, `HasItem`, `SearchAndDestroy`, `PrestigeLevel`) + 3 reward
  types (`LocationUnlock`, `TraderDialogueUnlock`, internal `GlobalVariable` suppression).
- **Maps, Banners, Bosses & Transits:** Added `icebreaker`, `terminal`, `sandbox_start`, and `laboratory_dark` map
  identities; dynamic `LocationBase.Banners[0]` resolution (all 13 playable raid maps); Lighthouse `exUsecFree` Rogues
  and EFT 1.0 bosses; structured map transits; and refreshed `Assets/task-map-overrides.json` + `Assets/task-keys.json`.
- **Progression Overhauls:** EFT 1.0 Collector/Kappa readiness (`Level 40`, `7× LL4`, `Fence 3.0`, prerequisite tasks,
  `44` FIR items), **Gunsmith** + **Gunsmith Master** grouping, **Prestige 1–6** rewards & icons, deduplicated
  `customAchievements.json` + `Seasonal` rarity support, progressive trader unlocks, and Arena `LeagueRank` badge.

### Data Management & Reliability Hardening

- **Backend Cache & Persistence Resilience:** Live `StockRevision` / `CacheEpoch` invalidation for `/api/meta`, bounded
  multi-profile static caches, coalesced rebuild queue with post-commit invalidation, non-latching empty-cache
  protection, unified `/raidboard/api/versions` handler with profile-scoped `settingsVersion`, and corrupt settings
  store backoff & `IOException`/`UnauthorizedAccessException` guards.
- **Frontend Concurrency & Performance:** Rebuild polling auto-recovery, `refreshAllSeq` mutation race guards, rapid
  profile-switch rollback protection, case-insensitive Story/handbook/pin lookups, `storySpoilerMode` settings backup
  support, and mode-gated/single-source derived memoization.

### UI Overhaul, Performance & Security Polish

- **Tarkov Field Desk & Field Paper Themes:** Unified Dark and Light themes with desaturated trader colors, calmer
  top bar, redesigned Story view and collision-free decision DAG flowchart, Progressive Safe Mode spoiler curtain,
  Raid Prep Story briefing, and Locked Trader Briefing.
- **SPT 5.0 Localization Fixes:** Reads SPT 5.0 `quest.Localization` so all side-task objective descriptions and
  briefings resolve cleanly across all 17 locales, and localized all remaining `Settings` headings and labels
  (`1,145` keys per locale).
- **Algorithmic & Security Upgrades:** Single-solve `Ctrl+K` and `Required Items` keep verdicts, unified Edmonds-Karp
  bottleneck bipartite item allocator, single-pass `O(N)` PMC inventory location index, `O(1)` case-insensitive maps,
  full ancestor symlink/junction (`ReparsePoint`) checks on routed images, weak `ETag` caching on prestige icons, and
  locale-independent `"GaveToPrapor"` Story DAG branch resolution.
- **Documentation & Maintainer Walkthrough:** Streamlined [README.md](./README.md) and added
  [docs/architecture.md](./docs/architecture.md).

## [1.0.0-beta.1] - 2026-12-20 (Branch `4.1` / SPT `4.1.6` — Beta 1)

Promoted the beta candidate series to Beta 1.

### Active raid navigation

- Click the In Raid badge to open Raid Prep for the active map in PMC or Scav mode.
- Enable **Auto-switch to active raid map** in Appearance & General to jump there when a raid starts.
  This setting defaults to off and is included in settings backups.

## [1.0.0-bc.4] - 2026-12-20 (Branch `4.1` / SPT `4.1.6` — Beta Candidate 4)

### Raid Prep, Hideout, and Task Details

- Grouped identical plant-item requirements in Raid Prep and moved Map Extracts into Map Info.
- Used prerequisite station levels to determine which Hideout upgrades are available to plan.
- Collapsed long accepted-item lists, placed Briefing and Note controls together, and simplified Unlocks rows.
- Included item pins in settings backups while keeping older backups compatible.

## [1.0.0-bc.3] - 2026-12-20 (Branch `4.1` / SPT `4.1.6` — Beta Candidate 3)

### Live Features

- Live Fence stock, a live Tarkov Clock, and live map boss spawn chances.
- Prestige tracking with current tier and progress toward the next tier.
- Light and Dark themes.

### Live-Testing Fixes and Polish

- Fixed bugs found during live testing and polished Raid Prep, Scav Run, Settings, Traders & Kappa, Overview,
  Gunsmith, and Achievements.
- Backed off polling during raids and standardized terminology across all 17 locales.

## [1.0.0-bc.2] - 2026-12-19 (Branch `4.1` / SPT `4.1.6` — Beta Candidate 2)

### Changed & Fixed

- **Load-Order Safety:** Moved `TaskIndexProvider` to `OnLoadOrder.PostLoad + 100_000` so `RefFriendlyQuests` and other
  late `PostLoad + N` mods finish before indexing.
- **Mod Compatibility (`RefFriendlyQuests`, `WTT-CommonLib`, `WTT-Artem`, `Painter`):**
  - Arena filter now ignores dormant fail conditions.
  - Added zero-dependency optional reflection for WTT custom zones.
  - Supported mod-routed task and achievement thumbnails, including `.gif`/`.bmp` and extensionless routes.
  - Added `TradersTable` nickname fallback and deterministic accent colors for 0-task custom traders.
- **`[SVM] Server Value Modifier` Compatibility:**
  - Supported Labs `Removelabkey` via `AccessKeys`, clean localized exfil tips, emptied `Alpinists` handling, and
    `exit.Count` precedence for Car V-Ex fees.
  - Handled `AvailableAfter <= 0` by ignoring leftover `Dispersion`, plus dynamic `fleaMarketMinLevel`,
    `traderPurchasesAreFoundInRaid`, and `UnlockedByDefault` trader unlock synthesis.
  - Supported unclamped `GeneratorSpeedWithoutFuel`, unpowered `needsFuel: false` stations (such as Lavatory),
    0-requirement free Hideout stage upgrades, Bitcoin Farm GPU boost/power-off/buffer parity, and Water Collector
    missing-filter pause.
- **Pre-Tester Remediation Pass:** Bundled 137 files of simplification, UX, localization, and regression hardening since
  `v1.0.0-bc.1`.

## [1.0.0-bc.1] - 2026-12-13 (Branch `4.1` / SPT `4.1.6` — Beta Candidate 1)

### Added

- **Six-View Raid Board Web UI (`/raidboard`):** Tactical companion workspace across **Raid Prep**, **Tasks**
  (`By Trader`, `By Map`, `Unlocks`), **Task Tree** (`dagre` prerequisite and Focus Path graphs), **Stash & Hideout**
  (`Required Items`, `Hideout`, `Gunsmith`), **Dossier** (`Overview`, `Traders & Kappa`, `Skills`, `Achievements`), and
  **Settings**, served from embedded resources inside `NyxRaidCompanion-Server.dll`.
- **Pre-Raid Planning & Live Loadout Verification:** Recommended next-raid map ranking, synergy and weapon/time-window
  conflict detection, **Keys to Bring** readiness (`In Pouch` / `On PMC` / `In Stash` / `Missing` + remaining uses via
  `Assets/task-keys.json`), conditional **Exfil & Transit Readiness** (paid V-Ex cash, Red Rebel/Paracord, slot rules),
  and live PMC weapon/mod/gear/task-item checks.
- **Unified Stash Allocation, Keep/Sell Verdicts & Trader Offers:** Multi-source item allocation across Tasks, Hideout
  stages, and pinned crafts (`Tasks First`, `Balanced`, `Hideout First`) with `AnyOf` matching, `Equipped-on-PMC`
  surplus protection, RUB surplus valuation, and live trader cash/barter offer readiness across items, Hideout,
  Gunsmith, keys, and `Ctrl+K` search.
- **Hideout Upgrades, Active Crafts & Craft Pinning:** Recursive station prerequisite upgrade chains, non-FIR Hideout
  mod policy detection, active craft countdowns (`Ready to Collect` and fuel speed scaling), and **Craftable in
  Hideout** suggestions with `pinnedCraftIds` feeding **Global Pinned Loot Goals** and **Crafting Availability**.
- **Progression Intelligence & Operational Triage:** Directed choice-fork comparisons, signed/reset trader derank
  warnings, `AvailableAfter` time-gate countdowns, daily/weekly repeatable task triage (`Instant Turn-In`, map synergy,
  expiry), XP/Loyalty/Flea milestone forecasts, and SPT **Achievements** tracking with spoiler protection.
- **Personal Task Notes, Portable Backups & Diagnostics:** Server-authoritative per-profile task notes
  (`data/notes.json`, up to 500 notes per profile with `409 note_limit_reached` guard) and profile-scoped pins
  (`data/pins.json`), portable JSON backup export/import (`nyx-raid-companion-backup` v1), **Post-Raid Recap** diff
  feed, `?` keyboard shortcuts, and one-click privacy-safe **Copy Diagnostics**.
- **17 SPT Languages & Local SPT Asset Serving:** Complete localization and server phrase coverage across all 17 SPT
  locales (`ch`, `cz`, `en`, `es`, `es-mx`, `fr`, `ge`, `hu`, `it`, `jp`, `kr`, `pl`, `po`, `ro`, `ru`, `sk`, `tu`) and
  local weak-ETag (`W/"..."`) cached serving of SPT task briefing photos, handbook icons, trader avatars, map banners,
  faction crests, and achievement icons.

### Performance & Reliability

- **Unified Version Polling & Multi-Profile Isolation:** Single `GET /raidboard/api/versions` 3.5s poll endpoint
  (including `settingsVersion` for multi-tab live sync) with conditional `?known*Version=` fast paths, multi-profile
  live progress cache isolation, idle Preact re-render suppression, `16`-slot `side|edition` server index LRU cache,
  startup tree pre-warming, cold-build `503`/`500` guards, single-pass inventory reflection, and `0 -> 1` fresh-install
  PMC auto-discovery.
- **Pre-Release Hardening (`1.0.0-bc.1`):** Hideout generator/fuel craft timers, Reserve *Cliff Descent* (`Reference`)
  exfil expansion, per-location key durability (`pouchRemainingUses`, `carriedRemainingUses`, `stashRemainingUses`,
  `exhaustedCount`), `Ctrl+K` loot oracle & `raidConstraints` gear protection, and `settings_store_unavailable` /
  `invalid_profile_id` / `profile_not_found` store guards.
- **Non-Destructive Store Persistence:** Atomic JSON persistence under `SPT_Runtime/user/mods/NyxRaidCompanion/data/`
  with transient read-lock protection, `.corrupt.<timestamp>.bak` preservation, and per-task fault isolation for modded
  catalogs.

### Security & Packaging

- **Standalone Zero-Dependency Server Mod:** Ships as `NyxRaidCompanion-Server.dll` and `NyxRaidCompanion-Core.dll`
  plus `Assets/*.json` with zero `.js`/`.ts` files on disk (SPT `ModValidator` compliant), zero outbound network calls
  or telemetry, deterministic path-mapped Release symbols, and SHA-256 release archive verification.
