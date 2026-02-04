# Updates QuestBoard renderer HTML snapshot baselines.
# Usage (PowerShell, repo root):
#   ./scripts/update-baselines.ps1
#
# This sets NYX_QUESTBOARD_UPDATE_BASELINES=1 and runs `dotnet test`.

param(
    [ValidateSet('Debug','Release')]
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $repoRoot
try {
    $env:NYX_QUESTBOARD_UPDATE_BASELINES = "1"
    dotnet test -c $Configuration
}
finally {
    Pop-Location
}
