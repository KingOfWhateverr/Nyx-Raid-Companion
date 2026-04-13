# Quest condition handling

## Source data

Raw condition data comes from the SPT quest database.

The tracker does not try to rebuild quest logic from scratch. It reads the parts of the source data it needs for
indexing, display, and progress.

## Working model

Conditions are handled in two layers:

- raw SPT condition objects
- tracker-derived objective structures used by the API and UI

That split matters because one raw condition does not always turn into one player-facing row.

## Flattening

Objective rows come from flattening `conditions.AvailableForFinish` trees.

### Leaves

A leaf is a condition that becomes an objective row.

### Containers

A container groups child conditions and is traversed to produce leaves. `CounterCreator` is the main special case.

## Context inheritance

When flattening a `CounterCreator`, the flattener may infer context such as map information from child conditions
and reuse it for sibling leaves in the same container.

This is a targeted rule, not a general promise about every container or nesting shape.

## Unknown and unsupported shapes

Unknown condition types stay visible. They should not silently change ids, ordering, or resolution state.

## Display versus semantics

The tracker can often label a condition clearly without claiming it fully reproduces the game's logic.

That limit is intentional. Use a readable summary when the source data supports it. Otherwise keep the structure
visible and do not infer more meaning than the source data provides.
