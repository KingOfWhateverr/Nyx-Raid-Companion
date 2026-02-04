# Objective identity and condition GUID handling

QuestBoard objective rows are keyed by a stable identifier so the UI can:

- sort deterministically
- diff indexes between builds
- later merge with quest status state

## Canonical identity

Each objective row is identified by:

- `QuestId`
- `ConditionGuid` (resolved from the raw condition JSON)

Objective IDs are then derived as:

- `ObjectiveId = "{QuestId}:{ConditionGuid}"`

## Resolution strategy

Implemented in `ConditionIdResolver.Resolve(JsonElement node, string conditionType)`:

1. `id` (GUID string)
2. `_id` (GUID string)
3. `{conditionTypeCamel}.id` (typed sub-object)
4. `counter.id` (for CounterCreator container shapes)
5. synthesized deterministic GUID when none of the above exist

## Synthesized GUIDs

When synthesizing, the resolver hashes a stable token:

- `"{conditionType}|{fallbackToken}"`

`fallbackToken` prefers any available raw id fields and falls back to the node raw JSON.

This produces stable identifiers across runs as long as the underlying JSON does not change.
