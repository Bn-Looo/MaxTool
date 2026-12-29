using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using MaxTool.App.Native;

namespace MaxTool.App;

internal sealed class GlobalVirtualGamepadOverlay : IDisposable
{
	private sealed class SidePanelWindow : Window
	{
		private const int MouseActivateMessage = 33;

		private readonly GlobalVirtualGamepadOverlay _host;

		private readonly bool _isRight;

		private readonly Border? _gyroBadge;

		private HwndSource? _source;

		public SidePanelWindow(GlobalVirtualGamepadOverlay host, bool isRight, string layoutMode, string padMode, int opacityPercent, bool collapsed = false)
		{
			_host = host;
			_isRight = isRight;
			base.Title = (isRight ? "MaxTool · Virtual Gamepad Right" : "MaxTool · Virtual Gamepad Left");
			base.ShowActivated = false;
			base.ShowInTaskbar = false;
			base.Topmost = true;
			base.WindowStyle = WindowStyle.None;
			base.AllowsTransparency = true;
			base.ResizeMode = ResizeMode.NoResize;
			base.WindowStartupLocation = WindowStartupLocation.Manual;
			base.Background = Brushes.Transparent;
			base.Focusable = false;
			byte b = (byte)Math.Clamp(opacityPercent * 255 / 100, 48, 232);
			if (collapsed)
			{
				Border border = new Border
				{
					CornerRadius = new CornerRadius(12.0),
					Background = new SolidColorBrush(Color.FromArgb(Math.Max((byte)140, b), 11, 26, 46)),
					BorderBrush = new SolidColorBrush(Color.FromArgb(190, 88, 202, byte.MaxValue)),
					BorderThickness = new Thickness(1.2),
					Cursor = Cursors.Hand,
					ToolTip = "点击展开屏幕触控手柄",
					Child = new TextBlock
					{
						Text = (isRight ? "◂\n触\n控" : "触\n控\n▸"),
						FontSize = 10.5,
						FontWeight = FontWeights.Bold,
						Foreground = new SolidColorBrush(Color.FromRgb(220, 244, byte.MaxValue)),
						TextAlignment = TextAlignment.Center,
						HorizontalAlignment = HorizontalAlignment.Center,
						VerticalAlignment = VerticalAlignment.Center,
						LineHeight = 14.0
					}
				};
				border.MouseLeftButtonUp += delegate(object _, MouseButtonEventArgs e)
				{
					e.Handled = true;
					_host.ToggleCollapsed();
				};
				border.TouchUp += delegate(object? _, TouchEventArgs e)
				{
					e.Handled = true;
					_host.ToggleCollapsed();
				};
				base.Content = border;
				return;
			}
			Border border2 = new Border
			{
				CornerRadius = new CornerRadius(20.0),
				Background = new SolidColorBrush(Color.FromArgb(b, 9, 20, 35)),
				BorderBrush = new SolidColorBrush(Color.FromArgb(155, 76, 192, 250)),
				BorderThickness = new Thickness(1.3),
				Padding = new Thickness(10.0)
			};
			Grid grid = new Grid
			{
				RowDefinitions = 
				{
					new RowDefinition
					{
						Height = GridLength.Auto
					}
				}
			};
			if (layoutMode == "full")
			{
				grid.RowDefinitions.Add(new RowDefinition
				{
					Height = new GridLength(1.15, GridUnitType.Star)
				});
				grid.RowDefinitions.Add(new RowDefinition
				{
					Height = new GridLength(1.02, GridUnitType.Star)
				});
				grid.RowDefinitions.Add(new RowDefinition
				{
					Height = GridLength.Auto
				});
			}
			else
			{
				grid.RowDefinitions.Add(new RowDefinition
				{
					Height = new GridLength(1.0, GridUnitType.Star)
				});
			}
			Grid grid2 = new Grid
			{
				Margin = new Thickness(0.0, 0.0, 0.0, 8.0)
			};
			if (layoutMode == "full")
			{
				grid2.ColumnDefinitions.Add(new ColumnDefinition
				{
					Width = new GridLength(1.0, GridUnitType.Star)
				});
				grid2.ColumnDefinitions.Add(new ColumnDefinition
				{
					Width = new GridLength(1.0, GridUnitType.Star)
				});
				grid2.ColumnDefinitions.Add(new ColumnDefinition
				{
					Width = GridLength.Auto
				});
				if (!isRight)
				{
					Border border3 = MakeHoldButton("LT", 0, trigger: true);
					Border border4 = MakeHoldButton("LB", 256);
					Border element = MakeClosePill();
					Grid.SetColumn(border3, 0);
					border3.Margin = new Thickness(0.0, 0.0, 5.0, 0.0);
					Grid.SetColumn(border4, 1);
					border4.Margin = new Thickness(0.0, 0.0, 5.0, 0.0);
					Grid.SetColumn(element, 2);
					grid2.Children.Add(border3);
					grid2.Children.Add(border4);
					grid2.Children.Add(element);
				}
				else
				{
					Border border5 = MakeClosePill();
					Border border6 = MakeHoldButton("RB", 512);
					Border element2 = MakeHoldButton("RT", 0, trigger: true, isRightTrigger: true);
					grid2.ColumnDefinitions[0].Width = GridLength.Auto;
					grid2.ColumnDefinitions[1].Width = new GridLength(1.0, GridUnitType.Star);
					grid2.ColumnDefinitions[2].Width = new GridLength(1.0, GridUnitType.Star);
					Grid.SetColumn(border5, 0);
					border5.Margin = new Thickness(0.0, 0.0, 5.0, 0.0);
					Grid.SetColumn(border6, 1);
					border6.Margin = new Thickness(0.0, 0.0, 5.0, 0.0);
					Grid.SetColumn(element2, 2);
					grid2.Children.Add(border5);
					grid2.Children.Add(border6);
					grid2.Children.Add(element2);
				}
			}
			else
			{
				grid2.ColumnDefinitions.Add(new ColumnDefinition
				{
					Width = new GridLength(1.0, GridUnitType.Star)
				});
				grid2.ColumnDefinitions.Add(new ColumnDefinition
				{
					Width = GridLength.Auto
				});
				TextBlock element3 = new TextBlock
				{
					Text = (isRight ? ((padMode == "mouse") ? "右触控板 · 鼠标" : "右触控板 · 摇杆") : ((padMode == "scroll") ? "左触控板 · 滚轮" : ((padMode == "lstick") ? "左触控板 · 摇杆" : "左触控板 · 十字键"))),
					Foreground = new SolidColorBrush(Color.FromRgb(186, 222, 248)),
					FontSize = 11.5,
					FontWeight = FontWeights.SemiBold,
					VerticalAlignment = VerticalAlignment.Center
				};
				Border element4 = MakeClosePill();
				Grid.SetColumn(element3, 0);
				Grid.SetColumn(element4, 1);
				grid2.Children.Add(element3);
				grid2.Children.Add(element4);
			}
			Grid.SetRow(grid2, 0);
			grid.Children.Add(grid2);
			if (isRight)
			{
				_gyroBadge = new Border
				{
					CornerRadius = new CornerRadius(6.0),
					Background = new SolidColorBrush(Color.FromArgb(190, 16, 98, 76)),
					BorderBrush = new SolidColorBrush(Color.FromRgb(82, 236, 178)),
					BorderThickness = new Thickness(1.0),
					Padding = new Thickness(6.0, 1.0, 6.0, 1.0),
					HorizontalAlignment = HorizontalAlignment.Right,
					VerticalAlignment = VerticalAlignment.Bottom,
					Margin = new Thickness(0.0, 0.0, 8.0, 8.0),
					Visibility = Visibility.Collapsed,
					IsHitTestVisible = false,
					Child = new TextBlock
					{
						Text = "GYRO 体感生效",
						FontSize = 9.5,
						FontWeight = FontWeights.Bold,
						Foreground = Brushes.White
					}
				};
			}
			if (layoutMode == "full")
			{
				Grid grid3 = new Grid
				{
					Margin = new Thickness(0.0, 0.0, 0.0, 8.0)
				};
				grid3.RowDefinitions.Add(new RowDefinition
				{
					Height = new GridLength(1.0, GridUnitType.Star)
				});
				grid3.RowDefinitions.Add(new RowDefinition
				{
					Height = new GridLength(0.95, GridUnitType.Star)
				});
				Grid element5 = (isRight ? BuildAbxyCluster() : BuildDpadCluster());
				Grid.SetRow(element5, 0);
				grid3.Children.Add(element5);
				Border border7 = BuildStickSurface(isRight);
				border7.Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
				Grid.SetRow(border7, 1);
				grid3.Children.Add(border7);
				Grid.SetRow(grid3, 1);
				grid.Children.Add(grid3);
				Border element6 = BuildTouchpadSurface(isRight, padMode);
				Grid.SetRow(element6, 2);
				grid.Children.Add(element6);
				if (_gyroBadge != null)
				{
					Grid.SetRow(_gyroBadge, 2);
					grid.Children.Add(_gyroBadge);
				}
				Grid grid4 = new Grid
				{
					Margin = new Thickness(0.0, 8.0, 0.0, 0.0)
				};
				grid4.ColumnDefinitions.Add(new ColumnDefinition
				{
					Width = new GridLength(1.0, GridUnitType.Star)
				});
				grid4.ColumnDefinitions.Add(new ColumnDefinition
				{
					Width = new GridLength(1.0, GridUnitType.Star)
				});
				Border border8 = (isRight ? MakeHoldButton("R3", 128) : MakeHoldButton("选择", 32));
				Border element7 = (isRight ? MakeHoldButton("开始", 16) : MakeHoldButton("L3", 64));
				Grid.SetColumn(border8, 0);
				border8.Margin = new Thickness(0.0, 0.0, 5.0, 0.0);
				Grid.SetColumn(element7, 1);
				grid4.Children.Add(border8);
				grid4.Children.Add(element7);
				Grid.SetRow(grid4, 3);
				grid.Children.Add(grid4);
			}
			else
			{
				Border element8 = BuildTouchpadSurface(isRight, padMode);
				Grid.SetRow(element8, 1);
				grid.Children.Add(element8);
				if (_gyroBadge != null)
				{
					Grid.SetRow(_gyroBadge, 1);
					grid.Children.Add(_gyroBadge);
				}
			}
			border2.Child = grid;
			base.Content = border2;
		}

		public void UpdateGyroIndicator(bool active)
		{
			if (_gyroBadge != null)
			{
				_gyroBadge.Visibility = ((!active) ? Visibility.Collapsed : Visibility.Visible);
			}
		}

		private Border MakeClosePill()
		{
			StackPanel stackPanel = new StackPanel
			{
				Orientation = Orientation.Horizontal
			};
			Border border = new Border
			{
				Width = 26.0,
				Height = 28.0,
				CornerRadius = new CornerRadius(8.0),
				Margin = new Thickness(0.0, 0.0, 4.0, 0.0),
				Background = new SolidColorBrush(Color.FromArgb(165, 24, 52, 82)),
				BorderBrush = new SolidColorBrush(Color.FromArgb(130, 122, 198, 248)),
				BorderThickness = new Thickness(1.0),
				Cursor = Cursors.Hand,
				ToolTip = "收起为边缘小浮标（不挡屏幕点击）",
				Child = new TextBlock
				{
					Text = (_isRight ? "»" : "«"),
					FontSize = 13.5,
					FontWeight = FontWeights.Bold,
					Foreground = new SolidColorBrush(Color.FromRgb(186, 232, byte.MaxValue)),
					HorizontalAlignment = HorizontalAlignment.Center,
					VerticalAlignment = VerticalAlignment.Center
				}
			};
			border.MouseLeftButtonUp += delegate(object _, MouseButtonEventArgs e)
			{
				e.Handled = true;
				_host.ToggleCollapsed();
			};
			border.TouchUp += delegate(object? _, TouchEventArgs e)
			{
				e.Handled = true;
				_host.ToggleCollapsed();
			};
			Border border2 = new Border
			{
				Width = 28.0,
				Height = 28.0,
				CornerRadius = new CornerRadius(8.0),
				Background = new SolidColorBrush(Color.FromArgb(165, 34, 48, 68)),
				BorderBrush = new SolidColorBrush(Color.FromArgb(120, 148, 194, 232)),
				BorderThickness = new Thickness(1.0),
				Cursor = Cursors.Hand,
				ToolTip = "关闭屏幕触控辅助（Esc 也可急停）",
				Child = new TextBlock
				{
					Text = "×",
					FontSize = 15.0,
					FontWeight = FontWeights.Bold,
					Foreground = Brushes.White,
					HorizontalAlignment = HorizontalAlignment.Center,
					VerticalAlignment = VerticalAlignment.Center
				}
			};
			border2.MouseLeftButtonUp += delegate(object _, MouseButtonEventArgs e)
			{
				e.Handled = true;
				_host._onUserRequestedClose();
			};
			border2.TouchUp += delegate(object? _, TouchEventArgs e)
			{
				e.Handled = true;
				_host._onUserRequestedClose();
			};
			stackPanel.Children.Add(border);
			stackPanel.Children.Add(border2);
			return new Border
			{
				Child = stackPanel
			};
		}

		private Border MakeHoldButton(string label, ushort mask, bool trigger = false, bool isRightTrigger = false, Color? accent = null)
		{
			SolidColorBrush normalBg = new SolidColorBrush(Color.FromArgb(186, 20, 40, 66));
			SolidColorBrush activeBg = new SolidColorBrush(accent.HasValue ? Color.FromArgb(230, (byte)((double)(int)accent.Value.R * 0.45), (byte)((double)(int)accent.Value.G * 0.45), (byte)((double)(int)accent.Value.B * 0.45)) : Color.FromArgb(238, 28, 134, 204));
			Border border = new Border
			{
				MinHeight = 30.0,
				CornerRadius = new CornerRadius(9.0),
				Background = normalBg,
				BorderBrush = new SolidColorBrush(accent ?? Color.FromArgb(135, 118, 186, 238)),
				BorderThickness = new Thickness(1.1),
				Child = new TextBlock
				{
					Text = label,
					FontSize = 12.0,
					FontWeight = FontWeights.Bold,
					Foreground = (accent.HasValue ? new SolidColorBrush(accent.Value) : Brushes.White),
					HorizontalAlignment = HorizontalAlignment.Center,
					VerticalAlignment = VerticalAlignment.Center
				}
			};
			var contacts=new System.Collections.Generic.HashSet<int>();
            border.TouchDown += delegate(object? _, TouchEventArgs e)
			{
				e.TouchDevice.Capture(border);
				if(contacts.Add(e.TouchDevice.Id) && contacts.Count==1) Press();
				e.Handled = true;
			};
			border.TouchUp += delegate(object? _, TouchEventArgs e)
			{
				if (e.TouchDevice.Captured == border)
				{
					e.TouchDevice.Capture(null);
				}
				if(contacts.Remove(e.TouchDevice.Id) && contacts.Count==0) Release();
				e.Handled = true;
			};
			border.LostTouchCapture += delegate(object? _, TouchEventArgs e)
			{
				if(contacts.Remove(e.TouchDevice.Id) && contacts.Count==0) Release();
			};
			border.MouseLeftButtonDown += delegate(object _, MouseButtonEventArgs e)
			{
				if (e.StylusDevice == null)
				{
					border.CaptureMouse();
					if(contacts.Add(int.MinValue) && contacts.Count==1) Press();
					e.Handled = true;
				}
			};
			border.MouseLeftButtonUp += delegate(object _, MouseButtonEventArgs e)
			{
				if (e.StylusDevice == null)
				{
					if (border.IsMouseCaptured)
					{
						border.ReleaseMouseCapture();
					}
					if(contacts.Remove(int.MinValue) && contacts.Count==0) Release();
					e.Handled = true;
				}
			};
			border.LostMouseCapture += delegate
			{
				if(contacts.Remove(int.MinValue) && contacts.Count==0) Release();
			};
			return border;
			void Press()
			{
				border.Background = activeBg;
				if (trigger)
				{
					_host.SetTrigger(isRightTrigger, down: true);
				}
				else
				{
					_host.SetButton(mask, down: true);
				}
			}
			void Release()
			{
				border.Background = normalBg;
				if (trigger)
				{
					_host.SetTrigger(isRightTrigger, down: false);
				}
				else
				{
					_host.SetButton(mask, down: false);
				}
			}
		}

		private Grid BuildDpadCluster()
		{
			Grid g = new Grid
			{
				MaxWidth = 132.0,
				MaxHeight = 120.0
			};
			for (int i = 0; i < 3; i++)
			{
				g.RowDefinitions.Add(new RowDefinition
				{
					Height = new GridLength(1.0, GridUnitType.Star)
				});
				g.ColumnDefinitions.Add(new ColumnDefinition
				{
					Width = new GridLength(1.0, GridUnitType.Star)
				});
			}
			Border element = new Border
			{
				CornerRadius = new CornerRadius(5.0),
				Background = new SolidColorBrush(Color.FromArgb(140, 16, 32, 52)),
				Margin = new Thickness(3.0),
				IsHitTestVisible = false
			};
			Grid.SetRow(element, 1);
			Grid.SetColumn(element, 1);
			g.Children.Add(element);
			Put("▲", 1, 0, 1);
			Put("◀", 4, 1, 0);
			Put("▶", 8, 1, 2);
			Put("▼", 2, 2, 1);
			return g;
			void Put(string sym, ushort mask, int r, int c)
			{
				Border border = MakeHoldButton(sym, mask);
				border.Margin = new Thickness(2.0);
				Grid.SetRow(border, r);
				Grid.SetColumn(border, c);
				g.Children.Add(border);
			}
		}

		private Grid BuildAbxyCluster()
		{
			Grid g = new Grid
			{
				MaxWidth = 132.0,
				MaxHeight = 120.0
			};
			for (int i = 0; i < 3; i++)
			{
				g.RowDefinitions.Add(new RowDefinition
				{
					Height = new GridLength(1.0, GridUnitType.Star)
				});
				g.ColumnDefinitions.Add(new ColumnDefinition
				{
					Width = new GridLength(1.0, GridUnitType.Star)
				});
			}
			Put("Y", 32768, 0, 1, Color.FromRgb(244, 212, 102));
			Put("X", 16384, 1, 0, Color.FromRgb(118, 198, byte.MaxValue));
			Put("B", 8192, 1, 2, Color.FromRgb(byte.MaxValue, 134, 126));
			Put("A", 4096, 2, 1, Color.FromRgb(124, 232, 152));
			return g;
			void Put(string sym, ushort mask, int r, int c, Color color)
			{
				Border border = MakeHoldButton(sym, mask, trigger: false, isRightTrigger: false, color);
				border.CornerRadius = new CornerRadius(99.0);
				border.Margin = new Thickness(2.0);
				Grid.SetRow(border, r);
				Grid.SetColumn(border, c);
				g.Children.Add(border);
			}
		}

		private Border BuildStickSurface(bool isRight)
		{
			Border obj = new Border
			{
				CornerRadius = new CornerRadius(14.0),
				Background = new SolidColorBrush(Color.FromArgb(155, 13, 28, 48)),
				BorderBrush = new SolidColorBrush(Color.FromArgb(120, 96, 174, 232)),
				BorderThickness = new Thickness(1.0)
			};
			Canvas canvas = new Canvas
			{
				ClipToBounds = true,
				Background = Brushes.Transparent
			};
			Ellipse outerWell = new Ellipse
			{
				Width = 68.0,
				Height = 68.0,
				Stroke = new SolidColorBrush(Color.FromArgb(95, 130, 196, 248)),
				StrokeThickness = 1.1,
				Fill = new SolidColorBrush(Color.FromArgb(110, 8, 18, 32)),
				IsHitTestVisible = false
			};
			Ellipse knob = new Ellipse
			{
				Width = 36.0,
				Height = 36.0,
				Fill = new SolidColorBrush(Color.FromArgb(225, 34, 112, 168)),
				Stroke = new SolidColorBrush(Color.FromRgb(140, 224, byte.MaxValue)),
				StrokeThickness = 1.8,
				IsHitTestVisible = false
			};
			TextBlock element = new TextBlock
			{
				Text = (isRight ? "RS" : "LS"),
				FontSize = 10.0,
				FontWeight = FontWeights.Bold,
				Foreground = new SolidColorBrush(Color.FromArgb(165, 190, 224, 250)),
				Margin = new Thickness(7.0, 4.0, 0.0, 0.0),
				IsHitTestVisible = false
			};
			canvas.Children.Add(outerWell);
			canvas.Children.Add(element);
			canvas.Children.Add(knob);
			canvas.SizeChanged += delegate
			{
				Place(0.0, 0.0);
			};
			int? activeTouch = null;
			bool mouseHeld = false;
			canvas.TouchDown += delegate(object? _, TouchEventArgs e)
			{
				if (!activeTouch.HasValue)
				{
					activeTouch = e.TouchDevice.Id;
					e.TouchDevice.Capture(canvas);
					_host.PulseHaptic();
					MoveTo(e.GetTouchPoint(canvas).Position);
					e.Handled = true;
				}
			};
			canvas.TouchMove += delegate(object? _, TouchEventArgs e)
			{
				if (activeTouch == e.TouchDevice.Id)
				{
					MoveTo(e.GetTouchPoint(canvas).Position);
					e.Handled = true;
				}
			};
			canvas.TouchUp += delegate(object? _, TouchEventArgs e)
			{
				if (activeTouch == e.TouchDevice.Id)
				{
					if (e.TouchDevice.Captured == canvas)
					{
						e.TouchDevice.Capture(null);
					}
					Reset();
					e.Handled = true;
				}
			};
			canvas.LostTouchCapture += delegate(object? _, TouchEventArgs e)
			{
				if (activeTouch == e.TouchDevice.Id)
				{
					Reset();
				}
			};
			canvas.MouseLeftButtonDown += delegate(object _, MouseButtonEventArgs e)
			{
				if (e.StylusDevice == null)
				{
					mouseHeld = true;
					canvas.CaptureMouse();
					_host.PulseHaptic();
					MoveTo(e.GetPosition(canvas));
					e.Handled = true;
				}
			};
			canvas.MouseMove += delegate(object _, MouseEventArgs e)
			{
				if (mouseHeld && e.StylusDevice == null)
				{
					MoveTo(e.GetPosition(canvas));
					e.Handled = true;
				}
			};
			canvas.MouseLeftButtonUp += delegate(object _, MouseButtonEventArgs e)
			{
				if (mouseHeld && e.StylusDevice == null)
				{
					if (canvas.IsMouseCaptured)
					{
						canvas.ReleaseMouseCapture();
					}
					Reset();
					e.Handled = true;
				}
			};
			canvas.LostMouseCapture += delegate
			{
				if (mouseHeld)
				{
					Reset();
				}
			};
			obj.Child = canvas;
			return obj;
			void MoveTo(Point p)
			{
				double actualWidth = canvas.ActualWidth;
				double actualHeight = canvas.ActualHeight;
				if (!(actualWidth <= 0.0) && !(actualHeight <= 0.0))
				{
					double num = Math.Clamp((p.X - actualWidth / 2.0) / (actualWidth * 0.34), -1.0, 1.0);
					double num2 = Math.Clamp((p.Y - actualHeight / 2.0) / (actualHeight * 0.34), -1.0, 1.0);
					double num3 = Math.Sqrt(num * num + num2 * num2);
					if (num3 > 1.0)
					{
						num /= num3;
						num2 /= num3;
					}
					Place(num, num2);
					_host.SetStick(isRight, num, num2, touched: true);
				}
			}
			void Place(double nx, double ny)
			{
				double actualWidth2 = canvas.ActualWidth;
				double actualHeight2 = canvas.ActualHeight;
				if (!(actualWidth2 <= 0.0) && !(actualHeight2 <= 0.0))
				{
					Canvas.SetLeft(outerWell, actualWidth2 / 2.0 - outerWell.Width / 2.0);
					Canvas.SetTop(outerWell, actualHeight2 / 2.0 - outerWell.Height / 2.0);
					Canvas.SetLeft(knob, (0.5 + nx * 0.3) * actualWidth2 - knob.Width / 2.0);
					Canvas.SetTop(knob, (0.5 + ny * 0.3) * actualHeight2 - knob.Height / 2.0);
				}
			}
			void Reset()
			{
				activeTouch = null;
				mouseHeld = false;
				Place(0.0, 0.0);
				_host.SetStick(isRight, 0.0, 0.0, touched: false);
			}
		}

		private Border BuildTouchpadSurface(bool isRight, string padMode)
		{
			string text = (isRight ? ((padMode == "mouse") ? "TRACKPAD · 鼠标" : "TRACKPAD · 右摇杆") : ((padMode == "scroll") ? "TRACKPAD · 滚轮" : ((padMode == "lstick") ? "TRACKPAD · 左摇杆" : "TRACKPAD · 十字键")));
			Border obj = new Border
			{
				CornerRadius = new CornerRadius(15.0),
				Background = new SolidColorBrush(Color.FromArgb(176, 15, 36, 62)),
				BorderBrush = new SolidColorBrush(Color.FromArgb(165, 84, 200, 252)),
				BorderThickness = new Thickness(1.3)
			};
			Canvas canvas = new Canvas
			{
				ClipToBounds = true,
				Background = Brushes.Transparent
			};
			Line crossH = new Line
			{
				Stroke = new SolidColorBrush(Color.FromArgb(45, 140, 205, byte.MaxValue)),
				StrokeThickness = 1.0,
				IsHitTestVisible = false
			};
			Line crossV = new Line
			{
				Stroke = new SolidColorBrush(Color.FromArgb(45, 140, 205, byte.MaxValue)),
				StrokeThickness = 1.0,
				IsHitTestVisible = false
			};
			canvas.SizeChanged += delegate
			{
				double actualWidth = canvas.ActualWidth;
				double actualHeight = canvas.ActualHeight;
				crossH.X1 = 10.0;
				crossH.X2 = Math.Max(10.0, actualWidth - 10.0);
				Line line = crossH;
				double num4 = (crossH.Y2 = actualHeight / 2.0);
				double y = num4;
				line.Y1 = y;
				crossV.Y1 = 10.0;
				crossV.Y2 = Math.Max(10.0, actualHeight - 10.0);
				Line line2 = crossV;
				num4 = (crossV.X2 = actualWidth / 2.0);
				y = num4;
				line2.X1 = y;
			};
			Ellipse ripple = new Ellipse
			{
				Width = 34.0,
				Height = 34.0,
				Stroke = new SolidColorBrush(Color.FromArgb(150, 96, 224, byte.MaxValue)),
				StrokeThickness = 1.4,
				Visibility = Visibility.Hidden,
				IsHitTestVisible = false
			};
			Ellipse marker = new Ellipse
			{
				Width = 16.0,
				Height = 16.0,
				Fill = new SolidColorBrush(Color.FromArgb(200, 86, 214, byte.MaxValue)),
				Stroke = Brushes.White,
				StrokeThickness = 1.6,
				Visibility = Visibility.Hidden,
				IsHitTestVisible = false
			};
			TextBlock element = new TextBlock
			{
				Text = text,
				FontSize = 10.0,
				FontWeight = FontWeights.Bold,
				Foreground = new SolidColorBrush(Color.FromArgb(185, 196, 228, 252)),
				Margin = new Thickness(8.0, 5.0, 0.0, 0.0),
				IsHitTestVisible = false
			};
			canvas.Children.Add(crossH);
			canvas.Children.Add(crossV);
			canvas.Children.Add(element);
			canvas.Children.Add(ripple);
			canvas.Children.Add(marker);
			int? activeTouch = null;
			bool mouseHeld = false;
			Point startPt = default(Point);
			Point lastPt = default(Point);
			long downMs = 0L;
			canvas.TouchDown += delegate(object? _, TouchEventArgs e)
			{
				if (!activeTouch.HasValue)
				{
					activeTouch = e.TouchDevice.Id;
					e.TouchDevice.Capture(canvas);
					startPt = (lastPt = e.GetTouchPoint(canvas).Position);
					downMs = Environment.TickCount64;
					_host.PulseHaptic();
					SendMotion(startPt);
					e.Handled = true;
				}
			};
			canvas.TouchMove += delegate(object? _, TouchEventArgs e)
			{
				if (activeTouch == e.TouchDevice.Id)
				{
					SendMotion(e.GetTouchPoint(canvas).Position);
					e.Handled = true;
				}
			};
			canvas.TouchUp += delegate(object? _, TouchEventArgs e)
			{
				if (activeTouch == e.TouchDevice.Id)
				{
					if (e.TouchDevice.Captured == canvas)
					{
						e.TouchDevice.Capture(null);
					}
					EndMotion(e.GetTouchPoint(canvas).Position);
					e.Handled = true;
				}
			};
			canvas.LostTouchCapture += delegate(object? _, TouchEventArgs e)
			{
				if (activeTouch == e.TouchDevice.Id)
				{
					EndMotion(lastPt);
				}
			};
			canvas.MouseLeftButtonDown += delegate(object _, MouseButtonEventArgs e)
			{
				if (e.StylusDevice == null)
				{
					mouseHeld = true;
					canvas.CaptureMouse();
					startPt = (lastPt = e.GetPosition(canvas));
					downMs = Environment.TickCount64;
					_host.PulseHaptic();
					SendMotion(startPt);
					e.Handled = true;
				}
			};
			canvas.MouseMove += delegate(object _, MouseEventArgs e)
			{
				if (mouseHeld && e.StylusDevice == null)
				{
					SendMotion(e.GetPosition(canvas));
					e.Handled = true;
				}
			};
			canvas.MouseLeftButtonUp += delegate(object _, MouseButtonEventArgs e)
			{
				if (mouseHeld && e.StylusDevice == null)
				{
					if (canvas.IsMouseCaptured)
					{
						canvas.ReleaseMouseCapture();
					}
					EndMotion(e.GetPosition(canvas));
					e.Handled = true;
				}
			};
			canvas.LostMouseCapture += delegate
			{
				if (mouseHeld)
				{
					EndMotion(lastPt);
				}
			};
			obj.Child = canvas;
			return obj;
			void EndMotion(Point p)
			{
				bool isQuickTap = Environment.TickCount64 - downMs <= 190 && (p - startPt).Length <= 8.0;
				activeTouch = null;
				mouseHeld = false;
				marker.Visibility = Visibility.Hidden;
				ripple.Visibility = Visibility.Hidden;
				_host.HandleTouchpadInput(isRight, 0.0, 0.0, new Vector(0.0, 0.0), isReleased: true, isQuickTap);
			}
			void SendMotion(Point p)
			{
				double num = Math.Max(1.0, canvas.ActualWidth);
				double num2 = Math.Max(1.0, canvas.ActualHeight);
				double nx = Math.Clamp(2.0 * p.X / num - 1.0, -1.0, 1.0);
				double ny = Math.Clamp(2.0 * p.Y / num2 - 1.0, -1.0, 1.0);
				ShowDot(p);
				_host.HandleTouchpadInput(isRight, nx, ny, p - lastPt, isReleased: false, isQuickTap: false);
				lastPt = p;
			}
			void ShowDot(Point p)
			{
				Canvas.SetLeft(marker, p.X - marker.Width / 2.0);
				Canvas.SetTop(marker, p.Y - marker.Height / 2.0);
				Canvas.SetLeft(ripple, p.X - ripple.Width / 2.0);
				Canvas.SetTop(ripple, p.Y - ripple.Height / 2.0);
				marker.Visibility = Visibility.Visible;
				ripple.Visibility = Visibility.Visible;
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
			_source?.RemoveHook(WindowProc);
			_source = null;
			base.OnClosed(e);
		}
	}

	public const string LayoutFull = "full";

	public const string LayoutTouchpadsOnly = "touchpads";

	public const string LeftPadDpad = "dpad";

	public const string LeftPadStick = "lstick";

	public const string LeftPadScroll = "scroll";

	public const string RightPadStick = "rstick";

	public const string RightPadMouse = "mouse";

	public const string PadDs4Native = "ds4_pad";

	public const string GyroOff = "off";

	public const string GyroTouchRightPad = "touch_rpad";

	public const string GyroHoldLt = "hold_lt";

	public const string GyroAlways = "always";

	private readonly Dispatcher _dispatcher;

	private readonly Func<(bool Available, double YawDegPerSec, double PitchDegPerSec)> _gyroReader;

	private readonly Action<bool, bool, double, double, bool>? _ds4TouchSink;

	private readonly Action _onUserRequestedClose;

	private readonly ViGEmVirtualGamepad _vigem = new ViGEmVirtualGamepad(XInputInterop.SetIgnoredSecondaryVirtualSlot);

	private readonly object _stateGate = new object();

	private readonly DispatcherTimer _tickTimer;

	private SidePanelWindow? _leftWin;

	private SidePanelWindow? _rightWin;

	private bool _collapsed;

	private string _layoutMode = "full";

	private string _leftPadMode = "dpad";

	private string _rightPadMode = "rstick";

	private bool _hapticsEnabled = true;

	private string _hapticsStrength = "standard";

	private string _gyroMode = "off";

	private int _widthPercent = 18;

	private int _opacityPercent = 52;

	private ushort _heldButtons;

	private ushort _dpadFromLeftPad;

	private byte _lt;

	private byte _rt;

	private short _lx;

	private short _ly;

	private short _touchRx;

	private short _touchRy;

	private short _gyroRx;

	private short _gyroRy;

	private bool _rightPadOrStickTouched;

	private double _scrollCarry;

	private double _leftHapticDist;

	private double _rightHapticDist;

	private long _hapticOffAtMs;

	private bool _hapticMotorActive;

	private bool _escWasDown;

	private bool _disposed;

	public bool IsConnected => _vigem.IsConnected;

	public int? AssignedSlot => _vigem.AssignedUserIndex;

	public string LastError => _vigem.LastError;

	public GlobalVirtualGamepadOverlay(Dispatcher dispatcher, string layoutMode, string leftPadMode, string rightPadMode, bool hapticsEnabled, string hapticsStrength, string gyroMode, int widthPercent, int opacityPercent, Func<(bool Available, double YawDegPerSec, double PitchDegPerSec)> gyroReader, Action onUserRequestedClose, Action<bool, bool, double, double, bool>? ds4TouchSink = null)
	{
		_dispatcher = dispatcher;
		_gyroReader = gyroReader;
		_ds4TouchSink = ds4TouchSink;
		_onUserRequestedClose = onUserRequestedClose;
		_layoutMode = NormalizeLayout(layoutMode);
		_leftPadMode = NormalizeLeftPad(leftPadMode);
		_rightPadMode = NormalizeRightPad(rightPadMode);
		_hapticsEnabled = hapticsEnabled;
		_hapticsStrength = NormalizeHapticsStrength(hapticsStrength);
		_gyroMode = NormalizeGyroMode(gyroMode);
		_widthPercent = Math.Clamp(widthPercent, 14, 28);
		_opacityPercent = Math.Clamp(opacityPercent, 20, 85);
		if (ViGEmVirtualGamepad.IsDriverInstalled())
		{
			_vigem.TryConnect(useDualShock4: false, out string _);
		}
		_escWasDown = IsEscDown();
		_tickTimer = new DispatcherTimer(DispatcherPriority.Input, dispatcher)
		{
			Interval = TimeSpan.FromMilliseconds(22.0)
		};
		_tickTimer.Tick += OnTick;
		_tickTimer.Start();
		RebuildWindows();
	}

	public void UpdateOptions(string layoutMode, string leftPadMode, string rightPadMode, bool hapticsEnabled, string hapticsStrength, string gyroMode, int widthPercent, int opacityPercent)
	{
		if (!_disposed)
		{
			string text = NormalizeLayout(layoutMode);
			string text2 = NormalizeLeftPad(leftPadMode);
			string text3 = NormalizeRightPad(rightPadMode);
			string hapticsStrength2 = NormalizeHapticsStrength(hapticsStrength);
			string gyroMode2 = NormalizeGyroMode(gyroMode);
			int num = Math.Clamp(widthPercent, 14, 28);
			int num2 = Math.Clamp(opacityPercent, 20, 85);
			_hapticsEnabled = hapticsEnabled;
			_hapticsStrength = hapticsStrength2;
			_gyroMode = gyroMode2;
			bool num3 = text != _layoutMode || text2 != _leftPadMode || text3 != _rightPadMode || num != _widthPercent || num2 != _opacityPercent;
			_layoutMode = text;
			_leftPadMode = text2;
			_rightPadMode = text3;
			_widthPercent = num;
			_opacityPercent = num2;
			if (num3)
			{
				ResetOutputs();
				RebuildWindows();
			}
			else
			{
				_rightWin?.UpdateGyroIndicator(IsVirtualGyroEngaged());
			}
		}
	}

	private bool IsVirtualGyroEngaged()
	{
		return _gyroMode switch
		{
			"always" => true, 
			"touch_rpad" => _rightPadOrStickTouched, 
			"hold_lt" => _lt > 30, 
			_ => false, 
		};
	}

	private void OnTick(object? sender, EventArgs e)
	{
		if (_disposed)
		{
			return;
		}
		bool flag = IsEscDown();
		if (flag && !_escWasDown)
		{
			_onUserRequestedClose();
			return;
		}
		_escWasDown = flag;
		if (_hapticMotorActive && Environment.TickCount64 >= _hapticOffAtMs)
		{
			_hapticMotorActive = false;
			XInputInterop.SetVibration(0, 0);
		}
		bool flag2 = IsVirtualGyroEngaged();
		_rightWin?.UpdateGyroIndicator(flag2);
		if (flag2)
		{
			var (flag3, num, num2) = _gyroReader();
			if (flag3 && (Math.Abs(num) > 0.6 || Math.Abs(num2) > 0.6))
			{
				if (!(_rightPadMode == "mouse"))
				{
					short gyroRx = (short)Math.Clamp(Math.Round((0.0 - num) * 460.0), -26000.0, 26000.0);
					short gyroRy = (short)Math.Clamp(Math.Round(num2 * 460.0), -26000.0, 26000.0);
					lock (_stateGate)
					{
						_gyroRx = gyroRx;
						_gyroRy = gyroRy;
						SubmitLocked();
						return;
					}
				}
				int num3 = (int)Math.Round(Math.Clamp((0.0 - num) * 0.28, -32.0, 32.0));
				int num4 = (int)Math.Round(Math.Clamp((0.0 - num2) * 0.28, -32.0, 32.0));
				if (num3 != 0 || num4 != 0)
				{
					Win32Interop.SendMouseMove(num3, num4);
				}
			}
			else if (_gyroRx != 0 || _gyroRy != 0)
			{
				lock (_stateGate)
				{
					_gyroRx = 0;
					_gyroRy = 0;
					SubmitLocked();
				}
			}
		}
		else if (_gyroRx != 0 || _gyroRy != 0)
		{
			lock (_stateGate)
			{
				_gyroRx = 0;
				_gyroRy = 0;
				SubmitLocked();
			}
		}
	}

	private void PulseHaptic(bool strong = false)
	{
		if (_hapticsEnabled && !_disposed)
		{
			string hapticsStrength = _hapticsStrength;
			ushort num = (ushort)((hapticsStrength == "light") ? 9000u : ((!(hapticsStrength == "strong")) ? 16500u : 26000u));
			ushort num2 = (strong ? ((ushort)Math.Min(38000.0, (double)(int)num * 1.35)) : num);
			_hapticOffAtMs = Environment.TickCount64 + (strong ? 26 : 16);
			_hapticMotorActive = true;
			XInputInterop.SetVibration((ushort)((double)(int)num2 * 0.45), num2);
		}
	}

	private void ToggleCollapsed()
	{
		if (!_disposed)
		{
			ResetOutputs();
			_collapsed = !_collapsed;
			RebuildWindows();
		}
	}

	private void RebuildWindows()
	{
		CloseWindowsOnly();
		_leftWin = new SidePanelWindow(this, isRight: false, _layoutMode, _leftPadMode, _opacityPercent, _collapsed);
		_rightWin = new SidePanelWindow(this, isRight: true, _layoutMode, _rightPadMode, _opacityPercent, _collapsed);
		PositionWindows();
		_leftWin.Show();
		_rightWin.Show();
		_rightWin.UpdateGyroIndicator(!_collapsed && IsVirtualGyroEngaged());
	}

	private void PositionWindows()
	{
		if (_leftWin != null && _rightWin != null)
		{
			double num = 0.0;
			double num2 = 0.0;
			double num3 = SystemParameters.PrimaryScreenWidth;
			double num4 = SystemParameters.PrimaryScreenHeight;
			nint num5 = Win32Interop.NativeGetForegroundWindow();
			if (num5 != 0 && Win32Interop.TryGetMonitorGeometry(num5, out var info, out var dpi))
			{
				double num6 = ((dpi != 0) ? ((double)dpi / 96.0) : 1.0);
				num = (double)info.rcMonitor.Left / num6;
				num2 = (double)info.rcMonitor.Top / num6;
				num3 = (double)(info.rcMonitor.Right - info.rcMonitor.Left) / num6;
				num4 = (double)(info.rcMonitor.Bottom - info.rcMonitor.Top) / num6;
			}
			if (_collapsed)
			{
				double num7 = 34.0;
				double num8 = 92.0;
				double top = num2 + (num4 - num8) * 0.52;
				_leftWin.Width = num7;
				_leftWin.Height = num8;
				_leftWin.Left = num + 4.0;
				_leftWin.Top = top;
				_rightWin.Width = num7;
				_rightWin.Height = num8;
				_rightWin.Left = num + num3 - num7 - 4.0;
				_rightWin.Top = top;
			}
			else
			{
				double num9 = Math.Clamp(num3 * ((double)_widthPercent / 100.0), 184.0, 360.0);
				double num10 = ((_layoutMode == "touchpads") ? Math.Clamp(num4 * 0.44, 240.0, 440.0) : Math.Clamp(num4 * 0.68, 430.0, 670.0));
				double top2 = num2 + (num4 - num10) * 0.62;
				double num11 = 12.0;
				_leftWin.Width = num9;
				_leftWin.Height = num10;
				_leftWin.Left = num + num11;
				_leftWin.Top = top2;
				_rightWin.Width = num9;
				_rightWin.Height = num10;
				_rightWin.Left = num + num3 - num9 - num11;
				_rightWin.Top = top2;
			}
		}
	}

	private volatile bool _overlayInputMuted;

	public void SetOverlayInputMuted(bool muted)
	{
		_overlayInputMuted = muted;
		if (muted)
		{
			ResetOutputs();
		}
	}

	private void SetButton(ushort mask, bool down)
	{
		if (_overlayInputMuted && down)
		{
			return;
		}
		if (down)
		{
			PulseHaptic(strong: true);
		}
		lock (_stateGate)
		{
			if (down)
			{
				_heldButtons |= mask;
			}
			else
			{
				_heldButtons = (ushort)(_heldButtons & ~mask);
			}
			SubmitLocked();
		}
	}

	private void SetTrigger(bool isRight, bool down)
	{
		if (_overlayInputMuted && down)
		{
			return;
		}
		if (down)
		{
			PulseHaptic(strong: true);
		}
		lock (_stateGate)
		{
			if (isRight)
			{
				_rt = (byte)(down ? 255u : 0u);
			}
			else
			{
				_lt = (byte)(down ? 255u : 0u);
			}
			SubmitLocked();
		}
	}

	private void SetStick(bool isRight, double nx, double ny, bool touched)
	{
		if (isRight)
		{
			_rightPadOrStickTouched = touched;
		}
		short num = (short)Math.Clamp(Math.Round(nx * 32767.0), -32768.0, 32767.0);
		short num2 = (short)Math.Clamp(Math.Round((0.0 - ny) * 32767.0), -32768.0, 32767.0);
		lock (_stateGate)
		{
			if (isRight)
			{
				_touchRx = num;
				_touchRy = num2;
			}
			else
			{
				_lx = num;
				_ly = num2;
			}
			SubmitLocked();
		}
	}

	private void HandleTouchpadInput(bool isRight, double nx, double ny, Vector delta, bool isReleased, bool isQuickTap)
	{
		if (isRight)
		{
			_rightPadOrStickTouched = !isReleased;
		}
		if (!isReleased)
		{
			double length = delta.Length;
			if (isRight)
			{
				_rightHapticDist += length;
				if (_rightHapticDist >= 18.0)
				{
					_rightHapticDist = 0.0;
					PulseHaptic();
				}
			}
			else
			{
				_leftHapticDist += length;
				if (_leftHapticDist >= 18.0)
				{
					_leftHapticDist = 0.0;
					PulseHaptic();
				}
			}
		}
		else if (isRight)
		{
			_rightHapticDist = 0.0;
		}
		else
		{
			_leftHapticDist = 0.0;
		}
		string text = (isRight ? _rightPadMode : _leftPadMode);
		if (text == "ds4_pad")
		{
			if (isQuickTap)
			{
				PulseHaptic(strong: true);
			}
			_ds4TouchSink?.Invoke(isRight, !isReleased, nx, ny, isQuickTap);
			return;
		}
		if (!isRight)
		{
			if (text == "scroll")
			{
				if (!isReleased)
				{
					_scrollCarry += Math.Clamp(delta.Y, -48.0, 48.0);
					if (Math.Abs(_scrollCarry) >= 20.0)
					{
						Win32Interop.SendMouseWheel(-Math.Sign(_scrollCarry) * 120);
						_scrollCarry = 0.0;
					}
				}
				else
				{
					_scrollCarry = 0.0;
				}
				return;
			}
			if (text == "lstick")
			{
				SetStick(isRight: false, isReleased ? 0.0 : nx, isReleased ? 0.0 : ny, !isReleased);
				return;
			}
			ushort num = 0;
			if (!isReleased && Math.Sqrt(nx * nx + ny * ny) > 0.24)
			{
				num = (ushort)((Math.Abs(nx) >= Math.Abs(ny)) ? ((nx > 0.0) ? 8u : 4u) : ((!(ny > 0.0)) ? 1u : 2u));
			}
			lock (_stateGate)
			{
				if (_dpadFromLeftPad != num)
				{
					if (num != 0)
					{
						PulseHaptic(strong: true);
					}
					_dpadFromLeftPad = num;
					SubmitLocked();
				}
				return;
			}
		}
		if (text == "mouse")
		{
			if (isQuickTap)
			{
				PulseHaptic(strong: true);
				Win32Interop.SendMouseButton(isLeft: true, isDown: true);
				Win32Interop.SendMouseButton(isLeft: true, isDown: false);
			}
			else if (!isReleased)
			{
				int num2 = (int)Math.Round(Math.Clamp(delta.X * 1.45, -60.0, 60.0));
				int num3 = (int)Math.Round(Math.Clamp(delta.Y * 1.45, -60.0, 60.0));
				if (num2 != 0 || num3 != 0)
				{
					Win32Interop.SendMouseMove(num2, num3);
				}
			}
			return;
		}
		if (isQuickTap)
		{
			PulseHaptic(strong: true);
			SetButton(128, down: true);
			Task.Delay(75).ContinueWith(delegate
			{
				SetButton(128, down: false);
			});
		}
		SetStick(isRight: true, isReleased ? 0.0 : nx, isReleased ? 0.0 : ny, !isReleased);
	}

	private void SubmitLocked()
	{
		if (!_disposed && _vigem.IsConnected)
		{
			short thumbRX = (short)Math.Clamp(_touchRx + _gyroRx, -32768, 32767);
			short thumbRY = (short)Math.Clamp(_touchRy + _gyroRy, -32768, 32767);
			_vigem.SubmitReport(new ViGEmXusbReport
			{
				Buttons = (ushort)(_heldButtons | _dpadFromLeftPad),
				LeftTrigger = _lt,
				RightTrigger = _rt,
				ThumbLX = _lx,
				ThumbLY = _ly,
				ThumbRX = thumbRX,
				ThumbRY = thumbRY
			});
		}
	}

	private void ResetOutputs()
	{
		lock (_stateGate)
		{
			_heldButtons = 0;
			_dpadFromLeftPad = 0;
			_lt = (_rt = 0);
			_lx = (_ly = (_touchRx = (_touchRy = (_gyroRx = (_gyroRy = 0)))));
			_rightPadOrStickTouched = false;
			_scrollCarry = 0.0;
			SubmitLocked();
		}
		if (_hapticMotorActive)
		{
			_hapticMotorActive = false;
			XInputInterop.SetVibration(0, 0);
		}
		_ds4TouchSink?.Invoke(arg1: false, arg2: false, 0.0, 0.0, arg5: false);
		_ds4TouchSink?.Invoke(arg1: true, arg2: false, 0.0, 0.0, arg5: false);
	}

	private void CloseWindowsOnly()
	{
		try
		{
			_leftWin?.Close();
		}
		catch
		{
		}
		try
		{
			_rightWin?.Close();
		}
		catch
		{
		}
		_leftWin = null;
		_rightWin = null;
	}

	private static bool IsEscDown()
	{
		return (Win32Interop.NativeGetAsyncKeyState(27) & 0x8000) != 0;
	}

	internal static string NormalizeLayout(string? raw)
	{
		if (!string.Equals(raw, "touchpads", StringComparison.OrdinalIgnoreCase))
		{
			return "full";
		}
		return "touchpads";
	}

	internal static string NormalizeLeftPad(string? raw)
	{
		if (!string.Equals(raw, "ds4_pad", StringComparison.OrdinalIgnoreCase))
		{
			if (!string.Equals(raw, "lstick", StringComparison.OrdinalIgnoreCase))
			{
				if (!string.Equals(raw, "scroll", StringComparison.OrdinalIgnoreCase))
				{
					return "dpad";
				}
				return "scroll";
			}
			return "lstick";
		}
		return "ds4_pad";
	}

	internal static string NormalizeRightPad(string? raw)
	{
		if (!string.Equals(raw, "ds4_pad", StringComparison.OrdinalIgnoreCase))
		{
			if (!string.Equals(raw, "mouse", StringComparison.OrdinalIgnoreCase))
			{
				return "rstick";
			}
			return "mouse";
		}
		return "ds4_pad";
	}

	internal static string NormalizeHapticsStrength(string? raw)
	{
		if (!string.Equals(raw, "light", StringComparison.OrdinalIgnoreCase))
		{
			if (!string.Equals(raw, "strong", StringComparison.OrdinalIgnoreCase))
			{
				return "standard";
			}
			return "strong";
		}
		return "light";
	}

	internal static string NormalizeGyroMode(string? raw)
	{
		if (!string.Equals(raw, "touch_rpad", StringComparison.OrdinalIgnoreCase))
		{
			if (!string.Equals(raw, "hold_lt", StringComparison.OrdinalIgnoreCase))
			{
				if (!string.Equals(raw, "always", StringComparison.OrdinalIgnoreCase))
				{
					return "off";
				}
				return "always";
			}
			return "hold_lt";
		}
		return "touch_rpad";
	}

	public void Dispose()
	{
		if (!_disposed)
		{
			_disposed = true;
			_tickTimer.Stop();
			ResetOutputs();
			CloseWindowsOnly();
			XInputInterop.SetIgnoredSecondaryVirtualSlot(null);
			_vigem.Dispose();
		}
	}
}
