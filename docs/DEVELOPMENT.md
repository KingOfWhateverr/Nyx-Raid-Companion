# Development

## Prerequisites

- .NET SDK 10.x
- An SPT server install matching `NyxSptVersion` in `Directory.Build.props`

## Build

From repo root:

```powershell
pwsh -File .\scripts\tasks.ps1 -Task build -Configuration Release -NoDeploy
pwsh -File .\scripts\ci.ps1
```

The shared task script restores locked dependencies, checks C# formatting, lints Markdown, validates the
embedded JavaScript with `node --check`, verifies version metadata, and builds the solution. The CI wrapper also
runs all test projects.

## Version metadata

Update `NyxModVersion` and `NyxSptVersion` in `Directory.Build.props`. The server assembly metadata and SPT package
references consume those properties directly. The external packaging format also needs the corresponding values in
`build.json`; `scripts/validate-version-consistency.ps1` and the shared task runner reject mismatches.

## Embedded browser assets

Quest Board JavaScript lives as C# raw-string constants under
`src/NyxsQuestTracker.Server/Web/Rendering/QuestBoard/Assets/Js/`. Keep it there: SPT rejects packaged mods
that contain `.js` or `.ts` files. Run `scripts/validate-embedded-js.ps1` after editing an embedded script;
the normal build, CI, and release tasks run it automatically.

## Install into SPT

Copy the built server DLL into your active SPT install:

- `.../SPT_Runtime/user/mods/<YourModFolder>/`

For local dev, you can enable the repo's auto-deploy target by setting:

```powershell
$env:NYX_SPT_ROOT = "C:\SPT-Dev41"           # SPT root (contains the "SPT_Runtime" server folder)
$env:NYX_SPT_MODFOLDER = "NyxsQuestTracker"  # folder name under SPT_Runtime/user/mods
```

Then build:

```powershell
dotnet build -c Release
```

Expected output after build:

- `src/NyxsQuestTracker.Server/bin/Release/net10.0/NyxsQuestTracker-Server.dll`

## Plain JSON in tooling

For JSON endpoints, add:

- `Accept: application/json`

Bruno default headers:

- `responsecompressed: 0`
- `Accept: application/json`

## Quest data audit and zone overrides

Run the dev-only database audit tool against an SPT database directory or SPT install root to auto-derive
location exits/bots/zones, merge `Assets/quest-zones.overrides.json`, and generate a compatibility report
(unknown condition types, unknown reward types, unresolved zones, and event candidates):

```powershell
pwsh -File .\scripts\audit-quest-data.ps1 -SptDatabasePath "C:\SPT-Dev" -ReportOut .\tmp\spt-audit
```

Pass `-WriteMaster` to write the deterministically merged catalog back to `src/NyxsQuestTracker.Server/Assets/quest-zones.master.json`.
`NyxsQuestTracker.DataAudit` is a dev-only project under `tools/` and is never packaged into `dist/`.
