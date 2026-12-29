# eGPU 降压超频：固定电压墙 + 逐档抬核心频率，找 825mV 下的稳定频率上限
# 用法：powershell -ExecutionPolicy Bypass -File egpu-sweep-offset.ps1 -Cap 825 -Offsets '0,100,200,300,400,500' -SecondsPer 180
param(
  [int]$Cap = 825,
  [string]$OffsetsText = '0,100,200,300,400,500',
  [int]$SecondsPer = 180,
  [int]$TempLimit = 90,
  [int]$MemOffset = 0,
  [int]$SampleMs = 2000,
  [string]$OutCsv = 'C:\DSH工作区\_diag\egpu-sweep-offset.csv'
)

$ErrorActionPreference = 'Stop'
$Offsets = @($OffsetsText -split ',' | Where-Object { $_.Trim() } | ForEach-Object { [int]$_.Trim() })
if ($Offsets.Count -eq 0) { Write-Output '偏移列表为空'; exit 2 }

$node = '$env:USERPROFILE\AppData\Local\Programs\DeepSeek Harness\resources\runtime\primary-runtime\dependencies\node\bin\node.exe'
$rpcTool = 'C:\DSH工作区\掌机中控\tools\maxtool-rpc.mjs'
$smi = 'C:\Windows\System32\nvidia-smi.exe'
$logFile = 'C:\DSH工作区\_diag\egpu-sweep-offset.log'

function Log([string]$msg) {
  $line = ('{0}  {1}' -f (Get-Date -Format 'HH:mm:ss'), $msg)
  Write-Output $line
  Add-Content -Path $logFile -Value $line -Encoding UTF8
}

function Get-GpuSample {
  $raw = & $smi --query-gpu=temperature.gpu,utilization.gpu,clocks.gr,power.draw --format=csv,noheader,nounits 2>$null
  if (-not $raw) { return $null }
  $p = ($raw -split ',') | ForEach-Object { $_.Trim() }
  if ($p.Count -lt 4) { return $null }
  return [pscustomobject]@{ Temp = [double]$p[0]; Util = [double]$p[1]; Clock = [double]$p[2]; Power = [double]$p[3] }
}

function Apply([int]$cap, [int]$coreOffset) {
  $json = '{"voltCapMv":' + $cap + ',"coreOffsetMhz":' + $coreOffset + ',"memOffsetMhz":' + $MemOffset + '}'
  $tmp = Join-Path $env:TEMP ('mtpay_' + [guid]::NewGuid().ToString('N') + '.json')
  [System.IO.File]::WriteAllText($tmp, $json, (New-Object System.Text.UTF8Encoding($false)))
  try {
    $out = & $node $rpcTool egpuApplyTuning "@$tmp" console 2>$null
    $code = $LASTEXITCODE
  } finally {
    Remove-Item $tmp -Force -ErrorAction SilentlyContinue
  }
  if (-not $out) { return [pscustomobject]@{ Ok = $false; Msg = 'rpc 无返回' } }
  try { $j = ($out -join '') | ConvertFrom-Json } catch { return [pscustomobject]@{ Ok = $false; Msg = '响应解析失败' } }
  $ok = ($code -eq 0) -and [bool]$j.ok -and [bool]$j.verified
  $msg = if ($j.message) { $j.message } elseif ($j.error) { $j.error } else { "exit=$code" }
  return [pscustomobject]@{ Ok = $ok; Msg = $msg }
}

function Get-NewGpuErrors($since) {
  try {
    return @(Get-WinEvent -FilterHashtable @{ LogName = 'System'; StartTime = $since; Level = 1, 2, 3 } -ErrorAction SilentlyContinue |
        Where-Object { $_.ProviderName -match 'nvlddmkm|Display' } | Select-Object -First 5)
  } catch { return @() }
}

Log ("=== 降压超频扫描 电压墙 {0}mV | 偏移 {1} | 每档 {2}s ===" -f $Cap, ($Offsets -join '/'), $SecondsPer)

# 等负载：连续 3 次 util>=40 且 clock>=800
$streak = 0
$waitStart = Get-Date
while ($streak -lt 3) {
  $s = Get-GpuSample
  if ($s -and $s.Util -ge 40 -and $s.Clock -ge 800) { $streak++ } else { $streak = 0 }
  if (((Get-Date) - $waitStart).TotalSeconds -gt 240) {
    Log '!! 240 秒内没等到稳定负载，请先开 3DMark/游戏到满载再重跑'
    exit 4
  }
  Start-Sleep -Milliseconds 1500
}
Log ("负载就绪: {0}C {1}% {2}MHz {3}W" -f $s.Temp, $s.Util, $s.Clock, $s.Power)

$rows = @()
$lastGood = $null
$abort = $null

foreach ($off in $Offsets) {
  Log ("--- 偏移 +{0} MHz ---" -f $off)
  $ap = Apply $Cap $off
  if (-not $ap.Ok) {
    Log ("!! 写入失败: {0}" -f $ap.Msg)
    $abort = "apply-failed@+$off"
    break
  }
  Log ("    写入 OK: {0}" -f $ap.Msg)
  Start-Sleep -Seconds 8

  $t0 = Get-Date
  $temps = @(); $clks = @(); $pwrs = @(); $utils = @()
  $fail = $null
  $lastErrCheck = Get-Date
  while (((Get-Date) - $t0).TotalSeconds -lt $SecondsPer) {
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
    CapOffset = $off
    TempMax   = if ($temps.Count) { [math]::Round(($temps | Measure-Object -Maximum).Maximum, 1) } else { $null }
    ClockMax  = if ($clks.Count) { [math]::Round(($clks | Measure-Object -Maximum).Maximum, 0) } else { $null }
    ClockAvg  = if ($clks.Count) { [math]::Round(($clks | Measure-Object -Average).Average, 0) } else { $null }
    UtilAvg   = if ($utils.Count) { [math]::Round(($utils | Measure-Object -Average).Average, 0) } else { $null }
    PowerMax  = if ($pwrs.Count) { [math]::Round(($pwrs | Measure-Object -Maximum).Maximum, 1) } else { $null }
    Ok        = [bool](-not $fail)
    Reason    = if ($fail) { $fail } else { 'pass' }
    Samples   = $temps.Count
  }
  $rows += $stat
  Log ("    {0} 温度峰 {1}C | 时钟峰 {2}MHz 均 {3}MHz | 功耗峰 {4}W | 样本 {5}" -f `
      $(if ($stat.Ok) { 'PASS' } else { 'FAIL' }), $stat.TempMax, $stat.ClockMax, $stat.ClockAvg, $stat.PowerMax, $stat.Samples)
  if ($fail) { $abort = "$fail@+$off"; break }
  $lastGood = $off
}

if ($abort) {
  $rbOff = if ($null -ne $lastGood) { $lastGood } else { 0 }
  Log ("--- 回退到偏移 +{0} MHz ---" -f $rbOff)
  $rb = Apply $Cap $rbOff
  Log ("    {0} {1}" -f $(if ($rb.Ok) { 'OK' } else { 'FAILED' }), $rb.Msg)
}

$rows | Export-Csv -Path $OutCsv -NoTypeInformation -Encoding UTF8
Log ("=== 结束 结果 {0} ===" -f $OutCsv)
if ($abort) { Log ("中止原因: {0}" -f $abort) }
$rows | Format-Table CapOffset, Ok, TempMax, ClockMax, ClockAvg, PowerMax, Reason -AutoSize
