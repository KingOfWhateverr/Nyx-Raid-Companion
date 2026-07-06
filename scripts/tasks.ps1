<#+
.SYNOPSIS
  Runs the common repo tasks.

.DESCRIPTION
  Runs the usual local, CI, and release tasks from one script.

.NOTES
  Tasks
    build   : restore (optional via -SkipRestore), format (verify or fix via -Fix), markdown lint (verify or fix via -Fix), then build
    lint    : restore (optional via -SkipRestore), format (verify or fix via -Fix), markdown lint (verify or fix via -Fix), then build with deploy disabled
    ci      : restore, format (verify), markdown lint, build (Release, -NoDeploy, -WarningsAsErrors), then test
    release : restore (optional via -SkipRestore), format (verify), build, publish, then package the mod zip
    clean   : clean only (delegates to scripts/clean-working-tree.ps1)

.EXAMPLE
  pwsh -File .\scripts\tasks.ps1 -Task build

.EXAMPLE
  pwsh -File .\scripts\tasks.ps1 -Task lint -Fix

.EXAMPLE
  pwsh -File .\scripts\tasks.ps1 -Task release -Configuration Release -NoDeploy -WarningsAsErrors
#>

[CmdletBinding()]
param(
  [Parameter(Mandatory = $true, HelpMessage = 'Task to run.')]
  [ValidateSet('build', 'lint', 'ci', 'release', 'clean')]
  [string]$Task,

  [Parameter(HelpMessage = 'Build configuration. Defaults: lint=Debug; build, ci, and release=Release.')]
  [ValidateSet('Debug', 'Release')]
  [string]$Configuration,

  [Parameter(HelpMessage = 'Skip restore for build, lint, and release.')]
  [switch]$SkipRestore,
  [Parameter(HelpMessage = 'Turn off auto-deploy where supported.')]
  [switch]$NoDeploy,
  [Parameter(HelpMessage = 'Treat compiler warnings as errors.')]
  [switch]$WarningsAsErrors,
  [Parameter(HelpMessage = 'For build and lint only, apply format and Markdown fixes instead of checking for changes.')]
  [switch]$Fix,
  [Parameter(HelpMessage = 'Publish output directory for release.')]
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

function Get-EffectiveConfiguration {
  param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('build', 'lint', 'ci', 'release', 'clean')]
    [string]$TaskName,

    [string]$RequestedConfiguration
  )

  if (-not [string]::IsNullOrWhiteSpace($RequestedConfiguration)) {
    return $RequestedConfiguration
  }

  switch ($TaskName) {
    'lint' { return 'Debug' }
    'clean' { return 'Release' }
    default { return 'Release' }
  }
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

  Write-Warning 'No packages.lock.json files found. Restoring without --locked-mode.'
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
    throw 'npx was not found. Install Node.js, or make sure it is on PATH, to run Markdown linting.'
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

    $repoRoot = Split-Path -Parent $Solution
    $coreTestRunner = Join-Path $repoRoot 'tests/NyxsQuestTracker.Core.Tests/NyxsQuestTracker.Core.Tests.csproj'
    if (Test-Path $coreTestRunner) {
      $runCommandArgs = @('run', '--project', $coreTestRunner) + $configurationArgs + @('--no-build')
      Write-Step -TaskName $Task -CommandLine (Join-CommandParts -Parts (@('dotnet') + $runCommandArgs))
      dotnet @runCommandArgs | Out-Host
    }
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

    [ValidateSet('Debug', 'Release')]
    [string]$EffectiveConfiguration,

    [switch]$NoDeployRequested,
    [switch]$WarningsAsErrorsRequested,
    [switch]$FixRequested
  )

  switch ($TaskName) {
    'ci' {
      if ($FixRequested) {
        throw 'The ci task is verify-only. Remove -Fix and run it again.'
      }

      if ($EffectiveConfiguration -ne 'Release') {
        throw 'The ci task must run in Release configuration.'
      }
    }

    'release' {
      if ($FixRequested) {
        throw 'The release task is verify-only. Remove -Fix and run it again.'
      }
    }

    'clean' {
      if ($NoDeployRequested -or $WarningsAsErrorsRequested -or $FixRequested) {
        Write-Warning 'clean ignores -NoDeploy, -WarningsAsErrors, and -Fix.'
      }
    }
  }
}

$repoRoot = Get-RepoRoot
$solution = Get-SolutionPath -RepoRoot $repoRoot
$effectiveConfiguration = Get-EffectiveConfiguration -TaskName $Task -RequestedConfiguration $Configuration
Assert-TaskPolicy -TaskName $Task -EffectiveConfiguration $effectiveConfiguration -NoDeployRequested:$NoDeploy -WarningsAsErrorsRequested:$WarningsAsErrors -FixRequested:$Fix

Push-Location $repoRoot
try {
  switch ($Task) {
    'build' {
      Invoke-Restore -RepoRoot $repoRoot -Solution $solution -Skip:$SkipRestore
      Invoke-Format -Solution $solution -Fix:$Fix
      Invoke-MarkdownLint -Fix:$Fix
      Invoke-BuildAndTest -Solution $solution -Configuration $effectiveConfiguration -NoDeploy:$NoDeploy -WarningsAsErrors:$WarningsAsErrors
    }

    'lint' {
      Invoke-Restore -RepoRoot $repoRoot -Solution $solution -Skip:$SkipRestore
      Invoke-Format -Solution $solution -Fix:$Fix
      Invoke-MarkdownLint -Fix:$Fix
      Invoke-BuildAndTest -Solution $solution -Configuration $effectiveConfiguration -NoDeploy -WarningsAsErrors:$WarningsAsErrors
    }

    'ci' {
      Invoke-Restore -RepoRoot $repoRoot -Solution $solution
      Invoke-Format -Solution $solution
      Invoke-MarkdownLint
      Invoke-BuildAndTest -Solution $solution -Configuration $effectiveConfiguration -NoDeploy -WarningsAsErrors -RunTests
    }

    'release' {
      Invoke-Restore -RepoRoot $repoRoot -Solution $solution -Skip:$SkipRestore
      Invoke-Format -Solution $solution
      Invoke-BuildAndTest -Solution $solution -Configuration $effectiveConfiguration -NoDeploy:$NoDeploy -WarningsAsErrors:$WarningsAsErrors
      Invoke-PublishServer -RepoRoot $repoRoot -Configuration $effectiveConfiguration -NoDeploy:$NoDeploy -OutputPath $PublishOutput
      Write-Step -TaskName $Task -CommandLine "pwsh -File .\scripts\package-mod.ps1 -Configuration $effectiveConfiguration"
      pwsh -File .\scripts\package-mod.ps1 -Configuration $effectiveConfiguration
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
