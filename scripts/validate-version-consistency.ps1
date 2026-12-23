<#+
.SYNOPSIS
  Verifies that packaging metadata matches the canonical MSBuild versions.

.DESCRIPTION
  Directory.Build.props is the source of truth for the mod and SPT versions.
  build.json must repeat those values for the external packaging format, so this
  check fails fast when either copy drifts. Release builds can also validate the tag.
#>

[CmdletBinding()]
param(
  [string]$ExpectedTag
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
[xml]$buildProperties = Get-Content -Raw -Path (Join-Path $repoRoot 'Directory.Build.props')
$packageConfig = Get-Content -Raw -Path (Join-Path $repoRoot 'build.json') | ConvertFrom-Json
$webPackageJson = Get-Content -Raw -Path (Join-Path $repoRoot 'src\NyxRaidCompanion.Web\package.json') | ConvertFrom-Json
$webPackageLock = Get-Content -Raw -Path (Join-Path $repoRoot 'src\NyxRaidCompanion.Web\package-lock.json') | ConvertFrom-Json -AsHashtable
$noticesPath = Join-Path $repoRoot 'THIRD-PARTY-NOTICES.txt'
$noticesText = if (Test-Path -LiteralPath $noticesPath) { Get-Content -Raw -Path $noticesPath } else { '' }

$canonicalModVersion = [string]$buildProperties.Project.PropertyGroup.NyxModVersion
$canonicalSptVersion = [string]$buildProperties.Project.PropertyGroup.NyxSptVersion
$packagedModVersion = [string]$packageConfig.info.version
$packagedSptVersion = [string]$packageConfig.info.spt
$webModVersion = [string]$webPackageJson.version

$mismatches = @()
if ($PSBoundParameters.ContainsKey('ExpectedTag')) {
  $tagVersion = $ExpectedTag -creplace '\Arefs/tags/', '' -creplace '\Av', ''
  if (-not [string]::Equals($tagVersion, $canonicalModVersion, [StringComparison]::Ordinal)) {
    $mismatches += "Release tag '$ExpectedTag' does not match NyxModVersion '$canonicalModVersion'."
  }
}

if (-not [string]::Equals($packagedModVersion, $canonicalModVersion, [StringComparison]::Ordinal)) {
  $mismatches += "build.json info.version '$packagedModVersion' does not match NyxModVersion '$canonicalModVersion'."
}

if ($packagedSptVersion -ne $canonicalSptVersion) {
  $mismatches += "build.json info.spt '$packagedSptVersion' does not match NyxSptVersion '$canonicalSptVersion'."
}

if (-not [string]::Equals($webModVersion, $canonicalModVersion, [StringComparison]::Ordinal)) {
  $mismatches += "src/NyxRaidCompanion.Web/package.json version '$webModVersion' does not match NyxModVersion '$canonicalModVersion'."
}

if (-not [string]::Equals([string]$webPackageLock.version, $canonicalModVersion, [StringComparison]::Ordinal)) {
  $mismatches += "src/NyxRaidCompanion.Web/package-lock.json version '$($webPackageLock.version)' does not match NyxModVersion '$canonicalModVersion'."
}

if (-not $noticesText) {
  $mismatches += "Missing THIRD-PARTY-NOTICES.txt at $noticesPath."
}
else {
  $lockedPackages = $webPackageLock['packages']
  foreach ($pkgCheck in @(
      @{ PackageKey = 'node_modules/preact'; Display = 'Preact' },
      @{ PackageKey = 'node_modules/@dagrejs/dagre'; Display = '@dagrejs/dagre' },
      @{ PackageKey = 'node_modules/@dagrejs/graphlib'; Display = '@dagrejs/graphlib' }
    )) {
    $pkgEntry = $lockedPackages[$pkgCheck.PackageKey]
    if (-not $pkgEntry -or -not $pkgEntry['version']) {
      $mismatches += "package-lock.json is missing '$($pkgCheck.PackageKey)'."
      continue
    }

    $expectedVer = [string]$pkgEntry['version']
    if ($noticesText -notmatch ("{0}\s*\(version\s+{1}\b" -f [regex]::Escape($pkgCheck.Display), [regex]::Escape($expectedVer))) {
      $mismatches += "THIRD-PARTY-NOTICES.txt is missing '$($pkgCheck.Display) (version $expectedVer ...)' matching package-lock.json."
    }
  }
}

function Test-LockedRequest($name, $requested, $location) {
  if ($name -like 'SPTushonka.*') {
    $expected = $canonicalSptVersion
  }
  elseif ($name -in 'NyxRaidCompanion-Core', 'NyxRaidCompanion-Server') {
    $expected = $canonicalModVersion
  }
  else {
    return
  }

  if ($requested -cnotin $expected, "[$expected, )") {
    "$location requested $name '$requested', expected '$expected' or '[$expected, )'."
  }
}

$lockFiles = Get-ChildItem -LiteralPath $repoRoot -Recurse -File -Filter packages.lock.json |
  Where-Object { $_.FullName -notmatch '[\\/](bin|obj|node_modules)[\\/]' }
foreach ($file in $lockFiles) {
  $lock = Get-Content -Raw -LiteralPath $file.FullName | ConvertFrom-Json -AsHashtable
  foreach ($framework in $lock.dependencies.GetEnumerator()) {
    $location = "$($file.FullName) ($($framework.Key))"
    foreach ($package in $framework.Value.GetEnumerator()) {
      $name = $package.Key
      $entry = $package.Value
      if ($name -like 'SPTushonka.*' -and $entry['resolved'] -cne $canonicalSptVersion) {
        $mismatches += "$location resolved $name '$($entry['resolved'])', expected '$canonicalSptVersion'."
      }
      if ($entry.Contains('requested') -or $entry['type'] -eq 'Direct') {
        $mismatches += @(Test-LockedRequest $name $entry['requested'] $location)
      }
      # NuGet records project references and transitive requests under their parent.
      if ($entry['dependencies']) {
        foreach ($dependency in $entry['dependencies'].GetEnumerator()) {
          $mismatches += @(Test-LockedRequest $dependency.Key $dependency.Value "$location $name")
        }
      }
    }
  }
}

if ($mismatches.Count -gt 0) {
  $mismatches | ForEach-Object { Write-Host $_ -ForegroundColor Red }
  exit 1
}

Write-Host "Version metadata is consistent (mod $canonicalModVersion, SPT $canonicalSptVersion)." -ForegroundColor Green
