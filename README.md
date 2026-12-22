# Nyx Raid Companion

By [KingofWhateverr](https://github.com/KingOfWhateverr/Nyx-Raid-Companion).

Nyx Raid Companion is a standalone SPT server mod written in C# (.NET 10) that serves a live raid-planning web UI at
`https://127.0.0.1:6969/raidboard`. It reads task, storyline, Hideout, item, and profile data directly from SPT in
memory and serves the frontend from embedded resources inside `NyxRaidCompanion-Server.dll`.

- No external mod dependencies and no client plugin required
- Does not edit SPT database files, profiles, or the in-game version watermark
- No outbound network requests, telemetry, or analytics

## What It Tracks

The web UI is split into seven views (`1`–`7` hotkeys):

- **Raid Prep** — Next-raid map rankings, map synergies, key readiness (`In Pouch` / `On PMC` / `In Stash` /
  `Missing`), required extracts and transits, a live pre-raid loadout check, and pinned loot goals.
- **Story** — EFT 1.0 storyline tracker for all 10 chapters, 4 endings (`Savior`, `Survivor`, `Debtor`, `Fallen`),
  interactive decision flowchart, Mr. Kerman's 9 Major + 36 Minor evidence board, 18 audio tapes with spoiler-guarded
  transcripts, and a watchlist for missable steps and side-task conflicts. Starts in Safe Mode by default.
- **Tasks** — `By Trader`, `By Map`, and `Unlocks` views with locked-trader hints, task chains, daily/weekly tasks,
  `Modded` / `Has Note` filters, and per-task personal notes.
- **Task Tree** — Interactive per-trader prerequisite graph with Focus Path filtering, choice-fork and trader-derank
  warnings, and live time-gate countdowns.
- **Stash & Hideout** — Shared item allocator across tasks, storyline, Hideout, and pinned crafts with Keep / Safe to
  Sell verdicts, surplus filtering, trader buy/barter hints, Hideout upgrade chains, and Gunsmith / Gunsmith Master
  build checks.
- **Profile** — XP/level forecast, ready-to-hand-in and in-raid task pouch alerts, EFT 1.0 Kappa / Collector
  readiness, Prestige 1–6 tracking, skills, Arena league rank, and SPT achievements.
- **Settings & Shortcuts** — `Ctrl+K` global search with keep/sell verdicts, `?` shortcut help, post-raid recap feed,
  17 SPT languages, JSON backup/restore, and one-click redacted diagnostics.

## Requirements

- **SPT:** `5.0.0-pre.202612220019` on `development-5.0` (use the `spt-4.1` branch for SPT 4.1.x)
- **Dependencies:** None
- **Client plugin:** None — runs entirely inside the SPT server and opens in any browser

## Installation

1. Download `nyxraidcompanion-<version>.zip` from Releases.
2. Extract it into your SPT root folder so the mod lands in `SPT_Runtime/user/mods/NyxRaidCompanion/`.
3. Start `SPT.Server.exe`.
4. Open [https://127.0.0.1:6969/raidboard](https://127.0.0.1:6969/raidboard) and accept SPT's local self-signed HTTPS
   certificate prompt.

To **update**, remove the old `NyxRaidCompanion` folder before extracting the new zip (keep `data/*.json` if you want
to preserve existing pins and notes). To **uninstall**, stop the server and delete
`SPT_Runtime/user/mods/NyxRaidCompanion/`.

## Usage Notes

- **Live Sync:** Pick your profile from the top bar. Stash, gear, Hideout, task, and storyline changes poll
  automatically while the SPT server is running.
- **Saved State:** Pins, notes, language, and visibility settings are stored per install under
  `SPT_Runtime/user/mods/NyxRaidCompanion/data/`.
- **Second Screen / Phone (LAN):** Raid Board uses SPT's HTTP bind address (`127.0.0.1` by default). Its endpoints are
  unauthenticated and meant for single-user use. If you bind SPT to a LAN IP in `SPT_Data/configs/http.json`, you can
  open `https://<host-lan-ip>:6969/raidboard` on another device—just note that any device on that LAN can then reach
  the Raid Board endpoints.

## Troubleshooting

- **HTTPS browser warning:** Normal for SPT's local self-signed Kestrel cert; accept the warning to load `/raidboard`.
- **Fresh profile:** If you open `/raidboard` before creating a PMC, it shows a waiting banner and loads automatically
  once your character exists.
- **Bug reports:** Include the output from **Settings -> Copy Diagnostics** (automatically redacts nickname and profile
  ID), any `[Nyx Raid Companion]` lines from `SPT_Runtime/user/logs/`, and your mod list.

## Building from Source

Requires the **.NET 10 SDK**, **Node.js** (`npm` / `npx`), and a local SPT 5.0 install (optional `NYX_SPT_ROOT` env var
for auto-deploy).

```powershell
# Build (compiles Web SPA into embedded resources, then builds .NET)
pwsh -File .\scripts\tasks.ps1 -Task build -Configuration Release

# Full verification (dotnet format, Biome, typecheck, Vitest, dotnet test, markdown/i18n/PS lint)
pwsh -File .\scripts\tasks.ps1 -Task ci

# Build packaged release zip + sha256 under dist/
pwsh -File .\scripts\tasks.ps1 -Task release -Configuration Release -NoDeploy -WarningsAsErrors

# Run live HTTP smoke checks against a running SPT server
pwsh -File .\scripts\smoke-live-server.ps1
```

## Documentation

- [docs/architecture.md](./docs/architecture.md) — Startup flow, security boundaries, algorithms, and file map
- [docs/development.md](./docs/development.md) — Local workflow, headless testing, and deploy setup
- [docs/api.md](./docs/api.md) — HTTP routes, mutation rules, and request limits
- [docs/data-formats.md](./docs/data-formats.md) — DTO shapes, condition flattening, and map resolution
- [docs/conditions.md](./docs/conditions.md) and [docs/rewards.md](./docs/rewards.md) — Domain parsing notes
- [CHANGELOG.md](./CHANGELOG.md) — Version history

## License

MIT License — see [LICENSE](./LICENSE). Third-party frontend packages (`preact`, `@dagrejs/dagre`, `@dagrejs/graphlib`,
all MIT) are listed in [THIRD-PARTY-NOTICES.txt](./THIRD-PARTY-NOTICES.txt).
