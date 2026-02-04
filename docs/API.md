# Nyx’s Quest Tracker — API

Base path:

- `/questboard...`

## Client compatibility (SPT zlib-first stack)

SPT may return zlib-compressed JSON without a `Content-Encoding` header. For browser/curl-friendly **plain JSON**, send:

- `responsecompressed: 0`
- `Accept: application/json`

Notes:

- The **HTML UI routes** do not require `responsecompressed: 0`.
- All **JSON API routes** should be called with `responsecompressed: 0` from tooling.

Routing model and endpoint registration is documented in `docs/HTTP_ROUTING.md`.

---

## Web UI (server-rendered HTML)

- `GET /questboard`
- `GET /questboard/settings`
- `GET /questboard/css/site.css` (cache-friendly)

Render-only flags (querystring):

- `?dense=1`
- `?showObjectiveDetails=1` (alias: `?objectives=1`)
- `?showItemObjectives=1` (alias: `?itemObjectives=1`)
- `?graphCompact=1`

Full list and behavior: `docs/RENDER_FLAGS.md`.

---

## Operational

### `GET /questboard/ping`

Returns a simple JSON payload for smoke testing.

Example:

```bash
curl -k -H "responsecompressed: 0" -H "Accept: application/json" https://127.0.0.1:6969/questboard/ping
```

---

## Quest index APIs

There are two index shapes:

- **Tree index**: `GET|POST /questboard/api/index`
- **Versioned DTO (v1)**: `GET|POST /questboard/api/v1/index`

Contract details (ordering, IDs, schema): `docs/api-index.md`.

### `GET|POST /questboard/api/index` (tree)

Default behavior:

- With no params: returns the tree index as-is.

Supported boolean params (querystring or JSON body):

- `rebuild=1` — force rebuild
- `unresolved=1` / `includeUnresolved=1` / `includeUnresolvedQuestData=1` — include unresolved objective + quest payload
- `file=1` / `writeFile=1` — write debug output to disk and return `{ filePath }` response

Examples:

```bash
curl -k -H "responsecompressed: 0" -H "Accept: application/json" https://127.0.0.1:6969/questboard/api/index
curl -k -H "responsecompressed: 0" -H "Accept: application/json" "https://127.0.0.1:6969/questboard/api/index?rebuild=1"
curl -k -H "responsecompressed: 0" -H "Accept: application/json" "https://127.0.0.1:6969/questboard/api/index?includeUnresolved=1&writeFile=1"
```

### `GET|POST /questboard/api/v1/index` (v1 DTO)

Examples:

```bash
curl -k -H "responsecompressed: 0" -H "Accept: application/json" https://127.0.0.1:6969/questboard/api/v1/index
curl -k -H "responsecompressed: 0" -H "Accept: application/json" "https://127.0.0.1:6969/questboard/api/v1/index?rebuild=1"
```

---

## Status APIs (Milestone 4)

### `GET /questboard/api/profiles`

Returns available profiles used by the status overlay.

### `GET /questboard/api/status?profileId=<id>`

Returns a status snapshot for the selected profile. If `profileId` is omitted, the server uses the currently selected profile.

---

## Admin

### `POST /questboard/api/admin/rebuild`

Kicks off a rebuild (used by the Settings page). Returns `202` with `{ started, state }`.

### `GET /questboard/api/admin/rebuild/status`

Returns the current rebuild state.

---

## Client ingest (quest zone catalog)

Quest trigger zones are runtime client scene objects. The server accepts a client-supplied catalog so the indexer can map zone identifiers to maps deterministically.

- `GET /questboard/api/v1/client/zones`
- `POST /questboard/api/v1/client/zones` (supports `reindex=1|0`, `file=1`)

---

## Debug / diagnostics

These endpoints are intended for development/debugging and may be noisy.

- `GET|POST /questboard/api/debug/conditions`
- `GET|POST /questboard/api/debug/quest-locales`
- `GET|POST /questboard/api/debug/condition-locale-trace`
- `GET /questboard/api/v1/debug/derived-zones`
- `GET /questboard/api/v1/debug/quest-zones`

The authoritative route list lives in:

- `src/NyxsQuestTracker.Server/NyxsQuestTrackerWebAppEndpoints.cs`
