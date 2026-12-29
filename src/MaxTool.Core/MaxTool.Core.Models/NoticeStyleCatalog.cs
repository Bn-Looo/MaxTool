namespace MaxTool.Core.Models;

public static class NoticeStyleCatalog
{
	public const string Capsule = "capsule";

	public const string Glass = "glass";

	public const string Simple = "simple";

	public const string Outline = "outline";

	public const string Contrast = "contrast";

	public static bool IsKnown(string? id)
	{
		switch (id)
		{
		case "capsule":
		case "glass":
		case "simple":
		case "outline":
		case "contrast":
			return true;
		default:
			return false;
		}
	}

	public static string Normalize(string? raw)
	{
		string? text = raw?.Trim().ToLowerInvariant();
		if (text == null || !IsKnown(text))
		{
			return "capsule";
		}
		return text;
	}
}
