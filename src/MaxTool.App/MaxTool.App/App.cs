#define TRACE
using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using MaxTool.App.Bridge;
using MaxTool.App.Native;
using MaxTool.App.Services;
using MaxTool.Core.Components;
using MaxTool.Core.Config;
using MaxTool.Core.Diagnostics;
using MaxTool.Core.Discovery;
using MaxTool.Core.Injection;
using MaxTool.Core.Models;
using MaxTool.Core.Process;
using MaxTool.Core.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace MaxTool.App;

public partial class App : System.Windows.Application
{
	private sealed record StartupOptions(bool VerifyStartup, bool VerifyComponents, bool VerifyGui, string VerifyGuiOutDir, bool CaptureDocs, string CaptureDocsOutDir, bool StartMinimized, bool StartQam, bool NoAutoElevate, int RelaunchWaitPid)
	{
		public bool IsVerifyMode
		{
			get
			{
				if (!VerifyStartup && !VerifyComponents && !VerifyGui)
				{
					return CaptureDocs;
				}
				return true;
			}
		}
	}

	private string? _pendingDeviceReason;

	private int _topmostBurstGen;

	private bool _lastMuteRequested;

	private nint _lastMutedGameHwnd = -1;

	private long _lastRtssProcCheckTick;

	private bool _cachedRtssRunning;

	private long _rtssScreenSeq;

	private const string SingleInstanceMutexName = "MaxTool.SingleInstance.Mutex";

	private const string ShowMainConsoleEventName = "MaxTool.ShowMainConsole";

	private const string GracefulExitEventName = "MaxTool.GracefulExit";

	private Mutex? _singleInstanceMutex;

	private EventWaitHandle? _showMainConsoleGate;

	private EventWaitHandle? _gracefulExitGate;

	private EventWaitHandle? _showTaskMgrGate;
	private EventWaitHandle? _taskMgrWindowVisible;

	private const string ShowTaskMgrEventName = "MaxTool.ShowTaskMgr";

	private NotifyIcon? _trayIcon;

	private ToolStripMenuItem? _trayOpenConsoleItem;

	private ToolStripMenuItem? _trayExitItem;

	private DispatcherTimer? _pollTimer;

	private InputHubService? _inputHub;

	private WebUiBridge? _bridge;

	private MainWindow? _mainWindow;

	private QamWindow? _qamWindow;

	private OverlayHudWindow? _overlayHudWindow;

	private int _overlayShutdownRequested;

	private NoticeService? _noticeService;

	private HwndSource? _hiddenHotkeyHost;

	private int _pollCounter;

	private int _pollInFlight;

	private DispatcherTimer? _topmostGuardTimer;

	private nint _winEventHookForeground;

	private nint _winEventHookMinimizeEnd;

	private Win32Interop.WindowEventCallback? _winEventProc;

	private nint _lastExternalForegroundHwnd;

	private int _consoleCloseVersion;

	private bool _isConsoleClosingShieldActive;

	private bool _mainWasParkedOffscreen;

	private double _savedMainLeft;

	private double _savedMainTop;

	private WindowState _savedMainState;

	private uint _lastElevatedQamHintPid;

	private nint _suspendResumeNotifyHandle;

	private nint _displayPowerNotifyHandle;

	private int _lastConsoleDisplayState = -1;

	private bool _sessionSwitchSubscribed;

	private bool _rtssLazyStarting;

	private bool _rtssLaunchedByUs;

	private DateTime _exclusiveFsExitUtc;

	private int _exclusiveFsStreak;

	private readonly DateTime _appStartedUtc = DateTime.UtcNow;

	private const int ExclusiveFsConfirmSamples = 2;

	private bool _exclusiveFsBackendStable;

	private DateTime _exclusiveFsHoldUntilUtc = DateTime.MinValue;

	private const double StartupRtssGuardSeconds = 10.0;

	private const double RtssReleaseGraceSeconds = 2.0;

	private int _rtssOsdFailStreak;

	private const int RtssOsdFailLimit = 8;

	private string _lastOverlayDiag = string.Empty;

	private long _lastDriverReconcileTick = -60000L;

	private int _driverReconcileRunning;

	private string? _lastGpuSourceForDriver;

	private bool IsConsoleVisuallyShown
	{
		get
		{
			MainWindow? mainWindow = _mainWindow;
			if (mainWindow != null && mainWindow.IsVisible && mainWindow.WindowState != WindowState.Minimized)
			{
				return !_isConsoleClosingShieldActive;
			}
			return false;
		}
	}

	private bool CanDispatchOverlayUpdates
	{
		get
		{
			if (Volatile.Read(ref _overlayShutdownRequested) == 0 && !base.Dispatcher.HasShutdownStarted)
			{
				return !base.Dispatcher.HasShutdownFinished;
			}
			return false;
		}
	}

	private static async Task<bool> WaitUntilAsync(CoreWebView2 core, string boolExpr, int timeoutMs = 8000)
	{
		DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
		while (DateTime.UtcNow < deadline)
		{
			try
			{
				if (string.Equals(await core.ExecuteScriptAsync("Boolean(" + boolExpr + ")"), "true", StringComparison.OrdinalIgnoreCase))
				{
					return true;
				}
			}
			catch
			{
			}
			await Task.Delay(100);
		}
		return false;
	}

	private static async Task PrepareCleanCaptureAsync(CoreWebView2 core)
	{
		await core.ExecuteScriptAsync("(() => {\n  const ts = document.getElementById('toastStack');\n  if (ts) ts.innerHTML = '';\n  document.querySelectorAll('.gp-focused').forEach(el => el.classList.remove('gp-focused'));\n  const mv = document.getElementById('mainView');\n  if (mv) mv.scrollTop = 0;\n  const ps = document.querySelector('.page-scroll');\n  if (ps) ps.scrollTop = 0;\n})()");
		await Task.Delay(120);
	}

	private static async Task CapturePngAsync(CoreWebView2 core, string outputDir, string fileName)
	{
		string path = Path.Combine(outputDir, fileName);
		FileStream fs = File.Create(path);
		try
		{
			await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
		}
		finally
		{
			if (fs != null)
			{
				await fs.DisposeAsync();
			}
		}
	}

	private static async Task<int> RunCaptureDocsAsync(string outputDir, MainWindow mainWindow, QamWindow qamWindow, WebUiBridge bridge)
	{
		WebUiBridge bridge2 = bridge;
		string outputDir2 = outputDir;
		Directory.CreateDirectory(outputDir2);
		string errLog = Path.Combine(outputDir2, "_capture_error.log");
		if (File.Exists(errLog))
		{
			File.Delete(errLog);
		}
		CoreWebView2 mainCore;
		CoreWebView2 qamCore;
		try
		{
			mainWindow.Show();
			mainWindow.Activate();
			await mainWindow.EnsureInitializedOffscreenForVerifyAsync();
			mainCore = mainWindow.ConsoleWebView.CoreWebView2 ?? throw new InvalidOperationException("Main CoreWebView2 未初始化");
			if (!(await WaitUntilAsync(mainCore, "document.readyState === 'complete' && Boolean(document.querySelector('.tab-btn[data-nav=\"handheld\"].active')) && document.querySelectorAll('[data-tdp-watt]').length >= 3 && Boolean(document.getElementById('pfSysVal')?.textContent?.trim())")))
			{
				File.WriteAllText(errLog, "console-handheld did not become ready in time.");
				return 1;
			}
			bridge2.BroadcastLatestTelemetry();
			await Task.Delay(450);
			await PrepareCleanCaptureAsync(mainCore);
			await CapturePngAsync(mainCore, outputDir2, "console-handheld.png");
			await mainCore.ExecuteScriptAsync("(() => { if ((document.body.dataset.layout || 'bento') !== 'cockpit') document.getElementById('btnLayoutSwitch')?.click(); })()");
			await Task.Delay(250);
			await PrepareCleanCaptureAsync(mainCore);
			await CapturePngAsync(mainCore, outputDir2, "console-cockpit.png");
			await mainCore.ExecuteScriptAsync("(() => { if ((document.body.dataset.layout || 'bento') !== 'bento') document.getElementById('btnLayoutSwitch')?.click(); })()");
			await Task.Delay(200);
			if (!(await CaptureTabAsync("document.querySelector('.tab-btn[data-nav=\"monitor\"]').click()", "document.querySelector('.tab-btn[data-nav=\"monitor\"]')?.classList.contains('active') && document.querySelectorAll('svg.sparkline-svg').length === 2 && Boolean(document.getElementById('kpiFps')?.textContent?.trim())", 350, "console-monitor.png", "console-monitor timeout", telemetry: true)))
			{
				return 1;
			}
			if (!(await CaptureTabAsync("document.querySelector('.tab-btn[data-nav=\"controls\"]').click()", "document.querySelector('.tab-btn[data-nav=\"controls\"]')?.classList.contains('active') && Boolean(document.getElementById('btnPickL4'))", 300, "console-controls.png", "console-controls timeout", telemetry: false)))
			{
				return 1;
			}
			if (!(await CaptureTabAsync("document.querySelector('.tab-btn[data-nav=\"opti\"]').click()", "document.querySelector('.tab-btn[data-nav=\"opti\"]')?.classList.contains('active') && document.querySelectorAll('.preset-card').length === 4", 400, "console-opti.png", "console-opti timeout", telemetry: false)))
			{
				return 1;
			}
			if (!(await CaptureTabAsync("document.querySelector('.sub-tab-btn[data-opti-sub=\"library\"]').click()", "document.querySelector('.sub-tab-btn[data-opti-sub=\"library\"]')?.classList.contains('active') && document.querySelectorAll('.poster-grid').length === 1", 500, "console-library.png", "console-library timeout", telemetry: false)))
			{
				return 1;
			}
			await mainCore.ExecuteScriptAsync("document.querySelector('.tab-btn[data-nav=\"handheld\"]').click()");
			await WaitUntilAsync(mainCore, "document.querySelectorAll('[data-tdp-watt]').length >= 3");
			await mainCore.ExecuteScriptAsync("document.getElementById('btnOpenQam').click()");
			if (!(await WaitForQamWindowAsync(qamWindow)))
			{
				File.WriteAllText(errLog, "QAM WebView2 failed to initialize.");
				return 1;
			}
			qamCore = qamWindow.QamWebView.CoreWebView2;
			if (!(await WaitUntilAsync(qamCore, "document.body.classList.contains('mode-qam') && document.querySelector('.qam-rail-btn[data-qam-tab=\"handheld\"]')?.classList.contains('active') && Boolean(document.getElementById('tdpRangeInput'))")))
			{
				File.WriteAllText(errLog, "qam-handheld timeout");
				return 1;
			}
			bridge2.BroadcastLatestTelemetry();
			await Task.Delay(350);
			await PrepareCleanCaptureAsync(qamCore);
			await CapturePngAsync(qamCore, outputDir2, "qam-handheld.png");
			if (!(await CaptureQamTabAsync("osd", "document.querySelector('.qam-rail-btn[data-qam-tab=\"osd\"]')?.classList.contains('active') && Boolean(document.querySelector('#qamOsdSparkline svg')) && Boolean(document.getElementById('qamKpiFps')?.textContent?.trim())", "qam-osd.png", "qam-osd timeout")))
			{
				return 1;
			}
			if (!(await CaptureQamTabAsync("controls", "document.querySelector('.qam-rail-btn[data-qam-tab=\"controls\"]')?.classList.contains('active') && Boolean(document.getElementById('btnPickL4')) && Boolean(document.getElementById('swInterceptOsk'))", "qam-controls.png", "qam-controls timeout")))
			{
				return 1;
			}
			if (!(await CaptureQamTabAsync("opti", "document.querySelector('.qam-rail-btn[data-qam-tab=\"opti\"]')?.classList.contains('active') && Boolean(document.getElementById('qamStatusBanner'))", "qam-opti.png", "qam-opti timeout")))
			{
				return 1;
			}
			qamWindow.Hide();
			return 0;
		}
		catch (Exception ex)
		{
			File.WriteAllText(errLog, ex.ToString());
			return 1;
		}
		async Task<bool> CaptureQamTabAsync(string tab, string readyExpr, string fileName, string timeoutText)
		{
			await qamCore.ExecuteScriptAsync("document.querySelector('.qam-rail-btn[data-qam-tab=\"" + tab + "\"]').click()");
			if (!(await WaitUntilAsync(qamCore, readyExpr)))
			{
				File.WriteAllText(errLog, timeoutText);
				return false;
			}
			bridge2.BroadcastLatestTelemetry();
			await Task.Delay(350);
			await PrepareCleanCaptureAsync(qamCore);
			await CapturePngAsync(qamCore, outputDir2, fileName);
			return true;
		}
		async Task<bool> CaptureTabAsync(string clickJs, string readyExpr, int settleMs, string fileName, string timeoutText, bool telemetry)
		{
			await mainCore.ExecuteScriptAsync(clickJs);
			if (!(await WaitUntilAsync(mainCore, readyExpr)))
			{
				File.WriteAllText(errLog, timeoutText);
				return false;
			}
			if (telemetry)
			{
				bridge2.BroadcastLatestTelemetry();
			}
			await Task.Delay(settleMs);
			await PrepareCleanCaptureAsync(mainCore);
			await CapturePngAsync(mainCore, outputDir2, fileName);
			return true;
		}
	}

	private static async Task<bool> WaitForQamWindowAsync(QamWindow qamWindow, int timeoutSeconds = 8)
	{
		DateTime deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
		while (DateTime.UtcNow < deadline && (!qamWindow.IsVisible || !qamWindow.WebViewInitialized))
		{
			await Task.Delay(100);
		}
		return qamWindow.IsVisible && qamWindow.WebViewInitialized && qamWindow.QamWebView.CoreWebView2 != null;
	}

	private static Task HoldAsync(int milliseconds)
	{
		return Task.Delay(milliseconds);
	}

	private static async Task<int> RunGuiSelfVerifyAsync(string evidenceDir, MainWindow winMain, QamWindow winQam, OverlayHudWindow winHud, WebUiBridge shellUi)
	{
		Directory.CreateDirectory(evidenceDir);
		Dictionary<string, object> runResults = new Dictionary<string, object>();
		bool everyPassed = true;
		try
		{
			winMain.Show();
			winMain.Activate();
			await winMain.EnsureInitializedOffscreenForVerifyAsync();
			CoreWebView2 mainPage = winMain.ConsoleWebView.CoreWebView2 ?? throw new InvalidOperationException("Main CoreWebView2 未初始化");
			if (Environment.GetEnvironmentVariable("MAXTOOL_VERIFY_LAYOUT_ONLY") == "1")
			{
				await WaitUntilAsync(mainPage, "document.readyState === 'complete' && !!document.querySelector('.ac-home')");
				winMain.WindowState = WindowState.Normal;
				(int, int)[] array = new(int, int)[3]
				{
					(1360, 760),
					(1536, 864),
					(1885, 1060)
				};
				for (int k = 0; k < array.Length; k++)
				{
					(int, int) tuple = array[k];
					int width = tuple.Item1;
					int item = tuple.Item2;
					winMain.Width = width;
					winMain.Height = item;
					await HoldAsync(900);
					string json2 = await mainPage.ExecuteScriptAsync("(() => {\n  const root = document.documentElement, mv = document.getElementById('mainView');\n  const home = document.querySelector('.ac-home');\n  const bounds = el => [el.id || el.className, Math.round(el.getBoundingClientRect().top), Math.round(el.getBoundingClientRect().bottom), getComputedStyle(el).overflowY];\n  return {homeOverflow:home.scrollHeight-home.clientHeight,boxes:[mv,...mv.children,...home.children,...home.querySelectorAll('.ac-col-right > *')].map(bounds),\n    low:[...mv.querySelectorAll('*')].filter(el=>el.getBoundingClientRect().bottom>mv.getBoundingClientRect().bottom+2).slice(0,8).map(bounds),width:innerWidth, height:innerHeight,home:!!home, overflowX:root.scrollWidth-root.clientWidth,\n    overflowY:mv.scrollHeight-mv.clientHeight, buttons:mv.querySelectorAll('button').length};\n})()");
					File.WriteAllText(Path.Combine(evidenceDir, $"layout-{width}.json"), json2);
					await CapturePngAsync(mainPage, evidenceDir, $"layout-{width}.png");
					using JsonDocument jsonDocument = JsonDocument.Parse(json2);
					JsonElement rootElement = jsonDocument.RootElement;
					everyPassed &= rootElement.GetProperty("home").GetBoolean() && rootElement.GetProperty("overflowX").GetInt32() <= 2 && rootElement.GetProperty("overflowY").GetInt32() <= 2 && rootElement.GetProperty("homeOverflow").GetInt32() <= 2;
				}
				List<object> list = new List<object>();
				winHud.SetCustomItemIds("clock,fps,frame_ms,apu_pwr,cpu_usage,cpu_temp,cpu_clk,cpu_boost,gpu_usage,gpu_temp,gpu_clk,gpu_mem_clk,vram,ram_used,ram_pct,fan_rpm,bat_pct,sys_pwr,net_down,net_up,refresh_hz");
				double[] array2 = new double[5] { 0.8, 1.0, 1.25, 1.5, 1.8 };
				foreach (double scale in array2)
				{
					int[] array3 = new int[5] { 5, 3, 4, 2, 1 };
					foreach (int num in array3)
					{
						winHud.ApplyTextScale(scale);
						winHud.ApplySettings(num, "top-center", 0.9);
						winHud.UpdateMetrics(shellUi.LatestSystemState, null, 30);
						winHud.UpdateLayout();
						bool isVisible = winHud.ItemGridPanel.IsVisible;
						bool flag = winHud.CompactLineText.Text.Contains('\n');
						double m2 = winHud.RootCard.LayoutTransform.Value.M11;
						Rect workArea = SystemParameters.WorkArea;
						bool flag2 = winHud.IsVisible && isVisible == (num == 3) && winHud.CompactLineText.IsVisible != isVisible && (isVisible || flag == (num == 4)) && winHud.Width <= workArea.Width + 1.0 && winHud.Height <= workArea.Height + 1.0 && (isVisible || winHud.CompactLineText.ActualWidth * m2 <= winHud.Width + 1.0);
						list.Add(new
						{
							tier = num,
							scale = scale,
							fit = m2,
							grid = isVisible,
							multiline = flag,
							Width = winHud.Width,
							Height = winHud.Height,
							valid = flag2
						});
						everyPassed &= flag2;
					}
				}
				winHud.ApplySettings(0, "top-center", 1.0);
				File.WriteAllText(Path.Combine(evidenceDir, "hud-matrix.json"), JsonSerializer.Serialize(list));
				await winQam.ShowOverlayAsync();
				CoreWebView2 railPage = winQam.QamWebView.CoreWebView2;
				if (railPage == null)
				{
					return 1;
				}
				await WaitUntilAsync(railPage, "document.querySelectorAll('.qam-rail-btn').length>=5");
				await HoldAsync(500);
				string text = await railPage.ExecuteScriptAsync("(()=>Array.from(document.querySelectorAll('.qam-rail-btn'), b=>{\n  const active=b.classList.contains('active');\n  b.classList.add('active');\n  const clean=['::before','::after'].every(p=>{const s=getComputedStyle(b,p);return s.display==='none'||s.content==='none'});\n  b.classList.toggle('active',active);\n  return clean;\n}))()");
				File.WriteAllText(Path.Combine(evidenceDir, "rail-check.json"), text);
				bool flag3 = everyPassed;
				bool[]? array4 = JsonSerializer.Deserialize<bool[]>(text);
				everyPassed = flag3 & (array4 != null && array4.Length >= 5 && array4.All((bool x) => x));
				await CapturePngAsync(railPage, evidenceDir, "rail.png");
				await HoldAsync(900);
				everyPassed &= QamWindow.RenderReport().Contains("正常 stage=0") && !QamWindow.RenderReport().Contains("未就绪");
				bool[] array5 = new bool[2] { false, true };
				bool[] array6 = array5;
				foreach (bool persistent in array6)
				{
					CoreWebView2 core = winQam.QamWebView.CoreWebView2;
					if (persistent)
					{
						await core.AddScriptToExecuteOnDocumentCreatedAsync("document.addEventListener(\"DOMContentLoaded\",()=>document.documentElement.style.display=\"none\")");
					}
					await core.ExecuteScriptAsync("document.documentElement.style.display=\"none\"");
					winQam.RecheckPlacement("模拟空白");
					await HoldAsync(persistent ? 6600 : 3800);
					everyPassed &= QamWindow.RenderReport().Contains(persistent ? "正常 stage=2" : "正常 stage=1");
				}
				File.WriteAllText(Path.Combine(evidenceDir, "recovery.txt"), QamWindow.RenderReport());
				winQam.Hide();
				File.WriteAllText(Path.Combine(evidenceDir, "gui_verify_report.json"), JsonSerializer.Serialize(new
				{
					everyPassed = everyPassed,
					scope = "home-hud-rail"
				}));
				return (!everyPassed) ? 1 : 0;
			}
			string origUiTheme = shellUi.Settings.UiTheme;
			string origUiLayout = shellUi.Settings.UiLayout;
			bool homeReady = await WaitUntilAsync(mainPage, "document.readyState === 'complete' && Boolean(document.querySelector('.tab-btn[data-nav=\"handheld\"].active')) && document.querySelectorAll('[data-tdp-watt]').length >= 3 && document.querySelectorAll('[data-fan-mode]').length === 3 && document.querySelectorAll('[data-osd-level]').length === 5");
			await HoldAsync(350);
			Rect screenRect = SystemParameters.WorkArea;
			bool passed2 = winMain.ActualWidth <= screenRect.Width + 1.0 && winMain.ActualHeight <= screenRect.Height + 1.0;
			MarkCheck("windowFitsWorkArea", passed2, new
			{
				windowWidth = Math.Round(winMain.ActualWidth, 1),
				windowHeight = Math.Round(winMain.ActualHeight, 1),
				workAreaWidth = Math.Round(screenRect.Width, 1),
				workAreaHeight = Math.Round(screenRect.Height, 1)
			});
			await ApplyChromeAsync("bento", "aurora");
			await CapturePngAsync(mainPage, evidenceDir, "v5_01_bento_aurora.png");
			using (JsonDocument homeDoc = JsonDocument.Parse(await mainPage.ExecuteScriptAsync("(() => {\n  const mv = document.getElementById('mainView');\n  return {\n    layout: document.body.dataset.layout || '',\n    theme: document.body.dataset.theme || '',\n    tdpChips: document.querySelectorAll('[data-tdp-watt]').length,\n    legacyTdpPresets: document.querySelectorAll('[data-tdp-preset]').length,\n    fanModes: document.querySelectorAll('[data-fan-mode]').length,\n    osdLevelsOnHome: document.querySelectorAll('[data-osd-level]').length,\n    closeBtnFits: Boolean(document.getElementById('btnCloseApp')) && document.getElementById('btnCloseApp').getBoundingClientRect().right <= window.innerWidth + 2,\n    hasPfSys: Boolean(document.getElementById('pfSysVal')?.textContent?.trim()),\n    hasPfEta: Boolean(document.getElementById('pfEtaVal')?.textContent?.trim()),\n    hasDrrPill: Boolean(document.querySelector('[data-refresh-hz=\\\"drr\\\"]')),\n    activeRefreshVal: document.querySelector('[data-refresh-hz].active')?.dataset.refreshHz || '',\n    hasBrightRange: Boolean(document.getElementById('brightRange')),\n    hasVolRange: Boolean(document.getElementById('volRange')),\n    tdpRangeStep: document.getElementById('tdpRangeInput')?.getAttribute('step') || '',\n    tdpDecText: document.getElementById('btnTdpDec')?.textContent?.trim() || '',\n    tdpIncText: document.getElementById('btnTdpInc')?.textContent?.trim() || '',\n    toolboxTiles: document.querySelectorAll('.toolbox-tile').length,\n    cpuBoostPills: document.querySelectorAll('[data-cpu-boost]').length,\n    hasOfflineWifiBtn: Boolean(document.getElementById('btnToggleOfflineWifi')),\n    selectCount: document.querySelectorAll('select').length,\n    legendFits: document.getElementById('gamepadLegend').getBoundingClientRect().bottom <= window.innerHeight + 2,\n    noHorizOverflow: document.documentElement.scrollWidth <= document.documentElement.clientWidth + 2,\n    bentoZeroVertScroll: Boolean(mv) && mv.scrollHeight <= mv.clientHeight + 2\n  };\n})()")))
			{
				JsonElement homeInfo = homeDoc.RootElement;
				await ApplyChromeAsync("bento", "frost");
				await CapturePngAsync(mainPage, evidenceDir, "v5_02_bento_frost.png");
				await ApplyChromeAsync("cockpit", "aurora");
				await CapturePngAsync(mainPage, evidenceDir, "v7_03_cockpit_aurora.png");
				bool persistent = string.Equals((await mainPage.ExecuteScriptAsync("(() => { const mv = document.getElementById('mainView'); return Boolean(mv) && mv.scrollHeight <= mv.clientHeight + 2 && document.querySelectorAll('.ck-cell').length === 6; })()")).Trim(), "true", StringComparison.OrdinalIgnoreCase);
				await ApplyChromeAsync("cockpit", "frost");
				await CapturePngAsync(mainPage, evidenceDir, "v7_04_cockpit_frost.png");
				await ApplyChromeAsync(origUiLayout, origUiTheme);
				SystemControlState latestSystemState = shellUi.LatestSystemState;
				bool flag4 = !latestSystemState.DynamicRefreshSupported || (homeInfo.GetProperty("hasDrrPill").GetBoolean() && (!latestSystemState.IsDynamicRefreshRate || homeInfo.GetProperty("activeRefreshVal").GetString() == "drr"));
				bool passed3 = homeReady && homeInfo.GetProperty("tdpChips").GetInt32() >= 3 && homeInfo.GetProperty("legacyTdpPresets").GetInt32() == 0 && homeInfo.GetProperty("fanModes").GetInt32() == 3 && homeInfo.GetProperty("osdLevelsOnHome").GetInt32() == 5 && homeInfo.GetProperty("closeBtnFits").GetBoolean() && homeInfo.GetProperty("hasPfSys").GetBoolean() && homeInfo.GetProperty("hasPfEta").GetBoolean() && flag4 && homeInfo.GetProperty("hasBrightRange").GetBoolean() && homeInfo.GetProperty("hasVolRange").GetBoolean() && homeInfo.GetProperty("tdpRangeStep").GetString() == "1" && homeInfo.GetProperty("tdpDecText").GetString() == "−1W" && homeInfo.GetProperty("tdpIncText").GetString() == "+1W" && homeInfo.GetProperty("toolboxTiles").GetInt32() >= 8 && homeInfo.GetProperty("cpuBoostPills").GetInt32() == 3 && homeInfo.GetProperty("hasOfflineWifiBtn").GetBoolean() && homeInfo.GetProperty("selectCount").GetInt32() == 0 && homeInfo.GetProperty("legendFits").GetBoolean() && homeInfo.GetProperty("noHorizOverflow").GetBoolean() && homeInfo.GetProperty("bentoZeroVertScroll").GetBoolean() && persistent;
				MarkCheck("handheldHomeDefault", passed3, new
				{
					home = homeInfo.Clone(),
					cockpitNoScroll = persistent,
					sysIsDrr = latestSystemState.IsDynamicRefreshRate,
					sysRefreshHz = latestSystemState.RefreshRateHz
				});
				await mainPage.ExecuteScriptAsync("document.querySelector('.tab-btn[data-nav=\"monitor\"]').click()");
				bool monitorDomPass = await WaitUntilAsync(mainPage, "document.querySelector('.tab-btn[data-nav=\"monitor\"]')?.classList.contains('active') && document.querySelectorAll('[data-osd-level]').length === 5 && document.querySelectorAll('[data-cpu-boost]').length === 3 && document.querySelectorAll('svg.sparkline-svg').length === 2 && Boolean(document.getElementById('kpiFps')?.textContent?.trim())");
				await HoldAsync(250);
				await PrepareCleanCaptureAsync(mainPage);
				await CapturePngAsync(mainPage, evidenceDir, "v5_06_tab3_hardware_monitor.png");
				int k = shellUi.Settings.OverlayLevel;
				string json2 = shellUi.Settings.OverlayPosition;
				double oldAlpha = shellUi.Settings.OverlayOpacity;
				winHud.ApplySettings(3, json2, oldAlpha);
				winHud.UpdateMetrics(shellUi.LatestSystemState, shellUi.RunningGame, shellUi.Settings.CurrentTdpWatts);
				await HoldAsync(120);
				nint handle = new WindowInteropHelper(winHud).Handle;
				int num2 = ((handle != 0) ? Win32Interop.NativeGetWindowLong(handle, -20) : 0);
				int num3 = 134217760;
				bool flag5 = winHud.IsVisible && (num2 & num3) == num3;
				winHud.ApplySettings(k, json2, oldAlpha);
				MarkCheck("monitorAndOverlayClickThrough", monitorDomPass && flag5, new
				{
					monitorDomPass = monitorDomPass,
					hudPass = flag5,
					hudStyleBits = $"0x{num2:X}"
				});
				await mainPage.ExecuteScriptAsync("document.querySelector('.tab-btn[data-nav=\"controls\"]').click()");
				bool controlsDomPass = await WaitUntilAsync(mainPage, "document.querySelector('.tab-btn[data-nav=\"controls\"]')?.classList.contains('active') && Boolean(document.getElementById('btnReadGpd') && document.getElementById('btnPickL4') && document.getElementById('btnPickR4') && document.getElementById('btnSaveGpd') && document.getElementById('swInterceptOsk') && document.getElementById('btnTestOsk') && document.getElementById('setAutoInject') && document.getElementById('btnToggleControlsAdv')) && document.querySelectorAll('[data-gpd-preset]').length === 4 && document.querySelectorAll('[data-gpd-l4]').length === 0 && document.querySelectorAll('.keycap-pill').length >= 3 && document.querySelectorAll('.gp-focused').length === 1");
				await HoldAsync(200);
				await mainPage.ExecuteScriptAsync("window.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true }))");
				await HoldAsync(120);
				string focusedText = await mainPage.ExecuteScriptAsync("document.querySelectorAll('.gp-focused').length");
				await mainPage.ExecuteScriptAsync("document.getElementById('btnPickL4')?.click()");
				bool pickUp = await WaitUntilAsync(mainPage, "!document.getElementById('modalBackdrop').classList.contains('hidden') && Boolean(document.querySelector('[data-back-modal-tab=\"single\"]')) && Boolean(document.querySelector('[data-back-modal-tab=\"record\"]')) && Boolean(document.querySelector('[data-back-modal-tab=\"combo\"]')) && Boolean(document.querySelector('[data-pick-back-key=\"32783\"]'))");
				await mainPage.ExecuteScriptAsync("document.querySelector('[data-back-modal-tab=\"combo\"]')?.click()");
				bool comboTabOn = await WaitUntilAsync(mainPage, "Boolean(document.querySelector('[data-combo-preset=\"gp_lbrb\"]'))");
				await mainPage.ExecuteScriptAsync("document.querySelector('[data-combo-preset=\"gp_lbrb\"]')?.click()");
				bool pickGone = await WaitUntilAsync(mainPage, "document.getElementById('modalBackdrop').classList.contains('hidden')");
				bool badgeText = await WaitUntilAsync(mainPage, "document.getElementById('l4SlotBadge')?.textContent?.trim() === 'LB + RB'");
				await mainPage.ExecuteScriptAsync("document.getElementById('btnPickL4')?.click()");
				await WaitUntilAsync(mainPage, "!document.getElementById('modalBackdrop').classList.contains('hidden') && Boolean(document.querySelector('[data-pick-back-key=\"-1\"]'))");
				await mainPage.ExecuteScriptAsync("document.querySelector('[data-pick-back-key=\"-1\"]')?.click()");
				await WaitUntilAsync(mainPage, "document.getElementById('modalBackdrop').classList.contains('hidden')");
				bool modalPickerOk = pickUp && comboTabOn && pickGone && badgeText;
				await mainPage.ExecuteScriptAsync("document.getElementById('btnToggleControlsAdv')?.click()");
				bool advOpen = await WaitUntilAsync(mainPage, "Boolean(document.getElementById('btnHotkeyQam'))");
				await HoldAsync(150);
				using JsonDocument sbDoc = JsonDocument.Parse(await mainPage.ExecuteScriptAsync("(() => {\n  const scroller = document.querySelector('.page-scroll');\n  if (!scroller) return { maxScroll: 0, before: 0 };\n  const maxScroll = Math.max(0, scroller.scrollHeight - scroller.clientHeight);\n  if (maxScroll >= 40) scroller.scrollTop = Math.min(160, maxScroll);\n  return { maxScroll, before: scroller.scrollTop };\n})()"));
				double maxScrollSpan = sbDoc.RootElement.GetProperty("maxScroll").GetDouble();
				double sbValue = sbDoc.RootElement.GetProperty("before").GetDouble();
				await mainPage.ExecuteScriptAsync("document.getElementById('swInterceptOsk')?.click()");
				await HoldAsync(180);
				await mainPage.ExecuteScriptAsync("document.getElementById('swInterceptOsk')?.click()");
				await HoldAsync(180);
				double.TryParse(await mainPage.ExecuteScriptAsync("document.querySelector('.page-scroll')?.scrollTop ?? 0"), NumberStyles.Any, CultureInfo.InvariantCulture, out var saValue);
				bool scrollKept = maxScrollSpan < 40.0 || Math.Abs(saValue - sbValue) <= 20.0;
				await mainPage.ExecuteScriptAsync("document.getElementById('btnToggleControlsAdv')?.click()");
				await WaitUntilAsync(mainPage, "!document.getElementById('btnHotkeyQam')");
				await HoldAsync(180);
				MarkCheck("controlsAndSpatialFocus", controlsDomPass && modalPickerOk && advOpen && focusedText == "1" && scrollKept, new
				{
					controlsDomPass = controlsDomPass,
					modalPickerOk = modalPickerOk,
					advOpen = advOpen,
					focusCount = focusedText,
					scrollKept = scrollKept,
					sbValue = sbValue,
					saValue = saValue,
					maxScrollSpan = maxScrollSpan
				});
				await PrepareCleanCaptureAsync(mainPage);
				await CapturePngAsync(mainPage, evidenceDir, "v4_07_tab4_controls_settings.png");
				await mainPage.ExecuteScriptAsync("document.querySelector('.tab-btn[data-nav=\"opti\"]').click()");
				bool tuneDomOn = await WaitUntilAsync(mainPage, "document.querySelector('.sub-tab-btn[data-opti-sub=\"tune\"]')?.classList.contains('active') && document.querySelectorAll('.preset-card').length === 4 && document.querySelectorAll('[data-game-perf-cpu]').length === 4");
				await HoldAsync(250);
				using JsonDocument tuneDoc = JsonDocument.Parse(await mainPage.ExecuteScriptAsync("(() => ({\n  presetCount: document.querySelectorAll('.preset-card').length,\n  srPills: document.querySelectorAll('[data-sr-mode]').length,\n  fgPills: document.querySelectorAll('[data-fg-type]').length,\n  targetChipsCount: document.querySelectorAll('.target-chip').length,\n  hasConsolePickerBtn: Boolean(document.getElementById('btnOpenConsoleGamePicker')),\n  selectCount: document.querySelectorAll('select').length,\n  srActive: document.querySelector('[data-sr-mode].active')?.dataset.srMode || '',\n  fgActive: document.querySelector('[data-fg-type].active')?.dataset.fgType || '',\n  legendFits: document.getElementById('gamepadLegend').getBoundingClientRect().bottom <= window.innerHeight + 2,\n  hasInspectBtn: Boolean(document.getElementById('btnInspectLog')) && !document.getElementById('btnInspectLog').disabled\n}))()"));
				JsonElement rootElement2 = tuneDoc.RootElement;
				GameEntry? activeGameSnapshot = shellUi.ActiveGameSnapshot;
				OptiScalerConfig optiScalerConfig = ((activeGameSnapshot != null && activeGameSnapshot.Injection.IsInjected && activeGameSnapshot.Injection.AppliedConfig != null) ? activeGameSnapshot.Injection.AppliedConfig : PresetCatalog.GetById("strix-halo-quality").Config);
				bool passed4 = tuneDomOn && rootElement2.GetProperty("presetCount").GetInt32() == 4 && rootElement2.GetProperty("srPills").GetInt32() == 4 && rootElement2.GetProperty("fgPills").GetInt32() == 3 && rootElement2.GetProperty("targetChipsCount").GetInt32() == 0 && rootElement2.GetProperty("hasConsolePickerBtn").GetBoolean() && rootElement2.GetProperty("selectCount").GetInt32() == 0 && rootElement2.GetProperty("srActive").GetString() == optiScalerConfig.SrMode && rootElement2.GetProperty("fgActive").GetString() == optiScalerConfig.FgType && rootElement2.GetProperty("legendFits").GetBoolean();
				bool hasInspectBtn = rootElement2.GetProperty("hasInspectBtn").GetBoolean();
				MarkCheck("optiTuneTab", passed4, new
				{
					presetCount = rootElement2.GetProperty("presetCount").GetInt32(),
					srPills = rootElement2.GetProperty("srPills").GetInt32(),
					fgPills = rootElement2.GetProperty("fgPills").GetInt32(),
					srActive = rootElement2.GetProperty("srActive").GetString(),
					fgActive = rootElement2.GetProperty("fgActive").GetString(),
					expectedSr = optiScalerConfig.SrMode,
					expectedFg = optiScalerConfig.FgType,
					hasInspectBtn = hasInspectBtn
				});
				await PrepareCleanCaptureAsync(mainPage);
				await CapturePngAsync(mainPage, evidenceDir, "v5_05_tab2_game_opti.png");
				await mainPage.ExecuteScriptAsync("document.querySelector('[data-preset=\"xess-antishimmer\"]').click()");
				bool xessOn = await WaitUntilAsync(mainPage, "document.querySelector('[data-sr-mode].active')?.dataset.srMode === 'xess'");
				await mainPage.ExecuteScriptAsync("document.getElementById('btnToggleAdvanced')?.click()");
				bool advShown = await WaitUntilAsync(mainPage, "document.querySelectorAll('[data-fg-input]').length === 3");
				await mainPage.ExecuteScriptAsync("document.getElementById('btnToggleAdvanced')?.click()");
				await mainPage.ExecuteScriptAsync("document.querySelector('[data-preset=\"strix-halo-quality\"]').click()");
				await WaitUntilAsync(mainPage, "document.querySelector('[data-sr-mode].active')?.dataset.srMode === 'fsr4_int8'");
				MarkCheck("presetAndDisclosureToggle", xessOn && advShown, new { xessOn, advShown });
				if (hasInspectBtn)
				{
					await mainPage.ExecuteScriptAsync("document.getElementById('btnInspectLog').click()");
					bool persistentModal = await WaitUntilAsync(mainPage, "!document.getElementById('modalBackdrop').classList.contains('hidden')");
					await HoldAsync(200);
					await mainPage.ExecuteScriptAsync("document.getElementById('btnCloseModal')?.click()");
					bool flag6 = await WaitUntilAsync(mainPage, "document.getElementById('modalBackdrop').classList.contains('hidden')");
					MarkCheck("diagnosticModal", persistentModal && flag6, new
					{
						dialogUp = persistentModal,
						dialogGone = flag6
					});
				}
				else
				{
					MarkCheck("diagnosticModal", passed: true, "skipped (no games discovered)");
				}
				await mainPage.ExecuteScriptAsync("document.querySelector('.sub-tab-btn[data-opti-sub=\"library\"]').click()");
				bool libraryOn = await WaitUntilAsync(mainPage, "document.querySelector('.sub-tab-btn[data-opti-sub=\"library\"]')?.classList.contains('active') && document.querySelectorAll('.poster-grid').length === 1");
				await HoldAsync(500);
				using JsonDocument libDoc = JsonDocument.Parse(await mainPage.ExecuteScriptAsync("(() => {\n  const cards = document.querySelectorAll('.poster-card').length;\n  const loadedCovers = Array.from(document.querySelectorAll('.poster-img')).filter(img => img.complete && img.naturalWidth > 0).length;\n  return { cards, loadedCovers };\n})()"));
				int @int = libDoc.RootElement.GetProperty("cards").GetInt32();
				int int2 = libDoc.RootElement.GetProperty("loadedCovers").GetInt32();
				bool flag7 = shellUi.CachedGames.Count == 0 || int2 > 0;
				MarkCheck("optiLibrarySubTab", libraryOn && @int == shellUi.CachedGames.Count && flag7, new
				{
					renderedGames = @int,
					cachedGames = shellUi.CachedGames.Count,
					loadedCovers = int2
				});
				await mainPage.ExecuteScriptAsync("document.querySelector('.sub-tab-btn[data-opti-sub=\"components\"]').click()");
				bool componentsOn = await WaitUntilAsync(mainPage, "document.querySelector('.sub-tab-btn[data-opti-sub=\"components\"]')?.classList.contains('active') && document.querySelectorAll('[data-install-comp]').length === 4 && document.querySelectorAll('[data-active-slot]').length === 2");
				await HoldAsync(250);
				bool persistent5 = componentsOn;
				MarkCheck("optiComponentsSubTab", persistent5, new
				{
					activeKernelSlot = (await mainPage.ExecuteScriptAsync("document.querySelector('[data-active-slot].active')?.dataset.activeSlot || ''")).Trim('"')
				});
				winMain.SetFullscreenMode(fullscreen: true);
				await HoldAsync(250);
				bool fullscreenMax = (winMain.WindowState == WindowState.Maximized || (winMain.ActualWidth >= screenRect.Width - 2.0 && winMain.ActualHeight >= screenRect.Height - 2.0)) && winMain.WindowStyle == WindowStyle.None;
				winMain.SetFullscreenMode(fullscreen: false);
				await HoldAsync(250);
				bool flag8 = winMain.ActualWidth <= screenRect.Width + 1.0 && winMain.ActualHeight <= screenRect.Height + 1.0;
				MarkCheck("fullscreenToggle", fullscreenMax && flag8, new
				{
					fullscreenMax = fullscreenMax,
					restoreFits = flag8
				});
				await mainPage.ExecuteScriptAsync("document.querySelector('.tab-btn[data-nav=\"handheld\"]').click()");
				await WaitUntilAsync(mainPage, "document.querySelectorAll('[data-tdp-watt]').length >= 3");
				await mainPage.ExecuteScriptAsync("document.getElementById('btnOpenQam').click()");
				await WaitForQamWindowAsync(winQam);
				bool panelShown = winQam.IsVisible && winQam.WebViewInitialized;
				bool panelHomeReady2 = false;
				bool panelNoScroll = false;
				bool panelWidthOk = false;
				bool panelOsdPass = false;
				bool panelControlsPass = false;
				bool panelOptiPass2 = false;
				int width = 0;
				if (panelShown)
				{
					CoreWebView2 railPage = winQam.QamWebView.CoreWebView2;
					if (railPage != null)
					{
						panelHomeReady2 = await WaitUntilAsync(railPage, "document.body.classList.contains('mode-qam') && !document.getElementById('qamRail').classList.contains('hidden') && document.querySelector('.qam-rail-btn[data-qam-tab=\"handheld\"]')?.classList.contains('active') && document.querySelectorAll('.qam-rail-btn').length === 6 && document.querySelectorAll('select').length === 0 && document.documentElement.scrollWidth <= document.documentElement.clientWidth + 2 && document.getElementById('btnTdpDec')?.textContent?.trim() === '−1W' && document.getElementById('btnTdpInc')?.textContent?.trim() === '+1W' && document.querySelectorAll('[data-cpu-boost]').length === 3 && document.querySelectorAll('[data-fan-mode]').length === 3");
						string text2 = await railPage.ExecuteScriptAsync("(() => {\n  const r = document.getElementById('tdpRangeInput');\n  const ro = document.getElementById('qamTdpReadout');\n  if (!r || !ro) return false;\n  const orig = r.value;\n  const probe = orig === '47' ? '48' : '47';\n  r.value = probe;\n  r.dispatchEvent(new Event('input', { bubbles: true }));\n  const updated = ro.textContent.includes(probe + 'W');\n  r.value = orig;\n  r.dispatchEvent(new Event('input', { bubbles: true }));\n  return updated;\n})()");
						panelHomeReady2 = panelHomeReady2 && string.Equals(text2.Trim(), "true", StringComparison.OrdinalIgnoreCase);
						panelNoScroll = string.Equals((await railPage.ExecuteScriptAsync("(() => { const mv = document.getElementById('mainView'); return Boolean(mv) && mv.scrollHeight <= mv.clientHeight + 2; })()")).Trim(), "true", StringComparison.OrdinalIgnoreCase);
						await HoldAsync(200);
						panelWidthOk = Math.Abs(winQam.ActualWidth - 440.0) < 2.0;
						await ApplyChromeAsync("bento", "aurora");
						await PrepareCleanCaptureAsync(railPage);
						await CapturePngAsync(railPage, evidenceDir, "v5_08_qam_quick_aurora.png");
						await ApplyChromeAsync("bento", "frost");
						await PrepareCleanCaptureAsync(railPage);
						await CapturePngAsync(railPage, evidenceDir, "v5_09_qam_quick_frost.png");
						await ApplyChromeAsync(origUiLayout, origUiTheme);
						await PrepareCleanCaptureAsync(railPage);
						await railPage.ExecuteScriptAsync("document.querySelector('.qam-rail-btn[data-qam-tab=\"opti\"]').click()");
						panelOptiPass2 = await WaitUntilAsync(railPage, "document.querySelector('.qam-rail-btn[data-qam-tab=\"opti\"]')?.classList.contains('active') && Boolean(document.getElementById('qamStatusBanner')) && Boolean(document.getElementById('btnQamOpenGamePicker')) && document.documentElement.scrollWidth <= document.documentElement.clientWidth + 2");
						await HoldAsync(180);
						await PrepareCleanCaptureAsync(railPage);
						await CapturePngAsync(railPage, evidenceDir, "v4_10_qam_opti.png");
						await railPage.ExecuteScriptAsync("document.getElementById('btnQamOpenGamePicker').click()");
						persistent5 = await WaitUntilAsync(railPage, "Boolean(document.querySelector('.qam-game-picker-view')) && Boolean(document.getElementById('btnQamBackToTune')) && document.querySelectorAll('.qam-game-row').length >= 1");
						await railPage.ExecuteScriptAsync("document.getElementById('btnQamBackToTune').click()");
						await WaitUntilAsync(railPage, "Boolean(document.getElementById('qamStatusBanner'))");
						panelOptiPass2 = panelOptiPass2 && persistent5;
						await railPage.ExecuteScriptAsync("document.querySelector('.qam-rail-btn[data-qam-tab=\"osd\"]').click()");
						panelOsdPass = await WaitUntilAsync(railPage, "document.querySelector('.qam-rail-btn[data-qam-tab=\"osd\"]')?.classList.contains('active') && Boolean(document.querySelector('#qamOsdSparkline svg')) && Boolean(document.getElementById('qamKpiFps')?.textContent?.trim()) && document.querySelectorAll('[data-osd-level]').length >= 5 && document.documentElement.scrollWidth <= document.documentElement.clientWidth + 2");
						await HoldAsync(180);
						await PrepareCleanCaptureAsync(railPage);
						await CapturePngAsync(railPage, evidenceDir, "v4_11_qam_osd.png");
						await railPage.ExecuteScriptAsync("document.querySelector('.qam-rail-btn[data-qam-tab=\"controls\"]').click()");
						panelControlsPass = await WaitUntilAsync(railPage, "document.querySelector('.qam-rail-btn[data-qam-tab=\"controls\"]')?.classList.contains('active') && Boolean(document.getElementById('swInterceptMenuBtn')) && Boolean(document.getElementById('swInterceptOsk')) && document.documentElement.scrollWidth <= document.documentElement.clientWidth + 2");
						await HoldAsync(180);
						await PrepareCleanCaptureAsync(railPage);
						await CapturePngAsync(railPage, evidenceDir, "v4_12_qam_controls.png");
						int.TryParse(await railPage.ExecuteScriptAsync("(window.__hoErrors || []).length"), out width);
						await railPage.ExecuteScriptAsync("document.getElementById('btnQamClose').click()");
					}
				}
				DateTime qamHideDeadline = DateTime.UtcNow.AddSeconds(4.0);
				while (DateTime.UtcNow < qamHideDeadline && winQam.IsVisible)
				{
					await HoldAsync(80);
				}
				bool flag9 = !winQam.IsVisible;
				MarkCheck("qamHandheldFirstAndClose", panelShown && panelHomeReady2 && panelNoScroll && panelWidthOk && panelOsdPass && panelControlsPass && panelOptiPass2 && flag9, new
				{
					panelShown = panelShown,
					panelHomeReady = panelHomeReady2,
					panelNoScroll = panelNoScroll,
					panelWidthOk = panelWidthOk,
					panelOsdPass = panelOsdPass,
					panelControlsPass = panelControlsPass,
					panelOptiPass = panelOptiPass2,
					qamActualWidth = Math.Round(winQam.ActualWidth, 1),
					panelHidden = flag9
				});
				await CheckOverlayCompatAsync(winQam, winHud, shellUi, MarkCheck);
				await CheckKeyboardAsync(mainPage, MarkCheck);
				int.TryParse(await mainPage.ExecuteScriptAsync("(window.__hoErrors || []).length"), out var errMainTotal);
				string text3 = ((errMainTotal > 0) ? (await mainPage.ExecuteScriptAsync("JSON.stringify(window.__hoErrors)")) : "[]");
				string errMainList = text3;
				MarkCheck("zeroJsErrors", errMainTotal == 0 && width == 0, new
				{
					errMainTotal = errMainTotal,
					panelErrTotal = width,
					errMainList = errMainList
				});
			}
			async Task ApplyChromeAsync(string layoutId, string themeId)
			{
				await mainPage.ExecuteScriptAsync("(() => {\n  const curL = document.body.dataset.layout || 'bento';\n  if (curL !== '" + layoutId + "') document.getElementById('btnLayoutSwitch')?.click();\n})()");
				await HoldAsync(160);
				await mainPage.ExecuteScriptAsync("(() => {\n  for (let i = 0; i < 6; i++) {\n    const curT = document.body.dataset.theme || 'aurora';\n    if (curT === '" + themeId + "') break;\n    document.getElementById('btnThemeSwitch')?.click();\n  }\n})()");
				await HoldAsync(180);
				await mainPage.ExecuteScriptAsync("document.getElementById('toastStack').innerHTML = ''; document.querySelectorAll('.gp-focused').forEach(e => e.classList.remove('gp-focused'));");
				await HoldAsync(60);
			}
		}
		catch (Exception ex)
		{
			everyPassed = false;
			runResults["fatalException"] = new
			{
				passed = false,
				detail = ex.ToString()
			};
		}
		string reportJson = JsonSerializer.Serialize(new { everyPassed, evidenceDir, runResults }, new JsonSerializerOptions
		{
			WriteIndented = true
		});
		await File.WriteAllTextAsync(Path.Combine(evidenceDir, "gui_verify_report.json"), reportJson);
		Console.WriteLine(reportJson);
		return (!everyPassed) ? 1 : 0;
		void MarkCheck(string name, bool passed, object? detail = null)
		{
			if (!passed)
			{
				everyPassed = false;
			}
			runResults[name] = new { passed, detail };
		}
	}

	private static async Task CheckOverlayCompatAsync(QamWindow winQam, OverlayHudWindow winHud, WebUiBridge shellUi, Action<string, bool, object?> record)
	{
		int oldHudTier = shellUi.Settings.OverlayLevel;
		string oldHudAnchor = shellUi.Settings.OverlayPosition;
		double oldHudAlpha = shellUi.Settings.OverlayOpacity;
		Window? fakeGame = null;
		try
		{
			winHud.ApplySettings(2, "top-left", 0.88);
			winHud.UpdateMetrics(shellUi.LatestSystemState, shellUi.RunningGame, shellUi.Settings.CurrentTdpWatts);
			await HoldAsync(80);
			fakeGame = new Window
			{
				WindowStyle = WindowStyle.None,
				ResizeMode = ResizeMode.NoResize,
				Width = 320.0,
				Height = 240.0,
				Left = 10.0,
				Top = 10.0,
				Topmost = true,
				ShowInTaskbar = false,
				Background = System.Windows.Media.Brushes.Black
			};
			fakeGame.Show();
			fakeGame.Activate();
			nint fakeHwnd = new WindowInteropHelper(fakeGame).Handle;
			Win32Interop.ForceForegroundOverlay(fakeHwnd);
			await HoldAsync(80);
			nint hudHandle = new WindowInteropHelper(winHud).Handle;
			winHud.EnsureTopmostZOrder(forceReband: true);
			await HoldAsync(50);
			bool hudBeatTopmostGame = !Win32Interop.HasVisibleWindowAbove(hudHandle);
			nint fgBeforeQam = Win32Interop.NativeGetForegroundWindow();
			await winQam.ShowOverlayAsync();
			winHud.EnsureTopmostZOrder();
			await HoldAsync(150);
			nint panelHandle = new WindowInteropHelper(winQam).Handle;
			bool qamFocusableStyle = (Win32Interop.NativeGetWindowLong(panelHandle, -20) & 0x8000000) == 0;
			nint fgDuringQam = Win32Interop.NativeGetForegroundWindow();
			bool qamTookFocusFromGame = qamFocusableStyle && fgDuringQam != fakeHwnd && (fgDuringQam == 0 || Win32Interop.IsWindowOrChildForeground(panelHandle));
			bool qamAboveTopmostGame = !Win32Interop.HasVisibleWindowAbove(panelHandle, hudHandle);
			bool hudStillOnTop = !Win32Interop.HasVisibleWindowAbove(hudHandle);
			bool simulatedHeld = true;
			Task hideShieldTask = winQam.HideAndRestoreGameFocusAsync(() => simulatedHeld, forceShield: true);
			await HoldAsync(60);
			Win32Interop.WindowRect parkedRect;
			bool flag = Win32Interop.NativeGetWindowRect(panelHandle, out parkedRect);
			bool shieldHeldActive = winQam.IsClosingShieldActive && winQam.IsVisible && flag && parkedRect.Left <= -10000;
			simulatedHeld = false;
			Stopwatch drainSw = Stopwatch.StartNew();
			await hideShieldTask;
			drainSw.Stop();
			bool shieldReleasedCleanly = !winQam.IsVisible && !winQam.IsClosingShieldActive && winQam.Left >= 0.0 && drainSw.ElapsedMilliseconds >= 130;
			bool closingShieldHeldAndReleased = shieldHeldActive && shieldReleasedCleanly;
			await HoldAsync(60);
			Win32Interop.NativeShowWindow(fakeHwnd, 6);
			await HoldAsync(50);
			bool wasIconic = Win32Interop.NativeIsIconic(fakeHwnd);
			Win32Interop.RestoreWindowFocusIfValid(fakeHwnd);
			await HoldAsync(50);
			bool flag2 = wasIconic && !Win32Interop.NativeIsIconic(fakeHwnd);
			record("fullscreenOverlayCompatibility", hudBeatTopmostGame && qamFocusableStyle && qamTookFocusFromGame && qamAboveTopmostGame && hudStillOnTop && closingShieldHeldAndReleased && flag2, new
			{
				hudBeatTopmostGame = hudBeatTopmostGame,
				qamFocusableStyle = qamFocusableStyle,
				qamTookFocusFromGame = qamTookFocusFromGame,
				qamAboveTopmostGame = qamAboveTopmostGame,
				hudStillOnTop = hudStillOnTop,
				qamIsActive = winQam.IsActive,
				shieldHeldActive = shieldHeldActive,
				parkedLeft = parkedRect.Left,
				drainElapsedMs = drainSw.ElapsedMilliseconds,
				shieldReleasedCleanly = shieldReleasedCleanly,
				closingShieldHeldAndReleased = closingShieldHeldAndReleased,
				iconicGameRestored = flag2,
				fgBeforeQam = $"0x{fgBeforeQam:X}",
				fgDuringQam = $"0x{fgDuringQam:X}",
				fakeHwnd = $"0x{fakeHwnd:X}"
			});
		}
		finally
		{
			if (winQam.IsVisible)
			{
				winQam.Hide();
			}
			fakeGame?.Close();
			winHud.ApplySettings(oldHudTier, oldHudAnchor, oldHudAlpha);
		}
	}

	private static async Task CheckKeyboardAsync(CoreWebView2 mainPage, Action<string, bool, object?> record)
	{
		if (HandheldToolboxService.QueryTabTipVisible())
		{
			await Task.Run(() => HandheldToolboxService.ToggleOnScreenKeyboard("tabtip", fromUiClick: false, true));
			await HoldAsync(500);
		}
		string chordOpenMsg = await Task.Run(() => HandheldToolboxService.ToggleOnScreenKeyboard("tabtip", fromUiClick: false, false));
		bool chordOpened = await AwaitTabTipAsync(expectedVisible: true, 1500);
		await HoldAsync(400);
		bool hookSawOpenBeforeChord = HandheldToolboxService.ShouldCloseFromHookSnapshot();
		Win32Interop.SendStandaloneCtrlTap();
		await HoldAsync(90);
		string chordCloseMsg = await Task.Run(() => HandheldToolboxService.ToggleOnScreenKeyboard("tabtip", fromUiClick: false, hookSawOpenBeforeChord, fromPhysicalChord: true));
		bool chordClosed = await AwaitTabTipAsync(expectedVisible: false, 1200);
		bool flag = chordClosed;
		if (flag)
		{
			flag = await RemainsHiddenAsync(650);
		}
		bool chordStayedClosed = flag;
		await mainPage.ExecuteScriptAsync("document.querySelector('.tab-btn[data-nav=\"controls\"]')?.click()");
		bool controlsReadyForOsk = await WaitUntilAsync(mainPage, "Boolean(document.getElementById('btnTestOsk'))");
		await HoldAsync(150);
		await mainPage.ExecuteScriptAsync("document.getElementById('btnTestOsk')?.click()");
		bool uiClickOpened = await AwaitTabTipAsync(expectedVisible: true, 1500);
		await HoldAsync(520);
		await mainPage.ExecuteScriptAsync("document.getElementById('btnTestOsk')?.click()");
		bool uiClickClosed = await AwaitTabTipAsync(expectedVisible: false, 1500);
		flag = uiClickClosed;
		if (flag)
		{
			flag = await RemainsHiddenAsync(650);
		}
		bool flag2 = flag;
		bool flag3 = Process.GetProcessesByName("GPDKeyboard").Length == 0;
		record("oskTabTipOpenAndClose", chordOpened && hookSawOpenBeforeChord && chordStayedClosed && controlsReadyForOsk && uiClickOpened && flag2 && flag3, new
		{
			chordOpened = chordOpened,
			hookSawOpenBeforeChord = hookSawOpenBeforeChord,
			chordClosed = chordClosed,
			chordStayedClosed = chordStayedClosed,
			controlsReadyForOsk = controlsReadyForOsk,
			uiClickOpened = uiClickOpened,
			uiClickClosed = uiClickClosed,
			uiClickStayedClosed = flag2,
			noGpdKeyboardSpawned = flag3,
			chordOpenMsg = chordOpenMsg,
			chordCloseMsg = chordCloseMsg
		});
	}

	private static async Task<bool> AwaitTabTipAsync(bool expectedVisible, int timeoutMs)
	{
		DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
		while (DateTime.UtcNow < deadline)
		{
			if (HandheldToolboxService.QueryTabTipVisible() == expectedVisible)
			{
				return true;
			}
			await HoldAsync(50);
		}
		return false;
	}

	private static async Task<bool> RemainsHiddenAsync(int watchMs)
	{
		for (int elapsed = 0; elapsed < watchMs; elapsed += 60)
		{
			await HoldAsync(60);
			if (HandheldToolboxService.QueryTabTipVisible())
			{
				return false;
			}
		}
		return true;
	}

	private void SetupTrayIcon()
	{
		ContextMenuStrip contextMenuStrip = new ContextMenuStrip();
		_trayOpenConsoleItem = new ToolStripMenuItem("打开界面", null, delegate
		{
			base.Dispatcher.Invoke(ShowOrActivateMainConsole);
		});
		_trayExitItem = new ToolStripMenuItem("退出", null, delegate
		{
			base.Dispatcher.Invoke(ShutdownApplication);
		});
		contextMenuStrip.Items.Add(_trayOpenConsoleItem);
		contextMenuStrip.Items.Add(_trayExitItem);
		Icon icon = ((!string.IsNullOrWhiteSpace(Environment.ProcessPath) && File.Exists(Environment.ProcessPath)) ? (Icon.ExtractAssociatedIcon(Environment.ProcessPath) ?? SystemIcons.Application) : SystemIcons.Application);
		_trayIcon = new NotifyIcon
		{
			Icon = icon,
			Text = "MaxTool",
			Visible = true,
			ContextMenuStrip = contextMenuStrip
		};
		_trayIcon.DoubleClick += delegate
		{
			base.Dispatcher.Invoke(ShowOrActivateMainConsole);
		};
		UpdateTrayLocalization(_bridge?.EffectiveLanguage ?? UiLanguageResolver.ResolveEffectiveLanguage(null));
	}

	private void UpdateTrayLocalization(string effectiveLanguage)
	{
		bool flag = string.Equals(effectiveLanguage, "en-US", StringComparison.OrdinalIgnoreCase);
		if (_trayOpenConsoleItem != null)
		{
			_trayOpenConsoleItem.Text = (flag ? "Open" : "打开界面");
		}
		if (_trayExitItem != null)
		{
			_trayExitItem.Text = (flag ? "Exit" : "退出");
		}
		if (_trayIcon != null)
		{
			_trayIcon.Text = "MaxTool";
		}
	}

	private void ShutdownApplication()
	{
		ShutdownApplicationWithCode(0);
	}

	private void ShutdownApplicationWithCode(int exitCode)
	{
		Volatile.Write(ref _overlayShutdownRequested, 1);
		Cleanup(delegate
		{
			_pollTimer?.Stop();
		});
		Cleanup(delegate
		{
			_topmostGuardTimer?.Stop();
		});
		if (_winEventHookForeground != 0)
		{
			Win32Interop.NativeUnhookWinEvent(_winEventHookForeground);
			_winEventHookForeground = 0;
		}
		if (_winEventHookMinimizeEnd != 0)
		{
			Win32Interop.NativeUnhookWinEvent(_winEventHookMinimizeEnd);
			_winEventHookMinimizeEnd = 0;
		}
		_winEventProc = null;
		try
		{
			NvidiaDriverSnapshot nvidiaDriverSnapshot = NvidiaDriverControl.Probe();
			if (nvidiaDriverSnapshot.PausedFlagPresent && nvidiaDriverSnapshot.EgpuPresent)
			{
				Task.Run(() => NvidiaDriverControl.ForceResumeAsync("shutdown-with-egpu")).Wait(TimeSpan.FromSeconds(12.0));
			}
		}
		catch
		{
		}
		Cleanup(delegate
		{
			HandheldToolboxService.DetachInputPaneWatcher();
		});
		Cleanup(delegate
		{
			_inputHub?.Dispose();
		});
		Cleanup(delegate
		{
			ReleaseSystemNotifications();
		});
		Cleanup(delegate
		{
			_hiddenHotkeyHost?.RemoveHook(PowerBroadcastWndProc);
		});
		Cleanup(delegate
		{
			_hiddenHotkeyHost?.RemoveHook(DeviceChangeWndProc);
		});
		Cleanup(delegate
		{
			_hiddenHotkeyHost?.Dispose();
		});
		OverlayHudWindow? closingHud = _overlayHudWindow;
		_overlayHudWindow = null;
		Cleanup(delegate
		{
			closingHud?.Close();
		});
		Cleanup(delegate
		{
			_noticeService?.Dispose();
		});
		Cleanup(delegate
		{
			_bridge?.Dispose();
		});
		if (_trayIcon != null)
		{
			_trayIcon.Visible = false;
			Cleanup(delegate
			{
				_trayIcon.Dispose();
			});
		}
		Cleanup(delegate
		{
			_mainWindow?.DisposeWebViewForExit();
		});
		Cleanup(delegate
		{
			_qamWindow?.DisposeWebViewForExit();
		});
		Cleanup(delegate
		{
			_mainWindow?.AllowRealClose();
		});
		Cleanup(delegate
		{
			_mainWindow?.Close();
		});
		Cleanup(delegate
		{
			_qamWindow?.Close();
		});
		try
		{
			PawnIoHardwareDaemon.Embedded?.StopEmbedded();
		}
		catch
		{
		}
		try
		{
			_showMainConsoleGate?.Dispose();
		}
		catch
		{
		}
		_showMainConsoleGate = null;
		try
		{
			_gracefulExitGate?.Dispose();
		}
		catch
		{
		}
		_gracefulExitGate = null;
		try
		{
			_showTaskMgrGate?.Dispose();
		}
		catch
		{
		}
		_showTaskMgrGate = null;
		try { _taskMgrWindowVisible?.Reset(); _taskMgrWindowVisible?.Dispose(); } catch (ObjectDisposedException) { }
		_taskMgrWindowVisible = null;
		Cleanup(delegate
		{
			_singleInstanceMutex?.Dispose();
		});
		_singleInstanceMutex = null;
		Shutdown(exitCode);
		static void Cleanup(Action close)
		{
			try
			{
				close();
			}
			catch (Exception value)
			{
				Trace.WriteLine(value);
			}
		}
	}

	private void ReleaseSystemNotifications()
	{
		if (_suspendResumeNotifyHandle != 0)
		{
			try
			{
				Win32Interop.NativeUnregisterSuspendResumeNotification(_suspendResumeNotifyHandle);
			}
			catch
			{
			}
			_suspendResumeNotifyHandle = 0;
		}
		if (_displayPowerNotifyHandle != 0)
		{
			try
			{
				Win32Interop.NativeUnregisterPowerSettingNotification(_displayPowerNotifyHandle);
			}
			catch
			{
			}
			_displayPowerNotifyHandle = 0;
		}
		if (_sessionSwitchSubscribed)
		{
			try
			{
				SystemEvents.SessionSwitch -= OnSystemSessionSwitch;
			}
			catch
			{
			}
			_sessionSwitchSubscribed = false;
		}
	}

	private bool ShouldSuppressLegacyOsk()
	{
		AppSettings? appSettings = _bridge?.Settings;
		if (appSettings != null && appSettings.InterceptPhysicalOskButton)
		{
			return !string.Equals((appSettings.PreferredOskMode ?? "tabtip").Trim(), "osk", StringComparison.OrdinalIgnoreCase);
		}
		return false;
	}

	private void OnSystemSessionSwitch(object? sender, SessionSwitchEventArgs e)
	{
		if (e.Reason == SessionSwitchReason.SessionLock)
		{
			if (ShouldSuppressLegacyOsk())
			{
				HandheldToolboxService.ClearLegacyOskPersistenceState();
				HandheldToolboxService.TryDismissLegacyOsk();
			}
		}
		else if (e.Reason == SessionSwitchReason.SessionUnlock)
		{
			_inputHub?.ReinstallKeyboardHook();
			if (ShouldSuppressLegacyOsk())
			{
				HandheldToolboxService.SuppressLegacyOskAcrossSleepWakeAsync(shouldSuppress: true);
			}
		}
	}

	private nint DeviceChangeWndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
	{
		if (msg != 537)
		{
			return 0;
		}
		nint num = wParam;
		int num2 = (int)((IntPtr)num).ToInt64();
		if (num2 == 7 || num2 == 32768 || num2 == 32772)
		{
			// Do not synchronously enumerate PnP or reset NVML on the window thread.
			// Pending blocks automatic writes until the merged topology check.
			_bridge?.MarkEgpuDeviceNotice();
		}
		if (num2 == 32768 || num2 == 32772)
		{
			bool flag = num2 == 32768;
			TryScheduleNvidiaDriverReconcile(flag ? "device-arrival" : "device-removal", 2500, 8000);
		}
		else if (num2 == 7)
		{
			TryScheduleNvidiaDriverReconcile("device-node-change", 2500, 8000);
		}
		return 0;
	}

	private static async Task RestoreDockSafelyAsync(WebUiBridge bridge, string reason)
	{
		try
		{
			await bridge.TryReapplyEgpuAfterReconnectAsync(reason).ConfigureAwait(continueOnCapturedContext: false);
		}
		catch (Exception ex)
		{
			OsdEventLog.Write("dock retry " + ex.GetType().Name);
		}
	}

	private void TryScheduleNvidiaDriverReconcile(string reason, int delayMs, int minIntervalMs)
	{
		Volatile.Write(ref _pendingDeviceReason, reason);
		if (Interlocked.CompareExchange(ref _driverReconcileRunning, 1, 0) != 0)
		{
			return;
		}
		Task.Run(async delegate
		{
			_ = 2;
			try
			{
				while (Volatile.Read(ref _overlayShutdownRequested) == 0)
				{
					string? pending = Interlocked.Exchange(ref _pendingDeviceReason, null);
					if (pending == null) break;
					WebUiBridge? bridge = _bridge;
					if (bridge == null) continue;
					long deviceToken = bridge.PendingEgpuDeviceNotice;
					bool device = deviceToken != 0 || pending.StartsWith("device-", StringComparison.Ordinal);
					if (device && !pending.StartsWith("device-", StringComparison.Ordinal)) pending = "device-node-change";
					long since = Environment.TickCount64 - Interlocked.Read(ref _lastDriverReconcileTick);
					int wait = (int)Math.Max(device ? 2500 : delayMs, (device ? 8000 : minIntervalMs) - since);
					long end = Environment.TickCount64 + wait;
					// A newer actual device notice can interrupt a long source-mode wait.
					while (Environment.TickCount64 < end && Volatile.Read(ref _overlayShutdownRequested) == 0 &&
						Volatile.Read(ref _pendingDeviceReason) == null)
						await Task.Delay((int)Math.Clamp(end - Environment.TickCount64, 1L, 250L)).ConfigureAwait(false);
					if (Volatile.Read(ref _overlayShutdownRequested) != 0 || _bridge != bridge) break;
					if (Volatile.Read(ref _pendingDeviceReason) != null) continue;
					if (device)
					{
						bool changed = NvidiaDriverControl.DeviceChanged();
						if (changed) bridge.InvalidateEgpuReadiness();
						bridge.CompleteEgpuDeviceNotice(deviceToken);
						if (!changed) continue; // non-NVIDIA USB/HID notification with unchanged complete topology
					}
					long revision = NvidiaDriverControl.Revision;
					bool StillWanted() => _bridge == bridge && Volatile.Read(ref _overlayShutdownRequested) == 0 &&
						bridge.PendingEgpuDeviceNotice == 0 && revision == NvidiaDriverControl.Revision;
					if (!StillWanted()) continue;
					Interlocked.Exchange(ref _lastDriverReconcileTick, Environment.TickCount64);
					await bridge.ReconcileAutoDriverPreferenceAsync(pending, StillWanted).ConfigureAwait(false);
					if (device && StillWanted())
					{
						await Task.Delay(500).ConfigureAwait(false);
						if (StillWanted()) _ = RestoreDockSafelyAsync(bridge, pending);
					}
				}
			}
			catch (Exception ex)
			{
				OsdEventLog.Write("nvdriver reconcile failed " + ex.GetType().Name);
			}
			finally
			{
				Interlocked.Exchange(ref _driverReconcileRunning, 0);
				if (Volatile.Read(ref _overlayShutdownRequested) == 0)
				{
					string? text = Volatile.Read(ref _pendingDeviceReason);
					if (text != null)
					{
						TryScheduleNvidiaDriverReconcile(text, delayMs, minIntervalMs);
					}
				}
			}
		});
	}

	private nint PowerBroadcastWndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
	{
		if (msg != 536)
		{
			return 0;
		}
		nint num = wParam;
		uint num2 = (uint)((IntPtr)num).ToInt64();
		bool flag;
		switch (num2)
		{
		case 4u:
			_bridge?.NotifySystemPowerSuspend("WM_POWERBROADCAST:PBT_APMSUSPEND");
			if (ShouldSuppressLegacyOsk())
			{
				HandheldToolboxService.ClearLegacyOskPersistenceState();
				HandheldToolboxService.TryDismissLegacyOsk();
			}
			return 0;
		case 6u:
		case 7u:
		case 18u:
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (flag)
		{
			_inputHub?.ReinstallKeyboardHook();
			_bridge?.NotifySystemPowerResume($"WM_POWERBROADCAST:0x{num2:X}");
			if (ShouldSuppressLegacyOsk())
			{
				HandheldToolboxService.SuppressLegacyOskAcrossSleepWakeAsync(shouldSuppress: true);
			}
		}
		else if (num2 == 32787 && lParam != 0)
		{
			try
			{
				Win32Interop.PowerBroadcastData powerBroadcastData = Marshal.PtrToStructure<Win32Interop.PowerBroadcastData>(lParam);
				if (powerBroadcastData.PowerSetting == Win32Interop.ConsoleDisplayStateGuid && powerBroadcastData.DataLength >= 1)
				{
					int data = powerBroadcastData.Data;
					bool flag2 = _lastConsoleDisplayState == 0;
					_lastConsoleDisplayState = data;
					if (data == 0)
					{
						_bridge?.NotifyDisplayPowerStateChanged(displayOn: false);
					}
					else if (flag2 && data != 0)
					{
						_bridge?.NotifyDisplayPowerStateChanged(displayOn: true);
						WebUiBridge? bridge = _bridge;
						if (bridge != null && !bridge.Settings.SleepStrictSuspendOnly)
						{
							_inputHub?.ReinstallKeyboardHook();
							_bridge?.NotifySystemPowerResume("DisplayWake");
							if (ShouldSuppressLegacyOsk())
							{
								HandheldToolboxService.SuppressLegacyOskAcrossSleepWakeAsync(shouldSuppress: true);
							}
						}
					}
				}
			}
			catch
			{
			}
		}
		return 0;
	}

	private void WireNavigationEvents()
	{
		if (_inputHub != null && _bridge != null && _mainWindow != null && _qamWindow != null)
		{
			WireInputHubEvents(_inputHub, _bridge);
			WireBridgeEvents(_bridge);
			WireWindowEvents(_mainWindow, _qamWindow);
		}
	}

	private void WireInputHubEvents(InputHubService inputHub, WebUiBridge bridge)
	{
		InputHubService inputHub2 = inputHub;
		WebUiBridge bridge2 = bridge;
		inputHub2.ToggleQamRequested += delegate
		{
			base.Dispatcher.InvokeAsync((Func<Task>)async delegate
			{
				inputHub2.SuppressUntilGamepadRelease();
				if (_qamWindow is { } currentQam) await currentQam.ToggleOverlayAsync();
				UpdateUiActiveFlag();
				ScheduleOverlayTopmostBurst(_qamWindow?.ShownWithoutActivation ?? false);
			});
		};
		inputHub2.ToggleConsoleRequested += delegate
		{
			base.Dispatcher.InvokeAsync(ToggleMainConsole);
		};
		inputHub2.SendInsertToGameRequested += delegate
		{
			Task.Run(async delegate
			{
				await Task.Delay(120);
				await bridge2.SendInsertKeyToGameAsync();
			});
		};
		inputHub2.CycleOsdRequested += delegate(OsdCycleSource src)
		{
			base.Dispatcher.InvokeAsync(delegate
			{
				bridge2.CycleOverlayHud(src);
			});
		};
		inputHub2.ToggleMonitorOverlayRequested += delegate
		{
			base.Dispatcher.InvokeAsync(delegate
			{
				bridge2.ToggleMonitorOverlay();
			});
		};
		inputHub2.TdpUpRequested += delegate
		{
			try
			{
				bridge2.AdjustTdpByHotkey(Math.Max(1, bridge2.Settings.HotkeyTdpStepWatts));
			}
			catch
			{
			}
		};
		inputHub2.TdpDownRequested += delegate
		{
			try
			{
				int num = bridge2.Settings.HotkeyTdpDownStepWatts;
				if (num <= 0)
				{
					num = bridge2.Settings.HotkeyTdpStepWatts;
				}
				bridge2.AdjustTdpByHotkey(-Math.Max(1, num));
			}
			catch
			{
			}
		};
		inputHub2.LaunchAppRequested += delegate
		{
			try
			{
				InputHubService.DiagLog("launch-app: handler entered");
				bridge2.LaunchConfiguredApp();
				InputHubService.DiagLog("launch-app: handler finished");
			}
			catch (Exception ex)
			{
				InputHubService.DiagLog("launch-app: handler threw " + ex.Message);
			}
		};
		inputHub2.RsrHotkeyRequested += delegate
		{
			try
			{
				bridge2.ToggleAmdRsrByHotkey();
			}
			catch
			{
			}
		};
		inputHub2.ScreenshotRequested += delegate
		{
			try
			{
				string receipt = HandheldToolboxService.CaptureFullScreenSilent();
				_noticeService?.ShowScreenshot(receipt);
			}
			catch
			{
			}
		};
		inputHub2.CustomHotkeyRequested += delegate(int index)
		{
			LaunchCustomHotkey(bridge2, index);
		};
		inputHub2.CapsLockToggled += delegate(bool on)
		{
			_noticeService?.ShowCapsLock(on);
		};
		inputHub2.ToggleMouseModeRequested += delegate
		{
			base.Dispatcher.InvokeAsync(delegate
			{
				bridge2.ToggleGamepadMouseMode();
			});
		};
		inputHub2.ToggleOnScreenKeyboardRequested += delegate(bool forceClose)
		{
			base.Dispatcher.InvokeAsync((Func<Task>)async delegate
			{
				_bridge?.TriggerPhysicalOskToggle(forceClose);
				UpdateUiActiveFlag();
				await Task.Delay(250);
				if (!base.Dispatcher.HasShutdownStarted && !base.Dispatcher.HasShutdownFinished)
				{
					UpdateUiActiveFlag();
				}
			});
		};
	}

	private static void LaunchCustomHotkey(WebUiBridge bridge, int index)
	{
		try
		{
			List<CustomHotkeyBinding> customHotkeys = bridge.Settings.CustomHotkeys;
			if (customHotkeys == null || index < 0 || index >= customHotkeys.Count)
			{
				return;
			}
			string text = customHotkeys[index]?.TargetPath ?? string.Empty;
			if (!string.IsNullOrWhiteSpace(text))
			{
				InputHubService.DiagLog($"custom-hotkey: idx={index} path={text}");
				if (!File.Exists(text))
				{
					InputHubService.DiagLog($"custom-hotkey: missing path idx={index}");
				}
				else
				{
					Process.Start(string.Equals(Path.GetExtension(text), ".lnk", StringComparison.OrdinalIgnoreCase) ? new ProcessStartInfo("explorer.exe", "\"" + text + "\"")
					{
						UseShellExecute = true
					} : new ProcessStartInfo(text)
					{
						UseShellExecute = true
					});
				}
			}
		}
		catch (Exception ex)
		{
			InputHubService.DiagLog("custom-hotkey: threw " + ex.Message);
		}
	}

	private void WireBridgeEvents(WebUiBridge bridge)
	{
		WebUiBridge bridge2 = bridge;
		bridge2.FormattedNotice += delegate(string text, string icon)
		{
			_noticeService?.Show(text, icon);
		};
		bridge2.NoticeRequested += delegate(string text)
		{
			bool flag3 = text.Contains("TDP", StringComparison.OrdinalIgnoreCase) || text.Contains("功耗", StringComparison.Ordinal) || text.Contains("瓦", StringComparison.Ordinal);
			if (!flag3 || bridge2.Settings.NoticePowerChangeEnabled)
			{
				_noticeService?.Show(text, flag3 ? "⚡" : "");
			}
		};
		bridge2.BatteryLowNoticeRequested += delegate(int pct, bool charging)
		{
			_noticeService?.ShowBatteryLow(pct, charging);
		};
		bridge2.NoticePreviewRequested += delegate(string kind, string? style)
		{
			_noticeService?.Preview(kind, style);
		};
		bridge2.NoticeAppearanceChanged += delegate
		{
			base.Dispatcher.Invoke(delegate
			{
				_noticeService?.RefreshAppearance();
			});
		};
		bridge2.OverlayHudUpdated += delegate
		{
			if (CanDispatchOverlayUpdates)
			{
				base.Dispatcher.Invoke(delegate
				{
					if (CanDispatchOverlayUpdates)
					{
						ApplyOverlayHudFromSettings();
						ScheduleOverlayTopmostBurst(forceReband: true);
					}
				});
			}
		};
		bridge2.LanguageChanged += delegate(string lang)
		{
			string lang2 = lang;
			base.Dispatcher.Invoke(delegate
			{
				UpdateTrayLocalization(lang2);
			});
		};
		bridge2.WindowBackdropChanged += delegate(WindowBackdropMode backdrop, bool isLight)
		{
			base.Dispatcher.Invoke(delegate
			{
				_mainWindow?.ApplyBackdrop(backdrop, isLight);
				_qamWindow?.ApplyBackdrop(backdrop, isLight);
			});
		};
		bridge2.RequestHideQam += delegate
		{
			base.Dispatcher.InvokeAsync((Func<Task>)async delegate
			{
				_inputHub?.SuppressUntilGamepadRelease();
				if (_qamWindow is { } currentQam) await currentQam.HideAndRestoreGameFocusAsync();
				UpdateUiActiveFlag();
				ScheduleOverlayTopmostBurst(forceReband: true);
			});
		};
		bridge2.RequestHideQamAsync += async delegate
		{
			_inputHub?.SuppressUntilGamepadRelease();
			if (_qamWindow is { } currentQam) await currentQam.HideAndRestoreGameFocusAsync();
			UpdateUiActiveFlag();
			ScheduleOverlayTopmostBurst(forceReband: true);
		};
		bridge2.RequestToggleQam += delegate
		{
			base.Dispatcher.InvokeAsync((Func<Task>)async delegate
			{
				_inputHub?.SuppressUntilGamepadRelease();
				if (_qamWindow is { } currentQam) await currentQam.ToggleOverlayAsync();
				UpdateUiActiveFlag();
				ScheduleOverlayTopmostBurst(_qamWindow?.ShownWithoutActivation ?? false);
			});
		};
		bridge2.RequestBrowserViewsRecoveryAsync += async delegate
		{
			bool flag = _mainWindow == null;
			if (_mainWindow is { } window1666)
			{
				flag = await window1666.RecoverBrowserViewOnlyAsync();
			}
			bool mainOk = flag;
			flag = _qamWindow == null;
			if (_qamWindow is { } window1672)
			{
				flag = await window1672.RecoverBrowserViewOnlyAsync();
			}
			bool flag2 = flag;
			return mainOk && flag2;
		};
		bridge2.RequestShowConsole += ShowOrActivateMainConsole;
		bridge2.RequestToggleConsole += delegate
		{
			base.Dispatcher.InvokeAsync(ToggleMainConsole);
		};
		bridge2.RequestToggleFullscreen += delegate
		{
			base.Dispatcher.Invoke(delegate
			{
				_mainWindow?.ToggleFullscreen();
			});
		};
		bridge2.RequestLivingRoomMode += delegate(bool active)
		{
			base.Dispatcher.Invoke(delegate
			{
				if (active && _mainWindow != null && !_mainWindow.IsVisible)
				{
					ShowOrActivateMainConsole();
				}
				_mainWindow?.SetFullscreenMode(active);
			});
		};
		bridge2.RequestResizeWindow += delegate(string mode)
		{
			string mode2 = mode;
			base.Dispatcher.Invoke(delegate
			{
				if (bridge2.LivingRoomMode)
				{
					bridge2.SetLivingRoomMode(active: false);
				}
				_mainWindow?.ApplyWindowSize(mode2);
			});
		};
		bridge2.RequestStartWindowDrag += delegate
		{
			base.Dispatcher.Invoke(delegate
			{
				_mainWindow?.BeginDragMove();
			});
		};
		bridge2.GameEndedForQam += delegate
		{
			_qamWindow?.RecheckPlacement("游戏退出");
		};
		bridge2.RequestRepositionQam += delegate
		{
			base.Dispatcher.Invoke(delegate
			{
				_qamWindow?.RepositionOnRightEdge();
			});
		};
		bridge2.RequestMinimizeToTray += HideMainConsoleAndRestoreGame;
		bridge2.RequestMinimizeWindow += delegate
		{
			base.Dispatcher.Invoke(MinimizeMainConsole);
		};
		bridge2.RequestExitForRelaunch += delegate
		{
			base.Dispatcher.InvokeAsync(delegate
			{
				if (_bridge != null)
				{
					_bridge.SuppressHardwareCleanupOnDispose = true;
				}
				ShutdownApplication();
			});
		};
	}

	private void WireWindowEvents(MainWindow mainWindow, QamWindow qamWindow)
	{
		QamWindow qamWindow2 = qamWindow;
		mainWindow.CloseToTrayRequested += HideMainConsoleAndRestoreGame;
		qamWindow2.ClosingShieldChanged += delegate
		{
			UpdateUiActiveFlag();
			ScheduleOverlayTopmostBurst(forceReband: true);
		};
		mainWindow.Activated += delegate
		{
			UpdateUiActiveFlag();
		};
		mainWindow.Deactivated += delegate
		{
			UpdateUiActiveFlag();
			ScheduleOverlayTopmostBurst(forceReband: true);
		};
		mainWindow.IsVisibleChanged += delegate
		{
			UpdateUiActiveFlag();
			ScheduleOverlayTopmostBurst(forceReband: true);
		};
		qamWindow2.Activated += delegate
		{
			UpdateUiActiveFlag();
		};
		qamWindow2.Deactivated += delegate
		{
			UpdateUiActiveFlag();
			base.Dispatcher.BeginInvoke(new Action(CheckAutoDismissQamOnExternalFocus));
		};
		qamWindow2.IsVisibleChanged += delegate
		{
			if (!qamWindow2.IsPrewarming)
			{
				UpdateUiActiveFlag();
				ScheduleOverlayTopmostBurst(qamWindow2.ShownWithoutActivation);
			}
		};
	}

	private void CaptureExternalForegroundWindow()
	{
		_bridge?.RememberFrameForeground();
		nint num = Win32Interop.NativeGetForegroundWindow();
		if (num != 0 && Win32Interop.NativeIsWindow(num))
		{
			Win32Interop.NativeGetWindowThreadProcessId(num, out var processIdResult);
			if (processIdResult != (uint)Environment.ProcessId)
			{
				_lastExternalForegroundHwnd = num;
			}
		}
	}

	private void RestoreMainBoundsIfParked()
	{
		if (_mainWindow != null && _mainWasParkedOffscreen)
		{
			_mainWasParkedOffscreen = false;
			_mainWindow.Left = _savedMainLeft;
			_mainWindow.Top = _savedMainTop;
			if (_savedMainState == WindowState.Maximized)
			{
				_mainWindow.WindowState = WindowState.Maximized;
			}
		}
	}

	private void MinimizeMainConsole()
	{
		if (_mainWindow != null)
		{
			_consoleCloseVersion++;
			_isConsoleClosingShieldActive = false;
			_mainWindow.WindowState = WindowState.Minimized;
		}
	}

	private void ToggleMainConsole()
	{
		MainWindow? mainWindow = _mainWindow;
		if (mainWindow != null && mainWindow.IsVisible && mainWindow.WindowState != WindowState.Minimized && !_isConsoleClosingShieldActive)
		{
			HideMainConsoleAndRestoreGame();
		}
		else
		{
			ShowOrActivateMainConsole();
		}
	}

	private void ShowOrActivateMainConsole()
	{
		if (_mainWindow == null)
		{
			return;
		}
		_consoleCloseVersion++;
		_isConsoleClosingShieldActive = false;
		RestoreMainBoundsIfParked();
		_mainWindow.Opacity = 1.0;
		_mainWindow.IsHitTestVisible = true;
		_inputHub?.SuppressUntilGamepadRelease();
		CaptureExternalForegroundWindow();
		if (_lastExternalForegroundHwnd == 0 || !Win32Interop.NativeIsWindow(_lastExternalForegroundHwnd))
		{
			QamWindow? qamWindow = _qamWindow;
			if (qamWindow != null && qamWindow.PreviousForegroundHwnd != 0 && Win32Interop.NativeIsWindow(qamWindow.PreviousForegroundHwnd))
			{
				_lastExternalForegroundHwnd = qamWindow.PreviousForegroundHwnd;
			}
		}
		_qamWindow?.HideWithoutRestoringGame(restoreController: false);
		_bridge?.MuteActiveGameControllerInput(_lastExternalForegroundHwnd);
		if (!_mainWindow.IsVisible)
		{
			_mainWindow.Show();
		}
		if (_mainWindow.WindowState == WindowState.Minimized)
		{
			_mainWindow.WindowState = WindowState.Normal;
		}
		_mainWindow.Activate();
		nint handle = new WindowInteropHelper(_mainWindow).Handle;
		Win32Interop.ForceForegroundWindow(handle, makeTopmost: false);
		Win32Interop.NativeSetWindowPos(handle, Win32Interop.NotTopmostWindowOrder, 0, 0, 0, 0, 19u);
		if (!_mainWindow.IsUnloadedForLowMem && _mainWindow.ConsoleWebView != null)
		{
			try { _mainWindow.ConsoleWebView.Focus(); } catch { }
		}
		UpdateUiActiveFlag();
	}

	private void HideMainConsoleAndRestoreGame()
	{
		MaxTool.App.BackgroundWork.Observe(HideMainConsoleAndRestoreGameAsync());
	}

	private void StartShowMainConsoleListener()
	{
		try
		{
			try
			{
				EventWaitHandleSecurity eventWaitHandleSecurity = new EventWaitHandleSecurity();
				SecurityIdentifier? user = WindowsIdentity.GetCurrent().User;
				if ((object?)user != null)
				{
					eventWaitHandleSecurity.AddAccessRule(new EventWaitHandleAccessRule(user, EventWaitHandleRights.Modify | EventWaitHandleRights.Synchronize, AccessControlType.Allow));
				}
				else
				{
					eventWaitHandleSecurity.AddAccessRule(new EventWaitHandleAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), EventWaitHandleRights.Modify | EventWaitHandleRights.Synchronize, AccessControlType.Allow));
				}
				_showMainConsoleGate = EventWaitHandleAcl.Create(initialState: false, EventResetMode.AutoReset, "MaxTool.ShowMainConsole", out var _, eventWaitHandleSecurity);
			}
			catch
			{
				_showMainConsoleGate = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, "MaxTool.ShowMainConsole");
			}
			EventWaitHandle gate = _showMainConsoleGate;
			Thread thread = new Thread((ThreadStart)delegate
			{
				try
				{
					while (true)
					{
						if (gate.WaitOne(300))
						{
							try
							{
								base.Dispatcher.BeginInvoke((Action)delegate
								{
									try
									{
										ShowOrActivateMainConsole();
									}
									catch
									{
									}
								});
							}
							catch
							{
							}
						}
					}
				}
				catch (ObjectDisposedException)
				{
				}
				catch (Exception)
				{
				}
			});
			thread.IsBackground = true;
			thread.Name = "MaxTool.ShowMainConsoleListener";
			thread.Start();
		}
		catch (Exception)
		{
		}
		try
		{
			try
			{
				EventWaitHandleSecurity exitSec = new EventWaitHandleSecurity();
				SecurityIdentifier? exitUser = WindowsIdentity.GetCurrent().User;
				if ((object?)exitUser != null)
				{
					exitSec.AddAccessRule(new EventWaitHandleAccessRule(exitUser, EventWaitHandleRights.Modify | EventWaitHandleRights.Synchronize, AccessControlType.Allow));
				}
				else
				{
					exitSec.AddAccessRule(new EventWaitHandleAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), EventWaitHandleRights.Modify | EventWaitHandleRights.Synchronize, AccessControlType.Allow));
				}
				_gracefulExitGate = EventWaitHandleAcl.Create(initialState: false, EventResetMode.AutoReset, GracefulExitEventName, out var _, exitSec);
			}
			catch
			{
				_gracefulExitGate = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, GracefulExitEventName);
			}
			EventWaitHandle exitGate = _gracefulExitGate;
			Thread exitThread = new Thread((ThreadStart)delegate
			{
				try
				{
					while (true)
					{
						if (exitGate.WaitOne(300))
						{
							try
							{
								base.Dispatcher.BeginInvoke((Action)delegate
								{
									ShutdownApplication();
								});
							}
							catch
							{
							}
							return;
						}
					}
				}
				catch (ObjectDisposedException)
				{
				}
				catch (Exception)
				{
				}
			});
			exitThread.IsBackground = true;
			exitThread.Name = "MaxTool.GracefulExitListener";
			exitThread.Start();
		}
		catch (Exception)
		{
		}
		try
		{
			try
			{
				EventWaitHandleSecurity tmSec = new EventWaitHandleSecurity();
				SecurityIdentifier? curUser = WindowsIdentity.GetCurrent().User;
				if ((object?)curUser != null)
				{
					tmSec.AddAccessRule(new EventWaitHandleAccessRule(curUser, EventWaitHandleRights.Modify | EventWaitHandleRights.Synchronize, AccessControlType.Allow));
				}
				tmSec.AddAccessRule(new EventWaitHandleAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), EventWaitHandleRights.Modify | EventWaitHandleRights.Synchronize, AccessControlType.Allow));
				_showTaskMgrGate = EventWaitHandleAcl.Create(initialState: false, EventResetMode.AutoReset, ShowTaskMgrEventName, out var _, tmSec);
			}
			catch
			{
				_showTaskMgrGate = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, ShowTaskMgrEventName);
			}
			// A signal is not an acceptance. The manual-reset event reflects a real,
			// shown main-host task window and is reset on close; simultaneous callers
			// can observe the same real window without consuming each other's reply.
			_taskMgrWindowVisible = new EventWaitHandle(false, EventResetMode.ManualReset, ShowTaskMgrEventName + ".WindowVisible");
			EventWaitHandle tmGate = _showTaskMgrGate;
			Thread tmThread = new Thread((ThreadStart)delegate
			{
				try
				{
					while (true)
					{
						if (tmGate.WaitOne(300))
						{
							// 主窗口阻塞时，外部任务管理器信号也必须能送到独立窗口。
							if (Volatile.Read(ref _overlayShutdownRequested) == 0)
								_bridge?.OpenOrFocusTaskManagerFromSignal();
						}
					}
				}
				catch (ObjectDisposedException)
				{
				}
				catch (Exception)
				{
				}
			});
			tmThread.IsBackground = true;
			tmThread.Name = "MaxTool.ShowTaskMgrListener";
			tmThread.Start();
		}
		catch (Exception)
		{
		}
	}

	internal static bool TrySignalExistingInstanceToShowTaskMgr()
	{
		try
		{
			using EventWaitHandle tmEvent = EventWaitHandle.OpenExisting(ShowTaskMgrEventName);
			using var visible = EventWaitHandleAcl.OpenExisting(ShowTaskMgrEventName + ".WindowVisible", EventWaitHandleRights.Synchronize);
			return tmEvent.Set() && visible.WaitOne(4500);
		}
		catch
		{
			return false;
		}
	}

	private static void SignalExistingInstanceToShowMainConsole()
	{
		try
		{
			using EventWaitHandle eventWaitHandle = EventWaitHandle.OpenExisting("MaxTool.ShowMainConsole");
			eventWaitHandle.Set();
			return;
		}
		catch (Exception)
		{
		}
		try
		{
			nint num = Win32Interop.NativeFindWindowW(null, "MaxTool");
			if (num != 0)
			{
				Win32Interop.NativeShowWindowAsync(num, 9);
				Win32Interop.ForceForegroundWindow(num, makeTopmost: false);
			}
		}
		catch
		{
		}
	}

	private async Task HideMainConsoleAndRestoreGameAsync(Func<bool>? isButtonHeldOverride = null, bool forceShield = false)
	{
		if (_mainWindow == null || !_mainWindow.IsVisible || _isConsoleClosingShieldActive)
		{
			return;
		}
		int version = ++_consoleCloseVersion;
		_inputHub?.SuppressUntilGamepadRelease();
		Func<bool> holdCheck = isButtonHeldOverride ?? ((Func<bool>)(() => XInputInterop.HasAnyActiveButtonOrTrigger(30) || (Win32Interop.NativeGetAsyncKeyState(27) & 0x8000) != 0));
		if (forceShield || FrontendFocusArbitrator.ShouldEngageCloseFocusShield(holdCheck(), XInputInterop.MillisecondsSinceLastButtonOrTrigger(), (Win32Interop.NativeGetAsyncKeyState(27) & 0x8000) != 0))
		{
			_isConsoleClosingShieldActive = true;
			_mainWindow.IsHitTestVisible = false;
			if (!_mainWasParkedOffscreen)
			{
				_savedMainState = _mainWindow.WindowState;
				if (_mainWindow.WindowState == WindowState.Maximized)
				{
					_mainWindow.WindowState = WindowState.Normal;
				}
				_savedMainLeft = _mainWindow.Left;
				_savedMainTop = _mainWindow.Top;
				_mainWasParkedOffscreen = true;
			}
			_mainWindow.Left = -32000.0;
			_mainWindow.Top = -32000.0;
			Win32Interop.ParkWindowOffscreenNoActivate(new WindowInteropHelper(_mainWindow).Handle);
			UpdateUiActiveFlag();
			DateTime deadline = DateTime.UtcNow.AddMilliseconds(2500.0);
			int cleanMs = 0;
			while (DateTime.UtcNow < deadline && version == _consoleCloseVersion)
			{
				if (holdCheck())
				{
					cleanMs = 0;
				}
				else
				{
					cleanMs += 10;
					if (cleanMs >= 160)
					{
						break;
					}
				}
				await Task.Delay(10);
			}
			if (version != _consoleCloseVersion)
			{
				return;
			}
		}
		_isConsoleClosingShieldActive = false;
		_mainWindow.Opacity = 1.0;
		_mainWindow.IsHitTestVisible = true;
		_mainWindow.Hide();
		RestoreMainBoundsIfParked();
		_bridge?.RestoreMutedGameControllerInput();
		if (_lastExternalForegroundHwnd != 0 && Win32Interop.NativeIsWindow(_lastExternalForegroundHwnd))
		{
			Win32Interop.RestoreWindowFocusIfValid(_lastExternalForegroundHwnd);
		}
		UpdateUiActiveFlag();
		ScheduleOverlayTopmostBurst(forceReband: true);
	}

	private static bool IsTouchKeyboardForegroundWindow(nint hwnd, uint pid)
	{
		try
		{
			if (hwnd != 0)
			{
				StringBuilder stringBuilder = new StringBuilder(128);
				int num = Win32Interop.NativeGetClassNameW(hwnd, stringBuilder, stringBuilder.Capacity);
				if (num > 0 && string.Equals(stringBuilder.ToString(0, num), "IPTip_Main_Window", StringComparison.OrdinalIgnoreCase))
				{
					return true;
				}
			}
		}
		catch
		{
		}
		if (pid != 0 && pid <= int.MaxValue)
		{
			try
			{
				using Process process = Process.GetProcessById((int)pid);
				string processName = process.ProcessName;
				if (string.Equals(processName, "TextInputHost", StringComparison.OrdinalIgnoreCase) || string.Equals(processName, "TabTip", StringComparison.OrdinalIgnoreCase))
				{
					return true;
				}
			}
			catch
			{
			}
		}
		return false;
	}

	private void CheckAutoDismissQamOnExternalFocus()
	{
		if (QamDialogGuard.IsActive || _qamWindow == null || !_qamWindow.IsInteractiveVisible)
		{
			return;
		}
		nint num = Win32Interop.NativeGetForegroundWindow();
		if (num == 0)
		{
			return;
		}
		nint handle = new WindowInteropHelper(_qamWindow).Handle;
		if (num != handle && !Win32Interop.NativeIsChild(handle, num))
		{
			Win32Interop.NativeGetWindowThreadProcessId(num, out var processIdResult);
			bool touchKeyboardVisible = HandheldToolboxService.QueryTabTipVisible() || IsTouchKeyboardForegroundWindow(num, processIdResult);
			double totalMilliseconds = (DateTime.UtcNow - _qamWindow.ShownAtUtc).TotalMilliseconds;
			bool flag = Win32Interop.IsCurrentProcessElevated();
			bool flag2 = !flag && processIdResult != 0 && processIdResult != (uint)Environment.ProcessId && Win32Interop.IsProcessElevated(processIdResult);
			if (flag2 && _lastElevatedQamHintPid != processIdResult)
			{
				_lastElevatedQamHintPid = processIdResult;
				_bridge?.NotifyToast("warn", "检测到当前游戏以管理员权限运行，建议在「手柄与设置」点击「立即提权重启」以获得完整焦点与 Insert 按键穿透");
			}
			if (FrontendFocusArbitrator.ShouldAutoDismissQamOnExternalForeground(_qamWindow.IsInteractiveVisible, totalMilliseconds, num, processIdResult, (uint)Environment.ProcessId, touchKeyboardVisible, flag2, flag, _qamWindow.ShownWithoutActivation ? _qamWindow.PreviousForegroundHwnd : 0))
			{
				_qamWindow.HideWithoutRestoringGame();
				UpdateUiActiveFlag();
				ScheduleOverlayTopmostBurst(forceReband: true);
			}
		}
	}

	private void EnforceOverlayZOrder(bool forceReband = false)
	{
		WebUiBridge? bridge = _bridge;
		nint num;
		if (bridge != null && bridge.Settings.OverlayLevel > 0)
		{
			OverlayHudWindow? overlayHudWindow = _overlayHudWindow;
			if (overlayHudWindow != null && overlayHudWindow.IsVisible)
			{
				num = new WindowInteropHelper(_overlayHudWindow).Handle;
				goto IL_0043;
			}
		}
		num = 0;
		goto IL_0043;
		IL_0043:
		nint hudHwnd = num;
		bool flag = HandheldToolboxService.ShouldCloseFromHookSnapshotFast();
		QamWindow? qamWindow = _qamWindow;
		if (qamWindow != null && qamWindow.IsInteractiveVisible && !flag)
		{
			qamWindow.EnsureTopmostAboveGame(hudHwnd, forceReband);
		}
		if (bridge != null && bridge.Settings.OverlayLevel > 0 && string.Equals(bridge.ActiveOverlayBackend, "native", StringComparison.Ordinal))
		{
			_overlayHudWindow?.EnsureTopmostZOrder(forceReband);
		}
	}

	private void ScheduleOverlayTopmostBurst(bool forceReband = false)
	{
		if (!CanDispatchOverlayUpdates)
		{
			return;
		}
		int gen = Interlocked.Increment(ref _topmostBurstGen);
		EnforceOverlayZOrder(forceReband);
		int[] array = new int[2] { 60, 180 };
		foreach (int delayMs in array)
		{
			Task.Run(async delegate
			{
				await Task.Delay(delayMs).ConfigureAwait(continueOnCapturedContext: false);
				if (!CanDispatchOverlayUpdates || Volatile.Read(ref _topmostBurstGen) != gen)
				{
					return;
				}
				try
				{
					await base.Dispatcher.InvokeAsync(delegate
					{
						if (CanDispatchOverlayUpdates && Volatile.Read(ref _topmostBurstGen) == gen)
						{
							EnforceOverlayZOrder();
						}
					});
				}
				catch
				{
				}
			});
		}
	}

	private void InstallTopmostGuardianHooks()
	{
		if (_topmostGuardTimer == null)
		{
			_topmostGuardTimer = new DispatcherTimer
			{
				Interval = TimeSpan.FromMilliseconds(500.0)
			};
		}
		_topmostGuardTimer.Tick -= OnTopmostGuardTick;
		_topmostGuardTimer.Tick += OnTopmostGuardTick;
		_topmostGuardTimer.Start();
		if (_winEventProc == null)
		{
			_winEventProc = OnSystemWinEvent;
		}
		if (_winEventHookForeground == 0)
		{
			_winEventHookForeground = Win32Interop.NativeSetWinEventHook(3u, 3u, 0, _winEventProc, 0u, 0u, 0u);
		}
		if (_winEventHookMinimizeEnd == 0)
		{
			_winEventHookMinimizeEnd = Win32Interop.NativeSetWinEventHook(23u, 23u, 0, _winEventProc, 0u, 0u, 0u);
		}
	}

	private void OnTopmostGuardTick(object? sender, EventArgs e)
	{
		MainWindow? mainWindow = _mainWindow;
		if (mainWindow != null && mainWindow.IsVisible)
		{
			nint handle = new WindowInteropHelper(mainWindow).Handle;
			if (handle != 0 && ((uint)Win32Interop.NativeGetWindowLong(handle, -20) & 8u) != 0)
			{
				Win32Interop.NativeSetWindowPos(handle, Win32Interop.NotTopmostWindowOrder, 0, 0, 0, 0, 19u);
			}
		}
		MainWindow? mainWindow2 = _mainWindow;
		QamWindow? qamWindow;
		if (mainWindow2 == null || !mainWindow2.IsVisible || _isConsoleClosingShieldActive)
		{
			qamWindow = _qamWindow;
			if (qamWindow == null || !qamWindow.IsInteractiveVisible)
			{
				InputHubService? inputHub = _inputHub;
				if (inputHub == null || !inputHub.IsUiActive)
				{
					return;
				}
			}
		}
		CheckAutoDismissQamOnExternalFocus();
		qamWindow = _qamWindow;
		if (qamWindow != null && qamWindow.IsInteractiveVisible)
		{
			EnforceOverlayZOrder();
		}
		UpdateUiActiveFlag();
	}

	private void OnSystemWinEvent(nint hWinEventHook, uint eventType, nint hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
	{
		if (base.Dispatcher.HasShutdownStarted || base.Dispatcher.HasShutdownFinished)
		{
			return;
		}
		if (eventType == 3 && hwnd != 0)
		{
			MainWindow? mainWindow = _mainWindow;
			nint num = ((mainWindow != null && mainWindow.IsVisible) ? new WindowInteropHelper(mainWindow).Handle : 0);
			if (num != 0 && hwnd == num && Win32Interop.NativeIsIconic(num))
			{
				Win32Interop.NativeShowWindowAsync(num, 9);
			}
		}
		if (eventType == 3 && hwnd != 0)
		{
			QamWindow? qamWindow = _qamWindow;
			nint num2 = ((qamWindow != null && qamWindow.IsVisible) ? new WindowInteropHelper(qamWindow).Handle : 0);
			if (num2 != 0 && hwnd == num2)
			{
				return;
			}
		}
		base.Dispatcher.BeginInvoke((Action)delegate
		{
			CheckAutoDismissQamOnExternalFocus();
			ScheduleOverlayTopmostBurst();
			UpdateUiActiveFlag();
		});
	}

	private void UpdateUiActiveFlag()
	{
		if (_inputHub == null)
		{
			return;
		}
		nint num = Win32Interop.NativeGetForegroundWindow();
		bool noForegroundOwner = num == 0;
		bool flag = _qamWindow?.IsInteractiveVisible ?? false;
		bool qamSilentSummon = flag && _qamWindow?.ShownWithoutActivation == true;
		nint hwnd = (flag ? new WindowInteropHelper(_qamWindow).Handle : 0);
		bool flag2 = flag && (_qamWindow?.IsActive == true || Win32Interop.IsWindowOrChildForeground(hwnd));
		bool qamBlockedByElevation = false;
		if (flag && !flag2 && num != 0 && !Win32Interop.IsCurrentProcessElevated())
		{
			Win32Interop.NativeGetWindowThreadProcessId(num, out var processIdResult);
			if (processIdResult != 0 && processIdResult != (uint)Environment.ProcessId && Win32Interop.IsProcessElevated(processIdResult))
			{
				qamBlockedByElevation = true;
			}
		}
		bool isConsoleVisuallyShown = IsConsoleVisuallyShown;
		if (_pollTimer != null && (isConsoleVisuallyShown || flag))
		{
			TimeSpan timeSpan = TimeSpan.FromMilliseconds(800.0);
			if (_pollTimer.Interval != timeSpan)
			{
				_pollTimer.Interval = timeSpan;
			}
		}
		nint hwnd2 = (isConsoleVisuallyShown ? new WindowInteropHelper(_mainWindow).Handle : 0);
		bool consoleForeground = isConsoleVisuallyShown && (_mainWindow?.IsActive == true || Win32Interop.IsWindowOrChildForeground(hwnd2));
		bool flag3 = HandheldToolboxService.ShouldCloseFromHookSnapshotFast();
		string? text = FrontendFocusArbitrator.ResolveActiveUiTarget(flag, flag2, isConsoleVisuallyShown, consoleForeground, noForegroundOwner, qamBlockedByElevation, flag3, qamSilentSummon);
		_inputHub.ActiveUiTarget = text;
		nint num2;
		QamWindow? qamWindow;
		if (text != null || (flag3 && (flag || isConsoleVisuallyShown)))
		{
			if (flag)
			{
				qamWindow = _qamWindow;
				if (qamWindow != null && qamWindow.PreviousForegroundHwnd != 0)
				{
					num2 = qamWindow.PreviousForegroundHwnd;
					goto IL_01d5;
				}
			}
			num2 = _lastExternalForegroundHwnd;
			goto IL_01d5;
		}
		qamWindow = _qamWindow;
		if ((qamWindow == null || !qamWindow.IsClosingShieldActive) && !_isConsoleClosingShieldActive && _lastMuteRequested)
		{
			_lastMuteRequested = false;
			_lastMutedGameHwnd = -1;
			_bridge?.RestoreMutedGameControllerInput();
		}
		return;
		IL_01d5:
		nint num3 = num2;
		if (!_lastMuteRequested || num3 != _lastMutedGameHwnd)
		{
			_lastMuteRequested = true;
			_lastMutedGameHwnd = num3;
			_bridge?.MuteActiveGameControllerInput(num3);
		}
	}

	private void ApplyOverlayHudFromSettings()
	{
		if (CanDispatchOverlayUpdates && _bridge != null && _overlayHudWindow != null)
		{
			UpdateOverlayPresentation(_bridge.LatestSystemState, settingsChanged: true, checkZOrderCover: false);
		}
	}

	private async Task StartRtssAsync(string reason)
	{
		if (_rtssLazyStarting || _bridge == null)
		{
			return;
		}
		_rtssLazyStarting = true;
		try
		{
			OverlayDebugLog($"rtss-start-request reason={reason} quns={Win32Interop.QueryUserNotificationState()} gesture=auto");
			RtssEnsureResult rtssEnsureResult = await _bridge.RtssClient.EnsureRtssRunningAsync(allowInstall: false).ConfigureAwait(continueOnCapturedContext: false);
			if ((object)rtssEnsureResult != null && rtssEnsureResult.Running)
			{
				if (rtssEnsureResult.Launched)
				{
					_rtssLaunchedByUs = true;
				}
				_exclusiveFsExitUtc = DateTime.MinValue;
				OverlayDebugLog($"rtss-start-done reason={reason} launched={rtssEnsureResult.Launched}");
			}
			else
			{
				OverlayDebugLog("rtss-start-failed reason=" + reason + " message=" + rtssEnsureResult?.Message);
			}
		}
		catch
		{
		}
		finally
		{
			_rtssLazyStarting = false;
		}
	}

	private static int HideRtssMainWindows()
	{
		return RtssWindowHider.HideVisible();
	}

	private void ReleaseLazyRtss()
	{
		_rtssLaunchedByUs = false;
		_exclusiveFsExitUtc = DateTime.MinValue;
		RtssWindowHider.DisarmShowGuard();
		try
		{
			_bridge?.RtssClient.ClearOsd();
		}
		catch
		{
		}
		try
		{
			Process[] processesByName = Process.GetProcessesByName("RTSS");
			foreach (Process process in processesByName)
			{
				try
				{
					process.Kill();
				}
				catch
				{
				}
			}
		}
		catch
		{
		}
	}

	private static void OverlayDebugLog(string message)
	{
		if (Environment.GetEnvironmentVariable("MAXTOOL_DEBUG_OVERLAY") != "1")
		{
			return;
		}
		try
		{
			string text = MaxToolPaths.ResolveAppDataRoot();
			Directory.CreateDirectory(text);
			File.AppendAllText(Path.Combine(text, "overlay-debug.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}");
		}
		catch
		{
		}
	}

	private void UpdateOverlayPresentation(SystemControlState sys, bool settingsChanged, bool checkZOrderCover)
	{
		if (!CanDispatchOverlayUpdates || _bridge == null || _overlayHudWindow == null)
		{
			return;
		}
		AppSettings settings = _bridge.Settings;
		WebUiBridge bridge = _bridge;
		OverlayHudWindow overlayHudWindow = _overlayHudWindow;
		if (settings.OverlayLevel <= 0 || bridge.IsModuleDisabled("overlay"))
		{
			bridge.ActiveOverlayBackend = "off";
			OsdTraceLog.Write("tick level=0 backend=off renderer=" + settings.OverlayRenderer);
			bridge.RtssClient.ClearOsd();
			if (_rtssLaunchedByUs)
			{
				ReleaseLazyRtss();
			}
			if (settingsChanged || overlayHudWindow.IsVisible)
			{
				overlayHudWindow.ApplySettings(0, settings.OverlayPosition, settings.OverlayOpacity);
			}
			return;
		}
		string text = RtssOsdFormatter.NormalizeRendererMode(settings.OverlayRenderer);
		bool flag = text == "auto_rtss";
		bool flag2 = false;
		if (text != "native")
		{
			long tickCount = Environment.TickCount64;
			if (settingsChanged || _lastRtssProcCheckTick == 0L || tickCount - _lastRtssProcCheckTick >= 2000)
			{
				_lastRtssProcCheckTick = tickCount;
				_cachedRtssRunning = bridge.RtssClient.IsRtssProcessRunning();
			}
			flag2 = _cachedRtssRunning;
		}
		bool flag3 = flag2 && bridge.RtssClient.IsRtssRunning(settingsChanged);
		int num = (flag ? Win32Interop.QueryUserNotificationState() : (-1));
		bool flag4 = flag && num == 3;
		QamWindow? qamWindow = _qamWindow;
		if (qamWindow != null && qamWindow.IsInteractiveVisible && _exclusiveFsBackendStable)
		{
			flag4 = true;
		}
		bridge.RtssAutoLaunchAllowed = text == "rtss";
		if (flag2)
		{
			bridge.EnsureRtssDetectionLevel();
		}
		_exclusiveFsStreak = (flag4 ? (_exclusiveFsStreak + 1) : 0);
		TryLaunchRtssForOverlay(text, flag, flag2);
		MaintainLazyRtss(flag, flag4, flag2);
		UpdateExclusiveFullscreenHysteresis(flag, flag4);
		bool isExclusiveFullscreen = flag && flag2 && _exclusiveFsBackendStable;
		string text2 = RtssOsdFormatter.ResolveEffectiveBackend(text, settings.OverlayLevel, flag2, isExclusiveFullscreen);
		OsdTraceLog.Write($"tick level={settings.OverlayLevel} backend={text2} mode={text} quns={num} rtss={flag2} fsStreak={_exclusiveFsStreak} fsStable={_exclusiveFsBackendStable}");
		bool flag5 = !string.Equals(bridge.ActiveOverlayBackend, text2, StringComparison.Ordinal);
		if (flag5)
		{
			OsdEventLog.Write($"osd backend {bridge.ActiveOverlayBackend}->{text2} mode={text} quns={num}");
		}
		string text3 = $"{text2}|{text}|{num}|{flag2}";
		if (!string.Equals(_lastOverlayDiag, text3, StringComparison.Ordinal))
		{
			_lastOverlayDiag = text3;
			OverlayDebugLog($"backend={text2} mode={text} quns={num} rtssRunning={flag2} rtssMemReady={flag3} changed={flag5}");
		}
		bridge.ActiveOverlayBackend = text2;
		bool stopProcess = _rtssLaunchedByUs && !flag;
		bridge.SetRtssOwnOsdEnabled(string.Equals(text2, "rtss", StringComparison.Ordinal), stopProcess);
		sys.RtssRunning = flag2;
		sys.ActiveOverlayBackend = text2;
		overlayHudWindow.EnglishLabels = bridge.EffectiveLanguage == "en-US";
		if (text2 == "rtss")
		{
			if (TryRenderRtssOsd(sys, settings, flag3))
			{
				return;
			}
			bridge.SetRtssOwnOsdEnabled(enabled: false, stopProcess: false);
			bridge.ActiveOverlayBackend = "native";
			sys.RtssRunning = false;
			sys.ActiveOverlayBackend = "native";
			flag5 = true;
		}
		else
		{
			bridge.RtssClient.ClearOsd();
		}
		if (settingsChanged || flag5 || !overlayHudWindow.IsVisible)
		{
			overlayHudWindow.SetCustomItemIds(settings.OverlayCustomItemIds);
			overlayHudWindow.ApplyTextColor(settings.OverlayTextColor);
			overlayHudWindow.ApplyColorScheme(settings.OverlayColorMode, settings.OverlayItemColors);
			overlayHudWindow.ApplyItemLabels(settings.OverlayItemLabels);
			overlayHudWindow.ApplyTextShadow(settings.OverlayTextShadow);
			overlayHudWindow.ApplyTextScale(settings.OverlayTextScale);
			overlayHudWindow.ApplyFontFamily(settings.OverlayFontFamily);
			overlayHudWindow.ApplySeparator(settings.OverlaySeparator);
			overlayHudWindow.ApplySettings(settings.OverlayLevel, settings.OverlayPosition, settings.OverlayOpacity);
			overlayHudWindow.ApplyBackgroundColor(settings.OverlayBgColor);
			overlayHudWindow.ApplyBackgroundOpacity(settings.OverlayBgOpacity);
		}
		overlayHudWindow.UpdateMetrics(sys, bridge.RunningGame, settings.CurrentTdpWatts);
		if (checkZOrderCover && overlayHudWindow.IsVisible)
		{
			nint handle = new WindowInteropHelper(overlayHudWindow).Handle;
			qamWindow = _qamWindow;
			nint allowedAboveHwnd = ((qamWindow != null && qamWindow.IsVisible) ? new WindowInteropHelper(_qamWindow).Handle : 0);
			if (Win32Interop.HasLightweightTopmostCover(handle, allowedAboveHwnd))
			{
				overlayHudWindow.EnsureTopmostZOrder();
			}
		}
	}

	private void TryLaunchRtssForOverlay(string mode, bool autoMode, bool rtssRunning)
	{
		if (!rtssRunning && !_rtssLazyStarting)
		{
			bool flag = (DateTime.UtcNow - _appStartedUtc).TotalSeconds < 10.0;
			if (autoMode && _exclusiveFsStreak >= 2 && !flag)
			{
				MaxTool.App.BackgroundWork.Observe(StartRtssAsync("exclusive-fullscreen"));
			}
			else if (mode == "rtss")
			{
				MaxTool.App.BackgroundWork.Observe(StartRtssAsync("global-rtss-mode"));
			}
		}
	}

	private void MaintainLazyRtss(bool autoMode, bool rawExclusiveFs, bool rtssRunning)
	{
		if (!autoMode || !_rtssLaunchedByUs || !rtssRunning)
		{
			return;
		}
		if (rawExclusiveFs)
		{
			_exclusiveFsExitUtc = DateTime.MinValue;
			return;
		}
		if (_exclusiveFsExitUtc == DateTime.MinValue)
		{
			_exclusiveFsExitUtc = DateTime.UtcNow;
		}
		if ((DateTime.UtcNow - _exclusiveFsExitUtc).TotalSeconds >= 2.0)
		{
			ReleaseLazyRtss();
		}
	}

	private void UpdateExclusiveFullscreenHysteresis(bool autoMode, bool rawExclusiveFs)
	{
		if (!autoMode)
		{
			_exclusiveFsBackendStable = false;
			_exclusiveFsHoldUntilUtc = DateTime.MinValue;
		}
		else if (rawExclusiveFs)
		{
			_exclusiveFsHoldUntilUtc = DateTime.MinValue;
			if (_exclusiveFsStreak >= 2)
			{
				_exclusiveFsBackendStable = true;
			}
		}
		else if (_exclusiveFsBackendStable)
		{
			if (_exclusiveFsHoldUntilUtc == DateTime.MinValue)
			{
				_exclusiveFsHoldUntilUtc = DateTime.UtcNow;
			}
			else if ((DateTime.UtcNow - _exclusiveFsHoldUntilUtc).TotalSeconds >= 2.0)
			{
				_exclusiveFsBackendStable = false;
			}
		}
	}

	private bool TryRenderRtssOsd(SystemControlState sys, AppSettings s, bool rtssMemoryReady)
	{
		WebUiBridge? bridge = _bridge;
		if (bridge == null || _overlayHudWindow == null) return false;
		_overlayHudWindow.HideTemporarilyForExternalRenderer();
		RtssOsdPayload rtssOsdPayload = RtssOsdFormatter.BuildPayload(s.OverlayLevel, BuildRtssMetrics(sys, s));
		bridge.SetRtssOwnOsdEnabled(enabled: true);
		if (bridge.RtssClient.UpdateOsd(rtssOsdPayload.Text, rtssOsdPayload.EmbeddedObjectBuffer))
		{
			_rtssOsdFailStreak = 0;
			return true;
		}
		_rtssOsdFailStreak++;
		if (_rtssOsdFailStreak < 8 && bridge.RtssClient.IsRtssProcessRunning())
		{
			if (_rtssOsdFailStreak == 1)
			{
				WebUiBridge.LogDiag("RTSS-OSD 共享内存未就绪，保持后端等待重试（memoryReady=" + rtssMemoryReady + "）");
			}
			return true;
		}
		WebUiBridge.LogDiag("RTSS-OSD 连续失败 " + _rtssOsdFailStreak + " 次，回退内置 HUD");
		_rtssOsdFailStreak = 0;
		return false;
	}

	private RtssOsdMetrics BuildRtssMetrics(SystemControlState sys, AppSettings s)
	{
		int targetTdpWatts = ((sys.HardwareService.ServiceRunning && sys.HardwareService.AppliedTdpWatts > 0) ? sys.HardwareService.AppliedTdpWatts : s.CurrentTdpWatts);
		_rtssScreenSeq = Math.Max(_rtssScreenSeq, sys.ScreenOutputSequence);
		return new RtssOsdMetrics((sys.ScreenOutputSequence == _rtssScreenSeq && sys.ScreenOutputExpiresMs >= Environment.TickCount64) ? sys.ScreenOutputFps : 0, sys.FrameTimeMs, sys.ApuPowerWatts, targetTdpWatts, sys.GpuUsagePercent, sys.GfxClockMhz, sys.GpuTempC, sys.CpuUsagePercent, sys.CpuClockMhz, sys.CpuTempC, sys.VramUsedMb, sys.VramTotalMb, sys.UsedRamGb, sys.HardwareService.EcReady ? sys.HardwareService.FanRpm : 0, sys.HasBattery, sys.BatteryPercent, sys.SystemDrawWatts, sys.PowerRuntimeMode, sys.BatteryDischargeWatts, sys.BatteryPowerWatts, sys.EstimatedStandbyMinutes, s.OverlayPosition, s.OverlayBgOpacity, s.OverlayTextColor, s.OverlayOpacity, sys.MemClockMhz, sys.CpuPowerEstimateWatts, sys.GpuPowerEstimateWatts, sys.TotalRamGb, s.OverlayCustomItemIds ?? string.Empty, s.OverlaySeparator, string.Equals(sys.GpuSourceActive, "egpu", StringComparison.Ordinal), sys.GpuPowerMeasuredWatts, sys.RefreshRateHz, sys.CpuBoostMode, sys.DiskTempC, sys.FpsLow1, sys.NetDownBytesPerSec, sys.NetUpBytesPerSec, s.OverlayColorMode, s.OverlayItemColors, _bridge?.EffectiveLanguage == "en-US", s.OverlayBgColor, s.OverlayItemLabels);
	}

	protected override async void OnStartup(StartupEventArgs e)
	{
		StartupGuard.TraceStartup("on-startup-enter");
		base.OnStartup(e);
		StartupGuard.Register(base.Dispatcher);
		StartupGuard.LogBootInfo();
		StartupGuard.TraceStartup("opencl-sentinel " + OpenClSentinel.ReportForStartup());
		try
		{
			await RunStartupAsync(e.Args);
		}
		catch (Exception ex)
		{
			StartupGuard.TraceStartup("on-startup-fatal " + ex.GetType().Name + ": " + ex.Message);
			StartupGuard.Handle("OnStartup", ex);
			ShutdownApplicationWithCode(1);
		}
	}

	private static bool HasFlag(string[] args, string flag)
	{
		string flag2 = flag;
		return args.Any((string a) => string.Equals(a, flag2, StringComparison.OrdinalIgnoreCase));
	}

	private static string? GetOptionValue(string[] args, string name)
	{
		string name2 = name;
		int num = Array.FindIndex(args, (string a) => string.Equals(a, name2, StringComparison.OrdinalIgnoreCase));
		if (num < 0 || num + 1 >= args.Length)
		{
			return null;
		}
		string text = args[num + 1];
		if (!text.StartsWith("--", StringComparison.Ordinal))
		{
			return text;
		}
		return null;
	}

	private static StartupOptions ParseStartupOptions(string[] cliArgs)
	{
		int result;
		int relaunchWaitPid = (int.TryParse(GetOptionValue(cliArgs, "--relaunch-wait-pid"), out result) ? result : 0);
		return new StartupOptions(HasFlag(cliArgs, "--verify-startup"), HasFlag(cliArgs, "--verify-components"), HasFlag(cliArgs, "--verify-gui"), GetOptionValue(cliArgs, "--verify-gui") ?? Path.Combine(Path.GetTempPath(), "MaxToolGuiVerify"), HasFlag(cliArgs, "--capture-docs"), GetOptionValue(cliArgs, "--capture-docs") ?? Path.Combine(Environment.CurrentDirectory, "docs", "screenshots"), HasFlag(cliArgs, "--minimized"), HasFlag(cliArgs, "--qam"), HasFlag(cliArgs, "--no-auto-elevate"), relaunchWaitPid);
	}

	private async Task RunStartupAsync(string[] startupArgs)
	{
		string[] cliArgs = ((startupArgs.Length != 0) ? startupArgs : Environment.GetCommandLineArgs().Skip(1).ToArray());
		StartupOptions options = ParseStartupOptions(cliArgs);
		bool isVerifyMode = options.IsVerifyMode;
		if (!isVerifyMode && options.RelaunchWaitPid > 0 && options.RelaunchWaitPid != Environment.ProcessId)
		{
			await WaitForPreviousInstanceExitAsync(options.RelaunchWaitPid);
		}
		bool flag = !isVerifyMode;
		if (flag)
		{
			flag = !(await TryAcquireSingleInstanceAsync(options.RelaunchWaitPid));
		}
		if (flag)
		{
			_singleInstanceMutex?.Dispose();
			_singleInstanceMutex = null;
			SignalExistingInstanceToShowMainConsole();
			Shutdown(0);
			return;
		}
		SettingsStore settingsStore = ((options.VerifyStartup || options.VerifyGui || options.CaptureDocs) ? new SettingsStore(Path.Combine(Path.GetTempPath(), $"MaxTool_Verify_{Environment.ProcessId}")) : new SettingsStore());
		AppSettings settings = settingsStore.Load();
		// The layout suite measures the home page, not the first-run modal.
		// Only its isolated per-process test store is seeded.
		if (options.VerifyGui && Environment.GetEnvironmentVariable("MAXTOOL_VERIFY_LAYOUT_ONLY") == "1")
		{
			settings.OnboardingCompleted = true;
			settingsStore.Save(settings);
		}
		if (!isVerifyMode && settings.RunAsAdministrator && !Win32Interop.IsCurrentProcessElevated() && !options.NoAutoElevate && TryRelaunchElevatedForStartup(options.StartMinimized, options.StartQam))
		{
			try
			{
				_singleInstanceMutex?.ReleaseMutex();
			}
			catch
			{
			}
			_singleInstanceMutex?.Dispose();
			_singleInstanceMutex = null;
			Shutdown(0);
			return;
		}
		if (!isVerifyMode)
		{
			StartShowMainConsoleListener();
		}
		ComponentManager componentManager = new ComponentManager();
		if (options.VerifyComponents)
		{
			await RunComponentVerifyAsync(componentManager);
			Shutdown(0);
			return;
		}
		InjectionEngine injectionEngine = new InjectionEngine(componentManager);
		GameLibraryService libraryService = new GameLibraryService(injectionEngine);
		RunningGameTracker runningTracker = new RunningGameTracker(Win32Interop.GetForegroundProcessSnapshot, libraryService, injectionEngine);
		BackgroundAutoInjector backgroundAutoInjector = new BackgroundAutoInjector(injectionEngine);
		_inputHub = new InputHubService(settings);
		_bridge = new WebUiBridge(settingsStore, componentManager, injectionEngine, libraryService, runningTracker, backgroundAutoInjector, _inputHub, base.Dispatcher);
		_bridge.TaskMgrWindowVisibility = visible =>
			{
				try { if (visible) _taskMgrWindowVisible?.Set(); else _taskMgrWindowVisible?.Reset(); }
				catch (ObjectDisposedException) { }
			};
		if (!isVerifyMode && StartupGuard.EnsureWebView2Runtime())
		{
			MaxTool.App.BackgroundWork.Observe(_bridge.PreloadUiEnvironmentAsync());
		}
		else if (!isVerifyMode)
		{
			ShutdownApplicationWithCode(2);
			return;
		}
		await _bridge.InitializeAsync();
		StartupGuard.TraceStartup("before-new-mainwindow");
		_mainWindow = new MainWindow(_bridge);
		base.MainWindow = _mainWindow;
		StartupGuard.TraceStartup("after-new-mainwindow");
		_qamWindow = new QamWindow(_bridge);
		StartupGuard.TraceStartup("after-new-qamwindow");
		_overlayHudWindow = new OverlayHudWindow();
		_noticeService = new NoticeService(() => _bridge.Settings);
		StartupGuard.TraceStartup("after-new-hud-and-notice");
		_hiddenHotkeyHost = new HwndSource(new HwndSourceParameters("MaxToolHotkeyHost")
		{
			Width = 0,
			Height = 0,
			WindowStyle = 0
		});
		StartupGuard.TraceStartup("after-hotkey-host");
		HandheldToolboxService.AttachInputPaneWatcher(_hiddenHotkeyHost.Handle);
		_inputHub.AttachHotkeyWindow(_hiddenHotkeyHost.Handle);
		StartupGuard.TraceStartup("after-hotkey-attach");
		if (!isVerifyMode)
		{
			AttachSystemNotifications();
		}
		if (options.VerifyStartup)
		{
			_bridge.SuppressHardwareCleanupOnDispose = true;
			await RunStartupSelfVerifyAsync(_mainWindow, _bridge, _inputHub);
			Shutdown(0);
			return;
		}
		StartupGuard.TraceStartup("before-tray-icon");
		SetupTrayIcon();
		StartupGuard.TraceStartup("after-tray-icon");
		WireNavigationEvents();
		StartupGuard.TraceStartup("after-wire-navigation");
		if (options.VerifyGui)
		{
			_bridge.SuppressHardwareCleanupOnDispose = true;
			ShutdownApplicationWithCode(await RunGuiSelfVerifyAsync(options.VerifyGuiOutDir, _mainWindow, _qamWindow, _overlayHudWindow, _bridge));
			return;
		}
		if (options.CaptureDocs)
		{
			_bridge.SuppressHardwareCleanupOnDispose = true;
			ShutdownApplicationWithCode(await RunCaptureDocsAsync(options.CaptureDocsOutDir, _mainWindow, _qamWindow, _bridge));
			return;
		}
		StartupGuard.TraceStartup("after-apply-hud-settings-deferred");
		InstallTopmostGuardianHooks();
		StartupGuard.TraceStartup("after-topmost-hooks");
		_inputHub.StartPolling();
		StartupGuard.TraceStartup("after-inputhub-startpolling");
		RestoreBackgroundGovernance();
		StartPollTimer();
		StartupViewPolicy.Decision initialView = StartupViewPolicy.Resolve(settings.StartupPresentation, options.StartQam, options.StartMinimized, settings.StartMinimizedToTray, settings.LaunchConsoleFullscreen);
		StartStartupWatchdog(options.StartMinimized && !initialView.LivingRoom, initialView.Qam, settings.StartMinimizedToTray && !initialView.LivingRoom);
		if (initialView.LivingRoom)
		{
			_bridge.SetLivingRoomMode(active: true);
		}
		else if (initialView.LegacyFullscreen)
		{
			_mainWindow.SetFullscreenMode(fullscreen: true);
		}
		StartupGuard.TraceStartup("startup-show-branch minimized=" + options.StartMinimized + " tray=" + settings.StartMinimizedToTray + " qam=" + options.StartQam + " fullscreen=" + settings.LaunchConsoleFullscreen);
		if (initialView.Qam)
		{
			StartupGuard.TraceStartup("before-qam-overlay-show");
			await _qamWindow.ShowOverlayAsync();
			StartupGuard.TraceStartup("after-qam-overlay-show");
		}
		else if (initialView.ShowConsole)
		{
			try
			{
				StartupGuard.TraceStartup("before-mainwindow-show");
				_mainWindow.Show();
				_mainWindow.Activate();
				StartupGuard.TraceStartup("after-mainwindow-show");
			}
			catch (Exception ex)
			{
				StartupGuard.TraceStartup("mainwindow-show-failed " + ex.GetType().Name + ": " + ex.Message);
				throw;
			}
		}
		else
		{
			StartupGuard.TraceStartup("skip-show-start-in-tray");
		}
		if (initialView.EvaluateSteam)
		{
			_bridge.TrySteamStartupPresentation();
		}
		UpdateUiActiveFlag();
		MaxTool.App.BackgroundWork.Observe(base.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(ApplyOverlayHudFromSettings)).Task);
		WebUiBridge bridge = _bridge;
		if (bridge != null)
		{
			StartDeferredRuntime(bridge);
		}
	}

	private void AttachSystemNotifications()
	{
		if (_hiddenHotkeyHost == null)
		{
			return;
		}
		_hiddenHotkeyHost.AddHook(PowerBroadcastWndProc);
		_hiddenHotkeyHost.AddHook(DeviceChangeWndProc);
		try
		{
			_suspendResumeNotifyHandle = Win32Interop.NativeRegisterSuspendResumeNotification(_hiddenHotkeyHost.Handle, 0u);
		}
		catch
		{
		}
		try
		{
			Guid powerSettingId = Win32Interop.ConsoleDisplayStateGuid;
			_displayPowerNotifyHandle = Win32Interop.NativeRegisterPowerSettingNotification(_hiddenHotkeyHost.Handle, ref powerSettingId, 0u);
		}
		catch
		{
		}
		try
		{
			SystemEvents.SessionSwitch += OnSystemSessionSwitch;
			_sessionSwitchSubscribed = true;
		}
		catch
		{
		}
	}

	private async Task<bool> TryAcquireSingleInstanceAsync(int relaunchWaitPid)
	{
		int attempts = ((relaunchWaitPid <= 0) ? 1 : 25);
		for (int attempt = 0; attempt < attempts; attempt++)
		{
			bool createdNew = false;
			try
			{
				_singleInstanceMutex = new Mutex(initiallyOwned: true, "MaxTool.SingleInstance.Mutex", out createdNew);
			}
			catch (UnauthorizedAccessException)
			{
				_singleInstanceMutex = null;
				createdNew = false;
			}
			if (createdNew)
			{
				return true;
			}
			_singleInstanceMutex?.Dispose();
			_singleInstanceMutex = null;
			if (relaunchWaitPid > 0)
			{
				await Task.Delay(120);
			}
		}
		return false;
	}

	private void RestoreBackgroundGovernance()
	{
		try
		{
			WebUiBridge? bridge = _bridge;
			GovernanceLevel level = (string.Equals(bridge?.Settings.BackgroundGovernanceLevel, "balanced", StringComparison.OrdinalIgnoreCase) ? GovernanceLevel.Balanced : GovernanceLevel.Narrow);
			bool enabled = bridge?.Settings.BackgroundGovernanceEnabled ?? false;
			BackgroundGovernanceCoordinator.Instance.SetEnabled(enabled, level);
			if (bridge != null)
			{
				AppSettings settings = bridge.Settings;
				bool flag = string.Equals(settings.BackgroundGovernanceMode, "competitive", StringComparison.OrdinalIgnoreCase);
				BackgroundGovernanceCoordinator.Instance.UpdateOptions((!flag) ? GovernanceMode.Smart : GovernanceMode.Competitive, settings.BackgroundGovernanceCpuPriority, settings.BackgroundGovernanceEcoQos, settings.BackgroundGovernanceTimerSuppression, settings.BackgroundGovernanceIoPriority, settings.BackgroundGovernanceMemoryPriority);
			}
		}
		catch
		{
		}
	}

	private void StartPollTimer()
	{
		_pollTimer = new DispatcherTimer
		{
			Interval = TimeSpan.FromMilliseconds(800.0)
		};
		_pollTimer.Tick += OnPollTick;
		_pollTimer.Start();
	}

	private void OnPollTick(object? sender, EventArgs e)
	{
		if (!CanDispatchOverlayUpdates || Interlocked.CompareExchange(ref _pollInFlight, 1, 0) != 0)
		{
			return;
		}
		WebUiBridge? bridge = _bridge;
		if (bridge == null)
		{
			Interlocked.Exchange(ref _pollInFlight, 0);
			return;
		}
		_pollCounter++;
		bool runAutoInject = _pollCounter % 19 == 0;
		bool uiVisible = IsConsoleVisuallyShown || (_qamWindow?.IsInteractiveVisible ?? false);
		bool osdVisible = bridge.Settings.OverlayLevel > 0;
		bool flag = string.Equals(bridge.Settings.FanMode, "curve", StringComparison.OrdinalIgnoreCase);
		TimeSpan timeSpan = ((uiVisible || osdVisible || flag) ? TimeSpan.FromMilliseconds(800.0) : TimeSpan.FromMilliseconds(2400.0));
		if (_pollTimer != null && _pollTimer.Interval != timeSpan)
		{
			_pollTimer.Interval = timeSpan;
		}
		Task.Run(delegate
		{
			try
			{
				bridge.PollRunningAndAutoInjectTick(runAutoInject, uiVisible, osdVisible);
				CheckGpuSourceForDriverReconcile(bridge);
				if (CanDispatchOverlayUpdates)
				{
					base.Dispatcher.BeginInvoke((Action)delegate
					{
						if (!CanDispatchOverlayUpdates || _bridge == null)
						{
							return;
						}
						if (_overlayHudWindow != null)
						{
							UpdateOverlayPresentation(_bridge.LatestSystemState, settingsChanged: false, (_pollCounter & 1) == 0);
						}
						if (!IsConsoleVisuallyShown)
						{
							QamWindow? qamWindow = _qamWindow;
							if (qamWindow == null || !qamWindow.IsInteractiveVisible)
							{
								goto IL_0088;
							}
						}
						_bridge.BroadcastLatestTelemetry();
						goto IL_0088;
						IL_0088:
						UpdateUiActiveFlag();
					});
				}
			}
			catch
			{
			}
			finally
			{
				Interlocked.Exchange(ref _pollInFlight, 0);
			}
		});
	}

	private void CheckGpuSourceForDriverReconcile(WebUiBridge bridge)
	{
		string? text = bridge.LatestSystemState?.GpuSourceActive;
		if (!string.IsNullOrEmpty(text) && !string.Equals(text, _lastGpuSourceForDriver, StringComparison.Ordinal))
		{
			_lastGpuSourceForDriver = text;
			if (string.Equals(text, "egpu", StringComparison.OrdinalIgnoreCase))
			{
				TryScheduleNvidiaDriverReconcile("gpu-source-egpu", 0, 60000);
			}
		}
	}

	private void StartStartupWatchdog(bool startMinimized, bool startQam, bool startInTray)
	{
		Task.Run(async delegate
		{
			try
			{
				await Task.Delay(25000).ConfigureAwait(continueOnCapturedContext: false);
				if (!StartupGuard.MainWindowLoaded)
				{
					Process currentProcess = Process.GetCurrentProcess();
					StartupGuard.TraceStartup("startup-watchdog-unreached minimized=" + startMinimized + " tray=" + startInTray + " qam=" + startQam + " threads=" + currentProcess.Threads.Count + " memMB=" + currentProcess.WorkingSet64 / 1048576 + " handles=" + currentProcess.HandleCount);
				}
			}
			catch
			{
			}
		});
	}

	private void StartDeferredRuntime(WebUiBridge bridge)
	{
		WebUiBridge bridge2 = bridge;
		Task.Run(delegate
		{
			try
			{
				if (Win32Interop.IsCurrentProcessElevated())
				{
					PawnIoHardwareDaemon.StartEmbedded();
				}
				bridge2.InitializeCpuPowerTuneAfterHardwareReady();
			}
			catch (Exception ex4)
			{
				StartupGuard.TraceStartup("deferred-hardware: " + ex4.Message);
			}
		});
		Task.Run(async delegate
		{
			await Task.Delay(1200).ConfigureAwait(continueOnCapturedContext: false);
			bridge2.StartRuntimeAfterUiReady();
			try
			{
				bridge2.StartPowerAfterHostReady();
			}
			catch (Exception ex3)
			{
				StartupGuard.TraceStartup("deferred-power: " + ex3.Message);
			}
		});
		Task.Run(async delegate
		{
			await Task.Delay(2800).ConfigureAwait(continueOnCapturedContext: false);
			QamWindow? qam = _qamWindow;
			if (qam != null)
			{
				MaxTool.App.BackgroundWork.Observe(base.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
				{
					MaxTool.App.BackgroundWork.Observe(qam.PrewarmOffscreenAsync());
				}).Task);
			}
		});
		Task.Run(async delegate
		{
			await Task.Delay(3000).ConfigureAwait(continueOnCapturedContext: false);
			try
			{
				WebUiBridge.ApplyWindowsStartup(bridge2.Settings.LaunchAtWindowsStartup, bridge2.Settings.RunAsAdministrator);
			}
			catch (Exception ex)
			{
				StartupGuard.TraceStartup("deferred-startup-task: " + ex.Message);
			}
			try
			{
				bridge2.CaptureDockTimeline("startup");
				await bridge2.ReconcileAutoDriverPreferenceAsync("startup", () => _bridge == bridge2 &&
					Volatile.Read(ref _overlayShutdownRequested) == 0 && bridge2.PendingEgpuDeviceNotice == 0).ConfigureAwait(false);
				bridge2.CaptureDockTimeline("startup-service-check");
				await bridge2.TryReapplyEgpuAfterReconnectAsync("startup").ConfigureAwait(continueOnCapturedContext: false);
			}
			catch (Exception ex2)
			{
				StartupGuard.TraceStartup("deferred-gpu: " + ex2.Message);
			}
		});
	}

	private static async Task WaitForPreviousInstanceExitAsync(int pid)
	{
		DateTime deadline = DateTime.UtcNow.AddSeconds(4.5);
		while (DateTime.UtcNow < deadline)
		{
			try
			{
				using Process process = Process.GetProcessById(pid);
				if (process.HasExited)
				{
					break;
				}
			}
			catch
			{
				break;
			}
			await Task.Delay(80);
		}
	}

	private static bool TryRelaunchElevatedForStartup(bool startMinimized, bool startQam)
	{
		try
		{
			string? processPath = Environment.ProcessPath;
			if (string.IsNullOrWhiteSpace(processPath))
			{
				return false;
			}
			List<string> list = new List<string>
			{
				"--relaunch-wait-pid",
				Environment.ProcessId.ToString(),
				"--no-auto-elevate"
			};
			if (startMinimized)
			{
				list.Add("--minimized");
			}
			if (startQam)
			{
				list.Add("--qam");
			}
			Process.Start(new ProcessStartInfo
			{
				FileName = processPath,
				Arguments = string.Join(' ', list),
				WorkingDirectory = (Path.GetDirectoryName(processPath) ?? Environment.CurrentDirectory),
				UseShellExecute = true,
				Verb = "runas"
			});
			return true;
		}
		catch
		{
			return false;
		}
	}

	private async Task RunStartupSelfVerifyAsync(MainWindow mainWindow, WebUiBridge bridge, InputHubService inputHub)
	{
		mainWindow.ShowActivated = false;
		mainWindow.Left = -32000.0;
		mainWindow.Top = -32000.0;
		mainWindow.Show();
		await mainWindow.EnsureInitializedOffscreenForVerifyAsync();
		await Task.Delay(300);
		bool webViewInitialized = mainWindow.WebViewInitialized;
		int count = bridge.CachedGames.Count;
		int connectedControllerCount = inputHub.ConnectedControllerCount;
		string activeOptiScalerSlot = bridge.Settings.ActiveOptiScalerSlot;
		HwndSource? hiddenHotkeyHost = _hiddenHotkeyHost;
		Console.WriteLine(JsonSerializer.Serialize(new
		{
			webView2Initialized = webViewInitialized,
			scannedGameCount = count,
			connectedControllers = connectedControllerCount,
			activeOptiScalerSlot = activeOptiScalerSlot,
			hotkeyHostAttached = (hiddenHotkeyHost == null || hiddenHotkeyHost.Handle != 0)
		}, new JsonSerializerOptions
		{
			WriteIndented = true
		}));
		mainWindow.AllowRealClose();
		mainWindow.Close();
	}

	private static async Task RunComponentVerifyAsync(ComponentManager componentManager)
	{
		await componentManager.RefreshCatalogAsync();
		List<object> installed = new List<object>();
		ComponentSlot[] array = new ComponentSlot[3]
		{
			ComponentSlot.OptiScalerStable,
			ComponentSlot.OptiPatcher,
			ComponentSlot.Fakenvapi
		};
		ComponentSlot[] array2 = array;
		foreach (ComponentSlot slot in array2)
		{
			ComponentInfo componentInfo = await componentManager.InstallOrUpdateAsync(slot);
			installed.Add(new
			{
				slot = componentInfo.Slot.ToString(),
				version = componentInfo.InstalledVersion,
				directory = componentInfo.InstalledDirectory,
				asset = componentInfo.LatestAsset?.Name
			});
		}
		Console.WriteLine(JsonSerializer.Serialize(new { installed }, new JsonSerializerOptions
		{
			WriteIndented = true
		}));
	}

	}
