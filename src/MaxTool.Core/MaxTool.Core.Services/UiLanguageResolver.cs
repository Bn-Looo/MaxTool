using System;
using System.Globalization;

namespace MaxTool.Core.Services;

public static class UiLanguageResolver
{
	public const string EnUs = "en-US";

	public const string ZhCn = "zh-CN";

	public const string Auto = "auto";

	public static string NormalizeUiLanguage(string? raw)
	{
		string text = (raw ?? string.Empty).Trim().ToLowerInvariant().Replace('_', '-');
		if (text.Length == 0)
		{
			return "auto";
		}
		if (!(text == "english"))
		{
			if (text == "chinese")
			{
				return "zh-CN";
			}
			string text2 = text.Split('-', 2)[0];
			if (!(text2 == "en"))
			{
				if (text2 == "zh")
				{
					return "zh-CN";
				}
				return "auto";
			}
			return "en-US";
		}
		return "en-US";
	}

	public static string ResolveEffectiveLanguage(string? configuredPref, string? osCultureName = null)
	{
		string text = NormalizeUiLanguage(configuredPref);
		if (text != "auto")
		{
			return text;
		}
		if (!(osCultureName ?? CultureInfo.CurrentUICulture.Name).Trim().StartsWith("zh", StringComparison.OrdinalIgnoreCase))
		{
			return "en-US";
		}
		return "zh-CN";
	}
}
