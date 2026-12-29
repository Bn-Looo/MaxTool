param([int]$CloseAfterSec = 15)
# ASCII-only on purpose: PowerShell 5.1 reads .ps1 as ANSI, so any CJK here breaks Add-Type.
# Result is written to %TEMP%\ime-testbox.log ; title bar shows live state for screenshots.
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public class TB {
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("imm32.dll")] public static extern IntPtr ImmGetContext(IntPtr h);
  [DllImport("imm32.dll")] public static extern bool ImmReleaseContext(IntPtr h, IntPtr imc);
  [DllImport("imm32.dll")] public static extern bool ImmGetConversionStatus(IntPtr imc, out uint conv, out uint sentence);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);

  public static string State(IntPtr h) {
    IntPtr imc = ImmGetContext(h);
    if (imc == IntPtr.Zero) return "NO-IMC";
    uint cv = 0; uint sn = 0;
    string r = "READ-FAIL";
    if (ImmGetConversionStatus(imc, out cv, out sn)) r = string.Format("conv=0x{0:X} native={1}", cv, ((cv & 1) != 0));
    ImmReleaseContext(h, imc);
    return r;
  }
  public static void Shift() { keybd_event(0xA0, 0, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(60); keybd_event(0xA0, 0, 2, UIntPtr.Zero); }
  [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
  [DllImport("imm32.dll")] public static extern IntPtr ImmGetDefaultIMEWnd(IntPtr h);
  const uint WM_IME_CONTROL = 0x0283;
  const int IMC_SETOPENSTATUS = 0x0006;
  const int IMC_GETOPENSTATUS = 0x0005;
  const int IMC_SETCONVERSIONMODE = 0x0002;
  // CUAS path: WM_IME_CONTROL/IMC_SETOPENSTATUS -> TSF GUID_COMPARTMENT_KEYBOARD_OPENCLOSE
  public static string SetOpen(IntPtr h, bool on) {
    IntPtr target = h;
    IntPtr imeWnd = ImmGetDefaultIMEWnd(h);
    IntPtr r = SendMessage(target, WM_IME_CONTROL, (IntPtr)IMC_SETOPENSTATUS, on ? (IntPtr)1 : IntPtr.Zero);
    string viaTop = "top->" + r.ToInt64();
    string viaIme = "no-imewnd";
    if (imeWnd != IntPtr.Zero) {
      IntPtr r2 = SendMessage(imeWnd, WM_IME_CONTROL, (IntPtr)IMC_SETOPENSTATUS, on ? (IntPtr)1 : IntPtr.Zero);
      viaIme = "imewnd->" + r2.ToInt64();
    }
    return viaTop + " " + viaIme;
  }
  public static string SetConv(IntPtr h, int mode) {
    IntPtr imeWnd = ImmGetDefaultIMEWnd(h);
    string a = "no-imewnd";
    if (imeWnd != IntPtr.Zero) a = "imewnd->" + SendMessage(imeWnd, WM_IME_CONTROL, (IntPtr)IMC_SETCONVERSIONMODE, (IntPtr)mode).ToInt64();
    string b = "top->" + SendMessage(h, WM_IME_CONTROL, (IntPtr)IMC_SETCONVERSIONMODE, (IntPtr)mode).ToInt64();
    return a + " " + b;
  }
  public static void CtrlSpace() {
    keybd_event(0x11, 0, 0, UIntPtr.Zero); keybd_event(0x20, 0, 0, UIntPtr.Zero);
    System.Threading.Thread.Sleep(60);
    keybd_event(0x20, 0, 2, UIntPtr.Zero); keybd_event(0x11, 0, 2, UIntPtr.Zero);
  }
}
'@ -Language CSharp

$log = Join-Path $env:TEMP 'ime-testbox.log'
("== start " + (Get-Date -Format 'HH:mm:ss.fff')) | Set-Content $log -Encoding UTF8

$form = New-Object System.Windows.Forms.Form
$form.Text = 'IME test'
$form.Width = 460; $form.Height = 170
$form.StartPosition = 'CenterScreen'
$tb = New-Object System.Windows.Forms.TextBox
$tb.Dock = 'Fill'
$tb.Font = New-Object System.Drawing.Font('Consolas', 14)
$form.Controls.Add($tb)

$script:done = $false
$timer = New-Object System.Windows.Forms.Timer
$timer.Interval = 500
$timer.Add_Tick({
  if (-not $tb.Focused) { $tb.Focus() }
  $st = [TB]::State($tb.Handle)
  $form.Text = "IME test | " + $st
  if (-not $script:done) {
    $script:done = $true
    ("BEFORE        " + $st) | Add-Content $log -Encoding UTF8
    [TB]::CtrlSpace()
    Start-Sleep -Milliseconds 500
    ("AFTER CTRL+SP " + [TB]::State($tb.Handle)) | Add-Content $log -Encoding UTF8
    [TB]::Shift()
    Start-Sleep -Milliseconds 500
    ("AFTER SHIFT   " + [TB]::State($tb.Handle)) | Add-Content $log -Encoding UTF8
    [TB]::SetConv($tb.Handle, 0) | Add-Content $log -Encoding UTF8
    Start-Sleep -Milliseconds 600
    ("AFTER CONV=0  " + [TB]::State($tb.Handle)) | Add-Content $log -Encoding UTF8
    [TB]::SetConv($tb.Handle, 1) | Add-Content $log -Encoding UTF8
    Start-Sleep -Milliseconds 600
    ("AFTER CONV=1  " + [TB]::State($tb.Handle)) | Add-Content $log -Encoding UTF8
    ("IME_WND       " + [TB]::ImmGetDefaultIMEWnd($form.Handle).ToInt64()) | Add-Content $log -Encoding UTF8
  }
})
$form.Add_Shown({ $tb.Focus(); $timer.Start() })
$killTimer = New-Object System.Windows.Forms.Timer
$killTimer.Interval = $CloseAfterSec * 1000
$killTimer.Add_Tick({ $form.Close() })
$killTimer.Start()
[System.Windows.Forms.Application]::Run($form)
("== end") | Add-Content $log -Encoding UTF8
