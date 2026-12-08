# Domain glossary

## Quest

A quest record from SPT quest data, identified by `quest.Id.ToString()`.

## Condition

A raw SPT quest condition object. Conditions are the main source material for requirements, unlocks, and
progress rules.

## Objective

A user-facing requirement derived from one or more raw conditions. Objectives are stable API and display units, not
raw SPT objects.

## Objective leaf

A flattened condition row (`QuestIndexObjectiveLeafDto`) that becomes part of the indexed objective output.

## CounterCreator

A `ConditionCreator` / `CounterCreator` wrapper condition containing `counter.conditions[]` sub-conditions and
modifiers. `ConditionFlattener` emits `CounterCreator` itself as an objective leaf carrying mined child metadata
(`conditionType`, `botRoles`, location/zone/exit hints, counts, and items) while preserving wrapper `parentId` and
`index`.

## Location

A playable map id or tracker-defined location bucket, such as a named raid map, `Any Location`, `No Location`,
`Hideout`, `Arena`, or `Hand In`.

## Zone

A more specific place reference inside a map, usually carried by `zoneId`, `zoneIds`, visit targets, or related
SPT fields.

## Resolution

The result of trying to map a field from SPT source data. Typical states are resolved, unresolved, or unknown.

## Reward

A quest outcome granted on state transitions such as `Success`, `Started`, or `Fail`. Rewards may include items,
experience, trader standing, unlocks, services, or customization-related values.

## Profile snapshot

A read-only derived view over profile data used to expose quest status, inventory, hideout progress, or skill progress.

## Documented data shape

The documented shape and behavior of data exposed by the mod. In practice, the current code and matching docs are
what matter.
