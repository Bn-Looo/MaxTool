using System;
using System.Globalization;
using Microsoft.Win32;

namespace MaxTool.App.Native;

internal static class WindowsOptimizeUserAppearanceBatch5
{
	private const string Explorer = "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer";

	private const string ExplorerPolicy = "Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer";

	private const string ModernExplorerPolicy = "Software\\Policies\\Microsoft\\Windows\\Explorer";

	private const string SearchPolicy = "Software\\Policies\\Microsoft\\Windows\\Windows Search";

	private const string PolicySystem = "Software\\Policies\\Microsoft\\Windows\\System";

	private const string Version = "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion";

	internal static WindowsOptimizeUserAppearance.Rule[] Rows()
	{
		return new WindowsOptimizeUserAppearance.Rule[3]
		{
			new WindowsOptimizeUserAppearance.Rule("login.legacy-startup-delay", "登录后启动应用的延迟偏好", "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Serialize", "StartupDelayInMSec", 0, TrackApps: false, Suggestions: false, 22621, new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice("10000", "保存 10000 毫秒"),
				new WindowsOptimizeCatalog.Choice("0", "保存 0 毫秒")
			}, new(string, string)[3]
			{
				("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "NoRun"),
				("Software\\Policies\\Microsoft\\Windows\\System", "RunLogonScriptSync"),
				("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "StartupDelayInMSec")
			}, Batch2: false, StartRollout: false, null, null, Batch5: true, ExistingForBatch5: false, null, CreateKeyIfMissing: true),
			new WindowsOptimizeUserAppearance.Rule("explorer.classic-file-search-scope", "经典文件搜索的搜索范围偏好", "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Search\\Preferences", "WholeFileSystem", 0, TrackApps: false, Suggestions: false, 22621, Guards: new(string, string)[3]
			{
				("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "NoFind"),
				("Software\\Policies\\Microsoft\\Windows\\Explorer", "NoFolderOptions"),
				("Software\\Policies\\Microsoft\\Windows\\Windows Search", "PreventIndexingCertainPaths")
			}, Options: new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice("1", "选用整个文件系统范围（保存旧偏好）"),
				new WindowsOptimizeCatalog.Choice("0", "不选整个文件系统范围（保存旧偏好）")
			}, Batch2: false, StartRollout: false, SecondKey: null, B03Note: null, Batch5: true, ExistingForBatch5: false, ExtraFields: null, CreateKeyIfMissing: true),
			new WindowsOptimizeUserAppearance.Rule("desktop.legacy-visual-effects-mode", "Windows 视觉效果模式旧版偏好", "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\VisualEffects", "VisualFXSetting", 0, TrackApps: false, Suggestions: false, 22621, new WindowsOptimizeCatalog.Choice[4]
			{
				new WindowsOptimizeCatalog.Choice("0", "自动（保存档 0）"),
				new WindowsOptimizeCatalog.Choice("1", "外观优先（保存档 1）"),
				new WindowsOptimizeCatalog.Choice("2", "性能优先（保存档 2）"),
				new WindowsOptimizeCatalog.Choice("3", "自定义（保存档 3）")
			}, new(string, string)[2]
			{
				("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "VisualFXSetting"),
				("Software\\Policies\\Microsoft\\Windows\\Explorer", "VisualFXSetting")
			}, Batch2: false, StartRollout: false, null, null, Batch5: true)
		};
	}

	internal static bool ExtraOriginal(WindowsOptimizeUserAppearance.Rule rule, string raw)
	{
		string id = rule.Id;
		if (!(id == "login.legacy-startup-delay"))
		{
			if (id == "desktop.legacy-visual-effects-mode")
			{
				if (!(raw == "2") && !(raw == "3"))
				{
					return false;
				}
				return true;
			}
			return false;
		}
		if (uint.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var result) && WindowsOptimizeCatalog.Number(result) == raw)
		{
			return result <= 60000;
		}
		return false;
	}

	internal static bool Supports(int build, bool client)
	{
		bool flag = client;
		if (flag)
		{
			bool flag2;
			switch (build)
			{
			case 22621:
			case 22631:
			case 26100:
			case 26200:
			case 26300:
			case 28000:
				flag2 = true;
				break;
			default:
				flag2 = false;
				break;
			}
			flag = flag2;
		}
		return flag;
	}

	internal static bool WindowsClient()
	{
		using RegistryKey registryKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
		using RegistryKey? registryKey2 = registryKey.OpenSubKey("SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion", writable: false);
		return Supports(Environment.OSVersion.Version.Build, registryKey2?.GetValue("InstallationType", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string text && text.Equals("Client", StringComparison.Ordinal));
	}
}
