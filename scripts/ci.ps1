Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $repoRoot
try {
  $solution = Join-Path $repoRoot "NyxsQuestTracker.sln"
  if (-not (Test-Path $solution)) {
    throw "Solution not found at: $solution"
  }

  # Restore with lock enforcement only if lock files exist.
  $lockFiles = Get-ChildItem -Path $repoRoot -Recurse -Filter packages.lock.json -ErrorAction SilentlyContinue
  if ($lockFiles -and $lockFiles.Count -gt 0) {
    dotnet restore $solution --locked-mode
  }
  else {
    Write-Warning "No packages.lock.json found; running restore without --locked-mode."
    dotnet restore $solution
  }

  dotnet format $solution --verify-no-changes

  # Markdown lint (uses markdownlint-cli2 via npx).
  pwsh -File .\scripts\lint-markdown.ps1

  dotnet build $solution -c Release -p:NyxAutoDeploy=false -p:TreatWarningsAsErrors=true
  dotnet test  $solution -c Release -p:NyxAutoDeploy=false
}
finally {
  Pop-Location
}
