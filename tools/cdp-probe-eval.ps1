param([string]$File = "", [switch]$Reload)
$ErrorActionPreference = 'Stop'
$targets = Invoke-RestMethod "http://127.0.0.1:9222/json/list" -TimeoutSec 5
$target = $targets | Where-Object { $_.url -like "*mode=console*" -and $_.type -eq "page" } | Select-Object -First 1
if (-not $target) { throw "no target" }
$ws = [System.Net.WebSockets.ClientWebSocket]::new()
$ct = [System.Threading.CancellationToken]::None
if (-not $ws.ConnectAsync([Uri]$target.webSocketDebuggerUrl, $ct).Wait(5000)) { throw "connect timeout" }

function Send-Cmd([int]$id, [string]$method, $paramsObj) {
  $payload = @{ id = $id; method = $method; params = $paramsObj } | ConvertTo-Json -Depth 10 -Compress
  $bytes = [System.Text.Encoding]::UTF8.GetBytes($payload)
  if (-not $ws.SendAsync([ArraySegment[byte]]::new($bytes), [System.Net.WebSockets.WebSocketMessageType]::Text, $true, $ct).Wait(5000)) { throw "send timeout $method" }
}
function Recv-Id([int]$id, [int]$timeoutMs = 20000) {
  $deadline = (Get-Date).AddMilliseconds($timeoutMs)
  while ((Get-Date) -lt $deadline) {
    $buf = New-Object byte[] 4194304
    $res = $ws.ReceiveAsync([ArraySegment[byte]]::new($buf), $ct)
    if (-not $res.Wait(3000)) { continue }
    $txt = [System.Text.Encoding]::UTF8.GetString($buf, 0, $res.Result.Count)
    try { $obj = $txt | ConvertFrom-Json } catch { continue }
    if ($obj.id -eq $id) { return $obj }
  }
  throw "recv timeout for id $id"
}

if ($Reload) {
  Send-Cmd 1 "Page.reload" @{ ignoreCache = $true }
  Start-Sleep -Milliseconds 1200
  try { Recv-Id 1 8000 | Out-Null } catch { Write-Output "reload-ack-timeout(ok)" }
  Start-Sleep -Seconds 4
}

if ($File) {
  $expr = [System.IO.File]::ReadAllText($File, [System.Text.Encoding]::UTF8)
  $expr = $expr.TrimStart([char]0xFEFF)
  Send-Cmd 2 "Runtime.evaluate" @{ expression = $expr; returnByValue = $true; awaitPromise = $true }
  $r = Recv-Id 2 20000
  if ($r.result.exceptionDetails) { Write-Output ("ERR: " + $r.result.exceptionDetails.exception.description) }
  else { Write-Output ($r.result.result.value | Out-String) }
}
$ws.Dispose()
