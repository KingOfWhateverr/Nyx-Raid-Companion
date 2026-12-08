# SPT 5.0 Migration Notes (`development-5.0`)

This branch targets the SPT 5.0 prerelease SDK (`SPTushonka.*` `5.0.0-pre.202612031808`).

## Package and namespace details

- NuGet package IDs use `SPTushonka.Common`, `SPTushonka.DI`, `SPTushonka.Server.Core`, and `SPTushonka.Server.Web` on
  `nuget.org`.
- Both `4.1.6` and `5.0.0-pre.202612031808` continue to ship `SPTarkov.*` assemblies and C# namespaces.

## Code changes made for SPT 5.0

- **Prerelease assembly versions (`src/NyxsQuestTracker.Server/NyxsQuestTracker.Server.csproj`):** `AssemblyVersion` and
  `FileVersion` strip any `-...` prerelease suffix from `NyxModVersion`, while `Version` (`InformationalVersion`) retains
  the full SemVer string consumed by `NyxsQuestTrackerMetadata`.
- **`Quest.QuestName` removal (`QuestIndexBuilder`, `QuestDefinitionProjector`):** SPT 5.0
  removed the `QuestName` property from `SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest`. Indexing now reads
  `QuestName` from `ExtensionData` when present in JSON and falls back to `Quest.Name` or `Quest.TemplateId`.

## Moving to stable SPT 5.0.0

Once stable `5.0.0` packages are published:

1. Update `<NyxModVersion>` (e.g., `0.2.0`) and `<NyxSptVersion>5.0.0</NyxSptVersion>` in `Directory.Build.props`.
2. Update `info.version` and `info.spt` in `build.json` and the prerequisite version in `README.md`.
3. Regenerate lockfiles and verify:

```powershell
dotnet restore NyxsQuestTracker.sln --force-evaluate
pwsh -File .\scripts\tasks.ps1 -Task ci
```

## Auditing EFT 1.0+ quest and map data on a fresh SPT 5.0 install

Point the dev-only audit script at a fresh SPT 5.0 install (or its `database/` folder) to harvest live DB signals
(extracts, bosses, loose-loot quest items), apply `Assets/quest-map-overrides.json`, and list any new condition
types, reward handlers, unresolved zones/items/extracts, or event/storyline quest candidates:

```powershell
pwsh -File .\scripts\audit-quest-data.ps1 -SptDatabasePath "<path-to-spt-5.0>" -ReportOut .\tmp\spt5-audit
```
