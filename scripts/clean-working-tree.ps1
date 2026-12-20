<#+
.SYNOPSIS
  Removes local build outputs and IDE caches from the working tree.

.DESCRIPTION
  This repository is intended to be public. Certain build outputs (bin/obj), IDE caches
  (.vs/), and transient packaging artifacts often contain absolute local paths (e.g.
  C:\Users\<name>\...) and should never be committed.

  JS dependency folders (node_modules/) are transient and can be safely removed.

  Run this before creating the initial public commit, and periodically before opening PRs.

.EXAMPLE
  pwsh -File .\scripts\clean-working-tree.ps1
#>

[CmdletBinding()]
param(
  [switch]$WhatIf
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
$repoPrefix = $repoRoot + [IO.Path]::DirectorySeparatorChar
$pathComparison = if ($IsWindows) { [StringComparison]::OrdinalIgnoreCase } else { [StringComparison]::Ordinal }

$explicitPaths = @(
  'dist',
  'publish',
  'tmp',
  '.vs',
  'node_modules',
  'src/NyxRaidCompanion.Server/Web/Ui/Dist',
  'src/NyxRaidCompanion.Web/dist',
  'src/NyxRaidCompanion.Web/.vite',
  'src/NyxRaidCompanion.Web/node_modules'
)

$recursiveDirNames = @('bin', 'obj', '.idea', 'node_modules')

function Test-SafeTarget {
  param([string]$FullPath)

  if (-not $FullPath.StartsWith($repoPrefix, $pathComparison)) {
    return $false
  }

  # An explicit output path can have a junction in one of its parent directories.
  $path = $repoRoot
  $separators = [char[]]@([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar)
  foreach ($segment in $FullPath.Substring($repoPrefix.Length).Split($separators)) {
    $path = [IO.Path]::Combine($path, $segment)
    if ([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint) {
      return $false
    }
  }

  return $true
}

function Invoke-TargetPathCleanup {
  param(
    [Parameter(Mandatory = $true)]
    [string]$TargetPath,

    [switch]$Quiet
  )

  try {
    $fullPath = [IO.Path]::GetFullPath($TargetPath)
    if (-not (Test-SafeTarget -FullPath $fullPath)) {
      return
    }

    if ($WhatIf) {
      Write-Host "[WhatIf] Remove: $fullPath" -ForegroundColor Yellow
      return
    }

    if ([IO.Directory]::Exists($fullPath)) {
      $directory = [IO.DirectoryInfo]::new($fullPath)
      foreach ($child in $directory.EnumerateFileSystemInfos()) {
        if (-not ($child.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
          Invoke-TargetPathCleanup -TargetPath $child.FullName -Quiet
        }
      }

      # Leave the parent in place if it still contains a skipped entry.
      if (-not (Test-SafeTarget -FullPath $fullPath) -or
        ($directory.EnumerateFileSystemInfos() | Select-Object -First 1)) {
        return
      }

      $directory.Delete()
    }
    else {
      Remove-Item -LiteralPath $fullPath -Force -ErrorAction Stop
    }

    if (-not $Quiet) {
      Write-Host "Removed: $fullPath" -ForegroundColor DarkGray
    }
  }
  catch [System.IO.DirectoryNotFoundException], [System.IO.FileNotFoundException] {
    Write-Verbose "Already deleted as part of a parent removal: $TargetPath"
  }
  catch {
    if (Test-Path -LiteralPath $TargetPath) {
      Write-Warning "Failed to remove: $TargetPath :: $($_.Exception.Message)"
    }
  }
}

Write-Host "Cleaning working tree artifacts (WhatIf=$WhatIf)" -ForegroundColor Cyan

if ([IO.File]::GetAttributes($repoRoot) -band [IO.FileAttributes]::ReparsePoint) {
  throw "Repository root is a reparse point: $repoRoot"
}

foreach ($relativePath in $explicitPaths) {
  $normalizedRelativePath = $relativePath -replace '[\\/]', [System.IO.Path]::DirectorySeparatorChar
  Invoke-TargetPathCleanup -TargetPath (Join-Path $repoRoot $normalizedRelativePath)
}

$stack = [System.Collections.Generic.Stack[System.IO.DirectoryInfo]]::new()
$stack.Push([System.IO.DirectoryInfo]::new($repoRoot))

while ($stack.Count -gt 0) {
  $currentDir = $stack.Pop()
  if (-not $currentDir.Exists -or ($currentDir.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    continue
  }

  try {
    foreach ($subDir in $currentDir.EnumerateDirectories()) {
      if ($subDir.Name -ieq '.git' -or ($subDir.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        continue
      }

      if ($recursiveDirNames -contains $subDir.Name) {
        Invoke-TargetPathCleanup -TargetPath $subDir.FullName
        continue
      }

      $stack.Push($subDir)
    }

    foreach ($file in $currentDir.EnumerateFiles()) {
      if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        continue
      }

      if (
        $file.Name -like '*.user' -or
        $file.Name -like '*.suo' -or
        $file.Name -like '*.rsuser' -or
        $file.Name -like 'npm-debug.log*'
      ) {
        Invoke-TargetPathCleanup -TargetPath $file.FullName
      }
    }
  }
  catch [System.IO.DirectoryNotFoundException] {
    continue
  }
}

Write-Host 'Done.' -ForegroundColor Green
