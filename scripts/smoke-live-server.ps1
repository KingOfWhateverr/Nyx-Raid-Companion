<#+
.SYNOPSIS
  Runs live-server HTTP smoke checks against a running SPT server with Nyx's Quest Tracker loaded.

.DESCRIPTION
  Verifies Quest Board availability, HTML shell and immutable ETag/304 asset caching,
  /questboard/api/meta (traders, Ground Zero exfils including Sandbox_VExit, traderOffers,
  pmcLevelCumulativeXp), /questboard/api/index (apiVersion "1.0.0", Burning Rubber Sandbox_VExit),
  all five conditional versioned endpoints (status, items, hideout, skills, achievements),
  the /questboard/api/settings/pins round-trip with guaranteed restore, and an optional
  /questboard/api/admin/rebuild completion check.

.PARAMETER BaseUrl
  Base URL of the running SPT server. Defaults to https://127.0.0.1:6969.

.PARAMETER TimeoutSec
  Per-request HTTP timeout in seconds. Defaults to 15.

.PARAMETER SkipRebuild
  Skip the POST /questboard/api/admin/rebuild and status polling check.

.EXAMPLE
  pwsh -File .\scripts\smoke-live-server.ps1

.EXAMPLE
  pwsh -File .\scripts\smoke-live-server.ps1 -BaseUrl https://127.0.0.1:6969 -SkipRebuild
#>

[CmdletBinding()]
param(
  [Parameter()]
  [string]$BaseUrl = 'https://127.0.0.1:6969',

  [Parameter()]
  [ValidateRange(1, 300)]
  [int]$TimeoutSec = 15,

  [Parameter()]
  [switch]$SkipRebuild
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$trimmedBase = $BaseUrl.TrimEnd('/')
$defaultHeaders = @{
  Accept             = 'application/json'
  responsecompressed = '0'
}
$passedCount = 0

function Write-CheckPass {
  param(
    [Parameter(Mandatory = $true)]
    [string]$Label,

    [string]$Detail = ''
  )

  $script:passedCount++
  if ([string]::IsNullOrWhiteSpace($Detail)) {
    Write-Host "[PASS] $Label" -ForegroundColor Green
  }
  else {
    Write-Host "[PASS] $Label ($Detail)" -ForegroundColor Green
  }
}

function Assert-Condition {
  param(
    [Parameter(Mandatory = $true)]
    [bool]$Condition,

    [Parameter(Mandatory = $true)]
    [string]$Message
  )

  if (-not $Condition) {
    throw "Smoke check assertion failed: $Message"
  }
}

function ConvertTo-StringArray {
  param(
    [Parameter()]
    $Value
  )

  if ($null -eq $Value) {
    return , [string[]]@()
  }

  [string[]]$items = @($Value | Where-Object { $null -ne $_ } | ForEach-Object { [string]$_ })
  return , $items
}

function Get-ResponseHeaderValue {
  param(
    [Parameter(Mandatory = $true)]
    $Response,

    [Parameter(Mandatory = $true)]
    [string]$HeaderName
  )

  foreach ($key in $Response.Headers.Keys) {
    if ([string]::Equals([string]$key, $HeaderName, [System.StringComparison]::OrdinalIgnoreCase)) {
      foreach ($val in @($Response.Headers[$key])) {
        if (-not [string]::IsNullOrWhiteSpace([string]$val)) {
          return [string]$val
        }
      }
    }
  }

  return $null
}

function Invoke-JsonGet {
  param(
    [Parameter(Mandatory = $true)]
    [string]$PathAndQuery
  )

  $uri = "$trimmedBase$PathAndQuery"
  return Invoke-RestMethod `
    -Uri $uri `
    -Method Get `
    -Headers $defaultHeaders `
    -TimeoutSec $TimeoutSec `
    -SkipCertificateCheck
}

function Invoke-JsonPost {
  param(
    [Parameter(Mandatory = $true)]
    [string]$PathAndQuery,

    [Parameter()]
    $BodyObject = $null
  )

  $uri = "$trimmedBase$PathAndQuery"
  $params = @{
    Uri                  = $uri
    Method               = 'Post'
    Headers              = $defaultHeaders
    TimeoutSec           = $TimeoutSec
    SkipCertificateCheck = $true
  }

  if ($null -ne $BodyObject) {
    $params['ContentType'] = 'application/json'
    $params['Body'] = (ConvertTo-Json -InputObject $BodyObject -Depth 10 -Compress)
  }

  return Invoke-RestMethod @params
}

function Get-ObjectiveNodesRecursive {
  param(
    [Parameter()]
    $Nodes
  )

  $collected = [System.Collections.Generic.List[object]]::new()
  if ($null -eq $Nodes) {
    return $collected
  }

  $stack = [System.Collections.Generic.Stack[object]]::new()
  foreach ($node in @($Nodes)) {
    if ($null -ne $node) {
      $stack.Push($node)
    }
  }

  while ($stack.Count -gt 0) {
    $current = $stack.Pop()
    $collected.Add($current)

    if ($null -ne $current.PSObject.Properties['children'] -and $null -ne $current.children) {
      foreach ($child in @($current.children)) {
        if ($null -ne $child) {
          $stack.Push($child)
        }
      }
    }
  }

  return $collected
}

Write-Host "Running Quest Board live-server smoke checks against $trimmedBase ..." -ForegroundColor Cyan

# 1. GET /questboard/ping
$ping = Invoke-JsonGet -PathAndQuery '/questboard/ping'
Assert-Condition -Condition ($null -ne $ping.PSObject.Properties['ok'] -and $ping.ok -eq $true) -Message '/questboard/ping did not return ok=true.'
Write-CheckPass -Label 'GET /questboard/ping' -Detail 'ok=true'

# 2. GET /questboard
$uiResp = Invoke-WebRequest `
  -Uri "$trimmedBase/questboard" `
  -Method Get `
  -Headers $defaultHeaders `
  -TimeoutSec $TimeoutSec `
  -SkipCertificateCheck
Assert-Condition -Condition ([int]$uiResp.StatusCode -eq 200) -Message "GET /questboard returned status $([int]$uiResp.StatusCode), expected 200."
$htmlBody = [string]$uiResp.Content
Assert-Condition -Condition ($htmlBody -match '<div\s+id="app">') -Message 'GET /questboard HTML does not contain <div id="app">.'
Write-CheckPass -Label 'GET /questboard' -Detail 'HTTP 200, #app mount present'

# 3. Embedded CSS/JS assets + ETag + If-None-Match -> 304
$cssMatch = [regex]::Match($htmlBody, '(/questboard/css/site\.css[^"''\s>]*)')
Assert-Condition -Condition $cssMatch.Success -Message 'Could not extract /questboard/css/site.css URL from HTML shell.'
$jsMatch = [regex]::Match($htmlBody, '(/questboard/js/app\.js[^"''\s>]*)')
Assert-Condition -Condition $jsMatch.Success -Message 'Could not extract /questboard/js/app.js URL from HTML shell.'

foreach ($assetPath in @($cssMatch.Groups[1].Value, $jsMatch.Groups[1].Value)) {
  $assetResp = Invoke-WebRequest `
    -Uri "$trimmedBase$assetPath" `
    -Method Get `
    -Headers $defaultHeaders `
    -TimeoutSec $TimeoutSec `
    -SkipCertificateCheck
  Assert-Condition -Condition ([int]$assetResp.StatusCode -eq 200) -Message "GET $assetPath returned status $([int]$assetResp.StatusCode)."
  Assert-Condition -Condition ($assetResp.RawContentLength -gt 0 -or ([string]$assetResp.Content).Length -gt 0) -Message "GET $assetPath returned an empty body."

  $etag = Get-ResponseHeaderValue -Response $assetResp -HeaderName 'ETag'
  Assert-Condition -Condition (-not [string]::IsNullOrWhiteSpace($etag)) -Message "GET $assetPath did not include an ETag header."

  $conditionalHeaders = @{
    Accept             = $defaultHeaders['Accept']
    responsecompressed = $defaultHeaders['responsecompressed']
    'If-None-Match'    = $etag
  }
  $notModifiedResp = Invoke-WebRequest `
    -Uri "$trimmedBase$assetPath" `
    -Method Get `
    -Headers $conditionalHeaders `
    -TimeoutSec $TimeoutSec `
    -SkipCertificateCheck `
    -SkipHttpErrorCheck
  Assert-Condition -Condition ([int]$notModifiedResp.StatusCode -eq 304) -Message "Conditional GET $assetPath returned $([int]$notModifiedResp.StatusCode), expected 304."
  Write-CheckPass -Label "GET $assetPath" -Detail "200 + ETag $etag -> 304"
}

# 4. GET /questboard/api/meta
$meta = Invoke-JsonGet -PathAndQuery '/questboard/api/meta'
$tradersCount = @($meta.traders).Count
$mapsCount = @($meta.maps).Count
Assert-Condition -Condition ($tradersCount -gt 0) -Message '/questboard/api/meta traders array is empty.'
Assert-Condition -Condition ($mapsCount -gt 0) -Message '/questboard/api/meta maps array is empty.'

$sandboxMap = @($meta.maps | Where-Object { $_.mapId -eq 'sandbox' }) | Select-Object -First 1
Assert-Condition -Condition ($null -ne $sandboxMap) -Message '/questboard/api/meta is missing Ground Zero (sandbox).'
$sandboxExfils = @($sandboxMap.exfils)
Assert-Condition -Condition ($sandboxExfils.Count -gt 0) -Message 'Ground Zero (sandbox) exfils array is empty.'
$hasSandboxVEx = @($sandboxExfils | Where-Object { $_.exitName -eq 'Sandbox_VExit' }).Count -gt 0
Assert-Condition -Condition $hasSandboxVEx -Message 'Ground Zero (sandbox) exfils does not include Sandbox_VExit.'

Assert-Condition -Condition ($null -ne $meta.PSObject.Properties['traderOffers']) -Message '/questboard/api/meta is missing traderOffers property.'
$traderOfferKeysCount = @($meta.traderOffers.PSObject.Properties).Count
Assert-Condition -Condition ($traderOfferKeysCount -gt 0) -Message '/questboard/api/meta traderOffers has no keys.'

$xpThresholdsCount = @($meta.pmcLevelCumulativeXp).Count
Assert-Condition -Condition ($xpThresholdsCount -gt 0) -Message '/questboard/api/meta pmcLevelCumulativeXp is empty.'
Write-CheckPass -Label 'GET /questboard/api/meta' -Detail "traders=$tradersCount, maps=$mapsCount, sandboxExfils=$($sandboxExfils.Count), traderOffers=$traderOfferKeysCount, xpLevels=$xpThresholdsCount"

# 5. GET /questboard/api/index
$index = Invoke-JsonGet -PathAndQuery '/questboard/api/index'
Assert-Condition -Condition ([string]$index.apiVersion -eq '1.0.0') -Message "/questboard/api/index apiVersion was '$($index.apiVersion)', expected '1.0.0'."
$indexTradersCount = @($index.traders).Count
Assert-Condition -Condition ($indexTradersCount -gt 0) -Message '/questboard/api/index traders array is empty.'

$allIndexedQuests = @($index.traders | ForEach-Object { @($_.quests) })
$burningRubber = @($allIndexedQuests | Where-Object {
    ($null -ne $_.PSObject.Properties['questName'] -and $_.questName -eq 'Burning Rubber') -or
    ($null -ne $_.PSObject.Properties['title'] -and $_.title -eq 'Burning Rubber')
  }) | Select-Object -First 1
Assert-Condition -Condition ($null -ne $burningRubber) -Message 'Could not find Burning Rubber quest in /questboard/api/index.'

$burningNodes = Get-ObjectiveNodesRecursive -Nodes $burningRubber.objectives
$hasBurningVEx = @($burningNodes | Where-Object {
    $null -ne $_.PSObject.Properties['exitName'] -and $_.exitName -eq 'Sandbox_VExit'
  }).Count -gt 0
Assert-Condition -Condition $hasBurningVEx -Message 'Burning Rubber does not have an objective with exitName=Sandbox_VExit.'
Write-CheckPass -Label 'GET /questboard/api/index' -Detail "apiVersion=1.0.0, traders=$indexTradersCount, Burning Rubber exitName=Sandbox_VExit"

# 6. Conditional known*Version checks across all 5 versioned endpoints
$statusVersionDto = Invoke-JsonGet -PathAndQuery '/questboard/api/status/version'
Assert-Condition -Condition ([string]$statusVersionDto.apiVersion -eq '1.0.0') -Message "/questboard/api/status/version apiVersion was '$($statusVersionDto.apiVersion)', expected '1.0.0'."
Assert-Condition -Condition (-not [string]::IsNullOrWhiteSpace([string]$statusVersionDto.statusVersion)) -Message 'statusVersion is missing.'
$statusCond = Invoke-JsonGet -PathAndQuery ("/questboard/api/status?knownStatusVersion={0}" -f [Uri]::EscapeDataString([string]$statusVersionDto.statusVersion))
Assert-Condition -Condition ([string]$statusCond.apiVersion -eq '1.0.0') -Message "/questboard/api/status apiVersion was '$($statusCond.apiVersion)', expected '1.0.0'."
Assert-Condition -Condition ($null -ne $statusCond.PSObject.Properties['unchanged'] -and $statusCond.unchanged -eq $true) -Message '/questboard/api/status did not return unchanged=true.'
Write-CheckPass -Label 'GET /questboard/api/status/version + conditional' -Detail 'apiVersion=1.0.0, unchanged=true'

$itemsVersionDto = Invoke-JsonGet -PathAndQuery '/questboard/api/items/version'
Assert-Condition -Condition ([string]$itemsVersionDto.apiVersion -eq '1.0.0') -Message "/questboard/api/items/version apiVersion was '$($itemsVersionDto.apiVersion)', expected '1.0.0'."
Assert-Condition -Condition (-not [string]::IsNullOrWhiteSpace([string]$itemsVersionDto.itemsVersion)) -Message 'itemsVersion is missing.'
$itemsCond = Invoke-JsonGet -PathAndQuery ("/questboard/api/items?knownItemsVersion={0}" -f [Uri]::EscapeDataString([string]$itemsVersionDto.itemsVersion))
Assert-Condition -Condition ([string]$itemsCond.apiVersion -eq '1.0.0') -Message "/questboard/api/items?knownItemsVersion apiVersion was '$($itemsCond.apiVersion)', expected '1.0.0'."
Assert-Condition -Condition ($null -ne $itemsCond.PSObject.Properties['unchanged'] -and $itemsCond.unchanged -eq $true) -Message '/questboard/api/items did not return unchanged=true.'
$itemsFull = Invoke-JsonGet -PathAndQuery '/questboard/api/items'
Assert-Condition -Condition ([string]$itemsFull.apiVersion -eq '1.0.0') -Message "/questboard/api/items apiVersion was '$($itemsFull.apiVersion)', expected '1.0.0'."
Assert-Condition -Condition ([int]$itemsFull.trackedTemplateCount -gt 0) -Message '/questboard/api/items trackedTemplateCount is 0.'
Write-CheckPass -Label 'GET /questboard/api/items/version + conditional + full' -Detail "apiVersion=1.0.0, unchanged=true, trackedTemplateCount=$($itemsFull.trackedTemplateCount)"

$hideoutVersionDto = Invoke-JsonGet -PathAndQuery '/questboard/api/hideout/version'
Assert-Condition -Condition ([string]$hideoutVersionDto.apiVersion -eq '1.0.0') -Message "/questboard/api/hideout/version apiVersion was '$($hideoutVersionDto.apiVersion)', expected '1.0.0'."
Assert-Condition -Condition (-not [string]::IsNullOrWhiteSpace([string]$hideoutVersionDto.hideoutVersion)) -Message 'hideoutVersion is missing.'
$hideoutCond = Invoke-JsonGet -PathAndQuery ("/questboard/api/hideout?knownHideoutVersion={0}" -f [Uri]::EscapeDataString([string]$hideoutVersionDto.hideoutVersion))
Assert-Condition -Condition ([string]$hideoutCond.apiVersion -eq '1.0.0') -Message "/questboard/api/hideout apiVersion was '$($hideoutCond.apiVersion)', expected '1.0.0'."
Assert-Condition -Condition ($null -ne $hideoutCond.PSObject.Properties['unchanged'] -and $hideoutCond.unchanged -eq $true) -Message '/questboard/api/hideout did not return unchanged=true.'
Write-CheckPass -Label 'GET /questboard/api/hideout/version + conditional' -Detail 'apiVersion=1.0.0, unchanged=true'

$skillsVersionDto = Invoke-JsonGet -PathAndQuery '/questboard/api/skills/version'
Assert-Condition -Condition ([string]$skillsVersionDto.apiVersion -eq '1.0.0') -Message "/questboard/api/skills/version apiVersion was '$($skillsVersionDto.apiVersion)', expected '1.0.0'."
Assert-Condition -Condition (-not [string]::IsNullOrWhiteSpace([string]$skillsVersionDto.skillsVersion)) -Message 'skillsVersion is missing.'
$skillsCond = Invoke-JsonGet -PathAndQuery ("/questboard/api/skills?knownSkillsVersion={0}" -f [Uri]::EscapeDataString([string]$skillsVersionDto.skillsVersion))
Assert-Condition -Condition ([string]$skillsCond.apiVersion -eq '1.0.0') -Message "/questboard/api/skills apiVersion was '$($skillsCond.apiVersion)', expected '1.0.0'."
Assert-Condition -Condition ($null -ne $skillsCond.PSObject.Properties['unchanged'] -and $skillsCond.unchanged -eq $true) -Message '/questboard/api/skills did not return unchanged=true.'
Write-CheckPass -Label 'GET /questboard/api/skills/version + conditional' -Detail 'apiVersion=1.0.0, unchanged=true'

$achVersionDto = Invoke-JsonGet -PathAndQuery '/questboard/api/achievements/version'
Assert-Condition -Condition ([string]$achVersionDto.apiVersion -eq '1.0.0') -Message "/questboard/api/achievements/version apiVersion was '$($achVersionDto.apiVersion)', expected '1.0.0'."
Assert-Condition -Condition (-not [string]::IsNullOrWhiteSpace([string]$achVersionDto.achievementsVersion)) -Message 'achievementsVersion is missing.'
$achCond = Invoke-JsonGet -PathAndQuery ("/questboard/api/achievements?knownAchievementsVersion={0}" -f [Uri]::EscapeDataString([string]$achVersionDto.achievementsVersion))
Assert-Condition -Condition ([string]$achCond.apiVersion -eq '1.0.0') -Message "/questboard/api/achievements?knownAchievementsVersion apiVersion was '$($achCond.apiVersion)', expected '1.0.0'."
Assert-Condition -Condition ($null -ne $achCond.PSObject.Properties['unchanged'] -and $achCond.unchanged -eq $true) -Message '/questboard/api/achievements did not return unchanged=true.'
$achFull = Invoke-JsonGet -PathAndQuery '/questboard/api/achievements'
Assert-Condition -Condition ([string]$achFull.apiVersion -eq '1.0.0') -Message "/questboard/api/achievements apiVersion was '$($achFull.apiVersion)', expected '1.0.0'."
Assert-Condition -Condition ($null -ne $achFull.summary -and [int]$achFull.summary.total -gt 0) -Message '/questboard/api/achievements summary.total is 0.'
Write-CheckPass -Label 'GET /questboard/api/achievements/version + conditional + full' -Detail "apiVersion=1.0.0, unchanged=true, total=$($achFull.summary.total)"

# 7. /questboard/api/settings/pins round-trip with guaranteed restore
$origPins = Invoke-JsonGet -PathAndQuery '/questboard/api/settings/pins'
$pinsProfileId = [string]$origPins.profileId
$pinsQuery = if ([string]::IsNullOrWhiteSpace($pinsProfileId)) {
  '/questboard/api/settings/pins'
}
else {
  '/questboard/api/settings/pins?profileId=' + [Uri]::EscapeDataString($pinsProfileId)
}
$origQuestIds = ConvertTo-StringArray -Value $origPins.pinnedQuestIds
$origHideoutTargets = ConvertTo-StringArray -Value $origPins.pinnedHideoutTargets
$origCraftIds = ConvertTo-StringArray -Value $origPins.pinnedCraftIds

try {
  $testPayload = @{
    pinnedQuestIds       = @('smoke_q')
    pinnedHideoutTargets = @('1:1')
    pinnedCraftIds       = @('smoke_c')
  }
  if (-not [string]::IsNullOrWhiteSpace($pinsProfileId)) {
    $testPayload['profileId'] = $pinsProfileId
  }

  $postPinsResp = Invoke-JsonPost -PathAndQuery '/questboard/api/settings/pins' -BodyObject $testPayload
  Assert-Condition -Condition ($null -ne $postPinsResp.PSObject.Properties['ok'] -and $postPinsResp.ok -eq $true) -Message 'POST /questboard/api/settings/pins did not return ok=true.'

  $roundTripPins = Invoke-JsonGet -PathAndQuery $pinsQuery
  Assert-Condition -Condition ('smoke_q' -in @($roundTripPins.pinnedQuestIds)) -Message 'pinnedQuestIds round-trip did not contain smoke_q.'
  Assert-Condition -Condition ('1:1' -in @($roundTripPins.pinnedHideoutTargets)) -Message 'pinnedHideoutTargets round-trip did not contain 1:1.'
  Assert-Condition -Condition ('smoke_c' -in @($roundTripPins.pinnedCraftIds)) -Message 'pinnedCraftIds round-trip did not contain smoke_c.'
  Write-CheckPass -Label 'GET/POST /questboard/api/settings/pins round-trip' -Detail "profileId=$pinsProfileId"
}
finally {
  $restorePayload = @{
    pinnedQuestIds       = @($origQuestIds)
    pinnedHideoutTargets = @($origHideoutTargets)
    pinnedCraftIds       = @($origCraftIds)
  }
  if (-not [string]::IsNullOrWhiteSpace($pinsProfileId)) {
    $restorePayload['profileId'] = $pinsProfileId
  }

  $restoreResp = Invoke-JsonPost -PathAndQuery '/questboard/api/settings/pins' -BodyObject $restorePayload
  Assert-Condition -Condition ($null -ne $restoreResp.PSObject.Properties['ok'] -and $restoreResp.ok -eq $true) -Message 'Failed to restore original pins in finally block.'
}
Write-CheckPass -Label 'POST /questboard/api/settings/pins restore' -Detail 'original pins restored'

# 7b. GET + POST /questboard/api/settings/notes round-trip (restore original notes afterwards)
$origNotesResp = Invoke-JsonGet -PathAndQuery '/questboard/api/settings/notes'
Assert-Condition -Condition ($null -ne $origNotesResp.PSObject.Properties['ok'] -and $origNotesResp.ok -eq $true) -Message 'GET /questboard/api/settings/notes did not return ok=true.'

$notesProfileId = [string]$origNotesResp.profileId
$notesQuery = if ([string]::IsNullOrWhiteSpace($notesProfileId)) { '/questboard/api/settings/notes' } else { "/questboard/api/settings/notes?profileId=$([Uri]::EscapeDataString($notesProfileId))" }
$origNotesMap = @{}
if ($null -ne $origNotesResp.notes) {
  foreach ($prop in $origNotesResp.notes.PSObject.Properties) {
    $origNotesMap[$prop.Name] = [string]$prop.Value
  }
}

try {
  $notePayload = @{
    questId = 'smoke_note_q'
    note    = 'Bring Machinery key'
  }
  if (-not [string]::IsNullOrWhiteSpace($notesProfileId)) {
    $notePayload['profileId'] = $notesProfileId
  }

  $postNoteResp = Invoke-JsonPost -PathAndQuery '/questboard/api/settings/notes' -BodyObject $notePayload
  Assert-Condition -Condition ($null -ne $postNoteResp.PSObject.Properties['ok'] -and $postNoteResp.ok -eq $true) -Message 'POST /questboard/api/settings/notes did not return ok=true.'

  $roundTripNotes = Invoke-JsonGet -PathAndQuery $notesQuery
  Assert-Condition -Condition ([string]$roundTripNotes.notes.PSObject.Properties['smoke_note_q'].Value -eq 'Bring Machinery key') -Message 'notes round-trip did not contain smoke_note_q note.'
  Write-CheckPass -Label 'GET/POST /questboard/api/settings/notes round-trip' -Detail "profileId=$notesProfileId"
}
finally {
  $restoreNotesPayload = @{
    notes = $origNotesMap
  }
  if (-not [string]::IsNullOrWhiteSpace($notesProfileId)) {
    $restoreNotesPayload['profileId'] = $notesProfileId
  }

  $restoreNotesResp = Invoke-JsonPost -PathAndQuery '/questboard/api/settings/notes' -BodyObject $restoreNotesPayload
  Assert-Condition -Condition ($null -ne $restoreNotesResp.PSObject.Properties['ok'] -and $restoreNotesResp.ok -eq $true) -Message 'Failed to restore original notes in finally block.'
}
Write-CheckPass -Label 'POST /questboard/api/settings/notes restore' -Detail 'original notes restored'

# 8. Optional admin rebuild + status polling
if ($SkipRebuild) {
  Write-Host '[SKIP] POST /questboard/api/admin/rebuild (-SkipRebuild specified)' -ForegroundColor Yellow
}
else {
  $rebuildResp = Invoke-JsonPost -PathAndQuery '/questboard/api/admin/rebuild'
  Assert-Condition -Condition ($null -ne $rebuildResp.PSObject.Properties['ok'] -and $rebuildResp.ok -eq $true) -Message 'POST /questboard/api/admin/rebuild did not return ok=true.'

  $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
  $ready = $false
  $lastState = ''
  while ($stopwatch.Elapsed.TotalSeconds -le 15) {
    $statusResp = Invoke-JsonGet -PathAndQuery '/questboard/api/admin/rebuild/status'
    Assert-Condition -Condition ($null -ne $statusResp.PSObject.Properties['ok'] -and $statusResp.ok -eq $true) -Message 'GET /questboard/api/admin/rebuild/status did not return ok=true.'

    $lastState = [string]$statusResp.state.state
    if ($lastState -eq 'Ready') {
      $ready = $true
      break
    }

    if ($lastState -eq 'Failed') {
      throw "Index rebuild failed: $($statusResp.state.lastError)"
    }

    Start-Sleep -Milliseconds 250
  }

  Assert-Condition -Condition $ready -Message "Timed out waiting 15s for rebuild status Ready (last state: '$lastState')."
  Write-CheckPass -Label 'POST /questboard/api/admin/rebuild + status' -Detail ("Ready in {0:N2}s" -f $stopwatch.Elapsed.TotalSeconds)
}

Write-Host ("All {0} live-server smoke checks passed." -f $passedCount) -ForegroundColor Green
