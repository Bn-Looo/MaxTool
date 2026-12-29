using System;
using System.IO;
using System.Linq;
using System.Text;
using MaxTool.Core.Config;

namespace MaxTool.Core.Diagnostics;

public static class OsdEventLog
{
	private const int MaxLines = 2000;

	private const int KeepLines = 1000;

	private static readonly object Gate = new object();

	private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

	private static int _writeCount;

	public static string FilePath => Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "osd-events.log");

	public static void Write(string message)
	{
		if (string.IsNullOrWhiteSpace(message))
		{
			return;
		}
		try
		{
			string text = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}";
			lock (Gate)
			{
				string filePath = FilePath;
				File.AppendAllText(filePath, text + Environment.NewLine, Utf8NoBom);
				if (++_writeCount % 50 == 0 && File.Exists(filePath) && new FileInfo(filePath).Length > 262144)
				{
					TrimIfNeeded(filePath);
				}
			}
		}
		catch
		{
		}
	}

	private static void TrimIfNeeded(string path)
	{
		try
		{
			if (File.Exists(path))
			{
				string[] array = File.ReadAllLines(path);
				if (array.Length > 2000)
				{
					File.WriteAllLines(path, array.Skip(array.Length - 1000), Utf8NoBom);
				}
			}
		}
		catch
		{
		}
	}
}
