$ErrorActionPreference = "Stop"
$b = "C:\DSH工作区\掌机中控\src\MaxTool.App\Bridge\WebUiBridge.cs"
$L = [System.IO.File]::ReadAllLines($b, [System.Text.Encoding]::UTF8)
$names = @("InjectGameAsync","AddCustomGamePath","BuildCpuSchedulePayload","QueryCpuActual","ApplyRefreshRate","ApplyResolution","SetBrightnessFastAsync","SetVolumeFastAsync","SetCpuBoostAndResync","SetPreferredOskMode","AddGovernanceBlacklist","RemoveGovernanceBlacklist")

function Find-End([string[]]$lines, [int]$startIdx) {
    $depth = 0
    $inStr = $false
    $inVerbatim = $false
    $inBlock = $false
    $sig = $lines[$startIdx]
    $expr = ($sig -match '=>') -and -not ($sig -match '\{')
    for ($i = $startIdx; $i -lt $lines.Count; $i++) {
        $line = $lines[$i]
        $j = 0
        while ($j -lt $line.Length) {
            $c = $line[$j]
            $nx = if ($j + 1 -lt $line.Length) { $line[$j + 1] } else { [char]0 }
            if ($inStr) {
                if ($c -eq '\') { $j += 2; continue }
                if ($c -eq '"') { $inStr = $false }
                $j++; continue
            }
            if ($inVerbatim) {
                if ($c -eq '"') {
                    if ($nx -eq '"') { $j += 2; continue } else { $inVerbatim = $false }
                }
                $j++; continue
            }
            if ($inBlock) {
                if ($c -eq '*' -and $nx -eq '/') { $inBlock = $false; $j += 2; continue }
                $j++; continue
            }
            if ($c -eq '/' -and $nx -eq '/') { break }
            if ($c -eq '/' -and $nx -eq '*') { $inBlock = $true; $j += 2; continue }
            if ($c -eq '@' -and $nx -eq '"') { $inVerbatim = $true; $j += 2; continue }
            if ($c -eq '"') { $inStr = $true; $j++; continue }
            if ($c -eq '{') { $depth++ }
            elseif ($c -eq '}') {
                $depth--
                if (-not $expr -and $depth -eq 0) { return $i }
            }
            elseif ($c -eq ';' -and $expr -and $depth -eq 0) { return $i }
            $j++
        }
    }
    return -1
}

foreach ($m in $names) {
    $defIdx = -1
    for ($i = 0; $i -lt $L.Count; $i++) {
        if ($L[$i] -match ('^\s*private\s+.*\b' + [regex]::Escape($m) + '\s*\(')) { $defIdx = $i; break }
    }
    if ($defIdx -lt 0) { Write-Output ("MISSING " + $m); continue }
    $endIdx = Find-End $L $defIdx
    # 向上吞掉紧邻的 /// 注释块
    $top = $defIdx
    $k = $defIdx - 1
    while ($k -ge 0 -and $L[$k].Trim() -like "///*") { $top = $k; $k-- }
    Write-Output ("{0,-28} 定义L{1} 注释起始L{2} 结束L{3} 共{4}行 首行: {5}" -f $m, ($defIdx + 1), ($top + 1), ($endIdx + 1), ($endIdx - $top + 1), $L[$defIdx].Trim())
}
