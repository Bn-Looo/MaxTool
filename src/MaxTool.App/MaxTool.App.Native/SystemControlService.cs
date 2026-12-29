using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Windows.Forms;
using MaxTool.Core.Config;
using MaxTool.Core.Diagnostics;
using MaxTool.Core.Services;
using Microsoft.Win32;

namespace MaxTool.App.Native;

public sealed record DisplayOrientationInfo(bool IsNativePortrait, bool IsPortraitNow, uint CurrentRotation, int Width, int Height);

public sealed class SystemControlService : IDisposable
{
	private sealed record BoundDisplay(string Name, string Binding, uint Rotation);

	private sealed record CurrentDisplay(BoundDisplay Target, DEVMODEA Mode, bool Dynamic, double Hz);

	private struct DEVMODEA
	{
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
		public string DeviceName;

		public ushort SpecVersion;

		public ushort DriverVersion;

		public ushort StructureBytes;

		public ushort DriverExtra;

		public uint FieldMask;

		public int PosX;

		public int PosY;

		public uint Rotation;

		public uint FixedOutput;

		public short dmColor;

		public short dmDuplex;

		public short dmYResolution;

		public short dmTTOption;

		public short dmCollate;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
		public string dmFormName;

		public ushort dmLogPixels;

		public uint BitsPerPixel;

		public uint PixelWidth;

		public uint PixelHeight;

		public uint DisplayFlags;

		public uint Frequency;

		public uint dmICMMethod;

		public uint dmICMIntent;

		public uint dmMediaType;

		public uint dmDitherType;

		public uint dmReserved1;

		public uint dmReserved2;

		public uint dmPanningWidth;

		public uint dmPanningHeight;
	}

	private struct DISPLAYCONFIG_LUID
	{
		public uint LowPart;

		public int HighPart;
	}

	private struct DISPLAYCONFIG_RATIONAL
	{
		public uint Numerator;

		public uint Denominator;
	}

	private struct DISPLAYCONFIG_2DREGION
	{
		public DISPLAYCONFIG_2DREGION() { }

		public uint cx = default;

		public uint cy = default;
	}

	private struct DISPLAYCONFIG_PATH_SOURCE_INFO
	{
		public DISPLAYCONFIG_PATH_SOURCE_INFO() { }

		public DISPLAYCONFIG_LUID Adapter = default;

		public uint id = default;

		public uint ModeIndex = default;

		public uint StatusBits = default;
	}

	private struct DISPLAYCONFIG_PATH_TARGET_INFO
	{
		public DISPLAYCONFIG_PATH_TARGET_INFO() { }

		public DISPLAYCONFIG_LUID Adapter = default;

		public uint id = default;

		public uint ModeIndex = default;

		public uint OutputKind = default;

		public uint RotateKind = default;

		public uint ScaleKind = default;

		public DISPLAYCONFIG_RATIONAL Rate;

		public uint Scanline = default;

		public int IsAvailable = default;

		public uint StatusBits = default;
	}

	private struct DISPLAYCONFIG_PATH_INFO
	{
		public DISPLAYCONFIG_PATH_INFO() { }

		public DISPLAYCONFIG_PATH_SOURCE_INFO Source = default;

		public DISPLAYCONFIG_PATH_TARGET_INFO Target;

		public uint flagBits;
	}

	[StructLayout(LayoutKind.Explicit, Size = 64)]
	private struct DISPLAYCONFIG_MODE_INFO
	{
		[FieldOffset(0)]
		public uint Kind;

		[FieldOffset(4)]
		public uint id;

		[FieldOffset(8)]
		public DISPLAYCONFIG_LUID Adapter;

		[FieldOffset(16)]
		public ulong PixelClock;

		[FieldOffset(24)]
		public DISPLAYCONFIG_RATIONAL HsyncRate;

		[FieldOffset(32)]
		public DISPLAYCONFIG_RATIONAL VsyncRate;

		[FieldOffset(40)]
		public DISPLAYCONFIG_2DREGION ActiveArea;

		[FieldOffset(48)]
		public DISPLAYCONFIG_2DREGION TotalArea;

		[FieldOffset(56)]
		public uint SignalKind;

		[FieldOffset(60)]
		public uint Scanline;
	}

	private struct DISPLAYCONFIG_DEVICE_INFO_HEADER
	{
		public uint Type;

		public uint Size;

		public DISPLAYCONFIG_LUID Adapter;

		public uint Id;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
	{
		public DISPLAYCONFIG_DEVICE_INFO_HEADER Header;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
		public string GdiName;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct DISPLAYCONFIG_TARGET_DEVICE_NAME
	{
		public DISPLAYCONFIG_DEVICE_INFO_HEADER Header;

		public uint Flags;

		public uint OutputTechnology;

		public ushort EdidManufactureId;

		public ushort EdidProductCodeId;

		public uint ConnectorInstance;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
		public string FriendlyName;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		public string DevicePath;
	}

	private sealed record PreferenceBackup(Guid Scheme, uint OriginalAc, uint OriginalDc, uint AppliedAc, uint AppliedDc, string Mode);

	private struct FILETIME
	{
		public FILETIME() { }

		public uint dwLowDateTime = default;

		public uint dwHighDateTime = default;
	}

	private struct SYSTEM_POWER_STATUS
	{
		public byte ACLineStatus;

		public byte BatteryFlag;

		public byte BatteryLifePercent;

		public byte SystemStatusFlag;

		public int BatteryLifeTime;

		public int BatteryFullLifeTime;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
	private struct MEMORYSTATUSEX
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

	[ComImport]
	[Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
	private class MMDeviceEnumeratorComObject
	{
	}

	[Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IMMDeviceEnumerator
	{
		int NotImpl1();

		[PreserveSig]
		int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppDevice);
	}

	[Guid("D666063F-1587-4E43-81F1-B948E807363F")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IMMDevice
	{
		[PreserveSig]
		int Activate(ref Guid iid, int dwClsCtx, nint pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
	}

	[Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IAudioEndpointVolume
	{
		int RegisterControlChangeNotify(nint pNotify);

		int UnregisterControlChangeNotify(nint pNotify);

		int GetChannelCount(out uint pnChannelCount);

		int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);

		[PreserveSig]
		int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);

		int GetMasterVolumeLevel(out float pfLevelDB);

		[PreserveSig]
		int GetMasterVolumeLevelScalar(out float pfLevel);

		int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);

		int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);

		int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);

		int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);

		[PreserveSig]
		int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);

		[PreserveSig]
		int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
	}

	private readonly object _healthReadGate = new object();

	private long _batteryHealthAt = -60000L;

	private BatteryHealthReading? _batteryHealth;

	private long _batteryHealthGeneration;

	private long _healthCacheGeneration = -1L;

	private readonly ScreenOutputMeter _screenOutput = new ScreenOutputMeter();

	private readonly DesktopFrameMeter _desktopMeter = new DesktopFrameMeter();

	private readonly GameFrameSeries _gameFrameSeries = new GameFrameSeries();

	private static readonly Guid SubProcessor = new Guid("54533251-82be-4824-96c1-47b60b740d00");

	private static readonly Guid PerfBoostMode = new Guid("be337238-0d82-4146-a960-4f3749d470c7");

	private static readonly Guid ProcFreqMax = new Guid("75b0ae3f-bce0-45a7-8c89-c9611c25e100");

	private static readonly Guid ProcFreqMax1 = new Guid("75b0ae3f-bce0-45a7-8c89-c9611c25e101");

	private static readonly Guid EppPolicy = new Guid("36687f9e-e3a5-4dbf-b1dc-15eb381c6863");

	private static readonly (int Width, int Height)[] StandardResolutions = new(int, int)[3]
	{
		(1920, 1080),
		(1600, 900),
		(1280, 720)
	};

	private readonly string _cpuName;

	private readonly string _dmiManufacturer;

	private readonly string _dmiProductName;

	private readonly string _dmiBaseboardProduct;

	private readonly PowerPeripheralOptimizer? _powerOptimizer;

	private readonly AmdGpuTelemetryService _telemetry = new AmdGpuTelemetryService();

	private readonly GpuPowerEstimator _gpuPowerEstimator = new GpuPowerEstimator();

	private readonly object _gpuEstimatorInitLock = new object();

	private volatile bool _gpuEstimatorInitialized;

	private readonly HardwareServiceClient _hwClient = new HardwareServiceClient();
	private readonly PeripheralBatteryService _peripheralBattery = new PeripheralBatteryService();

	public void RegisterJoyConBatteryProvider(Func<List<PeripheralBatteryItem>>? provider)
	{
		_peripheralBattery.RegisterJoyConProvider(provider);
	}

	public List<PeripheralBatteryItem> RefreshPeripheralBatteriesNow(out long generation, bool background = false)
	{
		return background ? _peripheralBattery.GetSnapshotAndTriggerBackgroundRefresh(out generation) : _peripheralBattery.RefreshNow(out generation);
	}

	public string BuildPeripheralBatteryDiagnosticSummary()
	{
		return _peripheralBattery.BuildDiagnosticProbeSummary();
	}

	private readonly object _cpuLock = new object();

	private readonly object _audioLock = new object();

	private readonly object _wmiCacheLock = new object();
	private int _batteryWmiInFlight, _slowWmiInFlight;
	private long _wmiBatteryGeneration, _wmiBrightnessGeneration;






	private int _lastCpuPercent;

	private DateTime _wmiCachedAtUtc = DateTime.MinValue;

	private DateTime _batteryCachedAtUtc = DateTime.MinValue;

	private DateTime _fullCapCachedAtUtc = DateTime.MinValue;

	private bool _cachedBrightnessSupported;

	private int _cachedBrightnessPercent = 70;

	private int _cachedThermalZoneTempC;

	private long _thermalSampleTick = -1L;

	private bool _skipThermalZoneWmi;

	private bool _cachedHasBatteryWmi;

	private bool _cachedIsCharging;

	private bool _cachedIsDischarging;

	private double? _cachedBatteryWatts;

	private double _cachedRemainingWh;

	private double _cachedFullWh;

	private double _cachedVoltageVolts;

	private double _emaSystemDrawWatts;

	private double _slowApuWatts = -1.0;

	private readonly BatteryEtaEstimator _batteryEta = new BatteryEtaEstimator();

	private int _driverEtaSeconds;

	private readonly object _displayCacheLock = new object();

	private DateTime _lastDisplayEnumUtc = DateTime.MinValue;

	private DateTime _lastDisplayCcdUtc = DateTime.MinValue;

	private uint _cachedDisplayWidth;

	private uint _cachedDisplayHeight;

	private uint _cachedDisplayOrient;

	private string _cachedDisplayBinding = string.Empty;

	private string _cachedDisplayModeVersion = string.Empty;

	private int _cachedRefreshRateHz;

	private int _cachedBaseRefreshRateHz;

	private bool _cachedIsDynamicRefreshRate;

	private int _cachedDynamicCeilingHz;

	private bool _cachedDynamicSupported;

	private List<int> _cachedSupportedRates = new List<int>();

	private List<string> _cachedSupportedResolutions = new List<string>();

	private DateTime _lastAudioQueryUtc = DateTime.MinValue;

	private int _cachedVolPct = 50;

	private bool _cachedIsMuted;

	private DateTime _lastCpuSchemeQueryUtc = DateTime.MinValue;

	private bool _cachedCpuIsAc;

	private string _cachedCpuBoostMode = string.Empty;

	private bool _cachedCpuBoostKnown;

	private string _cachedCpuBoostState = "unknown";

	private string _lastKnownCpuBoostMode = string.Empty;

	private bool? _lastKnownCpuIsAc;

	private int _cachedCpuMaxFreqMhz;

	private static readonly TimeSpan DiskTemperatureSampleInterval = TimeSpan.FromSeconds(3.0);

	private readonly DiskTemperatureReader _diskTempReader = new DiskTemperatureReader();

	private DateTime _lastDiskTempAttemptUtc = DateTime.MinValue;

	private double? _cachedDiskTempC;

	private readonly object _nvSampleGate = new();
	private NvidiaGpuSensors? _cachedNvSensors;
	private IReadOnlyList<NvidiaGpuSensors> _cachedNvSensorSet = Array.Empty<NvidiaGpuSensors>();
	private long _nvCapturedTickMs;
	private readonly Dictionary<ulong, (DgpuPciAddress? Address, long RetryAfter)> _nvLuidAddresses = new();
	private ulong[] _nvTaskMgrTopology = Array.Empty<ulong>();

	private long _nvNextSample;

	private long _nvRevision;

	private int _nvMisses;

	private readonly NetworkSpeedSampler _netSpeedSampler = new NetworkSpeedSampler();

	private readonly List<int> _egpuUsageHistory = new List<int>(60);

	private string _lastKnownEgpuName = string.Empty;

	private readonly List<int> _egpuTempHistory = new List<int>(60);

	private const int CurrentModeIndex = -1;

	private const int ModeChangeOk = 0;

	private const uint ApplyToRegistry = 1u;

	private const uint TestDisplayMode = 2u;

	private const uint FieldWidth = 524288u;

	private const uint FieldHeight = 1048576u;

	private const uint FieldFrequency = 4194304u;

	private const uint DmDisplayOrientation = 0x00000080u;

	private const uint DisplayModeFieldsWithOrientation = 0x00580080u;

	private const uint QueryActiveOnly = 2u;

	private const uint QueryVirtualAware = 64u;

	private const uint SetUseSupplied = 32u;

	private const uint SetApply = 128u;

	private const uint SetPersist = 512u;

	private const uint SetValidate = 64u;

	private const uint SetVirtualAware = 131072u;

	private const uint PathIsActive = 1u;

	private const uint PathBoostFlag = 16u;

	private const uint ModeKindTarget = 2u;

	private readonly object _displayWriteGate = new object();

	private long _displayRefreshWriteGeneration;

	private readonly object _cpuPowerProofGate = new object();

	public HardwareServiceClient HardwareClient => _hwClient;

	public string DmiManufacturer => _dmiManufacturer;

	public string DmiProductName => _dmiProductName;

	public string DmiBaseboardProduct => _dmiBaseboardProduct;

	public string GpuAdapterName => _telemetry.AdapterLabel;

	public NvidiaGpuService? NvidiaGpu { get; set; }

	public string GpuSourceMode { get; set; } = "auto";


	public string ActiveGpuSource { get; private set; } = "igpu";


	public string ActiveGpuName { get; private set; } = string.Empty;


	public long DisplayRefreshWriteGeneration => Interlocked.Read(ref _displayRefreshWriteGeneration);

	private static string PreferencePath => Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "cpu-preference-session.json");

	public event Action? GpuSourceChanged;

	public BatteryHealthReading ReadBatteryHealth()
	{
		lock (_healthReadGate)
		{
			bool? acOnline = null;
			long num = Interlocked.Read(ref _batteryHealthGeneration);
			if (!GetSystemPowerStatus(out var lpSystemPowerStatus) || !WindowsOptimizePower.RecognizeBattery(lpSystemPowerStatus.BatteryFlag, lpSystemPowerStatus.BatteryLifePercent))
			{
				_batteryHealth = null;
				return BatteryHealthPolicy.Summarize(Array.Empty<BatteryPackReading>(), null);
			}
			if (lpSystemPowerStatus.ACLineStatus <= 1)
			{
				acOnline = lpSystemPowerStatus.ACLineStatus == 1;
			}
			long tickCount = Environment.TickCount64;
			if ((object?)_batteryHealth != null && num == _healthCacheGeneration && tickCount - _batteryHealthAt < 3000)
			{
				return _batteryHealth with
				{
					AcOnline = acOnline
				};
			}
			Dictionary<string, uint?> active = ReadBatteryField("BatteryStatus", "RemainingCapacity");
			Dictionary<string, uint?> design = ReadBatteryField("BatteryStaticData", "DesignedCapacity");
			Dictionary<string, uint?> full = ReadBatteryField("BatteryFullChargedCapacity", "FullChargedCapacity");
			Dictionary<string, uint?> cycles = ReadBatteryField("BatteryCycleCount", "CycleCount");
			uint? value;
			BatteryPackReading[] packs = active.Keys.Select((string id) => new BatteryPackReading(Wh(design, id, permitsZero: false), Wh(full, id, permitsZero: false), Wh(active, id, permitsZero: true), (cycles.TryGetValue(id, out value) && value.HasValue && value.GetValueOrDefault() <= 100000) ? new int?((int)value.Value) : null)).ToArray();
			if (!GetSystemPowerStatus(out var lpSystemPowerStatus2) || !WindowsOptimizePower.RecognizeBattery(lpSystemPowerStatus2.BatteryFlag, lpSystemPowerStatus2.BatteryLifePercent) || Interlocked.Read(ref _batteryHealthGeneration) != num)
			{
				_batteryHealth = null;
				return BatteryHealthPolicy.Summarize(Array.Empty<BatteryPackReading>(), null);
			}
			acOnline = ((lpSystemPowerStatus2.ACLineStatus <= 1) ? new bool?(lpSystemPowerStatus2.ACLineStatus == 1) : null);
			_healthCacheGeneration = num;
			_batteryHealthAt = tickCount;
			return _batteryHealth = BatteryHealthPolicy.Summarize(packs, acOnline);
		}
		static double? Wh(Dictionary<string, uint?> source, string id, bool permitsZero)
		{
			if (!source.TryGetValue(id, out var value2) || !value2.HasValue || value2.Value == uint.MaxValue || (!permitsZero && value2.Value == 0) || value2.Value > 500000)
			{
				return null;
			}
			return Math.Round((double)value2.Value / 1000.0, 3);
		}
	}

	private static Dictionary<string, uint?> ReadBatteryField(string className, string valueName)
	{
		Dictionary<string, uint?> dictionary = new Dictionary<string, uint?>(StringComparer.OrdinalIgnoreCase);
		try
		{
			using ManagementObjectSearcher managementObjectSearcher = new ManagementObjectSearcher("root\\wmi", "SELECT InstanceName, Active, " + valueName + " FROM " + className);
			managementObjectSearcher.Options.Timeout = TimeSpan.FromSeconds(2.0);
			using ManagementObjectCollection managementObjectCollection = managementObjectSearcher.Get();
			foreach (ManagementBaseObject item in managementObjectCollection)
			{
				using (item)
				{
					object obj = item["Active"];
					if (obj is bool && (bool)obj && item["InstanceName"] is string { Length: >0 } text)
					{
						uint? value2 = ((item[valueName] is uint value) ? new uint?(value) : null);
						if (!dictionary.TryAdd(text, value2))
						{
							dictionary[text] = null;
						}
					}
				}
			}
		}
		catch
		{
			dictionary.Clear();
		}
		return dictionary;
	}

	public void InvalidateBatteryResumeCache()
	{
		lock (_wmiCacheLock)
		{
			_batteryCachedAtUtc = DateTime.MinValue;
			_wmiBatteryGeneration++;
		}
		Interlocked.Increment(ref _batteryHealthGeneration);
	}

	public SystemControlService(PowerPeripheralOptimizer? powerOptimizer = null)
	{
		_powerOptimizer = powerOptimizer;
		_cpuName = ReadCpuNameFromRegistry();
		(_dmiManufacturer, _dmiProductName, _dmiBaseboardProduct) = ReadDmiIdentityFromRegistry();
		SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
		SampleCpuUsagePercent();
	}

	private void OnDisplaySettingsChanged(object? sender, EventArgs e)
	{
		DropDisplayCache();
	}

	private static string ResolveMachineKey()
	{
		try
		{
			string? text = Registry.GetValue("HKEY_LOCAL_MACHINE\\HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0", "ProcessorNameString", null) as string;
			return (string.IsNullOrWhiteSpace(text) ? Environment.MachineName : text.Trim()) + " | " + Environment.ProcessorCount + "T";
		}
		catch
		{
			return "unknown | " + Environment.ProcessorCount + "T";
		}
	}

	public SystemControlState GetState(bool includeHardwareRefresh = false, int targetPid = 0, bool uiVisible = true, bool osdVisible = false, bool recordPerformanceMetrics = false)
	{
		CpuTopologySnapshot current = CpuTopologyInspector.GetCurrent();
		SystemControlState systemControlState = new SystemControlState
		{
			SampleCapturedUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
			CpuName = _cpuName,
			CpuUsagePercent = SampleCpuUsagePercent(),
			GpdXboxKeyboardAvailable = HandheldToolboxService.IsGpdXboxKeyboardAvailable,
			CpuTopologyKind = current.Kind.ToString(),
			CpuTopologyBadge = current.SummaryBadge,
			CpuTopologyHint = current.StrategyHint
		};
		PopulateMemoryStats(systemControlState);
		ReadDisplaySnapshot(systemControlState, uiVisible);
		PopulatePowerStatus(systemControlState);
		HardwareDaemonStatus hardwareDaemonStatus = (systemControlState.HardwareService = _hwClient.GetStatus(includeHardwareRefresh, targetPid));
		HardwareDaemonStatus hardwareDaemonStatus2 = hardwareDaemonStatus;
		AmdTelemetrySnapshot amdTelemetrySnapshot = _telemetry.Sample();
		if (recordPerformanceMetrics)
		{
			systemControlState.ReportSensors = new GamePerformanceSensors(amdTelemetrySnapshot.ApuPowerWatts, amdTelemetrySnapshot.CpuTempDirect ? new double?(amdTelemetrySnapshot.CpuTempC) : null, amdTelemetrySnapshot.GpuTempC, null, null);
		}
		int memPctForSeed = (systemControlState.TotalRamGb > 0.0) ? Math.Clamp((int)Math.Round(systemControlState.UsedRamGb * 100.0 / systemControlState.TotalRamGb), 0, 100) : 0;
		_telemetry.RecordHistoryPoint(amdTelemetrySnapshot, systemControlState.CpuUsagePercent, 0, memPctForSeed);
		_skipThermalZoneWmi = hardwareDaemonStatus2.CpuTempC > 0 || amdTelemetrySnapshot.CpuTempDirect;
		PopulateWmiCachedInfo(systemControlState, uiVisible, osdVisible);
		PopulateAudioInfo(systemControlState, uiVisible);
		systemControlState.CpuBoostMode = ReadCpuBoostMode(systemControlState.IsAcOnline);
		systemControlState.CpuBoostKnown = _cachedCpuBoostKnown;
		systemControlState.CpuBoostState = _cachedCpuBoostState;
		systemControlState.CpuBoostLastKnownMode = _lastKnownCpuBoostMode;
		systemControlState.CpuMaxFreqMhz = ReadCpuMaxFreqMhz(systemControlState.IsAcOnline);
		systemControlState.AdlAvailable = amdTelemetrySnapshot.Available;
		systemControlState.GpuName = amdTelemetrySnapshot.AdapterLabel;
		systemControlState.ApuPowerWatts = amdTelemetrySnapshot.ApuPowerWatts;
		systemControlState.ApuPowerValid = amdTelemetrySnapshot.ApuPowerValid;
		if (!systemControlState.ApuPowerValid && hardwareDaemonStatus2.CpuPackagePowerWatts is double intelPkgW && intelPkgW > 0.0)
		{
			systemControlState.ApuPowerWatts = (int)Math.Round(intelPkgW);
			systemControlState.ApuPowerValid = true;
		}
		systemControlState.GpuUsagePercent = amdTelemetrySnapshot.GpuUsagePercent;
		systemControlState.GfxClockMhz = amdTelemetrySnapshot.GfxClockMhz;
		systemControlState.MemClockMhz = amdTelemetrySnapshot.MemClockMhz;
		systemControlState.CpuClockMhz = amdTelemetrySnapshot.CpuClockMhz > 0 ? amdTelemetrySnapshot.CpuClockMhz : ReadUniversalCpuClockMhz();
		(systemControlState.NetDownBytesPerSec, systemControlState.NetUpBytesPerSec) = _netSpeedSampler.Sample();
		systemControlState.PeripheralBatteries = _peripheralBattery.GetSnapshotAndTriggerBackgroundRefresh(out long peripheralGeneration, refresh: false);
		systemControlState.PeripheralBatteryGeneration = peripheralGeneration;
		if (!_gpuEstimatorInitialized)
		{
			lock (_gpuEstimatorInitLock)
			{
				if (!_gpuEstimatorInitialized)
				{
					_gpuPowerEstimator.Initialize(ResolveMachineKey(), (hardwareDaemonStatus2.AppliedTdpWatts > 0) ? hardwareDaemonStatus2.AppliedTdpWatts : 45);
					_gpuEstimatorInitialized = true;
				}
			}
		}
		_gpuPowerEstimator.Update(amdTelemetrySnapshot.ApuPowerWatts, amdTelemetrySnapshot.GpuUsagePercent, amdTelemetrySnapshot.GfxClockMhz, systemControlState.CpuUsagePercent, amdTelemetrySnapshot.CpuClockMhz, systemControlState.RefreshRateHz, systemControlState.ScreenWidth, systemControlState.ScreenHeight);
		systemControlState.GpuPowerEstimateWatts = Math.Round(_gpuPowerEstimator.EstimatedGpuWatts, 1);
		systemControlState.GpuPowerEstimateReady = _gpuPowerEstimator.IsCalibrated;
		systemControlState.GpuPowerEstimateFloorWatts = Math.Round(_gpuPowerEstimator.FloorWatts, 1);
		systemControlState.CpuPowerEstimateWatts = Math.Round(_gpuPowerEstimator.EstimatedCpuDynamicWatts, 1);
		systemControlState.CpuPowerEstimateReady = _gpuPowerEstimator.IsCalibrated;
		if (!amdTelemetrySnapshot.ApuPowerValid && hardwareDaemonStatus2.CpuPackagePowerWatts is double intelPkgW2 && intelPkgW2 > 0.0)
		{
			systemControlState.CpuPowerEstimateWatts = Math.Round(intelPkgW2, 1);
			systemControlState.CpuPowerEstimateReady = true;
		}
		systemControlState.GpuPowerEstimatorKCpu = Math.Round(_gpuPowerEstimator.CpuCoeffWattsPerGhz, 2);
		_gpuPowerEstimator.TraceIfDue(amdTelemetrySnapshot.ApuPowerWatts, systemControlState.GpuPowerEstimateWatts, systemControlState.CpuPowerEstimateWatts, amdTelemetrySnapshot.GpuUsagePercent, amdTelemetrySnapshot.GfxClockMhz, systemControlState.CpuUsagePercent, systemControlState.RefreshRateHz, systemControlState.ScreenWidth, systemControlState.ScreenHeight);
		systemControlState.GpuTempC = amdTelemetrySnapshot.GpuTempC;
		systemControlState.GpuSocTempC = amdTelemetrySnapshot.SocTempC;
		systemControlState.IgpuName = amdTelemetrySnapshot.AdapterLabel;
		systemControlState.IgpuTempC = amdTelemetrySnapshot.GpuTempC;
		systemControlState.IgpuSocTempC = amdTelemetrySnapshot.SocTempC;
		systemControlState.IgpuClockMhz = amdTelemetrySnapshot.GfxClockMhz;
		systemControlState.IgpuMemClockMhz = amdTelemetrySnapshot.MemClockMhz;
		systemControlState.IgpuPowerWatts = systemControlState.GpuPowerEstimateReady ? Math.Round(systemControlState.GpuPowerEstimateWatts, 1) : (amdTelemetrySnapshot.ApuPowerValid ? amdTelemetrySnapshot.ApuPowerWatts : 0.0);
		systemControlState.IgpuUsagePercent = amdTelemetrySnapshot.GpuUsagePercent;
		systemControlState.IgpuUsageValid = amdTelemetrySnapshot.IgpuUsageValid;
		systemControlState.IgpuClockValid = amdTelemetrySnapshot.IgpuClockValid;
		systemControlState.IgpuTelemetryCapturedTickMs = amdTelemetrySnapshot.IgpuTelemetryCapturedTickMs;
		int cpuTempC;
		if (hardwareDaemonStatus2.CpuTempC <= 0)
		{
			if (!amdTelemetrySnapshot.CpuTempDirect)
			{
				if (_cachedThermalZoneTempC > 0)
				{
					long num = Environment.TickCount64 - Volatile.Read(ref _thermalSampleTick);
					if (num >= 0 && num <= 12000)
					{
						cpuTempC = _cachedThermalZoneTempC;
						goto IL_03c3;
					}
				}
				cpuTempC = amdTelemetrySnapshot.SocTempC;
			}
			else
			{
				cpuTempC = amdTelemetrySnapshot.CpuTempC;
			}
		}
		else
		{
			cpuTempC = hardwareDaemonStatus2.CpuTempC;
		}
		goto IL_03c3;
		IL_03c3:
		systemControlState.CpuTempC = cpuTempC;
		systemControlState.VramUsedMb = amdTelemetrySnapshot.VramUsedMb;
		systemControlState.VramTotalMb = amdTelemetrySnapshot.VramTotalMb;
		systemControlState.SharedVramUsedMb = amdTelemetrySnapshot.SharedVramUsedMb;
		systemControlState.SharedVramTotalMb = amdTelemetrySnapshot.SharedVramTotalMb;
		bool flag = hardwareDaemonStatus2.HasFreshGameFps(Environment.TickCount64) && (targetPid == 0 || (targetPid > 4 && hardwareDaemonStatus2.FpsTargetPid == targetPid));
		systemControlState.CurrentFps = (flag ? hardwareDaemonStatus2.CurrentFps : 0);
		if (hardwareDaemonStatus2.DesktopMode || targetPid < 0)
		{
			hardwareDaemonStatus2.DesktopMode = true;
			int num2 = _desktopMeter.Read();
			systemControlState.DesktopFps = ((hardwareDaemonStatus2.DesktopFps > 0) ? hardwareDaemonStatus2.DesktopFps : num2);
		}
		systemControlState.FrameTimeMs = (flag ? hardwareDaemonStatus2.FrameTimeMs : 0.0);
		systemControlState.FpsLow1 = (flag ? hardwareDaemonStatus2.FpsLow1 : null);
		long num3 = Environment.TickCount64 - hardwareDaemonStatus2.FrameGenHostObservedAtMs;
		hardwareDaemonStatus2.FrameGenHostSampleAgeMs = (int)((num3 >= 0 && num3 <= 1500) ? num3 : (-1));
		systemControlState.FrameGenHostActive = hardwareDaemonStatus2.FrameGenHostActive && num3 >= 0 && num3 <= 1500;
		systemControlState.FrameGenHostFps = (systemControlState.FrameGenHostActive ? hardwareDaemonStatus2.FrameGenHostFps : 0);
		if (uiVisible || osdVisible || recordPerformanceMetrics)
		{
			systemControlState.DiskTempC = SampleDiskTemperatureC();
			(int[] ApuWatts, int[] GpuUsage, int[] CpuUsage, int[] TempC) historyArrays = _telemetry.GetHistoryArrays();
			int[] item = historyArrays.ApuWatts;
			int[] item2 = historyArrays.GpuUsage;
			int[] item3 = historyArrays.CpuUsage;
			int[] item4 = historyArrays.TempC;
			systemControlState.ApuWattsHistory = item;
			systemControlState.GpuUsageHistory = item2;
			systemControlState.CpuUsageHistory = item3;
			systemControlState.TempHistory = item4;
			if (targetPid != 0)
			{
				systemControlState.FpsHistory = _gameFrameSeries.Observe(targetPid, hardwareDaemonStatus2.FpsPid, hardwareDaemonStatus2.GameFpsSource, hardwareDaemonStatus2.GameFpsStream, hardwareDaemonStatus2.GameFpsSampleStamp, systemControlState.CurrentFps);
			}
			(int[] CpuTempC, int[] GpuTempC) splitTempHistory = _telemetry.GetSplitTempHistory();
			int[] item5 = splitTempHistory.CpuTempC;
			int[] item6 = splitTempHistory.GpuTempC;
			systemControlState.CpuTempHistory = item5;
			systemControlState.GpuTempHistory = item6;
		}
		else
		{
			systemControlState.DiskTempC = _cachedDiskTempC;
		}
		ApplyGpuSourceOverride(systemControlState, recordPerformanceMetrics);
		PopulatePowerFlowEstimates(systemControlState);
		ScreenOutputMeter.HardwareFlip[]? array = null;
		DisplayFlipMonitorStatus[] displayFlips = hardwareDaemonStatus2.DisplayFlips;
		if (displayFlips != null && displayFlips.Length != 0)
		{
			array = new ScreenOutputMeter.HardwareFlip[displayFlips.Length];
			for (int i = 0; i < displayFlips.Length; i++)
			{
				DisplayFlipMonitorStatus displayFlipMonitorStatus = displayFlips[i];
				array[i] = new ScreenOutputMeter.HardwareFlip(displayFlipMonitorStatus.Adapter, displayFlipMonitorStatus.VidPnSourceId, displayFlipMonitorStatus.Fps, displayFlipMonitorStatus.Width, displayFlipMonitorStatus.Height, displayFlipMonitorStatus.AgeMs, displayFlipMonitorStatus.ActiveLayers, displayFlipMonitorStatus.SelectedLayer);
			}
		}
		ScreenOutputMeter.Reading reading = ((uiVisible || osdVisible) ? _screenOutput.Read(array, hardwareDaemonStatus2.HudReceivedAtMs) : default(ScreenOutputMeter.Reading));
		systemControlState.ScreenOutputSource = ((uiVisible || osdVisible) ? _screenOutput.LastProbeReason : string.Empty);
		systemControlState.ScreenOutputSequence = reading.Sequence;
		if (reading.Fps > 0)
		{
			long num4 = Environment.TickCount64 - reading.ObservedAtMs;
			if (num4 >= 0 && num4 <= 1500)
			{
				systemControlState.ScreenOutputHistory = reading.Trail ?? Array.Empty<int>();
				systemControlState.ScreenOutputFps = reading.Fps;
				systemControlState.ScreenOutputGeneration = reading.Generation;
				systemControlState.ScreenOutputObservedUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - (Environment.TickCount64 - reading.ObservedAtMs);
				systemControlState.ScreenOutputExpiresMs = reading.ObservedAtMs + 1500;
			}
		}
		if (uiVisible || osdVisible)
		{
			ApplyScreenOutputGameFallback(systemControlState, hardwareDaemonStatus2, systemControlState.ScreenOutputSource, Environment.TickCount64);
		}
		return systemControlState;
	}

	internal static void ApplyScreenOutputGameFallback(SystemControlState state, HardwareDaemonStatus hw, string probeReason, long nowTick)
	{
		if (probeReason != null && probeReason.StartsWith("dxgkrnl-mmio-flip", StringComparison.Ordinal) && state.ScreenOutputFps > 0 && state.ScreenOutputExpiresMs >= nowTick)
		{
			return;
		}
		if (state.FrameGenHostActive && state.FrameGenHostFps > 0)
		{
			state.ScreenOutputFps = state.FrameGenHostFps;
			state.ScreenOutputSource = "framegen-host-fallback";
			state.ScreenOutputExpiresMs = nowTick + 1500;
			state.ScreenOutputObservedUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
			return;
		}
		int etwFps = 0;
		long etwExpires = 0L;
		string etwSrc = string.Empty;
		if (state.CurrentFps > 0)
		{
			etwFps = state.CurrentFps;
			etwExpires = nowTick + 1500;
			etwSrc = "etw-game-fallback";
		}
		else
		{
			long hudExpiry = hw.HudDisplayExpiry(nowTick);
			if (hudExpiry >= nowTick && hw.HudFps > 0)
			{
				etwFps = hw.HudFps;
				etwExpires = hudExpiry;
				etwSrc = "global-etw-fallback";
			}
		}
		if (etwFps > 0)
		{
			bool dwmMissing = state.ScreenOutputFps <= 0 || state.ScreenOutputExpiresMs < nowTick;
			bool gameInForeground = !hw.DesktopMode;
			bool dwmBypassed = state.ScreenOutputFps <= 3 || etwFps > state.ScreenOutputFps * 2;
			if (dwmMissing || gameInForeground || dwmBypassed)
			{
				state.ScreenOutputFps = etwFps;
				state.ScreenOutputSource = etwSrc;
				state.ScreenOutputExpiresMs = Math.Max(nowTick + 1000, etwExpires);
				state.ScreenOutputObservedUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
				if ((state.ScreenOutputHistory == null || state.ScreenOutputHistory.Length == 0) && state.FpsHistory != null && state.FpsHistory.Length > 0)
				{
					state.ScreenOutputHistory = state.FpsHistory;
				}
			}
		}
	}

	private double? SampleDiskTemperatureC()
	{
		DateTime utcNow = DateTime.UtcNow;
		if (utcNow - _lastDiskTempAttemptUtc < DiskTemperatureSampleInterval)
		{
			return _cachedDiskTempC;
		}
		_lastDiskTempAttemptUtc = utcNow;
		_cachedDiskTempC = _diskTempReader.GetTemperatureC();
		return _cachedDiskTempC;
	}

	private void ApplyGpuSourceOverride(SystemControlState snapshot, bool reportSampling)
	{
		string text = (GpuSourceMode ?? "auto").Trim().ToLowerInvariant();
		string activeGpuSource = ActiveGpuSource;
		string activeGpuName = ActiveGpuName;
		snapshot.GpuSourceActive = "igpu";
		snapshot.GpuPowerMeasured = false;
		snapshot.GpuPowerMeasuredWatts = 0.0;
		snapshot.GpuUsageValid = snapshot.AdlAvailable;
		snapshot.GpuTempValid = snapshot.GpuTempC > 0;
		snapshot.GfxClockValid = snapshot.GfxClockMhz > 0;
		snapshot.MemClockValid = snapshot.MemClockMhz > 0;
		snapshot.VramValid = snapshot.VramTotalMb > 0;
		ActiveGpuSource = "igpu";
		ActiveGpuName = snapshot.GpuName;
		bool freshlyObserved = false;
		NvidiaGpuSensors? nvidiaGpuSensors;
		lock (_nvSampleGate)
		{
			RefreshNvidiaRevisionLocked();
			nvidiaGpuSensors = text == "igpu" || NvidiaGpu == null ? null : GetNvidiaSensorsCached(out freshlyObserved);
			// The old primary compatibility fields must never relabel indefinitely cached values as live.
			if (NvidiaSampleFreshLocked() && _cachedNvSensors is { } dual)
			{
				snapshot.DgpuName = dual.Name;
				snapshot.DgpuTelemetryCapturedTickMs = _nvCapturedTickMs;
				snapshot.DgpuTempValid = dual.TempValid && dual.TempC >= 0 && dual.TempC <= 150;
				snapshot.DgpuPowerValid = dual.PowerValid && double.IsFinite(dual.PowerW) && dual.PowerW >= 0;
				snapshot.DgpuClockValid = dual.CoreValid && dual.CoreClockMhz >= 0;
				snapshot.DgpuMemClockValid = dual.MemClockValid && dual.MemClockMhz >= 0;
				snapshot.DgpuUsageValid = dual.UsageValid && dual.GpuUsagePercent is >= 0 and <= 100;
				if (snapshot.DgpuTempValid) snapshot.DgpuTempC = dual.TempC;
				if (snapshot.DgpuPowerValid) snapshot.DgpuPowerWatts = Math.Round(dual.PowerW, 1);
				if (snapshot.DgpuClockValid) snapshot.DgpuClockMhz = dual.CoreClockMhz;
				if (snapshot.DgpuMemClockValid) snapshot.DgpuMemClockMhz = dual.MemClockMhz;
				if (snapshot.DgpuUsageValid) snapshot.DgpuUsagePercent = dual.GpuUsagePercent;
				snapshot.DgpuIsInternal = DetectInternalNvidiaDgpuCached();
				if (snapshot.DgpuIsInternal && snapshot.DgpuPowerValid && snapshot.DgpuPowerWatts > 0.0)
				{
					PopulatePowerFlowEstimates(snapshot);
				}
			}
		}
		if (nvidiaGpuSensors != null)
		{
			snapshot.GpuSourceActive = "egpu";
			ActiveGpuSource = "egpu";
			if (!string.IsNullOrWhiteSpace(nvidiaGpuSensors.Name))
			{
				_lastKnownEgpuName = nvidiaGpuSensors.Name;
				snapshot.GpuName = nvidiaGpuSensors.Name;
			}
			else if (!string.IsNullOrWhiteSpace(_lastKnownEgpuName))
			{
				snapshot.GpuName = _lastKnownEgpuName;
			}
			ActiveGpuName = snapshot.GpuName;
			snapshot.AdlAvailable = true;
			snapshot.GpuUsageValid = nvidiaGpuSensors.UsageValid;
			snapshot.GpuUsagePercent = (nvidiaGpuSensors.UsageValid ? Math.Clamp(nvidiaGpuSensors.GpuUsagePercent, 0, 100) : 0);
			snapshot.GfxClockValid = nvidiaGpuSensors.CoreValid && nvidiaGpuSensors.CoreClockMhz > 0;
			snapshot.GfxClockMhz = (snapshot.GfxClockValid ? nvidiaGpuSensors.CoreClockMhz : 0);
			snapshot.MemClockValid = nvidiaGpuSensors.MemClockValid && nvidiaGpuSensors.MemClockMhz > 0;
			snapshot.MemClockMhz = (snapshot.MemClockValid ? nvidiaGpuSensors.MemClockMhz : 0);
			snapshot.GpuTempValid = nvidiaGpuSensors.TempValid && nvidiaGpuSensors.TempC > 0;
			snapshot.GpuTempC = (snapshot.GpuTempValid ? nvidiaGpuSensors.TempC : 0);
			snapshot.VramValid = nvidiaGpuSensors.MemoryValid && nvidiaGpuSensors.MemTotalMb > 0;
			snapshot.VramUsedMb = (snapshot.VramValid ? nvidiaGpuSensors.MemUsedMb : 0);
			snapshot.VramTotalMb = (snapshot.VramValid ? nvidiaGpuSensors.MemTotalMb : 0);
			snapshot.GpuPowerMeasured = nvidiaGpuSensors.PowerValid && nvidiaGpuSensors.PowerW > 0.0;
			snapshot.GpuPowerMeasuredWatts = (snapshot.GpuPowerMeasured ? nvidiaGpuSensors.PowerW : 0.0);
			if (reportSampling && freshlyObserved)
			{
				snapshot.ReportSensors = snapshot.ReportSensors with
				{
					NvidiaGpuTempC = (snapshot.GpuTempValid ? new double?(nvidiaGpuSensors.TempC) : null),
					NvidiaGpuWatts = (snapshot.GpuPowerMeasured ? new double?(nvidiaGpuSensors.PowerW) : null)
				};
			}
			PushEgpuHistory(snapshot.GpuUsageValid ? new int?(snapshot.GpuUsagePercent) : null, snapshot.GpuTempValid ? new int?(snapshot.GpuTempC) : null);
			snapshot.GpuUsageHistory = _egpuUsageHistory.ToArray();
			snapshot.GpuTempHistory = _egpuTempHistory.ToArray();
		}
		else if (text == "egpu")
		{
			snapshot.GpuSourceActive = "egpu";
			ActiveGpuSource = "egpu";
			snapshot.GpuName = ((!string.IsNullOrWhiteSpace(_lastKnownEgpuName)) ? _lastKnownEgpuName : "独显（等待读数）");
			ActiveGpuName = snapshot.GpuName;
			snapshot.GpuUsagePercent = 0;
			snapshot.GfxClockMhz = 0;
			snapshot.MemClockMhz = 0;
			snapshot.GpuTempC = 0;
			snapshot.VramUsedMb = 0;
			snapshot.VramTotalMb = 0;
			snapshot.GpuUsageValid = false;
			snapshot.GpuTempValid = false;
			snapshot.GfxClockValid = false;
			snapshot.MemClockValid = false;
			snapshot.VramValid = false;
			snapshot.GpuUsageHistory = _egpuUsageHistory.ToArray();
			snapshot.GpuTempHistory = _egpuTempHistory.ToArray();
		}
		if (!string.Equals(activeGpuSource, ActiveGpuSource, StringComparison.Ordinal) || !string.Equals(activeGpuName, ActiveGpuName, StringComparison.Ordinal))
		{
			OsdEventLog.Write("gpu source " + activeGpuSource + "->" + ActiveGpuSource + " mode=" + text + " name=" + ActiveGpuName);
			this.GpuSourceChanged?.Invoke();
		}
	}

	// Same single cache and sampling cadence for OSD and on-demand TaskMgr. No extra background poller.
	private void ClearNvidiaSamplesLocked()
	{
		_cachedNvSensors = null;
		_cachedNvSensorSet = Array.Empty<NvidiaGpuSensors>();
		_nvCapturedTickMs = 0;
	}

	private void RefreshNvidiaRevisionLocked()
	{
		long revision = NvidiaDriverControl.Revision;
		if (revision == _nvRevision) return;
		_nvRevision = revision;
		_nvNextSample = 0;
		_nvMisses = 0;
		ClearNvidiaSamplesLocked();
		_nvLuidAddresses.Clear();
		_nvTaskMgrTopology = Array.Empty<ulong>();
		NvidiaGpu?.ResetNvml();
	}

	private bool NvidiaSampleFreshLocked() => !NvidiaDriverControl.Settling &&
		DgpuTelemetryContract.IsFresh(_nvCapturedTickMs, Environment.TickCount64, _nvRevision, NvidiaDriverControl.Revision);

	private NvidiaGpuSensors? GetNvidiaSensorsCached(out bool freshlyObserved)
	{
		lock (_nvSampleGate)
		{
			freshlyObserved = false;
			RefreshNvidiaRevisionLocked();
			long tickCount = Environment.TickCount64;
			long revision = _nvRevision;
			if (!NvidiaDriverControl.CanSample(tickCount, _nvNextSample, NvidiaDriverControl.Settling))
				return NvidiaSampleFreshLocked() ? _cachedNvSensors : null;
			try
			{
				// Request identity from the existing sensor read, not another sampling interval.
				_cachedNvSensorSet = NvidiaGpu?.ReadSensors(identifyAdapters: true) ?? new List<NvidiaGpuSensors>();
				_cachedNvSensors = _cachedNvSensorSet.FirstOrDefault(x => x.Ok);
				_nvCapturedTickMs = _cachedNvSensors != null ? tickCount : 0;
			}
			catch (Exception ex)
			{
				ClearNvidiaSamplesLocked();
				if (_nvMisses == 0) OsdEventLog.Write("nv sensor error " + ex.GetType().Name);
			}
			if (revision != NvidiaDriverControl.Revision)
			{
				ClearNvidiaSamplesLocked();
				return null;
			}
			freshlyObserved = _cachedNvSensors != null && NvidiaSampleFreshLocked();
			if (freshlyObserved)
			{
				_nvMisses = 0;
				_nvNextSample = tickCount + 400;
			}
			else
			{
				ClearNvidiaSamplesLocked();
				int delay = NvidiaDriverControl.RetryDelay(++_nvMisses);
				if (NvidiaDriverControl.IsReadyNow()) delay = Math.Min(3000, delay);
				_nvNextSample = Environment.TickCount64 + delay;
			}
			return _cachedNvSensors;
		}
	}

	internal DgpuTelemetryReading? ReadTaskMgrDgpuTelemetry(ulong luid, IReadOnlyList<ulong> nvidiaLuids)
	{
		if (luid == 0 || NvidiaGpu == null || NvidiaDriverControl.Settling || nvidiaLuids.Count == 0 || nvidiaLuids.Count > 64) return null;
		ulong[] topology = nvidiaLuids.OrderBy(x => x).ToArray();
		if (topology[0] == 0 || topology.Distinct().Count() != topology.Length || !topology.Contains(luid)) return null;
		lock (_nvSampleGate)
		{
			RefreshNvidiaRevisionLocked();
			if (!_nvTaskMgrTopology.SequenceEqual(topology))
			{
				_nvTaskMgrTopology = topology;
				_nvLuidAddresses.Clear();
				// A newly observed DXGI topology never borrows an old sensor set. Keep the normal read deadline.
				ClearNvidiaSamplesLocked();
			}
			// TaskMgr demands a sample only for actual NVIDIA DXGI adapters; if OSD already sampled this
			// topology, reuse that cache. An open TaskMgr can still sample while OSD displays the iGPU.
			GetNvidiaSensorsCached(out _);
			if (!NvidiaSampleFreshLocked() || _cachedNvSensorSet.Count != topology.Length || !DgpuTelemetryContract.HasCompleteIdentity(_cachedNvSensorSet)) return null;
			long revision = _nvRevision;
			var addresses = new Dictionary<ulong,DgpuPciAddress>();
			foreach (ulong key in topology)
			{
				long now = Environment.TickCount64;
				if (!_nvLuidAddresses.TryGetValue(key, out var cached) || (!cached.Address.HasValue && now >= cached.RetryAfter))
				{
					var address = DgpuPciAdapterResolver.TryRead(key);
					if (revision != NvidiaDriverControl.Revision || NvidiaDriverControl.Settling) return null;
					cached = (address, now + 5000);
					_nvLuidAddresses[key] = cached;
				}
				if (!cached.Address.HasValue) return null;
				addresses.Add(key, cached.Address.Value);
			}
			if (!NvidiaSampleFreshLocked() || !DgpuTelemetryContract.MatchesTopology(_cachedNvSensorSet, addresses)) return null;
			return DgpuTelemetryContract.Select(_cachedNvSensorSet, luid, addresses[luid],
				_nvCapturedTickMs, Environment.TickCount64, revision, NvidiaDriverControl.Revision);
		}
	}

	private void PushEgpuHistory(int? utilization, int? tempC)
	{
		if (utilization.HasValue)
		{
			_egpuUsageHistory.Add(utilization.Value);
			if (_egpuUsageHistory.Count > 60)
			{
				_egpuUsageHistory.RemoveAt(0);
			}
		}
		if (tempC.HasValue && tempC.Value > 0)
		{
			_egpuTempHistory.Add(tempC.Value);
			if (_egpuTempHistory.Count > 60)
			{
				_egpuTempHistory.RemoveAt(0);
			}
		}
	}

	internal static int? TryGetMonitorRefreshRateHz(nint hwnd)
	{
		if (hwnd == 0)
		{
			return null;
		}
		try
		{
			Screen screen = Screen.FromHandle(hwnd);
			if (string.IsNullOrWhiteSpace(screen.DeviceName))
			{
				return null;
			}
			DEVMODEA lpDevMode = NewDevMode();
			if (!NativeEnumDisplaySettings(screen.DeviceName, -1, ref lpDevMode))
			{
				return null;
			}
			int frequency = (int)lpDevMode.Frequency;
			if (frequency >= 24 && frequency <= 360)
			{
				return frequency;
			}
		}
		catch
		{
		}
		return null;
	}

	public void Dispose()
	{
		SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
		_telemetry.Dispose();
	}

	public (int[] CpuUsage, int[] MemPercent, int[] IgpuUsage, int[] EgpuUsage, int[] Fps) GetTaskMgrSeedHistory()
	{
		var seed = _telemetry.GetSeedHistoryArrays();
		return (seed.CpuUsage, seed.MemPercent, seed.IgpuUsage, _egpuUsageHistory.ToArray(), seed.Fps);
	}

	private int SampleCpuUsagePercent()
	{
		lock (_cpuLock)
		{
			var (totalPct, _) = MaxTool.TaskMgr.Core.Services.SharedCpuPerfSampler.Shared.Sample();
			_lastCpuPercent = Math.Clamp((int)Math.Round(totalPct), 0, 100);
			return _lastCpuPercent;
		}
	}

	private static void PopulateMemoryStats(SystemControlState snapshot)
	{
		MEMORYSTATUSEX mEMORYSTATUSEX = default(MEMORYSTATUSEX);
		mEMORYSTATUSEX.dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>();
		MEMORYSTATUSEX lpBuffer = mEMORYSTATUSEX;
		if (GlobalMemoryStatusEx(ref lpBuffer))
		{
			double num = (double)lpBuffer.ullTotalPhys / 1073741824.0;
			double num2 = (double)lpBuffer.ullAvailPhys / 1073741824.0;
			snapshot.TotalRamGb = Math.Round(num, 1);
			snapshot.UsedRamGb = Math.Round(Math.Max(0.0, num - num2), 1);
		}
	}

	private void PopulatePowerStatus(SystemControlState snapshot)
	{
		if (!GetSystemPowerStatus(out var lpSystemPowerStatus))
		{
			return;
		}
		snapshot.BatteryAcLineKnown = lpSystemPowerStatus.ACLineStatus <= 1;
		snapshot.IsAcOnline = lpSystemPowerStatus.ACLineStatus == 1;
		snapshot.HasBattery = WindowsOptimizePower.RecognizeBattery(lpSystemPowerStatus.BatteryFlag, lpSystemPowerStatus.BatteryLifePercent);
		snapshot.BatteryPresenceKnown = snapshot.HasBattery || lpSystemPowerStatus.BatteryFlag == 128;
		snapshot.BatteryPercentKnown = snapshot.HasBattery && lpSystemPowerStatus.BatteryLifePercent <= 100;
		snapshot.BatteryPercent = (snapshot.BatteryPercentKnown ? lpSystemPowerStatus.BatteryLifePercent : 0);
		snapshot.IsCharging = snapshot.HasBattery && (lpSystemPowerStatus.BatteryFlag & 8) != 0;
		int driverEtaSeconds;
		if (!snapshot.IsAcOnline)
		{
			int batteryLifeTime = lpSystemPowerStatus.BatteryLifeTime;
			if (batteryLifeTime > 0 && batteryLifeTime <= 86400)
			{
				driverEtaSeconds = lpSystemPowerStatus.BatteryLifeTime;
				goto IL_00da;
			}
		}
		driverEtaSeconds = 0;
		goto IL_00da;
		IL_00da:
		_driverEtaSeconds = driverEtaSeconds;
	}

	private void PopulateWmiCachedInfo(SystemControlState snapshot, bool uiVisible, bool osdVisible)
	{
		lock (_wmiCacheLock)
		{
			// Power-flow policies need fresh battery telemetry even when the UI is hidden.
			if (snapshot.HasBattery || uiVisible || osdVisible || _batteryCachedAtUtc == DateTime.MinValue)
			{
				TimeSpan timeSpan = (uiVisible ? TimeSpan.FromSeconds(2.5) : (snapshot.IsAcOnline ? TimeSpan.FromSeconds(15.0) : TimeSpan.FromSeconds(6.0)));
				if (DateTime.UtcNow - _batteryCachedAtUtc > timeSpan)
				{
					if (Interlocked.CompareExchange(ref _batteryWmiInFlight, 1, 0) == 0)
					{
						long generation = _wmiBatteryGeneration;
						_ = System.Threading.Tasks.Task.Run(() =>
						{
							try { RefreshBatteryWmiFastLocked(generation); }
							finally { Interlocked.Exchange(ref _batteryWmiInFlight, 0); }
						});
					}
				}
			}
			if ((uiVisible || _wmiCachedAtUtc == DateTime.MinValue) && DateTime.UtcNow - _wmiCachedAtUtc > TimeSpan.FromSeconds(10.0))
			{
				if (Interlocked.CompareExchange(ref _slowWmiInFlight, 1, 0) == 0)
				{
					long generation = _wmiBrightnessGeneration;
					_ = System.Threading.Tasks.Task.Run(() =>
					{
						try { RefreshWmiCacheLocked(generation); }
						finally { Interlocked.Exchange(ref _slowWmiInFlight, 0); }
					});
				}
			}
			bool batteryFresh = _batteryCachedAtUtc != DateTime.MinValue &&
				(DateTime.UtcNow - _batteryCachedAtUtc).TotalSeconds <= (uiVisible ? 10 : 30);
			bool brightnessFresh = _wmiCachedAtUtc != DateTime.MinValue && (DateTime.UtcNow - _wmiCachedAtUtc).TotalSeconds <= 30;
			snapshot.BrightnessSupported = brightnessFresh && _cachedBrightnessSupported;
			snapshot.BrightnessPercent = _cachedBrightnessPercent;
			if (snapshot.HasBattery && batteryFresh && _cachedHasBatteryWmi)
			{
				if (_cachedIsDischarging)
				{
					snapshot.IsBatteryDischarging = true;
					snapshot.IsCharging = false;
				}
				else if (_cachedIsCharging)
				{
					snapshot.IsBatteryDischarging = false;
					snapshot.IsCharging = true;
				}
				else
				{
					snapshot.IsBatteryDischarging = !snapshot.IsAcOnline && _cachedBatteryWatts.GetValueOrDefault() > 0.35;
				}
			}
			snapshot.BatteryPowerWatts = (snapshot.HasBattery && batteryFresh ? _cachedBatteryWatts : null);
			snapshot.BatteryRemainingWh = (snapshot.HasBattery && batteryFresh ? _cachedRemainingWh : 0.0);
			snapshot.BatteryObservationUtc = ((snapshot.HasBattery && batteryFresh && _cachedHasBatteryWmi) ? _batteryCachedAtUtc : DateTime.MinValue);
			snapshot.BatteryFullWh = (snapshot.HasBattery ? _cachedFullWh : 0.0);
			snapshot.VoltageVolts = (snapshot.HasBattery && batteryFresh ? _cachedVoltageVolts : 0.0);
		}
	}

	private void PopulatePowerFlowEstimates(SystemControlState snapshot)
	{
		lock (_wmiCacheLock)
		{
			double internalDgpuWatts = (snapshot.DgpuIsInternal && snapshot.DgpuPowerValid && snapshot.DgpuPowerWatts > 0.0) ? snapshot.DgpuPowerWatts : 0.0;
			PowerRuntimeResult powerRuntimeResult = PowerRuntimeEstimator.Compute(snapshot.IsAcOnline, snapshot.HasBattery, snapshot.IsCharging, snapshot.BatteryPercent, snapshot.BatteryPowerWatts, snapshot.BatteryRemainingWh, snapshot.ApuPowerWatts, snapshot.BrightnessPercent, snapshot.HardwareService.FanRpm, _emaSystemDrawWatts, snapshot.IsBatteryDischarging, _slowApuWatts, internalDgpuWatts);
			_emaSystemDrawWatts = powerRuntimeResult.NextEmaSystemDrawWatts;
			_slowApuWatts = powerRuntimeResult.NextSlowApuWatts;
			snapshot.SystemDrawWatts = powerRuntimeResult.SystemDrawWatts;
			snapshot.EstimatedChargerWatts = powerRuntimeResult.ChargerInputWatts;
			snapshot.BatteryDischargeWatts = powerRuntimeResult.BatteryDischargeWatts;
			snapshot.EstimatedStandbyMinutes = powerRuntimeResult.EstimatedStandbyMinutes;
			snapshot.IsBypassPower = powerRuntimeResult.IsBypassPower;
			snapshot.PowerRuntimeMode = powerRuntimeResult.RuntimeMode;
			BatteryEtaEstimator batteryEta = _batteryEta;
			BatteryEtaInputs input = new BatteryEtaInputs(snapshot.HasBattery, snapshot.IsAcOnline, snapshot.IsCharging, snapshot.IsBatteryDischarging, snapshot.PowerRuntimeMode, snapshot.BatteryPercent, snapshot.BatteryRemainingWh, snapshot.BatteryFullWh, snapshot.BatteryDischargeWatts, snapshot.SystemDrawWatts, _driverEtaSeconds);
			snapshot.EstimatedStandbyMinutes = batteryEta.Update(in input, DateTime.UtcNow).Minutes;
			string runtimeMode = powerRuntimeResult.RuntimeMode;
			if (runtimeMode == "battery" || runtimeMode == "ac_discharging")
			{
				int? estimatedStandbyMinutes = snapshot.EstimatedStandbyMinutes;
				if (estimatedStandbyMinutes.HasValue && estimatedStandbyMinutes.GetValueOrDefault() > 0)
				{
					snapshot.BatteryEtaMinutes = estimatedStandbyMinutes.Value;
				}
			}
			if (powerRuntimeResult.RuntimeMode == "charging" && powerRuntimeResult.ChargeWatts > 1.5 && snapshot.BatteryFullWh > snapshot.BatteryRemainingWh)
			{
				snapshot.ChargeEtaMinutes = Math.Clamp((int)Math.Round((snapshot.BatteryFullWh - snapshot.BatteryRemainingWh) / powerRuntimeResult.ChargeWatts * 60.0), 1, 600);
			}
		}
	}

	public void RecomputePowerFlow(SystemControlState snapshot)
	{
		PopulatePowerFlowEstimates(snapshot);
	}

	private void RefreshBatteryWmiFastLocked(long generation)
	{
		bool hasBattery = false;
		bool charging = false;
		bool discharging = false;
		double? watts = null;
		double remaining = 0.0;
		double voltage = 0.0;
		try
		{
			using ManagementObjectSearcher managementObjectSearcher = new ManagementObjectSearcher("root\\wmi", "SELECT Active, Discharging, Charging, DischargeRate, ChargeRate, RemainingCapacity, Voltage FROM BatteryStatus");
			using ManagementObjectCollection managementObjectCollection = managementObjectSearcher.Get();
			bool flag = true;
			double num = 0.0;
			foreach (ManagementBaseObject item in managementObjectCollection)
			{
				using (item)
				{
					object obj = item["Active"];
					if (obj is bool && (bool)obj)
					{
						hasBattery = true;
						obj = item["Charging"];
						bool flag2 = obj is bool && (bool)obj;
						obj = item["Discharging"];
						bool flag3 = obj is bool && (bool)obj;
						uint num2 = ((item["ChargeRate"] != null) ? Convert.ToUInt32(item["ChargeRate"]) : 0u);
						uint num3 = ((item["DischargeRate"] != null) ? Convert.ToUInt32(item["DischargeRate"]) : 0u);
						double? num4 = BatteryHealthPolicy.CapacityWh(item["RemainingCapacity"], zeroAllowed: true);
						uint num5 = ((item["Voltage"] != null) ? Convert.ToUInt32(item["Voltage"]) : 0u);
						if (num4.HasValue)
						{
							double valueOrDefault = num4.GetValueOrDefault();
							num += valueOrDefault;
						}
						else
						{
							flag = false;
						}
						if (num5 > 3000 && num5 < 35000)
						{
							voltage = Math.Round((double)num5 / 1000.0, 2);
						}
						if (flag3 && num3 != 0 && num3 < 250000)
						{
							discharging = true;
							charging = false;
							watts = Math.Round((double)num3 / 1000.0, 1);
						}
						else if (flag2 && num2 != 0 && num2 < 250000)
						{
							charging = true;
							discharging = false;
							watts = Math.Round((double)num2 / 1000.0, 1);
						}
						else if (num2 == 0 && num3 == 0)
						{
							charging = false;
							discharging = false;
							watts = 0.0;
						}
						else if (flag2)
						{
							charging = true;
						}
						else if (flag3)
						{
							discharging = true;
						}
					}
				}
			}
			remaining = (flag ? Math.Round(num, 1) : 0.0);
		}
		catch
		{
			hasBattery = false; charging = false; discharging = false; watts = null; remaining = 0; voltage = 0;
		}
		lock (_wmiCacheLock)
		{
			if (generation != _wmiBatteryGeneration) return;
			_cachedHasBatteryWmi = hasBattery;
			_cachedIsCharging = charging;
			_cachedIsDischarging = discharging;
			_cachedBatteryWatts = watts;
			_cachedRemainingWh = remaining;
			_cachedVoltageVolts = voltage;
			_batteryCachedAtUtc = DateTime.UtcNow;
		}
	}

	private void RefreshWmiCacheLocked(long generation)
	{
		bool brightnessSupported = false;
		int brightnessPercent;
		double fullWh;
		DateTime fullAt;
		int thermalTemp = 0;
		long thermalTick = -1;
		lock (_wmiCacheLock)
		{
			brightnessPercent = _cachedBrightnessPercent;
			fullWh = _cachedFullWh;
			fullAt = _fullCapCachedAtUtc;
		}
		try
		{
			HashSet<string> internalInstances = GetInternalMonitorInstances();
			using ManagementObjectSearcher managementObjectSearcher = new ManagementObjectSearcher("root\\wmi", "SELECT Active,InstanceName,CurrentBrightness FROM WmiMonitorBrightness");
			using ManagementObjectCollection managementObjectCollection = managementObjectSearcher.Get();
			foreach (ManagementBaseObject item in managementObjectCollection)
			{
				using (item)
				{
					object activeObj = item["Active"];
					if (activeObj is bool activeFlag && !activeFlag)
					{
						continue;
					}
					string instName = item["InstanceName"] as string ?? string.Empty;
					if (internalInstances.Count > 0 && !internalInstances.Contains(instName))
					{
						continue;
					}
					object obj = item["CurrentBrightness"];
					if (obj != null)
					{
						brightnessSupported = true;
						brightnessPercent = Math.Clamp(Convert.ToInt32(obj), 0, 100);
						break;
					}
				}
			}
		}
		catch
		{
			brightnessSupported = false;
		}
		if (DateTime.UtcNow - fullAt > TimeSpan.FromSeconds(30.0))
		{
			try
			{
				using ManagementObjectSearcher managementObjectSearcher2 = new ManagementObjectSearcher("root\\wmi", "SELECT Active, FullChargedCapacity FROM BatteryFullChargedCapacity");
				using ManagementObjectCollection managementObjectCollection2 = managementObjectSearcher2.Get();
				double num = 0.0;
				bool flag = true;
				foreach (ManagementBaseObject item2 in managementObjectCollection2)
				{
					using (item2)
					{
						object obj3 = item2["Active"];
						if (obj3 is bool && (bool)obj3)
						{
							double? num2 = BatteryHealthPolicy.CapacityWh(item2["FullChargedCapacity"], zeroAllowed: false);
							if (num2.HasValue)
							{
								double valueOrDefault = num2.GetValueOrDefault();
								num += valueOrDefault;
							}
							else
							{
								flag = false;
							}
						}
					}
				}
				fullWh = (flag ? Math.Round(num, 1) : 0.0);
				fullAt = DateTime.UtcNow;
			}
			catch
			{
				fullWh = 0.0;
				fullAt = DateTime.UtcNow;
			}
		}
		if (!_skipThermalZoneWmi)
		{
			try
			{
				using ManagementObjectSearcher managementObjectSearcher3 = new ManagementObjectSearcher("root\\CIMV2", "SELECT HighPrecisionTemperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation");
				int num3 = 0;
				using ManagementObjectCollection managementObjectCollection3 = managementObjectSearcher3.Get();
				foreach (ManagementBaseObject item3 in managementObjectCollection3)
				{
					using (item3)
					{
						if (item3["HighPrecisionTemperature"] == null)
						{
							continue;
						}
						uint num4 = Convert.ToUInt32(item3["HighPrecisionTemperature"]);
						if (num4 >= 2880 && num4 <= 3950)
						{
							int num5 = (int)Math.Round((double)num4 / 10.0 - 273.15);
							if (num5 > num3)
							{
								num3 = num5;
							}
						}
					}
				}
				thermalTemp = num3;
				thermalTick = (num3 > 0) ? Environment.TickCount64 : -1;
			}
			catch
			{
				thermalTemp = 0;
				thermalTick = -1;
			}
		}
		lock (_wmiCacheLock)
		{
			if (generation != _wmiBrightnessGeneration) return;
			_cachedBrightnessSupported = brightnessSupported;
			_cachedBrightnessPercent = brightnessPercent;
			_cachedFullWh = fullWh;
			_fullCapCachedAtUtc = fullAt;
			_cachedThermalZoneTempC = thermalTemp;
			Volatile.Write(ref _thermalSampleTick, thermalTick);
			_wmiCachedAtUtc = DateTime.UtcNow;
		}
	}

	private void PopulateAudioInfo(SystemControlState snapshot, bool uiVisible)
	{
		lock (_audioLock)
		{
			if ((!uiVisible && _lastAudioQueryUtc != DateTime.MinValue) || DateTime.UtcNow - _lastAudioQueryUtc < TimeSpan.FromSeconds(4.0))
			{
				snapshot.VolumePercent = _cachedVolPct;
				snapshot.IsMuted = _cachedIsMuted;
				return;
			}
		}
		try
		{
			var (num, flag) = WithAudioEndpoint(delegate(IAudioEndpointVolume ep)
			{
				float pfLevel = 0.5f;
				bool pbMute = false;
				ep.GetMasterVolumeLevelScalar(out pfLevel);
				ep.GetMute(out pbMute);
				return (Math.Clamp((int)Math.Round(pfLevel * 100f), 0, 100), isMuted: pbMute);
			});
			lock (_audioLock)
			{
				_cachedVolPct = num;
				_cachedIsMuted = flag;
				_lastAudioQueryUtc = DateTime.UtcNow;
			}
			snapshot.VolumePercent = num;
			snapshot.IsMuted = flag;
		}
		catch
		{
		}
	}

	private T WithAudioEndpoint<T>(Func<IAudioEndpointVolume, T> operation)
	{
		lock (_audioLock)
		{
			IMMDeviceEnumerator? iMMDeviceEnumerator = null;
			IMMDevice? ppDevice = null;
			IAudioEndpointVolume? audioEndpointVolume = null;
			try
			{
				iMMDeviceEnumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
				Marshal.ThrowExceptionForHR(iMMDeviceEnumerator.GetDefaultAudioEndpoint(0, 1, out ppDevice));
				Guid iid = typeof(IAudioEndpointVolume).GUID;
				Marshal.ThrowExceptionForHR(ppDevice.Activate(ref iid, 23, 0, out object ppInterface));
				audioEndpointVolume = (IAudioEndpointVolume)ppInterface;
				return operation(audioEndpointVolume);
			}
			finally
			{
				if (audioEndpointVolume != null && Marshal.IsComObject(audioEndpointVolume))
				{
					Marshal.ReleaseComObject(audioEndpointVolume);
				}
				if (ppDevice != null && Marshal.IsComObject(ppDevice))
				{
					Marshal.ReleaseComObject(ppDevice);
				}
				if (iMMDeviceEnumerator != null && Marshal.IsComObject(iMMDeviceEnumerator))
				{
					Marshal.ReleaseComObject(iMMDeviceEnumerator);
				}
			}
		}
	}

	private string ReadCpuBoostMode(bool isAcOnline)
	{
		RefreshCpuSchemeCacheIfNeeded(isAcOnline);
		return _cachedCpuBoostMode;
	}

	public static string? MapPowerBoostValueIndex(uint valueIndex)
	{
		return valueIndex switch
		{
			0u => "off",
			1u or 2u => "aggressive",
			3u or 4u or 5u or 6u => "efficient",
			_ => null
		};
	}

	private void MarkCpuBoostReadFailure(bool isAcOnline)
	{
		_cachedCpuBoostMode = string.Empty;
		_cachedCpuBoostKnown = false;
		if (!string.IsNullOrEmpty(_lastKnownCpuBoostMode) && _lastKnownCpuIsAc == isAcOnline)
		{
			_cachedCpuBoostState = "last_known";
		}
		else
		{
			_cachedCpuBoostState = "unknown";
			if (_lastKnownCpuIsAc != isAcOnline)
			{
				_lastKnownCpuBoostMode = string.Empty;
			}
		}
		_cachedCpuIsAc = isAcOnline;
	}

	private void RefreshCpuSchemeCacheIfNeeded(bool isAcOnline)
	{
		if (_cachedCpuBoostKnown && isAcOnline == _cachedCpuIsAc && DateTime.UtcNow - _lastCpuSchemeQueryUtc < TimeSpan.FromSeconds(10.0))
		{
			return;
		}
		try
		{
			Guid SchemeGuid = GetActivePowerSchemeGuid();
			Guid SubGroupOfPowerSettingsGuid = SubProcessor;
			Guid PowerSettingGuid = PerfBoostMode;
			uint boostReadRc = (isAcOnline ? PowerReadACValueIndex(0, ref SchemeGuid, ref SubGroupOfPowerSettingsGuid, ref PowerSettingGuid, out var AcValueIndex) : PowerReadDCValueIndex(0, ref SchemeGuid, ref SubGroupOfPowerSettingsGuid, ref PowerSettingGuid, out AcValueIndex));
			string? mappedBoost = ((boostReadRc == 0) ? MapPowerBoostValueIndex(AcValueIndex) : null);
			if (mappedBoost == null)
			{
				MarkCpuBoostReadFailure(isAcOnline);
			}
			else
			{
				_cachedCpuBoostMode = mappedBoost;
				_cachedCpuBoostKnown = true;
				_cachedCpuBoostState = "live";
				_lastKnownCpuBoostMode = mappedBoost;
				_lastKnownCpuIsAc = isAcOnline;
				_cachedCpuIsAc = isAcOnline;
				_lastCpuSchemeQueryUtc = DateTime.UtcNow;
			}
			Guid PowerSettingGuid2 = ProcFreqMax;
			uint AcValueIndex2;
			uint num = (isAcOnline ? PowerReadACValueIndex(0, ref SchemeGuid, ref SubGroupOfPowerSettingsGuid, ref PowerSettingGuid2, out AcValueIndex2) : PowerReadDCValueIndex(0, ref SchemeGuid, ref SubGroupOfPowerSettingsGuid, ref PowerSettingGuid2, out AcValueIndex2));
			_cachedCpuMaxFreqMhz = (int)((num == 0) ? AcValueIndex2 : 0);
		}
		catch
		{
			MarkCpuBoostReadFailure(isAcOnline);
			_cachedCpuMaxFreqMhz = 0;
		}
	}

	private static Guid GetActivePowerSchemeGuid()
	{
		nint ActivePolicyGuid;
		uint num = PowerGetActiveScheme(0, out ActivePolicyGuid);
		if (num != 0 || ActivePolicyGuid == 0)
		{
			throw new InvalidOperationException("无法读取当前 Windows 电源计划（错误码 " + num + "）。");
		}
		try
		{
			return Marshal.PtrToStructure<Guid>(ActivePolicyGuid);
		}
		finally
		{
			LocalFree(ActivePolicyGuid);
		}
	}

	private static ulong FileTimeToUInt64(FILETIME ft)
	{
		return ((ulong)ft.dwHighDateTime << 32) | ft.dwLowDateTime;
	}

	public SystemControlState SetRefreshRate(int targetHz, bool dynamicRefresh = false, string? displayModeVersion = null, long? expectedWriteGeneration = null, int? expectedCurrentHz = null, bool? expectedCurrentDynamic = null)
	{
		if (targetHz < 30 || targetHz > 360)
		{
			throw new ArgumentOutOfRangeException("targetHz", "不支持的目标刷新率。");
		}
		lock (_displayWriteGate)
		{
			try
			{
				CurrentDisplay currentDisplay = CaptureCurrentDisplay() ?? throw new InvalidOperationException("找不到唯一且已确认的目标屏幕。");
				List<int> list = ListModesForSize(currentDisplay);
				VerifySelectedVersion(currentDisplay, list, displayModeVersion);
				if ((expectedWriteGeneration.HasValue && expectedWriteGeneration.Value != DisplayRefreshWriteGeneration) || (expectedCurrentHz.HasValue && !BoundDisplayModePolicy.EquivalentHz(currentDisplay.Hz, expectedCurrentHz.Value)) || (expectedCurrentDynamic.HasValue && currentDisplay.Dynamic != expectedCurrentDynamic.Value))
				{
					throw new InvalidOperationException("显示控制已被其他操作接管，本次未修改刷新率。");
				}
				int num = (dynamicRefresh ? DisplayRefreshModeResolver.ResolveDynamicCeilingHz(list, currentDisplay.Dynamic, targetHz) : targetHz);
				if (!list.Contains(num) || (dynamicRefresh && (!list.Contains(num / 2) || num < 100)))
				{
					throw new InvalidOperationException("目标屏幕当前分辨率不支持这个刷新档位。");
				}
				if (ModeMatches(currentDisplay, currentDisplay.Mode.PixelWidth, currentDisplay.Mode.PixelHeight, num, dynamicRefresh))
				{
					return DisplayResult("此屏已是所选刷新率（已读回）。");
				}
				bool flag = false;
				try
				{
					Interlocked.Increment(ref _displayRefreshWriteGeneration);
					flag = true;
					if (!dynamicRefresh && SetCcdBoostState(currentDisplay.Target, boostOn: false, num) == 0 && TryVerifyDisplay(currentDisplay.Target, currentDisplay.Mode.PixelWidth, currentDisplay.Mode.PixelHeight, num, dynamic: false))
					{
						return DisplayResult("固定刷新率已在原屏读回。");
					}
					DEVMODEA win32Mode = RequireSameScreen(currentDisplay.Target).Mode;
					if (win32Mode.PixelWidth != currentDisplay.Mode.PixelWidth || win32Mode.PixelHeight != currentDisplay.Mode.PixelHeight)
					{
						throw new InvalidOperationException("原屏分辨率已变动，已停止后续切换。");
					}
					if (dynamicRefresh)
					{
						if (!BoundDisplayModePolicy.EquivalentHz(currentDisplay.Hz, num))
						{
							win32Mode.Frequency = (uint)num;
							win32Mode.Rotation = currentDisplay.Target.Rotation;
							win32Mode.FieldMask = DisplayModeFieldsWithOrientation;
							CommitDisplayMode(currentDisplay.Target, ref win32Mode);
						}
						if (SetCcdBoostState(currentDisplay.Target, boostOn: true, num) != 0)
						{
							throw new InvalidOperationException("系统未接受该屏的动态刷新率。");
						}
					}
					else
					{
						win32Mode.Frequency = (uint)num;
						win32Mode.Rotation = currentDisplay.Target.Rotation;
						win32Mode.FieldMask = DisplayModeFieldsWithOrientation;
						CommitDisplayMode(currentDisplay.Target, ref win32Mode);
						if (RequireSameScreen(currentDisplay.Target).Dynamic)
						{
							SetCcdBoostState(currentDisplay.Target, boostOn: false, num);
						}
					}
					if (!TryVerifyDisplay(currentDisplay.Target, currentDisplay.Mode.PixelWidth, currentDisplay.Mode.PixelHeight, num, dynamicRefresh))
					{
						throw new InvalidOperationException("最后读回与所选刷新率不一致。");
					}
					return DisplayResult(dynamicRefresh ? "动态刷新率已在原屏读回。" : "固定刷新率已在原屏读回。");
				}
				catch (Exception ex) when (flag)
				{
					throw new InvalidOperationException(ex.Message + TryRestoreDisplay(currentDisplay, currentDisplay.Mode.PixelWidth, currentDisplay.Mode.PixelHeight, num), ex);
				}
			}
			finally
			{
				DropDisplayCache();
			}
		}
	}

	public SystemControlState SetResolution(int width, int height, string? displayModeVersion = null, int? maximumRefreshHz = null)
	{
		if (width < 640 || height < 480)
		{
			throw new ArgumentOutOfRangeException("width", "不支持的目标分辨率。");
		}
		bool flag;
		if (maximumRefreshHz.HasValue)
		{
			int valueOrDefault = maximumRefreshHz.GetValueOrDefault();
			if (valueOrDefault < 30 || valueOrDefault > 360)
			{
				flag = true;
				goto IL_0044;
			}
		}
		flag = false;
		goto IL_0044;
		IL_0044:
		if (flag)
		{
			throw new ArgumentOutOfRangeException("maximumRefreshHz", "刷新率上限无效。");
		}
		lock (_displayWriteGate)
		{
			try
			{
				CurrentDisplay currentDisplay = CaptureCurrentDisplay() ?? throw new InvalidOperationException("找不到唯一且已确认的目标屏幕。");
				VerifySelectedVersion(currentDisplay, ListModesForSize(currentDisplay), displayModeVersion);
				List<int> list = ListDisplayRatesForSize(currentDisplay.Target.Name, (uint)width, (uint)height, currentDisplay.Target.Rotation);
				int num = BoundDisplayModePolicy.PickRefresh(list, currentDisplay.Hz, maximumRefreshHz);
				if (num == 0)
				{
					throw new InvalidOperationException("原屏在当前方向及上限下没有支持的目标分辨率／刷新率组合，未下发。");
				}
				bool flag2 = currentDisplay.Dynamic && num >= 100 && num % 2 == 0 && list.Contains(num / 2);
				DEVMODEA win32Mode = currentDisplay.Mode;
				string text = (BoundDisplayModePolicy.EquivalentHz(currentDisplay.Hz, num) ? $"已保留原刷新率（{num}Hz）。" : $"原刷新率无法保留，已选最接近的 {num}Hz。");
				try
				{
					if (!ModeMatches(currentDisplay, (uint)width, (uint)height, num, flag2))
					{
						Interlocked.Increment(ref _displayRefreshWriteGeneration);
						win32Mode.PixelWidth = (uint)width;
						win32Mode.PixelHeight = (uint)height;
						win32Mode.Frequency = (uint)num;
						win32Mode.Rotation = currentDisplay.Target.Rotation;
						win32Mode.FieldMask = DisplayModeFieldsWithOrientation;
						CommitDisplayMode(currentDisplay.Target, ref win32Mode);
						CurrentDisplay currentDisplay2 = RequireSameScreen(currentDisplay.Target);
						if ((currentDisplay2.Dynamic != flag2 || (flag2 && !BoundDisplayModePolicy.EquivalentHz(currentDisplay2.Hz, num))) && SetCcdBoostState(currentDisplay.Target, flag2, num) != 0 && flag2 && !currentDisplay2.Dynamic)
						{
							flag2 = false;
						}
						if (!TryVerifyDisplay(currentDisplay.Target, (uint)width, (uint)height, num, flag2))
						{
							throw new InvalidOperationException("最后读回与所选分辨率、刷新率或动态模式不一致。");
						}
					}
					if (currentDisplay.Dynamic && !flag2)
					{
						text += "新组合未保留动态刷新率，当前为固定。";
					}
					return DisplayResult($"原屏分辨率已读回为 {width}×{height}。" + text);
				}
				catch (Exception ex)
				{
					throw new InvalidOperationException(ex.Message + TryRestoreDisplay(currentDisplay, (uint)width, (uint)height, num), ex);
				}
			}
			finally
			{
				DropDisplayCache();
			}
		}
	}

	private static List<int> ListModesForSize(CurrentDisplay state)
	{
		return ListDisplayRatesForSize(state.Target.Name, state.Mode.PixelWidth, state.Mode.PixelHeight, state.Target.Rotation);
	}

	private static string BuildModeVersion(BoundDisplay target, DEVMODEA mode, IEnumerable<int> currentRates)
	{
		string s = $"{target.Binding}|{mode.Rotation}:{mode.PixelWidth}x{mode.PixelHeight}|{string.Join(",", currentRates)}";
		return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
	}

	private void VerifySelectedVersion(CurrentDisplay current, IReadOnlyList<int> rates, string? submitted)
	{
		if (submitted != null && !BoundDisplayModePolicy.IsSameSelection(BuildModeVersion(current.Target, current.Mode, rates), submitted))
		{
			throw new InvalidOperationException("屏幕、方向或支持档位已变化；没有修改其他屏幕，请刷新后重新选择。");
		}
	}

	private static CurrentDisplay RequireSameScreen(BoundDisplay target)
	{
		CurrentDisplay? currentDisplay = CaptureCurrentDisplay();
		if ((object?)currentDisplay == null || currentDisplay.Target != target)
		{
			throw new InvalidOperationException("原屏已断开、方向变更或连接关系无法确认，已停止后续操作。");
		}
		return currentDisplay;
	}

	private static bool ModeMatches(CurrentDisplay current, uint width, uint height, int rate, bool dynamic)
	{
		if (current.Mode.PixelWidth == width && current.Mode.PixelHeight == height && current.Dynamic == dynamic)
		{
			return BoundDisplayModePolicy.EquivalentHz(current.Hz, rate);
		}
		return false;
	}

	private static bool TryVerifyDisplay(BoundDisplay target, uint width, uint height, int rate, bool dynamic)
	{
		CurrentDisplay currentDisplay = RequireSameScreen(target);
		return BoundDisplayModePolicy.VerifiedMode(target.Binding, currentDisplay.Target.Binding, (int)width, (int)height, (int)currentDisplay.Mode.PixelWidth, (int)currentDisplay.Mode.PixelHeight, rate, currentDisplay.Hz, dynamic, currentDisplay.Dynamic);
	}

	private string TryRestoreDisplay(CurrentDisplay previous, uint attemptedWidth, uint attemptedHeight, int attemptedHz)
	{
		try
		{
			CurrentDisplay currentDisplay = RequireSameScreen(previous.Target);
			int num = (int)Math.Round(previous.Hz);
			if (ModeMatches(currentDisplay, previous.Mode.PixelWidth, previous.Mode.PixelHeight, num, previous.Dynamic))
			{
				return "原屏仍为原设置。";
			}
			if ((!BoundDisplayModePolicy.EquivalentHz(currentDisplay.Hz, attemptedHz) && !BoundDisplayModePolicy.EquivalentHz(currentDisplay.Hz, previous.Hz)) || ((currentDisplay.Mode.PixelWidth != attemptedWidth || currentDisplay.Mode.PixelHeight != attemptedHeight) && (currentDisplay.Mode.PixelWidth != previous.Mode.PixelWidth || currentDisplay.Mode.PixelHeight != previous.Mode.PixelHeight)))
			{
				return "检测到其他显示操作，未覆盖当前设置。";
			}
			DEVMODEA win32Mode = previous.Mode;
			win32Mode.Rotation = previous.Target.Rotation;
			win32Mode.FieldMask = DisplayModeFieldsWithOrientation;
			CommitDisplayMode(previous.Target, ref win32Mode);
			if (RequireSameScreen(previous.Target).Dynamic != previous.Dynamic || previous.Dynamic)
			{
				SetCcdBoostState(previous.Target, previous.Dynamic, num);
			}
			return TryVerifyDisplay(previous.Target, win32Mode.PixelWidth, win32Mode.PixelHeight, num, previous.Dynamic) ? "原屏已恢复原设置并读回。" : "恢复结果未知，请查看 Windows 显示设置。";
		}
		catch
		{
			return "未确认原屏可以安全恢复，没有把旧设置转写其他输出。";
		}
	}

	private SystemControlState DisplayResult(string note)
	{
		DropDisplayCache();
		SystemControlState state = GetState();
		state.DisplayApplyNote = note;
		return state;
	}

	private void DropDisplayCache()
	{
		lock (_displayCacheLock)
		{
			_lastDisplayEnumUtc = DateTime.MinValue;
			_lastDisplayCcdUtc = DateTime.MinValue;
		}
	}

	private void ReadDisplaySnapshot(SystemControlState target, bool uiVisible = true)
	{
		lock (_displayCacheLock)
		{
			if (!uiVisible && _cachedDisplayWidth != 0 && _cachedDisplayHeight != 0 && DateTime.UtcNow - _lastDisplayCcdUtc < TimeSpan.FromSeconds(20.0))
			{
				target.ScreenWidth = (int)_cachedDisplayWidth;
				target.ScreenHeight = (int)_cachedDisplayHeight;
				target.RefreshRateHz = _cachedRefreshRateHz;
				target.BaseRefreshRateHz = _cachedBaseRefreshRateHz;
				target.IsDynamicRefreshRate = _cachedIsDynamicRefreshRate;
				target.DynamicCeilingHz = _cachedDynamicCeilingHz;
				target.DynamicRefreshSupported = _cachedDynamicSupported;
				target.SupportedRefreshRates = _cachedSupportedRates;
				target.SupportedResolutions = _cachedSupportedResolutions;
				target.DisplayModeVersion = _cachedDisplayModeVersion;
				return;
			}
		}
		try
		{
			string? primaryScreenDevice = GetPrimaryScreenDevice();
			DEVMODEA lpDevMode = NewDevMode();
			if (string.IsNullOrEmpty(primaryScreenDevice) || !NativeEnumDisplaySettings(primaryScreenDevice, -1, ref lpDevMode))
			{
				return;
			}
			target.ScreenWidth = (int)lpDevMode.PixelWidth;
			target.ScreenHeight = (int)lpDevMode.PixelHeight;
			DISPLAYCONFIG_PATH_INFO[] paths;
			DISPLAYCONFIG_MODE_INFO[] modes;
			int index;
			string text = (TryReadBoundPaths(primaryScreenDevice, out paths, out modes, out index) ? GetBinding(primaryScreenDevice, paths, index) : string.Empty);
			bool flag = false;
			List<int> list;
			List<string> list2;
			lock (_displayCacheLock)
			{
				if (_cachedDisplayWidth == lpDevMode.PixelWidth && _cachedDisplayHeight == lpDevMode.PixelHeight && _cachedDisplayOrient == lpDevMode.Rotation && text == _cachedDisplayBinding && _cachedSupportedRates.Count > 0 && DateTime.UtcNow - _lastDisplayEnumUtc < TimeSpan.FromSeconds(30.0))
				{
					list = _cachedSupportedRates.ToList();
					list2 = _cachedSupportedResolutions.ToList();
					flag = true;
				}
				else
				{
					list = new List<int>();
					list2 = new List<string>();
				}
			}
			if (!flag)
			{
				list = ListDisplayRatesForSize(primaryScreenDevice, lpDevMode.PixelWidth, lpDevMode.PixelHeight, lpDevMode.Rotation);
				list2 = new List<string>();
				DEVMODEA lpDevMode2 = NewDevMode();
				HashSet<(uint, uint)> hashSet = new HashSet<(uint, uint)>();
				for (int i = 0; NativeEnumDisplaySettings(primaryScreenDevice, i, ref lpDevMode2); i++)
				{
					if (lpDevMode2.BitsPerPixel == 32 && lpDevMode2.Rotation == lpDevMode.Rotation)
					{
						hashSet.Add((lpDevMode2.PixelWidth, lpDevMode2.PixelHeight));
					}
				}
				(int, int)[] standardResolutions = StandardResolutions;
				for (int j = 0; j < standardResolutions.Length; j++)
				{
					var (item, item2) = standardResolutions[j];
					if (hashSet.Contains(((uint)item, (uint)item2)))
					{
						list2.Add(item + "x" + item2);
					}
				}
				string item3 = lpDevMode.PixelWidth + "x" + lpDevMode.PixelHeight;
				if (!list2.Contains(item3) && lpDevMode.PixelWidth != 0 && lpDevMode.PixelHeight != 0)
				{
					list2.Insert(0, item3);
				}
				lock (_displayCacheLock)
				{
					_cachedDisplayWidth = lpDevMode.PixelWidth;
					_cachedDisplayHeight = lpDevMode.PixelHeight;
					_cachedDisplayOrient = lpDevMode.Rotation;
					_cachedDisplayBinding = text;
					_cachedSupportedRates = list.ToList();
					_cachedSupportedResolutions = list2.ToList();
					_lastDisplayEnumUtc = DateTime.UtcNow;
				}
			}
			target.SupportedRefreshRates = list;
			target.SupportedResolutions = list2;
			if (!string.IsNullOrEmpty(text))
			{
				target.DisplayModeVersion = BuildModeVersion(new BoundDisplay(primaryScreenDevice, text, lpDevMode.Rotation), lpDevMode, list);
				(uint Flags, DISPLAYCONFIG_RATIONAL Rate, DISPLAYCONFIG_RATIONAL Vsync) tuple2 = ReadCcdRates(paths[index], modes);
				uint item4 = tuple2.Flags;
				DISPLAYCONFIG_RATIONAL item5 = tuple2.Rate;
				DISPLAYCONFIG_RATIONAL item6 = tuple2.Vsync;
				DisplayRefreshModeInfo displayRefreshModeInfo = DisplayRefreshModeResolver.ResolveFromCcd(item4, item5.Numerator, item5.Denominator, item6.Numerator, item6.Denominator, (int)lpDevMode.Frequency);
				target.RefreshRateHz = displayRefreshModeInfo.RefreshRateHz;
				target.BaseRefreshRateHz = displayRefreshModeInfo.BaseRefreshRateHz;
				target.IsDynamicRefreshRate = displayRefreshModeInfo.IsDynamicRefreshRate;
			}
			else
			{
				target.RefreshRateHz = (int)lpDevMode.Frequency;
				target.BaseRefreshRateHz = (int)lpDevMode.Frequency;
				target.IsDynamicRefreshRate = false;
			}
			if (target.RefreshRateHz >= 30 && !list.Contains(target.RefreshRateHz))
			{
				list = list.ToList();
				list.Add(target.RefreshRateHz);
				list.Sort();
				target.SupportedRefreshRates = list;
			}
			target.DynamicCeilingHz = DisplayRefreshModeResolver.ResolveDynamicCeilingHz(list, target.IsDynamicRefreshRate, target.RefreshRateHz);
			target.DynamicRefreshSupported = target.DynamicCeilingHz > 0;
			lock (_displayCacheLock)
			{
				_cachedDisplayWidth = lpDevMode.PixelWidth;
				_cachedDisplayHeight = lpDevMode.PixelHeight;
				_cachedRefreshRateHz = target.RefreshRateHz;
				_cachedBaseRefreshRateHz = target.BaseRefreshRateHz;
				_cachedIsDynamicRefreshRate = target.IsDynamicRefreshRate;
				_cachedDynamicCeilingHz = target.DynamicCeilingHz;
				_cachedDynamicSupported = target.DynamicRefreshSupported;
				_cachedDisplayModeVersion = target.DisplayModeVersion;
				_lastDisplayCcdUtc = DateTime.UtcNow;
			}
		}
		catch
		{
		}
	}

	internal static string ActiveDisplayPaths()
	{
		try
		{
			if (NativeGetDisplayConfigBufferSizes(2u, out var numPathArrayElements, out var numModeInfoArrayElements) != 0 || numPathArrayElements == 0)
			{
				return "";
			}
			DISPLAYCONFIG_PATH_INFO[] array = new DISPLAYCONFIG_PATH_INFO[numPathArrayElements];
			DISPLAYCONFIG_MODE_INFO[] array2 = new DISPLAYCONFIG_MODE_INFO[numModeInfoArrayElements];
			if (NativeQueryDisplayConfig(2u, ref numPathArrayElements, array, ref numModeInfoArrayElements, array2, 0) != 0)
			{
				return "";
			}
			List<string> list = new List<string>();
			for (int i = 0; i < numPathArrayElements; i++)
			{
				DISPLAYCONFIG_PATH_TARGET_INFO target = array[i].Target;
				if (target.IsAvailable == 0 || target.ModeIndex >= numModeInfoArrayElements || array2[target.ModeIndex].Kind != 2)
				{
					return "";
				}
				DISPLAYCONFIG_MODE_INFO dISPLAYCONFIG_MODE_INFO = array2[target.ModeIndex];
				if (dISPLAYCONFIG_MODE_INFO.ActiveArea.cx == 0 || dISPLAYCONFIG_MODE_INFO.ActiveArea.cy == 0)
				{
					return "";
				}
				DISPLAYCONFIG_RATIONAL dISPLAYCONFIG_RATIONAL = ((target.Rate.Denominator == 0) ? dISPLAYCONFIG_MODE_INFO.VsyncRate : target.Rate);
				if (dISPLAYCONFIG_RATIONAL.Denominator == 0 || dISPLAYCONFIG_RATIONAL.Numerator == 0)
				{
					return "";
				}
				list.Add($"{target.Adapter.HighPart}:{target.Adapter.LowPart}/{array[i].Source.id}->{target.id} port={target.OutputKind} {dISPLAYCONFIG_MODE_INFO.ActiveArea.cx}x{dISPLAYCONFIG_MODE_INFO.ActiveArea.cy}@{(double)dISPLAYCONFIG_RATIONAL.Numerator / (double)dISPLAYCONFIG_RATIONAL.Denominator:F2}");
			}
			list.Sort(StringComparer.Ordinal);
			return string.Join(";", list);
		}
		catch
		{
			return "";
		}
	}

	private static CurrentDisplay? CaptureCurrentDisplay()
	{
		string? primaryScreenDevice = GetPrimaryScreenDevice();
		DEVMODEA lpDevMode = NewDevMode();
		if (string.IsNullOrEmpty(primaryScreenDevice) || !NativeEnumDisplaySettings(primaryScreenDevice, -1, ref lpDevMode) || !TryReadBoundPaths(primaryScreenDevice, out DISPLAYCONFIG_PATH_INFO[] paths, out DISPLAYCONFIG_MODE_INFO[] modes, out int index))
		{
			return null;
		}
		(uint Flags, DISPLAYCONFIG_RATIONAL Rate, DISPLAYCONFIG_RATIONAL Vsync) tuple = ReadCcdRates(paths[index], modes);
		uint item = tuple.Flags;
		DISPLAYCONFIG_RATIONAL item2 = tuple.Rate;
		DISPLAYCONFIG_RATIONAL item3 = tuple.Vsync;
		bool flag = (item & 0x10) != 0;
		DISPLAYCONFIG_RATIONAL dISPLAYCONFIG_RATIONAL = (flag ? item3 : item2);
		if (dISPLAYCONFIG_RATIONAL.Denominator == 0 || dISPLAYCONFIG_RATIONAL.Numerator == 0)
		{
			return null;
		}
		double hz = (double)dISPLAYCONFIG_RATIONAL.Numerator / (double)dISPLAYCONFIG_RATIONAL.Denominator;
		string binding = GetBinding(primaryScreenDevice, paths, index);
		if (!string.IsNullOrEmpty(binding))
		{
			return new CurrentDisplay(new BoundDisplay(primaryScreenDevice, binding, lpDevMode.Rotation), lpDevMode, flag, hz);
		}
		return null;
	}

	private static bool TryReadBoundPaths(string name, out DISPLAYCONFIG_PATH_INFO[] paths, out DISPLAYCONFIG_MODE_INFO[] modes, out int index)
	{
		paths = Array.Empty<DISPLAYCONFIG_PATH_INFO>();
		modes = Array.Empty<DISPLAYCONFIG_MODE_INFO>();
		index = -1;
		try
		{
			uint flagBits = 66u;
			if (NativeGetDisplayConfigBufferSizes(flagBits, out var numPathArrayElements, out var numModeInfoArrayElements) != 0 || numPathArrayElements == 0)
			{
				return false;
			}
			paths = new DISPLAYCONFIG_PATH_INFO[numPathArrayElements];
			modes = new DISPLAYCONFIG_MODE_INFO[numModeInfoArrayElements];
			if (NativeQueryDisplayConfig(flagBits, ref numPathArrayElements, paths, ref numModeInfoArrayElements, modes, 0) != 0)
			{
				return false;
			}
			Array.Resize(ref paths, (int)numPathArrayElements);
			Array.Resize(ref modes, (int)numModeInfoArrayElements);
			for (int i = 0; i < paths.Length; i++)
			{
				DISPLAYCONFIG_PATH_INFO dISPLAYCONFIG_PATH_INFO = paths[i];
				if ((dISPLAYCONFIG_PATH_INFO.flagBits & 1) == 0)
				{
					continue;
				}
				DISPLAYCONFIG_SOURCE_DEVICE_NAME dISPLAYCONFIG_SOURCE_DEVICE_NAME = default(DISPLAYCONFIG_SOURCE_DEVICE_NAME);
				dISPLAYCONFIG_SOURCE_DEVICE_NAME.Header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
				{
					Type = 1u,
					Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>(),
					Adapter = dISPLAYCONFIG_PATH_INFO.Source.Adapter,
					Id = dISPLAYCONFIG_PATH_INFO.Source.id
				};
				dISPLAYCONFIG_SOURCE_DEVICE_NAME.GdiName = string.Empty;
				DISPLAYCONFIG_SOURCE_DEVICE_NAME request = dISPLAYCONFIG_SOURCE_DEVICE_NAME;
				if (NativeDisplayConfigGetSourceName(ref request) != 0)
				{
					return false;
				}
				if (string.Equals(request.GdiName, name, StringComparison.OrdinalIgnoreCase))
				{
					if (index >= 0 || dISPLAYCONFIG_PATH_INFO.Target.IsAvailable == 0)
					{
						return false;
					}
					index = i;
				}
			}
			return index >= 0;
		}
		catch
		{
			return false;
		}
	}

	private static bool TryGetDisplayTargetName(DISPLAYCONFIG_PATH_INFO path, out DISPLAYCONFIG_TARGET_DEVICE_NAME target)
	{
		target = new DISPLAYCONFIG_TARGET_DEVICE_NAME
		{
			Header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
			{
				Type = 2u,
				Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>(),
				Adapter = path.Target.Adapter,
				Id = path.Target.id
			},
			FriendlyName = string.Empty,
			DevicePath = string.Empty
		};
		if (NativeDisplayConfigGetTargetName(ref target) == 0)
		{
			return !string.IsNullOrWhiteSpace(target.DevicePath);
		}
		return false;
	}

	private static string GetBinding(string name, DISPLAYCONFIG_PATH_INFO[] all, int index)
	{
		DISPLAYCONFIG_PATH_INFO dISPLAYCONFIG_PATH_INFO = all[index];
		if (!TryGetDisplayTargetName(dISPLAYCONFIG_PATH_INFO, out var target))
		{
			return string.Empty;
		}
		return name + "|" + PathKey(dISPLAYCONFIG_PATH_INFO) + "|" + target.DevicePath + "|" + string.Join(";", all.Select(PathKey).Order<string>(StringComparer.Ordinal));
		static string PathKey(DISPLAYCONFIG_PATH_INFO p)
		{
			return $"{p.Source.Adapter.HighPart}:{p.Source.Adapter.LowPart}:{p.Source.id}>{p.Target.Adapter.HighPart}:{p.Target.Adapter.LowPart}:{p.Target.id}:{p.Target.OutputKind}:{p.Target.RotateKind}";
		}
	}

	internal static string? ReadDisplayConditionFingerprint()
	{
		try
		{
			if (NativeGetDisplayConfigBufferSizes(2u, out var numPathArrayElements, out var numModeInfoArrayElements) != 0 || numPathArrayElements == 0)
			{
				return null;
			}
			DISPLAYCONFIG_PATH_INFO[] array = new DISPLAYCONFIG_PATH_INFO[numPathArrayElements];
			DISPLAYCONFIG_MODE_INFO[] array2 = new DISPLAYCONFIG_MODE_INFO[numModeInfoArrayElements];
			if (NativeQueryDisplayConfig(2u, ref numPathArrayElements, array, ref numModeInfoArrayElements, array2, 0) != 0)
			{
				return null;
			}
			List<string> list = new List<string>();
			foreach (DISPLAYCONFIG_PATH_INFO item in array.Take((int)numPathArrayElements))
			{
				if (!TryGetDisplayTargetName(item, out var target) || item.Target.ModeIndex >= numModeInfoArrayElements || array2[item.Target.ModeIndex].Kind != 2)
				{
					return null;
				}
				DISPLAYCONFIG_MODE_INFO dISPLAYCONFIG_MODE_INFO = array2[item.Target.ModeIndex];
				DISPLAYCONFIG_RATIONAL dISPLAYCONFIG_RATIONAL = ((item.Target.Rate.Denominator != 0) ? item.Target.Rate : dISPLAYCONFIG_MODE_INFO.VsyncRate);
				if (dISPLAYCONFIG_RATIONAL.Denominator == 0 || dISPLAYCONFIG_RATIONAL.Numerator == 0 || dISPLAYCONFIG_MODE_INFO.ActiveArea.cx == 0 || dISPLAYCONFIG_MODE_INFO.ActiveArea.cy == 0)
				{
					return null;
				}
				list.Add(FormattableString.Invariant($"{target.DevicePath.ToUpperInvariant()}:{item.Target.OutputKind}:{item.Target.RotateKind}:{item.Target.ScaleKind}:{dISPLAYCONFIG_MODE_INFO.ActiveArea.cx}x{dISPLAYCONFIG_MODE_INFO.ActiveArea.cy}@{(double)dISPLAYCONFIG_RATIONAL.Numerator / (double)dISPLAYCONFIG_RATIONAL.Denominator:F2}"));
			}
			string text = string.Join("|", list.Order<string>(StringComparer.Ordinal));
			return (text.Length == 0) ? null : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
		}
		catch
		{
			return null;
		}
	}

	internal static string[]? ReadActiveDisplayNames()
	{
		try
		{
			if (NativeGetDisplayConfigBufferSizes(2u, out var numPathArrayElements, out var numModeInfoArrayElements) != 0 || numPathArrayElements == 0)
			{
				return null;
			}
			DISPLAYCONFIG_PATH_INFO[] array = new DISPLAYCONFIG_PATH_INFO[numPathArrayElements];
			DISPLAYCONFIG_MODE_INFO[] modeInfoArray = new DISPLAYCONFIG_MODE_INFO[numModeInfoArrayElements];
			if (NativeQueryDisplayConfig(2u, ref numPathArrayElements, array, ref numModeInfoArrayElements, modeInfoArray, 0) != 0)
			{
				return null;
			}
			List<string> list = new List<string>();
			foreach (DISPLAYCONFIG_PATH_INFO item in array.Take((int)numPathArrayElements))
			{
				if (item.Target.IsAvailable != 0 && (item.flagBits & (true ? 1u : 0u)) != 0)
				{
					if (!TryGetDisplayTargetName(item, out var target))
					{
						return null;
					}
					string text = (string.IsNullOrWhiteSpace(target.FriendlyName) ? "未提供型号" : target.FriendlyName.Trim());
					string text2 = ((item.Target.OutputKind != 5) ? ((item.Target.OutputKind - 10 <= 1) ? "DisplayPort" : "其他接口") : "HDMI");
					string text3 = text2;
					list.Add(text + "（" + text3 + "）");
				}
			}
			return (list.Count == 0) ? null : list.Distinct<string>(StringComparer.Ordinal).ToArray();
		}
		catch
		{
			return null;
		}
	}

	private static (uint Flags, DISPLAYCONFIG_RATIONAL Rate, DISPLAYCONFIG_RATIONAL Vsync) ReadCcdRates(DISPLAYCONFIG_PATH_INFO path, DISPLAYCONFIG_MODE_INFO[] modes)
	{
		uint modeIndex = path.Target.ModeIndex;
		DISPLAYCONFIG_RATIONAL item = ((modeIndex < modes.Length && modes[modeIndex].Kind == 2) ? modes[modeIndex].VsyncRate : default(DISPLAYCONFIG_RATIONAL));
		return (Flags: path.flagBits, Rate: path.Target.Rate, Vsync: item);
	}

	private static int SetCcdBoostState(BoundDisplay target, bool boostOn, int capHz)
	{
		RequireSameScreen(target);
		if (!TryReadBoundPaths(target.Name, out DISPLAYCONFIG_PATH_INFO[] paths, out DISPLAYCONFIG_MODE_INFO[] modes, out int index) || GetBinding(target.Name, paths, index) != target.Binding)
		{
			return -1;
		}
		if (boostOn)
		{
			paths[index].flagBits |= 16u;
		}
		else
		{
			paths[index].flagBits &= 4294967279u;
		}
		paths[index].Target.Rate = new DISPLAYCONFIG_RATIONAL
		{
			Numerator = (uint)capHz,
			Denominator = ((!boostOn) ? 1u : 2u)
		};
		uint num = 131104u;
		int num2 = NativeSetDisplayConfig((uint)paths.Length, paths, (uint)modes.Length, modes, num | 0x40u);
		if (num2 != 0)
		{
			return num2;
		}
		RequireSameScreen(target);
		num2 = NativeSetDisplayConfig((uint)paths.Length, paths, (uint)modes.Length, modes, num | 0x80u | 0x200u);
		if (num2 != 0)
		{
			RequireSameScreen(target);
			num2 = NativeSetDisplayConfig((uint)paths.Length, paths, (uint)modes.Length, modes, num | 0x80u);
		}
		return num2;
	}

	private static List<int> ListDisplayRatesForSize(string? adapterName, uint width, uint height, uint orientation)
	{
		SortedSet<int> sortedSet = new SortedSet<int>();
		DEVMODEA lpDevMode = NewDevMode();
		for (int i = 0; NativeEnumDisplaySettings(adapterName, i, ref lpDevMode); i++)
		{
			if (lpDevMode.BitsPerPixel == 32 && lpDevMode.Rotation == orientation && lpDevMode.PixelWidth == width && lpDevMode.PixelHeight == height && lpDevMode.Frequency >= 40)
			{
				sortedSet.Add((int)lpDevMode.Frequency);
			}
		}
		return sortedSet.ToList();
	}

	private static void CommitDisplayMode(BoundDisplay target, ref DEVMODEA win32Mode)
	{
		win32Mode.Rotation = target.Rotation;
		win32Mode.FieldMask |= DmDisplayOrientation;
		RequireSameScreen(target);
		int num = NativeChangeDisplaySettingsEx(target.Name, ref win32Mode, 0, 2u, 0);
		if (num != 0)
		{
			throw new InvalidOperationException("系统未通过原屏模式测试（DISP_CHANGE=" + num + "）。");
		}
		RequireSameScreen(target);
		num = NativeChangeDisplaySettingsEx(target.Name, ref win32Mode, 0, 1u, 0);
		if (num != 0)
		{
			RequireSameScreen(target);
			num = NativeChangeDisplaySettingsEx(target.Name, ref win32Mode, 0, 0u, 0);
		}
		if (num != 0)
		{
			throw new InvalidOperationException("切换显示模式失败（DISP_CHANGE=" + num + "）。");
		}
		try
		{
			PersistCurrentCcdTopology();
		}
		catch
		{
		}
	}

	public DisplayOrientationInfo GetPrimaryDisplayOrientationInfo()
	{
		try
		{
			string? name = GetPrimaryScreenDevice();
			if (string.IsNullOrEmpty(name))
			{
				return new DisplayOrientationInfo(false, false, 0u, 0, 0);
			}
			DEVMODEA cur = NewDevMode();
			if (!NativeEnumDisplaySettings(name, -1, ref cur))
			{
				return new DisplayOrientationInfo(false, false, 0u, 0, 0);
			}
			bool isPortraitNow = cur.PixelHeight > cur.PixelWidth;
			uint maxDefaultArea = 0;
			uint defaultW = 0;
			uint defaultH = 0;
			DEVMODEA mode = NewDevMode();
			for (int i = 0; NativeEnumDisplaySettings(name, i, ref mode); i++)
			{
				if (mode.Rotation == 0u && mode.BitsPerPixel == 32u)
				{
					uint area = mode.PixelWidth * mode.PixelHeight;
					if (area > maxDefaultArea)
					{
						maxDefaultArea = area;
						defaultW = mode.PixelWidth;
						defaultH = mode.PixelHeight;
					}
				}
			}
			bool isNativePortrait = maxDefaultArea > 0 && defaultH > defaultW;
			if (maxDefaultArea == 0)
			{
				isNativePortrait = (cur.Rotation == 1u || cur.Rotation == 3u) && cur.PixelWidth > cur.PixelHeight;
			}
			return new DisplayOrientationInfo(isNativePortrait, isPortraitNow, cur.Rotation, (int)cur.PixelWidth, (int)cur.PixelHeight);
		}
		catch
		{
			return new DisplayOrientationInfo(false, false, 0u, 0, 0);
		}
	}

	public static bool PersistCurrentCcdTopology()
	{
		try
		{
			uint queryFlags = QueryActiveOnly | QueryVirtualAware;
			if (NativeGetDisplayConfigBufferSizes(queryFlags, out uint pathCount, out uint modeCount) != 0 || pathCount == 0)
			{
				return false;
			}
			DISPLAYCONFIG_PATH_INFO[] paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
			DISPLAYCONFIG_MODE_INFO[] modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
			if (NativeQueryDisplayConfig(queryFlags, ref pathCount, paths, ref modeCount, modes, 0) != 0)
			{
				return false;
			}
			uint applyFlags = SetUseSupplied | SetVirtualAware | SetApply | SetPersist;
			return NativeSetDisplayConfig(pathCount, paths, modeCount, modes, applyFlags) == 0;
		}
		catch
		{
			return false;
		}
	}

	public bool ApplyLandscapeOrientation(uint targetRotation, out string message)
	{
		if (targetRotation != 1u && targetRotation != 3u)
		{
			targetRotation = 3u;
		}
		lock (_displayWriteGate)
		{
			try
			{
				string? name = GetPrimaryScreenDevice();
				if (string.IsNullOrEmpty(name))
				{
					message = "未找到主显示器";
					return false;
				}
				DEVMODEA cur = NewDevMode();
				if (!NativeEnumDisplaySettings(name, -1, ref cur))
				{
					message = "无法读取主显示器当前方向";
					return false;
				}
				if (cur.Rotation == targetRotation && cur.PixelWidth > cur.PixelHeight)
				{
					bool saved = PersistCurrentCcdTopology();
					message = saved ? $"已将当前横屏（{(targetRotation == 1u ? "90°" : "270°")}）写入 Win11 开机显示库" : "当前已是目标横屏，但写入系统显示库未成功";
					return saved;
				}
				DEVMODEA next = cur;
				if (next.PixelHeight > next.PixelWidth)
				{
					uint tmp = next.PixelWidth;
					next.PixelWidth = next.PixelHeight;
					next.PixelHeight = tmp;
				}
				next.Rotation = targetRotation;
				next.FieldMask = DisplayModeFieldsWithOrientation;
				int testRc = NativeChangeDisplaySettingsEx(name, ref next, 0, TestDisplayMode, 0);
				if (testRc != 0)
				{
					message = $"目标横屏模式测试未通过（DISP_CHANGE={testRc}）";
					return false;
				}
				int applyRc = NativeChangeDisplaySettingsEx(name, ref next, 0, ApplyToRegistry, 0);
				if (applyRc != 0)
				{
					message = $"切换横屏失败（DISP_CHANGE={applyRc}）";
					return false;
				}
				bool persisted = PersistCurrentCcdTopology();
				DropDisplayCache();
				message = persisted
					? $"已切换为横屏（{(targetRotation == 1u ? "90°" : "270°")}）并写入 Win11 开机显示库"
					: $"已切换为横屏（{(targetRotation == 1u ? "90°" : "270°")}）";
				return true;
			}
			catch (Exception ex)
			{
				message = "横屏校准异常：" + ex.Message;
				return false;
			}
		}
	}

	public bool EnsureLandscapeIfPortrait(string? preferredRotation, uint rememberedDmdo, out uint appliedRotation, out string message)
	{
		appliedRotation = (preferredRotation?.Trim().ToLowerInvariant()) switch
		{
			"90" => 1u,
			"270" => 3u,
			_ => (rememberedDmdo == 1u || rememberedDmdo == 3u) ? rememberedDmdo : 3u
		};
		DisplayOrientationInfo info = GetPrimaryDisplayOrientationInfo();
		if (!info.IsPortraitNow)
		{
			message = "当前已是横屏";
			return true;
		}
		return ApplyLandscapeOrientation(appliedRotation, out message);
	}

	private static string? GetPrimaryScreenDevice()
	{
		try
		{
			return Screen.PrimaryScreen?.DeviceName;
		}
		catch
		{
			return null;
		}
	}

	private static DEVMODEA NewDevMode()
	{
		DEVMODEA result = default(DEVMODEA);
		result.StructureBytes = (ushort)Marshal.SizeOf<DEVMODEA>();
		return result;
	}

	[DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")]
	private static extern int NativeDisplayConfigGetSourceName(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME request);

	[DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")]
	private static extern int NativeDisplayConfigGetTargetName(ref DISPLAYCONFIG_TARGET_DEVICE_NAME request);

	[DllImport("user32.dll", EntryPoint = "GetDisplayConfigBufferSizes")]
	private static extern int NativeGetDisplayConfigBufferSizes(uint flagBits, out uint numPathArrayElements, out uint numModeInfoArrayElements);

	[DllImport("user32.dll", EntryPoint = "QueryDisplayConfig")]
	private static extern int NativeQueryDisplayConfig(uint flagBits, ref uint numPathArrayElements, [Out] DISPLAYCONFIG_PATH_INFO[] pathArray, ref uint numModeInfoArrayElements, [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray, nint currentTopologyId);

	[DllImport("user32.dll", EntryPoint = "SetDisplayConfig")]
	private static extern int NativeSetDisplayConfig(uint numPathArrayElements, [In] DISPLAYCONFIG_PATH_INFO[]? pathArray, uint numModeInfoArrayElements, [In] DISPLAYCONFIG_MODE_INFO[]? modeInfoArray, uint flagBits);

	[DllImport("user32.dll", CharSet = CharSet.Ansi, EntryPoint = "EnumDisplaySettingsA")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool NativeEnumDisplaySettings(string? lpszDeviceName, int iModeNum, ref DEVMODEA lpDevMode);

	[DllImport("user32.dll", CharSet = CharSet.Ansi, EntryPoint = "ChangeDisplaySettingsExA")]
	private static extern int NativeChangeDisplaySettingsEx(string? lpszDeviceName, ref DEVMODEA lpDevMode, nint hwnd, uint dwFlags, nint lParam);

	public object InspectPerformancePreference()
	{
		lock (_cpuPowerProofGate)
		{
			Guid activePowerSchemeGuid = GetActivePowerSchemeGuid();
			if (!TryReadPreference(activePowerSchemeGuid, out var ac, out var dc) || !TryLoadPreference(out PreferenceBackup? state))
			{
				return new
				{
					supported = false,
					mode = "auto",
					reason = "当前计划不提供可核验的处理器能效策略，或原策略记录无法读取。",
					gpuControl = false
				};
			}
			object obj;
			if ((object?)state != null)
			{
				PreferenceBackup preferenceBackup = state;
				if (preferenceBackup.Scheme == activePowerSchemeGuid && preferenceBackup.AppliedAc == ac && preferenceBackup.AppliedDc == dc)
				{
					obj = preferenceBackup.Mode;
					goto IL_007f;
				}
			}
			obj = "auto";
			goto IL_007f;
			IL_007f:
			string mode = (string)obj;
			return new
			{
				supported = true,
				mode = mode,
				ac = ac,
				dc = dc,
				reason = "",
				gpuControl = false
			};
		}
	}

	public object SetPerformancePreference(string mode)
	{
		lock (_cpuPowerProofGate)
		{
			bool flag;
			switch (mode)
			{
			case "auto":
			case "cpu":
			case "balanced":
			case "graphics-budget":
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			if (!flag)
			{
				return new
				{
					ok = false,
					message = "未知性能倾向"
				};
			}
			try
			{
				Guid activePowerSchemeGuid = GetActivePowerSchemeGuid();
				if (!TryReadPreference(activePowerSchemeGuid, out var ac, out var dc) || !TryLoadPreference(out PreferenceBackup? state))
				{
					return new
					{
						ok = false,
						message = "不能核验当前策略或原值记录；未写入"
					};
				}
				if ((object?)state != null && state.Scheme != activePowerSchemeGuid)
				{
					return new
					{
						ok = false,
						message = "电源计划已变更。请先切回原计划并恢复自动；当前计划未被修改。"
					};
				}
				if ((object?)state != null)
				{
					PreferenceBackup preferenceBackup = state;
					if (ac != preferenceBackup.AppliedAc || dc != preferenceBackup.AppliedDc)
					{
						return new
						{
							ok = false,
							message = "策略已被其他操作更改。为保留新值，没有覆盖当前设置。"
						};
					}
				}
				uint num;
				switch (mode)
				{
				case "auto":
				{
					if ((object?)state == null)
					{
						return new
						{
							ok = true,
							message = "已跟随当前系统策略，没有需要恢复的改动"
						};
					}
					CpuPowerPlanResult cpuPowerPlanResult = WritePowerPlanPair(EppPolicy, state.OriginalAc, state.OriginalDc);
					if (!cpuPowerPlanResult.Complete)
					{
						if (TryReadPreference(activePowerSchemeGuid, out var ac2, out var dc2))
						{
							SavePreference(state with
							{
								AppliedAc = ac2,
								AppliedDc = dc2
							});
						}
						return new
						{
							ok = false,
							message = cpuPowerPlanResult.Describe()
						};
					}
					File.Delete(PreferencePath);
					return new
					{
						ok = true,
						message = "已恢复并读回应用前的插电和电池策略"
					};
				}
				case "cpu":
					num = 20u;
					break;
				case "balanced":
					num = 50u;
					break;
				default:
					num = 80u;
					break;
				}
				uint value = num;
				PreferenceBackup preferenceBackup2 = new PreferenceBackup(activePowerSchemeGuid, state?.OriginalAc ?? ac, state?.OriginalDc ?? dc, ac, dc, mode);
				SavePreference(preferenceBackup2);
				CpuPowerPlanResult cpuPowerPlanResult2 = WritePowerPlanPair(EppPolicy, value, value);
				if (TryReadPreference(activePowerSchemeGuid, out var ac3, out var dc3))
				{
					SavePreference(preferenceBackup2 with
					{
						AppliedAc = ac3,
						AppliedDc = dc3
					});
				}
				return new
				{
					ok = cpuPowerPlanResult2.Complete,
					message = cpuPowerPlanResult2.Describe()
				};
			}
			catch (Exception ex)
			{
				return new
				{
					ok = false,
					message = "无法完成性能倾向设置：" + ex.Message
				};
			}
		}
	}

	private static bool TryReadPreference(Guid scheme, out uint ac, out uint dc)
	{
		Guid SubGroupOfPowerSettingsGuid = SubProcessor;
		Guid PowerSettingGuid = EppPolicy;
		uint num = PowerReadACValueIndex(0, ref scheme, ref SubGroupOfPowerSettingsGuid, ref PowerSettingGuid, out ac);
		uint num2 = PowerReadDCValueIndex(0, ref scheme, ref SubGroupOfPowerSettingsGuid, ref PowerSettingGuid, out dc);
		if (num == 0 && num2 == 0 && ac <= 100)
		{
			return dc <= 100;
		}
		return false;
	}

	private static bool TryLoadPreference(out PreferenceBackup? state)
	{
		state = null;
		try
		{
			if (!File.Exists(PreferencePath))
			{
				return true;
			}
			state = JsonSerializer.Deserialize<PreferenceBackup>(File.ReadAllText(PreferencePath));
			PreferenceBackup? preferenceBackup = state;
			int num = (((object?)preferenceBackup != null && preferenceBackup.Scheme != Guid.Empty && preferenceBackup.OriginalAc <= 100 && preferenceBackup.OriginalDc <= 100 && preferenceBackup.AppliedAc <= 100 && preferenceBackup.AppliedDc <= 100) ? 1 : 0);
			return (byte)num != 0;
		}
		catch
		{
			return false;
		}
	}

	private static void SavePreference(PreferenceBackup state)
	{
		string preferencePath = PreferencePath;
		Directory.CreateDirectory(Path.GetDirectoryName(preferencePath) ?? throw new IOException("Missing path component."));
		string text = preferencePath + ".tmp";
		File.WriteAllText(text, JsonSerializer.Serialize(state));
		File.Move(text, preferencePath, overwrite: true);
	}

	public SystemControlState SetBrightness(int percent)
	{
		SetBrightnessFast(percent);
		return GetState();
	}

	private static HashSet<string> GetInternalMonitorInstances()
	{
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		try
		{
			using ManagementObjectSearcher managementObjectSearcher = new ManagementObjectSearcher("root\\wmi", "SELECT Active,InstanceName,VideoOutputTechnology FROM WmiMonitorConnectionParams");
			using ManagementObjectCollection managementObjectCollection = managementObjectSearcher.Get();
			foreach (ManagementBaseObject item in managementObjectCollection)
			{
				using (item)
				{
					object obj = item["Active"];
					if (obj is bool activeFlag && !activeFlag)
					{
						continue;
					}
					if (item["InstanceName"] is not string text || string.IsNullOrWhiteSpace(text))
					{
						continue;
					}
					uint tech = Convert.ToUInt32(item["VideoOutputTechnology"] ?? 0u);
					if ((tech & 0x80000000u) != 0 || tech == 6u || tech == 11u || tech == 13u)
					{
						hashSet.Add(text);
					}
				}
			}
		}
		catch
		{
		}
		return hashSet;
	}

	public int SetBrightnessFast(int percent)
	{
		return SetBrightnessFastVerified(percent).BrightnessPercent;
	}

	public (int BrightnessPercent, int SentPercent, bool? Verified, int? ReadbackPercent) SetBrightnessFastVerified(int percent)
	{
		int num = Math.Clamp(percent, 0, 100);
		try
		{
			HashSet<string> internalInstances = GetInternalMonitorInstances();
			HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			using ManagementObjectSearcher managementObjectSearcher = new ManagementObjectSearcher("root\\wmi", "SELECT * FROM WmiMonitorBrightnessMethods");
			using ManagementObjectCollection managementObjectCollection = managementObjectSearcher.Get();
			foreach (ManagementBaseObject item2 in managementObjectCollection)
			{
				using (item2)
				{
					if (!(item2 is ManagementObject managementObject))
					{
						continue;
					}
					object obj = item2["Active"];
					if (obj is bool activeFlag && !activeFlag)
					{
						continue;
					}
					if (!(item2["InstanceName"] is string text) || string.IsNullOrWhiteSpace(text))
					{
						throw new InvalidOperationException("无法识别目标屏幕，没有下发亮度。");
					}
					if (internalInstances.Count > 0 && !internalInstances.Contains(text))
					{
						continue;
					}
					object obj2 = managementObject.InvokeMethod("WmiSetBrightness", new object[2]
					{
						0u,
						(byte)num
					});
					if (obj2 != null && Convert.ToUInt32(obj2) != 0)
					{
						throw new InvalidOperationException($"内置屏幕亮度写入未确认（WMI: {obj2}）。");
					}
					hashSet.Add(text);
				}
			}
			if (hashSet.Count == 0)
			{
				throw new InvalidOperationException("当前未检测到可调亮度的内置屏幕（外接显示器不支持硬件亮度调节）。");
			}
			int? num2 = null;
			try
			{
				using ManagementObjectSearcher managementObjectSearcher2 = new ManagementObjectSearcher("root\\wmi", "SELECT Active,InstanceName,CurrentBrightness FROM WmiMonitorBrightness");
				using ManagementObjectCollection managementObjectCollection2 = managementObjectSearcher2.Get();
				foreach (ManagementBaseObject item3 in managementObjectCollection2)
				{
					using (item3)
					{
						object obj3 = item3["Active"];
						if ((!(obj3 is bool) || (bool)obj3) && item3["InstanceName"] is string item && hashSet.Contains(item) && item3["CurrentBrightness"] is byte b && b <= 100)
						{
							num2 = b;
							break;
						}
					}
				}
			}
			catch
			{
			}
			int finalVal = num2 ?? num;
			// MT2106-003: 仅当 WMI 真正回读到亮度值时才判定 verified=true/false；回读缺失返回 null（未验证）
			bool? verified = num2.HasValue ? (Math.Abs(num2.Value - num) <= 1) : (bool?)null;
			lock (_wmiCacheLock)
			{
				++_wmiBrightnessGeneration;
				_cachedBrightnessSupported = true;
				if (num2.HasValue)
				{
					_cachedBrightnessPercent = num2.Value;
					_wmiCachedAtUtc = DateTime.UtcNow;
				}
			}
			return (finalVal, num, verified, num2);
		}
		catch (ManagementException ex)
		{
			throw new InvalidOperationException("无法调节内置屏幕亮度：" + ex.Message, ex);
		}
	}

	public SystemControlState SetVolume(int percent)
	{
		SetVolumeFast(percent);
		return GetState();
	}

	public (int VolumePercent, bool IsMuted) SetVolumeFast(int percent)
	{
		int clamped = Math.Clamp(percent, 0, 100);
		bool finalMuted = false;
		WithAudioEndpoint(delegate(IAudioEndpointVolume vol)
		{
			Guid pguidEventContext = Guid.Empty;
			Marshal.ThrowExceptionForHR(vol.SetMasterVolumeLevelScalar((float)clamped / 100f, ref pguidEventContext));
			bool pbMute = false;
			if (clamped > 0 && vol.GetMute(out pbMute) == 0 && pbMute)
			{
				vol.SetMute(bMute: false, ref pguidEventContext);
			}
			vol.GetMute(out finalMuted);
			return true;
		});
		lock (_audioLock)
		{
			_cachedVolPct = clamped;
			_cachedIsMuted = finalMuted;
			_lastAudioQueryUtc = DateTime.UtcNow;
		}
		return (VolumePercent: clamped, IsMuted: finalMuted);
	}

	public SystemControlState SetMute(bool muted)
	{
		WithAudioEndpoint(delegate(IAudioEndpointVolume vol)
		{
			Guid pguidEventContext = Guid.Empty;
			Marshal.ThrowExceptionForHR(vol.SetMute(muted, ref pguidEventContext));
			return true;
		});
		lock (_audioLock)
		{
			_cachedIsMuted = muted;
			_lastAudioQueryUtc = DateTime.UtcNow;
		}
		return GetState();
	}

	public SystemControlState SetCpuBoostMode(string mode)
	{
		CpuPowerPlanResult cpuPowerPlanResult = WriteCpuBoost(mode, ac: true, dc: true);
		if (!cpuPowerPlanResult.Complete)
		{
			throw new InvalidOperationException(cpuPowerPlanResult.Describe());
		}
		return GetState();
	}

	public CpuPowerPlanResult WriteCpuBoost(string mode, bool ac, bool dc)
	{
		uint num;
		switch ((mode ?? "aggressive").Trim().ToLowerInvariant())
		{
		case "off":
		case "disabled":
			num = 0u;
			break;
		case "efficient":
		case "efficient_aggressive":
			num = 4u;
			break;
		case "aggressive":
		case "on":
			num = 2u;
			break;
		default:
			throw new ArgumentException("未知的 CPU 睿频模式: " + mode, "mode");
		}
		uint value = num;
		return WritePowerPlanPair(PerfBoostMode, ac ? new uint?(value) : null, dc ? new uint?(value) : null);
	}

	private CpuPowerPlanResult WritePowerPlanPair(Guid setting, uint? ac, uint? dc)
	{
		lock (_cpuPowerProofGate)
		{
			Guid SchemeGuid = GetActivePowerSchemeGuid();
			Guid SubGroupOfPowerSettingsGuid = SubProcessor;
			uint? num = (ac.HasValue ? new uint?(PowerWriteACValueIndex(0, ref SchemeGuid, ref SubGroupOfPowerSettingsGuid, ref setting, ac.Value)) : null);
			uint? num2 = ((dc.HasValue && GetActivePowerSchemeGuid() == SchemeGuid) ? new uint?(PowerWriteDCValueIndex(0, ref SchemeGuid, ref SubGroupOfPowerSettingsGuid, ref setting, dc.Value)) : (dc.HasValue ? new uint?(1168u) : null));
			bool operationAccepted = (num == 0 || num2 == 0) && GetActivePowerSchemeGuid() == SchemeGuid && PowerSetActiveScheme(0, ref SchemeGuid) == 0;
			uint AcValueIndex;
			uint? readback = ((PowerReadACValueIndex(0, ref SchemeGuid, ref SubGroupOfPowerSettingsGuid, ref setting, out AcValueIndex) == 0) ? new uint?(AcValueIndex) : null);
			uint DcValueIndex;
			uint? readback2 = ((PowerReadDCValueIndex(0, ref SchemeGuid, ref SubGroupOfPowerSettingsGuid, ref setting, out DcValueIndex) == 0) ? new uint?(DcValueIndex) : null);
			_lastCpuSchemeQueryUtc = DateTime.MinValue;
			return new CpuPowerPlanResult(SchemeGuid, GetActivePowerSchemeGuid() == SchemeGuid, new CpuPowerSlot(ac.HasValue, ac, readback, num), new CpuPowerSlot(dc.HasValue, dc, readback2, num2), operationAccepted);
		}
	}

	public SystemControlState SetCpuMaxFreqMhz(int mhz)
	{
		int num = ((mhz > 0) ? Math.Clamp(mhz, 1600, 5500) : 0);
		if (_powerOptimizer != null)
		{
			if (!_powerOptimizer.SetCpuMaxFreqMhz(num))
			{
				throw new InvalidOperationException((num == 0) ? "解除 CPU 最高频率限制失败，未保存。" : "应用 CPU 最高频率限制失败。");
			}
			_lastCpuSchemeQueryUtc = DateTime.MinValue;
			return GetState();
		}
		uint num2 = (uint)num;
		Guid SchemeGuid = GetActivePowerSchemeGuid();
		Guid SubGroupOfPowerSettingsGuid = SubProcessor;
		Guid PowerSettingGuid = ProcFreqMax;
		Guid PowerSettingGuid2 = ProcFreqMax1;
		if (num2 != 0)
		{
			Guid OverlaySchemeGuid = Guid.Empty;
			PowerSetActiveOverlayScheme(ref OverlaySchemeGuid);
			Guid PowerSettingGuid3 = PowerPeripheralOptimizer.MinimumProcessorThrottleSetting;
			PowerWriteACValueIndex(0, ref SchemeGuid, ref SubGroupOfPowerSettingsGuid, ref PowerSettingGuid3, 5u);
			PowerWriteDCValueIndex(0, ref SchemeGuid, ref SubGroupOfPowerSettingsGuid, ref PowerSettingGuid3, 5u);
		}
		uint num3 = PowerWriteACValueIndex(0, ref SchemeGuid, ref SubGroupOfPowerSettingsGuid, ref PowerSettingGuid, num2);
		uint num4 = PowerWriteDCValueIndex(0, ref SchemeGuid, ref SubGroupOfPowerSettingsGuid, ref PowerSettingGuid, num2);
		PowerWriteACValueIndex(0, ref SchemeGuid, ref SubGroupOfPowerSettingsGuid, ref PowerSettingGuid2, num2);
		PowerWriteDCValueIndex(0, ref SchemeGuid, ref SubGroupOfPowerSettingsGuid, ref PowerSettingGuid2, num2);
		if (num3 != 0 || num4 != 0)
		{
			throw new InvalidOperationException("写入 CPU 最高频率限制失败（AC=" + num3 + ", DC=" + num4 + "）。");
		}
		uint num5 = PowerSetActiveScheme(0, ref SchemeGuid);
		if (num5 != 0)
		{
			throw new InvalidOperationException("应用 CPU 最高频率设置失败（错误码 " + num5 + "）。");
		}
		_lastCpuSchemeQueryUtc = DateTime.MinValue;
		return GetState();
	}

	public static Guid CurrentPowerSchemeGuid()
	{
		return GetActivePowerSchemeGuid();
	}

	public string PeekCpuBoostMode()
	{
		RefreshCpuSchemeCacheIfNeeded(_cachedCpuIsAc);
		return _cachedCpuBoostMode;
	}

	public (int Ac, int Dc) ReadProcessorMaxFreqMhz()
	{
		int item = 0;
		int item2 = 0;
		try
		{
			Guid SchemeGuid = GetActivePowerSchemeGuid();
			Guid SubGroupOfPowerSettingsGuid = SubProcessor;
			Guid PowerSettingGuid = ProcFreqMax;
			if (PowerReadACValueIndex(0, ref SchemeGuid, ref SubGroupOfPowerSettingsGuid, ref PowerSettingGuid, out var AcValueIndex) == 0)
			{
				item = (int)AcValueIndex;
			}
			if (PowerReadDCValueIndex(0, ref SchemeGuid, ref SubGroupOfPowerSettingsGuid, ref PowerSettingGuid, out var DcValueIndex) == 0)
			{
				item2 = (int)DcValueIndex;
			}
		}
		catch
		{
		}
		return (Ac: item, Dc: item2);
	}

	public SystemControlState SetCpuFrequencyOptimization(int acMhz, int dcMhz)
	{
		CpuPowerPlanResult cpuPowerPlanResult = SetCpuFrequencyVerified(acMhz, dcMhz);
		if (!cpuPowerPlanResult.Complete)
		{
			throw new InvalidOperationException(cpuPowerPlanResult.Describe(" MHz"));
		}
		return GetState();
	}

	public CpuPowerPlanResult SetCpuFrequencyVerified(int acMhz, int dcMhz)
	{
		int normAc = ((acMhz > 0) ? Math.Clamp(acMhz, 800, 5500) : 0);
		int normDc = ((dcMhz > 0) ? Math.Clamp(dcMhz, 800, 5500) : 0);
		bool flag = normAc == 0 && normDc == 0;
		lock (_cpuPowerProofGate)
		{
			Guid activePowerSchemeGuid = GetActivePowerSchemeGuid();
			if (_powerOptimizer == null)
			{
				return new CpuPowerPlanResult(activePowerSchemeGuid, SameActivePlan: true, new CpuPowerSlot(Requested: true, null, null, null), new CpuPowerSlot(Requested: true, null, null, null), OperationAccepted: false);
			}
			(Guid, PowerSettingEntryBackup[]) tuple = _powerOptimizer.ReadCpuFrequencyBackup();
			bool operationAccepted = _powerOptimizer.SetCpuFrequencyOptimization(normAc, normDc);
			_lastCpuSchemeQueryUtc = DateTime.MinValue;
			if (flag && tuple.Item2.Length == 0)
			{
				return new CpuPowerPlanResult(activePowerSchemeGuid, GetActivePowerSchemeGuid() == activePowerSchemeGuid, new CpuPowerSlot(Requested: false, null, null, null), new CpuPowerSlot(Requested: false, null, null, null), operationAccepted);
			}
			Guid SchemeGuid = ((flag && tuple.Item1 != Guid.Empty) ? tuple.Item1 : activePowerSchemeGuid);
			object obj = (flag ? ((object)tuple.Item2) : ((object)new Guid[3]
			{
				ProcFreqMax,
				ProcFreqMax1,
				PowerPeripheralOptimizer.MaxFrequencySetting2
			}.Select((Guid setting) => new PowerSettingEntryBackup
			{
				SettingGuid = setting,
				SubGroupGuid = SubProcessor,
				OriginalAcValue = (uint)normAc,
				OriginalDcValue = (uint)normDc
			}).ToArray()));
			bool flag2 = true;
			bool flag3 = true;
			uint? target = null;
			uint? target2 = null;
			uint? readback = null;
			uint? readback2 = null;
			PowerSettingEntryBackup[] array = (PowerSettingEntryBackup[])obj;
			foreach (PowerSettingEntryBackup obj2 in array)
			{
				Guid SubGroupOfPowerSettingsGuid = obj2.SubGroupGuid;
				Guid PowerSettingGuid = obj2.SettingGuid;
				uint num = obj2.OriginalAcValue;
				uint num2 = obj2.OriginalDcValue;
				int currentCpuMaxFreqMhz = _powerOptimizer.CurrentCpuMaxFreqMhz;
				if (flag && SchemeGuid == activePowerSchemeGuid && currentCpuMaxFreqMhz > 0 && (PowerSettingGuid == ProcFreqMax || PowerSettingGuid == ProcFreqMax1))
				{
					num = (num2 = (uint)currentCpuMaxFreqMhz);
				}
				uint AcValueIndex;
				uint? num3 = ((PowerReadACValueIndex(0, ref SchemeGuid, ref SubGroupOfPowerSettingsGuid, ref PowerSettingGuid, out AcValueIndex) == 0) ? new uint?(AcValueIndex) : null);
				uint DcValueIndex;
				uint? num4 = ((PowerReadDCValueIndex(0, ref SchemeGuid, ref SubGroupOfPowerSettingsGuid, ref PowerSettingGuid, out DcValueIndex) == 0) ? new uint?(DcValueIndex) : null);
				if (flag2)
				{
					target = num;
					readback = num3;
				}
				if (flag3)
				{
					target2 = num2;
					readback2 = num4;
				}
				flag2 = flag2 && num3 == num;
				flag3 = flag3 && num4 == num2;
			}
			return new CpuPowerPlanResult(SchemeGuid, GetActivePowerSchemeGuid() == activePowerSchemeGuid, new CpuPowerSlot(Requested: true, target, readback, null), new CpuPowerSlot(Requested: true, target2, readback2, null), operationAccepted);
		}
	}

	public void InvalidatePowerSchemeCache()
	{
		_lastCpuSchemeQueryUtc = DateTime.MinValue;
	}

	public CpuEppWriteResult SetCpuEnergyPreference(int epp)
	{
		int num = Math.Clamp(epp, 0, 100);
		try
		{
			Guid SchemeGuid = GetActivePowerSchemeGuid();
			Guid SubGroupOfPowerSettingsGuid = SubProcessor;
			Guid PowerSettingGuid = EppPolicy;
			uint AcValueIndex = 0u;
			uint DcValueIndex = 0u;
			bool flag = PowerReadACValueIndex(0, ref SchemeGuid, ref SubGroupOfPowerSettingsGuid, ref PowerSettingGuid, out AcValueIndex) == 0;
			bool flag2 = PowerReadDCValueIndex(0, ref SchemeGuid, ref SubGroupOfPowerSettingsGuid, ref PowerSettingGuid, out DcValueIndex) == 0;
			TryBackupCpuEpp(SchemeGuid, flag ? new uint?(AcValueIndex) : null, flag2 ? new uint?(DcValueIndex) : null);
			uint num2 = PowerWriteACValueIndex(0, ref SchemeGuid, ref SubGroupOfPowerSettingsGuid, ref PowerSettingGuid, (uint)num);
			uint num3 = PowerWriteDCValueIndex(0, ref SchemeGuid, ref SubGroupOfPowerSettingsGuid, ref PowerSettingGuid, (uint)num);
			PowerSetActiveScheme(0, ref SchemeGuid);
			_lastCpuSchemeQueryUtc = DateTime.MinValue;
			uint AcValueIndex2 = 0u;
			uint DcValueIndex2 = 0u;
			bool flag3 = PowerReadACValueIndex(0, ref SchemeGuid, ref SubGroupOfPowerSettingsGuid, ref PowerSettingGuid, out AcValueIndex2) == 0;
			bool flag4 = PowerReadDCValueIndex(0, ref SchemeGuid, ref SubGroupOfPowerSettingsGuid, ref PowerSettingGuid, out DcValueIndex2) == 0;
			int num4 = (flag3 ? ((int)AcValueIndex2) : (-1));
			int num5 = (flag4 ? ((int)DcValueIndex2) : (-1));
			bool flag5 = num2 == 0 && num3 == 0 && flag3 && flag4 && num4 == num && num5 == num;
			string? message = (flag5 ? null : ("写入未完全生效（写入 AC rc=" + num2 + "；DC rc=" + num3 + "；回读 AC=" + (flag3 ? num4.ToString() : "失败") + "；DC=" + (flag4 ? num5.ToString() : "失败") + "；目标 " + num + "）"));
			return new CpuEppWriteResult(Ok: true, num, num4, num5, flag5, message);
		}
		catch (Exception ex)
		{
			return new CpuEppWriteResult(Ok: false, num, -1, -1, Applied: false, ex.Message);
		}
	}

	private static void TryBackupCpuEpp(Guid scheme, uint? ac, uint? dc)
	{
		try
		{
			string path = Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "epp-manual-backup.txt");
			if (!File.Exists(path))
			{
				string contents = "CapturedAtUtc=" + DateTime.UtcNow.ToString("O") + Environment.NewLine + "Scheme=" + scheme.ToString("D") + Environment.NewLine + "SubGroup=" + SubProcessor.ToString("D") + Environment.NewLine + "Setting=" + EppPolicy.ToString("D") + Environment.NewLine + "Ac=" + (ac.HasValue ? ac.Value.ToString() : "unreadable") + Environment.NewLine + "Dc=" + (dc.HasValue ? dc.Value.ToString() : "unreadable") + Environment.NewLine;
				File.WriteAllText(path, contents);
			}
		}
		catch
		{
		}
	}

	private int ReadCpuMaxFreqMhz(bool isAcOnline)
	{
		RefreshCpuSchemeCacheIfNeeded(isAcOnline);
		return _cachedCpuMaxFreqMhz;
	}

	private static string ReadCpuNameFromRegistry()
	{
		try
		{
			using RegistryKey? registryKey = Registry.LocalMachine.OpenSubKey("HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0");
			string? text = registryKey?.GetValue("ProcessorNameString") as string;
			if (!string.IsNullOrWhiteSpace(text))
			{
				return text.Trim();
			}
		}
		catch
		{
		}
		return "AMD Ryzen APU";
	}

	private static (string Manufacturer, string ProductName, string BaseboardProduct) ReadDmiIdentityFromRegistry()
	{
		try
		{
			using RegistryKey? registryKey = Registry.LocalMachine.OpenSubKey("HARDWARE\\DESCRIPTION\\System\\BIOS");
			string item = ((registryKey?.GetValue("SystemManufacturer") as string) ?? string.Empty).Trim();
			string item2 = ((registryKey?.GetValue("SystemProductName") as string) ?? string.Empty).Trim();
			string item3 = ((registryKey?.GetValue("BaseBoardProduct") as string) ?? string.Empty).Trim();
			return (Manufacturer: item, ProductName: item2, BaseboardProduct: item3);
		}
		catch
		{
			return (Manufacturer: string.Empty, ProductName: string.Empty, BaseboardProduct: string.Empty);
		}
	}

	[DllImport("kernel32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetSystemTimes(out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);

	private long _lastUniversalCpuClockTickMs;
	private int _cachedUniversalCpuClockMhz;
	private long _lastInternalDgpuProbeTickMs = -30000L;
	private bool _cachedDgpuIsInternal;

	[StructLayout(LayoutKind.Sequential)]
	private struct ProcessorPowerInformation
	{
		public uint Number;
		public uint MaxMhz;
		public uint CurrentMhz;
		public uint MhzLimit;
		public uint MaxIdleState;
		public uint CurrentIdleState;
	}

	[DllImport("powrprof.dll")]
	private static extern uint CallNtPowerInformation(int informationLevel, nint lpInputBuffer, uint nInputBufferSize, nint lpOutputBuffer, uint nOutputBufferSize);

	private int ReadUniversalCpuClockMhz()
	{
		long now = Environment.TickCount64;
		if (now - _lastUniversalCpuClockTickMs < 500 && _cachedUniversalCpuClockMhz > 0)
		{
			return _cachedUniversalCpuClockMhz;
		}
		_lastUniversalCpuClockTickMs = now;
		try
		{
			int count = Math.Max(1, Environment.ProcessorCount);
			int itemSize = Marshal.SizeOf<ProcessorPowerInformation>();
			int bufSize = count * itemSize;
			nint buf = Marshal.AllocHGlobal(bufSize);
			try
			{
				if (CallNtPowerInformation(11, IntPtr.Zero, 0, buf, (uint)bufSize) == 0)
				{
					uint maxMhz = 0;
					for (int i = 0; i < count; i++)
					{
						var info = Marshal.PtrToStructure<ProcessorPowerInformation>(IntPtr.Add(buf, i * itemSize));
						if (info.CurrentMhz > maxMhz) maxMhz = info.CurrentMhz;
					}
					if (maxMhz >= 200 && maxMhz <= 10000)
					{
						_cachedUniversalCpuClockMhz = (int)maxMhz;
						return _cachedUniversalCpuClockMhz;
					}
				}
			}
			finally
			{
				Marshal.FreeHGlobal(buf);
			}
		}
		catch
		{
		}
		return _cachedUniversalCpuClockMhz;
	}

	private bool DetectInternalNvidiaDgpuCached()
	{
		long now = Environment.TickCount64;
		if (now - _lastInternalDgpuProbeTickMs < 10000)
		{
			return _cachedDgpuIsInternal;
		}
		_lastInternalDgpuProbeTickMs = now;
		try
		{
			var (ok, targets) = NvidiaDriverControl.ReadNvidiaDisplayTargets();
			if (ok && targets != null && targets.Count > 0)
			{
				bool hasRemovable = false;
				bool hasInternal = false;
				foreach (var t in targets)
				{
					if (t.RemovalPolicy is 2u or 3u) hasRemovable = true;
					else if (t.RemovalPolicy == 1u) hasInternal = true;
				}
				_cachedDgpuIsInternal = hasInternal && !hasRemovable;
			}
			else
			{
				_cachedDgpuIsInternal = false;
			}
		}
		catch
		{
			_cachedDgpuIsInternal = false;
		}
		return _cachedDgpuIsInternal;
	}

	[DllImport("kernel32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

	[DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

	[DllImport("kernel32.dll")]
	private static extern nint LocalFree(nint hMem);

	[DllImport("powrprof.dll")]
	private static extern uint PowerGetActiveScheme(nint UserRootPowerKey, out nint ActivePolicyGuid);

	[DllImport("powrprof.dll")]
	private static extern uint PowerReadACValueIndex(nint RootPowerKey, ref Guid SchemeGuid, ref Guid SubGroupOfPowerSettingsGuid, ref Guid PowerSettingGuid, out uint AcValueIndex);

	[DllImport("powrprof.dll")]
	private static extern uint PowerReadDCValueIndex(nint RootPowerKey, ref Guid SchemeGuid, ref Guid SubGroupOfPowerSettingsGuid, ref Guid PowerSettingGuid, out uint DcValueIndex);

	[DllImport("powrprof.dll")]
	private static extern uint PowerWriteACValueIndex(nint RootPowerKey, ref Guid SchemeGuid, ref Guid SubGroupOfPowerSettingsGuid, ref Guid PowerSettingGuid, uint AcValueIndex);

	[DllImport("powrprof.dll")]
	private static extern uint PowerWriteDCValueIndex(nint RootPowerKey, ref Guid SchemeGuid, ref Guid SubGroupOfPowerSettingsGuid, ref Guid PowerSettingGuid, uint DcValueIndex);

	[DllImport("powrprof.dll")]
	private static extern uint PowerSetActiveScheme(nint UserRootPowerKey, ref Guid SchemeGuid);

	[DllImport("powrprof.dll")]
	private static extern uint PowerSetActiveOverlayScheme([In] ref Guid OverlaySchemeGuid);
}
