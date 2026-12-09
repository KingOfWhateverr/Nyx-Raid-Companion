# Nyx's Quest Tracker

Nyx's Quest Tracker is an SPT server mod written in C# on .NET 10 with a TypeScript/Preact Quest Board SPA.

It reads quest, location, and profile data from SPT, exposes that data through ASP.NET controller endpoints inside
the SPT host, and serves the Quest Board SPA from embedded resources inside `NyxsQuestTracker-Server.dll`.

## Repository layout

- `src/NyxsQuestTracker.Server/` - SPT mod entrypoints, quest/profile indexing, runtime map resolution, ASP.NET
  controller REST API, and embedded resource UI host (`Web/Ui/EmbeddedWebAssets.cs`)
- `src/NyxsQuestTracker.Core/` - SPT-free domain logic, condition flattener, and DTOs
- `src/NyxsQuestTracker.Web/` - Vite + TypeScript + Preact + `@dagrejs/dagre` SPA compiled into `<EmbeddedResource>`
  bundles (`Web/Ui/Dist/app.js` and `app.css`) inside `NyxsQuestTracker-Server.dll`
- `docs/` - focused notes on development workflow, API routes, data shapes, conditions, rewards, and edge cases
- `scripts/` - local build, validation, quest data audit, packaging, and cleanup scripts
- `tools/` - dev-only tooling (`NyxsQuestTracker.DataAudit`), never packaged into `dist/`

If you are trying to find route ownership, start with:

- `src/NyxsQuestTracker.Server/Web/Controllers/`
- `src/NyxsQuestTracker.Server/Web/Endpoints/`
- `src/NyxsQuestTracker.Server/Web/Endpoints/QuestBoardRoutes.cs`

## Build and validation

### Prerequisites

- .NET SDK 10.x
- SPT 5.0.0-pre.202612031808 (5.0 development branch)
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

# Dev-only quest data audit against an SPT install or database directory
pwsh -File .\scripts\audit-quest-data.ps1 -SptDatabasePath "C:\SPT 4.1" -ReportOut .\tmp\spt-audit
```

A few details that matter:

- `build` and `lint` run version consistency validation, NuGet restore, C# formatting checks, Markdown linting, Web SPA
  Biome (`npm run lint` / `npm run format`), `npm run typecheck`, and `npm run build`, and the .NET build (`lint` also
  runs PowerShell syntax/lint checks and forces `-NoDeploy`).
- `ci` runs the verify-only Release path: restore, C# formatting check, PowerShell syntax/lint checks, Markdown lint,
  Web SPA Biome (`npm run lint`) + `npm run typecheck` + Vitest tests + build, Release .NET build
  (`-NoDeploy -WarningsAsErrors`), and `dotnet test`.
- `release` runs the verification checks before publishing the server project, writing a packaged mod zip and `.sha256`
  checksum to `dist/`, and validating the archive contents.
- Build auto-deploy is supported for local SPT installs when `NYX_SPT_ROOT` is set.
  `NYX_SPT_MODFOLDER` is optional and defaults to `NyxsQuestTracker`.
- You can test the mod headlessly by launching `SPT.Server.exe` directly (no EFT client or SPT Launcher required) and
  opening `https://127.0.0.1:6969/questboard` or querying `/questboard/api/*`.

Local Quest Board root:

- `https://127.0.0.1:6969/questboard`

## Where to start reading

Read these first if you are opening the repo cold:

- `docs/DEVELOPMENT.md` - local environment, headless testing, and build/deploy setup
- `docs/API.md` - HTTP routes, mutation rules, and request limits
- `docs/DATA_FORMATS.md` - main DTO, condition flattening, map resolution, and file shapes
- `docs/conditions.md` - quest condition handling notes
- `docs/rewards.md` - reward modeling and display notes

If you are changing routes, UI metadata, or request handling, read the files in
`src/NyxsQuestTracker.Server/Web/Controllers/` and `src/NyxsQuestTracker.Server/Web/Endpoints/`
before changing docs.

## Important project constraints

- The Quest Board UI is a Vite + TypeScript + Preact SPA (`src/NyxsQuestTracker.Web`) compiled into embedded resources
  (`app.js` / `app.css`) inside `NyxsQuestTracker-Server.dll` and served by `Web/Ui/EmbeddedWebAssets.cs`.
- Endpoint routing lives in the ASP.NET C# host used by SPT.
- `NyxsQuestTracker.Core` should stay free of direct SPT runtime references.
- Packaged mod output must not include `.js` or `.ts` files on disk. SPT mod validation rejects them.

## Branches and releases

- `4.1` is the active SPT 4.1.x maintenance and release branch.
- `development-5.0` is the active SPT 5.0 development branch.
- `development` is the legacy/shared integration branch.
- `main` is the stable branch used for release snapshots and tags.

GitHub Actions runs CI for pull requests and pushes targeting `main`, `development`, `4.1`, and `development-5.0`.

Pushing a tag that matches `v*` triggers the release workflow. Release tags are expected to
point at a commit already contained in `main`, `4.1`, or `development-5.0`.

## Future Roadmap (Tabled)

- FIKA / multiplayer support and third-party quest framework integrations are tabled for future milestones.

## Automation note

`AGENTS.md` contains the short repo-specific notes for automation agents and scripted review
passes. Start there if you are running an agent against this repo.
