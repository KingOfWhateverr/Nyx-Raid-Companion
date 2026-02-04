# Render flags (QuestBoard UI)

QuestBoard is server-rendered HTML. “Dynamic UI” behavior is driven via querystring flags and affects **rendering only** (not indexing/versioning).

Base UI route:

- `GET /questboard`

## Flags

### `dense=1`

Enables a denser layout for the UI (CSS adjustments). Example:

- `/questboard?dense=1`

### `showObjectiveDetails=1` (alias: `objectives=1`)

Shows additional objective detail content where supported by the current view.

### `showItemObjectives=1` (alias: `itemObjectives=1`)

Shows objective context within the Items view (where applicable).

### `graphCompact=1`

Enables a compact mode for the global graph view (where applicable).

## Determinism rules

- Flags only affect HTML rendering.
- Flags must not change:
  - index ordering
  - objective IDs
  - index versioning
