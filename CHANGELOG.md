# Changelog

All notable changes to Nyx Raid Companion are documented in this file.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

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
- **Personal Task Notes, Portable Backups & Diagnostics:** Per-profile task notes (`data/notes.json`, up to 500 notes
  per profile with `409 note_limit_reached` guard), profile-scoped pins (`data/pins.json`), portable JSON backup
  export/import (`nyx-raid-companion-backup` v2 with v1 import), **Post-Raid Recap** diff feed, `?` keyboard shortcuts,
  and one-click privacy-safe **Copy Diagnostics**.
- **17 SPT Languages & Local SPT Asset Serving:** Complete localization across all 17 SPT locales (`ch`, `cz`, `en`,
  `es`, `es-mx`, `fr`, `ge`, `hu`, `it`, `jp`, `kr`, `pl`, `po`, `ro`, `ru`, `sk`, `tu`) and local ETag-cached serving
  of SPT task briefing photos, handbook icons, trader avatars, map banners, faction crests, and achievement icons.

### Performance & Reliability

- **Unified Version Polling & Multi-Profile Isolation:** Single `GET /raidboard/api/versions` 3.5s poll endpoint with
  conditional `?known*Version=` fast paths, idle Preact re-render suppression, `16`-slot `side|edition` server index
  LRU cache, startup tree pre-warming, single-pass inventory reflection, and `0 -> 1` fresh-install PMC auto-discovery.
- **Non-Destructive Store Persistence:** Atomic JSON persistence under `SPT_Runtime/user/mods/NyxRaidCompanion/data/`
  with transient read-lock protection, `.corrupt.<timestamp>.bak` preservation, and per-task fault isolation for modded
  catalogs.

### Security & Packaging

- **Standalone Zero-Dependency Server Mod:** Ships as `NyxRaidCompanion-Server.dll` and `NyxRaidCompanion-Core.dll`
  plus `Assets/*.json` with zero `.js`/`.ts` files on disk (SPT `ModValidator` compliant), zero outbound network calls
  or telemetry, deterministic path-mapped Release symbols, and SHA-256 release archive verification.
