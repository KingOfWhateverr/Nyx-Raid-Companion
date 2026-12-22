# SPT 5.0 Migration Notes (`development-5.0`)

This document tracks the differences between SPT `4.1.x` (branch `spt-4.1`) and the SPT 5.0 prerelease SDK
(`SPTushonka.*` `5.0.0-pre.202612220019` on branch `development-5.0`) so merges between branches preserve compatibility.

## Package and namespace details

- NuGet package IDs use `SPTushonka.Common`, `SPTushonka.DI`, `SPTushonka.Server.Core`, and `SPTushonka.Server.Web` on
  `nuget.org`.
- Both `4.1.6` and `5.0.0-pre.202612220019` continue to ship `SPTarkov.*` assemblies and C# namespaces.
- **`packages.lock.json` per branch:** Each branch maintains its own `packages.lock.json` files because SPT 5.0
  packages resolve a different transitive dependency graph than SPT 4.1.6. After cherry-picking fixes from `spt-4.1`
  into `development-5.0`, re-evaluate the 5.0 lockfiles instead of keeping 4.1 lockfile entries:

  ```powershell
  dotnet restore NyxRaidCompanion.sln --force-evaluate
  ```

## Code and SDK model differences

- **Prerelease assembly versions (`src/NyxRaidCompanion.Server/NyxRaidCompanion.Server.csproj`):** `AssemblyVersion`
  and `FileVersion` strip any `-...` prerelease suffix from `NyxModVersion`, while `Version` (`InformationalVersion`)
  retains the full SemVer string (`2.0.0-beta.1`) consumed by `NyxRaidCompanionMetadata`.
- **`Quest.QuestName` removal (`QuestIndexBuilder`, `QuestDefinitionProjector`):** SPT 5.0 removed the `QuestName`
  property from `SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest`. Indexing reads `QuestName` from `ExtensionData`
  when present in JSON and falls back to `Quest.Name` or `Quest.TemplateId`.
- **`Achievement.ShowProgress` nullability (`SptAchievementCatalog`):** `Achievement.ShowProgress` is `bool?` in SPT
  4.1 (`achievement.ShowProgress ?? false`) and non-nullable `bool` (`achievement.ShowProgress`) in SPT 5.0.
- **`TaskConditionCounter.Value` type:** `TaskConditionCounter.Value` changed from `double?` to `int` in SPT 5.0.
  Production snapshot readers inspect counters via `PmcProfileReader` and `ProfileValueReader` so numeric extraction
  stays compatible, while test fixtures on `development-5.0` assign integer literals (`Value = 5`).
- **`StringOrInt` constructor (`Reward.TraderId`):** SPT 4.1 test fixtures construct `new StringOrInt(traderId, null)`,
  whereas SPT 5.0 uses the single-argument constructor `new StringOrInt(traderId)`.
- **C# `required` members across EFT tables and test fixtures:** SPT 5.0 adds `required` properties across core EFT
  and SPT table models (`TemplateTable`, `Achievement`, `LocationBase`, `Exit`, `HideoutProduction`, `Quest`,
  `QuestConfig`, `QuestConditionCounter`, etc.). Test fixtures on `development-5.0` satisfy them either by:
  - populating full object initializers (for example in `AchievementProgressSnapshotTests`, `RequiredItemsInventoryTests`,
    and `SptHideoutCatalogTests`), or
  - allocating minimal test doubles via `RuntimeHelpers.GetUninitializedObject(typeof(...))` and setting only the tested
    properties via reflection (used in `SptMapExfilCatalogTests` for `TemplateTable`, `LocationBase`, and `Exit`).

- **`QuestConfig` SPT 5.0 additions (`SptTaskConfigProvider`):** SPT 5.0 adds `WithheldQuests`, `RetiredQuests`
  (added in `5.0.0-pre.202612220019`), `HiddenVariableGates`, `SharedAssortUnlocks`, `QuestLocationUnlocks`, and
  `FixedRepeatableQuests`. Both `WithheldQuests` and `RetiredQuests` are excluded from side-task projection.
- **EFT 1.0 storyline tables (`StoryIndexProvider` / `StoryIndexBuilder`):** `TemplateTable` adds `MainQuests`,
  `MainQuestNotes`, `QuestChains`, `QuestVariables`, `VariableGroups`, `Dialogue`, `Endings`, and `Tapes`, indexed
  separately under `/raidboard/api/story/index` and `/raidboard/api/story/status`.

## Moving to stable SPT 5.0.0

Once stable `5.0.0` packages are published:

1. Update `<NyxModVersion>` and `<NyxSptVersion>5.0.0</NyxSptVersion>` in `Directory.Build.props`.
2. Update `info.version` and `info.spt` in `build.json`, `src/NyxRaidCompanion.Web/package.json`, and
   `src/NyxRaidCompanion.Web/package-lock.json`, plus the prerequisite version in `README.md`.
3. Regenerate lockfiles and verify:

```powershell
dotnet restore NyxRaidCompanion.sln --force-evaluate
pwsh -File .\scripts\tasks.ps1 -Task ci
```

## Auditing EFT 1.0+ quest and map data on a fresh SPT 5.0 install

Point the dev-only audit script at a fresh SPT 5.0 install (or its `database/` folder) to harvest live DB signals
(extracts, bosses, loose-loot task items), read `SPT_Data/configs/quest.json`, apply `Assets/task-map-overrides.json`,
validate storyline chapters/endings/tapes/evidence/advisories/keys/banners/bosses, and list any new condition types,
reward handlers, or unresolved zones/items/extracts:

```powershell
pwsh -File .\scripts\audit-task-data.ps1 -SptDatabasePath "<path-to-spt-5.0>" -ReportOut .\tmp\spt5-audit
```
