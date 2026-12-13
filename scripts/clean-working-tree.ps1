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

$repoRoot = Split-Path -Parent $PSScriptRoot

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

function Remove-TargetPath {
  param(
    [Parameter(Mandatory = $true)]
    [string]$TargetPath
  )

  if (-not (Test-Path -LiteralPath $TargetPath)) {
    return
  }

  if ($WhatIf) {
    Write-Host "[WhatIf] Remove: $TargetPath" -ForegroundColor Yellow
    return
  }

  try {
    Remove-Item -LiteralPath $TargetPath -Recurse -Force -ErrorAction Stop
    Write-Host "Removed: $TargetPath" -ForegroundColor DarkGray
  }
  catch [System.IO.DirectoryNotFoundException], [System.IO.FileNotFoundException] {
    # Already deleted as part of a parent removal.
  }
  catch {
    if (Test-Path -LiteralPath $TargetPath) {
      Write-Warning "Failed to remove: $TargetPath :: $($_.Exception.Message)"
    }
  }
}

Write-Host "Cleaning working tree artifacts (WhatIf=$WhatIf)" -ForegroundColor Cyan

foreach ($relativePath in $explicitPaths) {
  $normalizedRelativePath = $relativePath -replace '[\\/]', [System.IO.Path]::DirectorySeparatorChar
  Remove-TargetPath -TargetPath (Join-Path $repoRoot $normalizedRelativePath)
}

$stack = [System.Collections.Generic.Stack[System.IO.DirectoryInfo]]::new()
$stack.Push([System.IO.DirectoryInfo]::new($repoRoot))

while ($stack.Count -gt 0) {
  $currentDir = $stack.Pop()
  if (-not $currentDir.Exists) {
    continue
  }

  try {
    foreach ($subDir in $currentDir.EnumerateDirectories()) {
      if ($subDir.Name -ieq '.git') {
        continue
      }

      if ($recursiveDirNames -contains $subDir.Name) {
        Remove-TargetPath -TargetPath $subDir.FullName
        continue
      }

      $stack.Push($subDir)
    }

    foreach ($file in $currentDir.EnumerateFiles()) {
      if (
        $file.Name -like '*.user' -or
        $file.Name -like '*.suo' -or
        $file.Name -like '*.rsuser' -or
        $file.Name -like 'npm-debug.log*'
      ) {
        Remove-TargetPath -TargetPath $file.FullName
      }
    }
  }
  catch [System.IO.DirectoryNotFoundException] {
    continue
  }
}

Write-Host 'Done.' -ForegroundColor Green
