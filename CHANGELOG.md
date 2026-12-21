# Changelog

All notable changes to Nyx Raid Companion are documented in this file.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [2.0.0-pre.1] - Unreleased (Branch `development-5.0` / SPT `5.0.0-pre`)

### Prerelease Highlights

- **SPT 5.0 SDK Prerelease Support:** Targets the `development-5.0` branch against SPT `5.0.0-pre.202612031808` APIs,
  updated server/database contracts, and `.NET 10` packaging.
- **Full Feature Parity with `1.0.0`:** Carries forward the `Nyx Raid Companion` rebrand (`/raidboard`, `NRC`), legacy
  cleanup, unified `/raidboard/api/versions` polling, single-pass inventory/Hideout efficiency pass, and all Raid Board
  progression capabilities from `1.0.0`.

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
