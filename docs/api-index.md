# Quest index APIs

QuestBoard exposes two index shapes:

- **Tree index**: `GET|POST /questboard/api/index`
- **Versioned DTO (v1)**: `GET|POST /questboard/api/v1/index`

Notes:

- For browser/curl-friendly **plain JSON**, send headers: `responsecompressed: 0` and `Accept: application/json`.
- Both endpoints are cached server-side. Use `rebuild=1` (querystring or JSON body) during development to force a rebuild.

The rest of this document describes the **v1 DTO** contract returned by `/questboard/api/v1/index`.


## Contract stability guarantees

- **Versioned contract:** `apiVersion` is included in the response.
- **Deterministic ordering:**
  - `quests` are sorted by `traderId` (nulls last), then `questId`.
  - `objectives` are sorted by `rootConditionId`.
  - `leaves` are sorted by `path`, then `conditionId`.
- **Stable leaf identifiers:** `objectiveId` is deterministic and suitable for client-side check-offs.

## Response schema

Top-level:

```jsonc
{
  "apiVersion": "1",
  "indexVersion": "<stable content hash>",
  "generatedAtUtc": "2026-01-01T00:00:00.0000000Z",
  "buildDurationMs": 123,
  "stats": {
    "questCount": 0,
    "objectiveRootCount": 0,
    "objectiveLeafCount": 0,
    "mapResolvedLeafCount": 0,
    "mapUnresolvedLeafCount": 0,
    "mapResolvedByLocationIdCount": 0,
    "mapResolvedByZoneIdCount": 0,
    "mapResolvedByAliasCount": 0,
    "mapResolvedByTargetCount": 0
  },
  "quests": [ /* QuestIndexQuestDto[] */ ]
}
```

### Ordering guarantees (Milestone 2.5)

For stable client diffing:

- `quests` is ordered by: `traderId (nulls last)`, then `traderId`, then `questId` (case-insensitive).
- `objectives` within each quest is ordered by `rootConditionId` (case-insensitive).
- `leaves` within each objective is ordered by `path` (ordinal), then `conditionId` (case-insensitive).

### Versioning guarantees (Milestone 2.5)

- `indexVersion` changes only when the underlying quest/objective content changes.
- If a rebuild is requested but produces identical content, the server will return the previous cached
  index (stable `indexVersion` and `generatedAtUtc`).

### QuestIndexQuestDto

```jsonc
{
  "questId": "5c0bdb5cd09282029f5395d2",
  "name": "Example quest",
  "traderId": "54cb50c76803fa8b248b4571",
  "dbLocation": "any",
  "displayLocation": { "kind": "AnyLocation" },
  "links": [
    { "kind": "Prerequisite", "targetQuestId": "<otherQuestId>", "targetStatuses": [4, 5] },
    { "kind": "FailsWhenTargetStatus", "targetQuestId": "<otherQuestId>", "targetStatuses": [4] }
  ],
  "objectiveRootCount": 3,
  "objectiveLeafCount": 7,
  "objectives": [ /* QuestIndexObjectiveDto[] */ ]
}
```

### QuestIndexObjectiveDto

One entry per top-level element of `AvailableForFinish`.

```jsonc
{
  "rootConditionId": "5a27b75b86f7742e971919b0",
  "rootConditionType": "CounterCreator",
  "leaves": [ /* QuestIndexObjectiveLeafDto[] */ ]
}
```

### QuestIndexObjectiveLeafDto

```jsonc
{
  "objectiveId": "<questId>:<conditionId>",
  "conditionId": "5a27b75b86f7742e971919b1",
  "conditionType": "VisitPlace",

  "depth": 2,
  "path": "0/1/0",

  "zoneId": "quest_zone_custom_foo",
  "locationId": "bigmap",
  "target": "Customs",

  "resolution": "Resolved", // Resolved | Unresolved | Unknown
  "map": {
    "id": "bigmap",
    "name": "Customs",
    "source": "LocationId" // Unresolved | CatalogUnavailable | LocationId | ZoneId | Alias | Target | RuleBased
  }
}
```

#### objectiveId

`objectiveId` is generated as:

- `objectiveId = "{questId}:{conditionId}"`

`conditionId` is read from the EFT condition node (`id`). If a node is missing an id, the flattener synthesizes a deterministic id that embeds the traversal path (e.g. `"<missing-id:<rootId>:0/1/0>"`), which keeps `objectiveId` stable.

#### resolution

High-level state intended for UI logic:

- `Unknown` — the condition type is not in the Core known-type list (still returned, not treated as an error).
- `Resolved` — the condition type is known and `map.source` is not `Unresolved`/`CatalogUnavailable`.
- `Unresolved` — the condition type is known but the map could not be resolved.

#### map.source

Confidence/source indicator:

- `LocationId` — direct `locationId` match against the locations DB.
- `ZoneId` — `zoneId` mapped to a map via a quest zone catalog (client-supplied; not derived from the server locations DB).
- `Alias` — `locationId` or other hint matched an alias.
- `Target` — matched the condition’s `target`.
- `Unresolved` — no confident mapping.
- `CatalogUnavailable` — locations DB could not be loaded (names/aliases may be missing).
- `RuleBased` — deterministic bucket assignment (e.g., Any Location / No Location).

## Diagnostics

Developer-focused condition + map diagnostics (including unknown condition types) are available at:

- `GET /nyxs-quest-tracker/api/debug/conditions`
- `GET /questboard/api/debug/conditions`
