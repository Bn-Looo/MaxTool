# ASCII only. Test which keyboard hotkey actually toggles IME conversion mode
# on the current foreground window: Ctrl+Space, then lone Shift.
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public class Hot {
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
  [DllImport("imm32.dll")] public static extern IntPtr ImmGetContext(IntPtr h);
  [DllImport("imm32.dll")] public static extern bool ImmReleaseContext(IntPtr h, IntPtr imc);
  [DllImport("imm32.dll")] public static extern bool ImmGetConversionStatus(IntPtr imc, out uint cv, out uint sn);
  public static string St(IntPtr imc) { uint cv = 0; uint sn = 0; if (ImmGetConversionStatus(imc, out cv, out sn)) return string.Format("0x{0:X}", cv); return "fail"; }
  public static void Key(byte vk, bool up) { keybd_event(vk, 0, up ? 2u : 0u, UIntPtr.Zero); }
}
'@ -Language CSharp

$h = [Hot]::GetForegroundWindow()
$imc = [Hot]::ImmGetContext($h)
Write-Output ("fg hwnd=0x{0:X} imc=0x{1:X}" -f [long]$h, [long]$imc)
if ($imc -ne [IntPtr]::Zero) {
  Write-Output ('before        ' + [Hot]::St($imc))
  [Hot]::Key(0x11, $false); [Hot]::Key(0x20, $false)
  Start-Sleep -Milliseconds 60
  [Hot]::Key(0x20, $true); [Hot]::Key(0x11, $true)
  Start-Sleep -Milliseconds 400
  Write-Output ('after ctrl+sp ' + [Hot]::St($imc))
  [Hot]::Key(0xA0, $false)
  Start-Sleep -Milliseconds 60
  [Hot]::Key(0xA0, $true)
  Start-Sleep -Milliseconds 400
  Write-Output ('after shift   ' + [Hot]::St($imc))
  [Hot]::ImmReleaseContext($h, $imc)
}
