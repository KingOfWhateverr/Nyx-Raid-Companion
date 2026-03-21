# Known edge cases and explicit non-goals

This file captures recurring SPT data irregularities that should remain visible in design and review work.

## Principle

When the source data is incomplete, the tracker should prefer an explicit limitation over a fabricated semantic
claim.

## Known edge-case areas

### Zone and map resolution

Some quests reference zones or place identifiers that do not map cleanly to a canonical display location using
server-side data alone.

### Reward labeling

Some reward types, especially customization or service-related values, may require best-effort labels rather
than exact user-facing names.

### Condition display asymmetry

Different quests can express similar gameplay requirements through different raw condition shapes. The display
layer should normalize where safe, but not by discarding meaningful structural differences.

### Profile-derived progress

Profile data can expose completed state, partial condition progress, and inventory state differently across
condition families. Progress derivation should stay conservative when certainty is low.

## Non-goals

- full semantic reconstruction of every SPT quest condition
- perfect localization for every unresolved source identifier
- hiding every ambiguous case behind a polished but potentially wrong label
