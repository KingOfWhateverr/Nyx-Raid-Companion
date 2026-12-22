# Nyx Raid Companion

By [KingofWhateverr](https://github.com/KingOfWhateverr/Nyx-Raid-Companion).

Nyx Raid Companion is a standalone SPT server mod written in C# on .NET 10 with an interactive Raid Board web UI.

It reads task, Hideout, skill, item, and live profile data directly from SPT in memory, exposes read-only progression
endpoints inside the SPT server host (`https://127.0.0.1:6969/raidboard`), and serves the UI from embedded resources
inside `NyxRaidCompanion-Server.dll`.

- Zero external mod dependencies
- Zero modifications to core SPT database files or the in-game version watermark
- Zero outbound network requests, analytics, or telemetry

## Key Features

The top bar organizes the Raid Board into seven primary views (`1`–`7` hotkeys):

- **Raid Prep:** Recommended next-raid map ranking (including active EFT 1.0 Storyline steps and pre-raid hazards), map
  synergies and weapon/time-window conflict alerts, **Keys to Bring** readiness (`In Pouch` / `On PMC` / `In Stash` /
  `Missing`, remaining uses, and trader buy/barter hints backed by `Assets/task-keys.json`), **Required Exfils &
  Transits** (paid V-Ex fees, structured map transits, and conditional slot/gear rules), live **Pre-Raid Loadout
  Checker** against equipped weapons/mods/gear/cargo and V-Ex cash, and **Global Pinned Loot Goals** combining tasks,
  Hideout stages, and pinned crafts.
- **Story (EFT 1.0 Main Storyline):** Dedicated tracker for all 10 Storyline chapters, 4 endings (`Savior`, `Survivor`,
  `Debtor`, `Fallen`), interactive `@dagrejs/dagre` decision flowchart (`ConfirmationKey` points of no return & Armored
  Case `300M` vs `500M` ₽ tracking), 9 Major + 36 Minor Mr. Kerman evidence board with `8/9` spare-margin warnings, 18
  audio tapes with spoiler-guarded `mm:ss` transcripts, and a live **Watchlist** of fail points, tape-order traps, and
  side-task conflicts (`Assets/storyline-advisories.json`). Defaults to **Safe Mode** (hiding unreached lore while
  always showing upcoming fail-point warnings) with a one-click toggle to **Full Ending Planner**.
- **Tasks (`By Trader`, `By Map`, `Unlocks`):** Trader task lists with locked-trader unlock hints (including *Tour*
  progressive unlocks), official task chain badges, storyline conflict badges, active daily/weekly operational triage,
  map task breakdowns with quick Raid Prep jump, per-task **Personal Notes** (`data/notes.json`) with **`Has Note`**
  and **`Modded`** quick filters, and reverse reward lookup across tasks and achievements (`Unlocks`).
- **Task Tree:** Interactive prerequisite graph per trader (`dagre`) with Focus Path ancestry/downstream views,
  completed-node dimming, Lightkeeper/Kappa/BTR/Storyline impact tracking, directed choice-fork & trader-derank
  warnings, and live `AvailableAfter` delay countdowns.
- **Stash & Hideout (`Required Items`, `Hideout`, `Gunsmith`):** Shared Tasks + Story + Hideout + Pinned Crafts stash
  allocation (`Tasks First` / `Balanced` / `Hideout First`) with **Keep / Safe to Sell** verdicts, **Equipped-on-PMC**
  surplus protection, a **Surplus / Safe to Sell** filter, and **Trader Buy & Barter** offers; live Hideout station
  readiness, non-FIR Hideout mod detection, construction timers, active crafts (`Ready to Collect`), recursive upgrade
  chains, and **Craftable in Hideout** suggestions with craft pinning; plus **Gunsmith** & **Gunsmith Master**
  hardware/spec readiness.
- **Profile (`Overview`, `Traders & Kappa`, `Skills`, `Achievements`):** Level/XP milestone forecast, Storyline summary
  card, instant **Hand-In Ready in Stash** and perishable **In-Raid Task Pouch** alerts, **Crafting Availability**,
  EFT 1.0 **Kappa / Collector** readiness (`Level 40`, `7× LL4`, `Fence 3.0`, prerequisite tasks, and `44` FIR items),
  **Prestige 1–6** progression & rewards, Arena **League Rank** badge, live skill progress against task/Hideout
  thresholds, and SPT **Achievements** tracking (including custom & seasonal achievements).
- **Settings, `Ctrl+K` Search & Companion UX:** Instant `Ctrl+K` task/item/craft search with Storyline-aware Keep/Sell
  verdicts, `?` keyboard-shortcuts overlay, **Post-Raid Recap** diff feed, portable JSON Backup/Restore
  (`nyx-raid-companion-backup` v1), **17 SPT locales**, one-click privacy-safe **Copy Diagnostics**, and a responsive
  layout for desktops, vertical side-monitors, tablets, and phones.

## Requirements & Compatibility

- **SPT Version:** SPT `5.0.0-pre.202612220019` (pre-release `development-5.0` branch; see branch `spt-4.1` for
  SPT 4.1.x).
- **Dependencies:** None (standalone server mod; `.csproj` metadata and release packages do not require any external
  mods).
- **Client Plugin Required:** No. Everything runs server-side and opens in any modern browser.

## Installation

1. Download the release archive (`nyxraidcompanion-<version>.zip`) without password protection.
2. Extract the archive directly into your SPT installation root directory so the mod files land under:
   - `SPT_Runtime/user/mods/NyxRaidCompanion/NyxRaidCompanion-Server.dll`
   - `SPT_Runtime/user/mods/NyxRaidCompanion/NyxRaidCompanion-Core.dll`
   - `SPT_Runtime/user/mods/NyxRaidCompanion/Assets/`
   - `SPT_Runtime/user/mods/NyxRaidCompanion/LICENSE`
   - `SPT_Runtime/user/mods/NyxRaidCompanion/THIRD-PARTY-NOTICES.txt`
   - `SPT_Runtime/user/mods/NyxRaidCompanion/README.md`
3. Start the SPT Server (`SPT.Server.exe`).
4. Open [https://127.0.0.1:6969/raidboard](https://127.0.0.1:6969/raidboard) in your browser and accept the local
   self-signed certificate prompt if prompted.

## Basic Usage & Configuration

- **Selecting a Profile:** Use the profile dropdown in the top bar. Changes in stash, gear, Hideout, and tasks poll
  automatically every few seconds while the SPT server is running.
- **Pinning Goals & Notes:** Pin tasks from **Tasks** or **Task Tree**, or pin Hideout upgrades and crafts
  (`pinnedCraftIds`) under **Stash & Hideout -> Hideout** or **Craftable Suggestions**. Pins and task notes are
  server-saved per profile on disk at `SPT_Runtime/user/mods/NyxRaidCompanion/data/pins.json` and `data/notes.json`.
- **Settings Tab & Shortcuts:** Switch among the 17 SPT-supported languages, configure seasonal event task
  visibility (`Auto`, `Show`, or `Hide`), export/import portable JSON backups (`nyx-raid-companion-backup` v1), trigger
  an index rebuild if you add/update other task or Hideout mods, or press `?` anywhere for keyboard shortcuts.
- **LAN / Companion Devices:** The Raid Board inherits the SPT HTTP server's bind address, which defaults to localhost
  (`127.0.0.1`). Its endpoints are unauthenticated and intended for a single user. Binding SPT to a LAN interface in
  `SPT_Data/configs/http.json` lets you visit `https://<host-lan-ip>:6969/raidboard` from another device. It also
  exposes profile status, notes, pins, and the index rebuild endpoints to devices on that LAN.
- **Runtime Data Files:** All user state files stay confined inside
  `SPT_Runtime/user/mods/NyxRaidCompanion/data/` (`locale.json`, `task-visibility.json`,
  `profile-selection.json`, `pins.json`, `notes.json`, `event-tasks.json`).

## Uninstallation

1. Stop the SPT Server.
2. Delete the `SPT_Runtime/user/mods/NyxRaidCompanion/` folder.

## Troubleshooting & Support

- **Browser HTTPS Warning:** SPT hosts endpoints over HTTPS using its local self-signed Kestrel certificate. Accept the
  browser prompt when opening `https://127.0.0.1:6969/raidboard` (or `https://<host-lan-ip>:6969/raidboard` on a phone
  or tablet).
- **Fresh SPT Install / No PMC Yet:** If you open `/raidboard` before creating your first character in SPT Launcher and
  Escape from Tarkov, Raid Board displays a waiting banner and syncs automatically within seconds once your PMC exists.
- **Upgrading:** When updating from an older build, remove any old mod folder under `SPT_Runtime/user/mods/` before
  extracting the new archive (preserve `data/*.json` if keeping existing pins/notes).

If you hit an issue, please include:

- The output from **Settings -> Copy Diagnostics** (redacts your nickname and profile ID automatically)
- Relevant `[Nyx Raid Companion]` lines from `SPT_Runtime/user/logs/` and any browser console/network errors
- Your mod list (especially mods that alter tasks, traders, or Hideout FIR rules)

## License & Third-Party Notices

- **Project License:** MIT License — see [LICENSE](./LICENSE).
- **Third-Party Notices:** Preact, `@dagrejs/dagre`, and `@dagrejs/graphlib` (all MIT) are documented in
  [THIRD-PARTY-NOTICES.txt](./THIRD-PARTY-NOTICES.txt).

---

## Repository layout (Development)

- `src/NyxRaidCompanion.Server/` - SPT mod entrypoints, task/profile indexing, runtime map resolution, ASP.NET
  controller REST API, and embedded resource UI host (`Web/Ui/EmbeddedWebAssets.cs`)
- `src/NyxRaidCompanion.Core/` - SPT-free domain logic, condition flattener, and DTOs
- `src/NyxRaidCompanion.Web/` - Vite + TypeScript + Preact + `@dagrejs/dagre` SPA compiled into `<EmbeddedResource>`
  bundles (`Web/Ui/Dist/app.js` and `app.css`) inside `NyxRaidCompanion-Server.dll`
- `docs/` - focused notes on development workflow, API routes, data shapes, conditions, rewards, and edge cases
- `scripts/` - local build, validation, task data audit, i18n consistency, packaging, and cleanup scripts
- `tools/` - dev-only tooling (`NyxRaidCompanion.DataAudit`), never packaged into `dist/`

If you are trying to find route ownership, start with:

- `src/NyxRaidCompanion.Server/Web/Controllers/`
- `src/NyxRaidCompanion.Server/Web/Endpoints/`
- `src/NyxRaidCompanion.Server/Web/Endpoints/RaidBoardRoutes.cs`

## Build and validation

### Prerequisites

- .NET SDK 10.x
- SPT 5.0.0-pre.202612220019 (5.0 development branch)
- Node.js on `PATH` for the Web SPA build/tests (`npm`) and Markdown linting (`npx`)

### Common commands

```powershell
# Build from repo root
pwsh -File .\scripts\tasks.ps1 -Task build -Configuration Release

# Fast local verification (deploy disabled)
pwsh -File .\scripts\tasks.ps1 -Task lint

# Apply C#, Biome (Web SPA), and Markdown formatting fixes
pwsh -File .\scripts\tasks.ps1 -Task lint -Fix

# CI-style validation (includes Web SPA tests and dotnet test)
pwsh -File .\scripts\tasks.ps1 -Task ci

# Release verification, publish, and package zip
pwsh -File .\scripts\tasks.ps1 -Task release -Configuration Release -NoDeploy -WarningsAsErrors

# Clean build, publish, dist, and temporary outputs
pwsh -File .\scripts\tasks.ps1 -Task clean

# Dev-only task data audit against an SPT install or database directory
pwsh -File .\scripts\audit-task-data.ps1 -SptDatabasePath "C:\SPT" -ReportOut .\tmp\spt-audit

# Validate i18n key/placeholder parity and localization consistency
pwsh -File .\scripts\check-i18n-consistency.ps1

# Live-server HTTP smoke checks against a running SPT server (add -SkipRebuild to skip rebuild polling)
pwsh -File .\scripts\smoke-live-server.ps1
```

A few details that matter:

- `build` and `lint` run version consistency validation, NuGet restore, C# formatting checks, Markdown linting, Web SPA
  Biome (`npm run lint` / `npm run format`), `npm run typecheck`, and `npm run build`, and the .NET build (`lint` also
  runs PowerShell syntax/lint checks, i18n consistency validation, and forces `-NoDeploy`).
- `ci` runs the verify-only Release path: restore, C# formatting check, PowerShell syntax/lint checks, i18n consistency
  validation, Markdown lint, Web SPA Biome (`npm run lint`) + `npm run typecheck` + Vitest tests + build, Release .NET
  build (`-NoDeploy -WarningsAsErrors`), and `dotnet test`.
- `release` runs the verification checks before publishing the server project, writing a packaged mod zip and `.sha256`
  checksum to `dist/`, and validating the archive contents.
- Build auto-deploy is supported for local SPT installs when `NYX_SPT_ROOT` is set.
  `NYX_SPT_MODFOLDER` is optional and defaults to `NyxRaidCompanion`.
- You can test the mod headlessly by launching `SPT.Server.exe` directly (no EFT client or SPT Launcher required),
  opening `https://127.0.0.1:6969/raidboard`, querying `/raidboard/api/*`, or running
  `pwsh -File .\scripts\smoke-live-server.ps1`.

Local Raid Board root:

- `https://127.0.0.1:6969/raidboard`

## Where to start reading

Read these first if you are opening the repo cold:

- `docs/development.md` - local environment, headless testing, and build/deploy setup
- `docs/api.md` - HTTP routes, mutation rules, and request limits
- `docs/data-formats.md` - main DTO, condition flattening, map resolution, and file shapes
- `docs/conditions.md` - task condition handling notes
- `docs/rewards.md` - reward modeling and display notes
- `docs/spt-5-0-migration.md` - SPT 5.0 prerelease SDK and lockfile migration notes (`development-5.0`)
- [CHANGELOG.md](./CHANGELOG.md) - release history for SPT 4.1 and SPT 5.0-pre

If you are changing routes, UI metadata, or request handling, read the files in
`src/NyxRaidCompanion.Server/Web/Controllers/` and `src/NyxRaidCompanion.Server/Web/Endpoints/`
before changing docs.

## Important project constraints

- The Raid Board UI is a Vite + TypeScript + Preact SPA (`src/NyxRaidCompanion.Web`) compiled into embedded resources
  (`app.js` / `app.css`) inside `NyxRaidCompanion-Server.dll` and served by `Web/Ui/EmbeddedWebAssets.cs`.
- Endpoint routing lives in the ASP.NET C# host used by SPT.
- `NyxRaidCompanion.Core` should stay free of direct SPT runtime references.
- Packaged mod output must not include `.js` or `.ts` files on disk. SPT mod validation rejects them.

## Branches and releases

- `development-5.0` targets the SPT 5.0 prerelease SDK (`v2.x`).
- `spt-4.1` is the active SPT 4.1.x maintenance and release branch (`v1.x`).
- `main` is the stable branch used for release snapshots and tags.

GitHub Actions runs CI for pull requests and pushes targeting `main`, `development-5.0`, and `spt-4.1`.

Pushing a tag that matches `v*` triggers `.github/workflows/release.yml`. It verifies that the commit belongs to
`main` or `spt-4.1` and that the tag matches the mod version. It builds `dist/*.zip` and `.sha256` checksums and creates
a GitHub Release via `softprops/action-gh-release@v2`. Tags containing `-`, such as `v2.0.0-pre.1`, are prereleases.
See [CHANGELOG.md](./CHANGELOG.md) for release notes.

## Future Roadmap (Tabled)

- FIKA / multiplayer support and third-party task framework integrations are tabled for future milestones.

## Automation note

`AGENTS.md` contains the short repo-specific notes for automation agents and scripted review
passes. Start there if you are running an agent against this repo.
