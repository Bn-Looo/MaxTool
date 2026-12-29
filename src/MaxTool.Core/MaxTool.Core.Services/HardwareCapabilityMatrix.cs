using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Win32;

namespace MaxTool.Core.Services;

public static class HardwareCapabilityMatrix
{
	public static HardwareFingerprint BuildFingerprint(string? board, string? cpuName, string? smuVersion, string? pmTableVersion, string? gpuVendor)
	{
		var (family, model, stepping, text) = ReadCpuIdentity();
		var (platformFamily, platformKind) = ClassifyPlatform(family, model, cpuName, gpuVendor);
		return new HardwareFingerprint(ResolveCpuVendor(text, cpuName), family, model, stepping, text, platformFamily, platformKind, (board ?? string.Empty).Trim(), (smuVersion ?? string.Empty).Trim(), (pmTableVersion ?? string.Empty).Trim());
	}

	public static IReadOnlyList<CapabilityEntry> Probe(HardwareFingerprint fp, bool serviceRunning, bool smuReady, bool ecReady, bool pawnIoInstalled, bool gpdControllerConnected, bool elevated, string? gpuVendor = null, bool hasVendorFanBackend = false, string? vendorFanProvider = null)
	{
		List<CapabilityEntry> list = new List<CapabilityEntry>();
		bool num = fp.CpuVendor.Equals("AMD", StringComparison.OrdinalIgnoreCase);
		bool isIntel = fp.CpuVendor.Equals("Intel", StringComparison.OrdinalIgnoreCase);
		bool flag = fp.PlatformKind == "APU";
		bool flag2 = fp.PlatformKind == "chiplet";
		if (isIntel && smuReady && fp.PmTableVersion.Contains("Intel-RAPL", StringComparison.OrdinalIgnoreCase))
		{
			list.Add(new CapabilityEntry("tdp", "功耗墙（TDP 直写）", CapStatus.Likely, "intel-rapl-msr", $"平台={fp.PlatformFamily} PM表={fp.PmTableVersion}", "Intel RAPL MSR 0x610 通路已就绪；是否解锁取决于 BIOS Lock 位，以实际写入回执为准"));
		}
		else if (!num)
		{
			list.Add(new CapabilityEntry("tdp", "功耗墙（TDP 直写）", CapStatus.Unsupported, string.Empty, "cpuVendor=" + fp.CpuVendor, "非 AMD 平台，DPTC/PBO 两条通路都不存在；界面应显示为不可调，而不是写了没反应"));
		}
		else if (flag)
		{
			bool flag3 = !string.IsNullOrWhiteSpace(fp.PmTableVersion);
			list.Add((flag3 && smuReady) ? new CapabilityEntry("tdp", "功耗墙（TDP 直写）", CapStatus.Likely, "smu-dptc", $"平台={fp.PlatformFamily} 族={fp.Family:X2}h 型号={fp.Model:X2}h PM表={fp.PmTableVersion} SMU={fp.SmuVersion}", "APU 平台走 MP1 DPTC；本机未做写入回读校验，因此标记为可能可用") : new CapabilityEntry("tdp", "功耗墙（TDP 直写）", CapStatus.Unknown, "smu-dptc", $"平台={fp.PlatformFamily} SMU就绪={smuReady} PM表={(string.IsNullOrWhiteSpace(fp.PmTableVersion) ? "未读到" : fp.PmTableVersion)}", "平台看起来是 APU，但缺 SMU 或 PM 表证据，无法判定"));
		}
		else if (flag2)
		{
			list.Add(new CapabilityEntry("tdp", "功耗墙（TDP 直写）", CapStatus.Unsupported, "smu-pbo", $"平台={fp.PlatformFamily} 族={fp.Family:X2}h 型号={fp.Model:X2}h", "小芯片（chiplet）平台没有 APU DPTC 命令族；这类平台要写字必须走 PPT/PBO 通路，当前版本尚未实现"));
		}
		else
		{
			list.Add(new CapabilityEntry("tdp", "功耗墙（TDP 直写）", CapStatus.Unknown, string.Empty, $"族={fp.Family:X2}h 型号={fp.Model:X2}h 未归类", "平台族未识别，无法判断该用哪条通路"));
		}
		bool flag4 = DeviceProfileDetector.IsSupportedGpdEcBoard(fp.Board);
		if (ecReady && flag4)
		{
			list.Add(new CapabilityEntry("fan", "风扇转速与曲线", CapStatus.Supported, "ec-gpd", "主板=" + fp.Board + " 命中 GPD EC 表 | EC就绪=True", "GPD EC 通道可读写"));
		}
		else if (ecReady && hasVendorFanBackend)
		{
			string prov = string.IsNullOrWhiteSpace(vendorFanProvider) ? "asus-atkacpi" : vendorFanProvider;
			list.Add(new CapabilityEntry("fan", "风扇转速与曲线", CapStatus.Supported, prov, "主板=" + fp.Board + " 命中品牌原生接口 | EC就绪=True", "已通过品牌官方接口（" + prov + "）接入双风扇读取与温控"));
		}
		else if (ecReady)
		{
			list.Add(new CapabilityEntry("fan", "风扇转速与曲线", CapStatus.Likely, "ec-generic", "主板=" + fp.Board + " 未命中机型表 | EC就绪=True", "EC 句柄可用但主板不在已知表内，寄存器布局未验证，只能当实验性通路"));
		}
		else
		{
			list.Add(new CapabilityEntry("fan", "风扇转速与曲线", CapStatus.Unsupported, string.Empty, $"EC就绪=False PawnIO={pawnIoInstalled} 服务={serviceRunning}", "没有 EC 读写通道，风扇曲线与转速读数无法生效"));
		}
		if ((gpuVendor ?? string.Empty).Equals("AMD", StringComparison.OrdinalIgnoreCase))
		{
			list.Add(new CapabilityEntry("gpu-telemetry", "GPU 功耗/频率遥测", CapStatus.Supported, "adl2", "GPU厂商=AMD", "AMD ADL2 后端已接入"));
		}
		else if ((gpuVendor ?? string.Empty).Equals("NVIDIA", StringComparison.OrdinalIgnoreCase))
		{
			list.Add(new CapabilityEntry("gpu-telemetry", "GPU 功耗/频率遥测", CapStatus.Supported, "nvml", "GPU厂商=NVIDIA", "NVIDIA NVML 遥测后端已接入"));
		}
		else if ((gpuVendor ?? string.Empty).Length > 0)
		{
			list.Add(new CapabilityEntry("gpu-telemetry", "GPU 功耗/频率遥测", CapStatus.Unsupported, string.Empty, "GPU厂商=" + gpuVendor, "该厂商遥测后端（IGCL）尚未接入，界面应显示 -- 而不是 0"));
		}
		else
		{
			list.Add(new CapabilityEntry("gpu-telemetry", "GPU 功耗/频率遥测", CapStatus.Unknown, string.Empty, "GPU型号未识别", "未识别显卡厂商"));
		}
		list.Add(gpdControllerConnected
			? new CapabilityEntry("backkeys", "机身背键与手柄映射", CapStatus.Supported, "gpd-controller", "GPD 手柄已连接", "可读可写背键")
			: (flag4
				? new CapabilityEntry("backkeys", "机身背键与手柄映射", CapStatus.Unsupported, string.Empty, "GPD 主板已识别，未检测到 V2 手柄 (2F24:0137)", "GPD V1 手柄机型（如 Win Mini 2023 / Win 4 7840U）或手柄开关未拨至手柄模式时不支持板载背键直写，功耗/风扇/通用手柄映射均正常")
				: new CapabilityEntry("backkeys", "机身背键与手柄映射", CapStatus.Unsupported, string.Empty, "GPD 手柄未连接", "非 GPD 手柄机型，背键功能不适用")));
		list.Add(OperatingSystem.IsWindows() ? new CapabilityEntry("core-parking", "免重启软关核（核心停泊）", CapStatus.Supported, "windows-power", "SUB_PROCESSOR CPMINCORES/CPMAXCORES", "Windows 全平台通用软关核，无需重启；不同于 BIOS 物理硬关核") : new CapabilityEntry("core-parking", "免重启软关核（核心停泊）", CapStatus.Unsupported, string.Empty, "非 Windows 平台", "核心停泊仅支持 Windows"));
		if (num && smuReady)
		{
			list.Add(new CapabilityEntry("cpu-undervolt", "CPU 降压（AMD SMU CO）", CapStatus.Likely, "amd-smu-co", "SMU 就绪=" + smuReady + " 平台=" + fp.PlatformFamily, "默认关闭且启动时不自动握手，需在「系统设置 → 关核与降压」主动探测"));
		}
		else if (fp.CpuVendor.Equals("Intel", StringComparison.OrdinalIgnoreCase) && pawnIoInstalled)
		{
			list.Add(new CapabilityEntry("cpu-undervolt", "CPU 降压（Intel MSR 0x150）", CapStatus.Unknown, "intel-msr-150", "PawnIO=" + pawnIoInstalled, "是否解锁取决于 BIOS Undervolt Protection 与核心隔离 (VBS)，需用户主动探测"));
		}
		else
		{
			list.Add(new CapabilityEntry("cpu-undervolt", "CPU 降压（CO / 电压偏移）", CapStatus.Unsupported, string.Empty, "CPU=" + fp.CpuVendor + " SMU=" + smuReady + " PawnIO=" + pawnIoInstalled, "未检测到可用降压通道"));
		}
		if (!elevated)
		{
			list.Add(new CapabilityEntry("privilege", "管理员权限", CapStatus.Unsupported, string.Empty, "进程非管理员", "风扇与功耗写操作全部不可用"));
		}
		if (!serviceRunning)
		{
			list.Add(new CapabilityEntry("service", "硬件控制服务", CapStatus.Unsupported, string.Empty, "服务未运行", "所有硬件写操作会退化为只读"));
		}
		return list;
	}

	public static string FormatText(HardwareFingerprint fp, IReadOnlyList<CapabilityEntry> entries)
	{
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.AppendLine("  指纹: " + fp.Key);
		StringBuilder stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder3 = stringBuilder2;
		StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(30, 5, stringBuilder2);
		handler.AppendLiteral("  CPU: ");
		handler.AppendFormatted(fp.CpuIdentifier);
		handler.AppendLiteral(" (族 0x");
		handler.AppendFormatted(fp.Family, "X2");
		handler.AppendLiteral(" 型号 0x");
		handler.AppendFormatted(fp.Model, "X2");
		handler.AppendLiteral(" 步进 0x");
		handler.AppendFormatted(fp.Stepping, "X2");
		handler.AppendLiteral(" 厂商 ");
		handler.AppendFormatted(fp.CpuVendor);
		handler.AppendLiteral(")");
		stringBuilder3.AppendLine(ref handler);
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder4 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(9, 2, stringBuilder2);
		handler.AppendLiteral("  平台: ");
		handler.AppendFormatted(fp.PlatformFamily);
		handler.AppendLiteral(" / ");
		handler.AppendFormatted(fp.PlatformKind);
		stringBuilder4.AppendLine(ref handler);
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder5 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(6, 1, stringBuilder2);
		handler.AppendLiteral("  主板: ");
		handler.AppendFormatted(string.IsNullOrWhiteSpace(fp.Board) ? "(未读到)" : fp.Board);
		stringBuilder5.AppendLine(ref handler);
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder6 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(15, 2, stringBuilder2);
		handler.AppendLiteral("  SMU: ");
		handler.AppendFormatted(string.IsNullOrWhiteSpace(fp.SmuVersion) ? "(未读到)" : fp.SmuVersion);
		handler.AppendLiteral(" | PM表: ");
		handler.AppendFormatted(string.IsNullOrWhiteSpace(fp.PmTableVersion) ? "(未读到)" : fp.PmTableVersion);
		stringBuilder6.AppendLine(ref handler);
		stringBuilder.AppendLine("  逐项:");
		foreach (CapabilityEntry entry in entries)
		{
			stringBuilder2 = stringBuilder;
			StringBuilder stringBuilder7 = stringBuilder2;
			handler = new StringBuilder.AppendInterpolatedStringHandler(15, 3, stringBuilder2);
			handler.AppendLiteral("    ");
			handler.AppendFormatted<string>(entry.Label, -16);
			handler.AppendLiteral(" ");
			handler.AppendFormatted<string>(StatusText(entry.Status), -6);
			handler.AppendLiteral(" provider=");
			handler.AppendFormatted(string.IsNullOrWhiteSpace(entry.Provider) ? "-" : entry.Provider);
			stringBuilder7.AppendLine(ref handler);
			stringBuilder2 = stringBuilder;
			StringBuilder stringBuilder8 = stringBuilder2;
			handler = new StringBuilder.AppendInterpolatedStringHandler(10, 1, stringBuilder2);
			handler.AppendLiteral("      证据: ");
			handler.AppendFormatted(entry.Evidence);
			stringBuilder8.AppendLine(ref handler);
			stringBuilder2 = stringBuilder;
			StringBuilder stringBuilder9 = stringBuilder2;
			handler = new StringBuilder.AppendInterpolatedStringHandler(10, 1, stringBuilder2);
			handler.AppendLiteral("      说明: ");
			handler.AppendFormatted(entry.Detail);
			stringBuilder9.AppendLine(ref handler);
		}
		return stringBuilder.ToString();
	}

	public static string StatusText(CapStatus status)
	{
		return status switch
		{
			CapStatus.Supported => "可用", 
			CapStatus.Likely => "可能可用", 
			CapStatus.Unsupported => "不可用", 
			_ => "无法判定", 
		};
	}

	public static string StatusKey(CapStatus status)
	{
		return status switch
		{
			CapStatus.Supported => "ok", 
			CapStatus.Likely => "warn", 
			CapStatus.Unsupported => "fail", 
			_ => "unknown", 
		};
	}

	private static (string Family, string Kind) ClassifyPlatform(int family, int model, string? cpuName, string? gpuVendor)
	{
		string text = cpuName ?? string.Empty;
		switch (family)
		{
		case 26:
			if (model >= 112 && model <= 127)
			{
				return (Family: "Strix Halo（APU · 统一内存）", Kind: "APU");
			}
			if (model >= 64 && model <= 95)
			{
				return (Family: "Granite Ridge / Fire Range（chiplet）", Kind: "chiplet");
			}
			if (model >= 96 && model <= 111)
			{
				return (Family: "Krackan / Strix Point 系（APU）", Kind: "APU");
			}
			return (Family: "Zen5 未分类", Kind: string.Empty);
		case 25:
		{
			bool flag;
			switch (model)
			{
			case 68:
			case 116:
			case 120:
			case 124:
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			if (flag)
			{
				return (Family: "Phoenix / Hawk Point（APU）", Kind: "APU");
			}
			if ((uint)(model - 96) <= 15u)
			{
				return (Family: "Dragon Range（chiplet）", Kind: "chiplet");
			}
			return (Family: "Zen3/Zen4 未分类", Kind: string.Empty);
		}
		case 23:
			return (Family: "Zen1/Zen2", Kind: string.Empty);
		default:
			if (text.Contains("Intel", StringComparison.OrdinalIgnoreCase) || text.Contains("Core", StringComparison.OrdinalIgnoreCase))
			{
				return (Family: "Intel 平台", Kind: "other");
			}
			if (text.Contains("Snapdragon", StringComparison.OrdinalIgnoreCase) || text.Contains("ARM", StringComparison.OrdinalIgnoreCase))
			{
				return (Family: "ARM 平台", Kind: "other");
			}
			return (Family: string.Empty, Kind: string.Empty);
		}
	}

	private static string ResolveCpuVendor(string identifier, string? cpuName)
	{
		string text = identifier + " " + (cpuName ?? string.Empty);
		if (text.Contains("AuthenticAMD", StringComparison.OrdinalIgnoreCase) || text.Contains("AMD", StringComparison.OrdinalIgnoreCase))
		{
			return "AMD";
		}
		if (text.Contains("GenuineIntel", StringComparison.OrdinalIgnoreCase) || text.Contains("Intel", StringComparison.OrdinalIgnoreCase))
		{
			return "Intel";
		}
		if (text.Contains("ARM", StringComparison.OrdinalIgnoreCase) || text.Contains("Qualcomm", StringComparison.OrdinalIgnoreCase))
		{
			return "ARM";
		}
		return string.Empty;
	}

	private static (int Family, int Model, int Stepping, string Identifier) ReadCpuIdentity()
	{
		try
		{
			using RegistryKey? registryKey = Registry.LocalMachine.OpenSubKey("HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0");
			if (registryKey?.GetValue("Identifier") is string { Length: >0 } text)
			{
				return (Family: Extract(text, "Family"), Model: Extract(text, "Model"), Stepping: Extract(text, "Stepping"), Identifier: text.Trim());
			}
		}
		catch
		{
		}
		return (Family: 0, Model: 0, Stepping: 0, Identifier: string.Empty);
	}

	private static int Extract(string text, string field)
	{
		int num = text.IndexOf(field, StringComparison.OrdinalIgnoreCase);
		if (num < 0)
		{
			return 0;
		}
		int i;
		for (i = num + field.Length; i < text.Length && text[i] == ' '; i++)
		{
		}
		int num2 = i;
		for (; i < text.Length && char.IsDigit(text[i]); i++)
		{
		}
		if (i <= num2 || !int.TryParse(text.AsSpan(num2, i - num2), out var result))
		{
			return 0;
		}
		return result;
	}
}
