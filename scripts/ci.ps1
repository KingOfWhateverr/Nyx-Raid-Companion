<#+
.SYNOPSIS
  Runs the same checks used in CI.

.DESCRIPTION
  Calls the shared ci task in tasks.ps1.

.EXAMPLE
  pwsh -File .\scripts\ci.ps1
#>

[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

pwsh -File (Join-Path $PSScriptRoot 'tasks.ps1') -Task ci
exit $LASTEXITCODE
