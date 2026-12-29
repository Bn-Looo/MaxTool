using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using MaxTool.App.Native;

namespace MaxTool.App;

internal sealed class FocusShield : Window
{
	private nint _hwnd;

	public bool IsHolding => _hwnd != 0;

	public FocusShield()
	{
		base.WindowStyle = WindowStyle.None;
		base.ResizeMode = ResizeMode.NoResize;
		base.ShowInTaskbar = false;
		base.AllowsTransparency = true;
		base.Background = Brushes.Transparent;
		base.WindowStartupLocation = WindowStartupLocation.Manual;
		base.Width = 1.0;
		base.Height = 1.0;
		base.Left = 0.0;
		base.Top = 0.0;
		base.ShowActivated = true;
		base.Topmost = false;
		base.Focusable = true;
		base.IsTabStop = false;
	}

	public bool Acquire(out nint actualForeground)
	{
		if (_hwnd == 0)
		{
			Show();
			_hwnd = new WindowInteropHelper(this).Handle;
		}
		else if (!base.IsVisible)
		{
			Show();
		}
		if (_hwnd == 0)
		{
			actualForeground = Win32Interop.NativeGetForegroundWindow();
			return false;
		}
		Win32Interop.ForceForegroundWindow(_hwnd, makeTopmost: false);
		actualForeground = Win32Interop.NativeGetForegroundWindow();
		if (actualForeground != _hwnd)
		{
			try
			{
				Activate();
			}
			catch
			{
			}
			actualForeground = Win32Interop.NativeGetForegroundWindow();
		}
		return actualForeground == _hwnd;
	}

	public void Release()
	{
		try
		{
			if (base.IsVisible)
			{
				Hide();
			}
		}
		catch
		{
		}
	}
}
