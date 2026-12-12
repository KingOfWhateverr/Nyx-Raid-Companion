# Reward handling

## Source data

Rewards come from SPT quest reward data (`rewards.Success`, `rewards.Started`, and `rewards.Fail`) as well as derived
trader assortment/service and Hideout production unlock indexes.

The tracker groups rewards into display categories used by the UI and API, and keeps partially resolved or unknown
rewards visible.

## Reward buckets

- **`rewards` (`Success` + `Started` unlocks + derived unlocks)**:
  - `rewards.Success` supports experience, trader standing, skills, items, production schemes, assortment unlocks,
    trader unlocks, customization, achievements, standing restore, web promo codes, notification popups, pockets, and
    a fallback handler for unknown types.
  - `rewards.Started` `AssortmentUnlock` and `ProductionScheme` entries are extracted with `stage: "Started"` on
    `QuestRewardDto` (replacing legacy `" (On Accept)"` label string suffixing) and merged into `rewards` alongside
    `Success` rewards and derived trader assort, trader service, and Hideout production unlock rewards (deduped against
    equivalent unlocks). The Web UI renders an `"On Accept"` (`reward.onAccept`) pill for `stage: "Started"` rewards.
- **`startingItems` (`Started` items)**:
  - `rewards.Started` item rewards are extracted separately as starting items.
- **`failRewards` (`Fail`)**:
  - `rewards.Fail` supports experience, trader standing, items, and unknown fallback rewards.

## Structured metadata (`targetTraderId`, `standingDelta`, `sourceItemTpl`)

To support progression analysis without fragile label parsing, `QuestRewardDto` carries structured optional fields:

- **`targetTraderId` & `standingDelta`**: populated by `TraderStandingRewardHandler` and
  `TraderStandingRestoreRewardHandler` (on both `rewards` and `failRewards`). `evaluateTraderDerankRisks` and
  `buildChoiceForkMap` use these alongside `traders[].loyaltyThresholds` to detect loyalty-level drops (`standing +
  standingDelta < minStanding`) and link `TraderStandingRestore` / reputation-recovery quests.
- **`sourceItemTpl`**: populated on `Item`, `AssortmentUnlock`, and `ProductionScheme` rewards (from `rewards.Success`,
  `rewards.Started`, and derived trader assortment / Hideout production unlock indexes; `QuestIndexRewardExtractor`
  preserves `sourceItemTpl` when deduplicating derived unlocks against raw quest rewards). The frontend unlock
  reverse-lookup (`buildUnlockSearchEntries` / `searchUnlockEntries`) uses `sourceItemTpl` alongside labels so players
  can search unlocks by item name or template ID. Live trader cash/barter purchase sources are exposed separately via
  `traderOffers` on `/questboard/api/meta` (referencing `requiredQuestId` / `requiredQuestStage` when gated by
  `trader.QuestAssort`).

## Common reward categories

- experience
- item rewards
- trader standing changes
- assortment unlocks
- hideout production scheme unlocks
- trader service unlocks
- customization-related unlocks

## Resolution strategy

Work from reward type first:

1. identify the reward type from source data
2. pull out the fields the tracker actually uses
3. resolve display names and labels where possible
4. if full labeling is unavailable, still show the reward instead of hiding it

## Localized reward labels

- **Server-side phrases**: `QuestIndexRewardExtractor` (`src/NyxsQuestTracker.Server/Indexing/QuestIndexRewardExtractor.cs`)
  formats reward labels using `ServerPhraseCatalog` across all 17 SPT languages combined with active-locale names from
  `SptDisplayNameResolver`, `TraderLocaleResolver`, `HideoutLocaleResolver`, and `SkillDisplayNameResolver`.
- **Frontend canonical labels**: `formatRewardTypeLabel` and `formatRewardDisplay` in
  `src/NyxsQuestTracker.Web/src/i18n/labels.ts` map `QuestRewardDto.type` to localized canonical reward category labels
  and display the `"On Accept"` stage pill when `stage` is `"Started"` (while stripping any legacy `" (On Accept)"`
  suffix if present).

## Unknown rewards

Unknown reward shapes are not treated as impossible. They stay visible so they can be reviewed and added
intentionally.

## Display limits

The tracker aims to give readable reward output, but some rewards still cannot be turned into a perfect
player-facing description.

Examples of intentionally imperfect areas include:

- customization unlock naming when locale or identity data is incomplete
- edge-case service rewards whose source data is not directly user-facing
- newly introduced reward subtypes that have not yet been classified
