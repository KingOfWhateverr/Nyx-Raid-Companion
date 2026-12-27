<#+
.SYNOPSIS
  Runs live-server HTTP smoke checks against a running SPT server with Nyx Raid Companion loaded.

.DESCRIPTION
  Verifies Raid Board availability, HTML shell and immutable ETag/304 asset caching,
  /raidboard/api/meta (traders, Ground Zero exfils including Sandbox_VExit, traderOffers,
  pmcLevelCumulativeXp, collectorTaskId), /raidboard/api/index (apiVersion "1.1.0", Burning Rubber Sandbox_VExit),
  task, handbook, faction, and Hideout images, the primary and legacy task visibility endpoints,
  unified /raidboard/api/versions and full and conditional responses (story/status, status, items,
  hideout, skills, achievements), the /raidboard/api/settings/pins and /raidboard/api/settings/notes
  round-trips with profile-scoped cleanup, and an optional /raidboard/api/admin/rebuild completion check.

.PARAMETER BaseUrl
  Base URL of the running SPT server. Defaults to https://127.0.0.1:6969.

.PARAMETER TimeoutSec
  Per-request HTTP timeout in seconds. Defaults to 15.

.PARAMETER SkipRebuild
  Skip the POST /raidboard/api/admin/rebuild and status polling check.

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

Write-Host "Running Nyx Raid Companion live-server smoke checks against $trimmedBase ..." -ForegroundColor Cyan

# 1. GET /raidboard/ping
$ping = Invoke-JsonGet -PathAndQuery '/raidboard/ping'
Assert-Condition -Condition ($null -ne $ping.PSObject.Properties['ok'] -and $ping.ok -eq $true) -Message '/raidboard/ping did not return ok=true.'
Write-CheckPass -Label 'GET /raidboard/ping' -Detail 'ok=true'

# 2. GET /raidboard
$uiResp = Invoke-WebRequest `
  -Uri "$trimmedBase/raidboard" `
  -Method Get `
  -Headers $defaultHeaders `
  -TimeoutSec $TimeoutSec `
  -SkipCertificateCheck
Assert-Condition -Condition ([int]$uiResp.StatusCode -eq 200) -Message "GET /raidboard returned status $([int]$uiResp.StatusCode), expected 200."
$htmlBody = [string]$uiResp.Content
Assert-Condition -Condition ($htmlBody -match '<div\s+id="app">') -Message 'GET /raidboard HTML does not contain <div id="app">.'
Write-CheckPass -Label 'GET /raidboard' -Detail 'HTTP 200, #app mount present'

# 3. Embedded CSS/JS assets + ETag + If-None-Match -> 304
$cssMatch = [regex]::Match($htmlBody, '(/raidboard/assets/app\.css[^"''\s>]*)')
Assert-Condition -Condition $cssMatch.Success -Message 'Could not extract /raidboard/assets/app.css URL from HTML shell.'
$jsMatch = [regex]::Match($htmlBody, '(/raidboard/assets/app\.js[^"''\s>]*)')
Assert-Condition -Condition $jsMatch.Success -Message 'Could not extract /raidboard/assets/app.js URL from HTML shell.'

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

# 4. GET /raidboard/api/meta
$meta = Invoke-JsonGet -PathAndQuery '/raidboard/api/meta'
$tradersCount = @($meta.traders).Count
$mapsCount = @($meta.maps).Count
Assert-Condition -Condition ($tradersCount -gt 0) -Message '/raidboard/api/meta traders array is empty.'
Assert-Condition -Condition ($mapsCount -gt 0) -Message '/raidboard/api/meta maps array is empty.'

$sandboxMap = @($meta.maps | Where-Object { $_.mapId -eq 'sandbox' }) | Select-Object -First 1
Assert-Condition -Condition ($null -ne $sandboxMap) -Message '/raidboard/api/meta is missing Ground Zero (sandbox).'
$sandboxExfils = @($sandboxMap.exfils)
Assert-Condition -Condition ($sandboxExfils.Count -gt 0) -Message 'Ground Zero (sandbox) exfils array is empty.'
$sandboxVEx = @($sandboxExfils | Where-Object { $_.exitName -eq 'Sandbox_VExit' }) | Select-Object -First 1
Assert-Condition -Condition ($null -ne $sandboxVEx) -Message 'Ground Zero (sandbox) exfils does not include Sandbox_VExit.'
$hasBogusCarSlot = ($null -ne $sandboxVEx.PSObject.Properties['requiredSlot'] -and -not [string]::IsNullOrWhiteSpace([string]$sandboxVEx.requiredSlot))
Assert-Condition -Condition (-not $hasBogusCarSlot) -Message "Sandbox_VExit emitted unexpected requiredSlot '$($sandboxVEx.requiredSlot)'."

$reserveMap = @($meta.maps | Where-Object { $_.mapId -eq 'rezervbase' }) | Select-Object -First 1
Assert-Condition -Condition ($null -ne $reserveMap) -Message '/raidboard/api/meta is missing Reserve (rezervbase).'
$alpinistExfil = @($reserveMap.exfils | Where-Object { $_.exitName -eq 'Alpinist' }) | Select-Object -First 1
Assert-Condition -Condition ($null -ne $alpinistExfil) -Message 'Reserve (rezervbase) is missing Cliff Descent (Alpinist).'
Assert-Condition -Condition ([string]$alpinistExfil.passageRequirement -ne 'Reference') -Message 'Reserve Cliff Descent (Alpinist) remained unexpanded PassageRequirement=Reference.'
if ([string]$alpinistExfil.passageRequirement -ne 'None') {
  $hasExpandedReqs = ($null -ne $alpinistExfil.PSObject.Properties['requirements'] -and @($alpinistExfil.requirements).Count -ge 3)
  Assert-Condition -Condition $hasExpandedReqs -Message 'Reserve Cliff Descent (Alpinist) did not expand into >= 3 requirements.'
}

Assert-Condition -Condition ($null -ne $meta.PSObject.Properties['traderOffers']) -Message '/raidboard/api/meta is missing traderOffers property.'
$traderOfferKeysCount = @($meta.traderOffers.PSObject.Properties).Count
Assert-Condition -Condition ($traderOfferKeysCount -gt 0) -Message '/raidboard/api/meta traderOffers has no keys.'

$xpThresholdsCount = @($meta.pmcLevelCumulativeXp).Count
Assert-Condition -Condition ($xpThresholdsCount -gt 0) -Message '/raidboard/api/meta pmcLevelCumulativeXp is empty.'
$lhBosses = $meta.mapBossSpawns.lighthouse
Assert-Condition -Condition ($lhBosses -is [array] -and $lhBosses.Count -gt 0) -Message 'Lighthouse boss spawns are empty.'
Assert-Condition -Condition ($lhBosses.bossId -contains 'exUsec' -or $lhBosses.bossId -contains 'exUsecFree') -Message "Missing Lighthouse Rogue boss ID (got: $($lhBosses.bossId -join ', '))."
Write-CheckPass -Label 'GET /raidboard/api/meta' -Detail "traders=$tradersCount, maps=$mapsCount, sandboxExfils=$($sandboxExfils.Count), traderOffers=$traderOfferKeysCount, xpLevels=$xpThresholdsCount"

# 4b. GET /raidboard/api/story/index
$storyIndex = Invoke-JsonGet -PathAndQuery '/raidboard/api/story/index'
$hasStory = (@($storyIndex.chapters).Count -gt 0)
if ($hasStory) {
  Assert-Condition -Condition (@($storyIndex.chapters).Count -eq 10) -Message "/raidboard/api/story/index expected 10 chapters, got $(@($storyIndex.chapters).Count)."
  Assert-Condition -Condition (@($storyIndex.endings).Count -eq 4) -Message "/raidboard/api/story/index expected 4 endings, got $(@($storyIndex.endings).Count)."
  Assert-Condition -Condition (@($storyIndex.decisionForks).Count -eq 4) -Message "/raidboard/api/story/index expected 4 decision forks, got $(@($storyIndex.decisionForks).Count)."
  Assert-Condition -Condition (@($storyIndex.tapes).Count -eq 18) -Message "/raidboard/api/story/index expected 18 tapes, got $(@($storyIndex.tapes).Count)."
  Assert-Condition -Condition (@($storyIndex.evidenceCatalog.majorItems).Count -eq 9) -Message 'Expected 9 Kerman major evidence items.'
  Assert-Condition -Condition (@($storyIndex.evidenceCatalog.minorItems).Count -eq 36) -Message 'Expected 36 Kerman minor evidence items.'
  Assert-Condition -Condition (@($storyIndex.advisories).Count -ge 17) -Message 'Expected >= 17 storyline advisories.'
  $playableRaidMaps = @('bigmap', 'factory4_day', 'woods', 'interchange', 'shoreline', 'rezervbase', 'lighthouse', 'tarkovstreets', 'laboratory', 'sandbox', 'terminal', 'labyrinth', 'icebreaker')
  $invalidStoryMaps = @($storyIndex.chapters | ForEach-Object { @($_.steps) } | Where-Object {
      $null -ne $_.map -and -not [string]::IsNullOrWhiteSpace([string]$_.map.id) -and ([string]$_.map.id -notin $playableRaidMaps)
    })
  Assert-Condition -Condition ($invalidStoryMaps.Count -eq 0) -Message "Found unrecognized story step map IDs: $(($invalidStoryMaps | ForEach-Object { $_.map.id }) -join ', ')."
  Write-CheckPass -Label 'GET /raidboard/api/story/index' -Detail '10 chapters, 4 endings, 4 forks, 18 tapes, 9+36 evidence, playable maps'
}
else {
  $playableRaidMaps = @('bigmap', 'factory4_day', 'woods', 'interchange', 'shoreline', 'rezervbase', 'lighthouse', 'tarkovstreets', 'laboratory', 'sandbox', 'labyrinth')
  Write-CheckPass -Label 'GET /raidboard/api/story/index' -Detail 'SPT 4.1 mode (0 story chapters)'
}

foreach ($bannerMapId in $playableRaidMaps) {
  $bannerResp = Invoke-WebRequest -Uri "$trimmedBase/raidboard/assets/maps/$bannerMapId" -Method Get `
    -Headers $defaultHeaders -TimeoutSec $TimeoutSec -SkipCertificateCheck -SkipHttpErrorCheck
  Assert-Condition -Condition ([int]$bannerResp.StatusCode -eq 200 -and $bannerResp.RawContentLength -gt 0) -Message "Map banner /raidboard/assets/maps/$bannerMapId returned HTTP $([int]$bannerResp.StatusCode)."
}
Write-CheckPass -Label "GET /raidboard/assets/maps/* ($($playableRaidMaps.Count) playable banners)" -Detail "$($playableRaidMaps.Count)/$($playableRaidMaps.Count) HTTP 200"

# 5. GET /raidboard/api/index
$index = Invoke-JsonGet -PathAndQuery '/raidboard/api/index'
Assert-Condition -Condition ([string]$index.apiVersion -eq '1.1.0') -Message "/raidboard/api/index apiVersion was '$($index.apiVersion)', expected '1.1.0'."
$indexTradersCount = @($index.traders).Count
Assert-Condition -Condition ($indexTradersCount -gt 0) -Message '/raidboard/api/index traders array is empty.'

$allIndexedTasks = @($index.traders | ForEach-Object { @($_.tasks) })
$burningRubber = $allIndexedTasks | Where-Object { $_.taskId -eq '657315e270bb0b8dba00cc48' } | Select-Object -First 1
Assert-Condition -Condition ($null -ne $burningRubber) -Message 'Could not find Burning Rubber task in /raidboard/api/index.'

$burningNodes = Get-ObjectiveNodesRecursive -Nodes $burningRubber.objectives
$hasBurningVEx = @($burningNodes | Where-Object {
    $null -ne $_.PSObject.Properties['exitName'] -and $_.exitName -eq 'Sandbox_VExit'
  }).Count -gt 0
Assert-Condition -Condition $hasBurningVEx -Message 'Burning Rubber does not have an objective with exitName=Sandbox_VExit.'
Write-CheckPass -Label 'GET /raidboard/api/index' -Detail "apiVersion=1.1.0, traders=$indexTradersCount, Burning Rubber exitName=Sandbox_VExit"

$taskId = [string]$burningRubber.taskId
Assert-Condition -Condition (-not [string]::IsNullOrWhiteSpace($taskId)) -Message 'Burning Rubber is missing taskId.'
Assert-Condition -Condition (-not [string]::IsNullOrWhiteSpace([string]$meta.collectorTaskId)) -Message 'Metadata is missing collectorTaskId.'
$handbookIcon = $meta.itemHandbook.PSObject.Properties |
  ForEach-Object { $_.Value } |
  Where-Object { $null -ne $_.PSObject.Properties['iconUrl'] -and $_.iconUrl -like '/raidboard/assets/handbook/*' } |
  Select-Object -First 1
Assert-Condition -Condition ($null -ne $handbookIcon) -Message 'Metadata did not supply a handbook asset URL.'
$trader = $meta.traders | Where-Object {
  $null -ne $_.PSObject.Properties['avatarUrl'] -and $_.avatarUrl -like '/raidboard/assets/traders/?*'
} | Select-Object -First 1
Assert-Condition -Condition ($null -ne $trader) -Message 'Metadata did not supply a trader avatar URL.'
$imagePaths = @(
  "/raidboard/assets/tasks/$([Uri]::EscapeDataString($taskId))"
  [string]$trader.avatarUrl
  [string]$handbookIcon.iconUrl
  '/raidboard/assets/factions/usec'
  '/raidboard/assets/factions/bear'
  '/raidboard/assets/hideout/icon_hideout_unlocked.png'
)
foreach ($assetPath in $imagePaths) {
  $imageResp = Invoke-WebRequest -Uri "$trimmedBase$assetPath" -Method Get `
    -Headers $defaultHeaders -TimeoutSec $TimeoutSec -SkipCertificateCheck -SkipHttpErrorCheck
  Assert-Condition -Condition ([int]$imageResp.StatusCode -eq 200) -Message "GET $assetPath returned HTTP $([int]$imageResp.StatusCode), expected 200."
  $contentType = Get-ResponseHeaderValue -Response $imageResp -HeaderName 'Content-Type'
  Assert-Condition -Condition ($contentType -like 'image/*' -and $imageResp.RawContentLength -gt 0) -Message "GET $assetPath did not return an image."
  $imgEtag = Get-ResponseHeaderValue -Response $imageResp -HeaderName 'ETag'
  Assert-Condition -Condition (-not [string]::IsNullOrWhiteSpace($imgEtag) -and $imgEtag.StartsWith('W/"')) -Message "GET $assetPath did not emit a weak W/ ETag (got '$imgEtag')."
  Write-CheckPass -Label "GET $assetPath" -Detail "$contentType, ETag=$imgEtag"
}

$visibility = Invoke-JsonGet -PathAndQuery '/raidboard/api/settings/task-visibility'
Assert-Condition -Condition ($visibility.showArenaTasks -is [bool]) -Message 'Task visibility is missing the showArenaTasks boolean.'
$legacyVisibility = Invoke-JsonGet -PathAndQuery '/raidboard/api/settings/quest-visibility'
Assert-Condition -Condition ($legacyVisibility.showArenaTasks -eq $visibility.showArenaTasks) -Message 'Legacy visibility route returned a different showArenaTasks value.'
Write-CheckPass -Label 'GET /raidboard/api/settings/task-visibility' -Detail 'Primary and legacy routes return the same arena visibility'

$profiles = Invoke-JsonGet -PathAndQuery '/raidboard/api/profiles'
Assert-Condition -Condition ($profiles.profiles -is [array]) -Message 'Missing profiles array.'
if ($profiles.selectedProfileId) {
  Assert-Condition -Condition ($profiles.selectedProfileId -in $profiles.profiles.profileId) -Message 'Selected profile missing from profiles.'
}
Write-CheckPass -Label 'GET /raidboard/api/profiles' -Detail "profiles=$($profiles.profiles.Count)"

$locale = Invoke-JsonGet -PathAndQuery '/raidboard/api/settings/locale'
Assert-Condition -Condition ($locale.ok -eq $true -and $locale.currentLocaleCode -and $locale.currentLocaleCode -in $locale.availableLocaleCodes) -Message 'Invalid current locale or available locale list.'
Write-CheckPass -Label 'GET /raidboard/api/settings/locale' -Detail "locale=$($locale.currentLocaleCode)"

# 6. Unified /raidboard/api/versions and full and conditional checks across all 6 endpoints
$versionsDto = Invoke-JsonGet -PathAndQuery '/raidboard/api/versions'
Assert-Condition -Condition ([string]$versionsDto.apiVersion -eq '1.1.0') -Message "/raidboard/api/versions apiVersion was '$($versionsDto.apiVersion)', expected '1.1.0'."
Assert-Condition -Condition (-not [string]::IsNullOrWhiteSpace([string]$versionsDto.indexVersion)) -Message 'indexVersion is missing from /raidboard/api/versions.'
Assert-Condition -Condition (-not [string]::IsNullOrWhiteSpace([string]$versionsDto.statusVersion)) -Message 'statusVersion is missing from /raidboard/api/versions.'
Assert-Condition -Condition (-not [string]::IsNullOrWhiteSpace([string]$versionsDto.itemsVersion)) -Message 'itemsVersion is missing from /raidboard/api/versions.'
Assert-Condition -Condition (-not [string]::IsNullOrWhiteSpace([string]$versionsDto.hideoutVersion)) -Message 'hideoutVersion is missing from /raidboard/api/versions.'
Assert-Condition -Condition (-not [string]::IsNullOrWhiteSpace([string]$versionsDto.skillsVersion)) -Message 'skillsVersion is missing from /raidboard/api/versions.'
Assert-Condition -Condition (-not [string]::IsNullOrWhiteSpace([string]$versionsDto.achievementsVersion)) -Message 'achievementsVersion is missing from /raidboard/api/versions.'
Assert-Condition -Condition (-not [string]::IsNullOrWhiteSpace([string]$versionsDto.settingsVersion)) -Message 'settingsVersion is missing from /raidboard/api/versions.'
if ($hasStory) {
  Assert-Condition -Condition (-not [string]::IsNullOrWhiteSpace([string]$versionsDto.storyIndexVersion)) -Message 'storyIndexVersion is missing from /raidboard/api/versions.'
  Assert-Condition -Condition (-not [string]::IsNullOrWhiteSpace([string]$versionsDto.storyStatusVersion)) -Message 'storyStatusVersion is missing from /raidboard/api/versions.'
}
Write-CheckPass -Label 'GET /raidboard/api/versions' -Detail "apiVersion=1.1.0, profileId=$($versionsDto.profileId), settingsVersion=$($versionsDto.settingsVersion)"

if ($hasStory) {
  $storyStatusCond = Invoke-JsonGet -PathAndQuery ("/raidboard/api/story/status?knownStoryStatusVersion={0}" -f [Uri]::EscapeDataString([string]$versionsDto.storyStatusVersion))
  Assert-Condition -Condition ($null -ne $storyStatusCond.PSObject.Properties['unchanged'] -and $storyStatusCond.unchanged -eq $true) -Message '/raidboard/api/story/status did not return unchanged=true.'
  $storyStatusFull = Invoke-JsonGet -PathAndQuery '/raidboard/api/story/status'
  Assert-Condition -Condition ($storyStatusFull.apiVersion -eq '1.1.0' -and $storyStatusFull.chapters -is [array] -and $storyStatusFull.chapters.Count -gt 0) -Message '/raidboard/api/story/status expected apiVersion 1.1.0 and non-empty chapters.'
  Write-CheckPass -Label 'GET /raidboard/api/story/status conditional + full' -Detail "unchanged=true, chapters=$($storyStatusFull.chapters.Count)"
}
else {
  $storyStatusFull = Invoke-JsonGet -PathAndQuery '/raidboard/api/story/status'
  Assert-Condition -Condition ($storyStatusFull.apiVersion -eq '1.1.0' -and @($storyStatusFull.chapters).Count -eq 0) -Message '/raidboard/api/story/status expected apiVersion 1.1.0 and 0 chapters in SPT 4.1 mode.'
  Write-CheckPass -Label 'GET /raidboard/api/story/status' -Detail 'SPT 4.1 mode (0 chapters)'
}

$statusCond = Invoke-JsonGet -PathAndQuery ("/raidboard/api/status?knownStatusVersion={0}" -f [Uri]::EscapeDataString([string]$versionsDto.statusVersion))
Assert-Condition -Condition ([string]$statusCond.apiVersion -eq '1.1.0') -Message "/raidboard/api/status apiVersion was '$($statusCond.apiVersion)', expected '1.1.0'."
Assert-Condition -Condition ($null -ne $statusCond.PSObject.Properties['unchanged'] -and $statusCond.unchanged -eq $true) -Message '/raidboard/api/status did not return unchanged=true.'
$statusFull = Invoke-JsonGet -PathAndQuery '/raidboard/api/status'
Assert-Condition -Condition ($statusFull.apiVersion -eq '1.1.0' -and $statusFull.tasks -is [array] -and $statusFull.tasks.Count -gt 0) -Message '/raidboard/api/status expected apiVersion 1.1.0 and non-empty tasks.'
Write-CheckPass -Label 'GET /raidboard/api/status conditional + full' -Detail "unchanged=true, tasks=$($statusFull.tasks.Count)"

# Prestige icons share the same cached image ETag contract as the other assets.
$profilePrestige = $statusFull.profile.PSObject.Properties['prestige']
if ($profilePrestige -and $profilePrestige.Value) {
  $prestige = $profilePrestige.Value
  $icons = @(
    if ($prestige.PSObject.Properties['currentIconUrl']) { $prestige.currentIconUrl }
    if ($prestige.PSObject.Properties['nextTier'] -and $prestige.nextTier) { $prestige.nextTier }
    if ($prestige.PSObject.Properties['allTiers']) { $prestige.allTiers }
  ) | ForEach-Object {
    if ($_ -is [string]) { $_ }
    elseif ($null -ne $_ -and $_.PSObject.Properties['iconUrl']) { $_.iconUrl }
  } | Where-Object { $_ } | Sort-Object -Unique
  foreach ($icon in $icons) {
    Assert-Condition -Condition ($icon -like '/raidboard/assets/prestige/?*') -Message "Unexpected prestige URL '$icon'."
    $response = Invoke-WebRequest -Uri "$trimmedBase$icon" -Method Get -Headers $defaultHeaders -TimeoutSec $TimeoutSec -SkipCertificateCheck -SkipHttpErrorCheck
    $type = Get-ResponseHeaderValue -Response $response -HeaderName 'Content-Type'
    Assert-Condition -Condition ($response.StatusCode -eq 200 -and $type -like 'image/*' -and $response.RawContentLength -gt 0) -Message "GET $icon did not return an image."
    $prestigeEtag = Get-ResponseHeaderValue -Response $response -HeaderName 'ETag'
    Assert-Condition -Condition (-not [string]::IsNullOrWhiteSpace($prestigeEtag) -and $prestigeEtag.StartsWith('W/"')) -Message "GET $icon did not emit a weak W/ ETag (got '$prestigeEtag')."
    Write-CheckPass -Label "GET $icon" -Detail "$type, ETag=$prestigeEtag"
  }
}

$itemsCond = Invoke-JsonGet -PathAndQuery ("/raidboard/api/items?knownItemsVersion={0}" -f [Uri]::EscapeDataString([string]$versionsDto.itemsVersion))
Assert-Condition -Condition ([string]$itemsCond.apiVersion -eq '1.1.0') -Message "/raidboard/api/items?knownItemsVersion apiVersion was '$($itemsCond.apiVersion)', expected '1.1.0'."
Assert-Condition -Condition ($null -ne $itemsCond.PSObject.Properties['unchanged'] -and $itemsCond.unchanged -eq $true) -Message '/raidboard/api/items did not return unchanged=true.'
$itemsFull = Invoke-JsonGet -PathAndQuery '/raidboard/api/items'
Assert-Condition -Condition ([string]$itemsFull.apiVersion -eq '1.1.0') -Message "/raidboard/api/items apiVersion was '$($itemsFull.apiVersion)', expected '1.1.0'."
Assert-Condition -Condition ([int]$itemsFull.trackedTemplateCount -gt 0) -Message '/raidboard/api/items trackedTemplateCount is 0.'
Write-CheckPass -Label 'GET /raidboard/api/items conditional + full' -Detail "apiVersion=1.1.0, unchanged=true, trackedTemplateCount=$($itemsFull.trackedTemplateCount)"

$hideoutCond = Invoke-JsonGet -PathAndQuery ("/raidboard/api/hideout?knownHideoutVersion={0}" -f [Uri]::EscapeDataString([string]$versionsDto.hideoutVersion))
Assert-Condition -Condition ([string]$hideoutCond.apiVersion -eq '1.1.0') -Message "/raidboard/api/hideout apiVersion was '$($hideoutCond.apiVersion)', expected '1.1.0'."
Assert-Condition -Condition ($null -ne $hideoutCond.PSObject.Properties['unchanged'] -and $hideoutCond.unchanged -eq $true) -Message '/raidboard/api/hideout did not return unchanged=true.'
$hideoutFull = Invoke-JsonGet -PathAndQuery '/raidboard/api/hideout'
Assert-Condition -Condition ($hideoutFull.apiVersion -eq '1.1.0' -and $hideoutFull.areas -is [array] -and $hideoutFull.areas.Count -gt 0) -Message '/raidboard/api/hideout expected apiVersion 1.1.0 and non-empty areas.'
Write-CheckPass -Label 'GET /raidboard/api/hideout conditional + full' -Detail "unchanged=true, areas=$($hideoutFull.areas.Count)"

$skillsCond = Invoke-JsonGet -PathAndQuery ("/raidboard/api/skills?knownSkillsVersion={0}" -f [Uri]::EscapeDataString([string]$versionsDto.skillsVersion))
Assert-Condition -Condition ([string]$skillsCond.apiVersion -eq '1.1.0') -Message "/raidboard/api/skills apiVersion was '$($skillsCond.apiVersion)', expected '1.1.0'."
Assert-Condition -Condition ($null -ne $skillsCond.PSObject.Properties['unchanged'] -and $skillsCond.unchanged -eq $true) -Message '/raidboard/api/skills did not return unchanged=true.'
$skillsFull = Invoke-JsonGet -PathAndQuery '/raidboard/api/skills'
Assert-Condition -Condition ($skillsFull.apiVersion -eq '1.1.0' -and $skillsFull.groups -is [array] -and $skillsFull.groups.Count -gt 0) -Message '/raidboard/api/skills expected apiVersion 1.1.0 and non-empty groups.'
Write-CheckPass -Label 'GET /raidboard/api/skills conditional + full' -Detail "unchanged=true, groups=$($skillsFull.groups.Count)"

$achCond = Invoke-JsonGet -PathAndQuery ("/raidboard/api/achievements?knownAchievementsVersion={0}" -f [Uri]::EscapeDataString([string]$versionsDto.achievementsVersion))
Assert-Condition -Condition ([string]$achCond.apiVersion -eq '1.1.0') -Message "/raidboard/api/achievements?knownAchievementsVersion apiVersion was '$($achCond.apiVersion)', expected '1.1.0'."
Assert-Condition -Condition ($null -ne $achCond.PSObject.Properties['unchanged'] -and $achCond.unchanged -eq $true) -Message '/raidboard/api/achievements did not return unchanged=true.'
$achFull = Invoke-JsonGet -PathAndQuery '/raidboard/api/achievements'
Assert-Condition -Condition ([string]$achFull.apiVersion -eq '1.1.0') -Message "/raidboard/api/achievements apiVersion was '$($achFull.apiVersion)', expected '1.1.0'."
Assert-Condition -Condition ($null -ne $achFull.summary -and [int]$achFull.summary.total -gt 0) -Message '/raidboard/api/achievements summary.total is 0.'
Write-CheckPass -Label 'GET /raidboard/api/achievements conditional + full' -Detail "apiVersion=1.1.0, unchanged=true, total=$($achFull.summary.total)"

# 7. /raidboard/api/settings/pins & notes round-trips (when a profile exists)
$profileId = [string]$versionsDto.profileId
if ([string]::IsNullOrWhiteSpace($profileId)) {
  Write-Host '[SKIP] Profile-scoped pins/notes round-trip checks (no profile present on server)' -ForegroundColor Yellow
}
else {
  $encodedProfileId = [Uri]::EscapeDataString($profileId)
  $pinsQuery = "/raidboard/api/settings/pins?profileId=$encodedProfileId"
  $origPins = Invoke-JsonGet -PathAndQuery $pinsQuery
  Assert-Condition -Condition ($origPins.ok -eq $true -and $origPins.profileId -ceq $profileId) -Message 'Could not capture pins for the test profile.'
  # Posting even empty lists creates a profile entry that the API cannot remove.
  if ($origPins.initialized -eq $false) {
    Write-Host '[SKIP] Pins round-trip to preserve uninitialized pins' -ForegroundColor Yellow
  }
  else {
    $origTaskIds = ConvertTo-StringArray -Value $origPins.pinnedTaskIds
    $origHideoutTargets = ConvertTo-StringArray -Value $origPins.pinnedHideoutTargets
    $origCraftIds = ConvertTo-StringArray -Value $origPins.pinnedCraftIds
    $origItemTpls = ConvertTo-StringArray -Value $origPins.pinnedItemTpls

    try {
      $testPayload = @{
        profileId            = $profileId
        pinnedTaskIds        = @('smoke_q')
        pinnedHideoutTargets = @('1:1')
        pinnedCraftIds       = @('smoke_c')
        pinnedItemTpls       = @('smoke_item')
      }
      $postPinsResp = Invoke-JsonPost -PathAndQuery '/raidboard/api/settings/pins' -BodyObject $testPayload
      Assert-Condition -Condition ($null -ne $postPinsResp.PSObject.Properties['ok'] -and $postPinsResp.ok -eq $true) -Message 'POST /raidboard/api/settings/pins did not return ok=true.'

      $roundTripPins = Invoke-JsonGet -PathAndQuery $pinsQuery
      Assert-Condition -Condition ('smoke_q' -in @($roundTripPins.pinnedTaskIds)) -Message 'pinnedTaskIds round-trip did not contain smoke_q.'
      Assert-Condition -Condition ('1:1' -in @($roundTripPins.pinnedHideoutTargets)) -Message 'pinnedHideoutTargets round-trip did not contain 1:1.'
      Assert-Condition -Condition ('smoke_c' -in @($roundTripPins.pinnedCraftIds)) -Message 'pinnedCraftIds round-trip did not contain smoke_c.'
      Assert-Condition -Condition ('smoke_item' -in @($roundTripPins.pinnedItemTpls)) -Message 'pinnedItemTpls round-trip did not contain smoke_item.'
      Write-CheckPass -Label 'GET/POST /raidboard/api/settings/pins round-trip' -Detail "profileId=$profileId"
    }
    finally {
      $restorePayload = @{
        profileId            = $profileId
        pinnedTaskIds        = @($origTaskIds)
        pinnedHideoutTargets = @($origHideoutTargets)
        pinnedCraftIds       = @($origCraftIds)
        pinnedItemTpls       = @($origItemTpls)
      }
      $restoreResp = Invoke-JsonPost -PathAndQuery '/raidboard/api/settings/pins' -BodyObject $restorePayload
      Assert-Condition -Condition ($restoreResp.ok -eq $true -and $restoreResp.profileId -ceq $profileId) -Message 'Failed to restore original pins for the test profile.'
    }
    Write-CheckPass -Label 'POST /raidboard/api/settings/pins restore' -Detail 'original pins restored'
  }

  # 7b. /raidboard/api/settings/notes round-trip with single-note cleanup
  $notesQuery = "/raidboard/api/settings/notes?profileId=$encodedProfileId"
  $origNotes = Invoke-JsonGet -PathAndQuery $notesQuery
  Assert-Condition -Condition ($origNotes.ok -eq $true -and $origNotes.profileId -ceq $profileId) -Message 'Could not capture notes for the test profile.'
  # Posting and clearing a note creates a profile entry that the API cannot remove.
  if ($origNotes.initialized -eq $false) {
    Write-Host '[SKIP] Notes round-trip to preserve uninitialized notes' -ForegroundColor Yellow
  }
  else {
    $noteTaskId = 'smoke_note_q'
    $originalNote = $null
    if ($null -ne $origNotes.notes) {
      $entries = @($origNotes.notes.PSObject.Properties)
      $entry = $origNotes.notes.PSObject.Properties[$noteTaskId]
      if ($null -eq $entry -and $entries.Count -ge 500) {
        $entry = $entries[0]
      }

      if ($null -ne $entry) {
        $noteTaskId = $entry.Name
        $originalNote = [string]$entry.Value
      }
    }

    try {
      $testNote = "Smoke check $([guid]::NewGuid())"
      $notePayload = @{
        profileId = $profileId
        taskId    = $noteTaskId
        note      = $testNote
      }

      $postNoteResp = Invoke-JsonPost -PathAndQuery '/raidboard/api/settings/notes' -BodyObject $notePayload
      Assert-Condition -Condition ($null -ne $postNoteResp.PSObject.Properties['ok'] -and $postNoteResp.ok -eq $true) -Message 'POST /raidboard/api/settings/notes did not return ok=true.'

      $roundTripNotes = Invoke-JsonGet -PathAndQuery $notesQuery
      $savedNote = $roundTripNotes.notes.PSObject.Properties[$noteTaskId]
      Assert-Condition -Condition ($null -ne $savedNote -and $savedNote.Value -ceq $testNote) -Message 'Notes round-trip did not contain the test note.'
      Write-CheckPass -Label 'GET/POST /raidboard/api/settings/notes round-trip' -Detail "profileId=$profileId"
    }
    finally {
      $restoreNotesPayload = @{
        profileId = $profileId
        taskId    = $noteTaskId
        note      = $originalNote
      }

      $restoreNotesResp = Invoke-JsonPost -PathAndQuery '/raidboard/api/settings/notes' -BodyObject $restoreNotesPayload
      Assert-Condition -Condition ($restoreNotesResp.ok -eq $true -and $restoreNotesResp.profileId -ceq $profileId) -Message 'Failed to restore the original note for the test profile.'
    }
    Write-CheckPass -Label 'POST /raidboard/api/settings/notes restore' -Detail 'original notes restored'
  }
}

# 8. Optional admin rebuild + status polling
if ($SkipRebuild) {
  Write-Host '[SKIP] POST /raidboard/api/admin/rebuild (-SkipRebuild specified)' -ForegroundColor Yellow
}
else {
  $rebuildResp = Invoke-JsonPost -PathAndQuery '/raidboard/api/admin/rebuild'
  Assert-Condition -Condition ($null -ne $rebuildResp.PSObject.Properties['ok'] -and $rebuildResp.ok -eq $true) -Message 'POST /raidboard/api/admin/rebuild did not return ok=true.'

  $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
  $ready = $false
  $lastState = ''
  while ($stopwatch.Elapsed.TotalSeconds -le 15) {
    $statusResp = Invoke-JsonGet -PathAndQuery '/raidboard/api/admin/rebuild/status'
    Assert-Condition -Condition ($null -ne $statusResp.PSObject.Properties['ok'] -and $statusResp.ok -eq $true) -Message 'GET /raidboard/api/admin/rebuild/status did not return ok=true.'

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
  Write-CheckPass -Label 'POST /raidboard/api/admin/rebuild + status' -Detail ("Ready in {0:N2}s" -f $stopwatch.Elapsed.TotalSeconds)
}

Write-Host ("All {0} live-server smoke checks passed." -f $passedCount) -ForegroundColor Green
