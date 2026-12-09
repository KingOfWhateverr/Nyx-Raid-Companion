# Quest condition notes

## Source data

Raw condition data comes from the SPT quest database.

The tracker does not try to rebuild quest logic from scratch. It reads the subset of source data needed for
indexing, display, and progress.

## Working model

Think about conditions in two layers:

- raw SPT condition objects
- tracker-derived objective structures used by the API and UI

That split matters because one raw condition does not always become one player-facing row.

## Flattening

Objective rows come from flattening `conditions.AvailableForFinish` (and `conditions.Fail`) trees via
`ConditionFlattener`.

### Leaves and CounterCreator

- A **leaf** is a condition that becomes an objective leaf row (`QuestIndexObjectiveLeafDto`).
- Most non-`CounterCreator` containers with child conditions traverse into their children while inheriting location
  hints (`zoneId`, `locationId`, `target`, `exitName`).
- **`CounterCreator` is the special case**: `ConditionFlattener` emits the `CounterCreator` node itself as the
  objective leaf so structural fields on the wrapper (`parentId`, `index`, `visibilityConditions`) stay intact. It mines
  `counter.conditions[]` for the primary child `conditionType` (preferring `Kills` when present, otherwise the first
  non-`Location` child, falling back to `CounterCreator`), `botRoles` (`savageRole`), location/zone/exit hints,
  `requiredCount`, `requiredItems`, and `weaponAssembly`.

## Item placement and hand-in extraction

`ConditionFlattener` extracts `RequiredItems` (`QuestItemRequirementDto`) for `HandoverItem`, `FindItem`,
`CollectItem`, `ItemHandover`, `ItemDelivery`, `PlaceBeacon`, `LeaveItemAtLocation`, `PlaceItem`, and
`LeaveItemAtLocationCondition`. Item targets come from `target` (with `item` / `items` fallbacks) and quantities come
from `value`, `count`, or `amount` (with `PlaceBeacon` defaulting to `1` when omitted).

## Unknown and unsupported shapes

Unknown condition types stay visible. They should not silently change ids, ordering, or resolution state.

## Display versus semantics

The tracker can often label a condition clearly without claiming it fully reproduces the game's logic.

Use a readable summary when the source data supports it. Otherwise, keep the structure visible and do not infer
more meaning than the source data provides.

Objective text and fail-condition summaries follow the active SPT locale (`QuestLocaleTextResolver` and
`ServerPhraseCatalog` across all 17 languages), while guarded map-hint resolution in `QuestObjectiveMapFinalizer`
always reads invariant English text via `TryGetEnglishGlobalLocaleValue`.
