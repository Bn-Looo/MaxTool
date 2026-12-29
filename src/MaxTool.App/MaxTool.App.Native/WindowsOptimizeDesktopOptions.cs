using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace MaxTool.App.Native;

internal static class WindowsOptimizeDesktopOptions
{
	private struct MouseFields
	{
		public int First;

		public int Second;

		public int Mode;
	}

	private struct AppBarData
	{
		internal uint Size;

		internal nint Window;

		internal uint Callback;

		internal uint Edge;

		internal int Left;

		internal int Top;

		internal int Right;

		internal int Bottom;

		internal nint Param;
	}

	private const uint FirstDay = 4108u;

	private const uint Measurement = 13u;

	private const uint ShortDate = 31u;

	private const uint Decimal = 14u;

	private const uint List = 12u;

	private const uint Monetary = 22u;

	private const uint Thousands = 15u;

	private const uint MonetaryThousands = 23u;

	private const uint PersistAndBroadcast = 3u;

	private const uint Hidden = 1u;

	private const uint TaskbarKnown = 3u;

	private const uint GetTaskbarState = 4u;

	private const uint SetTaskbarState = 10u;

	private const uint DefaultUserLocale = 1024u;

	private static readonly WindowsOptimizeCatalog.Choice[] Separators = new WindowsOptimizeCatalog.Choice[4]
	{
		new WindowsOptimizeCatalog.Choice(".", "句点（.）"),
		new WindowsOptimizeCatalog.Choice(",", "逗号（,）"),
		new WindowsOptimizeCatalog.Choice(" ", "空格"),
		new WindowsOptimizeCatalog.Choice("'", "撇号（'）")
	};

	internal static IEnumerable<WindowsOptimizeCatalog.Setting> CreateRows()
	{
		yield return new WindowsOptimizeCatalog.Setting("mouse.acceleration", "指针随移动速度加速", WindowsOptimizeCatalog.Argument.MouseAccel, 3u, 4u, new WindowsOptimizeCatalog.Choice[3]
		{
			new WindowsOptimizeCatalog.Choice("0", "不加速"),
			new WindowsOptimizeCatalog.Choice("1", "常规加速"),
			new WindowsOptimizeCatalog.Choice("2", "两级加速")
		});
		yield return new WindowsOptimizeCatalog.Setting("taskbar.auto-hide", "自动隐藏 Windows 任务栏", WindowsOptimizeCatalog.Argument.Taskbar, 4u, 10u, WindowsOptimizeCatalog.Toggle);
		yield return new WindowsOptimizeCatalog.Setting("locale.week-start", "日历一周从哪天开始", WindowsOptimizeCatalog.Argument.Locale, 4108u, 4108u, new string[7] { "周一", "周二", "周三", "周四", "周五", "周六", "周日" }.Select((string x, int i) => new WindowsOptimizeCatalog.Choice(WindowsOptimizeCatalog.Number((uint)i), x)).ToArray());
		yield return new WindowsOptimizeCatalog.Setting("locale.measurement", "地区度量单位", WindowsOptimizeCatalog.Argument.Locale, 13u, 13u, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("0", "公制"),
			new WindowsOptimizeCatalog.Choice("1", "美制")
		});
		yield return new WindowsOptimizeCatalog.Setting("locale.short-date", "短日期显示格式", WindowsOptimizeCatalog.Argument.Locale, 31u, 31u, new WindowsOptimizeCatalog.Choice[9]
		{
			new WindowsOptimizeCatalog.Choice("yyyy-MM-dd", "年-月-日"),
			new WindowsOptimizeCatalog.Choice("yyyy/M/d", "年/月/日"),
			new WindowsOptimizeCatalog.Choice("yyyy.MM.dd", "年.月.日"),
			new WindowsOptimizeCatalog.Choice("M/d/yyyy", "月/日/年"),
			new WindowsOptimizeCatalog.Choice("MM/dd/yyyy", "月/日/年（两位月和日）"),
			new WindowsOptimizeCatalog.Choice("d/M/yyyy", "日/月/年"),
			new WindowsOptimizeCatalog.Choice("dd/MM/yyyy", "日/月/年（两位日和月）"),
			new WindowsOptimizeCatalog.Choice("dd.MM.yyyy", "日.月.年"),
			new WindowsOptimizeCatalog.Choice("yyyy年M月d日", "年 月 日（中文）")
		});
		yield return new WindowsOptimizeCatalog.Setting("locale.decimal-separator", "普通数字的小数分隔符", WindowsOptimizeCatalog.Argument.Locale, 14u, 14u, Separators);
		yield return new WindowsOptimizeCatalog.Setting("locale.list-separator", "文本列表的分隔符", WindowsOptimizeCatalog.Argument.Locale, 12u, 12u, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice(",", "逗号（,）"),
			new WindowsOptimizeCatalog.Choice(";", "分号（;）")
		});
		yield return new WindowsOptimizeCatalog.Setting("locale.currency-separator", "金额的小数分隔符", WindowsOptimizeCatalog.Argument.Locale, 22u, 22u, Separators);
	}

	internal static bool TryMouse(string raw, out int first, out int second, out int accel)
	{
		first = (second = (accel = 0));
		int length = raw.Length;
		if (length < 5 || length > 14)
		{
			return false;
		}
		string[] array = raw.Split(':');
		if (array.Length == 3 && int.TryParse(array[0], out first) && int.TryParse(array[1], out second) && int.TryParse(array[2], out accel))
		{
			length = first;
			if (length >= 0 && length <= 32767)
			{
				length = second;
				if (length >= 0 && length <= 32767)
				{
					length = accel;
					if (length >= 0 && length <= 2)
					{
						return raw == MouseValue(first, second, accel);
					}
				}
			}
		}
		return false;
	}

	private static string MouseValue(int first, int second, int accel)
	{
		return WindowsOptimizeCatalog.Number((uint)first) + ":" + WindowsOptimizeCatalog.Number((uint)second) + ":" + WindowsOptimizeCatalog.Number((uint)accel);
	}

	internal static bool TryLocale(string raw, out string loc, out string value)
	{
		loc = (value = "");
		if (raw.Length > 150)
		{
			return false;
		}
		int num = raw.IndexOf('|');
		if (num <= 0 || num > 84 || num >= raw.Length - 1)
		{
			return false;
		}
		loc = raw.Substring(0, num);
		int num2 = num + 1;
		value = raw.Substring(num2, raw.Length - num2);
		if (loc.All(delegate(char c)
		{
			bool flag = char.IsAsciiLetterOrDigit(c);
			if (!flag)
			{
				flag = ((c == '-' || c == '_') ? true : false);
			}
			return flag;
		}) && value.Length <= 64)
		{
			return !value.Any((char c) => char.IsControl(c) || char.IsSurrogate(c) || c == '|');
		}
		return false;
	}

	internal static bool LocaleOriginal(uint key, string value)
	{
		switch (key)
		{
		case 31u:
		{
			int length2 = value.Length;
			if (length2 > 0 && length2 <= 64)
			{
				return value.All((char c) => char.IsLetterOrDigit(c) || " .-/,'年日月\u3000".Contains(c));
			}
			return false;
		}
		case 12u:
		case 14u:
		case 22u:
		{
			int length = value.Length;
			if (length > 0 && length <= 3)
			{
				return value.All((char c) => !char.IsLetterOrDigit(c) && !char.IsControl(c) && c != '|' && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.Format);
			}
			return false;
		}
		default:
			return false;
		}
	}

	internal static PreferenceReading ReadMouse(WindowsOptimizeCatalog.Setting row)
	{
		MouseFields current = GetMouse(row);
		string raw = MouseValue(current.First, current.Second, current.Mode);
		WindowsOptimizeCatalog.Choice[] options = row.Choices.Select((WindowsOptimizeCatalog.Choice x) => new WindowsOptimizeCatalog.Choice(MouseValue(current.First, current.Second, int.Parse(x.Value)), x.Label)).ToArray();
		return new PreferenceReading(raw, options);
	}

	internal static bool RequestMouse(WindowsOptimizeCatalog.Setting row, string expected, string target)
	{
		MouseFields fields = GetMouse(row);
		if (expected != MouseValue(fields.First, fields.Second, fields.Mode) || !row.SameScope(expected, target) || !TryMouse(target, out var _, out var _, out var accel))
		{
			return false;
		}
		fields.Mode = accel;
		return MouseSpi(row.Set, 0u, ref fields, 3u);
	}

	internal static PreferenceReading ReadLocale(WindowsOptimizeCatalog.Setting row)
	{
		string current = LocaleName();
		string text = LocaleValue(row.Get);
		string? alternate = ConflictValue(row.Get);
		if (current != LocaleName())
		{
			throw new InvalidOperationException();
		}
		WindowsOptimizeCatalog.Choice[] options = (from x in row.Choices
			where x.Value != alternate
			select new WindowsOptimizeCatalog.Choice(current + "|" + x.Value, x.Label)).ToArray();
		return new PreferenceReading(current + "|" + text, options, null, current);
	}

	internal static bool RequestLocale(WindowsOptimizeCatalog.Setting row, string expected, string target)
	{
		if (!TryLocale(expected, out string loc, out string value) || !TryLocale(target, out string loc2, out string value2) || loc2 != loc || LocaleName() != loc || LocaleValue(row.Get) != value || ConflictValue(row.Get) == value2 || LocaleName() != loc || !SetLocaleInfoW(1024u, row.Set, value2))
		{
			return false;
		}
		nuint result;
		return SendMessageTimeoutW(65535, 26u, 0u, "intl", 3u, 100u, out result) != 0;
	}

	private static string? ConflictValue(uint key)
	{
		return key switch
		{
			14u => LocaleValue(15u), 
			22u => LocaleValue(23u), 
			_ => null, 
		};
	}

	private static string LocaleName()
	{
		StringBuilder stringBuilder = new StringBuilder(85);
		int userDefaultLocaleName = GetUserDefaultLocaleName(stringBuilder, stringBuilder.Capacity);
		string text = stringBuilder.ToString();
		if (userDefaultLocaleName != text.Length + 1 || !TryLocale(text + "|1", out string _, out string _))
		{
			throw new InvalidOperationException();
		}
		return text;
	}

	private static string LocaleValue(uint parameter)
	{
		StringBuilder stringBuilder = new StringBuilder(65);
		int localeInfoW = GetLocaleInfoW(1024u, parameter, stringBuilder, stringBuilder.Capacity);
		string text = stringBuilder.ToString();
		if (localeInfoW != text.Length + 1 || text.Length <= 0)
		{
			throw new InvalidOperationException();
		}
		return text;
	}

	internal static PreferenceReading ReadTaskbar(PreferenceDesktop desktop)
	{
		AppBarData data;
		uint num = ReadTaskbarFlags(desktop, out data);
		return new PreferenceReading(WindowsOptimizeCatalog.Number(num), new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice(WindowsOptimizeCatalog.Number(num | 1u), "开"),
			new WindowsOptimizeCatalog.Choice(WindowsOptimizeCatalog.Number(num & 0xFFFFFFFEu), "关")
		});
	}

	internal static bool RequestTaskbar(PreferenceDesktop desktop, string expected, string target)
	{
		AppBarData data;
		uint num = ReadTaskbarFlags(desktop, out data);
		if (expected != WindowsOptimizeCatalog.Number(num) || !uint.TryParse(target, out var result) || result > 3 || (result ^ num) != 1 || WindowOwner(data.Window) != desktop.ShellPid)
		{
			return false;
		}
		data.Param = (nint)result;
		return SHAppBarMessage(10u, ref data) != 0;
	}

	private static uint ReadTaskbarFlags(PreferenceDesktop desktop, out AppBarData data)
	{
		nint num = FindWindowW("Shell_TrayWnd", null);
		if (num == 0 || WindowOwner(num) != desktop.ShellPid)
		{
			throw new InvalidOperationException();
		}
		data = new AppBarData
		{
			Size = (uint)Marshal.SizeOf<AppBarData>(),
			Window = num
		};
		nuint num2 = SHAppBarMessage(4u, ref data);
		if (num2 > 3 || WindowOwner(num) != desktop.ShellPid)
		{
			throw new InvalidOperationException();
		}
		data.Window = num;
		return (uint)num2;
	}

	private static uint WindowOwner(nint window)
	{
		if (GetWindowThreadProcessId(window, out var process) == 0)
		{
			return 0u;
		}
		return process;
	}

	private static MouseFields GetMouse(WindowsOptimizeCatalog.Setting row)
	{
		MouseFields fields = default(MouseFields);
		if (!MouseSpi(row.Get, 0u, ref fields, 0u) || !TryMouse(MouseValue(fields.First, fields.Second, fields.Mode), out var _, out var _, out var _))
		{
			throw new InvalidOperationException();
		}
		return fields;
	}

	[DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern bool MouseSpi(uint action, uint ui, ref MouseFields fields, uint ini);

	[DllImport("shell32.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern nuint SHAppBarMessage(uint message, ref AppBarData data);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern nint FindWindowW(string windowClass, string? windowName);

	[DllImport("user32.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern uint GetWindowThreadProcessId(nint window, out uint process);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int GetUserDefaultLocaleName([Out] StringBuilder locale, int count);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int GetLocaleInfoW(uint lcid, uint type, [Out] StringBuilder text, int count);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern bool SetLocaleInfoW(uint lcid, uint type, string text);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern nint SendMessageTimeoutW(nint hwnd, uint msg, nuint wp, string lp, uint flags, uint wait, out nuint result);
}
