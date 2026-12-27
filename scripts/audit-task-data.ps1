<#+
.SYNOPSIS
  Audits an SPT server database against Nyx Raid Companion flat map overrides and event catalog.

.DESCRIPTION
  Runs the dev-only NyxRaidCompanion.DataAudit tool against an SPT database directory (or SPT root)
  to harvest location DB signals (extracts, bosses, loose-loot task items), apply task-map-overrides.json,
  and emit a compatibility report covering unknown conditions, unknown rewards, unresolved zones,
  storyline and catalog integrity, playable map banners, and unclassified event candidates.

.EXAMPLE
  pwsh -File .\scripts\audit-task-data.ps1 -SptDatabasePath "C:\SPT-Dev" -ReportOut ".\tmp\spt-audit"
#>

[CmdletBinding()]
param(
  [Parameter(Mandatory = $true, HelpMessage = 'Path to SPT database directory or SPT install root.')]
  [string]$SptDatabasePath,

  [string]$OverridesPath = 'src/NyxRaidCompanion.Server/Assets/task-map-overrides.json',
  [string]$EventsPath = 'src/NyxRaidCompanion.Server/Assets/event-tasks.master.json',
  [string]$ReportOut = '',
  [string]$AssetsPath = 'src/NyxRaidCompanion.Server/Assets'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$toolProject = Join-Path $repoRoot 'tools/NyxRaidCompanion.DataAudit/NyxRaidCompanion.DataAudit.csproj'

if (-not (Test-Path $toolProject)) {
  throw "DataAudit project not found at: $toolProject"
}

$toolArgs = @(
  '--spt-db', $SptDatabasePath,
  '--overrides', $OverridesPath,
  '--assets', $AssetsPath,
  '--events', $EventsPath
)

if (-not [string]::IsNullOrWhiteSpace($ReportOut)) {
  $toolArgs += @('--report-out', $ReportOut)
}

Push-Location $repoRoot
try {
  dotnet run --project $toolProject -c Release -- @toolArgs | Out-Host
  if ($LASTEXITCODE -ne 0) {
    throw "NyxRaidCompanion.DataAudit exited with code $LASTEXITCODE."
  }
}
finally {
  Pop-Location
}
