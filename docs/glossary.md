# Domain glossary

## Task

A task record from SPT quest data (`TemplateTable.Quests`), identified by `quest.Id.ToString()`.

## Achievement

An official or custom achievement from SPT's `TemplateTable` (`Achievements` / `CustomAchievements`), tracked against
profile `Achievements` unlock timestamps and `TaskConditionCounters` via `/raidboard/api/achievements`.

## Condition

A raw SPT quest condition object. Conditions are the main source material for requirements, unlocks, and
progress rules.

## Objective

A user-facing requirement derived from one or more raw conditions. Objectives are stable API and display units, not
raw SPT objects.

## Objective leaf

A flattened condition row (`TaskIndexObjectiveLeafDto`) that becomes part of the indexed objective output.

## CounterCreator

A `ConditionCreator` / `CounterCreator` wrapper condition containing `counter.conditions[]` sub-conditions and
modifiers. `ConditionFlattener` emits `CounterCreator` itself as an objective leaf carrying mined child metadata
(`conditionType`, `botRoles`, location/zone/exit hints, counts, and items) while preserving wrapper `parentId` and
`index`.

## Location

A playable map id or tracker-defined location bucket, such as a named raid map, `Any Location`, `No Location`,
`Hideout`, `Arena`, or `Hand In`.

## Exfil (`MapExfilDto`)

A raid extraction point indexed from SPT `LocationBase.Exits` and `SecretExits`, carrying `exitName`, localized
`displayName`, `passageRequirement`, optional fee item/count (`TransferItem`), and `requiredSlot` metadata.

## Zone

A more specific place reference inside a map, usually carried by `zoneId`, `zoneIds`, visit targets, or related
SPT fields.

## Resolution

The result of trying to map a field from SPT source data. Typical states are resolved, unresolved, or unknown.

## Reward

A task outcome granted on state transitions such as `Success`, `Started`, or `Fail`. Rewards may include items,
experience, trader standing, unlocks, services, or customization-related values.

## Trader offer (`TraderItemOfferDto`)

A live trader cash or barter assortment entry indexed from `TradersTable` (`traderOffers` in `/raidboard/api/meta`),
including loyalty-level requirements, cost items/currencies (and dogtag constraints), and optional task-unlock
requirements.

## Choice fork and derank risk

Mutually exclusive tasks linked by `OnFail` / fail rules where completing one fails siblings, alongside pre-hand-in
warnings when negative `TraderStanding` rewards would drop a trader below their current loyalty threshold.

## Pin (`data/pins.json`)

A per-profile user goal persisted via `/raidboard/api/settings/pins` across task IDs (`byProfileId`), Hideout
`<areaType>:<level>` targets (`hideoutByProfileId`), Hideout craft recipe IDs (`craftsByProfileId`), locked craft
unlock paths (`craftUnlocksByProfileId`), watched item template IDs (`pinnedItemTpls`), pinned achievements
(`achievementsByProfileId`), and a pinned storyline ending (`endingByProfileId`).

## Profile snapshot

A read-only derived view over profile data used to expose task status, inventory, hideout progress, skill progress, or
achievement progress.

## Documented data shape

The documented shape and behavior of data exposed by the mod. In practice, the current code and matching docs are
what matter.
