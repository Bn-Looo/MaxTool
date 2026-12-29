using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using MaxTool.App.Native;

namespace MaxTool.App;

internal sealed class GameCompanion : IDisposable
{
	private sealed class WheelWindow : Window
	{
		private readonly TextBlock _state;

		private readonly bool _english;

		private WheelWindow(bool english)
		{
			_english = english;
			base.Title = "MaxTool · Game wheel";
			base.ShowActivated = false;
			base.ShowInTaskbar = false;
			base.WindowStyle = WindowStyle.None;
			base.AllowsTransparency = true;
			base.WindowStartupLocation = WindowStartupLocation.Manual;
			base.Background = Brushes.Transparent;
			base.ResizeMode = ResizeMode.NoResize;
			base.Width = 275.0;
			base.Height = 125.0;
			base.IsHitTestVisible = false;
			_state = new TextBlock
			{
				Margin = new Thickness(12.0),
				TextAlignment = TextAlignment.Center,
				Foreground = Brushes.White,
				TextWrapping = TextWrapping.Wrap,
				FontSize = 16.0
			};
			base.Content = new Border
			{
				CornerRadius = new CornerRadius(18.0),
				Child = _state,
				Background = new SolidColorBrush(Color.FromArgb(220, 21, 48, 78))
			};
		}

		internal static WheelWindow? Open(nint owner, bool english)
		{
			if (!LocalTouchOverlay.TryGetBounds(owner, out var bounds) || bounds.Width < 560 || bounds.Height < 360)
			{
				return null;
			}
			WheelWindow wheelWindow = new WheelWindow(english);
			wheelWindow.Select(-1);
			nint num = new WindowInteropHelper(wheelWindow).EnsureHandle();
			if (num == 0)
			{
				wheelWindow.Close();
				return null;
			}
			Win32Interop.ApplyNoActivateOverlayStyle(num);
			int num2 = Win32Interop.NativeGetWindowLong(num, -20);
			Win32Interop.NativeSetWindowLong(num, -20, num2 | 0x20);
			wheelWindow.Show();
			if (!Win32Interop.NativeSetWindowPos(num, new IntPtr(-1), bounds.X + (bounds.Width - 275) / 2, bounds.Y + (bounds.Height - 125) / 2, 275, 125, 16u))
			{
				wheelWindow.Close();
				return null;
			}
			return wheelWindow;
		}

		internal void Select(int value)
		{
			string[] array = (_english ? new string[4] { "↑ Quick panel", "→ MaxTool", "↓ Toggle touch areas", "← Cancel" } : new string[4] { "↑ 快捷侧栏", "→ MaxTool 主窗口", "↓ 双触区域", "← 取消" });
			_state.Text = (_english ? "Use the selected stick · release the key to confirm" : "拨所选手柄摇杆，松开快捷键确认") + "\n" + ((value >= 0) ? array[value] : (_english ? "Centered · cancel" : "回中 · 取消"));
		}
	}

	private const int HotkeyId = 20956;

	private const int HotkeyMessage = 786;

	private const uint Chord = 3u;

	private readonly HwndSource _messages;

	private readonly DispatcherTimer _timer;

	private readonly Dispatcher _dispatcher;

	private readonly Func<nint, bool> _verifyOwner;

	private readonly Action<int> _runRoute;

	private readonly bool _padsMode;

	private readonly bool _english;

	private bool _pointer;

	private readonly int _vk;

	private readonly int _slot;

	private readonly int _width;

	private readonly int _opacity;

	private long _expires;

	private bool _registered;

	private bool _disposed;

	private nint _owner;

	private long _pressed;

	private long _nextProof;

	private WheelWindow? _wheel;

	private LocalTouchOverlay? _pads;

	public bool IsDisposed => _disposed;

	private GameCompanion(Dispatcher dispatcher, int virtualKey, int slot, int width, int opacity, bool padsMode, bool english, Func<nint, bool> verifyOwner, Action<int> runRoute)
	{
		_dispatcher = dispatcher;
		_vk = virtualKey;
		_slot = slot;
		_width = width;
		_opacity = opacity;
		_padsMode = padsMode;
		_english = english;
		_verifyOwner = verifyOwner;
		_runRoute = runRoute;
		_expires = Environment.TickCount64 + 30000;
		HwndSourceParameters parameters = new HwndSourceParameters("MaxTool.GameCompanion.Hotkey")
		{
			ParentWindow = new IntPtr(-3),
			WindowStyle = 0,
			ExtendedWindowStyle = 134217728
		};
		_messages = new HwndSource(parameters);
		_messages.AddHook(WndProc);
		_timer = new DispatcherTimer(DispatcherPriority.Input, dispatcher)
		{
			Interval = TimeSpan.FromMilliseconds(25.0)
		};
		_timer.Tick += Poll;
	}

	internal static GameCompanion? TryArm(Dispatcher dispatcher, int virtualKey, int slot, int width, int opacity, bool padsMode, bool english, Func<nint, bool> verifyOwner, Action<int> runRoute, bool pointer = false)
	{
		bool flag = ((virtualKey < 112 || virtualKey > 135) ? true : false);
		if (!flag)
		{
			flag = ((slot < 0 || slot > 3) ? true : false);
		}
		bool flag2 = flag;
		if (!flag2)
		{
			flag2 = ((width < 12 || width > 24) ? true : false);
		}
		bool flag3 = flag2;
		if (!flag3)
		{
			flag3 = ((opacity < 20 || opacity > 85) ? true : false);
		}
		if (flag3)
		{
			return null;
		}
		GameCompanion gameCompanion = new GameCompanion(dispatcher, virtualKey, slot, width, opacity, padsMode, english, verifyOwner, runRoute)
		{
			_pointer = pointer
		};
		gameCompanion._registered = Win32Interop.NativeRegisterHotKey(gameCompanion._messages.Handle, 20956, 16387u, (uint)virtualKey);
		if (!gameCompanion._registered)
		{
			gameCompanion.Dispose();
			return null;
		}
		gameCompanion._timer.Start();
		return gameCompanion;
	}

	private nint WndProc(nint hwnd, int message, nint id, nint chord, ref bool handled)
	{
		nint num = chord;
		long num2 = ((IntPtr)num).ToInt64();
		if (message == 786)
		{
			num = id;
			if (((IntPtr)num).ToInt64() == 20956 && ((num2 >> 16) & 0xFFFF) == _vk && (num2 & 0xF) == 3)
			{
				handled = true;
				if (Down(_vk) && ModifiersDown())
				{
					Trigger();
				}
				return 0;
			}
		}
		return 0;
	}

	internal bool Trigger()
	{
		if (_disposed || Environment.TickCount64 >= _expires)
		{
			Dispose();
			return false;
		}
		nint num = Win32Interop.NativeGetForegroundWindow();
		if (num == 0 || (_owner != 0 && _owner != num) || !_verifyOwner(num))
		{
			return false;
		}
		if (_owner == 0)
		{
			_expires = Environment.TickCount64 + 600000;
		}
		_owner = num;
		_nextProof = Environment.TickCount64 + 180;
		if (_padsMode)
		{
			LocalTouchOverlay? pads = _pads;
			if (pads != null && !pads.IsClosed)
			{
				Dispose();
				return true;
			}
			_pads = LocalTouchOverlay.TryOpenTarget(num, _dispatcher, _width, _opacity, _english, () => FastScope() && _verifyOwner(_owner), null, _pointer);
			return _pads != null;
		}
		if (_pressed == 0L && XInputInterop.TryReadCompanionStick(_slot, out var _, out var _))
		{
			_pressed = Environment.TickCount64;
			return true;
		}
		return false;
	}

	private bool FastScope()
	{
		if (!_disposed && _owner != 0 && _owner == Win32Interop.NativeGetForegroundWindow())
		{
			return Win32Interop.NativeIsWindowVisible(_owner);
		}
		return false;
	}

	private void Poll(object? sender, EventArgs e)
	{
		long tickCount = Environment.TickCount64;
		if (tickCount >= _expires || Down(27))
		{
			Dispose();
		}
		else
		{
			if (_owner == 0)
			{
				return;
			}
			if (FastScope())
			{
				LocalTouchOverlay? pads = _pads;
				if (pads == null || !pads.IsClosed)
				{
					if (tickCount >= _nextProof)
					{
						if (!_verifyOwner(_owner))
						{
							Dispose();
							return;
						}
						_nextProof = tickCount + 180;
					}
					if (_pressed == 0L)
					{
						return;
					}
					if (!XInputInterop.TryReadCompanionStick(_slot, out var x, out var y) || tickCount - _pressed >= 5000)
					{
						Dispose();
						return;
					}
					bool flag = Down(_vk);
					if (flag && !ModifiersDown())
					{
						Dispose();
						return;
					}
					int num = Direction(x, y);
					if (!flag)
					{
						if (_wheel == null)
						{
							_pressed = 0L;
							return;
						}
						bool num2 = num >= 0 && FastScope() && _verifyOwner(_owner);
						Dispose();
						if (num2)
						{
							_runRoute(num);
						}
					}
					else
					{
						if (tickCount - _pressed < 300)
						{
							return;
						}
						if (_wheel == null)
						{
							_wheel = WheelWindow.Open(_owner, _english);
							if (_wheel == null)
							{
								Dispose();
								return;
							}
						}
						_wheel.Select(num);
					}
					return;
				}
			}
			Dispose();
		}
	}

	private static bool Down(int key)
	{
		return (Win32Interop.NativeGetAsyncKeyState(key) & 0x8000) != 0;
	}

	private static bool ModifiersDown()
	{
		if (Down(17) && Down(18) && !Down(16) && !Down(91))
		{
			return !Down(92);
		}
		return false;
	}

	internal static int Direction(double x, double y)
	{
		if (!double.IsFinite(x) || !double.IsFinite(y) || x * x + y * y <= 0.18)
		{
			return -1;
		}
		if (!(Math.Abs(x) >= Math.Abs(y)))
		{
			if (!(y > 0.0))
			{
				return 0;
			}
			return 2;
		}
		if (!(x > 0.0))
		{
			return 3;
		}
		return 1;
	}

	public void Dispose()
	{
		if (_disposed)
		{
			return;
		}
		_disposed = true;
		_timer.Stop();
		_timer.Tick -= Poll;
		if (_registered)
		{
			Win32Interop.NativeUnregisterHotKey(_messages.Handle, 20956);
		}
		_registered = false;
		_pressed = 0L;
		LocalTouchOverlay? pads = _pads;
		WheelWindow? wheel = _wheel;
		_pads = null;
		_wheel = null;
		try
		{
			pads?.Dispose();
		}
		finally
		{
			try
			{
				wheel?.Close();
			}
			finally
			{
				_messages.RemoveHook(WndProc);
				_dispatcher.BeginInvoke(new Action(_messages.Dispose));
			}
		}
	}
}
