using System.IO;
using MaxTool.Core.Config;

namespace MaxTool.Core.Services;

public static class UpdateCachePaths
{
	public static string ResolveUpdateCacheDirectory(string? customCacheDir = null)
	{
		string obj = (string.IsNullOrWhiteSpace(customCacheDir) ? Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "updates") : customCacheDir);
		Directory.CreateDirectory(obj);
		return obj;
	}
}
