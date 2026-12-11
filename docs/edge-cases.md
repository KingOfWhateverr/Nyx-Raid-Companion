# Known edge cases and non-goals

These are the recurring SPT quirks worth keeping in mind. The goal is to keep them visible instead of polishing
them away.

## Principle

When the source data is incomplete, prefer a visible limitation over a polished but wrong explanation.

## Known edge-case areas

### Zone, exfil, and map resolution

Some quests point at zones, exfils, quest items, or place identifiers that do not resolve unambiguously from SPT
`LocationTable` signals, `Assets/quest-map-overrides.json`, quest `location`, sibling inference, or guarded English
locale hints (read via `TryGetEnglishGlobalLocaleValue` regardless of active UI locale). Those spatial or quest-item
objectives intentionally stay `Unresolved` instead of guessing.

`SptMapExfilCatalog` merges `Exits` and `SecretExits` per concrete map, preferring `CountPVE` when positive (falling back
to `Count`) for `TransferItem` fees, and leaves raw `RequirementTip` strings intact when no locale translation exists.

### Achievements and counters

SPT `Achievements` and `CustomAchievements` can set `ShowConditions: false`, `ShowProgress: false`, or
`ProgressBarEnabled: false`, or include `Block` conditions (`Target <= 0`, skipped when computing `progressPercent`).
Counter values read from `TaskConditionCounters` are clamped to `[0, target]`, and missing icon files omit `imageUrl`
rather than emitting broken asset links.

### Trader offers (`traderOffers`)

`SptTraderAssortOfferCatalog` indexes root assortment items (`parentId` empty or `"hideout"`), caps deduplicated offers
at 6 per item template (preferring cash over barter and lower loyalty levels first), and reads `QuestAssort` unlock
requirements with `"success"` > `"started"` > `"fail"` stage priority. Modded assort entries without valid barter
schemes or root parents are skipped rather than guessed.

### Choice forks and trader derank risks

Multi-choice quest forks (such as *Chemical - Part 4* / *Out of Curiosity* / *Big Customer*) fail sibling quests upon
hand-in and can apply negative `TraderStanding` deltas. `evaluateTraderDerankRisks` warns before hand-in when
`standing + standingDelta < minStanding` for the trader's current loyalty level, and `buildChoiceForkMap` links
`TraderStandingRestore` recovery quests when present.

### Item durability and qualifiers

SPT 4.1 serializes `isEncoded: false` on ordinary item conditions; that default is treated as no encoded constraint.
Item durability percentages normalize `upd.Repairable.Durability` against template max durability
(`SptItemTemplateCatalog.TryGetTemplateMaxDurability` from `Properties.MaxDurability` / `Properties.Durability`) before
falling back to `upd.Repairable.MaxDurability`, clamped to `[0, 100]`.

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
