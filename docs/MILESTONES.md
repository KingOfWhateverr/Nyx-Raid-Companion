# Nyx’s Quest Tracker — Long‑Form Milestones

This document contains the authoritative, long‑form milestone definitions for the project. It is derived from the original project context and is intended to be stable, explicit, and referenceable.

---

## Milestone 0 — Repository, Standards, and Build Scaffolding (Done)

### Purpose
Establish a clean, deterministic foundation before any gameplay data is processed.

### Deliverables
- GitHub repository created with structure:
  - `/src/QuestBoard.Server` (net9.0)
  - `/src/QuestBoard.Core` (net9.0 or netstandard2.1; **no SPT references**)
  - `/ui` (legacy/experimental; not shipped in SPT runtime — SPT ModValidator blocks `.js/.ts`)
  - `/docs` (Architecture, API, ADRs)
- Shared build tooling (`build.json` / `build.mjs`) adapted from AQC
- `.editorconfig`, analyzers enabled, nullable reference types enabled
- XML documentation for all public APIs

### Acceptance Criteria
- Server mod builds successfully
- Mod loads in SPT
- At least one HTTP endpoint returns valid `OK` JSON

---

## Milestone 1 — Quest Catalog and Condition Flattening (Done)

### Purpose
Create a complete, inspectable catalog of quests and objectives without assuming full semantic understanding.

### Deliverables
- Quest index built from `QuestHelper.GetQuestsFromDb()`
- Flatten `AvailableForFinish` conditions into objective rows
- Unknown or custom condition types tracked but not treated as fatal

### Acceptance Criteria
- `GET /questboard/api/index` returns quests with objective counts

---

## Milestone 2 — Map Resolution v1 and Diagnostics (Done)

### Purpose
Begin attaching spatial meaning to objectives while preserving visibility into failures.

### Deliverables
- `MapResolver` backed by the SPT location database
- Map display-name normalization via locationId/alias (quest zone IDs intentionally remain unresolved until a client-side exporter is introduced)
- Debug endpoints for:
  - condition types
  - condition shapes
  - per‑quest inspection

### Acceptance Criteria
- Some objectives resolve to concrete map IDs
- Unresolved objectives are explicitly visible and countable

---

## Milestone 2.5 — Index Identity, Versioning, and Determinism (Done)

### Purpose
Lock down the data contract before UI work to prevent churn and enable safe diffing.

### Deliverables
- Stable identifiers:
  - `QuestId`
  - `ObjectiveId = "{QuestId}:{ConditionId}"`
- Index metadata:
  - `IndexVersion`
  - `GeneratedAtUtc`
  - `BuildDurationMs`
- Explicit ordering guarantees for:
  - quests
  - objectives within quests
- Documented guarantees in `/docs/API.md`

### Acceptance Criteria
- Repeated calls to `/questboard/api/index` with unchanged data produce:
  - identical ordering
  - identical IDs
  - unchanged `IndexVersion`
- UI/client can safely skip re‑render when `IndexVersion` is unchanged

---

## Milestone 3 — Web UI MVP and HTTP Compatibility Contract (In Progress)

### Purpose
Deliver a usable UI without fighting SPT’s zlib‑first HTTP stack, while complying with SPT ModValidator constraints.

### Constraints
- SPT 4.x rejects server mod folders that contain `*.js` or `*.ts`.
- QuestBoard must remain dynamic without adding new endpoints/routes.

### Deliverables
- Server-rendered HTML UI (no external JS/TS bundles):
  - `GET /questboard`
  - `GET /questboard/settings`
  - `GET /questboard/css/site.css`
- Explicit HTTP contract for JSON endpoints:
  - browser/dev tooling sends `responsecompressed: 0` and `Accept: application/json`
  - server returns plain JSON for those requests
- UI features:
  - views: By Trader / By Map / By Name / Items / Global graph
  - filters via querystring (rendering only; determinism preserved)
- API responses are `no-store`; CSS is cache-friendly.

### Acceptance Criteria
- UI loads in a browser without manual decompression
- `/questboard/api/index` returns readable JSON when `responsecompressed: 0` is set
- No new endpoints beyond the stable `/questboard` UI + `/questboard/api/...` APIs

---

## Milestone 4 — Quest Status Overlay and Completion Semantics

### Purpose
Expose quest progress safely without assuming all conditions map cleanly to objectives.

### Deliverables
- `/questboard/api/status` endpoint exposing:
  - quest status
  - completed condition IDs
  - per‑objective state: `Complete`, `InProgress`, `Unknown`
- Documented completion rules:
  - condition‑to‑objective mapping
  - OR / grouped / counter conditions
- Telemetry:
  - count of unknown or partially mapped objectives
- Status metadata:
  - `StatusVersion`
  - `GeneratedAtUtc`

### Acceptance Criteria
- Changing quest progress in‑game updates `/api/status`
- UI reflects completed, in‑progress, and unknown objectives explicitly
- Polling‑based refresh is sufficient

---

## Milestone 5A — Current Map Context

### Purpose
Answer “where am I right now?” independently of live transport.

### Deliverables
- Reliable detection of:
  - current profile
  - current map
  - in‑raid vs out‑of‑raid
- `/questboard/api/context` returning:
  - `profileId`
  - `currentMapId`
  - `inRaid`
  - `ContextVersion`
  - `UpdatedAtUtc`
- UI auto‑focuses current map on context change

### Acceptance Criteria
- Entering a raid updates context quickly
- UI focuses the active map without manual refresh

---

## Milestone 5B — Live Update Transport

### Purpose
Reduce polling without tightly coupling UI and server.

### Deliverables
- Optional SSE or WebSocket transport
- Push notifications limited to version changes:
  - `IndexVersion`
  - `StatusVersion`
  - `ContextVersion`
- UI selectively refetches affected endpoints

### Acceptance Criteria
- UI updates without tight polling loops
- Polling remains as a fallback

---

## Milestone 6 — Core Test Harness and Fixtures

### Purpose
Make CI feasible and meaningful before wiring it up.

### Deliverables
- Core fully decoupled from SPT runtime types via interfaces
- Test fixtures:
  - quest DB snapshots
  - location DB subsets
  - profile quest status samples
- Unit tests covering:
  - condition flattening
  - map resolution rules
  - unknown/custom condition handling
  - objective completion derivation

### Acceptance Criteria
- Core tests run without SPT present
- Tests cover both happy‑path and unknown cases

---

## Milestone 7 — CI and Bundled Artifacts

### Purpose
Automate validation once the test surface is real.

### Deliverables
- GitHub Actions workflows:
  - build Core and Server
  - run Core tests
  - bundle mod artifact ZIP
- Artifact naming/versioning tied to commit or tag

### Acceptance Criteria
- PR builds produce a downloadable mod ZIP
- CI failures are deterministic and actionable
