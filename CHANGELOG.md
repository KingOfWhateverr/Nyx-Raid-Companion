# Changelog

All notable changes to Nyx's Quest Tracker are documented in this file.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.2.0-pre.1] - Unreleased (Branch `development-5.0` / SPT `5.0.0-pre`)

### Prerelease Highlights

- **SPT 5.0 SDK Prerelease Support:** Targets the `development-5.0` branch against SPT `5.0.0-pre` APIs, updated
  server/database contracts, and `.NET 10` packaging.
- **Full Feature Parity with `0.1.0`:** Carries forward all Quest Board progression, raid-prep, Hideout crafting,
  live loadout, operational triage, backup/restore, localization, and responsive UI capabilities from `0.1.0`.

## [0.1.0] - 2026-12-10 (Branch `4.1` / SPT `4.1.6`)

### Features

- **Dashboard & Raid Prep:** Recommended next raid ranking, map synergies, weapon/time conflict alerts, **Keys to Bring**
  readiness (`In Pouch`, `In Stash`, `Missing`, remaining uses, and trader offers via `Assets/quest-keys.json`), and
  **Required Exfils & Transits** covering paid V-Ex fees, transit chains, and slot/world-event requirements.
- **Personal Quest Notes & Task Filtering:** Per-profile persistent notes (`data/notes.json` via
  `/questboard/api/settings/notes`), collapsible quest detail note editor, **`Has Note`** / **`Modded`** filter
  toggles, and Settings JSON backup/restore integration.
- **Live Loadout Checker & Equipped-on-PMC Protection:** Live inspection of equipped weapons/mods, worn gear, carried
  cargo, `QuestRaidItems`, and `QuestStashItems`, plus `equippedCount` Safe-to-Sell surplus protection so items worn on
  your PMC or mounted on equipped weapons are never flagged as sellable surplus.
- **Hideout Station Crafts & Craft Pinning:** Live station upgrade readiness, non-FIR Hideout mod detection,
  construction timers, active crafts (`Ready to Collect`), recursive prerequisite chains, and **Craftable in Hideout**
  suggestions with `pinnedCraftIds` feeding **Global Pinned Loot Goals** and **Crafting Availability**.
- **Trader Buy & Barter Source Catalog:** Live `traderOffers` lookup across items, Hideout upgrades, Gunsmith parts,
  and `Ctrl+K` search showing cash prices, barter requirements, loyalty levels, and quest locks.
- **Proactive Choice-Fork & Derank Warnings:** Pre-hand-in warnings on quest cards and tree nodes for mutually
  exclusive choice forks and trader reputation derank impacts.
- **SPT Achievements & Accurate Trader Task Locks:** Dedicated `/questboard/api/achievements` tracking with summary
  tiers, live condition progress, post-raid unlock diffs, and accurate trader-lock explanations across quest views.
- **Operational Daily/Weekly Triage:** Active repeatable quest tracking (`repeatableQuests`) with expiry timers, XP,
  rewards, and objective progress for daily and weekly operational tasks.
- **Portable Backup Export/Import & `?` Shortcuts:** Client JSON backup export/import (`nyxs-quest-tracker-backup` v1)
  in **Settings** alongside a `?` keyboard-shortcuts reference overlay and `Ctrl+K` global search.
- **17 SPT Languages & Responsive Companion Layout:** Full localization across all 17 SPT locales (`ch`, `cz`, `en`,
  `es`, `es-mx`, `fr`, `ge`, `hu`, `it`, `jp`, `kr`, `pl`, `po`, `ro`, `ru`, `sk`, `tu`) and adaptive layouts for
  desktop, vertical side-monitor, tablet, and LAN phone screens.

### Quality & Performance

- **Conditional Versioned Polling & Caching:** SHA-256 version tokens (`status`, `items` including `equippedCount`,
  `hideout`, `skills`, `achievements`) with `304`/unchanged fast paths and hardened server catalog caching.
- **Automated Verification Suite:** `dotnet format`, zero-warning Release builds, xUnit Core/Server tests, Biome lint,
  TypeScript typechecking, Vitest + `happy-dom` UI tests, `DataAudit` compatibility auditing, and
  `scripts/smoke-live-server.ps1` live-server HTTP smoke checks.

### Security & Packaging

- **Zero-External-Dependency Standalone Mod:** Ships as `NyxsQuestTracker-Server.dll` and `NyxsQuestTracker-Core.dll`
  with the Vite + Preact + `@dagrejs/dagre` SPA embedded inside the server assembly and zero `.js`/`.ts` files on disk
  to satisfy SPT `ModValidator`.
- **Local-Only & Validated Releases:** Strict localhost operation with no outbound telemetry, `1 MiB` JSON body caps,
  GET mutation guards, MIT license declaration and third-party notices, unminified embedded SPA assets, and release
  archive/version validation with `.sha256` checksums.
