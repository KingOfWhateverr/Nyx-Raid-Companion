# Quest Index API (v1)

This doc only describes `GET|POST /questboard/api/v1/index`.

## Stability guarantees

- `apiVersion` is present.
- `indexVersion` changes only when index content changes.
- Ordering is deterministic:
  - `quests`: `traderId` (nulls last), then `questId`
  - `objectives`: `rootConditionId`
  - `leaves`: `path`, then `conditionId`
- `objectiveId` is stable: `"{questId}:{conditionId}"`.

## Top-level shape

```jsonc
{
  "apiVersion": "1",
  "indexVersion": "<content-hash>",
  "generatedAtUtc": "2026-01-01T00:00:00.0000000Z",
  "buildDurationMs": 123,
  "stats": { "questCount": 0 },
  "quests": []
}
```

## Leaf semantics

- `resolution`:
  - `Unknown`: condition type not in known-type list
  - `Resolved`: map resolved confidently
  - `Unresolved`: known type, map unresolved

- `map.source`:
  - `LocationId`, `ZoneId`, `Alias`, `Target`, `RuleBased`, `Unresolved`, `CatalogUnavailable`

## Debug routes (current)

- `GET|POST /questboard/debug/location-hints`
- `GET|POST /questboard/debug/raw-quest-db`

For all routes, use `src/NyxsQuestTracker.Server/NyxsQuestTrackerWebAppEndpoints.cs` as authoritative.


## Objective leaf numeric requirements

- `requiredCount` is nullable and populated when the source condition includes a numeric requirement (for example item count, loyalty/level gates, or skill/level targets).
- `requiredItems` remains the authoritative item requirement list for handover/find style conditions.
