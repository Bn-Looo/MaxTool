param([switch]$Reload, [string]$TargetUrlMatch = "mode=console")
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
if ($Reload) {
  Invoke-Cdp "Page.reload" @{ ignoreCache = $true } | Out-Null
  Start-Sleep -Seconds 4
}
$expr = @'
(()=>{
  const nav = document.querySelector('.tab-btn[data-nav=handheld]');
  if (nav && !nav.classList.contains('active')) nav.click();
  const host = document.getElementById('cpuFreqAcVal');
  const cards = [...document.querySelectorAll('.ac-card, .hh-card, section')].length;
  return JSON.stringify({
    bodyLen: document.body.innerHTML.length,
    cards: cards,
    hasHost: !!host,
    hostText: host ? host.textContent.trim() : '',
    navActive: nav ? nav.className : 'no-nav',
    floatCount: document.querySelectorAll('input.num-floating-input').length
  });
})()
'@
Write-Output ("UI: " + (Eval $expr))
$ws.Dispose()
