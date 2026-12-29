using System;
using System.Windows;
using System.Windows.Interop;

namespace MaxTool.App.Native;

internal static class ScreenPlacement
{
	public readonly record struct Rect(int Left, int Top, int Right, int Bottom)
	{
		public int Width => Math.Max(0, Right - Left);

		public int Height => Math.Max(0, Bottom - Top);
	}

	public static double DesignWidthDip => 440.0;

	public static bool TryGetMonitor(nint hwnd, out Rect monitor, out Rect work, out uint dpi)
	{
		monitor = default(Rect);
		work = default(Rect);
		dpi = 96u;
		if (!Win32Interop.TryGetMonitorGeometry(hwnd, out var info, out dpi))
		{
			return false;
		}
		monitor = new Rect(info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Right, info.rcMonitor.Bottom);
		work = new Rect(info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom);
		if (work.Width < 32 || work.Height < 32)
		{
			work = monitor;
		}
		if (monitor.Width >= 32)
		{
			return monitor.Height >= 32;
		}
		return false;
	}

	public static nint ResolveAnchor(nint preferred, nint fallback)
	{
		if (IsUsableWindow(preferred))
		{
			return preferred;
		}
		if (IsUsableWindow(Win32Interop.NativeGetForegroundWindow()))
		{
			return Win32Interop.NativeGetForegroundWindow();
		}
		if (!IsUsableWindow(fallback))
		{
			return 0;
		}
		return fallback;
	}

	private static bool IsUsableWindow(nint hwnd)
	{
		if (hwnd == 0 || !Win32Interop.NativeIsWindow(hwnd))
		{
			return false;
		}
		if (Win32Interop.NativeGetWindowRect(hwnd, out var rect) && rect.Right - rect.Left >= 32)
		{
			return rect.Bottom - rect.Top >= 32;
		}
		return false;
	}

	public static void PlaceAtRightEdge(Window window, Rect work, uint dpi, double widthDip)
	{
		double num = ToScale(dpi);
		int value = (int)Math.Round(widthDip * num);
		value = Math.Clamp(value, 200, Math.Max(200, work.Width));
		int num2 = Math.Max(1, work.Height);
		int num3 = work.Right - value;
		int top = work.Top;
		window.Width = (double)value / num;
		window.Height = (double)num2 / num;
		window.Left = (double)num3 / num;
		window.Top = (double)top / num;
		nint handle = new WindowInteropHelper(window).Handle;
		if (handle != 0)
		{
			Win32Interop.NativeSetWindowPos(handle, Win32Interop.TopmostWindowOrder, num3, top, value, num2, 528u);
		}
	}

	public static (int X, int Y) PlaceInWorkArea(Window window, Rect work, uint dpi, string position, int ownWidthPx, int ownHeightPx, double marginDip = 14.0)
	{
		double num = ToScale(dpi);
		int num2 = (int)Math.Round(marginDip * num);
		int num3 = Math.Max(1, ownWidthPx);
		int num4 = Math.Max(1, ownHeightPx);
		(int item, int item2) = position switch
		{
			"top-left" => (work.Left + num2, work.Top + num2), 
			"top-right" => (work.Right - num3 - num2, work.Top + num2), 
			"bottom-left" => (work.Left + num2, work.Bottom - num4 - num2), 
			"bottom-right" => (work.Right - num3 - num2, work.Bottom - num4 - num2), 
			"bottom-center" => (work.Left + (work.Width - num3) / 2, work.Bottom - num4 - num2), 
			_ => (work.Left + (work.Width - num3) / 2, work.Top + num2), 
		};
		item = Math.Clamp(item, work.Left + num2, Math.Max(work.Left + num2, work.Right - num3 - num2));
		item2 = Math.Clamp(item2, work.Top + num2, Math.Max(work.Top + num2, work.Bottom - num4 - num2));
		double num5 = ToScale(Win32Interop.GetDpiForWindowSafe(new WindowInteropHelper(window).Handle));
		window.Left = (double)item / num5;
		window.Top = (double)item2 / num5;
		return (X: item, Y: item2);
	}

	public static double ToScale(uint dpi)
	{
		if (dpi < 96)
		{
			return 1.0;
		}
		return (double)dpi / 96.0;
	}
}
