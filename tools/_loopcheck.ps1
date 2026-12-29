$log = Join-Path $env:TEMP "xinput-probe2.log"
"=== start $(Get-Date -Format 'HH:mm:ss.fff') ===" | Set-Content $log
$n = 0
$deadline = (Get-Date).AddSeconds(5)
Add-Content $log "deadline=$deadline now=$(Get-Date)"
while ((Get-Date) -lt $deadline) { $n++; Start-Sleep -Milliseconds 500 }
Add-Content $log "loops=$n"
