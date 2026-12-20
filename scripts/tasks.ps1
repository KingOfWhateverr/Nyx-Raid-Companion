<#+
.SYNOPSIS
  Runs the common repo tasks.

.DESCRIPTION
  Runs the usual local, CI, and release tasks from one script.

.NOTES
  Tasks
    build   : restore, format, Markdown lint, Web SPA lint/format, typecheck and build, then build
    lint    : restore, format, PowerShell lint, i18n consistency, Markdown lint, Web SPA lint/format, typecheck and build, then build with deploy disabled
    ci      : restore, format, PowerShell lint, i18n consistency, Markdown lint, Web SPA lint, typecheck, test, and build, Release build, then test
    release : restore, format, PowerShell lint, i18n consistency, Markdown lint, Web SPA lint, typecheck, test, and build, build, test, publish, then package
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

  [Parameter(HelpMessage = 'Skip .NET restore for build, lint, CI, and release.')]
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
$env:MSBUILDDISABLENODEREUSE = '1'

$MarkdownLintPackage = 'markdownlint-cli2@0.18.1'

function Assert-NativeCommandSucceeded {
  param(
    [Parameter(Mandatory = $true)]
    [string]$CommandName,

    [Parameter(Mandatory = $true)]
    [int]$ExitCode
  )

  if ($ExitCode -ne 0) {
    throw "$CommandName failed with exit code $ExitCode."
  }
}

function Write-Step {
  param(
    [Parameter(Mandatory = $true)]
    [string]$TaskName,

    [Parameter(Mandatory = $true)]
    [string]$CommandLine
  )

  Write-Host "[task:$TaskName] $CommandLine" -ForegroundColor Cyan
}

function Join-CommandPartList {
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

  $solution = Join-Path $RepoRoot 'NyxRaidCompanion.sln'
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

function Get-DotNetConfigurationArgList {
  param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
  )

  return @('-c', $Configuration)
}

function Get-DotNetPropertyArgList {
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
    Write-Step -TaskName $Task -CommandLine (Join-CommandPartList -Parts @('dotnet', 'restore', $Solution, '--locked-mode'))
    dotnet restore $Solution --locked-mode | Out-Host
    Assert-NativeCommandSucceeded -CommandName 'dotnet restore' -ExitCode $LASTEXITCODE
    return
  }

  Write-Warning 'No packages.lock.json files found. Restoring without --locked-mode.'
  Write-Step -TaskName $Task -CommandLine (Join-CommandPartList -Parts @('dotnet', 'restore', $Solution))
  dotnet restore $Solution | Out-Host
  Assert-NativeCommandSucceeded -CommandName 'dotnet restore' -ExitCode $LASTEXITCODE
}

function Invoke-Format {
  param(
    [Parameter(Mandatory = $true)]
    [string]$Solution,

    [switch]$Fix
  )

  if ($Fix) {
    Write-Step -TaskName $Task -CommandLine (Join-CommandPartList -Parts @('dotnet', 'format', $Solution, '--no-restore'))
    dotnet format $Solution --no-restore | Out-Host
    Assert-NativeCommandSucceeded -CommandName 'dotnet format' -ExitCode $LASTEXITCODE
    return
  }

  Write-Step -TaskName $Task -CommandLine (Join-CommandPartList -Parts @('dotnet', 'format', $Solution, '--verify-no-changes', '--no-restore'))
  dotnet format $Solution --verify-no-changes --no-restore | Out-Host
  Assert-NativeCommandSucceeded -CommandName 'dotnet format' -ExitCode $LASTEXITCODE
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
    Write-Step -TaskName $Task -CommandLine ('npx --yes {0} --fix "**/*.md"' -f $MarkdownLintPackage)
    npx --yes $MarkdownLintPackage --fix "**/*.md" | Out-Host
    Assert-NativeCommandSucceeded -CommandName 'markdownlint-cli2' -ExitCode $LASTEXITCODE
    return
  }

  Write-Step -TaskName $Task -CommandLine ('npx --yes {0} "**/*.md"' -f $MarkdownLintPackage)
  npx --yes $MarkdownLintPackage "**/*.md" | Out-Host
  Assert-NativeCommandSucceeded -CommandName 'markdownlint-cli2' -ExitCode $LASTEXITCODE
}

function Invoke-PowerShellLint {
  param(
    [Parameter(Mandatory = $true)]
    [string]$RepoRoot
  )

  $scriptsRoot = Join-Path $RepoRoot 'scripts'
  $psFiles = @(Get-ChildItem -Path $scriptsRoot -Recurse -Filter '*.ps1' -File | Sort-Object FullName)
  Write-Step -TaskName $Task -CommandLine ("PowerShell syntax check ({0} files)" -f $psFiles.Count)

  foreach ($file in $psFiles) {
    $tokens = $null
    $parseErrors = $null
    $null = [System.Management.Automation.Language.Parser]::ParseFile($file.FullName, [ref]$tokens, [ref]$parseErrors)
    if ($parseErrors -and $parseErrors.Count -gt 0) {
      $details = ($parseErrors | ForEach-Object {
          "$($file.FullName):$($_.Extent.StartLineNumber):$($_.Extent.StartColumnNumber): $($_.Message)"
        }) -join [Environment]::NewLine
      throw "PowerShell parse errors found:`n$details"
    }
  }

  if (Get-Module -ListAvailable -Name PSScriptAnalyzer) {
    Write-Step -TaskName $Task -CommandLine 'Invoke-ScriptAnalyzer -Path scripts -Recurse -Severity Error,Warning -ExcludeRule PSAvoidUsingWriteHost'
    $findings = @(Invoke-ScriptAnalyzer -Path $scriptsRoot -Recurse -Severity Error,Warning -ExcludeRule @('PSAvoidUsingWriteHost'))
    if ($findings.Count -gt 0) {
      $findings | Format-Table -AutoSize | Out-Host
      throw ("PSScriptAnalyzer reported {0} finding(s)." -f $findings.Count)
    }
  }
}

function Invoke-WebBuildAndTest {
  param(
    [Parameter(Mandatory = $true)]
    [string]$RepoRoot,

    [switch]$RunTests,
    [switch]$Fix
  )

  $npm = Get-Command npm -ErrorAction SilentlyContinue
  if (-not $npm) {
    throw 'npm was not found. Install Node.js, or make sure it is on PATH, to build the Web SPA.'
  }

  $webRoot = Join-Path $RepoRoot 'src/NyxRaidCompanion.Web'
  if (-not (Test-Path -LiteralPath $webRoot)) {
    throw "Web SPA directory not found at: $webRoot"
  }

  Push-Location $webRoot
  try {
    if (-not (Test-Path -LiteralPath (Join-Path $webRoot 'node_modules'))) {
      Write-Step -TaskName $Task -CommandLine 'npm ci --no-audit --no-fund'
      npm ci --no-audit --no-fund | Out-Host
      Assert-NativeCommandSucceeded -CommandName 'npm ci' -ExitCode $LASTEXITCODE
    }

    if ($Fix) {
      Write-Step -TaskName $Task -CommandLine 'npm run format'
      npm run format | Out-Host
      Assert-NativeCommandSucceeded -CommandName 'npm run format' -ExitCode $LASTEXITCODE
    }
    else {
      Write-Step -TaskName $Task -CommandLine 'npm run lint'
      npm run lint | Out-Host
      Assert-NativeCommandSucceeded -CommandName 'npm run lint' -ExitCode $LASTEXITCODE
    }

    Write-Step -TaskName $Task -CommandLine 'npm run typecheck'
    npm run typecheck | Out-Host
    Assert-NativeCommandSucceeded -CommandName 'npm run typecheck' -ExitCode $LASTEXITCODE

    if ($RunTests) {
      Write-Step -TaskName $Task -CommandLine 'npm test'
      npm test | Out-Host
      Assert-NativeCommandSucceeded -CommandName 'npm test' -ExitCode $LASTEXITCODE
    }

    Write-Step -TaskName $Task -CommandLine 'npm run build'
    npm run build | Out-Host
    Assert-NativeCommandSucceeded -CommandName 'npm run build' -ExitCode $LASTEXITCODE
  }
  finally {
    Pop-Location
  }
}

function Invoke-VersionConsistencyValidation {
  $validationScript = Join-Path $PSScriptRoot 'validate-version-consistency.ps1'
  Write-Step -TaskName $Task -CommandLine "pwsh -NoProfile -File $validationScript"
  pwsh -NoProfile -File $validationScript | Out-Host
  Assert-NativeCommandSucceeded -CommandName 'version consistency validation' -ExitCode $LASTEXITCODE
}

function Invoke-I18nConsistencyValidation {
  $i18nScript = Join-Path $PSScriptRoot 'check-i18n-consistency.ps1'
  Write-Step -TaskName $Task -CommandLine "pwsh -NoProfile -File $i18nScript"
  pwsh -NoProfile -File $i18nScript | Out-Host
  Assert-NativeCommandSucceeded -CommandName 'i18n consistency validation' -ExitCode $LASTEXITCODE
}

function Invoke-BuildAndTest {
  param(
    [Parameter(Mandatory = $true)]
    [string]$Solution,

    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [switch]$NoDeploy,
    [switch]$WarningsAsErrors,
    [switch]$RunTests,
    [switch]$NoRestore
  )

  $configurationArgs = @(Get-DotNetConfigurationArgList -Configuration $Configuration)
  $buildProps = @(Get-DotNetPropertyArgList -NoDeploy:$NoDeploy -WarningsAsErrors:$WarningsAsErrors)
  $testProps = @(Get-DotNetPropertyArgList -NoDeploy:$NoDeploy)

  $buildCommandArgs = @('build', $Solution) + $configurationArgs + $buildProps
  if ($NoRestore) {
    $buildCommandArgs += '--no-restore'
  }
  Write-Step -TaskName $Task -CommandLine (Join-CommandPartList -Parts (@('dotnet') + $buildCommandArgs))
  dotnet @buildCommandArgs | Out-Host
  Assert-NativeCommandSucceeded -CommandName 'dotnet build' -ExitCode $LASTEXITCODE

  if ($RunTests) {
    $testCommandArgs = @('test', $Solution) + $configurationArgs + @('--no-build', '--no-restore') + $testProps
    Write-Step -TaskName $Task -CommandLine (Join-CommandPartList -Parts (@('dotnet') + $testCommandArgs))
    dotnet @testCommandArgs | Out-Host
    Assert-NativeCommandSucceeded -CommandName 'dotnet test' -ExitCode $LASTEXITCODE
  }
}

function Invoke-PublishServer {
  param(
    [Parameter(Mandatory = $true)]
    [string]$RepoRoot,

    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [switch]$NoDeploy,
    [switch]$NoRestore,
    [string]$OutputPath = 'publish'
  )

  $projectPath = Join-Path $RepoRoot 'src/NyxRaidCompanion.Server/NyxRaidCompanion.Server.csproj'
  if (-not (Test-Path $projectPath)) {
    throw "Server project not found at: $projectPath"
  }

  $configurationArgs = @(Get-DotNetConfigurationArgList -Configuration $Configuration)
  $publishProps = @(Get-DotNetPropertyArgList -NoDeploy:$NoDeploy)

  $publishCommandArgs = @('publish', $projectPath) + $configurationArgs + @('-o', $OutputPath) + $publishProps
  if ($NoRestore) {
    $publishCommandArgs += '--no-restore'
  }
  Write-Step -TaskName $Task -CommandLine (Join-CommandPartList -Parts (@('dotnet') + $publishCommandArgs))
  dotnet @publishCommandArgs | Out-Host
  Assert-NativeCommandSucceeded -CommandName 'dotnet publish' -ExitCode $LASTEXITCODE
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
  if ($Task -ne 'clean') {
    Invoke-VersionConsistencyValidation
  }

  switch ($Task) {
    'build' {
      Invoke-Restore -RepoRoot $repoRoot -Solution $solution -Skip:$SkipRestore
      Invoke-Format -Solution $solution -Fix:$Fix
      Invoke-MarkdownLint -Fix:$Fix
      Invoke-WebBuildAndTest -RepoRoot $repoRoot -Fix:$Fix
      Invoke-BuildAndTest -Solution $solution -Configuration $effectiveConfiguration -NoDeploy:$NoDeploy -WarningsAsErrors:$WarningsAsErrors -NoRestore
    }

    'lint' {
      Invoke-Restore -RepoRoot $repoRoot -Solution $solution -Skip:$SkipRestore
      Invoke-Format -Solution $solution -Fix:$Fix
      Invoke-PowerShellLint -RepoRoot $repoRoot
      Invoke-I18nConsistencyValidation
      Invoke-MarkdownLint -Fix:$Fix
      Invoke-WebBuildAndTest -RepoRoot $repoRoot -Fix:$Fix
      Invoke-BuildAndTest -Solution $solution -Configuration $effectiveConfiguration -NoDeploy -WarningsAsErrors:$WarningsAsErrors -NoRestore
    }

    'ci' {
      Invoke-Restore -RepoRoot $repoRoot -Solution $solution -Skip:$SkipRestore
      Invoke-Format -Solution $solution
      Invoke-PowerShellLint -RepoRoot $repoRoot
      Invoke-I18nConsistencyValidation
      Invoke-MarkdownLint
      Invoke-WebBuildAndTest -RepoRoot $repoRoot -RunTests
      Invoke-BuildAndTest -Solution $solution -Configuration $effectiveConfiguration -NoDeploy -WarningsAsErrors -RunTests -NoRestore
    }

    'release' {
      Invoke-Restore -RepoRoot $repoRoot -Solution $solution -Skip:$SkipRestore
      Invoke-Format -Solution $solution
      Invoke-PowerShellLint -RepoRoot $repoRoot
      Invoke-I18nConsistencyValidation
      Invoke-MarkdownLint
      Invoke-WebBuildAndTest -RepoRoot $repoRoot -RunTests
      Invoke-BuildAndTest -Solution $solution -Configuration $effectiveConfiguration -NoDeploy:$NoDeploy -WarningsAsErrors:$WarningsAsErrors -RunTests -NoRestore
      Invoke-PublishServer -RepoRoot $repoRoot -Configuration $effectiveConfiguration -NoDeploy:$NoDeploy -NoRestore -OutputPath $PublishOutput
      Write-Step -TaskName $Task -CommandLine "pwsh -File .\scripts\package-mod.ps1 -Configuration $effectiveConfiguration"
      pwsh -File .\scripts\package-mod.ps1 -Configuration $effectiveConfiguration
      Assert-NativeCommandSucceeded -CommandName 'package-mod.ps1' -ExitCode $LASTEXITCODE
    }

    'clean' {
      Write-Step -TaskName $Task -CommandLine 'pwsh -File .\scripts\clean-working-tree.ps1'
      pwsh -File .\scripts\clean-working-tree.ps1
      Assert-NativeCommandSucceeded -CommandName 'clean-working-tree.ps1' -ExitCode $LASTEXITCODE
    }
  }
}
finally {
  Pop-Location
}
