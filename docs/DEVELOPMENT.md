# Development

## Prerequisites

- .NET SDK 9.x
- SPT 4.0.13 server install

## Build

From repo root:

```powershell
pwsh -File .\scripts\tasks.ps1 -Task build -Configuration Release -NoDeploy
pwsh -File .\scripts\ci.ps1
```

The shared task script restores locked dependencies, checks C# formatting, lints Markdown, validates the
embedded JavaScript with `node --check`, and builds the solution. The CI wrapper also runs all test projects.

## Embedded browser assets

Quest Board JavaScript lives as C# raw-string constants under
`src/NyxsQuestTracker.Server/Web/Rendering/QuestBoard/Assets/Js/`. Keep it there: SPT rejects packaged mods
that contain `.js` or `.ts` files. Run `scripts/validate-embedded-js.ps1` after editing an embedded script;
the normal build, CI, and release tasks run it automatically.

## Install into SPT

Copy the built server DLL into your active SPT install:

- `.../SPT/user/mods/<YourModFolder>/`

For local dev, you can enable the repo's auto-deploy target by setting:

```powershell
$env:NYX_SPT_ROOT = "C:\SPT-Dev"             # SPT root (contains the "SPT" server folder)
$env:NYX_SPT_MODFOLDER = "NyxsQuestTracker"  # folder name under SPT/user/mods
```

Then build:

```powershell
dotnet build -c Release
```

Expected output after build:

- `src/NyxsQuestTracker.Server/bin/Release/net9.0/NyxsQuestTracker-Server.dll`

## Plain JSON in tooling

For JSON endpoints, add:

- `Accept: application/json`

Bruno default headers:

- `responsecompressed: 0`
- `Accept: application/json`
