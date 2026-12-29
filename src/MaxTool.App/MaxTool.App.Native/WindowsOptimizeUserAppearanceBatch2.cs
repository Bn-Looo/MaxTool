using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Win32;

namespace MaxTool.App.Native;

internal static class WindowsOptimizeUserAppearanceBatch2
{
	private const string Start = "Software\\Microsoft\\Windows\\CurrentVersion\\Start";

	private const string Explorer = "Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer";

	private const string PolicyExplorer = "Software\\Policies\\Microsoft\\Windows\\Explorer";

	private const string StartPolicy = "Software\\Microsoft\\PolicyManager\\current\\device\\Start";

	private const string PolicyCloud = "Software\\Policies\\Microsoft\\Windows\\CloudContent";

	private const string PolicyPersonalize = "Software\\Policies\\Microsoft\\Windows\\Personalization";

	private const string Accessibility = "Software\\Microsoft\\Accessibility";

	private const string AccessibilityPolicy = "Software\\Policies\\Microsoft\\Windows\\Accessibility";

	private const string TimePolicy = "Software\\Policies\\Microsoft\\W32Time\\TimeProviders";

	private const string Version = "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion";

	private static readonly (string Path, string Field)[] LayoutGuards = new(string, string)[5]
	{
		("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "NoChangeStartMenu"),
		("Software\\Policies\\Microsoft\\Windows\\Explorer", "StartLayoutFile"),
		("Software\\Policies\\Microsoft\\Windows\\Explorer", "LockedStartLayout"),
		("Software\\Microsoft\\PolicyManager\\current\\device\\Start", "ConfigureStartPins"),
		("Software\\Microsoft\\PolicyManager\\current\\device\\Start", "ForceStartSize")
	};

	internal static IEnumerable<WindowsOptimizeUserAppearance.Rule> Rows(string advanced, string delivery, string desktop)
	{
		WindowsOptimizeUserAppearance.Rule[] array = new WindowsOptimizeUserAppearance.Rule[10];
		WindowsOptimizeCatalog.Choice[] options = new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("0", "类别布局"),
			new WindowsOptimizeCatalog.Choice("1", "网格布局"),
			new WindowsOptimizeCatalog.Choice("2", "列表布局")
		};
		(string, string)[] layoutGuards = LayoutGuards;
		int num = 0;
		(string, string)[] array2 = new(string, string)[2 + layoutGuards.Length];
		ReadOnlySpan<(string, string)> readOnlySpan = new ReadOnlySpan<(string, string)>(layoutGuards);
		readOnlySpan.CopyTo(new Span<(string, string)>(array2).Slice(num, readOnlySpan.Length));
		num += readOnlySpan.Length;
		array2[num] = ("Software\\Microsoft\\PolicyManager\\current\\device\\Start", "HideAppList");
		num++;
		array2[num] = ("Software\\Microsoft\\PolicyManager\\current\\device\\Start", "HideCategoryView");
		num++;
		array[0] = new WindowsOptimizeUserAppearance.Rule("start.menu-all-apps-layout", "开始菜单应用列表布局", "Software\\Microsoft\\Windows\\CurrentVersion\\Start", "AllAppsViewMode", 0, TrackApps: false, Suggestions: false, 26100, options, array2, Batch2: true, StartRollout: true);
		array[1] = new WindowsOptimizeUserAppearance.Rule("start.menu-size-compat", "开始菜单大小", "Software\\Microsoft\\Windows\\CurrentVersion\\Start", "StartMenuSize", 0, TrackApps: false, Suggestions: false, 26100, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("0", "自动"),
			new WindowsOptimizeCatalog.Choice("1", "小"),
			new WindowsOptimizeCatalog.Choice("2", "大")
		}, LayoutGuards, Batch2: true, StartRollout: true);
		array2 = LayoutGuards;
		num = 0;
		layoutGuards = new(string, string)[1 + array2.Length];
		readOnlySpan = new ReadOnlySpan<(string, string)>(array2);
		readOnlySpan.CopyTo(new Span<(string, string)>(layoutGuards).Slice(num, readOnlySpan.Length));
		num += readOnlySpan.Length;
		layoutGuards[num] = ("Software\\Microsoft\\PolicyManager\\current\\device\\Start", "HidePinnedSection");
		num++;
		array[2] = new WindowsOptimizeUserAppearance.Rule("start.pinned-section", "在开始菜单显示固定区", "Software\\Microsoft\\Windows\\CurrentVersion\\Start", "ShowPinnedSection", 0, TrackApps: false, Suggestions: false, 26100, null, layoutGuards, Batch2: true, StartRollout: true);
		layoutGuards = LayoutGuards;
		num = 0;
		array2 = new(string, string)[2 + layoutGuards.Length];
		readOnlySpan = new ReadOnlySpan<(string, string)>(layoutGuards);
		readOnlySpan.CopyTo(new Span<(string, string)>(array2).Slice(num, readOnlySpan.Length));
		num += readOnlySpan.Length;
		array2[num] = ("Software\\Microsoft\\PolicyManager\\current\\device\\Start", "HideRecommendedSection");
		num++;
		array2[num] = ("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "NoRecentDocsHistory");
		num++;
		array[3] = new WindowsOptimizeUserAppearance.Rule("start.recent-section", "在开始菜单显示近期内容区", "Software\\Microsoft\\Windows\\CurrentVersion\\Start", "ShowRecentSection", 0, TrackApps: false, Suggestions: false, 26100, null, array2, Batch2: true, StartRollout: true);
		array2 = LayoutGuards;
		num = 0;
		layoutGuards = new(string, string)[2 + array2.Length];
		readOnlySpan = new ReadOnlySpan<(string, string)>(array2);
		readOnlySpan.CopyTo(new Span<(string, string)>(layoutGuards).Slice(num, readOnlySpan.Length));
		num += readOnlySpan.Length;
		layoutGuards[num] = ("Software\\Microsoft\\PolicyManager\\current\\device\\Start", "HideAppList");
		num++;
		layoutGuards[num] = ("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "NoStartMenuMorePrograms");
		num++;
		array[4] = new WindowsOptimizeUserAppearance.Rule("start.all-apps-section", "在开始菜单显示全部应用区", "Software\\Microsoft\\Windows\\CurrentVersion\\Start", "ShowAllAppsSection", 0, TrackApps: false, Suggestions: false, 26100, null, layoutGuards, Batch2: true, StartRollout: true);
		WindowsOptimizeCatalog.Choice[] options2 = new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("0", "显示账户信息"),
			new WindowsOptimizeCatalog.Choice("1", "隐藏账户信息")
		};
		layoutGuards = LayoutGuards;
		num = 0;
		array2 = new(string, string)[2 + layoutGuards.Length];
		readOnlySpan = new ReadOnlySpan<(string, string)>(layoutGuards);
		readOnlySpan.CopyTo(new Span<(string, string)>(array2).Slice(num, readOnlySpan.Length));
		num += readOnlySpan.Length;
		array2[num] = ("Software\\Microsoft\\PolicyManager\\current\\device\\Start", "HideUserInformation");
		num++;
		array2[num] = ("Software\\Microsoft\\PolicyManager\\current\\device\\Start", "HideUserTile");
		num++;
		array[5] = new WindowsOptimizeUserAppearance.Rule("start.user-info", "在开始菜单显示账户信息", "Software\\Microsoft\\Windows\\CurrentVersion\\Start", "HideUserInformation", 0, TrackApps: false, Suggestions: false, 26100, options2, array2, Batch2: true, StartRollout: true);
		array[6] = new WindowsOptimizeUserAppearance.Rule("start.suggested-content", "开始菜单建议内容旧版偏好", delivery, "SubscribedContent-338388Enabled", 0, TrackApps: false, Suggestions: false, 22621, null, new(string, string)[3]
		{
			("Software\\Policies\\Microsoft\\Windows\\CloudContent", "DisableWindowsConsumerFeatures"),
			("Software\\Policies\\Microsoft\\Windows\\CloudContent", "DisableThirdPartySuggestions"),
			("Software\\Microsoft\\PolicyManager\\current\\device\\Start", "HideRecommendedSection")
		}, Batch2: true);
		array[7] = new WindowsOptimizeUserAppearance.Rule("taskbar.acrylic-opacity", "任务栏背景不透明度旧版偏好", advanced, "TaskbarAcrylicOpacity", 0, TrackApps: false, Suggestions: false, 22621, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("unset", "交由 Windows 决定（移除显式值）"),
			new WindowsOptimizeCatalog.Choice("0", "低档（保存 0）"),
			new WindowsOptimizeCatalog.Choice("255", "高档（保存 255）")
		}, new(string, string)[3]
		{
			("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "NoSetTaskbar"),
			("Software\\Policies\\Microsoft\\Windows\\Explorer", "NoSetTaskbar"),
			("Software\\Policies\\Microsoft\\Windows\\Personalization", "EnableTransparency")
		}, Batch2: true);
		array[8] = new WindowsOptimizeUserAppearance.Rule("explorer.maximized-default", "兼容窗口默认最大化", "Software\\Microsoft\\Accessibility", "MaximizeWindowsByDefault", 0, TrackApps: false, Suggestions: false, 22621, null, new(string, string)[1] { ("Software\\Policies\\Microsoft\\Windows\\Accessibility", "MaximizeWindowsByDefault") }, Batch2: true);
		array[9] = new WindowsOptimizeUserAppearance.Rule("alerts.dst-adjustment-tip", "夏令时变更提示旧版偏好", desktop, "DstNotification", 0, TrackApps: false, Suggestions: false, 22621, null, new(string, string)[1] { ("Software\\Policies\\Microsoft\\W32Time\\TimeProviders", "DstNotification") }, Batch2: true);
		return array;
	}

	internal static bool ExtraOriginal(WindowsOptimizeUserAppearance.Rule rule, string raw)
	{
		switch (rule.Id)
		{
		case "start.menu-all-apps-layout":
		case "start.menu-size-compat":
			return raw == "2";
		case "taskbar.acrylic-opacity":
		{
			if (uint.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var result) && result <= 255)
			{
				return WindowsOptimizeCatalog.Number(result) == raw;
			}
			return false;
		}
		default:
			return false;
		}
	}

	internal static bool Supports(WindowsOptimizeUserAppearance.Rule rule, int build, int revision, bool client)
	{
		bool flag = !client;
		if (!flag)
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
			flag = !flag2;
		}
		if (flag)
		{
			return false;
		}
		if (!rule.StartRollout)
		{
			return true;
		}
		if (build != 26100 && build != 26200)
		{
			return build >= 26300;
		}
		return revision >= 9278;
	}

	internal static bool CompatibleNow(WindowsOptimizeUserAppearance.Rule rule)
	{
		using RegistryKey registryKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
		using RegistryKey? registryKey2 = registryKey.OpenSubKey("SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion", writable: false);
		string? a = registryKey2?.GetValue("InstallationType", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
		int revision = ((registryKey2?.GetValue("UBR", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is int num) ? num : (-1));
		return Supports(rule, Environment.OSVersion.Version.Build, revision, string.Equals(a, "Client", StringComparison.Ordinal));
	}
}
