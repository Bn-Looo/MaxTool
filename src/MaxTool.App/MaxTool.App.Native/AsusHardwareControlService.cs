using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using Microsoft.Win32;
using MaxTool.Core.Services;

namespace MaxTool.App.Native;

public sealed record AsusHardwareStatus(
	bool Probed,
	bool IsAsusDevice,
	bool AtkAcpiAvailable,
	bool GpuModesSupported,
	bool SupportsEco,
	bool SupportsMux,
	string HardwareMode,
	string ConfiguredMode,
	string EffectiveMode,
	string? PendingRebootMode,
	bool IsOnAc,
	bool ArmouryOptimizationRunning,
	bool AsusOptimizationRunning,
	bool HotkeysEnabled,
	bool M123RestoreEnabled,
	string M4Action,
	string FnF4Action,
	string FnF12Action,
	string ListenerState,
	bool ForceTakeover,
	bool SupportsGpuDynamicBoost,
	bool SupportsGpuTempTarget,
	bool SupportsGpuTgpOffset,
	int GpuBaseTgpWatts,
	int GpuTgpOffsetMaxW,
	int GpuTgpOffsetWatts,
	bool SupportsThermalProfile,
	string ThermalProfile,
	int GpuDynamicBoostMinW,
	int GpuDynamicBoostMaxW,
	int GpuDynamicBoostWatts,
	int GpuTempTargetMinC,
	int GpuTempTargetMaxC,
	int GpuTempTargetC,
	bool GpuClockCapSupported,
	int GpuClockCapMaxMhz,
	int GpuClockCapMhz,
	int GpuCoreOffsetMhz,
	int GpuMemOffsetMhz,
	bool NvmlPowerLimitSupported,
	int NvmlPowerLimitMinW,
	int NvmlPowerLimitMaxW,
	int NvmlPowerLimitWatts,
	bool SupportsBootSound,
	bool BootSoundEnabled,
	bool SupportsUsbCDetect,
	bool IsUsbCCharger,
	bool AutoStopNvidiaSvc,
	bool StopGpuAppsOnEco,
	bool DisableGpuOnUsbC,
	string? LastError);

public sealed record AsusGpuPowerApplyResult(
	bool Ok,
	int TgpOffsetWatts,
	int DynamicBoostWatts,
	int TempTargetC,
	string Message);

public sealed record AsusGpuApplyResult(
	bool Ok,
	bool NeedsReboot,
	string EffectiveMode,
	string? PendingRebootMode,
	string Message);

/// <summary>
/// 纯原创华硕 ROG / TUF 硬件模式控制服务：经 \\.\ATKACPI 官方驱动接口读写
/// dgpu_disable (0x00090020) 与 gpu_mux_mode (0x00090016 / 0x00090026)。
/// 非华硕设备零探测、零写入。
/// </summary>
public sealed class AsusHardwareControlService : IDisposable
{
	private const uint GENERIC_READ = 0x80000000u;
	private const uint GENERIC_WRITE = 0x40000000u;
	private const uint FILE_SHARE_READ = 1u;
	private const uint FILE_SHARE_WRITE = 2u;
	private const uint OPEN_EXISTING = 3u;
	private const uint FILE_ATTRIBUTE_NORMAL = 0x80u;

	private const uint IOCTL_ATKACPI = 0x0022240Cu;
	private const uint METHOD_INIT = 0x54494E49u;
	private const uint METHOD_DSTS = 0x53545344u;
	private const uint METHOD_DEVS = 0x53564544u;

	private const uint DEVID_DGPU_DISABLE = 0x00090020u;
	private const uint DEVID_GPU_MUX_ROG = 0x00090016u;
	private const uint DEVID_GPU_MUX_VIVO = 0x00090026u;
	private const uint DEVID_DGPU_SET_TGP = 0x00120098u;
	private const uint DEVID_DGPU_BASE_TGP = 0x00120099u;
	private const uint DEVID_NV_DYN_BOOST = 0x001200C0u;
	private const uint DEVID_NV_TEMP_TARGET = 0x001200C2u;
	private const uint DEVID_THROTTLE_THERMAL_POLICY = 0x00120075u;
	private const uint DEVID_CHARGER_STATUS = 0x0012006Cu;
	private const uint DEVID_BOOT_SOUND = 0x00130022u;
	private const uint DEVID_KBD_BACKLIGHT = 0x00050021u;
	private const uint DEVID_TOUCHPAD = 0x0006006Bu;
	public const uint BatteryChargeLimitDeviceId = 0x00120057u;
	private const int PRESENCE_BIT = 0x00010000;
	public const int GpuTgpOffsetMaxWatts = 30;
	public const int GpuDynamicBoostMinWatts = 5;
	public const int GpuDynamicBoostMaxWatts = 25;
	public const int GpuTempTargetMinCelsius = 75;
	public const int GpuTempTargetMaxCelsius = 87;

	private readonly object _gate = new object();
	private readonly Action<string>? _log;

	private bool _probed;
	private bool _disposed;
	private long _lastProbeTick=-30000L;
	private bool _lastDevsExplicitReject;
	private bool _isAsusDevice;
	private bool _atkAvailable;
	private bool _supportsEco;
	private bool _supportsMux;
	private bool _supportsGpuDynamicBoost;
	private bool _supportsGpuTempTarget;
	private bool _supportsGpuTgpOffset;
	private bool _supportsThermalProfile;
	private bool _supportsBootSound;
	private bool _bootSoundEnabled = true;
	private bool _supportsUsbCDetect;
	private int _kbdBacklightLevel = 1;
	private bool _touchpadEnabled = true;
	private int _gpuBaseTgpWatts;
	private int _currentGpuTgpOffsetW = -1;
	private int _currentGpuDynamicBoostW = -1;
	private int _currentGpuTempTargetC = -1;
	private string _currentThermalProfile = "balanced";
	private uint _muxDeviceId = DEVID_GPU_MUX_ROG;
	private string _hardwareMode = "standard";
	private string? _pendingRebootMode;
	private string? _lastError;
	private nint _handle = -1;

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern nint CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, nint lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, nint hTemplateFile);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool DeviceIoControl(nint hDevice, uint dwIoControlCode, byte[] lpInBuffer, int nInBufferSize, byte[] lpOutBuffer, int nOutBufferSize, out int lpBytesReturned, nint lpOverlapped);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool CloseHandle(nint hObject);

	public AsusHardwareControlService(Action<string>? log = null)
	{
		_log = log;
	}

	public static string NormalizeGpuMode(string? mode)
	{
		return (mode ?? string.Empty).Trim().ToLowerInvariant() switch
		{
			"ultimate" => "ultimate",
			"eco" => "eco",
			"optimized" => "optimized",
			_ => "standard"
		};
	}

	public bool IsAsusDeviceOrProbed()
	{
		lock (_gate)
		{
			return _probed && _isAsusDevice;
		}
	}

	public static bool IsAsusDmiManufacturer()
	{
		try
		{
			using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
			string mfg = ((key?.GetValue("SystemManufacturer") as string) ?? string.Empty).Trim();
			string boardMfg = ((key?.GetValue("BaseBoardManufacturer") as string) ?? string.Empty).Trim();
			string prod = ((key?.GetValue("SystemProductName") as string) ?? string.Empty).Trim();
			string board = ((key?.GetValue("BaseBoardProduct") as string) ?? string.Empty).Trim();
			bool isAsusMfg = mfg.Contains("ASUS", StringComparison.OrdinalIgnoreCase)
				|| boardMfg.Contains("ASUS", StringComparison.OrdinalIgnoreCase);
			if (!isAsusMfg)
			{
				return false;
			}
			// 排除华硕台式机主板（如 TUF GAMING B850M / PRIME / PROART / ROG STRIX 桌面主板），避免误启笔记本 ATKACPI 与 Fn 热键轮询
			if (MaxTool.Core.Services.HandheldBrandCatalog.IsAsusDesktopMotherboard(prod, board))
			{
				return false;
			}
			return true;
		}
		catch
		{
			return false;
		}
	}

	/// <summary>
	/// 在执行任何有副作用的“清占用进程”之前，只读核验本机确实是具备 Eco 能力的华硕设备且目标模式会立即切入集显。
	/// </summary>
	public bool CanSwitchToEcoNow(string requestedMode, bool isOnAc, bool disableGpuOnUsbC, out string reason)
	{
		EnsureProbed();
		string target = NormalizeGpuMode(requestedMode);
		lock (_gate)
		{
			if (!_isAsusDevice)
			{
				reason = "当前设备不是华硕 ROG/TUF 笔记本或掌机";
				return false;
			}
			if (!_atkAvailable)
			{
				reason = _lastError ?? "华硕 ATKACPI 接口未就绪";
				return false;
			}
			if (!_supportsEco)
			{
				reason = "当前机型不支持硬件关闭独立显卡供电";
				return false;
			}
			if (_hardwareMode == "ultimate" && _supportsMux)
			{
				reason = "当前处于独显直连，切出需先写 MUX 并重启，不执行即时清进程";
				return false;
			}
			bool autoEco = !isOnAc || (disableGpuOnUsbC && _supportsUsbCDetect && ReadIsUsbCChargerLocked());
			string runtimeTarget = target == "optimized" ? (autoEco ? "eco" : "standard") : target;
			if (runtimeTarget != "eco")
			{
				reason = "目标模式非即时集显";
				return false;
			}
			reason = string.Empty;
			return true;
		}
	}

	/// <summary>
	/// 仅检测真正的奥创主程序服务/进程是否运行。
	/// 绝不把 ASUSOptimization（键盘/OSD 提示基础服务）误判为奥创运行，避免卸载奥创后 M1–M4 无人接管。
	/// </summary>
	public static bool IsArmouryCrateRunning()
	{
		string[] svcNames = new[] { "ArmouryCrateControlInterface", "ArmouryCrate.Service" };
		foreach (string name in svcNames)
		{
			try
			{
				using ServiceController sc = new ServiceController(name);
				if (sc.Status == ServiceControllerStatus.Running)
				{
					return true;
				}
			}
			catch
			{
			}
		}
		string[] procNames = new[] { "AsHotplugCtrl", "ArmouryCrate.UserSessionHelper", "ArmouryCrate" };
		foreach (string name in procNames)
		{
			try
			{
				Process[] list = Process.GetProcessesByName(name);
				bool any = list.Length > 0;
				foreach (Process p in list)
				{
					p.Dispose();
				}
				if (any)
				{
					return true;
				}
			}
			catch
			{
			}
		}
		return false;
	}

	public static bool IsAsusOptimizationServiceRunning()
	{
		try
		{
			using ServiceController sc = new ServiceController("ASUSOptimization");
			if (sc.Status == ServiceControllerStatus.Running)
			{
				return true;
			}
		}
		catch
		{
		}
		try
		{
			Process[] list = Process.GetProcessesByName("AsusOptimization");
			bool any = list.Length > 0;
			foreach (Process p in list)
			{
				p.Dispose();
			}
			return any;
		}
		catch
		{
			return false;
		}
	}

	public static bool IsArmouryOptimizationRunning() => IsArmouryCrateRunning();

	public void EnsureProbed()
	{
		lock (_gate)
		{
			long now=Environment.TickCount64;
			if (!OemHardwareSafety.ShouldReprobeAsus(_disposed,_atkAvailable,_probed,now,_lastProbeTick)) return;
			_lastProbeTick=now;
			_probed = true;
			if (!IsAsusDmiManufacturer())
			{
				_isAsusDevice = false;
				return;
			}
			_isAsusDevice = true;
			TryOpenHandleLocked();
			if (_handle == 0 || _handle == -1)
			{
				_atkAvailable = false;
				_lastError = "未检测到 \\\\.\\ATKACPI 驱动（请确认已安装 ASUS System Control Interface）";
				return;
			}
			_atkAvailable = true;
			if (!IsArmouryCrateRunning())
			{
				TrySendAcpiInitLocked(out string initDetail);
				_log?.Invoke($"[asus-acpi] 冷启动 INIT(0x54494E49): {initDetail}");
			}
			ProbeCapabilitiesLocked();
			RefreshHardwareModeLocked();
		}
	}

	public bool TrySendAcpiInit(out string detail)
	{
		EnsureProbed();
		lock (_gate)
		{
			if (!_isAsusDevice || !_atkAvailable)
			{
				detail = "ATKACPI 不可用";
				return false;
			}
			bool ok = TrySendAcpiInitLocked(out detail);
			_log?.Invoke($"[asus-acpi] INIT(0x54494E49): {detail}");
			return ok;
		}
	}

	private bool TrySendAcpiInitLocked(out string detail)
	{
		byte[]? resp = InvokeControlLocked(METHOD_INIT, BitConverter.GetBytes(0u));
		if (resp == null || resp.Length < 4)
		{
			detail = "fail(null)";
			return false;
		}
		int code = BitConverter.ToInt32(resp, 0);
		detail = $"ok(0x{code:X8})";
		return true;
	}

	public static string NormalizeThermalProfile(string? profile)
	{
		return (profile ?? string.Empty).Trim().ToLowerInvariant() switch
		{
			"silent" => "silent",
			"turbo" => "turbo",
			"manual" => "manual",
			_ => "balanced"
		};
	}

	private static readonly Guid OverlayBetterBattery = new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a");
	private static readonly Guid OverlayBalanced = Guid.Empty;
	private static readonly Guid OverlayBestPerf = new Guid("ded574b5-45a0-4f42-8737-46345c09c238");

	[DllImport("powrprof.dll")]
	private static extern uint PowerSetActiveOverlayScheme(ref Guid overlaySchemeGuid);

	private void TryApplyWindowsPowerOverlay(string normProfile)
	{
		try
		{
			Guid g = normProfile switch
			{
				"silent" => OverlayBetterBattery,
				"turbo" => OverlayBestPerf,
				"manual" => OverlayBestPerf,
				_ => OverlayBalanced
			};
			uint rc = PowerSetActiveOverlayScheme(ref g);
			_log?.Invoke($"[asus-gpu] 联动 Windows 电源模式 ({normProfile}) rc={rc}");
		}
		catch
		{
		}
	}

	public AsusHardwareStatus GetStatus(
		string configuredMode,
		bool isOnAc,
		bool hotkeysEnabled,
		bool m123RestoreEnabled,
		string m4Action,
		bool forceTakeover,
		int configuredDynamicBoostW = -1,
		int configuredTempTargetC = -1,
		bool nvmlPowerLimitSupported = false,
		int nvmlPowerLimitMinW = 0,
		int nvmlPowerLimitMaxW = 0,
		int nvmlPowerLimitWatts = 0,
		int configuredTgpOffsetW = -1,
		string? configuredThermalProfile = null,
		bool gpuClockCapSupported = false,
		int gpuClockCapMaxMhz = 0,
		int configuredGpuClockCapMhz = 0,
		bool autoStopNvidiaSvc = false,
		bool stopGpuAppsOnEco = false,
		bool disableGpuOnUsbC = false,
		bool configuredBootSound = true,
		int configuredGpuCoreOffsetMhz = 0,
		int configuredGpuMemOffsetMhz = 0,
		string? fnF4Action = null,
		string? fnF12Action = null, string listenerState = "starting")
	{
		string normCfg = NormalizeGpuMode(configuredMode);
		bool acRunning = false;
		bool optRunning = false;
		bool isAsus;
		bool atk;
		bool eco;
		bool mux;
		bool supBoost;
		bool supTemp;
		bool supTgpSet;
		bool supProfile;
		bool supBootSound;
		bool bootSoundOn;
		bool supUsbC;
		bool isUsbCNow = false;
		int baseTgp;
		int curTgpOff;
		int curBoost;
		int curTemp;
		string curProfile;
		string hwMode;
		string? pending;
		string? err;
		lock (_gate)
		{
			isAsus = _isAsusDevice;
			atk = _atkAvailable;
			eco = _supportsEco;
			mux = _supportsMux;
			supBoost = _supportsGpuDynamicBoost;
			supTemp = _supportsGpuTempTarget;
			supTgpSet = _supportsGpuTgpOffset;
			supProfile = _supportsThermalProfile;
			supBootSound = _supportsBootSound;
			bootSoundOn = supBootSound ? _bootSoundEnabled : configuredBootSound;
			supUsbC = _supportsUsbCDetect;
			if (isAsus && atk && supUsbC && isOnAc)
			{
				isUsbCNow = ReadIsUsbCChargerLocked();
			}
			baseTgp = _gpuBaseTgpWatts;
			curTgpOff = configuredTgpOffsetW >= 0 ? Math.Clamp(configuredTgpOffsetW, 0, GpuTgpOffsetMaxWatts) : _currentGpuTgpOffsetW;
			curBoost = configuredDynamicBoostW >= GpuDynamicBoostMinWatts ? configuredDynamicBoostW : _currentGpuDynamicBoostW;
			curTemp = configuredTempTargetC >= GpuTempTargetMinCelsius ? configuredTempTargetC : _currentGpuTempTargetC;
			curProfile = !string.IsNullOrWhiteSpace(configuredThermalProfile) ? NormalizeThermalProfile(configuredThermalProfile) : _currentThermalProfile;
			hwMode = _hardwareMode;
			pending = _pendingRebootMode;
			err = _lastError;
		}
		if (isAsus)
		{
			acRunning = IsArmouryCrateRunning();
			optRunning = IsAsusOptimizationServiceRunning();
		}
		bool autoEcoNow = !isOnAc || (disableGpuOnUsbC && isUsbCNow);
		string effective = !string.IsNullOrEmpty(pending)
			? pending
			: (normCfg == "optimized" ? (autoEcoNow ? "eco" : "standard") : hwMode);
		return new AsusHardwareStatus(
			Probed: _probed,
			IsAsusDevice: isAsus,
			AtkAcpiAvailable: atk,
			GpuModesSupported: isAsus && atk && (eco || mux),
			SupportsEco: eco,
			SupportsMux: mux,
			HardwareMode: hwMode,
			ConfiguredMode: normCfg,
			EffectiveMode: effective,
			PendingRebootMode: pending,
			IsOnAc: isOnAc,
			ArmouryOptimizationRunning: acRunning,
			AsusOptimizationRunning: optRunning,
			HotkeysEnabled: hotkeysEnabled,
			M123RestoreEnabled: m123RestoreEnabled,
			M4Action: AsusHotkeyHidService.NormalizeM4Action(m4Action),
			FnF4Action: AsusHotkeyHidService.NormalizeCustomFnAction(fnF4Action),
			FnF12Action: AsusHotkeyHidService.NormalizeCustomFnAction(fnF12Action),
			ListenerState: listenerState,
			ForceTakeover: forceTakeover,
			SupportsGpuDynamicBoost: isAsus && atk && supBoost,
			SupportsGpuTempTarget: isAsus && atk && supTemp,
			SupportsGpuTgpOffset: isAsus && atk && supTgpSet,
			GpuBaseTgpWatts: baseTgp,
			GpuTgpOffsetMaxW: GpuTgpOffsetMaxWatts,
			GpuTgpOffsetWatts: curTgpOff,
			SupportsThermalProfile: isAsus && atk && supProfile,
			ThermalProfile: curProfile,
			GpuDynamicBoostMinW: GpuDynamicBoostMinWatts,
			GpuDynamicBoostMaxW: GpuDynamicBoostMaxWatts,
			GpuDynamicBoostWatts: curBoost,
			GpuTempTargetMinC: GpuTempTargetMinCelsius,
			GpuTempTargetMaxC: GpuTempTargetMaxCelsius,
			GpuTempTargetC: curTemp,
			GpuClockCapSupported: isAsus && gpuClockCapSupported,
			GpuClockCapMaxMhz: gpuClockCapMaxMhz,
			GpuClockCapMhz: configuredGpuClockCapMhz > 0 ? configuredGpuClockCapMhz : 0,
			GpuCoreOffsetMhz: Math.Clamp(configuredGpuCoreOffsetMhz, -200, 300),
			GpuMemOffsetMhz: Math.Clamp(configuredGpuMemOffsetMhz, -500, 500),
			NvmlPowerLimitSupported: false,
			NvmlPowerLimitMinW: nvmlPowerLimitMinW,
			NvmlPowerLimitMaxW: nvmlPowerLimitMaxW,
			NvmlPowerLimitWatts: nvmlPowerLimitWatts,
			SupportsBootSound: isAsus && atk && supBootSound,
			BootSoundEnabled: bootSoundOn,
			SupportsUsbCDetect: isAsus && atk && supUsbC,
			IsUsbCCharger: isUsbCNow,
			AutoStopNvidiaSvc: autoStopNvidiaSvc,
			StopGpuAppsOnEco: stopGpuAppsOnEco,
			DisableGpuOnUsbC: disableGpuOnUsbC,
			LastError: err);
	}

	public (bool Ok, string Profile, int ReadbackTgpOffsetW, string Message) ApplyThermalProfile(string? profile)
	{
		EnsureProbed();
		string norm = NormalizeThermalProfile(profile);
		int rawVal = norm switch
		{
			"silent" => 2,
			"turbo" => 1,
			"manual" => 4,
			_ => 0
		};
		string label = norm switch
		{
			"silent" => "安静",
			"turbo" => "增强",
			"manual" => "手动",
			_ => "性能"
		};
		lock (_gate)
		{
			if (!_isAsusDevice || !_atkAvailable || !_supportsThermalProfile)
			{
				return (false, _currentThermalProfile, _currentGpuTgpOffsetW, "当前机型固件未开放华硕性能档切换");
			}
			bool written = SetDeviceIntLocked(DEVID_THROTTLE_THERMAL_POLICY, rawVal);
			if (!written && _lastDevsExplicitReject && norm == "manual")
			{
				// 部分固件不接受 raw=4，自动回退到增强档 1 并记录
				_log?.Invoke("[asus-gpu] 固件拒绝手动档 (4)，自动回退增强档 (1)");
				rawVal = 1;
				norm = "turbo";
				label = "增强";
				written = SetDeviceIntLocked(DEVID_THROTTLE_THERMAL_POLICY, rawVal);
			}
			if (written)
			{
				if (!HasModeReadbackLocked(DEVID_THROTTLE_THERMAL_POLICY,rawVal)) return (false,_currentThermalProfile,_currentGpuTgpOffsetW,"性能档请求已受理，实机回读尚未确认");
				_currentThermalProfile = norm;
				TryApplyWindowsPowerOverlay(norm);
				int prevTgp = _currentGpuTgpOffsetW;
				int rbTgp = _currentGpuTgpOffsetW;
				if (_supportsGpuTgpOffset)
				{
					System.Threading.Thread.Sleep(250);
					int tgpRaw = GetDeviceStatusRawLocked(DEVID_DGPU_SET_TGP);
					if (tgpRaw >= 0 && (tgpRaw & PRESENCE_BIT) != 0)
					{
						int ow = tgpRaw & 0xFFFF;
						if (ow >= 0 && ow <= GpuTgpOffsetMaxWatts)
						{
							rbTgp = ow;
						}
					}
					if (rbTgp == prevTgp)
					{
						// 幻 14 等 2025/2026 EC 切换性能档后更新 0x00120098 约需 300–500ms，补读一次避免界面滞留旧瓦数
						System.Threading.Thread.Sleep(250);
						int tgpRaw2 = GetDeviceStatusRawLocked(DEVID_DGPU_SET_TGP);
						if (tgpRaw2 >= 0 && (tgpRaw2 & PRESENCE_BIT) != 0)
						{
							int ow2 = tgpRaw2 & 0xFFFF;
							if (ow2 >= 0 && ow2 <= GpuTgpOffsetMaxWatts)
							{
								rbTgp = ow2;
							}
						}
					}
					if (rbTgp >= 0 && rbTgp <= GpuTgpOffsetMaxWatts)
					{
						_currentGpuTgpOffsetW = rbTgp;
					}
				}
				_log?.Invoke($"[asus-gpu] 写入华硕性能档位 = {label} ({rawVal}) (0x{DEVID_THROTTLE_THERMAL_POLICY:X8}) 回读TGP加量={rbTgp}W");
				return (true, norm, rbTgp, $"已切换华硕性能档为「{label}」");
			}
			_log?.Invoke($"[asus-gpu] 写入华硕性能档位 {label} ({rawVal}) 失败");
			return (false, _currentThermalProfile, _currentGpuTgpOffsetW, $"切换「{label}」档位失败");
		}
	}

	public (bool Ok, bool Enabled, string Message) ApplyBootSound(bool enabled)
	{
		EnsureProbed();
		lock (_gate)
		{
			if (!_isAsusDevice || !_atkAvailable || !_supportsBootSound)
			{
				return (false, _bootSoundEnabled, "当前机型固件未开放华硕开机音效开关");
			}
			int val = enabled ? 1 : 0;
			if (SetDeviceIntLocked(DEVID_BOOT_SOUND, val))
			{
				_bootSoundEnabled = enabled;
				_log?.Invoke($"[asus-gpu] 写入开机音效 = {(enabled ? "开" : "关")} (0x{DEVID_BOOT_SOUND:X8})");
				return (true, enabled, enabled ? "已开启华硕开机音效" : "已关闭华硕开机音效");
			}
			return (false, _bootSoundEnabled, "写入华硕开机音效失败");
		}
	}

	public bool SupportsBatteryChargeLimit
	{
		get
		{
			EnsureProbed();
			lock (_gate)
			{
				return _isAsusDevice && _atkAvailable && WindowsOptimizePower.ReadableSystemBattery();
			}
		}
	}

	public int? ReadBatteryChargeLimit()
    {
        EnsureProbed();
        lock(_gate){
            if(!_isAsusDevice || !_atkAvailable) return null;
            int raw=GetDeviceStatusRawLocked(BatteryChargeLimitDeviceId);
            int limit=raw & 0xffff;
            return raw>=0 && (raw & PRESENCE_BIT)!=0 && limit>=40 && limit<=100 ? limit : null;
        }
    }

    public bool TrySetBatteryChargeLimit(int percent, out string? error)
	{
		error = null;
		EnsureProbed();
		int clamped = Math.Clamp(percent, 40, 100);
		lock (_gate)
		{
			if (!_isAsusDevice || !_atkAvailable)
			{
				error = "当前机型未检测到华硕 ATKACPI 驱动（请确认已安装 ASUS System Control Interface）";
				return false;
			}
			if (SetDeviceIntLocked(BatteryChargeLimitDeviceId, clamped))
			{
				_log?.Invoke($"[asus-bat] 写入华硕 ATKACPI 充电上限 = {clamped}% (0x{BatteryChargeLimitDeviceId:X8})");
				return true;
			}
			error = $"华硕 ATKACPI 写入充电上限 {clamped}% 失败（机型固件可能未开放 0x{BatteryChargeLimitDeviceId:X8}）";
			_log?.Invoke($"[asus-bat] {error}");
			return false;
		}
	}

	public bool StepKeyboardBacklight(int delta)
	{
		EnsureProbed();
		lock (_gate)
		{
			if (!_isAsusDevice || !_atkAvailable)
			{
				_log?.Invoke("[asus-hid] ACPI 键盘背光 0x00050021 不可用");
				return false;
			}
			int raw = GetDeviceStatusRawLocked(DEVID_KBD_BACKLIGHT);
			int cur = (raw >= 0 && (raw & PRESENCE_BIT) != 0) ? (raw & 0x03) : _kbdBacklightLevel;
			int next = Math.Clamp(cur + delta, 0, 3);
			int arg = unchecked((int)(0x80000000u | (uint)next));
			if (SetDeviceIntLocked(DEVID_KBD_BACKLIGHT, arg))
			{
				_kbdBacklightLevel = next;
				_log?.Invoke($"[asus-hid] 键盘背光 {cur} -> {next} (0x{DEVID_KBD_BACKLIGHT:X8})");
				return true;
			}
			_log?.Invoke($"[asus-hid] ACPI 键盘背光 0x00050021 写入失败 (target={next})");
			return false;
		}
	}

	public bool ToggleTouchpad(out string detail)
	{
		EnsureProbed();
		lock (_gate)
		{
			if (!_isAsusDevice || !_atkAvailable)
			{
				detail = "ATKACPI 未就绪";
				return false;
			}
			int raw = GetDeviceStatusRawLocked(DEVID_TOUCHPAD);
			if (raw < 0 || (raw & PRESENCE_BIT) == 0)
			{
				detail = $"机型未开放 0x{DEVID_TOUCHPAD:X8} (raw={raw})";
				return false;
			}
			bool curOn = (raw & 1) != 0;
			int next = curOn ? 0 : 1;
			if (SetDeviceIntLocked(DEVID_TOUCHPAD, next))
			{
				_touchpadEnabled = next != 0;
				detail = next != 0 ? "开" : "关";
				_log?.Invoke($"[asus-hid] 触控板 -> {detail} (0x{DEVID_TOUCHPAD:X8})");
				return true;
			}
			detail = $"写入 0x{DEVID_TOUCHPAD:X8}={next} 失败";
			return false;
		}
	}

	private bool ReadIsUsbCChargerLocked()
	{
		int raw = GetDeviceStatusRawLocked(DEVID_CHARGER_STATUS);
		if (raw < 0) return false;
		// bit0 = 原装电源, bit1 = USB-C PD 供电
		int bits = raw & 0xFFFF;
		return (bits & 0x02) != 0 && (bits & 0x01) == 0;
	}

	public bool IsUsbCChargerNow()
	{
		EnsureProbed();
		lock (_gate)
		{
			if (!_isAsusDevice || !_atkAvailable || !_supportsUsbCDetect) return false;
			return ReadIsUsbCChargerLocked();
		}
	}

	public AsusGpuPowerApplyResult ApplyGpuPower(int? dynamicBoostWatts, int? tempTargetC, bool reset = false, int? tgpOffsetWatts = null)
	{
		EnsureProbed();
		lock (_gate)
		{
			if (!_isAsusDevice)
			{
				return new AsusGpuPowerApplyResult(false, -1, -1, -1, "当前设备不是华硕 ROG 机型");
			}
			if (!_atkAvailable)
			{
				return new AsusGpuPowerApplyResult(false, _currentGpuTgpOffsetW, _currentGpuDynamicBoostW, _currentGpuTempTargetC, _lastError ?? "华硕 ATKACPI 接口未就绪");
			}

			int targetTgpOff = reset ? 0 : (tgpOffsetWatts.HasValue ? Math.Clamp(tgpOffsetWatts.Value, 0, GpuTgpOffsetMaxWatts) : _currentGpuTgpOffsetW);
			int targetBoost = reset ? 15 : (dynamicBoostWatts.HasValue ? Math.Clamp(dynamicBoostWatts.Value, GpuDynamicBoostMinWatts, GpuDynamicBoostMaxWatts) : _currentGpuDynamicBoostW);
			int targetTemp = reset ? 87 : (tempTargetC.HasValue ? Math.Clamp(tempTargetC.Value, GpuTempTargetMinCelsius, GpuTempTargetMaxCelsius) : _currentGpuTempTargetC);
			bool anyAttempted = false;
			bool anyOk = false;
			bool tgpReadbackMismatch = false;

			if (_supportsGpuTgpOffset && (reset || tgpOffsetWatts.HasValue))
			{
				// 奥创顺序：仅在用户往上加自定义 TGP (>0W) 时才自动切手动档 (4)；拉回基础 80W (0W) 时绝不破坏安静档
				if (!reset && targetTgpOff > 0 && _supportsThermalProfile && _currentThermalProfile != "manual")
				{
					if (SetDeviceIntLocked(DEVID_THROTTLE_THERMAL_POLICY, 4))
					{
						_currentThermalProfile = "manual";
						TryApplyWindowsPowerOverlay("manual");
						System.Threading.Thread.Sleep(80);
						_log?.Invoke("[asus-gpu] 写入自定义 TGP (>+0W) 前已自动握手进入华硕手动档 (4)");
					}
				}
				anyAttempted = true;
				if (SetDeviceIntLocked(DEVID_DGPU_SET_TGP, targetTgpOff))
				{
					_currentGpuTgpOffsetW = reset ? -1 : targetTgpOff;
					anyOk = true;
					System.Threading.Thread.Sleep(60);
					int rbRaw = GetDeviceStatusRawLocked(DEVID_DGPU_SET_TGP);
					int rbW = (rbRaw >= 0 && (rbRaw & PRESENCE_BIT) != 0) ? (rbRaw & 0xFFFF) : -1;
					if (!reset && rbW >= 0 && rbW <= GpuTgpOffsetMaxWatts && rbW != targetTgpOff)
					{
						_currentGpuTgpOffsetW = rbW;
						tgpReadbackMismatch = true;
						_log?.Invoke($"[asus-gpu] 写入 GPU 功率加量 +{targetTgpOff}W 后回读={rbW}W（可能被当前性能档位锁定）");
					}
					else
					{
						_log?.Invoke($"[asus-gpu] 写入 GPU 功率加量 DGPU_SET_TGP = +{targetTgpOff}W (0x{DEVID_DGPU_SET_TGP:X8}) 回读={rbW}W");
					}
				}
				else
				{
					_log?.Invoke($"[asus-gpu] 写入 GPU 功率加量 +{targetTgpOff}W 失败");
				}
			}

			if (_supportsGpuDynamicBoost && (reset || dynamicBoostWatts.HasValue))
			{
				anyAttempted = true;
				if (SetDeviceIntLocked(DEVID_NV_DYN_BOOST, targetBoost))
				{
					_currentGpuDynamicBoostW = reset ? -1 : targetBoost;
					anyOk = true;
					_log?.Invoke($"[asus-gpu] 写入动态加速 Dynamic Boost = +{targetBoost}W (0x{DEVID_NV_DYN_BOOST:X8})");
				}
				else
				{
					_log?.Invoke($"[asus-gpu] 写入动态加速 +{targetBoost}W 失败");
				}
			}

			if (_supportsGpuTempTarget && (reset || tempTargetC.HasValue))
			{
				anyAttempted = true;
				if (SetDeviceIntLocked(DEVID_NV_TEMP_TARGET, targetTemp))
				{
					_currentGpuTempTargetC = reset ? -1 : targetTemp;
					anyOk = true;
					_log?.Invoke($"[asus-gpu] 写入独显温度墙 Temp Target = {targetTemp}°C (0x{DEVID_NV_TEMP_TARGET:X8})");
				}
				else
				{
					_log?.Invoke($"[asus-gpu] 写入独显温度墙 {targetTemp}°C 失败");
				}
			}

			if (!anyAttempted)
			{
				return new AsusGpuPowerApplyResult(false, _currentGpuTgpOffsetW, _currentGpuDynamicBoostW, _currentGpuTempTargetC, "当前机型固件未开放 ATKACPI 独显功耗调节项");
			}
			string msg = reset
				? (anyOk ? "已恢复华硕独显默认设置（+0W / +15W / 87°C）" : "恢复默认失败")
				: (tgpReadbackMismatch
					? $"固件回读加量为 +{_currentGpuTgpOffsetW}W（未按 +{targetTgpOff}W 生效，可尝试切回「性能」档或拉低下方「锁频」强制压功耗）"
					: (anyOk ? "华硕独显功耗设置已应用" : "华硕独显功耗写入被拒绝（请确认已插电）"));
			return new AsusGpuPowerApplyResult(anyOk, _currentGpuTgpOffsetW, _currentGpuDynamicBoostW, _currentGpuTempTargetC, msg);
		}
	}

	public AsusGpuApplyResult ApplyGpuMode(string requestedMode, bool isOnAc, bool disableGpuOnUsbC = false)
	{
		EnsureProbed();
		string target = NormalizeGpuMode(requestedMode);
		lock (_gate)
		{
			if (!_isAsusDevice)
			{
				return new AsusGpuApplyResult(false, false, "standard", null, "当前设备不是华硕 ROG 机型");
			}
			if (!_atkAvailable)
			{
				return new AsusGpuApplyResult(false, false, _hardwareMode, _pendingRebootMode, _lastError ?? "华硕 ATKACPI 接口未就绪");
			}

			if (target == "ultimate")
			{
				if (!_supportsMux)
				{
					return new AsusGpuApplyResult(false, false, _hardwareMode, _pendingRebootMode, "当前机型不支持硬件 MUX 独显直连开关");
				}
				if (_supportsEco && !SetDeviceIntLocked(DEVID_DGPU_DISABLE, 0))
				{
					return new AsusGpuApplyResult(false, false, _hardwareMode, _pendingRebootMode, "唤醒独立显卡失败（dgpu_disable=0 被拒绝）");
				}
				if (!SetDeviceIntLocked(_muxDeviceId, 0))
				{
					return new AsusGpuApplyResult(false, false, _hardwareMode, _pendingRebootMode, "写入 MUX 独显直连失败");
				}
				_pendingRebootMode = "ultimate";
				_log?.Invoke("[asus-gpu] 已写入独显直连 (mux=0)，等待重启生效");
				return new AsusGpuApplyResult(true, true, "ultimate", "ultimate", "已写入「独显输出」，重启电脑后生效");
			}

			// 从独显直连切出：先写 mux=1 并提示重启
			if (_hardwareMode == "ultimate" && _supportsMux)
			{
				if (!SetDeviceIntLocked(_muxDeviceId, 1))
				{
					return new AsusGpuApplyResult(false, false, _hardwareMode, _pendingRebootMode, "退出独显直连失败（mux=1 被拒绝）");
				}
				_pendingRebootMode = target;
				_log?.Invoke("[asus-gpu] 已写入退出独显直连 (mux=1)，等待重启生效，目标=" + target);
				return new AsusGpuApplyResult(true, true, target, target, "已切换 MUX，重启电脑后生效");
			}

			// 若此前写了待重启的独显直连，撤回 mux=1
			if (_pendingRebootMode == "ultimate" && _supportsMux)
			{
				if (!SetDeviceIntLocked(_muxDeviceId, 1)) return new AsusGpuApplyResult(false,true,_hardwareMode,_pendingRebootMode,"撤回待重启 MUX 写入未被固件接受");
				_pendingRebootMode = null;
			}

			bool autoEco = !isOnAc || (disableGpuOnUsbC && _supportsUsbCDetect && ReadIsUsbCChargerLocked());
			string runtimeTarget = target == "optimized" ? (autoEco ? "eco" : "standard") : target;
			if (runtimeTarget == "eco")
			{
				if (!_supportsEco)
				{
					return new AsusGpuApplyResult(false, false, _hardwareMode, null, "当前机型不支持硬件关闭独立显卡供电");
				}
				if (!SetDeviceIntLocked(DEVID_DGPU_DISABLE, 1))
				{
					return new AsusGpuApplyResult(false, false, _hardwareMode, null, "切换集显模式失败（可能仍有程序占用独显，请先关闭游戏）");
				}
				if (!HasModeReadbackLocked(DEVID_DGPU_DISABLE,1)) return new AsusGpuApplyResult(false,false,_hardwareMode,_pendingRebootMode,"集显模式请求已受理，实际状态尚未确认，请刷新");
				_hardwareMode = "eco";
				_pendingRebootMode = null;
				_log?.Invoke("[asus-gpu] 已切换至集显模式 (dgpu_disable=1)");
				return new AsusGpuApplyResult(true, false, "eco", null, target == "optimized" ? "自动调节：当前电池供电 → 已切集显模式" : "已切换为「集显模式」");
			}
			else
			{
				if (_supportsEco && !SetDeviceIntLocked(DEVID_DGPU_DISABLE, 0))
				{
					return new AsusGpuApplyResult(false, false, _hardwareMode, null, "恢复独显供电失败（dgpu_disable=0 被拒绝）");
				}
				if (_supportsEco && !HasModeReadbackLocked(DEVID_DGPU_DISABLE,0)) return new AsusGpuApplyResult(false,false,_hardwareMode,_pendingRebootMode,"独显请求已受理，实际状态尚未确认，请刷新");
				_hardwareMode = "standard";
				_pendingRebootMode = null;
				_log?.Invoke("[asus-gpu] 已切换至混合输出 (dgpu_disable=0)");
				return new AsusGpuApplyResult(true, false, "standard", null, target == "optimized" ? "自动调节：当前插电供电 → 已切混合输出" : "已切换为「混合输出」");
			}
		}
	}

	public AsusGpuApplyResult UndoPendingReboot()
	{
		lock (_gate)
		{
			if (!_isAsusDevice || !_atkAvailable || string.IsNullOrEmpty(_pendingRebootMode))
			{
				return new AsusGpuApplyResult(true, false, _hardwareMode, null, "当前没有待重启变更");
			}
			int restoreMux = _hardwareMode == "ultimate" ? 0 : 1;
			if (_supportsMux && !SetDeviceIntLocked(_muxDeviceId, restoreMux))
			{
				return new AsusGpuApplyResult(false, true, _pendingRebootMode, _pendingRebootMode, "撤销 MUX 写入失败");
			}
			_pendingRebootMode = null;
			_log?.Invoke("[asus-gpu] 已撤销待重启 MUX 变更，恢复 mux=" + restoreMux);
			return new AsusGpuApplyResult(true, false, _hardwareMode, null, "已撤销待重启变更，保持原模式");
		}
	}

    public AsusGpuApplyResult? HandlePowerLineChanged(bool isOnAc, string configuredMode, bool disableGpuOnUsbC = false, Func<bool>? isCurrent = null)
    {
        if (NormalizeGpuMode(configuredMode) != "optimized") return null;
        lock (_gate)
        {
            if (!_isAsusDevice || !_atkAvailable || !_supportsEco || _hardwareMode == "ultimate" ||
                !string.IsNullOrEmpty(_pendingRebootMode) || isCurrent?.Invoke()==false) return null;
            // Re-evaluate USB-C on every fresh event, even if the AC bit did not change.
            bool eco=!isOnAc || (disableGpuOnUsbC && _supportsUsbCDetect && ReadIsUsbCChargerLocked());
            if(isCurrent?.Invoke()==false) return null;
            if(HasModeReadbackLocked(DEVID_DGPU_DISABLE,eco?1:0))
            {
                _hardwareMode=eco?"eco":"standard";
                return new AsusGpuApplyResult(true,false,_hardwareMode,null,"已回读相同状态，无需重复切换");
            }
            if(isCurrent?.Invoke()==false) return null;
            // No MUX switch in this branch. Hold gate across existing manual and power-event paths.
            return ApplyGpuMode(eco?"eco":"standard",isOnAc,disableGpuOnUsbC);
        }
    }

	public static bool RequestSystemReboot(out string error)
	{
		error = string.Empty;
		try
		{
			using Process? p = Process.Start(new ProcessStartInfo
			{
				FileName = "shutdown.exe",
				Arguments = "/r /t 3 /c \"MaxTool 正在重启以应用华硕显示模式变更\"",
				UseShellExecute = false,
				CreateNoWindow = true
			});
			return p != null;
		}
		catch (Exception ex)
		{
			error = ex.Message;
			return false;
		}
	}

	private void TryOpenHandleLocked()
	{
		if (_handle != 0 && _handle != -1)
		{
			return;
		}
		nint h = CreateFileW(@"\\.\ATKACPI", GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, 0, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, 0);
		if (h != 0 && h != -1)
		{
			_handle = h;
		}
	}

	private void ProbeCapabilitiesLocked()
	{
		int ecoRaw = GetDeviceStatusRawLocked(DEVID_DGPU_DISABLE);
		_supportsEco = ecoRaw >= 0 && (ecoRaw & PRESENCE_BIT) != 0;

		int muxRog = GetDeviceStatusRawLocked(DEVID_GPU_MUX_ROG);
		if (muxRog >= 0 && (muxRog & PRESENCE_BIT) != 0)
		{
			_supportsMux = true;
			_muxDeviceId = DEVID_GPU_MUX_ROG;
		}
		else
		{
			int muxVivo = GetDeviceStatusRawLocked(DEVID_GPU_MUX_VIVO);
			if (muxVivo >= 0 && (muxVivo & PRESENCE_BIT) != 0)
			{
				_supportsMux = true;
				_muxDeviceId = DEVID_GPU_MUX_VIVO;
			}
			else
			{
				_supportsMux = false;
			}
		}
		int baseTgpRaw = GetDeviceStatusRawLocked(DEVID_DGPU_BASE_TGP);
		if (baseTgpRaw >= 0 && (baseTgpRaw & PRESENCE_BIT) != 0)
		{
			int w = baseTgpRaw & 0xFFFF;
			if (w >= 15 && w <= 300)
			{
				_gpuBaseTgpWatts = w;
			}
		}

		int boostRaw = GetDeviceStatusRawLocked(DEVID_NV_DYN_BOOST);
		if (boostRaw >= 0 && (boostRaw & PRESENCE_BIT) != 0)
		{
			_supportsGpuDynamicBoost = true;
			int bw = boostRaw & 0xFFFF;
			if (bw >= GpuDynamicBoostMinWatts && bw <= GpuDynamicBoostMaxWatts)
			{
				_currentGpuDynamicBoostW = bw;
			}
		}
		else
		{
			_supportsGpuDynamicBoost = false;
		}

		int tempRaw = GetDeviceStatusRawLocked(DEVID_NV_TEMP_TARGET);
		if (tempRaw >= 0 && (tempRaw & PRESENCE_BIT) != 0)
		{
			_supportsGpuTempTarget = true;
			int tc = tempRaw & 0xFFFF;
			if (tc >= GpuTempTargetMinCelsius && tc <= GpuTempTargetMaxCelsius)
			{
				_currentGpuTempTargetC = tc;
			}
		}
		else
		{
			_supportsGpuTempTarget = false;
		}

		int tgpSetRaw = GetDeviceStatusRawLocked(DEVID_DGPU_SET_TGP);
		if (tgpSetRaw >= 0 && (tgpSetRaw & PRESENCE_BIT) != 0)
		{
			_supportsGpuTgpOffset = true;
			int ow = tgpSetRaw & 0xFFFF;
			if (ow >= 0 && ow <= GpuTgpOffsetMaxWatts)
			{
				_currentGpuTgpOffsetW = ow;
			}
		}
		else
		{
			_supportsGpuTgpOffset = false;
		}

		int profRaw = GetDeviceStatusRawLocked(DEVID_THROTTLE_THERMAL_POLICY);
		if (profRaw >= 0 && (profRaw & PRESENCE_BIT) != 0)
		{
			_supportsThermalProfile = true;
			_currentThermalProfile = (profRaw & 0xFFFF) switch
			{
				2 => "silent",
				1 => "turbo",
				4 => "manual",
				_ => "balanced"
			};
		}
		else
		{
			_supportsThermalProfile = false;
		}

		int bootRaw = GetDeviceStatusRawLocked(DEVID_BOOT_SOUND);
		if (bootRaw >= 0 && (bootRaw & PRESENCE_BIT) != 0)
		{
			_supportsBootSound = true;
			_bootSoundEnabled = (bootRaw & 0xFFFF) != 0;
		}
		else
		{
			_supportsBootSound = false;
		}

		int chgRaw = GetDeviceStatusRawLocked(DEVID_CHARGER_STATUS);
		_supportsUsbCDetect = chgRaw >= 0;

		_log?.Invoke($"[asus-gpu] 探测完成 eco={_supportsEco} mux={_supportsMux} (id=0x{_muxDeviceId:X8}) baseTgp={_gpuBaseTgpWatts}W tgpSet={_supportsGpuTgpOffset}({_currentGpuTgpOffsetW}W) profile={_supportsThermalProfile}({_currentThermalProfile}) boost={_supportsGpuDynamicBoost}({_currentGpuDynamicBoostW}W) temp={_supportsGpuTempTarget}({_currentGpuTempTargetC}C) bootSound={_supportsBootSound}({_bootSoundEnabled}) usbCDetect={_supportsUsbCDetect}");
	}

	private void RefreshHardwareModeLocked()
	{
		if (_supportsMux)
		{
			int muxRaw = GetDeviceStatusRawLocked(_muxDeviceId);
			if (muxRaw >= 0 && (muxRaw & 0xFFFF) == 0)
			{
				_hardwareMode = "ultimate";
				return;
			}
		}
		if (_supportsEco)
		{
			int ecoRaw = GetDeviceStatusRawLocked(DEVID_DGPU_DISABLE);
			if (ecoRaw >= 0 && (ecoRaw & 0xFFFF) == 1)
			{
				_hardwareMode = "eco";
				return;
			}
		}
		_hardwareMode = "standard";
	}

	private int GetDeviceStatusRawLocked(uint deviceId)
	{
		byte[]? resp = InvokeControlLocked(METHOD_DSTS, BitConverter.GetBytes(deviceId));
		if (resp == null || resp.Length < 4)
		{
			return -1;
		}
		return BitConverter.ToInt32(resp, 0);
	}

    private bool HasModeReadbackLocked(uint deviceId,int expected)
    {
        int raw=GetDeviceStatusRawLocked(deviceId);
        return OemHardwareSafety.AsusModeReadback(raw,PRESENCE_BIT,expected);
    }

	private bool SetDeviceIntLocked(uint deviceId, int value)
	{
		byte[] args = new byte[8];
		BitConverter.GetBytes(deviceId).CopyTo(args, 0);
		BitConverter.GetBytes(value).CopyTo(args, 4);
		byte[]? reply=InvokeControlLocked(METHOD_DEVS,args);
		_lastDevsExplicitReject=reply is { Length: >=4 } && BitConverter.ToInt32(reply,0)==0;
		return IsDevsAccepted(reply);
	}

    // DEVS is an OEM operation receipt, not a proof of subsequent physical state.
    internal static bool IsDevsAccepted(byte[]? response) => OemHardwareSafety.AsusDevsAcknowledged(response);

	private byte[]? InvokeControlLocked(uint methodId, byte[] args)
	{
		if (_handle == 0 || _handle == -1)
		{
			return null;
		}
		byte[] input = new byte[8 + args.Length];
		BitConverter.GetBytes(methodId).CopyTo(input, 0);
		BitConverter.GetBytes(args.Length).CopyTo(input, 4);
		args.CopyTo(input, 8);
		byte[] output = new byte[16];
		if (!DeviceIoControl(_handle, IOCTL_ATKACPI, input, input.Length, output, output.Length, out int returned, 0))
        {
            // Next EnsureProbed can reopen the channel; never a busy loop.
            int error=Marshal.GetLastWin32Error();
            if(error is 6 or 433 or 1167 or 1117)
            {
                try { CloseHandle(_handle); } catch { }
                _handle=-1; _atkAvailable=false;
                _lastError="ATKACPI 通道失联，等待重新探测";
            }
            return null;
        }
        if (returned<4 || returned>output.Length) return null;
        Array.Resize(ref output,returned);
        return output;
	}

	public void Dispose()
	{
		lock (_gate)
		{
			_disposed=true; _atkAvailable=false;
			if (_handle != 0 && _handle != -1)
			{
				try
				{
					CloseHandle(_handle);
				}
				catch
				{
				}
				_handle = -1;
			}
		}
	}
}
