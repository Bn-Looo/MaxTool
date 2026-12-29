using System;
using System.IO;

namespace MaxTool.Core.Services;

public static class GamePerformanceConsent
{
	private static string ConsentPath(string settingsFile)
	{
		return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsFile)) ?? throw new IOException("Missing parent directory."), "game-performance-recording.opt-in");
	}

	public static bool Read(string settingsFile)
	{
		try
		{
			string text = ConsentPath(settingsFile);
			return File.Exists(text) && new FileInfo(text).Length == 2 && File.ReadAllText(text) == "1\n";
		}
		catch
		{
			return false;
		}
	}

	public static void Write(string settingsFile, bool enabled)
	{
		string text = ConsentPath(settingsFile);
		if (!enabled)
		{
			if (File.Exists(text))
			{
				File.Delete(text);
			}
			if (File.Exists(text))
			{
				throw new IOException("Recording consent could not be removed.");
			}
			return;
		}
		string text2 = text + "." + Guid.NewGuid().ToString("N") + ".tmp";
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(text) ?? throw new IOException("Missing parent directory."));
			File.WriteAllText(text2, "1\n");
			File.Move(text2, text, overwrite: true);
			if (!Read(settingsFile))
			{
				throw new IOException("Recording consent could not be read back.");
			}
		}
		finally
		{
			try
			{
				File.Delete(text2);
			}
			catch
			{
			}
		}
	}
}
