<div align="center">

<img src="./docs/images/forge-thumbnail.png" alt="Nyx Raid Companion" width="120" />

# Nyx Raid Companion

**A live, read-only raid board for Single Player Tarkov that runs in your browser on a second monitor, tablet, or phone.**

[![SPT 5.0.0](https://img.shields.io/badge/SPT-5.0.0-d4a04a?style=flat-square)](https://sp-tarkov.com/)
[![Server-Only Mod](https://img.shields.io/badge/Mod_Type-Server_Only-3a506b?style=flat-square)](#install)
[![17 Languages](https://img.shields.io/badge/Locales-17_SPT_Languages-4f6d7a?style=flat-square)](#whats-inside)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512bd4?style=flat-square)](#building-from-source--maintainer-docs)
[![MIT License](https://img.shields.io/badge/License-MIT-2ea043?style=flat-square)](./LICENSE)

[Features](#whats-inside) · [Screenshots](#screenshots) · [Install](#install) · [Good to Know](#good-to-know) ·
[Troubleshooting](#troubleshooting) · [Developers](#building-from-source--maintainer-docs)

</div>

Nyx reads your active PMC profile directly from the running SPT server, so your quests, keys, Hideout upgrades, crafts,
stash keep/sell counts, and EFT 1.0 storyline progress update automatically as you play — no wiki alt-tabbing and no
manually checking off tasks.

![Raid Prep on Customs showing active tasks, loadout checks, boss odds, and key status](./docs/images/raid-prep.png)

## What's Inside

| Area | Highlights |
| :--- | :--- |
| **Raid Prep & In-Raid View** | Ranks maps by active task overlap (or **Squad Overlap** in co-op), checks whether mandatory keys are in your pouch, stash, or covered by a squadmate (with trader barters), lists extracts and transits, and validates quest gear before you deploy. Includes a dedicated **Scav Run** loot tab and a compact **In-Raid View** built for a second screen. |
| **EFT 1.0 Storyline** | Tracks all 10 story chapters, all 4 endings (`Savior`, `Survivor`, `Debtor`, `Fallen`), Mr. Kerman's evidence board, audio tapes, decision forks, and missable choices or side-task traps. Starts **Spoiler-Free** by default; switch to **All Spoilers** whenever you want the full ending planner and interactive flowchart. |
| **Tasks & Task Tree** | Browse tasks by trader, map, or unlock rewards, keep personal notes on any quest, and explore an interactive prerequisite tree grouped by loyalty level — or filter straight to **Kappa**, **Lightkeeper**, **Gunsmith**, or **The Labyrinth**. |
| **Stash, Hideout & Crafting** | Tells you what to keep and what's safe to sell across tasks, Hideout upgrades (with a 4-step lookahead slider), storyline steps, and crafts. Includes a dedicated **Crafting** tab with generator status, active crafts, and separate **Pin Craft** vs. **Pin Unlock** tracking, plus **Gunsmith** build checks. |
| **Profile, Kappa & Prestige** | Level and XP forecast, trader loyalty and rep progress, a 1-screen EFT 1.0 **Kappa / Collector** checklist, **Prestige 1–6** progression, skills, and pinnable achievements. |
| **Quality of Life** | `Ctrl+K` quick lookup for any item, craft, or quest, **Dark** and **Light** themes, post-raid recap, full support for all **17 SPT languages**, and portable JSON backup/restore under **Settings → Advanced**. |

## Screenshots

### Project Fika Co-op & Squad Task Progress

| Squad Overlap & Teammate Key Coverage | Squadmates' Tasks & Teammate Keys |
| :---: | :---: |
| ![Fika Squad Raid Prep showing shared tasks and teammate pouch key coverage](./docs/images/fika-squad.png) | ![Deduplicated Squadmates' Tasks and Teammate Keys on Customs](./docs/images/fika-squad-tasks.png) |

### Interactive Task Tree

![Interactive Therapist Task Tree with loyalty tiers and quest chains](./docs/images/task-tree.png)

| In-Raid View | Stash & Hideout (Keep / Safe to Sell) |
| :---: | :---: |
| ![In-Raid View on Customs](./docs/images/in-raid-view.png) | ![Stash Required Items with lookahead slider and breakdown](./docs/images/stash-hideout.png) |

| Hideout Crafting & Active Crafts | Story — Active Chapters |
| :---: | :---: |
| ![Hideout Crafting tab with generator status and tools-first ingredients](./docs/images/crafting-hideout.png) | ![Story chapter progress on Batya with consequence ticks](./docs/images/story-chapters.png) |

| Profile — Traders & 1-Screen Kappa | Light Theme & Quick Search (`Ctrl+K`) |
| :---: | :---: |
| ![Trader loyalty progress and 1-screen Kappa checklist](./docs/images/profile-kappa.png) | ![Cool slate-blue Light theme with Ctrl+K quick search](./docs/images/light-theme-search.png) |

<details>
<summary><strong>Story Endings &amp; Flowchart preview (contains EFT 1.0 ending spoilers)</strong></summary>

<br>

![Story Endings view and decision path flowchart in All Spoilers mode](./docs/images/story-endings.png)

</details>

## Install

> [!NOTE]
> Requires **SPT 5.0.0** (`5.0.x`). Playing on **SPT 4.1.x**? Use the
> [`spt-4.1`](https://github.com/KingOfWhateverr/Nyx-Raid-Companion/tree/spt-4.1) branch instead.

1. Download `nyxraidcompanion-<version>.zip` from **Releases** (or SPT Forge).
2. Extract it into your SPT root folder so the mod lands at `SPT_Runtime/user/mods/NyxRaidCompanion/`.
3. Start `SPT.Server.exe`.
4. Open [https://127.0.0.1:6969/raidboard](https://127.0.0.1:6969/raidboard) in your browser and select your PMC in the
   top bar.

> [!TIP]
> **First visit & updates:** Your browser will show a self-signed HTTPS warning the first time you open `/raidboard` —
> that's normal for SPT's local server; accept it once and you're set. When updating to a newer version, keep the
> `SPT_Runtime/user/mods/NyxRaidCompanion/data/` folder if you want to preserve your pins, notes, and settings.

- **Uninstalling:** Stop `SPT.Server.exe` and delete `SPT_Runtime/user/mods/NyxRaidCompanion/`.

## Good to Know

- **Server-only, zero dependencies:** Nothing goes into `BepInEx/plugins`, and no other mods are required.
- **Read-only against SPT:** Never modifies your profile JSON, SPT database tables, or the in-game version watermark.
  Your pins, notes, and UI settings live solely in `SPT_Runtime/user/mods/NyxRaidCompanion/data/`.
- **Mod & Project Fika co-op friendly:** Picks up custom traders, custom tasks, and SVM/database tweaks automatically,
  with built-in zero-dependency interfacing for **Project Fika 3.0** (live co-op raid sync, headless filtering,
  per-browser profile/locale isolation, and optional **Squad Task Progress**), **HCM**, **VisitAPI** / **Astral
  Divide**, **TimeGates**, **TraderScarcity**, **Norvinsk Greenhouse**, **QCAdjustments**, and **Add Missing Quest
  Weapon Requirements**.
- **100% local:** Zero analytics, zero update checks, and zero outbound network requests.
- **Phone, tablet, or Fika squad on LAN/VPN:** Raid Board listens on SPT's HTTP address (`127.0.0.1` by default). If you
  bind SPT to your LAN/VPN IP in `SPT_Data/configs/http.json`, you or your Fika squadmates can open
  `https://<host-ip>:6969/raidboard` from another device — each browser keeps its own selected PMC and UI language while
  server-wide admin settings stay restricted to the local host. Keep in mind the endpoints are unauthenticated and
  intended for single-user / trusted LAN or private co-op VPN use.

## Troubleshooting

| Symptom | What to do |
| :--- | :--- |
| **Browser shows an HTTPS certificate warning** | Expected for SPT's local self-signed certificate. Click through the warning once to load `/raidboard`. |
| **Waiting banner on a brand-new profile** | Opening `/raidboard` before creating a PMC shows a waiting banner and loads automatically as soon as your character exists in SPT. |
| **Something looks off after a mod or config change** | Open **Settings → Advanced → Rebuild Index** (or restart `SPT.Server.exe`) to re-scan the live SPT database. |
| **Reporting a bug** | Open **Settings → Advanced → Copy Diagnostics** (automatically strips your nickname and profile ID) and attach it with any `[Nyx Raid Companion]` lines from `SPT_Runtime/user/logs/` plus your mod list. |

## Building from Source & Maintainer Docs

<details>
<summary>Developer setup, build commands, and technical documentation</summary>

<br>

Requires the **.NET 10 SDK**, **Node.js** (`npm` / `npx`), and a local SPT 5.0 install (set `NYX_SPT_ROOT` if you want
auto-deploy on build).

```powershell
# Build embedded web bundle + .NET mod
pwsh -File .\scripts\tasks.ps1 -Task build -Configuration Release

# Run full lint, i18n check, typecheck, Vitest, and dotnet test suite
pwsh -File .\scripts\tasks.ps1 -Task ci

# Package validated release zip + sha256 checksum into dist/
pwsh -File .\scripts\tasks.ps1 -Task release -Configuration Release -NoDeploy -WarningsAsErrors

# Run live HTTP smoke checks against a running SPT server
pwsh -File .\scripts\smoke-live-server.ps1
```

- [docs/architecture.md](./docs/architecture.md) — Boot lifecycle, security boundaries, core algorithms, and file map
- [docs/development.md](./docs/development.md) — Local workflow, headless testing, and deploy setup
- [docs/api.md](./docs/api.md) — HTTP routes, mutation rules, and request limits
- [docs/data-formats.md](./docs/data-formats.md) — DTO shapes, condition flattening, and map resolution
- [docs/conditions.md](./docs/conditions.md) & [docs/rewards.md](./docs/rewards.md) — Domain parsing notes
- [docs/glossary.md](./docs/glossary.md) & [docs/edge-cases.md](./docs/edge-cases.md) — Domain terms and SPT quirks
- [docs/spt-5-0-migration.md](./docs/spt-5-0-migration.md) — SPT 5.0 compatibility and branch notes
- [CHANGELOG.md](./CHANGELOG.md) — Version history

</details>

## License

MIT License — see [LICENSE](./LICENSE). Third-party frontend packages (`preact`, `@dagrejs/dagre`, `@dagrejs/graphlib`)
are listed in [THIRD-PARTY-NOTICES.txt](./THIRD-PARTY-NOTICES.txt).
