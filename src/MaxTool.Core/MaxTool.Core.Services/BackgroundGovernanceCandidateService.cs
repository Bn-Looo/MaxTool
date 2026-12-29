using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace MaxTool.Core.Services;

public sealed class BackgroundGovernanceCandidateService
{
	private sealed class Draft
	{
		public int Pid;

		public string Name = "";

		public string? ExePath;

		public int SessionId;

		public long WorkingSetBytes;

		public long PrivateBytes;

		public TimeSpan? CpuTime;

		public double SampleMs;

		public DateTimeOffset? StartTimeUtc;

		public double? CpuPercent;

		public bool IsForeground;

		public bool IsGame;

		public bool HasVisibleWindow;

		public Classification Classification;
	}

	private readonly record struct Classification(string? ProtectedKind, string? ProtectedReason, string? SkipReason, string? Source)
	{
		public bool IsProtected => ProtectedKind != null;

		public static Classification Protected(string kind, string reason)
		{
			return new Classification(kind, reason, null, null);
		}

		public static Classification Skipped(string reason)
		{
			return new Classification(null, null, reason, null);
		}

		public static Classification Candidate(string source)
		{
			return new Classification(null, null, null, source);
		}
	}

	private readonly record struct ProcessTreeRow(int Pid, int ParentPid, string Name);

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct ProcessEntry32
	{
		public uint dwSize;

		public uint cntUsage;

		public int th32ProcessID;

		public nint th32DefaultHeapID;

		public uint th32ModuleID;

		public uint cntThreads;

		public int th32ParentProcessID;

		public int pcPriClassBase;

		public uint dwFlags;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
		public string szExeFile;
	}

	public const string Phase = "P0-readonly";

	public const int CpuSampleWindowMs = 200;

	private static readonly string[] PlannedActionNames = new string[5] { "cpuPriorityIdle", "ecoQos", "timerResolution", "ioPriority", "memoryPriority" };

	private static readonly HashSet<string> SelfNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "MaxTool", "MaxTool.App", "MaxTool.Core", "MaxTool.Host" };

	private static readonly HashSet<string> SystemCoreNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"Idle", "System", "Registry", "Memory Compression", "Secure System", "smss", "csrss", "wininit", "winlogon", "services",
		"lsass", "lsaiso", "svchost", "dllhost", "conhost", "dwm", "fontdrvhost", "sihost", "shellhost", "spoolsv",
		"taskhostw", "taskhost", "runtimebroker", "wudfhost", "wmiprvse", "SearchIndexer", "SearchProtocolHost", "SearchFilterHost", "SearchHost", "SearchApp",
		"SecurityHealthService", "SecurityHealthSystray", "MsMpEng", "NisSrv", "MpDefenderCoreService", "TrustedInstaller", "TiWorker", "MoUsoCoreWorker", "usocoreworker", "LogonUI",
		"userinit", "SystemSettings", "ShellExperienceHost", "StartMenuExperienceHost", "LockApp", "explorer", "Smartscreen", "smartscreen", "ConsentUX", "consent",
		"audiodg", "AudioEndpointBuilder", "AudioSrv", "ctfmon", "TextInputHost", "TabTip", "osk", "InputPersonalization", "ChsIME", "ChsPinyinDS",
		"imebroker", "PinyinDS", "backgroundTaskHost", "ApplicationFrameHost", "SystemSettingsBroker"
	};

	private static readonly HashSet<string> AntiCheatNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"SGuard", "SGuard64", "SGuardSvc64", "SGuardUpdate", "ACE-Tray", "ACE-Guard Client", "AntiCheatExpert", "AntiCheatExpert Service", "AntiCheatExpertSvc", "TenProtect",
		"TP3Helper", "TPHelper", "EasyAntiCheat", "EasyAntiCheat_EOS", "EasyAntiCheat_Service", "EAClient", "BEService", "BEService_x64", "BEClient", "BEClient_x64",
		"BEServer", "BEServer_x64", "BattlEye", "vgc", "vgk", "vgtray", "RiotClientServices", "RiotClientCrashHandler", "mhyprot", "mhyprot2",
		"mhyprot3", "mhyprot4", "HoYoProtect", "nprotect", "npggNT", "NPGMUpdater", "GameGuard", "XIGNCODE", "xhunter1", "xhunter64",
		"PnkBstrA", "PnkBstrB", "Warden", "FaceitAC", "ESEA", "WeGameHelper"
	};

	private static readonly string[] AntiCheatPathMarkers = new string[11]
	{
		"\\anticheat", "\\anti-cheat", "\\easyanticheat", "\\battleye", "\\vanguard", "\\riot client", "\\ace\\", "\\nprotect", "\\xigncode", "\\gameguard",
		"\\sguard"
	};

	private static readonly HashSet<string> PeripheralNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"RtkAudUService64", "RtkAudioService64", "RTKAudUSBService", "RtkBtManServ", "NahimicAPI", "NahimicAPISvc", "NahimicSvc32", "NahimicSvc64", "Nahimic3Svc", "WavesSvc64",
		"WavesSysSvc64", "DolbyDAX2API", "DolbyDAXAPI", "SonicStudioSvc", "SonicStudio3Svc", "SteelSeriesSonar", "nvcontainer", "NVDisplay.Container", "nvsphelper64", "igfxEM",
		"igfxCUIService", "AMD External Events Utility", "amdfendr", "amdwddmg", "GPDTool", "GPDKeyboard", "GPDKeyboardTools", "HandheldOpti", "PresentMon", "RTSS",
		"RTSSHooksLoader64", "CapFrameX", "msedgewebview2", "WebViewHost"
	};

	private static readonly HashSet<string> ClutterNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"EpicGamesLauncher", "EpicWebHelper", "GalaxyClient", "GalaxyClientHelper", "EADesktop", "EABackgroundService", "upc", "UplayWebCore", "UbisoftConnect", "Battle.net",
		"Agent", "BlizzardError", "XboxApp", "GameBar", "GameBarFTServer", "Widgets", "WidgetService", "PhoneExperienceHost", "YourPhone", "CrossDeviceService",
		"msedge", "chrome", "firefox", "brave", "opera", "vivaldi", "qqbrowser", "OneDrive", "Dropbox", "BaiduNetdisk",
		"quark", "Thunder", "115Browser", "Wallpaper32", "Wallpaper64", "ui32", "Discord", "KOOK", "TeamSpeak3", "YY",
		"Spotify", "QQMusic", "CloudMusic", "KuGou", "ThunderPlatform", "AdobeIPCBroker", "Creative Cloud", "CCXProcess", "node", "Adobe Desktop Service"
	};

	private const uint ProcessQueryLimitedInformation = 4096u;

	public async Task<GovernanceCandidateSnapshot> ScanAsync(GovernanceScanRequest? request = null, CancellationToken cancellationToken = default(CancellationToken))
	{
		if (request == null)
		{
			request = new GovernanceScanRequest();
		}
		DateTimeOffset startedAt = DateTimeOffset.Now;
		Stopwatch stopwatch = Stopwatch.StartNew();
		int processId = Environment.ProcessId;
		int currentSession = ReadCurrentSessionId();
		HashSet<int>? windowedPids = ((request.WindowedProcessIds == null) ? null : new HashSet<int>(request.WindowedProcessIds));
		string[] gameDirs = NormalizeDirectories(request.ActiveGameDirectories);
		string windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows) ?? "";
		int gamePid = ((request.ActiveGamePid > 0) ? request.ActiveGamePid : (request.IsForegroundFullscreenGame ? request.ForegroundPid : 0));
		List<Draft> drafts = new List<Draft>(256);
		System.Diagnostics.Process[] processes = System.Diagnostics.Process.GetProcesses();
		try
		{
			System.Diagnostics.Process[] array = processes;
			for (int i = 0; i < array.Length; i++)
			{
				cancellationToken.ThrowIfCancellationRequested();
				Draft? draft = ReadRaw(array[i], stopwatch);
				if (draft != null)
				{
					drafts.Add(draft);
				}
			}
		}
		finally
		{
			System.Diagnostics.Process[] array2 = processes;
			foreach (System.Diagnostics.Process process in array2)
			{
				try
				{
					process.Dispose();
				}
				catch
				{
				}
			}
		}
		HashSet<int> hashSet = (from d in drafts
			where d.Pid == gamePid || IsUnderAnyDirectory(d.ExePath, gameDirs) || (d.Name.Length > 0 && GameProcessProtection.Matches(d.Name, d.ExePath))
			select d.Pid).ToHashSet();
		if (gamePid > 0)
		{
			hashSet.Add(gamePid);
		}
		HashSet<int> gameFamilyPids = CollectGameFamilyPids(hashSet);
		foreach (Draft item in drafts)
		{
			item.Classification = Classify(item, request, processId, currentSession, windowedPids, gameDirs, windowsDir, gameFamilyPids);
		}
		if (drafts.Count > 0 && !cancellationToken.IsCancellationRequested)
		{
			try
			{
				await Task.Delay(200, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
			}
			catch (OperationCanceledException)
			{
			}
		}
		foreach (Draft item2 in drafts)
		{
			cancellationToken.ThrowIfCancellationRequested();
			item2.CpuPercent = MeasureCpuPercent(item2, stopwatch);
		}
		List<GovernanceProcessEntry> list = new List<GovernanceProcessEntry>();
		List<GovernanceProcessEntry> list2 = new List<GovernanceProcessEntry>();
		List<GovernanceProcessEntry> list3 = new List<GovernanceProcessEntry>();
		long num = 0L;
		foreach (Draft item3 in drafts)
		{
			GovernanceProcessEntry governanceProcessEntry = ToEntry(item3);
			if (governanceProcessEntry.IsProtected)
			{
				list2.Add(governanceProcessEntry);
			}
			else if (governanceProcessEntry.CandidateEligible)
			{
				list.Add(governanceProcessEntry);
				num += governanceProcessEntry.WorkingSetBytes;
			}
			else
			{
				list3.Add(governanceProcessEntry);
			}
		}
		list.Sort(delegate(GovernanceProcessEntry a, GovernanceProcessEntry b)
		{
			int num3 = b.WorkingSetBytes.CompareTo(a.WorkingSetBytes);
			return (num3 != 0) ? num3 : a.Pid.CompareTo(b.Pid);
		});
		list2.Sort(delegate(GovernanceProcessEntry a, GovernanceProcessEntry b)
		{
			int num2 = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
			return (num2 != 0) ? num2 : a.Pid.CompareTo(b.Pid);
		});
		list3.Sort((GovernanceProcessEntry a, GovernanceProcessEntry b) => b.WorkingSetBytes.CompareTo(a.WorkingSetBytes));
		stopwatch.Stop();
		return new GovernanceCandidateSnapshot
		{
			Ok = true,
			Phase = "P0-readonly",
			ReadOnly = true,
			ActionsEnabled = false,
			PlannedActions = PlannedActionNames,
			ScannedAt = startedAt,
			ScanDurationMs = (int)Math.Round(stopwatch.Elapsed.TotalMilliseconds),
			CpuSampleWindowMs = 200,
			CpuCount = Environment.ProcessorCount,
			TotalProcessCount = drafts.Count,
			CandidateCount = list.Count,
			ProtectedCount = list2.Count,
			ExcludedCount = list3.Count,
			CandidateMemoryBytes = num,
			ForegroundPid = request.ForegroundPid,
			ForegroundName = request.ForegroundProcessName,
			IsForegroundFullscreenGame = request.IsForegroundFullscreenGame,
			ActiveGamePid = request.ActiveGamePid,
			ActiveGameTitle = request.ActiveGameTitle,
			ActiveGameStartTimeUtc = request.ActiveGameStartTimeUtc,
			GameFamilyProtectedCount = list2.Count((GovernanceProcessEntry e) => string.Equals(e.ProtectedReason, "game-family", StringComparison.OrdinalIgnoreCase)),
			Candidates = list,
			ProtectedEntries = list2,
			Excluded = list3
		};
	}

	private static Draft? ReadRaw(System.Diagnostics.Process process, Stopwatch stopwatch)
	{
		int id;
		try
		{
			id = process.Id;
		}
		catch
		{
			return null;
		}
		return new Draft
		{
			Pid = id,
			SampleMs = stopwatch.Elapsed.TotalMilliseconds,
			Name = TryRead(process, (System.Diagnostics.Process p) => p.ProcessName, ""),
			SessionId = TryRead(process, (System.Diagnostics.Process p) => p.SessionId, -1),
			WorkingSetBytes = TryRead(process, (System.Diagnostics.Process p) => p.WorkingSet64, 0L),
			PrivateBytes = TryRead(process, (System.Diagnostics.Process p) => p.PrivateMemorySize64, 0L),
			CpuTime = TryRead(process, (Func<System.Diagnostics.Process, TimeSpan?>)((System.Diagnostics.Process p) => p.TotalProcessorTime), (TimeSpan?)null),
			StartTimeUtc = TryRead(process, (Func<System.Diagnostics.Process, DateTimeOffset?>)((System.Diagnostics.Process p) => p.StartTime.ToUniversalTime()), (DateTimeOffset?)null),
			ExePath = QueryImagePath(id)
		};
	}

	private static T TryRead<T>(System.Diagnostics.Process process, Func<System.Diagnostics.Process, T> selector, T fallback)
	{
		try
		{
			return selector(process);
		}
		catch
		{
			return fallback;
		}
	}

	private static Classification Classify(Draft draft, GovernanceScanRequest request, int selfPid, int currentSession, HashSet<int>? windowedPids, string[] gameDirs, string windowsDir, HashSet<int> gameFamilyPids)
	{
		bool flag = (draft.IsGame = draft.Pid == request.ActiveGamePid || (request.IsForegroundFullscreenGame && draft.Pid == request.ForegroundPid) || IsUnderAnyDirectory(draft.ExePath, gameDirs));
		draft.IsForeground = request.ForegroundPid > 0 && draft.Pid == request.ForegroundPid;
		draft.HasVisibleWindow = windowedPids?.Contains(draft.Pid) ?? false;
		if (draft.Pid <= 4)
		{
			return Classification.Protected("system-core", "系统空闲/内核进程（PID ≤ 4）");
		}
		if (draft.Name.Length == 0)
		{
			return Classification.Protected("unknown", "读不到进程名，按系统进程保守保护");
		}
		if (draft.Pid == selfPid || SelfNames.Contains(draft.Name))
		{
			return Classification.Protected("self", "MaxTool 自身进程");
		}
		if (currentSession >= 0 && draft.SessionId >= 0 && draft.SessionId != currentSession)
		{
			return Classification.Protected("other-session", $"属于其他登录会话（session {draft.SessionId}），不跨会话治理");
		}
		if (string.IsNullOrWhiteSpace(draft.ExePath))
		{
			return Classification.Protected("unknown", "取不到可执行路径，无法确认身份");
		}
		if (SystemCoreNames.Contains(draft.Name))
		{
			return Classification.Protected("system-core", "系统关键进程（" + draft.Name + "）");
		}
		if (AntiCheatNames.Contains(draft.Name) || ContainsAnyMarker(draft.ExePath, AntiCheatPathMarkers))
		{
			return Classification.Protected("anti-cheat", "反作弊进程（" + draft.Name + "），误压会封号或掉线");
		}
		if (GameProcessProtection.Matches(draft.Name, draft.ExePath))
		{
			return Classification.Protected("game-tools", "游戏、安装、显卡或录制工具");
		}
		if (string.IsNullOrWhiteSpace(draft.ExePath) || !draft.StartTimeUtc.HasValue)
		{
			return Classification.Protected("unknown", "进程身份不完整");
		}
		if (PeripheralNames.Contains(draft.Name))
		{
			return Classification.Protected("peripheral", "音频/输入/显示/掌机工具（" + draft.Name + "），压了会掉声音或掉触控");
		}
		if (IsUnderDirectory(draft.ExePath, windowsDir))
		{
			return Classification.Protected("windows-dir", "位于 Windows 目录，按系统组件保护");
		}
		if (flag)
		{
			return Classification.Skipped("game-body");
		}
		if (IsUnderAnyDirectory(draft.ExePath, gameDirs))
		{
			return Classification.Protected("game-files", "位于正在运行游戏的安装/渲染目录");
		}
		if (gameFamilyPids.Contains(draft.Pid))
		{
			return Classification.Protected("game-family", "属于当前游戏的启动器、助手或子进程链");
		}
		if (draft.Pid == request.ForegroundPid && request.ForegroundPid > 0)
		{
			return Classification.Skipped("foreground");
		}
		if (windowedPids != null && windowedPids.Contains(draft.Pid))
		{
			return Classification.Skipped("visible-window");
		}
		return Classification.Candidate(ClutterNames.Contains(draft.Name) ? "clutter" : "background");
	}

	private static GovernanceProcessEntry ToEntry(Draft draft)
	{
		Classification classification = draft.Classification;
		return new GovernanceProcessEntry
		{
			Pid = draft.Pid,
			Name = draft.Name,
			ExePath = draft.ExePath,
			SessionId = draft.SessionId,
			WorkingSetBytes = draft.WorkingSetBytes,
			PrivateBytes = draft.PrivateBytes,
			CpuPercent = draft.CpuPercent,
			StartTimeUtc = draft.StartTimeUtc,
			IsForeground = draft.IsForeground,
			IsGame = draft.IsGame,
			IsProtected = classification.IsProtected,
			IsSelf = (classification.ProtectedKind == "self"),
			IsAntiCheat = (classification.ProtectedKind == "anti-cheat"),
			HasVisibleWindow = draft.HasVisibleWindow,
			ProtectedKind = classification.ProtectedKind,
			ProtectedReason = classification.ProtectedReason,
			SkipReason = classification.SkipReason,
			Source = classification.Source,
			CandidateEligible = (classification.SkipReason == null && !classification.IsProtected)
		};
	}

	private static double? MeasureCpuPercent(Draft draft, Stopwatch stopwatch)
	{
		TimeSpan? cpuTime = draft.CpuTime;
		if (cpuTime.HasValue)
		{
			TimeSpan valueOrDefault = cpuTime.GetValueOrDefault();
			double num = stopwatch.Elapsed.TotalMilliseconds - draft.SampleMs;
			if (num < 20.0)
			{
				return null;
			}
			try
			{
				using System.Diagnostics.Process process = System.Diagnostics.Process.GetProcessById(draft.Pid);
				TimeSpan totalProcessorTime = process.TotalProcessorTime;
				if (totalProcessorTime < valueOrDefault)
				{
					return null;
				}
				double num2 = (totalProcessorTime - valueOrDefault).TotalMilliseconds / num / (double)Environment.ProcessorCount * 100.0;
				if (double.IsNaN(num2) || double.IsInfinity(num2) || num2 < 0.0)
				{
					return null;
				}
				return Math.Round(Math.Min(num2, 100.0), 1);
			}
			catch
			{
				return null;
			}
		}
		return null;
	}

	private static string[] NormalizeDirectories(IReadOnlyList<string>? directories)
	{
		if (directories == null || directories.Count == 0)
		{
			return Array.Empty<string>();
		}
		List<string> list = new List<string>(directories.Count);
		foreach (string directory in directories)
		{
			if (!string.IsNullOrWhiteSpace(directory))
			{
				string text = directory.Trim().TrimEnd('\\', '/');
				if (text.Length > 2)
				{
					list.Add(text);
				}
			}
		}
		return list.ToArray();
	}

	private static bool IsUnderAnyDirectory(string? path, string[] directories)
	{
		if (path == null || directories.Length == 0)
		{
			return false;
		}
		foreach (string directory in directories)
		{
			if (IsUnderDirectory(path, directory))
			{
				return true;
			}
		}
		return false;
	}

	private static bool IsUnderDirectory(string? path, string directory)
	{
		if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(directory))
		{
			return false;
		}
		string text = directory.TrimEnd('\\', '/');
		if (text.Length <= 2)
		{
			return false;
		}
		ReadOnlySpan<char> readOnlySpan = text;
		char reference = Path.DirectorySeparatorChar;
		if (!path.StartsWith(string.Concat(readOnlySpan, new ReadOnlySpan<char>(ref reference)), StringComparison.OrdinalIgnoreCase))
		{
			ReadOnlySpan<char> readOnlySpan2 = text;
			reference = Path.AltDirectorySeparatorChar;
			return path.StartsWith(string.Concat(readOnlySpan2, new ReadOnlySpan<char>(ref reference)), StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	private static bool ContainsAnyMarker(string path, string[] markers)
	{
		foreach (string value in markers)
		{
			if (path.Contains(value, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		return false;
	}

	private static int ReadCurrentSessionId()
	{
		try
		{
			using System.Diagnostics.Process process = System.Diagnostics.Process.GetCurrentProcess();
			return process.SessionId;
		}
		catch
		{
			return -1;
		}
	}

	private static HashSet<int> CollectGameFamilyPids(HashSet<int> roots)
	{
		HashSet<int> hashSet = new HashSet<int>();
		List<ProcessTreeRow> list = ReadProcessTree();
		if (list.Count == 0 || roots.Count == 0)
		{
			return hashSet;
		}
		Dictionary<int, ProcessTreeRow> dictionary = new Dictionary<int, ProcessTreeRow>();
		foreach (ProcessTreeRow item2 in list)
		{
			dictionary[item2.Pid] = item2;
		}
		Dictionary<int, List<int>> dictionary2 = new Dictionary<int, List<int>>();
		foreach (ProcessTreeRow item3 in list)
		{
			if (item3.ParentPid > 0 && item3.ParentPid != item3.Pid)
			{
				if (!dictionary2.TryGetValue(item3.ParentPid, out var value))
				{
					value = new List<int>();
					dictionary2[item3.ParentPid] = value;
				}
				value.Add(item3.Pid);
			}
		}
		Queue<int> queue = new Queue<int>();
		foreach (int root in roots)
		{
			List<int> list2 = new List<int>();
			int item = root;
			int num = root;
			for (int i = 0; i < 64; i++)
			{
				if (!dictionary.TryGetValue(num, out var value2))
				{
					break;
				}
				if (value2.ParentPid <= 0)
				{
					break;
				}
				if (value2.ParentPid == num)
				{
					break;
				}
				int parentPid = value2.ParentPid;
				if (!dictionary.TryGetValue(parentPid, out var value3))
				{
					break;
				}
				list2.Add(parentPid);
				if (IsGameFamilyRootStop(Path.GetFileNameWithoutExtension(value3.Name)))
				{
					break;
				}
				item = parentPid;
				num = parentPid;
			}
			queue.Enqueue(item);
			hashSet.UnionWith(list2);
		}
		HashSet<int> hashSet2 = new HashSet<int>();
		while (queue.Count > 0)
		{
			int num2 = queue.Dequeue();
			if (!hashSet2.Add(num2))
			{
				continue;
			}
			hashSet.Add(num2);
			if (!dictionary2.TryGetValue(num2, out var value4))
			{
				continue;
			}
			foreach (int item4 in value4)
			{
				queue.Enqueue(item4);
			}
		}
		return hashSet;
	}

	private static bool IsGameFamilyRootStop(string name)
	{
		if (!SystemCoreNames.Contains(name))
		{
			return string.Equals(name, "explorer", StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	public static int[] RenderChildren(int root)
	{
		if (root <= 4)
		{
			return Array.Empty<int>();
		}
		List<ProcessTreeRow> list = ReadProcessTree();
		HashSet<int> hashSet = new HashSet<int> { root };
		for (int i = 0; i < 4; i++)
		{
			if (hashSet.Count >= 64)
			{
				break;
			}
			int count = hashSet.Count;
			foreach (ProcessTreeRow item in list)
			{
				if (item.Pid > 4 && hashSet.Contains(item.ParentPid) && !IsGameFamilyRootStop(Path.GetFileNameWithoutExtension(item.Name)))
				{
					hashSet.Add(item.Pid);
				}
			}
			if (count == hashSet.Count)
			{
				break;
			}
		}
		return hashSet.Where((int p) => p != root).Take(64).ToArray();
	}

	private static List<ProcessTreeRow> ReadProcessTree()
	{
		List<ProcessTreeRow> list = new List<ProcessTreeRow>();
		nint num = 0;
		try
		{
			num = CreateToolhelp32Snapshot(2u, 0u);
			if (num == 0 || num == -1)
			{
				return list;
			}
			ProcessEntry32 processEntry = default(ProcessEntry32);
			processEntry.dwSize = (uint)Marshal.SizeOf<ProcessEntry32>();
			ProcessEntry32 lppe = processEntry;
			if (!Process32FirstW(num, ref lppe))
			{
				return list;
			}
			do
			{
				list.Add(new ProcessTreeRow(lppe.th32ProcessID, lppe.th32ParentProcessID, lppe.szExeFile ?? ""));
			}
			while (Process32NextW(num, ref lppe));
		}
		catch
		{
		}
		finally
		{
			if (num != 0 && num != -1)
			{
				try
				{
					CloseHandle(num);
				}
				catch
				{
				}
			}
		}
		return list;
	}

	private static string? QueryImagePath(int pid)
	{
		if (pid <= 0)
		{
			return null;
		}
		nint num = 0;
		try
		{
			num = OpenProcess(4096u, bInheritHandle: false, pid);
			if (num == 0)
			{
				return null;
			}
			char[] array = new char[1024];
			uint lpdwSize = (uint)array.Length;
			if (!QueryFullProcessImageNameW(num, 0u, ref array[0], ref lpdwSize) || lpdwSize == 0)
			{
				return null;
			}
			return new string(array, 0, (int)lpdwSize);
		}
		catch
		{
			return null;
		}
		finally
		{
			if (num != 0)
			{
				try
				{
					CloseHandle(num);
				}
				catch
				{
				}
			}
		}
	}

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern nint OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern nint CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool Process32FirstW(nint hSnapshot, ref ProcessEntry32 lppe);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool Process32NextW(nint hSnapshot, ref ProcessEntry32 lppe);

	[DllImport("kernel32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool CloseHandle(nint hObject);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool QueryFullProcessImageNameW(nint hProcess, uint dwFlags, ref char lpExeName, ref uint lpdwSize);
}
