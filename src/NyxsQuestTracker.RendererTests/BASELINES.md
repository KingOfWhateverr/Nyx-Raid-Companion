# QuestBoard renderer snapshots

Baselines live in `Baselines/*.html`.

## How to create/update baselines

From repo root:

PowerShell:
- `$env:NYX_QUESTBOARD_UPDATE_BASELINES = "1"`
- `dotnet test -c Release`

This writes/updates the baseline files.

## Normal CI/local runs

Without the env var, tests compare current output to the stored baselines.
If a baseline is missing, the test writes a `.candidate` file next to it and fails.
