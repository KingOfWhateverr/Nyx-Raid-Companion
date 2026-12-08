<#+
.SYNOPSIS
  Audits an SPT server database against Nyx's Quest Tracker flat map overrides and event catalog.

.DESCRIPTION
  Runs the dev-only NyxsQuestTracker.DataAudit tool against an SPT database directory (or SPT root)
  to harvest location DB signals (extracts, bosses, loose-loot quest items), apply quest-map-overrides.json,
  and emit a compatibility report covering unknown conditions, unknown rewards, unresolved zones,
  and unclassified event candidates.

.EXAMPLE
  pwsh -File .\scripts\audit-quest-data.ps1 -SptDatabasePath "C:\SPT-Dev" -ReportOut ".\tmp\spt-audit"
#>

[CmdletBinding()]
param(
  [Parameter(Mandatory = $true, HelpMessage = 'Path to SPT database directory or SPT install root.')]
  [string]$SptDatabasePath,

  [string]$OverridesPath = 'src/NyxsQuestTracker.Server/Assets/quest-map-overrides.json',
  [string]$EventsPath = 'src/NyxsQuestTracker.Server/Assets/event-quests.master.json',
  [string]$ReportOut = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$toolProject = Join-Path $repoRoot 'tools/NyxsQuestTracker.DataAudit/NyxsQuestTracker.DataAudit.csproj'

if (-not (Test-Path $toolProject)) {
  throw "DataAudit project not found at: $toolProject"
}

$toolArgs = @(
  '--spt-db', $SptDatabasePath,
  '--overrides', $OverridesPath,
  '--events', $EventsPath
)

if (-not [string]::IsNullOrWhiteSpace($ReportOut)) {
  $toolArgs += @('--report-out', $ReportOut)
}

Push-Location $repoRoot
try {
  dotnet run --project $toolProject -c Release -- @toolArgs | Out-Host
  if ($LASTEXITCODE -ne 0) {
    throw "NyxsQuestTracker.DataAudit exited with code $LASTEXITCODE."
  }
}
finally {
  Pop-Location
}
