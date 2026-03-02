<#+
.SYNOPSIS
  Deterministic verification wrapper for Codex agents.

.DESCRIPTION
  Runs lint, build, and renderer tests in a fixed order and exits non-zero on first failure.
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
$rendererTestsProject = Join-Path $repoRoot 'src/NyxsQuestTracker.RendererTests/NyxsQuestTracker.RendererTests.csproj'

if (-not (Test-Path $solution)) {
  Write-Host 'SUMMARY: FAIL (solution file not found).' -ForegroundColor Red
  exit 1
}

if (-not (Test-Path $rendererTestsProject)) {
  Write-Host 'SUMMARY: FAIL (renderer tests project not found).' -ForegroundColor Red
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
  Invoke-Step -Name 'lint' -Action {
    pwsh -File (Join-Path $repoRoot 'scripts/tasks.ps1') -Task lint
  }

  Invoke-Step -Name 'build' -Action {
    dotnet build $solution -c $Configuration -p:NyxAutoDeploy=false
  }

  Invoke-Step -Name 'renderer-tests' -Action {
    dotnet test $rendererTestsProject -c $Configuration -p:NyxAutoDeploy=false --no-build
  }

  Write-Host 'SUMMARY: PASS (lint -> build -> renderer-tests).' -ForegroundColor Green
  exit 0
}
finally {
  Pop-Location
}
