param([string]$TargetUrlMatch = "mode=console")
$ErrorActionPreference = "Stop"
$targets = Invoke-RestMethod "http://127.0.0.1:9222/json/list" -TimeoutSec 5
$target = $targets | Where-Object { $_.url -like "*$TargetUrlMatch*" -and $_.type -eq "page" } | Select-Object -First 1
if (-not $target) { throw "找不到目标页: $TargetUrlMatch" }
$ws = [System.Net.WebSockets.ClientWebSocket]::new()
$ct = [System.Threading.CancellationToken]::None
$ws.ConnectAsync([Uri]$target.webSocketDebuggerUrl, $ct).Wait(5000) | Out-Null
$script:msgId = 1
function Invoke-Cdp([string]$method, $paramsObj) {
  $script:msgId++
  $id = $script:msgId
  $payload = @{ id = $id; method = $method; params = $paramsObj } | ConvertTo-Json -Depth 10 -Compress
  $bytes = [System.Text.Encoding]::UTF8.GetBytes($payload)
  $ws.SendAsync([ArraySegment[byte]]::new($bytes), [System.Net.WebSockets.WebSocketMessageType]::Text, $true, $ct).Wait(5000) | Out-Null
  while ($true) {
    $buf = New-Object byte[] 1048576
    $sb = [System.Text.StringBuilder]::new()
    do {
      $res = $ws.ReceiveAsync([ArraySegment[byte]]::new($buf), $ct)
      if (-not $res.Wait(15000)) { throw "CDP 响应超时: $method" }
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
function ClickHost() {
  $rect = Eval "(()=>{const e=document.getElementById('cpuFreqAcVal');const r=e.getBoundingClientRect();return JSON.stringify({x:r.left+r.width/2,y:r.top+r.height/2})})()"
  $o = $rect | ConvertFrom-Json
  Invoke-Cdp "Input.dispatchMouseEvent" @{ type = "mouseMoved"; x = [double]$o.x; y = [double]$o.y; button = "none"; clickCount = 0 } | Out-Null
  Invoke-Cdp "Input.dispatchMouseEvent" @{ type = "mousePressed"; x = [double]$o.x; y = [double]$o.y; button = "left"; clickCount = 1 } | Out-Null
  Invoke-Cdp "Input.dispatchMouseEvent" @{ type = "mouseReleased"; x = [double]$o.x; y = [double]$o.y; button = "left"; clickCount = 1 } | Out-Null
  Start-Sleep -Milliseconds 500
}
$state = '(()=>{const f=document.querySelector("input.num-floating-input");const h=document.getElementById("cpuFreqAcVal");return JSON.stringify({floatCount:document.querySelectorAll("input.num-floating-input").length,active:document.activeElement?document.activeElement.className||document.activeElement.tagName:"none",floatVal:f?f.value:null,hostText:h?h.textContent.trim():"no-host",hostVis:h?h.style.visibility:"",hostEditing:h?h.dataset.editing:"",toast:(()=>{const t=document.querySelector(".toast,.toast-item");return t?t.textContent.trim().slice(0,40):""})()})})()'

Write-Output "=== 1) Esc 取消 ==="
ClickHost
Write-Output ("opened: " + (Eval $state))
Invoke-Cdp "Input.dispatchKeyEvent" @{ type = "keyDown"; key = "Escape"; code = "Escape"; windowsVirtualKeyCode = 27 } | Out-Null
Invoke-Cdp "Input.dispatchKeyEvent" @{ type = "keyUp"; key = "Escape"; code = "Escape"; windowsVirtualKeyCode = 27 } | Out-Null
Start-Sleep -Milliseconds 500
Write-Output ("afterEsc: " + (Eval $state))

Write-Output "=== 2) 回车提交同值（不改频率） ==="
$before = Eval "(()=>{const h=document.getElementById('cpuFreqAcVal');return h?h.textContent.trim():'no-host'})()"
ClickHost
Write-Output ("opened: " + (Eval $state))
Invoke-Cdp "Input.dispatchKeyEvent" @{ type = "keyDown"; key = "Enter"; code = "Enter"; windowsVirtualKeyCode = 13 } | Out-Null
Invoke-Cdp "Input.dispatchKeyEvent" @{ type = "keyUp"; key = "Enter"; code = "Enter"; windowsVirtualKeyCode = 13 } | Out-Null
Start-Sleep -Milliseconds 900
Write-Output ("before/after: '$before' -> " + (Eval $state))

Write-Output "=== 3) 点击别处失焦提交 ==="
ClickHost
$null = Eval "(()=>{const b=document.querySelector('.tab-btn[data-nav]:not(.active)');if(b)b.click();return 1})()"
Start-Sleep -Milliseconds 800
Write-Output ("afterBlurTabSwitch: " + (Eval $state))
$null = Eval "(()=>{const b=document.querySelector('.tab-btn[data-nav=handheld]');if(b)b.click();return 1})()"
Start-Sleep -Milliseconds 600
Write-Output ("backToHandheld: " + (Eval $state))
$ws.Dispose()
