using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using MaxTool.App.Native;

namespace MaxTool.App;

internal sealed class GlobalWheelOverlay : Window
{
	private sealed class SliceVisual
	{
		public required Path Wedge { get; init; }

		public required Path AccentArc { get; init; }

		public required TextBlock GlyphText { get; init; }

		public required TextBlock LabelText { get; init; }

		public required string ActionId { get; init; }

		public required string FullLabel { get; init; }
	}

	private const double WheelSize = 440.0;

	private const double Center = 220.0;

	private const double OuterRadius = 198.0;

	private const double InnerRadius = 68.0;

	private const double LabelRadius = 136.0;

	private const int MouseActivateMessage = 33;

	private static readonly Dictionary<string, (string ShortLabel, string FullLabel, string Glyph)> ActionCatalog = new Dictionary<string, (string, string, string)>(StringComparer.OrdinalIgnoreCase)
	{
		["qam"] = ("快捷侧栏", "呼出快捷侧栏", "☰"),
		["console"] = ("主界面", "打开 / 隐藏主界面", "◈"),
		["osd"] = ("切换监控", "循环切换监控悬浮窗", "▤"),
		["monitor"] = ("开关监控", "快速开关监控悬浮窗", "◉"),
		["screenshot"] = ("一键截图", "游戏内静默截图", "◎"),
		["tdp_up"] = ("功耗 +", "提高功耗上限", "▲"),
		["tdp_down"] = ("功耗 −", "降低功耗上限", "▼"),
		["insert"] = ("超分菜单", "向游戏发 Insert 菜单", "⌘"),
		["rsr"] = ("RSR 超分", "切换 AMD RSR 超分", "❖"),
		["memory_clean"] = ("清理内存", "执行一次内存清理", "✦"),
		["touchpad"] = ("虚拟手柄", "开关全局屏幕虚拟手柄", "⊞"),
		["mouse_mode"] = ("手柄鼠标", "切换手柄桌面鼠标模式", "➤"),
		["big_picture"] = ("MaxTool大屏", "进入 MaxTool 大屏游戏库", "▣"),
		["steam_big"] = ("Steam 大屏", "打开 Steam 大屏模式", "⬡"),
		[""] = ("未分配", "未分配动作", "·")
	};

	private readonly Canvas _canvas = new Canvas
	{
		Width = 440.0,
		Height = 440.0,
		Background = Brushes.Transparent
	};

	private readonly List<SliceVisual> _slices = new List<SliceVisual>();

	private readonly Ellipse _hubCircle;

	private readonly TextBlock _hubTitle;

	private readonly TextBlock _hubSub;

	private readonly Ellipse _pointerDot;

	private readonly Action<string> _onExecute;

	private readonly Action<int, int>? _onPositionChanged;

	private readonly Action _onClosedCallback;

	private readonly bool _interactiveMode;

	private readonly string _comboHint;

	private readonly DispatcherTimer? _keyTimer;

	private HwndSource? _source;

	private int _selectedIndex = -1;

	private bool _closing;

	private int _posXPermille = 500;

	private int _posYPermille = 500;

	private double _monX;

	private double _monY;

	private double _monW = 1920.0;

	private double _monH = 1080.0;

	private bool _pointerDownOnHub;

	private bool _draggingPosition;

	private Point _dragStartScreen;

	private double _dragStartLeft;

	private double _dragStartTop;

	private DispatcherTimer? _longPressTimer;

	private bool _gamepadPositionDirty;

	private readonly HashSet<int> _prevKeysDown = new HashSet<int>();

	public int SelectedIndex => _selectedIndex;

	public GlobalWheelOverlay(IReadOnlyList<string> slotActions, int sliceCount, int posXPermille, int posYPermille, string comboHint, bool interactiveMode, Action<string> onExecute, Action<int, int>? onPositionChanged, Action onClosedCallback)
	{
		_interactiveMode = interactiveMode;
		_posXPermille = Math.Clamp(posXPermille, 100, 900);
		_posYPermille = Math.Clamp(posYPermille, 100, 900);
		_comboHint = (string.IsNullOrWhiteSpace(comboHint) ? "摇杆/键鼠选择 · 长按中心拖位置" : comboHint);
		_onExecute = onExecute;
		_onPositionChanged = onPositionChanged;
		_onClosedCallback = onClosedCallback;
		base.Title = "MaxTool · Global Wheel";
		base.Width = 440.0;
		base.Height = 440.0;
		base.ShowActivated = false;
		base.ShowInTaskbar = false;
		base.Topmost = true;
		base.WindowStyle = WindowStyle.None;
		base.AllowsTransparency = true;
		base.ResizeMode = ResizeMode.NoResize;
		base.WindowStartupLocation = WindowStartupLocation.Manual;
		base.Background = Brushes.Transparent;
		base.Focusable = false;
		base.IsHitTestVisible = true;
		int num = ((sliceCount == 4) ? 4 : 8);
		string[] array = new string[num];
		for (int i = 0; i < num; i++)
		{
			string text = ((i < slotActions.Count) ? (slotActions[i] ?? string.Empty).Trim() : string.Empty);
			array[i] = (ActionCatalog.ContainsKey(text) ? text : string.Empty);
		}
		Ellipse ellipse = new Ellipse
		{
			Width = 416.0,
			Height = 416.0,
			Fill = new SolidColorBrush(Color.FromArgb(232, 8, 17, 30)),
			Stroke = new SolidColorBrush(Color.FromArgb(138, 72, 186, 248)),
			StrokeThickness = 1.6,
			Effect = new DropShadowEffect
			{
				Color = Colors.Black,
				BlurRadius = 26.0,
				ShadowDepth = 0.0,
				Opacity = 0.75
			}
		};
		Canvas.SetLeft(ellipse, 12.0);
		Canvas.SetTop(ellipse, 12.0);
		WireLongPressDrag(ellipse, clickClosesWhenNotDragged: false);
		_canvas.Children.Add(ellipse);
		double num2 = 360.0 / (double)num;
		double num3 = ((num == 4) ? 2.6 : 2.0);
		for (int j = 0; j < num; j++)
		{
			double num4 = -90.0 + (double)j * num2;
			double num5 = num4 - num2 / 2.0 + num3 / 2.0;
			double num6 = num4 + num2 / 2.0 - num3 / 2.0;
			(string, string, string) value;
			(string, string, string) tuple = (ActionCatalog.TryGetValue(array[j], out value) ? value : ActionCatalog[""]);
			Path path = new Path
			{
				Data = BuildAnnularSector(220.0, 220.0, 73.0, 196.0, num5, num6),
				Fill = new SolidColorBrush(Color.FromArgb(198, 15, 31, 52)),
				Stroke = new SolidColorBrush(Color.FromArgb(74, 130, 194, 244)),
				StrokeThickness = 1.0,
				Cursor = Cursors.Hand
			};
			Path path2 = new Path
			{
				Data = BuildArcPath(220.0, 220.0, 197.0, num5 + 1.5, num6 - 1.5),
				Stroke = new SolidColorBrush(Color.FromArgb(0, 76, 206, byte.MaxValue)),
				StrokeThickness = 3.5,
				StrokeStartLineCap = PenLineCap.Round,
				StrokeEndLineCap = PenLineCap.Round,
				IsHitTestVisible = false
			};
			double num7 = num4 * Math.PI / 180.0;
			double num8 = 220.0 + Math.Cos(num7) * 136.0;
			double num9 = 220.0 + Math.Sin(num7) * 136.0;
			TextBlock textBlock = new TextBlock
			{
				Text = tuple.Item3,
				FontSize = ((num == 4) ? 21 : 17),
				FontWeight = FontWeights.SemiBold,
				Foreground = new SolidColorBrush(Color.FromRgb(145, 215, 252)),
				TextAlignment = TextAlignment.Center,
				Width = 92.0,
				IsHitTestVisible = false
			};
			Canvas.SetLeft(textBlock, num8 - 46.0);
			Canvas.SetTop(textBlock, num9 - 23.0);
			TextBlock textBlock2 = new TextBlock
			{
				Text = $"{j + 1}·{tuple.Item1}",
				FontSize = ((num == 4) ? 13.0 : 11.5),
				FontWeight = FontWeights.SemiBold,
				Foreground = new SolidColorBrush(Color.FromRgb(230, 242, 252)),
				TextAlignment = TextAlignment.Center,
				Width = 96.0,
				IsHitTestVisible = false
			};
			Canvas.SetLeft(textBlock2, num8 - 48.0);
			Canvas.SetTop(textBlock2, num9 + 2.0);
			int sliceIndex = j;
			path.MouseEnter += delegate
			{
				if (!_draggingPosition)
				{
					SelectIndex(sliceIndex);
				}
			};
			path.MouseLeftButtonUp += delegate(object _, MouseButtonEventArgs e)
			{
				if (!_draggingPosition)
				{
					e.Handled = true;
					CommitAndClose(sliceIndex);
				}
			};
			path.TouchDown += delegate(object? _, TouchEventArgs e)
			{
				if (!_draggingPosition)
				{
					e.Handled = true;
					SelectIndex(sliceIndex);
				}
			};
			path.TouchUp += delegate(object? _, TouchEventArgs e)
			{
				if (!_draggingPosition)
				{
					e.Handled = true;
					CommitAndClose(sliceIndex);
				}
			};
			_canvas.Children.Add(path);
			_canvas.Children.Add(path2);
			_canvas.Children.Add(textBlock);
			_canvas.Children.Add(textBlock2);
			_slices.Add(new SliceVisual
			{
				Wedge = path,
				AccentArc = path2,
				GlyphText = textBlock,
				LabelText = textBlock2,
				ActionId = array[j],
				FullLabel = tuple.Item2
			});
		}
		_hubCircle = new Ellipse
		{
			Width = 136.0,
			Height = 136.0,
			Fill = new SolidColorBrush(Color.FromArgb(245, 11, 22, 38)),
			Stroke = new SolidColorBrush(Color.FromArgb(175, 88, 198, 252)),
			StrokeThickness = 1.7,
			Cursor = Cursors.Hand,
			ToolTip = "短按取消关闭 · 长按拖动轮盘位置"
		};
		Canvas.SetLeft(_hubCircle, 152.0);
		Canvas.SetTop(_hubCircle, 152.0);
		_hubCircle.MouseEnter += delegate
		{
			if (!_draggingPosition)
			{
				SelectIndex(-1);
			}
		};
		WireLongPressDrag(_hubCircle, clickClosesWhenNotDragged: true);
		_canvas.Children.Add(_hubCircle);
		_pointerDot = new Ellipse
		{
			Width = 10.0,
			Height = 10.0,
			Fill = new SolidColorBrush(Color.FromRgb(76, 210, byte.MaxValue)),
			Visibility = Visibility.Hidden,
			IsHitTestVisible = false
		};
		_canvas.Children.Add(_pointerDot);
		_hubTitle = new TextBlock
		{
			Text = "快捷轮盘",
			Width = 122.0,
			TextAlignment = TextAlignment.Center,
			TextWrapping = TextWrapping.Wrap,
			FontSize = 14.0,
			FontWeight = FontWeights.Bold,
			Foreground = Brushes.White,
			IsHitTestVisible = false
		};
		Canvas.SetLeft(_hubTitle, 159.0);
		Canvas.SetTop(_hubTitle, 196.0);
		_canvas.Children.Add(_hubTitle);
		_hubSub = new TextBlock
		{
			Text = "长按中心可拖位置",
			Width = 124.0,
			TextAlignment = TextAlignment.Center,
			TextWrapping = TextWrapping.Wrap,
			FontSize = 9.8,
			Foreground = new SolidColorBrush(Color.FromRgb(152, 186, 216)),
			IsHitTestVisible = false
		};
		Canvas.SetLeft(_hubSub, 158.0);
		Canvas.SetTop(_hubSub, 222.0);
		_canvas.Children.Add(_hubSub);
		base.Content = new System.Windows.Controls.Viewbox { Stretch=System.Windows.Media.Stretch.Uniform, Child=_canvas };
		SelectIndex(-1);
		if (_interactiveMode)
		{
			SeedHeldKeys();
			_keyTimer = new DispatcherTimer(DispatcherPriority.Input, base.Dispatcher)
			{
				Interval = TimeSpan.FromMilliseconds(28.0)
			};
			_keyTimer.Tick += PollInteractiveKeys;
			_keyTimer.Start();
		}
	}

	private void WireLongPressDrag(UIElement target, bool clickClosesWhenNotDragged)
	{
		UIElement target2 = target;
		target2.MouseLeftButtonDown += delegate(object _, MouseButtonEventArgs e)
		{
			if (e.StylusDevice == null)
			{
				e.Handled = true;
				BeginPotentialDrag(PointToScreenDips(e.GetPosition(this)), target2, isTouch: false);
			}
		};
		target2.MouseMove += delegate(object _, MouseEventArgs e)
		{
			if (_pointerDownOnHub && e.StylusDevice == null)
			{
				Point point2 = PointToScreenDips(e.GetPosition(this));
				if (!_draggingPosition && (point2 - _dragStartScreen).Length >= 10.0)
				{
					EnterDragMode();
				}
				if (_draggingPosition)
				{
					MoveWheelTo(_dragStartLeft + (point2.X - _dragStartScreen.X), _dragStartTop + (point2.Y - _dragStartScreen.Y));
				}
			}
		};
		target2.MouseLeftButtonUp += delegate(object _, MouseButtonEventArgs e)
		{
			if (_pointerDownOnHub && e.StylusDevice == null)
			{
				e.Handled = true;
				bool draggingPosition2 = _draggingPosition;
				EndDrag(target2, isTouch: false);
				if (!draggingPosition2 && clickClosesWhenNotDragged)
				{
					CloseWithoutAction();
				}
			}
		};
		target2.TouchDown += delegate(object? _, TouchEventArgs e)
		{
			e.Handled = true;
			e.TouchDevice.Capture(target2);
			BeginPotentialDrag(PointToScreenDips(e.GetTouchPoint(this).Position), target2, isTouch: true);
		};
		target2.TouchMove += delegate(object? _, TouchEventArgs e)
		{
			if (_pointerDownOnHub)
			{
				Point point = PointToScreenDips(e.GetTouchPoint(this).Position);
				if (!_draggingPosition && (point - _dragStartScreen).Length >= 12.0)
				{
					EnterDragMode();
				}
				if (_draggingPosition)
				{
					MoveWheelTo(_dragStartLeft + (point.X - _dragStartScreen.X), _dragStartTop + (point.Y - _dragStartScreen.Y));
				}
				e.Handled = true;
			}
		};
		target2.TouchUp += delegate(object? _, TouchEventArgs e)
		{
			if (_pointerDownOnHub)
			{
				e.Handled = true;
				if (e.TouchDevice.Captured == target2)
				{
					e.TouchDevice.Capture(null);
				}
				bool draggingPosition = _draggingPosition;
				EndDrag(target2, isTouch: true);
				if (!draggingPosition && clickClosesWhenNotDragged)
				{
					CloseWithoutAction();
				}
			}
		};
	}

	private Point PointToScreenDips(Point localDip)
	{
		return new Point(base.Left + localDip.X, base.Top + localDip.Y);
	}

	private void BeginPotentialDrag(Point screenDip, UIElement target, bool isTouch)
	{
		_pointerDownOnHub = true;
		_draggingPosition = false;
		_dragStartScreen = screenDip;
		_dragStartLeft = base.Left;
		_dragStartTop = base.Top;
		if (!isTouch)
		{
			target.CaptureMouse();
		}
		_longPressTimer?.Stop();
		_longPressTimer = new DispatcherTimer
		{
			Interval = TimeSpan.FromMilliseconds(240.0)
		};
		_longPressTimer.Tick += delegate
		{
			_longPressTimer?.Stop();
			if (_pointerDownOnHub && !_draggingPosition)
			{
				EnterDragMode();
			}
		};
		_longPressTimer.Start();
	}

	private void EnterDragMode()
	{
		_draggingPosition = true;
		_hubCircle.Cursor = Cursors.SizeAll;
		_hubCircle.Stroke = new SolidColorBrush(Color.FromRgb(110, 231, 183));
		_hubTitle.Text = "拖动位置";
		_hubSub.Text = "松手自动记住新位置";
	}

	private void MoveWheelTo(double nextLeft, double nextTop)
	{
		double num = _monX + 8.0;
		double max = Math.Max(num, _monX + _monW - base.Width - 8.0);
		double num2 = _monY + 8.0;
		double max2 = Math.Max(num2, _monY + _monH - base.Height - 8.0);
		base.Left = Math.Clamp(nextLeft, num, max);
		base.Top = Math.Clamp(nextTop, num2, max2);
	}

	private void EndDrag(UIElement target, bool isTouch)
	{
		_longPressTimer?.Stop();
		_pointerDownOnHub = false;
		if (!isTouch && target.IsMouseCaptured)
		{
			target.ReleaseMouseCapture();
		}
		_hubCircle.Cursor = Cursors.Hand;
		_hubCircle.Stroke = new SolidColorBrush(Color.FromArgb(175, 88, 198, 252));
		if (_draggingPosition)
		{
			_draggingPosition = false;
			PersistCurrentPosition();
			SelectIndex(_selectedIndex);
		}
	}

	private void PersistCurrentPosition()
	{
		double num = Math.Max(1.0, _monW - base.Width);
		double num2 = Math.Max(1.0, _monH - base.Height);
		_posXPermille = Math.Clamp((int)Math.Round((base.Left - _monX) / num * 1000.0), 50, 950);
		_posYPermille = Math.Clamp((int)Math.Round((base.Top - _monY) / num2 * 1000.0), 50, 950);
		_onPositionChanged?.Invoke(_posXPermille, _posYPermille);
	}

	public void ShowAtSavedPosition()
	{
		nint num = Win32Interop.NativeGetForegroundWindow();
		if (num != 0 && Win32Interop.TryGetMonitorGeometry(num, out var info, out var dpi))
		{
			double num2 = ((dpi != 0) ? ((double)dpi / 96.0) : 1.0);
			_monX = (double)info.rcMonitor.Left / num2;
			_monY = (double)info.rcMonitor.Top / num2;
			_monW = (double)(info.rcMonitor.Right - info.rcMonitor.Left) / num2;
			_monH = (double)(info.rcMonitor.Bottom - info.rcMonitor.Top) / num2;
		}
		else
		{
			_monX = 0.0;
			_monY = 0.0;
			_monW = SystemParameters.PrimaryScreenWidth;
			_monH = SystemParameters.PrimaryScreenHeight;
		}
		base.Width = base.Height = Math.Clamp(Math.Min(_monW,_monH)-16.0,1.0,WheelSize);
        double num3 = Math.Max(0.0, _monW - base.Width);
		double num4 = Math.Max(0.0, _monH - base.Height);
		base.Left = _monX + num3 * ((double)_posXPermille / 1000.0);
		base.Top = _monY + num4 * ((double)_posYPermille / 1000.0);
		Show();
	}

	public void UpdateFromStick(double stickX, double stickY, bool repositionHeld = false)
	{
		if (repositionHeld)
		{
			if (Math.Abs(stickX) > 0.15 || Math.Abs(stickY) > 0.15)
			{
				MoveWheelTo(base.Left + stickX * 14.0, base.Top - stickY * 14.0);
				_gamepadPositionDirty = true;
				_hubTitle.Text = "移动位置";
				_hubSub.Text = "松开 R3 固定位置";
			}
			return;
		}
		if (_gamepadPositionDirty)
		{
			_gamepadPositionDirty = false;
			PersistCurrentPosition();
		}
		double num = Math.Sqrt(stickX * stickX + stickY * stickY);
		if (!double.IsFinite(num) || num < 0.28)
		{
			_pointerDot.Visibility = Visibility.Hidden;
			SelectIndex(-1);
			return;
		}
		double num2 = Math.Atan2(0.0 - stickY, stickX);
		double num3;
		for (num3 = num2 * 180.0 / Math.PI + 90.0; num3 < 0.0; num3 += 360.0)
		{
		}
		while (num3 >= 360.0)
		{
			num3 -= 360.0;
		}
		int count = _slices.Count;
		double num4 = 360.0 / (double)count;
		int index = (int)Math.Floor((num3 + num4 / 2.0) / num4) % count;
		double num5 = 70.0;
		Canvas.SetLeft(_pointerDot, 220.0 + Math.Cos(num2) * num5 - 5.0);
		Canvas.SetTop(_pointerDot, 220.0 + Math.Sin(num2) * num5 - 5.0);
		_pointerDot.Visibility = Visibility.Visible;
		SelectIndex(index);
	}

	private void SeedHeldKeys()
	{
		int[] array = new int[19]
		{
			27, 13, 32, 37, 38, 39, 40, 87, 65, 83,
			68, 49, 50, 51, 52, 53, 54, 55, 56
		};
		foreach (int num in array)
		{
			if (((uint)Win32Interop.NativeGetAsyncKeyState(num) & 0x8000u) != 0)
			{
				_prevKeysDown.Add(num);
			}
		}
	}

	private bool WasJustPressed(int vk)
	{
		if (((uint)Win32Interop.NativeGetAsyncKeyState(vk) & 0x8000u) != 0)
		{
			return _prevKeysDown.Add(vk);
		}
		_prevKeysDown.Remove(vk);
		return false;
	}

	private void PollInteractiveKeys(object? sender, EventArgs e)
	{
		if (_closing)
		{
			return;
		}
		if (WasJustPressed(27))
		{
			CloseWithoutAction();
			return;
		}
		if (WasJustPressed(13) || WasJustPressed(32))
		{
			if (_selectedIndex >= 0)
			{
				CommitAndClose(_selectedIndex);
			}
			else
			{
				CloseWithoutAction();
			}
			return;
		}
		for (int i = 0; i < _slices.Count; i++)
		{
			if (WasJustPressed(49 + i))
			{
				SelectIndex(i);
				CommitAndClose(i);
				return;
			}
		}
		bool flag = ((uint)Win32Interop.NativeGetAsyncKeyState(38) & 0x8000u) != 0 || (Win32Interop.NativeGetAsyncKeyState(87) & 0x8000) != 0;
		bool flag2 = ((uint)Win32Interop.NativeGetAsyncKeyState(40) & 0x8000u) != 0 || (Win32Interop.NativeGetAsyncKeyState(83) & 0x8000) != 0;
		bool flag3 = ((uint)Win32Interop.NativeGetAsyncKeyState(37) & 0x8000u) != 0 || (Win32Interop.NativeGetAsyncKeyState(65) & 0x8000) != 0;
		bool flag4 = ((uint)Win32Interop.NativeGetAsyncKeyState(39) & 0x8000u) != 0 || (Win32Interop.NativeGetAsyncKeyState(68) & 0x8000) != 0;
		if ((Win32Interop.NativeGetAsyncKeyState(17) & 0x8000) == 0 && (Win32Interop.NativeGetAsyncKeyState(18) & 0x8000) == 0 && (flag || flag2 || flag3 || flag4))
		{
			double num = (flag4 ? 1 : 0) - (flag3 ? 1 : 0);
			double num2 = (flag ? 1 : 0) - (flag2 ? 1 : 0);
			if (num != 0.0 || num2 != 0.0)
			{
				UpdateFromStick(num, num2);
			}
		}
	}

	public void SelectIndex(int index)
	{
		if (index < -1 || index >= _slices.Count)
		{
			index = -1;
		}
		_selectedIndex = index;
		for (int i = 0; i < _slices.Count; i++)
		{
			bool flag = i == index;
			SliceVisual sliceVisual = _slices[i];
			sliceVisual.Wedge.Fill = new SolidColorBrush(flag ? Color.FromArgb(238, 17, 78, 124) : Color.FromArgb(198, 15, 31, 52));
			sliceVisual.Wedge.Stroke = new SolidColorBrush(flag ? Color.FromArgb(240, 88, 212, byte.MaxValue) : Color.FromArgb(74, 130, 194, 244));
			sliceVisual.Wedge.StrokeThickness = (flag ? 1.8 : 1.0);
			sliceVisual.AccentArc.Stroke = new SolidColorBrush(flag ? Color.FromArgb(byte.MaxValue, 86, 216, byte.MaxValue) : Color.FromArgb(0, 86, 216, byte.MaxValue));
			sliceVisual.GlyphText.Foreground = new SolidColorBrush(flag ? Colors.White : Color.FromRgb(145, 215, 252));
			sliceVisual.LabelText.Foreground = new SolidColorBrush(flag ? Colors.White : Color.FromRgb(220, 236, 250));
		}
		if (!_draggingPosition)
		{
			if (index >= 0 && index < _slices.Count)
			{
				SliceVisual sliceVisual2 = _slices[index];
				_hubTitle.Text = (string.IsNullOrEmpty(sliceVisual2.ActionId) ? "未分配" : sliceVisual2.FullLabel.Split(' ')[0]);
				_hubSub.Text = (string.IsNullOrEmpty(sliceVisual2.ActionId) ? "此方向暂未绑定" : (_interactiveMode ? "点击 / 回车执行" : sliceVisual2.FullLabel));
			}
			else
			{
				_hubTitle.Text = (_interactiveMode ? "快捷轮盘" : "取消");
				_hubSub.Text = (_interactiveMode ? "1-8/方向键 · 长按拖位置" : _comboHint);
			}
		}
	}

	public void CommitAndClose(int? explicitIndex = null)
	{
		if (!_closing)
		{
			_closing = true;
			_keyTimer?.Stop();
			_longPressTimer?.Stop();
			if (_gamepadPositionDirty)
			{
				PersistCurrentPosition();
			}
			int num = explicitIndex ?? _selectedIndex;
			string text = ((num >= 0 && num < _slices.Count) ? _slices[num].ActionId : string.Empty);
			try
			{
				Close();
			}
			catch
			{
			}
			if (!string.IsNullOrEmpty(text))
			{
				_onExecute(text);
			}
		}
	}

	public void CloseWithoutAction()
	{
		if (_closing)
		{
			return;
		}
		_closing = true;
		_keyTimer?.Stop();
		_longPressTimer?.Stop();
		if (_gamepadPositionDirty)
		{
			PersistCurrentPosition();
		}
		try
		{
			Close();
		}
		catch
		{
		}
	}

	protected override void OnSourceInitialized(EventArgs e)
	{
		base.OnSourceInitialized(e);
		nint handle = new WindowInteropHelper(this).Handle;
		_source = HwndSource.FromHwnd(handle);
		_source?.AddHook(WindowProc);
		Win32Interop.ApplyNoActivateOverlayStyle(handle);
	}

	private static nint WindowProc(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
	{
		if (message == 33)
		{
			handled = true;
			return 3;
		}
		return 0;
	}

	protected override void OnClosed(EventArgs e)
	{
		_keyTimer?.Stop();
		_longPressTimer?.Stop();
		_source?.RemoveHook(WindowProc);
		_source = null;
		_onClosedCallback();
		base.OnClosed(e);
	}

	private static PathGeometry BuildAnnularSector(double cx, double cy, double rIn, double rOut, double startDeg, double endDeg)
	{
		double num = startDeg * Math.PI / 180.0;
		double num2 = endDeg * Math.PI / 180.0;
		bool isLargeArc = endDeg - startDeg > 180.0;
		Point startPoint = new Point(cx + rOut * Math.Cos(num), cy + rOut * Math.Sin(num));
		Point point = new Point(cx + rOut * Math.Cos(num2), cy + rOut * Math.Sin(num2));
		Point point2 = new Point(cx + rIn * Math.Cos(num2), cy + rIn * Math.Sin(num2));
		Point point3 = new Point(cx + rIn * Math.Cos(num), cy + rIn * Math.Sin(num));
		PathFigure pathFigure = new PathFigure
		{
			StartPoint = startPoint,
			IsClosed = true,
			IsFilled = true
		};
		pathFigure.Segments.Add(new ArcSegment(point, new Size(rOut, rOut), 0.0, isLargeArc, SweepDirection.Clockwise, isStroked: true));
		pathFigure.Segments.Add(new LineSegment(point2, isStroked: true));
		pathFigure.Segments.Add(new ArcSegment(point3, new Size(rIn, rIn), 0.0, isLargeArc, SweepDirection.Counterclockwise, isStroked: true));
		return new PathGeometry(new PathFigure[1] { pathFigure });
	}

	private static PathGeometry BuildArcPath(double cx, double cy, double radius, double startDeg, double endDeg)
	{
		double num = startDeg * Math.PI / 180.0;
		double num2 = endDeg * Math.PI / 180.0;
		bool isLargeArc = endDeg - startDeg > 180.0;
		Point startPoint = new Point(cx + radius * Math.Cos(num), cy + radius * Math.Sin(num));
		Point point = new Point(cx + radius * Math.Cos(num2), cy + radius * Math.Sin(num2));
		PathFigure pathFigure = new PathFigure
		{
			StartPoint = startPoint,
			IsClosed = false,
			IsFilled = false
		};
		pathFigure.Segments.Add(new ArcSegment(point, new Size(radius, radius), 0.0, isLargeArc, SweepDirection.Clockwise, isStroked: true));
		return new PathGeometry(new PathFigure[1] { pathFigure });
	}
}
