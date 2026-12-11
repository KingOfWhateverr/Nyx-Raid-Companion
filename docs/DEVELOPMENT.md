# Development

## Prerequisites

- .NET SDK 10.x
- Node.js on `PATH` (for building/testing `src/NyxsQuestTracker.Web` and running Markdown linting via `npx`)
- An SPT server install matching `NyxSptVersion` in `Directory.Build.props`

## Build and task runner

From repo root:

```powershell
pwsh -File .\scripts\tasks.ps1 -Task build -Configuration Release -NoDeploy
pwsh -File .\scripts\tasks.ps1 -Task lint
pwsh -File .\scripts\tasks.ps1 -Task ci
pwsh -File .\scripts\tasks.ps1 -Task release -Configuration Release -NoDeploy -WarningsAsErrors
pwsh -File .\scripts\tasks.ps1 -Task clean
```

Wrapper scripts `pwsh -File .\scripts\ci.ps1` and `pwsh -File .\scripts\release.ps1` delegate to
`scripts/tasks.ps1`:

- `build`: checks version consistency, restores NuGet packages (locked mode when `packages.lock.json` is present),
  verifies `dotnet format`, lints Markdown (`markdownlint-cli2`), runs Web SPA Biome (`npm run lint`, or
  `npm run format` with `-Fix`), `npm run typecheck`, and `npm run build` in `src/NyxsQuestTracker.Web`, and runs
  `dotnet build`.
- `lint`: runs the same checks as `build` plus PowerShell syntax/lint checks across `scripts/` (with `PSScriptAnalyzer`
  when installed) and deploy disabled (`-NoDeploy`). Pass `-Fix` to apply C#, Biome, and Markdown formatting fixes.
- `ci`: verify-only Release path that runs version consistency check, restore, formatting check, PowerShell syntax/lint
  checks, Markdown lint, Web SPA Biome (`npm run lint`), `npm run typecheck`, `npm test` (including `happy-dom` mounted UI
  component tests under `src/NyxsQuestTracker.Web/src/__tests__/`), and `npm run build`, Release `dotnet build`
  (`-NoDeploy -WarningsAsErrors`), and `dotnet test`.
- `release`: runs the verification checks, `dotnet publish`, and `scripts/package-mod.ps1` to write a validated mod zip
  and companion `.sha256` checksum to `dist/`.
- `clean`: delegates to `scripts/clean-working-tree.ps1`.

### Lockfile hygiene (`packages.lock.json`)

NuGet restore uses `--locked-mode` when `packages.lock.json` is present. Keep lockfiles free of `NU1903` vulnerable
transitive package advisories (for example, `NyxsQuestTracker.Server.Tests.csproj` pins a patched
`Microsoft.Extensions.Validation` version so `dotnet restore --locked-mode` and `-WarningsAsErrors` builds stay clean).
When updating NuGet dependencies, re-evaluate lockfiles with `dotnet restore NyxsQuestTracker.sln --force-evaluate`.

## Version metadata

Update `NyxModVersion` and `NyxSptVersion` in `Directory.Build.props`. The server assembly metadata and SPT package
references consume those properties directly. The external packaging format also needs the corresponding values in
`build.json`; `scripts/validate-version-consistency.ps1` and the shared task runner reject mismatches.

## Embedded Web SPA assets

The Quest Board UI is a Vite + TypeScript + Preact + `@dagrejs/dagre` SPA located in `src/NyxsQuestTracker.Web`.
Building the Web SPA outputs `src/NyxsQuestTracker.Server/Web/Ui/Dist/app.js` and `app.css`.

`NyxsQuestTracker.Server.csproj` embeds those built bundles into `NyxsQuestTracker-Server.dll` as `<EmbeddedResource>`
entries (`NyxsQuestTracker.Web.app.js` and `NyxsQuestTracker.Web.app.css`), and
`src/NyxsQuestTracker.Server/Web/Ui/EmbeddedWebAssets.cs` serves the HTML shell and assets with content hashes and
`ETag` headers. Zero `.js` or `.ts` files are deployed on disk: SPT's `ModValidator` rejects packaged mods containing
`.js` or `.ts` files.

## Install into SPT and headless testing

Copy the built server output into your active SPT install:

- `.../SPT_Runtime/user/mods/<YourModFolder>/`

For local dev, you can enable the repo's auto-deploy target by setting:

```powershell
$env:NYX_SPT_ROOT = "C:\SPT 4.1"              # SPT root (contains the "SPT_Runtime" server folder)
$env:NYX_SPT_MODFOLDER = "NyxsQuestTracker"  # folder name under SPT_Runtime/user/mods
```

Then build:

```powershell
dotnet build -c Release
```

Expected output after build:

- `src/NyxsQuestTracker.Server/bin/Release/net10.0/NyxsQuestTracker-Server.dll`

You can test the mod locally in headless mode by starting `SPT.Server.exe` directly without launching the EFT client or
SPT Launcher. Once the server is listening, open `https://127.0.0.1:6969/questboard` in a browser, query the JSON API
endpoints with Bruno or `curl`, or run the live-server smoke script:

```powershell
pwsh -File .\scripts\smoke-live-server.ps1
pwsh -File .\scripts\smoke-live-server.ps1 -BaseUrl https://127.0.0.1:6969 -SkipRebuild
```

`scripts/smoke-live-server.ps1` verifies `/questboard/ping`, the `/questboard` HTML shell and immutable `ETag` / `304`
asset caching, `/questboard/api/meta` (including Ground Zero `Sandbox_VExit` exfils and `traderOffers`),
`/questboard/api/index` (`apiVersion: "1.0.0"` and *Burning Rubber* `exitName`), conditional `known*Version` checks across
all five versioned endpoints (`status`, `items`, `hideout`, `skills`, `achievements`), `/questboard/api/settings/pins`
round-trip with cleanup restore, and an optional `/questboard/api/admin/rebuild` completion check.

## Plain JSON in tooling

For JSON endpoints, add:

- `Accept: application/json`

Bruno default headers:

- `responsecompressed: 0`
- `Accept: application/json`

## Quest data audit and flat map overrides

Run the dev-only database audit tool against an SPT database directory or SPT install root to harvest live
`LocationTable` signals (extracts, boss spawns, loose-loot quest items), read SPT's `SPT_Data/configs/quest.json` event
quest configuration alongside `Assets/quest-map-overrides.json` and `Assets/event-quests.master.json`, and generate a
compatibility report covering unknown condition types, unknown reward types, unresolved objectives, and unclassified
event candidates:

```powershell
pwsh -File .\scripts\audit-quest-data.ps1 -SptDatabasePath "C:\SPT 4.1" -ReportOut .\tmp\spt-audit
```

`NyxsQuestTracker.DataAudit` is a dev-only project under `tools/NyxsQuestTracker.DataAudit/` and is never packaged
into `dist/`. Release packaging validates the generated zip against required assemblies/assets and rejects any `.js`,
`.ts`, `.tsx`, `.jsx`, `.css`, `.map`, or `.pdb` entries on disk before writing the companion `.sha256` checksum.

## Branches and releases

- `4.1`: SPT 4.1.x maintenance and release branch
- `development-5.0`: SPT 5.0 development branch
- `development`: legacy/shared integration branch
- `main`: stable releases and tagged snapshots

Release notes are maintained in [CHANGELOG.md](../CHANGELOG.md). Pushing a `v*` tag triggers
`.github/workflows/release.yml`, which verifies branch containment, builds and packages `dist/*.zip` plus `.sha256`
checksums, uploads workflow artifacts, and creates a GitHub Release via `softprops/action-gh-release@v2` (automatically
marking tags containing `-`, such as `v0.2.0-pre.1`, as prereleases).

## Quest Board operational notes

- **Equipped-on-PMC surplus protection:** `RequiredItemInventoryStackDto.equippedCount` tracks items worn in PMC
  equipment slots or attached to equipped weapons (excluding backpack/rig pockets and stash cargo) so surplus
  **Safe to Sell** verdicts protect active raid gear.
- **Daily/Weekly operational triage:** `repeatableQuests` surfaces active repeatable tasks with expiry timers, XP,
  rewards, and objective status across Dashboard and Tasks/Quest Tree.
- **Settings backup & shortcuts:** **Settings** supports portable `nyxs-quest-tracker-backup` v1 JSON export/import, and
  pressing `?` in the SPA opens the keyboard-shortcuts reference.

## Runtime data files

At runtime, stores under `ModPathResolver.EnsureDataDirectory()` (`data/`) persist mod settings alongside the DLL:

- `data/settings.json` - general mod settings (including `enableDebugEndpoints`)
- `data/quest-visibility.json` - 3-state event and Arena quest visibility settings (schema v2 with v1 auto-migration)
- `data/locale.json` - persisted display locale code
- `data/profile-selection.json` - persisted selected PMC profile ID
- `data/pins.json` - per-profile pinned quest IDs, Hideout upgrade targets, and craft recipe IDs
- `data/event-quests.json` - event quest gate overrides and category overrides

## Future Roadmap (Tabled)

- FIKA / multiplayer support and third-party quest framework integrations are tabled for future milestones.
