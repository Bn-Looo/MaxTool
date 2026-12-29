using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace MaxTool.Core.Discovery;

public static class SteamInstallProjection
{
	public sealed record InstalledApp(string Id, string Title, string Folder);

	private const int MaxRecordedRoots = 32;

	private const int MaxDepth = 12;

	public static IReadOnlyList<string> ReadLibraryRoots(TextReader reader)
	{
		Dictionary<string, string> roots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		HashSet<string> legacy = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		ReadPairs(reader, (IReadOnlyList<string> path, string key) => (path.Count == 1 && Same(path[0], "libraryfolders") && Numeric(key)) || (path.Count == 2 && Same(path[0], "libraryfolders") && Numeric(path[1]) && Same(key, "path")), delegate(IReadOnlyList<string> path, string key, string value)
		{
			string text = ((path.Count == 1) ? key : path[1]);
			if ((roots.Count < 32 || roots.ContainsKey(text)) && (!roots.TryAdd(text, value) || (path.Count == 1 && !legacy.Add(text))))
			{
				throw new FormatException("Duplicate Steam library location.");
			}
		});
		return roots.Values.ToArray();
	}

	public static InstalledApp? ReadInstalledApp(TextReader reader, string expectedId)
	{
		string[] allowed = new string[4] { "appid", "name", "installdir", "StateFlags" };
		Dictionary<string, string> items = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		ReadPairs(reader, (IReadOnlyList<string> path, string key) => path.Count == 1 && Same(path[0], "AppState") && allowed.Contains<string>(key, StringComparer.OrdinalIgnoreCase), delegate(IReadOnlyList<string> _, string key, string value5)
		{
			if (!items.TryAdd(key, value5))
			{
				throw new FormatException("Duplicate Steam installation field.");
			}
		});
		if (!SteamLibraryScanner.IsInstallImportAppId(expectedId) || !items.TryGetValue("appid", out string? value6) || !string.Equals(expectedId, value6, StringComparison.Ordinal) || !items.TryGetValue("StateFlags", out string? value7) || !string.Equals(value7, "4", StringComparison.Ordinal) || !items.TryGetValue("name", out string? value8) || string.IsNullOrWhiteSpace(value8) || value8.Length > 240 || value8.Any(char.IsControl) || !items.TryGetValue("installdir", out string? value9) || !SafeFolder(value9))
		{
			return null;
		}
		return new InstalledApp(value6, value8, value9);
	}

	private static bool SafeFolder(string name)
	{
		int length = name.Length;
		if (length >= 1 && length <= 180 && name != "." && name != ".." && name == name.TrimEnd('.', ' ') && !name.Any(char.IsControl))
		{
			return name.IndexOfAny(new char[9] { '/', '\\', ':', '<', '>', '"', '|', '?', '*' }) < 0;
		}
		return false;
	}

	private static bool Numeric(string value)
	{
		uint result;
		return uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result);
	}

	private static bool Same(string a, string b)
	{
		return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
	}

	private static void ReadPairs(TextReader reader, Func<IReadOnlyList<string>, string, bool> select, Action<IReadOnlyList<string>, string, string> receive)
	{
		TextReader reader2 = reader;
		Func<IReadOnlyList<string>, string, bool> select2 = select;
		Action<IReadOnlyList<string>, string, string> receive2 = receive;
		List<string> trail = new List<string>();
		Walk(subobject: false);
		void Skip()
		{
			while (true)
			{
				int num4 = reader2.Peek();
				if (num4 < 0)
				{
					break;
				}
				if (!char.IsWhiteSpace((char)num4))
				{
					switch (num4)
					{
					default:
						return;
					case 47:
						reader2.Read();
						if (reader2.Read() == 47)
						{
							while (true)
							{
								int num5 = reader2.Peek();
								bool flag2 = num5 >= 0;
								if (flag2)
								{
									flag2 = (num5 != 10 && num5 != 13) || 1 == 0;
								}
								if (!flag2)
								{
									break;
								}
								reader2.Read();
							}
							continue;
						}
						throw new FormatException("Bad Steam manifest comment.");
					case 65279:
						break;
					}
				}
				reader2.Read();
			}
		}
		void Walk(bool subobject)
		{
			if (trail.Count > 12)
			{
				throw new FormatException("Steam manifest is too deeply nested.");
			}
			while (true)
			{
				Skip();
				int num6 = reader2.Peek();
				if (num6 < 0)
				{
					if (subobject)
					{
						throw new FormatException("Unclosed Steam manifest block.");
					}
					return;
				}
				if (num6 == 125)
				{
					break;
				}
				string text = Word(capture: true, 512);
				Skip();
				if (reader2.Peek() == 123)
				{
					reader2.Read();
					trail.Add(text);
					Walk(subobject: true);
					trail.RemoveAt(trail.Count - 1);
				}
				else
				{
					bool num7 = select2(trail, text);
					string arg = Word(num7, 32768);
					if (num7)
					{
						receive2(trail, text, arg);
					}
				}
			}
			if (!subobject)
			{
				throw new FormatException("Unexpected Steam manifest closer.");
			}
			reader2.Read();
		}
		string Word(bool capture, int maxLength)
		{
			int num = reader2.Read();
			bool flag = num < 0;
			if (!flag)
			{
				flag = ((num == 123 || num == 125) ? true : false);
			}
			if (flag)
			{
				throw new FormatException("Missing Steam manifest value.");
			}
			StringBuilder? buffer = (capture ? new StringBuilder() : null);
			int length = 0;
			if (num == 34)
			{
				while (true)
				{
					int num2 = reader2.Read();
					if (num2 >= 0)
					{
						switch (num2)
						{
						case 92:
							num2 = reader2.Read();
							if (num2 >= 0)
							{
								switch (num2)
								{
								case 110:
									num2 = 10;
									break;
								case 114:
									num2 = 13;
									break;
								case 116:
									num2 = 9;
									break;
								}
								goto IL_00bb;
							}
							throw new FormatException("Unclosed Steam manifest escape.");
						default:
							goto IL_00bb;
						case 34:
							break;
						}
						break;
					}
					throw new FormatException("Unclosed Steam manifest string.");
					IL_00bb:
					Append(num2);
				}
			}
			else
			{
				Append(num);
				while (true)
				{
					int num3 = reader2.Peek();
					flag = num3 >= 0 && !char.IsWhiteSpace((char)num3);
					if (flag)
					{
						flag = (num3 != 34 && num3 != 123 && num3 != 125) || 1 == 0;
					}
					if (!flag)
					{
						break;
					}
					Append(reader2.Read());
				}
			}
			return buffer?.ToString() ?? "";
			void Append(int c)
			{
				if (++length > maxLength)
				{
					throw new FormatException("Steam manifest field too large.");
				}
				if (buffer != null)
				{
					buffer.Append((char)c);
				}
			}
		}
	}
}
