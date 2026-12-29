using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace MaxTool.App.Native;

public static class RoundedCornerOverlay
{
	private struct RECT
	{
		public int Left;

		public int Top;

		public int Right;

		public int Bottom;
	}

	private struct MONITORINFO
	{
		public int cbSize;

		public RECT rcMonitor;

		public RECT rcWork;

		public int dwFlags;
	}

	private const int GWL_EXSTYLE = -20;

	private const int WS_EX_TRANSPARENT = 32;

	private const int WS_EX_TOOLWINDOW = 128;

	private const int WS_EX_NOACTIVATE = 134217728;

	private const int WS_EX_LAYERED = 524288;

	private const uint SWP_NOMOVE = 2u;

	private const uint SWP_NOSIZE = 1u;

	private const uint SWP_NOACTIVATE = 16u;

	private const uint SWP_NOOWNERZORDER = 512u;

	private const uint SWP_SHOWWINDOW = 64u;

	private const uint SWP_NOZORDER = 4u;

	private const uint MONITOR_DEFAULTTONEAREST = 2u;

	private static readonly nint HWND_TOPMOST = new IntPtr(-1);

	private static readonly List<Window> _windows = new List<Window>();

	private static readonly Dictionary<Window, (double Scale, int RadiusPx, string Ink)> _configs = new Dictionary<Window, (double, int, string)>();

	private static DispatcherTimer? _watch;

	private static bool _enabled;

	private static bool _appFullscreen;

	private static bool _foreignFullscreen;

	private static int _radius = 23;

	private static string _ink = "dark";

	public static bool IsEnabled => _enabled;

	public static int Radius => _radius;

	public static string Ink => _ink;

	private static bool Suppressed
	{
		get
		{
			if (!_appFullscreen)
			{
				return _foreignFullscreen;
			}
			return true;
		}
	}

	private static string _lastTopologySig = string.Empty;

	private static bool _displayEventsHooked;

	private static string ComputeTopologySignature()
	{
		try
		{
			return string.Join("|", Screen.AllScreens.Select(s => $"{s.DeviceName}:{s.Bounds.X},{s.Bounds.Y},{s.Bounds.Width}x{s.Bounds.Height}"));
		}
		catch
		{
			return string.Empty;
		}
	}

	private static void OnDisplaySettingsChanged(object? sender, EventArgs e)
	{
		try
		{
			var app = System.Windows.Application.Current;
			app?.Dispatcher?.BeginInvoke(new Action(() =>
			{
				if (!_enabled) return;
				string sig = ComputeTopologySignature();
				if (!string.Equals(sig, _lastTopologySig, StringComparison.Ordinal))
				{
					Rebuild();
				}
			}));
		}
		catch
		{
		}
	}

	public static void Apply(bool enabled, int radius, string? ink)
	{
		int nextRadius = Math.Clamp((radius <= 0) ? 90 : radius, 4, 200);
		string nextInk = (string.Equals(ink, "light", StringComparison.OrdinalIgnoreCase) ? "light" : "dark");
		string sig = ComputeTopologySignature();
		if (!enabled)
		{
			_enabled = false;
			_radius = nextRadius;
			_ink = nextInk;
			_lastTopologySig = string.Empty;
			if (_displayEventsHooked)
			{
				try { Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged; } catch { }
				_displayEventsHooked = false;
			}
			DestroyWindows();
			StopWatch();
			return;
		}
		if (_enabled && _radius == nextRadius && string.Equals(_ink, nextInk, StringComparison.Ordinal) && _windows.Count > 0 && string.Equals(_lastTopologySig, sig, StringComparison.Ordinal))
		{
			return;
		}
		_enabled = true;
		_radius = nextRadius;
		_ink = nextInk;
		if (!_displayEventsHooked)
		{
			try
			{
				Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
				_displayEventsHooked = true;
			}
			catch
			{
			}
		}
		Rebuild();
		StartWatch();
	}

	public static void SetAppFullscreen(bool fullscreen)
	{
		if (_appFullscreen != fullscreen)
		{
			_appFullscreen = fullscreen;
			UpdateVisibility();
		}
	}

	public static void Shutdown()
	{
		if (_displayEventsHooked)
		{
			try { Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged; } catch { }
			_displayEventsHooked = false;
		}
		StopWatch();
		DestroyWindows();
		_enabled = false;
		_lastTopologySig = string.Empty;
	}

	private static void Rebuild()
	{
		DestroyWindows();
		Screen[] allScreens = Screen.AllScreens;
		_lastTopologySig = ComputeTopologySignature();
		if (allScreens.Length != 0)
		{
			double systemScale = GetSystemScale();
			Screen[] array = allScreens;
			for (int i = 0; i < array.Length; i++)
			{
				CreateWindowFor(array[i], systemScale);
			}
			UpdateVisibility();
		}
	}

	private static double GetSystemScale()
	{
		try
		{
			double valueOrDefault = (PresentationSource.FromVisual(System.Windows.Application.Current?.MainWindow)?.CompositionTarget?.TransformToDevice.M11).GetValueOrDefault(1.0);
			return (valueOrDefault <= 0.0) ? 1.0 : valueOrDefault;
		}
		catch
		{
			return 1.0;
		}
	}

	private static void CreateWindowFor(Screen screen, double scale)
	{
		System.Drawing.Rectangle bounds = screen.Bounds;
		Window window = new Window
		{
			WindowStyle = WindowStyle.None,
			ResizeMode = ResizeMode.NoResize,
			AllowsTransparency = true,
			Background = System.Windows.Media.Brushes.Transparent,
			ShowInTaskbar = false,
			ShowActivated = false,
			Topmost = true,
			Focusable = false,
			IsHitTestVisible = false,
			WindowStartupLocation = WindowStartupLocation.Manual,
			Left = (double)bounds.Left / scale,
			Top = (double)bounds.Top / scale,
			Width = (double)bounds.Width / scale,
			Height = (double)bounds.Height / scale,
			Title = "Max3-RoundedCorners"
		};
		Canvas canvas = new Canvas
		{
			Background = System.Windows.Media.Brushes.Transparent,
			IsHitTestVisible = false,
			Width = (double)bounds.Width / scale,
			Height = (double)bounds.Height / scale
		};
		window.Content = canvas;
		window.SourceInitialized += delegate
		{
			MakeClickThrough(window, canvas, bounds, scale);
		};
		_windows.Add(window);
		_configs[window] = (scale, _radius, _ink);
		try
		{
			window.Show();
		}
		catch
		{
		}
	}

	private static void MakeClickThrough(Window window, Canvas canvas, System.Drawing.Rectangle bounds, double scale)
	{
		nint handle = new WindowInteropHelper(window).Handle;
		if (handle != IntPtr.Zero)
		{
			int windowLong = GetWindowLong(handle, -20);
			windowLong |= 0x80800A0;
			SetWindowLong(handle, -20, windowLong);
			SetWindowPos(handle, HWND_TOPMOST, bounds.Left, bounds.Top, bounds.Width, bounds.Height, 592u);
			DrawCorners(canvas, (double)bounds.Width / scale, (double)bounds.Height / scale, (double)_radius / scale, _ink);
		}
	}

	private static void DrawCorners(Canvas canvas, double width, double height, double radius, string ink)
	{
		canvas.Children.Clear();
		if (!(width <= 0.0) && !(height <= 0.0) && !(radius <= 0.0))
		{
			radius = Math.Min(radius, Math.Min(width, height) / 2.0);
			RectangleGeometry geometry = new RectangleGeometry(new Rect(0.0, 0.0, width, height));
			RectangleGeometry geometry2 = new RectangleGeometry(new Rect(0.0, 0.0, width, height))
			{
				RadiusX = radius,
				RadiusY = radius
			};
			CombinedGeometry combinedGeometry = new CombinedGeometry(GeometryCombineMode.Exclude, geometry, geometry2);
			combinedGeometry.Freeze();
			SolidColorBrush solidColorBrush = new SolidColorBrush((ink == "light") ? System.Windows.Media.Color.FromRgb(byte.MaxValue, byte.MaxValue, byte.MaxValue) : System.Windows.Media.Color.FromRgb(0, 0, 0));
			solidColorBrush.Freeze();
			Path element = new Path
			{
				Data = combinedGeometry,
				Fill = solidColorBrush,
				IsHitTestVisible = false,
				SnapsToDevicePixels = true
			};
			canvas.Children.Add(element);
		}
	}

	private static void UpdateVisibility()
	{
		foreach (Window window in _windows)
		{
			try
			{
				if (Suppressed)
				{
					window.Hide();
					continue;
				}
				window.Show();
				nint handle = new WindowInteropHelper(window).Handle;
				if (handle != IntPtr.Zero)
				{
					SetWindowPos(handle, HWND_TOPMOST, 0, 0, 0, 0, 595u);
				}
			}
			catch
			{
			}
		}
	}

	private static void DestroyWindows()
	{
		foreach (Window window in _windows)
		{
			try
			{
				window.Content = null;
				window.Close();
			}
			catch
			{
			}
		}
		_windows.Clear();
		_configs.Clear();
	}

	private static void StartWatch()
	{
		if (_watch == null)
		{
			_watch = new DispatcherTimer(DispatcherPriority.Background)
			{
				Interval = TimeSpan.FromSeconds(2.0)
			};
			_watch.Tick += delegate
			{
				PollForeignFullscreen();
			};
			_watch.Start();
		}
	}

	private static void StopWatch()
	{
		if (_watch != null)
		{
			_watch.Stop();
			_watch = null;
			_foreignFullscreen = false;
		}
	}

	private static void PollForeignFullscreen()
	{
		bool flag = IsForeignWindowFullscreen();
		if (flag != _foreignFullscreen)
		{
			_foreignFullscreen = flag;
			UpdateVisibility();
		}
	}

	public static bool IsForeignWindowFullscreen()
	{
		try
		{
			nint foregroundWindow = GetForegroundWindow();
			if (foregroundWindow == IntPtr.Zero)
			{
				return false;
			}
			GetWindowThreadProcessId(foregroundWindow, out var processId);
			if (processId == (uint)Environment.ProcessId)
			{
				return false;
			}
			if (!GetWindowRect(foregroundWindow, out var lpRect))
			{
				return false;
			}
			nint hMonitor = MonitorFromWindow(foregroundWindow, 2u);
			MONITORINFO lpmi = new MONITORINFO
			{
				cbSize = Marshal.SizeOf<MONITORINFO>()
			};
			if (!GetMonitorInfo(hMonitor, ref lpmi))
			{
				return false;
			}
			return lpRect.Left <= lpmi.rcMonitor.Left + 4 && lpRect.Top <= lpmi.rcMonitor.Top + 4 && lpRect.Right >= lpmi.rcMonitor.Right - 4 && lpRect.Bottom >= lpmi.rcMonitor.Bottom - 4;
		}
		catch
		{
			return false;
		}
	}

	[DllImport("user32.dll")]
	private static extern int GetWindowLong(nint hWnd, int nIndex);

	[DllImport("user32.dll")]
	private static extern int SetWindowLong(nint hWnd, int nIndex, int dwNewLong);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

	[DllImport("user32.dll")]
	private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint hWnd, out uint processId);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetWindowRect(nint hWnd, out RECT lpRect);

	[DllImport("user32.dll")]
	private static extern nint MonitorFromWindow(nint hwnd, uint dwFlags);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetMonitorInfo(nint hMonitor, ref MONITORINFO lpmi);
}
