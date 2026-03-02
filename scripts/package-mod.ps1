<#+
.SYNOPSIS
  Creates a mod patch zip with SPT root-relative folder structure.

.DESCRIPTION
  Builds a deterministic package layout under a temporary staging directory and zips
  it into dist/<name>-<version>.zip. The resulting archive can be extracted directly
  into the SPT root directory.

.EXAMPLE
  pwsh -File .\scripts\package-mod.ps1 -Configuration Release
#>

[CmdletBinding()]
param(
  [ValidateSet('Debug', 'Release')]
  [string]$Configuration = 'Release'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-RepoRoot {
  return (Split-Path -Parent $PSScriptRoot)
}

function Ensure-CleanDir {
  param(
    [Parameter(Mandatory = $true)]
    [string]$Path
  )

  if (Test-Path $Path) {
    Remove-Item -Path $Path -Recurse -Force
  }

  New-Item -ItemType Directory -Path $Path -Force | Out-Null
}

$repoRoot = Get-RepoRoot
$configPath = Join-Path $repoRoot 'build.json'
if (-not (Test-Path $configPath)) {
  throw "Package config not found at: $configPath"
}

$rawConfig = Get-Content -Raw -Path $configPath | ConvertFrom-Json

$tmpDir = Join-Path $repoRoot 'tmp'
$distDir = Join-Path $repoRoot 'dist'

Ensure-CleanDir -Path $tmpDir
New-Item -ItemType Directory -Path $distDir -Force | Out-Null

foreach ($fileSpec in $rawConfig.files.PSObject.Properties) {
  $sourcePathRaw = [string]$fileSpec.Name
  $destKey = [string]$fileSpec.Value
  $destRoot = [string]$rawConfig.dest.$destKey

  if ([string]::IsNullOrWhiteSpace($destRoot)) {
    throw "Unknown dest key '$destKey' for source '$sourcePathRaw'."
  }

  $sourcePathRaw = $sourcePathRaw -replace '/bin/Release/', "/bin/$Configuration/"
  $sourcePath = Join-Path $repoRoot $sourcePathRaw

  if (-not (Test-Path $sourcePath)) {
    throw "Configured source path not found: $sourcePath"
  }

  $destPath = Join-Path (Join-Path $tmpDir $destRoot) (Split-Path -Leaf $sourcePath)
  New-Item -ItemType Directory -Path (Split-Path -Parent $destPath) -Force | Out-Null
  Copy-Item -Path $sourcePath -Destination $destPath -Recurse -Force
}

$archiveName = '{0}-{1}.zip' -f [string]$rawConfig.info.name, [string]$rawConfig.info.version
$archivePath = Join-Path $distDir $archiveName
if (Test-Path $archivePath) {
  Remove-Item -Path $archivePath -Force
}

Compress-Archive -Path (Join-Path $tmpDir '*') -DestinationPath $archivePath -CompressionLevel Optimal
Write-Host "Wrote: $archivePath" -ForegroundColor Green

