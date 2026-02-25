<#+
.SYNOPSIS
  Standard build entrypoint.

.DESCRIPTION
  Restores and builds the solution. Intended for local dev and CI.

.EXAMPLE
  pwsh -File .\scripts\build.ps1 -Configuration Release
#>

[CmdletBinding()]
param(
  [ValidateSet('Debug','Release')]
  [string]$Configuration = 'Release',

  # If set, skips `dotnet restore`.
  [switch]$SkipRestore,

  # If set, passes -p:NyxAutoDeploy=false (recommended for CI).
  [switch]$NoDeploy,

  # If set, passes -p:TreatWarningsAsErrors=true (recommended for CI).
  [switch]$WarningsAsErrors
)

$ErrorActionPreference = 'Stop'

$RepoRoot = Split-Path -Parent $PSScriptRoot
$Solution = Join-Path $RepoRoot 'NyxsQuestTracker.sln'

Push-Location $RepoRoot
try {
  if (-not $SkipRestore) {
    dotnet restore $Solution | Out-Host
  }

  $deployProp = @()
  if ($NoDeploy) {
    $deployProp = @('-p:NyxAutoDeploy=false')
  }

  $warnProp = @()
  if ($WarningsAsErrors) {
    $warnProp = @('-p:TreatWarningsAsErrors=true')
  }

  dotnet build $Solution -c $Configuration @deployProp @warnProp | Out-Host
}
finally {
  Pop-Location
}
