using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using MaxTool.Core.Config;

namespace MaxTool.Core.Services;

public static class DiagnosticReportBuilder
{
	private static readonly Regex UserPathPattern = new Regex("(?<prefix>[A-Za-z]:[\\\\/]Users[\\\\/])(?<user>[^\\\\/\\r\\n\"'<>|]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	public static string SanitizePaths(string? input)
	{
		if (string.IsNullOrEmpty(input))
		{
			return string.Empty;
		}
		return UserPathPattern.Replace(input, "${prefix}***");
	}

	public static string ReadUpdateLogTail(string? customAppDataRoot = null, int maxLines = 12)
	{
		try
		{
			string? text = null;
			string[] array = new string[2]
			{
				MaxToolPaths.ResolveUpdateLogPath(customAppDataRoot),
				MaxToolPaths.ResolveLegacyUpdateLogPath(customAppDataRoot)
			};
			foreach (string text2 in array)
			{
				if (File.Exists(text2))
				{
					text = text2;
					break;
				}
			}
			if (text == null)
			{
				return string.Empty;
			}
			string[] array2 = (from line in File.ReadLines(text, Encoding.UTF8)
				where !string.IsNullOrWhiteSpace(line)
				select line).TakeLast(Math.Max(1, maxLines)).ToArray();
			if (array2.Length == 0)
			{
				return string.Empty;
			}
			return SanitizePaths(string.Join("\n", array2));
		}
		catch
		{
			return string.Empty;
		}
	}

	public static string Build(DiagnosticReportInput input)
	{
		ArgumentNullException.ThrowIfNull(input, "input");
		StringBuilder stringBuilder = new StringBuilder(1024);
		stringBuilder.AppendLine("=== MaxTool 环境诊断报告 ===");
		AppendAllSections(stringBuilder, input);
		return SanitizePaths(stringBuilder.ToString().TrimEnd());
	}

	private static void AppendAllSections(StringBuilder report, DiagnosticReportInput input)
	{
		AppendSystemFacts(report, input);
		AppendMachineFacts(report, input);
		AppendServiceFacts(report, input);
		AppendPowerFacts(report, input);
		AppendControllerFacts(report, input);
		AppendComponentFacts(report, input);
		AppendAttachments(report, input);
	}

	private static void AppendSystemFacts(StringBuilder report, DiagnosticReportInput input)
	{
		string value = (input.IsElevated ? "管理员权限" : "标准用户权限");
		StringBuilder stringBuilder = report;
		StringBuilder stringBuilder2 = stringBuilder;
		StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(19, 2, stringBuilder);
		handler.AppendLiteral("版本与权限: MaxTool v");
		handler.AppendFormatted(input.AppVersion);
		handler.AppendLiteral(" (");
		handler.AppendFormatted(value);
		handler.AppendLiteral(")");
		stringBuilder2.AppendLine(ref handler);
		stringBuilder = report;
		StringBuilder stringBuilder3 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(6, 1, stringBuilder);
		handler.AppendLiteral("操作系统: ");
		handler.AppendFormatted(input.OsVersion);
		stringBuilder3.AppendLine(ref handler);
	}

	private static string OrUnknown(string value, string fallback)
	{
		if (!string.IsNullOrWhiteSpace(value))
		{
			return value;
		}
		return fallback;
	}

	private static void AppendMachineFacts(StringBuilder report, DiagnosticReportInput input)
	{
		StringBuilder stringBuilder;
		StringBuilder.AppendInterpolatedStringHandler handler;
		if (!string.IsNullOrWhiteSpace(input.DisplayModel) || !string.IsNullOrWhiteSpace(input.DmiBoard) || !string.IsNullOrWhiteSpace(input.GpuName))
		{
			string value = OrUnknown(input.DisplayModel, "未知机型");
			string value2 = OrUnknown(input.DmiBoard, "未知主板");
			string value3 = OrUnknown(input.GpuName, "未知显卡");
			string value4 = (string.IsNullOrWhiteSpace(input.CompatModeLabel) ? string.Empty : (" | " + input.CompatModeLabel));
			stringBuilder = report;
			StringBuilder stringBuilder2 = stringBuilder;
			handler = new StringBuilder.AppendInterpolatedStringHandler(25, 4, stringBuilder);
			handler.AppendLiteral("机型与主板: ");
			handler.AppendFormatted(value);
			handler.AppendLiteral(" (Board: ");
			handler.AppendFormatted(value2);
			handler.AppendLiteral(") | GPU: ");
			handler.AppendFormatted(value3);
			handler.AppendFormatted(value4);
			stringBuilder2.AppendLine(ref handler);
		}
		string value5 = ((input.DedicatedVramMb > 0) ? $"{input.DedicatedVramMb} MB ({(double)input.DedicatedVramMb / 1024.0:F1} GB DXGI 物理专用显存)" : "未检测到 DXGI 专用显存");
		string value6 = ((input.TotalRamGb > 0.0) ? $"{input.TotalRamGb:F0} GB" : "未知");
		string value7 = OrUnknown(input.CpuName, "AMD Strix Halo");
		stringBuilder = report;
		StringBuilder stringBuilder3 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(32, 3, stringBuilder);
		handler.AppendLiteral("处理器 / 显存 / 内存: ");
		handler.AppendFormatted(value7);
		handler.AppendLiteral(" | VRAM: ");
		handler.AppendFormatted(value5);
		handler.AppendLiteral(" | RAM: ");
		handler.AppendFormatted(value6);
		stringBuilder3.AppendLine(ref handler);
		if (input.ScreenWidth > 0 && input.ScreenHeight > 0)
		{
			string value8 = (input.IsDynamicRefreshRate ? " (DRR/VRR)" : string.Empty);
			stringBuilder = report;
			StringBuilder stringBuilder4 = stringBuilder;
			handler = new StringBuilder.AppendInterpolatedStringHandler(12, 4, stringBuilder);
			handler.AppendLiteral("显示输出: ");
			handler.AppendFormatted(input.ScreenWidth);
			handler.AppendLiteral("x");
			handler.AppendFormatted(input.ScreenHeight);
			handler.AppendLiteral(" @ ");
			handler.AppendFormatted(input.RefreshRateHz);
			handler.AppendLiteral("Hz");
			handler.AppendFormatted(value8);
			stringBuilder4.AppendLine(ref handler);
		}
	}

	private static void AppendServiceFacts(StringBuilder report, DiagnosticReportInput input)
	{
		string value = (input.HardwareServiceRunning ? $"运行中 (协议 v{input.HardwareDaemonVersion}) | PawnIO/SMU={(input.SmuReady ? "就绪" : "未就绪")} | EC={(input.EcReady ? "就绪" : "未就绪")}" : "未启动 (标准用户态)");
		StringBuilder stringBuilder = report;
		StringBuilder stringBuilder2 = stringBuilder;
		StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(17, 1, stringBuilder);
		handler.AppendLiteral("硬件控制通道（内置或独立服务）: ");
		handler.AppendFormatted(value);
		stringBuilder2.AppendLine(ref handler);
		if (input.HardwareControlDegraded)
		{
			string value2 = OrUnknown(input.HardwareControlDegradedReason, "原因未记录");
			stringBuilder = report;
			StringBuilder stringBuilder3 = stringBuilder;
			handler = new StringBuilder.AppendInterpolatedStringHandler(21, 2, stringBuilder);
			handler.AppendLiteral("硬件控制告警: 连续 ");
			handler.AppendFormatted(input.HardwareConsecutiveControlFailures);
			handler.AppendLiteral(" 个周期失败 —— ");
			handler.AppendFormatted(value2);
			stringBuilder3.AppendLine(ref handler);
		}
	}

	private static void AppendPowerFacts(StringBuilder report, DiagnosticReportInput input)
	{
		string value = (input.HwStapmLimitWatts.HasValue ? $"{input.HwStapmLimitWatts.Value:F0}W" : "--");
		StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(40, 4, report);
		handler.AppendLiteral("功耗与散热: 目标 TDP=");
		handler.AppendFormatted(input.CurrentTdpWatts);
		handler.AppendLiteral("W (PM SPL=");
		handler.AppendFormatted(value);
		handler.AppendLiteral(") | 风扇模式=");
		handler.AppendFormatted(input.FanMode);
		handler.AppendLiteral(" (");
		handler.AppendFormatted(input.FanRpm);
		handler.AppendLiteral(" RPM)");
		report.AppendLine(ref handler);
	}

	private static void AppendControllerFacts(StringBuilder report, DiagnosticReportInput input)
	{
		string value = (input.GpdConnected ? $"已连接 (FW X{(string.IsNullOrWhiteSpace(input.GpdFirmwareX) ? "?" : input.GpdFirmwareX)} / K{(string.IsNullOrWhiteSpace(input.GpdFirmwareK) ? "?" : input.GpdFirmwareK)})" : "未检测到手柄");
		string value2 = (input.InterceptPhysicalMenuButton ? "已启用" : "已关闭");
		string value3 = (input.InterceptGuideMenuButton ? "已启用" : "已关闭");
		StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(35, 3, report);
		handler.AppendLiteral("手柄与菜单键: ");
		handler.AppendFormatted(value);
		handler.AppendLiteral(" | 0xFF00 HID/F13=");
		handler.AppendFormatted(value2);
		handler.AppendLiteral(" | Guide=");
		handler.AppendFormatted(value3);
		report.AppendLine(ref handler);
	}

	private static void AppendComponentFacts(StringBuilder report, DiagnosticReportInput input)
	{
		List<DiagnosticComponentEntry> list = input.Components.Where((DiagnosticComponentEntry component) => component.Installed).ToList();
		string value = ((list.Count == 0) ? "无" : string.Join(", ", list.Select((DiagnosticComponentEntry component) => component.Name + "(" + (string.IsNullOrWhiteSpace(component.Version) ? "已安装" : component.Version) + ")")));
		StringBuilder stringBuilder = report;
		StringBuilder stringBuilder2 = stringBuilder;
		StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(17, 4, stringBuilder);
		handler.AppendLiteral("核心组件 (");
		handler.AppendFormatted(list.Count);
		handler.AppendLiteral("/");
		handler.AppendFormatted(input.Components.Count);
		handler.AppendLiteral(", 默认内核 ");
		handler.AppendFormatted(input.ActiveOptiScalerSlot);
		handler.AppendLiteral("): ");
		handler.AppendFormatted(value);
		stringBuilder2.AppendLine(ref handler);
		List<DiagnosticPluginEntry> list2 = input.Plugins.Where((DiagnosticPluginEntry plugin) => plugin.Enabled && plugin.IsValid).ToList();
		string value2 = ((list2.Count == 0) ? "无" : string.Join(", ", list2.Select((DiagnosticPluginEntry plugin) => plugin.Id + "@" + plugin.Version)));
		stringBuilder = report;
		StringBuilder stringBuilder3 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(14, 3, stringBuilder);
		handler.AppendLiteral("社区插件 (");
		handler.AppendFormatted(list2.Count);
		handler.AppendLiteral("/");
		handler.AppendFormatted(input.Plugins.Count);
		handler.AppendLiteral(" 已启用): ");
		handler.AppendFormatted(value2);
		stringBuilder3.AppendLine(ref handler);
	}

	private static void AppendAttachments(StringBuilder report, DiagnosticReportInput input)
	{
		string value = (string.IsNullOrWhiteSpace(input.DownloadMirrorPrefix) ? "GitHub 官方直连" : input.DownloadMirrorPrefix.Trim());
		StringBuilder stringBuilder = report;
		StringBuilder stringBuilder2 = stringBuilder;
		StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(8, 1, stringBuilder);
		handler.AppendLiteral("全局下载线路: ");
		handler.AppendFormatted(value);
		stringBuilder2.AppendLine(ref handler);
		if (!string.IsNullOrWhiteSpace(input.UserDataDirectory))
		{
			stringBuilder = report;
			StringBuilder stringBuilder3 = stringBuilder;
			handler = new StringBuilder.AppendInterpolatedStringHandler(8, 1, stringBuilder);
			handler.AppendLiteral("用户数据目录: ");
			handler.AppendFormatted(input.UserDataDirectory);
			stringBuilder3.AppendLine(ref handler);
		}
		if (!string.IsNullOrWhiteSpace(input.LogsDirectory))
		{
			stringBuilder = report;
			StringBuilder stringBuilder4 = stringBuilder;
			handler = new StringBuilder.AppendInterpolatedStringHandler(8, 1, stringBuilder);
			handler.AppendLiteral("运行日志目录: ");
			handler.AppendFormatted(input.LogsDirectory);
			stringBuilder4.AppendLine(ref handler);
		}
		if (!string.IsNullOrWhiteSpace(input.HardwareProbeSummary))
		{
			report.AppendLine();
			report.AppendLine(input.HardwareProbeSummary.Trim());
		}
		if (!string.IsNullOrWhiteSpace(input.UpdateLogTail))
		{
			report.AppendLine("--- 最近更新日志摘要 (last-update.log) ---");
			report.AppendLine(input.UpdateLogTail.Trim());
		}
	}
}
