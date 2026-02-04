# Development

## Prerequisites
- .NET SDK 9.x
- SPT 4.0.10 server install

## Build

From repo root:

```powershell
dotnet build
dotnet build -c Release
```

## Install into SPT

Copy the built server DLL into your active SPT install:

- `.../SPT/user/mods/<YourModFolder>/`

For local dev, you can enable the repo’s auto-deploy target by setting:

```powershell
$env:NYX_SPT_ROOT = "C:\SPT-Dev"           # SPT root (contains the "SPT" server folder)
$env:NYX_SPT_MODFOLDER = "NyxsQuestTracker" # folder name under SPT/user/mods
```

Then build:

```powershell
dotnet build -c Release
```

Expected output (after build):

- `src/NyxsQuestTracker.Server/bin/Release/net9.0/NyxsQuestTracker-Server.dll`


### Plain JSON in tooling

For JSON endpoints, add:

- `responsecompressed: 0`
- `Accept: application/json`

Examples are in `docs/DEV_TESTING.md`.

## Renderer regression tests (HTML snapshots)

```powershell
dotnet test -c Release
```

Baseline update mode:

```powershell
./scripts/update-baselines.ps1
# or:
$env:NYX_QUESTBOARD_UPDATE_BASELINES = "1"
dotnet test -c Release
Remove-Item Env:NYX_QUESTBOARD_UPDATE_BASELINES
```

See: `docs/RENDERER_TESTS.md`.

## Install notes (SPT 4.0+)

- Server mods live in `SPT\user\mods\`.
- The mod is hosted by SPT’s C# server web host (ASP.NET endpoint routing); see `docs/HTTP_ROUTING.md`.

## Bundle a release zip

After a successful `Release` build, you can create an installable zip (with `SPT/user/mods/...` layout) using:

```powershell
npm install
npm run bundle
```

The bundle output is written under `dist/`.
