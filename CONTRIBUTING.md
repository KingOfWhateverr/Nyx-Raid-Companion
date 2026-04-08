# Contributing

## Branches

This repo uses two long-lived branches:

- `development`: day-to-day integration branch; direct pushes are allowed and checked manually
- `main`: stable releases and tagged snapshots

Validation:

- pull requests into `development` are validated by GitHub Actions
- pull requests into `main` are validated by GitHub Actions
- merges and pushes to `main` are treated as release attempts and validated by GitHub Actions
- direct pushes to `development` are intentionally checked manually

## Pull requests

Guidelines:

- Keep PRs small and focused.
- Use a meaningful title and describe what changed and why.
- Prefer adding or updating tests when fixing bugs.
- Avoid committing generated artifacts such as `bin/`, `obj/`, or `publish/`.
- Keep contract documentation in sync with code changes.

Before opening a PR, run:

```powershell
pwsh -File .\scripts\tasks.ps1 -Task ci
```

That runs:

- NuGet restore, using locked mode when `packages.lock.json` is present
- C# formatting via `dotnet format --verify-no-changes`
- Markdown linting via `markdownlint-cli2`
- Build and tests, with deploy disabled

## Formatting

- C# formatting is enforced by CI.
- Markdown is linted by CI.

Local lint:

```powershell
pwsh -File .\scripts\tasks.ps1 -Task lint
```

Apply C# formatting changes:

```powershell
pwsh -File .\scripts\tasks.ps1 -Task lint -Fix
```
