param([string]$TargetUrlMatch = "mode=console")
$ErrorActionPreference = "Stop"
$targets = Invoke-RestMethod "http://127.0.0.1:9222/json/list" -TimeoutSec 5
$target = $targets | Where-Object { $_.url -like "*$TargetUrlMatch*" -and $_.type -eq "page" } | Select-Object -First 1
if (-not $target) { throw "找不到目标页: $TargetUrlMatch" }

$ws = [System.Net.WebSockets.ClientWebSocket]::new()
$ct = [System.Threading.CancellationToken]::None
$ws.ConnectAsync([Uri]$target.webSocketDebuggerUrl, $ct).Wait(5000) | Out-Null
$script:msgId = 0
function Invoke-Cdp([string]$method, $paramsObj) {
  $script:msgId++
  $id = $script:msgId
  $payload = @{ id = $id; method = $method; params = $paramsObj } | ConvertTo-Json -Depth 10 -Compress
  $bytes = [System.Text.Encoding]::UTF8.GetBytes($payload)
  $ws.SendAsync([ArraySegment[byte]]::new($bytes), [System.Net.WebSockets.WebSocketMessageType]::Text, $true, $ct).Wait(5000) | Out-Null
  while ($true) {
    $buf = New-Object byte[] 524288
    $sb = [System.Text.StringBuilder]::new()
    do {
      $seg = [ArraySegment[byte]]::new($buf)
      $res = $ws.ReceiveAsync($seg, $ct)
      if (-not $res.Wait(10000)) { throw "CDP 响应超时: $method" }
      $r = $res.Result
      [void]$sb.Append([System.Text.Encoding]::UTF8.GetString($buf, 0, $r.Count))
    } while (-not $r.EndOfMessage)
    $obj = $sb.ToString() | ConvertFrom-Json
    if ($obj.id -eq $id) { return $obj }
  }
}
function Eval([string]$expr) {
  $r = Invoke-Cdp "Runtime.evaluate" @{ expression = $expr; returnByValue = $true; awaitPromise = $true }
  if ($r.result.exceptionDetails) { return "ERR: " + $r.result.exceptionDetails.exception.description }
  return $r.result.result.value
}

$rect = Eval "(()=>{const e=document.getElementById('cpuFreqAcVal');if(!e)return null;const r=e.getBoundingClientRect();return JSON.stringify({x:r.left+r.width/2,y:r.top+r.height/2,w:r.width,h:r.height})})()"
Write-Output "RECT: $rect"
$o = $rect | ConvertFrom-Json
$x = [double]$o.x; $y = [double]$o.y

function Probe([string]$tag) {
  $v = Eval "JSON.stringify({tag:'$tag',active:(document.activeElement&&(document.activeElement.id||document.activeElement.tagName||'')),acHtml:document.getElementById('cpuFreqAcVal')?document.getElementById('cpuFreqAcVal').innerHTML.slice(0,200):null,acText:document.getElementById('cpuFreqAcVal')?document.getElementById('cpuFreqAcVal').textContent:null,editing:document.getElementById('cpuFreqAcVal')?document.getElementById('cpuFreqAcVal').dataset.editing:null,numEditing:document.getElementById('cpuFreqAcVal')?document.getElementById('cpuFreqAcVal').dataset.numEditing:null,inputs:document.querySelectorAll('#cpuFreqAcVal input').length})"
  Write-Output $v
}

Invoke-Cdp "Input.dispatchMouseEvent" @{ type = "mouseMoved"; x = $x; y = $y; button = "none"; clickCount = 0 } | Out-Null
Invoke-Cdp "Input.dispatchMouseEvent" @{ type = "mousePressed"; x = $x; y = $y; button = "left"; clickCount = 1 } | Out-Null
Invoke-Cdp "Input.dispatchMouseEvent" @{ type = "mouseReleased"; x = $x; y = $y; button = "left"; clickCount = 1 } | Out-Null
Start-Sleep -Milliseconds 30;  Probe "t+30ms"
Start-Sleep -Milliseconds 120; Probe "t+150ms"
Start-Sleep -Milliseconds 400; Probe "t+550ms"
Start-Sleep -Milliseconds 800; Probe "t+1350ms"
$ws.Dispose()
