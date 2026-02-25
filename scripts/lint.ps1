param(
  [switch]$Fix
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $repoRoot
try {
  $solution = Join-Path $repoRoot "NyxsQuestTracker.sln"
  if (-not (Test-Path $solution)) {
    throw "Solution not found at: $solution"
  }

  if ($Fix) {
    dotnet format $solution
  }
  else {
    dotnet format $solution --verify-no-changes
  }

  # Lint Markdown (uses markdownlint-cli2 via npx).
  pwsh -File .\scripts\lint-markdown.ps1

  # Ensure we can compile in a CI-like environment (no auto deploy).
  dotnet build $solution -c Debug -p:NyxAutoDeploy=false
}
finally {
  Pop-Location
}
