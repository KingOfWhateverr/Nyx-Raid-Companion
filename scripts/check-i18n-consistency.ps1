<#+
.SYNOPSIS
  Verifies translation key parity, placeholder parity, and terminology consistency across all 17 Web SPA locales.

.DESCRIPTION
  Parses en.ts and all sibling translation dictionaries under src/NyxRaidCompanion.Web/src/i18n/translations/
  and enforces:
  1. Exact key parity (no missing, duplicate, or extra orphan keys relative to en.ts).
  2. Exact {placeholder} parity for every key across every locale.
  3. Zero English "quest" / "quests" leaks (ignoring {placeholder} tokens; French "Quête"/"Quêtes" is allowed),
     plus zero legacy task terms and badge abbreviations.
  4. Zero unapproved identical-to-English string fallbacks containing >3-char ASCII words outside an explicit
     allowlist of international brands/acronyms/proper nouns and verified locale cognates.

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
$asciiWordPattern = [regex]::new('[A-Za-z]{4,}')
$englishQuestPattern = [regex]::new('\bquests?\b', [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
$koreanLegacyQuestPattern = [regex]::new('퀘스트')
$russianLegacyQuestPattern = [regex]::new('квест', [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
$legacyBadgePattern = [regex]::new(
  '\(Q\+H\)|\(퀘\+은\)|\(К\+У\)|\bMissão\b|\bMissões\b',
  [System.Text.RegularExpressions.RegexOptions]'IgnoreCase, CultureInvariant'
)

# Global allowlist for identical-to-English strings whose >3-char ASCII words are true international
# brand names, proper nouns, acronyms, or game terms shared verbatim across locales.
$globalApprovedValues = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
foreach ($value in @(
    'Nyx Raid Companion',
    'Raid Companion',
    'Raid Board',
    'Kappa',
    'Collector',
    'Lightkeeper',
    'Gunsmith',
    'Labyrinth',
    'Halloween',
    'Auto (SPT)',
    'Ctrl',
    'Shift',
    'Drag',
    'Scroll'
  )) {
  $null = $globalApprovedValues.Add($value)
}

# Verified true cognates or locale-specific terms that legitimately match English spelling.
# Any new key accidentally left untranslated in English will fail outside this explicit table.
$approvedLocaleCognates = @{
  'es'    = @('maps.totalBadge', 'settings.stateError', 'loadout.modCount', 'shortcuts.groupGlobal')
  'es-mx' = @('maps.totalBadge', 'settings.stateError', 'loadout.modCount', 'shortcuts.groupGlobal')
  'fr'    = @(
    'reward.notificationPopup',
    'detail.specDimensions',
    'maps.totalBadge',
    'dashboard.colSource',
    'dashboard.colType',
    'maps.recSynergies',
    'catalog.colUnlockType',
    'loadout.modCount',
    'globalLoot.colSources',
    'achievements.rarityRare',
    'raidPrep.badgeTransit',
    'raidPrep.badgeScavCoop',
    'shortcuts.groupGlobal',
    'notes.badge'
  )
  'ge'    = @(
    'event.event',
    'topbar.syncLive',
    'catalog.colStatus',
    'dashboard.elite',
    'constraint.mods',
    'raidPrep.badgeTransit',
    'shortcuts.groupGlobal',
    'keys.optional'
  )
  'it'    = @(
    'topbar.syncLive',
    'tree.presetLabel',
    'achievements.customBadge',
    'raidPrep.badgeScavCoop'
  )
  'po'    = @(
    'reward.item',
    'dashboard.elite',
    'globalLoot.colItem'
  )
}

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

  if ($locale -ne 'en') {
    $missingKeys = @($enEntries.Keys | Where-Object { -not $entries.ContainsKey($_) })
    if ($missingKeys.Count -gt 0) {
      $errors.Add("$($file.Name): missing $($missingKeys.Count) key(s): $($missingKeys -join ', ')")
    }

    $extraKeys = @($entries.Keys | Where-Object { -not $enEntries.ContainsKey($_) })
    if ($extraKeys.Count -gt 0) {
      $errors.Add("$($file.Name): extra orphan key(s): $($extraKeys -join ', ')")
    }
  }

  $localeCognateSet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
  if ($approvedLocaleCognates.ContainsKey($locale)) {
    foreach ($cognateKey in $approvedLocaleCognates[$locale]) {
      $null = $localeCognateSet.Add($cognateKey)
    }
  }

  foreach ($key in $entries.Keys) {
    $value = $entries[$key]
    $stripped = $placeholderPattern.Replace($value, '')

    if ($englishQuestPattern.IsMatch($stripped)) {
      $errors.Add("$($file.Name) [$key]: contains English 'quest/quests' leak: `"$value`"")
    }

    $legacyBadge = $legacyBadgePattern.Match($stripped)
    if ($legacyBadge.Success) {
      $errors.Add("$($file.Name) [$key]: contains legacy badge text '$($legacyBadge.Value)': `"$value`"")
    }

    if ($locale -eq 'kr' -and $koreanLegacyQuestPattern.IsMatch($stripped)) {
      $errors.Add("$($file.Name) [$key]: contains legacy '퀘스트' instead of BSG '임무': `"$value`"")
    }

    if ($locale -eq 'ru' -and $russianLegacyQuestPattern.IsMatch($stripped)) {
      $errors.Add("$($file.Name) [$key]: contains legacy 'квест' instead of BSG 'Задание': `"$value`"")
    }

    if ($locale -ne 'en' -and $enEntries.ContainsKey($key)) {
      $enValue = $enEntries[$key]
      $expectedPlaceholders = Get-SortedPlaceholderList -Value $enValue
      $actualPlaceholders = Get-SortedPlaceholderList -Value $value
      if ($expectedPlaceholders -ne $actualPlaceholders) {
        $errors.Add(
          "$($file.Name) [$key]: placeholder mismatch (expected [$expectedPlaceholders], got [$actualPlaceholders])"
        )
      }

      if ($value -ceq $enValue -and $asciiWordPattern.IsMatch($stripped)) {
        if (-not $globalApprovedValues.Contains($value) -and -not $localeCognateSet.Contains($key)) {
          $errors.Add("$($file.Name) [$key]: unapproved identical-to-English fallback: `"$value`"")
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
