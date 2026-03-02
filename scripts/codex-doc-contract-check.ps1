<#+
.SYNOPSIS
  Ensures docs are updated when route/DTO contracts change.

.DESCRIPTION
  Checks git diff against a base ref. If endpoint or DTO sources changed, requires related
  docs to be changed in the same diff.

.EXAMPLE
  pwsh -File ./scripts/codex-doc-contract-check.ps1
#>

[CmdletBinding()]
param(
  [string]$BaseRef = 'origin/development'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot

$routeSources = @(
  'src/NyxsQuestTracker.Server/NyxsQuestTrackerWebAppEndpoints.cs'
)

$dtoSourceGlobs = @(
  'src/NyxsQuestTracker.Core/Models/'
)

$requiredDocs = @(
  'docs/API.md',
  'docs/api-index.md'
)

Push-Location $repoRoot
try {
  $null = git rev-parse --verify $BaseRef 2>$null
  if ($LASTEXITCODE -ne 0) {
    Write-Host "Base ref '$BaseRef' not found; falling back to HEAD~1." -ForegroundColor Yellow
    $BaseRef = 'HEAD~1'
    $null = git rev-parse --verify $BaseRef 2>$null
    if ($LASTEXITCODE -ne 0) {
      Write-Host 'SUMMARY: FAIL (unable to resolve base ref for diff).' -ForegroundColor Red
      exit 1
    }
  }

  $changedFiles = git diff --name-only $BaseRef...HEAD
  if ($LASTEXITCODE -ne 0) {
    Write-Host 'SUMMARY: FAIL (git diff failed).' -ForegroundColor Red
    exit 1
  }

  $changedSet = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::Ordinal)
  foreach ($file in $changedFiles) {
    if (-not [string]::IsNullOrWhiteSpace($file)) {
      [void]$changedSet.Add($file.Trim())
    }
  }

  $routeChanged = $false
  foreach ($routeFile in $routeSources) {
    if ($changedSet.Contains($routeFile)) {
      $routeChanged = $true
      break
    }
  }

  $dtoChanged = $false
  foreach ($file in $changedSet) {
    foreach ($prefix in $dtoSourceGlobs) {
      if ($file.StartsWith($prefix, [System.StringComparison]::Ordinal)) {
        $dtoChanged = $true
        break
      }
    }

    if ($dtoChanged) {
      break
    }
  }

  if (-not $routeChanged -and -not $dtoChanged) {
    Write-Host 'SUMMARY: PASS (no route/DTO source changes detected).' -ForegroundColor Green
    exit 0
  }

  $missingDocs = @()
  foreach ($doc in $requiredDocs) {
    if (-not $changedSet.Contains($doc)) {
      $missingDocs += $doc
    }
  }

  if ($missingDocs.Count -gt 0) {
    $missingDisplay = $missingDocs -join ', '
    Write-Host "SUMMARY: FAIL (route/DTO changes detected; missing docs: $missingDisplay)." -ForegroundColor Red
    exit 1
  }

  Write-Host 'SUMMARY: PASS (route/DTO docs updated with source changes).' -ForegroundColor Green
  exit 0
}
finally {
  Pop-Location
}
