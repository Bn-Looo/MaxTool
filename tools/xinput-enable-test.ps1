Add-Type -Namespace XITest -Name Api -MemberDefinition @'
[DllImport("xinput1_4.dll")] public static extern uint XInputGetState(uint dwUserIndex, out XINPUT_STATE pState);
[DllImport("xinput1_4.dll")] public static extern void XInputEnable(bool enable);
[StructLayout(LayoutKind.Sequential)] public struct XINPUT_GAMEPAD { public ushort wButtons; public byte bLeftTrigger; public byte bRightTrigger; public short sThumbLX; public short sThumbLY; public short sThumbRX; public short sThumbRY; }
[StructLayout(LayoutKind.Sequential)] public struct XINPUT_STATE { public uint dwPacketNumber; public XINPUT_GAMEPAD Gamepad; }
'@

function Sample($tag) {
  for ($i = 0; $i -lt 4; $i++) {
    $st = New-Object XITest.Api+XINPUT_STATE
    $rc = [XITest.Api]::XInputGetState(0, [ref]$st)
    if ($rc -ne 0) { "{0} rc={1} (not connected)" -f $tag, $rc; return }
    "{0} rc=0 pkt={1} buttons=0x{2:X4} LX={3} LY={4} RX={5} RY={6}" -f $tag, $st.dwPacketNumber, $st.Gamepad.wButtons, $st.Gamepad.sThumbLX, $st.Gamepad.sThumbLY, $st.Gamepad.sThumbRX, $st.Gamepad.sThumbRY
    Start-Sleep -Milliseconds 150
  }
}
"--- 基线 ---"; Sample "base"
"--- XInputEnable(FALSE) 后 ---"; [XITest.Api]::XInputEnable($false); Sample "disabled"
"--- XInputEnable(TRUE) 后 ---"; [XITest.Api]::XInputEnable($true); Sample "reenabled"
