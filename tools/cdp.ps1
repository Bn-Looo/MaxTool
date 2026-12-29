param(
    [Parameter(Mandatory=$true)][string]$Method,
    [string]$ParamsJson = "{}",
    [string]$OutFile,
    [int]$TimeoutSec = 30
)
$ErrorActionPreference = "Stop"
$list = (Invoke-WebRequest "http://127.0.0.1:9222/json/list" -TimeoutSec 5 -UseBasicParsing).Content | ConvertFrom-Json
$page = $list | Where-Object { $_.type -eq "page" } | Select-Object -First 1
if (-not $page) { throw "没有找到页面" }

$ws = New-Object System.Net.WebSockets.ClientWebSocket
$cts = New-Object System.Threading.CancellationTokenSource([TimeSpan]::FromSeconds($TimeoutSec))
$ws.ConnectAsync([Uri]$page.webSocketDebuggerUrl, $cts.Token).GetAwaiter().GetResult() | Out-Null

$payload = "{""id"":1,""method"":""" + $Method + """,""params"":" + $ParamsJson + "}"
$bytes = [System.Text.Encoding]::UTF8.GetBytes($payload)
$seg = New-Object System.ArraySegment[byte] -ArgumentList @(,$bytes)
$ws.SendAsync($seg, [System.Net.WebSockets.WebSocketMessageType]::Text, $true, [System.Threading.CancellationToken]::None).GetAwaiter().GetResult() | Out-Null

$buffer = New-Object byte[] 4194304
$sb = New-Object System.Text.StringBuilder
while ($true) {
    $seg2 = New-Object System.ArraySegment[byte] -ArgumentList @(,$buffer)
    $res = $ws.ReceiveAsync($seg2, [System.Threading.CancellationToken]::None).GetAwaiter().GetResult()
    [void]$sb.Append([System.Text.Encoding]::UTF8.GetString($buffer, 0, $res.Count))
    if ($res.EndOfMessage) {
        $obj = $sb.ToString() | ConvertFrom-Json
        if ($obj.id -eq 1) { break }
        $sb.Clear() | Out-Null
    }
}
$ws.Dispose()

if ($OutFile -and $Method -eq "Page.captureScreenshot") {
    $b64 = $obj.result.data
    [System.IO.File]::WriteAllBytes($OutFile, [System.Convert]::FromBase64String($b64))
    Write-Output "saved: $OutFile ($([System.IO.FileInfo]::new($OutFile).Length) bytes)"
} else {
    $obj | ConvertTo-Json -Depth 20
}
