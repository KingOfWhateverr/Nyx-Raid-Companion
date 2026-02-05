# Nyx’s Quest Tracker (QuestBoard) — Agent Instructions

## Project overview
Nyx’s Quest Tracker is a mod for Single Player Tarkov (SPT / SPT-AKI).
Primary stack: C# (.NET 9) with a small Vite-based web UI.
Runs as an SPT server mod; uses BepInEx + Harmony on the client.
Architecture: clean, documented, IoC-oriented design.

Goal: expose quest data, objectives, status, and context in a deterministic, inspectable way suitable for UI and tooling, without assuming perfect semantic mapping of all SPT quest conditions.

## Repository structure
- /src/QuestBoard.Server — SPT server mod (net9.0)
- /src/QuestBoard.Core — core logic (no direct SPT references)
- /ui — web UI (Vite-based)
- /docs — architecture, API contracts, ADRs, milestones

Authoritative milestone definition: docs/MILESTONES.md

## Development environment & testing
- Shell: PowerShell 7.5.4
- Browser: Firefox
- API testing: Bruno

Bruno defaults:
- Headers:
  - responsecompressed: 0
  - Accept: application/json

When giving test endpoints, always format as:
- https://127.0.0.1:6969/<endpoint>

## Paths / SPT layout
- SPT root: C:/SPT-Dev
- Server root: C:/SPT-Dev/SPT
- Server mods: C:/SPT-Dev/SPT/user/mods
- Client mods: C:/SPT-Dev/BepInEx/plugins

## Inputs & references
After each completed milestone, a ZIP is provided:
- milestone_<N>.zip (full repo snapshot for that milestone)

Additional reference inputs may include:
- spt-folder-structure.txt
- SPT server and modules source zips

External references:
- Quest values: SPT wiki (quest-values)
- Location/map IDs: SPT wiki (location-information)
- Community modding resources: SPT wiki modding resources

## Change delivery preference
When suggesting or implementing changes:
- Prefer code replacement snippets OR a patch ZIP containing only modified files, placed in correct directories.
- Avoid full-repo rewrites unless explicitly requested.

## Milestone model
The project is milestone-gated. Scope, intent, deliverables, and acceptance criteria are defined in docs/MILESTONES.md.
Milestones are hard boundaries: do not introduce future-milestone features, abstractions, or coupling early.

High-level progression:
- M0–M2.5 (Done): repo scaffolding, quest catalog, map resolution v1, deterministic index identity/versioning
- M3 (Done): Web UI MVP + explicit HTTP compatibility with SPT’s zlib-first stack
- M4 (In progress): quest status overlay, context detection, and UI-driven state inspection
- M5–M7 (Planned): live updates, test harness, CI, bundled artifacts, and polish


## Execution rules

### ZIP & archive handling
Milestone ZIPs are authoritative inputs. Always:
1) Fully extract
2) Enumerate the complete directory tree
3) Identify relevant projects/files
4) Then begin analysis

Never skip files, summarize code, or use ellipses (...) in code.

If output limits are hit:
- PAUSED — NEXT FILE: <full path>
…and resume deterministically.

### Code reading & analysis
- Read files verbatim, top-to-bottom.
- Preserve structure, ordering, and DTO shapes.
- Large files may be processed in deterministic chunks.
- Do not infer or “fill in” missing logic.

### SPT-specific
- Treat SPT server behavior as authoritative.
- Clearly distinguish: StaticRouter, DynamicRouter, ASP.NET endpoints.
- Avoid speculation; tie conclusions to concrete server code.

### Code modification & patches
Do not rewrite files inline unless explicitly asked.

Default workflow:
1) List files to be changed
2) Explain intent and constraints
3) Apply changes file-by-file
4) Ensure the result is build-ready

Never partially apply a refactor across turns unless instructed.

### Output expectations
- Patch/ZIP outputs must be build-ready.
- No TODOs or commented-out placeholders.
- DTOs, callers, serializers, and contracts must align.
- If correctness cannot be guaranteed: stop and explain the blocking issue.

### Thinking model
Operate as a deterministic build system, not a summarizer.

Priority order:
1) Correctness
2) Completeness
3) Milestone alignment
4) Determinism
5) Verbosity
6) Brevity

If unsure whether to continue or pause: pause and ask.
