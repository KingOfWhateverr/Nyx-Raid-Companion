# HTTP API

Quest Board endpoints are registered under `/questboard` in the SPT ASP.NET host. The common local base URL is:

```text
https://127.0.0.1:6969/questboard
```

## Request conventions

- Send `Accept: application/json` for JSON responses.
- Send `Content-Type: application/json` when a POST includes a JSON body.
- JSON request bodies are limited to 1 MiB.
- GET requests are read-only. Options that rebuild indexes or write diagnostic files require POST; requesting
  those options with GET returns `400` and `post_required_for_mutation`.
- Responses containing live profile or index state use `Cache-Control: no-store`.

## Main routes

| Method | Route | Purpose |
| --- | --- | --- |
| GET | `/questboard` | Render the Quest Board UI. |
| GET | `/questboard/ping` | Verify that the Quest Board routes are available. |
| GET | `/questboard/css/site.css` | Read the generated Quest Board stylesheet. |
| GET | `/questboard/js/{asset}` | Read a supported embedded Quest Board script. |
| GET | `/questboard/assets/map-banner/{mapId}` | Read a configured map banner asset. |
| GET/POST | `/questboard/api/index` | Read the tree-shaped quest index. POST is required for `rebuild` or `file`. |
| GET/POST | `/questboard/api/v1/index` | Read the flat v1 quest index. POST is required for `rebuild`. |
| GET | `/questboard/api/v1/client/zones` | Read the current client zone overlay. |
| POST | `/questboard/api/v1/client/zones` | Replace the client zone overlay and optionally reindex. |
| POST | `/questboard/api/admin/rebuild` | Start a background index rebuild. |
| GET | `/questboard/api/admin/rebuild/status` | Read index rebuild state. |
| GET | `/questboard/api/profiles` | Read available profiles and the selected profile. |
| GET | `/questboard/api/status/version` | Read the current quest status version. |
| GET | `/questboard/api/status` | Read quest progress for the selected profile. |
| GET | `/questboard/api/items/version` | Read selected-profile required-item inventory metadata. |
| GET | `/questboard/api/items` | Read qualifier-aware selected-profile inventory stacks for required item templates. |
| GET | `/questboard/api/hideout/version` | Read the current hideout progress version. |
| GET | `/questboard/api/hideout` | Read hideout progress for the selected profile. |
| GET | `/questboard/api/skills/version` | Read the current skill progress version. |
| GET | `/questboard/api/skills` | Read skill progress for the selected profile. |
| GET/POST | `/questboard/api/settings/quest-visibility` | Read or update quest visibility settings. |
| GET/POST | `/questboard/api/settings/locale` | Read or update locale settings. Only English is currently applied. |
| POST | `/questboard/api/settings/profile` | Persist the profile selected in the settings dropdown. Nyx keeps that selection until another profile is chosen manually; activity is used only to establish an initial fallback when the stored profile is unavailable. |

Debug routes are registered only when `enableDebugEndpoints` is true in the runtime settings file. Debug options
that write files also require POST. The debug routes are:

- `GET/POST /questboard/debug/raw-quest-db`
- `GET/POST /questboard/debug/location-hints`
