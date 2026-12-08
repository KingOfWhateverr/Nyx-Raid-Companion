<#+
.SYNOPSIS
  Deterministic verification wrapper for Codex agents.

.DESCRIPTION
  Runs lint, Web SPA checks/tests, C# build, and repository test projects in a fixed order and exits non-zero on first failure.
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
  if ($Configuration -eq 'Release') {
    Invoke-Step -Name 'ci' -Action {
      pwsh -File (Join-Path $repoRoot 'scripts/tasks.ps1') -Task ci
    }

    Write-Host 'SUMMARY: PASS (ci).' -ForegroundColor Green
    exit 0
  }

  Invoke-Step -Name 'lint-and-build' -Action {
    pwsh -File (Join-Path $repoRoot 'scripts/tasks.ps1') -Task lint -Configuration $Configuration -WarningsAsErrors
  }

  $webRoot = Join-Path $repoRoot 'src/NyxsQuestTracker.Web'
  if (Test-Path -LiteralPath (Join-Path $webRoot 'package.json')) {
    Invoke-Step -Name 'web-tests' -Action {
      Push-Location $webRoot
      try {
        npm test
      }
      finally {
        Pop-Location
      }
    }
  }

  if ($testProjects.Count -gt 0) {
    Invoke-Step -Name 'tests' -Action {
      dotnet test $solution -c $Configuration -p:NyxAutoDeploy=false --no-build
      if ($LASTEXITCODE -ne 0) {
        throw "dotnet test failed with exit code $LASTEXITCODE."
      }
    }

    Write-Host 'SUMMARY: PASS (lint/build -> web-tests -> tests).' -ForegroundColor Green
  }
  else {
    Write-Host '[tests] SKIP (no test projects found)' -ForegroundColor Yellow
    Write-Host 'SUMMARY: PASS (lint/build -> web-tests).' -ForegroundColor Green
  }
  exit 0
}
finally {
  Pop-Location
}
