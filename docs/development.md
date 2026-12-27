# Development

## Prerequisites

- .NET SDK 10.x
- Node.js on `PATH` (for building/testing `src/NyxRaidCompanion.Web` and running the locked `markdownlint-cli2` devDependency)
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
  verifies `dotnet format whitespace`, lints Markdown (`markdownlint-cli2`), runs Web SPA Biome (`npm run lint`, or
  `npm run format` with `-Fix`), `npm run typecheck`, and `npm run build:bundle` in `src/NyxRaidCompanion.Web`, and runs
  `dotnet build`.
- `lint`: runs the same checks as `build` plus PowerShell syntax/lint checks across `scripts/` (with `PSScriptAnalyzer`
  when installed), `scripts/check-i18n-consistency.ps1`, and deploy disabled (`-NoDeploy`). Pass `-Fix` to apply C#,
  Biome, and Markdown formatting fixes.
- `ci`: verify-only Release path that runs version consistency check, restore, formatting check, PowerShell syntax/lint
  checks, `scripts/check-i18n-consistency.ps1`, Markdown lint, Web SPA Biome (`npm run lint`), `npm run typecheck`,
  `npm test` (including `happy-dom` mounted UI component tests under `src/NyxRaidCompanion.Web/src/__tests__/`), and
  `npm run build:bundle`, Release `dotnet build` (`-NoDeploy -WarningsAsErrors`), and `dotnet test`.
- `release`: runs the verification checks (including `scripts/check-i18n-consistency.ps1`), Release `dotnet build`, and
  `scripts/package-mod.ps1` to write a validated mod zip and companion `.sha256` checksum to `dist/`.
- `clean`: delegates to `scripts/clean-working-tree.ps1`.

### Lockfile hygiene (`packages.lock.json`)

NuGet restore uses `--locked-mode` when `packages.lock.json` is present. Keep lockfiles free of `NU1903` vulnerable
transitive package advisories (for example, `NyxRaidCompanion.Server.Tests.csproj` pins a patched
`Microsoft.Extensions.Validation` version so `dotnet restore --locked-mode` and `-WarningsAsErrors` builds stay clean).
When updating NuGet dependencies, re-evaluate lockfiles with `dotnet restore NyxRaidCompanion.sln --force-evaluate`.

## Version metadata

Update `NyxModVersion` and `NyxSptVersion` in `Directory.Build.props`. The server assembly metadata and SPT package
references consume those properties directly. The external packaging format also needs the corresponding values in
`build.json`; `scripts/validate-version-consistency.ps1` and the shared task runner reject mismatches.

## Embedded Web SPA assets

The Raid Board UI is a Vite + TypeScript + Preact + `@dagrejs/dagre` SPA located in `src/NyxRaidCompanion.Web`.
Building the Web SPA outputs `src/NyxRaidCompanion.Server/Web/Ui/Dist/app.js` and `app.css`.

`NyxRaidCompanion.Server.csproj` embeds those built bundles into `NyxRaidCompanion-Server.dll` as `<EmbeddedResource>`
entries (`NyxRaidCompanion.Web.app.js` and `NyxRaidCompanion.Web.app.css`), and
`src/NyxRaidCompanion.Server/Web/Ui/EmbeddedWebAssets.cs` serves the HTML shell and assets with content hashes and
`ETag` headers. Zero `.js` or `.ts` files are deployed on disk: SPT's `ModValidator` rejects packaged mods containing
`.js` or `.ts` files.

## Install into SPT and headless testing

Copy the built server output into your active SPT install:

- `.../SPT_Runtime/user/mods/<YourModFolder>/`

For local dev, you can enable the repo's auto-deploy target by setting:

```powershell
$env:NYX_SPT_ROOT = "C:\SPT"              # SPT root (contains the "SPT_Runtime" server folder)
$env:NYX_SPT_MODFOLDER = "NyxRaidCompanion"  # folder name under SPT_Runtime/user/mods
```

Then build:

```powershell
dotnet build -c Release
```

Expected output after build:

- `src/NyxRaidCompanion.Server/bin/Release/net10.0/NyxRaidCompanion-Server.dll`

You can test the mod locally in headless mode by starting `SPT.Server.exe` directly without launching the EFT client or
SPT Launcher. Once the server is listening, open `https://127.0.0.1:6969/raidboard` in a browser, query the JSON API
endpoints with an HTTP client such as `curl`, or run the live-server smoke script:

```powershell
pwsh -File .\scripts\smoke-live-server.ps1
pwsh -File .\scripts\smoke-live-server.ps1 -BaseUrl https://127.0.0.1:6969 -SkipRebuild
```

`scripts/smoke-live-server.ps1` verifies `/raidboard/ping`, the `/raidboard` HTML shell and `ETag` / `304` asset
caching, `/raidboard/api/meta`, `/raidboard/api/story/index`, `/raidboard/api/index` (`apiVersion: "1.1.0"` and
*Burning Rubber* `exitName`), all 13 playable map banners and prestige icons, conditional + full payload checks across
all six versioned endpoints (`story/status`, `status`, `items`, `hideout`, `skills`, `achievements`), pins and notes
round-trip with cleanup restore, and an optional `/raidboard/api/admin/rebuild` completion check.

## Plain JSON in tooling

For JSON endpoints, add:

- `Accept: application/json`

Optional HTTP headers:

- `responsecompressed: 0`
- `Accept: application/json`

## Task data audit and flat map overrides

Run the dev-only database audit tool against an SPT database directory or SPT install root to harvest live
`LocationTable` signals (extracts, boss spawns, loose-loot task items), read SPT's `SPT_Data/configs/quest.json` event
quest configuration alongside `Assets/task-map-overrides.json` and `Assets/event-tasks.master.json`, and generate a
compatibility report covering unknown condition and reward types, unresolved objectives, and unclassified event
candidates. The report also warns when a seasonal event task configured in SPT is missing from the quest database.

```powershell
pwsh -File .\scripts\audit-task-data.ps1 -SptDatabasePath "C:\SPT" -ReportOut .\tmp\spt-audit
```

To verify translation key/placeholder parity and localization consistency across all 17 Web SPA translation files:

```powershell
pwsh -File .\scripts\check-i18n-consistency.ps1
```

`NyxRaidCompanion.DataAudit` is a dev-only project under `tools/NyxRaidCompanion.DataAudit/` and is never packaged
into `dist/`. Release packaging validates the generated zip against required assemblies/assets and rejects any `.js`,
`.ts`, `.tsx`, `.jsx`, `.css`, `.map`, or `.pdb` entries on disk before writing the companion `.sha256` checksum.

## Branches and releases

- `development-5.0`: SPT 5.0 development and beta branch (`v2.x`). See [migration notes](spt-5-0-migration.md).
- `spt-4.1`: SPT 4.1.x maintenance and release branch (`v1.x`)
- `main`: stable releases and tagged snapshots

Release notes are maintained in [CHANGELOG.md](../CHANGELOG.md). Pushing a `v*` tag triggers
`.github/workflows/release.yml`, which verifies the tagged commit belongs to `main`, `development-5.0`, or `spt-4.1`
and the tag matches the mod version. It builds `dist/*.zip` and `.sha256` checksums, uploads artifacts, and creates a
GitHub Release. Tags containing `-`, such as `v2.0.0-beta.2`, are marked as prereleases.

## Raid Board runtime behavior notes

- **Equipped-on-PMC surplus protection:** `RequiredItemInventoryStackDto.equippedCount` tracks items worn in PMC
  equipment slots or attached to equipped weapons (excluding backpack/rig pockets and stash cargo) so surplus
  **Safe to Sell** verdicts protect active raid gear.
- **Daily and weekly repeatable tasks:** `repeatableTasks` surfaces active repeatable tasks with expiry timers, XP,
  rewards, and objective status across Raid Prep, Tasks, and the Task Tree.
- **Settings backup & shortcuts:** **Settings -> Advanced** supports portable `nyx-raid-companion-backup` v1 JSON
  export/import, and pressing `?` in the SPA opens the keyboard-shortcuts reference.

## Runtime data files

At runtime, stores under `ModPathResolver.EnsureDataDirectory()` (`data/`) persist mod settings alongside the DLL:

- `data/task-visibility.json` - 3-state event and Arena task visibility settings (`schemaVersion: 1`)
- `data/locale.json` - persisted display locale code
- `data/profile-selection.json` - persisted selected PMC profile ID
- `data/pins.json` - per-profile pinned task IDs, Hideout upgrade targets, craft recipe IDs, craft unlock IDs, watched
  item TPLs, pinned achievements, and pinned storyline ending
- `data/notes.json` - per-profile personal task notes
- `data/event-tasks.json` - event task visibility and category overrides

## Optional mod and co-op bridges

- Optional third-party integrations (**Project Fika 3.0** via `FikaMatchBridge`, **HCM** via `HcmProfileScopeReader`,
  **TimeGates** via `TimeGatesChangeWatcher`, **Norvinsk Greenhouse** via `NorvinskGreenhouseBridge`, and **VisitAPI**
  zone discovery in `SptLocationMapSignalCatalog`) use zero-compile-time-dependency reflection against loaded assemblies
  and degrade cleanly to no-ops when a mod is not installed.
