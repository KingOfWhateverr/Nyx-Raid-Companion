# HTTP routing and registration in SPT 4.x

QuestBoard endpoints are hosted via **ASP.NET endpoint routing** (the SPT C# web host).

This repo previously contained an SPT **StaticRouter/DynamicRouter** path (TypeScript server). That path is intentionally **not used** in the current implementation to avoid duplicate routing stacks and inconsistent query parsing.

## Why route registration is “special”

SPT invokes mod web hooks before the host `WebApplication` is always available to mods. If the mod registers endpoints too early, requests will log:

- `[UNHANDLED][/questboard/]`

To make endpoint registration deterministic, the mod captures the host `WebApplication` when it is built, then registers routes exactly once.

See: `src/NyxsQuestTracker.Server/Patching/SptWebApplicationCapturePatch.cs` and `src/NyxsQuestTracker.Server/Web/QuestBoardWebAppRegistrar.cs`.

## Registration flow

1. SPT starts building its ASP.NET web host.
2. `SptWebApplicationCapturePatch` (Harmony) intercepts `WebApplicationBuilder.Build()` (and a fallback `WebApplication.Create()`).
3. The built `WebApplication` instance is stored in `SptWebApplicationHolder`.
4. `QuestBoardWebAppRegistrar` registers all routes (idempotent).
5. `NyxsQuestTrackerWebAppEndpoints` maps:
   - `/questboard/` (UI)
   - `/questboard/api/...` (JSON endpoints)

### Notes

- The capture patch uses a `[ModuleInitializer]` so the Harmony patch is installed as early as possible in the mod load lifecycle.
- Registration is idempotent (safe if multiple builds/instances occur).

## Client compatibility contract

Browser/dev-tool clients must send (for JSON endpoints):

- `responsecompressed: 0`
- `Accept: application/json`

HTML UI routes do not require these headers.

When `responsecompressed: 0` is present, the server returns **plain JSON** (no zlib, no `Content-Encoding`).

## Endpoint base URLs

- UI: `https://127.0.0.1:6969/questboard/`
- API: `https://127.0.0.1:6969/questboard/api/...`
