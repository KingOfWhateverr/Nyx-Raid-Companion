<#+
.SYNOPSIS
  Read-only static audit wrapper for QA review mode.

.DESCRIPTION
  Runs static checks only (no dotnet build/test). Exits non-zero when a check fails.
  Prints a short pass/fail summary suitable for agent logs.

.EXAMPLE
  pwsh -File ./scripts/codex-readonly-audit.ps1
#>

[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $repoRoot 'NyxsQuestTracker.sln'

if (-not (Test-Path $solution)) {
  Write-Host 'SUMMARY: FAIL (solution file not found).' -ForegroundColor Red
  exit 1
}

function Invoke-Step {
  param(
    [Parameter(Mandatory = $true)]
    [string]$Name,

    [Parameter(Mandatory = $true)]
    [scriptblock]$Action
  )

  Write-Host "[$Name] START" -ForegroundColor Cyan
  & $Action
  if ($LASTEXITCODE -ne 0) {
    Write-Host "[$Name] FAIL (exit code $LASTEXITCODE)" -ForegroundColor Red
    Write-Host "SUMMARY: FAIL ($Name)." -ForegroundColor Red
    exit $LASTEXITCODE
  }

  Write-Host "[$Name] PASS" -ForegroundColor Green
}

Push-Location $repoRoot
try {
  Invoke-Step -Name 'dotnet-format-verify' -Action {
    dotnet format $solution --verify-no-changes
  }

  Invoke-Step -Name 'markdownlint' -Action {
    npx --yes markdownlint-cli2@0.18.1 "**/*.md"
  }

  Invoke-Step -Name 'web-lint' -Action {
    $webRoot = Join-Path $repoRoot 'src/NyxsQuestTracker.Web'
    if (-not (Test-Path -LiteralPath $webRoot)) {
      Write-Error "Web SPA directory not found at: $webRoot"
    }

    Push-Location $webRoot
    try {
      npm run lint
    }
    finally {
      Pop-Location
    }
  }

  Invoke-Step -Name 'web-typecheck' -Action {
    $webRoot = Join-Path $repoRoot 'src/NyxsQuestTracker.Web'
    if (-not (Test-Path -LiteralPath $webRoot)) {
      Write-Error "Web SPA directory not found at: $webRoot"
    }

    Push-Location $webRoot
    try {
      npm run typecheck
    }
    finally {
      Pop-Location
    }
  }

  Invoke-Step -Name 'doc-contract-check' -Action {
    pwsh -File (Join-Path $repoRoot 'scripts/codex-doc-contract-check.ps1')
  }

  Write-Host 'SUMMARY: PASS (static checks only).' -ForegroundColor Green
  exit 0
}
finally {
  Pop-Location
}
