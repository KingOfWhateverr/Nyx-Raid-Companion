# Nyx's Quest Tracker — API (minimal)

This file intentionally stays short.

## Base path

- `/questboard...`

## Route source of truth

- `src/NyxsQuestTracker.Server/NyxsQuestTrackerWebAppEndpoints.cs`

## Core routes

### UI

- `GET /questboard`
- `GET /questboard/css/site.css`
- Settings view: `GET /questboard?view=settings`

### Operational

- `GET /questboard/ping`

### Index

- `GET|POST /questboard/api/index`
- `GET|POST /questboard/api/v1/index`

Detailed v1 schema/order/version guarantees:

- `docs/api-index.md`

### Status

- `GET /questboard/api/profiles`
- `GET /questboard/api/status?profileId=<id>`
- `GET /questboard/api/hideout`

### Admin

- `POST /questboard/api/admin/rebuild`
- `GET /questboard/api/admin/rebuild/status`

### Client zone catalog

- `GET /questboard/api/v1/client/zones`
- `POST /questboard/api/v1/client/zones`

### Debug

- `GET|POST /questboard/debug/location-hints`
- `GET|POST /questboard/debug/raw-quest-db`

## Test examples

- `https://127.0.0.1:6969/questboard/ping`
- `https://127.0.0.1:6969/questboard/api/v1/index`
- `https://127.0.0.1:6969/questboard/debug/location-hints`
