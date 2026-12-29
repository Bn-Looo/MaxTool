using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using MaxTool.Core.Models;

namespace MaxTool.Core.Services;

public static class RtssOsdFormatter
{
	private readonly record struct GridCell(string Label, string Value);

	public const string ModeNative = "native";

	public const string ModeAutoRtss = "auto_rtss";

	public const string ModeRtss = "rtss";

	public const string ColorModeSingle = "single";

	public const string ColorModeRainbow = "rainbow";

	public const string ColorModeCustom = "custom";

	private const string RainbowSeparatorRgb = "94A3B8";

	public const string SoftSeparatorRgb = "46576B";

	private static readonly Dictionary<string, (string Arena, string Soft, string Tech)> ProColors = new Dictionary<string, (string, string, string)>(StringComparer.OrdinalIgnoreCase)
	{
		["fps"] = ("#18CD54", "#246140", "#24C37E"),
		["frame_ms"] = ("#17C6C3", "#235F5F", "#26BDD0"),
		["fps_low"] = ("#7DC617", "#495E23", "#24C655"),
		["ls_fps"] = ("#18CB89", "#23604B", "#64B4E3"),
		["refresh_hz"] = ("#F08FF2", "#87338B", "#B89FED"),
		["apu_pwr"] = ("#E2AA1B", "#6A5427", "#D4A627"),
		["sys_pwr"] = ("#EEA06F", "#7A4A2D", "#E39C68"),
		["bat_pwr"] = ("#CBB318", "#2C5B78", "#7DB0E7"),
		["cpu_usage"] = ("#92B3F2", "#34588D", "#8BADEA"),
		["cpu_temp"] = ("#F29B93", "#8A3F33", "#E99689"),
		["cpu_clk"] = ("#8FB3F2", "#315984", "#4EB8DF"),
		["cpu_pwr"] = ("#F39AA9", "#94374D", "#EB90C3"),
		["cpu_boost"] = ("#EBA352", "#704F29", "#DDA045"),
		["gpu_usage"] = ("#B3A9F5", "#5843B5", "#A8A4EE"),
		["gpu_temp"] = ("#F396C9", "#913668", "#EB90C5"),
		["gpu_clk"] = ("#A9ACF5", "#255E63", "#27C624"),
		["gpu_pwr"] = ("#CBA1F4", "#6D3EA6", "#D295EC"),
		["gpu_mem_clk"] = ("#B8A8F5", "#5744B8", "#9CA8ED"),
		["vram"] = ("#C3A4F4", "#683EA7", "#C59AEC"),
		["ram_pct"] = ("#D99BF3", "#79399B", "#D096EC"),
		["ram_used"] = ("#A7ACF5", "#8C3483", "#EA8AE6"),
		["disk_temp"] = ("#9EC016", "#814530", "#E7997A"),
		["fan_rpm"] = ("#1AC4DA", "#275E69", "#3FBADC"),
		["bat_pct"] = ("#9EB0F4", "#3C52A2", "#99AAEC"),
		["eta"] = ("#A6ADF5", "#4447B7", "#A0A6EE"),
		["net_down"] = ("#48CB2D", "#2B5C75", "#BCAF22"),
		["net_up"] = ("#F398B6", "#933756", "#EB91B7"),
		["clock"] = ("#A4B3CC", "#4B5669", "#9EACC5")
	};

	public static readonly IReadOnlyDictionary<string, string> DefaultItemColors = ProColors.ToDictionary<KeyValuePair<string, (string, string, string)>, string, string>((KeyValuePair<string, (string Arena, string Soft, string Tech)> p) => p.Key, (KeyValuePair<string, (string Arena, string Soft, string Tech)> p) => p.Value.Arena, StringComparer.OrdinalIgnoreCase);

	private const string BuiltinBackgroundRgb = "0F172A";

	private const string CustomBackgroundRgb = "0B111B";

	public const string SoftBackingRgb = "F2F6F9";

	private const string DefaultTextRgb = "F8FAFC";

	private const uint GraphSignature = 1196568624u;

	private const uint GraphFlagFilled = 1u;

	private const uint GraphFlagFrametime = 4u;

	private const uint GraphFlagBackground = 16u;

	private const uint GraphFlagAutoscale = 128u;

	private const int MaxCustomItems = 32;

	private const int CustomRowColumns = 96;

	private const int GridColumnCount = 3;

	private const int GridColumnGap = 3;

	private const int GridLabelGap = 1;

	private const int SampleCapacity = 48;

	private static readonly int[] FpsHistory = new int[48];

	private static int _fpsHistoryCount;

	private static readonly char[] SparkBlockGlyphs = new char[8] { '▁', '▂', '▃', '▄', '▅', '▆', '▇', '█' };

	public static string NormalizeColorMode(string? mode)
	{
		return (mode ?? "single").Trim().ToLowerInvariant() switch
		{
			"rainbow" => "rainbow", 
			"pro-soft" => "pro-soft", 
			"pro-tech" => "pro-tech", 
			"custom" => "custom", 
			_ => "single", 
		};
	}

	public static string ResolveItemColorHex(string? itemId, string? colorMode, string? globalHex, IReadOnlyDictionary<string, string>? customColors)
	{
		string result = "#" + NormalizeRgbHex(globalHex, "F8FAFC");
		string text = NormalizeColorMode(colorMode);
		if (text == "single" || string.IsNullOrWhiteSpace(itemId))
		{
			return result;
		}
		if (text == "custom" && customColors != null && customColors.TryGetValue(itemId, out string? value))
		{
			string text2 = NormalizeRgbHex(value, string.Empty);
			if (text2.Length == 6)
			{
				return "#" + text2;
			}
		}
		if (ProColors.TryGetValue(itemId, out (string, string, string) value2))
		{
			if (!(text == "pro-soft"))
			{
				if (text == "pro-tech")
				{
					return value2.Item3;
				}
				return value2.Item1;
			}
			return value2.Item2;
		}
		return result;
	}

	private static string BuildItemColorTag(string itemId, RtssOsdMetrics m, string textAlphaHex)
	{
		string text = NormalizeColorMode(m.ColorMode);
		if (text == "single")
		{
			return "<C3>";
		}
		string text2 = ResolveItemColorHex(itemId, text, m.TextColorHex, m.ItemColors).TrimStart('#');
		return "<C=" + textAlphaHex + text2 + ">";
	}

	private static string BuildSeparatorColorTag(RtssOsdMetrics m, string textAlphaHex)
	{
		if (!(NormalizeColorMode(m.ColorMode) == "single"))
		{
			return "<C=" + textAlphaHex + (UsesLightBacking(m.ColorMode) ? "46576B" : "94A3B8") + ">";
		}
		return "<C3>";
	}

	private static string ApplyItemTag(string rendered, string colorTag)
	{
		if (colorTag == "<C3>")
		{
			return rendered;
		}
		string text = Regex.Replace(rendered ?? string.Empty, "<C\\d+(=#?[0-9A-Fa-f]{6,8})?>", string.Empty);
		return colorTag + text;
	}

	public static bool UsesLightBacking(string? mode)
	{
		return NormalizeColorMode(mode) == "pro-soft";
	}

	public static string ResolveBackgroundRgb(string? bgColorHex, string? colorMode, bool isCustom)
	{
		if (!string.IsNullOrWhiteSpace(bgColorHex))
		{
			string normalized = NormalizeRgbHex(bgColorHex, string.Empty);
			if (normalized.Length == 6)
			{
				return normalized;
			}
		}
		if (UsesLightBacking(colorMode))
		{
			return SoftBackingRgb;
		}
		return isCustom ? CustomBackgroundRgb : BuiltinBackgroundRgb;
	}

	public static string NormalizeRendererMode(string? mode)
	{
		string text = (mode ?? "native").Trim().ToLowerInvariant();
		if (text == "auto_rtss")
		{
			return "auto_rtss";
		}
		if (text == "rtss")
		{
			return "rtss";
		}
		return "native";
	}

	public static string ResolveEffectiveBackend(string? configuredMode, int overlayLevel, bool rtssRunning, bool isExclusiveFullscreen)
	{
		if (overlayLevel <= 0)
		{
			return "off";
		}
		string text = NormalizeRendererMode(configuredMode);
		if (text == "rtss")
		{
			if (!rtssRunning)
			{
				return "native";
			}
			return "rtss";
		}
		if (text == "auto_rtss")
		{
			if (!(rtssRunning && isExclusiveFullscreen))
			{
				return "native";
			}
			return "rtss";
		}
		return "native";
	}

	public static string BuildFormattedText(int level, RtssOsdMetrics m)
	{
		return BuildPayload(level, m).Text;
	}

	public static RtssOsdPayload BuildPayload(int level, RtssOsdMetrics m)
	{
		int num = Math.Clamp(level, 0, 5);
		if (num == 0)
		{
			return new RtssOsdPayload(string.Empty, null);
		}
		CultureInfo invariantCulture = CultureInfo.InvariantCulture;
		bool flag = m.Opacity > 0.0;
		byte backgroundAlpha = (byte)(flag ? ((byte)Math.Clamp((int)Math.Round(Math.Clamp(m.Opacity, 0.0, 1.0) * 255.0), 1, 255)) : 0);
		int anchor = ResolveStickyAnchor(m.Position);
		string text = NormalizeRgbHex(m.TextColorHex, "F8FAFC");
		string textColorArgument = ((byte)Math.Clamp((int)Math.Round(Math.Clamp(m.TextOpacity, 0.0, 1.0) * 255.0), 0, 255)).ToString("X2") + text;
		if (num >= 3)
		{
			return BuildCustomPayload(num, m, backgroundAlpha, flag, textColorArgument, anchor, invariantCulture);
		}
		return BuildPresetPayload(num, m, backgroundAlpha, flag, textColorArgument, anchor, invariantCulture);
	}

	private static string BuildColorHeader(byte backgroundAlpha, string textColorArgument, string backgroundRgb)
	{
		StringBuilder stringBuilder = new StringBuilder(140);
		stringBuilder.Append("<C0=").Append(backgroundAlpha.ToString("X2")).Append(backgroundRgb)
			.Append('>');
		for (int i = 2; i <= 8; i++)
		{
			stringBuilder.Append("<C").Append(i).Append('=')
				.Append(textColorArgument)
				.Append('>');
		}
		return stringBuilder.ToString();
	}

	private static RtssOsdPayload BuildPresetPayload(int level, RtssOsdMetrics m, byte backgroundAlpha, bool drawBackground, string textColorArgument, int anchor, CultureInfo culture)
	{
		string header = BuildColorHeader(backgroundAlpha, textColorArgument, ResolveBackgroundRgb(m.BgColorHex, m.ColorMode, isCustom: false));
		string textAlphaHex = ((textColorArgument.Length >= 2) ? textColorArgument.Substring(0, 2) : "FF");
		string text = BuildSeparatorColorTag(m, textAlphaHex);
		string value = BuildItemColorTag("fps", m, textAlphaHex);
		string text2 = BuildItemColorTag("apu_pwr", m, textAlphaHex);
		string text3 = BuildItemColorTag((level == 1) ? "gpu_temp" : "gpu_usage", m, textAlphaHex);
		string text4 = BuildItemColorTag((level == 1) ? "cpu_temp" : "cpu_usage", m, textAlphaHex);
		string text5 = BuildItemColorTag("fan_rpm", m, textAlphaHex);
		string text6 = BuildItemColorTag("bat_pct", m, textAlphaHex);
		string text7 = BuildShortPowerTag(m, culture);
		string text8 = $" {value}{LiveLabel(m)} {value}{LiveValue(m)}";
		if (level == 1)
		{
			string text9 = text8 + " " + text + "| " + text2 + PowerLabel(m) + " " + text2 + PadInt(m.ApuPowerWatts, 3, culture) + text2 + "W " + text + "| " + text3 + "G " + text3 + PadInt(m.GpuTempC, 3, culture) + text3 + "C " + text4 + "C " + text4 + PadInt(m.CpuTempC, 3, culture) + text4 + "C " + text + "| " + text6 + text7 + "<C> ";
			int widthChars = CardCols(MeasureMaxVisibleLineChars(text9) + 2);
			return new RtssOsdPayload(BuildSingleLayerCard(header, anchor, widthChars, 1, 4, text9, drawBackground), null);
		}
		double num = (double)m.VramUsedMb / 1024.0;
		double num2 = ((m.VramTotalMb > 0) ? ((double)m.VramTotalMb / 1024.0) : 16.0);
		string text10 = ((m.FanRpm > 0) ? (" " + text + "| " + text5 + PadInt(m.FanRpm, 4, culture) + text5 + "R") : string.Empty);
		switch (level)
		{
		case 2:
		{
			string text12 = BuildItemColorTag("gpu_temp", m, textAlphaHex);
			string text13 = BuildItemColorTag("cpu_temp", m, textAlphaHex);
			string text14 = BuildItemColorTag("vram", m, textAlphaHex);
			string text15 = text8 + " " + text + "| " + text2 + PowerLabel(m) + " " + text2 + PadInt(m.ApuPowerWatts, 3, culture) + text2 + "/" + PadInt(m.TargetTdpWatts, 3, culture) + "W " + text + "| " + text3 + "GPU " + text3 + PadInt(m.GpuUsagePercent, 3, culture) + "% " + text12 + PadInt(m.GpuTempC, 3, culture) + text12 + "C " + text14 + PadFixed(num, "F1", 4, culture) + text14 + "G " + text + "| " + text4 + "CPU " + text4 + PadInt(m.CpuUsagePercent, 3, culture) + "% " + text13 + PadInt(m.CpuTempC, 3, culture) + text13 + "C" + text10 + " " + text + "| " + text6 + text7 + "<C> ";
			int widthChars3 = CardCols(MeasureMaxVisibleLineChars(text15) + 2);
			return new RtssOsdPayload(BuildSingleLayerCard(header, anchor, widthChars3, 1, 4, text15, drawBackground), null);
		}
		case 3:
		{
			RecordFpsSample(m.CurrentFps);
			StringBuilder stringBuilder3;
			StringBuilder stringBuilder4 = (stringBuilder3 = new StringBuilder(200));
			StringBuilder.AppendInterpolatedStringHandler handler2 = new StringBuilder.AppendInterpolatedStringHandler(22, 3, stringBuilder3);
			handler2.AppendLiteral(" <C2>");
			handler2.AppendFormatted(LiveLabel(m));
			handler2.AppendLiteral(" ");
			handler2.AppendFormatted(LiveValue(m));
			handler2.AppendLiteral(" <C8>| <C7>");
			handler2.AppendFormatted(PowerLabel(m));
			handler2.AppendLiteral(" <C3>");
			stringBuilder3.Append(ref handler2).Append(m.ApuPowerWatts).Append("<C7>/")
				.Append(m.TargetTdpWatts)
				.Append("W <C8>| <C5>CPU <C3>")
				.Append(m.CpuUsagePercent)
				.Append("% <C3>")
				.Append(m.CpuTempC)
				.Append("<C7>C\n");
			stringBuilder4.Append(" <C5>").Append(BuildSparkline()).Append("<C>");
			string text11 = stringBuilder4.ToString();
			int widthChars2 = CardCols(MeasureMaxVisibleLineChars(text11) + 2);
			return new RtssOsdPayload(BuildSingleLayerCard(header, anchor, widthChars2, 2, 3, text11, drawBackground), null);
		}
		default:
		{
			string value2 = ((m.VramUsedMb > 0 || m.VramTotalMb > 0) ? ("<C7>VRAM <C3>" + num.ToString("F1", culture) + "<C7>/" + num2.ToString("F0", culture) + "G") : ("<C7>RAM <C3>" + m.UsedRamGb.ToString("F1", culture) + "G"));
			string value3 = ((m.FanRpm > 0) ? ("  <C7>FAN <C3>" + m.FanRpm) : string.Empty);
			StringBuilder stringBuilder = new StringBuilder(380);
			StringBuilder stringBuilder2 = stringBuilder;
			StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(31, 3, stringBuilder2);
			handler.AppendLiteral(" <C2>");
			handler.AppendFormatted(LiveLabel(m));
			handler.AppendLiteral(" ");
			handler.AppendFormatted(LiveValue(m));
			handler.AppendLiteral(" <C7>(<FT>ms)   <C7>");
			handler.AppendFormatted(PowerLabel(m));
			handler.AppendLiteral(" <C3>");
			stringBuilder2.Append(ref handler).Append(m.ApuPowerWatts).Append("<C7>/")
				.Append(m.TargetTdpWatts)
				.Append("W   <C6>")
				.Append(text7)
				.Append('\n');
			stringBuilder.Append(" <C4>GPU <C3>").Append(m.GpuUsagePercent.ToString(culture).PadLeft(3)).Append("%  ")
				.Append(m.GfxClockMhz.ToString(culture).PadLeft(4))
				.Append("<C7>MHz  <C3>")
				.Append(m.GpuTempC.ToString(culture).PadLeft(2))
				.Append("<C7>C   ")
				.Append(value2)
				.Append('\n');
			stringBuilder.Append(" <C5>CPU <C3>").Append(m.CpuUsagePercent.ToString(culture).PadLeft(3)).Append("%  ")
				.Append(m.CpuClockMhz.ToString(culture).PadLeft(4))
				.Append("<C7>MHz  <C3>")
				.Append(m.CpuTempC.ToString(culture).PadLeft(2))
				.Append("<C7>C   <C7>RAM <C3>")
				.Append(m.UsedRamGb.ToString("F1", culture))
				.Append('G')
				.Append(value3);
			int num3 = CardCols(MeasureMaxVisibleLineChars(stringBuilder.ToString()) + 2);
			int num4 = Math.Max(32, num3 - 2);
			stringBuilder.Append("\n <C2><OBJ=00000000><C>");
			byte[] embeddedObjectBuffer = BuildFrametimeGraph(-num4, -2);
			return new RtssOsdPayload(BuildSingleLayerCard(header, anchor, num3, 5, 3, stringBuilder.ToString(), drawBackground), embeddedObjectBuffer);
		}
		}
	}

	private static string LiveValue(RtssOsdMetrics m)
	{
		if (m.CurrentFps <= 0)
		{
			return " --";
		}
		return PadInt(m.CurrentFps, 3, CultureInfo.InvariantCulture);
	}

	private static string PadInt(int value, int width, CultureInfo culture)
	{
		return value.ToString(culture).PadLeft(width);
	}

	private static string PadFixed(double value, string fmt, int width, CultureInfo culture)
	{
		return value.ToString(fmt, culture).PadLeft(width);
	}

	private static string LiveLabel(RtssOsdMetrics m)
	{
		return "FPS";
	}

	private static string PowerLabel(RtssOsdMetrics m)
	{
		return "PWR";
	}

	private static RtssOsdPayload BuildCustomPayload(int level, RtssOsdMetrics m, byte backgroundAlpha, bool drawBackground, string textColorArgument, int anchor, CultureInfo culture)
	{
		string header = BuildColorHeader(backgroundAlpha, textColorArgument, ResolveBackgroundRgb(m.BgColorHex, m.ColorMode, isCustom: true));
		string[] array = AppSettings.NormalizeOverlayItems(m.CustomItemIds).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		if (array.Length == 0)
		{
			return new RtssOsdPayload(string.Empty, null);
		}
		string text = ((textColorArgument.Length >= 2) ? textColorArgument.Substring(0, 2) : "FF");
		bool flag = NormalizeColorMode(m.ColorMode) == "single";
		List<string> list = new List<string>(array.Length);
		string[] array2 = array;
		foreach (string text2 in array2)
		{
			if (list.Count >= 32)
			{
				break;
			}
			if (string.Equals(text2, "fps", StringComparison.OrdinalIgnoreCase))
			{
				string rendered = "<C3>" + LiveLabel(m) + " " + LiveValue(m);
				list.Add(ApplyItemTag(rendered, BuildItemColorTag("fps", m, text)));
				continue;
			}
			string? text3 = RenderCustomItem(text2, m, culture);
			if (!string.IsNullOrEmpty(text3))
			{
				list.Add(ApplyItemTag(text3, BuildItemColorTag(text2, m, text)));
			}
		}
		if (list.Count == 0)
		{
			return new RtssOsdPayload(string.Empty, null);
		}
		if (level == 5)
		{
			return BuildHorizontalBar(list, m, header, anchor, drawBackground, text);
		}
		List<string> parts = (flag ? list.Select((string part) => Regex.Replace(part ?? string.Empty, "<C\\d+(=#?[0-9A-Fa-f]{6,8})?>", "<C3>")).ToList() : list);
		if (level == 3)
		{
			return BuildGridLayout(parts, header, anchor, drawBackground);
		}
		return BuildVerticalLayout(parts, header, anchor, drawBackground);
	}

	private static RtssOsdPayload BuildHorizontalBar(List<string> parts, RtssOsdMetrics m, string header, int anchor, bool drawBackground, string alphaHex)
	{
		string separator = ResolveSeparator(m.SeparatorStyle, BuildSeparatorColorTag(m, alphaHex));
		string text = Compose(parts);
		int num = MeasureMaxVisibleLineChars(text) + 2;
		int num2 = Math.Clamp(9600 / Math.Max(1, num), 1, 100);
		if (num2 < 100)
		{
			text = $"<S={num2}>" + text + "<S>";
		}
		int widthChars = CardCols((int)Math.Ceiling((double)(num * num2) / 100.0));
		return new RtssOsdPayload(BuildSingleLayerCard(header, anchor, widthChars, 1, 4, text, drawBackground), null);
		string Compose(List<string> items)
		{
			return " " + string.Join(separator, items) + " <C>";
		}
	}

	private static RtssOsdPayload BuildGridLayout(List<string> parts, string header, int anchor, bool drawBackground)
	{
		List<GridCell> list = parts.Select(SplitGridCell).ToList();
		int num = (list.Count + 3 - 1) / 3;
		int[] array = new int[3];
		int[] array2 = new int[3];
		for (int i = 0; i < list.Count; i++)
		{
			int num2 = i % 3;
			array[num2] = Math.Max(array[num2], MeasureMaxVisibleLineChars(list[i].Label));
			array2[num2] = Math.Max(array2[num2], MeasureMaxVisibleLineChars(list[i].Value));
		}
		List<string> list2 = new List<string>(num);
		for (int j = 0; j < num; j++)
		{
			StringBuilder stringBuilder = new StringBuilder(" ");
			for (int k = 0; k < 3; k++)
			{
				int num3 = j * 3 + k;
				if (num3 >= list.Count)
				{
					break;
				}
				if (k > 0)
				{
					stringBuilder.Append(' ', 3);
				}
				string label = list[num3].Label;
				string value = list[num3].Value;
				stringBuilder.Append(label);
				int num4 = array[k] - MeasureMaxVisibleLineChars(label);
				if (num4 > 0)
				{
					stringBuilder.Append(' ', num4);
				}
				if (value.Length != 0)
				{
					stringBuilder.Append(' ', 1);
					int num5 = array2[k] - MeasureMaxVisibleLineChars(value);
					if (num5 > 0)
					{
						stringBuilder.Append(' ', num5);
					}
					stringBuilder.Append(value);
				}
			}
			list2.Add(stringBuilder.ToString().TrimEnd());
		}
		string text = string.Join("\n", list2) + " <C>";
		int widthChars = CardCols(MeasureMaxVisibleLineChars(text) + 2);
		return new RtssOsdPayload(BuildSingleLayerCard(header, anchor, widthChars, list2.Count, 4, text, drawBackground), null);
	}

	private static RtssOsdPayload BuildVerticalLayout(List<string> parts, string header, int anchor, bool drawBackground)
	{
		StringBuilder stringBuilder = new StringBuilder(420);
		foreach (string part in parts)
		{
			stringBuilder.Append(' ').Append(part).Append('\n');
		}
		string text = stringBuilder.ToString().TrimEnd('\n');
		int widthChars = CardCols(MeasureMaxVisibleLineChars(text) + 2);
		return new RtssOsdPayload(BuildSingleLayerCard(header, anchor, widthChars, parts.Count, 4, text + " <C>", drawBackground), null);
	}

	private static GridCell SplitGridCell(string part)
	{
		string text = string.Empty;
		Match match = Regex.Match(part, "^(<C(?:\\d+)?(?:=#?[0-9A-Fa-f]{6,8})?>)");
		if (match.Success)
		{
			text = match.Groups[1].Value;
		}
		string text2 = Regex.Replace(part, "<C(?:\\d+)?(?:=#?[0-9A-Fa-f]{6,8})?>", string.Empty).Trim();
		string[] array = new string[2] { "Live FPS", "Live Power" };
		foreach (string text3 in array)
		{
			if (text2.StartsWith(text3 + " ", StringComparison.Ordinal))
			{
				string label = text + text3;
				string text4 = text;
				string text5 = text2;
				int num = text3.Length + 1;
				return new GridCell(label, text4 + text5.Substring(num, text5.Length - num));
			}
		}
		int num2 = text2.IndexOf(' ');
		if (num2 > 0)
		{
			string label2 = text + text2.Substring(0, num2);
			string text6 = text;
			string text7 = text2;
			int num3 = num2 + 1;
			return new GridCell(label2, text6 + text7.Substring(num3, text7.Length - num3).Trim());
		}
		if (TimeSpan.TryParseExact(text2, "hh\\:mm\\:ss", CultureInfo.InvariantCulture, out var _))
		{
			return new GridCell(text + "TIME", text + text2);
		}
		return new GridCell(text + text2, string.Empty);
	}

	public static string ResolveRtssLabel(string itemId, string defaultAscii, IReadOnlyDictionary<string, string>? customLabels)
	{
		if (customLabels != null && customLabels.TryGetValue(itemId, out string? custom) && custom != null)
		{
			if (custom.Length > 0 && string.IsNullOrWhiteSpace(custom))
			{
				return string.Empty;
			}
			string trimmed = custom.Trim();
			if (trimmed.Length > 0)
			{
				bool allAscii = true;
				foreach (char c in trimmed)
				{
					if (c < 32 || c > 126 || c == '<' || c == '>')
					{
						allAscii = false;
						break;
					}
				}
				if (allAscii && trimmed.Length <= 12)
				{
					return trimmed;
				}
			}
		}
		return defaultAscii;
	}

	private static string? RenderCustomItem(string id, RtssOsdMetrics m, CultureInfo culture)
	{
		string pfx(string key, string fallback)
		{
			string l = ResolveRtssLabel(key, fallback, m.ItemLabels);
			return l.Length == 0 ? string.Empty : (l + " ");
		}
		switch (id.ToLowerInvariant())
		{
		case "clock":
			return "<C3>" + pfx("clock", string.Empty) + DateTime.Now.ToString("HH:mm:ss", culture);
		case "frame_ms":
		{
			double ft = m.FrameTimeMs > 0.0 ? m.FrameTimeMs : (m.CurrentFps > 0 ? 1000.0 / m.CurrentFps : 0.0);
			if (ft <= 0.0)
			{
				return "<C3>" + pfx("frame_ms", "FT") + "--.-ms";
			}
			return "<C3>" + pfx("frame_ms", "FT") + PadFixed(ft, "F1", 5, culture) + "ms";
		}
		case "apu_pwr":
			if (m.ApuPowerWatts <= 0)
			{
				return "<C3>" + pfx("apu_pwr", PowerLabel(m)) + " --W";
			}
			return "<C3>" + pfx("apu_pwr", PowerLabel(m)) + PadInt(m.ApuPowerWatts, 3, culture) + "W";
		case "cpu_pwr":
			return "<C3>" + pfx("cpu_pwr", "CPU") + PadFixed(m.CpuPowerEstimateWatts, "F1", 5, culture) + "W";
		case "cpu_usage":
			return "<C3>" + pfx("cpu_usage", "CPU") + PadInt(m.CpuUsagePercent, 3, culture) + "%";
		case "cpu_temp":
			if (m.CpuTempC <= 0)
			{
				return "<C3>" + pfx("cpu_temp", "CPU") + " --C";
			}
			return "<C3>" + pfx("cpu_temp", "CPU") + PadInt(m.CpuTempC, 3, culture) + "C";
		case "cpu_clk":
			if (m.CpuClockMhz <= 0)
			{
				return "<C3>" + pfx("cpu_clk", "CPU") + "----MHz";
			}
			return "<C3>" + pfx("cpu_clk", "CPU") + PadInt(m.CpuClockMhz, 4, culture) + "MHz";
		case "cpu_boost":
			return "<C3>" + pfx("cpu_boost", "BOOST") + FormatBoostTag(m.CpuBoostMode).PadLeft(3);
		case "gpu_pwr":
			if (!m.GpuPowerMeasured)
			{
				return "<C3>" + pfx("gpu_pwr", "GPU") + PadFixed(m.GpuPowerEstimateWatts, "F1", 5, culture) + "W";
			}
			return "<C3>" + pfx("gpu_pwr", "GPU") + PadFixed(m.GpuPowerMeasuredWatts, "F1", 5, culture) + "W";
		case "gpu_usage":
			return "<C3>" + pfx("gpu_usage", "GPU") + PadInt(m.GpuUsagePercent, 3, culture) + "%";
		case "gpu_temp":
			if (m.GpuTempC <= 0)
			{
				return "<C3>" + pfx("gpu_temp", "GPU") + " --C";
			}
			return "<C3>" + pfx("gpu_temp", "GPU") + PadInt(m.GpuTempC, 3, culture) + "C";
		case "gpu_clk":
			if (m.GfxClockMhz <= 0)
			{
				return "<C3>" + pfx("gpu_clk", "GPU") + "----MHz";
			}
			return "<C3>" + pfx("gpu_clk", "GPU") + PadInt(m.GfxClockMhz, 4, culture) + "MHz";
		case "gpu_mem_clk":
			if (m.MemClockMhz <= 0)
			{
				return null;
			}
			return "<C3>" + pfx("gpu_mem_clk", "MEM") + PadInt(m.MemClockMhz, 4, culture) + "MHz";
		case "vram":
			if (m.VramTotalMb <= 0)
			{
				return null;
			}
			return "<C3>" + pfx("vram", "VRAM") + PadFixed((double)m.VramUsedMb / 1024.0, "F1", 4, culture) + "G";
		case "ram_used":
			if (!(m.UsedRamGb > 0.0))
			{
				return null;
			}
			return "<C3>" + pfx("ram_used", "RAM") + PadFixed(m.UsedRamGb, "F1", 4, culture) + "G";
		case "ram_pct":
			if (!(m.RamTotalGb > 0.0))
			{
				return null;
			}
			return "<C3>" + pfx("ram_pct", "RAM") + PadInt(Math.Clamp((int)Math.Round(m.UsedRamGb / m.RamTotalGb * 100.0), 0, 100), 3, culture) + "%";
		case "fan_rpm":
			if (m.FanRpm <= 0)
			{
				return null;
			}
			return "<C3>" + pfx("fan_rpm", "FAN") + PadInt(m.FanRpm, 4, culture) + "R";
		case "bat_pct":
			if (!m.HasBattery)
			{
				return null;
			}
			if (m.BatteryPercent < 0)
			{
				return "<C3>" + pfx("bat_pct", "BAT") + " --%";
			}
			return "<C3>" + pfx("bat_pct", "BAT") + PadInt(m.BatteryPercent, 3, culture) + "%";
		case "bat_pwr":
		{
			double? batteryPowerWatts = m.BatteryPowerWatts;
			if (!batteryPowerWatts.HasValue)
			{
				return null;
			}
			return "<C3>" + pfx("bat_pwr", "BAT") + PadFixed(batteryPowerWatts.GetValueOrDefault(), "F1", 5, culture) + "W";
		}
		case "eta":
			return FormatEtaTag(m);
		case "net_down":
			return "<C3>" + pfx("net_down", "DL") + NetSpeedFormatter.Format(m.NetDownBytesPerSec).PadLeft(8);
		case "net_up":
			return "<C3>" + pfx("net_up", "UL") + NetSpeedFormatter.Format(m.NetUpBytesPerSec).PadLeft(8);
		case "sys_pwr":
			return "<C3>" + pfx("sys_pwr", "SYS") + PadFixed(m.SystemDrawWatts, "F1", 5, culture) + "W";
		case "refresh_hz":
			if (m.RefreshRateHz <= 0)
			{
				return null;
			}
			return "<C3>" + pfx("refresh_hz", "DISP") + PadInt(m.RefreshRateHz, 3, culture) + "Hz";
		case "disk_temp":
		{
			double? diskTempC = m.DiskTempC;
			if (!diskTempC.HasValue)
			{
				return null;
			}
			return "<C3>" + pfx("disk_temp", "DISK") + PadFixed(diskTempC.GetValueOrDefault(), "F0", 3, culture) + "C";
		}
		case "fps_low":
		{
			double? fpsLow = m.FpsLow1;
			if (!fpsLow.HasValue)
			{
				return null;
			}
			return "<C3>" + pfx("fps_low", "LOW") + PadFixed(fpsLow.GetValueOrDefault(), "F0", 3, culture) + "FPS";
		}
		default:
			return null;
		}
	}

	private static string FormatBoostTag(string? mode)
	{
		return (mode ?? string.Empty).Trim().ToLowerInvariant() switch
		{
			"off" => "OFF", 
			"efficient" => "BAL", 
			"aggressive" => "MAX", 
			_ => "-", 
		};
	}

	private static void RecordFpsSample(int fps)
	{
		if (fps > 0)
		{
			if (_fpsHistoryCount < 48)
			{
				FpsHistory[_fpsHistoryCount++] = fps;
				return;
			}
			Array.Copy(FpsHistory, 1, FpsHistory, 0, 47);
			FpsHistory[47] = fps;
		}
	}

	private static string BuildSparkline()
	{
		if (_fpsHistoryCount <= 0)
		{
			return "-";
		}
		int num = int.MaxValue;
		int num2 = int.MinValue;
		for (int i = 0; i < _fpsHistoryCount; i++)
		{
			int num3 = FpsHistory[i];
			if (num3 < num)
			{
				num = num3;
			}
			if (num3 > num2)
			{
				num2 = num3;
			}
		}
		int num4 = Math.Max(1, num2 - num);
		StringBuilder stringBuilder = new StringBuilder(_fpsHistoryCount);
		for (int j = 0; j < _fpsHistoryCount; j++)
		{
			int value = (FpsHistory[j] - num) * (SparkBlockGlyphs.Length - 1) / num4;
			stringBuilder.Append(SparkBlockGlyphs[Math.Clamp(value, 0, SparkBlockGlyphs.Length - 1)]);
		}
		return stringBuilder.ToString();
	}

	private static string ResolveSeparator(string? style, string sepTag = "<C3>")
	{
		return (style ?? "pipe").Trim().ToLowerInvariant() switch
		{
			"slash" => " " + sepTag + "/ ", 
			"dot" => " " + sepTag + "· ", 
			"dash" => " " + sepTag + "- ", 
			"space" => "  ", 
			_ => " " + sepTag + "| ", 
		};
	}

	private static string BuildSingleLayerCard(string header, int stickyAnchor, int widthChars, int heightLines, int extentOrigin, string content, bool drawBackground)
	{
		string text = ((extentOrigin == 0) ? $"<E=-{widthChars},-{heightLines}>" : $"<E=-{widthChars},-{heightLines},{extentOrigin}>");
		string text2 = (drawBackground ? "<C0><B=0,0>\b<C>" : "<C0><C>");
		return header + $"<P{stickyAnchor}><L0>" + text2 + text + content;
	}

	public static int MeasureMaxVisibleLineChars(string hypertext)
	{
		if (string.IsNullOrEmpty(hypertext))
		{
			return 0;
		}
		int num = 0;
		int num2 = 0;
		for (int i = 0; i < hypertext.Length; i++)
		{
			char c = hypertext[i];
			if (c == '\n')
			{
				if (num2 > num)
				{
					num = num2;
				}
				num2 = 0;
			}
			else
			{
				if (c == '\r' || c == '\b')
				{
					continue;
				}
				if (c == '<')
				{
					int num3 = hypertext.IndexOf('>', i + 1);
					if (num3 > i)
					{
						ReadOnlySpan<char> span = hypertext.AsSpan(i + 1, num3 - i - 1);
						if (span.SequenceEqual("FR"))
						{
							num2 += 4;
						}
						else if (span.SequenceEqual("FT"))
						{
							num2 += 5;
						}
						i = num3;
						continue;
					}
				}
				num2 += CellWidth(c);
			}
		}
		return Math.Max(num, num2);
	}

	private static int CellWidth(char ch)
	{
		if (ch >= '豈')
		{
			if (ch >= '\uff00')
			{
				if (ch >= '￠')
				{
					if (ch <= '￦')
					{
						return 2;
					}
				}
				else if (ch <= '｠')
				{
					return 2;
				}
			}
			else if (ch >= '︰')
			{
				if (ch <= '\ufe4f')
				{
					return 2;
				}
			}
			else if (ch <= '\ufaff')
			{
				return 2;
			}
		}
		else if (ch >= 'ぁ')
		{
			if (ch <= '\u9fff')
			{
				if (ch <= '䶿')
				{
					_ = 13311;
					return 2;
				}
				if (ch >= '一')
				{
					return 2;
				}
			}
			else if (ch >= '가')
			{
				if (ch <= '힣')
				{
					return 2;
				}
			}
			else if (ch <= '\ua4cf')
			{
				return 2;
			}
		}
		else if (ch >= '⺀')
		{
			if (ch <= '〾')
			{
				return 2;
			}
		}
		else if (ch >= 'ᄀ' && ch <= 'ᅟ')
		{
			return 2;
		}
		return 1;
	}

	private static string NormalizeRgbHex(string? hex, string fallback)
	{
		if (string.IsNullOrWhiteSpace(hex))
		{
			return fallback;
		}
		string text = hex.Trim().TrimStart('#');
		if (text.Length != 6)
		{
			return fallback;
		}
		string text2 = text;
		for (int i = 0; i < text2.Length; i++)
		{
			if (!char.IsAsciiHexDigit(text2[i]))
			{
				return fallback;
			}
		}
		return text.ToUpperInvariant();
	}

	private static int CardCols(int rawColumns)
	{
		return Math.Max(rawColumns, 1);
	}

	private static int ResolveStickyAnchor(string? position)
	{
		return (position ?? "top-center").Trim().ToLowerInvariant() switch
		{
			"top-left" => 0,
			"top-right" => 2,
			"bottom-left" => 6,
			"bottom-center" => 7,
			"bottom-right" => 8,
			_ => 1,
		};
	}

	private static byte[] BuildFrametimeGraph(int widthChars, int heightLines)
	{
		byte[] array = new byte[36];
		BitConverter.TryWriteBytes(array.AsSpan(0, 4), 1196568624u);
		BitConverter.TryWriteBytes(array.AsSpan(4, 4), 36u);
		BitConverter.TryWriteBytes(array.AsSpan(8, 4), widthChars);
		BitConverter.TryWriteBytes(array.AsSpan(12, 4), heightLines);
		BitConverter.TryWriteBytes(array.AsSpan(16, 4), 1);
		BitConverter.TryWriteBytes(array.AsSpan(20, 4), 149u);
		BitConverter.TryWriteBytes(array.AsSpan(24, 4), 0f);
		BitConverter.TryWriteBytes(array.AsSpan(28, 4), 50000f);
		BitConverter.TryWriteBytes(array.AsSpan(32, 4), 0u);
		return array;
	}

	private static string BuildShortPowerTag(RtssOsdMetrics m, CultureInfo culture)
	{
		string text = m.SystemDrawWatts.ToString("F0", culture).PadLeft(3);
		string batPct = m.BatteryPercent.ToString(culture).PadLeft(3);
		if (!m.HasBattery)
		{
			return "AC " + text + "W";
		}
		return m.PowerRuntimeMode switch
		{
			"charging" => "CHG " + batPct + "% " + text + "W", 
			"ac_sustained" => "AC " + text + "W " + batPct + "%", 
			"ac_discharging" => "AC -" + m.BatteryDischargeWatts.ToString("F0", culture).PadLeft(3) + "W " + batPct + "%", 
			_ => FormatBatteryTag(m, text, batPct), 
		};
	}

	private static string? FormatEtaTag(RtssOsdMetrics m)
	{
		if (!m.HasBattery)
		{
			return null;
		}
		if (m.PowerRuntimeMode == "charging")
		{
			return "<C3>ETA   CHG";
		}
		if (m.PowerRuntimeMode == "ac_sustained")
		{
			return null;
		}
		int? estimatedStandbyMinutes = m.EstimatedStandbyMinutes;
		if (estimatedStandbyMinutes.HasValue)
		{
			int valueOrDefault = estimatedStandbyMinutes.GetValueOrDefault();
			if (valueOrDefault > 0)
			{
				return "<C3>ETA " + FormatHoursMinutes(valueOrDefault).PadLeft(5);
			}
		}
		return "<C3>ETA    --";
	}

	private static string FormatHoursMinutes(int minutes)
	{
		int num = minutes / 60;
		int num2 = minutes % 60;
		if (num <= 0)
		{
			return num2 + "m";
		}
		return num + "h" + num2.ToString("D2") + "m";
	}

	private static string FormatBatteryTag(RtssOsdMetrics m, string systemWatts, string batPct)
	{
		int? estimatedStandbyMinutes = m.EstimatedStandbyMinutes;
		if (estimatedStandbyMinutes.HasValue)
		{
			int valueOrDefault = estimatedStandbyMinutes.GetValueOrDefault();
			if (valueOrDefault > 0)
			{
				return "BAT " + batPct + "% -" + systemWatts + "W " + FormatHoursMinutes(valueOrDefault).PadLeft(5);
			}
		}
		return "BAT " + batPct + "% -" + systemWatts + "W";
	}
}
