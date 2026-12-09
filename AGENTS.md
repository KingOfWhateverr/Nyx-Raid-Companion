# Nyx's Quest Tracker — Agent Notes

## What this repo is

Nyx's Quest Tracker is an SPT mod built mainly in C# (.NET 10).

The current repo is centered on:

- `src/NyxsQuestTracker.Server` for the SPT mod, ASP.NET controller REST API, quest/profile indexing, map resolution,
  and embedded resource UI host (`Web/Ui/EmbeddedWebAssets.cs`)
- `src/NyxsQuestTracker.Core` for DTOs and core logic without direct SPT runtime references
- `src/NyxsQuestTracker.Web` for the Vite + TypeScript + Preact + `@dagrejs/dagre` SPA compiled into
  `<EmbeddedResource>` bundles (`app.js` / `app.css`) inside `NyxsQuestTracker-Server.dll`

The Quest Board SPA is built from `src/NyxsQuestTracker.Web` into embedded resources inside `NyxsQuestTracker-Server.dll`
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
  `src/NyxsQuestTracker.Server/Web/Controllers/` and
  `src/NyxsQuestTracker.Server/Web/Endpoints/`.

## Local environment details

- Shell: PowerShell 7.5.4
- Browser: Firefox
- API client: Bruno
- Common test endpoint format: `https://127.0.0.1:6969/<endpoint>`
- Common Bruno headers:
  - `responsecompressed: 0`
  - `Accept: application/json`

## SPT paths used in this project

- SPT root (`NYX_SPT_ROOT`): `C:/SPT 4.1`
- Server root: `C:/SPT 4.1/SPT_Runtime`
- Server mods: `C:/SPT 4.1/SPT_Runtime/user/mods`
- Client mods: `C:/SPT 4.1/BepInEx/plugins`

## Verification checks

- C# formatting and analyzers: `dotnet format --verify-no-changes` and `dotnet build`
- Web SPA lint, typecheck, and tests: Biome (`npm run lint` / `npm run format`), `npm run typecheck`, `npm test`
- PowerShell and Markdown: `scripts/tasks.ps1 -Task lint` (`Parser::ParseFile`, optional `PSScriptAnalyzer`,
  `markdownlint-cli2`)

## References worth checking during changes

- `docs/DEVELOPMENT.md` for local workflow
- `docs/DATA_FORMATS.md` for DTO and parsing shape notes
- `docs/conditions.md` and `docs/rewards.md` for domain-specific behavior notes

## Change delivery

Prefer either:

- a focused patch zip with the modified files in place, or
- small replacement snippets when only a file or two changed

Avoid full-repo rewrites unless the task explicitly asks for them.
