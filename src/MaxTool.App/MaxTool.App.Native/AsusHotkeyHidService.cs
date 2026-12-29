using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace MaxTool.App.Native;

/// <summary>
/// 纯原创华硕 ROG 键盘顶部 M1–M4 快捷键 HID 监听服务。
/// 仅在华硕设备上打开 VID 0x0B05、厂商功能页 0xFF31/0xFF00 的输入接口，绝不拦截标准键盘鼠标。
/// 奥创主程序优先；仅原厂基础服务在运行时，保留 M 键及明确指定的 Fn 动作。
/// </summary>
public sealed class AsusHotkeyHidService : IDisposable
{
	private const ushort AsusVendorId = 0x0B05;
	private const byte ReportIdAsusVendor = 0x5A;
	private const ushort VkVolumeMute = 0xAD;
	private const ushort VkVolumeDown = 0xAE;
	private const ushort VkVolumeUp = 0xAF;

	// 标准华硕 N-Key / ROG 键盘冷启动与睡眠唤醒 HID Feature 初始化握手载荷（Report ID 0x5A + 0x5D）
	internal static readonly byte[][] KeyboardInitPayloads = new byte[][]
	{
		new byte[] { 0x5A, 0x41, 0x53, 0x55, 0x53, 0x20, 0x54, 0x65, 0x63, 0x68, 0x2E, 0x49, 0x6E, 0x63, 0x2E }, // "ASUS Tech.Inc."
		new byte[] { 0x5A, 0x05, 0x20, 0x31, 0x00, 0x08 },
		new byte[] { 0x5A, 0xD0, 0x8F, 0x01 },
		new byte[] { 0x5D, 0x41, 0x53, 0x55, 0x53, 0x20, 0x54, 0x65, 0x63, 0x68, 0x2E, 0x49, 0x6E, 0x63, 0x2E },
		new byte[] { 0x5D, 0x05, 0x20, 0x31, 0x00, 0x08 }
	};

	private const uint DIGCF_PRESENT = 0x02;
	private const uint DIGCF_DEVICEINTERFACE = 0x10;
	private const uint GENERIC_READ = 0x80000000u;
	private const uint GENERIC_WRITE = 0x40000000u;
	private const uint FILE_SHARE_READ = 1u;
	private const uint FILE_SHARE_WRITE = 2u;
	private const uint OPEN_EXISTING = 3u;
	private const uint FILE_ATTRIBUTE_NORMAL = 0x80u;

	private readonly Action<string> _log;
	private readonly object _gate = new object();
	private CancellationTokenSource? _cts;
	private Thread? _worker;
	private bool _closed;
	private CancellationTokenSource? _session;
	private volatile string _status = "starting";
	public string ListenerState => !_enabled ? "off" : _status;
	public event Action? ListenerChanged;
	private void State(string status)
	{
		if (status == _status) return;
		_status = status;
		_log("[asus-hid] 监听状态: " + status);
		ListenerChanged?.Invoke();
	}
	public void Reconnect() { lock (_gate) _session?.Cancel(); }
	private volatile bool _enabled = true;
	private volatile bool _m123Restore = true;
	private volatile string _m4Action = "toggle_main";
	private volatile string _fnF4Action = "default";
	private volatile string _fnF12Action = "default";
	private volatile bool _forceTakeover;

	public Func<string>? AcpiInitCallback { get; set; }

	public event Action<string>? M4ActionRequested;
	public event Action<string, string>? CustomFnActionRequested;
	public event Action<int>? BrightnessDeltaRequested;
	public event Action<int>? KeyboardBacklightDeltaRequested;
	public event Action? TouchpadToggleRequested;
	public event Action? PerformanceCycleRequested;
	public event Action<string>? StatusNoticeRequested;

	[StructLayout(LayoutKind.Sequential)]
	private struct SpDeviceInterfaceData
	{
		public int CbSize;
		public Guid InterfaceClassGuid;
		public int Flags;
		public nint Reserved;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct HiddAttributes
	{
		public int Size;
		public ushort VendorID;
		public ushort ProductID;
		public ushort VersionNumber;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct HidpCaps
	{
		public ushort Usage;
		public ushort UsagePage;
		public ushort InputReportByteLength;
		public ushort OutputReportByteLength;
		public ushort FeatureReportByteLength;
		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
		public ushort[] Reserved;
		public ushort NumberLinkCollectionNodes;
		public ushort NumberInputButtonCaps;
		public ushort NumberInputValueCaps;
		public ushort NumberInputDataIndices;
		public ushort NumberOutputButtonCaps;
		public ushort NumberOutputValueCaps;
		public ushort NumberOutputDataIndices;
		public ushort NumberFeatureButtonCaps;
		public ushort NumberFeatureValueCaps;
		public ushort NumberFeatureDataIndices;
	}

	[DllImport("hid.dll")]
	private static extern void HidD_GetHidGuid(out Guid hidGuid);

	[DllImport("hid.dll")]
	private static extern bool HidD_GetAttributes(nint hidDeviceObject, ref HiddAttributes attributes);

	[DllImport("hid.dll")]
	private static extern bool HidD_GetPreparsedData(nint hidDeviceObject, out nint preparsedData);

	[DllImport("hid.dll")]
	private static extern bool HidD_FreePreparsedData(nint preparsedData);

	[DllImport("hid.dll")]
	private static extern int HidP_GetCaps(nint preparsedData, out HidpCaps capabilities);

	[DllImport("hid.dll", SetLastError = true)]
	private static extern bool HidD_SetFeature(nint hidDeviceObject, byte[] lpReportBuffer, int reportBufferLength);

	[DllImport("setupapi.dll", SetLastError = true)]
	private static extern nint SetupDiGetClassDevs(ref Guid classGuid, nint enumerator, nint hwndParent, uint flags);

	[DllImport("setupapi.dll", SetLastError = true)]
	private static extern bool SetupDiEnumDeviceInterfaces(nint deviceInfoSet, nint deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref SpDeviceInterfaceData deviceInterfaceData);

	[DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern bool SetupDiGetDeviceInterfaceDetailW(nint deviceInfoSet, ref SpDeviceInterfaceData deviceInterfaceData, nint deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize, out uint requiredSize, nint deviceInfoData);

	[DllImport("setupapi.dll", SetLastError = true)]
	private static extern bool SetupDiDestroyDeviceInfoList(nint deviceInfoSet);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern nint CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, nint lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, nint hTemplateFile);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool CloseHandle(nint hObject);

	public AsusHotkeyHidService(Action<string> log)
	{
		_log = log;
	}

	public static string NormalizeM4Action(string? action)
	{
		return (action ?? "toggle_main").Trim().ToLowerInvariant() switch
		{
			"toggle_qam" => "toggle_qam",
			"cycle_power" => "cycle_power",
			"open_taskmgr" => "open_taskmgr",
			"none" => "none",
			_ => "toggle_main"
		};
	}

	public static string NormalizeCustomFnAction(string? action)
	{
		return (action ?? "default").Trim().ToLowerInvariant() switch
		{
			"toggle_qam" => "toggle_qam",
			"toggle_main" => "toggle_main",
			"cycle_power" => "cycle_power",
			"open_taskmgr" => "open_taskmgr",
			"screenshot" => "screenshot",
			"none" => "none",
			_ => "default"
		};
	}

	public void UpdateOptions(bool enabled, bool m123Restore, string? m4Action, bool forceTakeover, string? fnF4Action = null, string? fnF12Action = null)
	{
		bool changed = _enabled != enabled || _forceTakeover != forceTakeover; _enabled = enabled;
		_m123Restore = m123Restore;
		_m4Action = NormalizeM4Action(m4Action);
		_fnF4Action = NormalizeCustomFnAction(fnF4Action);
		_fnF12Action = NormalizeCustomFnAction(fnF12Action);
		_forceTakeover = forceTakeover; if (changed) Reconnect();
	}

	public void StartIfAsus()
	{
		if (!AsusHardwareControlService.IsAsusDmiManufacturer())
		{
			return;
		}
		lock (_gate)
		{
			if (_closed || _worker != null)
			{
				return;
			}
			_cts = new CancellationTokenSource();
			CancellationToken token = _cts.Token;
			_worker = new Thread(() => { try { RunLoop(token); } finally { lock (_gate) { _cts?.Dispose(); _cts = null; _worker = null; } } })
			{
				IsBackground = true,
				Name = "MaxTool.AsusHotkeyHid"
			};
			_worker.Start();
		}
	}

	private void RunLoop(CancellationToken token)
	{
		while (!token.IsCancellationRequested)
		{
			using var session = CancellationTokenSource.CreateLinkedTokenSource(token);
			lock (_gate) _session = session;
			try
			{
				if (!_enabled) { State("off"); session.Token.WaitHandle.WaitOne(800); continue; }
				if (!_forceTakeover && AsusHardwareControlService.IsArmouryCrateRunning())
				{
					State("native"); session.Token.WaitHandle.WaitOne(2000); continue;
				}
				var (path, reportLen) = FindAsusVendorHidInterface();
				if (string.IsNullOrEmpty(path) || reportLen < 2)
				{
					State("missing"); session.Token.WaitHandle.WaitOne(3000); continue;
				}
				const uint overlapped = 0x40000000;
				using var handle = new Microsoft.Win32.SafeHandles.SafeFileHandle(
					CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, 0, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL | overlapped, 0), true);
				if (handle.IsInvalid) { State("unavailable"); session.Token.WaitHandle.WaitOne(3000); continue; }
				bool optRunning = AsusHardwareControlService.IsAsusOptimizationServiceRunning();
				// 只要奥创主程序未运行（或强制接管），冷启动及唤醒重连均主动发 ATKACPI INIT + 全接口 0x5A/0x5D 握手，
				// 不因 ASUSOptimization 服务名义上 Running 就跳过（群友实测未开华硕管家前 Fn 层仍可能锁住）。
				if (_forceTakeover || !AsusHardwareControlService.IsArmouryCrateRunning())
				{
					string acpiDetail = "skip";
					try
					{
						if (AcpiInitCallback != null)
						{
							acpiDetail = AcpiInitCallback();
						}
					}
					catch (Exception ex)
					{
						acpiDetail = "err:" + ex.Message;
					}
					TryInitializeAsusKeyboardHid(out string initDetail);
					_log($"[asus-hid] 键盘冷启动握手: acpiInit={acpiDetail} | hid={initDetail}");
				}
				using var input = new FileStream(handle, FileAccess.Read, Math.Max(reportLen, 2), isAsync: true);
				var buf = new byte[reportLen];
				int unknownReportLogCount = 0;
				State("connected");
				_log($"[asus-hid] 键盘已连接: {path} (reportLen={reportLen}, asusOpt={optRunning}, force={_forceTakeover})");
				while (!session.IsCancellationRequested)
				{
					var read = input.ReadAsync(buf.AsMemory(), session.Token).AsTask();
					// 没按键不是掉线；只探测同一个打开的接口，始终只挂一个读取。
					while (!read.IsCompleted && !session.IsCancellationRequested)
					{
						if (System.Threading.Tasks.Task.WhenAny(read, System.Threading.Tasks.Task.Delay(4000, session.Token)).GetAwaiter().GetResult() == read) break;
						if (session.IsCancellationRequested) break;
						var attr = new HiddAttributes { Size = Marshal.SizeOf<HiddAttributes>() };
						if ((!_forceTakeover && AsusHardwareControlService.IsArmouryCrateRunning()) ||
							!HidD_GetAttributes(handle.DangerousGetHandle(), ref attr) || attr.VendorID != AsusVendorId)
							session.Cancel();
					}
					int count = read.GetAwaiter().GetResult();
					if (count < 2) break;
					if (session.IsCancellationRequested || !_enabled || buf[1] == 0) continue;
					if (buf[0] != ReportIdAsusVendor)
					{
						if (unknownReportLogCount < 5)
						{
							unknownReportLogCount++;
							_log($"[asus-hid] 收到非 0x5A 报告: id=0x{buf[0]:X2} code=0x{buf[1]:X2} len={count}");
						}
						continue;
					}
					HandleReportCode(buf[1]);
				}
			}
			catch (OperationCanceledException) when (session.IsCancellationRequested) { }
			catch (Exception ex) { _log("[asus-hid] 读取失败，将重连: " + ex.Message); }
			finally { lock (_gate) _session = null; }
			if (!token.IsCancellationRequested) { State("retry"); token.WaitHandle.WaitOne(800); }
		}
	}

	internal static bool HasExplicitBinding(byte code, string f4, string f12) =>
		(code == 0xB3 && f4 is not ("default" or "none")) ||
		(code == 0x88 && f12 is not ("default" or "none"));

	private void HandleReportCode(byte code)
	{
		if (!_forceTakeover && AsusHardwareControlService.IsArmouryCrateRunning())
		{
			_log($"[asus-hid] 收到 0x5A/0x{code:X2}，检测到奥创主程序运行中已自动让路");
			return;
		}
		switch (code)
		{
			case 0x31: // M1 音量减
				if (_m123Restore)
				{
					SendVolumeKey(VkVolumeDown);
					_log("[asus-hid] M1 (0x31) -> 音量减");
				}
				break;
			case 0x30: // M2 音量加
				if (_m123Restore)
				{
					SendVolumeKey(VkVolumeUp);
					_log("[asus-hid] M2 (0x30) -> 音量加");
				}
				break;
			case 0x7C: // M3 麦克风静音
				if (_m123Restore)
				{
					bool ok = TryToggleDefaultMicMute(out string? err);
					_log(ok ? "[asus-hid] M3 (0x7C) -> 麦克风静音已切换" : "[asus-hid] M3 静音切换失败: " + (err ?? "unknown"));
					if (ok) StatusNoticeRequested?.Invoke("麦克风 · 已切换静音");
				}
				break;
			case 0x38: // M4 自定义（原奥创键）
				string act = _m4Action;
				_log("[asus-hid] M4 (0x38) -> " + act);
				if (act != "none")
				{
					M4ActionRequested?.Invoke(act);
				}
				break;
			default:
				// 仅当 ASUSOptimization 服务未运行（或开启强制接管）时才兜底常见 Fn+F1–F12 键码，绝不发送 Ctrl
				bool custom = HasExplicitBinding(code, _fnF4Action, _fnF12Action);
				if (_forceTakeover || custom || !AsusHardwareControlService.IsAsusOptimizationServiceRunning())
				{
					HandleFallbackFnCode(code);
				}
				else
				{
					_log($"[asus-hid] 收到 0x5A/0x{code:X2}，交由 ASUSOptimization 原生处理");
				}
				break;
		}
	}

	private void HandleFallbackFnCode(byte code)
	{
		switch (code)
		{
			case 0x32: // Fn+F1 静音
				SendVolumeKey(VkVolumeMute);
				_log("[asus-hid] Fn+F1 (0x32) -> 扬声器静音");
				StatusNoticeRequested?.Invoke("扬声器 · 已切换静音");
				break;
			case 0x10: // 屏幕亮度降
				BrightnessDeltaRequested?.Invoke(-5);
				_log("[asus-hid] Fn (0x10) -> 屏幕亮度 -5%");
				break;
			case 0x20: // 屏幕亮度升
				BrightnessDeltaRequested?.Invoke(5);
				_log("[asus-hid] Fn (0x20) -> 屏幕亮度 +5%");
				break;
			case 0xAE: // 风扇/性能档轮切
				PerformanceCycleRequested?.Invoke();
				_log("[asus-hid] Fn (0xAE) -> 性能档轮切");
				break;
			case 0xC4: // Fn 键盘背光+
				KeyboardBacklightDeltaRequested?.Invoke(1);
				_log("[asus-hid] Fn (0xC4) -> 键盘背光 +1");
				break;
			case 0xC5: // Fn 键盘背光-
				KeyboardBacklightDeltaRequested?.Invoke(-1);
				_log("[asus-hid] Fn (0xC5) -> 键盘背光 -1");
				break;
			case 0x6B: // Fn 触控板开关
				if (TouchpadToggleRequested != null)
				{
					TouchpadToggleRequested.Invoke();
				}
				else
				{
					SendTouchpadShortcut();
					_log("[asus-hid] Fn (0x6B) -> 触控板开关 (VK_LCONTROL+VK_LWIN+VK_F24)");
				}
				break;
			case 0x61: // Fn 投影/切屏 (Win+P)
				SendKeyCombo(0x5B, 0x50);
				_log("[asus-hid] Fn (0x61) -> 切换投影模式");
				StatusNoticeRequested?.Invoke("投影模式 · 已发送切换请求");
				break;
			case 0x2A: // Fn 截图 (Win+Shift+S)
			case 0x2E:
			case 0x2C:
				SendScreenshotShortcut();
				_log($"[asus-hid] Fn (0x{code:X2}) -> 区域截图");
				StatusNoticeRequested?.Invoke("区域截图");
				break;
			case 0xB3: // Fn+F4 自定义
			{
				string f4Act = _fnF4Action;
				_log($"[asus-hid] Fn+F4 (0xB3) -> {f4Act}");
				if (f4Act != "none")
				{
					CustomFnActionRequested?.Invoke("fn_f4", f4Act);
				}
				break;
			}
			case 0x88: // Fn+F12 自定义
			{
				string f12Act = _fnF12Action;
				_log($"[asus-hid] Fn+F12 (0x88) -> {f12Act}");
				if (f12Act != "none")
				{
					CustomFnActionRequested?.Invoke("fn_f12", f12Act);
				}
				break;
			}
			case 0x6C: // Fn 睡眠
				bool sleepRequested = WindowsSleepPolicyService.TryRequestSystemSleep();
				_log("[asus-hid] Fn (0x6C) -> 请求睡眠");
				StatusNoticeRequested?.Invoke(sleepRequested ? "已请求睡眠" : "睡眠请求失败");
				break;
			default:
				_log($"[asus-hid] 未映射 0x5A 按键码: 0x{code:X2}");
				break;
		}
	}

	public static void SendTouchpadShortcut()
	{
		SendKeyCombo(0xA2 /*VK_LCONTROL*/, 0x5B /*VK_LWIN*/, 0x87 /*VK_F24*/);
	}

	public static void SendScreenshotShortcut()
	{
		SendKeyCombo(0x5B /*VK_LWIN*/, 0xA0 /*VK_LSHIFT*/, 0x53 /*S*/);
	}

	public bool TryInitializeAsusKeyboardHid(out string detail)
	{
		detail = string.Empty;
		HidD_GetHidGuid(out Guid hidGuid);
		nint devSet = SetupDiGetClassDevs(ref hidGuid, 0, 0, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
		if (devSet == 0 || devSet == -1)
		{
			detail = "枚举 HID 设备集失败";
			return false;
		}
		var targets = new System.Collections.Generic.List<(string Path, int Len, ushort Page, int Score)>();
		var seenPaths = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
		try
		{
			SpDeviceInterfaceData data = default;
			data.CbSize = Marshal.SizeOf<SpDeviceInterfaceData>();
			for (uint i = 0; SetupDiEnumDeviceInterfaces(devSet, 0, ref hidGuid, i, ref data); i++)
			{
				SetupDiGetDeviceInterfaceDetailW(devSet, ref data, 0, 0, out uint reqSize, 0);
				if (reqSize == 0) continue;
				nint detailBuf = Marshal.AllocHGlobal((int)reqSize);
				try
				{
					Marshal.WriteInt32(detailBuf, IntPtr.Size == 8 ? 8 : 6);
					if (!SetupDiGetDeviceInterfaceDetailW(devSet, ref data, detailBuf, reqSize, out _, 0)) continue;
					string? path = Marshal.PtrToStringUni(detailBuf + 4);
					if (string.IsNullOrEmpty(path) || !path.Contains("vid_0b05", StringComparison.OrdinalIgnoreCase)) continue;
					if (!seenPaths.Add(path)) continue;
					nint hProbe = CreateFileW(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, 0, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, 0);
					if (hProbe == 0 || hProbe == -1) continue;
					try
					{
						HiddAttributes attrs = default;
						attrs.Size = Marshal.SizeOf<HiddAttributes>();
						if (!HidD_GetAttributes(hProbe, ref attrs) || attrs.VendorID != AsusVendorId) continue;
						if (!HidD_GetPreparsedData(hProbe, out nint ppd)) continue;
						try
						{
							if (HidP_GetCaps(ppd, out HidpCaps caps) <= 0) continue;
							if ((caps.UsagePage == 0xFF31 || caps.UsagePage == 0xFF00) && caps.FeatureReportByteLength >= 16)
							{
								int score = (caps.UsagePage == 0xFF31 ? 4 : 0)
									+ (caps.FeatureReportByteLength is 63 or 64 ? 2 : 0)
									+ (attrs.ProductID == 0x19B6 ? 1 : 0);
								targets.Add((path, caps.FeatureReportByteLength, caps.UsagePage, score));
							}
						}
						finally
						{
							HidD_FreePreparsedData(ppd);
						}
					}
					finally
					{
						CloseHandle(hProbe);
					}
				}
				finally
				{
					Marshal.FreeHGlobal(detailBuf);
				}
			}
		}
		catch (Exception ex)
		{
			detail = "枚举异常: " + ex.Message;
			return false;
		}
		finally
		{
			SetupDiDestroyDeviceInfoList(devSet);
		}
		if (targets.Count == 0)
		{
			detail = "未找到支持 0x5A/0x5D 初始化的华硕键盘 Feature 接口";
			return false;
		}
		targets.Sort((a, b) => b.Score.CompareTo(a.Score));
		int totalOk = 0;
		int totalAttempts = 0;
		var summary = new System.Collections.Generic.List<string>(targets.Count);
		foreach (var t in targets)
		{
			nint h = CreateFileW(t.Path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, 0, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, 0);
			if (h == 0 || h == -1)
			{
				summary.Add($"len={t.Len},page=0x{t.Page:X4}:openErr={Marshal.GetLastWin32Error()}");
				continue;
			}
			try
			{
				int okCount = 0;
				int lastErr = 0;
				foreach (byte[] payload in KeyboardInitPayloads)
				{
					if (payload.Length > t.Len) continue;
					totalAttempts++;
					byte[] buf = new byte[t.Len];
					Buffer.BlockCopy(payload, 0, buf, 0, payload.Length);
					if (HidD_SetFeature(h, buf, buf.Length))
					{
						okCount++;
						totalOk++;
					}
					else
					{
						lastErr = Marshal.GetLastWin32Error();
					}
				}
				summary.Add($"len={t.Len},page=0x{t.Page:X4}:{okCount}/{KeyboardInitPayloads.Length}" + (okCount == 0 ? $"(err={lastErr})" : ""));
			}
			finally
			{
				CloseHandle(h);
			}
		}
		detail = $"ifaces={targets.Count} ok={totalOk}/{totalAttempts} [{string.Join("; ", summary)}]";
		return totalOk > 0;
	}

	public bool TrySetUsbKeyboardBacklightLevel(int level, out string detail)
	{
		int clamped = Math.Clamp(level, 0, 3);
		detail = string.Empty;
		HidD_GetHidGuid(out Guid hidGuid);
		nint devSet = SetupDiGetClassDevs(ref hidGuid, 0, 0, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
		if (devSet == 0 || devSet == -1)
		{
			detail = "枚举 HID 设备集失败";
			return false;
		}
		var primaryCandidates = new List<(string Path, int Len, string PidKey)>();
		var fallbackCandidates = new List<(string Path, int Len, string PidKey)>();
		try
		{
			SpDeviceInterfaceData data = default;
			data.CbSize = Marshal.SizeOf<SpDeviceInterfaceData>();
			for (uint i = 0; SetupDiEnumDeviceInterfaces(devSet, 0, ref hidGuid, i, ref data); i++)
			{
				SetupDiGetDeviceInterfaceDetailW(devSet, ref data, 0, 0, out uint reqSize, 0);
				if (reqSize == 0) continue;
				nint detailBuf = Marshal.AllocHGlobal((int)reqSize);
				try
				{
					Marshal.WriteInt32(detailBuf, IntPtr.Size == 8 ? 8 : 6);
					if (!SetupDiGetDeviceInterfaceDetailW(devSet, ref data, detailBuf, reqSize, out _, 0)) continue;
					string? path = Marshal.PtrToStringUni(detailBuf + 4);
					if (string.IsNullOrEmpty(path) || !path.Contains("vid_0b05", StringComparison.OrdinalIgnoreCase)) continue;
					nint hProbe = CreateFileW(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, 0, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, 0);
					if (hProbe == 0 || hProbe == -1) continue;
					try
					{
						if (!HidD_GetPreparsedData(hProbe, out nint ppd)) continue;
						try
						{
							if (HidP_GetCaps(ppd, out HidpCaps caps) <= 0) continue;
							if ((caps.UsagePage == 0xFF31 || caps.UsagePage == 0xFF00) && caps.FeatureReportByteLength >= 5)
							{
								int pidIdx = path.IndexOf("pid_", StringComparison.OrdinalIgnoreCase);
								string pidKey = (pidIdx >= 0 && pidIdx + 8 <= path.Length) ? path.Substring(pidIdx, 8).ToLowerInvariant() : path.ToLowerInvariant();
								if (caps.UsagePage == 0xFF31 && caps.FeatureReportByteLength == 64)
								{
									primaryCandidates.Add((path, caps.FeatureReportByteLength, pidKey));
								}
								else
								{
									fallbackCandidates.Add((path, caps.FeatureReportByteLength, pidKey));
								}
							}
						}
						finally
						{
							HidD_FreePreparsedData(ppd);
						}
					}
					finally
					{
						CloseHandle(hProbe);
					}
				}
				finally
				{
					Marshal.FreeHGlobal(detailBuf);
				}
			}
		}
		catch (Exception ex)
		{
			detail = ex.Message;
		}
		finally
		{
			SetupDiDestroyDeviceInfoList(devSet);
		}
		var targetList = primaryCandidates.Count > 0 ? primaryCandidates : fallbackCandidates;
		var distinctDevices = targetList.Select(c => c.PidKey).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
		if (distinctDevices.Count > 1)
		{
			detail = $"检测到 {distinctDevices.Count} 个华硕 HID 设备，无法唯一确认内置键盘，已阻止误写外设";
			return false;
		}
		if (targetList.Count > 0)
		{
			var chosen = targetList[0];
			if (TrySendBacklightFeature(chosen.Path, chosen.Len, clamped, out detail))
			{
				_log($"[asus-hid] USB HID 键盘背光 -> {clamped} (len={chosen.Len}, pid={chosen.PidKey})");
				return true;
			}
		}
		if (string.IsNullOrEmpty(detail)) detail = "未找到支持 0x5A Feature 的华硕键盘 HID 接口";
		return false;
	}

	private static bool TrySendBacklightFeature(string path, int len, int level, out string detail)
	{
		detail = string.Empty;
		nint h = CreateFileW(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, 0, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, 0);
		if (h == 0 || h == -1)
		{
			detail = $"打开 HID 句柄失败 err={Marshal.GetLastWin32Error()}";
			return false;
		}
		try
		{
			byte[] buf = new byte[len];
			buf[0] = 0x5A;
			buf[1] = 0xBA;
			buf[2] = 0xC5;
			buf[3] = 0xC4;
			buf[4] = (byte)Math.Clamp(level, 0, 3);
			if (!HidD_SetFeature(h, buf, buf.Length))
			{
				detail = $"HidD_SetFeature 失败 err={Marshal.GetLastWin32Error()}";
				return false;
			}
			detail = $"ok(len={buf.Length},level={buf[4]})";
			return true;
		}
		finally
		{
			CloseHandle(h);
		}
	}

	private static void SendKeyCombo(params ushort[] vks)
	{
		for (int i = 0; i < vks.Length; i++)
		{
			Win32Interop.SendKeyState(vks[i], isDown: true);
		}
		for (int i = vks.Length - 1; i >= 0; i--)
		{
			Win32Interop.SendKeyState(vks[i], isDown: false);
		}
	}

	private static void SendVolumeKey(ushort vk)
	{
		Win32Interop.SendKeyState(vk, isDown: true);
		Win32Interop.SendKeyState(vk, isDown: false);
	}

	private static (string? Path, int ReportLen) FindAsusVendorHidInterface()
	{
		(string? Path, int ReportLen) best = (null, 0);
		int bestScore = -1;
		HidD_GetHidGuid(out Guid hidGuid);
		nint devSet = SetupDiGetClassDevs(ref hidGuid, 0, 0, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
		if (devSet == 0 || devSet == -1)
		{
			return (null, 0);
		}
		try
		{
			SpDeviceInterfaceData data = default;
			data.CbSize = Marshal.SizeOf<SpDeviceInterfaceData>();
			for (uint i = 0; SetupDiEnumDeviceInterfaces(devSet, 0, ref hidGuid, i, ref data); i++)
			{
				SetupDiGetDeviceInterfaceDetailW(devSet, ref data, 0, 0, out uint reqSize, 0);
				if (reqSize == 0)
				{
					continue;
				}
				nint detailBuf = Marshal.AllocHGlobal((int)reqSize);
				try
				{
					Marshal.WriteInt32(detailBuf, IntPtr.Size == 8 ? 8 : 6);
					if (!SetupDiGetDeviceInterfaceDetailW(devSet, ref data, detailBuf, reqSize, out _, 0))
					{
						continue;
					}
					string? path = Marshal.PtrToStringUni(detailBuf + 4);
					if (string.IsNullOrEmpty(path) || !path.Contains("vid_0b05", StringComparison.OrdinalIgnoreCase))
					{
						continue;
					}
					nint h = CreateFileW(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, 0, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, 0);
					if (h == 0 || h == -1)
					{
						continue;
					}
					try
					{
						HiddAttributes attrs = default;
						attrs.Size = Marshal.SizeOf<HiddAttributes>();
						if (!HidD_GetAttributes(h, ref attrs) || attrs.VendorID != AsusVendorId)
						{
							continue;
						}
						if (HidD_GetPreparsedData(h, out nint ppd))
						{
							try
							{
								if (HidP_GetCaps(ppd, out HidpCaps caps) > 0
									&& (caps.UsagePage == 0xFF31 || caps.UsagePage == 0xFF00)
									&& caps.InputReportByteLength >= 2)
								{
									// 优先华硕功能页与键盘短报告，避免枚举顺序变化时被其他厂商页抢占。
									int score = (caps.UsagePage == 0xFF31 ? 4 : 0) + (caps.InputReportByteLength == 2 ? 2 : 0) + (attrs.ProductID == 0x19B6 ? 1 : 0);
									if (score > bestScore) { bestScore = score; best = (path, caps.InputReportByteLength); }
								}
							}
							finally
							{
								HidD_FreePreparsedData(ppd);
							}
						}
					}
					finally
					{
						CloseHandle(h);
					}
				}
				finally
				{
					Marshal.FreeHGlobal(detailBuf);
				}
			}
		}
		catch
		{
		}
		finally
		{
			SetupDiDestroyDeviceInfoList(devSet);
		}
		return best;
	}

	private static bool TryToggleDefaultMicMute(out string? error)
	{
		error = null;
		try
		{
			IMMDeviceEnumerator enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
			int hr = enumerator.GetDefaultAudioEndpoint(1 /* eCapture */, 1 /* eMultimedia */, out IMMDevice device);
			if (hr != 0 || device == null)
			{
				error = $"GetDefaultAudioEndpoint hr=0x{hr:X}";
				return false;
			}
			Guid iid = typeof(IAudioEndpointVolume).GUID;
			hr = device.Activate(ref iid, 23 /* CLSCTX_ALL */, 0, out object volObj);
			if (hr != 0 || volObj is not IAudioEndpointVolume vol)
			{
				error = $"Activate IAudioEndpointVolume hr=0x{hr:X}";
				return false;
			}
			vol.GetMute(out bool muted);
			Guid ctx = Guid.Empty;
			vol.SetMute(!muted, ref ctx);
			return true;
		}
		catch (Exception ex)
		{
			error = ex.Message;
			return false;
		}
	}

	public void Dispose()
	{
		lock (_gate) { _closed = true; _cts?.Cancel(); }
	}
	[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
	private class MMDeviceEnumeratorCom { }

	[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IMMDeviceEnumerator
	{
		int EnumAudioEndpoints(int dataFlow, int dwStateMask, out object ppDevices);
		int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
	}

	[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IMMDevice
	{
		int Activate(ref Guid iid, uint dwClsCtx, nint pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
	}

	[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IAudioEndpointVolume
	{
		int RegisterControlChangeNotify(nint pNotify);
		int UnregisterControlChangeNotify(nint pNotify);
		int GetChannelCount(out uint pnChannelCount);
		int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
		int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
		int GetMasterVolumeLevel(out float pfLevelDB);
		int GetMasterVolumeLevelScalar(out float pfLevel);
		int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
		int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
		int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
		int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
		int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
		int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
	}
}
