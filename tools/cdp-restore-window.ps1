param([int]$X = 780, [int]$Y = 20)
$ErrorActionPreference = 'Stop'
$j = Invoke-RestMethod 'http://127.0.0.1:9222/json' -TimeoutSec 5
$t = $j | Where-Object { $_.type -eq 'page' -and $_.url -like '*mode=console*' } | Select-Object -First 1
function New-Ws { $w = [System.Net.WebSockets.ClientWebSocket]::new(); $w.ConnectAsync([Uri]$t.webSocketDebuggerUrl, [Threading.CancellationToken]::None).GetAwaiter().GetResult() | Out-Null; $w }
function Send-Recv($w, $obj, $bufSize = 524288) {
  $p = $obj | ConvertTo-Json -Depth 8 -Compress
  $b = [Text.Encoding]::UTF8.GetBytes($p)
  $w.SendAsync([ArraySegment[byte]]::new($b), [System.Net.WebSockets.WebSocketMessageType]::Text, $true, [Threading.CancellationToken]::None).GetAwaiter().GetResult() | Out-Null
  $buf = New-Object byte[] $bufSize
  $sb = [Text.StringBuilder]::new()
  do { $r = $w.ReceiveAsync([ArraySegment[byte]]::new($buf), [Threading.CancellationToken]::None).GetAwaiter().GetResult(); [void]$sb.Append([Text.Encoding]::UTF8.GetString($buf, 0, $r.Count)) } while (-not $r.EndOfMessage)
  $sb.ToString() | ConvertFrom-Json
}
$w = New-Ws
$id = 0
function Eval($expr) {
  $script:id++
  $r = Send-Recv $w @{ id = $script:id; method = 'Runtime.evaluate'; params = @{ expression = $expr; returnByValue = $true; awaitPromise = $true } }
  if ($r.result.exceptionDetails) { "EXC: " + $r.result.exceptionDetails.text; return $null }
  $r.result.result.value
}
$state = "(function(){return JSON.stringify({vw:innerWidth,vh:innerHeight,aw:screen.availWidth});})()"
"now    : " + (Eval $state)
$isFs = Eval "innerWidth >= screen.availWidth"
if ($isFs -eq $true) {
  foreach ($n in 1,2) {
    $script:id++
    Send-Recv $w @{ id = $script:id; method = 'Input.dispatchMouseEvent'; params = @{ type = 'mousePressed'; x = $X; y = $Y; button = 'left'; clickCount = $n } } | Out-Null
    $script:id++
    Send-Recv $w @{ id = $script:id; method = 'Input.dispatchMouseEvent'; params = @{ type = 'mouseReleased'; x = $X; y = $Y; button = 'left'; clickCount = $n } } | Out-Null
  }
  Start-Sleep -Milliseconds 1500
  "exit fs: " + (Eval $state)
}
Eval "document.querySelector('[data-win-size=`"default`"]')?.click(); 'clicked'"
Start-Sleep -Milliseconds 1500
"default: " + (Eval $state)
"(icon) : " + (Eval "document.getElementById('btnFullscreen').querySelectorAll('rect').length + '/' + document.getElementById('btnFullscreen').title")
$w.Dispose()
