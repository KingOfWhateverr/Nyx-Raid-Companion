# Reward handling

## Source data

Rewards come from SPT quest reward data.

The tracker groups rewards into UI and tooling categories, and it keeps partially resolved or unknown rewards
visible.

## Common reward categories

- experience
- item rewards
- trader standing changes
- assortment unlocks
- trader service unlocks
- customization-related unlocks

## How rewards are read

Reward handling is category-first:

1. identify the reward type from the source data
2. pull out the fields the tracker actually uses
3. resolve display names and labels where possible
4. if full labeling is unavailable, still show the reward instead of hiding it

## Unknown rewards

Unknown reward shapes are not treated as impossible. They stay visible so they can be reviewed and added on purpose.

## Display limits

The tracker aims to produce readable reward output, but not every reward can be turned into a perfect human label.

Known rough edges include:

- customization unlock naming when locale or identity data is incomplete
- service rewards whose source data is not directly user-facing
- newly introduced reward subtypes that have not been classified yet
