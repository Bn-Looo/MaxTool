using System;
using System.Threading;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using MaxTool.Core.Config;
using MaxTool.Core.Models;
using MaxTool.TaskMgr.Core.Models;
using MaxTool.TaskMgr.Core.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace MaxTool.App.TaskMgr;

public sealed class TaskMgrWindowForm : Form
{
	private const int WM_NCCALCSIZE = 0x0083;
	private const int WM_NCHITTEST = 0x0084;
	private const int WM_NCLBUTTONDOWN = 0x00A1;
	private const int WS_MINIMIZEBOX = 0x00020000;
	private const int WS_MAXIMIZEBOX = 0x00010000;
	private const int WS_THICKFRAME = 0x00040000;
	private const int SM_CXSIZEFRAME = 32;
	private const int SM_CYSIZEFRAME = 33;
	private const int SM_CXPADDEDBORDER = 92;
	private const int HTCAPTION = 2;
	private const int HTLEFT = 10;
	private const int HTRIGHT = 11;
	private const int HTTOP = 12;
	private const int HTTOPLEFT = 13;
	private const int HTTOPRIGHT = 14;
	private const int HTBOTTOM = 15;
	private const int HTBOTTOMLEFT = 16;
	private const int HTBOTTOMRIGHT = 17;
	private const int ResizeBorder = 6;
	private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
	private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
	private const int DWMWCP_ROUND = 2;

	[StructLayout(LayoutKind.Sequential)]
	private struct RECT
	{
		public int Left;
		public int Top;
		public int Right;
		public int Bottom;
	}

	[DllImport("user32.dll")]
	private static extern int GetSystemMetrics(int nIndex);

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct SHELLEXECUTEINFO
	{
		public int cbSize;
		public uint fMask;
		public IntPtr hwnd;
		public string? lpVerb;
		public string? lpFile;
		public string? lpParameters;
		public string? lpDirectory;
		public int nShow;
		public IntPtr hInstApp;
		public IntPtr lpIDList;
		public string? lpClass;
		public IntPtr hkeyClass;
		public uint dwHotKey;
		public IntPtr hIconOrMonitor;
		public IntPtr hProcess;
	}

	private const uint SEE_MASK_INVOKEIDLIST = 0x0000000C;
	private const int SW_SHOW = 5;

	[DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern bool ShellExecuteExW(ref SHELLEXECUTEINFO lpExecInfo);

	[DllImport("user32.dll")]
	private static extern bool ReleaseCapture();

	[DllImport("user32.dll")]
	private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

	[DllImport("dwmapi.dll")]
	private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

	private static readonly JsonSerializerOptions JsonOpts = new()
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		WriteIndented = false
	};

	private readonly TaskMgrEngine _engine;
	private readonly bool _ownsEngine;
	private readonly Func<TaskMgrHostAppearance>? _hostAppearanceProvider;
	private readonly Func<Task<CoreWebView2Environment>>? _sharedEnvProvider;
	private readonly Func<bool, Task<ActionResultDto>>? _ownershipChange;
	private TaskMgrHostAppearance _hostAppearance;
	private readonly TaskMgrProcessIconCache _iconCache;
	private readonly WebView2 _webView;
	private readonly System.Windows.Forms.Timer _pollTimer;
	private readonly System.Windows.Forms.Timer _boundsSaveTimer;
	private Icon? _appIcon;
	private bool _paused;
	private long _pauseGeneration;
	private long _clientPauseGen;
	private long _startupGeneration;
	private bool _webReady;
	private bool _closing;
	private bool _initializedBounds;
	private bool _summaryMode;
	private Rectangle _preSummaryBounds;
	private bool _preSummaryMax;
	private string _activePage = "processes";
	private int _snapshotInFlight;
	private bool _startupLoaded;

	public TaskMgrWindowForm(TaskMgrEngine engine, bool ownsEngine = true, Func<TaskMgrHostAppearance>? hostAppearanceProvider = null, Func<Task<CoreWebView2Environment>>? sharedEnvProvider = null, Func<bool, Task<ActionResultDto>>? ownershipChange = null)
	{
		_engine = engine;
		_ownershipChange = ownershipChange;
		_ownsEngine = ownsEngine;
		_hostAppearanceProvider = hostAppearanceProvider;
		_sharedEnvProvider = sharedEnvProvider;
		_hostAppearance = LoadInitialHostAppearance(hostAppearanceProvider);
		_iconCache = new TaskMgrProcessIconCache();
		var settings = _engine.GetSettings();
		if (!string.IsNullOrWhiteSpace(settings.LastPage))
		{
			_activePage = settings.LastPage;
		}

		Text = "MaxTool 任务管理";
		FormBorderStyle = FormBorderStyle.None;
		StartPosition = FormStartPosition.CenterScreen;
		Rectangle wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
		int initW = Math.Clamp(settings.WindowWidth > 0 ? settings.WindowWidth : 1240, 760, Math.Max(760, wa.Width));
		int initH = Math.Clamp(settings.WindowHeight > 0 ? settings.WindowHeight : 750, 520, Math.Max(520, wa.Height));
		if (settings.WindowLeft.HasValue && settings.WindowTop.HasValue)
		{
			var targetRect = new Rectangle(settings.WindowLeft.Value, settings.WindowTop.Value, initW, initH);
			Rectangle scrWa = Screen.FromRectangle(targetRect).WorkingArea;
			initW = Math.Clamp(initW, 760, Math.Max(760, scrWa.Width));
			initH = Math.Clamp(initH, 520, Math.Max(520, scrWa.Height));
			int initX = Math.Clamp(targetRect.Left, scrWa.Left, Math.Max(scrWa.Left, scrWa.Right - initW));
			int initY = Math.Clamp(targetRect.Top, scrWa.Top, Math.Max(scrWa.Top, scrWa.Bottom - initH));
			StartPosition = FormStartPosition.Manual;
			Location = new Point(initX, initY);
		}
		Size = new Size(initW, initH);
		MinimumSize = new Size(760, 520);
		TopMost = settings.AlwaysOnTop;
		var (effTheme, _, effIsLight, _) = ResolveEffectiveTheme(settings, _hostAppearance);
		BackColor = ResolveChromeColor(effTheme, effIsLight);
		DoubleBuffered = true;
		TryApplyExecutableIcon();
		Shown += (_, _) =>
		{
			if (settings.WindowMaximized)
			{
				MaximizedBounds = Screen.FromHandle(Handle).WorkingArea;
				WindowState = FormWindowState.Maximized;
			}
			_initializedBounds = true;
		};

		_webView = new WebView2
		{
			Dock = DockStyle.Fill,
			DefaultBackgroundColor = BackColor
		};
		Controls.Add(_webView);

		int normRefreshMs = NormalizeRefreshMs(settings.RefreshMs);
		if (normRefreshMs != settings.RefreshMs)
		{
			settings.RefreshMs = normRefreshMs;
			_engine.SaveSettings(settings);
		}
		_pollTimer = new System.Windows.Forms.Timer
		{
			Interval = normRefreshMs
		};
		_pollTimer.Tick += async (_, _) => await PushSnapshotSafeAsync();

		_boundsSaveTimer = new System.Windows.Forms.Timer
		{
			Interval = 350
		};
		_boundsSaveTimer.Tick += (_, _) =>
		{
			_boundsSaveTimer.Stop();
			SaveWindowBoundsNow();
		};

		Resize += (_, _) =>
		{
			if (_webReady && !_closing)
			{
				SendJson(new { type = "windowState", payload = new { maximized = WindowState == FormWindowState.Maximized } });
			}
			ScheduleBoundsSave();
		};
		Move += (_, _) => ScheduleBoundsSave();
		ResizeEnd += (_, _) => ScheduleBoundsSave();
		Load += async (_, _) => await InitWebViewAsync();
		FormClosing += OnFormClosingCleanup;
	}

	private static TaskMgrHostAppearance LoadInitialHostAppearance(Func<TaskMgrHostAppearance>? provider)
	{
		if (provider != null)
		{
			try { return provider(); } catch { }
		}
		try
		{
			var cfg = new SettingsStore().Load();
			string theme = UiThemeCatalog.Normalize(cfg.UiTheme);
			string style = string.IsNullOrWhiteSpace(cfg.UiStyle) ? "default" : cfg.UiStyle.Trim().ToLowerInvariant();
			int fontScale = Math.Clamp(cfg.UiFontScalePercent <= 0 ? 100 : cfg.UiFontScalePercent, 50, 200);
			int cardOpacity = Math.Clamp(cfg.UiCardOpacityPercent, 0, 100);
			return new TaskMgrHostAppearance(theme, style, UiThemeCatalog.IsLight(theme), cfg.UiLanguage ?? "zh-CN", fontScale, cardOpacity);
		}
		catch
		{
			return new TaskMgrHostAppearance("aurora", "default", false, "zh-CN", 100, 72);
		}
	}

	private static (string themeId, string styleId, bool isLight, bool isFollowing) ResolveEffectiveTheme(TaskMgrSettingsDto s, TaskMgrHostAppearance host)
	{
		string raw = (s.Theme ?? "follow").Trim().ToLowerInvariant();
		if (s.FollowMaxToolTheme || raw == "follow" || raw.Length == 0)
		{
			string ht = UiThemeCatalog.Normalize(host.Theme);
			return (ht, string.IsNullOrWhiteSpace(host.Style) ? "default" : host.Style, UiThemeCatalog.IsLight(ht), true);
		}
		if (raw == "light" || raw == "win11-light") return ("win11-light", host.Style, true, false);
		if (raw == "dark") return ("aurora", host.Style, false, false);
		string norm = UiThemeCatalog.Normalize(raw);
		return (norm, host.Style, UiThemeCatalog.IsLight(norm), false);
	}

	private static Color ResolveChromeColor(string themeId, bool isLight) => themeId switch
	{
		"aurora" => Color.FromArgb(8, 17, 38),
		"nebula-violet" => Color.FromArgb(22, 11, 38),
		"emerald-tactical" => Color.FromArgb(6, 24, 22),
		"crimson-forge" => Color.FromArgb(29, 14, 36),
		"crimson-shadow" => Color.FromArgb(30, 10, 16),
		"frost" => Color.FromArgb(233, 241, 255),
		"liquid-light" => Color.FromArgb(223, 246, 239),
		"oat-honey" => Color.FromArgb(255, 235, 241),
		_ => isLight ? Color.FromArgb(243, 243, 243) : Color.FromArgb(8, 17, 38)
	};

	private void ApplyChromeTheme(string themeId, bool isLight)
	{
		Color c = ResolveChromeColor(themeId, isLight);
		BackColor = c;
		if (_webView != null && !_webView.IsDisposed)
		{
			_webView.DefaultBackgroundColor = c;
		}
		if (IsHandleCreated)
		{
			try
			{
				int darkVal = isLight ? 0 : 1;
				DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkVal, sizeof(int));
			}
			catch
			{
			}
		}
	}

	public void PushSettingsUpdate()
	{
		if (IsDisposed || _closing || !_webReady) return;
		if (InvokeRequired)
		{
			try { BeginInvoke(new Action(PushSettingsUpdate)); } catch { }
			return;
		}
		SendJson(new { type = "settings", payload = _engine.GetSettings() });
	}

	public void SyncHostAppearance(TaskMgrHostAppearance appearance)
	{
		if (IsDisposed || _closing) return;
		if (InvokeRequired)
		{
			try { BeginInvoke(new Action(() => SyncHostAppearance(appearance))); } catch { }
			return;
		}
		_hostAppearance = appearance;
		var (effTheme, _, effIsLight, _) = ResolveEffectiveTheme(_engine.GetSettings(), _hostAppearance);
		ApplyChromeTheme(effTheme, effIsLight);
		if (_webReady)
		{
			SendJson(new
			{
				type = "hostAppearance",
				payload = new
				{
					theme = appearance.Theme,
					style = appearance.Style,
					isLight = appearance.IsLight,
					language = appearance.Language,
					fontScale = appearance.FontScalePercent,
					cardOpacity = appearance.CardOpacityPercent
				}
			});
		}
	}

	private void ToggleMaximizeRestore()
	{
		if (WindowState == FormWindowState.Maximized)
		{
			WindowState = FormWindowState.Normal;
		}
		else
		{
			MaximizedBounds = Screen.FromHandle(Handle).WorkingArea;
			WindowState = FormWindowState.Maximized;
		}
		if (_webReady && !_closing)
		{
			SendJson(new { type = "windowState", payload = new { maximized = WindowState == FormWindowState.Maximized } });
		}
	}

	protected override void OnHandleCreated(EventArgs e)
	{
		base.OnHandleCreated(e);
		try
		{
			int pref = DWMWCP_ROUND;
			DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
			var (_, _, effIsLight, _) = ResolveEffectiveTheme(_engine.GetSettings(), _hostAppearance);
			int darkVal = effIsLight ? 0 : 1;
			DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkVal, sizeof(int));
		}
		catch
		{
		}
	}

	protected override CreateParams CreateParams
	{
		get
		{
			CreateParams cp = base.CreateParams;
			cp.Style |= WS_THICKFRAME | WS_MAXIMIZEBOX | WS_MINIMIZEBOX;
			return cp;
		}
	}

	protected override void WndProc(ref Message m)
	{
		if (m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero)
		{
			if (WindowState == FormWindowState.Maximized)
			{
				RECT rc = Marshal.PtrToStructure<RECT>(m.LParam);
				int padX = GetSystemMetrics(SM_CXSIZEFRAME) + GetSystemMetrics(SM_CXPADDEDBORDER);
				int padY = GetSystemMetrics(SM_CYSIZEFRAME) + GetSystemMetrics(SM_CXPADDEDBORDER);
				rc.Left += padX;
				rc.Top += padY;
				rc.Right -= padX;
				rc.Bottom -= padY;
				Marshal.StructureToPtr(rc, m.LParam, false);
			}
			m.Result = IntPtr.Zero;
			return;
		}
		if (m.Msg == WM_NCHITTEST && WindowState == FormWindowState.Normal)
		{
			base.WndProc(ref m);
			Point pt = PointToClient(new Point(m.LParam.ToInt32() & 0xFFFF, (m.LParam.ToInt32() >> 16) & 0xFFFF));
			bool left = pt.X <= ResizeBorder;
			bool right = pt.X >= ClientSize.Width - ResizeBorder;
			bool top = pt.Y <= ResizeBorder;
			bool bottom = pt.Y >= ClientSize.Height - ResizeBorder;
			if (top && left) m.Result = (IntPtr)HTTOPLEFT;
			else if (top && right) m.Result = (IntPtr)HTTOPRIGHT;
			else if (bottom && left) m.Result = (IntPtr)HTBOTTOMLEFT;
			else if (bottom && right) m.Result = (IntPtr)HTBOTTOMRIGHT;
			else if (left) m.Result = (IntPtr)HTLEFT;
			else if (right) m.Result = (IntPtr)HTRIGHT;
			else if (top) m.Result = (IntPtr)HTTOP;
			else if (bottom) m.Result = (IntPtr)HTBOTTOM;
			return;
		}
		base.WndProc(ref m);
	}

	internal static Task<CoreWebView2Environment> CreateStandaloneLowMemEnvAsync(string? suffixOverride = null)
	{
		string suffix = !string.IsNullOrWhiteSpace(suffixOverride)
			? suffixOverride
			: (MaxTool.App.Native.Win32Interop.IsCurrentProcessElevated() ? "WebView2-TaskMgr-Admin" : "WebView2-TaskMgr-User");
		string userData = Path.Combine(MaxToolPaths.ResolveAppDataRoot(), suffix);
		Directory.CreateDirectory(userData);
		var options = new CoreWebView2EnvironmentOptions
		{
			AdditionalBrowserArguments = "--js-flags=--max-old-space-size=256 --disable-background-networking --disable-sync --disable-component-update --disable-domain-reliability --metrics-recording-only"
		};
		return CoreWebView2Environment.CreateAsync(null, userData, options);
	}

	private async Task InitWebViewAsync()
	{
		try
		{
			CoreWebView2Environment? env = null;
			if (_sharedEnvProvider != null)
			{
				try
				{
					env = await _sharedEnvProvider();
					await _webView.EnsureCoreWebView2Async(env);
				}
				catch
				{
					env = null;
				}
			}
			if (_webView.CoreWebView2 == null)
			{
				try
				{
					env = await CreateStandaloneLowMemEnvAsync();
					await _webView.EnsureCoreWebView2Async(env);
				}
				catch (Exception exStand) when (exStand is UnauthorizedAccessException || exStand is COMException)
				{
					// 跨权限目录锁冲突（如 0x80070005）自动回退进程专属独立目录，绝不弹白底红叉框
					env = await CreateStandaloneLowMemEnvAsync($"WebView2-TaskMgr-Fallback-{Environment.ProcessId}");
					await _webView.EnsureCoreWebView2Async(env);
				}
			}

			if (_closing || IsDisposed || _webView.CoreWebView2 == null) return;
			CoreWebView2 core = _webView.CoreWebView2;
			core.Settings.AreDefaultContextMenusEnabled = false;
			core.Settings.AreDevToolsEnabled = true;
			core.Settings.IsStatusBarEnabled = false;
			core.WebMessageReceived += OnWebMessageReceived;

			string webUiDir = Path.Combine(AppContext.BaseDirectory, "WebUI", "taskmgr");
			string assetsDir = Path.Combine(AppContext.BaseDirectory, "WebUI", "assets");
			core.SetVirtualHostNameToFolderMapping("taskmgr.local", webUiDir, CoreWebView2HostResourceAccessKind.Allow);
			core.SetVirtualHostNameToFolderMapping("taskmgr-icons.local", _iconCache.CacheDir, CoreWebView2HostResourceAccessKind.Allow);
			if (Directory.Exists(assetsDir))
			{
				core.SetVirtualHostNameToFolderMapping("taskmgr-assets.local", assetsDir, CoreWebView2HostResourceAccessKind.Allow);
			}
			core.Navigate("https://taskmgr.local/index.html?v=20261229v072c");
		}
		catch (Exception ex)
		{
			MessageBox.Show($"WebView2 初始化失败：{ex.Message}", "MaxTool 任务管理", MessageBoxButtons.OK, MessageBoxIcon.Error);
			Close();
		}
	}

	private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
	{
		try
		{
			using JsonDocument doc = JsonDocument.Parse(e.WebMessageAsJson);
			JsonElement root = doc.RootElement;
			string action = root.TryGetProperty("action", out JsonElement a) ? a.GetString() ?? string.Empty : string.Empty;

			switch (action)
			{
				case "ready":
					_webReady = true;
					if (_hostAppearanceProvider != null)
					{
						try { _hostAppearance = _hostAppearanceProvider(); } catch { }
					}
					{
						var initSettings = _engine.GetSettings();
						if (!string.IsNullOrWhiteSpace(initSettings.LastPage)) _activePage = initSettings.LastPage;
						var (effTheme, _, effIsLight, _) = ResolveEffectiveTheme(initSettings, _hostAppearance);
						ApplyChromeTheme(effTheme, effIsLight);
						SendJson(new
						{
							type = "hostAppearance",
							payload = new
							{
								theme = _hostAppearance.Theme,
								style = _hostAppearance.Style,
								isLight = _hostAppearance.IsLight,
								language = _hostAppearance.Language,
								fontScale = _hostAppearance.FontScalePercent,
								cardOpacity = _hostAppearance.CardOpacityPercent
							}
						});
						SendJson(new { type = "windowState", payload = new { maximized = WindowState == FormWindowState.Maximized } });
						SendJson(new { type = "settings", payload = initSettings });
					}
					SendJson(new { type = "rules", payload = _engine.GetRules() });
					_pollTimer.Start();
					_ = PushSnapshotSafeAsync(force: true);
					if (string.Equals(_activePage, "startup", StringComparison.Ordinal))
					{
						_ = LoadStartupAsync();
					}
					break;

				case "setPage":
				{
					string nextPage = root.TryGetProperty("page", out JsonElement pgEl) ? (pgEl.GetString() ?? "processes") : "processes";
					_activePage = nextPage;
					if (nextPage is "processes" or "details" or "rules")
					{
						if (!_paused) _ = PushSnapshotSafeAsync(force: true);
					}
					else if (string.Equals(nextPage, "startup", StringComparison.Ordinal) && !_startupLoaded)
					{
						_ = LoadStartupAsync();
					}
					break;
				}

				case "dragStart":
					ReleaseCapture();
					SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
					break;

				case "resizeStart":
					if (WindowState == FormWindowState.Normal)
					{
						string edge = root.TryGetProperty("edge", out JsonElement re) ? (re.GetString() ?? string.Empty) : string.Empty;
						int ht = edge switch
						{
							"left" => HTLEFT,
							"right" => HTRIGHT,
							"top" => HTTOP,
							"topLeft" => HTTOPLEFT,
							"topRight" => HTTOPRIGHT,
							"bottom" => HTBOTTOM,
							"bottomLeft" => HTBOTTOMLEFT,
							"bottomRight" => HTBOTTOMRIGHT,
							_ => 0
						};
						if (ht != 0)
						{
							ReleaseCapture();
							SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)ht, IntPtr.Zero);
						}
					}
					break;

				case "winMin":
					WindowState = FormWindowState.Minimized;
					break;

				case "winMax":
					ToggleMaximizeRestore();
					break;

				case "winClose":
					Close();
					break;

				case "setPaused":
					_paused = root.TryGetProperty("paused", out JsonElement pv) && pv.GetBoolean();
					if (root.TryGetProperty("clientGen", out JsonElement cgEl) && cgEl.TryGetInt64(out long cGen))
					{
						Interlocked.Exchange(ref _clientPauseGen, cGen);
					}
					Interlocked.Increment(ref _pauseGeneration);
					break;

				case "setPinned":
				{
					bool pin = root.TryGetProperty("pinned", out JsonElement bp) && bp.GetBoolean();
					TopMost = pin;
					var s = _engine.GetSettings();
					s.AlwaysOnTop = pin;
					var result = _engine.SaveSettings(s);
					if (!result.Ok) { TopMost = _engine.GetSettings().AlwaysOnTop; SendJson(new { type = "settings", payload = _engine.GetSettings() }); SendToast(result.Message); break; }
					SendToast(pin ? "已开启窗口置顶" : "已取消窗口置顶");
					break;
				}

				case "setTheme":
				{
					string theme = root.TryGetProperty("theme", out JsonElement tp) ? (tp.GetString() ?? "follow").Trim().ToLowerInvariant() : "follow";
					var s = _engine.GetSettings();
					if (theme == "follow")
					{
						s.FollowMaxToolTheme = true;
						s.Theme = "follow";
					}
					else
					{
						s.FollowMaxToolTheme = false;
						s.Theme = theme switch
						{
							"light" => "win11-light",
							"dark" => "aurora",
							"win11-light" => "win11-light",
							_ => UiThemeCatalog.Normalize(theme)
						};
					}
					var result = _engine.SaveSettings(s);
					if (!result.Ok) { SendJson(new { type = "settings", payload = _engine.GetSettings() }); SendToast(result.Message); break; }
					var (effTheme, _, effIsLight, isFollowing) = ResolveEffectiveTheme(s, _hostAppearance);
					ApplyChromeTheme(effTheme, effIsLight);
					SendJson(new { type = "settings", payload = s });
					SendToast(isFollowing ? "已设为跟随 MaxTool 外观自动同步" : "已切换任务管理主题配色");
					break;
				}

				case "setRefreshMs":
				{
					int ms = NormalizeRefreshMs(root.TryGetProperty("ms", out JsonElement mp) ? mp.GetInt32() : 1000);
					_pollTimer.Interval = ms;
					var s = _engine.GetSettings();
					s.RefreshMs = ms;
					var result = _engine.SaveSettings(s);
					if (!result.Ok) { _pollTimer.Interval = NormalizeRefreshMs(_engine.GetSettings().RefreshMs); SendJson(new { type = "settings", payload = _engine.GetSettings() }); SendToast(result.Message); break; }
					SendToast($"已切换刷新频率：{ms / 1000.0:0.#} 秒");
					break;
				}

				case "saveUiPrefs":
				{
					var s = _engine.GetSettings();
					if (root.TryGetProperty("procCols", out JsonElement pc))
						s.VisibleProcCols = JsonSerializer.Deserialize<List<string>>(pc.GetRawText());
					if (root.TryGetProperty("detailCols", out JsonElement dc))
						s.VisibleDetailCols = JsonSerializer.Deserialize<List<string>>(dc.GetRawText());
					if (root.TryGetProperty("startupCols", out JsonElement sc))
						s.VisibleStartupCols = JsonSerializer.Deserialize<List<string>>(sc.GetRawText());
					if (root.TryGetProperty("procColWidths", out JsonElement pw))
						s.ProcColWidths = JsonSerializer.Deserialize<Dictionary<string, int>>(pw.GetRawText());
					if (root.TryGetProperty("detailColWidths", out JsonElement dw))
						s.DetailColWidths = JsonSerializer.Deserialize<Dictionary<string, int>>(dw.GetRawText());
					if (root.TryGetProperty("startupColWidths", out JsonElement sw))
						s.StartupColWidths = JsonSerializer.Deserialize<Dictionary<string, int>>(sw.GetRawText());
					if (root.TryGetProperty("perfNavWidth", out JsonElement pnw) && pnw.ValueKind == JsonValueKind.Number)
						s.PerfNavWidth = Math.Clamp(pnw.GetInt32(), 140, 560);
					if (root.TryGetProperty("groupByType", out JsonElement gbt))
						s.GroupByType = gbt.GetBoolean();
					if (root.TryGetProperty("valueMode", out JsonElement vm))
						s.ProcValueMode = vm.GetString() ?? "value";
					if (root.TryGetProperty("lastPage", out JsonElement lp))
						s.LastPage = lp.GetString() ?? "processes";
					if (root.TryGetProperty("lastPerfTab", out JsonElement lpt))
						s.LastPerfTab = lpt.GetString() ?? "cpu";
					if (root.TryGetProperty("cpuView", out JsonElement cv))
						s.CpuView = cv.GetString() ?? "grid";
					if (root.TryGetProperty("gpuView", out JsonElement gv))
						s.GpuView = gv.GetString() ?? "engines";
					if (root.TryGetProperty("showCoreLabels", out JsonElement scl))
						s.ShowCoreLabels = scl.GetBoolean();
					if (root.TryGetProperty("showCorePercent", out JsonElement scp))
						s.ShowCorePercent = scp.GetBoolean();
					if (root.TryGetProperty("sidebarCollapsed", out JsonElement sbc))
						s.SidebarCollapsed = sbc.GetBoolean();
					if (root.TryGetProperty("procFilter", out JsonElement pf))
						s.ProcFilter = pf.GetString() ?? "all";
					if (root.TryGetProperty("procSortKey", out JsonElement psk))
						s.ProcSortKey = psk.GetString() ?? "memoryMb";
					if (root.TryGetProperty("procSortDir", out JsonElement psd))
						s.ProcSortDir = psd.GetString() ?? "desc";
					if (root.TryGetProperty("detailSortKey", out JsonElement dsk))
						s.DetailSortKey = dsk.GetString() ?? "memoryMb";
					if (root.TryGetProperty("detailSortDir", out JsonElement dsd))
						s.DetailSortDir = dsd.GetString() ?? "desc";
					if (root.TryGetProperty("startupSortKey", out JsonElement ssk))
						s.StartupSortKey = ssk.GetString() ?? "impactRank";
					if (root.TryGetProperty("startupSortDir", out JsonElement ssd))
						s.StartupSortDir = ssd.GetString() ?? "desc";
					var result = _engine.SaveSettings(s);
					if (!result.Ok) { SendToast(result.Message); SendJson(new { type = "settings", payload = _engine.GetSettings() }); }
					break;
				}

				case "forceRefresh":
					await PushSnapshotSafeAsync(force: true);
					break;

				case "openProperties":
				{
					string path = root.TryGetProperty("path", out JsonElement propPath) ? propPath.GetString() ?? string.Empty : string.Empty;
					OpenFileProperties(path);
					break;
				}

				case "searchOnline":
				{
					string q = root.TryGetProperty("query", out JsonElement qEl) ? qEl.GetString()?.Trim() ?? string.Empty : string.Empty;
					if (!string.IsNullOrEmpty(q))
					{
						try
						{
							string url = "https://www.bing.com/search?q=" + Uri.EscapeDataString(q);
							Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
						}
						catch (Exception ex)
						{
							SendToast($"打开浏览器失败：{ex.Message}");
						}
					}
					break;
				}

				case "setReplaceTaskMgr":
				{
					bool enable = root.TryGetProperty("enable", out JsonElement ep) && ep.GetBoolean();
					string exe = Environment.ProcessPath ?? Application.ExecutablePath;
					var res = _ownershipChange != null ? await _ownershipChange(enable) : await Task.Run(() => _engine.SetReplaceSystemTaskMgrWithElevationIfNeeded(enable, exe, "--taskmgr"));
					SendToast(res.Message);
					SendJson(new { type = "settings", payload = _engine.GetSettings() });
					break;
				}

				case "killTree":
				{
					int pid = root.GetProperty("pid").GetInt32();
					// Keep a handle to this process object throughout the confirmation. A closed
					// process must not turn a delayed Yes into a request against a recycled PID.
					Process target;
					try { target = Process.GetProcessById(pid); }
					catch { SendToast("目标进程已退出 / Process no longer exists"); break; }
					using (target)
					{
						bool en = _hostAppearance.Language?.StartsWith("en", StringComparison.OrdinalIgnoreCase) == true;
						try
						{
							_ = target.Handle;
							if (target.HasExited) break;
							string label = $"{target.ProcessName} (PID {pid})";
							if (MessageBox.Show(this, en ? $"End {label} and its child processes?" : $"要结束 {label} 及其子进程吗？",
								en ? "End process tree" : "结束进程树", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
								MessageBoxDefaultButton.Button2) != DialogResult.Yes || target.HasExited) break;
						}
						catch { SendToast("无法确认进程身份 / Cannot verify the process"); break; }
						var res = _engine.KillProcessTree(pid);
						SendToast(res.Message);
					}
					await PushSnapshotSafeAsync();
					break;
				}

				case "setFreeze":
				{
					int pid = root.GetProperty("pid").GetInt32();
					bool freeze = root.GetProperty("freeze").GetBoolean();
					long expectedBirth = 0;
					if (root.TryGetProperty("processIdentity", out var ident) && ident.ValueKind == JsonValueKind.String) long.TryParse(ident.GetString(), out expectedBirth);
					if (expectedBirth <= 0) { SendToast("进程身份已过期，请刷新后重试。"); break; }
					var res = _engine.SetFrozen(pid, freeze, expectedBirth);
					SendToast(res.Message);
					await PushSnapshotSafeAsync();
					break;
				}

				case "setEco":
				{
					int pid = root.GetProperty("pid").GetInt32();
					bool eco = root.GetProperty("eco").GetBoolean();
					var res = _engine.SetEcoMode(pid, eco);
					SendToast(res.Message);
					await PushSnapshotSafeAsync();
					break;
				}

				case "applyRule":
				{
					string exe = root.GetProperty("exeName").GetString() ?? string.Empty;
					string rule = root.GetProperty("rule").GetString() ?? "自动";
					int? pid = root.TryGetProperty("pid", out JsonElement pidEl) && pidEl.ValueKind == JsonValueKind.Number ? pidEl.GetInt32() : null;
					var res = _engine.ApplyRule(exe, rule, pid);
					SendToast(res.Message);
					SendJson(new { type = "rules", payload = _engine.GetRules() });
					await PushSnapshotSafeAsync();
					break;
				}

				case "trimOne":
				{
					int pid = root.GetProperty("pid").GetInt32();
					var res = _engine.TrimProcessMemory(pid);
					SendToast(res.Message);
					await PushSnapshotSafeAsync();
					break;
				}

				case "trimAll":
				{
					var res = _engine.TrimAllBackgroundMemory();
					SendToast(res.Message);
					await PushSnapshotSafeAsync();
					break;
				}

				case "getStartup":
					await LoadStartupAsync();
					break;

				case "setStartup":
				{
					string id = root.GetProperty("id").GetString() ?? string.Empty;
					bool enable = root.GetProperty("enable").GetBoolean();
					long writeGen = Interlocked.Increment(ref _startupGeneration);
					var res = _engine.Startup.SetEnabled(id, enable);
					SendToast(res.Message);
					var st = _engine.Startup.GetAllStartupItems();
					_iconCache.PopulateStartup(st);
					if (Interlocked.Read(ref _startupGeneration) == writeGen)
					{
						SendJson(new { type = "startup", payload = st, gen = writeGen });
					}
					break;
				}

				case "openLocation":
				{
					string path = root.TryGetProperty("path", out JsonElement pEl) ? pEl.GetString() ?? string.Empty : string.Empty;
					OpenFileLocation(path);
					break;
				}

				case "getProcPriorityAffinity":
				{
					int pid = root.GetProperty("pid").GetInt32();
					var (ok, prio, mask, sysMask) = _engine.GetProcessPriorityAndAffinity(pid);
					SendJson(new
					{
						type = "procPriorityAffinity",
						payload = new { pid, ok, priority = prio, mask = mask.ToString(), systemMask = sysMask.ToString() }
					});
					break;
				}

				case "setProcPriority":
				{
					int pid = root.GetProperty("pid").GetInt32();
					string level = root.GetProperty("level").GetString() ?? "normal";
					var res = _engine.SetProcessPriority(pid, level);
					SendToast(res.Message);
					await PushSnapshotSafeAsync();
					break;
				}

				case "setProcAffinity":
				{
					int pid = root.GetProperty("pid").GetInt32();
					string maskStr = root.GetProperty("mask").GetString() ?? "0";
					ulong.TryParse(maskStr, out ulong mask);
					var res = _engine.SetProcessCustomAffinity(pid, mask);
					SendToast(res.Message);
					await PushSnapshotSafeAsync();
					break;
				}

				case "switchToProc":
				{
					int pid = root.GetProperty("pid").GetInt32();
					var res = _engine.SwitchToProcess(pid);
					SendToast(res.Message);
					break;
				}

				case "restartProc":
				{
					int pid = root.GetProperty("pid").GetInt32();
					var res = _engine.RestartProcess(pid);
					SendToast(res.Message);
					await PushSnapshotSafeAsync();
					break;
				}

				case "browseRunExe":
				{
					using OpenFileDialog dlg = new()
					{
						Title = "选择要运行的程序",
						Filter = "可执行文件|*.exe;*.bat;*.cmd;*.msc|所有文件|*.*",
						CheckFileExists = true,
						Multiselect = false
					};
					if (dlg.ShowDialog(this) == DialogResult.OK)
					{
						SendJson(new { type = "runExePicked", payload = dlg.FileName });
					}
					break;
				}

				case "setSummaryMode":
				{
					bool on = root.TryGetProperty("enabled", out JsonElement en) && en.GetBoolean();
					ApplySummaryMode(on);
					break;
				}

				case "runCommand":
				{
					string cmd = root.TryGetProperty("cmd", out JsonElement cEl) ? cEl.GetString()?.Trim() ?? string.Empty : string.Empty;
					bool asAdmin = root.TryGetProperty("asAdmin", out JsonElement aa) && aa.GetBoolean();
					RunNewTask(cmd, asAdmin);
					break;
				}

				case "pickFileForLock":
				{
					using OpenFileDialog dlg = new()
					{
						Title = "选择要查询占用进程的文件",
						CheckFileExists = true,
						Multiselect = false
					};
					if (dlg.ShowDialog(this) == DialogResult.OK)
					{
						var lockRes = await Task.Run(() => _engine.CheckFileLocks(dlg.FileName));
						SendJson(new { type = "fileLock", payload = lockRes });
						SendToast(lockRes.Message);
					}
					break;
				}

				case "checkFileLock":
				{
					string path = root.TryGetProperty("path", out JsonElement fp) ? fp.GetString() ?? string.Empty : string.Empty;
					var lockRes = await Task.Run(() => _engine.CheckFileLocks(path));
					SendJson(new { type = "fileLock", payload = lockRes });
					SendToast(lockRes.Message);
					break;
				}
			}
		}
		catch (Exception ex)
		{
			SendToast($"操作失败：{ex.Message}");
		}
	}

	private async Task LoadStartupAsync()
	{
		long reqGen = Interlocked.Increment(ref _startupGeneration);
		try
		{
			var st = await Task.Run(() =>
			{
				var items = _engine.Startup.GetAllStartupItems();
				_iconCache.PopulateStartup(items);
				return items;
			});
			_startupLoaded = true;
			// E09: 若后台加载图标期间发生了更新的写入或刷新，丢弃陈旧列表避免覆盖最新状态
			if (!_closing && _webReady && Interlocked.Read(ref _startupGeneration) == reqGen)
			{
				SendJson(new { type = "startup", payload = st, gen = reqGen });
			}
		}
		catch
		{
		}
	}

	public void PushRulesUpdated()
	{
		if (_closing || !_webReady) return;
		try
		{
			BeginInvoke(new Action(() =>
			{
				if (!_closing && _webReady) SendJson(new { type = "rules", payload = _engine.GetRules() });
			}));
		}
		catch { }
	}

	private async Task PushSnapshotSafeAsync(bool force = false)
	{
		if (!_webReady || _closing || (_paused && !force)) return;
		if (Interlocked.CompareExchange(ref _snapshotInFlight, 1, 0) != 0) return;
		long startGen = Interlocked.Read(ref _pauseGeneration);
		long startClientGen = Interlocked.Read(ref _clientPauseGen);
		try
		{
			bool needProcs = _activePage is "processes" or "details" or "rules";
			var snap = await Task.Run(() =>
			{
				var s = _engine.CaptureSnapshot(includeProcessList: needProcs);
				if (needProcs && s.Processes.Count > 0)
				{
					_iconCache.PopulateProcesses(s.Processes);
				}
				return JsonSerializer.Serialize(new { type = "snapshot", payload = s, forced = force, gen = startGen, clientGen = startClientGen }, JsonOpts);
			});
			// 后台采样期间若用户点了暂停（或暂停状态切换），普通在途结果必须丢弃不再送入前端
			if (!_closing && _webReady && (force || (!_paused && Interlocked.Read(ref _pauseGeneration) == startGen)))
			{
				_webView.CoreWebView2?.PostWebMessageAsJson(snap);
			}
		}
		catch (Exception)
		{
			if (!_closing && _webReady) SendJson(new { type = "sampleError" });
		}
		finally
		{
			Volatile.Write(ref _snapshotInFlight, 0);
		}
	}

	private void OpenFileProperties(string path)
	{
		if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
		{
			SendToast("未获取到该程序的文件路径");
			return;
		}
		try
		{
			var info = new SHELLEXECUTEINFO
			{
				cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>(),
				fMask = SEE_MASK_INVOKEIDLIST,
				hwnd = Handle,
				lpVerb = "properties",
				lpFile = path,
				nShow = SW_SHOW
			};
			if (!ShellExecuteExW(ref info))
			{
				SendToast("无法打开文件属性");
			}
		}
		catch (Exception ex)
		{
			SendToast($"打开属性失败：{ex.Message}");
		}
	}

	private void OpenFileLocation(string path)
	{
		if (string.IsNullOrWhiteSpace(path))
		{
			SendToast("未获取到该程序的文件路径。");
			return;
		}
		try
		{
			if (File.Exists(path))
			{
				Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
			}
			else
			{
				SendToast("文件不存在或无权访问路径。");
			}
		}
		catch (Exception ex)
		{
			SendToast($"打开位置失败：{ex.Message}");
		}
	}

	private void ApplySummaryMode(bool enable)
	{
		if (enable == _summaryMode) return;
		_summaryMode = enable;
		if (enable)
		{
			_preSummaryMax = WindowState == FormWindowState.Maximized;
			_preSummaryBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
			if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
			MinimumSize = new Size(280, 320);
			Size = new Size(320, 560);
		}
		else
		{
			MinimumSize = new Size(760, 520);
			if (_preSummaryMax)
			{
				MaximizedBounds = Screen.FromHandle(Handle).WorkingArea;
				WindowState = FormWindowState.Maximized;
			}
			else if (_preSummaryBounds.Width >= 760 && _preSummaryBounds.Height >= 520)
			{
				Bounds = _preSummaryBounds;
			}
			else
			{
				Size = new Size(1240, 750);
			}
		}
		SendJson(new { type = "summaryMode", payload = new { enabled = _summaryMode } });
	}

	private void RunNewTask(string cmd, bool asAdmin = false)
	{
		if (string.IsNullOrWhiteSpace(cmd)) return;
		try
		{
			if (string.Equals(cmd, "__restart_explorer__", StringComparison.Ordinal))
			{
				foreach (Process p in Process.GetProcessesByName("explorer"))
				{
					try { p.Kill(false); } catch { }
				}
				Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
				SendToast("已重启桌面资源管理器");
				return;
			}
			if (string.Equals(cmd, "__open_resmon__", StringComparison.Ordinal))
			{
				Process.Start(new ProcessStartInfo("perfmon.exe", "/res") { UseShellExecute = true });
				SendToast("已打开资源监视器");
				return;
			}
			if (string.Equals(cmd, "__open_services__", StringComparison.Ordinal))
			{
				Process.Start(new ProcessStartInfo("services.msc") { UseShellExecute = true });
				SendToast("已打开服务管理");
				return;
			}
			if (string.Equals(cmd, "taskmgr.exe", StringComparison.OrdinalIgnoreCase) && _engine.GetSettings().ReplaceSystemTaskMgr)
			{
				SendToast("当前已启用替换系统任务管理器，请先在「设置」中关闭替换后再打开原版。");
				return;
			}
			var psi = new ProcessStartInfo(cmd) { UseShellExecute = true };
			if (asAdmin) psi.Verb = "runas";
			Process.Start(psi);
			SendToast(asAdmin ? $"已以管理员启动：{cmd}" : $"已启动：{cmd}");
		}
		catch (Exception ex)
		{
			SendToast($"启动失败：{ex.Message}");
		}
	}

	private void SendToast(string message) => SendJson(new { type = "toast", payload = message });

	private void SendJson(object data)
	{
		if (_closing || IsDisposed || _webView.CoreWebView2 == null) return;
		try
		{
			_webView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(data, JsonOpts));
		}
		catch
		{
		}
	}

	private void TryApplyExecutableIcon()
	{
		try
		{
			string exe = Environment.ProcessPath ?? Application.ExecutablePath;
			if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
			{
				_appIcon = Icon.ExtractAssociatedIcon(exe);
				if (_appIcon != null) Icon = _appIcon;
			}
		}
		catch
		{
		}
	}

	private static int NormalizeRefreshMs(int ms) => ms <= 700 ? 500 : (ms <= 2000 ? 1000 : 4000);

	private void ScheduleBoundsSave()
	{
		if (!_initializedBounds || _closing || _summaryMode || WindowState == FormWindowState.Minimized) return;
		_boundsSaveTimer.Stop();
		_boundsSaveTimer.Start();
	}

	private void SaveWindowBoundsNow()
	{
		if (!_initializedBounds) return;
		try
		{
			var s = _engine.GetSettings();
			if (_summaryMode)
			{
				s.WindowMaximized = _preSummaryMax;
				if (_preSummaryBounds.Width >= 760 && _preSummaryBounds.Height >= 520)
				{
					s.WindowWidth = _preSummaryBounds.Width;
					s.WindowHeight = _preSummaryBounds.Height;
					s.WindowLeft = _preSummaryBounds.Left;
					s.WindowTop = _preSummaryBounds.Top;
				}
			}
			else if (WindowState != FormWindowState.Minimized)
			{
				s.WindowMaximized = WindowState == FormWindowState.Maximized;
				Rectangle bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
				if (bounds.Width >= 760 && bounds.Height >= 520)
				{
					s.WindowWidth = bounds.Width;
					s.WindowHeight = bounds.Height;
					s.WindowLeft = bounds.Left;
					s.WindowTop = bounds.Top;
				}
			}
			_engine.SaveSettings(s);
		}
		catch
		{
		}
	}

	private void OnFormClosingCleanup(object? sender, FormClosingEventArgs e)
	{
		_boundsSaveTimer.Stop();
		SaveWindowBoundsNow();
		_closing = true;
		_webReady = false;
		_pollTimer.Stop();
		_pollTimer.Dispose();
		_boundsSaveTimer.Dispose();
		try
		{
			_webView.Dispose();
		}
		catch
		{
		}
		try
		{
			_appIcon?.Dispose();
			_appIcon = null;
		}
		catch
		{
		}
		if (_ownsEngine)
		{
			try
			{
				_engine.Dispose();
			}
			catch
			{
			}
		}
	}
}
