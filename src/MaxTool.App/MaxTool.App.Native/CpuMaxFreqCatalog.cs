using System;
using System.Globalization;
using System.Text;
using Microsoft.Win32;

namespace MaxTool.App.Native;

internal static class CpuMaxFreqCatalog
{
	private static readonly (string Key, int Mhz)[] Entries = new(string, int)[36]
	{
		("AIMAX395", 5100),
		("AIMAX390", 5100),
		("AIMAX385", 5100),
		("AI9HX375", 5100),
		("AI9HX370", 5100),
		("AI9365", 5000),
		("8845HS", 5100),
		("8840U", 5100),
		("7840HS", 5100),
		("7840U", 5100),
		("7640U", 4900),
		("8640U", 4900),
		("7945HX3D", 5400),
		("7945HX", 5400),
		("7940HX", 5300),
		("7745HX", 5100),
		("7845HX", 5300),
		("7940HS", 5200),
		("7940U", 5200),
		("Z1EXTREME", 5100),
		("Z1", 4900),
		("6800U", 4700),
		("6800H", 4700),
		("5900HX", 4600),
		("5800H", 4400),
		("14900HX", 5800),
		("14700HX", 5800),
		("13980HX", 5600),
		("13900HX", 5600),
		("14650HX", 5200),
		("13700HX", 5000),
		("ULTRA9285H", 5400),
		("ULTRA9185H", 5100),
		("ULTRA7155H", 4800),
		("12700H", 4700),
		("12500H", 4500)
	};

	public static string ReadCpuName()
	{
		try
		{
			using RegistryKey? registryKey = Registry.LocalMachine.OpenSubKey("HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0");
			return (registryKey?.GetValue("ProcessorNameString") as string)?.Trim() ?? string.Empty;
		}
		catch
		{
			return string.Empty;
		}
	}

	public static (int Mhz, string Key) Lookup(string? cpuName)
	{
		if (string.IsNullOrWhiteSpace(cpuName))
		{
			return (Mhz: 0, Key: string.Empty);
		}
		string text = Normalize(cpuName);
		string text2 = string.Empty;
		int item = 0;
		(string, int)[] entries = Entries;
		for (int i = 0; i < entries.Length; i++)
		{
			(string, int) tuple = entries[i];
			string text3 = Normalize(tuple.Item1);
			if (text3.Length != 0 && text.Contains(text3, StringComparison.Ordinal) && text3.Length > text2.Length)
			{
				text2 = text3;
				item = tuple.Item2;
			}
		}
		return (Mhz: item, Key: text2);
	}

	private static string Normalize(string text)
	{
		StringBuilder stringBuilder = new StringBuilder(text.Length);
		string text2 = text.ToUpper(CultureInfo.InvariantCulture);
		foreach (char c in text2)
		{
			if (char.IsLetterOrDigit(c))
			{
				stringBuilder.Append(c);
			}
		}
		return stringBuilder.ToString();
	}
}
