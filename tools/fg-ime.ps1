# 打印当前前台窗口，以及该窗口的输入法状态（中文/英文）。
# 用法: powershell -NoProfile -ExecutionPolicy Bypass -File fg-ime.ps1
Add-Type -TypeDefinition @'
using System;
using System.Text;
using System.Runtime.InteropServices;

public class FgIme {
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("imm32.dll")] public static extern IntPtr ImmGetContext(IntPtr h);
  [DllImport("imm32.dll")] public static extern bool ImmReleaseContext(IntPtr h, IntPtr imc);
  [DllImport("imm32.dll")] public static extern bool ImmGetConversionStatus(IntPtr imc, out uint conv, out uint sentence);
  [DllImport("imm32.dll")] public static extern IntPtr ImmGetDefaultIMEWnd(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);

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
      uint cv, sn;
      if (ImmGetConversionStatus(imc, out cv, out sn)) {
        bool native = (cv & 0x0001) != 0;   // IME_CMODE_NATIVE
        bool full = (cv & 0x0008) != 0;     // IME_CMODE_FULLSHAPE
        conv = string.Format("0x{0:X} 中文={1} 全角={2}", cv, native, full);
      }
      ImmReleaseContext(h, imc);
    } else {
      IntPtr imeWnd = ImmGetDefaultIMEWnd(h);
      if (imeWnd != IntPtr.Zero) {
        IntPtr r = SendMessage(imeWnd, 0x0283, (IntPtr)0x0005, IntPtr.Zero);
        conv = string.Format("via IMEWnd 0x{0:X}", (long)r);
      } else {
        conv = "无 IMC 也无 IME 窗口";
      }
    }
    return string.Format("hwnd=0x{0:X} pid={1} proc={2} class='{3}' title='{4}' | IME={5}",
      (long)h, pid, name, c.ToString(), t.ToString(), conv);
  }
}
'@ -Language CSharp

Write-Output ([FgIme]::Info())
