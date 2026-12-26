# Reward handling

## Source data

Rewards come from SPT quest reward data (`rewards.Success`, `rewards.Started`, and `rewards.Fail`) as well as derived
trader assortment/service and Hideout production unlock indexes.

The tracker groups rewards into display categories used by the UI and API, and keeps partially resolved or unknown
rewards visible.

## Reward buckets

- **`rewards` (`Success` + `Started` unlocks + derived unlocks)**:
  - `rewards.Success` supports experience, standing changes and resets, skills, items, task unlocks, production
    schemes, assortment unlocks, trader unlocks, customization, achievements, standing restore, web promo codes,
    notification popups, pockets, and fallback labels for unknown types. Internal `TraderDialogueUnlock` rewards are
    omitted from player-facing reward lists.
  - `rewards.Started` unlocks such as `AssortmentUnlock`, `ProductionScheme`, `Quest`, and `CustomizationOffer`
    carry `stage: "Started"` on `TaskRewardDto`. They are merged with success rewards and derived trader assort,
    trader service, and Hideout production unlocks. Equivalent unlocks are deduplicated. The Web UI renders
    `"On Accept"` (`reward.onAccept`) for these rewards.
- **`startingItems` (`Started` items)**:
  - `rewards.Started` item rewards are extracted separately as starting items.
- **`failRewards` (`Fail`)**:
  - `rewards.Fail` supports experience, trader standing, standing resets, items, task unlocks, stash rows,
    customization offers, and fallback labels for other reward types.

## Structured metadata (`targetTraderId`, `standingDelta`, `sourceItemTpl`)

To support progression analysis without fragile label parsing, `TaskRewardDto` carries structured optional fields:

- **Standing rewards.** `TaskIndexRewardExtractor` emits `targetTraderId` and a signed `standingDelta` for
  applicable standing rewards. `TraderStandingReset` carries the absolute `standingValue` when supplied.
  `evaluateTraderDerankRisks` and `buildChoiceForkMap` use standing changes with `traders[].loyaltyThresholds`
  to detect loyalty-level drops and link reputation-recovery tasks.
- **`sourceItemTpl`**: populated on `Item`, `AssortmentUnlock`, and `ProductionScheme` rewards (from `rewards.Success`,
  `rewards.Started`, and derived trader assortment / Hideout production unlock indexes; `TaskIndexRewardExtractor`
  preserves `sourceItemTpl` when deduplicating derived unlocks against raw task rewards). The frontend unlock
  reverse-lookup (`buildUnlockSearchEntries` / `searchUnlockEntries`) uses `sourceItemTpl` alongside labels so players
  can search unlocks by item name or template ID. Live trader cash/barter purchase sources are exposed separately via
  `traderOffers` on `/raidboard/api/meta` (referencing `requiredTaskId` / `requiredTaskStage` when unlocked by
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

For an item reward with multiple root items, `TaskIndexRewardExtractor` counts each root using its stack count
or one unit when no positive count is supplied. A single-root grant can use the reward quantity as a fallback.
Child attachments are part of their parent item grant. Grants with the same item template and Found-in-Raid
status are summed within each reward bucket. Starting, success, and failure grants retain their respective buckets.

## Localized reward labels

- **Server-side phrases.** `TaskIndexRewardExtractor` uses `ServerPhraseCatalog` across all 17 SPT languages.
  The `reward.traderStandingReset` phrase includes the trader name and the new standing value.
  Item, trader, Hideout, and skill names come from their active-locale resolvers.
- **Frontend reward labels**: `formatRewardTypeLabel` and `formatRewardDisplay` in
  `src/NyxRaidCompanion.Web/src/i18n/labels.ts` map `TaskRewardDto.type` to localized reward category labels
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
