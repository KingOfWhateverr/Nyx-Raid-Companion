# Contributing

## Branches

This repo uses two long-lived branches:

- `development`: integration branch for day-to-day work
- `main`: milestone snapshots and eventual stable releases

Unless the change is a milestone/release update, open PRs against `development`.

## Pull requests

Guidelines:

- Keep PRs small and focused.
- Use a meaningful title and describe *what* changed and *why*.
- Prefer adding or updating tests when fixing bugs.
- Avoid committing generated artifacts (e.g., `bin/`, `obj/`, `publish/`).

Before opening a PR, run:

```powershell
pwsh -File .\scripts\tasks.ps1 -Task ci
```

That verifies:

- NuGet restore (locked mode when `packages.lock.json` is present)
- C# formatting (`dotnet format --verify-no-changes`)
- Markdown linting (markdownlint-cli2)
- Build + tests (deploy disabled)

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
