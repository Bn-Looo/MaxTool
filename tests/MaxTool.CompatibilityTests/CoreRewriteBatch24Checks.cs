using System;
using System.Runtime.InteropServices;
using MaxTool.App.Native;

internal static class CoreRewriteBatch24Checks
{
    public static void Run(Action<bool, string> verify)
    {
        verify(Win32Interop.ReinstallKeyboardHookMessage == 0x8041u &&
               Win32Interop.ShellD3DFullScreenState == 3 &&
               Win32Interop.WindowShowNoActivateCommand == 4 &&
               Win32Interop.MouseActivateNoActivate == 3 &&
               Win32Interop.SetWindowFrameChangedFlag == 0x0020u &&
               Win32Interop.RawInputDeviceInfoCommand == 0x2000000Bu &&
               Win32Interop.RawInputMessage == 0x00FF,
            "Win32 constants keep their documented values after the split.");
        verify(Win32Interop.SyntheticChordBreakMarker == 0x48444B42u &&
               Win32Interop.ConsoleDisplayStateGuid == new Guid("6FE69556-704A-47A0-8F24-C28D936FDA47"),
            "Chord-break tag and display-state GUID survive the split.");
        verify(Win32Interop.TopmostWindowOrder == new IntPtr(-1) && Win32Interop.NotTopmostWindowOrder == new IntPtr(-2),
            "Topmost pseudo handles are unchanged.");
        verify(Marshal.SizeOf<Win32Interop.RawInputDeviceSpec>() == IntPtr.Size + 8 &&
               Marshal.SizeOf<Win32Interop.RawInputDeviceInfo>() == 32 &&
               Marshal.SizeOf<Win32Interop.RawInputHidInfo>() == 16,
            "Raw-input structures keep their native sizes.");
    }
}
