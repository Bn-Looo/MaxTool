using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace MaxTool.App.Native;

internal static class WindowsOptimizeMachineProfile
{
	internal sealed record Rule(string Id, string Name, string Path, string Field, RegistryValueKind Kind, WindowsOptimizeCatalog.Choice[] Choices, string Note = "", string[]? ExtraPaths = null)
	{
		internal string[] Paths
		{
			get
			{
				if (ExtraPaths != null)
				{
					string path = Path;
					string[] extraPaths = ExtraPaths;
					int num = 0;
					string[] array = new string[1 + extraPaths.Length];
					array[num] = path;
					num++;
					ReadOnlySpan<string> readOnlySpan = new ReadOnlySpan<string>(extraPaths);
					readOnlySpan.CopyTo(new Span<string>(array).Slice(num, readOnlySpan.Length));
					num += readOnlySpan.Length;
					return array;
				}
				return new string[1] { Path };
			}
		}

		[CompilerGenerated]
		private bool PrintMembers(StringBuilder builder)
		{
			RuntimeHelpers.EnsureSufficientExecutionStack();
			builder.Append("Id = ");
			builder.Append((object?)Id);
			builder.Append(", Name = ");
			builder.Append((object?)Name);
			builder.Append(", Path = ");
			builder.Append((object?)Path);
			builder.Append(", Field = ");
			builder.Append((object?)Field);
			builder.Append(", Kind = ");
			builder.Append(Kind.ToString());
			builder.Append(", Choices = ");
			builder.Append(Choices);
			builder.Append(", Note = ");
			builder.Append((object?)Note);
			builder.Append(", ExtraPaths = ");
			builder.Append(ExtraPaths);
			return true;
		}
	}

	internal interface IBackend
	{
		string? VersionBlock();

		bool CanWrite(Rule rule);

		string Read(Rule rule);

		bool CompareAndWrite(Rule rule, string expected, string target);
	}

	private sealed class LocalMachine : IBackend
	{
		public string? VersionBlock()
		{
			VersionInfo versionInfo = default(VersionInfo);
			versionInfo.Size = (uint)Marshal.SizeOf<VersionInfo>();
			VersionInfo version = versionInfo;
			if (!Environment.Is64BitOperatingSystem || RtlGetVersion(ref version) != 0 || !SupportsVersion(version.Major, version.Build, version.ProductType))
			{
				return "此整机兼容项未在当前 Windows 版本启用。";
			}
			return null;
		}

		public bool CanWrite(Rule rule)
		{
			if (!IsAuthorizedAdministrator())
			{
				return false;
			}
			try
			{
				using RegistryKey registryKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
				using RegistryKey? registryKey2 = registryKey.OpenSubKey(rule.Path, RegistryRights.QueryValues | RegistryRights.SetValue);
				return registryKey2 != null;
			}
			catch (UnauthorizedAccessException)
			{
				return false;
			}
			catch (SecurityException)
			{
				return false;
			}
		}

		public string Read(Rule rule)
		{
			using RegistryKey root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
			return ReadAtRoot(root, rule);
		}

		public bool CompareAndWrite(Rule rule, string expected, string target)
		{
			if (VersionBlock() != null || !IsAuthorizedAdministrator())
			{
				return false;
			}
			using RegistryKey root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
			return WriteAtRoot(root, rule, expected, target);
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

	internal const string Unset = "unset";

	internal const string GpuNote = "微软文档说明 Windows 不使用此旧值调度 GPU；仅保存旧配置值，不会提升 GPU 优先级或帧率。";

	private const string Scope = "整台 Windows 电脑，包括其他用户；仅核对存储，不会重启系统、服务或切换线程优先级";

	private const string Quantum = "SYSTEM\\CurrentControlSet\\Control\\PriorityControl";

	private const string Profile = "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile";

	private const string Games = "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile\\Tasks\\Games";

	private const string Services = "SYSTEM\\CurrentControlSet\\Services";

	private static readonly Rule[] Rules = new Rule[36]
	{
		new Rule("machine.cpu.foreground-quantum", "整机前后台处理器时间分配", "SYSTEM\\CurrentControlSet\\Control\\PriorityControl", "Win32PrioritySeparation", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("38", "前台应用档（38）"),
			new WindowsOptimizeCatalog.Choice("24", "后台服务档（24）")
		}),
		new Rule("machine.mmcss.responsiveness", "多媒体调度为低优先级任务保留的比例", "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile", "SystemResponsiveness", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("10", "10%"),
			new WindowsOptimizeCatalog.Choice("20", "20%")
		}),
		new Rule("machine.mmcss.games-priority", "MMCSS Games 配置的任务优先级值", "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile\\Tasks\\Games", "Priority", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("6", "配置值 6"),
			new WindowsOptimizeCatalog.Choice("2", "配置值 2")
		}, "只涉及已加入 MMCSS Games 的线程；类别为 High 时，Windows 将此字段按 2 处理。"),
		new Rule("machine.mmcss.games-category", "MMCSS Games 配置的调度类别", "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile\\Tasks\\Games", "Scheduling Category", RegistryValueKind.String, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("High", "High（高）"),
			new WindowsOptimizeCatalog.Choice("Medium", "Medium（中）")
		}, "只涉及已加入 MMCSS Games 的线程；High 时 Windows 将任务优先级字段按 2 处理。"),
		new Rule("machine.mmcss.games-gpu-legacy", "MMCSS Games 的旧 GPU 优先级配置值", "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile\\Tasks\\Games", "GPU Priority", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("8", "仅保存旧值 8"),
			new WindowsOptimizeCatalog.Choice("2", "仅保存旧值 2")
		}, "微软文档说明 Windows 不使用此旧值调度 GPU；仅保存旧配置值，不会提升 GPU 优先级或帧率。"),
		new Rule("machine.service.xbox-networking", "Xbox Live 网络服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\XboxNetApiSvc", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动（推荐）"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.sensor-monitoring", "传感器监视服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\SensrSvc", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动（推荐）"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.sensor-data", "传感器数据服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\SensorDataService", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动（推荐）"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.ai-fabric", "Windows AI 基础结构服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\WSAIFabricSvc", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用（推荐）"),
			new WindowsOptimizeCatalog.Choice("3", "手动"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.print-spooler", "打印后台处理程序服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\Spooler", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动"),
			new WindowsOptimizeCatalog.Choice("2", "自动（推荐）")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.compatibility-assistant", "程序兼容性助手服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\PcaSvc", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动（推荐）"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.error-reporting", "Windows 错误报告服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\WerSvc", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动（推荐）"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.geolocation", "地理位置服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\lfsvc", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动（推荐）"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.retail-demo", "零售演示模式服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\RetailDemo", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动（推荐）"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.insider", "Windows 预览体验服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\wisvc", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动（推荐）"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.phone", "电话服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\PhoneSvc", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动（推荐）"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.wallet", "钱包服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\WalletService", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.maps-broker", "地图服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\MapsBroker", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动"),
			new WindowsOptimizeCatalog.Choice("2", "自动（推荐）")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.fax", "传真服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\Fax", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用（推荐）"),
			new WindowsOptimizeCatalog.Choice("3", "手动"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.wmp-network", "Windows Media Player 网络共享服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\WMPNetworkSvc", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用（推荐）"),
			new WindowsOptimizeCatalog.Choice("3", "手动"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.mixed-reality", "混合现实 OpenXR 服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\MixedRealityOpenXRSvc", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动（推荐）"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.mobile-hotspot", "移动热点服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\icssvc", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动（推荐）"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.sms-router", "短信路由服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\SmsRouter", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动（推荐）"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.payments-nfc", "支付与 NFC 服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\SEMgrSvc", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动（推荐）"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.smart-card", "智能卡服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\SCardSvr", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动（推荐）"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。", new string[2] { "SYSTEM\\CurrentControlSet\\Services\\ScDeviceEnum", "SYSTEM\\CurrentControlSet\\Services\\SCPolicySvc" }),
		new Rule("machine.service.parental-controls", "家长控制服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\WpcMonSvc", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动（推荐）"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.spot-verifier", "Spot Verifier 服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\svsvc", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动（推荐）"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.remote-access-manager", "远程访问连接管理器服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\RasMan", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动（推荐）"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.remote-access-auto", "远程访问自动连接管理器服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\RasAuto", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动（推荐）"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.remote-desktop-configuration", "远程桌面配置服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\SessionEnv", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动（推荐）"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.remote-desktop-port-redirector", "远程桌面服务用户模式端口重定向器启动类型", "SYSTEM\\CurrentControlSet\\Services\\UmRdpService", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动（推荐）"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.xbox-game-save", "Xbox Live 游戏保存服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\XblGameSave", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动（推荐）"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.service.biometric", "Windows 生物识别服务启动类型", "SYSTEM\\CurrentControlSet\\Services\\WbioSrvc", "Start", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("4", "禁用"),
			new WindowsOptimizeCatalog.Choice("3", "手动（推荐）"),
			new WindowsOptimizeCatalog.Choice("2", "自动")
		}, "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。"),
		new Rule("machine.power.hibernation", "休眠", "SYSTEM\\CurrentControlSet\\Control\\Power", "HibernateEnabled", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("unset", "已启用（Windows 默认）"),
			new WindowsOptimizeCatalog.Choice("1", "已启用（显式值 1）"),
			new WindowsOptimizeCatalog.Choice("0", "已禁用")
		}, "只保存整机休眠开关并读回，不删除或创建休眠文件，不重启；实际电源菜单与休眠是否可用由 Windows 决定。"),
		new Rule("machine.installer.coinstallers", "驱动程序协同安装程序", "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Device Installer", "DisableCoInstallers", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("unset", "允许（Windows 默认）"),
			new WindowsOptimizeCatalog.Choice("0", "允许（显式值 0）"),
			new WindowsOptimizeCatalog.Choice("1", "禁用驱动程序协同安装程序")
		}, "只保存整机协同安装开关并读回，不卸载已安装的厂商软件，不阻止标准驱动程序安装。"),
		new Rule("machine.account.netplwiz-autologin", "在用户账户中显示自动登录选项", "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\PasswordLess\\Device", "DevicePasswordLessBuildVersion", RegistryValueKind.DWord, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("2", "隐藏自动登录选项（Windows 默认）"),
			new WindowsOptimizeCatalog.Choice("0", "显示经典自动登录选项")
		}, "只保存 netplwiz 复选框的整机显示兼容值；不收集或保存任何密码，不改账户实际登录方式。")
	};

	internal const string ServiceNote = "只保存服务注册表的启动类型并读回，不启动、停止或重启服务；相关功能是否可用由 Windows 决定。";

	private static readonly IBackend Live = new LocalMachine();

	internal static IEnumerable<WindowsOptimizeCatalog.Setting> CreateRows()
	{
		return Rules.Select((Rule r) => new WindowsOptimizeCatalog.Setting(r.Id, r.Name, WindowsOptimizeCatalog.Argument.MachineProfile, 0u, 0u, r.Choices));
	}

	internal static Rule Definition(WindowsOptimizeCatalog.Setting s)
	{
		WindowsOptimizeCatalog.Setting s2 = s;
		return Rules.First((Rule r) => r.Id == s2.Id && s2.Kind == WindowsOptimizeCatalog.Argument.MachineProfile);
	}

	internal static bool GuardLegacy(string path, string field, out string id)
	{
		string path2 = path;
		string field2 = field;
		id = "";
		if (!path2.StartsWith("HKEY_LOCAL_MACHINE\\", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		id = Rules.FirstOrDefault(delegate(Rule r)
		{
			string text = path2;
			int length = "HKEY_LOCAL_MACHINE\\".Length;
			return text.Substring(length, text.Length - length).Equals(r.Path, StringComparison.OrdinalIgnoreCase) && field2.Equals(r.Field, StringComparison.OrdinalIgnoreCase);
		})?.Id ?? "";
		return id.Length > 0;
	}

	internal static bool AcceptsOriginal(Rule rule, string raw)
	{
		if (raw == "unset")
		{
			return true;
		}
		if (rule.Kind == RegistryValueKind.String)
		{
			switch (raw)
			{
			case "High":
			case "Medium":
			case "Low":
				return true;
			default:
				return false;
			}
		}
		if (!uint.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var result) || WindowsOptimizeCatalog.Number(result) != raw)
		{
			return false;
		}
		switch (rule.Id)
		{
		case "machine.cpu.foreground-quantum":
			if (result != 2 && result != 24 && result != 38)
			{
				return false;
			}
			return true;
		case "machine.mmcss.responsiveness":
			if (result >= 10)
			{
				return result <= 99;
			}
			return false;
		case "machine.mmcss.games-priority":
			if (result >= 1)
			{
				return result <= 8;
			}
			return false;
		case "machine.mmcss.games-gpu-legacy":
			return result <= 31;
		case "machine.service.mobile-hotspot":
		case "machine.service.xbox-game-save":
		case "machine.service.payments-nfc":
		case "machine.service.error-reporting":
		case "machine.service.xbox-networking":
		case "machine.service.parental-controls":
		case "machine.service.sensor-monitoring":
		case "machine.service.retail-demo":
		case "machine.service.sensor-data":
		case "machine.service.wmp-network":
		case "machine.service.geolocation":
		case "machine.service.maps-broker":
		case "machine.service.ai-fabric":
		case "machine.service.biometric":
		case "machine.service.mixed-reality":
		case "machine.service.print-spooler":
		case "machine.service.spot-verifier":
		case "machine.service.smart-card":
		case "machine.service.sms-router":
		case "machine.service.remote-access-auto":
		case "machine.service.compatibility-assistant":
		case "machine.service.insider":
		case "machine.service.phone":
		case "machine.service.wallet":
		case "machine.service.fax":
		case "machine.service.remote-access-manager":
		case "machine.service.remote-desktop-configuration":
		case "machine.service.remote-desktop-port-redirector":
			return result <= 4;
		case "machine.installer.coinstallers":
		case "machine.power.hibernation":
			return result <= 1;
		case "machine.account.netplwiz-autologin":
			if (result != 0 && result != 2)
			{
				return false;
			}
			return true;
		default:
			return false;
		}
	}

	internal static bool IsService(Rule rule)
	{
		return rule.Id.StartsWith("machine.service.", StringComparison.Ordinal);
	}

	internal static string Describe(WindowsOptimizeCatalog.Setting row, string raw)
	{
		if (IsService(Definition(row)))
		{
			switch (raw)
			{
			default:
				if (raw.Length == 0)
				{
					break;
				}
				goto case null;
			case null:
				if (!(raw == "unsupported"))
				{
					return "服务启动类型：" + raw;
				}
				break;
			case "unset":
				return "未显式设置（服务按手动启动处理）";
			case "missing":
				return "未安装";
			case "0":
				return "引导启动（0，仅供查看）";
			case "1":
				return "系统启动（1，仅供查看）";
			}
			return "未确认";
		}
		switch (raw)
		{
		default:
			if (raw.Length != 0)
			{
				goto case null;
			}
			goto IL_00d5;
		case null:
			if (!(raw == "unsupported"))
			{
				break;
			}
			goto IL_00d5;
		case "unset":
			return "未显式设置（该值不存在）";
		case "2":
			{
				if (row.Id == "machine.cpu.foreground-quantum")
				{
					return "旧版前台档可识别值 2";
				}
				break;
			}
			IL_00d5:
			return "未确认";
		}
		return "原配置值：" + raw;
	}

	internal static PreferenceReading Read(WindowsOptimizeCatalog.Setting row, IBackend? backend = null)
	{
		Rule rule = Definition(row);
		IBackend backend2 = backend ?? Live;
		string? text = backend2.VersionBlock();
		string scope = "整台 Windows 电脑，包括其他用户；仅核对存储，不会重启系统、服务或切换线程优先级" + ((rule.Note.Length == 0) ? "" : ("。" + rule.Note));
		if (text != null)
		{
			return new PreferenceReading("", Array.Empty<WindowsOptimizeCatalog.Choice>(), text, scope);
		}
		string text2 = backend2.Read(rule);
		string? guard = ((text2 == "missing") ? "当前系统未安装此服务或组件，仅供查看。" : ((!AcceptsOriginal(rule, text2)) ? ((row.Id == "machine.mmcss.responsiveness" && text2 == "100") ? "当前存储值为 100，微软说明会禁用 MMCSS；本项保持只读，不生成可能写回禁用值的记录。" : "当前存储类型或值不受支持，无法保证原样还原，不会改变。") : ((!backend2.CanWrite(rule)) ? "没有当前账户的管理员授权或设置本身无写权限；仅供查看。MaxTool 不提升权限。" : null)));
		return new PreferenceReading(text2, row.Choices, guard, scope);
	}

	internal static bool Request(WindowsOptimizeCatalog.Setting row, string expected, string target, IBackend? backend = null)
	{
		Rule rule = Definition(row);
		IBackend backend2 = backend ?? Live;
		if (AcceptsOriginal(rule, expected) && AcceptsOriginal(rule, target) && expected != target && backend2.VersionBlock() == null && backend2.CanWrite(rule) && backend2.CompareAndWrite(rule, expected, target))
		{
			return backend2.Read(rule) == target;
		}
		return false;
	}

	internal static string ReadAtRoot(RegistryKey root, Rule rule)
	{
		Rule rule2 = rule;
		if (!Rules.Any((Rule r) => (object)r == rule2))
		{
			throw new InvalidOperationException();
		}
		using RegistryKey? registryKey = root.OpenSubKey(rule2.Path, writable: false);
		if (registryKey == null)
		{
			return "missing";
		}
		string text = TypedRead(registryKey, rule2);
		foreach (string item in rule2.Paths.Skip(1))
		{
			using RegistryKey? registryKey2 = root.OpenSubKey(item, writable: false);
			if (registryKey2 == null || TypedRead(registryKey2, rule2) != text)
			{
				return "unsupported";
			}
		}
		return text;
	}

	internal static bool WriteAtRoot(RegistryKey root, Rule rule, string expected, string target)
	{
		Rule rule2 = rule;
		string target2 = target;
		if (!Rules.Any((Rule r) => (object)r == rule2) || expected == target2 || !AcceptsOriginal(rule2, expected) || !AcceptsOriginal(rule2, target2))
		{
			return false;
		}
		List<RegistryKey> list = new List<RegistryKey>();
		try
		{
			string[] paths = rule2.Paths;
			foreach (string name in paths)
			{
				RegistryKey? registryKey = root.OpenSubKey(name, RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryRights.QueryValues | RegistryRights.SetValue);
				if (registryKey == null)
				{
					return false;
				}
				list.Add(registryKey);
				if (TypedRead(registryKey, rule2) != expected)
				{
					return false;
				}
			}
			foreach (RegistryKey item in list)
			{
				if (target2 == "unset")
				{
					item.DeleteValue(rule2.Field, throwOnMissingValue: true);
				}
				else
				{
					item.SetValue(rule2.Field, (rule2.Kind == RegistryValueKind.String) ? target2 : ((object)(int)uint.Parse(target2, CultureInfo.InvariantCulture)), rule2.Kind);
				}
			}
			return list.All((RegistryKey key) => TypedRead(key, rule2) == target2);
		}
		finally
		{
			foreach (RegistryKey item2 in list)
			{
				item2.Dispose();
			}
		}
	}

	private static string TypedRead(RegistryKey key, Rule rule)
	{
		object? value = key.GetValue(rule.Field, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
		if (value == null)
		{
			return "unset";
		}
		if (key.GetValueKind(rule.Field) != rule.Kind)
		{
			return "unsupported";
		}
		object obj = value;
		if (!(obj is int n))
		{
			if (obj is string text && rule.Kind == RegistryValueKind.String && AcceptsOriginal(rule, text))
			{
				return text;
			}
		}
		else if (rule.Kind == RegistryValueKind.DWord)
		{
			return WindowsOptimizeCatalog.Number((uint)n);
		}
		return "unsupported";
	}

	internal static bool SupportsVersion(uint major, uint build, byte kind)
	{
		bool flag = major == 10 && kind == 1;
		if (flag)
		{
			bool flag2;
			switch (build)
			{
			case 22621u:
			case 22631u:
			case 26100u:
			case 26200u:
			case 26300u:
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

	internal static bool IsAuthorizedAdministrator()
	{
		if (!OperatingSystem.IsWindows() || !Environment.UserInteractive)
		{
			return false;
		}
		try
		{
			using WindowsIdentity? windowsIdentity = WindowsIdentity.GetCurrent(ifImpersonating: true);
			if (windowsIdentity != null)
			{
				return false;
			}
			using WindowsIdentity windowsIdentity2 = WindowsIdentity.GetCurrent();
			return windowsIdentity2.User != null && !windowsIdentity2.IsSystem && !windowsIdentity2.IsAnonymous && new WindowsPrincipal(windowsIdentity2).IsInRole(WindowsBuiltInRole.Administrator);
		}
		catch (SecurityException)
		{
			return false;
		}
		catch (UnauthorizedAccessException)
		{
			return false;
		}
	}

	[DllImport("ntdll.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int RtlGetVersion(ref VersionInfo version);
}
