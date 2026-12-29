param([string]$TargetUrlMatch = "mode=console", [string]$TypeValue = "", [string]$Tab = "handheld")
$ErrorActionPreference = "Stop"
$targets = Invoke-RestMethod "http://127.0.0.1:9222/json/list" -TimeoutSec 5
$target = $targets | Where-Object { $_.url -like "*$TargetUrlMatch*" -and $_.type -eq "page" } | Select-Object -First 1
if (-not $target) { throw "找不到目标页: $TargetUrlMatch" }
$ws = [System.Net.WebSockets.ClientWebSocket]::new()
$ct = [System.Threading.CancellationToken]::None
$ws.ConnectAsync([Uri]$target.webSocketDebuggerUrl, $ct).Wait(5000) | Out-Null
$script:msgId = 200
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

# 0. 切到频率卡片所在页（默认 handheld 手柄页）
$nav = Eval "(()=>{const b=document.querySelector('.tab-btn[data-nav=$Tab]');if(!b)return 'no-nav';b.click();return 'clicked '+(b.textContent||'').trim()})()"
Write-Output ("NAV: " + $nav)
Start-Sleep -Milliseconds 700
$tabInfo = Eval "(()=>{const h=document.getElementById('cpuFreqAcVal');const t=[...document.querySelectorAll('.hh-card-title,.ac-k,.sec-title')].map(e=>e.textContent.trim()).slice(0,12);return JSON.stringify({hasHost:!!h,hText:h?h.textContent.trim():'',titles:t})})()"
Write-Output ("CARDS: " + $tabInfo)

$state = '(()=>{const s=document.createElement("div");const f=document.querySelector("input.num-floating-input");const h=document.getElementById("cpuFreqAcVal");return JSON.stringify({floatCount:document.querySelectorAll("input.num-floating-input").length,editCount:document.querySelectorAll("input.num-edit-input").length,active:document.activeElement?(document.activeElement.id||document.activeElement.className||document.activeElement.tagName):"none",hostText:h?h.textContent.trim():"no-host",hostVis:h?h.style.visibility:"",hostEditing:h?h.dataset.editing:"",floatRect:f?f.getBoundingClientRect():null,hostRect:h?h.getBoundingClientRect():null})})()'

Write-Output ("BEFORE: " + (Eval $state))

$rect = Eval "(()=>{const e=document.getElementById('cpuFreqAcVal');const r=e.getBoundingClientRect();return JSON.stringify({x:r.left+r.width/2,y:r.top+r.height/2,w:r.width,h:r.height})})()"
$o = $rect | ConvertFrom-Json
$x = [double]$o.x; $y = [double]$o.y
Invoke-Cdp "Input.dispatchMouseEvent" @{ type = "mouseMoved"; x = $x; y = $y; button = "none"; clickCount = 0 } | Out-Null
Invoke-Cdp "Input.dispatchMouseEvent" @{ type = "mousePressed"; x = $x; y = $y; button = "left"; clickCount = 1 } | Out-Null
Invoke-Cdp "Input.dispatchMouseEvent" @{ type = "mouseReleased"; x = $x; y = $y; button = "left"; clickCount = 1 } | Out-Null

foreach ($ms in 80, 200, 500, 900, 1500, 2500) {
  Start-Sleep -Milliseconds ($ms - ($(if ($prev) { $prev } else { 0 })))
  $prev = $ms
  Write-Output ("T+${ms}ms: " + (Eval $state))
}

if ($TypeValue -ne "") {
  # 全选后输入，再回车提交
  Invoke-Cdp "Input.dispatchKeyEvent" @{ type = "keyDown"; key = "a"; code = "KeyA"; windowsVirtualKeyCode = 65; modifiers = 2 } | Out-Null
  Invoke-Cdp "Input.dispatchKeyEvent" @{ type = "keyUp"; key = "a"; code = "KeyA"; windowsVirtualKeyCode = 65; modifiers = 2 } | Out-Null
  foreach ($ch in $TypeValue.ToCharArray()) {
    $code = [int][char]$ch
    Invoke-Cdp "Input.dispatchKeyEvent" @{ type = "char"; text = "$ch" } | Out-Null
  }
  Start-Sleep -Milliseconds 200
  Write-Output ("TYPED: " + (Eval $state))
  Invoke-Cdp "Input.dispatchKeyEvent" @{ type = "keyDown"; key = "Enter"; code = "Enter"; windowsVirtualKeyCode = 13 } | Out-Null
  Invoke-Cdp "Input.dispatchKeyEvent" @{ type = "keyUp"; key = "Enter"; code = "Enter"; windowsVirtualKeyCode = 13 } | Out-Null
  Start-Sleep -Milliseconds 600
  Write-Output ("AFTER-ENTER: " + (Eval $state))
}

$ws.Dispose()
