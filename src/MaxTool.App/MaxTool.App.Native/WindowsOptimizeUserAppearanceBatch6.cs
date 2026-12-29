using System;
using Microsoft.Win32;

namespace MaxTool.App.Native;

internal static class WindowsOptimizeUserAppearanceBatch6
{
	private const string Delivery = "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager";

	private const string AccountNotifications = "Software\\Microsoft\\Windows\\CurrentVersion\\SystemSettings\\AccountNotifications";

	private const string Narrator = "Software\\Microsoft\\Narrator\\NoRoam";

	internal static WindowsOptimizeUserAppearance.Rule[] Rows()
	{
		return new WindowsOptimizeUserAppearance.Rule[8]
		{
			new WindowsOptimizeUserAppearance.Rule("privacy.content-delivery-allowed", "内容交付", "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "ContentDeliveryAllowed", 0, TrackApps: false, Suggestions: false, 22621),
			new WindowsOptimizeUserAppearance.Rule("privacy.subscribed-content", "订阅内容", "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "SubscribedContentEnabled", 0, TrackApps: false, Suggestions: false, 22621),
			new WindowsOptimizeUserAppearance.Rule("privacy.feature-management", "功能管理", "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "FeatureManagementEnabled", 0, TrackApps: false, Suggestions: false, 22621),
			new WindowsOptimizeUserAppearance.Rule("privacy.oem-preinstalled-apps", "OEM 预装应用", "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "OemPreInstalledAppsEnabled", 0, TrackApps: false, Suggestions: false, 22621),
			new WindowsOptimizeUserAppearance.Rule("privacy.preinstalled-apps", "预装建议应用", "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "PreInstalledAppsEnabled", 0, TrackApps: false, Suggestions: false, 22621),
			new WindowsOptimizeUserAppearance.Rule("privacy.silent-installed-apps", "静默应用安装", "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "SilentInstalledAppsEnabled", 0, TrackApps: false, Suggestions: false, 22621),
			new WindowsOptimizeUserAppearance.Rule("privacy.account-notifications", "设置应用通知", "Software\\Microsoft\\Windows\\CurrentVersion\\SystemSettings\\AccountNotifications", "EnableAccountNotifications", 0, TrackApps: false, Suggestions: false, 22621),
			new WindowsOptimizeUserAppearance.Rule("privacy.narrator-scripting", "讲述人脚本支持", "Software\\Microsoft\\Narrator\\NoRoam", "ScriptingEnabled", 0, TrackApps: false, Suggestions: false, 22621)
		};
	}

	internal static bool WindowsClient()
	{
		using RegistryKey registryKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
		using RegistryKey? registryKey2 = registryKey.OpenSubKey("SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion", writable: false);
		return registryKey2?.GetValue("InstallationType", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string text && text.Equals("Client", StringComparison.Ordinal);
	}
}
