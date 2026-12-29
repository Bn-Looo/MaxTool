param(
    [Parameter(Mandatory=$true)][string]$Expression,
    [int]$TimeoutSec = 20
)
$ErrorActionPreference = "Stop"
$list = (Invoke-WebRequest "http://127.0.0.1:9222/json/list" -TimeoutSec 5 -UseBasicParsing).Content | ConvertFrom-Json
$page = $list | Where-Object { $_.type -eq "page" } | Select-Object -First 1
if (-not $page) { throw "没有找到页面" }

$ws = New-Object System.Net.WebSockets.ClientWebSocket
$cts = New-Object System.Threading.CancellationTokenSource([TimeSpan]::FromSeconds($TimeoutSec))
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
        expression = $Expression
        returnByValue = $true
        awaitPromise = $true
        timeout = ($TimeoutSec * 1000)
    }
} | ConvertTo-Json -Depth 10 -Compress

Send-Cdp $payload

while ($true) {
    $msg = Receive-Cdp
    $obj = $msg | ConvertFrom-Json
    if ($obj.id -eq 1) {
        if ($obj.result.exceptionDetails) {
            $obj.result.exceptionDetails | ConvertTo-Json -Depth 10
        } else {
            $v = $obj.result.result.value
            if ($null -eq $v) { $obj.result.result | ConvertTo-Json -Depth 10 }
            elseif ($v -is [string]) { $v }
            else { $v | ConvertTo-Json -Depth 20 }
        }
        break
    }
}
$ws.Dispose()
