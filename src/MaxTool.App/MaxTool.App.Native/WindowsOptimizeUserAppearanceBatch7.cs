using System;
using Microsoft.Win32;

namespace MaxTool.App.Native;

internal static class WindowsOptimizeUserAppearanceBatch7
{
	private const string Notifications = "Software\\Microsoft\\Windows\\CurrentVersion\\Notifications\\Settings";

	private const string ConsentLocation = "Software\\Microsoft\\Windows\\CurrentVersion\\CapabilityAccessManager\\ConsentStore\\location";

	private const string Search = "Software\\Microsoft\\Windows\\CurrentVersion\\Search";

	private const string Advanced = "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced";

	private const string Explorer = "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer";

	internal static WindowsOptimizeUserAppearance.Rule[] Rows()
	{
		return new WindowsOptimizeUserAppearance.Rule[9]
		{
			new WindowsOptimizeUserAppearance.Rule("notifications.critical-toast-above-lock", "在锁屏界面显示提醒和 VoIP 来电", "Software\\Microsoft\\Windows\\CurrentVersion\\Notifications\\Settings", "NOC_GLOBAL_SETTING_ALLOW_CRITICAL_TOASTS_ABOVE_LOCK", 0, TrackApps: false, Suggestions: false, 22621),
			new WindowsOptimizeUserAppearance.Rule("notifications.capability-access", "功能访问通知", "Software\\Microsoft\\Windows\\CurrentVersion\\Notifications\\Settings\\Windows.SystemToast.CapabilityAccess", "Enabled", 0, TrackApps: false, Suggestions: false, 22621),
			new WindowsOptimizeUserAppearance.Rule("notifications.app-location-request", "应用请求位置时发出通知", "Software\\Microsoft\\Windows\\CurrentVersion\\CapabilityAccessManager\\ConsentStore\\location", "ShowGlobalPrompts", 0, TrackApps: false, Suggestions: false, 22621),
			new WindowsOptimizeUserAppearance.Rule("taskbar.search-box", "任务栏搜索显示方式", "Software\\Microsoft\\Windows\\CurrentVersion\\Search", "SearchboxTaskbarMode", 0, TrackApps: false, Suggestions: false, 22621, new WindowsOptimizeCatalog.Choice[3]
			{
				new WindowsOptimizeCatalog.Choice("0", "隐藏"),
				new WindowsOptimizeCatalog.Choice("1", "仅显示搜索图标"),
				new WindowsOptimizeCatalog.Choice("2", "显示搜索框")
			}),
			new WindowsOptimizeUserAppearance.Rule("taskbar.copilot-companion", "Copilot Companion 按钮", "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "TaskbarCompanion", 0, TrackApps: false, Suggestions: false, 22621),
			new WindowsOptimizeUserAppearance.Rule("taskbar.recall-pin", "Recall 固定按钮", "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "RecallPin", 0, TrackApps: false, Suggestions: false, 22621),
			new WindowsOptimizeUserAppearance.Rule("taskbar.position", "任务栏位置", "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "TaskbarLocation", 0, TrackApps: false, Suggestions: false, 22621, new WindowsOptimizeCatalog.Choice[4]
			{
				new WindowsOptimizeCatalog.Choice("3", "底部"),
				new WindowsOptimizeCatalog.Choice("1", "顶部"),
				new WindowsOptimizeCatalog.Choice("0", "靠左"),
				new WindowsOptimizeCatalog.Choice("2", "靠右")
			}),
			new WindowsOptimizeUserAppearance.Rule("taskbar.size", "任务栏大小", "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "TaskbarSize", 0, TrackApps: false, Suggestions: false, 22621, new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice("0", "默认"),
				new WindowsOptimizeCatalog.Choice("1", "小")
			}),
			new WindowsOptimizeUserAppearance.Rule("taskbar.tray-show-all", "始终显示所有系统托盘图标", "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer", "EnableAutoTray", 0, TrackApps: false, Suggestions: false, 22621, new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice("0", "启用（始终显示全部图标）"),
				new WindowsOptimizeCatalog.Choice("1", "禁用（自动收进溢出菜单）")
			})
		};
	}

	internal static bool ExtraOriginal(WindowsOptimizeUserAppearance.Rule rule, string value)
	{
		switch (rule.Id)
		{
		case "taskbar.search-box":
			switch (value)
			{
			case "0":
			case "1":
			case "2":
				return true;
			default:
				return false;
			}
		case "taskbar.position":
			switch (value)
			{
			case "0":
			case "1":
			case "2":
			case "3":
				return true;
			default:
				return false;
			}
		case "taskbar.size":
			if (!(value == "0") && !(value == "1"))
			{
				return false;
			}
			return true;
		case "taskbar.tray-show-all":
			if (!(value == "0") && !(value == "1"))
			{
				return false;
			}
			return true;
		default:
			return false;
		}
	}

	internal static bool WindowsClient()
	{
		using RegistryKey registryKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
		using RegistryKey? registryKey2 = registryKey.OpenSubKey("SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion", writable: false);
		return registryKey2?.GetValue("InstallationType", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string text && text.Equals("Client", StringComparison.Ordinal);
	}
}
