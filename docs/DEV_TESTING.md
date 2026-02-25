# Developer testing (minimal)

## Base URL

- `https://127.0.0.1:6969`

## Recommended JSON header

- `Accept: application/json`

## Quick checks

```powershell
curl.exe -k -H "Accept: application/json" https://127.0.0.1:6969/questboard/ping
curl.exe -k -H "Accept: application/json" https://127.0.0.1:6969/questboard/api/v1/index
curl.exe -k -H "Accept: application/json" https://127.0.0.1:6969/questboard/api/profiles
curl.exe -k -H "Accept: application/json" "https://127.0.0.1:6969/questboard/api/status?profileId=<id>"
```

## Debug checks

```powershell
curl.exe -k -H "Accept: application/json" https://127.0.0.1:6969/questboard/debug/location-hints
curl.exe -k -H "Accept: application/json" "https://127.0.0.1:6969/questboard/debug/raw-quest-db?ids=<questId>"
```

## UI checks

- `https://127.0.0.1:6969/questboard`
- `https://127.0.0.1:6969/questboard?view=settings`

## Route authority

If docs and behavior disagree, trust:

- `src/NyxsQuestTracker.Server/NyxsQuestTrackerWebAppEndpoints.cs`
