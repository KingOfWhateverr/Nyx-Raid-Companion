# Contributing

## Branches

This repo uses two long-lived branches:

- `development`: integration branch for day-to-day work
- `main`: stable releases and tagged snapshots

Unless the change is a release or branch-management update, open PRs against `development`.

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

That verifies:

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
