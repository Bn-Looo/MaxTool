using System;
using System.Drawing;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;
using MaxTool.App.Native;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace MaxTool.App;

internal sealed class DualImeOverlayWindow : Window
{
	private const int MsgMouseActivate = 33;

	private const int ActivateNoActivate = 3;

	private const int MsgClipboardUpdate = 797;

	private readonly Func<Task<CoreWebView2Environment>> _getEnvAsync;

	private readonly string _webUiRoot;

	private readonly string _mode;

	private readonly Action _onStateChanged;

	private readonly Func<string>? _getUiMemoryMode;

	private readonly WebView2 _webView;

	private string _hostTheme = "aurora";

	private string _hostStyle = "default";

	private bool _hostIsLight;

	private int _hostFontScale = 100;

	private int _hostCardOpacity = 72;

	private int _suspendToken;

	private bool _navCompleted;

	private bool _navFailed;

	private bool _navInFlight;

	private long _showGeneration;

	private HwndSource? _hwndSource;

	private Task? _initTask;

	private bool _webReady;

	private bool _hasFirstResize;

	private bool _parkedOffscreen;

	private bool _disposed;

	private volatile bool _wantVisible;

	private bool _hasManualPos;

	private long _lastGamepadPushTick;

	private uint _lastGamepadButtons;

	private bool _lastGamepadTriggers;

	private string _lastClipboardSent = string.Empty;

	public string Mode => _mode;

	// E05: 只有页面真正导航就绪且可见时才算打开并接管手柄输入，防止导航失败后黑屏锁死手柄
	public bool IsOpen => !_disposed && _wantVisible && _navCompleted;

	public bool IsActiveOrLoading => !_disposed && _wantVisible;

	public DualImeOverlayWindow(Func<Task<CoreWebView2Environment>> getEnvAsync, string webUiRoot, string mode, Action onStateChanged, Func<string>? getUiMemoryMode = null)
	{
		_getEnvAsync = getEnvAsync;
		_webUiRoot = webUiRoot;
		_mode = ((mode == "gamepad") ? "gamepad" : "touch");
		_onStateChanged = onStateChanged;
		_getUiMemoryMode = getUiMemoryMode;
		base.Title = ((_mode == "gamepad") ? "MaxTool 手柄输入法" : "MaxTool 触屏输入法");
		base.WindowStyle = WindowStyle.None;
		base.ResizeMode = ResizeMode.NoResize;
		base.ShowInTaskbar = false;
		base.ShowActivated = false;
		base.Topmost = true;
		base.AllowsTransparency = false;
		base.Width = ((_mode == "gamepad") ? 372 : 404);
		base.Height = ((_mode == "gamepad") ? 360 : 300);
		base.Opacity = 1.0;
		base.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(11, 21, 34));
		_webView = new WebView2
		{
			DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 11, 21, 34)
		};
		base.Content = _webView;
	}

	protected override void OnSourceInitialized(EventArgs e)
	{
		base.OnSourceInitialized(e);
		nint handle = new WindowInteropHelper(this).Handle;
		_hwndSource = HwndSource.FromHwnd(handle);
		_hwndSource?.AddHook(WndProc);
		Win32Interop.ApplyNoActivateOverlayStyle(handle);
		Win32Interop.EnableRoundedCorners(handle);
		Win32Interop.RegisterClipboardListener(handle);
	}

	protected override void OnClosed(EventArgs e)
	{
		if (_hwndSource != null)
		{
			try
			{
				Win32Interop.UnregisterClipboardListener(_hwndSource.Handle);
			}
			catch
			{
			}
			_hwndSource.RemoveHook(WndProc);
			_hwndSource = null;
		}
		base.OnClosed(e);
	}

	private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
	{
		switch (msg)
		{
		case 33:
			handled = true;
			return 3;
		case 797:
			base.Dispatcher.BeginInvoke(new Action(PushClipboardIfChanged));
			break;
		}
		return 0;
	}

	public async Task ShowOverlayAsync()
	{
		if (_disposed)
		{
			return;
		}
		_wantVisible = true;
		System.Threading.Interlocked.Increment(ref _showGeneration);
		System.Threading.Interlocked.Increment(ref _suspendToken);
		if (_webReady)
		{
			try
			{
				CoreWebView2? core = _webView.CoreWebView2;
				if (core != null)
				{
					if (core.IsSuspended) core.Resume();
					core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
					// E05: 上次导航失败或尚未发起导航时才导航恢复，避免加载中重复按热键重启导航
					if (_navFailed || (!_navCompleted && !_navInFlight))
					{
						_navFailed = false;
						_navCompleted = false;
						_navInFlight = true;
						string rel = ((_mode == "gamepad") ? "ime/maxtool-gamepad-ime.html?host=maxtool&v=20261229v072c" : "ime/maxtool-touch-ime.html?host=maxtool&v=20261229v072c");
						core.Navigate("https://maxtool.local/" + rel);
					}
				}
			}
			catch
			{
				// MT2106-019: Navigate 同步抛异常时复位状态并中止展示，禁止把空白透明窗直接 Show 出来
				_wantVisible = false;
				_navCompleted = false;
				_navInFlight = false;
				_navFailed = true;
				System.Threading.Interlocked.Increment(ref _showGeneration);
				try { if (base.IsVisible) Hide(); } catch { }
				_onStateChanged();
				return;
			}
		}
		if (!base.IsVisible)
		{
			if (!_hasFirstResize)
			{
				_parkedOffscreen = true;
				base.Left = -32000.0;
				base.Top = -32000.0;
			}
			else
			{
				_parkedOffscreen = false;
				PositionDefault();
			}
			base.ShowActivated = false;
			Show();
			nint handle = new WindowInteropHelper(this).Handle;
			Win32Interop.ApplyNoActivateOverlayStyle(handle);
			Win32Interop.ShowNoActivate(handle);
			if (_parkedOffscreen)
			{
				MaxTool.App.BackgroundWork.Observe(RevealFallbackIfStuckAsync());
			}
		}
		else
		{
			if (_hasFirstResize)
			{
				_parkedOffscreen = false;
			}
			Win32Interop.RaiseTopmostNoActivate(new WindowInteropHelper(this).Handle, forceReband: true);
		}
		_onStateChanged();
		if (!_webReady)
		{
			await EnsureWebViewReadyAsync();
		}
		else if (_mode == "touch")
		{
			PostJson(new
			{
				type = "focusReset"
			});
		}
		if (_webReady && _navCompleted)
		{
			PostHostTheme();
			PushClipboardIfChanged();
		}
	}

	public void ResumeForFastMode()
	{
		System.Threading.Interlocked.Increment(ref _suspendToken);
		base.Dispatcher.BeginInvoke(new Action(delegate
		{
			if (_disposed) return;
			try
			{
				CoreWebView2? core = _webView.CoreWebView2;
				if (core != null)
				{
					if (core.IsSuspended) core.Resume();
					core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
				}
			}
			catch
			{
			}
		}));
	}

	public void HideOverlay()
	{
		if (!_disposed)
		{
			_wantVisible = false;
			// E06: 先推进显示代次使已入队的手柄连接帧全部失效，再广播断开
			System.Threading.Interlocked.Increment(ref _showGeneration);
			if (_mode == "gamepad" && _webReady)
			{
				_lastGamepadButtons = 0u;
				_lastGamepadTriggers = false;
				PostJson(new
				{
					type = "gamepad",
					connected = false
				});
			}
			if (base.IsVisible)
			{
				Hide();
			}
			try
			{
				CoreWebView2? core = _webView.CoreWebView2;
				if (core != null)
				{
					core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
				}
			}
			catch
			{
			}
			string memMode = _getUiMemoryMode?.Invoke() ?? "balanced";
			if (memMode == "balanced" || memMode == "ultra")
			{
				int tok = System.Threading.Interlocked.Increment(ref _suspendToken);
				_ = ScheduleSuspendAsync(tok);
			}
			_onStateChanged();
		}
	}

	public void DisposeWebViewForExit()
	{
		if (_disposed)
		{
			return;
		}
		_disposed = true;
		_wantVisible = false;
		try
		{
			Hide();
		}
		catch
		{
		}
		try
		{
			_webView.Dispose();
		}
		catch
		{
		}
		try
		{
			Close();
		}
		catch
		{
		}
	}

	public void DisconnectPad()
	{
		_lastGamepadButtons = 0;
		_lastGamepadTriggers = false;
		base.Dispatcher.BeginInvoke(new Action(() => { if (!_disposed) PostJson(new { type = "gamepad", connected = false }); }));
	}

	public bool TryConsumeGamepadFrame(XInputGamepad gp)
	{
		if (_disposed || _mode != "gamepad" || !IsOpen || !_webReady)
		{
			return false;
		}
		long tickCount = Environment.TickCount64;
		bool flag = gp.bLeftTrigger > 110;
		bool flag2 = gp.bRightTrigger > 110;
		bool flag3 = flag || flag2;
		uint buttons = gp.wButtons;
		if (buttons == _lastGamepadButtons && flag3 == _lastGamepadTriggers && tickCount - _lastGamepadPushTick < 16)
		{
			return true;
		}
		_lastGamepadPushTick = tickCount;
		_lastGamepadButtons = buttons;
		_lastGamepadTriggers = flag3;
		object[] buttons2 = new object[16]
		{
			Btn(Has(4096)),
			Btn(Has(8192)),
			Btn(Has(16384)),
			Btn(Has(32768)),
			Btn(Has(256)),
			Btn(Has(512)),
			Btn(flag, (double)(int)gp.bLeftTrigger / 255.0),
			Btn(flag2, (double)(int)gp.bRightTrigger / 255.0),
			Btn(Has(32)),
			Btn(Has(16)),
			Btn(Has(64)),
			Btn(Has(128)),
			Btn(Has(1)),
			Btn(Has(2)),
			Btn(Has(4)),
			Btn(Has(8))
		};
		var payload = new
		{
			type = "gamepad",
			connected = true,
			id = "MaxTool XInput",
			axes = new double[4]
			{
				NormAxis(gp.sThumbLX),
				0.0 - NormAxis(gp.sThumbLY),
				NormAxis(gp.sThumbRX),
				0.0 - NormAxis(gp.sThumbRY)
			},
			buttons = buttons2
		};
		long gen = System.Threading.Volatile.Read(ref _showGeneration);
		base.Dispatcher.BeginInvoke((Action)delegate
		{
			// E06: 仅在仍属当前打开代次且页面已就绪可见时才投递，彻底杜绝隐藏后重播 connected:true
			if (_disposed || !_wantVisible || !_navCompleted || System.Threading.Volatile.Read(ref _showGeneration) != gen) return;
			PostJson(payload);
		});
		return true;
		static object Btn(bool pressed, double value = 0.0)
		{
			return new
			{
				pressed = pressed,
				value = ((!pressed) ? value : ((value > 0.0) ? value : 1.0))
			};
		}
		bool Has(ushort mask)
		{
			return (buttons & mask) != 0;
		}
		static double NormAxis(short v)
		{
			return Math.Clamp((double)v / 32767.0, -1.0, 1.0);
		}
	}

	private Task EnsureWebViewReadyAsync()
	{
		if (_webReady)
		{
			return Task.CompletedTask;
		}
		if (_initTask != null)
		{
			return _initTask;
		}
		_initTask = InitCoreAsync();
		return _initTask;
	}

	private async Task InitCoreAsync()
	{
		_ = 1;
		try
		{
			CoreWebView2Environment environment = await _getEnvAsync();
			await _webView.EnsureCoreWebView2Async(environment);
			CoreWebView2 coreWebView = _webView.CoreWebView2;
			coreWebView.Settings.AreDefaultContextMenusEnabled = false;
			coreWebView.Settings.AreDevToolsEnabled = false;
			coreWebView.Settings.IsStatusBarEnabled = false;
			coreWebView.Settings.IsZoomControlEnabled = false;
			coreWebView.SetVirtualHostNameToFolderMapping("maxtool.local", _webUiRoot, CoreWebView2HostResourceAccessKind.Allow);
			coreWebView.WebMessageReceived -= OnWebMessageReceived;
			coreWebView.WebMessageReceived += OnWebMessageReceived;
			_webReady = true;
			_navCompleted = false;
			_navFailed = false;
			_navInFlight = true;
			coreWebView.NavigationCompleted -= OnNavigationCompleted;
			coreWebView.NavigationCompleted += OnNavigationCompleted;
			string text = ((_mode == "gamepad") ? "ime/maxtool-gamepad-ime.html?host=maxtool&v=20261229v072c" : "ime/maxtool-touch-ime.html?host=maxtool&v=20261229v072c");
			coreWebView.Navigate("https://maxtool.local/" + text);
		}
		catch
		{
			_initTask = null;
			_webReady = false;
			_navInFlight = false;
			_navFailed = true;
			_wantVisible = false;
			Hide();
			_onStateChanged();
		}
	}

	public void SyncHostTheme(string themeId, string styleId, bool isLight, int fontScalePercent = 100, int cardOpacityPercent = 72)
	{
		_hostTheme = string.IsNullOrWhiteSpace(themeId) ? "aurora" : themeId.Trim().ToLowerInvariant();
		_hostStyle = string.IsNullOrWhiteSpace(styleId) ? "default" : styleId.Trim().ToLowerInvariant();
		_hostIsLight = isLight;
		_hostFontScale = Math.Clamp(fontScalePercent <= 0 ? 100 : fontScalePercent, 50, 200);
		_hostCardOpacity = Math.Clamp(cardOpacityPercent, 0, 100);
		base.Dispatcher.BeginInvoke(new Action(delegate
		{
			if (_disposed) return;
			try
			{
				var bg = isLight ? System.Windows.Media.Color.FromRgb(233, 240, 250) : System.Windows.Media.Color.FromRgb(11, 21, 34);
				base.Background = new SolidColorBrush(bg);
				_webView.DefaultBackgroundColor = isLight ? System.Drawing.Color.FromArgb(255, 233, 240, 250) : System.Drawing.Color.FromArgb(255, 11, 21, 34);
			}
			catch
			{
			}
			if (_webReady) PostHostTheme();
		}));
	}

	private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
	{
		if (_disposed) return;
		_navInFlight = false;
		if (e.IsSuccess)
		{
			_navCompleted = true;
			_navFailed = false;
			PostHostTheme();
			PushClipboardIfChanged();
			_onStateChanged();
		}
		else
		{
			// E05: 导航失败立即撤销打开与手柄接管状态，允许下次重新打开时再次导航
			_navCompleted = false;
			_navFailed = true;
			_wantVisible = false;
			System.Threading.Interlocked.Increment(ref _showGeneration);
			try { if (base.IsVisible) Hide(); } catch { }
			_onStateChanged();
		}
	}

	private void PostHostTheme()
	{
		PostJson(new
		{
			type = "hostTheme",
			theme = _hostTheme,
			style = _hostStyle,
			isLight = _hostIsLight,
			fontScale = _hostFontScale,
			cardOpacity = _hostCardOpacity
		});
	}

	private async Task ScheduleSuspendAsync(int token)
	{
		try
		{
			await Task.Delay(5000).ConfigureAwait(false);
			if (System.Threading.Volatile.Read(ref _suspendToken) != token || _disposed || _wantVisible || string.Equals(_getUiMemoryMode?.Invoke(), "fast", StringComparison.OrdinalIgnoreCase))
			{
				return;
			}
			await base.Dispatcher.InvokeAsync(async delegate
			{
				try
				{
					if (_disposed || _wantVisible || System.Threading.Volatile.Read(ref _suspendToken) != token || string.Equals(_getUiMemoryMode?.Invoke(), "fast", StringComparison.OrdinalIgnoreCase))
					{
						return;
					}
					CoreWebView2? core = _webView.CoreWebView2;
					if (core != null && !core.IsSuspended)
					{
						await core.TrySuspendAsync();
						if ((_disposed || _wantVisible || System.Threading.Volatile.Read(ref _suspendToken) != token || string.Equals(_getUiMemoryMode?.Invoke(), "fast", StringComparison.OrdinalIgnoreCase)) && core.IsSuspended)
						{
							core.Resume();
						}
					}
				}
				catch
				{
				}
			}).Task.Unwrap().ConfigureAwait(false);
		}
		catch
		{
		}
	}

	private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
	{
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(e.WebMessageAsJson);
			JsonElement rootElement = jsonDocument.RootElement;
			if (!rootElement.TryGetProperty("type", out var value))
			{
				return;
			}
			string? @string = value.GetString();
			if (@string == null)
			{
				return;
			}
			switch (@string.Length)
			{
			case 6:
				switch (@string[0])
				{
				case 'r':
				{
					if (@string == "resize" && rootElement.TryGetProperty("width", out var value6) && rootElement.TryGetProperty("height", out var value7))
					{
						string? dragEdge = (rootElement.TryGetProperty("edge", out var valueEdge) && valueEdge.ValueKind == JsonValueKind.String) ? valueEdge.GetString() : null;
						ApplyFittedSize(value6.GetDouble(), value7.GetDouble(), dragEdge);
					}
					break;
				}
				case 'm':
				{
					if (@string == "moveBy" && rootElement.TryGetProperty("dx", out var value4) && rootElement.TryGetProperty("dy", out var value5))
					{
						MoveWindowByPx(value4.GetDouble(), value5.GetDouble());
					}
					break;
				}
				}
				break;
			case 8:
			{
				if (@string == "sendText" && rootElement.TryGetProperty("text", out var value2))
				{
					string? string2 = value2.GetString();
					if (!string.IsNullOrEmpty(string2))
					{
						bool ok = Win32Interop.TrySendUnicodeText(string2);
						if (!ok)
						{
							try { _webView?.CoreWebView2?.PostWebMessageAsJson("{\"type\":\"sendFailed\",\"kind\":\"sendText\"}"); } catch { }
						}
					}
				}
				else if (@string == "resetPos")
				{
					_hasManualPos = false;
					PositionDefault();
				}
				break;
			}
			case 7:
			{
				if (@string == "sendKey" && rootElement.TryGetProperty("vk", out var value8))
				{
					Win32Interop.SendVirtualKey((ushort)value8.GetInt32());
				}
				break;
			}
			case 9:
			{
				if (!(@string == "sendChord") || !rootElement.TryGetProperty("vk", out var value9))
				{
					break;
				}
				JsonElement value10;
				bool ctrl = rootElement.TryGetProperty("ctrl", out value10) && value10.GetBoolean();
				JsonElement value11;
				bool shift = rootElement.TryGetProperty("shift", out value11) && value11.GetBoolean();
				JsonElement value12;
				bool alt = rootElement.TryGetProperty("alt", out value12) && value12.GetBoolean();
				JsonElement value13;
				bool num = rootElement.TryGetProperty("syncClip", out value13) && value13.GetBoolean();
				Win32Interop.SendVirtualKey((ushort)value9.GetInt32(), ctrl, shift, alt);
				if (num)
				{
					Task.Delay(100).ContinueWith((Task _) => base.Dispatcher.BeginInvoke(new Action(PushClipboardIfChanged)));
				}
				break;
			}
			case 4:
			{
				if (@string == "skin" && rootElement.TryGetProperty("skin", out var value3))
				{
					ApplySkinBackdrop(value3.GetString());
				}
				break;
			}
			case 5:
				if (@string == "close")
				{
					HideOverlay();
				}
				break;
			}
		}
		catch
		{
		}
	}

	private void ApplySkinBackdrop(string? skin)
	{
		System.Windows.Media.Color color = (string.Equals(skin, "light", StringComparison.OrdinalIgnoreCase) ? System.Windows.Media.Color.FromRgb(238, 242, 248) : System.Windows.Media.Color.FromRgb(11, 21, 34));
		base.Background = new SolidColorBrush(color);
		_webView.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, color.R, color.G, color.B);
	}

	private void ApplyFittedSize(double cssWidth, double cssHeight, string? edge = null)
	{
		Rect rect = GetCurrentMonitorWorkArea();
		if (rect.Width < 360.0 || rect.Height < 220.0)
		{
			rect = SystemParameters.WorkArea;
		}
		double a = Math.Clamp(cssWidth, 220.0, Math.Max(220.0, rect.Width - 20.0));
		double a2 = Math.Clamp(cssHeight, 160.0, Math.Max(160.0, rect.Height - 20.0));
		double oldLeft = base.Left;
		double oldTop = base.Top;
		double oldRight = base.Left + base.Width;
		double oldBottom = base.Top + base.Height;
		double num2 = base.Left + base.Width / 2.0;
		double nextW = Math.Round(a);
		double nextH = Math.Round(a2);
		base.Width = nextW;
		base.Height = nextH;
		if (!string.IsNullOrEmpty(edge))
		{
			_hasManualPos = true;
			bool hasW = edge.Contains('w', StringComparison.OrdinalIgnoreCase);
			bool hasN = edge.Contains('n', StringComparison.OrdinalIgnoreCase);
			double nextLeft = hasW ? (oldRight - nextW) : oldLeft;
			double nextTop = hasN ? (oldBottom - nextH) : oldTop;
			base.Left = Math.Clamp(Math.Round(nextLeft), rect.Left + 4.0, Math.Max(rect.Left + 4.0, rect.Right - nextW - 4.0));
			base.Top = Math.Clamp(Math.Round(nextTop), rect.Top + 4.0, Math.Max(rect.Top + 4.0, rect.Bottom - nextH - 4.0));
		}
		else if (!_hasManualPos)
		{
			base.Left = Math.Round(rect.Left + (rect.Width - base.Width) / 2.0);
			base.Top = Math.Round(rect.Bottom - base.Height - 14.0);
		}
		else
		{
			base.Left = Math.Clamp(Math.Round(num2 - base.Width / 2.0), rect.Left + 4.0, Math.Max(rect.Left + 4.0, rect.Right - base.Width - 4.0));
			base.Top = Math.Clamp(Math.Round(oldBottom - base.Height), rect.Top + 4.0, Math.Max(rect.Top + 4.0, rect.Bottom - base.Height - 4.0));
		}
		_parkedOffscreen = false;
		if (!_hasFirstResize)
		{
			_hasFirstResize = true;
			if (_wantVisible && base.IsVisible)
			{
				Win32Interop.RaiseTopmostNoActivate(new WindowInteropHelper(this).Handle, forceReband: true);
			}
		}
	}

	private async Task RevealFallbackIfStuckAsync()
	{
		await Task.Delay(700);
		if (_disposed)
		{
			return;
		}
		await base.Dispatcher.InvokeAsync(delegate
		{
			if (!_disposed && _wantVisible && base.IsVisible && _parkedOffscreen)
			{
				PositionDefault();
				Win32Interop.RaiseTopmostNoActivate(new WindowInteropHelper(this).Handle, forceReband: true);
			}
		});
	}

	private void MoveWindowByPx(double dxPx, double dyPx)
	{
		PresentationSource presentationSource = PresentationSource.FromVisual(this);
		double num = (presentationSource?.CompositionTarget?.TransformToDevice.M11).GetValueOrDefault(1.0);
		double num2 = (presentationSource?.CompositionTarget?.TransformToDevice.M22).GetValueOrDefault(1.0);
		if (num <= 0.0)
		{
			num = 1.0;
		}
		if (num2 <= 0.0)
		{
			num2 = 1.0;
		}
		_hasManualPos = true;
		double value = base.Left + dxPx / num;
		double value2 = base.Top + dyPx / num2;
		double num3 = SystemParameters.VirtualScreenLeft + 4.0;
		double val = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - base.Width - 4.0;
		double num4 = SystemParameters.VirtualScreenTop + 4.0;
		double val2 = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - base.Height - 4.0;
		base.Left = Math.Clamp(value, num3, Math.Max(num3, val));
		base.Top = Math.Clamp(value2, num4, Math.Max(num4, val2));
	}

	private Rect GetCurrentMonitorWorkArea()
	{
		try
		{
			nint handle = _parkedOffscreen ? MaxTool.App.Native.Win32Interop.NativeGetForegroundWindow() : new WindowInteropHelper(this).Handle;
			if (handle != 0)
			{
				Screen screen = Screen.FromHandle(handle);
				PresentationSource presentationSource = PresentationSource.FromVisual(this);
				double num = (presentationSource?.CompositionTarget?.TransformToDevice.M11).GetValueOrDefault(1.0);
				double num2 = (presentationSource?.CompositionTarget?.TransformToDevice.M22).GetValueOrDefault(1.0);
				if (num <= 0.0)
				{
					num = 1.0;
				}
				if (num2 <= 0.0)
				{
					num2 = 1.0;
				}
				Rectangle workingArea = screen.WorkingArea;
				return new Rect((double)workingArea.Left / num, (double)workingArea.Top / num2, (double)workingArea.Width / num, (double)workingArea.Height / num2);
			}
		}
		catch
		{
		}
		return SystemParameters.WorkArea;
	}

	private void PositionDefault()
	{
		Rect rect = GetCurrentMonitorWorkArea();
		if (!_hasManualPos)
		{
			base.Left = Math.Round(rect.Left + (rect.Width - base.Width) / 2.0);
			base.Top = Math.Round(rect.Bottom - base.Height - 14.0);
		}
		_parkedOffscreen = false;
	}

	private void PushClipboardIfChanged()
	{
		if (_disposed || !_webReady || !_navCompleted || !base.IsVisible)
		{
			return;
		}
		try
		{
			if (System.Windows.Clipboard.ContainsText())
			{
				string text = System.Windows.Clipboard.GetText();
				if (!string.IsNullOrWhiteSpace(text) && !(text == _lastClipboardSent) && text.Length <= 2000)
				{
					_lastClipboardSent = text;
					PostJson(new
					{
						type = "clipboardSync",
						text = text
					});
				}
			}
		}
		catch
		{
		}
	}

	private void PostJson(object payload)
	{
		if (_disposed || !_webReady)
		{
			return;
		}
		try
		{
			string webMessageAsJson = JsonSerializer.Serialize(payload);
			_webView.CoreWebView2?.PostWebMessageAsJson(webMessageAsJson);
		}
		catch
		{
		}
	}
}
