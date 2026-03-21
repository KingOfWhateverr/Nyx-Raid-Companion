# Domain glossary

## Quest

A quest record sourced from SPT quest data.

## Condition

A raw SPT quest condition object. Conditions are the primary source material for requirements, unlocks, and
progress rules.

## Objective

A user-facing requirement derived from one or more raw conditions. Objectives are stable presentation and API
units, not raw SPT objects.

## Objective leaf

A flattened condition row that becomes part of an objective payload in the index.

## Container condition

A condition that groups child conditions rather than directly becoming a leaf. `CounterCreator` is the main
special-cased example.

## Location

A canonical playable map or synthetic location bucket used by the tracker, such as a named raid map, `Any
Location`, or `Hideout`.

## Zone

A more granular place reference within a map, often carried by `zoneId`, `zoneIds`, visit targets, or related
SPT fields.

## Resolution

The tracker outcome for a field that may or may not be mapped cleanly from SPT source data. Typical states are
resolved, unresolved, or unknown.

## Reward

A quest outcome granted on state transitions such as success. Rewards may include items, experience, trader
standing, unlocks, services, or customization-related values.

## Profile snapshot

A read-only, derived view over profile data used to expose quest status, hideout progress, or skill progress.

## Contract

The documented shape and behavior of data exposed by the mod. Contracts are defined by the current code and the
matching docs, not by historical planning notes.
