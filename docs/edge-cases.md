# Known edge cases and non-goals

This file calls out recurring SPT data quirks that should stay visible during design and review.

## Principle

When the source data is incomplete, prefer a visible limitation over a polished but wrong explanation.

## Known edge-case areas

### Zone and map resolution

Some quests point at zones or place identifiers that do not map cleanly to a single display location from
server-side data alone.

### Reward labeling

Some reward types, especially customization or service-related values, may need best-effort labels instead of exact
user-facing names.

### Condition display asymmetry

Different quests can describe similar gameplay requirements with different raw condition shapes. Normalize where it
is safe, but do not flatten away structural differences that still matter.

### Profile-derived progress

Profile data exposes completed state, partial condition progress, and inventory state differently across condition
families. Progress derivation should stay conservative when certainty is low.

## Non-goals

- full semantic reconstruction of every SPT quest condition
- perfect localization for every unresolved source identifier
- hiding every ambiguous case behind a polished but potentially wrong label
