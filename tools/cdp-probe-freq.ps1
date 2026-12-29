param([string]$TargetUrlMatch = "mode=console")
$ErrorActionPreference = "Stop"
$targets = Invoke-RestMethod "http://127.0.0.1:9222/json/list" -TimeoutSec 5
$target = $targets | Where-Object { $_.url -like "*$TargetUrlMatch*" -and $_.type -eq "page" } | Select-Object -First 1
if (-not $target) { throw "找不到目标页: $TargetUrlMatch" }
$ws = [System.Net.WebSockets.ClientWebSocket]::new()
$ct = [System.Threading.CancellationToken]::None
$ws.ConnectAsync([Uri]$target.webSocketDebuggerUrl, $ct).Wait(5000) | Out-Null
$script:msgId = 100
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

$install = @'
(() => {
  window.__probe = [];
  const t0 = performance.now();
  const mark = (k, extra) => window.__probe.push({ t: Math.round(performance.now() - t0), k, v: extra === undefined ? "" : String(extra).slice(0, 120) });
  const host = document.getElementById('cpuFreqAcVal');
  if (!host) return 'no host';
  window.__probeHostId = host.id;
  const snap = () => document.getElementById('cpuFreqAcVal');
  new MutationObserver((muts) => {
    for (const m of muts) {
      if (m.type === 'childList') mark('DOM', snap() ? snap().innerHTML.slice(0, 80) : 'host-gone');
      else if (m.type === 'attributes') mark('ATTR:' + m.attributeName, snap() ? snap().dataset.editing : '');
    }
  }).observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ['data-editing'], attributeOldValue: false });
  document.addEventListener('focusin', (e) => mark('focusin', e.target.id || e.target.tagName + '.' + (e.target.className || '')), true);
  document.addEventListener('focusout', (e) => mark('focusout', e.target.id || e.target.tagName + '.' + (e.target.className || '')), true);
  document.addEventListener('click', (e) => mark('click', (e.target.id || e.target.tagName) + ' trusted=' + e.isTrusted), true);
  return 'installed';
})()
'@
Write-Output ("INSTALL: " + (Eval $install))

$rect = Eval "(()=>{const e=document.getElementById('cpuFreqAcVal');const r=e.getBoundingClientRect();return JSON.stringify({x:r.left+r.width/2,y:r.top+r.height/2})})()"
$o = $rect | ConvertFrom-Json
$x = [double]$o.x; $y = [double]$o.y
Invoke-Cdp "Input.dispatchMouseEvent" @{ type = "mouseMoved"; x = $x; y = $y; button = "none"; clickCount = 0 } | Out-Null
Invoke-Cdp "Input.dispatchMouseEvent" @{ type = "mousePressed"; x = $x; y = $y; button = "left"; clickCount = 1 } | Out-Null
Invoke-Cdp "Input.dispatchMouseEvent" @{ type = "mouseReleased"; x = $x; y = $y; button = "left"; clickCount = 1 } | Out-Null
Start-Sleep -Milliseconds 1200
Write-Output ("LOG: " + (Eval "JSON.stringify(window.__probe)"))
$ws.Dispose()
