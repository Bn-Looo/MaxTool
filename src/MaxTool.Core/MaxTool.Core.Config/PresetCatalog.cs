using System;
using System.Collections.Generic;
using System.Globalization;
using MaxTool.Core.Models;

namespace MaxTool.Core.Config;

public static class PresetCatalog
{
	private readonly record struct PresetFingerprint(string SrMode, string Fg, int XeFgMultiplier, bool DynamicMfg, int DynamicTargetFps, string Vsync, int FramerateLimit, bool OptiPatcher, bool Fakenvapi, bool SpoofDxgi, int DxgiVramGb, string Vendor, bool GpuNameBlank, bool Streamline, bool Watermark);

	private const string PresetAutoToken = "auto";

	private const string PresetFsrInt8Token = "fsr4_int8";

	private const string PresetFsrLiteToken = "fsr4_int8_lite";

	private const string PresetXessToken = "xess";

	private const string PresetFsr31Token = "fsr31";

	private const string PresetCustomToken = "custom";

	public static IReadOnlyList<InjectionPreset> GetPresets()
	{
		return new List<InjectionPreset>
		{
			ComposePresetEntry("strix-halo-quality", "画质优先", "默认 3X 帧生成", "默认启用 FSR 4.1.2 INT8 超分搭配 Intel XeSS 帧生成 (XeFG 3X)，并启用 Anti-Lag 2 与智能 DLSS-G 接管，兼顾画质与流畅度。", "绝大多数 DX12 单机大作（如黑神话、真三起源、仁王 3 等）", "fsr4_int8", "ffx", "ffx_12", "ffx_12", "xefg", fsr4Int8Hint: true, "auto", "on", 3),
			ComposePresetEntry("handheld-lite-xefg", "掌机优先", "轻量高帧 · 默认 3X", "切换至开销更低的 FSR 4.1.2 INT8 Lite 轻量模型配合 XeFG 3X 帧生成，在掌机功耗墙下换取更高基础帧率与更低渲染耗时。", "高负载虚幻 5 新作 / 需要稳定高帧率或省电续航", "fsr4_int8_lite", "ffx", "ffx_12", "ffx_12", "xefg", fsr4Int8Hint: true, "auto", "on", 3),
			ComposePresetEntry("low-latency-upscale", "FSR 4.1.2 纯超分 (无插帧)", "动作 / 魂类低延迟", "仅启用 FSR 4.1.2 INT8 超分与 Anti-Lag 2 管线，关闭帧生成以消除额外输入延迟与 UI 伪影。", "动作格斗 / 魂类 / 竞技及对跟手度要求极高的场景", "fsr4_int8", "ffx", "ffx_12", "ffx_12", "nofg", fsr4Int8Hint: true, "upscaler", "auto"),
			ComposePresetEntry("xess-antishimmer", "XeSS 2.0 + XeFG 稳态方案", "植被 / 细线 / 粒子抗闪烁", "使用 Intel XeSS 2.0 超分配合 XeFG 帧生成，有效缓解部分游戏远景栅栏、草地与细小粒子闪烁。", "UE5 远景多闪烁游戏 / 偏好稳态抗锯齿场景", "xess", "xess", "xess_12", "xess_12", "xefg", fsr4Int8Hint: false)
		};
	}

	public static InjectionPreset GetById(string? id)
	{
		IReadOnlyList<InjectionPreset> presets = GetPresets();
		foreach (InjectionPreset item in presets)
		{
			if (string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase))
			{
				return item;
			}
		}
		return presets[0];
	}

	public static int NormalizeXeFgMultiplier(int multiplier)
	{
		return Math.Clamp(multiplier, 2, 6);
	}

	public static int NormalizeXeFgDynamicTargetFps(int targetFps)
	{
		if (targetFps < 10)
		{
			return 0;
		}
		return targetFps;
	}

	public static void ApplyToIni(IniDocument doc, OptiScalerConfig settings, bool gameHasNativeDlssG = false)
	{
		bool flag = doc.Get("FSR", "Fsr4GpuSupport") != null;
		EmitUpscalerSelection(doc, settings, PickEffectiveSrMode(settings), flag);
		string text;
		if (flag)
		{
			doc.Set("FSR", "Fsr4EnableWatermark", settings.Fsr4Watermark ? "true" : "false");
			EmitXeFgAndSync(doc, settings);
		}
		else
		{
			text = (settings.VsyncMode ?? "auto").Trim().ToLowerInvariant();
			if (!(text == "on"))
			{
				if (text == "off")
				{
					doc.Set("V-Sync", "OverrideVsync", "true");
					doc.Set("V-Sync", "ForceVsync", "false");
				}
				else
				{
					doc.Set("V-Sync", "OverrideVsync", "auto");
					doc.Set("V-Sync", "ForceVsync", "auto");
				}
			}
			else
			{
				doc.Set("V-Sync", "OverrideVsync", "true");
				doc.Set("V-Sync", "ForceVsync", "true");
			}
		}
		string text2 = (settings.FgInputMode ?? "auto").Trim().ToLowerInvariant();
		text = ((text2 == "dlssg") ? "dlssg" : ((text2 == "upscaler") ? "upscaler" : (gameHasNativeDlssG ? "dlssg" : "upscaler")));
		string text3 = text;
		string text4 = (settings.FgType ?? "xefg").Trim().ToLowerInvariant();
		bool flag2 = flag;
		if (flag2)
		{
			bool flag3;
			switch (text4)
			{
			case "xefg":
			case "dlssg":
			case "flipmeter":
				flag3 = true;
				break;
			default:
				flag3 = false;
				break;
			}
			flag2 = flag3;
		}
		bool needsMfgOverride = flag2 && (NormalizeXeFgMultiplier(settings.XeFgMultiplier) > 2 || settings.XeFgDynamicMfg);
		EmitFrameGeneration(doc, text4, text3, needsMfgOverride);
		string text5 = (settings.HudFixMode ?? "auto").Trim().ToLowerInvariant();
		if (text5 == "true" || text5 == "false")
		{
			doc.Set("OptiFG", "HUDFix", text5);
		}
		else
		{
			switch (text4)
			{
			case "xefg":
			case "optifg":
			case "fsrfg":
			case "dlssg":
				flag2 = true;
				break;
			default:
				flag2 = false;
				break;
			}
			bool flag4 = flag2 && text3 == "upscaler";
			doc.Set("OptiFG", "HUDFix", flag4 ? "true" : "auto");
		}
		if (settings.SharpnessEnabled)
		{
			double num = double.IsFinite(settings.Sharpness) ? Math.Clamp(settings.Sharpness, 0.0, 1.0) : 0.0;
			doc.Set("Sharpness", "OverrideSharpness", "true");
			doc.Set("Sharpness", "Sharpness", num.ToString("0.00", CultureInfo.InvariantCulture));
			doc.Set("CAS", "Enabled", "true");
		}
		else
		{
			doc.Set("Sharpness", "OverrideSharpness", "auto");
			doc.Set("CAS", "Enabled", "auto");
		}
		string text6 = (settings.UpscaleQualityOverride ?? "auto").Trim();
		switch (text6)
		{
		case "1.0":
		case "1.3":
		case "1.5":
		case "1.7":
		case "2.0":
		case "3.0":
			flag2 = true;
			break;
		default:
			flag2 = false;
			break;
		}
		if (flag2)
		{
			doc.Set("UpscaleRatio", "UpscaleRatioOverrideEnabled", "true");
			doc.Set("UpscaleRatio", "UpscaleRatioOverrideValue", text6);
		}
		else
		{
			doc.Set("UpscaleRatio", "UpscaleRatioOverrideEnabled", "auto");
			doc.Set("UpscaleRatio", "UpscaleRatioOverrideValue", "auto");
		}
		string text7 = (settings.MipmapBiasOverride ?? "auto").Trim();
		switch (text7)
		{
		case "-0.5":
		case "-1.0":
		case "-1.5":
		case "0":
			flag2 = true;
			break;
		default:
			flag2 = false;
			break;
		}
		doc.Set("Mipmap", "MipmapBiasOverride", flag2 ? text7 : "auto");
		doc.Set("Framerate", "FramerateLimit", (settings.FramerateLimit > 0) ? settings.FramerateLimit.ToString(CultureInfo.InvariantCulture) : "auto");
		doc.Set("Menu", "ShortcutKey", string.IsNullOrWhiteSpace(settings.ShortcutKeyHex) ? "0x2D" : settings.ShortcutKeyHex);
		doc.Set("Menu", "FGShortcutKey", string.IsNullOrWhiteSpace(settings.FgShortcutKeyHex) ? "0x23" : settings.FgShortcutKeyHex);
		doc.Set("Menu", "ShowFps", settings.ShowOpMiniFps ? "true" : "auto");
		doc.Set("Plugins", "LoadAsiPlugins", settings.EnableOptiPatcher ? "true" : "false");
		doc.Set("NvApi", "OverrideNvapiDll", settings.EnableFakenvapi ? "true" : "false");
		doc.Set("Log", "LogToFile", "true");
		doc.Set("Log", "LogLevel", "2");
		doc.Set("Spoofing", "StreamlineSpoofing", settings.StreamlineSpoofing ? "true" : "false");
		EmitDxgiIdentity(doc, settings);
	}

	public static OptiScalerConfig ReadConfigFromIni(IniDocument doc, OptiScalerConfig? seedConfig = null)
	{
		OptiScalerConfig optiScalerConfig = seedConfig?.Clone() ?? new OptiScalerConfig();
		string? text = doc.Get("Upscalers", "Dx12Upscaler")?.Trim();
		string? text2 = doc.Get("Upscalers", "Dx11Upscaler")?.Trim();
		string? text3 = doc.Get("Upscalers", "VulkanUpscaler")?.Trim();
		if (!string.IsNullOrWhiteSpace(text))
		{
			optiScalerConfig.Dx12Upscaler = text;
		}
		if (!string.IsNullOrWhiteSpace(text2))
		{
			optiScalerConfig.Dx11Upscaler = text2;
		}
		if (!string.IsNullOrWhiteSpace(text3))
		{
			optiScalerConfig.VulkanUpscaler = text3;
		}
		string dx12Lower = (text ?? optiScalerConfig.Dx12Upscaler).Trim().ToLowerInvariant();
		AdoptFsrSettings(optiScalerConfig, dx12Lower, doc.Get("FSR", "Fsr4GpuSupport")?.Trim().ToLowerInvariant(), doc.Get("FSR", "Fsr4Model")?.Trim().ToLowerInvariant(), doc.Get("FSR", "Fsr4ForceEnableInt8")?.Trim().ToLowerInvariant());
		if (TryReadSwitch(doc.Get("FSR", "Fsr4EnableWatermark"), out var rawText))
		{
			optiScalerConfig.Fsr4Watermark = rawText;
		}
		LoadFrameGeneration(doc, optiScalerConfig, seedConfig);
		LoadXeFgSettings(doc, optiScalerConfig);
		LoadSyncSettings(doc, optiScalerConfig);
		string? text4 = doc.Get("Framerate", "FramerateLimit")?.Trim();
		if (int.TryParse(text4, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) && result >= 0)
		{
			optiScalerConfig.FramerateLimit = result;
		}
		else if (string.Equals(text4, "auto", StringComparison.OrdinalIgnoreCase))
		{
			optiScalerConfig.FramerateLimit = 0;
		}
		string? text5 = doc.Get("Menu", "ShortcutKey")?.Trim();
		if (!string.IsNullOrWhiteSpace(text5) && !string.Equals(text5, "auto", StringComparison.OrdinalIgnoreCase))
		{
			optiScalerConfig.ShortcutKeyHex = text5;
		}
		string? text6 = doc.Get("Menu", "FGShortcutKey")?.Trim();
		if (!string.IsNullOrWhiteSpace(text6) && !string.Equals(text6, "auto", StringComparison.OrdinalIgnoreCase))
		{
			optiScalerConfig.FgShortcutKeyHex = text6;
		}
		string? text7 = doc.Get("Menu", "ShowFps")?.Trim();
		if (TryReadSwitch(text7, out var rawText2))
		{
			optiScalerConfig.ShowOpMiniFps = rawText2;
		}
		else if (string.Equals(text7, "auto", StringComparison.OrdinalIgnoreCase))
		{
			optiScalerConfig.ShowOpMiniFps = false;
		}
		string? text8 = doc.Get("Sharpness", "OverrideSharpness")?.Trim();
		if (TryReadSwitch(text8, out var rawText3))
		{
			optiScalerConfig.SharpnessEnabled = rawText3;
		}
		else if (string.Equals(text8, "auto", StringComparison.OrdinalIgnoreCase))
		{
			optiScalerConfig.SharpnessEnabled = false;
		}
		if (double.TryParse(doc.Get("Sharpness", "Sharpness")?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var result2) && double.IsFinite(result2))
		{
			optiScalerConfig.Sharpness = Math.Clamp(result2, 0.0, 1.0);
		}
		string? text9 = doc.Get("UpscaleRatio", "UpscaleRatioOverrideEnabled")?.Trim().ToLowerInvariant();
		string? text10 = doc.Get("UpscaleRatio", "UpscaleRatioOverrideValue")?.Trim();
		bool flag = text9 == "true";
		if (flag)
		{
			bool flag2;
			switch (text10)
			{
			case "1.0":
			case "1.3":
			case "1.5":
			case "1.7":
			case "2.0":
			case "3.0":
				flag2 = true;
				break;
			default:
				flag2 = false;
				break;
			}
			flag = flag2;
		}
		if (flag && text10 != null)
		{
			optiScalerConfig.UpscaleQualityOverride = text10;
		}
		else if (text9 == "false" || text9 == "auto")
		{
			optiScalerConfig.UpscaleQualityOverride = "auto";
		}
		string? text11 = doc.Get("OptiFG", "HUDFix")?.Trim().ToLowerInvariant();
		switch (text11)
		{
		case "true":
		case "false":
		case "auto":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (flag)
		{
			bool flag3 = string.Equals(seedConfig?.HudFixMode, "auto", StringComparison.OrdinalIgnoreCase);
			flag = text11 == "true" && flag3 && (string.Equals(optiScalerConfig.FgInputMode, "upscaler", StringComparison.OrdinalIgnoreCase) || string.Equals(optiScalerConfig.FgInputMode, "auto", StringComparison.OrdinalIgnoreCase));
			if (flag)
			{
				bool flag4;
				switch (optiScalerConfig.FgType)
				{
				case "xefg":
				case "optifg":
				case "fsrfg":
				case "dlssg":
					flag4 = true;
					break;
				default:
					flag4 = false;
					break;
				}
				flag = flag4;
			}
			bool flag5 = flag;
			optiScalerConfig.HudFixMode = (flag5 ? "auto" : text11 ?? "auto");
		}
		string? text12 = doc.Get("Mipmap", "MipmapBiasOverride")?.Trim();
		switch (text12)
		{
		case "-0.5":
		case "-1.0":
		case "-1.5":
		case "0":
		case "auto":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (flag && text12 != null)
		{
			optiScalerConfig.MipmapBiasOverride = text12;
		}
		if (TryReadSwitch(doc.Get("Plugins", "LoadAsiPlugins"), out var rawText4))
		{
			optiScalerConfig.EnableOptiPatcher = rawText4;
		}
		if (TryReadSwitch(doc.Get("NvApi", "OverrideNvapiDll"), out var rawText5))
		{
			optiScalerConfig.EnableFakenvapi = rawText5;
		}
		if (TryReadSwitch(doc.Get("Spoofing", "StreamlineSpoofing"), out var rawText6))
		{
			optiScalerConfig.StreamlineSpoofing = rawText6;
		}
		LoadDxgiIdentity(doc, optiScalerConfig);
		return optiScalerConfig;
	}

	public static string MatchPresetId(OptiScalerConfig settings)
	{
		PresetFingerprint presetFingerprint = SnapshotConfig(settings);
		foreach (InjectionPreset preset in GetPresets())
		{
			if (presetFingerprint == SnapshotConfig(preset.Config))
			{
				return preset.Id;
			}
		}
		return "custom";
	}

	private static InjectionPreset ComposePresetEntry(string id, string name, string subtitle, string description, string recommendedFor, string srKey, string dx12, string dx11, string vulkan, string fgType, bool fsr4Int8Hint, string fgInput = "auto", string vsync = "on", int xeFgMultiplier = 2)
	{
		return new InjectionPreset
		{
			Id = id,
			Name = name,
			Subtitle = subtitle,
			Description = description,
			RecommendedFor = recommendedFor,
			Config = new OptiScalerConfig
			{
				ProxyDllName = "auto",
				SrMode = srKey,
				Dx12Upscaler = dx12,
				Dx11Upscaler = dx11,
				VulkanUpscaler = vulkan,
				FgType = fgType,
				FgInputMode = fgInput,
				EnableOptiPatcher = true,
				EnableFakenvapi = true,
				SpoofDxgi = true,
				StreamlineSpoofing = true,
				ShortcutKeyHex = "0x2D",
				EnableFsr4Int8Hint = fsr4Int8Hint,
				Fsr4Watermark = false,
				VsyncMode = vsync,
				XeFgMultiplier = NormalizeXeFgMultiplier(xeFgMultiplier)
			}
		};
	}

	private static string CanonicalUpscalerKey(string? rawText, bool modernFormat)
	{
		if (string.IsNullOrWhiteSpace(rawText))
		{
			return "auto";
		}
		string text = rawText.Trim().ToLowerInvariant();
		if (modernFormat)
		{
			if (!(text == "fsr31"))
			{
				if (text == "fsr31_12")
				{
					return "ffx_12";
				}
				return rawText.Trim();
			}
			return "ffx";
		}
		if (!(text == "ffx"))
		{
			if (text == "ffx_12")
			{
				return "fsr31_12";
			}
			return rawText.Trim();
		}
		return "fsr31";
	}

	private static string PickEffectiveSrMode(OptiScalerConfig settings)
	{
		string text = (settings.SrMode ?? string.Empty).Trim().ToLowerInvariant();
		bool flag;
		switch (text)
		{
		case "fsr4_int8":
		case "fsr4_int8_lite":
		case "xess":
		case "fsr31":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (flag)
		{
			return text;
		}
		string text2 = (settings.Dx12Upscaler ?? string.Empty).Trim().ToLowerInvariant();
		if (text2 == "xess" || text2 == "xess_12")
		{
			return "xess";
		}
		if (settings.EnableFsr4Int8Hint)
		{
			return "fsr4_int8";
		}
		if (!(text2 == "ffx") && !(text2 == "fsr31"))
		{
			return "custom";
		}
		return "fsr31";
	}

	private static void EmitUpscalerSelection(IniDocument doc, OptiScalerConfig settings, string srKey, bool modernFormat)
	{
		bool flag;
		switch (srKey)
		{
		case "fsr4_int8":
		case "fsr4_int8_lite":
		case "fsr31":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (flag)
		{
			bool flag2 = srKey != "fsr31";
			doc.Set("Upscalers", "Dx12Upscaler", modernFormat ? "ffx" : "fsr31");
			doc.Set("Upscalers", "Dx11Upscaler", modernFormat ? "ffx_12" : "fsr31_12");
			doc.Set("Upscalers", "VulkanUpscaler", modernFormat ? "ffx_12" : "fsr31_12");
			if (modernFormat)
			{
				doc.Set("FSR", "UpscalerIndex", "0");
				string value = ((srKey == "fsr4_int8") ? "2" : ((!(srKey == "fsr4_int8_lite")) ? "0" : "4"));
				doc.Set("FSR", "Fsr4GpuSupport", value);
				value = ((srKey == "fsr4_int8") ? "1" : ((!(srKey == "fsr4_int8_lite")) ? "auto" : "3"));
				doc.Set("FSR", "Fsr4Model", value);
				if (flag2)
				{
					doc.Set("FSR", "FsrAgilitySDKUpgrade", "true");
				}
			}
			else
			{
				doc.Set("FSR", "Fsr4ForceEnableInt8", flag2 ? "true" : "false");
			}
		}
		else if (srKey == "xess")
		{
			doc.Set("Upscalers", "Dx12Upscaler", "xess");
			doc.Set("Upscalers", "Dx11Upscaler", "xess_12");
			doc.Set("Upscalers", "VulkanUpscaler", "xess_12");
			if (modernFormat)
			{
				doc.Set("FSR", "Fsr4GpuSupport", "0");
				doc.Set("FSR", "Fsr4Model", "auto");
			}
			else
			{
				doc.Set("FSR", "Fsr4ForceEnableInt8", "false");
			}
		}
		else
		{
			doc.Set("Upscalers", "Dx11Upscaler", CanonicalUpscalerKey(settings.Dx11Upscaler, modernFormat));
			doc.Set("Upscalers", "Dx12Upscaler", CanonicalUpscalerKey(settings.Dx12Upscaler, modernFormat));
			doc.Set("Upscalers", "VulkanUpscaler", CanonicalUpscalerKey(settings.VulkanUpscaler, modernFormat));
		}
	}

	private static void EmitFrameGeneration(IniDocument doc, string fg, string effectiveFgInput, bool needsMfgOverride)
	{
		string value;
		string value2;
		string value3;
		switch (fg)
		{
		case "nofg":
			value = "false";
			value2 = "nofg";
			value3 = "nofg";
			break;
		case "nukems":
			value = "true";
			value2 = "nukems";
			value3 = "nukems";
			break;
		case "xefg":
			value = ((effectiveFgInput == "dlssg" && !needsMfgOverride) ? "auto" : "true");
			value2 = effectiveFgInput;
			value3 = "xefg";
			break;
		case "optifg":
		case "fsrfg":
			value = ((effectiveFgInput == "dlssg") ? "auto" : "true");
			value2 = effectiveFgInput;
			value3 = "fsrfg";
			break;
		case "dlssg":
			value = (needsMfgOverride ? "true" : "auto");
			value2 = ((effectiveFgInput == "upscaler") ? "upscaler" : "dlssg");
			value3 = "dlssg";
			break;
		case "flipmeter":
			value = "true";
			value2 = effectiveFgInput;
			value3 = "flipmeter";
			break;
		default:
			value = "true";
			value2 = "auto";
			value3 = "auto";
			break;
		}
		doc.Set("FrameGen", "Enabled", value);
		doc.Set("FrameGen", "FGInput", value2);
		doc.Set("FrameGen", "FGOutput", value3);
	}

	private static void EmitXeFgAndSync(IniDocument doc, OptiScalerConfig settings)
	{
		string text = (settings.FgType ?? "xefg").Trim().ToLowerInvariant();
		string value = (NormalizeXeFgMultiplier(settings.XeFgMultiplier) - 1).ToString(CultureInfo.InvariantCulture);
		int num = (settings.XeFgDynamicMfg ? NormalizeXeFgDynamicTargetFps(settings.XeFgDynamicTargetFps) : 0);
		string value2 = ((num >= 10) ? num.ToString(CultureInfo.InvariantCulture) : "auto");
		switch (text)
		{
		case "xefg":
			doc.Set("XeFG", "InterpolationCount", value);
			doc.Set("XeFG", "DynamicMFG", settings.XeFgDynamicMfg ? "true" : "false");
			doc.Set("XeFG", "FramerateTargetDMFG", value2);
			doc.Set("DLSSG", "InterpolationCount", "auto");
			doc.Set("FlipMeter", "InterpolationCount", "auto");
			break;
		case "dlssg":
			doc.Set("DLSSG", "InterpolationCount", value);
			doc.Set("DLSSG", "DynamicMFG", settings.XeFgDynamicMfg ? "true" : "false");
			doc.Set("DLSSG", "FramerateTargetDMFG", value2);
			doc.Set("XeFG", "InterpolationCount", "auto");
			doc.Set("XeFG", "DynamicMFG", "auto");
			doc.Set("XeFG", "FramerateTargetDMFG", "auto");
			doc.Set("FlipMeter", "InterpolationCount", "auto");
			break;
		case "flipmeter":
			doc.Set("FlipMeter", "InterpolationCount", value);
			doc.Set("XeFG", "InterpolationCount", "auto");
			doc.Set("XeFG", "DynamicMFG", "auto");
			doc.Set("XeFG", "FramerateTargetDMFG", "auto");
			doc.Set("DLSSG", "InterpolationCount", "auto");
			break;
		default:
			doc.Set("XeFG", "InterpolationCount", "auto");
			doc.Set("XeFG", "DynamicMFG", "auto");
			doc.Set("XeFG", "FramerateTargetDMFG", "auto");
			doc.Set("DLSSG", "InterpolationCount", "auto");
			doc.Set("FlipMeter", "InterpolationCount", "auto");
			break;
		}
		string text2 = (settings.VsyncMode ?? "on").Trim().ToLowerInvariant();
		if (!(text2 == "on"))
		{
			if (text2 == "off")
			{
				doc.Set("V-Sync", "OverrideVsync", "true");
				doc.Set("V-Sync", "ForceVsync", "false");
				doc.Set("V-Sync", "SyncInterval", "0");
			}
			else
			{
				doc.Set("V-Sync", "OverrideVsync", "auto");
				doc.Set("V-Sync", "ForceVsync", "auto");
				doc.Set("V-Sync", "SyncInterval", "auto");
			}
		}
		else
		{
			doc.Set("V-Sync", "OverrideVsync", "true");
			doc.Set("V-Sync", "ForceVsync", "true");
			doc.Set("V-Sync", "SyncInterval", "1");
		}
	}

	private static void EmitDxgiIdentity(IniDocument doc, OptiScalerConfig settings)
	{
		if (!settings.SpoofDxgi)
		{
			doc.Set("Spoofing", "Dxgi", "false");
			doc.Set("Spoofing", "DxgiVRAM", "auto");
			return;
		}
		string? text = settings.SpoofedVendorId?.Trim();
		bool flag = !string.IsNullOrWhiteSpace(text) && !string.Equals(text, "auto", StringComparison.OrdinalIgnoreCase);
		doc.Set("Spoofing", "Dxgi", flag ? "true" : "auto");
		doc.Set("Spoofing", "DxgiVRAM", (settings.DxgiVramGb > 0) ? settings.DxgiVramGb.ToString(CultureInfo.InvariantCulture) : "auto");
		if (flag && text != null)
		{
			doc.Set("Spoofing", "SpoofedVendorId", text);
			string? text2 = settings.SpoofedDeviceId?.Trim();
			doc.Set("Spoofing", "SpoofedDeviceId", (string.IsNullOrWhiteSpace(text2) || string.Equals(text2, "auto", StringComparison.OrdinalIgnoreCase)) ? "0x2684" : text2);
			if (!string.IsNullOrWhiteSpace(settings.SpoofedGpuName))
			{
				doc.Set("Spoofing", "SpoofedGPUName", settings.SpoofedGpuName.Trim());
			}
		}
	}

	private static void AdoptFsrSettings(OptiScalerConfig draft, string dx12Lower, string? fsr4Support, string? fsr4Model, string? fsr4ForceInt8)
	{
		if (dx12Lower == "xess" || dx12Lower == "xess_12")
		{
			draft.SrMode = "xess";
			draft.EnableFsr4Int8Hint = false;
			return;
		}
		bool flag;
		switch (dx12Lower)
		{
		default:
			if (dx12Lower.Length == 0)
			{
				goto case "ffx";
			}
			goto case null;
		case "ffx":
		case "ffx_12":
		case "fsr31":
		case "fsr31_12":
		case "auto":
			flag = true;
			break;
		case null:
			flag = false;
			break;
		}
		if (!flag && dx12Lower != null)
		{
			draft.SrMode = dx12Lower;
			return;
		}
		switch (fsr4Support)
		{
		case "0":
		case "false":
			flag = true;
			goto IL_0116;
		default:
			flag = false;
			goto IL_0116;
		case null:
			{
				if (fsr4ForceInt8 == "true")
				{
					draft.SrMode = (string.Equals(draft.SrMode, "fsr4_int8_lite", StringComparison.OrdinalIgnoreCase) ? "fsr4_int8_lite" : "fsr4_int8");
					draft.EnableFsr4Int8Hint = true;
				}
				else if (fsr4ForceInt8 == "false")
				{
					draft.SrMode = "fsr31";
					draft.EnableFsr4Int8Hint = false;
				}
				break;
			}
			IL_0116:
			if (flag)
			{
				draft.SrMode = "fsr31";
				draft.EnableFsr4Int8Hint = false;
				break;
			}
			if (!(fsr4Model == "3"))
			{
				bool flag2;
				switch (fsr4Support)
				{
				case "1":
				case "2":
				case "3":
				case "true":
					flag = true;
					goto IL_0186;
				default:
					flag = false;
					goto IL_0186;
				case "4":
					break;
					IL_0186:
					flag2 = flag;
					if (!flag2)
					{
						bool flag3;
						switch (fsr4Model)
						{
						case "0":
						case "1":
						case "2":
						case "4":
						case "5":
							flag3 = true;
							break;
						default:
							flag3 = false;
							break;
						}
						flag2 = flag3;
					}
					if (flag2)
					{
						draft.SrMode = "fsr4_int8";
						draft.EnableFsr4Int8Hint = true;
					}
					return;
				}
			}
			draft.SrMode = "fsr4_int8_lite";
			draft.EnableFsr4Int8Hint = true;
			break;
		}
	}

	private static void LoadFrameGeneration(IniDocument doc, OptiScalerConfig draft, OptiScalerConfig? seedConfig)
	{
		string? obj = doc.Get("FrameGen", "Enabled")?.Trim().ToLowerInvariant();
		string? text = doc.Get("FrameGen", "FGInput")?.Trim().ToLowerInvariant();
		string? text2 = doc.Get("FrameGen", "FGOutput")?.Trim().ToLowerInvariant();
		if (obj == "false" || text2 == "nofg" || text == "nofg")
		{
			draft.FgType = "nofg";
		}
		else if (text2 == "nukems" || text == "nukems")
		{
			draft.FgType = "nukems";
		}
		else
		{
			bool flag;
			switch (text2)
			{
			case "xefg":
				draft.FgType = "xefg";
				break;
			case "fsrfg":
			case "optifg":
				flag = true;
				goto IL_00fe;
			default:
				{
					flag = false;
					goto IL_00fe;
				}
				IL_00fe:
				if (flag)
				{
					draft.FgType = "optifg";
				}
				else if (text2 == "dlssg")
				{
					draft.FgType = "dlssg";
				}
				else if (text2 == "flipmeter")
				{
					draft.FgType = "flipmeter";
				}
				break;
			}
		}
		if ((text == "dlssg" || text == "upscaler") && (seedConfig == null || !string.Equals(seedConfig.FgInputMode, "auto", StringComparison.OrdinalIgnoreCase)))
		{
			draft.FgInputMode = text;
		}
	}

	private static void LoadXeFgSettings(IniDocument doc, OptiScalerConfig draft)
	{
		string text = (draft.FgType ?? "xefg").Trim().ToLowerInvariant();
		string text2 = ((text == "dlssg") ? "DLSSG" : ((!(text == "flipmeter")) ? "XeFG" : "FlipMeter"));
		string? text3 = doc.Get(text2, "InterpolationCount")?.Trim();
		int result;
		if (string.Equals(text3, "auto", StringComparison.OrdinalIgnoreCase))
		{
			draft.XeFgMultiplier = 2;
		}
		else if (int.TryParse(text3, NumberStyles.Integer, CultureInfo.InvariantCulture, out result) && result >= 1)
		{
			draft.XeFgMultiplier = NormalizeXeFgMultiplier(result + 1);
		}
		string? text4 = doc.Get(text2 == "DLSSG" ? "DLSSG" : "XeFG", "DynamicMFG")?.Trim();
		bool rawText;
		if (string.Equals(text4, "auto", StringComparison.OrdinalIgnoreCase))
		{
			draft.XeFgDynamicMfg = false;
		}
		else if (TryReadSwitch(text4, out rawText))
		{
			draft.XeFgDynamicMfg = rawText;
		}
		string? text5 = doc.Get((text2 == "DLSSG") ? "DLSSG" : "XeFG", "FramerateTargetDMFG")?.Trim();
		double result2;
		if (string.Equals(text5, "auto", StringComparison.OrdinalIgnoreCase))
		{
			draft.XeFgDynamicTargetFps = 0;
		}
		else if (double.TryParse(text5, NumberStyles.Float, CultureInfo.InvariantCulture, out result2))
		{
			draft.XeFgDynamicTargetFps = ((result2 >= 10.0) ? ((int)Math.Round(result2)) : 0);
		}
	}

	private static void LoadSyncSettings(IniDocument doc, OptiScalerConfig draft)
	{
		string? text = doc.Get("V-Sync", "OverrideVsync")?.Trim().ToLowerInvariant();
		string? text2 = doc.Get("V-Sync", "ForceVsync")?.Trim().ToLowerInvariant();
		if (text == "true" && text2 == "true")
		{
			draft.VsyncMode = "on";
		}
		else if (text == "true" && text2 == "false")
		{
			draft.VsyncMode = "off";
		}
		else if (text != null)
		{
			draft.VsyncMode = "auto";
		}
	}

	private static void LoadDxgiIdentity(IniDocument doc, OptiScalerConfig draft)
	{
		bool flag;
		switch (doc.Get("Spoofing", "Dxgi")?.Trim().ToLowerInvariant())
		{
		case "false":
			draft.SpoofDxgi = false;
			break;
		case "true":
		case "auto":
			flag = true;
			goto IL_005e;
		default:
			{
				flag = false;
				goto IL_005e;
			}
			IL_005e:
			if (flag)
			{
				draft.SpoofDxgi = true;
			}
			break;
		}
		string? text = doc.Get("Spoofing", "DxgiVRAM")?.Trim();
		int result;
		if (string.Equals(text, "auto", StringComparison.OrdinalIgnoreCase))
		{
			draft.DxgiVramGb = 0;
		}
		else if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out result) && result > 0)
		{
			draft.DxgiVramGb = result;
		}
		string? text2 = doc.Get("Spoofing", "SpoofedVendorId")?.Trim();
		if (!string.IsNullOrWhiteSpace(text2) && !string.Equals(text2, "auto", StringComparison.OrdinalIgnoreCase))
		{
			draft.SpoofedVendorId = text2;
		}
		string? text3 = doc.Get("Spoofing", "SpoofedDeviceId")?.Trim();
		if (!string.IsNullOrWhiteSpace(text3) && !string.Equals(text3, "auto", StringComparison.OrdinalIgnoreCase))
		{
			draft.SpoofedDeviceId = text3;
		}
		string? text4 = doc.Get("Spoofing", "SpoofedGPUName")?.Trim();
		if (!string.IsNullOrWhiteSpace(text4) && !string.Equals(text4, "auto", StringComparison.OrdinalIgnoreCase))
		{
			draft.SpoofedGpuName = text4;
		}
	}

	private static PresetFingerprint SnapshotConfig(OptiScalerConfig draft)
	{
		string text = (draft.FgType ?? "xefg").Trim().ToLowerInvariant();
		if (text == "fsrfg")
		{
			text = "optifg";
		}
		bool flag;
		switch (text)
		{
		case "xefg":
		case "dlssg":
		case "flipmeter":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		bool flag2 = flag;
		bool flag3 = flag2 && draft.XeFgDynamicMfg;
		return new PresetFingerprint(PickEffectiveSrMode(draft), text, flag2 ? NormalizeXeFgMultiplier(draft.XeFgMultiplier) : 2, flag3, flag3 ? NormalizeXeFgDynamicTargetFps(draft.XeFgDynamicTargetFps) : 0, (draft.VsyncMode ?? "on").Trim().ToLowerInvariant(), draft.FramerateLimit, draft.EnableOptiPatcher, draft.EnableFakenvapi, draft.SpoofDxgi, draft.DxgiVramGb, (draft.SpoofedVendorId ?? "auto").Trim().ToLowerInvariant(), string.IsNullOrWhiteSpace(draft.SpoofedGpuName), draft.StreamlineSpoofing, draft.Fsr4Watermark);
	}

	private static bool TryReadSwitch(string? raw, out bool rawText)
	{
		switch (raw?.Trim().ToLowerInvariant())
		{
		case "true":
		case "1":
			rawText = true;
			return true;
		case "false":
		case "0":
			rawText = false;
			return true;
		default:
			rawText = false;
			return false;
		}
	}
}
