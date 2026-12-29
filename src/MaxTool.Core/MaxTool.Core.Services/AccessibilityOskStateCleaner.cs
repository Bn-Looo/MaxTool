using System;
using System.Collections.Generic;

namespace MaxTool.Core.Services;

public static class AccessibilityOskStateCleaner
{
	private const string LegacyOskId = "osk";

	public static string RemoveOskFromConfiguration(string? rawConfig, out bool changed)
	{
		changed = false;
		if (string.IsNullOrEmpty(rawConfig))
		{
			return string.Empty;
		}
		string[] array = rawConfig.Split(',');
		List<string> list = new List<string>(array.Length);
		bool flag = false;
		string[] array2 = array;
		for (int i = 0; i < array2.Length; i++)
		{
			string text = array2[i].Trim();
			if (text.Length != 0)
			{
				if (string.Equals(text, "osk", StringComparison.OrdinalIgnoreCase))
				{
					flag = true;
				}
				else
				{
					list.Add(text);
				}
			}
		}
		if (!flag)
		{
			return rawConfig;
		}
		changed = true;
		return string.Join(',', list);
	}
}
