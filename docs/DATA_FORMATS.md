# Data formats and parsing rules

This document describes the **current** parsing contract used by the indexer. The goal for Milestone 3+ is **determinism**:

- A quest/objective is treated as **fully parsed** or **explicitly broken** (tracked via diagnostics).
- Unknown condition types are preserved and surfaced; they do not silently change ordering or identity.

## Raw quest objects

Quests are sourced from the SPT quest DB. The indexer expects a strict shape for the fields it uses:

- `name` (string): includes the quest id prefix in the form `"{questId} ..."`.
  - `questId` is parsed from the prefix token.
- `traderId` (string): trader identifier.
- `conditions` (object): contains known top-level condition groups.
  - This indexer currently reads **AvailableForFinish** conditions for objective rows.

If `questId` cannot be parsed from `name`, the quest is treated as broken and excluded from the index.

## Objective rows

Objective rows are produced by flattening the quest’s `conditions.AvailableForFinish` tree.

### Containers vs leaves

- **Leaf**: a condition object that becomes one objective row.
- **Container**: a condition object that groups sub-conditions and does not itself become a row.

Currently the only container treated specially is:

- `CounterCreator` (container)
  - sub-conditions appear under `counter`
  - `CounterCreator` itself never becomes a row

### CounterCreator inheritance (map only)

When flattening a `CounterCreator` container, the flattener attempts to resolve map context from the container’s sub-conditions. If a map can be determined (e.g. a `Location` sub-condition), that map is inherited by **all** leaves within the same container.

This inheritance is **not** applied outside `CounterCreator`.

## Condition identity

Every objective row is linked to a **condition GUID**.

Resolution order is implemented in `ConditionIdResolver`:

1. `id` (preferred)
2. `_id`
3. typed sub-object: `{conditionTypeCamel}.id`
4. `counter.id` (for CounterCreator shapes)
5. deterministic synthesized GUID when no parseable GUID exists

Synthesized GUIDs are stable and deterministic (hash → GUID). The origin is tracked via `IdSource` and `IsSynthetic`.

## Map resolution

Map resolution is currently rule-based and intentionally incomplete.

- Some condition types resolve directly to synthetic maps:
  - `Any Location`, `No Map`, `Hideout`, `Arena`
- Zone/exfil-based conditions query placeholder lookup tables:
  - `placeItemZoneId`
  - `visitZoneId`
  - `inZone.zoneIds`
  - `exfilIds`

At this stage, those tables intentionally return **Unresolved** for unknown/missing zone IDs so incorrect mappings are visible in the UI.
Populating these tables requires a client-side quest zone exporter (quest triggers are not described by the server locations DB).
