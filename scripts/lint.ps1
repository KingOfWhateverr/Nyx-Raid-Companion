<#+
.SYNOPSIS
  Lint/format checks for C#.

.DESCRIPTION
  Uses `dotnet format` with `--verify-no-changes` so CI fails if formatting differs.
  Also runs `dotnet build` with analyzers enabled (Directory.Build.props).

.EXAMPLE
  pwsh -File .\scripts\lint.ps1

.EXAMPLE
  pwsh -File .\scripts\lint.ps1 -Fix
#>

[CmdletBinding()]
param(
  # If set, applies formatting changes instead of verifying.
  [switch]$Fix,

  [ValidateSet('Debug','Release')]
  [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'

$RepoRoot = Split-Path -Parent $PSScriptRoot
$Solution = Join-Path $RepoRoot 'NyxsQuestTracker.sln'

Push-Location $RepoRoot
try {
  # Local tool restore (requires .config/dotnet-tools.json).
  dotnet tool restore | Out-Host

  if ($Fix) {
    dotnet format $Solution | Out-Host
  }
  else {
    dotnet format $Solution --verify-no-changes --severity info | Out-Host
  }

  # Build with deploy disabled to avoid local SPT path/env assumptions.
  dotnet build $Solution -c $Configuration -p:NyxAutoDeploy=false | Out-Host
}
finally {
  Pop-Location
}
