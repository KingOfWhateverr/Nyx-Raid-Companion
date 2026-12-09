# Changelog

All notable changes to Nyx's Quest Tracker are documented in this file.

The format follows Keep a Changelog guidelines and Semantic Versioning.

## [0.2.0-pre.1] - 2026-12-09

### Changed

- Targeted SPT `5.0.0-pre.202612031808` (`SPTushonka` SDK) with updated quest status, progression, and Hideout model
  handling across server providers and unit tests.
- Applied full `4.1` feature parity and compliance updates (Raid Planning, Progression Intelligence, Live Profile &
  Loadout Checker, 5-pillar Hideout Integration, MIT `License`, `THIRD-PARTY-NOTICES.txt`, unminified embedded SPA
  bundles, end-user `README.md`, and packaged docs/notices).

## [0.1.0] - 2026-12-09

### Added

- Standalone SPT 4.1 C# server mod (`NyxsQuestTracker-Server.dll` + `NyxsQuestTracker-Core.dll`) with embedded
  TypeScript/Preact/Dagre Quest Board SPA served at `/questboard` and REST endpoints under `/questboard/api/*`.
- Interactive per-trader **Quest Tree**, **By Trader**, **By Map & Raid Prep**, **Catalog**, and **Progress** views
  covering Overview, Required Items, Gunsmith, Hideout, and Skills.
- Full localization across all 17 SPT-supported languages plus SPT-synced 3-state seasonal event visibility (`Auto`,
  `Show`, `Hide`).
- **Raid Planning & Progression Intelligence:** Dual-persisted Next-Raid Pinboard (`data/pins.json` + `localStorage`),
  Recommended Next Map ranking, map synergies & weapon/time conflict alerts, choice quest comparisons, live daily and
  weekly operational quests, unlock reverse-lookup, milestone presets, live `AvailableAfter` countdowns, trader derank
  warnings, XP/milestone forecasting, and Quest vs. Hideout stash contention (`Quests First` / `Hideout First`).
- **Live Profile & Loadout Tracking:** Pre-Raid Loadout Checker against equipped weapons, mods, worn gear, carried cargo,
  and exclusive constraints; In-Raid Quest Pouch (`QuestRaidItems`) risk banner; Hand-In Ready in Stash indicators; and
  Post-Raid Recap diff popover.
- **Hideout Integration:** Non-FIR Hideout mod detection (`hideoutFirPolicy`), upgrade readiness and construction
  countdowns, active craft timers, pinnable Hideout upgrade stages and prerequisite chains, Global Pinned Loot checklist,
  Keep / Safe-to-Sell item verdicts, and Craftable in Hideout recipe suggestions.
- Packaging and compliance updates: MIT license declaration (`License = "MIT"`), third-party notices, unminified
  embedded SPA assets for code transparency, and package/version validation.
