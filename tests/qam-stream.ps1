$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$target = Join-Path $root '源码\src\MaxTool.App\MaxTool.App\QamWindow.cs'
if (-not (Test-Path -LiteralPath $target)) {
    throw "Missing target file: $target"
}

$src = Get-Content -LiteralPath $target -Raw -Encoding UTF8
$passed = 0
$failed = 0

function Assert-Check {
    param([string]$Name, [bool]$Condition, [string]$Detail = '')
    if ($Condition) {
        $script:passed++
        Write-Host "[PASS] $Name"
    } else {
        $script:failed++
        Write-Host "[FAIL] $Name $Detail" -ForegroundColor Red
    }
}

$idxStart = $src.IndexOf('private static async Task<bool?> IsLikelySolidBlankSurfaceAsync(CoreWebView2 core)')
$idxEnd = $src.IndexOf('internal Task<bool> RecoverBrowserViewOnlyAsync()')
Assert-Check 'Located IsLikelySolidBlankSurfaceAsync method block' ($idxStart -gt 0 -and $idxEnd -gt $idxStart)
if ($idxStart -le 0 -or $idxEnd -le $idxStart) {
    Write-Host "qam-stream: passed=$passed failed=$failed (slice anchor missing, aborting to prevent false green)" -ForegroundColor Red
    exit 1
}
$block = $src.Substring($idxStart, $idxEnd - $idxStart)

# 1. Stream is NOT wrapped in using (no premature dispose on timeout)
Assert-Check 'MemoryStream is not declared with using statement' (-not $block.Contains('using MemoryStream ms = new MemoryStream();'))
Assert-Check 'Timeout defers stream disposal until captureTask completes' ($block.Contains('catch (TimeoutException)') -and $block.Contains('deferredCleanup = true;') -and $block.Contains('captureTask.ContinueWith('))

# 2. Exception observation on timed-out background task
Assert-Check 'Timed-out continuation observes captureTask Exception' ($block.Contains('_ = t.Exception;'))

# 3. Per-view concurrency pileup prevention
Assert-Check 'Uses per-view CaptureGate in-flight guard' ($block.Contains('BlankSurfaceGates.GetValue(core') -and $block.Contains('Interlocked.CompareExchange(ref gate.Busy, 1, 0) != 0'))
Assert-Check 'Resets per-view gate in finally and continuation' (([regex]::Matches($block, 'Interlocked\.Exchange\(ref gate\.Busy, 0\)')).Count -ge 2)

# 4. PNG decoding offloaded to background thread
Assert-Check 'Copies stream bytes and decodes on Task.Run' ($block.Contains('byte[] pngBytes = ms.ToArray();') -and $block.Contains('Task.Run(() => AnalyzeSolidBlankPng(pngBytes))'))
Assert-Check 'AnalyzeSolidBlankPng decodes from copied read-only bytes' ($block.Contains('new MemoryStream(pngBytes, writable: false)'))

# 5. Does not alter focus
Assert-Check 'Screenshot check does not call Activate or Focus' (-not $block.Contains('Activate(') -and -not $block.Contains('.Focus('))

Write-Host "qam-stream: passed=$passed failed=$failed"
if ($failed -gt 0) { exit 1 }
