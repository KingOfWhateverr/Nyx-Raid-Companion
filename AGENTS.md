# Nyx Raid Companion — Agent Notes

## What this repo is

Nyx Raid Companion is an SPT mod built mainly in C# (.NET 10).

The current repo is centered on:

- `src/NyxRaidCompanion.Server` for the SPT mod, ASP.NET controller REST API, task/profile indexing, map resolution,
  and embedded resource UI host (`Web/Ui/EmbeddedWebAssets.cs`)
- `src/NyxRaidCompanion.Core` for DTOs and core logic without direct SPT runtime references
- `src/NyxRaidCompanion.Web` for the Vite + TypeScript + Preact + `@dagrejs/dagre` SPA compiled into
  `<EmbeddedResource>` bundles (`app.js` / `app.css`) inside `NyxRaidCompanion-Server.dll`

The Raid Board SPA is built from `src/NyxRaidCompanion.Web` into embedded resources inside `NyxRaidCompanion-Server.dll`
and served by `Web/Ui/EmbeddedWebAssets.cs`. Packaged mod output deploys zero `.js` or `.ts` files on disk (SPT's
`ModValidator` rejects them).

## Working rules

- Preserve existing behavior unless the task explicitly allows a simplification.
- Keep edits small and reviewable.
- Do not introduce speculative future abstractions.
- Keep comments practical for human maintainers.
- If docs and code conflict, the repository wins.

## Routing and runtime assumptions

- Endpoints are registered through ASP.NET endpoint routing in the current C# host.
- Do not assume legacy `StaticRouter` or `DynamicRouter` behavior.
- When checking routes, use the current files under
  `src/NyxRaidCompanion.Server/Web/Controllers/` and
  `src/NyxRaidCompanion.Server/Web/Endpoints/`.

## Local testing

- Set `NYX_SPT_ROOT` to your SPT installation root for local deployment.
- Test the UI at `https://127.0.0.1:6969/raidboard`; JSON clients can send `Accept: application/json`.

## Verification checks

- C# formatting and analyzers: `dotnet format --verify-no-changes` and `dotnet build`
- Web SPA lint, typecheck, and tests: Biome (`npm run lint` / `npm run format`), `npm run typecheck`, `npm test`
- PowerShell, i18n, and Markdown: `scripts/tasks.ps1 -Task lint` (`Parser::ParseFile`, optional `PSScriptAnalyzer`,
  `scripts/check-i18n-consistency.ps1`, `markdownlint-cli2`)

## References worth checking during changes

- `docs/development.md` for local workflow
- `docs/data-formats.md` for DTO and parsing shape notes
- `docs/conditions.md` and `docs/rewards.md` for domain-specific behavior notes

## Change delivery

Prefer either:

- a focused patch zip with the modified files in place, or
- small replacement snippets when only a file or two changed

Avoid full-repo rewrites unless the task explicitly asks for them.
