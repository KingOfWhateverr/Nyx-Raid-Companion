param(
  [ValidateSet('Debug','Release')]
  [string]$Configuration = 'Release',

  # Staging directory relative to repo root.
  [string]$ArtifactsSubdir = 'artifacts\\m0',

  # Target framework folder under bin/<Configuration>/
  [string]$TargetFramework = 'net9.0',

  # If set, skips `dotnet clean`.
  [switch]$SkipClean,

  # Include PDB symbols in staged artifacts.
  [bool]$IncludePdb = $true
)

$ErrorActionPreference = 'Stop'

$RepoRoot = Split-Path -Parent $PSScriptRoot
$Solution = Join-Path $RepoRoot 'Nyxs-Quest-Tracker.sln'

Write-Host "Repo: $RepoRoot"
Write-Host "Building solution: $Solution"
Write-Host "Configuration: $Configuration"
Write-Host "TargetFramework: $TargetFramework"

if (-not $SkipClean) {
  dotnet clean $Solution -c $Configuration | Out-Host
}

dotnet build $Solution -c $Configuration | Out-Host

$Artifacts = Join-Path $RepoRoot $ArtifactsSubdir
New-Item -ItemType Directory -Force -Path $Artifacts | Out-Null

function Stage-File {
  param(
    [Parameter(Mandatory = $true)][string]$Path,
    [Parameter(Mandatory = $true)][string]$DestinationDir
  )

  if (Test-Path $Path) {
    Copy-Item -Force $Path $DestinationDir
    return
  }

  throw "Expected build output not found: $Path"
}

$ServerOut = Join-Path $RepoRoot ("src\\NyxsQuestTracker.Server\\bin\\$Configuration\\$TargetFramework")
$CoreOut   = Join-Path $RepoRoot ("src\\NyxsQuestTracker.Core\\bin\\$Configuration\\$TargetFramework")

$serverDll = Join-Path $ServerOut 'NyxsQuestTracker-Server.dll'
$coreDll   = Join-Path $CoreOut   'NyxsQuestTracker-Core.dll'

Stage-File -Path $serverDll -DestinationDir $Artifacts
Stage-File -Path $coreDll   -DestinationDir $Artifacts

if ($IncludePdb) {
  $serverPdb = Join-Path $ServerOut 'NyxsQuestTracker-Server.pdb'
  $corePdb   = Join-Path $CoreOut   'NyxsQuestTracker-Core.pdb'

  if (Test-Path $serverPdb) { Copy-Item -Force $serverPdb $Artifacts }
  if (Test-Path $corePdb)   { Copy-Item -Force $corePdb   $Artifacts }
}

Write-Host ''
Write-Host 'Build complete.'
Write-Host "Artifacts staged at: $Artifacts"
Write-Host 'Manual deploy: copy the needed files from artifacts into your SPT user\mods\<YourModFolder>\'
