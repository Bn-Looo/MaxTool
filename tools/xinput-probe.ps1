param([int]$Seconds = 180)
# XInput probe: loads xinput1_4.dll and logs controller state every 500ms.
# ASCII-only on purpose: PowerShell 5.1 reads BOM-less .ps1 as ANSI and mangles CJK, which once swallowed the param block.
Add-Type -Namespace XProbe -Name Native -MemberDefinition @'
[DllImport("xinput1_4.dll")] public static extern uint XInputGetState(uint index, out XINPUT_STATE state);
[StructLayout(LayoutKind.Sequential)] public struct XINPUT_GAMEPAD { public ushort wButtons; public byte bLeftTrigger; public byte bRightTrigger; public short sThumbLX; public short sThumbLY; public short sThumbRX; public short sThumbRY; }
[StructLayout(LayoutKind.Sequential)] public struct XINPUT_STATE { public uint dwPacketNumber; public XINPUT_GAMEPAD Gamepad; }
'@
$log = Join-Path $env:TEMP "xinput-probe.log"
"=== probe start pid=$PID seconds=$Seconds $(Get-Date -Format 'HH:mm:ss.fff') ===" | Set-Content $log
$deadline = (Get-Date).AddSeconds($Seconds)
while ((Get-Date) -lt $deadline) {
  $st = New-Object XProbe.Native+XINPUT_STATE
  $rc = [XProbe.Native]::XInputGetState(0, [ref]$st)
  $line = "$(Get-Date -Format 'HH:mm:ss.fff') rc=$rc pkt=$($st.dwPacketNumber) btn=$($st.Gamepad.wButtons) LX=$([math]::Round($st.Gamepad.sThumbLX/1000.0,1)) LY=$([math]::Round($st.Gamepad.sThumbLY/1000.0,1)) LT=$($st.Gamepad.bLeftTrigger)"
  Add-Content -Path $log -Value $line
  Start-Sleep -Milliseconds 500
}
"=== probe end $(Get-Date -Format 'HH:mm:ss.fff') ===" | Add-Content -Path $log
