using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace MaxTool.App.Native;

internal static class RtssWindowHider
{
	private delegate void WinEventGuardProc(nint hWinEventHook, uint evt, nint hwnd, int idObject, int idChild, uint threadId, uint time);

	private static readonly object StartGate = new object();

	private static readonly object PidGate = new object();

	private const int PollIntervalMs = 120;

	private const uint EventObjectShow = 32770u;

	private const uint WineventOutOfContext = 0u;

	private const int ObjidWindow = 0;

	private static nint _hook;

	private static WinEventGuardProc? _hookProc;

	private static long _guardUntilTicks;

	private static HashSet<uint> RtssPids = new HashSet<uint>();

	private static long _pidsRefreshedTicks;

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern bool WritePrivateProfileString(string section, string key, string value, string path);

	internal static bool PrepareMinimized(string exe)
	{
		string path = Path.Combine(Path.GetDirectoryName(exe) ?? throw new IOException("Missing path component."), "Profiles", "Config");
		if (!File.Exists(path))
		{
			return false;
		}
		return WritePrivateProfileString("Settings", "StartMinimized", "1", path);
	}

	internal static bool StartQuiet(string exe)
	{
		lock (StartGate)
		{
			if (RefreshRtssPids(force: true).Count > 0)
			{
				return false;
			}
			try
			{
				PrepareMinimized(exe);
			}
			catch (IOException)
			{
			}
			catch (UnauthorizedAccessException)
			{
			}
			Dispatcher? dispatcher = Application.Current?.Dispatcher;
			if (dispatcher != null && !dispatcher.HasShutdownStarted)
			{
				if (dispatcher.CheckAccess())
				{
					ArmShowGuard(10);
				}
				else
				{
					dispatcher.BeginInvoke((Action)delegate
					{
						ArmShowGuard(10);
					}, DispatcherPriority.Send);
				}
			}
			using (Process.Start(new ProcessStartInfo
			{
				FileName = exe,
				WorkingDirectory = Path.GetDirectoryName(exe),
				UseShellExecute = true,
				WindowStyle = ProcessWindowStyle.Hidden,
				CreateNoWindow = true
			}))
			{
				Task.Run(() => WatchSync(5000, 1000));
				return true;
			}
		}
	}

	[DllImport("user32.dll")]
	private static extern nint SetWinEventHook(uint eventMin, uint eventMax, nint hmodWinEventProc, WinEventGuardProc callback, uint idProcess, uint idThread, uint flags);

	[DllImport("user32.dll")]
	private static extern bool UnhookWinEvent(nint hWinEventHook);

	public static int HideVisible()
	{
		try
		{
			HashSet<uint> pids = RefreshRtssPids(force: true);
			if (pids.Count == 0)
			{
				return 0;
			}
			int hidden = 0;
			Win32Interop.NativeEnumWindows(delegate(nint hWnd, nint lParam)
			{
				Win32Interop.NativeGetWindowThreadProcessId(hWnd, out var processIdResult);
				if (pids.Contains(processIdResult) && Win32Interop.NativeIsWindowVisible(hWnd))
				{
					Win32Interop.NativeShowWindowAsync(hWnd, 0);
					hidden++;
				}
				return true;
			}, 0);
			return hidden;
		}
		catch
		{
			return 0;
		}
	}

	public static void ArmShowGuard(int seconds, Action<string>? log = null)
	{
		try
		{
			_guardUntilTicks = DateTime.UtcNow.AddSeconds(seconds).Ticks;
			if (_hook == 0)
			{
				if (_hookProc == null)
				{
					_hookProc = OnWindowShown;
				}
				_hook = SetWinEventHook(32770u, 32770u, 0, _hookProc, 0u, 0u, 0u);
				log?.Invoke($"rtss-guard armed seconds={seconds} hook={_hook}");
			}
		}
		catch (Exception ex)
		{
			log?.Invoke("rtss-guard arm failed: " + ex.Message);
		}
	}

	public static void DisarmShowGuard()
	{
		_guardUntilTicks = 0L;
		if (_hook != 0)
		{
			try
			{
				UnhookWinEvent(_hook);
			}
			catch
			{
			}
			_hook = 0;
		}
	}

	private static void OnWindowShown(nint hWinEventHook, uint evt, nint hwnd, int idObject, int idChild, uint threadId, uint time)
	{
		try
		{
			if (hwnd != 0 && idObject == 0 && DateTime.UtcNow.Ticks <= _guardUntilTicks)
			{
				Win32Interop.NativeGetWindowThreadProcessId(hwnd, out var processIdResult);
				if (processIdResult != 0 && RefreshRtssPids(force: false).Contains(processIdResult) && Win32Interop.NativeIsWindowVisible(hwnd))
				{
					Win32Interop.NativeShowWindowAsync(hwnd, 0);
				}
			}
		}
		catch
		{
		}
	}

	private static HashSet<uint> RefreshRtssPids(bool force)
	{
		lock (PidGate)
		{
			return SnapshotPids(force);
		}
	}

	private static HashSet<uint> SnapshotPids(bool force)
	{
		long tickCount = Environment.TickCount64;
		if (!force && tickCount - _pidsRefreshedTicks < 2000 && RtssPids.Count > 0)
		{
			return RtssPids;
		}
		RtssPids = new HashSet<uint>();
		try
		{
			Process[] processesByName = Process.GetProcessesByName("RTSS");
			foreach (Process process in processesByName)
			{
				RtssPids.Add((uint)process.Id);
				process.Dispose();
			}
		}
		catch
		{
		}
		_pidsRefreshedTicks = tickCount;
		return RtssPids;
	}

	public static int WatchSync(int totalMs, int quietAfterMs, Action<string>? log = null)
	{
		int num = 0;
		long num2 = -1L;
		Stopwatch stopwatch = Stopwatch.StartNew();
		while (stopwatch.ElapsedMilliseconds < totalMs)
		{
			int num3 = HideVisible();
			if (num3 > 0)
			{
				num += num3;
				num2 = stopwatch.ElapsedMilliseconds;
				log?.Invoke($"rtss-hide windows={num3} at={stopwatch.ElapsedMilliseconds}ms");
			}
			else if (num2 >= 0 && stopwatch.ElapsedMilliseconds - num2 >= quietAfterMs)
			{
				break;
			}
			Thread.Sleep(120);
		}
		return num;
	}

	public static async Task<int> WatchAsync(int totalMs, int quietAfterMs, Action<string>? log = null)
	{
		int hiddenTotal = 0;
		long lastHideAt = -1L;
		Stopwatch sw = Stopwatch.StartNew();
		while (sw.ElapsedMilliseconds < totalMs)
		{
			int num = HideVisible();
			if (num > 0)
			{
				hiddenTotal += num;
				lastHideAt = sw.ElapsedMilliseconds;
				log?.Invoke($"rtss-hide windows={num} at={sw.ElapsedMilliseconds}ms");
			}
			else if (lastHideAt >= 0 && sw.ElapsedMilliseconds - lastHideAt >= quietAfterMs)
			{
				break;
			}
			await Task.Delay(120).ConfigureAwait(continueOnCapturedContext: false);
		}
		return hiddenTotal;
	}
}
