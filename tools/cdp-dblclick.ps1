param([int]$X = 1050, [int]$Y = 30)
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
  $r.result.result.value
}
function DblClick() {
  foreach ($n in 1,2) {
    $script:id++
    Send-Recv $w @{ id = $script:id; method = 'Input.dispatchMouseEvent'; params = @{ type = 'mousePressed'; x = $X; y = $Y; button = 'left'; clickCount = $n } } | Out-Null
    $script:id++
    Send-Recv $w @{ id = $script:id; method = 'Input.dispatchMouseEvent'; params = @{ type = 'mouseReleased'; x = $X; y = $Y; button = 'left'; clickCount = $n } } | Out-Null
  }
}
$state = "(function(){const b=document.getElementById('btnFullscreen');return JSON.stringify({vw:innerWidth,vh:innerHeight,sw:screen.width,aw:screen.availWidth,rects:b.querySelectorAll('rect').length,title:b.title});})()"
"before : " + (Eval $state)
DblClick
Start-Sleep -Milliseconds 1500
"full   : " + (Eval $state)
DblClick
Start-Sleep -Milliseconds 1500
"back   : " + (Eval $state)
$w.Dispose()
