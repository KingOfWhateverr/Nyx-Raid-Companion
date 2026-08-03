<#+
.SYNOPSIS
  Validates JavaScript embedded in C# raw-string assets.

.DESCRIPTION
  Extracts each QuestBoard *Script.cs Value constant to a temporary .js file and runs
  node --check. Temporary files are created outside the repository and always removed.

.EXAMPLE
  pwsh -File .\scripts\validate-embedded-js.ps1
#>

[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$assetDirectory = Join-Path $repoRoot 'src/NyxsQuestTracker.Server/Web/Rendering/QuestBoard/Assets/Js'
$assetFiles = @(Get-ChildItem -LiteralPath $assetDirectory -Filter '*Script.cs' -File | Sort-Object Name)

if ($assetFiles.Count -eq 0) {
  throw "No embedded JavaScript assets found under '$assetDirectory'."
}

$rawStringPattern = 'internal\s+const\s+string\s+Value\s*=\s*"""\r?\n(?<script>[\s\S]*?)\r?\n\s*""";'

foreach ($assetFile in $assetFiles) {
  $source = Get-Content -LiteralPath $assetFile.FullName -Raw
  $match = [regex]::Match($source, $rawStringPattern)
  if (-not $match.Success) {
    throw "Unable to extract the Value raw string from '$($assetFile.FullName)'."
  }

  $temporaryPath = Join-Path ([System.IO.Path]::GetTempPath()) ("nyx-embedded-js-{0}.js" -f [guid]::NewGuid().ToString('N'))
  try {
    [System.IO.File]::WriteAllText($temporaryPath, $match.Groups['script'].Value, [System.Text.UTF8Encoding]::new($false))
    Write-Host "[embedded-js] node --check $($assetFile.Name)"
    node --check $temporaryPath | Out-Host
    if ($LASTEXITCODE -ne 0) {
      throw "JavaScript syntax validation failed for '$($assetFile.FullName)' with exit code $LASTEXITCODE."
    }
  }
  finally {
    if (Test-Path -LiteralPath $temporaryPath) {
      Remove-Item -LiteralPath $temporaryPath -Force
    }
  }
}

Write-Host "Validated $($assetFiles.Count) embedded JavaScript asset(s)." -ForegroundColor Green
