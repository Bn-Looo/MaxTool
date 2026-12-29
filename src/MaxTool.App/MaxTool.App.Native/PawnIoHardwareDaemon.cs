using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MaxTool.Core.Models;
using MaxTool.Core.Services;
using Microsoft.Win32;

namespace MaxTool.App.Native;

public sealed class PawnIoHardwareDaemon : ServiceBase
{
	private enum FanPwmChannelKind
	{
		BrandApi,
		SuperIo,
		DualEc,
		LatchedSingle,
		Single
	}

	[UnmanagedFunctionPointer(CallingConvention.Winapi)]
	private delegate uint DeviceNotifyCallbackRoutine(nint context, uint type, nint setting);

	private struct DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS
	{
		public nint Callback;

		public nint Context;
	}

	private delegate int PawnIoOpenDelegate(out nint handle);

	private delegate int PawnIoLoadDelegate(nint handle, byte[] blob, nuint size);

	private delegate int PawnIoExecuteDelegate(nint handle, [MarshalAs(UnmanagedType.LPStr)] string name, ulong[] inBuf, nuint inSize, ulong[] outBuf, nuint outSize, out nuint returnSize);

	private delegate int PawnIoCloseDelegate(nint handle);

	private readonly record struct GameFrameSample(int Fps, double FrameTimeMs, int SourcePid, string Source, string Stream, long Stamp, int AgeMs, double? Low, GamePresentSummary? Summary = null);

	private readonly record struct ControlStep(bool? Success, string Error)
	{
		public static ControlStep Skip => new ControlStep(null, "");

		public static ControlStep Ok => new ControlStep(true, "");

		public static ControlStep Fail(string error)
		{
			return new ControlStep(false, error);
		}
	}

	public const int CurrentDaemonVersion = ApuTdpWriteContext.ProtocolVersion;

	private readonly ApuTdpWriteContext _tdpWriteContext = new ApuTdpWriteContext();
	private bool? _lastAppliedTdpOnAc;
	private string? _lastAppliedTdpContext;
	private int _tdpPowerSuspended;
	private const string StaleTdpContextError = "APU 供电或硬件会话已变化/未知，已停止旧功耗请求；请重新确认。";

	private static bool? ReadTdpOnAc()
	{
		bool? onBattery = WindowsSleepPolicyService.IsOnBattery();
		return onBattery.HasValue ? !onBattery.Value : null;
	}

	private bool TdpContextCurrent(bool? expectedOnAc, string? expectedPowerContext)
	{
		return !EpochParked && Volatile.Read(ref _tdpPowerSuspended) == 0 &&
			_tdpWriteContext.Allows(ReadTdpOnAc(), expectedOnAc, expectedPowerContext);
	}

	public const string WindowsServiceName = "MaxToolHardwareSvc";

	public const string PipeName = "MaxTool.Hardware.v1";

	private const string PawnIoDllPath = "C:\\Program Files\\PawnIO\\PawnIOLib.dll";

	private const int MinTdpWatts = 3;

	private const int MaxTdpWatts = 120;

	private const int MaxSlowWatts = 130;

	private const int MaxFastWatts = 140;

	private const uint Mp1CmdReg = 61933864u;

	private const uint Mp1RspReg = 61933944u;

	private const uint Mp1Arg0Reg = 61933976u;

	private static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase
	};

	private readonly object _hwLock = new object();

	private nint _pawnIoLib;

	private nint _smuHandle;

	private nint _ecHandle;

	private bool _pawnIoInstalled;

	private bool _smuReady;

	private bool _ecReady;

	private string _dmiBoard = string.Empty;

	private GpdBoardEcSpec? _ecBoardSpec;

	private HandheldDeviceSpec? _handheldSpec;

	private readonly MultiBrandHandheldBackend _brandBackend = new MultiBrandHandheldBackend();
	private readonly AsusFanThermalSampler _asusFanThermal = new AsusFanThermalSampler();

	private readonly IntelGpuClockService _intelGpuClock = new IntelGpuClockService();

	private AmdSmuMailboxProfile _amdSmuProfile = AmdSmuFamilyRouter.ResolveProfile(AmdCpuCodeName.Unknown);

	private int _appliedIgpuClockMhz;

	private readonly FanRiseDelayController _fanRiseDelay = new FanRiseDelayController();

	private int _fanRiseDelaySeconds;

	private double _intelPowerUnitWatts;

	private double _intelEnergyUnitJoules;

	private bool _hasIntelEnergyPrev;

	private uint _lastIntelEnergyRaw;

	private long _lastIntelEnergyTickMs;

	private double? _lastIntelCpuPowerWatts;

	private int _intelTjMaxC = 100;

	private bool _undervoltProbed;

	private bool? _undervoltSupported;

	private string _undervoltReason = "默认关闭且启动时不自动握手，点击「主动探测」验证主板放行状态";

	private string _appliedUndervoltSummary = string.Empty;

	private bool _undervoltReadbackVerified;

	private string _lastError = string.Empty;

	private string _cpuVendor = string.Empty;

	private string _smuChannel = string.Empty;

	private int _appliedTdpWatts = 40;

	private int _appliedSlowWatts = 45;

	private int _appliedFastWatts = 50;

	private bool _tdpLockActive;

	private string _pmTableVersion = string.Empty;

	private double? _hwStapmLimitWatts;

	private double? _hwSlowLimitWatts;

	private double? _hwFastLimitWatts;

	private bool _pmTableResolved;

	private bool _pmTableUnavailable;

	private bool _resetPmOnNextRead;

	private int _pmResolveFailures;

	private DateTime _lastPmReadUtc = DateTime.MinValue;

	private DateTime _lastPawnIoInitAttemptUtc = DateTime.MinValue;

	private int _pawnIoInitRetryDelayMs = 250;

	private const ushort EcChargeLimitOffset = 1053;

	private bool _chargeLimitEnabled;

	private byte _chargeLimitTargetPercent = 100;

	private DateTime _lastChargeLimitReconcileUtc = DateTime.MinValue;

	private bool _chargeLimitForceReapplyAfterResume;

	private readonly ulong[] _pmTableBuf = new ulong[1024];

	private readonly TdpLockReconciler _tdpReconciler = new TdpLockReconciler();

	private readonly FanSleepResumeController _fanController = new FanSleepResumeController();

	private nint _suspendResumeNotifyHandle;

	private DeviceNotifyCallbackRoutine? _suspendResumeCallback;

	private string _fanMode = "auto";

	private int _manualFanPercent = 55;

	private List<FanCurvePoint> _activeCurvePoints = FanCurveEvaluator.CreateDefaultCurves()[1].Points;

	private int _lastTempC = 48;

	private int _lastSmuCpuTempC;

	private int _lastFanRpm;

	private int _lastFan2Rpm;

	private int _appliedFanPwm;

	private bool _externalFanControl;

	private bool _externalFanActive;

	private string _externalFanMode = "off";

	private int _externalFanPercent = 50;

	private DateTime _lastFanHeartbeatUtc = DateTime.UtcNow;

	private EtwPresentFpsTracker? _fpsTracker;

	private volatile int _lastTargetPid;

	private const string EcBusMutexName = "Global\\Access_ISABUS.HTP.Method";

	private static readonly string[] ChargeLimitBoards = new string[6] { "G1638-01", "G1618-05", "G1688-09", "G1622-01", "G1628-04", "G1617-02" };

	private readonly object _epochSubscriptionGate = new object();

	private ModernStandbyEpoch? _epochSubscription;

	private volatile string _epochStatus = "off";

	private TaskCompletionSource? _epochParked;

	private const int FanRiseDeadbandPct = 5;

	private const int FanFallDeadbandPct = 7;

	private const double FanRiseTempDelta = 1.0;

	private const double FanFallTempDelta = 2.0;

	private const double FanFastRiseTempDelta = 3.0;

	private const int FanMaxStepPct = 40;

	private static readonly TimeSpan FanMinWriteInterval = TimeSpan.FromMilliseconds(1000.0);

	private static readonly TimeSpan FanApplyDebounce = TimeSpan.FromMilliseconds(200.0);

	private static readonly TimeSpan FanFallHoldDuration = TimeSpan.FromSeconds(3.0);

	private static readonly TimeSpan FanForcedRefreshInterval = TimeSpan.FromSeconds(8.0);

	private const ushort ExternalFanPwmReg = 1148;

	private DateTime _lastEcPwmWriteUtc = DateTime.MinValue;

	private int _lastWrittenPct = -1;

	private int _lastWrittenTempC;

	private DateTime _lastApplyCallUtc = DateTime.MinValue;

	private DateTime _fanFallCandidateSinceUtc = DateTime.MinValue;

	private DateTime _lastFanDebugTickUtc = DateTime.MinValue;

	private int _lastFanDebugPct = -1;

	private string _lastFanDebugMode = string.Empty;

	private readonly FanThermalProtectionController _thermalProtection = new FanThermalProtectionController();

	private static readonly object FanDebugLock = new object();

	private static bool FanDebugHeaderWritten;

	private static string _fanDebugReason = "";

	private static readonly ConcurrentQueue<string> FanDebugQueue = new ConcurrentQueue<string>();

	private static int FanDebugFlushing;

	private bool _fanReleasePending;

	private readonly FanControlLease _fanLease = new FanControlLease();

	private string _fanAutoEvidence = "unknown";

	private string _fanCommandState = "unknown";

	private int? _readRpm1;

	private int? _readRpm2;

	private int? _readDuty;

	private DateTime? _readRpmAt;

	private DateTime? _readDutyAt;

	private readonly PowerTransitionGate _devicePowerGate = new PowerTransitionGate();

	private bool _resumeFanEnabled = true;

	private bool _resumeChargeEnabled = true;

	private bool _resumeFanHeld;

	private bool _resumeChargeHeld;

	private const int ControlFailureWarnThreshold = 5;

	private readonly FanRangeSession _fanRange;

	private CancellationTokenSource? _cts;

	private Task? _pipeTask;

	private Task? _watchdogTask;

	private readonly Dictionary<string, (int Count, string Error)> _controlFailures = new Dictionary<string, (int, string)>();

	private DateTime _lastGpdSvcCheckUtc = DateTime.MinValue;

	private bool _cachedGpdSvcExists;

	private bool _cachedGpdSvcRunning;

	private PawnIoOpenDelegate? _pawnOpen;

	private PawnIoLoadDelegate? _pawnLoad;

	private PawnIoExecuteDelegate? _pawnExecute;

	private PawnIoCloseDelegate? _pawnClose;

	private long _lastPresentSample;

	private readonly object _fpsLock = new object();

	private int _renderRoot;

	private int _samplePid;

	private int _attempts;

	private int[] _children = Array.Empty<int>();

	private long _nextFamilyCheck;

	private long _lostSince;

	private long _retryAfter;

	private long _nextRtssCheck;

	private int _hudPid;

	private string _hudOrigin = "idle";

	private string _fpsOrigin = "idle";

	private readonly Queue<string> _fpsHistory = new Queue<string>();

	private string _targetName = "-";

	private bool _launcher;

	private bool _bridgeOwnsTdpReconcile;

	private static readonly ConcurrentDictionary<string, (long Tick, bool Exists, bool Running)> _svcStateCache = new ConcurrentDictionary<string, (long, bool, bool)>(StringComparer.OrdinalIgnoreCase);

	private const string PciMutexName = "Global\\Access_PCI";

	private const byte SuperIoIndexPort = 46;

	private const byte SuperIoDataPort = 47;

	private const byte SuperIoSelectHighOffset = 17;

	private const byte SuperIoSelectLowOffset = 16;

	private const byte SuperIoDataAccess = 18;

	private const uint MsrRaplPowerUnit = 1542u;

	private const uint MsrPkgPowerLimit = 1552u;

	private const uint MsrIa32ThermStatus = 412u;

	private const uint MsrTemperatureTarget = 418u;

	private TdpChannelWrites _tdpCommandWrites = new TdpChannelWrites(null, null, null);

	public static PawnIoHardwareDaemon? Embedded { get; private set; }

	public bool SkipPipeServer { get; set; }

	private bool EpochParked => Volatile.Read(ref _epochParked) != null;

	private bool BoardSupportsExternalFan => _ecBoardSpec?.HasExternalFan ?? false;

	private static string FanDebugPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaxTool", "fan-debug.log");

	private int _consecutiveControlFailures
	{
		get
		{
			if (_controlFailures.Count != 0)
			{
				return _controlFailures.Values.Max(((int Count, string Error) v) => v.Count);
			}
			return 0;
		}
	}

	private string _lastControlError => string.Join("；", _controlFailures.Select((KeyValuePair<string, (int Count, string Error)> p) => $"{p.Key} {p.Value.Count} 次: {p.Value.Error}"));

	public static PawnIoHardwareDaemon StartEmbedded()
	{
		if (Embedded != null)
		{
			return Embedded;
		}
		PawnIoHardwareDaemon pawnIoHardwareDaemon = new PawnIoHardwareDaemon();
		pawnIoHardwareDaemon.SkipPipeServer = true;
		pawnIoHardwareDaemon.OnStart(Array.Empty<string>());
		Embedded = pawnIoHardwareDaemon;
		return pawnIoHardwareDaemon;
	}

	public object HandleCommand(string jsonLine)
	{
		return DispatchAdmitted(jsonLine, true, CancellationToken.None);
	}

	public void StopEmbedded()
	{
		try
		{
			RestoreAutoFanAndCleanup();
		}
		catch
		{
		}
		finally
		{
			Embedded = null;
		}
	}

	internal static string FormatPawnIoOpenError(string channel, int hr)
	{
		switch ((uint)hr)
		{
		case 2147942402u:
		case 2147943460u:
			return "PawnIO 内核驱动未启动或未安装 (0x80070002)：请安装官方 PawnIO 驱动（pawnio.eu）后重启电脑，或检查杀毒软件拦截";
		case 2147942405u:
			return "PawnIO 内核驱动访问被拒绝 (0x80070005)：请确认 MaxTool 硬件服务运行正常并检查安全软件拦截";
		case 2147943675u:
			return "PawnIO 驱动被 Windows 易受攻击驱动程序阻止列表 / 内存完整性拦截 (0x800704FB)：请更新至最新版官方 PawnIO（pawnio.eu）或检查 Windows 安全中心「内核隔离」";
		case 2147942977u:
			return "PawnIO 驱动签名校验未通过 (0x80070241)：请前往 pawnio.eu 安装最新官方签名版本并重启电脑";
		case 2147943458u:
			return "PawnIO 驱动服务已被系统禁用 (0x80070422)：请重新运行官方 PawnIO 安装程序修复驱动服务";
		default:
			return $"pawnio_open({channel}) 失败 (0x{hr:X8})：请确认已安装最新版官方 PawnIO 驱动（pawnio.eu）并检查内核隔离/杀毒软件拦截";
		}
	}

	private static string? ResolvePawnIoLibPath()
	{
		if (!File.Exists("C:\\Program Files\\PawnIO\\PawnIOLib.dll"))
		{
			return null;
		}
		try
		{
			string text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaxTool", "pawnio");
			Directory.CreateDirectory(text);
			string text2 = Path.Combine(text, "PawnIOLib.dll");
			FileInfo fileInfo = new FileInfo("C:\\Program Files\\PawnIO\\PawnIOLib.dll");
			FileInfo? fileInfo2 = (File.Exists(text2) ? new FileInfo(text2) : null);
			if (fileInfo2 == null || fileInfo2.Length != fileInfo.Length || fileInfo2.LastWriteTimeUtc < fileInfo.LastWriteTimeUtc)
			{
				File.Copy("C:\\Program Files\\PawnIO\\PawnIOLib.dll", text2, overwrite: true);
			}
			return text2;
		}
		catch
		{
			return "C:\\Program Files\\PawnIO\\PawnIOLib.dll";
		}
	}

	private static string BiosText(RegistryKey? biosKey, string valueName)
	{
		return ((biosKey?.GetValue(valueName) as string) ?? string.Empty).Trim();
	}

	private static string ReadDmiBoardLabel()
	{
		try
		{
			using RegistryKey? biosKey = Registry.LocalMachine.OpenSubKey("HARDWARE\\DESCRIPTION\\System\\BIOS");
			string value = BiosText(biosKey, "SystemManufacturer");
			string value2 = BiosText(biosKey, "SystemProductName");
			string value3 = BiosText(biosKey, "BaseBoardProduct");
			return $"{value} {value3} {value2}".Trim();
		}
		catch
		{
			return string.Empty;
		}
	}

	private static string ReadCpuVendorLabel()
	{
		try
		{
			using RegistryKey? biosKey = Registry.LocalMachine.OpenSubKey("HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0");
			string text = BiosText(biosKey, "Identifier") + " " + BiosText(biosKey, "ProcessorNameString");
			if (text.Contains("AuthenticAMD", StringComparison.OrdinalIgnoreCase) || text.Contains("AMD", StringComparison.OrdinalIgnoreCase))
			{
				return "AMD";
			}
			if (text.Contains("GenuineIntel", StringComparison.OrdinalIgnoreCase) || text.Contains("Intel", StringComparison.OrdinalIgnoreCase))
			{
				return "Intel";
			}
			if (text.Contains("ARM", StringComparison.OrdinalIgnoreCase) || text.Contains("Qualcomm", StringComparison.OrdinalIgnoreCase))
			{
				return "ARM";
			}
		}
		catch
		{
		}
		return string.Empty;
	}

	internal static bool IsSupportedGpdEcBoard(string dmi)
	{
		if (string.IsNullOrWhiteSpace(dmi) || !dmi.Contains("GPD", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		GpdBoardEcSpec? gpdBoardEcSpec = GpdBoardHardwareCatalog.Match("GPD", dmi, dmi);
		if ((object?)gpdBoardEcSpec != null)
		{
			return gpdBoardEcSpec.ControlLevel == GpdEcControlLevel.VerifiedReadWrite;
		}
		return false;
	}

	internal static bool IsSupportedGpdChargeLimitBoard(string dmi)
	{
		if (string.IsNullOrWhiteSpace(dmi) || !dmi.Contains("GPD", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		string[] chargeLimitBoards = ChargeLimitBoards;
		foreach (string value in chargeLimitBoards)
		{
			if (dmi.Contains(value, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		return false;
	}

	internal static int ClampGpdChargeLimitPercent(int percent)
	{
		return Math.Clamp(percent, 60, 100);
	}

	public (bool Ok, int AppliedPercent, byte Readback, string? Error) SetGpdChargeLimit(bool enabled, int percent)
	{
		int num = (enabled ? ClampGpdChargeLimitPercent(percent) : 100);
		byte b = (byte)num;
		lock (_hwLock)
		{
			_resumeChargeHeld = false;
			if (!IsSupportedGpdChargeLimitBoard(_dmiBoard))
			{
				return (Ok: false, AppliedPercent: num, Readback: 0, Error: "当前主板 [" + _dmiBoard + "] 不在 GPD 充电上限支持白名单内");
			}
			TryEnsurePawnIoReadyLocked();
			if (!_ecReady || _ecHandle == 0)
			{
				return (Ok: false, AppliedPercent: num, Readback: 0, Error: "EC 硬件通道尚未就绪，请确认 PawnIO 驱动已安装且以管理员权限运行");
			}
			byte readback;
			bool flag = AttemptChargeLimitWrite(b, out readback);
			if (!flag)
			{
				ReinitializeEcHandleLocked();
				if (_ecReady && _ecHandle != 0)
				{
					flag = AttemptChargeLimitWrite(b, out readback);
				}
			}
			if (!flag)
			{
				return (Ok: false, AppliedPercent: num, Readback: readback, Error: (!WindowsOptimizePower.ReadableSystemBattery()) ? "未确认电池在场，已停止充电上限请求。" : $"写入 GPD EC[0x041D]={b} 后回读不符（回读值={readback}）");
			}
			_controlFailures.Remove("充电上限");
			_chargeLimitEnabled = enabled;
			_chargeLimitTargetPercent = b;
			_lastChargeLimitReconcileUtc = DateTime.UtcNow;
			_chargeLimitForceReapplyAfterResume = false;
			return (Ok: true, AppliedPercent: num, Readback: readback, Error: null);
		}
	}

	private bool AttemptChargeLimitWrite(byte wanted, out byte readback)
	{
		bool ok = false;
		byte seen = 0;
		WithNamedMutex("Global\\Access_ISABUS.HTP.Method", delegate
		{
			(ok, seen) = WriteAndVerifyChargeLimitLocked(wanted);
		});
		readback = seen;
		return ok;
	}

	public (bool Ok, byte CurrentValue) ReadGpdChargeLimit()
	{
		lock (_hwLock)
		{
			if (!IsSupportedGpdChargeLimitBoard(_dmiBoard))
			{
				return (Ok: false, CurrentValue: 0);
			}
			TryEnsurePawnIoReadyLocked();
			if (!_ecReady || _ecHandle == 0)
			{
				return (Ok: false, CurrentValue: 0);
			}
			byte value = 0;
			WithNamedMutex("Global\\Access_ISABUS.HTP.Method", delegate
			{
				value = EcReadByte(1053);
			});
			return (Ok: value >= 50 && value <= 100, CurrentValue: value);
		}
	}

	private (bool Ok, byte Readback) WriteAndVerifyChargeLimitLocked(byte targetByte)
	{
		if (!WindowsOptimizePower.ReadableSystemBattery())
		{
			return (Ok: false, Readback: 0);
		}
		bool num = EcWriteByte(1053, targetByte);
		byte b = EcReadByte(1053);
		if (num && b == targetByte)
		{
			return (Ok: true, Readback: b);
		}
		if (!WindowsOptimizePower.ReadableSystemBattery() || _pawnExecute == null || _ecHandle == 0)
		{
			return (Ok: false, Readback: b);
		}
		EmitPort(78, 135);
		EmitPort(78, 135);
		AddressEcRegister(1053);
		EmitPort(79, targetByte);
		AddressEcRegister(1053);
		b = SamplePort(79);
		EmitPort(78, 170);
		_pawnExecute(_ecHandle, "ioctl_select_slot", new ulong[1] { 1uL }, 1u, Array.Empty<ulong>(), 0u, out var _);
		return (Ok: b == targetByte, Readback: b);
	}

	private void EmitPort(ushort port, byte value)
	{
		if (_pawnExecute != null && _ecHandle != 0)
		{
			_pawnExecute(_ecHandle, "ioctl_pio_outb", new ulong[2] { port, value }, 2u, Array.Empty<ulong>(), 0u, out var _);
		}
	}

	private byte SamplePort(ushort port)
	{
		if (_pawnExecute == null || _ecHandle == 0)
		{
			return 0;
		}
		ulong[] array = new ulong[1];
		if (_pawnExecute(_ecHandle, "ioctl_pio_inb", new ulong[1] { port }, 1u, array, 1u, out var _) < 0)
		{
			return 0;
		}
		return (byte)(array[0] & 0xFF);
	}

	private void AddressEcRegister(ushort addr)
	{
		EmitPort(78, 46);
		EmitPort(79, 17);
		EmitPort(78, 47);
		EmitPort(79, (byte)(addr >> 8));
		EmitPort(78, 46);
		EmitPort(79, 16);
		EmitPort(78, 47);
		EmitPort(79, (byte)(addr & 0xFFu));
		EmitPort(78, 46);
		EmitPort(79, 18);
		EmitPort(78, 47);
	}

	private static (string Mfg, string Prod, string Board, string BoardVer, string BiosVer) ReadDmiBiosDetails()
	{
		try
		{
			using RegistryKey? biosKey = Registry.LocalMachine.OpenSubKey("HARDWARE\\DESCRIPTION\\System\\BIOS");
			return (Mfg: BiosText(biosKey, "SystemManufacturer"), Prod: BiosText(biosKey, "SystemProductName"), Board: BiosText(biosKey, "BaseBoardProduct"), BoardVer: BiosText(biosKey, "BaseBoardVersion"), BiosVer: BiosText(biosKey, "BIOSVersion"));
		}
		catch
		{
			return (Mfg: "", Prod: "", Board: "", BoardVer: "", BiosVer: "");
		}
	}

	private HardwareEcProbeSnapshot RunReadOnlyEcProbeLocked()
	{
		(string Mfg, string Prod, string Board, string BoardVer, string BiosVer) tuple = ReadDmiBiosDetails();
		string item = tuple.Mfg;
		string item2 = tuple.Prod;
		string item3 = tuple.Board;
		string item4 = tuple.BoardVer;
		GpdBoardEcSpec? spec = GpdBoardHardwareCatalog.Match(item, item2, item3, item4);
		HardwareEcProbeSnapshot snap = new HardwareEcProbeSnapshot
		{
			ZeroWriteGuaranteed = true
		};
		if ((object?)spec == null)
		{
			snap.ControlLevel = "Unsupported";
			snap.Note = "当前主板尚未收录于 GPD EC 机型表，已跳过 EC 端口访问（纯 DMI/HID/SMU 诊断安全收集完成）。";
			return snap;
		}
		FillProbeIdentity(snap, spec);
		if (!_pawnIoInstalled || _pawnOpen == null || _pawnLoad == null || _pawnExecute == null || _pawnClose == null)
		{
			snap.Note = "PawnIO 驱动未就绪，未能执行 EC 只读探测。";
			return snap;
		}
		nint probeHandle = 0;
		bool ownsHandle = false;
		try
		{
			if (spec.ControlLevel == GpdEcControlLevel.VerifiedReadWrite && _ecReady && _ecHandle != 0)
			{
				probeHandle = _ecHandle;
			}
			else
			{
				string path = Path.Combine(AppContext.BaseDirectory, "Assets", "PawnIO", "LpcIO.bin");
				if (!File.Exists(path))
				{
					snap.Note = "未找到 LpcIO.bin 模块，跳过 EC 只读探测。";
					return snap;
				}
				byte[] array = File.ReadAllBytes(path);
				int num = _pawnOpen(out probeHandle);
				if (num < 0 || probeHandle == 0)
				{
					snap.Note = FormatPawnIoOpenError("EC-Probe", num);
					return snap;
				}
				ownsHandle = true;
				num = _pawnLoad(probeHandle, array, (nuint)array.Length);
				if (num < 0)
				{
					snap.Note = $"加载 LpcIO.bin 失败 (0x{num:X8})";
					return snap;
				}
			}
			snap.Attempted = true;
			WithNamedMutex("Global\\Access_ISABUS.HTP.Method", delegate
			{
				SampleEcRegisters(snap, spec, probeHandle, ownsHandle);
			});
		}
		catch (Exception ex)
		{
			snap.Note = "EC 只读探针异常: " + ex.Message;
		}
		finally
		{
			if (ownsHandle && probeHandle != 0)
			{
				try
				{
					_pawnClose(probeHandle);
				}
				catch
				{
				}
			}
		}
		return snap;
	}

	private static void FillProbeIdentity(HardwareEcProbeSnapshot snap, GpdBoardEcSpec spec)
	{
		snap.ControlLevel = spec.ControlLevel.ToString();
		snap.MatchedModelId = spec.ModelId;
		snap.MatchedModelName = spec.DisplayName;
		snap.EcFamily = spec.EcFamily.ToString();
		snap.LpcIoSlot = spec.LpcIoSlot;
		snap.Ports = $"0x{spec.AddrPort:X2}/0x{spec.DataPort:X2}";
		snap.ManualEnableRegHex = $"0x{spec.ManualEnableReg:X4}";
		snap.PwmWriteRegHex = $"0x{spec.PwmWriteReg:X4}";
		snap.PwmMax = spec.PwmMax;
	}

	private void SampleEcRegisters(HardwareEcProbeSnapshot snap, GpdBoardEcSpec spec, nint probeHandle, bool ownsHandle)
	{
		if (ownsHandle)
		{
			ulong[] inBuf = new ulong[1] { (ulong)spec.LpcIoSlot };
			nuint returnSize;
			if (_pawnExecute == null) throw new InvalidOperationException("Fan controller not ready.");
			int num = _pawnExecute(probeHandle, "ioctl_select_slot", inBuf, 1u, Array.Empty<ulong>(), 0u, out returnSize);
			if (num < 0)
			{
				snap.Note = $"LpcIO 选择端口槽位 {spec.LpcIoSlot} ({snap.Ports}) 失败 (0x{num:X8})";
				return;
			}
		}
		byte value = SuperIoInFromHandle(probeHandle, 32);
		byte value2 = SuperIoInFromHandle(probeHandle, 33);
		snap.SuperIoChipIdHex = $"0x{value:X2}{value2:X2}";
		byte b = EcReadByteFromHandle(probeHandle, spec.RpmReg);
		byte b2 = EcReadByteFromHandle(probeHandle, (ushort)(spec.RpmReg + 1));
		int num2 = (b << 8) | b2;
		snap.RpmRawHex = $"0x{b:X2}{b2:X2}";
		snap.ObservedRpm = ((num2 >= 0 && num2 <= 15000) ? num2 : 0);
		snap.ManualEnableValHex = $"0x{EcReadByteFromHandle(probeHandle, spec.ManualEnableReg):X2}";
		snap.PwmWriteValHex = $"0x{EcReadByteFromHandle(probeHandle, spec.PwmWriteReg):X2}";
		if (spec.DualFan)
		{
			snap.PwmWrite2ValHex = $"0x{EcReadByteFromHandle(probeHandle, (ushort)(spec.PwmWriteReg + 1)):X2}";
		}
		if (spec.HasWm2PwmCtrRegs)
		{
			byte value3 = EcReadByteFromHandle(probeHandle, 6209);
			byte value4 = EcReadByteFromHandle(probeHandle, 6210);
			byte value5 = EcReadByteFromHandle(probeHandle, 6211);
			snap.Wm2PwmCtrHex = $"0x{value3:X2},0x{value4:X2},0x{value5:X2}";
		}
		snap.ReadSucceeded = true;
		snap.Note = ((spec.ControlLevel == GpdEcControlLevel.VerifiedReadWrite) ? "已验证主板（支持完整读写温控）；本次探针仅执行只读采样。" : "只读探针采样成功（零写入保障，BIOS 自动温控未受任何影响）。欢迎提交本报告以验证并解锁正式温控。");
	}

	internal static void WithNamedMutex(string name, Action action)
	{
		Mutex? mutex = null;
		bool flag = false;
		try
		{
			mutex = new Mutex(initiallyOwned: false, name);
			try
			{
				flag = mutex.WaitOne(350);
			}
			catch (AbandonedMutexException)
			{
				flag = true;
			}
			if (!flag)
			{
				throw new System.TimeoutException("硬件总线忙，请稍后重试。");
			}
			action();
		}
		finally
		{
			if (flag && mutex != null)
			{
				try
				{
					mutex.ReleaseMutex();
				}
				catch
				{
				}
			}
			mutex?.Dispose();
		}
	}

	private void SetEpochPreference(bool requested)
	{
		lock (_epochSubscriptionGate)
		{
			if (requested)
			{
				CancellationTokenSource? cts = _cts;
				if (cts != null && !cts.IsCancellationRequested)
				{
					if (_epochSubscription == null)
					{
						string status;
						ModernStandbyEpoch? epochSubscription = ModernStandbyEpoch.Subscribe(OnVerifiedEpoch, out status);
						_epochSubscription = epochSubscription;
						bool flag = status != "listening";
						if (!flag)
						{
							string epochStatus = _epochStatus;
							flag = ((epochStatus == "off" || epochStatus == "signal-unverified") ? true : false);
						}
						if (flag)
						{
							_epochStatus = status;
						}
					}
					return;
				}
			}
			_epochSubscription?.Dispose();
			_epochSubscription = null;
			_epochStatus = "off";
		}
	}

	private void OnVerifiedEpoch(bool entered)
	{
		lock (_hwLock)
		{
			if (!entered)
			{
				Interlocked.Exchange(ref _epochParked, null)?.TrySetResult();
				_tdpWriteContext.Invalidate();
				_lastSmuCpuTempC = 0;
				_epochStatus = "listening";
				return;
			}
			CancellationTokenSource? cts = _cts;
			if (cts == null || cts.IsCancellationRequested || EpochParked)
			{
				return;
			}
			_asusFanThermal.Invalidate();
					_fanRange.Interrupt("进入 S0 低功耗区间", forceAuto: true);
			bool flag = _appliedFanPwm != 0 || _externalFanActive || _fanReleasePending || _fanMode != "auto";
			if (flag && !_fanController.IsSuspended)
			{
				bool released = false;
				if (HasFanControlHardwareLocked())
				{
					try
					{
						WithNamedMutex("Global\\Access_ISABUS.HTP.Method", delegate
						{
							released = ReleaseFanToAutoLocked(_fanMode, forceWrite: true);
						});
					}
					catch (Exception ex)
					{
						NoteControlCycleFailure("S0 风扇礼让失败", ex);
					}
				}
				if (!released || _fanAutoEvidence != "auto-bit-readback")
				{
					_epochStatus = "fan-release-unverified";
					return;
				}
			}
			else if (flag && _fanController.IsSuspended && (_appliedFanPwm != 0 || _fanReleasePending || _externalFanActive))
			{
				_epochStatus = "fan-release-unverified";
				return;
			}
			_lastSmuCpuTempC = 0;
			_tdpWriteContext.Invalidate();
			Volatile.Write(ref _epochParked, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
			_epochStatus = "yielding";
		}
	}

	private static void WriteFanDebug(string line)
	{
		if (!line.Contains("fail", StringComparison.OrdinalIgnoreCase) && !line.Contains("err", StringComparison.OrdinalIgnoreCase) && Environment.GetEnvironmentVariable("MAXTOOL_DEBUG_FAN") != "1")
		{
			return;
		}
		try
		{
			FanDebugQueue.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff") + " " + line);
			if (Interlocked.CompareExchange(ref FanDebugFlushing, 1, 0) != 0)
			{
				return;
			}
			Task.Run(delegate
			{
				try
				{
					string fanDebugPath = FanDebugPath;
					string? directoryName = Path.GetDirectoryName(fanDebugPath);
					if (!string.IsNullOrEmpty(directoryName))
					{
						Directory.CreateDirectory(directoryName);
					}
					lock (FanDebugLock)
					{
						FileInfo fileInfo = new FileInfo(fanDebugPath);
						if (fileInfo.Exists && fileInfo.Length > 524288)
						{
							string text = fanDebugPath + ".1";
							try
							{
								File.Delete(text);
							}
							catch
							{
							}
							try
							{
								File.Move(fanDebugPath, text);
							}
							catch
							{
							}
							FanDebugHeaderWritten = false;
						}
						StringBuilder stringBuilder = new StringBuilder();
						if (!FanDebugHeaderWritten)
						{
							FanDebugHeaderWritten = true;
							stringBuilder.Append("# fan-debug v1 pid=").Append(Environment.ProcessId).Append(" exe=")
								.Append(AppContext.BaseDirectory)
								.AppendLine();
						}
						string? result;
						while (FanDebugQueue.TryDequeue(out result))
						{
							stringBuilder.AppendLine(result);
						}
						if (stringBuilder.Length > 0)
						{
							File.AppendAllText(fanDebugPath, stringBuilder.ToString(), Encoding.UTF8);
						}
					}
				}
				catch
				{
				}
				finally
				{
					Volatile.Write(ref FanDebugFlushing, 0);
				}
			});
		}
		catch
		{
		}
	}

	private static string NormalizeFanMode(string mode)
	{
		switch (mode.Trim().ToLowerInvariant())
		{
		case "auto":
			return "auto";
		case "manual":
			return "manual";
		case "curve":
			return "curve";
		case "silent":
		case "balanced":
			return "curve";
		case "turbo":
			return "manual";
		default:
			return "auto";
		}
	}

	private bool ApplyFanModeLocked(string mode, int manualPct, int tempC, bool forceWrite = false)
	{
		string text = mode.Trim().ToLowerInvariant();
		string fanMode = _fanMode;
		_fanMode = NormalizeFanMode(text);
		_manualFanPercent = ((text == "turbo") ? 100 : Math.Clamp(manualPct, 0, 100));
		if (_fanMode == "auto")
		{
			_fanMode = fanMode;
			if (!ReleaseFanToAutoLocked(fanMode, forceWrite, releaseExternal: false))
			{
				return false;
			}
			_fanMode = "auto";
			return true;
		}
		DateTime utcNow = DateTime.UtcNow;
		if (tempC < 98 && !forceWrite && fanMode == _fanMode && utcNow - _lastApplyCallUtc < FanApplyDebounce)
		{
			return true;
		}
		_lastApplyCallUtc = utcNow;
		int baseTargetPct = ((_fanMode == "manual") ? _manualFanPercent : FanCurveEvaluator.EvaluateRaw(tempC, _activeCurvePoints));
		ThermalProtectionResult thermalProtectionResult = _thermalProtection.Evaluate(utcNow, tempC, baseTargetPct);
		int num = thermalProtectionResult.TargetPct;
		bool ramping = false;
		bool rampingDown = false;
		if (_fanMode == "curve" && _fanRiseDelaySeconds > 0 && !forceWrite && fanMode == _fanMode && _lastWrittenPct >= 0)
		{
			int num2 = num;
			num = _fanRiseDelay.Evaluate(utcNow, _lastWrittenPct, num2, tempC, _fanRiseDelaySeconds, thermalProtectionResult.BypassSmoothing);
			ramping = num < num2 && num > _lastWrittenPct;
			rampingDown = num > num2 && num < _lastWrittenPct;
		}
		else if (forceWrite || fanMode != _fanMode)
		{
			_fanRiseDelay.Reset();
		}
		num = ApplyFanWriteGate(fanMode, num, tempC, utcNow, forceWrite, ramping, rampingDown, thermalProtectionResult.ProtectionActive);
		bool flag = ResolveFanPwmChannel() == FanPwmChannelKind.BrandApi;
		int num3 = (flag ? 100 : ResolveFanPwmMaxLocked());
		int min = ((!flag) ? 1 : 0);
		byte b = (byte)Math.Clamp((int)Math.Round((double)num / 100.0 * (double)num3), min, num3);
		(byte A, byte B) tuple = ReadFanPwmLocked();
		byte item = tuple.A;
		byte item2 = tuple.B;
		bool flag2 = !forceWrite && !IsFanPwmMatchingLocked(b, item, item2);
		bool flag3 = forceWrite || flag2 || fanMode != _fanMode || _appliedFanPwm != b || (!flag && utcNow - _lastEcPwmWriteUtc >= FanForcedRefreshInterval);
		byte rbA = item;
		byte rbB = item2;
		bool flag4 = false;
		int lastWrittenPct = _lastWrittenPct;
		if (flag3)
		{
			bool num4 = WriteFanPwmAndVerifyLocked(b, out rbA, out rbB);
			flag4 = true;
			if (!num4)
			{
				WriteFanDebug("{\"evt\":\"writefail\",\"smu\":" + _lastSmuCpuTempC + ",\"used\":" + tempC + ",\"pct\":" + num + ",\"pwm\":" + b + ",\"rbA\":" + rbA + ",\"rbB\":" + rbB + ",\"rpm\":" + _lastFanRpm + ",\"rpm2\":" + _lastFan2Rpm + ",\"mode\":\"" + _fanMode + "\",\"force\":" + (forceWrite ? "1" : "0") + ",\"reason\":\"" + _fanDebugReason + "\"}");
				return false;
			}
			_fanReleasePending = false;
			_fanAutoEvidence = "not-auto";
			_appliedFanPwm = b;
			_lastEcPwmWriteUtc = DateTime.UtcNow;
			bool num5 = forceWrite || fanMode != _fanMode || lastWrittenPct < 0 || num != lastWrittenPct;
			_lastWrittenPct = num;
			if (num5)
			{
				_lastWrittenTempC = tempC;
			}
		}
		if (flag)
		{
			_readDuty = null; // OEM command acknowledgement is not a duty-cycle measurement.
			_readDutyAt = DateTime.MinValue;
		}
		else if (ResolveFanPwmChannel() != FanPwmChannelKind.LatchedSingle && num3 > 0 && rbA > 0 && rbA <= num3 && !flag3)
		{
			_readDuty = (int)Math.Round((double)(int)rbA * 100.0 / (double)num3);
			_readDutyAt = DateTime.UtcNow;
		}
		if (!ApplyExternalFanTargetLocked(_externalFanMode, _externalFanPercent, b, out var wrote, out var readBack))
		{
			WriteFanDebug("extfail mode=" + _externalFanMode + " pct=" + _externalFanPercent + " rb=" + readBack);
			return false;
		}
		if (wrote)
		{
			_lastEcPwmWriteUtc = DateTime.UtcNow;
		}
		if (forceWrite || flag2 || num != _lastFanDebugPct || !string.Equals(_fanMode, _lastFanDebugMode, StringComparison.Ordinal) || utcNow - _lastFanDebugTickUtc >= TimeSpan.FromSeconds(60.0))
		{
			_lastFanDebugTickUtc = utcNow;
			_lastFanDebugPct = num;
			_lastFanDebugMode = _fanMode;
			WriteFanDebug("{\"evt\":\"tick\",\"smu\":" + _lastSmuCpuTempC + ",\"used\":" + tempC + ",\"pct\":" + num + ",\"pwm\":" + b + ",\"rbA\":" + rbA + ",\"rbB\":" + rbB + ",\"rpm\":" + _lastFanRpm + ",\"rpm2\":" + _lastFan2Rpm + ",\"mode\":\"" + _fanMode + "\",\"wrote\":" + (flag4 ? "1" : "0") + ",\"force\":" + (forceWrite ? "1" : "0") + ",\"drift\":" + (flag2 ? "1" : "0") + ",\"reason\":\"" + _fanDebugReason + "\",\"fg\":\"" + ForegroundProcessName() + "\"}");
		}
		return true;
	}

	private bool ReleaseFanToAutoLocked(string previousMode, bool forceWrite, bool releaseExternal = true)
	{
		string extMode = (releaseExternal ? "off" : _externalFanMode);
		bool wrote;
		byte readBack;
		if (!_fanReleasePending && !forceWrite && previousMode == "auto" && _appliedFanPwm == 0)
		{
			return ApplyExternalFanTargetLocked(extMode, _externalFanPercent, 0, out wrote, out readBack);
		}
		_fanReleasePending = true;
		_fanAutoEvidence = "pending";
		bool flag = ResolveFanPwmChannel() == FanPwmChannelKind.BrandApi;
		_fanAutoEvidence = FanAutoProof.Release(WriteFanAutoLocked, () => ApplyExternalFanTargetLocked(extMode, _externalFanPercent, 0, out var _, out var _), flag ? null : new Func<bool>(IsFanInAutoLocked));
		if (_fanAutoEvidence == "pending")
		{
			return false;
		}
		_fanReleasePending = false;
		_appliedFanPwm = 0;
		_lastWrittenPct = -1;
		_fanFallCandidateSinceUtc = DateTime.MinValue;
		_fanRiseDelay.Reset();
		_thermalProtection.Reset();
		_lastFanDebugMode = "auto";
		_lastFanDebugPct = -1;
		_lastEcPwmWriteUtc = DateTime.UtcNow;
		return true;
	}

	private int ApplyFanWriteGate(string previousMode, int targetPct, int tempC, DateTime now, bool forceWrite, bool ramping, bool rampingDown = false, bool thermalCritical = false)
	{
		if (forceWrite || previousMode != _fanMode || _lastWrittenPct < 0)
		{
			_fanFallCandidateSinceUtc = DateTime.MinValue;
			return targetPct;
		}
		int num = targetPct - _lastWrittenPct;
		double num2 = tempC - _lastWrittenTempC;
		bool flag = thermalCritical || tempC >= 100 || num2 >= 3.0;
		bool smoothCurveActive = _fanMode == "curve" && _fanRiseDelaySeconds > 0;
		bool flag2;
		if (num > 0)
		{
			_fanFallCandidateSinceUtc = DateTime.MinValue;
			flag2 = ramping || flag || num2 >= 1.0 || num >= 5;
		}
		else if (num < 0)
		{
			bool flag3 = targetPct <= 0 && num2 <= -1.0;
			if (rampingDown || smoothCurveActive)
			{
				if (!rampingDown && !(num2 <= -1.0 || -num >= 3 || flag3))
				{
					_fanFallCandidateSinceUtc = DateTime.MinValue;
					flag2 = false;
				}
				else
				{
					if (_fanFallCandidateSinceUtc == DateTime.MinValue)
					{
						_fanFallCandidateSinceUtc = now;
					}
					flag2 = rampingDown || now - _fanFallCandidateSinceUtc >= TimeSpan.FromSeconds(1.2);
				}
			}
			else if (!(num2 <= -2.0 || -num >= 7 || flag3))
			{
				_fanFallCandidateSinceUtc = DateTime.MinValue;
				flag2 = false;
			}
			else
			{
				if (_fanFallCandidateSinceUtc == DateTime.MinValue)
				{
					_fanFallCandidateSinceUtc = now;
				}
				flag2 = now - _fanFallCandidateSinceUtc >= FanFallHoldDuration;
			}
		}
		else
		{
			_fanFallCandidateSinceUtc = DateTime.MinValue;
			flag2 = true;
		}
		TimeSpan minInterval = ((ramping || rampingDown) ? TimeSpan.FromMilliseconds(500.0) : FanMinWriteInterval);
		if (flag2 && now - _lastEcPwmWriteUtc < minInterval && !flag)
		{
			flag2 = Math.Abs(num) >= 40;
		}
		if (!flag2)
		{
			return _lastWrittenPct;
		}
		int maxFallStep = (smoothCurveActive ? 6 : 15);
		int num3 = (flag ? num : Math.Clamp(num, -maxFallStep, 40));
		if (num < 0 && !rampingDown && !smoothCurveActive)
		{
			_fanFallCandidateSinceUtc = DateTime.MinValue;
		}
		return _lastWrittenPct + num3;
	}

	private FanPwmChannelKind ResolveFanPwmChannel()
	{
		if (_brandBackend.IsReady)
		{
			return FanPwmChannelKind.BrandApi;
		}
		GpdBoardEcSpec? ecBoardSpec = _ecBoardSpec;
		if ((object?)ecBoardSpec == null)
		{
			HandheldDeviceSpec? handheldSpec = _handheldSpec;
			if ((object?)handheldSpec != null && handheldSpec.FanBackend == HandheldFanBackendKind.GenericPawnIoSuperIo)
			{
				return FanPwmChannelKind.SuperIo;
			}
		}
		if ((object?)ecBoardSpec == null || ecBoardSpec.EcFamily == GpdEcFamily.Win5DualFan)
		{
			return FanPwmChannelKind.DualEc;
		}
		if (ecBoardSpec.EcFamily != GpdEcFamily.WinMax2)
		{
			return FanPwmChannelKind.Single;
		}
		return FanPwmChannelKind.LatchedSingle;
	}

	private int ResolveFanPwmMaxLocked()
	{
		GpdBoardEcSpec? ecBoardSpec = _ecBoardSpec;
		if ((object?)ecBoardSpec != null)
		{
			return ecBoardSpec.PwmMax;
		}
		HandheldDeviceSpec? handheldSpec = _handheldSpec;
		if ((object?)handheldSpec == null || handheldSpec.SpeedMax <= 0)
		{
			return 244;
		}
		return handheldSpec.SpeedMax;
	}

	private void SampleFanRpmsLocked()
	{
		(int?, int?) tuple = SampleRpmEvidence();
		_readRpm1 = tuple.Item1;
		_readRpm2 = tuple.Item2;
		_readRpmAt = DateTime.UtcNow;
		_lastFanRpm = tuple.Item1.GetValueOrDefault();
		_lastFan2Rpm = tuple.Item2.GetValueOrDefault();
	}

	internal int ComputeAppliedFanPercentLocked()
	{
		if (_fanMode == "auto" || _appliedFanPwm <= 0)
		{
			return 0;
		}
		int lastWrittenPct = _lastWrittenPct;
		if (lastWrittenPct >= 0 && lastWrittenPct <= 100)
		{
			return _lastWrittenPct;
		}
		int num = ((ResolveFanPwmChannel() == FanPwmChannelKind.BrandApi) ? 100 : ResolveFanPwmMaxLocked());
		if (num <= 0)
		{
			return 0;
		}
		return Math.Clamp((int)Math.Round((double)_appliedFanPwm * 100.0 / (double)num), 0, 100);
	}

	private (int Fan1Rpm, int Fan2Rpm) ReadFanRpmPairInternal()
	{
		(int?, int?) tuple = SampleRpmEvidence();
		return (Fan1Rpm: tuple.Item1.GetValueOrDefault(), Fan2Rpm: tuple.Item2.GetValueOrDefault());
	}

	private (int? First, int? Second) SampleRpmEvidence()
	{
		if (_brandBackend.IsReady)
		{
			var (num, num2) = _brandBackend.ReadDualFanRpms();
			return (First: (num > 0 && num <= 20000) ? new int?(num) : null, Second: (num2 > 0 && num2 <= 20000) ? new int?(num2) : null);
		}
		if ((object?)_ecBoardSpec == null)
		{
			HandheldDeviceSpec? handheldSpec = _handheldSpec;
			if ((object?)handheldSpec != null && handheldSpec.FanBackend == HandheldFanBackendKind.GenericPawnIoSuperIo)
			{
				if (handheldSpec.RpmReg == 0)
				{
					return (First: null, Second: null);
				}
				if (handheldSpec.RpmReg == 536)
				{
					return (First: ReadPair(handheldSpec.RpmReg), Second: null);
				}
				byte value;
				return (First: TryReadFanByte(handheldSpec.RpmReg, out value) ? new int?(value * 40) : null, Second: null);
			}
		}
		int? item = ReadPair(_ecBoardSpec?.RpmReg ?? 1144);
		GpdBoardEcSpec? ecBoardSpec = _ecBoardSpec;
		return (First: item, Second: ((object?)ecBoardSpec != null && ecBoardSpec.EcFamily == GpdEcFamily.Win5DualFan && ecBoardSpec.DualFan && ecBoardSpec.RpmReg == 1144) ? ReadPair(1142) : null);
		int? ReadPair(ushort reg)
		{
			if (!TryReadFanByte(reg, out var value2) || !TryReadFanByte((ushort)(reg + 1), out var value3))
			{
				return null;
			}
			int num3 = (value2 << 8) | value3;
			if (num3 > 12000)
			{
				return null;
			}
			return num3;
		}
	}

	private bool TryReadFanByte(ushort reg, out byte value)
	{
		value = 0;
		if (_pawnExecute == null || _ecHandle == 0 || !SuperIoOut(46, 17) || !SuperIoOut(47, (byte)(reg >> 8)) || !SuperIoOut(46, 16) || !SuperIoOut(47, (byte)reg) || !SuperIoOut(46, 18))
		{
			return false;
		}
		ulong[] array = new ulong[1];
		if (_pawnExecute(_ecHandle, "ioctl_superio_inb", new ulong[1] { 47uL }, 1u, array, 1u, out var returnSize) < 0 || returnSize == 0)
		{
			return false;
		}
		value = (byte)array[0];
		return true;
	}

	private int ReadFanRpmInternal()
	{
		return ReadFanRpmPairInternal().Fan1Rpm;
	}

	private int ReadSuperIoFanRpm(HandheldDeviceSpec spec)
	{
		if (spec.RpmReg == 0)
		{
			return 0;
		}
		if (spec.RpmReg == 536)
		{
			int num = (EcReadByte(536) << 8) | EcReadByte(537);
			if (num > 12000)
			{
				return 0;
			}
			return num;
		}
		byte b = EcReadByte(spec.RpmReg);
		if (b != 0)
		{
			return b * 40;
		}
		return 0;
	}

	private bool WriteFanAutoLocked()
	{
		switch (ResolveFanPwmChannel())
		{
		case FanPwmChannelKind.BrandApi:
			return _brandBackend.RestoreAutoFan();
		case FanPwmChannelKind.SuperIo:
		{
			HandheldDeviceSpec? handheldSpec = _handheldSpec;
			if (handheldSpec == null) return false;
			bool num2 = EcWriteByte(handheldSpec.EnableReg, handheldSpec.AutoVal);
			bool flag2 = handheldSpec.EnableReg2 == 0 || EcWriteByte(handheldSpec.EnableReg2, handheldSpec.AutoVal);
			return num2 && flag2;
		}
		case FanPwmChannelKind.DualEc:
		{
			bool num = EcWriteByte(1146, 0);
			bool flag = EcWriteByte(1147, 0);
			return num && flag;
		}
		case FanPwmChannelKind.LatchedSingle:
			return _ecBoardSpec != null && EcWriteByte(_ecBoardSpec.ManualEnableReg, 0);
		default:
			return _ecBoardSpec != null && EcWriteByte(_ecBoardSpec.PwmWriteReg, 0);
		}
	}

	private bool TryReadFanRegister(ushort address, out byte value)
	{
		value = 0;
		if (_pawnExecute == null || _ecHandle == 0 || !SuperIoOut(46, 17) || !SuperIoOut(47, (byte)(address >> 8)) || !SuperIoOut(46, 16) || !SuperIoOut(47, (byte)address) || !SuperIoOut(46, 18))
		{
			return false;
		}
		ulong[] array = new ulong[1];
		if (_pawnExecute(_ecHandle, "ioctl_superio_inb", new ulong[1] { 47uL }, 1u, array, 1u, out var returnSize) < 0 || returnSize == 0)
		{
			return false;
		}
		value = (byte)array[0];
		return true;
	}

	private bool FanRegisterEquals(ushort address, byte expected)
	{
		if (TryReadFanRegister(address, out var value))
		{
			return value == expected;
		}
		return false;
	}

	private bool IsFanInAutoLocked()
	{
		switch (ResolveFanPwmChannel())
		{
		case FanPwmChannelKind.BrandApi:
			return _appliedFanPwm == 0;
		case FanPwmChannelKind.SuperIo:
			if (_handheldSpec == null) return false;
			if (FanRegisterEquals(_handheldSpec.EnableReg, _handheldSpec.AutoVal))
			{
				if (_handheldSpec.EnableReg2 != 0)
				{
					return FanRegisterEquals(_handheldSpec.EnableReg2, _handheldSpec.AutoVal);
				}
				return true;
			}
			return false;
		case FanPwmChannelKind.DualEc:
		{
			bool flag = !BoardSupportsExternalFan || _externalFanMode == "independent" || (!_externalFanActive && FanRegisterEquals(1148, 0));
			return FanRegisterEquals(1146, 0) && FanRegisterEquals(1147, 0) && flag;
		}
		case FanPwmChannelKind.LatchedSingle:
			return _ecBoardSpec != null && FanRegisterEquals(_ecBoardSpec.ManualEnableReg, 0);
		default:
			return _ecBoardSpec != null && FanRegisterEquals(_ecBoardSpec.PwmWriteReg, 0);
		}
	}

	private (byte A, byte B) ReadFanPwmLocked()
	{
		switch (ResolveFanPwmChannel())
		{
		case FanPwmChannelKind.BrandApi:
		{
			byte num2 = (byte)Math.Clamp(_appliedFanPwm, 0, 100);
			return (A: num2, B: num2);
		}
		case FanPwmChannelKind.SuperIo:
		{
			HandheldDeviceSpec? handheldSpec = _handheldSpec;
			if (handheldSpec == null) throw new InvalidOperationException("Fan controller not ready.");
			byte b = EcReadByte(handheldSpec.SpeedReg);
			byte item = ((handheldSpec.SpeedReg2 != 0) ? EcReadByte(handheldSpec.SpeedReg2) : b);
			return (A: b, B: item);
		}
		case FanPwmChannelKind.DualEc:
			return (A: EcReadByte(1146), B: EcReadByte(1147));
		default:
		{
			if (_ecBoardSpec == null) throw new InvalidOperationException("Fan controller not ready.");
			byte num = EcReadByte(_ecBoardSpec.PwmWriteReg);
			return (A: num, B: num);
		}
		}
	}

	private bool IsFanPwmMatchingLocked(byte expectedPwm, byte curA, byte curB)
	{
		switch (ResolveFanPwmChannel())
		{
		case FanPwmChannelKind.BrandApi:
			return curA == expectedPwm;
		case FanPwmChannelKind.SuperIo:
		{
			HandheldDeviceSpec? handheldSpec = _handheldSpec;
			return handheldSpec != null && OemHardwareSafety.VerifyFanChannels(handheldSpec.EnableReg,handheldSpec.EnableReg2,
                handheldSpec.SpeedReg,handheldSpec.SpeedReg2,handheldSpec.EnableVal,expectedPwm,
                address => { bool ok=TryReadFanByte(address,out byte value); return(ok,value); });
		}
		case FanPwmChannelKind.DualEc:
			if (curA == expectedPwm)
			{
				return curB == expectedPwm;
			}
			return false;
		case FanPwmChannelKind.LatchedSingle:
			if (_ecBoardSpec == null) return false;
			if (EcReadByte(_ecBoardSpec.ManualEnableReg) == 1)
			{
				return curA == expectedPwm;
			}
			return false;
		default:
			return curA == expectedPwm;
		}
	}

	private bool WriteFanPwmAndVerifyLocked(byte pwm, out byte rbA, out byte rbB)
	{
		switch (ResolveFanPwmChannel())
		{
		case FanPwmChannelKind.BrandApi:
		{
			bool flag = _brandBackend.SetFanPercent(pwm);
			rbA = (byte)(flag ? pwm : 0);
			rbB = rbA;
			return flag;
		}
		case FanPwmChannelKind.SuperIo:
		{
			HandheldDeviceSpec? handheldSpec = _handheldSpec;
			if (handheldSpec == null) { rbA = rbB = 0; return false; }
			bool num4 = EcWriteByte(handheldSpec.EnableReg, handheldSpec.EnableVal);
			bool flag4 = handheldSpec.EnableReg2 == 0 || EcWriteByte(handheldSpec.EnableReg2, handheldSpec.EnableVal);
			bool flag5 = EcWriteByte(handheldSpec.SpeedReg, pwm);
			bool flag6 = handheldSpec.SpeedReg2 == 0 || EcWriteByte(handheldSpec.SpeedReg2, pwm);
			rbA = EcReadByte(handheldSpec.SpeedReg);
			rbB = ((handheldSpec.SpeedReg2 != 0) ? EcReadByte(handheldSpec.SpeedReg2) : rbA);
			return num4 && flag4 && flag5 && flag6 && IsFanPwmMatchingLocked(pwm, rbA, rbB);
		}
		case FanPwmChannelKind.DualEc:
		{
			bool num2 = EcWriteByte(1146, pwm);
			bool flag2 = EcWriteByte(1147, pwm);
			rbA = EcReadByte(1146);
			rbB = EcReadByte(1147);
			if (num2 && flag2 && rbA == pwm)
			{
				return rbB == pwm;
			}
			return false;
		}
		case FanPwmChannelKind.LatchedSingle:
		{
			GpdBoardEcSpec? ecBoardSpec2 = _ecBoardSpec;
			if (ecBoardSpec2 == null) { rbA = rbB = 0; return false; }
			bool num3 = EcWriteByte(ecBoardSpec2.ManualEnableReg, 1);
			bool flag3 = EcWriteByte(ecBoardSpec2.PwmWriteReg, pwm);
			rbA = EcReadByte(ecBoardSpec2.PwmWriteReg);
			rbB = EcReadByte(ecBoardSpec2.ManualEnableReg);
			if (num3 && flag3 && rbA == pwm)
			{
				return rbB == 1;
			}
			return false;
		}
		default:
		{
			GpdBoardEcSpec? ecBoardSpec = _ecBoardSpec;
			if (ecBoardSpec == null) { rbA = rbB = 0; return false; }
			bool num = EcWriteByte(ecBoardSpec.PwmWriteReg, pwm);
			rbA = EcReadByte(ecBoardSpec.PwmWriteReg);
			rbB = rbA;
			if (num)
			{
				return rbA == pwm;
			}
			return false;
		}
		}
	}

	private bool ApplyExternalFanTargetLocked(string mode, int percent, byte internalPwm, out bool wrote, out byte readBack)
	{
		wrote = false;
		readBack = 0;
		if (!BoardSupportsExternalFan)
		{
			_externalFanActive = false;
			return true;
		}
		int num = ResolveFanPwmMaxLocked();
		byte b = (byte)((mode == "independent") ? ((byte)Math.Clamp((int)Math.Round((double)Math.Clamp(percent, 0, 100) / 100.0 * (double)num), 1, num)) : ((mode == "follow") ? internalPwm : 0));
		if (TryReadFanRegister(1148, out var value) && value == b)
		{
			readBack = value;
			_externalFanActive = b != 0;
			return true;
		}
		bool flag = EcWriteByte(1148, b);
		bool flag2 = TryReadFanRegister(1148, out readBack);
		int num2;
		if (flag && flag2)
		{
			num2 = ((readBack == b) ? 1 : 0);
			if (num2 != 0)
			{
				_externalFanActive = b != 0;
			}
		}
		else
		{
			num2 = 0;
		}
		wrote = flag;
		return (byte)num2 != 0;
	}

	private FanRangeBench OpenFanCalibration()
	{
		FanPwmChannelKind channel = ResolveFanPwmChannel();
		HandheldDeviceSpec? handheldSpec = _handheldSpec;
		bool flag = (object?)handheldSpec != null && handheldSpec.FanBackend == HandheldFanBackendKind.GenericPawnIoSuperIo && handheldSpec.HasVerifiedFanWrite && handheldSpec.RpmReg > 0 && handheldSpec.SpeedReg2 == 0;
		GpdBoardEcSpec? ecBoardSpec = _ecBoardSpec;
		bool flag2 = (object?)ecBoardSpec != null && ecBoardSpec.ControlLevel == GpdEcControlLevel.VerifiedReadWrite && ecBoardSpec.RpmReg > 0;
		string mode;
		int manual;
		bool dual;
		int max;
		(int?, int?) tuple;
		bool flag3;
		if (!_fanController.IsSuspended)
		{
			CancellationTokenSource? cts = _cts;
			if (cts != null && !cts.IsCancellationRequested && HasFanControlHardwareLocked() && channel != 0 && (flag2 || flag))
			{
				mode = _fanMode;
				manual = _manualFanPercent;
				ecBoardSpec = _ecBoardSpec;
				dual = (object?)ecBoardSpec != null && ecBoardSpec.EcFamily == GpdEcFamily.Win5DualFan && ecBoardSpec.DualFan && ecBoardSpec.RpmReg == 1144;
				ecBoardSpec = _ecBoardSpec;
				if ((object?)ecBoardSpec != null && ecBoardSpec.DualFan && !dual)
				{
					throw new InvalidOperationException("双风扇机型缺少独立的第二路转速读数，未开始标定。");
				}
				max = ResolveFanPwmMaxLocked();
				if (max < 1 || max > 255)
				{
					throw new InvalidOperationException("无有效的风扇 PWM 上限。");
				}
				tuple = Tach();
				var (num, _) = tuple;
				if (num.HasValue)
				{
					int valueOrDefault = num.GetValueOrDefault();
					if (valueOrDefault >= 0 && valueOrDefault <= 12000)
					{
						flag3 = false;
						goto IL_019c;
					}
				}
				flag3 = true;
				goto IL_019c;
			}
		}
		throw new InvalidOperationException("当前设备无可核验的温度、PWM 和转速通道，未写入风扇。");
		IL_01e3:
		bool flag4;
		if (flag4)
		{
			throw new InvalidOperationException("缺少可用的转速读回，未开始标定。");
		}
		return new FanRangeBench(TrySampleSmuCpuTempLocked, Write, Tach, dual, Restore);
		IL_022e:
		bool flag5;
		flag4 = flag5;
		goto IL_01e3;
		IL_019c:
		flag4 = flag3;
		if (flag4)
		{
			goto IL_01e3;
		}
		flag5 = dual;
		if (!flag5)
		{
			goto IL_022e;
		}
		int? item = tuple.Item2;
		bool flag6;
		if (item.HasValue)
		{
			int valueOrDefault2 = item.GetValueOrDefault();
			if (valueOrDefault2 >= 0 && valueOrDefault2 <= 12000)
			{
				flag6 = false;
				goto IL_0234;
			}
		}
		flag6 = true;
		goto IL_0234;
		IL_0234:
		flag5 = flag6;
		goto IL_022e;
		bool Proof(byte pwm)
		{
			return channel switch
			{
				FanPwmChannelKind.DualEc => FanRegisterEquals(1146, pwm) && FanRegisterEquals(1147, pwm),
				FanPwmChannelKind.SuperIo => _handheldSpec != null && FanRegisterEquals(_handheldSpec.SpeedReg, pwm) && FanRegisterEquals(_handheldSpec.EnableReg, _handheldSpec.EnableVal) && (_handheldSpec.SpeedReg2 == 0 || FanRegisterEquals(_handheldSpec.SpeedReg2, pwm)) && (_handheldSpec.EnableReg2 == 0 || FanRegisterEquals(_handheldSpec.EnableReg2, _handheldSpec.EnableVal)),
				FanPwmChannelKind.LatchedSingle => _ecBoardSpec != null && FanRegisterEquals(_ecBoardSpec.ManualEnableReg, 1) && FanRegisterEquals(_ecBoardSpec.PwmWriteReg, pwm),
				FanPwmChannelKind.Single => _ecBoardSpec != null && FanRegisterEquals(_ecBoardSpec.PwmWriteReg, pwm),
				_ => false, 
			};
		}
		string Restore(bool forceAuto)
		{
			int t = TrySampleSmuCpuTempLocked();
			bool original = false;
			if (!forceAuto && t > 0 && t < 85)
			{
				try
				{
					WithNamedMutex("Global\\Access_ISABUS.HTP.Method", delegate
					{
						int num2;
						if (ApplyFanModeLocked(mode, manual, t, forceWrite: true))
						{
							if (!(mode == "auto"))
							{
								int appliedFanPwm = _appliedFanPwm;
								num2 = ((appliedFanPwm > 0 && appliedFanPwm <= 255 && Proof((byte)_appliedFanPwm)) ? 1 : 0);
							}
							else
							{
								num2 = (IsFanInAutoLocked() ? 1 : 0);
							}
						}
						else
						{
							num2 = 0;
						}
						original = (byte)num2 != 0;
					});
				}
				catch
				{
					original = false;
				}
			}
			if (original)
			{
				return "original";
			}
			_resumeFanHeld = true;
			_fanController.RecordClientSetFan("auto", t, DateTime.UtcNow);
			_fanReleasePending = true;
			bool auto = false;
			try
			{
				WithNamedMutex("Global\\Access_ISABUS.HTP.Method", delegate
				{
					auto = ReleaseFanToAutoLocked(_fanMode, forceWrite: true) && IsFanInAutoLocked();
				});
			}
			catch
			{
				auto = false;
			}
			if (auto)
			{
				_fanMode = "auto";
			}
			else
			{
				_fanReleasePending = true;
				_fanCommandState = "pending";
			}
			if (!auto)
			{
				return "unconfirmed";
			}
			return "bios";
		}
		(int?, int?) Tach()
		{
			(int?, int?) r = (null, null);
			WithNamedMutex("Global\\Access_ISABUS.HTP.Method", delegate
			{
				if (channel == FanPwmChannelKind.SuperIo)
				{
					if (_handheldSpec == null) return;
					ushort rpmReg = _handheldSpec.RpmReg;
					r = ((rpmReg == 536) ? Word(rpmReg) : (TryReadFanRegister(rpmReg, out var value3) ? new int?(value3 * 40) : null), null);
				}
				else
				{
					if (_ecBoardSpec == null) return;
					r = (Word(_ecBoardSpec.RpmReg), dual ? Word(1142) : null);
				}
			});
			return r;
		}
		int? Word(ushort address)
		{
			if (!TryReadFanRegister(address, out var value) || !TryReadFanRegister((ushort)(address + 1), out var value2))
			{
				return null;
			}
			return value * 256 + value2;
		}
		bool Write(int pct)
		{
			byte pwm2 = (byte)Math.Clamp((int)Math.Round((double)pct / 100.0 * (double)max), 1, max);
			bool ok = false;
			WithNamedMutex("Global\\Access_ISABUS.HTP.Method", delegate
			{
				ok = WriteFanPwmAndVerifyLocked(pwm2, out var _, out var _) && Proof(pwm2);
			});
			return ok;
		}
	}

	private void RegisterPowerResumeCallback()
	{
		try
		{
			_suspendResumeCallback = OnPowerSuspendResumeNotification;
			DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS dEVICE_NOTIFY_SUBSCRIBE_PARAMETERS = default(DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS);
			dEVICE_NOTIFY_SUBSCRIBE_PARAMETERS.Callback = Marshal.GetFunctionPointerForDelegate(_suspendResumeCallback);
			dEVICE_NOTIFY_SUBSCRIBE_PARAMETERS.Context = 0;
			DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS recipient = dEVICE_NOTIFY_SUBSCRIBE_PARAMETERS;
			if (PowerRegisterSuspendResumeNotification(2u, ref recipient, out var registrationHandle) == 0)
			{
				_suspendResumeNotifyHandle = registrationHandle;
			}
		}
		catch
		{
		}
	}

	private uint OnPowerSuspendResumeNotification(nint context, uint type, nint setting)
	{
		switch (type)
		{
		case 4u:
			HandlePowerSuspendSignal($"PowerNotify:0x{type:X}");
			break;
		case 6u:
		case 7u:
		case 18u:
			HandlePowerResumeSignal($"PowerNotify:0x{type:X}");
			break;
		}
		return 0u;
	}

	private void HandlePowerSuspendSignal(string source)
	{
		// Invalidate before waiting for the hardware lock; the owner may be in a
		// slow mailbox wait and must stop the following stage promptly.
		if (Interlocked.Exchange(ref _tdpPowerSuspended, 1) == 0) _tdpWriteContext.Invalidate();
		lock (_hwLock)
		{
			if (!_devicePowerGate.TrySuspend())
			{
				return;
			}
			_asusFanThermal.Invalidate();
			_fanRange.Interrupt("设备正在休眠", forceAuto: true);
			_lastSmuCpuTempC = 0;
			if ((_fanController.NotifySuspend(DateTime.UtcNow).Action != FanWatchdogActionKind.ReleaseToBiosAutoForSuspend && !_externalFanActive && !_fanReleasePending) || !HasFanControlHardwareLocked())
			{
				return;
			}
			try
			{
				WithNamedMutex("Global\\Access_ISABUS.HTP.Method", delegate
				{
					if (!ReleaseFanToAutoLocked(_fanMode, forceWrite: true))
					{
						throw new InvalidOperationException("自动风扇未确认");
					}
				});
			}
			catch (Exception ex)
			{
				NoteControlCycleFailure("暂停时释放风扇到 BIOS 自动失败", ex);
			}
		}
	}

	private void HandlePowerResumeSignal(string source, DateTime? observedGapStart = null)
	{
		// Even a missed suspend can be reported by a resume/interrupt-clock gap.
		// Invalidate the earlier context synchronously before waiting for hardware.
		_tdpWriteContext.Invalidate();
		DateTime utcNow = DateTime.UtcNow;
		lock (_hwLock)
		{
			if (!_devicePowerGate.TryResume(utcNow, observedGapStart))
			{
				return;
			}
			_tdpWriteContext.Invalidate();
			Volatile.Write(ref _tdpPowerSuspended, 0);
			_asusFanThermal.Invalidate();
			_fanRange.Interrupt("电源会话已改变", forceAuto: true);
			_resetPmOnNextRead = true;
			_lastPmReadUtc = DateTime.MinValue;
			_pmResolveFailures = 0;
			_lastSmuCpuTempC = 0;
			_lastFanHeartbeatUtc = utcNow;
			_resumeFanHeld = !_resumeFanEnabled;
			if (_resumeFanHeld)
			{
				_fanController.RecordClientSetFan("auto", 0, utcNow);
				_fanLease.TryAccept(release: false, heartbeat: false, null);
				if (HasFanControlHardwareLocked() && (_appliedFanPwm != 0 || _externalFanActive))
				{
					_fanReleasePending = true;
				}
			}
			_fanController.NotifyResume(utcNow);
			_resumeChargeHeld = !_resumeChargeEnabled;
			if (_chargeLimitEnabled)
			{
				_chargeLimitForceReapplyAfterResume = !_resumeChargeHeld;
			}
		}
		lock (_fpsLock)
		{
			ResetRenderTarget(0);
		}
		_fpsTracker?.Recover();
		_tdpReconciler.NotifyPowerResume(utcNow, source);
	}

	private void RestoreAutoFanAndCleanup()
	{
		try
		{
			_cts?.Cancel();
		}
		catch
		{
		}
		SetEpochPreference(requested: false);
		if (_suspendResumeNotifyHandle != 0)
		{
			try
			{
				PowerUnregisterSuspendResumeNotification(_suspendResumeNotifyHandle);
			}
			catch
			{
			}
			_suspendResumeNotifyHandle = 0;
		}
		_suspendResumeCallback = null;
		try
		{
			_fpsTracker?.Dispose();
			_fpsTracker = null;
		}
		catch
		{
		}
		lock (_hwLock)
		{
			_asusFanThermal.Invalidate();
			_fanRange.Interrupt("硬件服务正在退出", forceAuto: true);
			if (_brandBackend.IsReady)
			{
				try
				{
					_brandBackend.RestoreAutoFan();
				}
				catch
				{
				}
			}
			if (_ecReady && _ecHandle != 0)
			{
				try
				{
					WithNamedMutex("Global\\Access_ISABUS.HTP.Method", delegate
					{
						if (!ReleaseFanToAutoLocked(_fanMode, forceWrite: true))
						{
							throw new InvalidOperationException("自动风扇未确认");
						}
					});
				}
				catch (Exception ex)
				{
					NoteControlCycleFailure("清理时恢复 BIOS 自动风扇失败", ex);
				}
			}
			try
			{
				_brandBackend.Dispose();
			}
			catch
			{
			}
			try
			{
				_intelGpuClock.Dispose();
			}
			catch
			{
			}
			if (_pawnClose == null)
			{
				return;
			}
			if (_smuHandle != 0)
			{
				try
				{
					_pawnClose(_smuHandle);
				}
				catch
				{
				}
				_smuHandle = 0;
			}
			if (_ecHandle != 0)
			{
				try
				{
					_pawnClose(_ecHandle);
				}
				catch
				{
				}
				_ecHandle = 0;
			}
		}
	}

	private async Task FanWatchdogLoopAsync(CancellationToken ct)
	{
		DateTime lastTickUtc = DateTime.UtcNow;
		SleepInterruptClock? lastInterrupt = WindowsSleepObservations.ReadInterruptClock();
		while (!ct.IsCancellationRequested)
		{
			try
			{
				TaskCompletionSource? taskCompletionSource = Volatile.Read(ref _epochParked);
				if (taskCompletionSource != null)
				{
					await taskCompletionSource.Task.WaitAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
					lastTickUtc = DateTime.UtcNow;
					lastInterrupt = WindowsSleepObservations.ReadInterruptClock();
					continue;
				}
				await Task.Delay(_fanController.HasPendingResumeBurst ? 500 : 2000, ct).ConfigureAwait(continueOnCapturedContext: false);
				if (!EpochParked)
				{
					DateTime utcNow = DateTime.UtcNow;
					SleepInterruptClock? sleepInterruptClock = WindowsSleepObservations.ReadInterruptClock();
					if (SleepQualityEvidence.ProvesSleepGap(lastInterrupt, sleepInterruptClock, TdpLockPolicy.DefaultSleepGapThreshold))
					{
						HandlePowerResumeSignal("WatchdogInterruptClockGap", lastTickUtc);
					}
					lastInterrupt = sleepInterruptClock;
					lastTickUtc = utcNow;
					lock (_hwLock)
					{
						RunControlTickLocked(utcNow);
						_controlFailures.Remove("周期调度");
					}
				}
			}
			catch (OperationCanceledException)
			{
				break;
			}
			catch (Exception ex6)
			{
				Exception ex7 = ex6;
				Exception ex4 = ex7;
				lock (_hwLock)
				{
					TrackControlStepLocked("周期调度", () => ControlStep.Fail(ex4.Message));
				}
			}
		}
	}

	private bool RunControlTickLocked(DateTime nowUtc)
	{
		if (_fanController.IsSuspended || EpochParked)
		{
			return false;
		}
		bool num = TrackControlStepLocked("风扇", delegate
		{
			if (!_fanRange.Active)
			{
				return ApplyFanWatchdogLocked(nowUtc);
			}
			int num2 = TrySampleSmuCpuTempLocked();
			if (num2 < 1 || num2 >= 90)
			{
				_fanRange.Interrupt("看门狗检测到温度过高或失联", forceAuto: true);
			}
			return ControlStep.Skip;
		});
		bool flag = TrackControlStepLocked("充电上限", () => _resumeChargeHeld ? ControlStep.Skip : ReconcileChargeLimitLocked(nowUtc));
		bool flag2 = TrackControlStepLocked("功耗锁", () => ReconcileTdpLockLocked(nowUtc));
		return num && flag && flag2;
	}

	private (int Temp,bool RequireLive) ResolveFanTemperatureLocked(string mode)
    {
        if (_fanController.IsSuspended || EpochParked)
        {
            _asusFanThermal.Invalidate();
            return (0,true);
        }
        int cpu=TrySampleSmuCpuTempLocked();
        if ((FanSleepResumeController.NormalizeDesiredMode(mode)=="auto") ||
            !_brandBackend.IsReady || _brandBackend.Kind!=HandheldFanBackendKind.AsusAtkAcpi)
        {
            _asusFanThermal.Invalidate();
            return (cpu,false);
        }
        return _asusFanThermal.Read(cpu);
    }

    private ControlStep ApplyFanWatchdogLocked(DateTime nowUtc)
	{
		var (liveSmuCpuTempC, requireCurrentThermal) = ResolveFanTemperatureLocked(_fanController.DesiredMode);
		if (!HasFanControlHardwareLocked())
		{
			if (!_fanReleasePending && !(_fanController.DesiredMode != "auto"))
			{
				return ControlStep.Skip;
			}
			return ControlStep.Fail("目标风扇通道离线");
		}
		FanWatchdogDecision decision = _fanController.EvaluateWatchdogTick(nowUtc, liveSmuCpuTempC, requireCurrentThermal);
		if (decision.ReinitEcBeforeWrite && !_brandBackend.IsReady)
		{
			ReinitializeEcHandleLocked();
		}
		if (!HasFanControlHardwareLocked())
		{
			return ControlStep.Fail("重新连接风扇通道失败");
		}
		_fanDebugReason = decision.Reason;
		ControlStep write = ControlStep.Skip;
		WithNamedMutex("Global\\Access_ISABUS.HTP.Method", delegate
		{
			SampleFanRpmsLocked();
			if (decision.Action == FanWatchdogActionKind.ApplyDesiredMode)
			{
				_lastTempC = decision.EffectiveTempC;
				write = (ApplyFanModeLocked(decision.EffectiveMode, _manualFanPercent, decision.EffectiveTempC, decision.ForceWrite) ? ControlStep.Ok : ControlStep.Fail("风扇写入未确认"));
			}
			else if (decision.Action == FanWatchdogActionKind.TemporaryThermalFallbackToAuto || (_fanController.DesiredMode == "auto" && _fanReleasePending))
			{
				if (_fanReleasePending || _appliedFanPwm != 0 || !IsFanInAutoLocked())
				{
					bool flag2 = ReleaseFanToAutoLocked(_fanMode, forceWrite: true);
					if (flag2)
					{
						_fanMode = "auto";
					}
					write = (flag2 ? ControlStep.Ok : ControlStep.Fail("风扇交还 BIOS 未确认"));
				}
				else
				{
					_fanMode = "auto";
					write = ControlStep.Ok;
				}
			}
		});
		if (write.Success != false || _brandBackend.IsReady)
		{
			return write;
		}
		ReinitializeEcHandleLocked();
		if (!_ecReady || _ecHandle == 0)
		{
			return ControlStep.Fail("风扇重试通道离线");
		}
		WithNamedMutex("Global\\Access_ISABUS.HTP.Method", delegate
		{
			if (decision.Action == FanWatchdogActionKind.ApplyDesiredMode)
			{
				write = (ApplyFanModeLocked(decision.EffectiveMode, _manualFanPercent, decision.EffectiveTempC, forceWrite: true) ? ControlStep.Ok : ControlStep.Fail("风扇重试写入仍未确认"));
			}
			else
			{
				bool flag = ReleaseFanToAutoLocked(_fanMode, forceWrite: true);
				if (flag)
				{
					_fanMode = "auto";
				}
				write = (flag ? ControlStep.Ok : ControlStep.Fail("风扇重试交还 BIOS 仍未确认"));
			}
			SampleFanRpmsLocked();
		});
		return write;
	}

	private ControlStep ReconcileChargeLimitLocked(DateTime nowUtc)
	{
		if (!_chargeLimitEnabled)
		{
			return ControlStep.Skip;
		}
		if (!IsSupportedGpdChargeLimitBoard(_dmiBoard))
		{
			return ControlStep.Skip;
		}
		if (!_ecReady || _ecHandle == 0)
		{
			return ControlStep.Fail("充电限制 EC 通道离线");
		}
		if (!_chargeLimitForceReapplyAfterResume && nowUtc - _lastChargeLimitReconcileUtc < TimeSpan.FromSeconds(15.0))
		{
			return ControlStep.Skip;
		}
		_lastChargeLimitReconcileUtc = nowUtc;
		_chargeLimitForceReapplyAfterResume = false;
		ControlStep result = ControlStep.Ok;
		WithNamedMutex("Global\\Access_ISABUS.HTP.Method", delegate
		{
			if (EcReadByte(1053) != _chargeLimitTargetPercent)
			{
				var (flag, b) = WriteAndVerifyChargeLimitLocked(_chargeLimitTargetPercent);
				if (!flag || b != _chargeLimitTargetPercent)
				{
					result = ControlStep.Fail($"充电上限补写未核验（目标 {_chargeLimitTargetPercent}，回读 {b}）");
				}
			}
		});
		return result;
	}

	private ControlStep ReconcileTdpLockLocked(DateTime nowUtc)
	{
		if (!_tdpLockActive || _bridgeOwnsTdpReconcile)
		{
			return ControlStep.Skip;
		}
		TryEnsurePawnIoReadyLocked();
		if (!_smuReady || _smuHandle == 0)
		{
			return ControlStep.Fail("功耗锁 SMU 通道离线");
		}
		TryRefreshPmTableLocked(force: false);
		TdpPowerTarget target = new TdpPowerTarget(_appliedTdpWatts, _appliedSlowWatts, _appliedFastWatts);
		TdpReconcileDecision tdpReconcileDecision = _tdpReconciler.Evaluate(nowUtc, target, _hwStapmLimitWatts, _hwSlowLimitWatts, _hwFastLimitWatts);
		if (!tdpReconcileDecision.ShouldApply)
		{
			return ControlStep.Skip;
		}
		double? hwStapmLimitWatts = _hwStapmLimitWatts;
		double? hwSlowLimitWatts = _hwSlowLimitWatts;
		double? hwFastLimitWatts = _hwFastLimitWatts;
		if (!TdpContextCurrent(_lastAppliedTdpOnAc, _lastAppliedTdpContext))
		{
			return ControlStep.Skip; // legacy reconciliation cannot replay the previous power epoch
		}
		if (ApplyStrixHaloTdpLocked(target.StapmWatts, target.SlowWatts, target.FastWatts, _lastAppliedTdpOnAc, _lastAppliedTdpContext, out string error))
		{
			_tdpReconciler.RecordApplied(nowUtc, target, tdpReconcileDecision.Reason, hwStapmLimitWatts, hwSlowLimitWatts, hwFastLimitWatts);
			return ControlStep.Ok;
		}
		return ControlStep.Fail(string.IsNullOrWhiteSpace(error) ? "功耗锁写入未确认" : error);
	}

	[DllImport("user32.dll")]
	private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint hWnd, out uint pid);

	private static string ForegroundProcessName()
	{
		try
		{
			nint foregroundWindow = GetForegroundWindow();
			if (foregroundWindow == 0)
			{
				return "-";
			}
			GetWindowThreadProcessId(foregroundWindow, out var pid);
			if (pid == 0)
			{
				return "-";
			}
			using Process process = Process.GetProcessById((int)pid);
			return process.ProcessName;
		}
		catch
		{
			return "-";
		}
	}

	[DllImport("powrprof.dll")]
	private static extern uint PowerRegisterSuspendResumeNotification(uint flags, ref DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS recipient, out nint registrationHandle);

	[DllImport("powrprof.dll")]
	private static extern uint PowerUnregisterSuspendResumeNotification(nint registrationHandle);

	public PawnIoHardwareDaemon()
	{
		_fanRange = new FanRangeSession(_hwLock);
		base.ServiceName = "MaxToolHardwareSvc";
		base.CanStop = true;
		base.CanShutdown = true;
		base.CanHandlePowerEvent = true;
		base.AutoLog = false;
	}

	public static void RunService()
	{
		ServiceBase.Run(new PawnIoHardwareDaemon());
	}

	public static int RunConsole()
	{
		PawnIoHardwareDaemon daemon = new PawnIoHardwareDaemon();
		try
		{
			daemon.OnStart(Array.Empty<string>());
		}
		catch (Exception ex)
		{
			Console.Error.WriteLine("[RunConsole] OnStart failed: " + ex);
			return 2;
		}
		Console.WriteLine("MaxTool hardware daemon (console mode) started. Ctrl+C to stop.");
		ManualResetEventSlim stopSignal = new ManualResetEventSlim(initialState: false);
		try
		{
			Console.CancelKeyPress += delegate(object? _, ConsoleCancelEventArgs args)
			{
				args.Cancel = true;
				stopSignal.Set();
			};
			AppDomain.CurrentDomain.ProcessExit += delegate
			{
				daemon.OnStop();
			};
			stopSignal.Wait();
			daemon.OnStop();
			return 0;
		}
		finally
		{
			if (stopSignal != null)
			{
				((IDisposable)stopSignal).Dispose();
			}
		}
	}

	protected override void OnStart(string[] args)
	{
		_cts = new CancellationTokenSource();
		InitializePawnIo();
		RegisterPowerResumeCallback();
		_fpsTracker = new EtwPresentFpsTracker();
		_fpsTracker.Start();
		_pipeTask = (SkipPipeServer ? null : Task.Run(() => PipeServerLoopAsync(_cts.Token), _cts.Token));
		_watchdogTask = Task.Run(() => FanWatchdogLoopAsync(_cts.Token), _cts.Token);
	}

	protected override void OnStop()
	{
		RestoreAutoFanAndCleanup();
	}

	protected override void OnShutdown()
	{
		RestoreAutoFanAndCleanup();
		base.OnShutdown();
	}

	protected override bool OnPowerEvent(PowerBroadcastStatus powerStatus)
	{
		if (powerStatus == PowerBroadcastStatus.Suspend)
		{
			HandlePowerSuspendSignal($"ServicePowerEvent:{powerStatus}");
		}
		else if ((uint)(powerStatus - 6) <= 1u || powerStatus == PowerBroadcastStatus.ResumeAutomatic)
		{
			HandlePowerResumeSignal($"ServicePowerEvent:{powerStatus}");
		}
		else if (powerStatus == PowerBroadcastStatus.PowerStatusChange)
		{
			// Record actual AC edges without _hwLock, so a delayed hardware operation
			// checks the latest epoch when it reaches each individual write.
			_tdpWriteContext.Observe(ReadTdpOnAc());
		}
		return true;
	}

	private static PipeSecurity BuildPipeSecurity()
	{
		PipeSecurity pipeSecurity = new PipeSecurity();
		pipeSecurity.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
		pipeSecurity.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
		pipeSecurity.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
		return pipeSecurity;
	}

	private object DispatchAdmitted(string line, bool privileged, CancellationToken remaining)
	{
		using JsonDocument request = JsonDocument.Parse(line);
		string op = request.RootElement.TryGetProperty("op", out var value) ? value.GetString() ?? "status" : "status";
		object Busy() => new { ok = false, error = "硬件请求忙，未执行本请求，请稍后重新读回" };
		bool Fresh() => !remaining.IsCancellationRequested &&
			(!request.RootElement.TryGetProperty("requestDeadlineTick", out var tick) ||
				(tick.TryGetInt64(out long deadline) && deadline > Environment.TickCount64));
		if (!Fresh()) return Busy();
		if (op == "status")
		{
			if (!Monitor.TryEnter(_pipeStatusGate)) return Busy();
			try { return HandlePipeCommand(line, privileged); }
			finally { Monitor.Exit(_pipeStatusGate); }
		}
		if (!Monitor.TryEnter(_pipeMutationGate)) return Busy();
		try
		{
			// Direct hardware commands admit only while the hardware monitor can be
			// entered now. Existing handler locks are reentrant on this thread.
			// Power signals/job cancellation and GPD SCM operations keep their own lifecycle.
			bool direct = op != "set_gpd_service" && op != "power_event" && op != "fan_range_job";
			if (direct && !Monitor.TryEnter(_hwLock)) return Busy();
			try
			{
				if (!Fresh()) return Busy();
				return HandlePipeCommand(line, privileged);
			}
			finally { if (direct) Monitor.Exit(_hwLock); }
		}
		finally { Monitor.Exit(_pipeMutationGate); }
	}

	private readonly object _pipeMutationGate = new();
	private readonly object _pipeStatusGate = new();
	private Task PipeServerLoopAsync(CancellationToken ct)
	{
		// Fixed slots, not unbounded per-connection tasks. Preserve one active mutation.
		PipeSecurity security = BuildPipeSecurity();
		return Task.WhenAll(Enumerable.Range(0, 4).Select(_ => PipeWorkerLoopAsync(security, ct)));
	}

	private async Task PipeWorkerLoopAsync(PipeSecurity security, CancellationToken ct)
	{
		while (!ct.IsCancellationRequested)
		{
			try
			{
				NamedPipeServerStream server = NamedPipeServerStreamAcl.Create("MaxTool.Hardware.v1", PipeDirection.InOut, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 4096, security);
				try
				{
					await server.WaitForConnectionAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
					await BoundedPipeLine.Respond(server, delegate(string line, CancellationToken remaining)
					{
						bool privileged = false;
						server.RunAsClient(delegate
						{
							using WindowsIdentity? windowsIdentity = WindowsIdentity.GetCurrent(ifImpersonating: true);
							privileged = windowsIdentity != null && (windowsIdentity.IsSystem || new WindowsPrincipal(windowsIdentity).IsInRole(WindowsBuiltInRole.Administrator));
						});
						return JsonSerializer.Serialize(DispatchAdmitted(line, privileged, remaining), JsonOpts);
					}, 5000, ct, line =>
					{
						using JsonDocument request = JsonDocument.Parse(line);
						return request.RootElement.TryGetProperty("op", out var op) && op.GetString() == "set_gpd_service" ? 35000 : 5000;
					}).ConfigureAwait(continueOnCapturedContext: false);
				}
				finally
				{
					if (server != null)
					{
						((IDisposable)server).Dispose();
					}
				}
			}
			catch (OperationCanceledException) when (!ct.IsCancellationRequested)
			{
			}
			catch (OperationCanceledException)
			{
				break;
			}
			catch
			{
				await Task.Delay(120, ct).ConfigureAwait(continueOnCapturedContext: false);
			}
		}
	}

	private object HandlePipeCommand(string jsonLine, bool privileged = true)
	{
		using JsonDocument jsonDocument = JsonDocument.Parse(jsonLine);
		JsonElement rootElement = jsonDocument.RootElement;
		JsonElement value;
		string text = (rootElement.TryGetProperty("op", out value) ? (value.GetString() ?? "status") : "status");
		if (!privileged && text != "status")
		{
			return new
			{
				ok = false,
				error = "更改硬件设置需要管理员权限。"
			};
		}
		bool flag = EpochParked;
		if (flag)
		{
			flag = (!(text == "power_event") && !(text == "status")) || 1 == 0;
		}
		if (flag)
		{
			return new
			{
				ok = false,
				error = "S0 低功耗区间：硬件读写已暂停，未下发请求。"
			};
		}
		switch (text)
		{
		case "status":
			return HandleStatusCommand(rootElement);
		case "set_tdp":
		case "set_tdp_v10":
			return HandleSetTdpCommand(rootElement);
		case "set_igpu_clock":
			return HandleSetIgpuClockCommand(rootElement);
		case "probe_undervolt":
			return HandleProbeUndervoltCommand();
		case "set_undervolt":
			return HandleSetUndervoltCommand(rootElement);
		case "reset_undervolt":
			return HandleResetUndervoltCommand();
		case "set_fan":
		case "release_fan_v8":
			return HandleSetFanCommand(rootElement);
		case "power_event":
			return HandlePowerEventCommand(rootElement);
		case "set_gpd_service":
			return HandleGpdServiceCommand(rootElement);
		case "probe_hardware":
			return HandleProbeHardwareCommand(rootElement);
		case "calibrate_fan_range":
			return new
			{
				ok = false,
				error = "请使用支持可取消标定的新版界面。"
			};
		case "fan_setting_v2":
			return HandleFanSetting(rootElement);
		case "fan_range_job":
			try
			{
				JsonElement value2;
				string? text2 = (rootElement.TryGetProperty("action", out value2) ? value2.GetString() : null);
				JsonElement value3;
				string owner = (rootElement.TryGetProperty("jobId", out value3) ? (value3.GetString() ?? "") : "");
				object result;
				switch (text2)
				{
				case "begin":
					result = _fanRange.Begin(OpenFanCalibration);
					break;
				case "poll":
				case "cancel":
					result = _fanRange.Inspect(owner, text2 == "cancel");
					break;
				default:
					result = new
					{
						ok = false,
						error = "未知标定请求"
					};
					break;
				}
				return result;
			}
			catch (Exception ex)
			{
				return new
				{
					ok = false,
					error = ex.Message
				};
			}
		default:
			return new
			{
				ok = false,
				error = "未知硬件指令：" + text
			};
		}
	}

	private static int ReadInt(JsonElement root, string name, int fallback)
	{
		if (!root.TryGetProperty(name, out var value))
		{
			return fallback;
		}
		if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var value2))
		{
			return fallback;
		}
		return value2;
	}

	internal string FpsDiagnostic()
	{
		lock (_fpsLock)
		{
			return $"内置={_hudOrigin}({Volatile.Read(ref _hudPid)}) 采样会话={_fpsTracker?.IsRunning} {_fpsTracker?.SessionStatus} 来源={_fpsOrigin} 目标={_targetName}({_renderRoot}) 渲染={EtwPresentFpsTracker.ProcessLabel(_samplePid)}({_samplePid}) 上次有效样本距今毫秒={((_lastPresentSample == 0L) ? (-1) : (Environment.TickCount64 - _lastPresentSample))} 重建次数={_fpsTracker?.Restarts} 清理僵尸会话={_fpsTracker?.CleanedStaleSessions ?? 0} 硬件翻页={_fpsTracker?.DisplayFlipDiagnostic() ?? "无"}\n候选：{_fpsTracker?.Candidates(_renderRoot, _children)}\n" + string.Join("\n", _fpsHistory);
		}
	}

	private void NoteFps(string reason)
	{
		while (_fpsHistory.Count >= 10)
		{
			_fpsHistory.Dequeue();
		}
		_fpsHistory.Enqueue($"{DateTime.Now:HH:mm:ss} {_targetName}({_renderRoot}) {_fpsOrigin} 渲染={_samplePid} {reason}");
	}

	private void ResetRenderTarget(int target)
	{
		if (_renderRoot > 4)
		{
			NoteFps($"切换到 {target}，子进程={string.Join(",", _children.Take(16))}");
		}
		_targetName = EtwPresentFpsTracker.ProcessLabel(target);
		_launcher = EtwPresentFpsTracker.IsLauncher(_targetName);
		_renderRoot = target;
		_samplePid = (_attempts = 0);
		_children = Array.Empty<int>();
		_nextFamilyCheck = (_lastPresentSample = (_lostSince = (_retryAfter = (_nextRtssCheck = 0L))));
		_fpsOrigin = ((target <= 4) ? "桌面合成" : "等待样本");
	}

	private GameFrameSample CurrentFpsSample(int targetPid, bool aggregateReport = false)
	{
		lock (_fpsLock)
		{
			if (_renderRoot != targetPid)
			{
				ResetRenderTarget(targetPid);
			}
			if (targetPid > 4)
			{
				EtwPresentFpsTracker? fpsTracker = _fpsTracker;
				if (fpsTracker != null)
				{
					long tickCount = Environment.TickCount64;
					PresentSamples.Reading? reading = fpsTracker.GameReading(targetPid, _children);
					if (reading.HasValue)
					{
						PresentSamples.Reading valueOrDefault = reading.GetValueOrDefault();
						_samplePid = valueOrDefault.Pid;
						_lastPresentSample = tickCount;
						_lostSince = 0L;
						_nextFamilyCheck = 0L;
						_attempts = 0;
						_fpsOrigin = "ETW";
						GamePresentSummary? summary = null;
						if (aggregateReport)
						{
							long num = ((valueOrDefault.Pid == targetPid) ? ReadReportProcessBirth(targetPid) : 0);
							if (GamePresentAccumulator.PrimaryReadingMatches(targetPid, valueOrDefault.Pid, num, DateTime.UtcNow.Ticks, EtwPresentFpsTracker.SampleAgeMs(valueOrDefault.Anchor)))
							{
								summary = fpsTracker.SummarizeGameReading(targetPid, num, valueOrDefault);
							}
							else
							{
								fpsTracker.BreakGameSummary();
							}
						}
						return new GameFrameSample(valueOrDefault.Fps, valueOrDefault.FrameMs, valueOrDefault.Pid, "etw", $"{valueOrDefault.Provider}:{valueOrDefault.Chain}", valueOrDefault.Anchor, EtwPresentFpsTracker.SampleAgeMs(valueOrDefault.Anchor), valueOrDefault.LowFps, summary);
					}
					if (aggregateReport)
					{
						fpsTracker.BreakGameSummary();
					}
					if (_lostSince == 0L)
					{
						_lostSince = tickCount;
					}
					long num2 = tickCount - _lostSince;
					nint num3 = Win32Interop.NativeGetForegroundWindow();
					Win32Interop.NativeGetWindowThreadProcessId(num3, out var processIdResult);
					if (tickCount >= _nextFamilyCheck)
					{
						_children = BackgroundGovernanceCandidateService.RenderChildren(targetPid);
						_nextFamilyCheck = tickCount + ((num2 < 3000) ? 3000 : ((num2 < 5000) ? 2000 : 8000));
					}
					bool flag = (processIdResult == targetPid || _children.Contains((int)processIdResult)) && num3 != 0 && !Win32Interop.NativeIsIconic(num3);
					int source = 0;
					uint stamp = 0u;
					int ageMs = int.MaxValue;
					int num4 = ((tickCount >= _nextRtssCheck) ? RtssSharedMemoryClient.ReadGameFps(targetPid, _children, out source, out stamp, out ageMs) : 0);
					if (tickCount >= _nextRtssCheck)
					{
						_nextRtssCheck = tickCount + ((num4 <= 0) ? 2500 : 0);
					}
					if (num4 == 0)
					{
						_samplePid = 0;
					}
					_fpsOrigin = ((num4 > 0) ? "RTSS" : (flag ? "no-sample" : "background"));
					if (!flag)
					{
						_lostSince = tickCount;
					}
					else if (tickCount >= _retryAfter && EtwPresentFpsTracker.NeedsRestart(num2, _attempts, num4 > 0, _launcher))
					{
						NoteFps($"申请恢复：{num2}ms 未见游戏事件，{fpsTracker.SessionStatus}，{fpsTracker.Candidates(targetPid, _children)}");
						fpsTracker.Recover();
						_retryAfter = tickCount + (30000L << Math.Min(_attempts++, 3));
					}
					if (num4 <= 0)
					{
						return default(GameFrameSample);
					}
					_lastPresentSample = tickCount;
					_samplePid = source;
					return new GameFrameSample(num4, 1000.0 / (double)num4, source, "rtss", "rtss", stamp, ageMs, null);
				}
			}
			if (aggregateReport)
			{
				_fpsTracker?.BreakGameSummary();
			}
			return default(GameFrameSample);
		}
	}

	private static long ReadReportProcessBirth(int pid)
	{
		if (pid <= 4)
		{
			return 0L;
		}
		try
		{
			using Process process = Process.GetProcessById(pid);
			if (process.HasExited)
			{
				return 0L;
			}
			long ticks = process.StartTime.ToUniversalTime().Ticks;
			return process.HasExited ? 0 : ticks;
		}
		catch
		{
			return 0L;
		}
	}

	private object StatusResponse(bool ok, string error, GameFrameSample sample, bool? temperatureAvailable = null)
	{
		HardwareDaemonStatus status = BuildStatusSnapshotLocked(sample);
		if (!temperatureAvailable.HasValue)
		{
			return new { ok, error, status };
		}
		return new
		{
			ok = ok,
			error = error,
			temperatureAvailable = temperatureAvailable.Value,
			status = status
		};
	}

	private object HandleStatusCommand(JsonElement root)
	{
		int num = ReadInt(root, "targetPid", 0);
		if (num == 0)
		{
			num = _lastTargetPid;
		}
		else
		{
			_lastTargetPid = num;
		}
		GameFrameSample sample = CurrentFpsSample(num, aggregateReport: true);
		if (!Monitor.TryEnter(_hwLock))
			return new { ok = false, error = "硬件正在处理请求，未采样新状态" };
		try
		{
			if (EpochParked)
			{
				return new
				{
					ok = false,
					error = "S0 礼让中，未采样硬件",
					s0Guard = _epochStatus
				};
			}
			TryEnsurePawnIoReadyLocked();
			if (HasFanControlHardwareLocked())
			{
				WithNamedMutex("Global\\Access_ISABUS.HTP.Method", SampleFanRpmsLocked);
			}
			JsonElement value;
			bool flag = root.TryGetProperty("verifyTdp", out value) && value.ValueKind == JsonValueKind.True;
			if (flag)
			{
				InvalidateTdpReadback();
			}
			TryRefreshPmTableLocked(flag);
			TrySampleSmuCpuTempLocked();
			return StatusResponse(ok: true, string.Empty, sample);
		}
		finally { Monitor.Exit(_hwLock); }
	}

	private object HandleSetTdpCommand(JsonElement root)
	{
		int num = Math.Clamp(root.GetProperty("watts").GetInt32(), 3, 120);
		int num2 = Math.Clamp(ReadInt(root, "slowWatts", num), 3, 130);
		int fastWatts = Math.Min(140, Math.Max(num2, Math.Clamp(ReadInt(root, "fastWatts", num + 2), 3, 140)));
		if (!ApuTdpWriteContext.TryReadExpected(root, out bool? expectedOnAc, out string? expectedPowerContext))
		{
			return new { ok = false, error = "功耗请求缺少有效的原供电/服务会话，请升级主程序和硬件服务。" };
		}
		GameFrameSample sample = CurrentFpsSample(_lastTargetPid);
		lock (_hwLock)
		{
			if (EpochParked)
			{
				return new
				{
					ok = false,
					error = "S0 礼让中，未下发请求。"
				};
			}
			if (!TdpContextCurrent(expectedOnAc, expectedPowerContext))
			{
				return new { ok = false, error = StaleTdpContextError };
			}
			TryEnsurePawnIoReadyLocked();
			if (!TdpContextCurrent(expectedOnAc, expectedPowerContext))
			{
				return new { ok = false, error = StaleTdpContextError };
			}
			_bridgeOwnsTdpReconcile = root.TryGetProperty("bridgeOwnsReconcile", out var value) && value.ValueKind == JsonValueKind.True;
			InvalidateTdpReadback();
			string error;
			bool num3 = ApplyStrixHaloTdpLocked(num, num2, fastWatts, expectedOnAc, expectedPowerContext, out error);
			TdpChannelWrites tdpCommandWrites = _tdpCommandWrites;
			TryRefreshPmTableLocked(force: true);
			HardwareDaemonStatus hardwareDaemonStatus = BuildStatusSnapshotLocked(sample);
			// Sensor readback can itself take time. Success must still belong to the
			// original context when the receipt is assembled, not only at command time.
			if (num3 && (!TdpContextCurrent(expectedOnAc, expectedPowerContext) ||
				hardwareDaemonStatus.TdpWriteOnAc != expectedOnAc || hardwareDaemonStatus.TdpWriteContext != expectedPowerContext))
			{
				num3 = false;
				error = StaleTdpContextError;
				var latestContext = _tdpWriteContext.Observe(ReadTdpOnAc());
				hardwareDaemonStatus.TdpWriteOnAc = latestContext.OnAc;
				hardwareDaemonStatus.TdpWriteContext = (EpochParked || Volatile.Read(ref _tdpPowerSuspended) != 0 || !_smuReady) ? null : latestContext.Token;
			}
			if (num3)
			{
				_lastAppliedTdpOnAc = expectedOnAc;
				_lastAppliedTdpContext = expectedPowerContext;
				_controlFailures.Remove("功耗锁");
				_tdpReconciler.RecordApplied(DateTime.UtcNow, new TdpPowerTarget(_appliedTdpWatts, _appliedSlowWatts, _appliedFastWatts));
			}
			hardwareDaemonStatus.TdpWrites = tdpCommandWrites;
			return new
			{
				ok = num3,
				error = error,
				status = hardwareDaemonStatus
			};
		}
	}

	private object HandleFanSetting(JsonElement root)
	{
		string text3 = root.GetProperty("kind").GetString() ?? "";
		string text2 = root.GetProperty("text").GetString() ?? "";
		if (!root.GetProperty("value").TryGetInt32(out var value))
		{
			return new
			{
				ok = false,
				error = "无效的风扇参数"
			};
		}
		lock (_hwLock)
		{
			if (!_fanController.IsSuspended)
			{
				CancellationTokenSource? cts = _cts;
				if (cts != null && !cts.IsCancellationRequested && !_fanRange.Active)
				{
					if (text3 == "rise" && text2 == "delay" && value == FanRiseDelayController.ClampDelaySeconds(value))
					{
						_fanRiseDelaySeconds = value;
						return new
						{
							ok = true,
							state = "service-policy",
							text = text2,
							value = _fanRiseDelaySeconds
						};
					}
					bool flag = text3 != "external";
					if (!flag)
					{
						bool flag2;
						switch (text2)
						{
						case "off":
						case "follow":
						case "independent":
							flag2 = true;
							break;
						default:
							flag2 = false;
							break;
						}
						flag = !flag2;
					}
					bool flag3 = flag;
					if (!flag3)
					{
						flag3 = ((value < 0 || value > 100) ? true : false);
					}
					if (flag3)
					{
						return new
						{
							ok = false,
							error = "外置风扇请求无效"
						};
					}
					TryEnsurePawnIoReadyLocked();
					if (!BoardSupportsExternalFan || !_ecReady || _ecHandle == 0)
					{
						return new
						{
							ok = false,
							error = "外置风扇通道未就绪，未保存设置"
						};
					}
					bool matched = false;
					WithNamedMutex("Global\\Access_ISABUS.HTP.Method", delegate
					{
						byte value2 = 0;
						if (!(text2 == "follow") || !(_fanMode != "auto") || TryReadFanRegister(1146, out value2))
						{
							matched = ApplyExternalFanTargetLocked(text2, value, value2, out var _, out var _);
						}
					});
					if (!matched)
					{
						return new
						{
							ok = false,
							error = "外置风扇寄存器写入或读回失败，实际状态未确认"
						};
					}
					_externalFanMode = text2;
					_externalFanControl = text2 != "off";
					_externalFanPercent = value;
					return new
					{
						ok = true,
						state = "register-readback",
						text = _externalFanMode,
						value = _externalFanPercent
					};
				}
			}
			return new
			{
				ok = false,
				error = "休眠、离线或标定中；风扇设置未改变"
			};
		}
	}

	private object HandleSetIgpuClockCommand(JsonElement root)
	{
		int targetMhz = ReadInt(root, "mhz", 0);
		GameFrameSample sample = CurrentFpsSample(_lastTargetPid);
		lock (_hwLock)
		{
			if (EpochParked)
			{
				return new
				{
					ok = false,
					error = "S0 礼让中，未下发请求。"
				};
			}
			TryEnsurePawnIoReadyLocked();
			string error;
			bool ok = ApplyIgpuClockLocked(targetMhz, out error);
			return StatusResponse(ok, error, sample);
		}
	}

	private object HandleSetFanCommand(JsonElement root)
	{
		JsonElement value;
		string mode = (root.TryGetProperty("mode", out value) ? value.GetString() : "auto") ?? "auto";
		int percent = Math.Clamp(ReadInt(root, "percent", 55), 0, 100);
		JsonElement value2;
		int value3;
		int? num = ((root.TryGetProperty("riseDelaySeconds", out value2) && value2.TryGetInt32(out value3)) ? new int?(FanRiseDelayController.ClampDelaySeconds(value3)) : null);
		GameFrameSample sample = CurrentFpsSample(_lastTargetPid);
		List<FanCurvePoint>? list = null;
		if (root.TryGetProperty("curvePoints", out var value4) && value4.ValueKind == JsonValueKind.Array)
		{
			list = JsonSerializer.Deserialize<List<FanCurvePoint>>(value4.GetRawText(), JsonOpts);
		}
		JsonElement value5;
		bool? flag = ((root.TryGetProperty("externalFan", out value5) && (value5.ValueKind == JsonValueKind.True || value5.ValueKind == JsonValueKind.False)) ? new bool?(value5.GetBoolean()) : null);
		JsonElement value6;
		string? text = ((root.TryGetProperty("externalFanMode", out value6) && value6.ValueKind == JsonValueKind.String) ? NormalizeExternalFanMode(value6.GetString()) : null);
		JsonElement value7;
		int value8;
		int? num2 = ((root.TryGetProperty("externalFanPercent", out value7) && value7.TryGetInt32(out value8)) ? new int?(Math.Clamp(value8, 0, 100)) : null);
		bool flag2 = FanSleepResumeController.NormalizeDesiredMode(mode) == "auto";
		JsonElement value9;
		bool heartbeat = root.TryGetProperty("fanHeartbeat", out value9) && value9.ValueKind == JsonValueKind.True;
		JsonElement value10;
		string? expected = ((root.TryGetProperty("expectedFanLease", out value10) && value10.ValueKind == JsonValueKind.String) ? value10.GetString() : null);
		lock (_hwLock)
		{
			if (EpochParked)
			{
				return new
				{
					ok = false,
					error = "S0 礼让中，未下发请求。"
				};
			}
			if (_resumeFanHeld && heartbeat && !flag2)
			{
				return StatusResponse(ok: false, "已暂停自动恢复风扇；手动切换一次可重新接管", sample);
			}
			if (!_fanLease.TryAccept(flag2, heartbeat, expected))
			{
				return StatusResponse(ok: false, "风扇接管编号已变动；本次未改变控制，请刷新后重试", sample);
			}
			if (_fanRange.Active)
			{
				if (heartbeat)
				{
					return StatusResponse(ok: false, "风扇标定中，已跳过心跳重写", sample);
				}
				_fanRange.Interrupt("风扇控制已切换", forceAuto: true);
			}
			if (!heartbeat && !flag2)
			{
				_resumeFanHeld = false;
			}
			_fanCommandState = "received";
			TryEnsurePawnIoReadyLocked();
			if (text != null)
			{
				_externalFanMode = (BoardSupportsExternalFan ? text : "off");
				_externalFanControl = _externalFanMode != "off";
			}
			else if (flag.HasValue)
			{
				_externalFanMode = ((flag.Value && BoardSupportsExternalFan) ? "follow" : "off");
				_externalFanControl = _externalFanMode != "off";
			}
			if (num2.HasValue)
			{
				_externalFanPercent = num2.Value;
			}
			var (tempC, requireCurrentThermal) = ResolveFanTemperatureLocked(mode);
			if (tempC > 0)
			{
				_lastTempC = tempC;
			}
			_lastFanHeartbeatUtc = DateTime.UtcNow;
			if (num.HasValue)
			{
				_fanRiseDelaySeconds = num.Value;
			}
			if (_fanController.IsSuspended)
			{
				_fanCommandState = "suspended";
				return StatusResponse(ok: true, string.Empty, sample);
			}
			_fanController.RecordClientSetFan(mode, tempC, _lastFanHeartbeatUtc);
			if (list != null && list.Count > 0)
			{
				_activeCurvePoints = FanCurveEvaluator.NormalizePoints(list);
			}
			object obj;
			if (!HasFanControlHardwareLocked())
			{
				string text2 = (string.IsNullOrWhiteSpace(_dmiBoard) ? "未知主板" : _dmiBoard);
				if (!IsSupportedGpdEcBoard(_dmiBoard))
				{
					HandheldDeviceSpec? handheldSpec = _handheldSpec;
					if ((object?)handheldSpec == null || !handheldSpec.HasVerifiedFanWrite)
					{
						obj = "风扇直控支持已适配掌机（GPD / ROG / Legion Go / AYANEO / ONEXPLAYER / AOKZOE / AYN / LingLong）；当前设备 [" + text2 + "] 已安全保持 BIOS 自动温控";
						goto IL_0630;
					}
				}
				obj = "风扇硬件通道尚未就绪，请检查 PawnIO / 厂商驱动后重试";
				goto IL_0630;
			}
			if (tempC == 0 && FanSleepResumeController.NormalizeDesiredMode(mode) != "auto")
			{
				_manualFanPercent = (mode.Equals("turbo", StringComparison.OrdinalIgnoreCase) ? 100 : percent);
				FanWatchdogDecision fanWatchdogDecision = _fanController.EvaluateWatchdogTick(_lastFanHeartbeatUtc, 0, requireCurrentThermal);
				bool released = true;
				if (fanWatchdogDecision.Action == FanWatchdogActionKind.TemporaryThermalFallbackToAuto)
				{
					WithNamedMutex("Global\\Access_ISABUS.HTP.Method", delegate
					{
						released = ApplyFanModeLocked("auto", _manualFanPercent, 0);
					});
				}
				_fanCommandState = "waiting-temperature";
				return StatusResponse(released, released ? string.Empty : "未能确认风扇已回到 BIOS 自动", sample, false);
			}
			bool writeOk = false;
			WithNamedMutex("Global\\Access_ISABUS.HTP.Method", delegate
			{
				writeOk = ApplyFanModeLocked(mode, percent, tempC, !heartbeat);
				SampleFanRpmsLocked();
			});
			if (!writeOk && !_brandBackend.IsReady)
			{
				ReinitializeEcHandleLocked();
				if (_ecReady && _ecHandle != 0)
				{
					WithNamedMutex("Global\\Access_ISABUS.HTP.Method", delegate
					{
						writeOk = ApplyFanModeLocked(mode, percent, tempC, !heartbeat);
						SampleFanRpmsLocked();
					});
				}
			}
			if (writeOk && !heartbeat)
			{
				_controlFailures.Remove("风扇");
			}
			_fanCommandState = ((!writeOk) ? "pending" : (flag2 ? _fanAutoEvidence : ((ResolveFanPwmChannel() == FanPwmChannelKind.BrandApi) ? "oem-ack" : "control-readback")));
			return StatusResponse(writeOk, writeOk ? string.Empty : "风扇硬件写入校验失败", sample);
			IL_0630:
			string error = (string)obj;
			return StatusResponse(ok: false, error, sample);
		}
	}

	private object HandlePowerEventCommand(JsonElement root)
	{
		JsonElement value;
		string a = (root.TryGetProperty("state", out value) ? value.GetString() : "") ?? string.Empty;
		JsonElement value2;
		string source = (root.TryGetProperty("source", out value2) ? value2.GetString() : "PipeClient") ?? "PipeClient";
		if (string.Equals(a, "resume_policy", StringComparison.Ordinal))
		{
			JsonElement value3;
			bool flag = root.TryGetProperty("sleepGuard", out value3);
			if (flag)
			{
				flag = (int)(value3.ValueKind - 5) <= 1;
			}
			if (flag)
			{
				SetEpochPreference(value3.GetBoolean());
			}
			lock (_hwLock)
			{
				bool flag2 = root.TryGetProperty("fan", out var value4);
				if (flag2)
				{
					flag2 = (int)(value4.ValueKind - 5) <= 1;
				}
				if (flag2)
				{
					_resumeFanEnabled = value4.GetBoolean();
				}
				flag2 = root.TryGetProperty("charge", out var value5);
				if (flag2)
				{
					flag2 = (int)(value5.ValueKind - 5) <= 1;
				}
				if (flag2)
				{
					_resumeChargeEnabled = value5.GetBoolean();
				}
			}
		}
		else if (string.Equals(a, "suspend", StringComparison.OrdinalIgnoreCase))
		{
			HandlePowerSuspendSignal(source);
		}
		else if (string.Equals(a, "resume", StringComparison.OrdinalIgnoreCase))
		{
			JsonElement value6;
			DateTime value7;
			DateTime? observedGapStart = ((root.TryGetProperty("gapStartUtc", out value6) && value6.ValueKind == JsonValueKind.String && value6.TryGetDateTime(out value7)) ? new DateTime?(value7) : null);
			HandlePowerResumeSignal(source, observedGapStart);
		}
		if (EpochParked)
		{
			return new
			{
				ok = true,
				s0Guard = _epochStatus
			};
		}
		GameFrameSample sample = CurrentFpsSample(_lastTargetPid);
		lock (_hwLock)
		{
			return StatusResponse(ok: true, string.Empty, sample);
		}
	}

	private object HandleGpdServiceCommand(JsonElement root)
	{
		JsonElement value;
		int num = SetGpdServicePaused(root.TryGetProperty("paused", out value) && value.GetBoolean());
		GameFrameSample sample = CurrentFpsSample(_lastTargetPid);
		lock (_hwLock)
		{
			_lastGpdSvcCheckUtc = DateTime.MinValue;
			return StatusResponse(num == 0, (num == 0) ? string.Empty : $"切换 GPDToolService 状态失败 (code={num})", sample);
		}
	}

	private object HandleProbeHardwareCommand(JsonElement root)
	{
		lock (_hwLock)
		{
			if (EpochParked)
			{
				return new
				{
					ok = false,
					error = "S0 礼让中，未下发请求。"
				};
			}
			TryEnsurePawnIoReadyLocked();
			HardwareEcProbeSnapshot probe = RunReadOnlyEcProbeLocked();
			return new
			{
				ok = true,
				error = string.Empty,
				probe = probe
			};
		}
	}

	private bool TrackControlStepLocked(string module, Func<ControlStep> action)
	{
		ControlStep controlStep;
		try
		{
			controlStep = action();
		}
		catch (Exception ex)
		{
			controlStep = ControlStep.Fail(ex.Message);
		}
		if (controlStep.Success.GetValueOrDefault())
		{
			_controlFailures.Remove(module);
		}
		if ((!controlStep.Success).GetValueOrDefault())
		{
			int item = _controlFailures.GetValueOrDefault(module).Count;
			_controlFailures[module] = ((item < int.MaxValue) ? (item + 1) : item, controlStep.Error);
		}
		return controlStep.Success != false;
	}

	private void NoteControlCycleFailure(string stage, Exception? ex)
	{
		Exception? ex2 = ex;
		string stage2 = stage;
		lock (_hwLock)
		{
			TrackControlStepLocked("风扇", () => ControlStep.Fail(string.IsNullOrWhiteSpace(ex2?.Message) ? stage2 : (stage2 + ": " + ex2.Message)));
		}
	}

	private HardwareDaemonStatus BuildStatusSnapshotLocked(GameFrameSample sample)
	{
		int fps = sample.Fps;
		double frameTimeMs = sample.FrameTimeMs;
		int sourcePid = sample.SourcePid;
		if (DateTime.UtcNow - _lastGpdSvcCheckUtc > TimeSpan.FromSeconds(8.0))
		{
			(bool, bool) tuple = ProbeWindowsServiceState("GPDToolService");
			_cachedGpdSvcExists = tuple.Item1;
			_cachedGpdSvcRunning = tuple.Item2;
			_lastGpdSvcCheckUtc = DateTime.UtcNow;
		}
		bool igpuClockSupported = (string.Equals(_smuChannel, "intel-msr", StringComparison.Ordinal) ? _intelGpuClock.IsAvailable : (_smuReady && _amdSmuProfile.SupportsGfxClockLock));
		string fanBackend = ResolveFanBackendName();
		double? low = sample.Low;
		PresentSamples.Reading? reading = ((fps > 0) ? null : _fpsTracker?.GlobalReading(Volatile.Read(ref _hudPid)));
		int num = reading?.Pid ?? sourcePid;
		string text = (reading.HasValue ? "global-ETW" : ((fps > 0) ? _fpsOrigin : "no-sample"));
		if (num != _hudPid || text != _hudOrigin)
		{
			lock (_fpsLock)
			{
				NoteFps($"HUD {text} pid={num}");
				_hudOrigin = text;
				Volatile.Write(ref _hudPid, num);
			}
		}
		PresentSamples.Reading? reading2 = _fpsTracker?.FrameGenHostReading();
		int num2 = ((!reading2.HasValue) ? (-1) : EtwPresentFpsTracker.SampleAgeMs(reading2.GetValueOrDefault().Anchor));
		var tdpContext = _tdpWriteContext.Observe(ReadTdpOnAc());
		return new HardwareDaemonStatus
		{
			DaemonVersion = CurrentDaemonVersion,
			TdpWriteContext = (EpochParked || Volatile.Read(ref _tdpPowerSuspended) != 0 || !_smuReady) ? null : tdpContext.Token,
			TdpWriteOnAc = tdpContext.OnAc,
			ServiceInstalled = true,
			ServiceRunning = true,
			PawnIoInstalled = _pawnIoInstalled,
			SmuReady = _smuReady,
			EcReady = HasFanControlHardwareLocked(),
			DmiBoard = _dmiBoard,
			AppliedTdpWatts = _appliedTdpWatts,
			AppliedSlowWatts = _appliedSlowWatts,
			AppliedFastWatts = _appliedFastWatts,
			TdpLockActive = _tdpLockActive,
			PmTableVersion = _pmTableVersion,
			TdpReadbackUtc = ((_lastPmReadUtc == DateTime.MinValue) ? null : new DateTime?(_lastPmReadUtc)),
			HwStapmLimitWatts = _hwStapmLimitWatts,
			HwSlowLimitWatts = _hwSlowLimitWatts,
			HwFastLimitWatts = _hwFastLimitWatts,
			FanMode = _fanMode,
			FanControlLease = _fanLease.Current,
			FanAutoEvidence = _fanAutoEvidence,
			FanCommandState = _fanCommandState,
			ManualFanPercent = _manualFanPercent,
			Fan1RpmReadback = _readRpm1,
			Fan2RpmReadback = _readRpm2,
			FanRpmSampleUtc = _readRpmAt,
			FanDutyReadbackPercent = ((_fanMode != "auto" && !_fanReleasePending) ? OemHardwareSafety.ActualDuty(ResolveFanPwmChannel()==FanPwmChannelKind.BrandApi,_readDuty) : null),
			FanDutySampleUtc = _readDutyAt,
			FanRpm = _lastFanRpm,
			Fan2Rpm = _lastFan2Rpm,
			AppliedFanPwm = _appliedFanPwm,
			AppliedFanPercent = ComputeAppliedFanPercentLocked(),
			GpdServiceExists = _cachedGpdSvcExists,
			GpdServiceRunning = _cachedGpdSvcRunning,
			CpuTempC = _lastSmuCpuTempC,
			CpuPackagePowerWatts = _hasIntelEnergyPrev && Environment.TickCount64-_lastIntelEnergyTickMs<=5000 ? _lastIntelCpuPowerWatts : null,
			FpsTargetPid = _renderRoot,
			DesktopMode = (_renderRoot <= 4 || (_launcher && fps <= 0)),
			DesktopFps = ((_renderRoot <= 4 || (_launcher && fps <= 0)) ? (_fpsTracker?.DesktopRate() ?? 0) : 0),
			CurrentFps = fps,
			FrameTimeMs = frameTimeMs,
			FpsPid = sourcePid,
			GameFpsSampleValid = (fps > 0 && sourcePid > 4 && sample.AgeMs <= 2500),
			GameFpsSource = (sample.Source ?? string.Empty),
			GameFpsStream = (sample.Stream ?? string.Empty),
			GameFpsSampleStamp = sample.Stamp,
			NativeGamePresentSummary = sample.Summary,
			GameFpsSampleAgeMs = ((fps > 0) ? sample.AgeMs : (-1)),
			GameFpsObservedAtMs = ((fps > 0) ? (Environment.TickCount64 - sample.AgeMs) : (-1)),
			GameFpsState = ((fps > 0) ? "measured" : _fpsOrigin),
			HudFpsSource = (reading.HasValue ? "global-etw" : (sample.Source ?? string.Empty)),
			HudFpsProcessName = ((num > 4) ? EtwPresentFpsTracker.ProcessLabel(num) : string.Empty),
			FpsLow1 = low,
			HudPid = num,
			HudFps = (reading?.Fps ?? fps),
			HudFrameMs = (reading?.FrameMs ?? frameTimeMs),
			HudLow = (reading.HasValue ? reading.Value.LowFps : low),
			LastError = _lastError,
			SmuChannel = (string.IsNullOrEmpty(_smuChannel) ? "unknown" : _smuChannel),
			CpuVendor = _cpuVendor,
			ControlDegraded = (_consecutiveControlFailures >= 5),
			ControlDegradedReason = ((_consecutiveControlFailures >= 5) ? $"硬件控制连续 {_consecutiveControlFailures} 个周期失败（{_lastControlError}），相关控制未确认生效" : string.Empty),
			ConsecutiveControlFailures = _consecutiveControlFailures,
			AmdCpuCodeName = (string.Equals(_smuChannel, "amd-smu", StringComparison.Ordinal) ? _amdSmuProfile.CodeName.ToString() : string.Empty),
			AmdCpuFamily = (string.Equals(_smuChannel, "amd-smu", StringComparison.Ordinal) ? _amdSmuProfile.Family.ToString() : string.Empty),
			AppliedIgpuClockMhz = _appliedIgpuClockMhz,
			IgpuClockSupported = igpuClockSupported,
			UndervoltSupported = _undervoltSupported,
			UndervoltProbed = _undervoltProbed,
			UndervoltBackend = ResolveUndervoltBackendLocked(),
			UndervoltReason = _undervoltReason,
			AppliedUndervoltSummary = _appliedUndervoltSummary,
			UndervoltReadbackVerified = _undervoltReadbackVerified,
			FanRiseDelaySeconds = _fanRiseDelaySeconds,
			FrameGenHostFps = (reading2?.Fps ?? 0),
			FrameGenHostPid = (reading2?.Pid ?? 0),
			FrameGenHostSampleAgeMs = num2,
			FrameGenHostObservedAtMs = ((num2 >= 0) ? (Environment.TickCount64 - num2) : (-1)),
			FrameGenHostActive = (reading2.HasValue && reading2.GetValueOrDefault().Fps > 0 && num2 >= 0 && num2 <= 1500),
			DisplayFlips = (_fpsTracker?.DisplayFlipSnapshots() ?? Array.Empty<DisplayFlipMonitorStatus>()),
			HandheldBrand = (((object?)_ecBoardSpec != null) ? "GPD" : (_handheldSpec?.Brand ?? string.Empty)),
			FanBackend = fanBackend,
			ExternalFanSupported = (_ecBoardSpec?.HasExternalFan ?? false),
			ExternalFanControl = _externalFanControl,
			ExternalFanMode = _externalFanMode,
			ExternalFanPercent = _externalFanPercent
		};
	}

	private static string NormalizeExternalFanMode(string? raw)
	{
		string text = (raw ?? string.Empty).Trim().ToLowerInvariant();
		if (!(text == "follow"))
		{
			if (text == "independent")
			{
				return "independent";
			}
			return "off";
		}
		return "follow";
	}

	private string ResolveFanBackendName()
	{
		if (_brandBackend.IsReady)
		{
			return _brandBackend.Kind.ToString();
		}
		if ((object?)_ecBoardSpec != null)
		{
			return $"GpdPawnIoEc({_ecBoardSpec.EcFamily})";
		}
		HandheldDeviceSpec? handheldSpec = _handheldSpec;
		if ((object?)handheldSpec != null && handheldSpec.FanBackend == HandheldFanBackendKind.GenericPawnIoSuperIo && _ecReady)
		{
			return "SuperIO(" + handheldSpec.Brand + ")";
		}
		return "BiosAuto";
	}

	private static void EnsurePawnIoDriverRunning()
	{
		try
		{
			if (RunScCommand("query PawnIO") == 0)
			{
				RunScCommand("config PawnIO start= auto");
				RunScCommand("start PawnIO");
				Thread.Sleep(250);
			}
		}
		catch
		{
		}
	}

	public static int InstallAndStartService()
	{
		try
		{
			EnsurePawnIoDriverRunning();
			string text = Environment.ProcessPath ?? throw new InvalidOperationException("无法确定当前 MaxTool.exe 路径。");
			string value = "\"" + text + "\" --hw-service";
			var (flag, flag2) = ProbeWindowsServiceState("MaxToolHardwareSvc");
			if (flag && flag2)
			{
				RunScCommand("stop MaxToolHardwareSvc");
				Thread.Sleep(600);
			}
			if (flag)
			{
				RunScCommand($"config {"MaxToolHardwareSvc"} binPath= \"{value}\" start= auto");
			}
			else
			{
				int num = RunScCommand($"create {"MaxToolHardwareSvc"} binPath= \"{value}\" start= auto DisplayName= \"MaxTool Hardware Control Service\"");
				if (num != 0)
				{
					return num;
				}
				RunScCommand("description MaxToolHardwareSvc \"Provides signed PawnIO Ryzen SMU TDP and GPD EC fan control for MaxTool without repeated UAC prompts.\"");
			}
			using ServiceController serviceController = new ServiceController("MaxToolHardwareSvc");
			if (serviceController.Status != ServiceControllerStatus.Running)
			{
				serviceController.Start();
				serviceController.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(8.0));
			}
			return 0;
		}
		catch
		{
			return 1;
		}
	}

	public static int UninstallService()
	{
		try
		{
			var (flag, flag2) = ProbeWindowsServiceState("MaxToolHardwareSvc");
			if (!flag)
			{
				return 0;
			}
			if (flag2)
			{
				RunScCommand("stop MaxToolHardwareSvc");
				Thread.Sleep(500);
			}
			return RunScCommand("delete MaxToolHardwareSvc");
		}
		catch
		{
			return 1;
		}
	}

    private static readonly object GpdServiceControlGate=new object();
    public static int SetGpdServicePaused(bool paused)
    {
        const string name="GPDToolService";
        lock(GpdServiceControlGate)
        {
            try
            {
                using var controller=new ServiceController(name);
                // This is a temporary pause/resume, not a startup configuration tool.
                // Never change StartType. Disabled services fail rather than silently enabling.
                var target=paused ? ServiceControllerStatus.Stopped : ServiceControllerStatus.Running;
                ServiceControllerStatus Read(){controller.Refresh();return controller.Status;}
                bool ok=OemHardwareSafety.ReachTemporaryServiceState(Read,target,()=>
                {
                    if(paused){if(Read()!=ServiceControllerStatus.StopPending)controller.Stop();}
                    else if(Read()!=ServiceControllerStatus.StartPending)controller.Start();
                },()=>controller.WaitForStatus(target,TimeSpan.FromSeconds(4)));
                return ok ? 0 : 1;
            }
            catch { return 1; }
            finally { _svcStateCache.TryRemove(name,out _); }
        }
    }

	public static (bool Exists, bool Running) ProbeWindowsServiceState(string serviceName)
	{
		long tickCount = Environment.TickCount64;
		if (_svcStateCache.TryGetValue(serviceName, out (long, bool, bool) value) && tickCount - value.Item1 < 5000)
		{
			return (Exists: value.Item2, Running: value.Item3);
		}
		(bool, bool) result;
		try
		{
			using ServiceController serviceController = new ServiceController(serviceName);
			ServiceControllerStatus status = serviceController.Status;
			result = (true, status == ServiceControllerStatus.Running);
		}
		catch
		{
			result = (false, false);
		}
		_svcStateCache[serviceName] = (tickCount, result.Item1, result.Item2);
		return result;
	}

	private static int RunScCommand(string arguments)
	{
		using Process? process = Process.Start(new ProcessStartInfo
		{
			FileName = "sc.exe",
			Arguments = arguments,
			UseShellExecute = false,
			CreateNoWindow = true
		});
		if (process == null)
		{
			return 1;
		}
		process.WaitForExit(10000);
		return process.ExitCode;
	}

	private void InitializePawnIo()
	{
		lock (_hwLock)
		{
			InitializePawnIoLocked();
		}
	}

	private bool HasFanControlHardwareLocked()
	{
		if (!_brandBackend.IsReady)
		{
			if (_ecReady)
			{
				return _ecHandle != 0;
			}
			return false;
		}
		return true;
	}

	private bool NeedsSuperIoFanInitLocked()
    {
        // Opening a raw EC slot requires the separately verified manufacturer/model tuple;
        // the human-readable DMI label (or charge-only match) is never authority for fan I/O.
        return _ecBoardSpec?.ControlLevel == GpdEcControlLevel.VerifiedReadWrite ||
            _handheldSpec is {HasVerifiedFanWrite:true, FanBackend:HandheldFanBackendKind.GenericPawnIoSuperIo, LpcIoSlot:>=0};
    }

	private void TryEnsurePawnIoReadyLocked()
	{
		HandheldDeviceSpec? handheldSpec = _handheldSpec;
		bool flag = (((object?)handheldSpec != null && (uint)(handheldSpec.FanBackend - 2) <= 1u) ? true : false);
		bool flag2 = flag && !_brandBackend.IsReady;
		bool flag3 = NeedsSuperIoFanInitLocked() && (!_ecReady || _ecHandle == 0);
		if ((!_smuReady || _smuHandle == 0 || flag2 || flag3) && !(DateTime.UtcNow - _lastPawnIoInitAttemptUtc < TimeSpan.FromMilliseconds(_pawnIoInitRetryDelayMs)))
		{
			InitializePawnIoLocked();
			bool flag4 = (_smuReady && _smuHandle != 0) || string.Equals(_smuChannel, "none", StringComparison.Ordinal);
			_pawnIoInitRetryDelayMs = (flag4 ? 250 : Math.Min(4000, _pawnIoInitRetryDelayMs * 2));
		}
	}

	private void InitializePawnIoLocked()
	{
		_lastPawnIoInitAttemptUtc = DateTime.UtcNow;
		ResolveDeviceIdentityLocked();
		TryInitializeVendorFanBackendLocked();
		if (string.IsNullOrEmpty(_cpuVendor))
		{
			_cpuVendor = ReadCpuVendorLabel();
		}
		if (string.Equals(_cpuVendor, "ARM", StringComparison.OrdinalIgnoreCase))
		{
			_smuChannel = "none";
			_pawnIoInstalled = File.Exists("C:\\Program Files\\PawnIO\\PawnIOLib.dll");
			_lastError = string.Empty;
			return;
		}
		bool flag = string.Equals(_cpuVendor, "Intel", StringComparison.OrdinalIgnoreCase);
		_smuChannel = (flag ? "intel-msr" : "amd-smu");
		_pawnIoInstalled = File.Exists("C:\\Program Files\\PawnIO\\PawnIOLib.dll");
		if (!_pawnIoInstalled)
		{
			_lastError = "未检测到 PawnIO 驱动 (C:\\Program Files\\PawnIO\\PawnIOLib.dll)，请先安装官方 PawnIO 驱动（pawnio.eu）";
		}
		else if (EnsurePawnIoLibraryLoaded() && _pawnOpen != null && _pawnLoad != null && _pawnExecute != null && _pawnClose != null)
		{
			_lastError = string.Empty;
			string moduleDir = Path.Combine(AppContext.BaseDirectory, "Assets", "PawnIO");
			if (!_smuReady || _smuHandle == 0)
			{
				TryOpenSmuModuleLocked(moduleDir, flag);
			}
			if ((!_ecReady || _ecHandle == 0) && !_brandBackend.IsReady && NeedsSuperIoFanInitLocked())
			{
				TryOpenLpcIoModuleLocked(moduleDir);
			}
		}
	}

	private void ResolveDeviceIdentityLocked()
	{
		if (string.IsNullOrEmpty(_dmiBoard))
		{
			_dmiBoard = ReadDmiBoardLabel();
		}
		if ((object?)_ecBoardSpec == null || (object?)_handheldSpec == null)
		{
			(string, string, string, string, string) tuple = ReadDmiBiosDetails();
			if ((object?)_ecBoardSpec == null)
			{
				_ecBoardSpec = GpdBoardHardwareCatalog.Match(tuple.Item1, tuple.Item2, tuple.Item3, tuple.Item4);
			}
			if ((object?)_handheldSpec == null)
			{
				_handheldSpec = HandheldBrandCatalog.Match(tuple.Item1, tuple.Item2, tuple.Item3);
			}
		}
	}

	private void TryInitializeVendorFanBackendLocked()
	{
		if ((object?)_ecBoardSpec == null && !_brandBackend.IsReady)
		{
			HandheldDeviceSpec? handheldSpec = _handheldSpec;
			bool flag = (((object?)handheldSpec != null && (uint)(handheldSpec.FanBackend - 2) <= 1u) ? true : false);
			if (flag && _brandBackend.TryInitialize(_handheldSpec))
			{
				_ecReady = true;
				SampleFanRpmsLocked();
			}
		}
	}

	private bool EnsurePawnIoLibraryLoaded()
	{
		if (_pawnIoLib != 0)
		{
			return true;
		}
		try
		{
			string? text = ResolvePawnIoLibPath();
			if (text == null || !NativeLibrary.TryLoad(text, out _pawnIoLib))
			{
				_lastError = "加载 PawnIOLib.dll 失败";
				return false;
			}
			_pawnOpen = Marshal.GetDelegateForFunctionPointer<PawnIoOpenDelegate>(NativeLibrary.GetExport(_pawnIoLib, "pawnio_open"));
			_pawnLoad = Marshal.GetDelegateForFunctionPointer<PawnIoLoadDelegate>(NativeLibrary.GetExport(_pawnIoLib, "pawnio_load"));
			_pawnExecute = Marshal.GetDelegateForFunctionPointer<PawnIoExecuteDelegate>(NativeLibrary.GetExport(_pawnIoLib, "pawnio_execute"));
			_pawnClose = Marshal.GetDelegateForFunctionPointer<PawnIoCloseDelegate>(NativeLibrary.GetExport(_pawnIoLib, "pawnio_close"));
			return true;
		}
		catch (Exception ex)
		{
			_lastError = "初始化 PawnIO 导出函数失败: " + ex.Message;
			return false;
		}
	}

	private void TryOpenSmuModuleLocked(string moduleDir, bool isIntel)
	{
		_tdpWriteContext.Invalidate();
		string text = (isIntel ? "IntelMSR.bin" : "RyzenSMU.bin");
		string path = Path.Combine(moduleDir, text);
		if (!File.Exists(path))
		{
			return;
		}
		try
		{
			if (_pawnOpen == null || _pawnLoad == null || _pawnClose == null || _pawnExecute == null) return;
			byte[] array = File.ReadAllBytes(path);
			int num = _pawnOpen(out _smuHandle);
			if (num < 0 || _smuHandle == 0)
			{
				_lastError = FormatPawnIoOpenError(isIntel ? "IntelMSR" : "SMU", num);
				return;
			}
			num = _pawnLoad(_smuHandle, array, (nuint)array.Length);
			if (num < 0)
			{
				_lastError = $"加载 {text} 失败 (0x{num:X8})";
				_pawnClose(_smuHandle);
				_smuHandle = 0;
			}
			else
			{
				_smuReady = true;
				if (isIntel)
				{
					InitializeIntelRaplCalibrationLocked();
				}
				else
				{
					ProbeAmdSmuCodeNameLocked();
				}
			}
		}
		catch (Exception ex)
		{
			_lastError = text + " 初始化异常: " + ex.Message;
		}
	}

	private void TryOpenLpcIoModuleLocked(string moduleDir)
	{
		if (!NeedsSuperIoFanInitLocked()) return;
		string path = Path.Combine(moduleDir, "LpcIO.bin");
		if (!File.Exists(path))
		{
			return;
		}
		try
		{
			if (_pawnOpen == null || _pawnLoad == null || _pawnClose == null || _pawnExecute == null) return;
			byte[] array = File.ReadAllBytes(path);
			int num = _pawnOpen(out _ecHandle);
			if (num < 0 || _ecHandle == 0)
			{
				if (string.IsNullOrEmpty(_lastError))
				{
					_lastError = FormatPawnIoOpenError("EC", num);
				}
				return;
			}
			num = _pawnLoad(_ecHandle, array, (nuint)array.Length);
			if (num < 0)
			{
				_pawnClose(_ecHandle);
				_ecHandle = 0;
				return;
			}
			GpdBoardEcSpec? ecBoardSpec = _ecBoardSpec;
			int num2;
			if ((object?)ecBoardSpec == null)
			{
				HandheldDeviceSpec? handheldSpec = _handheldSpec;
				num2 = (((object?)handheldSpec == null || handheldSpec.LpcIoSlot < 0) ? 1 : handheldSpec.LpcIoSlot);
			}
			else
			{
				num2 = ecBoardSpec.LpcIoSlot;
			}
			int slot = num2;
			WithNamedMutex("Global\\Access_ISABUS.HTP.Method", delegate
			{
				ulong[] inBuf = new ulong[1] { (ulong)slot };
				if (_pawnExecute(_ecHandle, "ioctl_select_slot", inBuf, 1u, Array.Empty<ulong>(), 0u, out var _) >= 0)
				{
					_ecReady = true;
					SampleFanRpmsLocked();
				}
			});
		}
		catch (Exception ex)
		{
			if (string.IsNullOrEmpty(_lastError))
			{
				_lastError = "LpcIO 初始化异常: " + ex.Message;
			}
		}
	}

	private int ReadSmuCpuTempLocked()
	{
		if (!_smuReady || _smuHandle == 0 || _pawnExecute == null)
		{
			return 0;
		}
		if (string.Equals(_smuChannel, "intel-msr", StringComparison.Ordinal))
		{
			return ReadIntelCpuTempLocked();
		}
		int temp = 0;
		WithNamedMutex("Global\\Access_PCI", delegate
		{
			if (ReadSmuReg(366592u, out var value))
			{
				int num = ZenThermalDecoder.DecodeTctlTempC(value);
				if (num > 0)
				{
					temp = num;
				}
			}
		});
		return temp;
	}

	private int TrySampleSmuCpuTempLocked()
	{
		try
		{
			int num = ReadSmuCpuTempLocked();
			_lastSmuCpuTempC = ((num >= 1 && num <= 115) ? num : 0);
		}
		catch
		{
			_lastSmuCpuTempC = 0;
		}
		return _lastSmuCpuTempC;
	}

	private bool ApplyStrixHaloTdpLocked(int watts, int slowWatts, int fastWatts, bool? expectedOnAc, string? expectedPowerContext, out string error, bool allowReinitRetry = true)
	{
		_tdpCommandWrites = new TdpChannelWrites(null, null, null);
		if (!TdpContextCurrent(expectedOnAc, expectedPowerContext))
		{
			error = StaleTdpContextError;
			return false;
		}
		if (string.Equals(_smuChannel, "intel-msr", StringComparison.Ordinal))
		{
			bool num = ApplyIntelMsrTdpLocked(watts, slowWatts, fastWatts, expectedOnAc, expectedPowerContext, out error);
			if (num)
			{
				_tdpCommandWrites = new TdpChannelWrites(true, null, true);
			}
			return num;
		}
		if (!_smuReady || _smuHandle == 0 || _pawnExecute == null)
		{
			error = (string.IsNullOrEmpty(_lastError) ? "RyzenSMU 尚未就绪" : _lastError);
			return false;
		}
		if (_amdSmuProfile.CodeName == AmdCpuCodeName.Unknown)
		{
			error = "AMD 型号未确认，功耗只读；本次未写入";
			return false;
		}
		uint stapmMw = (uint)(watts * 1000);
		uint slowMw = (uint)(slowWatts * 1000);
		uint fastMw = (uint)(fastWatts * 1000);
		string localError = string.Empty;
		bool contextRejected = false;
		bool Current()
		{
			if (!contextRejected && TdpContextCurrent(expectedOnAc, expectedPowerContext)) return true;
			contextRejected = true;
			return false;
		}
		bool WriteChecked(uint command, uint value, out int responseCode)
		{
			responseCode = 0;
			return Current() && SendMp1MailboxCommand(command, value, out responseCode, Current);
		}
		WithNamedMutex("Global\\Access_PCI", delegate
		{
			AmdSmuMailboxProfile amdSmuProfile = _amdSmuProfile;
			int responseCode;
			bool flag = WriteChecked(amdSmuProfile.CmdStapmLimit, stapmMw, out responseCode);
			int responseCode2;
			bool value = WriteChecked(amdSmuProfile.CmdFastLimit, fastMw, out responseCode2);
			bool value2 = WriteChecked(amdSmuProfile.CmdSlowLimit, slowMw, out responseCode2);
			if (amdSmuProfile.CmdSlowTime != 0)
			{
				WriteChecked(amdSmuProfile.CmdSlowTime, 5u, out responseCode2);
			}
			if (amdSmuProfile.CmdApuSlowLimit != 0)
			{
				WriteChecked(amdSmuProfile.CmdApuSlowLimit, slowMw, out responseCode2);
			}
			_tdpCommandWrites = new TdpChannelWrites(flag, value2, value);
			if (!flag && Current())
			{
				ulong[] inBuf = new ulong[7] { 49uL, stapmMw, 0uL, 0uL, 0uL, 0uL, 0uL };
				ulong[] outBuf = new ulong[6];
				nuint returnSize;
				int num3 = _pawnExecute(_smuHandle, "ioctl_send_smu_command", inBuf, 7u, outBuf, 6u, out returnSize);
				_tdpCommandWrites = _tdpCommandWrites.WithSustainedFallback(num3 >= 0);
				if (num3 < 0)
				{
					localError = $" ({amdSmuProfile.Family} MP1={responseCode}, PSMU=0x{num3:X8})";
				}
			}
		});
		if (!Current())
		{
			// Some stages might already have accepted before the edge. Never claim
			// rollback or success; do not continue, fallback, or blindly restore old watts.
			error = StaleTdpContextError;
			return false;
		}
		int num2;
		if (!_tdpCommandWrites.AllAccepted)
		{
			TdpChannelWrites tdpCommandWrites = _tdpCommandWrites;
			if ((object)tdpCommandWrites != null)
			{
				bool? sustained = tdpCommandWrites.Sustained;
				if (sustained.HasValue && !sustained.GetValueOrDefault() && (!tdpCommandWrites.Slow).GetValueOrDefault())
				{
					bool? fast = tdpCommandWrites.Fast;
					if (fast.HasValue)
					{
						num2 = ((!fast.GetValueOrDefault()) ? 1 : 0);
						goto IL_017f;
					}
				}
			}
			num2 = 0;
		}
		else
		{
			num2 = 0;
		}
		goto IL_017f;
		IL_017f:
		if (((uint)num2 & (allowReinitRetry ? 1u : 0u)) != 0)
		{
			ReinitializeSmuHandleLocked();
			if (_smuReady && _smuHandle != 0)
			{
				return ApplyStrixHaloTdpLocked(watts, slowWatts, fastWatts, expectedOnAc, expectedPowerContext, out error, allowReinitRetry: false);
			}
		}
		if (_tdpCommandWrites.AllAccepted)
		{
			RecordAppliedTdp(watts, slowWatts, fastWatts);
			error = (_lastError = string.Empty);
			return true;
		}
		error = (_lastError = $"功耗写入未全部确认：上限={WriteText(_tdpCommandWrites.Sustained)}, 临时={WriteText(_tdpCommandWrites.Slow)}, 瞬时={WriteText(_tdpCommandWrites.Fast)}{localError}");
		return false;
	}

	private static string WriteText(bool? accepted)
	{
		if (accepted.HasValue)
		{
			if (accepted.GetValueOrDefault())
			{
				return "已接受";
			}
			return "未接受";
		}
		return "未知";
	}

	private void RecordAppliedTdp(int watts, int slowWatts, int fastWatts)
	{
		_appliedTdpWatts = watts;
		_appliedSlowWatts = slowWatts;
		_appliedFastWatts = fastWatts;
		_tdpLockActive = true;
		InvalidateTdpReadback();
	}

	private void InvalidateTdpReadback()
	{
		_hwStapmLimitWatts = (_hwSlowLimitWatts = (_hwFastLimitWatts = null));
		_lastPmReadUtc = DateTime.MinValue;
	}

	private void ReinitializeSmuHandleLocked()
	{
		_tdpWriteContext.Invalidate();
		if (_pawnClose != null && _smuHandle != 0)
		{
			try
			{
				_pawnClose(_smuHandle);
			}
			catch
			{
			}
		}
		_smuHandle = 0;
		_smuReady = false;
		ResetPmTableResolution();
		InitializePawnIoLocked();
	}

	private void ResetPmTableResolution()
	{
		_pmTableResolved = false;
		_pmTableUnavailable = false;
		_pmResolveFailures = 0;
	}

	private void TryRefreshPmTableLocked(bool force)
	{
		if (!_smuReady || _smuHandle == 0 || _pawnExecute == null)
		{
			return;
		}
		if (string.Equals(_smuChannel, "intel-msr", StringComparison.Ordinal))
		{
			if (force || DateTime.UtcNow - _lastPmReadUtc >= TimeSpan.FromSeconds(5.0))
			{
				ReadIntelRaplLimitsLocked();
			}
			return;
		}
		if (_resetPmOnNextRead)
		{
			ResetPmTableResolution();
			_resetPmOnNextRead = false;
		}
		if (_pmTableUnavailable || (!force && DateTime.UtcNow - _lastPmReadUtc < TimeSpan.FromSeconds(10.0)))
		{
			return;
		}
		WithNamedMutex("Global\\Access_PCI", delegate
		{
			if ((_pmTableResolved || TryResolvePmTableLocked()) && _pawnExecute(_smuHandle, "ioctl_update_pm_table", Array.Empty<ulong>(), 0u, Array.Empty<ulong>(), 0u, out var _) >= 0 && _pawnExecute(_smuHandle, "ioctl_read_pm_table", Array.Empty<ulong>(), 0u, _pmTableBuf, (nuint)_pmTableBuf.Length, out var returnSize2) >= 0 && returnSize2 >= 3)
			{
				double? hwStapmLimitWatts = ReadPmFloatWatts(0);
				double? hwFastLimitWatts = ReadPmFloatWatts(1);
				double? hwSlowLimitWatts = ReadPmFloatWatts(2);
				_hwStapmLimitWatts = hwStapmLimitWatts;
				_hwFastLimitWatts = hwFastLimitWatts;
				_hwSlowLimitWatts = hwSlowLimitWatts;
				_lastPmReadUtc = DateTime.UtcNow;
			}
		});
	}

	private bool TryResolvePmTableLocked()
	{
		if (_pawnExecute == null || _smuHandle == 0)
		{
			return false;
		}
		ulong[] array = new ulong[2];
		if (_pawnExecute(_smuHandle, "ioctl_resolve_pm_table", Array.Empty<ulong>(), 0u, array, 2u, out var _) < 0 || array[0] == 0L)
		{
			_pmResolveFailures++;
			if (_pmResolveFailures >= 3)
			{
				_pmTableUnavailable = true;
			}
			return false;
		}
		_pmResolveFailures = 0;
		_pmTableVersion = $"0x{array[0]:X8}";
		_pmTableResolved = true;
		return true;
	}

	private double? ReadPmFloatWatts(int qwordIndex)
	{
		float num = BitConverter.Int32BitsToSingle((int)(_pmTableBuf[qwordIndex] & 0xFFFFFFFFu));
		if (float.IsNaN(num) || float.IsInfinity(num) || num < 1f || num > 300f)
		{
			return null;
		}
		return Math.Round(num, 1);
	}

	private void ProbeAmdSmuCodeNameLocked()
	{
		_amdSmuProfile = AmdSmuFamilyRouter.ResolveProfile(AmdCpuCodeName.Unknown);
		if (!_smuReady || _smuHandle == 0 || _pawnExecute == null)
		{
			return;
		}
		try
		{
			ulong[] array = new ulong[1];
			if (_pawnExecute(_smuHandle, "ioctl_get_code_name", Array.Empty<ulong>(), 0u, array, 1u, out var count) >= 0 && count >= 1)
			{
				AmdCpuCodeName codeName = AmdSmuFamilyRouter.ParseCodeName((long)array[0]);
				_amdSmuProfile = AmdSmuFamilyRouter.ResolveProfile(codeName);
			}
		}
		catch
		{
			_amdSmuProfile = AmdSmuFamilyRouter.ResolveProfile(AmdCpuCodeName.Unknown);
		}
	}

	private bool ApplyIgpuClockLocked(int targetMhz, out string error)
	{
		error = string.Empty;
		int clamped = ((targetMhz > 0) ? Math.Clamp(targetMhz, 300, 3200) : 0);
		if (string.Equals(_smuChannel, "intel-msr", StringComparison.Ordinal))
		{
			var (flag, text) = _intelGpuClock.SetClockMhz(clamped);
			if (flag)
			{
				_appliedIgpuClockMhz = clamped;
				return true;
			}
			error = text;
			return false;
		}
		if (!_smuReady || _smuHandle == 0 || _pawnExecute == null)
		{
			error = (string.IsNullOrEmpty(_lastError) ? "RyzenSMU 尚未就绪，无法调节核显频率" : _lastError);
			return false;
		}
		AmdSmuMailboxProfile profile = _amdSmuProfile;
		if (!profile.SupportsGfxClockLock || profile.CmdPsmuGfxClock == 0)
		{
			error = $"当前 AMD 平台家族 ({profile.Family}) 不支持 PSMU 核显频率锁定";
			return false;
		}
		bool locked = false;
		int responseCode = 0;
		WithNamedMutex("Global\\Access_PCI", delegate
		{
			locked = SendPsmuMailboxCommand(profile.CmdPsmuGfxClock, (uint)clamped, out responseCode);
			if (!locked && clamped == 0)
			{
				ulong[] inBuf = new ulong[7] { profile.CmdPsmuGfxClock, 0uL, 0uL, 0uL, 0uL, 0uL, 0uL };
				ulong[] outBuf = new ulong[6];
				if (_pawnExecute(_smuHandle, "ioctl_send_smu_command", inBuf, 7u, outBuf, 6u, out var _) >= 0)
				{
					locked = true;
				}
			}
		});
		if (locked)
		{
			_appliedIgpuClockMhz = clamped;
			return true;
		}
		error = ((clamped == 0) ? $"恢复 AMD 核显自动频率失败 (PSMU 0x{profile.CmdPsmuGfxClock:X2} rsp={responseCode})" : $"锁定 AMD 核显频率 {clamped} MHz 失败 (PSMU 0x{profile.CmdPsmuGfxClock:X2} rsp={responseCode})");
		return false;
	}

	private bool SendMp1MailboxCommand(uint msgId, uint arg0, out int responseCode, Func<bool>? canSubmit = null)
	{
		return SendMailboxCommand(_amdSmuProfile.Mp1CmdReg, _amdSmuProfile.Mp1RspReg, _amdSmuProfile.Mp1Arg0Reg, msgId, arg0, out responseCode, canSubmit);
	}

	private bool SendPsmuMailboxCommand(uint msgId, uint arg0, out int responseCode)
	{
		return SendMailboxCommand(_amdSmuProfile.PsmuCmdReg, _amdSmuProfile.PsmuRspReg, _amdSmuProfile.PsmuArg0Reg, msgId, arg0, out responseCode);
	}

	private bool SendMailboxCommand(uint cmdReg, uint rspReg, uint arg0Reg, uint msgId, uint arg0, out int responseCode, Func<bool>? canSubmit = null)
	{
		responseCode = 0;
		if (_amdSmuProfile.CodeName == AmdCpuCodeName.Unknown || cmdReg == 0 || rspReg == 0 || arg0Reg == 0 || msgId == 0 || _pawnExecute == null || _smuHandle == 0)
		{
			return false;
		}
		if (!WaitForSmuResponse(rspReg, out var _))
		{
			return false;
		}
		// A mailbox can wait for an earlier command. Check again after that wait,
		// before its register transaction starts; never clear/preload an old request.
		// Once preparation begins, retain the existing mailbox protocol atomically;
		// an edge after it begins is reported as uncertain, and subsequent stages stop.
		if (canSubmit != null && !canSubmit()) return false;
		if (!WriteSmuReg(rspReg, 0u) || !WriteSmuReg(arg0Reg, arg0))
		{
			return false;
		}
		for (uint num = 1u; num < 6; num++)
		{
			WriteSmuReg(arg0Reg + num * 4, 0u);
		}
		if (!WriteSmuReg(cmdReg, msgId))
		{
			return false;
		}
		if (!WaitForSmuResponse(rspReg, out var response2))
		{
			return false;
		}
		responseCode = (int)response2;
		return response2 == 1;
	}

	private bool WaitForSmuResponse(uint rspReg, out uint response)
	{
		response = 0u;
		for (int i = 0; i < 2000; i++)
		{
			if (!ReadSmuReg(rspReg, out response))
			{
				return false;
			}
			if (response != 0)
			{
				return true;
			}
		}
		return false;
	}

	private bool ReadSmuReg(uint addr, out uint value)
	{
		value = 0u;
		if (_pawnExecute == null || _smuHandle == 0)
		{
			return false;
		}
		ulong[] inBuf = new ulong[1] { addr };
		ulong[] array = new ulong[1];
		if (_pawnExecute(_smuHandle, "ioctl_read_smu_register", inBuf, 1u, array, 1u, out var _) < 0)
		{
			return false;
		}
		value = (uint)(array[0] & 0xFFFFFFFFu);
		return true;
	}

	private bool WriteSmuReg(uint addr, uint value)
	{
		if (_pawnExecute == null || _smuHandle == 0)
		{
			return false;
		}
		ulong[] inBuf = new ulong[2] { addr, value };
		nuint returnSize;
		return _pawnExecute(_smuHandle, "ioctl_write_smu_register", inBuf, 2u, Array.Empty<ulong>(), 0u, out returnSize) >= 0;
	}

	private void ReinitializeEcHandleLocked()
	{
		if (_pawnClose != null && _ecHandle != 0)
		{
			try
			{
				_pawnClose(_ecHandle);
			}
			catch
			{
			}
		}
		_ecHandle = 0;
		_ecReady = false;
		InitializePawnIoLocked();
	}

	private bool ReadIntelMsrLocked(uint msr, out ulong value)
	{
		value = 0uL;
		if (!_smuReady || _smuHandle == 0 || _pawnExecute == null)
		{
			return false;
		}
		ulong[] inBuf = new ulong[1] { msr };
		ulong[] array = new ulong[1];
		if (_pawnExecute(_smuHandle, "ioctl_read_msr", inBuf, 1u, array, 1u, out var _) < 0)
		{
			return false;
		}
		value = array[0];
		return true;
	}

	private bool WriteIntelMsrLocked(uint msr, ulong value)
	{
		if (!_smuReady || _smuHandle == 0 || _pawnExecute == null)
		{
			return false;
		}
		ulong[] inBuf = new ulong[2] { msr, value };
		nuint returnSize;
		return _pawnExecute(_smuHandle, "ioctl_write_msr", inBuf, 2u, Array.Empty<ulong>(), 0u, out returnSize) >= 0;
	}

	private string ResolveUndervoltBackendLocked()
	{
		if (string.Equals(_smuChannel, "amd-smu", StringComparison.Ordinal))
		{
			if (!AmdSmuFamilyRouter.ResolveCoSpec(_amdSmuProfile.CodeName).SupportsCo)
			{
				return "none";
			}
			return "amd-smu-co";
		}
		if (string.Equals(_smuChannel, "intel-msr", StringComparison.Ordinal))
		{
			return "intel-msr-150";
		}
		return "none";
	}

	private object HandleProbeUndervoltCommand()
	{
		lock (_hwLock)
		{
			(bool Ok, string Backend, bool Supported, string Reason, string Summary) tuple = ProbeUndervoltLocked();
			bool item = tuple.Ok;
			string item2 = tuple.Backend;
			bool item3 = tuple.Supported;
			string item4 = tuple.Reason;
			string item5 = tuple.Summary;
			HardwareDaemonStatus status = BuildStatusSnapshotLocked(default(GameFrameSample));
			return new
			{
				ok = item,
				backend = item2,
				supported = item3,
				reason = item4,
				currentSummary = item5,
				status = status
			};
		}
	}

	private object HandleSetUndervoltCommand(JsonElement root)
	{
		JsonElement value;
		string backendReq = ((root.TryGetProperty("backend", out value) && value.ValueKind == JsonValueKind.String) ? (value.GetString() ?? string.Empty) : string.Empty);
		JsonElement value2;
		bool allowExtended = root.TryGetProperty("allowExtended", out value2) && value2.ValueKind == JsonValueKind.True;
		JsonElement value3;
		int value4;
		int? allCoreCo = ((root.TryGetProperty("allCoreCo", out value3) && value3.TryGetInt32(out value4)) ? new int?(value4) : null);
		int[]? perCoreCo = null;
		if (root.TryGetProperty("perCoreCo", out var value5) && value5.ValueKind == JsonValueKind.Array)
		{
			perCoreCo = (from e in value5.EnumerateArray()
				where e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var _)
				select e.GetInt32()).ToArray();
		}
		JsonElement value6;
		int value7;
		int? coreMv = ((root.TryGetProperty("coreMv", out value6) && value6.TryGetInt32(out value7)) ? new int?(value7) : null);
		JsonElement value8;
		int value9;
		int? cacheMv = ((root.TryGetProperty("cacheMv", out value8) && value8.TryGetInt32(out value9)) ? new int?(value9) : null);
		JsonElement value10;
		int value11;
		int? igpuMv = ((root.TryGetProperty("igpuMv", out value10) && value10.TryGetInt32(out value11)) ? new int?(value11) : null);
		lock (_hwLock)
		{
			(bool Ok, string Error, bool Verified, string Summary) tuple = ApplyUndervoltLocked(backendReq, allCoreCo, perCoreCo, coreMv, cacheMv, igpuMv, allowExtended);
			bool item = tuple.Ok;
			string item2 = tuple.Error;
			bool item3 = tuple.Verified;
			string item4 = tuple.Summary;
			HardwareDaemonStatus status = BuildStatusSnapshotLocked(default(GameFrameSample));
			return new
			{
				ok = item,
				error = item2,
				verified = item3,
				summary = item4,
				status = status
			};
		}
	}

	private object HandleResetUndervoltCommand()
	{
		lock (_hwLock)
		{
			(bool Ok, string Error, bool Verified) tuple = ResetUndervoltLocked();
			bool item = tuple.Ok;
			string item2 = tuple.Error;
			bool item3 = tuple.Verified;
			HardwareDaemonStatus status = BuildStatusSnapshotLocked(default(GameFrameSample));
			return new
			{
				ok = item,
				error = item2,
				verified = item3,
				status = status
			};
		}
	}

	private (bool Ok, string Backend, bool Supported, string Reason, string Summary) ProbeUndervoltLocked()
	{
		_undervoltProbed = true;
		string text = ResolveUndervoltBackendLocked();
		if (text == "none")
		{
			_undervoltSupported = false;
			_undervoltReason = "当前 CPU 平台或 SMU 通道暂未开放软件降压接口";
			return (Ok: false, Backend: text, Supported: false, Reason: _undervoltReason, Summary: _appliedUndervoltSummary);
		}
		if (!_smuReady || _smuHandle == 0 || _pawnExecute == null)
		{
			_undervoltSupported = false;
			_undervoltReason = "PawnIO 硬件模块尚未就绪";
			return (Ok: false, Backend: text, Supported: false, Reason: _undervoltReason, Summary: _appliedUndervoltSummary);
		}
		if (text == "amd-smu-co")
		{
			AmdCoMailboxSpec amdCoMailboxSpec = AmdSmuFamilyRouter.ResolveCoSpec(_amdSmuProfile.CodeName);
			bool flag = amdCoMailboxSpec.SupportsCo && amdCoMailboxSpec.CmdAllCoreCo != 0;
			_undervoltSupported = flag;
			_undervoltReason = (flag ? ("已识别 " + amdCoMailboxSpec.Note + " 降压通道（仅只读检测，未写入任何偏移）") : "当前 AMD 平台代号不支持软件 CO 降压");
			return (Ok: flag, Backend: text, Supported: flag, Reason: _undervoltReason, Summary: _appliedUndervoltSummary);
		}
		bool readOk = false;
		ulong val = 0uL;
		WithNamedMutex("Global\\Access_PCI", delegate
		{
			ulong value2 = AmdSmuFamilyRouter.EncodeIntelMsr150Read(0);
			if (WriteIntelMsrLocked(336u, value2) && ReadIntelMsrLocked(336u, out val))
			{
				readOk = true;
			}
		});
		if (!readOk)
		{
			_undervoltSupported = false;
			_undervoltReason = "BIOS 降压保护或系统核心隔离 (VBS) 已锁定 CPU 降压接口";
			return (Ok: false, Backend: text, Supported: false, Reason: _undervoltReason, Summary: _appliedUndervoltSummary);
		}
		int value = AmdSmuFamilyRouter.DecodeIntelMsr150Mv(val);
		_undervoltSupported = true;
		_undervoltReason = $"MSR 0x150 可读（当前核心偏移 {value} mV）";
		return (Ok: true, Backend: text, Supported: true, Reason: _undervoltReason, Summary: $"Core {value}mV");
	}

	private (bool Ok, string Error, bool Verified, string Summary) ApplyUndervoltLocked(string backendReq, int? allCoreCo, int[]? perCoreCo, int? coreMv, int? cacheMv, int? igpuMv, bool allowExtended)
	{
		int[]? perCoreCo2 = perCoreCo;
		string text = (string.IsNullOrWhiteSpace(backendReq) ? ResolveUndervoltBackendLocked() : backendReq);
		if (text == "none" || !string.Equals(text, ResolveUndervoltBackendLocked(), StringComparison.Ordinal) || EpochParked || !_smuReady || _smuHandle == 0 || _pawnExecute == null)
		{
			return (Ok: false, Error: "当前硬件降压通道未就绪或身份已变化", Verified: false, Summary: string.Empty);
		}
		if (text == "amd-smu-co")
		{
			AmdCoMailboxSpec spec = AmdSmuFamilyRouter.ResolveCoSpec(_amdSmuProfile.CodeName);
			if (!spec.SupportsCo)
			{
				return (Ok: false, Error: "当前 AMD 代号不支持 CO 写入", Verified: false, Summary: string.Empty);
			}
            if (perCoreCo2 is {Length: >0} && (perCoreCo2.Length>64 || spec.CmdPerCoreCo==0))
                return (false,"当前 AMD 平台不支持这组分核降压参数，未写入",false,string.Empty);
			int minVal = (allowExtended ? (-50) : (-30));
			int rsp = 0;
			bool allOk = true;
			string summary = string.Empty;
			string failMsg = string.Empty;
			WithNamedMutex("Global\\Access_PCI", delegate
			{
				if (perCoreCo2 != null && perCoreCo2.Length != 0 && spec.CmdPerCoreCo != 0)
				{
					for (int j = 0; j < perCoreCo2.Length; j++)
					{
						int offset = Math.Clamp(perCoreCo2[j], minVal, 0);
						uint arg = AmdSmuFamilyRouter.EncodeAmdPerCoreCoArg(spec, j, offset);
						if (!(spec.UseMp1 ? SendMp1MailboxCommand(spec.CmdPerCoreCo, arg, out rsp) : SendPsmuMailboxCommand(spec.CmdPerCoreCo, arg, out rsp)))
						{
							allOk = false;
							failMsg = $"核心 {j} CO 命令未确认；前 {j} 个核心已受理，实际值无独立回读。未盲目覆盖 BIOS CO；请检查或手动归零后确认（rsp=0x{rsp:X}）";
							break;
						}
					}
					summary = $"分核 CO（最低 {perCoreCo2.Select((int x) => Math.Clamp(x, minVal, 0)).Min()}）";
				}
				else
				{
					int num2 = Math.Clamp(allCoreCo.GetValueOrDefault(), minVal, 0);
					uint arg2 = AmdSmuFamilyRouter.EncodeAmdAllCoreCoArg(spec, num2);
					allOk = (spec.UseMp1 ? SendMp1MailboxCommand(spec.CmdAllCoreCo, arg2, out rsp) : SendPsmuMailboxCommand(spec.CmdAllCoreCo, arg2, out rsp));
					if (!allOk)
					{
						failMsg = $"全核 CO={num2} 写入被拒（cmd=0x{spec.CmdAllCoreCo:X2}, rsp=0x{rsp:X}）";
					}
					summary = $"全核 CO {num2}";
				}
			});
			_undervoltProbed = true;
			_undervoltSupported = allOk;
			_undervoltReadbackVerified = false;
			if (allOk)
			{
				_appliedUndervoltSummary = summary;
				_undervoltReason = "SMU 已受理 " + summary + "（无独立回读，等待稳跑验证）";
				return (Ok: true, Error: string.Empty, Verified: false, Summary: summary);
			}
			_appliedUndervoltSummary = "CO 部分写入或完成情况待确认";
			_undervoltReason = failMsg;
			return (Ok: false, Error: failMsg, Verified: false, Summary: string.Empty);
		}
		int min = (allowExtended ? (-150) : (-100));
		int cMv = Math.Clamp(coreMv.GetValueOrDefault(), min, 0);
		int caMv = Math.Clamp(cacheMv.GetValueOrDefault(), min, 0);
		int igMv = Math.Clamp(igpuMv.GetValueOrDefault(), min, 0);
        bool okIntel=false;
        string errIntel=string.Empty;
        WithNamedMutex("Global\\Access_PCI", delegate
        {
            var domains=new (int Domain,int Offset,string Name)[]{(0,cMv,"核心"),(2,caMv,"缓存"),(1,igMv,"核显")};
            int? Read(int domain)
            {
                // Read selector only, not an offset mutation; reached only by an authorized apply/reset.
                if(!WriteIntelMsrLocked(336u,AmdSmuFamilyRouter.EncodeIntelMsr150Read(domain)) ||
                    !ReadIntelMsrLocked(336u,out var raw)) return null;
                return AmdSmuFamilyRouter.DecodeIntelMsr150Mv(raw);
            }
            bool Write(int domain,int offset) => WriteIntelMsrLocked(336u,AmdSmuFamilyRouter.EncodeIntelMsr150Write(domain,offset));
            var result=VerifiedUndervoltTransaction.Apply(domains,Read,Write);
            okIntel=result.Ok; errIntel=result.Message;
        });
		string text2 = $"Core {cMv}mV / Cache {caMv}mV / iGPU {igMv}mV";
		_undervoltProbed = true;
		_undervoltSupported = okIntel;
		_undervoltReadbackVerified = okIntel;
		if (okIntel)
		{
			_appliedUndervoltSummary = text2;
			_undervoltReason = "Intel MSR 0x150 已写入并通过回读校验";
			return (Ok: true, Error: string.Empty, Verified: true, Summary: text2);
		}
		_appliedUndervoltSummary = "Intel 降压未完整确认，详见校验及恢复记录";
		_undervoltReason = errIntel;
		return (Ok: false, Error: errIntel, Verified: false, Summary: string.Empty);
	}

	private (bool Ok, string Error, bool Verified) ResetUndervoltLocked()
	{
		var (flag, item, item2, _) = ApplyUndervoltLocked(ResolveUndervoltBackendLocked(), 0, null, 0, 0, 0, allowExtended: false);
        if (OemHardwareSafety.ResetVerified(flag,item2))
        {
            _appliedUndervoltSummary=string.Empty;
            _undervoltReason="已回读确认全部归零";
        }
        else if(flag)
        {
            _appliedUndervoltSummary="归零命令已受理，实际值未独立回读";
            _undervoltReason="当前平台不提供独立回读，归零待确认";
        }
        return (Ok:flag,Error:item,Verified:item2);
	}

	private void InitializeIntelRaplCalibrationLocked()
	{
        _intelPowerUnitWatts = _intelEnergyUnitJoules = 0;
        _hasIntelEnergyPrev=false; _lastIntelCpuPowerWatts=null;
        if (ReadIntelMsrLocked(1542u, out var value))
		{
			int num = (int)(value & 0xF);
			if (num >= 0 && num <= 15)
			{
				_intelPowerUnitWatts = 1.0 / (double)(1 << num);
			}
			int esu = (int)((value >> 8) & 0x1F);
			if (esu >= 0 && esu <= 31)
			{
				_intelEnergyUnitJoules = 1.0 / (double)(1UL << esu);
			}
		}
		if (ReadIntelMsrLocked(418u, out var value2))
		{
			int num2 = (int)((value2 >> 16) & 0xFF);
			if (num2 >= 70 && num2 <= 115)
			{
				_intelTjMaxC = num2;
			}
		}
		ReadIntelRaplLimitsLocked();
	}

	private void ReadIntelRaplLimitsLocked()
	{
        _hwStapmLimitWatts=_hwSlowLimitWatts=_hwFastLimitWatts=null;
        _lastPmReadUtc=DateTime.MinValue;
        if (_intelPowerUnitWatts <= 0) return;
		if (ReadIntelMsrLocked(1552u, out var value))
		{
			double num = (double)(value & 0x7FFF) * _intelPowerUnitWatts;
			double num2 = (double)((value >> 32) & 0x7FFF) * _intelPowerUnitWatts;
			if (num >= 1.0 && num <= 300.0)
			{
				_hwStapmLimitWatts = Math.Round(num, 1);
				_hwSlowLimitWatts = Math.Round(num, 1);
			}
			if (num2 >= 1.0 && num2 <= 300.0)
			{
				_hwFastLimitWatts = Math.Round(num2, 1);
			}
			_pmTableVersion = "Intel-RAPL-MSR";
			if (_hwStapmLimitWatts.HasValue && _hwFastLimitWatts.HasValue) _lastPmReadUtc = DateTime.UtcNow;
		}
	}

	private void ReadIntelCpuPowerWattsLocked()
	{
		if (_intelEnergyUnitJoules <= 0 || !ReadIntelMsrLocked(1553u, out var rawVal))
        {
            _lastIntelCpuPowerWatts=null;
            _hasIntelEnergyPrev=false;
			return;
		}
		uint curRaw = (uint)(rawVal & 0xFFFFFFFFu);
		long nowMs = Environment.TickCount64;
		if (!_hasIntelEnergyPrev)
		{
			_lastIntelEnergyRaw = curRaw;
			_lastIntelEnergyTickMs = nowMs;
			_hasIntelEnergyPrev = true;
			return;
		}
		long dtMs = nowMs - _lastIntelEnergyTickMs;
		if (dtMs < 250)
		{
			return;
		}
		uint deltaRaw = unchecked(curRaw - _lastIntelEnergyRaw);
		_lastIntelEnergyRaw = curRaw;
		_lastIntelEnergyTickMs = nowMs;
		_lastIntelCpuPowerWatts=null;
        if (dtMs <= 30000)
		{
			double watts = deltaRaw * _intelEnergyUnitJoules / (dtMs / 1000.0);
			if (double.IsFinite(watts) && watts >= 0.5 && watts <= 300.0)
			{
				_lastIntelCpuPowerWatts = Math.Round(watts, 1);
			}
		}
	}

	private int ReadIntelCpuTempLocked()
	{
		ReadIntelCpuPowerWattsLocked();
		if (!ReadIntelMsrLocked(412u, out var value))
		{
			return 0;
		}
		if ((value & 0x80000000u) == 0L)
		{
			return 0;
		}
		int num = (int)((value >> 16) & 0x7F);
		int num2 = _intelTjMaxC - num;
		if (num2 < 1 || num2 > 125)
		{
			return 0;
		}
		return num2;
	}

	private bool ApplyIntelMsrTdpLocked(int watts, int slowWatts, int fastWatts, bool? expectedOnAc, string? expectedPowerContext, out string error)
	{
		error = string.Empty;
		if (!_smuReady || _smuHandle == 0 || _pawnExecute == null)
		{
			error = (string.IsNullOrEmpty(_lastError) ? "IntelMSR 尚未就绪，请确认已安装 PawnIO 驱动" : _lastError);
			return false;
		}
		if (!ReadIntelMsrLocked(1542u, out var rawUnits))
        {
            _intelPowerUnitWatts = 0;
            error = "未读取到 Intel 功耗单位，本次未写入";
            return false;
        }
        _intelPowerUnitWatts = 1.0 / (1 << (int)(rawUnits & 15));
        if (!ReadIntelMsrLocked(1552u, out var value))
        {
            error = "读取 Intel RAPL MSR (0x610) 失败";
			_lastError = error;
			return false;
		}
		if ((value & 0x8000000000000000uL) != 0L)
		{
			error = "当前主板 BIOS 已锁定 Intel RAPL MSR (0x610 Lock=1)，无法通过 MSR 改写功耗";
			_lastError = error;
			return false;
		}
		ulong num = (ulong)Math.Clamp((long)Math.Round((double)watts / _intelPowerUnitWatts), 1L, 32767L);
		ulong num2 = (ulong)Math.Clamp((long)Math.Round((double)Math.Max(watts, fastWatts) / _intelPowerUnitWatts), 1L, 32767L);
		ulong num3 = value;
		num3 = (num3 & 0xFFFFFFFFFFFE0000uL) | num | 0x8000 | 0x10000;
		num3 = (num3 & 0xFFFE0000FFFFFFFFuL) | (num2 << 32) | 0x800000000000uL | 0x1000000000000uL;
		if (!TdpContextCurrent(expectedOnAc, expectedPowerContext))
		{
			error = StaleTdpContextError;
			return false;
		}
		if (!WriteIntelMsrLocked(1552u, num3))
		{
			error = "写入 Intel RAPL MSR (0x610) 失败";
			_lastError = error;
			return false;
		}
		if (!TdpContextCurrent(expectedOnAc, expectedPowerContext))
		{
			error = StaleTdpContextError;
			return false;
		}
		RecordAppliedTdp(watts, slowWatts, fastWatts);
		_lastError = string.Empty;
		return true;
	}

	private byte EcReadByte(ushort offset)
	{
		if (_pawnExecute == null || _ecHandle == 0)
		{
			return 0;
		}
		WriteSuperIoAddress(offset);
		SuperIoOut(46, 18);
		return SuperIoIn(47);
	}

	private bool EcWriteByte(ushort offset, byte value)
	{
		if (_pawnExecute == null || _ecHandle == 0)
		{
			return false;
		}
		if (SuperIoOut(46, 17) && SuperIoOut(47, (byte)(offset >> 8)) && SuperIoOut(46, 16) && SuperIoOut(47, (byte)(offset & 0xFFu)) && SuperIoOut(46, 18))
		{
			return SuperIoOut(47, value);
		}
		return false;
	}

	private void WriteSuperIoAddress(ushort offset)
	{
		SuperIoOut(46, 17);
		SuperIoOut(47, (byte)(offset >> 8));
		SuperIoOut(46, 16);
		SuperIoOut(47, (byte)(offset & 0xFFu));
	}

	private bool SuperIoOut(byte reg, byte val)
	{
		if (_pawnExecute == null || _ecHandle == 0)
		{
			return false;
		}
		ulong[] inBuf = new ulong[2] { reg, val };
		nuint returnSize;
		return _pawnExecute(_ecHandle, "ioctl_superio_outb", inBuf, 2u, Array.Empty<ulong>(), 0u, out returnSize) >= 0;
	}

	private byte SuperIoIn(byte reg)
	{
		return SuperIoInFromHandle(_ecHandle, reg);
	}

	private void SuperIoOutFromHandle(nint handle, byte reg, byte val)
	{
		if (_pawnExecute != null && handle != 0)
		{
			ulong[] inBuf = new ulong[2] { reg, val };
			_pawnExecute(handle, "ioctl_superio_outb", inBuf, 2u, Array.Empty<ulong>(), 0u, out var _);
		}
	}

	private byte SuperIoInFromHandle(nint handle, byte reg)
	{
		if (_pawnExecute == null || handle == 0)
		{
			return 0;
		}
		ulong[] inBuf = new ulong[1] { reg };
		ulong[] array = new ulong[1];
		if (_pawnExecute(handle, "ioctl_superio_inb", inBuf, 1u, array, 1u, out var _) < 0)
		{
			return 0;
		}
		return (byte)(array[0] & 0xFF);
	}

	private byte EcReadByteFromHandle(nint handle, ushort offset)
	{
		if (_pawnExecute == null || handle == 0)
		{
			return 0;
		}
		SuperIoOutFromHandle(handle, 46, 17);
		SuperIoOutFromHandle(handle, 47, (byte)(offset >> 8));
		SuperIoOutFromHandle(handle, 46, 16);
		SuperIoOutFromHandle(handle, 47, (byte)(offset & 0xFFu));
		SuperIoOutFromHandle(handle, 46, 18);
		return SuperIoInFromHandle(handle, 47);
	}
}
