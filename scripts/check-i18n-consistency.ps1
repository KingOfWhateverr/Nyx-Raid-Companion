<#
.SYNOPSIS
  Verifies translation key parity and placeholder parity across all 17 Web SPA locales.

.DESCRIPTION
  Parses en.ts and all sibling translation dictionaries under src/NyxRaidCompanion.Web/src/i18n/translations/
  and enforces:
  1. Exact key parity (no missing, duplicate, or extra orphan keys relative to en.ts).
  2. Exact {placeholder} parity for every key across every locale.

.EXAMPLE
  pwsh -NoProfile -File .\scripts\check-i18n-consistency.ps1
#>

[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$translationsDir = Join-Path $repoRoot 'src/NyxRaidCompanion.Web/src/i18n/translations'

if (-not (Test-Path -LiteralPath $translationsDir)) {
  throw "Translations directory not found at: $translationsDir"
}

$entryPattern = [regex]::new(
  '"(?<key>(?:[^"\\]|\\.)+)"\s*:\s*(?:"(?<dq>(?:[^"\\]|\\.)*)"|''(?<sq>(?:[^''\\]|\\.)*)'')',
  [System.Text.RegularExpressions.RegexOptions]::Singleline
)
$placeholderPattern = [regex]::new('\{[a-zA-Z0-9_]+\}')

function ConvertFrom-EscapedLiteral {
  param(
    [Parameter(Mandatory = $true)]
    [AllowEmptyString()]
    [string]$RawText
  )

  return [regex]::Unescape($RawText)
}

function Get-TranslationDictionary {
  param(
    [Parameter(Mandatory = $true)]
    [string]$FilePath
  )

  $content = Get-Content -Raw -Encoding UTF8 -Path $FilePath
  $entries = [System.Collections.Generic.Dictionary[string, string]]::new([System.StringComparer]::Ordinal)
  $duplicates = [System.Collections.Generic.List[string]]::new()

  foreach ($match in $entryPattern.Matches($content)) {
    $key = ConvertFrom-EscapedLiteral -RawText $match.Groups['key'].Value
    $rawValue = if ($match.Groups['dq'].Success) { $match.Groups['dq'].Value } else { $match.Groups['sq'].Value }
    $value = ConvertFrom-EscapedLiteral -RawText $rawValue

    if ($entries.ContainsKey($key)) {
      $duplicates.Add($key)
    }
    else {
      $entries[$key] = $value
    }
  }

  return [pscustomobject]@{
    Entries    = $entries
    Duplicates = $duplicates
  }
}

function Get-SortedPlaceholderList {
  param(
    [Parameter(Mandatory = $true)]
    [AllowEmptyString()]
    [string]$Value
  )

  $tokens = @($placeholderPattern.Matches($Value) | ForEach-Object { $_.Value } | Sort-Object)
  return ($tokens -join '|')
}

$enPath = Join-Path $translationsDir 'en.ts'
if (-not (Test-Path -LiteralPath $enPath)) {
  throw "Canonical English translation file not found at: $enPath"
}

$enParsed = Get-TranslationDictionary -FilePath $enPath
$enEntries = $enParsed.Entries
if ($enEntries.Count -eq 0) {
  throw "Failed to parse any translation entries from $enPath."
}

$errors = [System.Collections.Generic.List[string]]::new()
if ($enParsed.Duplicates.Count -gt 0) {
  $errors.Add("en.ts has duplicate key(s): $($enParsed.Duplicates -join ', ')")
}

$localeFiles = @(Get-ChildItem -Path $translationsDir -Filter '*.ts' -File | Sort-Object Name)
if ($localeFiles.Count -lt 2) {
  throw "Expected multiple translation files under $translationsDir, found $($localeFiles.Count)."
}

foreach ($file in $localeFiles) {
  $locale = [System.IO.Path]::GetFileNameWithoutExtension($file.Name)
  $parsed = Get-TranslationDictionary -FilePath $file.FullName
  $entries = $parsed.Entries

  if ($parsed.Duplicates.Count -gt 0) {
    $errors.Add("$($file.Name): duplicate key(s): $($parsed.Duplicates -join ', ')")
  }

  $emptyKeys = @($entries.Keys | Where-Object { [string]::IsNullOrWhiteSpace($entries[$_]) })
  if ($emptyKeys.Count -gt 0) {
    $errors.Add("$($file.Name): empty translation value(s): $($emptyKeys -join ', ')")
  }

  if ($locale -ne 'en') {
    $missingKeys = @($enEntries.Keys | Where-Object { -not $entries.ContainsKey($_) })
    if ($missingKeys.Count -gt 0) {
      $errors.Add("$($file.Name): missing $($missingKeys.Count) key(s): $($missingKeys -join ', ')")
    }

    $extraKeys = @($entries.Keys | Where-Object { -not $enEntries.ContainsKey($_) })
    if ($extraKeys.Count -gt 0) {
      $errors.Add("$($file.Name): extra orphan key(s): $($extraKeys -join ', ')")
    }

    foreach ($key in $entries.Keys) {
      if ($enEntries.ContainsKey($key)) {
        $expectedPlaceholders = Get-SortedPlaceholderList -Value $enEntries[$key]
        $actualPlaceholders = Get-SortedPlaceholderList -Value $entries[$key]
        if ($expectedPlaceholders -ne $actualPlaceholders) {
          $errors.Add(
            "$($file.Name) [$key]: placeholder mismatch (expected [$expectedPlaceholders], got [$actualPlaceholders])"
          )
        }
      }
    }
  }
}

if ($errors.Count -gt 0) {
  Write-Host ("i18n consistency check FAILED with {0} issue(s):" -f $errors.Count) -ForegroundColor Red
  foreach ($err in $errors) {
    Write-Host "  - $err" -ForegroundColor Red
  }
  exit 1
}

Write-Host ("i18n consistency verified ({0} locales, {1} keys each)." -f $localeFiles.Count, $enEntries.Count) -ForegroundColor Green
