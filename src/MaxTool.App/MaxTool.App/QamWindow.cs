using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using MaxTool.App.Bridge;
using MaxTool.App.Native;
using MaxTool.Core.Models;
using MaxTool.Core.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;

namespace MaxTool.App;

public partial class QamWindow : Window
{
	private const int MsgMouseActivate = 33;

	private const int ActivateResultNoActivate = 3;

	private const int ForegroundAttempts = 3;

	private const int ForegroundRetryDelayMs = 150;

	private const int FullMonitorTolerancePx = 4;

	private readonly WebUiBridge _bridge;

	private Task? _webViewInitialization;

	private nint _lastForegroundBeforeShow;

	private DateTime _shownUtc = DateTime.MinValue;

	private bool _closeShieldActive;

	private bool _isPrewarming;

	private DispatcherTimer? _widthAnimTimer;

	private double _widthAnimStart;

	private double _widthAnimTarget;

	private double _widthAnimRightEdge;

	private DateTime _widthAnimStartUtc;

	private bool _avoidActivation;

	private bool _spanMonitor;

	private int _layoutEpoch;

	private WindowBackdropMode _backdropMode;

	private bool _lightBackdropTone;

	private double _panelWidthDip = 440.0;

	private OutsideClickWatcher? _outsideWatcher;

	private HwndSource? _windowSource;

	private int _checkId;

	private Task<bool>? _rebuilding;

	private static readonly Queue<string> History = new Queue<string>();

	public bool WebViewInitialized { get; private set; }

	public bool IsPrewarming => _isPrewarming;

	public nint PreviousForegroundHwnd => _lastForegroundBeforeShow;

	public DateTime ShownAtUtc => _shownUtc;

	public bool IsClosingShieldActive => _closeShieldActive;

	public bool IsInteractiveVisible
	{
		get
		{
			if (base.IsVisible && !_closeShieldActive)
			{
				return !_isPrewarming;
			}
			return false;
		}
	}

	public bool ShownWithoutActivation => _avoidActivation;

	public event Action? ClosingShieldChanged;

	public QamWindow(WebUiBridge bridge)
	{
		_bridge = bridge;
		InitializeComponent();
		_backdropMode = _bridge.CurrentWindowBackdrop;
		_lightBackdropTone = UiThemeCatalog.IsLight(_bridge.Settings.UiTheme);
		PositionOnRightEdge();
		_bridge.QamLayoutChanged += HandleQamLayoutChanged;
		SystemEvents.DisplaySettingsChanged += HandleDisplayChanged;
		base.DpiChanged += delegate
		{
			base.Dispatcher.BeginInvoke((Action)delegate
			{
				RecheckPlacement("缩放变化");
			});
		};
	}

	private void HandleQamLayoutChanged()
	{
		base.Dispatcher.BeginInvoke((Action)delegate
		{
			AnimateOrPositionWidth();
		});
	}

	private void AnimateOrPositionWidth()
	{
		try
		{
			if (!base.IsVisible || base.Opacity <= 0.1 || _isPrewarming)
			{
				StopWidthAnimation();
				PositionOnRightEdge();
				return;
			}
			nint num = EnsureSelfHwnd();
			if (num == 0)
			{
				PositionOnRightEdge();
				return;
			}
			nint num2 = ScreenPlacement.ResolveAnchor(_lastForegroundBeforeShow, num);
			if (num2 == 0 || !ScreenPlacement.TryGetMonitor(num2, out var monitor, out var _, out var dpi))
			{
				PositionOnRightEdge();
				return;
			}
			int userWidth = _bridge.Settings.QamWidthDip;
			double defaultWidth = EdgePanelMetrics.PanelWidthDip(monitor.Width, dpi);
			double targetWidth = (userWidth >= 260) ? Math.Clamp((double)userWidth, 260.0, Math.Max(480.0, defaultWidth)) : defaultWidth;
			double currentWidth = (base.ActualWidth > 10.0) ? base.ActualWidth : _panelWidthDip;
			if (Math.Abs(targetWidth - currentWidth) <= 3.0)
			{
				StopWidthAnimation();
				PositionOnRightEdge();
				return;
			}
			_panelWidthDip = targetWidth;
			_widthAnimStart = currentWidth;
			_widthAnimTarget = targetWidth;
			_widthAnimRightEdge = base.Left + currentWidth;
			_widthAnimStartUtc = DateTime.UtcNow;
			if (_widthAnimTimer == null)
			{
				_widthAnimTimer = new DispatcherTimer(DispatcherPriority.Render)
				{
					Interval = TimeSpan.FromMilliseconds(16.0)
				};
				_widthAnimTimer.Tick += WidthAnimTimer_Tick;
			}
			_widthAnimTimer.Start();
		}
		catch
		{
			StopWidthAnimation();
			PositionOnRightEdge();
		}
	}

	private void WidthAnimTimer_Tick(object? sender, EventArgs e)
	{
		const double durationMs = 120.0;
		double t = Math.Clamp((DateTime.UtcNow - _widthAnimStartUtc).TotalMilliseconds / durationMs, 0.0, 1.0);
		double ease = 1.0 - Math.Pow(1.0 - t, 3.0);
		double w = _widthAnimStart + (_widthAnimTarget - _widthAnimStart) * ease;
		base.Left = _widthAnimRightEdge - w;
		base.Width = w;
		if (t >= 1.0)
		{
			StopWidthAnimation();
			PositionOnRightEdge();
			SyncWebViewScaleAndResize();
		}
	}

	private void SyncWebViewScaleAndResize()
	{
		try
		{
			UpdateLayout();
			if (QamWebView != null)
			{
				if (Math.Abs(QamWebView.ZoomFactor - 1.0) > 0.005)
				{
					QamWebView.ZoomFactor = 1.0;
				}
				QamWebView.InvalidateVisual();
				var core = QamWebView.CoreWebView2;
				if (core != null)
				{
					if (core.IsSuspended) core.Resume();
					if (core.MemoryUsageTargetLevel != CoreWebView2MemoryUsageTargetLevel.Normal)
					{
						core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
					}
					_ = core.ExecuteScriptAsync("requestAnimationFrame(() => window.dispatchEvent(new Event('resize')));");
				}
			}
		}
		catch
		{
		}
	}

	private void StopWidthAnimation()
	{
		if (_widthAnimTimer != null)
		{
			_widthAnimTimer.Stop();
		}
	}

	private void HandleDisplayChanged(object? sender, EventArgs e)
	{
		base.Dispatcher.BeginInvoke((Action)delegate
		{
			RecheckPlacement("显示变化");
		});
	}

	protected override void OnClosed(EventArgs e)
	{
		StopWidthAnimation();
		_bridge.QamLayoutChanged -= HandleQamLayoutChanged;
		SystemEvents.DisplaySettingsChanged -= HandleDisplayChanged;
		if (_windowSource != null)
		{
			_windowSource.RemoveHook(WndProc);
			_windowSource = null;
		}
		base.OnClosed(e);
	}

	protected override void OnSourceInitialized(EventArgs e)
	{
		base.OnSourceInitialized(e);
		nint handle = new WindowInteropHelper(this).Handle;
		_windowSource = HwndSource.FromHwnd(handle);
		_windowSource?.AddHook(WndProc);
		if (_avoidActivation)
		{
			Win32Interop.ApplyNoActivateOverlayStyle(handle);
		}
		else
		{
			Win32Interop.ApplyFocusableTopmostOverlayStyle(handle);
		}
		Win32Interop.EnableRoundedCorners(handle);
		ApplyBackdrop(_bridge.CurrentWindowBackdrop, UiThemeCatalog.IsLight(_bridge.Settings.UiTheme));
	}

	private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
	{
		if (msg == 33 && _avoidActivation)
		{
			handled = true;
			return 3;
		}
		return 0;
	}

	public void ApplyBackdrop(WindowBackdropMode mode, bool solidLightTone = false)
	{
		_backdropMode = mode;
		_lightBackdropTone = solidLightTone;
		nint handle = new WindowInteropHelper(this).Handle;
		System.Windows.Media.Color color = (solidLightTone ? System.Windows.Media.Color.FromRgb(238, 244, 248) : System.Windows.Media.Color.FromRgb(11, 21, 34));
		if (handle != 0)
		{
			Win32Interop.HideNativeCaptionButtons(handle);
			Win32Interop.EnableRoundedCorners(handle);
			Win32Interop.ApplyWindowBackdrop(handle, WindowBackdropMode.None);
			HwndTarget? hwndTarget = HwndSource.FromHwnd(handle)?.CompositionTarget;
			if (hwndTarget != null)
			{
				hwndTarget.BackgroundColor = color;
			}
		}
		System.Windows.Media.Brush brush2 = (base.Background = new SolidColorBrush(color));
		SolidColorBrush background = (SolidColorBrush)brush2;
		RootBorder.Background = background;
		RootBorder.BorderBrush = new SolidColorBrush(solidLightTone ? System.Windows.Media.Color.FromRgb(184, 206, 214) : System.Windows.Media.Color.FromRgb(30, 58, 84));
		QamWebView.DefaultBackgroundColor = (solidLightTone ? System.Drawing.Color.FromArgb(255, 238, 244, 248) : System.Drawing.Color.FromArgb(255, 11, 21, 34));
	}

	public void DisposeWebViewForExit()
	{
		try
		{
			_bridge.DetachWebView(QamWebView);
			QamWebView?.Dispose();
		}
		catch
		{
		}
	}

	public void EnsureTopmostAboveGame(nint hudHwnd, bool forceReband = false)
	{
		if (!IsInteractiveVisible)
		{
			return;
		}
		nint handle = new WindowInteropHelper(this).Handle;
		if (handle == 0)
		{
			return;
		}
		if (_avoidActivation)
		{
			Win32Interop.RaiseTopmostNoActivate(handle, forceReband, hudHwnd);
			return;
		}
		int num = Win32Interop.NativeGetWindowLong(handle, -20);
		if (((uint)num & 0x8000000u) != 0 || (num & 8) == 0)
		{
			Win32Interop.ApplyFocusableTopmostOverlayStyle(handle);
		}
		if (forceReband || Win32Interop.HasVisibleWindowAbove(handle, hudHwnd))
		{
			Win32Interop.RaiseTopmostNoActivate(handle, forceReband, hudHwnd);
		}
		if (FrontendFocusArbitrator.ShouldReassertQamForeground(IsInteractiveVisible, (DateTime.UtcNow - _shownUtc).TotalMilliseconds, Win32Interop.NativeGetForegroundWindow(), Win32Interop.IsWindowOrChildForeground(handle)))
		{
			Win32Interop.ForceForegroundOverlay(handle);
			QamWebView.Focus();
		}
	}

	public async Task PrewarmOffscreenAsync()
	{
		if (WebViewInitialized || base.IsVisible || _webViewInitialization != null)
		{
			return;
		}
		int epoch = _layoutEpoch;
		double prevOpacity = base.Opacity;
		bool prevHit = base.IsHitTestVisible;
		try
		{
			StartupGuard.TraceStartup("qam-prewarm-start");
			_isPrewarming = true;
			_avoidActivation = true;
			base.Opacity = 0.0;
			base.IsHitTestVisible = false;
			base.ShowActivated = false;
			base.Topmost = false;
			base.Left = -32000.0;
			base.Top = -32000.0;
			Show();
			nint handle = new WindowInteropHelper(this).Handle;
			if (handle != 0)
			{
				Win32Interop.ApplyNoActivateOverlayStyle(handle);
			}
			await (_webViewInitialization ?? (_webViewInitialization = InitializeWebViewCoreAsync()));
			StartupGuard.TraceStartup("qam-prewarm-done");
		}
		catch (Exception ex)
		{
			_webViewInitialization = null;
			WebViewInitialized = false;
			StartupGuard.TraceStartup("qam-prewarm-fail " + ex.Message);
		}
		finally
		{
			_isPrewarming = false;
			if (epoch == _layoutEpoch)
			{
				Hide();
				base.Opacity = ((prevOpacity <= 0.0) ? 1.0 : prevOpacity);
				base.IsHitTestVisible = prevHit;
				PositionOnRightEdge();
				_bridge.NotifyQamPresentation(visible: false);
			}
		}
	}

	public async Task ToggleOverlayAsync()
	{
		if (IsInteractiveVisible)
		{
			await HideAndRestoreGameFocusAsync();
		}
		else
		{
			await ShowOverlayAsync();
		}
	}

	public async Task ShowOverlayAsync()
	{
		int epoch = ++_layoutEpoch;
		_isPrewarming = false;
		_closeShieldActive = false;
		base.Opacity = 1.0;
		base.IsHitTestVisible = true;
		_bridge.RememberFrameForeground();
		RememberGameForeground();
		if (_lastForegroundBeforeShow != 0)
		{
			_bridge.RememberFrameForeground(_lastForegroundBeforeShow);
		}
		_shownUtc = DateTime.UtcNow;
		_bridge.MuteActiveGameControllerInput(_lastForegroundBeforeShow);
		ExclusiveState exclusiveState = Win32Interop.QueryExclusiveState();
		bool flag = exclusiveState == ExclusiveState.Exclusive;
		nint hwnd;
		bool flag2 = flag || Win32Interop.IsFullscreenGameActive(out hwnd);
		nint num = Win32Interop.NativeGetForegroundWindow();
		bool flag3 = num != 0 && num != new WindowInteropHelper(this).Handle;
		bool flag4 = CoversMonitor(_lastForegroundBeforeShow) || (flag3 && num != _lastForegroundBeforeShow && CoversMonitor(num));
		_spanMonitor = flag2 || flag4;
		GameEntry? runningGame = _bridge.RunningGame;
		Win32Interop.NativeGetWindowThreadProcessId(num, out var processIdResult);
		bool isOverlayGamepadIsolationEnabled = _bridge.IsOverlayGamepadIsolationEnabled;
		QamWindow qamWindow = this;
		int num2;
		if (!_spanMonitor)
		{
			if (runningGame != null && runningGame.IsCurrentlyRunning)
			{
				int? runningPid = runningGame.RunningPid;
				if (runningPid.HasValue && runningPid.GetValueOrDefault() > 4)
				{
					num2 = ((processIdResult == (uint)runningPid.Value) ? 1 : 0);
					goto IL_0170;
				}
			}
			num2 = 0;
		}
		else
		{
			num2 = 1;
		}
		goto IL_0170;
		IL_0170:
		qamWindow._avoidActivation = OverlayOutputIsolation.AvoidFocus(exclusiveState, flag4, isOverlayGamepadIsolationEnabled, (byte)num2 != 0);
		if (exclusiveState == ExclusiveState.Unknown && flag4)
		{
			WebUiBridge.LogDiag("[qam] full-monitor foreground + unknown exclusive state: preserving game focus");
		}
		PositionOnRightEdge();
		nint qamHandle = new WindowInteropHelper(this).Handle;
		base.Topmost = true;
		base.ShowActivated = !_avoidActivation;
		Show();
		if (_avoidActivation)
		{
			Win32Interop.ApplyNoActivateOverlayStyle(qamHandle);
			Win32Interop.ShowNoActivate(qamHandle);
			WebUiBridge.LogDiag($"[qam] show without activation (game overlay, d3dExcl={flag}, noFocusSteal=true)");
			LogForeground("show", qamHandle);
		}
		else
		{
			Activate();
			Win32Interop.ApplyFocusableTopmostOverlayStyle(qamHandle);
			Win32Interop.ForceForegroundOverlay(qamHandle);
			LogForeground("show", qamHandle);
		}
		bool wasReady = WebViewInitialized;
		try
		{
			Task<bool>? rebuilding = _rebuilding;
			if (rebuilding != null && !rebuilding.IsCompleted)
			{
				await rebuilding;
			}
			if (!base.IsVisible || epoch != _layoutEpoch)
			{
				return;
			}
			await (_webViewInitialization ?? (_webViewInitialization = InitializeWebViewCoreAsync()));
		}
		catch (Exception ex)
		{
			_webViewInitialization = null;
			WebViewInitialized = false;
			WebUiBridge.LogDiag("[qam] WebView2 init failed: " + ex.Message);
			// E10: 仅当本次呼出代次仍有效时回滚本次显示与手柄隔离，防止空侧栏残留并锁住游戏手柄
			if (epoch == _layoutEpoch)
			{
				HideWithoutRestoringGame(restoreController: true);
				_bridge.RaiseNotice("快捷侧栏初始化失败，已恢复手柄控制，可重新呼出重试");
			}
			throw;
		}
		if (!base.IsVisible || epoch != _layoutEpoch)
		{
			return;
		}
		_shownUtc = DateTime.UtcNow;
		try
		{
			var coreNow = QamWebView?.CoreWebView2;
			if (coreNow != null)
			{
				if (coreNow.IsSuspended)
				{
					coreNow.Resume();
				}
				if (coreNow.MemoryUsageTargetLevel != CoreWebView2MemoryUsageTargetLevel.Normal)
				{
					coreNow.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
				}
			}
		}
		catch
		{
		}
		PositionOnRightEdge();
		SyncWebViewScaleAndResize();
		_bridge.NotifyQamPresentation(visible: true);
		MaxTool.App.BackgroundWork.Observe(Task.Run(delegate
		{
			try
			{
				_bridge.RefreshActiveGameForOverlay();
			}
			catch
			{
			}
		}));
		MaxTool.App.BackgroundWork.Observe(CheckViewAsync("呼出", epoch, ++_checkId));
		if (_avoidActivation)
		{
			Win32Interop.ApplyNoActivateOverlayStyle(qamHandle);
			Win32Interop.ShowNoActivate(qamHandle);
		}
		else if (!Win32Interop.IsWindowOrChildForeground(qamHandle))
		{
			Activate();
			Win32Interop.ForceForegroundOverlay(qamHandle);
			FocusWebContent();
		}
		else
		{
			FocusWebContent();
		}
		if (!_avoidActivation)
		{
			await EnsureOverlayForegroundAsync(qamHandle, epoch);
			if (!base.IsVisible || epoch != _layoutEpoch)
			{
				return;
			}
		}
		StartOutsideCloseWatcher(qamHandle);
		this.ClosingShieldChanged?.Invoke();
	}

	private void RememberGameForeground()
	{
		nint num = Win32Interop.NativeGetForegroundWindow();
		Window mainWindow = Application.Current.MainWindow;
		nint num2 = ((mainWindow != null) ? new WindowInteropHelper(mainWindow).Handle : 0);
		nint handle = new WindowInteropHelper(this).Handle;
		if (num != 0 && num != num2 && num != handle)
		{
			Win32Interop.NativeGetWindowThreadProcessId(num, out var processIdResult);
			if (processIdResult != (uint)Environment.ProcessId && (!Win32Interop.IsShellOrDesktopWindow(num) || _lastForegroundBeforeShow == 0 || !ScreenPlacement.TryGetMonitor(_lastForegroundBeforeShow, out var monitor, out var _, out var _) || !IsWindowCoveringMonitor(_lastForegroundBeforeShow, monitor)))
			{
				_lastForegroundBeforeShow = num;
			}
		}
	}

	private bool CoversMonitor(nint window)
	{
		if (window != 0 && ScreenPlacement.TryGetMonitor(window, out var monitor, out var _, out var _))
		{
			return IsWindowCoveringMonitor(window, monitor);
		}
		return false;
	}

	private void FocusWebContent()
	{
		try
		{
			QamWebView.Focus();
			QamWebView.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
		}
		catch
		{
		}
	}

	private void LogForeground(string stage, nint qamHandle)
	{
		nint value = Win32Interop.NativeGetForegroundWindow();
		bool value2 = Win32Interop.IsWindowOrChildForeground(qamHandle);
		WebUiBridge.LogDiag($"[qam] {stage} mode={(_avoidActivation ? "noactivate" : "activate")} qam=0x{qamHandle:X} fg=0x{value:X} acquired={value2} game=0x{_lastForegroundBeforeShow:X}");
	}

	private async Task EnsureOverlayForegroundAsync(nint qamHandle, int epoch)
	{
		if (qamHandle == 0)
		{
			return;
		}
		for (int attempt = 1; attempt <= 3; attempt++)
		{
			if (Win32Interop.IsWindowOrChildForeground(qamHandle))
			{
				break;
			}
			try
			{
				Activate();
				Win32Interop.ForceForegroundOverlay(qamHandle);
				FocusWebContent();
			}
			catch (Exception ex)
			{
				WebUiBridge.LogDiag("[qam] foreground retry error: " + ex.Message);
			}
			bool flag = Win32Interop.IsWindowOrChildForeground(qamHandle);
			WebUiBridge.LogDiag($"[qam] foreground attempt={attempt}/{3} ok={flag} fg=0x{Win32Interop.NativeGetForegroundWindow():X} qam=0x{qamHandle:X}");
			if (flag)
			{
				break;
			}
			await Task.Delay(150);
			if (!base.IsVisible || epoch != _layoutEpoch)
			{
				break;
			}
		}
	}

	private void StartOutsideCloseWatcher(nint qamHandle)
	{
		StopOutsideCloseWatcher();
		if (qamHandle == 0)
		{
			return;
		}
		_outsideWatcher = new OutsideClickWatcher(qamHandle, delegate
		{
			base.Dispatcher.BeginInvoke((Action)delegate
			{
				if (!QamDialogGuard.IsActive && IsInteractiveVisible)
				{
					MaxTool.App.BackgroundWork.Observe(HideAndRestoreGameFocusAsync());
				}
			});
		});
		_outsideWatcher.Start();
	}

	private void StopOutsideCloseWatcher()
	{
		_outsideWatcher?.Dispose();
		_outsideWatcher = null;
	}

	internal static string RenderReport()
	{
		lock (History)
		{
			return "侧栏（最近 24 条，页面布局和绘制回调，非屏幕截图）：" + ((History.Count == 0) ? "暂无记录" : (Environment.NewLine + string.Join(Environment.NewLine, History)));
		}
	}

	private void TraceView(string status)
	{
		string text = $"{DateTime.Now:HH:mm:ss.fff} {status} {base.ActualWidth:F0}x{base.ActualHeight:F0}";
		lock (History)
		{
			if (History.Count >= 24)
			{
				History.Dequeue();
			}
			History.Enqueue(text);
		}
		WebUiBridge.LogDiag("[qam-health] " + text);
	}

	internal void RecheckPlacement(string reason)
	{
		if (!base.IsVisible)
		{
			return;
		}
		if (!Win32Interop.IsD3DExclusiveFullscreenActive() && !Win32Interop.IsFullscreenGameActive(out var _) && !CoversMonitor(_lastForegroundBeforeShow))
		{
			_avoidActivation = false;
		}
		PositionOnRightEdge();
		if (WebViewInitialized)
		{
			Task<bool>? rebuilding = _rebuilding;
			if (rebuilding == null || rebuilding.IsCompleted)
			{
				MaxTool.App.BackgroundWork.Observe(CheckViewAsync(reason, _layoutEpoch, ++_checkId));
			}
		}
	}

	private async Task CheckViewAsync(string reason, int epoch, int id)
	{
		try
		{
			TraceView(reason);
			for (int stage = 0; stage < 3; stage++)
			{
				if (!Current())
				{
					break;
				}
				WebView2 view = QamWebView;
				long until = Environment.TickCount64 + ((stage == 0) ? 2500 : 3000);
				string newValue = $"{id}:{stage}";
				string script = "(() => {\r\n  const visible = e => e && e.getClientRects().length &&\r\n    e.clientWidth > 0 && e.clientHeight > 0 &&\r\n    getComputedStyle(e).visibility === 'visible' &&\r\n    (!e.checkVisibility || e.checkVisibility({opacityProperty:true,visibilityProperty:true}));\r\n  if(document.hidden || !visible(document.querySelector('#qamRail .qam-rail-btn')) ||\r\n     !visible(document.querySelector('#mainView > *'))) return false;\r\n  if(window.__mtFrame === 'TOKEN') return true;\r\n  requestAnimationFrame(()=>window.__mtFrame='TOKEN');\r\n  return false;\r\n})()".Replace("TOKEN", newValue);
				while (Current() && view == QamWebView && Environment.TickCount64 < until)
				{
					await Task.Delay(120);
					if (!Current() || view != QamWebView)
					{
						return;
					}
					try
					{
						string text = await view.ExecuteScriptAsync(script).WaitAsync(TimeSpan.FromMilliseconds(Math.Max(1L, until - Environment.TickCount64)));
						if (!Current() || view != QamWebView)
						{
							return;
						}
						if (text == "true")
						{
							await Task.Delay(120);
							if (!Current() || view != QamWebView)
							{
								return;
							}
							bool? solidBlank = null;
							if (view.CoreWebView2 != null)
							{
								solidBlank = await IsLikelySolidBlankSurfaceAsync(view.CoreWebView2);
							}
							if (!Current() || view != QamWebView)
							{
								return;
							}
							if (solidBlank != false)
							{
								TraceView($"画面检测{(solidBlank == true ? "确认空白" : "未能完成")} stage={stage}，触发有界自愈");
								break;
							}
							TraceView($"布局及绘制回调正常 stage={stage}");
							return;
						}
					}
					catch (TimeoutException)
					{
						break;
					}
					catch (Exception ex2)
					{
						TraceView(ex2.GetType().Name);
					}
				}
				if (!Current() || view != QamWebView)
				{
					break;
				}
				switch (stage)
				{
				case 0:
					TraceView("未就绪，刷新侧栏");
					try
					{
						if (view?.CoreWebView2 != null) view.CoreWebView2.Reload();
					}
					catch (Exception ex3)
					{
						TraceView(ex3.GetType().Name);
					}
					break;
				case 1:
					TraceView("刷新后未就绪，重建侧栏");
					if (!(await RecoverBrowserViewOnlyAsync()))
					{
						TraceView("重建失败，收起空白侧栏并释放手柄接管");
						if (Current())
						{
							WebViewInitialized = false;
							_webViewInitialization = null;
							await base.Dispatcher.InvokeAsync(delegate
							{
								if (Current())
								{
									HideWithoutRestoringGame(restoreController: true);
								}
							});
						}
						return;
					}
					break;
				default:
					TraceView("重建后仍未就绪，收起空白侧栏并释放手柄接管");
					if (Current())
					{
						WebViewInitialized = false;
						_webViewInitialization = null;
						await base.Dispatcher.InvokeAsync(delegate
						{
							if (Current())
							{
								HideWithoutRestoringGame(restoreController: true);
							}
						});
					}
					break;
				}
			}
		}
		catch (Exception ex4)
		{
			TraceView("检查中断 " + ex4.GetType().Name);
		}
		bool Current()
		{
			if (base.IsVisible && epoch == _layoutEpoch)
			{
				return id == _checkId;
			}
			return false;
		}
	}

	private sealed class CaptureGate { public int Busy; }
	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CoreWebView2, CaptureGate> BlankSurfaceGates = new();

	private static async Task<bool?> IsLikelySolidBlankSurfaceAsync(CoreWebView2 core)
	{
		CaptureGate gate = BlankSurfaceGates.GetValue(core, _ => new CaptureGate());
		if (Interlocked.CompareExchange(ref gate.Busy, 1, 0) != 0)
		{
			return null;
		}
		MemoryStream ms = new MemoryStream();
		bool deferredCleanup = false;
		try
		{
			Task captureTask = core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
			try
			{
				await captureTask.WaitAsync(TimeSpan.FromMilliseconds(1500));
			}
			catch (TimeoutException)
			{
				deferredCleanup = true;
				_ = captureTask.ContinueWith(
					t =>
					{
						_ = t.Exception;
						try
						{
							ms.Dispose();
						}
						catch
						{
						}
						finally
						{
							Interlocked.Exchange(ref gate.Busy, 0);
						}
					},
					CancellationToken.None,
					TaskContinuationOptions.ExecuteSynchronously,
					TaskScheduler.Default);
				return null;
			}
			if (ms.Length < 128)
			{
				return null;
			}
			byte[] pngBytes = ms.ToArray();
			return await Task.Run(() => AnalyzeSolidBlankPng(pngBytes));
		}
		catch
		{
			return null;
		}
		finally
		{
			if (!deferredCleanup)
			{
				try
				{
					ms.Dispose();
				}
				catch
				{
				}
				finally
				{
					Interlocked.Exchange(ref gate.Busy, 0);
				}
			}
		}
	}

	private static bool AnalyzeSolidBlankPng(byte[] pngBytes)
	{
		using MemoryStream decodeStream = new MemoryStream(pngBytes, writable: false);
		using Bitmap bmp = new Bitmap(decodeStream);
		if (bmp.Width < 40 || bmp.Height < 40)
		{
			return false;
		}
		int[] xs = { bmp.Width / 5, bmp.Width / 2, (bmp.Width * 4) / 5 };
		int[] ys = { bmp.Height / 5, bmp.Height / 2, (bmp.Height * 4) / 5 };
		int minR = 255, maxR = 0, minG = 255, maxG = 0, minB = 255, maxB = 0;
		foreach (int y in ys)
		{
			foreach (int x in xs)
			{
				System.Drawing.Color c = bmp.GetPixel(x, y);
				if (c.R < minR) minR = c.R;
				if (c.R > maxR) maxR = c.R;
				if (c.G < minG) minG = c.G;
				if (c.G > maxG) maxG = c.G;
				if (c.B < minB) minB = c.B;
				if (c.B > maxB) maxB = c.B;
			}
		}
		return (maxR - minR) <= 6 && (maxG - minG) <= 6 && (maxB - minB) <= 6;
	}

	internal Task<bool> RecoverBrowserViewOnlyAsync()
	{
		Task<bool>? rebuilding = _rebuilding;
		if (rebuilding == null || rebuilding.IsCompleted)
		{
			return _rebuilding = RebuildViewAsync();
		}
		return rebuilding;
	}

	private async Task<bool> RebuildViewAsync()
	{
		int epoch = _layoutEpoch;
		WebView2 previous = QamWebView;
		if (!WebViewInitialized && !base.IsVisible && previous.CoreWebView2 == null)
		{
			return true;
		}
		WebView2 replacement = new WebView2
		{
			DefaultBackgroundColor = previous.DefaultBackgroundColor
		};
		try
		{
			RootBorder.Child = replacement;
			if (base.IsVisible)
			{
				await _bridge.AttachWebViewAsync(replacement, "qam").WaitAsync(TimeSpan.FromSeconds(6.0));
			}
			if (epoch != _layoutEpoch || previous != QamWebView)
			{
				if (RootBorder.Child == replacement)
				{
					RootBorder.Child = QamWebView;
				}
				_bridge.DetachWebView(replacement);
				replacement.Dispose();
				return false;
			}
			QamWebView = replacement;
			WebViewInitialized = base.IsVisible;
			_webViewInitialization = (WebViewInitialized ? Task.CompletedTask : null);
			TraceView("已替换侧栏组件");
			_bridge.DetachWebView(previous);
			try
			{
				previous.Dispose();
			}
			catch
			{
			}
			if (base.IsVisible)
			{
				ApplyBackdrop(_backdropMode, _lightBackdropTone);
			}
			return true;
		}
		catch (Exception ex)
		{
			if (QamWebView == replacement)
			{
				return true;
			}
			if (RootBorder.Child == replacement)
			{
				RootBorder.Child = QamWebView;
			}
			_bridge.DetachWebView(replacement);
			try
			{
				replacement.Dispose();
			}
			catch
			{
			}
			WebUiBridge.LogDiag("[ui] quick settings recovery failed: " + ex.GetType().Name);
			return false;
		}
	}

	private async Task InitializeWebViewCoreAsync()
	{
		Win32Interop.EnableRoundedCorners(new WindowInteropHelper(this).Handle);
		await _bridge.AttachWebViewAsync(QamWebView, "qam");
		WebViewInitialized = true;
		try
		{
			if (Math.Abs(QamWebView.ZoomFactor - 1.0) > 0.005)
			{
				QamWebView.ZoomFactor = 1.0;
			}
		}
		catch
		{
		}
		ApplyBackdrop(_backdropMode, _lightBackdropTone);
	}

	public void HideWithoutRestoringGame(bool restoreController = true)
	{
		StopOutsideCloseWatcher();
		_layoutEpoch++;
		_closeShieldActive = false;
		base.Opacity = 1.0;
		base.IsHitTestVisible = true;
		if (base.IsVisible)
		{
			Hide();
		}
		PositionOnRightEdge();
		if (restoreController)
		{
			_bridge.RestoreMutedGameControllerInput();
		}
		_avoidActivation = (_spanMonitor = false);
		_bridge.NotifyQamPresentation(visible: false);
		this.ClosingShieldChanged?.Invoke();
	}

	public void HideAndRestoreGameFocus()
	{
		MaxTool.App.BackgroundWork.Observe(HideAndRestoreGameFocusAsync());
	}

	public async Task HideAndRestoreGameFocusAsync(Func<bool>? isButtonHeldOverride = null, bool forceShield = false)
	{
		if (!base.IsVisible || _closeShieldActive)
		{
			return;
		}
		StopOutsideCloseWatcher();
		int epoch = ++_layoutEpoch;
		Func<bool> func = isButtonHeldOverride ?? ((Func<bool>)(() => XInputInterop.HasAnyActiveButtonOrTrigger(30) || (Win32Interop.NativeGetAsyncKeyState(27) & 0x8000) != 0));
		bool flag = forceShield || FrontendFocusArbitrator.ShouldEngageCloseFocusShield(func(), XInputInterop.MillisecondsSinceLastButtonOrTrigger(), (Win32Interop.NativeGetAsyncKeyState(27) & 0x8000) != 0);
		if (flag)
		{
			flag = !(await HoldFocusShieldAsync(epoch, func));
		}
		if (!flag)
		{
			_closeShieldActive = false;
			base.Opacity = 1.0;
			base.IsHitTestVisible = true;
			Hide();
			PositionOnRightEdge();
			_bridge.RestoreMutedGameControllerInput();
			if (!_avoidActivation && _lastForegroundBeforeShow != 0 && Win32Interop.NativeIsWindow(_lastForegroundBeforeShow))
			{
				Win32Interop.RestoreWindowFocusIfValid(_lastForegroundBeforeShow);
			}
			_avoidActivation = (_spanMonitor = false);
			_bridge.NotifyQamPresentation(visible: false);
			this.ClosingShieldChanged?.Invoke();
		}
	}

	private async Task<bool> HoldFocusShieldAsync(int epoch, Func<bool> stillHeld)
	{
		_closeShieldActive = true;
		base.IsHitTestVisible = false;
		nint handle = new WindowInteropHelper(this).Handle;
		base.Left = -32000.0;
		base.Top = -32000.0;
		Win32Interop.ParkWindowOffscreenNoActivate(handle);
		this.ClosingShieldChanged?.Invoke();
		DateTime deadline = DateTime.UtcNow.AddMilliseconds(2500.0);
		int releasedMs = 0;
		while (DateTime.UtcNow < deadline && epoch == _layoutEpoch)
		{
			if (stillHeld())
			{
				releasedMs = 0;
			}
			else
			{
				releasedMs += 10;
				if (releasedMs >= 160)
				{
					break;
				}
			}
			await Task.Delay(10);
		}
		return epoch == _layoutEpoch;
	}

	public void RepositionOnRightEdge()
	{
		PositionOnRightEdge();
	}

	private void PositionOnRightEdge()
	{
		try
		{
			nint num = EnsureSelfHwnd();
			if (num != 0)
			{
				nint num2 = ScreenPlacement.ResolveAnchor(_lastForegroundBeforeShow, num);
				if (num2 != 0 && ScreenPlacement.TryGetMonitor(num2, out var monitor, out var work, out var dpi))
				{
					int userWidth = _bridge.Settings.QamWidthDip;
					double defaultWidth = EdgePanelMetrics.PanelWidthDip(monitor.Width, dpi);
					_panelWidthDip = (userWidth >= 260) ? Math.Clamp((double)userWidth, 260.0, Math.Max(480.0, defaultWidth)) : defaultWidth;
					nint hwnd;
					bool flag = Win32Interop.IsFullscreenGameActive(out hwnd) || IsWindowCoveringMonitor(_lastForegroundBeforeShow, monitor);
					ScreenPlacement.Rect work2 = (flag ? monitor : work);
					ScreenPlacement.PlaceAtRightEdge(this, work2, dpi, _panelWidthDip);
					UpdateLayout();
					if (QamWebView != null && WebViewInitialized)
					{
						try
						{
							if (Math.Abs(QamWebView.ZoomFactor - 1.0) > 0.005)
							{
								QamWebView.ZoomFactor = 1.0;
							}
						}
						catch
						{
						}
					}
					WebUiBridge.LogDiag($"[qam] place mode={(flag ? "monitor" : "work")} rect={work2.Left},{work2.Top},{work2.Width}x{work2.Height} dpi={dpi} panelDip={_panelWidthDip:0}");
				}
			}
		}
		catch (Exception ex)
		{
			WebUiBridge.LogDiag("[qam] position failed: " + ex.Message);
		}
	}

	private static bool IsWindowCoveringMonitor(nint hwnd, ScreenPlacement.Rect monitor)
	{
		if (hwnd == 0 || !Win32Interop.NativeIsWindow(hwnd) || Win32Interop.NativeIsIconic(hwnd))
		{
			return false;
		}
		if (Win32Interop.IsShellOrDesktopWindow(hwnd))
		{
			return false;
		}
		Win32Interop.NativeGetWindowThreadProcessId(hwnd, out var processIdResult);
		if (processIdResult == (uint)Environment.ProcessId)
		{
			return false;
		}
		if (!Win32Interop.NativeGetWindowRect(hwnd, out var rect))
		{
			return false;
		}
		if (rect.Left <= monitor.Left + 4 && rect.Top <= monitor.Top + 4 && rect.Right >= monitor.Right - 4)
		{
			return rect.Bottom >= monitor.Bottom - 4;
		}
		return false;
	}

	private nint EnsureSelfHwnd()
	{
		WindowInteropHelper windowInteropHelper = new WindowInteropHelper(this);
		if (windowInteropHelper.Handle == 0)
		{
			windowInteropHelper.EnsureHandle();
		}
		return windowInteropHelper.Handle;
	}

	}
