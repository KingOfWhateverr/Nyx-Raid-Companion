<#
.SYNOPSIS
  Fetch an SPT endpoint and print JSON.

.DESCRIPTION
  QuestBoard endpoints are expected to return plain JSON.
  Many built-in SPT endpoints return a zlib-wrapped body without Content-Encoding.
  This helper handles both:
    - If the body already looks like JSON, it prints it.
    - Otherwise, it strips the zlib header and inflates the deflate payload.
#>

param(
  [string]$Url = "https://127.0.0.1:6969/questboard/api/v1/index",
  [int]$Lines = 80
)

$ErrorActionPreference = "Stop"

$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = "curl.exe"
$psi.Arguments = "-k -s $Url"
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError  = $true
$psi.UseShellExecute = $false
$psi.CreateNoWindow  = $true

$p  = New-Object System.Diagnostics.Process
$p.StartInfo = $psi
$null = $p.Start()

$ms = New-Object IO.MemoryStream
$p.StandardOutput.BaseStream.CopyTo($ms)
$stderr = $p.StandardError.ReadToEnd()
$p.WaitForExit()

if ($p.ExitCode -ne 0) {
  throw "curl failed (exit $($p.ExitCode)): $stderr"
}

$bytes = $ms.ToArray()

# Fast path: some endpoints (e.g. QuestBoard) return plain UTF-8 JSON.
try {
  $plain = [Text.Encoding]::UTF8.GetString($bytes)
  $trim = $plain.TrimStart()
  if ($trim.Length -gt 0 -and ($trim[0] -eq '{' -or $trim[0] -eq '[')) {
    ($plain -split "`n" | Select-Object -First $Lines) -join "`n" | Write-Output
    exit 0
  }
} catch {
  # Not valid UTF-8 (likely compressed). Fall through.
}

# zlib wrapper (RFC1950): 2-byte header + deflate payload (+ adler32 trailer)
$msIn = New-Object IO.MemoryStream(,$bytes)
$null = $msIn.ReadByte()  # CMF
$null = $msIn.ReadByte()  # FLG

$ds   = New-Object IO.Compression.DeflateStream($msIn, [IO.Compression.CompressionMode]::Decompress)
$sr   = New-Object IO.StreamReader($ds, [Text.Encoding]::UTF8)
$text = $sr.ReadToEnd()

$sr.Dispose()
$ds.Dispose()
$msIn.Dispose()
$ms.Dispose()
$p.Dispose()

$text -split "`n" | Select-Object -First $Lines
