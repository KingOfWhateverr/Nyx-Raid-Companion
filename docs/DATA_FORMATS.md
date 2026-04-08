# Data formats and parsing rules

This file describes how the indexer currently reads quest data.

## Parsing stance

- Parse a quest or objective enough to index it, or treat it as broken.
- Keep unknown condition types visible.
- Do not let parse failures silently change ids, ordering, or resolution state.

## Raw quest objects

Quests come from the SPT quest database. The indexer only relies on the fields it actually reads:

- `name` (string): includes the quest id prefix in the form `"{questId} ..."`
  - `questId` is read from the prefix token
- `traderId` (string): trader identifier
- `conditions` (object): contains the known top-level condition groups
  - the indexer currently reads `AvailableForFinish` to build objective rows

If `questId` cannot be read from `name`, the quest is treated as broken and skipped.

## Objective rows

Objective rows come from flattening the quest's `conditions.AvailableForFinish` tree.

### Containers versus leaves

- **Leaf**: a condition object that becomes one objective row
- **Container**: a condition object that groups sub-conditions and does not itself become a row

Right now the only special-case container is:

- `CounterCreator`
  - child conditions live under `counter`
  - the container itself never becomes a row

### CounterCreator inheritance

When flattening a `CounterCreator`, the flattener may pick up map context from child conditions. If it can,
that context may be reused for leaves in the same container.

This is narrow on purpose. Do not assume every nested shape shares context the same way.

## Condition identity

Every objective row is tied back to a condition id from the source data.

`ConditionIdResolver` checks ids in this order:

1. `id` (preferred)
2. `_id`
3. typed sub-object: `{conditionTypeCamel}.id`
4. `counter.id` for `CounterCreator` shapes

If none of those are present, parsing fails. The tracker does not synthesize replacement ids here.

GUIDs are normalized to `D` format. Other ids are kept as-is after trimming. The chosen source is still tracked
through `IdSource`.

## Map resolution

Map resolution is rule-based and conservative on purpose.

- Some condition types map directly to tracker buckets such as `Any Location`, `No Map`, `Hideout`, and `Arena`.
- Zone- and exfil-based conditions look through tables such as:
  - `placeItemZoneId`
  - `visitZoneId`
  - `inZone.zoneIds`
  - `exfilIds`

If a zone id or similar token cannot be mapped cleanly, leave it unresolved instead of guessing.
