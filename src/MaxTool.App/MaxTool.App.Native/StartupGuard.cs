using System;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using MaxTool.Core.Config;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace MaxTool.App.Native;

internal static class StartupGuard
{
	public const string WebView2DownloadUrl = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";

	private const string WebView2ClientGuid = "{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";

	private static int _handling;
	private static readonly object CrashGate = new();
	private static readonly System.Collections.Generic.Dictionary<string, (DateTime At, string Path, int Suppressed)> RecentCrashes = new();

	private static int _runtimeBrokenDialogShown;

	private static string _lastCrashLog = string.Empty;

	private static int _mainWindowLoaded;

	private static readonly string BootProbePath = ResolveBootProbePath();

	public static bool MainWindowLoaded => Volatile.Read(ref _mainWindowLoaded) == 1;

	public static string LastCrashLog => _lastCrashLog;

	public static void Register(Dispatcher dispatcher)
	{
		AppDomain.CurrentDomain.UnhandledException += delegate(object _, UnhandledExceptionEventArgs e)
		{
			Handle("AppDomain", e.ExceptionObject as Exception);
		};
		dispatcher.UnhandledException += delegate(object _, DispatcherUnhandledExceptionEventArgs e)
		{
			Exception exception = e.Exception;
			if (exception is COMException && exception.HResult == -2144980991)
			{
				TraceStartup("dwm-composition-transient-0x80263001");
				e.Handled = true;
			}
			else if (e.Exception is Win32Exception { NativeErrorCode: 1816 })
			{
				TraceStartup("wpf-quota-transient-1816");
				e.Handled = true;
			}
			else
			{
				Handle("Dispatcher", e.Exception);
				e.Handled = true;
			}
		};
		TaskScheduler.UnobservedTaskException += delegate(object? _, UnobservedTaskExceptionEventArgs e)
		{
			WriteCrashLog("Task", e.Exception);
			e.SetObserved();
		};
	}

	public static void LogBootInfo()
	{
		string text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " pid=" + Environment.ProcessId;
		string bootProbePath = BootProbePath;
		AppendBootProbe(bootProbePath, text + " stage=begin");
		string text2;
		try
		{
			text2 = MaxToolPaths.ResolveLogsDirectory();
		}
		catch (Exception ex)
		{
			AppendBootProbe(bootProbePath, text + " stage=resolve-logs-dir-failed " + Describe(ex));
			return;
		}
		AppendBootProbe(bootProbePath, text + " stage=logs-dir dir=" + text2);
		try
		{
			Directory.CreateDirectory(text2);
		}
		catch (Exception ex2)
		{
			AppendBootProbe(bootProbePath, text + " stage=create-logs-dir-failed " + Describe(ex2));
			return;
		}
		string text3 = Path.Combine(text2, "startup-info.log");
		try
		{
			if (File.Exists(text3) && new FileInfo(text3).Length > 524288)
			{
				File.Delete(text3);
			}
		}
		catch
		{
		}
		string text4 = text + " ver=" + AppVersion() + " os=" + Environment.OSVersion.VersionString + " x64=" + Environment.Is64BitProcess + " elevated=" + IsElevated() + " webview2=" + WebView2VersionOrError() + Environment.NewLine;
		try
		{
			File.AppendAllText(text3, text4);
			AppendBootProbe(bootProbePath, text + " stage=logged ok");
		}
		catch (Exception ex3)
		{
			AppendBootProbe(bootProbePath, text + " stage=append-failed " + Describe(ex3));
			AppendBootProbe(bootProbePath, "bootenv " + text4.TrimEnd());
		}
	}

	public static void TraceStartup(string what)
	{
		AppendBootProbe(BootProbePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " pid=" + Environment.ProcessId + " trace=" + what);
	}

	public static void MarkMainWindowLoaded()
	{
		Interlocked.Exchange(ref _mainWindowLoaded, 1);
	}

	private static string Describe(Exception ex)
	{
		return ex.GetType().Name + ": " + ex.Message;
	}

	private static string ResolveBootProbePath()
	{
		try
		{
			string text = Path.Combine(AppContext.BaseDirectory, "MaxTool-boot.log");
			File.AppendAllText(text, string.Empty);
			return text;
		}
		catch
		{
		}
		return Path.Combine(Path.GetTempPath(), "MaxTool-boot.log");
	}

	private static void AppendBootProbe(string path, string line)
	{
		try
		{
			File.AppendAllText(path, line + Environment.NewLine);
		}
		catch
		{
		}
	}

	public static bool EnsureWebView2Runtime()
	{
		string? text = null;
		try
		{
			text = CoreWebView2Environment.GetAvailableBrowserVersionString();
		}
		catch (Exception)
		{
		}
		if (!string.IsNullOrWhiteSpace(text))
		{
			string? text2 = ResolveWebView2RuntimeRoot();
			if (text2 != null && !HasWebView2BrowserExecutable(text2, text))
			{
				ShowRuntimeBrokenDialog(text, text2);
				WriteCrashLog("WebView2Broken", new InvalidOperationException("WebView2 运行时目录不完整：" + Path.Combine(text2, text) + " 下没有 msedgewebview2.exe"));
				return false;
			}
			return true;
		}
		string text3 = SafeLogsDir();
		try
		{
			MessageBox.Show("缺少 Microsoft Edge WebView2 运行时，MaxTool 的界面无法加载。\n\n这个组件是程序显示界面必需的，请先安装再打开 MaxTool：\nhttps://go.microsoft.com/fwlink/p/?LinkId=2124703\n\n装完直接重新打开 MaxTool 即可，不需要重装 MaxTool 本身。\n\n如果是从旧版本升级后出现的，也可以先把上一版装回来，再装本版。\n\n日志目录：" + text3, "MaxTool 缺少 WebView2 运行时", MessageBoxButton.OK, MessageBoxImage.Hand);
		}
		catch
		{
		}
		WriteCrashLog("WebView2Missing", new InvalidOperationException("CoreWebView2Environment.GetAvailableBrowserVersionString() 未返回版本号，判定为未安装 WebView2 运行时。"));
		return false;
	}

	private static string? ResolveWebView2RuntimeRoot()
	{
		(RegistryHive, RegistryView)[] array = new(RegistryHive, RegistryView)[4]
		{
			(RegistryHive.LocalMachine, RegistryView.Registry32),
			(RegistryHive.LocalMachine, RegistryView.Registry64),
			(RegistryHive.CurrentUser, RegistryView.Registry32),
			(RegistryHive.CurrentUser, RegistryView.Registry64)
		};
		for (int i = 0; i < array.Length; i++)
		{
			var (hKey, view) = array[i];
			try
			{
				using RegistryKey registryKey = RegistryKey.OpenBaseKey(hKey, view);
				using RegistryKey? registryKey2 = registryKey.OpenSubKey("SOFTWARE\\Microsoft\\EdgeUpdate\\Clients\\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}");
				if (registryKey2?.GetValue("location") is string text && !string.IsNullOrWhiteSpace(text) && Directory.Exists(text))
				{
					return text;
				}
			}
			catch
			{
			}
		}
		try
		{
			string[] array2 = new string[4]
			{
				Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "EdgeWebView", "Application"),
				Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft", "EdgeWebView", "Application"),
				"C:\\Program Files (x86)\\Microsoft\\EdgeWebView\\Application",
				"C:\\Program Files\\Microsoft\\EdgeWebView\\Application"
			};
			foreach (string text2 in array2)
			{
				if (!string.IsNullOrWhiteSpace(text2) && Directory.Exists(text2))
				{
					return text2;
				}
			}
			return null;
		}
		catch
		{
			return null;
		}
	}

	private static bool HasWebView2BrowserExecutable(string root, string version)
	{
		if (File.Exists(Path.Combine(root, version, "msedgewebview2.exe")))
		{
			return true;
		}
		try
		{
			foreach (string item in Directory.EnumerateDirectories(root))
			{
				if (File.Exists(Path.Combine(item, "msedgewebview2.exe")))
				{
					return true;
				}
			}
		}
		catch
		{
		}
		return false;
	}

	private static void ShowRuntimeBrokenDialog(string version, string root)
	{
		string text = Path.Combine(root, version);
		bool flag = false;
		try
		{
			flag = Directory.Exists(text);
		}
		catch
		{
		}
		string messageBoxText = "检测到 WebView2 运行时不可用：注册表里的版本号是 " + version + (flag ? ("，但这个目录里找不到 msedgewebview2.exe（" + text + "）。") : ("，但对应目录不存在（" + text + "）。")) + "\n\nMaxTool 的界面靠它显示，修好才能打开。任选一种：\n1. 设置 → 应用 → 已安装的应用 → Microsoft Edge WebView2 Runtime → 修改 → 修复\n2. 直接重装运行时：https://go.microsoft.com/fwlink/p/?LinkId=2124703\n\n装完重新打开 MaxTool 即可，不需要重装 MaxTool 本身。\n\n日志目录：" + SafeLogsDir();
		try
		{
			MessageBox.Show(messageBoxText, "MaxTool 的 WebView2 运行时损坏", MessageBoxButton.OK, MessageBoxImage.Hand);
		}
		catch
		{
		}
	}

	public static bool IsWebView2FileMissing(Exception? ex)
	{
		for (Exception? ex2 = ex; ex2 != null; ex2 = ex2.InnerException)
		{
			if (ex2.HResult == -2147024894)
			{
				return true;
			}
			if (!string.IsNullOrEmpty(ex2.Message) && ex2.Message.Contains("0x80070002", StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		return false;
	}

	public static void ReportWebView2RuntimeBroken(Exception? ex)
	{
		string text;
		try
		{
			text = CoreWebView2Environment.GetAvailableBrowserVersionString() ?? "未知";
		}
		catch
		{
			text = "未知";
		}
		string text2 = ResolveWebView2RuntimeRoot() ?? "(未找到安装目录)";
		if (Interlocked.Exchange(ref _runtimeBrokenDialogShown, 1) == 0)
		{
			ShowRuntimeBrokenDialog(text, text2);
		}
		WriteCrashLog("WebView2Broken", (ex == null) ? new InvalidOperationException("WebView2 运行时文件缺失（0x80070002）：版本 " + text + "，根目录 " + text2) : new InvalidOperationException("WebView2 运行时文件缺失（0x80070002）：版本 " + text + "，根目录 " + text2, ex));
	}

	public static void Handle(string kind, Exception? ex)
	{
		string logPath = WriteCrashLog(kind, ex, out bool duplicate);
		if (duplicate) return;
		if (Interlocked.Exchange(ref _handling, 1) == 1)
		{
			return;
		}
		try
		{
			ShowFatal(kind, ex, logPath);
		}
		finally
		{
			Volatile.Write(ref _handling, 0);
		}
	}

	private static void ShowFatal(string kind, Exception? ex, string logPath)
	{
		string text = "MaxTool 遇到了一个未处理的错误，已经记到日志里。\n\n类型：" + kind + "\n信息：" + (ex?.Message ?? "(无消息)") + "\n\n日志：" + (string.IsNullOrEmpty(logPath) ? SafeLogsDir() : logPath) + "\n\n建议重启 MaxTool。如果反复出现，把这个日志文件发给开发者即可定位。";
		Application current = Application.Current;
		if (current?.Dispatcher == null || current.Dispatcher.CheckAccess())
		{
			Show();
			return;
		}
		try
		{
			current.Dispatcher.Invoke(Show);
		}
		catch
		{
		}
		void Show()
		{
			try
			{
				MessageBox.Show(text, "MaxTool 运行出错", MessageBoxButton.OK, MessageBoxImage.Hand);
			}
			catch
			{
			}
		}
	}

	private static string WriteCrashLog(string kind, Exception? ex) => WriteCrashLog(kind, ex, out _);

	private static string WriteCrashLog(string kind, Exception? ex, out bool duplicate)
	{
		duplicate = false;
		string fingerprint = kind + "|" + ex?.GetType().FullName + "|" + ex?.Message + "|" + ex?.StackTrace;
		lock (CrashGate)
		{
			DateTime now = DateTime.UtcNow;
			if (RecentCrashes.TryGetValue(fingerprint, out var previous) && (now - previous.At).TotalSeconds < 60)
			{
				int count = previous.Suppressed == int.MaxValue ? int.MaxValue : previous.Suppressed + 1;
				RecentCrashes[fingerprint] = (previous.At, previous.Path, count);
				if (count > 0 && (count & (count - 1)) == 0)
				{
					try { File.AppendAllText(previous.Path, $"repeated : {count} same exceptions{Environment.NewLine}", Encoding.UTF8); } catch { }
				}
				duplicate = true;
				return previous.Path;
			}
			string path = WriteCrashLogCore(kind, ex, previous.Suppressed);
			if (!string.IsNullOrEmpty(path))
			{
				if (RecentCrashes.Count >= 128 && !RecentCrashes.ContainsKey(fingerprint))
					RecentCrashes.Remove(System.Linq.Enumerable.First(RecentCrashes.Keys));
				RecentCrashes[fingerprint] = (now, path, 0);
			}
			return path;
		}
	}

	private static string WriteCrashLogCore(string kind, Exception? ex, int suppressed)
	{
		try
		{
			string text = MaxToolPaths.ResolveLogsDirectory();
			Directory.CreateDirectory(text);
			string text2 = Path.Combine(text, "crash-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + "-" + Environment.ProcessId + ".log");
			StringBuilder stringBuilder = new StringBuilder();
			stringBuilder.AppendLine("=== MaxTool crash ===");
			if (suppressed > 0) stringBuilder.AppendLine("repeated : " + suppressed + " same exceptions since previous record");
			stringBuilder.AppendLine("time     : " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"));
			stringBuilder.AppendLine("kind     : " + kind);
			stringBuilder.AppendLine("version  : " + AppVersion());
			stringBuilder.AppendLine("pid      : " + Environment.ProcessId);
			stringBuilder.AppendLine("os       : " + Environment.OSVersion.VersionString);
			stringBuilder.AppendLine("x64      : " + Environment.Is64BitProcess);
			stringBuilder.AppendLine("elevated : " + IsElevated());
			stringBuilder.AppendLine("webview2 : " + WebView2VersionOrError());
			stringBuilder.AppendLine("basedir  : " + AppContext.BaseDirectory);
			stringBuilder.AppendLine();
			stringBuilder.AppendLine(ex?.ToString() ?? "(no exception object)");
			if (ex?.InnerException != null)
			{
				stringBuilder.AppendLine();
				stringBuilder.AppendLine("--- inner ---");
				stringBuilder.AppendLine(ex.InnerException.ToString());
			}
			File.WriteAllText(text2, stringBuilder.ToString(), Encoding.UTF8);
			_lastCrashLog = text2;
			return text2;
		}
		catch
		{
			return string.Empty;
		}
	}

	private static string SafeLogsDir()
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

	private static string WebView2VersionOrError()
	{
		try
		{
			return CoreWebView2Environment.GetAvailableBrowserVersionString() ?? "not-installed";
		}
		catch (Exception ex)
		{
			return "probe-error:" + ex.GetType().Name;
		}
	}

	private static string AppVersion()
	{
		try
		{
			Assembly assembly = typeof(StartupGuard).Assembly;
			object[] customAttributes = assembly.GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), inherit: false);
			return ((customAttributes != null && customAttributes.Length != 0) ? ((AssemblyInformationalVersionAttribute)customAttributes[0]).InformationalVersion : null) ?? assembly.GetName().Version?.ToString() ?? "unknown";
		}
		catch
		{
			return "unknown";
		}
	}

	private static bool IsElevated()
	{
		try
		{
			return Win32Interop.IsCurrentProcessElevated();
		}
		catch
		{
			return false;
		}
	}
}
