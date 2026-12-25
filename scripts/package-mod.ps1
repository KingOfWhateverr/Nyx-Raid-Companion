<#+
.SYNOPSIS
  Creates the mod zip.

.DESCRIPTION
  Stages the files in a temporary folder, writes dist/<name>-<version>.zip,
  validates required/forbidden zip entries, and writes a companion .sha256 file.
  You can extract the archive straight into the SPT root.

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

Add-Type -AssemblyName System.IO.Compression.FileSystem

function Get-RepoRoot {
  return (Split-Path -Parent $PSScriptRoot)
}

function Assert-ArchiveContentsValid {
  param(
    [Parameter(Mandatory = $true)]
    [string]$ArchivePath,

    [Parameter(Mandatory = $true)]
    [string]$ServerDestRoot
  )

  $normalizedPrefix = $ServerDestRoot.Replace('\', '/').TrimEnd('/') + '/'
  $requiredRelativeEntries = @(
    'NyxRaidCompanion-Server.dll',
    'NyxRaidCompanion-Core.dll',
    'Assets/event-tasks.master.json',
    'Assets/task-keys.json',
    'Assets/storyline-advisories.json',
    'Assets/task-map-overrides.json',
    'LICENSE',
    'THIRD-PARTY-NOTICES.txt',
    'README.md'
  )

  $fileEntries = [System.Collections.Generic.List[string]]::new()
  $zip = [System.IO.Compression.ZipFile]::OpenRead($ArchivePath)
  try {
    foreach ($entry in $zip.Entries) {
      $entryPath = $entry.FullName.Replace('\', '/')
      if ($entryPath.EndsWith('/') -or [string]::IsNullOrEmpty($entry.Name)) {
        continue
      }

      $fileEntries.Add($entryPath)
      if ($entryPath -like '*.dll') {
        $ms = [System.IO.MemoryStream]::new()
        try {
          $entryStream = $entry.Open()
          try {
            $entryStream.CopyTo($ms)
          }
          finally {
            $entryStream.Dispose()
          }
          $bytes = $ms.ToArray()
          $pathLeakPattern = '[A-Za-z]:\\Users\\|/Users/|/home/'
          $latin1Text = [System.Text.Encoding]::Latin1.GetString($bytes)
          $utf16Text = [System.Text.Encoding]::Unicode.GetString($bytes)
          if ($latin1Text -match $pathLeakPattern -or $utf16Text -match $pathLeakPattern) {
            throw "Packaged DLL '$entryPath' contains a local user path. Rebuild with Release path mapping."
          }
          Write-Verbose "Checked '$entryPath' for local user paths (Latin1 + UTF-16LE)."
        }
        finally {
          $ms.Dispose()
        }
      }
    }
  }
  finally {
    $zip.Dispose()
  }

  $forbiddenEntries = @($fileEntries | Where-Object { $_ -match '\.(js|ts|tsx|jsx|css|map|pdb)$' })
  if ($forbiddenEntries.Count -gt 0) {
    $details = $forbiddenEntries -join [Environment]::NewLine
    throw "Packaged zip contains forbidden file(s):`n$details"
  }

  $missingEntries = @()
  foreach ($required in $requiredRelativeEntries) {
    $expected = "$normalizedPrefix$required"
    $found = $fileEntries | Where-Object { $_.Equals($expected, [System.StringComparison]::OrdinalIgnoreCase) }
    if (-not $found) {
      $missingEntries += $expected
    }
  }

  if ($missingEntries.Count -gt 0) {
    $details = $missingEntries -join [Environment]::NewLine
    throw "Packaged zip is missing required file(s):`n$details"
  }
}

$repoRoot = Get-RepoRoot
$configPath = Join-Path $repoRoot 'build.json'
if (-not (Test-Path -LiteralPath $configPath)) {
  throw "Package config not found at: $configPath"
}

$rawConfig = Get-Content -Raw -Path $configPath | ConvertFrom-Json

$tmpDir = Join-Path $repoRoot 'tmp'
$stagingDir = Join-Path $tmpDir ('package-mod-{0:N}' -f [guid]::NewGuid())
$distDir = Join-Path $repoRoot 'dist'

New-Item -ItemType Directory -Path $tmpDir, $distDir -Force | Out-Null
if ([IO.File]::GetAttributes($tmpDir) -band [IO.FileAttributes]::ReparsePoint) {
  throw "Packaging temp directory is a reparse point: $tmpDir"
}

try {
  New-Item -ItemType Directory -Path $stagingDir | Out-Null
  foreach ($fileSpec in $rawConfig.files.PSObject.Properties) {
    $sourcePathRaw = [string]$fileSpec.Name
    $destKey = [string]$fileSpec.Value
    $destRoot = [string]$rawConfig.dest.$destKey

    if ([string]::IsNullOrWhiteSpace($destRoot)) {
      throw "Unknown dest key '$destKey' for source '$sourcePathRaw'."
    }

    $sourcePathRaw = $sourcePathRaw -replace '/bin/Release/', "/bin/$Configuration/"
    $sourcePath = Join-Path $repoRoot $sourcePathRaw

    if (-not (Test-Path -LiteralPath $sourcePath)) {
      throw "Configured source path not found: $sourcePath"
    }

    $destPath = Join-Path (Join-Path $stagingDir $destRoot) (Split-Path -Leaf $sourcePath)
    New-Item -ItemType Directory -Path (Split-Path -Parent $destPath) -Force | Out-Null
    Copy-Item -Path $sourcePath -Destination $destPath -Recurse -Force
  }

  $archiveName = '{0}-{1}.zip' -f [string]$rawConfig.info.name, [string]$rawConfig.info.version
  $archivePath = Join-Path $distDir $archiveName
  if (Test-Path -LiteralPath $archivePath) {
    Remove-Item -LiteralPath $archivePath -Force
  }

  Compress-Archive -Path (Join-Path $stagingDir '*') -DestinationPath $archivePath -CompressionLevel Optimal
  try {
    Assert-ArchiveContentsValid -ArchivePath $archivePath -ServerDestRoot ([string]$rawConfig.dest.server)
  }
  catch {
    Remove-Item -LiteralPath $archivePath -Force
    throw
  }

  $hash = (Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash.ToLowerInvariant()
  $checksumPath = "$archivePath.sha256"
  $checksumLine = "$hash  $archiveName`n"
  [System.IO.File]::WriteAllText($checksumPath, $checksumLine, [System.Text.UTF8Encoding]::new($false))

  Write-Host "Created mod zip: $archivePath" -ForegroundColor Green
  Write-Host "Created checksum: $checksumPath ($hash)" -ForegroundColor Green
}
finally {
  $stagingPath = [IO.Path]::GetFullPath($stagingDir)
  if ([IO.Path]::GetDirectoryName($stagingPath) -ceq [IO.Path]::GetFullPath($tmpDir) -and
    (Test-Path -LiteralPath $stagingPath) -and
    -not ([IO.File]::GetAttributes($tmpDir) -band [IO.FileAttributes]::ReparsePoint) -and
    -not ([IO.File]::GetAttributes($stagingPath) -band [IO.FileAttributes]::ReparsePoint)) {
    Remove-Item -LiteralPath $stagingPath -Recurse -Force -ErrorAction SilentlyContinue
  }
}
