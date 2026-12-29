param(
    [Parameter(Mandatory=$true)][string]$Method,
    [string]$ParamsJson = '{}',
    [string]$OutFile,
    [int]$TimeoutSec = 25
)
$ErrorActionPreference = "Stop"
$list = (Invoke-WebRequest "http://127.0.0.1:9222/json/list" -TimeoutSec 5 -UseBasicParsing).Content | ConvertFrom-Json
$page = $list | Where-Object { $_.type -eq "page" } | Select-Object -First 1
$ws = New-Object System.Net.WebSockets.ClientWebSocket
$cts = New-Object System.Threading.CancellationTokenSource([TimeSpan]::FromSeconds($TimeoutSec))
$ws.ConnectAsync([Uri]$page.webSocketDebuggerUrl, $cts.Token).GetAwaiter().GetResult() | Out-Null

$payload = '{"id":1,"method":"' + $Method + '","params":' + $ParamsJson + '}'
$bytes = [System.Text.Encoding]::UTF8.GetBytes($payload)
$seg = New-Object System.ArraySegment[byte] -ArgumentList @(,$bytes)
$ws.SendAsync($seg, [System.Net.WebSockets.WebSocketMessageType]::Text, $true, [System.Threading.CancellationToken]::None).GetAwaiter().GetResult() | Out-Null

$buffer = New-Object byte[] 1048576
$sb = New-Object System.Text.StringBuilder
$raw = $null
while ($true) {
    $seg2 = New-Object System.ArraySegment[byte] -ArgumentList @(,$buffer)
    $res = $ws.ReceiveAsync($seg2, [System.Threading.CancellationToken]::None).GetAwaiter().GetResult()
    [void]$sb.Append([System.Text.Encoding]::UTF8.GetString($buffer, 0, $res.Count))
    if ($res.EndOfMessage) {
        $t = $sb.ToString()
        if ($t -like '*"id":1*') { $raw = $t; break }
        $sb.Clear() | Out-Null
    }
}
$ws.Dispose()

if (-not $raw) { throw "no response" }
if ($OutFile) {
    $m = [regex]::Match($raw, '"data"\s*:\s*"([A-Za-z0-9+/=]+)"')
    if (-not $m.Success) { Write-Output $raw.Substring(0, [Math]::Min(600, $raw.Length)); throw "no data" }
    [System.IO.File]::WriteAllBytes($OutFile, [System.Convert]::FromBase64String($m.Groups[1].Value))
    Write-Output ("saved: " + $OutFile + " (" + (New-Object System.IO.FileInfo($OutFile)).Length + " bytes)")
} else {
    Write-Output $raw.Substring(0, [Math]::Min(1200, $raw.Length))
}
