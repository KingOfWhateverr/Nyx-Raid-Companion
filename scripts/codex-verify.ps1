<#+
.SYNOPSIS
  Deterministic verification wrapper for Codex agents.

.DESCRIPTION
  Runs lint, build, and any repository test projects in a fixed order and exits non-zero on first failure.
  Prints a short pass/fail summary suitable for agent logs.

.EXAMPLE
  pwsh -File ./scripts/codex-verify.ps1
#>

[CmdletBinding()]
param(
  [ValidateSet('Debug', 'Release')]
  [string]$Configuration = 'Release'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $repoRoot 'NyxsQuestTracker.sln'
if (-not (Test-Path $solution)) {
  Write-Host 'SUMMARY: FAIL (solution file not found).' -ForegroundColor Red
  exit 1
}

$testProjects = @(Get-ChildItem -Path (Join-Path $repoRoot 'tests') -Recurse -Filter '*.csproj' | Where-Object { $_.BaseName -match '(?i)test(s)?$' })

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
  Invoke-Step -Name 'lint-and-build' -Action {
    pwsh -File (Join-Path $repoRoot 'scripts/tasks.ps1') -Task lint -Configuration $Configuration -WarningsAsErrors
  }

  if ($testProjects.Count -gt 0) {
    Invoke-Step -Name 'tests' -Action {
      dotnet test $solution -c $Configuration -p:NyxAutoDeploy=false --no-build
      if ($LASTEXITCODE -ne 0) {
        throw "dotnet test failed with exit code $LASTEXITCODE."
      }
    }

    Write-Host 'SUMMARY: PASS (lint/build -> tests).' -ForegroundColor Green
  }
  else {
    Write-Host '[tests] SKIP (no test projects found)' -ForegroundColor Yellow
    Write-Host 'SUMMARY: PASS (lint/build).' -ForegroundColor Green
  }
  exit 0
}
finally {
  Pop-Location
}
