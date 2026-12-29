# eGPU 削平档位探边界脚本（半自动）
# 用法：powershell -ExecutionPolicy Bypass -File egpu-autotune.ps1 [-Caps 1050,1025] [-SecondsPerCap 180] [-TempLimit 90]
# 前提：MaxTool 正在运行且开了 CDP 9222；用户已启动 3DMark 或游戏产生负载。
param(
  [string]$CapsText = '1050,1025,1000,975,950,925',
  [int]$SecondsPerCap = 180,
  [int]$TempLimit = 90,
  [int]$CoreOffset = 50,
  [int]$MemOffset = 0,
  [int]$SampleMs = 2000,
  [string]$OutCsv = 'C:\DSH工作区\_diag\egpu-autotune.csv'
)

$ErrorActionPreference = 'Stop'
$Caps = @($CapsText -split ',' | Where-Object { $_.Trim() } | ForEach-Object { [int]$_.Trim() })
if ($Caps.Count -eq 0) { Write-Output '档位参数为空'; exit 2 }
$node = '$env:USERPROFILE\AppData\Local\Programs\DeepSeek Harness\resources\runtime\primary-runtime\dependencies\node\bin\node.exe'
$rpcTool = 'C:\DSH工作区\掌机中控\tools\maxtool-rpc.mjs'
$smi = 'C:\Windows\System32\nvidia-smi.exe'

function Get-GpuSample {
  $raw = & $smi --query-gpu=temperature.gpu,utilization.gpu,clocks.gr,power.draw --format=csv,noheader,nounits 2>$null
  if (-not $raw) { return $null }
  $p = ($raw -split ',') | ForEach-Object { $_.Trim() }
  if ($p.Count -lt 4) { return $null }
  return [pscustomobject]@{
    Temp  = [double]$p[0]
    Util  = [double]$p[1]
    Clock = [double]$p[2]
    Power = [double]$p[3]
  }
}

function Apply-Cap([int]$cap) {
  $json = '{"voltCapMv":' + $cap + ',"coreOffsetMhz":' + $CoreOffset + ',"memOffsetMhz":' + $MemOffset + '}'
  $tmp = Join-Path $env:TEMP ('mtpay_' + [guid]::NewGuid().ToString('N') + '.json')
  [System.IO.File]::WriteAllText($tmp, $json, (New-Object System.Text.UTF8Encoding($false)))
  try {
    $out = & $node $rpcTool egpuApplyTuning "@$tmp" console 2>$null
    $code = $LASTEXITCODE
  } finally {
    Remove-Item $tmp -Force -ErrorAction SilentlyContinue
  }
  if (-not $out) { return [pscustomobject]@{ Ok = $false; Msg = 'rpc 无返回' } }
  try {
    $j = ($out -join '') | ConvertFrom-Json
  } catch {
    return [pscustomobject]@{ Ok = $false; Msg = '响应解析失败' }
  }
  $ok = ($code -eq 0) -and [bool]$j.ok -and [bool]$j.verified
  $msg = if ($j.message) { $j.message } elseif ($j.error) { $j.error } else { "exit=$code" }
  return [pscustomobject]@{ Ok = $ok; Msg = $msg }
}

function Get-NewGpuErrors($since) {
  try {
    return @(Get-WinEvent -FilterHashtable @{ LogName = 'System'; StartTime = $since; Level = 1, 2, 3 } -ErrorAction SilentlyContinue |
        Where-Object { $_.ProviderName -match 'nvlddmkm|Display' } |
        Select-Object -First 5)
  } catch { return @() }
}

$rows = @()
$lastGoodCap = $null
$abortReason = $null

Write-Output "=== eGPU 削平档位探边界 $(Get-Date -Format 'HH:mm:ss') ==="
Write-Output ("档位 {0} mV | 每档 {1}s | 温度红线 {2}C | 核心偏移 {3}MHz" -f ($Caps -join '/'), $SecondsPerCap, $TempLimit, $CoreOffset)

# 等负载：连续 3 次 util>=40 且 clock>=800 才算真负载
$streak = 0
$waitStart = Get-Date
while ($streak -lt 3) {
  $s = Get-GpuSample
  if ($s -and $s.Util -ge 40 -and $s.Clock -ge 800) { $streak++ } else { $streak = 0 }
  if (((Get-Date) - $waitStart).TotalSeconds -gt 240) {
    Write-Output '!! 240 秒内没等到稳定 GPU 负载（需连续 3 次利用率>=40% 且核心>=800MHz）'
    Write-Output '!! 请先启动 3DMark 或游戏跑到满载，再重跑本脚本'
    exit 4
  }
  Start-Sleep -Milliseconds 1500
}
Write-Output ("负载就绪: {0}C {1}% {2}MHz {3}W" -f $s.Temp, $s.Util, $s.Clock, $s.Power)

foreach ($cap in $Caps) {
  Write-Output ("--- 档位 {0} mV ---" -f $cap)
  $apply = Apply-Cap $cap
  if (-not $apply.Ok) {
    Write-Output ("!! 写入失败: {0}" -f $apply.Msg)
    $abortReason = "apply-failed@$cap"
    break
  }
  Write-Output ("    写入 OK: {0}" -f $apply.Msg)
  Start-Sleep -Seconds 8

  $t0 = Get-Date
  $temps = @(); $clks = @(); $pwrs = @(); $utils = @()
  $fail = $null
  $lastErrCheck = Get-Date
  while (((Get-Date) - $t0).TotalSeconds -lt $SecondsPerCap) {
    $s = Get-GpuSample
    if ($s) {
      $temps += $s.Temp; $clks += $s.Clock; $pwrs += $s.Power; $utils += $s.Util
      if ($s.Temp -ge $TempLimit) { $fail = "temp=$($s.Temp)C"; break }
    }
    if (((Get-Date) - $lastErrCheck).TotalSeconds -ge 30) {
      $errs = Get-NewGpuErrors $t0
      if ($errs.Count -gt 0) { $fail = "event=$($errs[0].Id)"; break }
      $lastErrCheck = Get-Date
    }
    Start-Sleep -Milliseconds $SampleMs
  }

  $stat = [pscustomobject]@{
    Cap      = $cap
    TempMax  = if ($temps.Count) { [math]::Round(($temps | Measure-Object -Maximum).Maximum, 1) } else { $null }
    TempAvg  = if ($temps.Count) { [math]::Round(($temps | Measure-Object -Average).Average, 1) } else { $null }
    ClockAvg = if ($clks.Count) { [math]::Round(($clks | Measure-Object -Average).Average, 0) } else { $null }
    UtilAvg  = if ($utils.Count) { [math]::Round(($utils | Measure-Object -Average).Average, 0) } else { $null }
    PowerMax = if ($pwrs.Count) { [math]::Round(($pwrs | Measure-Object -Maximum).Maximum, 1) } else { $null }
    Ok       = [bool](-not $fail)
    Reason   = if ($fail) { $fail } else { 'pass' }
    Samples  = $temps.Count
  }
  $rows += $stat
  $verdict = if ($stat.Ok) { 'PASS' } else { 'FAIL' }
  Write-Output ("    {0} 温度峰 {1}C 均 {2}C | 时钟均 {3}MHz | 功耗峰 {4}W | 样本 {5}" -f `
      $verdict, $stat.TempMax, $stat.TempAvg, $stat.ClockAvg, $stat.PowerMax, $stat.Samples)

  if ($fail) {
    $abortReason = "$fail@$cap"
    break
  }
  $lastGoodCap = $cap
}

if ($abortReason) {
  if ($lastGoodCap) {
    Write-Output ("--- 回滚到上一档 {0} mV ---" -f $lastGoodCap)
    $rb = Apply-Cap $lastGoodCap
    Write-Output ("    {0} {1}" -f $(if ($rb.Ok) { 'OK' } else { 'FAILED' }), $rb.Msg)
  } else {
    Write-Output '--- 无可用档位，恢复不限制 ---'
    $rb = Apply-Cap 1250
    Write-Output ("    {0} {1}" -f $(if ($rb.Ok) { 'OK' } else { 'FAILED' }), $rb.Msg)
  }
}

$rows | Export-Csv -Path $OutCsv -NoTypeInformation -Encoding UTF8
Write-Output ("=== 结束 {0} 结果表 {1} ===" -f (Get-Date -Format 'HH:mm:ss'), $OutCsv)
if ($abortReason) { Write-Output ("中止原因: {0}" -f $abortReason) }
$rows | Format-Table Cap, Ok, TempMax, TempAvg, ClockAvg, PowerMax, Reason -AutoSize
