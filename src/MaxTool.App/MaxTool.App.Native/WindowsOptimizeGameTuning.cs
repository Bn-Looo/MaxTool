using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using Microsoft.Win32;

namespace MaxTool.App.Native;

internal static class WindowsOptimizeGameTuning
{
	internal enum Shape
	{
		Single,
		Multi,
		Composite,
		Interface,
		Monitor,
		ViewsValue,
		ViewsKey,
		TwinKeys
	}

	internal sealed record Rule(string Id, string Name, string Hive, string Path, Shape Shape, string[] Fields, RegistryValueKind Kind, WindowsOptimizeCatalog.Choice[] Choices, string Note = "", bool CreateKeyIfMissing = false);

	internal interface IGameBackend
	{
		string? VersionBlock(Rule rule);

		bool CanWrite(Rule rule);

		string Read(Rule rule);

		bool CompareAndWrite(Rule rule, string expected, string target);
	}

	private sealed class LocalRegistry : IGameBackend
	{
		public string? VersionBlock(Rule rule)
		{
			if (!OperatingSystem.IsWindows())
			{
				return "仅 Windows 支持此兼容项。";
			}
			if (rule.Hive == "HKCU")
			{
				return null;
			}
			VersionInfo versionInfo = default(VersionInfo);
			versionInfo.Size = (uint)Marshal.SizeOf<VersionInfo>();
			VersionInfo version = versionInfo;
			bool flag = Environment.Is64BitOperatingSystem && RtlGetVersion(ref version) == 0;
			if (rule.Hive == "HKU")
			{
				if (!flag)
				{
					return "此兼容项未在当前 Windows 版本启用。";
				}
				return null;
			}
			if (!flag || !WindowsOptimizeMachineProfile.SupportsVersion(version.Major, version.Build, version.ProductType))
			{
				return "此游戏兼容项未在当前 Windows 版本启用。";
			}
			return null;
		}

		public bool CanWrite(Rule rule)
		{
			string hive = rule.Hive;
			bool flag = ((hive == "HKLM" || hive == "HKU") ? true : false);
			if (flag && !WindowsOptimizeMachineProfile.IsAuthorizedAdministrator())
			{
				return false;
			}
			try
			{
				using RootSet roots = OpenRoots(rule);
				flag = CanWriteRule(roots, rule);
			}
			catch (UnauthorizedAccessException)
			{
				flag = false;
			}
			catch (SecurityException)
			{
				flag = false;
			}
			catch (IOException)
			{
				flag = false;
			}
			return flag;
		}

		public string Read(Rule rule)
		{
			try
			{
				using RootSet roots = OpenRoots(rule);
				return ReadRule(roots, rule);
			}
			catch (UnauthorizedAccessException)
			{
				return "unsupported";
			}
			catch (SecurityException)
			{
				return "unsupported";
			}
			catch (IOException)
			{
				return "unsupported";
			}
		}

		public bool CompareAndWrite(Rule rule, string expected, string target)
		{
			if (VersionBlock(rule) != null || !CanWrite(rule))
			{
				return false;
			}
			try
			{
				using RootSet roots = OpenRoots(rule);
				return WriteRule(roots, rule, expected, target);
			}
			catch (UnauthorizedAccessException)
			{
				return false;
			}
			catch (SecurityException)
			{
				return false;
			}
			catch (IOException)
			{
				return false;
			}
			catch (ArgumentException)
			{
				return false;
			}
			catch (InvalidOperationException)
			{
				return false;
			}
		}
	}

	internal sealed class RootSet : IDisposable
	{
		internal RegistryKey R64 { get; }

		internal RegistryKey? R32 { get; }

		internal RegistryKey? Hku { get; }

		public RootSet(RegistryKey r64, RegistryKey? r32, RegistryKey? hku)
		{
			R64 = r64;
			R32 = r32;
			Hku = hku;
		}

		public void Dispose()
		{
			R64.Dispose();
			if (R32 != R64)
			{
				R32?.Dispose();
			}
			if (Hku != R64 && Hku != R32)
			{
				Hku?.Dispose();
			}
		}
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct VersionInfo
	{
		internal uint Size;

		internal uint Major;

		internal uint Minor;

		internal uint Build;

		internal uint Platform;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		internal string ServicePackage;

		internal ushort ServicePackMajor;

		internal ushort ServicePackMinor;

		internal ushort SuiteMask;

		internal byte ProductType;

		internal byte Reserved;
	}

	internal const string Unset = "absent";

	private const string Dwm = "SOFTWARE\\Microsoft\\Windows\\Dwm";

	private const string Graphics = "SYSTEM\\CurrentControlSet\\Control\\GraphicsDrivers";

	private const string SystemProfile = "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile";

	private const string Control = "SYSTEM\\CurrentControlSet\\Control";

	private const string Interfaces = "SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters\\Interfaces";

	private const string MonitorStore = "SYSTEM\\CurrentControlSet\\Control\\GraphicsDrivers\\MonitorDataStore";

	private const string Feature = "SYSTEM\\CurrentControlSet\\Control\\FeatureManagement\\Overrides\\8\\1694661260";

	private static readonly Rule[] Rules = new Rule[30]
	{
		new Rule("gaming.webview2-search", "Windows 搜索中的 WebView2", "HKLM", "SYSTEM\\CurrentControlSet\\Control\\FeatureManagement\\Overrides\\8\\1694661260", Shape.Multi, new string[5] { "EnabledState", "EnabledStateOptions", "Variant", "VariantPayload", "VariantPayloadKind" }, RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("2|-|-|-|-", "已启用"),
			new WindowsOptimizeCatalog.Choice("1|0|0|0|0", "已禁用")
		}, "启用写入功能启用状态 2 并移除其余覆盖值；禁用写入一组功能禁用覆盖。属于未公开的功能管理存储，Windows 更新后可能变化。"),
		new Rule("gaming.svchost-split-threshold", "Svchost 拆分阈值", "HKLM", "SYSTEM\\CurrentControlSet\\Control", Shape.Single, new string[1] { "SvcHostSplitThresholdInKB" }, RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[10]
		{
			new WindowsOptimizeCatalog.Choice("3670016", "默认（3.5 GB）"),
			new WindowsOptimizeCatalog.Choice("4194304", "4 GB"),
			new WindowsOptimizeCatalog.Choice("6291456", "6 GB"),
			new WindowsOptimizeCatalog.Choice("8388608", "8 GB"),
			new WindowsOptimizeCatalog.Choice("12582912", "12 GB"),
			new WindowsOptimizeCatalog.Choice("16777216", "16 GB"),
			new WindowsOptimizeCatalog.Choice("25165824", "24 GB"),
			new WindowsOptimizeCatalog.Choice("33554432", "32 GB"),
			new WindowsOptimizeCatalog.Choice("67108864", "64 GB"),
			new WindowsOptimizeCatalog.Choice("134217728", "128 GB")
		}, "阈值以 KB 写入；仅保存注册表值，不重启服务或系统。Windows 未显式设置时按默认值处理。"),
		new Rule("gaming.directx-flip-model", "窗口化游戏优化", "HKCU", "Software\\Microsoft\\DirectX\\UserGpuPreferences", Shape.Composite, new string[1] { "DirectXUserGlobalSettings" }, RegistryValueKind.String, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("1", "已启用"),
			new WindowsOptimizeCatalog.Choice("0", "已禁用")
		}, "只修改 DirectXUserGlobalSettings 字符串中的 SwapEffectUpgradeEnable 子项，保留同一字符串中的其他子项。"),
		new Rule("gaming.nvidia-legacy-sharpening", "旧版 NVIDIA 锐化", "HKLM", "SOFTWARE\\NVIDIA Corporation\\Global\\FTS", Shape.Single, new string[1] { "EnableGR535" }, RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("0", "已启用"),
			new WindowsOptimizeCatalog.Choice("1", "已禁用")
		}, "仅对较旧的 NVIDIA 驱动有效；当前系统未提供该注册表路径时只读。"),
		new Rule("gaming.fullscreen-optimizations", "全屏优化", "HKCU", "System\\GameConfigStore", Shape.Multi, new string[2] { "GameDVR_FSEBehaviorMode", "GameDVR_HonorUserFSEBehaviorMode" }, RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("2|0", "已启用"),
			new WindowsOptimizeCatalog.Choice("2|1", "已禁用")
		}, "只保存当前用户的全屏优化偏好；是否在游戏内生效由 Windows 与游戏决定。"),
		new Rule("gaming.auto-color-management", "自动管理应用的颜色", "HKLM", "SYSTEM\\CurrentControlSet\\Control\\GraphicsDrivers\\MonitorDataStore", Shape.Monitor, new string[1] { "AutoColorManagementEnabled" }, RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("1", "已启用"),
			new WindowsOptimizeCatalog.Choice("0", "已禁用")
		}, "只枚举报告支持自动颜色管理的显示器子键；未报告支持的显示器不会被改写。"),
		new Rule("gaming.disable-mpo", "Multi-Plane Overlay (MPO)", "HKLM", "SOFTWARE\\Microsoft\\Windows\\Dwm", Shape.Single, new string[1] { "OverlayTestMode" }, RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("absent", "已启用"),
			new WindowsOptimizeCatalog.Choice("5", "已禁用")
		}, "启用以删除覆盖值恢复默认；禁用写入 5。需要重启图形栈或系统后由 Windows 决定是否采用。"),
		new Rule("gaming.hardware-overlays", "硬件叠加层", "HKLM", "SYSTEM\\CurrentControlSet\\Control\\GraphicsDrivers", Shape.Single, new string[1] { "DisableOverlays" }, RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("absent", "已启用"),
			new WindowsOptimizeCatalog.Choice("1", "已禁用")
		}, "禁用会强制软件合成，可能破坏 Steam、Discord、RTSS 等游戏内叠加层。"),
		new Rule("gaming.mpo-min-fps", "MPO 最低帧速率要求", "HKLM", "SOFTWARE\\Microsoft\\Windows\\Dwm", Shape.Single, new string[1] { "OverlayMinFPS" }, RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("absent", "已启用"),
			new WindowsOptimizeCatalog.Choice("0", "已禁用")
		}, "启用以删除覆盖值恢复默认；禁用写入 0。"),
		new Rule("gaming.network-throttling", "网络限流", "HKLM", "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile", Shape.Single, new string[1] { "NetworkThrottlingIndex" }, RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("10", "已启用"),
			new WindowsOptimizeCatalog.Choice("4294967295", "已禁用")
		}, "禁用写入 -1（无符号 4294967295）；只保存注册表值，不核验网络吞吐。"),
		new Rule("gaming.nagle-algorithm", "Nagle 算法", "HKLM", "SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters\\Interfaces", Shape.Interface, new string[2] { "TcpAckFrequency", "TCPNoDelay" }, RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("enabled", "已启用"),
			new WindowsOptimizeCatalog.Choice("disabled", "已禁用")
		}, "按当前每个网络接口子键写入或删除两个值；接口集合变化后不会自动还原。"),
		new Rule("gaming.services-pipe-timeout", "优化后台服务", "HKLM", "SYSTEM\\CurrentControlSet\\Control", Shape.Single, new string[1] { "ServicesPipeTimeout" }, RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("30000", "已启用"),
			new WindowsOptimizeCatalog.Choice("60000", "已禁用")
		}, "只保存服务控制管道的超时毫秒值，不启动、停止或重启任何服务。"),
		new Rule("gaming.prefetch", "预取功能", "HKLM", "SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Memory Management\\PrefetchParameters", Shape.Single, new string[1] { "EnablePrefetcher" }, RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("3", "已启用"),
			new WindowsOptimizeCatalog.Choice("0", "已禁用")
		}, "只保存预取配置值；不清理预取文件，不重启系统。"),
		new Rule("power.power-throttling", "后台电源限制（Power Throttling）", "HKLM", "SYSTEM\\CurrentControlSet\\Control\\Power\\PowerThrottling", Shape.Single, new string[1] { "PowerThrottlingOff" }, RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("absent", "已启用"),
			new WindowsOptimizeCatalog.Choice("1", "已禁用")
		}, "只保存整机注册表开关并读回，不改变任何单个进程的电源限制策略；重启后由 Windows 决定是否采用。", CreateKeyIfMissing: true),
		new Rule("updates.metered-connection", "按流量计费连接自动下载更新", "HKLM", "SOFTWARE\\Microsoft\\WindowsUpdate\\UX\\Settings", Shape.Single, new string[1] { "AllowAutoWindowsUpdateDownloadOverMeteredNetwork" }, RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("1", "已启用"),
			new WindowsOptimizeCatalog.Choice("absent", "已禁用")
		}, "只改整机注册表值；启用后按流量计费连接上可能自动下载更新并产生流量费用。不改变网络的计费标志。"),
		new Rule("explorer.shortcut-arrow", "快捷方式箭头图标", "HKLM", "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Shell Icons", Shape.Single, new string[1] { "29" }, RegistryValueKind.String, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("absent", "显示箭头图标"),
			new WindowsOptimizeCatalog.Choice("C:\\Windows\\blank.ico", "移除箭头图标")
		}, "写入整机 Shell Icons 的 29 号值前会自动确保 C:\\Windows\\blank.ico 为有效透明图标文件，并通知资源管理器刷新图标缓存；选择显示箭头图标时会移除该 29 号值恢复系统默认。", CreateKeyIfMissing: true),
		new Rule("explorer.icon-cache-size", "图标缓存大小", "HKLM", "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Explorer", Shape.Single, new string[1] { "MaxCachedIcons" }, RegistryValueKind.String, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("absent", "Windows 默认"),
			new WindowsOptimizeCatalog.Choice("4096", "大（4096 个图标）"),
			new WindowsOptimizeCatalog.Choice("8192", "非常大（8192 个图标）")
		}, "只保存图标缓存的最大条目数；不删除缓存文件，不重启资源管理器。"),
		new Rule("explorer.long-file-paths", "长文件路径支持", "HKLM", "SYSTEM\\CurrentControlSet\\Control\\FileSystem", Shape.Single, new string[1] { "LongPathsEnabled" }, RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("1", "已启用"),
			new WindowsOptimizeCatalog.Choice("0", "已禁用")
		}, "只保存整机长路径开关；应用还需自身声明长路径可用，重启后由 Windows 决定是否采用。"),
		new Rule("context-menu.block-ask-copilot", "右键菜单：Ask Copilot", "HKLM", "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Shell Extensions\\Blocked", Shape.Single, new string[1] { "{CB3B0003-8088-4EDE-8769-8B354AB2FF8C}" }, RegistryValueKind.String, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("absent", "已启用"),
			new WindowsOptimizeCatalog.Choice("", "已禁用")
		}, "只保存 Shell Extensions 的 Blocked 空字符串值并读回；现代 Windows 是否仍显示该菜单由系统决定。"),
		new Rule("context-menu.block-windows-terminal", "右键菜单：Windows Terminal", "HKLM", "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Shell Extensions\\Blocked", Shape.Single, new string[1] { "{9F156763-7844-4DC4-B2B1-901F640F5155}" }, RegistryValueKind.String, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("absent", "已启用"),
			new WindowsOptimizeCatalog.Choice("", "已禁用")
		}, "只保存 Shell Extensions 的 Blocked 空字符串值并读回；只影响右键菜单扩展，不改终端内部设置。"),
		new Rule("devices.numlock-at-startup", "启动时启用 Num Lock", "HKU", "Control Panel\\Keyboard", Shape.TwinKeys, new string[1] { "InitialKeyboardIndicators" }, RegistryValueKind.String, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice(Pair("r1:", "=2", "=2"), "启用（当前用户与默认用户都写 2）"),
			new WindowsOptimizeCatalog.Choice(Pair("r1:", "absent", "absent"), "禁用（删除两个位置的值）")
		}, "同时写当前用户与登录屏幕默认用户（HKU\\.DEFAULT）的 InitialKeyboardIndicators 字符串值；不改 BIOS 或键盘驱动，重新登录或重启后由 Windows 决定。"),
		new Rule("explorer.thumbnail-cache-cleanup", "自动清理缩略图缓存", "HKLM", "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Explorer\\VolumeCaches\\Thumbnail Cache", Shape.ViewsValue, new string[1] { "Autorun" }, RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice(Pair("v1:", "3", "3"), "允许自动清理（写 3）"),
			new WindowsOptimizeCatalog.Choice(Pair("v1:", "0", "0"), "保留缩略图缓存（写 0）")
		}, "同时写 64 位与 32 位两个注册表视图的 Autorun 值；保留 ReserveIDHint 等其他值，不删除缓存文件。"),
		new Rule("explorer.thispc-folder-desktop", "在此电脑中显示桌面", "HKLM", "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Explorer\\MyComputer\\NameSpace\\{B4BFCC3A-DB2C-424C-B029-7FE99A87C641}", Shape.ViewsKey, new string[1] { "HiddenByDefault" }, RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice(KeyShown("HiddenByDefault"), "显示（HiddenByDefault=0）"),
			new WindowsOptimizeCatalog.Choice(Pair("k1:", "absent", "absent"), "隐藏（删除两个视图的名称空间键）")
		}, "同时处理 64 位与 32 位两个注册表视图；隐藏会删除该 GUID 键（其余内容先完整记录以便原样还原），显示会保留其他值并写 HiddenByDefault=0；不移动用户文件夹、不改重定向。"),
		new Rule("explorer.thispc-folder-documents", "在此电脑中显示文档", "HKLM", "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Explorer\\MyComputer\\NameSpace\\{D3162B92-9365-467A-956B-92703ACA08AF}", Shape.ViewsKey, new string[1] { "HiddenByDefault" }, RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice(KeyShown("HiddenByDefault"), "显示（HiddenByDefault=0）"),
			new WindowsOptimizeCatalog.Choice(Pair("k1:", "absent", "absent"), "隐藏（删除两个视图的名称空间键）")
		}, "同时处理 64 位与 32 位两个注册表视图；隐藏会删除该 GUID 键（其余内容先完整记录以便原样还原），显示会保留其他值并写 HiddenByDefault=0；不改同步、重定向或文档路径。"),
		new Rule("explorer.thispc-folder-downloads", "在此电脑中显示下载", "HKLM", "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Explorer\\MyComputer\\NameSpace\\{088E3905-0323-4B02-9826-5D99428E115F}", Shape.ViewsKey, new string[1] { "HiddenByDefault" }, RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice(KeyShown("HiddenByDefault"), "显示（HiddenByDefault=0）"),
			new WindowsOptimizeCatalog.Choice(Pair("k1:", "absent", "absent"), "隐藏（删除两个视图的名称空间键）")
		}, "同时处理 64 位与 32 位两个注册表视图；隐藏会删除该 GUID 键（其余内容先完整记录以便原样还原），显示会保留其他值并写 HiddenByDefault=0；不改浏览器下载目录。"),
		new Rule("explorer.thispc-folder-music", "在此电脑中显示音乐", "HKLM", "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Explorer\\MyComputer\\NameSpace\\{3DFDF296-DBEC-4FB4-81D1-6A3438BCF4DE}", Shape.ViewsKey, new string[1] { "HiddenByDefault" }, RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice(KeyShown("HiddenByDefault"), "显示（HiddenByDefault=0）"),
			new WindowsOptimizeCatalog.Choice(Pair("k1:", "absent", "absent"), "隐藏（删除两个视图的名称空间键）")
		}, "同时处理 64 位与 32 位两个注册表视图；隐藏会删除该 GUID 键（其余内容先完整记录以便原样还原），显示会保留其他值并写 HiddenByDefault=0；快速访问固定不等价，不改音乐目录。"),
		new Rule("explorer.thispc-folder-pictures", "在此电脑中显示图片", "HKLM", "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Explorer\\MyComputer\\NameSpace\\{24AD3AD4-A569-4530-98E1-AB02F9417AA8}", Shape.ViewsKey, new string[1] { "HiddenByDefault" }, RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice(KeyShown("HiddenByDefault"), "显示（HiddenByDefault=0）"),
			new WindowsOptimizeCatalog.Choice(Pair("k1:", "absent", "absent"), "隐藏（删除两个视图的名称空间键）")
		}, "同时处理 64 位与 32 位两个注册表视图；隐藏会删除该 GUID 键（其余内容先完整记录以便原样还原），显示会保留其他值并写 HiddenByDefault=0；不改图片同步或真实目录。"),
		new Rule("explorer.thispc-folder-videos", "在此电脑中显示视频", "HKLM", "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Explorer\\MyComputer\\NameSpace\\{F86FA3AB-70D2-4FC7-9C99-FCBF05467F3A}", Shape.ViewsKey, new string[1] { "HiddenByDefault" }, RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice(KeyShown("HiddenByDefault"), "显示（HiddenByDefault=0）"),
			new WindowsOptimizeCatalog.Choice(Pair("k1:", "absent", "absent"), "隐藏（删除两个视图的名称空间键）")
		}, "同时处理 64 位与 32 位两个注册表视图；隐藏会删除该 GUID 键（其余内容先完整记录以便原样还原），显示会保留其他值并写 HiddenByDefault=0；不改视频目录或不同系统布局。"),
		new Rule("explorer.duplicate-removable-drives", "在导航窗格额外显示可移动驱动器", "HKLM", "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Desktop\\NameSpace\\DelegateFolders\\{F5FB2C77-0E2F-4A16-A381-3E560C68BC83}", Shape.ViewsKey, Array.Empty<string>(), RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice(Pair("k1:", "present", "present"), "显示重复条目"),
			new WindowsOptimizeCatalog.Choice(Pair("k1:", "absent", "absent"), "隐藏（删除两个视图的键）")
		}, "只处理 64 位与 32 位两个注册表视图的 DelegateFolders GUID 键；不卸载设备、不改盘符挂载点。"),
		new Rule("explorer.3d-objects", "在此电脑中显示 3D 对象", "HKLM", "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Explorer\\MyComputer\\NameSpace\\{0DB7E03F-FC29-4DC6-9020-FF41B59E513A}", Shape.ViewsKey, Array.Empty<string>(), RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice(Pair("k1:", "present", "present"), "显示 3D 对象"),
			new WindowsOptimizeCatalog.Choice(Pair("k1:", "absent", "absent"), "隐藏（删除两个视图的键）")
		}, "同时处理 64 位与 32 位两个注册表视图；显示时确保 GUID 键存在并保留已有内容，隐藏只删除该键并先完整记录原值以便还原；不改「此电脑」其他节点。")
	};

	private static readonly IGameBackend Live = new LocalRegistry();

	internal static IEnumerable<WindowsOptimizeCatalog.Setting> CreateRows()
	{
		return Rules.Select((Rule r) => new WindowsOptimizeCatalog.Setting(r.Id, r.Name, WindowsOptimizeCatalog.Argument.GameTuning, 0u, 0u, r.Choices));
	}

	internal static Rule Definition(WindowsOptimizeCatalog.Setting row)
	{
		WindowsOptimizeCatalog.Setting row2 = row;
		return Rules.First((Rule r) => r.Id == row2.Id && row2.Kind == WindowsOptimizeCatalog.Argument.GameTuning);
	}

	internal static bool IsMachine(WindowsOptimizeCatalog.Setting row)
	{
		string hive = Definition(row).Hive;
		if (hive == "HKLM" || hive == "HKU")
		{
			return true;
		}
		return false;
	}

	internal static bool IsSelect(WindowsOptimizeCatalog.Setting row)
	{
		return Definition(row).Choices.Length > 2;
	}

	internal static bool GuardLegacy(string path, string field, out string id)
	{
		string field2 = field;
		string path2 = path;
		string text = path2;
		string hive = "";
		if (path2.StartsWith("HKEY_LOCAL_MACHINE\\", StringComparison.OrdinalIgnoreCase))
		{
			hive = "HKLM";
			string text2 = path2;
			int length = "HKEY_LOCAL_MACHINE\\".Length;
			path2 = text2.Substring(length, text2.Length - length);
		}
		else if (path2.StartsWith("HKEY_CURRENT_USER\\", StringComparison.OrdinalIgnoreCase))
		{
			hive = "HKCU";
			string text3 = path2;
			int length2 = "HKEY_CURRENT_USER\\".Length;
			path2 = text3.Substring(length2, text3.Length - length2);
		}
		else if (path2.StartsWith("HKEY_USERS\\", StringComparison.OrdinalIgnoreCase))
		{
			hive = "HKU";
			string text4 = path2;
			int length3 = "HKEY_USERS\\".Length;
			path2 = text4.Substring(length3, text4.Length - length3);
		}
		id = Rules.FirstOrDefault(delegate(Rule r)
		{
			bool flag = r.Hive == hive && r.Fields.Any((string f) => f.Equals(field2, StringComparison.OrdinalIgnoreCase));
			if (flag)
			{
				bool flag2 = path2.Equals(r.Path, StringComparison.OrdinalIgnoreCase);
				if (!flag2)
				{
					flag2 = (uint)(r.Shape - 3) <= 1u && path2.StartsWith(r.Path + "\\", StringComparison.OrdinalIgnoreCase);
				}
				flag = flag2;
			}
			return flag;
		})?.Id ?? "";
		if (id.Length > 0)
		{
			return true;
		}
		string text5;
		if (!path2.StartsWith("SOFTWARE\\WOW6432Node\\", StringComparison.OrdinalIgnoreCase))
		{
			text5 = path2;
		}
		else
		{
			string text6 = path2;
			int length4 = "SOFTWARE\\WOW6432Node\\".Length;
			text5 = "SOFTWARE\\" + text6.Substring(length4, text6.Length - length4);
		}
		string text7 = text5;
		Rule[] rules = Rules;
		foreach (Rule rule in rules)
		{
			if (rule.Shape == Shape.TwinKeys && field2.Equals(rule.Fields[0], StringComparison.OrdinalIgnoreCase) && (text.Equals("HKEY_CURRENT_USER\\" + rule.Path, StringComparison.OrdinalIgnoreCase) || text.Equals("HKEY_USERS\\.DEFAULT\\" + rule.Path, StringComparison.OrdinalIgnoreCase)))
			{
				id = rule.Id;
				return true;
			}
			if (rule.Shape == Shape.ViewsValue && hive == "HKLM" && field2.Equals(rule.Fields[0], StringComparison.OrdinalIgnoreCase) && text7.Equals(rule.Path, StringComparison.OrdinalIgnoreCase))
			{
				id = rule.Id;
				return true;
			}
			if (rule.Shape == Shape.ViewsKey && rule.Fields.Length != 0 && hive == "HKLM" && field2.Equals(rule.Fields[0], StringComparison.OrdinalIgnoreCase) && text7.Equals(rule.Path, StringComparison.OrdinalIgnoreCase))
			{
				id = rule.Id;
				return true;
			}
		}
		return false;
	}

	internal static bool AcceptsOriginal(Rule rule, string raw)
	{
		string[] parts;
		string[] ack;
		string[] nodelay;
		switch (rule.Shape)
		{
		case Shape.Single:
			if (!(raw == "absent"))
			{
				if (rule.Kind != RegistryValueKind.String)
				{
					return CanonicalUint(raw);
				}
				return raw.Length <= 1024;
			}
			return true;
		case Shape.Multi:
			if (!(raw == "absent"))
			{
				return TrySegments(raw, rule.Fields.Length, out parts);
			}
			return true;
		case Shape.Composite:
			switch (raw)
			{
			case "absent":
			case "0":
			case "1":
				return true;
			default:
				return false;
			}
		case Shape.Interface:
			return TryInterface(raw, out parts, out ack, out nodelay);
		case Shape.Monitor:
			return TryMonitor(raw, out nodelay, out ack);
		case Shape.ViewsValue:
		{
			if (TryPair("v1:", raw, out string a2, out string b2) && IsViewValue(a2))
			{
				return IsViewValue(b2);
			}
			return false;
		}
		case Shape.ViewsKey:
		{
			if (TryPair("k1:", raw, out string a3, out string b3) && TryKeyState(a3, out bool present, out List<(string, char, string)> values))
			{
				return TryKeyState(b3, out present, out values);
			}
			return false;
		}
		case Shape.TwinKeys:
		{
			if (TryPair("r1:", raw, out string a, out string b) && IsTwinState(a))
			{
				return IsTwinState(b);
			}
			return false;
		}
		default:
			return false;
		}
	}

	internal static string Describe(WindowsOptimizeCatalog.Setting row, string raw)
	{
		Rule rule = Definition(row);
		if (rule.Shape == Shape.Interface && TryInterface(raw, out string[] names, out string[] _, out string[] nodelay))
		{
			if (names.Length != 0)
			{
				return "自定义原值（" + names.Length + " 个接口，混合或部分已设置）";
			}
			return "当前系统没有网络接口子键，无法设置";
		}
		if (rule.Shape == Shape.Monitor && TryMonitor(raw, out string[] names2, out nodelay))
		{
			if (names2.Length != 0)
			{
				return "自定义原值（" + names2.Length + " 台显示器，未显式设置或混合）";
			}
			return "当前系统没有报告支持的显示器";
		}
		if (rule.Shape == Shape.ViewsValue && TryPair("v1:", raw, out string a, out string b))
		{
			return "64 位视图：" + ViewLabel(a) + "；32 位视图：" + ViewLabel(b);
		}
		if (rule.Shape == Shape.ViewsKey && TryPair("k1:", raw, out string a2, out string b2))
		{
			return "64 位视图：" + KeyLabel(rule, a2) + "；32 位视图：" + KeyLabel(rule, b2);
		}
		if (rule.Shape == Shape.TwinKeys && TryPair("r1:", raw, out string a3, out string b3))
		{
			return "当前用户：" + TwinLabel(a3) + "；登录屏幕默认用户：" + TwinLabel(b3);
		}
		if (raw == "absent")
		{
			switch (rule.Id)
			{
			case "gaming.directx-flip-model":
			case "gaming.fullscreen-optimizations":
			case "gaming.webview2-search":
				return "系统默认（启用）";
			case "gaming.nvidia-legacy-sharpening":
				return "系统默认（禁用）";
			case "gaming.services-pipe-timeout":
				return "系统默认（60000 毫秒）";
			case "gaming.network-throttling":
				return "系统默认（10）";
			default:
				return "系统默认（未显式设置）";
			}
		}
		if (rule.Shape == Shape.Multi && TrySegments(raw, rule.Fields.Length, out string[] parts))
		{
			return "复合原值（" + string.Join(" | ", parts.Select((string p) => (p == "-") ? "未设置" : p)) + "）";
		}
		if (raw == "" || raw == "unsupported")
		{
			return "未确认";
		}
		return "原配置值：" + raw;
	}

	internal static bool SameScope(Rule rule, string a, string b)
	{
		string[] names;
		string[] ack;
		string[] nodelay;
		string[] names2;
		string[] names3;
		string[] names4;
		return rule.Shape switch
		{
			Shape.Interface => TryInterface(a, out names, out ack, out nodelay) && TryInterface(b, out names2, out nodelay, out ack) && names.SequenceEqual<string>(names2, StringComparer.OrdinalIgnoreCase), 
			Shape.Monitor => TryMonitor(a, out names3, out ack) && TryMonitor(b, out names4, out ack) && names3.SequenceEqual<string>(names4, StringComparer.OrdinalIgnoreCase), 
			_ => true, 
		};
	}

	internal static PreferenceReading Read(WindowsOptimizeCatalog.Setting row, IGameBackend? backend = null)
	{
		Rule rule = Definition(row);
		IGameBackend gameBackend = backend ?? Live;
		string scope = ((rule.Hive == "HKLM") ? "整台 Windows 电脑；只读写点名的注册表值，不重启系统或服务，不核验游戏或网络实际效果" : ((rule.Hive == "HKU") ? "整台 Windows 电脑；同时处理当前用户与登录屏幕默认用户的字符串值，不重启系统，不核验登录后灯态" : "当前 Windows 用户；只改当前用户的注册表偏好，是否被游戏采用由 Windows 决定")) + ((rule.Note.Length == 0) ? "" : ("。" + rule.Note));
		string? text = gameBackend.VersionBlock(rule);
		if (text != null)
		{
			return new PreferenceReading("", Array.Empty<WindowsOptimizeCatalog.Choice>(), text, scope);
		}
		string raw = gameBackend.Read(rule);
		string? guard;
		if (!AcceptsOriginal(rule, raw))
		{
			guard = "当前注册表类型或值不是已核对的格式，无法保证原样还原，不会改变。";
		}
		else
		{
			try
			{
				guard = ((!gameBackend.CanWrite(rule)) ? "当前账户没有写权限或当前系统未提供此注册表路径；仅供查看。MaxTool 不提升权限。" : null);
			}
			catch (SecurityException)
			{
				guard = "无法核对当前账户或写权限；仅供查看。";
			}
			catch (UnauthorizedAccessException)
			{
				guard = "无法核对当前账户或写权限；仅供查看。";
			}
		}
		return new PreferenceReading(raw, Options(rule, raw), guard, scope);
	}

	internal static bool Request(WindowsOptimizeCatalog.Setting row, string expected, string target, IGameBackend? backend = null)
	{
		Rule rule = Definition(row);
		IGameBackend gameBackend = backend ?? Live;
		if (AcceptsOriginal(rule, expected) && AcceptsOriginal(rule, target) && expected != target && SameScope(rule, expected, target) && gameBackend.VersionBlock(rule) == null && gameBackend.CanWrite(rule) && gameBackend.CompareAndWrite(rule, expected, target))
		{
			return gameBackend.Read(rule) == target;
		}
		return false;
	}

	internal static WindowsOptimizeCatalog.Choice[] Options(Rule rule, string raw)
	{
		if (rule.Shape == Shape.Interface && TryInterface(raw, out string[] names, out string[] _, out string[] nodelay))
		{
			string value = BuildInterface(names, Enumerable.Repeat("-", names.Length).ToArray(), Enumerable.Repeat("-", names.Length).ToArray());
			string value2 = BuildInterface(names, Enumerable.Repeat("1", names.Length).ToArray(), Enumerable.Repeat("1", names.Length).ToArray());
			return new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice(value, "已启用"),
				new WindowsOptimizeCatalog.Choice(value2, "已禁用")
			};
		}
		if (rule.Shape == Shape.Monitor && TryMonitor(raw, out string[] names2, out nodelay))
		{
			string value3 = BuildMonitor(names2, Enumerable.Repeat("1", names2.Length).ToArray());
			string value4 = BuildMonitor(names2, Enumerable.Repeat("0", names2.Length).ToArray());
			return new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice(value3, "已启用"),
				new WindowsOptimizeCatalog.Choice(value4, "已禁用")
			};
		}
		if (rule.Shape == Shape.ViewsKey && TryPair("k1:", raw, out string a, out string b) && TryKeyState(a, out bool present, out List<(string, char, string)> values) && TryKeyState(b, out present, out values))
		{
			string value5 = ((rule.Fields.Length == 0) ? Pair("k1:", PresentState(a), PresentState(b)) : Pair("k1:", EnableKeyState(rule, a), EnableKeyState(rule, b)));
			string value6 = Pair("k1:", "absent", "absent");
			if (rule.Fields.Length == 0)
			{
				if (!(rule.Id == "explorer.3d-objects"))
				{
					return new WindowsOptimizeCatalog.Choice[2]
					{
						new WindowsOptimizeCatalog.Choice(value5, "显示重复条目"),
						new WindowsOptimizeCatalog.Choice(value6, "不显示重复条目（删除两个视图的键）")
					};
				}
				return new WindowsOptimizeCatalog.Choice[2]
				{
					new WindowsOptimizeCatalog.Choice(value5, "显示 3D 对象"),
					new WindowsOptimizeCatalog.Choice(value6, "隐藏（删除两个视图的键）")
				};
			}
			return new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice(value5, "显示（HiddenByDefault=0）"),
				new WindowsOptimizeCatalog.Choice(value6, "隐藏（删除两个视图的名称空间键）")
			};
		}
		return rule.Choices;
	}

	private static bool CanonicalUint(string raw)
	{
		if (uint.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var result))
		{
			return WindowsOptimizeCatalog.Number(result) == raw;
		}
		return false;
	}

	private static bool TrySegments(string raw, int count, out string[] parts)
	{
		parts = raw.Split('|');
		if (parts.Length != count)
		{
			return false;
		}
		string[] array = parts;
		foreach (string text in array)
		{
			if (text != "-" && !CanonicalUint(text))
			{
				return false;
			}
		}
		return true;
	}

	internal static string BuildInterface(string[] names, string[] ack, string[] nodelay)
	{
		string[] names2 = names;
		string[] ack2 = ack;
		string[] nodelay2 = nodelay;
		int[] source = Enumerable.Range(0, names2.Length).OrderBy<int, string>((int i) => names2[i], StringComparer.Ordinal).ToArray();
		string text = string.Join("\n", source.Select((int i) => names2[i]));
		string text2 = string.Join(";", source.Select((int i) => ack2[i] + "," + nodelay2[i]));
		return "n1:" + Encode(text) + ":" + text2;
	}

	internal static string BuildMonitor(string[] names, string[] values)
	{
		string[] names2 = names;
		string[] values2 = values;
		int[] source = Enumerable.Range(0, names2.Length).OrderBy<int, string>((int i) => names2[i], StringComparer.Ordinal).ToArray();
		string text = string.Join("\n", source.Select((int i) => names2[i]));
		string text2 = string.Join(";", source.Select((int i) => values2[i]));
		return "c1:" + Encode(text) + ":" + text2;
	}

	private static bool TryInterface(string raw, out string[] names, out string[] ack, out string[] nodelay)
	{
		names = (ack = (nodelay = Array.Empty<string>()));
		if (!raw.StartsWith("n1:", StringComparison.Ordinal))
		{
			return false;
		}
		string[] array = raw.Substring(3, raw.Length - 3).Split(':', 2);
		if (array.Length != 2 || !TryDecode(array[0], out string joined))
		{
			return false;
		}
		names = ((joined.Length == 0) ? Array.Empty<string>() : joined.Split('\n'));
		if (array[1].Length == 0)
		{
			return names.Length == 0;
		}
		string[] array2 = array[1].Split(';');
		if (array2.Length != names.Length)
		{
			return false;
		}
		ack = new string[array2.Length];
		nodelay = new string[array2.Length];
		for (int i = 0; i < array2.Length; i++)
		{
			string[] array3 = array2[i].Split(',');
			if (array3.Length != 2 || !IsValue(array3[0]) || !IsValue(array3[1]))
			{
				return false;
			}
			ack[i] = array3[0];
			nodelay[i] = array3[1];
		}
		return BuildInterface(names, ack, nodelay) == raw;
	}

	private static bool TryMonitor(string raw, out string[] names, out string[] values)
	{
		names = (values = Array.Empty<string>());
		if (!raw.StartsWith("c1:", StringComparison.Ordinal))
		{
			return false;
		}
		string[] array = raw.Substring(3, raw.Length - 3).Split(':', 2);
		if (array.Length != 2 || !TryDecode(array[0], out string joined))
		{
			return false;
		}
		names = ((joined.Length == 0) ? Array.Empty<string>() : joined.Split('\n'));
		if (array[1].Length == 0)
		{
			return names.Length == 0;
		}
		values = array[1].Split(';');
		if (values.Length != names.Length || values.Any(delegate(string v)
		{
			bool flag;
			switch (v)
			{
			case "-":
			case "0":
			case "1":
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			return !flag;
		}))
		{
			return false;
		}
		return BuildMonitor(names, values) == raw;
	}

	private static bool IsValue(string v)
	{
		if (!(v == "-"))
		{
			return CanonicalUint(v);
		}
		return true;
	}

	private static string Encode(string text)
	{
		return Convert.ToBase64String(Encoding.UTF8.GetBytes(text)).Replace('+', '-').Replace('/', '_')
			.TrimEnd('=');
	}

	private static bool TryDecode(string text, out string joined)
	{
		joined = "";
		try
		{
			string text2 = text.Replace('-', '+').Replace('_', '/');
			text2 = text2.PadRight(text2.Length + (4 - text2.Length % 4) % 4, '=');
			joined = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(Convert.FromBase64String(text2));
			return Encode(joined) == text;
		}
		catch (FormatException)
		{
			return false;
		}
		catch (ArgumentException)
		{
			return false;
		}
	}

	private static string Pair(string prefix, string a, string b)
	{
		return prefix + Encode(a) + ":" + Encode(b);
	}

	private static bool TryPair(string prefix, string raw, out string a, out string b)
	{
		a = (b = "");
		if (!raw.StartsWith(prefix, StringComparison.Ordinal))
		{
			return false;
		}
		int length = prefix.Length;
		string[] array = raw.Substring(length, raw.Length - length).Split(':');
		if (array.Length != 2 || !TryDecode(array[0], out a) || !TryDecode(array[1], out b))
		{
			return false;
		}
		return Pair(prefix, a, b) == raw;
	}

	private static bool IsViewValue(string state)
	{
		if (!(state == "absent"))
		{
			return CanonicalUint(state);
		}
		return true;
	}

	private static bool IsTwinState(string state)
	{
		if (!(state == "absent"))
		{
			if (state.Length > 0 && state[0] == '=')
			{
				return state.Length - 1 <= 1024;
			}
			return false;
		}
		return true;
	}

	private static string ViewLabel(string state)
	{
		if (!(state == "absent"))
		{
			return state;
		}
		return "未设置";
	}

	private static string TwinLabel(string state)
	{
		if (!(state == "absent"))
		{
			return state.Substring(1, state.Length - 1);
		}
		return "未设置";
	}

	private static string KeyLabel(Rule rule, string state)
	{
		if (state == "absent")
		{
			return "键不存在";
		}
		if (!TryKeyState(state, out bool present, out List<(string, char, string)> values) || !present)
		{
			return "未确认";
		}
		if (rule.Fields.Length == 0)
		{
			return "键存在（" + values.Count + " 个值）";
		}
		(string, char, string) tuple = default((string, char, string));
		bool flag = false;
		foreach (var item in values)
		{
			if (item.Item1.Equals(rule.Fields[0], StringComparison.OrdinalIgnoreCase))
			{
				tuple = item;
				flag = true;
				break;
			}
		}
		return "键存在（HiddenByDefault=" + (flag ? tuple.Item3 : "未设置") + "）";
	}

	private static string PresentState(string state)
	{
		if (!(state == "absent"))
		{
			return state;
		}
		return "present";
	}

	internal static string KeyShown(string field)
	{
		string text = SerializeKeyState(new(string, char, string)[1] { (field, 'd', "0") });
		return Pair("k1:", text, text);
	}

	internal static string Pack(string prefix, string a, string b)
	{
		return Pair(prefix, a, b);
	}

	internal static string KeyPack(params (string Name, char Kind, string Data)[] values)
	{
		return SerializeKeyState(values);
	}

	private static string SerializeKeyState(IEnumerable<(string Name, char Kind, string Data)> values)
	{
		(string, char, string)[] array = values.OrderBy<(string, char, string), string>(((string Name, char Kind, string Data) v) => v.Name, StringComparer.Ordinal).ToArray();
		if (array.Length == 0)
		{
			return "present";
		}
		return "present|" + string.Join("|", array.Select(((string Name, char Kind, string Data) v) => Encode(v.Name) + ":" + v.Kind + ":" + ((v.Kind == 's') ? Encode(v.Data) : v.Data)));
	}

	private static bool TryKeyState(string state, out bool present, out List<(string Name, char Kind, string Data)> values)
	{
		present = false;
		values = new List<(string, char, string)>();
		if (state == "absent")
		{
			return true;
		}
		if (!state.StartsWith("present", StringComparison.Ordinal))
		{
			return false;
		}
		present = true;
		if (state.Length == 7)
		{
			return true;
		}
		if (state.Length < 9 || state[7] != '|')
		{
			return false;
		}
		string[] array = state.Substring(8, state.Length - 8).Split('|');
		if (array.Length > 16)
		{
			return false;
		}
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		string[] array2 = array;
		for (int i = 0; i < array2.Length; i++)
		{
			string[] array3 = array2[i].Split(':');
			if (array3.Length != 3 || !TryDecode(array3[0], out string joined) || joined.Length > 255 || !hashSet.Add(joined))
			{
				return false;
			}
			if (array3[1] == "s" && TryDecode(array3[2], out string joined2) && joined2.Length <= 4096)
			{
				values.Add((joined, 's', joined2));
				continue;
			}
			if (array3[1] == "d" && CanonicalUint(array3[2]))
			{
				values.Add((joined, 'd', array3[2]));
				continue;
			}
			return false;
		}
		return SerializeKeyState(values) == state;
	}

	private static string EnableKeyState(Rule rule, string state)
	{
		Rule rule2 = rule;
		if (!TryKeyState(state, out bool present, out List<(string, char, string)> values))
		{
			return "unsupported";
		}
		if (rule2.Fields.Length == 0)
		{
			if (!present)
			{
				return "present";
			}
			return state;
		}
		values.RemoveAll(((string Name, char Kind, string Data) v) => v.Name.Equals(rule2.Fields[0], StringComparison.OrdinalIgnoreCase));
		values.Add((rule2.Fields[0], 'd', "0"));
		return SerializeKeyState(values);
	}

	internal static bool IsAbsent(Rule rule, string raw)
	{
		string a;
		string b;
		string a2;
		string b2;
		string a3;
		string b3;
		return rule.Shape switch
		{
			Shape.ViewsValue => TryPair("v1:", raw, out a, out b) && a == "absent" && b == "absent", 
			Shape.ViewsKey => TryPair("k1:", raw, out a2, out b2) && a2 == "absent" && b2 == "absent", 
			Shape.TwinKeys => TryPair("r1:", raw, out a3, out b3) && a3 == "absent" && b3 == "absent", 
			_ => raw == "absent", 
		};
	}

	internal static string CompositeState(string? value)
	{
		if (value == null)
		{
			return "absent";
		}
		List<string> list = new List<string>();
		string[] array = value.Split(';');
		foreach (string text in array)
		{
			int num = text.IndexOf('=');
			if (num >= 0 && text.Substring(0, num).Trim().Equals("SwapEffectUpgradeEnable", StringComparison.OrdinalIgnoreCase))
			{
				string text2 = text;
				int num2 = num + 1;
				list.Add(text2.Substring(num2, text2.Length - num2).Trim());
			}
		}
		if (list.Count == 0)
		{
			return "absent";
		}
		bool flag = list.Count == 1;
		if (flag)
		{
			string text3 = list[0];
			flag = ((text3 == "0" || text3 == "1") ? true : false);
		}
		if (!flag)
		{
			return "unsupported";
		}
		return list[0];
	}

	internal static string CompositeApply(string? value, string target)
	{
		List<string> list = new List<string>();
		if (!string.IsNullOrEmpty(value))
		{
			string[] array = value.Split(';');
			foreach (string text in array)
			{
				if (text.Length != 0)
				{
					int num = text.IndexOf('=');
					if (num < 0 || !text.Substring(0, num).Trim().Equals("SwapEffectUpgradeEnable", StringComparison.OrdinalIgnoreCase))
					{
						list.Add(text);
					}
				}
			}
		}
		if (target != "absent")
		{
			list.Add("SwapEffectUpgradeEnable=" + target);
		}
		if (list.Count != 0)
		{
			return string.Join(";", list) + ";";
		}
		return "";
	}

	private static RootSet OpenRoots(Rule rule)
	{
		if (rule.Hive == "HKLM")
		{
			return new RootSet(RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64), RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32), null);
		}
		if (rule.Hive == "HKU")
		{
			return new RootSet(RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64), null, RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64));
		}
		return new RootSet(RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64), null, null);
	}

	private static bool CanWriteRule(RootSet roots, Rule rule)
	{
		if (rule.Shape == Shape.ViewsValue)
		{
			if (roots.R32 != null && OpenWritable(roots.R64, rule.Path))
			{
				return OpenWritable(roots.R32, rule.Path);
			}
			return false;
		}
		if (rule.Shape == Shape.ViewsKey)
		{
			if (roots.R32 != null && ParentWritable(roots.R64, rule.Path))
			{
				return ParentWritable(roots.R32, rule.Path);
			}
			return false;
		}
		if (rule.Shape == Shape.TwinKeys)
		{
			if (roots.Hku != null && OpenWritable(roots.R64, rule.Path))
			{
				return OpenWritable(roots.Hku, ".DEFAULT\\" + rule.Path);
			}
			return false;
		}
		if (rule.CreateKeyIfMissing)
		{
			if (!OpenWritable(roots.R64, rule.Path))
			{
				return ParentWritable(roots.R64, rule.Path);
			}
			return true;
		}
		return OpenWritable(roots.R64, rule.Path);
	}

	private static bool OpenWritable(RegistryKey root, string path)
	{
		using RegistryKey? registryKey = root.OpenSubKey(path, writable: true);
		return registryKey != null;
	}

	private static bool ParentWritable(RegistryKey root, string path)
	{
		if (!SplitKeyPath(path, out string parent, out string _))
		{
			return false;
		}
		using RegistryKey? registryKey = root.OpenSubKey(parent, writable: true);
		if (registryKey == null)
		{
			return false;
		}
		using (root.OpenSubKey(path, writable: true))
		{
			return true;
		}
	}

	private static bool SplitKeyPath(string path, out string parent, out string leaf)
	{
		int num = path.LastIndexOf('\\');
		parent = ((num > 0) ? path.Substring(0, num) : "");
		object obj;
		if (num <= 0)
		{
			obj = "";
		}
		else
		{
			int num2 = num + 1;
			obj = path.Substring(num2, path.Length - num2);
		}
		leaf = (string)obj;
		return num > 0;
	}

	internal static string ReadRule(RegistryKey root, Rule rule)
	{
		return ReadRule(new RootSet(root, root, root), rule);
	}

	internal static string ReadRule(RootSet roots, Rule rule)
	{
		try
		{
			if (rule.Shape == Shape.ViewsValue)
			{
				return ReadViewsValue(roots, rule);
			}
			if (rule.Shape == Shape.ViewsKey)
			{
				return ReadViewsKey(roots, rule);
			}
			if (rule.Shape == Shape.TwinKeys)
			{
				return ReadTwin(roots, rule);
			}
			RegistryKey? key = roots.R64.OpenSubKey(rule.Path, writable: false);
			try
			{
				if (key == null)
				{
					return ((uint)(rule.Shape - 3) > 1u) ? "absent" : ((rule.Shape == Shape.Interface) ? "n1::" : "c1::");
				}
				switch (rule.Shape)
				{
				case Shape.Single:
				{
					if (rule.Kind == RegistryValueKind.String)
					{
						object? value = key.GetValue(rule.Fields[0], null, RegistryValueOptions.DoNotExpandEnvironmentNames);
						if (value == null)
						{
							return "absent";
						}
						if (key.GetValueKind(rule.Fields[0]) != RegistryValueKind.String || !(value is string { Length: <=1024 } text2))
						{
							return "unsupported";
						}
						return text2;
					}
					string text3 = ReadDword(key, rule.Fields[0]);
					return (text3 == "-") ? "absent" : text3;
				}
				case Shape.Multi:
				{
					string[] array = rule.Fields.Select((string f) => ReadDword(key, f)).ToArray();
					if (array.Any((string p) => p == "unsupported"))
					{
						return "unsupported";
					}
					return array.All((string p) => p == "-") ? "absent" : string.Join("|", array);
				}
				case Shape.Composite:
				{
					object? value2 = key.GetValue(rule.Fields[0], null, RegistryValueOptions.DoNotExpandEnvironmentNames);
					if (value2 == null)
					{
						return "absent";
					}
					if (key.GetValueKind(rule.Fields[0]) != RegistryValueKind.String || !(value2 is string value3))
					{
						return "unsupported";
					}
					return CompositeState(value3);
				}
				case Shape.Interface:
				{
					string[] array2 = key.GetSubKeyNames().OrderBy<string, string>((string n) => n, StringComparer.Ordinal).ToArray();
					string[] array3 = new string[array2.Length];
					string[] array4 = new string[array2.Length];
					for (int i = 0; i < array2.Length; i++)
					{
						using RegistryKey? registryKey2 = key.OpenSubKey(array2[i], writable: false);
						if (registryKey2 == null)
						{
							return "unsupported";
						}
						array3[i] = ReadDword(registryKey2, rule.Fields[0]);
						array4[i] = ReadDword(registryKey2, rule.Fields[1]);
						if (array3[i] == "unsupported" || array4[i] == "unsupported")
						{
							return "unsupported";
						}
					}
					return BuildInterface(array2, array3, array4);
				}
				case Shape.Monitor:
				{
					List<string> list = new List<string>();
					List<string> list2 = new List<string>();
					foreach (string item in key.GetSubKeyNames().OrderBy<string, string>((string n) => n, StringComparer.Ordinal))
					{
						using RegistryKey? registryKey = key.OpenSubKey(item, writable: false);
						if (registryKey != null && TryReadSupported(registryKey))
						{
							string text = ReadMonitor(registryKey);
							if (text == "unsupported")
							{
								return "unsupported";
							}
							list.Add(item);
							list2.Add(text);
						}
					}
					return BuildMonitor(list.ToArray(), list2.ToArray());
				}
				default:
					return "unsupported";
				}
			}
			finally
			{
				if (key != null)
				{
					((IDisposable)key).Dispose();
				}
			}
		}
		catch (UnauthorizedAccessException)
		{
			return "unsupported";
		}
		catch (SecurityException)
		{
			return "unsupported";
		}
		catch (IOException)
		{
			return "unsupported";
		}
	}

	private static string ReadDword(RegistryKey key, string field)
	{
		object? value = key.GetValue(field, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
		if (value == null)
		{
			return "-";
		}
		if (key.GetValueKind(field) != RegistryValueKind.DWord || !(value is int n))
		{
			return "unsupported";
		}
		return WindowsOptimizeCatalog.Number((uint)n);
	}

	private static bool TryReadSupported(RegistryKey key)
	{
		if (key.GetValue("AutoColorManagementSupported", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is int num && num == 1)
		{
			return key.GetValueKind("AutoColorManagementSupported") == RegistryValueKind.DWord;
		}
		return false;
	}

	private static string ReadMonitor(RegistryKey key)
	{
		object? value = key.GetValue("AutoColorManagementEnabled", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
		if (value == null)
		{
			return "-";
		}
		if (key.GetValueKind("AutoColorManagementEnabled") != RegistryValueKind.DWord || !(value is int num))
		{
			return "unsupported";
		}
		return num switch
		{
			0 => "0", 
			1 => "1", 
			_ => "unsupported", 
		};
	}

	private static string ReadViewsValue(RootSet roots, Rule rule)
	{
		if (roots.R32 == null)
		{
			return "unsupported";
		}
		string text = ReadViewValue(roots.R64, rule);
		string text2 = ReadViewValue(roots.R32, rule);
		if (!(text == "unsupported") && !(text2 == "unsupported"))
		{
			return Pair("v1:", text, text2);
		}
		return "unsupported";
	}

	private static string ReadViewValue(RegistryKey root, Rule rule)
	{
		try
		{
			using RegistryKey? registryKey = root.OpenSubKey(rule.Path, writable: false);
			if (registryKey == null)
			{
				return "absent";
			}
			object? value = registryKey.GetValue(rule.Fields[0], null, RegistryValueOptions.DoNotExpandEnvironmentNames);
			if (value == null)
			{
				return "absent";
			}
			if (registryKey.GetValueKind(rule.Fields[0]) != RegistryValueKind.DWord || !(value is int n))
			{
				return "unsupported";
			}
			return WindowsOptimizeCatalog.Number((uint)n);
		}
		catch (UnauthorizedAccessException)
		{
			return "unsupported";
		}
		catch (SecurityException)
		{
			return "unsupported";
		}
		catch (IOException)
		{
			return "unsupported";
		}
	}

	private static string ReadViewsKey(RootSet roots, Rule rule)
	{
		if (roots.R32 == null)
		{
			return "unsupported";
		}
		string text = ReadKeyState(roots.R64, rule);
		string text2 = ReadKeyState(roots.R32, rule);
		if (!(text == "unsupported") && !(text2 == "unsupported"))
		{
			return Pair("k1:", text, text2);
		}
		return "unsupported";
	}

	private static string ReadKeyState(RegistryKey root, Rule rule)
	{
		try
		{
			using RegistryKey? registryKey = root.OpenSubKey(rule.Path, writable: false);
			if (registryKey == null)
			{
				return "absent";
			}
			if (registryKey.SubKeyCount > 0)
			{
				return "unsupported";
			}
			string[] valueNames = registryKey.GetValueNames();
			if (valueNames.Length > 16)
			{
				return "unsupported";
			}
			List<(string, char, string)> list = new List<(string, char, string)>();
			string[] array = valueNames;
			foreach (string text in array)
			{
				if (text.Length > 255)
				{
					return "unsupported";
				}
				RegistryValueKind valueKind = registryKey.GetValueKind(text);
				object? value = registryKey.GetValue(text, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
				if (valueKind == RegistryValueKind.String && value is string { Length: <=4096 } text2)
				{
					list.Add((text, 's', text2));
					continue;
				}
				if (valueKind == RegistryValueKind.DWord && value is int n)
				{
					list.Add((text, 'd', WindowsOptimizeCatalog.Number((uint)n)));
					continue;
				}
				return "unsupported";
			}
			return SerializeKeyState(list);
		}
		catch (UnauthorizedAccessException)
		{
			return "unsupported";
		}
		catch (SecurityException)
		{
			return "unsupported";
		}
		catch (IOException)
		{
			return "unsupported";
		}
	}

	private static string ReadTwin(RootSet roots, Rule rule)
	{
		if (roots.Hku == null)
		{
			return "unsupported";
		}
		string text = ReadTwinState(roots.R64, rule.Path, rule.Fields[0]);
		string text2 = ReadTwinState(roots.Hku, ".DEFAULT\\" + rule.Path, rule.Fields[0]);
		if (!(text == "unsupported") && !(text2 == "unsupported"))
		{
			return Pair("r1:", text, text2);
		}
		return "unsupported";
	}

	private static string ReadTwinState(RegistryKey root, string path, string field)
	{
		try
		{
			using RegistryKey? registryKey = root.OpenSubKey(path, writable: false);
			if (registryKey == null)
			{
				return "absent";
			}
			object? value = registryKey.GetValue(field, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
			if (value == null)
			{
				return "absent";
			}
			if (registryKey.GetValueKind(field) != RegistryValueKind.String || !(value is string { Length: <=1024 } text))
			{
				return "unsupported";
			}
			return "=" + text;
		}
		catch (UnauthorizedAccessException)
		{
			return "unsupported";
		}
		catch (SecurityException)
		{
			return "unsupported";
		}
		catch (IOException)
		{
			return "unsupported";
		}
	}

	internal static bool WriteRule(RegistryKey root, Rule rule, string expected, string target)
	{
		return WriteRule(new RootSet(root, root, root), rule, expected, target);
	}

	internal static bool WriteRule(RootSet roots, Rule rule, string expected, string target)
	{
		Rule rule2 = rule;
		if (!Rules.Any((Rule r) => (object)r == rule2) || expected == target || !AcceptsOriginal(rule2, expected) || !AcceptsOriginal(rule2, target))
		{
			return false;
		}
		if (ReadRule(roots, rule2) != expected)
		{
			return false;
		}
		bool flag = (uint)(rule2.Shape - 5) <= 2u;
		if (flag)
		{
			if (rule2.Shape == Shape.ViewsValue)
			{
				if (!TryPair("v1:", target, out string a, out string b) || roots.R32 == null)
				{
					return false;
				}
				if (!WriteViewValue(roots.R64, rule2, a) || !WriteViewValue(roots.R32, rule2, b))
				{
					return false;
				}
			}
			else if (rule2.Shape == Shape.ViewsKey)
			{
				if (!TryPair("k1:", target, out string a2, out string b2) || roots.R32 == null)
				{
					return false;
				}
				if (!WriteKeyState(roots.R64, rule2, a2) || !WriteKeyState(roots.R32, rule2, b2))
				{
					return false;
				}
			}
			else
			{
				if (!TryPair("r1:", target, out string a3, out string b3) || roots.Hku == null)
				{
					return false;
				}
				if (!WriteTwinState(roots.R64, rule2.Path, rule2.Fields[0], a3) || !WriteTwinState(roots.Hku, ".DEFAULT\\" + rule2.Path, rule2.Fields[0], b3))
				{
					return false;
				}
			}
			return ReadRule(roots, rule2) == target;
		}
		bool isLiveShortcutArrow = rule2.Id == "explorer.shortcut-arrow" && string.Equals(roots.R64.Name, "HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase);
		if (isLiveShortcutArrow && string.Equals(target, "C:\\Windows\\blank.ico", StringComparison.OrdinalIgnoreCase) && !EnsureTransparentBlankIco(target))
		{
			return false;
		}
		using (RegistryKey? registryKey = roots.R64.OpenSubKey(rule2.Path, writable: true) ?? ((rule2.CreateKeyIfMissing && rule2.Shape == Shape.Single && target != "absent") ? roots.R64.CreateSubKey(rule2.Path, writable: true) : null))
		{
			if (registryKey == null)
			{
				flag = false;
			}
			else
			{
				string[] values;
				switch (rule2.Shape)
				{
				case Shape.Single:
					if (rule2.Kind == RegistryValueKind.String)
					{
						if (target == "absent")
						{
							registryKey.DeleteValue(rule2.Fields[0], throwOnMissingValue: false);
						}
						else
						{
							registryKey.SetValue(rule2.Fields[0], target, RegistryValueKind.String);
						}
					}
					else
					{
						WriteDword(registryKey, rule2.Fields[0], target);
					}
					break;
				case Shape.Multi:
				{
					string[] array = ((target == "absent") ? Enumerable.Repeat("-", rule2.Fields.Length).ToArray() : target.Split('|'));
					for (int k = 0; k < rule2.Fields.Length; k++)
					{
						WriteDword(registryKey, rule2.Fields[k], array[k]);
					}
					break;
				}
				case Shape.Composite:
				{
					object? value = registryKey.GetValue(rule2.Fields[0], null, RegistryValueOptions.DoNotExpandEnvironmentNames);
					if (value == null || registryKey.GetValueKind(rule2.Fields[0]) == RegistryValueKind.String)
					{
						string text = CompositeApply(value as string, target);
						if (text.Length == 0)
						{
							registryKey.DeleteValue(rule2.Fields[0], throwOnMissingValue: false);
						}
						else
						{
							registryKey.SetValue(rule2.Fields[0], text, RegistryValueKind.String);
						}
						break;
					}
					flag = false;
					goto end_IL_020d;
				}
				case Shape.Interface:
				{
					if (!TryInterface(expected, out string[] names3, out string[] _, out values) || !TryInterface(target, out string[] names4, out string[] ack2, out string[] nodelay))
					{
						flag = false;
					}
					else
					{
						if (names3.SequenceEqual<string>(names4, StringComparer.Ordinal))
						{
							for (int j = 0; j < names4.Length; j++)
							{
								using (RegistryKey? registryKey3 = registryKey.OpenSubKey(names4[j], writable: true))
								{
									if (registryKey3 != null)
									{
										WriteDword(registryKey3, rule2.Fields[0], ack2[j]);
										WriteDword(registryKey3, rule2.Fields[1], nodelay[j]);
										continue;
									}
									flag = false;
								}
								goto end_IL_020d;
							}
							break;
						}
						flag = false;
					}
					goto end_IL_020d;
				}
				case Shape.Monitor:
				{
					if (!TryMonitor(expected, out string[] names, out values) || !TryMonitor(target, out string[] names2, out string[] values2))
					{
						flag = false;
					}
					else
					{
						if (names.SequenceEqual<string>(names2, StringComparer.Ordinal))
						{
							for (int i = 0; i < names2.Length; i++)
							{
								using (RegistryKey? registryKey2 = registryKey.OpenSubKey(names2[i], writable: true))
								{
									if (registryKey2 != null)
									{
										if (values2[i] == "-")
										{
											registryKey2.DeleteValue(rule2.Fields[0], throwOnMissingValue: false);
										}
										else
										{
											registryKey2.SetValue(rule2.Fields[0], (values2[i] == "1") ? 1 : 0, RegistryValueKind.DWord);
										}
										continue;
									}
									flag = false;
								}
								goto end_IL_020d;
							}
							break;
						}
						flag = false;
					}
					goto end_IL_020d;
				}
				default:
					flag = false;
					goto end_IL_020d;
				}
				flag = ReadRule(roots, rule2) == target;
			}
			end_IL_020d:;
		}
		if (flag && isLiveShortcutArrow)
		{
			NotifyShellIconAssocChanged();
		}
		return flag;
	}

	private static bool WriteViewValue(RegistryKey root, Rule rule, string state)
	{
		using RegistryKey? registryKey = root.OpenSubKey(rule.Path, writable: true);
		if (registryKey == null)
		{
			return false;
		}
		if (state == "absent")
		{
			registryKey.DeleteValue(rule.Fields[0], throwOnMissingValue: false);
		}
		else
		{
			registryKey.SetValue(rule.Fields[0], (int)uint.Parse(state, CultureInfo.InvariantCulture), RegistryValueKind.DWord);
		}
		return true;
	}

	private static bool WriteKeyState(RegistryKey root, Rule rule, string state)
	{
		if (!TryKeyState(state, out bool present, out List<(string, char, string)> values))
		{
			return false;
		}
		if (!present)
		{
			if (!SplitKeyPath(rule.Path, out string parent, out string leaf))
			{
				return false;
			}
			using RegistryKey? registryKey = root.OpenSubKey(parent, writable: true);
			if (registryKey == null)
			{
				return false;
			}
			registryKey.DeleteSubKey(leaf, throwOnMissingSubKey: false);
			return true;
		}
		if (state == "present")
		{
			using RegistryKey? registryKey2 = root.OpenSubKey(rule.Path, writable: false);
			if (registryKey2 != null)
			{
				return true;
			}
		}
		using RegistryKey registryKey3 = root.CreateSubKey(rule.Path, writable: true);
		if (registryKey3 == null)
		{
			return false;
		}
		if (state == "present")
		{
			return true;
		}
		HashSet<string> hashSet = new HashSet<string>(values.Select<(string, char, string), string>(((string Name, char Kind, string Data) v) => v.Name), StringComparer.OrdinalIgnoreCase);
		string[] valueNames = registryKey3.GetValueNames();
		foreach (string text in valueNames)
		{
			if (!hashSet.Contains(text))
			{
				registryKey3.DeleteValue(text, throwOnMissingValue: false);
			}
		}
		foreach (var item in values)
		{
			if (item.Item2 == 's')
			{
				registryKey3.SetValue(item.Item1, item.Item3, RegistryValueKind.String);
			}
			else
			{
				registryKey3.SetValue(item.Item1, (int)uint.Parse(item.Item3, CultureInfo.InvariantCulture), RegistryValueKind.DWord);
			}
		}
		return true;
	}

	private static bool WriteTwinState(RegistryKey root, string path, string field, string state)
	{
		using RegistryKey? registryKey = root.OpenSubKey(path, writable: true);
		if (registryKey == null)
		{
			return false;
		}
		if (state == "absent")
		{
			registryKey.DeleteValue(field, throwOnMissingValue: false);
		}
		else
		{
			registryKey.SetValue(field, state.Substring(1, state.Length - 1), RegistryValueKind.String);
		}
		return true;
	}

	private static void WriteDword(RegistryKey key, string field, string value)
	{
		if (value == "-")
		{
			key.DeleteValue(field, throwOnMissingValue: false);
		}
		else
		{
			key.SetValue(field, (int)uint.Parse(value, CultureInfo.InvariantCulture), RegistryValueKind.DWord);
		}
	}

	internal static byte[] BuildTransparentIco32()
	{
		byte[] ico = new byte[4286];
		// ICONDIR (6 bytes)
		ico[2] = 1; // image type: icon
		ico[4] = 1; // image count: 1
		// ICONDIRENTRY (16 bytes)
		ico[6] = 32; // width
		ico[7] = 32; // height
		ico[10] = 1; // color planes
		ico[12] = 32; // bits per pixel
		ico[14] = 0xA8; // bytesInRes = 4264 (0x000010A8)
		ico[15] = 0x10;
		ico[18] = 0x16; // imageOffset = 22 (0x00000016)
		// BITMAPINFOHEADER (40 bytes)
		ico[22] = 40; // biSize = 40
		ico[26] = 32; // biWidth = 32
		ico[30] = 64; // biHeight = 64 (XOR + AND)
		ico[34] = 1; // biPlanes = 1
		ico[36] = 32; // biBitCount = 32
		ico[42] = 0x80; // biSizeImage = 4224 (0x00001080)
		ico[43] = 0x10;
		// XOR pixel data (bytes 62..4157) remains 0x00 (fully transparent)
		// AND mask (bytes 4158..4285) set to 0xFF (fully transparent)
		Array.Fill(ico, (byte)0xFF, 4158, 128);
		return ico;
	}

	internal static bool EnsureTransparentBlankIco(string path)
	{
		try
		{
			if (File.Exists(path) && new FileInfo(path).Length > 0)
			{
				return true;
			}
			string? dir = Path.GetDirectoryName(path);
			if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
			{
				Directory.CreateDirectory(dir);
			}
			File.WriteAllBytes(path, BuildTransparentIco32());
			return File.Exists(path) && new FileInfo(path).Length > 0;
		}
		catch (UnauthorizedAccessException)
		{
			return false;
		}
		catch (SecurityException)
		{
			return false;
		}
		catch (IOException)
		{
			return false;
		}
	}

	private static void NotifyShellIconAssocChanged()
	{
		try
		{
			SHChangeNotify(0x08000000u, 0x0000u, IntPtr.Zero, IntPtr.Zero);
		}
		catch
		{
		}
	}

	[DllImport("shell32.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

	[DllImport("ntdll.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int RtlGetVersion(ref VersionInfo version);
}
