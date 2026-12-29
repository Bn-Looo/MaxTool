using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using MaxTool.Core.Config;

namespace MaxTool.Core.Diagnostics;

public static class OsdTraceLog
{
	private const int Capacity = 300;

	private static readonly object Gate = new object();

	private static readonly Queue<string> Lines = new Queue<string>(301);

	private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

	public static string FilePath => Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "overlay-trace.log");

	public static int Count
	{
		get
		{
			lock (Gate)
			{
				return Lines.Count;
			}
		}
	}

	public static void Write(string message)
	{
		if (string.IsNullOrWhiteSpace(message))
		{
			return;
		}
		try
		{
			lock (Gate)
			{
				Lines.Enqueue($"{DateTime.Now:HH:mm:ss.fff} {message}");
				while (Lines.Count > 300)
				{
					Lines.Dequeue();
				}
			}
		}
		catch
		{
		}
	}

	public static bool FlushToFile()
	{
		try
		{
			string[] array;
			lock (Gate)
			{
				array = Lines.ToArray();
			}
			if (array.Length == 0)
			{
				return false;
			}
			string filePath = FilePath;
			string? directoryName = Path.GetDirectoryName(filePath);
			if (!string.IsNullOrEmpty(directoryName))
			{
				Directory.CreateDirectory(directoryName);
			}
			File.WriteAllLines(filePath, array, Utf8NoBom);
			return true;
		}
		catch
		{
			return false;
		}
	}
}
