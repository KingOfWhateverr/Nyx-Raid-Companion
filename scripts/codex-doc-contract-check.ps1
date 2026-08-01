<#+
.SYNOPSIS
  Ensures current docs move with route or DTO contract changes.

.DESCRIPTION
  Checks committed changes against a base ref plus current working-tree and untracked files.
  If route registration or DTO model files changed, requires at least one current
  maintainer-facing doc to change in the same change set.

  This is intentionally a light guardrail. It requires route and DTO contract changes to
  move with the current maintainer-facing documentation.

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

$routeSourcePrefixes = @(
  'src/NyxsQuestTracker.Server/NyxsQuestTrackerWebAppEndpoints.cs',
  'src/NyxsQuestTracker.Server/Web/Endpoints/'
)

$dtoSourcePrefixes = @(
  'src/NyxsQuestTracker.Core/Models/'
)

$docPrefixes = @(
  'README.md',
  'docs/'
)

function Test-PathPrefixMatch {
  param(
    [Parameter(Mandatory = $true)]
    [string]$Path,

    [Parameter(Mandatory = $true)]
    [string[]]$Prefixes
  )

  foreach ($prefix in $Prefixes) {
    if ($Path.Equals($prefix, [System.StringComparison]::OrdinalIgnoreCase)) {
      return $true
    }

    if ($Path.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) {
      return $true
    }
  }

  return $false
}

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

  $committedFiles = git diff --name-only "${BaseRef}...HEAD"
  if ($LASTEXITCODE -ne 0) {
    Write-Host 'SUMMARY: FAIL (committed git diff failed).' -ForegroundColor Red
    exit 1
  }

  $workingTreeFiles = git diff --name-only HEAD
  if ($LASTEXITCODE -ne 0) {
    Write-Host 'SUMMARY: FAIL (working-tree git diff failed).' -ForegroundColor Red
    exit 1
  }

  $untrackedFiles = git ls-files --others --exclude-standard
  if ($LASTEXITCODE -ne 0) {
    Write-Host 'SUMMARY: FAIL (untracked file discovery failed).' -ForegroundColor Red
    exit 1
  }

  $normalizedChangedFiles = @()
  foreach ($file in @($committedFiles) + @($workingTreeFiles) + @($untrackedFiles)) {
    if (-not [string]::IsNullOrWhiteSpace($file)) {
      $normalizedChangedFiles += $file.Trim()
    }
  }
  $normalizedChangedFiles = @($normalizedChangedFiles | Sort-Object -Unique)

  if ($normalizedChangedFiles.Count -eq 0) {
    Write-Host 'SUMMARY: PASS (no changed files detected).' -ForegroundColor Green
    exit 0
  }

  $routeChanged = $false
  $dtoChanged = $false
  $docChanged = $false

  foreach ($file in $normalizedChangedFiles) {
    if (-not $routeChanged -and (Test-PathPrefixMatch -Path $file -Prefixes $routeSourcePrefixes)) {
      $routeChanged = $true
    }

    if (-not $dtoChanged -and (Test-PathPrefixMatch -Path $file -Prefixes $dtoSourcePrefixes)) {
      $dtoChanged = $true
    }

    if (-not $docChanged -and (Test-PathPrefixMatch -Path $file -Prefixes $docPrefixes)) {
      $docChanged = $true
    }
  }

  if (-not $routeChanged -and -not $dtoChanged) {
    Write-Host 'SUMMARY: PASS (no route or DTO source changes detected).' -ForegroundColor Green
    exit 0
  }

  if (-not $docChanged) {
    Write-Host (
      'SUMMARY: FAIL (route or DTO changes detected, but no current maintainer docs changed. ' +
      'Update README.md or a file under docs/ when the public contract meaning changes.)'
    ) -ForegroundColor Red
    exit 1
  }

  Write-Host 'SUMMARY: PASS (route or DTO changes detected and current docs were updated).' -ForegroundColor Green
  exit 0
}
finally {
  Pop-Location
}
