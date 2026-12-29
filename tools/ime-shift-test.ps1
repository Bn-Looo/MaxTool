param([int]$WaitMs = 400)
# 读前台窗口的输入法状态 -> 注入一次左 Shift 按下/抬起 -> 再读状态。
# 用法: powershell -NoProfile -ExecutionPolicy Bypass -File ime-shift-test.ps1
Add-Type -TypeDefinition @'
using System;
using System.Text;
using System.Runtime.InteropServices;

public class ImeShift {
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("imm32.dll")] public static extern IntPtr ImmGetContext(IntPtr h);
  [DllImport("imm32.dll")] public static extern bool ImmReleaseContext(IntPtr h, IntPtr imc);
  [DllImport("imm32.dll")] public static extern bool ImmGetConversionStatus(IntPtr imc, out uint conv, out uint sentence);

  // keybd_event: 注入真实键盘事件，IME 会按真实按键处理
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
  const byte VK_LSHIFT = 0xA0;
  const uint KEYUP = 0x0002;

  public static string Shift() { keybd_event(VK_LSHIFT, 0, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(60); keybd_event(VK_LSHIFT, 0, KEYUP, UIntPtr.Zero); return "ok"; }

  public static string Info() {
    IntPtr h = GetForegroundWindow();
    uint pid; GetWindowThreadProcessId(h, out pid);
    var t = new StringBuilder(256); GetWindowText(h, t, 256);
    var c = new StringBuilder(256); GetClassName(h, c, 256);
    string name = "?";
    try { name = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; } catch {}
    string conv = "n/a";
    IntPtr imc = ImmGetContext(h);
    if (imc != IntPtr.Zero) {
      uint cv = 0, sn = 0;
      if (ImmGetConversionStatus(imc, out cv, out sn)) {
        conv = string.Format("conv=0x{0:X} 中文={1}", cv, ((cv & 0x0001) != 0));
      }
      ImmReleaseContext(h, imc);
    }
    return string.Format("proc={0} class='{1}' title='{2}' | {3}", name, c.ToString(), t.ToString(), conv);
  }
}
'@ -Language CSharp

Write-Output ("BEFORE: " + [ImeShift]::Info())
[ImeShift]::Shift() | Out-Null
Start-Sleep -Milliseconds $WaitMs
Write-Output ("AFTER : " + [ImeShift]::Info())
