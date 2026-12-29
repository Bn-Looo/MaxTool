$ErrorActionPreference = "Stop"
$expr = @'
(async () => {
  const id = 'probe_egpu_' + Date.now();
  const resp = await new Promise((res) => {
    const h = (e) => {
      const d = e.data;
      if (d && d.id === id) { window.chrome.webview.removeEventListener('message', h); res(d); }
    };
    window.chrome.webview.addEventListener('message', h);
    window.chrome.webview.postMessage({ id: id, method: 'getEgpu', payload: {} });
    setTimeout(() => { try { window.chrome.webview.removeEventListener('message', h); } catch (x) {} res({ timeout: true }); }, 8000);
  });
  const r = resp.result || {}; return JSON.stringify({ ok: resp.ok, memOffsetMhz: r.memOffsetMhz, memOffsetFromCard: r.memOffsetFromCard, coreOffsetMhz: r.coreOffsetMhz, voltCapMv: r.voltCapMv, applyEnabled: r.applyEnabled, curveLen: (r.curve||[]).length, lastText: (r.curve||[]).slice(-1)[0] });
})()
'@

$list = (Invoke-WebRequest "http://127.0.0.1:9222/json/list" -TimeoutSec 5 -UseBasicParsing).Content | ConvertFrom-Json
$page = $list | Where-Object { $_.type -eq "page" } | Select-Object -First 1
if (-not $page) { throw "没有找到页面" }

$ws = New-Object System.Net.WebSockets.ClientWebSocket
$cts = New-Object System.Threading.CancellationTokenSource([TimeSpan]::FromSeconds(25))
$ws.ConnectAsync([Uri]$page.webSocketDebuggerUrl, $cts.Token).GetAwaiter().GetResult()

function Send-Cdp([string]$json) {
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($json)
    $seg = New-Object System.ArraySegment[byte] -ArgumentList @(,$bytes)
    $ws.SendAsync($seg, [System.Net.WebSockets.WebSocketMessageType]::Text, $true, [System.Threading.CancellationToken]::None).GetAwaiter().GetResult() | Out-Null
}
function Receive-Cdp() {
    $buffer = New-Object byte[] 1048576
    $sb = New-Object System.Text.StringBuilder
    do {
        $seg = New-Object System.ArraySegment[byte] -ArgumentList @(,$buffer)
        $res = $ws.ReceiveAsync($seg, [System.Threading.CancellationToken]::None).GetAwaiter().GetResult()
        [void]$sb.Append([System.Text.Encoding]::UTF8.GetString($buffer, 0, $res.Count))
    } while (-not $res.EndOfMessage)
    return $sb.ToString()
}

$payload = @{
    id = 1
    method = "Runtime.evaluate"
    params = @{
        expression = $expr
        returnByValue = $true
        awaitPromise = $true
        timeout = 20000
    }
} | ConvertTo-Json -Depth 10 -Compress

Send-Cdp $payload
while ($true) {
    $msg = Receive-Cdp
    $obj = $msg | ConvertFrom-Json
    if ($obj.id -eq 1) {
        if ($obj.result.exceptionDetails) { $obj.result.exceptionDetails | ConvertTo-Json -Depth 10 }
        else {
            $v = $obj.result.result.value
            if ($null -eq $v) { $obj.result.result | ConvertTo-Json -Depth 10 }
            elseif ($v -is [string]) { $v }
            else { $v | ConvertTo-Json -Depth 20 }
        }
        break
    }
}
$ws.Dispose()

