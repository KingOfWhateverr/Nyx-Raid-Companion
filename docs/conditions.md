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
  `requiredCount`, `requiredItems`, `weaponAssembly`, and `raidConstraints`.

## Raid constraint extraction

`ConditionFlattener` (`ConditionFlattener.RaidConstraints.cs`) extracts `raidConstraints` (`QuestRaidConstraintsDto`)
from two shapes:

- **Standalone leaves**: only `Kills`, `Shots`, and `Equipment` leaf nodes are inspected directly.
- **`CounterCreator` children**: all `counter.conditions[]` children are scanned and merged:
  - `daytimeFrom`/`daytimeTo` from the first child with a non-zero `daytime` range, and `distance` from the first
    comparison with `value > 0`
  - `weapon` template IDs merged by distinct case-insensitive union
  - `weaponModsInclusive` and `equipmentInclusive` (DNF outer-OR / inner-AND arrays) combined across multiple children
    via Cartesian product (`CombineDisjunctiveGroups`) so each resulting group satisfies one alternative from every
    child, deduplicating inner templates and order-insensitive outer combinations (capped at 256 groups with a
    distinct-union fallback above 256)
  - `weaponModsExclusive` and `equipmentExclusive` merged across children by distinct union (`MergeExclusiveGroups`)
    so every forbidden group from any child stays forbidden

From each inspected node, the extractor reads:

- `daytime` (`from` / `to`, rounded to integer hours; omitted if both are `0` or missing)
- `weapon` (distinct template IDs into `weaponTpls`)
- `weaponModsInclusive` (nested any-of template groups into `weaponModGroups`)
- `weaponModsExclusive` (nested forbidden template groups into `weaponModExclusiveGroups`)
- `equipmentInclusive` (nested any-of template groups into `equipmentGroups`)
- `equipmentExclusive` (nested forbidden template groups into `equipmentExclusiveGroups`)
- `distance` (`compareMethod` + positive `value` into `distance`)

`QuestIndexBuilder.LocalizeRaidConstraints` then resolves display names into `weaponLabels`, `weaponModGroupLabels`,
`weaponModExclusiveGroupLabels`, `equipmentGroupLabels`, and `equipmentExclusiveGroupLabels`.

## Item placement, exfil, and hand-in extraction

`ConditionFlattener` extracts `RequiredItems` (`QuestItemRequirementDto`) for `HandoverItem`, `FindItem`,
`CollectItem`, `ItemHandover`, `ItemDelivery`, `PlaceBeacon`, `LeaveItemAtLocation`, `PlaceItem`, and
`LeaveItemAtLocationCondition`. Item targets come from `target` (with `item` / `items` fallbacks) and quantities come
from `value`, `count`, or `amount` (with `PlaceBeacon` defaulting to `1` when omitted).

Structural hint extraction (`ConditionFlattener.Structural.cs`) also captures `exitName` (`ExitName` / `exitName`) and
propagates it through `CounterCreator` wrappers onto `QuestIndexObjectiveLeafDto.ExitName` and tree
`QuestConditionNodeDto.ExitName`, enabling `InferExitStatusMap` and Raid Prep's Required Exfils matching (for example
`Sandbox_VExit` on *Burning Rubber*).

## Unknown and unsupported shapes

Unknown condition types stay visible. They should not silently change ids, ordering, or resolution state.

## Display versus semantics

The tracker can often label a condition clearly without claiming it fully reproduces the game's logic.

Use a readable summary when the source data supports it. Otherwise, keep the structure visible and do not infer
more meaning than the source data provides.

Objective text and fail-condition summaries follow the active SPT locale (`QuestLocaleTextResolver` and
`ServerPhraseCatalog` across all 17 languages), while guarded map-hint resolution in `QuestObjectiveMapFinalizer`
always reads invariant English text via `TryGetEnglishGlobalLocaleValue`.
