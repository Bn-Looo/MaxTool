using System;
using System.Reflection;
using System.Windows.Forms;
using MaxTool.App.Bridge;
using MaxTool.App.Native;
using Microsoft.Win32;

namespace MaxTool.App;

public static class Program
{
	private const string FlagStartupCheck = "--startup-check";

	private const string FlagFusionLogic = "--verify-fusion-logic";

	private const string FlagHardwareService = "--hw-service";

	private const string FlagHardwareConsole = "--hw-daemon";

	private const string FlagSelfTest = "--selftest";

	private const string FlagInstallService = "--install-hw-service";

	private const string FlagUninstallService = "--uninstall-hw-service";

	private const string FlagPauseGpd = "--pause-gpd-service";

	private const string FlagResumeGpd = "--resume-gpd-service";

	internal static void RunTaskMgrWakeLoop(Func<bool> stopping, Func<bool> waitForSignal, Action onSignal)
	{
		while (!stopping())
		{
			if (!waitForSignal()) continue;
			if (stopping()) break;
			onSignal();
		}
	}

	[STAThread]
	public static int Main(string[] args)
	{
		// Establish PerMonitorV2 before WPF, WebView2 or WinForms creates any window.
		Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
		MaxTool.TaskMgr.Core.Services.TaskMgrEngine.ReplacementEnableAllowed = () =>
			new MaxTool.Core.Config.SettingsStore().TryLoadStrict(out var cfg, out _) && cfg != null
			&& !(cfg.DisabledModules?.Exists(id => string.Equals(id, "taskmgr", StringComparison.OrdinalIgnoreCase)) ?? false);
		if (args.Length == 2 && args[0] == "--commit-pagefile-plan")
		{
			return WindowsPagingStore.RunCommit(args[1]);
		}
		if (args.Length >= 2 && string.Equals(args[0], "--set-replace-taskmgr", StringComparison.OrdinalIgnoreCase))
		{
			bool enable = string.Equals(args[1], "on", StringComparison.OrdinalIgnoreCase) || args[1] == "1" || string.Equals(args[1], "true", StringComparison.OrdinalIgnoreCase);
			string exePath = Environment.ProcessPath ?? Application.ExecutablePath;
			var regRes = MaxTool.TaskMgr.Core.Services.TaskMgrEngine.WriteReplaceSystemTaskMgrRegistry(enable, exePath, "--taskmgr");
			return regRes.Ok ? 0 : 1;
		}
		if (HasFlag(args, "--taskmgr"))
		{
			// 若主程序已在运行，跨权限直接唤起/置前主程序内置那 1 个任务管理窗口，彻底杜绝快捷键无限多开
			if (App.TrySignalExistingInstanceToShowTaskMgr())
			{
				return 0;
			}
			// If dispatch was refused or timed out, retain a recovery UI only for this
			// install's actual interception. A disabled, unowned module is not reopened.
			var store = new MaxTool.Core.Config.SettingsStore();
			if (store.TryLoadStrict(out var ownCfg, out _) && ownCfg?.DisabledModules?.Exists(
				id => string.Equals(id, "taskmgr", StringComparison.OrdinalIgnoreCase)) == true
				&& MaxTool.TaskMgr.Core.Services.TaskMgrEngine.TryGetReplaceSystemTaskMgrState(out bool ownedRecovery, out _) && !ownedRecovery)
				return 1;
			const string standaloneMutexName = "MaxTool.TaskMgr.Standalone.Mutex";
			const string standaloneWakeName = "MaxTool.TaskMgr.Standalone.Wake";
			using var standaloneMutex = new System.Threading.Mutex(initiallyOwned: true, standaloneMutexName, out bool createdStandalone);
			if (!createdStandalone)
			{
				// The first instance may still be initializing its UI. Do not report a
				// successful signal until the named event is actually opened and signaled.
				for (int retry = 0; retry < 30; retry++)
				{
					try
					{
						using var wake = System.Threading.EventWaitHandle.OpenExisting(standaloneWakeName);
						return wake.Set() ? 0 : 1;
					}
					catch (System.Threading.WaitHandleCannotBeOpenedException) { System.Threading.Thread.Sleep(100); }
					catch { return 1; }
				}
				return 1;
			}
			using var wakeGate = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, standaloneWakeName);

			ApplicationConfiguration.Initialize();
			MaxTool.App.TaskMgr.TaskMgrHostAppearance LoadAppearance()
			{
				try
				{
					var cfg = new MaxTool.Core.Config.SettingsStore().Load();
					string theme = MaxTool.Core.Models.UiThemeCatalog.Normalize(cfg.UiTheme);
					string style = string.IsNullOrWhiteSpace(cfg.UiStyle) ? "default" : cfg.UiStyle.Trim().ToLowerInvariant();
					int fontScale = Math.Clamp(cfg.UiFontScalePercent <= 0 ? 100 : cfg.UiFontScalePercent, 50, 200);
					int cardOpacity = Math.Clamp(cfg.UiCardOpacityPercent, 0, 100);
					return new MaxTool.App.TaskMgr.TaskMgrHostAppearance(theme, style, MaxTool.Core.Models.UiThemeCatalog.IsLight(theme), cfg.UiLanguage ?? "zh-CN", fontScale, cardOpacity);
				}
				catch
				{
					return new MaxTool.App.TaskMgr.TaskMgrHostAppearance("aurora", "default", false, "zh-CN", 100, 72);
				}
			}
			using var engine = new MaxTool.TaskMgr.Core.Services.TaskMgrEngine(new MaxTool.App.TaskMgr.MaxToolTaskMgrBridge());
			using var form = new MaxTool.App.TaskMgr.TaskMgrWindowForm(engine, ownsEngine: false, hostAppearanceProvider: LoadAppearance);
			_ = form.Handle; // Create on UI thread before BeginInvoke can be queued.
			try
			{
				var gateRef = wakeGate;
				var wakeThread = new System.Threading.Thread(() =>
				{
					try
					{
						RunTaskMgrWakeLoop(() => form.IsDisposed, () => gateRef.WaitOne(300), () =>
						{
							try
							{
								form.BeginInvoke(new Action(() =>
								{
									if (form.IsDisposed) return;
									if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
									form.Show();
									form.BringToFront();
									form.Activate();
								}));
							}
							catch { }
						});
					}
					catch
					{
					}
				})
				{ IsBackground = true, Name = "MaxTool.TaskMgr.WakeListener" };
				wakeThread.Start();
			}
			catch
			{
			}
			try
			{
				Application.Run(form);
			}
			finally
			{
				try { wakeGate.Set(); } catch { }
			}
			return 0;
		}
		if (HasFlag(args, "--startup-check"))
		{
			return CheckStartup();
		}
		if (HasFlag(args, "--verify-fusion-logic"))
		{
			return EmbeddedSelfTest.RunFusionLogicTests();
		}
		StartupGuard.TraceStartup("main-enter args=" + string.Join(" ", args));
		if (TryRunConsoleMode(args, out var exitCode))
		{
			return exitCode;
		}
		return StartDesktopApp();
	}

	private static bool TryRunConsoleMode(string[] args, out int exitCode)
	{
		exitCode = 0;
		if (HasFlag(args, "--hw-service"))
		{
			PawnIoHardwareDaemon.RunService();
			return true;
		}
		if (HasFlag(args, "--hw-daemon"))
		{
			exitCode = PawnIoHardwareDaemon.RunConsole();
			return true;
		}
		int num = Array.FindIndex(args, (string a) => string.Equals(a, "--selftest", StringComparison.OrdinalIgnoreCase));
		if (num >= 0)
		{
			exitCode = EmbeddedSelfTest.Run(args, num);
			return true;
		}
		if (HasFlag(args, "--install-hw-service"))
		{
			exitCode = PawnIoHardwareDaemon.InstallAndStartService();
			return true;
		}
		if (HasFlag(args, "--uninstall-hw-service"))
		{
			exitCode = PawnIoHardwareDaemon.UninstallService();
			return true;
		}
		if (HasFlag(args, "--pause-gpd-service"))
		{
			exitCode = PawnIoHardwareDaemon.SetGpdServicePaused(paused: true);
			return true;
		}
		if (HasFlag(args, "--resume-gpd-service"))
		{
			exitCode = PawnIoHardwareDaemon.SetGpdServicePaused(paused: false);
			return true;
		}
		return false;
	}

	private static int StartDesktopApp()
	{
		try
		{
			App app = new App();
			app.InitializeComponent();
			return app.Run();
		}
		catch (Exception ex)
		{
			TraceGuiFailure(ex);
			ShowGuiFailure(ex);
			return -1;
		}
	}

	private static void TraceGuiFailure(Exception ex)
	{
		try
		{
			StartupGuard.TraceStartup("main-fatal " + ex.GetType().FullName + ": " + ex.Message + " | " + ex.StackTrace);
		}
		catch
		{
		}
	}

	private static void ShowGuiFailure(Exception ex)
	{
		try
		{
			MessageBox.Show("MaxTool 启动时遇到异常，未能打开主界面：\n\n" + ex.GetType().Name + ": " + ex.Message + "\n\n详细启动足迹已写入 %TEMP%\\MaxTool-boot.log，可将此文件发给开发者排查。", "MaxTool 启动失败", MessageBoxButtons.OK, MessageBoxIcon.Hand);
		}
		catch
		{
		}
	}

	private static int CheckStartup()
	{
		try
		{
			Console.WriteLine("elevated=" + Win32Interop.IsCurrentProcessElevated());
			Console.WriteLine("exe=" + Environment.ProcessPath);
			MethodInfo? method = typeof(WebUiBridge).GetMethod("ApplyWindowsStartup", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[2]
			{
				typeof(bool),
				typeof(bool)
			}, null);
			Console.WriteLine("applyMethod=" + (((object?)method == null) ? "missing" : "found"));
			using RegistryKey? registryKey = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run", writable: false);
			Console.WriteLine("regkey=" + ((registryKey == null) ? "missing" : "read-ok"));
			Console.WriteLine("write=not-tested");
			return ((object?)method == null || registryKey == null) ? 1 : 0;
		}
		catch (Exception ex)
		{
			Console.Error.WriteLine("startup-check failed: " + ex.GetType().Name + " | " + ex.Message);
			return 1;
		}
	}

	private static bool HasFlag(string[] args, string flag)
	{
		for (int i = 0; i < args.Length; i++)
		{
			if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		return false;
	}
}
