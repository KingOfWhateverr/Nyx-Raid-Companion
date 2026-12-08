# Nyx's Quest Tracker

Nyx's Quest Tracker is an SPT server mod written in C# on .NET 10.

It reads quest and profile data from SPT, exposes that data through ASP.NET endpoints inside the SPT host,
and renders the Quest Board UI on the server. There is no separate frontend app to build or deploy.

## Repository layout

- `src/NyxsQuestTracker.Server/` - the mod entrypoints, SPT integration, endpoint registration,
  HTML rendering, and embedded CSS/JavaScript assets
- `src/NyxsQuestTracker.Core/` - DTOs and core logic with no direct SPT runtime references
- `docs/` - focused notes on development workflow, data shapes, conditions, rewards, and edge cases
- `scripts/` - local build, validation, packaging, and cleanup scripts

If you are trying to find route ownership, start with:

- `src/NyxsQuestTracker.Server/Web/Controllers/`
- `src/NyxsQuestTracker.Server/Web/Endpoints/`
- `src/NyxsQuestTracker.Server/Web/Endpoints/QuestBoardRoutes.cs`

## Build and validation

### Prerequisites

- .NET SDK 10.x
- SPT 5.0.0-pre.202612031808 (5.0 development branch)
- Node.js on `PATH` for Markdown linting through `npx`

### Common commands

```powershell
# Build from repo root
pwsh -File .\scripts\tasks.ps1 -Task build -Configuration Release

# Fast local verification
pwsh -File .\scripts\tasks.ps1 -Task lint

# Apply formatting and Markdown fixes
pwsh -File .\scripts\tasks.ps1 -Task lint -Fix

# CI-style validation
pwsh -File .\scripts\tasks.ps1 -Task ci

# Release verification, publish, and package zip
pwsh -File .\scripts\release.ps1 -Configuration Release -NoDeploy -WarningsAsErrors
```

A few details that matter:

- `build` and `lint` run restore, C# formatting, Markdown linting, embedded JavaScript syntax checks,
  and a build.
- `ci` runs the stricter verification path used by automation.
- `release` runs formatting, Markdown lint, build, and tests before publishing the server project
  and writing a packaged mod zip to `dist/`.
- Build auto-deploy is supported for local SPT installs when `NYX_SPT_ROOT` is set.
  `NYX_SPT_MODFOLDER` is optional and defaults to `NyxsQuestTracker`.

Local Quest Board root:

- `https://127.0.0.1:6969/questboard`

## Where to start reading

Read these first if you are opening the repo cold:

- `docs/DEVELOPMENT.md` - local environment and build/deploy setup
- `docs/API.md` - HTTP routes, mutation rules, and request limits
- `docs/DATA_FORMATS.md` - main DTO and file shapes
- `docs/conditions.md` - quest condition handling notes
- `docs/rewards.md` - reward modeling and display notes

If you are changing routes, server UI flow, or request handling, read the endpoint files in
`src/NyxsQuestTracker.Server/Web/Controllers/` and `src/NyxsQuestTracker.Server/Web/Endpoints/`
before changing docs.

## Important project constraints

- The UI is server-rendered from C#. Small browser scripts are embedded as C# raw strings; there is no
  separate frontend project.
- Endpoint routing lives in the ASP.NET C# host used by SPT.
- `NyxsQuestTracker.Core` should stay free of direct SPT runtime references.
- Packaged mod output must not include `.js` or `.ts` files. SPT mod validation rejects them.

## Branches and releases

- `development` is the integration branch.
- `main` is the stable branch used for release snapshots and tags.

GitHub Actions runs CI for pull requests into `development` and `main`, and for pushes to `main`.

Pushing a tag that matches `v*` triggers the release workflow. Release tags are expected to
point at a commit already contained in `main`.

## Automation note

`AGENTS.md` contains the short repo-specific notes for automation agents and scripted review
passes. Start there if you are running an agent against this repo.
