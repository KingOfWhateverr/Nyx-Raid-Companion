# Reward handling

## Source of truth

Rewards are read from SPT quest reward data.

The tracker resolves reward information into stable categories suitable for UI display and tooling while keeping
unknown or partially resolved rewards explicit.

## Common reward categories

- experience
- item rewards
- trader standing changes
- assortment unlocks
- trader service unlocks
- customization-related unlocks

## Resolution strategy

Reward handling is category-first:

1. identify the reward type from source data
2. extract stable fields used by the tracker
3. resolve display names and labels where possible
4. keep partially resolved rewards visible when full labeling is unavailable

## Unknown rewards

Unknown reward shapes are not treated as impossible. They are surfaced so they can be inspected and added to the
tracker deliberately.

## Display guarantees

The tracker aims to provide readable reward output, but it does not guarantee that every reward can always be
expanded into a perfect human description.

Examples of intentionally imperfect areas include:

- customization unlock naming when locale or identity data is incomplete
- edge-case service rewards whose source data is not directly user-facing
- newly introduced reward subtypes that have not yet been classified
