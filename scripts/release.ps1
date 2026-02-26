<#+
.SYNOPSIS
  Canonical release verification/build entrypoint.

.DESCRIPTION
  Runs restore, format verification, build, and publish for release workflows.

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
