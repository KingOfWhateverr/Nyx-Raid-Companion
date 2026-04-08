# Nyx's Quest Tracker

Nyx's Quest Tracker is an SPT server mod (.NET 9) that exposes deterministic quest data and a server-rendered
Quest Board UI.

## Scope

- Server-rendered HTML/CSS from C# with no shipped JS/TS application bundle
- Deterministic quest and profile-derived DTOs for UI and tooling
- ASP.NET endpoint routing inside the SPT C# host
- Explicit, inspectable transformations over imperfect SPT quest data

## Project layout

- `src/NyxsQuestTracker.Server/` - mod host, SPT integration, endpoint registration, HTML rendering
- `src/NyxsQuestTracker.Core/` - DTOs and core logic with no direct SPT runtime references
- `docs/` - supporting project and domain documentation
- `scripts/` - local automation

## What to read first

- `docs/DEVELOPMENT.md` - local workflow, automation entrypoints, and environment notes
- `docs/DATA_FORMATS.md` - DTO and file-format reference points
- `docs/conditions.md` - quest-condition handling notes
- `docs/rewards.md` - reward modeling and presentation notes

## Route source of truth

Routes are owned by the current ASP.NET registration code:

- `src/NyxsQuestTracker.Server/NyxsQuestTrackerWebAppEndpoints.cs` for top-level wiring
- `src/NyxsQuestTracker.Server/Web/Endpoints/` for the per-area endpoint classes

## Local base URL

- `https://127.0.0.1:6969/questboard`

## Repo hygiene

```powershell
pwsh -File .\scripts\clean-working-tree.ps1
```

## Branches

- `development`: integration branch
- `main`: stable releases and tagged snapshots

See `CONTRIBUTING.md` for PR targeting, release validation, and checks.

## Build + lint

```powershell
# Build (deploys into SPT user\mods when NYX_SPT_ROOT is set)
pwsh -File .\scripts\tasks.ps1 -Task build -Configuration Release

# Lint/format verification (fails if formatting differs)
pwsh -File .\scripts\tasks.ps1 -Task lint

# Apply formatting changes
pwsh -File .\scripts\tasks.ps1 -Task lint -Fix

# CI-style run (lint + build + test, deploy disabled)
pwsh -File .\scripts\tasks.ps1 -Task ci

# Release verification/build + packaged mod zip
pwsh -File .\scripts\release.ps1 -Configuration Release -NoDeploy -WarningsAsErrors
```

Task policy notes:

- `lint` is a fast local hygiene gate: restore + verify/fix formatting + markdown, then a Debug build with deploy
  disabled and no test run.
- `ci` is the strict automation gate: restore + verify-only lint, then Release build with warnings-as-errors, deploy
  disabled, and tests always executed.
- `release` verifies/builds in Release, publishes server output, and writes the packaged mod zip to `dist/`.

## Codex wrappers

These wrappers provide deterministic pass/fail output for automation agents.

```powershell
# Lint -> build -> solution tests (if any)
pwsh -File ./scripts/codex-verify.ps1

# Contract-doc guardrail for route/DTO edits
pwsh -File ./scripts/codex-doc-contract-check.ps1

# Read-only static audit (no build/test)
pwsh -File ./scripts/codex-readonly-audit.ps1
```

## NuGet lock files

This repo enables NuGet lock file generation (`packages.lock.json`). To generate them the first time:

```powershell
dotnet restore
```

Commit the generated `packages.lock.json` files. Once committed, CI will restore with `--locked-mode`.

## Releases (tags)

Pushing a tag like `v0.5.0` triggers the Release workflow. Release tags should point at commits already contained in `main`; the workflow verifies that guard, builds in Release mode, and uploads the packaged mod zip from `dist/`.
