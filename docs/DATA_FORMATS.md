# Data formats and parsing rules

This document describes the current parsing contract used by the indexer.

## Parsing stance

- A quest or objective is treated as fully parsed or explicitly broken.
- Unknown condition types are preserved and surfaced.
- Parsing failures should not silently change identity, ordering, or resolution state.

## Raw quest objects

Quests are sourced from the SPT quest database. The indexer expects a strict shape for the fields it uses:

- `name` (string): includes the quest id prefix in the form `"{questId} ..."`
  - `questId` is parsed from the prefix token
- `traderId` (string): trader identifier
- `conditions` (object): contains known top-level condition groups
  - the indexer currently reads `AvailableForFinish` conditions for objective rows

If `questId` cannot be parsed from `name`, the quest is treated as broken and excluded from the index.

## Objective rows

Objective rows are produced by flattening the quest's `conditions.AvailableForFinish` tree.

### Containers versus leaves

- **Leaf**: a condition object that becomes one objective row
- **Container**: a condition object that groups sub-conditions and does not itself become a row

Currently the only container treated specially is:

- `CounterCreator`
  - sub-conditions appear under `counter`
  - the container itself never becomes a row

### CounterCreator inheritance

When flattening a `CounterCreator`, the flattener attempts to resolve map context from child conditions. If a map
can be determined, that map may be inherited by leaves within the same container.

This inheritance is intentionally narrow and should not be generalized into a promise that all nested condition
shapes share context.

## Condition identity

Every objective row is linked to a condition GUID.

Resolution order is implemented in `ConditionIdResolver`:

1. `id` (preferred)
2. `_id`
3. typed sub-object: `{conditionTypeCamel}.id`
4. `counter.id` for `CounterCreator` shapes
5. deterministic synthesized GUID when no parseable GUID exists

Synthesized GUIDs are stable and deterministic. The origin is tracked via `IdSource` and `IsSynthetic`.

## Map resolution

Map resolution is rule-based and intentionally incomplete.

- Some condition types resolve directly to synthetic maps, such as `Any Location`, `No Map`, `Hideout`, and
  `Arena`.
- Zone- or exfil-based conditions query lookup tables such as:
  - `placeItemZoneId`
  - `visitZoneId`
  - `inZone.zoneIds`
  - `exfilIds`

Unknown or missing zone IDs should remain unresolved so incorrect mappings stay visible during review.
