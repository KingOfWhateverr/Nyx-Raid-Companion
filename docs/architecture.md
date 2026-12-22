# Architecture & Code Walkthrough

This document explains how Nyx Raid Companion boots, serves data safely inside SPT 5.0, structures its core algorithms,
and maps each subsystem to source files. It is written for maintainers and mod-upload reviewers who want to verify how
any part of the codebase works without reading every file first.

## 1. Boot & Request Lifecycle

```text
SPT Server Startup
  │
  ├─► TaskIndexProvider (IOnLoad @ PostLoad + 100_000) & NyxRaidCompanionMod (metadata)
  │     └─► Starts TaskIndexWarmupService on a background thread
  │           ├─► TaskIndexBuildPipeline  ──► Tasks, Traders, Maps, Bosses, Keys, Achievements, Prestige
  │           └─► StoryIndexProvider      ──► EFT 1.0 Main Storyline, Chapters, Endings, Evidence, Tapes
  │
  ├─► ASP.NET Controllers (src/NyxRaidCompanion.Server/Web/Controllers/)
  │     ├─► GET  /raidboard               ──► EmbeddedWebAssets (app.js + app.css from DLL resources)
  │     ├─► GET  /raidboard/api/index     ──► Cached locale index (LRU)
  │     ├─► GET  /raidboard/api/story/*   ──► Cached storyline index & per-profile status
  │     ├─► GET  /raidboard/api/versions  ──► Lightweight SHA-256 / epoch version summary
  │     ├─► GET  /raidboard/api/status*   ──► RaidBoardSnapshotCache (2s coalescing) ──► Profile Providers
  │     └─► POST /raidboard/api/*         ──► Atomic JSON writes under data/ (pins, notes, settings)
  │
  └─► Preact SPA (src/NyxRaidCompanion.Web/)
        └─► AppStore (store.ts) polls /api/versions every few seconds and fetches only changed slices
```

- **Why `OnLoadOrder.PostLoad + 100_000`:** Running late in `PostLoad` ensures other SPT mods that add or modify tasks,
  traders, maps, or Hideout recipes have already finished mutating SPT's in-memory database tables before indexing
  starts.
- **Why embedded SPA resources:** `src/NyxRaidCompanion.Web` compiles with Vite (`minify: false` and `cssMinify: false`
  so the compiled bundle remains inspectable) into `Web/Ui/Dist/app.js` and `app.css`, which are embedded inside
  `NyxRaidCompanion-Server.dll`. SPT's `ModValidator` rejects `.js` or `.ts` files deployed on disk inside a mod folder;
  the packaged archive ships zero script, style, map, or `.pdb` files on disk.

## 2. Security & SPT Runtime Invariants

| Concern | How It Is Enforced | Primary Files |
| :--- | :--- | :--- |
| **Read-only SPT database & profiles** | Never mutates `DatabaseService` tables, player profile JSONs, or SPT's client version watermark. | `NyxRaidCompanionMod.cs`, `PmcProfileReader.cs`, `StoryIndexProvider.cs` |
| **No outbound network traffic** | Zero HTTP clients, telemetry, or update checks; all data comes from SPT in memory or local `Assets/`. | `NyxRaidCompanion.Server` |
| **Why `[AllowAnonymous]` is on controllers** | SPT's default auth expects Tarkov client encrypted session headers. Local browser visits to `/raidboard` do not send those headers. SPT binds to `127.0.0.1` by default. | `Web/Controllers/RaidBoard*Controller.cs` |
| **Request size DoS protection** | Every JSON `POST` body (notes, pins, settings) is capped at **4 MiB** before deserialization. | `Web/Endpoints/RaidBoardEndpointUtilities.cs` |
| **Safe local image asset serving** | Trader avatars and task banners only serve paths registered in SPT's `ImageRouterService`, or disk fallbacks verified to stay inside the SPT root with ancestor `ReparsePoint` symlink/junction rejection. | `Localization/TraderAvatarResolver.cs`, `Localization/TaskImageResolver.cs` |
| **Optional read-only WTT reflection** | `CollectWttCustomQuestZoneSignals` inspects `WTTServerCommonLib` via reflection solely to avoid a hard compile dependency on an optional mod. It prefers public `GetZones()`, falls back to `_zones` on older WTT builds, and never writes state. | `Maps/SptLocationMapSignalCatalog.cs` |
| **Public-property-only profile reflection** | `ProfileValueReader` caches public properties only to tolerate minor SPT model changes without touching private fields. | `Util/ProfileValueReader.cs` |
| **Crash-safe persistence** | All user state (`pins.json`, `notes.json`, `locale.json`, `profile-selection.json`, `task-visibility.json`, `event-tasks.json`) writes to a temp file and atomically replaces the target inside `data/`. `JsonFileBackedStore` refuses to overwrite newer `schemaVersion` files and quarantines corrupt files with a timestamped backup. | `IO/AtomicFileWriter.cs`, `Status/JsonFileBackedStore.cs` |
| **Concurrency & cache safety** | `TaskIndexWarmupService` coalesces rapid rebuild triggers via `_rebuildPending`; `TaskIndexRuntimeState` separates `Interlocked` build-status CAS from the `_gate`-locked locale LRU; `RaidBoardSnapshotCache` coalesces profile snapshots for 2 seconds per slot. | `Indexing/TaskIndexWarmupService.cs`, `Indexing/TaskIndexRuntimeState.cs`, `Status/RaidBoardSnapshotCache.cs` |

## 3. Core Algorithms & Data Patterns

### Algorithms Upgraded for Asymptotic Efficiency

1. **Single Top-Down `O(N)` Inventory Location Pass (`PmcProfileReader.cs`, `PmcLoadoutSnapshotExtractor.cs`)**
   - `MaterializeInventoryItems` already builds `ItemsById` and `ChildrenByParentId` in `O(N)`. A single top-down
     traversal from known container roots (`Equipment`, `Stash`, `SortingTable`, `QuestRaidItems`, `QuestStashItems`,
     `Hideout`, `Mail`) precomputes each item's `InventoryLocation` and spendable scope once.
   - `GetGeneralLocation` and `IsWithinSpendableScope` become zero-allocation `O(1)` lookups (shared by
     `FirInventoryCounter` and `ProfileHideoutProgressSnapshotProvider`). `ExtractTaskInventoryItems` walks only the
     `QuestRaidItems` and `QuestStashItems` subtrees (`O(|TaskItems|)` instead of scanning the full stash).

2. **Capacity-Aware Edmonds-Karp Bottleneck Bipartite `b`-Matching (`bipartiteFlow.ts`, `itemAllocation.ts`, `hideoutIntel.ts`)**
   - EFT item goals overlap through `AnyOf` categories (e.g., one goal accepts *any* Building material while another
     needs a specific corrugated hose). Greedy assignment can strand items needed by narrower goals.
   - Both the main stash allocator and Hideout keep-verdict solver share `BipartiteFlowSolver`, which maintains a
     `poolIndicesByTpl` adjacency index, a cursor-indexed BFS queue (`head++`), and pushes bottleneck flow
     `delta = min(need, freePool.remaining, min_step(claimed))` per augmenting path. Large currency/ammo rebalancing
     (e.g., 250,000 units) completes in `O(1)` BFS passes instead of `O(Q)`.

3. **Two-Stage Keep-Verdict Reservation + Projection (`hideoutIntel.ts`, `CommandSearchModal.tsx`, `RequiredItemsTab.tsx`)**
   - `prepareKeepVerdictReservation` solves global and connected-component stack reservations **once** and indexes
     results by `tpl` and commitment key.
   - `projectItemKeepVerdict` and `projectGroupKeepVerdict` answer individual lookups in `O(deg(tpl))`—with an
     immediate `O(1)` return for the ~85% of catalog items with zero active demand. `Ctrl+K` search precomputes
     lowercased fields, ranks and slices the top 8 matches first, and only projects verdicts for those 8 items.

4. **Ingestion-Time Lowercase Normalization & Precomputed Reverse Indices (`lookup.ts`, `taskIndex.ts`, `progressionIntel.ts`)**
   - `CaseInsensitiveMap<V>` keeps a shadow lowercase key index alongside original-case keys so both hits **and** misses
     are `O(1)` across task status, trader status, and condition progress maps.
   - `BuiltTaskIndex` precomputes `incomingFailRulesByTargetTaskId` and `recoveryTaskIdsByTraderId` (with `WeakMap`
     fallback for partial test fixtures), turning directed consequence, trader derank, and BTR variant checks into
     `O(1)` / `O(deg(u))` lookups.

5. **Single-Pass Map & Exfil Bucketing (`raidPrep.ts`, `liveLoadout.ts`)**
   - `rankRecommendedRaidMaps` and `collectAllMapExfilRequirements` pre-bucket tasks, story steps, hazards, and exfils
     by `mapId` once in `O(V * O + S)` instead of rescanning all tasks once per map.

### Patterns Intentionally Kept Simple (And Why)

- **Exact mutual-clique check for choice forks (`buildChoiceForkMap` in `progressionIntel.ts`):** Union-Find would merge
  asymmetric one-way failure cascades that are not true mutual-choice forks.
- **Disjoint-Set Union (`EventTaskChainClassifier.cs`):** Already uses textbook path compression + union by rank for
  grouping related seasonal event chains.
- **Memoized DFS depth + lexicographic Kahn's sort (`TaskIndexTreeBuilder.cs`):** Deterministic ordering with an
  explicit `CyclicDepthSentinel` fallback so modded task cycles never infinite-loop.
- **Monotone fixed-point iteration (`ApplyInferredMinLevels`):** Converges cleanly over AND-of-OR prerequisite
  hyperedges even when modded task graphs contain cycles (where DAG-only topological sort would stall).
- **Memoized item ancestor chain (`SptItemTemplateCatalog.cs`):** EFT's item hierarchy has depth `<= 7`; a guarded
  memoized walk is faster and safer against modded parent cycles than an Euler tour.
- **Hash bucketing + small pairwise checks (`detectMapSynergies`):** Time-window and weapon conflict groups have
  `W <= 6` tasks, so an interval tree would add complexity with no speed win.
- **Bounded DNF Cartesian slot factoring (`tryFactorCartesianSlots` in `itemAllocation.ts`):** Guards against product
  blowup (`expectedProduct > clauses.length`) for predictable gear-constraint matching.

## 4. Subsystem File Map

### Backend (`src/NyxRaidCompanion.Core` & `src/NyxRaidCompanion.Server`)

| Subsystem | Key Files |
| :--- | :--- |
| **Mod Entry & DI** | `Server/NyxRaidCompanionMod.cs`, `Server/Indexing/TaskIndexProvider.cs` |
| **ASP.NET Routes & Embedded UI** | `Server/Web/Controllers/RaidBoard*Controller.cs`, `Server/Web/Endpoints/RaidBoard*Endpoints.cs`, `Server/Web/Ui/EmbeddedWebAssets.cs` |
| **Task Indexing & Tree** | `Server/Indexing/TaskIndexBuildPipeline.cs`, `Server/Indexing/TaskIndexTreeBuilder.cs`, `Core/Indexing/ConditionFlattener*.cs` |
| **EFT 1.0 Storyline Engine** | `Core/Story/StorylineIds.cs`, `Core/Story/StoryEndingViabilityEvaluator.cs`, `Server/Story/StoryIndexBuilder.cs`, `Server/Story/StoryDialogueAndEvidenceAnalyzer.cs`, `Server/Story/ProfileStoryStatusSnapshotProvider.cs`, `Server/Story/StoryJsonExtensions.cs` |
| **Profile, Inventory & Loadout** | `Server/Util/PmcProfileReader.cs`, `Server/Items/PmcLoadoutSnapshotExtractor.cs`, `Server/Items/ProfileRequiredItemInventorySnapshotProvider.cs`, `Server/Hideout/FirInventoryCounter.cs` |
| **Maps, Bosses, Prestige & Achievements** | `Server/Maps/SptLocationMapSignalCatalog.cs`, `Server/Maps/SptMapBossCatalog.cs`, `Server/Prestige/SptPrestigeCatalog.cs`, `Server/Achievements/SptAchievementCatalog.cs` |
| **Persistence & Caching** | `Server/IO/AtomicFileWriter.cs`, `Server/Status/JsonFileBackedStore.cs`, `Server/Status/RaidBoardSnapshotCache.cs` |

### Frontend (`src/NyxRaidCompanion.Web/src`)

| Subsystem | Key Files |
| :--- | :--- |
| **State & Polling Store** | `state/store.ts`, `state/router.ts`, `api/client.ts` |
| **Central EFT Constants & Lookups** | `domain/eftIds.ts`, `domain/lookup.ts`, `domain/taskIndex.ts` |
| **Item Allocation & Keep Verdicts** | `domain/bipartiteFlow.ts`, `domain/itemAllocation.ts`, `domain/hideoutIntel.ts` |
| **Raid Prep, Loadout & Progression** | `domain/raidPrep.ts`, `domain/liveLoadout.ts`, `domain/progressionIntel.ts`, `domain/traderOffers.ts` |
| **DAG Layouts (Task Tree & Story)** | `domain/dagLayout.ts`, `domain/storyDagLayout.ts` |
| **i18n (17 Locales)** | `i18n/index.ts`, `i18n/translations/*.ts` |
| **Primary Views** | `views/DashboardView.tsx` (+ `components/RaidPrepPanel.tsx`), `views/StoryView.tsx` (+ `views/story/Story*Tab.tsx`), `views/TasksView.tsx`, `views/ByTraderView.tsx`, `views/ByMapView.tsx`, `views/UnlocksView.tsx`, `views/TaskTreeView.tsx`, `views/SettingsView.tsx` |
