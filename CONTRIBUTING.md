# Contributing

## Branches

This repo uses the following long-lived branches:

- `development-5.0`: SPT 5.0 development and beta branch (`v2.x`)
- `spt-4.1`: SPT 4.1.x maintenance and release branch (`v1.x`)
- `main`: stable releases and tagged snapshots

Validation:

- GitHub Actions validates pull requests and pushes targeting `main`, `development-5.0`, and `spt-4.1`.
- Pushing a `v*` tag triggers the release workflow. It verifies that the tag matches the mod version and that the
  commit belongs to `main`, `development-5.0`, or `spt-4.1`, then builds, validates, and uploads `dist/*.zip` and
  `dist/*.sha256`.

## Pull requests

Guidelines:

- Keep PRs small and focused.
- Use a meaningful title and describe what changed and why.
- Prefer adding or updating tests when fixing bugs.
- Avoid committing generated artifacts such as `bin/`, `obj/`, `publish/`, `tmp/`, or `dist/`.
- Keep contract documentation in sync with code changes.

Before opening a PR, run:

```powershell
pwsh -File .\scripts\tasks.ps1 -Task ci
```

That runs:

- Version consistency validation (`Directory.Build.props`, `build.json`, `package.json`, `package-lock.json`,
  `packages.lock.json`, and `THIRD-PARTY-NOTICES.txt`)
- NuGet restore, using locked mode when `packages.lock.json` is present
- C# formatting via `dotnet format --verify-no-changes`
- PowerShell syntax checks via `Parser::ParseFile` across `scripts/*.ps1` (and `PSScriptAnalyzer` when installed)
- Web SPA i18n consistency checks across all 17 locales via `scripts/check-i18n-consistency.ps1`
- Markdown linting via `markdownlint-cli2`
- Web SPA checks via Biome (`npm run lint`), `npm run typecheck`, Vitest (`npm test`), and `npm run build`
- Release .NET build (`-NoDeploy -WarningsAsErrors`) and `dotnet test`

## Formatting and linting

- C# formatting is enforced by `dotnet format` in CI.
- Biome enforces Web SPA formatting and linting (`npm run lint` / `npm run format` in `src/NyxRaidCompanion.Web`).
- PowerShell scripts under `scripts/` are checked for syntax errors and `PSScriptAnalyzer` findings (when available).
- Markdown is linted by `markdownlint-cli2`.

Local lint:

```powershell
pwsh -File .\scripts\tasks.ps1 -Task lint
```

Apply C#, Biome, and Markdown formatting fixes:

```powershell
pwsh -File .\scripts\tasks.ps1 -Task lint -Fix
```

## Tooling and packaging notes

- Dev-only quest database audit tooling lives under `tools/NyxRaidCompanion.DataAudit/` and is never packaged into
  `dist/`.
- Release packaging (`scripts/package-mod.ps1`) verifies required assemblies and JSON assets inside the zip, rejects
  forbidden `.js`/`.ts`/`.tsx`/`.jsx`/`.css`/`.map`/`.pdb` entries on disk, and writes a companion `.zip.sha256`
  checksum file in `dist/`.
