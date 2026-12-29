namespace MaxTool.App.Native;

public static class ExperienceModePolicy
{
	public const string Full = "full";

	public const string Desktop = "desktop";

	public const string Auto = "auto";

	public static string Normalize(string? mode)
	{
		string text = (mode ?? string.Empty).Trim().ToLowerInvariant();
		if (!(text == "full"))
		{
			if (text == "desktop")
			{
				return "desktop";
			}
			return "auto";
		}
		return "full";
	}

	public static string Resolve(string? mode, bool isHandheld)
	{
		string text = Normalize(mode);
		if (!(text == "full"))
		{
			if (text == "desktop")
			{
				return "desktop";
			}
			if (!isHandheld)
			{
				return "desktop";
			}
			return "full";
		}
		return "full";
	}

	public static bool OwnsHardware(string? mode, bool isHandheld)
	{
		return Resolve(mode, isHandheld) == "full";
	}
}
