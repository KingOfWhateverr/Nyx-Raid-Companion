Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $repoRoot
try {
  $npx = Get-Command npx -ErrorAction SilentlyContinue
  if (-not $npx) {
    throw "npx was not found. Install Node.js (or ensure it is on PATH) to run Markdown linting."
  }

  # Uses repo config files:
  # - .markdownlint-cli2.jsonc
  # - .markdownlint.jsonc
  npx --yes markdownlint-cli2@latest "**/*.md"
}
finally {
  Pop-Location
}
