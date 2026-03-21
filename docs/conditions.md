# Quest condition handling

## Source of truth

Raw condition data comes from the SPT quest database.

The tracker does not redefine quest logic from scratch. It transforms the subset of source data needed for
stable indexing, display, and progress derivation.

## Working model

Conditions are treated in two layers:

- raw SPT condition objects
- tracker-derived objective structures used by the API and UI

This distinction is important because not every raw condition maps one-to-one to a useful user-facing row.

## Flattening

Objective rows are produced by flattening `conditions.AvailableForFinish` trees.

### Leaves

A leaf is a condition that becomes an objective row.

### Containers

A container groups sub-conditions and is traversed to produce leaves. `CounterCreator` is the primary container
handled specially.

## Context inheritance

When flattening a `CounterCreator`, the flattener may infer context such as map information from child
conditions and apply it to sibling leaves within the same container.

This is a targeted rule, not a general promise that every container or nesting shape propagates shared meaning.

## Unknown and unsupported shapes

Unknown condition types are preserved and surfaced. They should not silently alter identity, ordering, or
resolution state.

## Display versus semantics

The tracker can provide a readable display for many conditions without claiming full semantic equivalence to the
original game logic.

That distinction is intentional. Some conditions can be labeled confidently, while others can only be exposed as
structured approximations.
