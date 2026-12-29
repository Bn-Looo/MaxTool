using System;
using MaxTool.App.Native;
using MaxTool.Core.Services;

internal static class CoreRewriteBatch25Checks
{
    public static void Run(Action<bool, string> verify)
    {
        verify(HotkeyText.Format(0, 0x41) == "A" &&
               HotkeyText.Format(0, 0x30) == "0" &&
               HotkeyText.Format(Win32Interop.HotkeyControlFlag | Win32Interop.HotkeyShiftFlag, 0x4F) == "Ctrl+Shift+O" &&
               HotkeyText.Format(Win32Interop.HotkeyAltFlag | Win32Interop.HotkeyWindowsFlag, 0x74) == "Alt+Win+F5" &&
               HotkeyText.Format(Win32Interop.HotkeyControlFlag, 0x20) == "Ctrl+Space" &&
               HotkeyText.Format(Win32Interop.HotkeyControlFlag, 0x1B) == "Ctrl+Esc" &&
               HotkeyText.Format(0, 0x25) == "Left" &&
               HotkeyText.Format(0, 0x90) == "VK_0x90" &&
               HotkeyText.Format(Win32Interop.HotkeyAltFlag, 0) == string.Empty,
            "Hotkey text covers modifiers in Ctrl/Alt/Shift/Win order plus named and unknown keys.");
        verify(HotkeyText.Format(0, 0x7B) == "F12" &&
               HotkeyText.Format(0, 0x87) == "F24" &&
               HotkeyText.Format(Win32Interop.HotkeyControlFlag | Win32Interop.HotkeyAltFlag | Win32Interop.HotkeyShiftFlag | Win32Interop.HotkeyWindowsFlag, 0x0D) == "Ctrl+Alt+Shift+Win+Enter",
            "Function keys and the full modifier set keep their display order.");
        verify(!GamepadComboRule.IsGlobalCombo(0) &&
               GamepadComboRule.IsGlobalCombo((ushort)XInputButtons.A) &&
               GamepadComboRule.IsGlobalCombo((ushort)XInputButtons.Guide) &&
               GamepadComboRule.IsGlobalCombo((ushort)(XInputButtons.A | XInputButtons.B)) &&
               GamepadComboRule.IsGlobalCombo((ushort)(XInputButtons.Guide | XInputButtons.Start)) &&
               GamepadComboRule.IsGlobalCombo(0xFFFF),
            "A configured single physical/Guide button or multi-button combo is valid; empty remains rejected.");
        verify(Win32Interop.HotkeyNoRepeatFlag == 0x4000 &&
               Win32Interop.HotkeyControlFlag == 2 && Win32Interop.HotkeyShiftFlag == 4 &&
               Win32Interop.HotkeyAltFlag == 1 && Win32Interop.HotkeyWindowsFlag == 8,
            "Hotkey display bits still match the Win32 modifier bits.");
    }
}