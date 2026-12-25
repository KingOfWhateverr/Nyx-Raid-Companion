# Nyx Raid Companion

**SPT 5.0.0** · Server-only mod · No client plugin · MIT License

A live raid board for **Single Player Tarkov** that runs in your browser on a second monitor, tablet, or phone. It reads
your active profile straight from the running SPT server, so your quests, keys, Hideout upgrades, stash keep/sell counts,
and EFT 1.0 storyline progress update automatically as you play. No wiki alt-tabbing and no manually ticking off quests.

![Raid Prep on Customs showing active tasks, story objectives, loadout checks, and key status](./docs/images/raid-prep.png)

## What's Inside

- **Raid Prep & In-Raid View:** Shows which map gives you the most task overlap right now, checks whether your keys are
  in your pouch, stash, or missing (with trader barters if you need one), lists map extracts and transits, and checks
  your loadout before you queue. Includes a **Scav Run** tab and a stripped-down **In-Raid View** built for a second
  monitor.
- **EFT 1.0 Storyline:** Tracks all 10 story chapters, all 4 endings (`Savior`, `Survivor`, `Debtor`, `Fallen`),
  Kerman's evidence board, audio tapes, and missable choices or side-task traps. Starts spoiler-safe by default; flip to
  **All Spoilers** whenever you want the full ending planner and flowchart.
- **Tasks & Task Tree:** Browse tasks by trader, map, or unlock rewards, keep personal notes on any quest, and view an
  interactive prerequisite tree per trader or focused straight on **Kappa**, **Lightkeeper**, **Gunsmith**, or **The
  Labyrinth**.
- **Stash, Hideout & Gunsmith:** Tells you what to keep and what's safe to sell across active/upcoming tasks, story
  steps, Hideout upgrades, and pinned crafts, alongside Hideout upgrade paths and Gunsmith build checks.
- **Profile & Endgame:** Level and XP forecast, EFT 1.0 **Kappa / Collector** checklist, **Prestige 1–6** tracking,
  skills, and pinnable achievements.
- **Quality of Life:** `Ctrl+K` quick lookup for any item or quest, Dark & Light themes, post-raid recap, all 17 SPT
  languages, and JSON backup/restore for your pins and notes.

## Screenshots

| In-Raid View | Task Tree |
| :---: | :---: |
| ![In-Raid View on Customs](./docs/images/in-raid-view.png) | ![Interactive Therapist Task Tree](./docs/images/task-tree.png) |

| Stash & Hideout (Keep / Safe to Sell) | Profile — Traders & Kappa |
| :---: | :---: |
| ![Stash Required Items with surplus values](./docs/images/stash-hideout.png) | ![Trader loyalty progress and Collector checklist](./docs/images/profile-kappa.png) |

| Story — Active Chapters | Light Theme & Quick Search (`Ctrl+K`) |
| :---: | :---: |
| ![Story chapter progress on Falling Skies](./docs/images/story-chapters.png) | ![Light theme with Ctrl+K LEDX keep/sell lookup](./docs/images/light-theme-search.png) |

<details>
<summary><strong>Story Endings &amp; Flowchart preview (contains EFT 1.0 ending spoilers)</strong></summary>

<br>

![Story Endings view in All Spoilers mode](./docs/images/story-endings.png)

</details>

## Install

Requires **SPT 5.0.0** (`5.0.x`). Playing on **SPT 4.1.x**? Use the
[`spt-4.1`](https://github.com/KingOfWhateverr/Nyx-Raid-Companion/tree/spt-4.1) branch instead.

1. Download `nyxraidcompanion-<version>.zip` from **Releases** (or SPT Forge).
2. Extract it into your SPT root folder so the mod lands at `SPT_Runtime/user/mods/NyxRaidCompanion/`.
3. Start `SPT.Server.exe`.
4. Open [https://127.0.0.1:6969/raidboard](https://127.0.0.1:6969/raidboard) in your browser and pick your profile in
   the top bar.

Your browser will show a self-signed HTTPS warning the first time you open `/raidboard`. That's normal for SPT's local
server — click through it once and you're set.

- **Updating:** Delete the old `NyxRaidCompanion` folder before extracting the new zip. Keep the `data/` folder inside
  it if you want to keep your existing pins, notes, and settings.
- **Uninstalling:** Stop `SPT.Server.exe` and delete `SPT_Runtime/user/mods/NyxRaidCompanion/`.

## Good to Know

- **Server-only, zero dependencies:** Nothing goes in `BepInEx/plugins` and no other mods are required.
- **Read-only against SPT:** Never edits your profile, SPT database files, or the in-game version watermark. Your pins,
  notes, and UI settings stay in `SPT_Runtime/user/mods/NyxRaidCompanion/data/`.
- **Mod friendly:** Built to pick up custom traders, custom quests, and SVM tweaks cleanly.
- **100% local:** No telemetry, no analytics, and no outbound internet requests.
- **Phone / tablet on LAN:** Raid Board listens on SPT's HTTP address (`127.0.0.1` by default). If you bind SPT to your
  LAN IP in `SPT_Data/configs/http.json`, you can open `https://<host-lan-ip>:6969/raidboard` from another device on
  your network. Just keep in mind the endpoints are unauthenticated and meant for single-user / trusted LAN use.

## Troubleshooting & Bug Reports

- **Browser security warning:** Normal for SPT's local HTTPS certificate. Accept the prompt to load `/raidboard`.
- **Brand new profile:** Opening `/raidboard` before creating a PMC shows a waiting banner and loads automatically as
  soon as your character exists.
- **Reporting a bug:** Open **Settings -> Copy Diagnostics** (automatically strips your nickname and profile ID), and
  include that along with any `[Nyx Raid Companion]` lines from `SPT_Runtime/user/logs/` and your mod list.

## Building from Source & Maintainer Docs

<details>
<summary>Developer setup, build commands, and technical docs</summary>

Requires the **.NET 10 SDK**, **Node.js** (`npm` / `npx`), and a local SPT 5.0 install (set `NYX_SPT_ROOT` if you want
auto-deploy).

```powershell
# Build web bundle + .NET mod
pwsh -File .\scripts\tasks.ps1 -Task build -Configuration Release

# Run full lint, typecheck, Vitest, and dotnet test suite
pwsh -File .\scripts\tasks.ps1 -Task ci

# Package release zip + sha256 into dist/
pwsh -File .\scripts\tasks.ps1 -Task release -Configuration Release -NoDeploy -WarningsAsErrors

# Run live HTTP smoke checks against a running SPT server
pwsh -File .\scripts\smoke-live-server.ps1
```

- [docs/architecture.md](./docs/architecture.md) — Startup flow, security boundaries, algorithms, and file map
- [docs/development.md](./docs/development.md) — Local workflow, headless testing, and deploy setup
- [docs/api.md](./docs/api.md) — HTTP routes, mutation rules, and request limits
- [docs/data-formats.md](./docs/data-formats.md) — DTO shapes, condition flattening, and map resolution
- [docs/conditions.md](./docs/conditions.md) & [docs/rewards.md](./docs/rewards.md) — Domain parsing notes
- [CHANGELOG.md](./CHANGELOG.md) — Version history

</details>

## License

MIT License — see [LICENSE](./LICENSE). Third-party frontend packages (`preact`, `@dagrejs/dagre`, `@dagrejs/graphlib`)
are listed in [THIRD-PARTY-NOTICES.txt](./THIRD-PARTY-NOTICES.txt).
