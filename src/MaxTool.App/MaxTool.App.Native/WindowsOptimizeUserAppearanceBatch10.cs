namespace MaxTool.App.Native;

internal static class WindowsOptimizeUserAppearanceBatch10
{
	private const string Advanced = "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced";

	private const string Dwm = "Software\\Microsoft\\Windows\\DWM";

	private const string Delivery = "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager";

	private const string Copilot = "Software\\Microsoft\\Windows\\Shell\\Copilot";

	internal static WindowsOptimizeUserAppearance.Rule[] Rows()
	{
		return new WindowsOptimizeUserAppearance.Rule[8]
		{
			new WindowsOptimizeUserAppearance.Rule("desktop.dwm-composition", "桌面窗口管理器视觉效果", "Software\\Microsoft\\Windows\\DWM", "CompositionPolicy", 0, TrackApps: false, Suggestions: false, 22621, new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice("unset", "已启用（Windows 默认）"),
				new WindowsOptimizeCatalog.Choice("0", "已禁用")
			}),
			new WindowsOptimizeUserAppearance.Rule("taskbar.copilot-button", "Copilot 预览按钮", "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "ShowCopilotButton", 0, TrackApps: false, Suggestions: false, 22621, new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice("unset", "已启用（Windows 默认）"),
				new WindowsOptimizeCatalog.Choice("0", "已禁用")
			}),
			new WindowsOptimizeUserAppearance.Rule("taskbar.copilot-pwa-pin", "Copilot PWA 固定", "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "CopilotPWAPin", 0, TrackApps: false, Suggestions: false, 22621, new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice("unset", "已启用（Windows 默认）"),
				new WindowsOptimizeCatalog.Choice("0", "已禁用")
			}),
			new WindowsOptimizeUserAppearance.Rule("taskbar.small-icons", "任务栏使用小图标", "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "TaskbarSmallIcons", 0, TrackApps: false, Suggestions: false, 22621),
			new WindowsOptimizeUserAppearance.Rule("privacy.preinstalled-apps-history", "预装应用历史跟踪", "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "PreInstalledAppsEverEnabled", 0, TrackApps: false, Suggestions: false, 22621, new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice("unset", "已启用（Windows 默认）"),
				new WindowsOptimizeCatalog.Choice("0", "已禁用")
			}),
			new WindowsOptimizeUserAppearance.Rule("privacy.timeline-suggestions", "时间线建议", "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "SubscribedContent-353698Enabled", 0, TrackApps: false, Suggestions: false, 22621, new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice("unset", "已启用（Windows 默认）"),
				new WindowsOptimizeCatalog.Choice("0", "已禁用")
			}),
			new WindowsOptimizeUserAppearance.Rule("privacy.copilot-availability", "Copilot 可用性", "Software\\Microsoft\\Windows\\Shell\\Copilot", "IsCopilotAvailable", 0, TrackApps: false, Suggestions: false, 22621, new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice("unset", "已启用（Windows 默认）"),
				new WindowsOptimizeCatalog.Choice("0", "已禁用")
			}),
			new WindowsOptimizeUserAppearance.Rule("privacy.ads-promotional-master", "广告、建议和促销内容", "Software\\Winhance\\Settings", "AdsPromotionalContentMode", 0, TrackApps: false, Suggestions: false, 22621, new WindowsOptimizeCatalog.Choice[3]
			{
				new WindowsOptimizeCatalog.Choice("0", "允许"),
				new WindowsOptimizeCatalog.Choice("1", "拒绝（推荐）"),
				new WindowsOptimizeCatalog.Choice("2", "自定义（Windows 默认）")
			})
		};
	}
}
