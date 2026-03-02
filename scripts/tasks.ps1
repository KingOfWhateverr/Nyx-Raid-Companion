<#+
.SYNOPSIS
  Unified task orchestrator for local development and CI.

.DESCRIPTION
  Runs repository automation tasks from a single entrypoint.

.NOTES
  Task Matrix (deterministic and explicit)
    build   : restore (optional via -SkipRestore), then build
    lint    : format (verify or fix via -Fix), markdown lint (verify or fix via -Fix), then build (Debug, -NoDeploy)
    ci      : restore, format (verify), markdown lint, build (Release, -NoDeploy, -WarningsAsErrors), then test
    release : restore (optional via -SkipRestore), format (verify), build (configurable), then publish
    clean   : clean only (delegates to scripts/clean-working-tree.ps1)

.EXAMPLE
  pwsh -File .\scripts\tasks.ps1 -Task build -Configuration Release

.EXAMPLE
  pwsh -File .\scripts\tasks.ps1 -Task lint -Fix

.EXAMPLE
  pwsh -File .\scripts\tasks.ps1 -Task ci
#>

[CmdletBinding()]
param(
  [Parameter(Mandatory = $true, HelpMessage = 'Deterministic task selector: build, lint, ci, release, or clean.')]
  [ValidateSet('build', 'lint', 'ci', 'release', 'clean')]
  [string]$Task,

  [Parameter(HelpMessage = 'Build configuration for build/release tasks and publish output (Debug or Release).')]
  [ValidateSet('Debug', 'Release')]
  [string]$Configuration = 'Release',

  [Parameter(HelpMessage = 'Skip restore where supported by the selected task (build and release).')]
  [switch]$SkipRestore,
  [Parameter(HelpMessage = 'Disable auto-deploy behavior during build/test/publish steps when supported by the selected task.')]
  [switch]$NoDeploy,
  [Parameter(HelpMessage = 'Treat compiler warnings as errors for build steps when supported by the selected task.')]
  [switch]$WarningsAsErrors,
  [Parameter(HelpMessage = 'For lint task only: apply format and markdown lint fixes instead of verify-only mode.')]
  [switch]$Fix,
  [Parameter(HelpMessage = 'Publish output directory for release task (passed to dotnet publish -o).')]
  [string]$PublishOutput = 'publish'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Write-Step {
  param(
    [Parameter(Mandatory = $true)]
    [string]$TaskName,

    [Parameter(Mandatory = $true)]
    [string]$CommandLine
  )

  Write-Host "[task:$TaskName] $CommandLine" -ForegroundColor Cyan
}

function Join-CommandParts {
  param(
    [Parameter(Mandatory = $true)]
    [string[]]$Parts
  )

  return (($Parts | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }) -join ' ')
}

function Get-RepoRoot {
  return (Split-Path -Parent $PSScriptRoot)
}

function Get-SolutionPath {
  param(
    [Parameter(Mandatory = $true)]
    [string]$RepoRoot
  )

  $solution = Join-Path $RepoRoot 'NyxsQuestTracker.sln'
  if (-not (Test-Path $solution)) {
    throw "Solution not found at: $solution"
  }

  return $solution
}

function Get-DotNetConfigurationArgs {
  param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
  )

  return @('-c', $Configuration)
}

function Get-DotNetPropertyArgs {
  param(
    [switch]$NoDeploy,
    [switch]$WarningsAsErrors
  )

  $props = @()

  if ($NoDeploy) {
    $props += '-p:NyxAutoDeploy=false'
  }

  if ($WarningsAsErrors) {
    $props += '-p:TreatWarningsAsErrors=true'
  }

  return $props
}

function Invoke-Restore {
  param(
    [Parameter(Mandatory = $true)]
    [string]$RepoRoot,

    [Parameter(Mandatory = $true)]
    [string]$Solution,

    [switch]$Skip
  )

  if ($Skip) {
    Write-Host 'Skipping restore.' -ForegroundColor Yellow
    return
  }

  $lockFiles = Get-ChildItem -Path $RepoRoot -Recurse -Filter packages.lock.json -ErrorAction SilentlyContinue
  if ($lockFiles -and $lockFiles.Count -gt 0) {
    Write-Step -TaskName $Task -CommandLine (Join-CommandParts -Parts @('dotnet', 'restore', $Solution, '--locked-mode'))
    dotnet restore $Solution --locked-mode | Out-Host
    return
  }

  Write-Warning 'No packages.lock.json found; running restore without --locked-mode.'
  Write-Step -TaskName $Task -CommandLine (Join-CommandParts -Parts @('dotnet', 'restore', $Solution))
  dotnet restore $Solution | Out-Host
}

function Invoke-Format {
  param(
    [Parameter(Mandatory = $true)]
    [string]$Solution,

    [switch]$Fix
  )

  if ($Fix) {
    Write-Step -TaskName $Task -CommandLine (Join-CommandParts -Parts @('dotnet', 'format', $Solution))
    dotnet format $Solution | Out-Host
    return
  }

  Write-Step -TaskName $Task -CommandLine (Join-CommandParts -Parts @('dotnet', 'format', $Solution, '--verify-no-changes'))
  dotnet format $Solution --verify-no-changes | Out-Host
}

function Invoke-MarkdownLint {
  param(
    [switch]$Fix
  )

  $npx = Get-Command npx -ErrorAction SilentlyContinue
  if (-not $npx) {
    throw 'npx was not found. Install Node.js (or ensure it is on PATH) to run Markdown linting.'
  }

  if ($Fix) {
    Write-Step -TaskName $Task -CommandLine 'npx --yes markdownlint-cli2@latest --fix "**/*.md"'
    npx --yes markdownlint-cli2@latest --fix "**/*.md" | Out-Host
    return
  }

  Write-Step -TaskName $Task -CommandLine 'npx --yes markdownlint-cli2@latest "**/*.md"'
  npx --yes markdownlint-cli2@latest "**/*.md" | Out-Host
}

function Invoke-BuildAndTest {
  param(
    [Parameter(Mandatory = $true)]
    [string]$Solution,

    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [switch]$NoDeploy,
    [switch]$WarningsAsErrors,
    [switch]$RunTests
  )

  $configurationArgs = @(Get-DotNetConfigurationArgs -Configuration $Configuration)
  $buildProps = @(Get-DotNetPropertyArgs -NoDeploy:$NoDeploy -WarningsAsErrors:$WarningsAsErrors)
  $testProps = @(Get-DotNetPropertyArgs -NoDeploy:$NoDeploy)

  $buildCommandArgs = @('build', $Solution) + $configurationArgs + $buildProps
  Write-Step -TaskName $Task -CommandLine (Join-CommandParts -Parts (@('dotnet') + $buildCommandArgs))
  dotnet @buildCommandArgs | Out-Host

  if ($RunTests) {
    $testCommandArgs = @('test', $Solution) + $configurationArgs + $testProps
    Write-Step -TaskName $Task -CommandLine (Join-CommandParts -Parts (@('dotnet') + $testCommandArgs))
    dotnet @testCommandArgs | Out-Host
  }
}

function Invoke-PublishServer {
  param(
    [Parameter(Mandatory = $true)]
    [string]$RepoRoot,

    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [switch]$NoDeploy,
    [string]$OutputPath = 'publish'
  )

  $projectPath = Join-Path $RepoRoot 'src/NyxsQuestTracker.Server/NyxsQuestTracker.Server.csproj'
  if (-not (Test-Path $projectPath)) {
    throw "Server project not found at: $projectPath"
  }

  $configurationArgs = @(Get-DotNetConfigurationArgs -Configuration $Configuration)
  $publishProps = @(Get-DotNetPropertyArgs -NoDeploy:$NoDeploy)

  $publishCommandArgs = @('publish', $projectPath) + $configurationArgs + @('-o', $OutputPath) + $publishProps
  Write-Step -TaskName $Task -CommandLine (Join-CommandParts -Parts (@('dotnet') + $publishCommandArgs))
  dotnet @publishCommandArgs | Out-Host
}

function Assert-TaskPolicy {
  param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('build', 'lint', 'ci', 'release', 'clean')]
    [string]$TaskName,

    [switch]$NoDeployRequested,
    [switch]$WarningsAsErrorsRequested,
    [switch]$FixRequested,
    [ValidateSet('Debug', 'Release')]
    [string]$SelectedConfiguration
  )

  switch ($TaskName) {
    'lint' {
      if ($NoDeployRequested -or $WarningsAsErrorsRequested) {
        Write-Warning 'lint task ignores -NoDeploy/-WarningsAsErrors; lint policy always builds Debug with deploy disabled and no test pass.'
      }
    }

    'ci' {
      if ($FixRequested) {
        throw 'ci task must stay verify-only. Remove -Fix and run ci again.'
      }

      if ($SelectedConfiguration -ne 'Release') {
        Write-Warning "ci task ignores -Configuration $SelectedConfiguration; ci policy always uses Release build + tests with deploy disabled and warnings as errors."
      }
    }
  }
}

$repoRoot = Get-RepoRoot
$solution = Get-SolutionPath -RepoRoot $repoRoot
Assert-TaskPolicy -TaskName $Task -NoDeployRequested:$NoDeploy -WarningsAsErrorsRequested:$WarningsAsErrors -FixRequested:$Fix -SelectedConfiguration $Configuration

Push-Location $repoRoot
try {
  switch ($Task) {
    'build' {
      Invoke-Restore -RepoRoot $repoRoot -Solution $solution -Skip:$SkipRestore
      Invoke-BuildAndTest -Solution $solution -Configuration $Configuration -NoDeploy:$NoDeploy -WarningsAsErrors:$WarningsAsErrors
    }

    'lint' {
      # lint is intentionally fast and deterministic for local hygiene: Debug build only,
      # deployment disabled, and no test run so formatting/markdown issues fail quickly.
      Invoke-Format -Solution $solution -Fix:$Fix
      Invoke-MarkdownLint -Fix:$Fix
      Invoke-BuildAndTest -Solution $solution -Configuration Debug -NoDeploy
    }

    'ci' {
      # ci is intentionally stricter than lint: full restore + verify-only lint,
      # Release build with warnings-as-errors, deployment disabled, and tests required.
      Invoke-Restore -RepoRoot $repoRoot -Solution $solution
      Invoke-Format -Solution $solution
      Invoke-MarkdownLint
      Invoke-BuildAndTest -Solution $solution -Configuration Release -NoDeploy -WarningsAsErrors -RunTests
    }

    'release' {
      Invoke-Restore -RepoRoot $repoRoot -Solution $solution -Skip:$SkipRestore
      Invoke-Format -Solution $solution
      Invoke-BuildAndTest -Solution $solution -Configuration $Configuration -NoDeploy:$NoDeploy -WarningsAsErrors:$WarningsAsErrors
      Invoke-PublishServer -RepoRoot $repoRoot -Configuration $Configuration -NoDeploy:$NoDeploy -OutputPath $PublishOutput
    }

    'clean' {
      Write-Step -TaskName $Task -CommandLine 'pwsh -File .\scripts\clean-working-tree.ps1'
      pwsh -File .\scripts\clean-working-tree.ps1
    }
  }
}
finally {
  Pop-Location
}
