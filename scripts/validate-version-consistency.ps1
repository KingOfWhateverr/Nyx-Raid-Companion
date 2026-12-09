<#+
.SYNOPSIS
  Verifies that packaging metadata matches the canonical MSBuild versions.

.DESCRIPTION
  Directory.Build.props is the source of truth for the mod and SPT versions.
  build.json must repeat those values for the external packaging format, so this
  check fails fast when either copy drifts.
#>

[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
[xml]$buildProperties = Get-Content -Raw -Path (Join-Path $repoRoot 'Directory.Build.props')
$packageConfig = Get-Content -Raw -Path (Join-Path $repoRoot 'build.json') | ConvertFrom-Json
$webPackageJson = Get-Content -Raw -Path (Join-Path $repoRoot 'src\NyxsQuestTracker.Web\package.json') | ConvertFrom-Json

$canonicalModVersion = [string]$buildProperties.Project.PropertyGroup.NyxModVersion
$canonicalSptVersion = [string]$buildProperties.Project.PropertyGroup.NyxSptVersion
$packagedModVersion = [string]$packageConfig.info.version
$packagedSptVersion = [string]$packageConfig.info.spt
$webModVersion = [string]$webPackageJson.version

$mismatches = @()
if ($packagedModVersion -ne $canonicalModVersion) {
  $mismatches += "build.json info.version '$packagedModVersion' does not match NyxModVersion '$canonicalModVersion'."
}

if ($packagedSptVersion -ne $canonicalSptVersion) {
  $mismatches += "build.json info.spt '$packagedSptVersion' does not match NyxSptVersion '$canonicalSptVersion'."
}

if ($webModVersion -ne $canonicalModVersion) {
  $mismatches += "src/NyxsQuestTracker.Web/package.json version '$webModVersion' does not match NyxModVersion '$canonicalModVersion'."
}

if ($mismatches.Count -gt 0) {
  $mismatches | ForEach-Object { Write-Host $_ -ForegroundColor Red }
  exit 1
}

Write-Host "Version metadata is consistent (mod $canonicalModVersion, SPT $canonicalSptVersion)." -ForegroundColor Green
