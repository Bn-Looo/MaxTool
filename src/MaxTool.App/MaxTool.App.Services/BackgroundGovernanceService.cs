using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using MaxTool.App.Native;
using MaxTool.Core.Config;
using MaxTool.Core.Process;
using MaxTool.Core.Services;

namespace MaxTool.App.Services;

public sealed class BackgroundGovernanceService : IDisposable
{
	private enum Recovery
	{
		Restored,
		Gone,
		Changed,
		Retry
	}

	private readonly record struct CachedProcess(string? ExecutablePath);

	private sealed class Originals
	{
		public uint PriorityClass;

		public bool ThrottleCaptured;

		public uint ThrottleVersion = 1u;

		public uint ThrottleControlMask;

		public uint ThrottleStateMask;

		public bool IoCaptured;

		public int IoPriority = 2;

		public bool MemoryCaptured;

		public uint MemoryPriority = 5u;
	}

	private sealed record GovernedEntry(GovernedProcessInfo Info, Originals Originals, DateTime StartTimeUtc);

	private sealed class UserListsFile
	{
		[JsonPropertyName("schemaVersion")]
		public int SchemaVersion { get; set; } = 1;


		[JsonPropertyName("enabled")]
		public bool Enabled { get; set; }

		[JsonPropertyName("mode")]
		public string Mode { get; set; } = "Smart";


		[JsonPropertyName("whitelist")]
		public List<string> Whitelist { get; set; } = new List<string>();


		[JsonPropertyName("blacklist")]
		public List<string> Blacklist { get; set; } = new List<string>();

	}

	private sealed class LedgerFile
	{
		[JsonPropertyName("schemaVersion")]
		public int SchemaVersion { get; set; } = 1;


		[JsonPropertyName("savedUtc")]
		public DateTime SavedUtc { get; set; }

		[JsonPropertyName("entries")]
		public List<LedgerEntryDto> Entries { get; set; } = new List<LedgerEntryDto>();

	}

	private sealed class LedgerEntryDto
	{
		[JsonPropertyName("pid")]
		public int ProcessId { get; set; }

		[JsonPropertyName("name")]
		public string ProcessName { get; set; } = string.Empty;


		[JsonPropertyName("path")]
		public string? ExecutablePath { get; set; }

		[JsonPropertyName("startUtc")]
		public DateTime ProcessStartUtc { get; set; }

		[JsonPropertyName("priorityClass")]
		public uint OriginalPriorityClass { get; set; }

		[JsonPropertyName("ioPriority")]
		public int? OriginalIoPriority { get; set; }

		[JsonPropertyName("memoryPriority")]
		public uint? OriginalMemoryPriority { get; set; }

		[JsonPropertyName("throttleVersion")]
		public uint? OriginalThrottleVersion { get; set; }

		[JsonPropertyName("throttleControlMask")]
		public uint? OriginalThrottleControlMask { get; set; }

		[JsonPropertyName("throttleStateMask")]
		public uint? OriginalThrottleStateMask { get; set; }
	}

	private static class NativeMethods
	{
		public struct PROCESS_POWER_THROTTLING_STATE
		{
			public uint Version;

			public uint ControlMask;

			public uint StateMask;
		}

		public struct MEMORY_PRIORITY_INFORMATION
		{
			public MEMORY_PRIORITY_INFORMATION() { }

			public uint MemoryPriority = default;
		}

		public struct FILETIME
		{
			public uint dwLowDateTime;

			public uint dwHighDateTime;

			public ulong ToUInt64()
			{
				return ((ulong)dwHighDateTime << 32) | dwLowDateTime;
			}
		}

		public struct MEMORYSTATUSEX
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

		public delegate bool EnumWindowsProc(nint hWnd, nint lParam);

		public const uint PROCESS_SET_INFORMATION = 512u;

		public const uint PROCESS_QUERY_LIMITED_INFORMATION = 4096u;

		public const uint IDLE_PRIORITY_CLASS = 64u;

		public const int ProcessMemoryPriorityClass = 0;

		public const int ProcessPowerThrottlingClass = 4;

		public const int ProcessIoPriorityClass = 33;

		public const uint PROCESS_POWER_THROTTLING_CURRENT_VERSION = 1u;

		public const uint PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 1u;

		public const uint PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION = 4u;

		public const uint MEMORY_PRIORITY_VERY_LOW = 1u;

		public const uint MEMORY_PRIORITY_NORMAL = 5u;

		public const int IoPriorityVeryLow = 0;

		public const int IoPriorityNormal = 2;

		public const int STATUS_SUCCESS = 0;

		public const int GWL_EXSTYLE = -20;

		public const long WS_EX_TOOLWINDOW = 128L;

		public const int ProcessPowerThrottlingSize = 12;

		[DllImport("kernel32.dll", SetLastError = true)]
		public static extern nint OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

		[DllImport("kernel32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		public static extern bool CloseHandle(nint hObject);

		[DllImport("kernel32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		public static extern bool SetPriorityClass(nint hProcess, uint dwPriorityClass);

		[DllImport("kernel32.dll", SetLastError = true)]
		public static extern uint GetPriorityClass(nint hProcess);

		[DllImport("kernel32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		public static extern bool SetProcessInformation(nint hProcess, int processInformationClass, ref PROCESS_POWER_THROTTLING_STATE processInformation, int processInformationSize);

		[DllImport("kernel32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		public static extern bool SetProcessInformation(nint hProcess, int processInformationClass, ref uint processInformation, int processInformationSize);

		[DllImport("kernel32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		public static extern bool GetProcessInformation(nint hProcess, int processInformationClass, ref PROCESS_POWER_THROTTLING_STATE processInformation, int processInformationSize);

		[DllImport("kernel32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		public static extern bool GetProcessInformation(nint hProcess, int processInformationClass, ref uint processInformation, int processInformationSize);

		[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		public static extern bool QueryFullProcessImageNameW(nint hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

		[DllImport("kernel32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		public static extern bool ProcessIdToSessionId(uint dwProcessId, out uint pSessionId);

		[DllImport("kernel32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		public static extern bool GetSystemTimes(out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);

		[DllImport("kernel32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

		[DllImport("kernel32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		public static extern bool IsWindowVisible(nint hWnd);

		[DllImport("kernel32.dll", SetLastError = true)]
		public static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

		[DllImport("user32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, nint lParam);

		[DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
		public static extern nint GetWindowLongPtrSafe(nint hWnd, int nIndex);

		[DllImport("ntdll.dll")]
		public static extern int NtQueryInformationProcess(nint processHandle, int processInformationClass, ref int processInformation, int processInformationLength, out int returnLength);

		[DllImport("ntdll.dll")]
		public static extern int NtSetInformationProcess(nint processHandle, int processInformationClass, ref int processInformation, int processInformationLength);

		public static string? QueryFullProcessImagePath(int pid)
		{
			nint num = OpenProcess(4096u, bInheritHandle: false, pid);
			if (num == 0)
			{
				return null;
			}
			try
			{
				StringBuilder stringBuilder = new StringBuilder(1024);
				uint lpdwSize = (uint)stringBuilder.Capacity;
				if (QueryFullProcessImageNameW(num, 0u, stringBuilder, ref lpdwSize))
				{
					return stringBuilder.ToString(0, (int)lpdwSize);
				}
				return null;
			}
			catch
			{
				return null;
			}
			finally
			{
				CloseHandle(num);
			}
		}
	}

	private static readonly Lazy<BackgroundGovernanceService> LazyInstance = new Lazy<BackgroundGovernanceService>(() => new BackgroundGovernanceService(), LazyThreadSafetyMode.ExecutionAndPublication);

	private readonly object _gate = new object();

	private readonly BackgroundGovernanceOptions _options;

	private readonly string _governanceRoot;

	private readonly string _userListsPath;

	private readonly string _ledgerPath;

	private readonly string _logPath;

	private readonly Dictionary<int, GovernedEntry> _governed = new Dictionary<int, GovernedEntry>();

	private readonly Dictionary<int, CachedProcess> _pathCache = new Dictionary<int, CachedProcess>();

	private readonly HashSet<string> _userWhitelist = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private readonly HashSet<string> _userBlacklist = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private readonly HashSet<int> _visibleWindowPids = new HashSet<int>();

	private Timer? _timer;

	private int _tickGuard;

	private bool _sessionActive;

	private int _gamePid;

	private string? _gameName;

	private int _foregroundPid;

	private GovernanceEscalationLevel _escalation;

	private int _escalationStreak;

	private long _tickCount;

	private long _totalApplied;

	private long _totalRestored;

	private long _totalFailed;

	private DateTime? _lastTickUtc;

	private string? _lastError;

	private bool _ledgerDirty;

	private bool _disposed;

	private volatile bool _recoveryPending;

	private volatile bool _ledgerUnreadable;

	private string? _recoveryReport;

	private long _logWrites;

	private ulong _prevIdle;

	private ulong _prevKernel;

	private ulong _prevUser;

	private int _cpuLoadPercent;

	private int _memoryLoadPercent;

	private static readonly HashSet<string> SystemProtectedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"System", "Idle", "Registry", "Memory Compression", "Secure System", "smss", "csrss", "wininit", "winlogon", "services",
		"lsass", "lsaiso", "svchost", "dllhost", "conhost", "dwm", "fontdrvhost", "sihost", "spoolsv", "taskhostw",
		"taskhost", "runtimebroker", "wudfhost", "wmiprvse", "SearchIndexer", "SearchProtocolHost", "SearchFilterHost", "SecurityHealthService", "MsMpEng", "NisSrv",
		"MpDefenderCoreService", "TrustedInstaller", "TiWorker", "MoUsoCoreWorker", "usocoreworker", "LogonUI", "userinit", "wininit.exe", "SystemSettings", "audiodg",
		"AudioEndpointBuilder", "AudioSrv", "csrss.exe", "winlogon.exe"
	};

	private static readonly HashSet<string> AntiCheatProtectedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"SGuard", "SGuard64", "SGuardSvc64", "ACE-Tray", "AntiCheatExpert", "AntiCheatExpert Service", "ACE-Guard Client", "EasyAntiCheat", "EasyAntiCheat_EOS", "EasyAntiCheat_Service",
		"BEService", "BEService_x64", "BEClient", "BEClient_x64", "BEServer", "zksvc", "Zakynthos", "navagio", "Wellbia", "x3",
		"xxd-0.xem", "TslGame_BE", "TslGame_ZK", "TslGame_UC", "ucsvc", "Uncheater", "ucldr_battlegrounds_gl", "vgc", "vgk", "vgtray",
		"RiotClientServices", "mhyprot", "mhyprot2", "mhyprot3", "mhyprot4", "HoYoProtect", "nprotect", "NPROTECT", "npggNT", "GameGuard",
		"XIGNCODE", "xhunter1", "PnkBstrA", "PnkBstrB", "Warden", "FaceitAC", "ESEA", "BattlEye", "TenProtect", "TP3Helper",
		"TPHelper", "EACefSubProcess", "NeacSafe", "NeacSafe64", "NeacClient", "ACE-Base64", "ACE-Service64", "GameSecurity", "Ricochet"
	};

	private static readonly HashSet<string> PeripheralProtectedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"RtkAudUService64", "RtkAudioService64", "RTKAudUSBService", "RtkBtManServ", "NahimicAPISvc", "NahimicSvc32", "NahimicSvc64", "Nahimic3Svc", "WavesSvc64", "WavesSysSvc64",
		"DolbyDAX2API", "DolbyDAXAPI", "SonicStudioSvc", "SonicStudio3Svc", "SteelSeriesSonar", "ctfmon", "TextInputHost", "TabTip", "osk", "InputPersonalization",
		"ChsIME", "ChsPinyinDS", "imebroker", "nvcontainer", "NVDisplay.Container", "nvsphelper64", "igfxEM", "igfxCUIService", "AMD External Events Utility", "amdfendr",
		"amdwddmg", "RadeonSoftware", "AMDRSServ", "AMDRSSrcExt", "amdow", "CPUMetricsServer", "cncmd", "atiesrxx", "atieclxx", "leigod",
		"leishenSdk", "networktunnel_proxy", "uu", "uu_launcher", "uubooster", "qiyou", "xunyou", "biubiu", "akbooster", "lagofast",
		"gearup", "steam", "steamwebhelper", "GPDTool", "GPDKeyboard", "GPDKeyboardTools", "MaxTool.App", "HandheldOpti", "PresentMon", "RTSS",
		"RTSSHooksLoader64", "CapFrameX"
	};

	private static readonly HashSet<string> ClutterNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"EpicGamesLauncher", "EpicWebHelper", "GalaxyClient", "GalaxyClientHelper", "EADesktop", "EABackgroundService", "upc", "UplayWebCore", "UbisoftConnect", "Battle.net",
		"Agent", "BlizzardError", "XboxApp", "GameBar", "GameBarFTServer", "Widgets", "WidgetService", "PhoneExperienceHost", "YourPhone", "CrossDeviceService",
		"msedge", "chrome", "firefox", "brave", "opera", "vivaldi", "qqbrowser", "OneDrive", "Dropbox", "BaiduNetdisk",
		"quark", "Thunder", "115Browser", "SearchHost", "SearchApp", "LockApp", "StartMenuExperienceHost", "Wallpaper32", "Wallpaper64", "ui32",
		"Discord", "KOOK", "TeamSpeak3", "YY", "Spotify", "QQMusic", "CloudMusic", "KuGou", "ThunderPlatform", "AdobeIPCBroker",
		"Creative Cloud", "CCXProcess", "node", "Adobe Desktop Service"
	};

	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		WriteIndented = true,
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
	};

	public static BackgroundGovernanceService Instance => LazyInstance.Value;

	public BackgroundGovernanceOptions Options
	{
		get
		{
			lock (_gate)
			{
				return _options.Clone();
			}
		}
	}

	public bool IsRunning
	{
		get
		{
			lock (_gate)
			{
				return _timer != null;
			}
		}
	}

	public bool IsSessionActive
	{
		get
		{
			lock (_gate)
			{
				return _sessionActive;
			}
		}
	}

	public event Action<BackgroundGovernanceSnapshot>? SnapshotChanged;

	private BackgroundGovernanceService()
	{
		_options = new BackgroundGovernanceOptions();
		_governanceRoot = Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "governance");
		TryEnsureDirectory(_governanceRoot);
		_userListsPath = Path.Combine(_governanceRoot, "user-lists.json");
		_ledgerPath = Path.Combine(_governanceRoot, "session-ledger.json");
		_logPath = Path.Combine(MaxToolPaths.ResolveLogsDirectory(), "governance.log");
		LoadUserLists();
		SampleSystemLoad(forceInitial: true);
		_recoveryPending = true;
		Task.Run((Action)TryRecoverAbandonedSession);
	}

	public void Start()
	{
		lock (_gate)
		{
			if (!_disposed && _timer == null)
			{
				int num = Math.Clamp(_options.SampleIntervalMs, 500, 60000);
				_timer = new Timer(OnTick, null, num, num);
				WriteLog($"governance started, interval={num}ms, enabled={_options.Enabled}, mode={_options.Mode}");
			}
		}
	}

	public void Stop()
	{
		Timer? timer;
		lock (_gate)
		{
			timer = _timer;
			_timer = null;
		}
		if (timer != null)
		{
			try
			{
				timer.Dispose();
			}
			catch
			{
			}
		}
		RestoreAll("service-stop");
		WriteLog("governance stopped");
	}

	public void UpdateOptions(BackgroundGovernanceOptions options)
	{
		if (options == null)
		{
			return;
		}
		bool flag = false;
		bool enabled;
		lock (_gate)
		{
			enabled = _options.Enabled;
			int sampleIntervalMs = _options.SampleIntervalMs;
			CopyOptions(options, _options);
			_options.SampleIntervalMs = Math.Clamp(_options.SampleIntervalMs, 500, 60000);
			flag = _timer != null && _options.SampleIntervalMs != sampleIntervalMs;
		}
		SaveUserLists();
		if (flag)
		{
			lock (_gate)
			{
				_timer?.Dispose();
				int sampleIntervalMs2 = _options.SampleIntervalMs;
				_timer = new Timer(OnTick, null, sampleIntervalMs2, sampleIntervalMs2);
			}
		}
		if (enabled && !_options.Enabled)
		{
			RestoreAll("disabled");
		}
		WriteLog($"options updated: enabled={_options.Enabled}, mode={_options.Mode}, interval={_options.SampleIntervalMs}ms");
	}

	public bool RunOnceNow()
	{
		if (Interlocked.CompareExchange(ref _tickGuard, 1, 0) != 0)
		{
			return false;
		}
		try
		{
			return TickCore();
		}
		catch (Exception ex)
		{
			lock (_gate)
			{
				_lastError = ex.Message;
			}
			WriteLog("manual tick failed: " + ex.GetType().Name + ": " + ex.Message);
			return false;
		}
		finally
		{
			Volatile.Write(ref _tickGuard, 0);
		}
	}

	public BackgroundGovernanceSnapshot GetSnapshot()
	{
		lock (_gate)
		{
			List<GovernedProcessInfo> list = new List<GovernedProcessInfo>(_governed.Count);
			foreach (GovernedEntry value in _governed.Values)
			{
				list.Add(value.Info);
			}
			list.Sort((GovernedProcessInfo a, GovernedProcessInfo b) => string.Compare(a.ProcessName, b.ProcessName, StringComparison.OrdinalIgnoreCase));
			return new BackgroundGovernanceSnapshot
			{
				Enabled = _options.Enabled,
				Mode = _options.Mode,
				SessionActive = _sessionActive,
				EscalationLevel = _escalation,
				GameProcessId = _gamePid,
				GameProcessName = _gameName,
				GovernedCount = _governed.Count,
				Governed = list,
				CpuLoadPercent = _cpuLoadPercent,
				MemoryLoadPercent = _memoryLoadPercent,
				TickCount = _tickCount,
				TotalApplied = _totalApplied,
				TotalRestored = _totalRestored,
				TotalFailed = _totalFailed,
				LastTickUtc = _lastTickUtc,
				LastError = _lastError,
				RecoveryPending = _recoveryPending,
				RecoveryReport = _recoveryReport
			};
		}
	}

	public bool AddWhitelistEntry(string entry)
	{
		bool num = AddUserListEntry(_userWhitelist, entry);
		if (num)
		{
			SaveUserLists();
			if (GovernedMatches(entry))
			{
				RestoreMatched(entry, "whitelisted");
			}
		}
		return num;
	}

	public bool RemoveWhitelistEntry(string entry)
	{
		return RemoveUserListEntry(_userWhitelist, entry);
	}

	public bool AddBlacklistEntry(string entry)
	{
		bool num = AddUserListEntry(_userBlacklist, entry);
		if (num)
		{
			SaveUserLists();
		}
		return num;
	}

	public bool RemoveBlacklistEntry(string entry)
	{
		return RemoveUserListEntry(_userBlacklist, entry);
	}

	public IReadOnlyList<string> GetWhitelist()
	{
		lock (_gate)
		{
			return SortedCopy(_userWhitelist);
		}
	}

	public IReadOnlyList<string> GetBlacklist()
	{
		lock (_gate)
		{
			return SortedCopy(_userBlacklist);
		}
	}

	public bool IsProcessGoverned(int pid)
	{
		lock (_gate)
		{
			return _governed.ContainsKey(pid);
		}
	}

	public bool RestoreProcess(int pid, string reason)
	{
		try
		{
			return RestoreOne(pid, reason);
		}
		catch (Exception ex)
		{
			WriteLog($"restore failed pid={pid} reason={reason}: {ex.Message}");
			return false;
		}
	}

	public int RestoreAllNow(string reason)
	{
		try
		{
			return RestoreBatch(reason);
		}
		catch (Exception ex)
		{
			WriteLog("restore all failed reason=" + reason + ": " + ex.Message);
			return 0;
		}
	}

	public bool IsWhitelisted(string name, string? exePath)
	{
		lock (_gate)
		{
			return MatchesAny(_userWhitelist, name, exePath);
		}
	}

	public bool IsBlacklisted(string name, string? exePath)
	{
		lock (_gate)
		{
			return MatchesAny(_userBlacklist, name, exePath);
		}
	}

	public static bool IsAntiCheatProcessName(string name)
	{
		return AntiCheatProtectedNames.Contains(CleanName(name));
	}

	public void LogAudit(string message)
	{
		WriteLog(message);
	}

	public void PersistLedger()
	{
		lock (_gate)
		{
			if (_ledgerDirty)
			{
				_ledgerDirty = false;
				WriteLedgerLockedSafe();
			}
		}
	}

	public void Dispose()
	{
		Stop();
		lock (_gate)
		{
			_disposed = true;
		}
	}

	private void OnTick(object? state)
	{
		if (Interlocked.CompareExchange(ref _tickGuard, 1, 0) != 0)
		{
			return;
		}
		bool flag = false;
		try
		{
			flag = TickCore();
		}
		catch (Exception ex)
		{
			lock (_gate)
			{
				_lastError = ex.Message;
			}
			WriteLog("tick failed: " + ex.GetType().Name + ": " + ex.Message);
		}
		finally
		{
			Volatile.Write(ref _tickGuard, 0);
		}
		if (!flag && _tickCount % 15 != 0L)
		{
			return;
		}
		BackgroundGovernanceSnapshot snapshot = GetSnapshot();
		try
		{
			this.SnapshotChanged?.Invoke(snapshot);
		}
		catch
		{
		}
	}

	private bool TickCore()
	{
		bool enabled;
		GovernanceMode mode;
		bool enableDynamicEscalation;
		lock (_gate)
		{
			enabled = _options.Enabled;
			mode = _options.Mode;
			enableDynamicEscalation = _options.EnableDynamicEscalation;
		}
		SampleSystemLoad(forceInitial: false);
		if (!enabled || mode == GovernanceMode.Off)
		{
			bool result = RestoreAll("disabled-or-off");
			lock (_gate)
			{
				_tickCount++;
				_lastTickUtc = DateTime.UtcNow;
				_sessionActive = false;
				_gamePid = 0;
				_gameName = null;
				_escalation = GovernanceEscalationLevel.Narrow;
				return result;
			}
		}
		ForegroundProcessSnapshot? foregroundProcessSnapshot = SafeGetForegroundSnapshot();
		_foregroundPid = foregroundProcessSnapshot?.ProcessId ?? 0;
		bool flag = false;
		int num = 0;
		string? text = null;
		if (foregroundProcessSnapshot != null)
		{
			try
			{
				if (Win32Interop.IsForegroundFullscreenGameActive(out var _))
				{
					flag = true;
					num = foregroundProcessSnapshot.ProcessId;
					text = foregroundProcessSnapshot.ProcessName;
				}
			}
			catch
			{
				flag = false;
			}
		}
		bool flag2;
		lock (_gate)
		{
			if (!flag)
			{
				flag2 = ((mode == GovernanceMode.Competitive && _sessionActive) ? true : false);
			}
			else
			{
				_gamePid = num;
				_gameName = text;
				if (!_sessionActive)
				{
					_sessionActive = true;
					_escalation = GovernanceEscalationLevel.Narrow;
					_escalationStreak = 0;
					WriteLog($"session begin: game={text}({num}), mode={mode}");
				}
				flag2 = true;
			}
		}
		if (!flag2)
		{
			bool result2 = RestoreAll("game-exit");
			lock (_gate)
			{
				if (_sessionActive)
				{
					_sessionActive = false;
					WriteLog($"session end: game={_gameName}({_gamePid})");
				}
				_gamePid = 0;
				_gameName = null;
				_escalation = GovernanceEscalationLevel.Narrow;
				_escalationStreak = 0;
				_tickCount++;
				_lastTickUtc = DateTime.UtcNow;
				return result2;
			}
		}
		if (enableDynamicEscalation)
		{
			EvaluateEscalation();
		}
		_visibleWindowPids.Clear();
		CollectVisibleWindowOwners(_visibleWindowPids);
		bool result3 = ApplyRound();
		lock (_gate)
		{
			_tickCount++;
			_lastTickUtc = DateTime.UtcNow;
			if (_ledgerDirty)
			{
				_ledgerDirty = false;
				WriteLedgerLockedSafe();
			}
		}
		return result3;
	}

	private void EvaluateEscalation()
	{
		int num;
		int balancedLoadThresholdPercent;
		int wideLoadThresholdPercent;
		int num2;
		int num3;
		GovernanceEscalationLevel escalation;
		lock (_gate)
		{
			num = Math.Max(_cpuLoadPercent, _memoryLoadPercent);
			balancedLoadThresholdPercent = _options.BalancedLoadThresholdPercent;
			wideLoadThresholdPercent = _options.WideLoadThresholdPercent;
			num2 = Math.Max(0, _options.EscalationHysteresisPercent);
			num3 = Math.Max(1, _options.EscalationConfirmTicks);
			escalation = _escalation;
		}
		GovernanceEscalationLevel governanceEscalationLevel = escalation;
		if (num >= wideLoadThresholdPercent)
		{
			governanceEscalationLevel = GovernanceEscalationLevel.Wide;
		}
		else if (num >= balancedLoadThresholdPercent)
		{
			governanceEscalationLevel = GovernanceEscalationLevel.Balanced;
		}
		else
		{
			switch (escalation)
			{
			case GovernanceEscalationLevel.Wide:
				governanceEscalationLevel = ((num < balancedLoadThresholdPercent - num2) ? GovernanceEscalationLevel.Balanced : GovernanceEscalationLevel.Wide);
				break;
			case GovernanceEscalationLevel.Balanced:
				governanceEscalationLevel = ((num >= balancedLoadThresholdPercent - num2) ? GovernanceEscalationLevel.Balanced : GovernanceEscalationLevel.Narrow);
				break;
			}
		}
		lock (_gate)
		{
			if (governanceEscalationLevel != escalation)
			{
				_escalationStreak++;
				if (_escalationStreak >= num3)
				{
					_escalation = governanceEscalationLevel;
					_escalationStreak = 0;
					WriteLog($"escalation {escalation} -> {governanceEscalationLevel} (cpu={_cpuLoadPercent}%, mem={_memoryLoadPercent}%)");
				}
			}
			else
			{
				_escalationStreak = 0;
			}
		}
	}

	private bool ApplyRound()
	{
		bool result = false;
		Process[] processes;
		try
		{
			processes = Process.GetProcesses();
		}
		catch (Exception ex)
		{
			lock (_gate)
			{
				_lastError = "枚举进程失败: " + ex.Message;
			}
			return false;
		}
		int processId = Environment.ProcessId;
		int gamePid;
		string? gameName;
		GovernanceEscalationLevel escalation;
		int num;
		lock (_gate)
		{
			gamePid = _gamePid;
			gameName = _gameName;
			escalation = _escalation;
			num = Math.Max(1, _options.MaxApplicationsPerTick);
		}
		HashSet<int> hashSet = new HashSet<int>(processes.Length);
		List<int> list = new List<int>();
		Process[] array = processes;
		foreach (Process process in array)
		{
			int id;
			string processName;
			try
			{
				id = process.Id;
				processName = process.ProcessName;
			}
			catch
			{
				process.Dispose();
				continue;
			}
			hashSet.Add(id);
			if (id == processId)
			{
				process.Dispose();
				continue;
			}
			bool flag;
			lock (_gate)
			{
				flag = _governed.ContainsKey(id);
			}
			if (flag)
			{
				if (!ShouldKeepGoverned(id, processName, gamePid))
				{
					list.Add(id);
				}
				process.Dispose();
				continue;
			}
			if (num <= 0)
			{
				process.Dispose();
				continue;
			}
			if (!IsEligible(id, processName, escalation, gamePid, gameName, processId))
			{
				process.Dispose();
				continue;
			}
			string? exePath = ResolveExecutablePath(id);
			if (TryGovern(id, processName, exePath, escalation))
			{
				result = true;
				num--;
			}
			process.Dispose();
		}
		foreach (int item in list)
		{
			if (RestoreOne(item, "no-longer-eligible"))
			{
				result = true;
			}
		}
		lock (_gate)
		{
			if (_governed.Count > 0)
			{
				List<int> list2 = new List<int>();
				foreach (int key in _governed.Keys)
				{
					if (!hashSet.Contains(key))
					{
						list2.Add(key);
					}
				}
				foreach (int item2 in list2)
				{
					_governed.Remove(item2);
					_ledgerDirty = true;
				}
			}
			if (_pathCache.Count > 512)
			{
				List<int> list3 = new List<int>();
				foreach (int key2 in _pathCache.Keys)
				{
					if (!hashSet.Contains(key2))
					{
						list3.Add(key2);
					}
				}
				foreach (int item3 in list3)
				{
					_pathCache.Remove(item3);
				}
			}
		}
		return result;
	}

	private bool ShouldKeepGoverned(int pid, string name, int gamePid)
	{
		if (pid == gamePid)
		{
			return false;
		}
		if (IsForegroundPid(pid))
		{
			return false;
		}
		if (CleanName(name).Length == 0)
		{
			return false;
		}
		if (MatchesAny(_userWhitelist, name, ResolveExecutablePath(pid)))
		{
			return false;
		}
		if (IsHardProtected(name))
		{
			return false;
		}
		if (IsHardProtectedPath(ResolveExecutablePath(pid), name))
		{
			return false;
		}
		return true;
	}

	private bool IsEligible(int pid, string name, GovernanceEscalationLevel level, int gamePid, string? gameName, int selfPid)
	{
		if (pid <= 4)
		{
			return false;
		}
		if (pid == selfPid || pid == gamePid)
		{
			return false;
		}
		string text = CleanName(name);
		if (text.Length == 0)
		{
			return false;
		}
		if (!IsCurrentUserSession(pid))
		{
			return false;
		}
		if (IsForegroundPid(pid))
		{
			return false;
		}
		if (!string.IsNullOrEmpty(gameName) && string.Equals(text, CleanName(gameName), StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		string? text2 = ResolveExecutablePath(pid);
		if (IsHardProtected(text))
		{
			return false;
		}
		if (IsHardProtectedPath(text2, text))
		{
			return false;
		}
		if (MatchesAny(_userWhitelist, text, text2))
		{
			return false;
		}
		bool flag = IsClutterName(text);
		bool flag2 = _visibleWindowPids.Contains(pid);
		if (MatchesAny(_userBlacklist, text, text2))
		{
			return true;
		}
		if (flag2 && !flag)
		{
			return false;
		}
		switch (level)
		{
		case GovernanceEscalationLevel.Narrow:
			return flag;
		case GovernanceEscalationLevel.Balanced:
			if (flag)
			{
				return true;
			}
			if (flag2)
			{
				return false;
			}
			return !IsUnderWindowsDirectory(text2);
		case GovernanceEscalationLevel.Wide:
			return true;
		default:
			return false;
		}
	}

	private bool TryGovern(int pid, string name, string? exePath, GovernanceEscalationLevel level)
	{
		if (_recoveryPending || _ledgerUnreadable || IsHardProtected(name) || IsHardProtectedPath(exePath, name))
		{
			return false;
		}
		bool enableCpuPriority;
		bool enableEcoQos;
		bool enableTimerResolutionSuppression;
		bool enableIoPriority;
		bool enableMemoryPriority;
		lock (_gate)
		{
			enableCpuPriority = _options.EnableCpuPriority;
			enableEcoQos = _options.EnableEcoQos;
			enableTimerResolutionSuppression = _options.EnableTimerResolutionSuppression;
			enableIoPriority = _options.EnableIoPriority;
			enableMemoryPriority = _options.EnableMemoryPriority;
		}
		DateTime dateTime = DateTime.MinValue;
		try
		{
			using Process process = Process.GetProcessById(pid);
			string text = CleanName(process.ProcessName);
			if (text.Length > 0 && !string.Equals(text, CleanName(name), StringComparison.OrdinalIgnoreCase))
			{
				return false;
			}
			if (string.IsNullOrWhiteSpace(text) || !string.Equals(process.MainModule?.FileName, exePath, StringComparison.OrdinalIgnoreCase))
			{
				return false;
			}
			dateTime = process.StartTime.ToUniversalTime();
		}
		catch
		{
			return false;
		}
		if (dateTime == DateTime.MinValue)
		{
			return false;
		}
		nint num = NativeMethods.OpenProcess(4608u, bInheritHandle: false, pid);
		if (num == 0)
		{
			return false;
		}
		Originals originals = new Originals();
		GovernanceActions governanceActions = GovernanceActions.None;
		try
		{
			if (!SameStart(num, dateTime))
			{
				return false;
			}
			// 改动进程优先级前先预登记原值并落盘恢复账本，防止异常退出丢失原状态
			uint preCapturedPriority = enableCpuPriority ? NativeMethods.GetPriorityClass(num) : 0u;
			if (preCapturedPriority != 0)
			{
				originals.PriorityClass = preCapturedPriority;
				GovernedProcessInfo preInfo = new GovernedProcessInfo(pid, CleanName(name), exePath, GovernanceActions.CpuPriorityIdle, level, DateTime.UtcNow);
				lock (_gate)
				{
					_governed[pid] = new GovernedEntry(preInfo, originals, dateTime);
					_ledgerDirty = true;
				}
				try
				{
					PersistLedger();
				}
				catch
				{
					lock (_gate)
					{
						_governed.Remove(pid);
						_ledgerDirty = false;
					}
					return false;
				}
			}
			if (enableCpuPriority)
			{
				uint priorityClass = (preCapturedPriority != 0) ? preCapturedPriority : NativeMethods.GetPriorityClass(num);
				if (priorityClass != 0 && NativeMethods.SetPriorityClass(num, 64u))
				{
					originals.PriorityClass = priorityClass;
					governanceActions |= GovernanceActions.CpuPriorityIdle;
				}
			}
			if (enableEcoQos || enableTimerResolutionSuppression)
			{
				uint num2 = 0u;
				if (enableEcoQos)
				{
					num2 |= 1u;
				}
				if (enableTimerResolutionSuppression)
				{
					num2 |= 4u;
				}
				NativeMethods.PROCESS_POWER_THROTTLING_STATE pROCESS_POWER_THROTTLING_STATE = default(NativeMethods.PROCESS_POWER_THROTTLING_STATE);
				pROCESS_POWER_THROTTLING_STATE.Version = 1u;
				pROCESS_POWER_THROTTLING_STATE.ControlMask = 0u;
				pROCESS_POWER_THROTTLING_STATE.StateMask = 0u;
				NativeMethods.PROCESS_POWER_THROTTLING_STATE processInformation = pROCESS_POWER_THROTTLING_STATE;
				bool processInformation2 = NativeMethods.GetProcessInformation(num, 4, ref processInformation, 12);
				pROCESS_POWER_THROTTLING_STATE = default(NativeMethods.PROCESS_POWER_THROTTLING_STATE);
				pROCESS_POWER_THROTTLING_STATE.Version = 1u;
				pROCESS_POWER_THROTTLING_STATE.ControlMask = num2;
				pROCESS_POWER_THROTTLING_STATE.StateMask = num2;
				NativeMethods.PROCESS_POWER_THROTTLING_STATE processInformation3 = pROCESS_POWER_THROTTLING_STATE;
				bool flag = processInformation2 && NativeMethods.SetProcessInformation(num, 4, ref processInformation3, 12);
				bool flag2 = flag && enableTimerResolutionSuppression;
				if (processInformation2 && !flag && enableTimerResolutionSuppression && enableEcoQos)
				{
					pROCESS_POWER_THROTTLING_STATE = default(NativeMethods.PROCESS_POWER_THROTTLING_STATE);
					pROCESS_POWER_THROTTLING_STATE.Version = 1u;
					pROCESS_POWER_THROTTLING_STATE.ControlMask = 1u;
					pROCESS_POWER_THROTTLING_STATE.StateMask = 1u;
					NativeMethods.PROCESS_POWER_THROTTLING_STATE processInformation4 = pROCESS_POWER_THROTTLING_STATE;
					flag = NativeMethods.SetProcessInformation(num, 4, ref processInformation4, 12);
					flag2 = false;
				}
				if (flag)
				{
					if (processInformation2)
					{
						originals.ThrottleVersion = processInformation.Version;
						originals.ThrottleControlMask = processInformation.ControlMask;
						originals.ThrottleStateMask = processInformation.StateMask;
						originals.ThrottleCaptured = true;
					}
					if (enableEcoQos)
					{
						governanceActions |= GovernanceActions.PowerThrottling;
					}
					if (flag2)
					{
						governanceActions |= GovernanceActions.TimerResolutionSuppressed;
					}
				}
			}
			if (enableIoPriority)
			{
				int processInformation5 = 2;
				int returnLength;
				bool flag3 = NativeMethods.NtQueryInformationProcess(num, 33, ref processInformation5, 4, out returnLength) == 0;
				int processInformation6 = 0;
				if (((!flag3) ? (-1) : NativeMethods.NtSetInformationProcess(num, 33, ref processInformation6, 4)) == 0)
				{
					if (flag3)
					{
						originals.IoPriority = processInformation5;
						originals.IoCaptured = true;
					}
					governanceActions |= GovernanceActions.IoPriorityLow;
				}
			}
			if (enableMemoryPriority)
			{
				uint processInformation7 = 0u;
				bool processInformation8 = NativeMethods.GetProcessInformation(num, 0, ref processInformation7, 4);
				uint processInformation9 = 1u;
				if (processInformation8 && NativeMethods.SetProcessInformation(num, 0, ref processInformation9, 4))
				{
					if (processInformation8)
					{
						originals.MemoryPriority = processInformation7;
						originals.MemoryCaptured = true;
					}
					governanceActions |= GovernanceActions.MemoryPriorityLow;
				}
			}
		}
		finally
		{
			NativeMethods.CloseHandle(num);
		}
		if (governanceActions == GovernanceActions.None)
		{
			lock (_gate)
			{
				if (_governed.Remove(pid))
				{
					_ledgerDirty = true;
				}
				_totalFailed++;
			}
			return false;
		}
		GovernedProcessInfo governedProcessInfo = new GovernedProcessInfo(pid, CleanName(name), exePath, governanceActions, level, DateTime.UtcNow);
		lock (_gate)
		{
			_governed[pid] = new GovernedEntry(governedProcessInfo, originals, dateTime);
			_totalApplied++;
			_ledgerDirty = true;
			if (governanceActions != 0)
			{
				WriteLog($"governed={_governed.Count} (+{governedProcessInfo.ProcessName}/{pid} actions={governanceActions} level={level})");
			}
		}
		return true;
	}

	private bool RestoreOne(int pid, string reason)
	{
		lock (_gate)
		{
			if (!_governed.TryGetValue(pid, out GovernedEntry? value))
			{
				return false;
			}
			Recovery num = RestoreEntry(value, reason);
			_ledgerDirty = true;
			if (num != Recovery.Retry)
			{
				_governed.Remove(pid);
			}
			if (num == Recovery.Restored)
			{
				_totalRestored++;
			}
			return num == Recovery.Restored;
		}
	}

	private Recovery RestoreEntry(GovernedEntry entry, string reason)
	{
		Recovery recovery;
		try
		{
			recovery = RestoreChecked(entry);
		}
		catch (Exception ex)
		{
			WriteLog($"restore exception pid={entry.Info.ProcessId} type={ex.GetType().Name}");
			recovery = Recovery.Retry;
		}
		WriteLog($"restore pid={entry.Info.ProcessId} name={entry.Info.ProcessName} result={recovery} reason={reason}");
		return recovery;
	}

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool GetProcessTimes(nint handle, out long created, out long exited, out long kernel, out long user);

	private static bool SameStart(nint handle, DateTime expected)
	{
		if (expected != DateTime.MinValue && GetProcessTimes(handle, out var created, out var _, out var _, out var _))
		{
			return created == expected.ToFileTimeUtc();
		}
		return false;
	}

	private static Recovery RestoreChecked(GovernedEntry entry)
	{
		if (!MatchesGovernedIdentity(entry, out string detail))
		{
			switch (detail)
			{
			case "gone":
				return Recovery.Gone;
			case "name-mismatch":
			case "start-time-mismatch":
				return Recovery.Changed;
			default:
				return Recovery.Retry;
			}
		}
		if (entry.StartTimeUtc == DateTime.MinValue)
		{
			return Recovery.Changed;
		}
		nint num = NativeMethods.OpenProcess(4608u, bInheritHandle: false, entry.Info.ProcessId);
		if (num == 0)
		{
			return Recovery.Retry;
		}
		try
		{
			if (!SameStart(num, entry.StartTimeUtc))
			{
				return Recovery.Retry;
			}
			Originals originals = entry.Originals;
			bool flag = true;
			if (originals.MemoryCaptured)
			{
				uint processInformation = originals.MemoryPriority;
				uint processInformation2 = 0u;
				flag &= NativeMethods.SetProcessInformation(num, 0, ref processInformation, 4) && NativeMethods.GetProcessInformation(num, 0, ref processInformation2, 4) && processInformation2 == originals.MemoryPriority;
			}
			if (originals.IoCaptured)
			{
				int processInformation3 = originals.IoPriority;
				int processInformation4 = 0;
				flag &= NativeMethods.NtSetInformationProcess(num, 33, ref processInformation3, 4) == 0 && NativeMethods.NtQueryInformationProcess(num, 33, ref processInformation4, 4, out var _) == 0 && processInformation4 == originals.IoPriority;
			}
			if (originals.ThrottleCaptured)
			{
				NativeMethods.PROCESS_POWER_THROTTLING_STATE pROCESS_POWER_THROTTLING_STATE = default(NativeMethods.PROCESS_POWER_THROTTLING_STATE);
				pROCESS_POWER_THROTTLING_STATE.Version = originals.ThrottleVersion;
				pROCESS_POWER_THROTTLING_STATE.ControlMask = originals.ThrottleControlMask;
				pROCESS_POWER_THROTTLING_STATE.StateMask = originals.ThrottleStateMask;
				NativeMethods.PROCESS_POWER_THROTTLING_STATE processInformation5 = pROCESS_POWER_THROTTLING_STATE;
				pROCESS_POWER_THROTTLING_STATE = default(NativeMethods.PROCESS_POWER_THROTTLING_STATE);
				pROCESS_POWER_THROTTLING_STATE.Version = originals.ThrottleVersion;
				NativeMethods.PROCESS_POWER_THROTTLING_STATE processInformation6 = pROCESS_POWER_THROTTLING_STATE;
				flag &= NativeMethods.SetProcessInformation(num, 4, ref processInformation5, 12) && NativeMethods.GetProcessInformation(num, 4, ref processInformation6, 12) && processInformation6.ControlMask == originals.ThrottleControlMask && ((processInformation6.StateMask ^ originals.ThrottleStateMask) & originals.ThrottleControlMask) == 0;
			}
			if (originals.PriorityClass != 0)
			{
				flag &= NativeMethods.SetPriorityClass(num, originals.PriorityClass) && NativeMethods.GetPriorityClass(num) == originals.PriorityClass;
			}
			return (!flag) ? Recovery.Retry : Recovery.Restored;
		}
		finally
		{
			NativeMethods.CloseHandle(num);
		}
	}

	private static bool MatchesGovernedIdentity(GovernedEntry entry, out string detail)
	{
		detail = "ok";
		try
		{
			using Process process = Process.GetProcessById(entry.Info.ProcessId);
			if (!string.Equals(CleanName(process.ProcessName), entry.Info.ProcessName, StringComparison.OrdinalIgnoreCase))
			{
				detail = "name-mismatch";
				return false;
			}
			if (entry.StartTimeUtc != DateTime.MinValue)
			{
				DateTime dateTime;
				try
				{
					dateTime = process.StartTime.ToUniversalTime();
				}
				catch
				{
					detail = "start-time-unavailable";
					return false;
				}
				if (dateTime != entry.StartTimeUtc)
				{
					detail = "start-time-mismatch";
					return false;
				}
			}
			return true;
		}
		catch (ArgumentException)
		{
			detail = "gone";
			return false;
		}
		catch (InvalidOperationException)
		{
			detail = "gone";
			return false;
		}
		catch
		{
			detail = "unreadable";
			return false;
		}
	}

	private bool RestoreAll(string reason)
	{
		return RestoreBatch(reason) > 0;
	}

	private int RestoreBatch(string reason)
	{
		lock (_gate)
		{
			if (_governed.Count == 0)
			{
				return 0;
			}
			int num = 0;
			int[] array = _governed.Keys.ToArray();
			foreach (int pid in array)
			{
				if (RestoreOne(pid, reason))
				{
					num++;
				}
			}
			_escalation = GovernanceEscalationLevel.Narrow;
			_escalationStreak = 0;
			WriteLog($"restore all: verified={num} retry={_governed.Count} reason={reason}");
			PersistLedger();
			return num;
		}
	}

	private bool GovernedMatches(string entry)
	{
		lock (_gate)
		{
			foreach (GovernedEntry value in _governed.Values)
			{
				if (string.Equals(value.Info.ProcessName, CleanName(entry), StringComparison.OrdinalIgnoreCase))
				{
					return true;
				}
				if (!string.IsNullOrEmpty(value.Info.ExecutablePath) && string.Equals(value.Info.ExecutablePath, entry, StringComparison.OrdinalIgnoreCase))
				{
					return true;
				}
			}
		}
		return false;
	}

	private void RestoreMatched(string entry, string reason)
	{
		List<int> list = new List<int>();
		lock (_gate)
		{
			foreach (GovernedEntry value in _governed.Values)
			{
				bool num = string.Equals(value.Info.ProcessName, CleanName(entry), StringComparison.OrdinalIgnoreCase);
				bool flag = !string.IsNullOrEmpty(value.Info.ExecutablePath) && string.Equals(value.Info.ExecutablePath, entry, StringComparison.OrdinalIgnoreCase);
				if (num || flag)
				{
					list.Add(value.Info.ProcessId);
				}
			}
		}
		foreach (int item in list)
		{
			RestoreOne(item, reason);
		}
	}

	private void SampleSystemLoad(bool forceInitial)
	{
		int cpuLoadPercent = _cpuLoadPercent;
		try
		{
			if (NativeMethods.GetSystemTimes(out var lpIdleTime, out var lpKernelTime, out var lpUserTime))
			{
				ulong num = lpIdleTime.ToUInt64();
				ulong num2 = lpKernelTime.ToUInt64();
				ulong num3 = lpUserTime.ToUInt64();
				if (!forceInitial && _prevIdle != 0L)
				{
					ulong num4 = ((num > _prevIdle) ? (num - _prevIdle) : 0);
					ulong num5 = ((num2 > _prevKernel) ? (num2 - _prevKernel) : 0);
					ulong num6 = ((num3 > _prevUser) ? (num3 - _prevUser) : 0);
					ulong num7 = num5 + num6;
					if (num7 != 0L)
					{
						cpuLoadPercent = (int)Math.Clamp(((num7 > num4) ? (num7 - num4) : 0) * 100 / num7, 0uL, 100uL);
					}
				}
				_prevIdle = num;
				_prevKernel = num2;
				_prevUser = num3;
			}
			NativeMethods.MEMORYSTATUSEX mEMORYSTATUSEX = default(NativeMethods.MEMORYSTATUSEX);
			mEMORYSTATUSEX.dwLength = (uint)Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>();
			NativeMethods.MEMORYSTATUSEX lpBuffer = mEMORYSTATUSEX;
			if (NativeMethods.GlobalMemoryStatusEx(ref lpBuffer))
			{
				_memoryLoadPercent = (int)Math.Clamp(lpBuffer.dwMemoryLoad, 0u, 100u);
			}
		}
		catch
		{
		}
		_cpuLoadPercent = cpuLoadPercent;
	}

	private static ForegroundProcessSnapshot? SafeGetForegroundSnapshot()
	{
		try
		{
			ForegroundProcessSnapshot? foregroundProcessSnapshot = Win32Interop.GetForegroundProcessSnapshot();
			return (foregroundProcessSnapshot != null && foregroundProcessSnapshot.ProcessId > 0) ? foregroundProcessSnapshot : null;
		}
		catch
		{
			return null;
		}
	}

	private bool IsForegroundPid(int pid)
	{
		if (pid > 0)
		{
			return pid == _foregroundPid;
		}
		return false;
	}

	private static string CleanName(string? name)
	{
		if (string.IsNullOrWhiteSpace(name))
		{
			return string.Empty;
		}
		string text = name.Trim();
		if (text.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
		{
			string text2 = text;
			text = text2.Substring(0, text2.Length - 4);
		}
		return text;
	}

	private static bool MatchesAny(HashSet<string> set, string name, string? path)
	{
		if (set.Count == 0)
		{
			return false;
		}
		string text = CleanName(name);
		if (text.Length > 0 && set.Contains(text))
		{
			return true;
		}
		if (!string.IsNullOrEmpty(path))
		{
			return set.Contains(path);
		}
		return false;
	}

	private string? ResolveExecutablePath(int pid)
	{
		lock (_gate)
		{
			if (_pathCache.TryGetValue(pid, out var value))
			{
				return value.ExecutablePath;
			}
		}
		string? text = NativeMethods.QueryFullProcessImagePath(pid);
		lock (_gate)
		{
			_pathCache[pid] = new CachedProcess(text);
			return text;
		}
	}

	private static bool IsUnderWindowsDirectory(string? exePath)
	{
		if (string.IsNullOrEmpty(exePath))
		{
			return false;
		}
		string folderPath = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
		if (string.IsNullOrEmpty(folderPath))
		{
			return false;
		}
		ReadOnlySpan<char> readOnlySpan = folderPath;
		char reference = Path.DirectorySeparatorChar;
		return exePath.StartsWith(string.Concat(readOnlySpan, new ReadOnlySpan<char>(ref reference)), StringComparison.OrdinalIgnoreCase);
	}

	private static bool IsCurrentUserSession(int pid)
	{
		try
		{
			if (!NativeMethods.ProcessIdToSessionId((uint)pid, out var pSessionId))
			{
				return false;
			}
			using Process process = Process.GetCurrentProcess();
			return pSessionId == (uint)process.SessionId;
		}
		catch
		{
			return false;
		}
	}

	private static void CollectVisibleWindowOwners(HashSet<int> target)
	{
		HashSet<int> target2 = target;
		try
		{
			NativeMethods.EnumWindows(delegate(nint hwnd, nint lParam)
			{
				try
				{
					if (!NativeMethods.IsWindowVisible(hwnd))
					{
						return true;
					}
					if ((((IntPtr)NativeMethods.GetWindowLongPtrSafe(hwnd, -20)).ToInt64() & 0x80) != 0L)
					{
						return true;
					}
					NativeMethods.GetWindowThreadProcessId(hwnd, out var lpdwProcessId);
					if (lpdwProcessId != 0)
					{
						target2.Add((int)lpdwProcessId);
					}
				}
				catch
				{
				}
				return true;
			}, IntPtr.Zero);
		}
		catch
		{
		}
	}

	private static bool IsHardProtected(string name)
	{
		string text = CleanName(name);
		if (text.Length == 0)
		{
			return true;
		}
		if (!GameProcessProtection.Matches(text, null) && !SystemProtectedNames.Contains(text) && !AntiCheatProtectedNames.Contains(text))
		{
			return PeripheralProtectedNames.Contains(text);
		}
		return true;
	}

	private static bool IsHardProtectedPath(string? exePath, string name)
	{
		if (string.IsNullOrEmpty(exePath))
		{
			return true;
		}
		if (!GameProcessProtection.Matches(name, exePath))
		{
			return IsAntiCheatPath(exePath);
		}
		return true;
	}

	private static bool IsAntiCheatPath(string? exePath)
	{
		if (string.IsNullOrEmpty(exePath))
		{
			return false;
		}
		string[] array = new string[9] { "\\anticheat", "\\anti-cheat", "\\easyanticheat", "\\battleye", "\\vanguard", "\\riot client", "\\ace\\", "\\nprotect", "\\xigncode" };
		foreach (string value in array)
		{
			if (exePath.Contains(value, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		return false;
	}

	private static bool IsClutterName(string name)
	{
		return ClutterNames.Contains(CleanName(name));
	}

	private void LoadUserLists()
	{
		try
		{
			if (!File.Exists(_userListsPath))
			{
				return;
			}
			UserListsFile? userListsFile = JsonSerializer.Deserialize<UserListsFile>(File.ReadAllText(_userListsPath, Encoding.UTF8), JsonOptions);
			if (userListsFile == null)
			{
				return;
			}
			lock (_gate)
			{
				foreach (string item in userListsFile.Whitelist)
				{
					string text = NormalizeEntry(item);
					if (text.Length > 0)
					{
						_userWhitelist.Add(text);
					}
				}
				foreach (string item2 in userListsFile.Blacklist)
				{
					string text2 = NormalizeEntry(item2);
					if (text2.Length > 0)
					{
						_userBlacklist.Add(text2);
					}
				}
				_options.Enabled = userListsFile.Enabled;
				if (Enum.TryParse<GovernanceMode>(userListsFile.Mode, ignoreCase: true, out var result) && result != 0)
				{
					_options.Mode = result;
				}
			}
		}
		catch (Exception ex)
		{
			WriteLog("load user lists failed: " + ex.Message);
		}
	}

	private void SaveUserLists()
	{
		try
		{
			UserListsFile value;
			lock (_gate)
			{
				value = new UserListsFile
				{
					SchemaVersion = 1,
					Enabled = _options.Enabled,
					Mode = _options.Mode.ToString(),
					Whitelist = new List<string>(_userWhitelist),
					Blacklist = new List<string>(_userBlacklist)
				};
			}
			TryEnsureDirectory(_governanceRoot);
			string text = _userListsPath + ".tmp";
			File.WriteAllText(text, JsonSerializer.Serialize(value, JsonOptions), Encoding.UTF8);
			File.Move(text, _userListsPath, overwrite: true);
		}
		catch (Exception ex)
		{
			WriteLog("save user lists failed: " + ex.Message);
		}
	}

	private bool AddUserListEntry(HashSet<string> set, string entry)
	{
		string text = NormalizeEntry(entry);
		if (text.Length == 0)
		{
			return false;
		}
		lock (_gate)
		{
			return set.Add(text);
		}
	}

	private bool RemoveUserListEntry(HashSet<string> set, string entry)
	{
		string text = NormalizeEntry(entry);
		if (text.Length == 0)
		{
			return false;
		}
		bool flag;
		lock (_gate)
		{
			flag = set.Remove(text);
		}
		if (flag)
		{
			SaveUserLists();
		}
		return flag;
	}

	private static string NormalizeEntry(string? entry)
	{
		if (string.IsNullOrWhiteSpace(entry))
		{
			return string.Empty;
		}
		string text = entry.Trim().Trim('"');
		if (text.Length == 0)
		{
			return string.Empty;
		}
		if (!text.Contains(Path.DirectorySeparatorChar) && !text.Contains(Path.AltDirectorySeparatorChar))
		{
			return CleanName(text);
		}
		return text;
	}

	private static IReadOnlyList<string> SortedCopy(HashSet<string> set)
	{
		List<string> list = new List<string>(set);
		list.Sort(StringComparer.OrdinalIgnoreCase);
		return list;
	}

	private void WriteLedgerLockedSafe()
	{
		try
		{
			LedgerFile ledgerFile;
			lock (_gate)
			{
				ledgerFile = new LedgerFile
				{
					SchemaVersion = 1,
					SavedUtc = DateTime.UtcNow,
					Entries = new List<LedgerEntryDto>(_governed.Count)
				};
				foreach (GovernedEntry value in _governed.Values)
				{
					ledgerFile.Entries.Add(new LedgerEntryDto
					{
						ProcessId = value.Info.ProcessId,
						ProcessName = value.Info.ProcessName,
						ExecutablePath = value.Info.ExecutablePath,
						ProcessStartUtc = value.StartTimeUtc,
						OriginalPriorityClass = value.Originals.PriorityClass,
						OriginalIoPriority = (value.Originals.IoCaptured ? new int?(value.Originals.IoPriority) : null),
						OriginalMemoryPriority = (value.Originals.MemoryCaptured ? new uint?(value.Originals.MemoryPriority) : null),
						OriginalThrottleVersion = (value.Originals.ThrottleCaptured ? new uint?(value.Originals.ThrottleVersion) : null),
						OriginalThrottleControlMask = (value.Originals.ThrottleCaptured ? new uint?(value.Originals.ThrottleControlMask) : null),
						OriginalThrottleStateMask = (value.Originals.ThrottleCaptured ? new uint?(value.Originals.ThrottleStateMask) : null)
					});
				}
			}
			TryEnsureDirectory(_governanceRoot);
			if (ledgerFile.Entries.Count == 0)
			{
				File.Delete(_ledgerPath);
				return;
			}
			string text = _ledgerPath + ".tmp";
			File.WriteAllText(text, JsonSerializer.Serialize(ledgerFile, JsonOptions), Encoding.UTF8);
			File.Move(text, _ledgerPath, overwrite: true);
		}
		catch (Exception ex)
		{
			lock (_gate)
			{
				_ledgerDirty = true;
			}
			WriteLog("write ledger failed: " + ex.Message);
		}
	}

	private void ClearLedger()
	{
		try
		{
			if (File.Exists(_ledgerPath))
			{
				File.Delete(_ledgerPath);
			}
		}
		catch
		{
		}
	}

	private void TryRecoverAbandonedSession()
	{
		try
		{
			if (!File.Exists(_ledgerPath))
			{
				return;
			}
			_recoveryPending = true;
			LedgerFile? ledgerFile = JsonSerializer.Deserialize<LedgerFile>(File.ReadAllText(_ledgerPath, Encoding.UTF8), JsonOptions);
			if (ledgerFile?.Entries == null || ledgerFile.Entries.Count == 0)
			{
				ClearLedger();
				_recoveryPending = false;
				return;
			}
			int num = 0;
			int num2 = 0;
			int num3 = 0;
			int num4 = 0;
			foreach (LedgerEntryDto entry in ledgerFile.Entries)
			{
				if (entry.ProcessId <= 4 || entry.ProcessId == Environment.ProcessId)
				{
					num2++;
					continue;
				}
				GovernedProcessInfo info = new GovernedProcessInfo(entry.ProcessId, entry.ProcessName, entry.ExecutablePath, GovernanceActions.None, GovernanceEscalationLevel.Narrow, DateTime.UtcNow);
				Originals originals = new Originals
				{
					PriorityClass = entry.OriginalPriorityClass,
					ThrottleVersion = entry.OriginalThrottleVersion.GetValueOrDefault(1u),
					ThrottleControlMask = entry.OriginalThrottleControlMask.GetValueOrDefault(),
					ThrottleStateMask = entry.OriginalThrottleStateMask.GetValueOrDefault(),
					ThrottleCaptured = entry.OriginalThrottleControlMask.HasValue,
					IoPriority = entry.OriginalIoPriority.GetValueOrDefault(2),
					IoCaptured = entry.OriginalIoPriority.HasValue,
					MemoryPriority = entry.OriginalMemoryPriority.GetValueOrDefault(5u),
					MemoryCaptured = entry.OriginalMemoryPriority.HasValue
				};
				GovernedEntry governedEntry = new GovernedEntry(info, originals, entry.ProcessStartUtc);
				switch (RestoreEntry(governedEntry, "crash-recovery"))
				{
				case Recovery.Restored:
					num++;
					break;
				case Recovery.Gone:
					num3++;
					break;
				case Recovery.Changed:
					num2++;
					break;
				case Recovery.Retry:
					lock (_gate)
					{
						_governed[entry.ProcessId] = governedEntry;
					}
					num4++;
					break;
				}
			}
			lock (_gate)
			{
				_ledgerDirty = true;
				PersistLedger();
			}
			_recoveryReport = $"上次遗留 {ledgerFile.Entries.Count} 条：核对恢复 {num}，进程退出 {num3}，身份变化或不明 {num2}，待重试 {num4}。";
			WriteLog(_recoveryReport);
		}
		catch (Exception ex)
		{
			_ledgerUnreadable = true;
			_recoveryReport = "恢复失败: " + ex.Message;
			WriteLog("crash recovery failed: " + ex.Message);
		}
		finally
		{
			_recoveryPending = false;
		}
	}

	private void WriteLog(string message)
	{
		try
		{
			if (++_logWrites % 50 == 0L)
			{
				FileInfo fileInfo = new FileInfo(_logPath);
				if (fileInfo.Exists && fileInfo.Length > 4194304)
				{
					string text = _logPath + ".1";
					File.Delete(text);
					File.Move(_logPath, text);
				}
			}
			File.AppendAllText(_logPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}", Encoding.UTF8);
		}
		catch
		{
		}
	}

	private static void TryEnsureDirectory(string dir)
	{
		try
		{
			Directory.CreateDirectory(dir);
		}
		catch
		{
		}
	}

	private static void CopyOptions(BackgroundGovernanceOptions from, BackgroundGovernanceOptions to)
	{
		to.Enabled = from.Enabled;
		to.Mode = from.Mode;
		to.SampleIntervalMs = from.SampleIntervalMs;
		to.EnableCpuPriority = from.EnableCpuPriority;
		to.EnableEcoQos = from.EnableEcoQos;
		to.EnableTimerResolutionSuppression = from.EnableTimerResolutionSuppression;
		to.EnableIoPriority = from.EnableIoPriority;
		to.EnableMemoryPriority = from.EnableMemoryPriority;
		to.EnableDynamicEscalation = from.EnableDynamicEscalation;
		to.BalancedLoadThresholdPercent = Math.Clamp(from.BalancedLoadThresholdPercent, 1, 100);
		to.WideLoadThresholdPercent = Math.Clamp(from.WideLoadThresholdPercent, 1, 100);
		to.EscalationHysteresisPercent = Math.Clamp(from.EscalationHysteresisPercent, 0, 50);
		to.EscalationConfirmTicks = Math.Clamp(from.EscalationConfirmTicks, 1, 60);
		to.MaxApplicationsPerTick = Math.Clamp(from.MaxApplicationsPerTick, 1, 500);
	}

	internal GovernanceApplyOutcome GovernProcess(int pid, string name, string? exePath, GovernanceEscalationLevel level, string reason, GovernanceWriteEpoch.Ticket ticket)
	{
		if (level == GovernanceEscalationLevel.Wide)
		{
			return GovernanceApplyOutcome.NotEligible;
		}
		if (pid <= 4 || pid == Environment.ProcessId)
		{
			return GovernanceApplyOutcome.Protected;
		}
		string clean = CleanName(name);
		if (clean.Length == 0)
		{
			return GovernanceApplyOutcome.NotEligible;
		}
		if (AntiCheatProtectedNames.Contains(clean) || IsAntiCheatPath(exePath))
		{
			return GovernanceApplyOutcome.AntiCheat;
		}
		if (IsHardProtected(clean))
		{
			return GovernanceApplyOutcome.Protected;
		}
		string? resolvedPath = (string.IsNullOrWhiteSpace(exePath) ? ResolveExecutablePath(pid) : exePath);
		if (IsAntiCheatPath(resolvedPath))
		{
			return GovernanceApplyOutcome.AntiCheat;
		}
		if (IsHardProtectedPath(resolvedPath, clean))
		{
			return GovernanceApplyOutcome.Protected;
		}
		lock (_gate)
		{
			if (MatchesAny(_userWhitelist, clean, resolvedPath))
			{
				return GovernanceApplyOutcome.Protected;
			}
			if (_governed.ContainsKey(pid))
			{
				return GovernanceApplyOutcome.AlreadyGoverned;
			}
		}
		if (!IsCurrentUserSession(pid))
		{
			return GovernanceApplyOutcome.Protected;
		}
		try
		{
			if (!ticket.TrySubmit(() => TryGovern(pid, clean, resolvedPath, level), out var applied))
			{
				return GovernanceApplyOutcome.NotEligible;
			}
			if (!applied)
			{
				WriteLog($"govern skipped pid={pid} name={clean} reason={reason}:not-applied level={level}");
				return GovernanceApplyOutcome.Failed;
			}
			return GovernanceApplyOutcome.Applied;
		}
		catch (Exception ex)
		{
			WriteLog($"govern failed pid={pid} name={clean} reason={reason}:{ex.GetType().Name} level={level}: {ex.Message}");
			return GovernanceApplyOutcome.Failed;
		}
	}
}
