# Data formats and parsing notes

These are the data shapes the indexer actually reads.

## How strict parsing is

- Either parse a quest or objective well enough to index it, or treat it as broken.
- Keep unknown condition types visible.
- Do not let parse failures silently change ids, ordering, or resolution state.

## Raw quest objects

Quests come from the SPT quest database. The indexer only depends on the fields it actually uses:

- `name` (string): includes the quest id prefix in the form `"{questId} ..."`
  - `questId` is read from the prefix token
- `traderId` (string): trader identifier
- `conditions` (object): contains the known top-level condition groups
  - the indexer currently reads `AvailableForFinish` to build objective rows

If `questId` cannot be read from `name`, skip the quest as broken.

## Event quest chains

SPT's injected `QuestConfig.EventQuests` entries are offer gates, not a complete list of event quests. The indexer
builds the full prerequisite graph first and marks each gate plus all of its descendants as one event component.
Overlapping gate closures are kept atomic so category filters cannot show only part of a chain.

Index and tree quest DTOs may include an additive `event` object:

- `isOfferGate`: whether this quest is one of the component's configured gates
- `gateQuestIds`: every gate that contributes to the component
- `categories`: normalized filter tokens such as `general`, `christmas`, `halloween`, or `mortarStrikes`

`data/event-quests.json` version 3 is an overrides file. `additionalGates` adds mod- or user-defined gates and
`chainCategoryOverrides` changes the category of an injected chain. Existing version 2 files are never rewritten;
their quest-id lists are read as category hints and combined with the live SPT gates in memory.

## Objective rows

Objective rows come from flattening the quest's `conditions.AvailableForFinish` tree.

### Containers versus leaves

- **Leaf**: a condition object that becomes one objective row
- **Container**: a condition object that groups sub-conditions and does not itself become a row

Right now the only special-case container is:

- `CounterCreator`
  - child conditions live under `counter`
  - the container itself never becomes a row

### CounterCreator context sharing

When flattening a `CounterCreator`, the flattener may pick up map context from child conditions. If it can,
that context may be reused for leaves in the same container.

This is narrow on purpose. Do not treat it as a general rule for every nested shape.

## How condition ids are chosen

Every objective row is tied back to a condition id from the source data.

`ConditionIdResolver` checks ids in this order:

1. `id` (preferred)
2. `_id`
3. typed sub-object: `{conditionTypeCamel}.id`
4. `counter.id` for `CounterCreator` shapes

If none of those are present, parsing fails. The tracker does not invent replacement ids.

GUIDs are normalized to `D` format. Other ids are kept as-is after trimming. The chosen source is still tracked
through `IdSource`.

## Map resolution

Map resolution uses a fixed set of rules and stays conservative on purpose.

- Some condition types map directly to tracker buckets such as `Any Location`, `No Map`, `Hideout`, and `Arena`.
- Zone- and exfil-based conditions look through tables such as:
  - `placeItemZoneId`
  - `visitZoneId`
  - `inZone.zoneIds`
  - `exfilIds`

If a zone id or similar token cannot be mapped cleanly, leave it unresolved instead of guessing.

## Live progress responses

The server-rendered board polls the full progress endpoints conditionally instead of fetching a separate version
resource first:

- `api/status?knownStatusVersion=...`
- `api/hideout?knownHideoutVersion=...`
- `api/skills?knownSkillsVersion=...`

When the supplied version still matches, the response includes `unchanged: true` and the current version/profile
metadata. Otherwise, the endpoint returns the full snapshot. A request prepares profile state once, so the version
comparison and full response always describe the same captured state.

Full hideout responses include `apiVersion`, `hideoutVersion`, `generatedAtUtc`, and `profile` alongside `areas`.
Full skill responses include `apiVersion`, `indexVersion`, `skillsVersion`, `generatedAtUtc`, and `profile` alongside
`groups`. The dedicated `/version` endpoints remain available for API clients that only need metadata.
