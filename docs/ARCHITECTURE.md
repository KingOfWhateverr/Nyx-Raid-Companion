# Architecture (minimal)

## Components

- **NyxsQuestTracker.Server**
  - ASP.NET endpoint registration on SPT host
  - deterministic route registration after WebApplication capture
  - server-rendered HTML/CSS UI
  - builds/caches index + status DTOs

- **NyxsQuestTracker.Core**
  - condition flattening and map resolution logic
  - DTO models and deterministic helpers
  - no direct SPT runtime references

## Runtime model

1. SPT host starts.
2. Web app is captured.
3. Quest Board endpoints are registered.
4. Index/status endpoints serve deterministic DTOs.
5. UI renders from server-side data.

## Authoritative references

- Routing: `docs/HTTP_ROUTING.md`
- Milestones/boundaries: `docs/MILESTONES.md`
- Endpoint registrations: `src/NyxsQuestTracker.Server/NyxsQuestTrackerWebAppEndpoints.cs`
