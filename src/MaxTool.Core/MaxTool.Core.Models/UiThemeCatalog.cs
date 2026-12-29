using System;
using System.Collections.Generic;

namespace MaxTool.Core.Models;

public static class UiThemeCatalog
{
	public const string Aurora = "aurora";

	public const string Frost = "frost";

	public const string LiquidDark = "liquid-dark";

	public const string LiquidLight = "liquid-light";

	public const string CyberCyan = "cyber-cyan";

	public const string CrimsonForge = "crimson-forge";

	public const string NebulaViolet = "nebula-violet";

	public const string EmeraldTactical = "emerald-tactical";

	public const string SakuraGold = "sakura-gold";

	public const string OatHoney = "oat-honey";

	public const string CrimsonShadow = "crimson-shadow";

	public const string CocoaLight = "cocoa-light";

	private static string? Canonical(string? name)
	{
		switch (name)
		{
		case "aurora":
		case "liquid":
		case "liquid-dark":
		case "cyber-cyan":
		case "glass-dark":
		case "glass":
			return "aurora";
		case "sakura-gold":
		case "cocoa-light":
			return "oat-honey";
		case "glass-light":
		case "liquid-light":
			return "liquid-light";
		case "frost":
		case "crimson-forge":
		case "nebula-violet":
		case "crimson-shadow":
		case "emerald-tactical":
		case "oat-honey":
			return name;
		default:
			return null;
		}
	}

	public static string Normalize(string? raw)
	{
		if (string.IsNullOrWhiteSpace(raw))
		{
			return "aurora";
		}
		return Canonical(raw.Trim().ToLowerInvariant()) ?? "aurora";
	}

	public static bool IsLight(string? raw)
	{
		switch (Normalize(raw))
		{
		case "frost":
		case "liquid-light":
		case "sakura-gold":
		case "oat-honey":
		case "cocoa-light":
			return true;
		default:
			return false;
		}
	}

	public static bool IsGlass(string? raw)
	{
		return true;
	}

	public static WindowBackdropMode? ParseBackdropOverride(string? raw)
	{
		if (string.IsNullOrWhiteSpace(raw))
		{
			return null;
		}
		switch (raw.Trim().ToLowerInvariant())
		{
		case "none":
		case "solid":
		case "off":
			return WindowBackdropMode.None;
		case "acrylic-dark":
		case "liquid-dark":
		case "glass-dark":
		case "acrylic":
			return WindowBackdropMode.AcrylicDark;
		case "liquid-light":
		case "glass-light":
		case "acrylic-light":
			return WindowBackdropMode.AcrylicLight;
		case "mica":
		case "mica-dark":
			return WindowBackdropMode.MicaDark;
		case "mica-light":
			return WindowBackdropMode.MicaLight;
		default:
			return null;
		}
	}

	public static WindowBackdropMode ResolveBackdropMode(string? uiTheme)
	{
		if (!IsLight(uiTheme))
		{
			return WindowBackdropMode.AcrylicDark;
		}
		return WindowBackdropMode.AcrylicLight;
	}

	[Obsolete("MaxTool no longer uses external theme dictionaries. Use ResolveBackdropMode(uiTheme).")]
	public static WindowBackdropMode ResolveBackdropMode(string? uiTheme, IDictionary<string, string>? pluginThemeVars)
	{
		return ResolveBackdropMode(uiTheme);
	}
}
