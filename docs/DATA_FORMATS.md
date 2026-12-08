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

Index and tree quest DTOs also include an optional `isModded` boolean (`false` omitted by default) derived from
vanilla EFT trader IDs and standard 24-hex MongoId heuristics so modded quests can be tagged in the UI.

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

Shipped and runtime overrides live in `Assets/quest-zones.overrides.json` and `data/quest-zones.overrides.json`
using the same `QuestZoneCatalogFileDto` shape as `quest-zones.master.json`. Overrides are merged deterministically
on top of the base catalog (`base -> shipped overrides -> runtime overrides`) with override precedence removing any
reassigned zone from `unassignedZones`.

## Live progress responses

The server-rendered board polls the full progress endpoints conditionally instead of fetching a separate version
resource first:

- `api/status?knownStatusVersion=...`
- `api/items?knownItemsVersion=...`
- `api/hideout?knownHideoutVersion=...`
- `api/skills?knownSkillsVersion=...`

When the supplied version still matches, the response includes `unchanged: true` and the current version/profile
metadata. Otherwise, the endpoint returns the full snapshot. A request prepares profile state once, so the version
comparison and full response always describe the same captured state.

Full hideout responses include `apiVersion`, `hideoutVersion`, `generatedAtUtc`, and `profile` alongside `areas`.
Item requirements expose their source `templateId` so other progress views can join the typed Hideout catalog to
the selected profile inventory without parsing the display label.
Full skill responses include `apiVersion`, `indexVersion`, `skillsVersion`, `generatedAtUtc`, and `profile` alongside
`groups`. The dedicated `/version` endpoints remain available for API clients that only need metadata.

Full required-item inventory responses include `apiVersion`, `indexVersion`, `itemsVersion`, `generatedAtUtc`,
`profile`, and `trackedTemplateCount`. The `items` array contains only tracked templates with a nonzero inventory
count. Each entry is a qualifier-aware stack bucket:

```text
{ templateId, count, foundInRaid, dogtagLevel?, durabilityPercent?, isEncoded? }
```

An omitted tracked template has zero inventory. Tracked templates come from non-quest-item requirements in the
current quest tree and player-facing Hideout upgrade stages. `count` comes from `upd.StackObjectsCount` (or one
when absent), `foundInRaid` comes from
`upd.SpawnedInSession`, dogtag level comes from `upd.Dogtag.Level`, durability is normalized from
`upd.Repairable.Durability / MaxDurability`, and encoded state comes from `upd.RecodableComponent.IsEncoded`.
`/api/items/version` exposes the metadata-only form.

The required-item workspace evaluates quest qualifiers before counting or allocating a bucket. Quest conditions
with `dogtagLevel`, non-default minimum/maximum durability, or `isEncoded: true` retain those constraints. SPT 4.1
also serializes `isEncoded: false` on ordinary item conditions; that default is intentionally treated as no encoded
constraint.

Inventory readiness uses objective state and progress before reporting remaining quantities:

- Completed quests and objectives have zero outstanding units.
- Hand-in/delivery progress represents already-submitted stock, so it is subtracted before current inventory is
  allocated.
- Standalone Find/Collect progress may describe the same stock still in inventory. Readiness therefore uses the
  greater of quest progress and allocated current stock instead of adding them together.
- A physical inventory unit is allocated at most once. Found-in-raid requirements reserve matching FiR stock first;
  standard requirements prefer non-FiR stock and then use unreserved FiR stock. Within each class, the allocator
  processes requirements with fewer eligible buckets, more qualifiers, and fewer accepted templates first, with
  stable source/key tie-breakers. This greedy policy is deterministic and deliberately conservative for overlapping
  any-of item sets.

Each item's detail pane reports its own total needed, matching stash quantity, needed-soon quantity, and already
handed-in quantity. "Needed soon" includes each trader branch's nearest incomplete quest plus two dependent steps,
and the next upgrade stage for each Hideout area. The Quests and Hideout source toggles can be combined. If the user
turns off the only active source, the client switches to the other source so one always remains enabled.

FiR and standard requirements with the same templates and qualifiers share one item row. Allocation still treats
them separately: FiR demand reserves FiR inventory first, while each usage row retains its own FiR indicator.
