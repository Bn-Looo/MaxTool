using System;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MaxTool.Core.Models;
using Microsoft.Win32;

namespace MaxTool.App.Services;

public sealed class StoreAppDef
{
	public string Id { get; init; } = string.Empty;

	public string Name { get; init; } = string.Empty;

	public string Cat { get; init; } = "tools";

	public string Version { get; init; } = "最新版";

	public string Size { get; init; } = "按源获取";

	public string Source { get; init; } = "winget";

	public string WingetId { get; init; } = string.Empty;

	public string DirectUrl { get; init; } = string.Empty;

	// Only first-party, version-specific release metadata can populate this pin.
	public string PackageSha256 { get; init; } = string.Empty;

	public string DynamicPageUrl { get; init; } = string.Empty;

	public string DynamicLinkRegex { get; init; } = string.Empty;

	public string Referer { get; init; } = string.Empty;

	public string SilentArgs { get; init; } = "/S";

	public bool InteractiveOnly { get; init; }

	public string OfficialUrl { get; init; } = string.Empty;

	public string Abbr { get; init; } = "AP";

	public string Color { get; init; } = "linear-gradient(135deg,#0d9488,#2563eb)";

	public string Desc { get; init; } = string.Empty;

	public string[] MatchKeys { get; init; } = Array.Empty<string>();

	public bool IsCustom { get; init; }
}

public sealed class StoreQueueItem
{
	[System.Text.Json.Serialization.JsonIgnore]
    internal StoreAppDef? QueuedDefinition { get; init; }
    public string TaskId { get; init; } = Guid.NewGuid().ToString("N");

	public string Id { get; set; } = string.Empty;

	public string Name { get; set; } = string.Empty;

	public string Mode { get; set; } = "silent";

	public string DownloadDir { get; init; } = "";

	public bool InstalledByTask { get; set; }

	public string Status { get; set; } = "queued";

	public int Progress { get; set; }

	public string Speed { get; set; } = string.Empty;

	public string PhaseText { get; set; } = "排队等待中";

	public string FilePath { get; set; } = string.Empty;

	public string Error { get; set; } = string.Empty;

	public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
}

public sealed class AppDownloadService
{
	private const string DefaultUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

	private static readonly string[] MirrorPrefixes = new[]
	{
		"https://gh-proxy.com/",
		"https://ghproxy.net/",
		"https://ghfast.top/",
		string.Empty
	};

	private static readonly HttpClient SharedHttp = new HttpClient
	{
		Timeout = TimeSpan.FromMinutes(10)
	};

	private static readonly HttpClient DynamicProbeHttp = new HttpClient
	{
		Timeout = TimeSpan.FromSeconds(12)
	};

	private static readonly IReadOnlyList<StoreAppDef> BuiltInApps = new List<StoreAppDef>
	{
		// 驱动硬件 (6) — 全部 InteractiveOnly，下载后自动拉起官方图形安装向导
		new StoreAppDef
		{
			Id = "amd_gpu",
			Name = "AMD 显卡驱动 (Adrenalin)",
			Cat = "drivers",
			Version = "官方最新",
			Size = "约 46 MB 引导",
			Source = "official",
			DynamicPageUrl = "https://www.amd.com/en/support/download/drivers.html",
			DynamicLinkRegex = @"https://drivers\.amd\.com/[^\s""'<>]+minimalsetup[^\s""'<>]+\.exe",
			DirectUrl = "https://drivers.amd.com/drivers/installer/26.20/whql/amd-software-adrenalin-edition-26.12.1-minimalsetup-261214_web.exe",
			Referer = "https://www.amd.com/",
			InteractiveOnly = true,
			OfficialUrl = "https://www.amd.com/zh-cn/support/download/drivers.html",
			Abbr = "AM",
			Color = "linear-gradient(135deg,#dc2626,#991b1b)",
			Desc = "AMD 官方自动检测安装器，识别核显/独显下最新正式版（不黑屏强装）。",
			MatchKeys = new[] { "amd software", "amd install manager" }
		},
		new StoreAppDef
		{
			Id = "amd_chipset",
			Name = "AMD 芯片组驱动",
			Cat = "drivers",
			Version = "官方最新",
			Size = "约 72 MB",
			Source = "official",
			DynamicPageUrl = "https://www.amd.com/en/support/downloads/drivers.html/chipsets/am5/x870e.html",
			DynamicLinkRegex = @"https://drivers\.amd\.com/[^\s""'<>]+chipset[^\s""'<>]+\.exe",
			DirectUrl = "https://drivers.amd.com/drivers/amd_chipset_software_8.11.26.148.exe",
			Referer = "https://www.amd.com/",
			InteractiveOnly = true,
			OfficialUrl = "https://www.amd.com/zh-cn/support/download/drivers.html",
			Abbr = "CS",
			Color = "linear-gradient(135deg,#b91c1c,#450a0a)",
			Desc = "AMD 平台省电、电源管理与多核调度必备官方芯片组包。",
			MatchKeys = new[] { "amd chipset software", "amd_chipset_drivers" }
		},
		new StoreAppDef
		{
			Id = "nvidia_app",
			Name = "NVIDIA App",
			Cat = "drivers",
			Version = "官方最新",
			Size = "约 160 MB",
			Source = "official",
			DynamicPageUrl = "https://www.nvidia.com/en-us/software/nvidia-app/",
			DynamicLinkRegex = @"https://us\.download\.nvidia\.com/[^\s""'<>]+NVIDIA_app[^\s""'<>]+x64\.exe",
			DirectUrl = "https://us.download.nvidia.com/nvapp/client/11.0.9.603/x64/NVIDIA_app_v11.0.9.603_x64.exe",
			WingetId = "XP8CLZL93F5Z4P",
			InteractiveOnly = true,
			OfficialUrl = "https://www.nvidia.cn/software/nvidia-app/",
			Abbr = "NV",
			Color = "linear-gradient(135deg,#65a30d,#3f6212)",
			Desc = "外接 NVIDIA 显卡坞驱动更新、录屏与游戏优化官方控制台。",
			MatchKeys = new[] { "nvidia app" }
		},
		new StoreAppDef
		{
			Id = "ddu",
			Name = "DDU 显卡驱动清理",
			Cat = "drivers",
			Version = "18.1.5.3",
			Size = "约 2 MB",
			Source = "official",
			DirectUrl = "https://www.wagnardsoft.com/DDU/download/DDU%20v18.1.5.3_setup.exe",
			WingetId = "Wagnardsoft.DisplayDriverUninstaller",
			InteractiveOnly = true,
			OfficialUrl = "https://www.wagnardsoft.com/display-driver-uninstaller-ddu-",
			Abbr = "DD",
			Color = "linear-gradient(135deg,#475569,#1e293b)",
			Desc = "安全模式下彻底卸载残留显卡驱动，换驱动或排查黑屏必备。",
			MatchKeys = new[] { "display driver uninstaller" }
		},
		new StoreAppDef
		{
			Id = "tbtool",
			Name = "图吧工具箱",
			Cat = "drivers",
			Version = "2026.08",
			Size = "约 207 MB",
			Source = "official",
			DynamicPageUrl = "https://www.tbtool.cn/download/",
			DynamicLinkRegex = @"https://[^\s""'<>]*tualatin\.club/[^\s""'<>]+\.exe",
			DirectUrl = "https://apac.tualatin.club/%E5%9B%BE%E5%90%A7%E5%B7%A5%E5%85%B7%E7%AE%B1202608%E5%AE%89%E8%A3%85%E5%8C%85.exe",
			InteractiveOnly = true,
			OfficialUrl = "https://www.tbtool.cn/download/",
			Abbr = "TB",
			Color = "linear-gradient(135deg,#0284c7,#0f766e)",
			Desc = "装机与验机神器，集成 CPU/显卡/内存/硬盘/烤机全套检测工具。",
			MatchKeys = new[] { "图吧工具箱", "tbtool" }
		},
		new StoreAppDef
		{
			Id = "flydigi",
			Name = "飞智空间站 4.0",
			Cat = "drivers",
			Version = "4.2.3.1",
			Size = "按源获取",
			Source = "official",
			DirectUrl = "https://tencent-android.cdn.flydigi.com/PC/SpaceStation4.0/Flydigi%20Space%20Station_setup_4.2.3.1.exe",
			WingetId = "Flydigi.FlydigiSpaceStation",
			InteractiveOnly = true,
			OfficialUrl = "https://www.flydigi.com/index/down",
			Abbr = "FD",
			Color = "linear-gradient(135deg,#2563eb,#06b6d4)",
			Desc = "飞智手柄官方驱动与按键/摇杆/宏配置工具。",
			MatchKeys = new[] { "flydigi space station", "飞智空间站" }
		},

		// 游戏平台 (11)
		new StoreAppDef { Id = "steam", Name = "Steam", Cat = "gaming", Version = "最新版", Size = "约 2.3 MB", Source = "official", DirectUrl = "https://cdn.fastly.steamstatic.com/client/installer/SteamSetup.exe", WingetId = "Valve.Steam", OfficialUrl = "https://store.steampowered.com", Abbr = "ST", Color = "linear-gradient(135deg,#1b2838,#2a475e)", Desc = "全球最大 PC 游戏商店，支持手柄与大屏模式。", MatchKeys = new[] { "steam" } },
		new StoreAppDef { Id = "epic", Name = "Epic Games", Cat = "gaming", Version = "最新版", Size = "约 252 MB", Source = "official", DirectUrl = "https://launcher-public-service-prod06.ol.epicgames.com/launcher/api/installer/download/EpicGamesLauncherInstaller.msi", WingetId = "EpicGames.EpicGamesLauncher", OfficialUrl = "https://store.epicgames.com", Abbr = "EP", Color = "linear-gradient(135deg,#2b2f36,#4b5563)", Desc = "每周免费领游戏，虚幻引擎商店客户端。", MatchKeys = new[] { "epic games launcher", "epic games" } },
		new StoreAppDef { Id = "battlenet", Name = "Battle.net 战网", Cat = "gaming", Version = "最新版", Size = "约 4.5 MB", Source = "official", DirectUrl = "https://downloader.battle.net/download/getInstaller?os=win&installer=Battle.net-Setup.exe", WingetId = "Blizzard.BattleNet", OfficialUrl = "https://download.battle.net", Abbr = "BN", Color = "linear-gradient(135deg,#1d4ed8,#0f172a)", Desc = "暴雪战网启动器，管理暗黑、守望与魔兽。", MatchKeys = new[] { "battle.net", "暴雪战网" } },
		new StoreAppDef { Id = "gog", Name = "GOG Galaxy", Cat = "gaming", Version = "2.0", Size = "约 25 MB", Source = "official", DirectUrl = "https://webinstallers.gog-statics.com/download/GOG_Galaxy_2.0.exe", WingetId = "GOG.Galaxy", OfficialUrl = "https://www.gog.com/galaxy", Abbr = "GG", Color = "linear-gradient(135deg,#6d28d9,#4c1d95)", Desc = "DRM-Free 游戏平台，统一管理多库游戏与成就。", MatchKeys = new[] { "gog galaxy" } },
		new StoreAppDef { Id = "wegame", Name = "WeGame", Cat = "gaming", Version = "官方版", Size = "按源获取", Source = "winget", WingetId = "XP8LZ3XFW0JQLZ", OfficialUrl = "https://www.wegame.com.cn", Abbr = "WG", Color = "linear-gradient(135deg,#d97706,#ea580c)", Desc = "腾讯游戏平台（走 winget 微软商店源，失败开官网）。", MatchKeys = new[] { "wegame" } },
		new StoreAppDef { Id = "playnite", Name = "Playnite", Cat = "gaming", Version = "10.67", Size = "约 58 MB", Source = "github", DirectUrl = "https://github.com/JosefNemec/Playnite/releases/download/10.67/Playnite1067.exe", WingetId = "Playnite.Playnite", OfficialUrl = "https://playnite.link", Abbr = "PN", Color = "linear-gradient(135deg,#0284c7,#4f46e5)", Desc = "把多个平台游戏整合到一个大屏库，手柄友好。", MatchKeys = new[] { "playnite" } },
		new StoreAppDef { Id = "uu", Name = "UU 加速器", Cat = "gaming", Version = "官方版", Size = "按源获取", Source = "official", OfficialUrl = "https://uu.163.com", Abbr = "UU", Color = "linear-gradient(135deg,#059669,#0d9488)", Desc = "游戏联机与商店下载网络加速（直链受限，点击直达官网）。", MatchKeys = new[] { "uu加速器", "netease uu", "uu accelerator" } },
		new StoreAppDef { Id = "watttoolkit", Name = "WattToolkit (Steam++)", Cat = "gaming", Version = "3.4.0", Size = "约 68 MB", Source = "github", DirectUrl = "https://github.com/BeyondDimension/SteamTools/releases/download/3.4.0/Steam%2B%2B_v3.4.0_win_x64_aot.exe", OfficialUrl = "https://steampp.net", Abbr = "WT", Color = "linear-gradient(135deg,#0ea5e9,#2563eb)", Desc = "开源免费 Steam 社区/商店加速与令牌工具。", MatchKeys = new[] { "watt toolkit", "steam++" } },
		new StoreAppDef { Id = "ea_app", Name = "EA App", Cat = "gaming", Version = "13.x", Size = "约 200 MB", Source = "official", DirectUrl = "https://origin-a.akamaihd.net/EA-Desktop-Client-Download/installer-releases/EAappInstaller-13.847.2.6362-17256488.exe", WingetId = "ElectronicArts.EADesktop", OfficialUrl = "https://www.ea.com/ea-app", Abbr = "EA", Color = "linear-gradient(135deg,#1e293b,#dc2626)", Desc = "EA 官方游戏平台，运行战地、Apex 与双人成行等。", MatchKeys = new[] { "ea app" } },
		new StoreAppDef { Id = "ubisoft", Name = "Ubisoft Connect", Cat = "gaming", Version = "最新版", Size = "约 230 MB", Source = "official", DirectUrl = "https://static3.cdn.ubi.com/orbit/launcher_installer/UbisoftConnectInstaller.exe", WingetId = "Ubisoft.Connect", OfficialUrl = "https://www.ubisoft.com/ubisoft-connect", Abbr = "UB", Color = "linear-gradient(135deg,#0284c7,#1e3a8a)", Desc = "育碧官方启动器，管理刺客信条、孤岛惊魂与彩虹六号。", MatchKeys = new[] { "ubisoft connect" } },
		new StoreAppDef { Id = "heroic", Name = "Heroic 启动器", Cat = "gaming", Version = "2.22.4", Size = "约 130 MB", Source = "github", DirectUrl = "https://github.com/Heroic-Games-Launcher/HeroicGamesLauncher/releases/download/v2.22.4/Heroic-2.22.4-Setup-x64.exe", WingetId = "HeroicGamesLauncher.HeroicGamesLauncher", OfficialUrl = "https://heroicgameslauncher.com", Abbr = "HR", Color = "linear-gradient(135deg,#0d9488,#0284c7)", Desc = "开源多平台启动器，统一管理 Epic / GOG / Amazon 游戏。", MatchKeys = new[] { "heroic" } },

		// 常用工具 (29)
		new StoreAppDef { Id = "7zip", Name = "7-Zip", Cat = "tools", Version = "24.09", Size = "1.6 MB", Source = "official", DirectUrl = "https://www.7-zip.org/a/7z2409-x64.exe", WingetId = "7zip.7zip", OfficialUrl = "https://www.7-zip.org", Abbr = "7Z", Color = "linear-gradient(135deg,#334155,#0f172a)", Desc = "开源免费解压缩工具，零广告无弹窗。", MatchKeys = new[] { "7-zip" } },
		new StoreAppDef { Id = "everything", Name = "Everything", Cat = "tools", Version = "1.4.1", Size = "1.9 MB", Source = "official", DirectUrl = "https://www.voidtools.com/Everything-1.4.1.1032.x64-Setup.exe", WingetId = "voidtools.Everything", OfficialUrl = "https://www.voidtools.com", Abbr = "EV", Color = "linear-gradient(135deg,#ea580c,#b45309)", Desc = "毫秒级秒搜硬盘文件，几乎不占内存。", MatchKeys = new[] { "everything" } },
		new StoreAppDef { Id = "geek", Name = "Geek Uninstaller", Cat = "tools", Version = "1.5.2", Size = "4.6 MB", Source = "official", DirectUrl = "https://geekuninstaller.com/geek.zip", WingetId = "GeekUninstaller.GeekUninstaller", OfficialUrl = "https://geekuninstaller.com", Abbr = "GK", Color = "linear-gradient(135deg,#0f766e,#115e59)", Desc = "单文件绿色包，干净卸载软件并清理残留注册表。", MatchKeys = new[] { "geek uninstaller" } },
		new StoreAppDef { Id = "snipaste", Name = "Snipaste", Cat = "tools", Version = "2.11.3", Size = "约 16 MB", Source = "official", DirectUrl = "https://download.snipaste.com/archives/Snipaste-2.11.3-x64.zip", WingetId = "liule.Snipaste", OfficialUrl = "https://www.snipaste.com", Abbr = "SN", Color = "linear-gradient(135deg,#0284c7,#0369a1)", Desc = "轻巧无广告截图贴图神器，日常办公与查资料必备（压缩包）。", MatchKeys = new[] { "snipaste" } },
		new StoreAppDef { Id = "localsend", Name = "LocalSend", Cat = "tools", Version = "1.19.1", Size = "约 14 MB", Source = "github", DirectUrl = "https://github.com/localsend/localsend/releases/download/v1.19.1/LocalSend-1.19.1-windows-x86-64.exe", WingetId = "LocalSend.LocalSend", OfficialUrl = "https://localsend.org", Abbr = "LS", Color = "linear-gradient(135deg,#0d9488,#059669)", Desc = "开源局域网互传文件，手机与电脑免流量快传。", MatchKeys = new[] { "localsend" } },
		new StoreAppDef { Id = "wiztree", Name = "WizTree", Cat = "tools", Version = "4.35", Size = "约 5 MB", Source = "official", DirectUrl = "https://diskanalyzer.com/files/wiztree_4_35_setup.exe", SilentArgs = "/VERYSILENT /NORESTART", WingetId = "AntibodySoftware.WizTree", OfficialUrl = "https://diskanalyzer.com", Abbr = "WZ", Color = "linear-gradient(135deg,#ca8a04,#b45309)", Desc = "秒扫硬盘大文件占用可视化，轻松清理磁盘腾空间。", MatchKeys = new[] { "wiztree" } },
		new StoreAppDef { Id = "potplayer", Name = "PotPlayer", Cat = "tools", Version = "最新版", Size = "约 38 MB", Source = "official", DirectUrl = "https://t1.daumcdn.net/potplayer/PotPlayer/Version/Latest/PotPlayerSetup64.exe", WingetId = "Daum.PotPlayer", OfficialUrl = "https://potplayer.daum.net", Abbr = "PP", Color = "linear-gradient(135deg,#ca8a04,#a16207)", Desc = "轻量本地视频播放器，硬解 4K/HDR 流畅。", MatchKeys = new[] { "potplayer" } },
		new StoreAppDef { Id = "moonlight", Name = "Moonlight", Cat = "tools", Version = "6.2.0", Size = "约 42 MB", Source = "github", DirectUrl = "https://github.com/moonlight-stream/moonlight-qt/releases/download/v6.2.0/MoonlightSetup-6.2.0.exe", WingetId = "MoonlightGameStreamingProject.Moonlight", OfficialUrl = "https://moonlight-stream.org", Abbr = "ML", Color = "linear-gradient(135deg,#2563eb,#1e40af)", Desc = "低延迟远程串流电脑游戏到其他设备游玩。", MatchKeys = new[] { "moonlight game streaming", "moonlight" } },
		new StoreAppDef { Id = "sunshine", Name = "Sunshine", Cat = "tools", Version = "最新版", Size = "约 35 MB", Source = "github", DirectUrl = "https://github.com/LizardByte/Sunshine/releases/download/v2026.914.233613/Sunshine-Windows-AMD64-installer.msi", WingetId = "LizardByte.Sunshine", OfficialUrl = "https://app.lizardbyte.dev/Sunshine/", Abbr = "SS", Color = "linear-gradient(135deg,#f59e0b,#d97706)", Desc = "开源串流服务端，搭配 Moonlight 低延迟远程玩。", MatchKeys = new[] { "sunshine" } },
		new StoreAppDef { Id = "obs", Name = "OBS Studio", Cat = "tools", Version = "33.0.3", Size = "约 140 MB", Source = "github", DirectUrl = "https://github.com/obsproject/obs-studio/releases/download/33.0.3/OBS-Studio-33.0.3-Windows-x64-Installer.exe", WingetId = "OBSProject.OBSStudio", OfficialUrl = "https://obsproject.com", Abbr = "OB", Color = "linear-gradient(135deg,#374151,#111827)", Desc = "开源录屏与推流工具，支持显卡硬件编码。", MatchKeys = new[] { "obs studio" } },
		new StoreAppDef { Id = "hwinfo", Name = "HWiNFO64", Cat = "tools", Version = "8.70", Size = "约 15 MB", Source = "official", DirectUrl = "https://www.sac.sk/download/utildiag/hwi_870x.exe", SilentArgs = "/VERYSILENT /NORESTART", WingetId = "REALiX.HWiNFO", OfficialUrl = "https://www.hwinfo.com", Abbr = "HW", Color = "linear-gradient(135deg,#0369a1,#0c4a6e)", Desc = "专业传感器监控，查功耗、温度与降频细节。", MatchKeys = new[] { "hwinfo" } },
		new StoreAppDef { Id = "fdm", Name = "Free Download Manager", Cat = "tools", Version = "6.x", Size = "约 52 MB", Source = "official", DirectUrl = "https://files2.freedownloadmanager.org/6/latest/fdm_x64_setup.exe", SilentArgs = "/VERYSILENT /NORESTART", WingetId = "SoftDeluxe.FreeDownloadManager", OfficialUrl = "https://www.freedownloadmanager.org", Abbr = "DM", Color = "linear-gradient(135deg,#0ea5e9,#0369a1)", Desc = "免费无广告多线程下载神器，支持 BT 与断点续传。", MatchKeys = new[] { "free download manager" } },
		new StoreAppDef { Id = "todesk", Name = "ToDesk 远程桌面", Cat = "tools", Version = "最新版", Size = "约 158 MB", Source = "official", DirectUrl = "https://dl.todesk.com/windows/ToDesk_Setup.exe", WingetId = "Youqu.ToDesk", OfficialUrl = "https://www.todesk.com", Abbr = "TD", Color = "linear-gradient(135deg,#0284c7,#2563eb)", Desc = "国内流畅低延迟远程控制，出门远程连家机方便。", MatchKeys = new[] { "todesk" } },
		new StoreAppDef { Id = "afterburner", Name = "MSI Afterburner", Cat = "tools", Version = "4.6.6", Size = "约 55 MB", Source = "official", DirectUrl = "https://ftp.nluug.nl/pub/games/PC/guru3d/afterburner/[Guru3D]-MSIAfterburnerSetup466Build16757.zip", WingetId = "Guru3D.Afterburner", OfficialUrl = "https://www.msi.com/Landing/afterburner", Abbr = "AB", Color = "linear-gradient(135deg,#dc2626,#7f1d1d)", Desc = "经典显卡超频与帧率监控搭档（压缩包）。", MatchKeys = new[] { "msi afterburner" } },
		new StoreAppDef { Id = "cpuz", Name = "CPU-Z 中文版", Cat = "tools", Version = "3.02.1", Size = "约 3 MB", Source = "official", DirectUrl = "https://download.cpuid.com/cpu-z/cpu-z_3.02.1-cn.exe", SilentArgs = "/VERYSILENT /NORESTART", WingetId = "CPUID.CPU-Z", OfficialUrl = "https://www.cpuid.com/softwares/cpu-z.html", Abbr = "CZ", Color = "linear-gradient(135deg,#7c3aed,#5b21b6)", Desc = "轻量查看处理器、内存时序与主板参数，自带跑分。", MatchKeys = new[] { "cpuid cpu-z", "cpu-z" } },
		new StoreAppDef { Id = "gpuz", Name = "GPU-Z", Cat = "tools", Version = "2.72.0", Size = "约 10 MB", Source = "official", DirectUrl = "https://us1-dl.techpowerup.com/files/GPU-Z.2.72.0.exe", InteractiveOnly = true, WingetId = "TechPowerUp.GPU-Z", OfficialUrl = "https://www.techpowerup.com/gpuz/", Abbr = "GZ", Color = "linear-gradient(135deg,#dc2626,#b91c1c)", Desc = "专业显卡信息检测工具，查看频率/显存/传感器与总线。", MatchKeys = new[] { "gpu-z" } },
		new StoreAppDef { Id = "cdi", Name = "CrystalDiskInfo", Cat = "tools", Version = "9.9.5", Size = "约 8 MB", Source = "official", DirectUrl = "https://sourceforge.net/projects/crystaldiskinfo/files/9.9.5/CrystalDiskInfo9_9_5.exe/download", SilentArgs = "/VERYSILENT /NORESTART", WingetId = "CrystalDewWorld.CrystalDiskInfo", OfficialUrl = "https://crystalmark.info", Abbr = "CI", Color = "linear-gradient(135deg,#0891b2,#0e7490)", Desc = "检测固态硬盘健康度、通电时间、读写量与温度。", MatchKeys = new[] { "crystaldiskinfo" } },
		new StoreAppDef { Id = "cdm", Name = "CrystalDiskMark", Cat = "tools", Version = "9.0.3", Size = "约 5 MB", Source = "official", DirectUrl = "https://sourceforge.net/projects/crystaldiskmark/files/9.0.3/CrystalDiskMark9_0_3.exe", SilentArgs = "/VERYSILENT /NORESTART", WingetId = "CrystalDewWorld.CrystalDiskMark", OfficialUrl = "https://crystalmark.info", Abbr = "CM", Color = "linear-gradient(135deg,#0284c7,#0369a1)", Desc = "一键测试 NVMe 固态硬盘与 TF 卡真实读写速度。", MatchKeys = new[] { "crystaldiskmark" } },
		new StoreAppDef { Id = "rustdesk", Name = "RustDesk 开源远程", Cat = "tools", Version = "最新版", Size = "约 22 MB", Source = "github", DynamicPageUrl = "https://github.com/rustdesk/rustdesk/releases/latest", DynamicLinkRegex = @"https://github\.com/rustdesk/rustdesk/releases/download/[^\s""'<>]+x86_64\.exe", DirectUrl = "https://github.com/rustdesk/rustdesk/releases/download/1.3.7/rustdesk-1.3.7-x86_64.exe", OfficialUrl = "https://rustdesk.com", Abbr = "RD", Color = "linear-gradient(135deg,#2563eb,#1d4ed8)", Desc = "开源免费无广告远程桌面，支持自建中继。", MatchKeys = new[] { "rustdesk" } },
		new StoreAppDef { Id = "nanazip", Name = "NanaZip 现代压缩", Cat = "tools", Version = "7.0", Size = "约 12 MB", Source = "github", DirectUrl = "https://github.com/M2Team/NanaZip/releases/download/7.0.1935.0/NanaZip_7.0.1935.0.msixbundle", WingetId = "M2Team.NanaZip", OfficialUrl = "https://github.com/M2Team/NanaZip", Abbr = "NZ", Color = "linear-gradient(135deg,#4f46e5,#3730a3)", Desc = "基于 7-Zip 的开源压缩软件，适配 Win11 新右键菜单。", MatchKeys = new[] { "nanazip" } },
		new StoreAppDef { Id = "huorong", Name = "火绒安全 6.0", Cat = "tools", Version = "6.0 最新", Size = "约 40 MB", Source = "official", DirectUrl = "https://www.huorong.cn/product/downloadHr60.php?pro=hr60", InteractiveOnly = true, WingetId = "XPDNH1FMW7NB40", OfficialUrl = "https://www.huorong.cn", Abbr = "HR", Color = "linear-gradient(135deg,#ea580c,#dc2626)", Desc = "干净轻量无弹窗的口碑安全软件，拦截流氓捆绑。", MatchKeys = new[] { "火绒安全", "huorong" } },
		new StoreAppDef { Id = "powertoys", Name = "Microsoft PowerToys", Cat = "tools", Version = "0.103", Size = "约 260 MB", Source = "github", DirectUrl = "https://github.com/microsoft/PowerToys/releases/download/v0.103.3551/PowerToysUserSetup-0.103.3551.0-x64.exe", WingetId = "Microsoft.PowerToys", OfficialUrl = "https://learn.microsoft.com/windows/powertoys/", Abbr = "PT", Color = "linear-gradient(135deg,#2563eb,#0ea5e9)", Desc = "微软官方系统增强套件（分屏、取色、快捷启动、OCR）。", MatchKeys = new[] { "powertoys" } },
		new StoreAppDef { Id = "wetype", Name = "微信输入法", Cat = "tools", Version = "3.0.4", Size = "约 160 MB", Source = "official", DirectUrl = "https://download.z.weixin.qq.com/app/win/WeTypeSetup_3.0.4.27_3.exe", WingetId = "Tencent.WeType", OfficialUrl = "https://z.weixin.qq.com", Abbr = "WT", Color = "linear-gradient(135deg,#16a34a,#059669)", Desc = "清爽无广告输入法，支持跨设备剪贴板同步。", MatchKeys = new[] { "微信输入法", "wetype" } },
		new StoreAppDef { Id = "bandizip", Name = "Bandizip 压缩", Cat = "tools", Version = "8.03", Size = "约 8 MB", Source = "official", DirectUrl = "https://bandisoft.app/bandizip/BANDIZIP-SETUP-STD-X64.EXE", WingetId = "Bandisoft.Bandizip", OfficialUrl = "https://www.bandisoft.com/bandizip/", Abbr = "BZ", Color = "linear-gradient(135deg,#0284c7,#0f766e)", Desc = "高速轻量解压工具，界面美观并自动防中文乱码。", MatchKeys = new[] { "bandizip" } },
		new StoreAppDef { Id = "motrix", Name = "Motrix 下载器", Cat = "tools", Version = "2.7.2", Size = "约 85 MB", Source = "github", DirectUrl = "https://github.com/agalwood/Motrix/releases/download/v2.7.2/Motrix-Setup-2.7.2.exe", WingetId = "agalwood.Motrix", OfficialUrl = "https://motrix.app", Abbr = "MX", Color = "linear-gradient(135deg,#4f46e5,#7c3aed)", Desc = "开源高颜值下载器，支持 HTTP/FTP/BT/磁力链接。", MatchKeys = new[] { "motrix" } },
		new StoreAppDef { Id = "pixpin", Name = "PixPin 截图贴图", Cat = "tools", Version = "3.7.4", Size = "约 45 MB", Source = "official", DirectUrl = "https://down.pixpin.cn/PixPin_win_3.7.4.8.exe", WingetId = "PixPin.PixPin", OfficialUrl = "https://pixpinapp.com", Abbr = "PX", Color = "linear-gradient(135deg,#0d9488,#0284c7)", Desc = "全能截图工具，自带长截图、OCR 文字识别与录屏。", MatchKeys = new[] { "pixpin" } },
		new StoreAppDef { Id = "notepadpp", Name = "Notepad++", Cat = "tools", Version = "8.9.9", Size = "约 5 MB", Source = "github", DirectUrl = "https://github.com/notepad-plus-plus/notepad-plus-plus/releases/download/v8.9.9.1/npp.8.9.9.1.Installer.x64.msi", WingetId = "Notepad++.Notepad++", OfficialUrl = "https://notepad-plus-plus.org", Abbr = "NP", Color = "linear-gradient(135deg,#15803d,#166534)", Desc = "经典轻量文本与配置文件编辑器，秒开大日志。", MatchKeys = new[] { "notepad++" } },
		new StoreAppDef { Id = "aida64", Name = "AIDA64 Extreme", Cat = "tools", Version = "8.50", Size = "约 55 MB", Source = "official", DirectUrl = "https://download.aida64.com/aida64extreme850.exe", SilentArgs = "/VERYSILENT /NORESTART", WingetId = "FinalWire.AIDA64.Extreme", OfficialUrl = "https://www.aida64.com", Abbr = "A6", Color = "linear-gradient(135deg,#b91c1c,#7f1d1d)", Desc = "专业硬件检测、内存带宽测试与整机烤机工具。", MatchKeys = new[] { "aida64" } },
		new StoreAppDef { Id = "furmark", Name = "FurMark 2 烤机", Cat = "tools", Version = "2.10.2", Size = "约 20 MB", Source = "official", DirectUrl = "https://gpumagick.com/downloads/files/2025/fm2/2_10_dbc69dd0a08da5ff09169a4fc759ddaa/FurMark_2.10.2_win64.zip", WingetId = "Geeks3D.FurMark.2", OfficialUrl = "https://geeks3d.com/furmark/", Abbr = "FM", Color = "linear-gradient(135deg,#ea580c,#9a3412)", Desc = "经典显卡满载稳定性与散热烤机工具（绿色压缩包）。", MatchKeys = new[] { "furmark" } },

		// 办公效率 (9)
		new StoreAppDef { Id = "wps", Name = "WPS Office", Cat = "office", Version = "12.1", Size = "约 270 MB", Source = "official", DirectUrl = "https://official-package.wpscdn.cn/wps/download/WPS_Setup_30321.exe", InteractiveOnly = true, WingetId = "Kingsoft.WPSOffice.CN", OfficialUrl = "https://www.wps.cn", Abbr = "WP", Color = "linear-gradient(135deg,#e11d48,#be123c)", Desc = "国民办公套件，一站式处理文档、表格、PPT 与 PDF。", MatchKeys = new[] { "wps office" } },
		new StoreAppDef { Id = "tencent_meeting", Name = "腾讯会议", Cat = "office", Version = "3.50", Size = "约 240 MB", Source = "official", DirectUrl = "https://updatecdn.meeting.qq.com/cos/95d008a86700804484d09909d359e00a/TencentMeeting_0300000000_3.50.0.441_x86_64.publish.exe", WingetId = "Tencent.TencentMeeting", OfficialUrl = "https://meeting.tencent.com", Abbr = "TM", Color = "linear-gradient(135deg,#2563eb,#1d4ed8)", Desc = "高清流畅的线上会议、共享屏幕与录屏协作工具。", MatchKeys = new[] { "腾讯会议", "tencent meeting" } },
		new StoreAppDef { Id = "dingtalk", Name = "钉钉 DingTalk", Cat = "office", Version = "7.1", Size = "约 260 MB", Source = "official", DirectUrl = "https://dtapp-pub.dingtalk.com/dingtalk-desktop/win_installer/Release/DingTalk_v7.1.0.10199111.exe", WingetId = "Alibaba.DingTalk.Mainland", OfficialUrl = "https://www.dingtalk.com", Abbr = "DT", Color = "linear-gradient(135deg,#0284c7,#0369a1)", Desc = "阿里协同办公平台，支持消息、审批与在线文档。", MatchKeys = new[] { "钉钉", "dingtalk" } },
		new StoreAppDef { Id = "feishu", Name = "飞书 Feishu", Cat = "office", Version = "8.12", Size = "约 290 MB", Source = "official", DirectUrl = "https://sf3-cn.feishucdn.com/obj/ee-appcenter/651175d9/Feishu-win32_x64-8.12.7-signed.exe", WingetId = "ByteDance.Feishu", OfficialUrl = "https://www.feishu.cn", Abbr = "FS", Color = "linear-gradient(135deg,#0ea5e9,#0d9488)", Desc = "字节高效协作套件，集成即时通讯、云文档与日历。", MatchKeys = new[] { "飞书", "feishu" } },
		new StoreAppDef { Id = "wecom", Name = "企业微信", Cat = "office", Version = "5.0", Size = "约 280 MB", Source = "official", DirectUrl = "https://dldir1v6.qq.com/wework/work_weixin/WeCom_5.0.16.6016.exe", WingetId = "Tencent.WeCom", OfficialUrl = "https://work.weixin.qq.com", Abbr = "WC", Color = "linear-gradient(135deg,#2563eb,#0284c7)", Desc = "打通微信生态的企业办公沟通与客户管理工具。", MatchKeys = new[] { "企业微信", "wecom" } },
		new StoreAppDef { Id = "baidu_netdisk", Name = "百度网盘", Cat = "office", Version = "8.11", Size = "约 240 MB", Source = "official", DirectUrl = "https://issuepcdn.baidupcs.com/issue/netdisk/yunguanjia/x64/BaiduNetdisk_8.11.7.101_x64.exe", WingetId = "Baidu.BaiduNetdisk", OfficialUrl = "https://pan.baidu.com", Abbr = "BD", Color = "linear-gradient(135deg,#0284c7,#1d4ed8)", Desc = "国内常用云盘客户端，方便存取大文件与备份资料。", MatchKeys = new[] { "百度网盘", "baidunetdisk" } },
		new StoreAppDef { Id = "quark_drive", Name = "夸克网盘", Cat = "office", Version = "3.24", Size = "约 160 MB", Source = "official", DirectUrl = "https://pdds.quark.cn/download/stfile/jjpoopokmjknjlrle/QuarkCloudDrive_v3.24.0_release_(Build2830585-20260305155231).exe", WingetId = "Alibaba.QuarkCloudDrive", OfficialUrl = "https://pan.quark.cn", Abbr = "QK", Color = "linear-gradient(135deg,#4f46e5,#0ea5e9)", Desc = "高速大空间云存储，支持文档在线预览与多端同步。", MatchKeys = new[] { "夸克网盘", "quark" } },
		new StoreAppDef { Id = "vscode", Name = "Visual Studio Code", Cat = "office", Version = "1.151", Size = "约 105 MB", Source = "official", DirectUrl = "https://vscode.download.prss.microsoft.com/dbazure/download/stable/5333c1dd678257d8b3d71cbd683e0923ad2d3d0d/VSCodeUserSetup-x64-1.151.1.exe", SilentArgs = "/VERYSILENT /NORESTART /MERGETASKS=!runcode", WingetId = "Microsoft.VisualStudioCode", OfficialUrl = "https://code.visualstudio.com", Abbr = "VS", Color = "linear-gradient(135deg,#0284c7,#1e40af)", Desc = "全球最流行的轻量代码与 Markdown 编辑器。", MatchKeys = new[] { "visual studio code", "microsoft visual studio code" } },
		new StoreAppDef { Id = "obsidian", Name = "Obsidian 笔记", Cat = "office", Version = "1.15.1", Size = "约 100 MB", Source = "github", DirectUrl = "https://github.com/obsidianmd/obsidian-releases/releases/download/v1.15.1/Obsidian-1.15.1.exe", WingetId = "Obsidian.Obsidian", OfficialUrl = "https://obsidian.md", Abbr = "OB", Color = "linear-gradient(135deg,#6d28d9,#4c1d95)", Desc = "本地优先的双链知识库与 Markdown 笔记神器。", MatchKeys = new[] { "obsidian" } },

		// 社交影音 (12)
		new StoreAppDef { Id = "wechat", Name = "微信 Windows", Cat = "social", Version = "4.0", Size = "约 260 MB", Source = "official", DirectUrl = "https://dldir1v6.qq.com/weixin/Windows/WeChatSetup.exe", WingetId = "Tencent.WeChat", OfficialUrl = "https://pc.weixin.qq.com", Abbr = "WX", Color = "linear-gradient(135deg,#16a34a,#15803d)", Desc = "PC 端日常聊天传文件，支持暗色模式。", MatchKeys = new[] { "wechat", "微信" } },
		new StoreAppDef { Id = "qq", Name = "QQ NT", Cat = "social", Version = "9.9.38", Size = "约 230 MB", Source = "official", DirectUrl = "https://qqdl.gtimg.cn/qqfile/QQNT/9.9.38/beta/8742bdc3/QQ9.9.38.55173_x64.exe", WingetId = "Tencent.QQ.NT", OfficialUrl = "https://im.qq.com", Abbr = "QQ", Color = "linear-gradient(135deg,#0284c7,#0369a1)", Desc = "新版桌面 QQ，进 MaxTool 交流群反馈更方便。", MatchKeys = new[] { "tencent qq", "qqnt" } },
		new StoreAppDef { Id = "chrome", Name = "Google Chrome", Cat = "social", Version = "最新版", Size = "约 115 MB", Source = "official", DirectUrl = "https://dl.google.com/dl/chrome/install/googlechromestandaloneenterprise64.msi", WingetId = "Google.Chrome", OfficialUrl = "https://www.google.com/chrome", Abbr = "CR", Color = "linear-gradient(135deg,#ef4444,#2563eb)", Desc = "主流浏览器，网页扩展与同步生态齐全。", MatchKeys = new[] { "google chrome" } },
		new StoreAppDef { Id = "bilibili", Name = "哔哩哔哩 Bilibili", Cat = "social", Version = "1.21.2", Size = "约 110 MB", Source = "official", DirectUrl = "https://dl.hdslb.com/mobile/pack/bili_win/33387501/public/bilibili-setup-v1.21.2.exe", WingetId = "Bilibili.Bilibili", OfficialUrl = "https://app.bilibili.com", Abbr = "BL", Color = "linear-gradient(135deg,#ec4899,#db2777)", Desc = "官方桌面客户端，高帧率看游戏攻略与评测。", MatchKeys = new[] { "bilibili", "哔哩哔哩" } },
		new StoreAppDef { Id = "vlc", Name = "VLC 播放器", Cat = "social", Version = "3.0.24", Size = "约 44 MB", Source = "official", DirectUrl = "https://download.videolan.org/pub/videolan/vlc/3.0.24/win64/vlc-3.0.24-win64.msi", WingetId = "VideoLAN.VLC", OfficialUrl = "https://www.videolan.org/vlc/", Abbr = "VL", Color = "linear-gradient(135deg,#f97316,#c2410c)", Desc = "开源全格式万能媒体播放器，零广告跨平台。", MatchKeys = new[] { "vlc media player" } },
		new StoreAppDef { Id = "netease", Name = "网易云音乐", Cat = "social", Version = "最新版", Size = "约 60 MB", Source = "official", DirectUrl = "https://music.163.com/api/pc/download/latest", WingetId = "NetEase.CloudMusic", OfficialUrl = "https://music.163.com", Abbr = "NC", Color = "linear-gradient(135deg,#dc2626,#991b1b)", Desc = "桌面听歌与歌单播放器。", MatchKeys = new[] { "网易云音乐", "cloudmusic" } },
		new StoreAppDef { Id = "douyin", Name = "抖音 PC 版", Cat = "social", Version = "8.8.1", Size = "约 190 MB", Source = "official", DirectUrl = "https://lf-douyin-pc-web.douyinstatic.com/obj/douyin-pc-web/douyin-pc-client/7044145585217083655/releases/593955887/8.8.1/win32-ia32/douyin-v8.8.1-win32-ia32-douyin.exe", WingetId = "ByteDance.Douyin", OfficialUrl = "https://www.douyin.com", Abbr = "DY", Color = "linear-gradient(135deg,#18181b,#be123c)", Desc = "官方桌面客户端，大屏刷短视频与看直播更流畅。", MatchKeys = new[] { "抖音", "douyin" } },
		new StoreAppDef { Id = "jianying", Name = "剪映专业版", Cat = "social", Version = "12.1", Size = "约 580 MB", Source = "official", DirectUrl = "https://lf3-package.vlabstatic.com/obj/faceu-packages/Jianying_12_1_0_15067_jianyingpro_0_creatortool.exe", WingetId = "ByteDance.JianyingPro", OfficialUrl = "https://www.capcut.cn", Abbr = "JY", Color = "linear-gradient(135deg,#0f172a,#334155)", Desc = "热门免费视频剪辑工具，支持智能字幕与模板。", MatchKeys = new[] { "剪映", "jianying" } },
		new StoreAppDef { Id = "qqmusic", Name = "QQ 音乐", Cat = "social", Version = "22.22", Size = "约 85 MB", Source = "official", DirectUrl = "https://c.y.qq.com/cgi-bin/file_redirect.fcg?bid=dldir&file=ecosfile%2Fmusic_clntupate%2Fpc%2Fother%2FQQMusic_Setup_2222.exe&sign=1-b8b7717ca56925682c96630879508d7f0868b3ee8999d33a7db7e19299adf01b-69eb199f", WingetId = "Tencent.QQMusic", OfficialUrl = "https://y.qq.com", Abbr = "QM", Color = "linear-gradient(135deg,#16a34a,#0f766e)", Desc = "正版无损音乐播放器，曲库丰富支持桌面歌词。", MatchKeys = new[] { "qq音乐", "qqmusic" } },
		new StoreAppDef { Id = "tencent_video", Name = "腾讯视频", Cat = "social", Version = "11.196", Size = "约 160 MB", Source = "official", DirectUrl = "https://dldir1v6.qq.com/qqtv/TencentVideo11.196.5391.0.exe?support_redirect=1", WingetId = "Tencent.TencentVideo", OfficialUrl = "https://v.qq.com", Abbr = "TV", Color = "linear-gradient(135deg,#ea580c,#2563eb)", Desc = "热门追剧、动漫与电影官方桌面客户端。", MatchKeys = new[] { "腾讯视频", "qqlive" } },
		new StoreAppDef { Id = "discord", Name = "Discord", Cat = "social", Version = "最新版", Size = "约 110 MB", Source = "official", DirectUrl = "https://stable.dl2.discordapp.net/distro/app/stable/win/x64/1.0.9275/DiscordSetup.exe", WingetId = "Discord.Discord", OfficialUrl = "https://discord.com", Abbr = "DC", Color = "linear-gradient(135deg,#5865f2,#4752c4)", Desc = "海外游戏社区与高质量语音频道软件。", MatchKeys = new[] { "discord" } },
		new StoreAppDef { Id = "kook", Name = "KOOK 语音", Cat = "social", Version = "官方版", Size = "按源获取", Source = "winget", WingetId = "XP8M8FCMH4424Z", OfficialUrl = "https://www.kookapp.cn", Abbr = "KK", Color = "linear-gradient(135deg,#16a34a,#15803d)", Desc = "国内游戏开黑语音社区（走 winget 商店源，失败开官网）。", MatchKeys = new[] { "kook" } },

		// 运行库 (5)
		new StoreAppDef { Id = "vc_redist", Name = "VC++ 2015–2022 (x64)", Cat = "runtime", Version = "14.x", Size = "约 24 MB", Source = "official", DirectUrl = "https://aka.ms/vs/17/release/vc_redist.x64.exe", SilentArgs = "/install /quiet /norestart", WingetId = "Microsoft.VCRedist.2015+.x64", OfficialUrl = "https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist", Abbr = "VC", Color = "linear-gradient(135deg,#7c3aed,#4c1d95)", Desc = "解决 64 位游戏启动报错缺失 VCRUNTIME140.dll。", MatchKeys = new[] { "visual c++ 2015-2022 redistributable (x64)", "microsoft visual c++ 2015-2022 redistributable (x64)", "visual c++ 2022 x64" } },
		new StoreAppDef { Id = "vc_redist_x86", Name = "VC++ 2015–2022 (x86)", Cat = "runtime", Version = "14.x", Size = "约 14 MB", Source = "official", DirectUrl = "https://aka.ms/vs/17/release/vc_redist.x86.exe", SilentArgs = "/install /quiet /norestart", WingetId = "Microsoft.VCRedist.2015+.x86", OfficialUrl = "https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist", Abbr = "V8", Color = "linear-gradient(135deg,#9333ea,#581c87)", Desc = "32 位老游戏必备运行库，与 x64 互补。", MatchKeys = new[] { "visual c++ 2015-2022 redistributable (x86)", "microsoft visual c++ 2015-2022 redistributable (x86)", "vc++ 2015-2022 (x86)" } },
		new StoreAppDef { Id = "directx", Name = "DirectX 运行时补丁", Cat = "runtime", Version = "June 2010", Size = "约 0.3 MB 引导", Source = "official", DirectUrl = "https://download.microsoft.com/download/1/7/1/1718CCC4-6315-4D8E-9543-8E28A4E18C4C/dxwebsetup.exe", SilentArgs = "/Q", WingetId = "Microsoft.DirectX", OfficialUrl = "https://www.microsoft.com/download/details.aspx?id=35", Abbr = "DX", Color = "linear-gradient(135deg,#0891b2,#155e75)", Desc = "补齐老游戏常见缺失 d3dx9 / xinput 组件。", MatchKeys = new[] { "directx end-user", "microsoft directx" } },
		new StoreAppDef { Id = "dotnet8", Name = ".NET 8 桌面运行库", Cat = "runtime", Version = "8.0.34", Size = "约 56 MB", Source = "official", DirectUrl = "https://download.microsoft.com/download/f5126c7f-c450-4883-a6ac-db5a8625bd16/3a6bc153-80ae-4859-80d1-3f251d2485e0/windowsdesktop-runtime-8.0.34-win-x64.exe", SilentArgs = "/install /quiet /norestart", WingetId = "Microsoft.DotNet.DesktopRuntime.8", OfficialUrl = "https://dotnet.microsoft.com/download/dotnet/8.0", Abbr = "DN", Color = "linear-gradient(135deg,#6366f1,#4338ca)", Desc = "现代 Windows 工具软件必备基础运行环境。", MatchKeys = new[] { "windows desktop runtime - 8.", "microsoft windows desktop runtime - 8.", ".net desktop runtime - 8." } },
		new StoreAppDef { Id = "java21", Name = "Java 21 运行环境", Cat = "runtime", Version = "21 LTS", Size = "约 165 MB", Source = "github", DirectUrl = "https://github.com/adoptium/temurin21-binaries/releases/download/jdk-21.0.13.1+2/OpenJDK21U-jre_x64_windows_hotspot_21.0.13.1_2.msi", WingetId = "EclipseAdoptium.Temurin.21.JRE", OfficialUrl = "https://adoptium.net", Abbr = "JV", Color = "linear-gradient(135deg,#b45309,#7c2d12)", Desc = "MC 启动器、模组与开源工具常用的稳定 JRE。", MatchKeys = new[] { "temurin jre 21", "adoptium", "java 21" } }
	};

	private readonly object _gate = new object();
	private readonly List<StoreQueueItem> _queue = new List<StoreQueueItem>();
	private StoreQueueItem? _activeItem;
	private readonly Action<object> _onQueueChanged;
	private readonly HashSet<string> _seenIds = new(StringComparer.OrdinalIgnoreCase);
	private readonly HashSet<string> _seenRequeued = new(StringComparer.OrdinalIgnoreCase);

	private bool _workerRunning;
	private Process? _activeProcess;
	private CancellationTokenSource? _activeCts;
	private bool? _wingetAvailable;
	private string _wingetVersion = string.Empty;
	private DateTime _installedCacheAt = DateTime.MinValue;
	private HashSet<string> _installedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	public AppDownloadService(Action<object> onQueueChanged)
	{
		_onQueueChanged = onQueueChanged;
	}

	public static string GetDefaultDownloadDir()
	{
		try
		{
			string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
			if (!string.IsNullOrWhiteSpace(user))
			{
				return Path.Combine(user, "Downloads", "MaxTool");
			}
		}
		catch
		{
		}
		return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MaxTool", "Downloads");
	}

	public string ResolveDownloadDir(AppSettings settings)
	{
		string dir = settings?.AppStoreDownloadDir?.Trim() ?? string.Empty;
		if (!string.IsNullOrWhiteSpace(dir))
		{
			return dir;
		}
		return GetDefaultDownloadDir();
	}

	// Resolve the OS-registered Microsoft Desktop App Installer, not a PATH or current-directory executable.
	private const string WingetFamily = "Microsoft.DesktopAppInstaller_8wekyb3d8bbwe";
	[DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
	private static extern int GetPackagesByPackageFamily(string family, ref uint count, IntPtr names, ref uint length, IntPtr buffer);
	[DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
	private static extern int GetPackagePathByFullName(string fullName, ref uint length, StringBuilder? path);
	private static string? RegisteredWinget()
	{
		const int More=122;
		uint count=0,length=0;
		if(GetPackagesByPackageFamily(WingetFamily,ref count,IntPtr.Zero,ref length,IntPtr.Zero)!=More ||
		   count==0 || count>128 || length==0 || length>65536) return null;
		IntPtr names=Marshal.AllocHGlobal(checked((int)count*IntPtr.Size));
		try {
			IntPtr buffer=Marshal.AllocHGlobal(checked((int)length*2));
			try {
				if(GetPackagesByPackageFamily(WingetFamily,ref count,names,ref length,buffer)!=0) return null;
				for(int i=0;i<count;i++)
				{
					string? name=Marshal.PtrToStringUni(Marshal.ReadIntPtr(names,checked(i*IntPtr.Size)));
					if(string.IsNullOrEmpty(name))continue;
					uint cap=0;
					if(GetPackagePathByFullName(name,ref cap,null)!=More || cap==0 || cap>32768)continue;
					var home=new StringBuilder((int)cap);
					if(GetPackagePathByFullName(name,ref cap,home)!=0 || !Path.IsPathFullyQualified(home.ToString()))continue;
					string exe=Path.Combine(home.ToString(),"winget.exe");
					if(File.Exists(exe))return exe;
				}
				return null;
			} finally {Marshal.FreeHGlobal(buffer);}
		} finally {Marshal.FreeHGlobal(names);}
	}

	private (bool available, string version) ProbeWinget(bool force = false)
	{
		if (!force && _wingetAvailable.HasValue)
		{
			return (_wingetAvailable.Value, _wingetVersion);
		}
		try
		{
			using Process p = new Process();
			p.StartInfo = new ProcessStartInfo
			{
				FileName = RegisteredWinget() ?? throw new FileNotFoundException("未找到已注册的微软软件包管理器。"),
				Arguments = "--version",
				UseShellExecute = false,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				CreateNoWindow = true,
				StandardOutputEncoding = Encoding.UTF8
			};
			if (!p.Start())
			{
				_wingetAvailable = false;
				_wingetVersion = string.Empty;
				return (false, string.Empty);
			}
			var captured = MaxTool.Core.Services.BoundedProcessOutput.Read(p, 4000);
			string output = captured.StdOut.Trim();
			if (!captured.Completed)
			{
				_wingetAvailable = false;
				_wingetVersion = string.Empty;
				return (false, string.Empty);
			}
			bool ok = p.ExitCode == 0 && !string.IsNullOrWhiteSpace(output);
			_wingetAvailable = ok;
			_wingetVersion = ok ? output.TrimStart('v', 'V') : string.Empty;
			return (ok, _wingetVersion);
		}
		catch
		{
			_wingetAvailable = false;
			_wingetVersion = string.Empty;
			return (false, string.Empty);
		}
	}

	private HashSet<string> GetInstalledDisplayNames(bool force = false)
	{
		lock (_gate)
		{
			if (!force && (DateTime.UtcNow - _installedCacheAt).TotalSeconds < 15.0 && _installedNames.Count > 0)
			{
				return _installedNames;
			}
		}
		HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		ReadUninstallKey(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", names);
		ReadUninstallKey(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", names);
		ReadUninstallKey(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", names);
		ReadUninstallKey(Registry.CurrentUser, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", names);
		lock (_gate)
		{
			_installedNames = names;
			_installedCacheAt = DateTime.UtcNow;
		}
		return names;
	}

	private static void ReadUninstallKey(RegistryKey root, string path, HashSet<string> target)
	{
		try
		{
			using RegistryKey? baseKey = root.OpenSubKey(path);
			if (baseKey == null) return;
			foreach (string subName in baseKey.GetSubKeyNames())
			{
				try
				{
					using RegistryKey? sub = baseKey.OpenSubKey(subName);
					string? displayName = sub?.GetValue("DisplayName") as string;
					if (!string.IsNullOrWhiteSpace(displayName))
					{
						target.Add(displayName.Trim());
					}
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

	internal static bool IsInstalledMatch(StoreAppDef app, HashSet<string> installedNames)
	{
		string[] keys = app.MatchKeys.Length > 0 ? app.MatchKeys : new[] { app.Name };
		const string tailTokens = @"(?:(?:\s*[-–]\s*|\s+)v?\d+(?:\.\d+)*(?:[-+][0-9A-Za-z.]+)?|\s+\((?:User|System|Machine|x64|x86|ARM64|AMD64|64[- ]bit|32[- ]bit)(?:\s+edition)?\)|\s+(?:x64|x86|ARM64|AMD64|64[- ]bit|32[- ]bit))*";
		foreach (string rawName in installedNames)
		{
			string candidate = rawName?.Trim() ?? string.Empty;
			if (candidate.Length == 0) continue;
			foreach (string rawKey in keys)
			{
				string key = rawKey?.Trim() ?? string.Empty;
				if (key.Length == 0) continue;
				if (string.Equals(candidate, key, StringComparison.OrdinalIgnoreCase))
				{
					return true;
				}
				string lowKey = key.ToLowerInvariant();
				string vendorPattern = (lowKey.StartsWith("visual studio code", StringComparison.Ordinal)
					|| lowKey.StartsWith("windows desktop runtime", StringComparison.Ordinal)
					|| lowKey.StartsWith(".net ", StringComparison.Ordinal)
					|| lowKey.StartsWith("visual c++", StringComparison.Ordinal)
					|| lowKey.StartsWith("vc++", StringComparison.Ordinal)
					|| lowKey.StartsWith("directx", StringComparison.Ordinal)
					|| lowKey.StartsWith("powertoys", StringComparison.Ordinal))
					? @"(?:Microsoft\s+)?"
					: (lowKey == "cpu-z" ? @"(?:CPUID\s+)?"
					: (lowKey == "gpu-z" ? @"(?:TechPowerUp\s+)?"
					: ((lowKey == "qq" || lowKey == "qqnt" || lowKey == "wechat" || lowKey == "wecom" || lowKey == "wetype" || lowKey == "qqmusic") ? @"(?:Tencent\s+)?"
					: (lowKey == "temurin jre 21" ? @"(?:Eclipse\s+Adoptium\s+|Eclipse\s+)?" : string.Empty))));
				bool endsWithMajorDot = key.Length >= 2 && key[key.Length - 1] == '.' && char.IsDigit(key[key.Length - 2]);
				string bodyPattern = endsWithMajorDot
					? (Regex.Escape(key) + @"\d+(?:\.\d+)*(?:[-+][0-9A-Za-z.]+)?")
					: Regex.Escape(key);
				string fullPattern = "^" + vendorPattern + bodyPattern + tailTokens + "$";
				if (Regex.IsMatch(candidate, fullPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
				{
					return true;
				}
			}
		}
		return false;
	}

	private List<StoreAppDef> BuildCatalog(AppSettings settings)
	{
		List<StoreAppDef> list = new List<StoreAppDef>(BuiltInApps.Count + (settings?.CustomStoreApps?.Count ?? 0));
		if (settings?.CustomStoreApps != null)
		{
			foreach (CustomStoreApp c in settings.CustomStoreApps)
			{
				if (string.IsNullOrWhiteSpace(c.Id) || string.IsNullOrWhiteSpace(c.Name)) continue;
				string abbr = c.Name.Trim().Length >= 2 ? c.Name.Trim().Substring(0, 2).ToUpperInvariant() : c.Name.Trim().ToUpperInvariant();
				list.Add(new StoreAppDef
				{
					Id = c.Id.Trim(),
					Name = c.Name.Trim(),
					Cat = string.IsNullOrWhiteSpace(c.Cat) ? "tools" : c.Cat.Trim(),
					Version = string.IsNullOrWhiteSpace(c.Version) ? "自定义" : c.Version.Trim(),
					Size = string.IsNullOrWhiteSpace(c.Size) ? "按源获取" : c.Size.Trim(),
					Source = string.IsNullOrWhiteSpace(c.Source) ? "winget" : c.Source.Trim(),
					WingetId = c.WingetId?.Trim() ?? string.Empty,
					DirectUrl = c.Url?.Trim() ?? string.Empty,
					OfficialUrl = c.Url?.Trim() ?? string.Empty,
					Abbr = abbr,
					Color = "linear-gradient(135deg,#0d9488,#2563eb)",
					Desc = string.IsNullOrWhiteSpace(c.Desc) ? "用户自定义添加的常用软件。" : c.Desc.Trim(),
					MatchKeys = new[] { c.Name.Trim() },
					IsCustom = true
				});
			}
		}
		list.AddRange(BuiltInApps);
		return list;
	}

	public object GetStatus(AppSettings settings, bool forceRefresh = false)
	{
		var (wingetOk, wingetVer) = ProbeWinget(forceRefresh);
		HashSet<string> installed = GetInstalledDisplayNames(forceRefresh);
		string downloadDir = ResolveDownloadDir(settings);
		List<StoreAppDef> catalog = BuildCatalog(settings);
		List<object> appsPayload = catalog.Select(a => (object)new
		{
			id = a.Id,
			name = a.Name,
			cat = a.Cat,
			version = a.Version,
			size = a.Size,
			source = a.Source,
			wingetId = a.WingetId,
			url = !string.IsNullOrWhiteSpace(a.OfficialUrl) ? a.OfficialUrl : a.DirectUrl,
			abbr = a.Abbr,
			color = a.Color,
			desc = a.Desc,
			isCustom = a.IsCustom,
			interactiveOnly = a.InteractiveOnly,
			hasDirect = !string.IsNullOrWhiteSpace(a.DirectUrl) || !string.IsNullOrWhiteSpace(a.DynamicPageUrl),
			installed = IsInstalledMatch(a, installed)
		}).ToList();

		var queueCopy = GetQueueSnapshot(out var queueRevision);

		return new
		{
			ok = true,
			wingetAvailable = wingetOk,
			wingetVersion = wingetVer,
			downloadDir = downloadDir,
			apps = appsPayload,
			queue = queueCopy, queueRevision
		};
	}

	public object Enqueue(AppSettings settings, IEnumerable<string> appIds, string mode)
	{
		string normalizedMode = string.Equals(mode, "download", StringComparison.OrdinalIgnoreCase) ? "download" : "silent";
		string downloadDir = ResolveDownloadDir(settings);
		List<StoreAppDef> catalog = BuildCatalog(settings);
		var addedIds = new List<string>();

		lock (_gate)
		{
			foreach (string rawId in appIds ?? Array.Empty<string>())
			{
				string id = rawId?.Trim() ?? string.Empty;
				if (string.IsNullOrEmpty(id)) continue;
				StoreAppDef? app = catalog.FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));
				if (app == null) continue;
				bool existsActive = _queue.Any(q => string.Equals(q.Id, app.Id, StringComparison.OrdinalIgnoreCase) &&
					(q.Status == "queued" || q.Status == "downloading" || q.Status == "installing"));
				if (existsActive) continue;

				if (!_seenIds.Add(app.Id)) _seenRequeued.Add(app.Id);
				_queue.Add(new StoreQueueItem
                {
                    QueuedDefinition=app,
					Id = app.Id,
					Name = app.Name,
					Mode = normalizedMode, DownloadDir = downloadDir,
					Status = "queued",
					Progress = 0,
					Speed = string.Empty,
					PhaseText = "排队等待中",
					UpdatedAt = DateTimeOffset.Now
				});
				addedIds.Add(id);
			}

			if (!_workerRunning && _queue.Any(q => q.Status == "queued"))
			{
				_workerRunning = true;
				_ = Task.Run(() => RunWorkerAsync(settings));
			}
		}

		EmitQueue();
		return new
		{
			ok = true,
			added = addedIds.Count, addedIds,
			queue = GetQueueSnapshot(out var revision), queueRevision = revision
		};
	}

	public object Cancel(string appId, string? taskId = null)
	{
		if (string.IsNullOrWhiteSpace(appId))
		{
			return new { ok = false, message = "缺少应用 ID" };
		}
		bool found = false;
		bool blockedInstalling = false;
		Process? procToKill = null;
		CancellationTokenSource? ctsToCancel = null;
		lock (_gate)
		{
			// A stale UI receipt may not cancel a replacement generation. Legacy callers are
				// supported only when this application ID has never been requeued in this queue.
			StoreQueueItem? item = _queue.LastOrDefault(q => string.Equals(q.Id, appId, StringComparison.OrdinalIgnoreCase) &&
				(string.IsNullOrWhiteSpace(taskId) ? !_seenRequeued.Contains(appId) : q.TaskId == taskId) &&
				(q.Status == "queued" || q.Status == "downloading" || q.Status == "installing"));
			if (item != null)
			{
				if (item.Status == "installing")
				{
					blockedInstalling = true;
				}
				else
				{
					found = true;
					bool downloading = item.Status == "downloading";
					item.Status = "cancelled";
					item.PhaseText = "已取消";
					item.Speed = string.Empty;
					item.UpdatedAt = DateTimeOffset.Now;
					if (downloading && ReferenceEquals(_activeItem, item))
					{
						procToKill = _activeProcess;
						ctsToCancel = _activeCts;
					}
				}
			}
		}
		if (blockedInstalling)
		{
			return new
			{
				ok = false,
				blocked = true,
				message = "正在安装中，为防损坏系统或残留半截文件暂不支持强杀，请等待本项完成",
				queue = GetQueueSnapshot(out var revision), queueRevision = revision
			};
		}
		try { ctsToCancel?.Cancel(); } catch { }
		try { if (procToKill != null && !procToKill.HasExited) procToKill.Kill(true); } catch { }
		if (found) EmitQueue();
		return new { ok = found, message = found ? "已取消" : "任务已结束或已更换，请刷新后重试", queue = GetQueueSnapshot(out var cancelRevision), queueRevision = cancelRevision };
	}

	public object ClearFinished()
	{
		lock (_gate)
		{
			_queue.RemoveAll(q => q.Status == "done" || q.Status == "manual" || q.Status == "cancelled" || q.Status == "error");
		}
		EmitQueue();
		return new { ok = true, queue = GetQueueSnapshot(out var revision), queueRevision = revision };
	}

	public async Task<string> ResolveDynamicDirectUrlForTestAsync(string appId, CancellationToken ct = default)
	{
		StoreAppDef? app = BuiltInApps.FirstOrDefault(a => string.Equals(a.Id, appId, StringComparison.OrdinalIgnoreCase));
		if (app == null) return string.Empty;
		return await ResolveDynamicDirectUrlAsync(app, ct).ConfigureAwait(false);
	}

	private async Task<string> ResolveDynamicDirectUrlAsync(StoreAppDef app, CancellationToken ct)
	{
		if (string.IsNullOrWhiteSpace(app.DynamicPageUrl) || string.IsNullOrWhiteSpace(app.DynamicLinkRegex))
		{
			return app.DirectUrl;
		}
		try
		{
			using HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, app.DynamicPageUrl);
			req.Headers.TryAddWithoutValidation("User-Agent", DefaultUserAgent);
			if (!string.IsNullOrWhiteSpace(app.Referer))
			{
				req.Headers.TryAddWithoutValidation("Referer", app.Referer);
			}
			using HttpResponseMessage resp = await DynamicProbeHttp.SendAsync(req, ct).ConfigureAwait(false);
			if (resp.IsSuccessStatusCode)
			{
				string html = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
				Match m = Regex.Match(html, app.DynamicLinkRegex, RegexOptions.IgnoreCase);
				if (m.Success && Uri.TryCreate(m.Value, UriKind.Absolute, out Uri? matched) &&
					(matched.Scheme == Uri.UriSchemeHttps || matched.Scheme == Uri.UriSchemeHttp))
				{
					return matched.ToString();
				}
			}
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch
		{
		}
		return app.DirectUrl;
	}

	private long _queueRevision;
	private List<object> GetQueueSnapshot(out long revision)
	{
		lock (_gate)
		{
			revision = ++_queueRevision;
			return _queue.Select(CloneQueueItem).ToList();
		}
	}

	private static object CloneQueueItem(StoreQueueItem q) => new
	{
		taskId = q.TaskId,
		id = q.Id,
		name = q.Name,
		mode = q.Mode,
		installedByTask = q.InstalledByTask,
		downloadDir = q.DownloadDir,
		status = q.Status,
		progress = q.Progress,
		speed = q.Speed,
		phaseText = q.PhaseText,
		filePath = q.FilePath,
		error = q.Error
	};

	private void EmitQueue()
	{
		try
		{
			_onQueueChanged(new { queue = GetQueueSnapshot(out var revision), queueRevision = revision });
		}
		catch
		{
		}
	}

	private async Task RunWorkerAsync(AppSettings settings)
	{
		try
		{
			while (true)
			{
				StoreQueueItem? next;
				lock (_gate)
				{
					next = _queue.FirstOrDefault(q => q.Status == "queued");
					if (next == null)
					{
						return;
					}
					_activeItem = next;
					_activeCts = null;
					_activeProcess = null;
					next.Status = "downloading";
					next.Progress = 6;
					next.PhaseText = "正在解析最新直链...";
					next.UpdatedAt = DateTimeOffset.Now;
				}
				EmitQueue();

				List<StoreAppDef> catalog = BuildCatalog(settings);
				StoreAppDef? app = next.QueuedDefinition ?? catalog.FirstOrDefault(a => string.Equals(a.Id, next.Id, StringComparison.OrdinalIgnoreCase));
				if (app == null)
				{
					MarkError(next, "未找到应用定义");
					continue;
				}

				try
				{
					await ExecuteItemAsync(next, app, next.DownloadDir).ConfigureAwait(false);
					lock (_gate)
					{
						_installedCacheAt = DateTime.MinValue;
					}
				}
				catch (OperationCanceledException)
				{
					lock (_gate)
					{
						next.Status = "cancelled";
						next.PhaseText = "已取消（已清理临时文件）";
						next.Speed = string.Empty;
					}
					EmitQueue();
				}
				catch (Exception ex)
				{
					MarkError(next, ex.Message);
				}
			}
		}
		finally
		{
			lock (_gate)
			{
				_activeItem = null;
				_activeProcess = null;
				_activeCts = null;
				_workerRunning = _queue.Any(q => q.Status == "queued");
				if (_workerRunning) _ = Task.Run(() => RunWorkerAsync(settings));
			}
			EmitQueue();
		}
	}

	private void MarkError(StoreQueueItem item, string message)
	{
		lock (_gate)
		{
			if (item.Status == "cancelled") return;
			item.Status = "error";
			item.Progress = 0;
			item.Error = message;
			item.PhaseText = string.IsNullOrWhiteSpace(message) ? "失败，可重试" : message;
			item.Speed = "失败";
			item.UpdatedAt = DateTimeOffset.Now;
		}
		EmitQueue();
	}

	// All cancellation and handoff decisions are made under _gate for this item, not its app ID.
	private void RequireCurrent(StoreQueueItem item)
	{
		if (!ReferenceEquals(_activeItem, item) || item.Status == "cancelled") throw new OperationCanceledException();
	}

	private void BeginHandoff(StoreQueueItem item, string detail)
	{
		lock (_gate)
		{
			RequireCurrent(item);
			item.Status = "installing";
			item.PhaseText = detail;
			item.Speed = "正在交接";
			item.UpdatedAt = DateTimeOffset.Now;
		}
		EmitQueue();
	}

	private void FinishItem(StoreQueueItem item, bool installed, bool manual, string path, string phase)
	{
		lock (_gate)
		{
			RequireCurrent(item);
			item.Status = manual ? "manual" : "done";
			item.Progress = manual ? 0 : 100;
			item.Speed = manual ? "待手动处理" : installed ? "安装程序已结束" : "已下载";
			item.PhaseText = phase;
			item.FilePath = path;
			item.InstalledByTask = installed;
			item.UpdatedAt = DateTimeOffset.Now;
		}
		EmitQueue();
	}

	// Keep the verified file non-writable and non-renamable through installer handoff.
	// User custom entries never inherit pins or an identity from a matching built-in app ID.
	internal static FileStream? VerifyForHandoff(StoreAppDef app, string path, out bool mismatch)
	{
		mismatch = false;
		if (app.IsCustom || string.IsNullOrEmpty(app.PackageSha256)) return null;
		if (!Regex.IsMatch(app.PackageSha256, @"\A[0-9a-fA-F]{64}\z")) { mismatch=true; return null; }
		string full=Path.GetFullPath(path);
		string? root=Path.GetPathRoot(full);
		if(!Path.IsPathFullyQualified(path) || root==null || root.Length!=3 || root[1]!=':' ||
			full.AsSpan(2).Contains(':') || new DriveInfo(root).DriveType!=DriveType.Fixed)return null;
		for(string? part=full;part!=null;part=Path.GetDirectoryName(part))
			if((File.GetAttributes(part)&FileAttributes.ReparsePoint)!=0)return null;
		var file = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read);
		try
		{
			if (CryptographicOperations.FixedTimeEquals(Convert.FromHexString(app.PackageSha256!), SHA256.HashData(file))) return file;
			mismatch = true;
			file.Dispose();
			return null;
		}
		catch { file.Dispose(); throw; }
	}

	private static bool SafeWingetId(string id) => Regex.IsMatch(id ?? "", @"\A[A-Za-z0-9][A-Za-z0-9.+_-]{0,199}\z");
	private static string WingetSource(string id) => Regex.IsMatch(id, @"\A(?:[A-Z0-9]{12}|XP[A-Z0-9]{12})\z") ? "msstore" : "winget";

	private async Task ExecuteItemAsync(StoreQueueItem item, StoreAppDef app, string downloadDir)
	{
		using var cts = new CancellationTokenSource();
		lock (_gate) { RequireCurrent(item); _activeCts = cts; }
		try { await ExecuteCurrentAsync(item, app, downloadDir, cts.Token).ConfigureAwait(false); }
		finally { lock (_gate) { if (ReferenceEquals(_activeCts, cts)) _activeCts = null; } }
	}

	private async Task ExecuteCurrentAsync(StoreQueueItem item, StoreAppDef app, string downloadDir, CancellationToken token)
	{
		var (wingetOk, _) = ProbeWinget();
		bool hasWinget = SafeWingetId(app.WingetId) && wingetOk;
		bool hasDirect = !string.IsNullOrWhiteSpace(app.DirectUrl) || !string.IsNullOrWhiteSpace(app.DynamicPageUrl);
		bool forcePackageSource = hasWinget && item.Mode != "download" && string.IsNullOrEmpty(app.PackageSha256);
		// Unpinned bytes from a website/mirror never become an automatic installation.
		// Prefer winget's exact, named source so a verified package can still be installed.
		if (hasDirect && !forcePackageSource)
		{
			Directory.CreateDirectory(downloadDir);
			string url = await ResolveDynamicDirectUrlAsync(app, token).ConfigureAwait(false);
			token.ThrowIfCancellationRequested();
			if (!string.IsNullOrWhiteSpace(url))
			{
				string? saved = await DownloadWithMirrorFallbackAsync(app, url, downloadDir, item, token).ConfigureAwait(false);
				token.ThrowIfCancellationRequested();
				if (!string.IsNullOrWhiteSpace(saved) && File.Exists(saved))
				{
					await HandleDirectAsync(item, app, saved, LaunchDirectAsync).ConfigureAwait(false);
					return;
				}
			}
		}
		if (hasWinget)
		{
			Directory.CreateDirectory(downloadDir);
			bool silentOrDownload = (!app.InteractiveOnly || item.Mode == "download");
			bool download = item.Mode == "download";
			if (!download) BeginHandoff(item, "交给指定软件源核验安装：" + app.WingetId);
			else UpdateItem(item, "downloading", 32, "winget 下载中", "指定软件源正在核验软件包");
			string args = download
				? $"download --id \"{app.WingetId}\" --exact --source {WingetSource(app.WingetId)} --download-directory \"{downloadDir}\" --accept-source-agreements --accept-package-agreements"
				: $"install --id \"{app.WingetId}\" --exact --source {WingetSource(app.WingetId)} {(silentOrDownload ? "--silent" : "--interactive")} --accept-source-agreements --accept-package-agreements";
			int code;
			try { code=await RunWingetAsync(args, item, download ? token : CancellationToken.None).ConfigureAwait(false); }
			catch (FileNotFoundException) { code=-1; }
			catch (System.ComponentModel.Win32Exception) { code=-1; }
			if (code == 0)
			{
				FinishItem(item, !download, false, download ? downloadDir : "", download ? "已下载至指定目录" : "安装程序已成功退出，正在重新检测");
				return;
			}
			// Package manager failure is not permission to execute an unverified direct file.
			if (forcePackageSource && hasDirect)
			{
				string url = await ResolveDynamicDirectUrlAsync(app, token).ConfigureAwait(false);
				string? saved = string.IsNullOrWhiteSpace(url) ? null : await DownloadWithMirrorFallbackAsync(app, url, downloadDir, item, token).ConfigureAwait(false);
				if (saved != null) { FinishItem(item, false, true, saved, "软件源安装未成功；直链已保存，未启动，请手动核验。"); return; }
			}
		}
		string fallbackUrl = !string.IsNullOrWhiteSpace(app.OfficialUrl) ? app.OfficialUrl : app.DirectUrl;
		if (Uri.TryCreate(fallbackUrl, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
		{
			// A direct payload URL is not an official landing page to open automatically.
			if (app.IsCustom || fallbackUrl.Equals(app.DirectUrl, StringComparison.OrdinalIgnoreCase) || HasInstallerExt(uri.AbsolutePath))
			{
				FinishItem(item, false, true, "", "未能核验安装包，请打开应用官方页面手动处理。");
				return;
			}
			BeginHandoff(item, "打开官方页面");
			Process.Start(new ProcessStartInfo { FileName = uri.ToString(), UseShellExecute = true })?.Dispose();
			FinishItem(item, false, true, "", "自动安装未完成，请在官网手动处理");
			return;
		}
		throw new InvalidOperationException("当前应用缺少可用下载或安装通路");
	}

	internal async Task HandleDirectAsync(StoreQueueItem item, StoreAppDef app, string saved,
		Func<StoreAppDef,string,bool,Task<int>> launch)
	{
		string ext = Path.GetExtension(saved).ToLowerInvariant();
		if (item.Mode == "download" || ext == ".zip" || ext == ".7z")
		{
			FinishItem(item, false, false, saved, "仅下载，未安装：" + Path.GetFileName(saved));
			return;
		}
		using var verified = VerifyForHandoff(app, saved, out bool mismatch);
		if (verified == null)
		{
			if (mismatch) throw new InvalidDataException("安装文件摘要与发布清单不符，已拒绝安装。");
			FinishItem(item, false, true, saved, "已保存文件；无可信包身份，未启动安装。请在下载目录手动核验。");
			return;
		}
		if (ext != ".exe" && ext != ".msi" && ext != ".msixbundle") throw new InvalidDataException("未授权的安装文件类型。");
		BeginHandoff(item, "安装包身份已核验，正在交给安装器");
		bool interactive=app.InteractiveOnly || ext == ".msixbundle";
		int code=await launch(app, saved, interactive).ConfigureAwait(false);
		bool reboot=ext == ".msi" && (code==3010 || code==1641);
		if(code!=0 && !reboot)throw new InvalidOperationException($"安装未成功（退出码 {code}）");
		FinishItem(item,!interactive,interactive,saved,interactive?"请在安装向导中继续，结束后刷新列表":
			reboot?"需重启后生效":"安装程序已成功退出，正在重新检测");
	}

	private static async Task<int> LaunchDirectAsync(StoreAppDef app,string saved,bool interactive)
	{
		if(interactive)
		{
			using var wizard=Process.Start(new ProcessStartInfo { FileName=saved,UseShellExecute=true });
			return wizard==null ? -1 : 0;
		}
		var psi = Path.GetExtension(saved).Equals(".msi",StringComparison.OrdinalIgnoreCase)
			? new ProcessStartInfo { FileName=Path.Combine(Environment.SystemDirectory,"msiexec.exe"),Arguments=$"/i \"{saved}\" /qn /norestart",UseShellExecute=true }
			: new ProcessStartInfo { FileName=saved,Arguments=string.IsNullOrWhiteSpace(app.SilentArgs)?"/S":app.SilentArgs,UseShellExecute=true };
		using var proc=Process.Start(psi) ?? throw new InvalidOperationException("安装程序未启动。");
		await proc.WaitForExitAsync().ConfigureAwait(false);
		return proc.ExitCode;
	}

	private async Task<int> RunWingetAsync(string args, StoreQueueItem item, CancellationToken ct)
	{
		using var p = new Process();
		p.StartInfo = new ProcessStartInfo { FileName = RegisteredWinget() ?? throw new FileNotFoundException("未找到已注册的微软软件包管理器。"), Arguments = args, UseShellExecute = false,
			RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
			StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
		lock (_gate)
		{
			RequireCurrent(item);
			if (!p.Start()) return -1;
			_activeProcess = p;
		}
		try
		{
			int step=32;
			p.OutputDataReceived += (_, e) =>
			{
				string line=e.Data?.Trim() ?? "";
				if(line.Length<3 || line[0] is '-' or '/' or '|' or '\\')return;
				lock(_gate)
				{
					if(!ReferenceEquals(_activeItem,item) || item.Status is not ("installing" or "downloading")) return;
					item.Progress=step=Math.Min(92,step+6);
					item.PhaseText=line.Length>36 ? line[..36]+"…" : line;
				}
				EmitQueue();
			};
			p.BeginOutputReadLine(); p.BeginErrorReadLine();
			await p.WaitForExitAsync(ct).ConfigureAwait(false);
			return p.ExitCode;
		}
		catch (OperationCanceledException)
		{
			// Only a cancellable download has this token; an installer is never killed.
			try { if (!p.HasExited) p.Kill(true); } catch { }
			throw;
		}
		finally { lock (_gate) { if (ReferenceEquals(_activeProcess, p)) _activeProcess = null; } }
	}

	private static string InferFileName(StoreAppDef app, HttpResponseMessage resp, string requestedUrl)
	{
		try
		{
			string? cdName = resp.Content.Headers.ContentDisposition?.FileNameStar ?? resp.Content.Headers.ContentDisposition?.FileName;
			if (!string.IsNullOrWhiteSpace(cdName))
			{
				string clean = Path.GetFileName(cdName.Trim('"', ' '));
				if (HasInstallerExt(clean)) return SanitizeFileName(clean);
			}
			Uri? finalUri = resp.RequestMessage?.RequestUri;
			if (finalUri != null)
			{
				string seg = Uri.UnescapeDataString(finalUri.AbsolutePath);
				if (seg.EndsWith("/download", StringComparison.OrdinalIgnoreCase))
				{
					seg = seg.Substring(0, seg.Length - "/download".Length);
				}
				string name = Path.GetFileName(seg);
				if (HasInstallerExt(name)) return SanitizeFileName(name);
			}
			if (Uri.TryCreate(requestedUrl, UriKind.Absolute, out Uri? orig))
			{
				string seg = Uri.UnescapeDataString(orig.AbsolutePath);
				if (seg.EndsWith("/download", StringComparison.OrdinalIgnoreCase))
				{
					seg = seg.Substring(0, seg.Length - "/download".Length);
				}
				string name = Path.GetFileName(seg);
				if (HasInstallerExt(name)) return SanitizeFileName(name);
			}
		}
		catch
		{
		}
		return $"{app.Id}-setup.exe";
	}

	private static bool HasInstallerExt(string name)
	{
		if (string.IsNullOrWhiteSpace(name)) return false;
		string ext = Path.GetExtension(name).ToLowerInvariant();
		return ext == ".exe" || ext == ".msi" || ext == ".zip" || ext == ".7z" || ext == ".msixbundle";
	}

	private static string SanitizeFileName(string name)
	{
		foreach (char c in Path.GetInvalidFileNameChars())
		{
			name = name.Replace(c, '_');
		}
		return name;
	}

	private static bool LooksLikeHtmlHeader(byte[] buf, int count)
	{
		if (count < 5) return false;
		int len = Math.Min(count, 64);
		string head = Encoding.ASCII.GetString(buf, 0, len).TrimStart().ToLowerInvariant();
		return head.StartsWith("<!doctype") || head.StartsWith("<html") || head.StartsWith("<?xml");
	}

	private async Task<string?> DownloadWithMirrorFallbackAsync(StoreAppDef app, string url, string downloadDir, StoreQueueItem item, CancellationToken ct)
	{
		bool isGithub = url.IndexOf("github.com/", StringComparison.OrdinalIgnoreCase) >= 0;
		string[] prefixes = isGithub ? MirrorPrefixes : new[] { string.Empty };

		foreach (string prefix in prefixes)
		{
			ct.ThrowIfCancellationRequested();
			string candidate = string.IsNullOrEmpty(prefix) ? url : prefix + url;
			string? partPath = null;
			bool completedMove = false;
			try
			{
				UpdateItem(item, "downloading", 10, string.IsNullOrEmpty(prefix) ? "官方直连" : "镜像加速",
					string.IsNullOrEmpty(prefix) ? "正在直连下载..." : "正在通过镜像加速下载...");

				using HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, candidate);
				req.Headers.TryAddWithoutValidation("User-Agent", DefaultUserAgent);
				if (!string.IsNullOrWhiteSpace(app.Referer))
				{
					req.Headers.TryAddWithoutValidation("Referer", app.Referer);
				}

				using HttpResponseMessage resp = await SharedHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
				if (!resp.IsSuccessStatusCode) continue;

				string fileName = InferFileName(app, resp, url);
				string outPath = Path.Combine(downloadDir, fileName);
				var partialCandidate = Path.Combine(downloadDir, Guid.NewGuid().ToString("N")+".part");
                long total = resp.Content.Headers.ContentLength ?? -1;
				bool rejectedHtml = false;
				await using (Stream src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
				await using (FileStream dst = new FileStream(partialCandidate, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true))
				{
					partPath = partialCandidate;
                    byte[] buf = new byte[65536];
                    long readTotal = 0;
					int lastPct = 10;
					Stopwatch sw = Stopwatch.StartNew();
					bool checkedHead = false;
					int n;
					using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    while (true)
                    {
                        idle.CancelAfter(TimeSpan.FromSeconds(45));
                        try { n = await src.ReadAsync(buf, 0, buf.Length, idle.Token).ConfigureAwait(false); }
                        catch(OperationCanceledException) when(!ct.IsCancellationRequested) { throw new TimeoutException("下载长时间无进度"); }
                        idle.CancelAfter(Timeout.Infinite);
                        if(n == 0) break;
						if (!checkedHead)
						{
							checkedHead = true;
							if (LooksLikeHtmlHeader(buf, n))
							{
								rejectedHtml = true;
								break;
							}
						}
						await dst.WriteAsync(buf, 0, n, ct).ConfigureAwait(false);
						readTotal += n;
						if (sw.ElapsedMilliseconds >= 260)
						{
							double mbps = (readTotal / 1048576.0) / Math.Max(0.1, sw.Elapsed.TotalSeconds);
							int pct = total > 0 ? (int)Math.Min(89, 10 + (readTotal * 79L / total)) : Math.Min(86, lastPct + 2);
							lastPct = pct;
							UpdateItem(item, "downloading", pct, $"{mbps:F1} MB/s", $"已下载 {readTotal / 1048576.0:F1} MB");
						}
					}
					if (!rejectedHtml && (readTotal <= 0 || (total >= 0 && readTotal != total))) throw new IOException("下载内容不完整");
                    await dst.FlushAsync(ct).ConfigureAwait(false);
				}

				if (rejectedHtml)
				{
					try { if (File.Exists(partPath)) File.Delete(partPath); } catch { }
					continue;
				}

				ct.ThrowIfCancellationRequested();
				for(int copy=1;;copy++)
                {
                    try { File.Move(partPath, outPath, overwrite: false); break; }
                    catch (IOException) when (copy < 1000 && File.Exists(outPath))
                    {
                        outPath = Path.Combine(downloadDir, $"{Path.GetFileNameWithoutExtension(fileName)} ({copy}){Path.GetExtension(fileName)}");
                    }
                }
				completedMove = true;
				return outPath;
			}
			catch (OperationCanceledException)
			{
				try { if (partPath != null && File.Exists(partPath)) File.Delete(partPath); } catch { }
				throw;
			}
			catch
			{
				try { if (partPath != null && File.Exists(partPath)) File.Delete(partPath); } catch { }
			}
			finally
			{
				if (!completedMove && partPath != null && File.Exists(partPath))
				{
					try { File.Delete(partPath); } catch { }
				}
			}
		}
		return null;
	}

	private void UpdateItem(StoreQueueItem item, string status, int progress, string speed, string phaseText)
	{
		lock (_gate)
		{
			if (item.Status == "cancelled") return;
			item.Status = status;
			item.Progress = Math.Clamp(progress, 0, 100);
			item.Speed = speed;
			item.PhaseText = phaseText;
			item.UpdatedAt = DateTimeOffset.Now;
		}
		EmitQueue();
	}
}
