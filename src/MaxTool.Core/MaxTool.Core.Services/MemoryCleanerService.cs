using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace MaxTool.Core.Services;

public sealed class MemoryCleanerService
{
	public enum StepKind
	{
		CombinePages = 0,
		WorkingSets = 1,
		StandbyLists = 5,
		SelfCollect = 6
	}

	public enum StepState
	{
		Succeeded,
		Unsupported,
		PermissionDenied,
		Failed,
		Skipped
	}

	public sealed class StepResult
	{
		public StepKind Step { get; init; }

		public int NativeStatus { get; init; }

		public StepState State { get; init; }

		public long ElapsedMs { get; init; }
	}

	public sealed class MemorySnapshot
	{
		public ulong TotalBytes { get; init; }

		public ulong AvailableBytes { get; init; }

		public ulong StandbyBytes { get; init; }

		public ulong CommittedBytes { get; init; }

		public ulong CommitLimitBytes { get; init; }
	}

	public sealed class CleanReport
	{
		public bool Ok { get; init; }

		public bool Busy { get; init; }

		public bool GameProtected { get; init; }

		public string? ProtectedReason { get; init; }

		public bool StandbyOnly { get; init; }

		public string Message { get; init; } = "";


		public long ElapsedMs { get; init; }

		public MemorySnapshot? Before { get; init; }

		public MemorySnapshot? After { get; init; }

		public List<StepResult> Steps { get; init; } = new List<StepResult>();


		public long FreedBytes { get; init; }

		public long StandbyFreedBytes { get; init; }

		public ulong StandbyBeforePurge { get; init; }

		public ulong StandbyAfterPurge { get; init; }

		public long CooldownRemainingMs { get; init; }

		public bool Elevated { get; init; } = true;

	}

	private sealed class CleanReportBuilder
	{
	}

	private struct MemoryStatusEx
	{
		public uint Length;

		public uint MemoryLoad;

		public ulong TotalPhys;

		public ulong AvailPhys;

		public ulong TotalPageFile;

		public ulong AvailPageFile;

		public ulong TotalVirtual;

		public ulong AvailVirtual;

		public ulong AvailExtendedVirtual;
	}

	private struct CombineInformation
	{
		public nint LockHandle;

		public nuint PagesProcessed;
	}

	private struct StandbyListInformation
	{
		public StandbyListInformation() { }

		public nuint ZeroPageCount = default;

		public nuint FreePageCount = default;

		public nuint ModifiedPageCount = default;

		public nuint ModifiedNoWritePageCount = default;

		public nuint BadPageCount = default;

		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
		public nuint[] PageCountByPriority = new nuint[8];
	}

	private struct Win32Rect
	{
		public int Left;

		public int Top;

		public int Right;

		public int Bottom;
	}

	private struct MonitorInfo
	{
		public int Size;

		public Win32Rect Monitor;

		public Win32Rect Work;

		public uint Flags;
	}

	private static class Native
	{
		internal delegate bool WindowVisitor(nint window, nint state);

		[DllImport("user32.dll")]
		internal static extern bool EnumWindows(WindowVisitor visitor, nint state);

		[DllImport("user32.dll")]
		internal static extern bool IsWindowVisible(nint window);

		[DllImport("user32.dll")]
		internal static extern bool IsIconic(nint window);

		[DllImport("psapi.dll")]
		internal static extern bool EmptyWorkingSet(SafeProcessHandle handle);

		[DllImport("kernel32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		internal static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

		[DllImport("ntdll.dll", ExactSpelling = true)]
		internal static extern int RtlAcquirePrivilege(ref uint privilege, uint count, uint flags, out nint state);

		[DllImport("ntdll.dll", ExactSpelling = true)]
		internal static extern void RtlReleasePrivilege(nint state);

		[DllImport("ntdll.dll", EntryPoint = "NtSetSystemInformation", ExactSpelling = true)]
		internal static extern int NtSetMemoryCommand(int informationClass, ref int command, int size);

		[DllImport("ntdll.dll", EntryPoint = "NtSetSystemInformation", ExactSpelling = true)]
		internal static extern int NtSetCombineInformation(int informationClass, ref CombineInformation information, int size);

		[DllImport("ntdll.dll", ExactSpelling = true)]
		internal static extern int NtQuerySystemInformation(int informationClass, out StandbyListInformation information, int size, out int returnedBytes);

		[DllImport("user32.dll", ExactSpelling = true)]
		internal static extern nint GetForegroundWindow();

		[DllImport("user32.dll", ExactSpelling = true)]
		internal static extern uint GetWindowThreadProcessId(nint hWnd, out uint processId);

		[DllImport("user32.dll", ExactSpelling = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		internal static extern bool GetWindowRect(nint hWnd, out Win32Rect rect);

		[DllImport("user32.dll", ExactSpelling = true)]
		internal static extern nint MonitorFromWindow(nint hWnd, uint flags);

		[DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", ExactSpelling = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		internal static extern bool GetMonitorInfo(nint hMonitor, ref MonitorInfo info);
	}

	private const int StatusUnsuccessful = -1073741823;

	private const int StatusPrivilegeNotHeld = -1073741727;

	private const uint PrivilegeSeProfileSingleProcess = 13u;

	private const int SystemMemoryListInformation = 80;

	private const int SystemCombinePhysicalMemoryInformation = 130;

	private const int MemoryPurgeStandbyList = 4;

	private static readonly object Gate = new object();

	private static readonly object StandbyCounterLock = new object();

	private static PerformanceCounter?[]? _standbyCounters;

	private static bool _standbyCountersUnavailable;

	private static int _running;

	private static long? _lastCompletedTimestamp;

	private const int CooldownMs = 30000;

	private static readonly string[] ExcludedProcesses = new string[]
	{
		"chrome", "msedge", "firefox", "iexplore", "opera", "brave", "vivaldi", "vlc", "potplayermini64", "potplayermini",
		"wmplayer", "mpc-hc64", "mpc-be64", "powerpnt", "acrord32", "acrobat", "explorer", "code", "devenv", "notepad",
		"applicationframehost", "shellexperiencehost", "maxtool",
		"antigravity", "workbuddy", "qq", "wechat", "weixin", "dingtalk", "feishu", "lark", "discord", "telegram",
		"windowsterminal", "wt", "powershell", "pwsh", "cmd", "conhost",
		"steam", "steamwebhelper", "epicgameslauncher", "wegame", "battlenet", "ubisoftconnect", "eaapp",
		"obsidian", "notion", "wps", "et", "wpp", "winword", "excel", "mspaint", "photos", "snippingtool",
		"bilibili", "cloudmusic", "qqmusic", "spotify", "obs64", "obs32", "clash-verge", "v2rayn",
		"cursor", "windsurf", "rider64", "idea64", "pycharm64", "trae", "mstsc", "parsec", "sunshine", "moonlight",
		"taskmgr", "mmc", "msiexec", "searchhost", "startmenuexperiencehost", "lockapp", "textinputhost",
		"wallpaper32", "wallpaper64", "ui32", "losslessscaling", "lively"
	};

	private readonly Func<string?> _gamePresentReason;

	public static bool IsExcludedNonGameProcess(string? processName)
	{
		if (string.IsNullOrWhiteSpace(processName))
		{
			return true;
		}
		return ExcludedProcesses.Contains<string>(processName.Trim(), StringComparer.OrdinalIgnoreCase);
	}

	public static int CleanCooldownMsForUi => 30000;

	public bool IsRunning => Volatile.Read(ref _running) != 0;

	public bool IsElevated { get; } = CheckElevated();


	public long CooldownRemainingMs
	{
		get
		{
			lock (Gate)
			{
				return CalculateCooldownRemainingMs(_lastCompletedTimestamp, TimeProvider.System);
			}
		}
	}

	public MemoryCleanerService(Func<bool>? gamePresent = null)
	{
		Func<bool> check = gamePresent ?? ((Func<bool>)(() => false));
		_gamePresentReason = () => check() ? "游戏进程" : null;
	}

	public MemoryCleanerService(Func<string?> gamePresentReason)
	{
		_gamePresentReason = gamePresentReason ?? ((Func<string?>)(() => null));
	}

	internal static long CalculateCooldownRemainingMs(long? lastCompletion, TimeProvider clock)
	{
		if (!lastCompletion.HasValue)
		{
			return 0L;
		}
		double num = Math.Max(0.0, clock.GetElapsedTime(lastCompletion.Value).TotalMilliseconds);
		return Math.Max(0L, 30000 - (long)num);
	}

	private static bool CheckElevated()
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

	public CleanReport Run(Action<int, int, StepKind>? progress = null)
	{
		return RunCore(standbyOnly: false, progress);
	}

	public CleanReport RunStandby(Action<int, int, StepKind>? progress = null)
	{
		return RunCore(standbyOnly: true, progress);
	}

	private CleanReport RunCore(bool standbyOnly, Action<int, int, StepKind>? progress)
	{
		if (!IsElevated)
		{
			return new CleanReport
			{
				Ok = false,
				Elevated = false,
				Message = "需要以管理员身份运行才能清理系统内存"
			};
		}
		lock (Gate)
		{
			long num = CalculateCooldownRemainingMs(_lastCompletedTimestamp, TimeProvider.System);
			if (num > 0)
			{
				return new CleanReport
				{
					Ok = false,
					CooldownRemainingMs = num,
					Message = $"冷却中：{Math.Ceiling((double)num / 1000.0)} 秒后可再次清理"
				};
			}
			if (_running != 0)
			{
				return new CleanReport
				{
					Ok = false,
					Busy = true,
					Message = "清理正在进行中"
				};
			}
			Volatile.Write(ref _running, 1);
		}
		Stopwatch stopwatch = Stopwatch.StartNew();
		List<StepResult> list = new List<StepResult>();
		bool flag = false;
		string? protectedReason = null;
		ulong num2 = 0uL;
		ulong num3 = 0uL;
		try
		{
			(StepKind, int)[] array = (standbyOnly ? new(StepKind, int)[1] { (StepKind.StandbyLists, 4) } : new(StepKind, int)[3]
			{
				(StepKind.CombinePages, -1),
				(StepKind.WorkingSets, -1),
				(StepKind.StandbyLists, 4)
			});
			MemorySnapshot? memorySnapshot = SampleSnapshot();
			int num4 = 0;
			(StepKind, int)[] array2 = array;
			for (int i = 0; i < array2.Length; i++)
			{
				(StepKind, int) tuple = array2[i];
				string? reasonNow = GetGamePresentReason();
				if (!string.IsNullOrEmpty(reasonNow))
				{
					flag = true;
					protectedReason = reasonNow;
					break;
				}
				progress?.Invoke(num4, array.Length, tuple.Item1);
				if (tuple.Item1 == StepKind.StandbyLists)
				{
					num2 = SampleSnapshot()?.StandbyBytes ?? 0;
				}
				Stopwatch stopwatch2 = Stopwatch.StartNew();
				if (tuple.Item1 == StepKind.WorkingSets)
				{
					TrimInactiveBrowsers(list);
					num4++;
					continue;
				}
				int num5 = Execute(tuple.Item1, tuple.Item2);
				list.Add(new StepResult
				{
					Step = tuple.Item1,
					NativeStatus = num5,
					State = Classify(num5),
					ElapsedMs = stopwatch2.ElapsedMilliseconds
				});
				num4++;
				if (tuple.Item1 == StepKind.StandbyLists)
				{
					Thread.Sleep(120);
					num3 = SampleSnapshot()?.StandbyBytes ?? num2;
				}
			}
			if (!standbyOnly)
			{
				progress?.Invoke(num4, array.Length, StepKind.SelfCollect);
				GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false);
				list.Add(new StepResult
				{
					Step = StepKind.SelfCollect,
					NativeStatus = 0,
					State = StepState.Skipped,
					ElapsedMs = 0L
				});
			}
			MemorySnapshot? after = WaitForSettled(memorySnapshot);
			lock (Gate)
			{
				_lastCompletedTimestamp = TimeProvider.System.GetTimestamp();
			}
			return new CleanReport
			{
				Ok = true,
				GameProtected = flag,
				ProtectedReason = protectedReason,
				StandbyOnly = standbyOnly,
				Before = memorySnapshot,
				After = after,
				Steps = list,
				FreedBytes = ComputeFreed(memorySnapshot, after),
				StandbyFreedBytes = (long)((num2 > num3) ? (num2 - num3) : 0),
				StandbyBeforePurge = num2,
				StandbyAfterPurge = num3,
				ElapsedMs = stopwatch.ElapsedMilliseconds,
				Message = (flag ? (standbyOnly ? $"检测到运行中游戏（{protectedReason}），已跳过待机清理" : $"检测到运行中游戏（{protectedReason}），已跳过全局清理") : (standbyOnly ? "待机缓存清理完成" : "清理完成"))
			};
		}
		catch (Exception ex)
		{
			return new CleanReport
			{
				Ok = false,
				Steps = list,
				ElapsedMs = stopwatch.ElapsedMilliseconds,
				Message = "清理失败：" + ex.Message
			};
		}
		finally
		{
			stopwatch.Stop();
			lock (Gate)
			{
				Volatile.Write(ref _running, 0);
			}
		}
	}

	private MemorySnapshot? WaitForSettled(MemorySnapshot? fallback, int timeoutMs = 2400)
	{
		long num = Environment.TickCount64 + timeoutMs;
		MemorySnapshot? memorySnapshot = SampleSnapshot() ?? fallback;
		int num2 = 0;
		while (Environment.TickCount64 < num && num2 < 3)
		{
			Thread.Sleep(120);
			MemorySnapshot? memorySnapshot2 = SampleSnapshot();
			if (memorySnapshot2 == null)
			{
				break;
			}
			num2 = ((memorySnapshot != null && Math.Abs((long)(memorySnapshot2.AvailableBytes - memorySnapshot.AvailableBytes)) < 33554432) ? (num2 + 1) : 0);
			memorySnapshot = memorySnapshot2;
		}
		return memorySnapshot ?? fallback;
	}

	public static bool IsForegroundFullscreenGame()
	{
		return IsForegroundFullscreenGame(out _);
	}

	public static bool IsForegroundFullscreenGame(out string? matchedProcess)
	{
		matchedProcess = null;
		try
		{
			nint foregroundWindow = Native.GetForegroundWindow();
			if (foregroundWindow == IntPtr.Zero)
			{
				return false;
			}
			Native.GetWindowThreadProcessId(foregroundWindow, out var processId);
			if (processId == 0 || processId == (uint)Environment.ProcessId)
			{
				return false;
			}
			string processName;
			try
			{
				using System.Diagnostics.Process process = System.Diagnostics.Process.GetProcessById((int)processId);
				processName = process.ProcessName;
			}
			catch
			{
				return false;
			}
			if (IsExcludedNonGameProcess(processName))
			{
				return false;
			}
			if (!Native.GetWindowRect(foregroundWindow, out var rect))
			{
				return false;
			}
			nint num = Native.MonitorFromWindow(foregroundWindow, 2u);
			if (num == IntPtr.Zero)
			{
				return false;
			}
			MonitorInfo monitorInfo = default(MonitorInfo);
			monitorInfo.Size = Marshal.SizeOf<MonitorInfo>();
			MonitorInfo info = monitorInfo;
			if (!Native.GetMonitorInfo(num, ref info))
			{
				return false;
			}
			int num2 = rect.Right - rect.Left;
			int num3 = rect.Bottom - rect.Top;
			int num4 = info.Monitor.Right - info.Monitor.Left;
			int num5 = info.Monitor.Bottom - info.Monitor.Top;
			if (num2 >= num4 - 2 && num3 >= num5 - 2)
			{
				matchedProcess = processName;
				return true;
			}
			return false;
		}
		catch
		{
			return false;
		}
	}

	private string? GetGamePresentReason()
	{
		try
		{
			return _gamePresentReason();
		}
		catch
		{
			return "游戏进程";
		}
	}

	private bool IsGamePresent()
	{
		return !string.IsNullOrEmpty(GetGamePresentReason());
	}

	private void TrimInactiveBrowsers(List<StepResult> steps)
	{
		HashSet<uint> candidates = new HashSet<uint>();
		HashSet<uint> visible = new HashSet<uint>();
		if (!Native.EnumWindows(delegate(nint hwnd, nint _)
		{
			if (Native.IsWindowVisible(hwnd))
			{
				Native.GetWindowThreadProcessId(hwnd, out var processId2);
				(Native.IsIconic(hwnd) ? candidates : visible).Add(processId2);
			}
			return true;
		}, IntPtr.Zero))
		{
			return;
		}
		candidates.ExceptWith(visible);
		using System.Diagnostics.Process process2 = System.Diagnostics.Process.GetCurrentProcess();
		int num = 0;
		int num2 = 0;
		foreach (uint item in candidates)
		{
			try
			{
				using System.Diagnostics.Process process = System.Diagnostics.Process.GetProcessById((int)item);
				bool flag = process.SessionId != process2.SessionId;
				if (!flag)
				{
					bool flag2;
					switch (process.ProcessName.ToLowerInvariant())
					{
					case "chrome":
					case "msedge":
					case "firefox":
						flag2 = true;
						break;
					default:
						flag2 = false;
						break;
					}
					flag = !flag2;
				}
				if (flag || process.WorkingSet64 < 134217728)
				{
					continue;
				}
				nint mainWindowHandle = process.MainWindowHandle;
				if (mainWindowHandle == 0 || !Native.IsIconic(mainWindowHandle) || IsGamePresent())
				{
					continue;
				}
				Native.GetWindowThreadProcessId(mainWindowHandle, out var processId);
				if (processId == item && !process.HasExited && Native.IsIconic(mainWindowHandle))
				{
					num++;
					if (Native.EmptyWorkingSet(process.SafeHandle))
					{
						num2++;
					}
				}
			}
			catch (Exception ex) when (((ex is InvalidOperationException || ex is ArgumentException || ex is Win32Exception) ? 1 : 0) != 0)
			{
			}
		}
		if (num > 0)
		{
			steps.Add(new StepResult
			{
				Step = StepKind.WorkingSets,
				State = ((num2 != num) ? StepState.Failed : StepState.Succeeded),
				NativeStatus = ((num2 != num) ? (-1073741823) : 0)
			});
		}
	}

	private static int Execute(StepKind kind, int command)
	{
		uint privilege = 13u;
		nint state;
		int num = Native.RtlAcquirePrivilege(ref privilege, 1u, 0u, out state);
		if (num < 0 || state == IntPtr.Zero)
		{
			if (state != IntPtr.Zero)
			{
				Native.RtlReleasePrivilege(state);
			}
			if (num < 0)
			{
				return num;
			}
			return -1073741727;
		}
		try
		{
			if (kind == StepKind.CombinePages)
			{
				CombineInformation information = default(CombineInformation);
				return Native.NtSetCombineInformation(130, ref information, Marshal.SizeOf<CombineInformation>());
			}
			int command2 = command;
			return Native.NtSetMemoryCommand(80, ref command2, 4);
		}
		catch
		{
			return -1073741823;
		}
		finally
		{
			Native.RtlReleasePrivilege(state);
		}
	}

	private static StepState Classify(int status)
	{
		if (status >= 0)
		{
			return StepState.Succeeded;
		}
		switch (status)
		{
		case -1073741822:
		case -1073741821:
		case -1073741820:
		case -1073741637:
			return StepState.Unsupported;
		case -2147024891:
		case -2147023582:
		case -1073741790:
		case -1073741727:
			return StepState.PermissionDenied;
		default:
			return StepState.Failed;
		}
	}

	public MemorySnapshot? SampleSnapshot()
	{
		try
		{
			MemoryStatusEx memoryStatusEx = default(MemoryStatusEx);
			memoryStatusEx.Length = (uint)Marshal.SizeOf<MemoryStatusEx>();
			MemoryStatusEx buffer = memoryStatusEx;
			if (!Native.GlobalMemoryStatusEx(ref buffer))
			{
				return null;
			}
			ulong standbyBytes = QueryStandbyBytes();
			return new MemorySnapshot
			{
				TotalBytes = buffer.TotalPhys,
				AvailableBytes = buffer.AvailPhys,
				StandbyBytes = standbyBytes,
				CommittedBytes = buffer.TotalPageFile - buffer.AvailPageFile,
				CommitLimitBytes = buffer.TotalPageFile
			};
		}
		catch
		{
			return null;
		}
	}

	private static ulong QueryStandbyBytes()
	{
		try
		{
			PerformanceCounter?[]? array = EnsureStandbyCounters();
			if (array == null)
			{
				return 0uL;
			}
			ulong num = 0uL;
			PerformanceCounter?[] array2 = array;
			foreach (PerformanceCounter? performanceCounter in array2)
			{
				if (performanceCounter != null)
				{
					float num2 = performanceCounter.NextValue();
					if (num2 > 0f)
					{
						num += (ulong)num2;
					}
				}
			}
			return num;
		}
		catch
		{
			return 0uL;
		}
	}

	private static PerformanceCounter?[]? EnsureStandbyCounters()
	{
		lock (StandbyCounterLock)
		{
			if (_standbyCountersUnavailable)
			{
				return null;
			}
			if (_standbyCounters != null)
			{
				return _standbyCounters;
			}
			try
			{
				PerformanceCounter[] array = new PerformanceCounter[3]
				{
					new PerformanceCounter("Memory", "Standby Cache Normal Priority Bytes", readOnly: true),
					new PerformanceCounter("Memory", "Standby Cache Reserve Bytes", readOnly: true),
					new PerformanceCounter("Memory", "Standby Cache Core Bytes", readOnly: true)
				};
				PerformanceCounter[] array2 = array;
				for (int i = 0; i < array2.Length; i++)
				{
					array2[i].NextValue();
				}
				_standbyCounters = array;
				return array;
			}
			catch
			{
				_standbyCountersUnavailable = true;
				return null;
			}
		}
	}

	private static long ComputeFreed(MemorySnapshot? before, MemorySnapshot? after)
	{
		if (before == null || after == null)
		{
			return 0L;
		}
		long num = (long)(after.AvailableBytes - before.AvailableBytes);
		if (num <= 0)
		{
			return 0L;
		}
		return num;
	}

	private static long ComputeStandbyFreed(MemorySnapshot? before, MemorySnapshot? after)
	{
		if (before == null || after == null)
		{
			return 0L;
		}
		long num = (long)(before.StandbyBytes - after.StandbyBytes);
		if (num <= 0)
		{
			return 0L;
		}
		return num;
	}
}
