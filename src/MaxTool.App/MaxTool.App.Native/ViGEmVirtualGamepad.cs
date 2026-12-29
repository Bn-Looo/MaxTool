#define TRACE
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace MaxTool.App.Native;

internal sealed class ViGEmVirtualGamepad : IDisposable
{
	private struct DeviceInterfaceInfo
	{
		public uint ByteSize;

		public Guid InterfaceGuid;

		public uint Flags;

		public nint ReservedArea;
	}

	private struct ProtocolHandshake
	{
		public uint Size;

		public uint ProtocolNumber;
	}

	private struct PlugRequest
	{
		public uint Size;

		public uint DeviceSerial;

		public uint TargetKind;

		public ushort VendorCode;

		public ushort ProductCode;
	}

	private struct SerialRequest
	{
		public uint Size;

		public uint DeviceSerial;
	}

	private struct XusbPacket
	{
		public uint Size;

		public uint DeviceSerial;

		public ViGEmXusbReport Payload;
	}

	[StructLayout(LayoutKind.Sequential, Pack = 1)]
	private struct Ds4Packet
	{
		public uint Size;

		public uint DeviceSerial;

		public ViGEmDs4ReportEx Payload;
	}

	private struct SlotQuery
	{
		public uint Size;

		public uint DeviceSerial;

		public uint SlotNumber;
	}

	public const string OfficialViGEmBusInstallerUrl = "https://github.com/nefarius/ViGEmBus/releases/download/v1.22.0/ViGEmBus_1.22.0_x64_x86_arm64.exe";

	public const string OfficialHidHideReleasesUrl = "https://github.com/nefarius/HidHide/releases/latest";

	private static readonly Guid BusInterfaceGuid = new Guid(2531535650u, 62953, 17144, 176, 67, 237, 15, 147, 47, 1, 79);

	private const uint BusKind = 42u;

	private const uint BufferedMethod = 0u;

	private const uint AccessReadBit = 1u;

	private const uint AccessWriteBit = 2u;

	private const uint ProtocolRevision = 1u;

	private const uint XboxTargetCode = 0u;

	private const uint Ds4TargetCode = 2u;

	private const ushort XboxVendor = 1118;

	private const ushort XboxProduct = 654;

	private const ushort SonyVendor = 1356;

	private const ushort SonyProduct = 1476;

	internal static readonly uint IoctlPluginTarget = ComposeIoctl(42u, 2049u, 0u, 2u);

	internal static readonly uint IoctlUnplugTarget = ComposeIoctl(42u, 2050u, 0u, 2u);

	internal static readonly uint IoctlCheckVersion = ComposeIoctl(42u, 2051u, 0u, 2u);

	internal static readonly uint IoctlWaitDeviceReady = ComposeIoctl(42u, 2052u, 0u, 2u);

	internal static readonly uint IoctlXusbRequestNotification = ComposeIoctl(42u, 2561u, 0u, 3u);

	internal static readonly uint IoctlXusbSubmitReport = ComposeIoctl(42u, 2562u, 0u, 2u);

	internal static readonly uint IoctlDs4SubmitReportEx = ComposeIoctl(42u, 2563u, 0u, 2u);

	internal static readonly uint IoctlDs4RequestNotification = ComposeIoctl(42u, 2564u, 0u, 2u);

	internal static readonly uint IoctlXusbGetUserIndex = ComposeIoctl(42u, 2567u, 0u, 3u);

	private const uint PresentFlag = 2u;

	private const uint InterfaceFlag = 16u;

	private const uint GenericReadBit = 2147483648u;

	private const uint GenericWriteBit = 1073741824u;

	private const uint ShareReadMode = 1u;

	private const uint ShareWriteMode = 2u;

	private const uint OpenExistingMode = 3u;

	private const uint NormalAttribute = 128u;

	private const uint NoBufferingFlag = 536870912u;

	private const uint WriteThroughFlag = 2147483648u;

	private const uint OverlappedFlag = 1073741824u;

	private const int PendingStatus = 997;

	private const int InvalidParamStatus = 87;

	private const uint WaitOk = 0u;

	private readonly object _gate = new object();

	private readonly Action<int?> _ignoredSlotUpdater;

	private SafeFileHandle? _deviceHandle;

	private nint _eventHandle = IntPtr.Zero;

	private nint _notifyEventHandle = IntPtr.Zero;

	private Thread? _notifyThread;

	private volatile bool _notifyStopping;

	private uint _deviceSerial;

	private bool _ds4Mode;

	private int? _slotNumber;

	private long _slotProbedAt;

	private string _lastFault = string.Empty;

	private bool _released;

	public bool IsDualShock4Mode
	{
		get
		{
			lock (_gate)
			{
				return _ds4Mode;
			}
		}
	}

	public bool IsConnected
	{
		get
		{
			lock (_gate)
			{
				SafeFileHandle? deviceHandle = _deviceHandle;
				return deviceHandle != null && !deviceHandle.IsInvalid && !deviceHandle.IsClosed && _deviceSerial != 0;
			}
		}
	}

	public int? AssignedUserIndex
	{
		get
		{
			lock (_gate)
			{
				return _slotNumber;
			}
		}
	}

	public string LastError
	{
		get
		{
			lock (_gate)
			{
				return _lastFault;
			}
		}
	}

	public event Action<byte, byte>? RumbleReceived;

	internal static uint ComposeIoctl(uint kind, uint functionId, uint methodBits, uint accessBits)
	{
		return (kind << 16) | (accessBits << 14) | (functionId << 2) | methodBits;
	}

	[DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetClassDevs", SetLastError = true)]
	private static extern nint NativeGetClassDevs(ref Guid classGuid, nint enumerator, nint hwndParent, uint flags);

	[DllImport("setupapi.dll", EntryPoint = "SetupDiEnumDeviceInterfaces", SetLastError = true)]
	private static extern bool NativeEnumDeviceInterfaces(nint deviceInfoSet, nint deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref DeviceInterfaceInfo deviceInterfaceData);

	[DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetDeviceInterfaceDetail", SetLastError = true)]
	private static extern bool NativeGetInterfaceDetail(nint deviceInfoSet, ref DeviceInterfaceInfo deviceInterfaceData, nint deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize, out uint requiredSize, nint deviceInfoData);

	[DllImport("setupapi.dll", EntryPoint = "SetupDiDestroyDeviceInfoList", SetLastError = true)]
	private static extern bool NativeDestroyDeviceList(nint deviceInfoSet);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateFile", SetLastError = true)]
	private static extern SafeFileHandle NativeCreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode, nint lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, nint hTemplateFile);

	[DllImport("kernel32.dll", EntryPoint = "DeviceIoControl", SetLastError = true)]
	private static extern bool NativeDeviceIoControl(SafeFileHandle hDevice, uint dwIoControlCode, nint lpInBuffer, uint nInBufferSize, nint lpOutBuffer, uint nOutBufferSize, out uint lpBytesReturned, ref NativeOverlapped lpOverlapped);

	[DllImport("kernel32.dll", EntryPoint = "GetOverlappedResult", SetLastError = true)]
	private static extern bool NativeGetOverlappedResult(SafeFileHandle hFile, ref NativeOverlapped lpOverlapped, out uint lpNumberOfBytesTransferred, bool bWait);

	[DllImport("kernel32.dll", EntryPoint = "CancelIoEx", SetLastError = true)]
	private static extern bool NativeCancelIo(SafeFileHandle hFile, ref NativeOverlapped lpOverlapped);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateEvent", SetLastError = true)]
	private static extern nint NativeCreateEvent(nint lpEventAttributes, bool bManualReset, bool bInitialState, string? lpName);

	[DllImport("kernel32.dll", EntryPoint = "WaitForSingleObject", SetLastError = true)]
	private static extern uint NativeWaitSingle(nint hHandle, uint dwMilliseconds);

	[DllImport("kernel32.dll", EntryPoint = "CloseHandle", SetLastError = true)]
	private static extern bool NativeCloseHandle(nint hObject);

	public ViGEmVirtualGamepad(Action<int?>? ignoredSlotUpdater = null)
	{
		_ignoredSlotUpdater = ignoredSlotUpdater ?? new Action<int?>(XInputInterop.SetIgnoredVirtualSlot);
	}

	public static bool IsDriverInstalled()
	{
		string? interfacePath;
		return LocateBusInterface(out interfacePath);
	}

	public static bool IsHidHideInstalled()
	{
		try
		{
			using RegistryKey? registryKey = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Services\\HidHide");
			if (registryKey != null)
			{
				return true;
			}
			using RegistryKey? regInstall = Registry.LocalMachine.OpenSubKey("SOFTWARE\\Nefarius Software Solutions e.U.\\HidHide");
			string? installDir = regInstall?.GetValue("Path")?.ToString();
			if (!string.IsNullOrWhiteSpace(installDir) && (File.Exists(Path.Combine(installDir, "x64", "HidHideCLI.exe")) || File.Exists(Path.Combine(installDir, "x64", "HidHideClient.exe"))))
			{
				return true;
			}
		}
		catch
		{
		}
		try
		{
			DriveInfo[] drives = DriveInfo.GetDrives();
			foreach (DriveInfo driveInfo in drives)
			{
				if (driveInfo.DriveType == DriveType.Fixed)
				{
					string root = driveInfo.RootDirectory.FullName;
					if (File.Exists(Path.Combine(root, "Program Files", "Nefarius Software Solutions", "HidHide", "x64", "HidHideCLI.exe")) || File.Exists(Path.Combine(root, "Program Files", "Nefarius Software Solutions", "HidHide", "x64", "HidHideClient.exe")))
					{
						return true;
					}
				}
			}
		}
		catch
		{
		}
		return false;
	}

	public bool TryConnect(out string failure)
	{
		return TryConnect(useDualShock4: false, out failure);
	}

	public bool TryConnect(bool useDualShock4, out string failure)
	{
		lock (_gate)
		{
			if (_released)
			{
				return Reject("虚拟手柄服务已释放", out failure);
			}
			if (HasOpenDeviceLocked() && _deviceSerial != 0 && _ds4Mode == useDualShock4)
			{
				failure = string.Empty;
				return true;
			}
			DetachLocked();
			if (!LocateBusInterface(out string? interfacePath) || string.IsNullOrWhiteSpace(interfacePath))
			{
				return Reject("未检测到 ViGEmBus 虚拟手柄驱动，请先点击一键安装。", out failure);
			}
			SafeFileHandle safeFileHandle = NativeCreateFile(interfacePath, 3221225472u, 3u, IntPtr.Zero, 3u, 3758096512u, IntPtr.Zero);
			if (safeFileHandle.IsInvalid)
			{
				int lastWin32Error = Marshal.GetLastWin32Error();
				safeFileHandle.Dispose();
				return Reject($"无法打开 ViGEmBus 总线设备 (Win32={lastWin32Error})", out failure);
			}
			nint num = NativeCreateEvent(IntPtr.Zero, bManualReset: false, bInitialState: false, null);
			if (num == IntPtr.Zero)
			{
				safeFileHandle.Dispose();
				return Reject("创建 ViGEmBus I/O 事件失败", out failure);
			}
			_deviceHandle = safeFileHandle;
			_eventHandle = num;
			ProtocolHandshake protocolHandshake = default(ProtocolHandshake);
			protocolHandshake.Size = (uint)Marshal.SizeOf<ProtocolHandshake>();
			protocolHandshake.ProtocolNumber = 1u;
			ProtocolHandshake body = protocolHandshake;
			if (!SendBufferedLocked(IoctlCheckVersion, body, 2000u, out var lastErrorCode))
			{
				DetachLocked();
				return Reject($"ViGEmBus 驱动协议版本握手失败 (Win32={lastErrorCode})，请升级至 v1.22.0", out failure);
			}
			uint num2 = 0u;
			for (uint num3 = 1u; num3 <= 16; num3++)
			{
				if (num2 != 0)
				{
					break;
				}
				num2 = PlugDeviceLocked(num3, useDualShock4);
			}
			if (num2 == 0)
			{
				DetachLocked();
				return Reject("ViGEmBus 无可用虚拟手柄槽位（最多同时挂载 16 个）。", out failure);
			}
			_deviceSerial = num2;
			_ds4Mode = useDualShock4;
			_lastFault = string.Empty;
			if (!useDualShock4)
			{
				for (int i = 0; i < 5; i++)
				{
					if (RefreshSlotLocked())
					{
						break;
					}
					Thread.Sleep(45);
				}
			}
			Trace.WriteLine($"[ViGEm] Connected virtual {(useDualShock4 ? "DualShock 4" : "Xbox 360")} target serial={_deviceSerial}, userIndex={_slotNumber?.ToString() ?? "n/a"}");
			StartNotificationListenerLocked();
			failure = string.Empty;
			return true;
		}
	}

	public static ushort ApplyAbxySwap(ushort xboxButtons)
	{
		ushort num = (ushort)(xboxButtons & 0xFFFF0FFFu);
		if ((xboxButtons & 0x1000u) != 0)
		{
			num = (ushort)(num | 0x2000u);
		}
		if ((xboxButtons & 0x2000u) != 0)
		{
			num = (ushort)(num | 0x1000u);
		}
		if ((xboxButtons & 0x4000u) != 0)
		{
			num = (ushort)(num | 0x8000u);
		}
		if ((xboxButtons & 0x8000u) != 0)
		{
			num = (ushort)(num | 0x4000u);
		}
		return num;
	}

	internal static byte ExtractDs4SpecialAndFilterChord(ref XInputGamepad phys, string touchpadCombo)
	{
		byte b = 0;
		if (touchpadCombo == "back_start" && (phys.wButtons & 0x30) == 48)
		{
			b = (byte)(b | 2u);
			phys.wButtons = (ushort)(phys.wButtons & 0xFFFFFFCFu);
		}
		else if (touchpadCombo == "ls_rs" && (phys.wButtons & 0xC0) == 192)
		{
			b = (byte)(b | 2u);
			phys.wButtons = (ushort)(phys.wButtons & 0xFFFFFF3Fu);
		}
		else if (touchpadCombo == "guide" && (phys.wButtons & 0x400u) != 0)
		{
			b = (byte)(b | 2u);
			phys.wButtons = (ushort)(phys.wButtons & 0xFFFFFBFFu);
		}
		if ((phys.wButtons & 0x400u) != 0)
		{
			b = (byte)(b | 1u);
			phys.wButtons = (ushort)(phys.wButtons & 0xFFFFFBFFu);
		}
		return b;
	}

	public bool SubmitDs4ReportEx(ViGEmDs4ReportEx report)
	{
		lock (_gate)
		{
			if (!HasOpenDeviceLocked() || _deviceSerial == 0 || !_ds4Mode)
			{
				return false;
			}
			Ds4Packet ds4Packet = default(Ds4Packet);
			ds4Packet.Size = (uint)Marshal.SizeOf<Ds4Packet>();
			ds4Packet.DeviceSerial = _deviceSerial;
			ds4Packet.Payload = report;
			Ds4Packet body = ds4Packet;
			if (!SendBufferedLocked(IoctlDs4SubmitReportEx, body, 500u, out var lastErrorCode))
			{
				_lastFault = $"提交虚拟 PS4 手柄状态失败 (Win32={lastErrorCode})";
				DetachLocked();
				return false;
			}
			return true;
		}
	}

	internal static ViGEmDs4ReportEx BuildDs4ReportFromXInput(XInputGamepad phys, bool passthroughButtons, double gyroPitchDegPerSec, double gyroYawDegPerSec, double gyroRollDegPerSec, double accelXG, double accelYG, double accelZG, ushort timestamp)
	{
		return BuildDs4ReportFromXInput(phys, passthroughButtons, gyroPitchDegPerSec, gyroYawDegPerSec, gyroRollDegPerSec, accelXG, accelYG, accelZG, timestamp, swapAbxy: false, 0);
	}

	internal static void WriteDs4TouchPacket(byte[] touchBuf, byte packetCounter, Ds4TouchState touch)
	{
		touchBuf[0] = packetCounter;
		touchBuf[1] = (byte)(((!touch.Finger1Active) ? 128u : 0u) | (touch.Finger1Id & 0x7Fu));
		ushort num = Math.Min((ushort)1919, touch.Finger1X);
		ushort num2 = Math.Min((ushort)941, touch.Finger1Y);
		touchBuf[2] = (byte)(num & 0xFFu);
		touchBuf[3] = (byte)(((uint)(num >> 8) & 0xFu) | (uint)((num2 & 0xF) << 4));
		touchBuf[4] = (byte)((uint)(num2 >> 4) & 0xFFu);
		touchBuf[5] = (byte)(((!touch.Finger2Active) ? 128u : 0u) | (touch.Finger2Id & 0x7Fu));
		ushort num3 = Math.Min((ushort)1919, touch.Finger2X);
		ushort num4 = Math.Min((ushort)941, touch.Finger2Y);
		touchBuf[6] = (byte)(num3 & 0xFFu);
		touchBuf[7] = (byte)(((uint)(num3 >> 8) & 0xFu) | (uint)((num4 & 0xF) << 4));
		touchBuf[8] = (byte)((uint)(num4 >> 4) & 0xFFu);
	}

	internal static ViGEmDs4ReportEx BuildDs4ReportFromXInput(XInputGamepad phys, bool passthroughButtons, double gyroPitchDegPerSec, double gyroYawDegPerSec, double gyroRollDegPerSec, double accelXG, double accelYG, double accelZG, ushort timestamp, bool swapAbxy, byte specialButtons)
	{
		return BuildDs4ReportFromXInput(phys, passthroughButtons, gyroPitchDegPerSec, gyroYawDegPerSec, gyroRollDegPerSec, accelXG, accelYG, accelZG, timestamp, swapAbxy, specialButtons, default(Ds4TouchState), 0);
	}

	internal static ViGEmDs4ReportEx BuildDs4ReportFromXInput(XInputGamepad phys, bool passthroughButtons, double gyroPitchDegPerSec, double gyroYawDegPerSec, double gyroRollDegPerSec, double accelXG, double accelYG, double accelZG, ushort timestamp, bool swapAbxy, byte specialButtons, Ds4TouchState touchState, byte touchPacketCounter)
	{
		byte thumbLX = 128;
		byte thumbLY = 128;
		byte thumbRX = 128;
		byte thumbRY = 128;
		byte b = 0;
		byte b2 = 0;
		ushort num = 8;
		if (passthroughButtons)
		{
			ushort num2 = (swapAbxy ? ApplyAbxySwap(phys.wButtons) : phys.wButtons);
			thumbLX = ToDs4Stick(phys.sThumbLX);
			thumbLY = ToDs4StickFlipped(phys.sThumbLY);
			thumbRX = ToDs4Stick(phys.sThumbRX);
			thumbRY = ToDs4StickFlipped(phys.sThumbRY);
			b = phys.bLeftTrigger;
			b2 = phys.bRightTrigger;
			num = ToHatCode(num2);
			if ((num2 & 0x4000u) != 0)
			{
				num = (ushort)(num | 0x10u);
			}
			if ((num2 & 0x1000u) != 0)
			{
				num = (ushort)(num | 0x20u);
			}
			if ((num2 & 0x2000u) != 0)
			{
				num = (ushort)(num | 0x40u);
			}
			if ((num2 & 0x8000u) != 0)
			{
				num = (ushort)(num | 0x80u);
			}
			if ((num2 & 0x100u) != 0)
			{
				num = (ushort)(num | 0x100u);
			}
			if ((num2 & 0x200u) != 0)
			{
				num = (ushort)(num | 0x200u);
			}
			if (b > 30)
			{
				num = (ushort)(num | 0x400u);
			}
			if (b2 > 30)
			{
				num = (ushort)(num | 0x800u);
			}
			if ((num2 & 0x20u) != 0)
			{
				num = (ushort)(num | 0x1000u);
			}
			if ((num2 & 0x10u) != 0)
			{
				num = (ushort)(num | 0x2000u);
			}
			if ((num2 & 0x40u) != 0)
			{
				num = (ushort)(num | 0x4000u);
			}
			if ((num2 & 0x80u) != 0)
			{
				num = (ushort)(num | 0x8000u);
			}
		}
		if (touchState.ClickPressed)
		{
			specialButtons = (byte)(specialButtons | 2u);
		}
		byte[] array = new byte[30];
		bool num3 = touchState.Finger1Active || touchState.Finger2Active || touchState.ClickPressed;
		byte touchPacketsN = 0;
		if (num3)
		{
			WriteDs4TouchPacket(array, touchPacketCounter, touchState);
			touchPacketsN = 1;
		}
		else
		{
			array[1] = 128;
			array[5] = 128;
		}
		ViGEmDs4ReportEx result = default(ViGEmDs4ReportEx);
		result.ThumbLX = thumbLX;
		result.ThumbLY = thumbLY;
		result.ThumbRX = thumbRX;
		result.ThumbRY = thumbRY;
		result.Buttons = num;
		result.Special = specialButtons;
		result.TriggerL = b;
		result.TriggerR = b2;
		result.Timestamp = timestamp;
		result.Battery = 11;
		result.GyroX = ToGyroCount(gyroPitchDegPerSec);
		result.GyroY = ToGyroCount(gyroYawDegPerSec);
		result.GyroZ = ToGyroCount(gyroRollDegPerSec);
		result.AccelX = ToAccelCount(accelXG);
		result.AccelY = ToAccelCount(accelYG);
		result.AccelZ = ToAccelCount(accelZG);
		result.Reserved1 = new byte[5];
		result.BatteryPower = 27;
		result.Reserved2 = new byte[2];
		result.TouchPacketsN = touchPacketsN;
		result.TouchAndPadding = array;
		return result;
	}

	public bool SubmitReport(ViGEmXusbReport report)
	{
		lock (_gate)
		{
			if (!HasOpenDeviceLocked() || _deviceSerial == 0)
			{
				return false;
			}
			int? slotNumber = _slotNumber;
			if (!slotNumber.HasValue && Environment.TickCount64 - _slotProbedAt >= 60)
			{
				RefreshSlotLocked();
			}
			XusbPacket xusbPacket = default(XusbPacket);
			xusbPacket.Size = (uint)Marshal.SizeOf<XusbPacket>();
			xusbPacket.DeviceSerial = _deviceSerial;
			xusbPacket.Payload = report;
			XusbPacket body = xusbPacket;
			if (!SendBufferedLocked(IoctlXusbSubmitReport, body, 500u, out var lastErrorCode))
			{
				_lastFault = $"提交虚拟手柄状态失败 (Win32={lastErrorCode})";
				DetachLocked();
				return false;
			}
			return true;
		}
	}

	public void Disconnect()
	{
		lock (_gate)
		{
			DetachLocked();
		}
	}

	private bool Reject(string reason, out string failure)
	{
		_lastFault = reason;
		failure = reason;
		return false;
	}

	private bool HasOpenDeviceLocked()
	{
		SafeFileHandle? deviceHandle = _deviceHandle;
		if (deviceHandle != null && !deviceHandle.IsInvalid)
		{
			return !deviceHandle.IsClosed;
		}
		return false;
	}

	private uint PlugDeviceLocked(uint candidateSerial, bool useDualShock4)
	{
		PlugRequest plugRequest = default(PlugRequest);
		plugRequest.Size = (uint)Marshal.SizeOf<PlugRequest>();
		plugRequest.DeviceSerial = candidateSerial;
		plugRequest.TargetKind = (useDualShock4 ? 2u : 0u);
		plugRequest.VendorCode = (ushort)(useDualShock4 ? 1356u : 1118u);
		plugRequest.ProductCode = (ushort)(useDualShock4 ? 1476u : 654u);
		PlugRequest body = plugRequest;
		if (!SendBufferedLocked(IoctlPluginTarget, body, 3000u, out var lastErrorCode))
		{
			return 0u;
		}
		SerialRequest serialRequest = default(SerialRequest);
		serialRequest.Size = (uint)Marshal.SizeOf<SerialRequest>();
		serialRequest.DeviceSerial = candidateSerial;
		SerialRequest body2 = serialRequest;
		if (!SendBufferedLocked(IoctlWaitDeviceReady, body2, 3500u, out var lastErrorCode2) && lastErrorCode2 != 87)
		{
			SendBufferedLocked(IoctlUnplugTarget, body2, 1000u, out lastErrorCode);
			return 0u;
		}
		return candidateSerial;
	}

	private void StartNotificationListenerLocked()
	{
		StopNotificationListenerLocked();
		if (_deviceHandle is not { } busHandle || !HasOpenDeviceLocked() || _deviceSerial == 0)
		{
			return;
		}
		nint notifyEvent = NativeCreateEvent(IntPtr.Zero, bManualReset: false, bInitialState: false, null);
		if (notifyEvent != IntPtr.Zero)
		{
			_notifyEventHandle = notifyEvent;
			_notifyStopping = false;
			uint serial = _deviceSerial;
			bool ds4 = _ds4Mode;
			_notifyThread = new Thread((ThreadStart)delegate
			{
				NotificationWorkerLoop(busHandle, notifyEvent, serial, ds4);
			})
			{
				Name = "MaxTool.ViGEmRumbleNotify",
				IsBackground = true
			};
			_notifyThread.Start();
		}
	}

	private void StopNotificationListenerLocked()
	{
		_notifyStopping = true;
		Thread? notifyThread = _notifyThread;
		_notifyThread = null;
		if (_notifyEventHandle != IntPtr.Zero)
		{
			try
			{
				NativeSetEvent(_notifyEventHandle);
			}
			catch
			{
			}
		}
		if (notifyThread != null && notifyThread.IsAlive && Thread.CurrentThread != notifyThread)
		{
			try
			{
				notifyThread.Join(80);
			}
			catch
			{
			}
		}
		if (_notifyEventHandle != IntPtr.Zero)
		{
			try
			{
				NativeCloseHandle(_notifyEventHandle);
			}
			catch
			{
			}
			_notifyEventHandle = IntPtr.Zero;
		}
	}

	private void NotificationWorkerLoop(SafeFileHandle busHandle, nint notifyEvent, uint serial, bool ds4)
	{
		int num = (ds4 ? 16 : 12);
		uint dwIoControlCode = (ds4 ? IoctlDs4RequestNotification : IoctlXusbRequestNotification);
		nint num2 = Marshal.AllocHGlobal(num);
		try
		{
			while (!_notifyStopping && !busHandle.IsClosed && !busHandle.IsInvalid)
			{
				for (int i = 0; i < num; i++)
				{
					Marshal.WriteByte(num2, i, 0);
				}
				Marshal.WriteInt32(num2, 0, num);
				Marshal.WriteInt32(num2, 4, (int)serial);
				NativeOverlapped nativeOverlapped = default(NativeOverlapped);
				nativeOverlapped.EventHandle = notifyEvent;
				NativeOverlapped lpOverlapped = nativeOverlapped;
				if (!NativeDeviceIoControl(busHandle, dwIoControlCode, num2, (uint)num, num2, (uint)num, out var _, ref lpOverlapped))
				{
					if (Marshal.GetLastWin32Error() != 997)
					{
						break;
					}
					while (!_notifyStopping && NativeWaitSingle(notifyEvent, 250u) != 0)
					{
						if (_notifyStopping || busHandle.IsClosed || busHandle.IsInvalid)
						{
							try
							{
								NativeCancelIo(busHandle, ref lpOverlapped);
							}
							catch
							{
							}
							break;
						}
					}
					if (_notifyStopping)
					{
						try
						{
							NativeCancelIo(busHandle, ref lpOverlapped);
							break;
						}
						catch
						{
							break;
						}
					}
					if (!NativeGetOverlappedResult(busHandle, ref lpOverlapped, out var lpNumberOfBytesTransferred, bWait: false) || lpNumberOfBytesTransferred < (uint)(ds4 ? 10 : 10))
					{
						if (!_notifyStopping)
						{
							Thread.Sleep(25);
							continue;
						}
						break;
					}
				}
				if (!_notifyStopping)
				{
					byte arg = (ds4 ? Marshal.ReadByte(num2, 9) : Marshal.ReadByte(num2, 8));
					byte arg2 = (ds4 ? Marshal.ReadByte(num2, 8) : Marshal.ReadByte(num2, 9));
					try
					{
						this.RumbleReceived?.Invoke(arg, arg2);
					}
					catch
					{
					}
					continue;
				}
				break;
			}
		}
		catch
		{
		}
		finally
		{
			Marshal.FreeHGlobal(num2);
		}
	}

	[DllImport("kernel32.dll", EntryPoint = "SetEvent", SetLastError = true)]
	private static extern bool NativeSetEvent(nint hEvent);

	private void DetachLocked()
	{
		StopNotificationListenerLocked();
		if (HasOpenDeviceLocked() && _deviceSerial != 0)
		{
			try
			{
				int lastErrorCode;
				if (!_ds4Mode)
				{
					XusbPacket xusbPacket = default(XusbPacket);
					xusbPacket.Size = (uint)Marshal.SizeOf<XusbPacket>();
					xusbPacket.DeviceSerial = _deviceSerial;
					xusbPacket.Payload = default(ViGEmXusbReport);
					XusbPacket body = xusbPacket;
					SendBufferedLocked(IoctlXusbSubmitReport, body, 250u, out lastErrorCode);
				}
				SerialRequest serialRequest = default(SerialRequest);
				serialRequest.Size = (uint)Marshal.SizeOf<SerialRequest>();
				serialRequest.DeviceSerial = _deviceSerial;
				SerialRequest body2 = serialRequest;
				SendBufferedLocked(IoctlUnplugTarget, body2, 1000u, out lastErrorCode);
			}
			catch
			{
			}
		}
		_deviceSerial = 0u;
		_ds4Mode = false;
		_slotNumber = null;
		_ignoredSlotUpdater(null);
		try
		{
			_deviceHandle?.Dispose();
		}
		catch
		{
		}
		_deviceHandle = null;
		if (_eventHandle != IntPtr.Zero)
		{
			NativeCloseHandle(_eventHandle);
			_eventHandle = IntPtr.Zero;
		}
	}

	private bool RefreshSlotLocked()
	{
		_slotProbedAt = Environment.TickCount64;
		if (!HasOpenDeviceLocked() || _deviceSerial == 0)
		{
			return false;
		}
		SlotQuery slotQuery = default(SlotQuery);
		slotQuery.Size = (uint)Marshal.SizeOf<SlotQuery>();
		slotQuery.DeviceSerial = _deviceSerial;
		slotQuery.SlotNumber = 0u;
		SlotQuery body = slotQuery;
		if (!SendBufferedInOutLocked(IoctlXusbGetUserIndex, ref body, 250u, out var _) || body.SlotNumber >= 4)
		{
			return false;
		}
		_slotNumber = (int)body.SlotNumber;
		_ignoredSlotUpdater(_slotNumber);
		return true;
	}

	private bool SendBufferedLocked<T>(uint code, T body, uint waitMillis, out int lastErrorCode) where T : struct
	{
		return SendBufferedCoreLocked(code, ref body, returnData: false, waitMillis, out lastErrorCode);
	}

	private bool SendBufferedInOutLocked<T>(uint code, ref T body, uint waitMillis, out int lastErrorCode) where T : struct
	{
		return SendBufferedCoreLocked(code, ref body, returnData: true, waitMillis, out lastErrorCode);
	}

	private bool SendBufferedCoreLocked<T>(uint code, ref T body, bool returnData, uint waitMillis, out int lastErrorCode) where T : struct
	{
		lastErrorCode = 0;
		if (_deviceHandle == null || !HasOpenDeviceLocked() || _eventHandle == IntPtr.Zero)
		{
			lastErrorCode = 6;
			return false;
		}
		int num = Marshal.SizeOf<T>();
		nint num2 = Marshal.AllocHGlobal(num);
		try
		{
			Marshal.StructureToPtr(body, num2, fDeleteOld: false);
			NativeOverlapped nativeOverlapped = default(NativeOverlapped);
			nativeOverlapped.EventHandle = _eventHandle;
			NativeOverlapped lpOverlapped = nativeOverlapped;
			if (!NativeDeviceIoControl(_deviceHandle, code, num2, (uint)num, returnData ? num2 : IntPtr.Zero, returnData ? ((uint)num) : 0u, out var lpBytesReturned, ref lpOverlapped))
			{
				int lastWin32Error = Marshal.GetLastWin32Error();
				if (lastWin32Error != 997)
				{
					lastErrorCode = lastWin32Error;
					return false;
				}
				if (NativeWaitSingle(_eventHandle, waitMillis) != 0)
				{
					NativeCancelIo(_deviceHandle, ref lpOverlapped);
					NativeGetOverlappedResult(_deviceHandle, ref lpOverlapped, out lpBytesReturned, bWait: true);
					lastErrorCode = 1460;
					return false;
				}
				if (!NativeGetOverlappedResult(_deviceHandle, ref lpOverlapped, out lpBytesReturned, bWait: true))
				{
					lastErrorCode = Marshal.GetLastWin32Error();
					return false;
				}
			}
			if (returnData)
			{
				body = Marshal.PtrToStructure<T>(num2);
			}
			return true;
		}
		finally
		{
			Marshal.FreeHGlobal(num2);
		}
	}

	private static bool LocateBusInterface(out string? interfacePath)
	{
		interfacePath = null;
		Guid classGuid = BusInterfaceGuid;
		nint num = NativeGetClassDevs(ref classGuid, IntPtr.Zero, IntPtr.Zero, 18u);
		if (num == IntPtr.Zero || num == new IntPtr(-1))
		{
			return false;
		}
		try
		{
			DeviceInterfaceInfo deviceInterfaceInfo = default(DeviceInterfaceInfo);
			deviceInterfaceInfo.ByteSize = (uint)Marshal.SizeOf<DeviceInterfaceInfo>();
			DeviceInterfaceInfo deviceInterfaceData = deviceInterfaceInfo;
			if (!NativeEnumDeviceInterfaces(num, IntPtr.Zero, ref classGuid, 0u, ref deviceInterfaceData))
			{
				return false;
			}
			NativeGetInterfaceDetail(num, ref deviceInterfaceData, IntPtr.Zero, 0u, out var requiredSize, IntPtr.Zero);
			if (requiredSize <= 4 || requiredSize > 4096)
			{
				return false;
			}
			nint num2 = Marshal.AllocHGlobal((int)requiredSize);
			try
			{
				Marshal.WriteInt32(num2, (IntPtr.Size == 8) ? 8 : 6);
				if (!NativeGetInterfaceDetail(num, ref deviceInterfaceData, num2, requiredSize, out var _, IntPtr.Zero))
				{
					return false;
				}
				interfacePath = Marshal.PtrToStringUni(IntPtr.Add(num2, 4));
				return !string.IsNullOrWhiteSpace(interfacePath);
			}
			finally
			{
				Marshal.FreeHGlobal(num2);
			}
		}
		finally
		{
			NativeDestroyDeviceList(num);
		}
	}

	private static byte ToDs4Stick(short value)
	{
		return (byte)Math.Clamp(value + 32768 >> 8, 0, 255);
	}

	private static byte ToDs4StickFlipped(short value)
	{
		return (byte)Math.Clamp(255 - (value + 32768 >> 8), 0, 255);
	}

	private static byte ToHatCode(ushort xboxButtons)
	{
		bool num = (xboxButtons & 1) != 0;
		bool flag = (xboxButtons & 2) != 0;
		bool flag2 = (xboxButtons & 4) != 0;
		bool flag3 = (xboxButtons & 8) != 0;
		if (num)
		{
			if (!flag3)
			{
				if (!flag)
				{
					if (!flag2)
					{
						return 0;
					}
					return 7;
				}
			}
			else if (!flag && !flag2)
			{
				return 1;
			}
		}
		else if (flag3)
		{
			if (!flag)
			{
				if (!flag2)
				{
					return 2;
				}
			}
			else if (!flag2)
			{
				return 3;
			}
		}
		else
		{
			if (flag)
			{
				if (!flag2)
				{
					return 4;
				}
				return 5;
			}
			if (flag2)
			{
				return 6;
			}
		}
		return 8;
	}

	private static short ToGyroCount(double degreesPerSecond)
	{
		return (short)Math.Clamp(Math.Round(degreesPerSecond * 16.0), -32768.0, 32767.0);
	}

	private static short ToAccelCount(double g)
	{
		return (short)Math.Clamp(Math.Round(g * 8192.0), -32768.0, 32767.0);
	}

	public void Dispose()
	{
		lock (_gate)
		{
			if (!_released)
			{
				_released = true;
				DetachLocked();
			}
		}
	}
}
