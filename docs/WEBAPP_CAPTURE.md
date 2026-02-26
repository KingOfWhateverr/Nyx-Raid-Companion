# WebApplication capture integration (Option 1)

SPT 4.x hosts an ASP.NET application for HTTP endpoints. Mods can register endpoints, but the mod hook runs at a
point where the concrete `WebApplication` instance is not reliably accessible.

## Problem

If the mod attempts to register routes before the host app is built, requests to `/questboard/` will be logged by
SPT as:

- `[UNHANDLED][/questboard/]`

## Solution used in this repo

This mod uses a Harmony patch to capture the host `WebApplication` when it is created, then registers routes exactly
once.

Files:

- `src/NyxsQuestTracker.Server/Patching/SptWebApplicationCapturePatch.cs`
- `src/NyxsQuestTracker.Server/Web/SptWebApplicationHolder.cs`
- `src/NyxsQuestTracker.Server/Web/QuestBoardWebAppRegistrar.cs`
- `src/NyxsQuestTracker.Server/NyxsQuestTrackerWebAppEndpoints.cs`

### Patch targets

- `Microsoft.AspNetCore.Builder.WebApplicationBuilder.Build()` (primary)
- `Microsoft.AspNetCore.Builder.WebApplication.Create(string[] args)` (fallback)

### Why `[ModuleInitializer]` is used

The Harmony patch must be installed early in the mod lifecycle. A module initializer is a reliable way to ensure the
patch is applied before SPT completes building the host app.

The code analysis warning `CA2255` is suppressed in this file because this is an intentional “advanced scenario” in a
mod context.

## Idempotence

Route registration is guarded with an `Interlocked` flag so it is safe if:

- the mod is instantiated more than once by SPT DI
- the patch triggers multiple times due to host behavior
