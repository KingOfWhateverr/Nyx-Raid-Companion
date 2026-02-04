# Dev testing (Nyx’s Quest Tracker)

## Important paths

- Install root: `C:/SPT-Dev`
- Server root: `C:/SPT-Dev/SPT`
- Mods folder: `C:/SPT-Dev/SPT/user/mods`

### `NYX_SPT_ROOT`

Set `NYX_SPT_ROOT` to either:

- the **install root** (the folder that contains both `BepInEx` and `SPT`), or
- the **server root** (`...\SPT`, the folder that contains `user\mods`).

This lets the mod reliably locate the server database even when `SPT.Server.exe` is launched by double-click.

```powershell
[Environment]::SetEnvironmentVariable("NYX_SPT_ROOT","C:\SPT-Dev","User")
```

When `NYX_SPT_ROOT` is set to the install root, the mod infers server root as `<NYX_SPT_ROOT>\SPT`.

The locations DB is discovered using a small set of candidate paths, with the primary expected location being:

- `<serverRoot>\SPT_Data\database\locations`

---

## Endpoint testing

QuestBoard uses ASP.NET endpoint routing on SPT’s C# web host. See `docs/HTTP_ROUTING.md` for the capture + registrar model.

### JSON tooling headers (required)

For **JSON** endpoints, always send:

- `responsecompressed: 0`
- `Accept: application/json`

### Smoke script

```powershell
./scripts/smoke-api.ps1
```

### Manual calls

Index (tree):

```powershell
curl.exe -k -H "responsecompressed: 0" -H "Accept: application/json" https://127.0.0.1:6969/questboard/api/index
curl.exe -k -H "responsecompressed: 0" -H "Accept: application/json" "https://127.0.0.1:6969/questboard/api/index?rebuild=1"
```

Index (v1 DTO):

```powershell
curl.exe -k -H "responsecompressed: 0" -H "Accept: application/json" https://127.0.0.1:6969/questboard/api/v1/index
```

Operational:

```powershell
curl.exe -k -H "responsecompressed: 0" -H "Accept: application/json" https://127.0.0.1:6969/questboard/ping
```

Status overlay:

```powershell
curl.exe -k -H "responsecompressed: 0" -H "Accept: application/json" https://127.0.0.1:6969/questboard/api/profiles
curl.exe -k -H "responsecompressed: 0" -H "Accept: application/json" "https://127.0.0.1:6969/questboard/api/status?profileId=<id>"
```

Diagnostics:

```powershell
curl.exe -k -H "responsecompressed: 0" -H "Accept: application/json" https://127.0.0.1:6969/questboard/api/debug/conditions
curl.exe -k -H "responsecompressed: 0" -H "Accept: application/json" "https://127.0.0.1:6969/questboard/api/debug/quest-locales?questId=<questId>"
```

If map resolution is unexpectedly unavailable, inspect `/questboard/api/debug/conditions` → `mapCatalog.probedLocationsDirectories` to see which directories were searched. You can force a re-scan using `rebuild=1` on the index endpoints.

---

## UI (server-rendered)

UI routes return HTML and do not require special headers:

- `https://127.0.0.1:6969/questboard`
- `https://127.0.0.1:6969/questboard/settings`

Render flags for development are querystring-driven; see `docs/RENDER_FLAGS.md`.

---

## SPT ModValidator constraint

SPT 4.x rejects server mod folders that contain `*.js` or `*.ts` anywhere within them.

QuestBoard avoids external JS/TS bundles. Any client-side behavior is implemented via small inline scripts inside server-rendered HTML.
