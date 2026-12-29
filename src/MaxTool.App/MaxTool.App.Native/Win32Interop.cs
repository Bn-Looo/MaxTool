using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using MaxTool.App.Bridge;
using MaxTool.Core.Models;
using MaxTool.Core.Process;

namespace MaxTool.App.Native;

internal static class Win32Interop
{
	public struct PowerBroadcastData
	{
		public PowerBroadcastData() { }

		public Guid PowerSetting = default;

		public uint DataLength = default;

		public byte Data = default;
	}

	public struct WindowRect
	{
		public int Left;

		public int Top;

		public int Right;

		public int Bottom;
	}

	public struct MonitorInfoData
	{
		public int cbSize;

		public WindowRect rcMonitor;

		public WindowRect rcWork;

		public uint dwFlags;
	}

	public struct KeyboardHookData
	{
		public KeyboardHookData() { }

		public uint vkCode = default;

		public uint scanCode = default;

		public uint flags = default;

		public uint time = default;

		public nuint dwExtraInfo = default;
	}

	public struct PixelPoint
	{
		public int X;

		public int Y;
	}

	public struct WindowMessageData
	{
		public nint hwnd;

		public uint message;

		public nint wParam;

		public nint lParam;

		public uint time;

		public PixelPoint pt;

		public uint lPrivate;
	}

	public struct RawInputDeviceSpec
	{
		public ushort usUsagePage;

		public ushort usUsage;

		public uint dwFlags;

		public nint hwndTarget;
	}

	public struct RawInputHeaderData
	{
		public RawInputHeaderData() { }

		public uint dwType = default;

		public uint dwSize = default;

		public nint hDevice = default;

		public nint wParam = default;
	}

	public struct RawKeyboardData
	{
		public RawKeyboardData() { }

		public ushort MakeCode = default;

		public ushort Flags = default;

		public ushort Reserved = default;

		public ushort VKey = default;

		public uint Message = default;

		public uint ExtraInformation = default;
	}

	public struct RawHidData
	{
		public RawHidData() { }

		public uint dwSizeHid = default;

		public uint dwCount = default;
	}

	public struct RawInputHidInfo
	{
		public RawInputHidInfo() { }

		public uint dwVendorId = default;

		public uint dwProductId = default;

		public uint dwVersionNumber = default;

		public ushort usUsagePage = default;

		public ushort usUsage = default;
	}

	[StructLayout(LayoutKind.Explicit, Size = 32)]
	public struct RawInputDeviceInfo
	{
		[FieldOffset(0)]
		public uint cbSize;

		[FieldOffset(4)]
		public uint dwType;

		[FieldOffset(8)]
		public RawInputHidInfo hid;
	}

	private struct DwmMargins
	{
		public int Left;

		public int Right;

		public int Top;

		public int Bottom;
	}

	private struct WindowAccentPolicy
	{
		public int AccentState;

		public int AccentFlags;

		public uint GradientColor;

		public int AnimationId;
	}

	private struct WindowCompositionData
	{
		public int Attribute;

		public nint Data;

		public int SizeOfData;
	}

	private struct NativeInput
	{
		public uint type;

		public NativeInputUnion U;
	}

	[StructLayout(LayoutKind.Explicit)]
	private struct NativeInputUnion
	{
		[FieldOffset(0)]
		public MouseInputData mi;

		[FieldOffset(0)]
		public KeyboardInputData ki;

		[FieldOffset(0)]
		public HardwareInputData hi;
	}

	private struct MouseInputData
	{
		public MouseInputData() { }

		public int dx;

		public int dy;

		public uint mouseData;

		public uint dwFlags;

		public uint time = default;

		public nuint dwExtraInfo = default;
	}

	private struct KeyboardInputData
	{
		public KeyboardInputData() { }

		public ushort wVk;

		public ushort wScan;

		public uint dwFlags;

		public uint time = default;

		public nuint dwExtraInfo;
	}

	private struct HardwareInputData
	{
		public HardwareInputData() { }

		public uint uMsg = default;

		public ushort wParamL = default;

		public ushort wParamH = default;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
	private struct MemoryStatusData
	{
		public uint dwLength;

		public uint dwMemoryLoad;

		public ulong ullTotalPhys;

		public ulong ullAvailPhys;

		public ulong ullTotalPageFile;

		public ulong ullAvailPageFile;

		public ulong ullTotalVirtual;

		public ulong ullAvailVirtual;

		public ulong ullAvailExtendedVirtual;
	}

	public delegate bool WindowEnumerationCallback(nint hWnd, nint lParam);

	public delegate void WindowEventCallback(nint hWinEventHook, uint eventType, nint hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

	[UnmanagedFunctionPointer(CallingConvention.Winapi)]
	public delegate nint KeyboardHookCallback(int nCode, nint wParam, nint lParam);

	public const int HotkeyMessage = 786;

	public const int LowLevelKeyboardHookKind = 13;

	public const int KeyDownMessage = 256;

	public const int KeyUpMessage = 257;

	public const int SystemKeyDownMessage = 260;

	public const int SystemKeyUpMessage = 261;

	public const uint CloseMessage = 16u;

	public const uint QuitMessage = 18u;

	public const uint SystemCommandMessage = 274u;

	public const uint AppMessageBase = 32768u;

	public const uint ReinstallKeyboardHookMessage = 32833u;

	public const nint CloseSystemCommand = 61536;

	public const uint InjectedKeyFlag = 16u;

	public const ushort VirtualKeyControl = 17;

	public const ushort VirtualKeyLeftControl = 162;

	public const ushort VirtualKeyRightControl = 163;

	public const ushort VirtualKeyLeftWindows = 91;

	public const ushort VirtualKeyRightWindows = 92;

	public const ushort VirtualKeyO = 79;

	public const nuint SyntheticChordBreakMarker = 1212435266u;

	public const uint HotkeyAltFlag = 1u;

	public const uint HotkeyControlFlag = 2u;

	public const uint HotkeyShiftFlag = 4u;

	public const uint HotkeyWindowsFlag = 8u;

	public const uint HotkeyNoRepeatFlag = 16384u;

	public const uint MouseInputKind = 0u;

	public const uint KeyboardInputKind = 1u;

	public const uint ExtendedKeyFlag = 1u;

	public const uint KeyUpFlag = 2u;

	public const uint ScanCodeFlag = 8u;

	private const uint MouseMoveFlag = 1u;

	private const uint MouseLeftDownFlag = 2u;

	private const uint MouseLeftUpFlag = 4u;

	private const uint MouseRightDownFlag = 8u;

	private const uint MouseRightUpFlag = 16u;

	private const uint MouseWheelFlag = 2048u;

	public const int WindowStyleSlot = -16;

	public const int WindowExStyleSlot = -20;

	public const int SystemMenuStyle = 524288;

	public const int ExTopmostStyle = 8;

	public const int ExTransparentStyle = 32;

	public const int ExToolWindowStyle = 128;

	public const int ExLayeredStyle = 524288;

	public const int ExNoActivateStyle = 134217728;

	public const int MouseActivateMessage = 33;

	public const int MouseActivateNoActivate = 3;

	public const int NonClientLeftButtonDownMessage = 161;

	public const nint CaptionHitTestValue = 2;

	public const uint PreviousWindowOrder = 3u;

	public const int WindowHideCommand = 0;

	public const int WindowRestoreCommand = 9;

	public const int WindowShowNoActivateCommand = 4;

	public const uint SetWindowNoSizeFlag = 1u;

	public const uint SetWindowNoMoveFlag = 2u;

	public const uint SetWindowNoZOrderFlag = 4u;

	public const uint SetWindowNoActivateFlag = 16u;

	public const uint SetWindowShowFlag = 64u;

	public const uint SetWindowFrameChangedFlag = 32u;

	public const uint SetWindowNoOwnerZOrderFlag = 512u;

	public const uint SetWindowNoSendChangingFlag = 1024u;

	public const uint ForegroundEventType = 3u;

	public const uint MinimizeEndEventType = 23u;

	public const uint WinEventOutOfContext = 0u;

	public const int PowerBroadcastMessage = 536;

	public const int DeviceChangeMessage = 537;

	public const int DeviceArrivalEventType = 32768;

	public const int DeviceRemovalCompleteEventType = 32772;

	public const int DeviceNodesChangedEventType = 7;

	public const uint PowerSuspendEvent = 4u;

	public const uint PowerResumeCriticalEvent = 6u;

	public const uint PowerResumeSuspendEvent = 7u;

	public const uint PowerResumeAutomaticEvent = 18u;

	public const uint PowerSettingChangeEvent = 32787u;

	public const uint DeviceNotifyWindowHandle = 0u;

	public const uint DeviceNotifyCallback = 2u;

	public static readonly Guid ConsoleDisplayStateGuid = new Guid("6FE69556-704A-47A0-8F24-C28D936FDA47");

	public const int AnyForegroundWindowId = -1;

	public const int RawInputMessage = 255;

	public const uint RawInputSinkFlag = 256u;

	public const uint RawInputReadCommand = 268435459u;

	public const uint RawInputDeviceInfoCommand = 536870923u;

	public const uint RawInputKeyboardType = 1u;

	public const uint RawInputHidType = 2u;

	public const ushort RawKeyBreakFlag = 1;

	private const int DwmCloakedAttribute = 14;

	private const int DwmDarkModeAttribute = 20;

	private const int DwmCornerPreferenceAttribute = 33;

	private const int DwmBackdropTypeAttribute = 38;

	private const int DwmCornerRound = 2;

	private const int DwmBackdropNone = 1;

	private const int DwmBackdropMainwindow = 2;

	private const int DwmBackdropTransient = 3;

	private const int WindowCompositionAccentAttribute = 19;

	private const int AccentDisabled = 0;

	private const int AccentAcrylicBlurBehind = 4;

	private const uint ProcessQueryLimitedInformation = 4096u;

	private const uint TokenQueryAccess = 8u;

	private const int TokenElevationInfoClass = 20;

	private const int ShellRunningD3DFullScreen = 3;

	public const int ShellD3DFullScreenState = 3;

	private const uint MonitorNearestDefault = 2u;

	public static readonly nint TopmostWindowOrder = new IntPtr(-1);

	public static readonly nint NotTopmostWindowOrder = new IntPtr(-2);

	private static readonly Lazy<bool> CachedSelfElevated = new Lazy<bool>(ComputeCurrentProcessElevated);

	private static readonly HashSet<string> NonGameFullscreenProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "iexplore", "vlc", "potplayermini", "potplayermini64",
		"mpc-hc", "mpc-hc64", "mpc-be", "mpc-be64", "mpv", "kmplayer", "powerdvd", "wmplayer", "video.ui", "music.ui",
		"photos", "telegram", "discord", "wechat", "weixin", "qq", "dingtalk", "lark", "feishu", "explorer"
	};

	public static Func<int, bool>? IsProcessFrozenPredicate { get; set; }

	[DllImport("user32.dll", EntryPoint = "GetWindowLong", SetLastError = true)]
	public static extern int NativeGetWindowLong(nint window, int index);

	[DllImport("user32.dll", EntryPoint = "SetWindowLong", SetLastError = true)]
	public static extern int NativeSetWindowLong(nint window, int index, int newStyle);

	[DllImport("user32.dll", EntryPoint = "RegisterHotKey", SetLastError = true)]
	public static extern bool NativeRegisterHotKey(nint window, int identifier, uint modifiers, uint virtualKey);

	[DllImport("user32.dll", EntryPoint = "UnregisterHotKey", SetLastError = true)]
	public static extern bool NativeUnregisterHotKey(nint window, int identifier);

	[DllImport("user32.dll", EntryPoint = "GetForegroundWindow")]
	public static extern nint NativeGetForegroundWindow();

	[DllImport("user32.dll", EntryPoint = "SendMessage")]
	public static extern nint NativeSendMessage(nint window, int message, nint wordValue, nint longValue);

	[DllImport("user32.dll", EntryPoint = "SetForegroundWindow")]
	public static extern bool NativeSetForegroundWindow(nint window);

	[DllImport("user32.dll", EntryPoint = "ClipCursor")]
	public static extern bool NativeClipCursor(nint rect);

	[DllImport("user32.dll", EntryPoint = "AllowSetForegroundWindow")]
	public static extern bool NativeAllowSetForegroundWindow(int processId);

	[DllImport("user32.dll", EntryPoint = "SwitchToThisWindow")]
	public static extern void NativeSwitchToThisWindow(nint window, [MarshalAs(UnmanagedType.Bool)] bool alternateTab);

	[DllImport("user32.dll", EntryPoint = "BringWindowToTop")]
	public static extern bool NativeBringWindowToTop(nint window);

	[DllImport("user32.dll", EntryPoint = "ReleaseCapture")]
	public static extern bool NativeReleaseCapture();

	[DllImport("user32.dll", EntryPoint = "SetWindowCompositionAttribute")]
	private static extern int NativeSetWindowCompositionAttribute(nint window, ref WindowCompositionData composition);

	[DllImport("user32.dll", EntryPoint = "SetWindowPos")]
	public static extern bool NativeSetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint notifyFlags);

	[DllImport("user32.dll", EntryPoint = "AttachThreadInput")]
	public static extern bool NativeAttachThreadInput(uint attachThreadId, uint targetThreadId, bool attach);

	[DllImport("user32.dll", EntryPoint = "IsChild")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool NativeIsChild(nint parentWindow, nint window);

	[DllImport("user32.dll", EntryPoint = "IsWindow")]
	public static extern bool NativeIsWindow(nint window);

	[DllImport("user32.dll", EntryPoint = "GetWindow")]
	public static extern nint NativeGetWindow(nint window, uint command);

	[DllImport("user32.dll", EntryPoint = "GetWindowRect")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool NativeGetWindowRect(nint window, out WindowRect rect);

	[DllImport("user32.dll", EntryPoint = "MonitorFromWindow")]
	private static extern nint NativeMonitorFromWindow(nint window, uint notifyFlags);

	[DllImport("user32.dll", EntryPoint = "GetDpiForWindow")]
	private static extern uint NativeGetDpiForWindow(nint window);

	[DllImport("shcore.dll", EntryPoint = "GetDpiForMonitor")]
	private static extern int NativeGetDpiForMonitor(nint monitor, int dpiKind, out uint dpiXValue, out uint dpiYValue);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool NativeGetMonitorInfoW(nint monitor, ref MonitorInfoData monitorInfo);

	[DllImport("user32.dll", EntryPoint = "IsIconic")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool NativeIsIconic(nint window);

	[DllImport("user32.dll", EntryPoint = "ShowWindow")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool NativeShowWindow(nint window, int showCommand);

	[DllImport("user32.dll", EntryPoint = "ShowWindowAsync")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool NativeShowWindowAsync(nint window, int showCommand);

	[DllImport("user32.dll", EntryPoint = "IsHungAppWindow")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool NativeIsHungAppWindow(nint window);

	[DllImport("user32.dll", EntryPoint = "EnumWindows")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool NativeEnumWindows(WindowEnumerationCallback callback, nint longValue);

	[DllImport("user32.dll", EntryPoint = "EnumChildWindows")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool NativeEnumChildWindows(nint parentWindow, WindowEnumerationCallback callback, nint longValue);

	[DllImport("user32.dll", EntryPoint = "SetWinEventHook")]
	public static extern nint NativeSetWinEventHook(uint eventRangeStart, uint eventRangeEnd, nint moduleHandle, WindowEventCallback callback, uint processFilter, uint threadFilter, uint notifyFlags);

	[DllImport("user32.dll", EntryPoint = "UnhookWinEvent")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool NativeUnhookWinEvent(nint hWinEventHook);

	[DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")]
	public static extern uint NativeGetWindowThreadProcessId(nint window, out uint processIdResult);

	[DllImport("kernel32.dll", EntryPoint = "GetCurrentThreadId")]
	public static extern uint NativeGetCurrentThreadId();

	[DllImport("user32.dll", EntryPoint = "RegisterSuspendResumeNotification", SetLastError = true)]
	public static extern nint NativeRegisterSuspendResumeNotification(nint recipient, uint notifyFlags);

	[DllImport("user32.dll", EntryPoint = "UnregisterSuspendResumeNotification", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool NativeUnregisterSuspendResumeNotification(nint notificationHandle);

	[DllImport("user32.dll", EntryPoint = "RegisterPowerSettingNotification", SetLastError = true)]
	public static extern nint NativeRegisterPowerSettingNotification(nint recipient, ref Guid powerSettingId, uint notifyFlags);

	[DllImport("user32.dll", EntryPoint = "UnregisterPowerSettingNotification", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool NativeUnregisterPowerSettingNotification(nint notificationHandle);

	[DllImport("user32.dll", EntryPoint = "SendInput", SetLastError = true)]
	private static extern uint NativeSendInput(uint inputCount, NativeInput[] inputs, int structureSize);

	[DllImport("user32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool AddClipboardFormatListener(nint hwnd);

	[DllImport("user32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool RemoveClipboardFormatListener(nint hwnd);

	public static bool RegisterClipboardListener(nint hwnd)
	{
		if (hwnd != 0)
		{
			return AddClipboardFormatListener(hwnd);
		}
		return false;
	}

	public static void UnregisterClipboardListener(nint hwnd)
	{
		if (hwnd != 0)
		{
			RemoveClipboardFormatListener(hwnd);
		}
	}

	[DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
	private static extern uint NativeMapVirtualKeyW(uint keyCode, uint mapType);

	[DllImport("kernel32.dll", EntryPoint = "OpenProcess", SetLastError = true)]
	private static extern nint NativeOpenProcess(uint access, bool inheritHandle, uint processId);

	[DllImport("kernel32.dll", EntryPoint = "CloseHandle", SetLastError = true)]
	private static extern bool NativeCloseHandle(nint objectHandle);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
	private static extern bool NativeQueryFullProcessImageNameW(nint process, uint notifyFlags, StringBuilder fileNameBuffer, ref uint size);

	[DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")]
	private static extern int NativeDwmSetWindowAttribute(nint window, int attribute, ref int value, int valueSize);

	[DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
	private static extern int NativeDwmGetWindowAttribute(nint window, int attribute, out int value, int valueSize);

	[DllImport("dwmapi.dll", EntryPoint = "DwmExtendFrameIntoClientArea")]
	private static extern int NativeDwmExtendFrameIntoClientArea(nint window, ref DwmMargins insets);

	[DllImport("dwmapi.dll", EntryPoint = "DwmIsCompositionEnabled")]
	private static extern int NativeDwmIsCompositionEnabled(out bool enabled);

	[DllImport("shell32.dll", EntryPoint = "SHQueryUserNotificationState")]
	private static extern int NativeSHQueryUserNotificationState(out int state);

	[DllImport("user32.dll", EntryPoint = "GetDesktopWindow")]
	public static extern nint NativeGetDesktopWindow();

	[DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
	public static extern nint NativeSetWindowsHookExW(int hookKind, KeyboardHookCallback callback, nint module, uint threadId);

	[DllImport("user32.dll", EntryPoint = "UnhookWindowsHookEx", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool NativeUnhookWindowsHookEx(nint hookHandle);

	[DllImport("user32.dll", EntryPoint = "CallNextHookEx")]
	public static extern nint NativeCallNextHookEx(nint hookHandle, int hookCode, nint wordValue, nint longValue);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleHandleW")]
	public static extern nint NativeGetModuleHandleW(string? moduleName);

	[DllImport("user32.dll", EntryPoint = "GetAsyncKeyState")]
	public static extern short NativeGetAsyncKeyState(int virtualKey);

	[DllImport("user32.dll", EntryPoint = "GetKeyState")]
	public static extern short NativeGetKeyState(int virtualKey);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowW")]
	public static extern nint NativeFindWindowW(string? className, string? windowTitle);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW", SetLastError = true)]
	public static extern int NativeGetClassNameW(nint window, StringBuilder className, int capacity);

	[DllImport("user32.dll", EntryPoint = "IsWindowVisible")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool NativeIsWindowVisible(nint window);

	[DllImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool NativePostMessageW(nint window, uint message, nint wordValue, nint longValue);

	[DllImport("user32.dll", EntryPoint = "GetMessageW", SetLastError = true)]
	public static extern int NativeGetMessageW(out WindowMessageData lpMsg, nint window, uint wMsgFilterMin, uint wMsgFilterMax);

	[DllImport("user32.dll", EntryPoint = "PeekMessageW")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool NativePeekMessageW(out WindowMessageData lpMsg, nint window, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

	[DllImport("user32.dll", EntryPoint = "TranslateMessage")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool NativeTranslateMessage(ref WindowMessageData lpMsg);

	[DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
	public static extern nint NativeDispatchMessageW(ref WindowMessageData lpMsg);

	[DllImport("user32.dll", EntryPoint = "PostThreadMessageW", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool NativePostThreadMessageW(uint threadFilter, uint message, nint wordValue, nint longValue);

	[DllImport("advapi32.dll", EntryPoint = "OpenProcessToken", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool NativeOpenProcessToken(nint processHandle, uint access, out nint token);

	[DllImport("advapi32.dll", EntryPoint = "GetTokenInformation", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool NativeGetTokenInformation(nint token, int informationClass, out uint information, uint informationLength, out uint returnedLength);

	[DllImport("kernel32.dll", CharSet = CharSet.Auto, EntryPoint = "GlobalMemoryStatusEx", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool NativeGlobalMemoryStatusEx(ref MemoryStatusData buffer);

	[DllImport("user32.dll", EntryPoint = "RegisterRawInputDevices", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool NativeRegisterRawInputDevices([In] RawInputDeviceSpec[] devices, uint deviceCount, uint structureSize);

	[DllImport("user32.dll", EntryPoint = "GetRawInputData", SetLastError = true)]
	public static extern uint NativeGetRawInputData(nint rawInput, uint command, nint dataBuffer, ref uint sizeInOut, uint headerSize);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetRawInputDeviceInfoW", SetLastError = true)]
	public static extern uint NativeGetRawInputDeviceInfoW(nint device, uint command, nint dataBuffer, ref uint sizeInOut);

	private static NativeInput MakeKeyInput(ushort virtualKey, uint flags = 0u, nuint extraInfo = 0u)
	{
		NativeInput result = default(NativeInput);
		result.type = 1u;
		result.U = new NativeInputUnion
		{
			ki = new KeyboardInputData
			{
				wVk = virtualKey,
				dwFlags = flags,
				dwExtraInfo = extraInfo
			}
		};
		return result;
	}

	private static void DispatchInputs(params NativeInput[] inputs)
	{
		NativeSendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeInput>());
	}

	public static void SendUnicodeText(string text)
	{
		TrySendUnicodeText(text);
	}

	public static bool TrySendUnicodeText(string text)
	{
		if (string.IsNullOrEmpty(text))
		{
			return true;
		}
		List<NativeInput> list = new List<NativeInput>(text.Length * 2);
		for (int i = 0; i < text.Length; i++)
		{
			char c = text[i];
			switch (c)
			{
			case '\r':
				if (i + 1 < text.Length && text[i + 1] == '\n')
				{
					i++;
				}
				AddVk(list, 13);
				continue;
			case '\n':
				AddVk(list, 13);
				continue;
			}
			list.Add(new NativeInput
			{
				type = 1u,
				U = new NativeInputUnion
				{
					ki = new KeyboardInputData
					{
						wVk = 0,
						wScan = c,
						dwFlags = 4u
					}
				}
			});
			list.Add(new NativeInput
			{
				type = 1u,
				U = new NativeInputUnion
				{
					ki = new KeyboardInputData
					{
						wVk = 0,
						wScan = c,
						dwFlags = 6u
					}
				}
			});
		}
		if (list.Count > 0)
		{
			uint sent = NativeSendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf<NativeInput>());
			return sent == (uint)list.Count;
		}
		return true;
		static void AddVk(List<NativeInput> dst, ushort vk)
		{
			ushort wScan = (ushort)NativeMapVirtualKeyW(vk, 0u);
			dst.Add(new NativeInput
			{
				type = 1u,
				U = new NativeInputUnion
				{
					ki = new KeyboardInputData
					{
						wVk = vk,
						wScan = wScan,
						dwFlags = 0u
					}
				}
			});
			dst.Add(new NativeInput
			{
				type = 1u,
				U = new NativeInputUnion
				{
					ki = new KeyboardInputData
					{
						wVk = vk,
						wScan = wScan,
						dwFlags = 2u
					}
				}
			});
		}
	}

	public static void SendVirtualKey(ushort virtualKey, bool ctrl = false, bool shift = false, bool alt = false)
	{
		List<NativeInput> list = new List<NativeInput>(8);
		uint num = (IsExtendedKey(virtualKey) ? 1u : 0u);
		ushort wScan = (ushort)NativeMapVirtualKeyW(virtualKey, 0u);
		if (ctrl)
		{
			list.Add(MakeVk(17, 0u));
		}
		if (alt)
		{
			list.Add(MakeVk(18, 0u));
		}
		if (shift)
		{
			list.Add(MakeVk(16, 0u));
		}
		list.Add(new NativeInput
		{
			type = 1u,
			U = new NativeInputUnion
			{
				ki = new KeyboardInputData
				{
					wVk = virtualKey,
					wScan = wScan,
					dwFlags = num
				}
			}
		});
		list.Add(new NativeInput
		{
			type = 1u,
			U = new NativeInputUnion
			{
				ki = new KeyboardInputData
				{
					wVk = virtualKey,
					wScan = wScan,
					dwFlags = (num | 2u)
				}
			}
		});
		if (shift)
		{
			list.Add(MakeVk(16, 2u));
		}
		if (alt)
		{
			list.Add(MakeVk(18, 2u));
		}
		if (ctrl)
		{
			list.Add(MakeVk(17, 2u));
		}
		NativeSendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf<NativeInput>());
		static NativeInput MakeVk(ushort vk, uint flags)
		{
			NativeInput result = default(NativeInput);
			result.type = 1u;
			result.U = new NativeInputUnion
			{
				ki = new KeyboardInputData
				{
					wVk = vk,
					wScan = (ushort)NativeMapVirtualKeyW(vk, 0u),
					dwFlags = flags
				}
			};
			return result;
		}
	}

	public static async Task<bool> SendKeyHoldAsync(ushort virtualKey, int holdDurationMs = 65)
	{
		ushort wScan = (ushort)NativeMapVirtualKeyW(virtualKey, 0u);
		uint num = (IsExtendedKey(virtualKey) ? 1u : 0u);
		NativeInput nativeInput = default(NativeInput);
		nativeInput.type = 1u;
		nativeInput.U = new NativeInputUnion
		{
			ki = new KeyboardInputData
			{
				wVk = virtualKey,
				wScan = wScan,
				dwFlags = num
			}
		};
		NativeInput nativeInput2 = nativeInput;
		NativeInput release = new NativeInput
		{
			type = 1u,
			U = new NativeInputUnion
			{
				ki = new KeyboardInputData
				{
					wVk = virtualKey,
					wScan = wScan,
					dwFlags = (num | 2u)
				}
			}
		};
		if (NativeSendInput(1u, new NativeInput[1] { nativeInput2 }, Marshal.SizeOf<NativeInput>()) != 1)
		{
			return false;
		}
		await Task.Delay(Math.Clamp(holdDurationMs, 30, 200)).ConfigureAwait(continueOnCapturedContext: false);
		return NativeSendInput(1u, new NativeInput[1] { release }, Marshal.SizeOf<NativeInput>()) == 1;
	}

	public static async Task SendCtrlAltKeyHoldAsync(ushort virtualKey, int holdDurationMs = 65)
	{
		ushort ctrlScan = (ushort)NativeMapVirtualKeyW(17u, 0u);
		ushort altScan = (ushort)NativeMapVirtualKeyW(18u, 0u);
		ushort keyScan = (ushort)NativeMapVirtualKeyW(virtualKey, 0u);
		uint keyFlags = (IsExtendedKey(virtualKey) ? 1u : 0u);
		DispatchInputs(KeyEvt(17, ctrlScan, 0u), KeyEvt(18, altScan, 0u), KeyEvt(virtualKey, keyScan, keyFlags));
		await Task.Delay(Math.Clamp(holdDurationMs, 30, 200)).ConfigureAwait(continueOnCapturedContext: false);
		DispatchInputs(KeyEvt(virtualKey, keyScan, keyFlags | 2u), KeyEvt(18, altScan, 2u), KeyEvt(17, ctrlScan, 2u));
		static NativeInput KeyEvt(ushort vk, ushort scan, uint flags)
		{
			NativeInput result = default(NativeInput);
			result.type = 1u;
			result.U = new NativeInputUnion
			{
				ki = new KeyboardInputData
				{
					wVk = vk,
					wScan = scan,
					dwFlags = flags
				}
			};
			return result;
		}
	}

	public static void SendSyntheticChordBreak()
	{
		DispatchInputs(MakeKeyInput(255, 0u, 1212435266u), MakeKeyInput(255, 2u, 1212435266u));
	}

	public static void SendStandaloneCtrlTap()
	{
		DispatchInputs(MakeKeyInput(17, 0u, 1212435266u), MakeKeyInput(17, 2u, 1212435266u));
	}

	public static void SendWinChord(ushort virtualKey)
	{
		DispatchInputs(MakeKeyInput(91, 0u, 0u), MakeKeyInput(virtualKey, 0u, 0u), MakeKeyInput(virtualKey, 2u, 0u), MakeKeyInput(91, 2u, 0u));
	}

	public static void SendWinCtrlChord(ushort virtualKey)
	{
		DispatchInputs(MakeKeyInput(91, 0u, 0u), MakeKeyInput(162, 0u, 0u), MakeKeyInput(virtualKey, 0u, 0u), MakeKeyInput(virtualKey, 2u, 0u), MakeKeyInput(162, 2u, 0u), MakeKeyInput(91, 2u, 0u));
	}

	public static void SendMouseMove(int dx, int dy)
	{
		if (dx != 0 || dy != 0)
		{
			NativeInput nativeInput = default(NativeInput);
			nativeInput.type = 0u;
			nativeInput.U = new NativeInputUnion
			{
				mi = new MouseInputData
				{
					dx = dx,
					dy = dy,
					dwFlags = 1u
				}
			};
			NativeInput nativeInput2 = nativeInput;
			NativeSendInput(1u, new NativeInput[1] { nativeInput2 }, Marshal.SizeOf<NativeInput>());
		}
	}

	public static void SendMouseButton(bool isLeft, bool isDown)
	{
		uint dwFlags = (isLeft ? (isDown ? 2u : 4u) : (isDown ? 8u : 16u));
		NativeInput nativeInput = default(NativeInput);
		nativeInput.type = 0u;
		nativeInput.U = new NativeInputUnion
		{
			mi = new MouseInputData
			{
				dwFlags = dwFlags
			}
		};
		NativeInput nativeInput2 = nativeInput;
		NativeSendInput(1u, new NativeInput[1] { nativeInput2 }, Marshal.SizeOf<NativeInput>());
	}

	public static void SendMouseWheel(int wheelDelta)
	{
		if (wheelDelta != 0)
		{
			NativeInput nativeInput = default(NativeInput);
			nativeInput.type = 0u;
			nativeInput.U = new NativeInputUnion
			{
				mi = new MouseInputData
				{
					mouseData = (uint)wheelDelta,
					dwFlags = 2048u
				}
			};
			NativeInput nativeInput2 = nativeInput;
			NativeSendInput(1u, new NativeInput[1] { nativeInput2 }, Marshal.SizeOf<NativeInput>());
		}
	}

	public static void SendKeyState(ushort virtualKey, bool isDown)
	{
		if (virtualKey == 0)
		{
			return;
		}
		ushort wScan = (ushort)NativeMapVirtualKeyW(virtualKey, 0u);
		uint dwFlags = (isDown ? 0u : 2u) | (IsExtendedKey(virtualKey) ? 1u : 0u);
		NativeInput nativeInput = new NativeInput
		{
			type = 1u,
			U = new NativeInputUnion
			{
				ki = new KeyboardInputData
				{
					wVk = virtualKey,
					wScan = wScan,
					dwFlags = dwFlags
				}
			}
		};
		NativeSendInput(1u, new NativeInput[1] { nativeInput }, Marshal.SizeOf<NativeInput>());
	}

	public static void SendMouseButtonEx(string button, bool isDown)
	{
		uint dwFlags;
		uint mouseData = 0u;
		switch (button?.ToUpperInvariant())
		{
		case "LEFT":
			dwFlags = (isDown ? 2u : 4u);
			break;
		case "RIGHT":
			dwFlags = (isDown ? 8u : 16u);
			break;
		case "MIDDLE":
			dwFlags = (isDown ? 32u : 64u);
			break;
		case "X1":
			dwFlags = (isDown ? 128u : 256u);
			mouseData = 1u;
			break;
		case "X2":
			dwFlags = (isDown ? 128u : 256u);
			mouseData = 2u;
			break;
		default:
			return;
		}
		NativeInput nativeInput = new NativeInput
		{
			type = 0u,
			U = new NativeInputUnion
			{
				mi = new MouseInputData
				{
					mouseData = mouseData,
					dwFlags = dwFlags
				}
			}
		};
		NativeSendInput(1u, new NativeInput[1] { nativeInput }, Marshal.SizeOf<NativeInput>());
	}

	private static bool IsExtendedKey(ushort virtualKey)
	{
		if ((uint)(virtualKey - 33) <= 7u || (uint)(virtualKey - 45) <= 1u || virtualKey == 0x5B || virtualKey == 0x5C || virtualKey == 163 || virtualKey == 165)
		{
			return true;
		}
		return false;
	}

	public static bool IsCurrentProcessElevated()
	{
		return CachedSelfElevated.Value;
	}

	private static bool ComputeCurrentProcessElevated()
	{
		try
		{
			using WindowsIdentity ntIdentity = WindowsIdentity.GetCurrent();
			return new WindowsPrincipal(ntIdentity).IsInRole(WindowsBuiltInRole.Administrator);
		}
		catch
		{
			return false;
		}
	}

	public static bool IsProcessElevated(uint pid)
	{
		if (pid <= 4)
		{
			return false;
		}
		if (pid == (uint)Environment.ProcessId)
		{
			return IsCurrentProcessElevated();
		}
		nint num = NativeOpenProcess(4096u, inheritHandle: false, pid);
		if (num == 0)
		{
			if (!IsCurrentProcessElevated())
			{
				return Marshal.GetLastWin32Error() == 5;
			}
			return false;
		}
		try
		{
			if (!NativeOpenProcessToken(num, 8u, out var token))
			{
				return !IsCurrentProcessElevated() && Marshal.GetLastWin32Error() == 5;
			}
			try
			{
				if (NativeGetTokenInformation(token, 20, out var information, 4u, out var _))
				{
					return information != 0;
				}
			}
			finally
			{
				NativeCloseHandle(token);
			}
		}
		finally
		{
			NativeCloseHandle(num);
		}
		return false;
	}

	internal static bool TryReadCompanionTargetElevation(uint pid, out bool elevated)
	{
		elevated = false;
		if (pid <= 4)
		{
			return false;
		}
		nint num = NativeOpenProcess(4096u, inheritHandle: false, pid);
		if (num == 0)
		{
			return false;
		}
		try
		{
			if (!NativeOpenProcessToken(num, 8u, out var token))
			{
				return false;
			}
			try
			{
				if (!NativeGetTokenInformation(token, 20, out var information, 4u, out var _))
				{
					return false;
				}
				elevated = information != 0;
				return true;
			}
			finally
			{
				NativeCloseHandle(token);
			}
		}
		finally
		{
			NativeCloseHandle(num);
		}
	}

	public static bool IsWindowProcessElevated(nint hwnd)
	{
		if (hwnd == 0 || !NativeIsWindow(hwnd))
		{
			return false;
		}
		NativeGetWindowThreadProcessId(hwnd, out var processIdResult);
		return IsProcessElevated(processIdResult);
	}

	public static object GetSystemMemoryHealth()
	{
		MemoryStatusData memoryStatusData = default(MemoryStatusData);
		memoryStatusData.dwLength = (uint)Marshal.SizeOf<MemoryStatusData>();
		MemoryStatusData buffer = memoryStatusData;
		if (!NativeGlobalMemoryStatusEx(ref buffer))
		{
			return new
			{
				totalRamGb = 0.0,
				availRamGb = 0.0,
				commitLimitGb = 0.0,
				commitAvailGb = 0.0,
				lowCommitHeadroom = false
			};
		}
		double num = Math.Round((double)buffer.ullTotalPhys / 1073741824.0, 2);
		double availRamGb = Math.Round((double)buffer.ullAvailPhys / 1073741824.0, 2);
		double num2 = Math.Round((double)buffer.ullTotalPageFile / 1073741824.0, 2);
		double num3 = Math.Round((double)buffer.ullAvailPageFile / 1073741824.0, 2);
		bool lowCommitHeadroom = (num <= 20.0 && num2 < 38.0) || num3 < 8.0;
		return new
		{
			totalRamGb = num,
			availRamGb = availRamGb,
			commitLimitGb = num2,
			commitAvailGb = num3,
			lowCommitHeadroom = lowCommitHeadroom
		};
	}

	public static uint GetDpiForMonitorSafe(nint hMonitor)
	{
		if (hMonitor == 0)
		{
			return 0u;
		}
		try
		{
			if (NativeGetDpiForMonitor(hMonitor, 0, out var dpiXValue, out var _) == 0 && dpiXValue >= 96)
			{
				return dpiXValue;
			}
		}
		catch
		{
		}
		return 0u;
	}

	public static uint GetDpiForWindowSafe(nint hwnd)
	{
		try
		{
			return NativeGetDpiForWindow(hwnd);
		}
		catch
		{
			return 0u;
		}
	}

	public static bool TryGetMonitorGeometry(nint hwnd, out MonitorInfoData info, out uint dpi)
	{
		info = default(MonitorInfoData);
		dpi = 96u;
		if (hwnd == 0 || !NativeIsWindow(hwnd))
		{
			return false;
		}
		nint num = NativeMonitorFromWindow(hwnd, 2u);
		if (num == 0)
		{
			return false;
		}
		MonitorInfoData monitorInfoData = default(MonitorInfoData);
		monitorInfoData.cbSize = Marshal.SizeOf<MonitorInfoData>();
		MonitorInfoData monitorInfo = monitorInfoData;
		if (!NativeGetMonitorInfoW(num, ref monitorInfo))
		{
			return false;
		}
		info = monitorInfo;
		uint dpiForMonitorSafe = GetDpiForMonitorSafe(num);
		if (dpiForMonitorSafe >= 96)
		{
			dpi = dpiForMonitorSafe;
		}
		else
		{
			uint dpiForWindowSafe = GetDpiForWindowSafe(hwnd);
			dpi = ((dpiForWindowSafe >= 96) ? dpiForWindowSafe : 96u);
		}
		return true;
	}

	public static bool TryGetMonitorWorkAreaForWindow(nint hwnd, out int left, out int top, out int right, out int bottom)
	{
		left = (top = (right = (bottom = 0)));
		if (hwnd == 0 || !NativeIsWindow(hwnd))
		{
			return false;
		}
		nint num = NativeMonitorFromWindow(hwnd, 2u);
		if (num == 0)
		{
			return false;
		}
		MonitorInfoData monitorInfoData = default(MonitorInfoData);
		monitorInfoData.cbSize = Marshal.SizeOf<MonitorInfoData>();
		if (!NativeGetMonitorInfoW(num, ref monitorInfoData))
		{
			return false;
		}
		left = monitorInfoData.rcWork.Left;
		top = monitorInfoData.rcWork.Top;
		right = monitorInfoData.rcWork.Right;
		bottom = monitorInfoData.rcWork.Bottom;
		return right > left && bottom > top;
	}

	public static void FitWindowToMonitorWorkArea(nint hwnd, int margin = 16)
	{
		if (hwnd == 0 || !NativeIsWindow(hwnd))
		{
			return;
		}
		nint num = NativeMonitorFromWindow(hwnd, 2u);
		if (num == 0)
		{
			return;
		}
		MonitorInfoData monitorInfoData = default(MonitorInfoData);
		monitorInfoData.cbSize = Marshal.SizeOf<MonitorInfoData>();
		MonitorInfoData monitorInfo = monitorInfoData;
		if (NativeGetMonitorInfoW(num, ref monitorInfo) && NativeGetWindowRect(hwnd, out var rect))
		{
			int num2 = monitorInfo.rcWork.Right - monitorInfo.rcWork.Left;
			int num3 = monitorInfo.rcWork.Bottom - monitorInfo.rcWork.Top;
			int num4 = rect.Right - rect.Left;
			int num5 = rect.Bottom - rect.Top;
			WebUiBridge.LogDiag($"[fit] monitor={num} work={monitorInfo.rcWork.Left},{monitorInfo.rcWork.Top},{num2}x{num3} win={num4}x{num5} at {rect.Left},{rect.Top} dpi={GetDpiForWindowSafe(hwnd)}");
			int num6 = Math.Min(num4, Math.Max(1, num2 - margin));
			int num7 = Math.Min(num5, Math.Max(1, num3 - margin));
			bool flag = num6 != num4 || num7 != num5;
			bool flag2 = rect.Left >= monitorInfo.rcWork.Left && rect.Top >= monitorInfo.rcWork.Top && rect.Right <= monitorInfo.rcWork.Right && rect.Bottom <= monitorInfo.rcWork.Bottom;
			if (!(!flag && flag2))
			{
				int x = (flag ? (monitorInfo.rcWork.Left + (num2 - num6) / 2) : Math.Clamp(rect.Left, monitorInfo.rcWork.Left, monitorInfo.rcWork.Right - num6));
				int y = (flag ? (monitorInfo.rcWork.Top + (num3 - num7) / 2) : Math.Clamp(rect.Top, monitorInfo.rcWork.Top, monitorInfo.rcWork.Bottom - num7));
				NativeSetWindowPos(hwnd, 0, x, y, num6, num7, 20u);
			}
		}
	}

	public static void HideNativeCaptionButtons(nint hwnd)
	{
		if (hwnd == 0)
		{
			return;
		}
		try
		{
			int num = NativeGetWindowLong(hwnd, -16);
			if (((uint)num & 0x80000u) != 0)
			{
				NativeSetWindowLong(hwnd, -16, num & -524289);
				NativeSetWindowPos(hwnd, 0, 0, 0, 0, 0, 55u);
			}
		}
		catch
		{
		}
	}

	public static void EnableRoundedCorners(nint hwnd)
	{
		if (hwnd == 0)
		{
			return;
		}
		try
		{
			int value = 2;
			NativeDwmSetWindowAttribute(hwnd, 33, ref value, 4);
		}
		catch
		{
		}
	}

	public static bool IsWin11BackdropSupported()
	{
		return OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621);
	}

	public static bool IsDwmCompositionEnabled()
	{
		try
		{
			if (NativeDwmIsCompositionEnabled(out var enabled) == 0)
			{
				return enabled;
			}
		}
		catch
		{
		}
		return true;
	}

	public static bool ApplyWindowBackdrop(nint hwnd, WindowBackdropMode mode)
	{
		if (hwnd == 0)
		{
			return false;
		}
		try
		{
			bool flag = mode != WindowBackdropMode.None;
			int num = (((uint)mode <= 1u || mode == WindowBackdropMode.MicaDark) ? 1 : 0);
			TrySetAccentPolicy(hwnd, 0, 0u);
			int value = ((num != 0) ? 1 : 0);
			NativeDwmSetWindowAttribute(hwnd, 20, ref value, 4);
			DwmMargins dwmMargins = default(DwmMargins);
			dwmMargins.Left = -1;
			dwmMargins.Right = -1;
			dwmMargins.Top = -1;
			dwmMargins.Bottom = -1;
			DwmMargins insets = dwmMargins;
			NativeDwmExtendFrameIntoClientArea(hwnd, ref insets);
			if (!IsWin11BackdropSupported())
			{
				return false;
			}
			int num2;
			switch (mode)
			{
			case WindowBackdropMode.AcrylicDark:
			case WindowBackdropMode.AcrylicLight:
				num2 = 3;
				break;
			case WindowBackdropMode.MicaDark:
			case WindowBackdropMode.MicaLight:
				num2 = 2;
				break;
			default:
				num2 = 1;
				break;
			}
			int value2 = num2;
			return NativeDwmSetWindowAttribute(hwnd, 38, ref value2, 4) == 0 && flag;
		}
		catch
		{
			return false;
		}
	}

	private static bool TrySetAccentPolicy(nint hwnd, int state, uint tint)
	{
		WindowAccentPolicy windowAccentPolicy = default(WindowAccentPolicy);
		windowAccentPolicy.AccentState = state;
		windowAccentPolicy.AccentFlags = ((state == 4) ? 2 : 0);
		windowAccentPolicy.GradientColor = tint;
		windowAccentPolicy.AnimationId = 0;
		WindowAccentPolicy structure = windowAccentPolicy;
		int num = Marshal.SizeOf<WindowAccentPolicy>();
		nint num2 = Marshal.AllocHGlobal(num);
		try
		{
			Marshal.StructureToPtr(structure, num2, fDeleteOld: false);
			WindowCompositionData windowCompositionData = default(WindowCompositionData);
			windowCompositionData.Attribute = 19;
			windowCompositionData.Data = num2;
			windowCompositionData.SizeOfData = num;
			WindowCompositionData composition = windowCompositionData;
			return NativeSetWindowCompositionAttribute(hwnd, ref composition) != 0;
		}
		catch
		{
			return false;
		}
		finally
		{
			Marshal.FreeHGlobal(num2);
		}
	}

	public static void BeginWindowDrag(nint hwnd)
	{
		if (hwnd != 0)
		{
			NativeReleaseCapture();
			NativeSendMessage(hwnd, 161, 2, 0);
		}
	}

	public static bool ForceForegroundOverlay(nint hwnd)
	{
		return ForceForegroundWindow(hwnd, makeTopmost: true);
	}

	public static bool IsWindowFrozenOrHung(nint hwnd)
	{
		if (hwnd == 0 || !NativeIsWindow(hwnd))
		{
			return false;
		}
		try
		{
			if (NativeIsHungAppWindow(hwnd))
			{
				return true;
			}
			NativeGetWindowThreadProcessId(hwnd, out var processIdResult);
			if (processIdResult != 0)
			{
				Func<int, bool>? isProcessFrozenPredicate = IsProcessFrozenPredicate;
				if (isProcessFrozenPredicate != null && isProcessFrozenPredicate((int)processIdResult))
				{
					return true;
				}
			}
		}
		catch
		{
		}
		return false;
	}

	public static nint FindMainWindowForProcess(int pid)
	{
		if (pid <= 0)
		{
			return 0;
		}
		nint visible = 0;
		nint fallback = 0;
		try
		{
			NativeEnumWindows(delegate(nint candidate, nint _)
			{
				NativeGetWindowThreadProcessId(candidate, out var processIdResult);
				if (processIdResult != (uint)pid || NativeGetWindow(candidate, 4u) != 0)
				{
					return true;
				}
				if ((NativeIsWindowVisible(candidate) || NativeIsIconic(candidate)) && visible == 0)
				{
					visible = candidate;
				}
				if (fallback == 0)
				{
					fallback = candidate;
				}
				return visible == 0;
			}, 0);
		}
		catch
		{
		}
		if (visible == 0)
		{
			return fallback;
		}
		return visible;
	}

	public static bool ForceForegroundWindow(nint hwnd, bool makeTopmost)
	{
		if (hwnd == 0 || !NativeIsWindow(hwnd) || IsWindowFrozenOrHung(hwnd))
		{
			return false;
		}
		int num = NativeGetWindowLong(hwnd, -20);
		if (((uint)num & 0x8000000u) != 0)
		{
			NativeSetWindowLong(hwnd, -20, num & -134217729);
		}
		if (makeTopmost)
		{
			try
			{
				NativeClipCursor(0);
			}
			catch
			{
			}
			NativeSetWindowPos(hwnd, TopmostWindowOrder, 0, 0, 0, 0, 67u);
		}
		try
		{
			NativeAllowSetForegroundWindow(-1);
		}
		catch
		{
		}
		nint num2 = NativeGetForegroundWindow();
		uint num3 = NativeGetCurrentThreadId();
		uint processIdResult;
		uint num4 = ((num2 != 0 && !IsWindowFrozenOrHung(num2)) ? NativeGetWindowThreadProcessId(num2, out processIdResult) : 0u);
		bool flag = false;
		try
		{
			if (num4 != 0 && num4 != num3)
			{
				flag = NativeAttachThreadInput(num3, num4, attach: true);
			}
			NativeBringWindowToTop(hwnd);
			NativeSetForegroundWindow(hwnd);
		}
		finally
		{
			if (flag)
			{
				NativeAttachThreadInput(num3, num4, attach: false);
			}
		}
		if (NativeGetForegroundWindow() != 0 && !IsWindowOrChildForeground(hwnd))
		{
			SendSyntheticChordBreak();
			NativeBringWindowToTop(hwnd);
			NativeSetForegroundWindow(hwnd);
			if (!IsWindowOrChildForeground(hwnd))
			{
				NativeSwitchToThisWindow(hwnd, alternateTab: true);
			}
		}
		if (makeTopmost)
		{
			NativeSetWindowPos(hwnd, TopmostWindowOrder, 0, 0, 0, 0, 67u);
		}
		return IsWindowOrChildForeground(hwnd);
	}

	public static bool IsWindowOrChildForeground(nint hwnd)
	{
		if (hwnd == 0)
		{
			return false;
		}
		nint num = NativeGetForegroundWindow();
		if (num != 0)
		{
			if (num != hwnd)
			{
				return NativeIsChild(hwnd, num);
			}
			return true;
		}
		return false;
	}

	public static bool IsWindowCloaked(nint hwnd)
	{
		if (hwnd == 0)
		{
			return false;
		}
		try
		{
			int value;
			return NativeDwmGetWindowAttribute(hwnd, 14, out value, 4) == 0 && value != 0;
		}
		catch
		{
			return false;
		}
	}

	public static bool HasVisibleWindowAbove(nint targetHwnd, nint allowedAboveHwnd = 0)
	{
		if (targetHwnd == 0 || !NativeIsWindow(targetHwnd))
		{
			return false;
		}
		nint num = NativeGetWindow(targetHwnd, 3u);
		int num2 = 0;
		while (num != 0 && num2++ < 64)
		{
			if (num != allowedAboveHwnd && NativeIsWindowVisible(num) && !IsWindowCloaked(num) && NativeGetWindowRect(num, out var rect) && rect.Right - rect.Left > 1 && rect.Bottom - rect.Top > 1)
			{
				return true;
			}
			num = NativeGetWindow(num, 3u);
		}
		return false;
	}

	public static bool HasLightweightTopmostCover(nint targetHwnd, nint allowedAboveHwnd = 0)
	{
		if (targetHwnd == 0 || !NativeIsWindow(targetHwnd) || !NativeGetWindowRect(targetHwnd, out var rect))
		{
			return false;
		}
		nint num = NativeGetWindow(targetHwnd, 3u);
		int num2 = 0;
		while (num != 0 && num2++ < 20)
		{
			if (num != allowedAboveHwnd && NativeIsWindowVisible(num) && NativeGetWindowRect(num, out var rect2) && rect2.Right - rect2.Left > 8 && rect2.Bottom - rect2.Top > 8 && rect2.Left < rect.Right && rect2.Right > rect.Left && rect2.Top < rect.Bottom && rect2.Bottom > rect.Top)
			{
				return true;
			}
			num = NativeGetWindow(num, 3u);
		}
		return false;
	}

	public static int QueryUserNotificationState()
	{
		try
		{
			int state;
			return (NativeSHQueryUserNotificationState(out state) == 0) ? state : (-1);
		}
		catch
		{
			return -1;
		}
	}

	internal static ExclusiveState QueryExclusiveState()
	{
		switch (QueryUserNotificationState())
		{
		case 3:
			return ExclusiveState.Exclusive;
		case 1:
		case 2:
		case 4:
		case 5:
		case 6:
		case 7:
			return ExclusiveState.NotExclusive;
		default:
			return ExclusiveState.Unknown;
		}
	}

	public static bool IsD3DExclusiveFullscreenActive()
	{
		return QueryExclusiveState() == ExclusiveState.Exclusive;
	}

	public static bool IsForegroundFullscreenGameActive(out nint hwnd)
	{
		hwnd = 0;
		try
		{
			nint num = NativeGetForegroundWindow();
			if (num == 0 || !NativeIsWindow(num) || !NativeIsWindowVisible(num) || IsWindowCloaked(num))
			{
				return false;
			}
			NativeGetWindowThreadProcessId(num, out var processIdResult);
			if (processIdResult == 0 || processIdResult == (uint)Environment.ProcessId || IsShellOrDesktopWindow(num))
			{
				return false;
			}
			string? text = TryGetProcessName(processIdResult);
			if (text != null && NonGameFullscreenProcesses.Contains(text))
			{
				return false;
			}
			nint num2 = NativeMonitorFromWindow(num, 2u);
			if (num2 == 0)
			{
				return false;
			}
			MonitorInfoData monitorInfoData = default(MonitorInfoData);
			monitorInfoData.cbSize = Marshal.SizeOf<MonitorInfoData>();
			MonitorInfoData monitorInfo = monitorInfoData;
			if (!NativeGetMonitorInfoW(num2, ref monitorInfo) || !NativeGetWindowRect(num, out var rect))
			{
				return false;
			}
			int num3 = rect.Right - rect.Left;
			int num4 = rect.Bottom - rect.Top;
			if (num3 < 480 || num4 < 320)
			{
				return false;
			}
			if (rect.Left > monitorInfo.rcMonitor.Left + 2 || rect.Top > monitorInfo.rcMonitor.Top + 2 || rect.Right < monitorInfo.rcMonitor.Right - 2 || rect.Bottom < monitorInfo.rcMonitor.Bottom - 2)
			{
				return false;
			}
			hwnd = num;
			return true;
		}
		catch
		{
			hwnd = 0;
			return false;
		}
	}

	public static bool IsFullscreenGameActive(out nint hwnd)
	{
		if (IsD3DExclusiveFullscreenActive())
		{
			hwnd = NativeGetForegroundWindow();
			return true;
		}
		return IsForegroundFullscreenGameActive(out hwnd);
	}

	public static bool IsShellOrDesktopWindow(nint hwnd)
	{
		StringBuilder stringBuilder = new StringBuilder(64);
		if (NativeGetClassNameW(hwnd, stringBuilder, stringBuilder.Capacity) <= 0)
		{
			return false;
		}
		switch (stringBuilder.ToString())
		{
		case "Progman":
		case "WorkerW":
		case "Shell_TrayWnd":
		case "Shell_SecondaryTrayWnd":
		case "Windows.UI.Core.CoreWindow":
		case "ForegroundStaging":
		case "MultitaskingViewFrame":
		case "XamlExplorerHostIslandWindow":
		case "TaskListThumbnailWnd":
			return true;
		default:
			return false;
		}
	}

	private static string? TryGetProcessName(uint pid)
	{
		try
		{
			using Process process = Process.GetProcessById((int)pid);
			return process.ProcessName;
		}
		catch
		{
			return null;
		}
	}

	public static void RaiseTopmostNoActivate(nint hwnd, bool forceReband = false, nint allowedAboveHwnd = 0)
	{
		if (hwnd != 0 && NativeIsWindow(hwnd))
		{
			int num = NativeGetWindowLong(hwnd, -20);
			if ((num & 8) == 0)
			{
				NativeSetWindowLong(hwnd, -20, num | 8);
			}
			if (forceReband)
			{
				NativeSetWindowPos(hwnd, NotTopmostWindowOrder, 0, 0, 0, 0, 1555u);
			}
			NativeSetWindowPos(hwnd, TopmostWindowOrder, 0, 0, 0, 0, 1619u);
		}
	}

	public static void ShowNoActivate(nint hwnd)
	{
		if (hwnd != 0 && NativeIsWindow(hwnd))
		{
			NativeShowWindow(hwnd, 4);
			NativeSetWindowPos(hwnd, TopmostWindowOrder, 0, 0, 0, 0, 83u);
		}
	}

	public static void ApplyNoActivateOverlayStyle(nint hwnd)
	{
		if (hwnd == 0 || !NativeIsWindow(hwnd))
		{
			return;
		}
		int num = NativeGetWindowLong(hwnd, -20);
		int num2 = num | 0x8000000 | 0x80 | 8;
		if (num != num2)
		{
			NativeSetWindowLong(hwnd, -20, num2);
		}
		NativeEnumChildWindows(hwnd, delegate(nint child, nint _)
		{
			int num3 = NativeGetWindowLong(child, -20);
			if ((num3 & 0x8000000) == 0)
			{
				NativeSetWindowLong(child, -20, num3 | 0x8000000);
			}
			return true;
		}, 0);
	}

	public static void ApplyFocusableTopmostOverlayStyle(nint hwnd)
	{
		if (hwnd == 0 || !NativeIsWindow(hwnd))
		{
			return;
		}
		int num = NativeGetWindowLong(hwnd, -20);
		int num2 = (num | 0x80 | 8) & -134217729;
		if (num != num2)
		{
			NativeSetWindowLong(hwnd, -20, num2);
		}
		NativeEnumChildWindows(hwnd, delegate(nint child, nint _)
		{
			int num3 = NativeGetWindowLong(child, -20);
			if (((uint)num3 & 0x8000000u) != 0)
			{
				NativeSetWindowLong(child, -20, num3 & -134217729);
			}
			return true;
		}, 0);
	}

	public static void ParkWindowOffscreenNoActivate(nint hwnd)
	{
		if (hwnd != 0 && NativeIsWindow(hwnd))
		{
			NativeSetWindowPos(hwnd, 0, -32000, -32000, 0, 0, 1557u);
		}
	}

	public static void RestoreWindowFocusIfValid(nint hwnd)
	{
		if (hwnd != 0 && NativeIsWindow(hwnd) && !IsWindowFrozenOrHung(hwnd))
		{
			if (NativeIsIconic(hwnd))
			{
				NativeShowWindowAsync(hwnd, 9);
			}
			ForceForegroundWindow(hwnd, makeTopmost: false);
		}
	}

	public static ForegroundProcessSnapshot? GetForegroundProcessSnapshot()
	{
		try
		{
			nint num = NativeGetForegroundWindow();
			if (num == 0)
			{
				return null;
			}
			NativeGetWindowThreadProcessId(num, out var processIdResult);
			if (processIdResult == 0)
			{
				return null;
			}
			string? text = QueryProcessPath(processIdResult);
			if (string.IsNullOrWhiteSpace(text))
			{
				using Process process = Process.GetProcessById((int)processIdResult);
				text = process.MainModule?.FileName;
				if (string.IsNullOrWhiteSpace(text))
				{
					return null;
				}
			}
			return new ForegroundProcessSnapshot((int)processIdResult, num, Path.GetFileNameWithoutExtension(text), text);
		}
		catch
		{
			return null;
		}
	}

	private static string? QueryProcessPath(uint pid)
	{
		nint num = NativeOpenProcess(4096u, inheritHandle: false, pid);
		if (num == 0)
		{
			return null;
		}
		try
		{
			StringBuilder stringBuilder = new StringBuilder(1024);
			uint size = (uint)stringBuilder.Capacity;
			return NativeQueryFullProcessImageNameW(num, 0u, stringBuilder, ref size) ? stringBuilder.ToString() : null;
		}
		finally
		{
			NativeCloseHandle(num);
		}
	}

	public static string GetForegroundWindowClassName()
	{
		try
		{
			nint num = NativeGetForegroundWindow();
			if (num == 0)
			{
				return string.Empty;
			}
			StringBuilder stringBuilder = new StringBuilder(128);
			int num2 = NativeGetClassNameW(num, stringBuilder, stringBuilder.Capacity);
			return (num2 > 0) ? stringBuilder.ToString(0, num2) : string.Empty;
		}
		catch
		{
			return string.Empty;
		}
	}
}
