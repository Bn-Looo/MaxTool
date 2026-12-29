#define TRACE
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MaxTool.Core.Discovery;
using MaxTool.Core.Injection;
using MaxTool.Core.Models;
using MaxTool.Core.Scheduling;

namespace MaxTool.Core.Process;

public sealed class RunningGameTracker
{
	private readonly record struct InstanceObservation(GameActivityState State, long Birth = 0L, string? Image = null);

	private readonly object _activityGate = new object();

	private readonly GameActivitySession _activity = new GameActivitySession();

	private static readonly string[] NonGameNames = new string[]
	{
		"MaxTool.App", "MaxTool", "HandheldCtrl", "HandheldOpti", "msedgewebview2", "GPDTool", "GPDKeyboard", "GPDKeyboardTools", "explorer", "ShellExperienceHost",
		"SearchHost", "StartMenuExperienceHost", "TextInputHost", "ApplicationFrameHost", "SystemSettings", "dwm", "csrss", "LockApp", "Taskmgr", "steam",
		"steamwebhelper", "GameOverlayUI", "EpicGamesLauncher", "EpicWebHelper", "GalaxyClient", "XboxApp", "GamingServices", "Playnite.FullscreenApp", "Playnite.DesktopApp", "msedge",
		"chrome", "firefox", "Code", "devenv", "Antigravity", "powershell", "pwsh", "cmd", "WindowsTerminal", "conhost",
		"python", "pythonw", "ffmpeg", "ffprobe", "QQ", "WeChat", "Weixin", "TIM", "Discord", "DingTalk", "Feishu",
		"MiSmartShareHost", "XiaomiPcManager", "aida64", "HWiNFO64", "CPUZ", "GPU-Z", "CPU-Z", "GPUZ", "RTSS"
	};

	private static readonly HashSet<string> NonGameProcesses = new HashSet<string>(NonGameNames, StringComparer.OrdinalIgnoreCase);

	private static readonly string[] ForeignPathMarkers = new string[3] { "\\windowsapps\\microsoft.", "\\appdata\\local\\programs\\", "\\microsoft\\edge\\" };

	private const int BackgroundSweepSeconds = 12;

	private const int ProcessQueryLimit = 4096;

	private const uint StillActiveCode = 259u;

	private readonly Func<ForegroundProcessSnapshot?> _probeForeground;

	private readonly GameLibraryService _library;

	private readonly InjectionEngine _injector;

	private GameEntry? _current;

	private int _currentPid;

	private long _startedAt;

	private DateTime _nextSweepUtc = DateTime.MinValue;

	public GameActivitySnapshot Activity => _activity.Current;

	public GameEntry? LastActiveGame => _current;

	public bool IsActivityCurrent(GameActivitySnapshot expected)
	{
		lock (_activityGate)
		{
			GameActivitySnapshot activity = Activity;
			if (expected.State != GameActivityState.Verified || activity.Generation != expected.Generation || expected.ProcessId <= 4 || expected.ProcessId != activity.ProcessId)
			{
				return false;
			}
			InstanceObservation instanceObservation = ProbeActivityProcess(expected.ProcessId);
			return instanceObservation.State == GameActivityState.Verified && GameActivitySession.Matches(activity, expected, instanceObservation.Birth, instanceObservation.Image);
		}
	}

	public void InvalidateActivity()
	{
		lock (_activityGate)
		{
			_activity.Observe(GameActivityState.Unknown, null, 0, 0L);
		}
	}

	private GameEntry? PublishRunningActivity(GameEntry? game, ForegroundProcessSnapshot? front, IReadOnlyList<GameEntry> games)
	{
		bool flag = (object?)front == null || IsNoiseProcess(front);
		if (game != null && game.IsCurrentlyRunning)
		{
			int? runningPid = game.RunningPid;
			if (runningPid.HasValue)
			{
				int valueOrDefault = runningPid.GetValueOrDefault();
				if (valueOrDefault > 4 && game.Platform != GamePlatform.RunningProcess && !string.IsNullOrWhiteSpace(game.Id))
				{
					InstanceObservation instanceObservation = ProbeActivityProcess(valueOrDefault);
					GameEntry? gameEntry = FindUniqueRegisteredExecutable(instanceObservation.Image, games);
					if (instanceObservation.State != GameActivityState.Verified || gameEntry == null || !string.Equals(game.Id, gameEntry.Id, StringComparison.OrdinalIgnoreCase) || (!flag && (front == null || front.ProcessId != valueOrDefault || !CpuNative.SamePath(front.ExecutablePath, instanceObservation.Image))))
					{
						_activity.Observe(GameActivityState.Unknown, null, 0, 0L);
						return game;
					}
					_activity.Observe(GameActivityState.Verified, game.Id, valueOrDefault, instanceObservation.Birth, instanceObservation.Image, (object?)front != null && !flag && front.ProcessId == valueOrDefault);
					return game;
				}
			}
		}
		GameActivitySnapshot activity = Activity;
		GameActivityState gameActivityState = ((activity.State == GameActivityState.Verified) ? ProbeActivityProcess(activity.ProcessId).State : GameActivityState.Idle);
		_activity.Observe((!(game == null && flag) || gameActivityState != 0) ? GameActivityState.Unknown : GameActivityState.Idle, null, 0, 0L);
		return game;
	}

	private static GameEntry? FindUniqueRegisteredExecutable(string? image, IReadOnlyList<GameEntry> games)
	{
		string? image2 = image;
		if (string.IsNullOrWhiteSpace(image2) || !Path.IsPathFullyQualified(image2))
		{
			return null;
		}
		GameEntry[] array = games.Where(delegate(GameEntry g)
		{
			if (g.Platform != GamePlatform.RunningProcess)
			{
				string? mainExecutablePath = g.MainExecutablePath;
				if (mainExecutablePath != null && mainExecutablePath.Length > 0 && Path.IsPathFullyQualified(mainExecutablePath))
				{
					return CpuNative.SamePath(mainExecutablePath, image2);
				}
			}
			return false;
		}).Take(2).ToArray();
		if (array.Length != 1)
		{
			return null;
		}
		GameEntry chosen = array[0];
		if (games.Count((GameEntry g) => string.Equals(g.Id, chosen.Id, StringComparison.OrdinalIgnoreCase)) != 1)
		{
			return null;
		}
		return chosen;
	}

	public static bool ConfirmedInstanceEnded(int pid, long birth)
	{
		var observation = ProbeActivityProcess(pid);
		return observation.State == GameActivityState.Idle ||
			(observation.State == GameActivityState.Verified && birth > 0 && observation.Birth != birth);
	}

	private static InstanceObservation ProbeActivityProcess(int pid)
	{
		if (pid <= 4)
		{
			return new InstanceObservation(GameActivityState.Idle, 0L);
		}
		nint num = OpenKernelProcess(1052672u, inherit: false, pid);
		if (num == 0)
		{
			return new InstanceObservation((Marshal.GetLastWin32Error() != 87) ? GameActivityState.Unknown : GameActivityState.Idle, 0L);
		}
		try
		{
			switch (WaitForActivityProcess(num, 0u))
			{
			case 0u:
				return new InstanceObservation(GameActivityState.Idle, 0L);
			case 258u:
			{
				if (ReadActivityTimes(num, out var created, out var _, out var _, out var _) && created > 0)
				{
					Span<char> span = stackalloc char[1024];
					uint size = (uint)span.Length;
					if (!ReadImageName(num, 0u, ref MemoryMarshal.GetReference(span), ref size) || size == 0 || WaitForActivityProcess(num, 0u) != 258)
					{
						return new InstanceObservation(GameActivityState.Unknown, 0L);
					}
					string path = new string(span.Slice(0, (int)size));
					if (!Path.IsPathFullyQualified(path))
					{
						return new InstanceObservation(GameActivityState.Unknown, 0L);
					}
					return new InstanceObservation(GameActivityState.Verified, DateTime.FromFileTimeUtc(created).Ticks, Path.GetFullPath(path));
				}
				break;
			}
			}
			return new InstanceObservation(GameActivityState.Unknown, 0L);
		}
		catch
		{
			return new InstanceObservation(GameActivityState.Unknown, 0L);
		}
		finally
		{
			SealHandle(num);
		}
	}

	[DllImport("kernel32.dll", EntryPoint = "WaitForSingleObject", SetLastError = true)]
	private static extern uint WaitForActivityProcess(nint handle, uint delayMs);

	[DllImport("kernel32.dll", EntryPoint = "GetProcessTimes", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool ReadActivityTimes(nint handle, out long created, out long exited, out long kernel, out long user);

	private void TrackInstance(int pid)
	{
		_currentPid = pid;
		_startedAt = 0L;
		if (pid <= 4)
		{
			return;
		}
		try
		{
			using System.Diagnostics.Process process = System.Diagnostics.Process.GetProcessById(pid);
			_startedAt = process.StartTime.ToUniversalTime().Ticks;
		}
		catch (Exception value)
		{
			Trace.WriteLine(value);
		}
	}

	public RunningGameTracker(Func<ForegroundProcessSnapshot?> foregroundProbe, GameLibraryService libraryService, InjectionEngine injectionEngine)
	{
		_probeForeground = foregroundProbe;
		_library = libraryService;
		_injector = injectionEngine;
	}

	public GameEntry? Poll(IReadOnlyList<GameEntry> libraryGames, bool allowBackgroundScan = false)
	{
		lock (_activityGate)
		{
			ForegroundProcessSnapshot? front = _probeForeground();
			return PublishRunningActivity(PollCore(libraryGames, allowBackgroundScan, front), front, libraryGames);
		}
	}

	private GameEntry? PollCore(IReadOnlyList<GameEntry> libraryGames, bool allowBackgroundScan, ForegroundProcessSnapshot? front)
	{
		if ((object?)front != null && !IsNoiseProcess(front))
		{
			GameEntry? gameEntry = ResolveSnapshot(front, libraryGames);
			if (gameEntry != null)
			{
				return gameEntry;
			}
		}
		if (_current != null)
		{
			bool flag = ProcessExists(_currentPid);
			_current.IsCurrentlyRunning = flag;
			_current.RunningPid = (flag ? new int?(_currentPid) : null);
			if (flag)
			{
				return _current;
			}
			_current = null;
			_currentPid = 0;
		}
		if (!allowBackgroundScan || libraryGames.Count == 0)
		{
			return _current;
		}
		DateTime utcNow = DateTime.UtcNow;
		if (utcNow < _nextSweepUtc)
		{
			return _current;
		}
		_nextSweepUtc = utcNow + TimeSpan.FromSeconds(12.0);
		int matchedPid;
		GameEntry? gameEntry2 = FindRunningGame(libraryGames, out matchedPid);
		if (gameEntry2 != null && matchedPid > 4)
		{
			Activate(gameEntry2, matchedPid, refresh: true);
			return _current;
		}
		return _current;
	}

	private GameEntry? ResolveSnapshot(ForegroundProcessSnapshot snapshot, IReadOnlyList<GameEntry> libraryGames)
	{
		GameEntry? current = _current;
		if (current != null && current.IsCurrentlyRunning && snapshot.ProcessId > 4 && snapshot.ProcessId == _currentPid && CpuNative.SamePath(current.MainExecutablePath, snapshot.ExecutablePath))
		{
			return _current;
		}
		GameEntry? gameEntry = FindByPath(snapshot.ExecutablePath, libraryGames);
		if (gameEntry != null)
		{
			Activate(gameEntry, snapshot.ProcessId, refresh: true);
			return _current;
		}
		if (IsSystemDirectoryPath(snapshot.ExecutablePath))
		{
			return null;
		}
		string? directoryName = Path.GetDirectoryName(snapshot.ExecutablePath);
		if (string.IsNullOrEmpty(directoryName)) return null;
		string text = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(snapshot.ExecutablePath.ToLowerInvariant())), 0, 5);
		GameEntry gameEntry2 = new GameEntry
		{
			Id = "running:" + text,
			Title = Path.GetFileNameWithoutExtension(snapshot.ExecutablePath),
			Platform = GamePlatform.RunningProcess,
			InstallDirectory = directoryName,
			TargetRenderDirectory = directoryName,
			MainExecutablePath = snapshot.ExecutablePath,
			IsCurrentlyRunning = true,
			RunningPid = snapshot.ProcessId
		};
		_library.EnrichGame(gameEntry2);
		ClearPriorSelection(gameEntry2);
		_current = gameEntry2;
		TrackInstance(snapshot.ProcessId);
		return _current;
	}

	private void Activate(GameEntry game, int pid, bool refresh)
	{
		ClearPriorSelection(game);
		game.IsCurrentlyRunning = true;
		game.RunningPid = pid;
		if (refresh)
		{
			_library.RefreshInjectionStatus(game);
		}
		_current = game;
		TrackInstance(pid);
	}

	private void ClearPriorSelection(GameEntry next)
	{
		if (_current != null && _current != next)
		{
			_current.IsCurrentlyRunning = false;
			_current.RunningPid = null;
		}
	}

	public void SelectManualFallbackGame(GameEntry game)
	{
		lock (_activityGate)
		{
			int valueOrDefault = game.RunningPid.GetValueOrDefault();
			ClearPriorSelection(game);
			_current = game;
			TrackInstance(valueOrDefault);
			_activity.Observe(GameActivityState.Unknown, null, 0, 0L);
			_library.RefreshInjectionStatus(_current);
		}
	}

	public async Task<InjectionResult> InjectAndRestartAsync(GameEntry game, OptiScalerConfig config, string activeOptiScalerSlot, string presetId, bool allowAntiCheatOverride = false, CancellationToken ct = default(CancellationToken))
	{
		int pid = game.RunningPid ?? ((_current?.Id == game.Id) ? _currentPid : 0);
		string? launchExe = game.MainExecutablePath;
		string? launchUri = game.LaunchUri;
		string renderDir = game.TargetRenderDirectory;
		if (pid > 0 && ProcessExists(pid))
		{
			bool flag = _currentPid == pid && _current?.Id == game.Id;
			if (flag)
			{
				flag = await CloseGameAsync(pid, _startedAt, launchExe, TimeSpan.FromSeconds(5.0), ct).ConfigureAwait(continueOnCapturedContext: false);
			}
			if (!flag)
			{
				return new InjectionResult
				{
					Success = false,
					Message = $"无法关闭正在运行的 {game.Title} (PID {pid})，请手动退出游戏后重试。"
				};
			}
			await AwaitFileUnlockAsync(renderDir, TimeSpan.FromSeconds(4.0), ct).ConfigureAwait(continueOnCapturedContext: false);
		}
		InjectionResult injectionResult = await _injector.InjectAsync(game, config, activeOptiScalerSlot, presetId, allowAntiCheatOverride, ct).ConfigureAwait(continueOnCapturedContext: false);
		if (!injectionResult.Success)
		{
			return injectionResult;
		}
		_library.RefreshInjectionStatus(game);
		try
		{
			if (!string.IsNullOrWhiteSpace(launchUri))
			{
				LaunchShell(launchUri, null);
				injectionResult.Message += "，已通过原启动器重新拉起游戏";
			}
			else if (!string.IsNullOrWhiteSpace(launchExe) && File.Exists(launchExe))
			{
				LaunchShell(launchExe, Path.GetDirectoryName(launchExe));
				injectionResult.Message += "，已重新启动游戏";
			}
		}
		catch (Exception ex)
		{
			injectionResult.Warnings.Add("注入已完成，但自动拉起游戏失败: " + ex.Message);
		}
		return injectionResult;
	}

	private static void LaunchShell(string target, string? workingFolder)
	{
		ProcessStartInfo processStartInfo = new ProcessStartInfo
		{
			FileName = target,
			UseShellExecute = true
		};
		if (workingFolder != null)
		{
			processStartInfo.WorkingDirectory = workingFolder;
		}
		System.Diagnostics.Process.Start(processStartInfo);
	}

	private static GameEntry? FindByPath(string foregroundExePath, IReadOnlyList<GameEntry> libraryGames)
	{
		string fullPath = Path.GetFullPath(foregroundExePath);
		foreach (GameEntry libraryGame in libraryGames)
		{
			if (!string.IsNullOrWhiteSpace(libraryGame.MainExecutablePath) && string.Equals(Path.GetFullPath(libraryGame.MainExecutablePath), fullPath, StringComparison.OrdinalIgnoreCase))
			{
				return libraryGame;
			}
			if (!string.IsNullOrWhiteSpace(libraryGame.InstallDirectory))
			{
				ReadOnlySpan<char> readOnlySpan = Path.GetFullPath(libraryGame.InstallDirectory).TrimEnd(Path.DirectorySeparatorChar);
				char reference = Path.DirectorySeparatorChar;
				string value = string.Concat(readOnlySpan, new ReadOnlySpan<char>(ref reference));
				if (fullPath.StartsWith(value, StringComparison.OrdinalIgnoreCase))
				{
					return libraryGame;
				}
			}
		}
		return null;
	}

	private static bool IsNoiseProcess(ForegroundProcessSnapshot snapshot)
	{
		if (snapshot.ProcessId == Environment.ProcessId)
		{
			return true;
		}
		if (string.IsNullOrWhiteSpace(snapshot.ExecutablePath))
		{
			return true;
		}
		return NonGameProcesses.Contains(snapshot.ProcessName);
	}

	private static bool IsSystemDirectoryPath(string exePath)
	{
		string folderPath = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
		if (!string.IsNullOrWhiteSpace(folderPath) && exePath.StartsWith(folderPath, StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		string text = exePath.ToLowerInvariant();
		string[] foreignPathMarkers = ForeignPathMarkers;
		foreach (string value in foreignPathMarkers)
		{
			if (text.Contains(value))
			{
				return true;
			}
		}
		return false;
	}

	private static GameEntry? FindRunningGame(IReadOnlyList<GameEntry> libraryGames, out int matchedPid)
	{
		matchedPid = 0;
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (GameEntry libraryGame in libraryGames)
		{
			if (!string.IsNullOrWhiteSpace(libraryGame.MainExecutablePath))
			{
				string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(libraryGame.MainExecutablePath);
				if (!string.IsNullOrWhiteSpace(fileNameWithoutExtension) && !NonGameProcesses.Contains(fileNameWithoutExtension))
				{
					hashSet.Add(fileNameWithoutExtension);
				}
			}
		}
		if (hashSet.Count == 0)
		{
			return null;
		}
		System.Diagnostics.Process[] processes;
		try
		{
			processes = System.Diagnostics.Process.GetProcesses();
		}
		catch
		{
			return null;
		}
		List<ForegroundProcessSnapshot> list = new List<ForegroundProcessSnapshot>();
		try
		{
			System.Diagnostics.Process[] array = processes;
			foreach (System.Diagnostics.Process process in array)
			{
				try
				{
					int id = process.Id;
					if (id > 4 && id != Environment.ProcessId)
					{
						string processName = process.ProcessName;
						if (hashSet.Contains(processName))
						{
							string executablePath = TryReadImagePath(id) ?? string.Empty;
							list.Add(new ForegroundProcessSnapshot(id, 0, processName, executablePath));
						}
					}
				}
				catch
				{
				}
			}
		}
		finally
		{
			System.Diagnostics.Process[] array2 = processes;
			for (int j = 0; j < array2.Length; j++)
			{
				array2[j].Dispose();
			}
		}
		return PickBackgroundGame(libraryGames, list, out matchedPid);
	}

	internal static GameEntry? ResolveBackgroundCandidate(IReadOnlyList<GameEntry> libraryGames, IReadOnlyList<ForegroundProcessSnapshot> observed, out int matchedPid)
	{
		return PickBackgroundGame(libraryGames, observed, out matchedPid);
	}

	private static GameEntry? PickBackgroundGame(IReadOnlyList<GameEntry> libraryGames, IReadOnlyList<ForegroundProcessSnapshot> observed, out int matchedPid)
	{
		matchedPid = 0;
		GameEntry? gameEntry = null;
		foreach (ForegroundProcessSnapshot item in observed)
		{
			if (item.ProcessId <= 4 || string.IsNullOrWhiteSpace(item.ExecutablePath))
			{
				continue;
			}
			GameEntry? gameEntry2 = null;
			int num = 0;
			foreach (GameEntry libraryGame in libraryGames)
			{
				if (CpuNative.SamePath(libraryGame.MainExecutablePath, item.ExecutablePath))
				{
					gameEntry2 = libraryGame;
					if (++num > 1)
					{
						break;
					}
				}
			}
			if (num != 1)
			{
				continue;
			}
			bool flag = false;
			foreach (ForegroundProcessSnapshot item2 in observed)
			{
				if (item2.ProcessId != item.ProcessId)
				{
					bool num2 = CpuNative.SamePath(item.ExecutablePath, item2.ExecutablePath);
					bool flag2 = string.IsNullOrWhiteSpace(item2.ExecutablePath) && string.Equals(item.ProcessName, item2.ProcessName, StringComparison.OrdinalIgnoreCase);
					if (num2 || flag2)
					{
						flag = true;
						break;
					}
				}
			}
			if (!flag)
			{
				if (gameEntry != null)
				{
					matchedPid = 0;
					return null;
				}
				matchedPid = item.ProcessId;
				gameEntry = gameEntry2;
			}
		}
		return gameEntry;
	}

	private static string? TryReadImagePath(int pid)
	{
		nint num = OpenKernelProcess(4096u, inherit: false, pid);
		if (num == 0)
		{
			return null;
		}
		try
		{
			Span<char> span = stackalloc char[1024];
			uint size = (uint)span.Length;
			if (!ReadImageName(num, 0u, ref MemoryMarshal.GetReference(span), ref size) || size == 0)
			{
				return null;
			}
			return new string(span.Slice(0, (int)size));
		}
		finally
		{
			SealHandle(num);
		}
	}

	[DllImport("kernel32.dll", EntryPoint = "OpenProcess", SetLastError = true)]
	private static extern nint OpenKernelProcess(uint access, bool inherit, int processId);

	[DllImport("kernel32.dll", EntryPoint = "CloseHandle", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SealHandle(nint handle);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool ReadImageName(nint process, uint flags, ref char buffer, ref uint size);

	[DllImport("kernel32.dll", EntryPoint = "GetExitCodeProcess", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool QueryExitCode(nint process, out uint exitCode);

	private static bool ProcessExists(int pid)
	{
		if (pid <= 4)
		{
			return false;
		}
		nint num = OpenKernelProcess(4096u, inherit: false, pid);
		if (num == 0)
		{
			return false;
		}
		try
		{
			uint exitCode;
			return QueryExitCode(num, out exitCode) && exitCode == 259;
		}
		finally
		{
			SealHandle(num);
		}
	}

	private static async Task<bool> CloseGameAsync(int pid, long started, string? expected, TimeSpan timeout, CancellationToken ct)
	{
		try
		{
			using System.Diagnostics.Process process = System.Diagnostics.Process.GetProcessById(pid);
			if (process.HasExited)
			{
				return true;
			}
			if (started == 0L || process.StartTime.ToUniversalTime().Ticks != started || string.IsNullOrWhiteSpace(expected) || !CpuNative.SamePath(expected, process.MainModule?.FileName))
			{
				return false;
			}
			ct.ThrowIfCancellationRequested();
			bool flag = process.CloseMainWindow();
			if (flag)
			{
				flag = await WaitExitAsync(process, timeout, ct).ConfigureAwait(continueOnCapturedContext: false);
			}
			return flag;
		}
		catch
		{
			return !ProcessExists(pid);
		}
	}

	private static async Task<bool> WaitExitAsync(System.Diagnostics.Process process, TimeSpan timeout, CancellationToken ct)
	{
		Stopwatch watch = Stopwatch.StartNew();
		while (watch.Elapsed < timeout)
		{
			ct.ThrowIfCancellationRequested();
			process.Refresh();
			if (process.HasExited)
			{
				return true;
			}
			await Task.Delay(150, ct).ConfigureAwait(continueOnCapturedContext: false);
		}
		return false;
	}

	private static async Task AwaitFileUnlockAsync(string targetDir, TimeSpan timeout, CancellationToken ct)
	{
		Stopwatch watch = Stopwatch.StartNew();
		while (watch.Elapsed < timeout && AnyFileLocked(targetDir))
		{
			await Task.Delay(150, ct).ConfigureAwait(continueOnCapturedContext: false);
		}
	}

	private static bool AnyFileLocked(string directory)
	{
		string[] autoProxyPriority = InjectionEngine.AutoProxyPriority;
		foreach (string path in autoProxyPriority)
		{
			string path2 = Path.Combine(directory, path);
			if (!File.Exists(path2))
			{
				continue;
			}
			try
			{
				using (new FileStream(path2, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
				{
				}
			}
			catch
			{
				return true;
			}
		}
		return false;
	}
}
