# ADR 0001: Project structure

## Status

Accepted

## Context

We want:

- clean separation between SPT integration and pure logic
- testable parsing/indexing
- room for an optional client plugin later

## Decision

Use a two-project layout:

- `NyxsQuestTracker.Core` (.NET 9, no SPT references)
- `NyxsQuestTracker.Server` (net9.0 + SPT packages)

## Consequences

- Core logic can be unit tested without SPT
- Server mod remains thin glue code
