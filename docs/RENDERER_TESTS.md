# Renderer snapshot tests

The QuestBoard HTML UI is tested using snapshot baselines in:

- `src/NyxsQuestTracker.RendererTests/`

## Run tests

From repo root:

```powershell
dotnet test -c Release
```

## Update baselines

Baselines are updated only when explicitly requested.

### Option A: helper script

```powershell
./scripts/update-baselines.ps1
```

### Option B: env var

```powershell
$env:NYX_QUESTBOARD_UPDATE_BASELINES = "1"
dotnet test -c Release
Remove-Item Env:NYX_QUESTBOARD_UPDATE_BASELINES
```

## Where baselines live

- `src/NyxsQuestTracker.RendererTests/Baselines/`

## How diffs work

When a snapshot differs from its baseline, the test fails and prints a diff that is intended to be actionable (showing where the HTML changed).

## Candidate files

When a baseline is missing, the test writes a `*.html.candidate` file next to the expected baseline to make adoption intentional. These files are intended to be local artifacts and should be ignored by git.
