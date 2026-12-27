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
  pwsh -File ./scripts/check-doc-contract.ps1
#>

[CmdletBinding()]
param(
  [string]$BaseRef = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot

$routeSourcePrefixes = @(
  'src/NyxRaidCompanion.Server/Web/Controllers/',
  'src/NyxRaidCompanion.Server/Web/Endpoints/'
)

$dtoSourcePrefixes = @(
  'src/NyxRaidCompanion.Core/Models/'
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

function Test-HasMergeBase {
  param(
    [Parameter(Mandatory = $true)]
    [string]$Candidate
  )

  $null = git rev-parse --verify --quiet $Candidate 2>$null
  if ($LASTEXITCODE -ne 0) {
    return $false
  }

  $null = git merge-base $Candidate HEAD 2>$null
  return $LASTEXITCODE -eq 0
}

function Resolve-BaseRef {
  param(
    [string]$RequestedBaseRef
  )

  if (-not [string]::IsNullOrWhiteSpace($RequestedBaseRef)) {
    if (Test-HasMergeBase -Candidate $RequestedBaseRef) {
      return $RequestedBaseRef
    }

    Write-Host "Base ref '$RequestedBaseRef' is unavailable or unrelated; falling back to HEAD~1." -ForegroundColor Yellow
    if (Test-HasMergeBase -Candidate 'HEAD~1') {
      return 'HEAD~1'
    }

    return $null
  }

  $candidates = [System.Collections.Generic.List[string]]::new()
  $upstream = git rev-parse --abbrev-ref --symbolic-full-name '@{upstream}' 2>$null
  if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($upstream)) {
    $candidates.Add($upstream.Trim())
  }

  foreach ($candidate in @('origin/development-5.0', 'origin/spt-4.1', 'origin/main', 'HEAD~1')) {
    if (-not $candidates.Contains($candidate)) {
      $candidates.Add($candidate)
    }
  }

  foreach ($candidate in $candidates) {
    if (Test-HasMergeBase -Candidate $candidate) {
      return $candidate
    }
  }

  return $null
}

Push-Location $repoRoot
try {
  $requireBase = $env:GITHUB_EVENT_NAME -eq 'pull_request' -or $PSBoundParameters.ContainsKey('BaseRef')
  if (-not $PSBoundParameters.ContainsKey('BaseRef') -and $env:GITHUB_EVENT_NAME -eq 'pull_request') {
    $BaseRef = if ($env:GITHUB_BASE_REF) { "origin/$env:GITHUB_BASE_REF" } else { 'HEAD~1' }
  }
  elseif ($requireBase -and [string]::IsNullOrWhiteSpace($BaseRef)) {
    $BaseRef = 'HEAD~1'
  }

  $resolvedBaseRef = Resolve-BaseRef -RequestedBaseRef $BaseRef
  if (-not [string]::IsNullOrWhiteSpace($resolvedBaseRef)) {
    $committedFiles = git diff --name-only "${resolvedBaseRef}...HEAD"
    if ($LASTEXITCODE -ne 0) {
      Write-Host 'SUMMARY: FAIL (committed git diff failed).' -ForegroundColor Red
      exit 1
    }
  }
  else {
    if ($requireBase) {
      throw 'Documentation contract check requires a merge base with the requested branch or HEAD~1.'
    }

    $commitCount = git rev-list --count HEAD
    if ($LASTEXITCODE -ne 0 -or $commitCount -ne '1') {
      throw 'Unable to resolve a documentation comparison base or verify a single-commit HEAD.'
    }

    $isShallow = git rev-parse --is-shallow-repository
    if ($LASTEXITCODE -ne 0 -or $isShallow -ne 'false') {
      throw 'Documentation contract check requires full history to verify an orphan root.'
    }

    # A local orphan root has no parent to diff against.
    $committedFiles = git diff-tree --no-commit-id --name-only -r --root HEAD
    if ($LASTEXITCODE -ne 0) {
      Write-Host 'SUMMARY: FAIL (unable to inspect root commit files).' -ForegroundColor Red
      exit 1
    }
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
