<#+
.SYNOPSIS
  Unified task orchestrator for local development and CI.

.DESCRIPTION
  Runs repository automation tasks from a single entrypoint.

.EXAMPLE
  pwsh -File .\scripts\tasks.ps1 -Task build -Configuration Release

.EXAMPLE
  pwsh -File .\scripts\tasks.ps1 -Task lint -Fix

.EXAMPLE
  pwsh -File .\scripts\tasks.ps1 -Task ci
#>

[CmdletBinding()]
param(
  [Parameter(Mandatory = $true)]
  [ValidateSet('build', 'lint', 'ci', 'release', 'clean')]
  [string]$Task,

  [ValidateSet('Debug', 'Release')]
  [string]$Configuration = 'Release',

  [switch]$SkipRestore,
  [switch]$NoDeploy,
  [switch]$WarningsAsErrors,
  [switch]$Fix,
  [string]$PublishOutput = 'publish'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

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
    dotnet restore $Solution --locked-mode | Out-Host
    return
  }

  Write-Warning 'No packages.lock.json found; running restore without --locked-mode.'
  dotnet restore $Solution | Out-Host
}

function Invoke-Format {
  param(
    [Parameter(Mandatory = $true)]
    [string]$Solution,

    [switch]$Fix
  )

  if ($Fix) {
    dotnet format $Solution | Out-Host
    return
  }

  dotnet format $Solution --verify-no-changes | Out-Host
}

function Invoke-MarkdownLint {
  $npx = Get-Command npx -ErrorAction SilentlyContinue
  if (-not $npx) {
    throw 'npx was not found. Install Node.js (or ensure it is on PATH) to run Markdown linting.'
  }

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

  $buildProps = @()
  $testProps = @()

  if ($NoDeploy) {
    $buildProps += '-p:NyxAutoDeploy=false'
    $testProps += '-p:NyxAutoDeploy=false'
  }

  if ($WarningsAsErrors) {
    $buildProps += '-p:TreatWarningsAsErrors=true'
  }

  dotnet build $Solution -c $Configuration @buildProps | Out-Host

  if ($RunTests) {
    dotnet test $Solution -c $Configuration @testProps | Out-Host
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

  $publishProps = @()
  if ($NoDeploy) {
    $publishProps += '-p:NyxAutoDeploy=false'
  }

  dotnet publish $projectPath -c $Configuration -o $OutputPath @publishProps | Out-Host
}

$repoRoot = Get-RepoRoot
$solution = Get-SolutionPath -RepoRoot $repoRoot

Push-Location $repoRoot
try {
  switch ($Task) {
    'build' {
      Invoke-Restore -RepoRoot $repoRoot -Solution $solution -Skip:$SkipRestore
      Invoke-BuildAndTest -Solution $solution -Configuration $Configuration -NoDeploy:$NoDeploy -WarningsAsErrors:$WarningsAsErrors
    }

    'lint' {
      Invoke-Format -Solution $solution -Fix:$Fix
      Invoke-MarkdownLint
      Invoke-BuildAndTest -Solution $solution -Configuration Debug -NoDeploy
    }

    'ci' {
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
      pwsh -File .\scripts\clean-working-tree.ps1
    }
  }
}
finally {
  Pop-Location
}
