using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MaxTool.Core.Config;

public sealed class IniDocument
{
	private readonly List<string> _rows;

	public IniDocument(IEnumerable<string>? lines = null)
	{
		_rows = ((lines == null) ? new List<string>() : new List<string>(lines));
	}

	public static IniDocument Load(string path)
	{
		if (!File.Exists(path))
		{
			return new IniDocument();
		}
		return Parse(File.ReadAllText(path, Encoding.UTF8));
	}

	public static IniDocument Parse(string content)
	{
		return new IniDocument(content.Replace("\r\n", "\n").Split('\n'));
	}

	public string? Get(string section, string key)
	{
		string? left = null;
		foreach (string row in _rows)
		{
			string text = row.Trim();
			if (text.Length != 0 && !IsComment(text))
			{
				string name2;
				string value;
				if (TryHeader(text, out string name))
				{
					left = name;
				}
				else if (Same(left, section) && TryKeyValue(text, out name2, out value) && Same(name2, key))
				{
					return TrimComment(value).Trim();
				}
			}
		}
		return null;
	}

	public void Set(string section, string key, string value)
	{
		string text = key + "=" + value;
		string? left = null;
		int num = -1;
		int num2 = -1;
		int num3 = -1;
		int num4 = -1;
		for (int i = 0; i < _rows.Count; i++)
		{
			string text2 = _rows[i].Trim();
			if (TryHeader(text2, out string name))
			{
				if (num >= 0 && num2 < 0)
				{
					num2 = i;
				}
				left = name;
				if (Same(name, section))
				{
					num = i;
				}
			}
			else
			{
				if (!Same(left, section) || text2.Length == 0)
				{
					continue;
				}
				string value2;
				string name3;
				if (IsComment(text2))
				{
					value2 = text2;
					string text3 = value2.Substring(1, value2.Length - 1).TrimStart();
					if (num3 < 0 && TryKeyValue(text3, out string name2, out value2) && Same(name2, key))
					{
						num3 = i;
					}
				}
				else if (num4 < 0 && TryKeyValue(text2, out name3, out value2) && Same(name3, key))
				{
					num4 = i;
				}
			}
		}
		if (num4 >= 0)
		{
			_rows[num4] = text;
			return;
		}
		if (num3 >= 0)
		{
			_rows[num3] = text;
			return;
		}
		if (num >= 0)
		{
			int num5 = ((num2 >= 0) ? num2 : _rows.Count);
			while (num5 > num + 1 && string.IsNullOrWhiteSpace(_rows[num5 - 1]))
			{
				num5--;
			}
			_rows.Insert(num5, text);
			return;
		}
		if (_rows.Count > 0)
		{
			List<string> rows = _rows;
			if (!string.IsNullOrWhiteSpace(rows[rows.Count - 1]))
			{
				_rows.Add(string.Empty);
			}
		}
		_rows.Add("[" + section + "]");
		_rows.Add(text);
	}

	public string ToIniString()
	{
		return string.Join("\r\n", _rows) + "\r\n";
	}

	public void Save(string path)
	{
		string? directoryName = Path.GetDirectoryName(path);
		if (!string.IsNullOrWhiteSpace(directoryName))
		{
			Directory.CreateDirectory(directoryName);
		}
		File.WriteAllText(path, ToIniString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
	}

	private static bool Same(string? left, string right)
	{
		return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
	}

	private static bool IsComment(string text)
	{
		char c = text[0];
		if (c != ';')
		{
			return c == '#';
		}
		return true;
	}

	private static bool TryHeader(string text, out string name)
	{
		name = string.Empty;
		if (text.Length >= 2 && text[0] == '[' && text[text.Length - 1] == ']')
		{
			name = text.Substring(1, text.Length - 1 - 1).Trim();
			return true;
		}
		return false;
	}

	private static bool TryKeyValue(string text, out string name, out string value)
	{
		name = string.Empty;
		value = string.Empty;
		int num = text.IndexOf('=');
		if (num <= 0)
		{
			return false;
		}
		name = text.Substring(0, num).Trim();
		int num2 = num + 1;
		value = text.Substring(num2, text.Length - num2);
		return true;
	}

	private static string TrimComment(string value)
	{
		for (int i = 0; i < value.Length; i++)
		{
			if (value[i] == ';' && (i == 0 || char.IsWhiteSpace(value[i - 1])))
			{
				return value.Substring(0, i);
			}
		}
		return value;
	}
}
