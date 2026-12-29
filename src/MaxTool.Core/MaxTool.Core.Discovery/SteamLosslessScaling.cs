using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using MaxTool.Core.Services;
using Microsoft.Win32;

namespace MaxTool.Core.Discovery;

public sealed class SteamLosslessScaling
{
	public const string AppId = "993090";

	private const string Uri = "steam://run/993090";

	private const string Name = "Lossless Scaling";

	private const string Exe = "LosslessScaling.exe";

	private readonly object _gate = new object();

	private (long until, LosslessScalingFallback.Availability value)? _cache;

	public LosslessScalingFallback.Availability Probe(bool fresh)
	{
		lock (_gate)
		{
			if (!fresh)
			{
				(long, LosslessScalingFallback.Availability)? cache = _cache;
				if (cache.HasValue)
				{
					(long, LosslessScalingFallback.Availability) valueOrDefault = cache.GetValueOrDefault();
					if (valueOrDefault.Item1 > Environment.TickCount64)
					{
						return valueOrDefault.Item2;
					}
				}
			}
			string? text = Discover();
			LosslessScalingFallback.Availability availability = ((text != null) ? new LosslessScalingFallback.Availability(Installed: true, ProcessState(text)) : new LosslessScalingFallback.Availability(Installed: false, "unknown"));
			_cache = (Environment.TickCount64 + 4000, availability);
			return availability;
		}
	}

	public void RequestOpen()
	{
		LosslessScalingFallback.Availability availability = Probe(fresh: true);
		if ((object)availability == null || !availability.Installed || !(availability.ProcessState == "closed"))
		{
			throw new InvalidOperationException();
		}
		using (System.Diagnostics.Process.Start(new ProcessStartInfo("steam://run/993090")
		{
			UseShellExecute = true
		}))
		{
		}
	}

	private static string? Discover()
	{
		try
		{
			using RegistryKey? registryKey = Registry.CurrentUser.OpenSubKey("Software\\Valve\\Steam");
			string? text = registryKey?.GetValue("SteamPath") as string;
			if (string.IsNullOrWhiteSpace(text))
			{
				using RegistryKey? registryKey2 = Registry.LocalMachine.OpenSubKey("SOFTWARE\\WOW6432Node\\Valve\\Steam");
				text = registryKey2?.GetValue("InstallPath") as string;
			}
			if (string.IsNullOrWhiteSpace(text))
			{
				return null;
			}
			using RegistryKey? registryKey3 = Registry.ClassesRoot.OpenSubKey("steam\\shell\\open\\command");
			return ResolveInstall(text, registryKey3?.GetValue(null) as string);
		}
		catch
		{
			return null;
		}
	}

	public static string? ResolveInstall(string steamRoot, string? handler)
	{
		try
		{
			string? text = OrdinaryPath(steamRoot, directory: true);
			if (text == null || string.IsNullOrWhiteSpace(handler))
			{
				return null;
			}
			string? text2 = OrdinaryPath(Path.Combine(text, "steam.exe"), directory: false);
			if (text2 == null || !Same(text2, HandlerPath(handler)) || !PortableExecutable(text2))
			{
				return null;
			}
			HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { text };
			VdfNode? vdfNode = ReadVdf(Path.Combine(text, "steamapps", "libraryfolders.vdf"))?.Get("libraryfolders");
			if (vdfNode != null)
			{
				foreach (KeyValuePair<string, VdfNode> item in vdfNode.Children.Take(32))
				{
					if (int.TryParse(item.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var _))
					{
						string? text3 = OrdinaryPath(item.Value.GetString("path") ?? item.Value.Value, directory: true);
						if (text3 != null)
						{
							hashSet.Add(text3);
						}
					}
				}
			}
			List<string> list = new List<string>();
			foreach (string item2 in hashSet)
			{
				string path = Path.Combine(item2, "steamapps");
				VdfNode? vdfNode2 = ReadVdf(Path.Combine(path, "appmanifest_993090.acf"))?.Get("AppState");
				if (vdfNode2 != null && !(vdfNode2.GetString("appid") != "993090") && Same(vdfNode2.GetString("name"), "Lossless Scaling") && Same(vdfNode2.GetString("installdir"), "Lossless Scaling") && !(vdfNode2.GetString("StateFlags") != "4") && !Incomplete(vdfNode2))
				{
					string? text4 = OrdinaryPath(Path.Combine(path, "common", "Lossless Scaling", "LosslessScaling.exe"), directory: false);
					if (text4 != null && PortableExecutable(text4))
					{
						list.Add(text4);
					}
				}
			}
			return (list.Count == 1) ? list[0] : null;
		}
		catch
		{
			return null;
		}
	}

	private static bool Incomplete(VdfNode m)
	{
		(string, string)[] array = new(string, string)[2]
		{
			("BytesToDownload", "BytesDownloaded"),
			("BytesToStage", "BytesStaged")
		};
		for (int i = 0; i < array.Length; i++)
		{
			(string, string) tuple = array[i];
			string? @string = m.GetString(tuple.Item1);
			if (@string != null)
			{
				if (!ulong.TryParse(@string, NumberStyles.None, CultureInfo.InvariantCulture, out var result))
				{
					return true;
				}
				if (result != 0L && (!ulong.TryParse(m.GetString(tuple.Item2), NumberStyles.None, CultureInfo.InvariantCulture, out var result2) || result2 < result))
				{
					return true;
				}
			}
		}
		return false;
	}

	private static string? HandlerPath(string raw)
	{
		string text = raw.Trim();
		if (text.Length == 0)
		{
			return null;
		}
		string value;
		string text3;
		if (text[0] == '"')
		{
			int num = text.IndexOf('"', 1);
			if (num < 0)
			{
				return null;
			}
			value = text.Substring(1, num - 1);
			string text2 = text;
			int num2 = num + 1;
			text3 = text2.Substring(num2, text2.Length - num2).Trim();
		}
		else
		{
			int num3 = text.IndexOf(' ');
			if (num3 <= 0)
			{
				return null;
			}
			value = text.Substring(0, num3);
			string text4 = text;
			int num4 = num3 + 1;
			text3 = text4.Substring(num4, text4.Length - num4).Trim();
		}
		bool flag;
		switch (text3)
		{
		case "%1":
		case "\"%1\"":
		case "-- %1":
		case "-- \"%1\"":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (!flag)
		{
			return null;
		}
		return OrdinaryPath(value, directory: false);
	}

	private static bool Same(string? a, string? b)
	{
		return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
	}

	private static string? OrdinaryPath(string? value, bool directory)
	{
		if (string.IsNullOrWhiteSpace(value) || !Path.IsPathFullyQualified(value))
		{
			return null;
		}
		string fullPath = Path.GetFullPath(value);
		if (fullPath.Length < 3 || fullPath[1] != ':' || fullPath.AsSpan(2).Contains(':'))
		{
			return null;
		}
		if (directory ? (!Directory.Exists(fullPath)) : (!File.Exists(fullPath)))
		{
			return null;
		}
		string? text = fullPath;
		while (!string.IsNullOrEmpty(text))
		{
			if ((File.GetAttributes(text) & FileAttributes.ReparsePoint) != 0)
			{
				return null;
			}
			text = Path.GetDirectoryName(text);
		}
		return fullPath;
	}

	private static VdfNode? ReadVdf(string path)
	{
		try
		{
			if (OrdinaryPath(path, directory: false) == null)
			{
				return null;
			}
			using FileStream fileStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			long length = fileStream.Length;
			if (length > 524288 || length == 0L)
			{
				return null;
			}
			using StreamReader streamReader = new StreamReader(fileStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, 1024);
			char[] array = new char[524289];
			int num = streamReader.ReadBlock(array, 0, array.Length);
			if (num == 0 || num > 524288)
			{
				return null;
			}
			string text = new string(array, 0, num);
			int num2 = 0;
			bool flag = false;
			for (int i = 0; i < text.Length; i++)
			{
				char c = text[i];
				if (flag && c == '\\')
				{
					i++;
				}
				else if (c == '"')
				{
					flag = !flag;
				}
				else
				{
					if (flag)
					{
						continue;
					}
					if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
					{
						for (; i < text.Length && text[i] != '\n'; i++)
						{
						}
						continue;
					}
					if (c == '{' && ++num2 > 16)
					{
						return null;
					}
					if (c == '}' && --num2 < 0)
					{
						return null;
					}
				}
			}
			return (!flag && num2 == 0) ? VdfParser.Parse(text) : null;
		}
		catch
		{
			return null;
		}
	}

	private static bool PortableExecutable(string path)
	{
		try
		{
			using FileStream fileStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			using BinaryReader binaryReader = new BinaryReader(fileStream);
			if (fileStream.Length < 128 || binaryReader.ReadUInt16() != 23117)
			{
				return false;
			}
			fileStream.Position = 60L;
			int num = binaryReader.ReadInt32();
			if (num < 64 || num > fileStream.Length - 4)
			{
				return false;
			}
			fileStream.Position = num;
			return binaryReader.ReadUInt32() == 17744;
		}
		catch
		{
			return false;
		}
	}

	private static string ProcessState(string verifiedPath)
	{
		try
		{
			bool flag = false;
			System.Diagnostics.Process[] processesByName = System.Diagnostics.Process.GetProcessesByName("LosslessScaling");
			foreach (System.Diagnostics.Process process in processesByName)
			{
				using (process)
				{
					try
					{
						string? text = process.MainModule?.FileName;
						if (text == null)
						{
							flag = true;
						}
						else if (Same(Path.GetFullPath(text), verifiedPath))
						{
							return "open";
						}
					}
					catch
					{
						flag = true;
					}
				}
			}
			return flag ? "unknown" : "closed";
		}
		catch
		{
			return "unknown";
		}
	}
}
