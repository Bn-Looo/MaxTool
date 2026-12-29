using System;
using System.IO;

namespace MaxTool.Core.Config;

public static class MaxToolPaths
{
	private const string CurrentOverrideName = "MAXTOOL_DATA_ROOT";

	public static string ResolveAppDataRoot(string? customRoot = null)
	{
		string? text = (string.IsNullOrWhiteSpace(customRoot) ? null : customRoot);
		if (text == null)
		{
			string? appDataOverride = GetAppDataOverride();
			if (!string.IsNullOrWhiteSpace(appDataOverride))
			{
				text = appDataOverride;
			}
		}
		if (text != null)
		{
			Directory.CreateDirectory(text);
			return text;
		}
		string folderPath = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
		string text2 = Path.Combine((string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath)) ? AppContext.BaseDirectory : folderPath, "MaxTool");
		try
		{
			Directory.CreateDirectory(text2);
			return text2;
		}
		catch (Exception ex) when (((ex is UnauthorizedAccessException || ex is IOException) ? 1 : 0) != 0)
		{
			string text3 = Path.Combine(AppContext.BaseDirectory, "data");
			Directory.CreateDirectory(text3);
			return text3;
		}
	}

	public static string? GetAppDataOverride()
	{
		return GetAppDataOverride(Environment.GetEnvironmentVariable);
	}

	internal static string? GetAppDataOverride(Func<string, string?> read)
	{
		string? text = read("MAXTOOL_DATA_ROOT");
		if (!string.IsNullOrWhiteSpace(text))
		{
			return text;
		}
		return null;
	}

	public static string ResolveLogsDirectory(string? customAppDataRoot = null)
	{
		return EnsureSubdirectory("logs", customAppDataRoot);
	}

	public static string ResolveComponentsDirectory(string? customAppDataRoot = null)
	{
		return EnsureSubdirectory("components", customAppDataRoot);
	}

	public static string ResolveUpdateLogPath(string? customAppDataRoot = null)
	{
		return Path.Combine(ResolveLogsDirectory(customAppDataRoot), "last-update.log");
	}

	public static string ResolveLegacyUpdateLogPath(string? customAppDataRoot = null)
	{
		return Path.Combine(ResolveAppDataRoot(customAppDataRoot), "last-update.log");
	}

	private static string EnsureSubdirectory(string name, string? customAppDataRoot)
	{
		string text = Path.Combine(ResolveAppDataRoot(customAppDataRoot), name);
		Directory.CreateDirectory(text);
		return text;
	}
}
