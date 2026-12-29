using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using MaxTool.Core.Services;

namespace MaxTool.Core.Process;

public sealed class BackgroundEcoIsolator : IDisposable
{
	private struct ThrottlingState
	{
		public uint Version;

		public uint ControlMask;

		public uint StateMask;
	}

	private const uint DesiredSetInformation = 512u;

	private const uint DesiredQueryLimited = 4096u;

	private const uint DesiredSetLimited = 8192u;

	private const int InformationClassProcessThrottling = 4;

	private const uint ThrottlingLayoutVersion = 1u;

	private const uint ThrottleWhenEnabled = 1u;

	private const uint RunningExitCode = 259u;

	private static readonly HashSet<string> NeverThrottle = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"Idle", "System", "Registry", "smss", "csrss", "wininit", "services", "lsass", "svchost", "fontdrvhost",
		"dwm", "audiodg", "explorer", "sihost", "taskhostw", "ctfmon", "TextInputHost", "TabTip", "osk", "MaxTool.App",
		"HandheldOpti", "msedgewebview2", "amdpmfservice", "AmdPpkgSvc", "AMDRSServ", "AMDRSSrcExt", "RadeonSoftware", "GPDTool", "GPDKeyboard", "GPDKeyboardTools",
		"steam", "steamwebhelper", "GameOverlayUI", "PresentMon", "RTSS", "RTSSHooksLoader64", "CapFrameX", "Discord", "KOOK", "TeamSpeak3",
		"YY"
	};

	private static readonly HashSet<string> TrimCandidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"EpicGamesLauncher", "EpicWebHelper", "GalaxyClient", "GalaxyClient Helper", "EADesktop", "EABackgroundService", "upc", "UplayWebCore", "Battle.net", "XboxApp",
		"XboxPcApp", "XboxPcAppFT", "msedge", "chrome", "firefox", "brave", "opera", "vivaldi", "qqbrowser", "OneDrive",
		"Dropbox", "BaiduNetdisk", "quark", "Thunder", "Widgets", "WidgetService", "PhoneExperienceHost", "YourPhone", "CrossDeviceService", "SearchHost",
		"SearchApp", "LockApp", "Wallpaper32", "Wallpaper64", "ui32"
	};

	private readonly object _gate = new object();

	private readonly Dictionary<int, IsolatedProcessRecord> _applied = new Dictionary<int, IsolatedProcessRecord>();

	public int IsolatedCount
	{
		get
		{
			lock (_gate)
			{
				return _applied.Count;
			}
		}
	}

	public static bool ShouldIsolateProcess(int subjectPid, string? executableName, string? executablePath, int gameProcessId, string? installDirectory, string? renderDirectory)
	{
		if (IsReservedPid(subjectPid, gameProcessId))
		{
			return false;
		}
		if (string.IsNullOrWhiteSpace(executableName))
		{
			return false;
		}
		string text = StripExeSuffix(executableName);
		if (NeverThrottle.Contains(text) || GameProcessProtection.Matches(text, executablePath))
		{
			return false;
		}
		if (InsideGameTree(executablePath, installDirectory, renderDirectory))
		{
			return false;
		}
		return TrimCandidates.Contains(text);
	}

	private static bool IsReservedPid(int candidate, int gamePid)
	{
		if (candidate <= 4)
		{
			return true;
		}
		if (candidate == Environment.ProcessId)
		{
			return true;
		}
		if (gamePid > 4)
		{
			return candidate == gamePid;
		}
		return false;
	}

	private static string StripExeSuffix(string processName)
	{
		if (!processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
		{
			return processName;
		}
		return processName.Substring(0, processName.Length - 4);
	}

	private static bool InsideGameTree(string? exePath, string? installDir, string? renderDir)
	{
		if (!string.IsNullOrWhiteSpace(exePath))
		{
			if (!IsNestedUnder(exePath, installDir))
			{
				return IsNestedUnder(exePath, renderDir);
			}
			return true;
		}
		return false;
	}

	public int ApplyPass(IReadOnlyList<uint> backgroundCpuSetIds, int activeGamePid = 0, string? activeGameInstallDir = null, string? activeGameRenderDir = null)
	{
		lock (_gate)
		{
			PurgeInvalidLocked(activeGamePid, activeGameInstallDir, activeGameRenderDir);
			uint[] cpuSets = ((backgroundCpuSetIds != null && backgroundCpuSetIds.Count > 0) ? backgroundCpuSetIds.ToArray() : Array.Empty<uint>());
			System.Diagnostics.Process[]? array = TrySnapshot();
			if (array == null)
			{
				return _applied.Count;
			}
			System.Diagnostics.Process[] array2 = array;
			foreach (System.Diagnostics.Process process in array2)
			{
				using (process)
				{
					TrimOneLocked(process, cpuSets, activeGamePid, activeGameInstallDir, activeGameRenderDir);
				}
			}
			return _applied.Count;
		}
	}

	private static System.Diagnostics.Process[]? TrySnapshot()
	{
		try
		{
			return System.Diagnostics.Process.GetProcesses();
		}
		catch
		{
			return null;
		}
	}

	private void TrimOneLocked(System.Diagnostics.Process process, uint[] cpuSets, int activeGamePid, string? installDir, string? renderDir)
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
			return;
		}
		if (_applied.ContainsKey(id) || !ShouldIsolateProcess(id, processName, null, activeGamePid, null, null))
		{
			return;
		}
		nint num = OpenTarget(id);
		if (num == 0)
		{
			return;
		}
		try
		{
			string? executablePath = ReadImagePath(num);
			if (string.IsNullOrEmpty(executablePath) ||
				!string.Equals(StripExeSuffix(Path.GetFileName(executablePath)), StripExeSuffix(processName), StringComparison.OrdinalIgnoreCase) ||
				!ShouldIsolateProcess(id, processName, executablePath, activeGamePid, installDir, renderDir) ||
				!NativeGetProcessTimes(num, out long birth, out _, out _, out _) || birth <= 0) return;
			var receipt = new IsolatedProcessRecord { Pid = id, ProcessName = processName, CreationTime = birth };
			try
			{
				receipt.ApplyFields(cpuSets, () => ReadEco(num), (c, st) => WriteEco(num, c, st),
					() => ReadCpuSets(num), values => WriteCpuSets(num, values));
			}
			finally { if (receipt.HasOwnedFields) _applied[id] = receipt; }
		}
		finally
		{
			NativeCloseHandle(num);
		}
	}

	public int RestoreAll()
	{
		lock (_gate) return RestoreRecordedFields(_applied, RestoreOne);
	}

	private static int RestoreRecordedFields(Dictionary<int, IsolatedProcessRecord> records,
		Func<IsolatedProcessRecord, IsolatedProcessRecord.RestoreOutcome> restore)
	{
		int verified = 0;
		foreach (var item in records.Values.ToList())
		{
			var result = restore(item);
			if (result != IsolatedProcessRecord.RestoreOutcome.Pending) records.Remove(item.Pid);
			if (result == IsolatedProcessRecord.RestoreOutcome.Restored) verified++;
		}
		return verified;
	}

	public void Dispose()
	{
		RestoreAll();
	}

	private void PurgeInvalidLocked(int activeGamePid, string? installDir, string? renderDir)
	{
		foreach (var (pid, record) in _applied.ToList())
		{
			nint h = OpenTarget(pid);
			if (h == 0)
			{
				// OpenProcess: ERROR_INVALID_PARAMETER on a non-existent PID; access denied is not proof of exit.
				if (Marshal.GetLastWin32Error() == 87) _applied.Remove(pid);
				continue;
			}
			try
			{
				if (!NativeGetProcessTimes(h, out var birth, out _, out _, out _) || !NativeGetExitCode(h, out var code)) continue;
				if (birth != record.CreationTime || code != RunningExitCode) { _applied.Remove(pid); continue; }
				string? path = ReadImagePath(h);
				if (pid != activeGamePid && (path == null || ShouldIsolateProcess(pid, record.ProcessName, path, activeGamePid, installDir, renderDir))) continue;
				if (UndoOnHandle(h, birth, record) != IsolatedProcessRecord.RestoreOutcome.Pending) _applied.Remove(pid);
			}
			finally { NativeCloseHandle(h); }
		}
	}

	private static IsolatedProcessRecord.RestoreOutcome RestoreOne(IsolatedProcessRecord record)
	{
		nint h = OpenTarget(record.Pid);
		if (h == 0) return Marshal.GetLastWin32Error() == 87 ? IsolatedProcessRecord.RestoreOutcome.Released : IsolatedProcessRecord.RestoreOutcome.Pending;
		try
		{
			if (!NativeGetProcessTimes(h, out var birth, out _, out _, out _) || !NativeGetExitCode(h, out var code))
				return IsolatedProcessRecord.RestoreOutcome.Pending;
			if (code != RunningExitCode) return IsolatedProcessRecord.RestoreOutcome.Released;
			return UndoOnHandle(h, birth, record);
		}
		finally { NativeCloseHandle(h); }
	}

	private static IsolatedProcessRecord.RestoreOutcome UndoOnHandle(nint h, long birth, IsolatedProcessRecord record) =>
		record.RestoreFields(birth, () => ReadEco(h), (c, st) => WriteEco(h, c, st), () => ReadCpuSets(h), values => WriteCpuSets(h, values));

	private static bool WriteCpuSets(nint h, uint[] sets) => NativeSetCpuSets(h, sets.Length == 0 ? null : sets, (uint)sets.Length);
	private static uint[]? ReadCpuSets(nint h)
	{
		uint[]? buf = null;
		for (int i = 0; i < 3; ++i)
		{
			uint capacity = (uint)(buf?.Length ?? 0);
			if (NativeGetCpuSets(h, buf, capacity, out uint needed))
				return needed == 0 ? Array.Empty<uint>() : (buf != null && needed <= capacity ? buf[..(int)needed] : null);
			if (Marshal.GetLastWin32Error() != 122 || needed <= capacity || needed > 4096) break;
			buf = new uint[needed];
		}
		return null;
	}

	private static nint OpenTarget(int pid)
	{
		nint num = NativeOpenProcess(12288u, inheritHandle: false, pid);
		if (num == 0)
		{
			return NativeOpenProcess(4608u, inheritHandle: false, pid);
		}
		return num;
	}

	private static (uint Control, uint State)? ReadEco(nint process)
	{
		var state = new ThrottlingState { Version = ThrottlingLayoutVersion };
		return NativeGetProcessInformation(process, InformationClassProcessThrottling, ref state, (uint)Marshal.SizeOf<ThrottlingState>())
			? (state.ControlMask, state.StateMask) : null;
	}

	private static bool WriteEco(nint process, uint control, uint state)
	{
		var value = new ThrottlingState { Version = ThrottlingLayoutVersion, ControlMask = control, StateMask = state };
		return NativeSetProcessInformation(process, InformationClassProcessThrottling, ref value, (uint)Marshal.SizeOf<ThrottlingState>());
	}

	private static string? ReadImagePath(nint process)
	{
		Span<char> span = stackalloc char[1024];
		uint size = (uint)span.Length;
		if (!NativeQueryImageName(process, 0u, ref MemoryMarshal.GetReference(span), ref size) || size == 0)
		{
			return null;
		}
		return new string(span.Slice(0, (int)size));
	}

	private static bool IsNestedUnder(string filePath, string? directory)
	{
		if (string.IsNullOrWhiteSpace(filePath) || string.IsNullOrWhiteSpace(directory))
		{
			return false;
		}
		try
		{
			char[] trimChars = new char[2]
			{
				Path.DirectorySeparatorChar,
				Path.AltDirectorySeparatorChar
			};
			string text = Path.GetFullPath(filePath).TrimEnd(trimChars);
			string text2 = Path.GetFullPath(directory).TrimEnd(trimChars);
			int result;
			if (!text.Equals(text2, StringComparison.OrdinalIgnoreCase))
			{
				ReadOnlySpan<char> readOnlySpan = text2;
				char reference = Path.DirectorySeparatorChar;
				result = (text.StartsWith(string.Concat(readOnlySpan, new ReadOnlySpan<char>(ref reference)), StringComparison.OrdinalIgnoreCase) ? 1 : 0);
			}
			else
			{
				result = 1;
			}
			return (byte)result != 0;
		}
		catch
		{
			return false;
		}
	}

	[DllImport("kernel32.dll", EntryPoint = "OpenProcess", SetLastError = true)]
	private static extern nint NativeOpenProcess(uint desiredAccess, bool inheritHandle, int processId);

	[DllImport("kernel32.dll", EntryPoint = "CloseHandle", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool NativeCloseHandle(nint handle);

	[DllImport("kernel32.dll", EntryPoint = "GetExitCodeProcess", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool NativeGetExitCode(nint process, out uint exitCode);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool NativeQueryImageName(nint process, uint flags, ref char imagePath, ref uint size);

	[DllImport("kernel32.dll", EntryPoint = "GetProcessTimes", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool NativeGetProcessTimes(nint process, out long created, out long exited, out long kernel, out long user);

	[DllImport("kernel32.dll", EntryPoint = "GetProcessDefaultCpuSets", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool NativeGetCpuSets(nint process, [Out] uint[]? ids, uint count, out uint needed);

	[DllImport("kernel32.dll", EntryPoint = "GetProcessInformation", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool NativeGetProcessInformation(nint process, int informationClass, ref ThrottlingState info, uint size);

	[DllImport("kernel32.dll", EntryPoint = "SetProcessInformation", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool NativeSetProcessInformation(nint process, int informationClass, ref ThrottlingState information, uint informationSize);

	[DllImport("kernel32.dll", EntryPoint = "SetProcessDefaultCpuSets", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool NativeSetCpuSets(nint process, [In] uint[]? cpuSetIds, uint cpuSetIdCount);
}
