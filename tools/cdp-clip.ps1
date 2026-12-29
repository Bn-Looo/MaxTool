param([string]$Out = "C:\DSH工作区\tmp\shot.png", [int]$ClipY = 0, [int]$ClipH = 0, [int]$ClipX = 0, [int]$ClipW = 0, [double]$Scale = 1)
$ErrorActionPreference = 'Stop'
$targets = Invoke-RestMethod "http://127.0.0.1:9222/json/list" -TimeoutSec 5
$target = $targets | Where-Object { $_.url -like "*mode=console*" -and $_.type -eq "page" } | Select-Object -First 1
$ws = [System.Net.WebSockets.ClientWebSocket]::new()
$ct = [System.Threading.CancellationToken]::None
if (-not $ws.ConnectAsync([Uri]$target.webSocketDebuggerUrl, $ct).Wait(5000)) { throw "connect timeout" }
function Send-Cmd([int]$id, [string]$method, $paramsObj) {
  $payload = @{ id = $id; method = $method; params = $paramsObj } | ConvertTo-Json -Depth 10 -Compress
  $bytes = [System.Text.Encoding]::UTF8.GetBytes($payload)
  if (-not $ws.SendAsync([ArraySegment[byte]]::new($bytes), [System.Net.WebSockets.WebSocketMessageType]::Text, $true, $ct).Wait(5000)) { throw "send timeout $method" }
}
function Recv-Id([int]$id, [int]$timeoutMs = 30000) {
  $deadline = (Get-Date).AddMilliseconds($timeoutMs)
  while ((Get-Date) -lt $deadline) {
    $sb = [System.Text.StringBuilder]::new()
    $done = $false
    while (-not $done) {
      $buf = New-Object byte[] 262144
      try { $t = $ws.ReceiveAsync([ArraySegment[byte]]::new($buf), $ct) } catch { throw "recv throw: $($_.Exception.Message)" }
      if (-not $t.Wait(5000)) { throw "recv inner timeout" }
      if ($t.IsFaulted) { throw ("recv fault: " + $t.Exception.InnerException.Message) }
      $r = $t.Result
      [void]$sb.Append([System.Text.Encoding]::UTF8.GetString($buf, 0, $r.Count))
      $done = $r.EndOfMessage
    }
    $txt = $sb.ToString()
    if ($txt.Length -lt 3) { continue }
    try { $obj = $txt | ConvertFrom-Json } catch { continue }
    if ($obj.id -eq $id) { return $obj }
  }
  throw "recv timeout for id $id"
}
$p = @{ format = "png" }
if ($ClipH -gt 0) {
  $cx = 0; $cw = 1508; $sc = 1
  if ($PSBoundParameters.ContainsKey('ClipX')) { $cx = $ClipX }
  if ($PSBoundParameters.ContainsKey('ClipW')) { $cw = $ClipW }
  if ($PSBoundParameters.ContainsKey('Scale')) { $sc = $Scale }
  $p.clip = @{ x = $cx; y = $ClipY; width = $cw; height = $ClipH; scale = $sc }
  $p.captureBeyondViewport = $true
}
Send-Cmd 1 "Page.captureScreenshot" $p
$r = Recv-Id 1 30000
if ($r.error) { throw ("cdp error: " + ($r.error | ConvertTo-Json -Compress)) }
[System.IO.File]::WriteAllBytes($Out, [Convert]::FromBase64String($r.result.data))
Write-Output ("saved " + $Out + " " + (Get-Item $Out).Length)
$ws.Dispose()
