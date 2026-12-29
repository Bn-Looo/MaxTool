using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using MaxTool.App.Native;
using MaxTool.Core.Services;

namespace MaxTool.App;

internal sealed class LocalTouchOverlay : IDisposable
{
	private sealed class PadWindow : Window
	{
		private const int MouseOwner = int.MinValue;

		private const int MouseActivateMessage = 33;

		private readonly LocalTouchPadContact _state = new LocalTouchPadContact();

		private readonly Canvas _surface = new Canvas();

		private readonly Ellipse _marker = new Ellipse
		{
			Width = 14.0,
			Height = 14.0,
			Stroke = Brushes.White,
			StrokeThickness = 2.0,
			IsHitTestVisible = false
		};

		private HwndSource? _source;

		public PadWindow(string title, string closeLabel, Brush brush, Action stop, Action<Vector>? motion)
		{
			Action stop2 = stop;
			Action<Vector>? motion2 = motion;
			base.Title = title;
			base.Width = 180.0;
			base.Height = 145.0;
			base.ShowActivated = false;
			base.ShowInTaskbar = false;
			base.AllowsTransparency = true;
			base.WindowStyle = WindowStyle.None;
			base.ResizeMode = ResizeMode.NoResize;
			base.WindowStartupLocation = WindowStartupLocation.Manual;
			base.Background = Brushes.Transparent;
			base.Focusable = false;
			DockPanel dockPanel = new DockPanel
			{
				Background = Brushes.Transparent
			};
			Button button = new Button
			{
				Content = closeLabel,
				Focusable = false,
				Padding = new Thickness(4.0, 2.0, 4.0, 2.0)
			};
			button.Click += delegate
			{
				stop2();
			};
			DockPanel.SetDock(button, Dock.Top);
			dockPanel.Children.Add(button);
			_surface.Background = brush;
			_surface.Children.Add(new TextBlock
			{
				Text = title,
				Foreground = Brushes.White,
				Margin = new Thickness(5.0),
				IsHitTestVisible = false
			});
			_surface.Children.Add(_marker);
			_surface.SizeChanged += delegate
			{
				Draw();
			};
			dockPanel.Children.Add(_surface);
			base.Content = dockPanel;
			Point last = default(Point);
			_surface.TouchDown += delegate(object? _, TouchEventArgs e)
			{
				Point position2 = e.GetTouchPoint(_surface).Position;
				if (!Begin(e.TouchDevice.Id, position2))
				{
					e.Handled = true;
				}
				else
				{
					last = position2;
					if (!e.TouchDevice.Capture(_surface))
					{
						_state.Neutral();
					}
					Draw();
					e.Handled = true;
				}
			};
			_surface.TouchMove += delegate(object? _, TouchEventArgs e)
			{
				Point position = e.GetTouchPoint(_surface).Position;
				if (e.TouchDevice.Captured == _surface && Move(e.TouchDevice.Id, position))
				{
					motion2?.Invoke(position - last);
					last = position;
				}
				e.Handled = true;
			};
			_surface.TouchUp += delegate(object? _, TouchEventArgs e)
			{
				if (_state.Release(e.TouchDevice.Id))
				{
					if (e.TouchDevice.Captured == _surface)
					{
						e.TouchDevice.Capture(null);
					}
					Draw();
				}
				e.Handled = true;
			};
			_surface.LostTouchCapture += delegate(object? _, TouchEventArgs e)
			{
				if (_state.Release(e.TouchDevice.Id))
				{
					Draw();
				}
			};
			_surface.MouseLeftButtonDown += delegate(object _, MouseButtonEventArgs e)
			{
				if (e.StylusDevice == null && Begin(int.MinValue, e.GetPosition(_surface)))
				{
					if (!_surface.CaptureMouse())
					{
						_state.Neutral();
					}
					Draw();
					e.Handled = true;
				}
			};
			_surface.MouseMove += delegate(object _, MouseEventArgs e)
			{
				if (e.StylusDevice == null)
				{
					if (e.LeftButton != MouseButtonState.Pressed)
					{
						if (_state.Release(int.MinValue))
						{
							_surface.ReleaseMouseCapture();
							Draw();
						}
					}
					else if (Move(int.MinValue, e.GetPosition(_surface)))
					{
						e.Handled = true;
					}
				}
			};
			_surface.MouseLeftButtonUp += delegate(object _, MouseButtonEventArgs e)
			{
				if (_state.Release(int.MinValue))
				{
					_surface.ReleaseMouseCapture();
					Draw();
					e.Handled = true;
				}
			};
			_surface.LostMouseCapture += delegate
			{
				if (_state.Release(int.MinValue))
				{
					Draw();
				}
			};
		}

		private bool Begin(int id, Point p)
		{
			if (_surface.ActualWidth > 0.0 && _surface.ActualHeight > 0.0)
			{
				return _state.TryBegin(id, 2.0 * p.X / _surface.ActualWidth - 1.0, 2.0 * p.Y / _surface.ActualHeight - 1.0);
			}
			return false;
		}

		private bool Move(int id, Point p)
		{
			if (_surface.ActualWidth <= 0.0 || _surface.ActualHeight <= 0.0 || !_state.TryMove(id, 2.0 * p.X / _surface.ActualWidth - 1.0, 2.0 * p.Y / _surface.ActualHeight - 1.0))
			{
				return false;
			}
			Draw();
			return true;
		}

		private void Draw()
		{
			Canvas.SetLeft(_marker, (0.5 + 0.44 * _state.X) * _surface.ActualWidth - _marker.Width / 2.0);
			Canvas.SetTop(_marker, (0.5 + 0.44 * _state.Y) * _surface.ActualHeight - _marker.Height / 2.0);
		}

		public void ReleaseInput()
		{
			_state.Neutral();
			_surface.ReleaseAllTouchCaptures();
			if (_surface.IsMouseCaptured)
			{
				_surface.ReleaseMouseCapture();
			}
			Draw();
		}

		protected override void OnSourceInitialized(EventArgs e)
		{
			base.OnSourceInitialized(e);
			nint handle = new WindowInteropHelper(this).Handle;
			_source = HwndSource.FromHwnd(handle);
			_source?.AddHook(WindowProc);
			Win32Interop.ApplyNoActivateOverlayStyle(handle);
		}

		public bool TryShowAt(LocalPadBounds bounds)
		{
			nint num = new WindowInteropHelper(this).EnsureHandle();
			if (num == 0 || !Win32Interop.NativeSetWindowPos(num, new IntPtr(-1), bounds.X, bounds.Y, bounds.Width, bounds.Height, 16u))
			{
				return false;
			}
			Show();
			if (Win32Interop.NativeSetWindowPos(num, new IntPtr(-1), bounds.X, bounds.Y, bounds.Width, bounds.Height, 16u) && TryGetBounds(num, out var bounds2))
			{
				return bounds2 == bounds;
			}
			return false;
		}

		private static nint WindowProc(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
		{
			if (message != 33)
			{
				return 0;
			}
			handled = true;
			return 3;
		}

		protected override void OnClosed(EventArgs e)
		{
			_source?.RemoveHook(WindowProc);
			_source = null;
			base.OnClosed(e);
		}
	}

	private readonly Window? _owner;

	private readonly Func<bool> _stillAuthorized;

	private readonly nint _ownerHwnd;

	private readonly LocalPadBounds _ownerBounds;

	private readonly PadWindow _left;

	private readonly PadWindow _right;

	private readonly DispatcherTimer _poll;

	private bool _closed;

	private bool _escWasDown;

	public bool IsClosed => _closed;

	private LocalTouchOverlay(Window? owner, Dispatcher dispatcher, nint hwnd, LocalPadBounds ownerBounds, int opacity, bool english, Func<bool> stillAuthorized, bool pointer)
	{
		Func<bool> stillAuthorized2 = stillAuthorized;
		LocalTouchOverlay localTouchOverlay = this;
		_owner = owner;
		_stillAuthorized = stillAuthorized2;
		_ownerHwnd = hwnd;
		_ownerBounds = ownerBounds;
		SolidColorBrush brush = new SolidColorBrush(Color.FromArgb((byte)(opacity * 255 / 100), 20, 63, 103));
		double scroll = 0.0;
		_left = new PadWindow(english ? "Left touchpad" : "左触摸板", english ? "Close both" : "关闭两侧", brush, Dispose, pointer ? new Action<Vector>(Wheel) : null);
		_right = new PadWindow(english ? "Right touchpad" : "右触摸板", english ? "Esc stops" : "Esc 急停", brush, Dispose, pointer ? new Action<Vector>(Pointer) : null);
		if (owner != null)
		{
			_left.Owner = owner;
			_right.Owner = owner;
		}
		_poll = new DispatcherTimer(DispatcherPriority.Input, dispatcher)
		{
			Interval = TimeSpan.FromMilliseconds(30.0)
		};
		_poll.Tick += Poll;
		_escWasDown = IsEscDown();
		bool Authorized()
		{
			if (pointer && !localTouchOverlay._closed && !IsEscDown() && Win32Interop.NativeGetForegroundWindow() == hwnd)
			{
				return stillAuthorized2();
			}
			return false;
		}
		void Pointer(Vector delta)
		{
			if (Authorized())
			{
				Win32Interop.SendMouseMove((int)Math.Round(Math.Clamp(delta.X, -60.0, 60.0)), (int)Math.Round(Math.Clamp(delta.Y, -60.0, 60.0)));
			}
		}
		void Wheel(Vector delta)
		{
			if (Authorized())
			{
				scroll += Math.Clamp(delta.Y, -48.0, 48.0);
				if (!(Math.Abs(scroll) < 24.0))
				{
					Win32Interop.SendMouseWheel(-Math.Sign(scroll) * 120);
					scroll = 0.0;
				}
			}
		}
	}

	public static LocalTouchOverlay? TryOpen(Window owner, int width, int opacity, bool english)
	{
		Window owner2 = owner;
		if (opacity < 20 || opacity > 85 || false || !owner2.IsVisible || owner2.WindowState == WindowState.Minimized)
		{
			return null;
		}
		return TryOpenTarget(new WindowInteropHelper(owner2).Handle, owner2.Dispatcher, width, opacity, english, () => owner2.IsVisible, owner2);
	}

	internal static LocalTouchOverlay? TryOpenTarget(nint hwnd, Dispatcher dispatcher, int width, int opacity, bool english, Func<bool> stillAuthorized, Window? owner = null, bool pointer = false)
	{
		if (opacity < 20 || opacity > 85 || false || hwnd == 0 || !stillAuthorized() || !Win32Interop.IsWindowOrChildForeground(hwnd) || !TryGetBounds(hwnd, out var bounds) || !LocalTouchPadGeometry.TryLayout(bounds, width, out var left, out var right))
		{
			return null;
		}
		LocalTouchOverlay? localTouchOverlay = null;
		try
		{
			localTouchOverlay = new LocalTouchOverlay(owner, dispatcher, hwnd, bounds, opacity, english, stillAuthorized, pointer && owner == null);
			if (!localTouchOverlay._left.TryShowAt(left) || !localTouchOverlay._right.TryShowAt(right) || !stillAuthorized() || !Win32Interop.IsWindowOrChildForeground(hwnd))
			{
				localTouchOverlay.Dispose();
				return null;
			}
			if (owner != null)
			{
				owner.Deactivated += localTouchOverlay.OwnerDeactivated;
				owner.IsVisibleChanged += localTouchOverlay.OwnerVisibilityChanged;
				owner.Closing += localTouchOverlay.OwnerClosing;
				owner.LocationChanged += localTouchOverlay.OwnerDeactivated;
				owner.SizeChanged += localTouchOverlay.OwnerSizeChanged;
			}
			localTouchOverlay._poll.Start();
			return localTouchOverlay;
		}
		catch (InvalidOperationException)
		{
			localTouchOverlay?.Dispose();
			return null;
		}
	}

	internal static bool TryGetBounds(nint hwnd, out LocalPadBounds bounds)
	{
		bounds = default(LocalPadBounds);
		if (!Win32Interop.NativeGetWindowRect(hwnd, out var rect))
		{
			return false;
		}
		bounds = new LocalPadBounds(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
		return true;
	}

	private static bool IsEscDown()
	{
		return (Win32Interop.NativeGetAsyncKeyState(27) & 0x8000) != 0;
	}

	private void Poll(object? sender, EventArgs e)
	{
		if (!Win32Interop.IsWindowOrChildForeground(_ownerHwnd) || !_stillAuthorized() || !TryGetBounds(_ownerHwnd, out var bounds) || bounds != _ownerBounds)
		{
			Dispose();
			return;
		}
		bool flag = IsEscDown();
		if (flag && !_escWasDown)
		{
			Dispose();
		}
		else
		{
			_escWasDown = flag;
		}
	}

	private void OwnerDeactivated(object? sender, EventArgs e)
	{
		Dispose();
	}

	private void OwnerVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
	{
		Dispose();
	}

	private void OwnerClosing(object? sender, CancelEventArgs e)
	{
		Dispose();
	}

	private void OwnerSizeChanged(object sender, SizeChangedEventArgs e)
	{
		Dispose();
	}

	public void Dispose()
	{
		if (!_closed)
		{
			_closed = true;
			_poll.Stop();
			_poll.Tick -= Poll;
			if (_owner != null)
			{
				_owner.Deactivated -= OwnerDeactivated;
				_owner.IsVisibleChanged -= OwnerVisibilityChanged;
				_owner.Closing -= OwnerClosing;
				_owner.LocationChanged -= OwnerDeactivated;
				_owner.SizeChanged -= OwnerSizeChanged;
			}
			_left.ReleaseInput();
			_right.ReleaseInput();
			_left.Close();
			_right.Close();
		}
	}
}
