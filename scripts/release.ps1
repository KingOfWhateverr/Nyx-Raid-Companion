<#+
.SYNOPSIS
  Builds the release package.

.DESCRIPTION
  Runs the shared release task from tasks.ps1.

.EXAMPLE
  pwsh -File .\scripts\release.ps1 -Configuration Release -NoDeploy -WarningsAsErrors
#>

[CmdletBinding()]
param(
  [ValidateSet('Debug', 'Release')]
  [string]$Configuration = 'Release',

  [switch]$SkipRestore,
  [switch]$NoDeploy,
  [switch]$WarningsAsErrors,
  [string]$PublishOutput = 'publish'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$tasksScript = Join-Path $PSScriptRoot 'tasks.ps1'
pwsh -File $tasksScript -Task release -Configuration $Configuration -SkipRestore:$SkipRestore -NoDeploy:$NoDeploy -WarningsAsErrors:$WarningsAsErrors -PublishOutput $PublishOutput
