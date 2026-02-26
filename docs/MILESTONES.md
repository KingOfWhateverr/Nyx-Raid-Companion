# Milestones — Nyx’s Quest Tracker

This document defines scope boundaries for each milestone.

---

## Active Roadmap

### M4 — Quest Status Overlay (In Progress)

- Profile-based quest status ingestion
- Objective completion state derivation
- Found-in-raid item detection
- Hand-in progress calculation
- Fail condition visibility
- Profile snapshot endpoints

---

### M5 — Context Detection (Planned)

- Live map context awareness
- Active raid state correlation
- Context-sensitive UI enhancements

No speculative hooks until explicitly required.

---

### M6 — Live Updates (Planned)

- Incremental refresh strategy
- Minimal recomputation model
- Deterministic diff-based updates

---

### M7 — Validation Workflow, CI & Bundled Artifacts (Planned)

- Manual/API validation workflow alignment
- Release packaging automation
- CI-ready build script alignment
- Deterministic build and validation execution

---

## Historical Archive (Authoritative)

This archive section remains authoritative for completed historical scope.

### M0 — Repository Scaffolding (Complete)

- Solution structure
- Core vs Server separation
- Deterministic project layout
- Baseline build stability

---

### M1 — Quest Catalog (Complete)

- Raw quest ingestion
- Deterministic quest indexing
- Identity stability guarantees
- Canonical ID/versioning strategy

---

### M2 — Map Resolution v1 (Complete)

- Objective-level map resolution
- Initial alias handling
- Deterministic multi-map tagging
- Stable map catalog

---

### M2.5 — Deterministic Index Identity & Versioning (Complete)

- Stable identity across rebuilds
- Canonical ordering
- Version-safe DTO contracts

---

### M3 — Web UI MVP (Complete)

- Server-rendered HTML UI
- Quest listing & filtering
- Deterministic rendering
- Explicit HTTP compatibility with SPT’s zlib-first stack
- ASP.NET endpoint registration via Harmony capture

No Vite-based UI.
No client-side application framework.
All rendering is server-side.

---

## Milestone Rules

- If repo behavior diverges from this document, update this file.
- Do not backport M5+ abstractions into earlier milestones.
- Determinism always overrides convenience.
