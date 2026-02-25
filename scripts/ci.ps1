<#+
.SYNOPSIS
  One-shot CI-style verification locally.

.DESCRIPTION
  Runs restore, lint, build, and (if present) tests.
  Intended to match the GitHub Actions workflow.

.EXAMPLE
  pwsh -File .\scripts\ci.ps1
#>

[CmdletBinding()]
param(
  [ValidateSet('Debug','Release')]
  [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'

$RepoRoot = Split-Path -Parent $PSScriptRoot
$Solution = Join-Path $RepoRoot 'NyxsQuestTracker.sln'

Push-Location $RepoRoot
try {
  $lockFiles = Get-ChildItem -Path $RepoRoot -Recurse -Filter packages.lock.json -ErrorAction SilentlyContinue
  if ($lockFiles -and $lockFiles.Count -gt 0) {
    dotnet restore $Solution --locked-mode | Out-Host
  }
  else {
    dotnet restore $Solution | Out-Host
    Write-Host "No packages.lock.json found yet. Run 'dotnet restore' locally to generate lock files and commit them to enable --locked-mode." -ForegroundColor Yellow
  }

  pwsh -File (Join-Path $RepoRoot 'scripts\lint.ps1') -Configuration $Configuration | Out-Host
  pwsh -File (Join-Path $RepoRoot 'scripts\build.ps1') -Configuration $Configuration -SkipRestore -NoDeploy -WarningsAsErrors | Out-Host

  # Safe even if you don't have test projects yet.
  dotnet test $Solution -c $Configuration -p:NyxAutoDeploy=false | Out-Host
}
finally {
  Pop-Location
}
