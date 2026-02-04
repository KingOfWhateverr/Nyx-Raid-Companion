# Architecture

## Components

- **NyxsQuestTracker.Server** (SPT server mod, .NET 9)
  - Registers HTTP routes using **ASP.NET endpoint routing** on SPT’s C# web host.
  - Uses a capture + registrar mechanism so endpoints are registered deterministically once the host `WebApplication` exists.
    - See: `docs/HTTP_ROUTING.md`
  - Loads the SPT locations database from disk (Milestone 2) to build a `MapCatalog`.
  - Builds and caches:
    - quest index DTO (`/questboard/api/v1/index`)
    - quest tree index (`/questboard/api/index`)
    - diagnostics (`/questboard/api/debug/*`)
  - Serves a **server-rendered HTML UI** (no external `.js/.ts` bundles; SPT ModValidator blocks them).
  - (Milestone 4+) Computes per-profile status overlays (`/questboard/api/status`).

- **NyxsQuestTracker.Core** (pure library, .NET 9; no SPT runtime references)
  - Data models + condition flattening logic.
  - Map resolution logic that operates on a simple `MapCatalog`.
  - Unit-testable.

- **Renderer snapshot tests** (`NyxsQuestTracker.RendererTests`)
  - Snapshot-based regression tests for server-rendered HTML.
  - Baseline update mode via `NYX_QUESTBOARD_UPDATE_BASELINES=1`.
  - See: `docs/RENDERER_TESTS.md`.

---

## Data flow

### Index build (v1 DTO) — `/questboard/api/v1/index`

1. Endpoint request enters `NyxsQuestTrackerWebAppEndpoints`.
2. `QuestIndexProvider` returns a cached build, or builds a new one when `rebuild=1` is requested.
3. Quest definitions are read from SPT’s quest DB (`QuestHelper.GetQuestsFromDb()`).
4. Core condition flattening walks each quest’s `AvailableForFinish` tree and produces objective roots + leaf conditions.
5. Server map resolution runs:
   - `SptLocationDbMapCatalogProvider` loads the locations DB and builds a `MapCatalog` (cached)
   - `MapResolver` uses leaf hints (`zoneId`, `locationId`, `target`) to attach `{ id, name, source }`.
6. DTO is returned with deterministic ordering + stable identifiers.

### Tree index — `/questboard/api/index`

Returns the current tree index used by the HTML UI. Optional flags can include unresolved objective payloads and/or write debug output to disk.

Contract details and deterministic guarantees: `docs/api-index.md`.

---

## Web UI rendering

Routes:

- `GET /questboard`
- `GET /questboard/settings`
- `GET /questboard/css/site.css`

Rendering is performed in-process (C# string builder renderers). “Dynamic UI” features are querystring-driven and affect **rendering only** (not indexing).

Render flags: `docs/RENDER_FLAGS.md`.
