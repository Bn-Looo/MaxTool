using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace MaxTool.App.Native;

internal sealed class ForegroundCaptureSelection
{
	private const long RetainedCandidateTimeoutMs = 120000L;

	private const int MinFallbackWindowWidth = 320;

	private const int MinFallbackWindowHeight = 200;

	private const int GWL_EXSTYLE = -20;

	private const long WS_EX_TOOLWINDOW = 0x00000080L;

	private const uint DWMWA_CLOAKED = 14u;

	private readonly object _gate = new object();

	private FrameCaptureTarget? _candidate;

	private long _sequence;

	private long _seen;

	internal static bool RejectedClass(string cls)
	{
		if (cls.Length == 0)
		{
			return true;
		}
		return cls switch
		{
			"Progman" => true,
			"WorkerW" => true,
			"Shell_TrayWnd" => true,
			"Shell_SecondaryTrayWnd" => true,
			"NotifyIconOverflowWindow" => true,
			"TaskListThumbnailWnd" => true,
			"TopLevelWindowForOverflowXamlIsland" => true,
			"XamlExplorerHostIslandWindow" => true,
			"Windows.UI.Core.CoreWindow" => true,
			"MaxToolFrayxelOverlay" => true,
			_ => false
		};
	}

	internal static bool IsTransientShellClass(string cls)
	{
		return cls switch
		{
			"Progman" => true,
			"WorkerW" => true,
			"Shell_TrayWnd" => true,
			"Shell_SecondaryTrayWnd" => true,
			"NotifyIconOverflowWindow" => true,
			"TaskListThumbnailWnd" => true,
			"TopLevelWindowForOverflowXamlIsland" => true,
			"XamlExplorerHostIslandWindow" => true,
			"Windows.UI.Core.CoreWindow" => true,
			_ => false
		};
	}

	internal static bool IsSystemShellProcessName(string? procName)
	{
		if (string.IsNullOrWhiteSpace(procName))
		{
			return true;
		}
		return procName.ToLowerInvariant() switch
		{
			"explorer" => true,
			"searchhost" => true,
			"searchapp" => true,
			"startmenuexperiencehost" => true,
			"shellexperiencehost" => true,
			"textinputhost" => true,
			"lockapp" => true,
			"maxtool" => true,
			"maxtool.framegenhost" => true,
			"msedgewebview2" => true,
			_ => false
		};
	}

	internal FrameCaptureTarget? Observe(bool own, FrameCaptureTarget? current, long now, bool previousStillOwned)
	{
		if (own)
		{
			if (!previousStillOwned || now < _seen || now - _seen > RetainedCandidateTimeoutMs)
			{
				return null;
			}
			return _candidate;
		}
		if (current == null)
		{
			_candidate = null;
			return null;
		}
		FrameCaptureTarget? candidate = _candidate;
		if ((object?)candidate == null || candidate.Pid != current.Pid || candidate.Window != current.Window || candidate.Birth != current.Birth)
		{
			_sequence++;
		}
		_candidate = current with
		{
			Generation = _sequence
		};
		_seen = now;
		return _candidate;
	}

	internal FrameCaptureTarget? RememberWindow(nint hwnd)
	{
		if (hwnd == 0)
		{
			return null;
		}
		lock (_gate)
		{
			GetWindowThreadProcessId(hwnd, out var pid);
			FrameCaptureTarget? target = Read(hwnd, pid);
			if (target != null)
			{
				return Observe(own: false, target, Environment.TickCount64, previousStillOwned: false);
			}
			return _candidate != null && CheckOwner(_candidate) ? _candidate : null;
		}
	}

	internal FrameCaptureTarget? Current(int? preferredGamePid = null)
	{
		lock (_gate)
		{
			long now = Environment.TickCount64;
			nint foregroundWindow = GetForegroundWindow();
			GetWindowThreadProcessId(foregroundWindow, out var pid);
			bool isOwnOrTransientShell = pid == Environment.ProcessId || IsForegroundTransientShell(foregroundWindow, pid);
			if (isOwnOrTransientShell)
			{
				FrameCaptureTarget? candidate = _candidate;
				FrameCaptureTarget? retained = Observe(own: true, null, now, candidate != null && CheckOwner(candidate));
				if (retained != null)
				{
					return retained;
				}
				FrameCaptureTarget? fallback = FindFallbackTargetLocked(preferredGamePid);
				if (fallback != null)
				{
					return Observe(own: false, fallback, now, previousStillOwned: false);
				}
				return null;
			}
			FrameCaptureTarget? live = Read(foregroundWindow, pid);
			if (live != null && GetForegroundWindow() == foregroundWindow)
			{
				return Observe(own: false, live, now, previousStillOwned: false);
			}
			FrameCaptureTarget? prev = _candidate;
			if (prev != null && CheckOwner(prev) && now >= _seen && now - _seen <= RetainedCandidateTimeoutMs)
			{
				return prev;
			}
			FrameCaptureTarget? fb2 = FindFallbackTargetLocked(preferredGamePid);
			return fb2 != null ? Observe(own: false, fb2, now, previousStillOwned: false) : Observe(own: false, null, now, previousStillOwned: false);
		}
	}

	private static bool IsForegroundTransientShell(nint hwnd, uint pid)
	{
		if (hwnd == 0 || pid <= 4)
		{
			return true;
		}
		StringBuilder sb = new StringBuilder(256);
		if (GetClassNameW(hwnd, sb, sb.Capacity) > 0 && IsTransientShellClass(sb.ToString()))
		{
			return true;
		}
		try
		{
			using Process p = Process.GetProcessById((int)pid);
			return p.ProcessName.Equals("MaxTool.FrameGenHost", StringComparison.OrdinalIgnoreCase);
		}
		catch
		{
			return false;
		}
	}

	private static FrameCaptureTarget? FindFallbackTargetLocked(int? preferredGamePid)
	{
		nint bestPreferredHwnd = 0;
		long bestPreferredArea = 0;
		nint bestZOrderHwnd = 0;
		uint bestZOrderPid = 0;
		int prefPid = preferredGamePid.GetValueOrDefault();

		EnumWindows(delegate(nint hwnd, nint _)
		{
			if (hwnd == 0 || !IsWindowVisible(hwnd) || IsIconic(hwnd) || IsWindowCloaked(hwnd))
			{
				return true;
			}
			GetWindowThreadProcessId(hwnd, out var pid);
			if (pid <= 4 || pid == (uint)Environment.ProcessId)
			{
				return true;
			}
			if ((GetWindowLongPtrW(hwnd, GWL_EXSTYLE).ToInt64() & WS_EX_TOOLWINDOW) != 0)
			{
				return true;
			}
			if (!GetWindowRect(hwnd, out var rect))
			{
				return true;
			}
			int w = rect.Right - rect.Left;
			int h = rect.Bottom - rect.Top;
			if (w < MinFallbackWindowWidth || h < MinFallbackWindowHeight)
			{
				return true;
			}
			StringBuilder cls = new StringBuilder(256);
			if (GetClassNameW(hwnd, cls, cls.Capacity) == 0 || RejectedClass(cls.ToString()))
			{
				return true;
			}
			if (prefPid > 4 && pid == (uint)prefPid)
			{
				long area = (long)w * h;
				if (area > bestPreferredArea)
				{
					bestPreferredArea = area;
					bestPreferredHwnd = hwnd;
				}
				return true;
			}
			if (bestZOrderHwnd == 0)
			{
				try
				{
					using Process p = Process.GetProcessById((int)pid);
					if (!IsSystemShellProcessName(p.ProcessName))
					{
						bestZOrderHwnd = hwnd;
						bestZOrderPid = pid;
					}
				}
				catch
				{
				}
			}
			return true;
		}, 0);

		if (bestPreferredHwnd != 0 && prefPid > 4)
		{
			FrameCaptureTarget? pref = Read(bestPreferredHwnd, (uint)prefPid);
			if (pref != null)
			{
				return pref;
			}
		}
		if (bestZOrderHwnd != 0 && bestZOrderPid > 4)
		{
			return Read(bestZOrderHwnd, bestZOrderPid);
		}
		return null;
	}

	private static bool IsWindowCloaked(nint hwnd)
	{
		try
		{
			return DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0;
		}
		catch
		{
			return false;
		}
	}

	internal static string Token(FrameCaptureTarget? t)
	{
		return t?.Generation.ToString(CultureInfo.InvariantCulture) ?? "";
	}

	internal static FrameCaptureTarget? Match(FrameCaptureTarget? t, string? expected)
	{
		if (!(t != null) || string.IsNullOrEmpty(expected) || !(Token(t) == expected))
		{
			return null;
		}
		return t;
	}

	private static bool CheckOwner(FrameCaptureTarget t)
	{
		GetWindowThreadProcessId(t.Window, out var pid);
		if (pid != t.Pid || !IsWindowVisible(t.Window) || IsIconic(t.Window))
		{
			return false;
		}
		try
		{
			using Process process = Process.GetProcessById(t.Pid);
			return process.StartTime.ToUniversalTime().Ticks == t.Birth;
		}
		catch
		{
			return false;
		}
	}

	private static FrameCaptureTarget? Read(nint hwnd, uint pid)
	{
		if (hwnd == 0 || pid <= 4 || pid == Environment.ProcessId || !IsWindowVisible(hwnd) || IsIconic(hwnd))
		{
			return null;
		}
		StringBuilder stringBuilder = new StringBuilder(256);
		if (GetClassNameW(hwnd, stringBuilder, stringBuilder.Capacity) == 0 || RejectedClass(stringBuilder.ToString()))
		{
			return null;
		}
		try
		{
			using Process process = Process.GetProcessById((int)pid);
			if (process.ProcessName.Equals("MaxTool.FrameGenHost", StringComparison.OrdinalIgnoreCase))
			{
				return null;
			}
			StringBuilder stringBuilder2 = new StringBuilder(100);
			GetWindowTextW(hwnd, stringBuilder2, stringBuilder2.Capacity);
			string text = new string((from c in stringBuilder2.ToString()
				where !char.IsControl(c)
				select c).ToArray()).Trim();
			FrameCaptureTarget frameCaptureTarget = new FrameCaptureTarget("foreground", 0L, (int)pid, process.StartTime.ToUniversalTime().Ticks, hwnd)
			{
				Title = ((text.Length > 0) ? text : process.ProcessName)
			};
			return CheckOwner(frameCaptureTarget) ? frameCaptureTarget : null;
		}
		catch
		{
			return null;
		}
	}

	[DllImport("user32.dll")]
	private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);

	[DllImport("user32.dll")]
	private static extern bool IsWindowVisible(nint hwnd);

	[DllImport("user32.dll")]
	private static extern bool IsIconic(nint hwnd);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern int GetWindowTextW(nint hwnd, StringBuilder buffer, int max);

	[StructLayout(LayoutKind.Sequential)]
	private struct NativeRect
	{
		public int Left;
		public int Top;
		public int Right;
		public int Bottom;
	}

	private delegate bool EnumWindowsProc(nint hwnd, nint lParam);

	[DllImport("user32.dll")]
	private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, nint lParam);

	[DllImport("user32.dll")]
	private static extern bool GetWindowRect(nint hwnd, out NativeRect lpRect);

	[DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
	private static extern nint GetWindowLongPtrW(nint hwnd, int nIndex);

	[DllImport("dwmapi.dll")]
	private static extern int DwmGetWindowAttribute(nint hwnd, uint dwAttribute, out int pvAttribute, int cbAttribute);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern int GetClassNameW(nint hwnd, StringBuilder buffer, int max);
}
