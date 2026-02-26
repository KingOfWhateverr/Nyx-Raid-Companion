<#+
.SYNOPSIS
  Canonical CI entrypoint.

.DESCRIPTION
  Runs the repository CI orchestration task.

.EXAMPLE
  pwsh -File .\scripts\ci.ps1
#>

[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

pwsh -File (Join-Path $PSScriptRoot 'tasks.ps1') -Task ci
