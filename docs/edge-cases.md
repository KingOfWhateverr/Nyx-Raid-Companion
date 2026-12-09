# Known edge cases and non-goals

These are the recurring SPT quirks worth keeping in mind. The goal is to keep them visible instead of polishing
them away.

## Principle

When the source data is incomplete, prefer a visible limitation over a polished but wrong explanation.

## Known edge-case areas

### Zone and map resolution

Some quests point at zones, quest items, or place identifiers that do not resolve unambiguously from SPT
`LocationTable` signals, `Assets/quest-map-overrides.json`, quest `location`, sibling inference, or guarded English
locale hints (read via `TryGetEnglishGlobalLocaleValue` regardless of active UI locale). Those spatial or quest-item
objectives intentionally stay `Unresolved` instead of guessing.

### Reward labeling

Some reward types, especially customization or service-related values, may need best-effort labels instead of exact
user-facing names.

### Condition display asymmetry

Different quests can describe similar gameplay requirements with different raw condition shapes. Normalize where it
is safe, but do not flatten away meaningful structural differences.

### Profile-derived progress

Profile data exposes completed state, partial condition progress, and inventory state differently across condition
families. Progress derivation should stay conservative when certainty is low.

## Non-goals

- full semantic reconstruction of every SPT quest condition
- perfect localization for every unresolved source identifier
- hiding every ambiguous case behind a polished but potentially wrong label
