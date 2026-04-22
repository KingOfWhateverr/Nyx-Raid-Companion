# Reward handling

## Source data

Rewards come from SPT quest reward data.

The tracker groups rewards into display categories used by the UI and API, and keeps partially resolved or unknown
rewards visible.

## Common reward categories

- experience
- item rewards
- trader standing changes
- assortment unlocks
- trader service unlocks
- customization-related unlocks

## Resolution strategy

Work from reward type first:

1. identify the reward type from source data
2. pull out the fields the tracker actually uses
3. resolve display names and labels where possible
4. if full labeling is unavailable, still show the reward instead of hiding it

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
