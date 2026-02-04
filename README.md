# Nyx’s Quest Tracker

Server-side quest parsing and a localhost Web UI for **SPT Tarkov (SPT-AKI) 4.0.10**.

Nyx’s Quest Tracker focuses on extracting, normalizing, and exposing quest and objective data from SPT in a deterministic, UI-friendly format, with explicit handling of unknown or ambiguous quest conditions.

---

## Repo layout

- `src/NyxsQuestTracker.Server/` — SPT server mod (.NET 9)
- `src/NyxsQuestTracker.Core/` — pure logic/types (netstandard2.1 or .NET 9; **no SPT runtime references**)
- `ui/` — legacy/experimental UI sources (not shipped in SPT runtime; SPT ModValidator blocks `.js/.ts`)
- `docs/` — architecture, API docs, ADRs
- `scripts/` — local dev/build helpers

---

## Project status & roadmap

Project progress is tracked via explicit milestones. Completed milestones are marked **[Done]**.

---

### **[Done] Milestone 0 — Repo + standards + build scaffolding**

**Deliverables**
- GitHub repo created with:
  - `/src/NyxsQuestTracker.Server` (.NET 9)
  - `/src/NyxsQuestTracker.Core` (.NET 9; no SPT references)
  - `/docs` (Architecture, API, ADRs)
  - `/docs` (Architecture, API, ADRs)
- `build.json` / `build.mjs` bundler adapted from AQC
- `.editorconfig`, analyzers enabled, nullable enabled
- XML documentation for all public APIs

**Acceptance**
- Server mod builds and loads in SPT
- One endpoint returns `OK` JSON

---

### **[Done] Milestone 1 — Quest catalog + condition flattening**

**Deliverables**
- Build quest index from `QuestHelper.GetQuestsFromDb()`
- Flatten `AvailableForFinish` conditions into objective rows
- Track unknown condition types without failing index generation

**Acceptance**
- `GET /questboard/api/index` returns quests and objective counts

---

### **[Done] Milestone 2 — Map resolution v1 + diagnostics**

**Deliverables**
- `MapResolver` backed by the locations database for map IDs + display names (locationId/alias only; quest zone IDs remain unresolved until a client exporter exists)
- Debug endpoints for:
  - condition types and shapes
  - per-quest objective inspection

**Acceptance**
- At least some objectives resolve to concrete map IDs
- Unknown or unresolved objectives are visible and countable

---

### **[Done] Milestone 2.5 — Index identity, versioning, and determinism**

**Purpose**  
Lock down the data contract before UI work begins. Prevents UI churn, enables diffing, and simplifies later live updates.

**Deliverables**
- Stable identifiers:
  - `QuestId`
  - `ObjectiveId = "{QuestId}:{ConditionId}"`
- Index metadata:
  - `IndexVersion` (monotonic integer or GUID)
  - `GeneratedAtUtc`
  - `BuildDurationMs`
- Explicit ordering guarantees for:
  - quests
  - objectives within quests
- Guarantees documented in `docs/API.md`

**Acceptance**
- Repeated calls to `/questboard/api/index` with no underlying data changes produce:
  - identical ordering
  - identical IDs
  - unchanged `IndexVersion`
- UI / clients can safely skip re-render when `IndexVersion` is unchanged

---

### **Milestone 3 — Web UI MVP + HTTP compatibility contract**

**Purpose**  
Deliver a working UI and JSON APIs without fighting SPT’s zlib-first HTTP stack.

**Deliverables**
- Server-rendered HTML UI (no external JS/TS bundles; SPT ModValidator blocks `.js/.ts`):
  - `GET /questboard`
  - `GET /questboard/settings`
  - `GET /questboard/css/site.css`
- Explicit HTTP client contract for JSON endpoints:
  - `responsecompressed: 0`
  - `Accept: application/json`
- API behavior:
  - browser/dev tooling with `responsecompressed: 0` → plain JSON
  - SPT native clients (no header) → default SPT response behavior
- UI features:
  - Views: By Trader / By Map / By Name / Items / Global graph
  - Basic filters via querystring (deterministic; rendering only)

**Acceptance**
- UI loads in Firefox at `https://127.0.0.1:6969/questboard`
- JSON APIs return readable JSON when `responsecompressed: 0` is set
- No new endpoints beyond the stable `/questboard` UI + `/questboard/api/...` APIs

---

### **Milestone 4 — Quest status overlay with explicit completion semantics**
 — Quest status overlay with explicit completion semantics**

**Purpose**  
Expose quest progress safely, without pretending all conditions map cleanly to objectives.

**Deliverables**
- `/questboard/api/status` endpoint exposing:
  - quest status
  - completed condition IDs
  - per-objective state:
    - `Complete`
    - `InProgress`
    - `Unknown`
- Documented completion rules:
  - condition → objective mapping
  - OR / grouped / counter condition handling
- Telemetry:
  - count of objectives with unknown or partial mappings
- Status metadata:
  - `StatusVersion`
  - `GeneratedAtUtc`

**Acceptance**
- Changing quest progress in-game updates `/api/status`
- UI reflects completed, in-progress, and unknown objectives explicitly
- Polling-based refresh is sufficient

---

### **Milestone 5A — Current map context**

**Purpose**  
Solve “where am I right now?” independently of live transport.

**Deliverables**
- Reliable detection of:
  - current profile
  - current map
  - in-raid vs out-of-raid
- `/questboard/api/context` endpoint:
  - `profileId`
  - `currentMapId`
  - `inRaid`
  - `ContextVersion`
  - `UpdatedAtUtc`
- UI behavior:
  - auto-focus current map when context changes

**Acceptance**
- Enter raid on map X → `/api/context` updates quickly
- UI focuses map X without manual refresh

---

### **Milestone 5B — Live update transport**

**Purpose**  
Improve responsiveness without coupling the UI to heavy polling.

**Deliverables**
- Optional SSE or WebSocket transport
- Push version-change notifications only:
  - `IndexVersion`
  - `StatusVersion`
  - `ContextVersion`
- UI selectively refetches affected endpoints

**Acceptance**
- UI updates without tight polling loops
- Polling remains as a fallback if transport is unavailable

---

### **Milestone 6 — Core test harness + fixtures (revised)**

**Purpose**  
Make CI feasible and meaningful before wiring it up.

**Deliverables**
- Core decoupled from SPT runtime types via interfaces
- Test fixtures:
  - quest DB snapshots
  - location DB subset
  - profile quest-status samples
- Unit tests for:
  - condition flattening
  - map resolution rules
  - unknown / custom condition handling
  - objective completion derivation logic

**Acceptance**
- Core tests run without SPT present
- Tests cover both happy-path and unknown cases

---

### **Milestone 7 — CI + bundled artifacts**

**Purpose**  
Automate validation once the test surface is real.

**Deliverables**
- GitHub Actions:
  - build Core + Server
  - run Core tests
  - bundle mod artifact ZIP
- Artifact naming and versioning tied to commit or tag

**Acceptance**
- PR builds produce a downloadable ZIP
- CI failures are deterministic and actionable

---

## Endpoints

Base path:

- `/questboard...`

UI:

- `GET /questboard`
- `GET /questboard/settings`
- `GET /questboard/css/site.css`

Operational:

- `GET /questboard/ping`

Index APIs:

- `GET|POST /questboard/api/index` (tree format; supports `rebuild`, `includeUnresolved*`, `writeFile`)
- `GET|POST /questboard/api/v1/index` (versioned v1 DTO)

Status APIs (Milestone 4):

- `GET /questboard/api/profiles`
- `GET /questboard/api/status?profileId=<id>`

Admin:

- `POST /questboard/api/admin/rebuild`
- `GET /questboard/api/admin/rebuild/status`

Debug:

- `GET|POST /questboard/api/debug/conditions`
- `GET|POST /questboard/api/debug/quest-locales`
- `GET|POST /questboard/api/debug/condition-locale-trace`
- `GET /questboard/api/v1/debug/derived-zones`
- `GET /questboard/api/v1/debug/quest-zones`
- `GET|POST /questboard/api/v1/client/zones`

See `docs/API.md`, `docs/api-index.md`, and `docs/DEV_TESTING.md` for contracts and testing helpers.

---

## Dev note: SPT root vs server root

This repo uses the following conventions:

- `NYX_SPT_ROOT` = **SPT root** (e.g. `C:\SPT-Dev`)
- Server root = `<NYX_SPT_ROOT>\SPT`  
  (contains `user\mods`, `Aki_Data` / `SPT_Data`, etc.)

---

## Public repo hygiene

This project is intended to be public. Before committing (and periodically thereafter), remove local build outputs and IDE caches to avoid committing files that may embed absolute paths.

```powershell
pwsh -File .\scripts\clean-working-tree.ps1
