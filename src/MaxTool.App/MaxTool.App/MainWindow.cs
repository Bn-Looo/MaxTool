using System;
using System.CodeDom.Compiler;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using MaxTool.App.Bridge;
using MaxTool.App.Native;
using MaxTool.Core.Config;
using MaxTool.Core.Models;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;

namespace MaxTool.App;

public partial class MainWindow : Window
{
	private readonly record struct WindowedFrame(WindowStyle Style, WindowState State, ResizeMode Resize, WindowChrome? Chrome, Rect Bounds);

	private const double ResizeGripThickness = 6.0;

	private readonly WebUiBridge _bridge;

	private Task? _initTask;

	private bool _closeAllowed;

	private bool _fullscreen;

	private WindowedFrame? _windowedFrame;

	private WindowBackdropMode _backdropMode;

	private bool _lightSurface;

	private System.Windows.Size _launchSize = System.Windows.Size.Empty;

	private bool _scaleProbeBusy;

	private bool _displayWatchOn;

	private int _refitToken;

	private bool _webViewRevealed;

	private bool _windowPlacementReady;

	private int _placementSaveToken;

	private int _lowMemUnloadToken;

	private bool _unloadedForLowMem;

	private Task? _recreateTask;

	public bool WebViewInitialized { get; private set; }

	public event Action? CloseToTrayRequested;

	public Task EnsureInitializedOffscreenForVerifyAsync()
	{
		if (_bridge.SuppressHardwareCleanupOnDispose)
		{
			ConsoleWebView.Visibility = Visibility.Visible;
			StartupLoadingPanel.Visibility = Visibility.Collapsed;
			_webViewRevealed = true;
		}
		return _initTask ?? (_initTask = InitializeWebViewCoreAsync());
	}

	private async Task InitializeWebViewCoreAsync()
	{
		await _bridge.AttachWebViewAsync(ConsoleWebView, "console");
		WebViewInitialized = true;
		ApplyBackdrop(_backdropMode, _lightSurface);
		ApplyUiZoom(_bridge.Settings.UiZoomPercent);
		MaxTool.App.BackgroundWork.Observe(VerifyPageScaleAsync());
	}

	private void WatchDisplayChanges()
	{
		if (!_displayWatchOn)
		{
			_displayWatchOn = true;
			base.DpiChanged += delegate
			{
				OnDisplayMetricChanged();
			};
			SystemEvents.DisplaySettingsChanged += HandleDisplaySettingsChanged;
		}
	}

	private void StopDisplayWatch()
	{
		if (_displayWatchOn)
		{
			SystemEvents.DisplaySettingsChanged -= HandleDisplaySettingsChanged;
			_displayWatchOn = false;
		}
	}

	private void HandleDisplaySettingsChanged(object? sender, EventArgs e)
	{
		if (!base.Dispatcher.CheckAccess())
		{
			try
			{
				base.Dispatcher.BeginInvoke(new Action(OnDisplayMetricChanged));
				return;
			}
			catch
			{
				return;
			}
		}
		OnDisplayMetricChanged();
	}

	private void OnDisplayMetricChanged()
	{
		MaxTool.App.BackgroundWork.Observe(VerifyPageScaleAsync());
		QueueWorkAreaRefit();
	}

	private void QueueWorkAreaRefit()
	{
		MaxTool.App.BackgroundWork.Observe(RefitWorkAreaAsync(++_refitToken));
	}

	private async Task RefitWorkAreaAsync(int token)
	{
		await Task.Delay(700);
		if (token != _refitToken)
		{
			return;
		}
		await base.Dispatcher.InvokeAsync(delegate
		{
			if (base.IsLoaded && !_fullscreen && base.WindowState == WindowState.Normal)
			{
				nint handle = new WindowInteropHelper(this).Handle;
				if (handle != 0)
				{
					Win32Interop.FitWindowToMonitorWorkArea(handle);
				}
			}
		});
	}

	private async Task VerifyPageScaleAsync()
	{
		if (_scaleProbeBusy || !WebViewInitialized)
		{
			return;
		}
		_scaleProbeBusy = true;
		try
		{
			await Task.Delay(700);
			if (ConsoleWebView?.CoreWebView2 != null)
			{
				double dpiScaleX = VisualTreeHelper.GetDpi(this).DpiScaleX;
				double num = ((ConsoleWebView.ZoomFactor > 0.1) ? ConsoleWebView.ZoomFactor : 1.0);
				double expectedScale = dpiScaleX * num;
				double num2 = await _bridge.GetPageDevicePixelRatioAsync(ConsoleWebView);
				if (!(num2 <= 0.0) && !(Math.Abs(num2 - expectedScale) < 0.03))
				{
					await RecreateWebViewAsync();
				}
			}
		}
		catch (Exception)
		{
		}
		finally
		{
			_scaleProbeBusy = false;
		}
	}

	private Task RecreateWebViewAsync()
	{
		Task? existing = _recreateTask;
		if (existing != null && !existing.IsCompleted)
		{
			return existing;
		}
		Task task = RecreateWebViewCoreAsync();
		_recreateTask = task;
		return task;
	}

	private long _recreateGeneration;

	private async Task RecreateWebViewCoreAsync()
	{
		long gen = Interlocked.Increment(ref _recreateGeneration);
		WebView2? previous = ConsoleWebView;
		bool flag = base.WindowState == WindowState.Maximized && !_fullscreen;
		Thickness margin = new Thickness((flag || _fullscreen) ? 0.0 : 6.0);
		bool useBackdrop = _backdropMode != 0 && Win32Interop.IsWin11BackdropSupported();
		System.Windows.Media.Color surf = SurfaceColor(_lightSurface);
		System.Drawing.Color defaultBackgroundColor = (useBackdrop
			? System.Drawing.Color.Transparent
			: System.Drawing.Color.FromArgb(255, surf.R, surf.G, surf.B));
		bool wasReady = WebViewInitialized;
		Task? oldInit = _initTask;
		WebView2 replacement = new WebView2
		{
			DefaultBackgroundColor = defaultBackgroundColor,
			Margin = margin,
			Visibility = Visibility.Hidden
		};
		var navDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		void OnNavCompleted(object? _, CoreWebView2NavigationCompletedEventArgs e)
		{
			navDone.TrySetResult(e.IsSuccess);
		}
		replacement.NavigationCompleted += OnNavCompleted;
		WatchConsolePresentation(replacement);
		RootGrid.Children.Insert(0, replacement);
		WebViewInitialized = false;
		_initTask = null;
		bool navOk = false;
		try
		{
			await _bridge.AttachWebViewAsync(replacement, "console");
			// E08: 必须等待本代新页面真实导航成功后再切换与销毁旧页，超时或失败绝不误报成功
			Task winner = await Task.WhenAny(navDone.Task, Task.Delay(3500));
			navOk = ReferenceEquals(winner, navDone.Task) && await navDone.Task;
			if (!navOk || Volatile.Read(ref _recreateGeneration) != gen)
			{
				throw new InvalidOperationException(navOk ? "WebView2 重建已被更新代次取代" : "WebView2 新页面导航失败或超时");
			}
		}
		catch
		{
			replacement.NavigationCompleted -= OnNavCompleted;
			_bridge.DetachWebView(replacement);
			RootGrid.Children.Remove(replacement);
			try
			{
				replacement.Dispose();
			}
			catch
			{
			}
			_initTask = oldInit;
			WebViewInitialized = wasReady;
			throw;
		}
		finally
		{
			replacement.NavigationCompleted -= OnNavCompleted;
		}
		// E07 / MT2106-006: 先撤下兜底页再显露新 WebView，避免兜底页挡住 RevealWebViewIfReady 导致恢复后黑屏
		ConsoleWebView = replacement;
		_unloadedForLowMem = false;
		_webViewRevealed = false;
		WebViewInitialized = true;
		SyncChromePadding();
		ApplyBackdrop(_backdropMode, _lightSurface);
		ApplyUiZoom(_bridge.Settings.UiZoomPercent);
		HideStartupFallback();
		RevealWebViewIfReady();
		NotifyConsolePresentation(replacement);
		if (previous != null && !ReferenceEquals(previous, replacement))
		{
			_bridge.DetachWebView(previous);
			RootGrid.Children.Remove(previous);
			try
			{
				previous.Dispose();
			}
			catch
			{
			}
		}
		if (base.IsVisible && base.WindowState != WindowState.Minimized)
		{
			try { replacement.Focus(); } catch { }
		}
	}

	internal async Task<bool> RecoverBrowserViewOnlyAsync()
	{
		if (!WebViewInitialized && !base.IsVisible && ConsoleWebView.CoreWebView2 == null)
		{
			return true;
		}
		try
		{
			await RecreateWebViewAsync();
			HideStartupFallback();
			RevealWebViewIfReady();
			if (ConsoleWebView.Visibility != Visibility.Visible)
			{
				ConsoleWebView.Visibility = Visibility.Visible;
				_webViewRevealed = true;
			}
			return true;
		}
		catch (Exception ex)
		{
			ShowStartupFallback(null, "界面暂时没恢复，可以重试。");
			WebUiBridge.LogDiag("[ui] main view recovery failed: " + ex.GetType().Name);
			return false;
		}
	}

	private async void OnWindowLoadedAsync(object sender, RoutedEventArgs e)
	{
		StartupGuard.TraceStartup("mainwindow-loaded");
		StartupGuard.MarkMainWindowLoaded();
		nint handle = new WindowInteropHelper(this).Handle;
		if (_bridge.Settings.ConsoleWindowMaximized && !_fullscreen)
		{
			base.WindowState = WindowState.Maximized;
		}
		else
		{
			RefitAfterDpiContext();
			_launchSize = new System.Windows.Size(base.Width, base.Height);
			Win32Interop.FitWindowToMonitorWorkArea(handle);
			QueueWorkAreaRefit();
		}
		WatchDisplayChanges();
		WebUiBridge.LogDiag($"[dpi] wpfScale={VisualTreeHelper.GetDpi(this).DpiScaleX:0.##} wa={SystemParameters.WorkArea.Width:0}x{SystemParameters.WorkArea.Height:0} actual={base.ActualWidth:0}x{base.ActualHeight:0} win32dpi={Win32Interop.GetDpiForWindowSafe(handle)}");
		MaxTool.App.BackgroundWork.Observe(base.Dispatcher.InvokeAsync(delegate
		{
			if (base.WindowState == WindowState.Normal)
			{
				_launchSize = new System.Windows.Size(base.ActualWidth, base.ActualHeight);
			}
			_windowPlacementReady = true;
		}, DispatcherPriority.ApplicationIdle).Task);
		Win32Interop.EnableRoundedCorners(handle);
		ApplyBackdrop(_bridge.CurrentWindowBackdrop, UiThemeCatalog.IsLight(_bridge.Settings.UiTheme));
		RoundedCornerOverlay.Apply(_bridge.Settings.RoundedCornerEnabled, _bridge.Settings.RoundedCornerRadius, _bridge.Settings.RoundedCornerInk);
		await BootWebViewAsync();
	}

	internal const double PreferredMinWidthDip = 880.0;
	internal const double PreferredMinHeightDip = 520.0;
	internal const double FloorMinWidthDip = 320.0;
	internal const double FloorMinHeightDip = 260.0;

	/// <summary>
	/// 根据当前显示器可用工作区（DIP）计算主窗实际最小尺寸与最大安全尺寸，
	/// 防止小屏高缩放（如 1280x720@200% = 640x360 DIP）下固定 880x520 溢出屏幕。
	/// </summary>
	internal static (double MinW, double MinH, double MaxW, double MaxH) ComputeWorkAreaBoundsDip(Rect workArea, double marginW = 16.0, double marginH = 16.0)
	{
		double availW = (workArea.Width > 0.0 && double.IsFinite(workArea.Width)) ? Math.Max(FloorMinWidthDip, workArea.Width - marginW) : PreferredMinWidthDip;
		double availH = (workArea.Height > 0.0 && double.IsFinite(workArea.Height)) ? Math.Max(FloorMinHeightDip, workArea.Height - marginH) : PreferredMinHeightDip;
		// 若工作区本身小于 320x260，严格不得大于工作区
		if (workArea.Width > 0.0 && double.IsFinite(workArea.Width) && availW > workArea.Width) availW = workArea.Width;
		if (workArea.Height > 0.0 && double.IsFinite(workArea.Height) && availH > workArea.Height) availH = workArea.Height;
		double minW = Math.Min(PreferredMinWidthDip, availW);
		double minH = Math.Min(PreferredMinHeightDip, availH);
		return (minW, minH, availW, availH);
	}

	private Rect ResolveCurrentMonitorWorkAreaDip()
	{
		try
		{
			nint hwnd = new WindowInteropHelper(this).Handle;
			if (hwnd != IntPtr.Zero && Win32Interop.TryGetMonitorWorkAreaForWindow(hwnd, out int left, out int top, out int right, out int bottom))
			{
				DpiScale dpi = VisualTreeHelper.GetDpi(this);
				double sx = dpi.DpiScaleX > 0.1 ? dpi.DpiScaleX : 1.0;
				double sy = dpi.DpiScaleY > 0.1 ? dpi.DpiScaleY : 1.0;
				double w = (right - left) / sx;
				double h = (bottom - top) / sy;
				if (w > 100.0 && h > 100.0)
				{
					return new Rect(left / sx, top / sy, w, h);
				}
			}
		}
		catch
		{
		}
		return SystemParameters.WorkArea;
	}

	private void SyncAdaptiveMinBounds(Rect workArea, double marginW = 16.0, double marginH = 16.0)
	{
		var (minW, minH, _, _) = ComputeWorkAreaBoundsDip(workArea, marginW, marginH);
		base.MinWidth = minW;
		base.MinHeight = minH;
	}

	private void RefitAfterDpiContext()
	{
		Rect workArea = ResolveCurrentMonitorWorkAreaDip();
		SyncAdaptiveMinBounds(workArea, 16.0, 16.0);
		var (minW, minH, maxW, maxH) = ComputeWorkAreaBoundsDip(workArea, 16.0, 16.0);
		if (workArea.Width > 0.0 && base.Width > maxW)
		{
			base.Width = Math.Clamp(maxW, minW, maxW);
		}
		if (workArea.Height > 0.0 && base.Height > maxH)
		{
			base.Height = Math.Clamp(maxH, minH, maxH);
		}
		if (workArea.Width > 0.0 && base.WindowState == WindowState.Normal && double.IsFinite(base.Left) && double.IsFinite(base.Top))
		{
			double maxLeft = Math.Max(workArea.Left, workArea.Right - base.Width);
			double maxTop = Math.Max(workArea.Top, workArea.Bottom - base.Height);
			if (base.Left < workArea.Left || base.Left > maxLeft) base.Left = Math.Clamp(base.Left, workArea.Left, maxLeft);
			if (base.Top < workArea.Top || base.Top > maxTop) base.Top = Math.Clamp(base.Top, workArea.Top, maxTop);
		}
	}

	private async Task BootWebViewAsync()
	{
		using CancellationTokenSource revealCts = new CancellationTokenSource();
		CancellationToken ct = revealCts.Token;
		MaxTool.App.BackgroundWork.Observe(Task.Run(async delegate
		{
			try
			{
				await Task.Delay(2500, ct).ConfigureAwait(continueOnCapturedContext: false);
				if (!ct.IsCancellationRequested)
				{
					RevealWebViewIfReady();
				}
			}
			catch (OperationCanceledException)
			{
			}
		}, ct));
		try
		{
			await EnsureInitializedOffscreenForVerifyAsync();
			HideStartupFallback();
		}
		catch (Exception ex)
		{
			revealCts.Cancel();
			StartupLoadingPanel.Visibility = Visibility.Collapsed;
			WebUiBridge.LogDiag("[startup] WebView2 init FAILED " + ex);
			if (StartupGuard.IsWebView2FileMissing(ex))
			{
				StartupGuard.ReportWebView2RuntimeBroken(ex);
				ShowStartupFallback(ex, "界面引擎（WebView2）的运行时文件缺失，界面无法加载。\n修复：重装 Microsoft Edge WebView2 运行时（或到「已安装的应用」里修复它），装完点「重试」。\nhttps://go.microsoft.com/fwlink/p/?LinkId=2124703");
			}
			else
			{
				StartupGuard.Handle("WebView2Init", ex);
				ShowStartupFallback(ex, "界面引擎（WebView2）启动失败。");
			}
		}
	}

	public void ShowStartupFallback(Exception? ex, string headline)
	{
		Exception? ex2 = ex;
		string headline2 = headline;
		if (base.Dispatcher.CheckAccess())
		{
			ApplyFallback(ex2, headline2);
			return;
		}
		try
		{
			base.Dispatcher.BeginInvoke((Action)delegate
			{
				ApplyFallback(ex2, headline2);
			});
		}
		catch
		{
		}
	}

	private void ApplyFallback(Exception? ex, string headline)
	{
		try
		{
			string text = Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "WebView2");
			StartupFallbackMessage.Text = headline + ((ex == null) ? string.Empty : ("\n原因：" + ex.GetType().Name + " - " + ex.Message)) + "\n\n先点「重试」；仍然不行就点「清理界面缓存后重试」（会重建界面缓存，游戏库和设置不受影响）。";
			StartupFallbackPath.Text = "界面缓存：" + text + "\n日志目录：" + SafeLogsPath();
			StartupFallbackPanel.Visibility = Visibility.Visible;
		}
		catch
		{
		}
	}

	public void HideStartupFallback()
	{
		if (base.Dispatcher.CheckAccess())
		{
			StartupFallbackPanel.Visibility = Visibility.Collapsed;
			return;
		}
		try
		{
			base.Dispatcher.BeginInvoke((Func<Visibility>)(() => StartupFallbackPanel.Visibility = Visibility.Collapsed));
		}
		catch
		{
		}
	}

	private void PresentBrowserFailure(string detail)
	{
		ShowStartupFallback(null, "界面引擎反复启动失败，已停止自动重启。\n" + detail);
	}

	private static string SafeLogsPath()
	{
		try
		{
			return MaxToolPaths.ResolveLogsDirectory();
		}
		catch
		{
			return Path.Combine(Path.GetTempPath(), "MaxTool-logs");
		}
	}

	private async void OnRetryWebViewClick(object sender, RoutedEventArgs e)
	{
		await RetryWebViewAsync(clearProfile: false);
	}

	private async void OnResetWebViewCacheClick(object sender, RoutedEventArgs e)
	{
		await RetryWebViewAsync(clearProfile: true);
	}

	private void OnFixWebViewRuntimeClick(object sender, RoutedEventArgs e)
	{
		try
		{
			Process.Start(new ProcessStartInfo("https://go.microsoft.com/fwlink/p/?LinkId=2124703")
			{
				UseShellExecute = true
			});
		}
		catch (Exception ex)
		{
			WebUiBridge.LogDiag("[startup] open WebView2 download page failed " + ex.Message);
		}
	}

	private async Task RetryWebViewAsync(bool clearProfile)
	{
		BtnRetryWebView.IsEnabled = false;
		BtnResetWebViewCache.IsEnabled = false;
		try
		{
			if (clearProfile)
			{
				_bridge.MoveWebView2ProfileAside("manual-reset");
			}
			_initTask = null;
			WebViewInitialized = false;
			if (_unloadedForLowMem)
			{
				await RecreateWebViewAsync();
			}
			else
			{
				await EnsureInitializedOffscreenForVerifyAsync();
			}
			HideStartupFallback();
		}
		catch (Exception ex)
		{
			WebUiBridge.LogDiag("[startup] WebView2 retry FAILED " + ex);
			ShowStartupFallback(ex, StartupGuard.IsWebView2FileMissing(ex) ? "重试仍然失败：WebView2 运行时的程序文件缺失，重试和清缓存都修不好。\n请重装 Microsoft Edge WebView2 运行时后再点「重试」：\nhttps://go.microsoft.com/fwlink/p/?LinkId=2124703" : "重试仍然失败。");
		}
		finally
		{
			BtnRetryWebView.IsEnabled = true;
			BtnResetWebViewCache.IsEnabled = true;
		}
	}

	private void OnOpenLogsClick(object sender, RoutedEventArgs e)
	{
		try
		{
			string text = SafeLogsPath();
			Directory.CreateDirectory(text);
			Process.Start(new ProcessStartInfo(text)
			{
				UseShellExecute = true
			});
		}
		catch (Exception ex)
		{
			WebUiBridge.LogDiag("[startup] open logs dir failed: " + ex.Message);
		}
	}

	public MainWindow(WebUiBridge bridge)
	{
		StartupGuard.TraceStartup("mainwindow-ctor-enter");
		_bridge = bridge;
		InitializeComponent();
		DropChromeWhenCompositionUnavailable();
		_backdropMode = bridge.CurrentWindowBackdrop;
		_lightSurface = UiThemeCatalog.IsLight(bridge.Settings.UiTheme);
		base.StateChanged += delegate
		{
			SyncChromePadding();
			NotifyConsolePresentation(ConsoleWebView);
			QueueSaveWindowPlacement();
		};
		base.SizeChanged += delegate
		{
			QueueSaveWindowPlacement();
		};
		base.IsVisibleChanged += delegate
		{
			NotifyConsolePresentation(ConsoleWebView);
		};
		WatchConsolePresentation(ConsoleWebView);
		SyncChromePadding();
		ApplySavedWindowPlacementBeforeShow();
		StartupGuard.TraceStartup("mainwindow-ctor-done");
		base.Loaded += OnWindowLoadedAsync;
		WebUiBridge.BrowserDeadUnrecoverable += PresentBrowserFailure;
		_bridge.UiMemoryModeChanged += HandleUiMemoryModeChanged;
		base.Closed += delegate
		{
			WebUiBridge.BrowserDeadUnrecoverable -= PresentBrowserFailure;
			_bridge.UiMemoryModeChanged -= HandleUiMemoryModeChanged;
		};
	}

	private void WatchConsolePresentation(WebView2 view)
	{
		WebView2 view2 = view;
		view2.NavigationCompleted += delegate(object? _, CoreWebView2NavigationCompletedEventArgs e)
		{
			if (e.IsSuccess && view2 == ConsoleWebView)
			{
				RevealWebViewIfReady();
				NotifyConsolePresentation(view2);
			}
		};
	}

	public void RevealWebViewIfReady()
	{
		if (!base.Dispatcher.CheckAccess())
		{
			try
			{
				base.Dispatcher.BeginInvoke(new Action(RevealWebViewIfReady));
				return;
			}
			catch
			{
				return;
			}
		}
		if (!_webViewRevealed && StartupFallbackPanel.Visibility != 0)
		{
			_webViewRevealed = true;
			ConsoleWebView.Visibility = Visibility.Visible;
			StartupLoadingPanel.Visibility = Visibility.Collapsed;
			ApplyBackdrop(_backdropMode, _lightSurface);
		}
	}

	public void DisposeWebViewForExit()
	{
		try
		{
			_bridge.DetachWebView(ConsoleWebView);
			ConsoleWebView?.Dispose();
		}
		catch
		{
		}
	}

	private void HandleUiMemoryModeChanged(string mode)
	{
		base.Dispatcher.BeginInvoke(new Action(delegate
		{
			if (string.Equals(mode, "ultra", StringComparison.OrdinalIgnoreCase))
			{
				if (!base.IsVisible && !_unloadedForLowMem && WebViewInitialized && !_bridge.SuppressHardwareCleanupOnDispose)
				{
					_ = ScheduleLowMemUnloadAsync(Interlocked.Increment(ref _lowMemUnloadToken));
				}
			}
			else
			{
				Interlocked.Increment(ref _lowMemUnloadToken);
			}
		}));
	}

	private async Task ScheduleLowMemUnloadAsync(int token)
	{
		try
		{
			await Task.Delay(TimeSpan.FromMinutes(3)).ConfigureAwait(false);
			if (Volatile.Read(ref _lowMemUnloadToken) != token)
			{
				return;
			}
			await base.Dispatcher.InvokeAsync(delegate
			{
				if (Volatile.Read(ref _lowMemUnloadToken) == token && !base.IsVisible && WebViewInitialized && !_unloadedForLowMem && !_bridge.SuppressHardwareCleanupOnDispose && string.Equals(WebUiBridge.NormalizeUiMemoryMode(_bridge.Settings.UiMemoryMode), "ultra", StringComparison.OrdinalIgnoreCase))
				{
					UnloadWebViewForLowMem();
				}
			});
		}
		catch
		{
		}
	}

	private void UnloadWebViewForLowMem()
	{
		try
		{
			WebView2? prev = ConsoleWebView;
			_unloadedForLowMem = true;
			WebViewInitialized = false;
			_initTask = null;
			_webViewRevealed = false;
			if (prev != null)
			{
				_bridge.DetachWebView(prev);
				RootGrid.Children.Remove(prev);
				try { prev.Dispose(); } catch { }
			}
			if (StartupLoadingPanel != null)
			{
				StartupLoadingPanel.Visibility = Visibility.Visible;
			}
			WebUiBridge.LogDiag("[ui-mem] ultra mode unloaded hidden main WebView2 after 3min");
		}
		catch (Exception ex)
		{
			WebUiBridge.LogDiag("[ui-mem] unload failed: " + ex.Message);
		}
	}

	private void NotifyConsolePresentation(WebView2 view)
	{
		bool flag = base.IsVisible && base.WindowState != WindowState.Minimized;
		_bridge.NotifyConsolePresentation(flag);
		if (base.IsVisible)
		{
			Interlocked.Increment(ref _lowMemUnloadToken);
			if (_unloadedForLowMem)
			{
				_ = RecreateWebViewAsync().ContinueWith(t =>
				{
					if (!t.IsFaulted)
					{
						base.Dispatcher.BeginInvoke(new Action(delegate
						{
							HideStartupFallback();
							RevealWebViewIfReady();
						}));
					}
					else
					{
						Exception ex = t.Exception?.GetBaseException() ?? new InvalidOperationException("重建主界面失败");
						WebUiBridge.LogDiag("[ui-mem] recreate after ultra unload failed: " + ex.Message);
						base.Dispatcher.BeginInvoke(new Action(delegate
						{
							_unloadedForLowMem = true;
							ShowStartupFallback(ex, "轻量内存模式重新加载主界面失败，请点击「重试」。");
						}));
					}
				});
				return;
			}
		}
		else if (!_unloadedForLowMem && WebViewInitialized && !_bridge.SuppressHardwareCleanupOnDispose && string.Equals(WebUiBridge.NormalizeUiMemoryMode(_bridge.Settings.UiMemoryMode), "ultra", StringComparison.OrdinalIgnoreCase))
		{
			_ = ScheduleLowMemUnloadAsync(Interlocked.Increment(ref _lowMemUnloadToken));
		}
		if (_unloadedForLowMem || view == null)
		{
			return;
		}
		try
		{
			view.CoreWebView2?.PostWebMessageAsJson(flag ? "{\"type\":\"event\",\"eventName\":\"consolePresentation\",\"data\":{\"visible\":true}}" : "{\"type\":\"event\",\"eventName\":\"consolePresentation\",\"data\":{\"visible\":false}}");
		}
		catch (Exception ex) when (((ex is InvalidOperationException || ex is COMException) ? 1 : 0) != 0)
		{
		}
	}

	internal bool IsUnloadedForLowMem => _unloadedForLowMem;

	private void ApplySavedWindowPlacementBeforeShow()
	{
		double consoleWindowWidth = _bridge.Settings.ConsoleWindowWidth;
		double consoleWindowHeight = _bridge.Settings.ConsoleWindowHeight;
		Rect workArea = ResolveCurrentMonitorWorkAreaDip();
		SyncAdaptiveMinBounds(workArea, 16.0, 16.0);
		var (minW, minH, maxW, maxH) = ComputeWorkAreaBoundsDip(workArea, 16.0, 16.0);
		if (double.IsFinite(consoleWindowWidth) && double.IsFinite(consoleWindowHeight) && consoleWindowWidth >= FloorMinWidthDip && consoleWindowHeight >= FloorMinHeightDip)
		{
			double max = ((workArea.Width > 0.0) ? maxW : consoleWindowWidth);
			double max2 = ((workArea.Height > 0.0) ? maxH : consoleWindowHeight);
			base.Width = Math.Clamp(consoleWindowWidth, minW, Math.Max(minW, max));
			base.Height = Math.Clamp(consoleWindowHeight, minH, Math.Max(minH, max2));
		}
		else
		{
			TrimInitialSize();
		}
		if (_bridge.Settings.ConsoleWindowMaximized && !_fullscreen)
		{
			base.WindowState = WindowState.Maximized;
		}
	}

	private void QueueSaveWindowPlacement()
	{
		if (_windowPlacementReady && !_fullscreen && base.WindowState != WindowState.Minimized && base.IsLoaded)
		{
			SaveWindowPlacementDebouncedAsync(++_placementSaveToken);
		}
	}

	private async void SaveWindowPlacementDebouncedAsync(int token)
	{
		await Task.Delay(350);
		if (token == _placementSaveToken)
		{
			await base.Dispatcher.InvokeAsync(SaveWindowPlacementNow);
		}
	}

	private void SaveWindowPlacementNow()
	{
		if (!_fullscreen && base.WindowState != WindowState.Minimized)
		{
			bool flag = base.WindowState == WindowState.Maximized;
			double width;
			double height;
			if (flag)
			{
				Rect restoreBounds = base.RestoreBounds;
				width = ((!restoreBounds.IsEmpty && restoreBounds.Width >= base.MinWidth) ? restoreBounds.Width : base.Width);
				height = ((!restoreBounds.IsEmpty && restoreBounds.Height >= base.MinHeight) ? restoreBounds.Height : base.Height);
			}
			else
			{
				width = ((base.ActualWidth > 0.0) ? base.ActualWidth : base.Width);
				height = ((base.ActualHeight > 0.0) ? base.ActualHeight : base.Height);
			}
			_bridge.SaveConsoleWindowPlacement(width, height, flag);
		}
	}

	private void TrimInitialSize()
	{
		Rect workArea = ResolveCurrentMonitorWorkAreaDip();
		SyncAdaptiveMinBounds(workArea, 24.0, 20.0);
		var (minW, minH, maxW, maxH) = ComputeWorkAreaBoundsDip(workArea, 24.0, 20.0);
		if (workArea.Width > 0.0 && base.Width > maxW)
		{
			base.Width = Math.Clamp(maxW, minW, maxW);
		}
		if (workArea.Height > 0.0 && base.Height > maxH)
		{
			base.Height = Math.Clamp(maxH, minH, maxH);
		}
	}

	private void SyncChromePadding()
	{
		bool flag = base.WindowState == WindowState.Maximized && !_fullscreen;
		RootGrid.Margin = new Thickness(flag ? 7 : 0);
		double uniformLength = ((flag || _fullscreen) ? 0.0 : 6.0);
		if (!_unloadedForLowMem && ConsoleWebView != null)
		{
			try { ConsoleWebView.Margin = new Thickness(uniformLength); } catch { }
		}
	}

	private void DropChromeWhenCompositionUnavailable()
	{
		if (!Win32Interop.IsDwmCompositionEnabled())
		{
			StartupGuard.TraceStartup("windowchrome-drop-composition-off");
			WindowChrome.SetWindowChrome(this, null);
			RootGrid.Margin = new Thickness(0.0);
		}
	}

	public void ApplyUiZoom(int percent)
	{
		double num = Math.Round((double)Math.Clamp((percent <= 0) ? 100 : percent, 80, 135) / 100.0, 2);
		try
		{
			if (ConsoleWebView != null && Math.Abs(ConsoleWebView.ZoomFactor - num) > 0.005)
			{
				ConsoleWebView.ZoomFactor = num;
			}
		}
		catch (Exception)
		{
		}
	}

	public void ApplyWindowSize(string mode)
	{
		string text = (mode ?? "default").Trim().ToLowerInvariant();
		if (text == "zoom-in" || text == "zoom+")
		{
			ApplyUiZoom(_bridge.SetUiZoomPercent(_bridge.Settings.UiZoomPercent + 10));
			return;
		}
		if (text == "zoom-out" || text == "zoom-")
		{
			ApplyUiZoom(_bridge.SetUiZoomPercent(_bridge.Settings.UiZoomPercent - 10));
			return;
		}
		if (text == "zoom-reset" || text == "zoom100")
		{
			ApplyUiZoom(_bridge.SetUiZoomPercent(100));
			return;
		}
		if (text.StartsWith("zoom:", StringComparison.Ordinal) && int.TryParse(text.AsSpan(5), out var result))
		{
			ApplyUiZoom(_bridge.SetUiZoomPercent(result));
			return;
		}
		if (_fullscreen)
		{
			SetFullscreenMode(fullscreen: false);
		}
		Rect workArea = SystemParameters.WorkArea;
		if (text == "fit")
		{
			if (base.WindowState == WindowState.Maximized)
			{
				base.WindowState = WindowState.Normal;
				base.Width = Math.Clamp(1360.0, base.MinWidth, Math.Max(base.MinWidth, workArea.Width - 16.0));
				base.Height = Math.Clamp(760.0, base.MinHeight, Math.Max(base.MinHeight, workArea.Height - 16.0));
			}
			else
			{
				if (!(((base.ActualWidth > 0.0) ? base.ActualWidth : base.Width) < 1440.0) || !(workArea.Width >= 1540.0))
				{
					base.WindowState = WindowState.Maximized;
					SaveWindowPlacementNow();
					return;
				}
				base.Width = Math.Clamp(1520.0, base.MinWidth, Math.Max(base.MinWidth, workArea.Width - 16.0));
				base.Height = Math.Clamp(860.0, base.MinHeight, Math.Max(base.MinHeight, workArea.Height - 16.0));
			}
			base.Left = workArea.Left + Math.Max(0.0, (workArea.Width - base.Width) / 2.0);
			base.Top = workArea.Top + Math.Max(0.0, (workArea.Height - base.Height) / 2.0);
			SaveWindowPlacementNow();
			return;
		}
		if (base.WindowState == WindowState.Maximized)
		{
			base.WindowState = WindowState.Normal;
		}
		double num = ((base.ActualWidth > 0.0) ? base.ActualWidth : base.Width);
		double num2 = ((base.ActualHeight > 0.0) ? base.ActualHeight : base.Height);
		if (!(text == "bigger"))
		{
			if (text == "smaller")
			{
				num *= 0.92;
				num2 *= 0.92;
			}
			else
			{
				num = ((_launchSize.Width > 0.0) ? _launchSize.Width : 1520.0);
				num2 = ((_launchSize.Height > 0.0) ? _launchSize.Height : 860.0);
			}
		}
		else
		{
			num *= 1.08;
			num2 *= 1.08;
		}
		base.Width = Math.Clamp(num, base.MinWidth, Math.Max(base.MinWidth, workArea.Width - 8.0));
		base.Height = Math.Clamp(num2, base.MinHeight, Math.Max(base.MinHeight, workArea.Height - 8.0));
		SaveWindowPlacementNow();
	}

	public void BeginDragMove()
	{
		if (!_fullscreen)
		{
			Win32Interop.BeginWindowDrag(new WindowInteropHelper(this).Handle);
		}
	}

	protected override void OnSourceInitialized(EventArgs e)
	{
		base.OnSourceInitialized(e);
		ApplyBackdrop(_bridge.CurrentWindowBackdrop, UiThemeCatalog.IsLight(_bridge.Settings.UiTheme));
	}

	public void ApplyBackdrop(WindowBackdropMode mode, bool solidLightTone = false)
	{
		_backdropMode = mode;
		_lightSurface = solidLightTone;
		bool flag = mode != 0 && Win32Interop.IsWin11BackdropSupported();
		nint handle = new WindowInteropHelper(this).Handle;
		if (handle != 0)
		{
			Win32Interop.HideNativeCaptionButtons(handle);
			Win32Interop.EnableRoundedCorners(handle);
			flag = Win32Interop.ApplyWindowBackdrop(handle, mode);
			HwndTarget? hwndTarget = HwndSource.FromHwnd(handle)?.CompositionTarget;
			if (hwndTarget != null)
			{
				hwndTarget.BackgroundColor = (flag ? Colors.Transparent : SurfaceColor(solidLightTone));
			}
		}
		System.Windows.Media.Color color = SurfaceColor(solidLightTone);
		SolidColorBrush background = new SolidColorBrush(color);
		if (StartupLoadingPanel != null)
		{
			StartupLoadingPanel.Background = background;
		}
		if (flag)
		{
			base.Background = System.Windows.Media.Brushes.Transparent;
			RootGrid.Background = System.Windows.Media.Brushes.Transparent;
			if (!_unloadedForLowMem && ConsoleWebView != null)
			{
				try { ConsoleWebView.DefaultBackgroundColor = System.Drawing.Color.Transparent; } catch { }
			}
		}
		else
		{
			base.Background = background;
			RootGrid.Background = background;
			if (!_unloadedForLowMem && ConsoleWebView != null)
			{
				try { ConsoleWebView.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, color.R, color.G, color.B); } catch { }
			}
		}
	}

	private static System.Windows.Media.Color SurfaceColor(bool light)
	{
		if (!light)
		{
			return System.Windows.Media.Color.FromRgb(11, 21, 34);
		}
		return System.Windows.Media.Color.FromRgb(238, 244, 248);
	}

	public void SetFullscreenMode(bool fullscreen)
	{
		if (_fullscreen != fullscreen)
		{
			_fullscreen = fullscreen;
			nint handle = new WindowInteropHelper(this).Handle;
			if (fullscreen)
			{
				EnterFullscreen(handle);
			}
			else
			{
				LeaveFullscreen(handle);
			}
			ApplyBackdrop(_backdropMode, _lightSurface);
			RoundedCornerOverlay.SetAppFullscreen(fullscreen);
			SyncChromePadding();
		}
	}

	private void EnterFullscreen(nint handle)
	{
		_windowedFrame = new WindowedFrame(base.WindowStyle, base.WindowState, base.ResizeMode, WindowChrome.GetWindowChrome(this), (base.WindowState == WindowState.Normal) ? new Rect(base.Left, base.Top, (base.ActualWidth > 0.0) ? base.ActualWidth : base.Width, (base.ActualHeight > 0.0) ? base.ActualHeight : base.Height) : base.RestoreBounds);
		if (base.WindowState == WindowState.Maximized)
		{
			base.WindowState = WindowState.Normal;
		}
		WindowChrome.SetWindowChrome(this, null);
		base.WindowStyle = WindowStyle.None;
		base.ResizeMode = ResizeMode.NoResize;
		if (handle != 0 && Win32Interop.TryGetMonitorGeometry(handle, out var info, out var dpi))
		{
			double num = (double)dpi / 96.0;
			int num2 = Math.Max(320, info.rcMonitor.Right - info.rcMonitor.Left);
			int num3 = Math.Max(240, info.rcMonitor.Bottom - info.rcMonitor.Top);
			base.Left = (double)info.rcMonitor.Left / num;
			base.Top = (double)info.rcMonitor.Top / num;
			base.Width = (double)num2 / num;
			base.Height = (double)num3 / num;
			Win32Interop.NativeSetWindowPos(handle, 0, info.rcMonitor.Left, info.rcMonitor.Top, num2, num3, 100u);
		}
		else
		{
			base.WindowState = WindowState.Maximized;
		}
	}

	private void LeaveFullscreen(nint handle)
	{
		WindowedFrame? windowedFrame = _windowedFrame;
		if (windowedFrame.HasValue)
		{
			WindowedFrame valueOrDefault = windowedFrame.GetValueOrDefault();
			base.WindowStyle = valueOrDefault.Style;
			base.ResizeMode = valueOrDefault.Resize;
			if (valueOrDefault.Chrome != null && Win32Interop.IsDwmCompositionEnabled())
			{
				WindowChrome.SetWindowChrome(this, valueOrDefault.Chrome);
			}
			if (!valueOrDefault.Bounds.IsEmpty && valueOrDefault.Bounds.Width >= base.MinWidth && valueOrDefault.Bounds.Height >= base.MinHeight)
			{
				base.Left = valueOrDefault.Bounds.Left;
				base.Top = valueOrDefault.Bounds.Top;
				base.Width = valueOrDefault.Bounds.Width;
				base.Height = valueOrDefault.Bounds.Height;
			}
			base.WindowState = valueOrDefault.State;
		}
		if (handle != 0)
		{
			Win32Interop.HideNativeCaptionButtons(handle);
			Win32Interop.EnableRoundedCorners(handle);
		}
	}

	public void ToggleFullscreen()
	{
		SetFullscreenMode(!_fullscreen);
	}

	public void AllowRealClose()
	{
		_closeAllowed = true;
	}

	protected override void OnClosing(CancelEventArgs e)
	{
		if (_windowPlacementReady && !_fullscreen && base.WindowState != WindowState.Minimized)
		{
			SaveWindowPlacementNow();
		}
		if (!_closeAllowed)
		{
			e.Cancel = true;
			if (this.CloseToTrayRequested != null)
			{
				this.CloseToTrayRequested();
			}
			else
			{
				Hide();
			}
		}
		else
		{
			base.OnClosing(e);
			StopDisplayWatch();
			RoundedCornerOverlay.Shutdown();
		}
	}

	}
