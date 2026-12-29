using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace MaxTool.Core.Services;

public static class DeviceProfileDetector
{
	private sealed record ModelRule(string DisplayName, string[] BoardTokens, string[] ProductTokens, string? CombinedPattern, bool MarksWin5 = false);

	private const string VendorAmd = "AMD";

	private const string VendorIntel = "Intel";

	private const string VendorNvidia = "NVIDIA";

	private static readonly Regex RadeonModelRegex = new Regex("\\b(?<model>(?:RX\\s*\\d{4}[A-Z]{0,2}|[6789]\\d{2,3}[SMX]))\\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	private static readonly Regex NvidiaModelRegex = new Regex("\\b(?<series>RTX|GTX)\\s*(?<model>\\d{3,4})\\s*(?<suffix>Ti|SUPER)?\\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	private static readonly Regex IntelArcRegex = new Regex("\\bARC\\s*(?<model>[A-Z]?\\d{3}[A-Z]?)\\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	private static readonly Regex IntelUhdRegex = new Regex("\\bUHD\\s*(?:GRAPHICS\\s*)?(?<model>\\d{3})\\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	private static readonly Regex WhitespaceRegex = new Regex("\\s+", RegexOptions.Compiled);

	private static readonly HashSet<string> PlaceholderDmiValues = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"to be filled by o.e.m.", "system product name", "system manufacturer", "system version", "default string", "standard", "standard pc", "chassis manufacture", "not specified", "not available",
		"unknown", "none", "o.e.m.", "oem"
	};

	private static readonly string[] HandheldNameTokens = new string[11]
	{
		"ALLY", "LEGION GO", "AYANEO", "ONEXPLAYER", "AOKZOE", "LOKI", "CLAW", "ZOTAC ZONE", "ORANGEPI NEO", "LINGLONG",
		"GPD"
	};

	private static readonly string[] NvidiaMarkers = new string[3] { "NVIDIA", "GeForce", "Quadro" };

	private static readonly string[] IntelMarkers = new string[3] { "Intel", "Arc", "Iris" };

	private static readonly string[] AmdMarkers = new string[3] { "AMD", "Radeon", "ATI" };

	private static readonly ModelRule[] ModelRules = new ModelRule[15]
	{
		new ModelRule("GPD WIN 5", new string[1] { "G1618-05" }, new string[1] { "G1618-05" }, "\\bWIN\\s*5\\b", MarksWin5: true),
		new ModelRule("GPD WIN MAX 3", new string[1] { "G1638-01" }, new string[1] { "G1638-01" }, null),
		new ModelRule("GPD WIN MINI ULTRA", new string[1] { "G1688-09" }, new string[1] { "G1688-09" }, null),
		new ModelRule("GPD BOX", new string[1] { "G1668-01" }, new string[1] { "G1668-01" }, null),
		new ModelRule("GPD WIN (G1618-08)", new string[1] { "G1618-08" }, new string[1] { "G1618-08" }, null),
		new ModelRule("GPD DUO", new string[1] { "G1622-01" }, new string[1] { "G1622-01" }, null),
		new ModelRule("GPD POCKET 4", new string[1] { "G1628-04" }, new string[1] { "G1628-04" }, null),
		new ModelRule("GPD MICROPC 2", new string[1] { "G1688-08" }, new string[1] { "G1688-08" }, null),
		new ModelRule("GPD WIN MAX 3", new string[1] { "G1619-06" }, Array.Empty<string>(), "\\bWIN\\s*MAX\\s*3\\b"),
		new ModelRule("GPD WIN MAX 2", new string[2] { "G1619-04", "G1619-05" }, Array.Empty<string>(), "\\bWIN\\s*MAX\\s*2\\b"),
		new ModelRule("GPD WIN MINI", new string[1] { "G1617-" }, Array.Empty<string>(), "\\bWIN\\s*MINI\\b"),
		new ModelRule("GPD WIN 4", new string[1] { "G1618-04" }, Array.Empty<string>(), "\\bWIN\\s*4\\b"),
		new ModelRule("ROG ALLY X", new string[1] { "RC72LA" }, new string[1] { "RC72LA" }, "\\bALLY\\s*X\\b"),
		new ModelRule("ROG ALLY", new string[1] { "RC71L" }, new string[1] { "RC71L" }, "\\bROG\\s*ALLY\\b"),
		new ModelRule("LEGION GO", new string[1] { "83E1" }, new string[1] { "83E1" }, "\\bLEGION\\s*GO\\b")
	};

	public static bool IsSupportedGpdEcBoard(string? baseboardProduct)
	{
		if (string.IsNullOrWhiteSpace(baseboardProduct))
		{
			return false;
		}
		string text = baseboardProduct.Trim();
		GpdBoardEcSpec? gpdBoardEcSpec = GpdBoardHardwareCatalog.Match("GPD", text, text);
		if ((object?)gpdBoardEcSpec != null)
		{
			return gpdBoardEcSpec.ControlLevel == GpdEcControlLevel.VerifiedReadWrite;
		}
		return false;
	}

	public static DeviceCapabilityProfile Detect(string? manufacturer, string? productName, string? baseboardProduct, string? gpuName, bool gpdV2Connected, bool ecReady)
	{
		string text = CleanDmi(manufacturer);
		string text2 = CleanDmi(productName);
		string text3 = CleanDmi(baseboardProduct);
		string text4 = NormalizeSpaces(gpuName ?? string.Empty);
		bool isWin5Dmi;
		string text5 = ResolveDisplayModel(text2, text3, out isWin5Dmi);
		HandheldDeviceSpec? handheldDeviceSpec = HandheldBrandCatalog.Match(text, text2, text3);
		if ((object?)handheldDeviceSpec != null && text5.StartsWith("GENERIC", StringComparison.OrdinalIgnoreCase))
		{
			text5 = handheldDeviceSpec.DisplayName;
		}
		string text6 = ExtractShortGpuName(text4);
		string text7 = DetectGpuVendor(text4);
		bool flag = isWin5Dmi;
		bool supportsGpdBackKeys = gpdV2Connected || flag;
		bool supportsEcFan = ecReady || IsSupportedGpdEcBoard(text3) || (handheldDeviceSpec?.HasVerifiedFanWrite ?? false);
		bool isKnownHandheld = flag || IsSupportedGpdEcBoard(text3) || (object?)handheldDeviceSpec != null || IsKnownHandheldModel(text5);
		bool isAsusRogLaptop = (object?)handheldDeviceSpec != null && handheldDeviceSpec.DeviceId.StartsWith("asus-rog-", StringComparison.Ordinal) && !handheldDeviceSpec.DeviceId.Contains("ally", StringComparison.Ordinal);
		string text8 = BuildCompatLabel(isWin5Dmi, isKnownHandheld, text7, isAsusRogLaptop);
		bool supportsGpuTelemetry = string.Equals(text7, "AMD", StringComparison.Ordinal) || string.Equals(text7, "NVIDIA", StringComparison.Ordinal);
		return new DeviceCapabilityProfile(text5, text6, text5 + " · " + text6, text, text2, text3, text4, flag, supportsGpdBackKeys, supportsEcFan, text8)
		{
			GpuVendor = text7,
			IsKnownHandheld = isKnownHandheld,
			SupportsGpuTelemetry = supportsGpuTelemetry,
			LimitedFeatures = BuildLimitedFeatures(flag, supportsEcFan, supportsGpdBackKeys, supportsGpuTelemetry, text7),
			DetectionTrace = BuildDetectionTrace(manufacturer, productName, baseboardProduct, gpuName, text, text2, text3, text4, isWin5Dmi, flag, isKnownHandheld, supportsEcFan, gpdV2Connected, ecReady, text5, text6, text7, text8)
		};
	}

	private static IReadOnlyList<string> BuildDetectionTrace(string? rawManufacturer, string? rawProductName, string? rawBaseboardProduct, string? rawGpuName, string cleanMfg, string cleanProd, string cleanBoard, string cleanGpu, bool matchedWin5Dmi, bool isGpdWin5, bool isKnownHandheld, bool supportsEcFan, bool gpdV2Connected, bool ecReady, string displayModel, string shortGpu, string gpuVendor, string compatLabel)
	{
		string value = ((cleanProd.Length == 0 || cleanBoard.Length == 0) ? "（空 = 占位值被丢弃）" : string.Empty);
		string value2 = ((gpuVendor.Length == 0) ? "未识别" : gpuVendor);
		return new List<string>
		{
			$"DMI 原始: manufacturer='{rawManufacturer ?? ""}' product='{rawProductName ?? ""}' board='{rawBaseboardProduct ?? ""}'",
			$"DMI 清洗: manufacturer='{cleanMfg}' product='{cleanProd}' board='{cleanBoard}'{value}",
			$"机型表: {(matchedWin5Dmi ? "命中 GPD Win 5 DMI" : "未命中 GPD Win 5 DMI")} / displayModel='{displayModel}' / knownHandheld={isKnownHandheld}",
			$"EC 主板表: {cleanBoard} → {(IsSupportedGpdEcBoard(cleanBoard) ? "命中" : "未命中")} / ecReady={ecReady} / supportsEcFan={supportsEcFan}",
			$"GPD V2 手柄: connected={gpdV2Connected} / isGpdWin5={isGpdWin5}",
			$"GPU: name='{rawGpuName ?? ""}' → short='{shortGpu}' vendor='{value2}'",
			"结论: compatMode='" + compatLabel + "' / gpuTelemetry=" + (gpuVendor.Equals("AMD", StringComparison.Ordinal) ? "可用(ADL2)" : gpuVendor.Equals("NVIDIA", StringComparison.Ordinal) ? "可用(NVML)" : "不可用(无后端)")
		};
	}

	public static string DetectGpuVendor(string? gpuName)
	{
		if (string.IsNullOrWhiteSpace(gpuName))
		{
			return string.Empty;
		}
		if (ContainsAny(gpuName, NvidiaMarkers) || NvidiaModelRegex.IsMatch(gpuName))
		{
			return "NVIDIA";
		}
		if (ContainsAny(gpuName, IntelMarkers))
		{
			return "Intel";
		}
		if (ContainsAny(gpuName, AmdMarkers))
		{
			return "AMD";
		}
		return string.Empty;
	}

	private static string BuildCompatLabel(bool matchedWin5Dmi, bool isKnownHandheld, string gpuVendor, bool isAsusRogLaptop = false)
	{
		if (matchedWin5Dmi)
		{
			return "GPD Win 5 满血特调";
		}
		if (isAsusRogLaptop)
		{
			return "华硕 ROG 适配模式";
		}
		if (isKnownHandheld)
		{
			return "通用掌机兼容模式";
		}
		return gpuVendor switch
		{
			"NVIDIA" => "通用 NVIDIA 独显本模式", 
			"Intel" => "通用 Intel 集显模式", 
			"AMD" => "通用 AMD 掌机兼容模式", 
			_ => "通用设备兼容模式", 
		};
	}

	private static bool IsKnownHandheldModel(string displayModel)
	{
		return ContainsAny(displayModel, HandheldNameTokens);
	}

	private static IReadOnlyList<string> BuildLimitedFeatures(bool isGpdWin5, bool supportsEcFan, bool supportsGpdBackKeys, bool supportsGpuTelemetry, string gpuVendor)
	{
		List<string> list = new List<string>();
		if (!supportsEcFan)
		{
			list.Add("EC 风扇/功耗锁：本机主板不在 GPD EC 机型表内，风扇曲线与 TDP 写入由 BIOS 接管");
		}
		if (!isGpdWin5 && !supportsGpdBackKeys)
		{
			list.Add("GPD 专属背键：需要 GPD 手柄固件，本机使用通用手柄映射");
		}
		if (!supportsGpdBackKeys)
		{
			list.Add("厂商背键协议未接入");
		}
		if (!supportsGpuTelemetry)
		{
			string text = (string.IsNullOrEmpty(gpuVendor) ? "非 AMD 显卡" : (gpuVendor + " 显卡"));
			list.Add("GPU 功耗/频率遥测：当前只有 AMD ADL2 后端，" + text + "暂读不到（功耗显示为 --）");
		}
		return list;
	}

	public static string ExtractShortGpuName(string? gpuName)
	{
		string text = DetectGpuVendor(gpuName);
		string result = text switch
		{
			"NVIDIA" => "NVIDIA GPU", 
			"Intel" => "Intel iGPU", 
			"AMD" => "AMD iGPU", 
			_ => "GPU", 
		};
		if (string.IsNullOrWhiteSpace(gpuName))
		{
			return result;
		}
		string text2 = NormalizeSpaces(gpuName);
		if (!(text == "NVIDIA"))
		{
			if (text == "Intel")
			{
				string? text3 = ShortIntelName(text2);
				if (text3 != null)
				{
					return text3;
				}
			}
		}
		else
		{
			string? text4 = ShortNvidiaName(text2);
			if (text4 != null)
			{
				return text4;
			}
		}
		string? text5 = ShortRadeonName(text2);
		if (text5 != null)
		{
			return text5;
		}
		if (text2.Contains("Microsoft Basic", StringComparison.OrdinalIgnoreCase))
		{
			return result;
		}
		string text6 = StripGpuDecorations(text2);
		if (text6.Length == 0)
		{
			return result;
		}
		return TruncateClean(text6, 12);
	}

	private static string? ShortNvidiaName(string normalized)
	{
		Match match = NvidiaModelRegex.Match(normalized);
		if (!match.Success)
		{
			return null;
		}
		string text = match.Groups["series"].Value.ToUpperInvariant();
		string value = match.Groups["model"].Value;
		string text2 = match.Groups["suffix"].Value.ToUpperInvariant();
		string text3 = ((text2.Length > 0) ? $"{text} {value} {text2}" : (text + " " + value));
		if (text3.Length > 12)
		{
			return null;
		}
		return text3;
	}

	private static string? ShortIntelName(string normalized)
	{
		Match match = IntelArcRegex.Match(normalized);
		if (match.Success)
		{
			string text = "Arc " + match.Groups["model"].Value.ToUpperInvariant();
			if (text.Length <= 12)
			{
				return text;
			}
		}
		Match match2 = IntelUhdRegex.Match(normalized);
		if (match2.Success)
		{
			return "UHD " + match2.Groups["model"].Value;
		}
		if (normalized.Contains("Iris", StringComparison.OrdinalIgnoreCase))
		{
			return "Iris Xe";
		}
		return null;
	}

	private static string? ShortRadeonName(string normalized)
	{
		Match match = RadeonModelRegex.Match(normalized);
		if (!match.Success)
		{
			return null;
		}
		string text = NormalizeSpaces(match.Groups["model"].Value).ToUpperInvariant();
		if (text.Length > 12)
		{
			return null;
		}
		return text;
	}

	private static string StripGpuDecorations(string normalized)
	{
		return NormalizeSpaces(Regex.Replace(Regex.Replace(normalized, "\\((?:TM|R)\\)", string.Empty, RegexOptions.IgnoreCase), "\\b(?:AMD|ATI|NVIDIA|Intel|GeForce|Radeon|Graphics|Adapter|Series|Processor|Laptop|GPU)\\b", string.Empty, RegexOptions.IgnoreCase)).Trim(' ', '-', '_');
	}

	private static string ResolveDisplayModel(string productName, string baseboardProduct, out bool isWin5Dmi)
	{
		isWin5Dmi = false;
		string combined = (productName + " " + baseboardProduct).Trim();
		ModelRule[] modelRules = ModelRules;
		foreach (ModelRule modelRule in modelRules)
		{
			if (RuleMatches(modelRule, productName, baseboardProduct, combined))
			{
				isWin5Dmi = modelRule.MarksWin5;
				return modelRule.DisplayName;
			}
		}
		HandheldDeviceSpec? handheldDeviceSpec = HandheldBrandCatalog.Match(string.Empty, productName, baseboardProduct);
		if ((object?)handheldDeviceSpec != null)
		{
			bool keepFullProductName = handheldDeviceSpec.DeviceId.StartsWith("asus-rog-", StringComparison.Ordinal) && !handheldDeviceSpec.DeviceId.Contains("ally", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(productName);
			return keepFullProductName ? TruncateClean(productName.ToUpperInvariant(), 36) : handheldDeviceSpec.DisplayName;
		}
		return TruncateClean(((!string.IsNullOrEmpty(productName)) ? productName : ((!string.IsNullOrEmpty(baseboardProduct)) ? baseboardProduct : "GENERIC PC")).ToUpperInvariant(), 36);
	}

	private static bool RuleMatches(ModelRule rule, string productName, string board, string combined)
	{
		if (ContainsAny(board, rule.BoardTokens))
		{
			return true;
		}
		if (ContainsAny(productName, rule.ProductTokens))
		{
			return true;
		}
		if (rule.CombinedPattern != null)
		{
			return Regex.IsMatch(combined, rule.CombinedPattern, RegexOptions.IgnoreCase);
		}
		return false;
	}

	private static string CleanDmi(string? raw)
	{
		if (string.IsNullOrWhiteSpace(raw))
		{
			return string.Empty;
		}
		string text = NormalizeSpaces(raw);
		if (!PlaceholderDmiValues.Contains(text))
		{
			return text;
		}
		return string.Empty;
	}

	private static string NormalizeSpaces(string value)
	{
		return WhitespaceRegex.Replace(value.Trim(), " ");
	}

	private static bool ContainsAny(string source, string[] tokens)
	{
		if (string.IsNullOrEmpty(source))
		{
			return false;
		}
		foreach (string value in tokens)
		{
			if (source.Contains(value, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		return false;
	}

	private static string TruncateClean(string value, int maxLen)
	{
		if (value.Length <= maxLen)
		{
			return value;
		}
		string text = value.Substring(0, maxLen).TrimEnd(' ', '-', '_', '.', '/');
		if (!string.IsNullOrEmpty(text))
		{
			return text;
		}
		return value.Substring(0, maxLen);
	}
}
