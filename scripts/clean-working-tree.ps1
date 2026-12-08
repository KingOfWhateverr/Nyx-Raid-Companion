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

$paths = @(
  '.vs',
  '**/bin',
  '**/obj',
  '**/.idea',
  '**/*.user',
  '**/*.suo',
  '**/*.rsuser',
  'node_modules',
  '**/node_modules',
  'npm-debug.log*',
  '*.zip',
  '*.7z',
  '*.rar',
  'src/NyxsQuestTracker.Server/Web/Ui/Dist',
  'src/NyxsQuestTracker.Web/dist',
  'src/NyxsQuestTracker.Web/.vite'
)

Write-Host "Cleaning working tree artifacts (WhatIf=$WhatIf)" -ForegroundColor Cyan

foreach ($p in $paths) {
  $normalizedRelativePath = $p -replace '[\\/]', [System.IO.Path]::DirectorySeparatorChar
  $items = Get-ChildItem -LiteralPath . -Force -Recurse -ErrorAction SilentlyContinue |
    Where-Object {
      $full = $_.FullName
      switch -Wildcard ($p) {
        '**/bin' { $full -match '\\bin$' -or $full -match '/bin$' }
        '**/obj' { $full -match '\\obj$' -or $full -match '/obj$' }
        '**/.idea' { $full -match '\\\.idea$' -or $full -match '/\.idea$' }
        '**/node_modules' { $full -match '\\node_modules$' -or $full -match '/node_modules$' }
        default { $_.Name -like $p -or $full -like (Join-Path (Get-Location) $normalizedRelativePath) }
      }
    }

  foreach ($i in $items) {
    if ($WhatIf) {
      Write-Host "[WhatIf] Remove: $($i.FullName)" -ForegroundColor Yellow
      continue
    }

    try {
      Remove-Item -LiteralPath $i.FullName -Recurse -Force -ErrorAction Stop
      Write-Host "Removed: $($i.FullName)" -ForegroundColor DarkGray
    }
    catch {
      Write-Warning "Failed to remove: $($i.FullName) :: $($_.Exception.Message)"
    }
  }
}

Write-Host "Done." -ForegroundColor Green
