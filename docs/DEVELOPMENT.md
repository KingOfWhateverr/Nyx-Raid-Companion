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
$env:NYX_SPT_ROOT = "C:\SPT-Dev"            # SPT root (contains the "SPT" server folder)
$env:NYX_SPT_MODFOLDER = "NyxsQuestTracker"  # folder name under SPT/user/mods
```

Then build:

```powershell
dotnet build -c Release
```

Expected output (after build):

- `src/NyxsQuestTracker.Server/bin/Release/net9.0/NyxsQuestTracker-Server.dll`

### Plain JSON in tooling

For JSON endpoints, add:

- `Accept: application/json`

Examples are in `docs/DEV_TESTING.md` (manual API validation).

## Install notes (SPT 4.0+)

- Server mods live in `SPT\user\mods\`.
- The mod is hosted by SPT’s C# server web host (ASP.NET endpoint routing); see `docs/HTTP_ROUTING.md`.

## Bundle a release zip

After a successful `Release` build, you can create an installable patch zip (with `SPT/user/mods/...` layout) using:

```powershell
pwsh -File .\scripts\package-mod.ps1 -Configuration Release
```

The package output is written under `dist/` and can be extracted directly into the SPT root directory.
