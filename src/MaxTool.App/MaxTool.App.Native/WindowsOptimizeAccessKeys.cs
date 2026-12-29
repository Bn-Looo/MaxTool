using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace MaxTool.App.Native;

internal static class WindowsOptimizeAccessKeys
{
	private sealed record Layout(int Fields, uint KnownFlags, int ReservedFields = 0);

	private const uint InUse = 1u;

	private const uint Available = 2u;

	private const uint Shortcut = 4u;

	private const uint Persist = 3u;

	private static Layout Definition(WindowsOptimizeCatalog.Setting setting)
	{
		return setting.Get switch
		{
			58u => new Layout(2, 511u), 
			50u => new Layout(6, 127u), 
			52u => new Layout(2, 63u), 
			54u => new Layout(7, 4076863743u, 2), 
			_ => throw new InvalidOperationException(), 
		};
	}

	internal static IEnumerable<WindowsOptimizeCatalog.Setting> CreateRows()
	{
		yield return new WindowsOptimizeCatalog.Setting("keys.sticky-shortcut", "粘滞键的触发快捷键", WindowsOptimizeCatalog.Argument.AccessKey, 58u, 59u, WindowsOptimizeCatalog.Toggle);
		yield return new WindowsOptimizeCatalog.Setting("keys.filter-shortcut", "筛选键的触发快捷键", WindowsOptimizeCatalog.Argument.AccessKey, 50u, 51u, WindowsOptimizeCatalog.Toggle);
		yield return new WindowsOptimizeCatalog.Setting("keys.toggle-shortcut", "切换键的触发快捷键", WindowsOptimizeCatalog.Argument.AccessKey, 52u, 53u, WindowsOptimizeCatalog.Toggle);
		yield return new WindowsOptimizeCatalog.Setting("keys.mouse-shortcut", "鼠标键的触发快捷键", WindowsOptimizeCatalog.Argument.AccessKey, 54u, 55u, WindowsOptimizeCatalog.Toggle);
	}

	private static string Raw(IEnumerable<uint> fields)
	{
		return string.Join(":", fields.Select(WindowsOptimizeCatalog.Number));
	}

	internal static bool TryDecode(WindowsOptimizeCatalog.Setting setting, string raw, out uint[] data)
	{
		data = Array.Empty<uint>();
		Layout layout = Definition(setting);
		if (raw.Length > 80)
		{
			return false;
		}
		string[] array = raw.Split(':');
		if (array.Length != layout.Fields)
		{
			return false;
		}
		data = new uint[layout.Fields];
		for (int i = 0; i < array.Length; i++)
		{
			if (!uint.TryParse(array[i], out data[i]) || WindowsOptimizeCatalog.Number(data[i]) != array[i])
			{
				return false;
			}
		}
		return Valid(layout, data);
	}

	private static bool Valid(Layout layout, uint[] data)
	{
		if (data[0] == layout.Fields * 4 && (data[1] & ~layout.KnownFlags) == 0)
		{
			if (layout.ReservedFields != 0)
			{
				return data.TakeLast(layout.ReservedFields).All((uint v) => v == 0);
			}
			return true;
		}
		return false;
	}

	internal static bool SameScope(WindowsOptimizeCatalog.Setting setting, string before, string target)
	{
		if (TryDecode(setting, before, out uint[] data) && TryDecode(setting, target, out uint[] data2) && ((data[1] ^ data2[1]) & 0xFFFFFFFBu) == 0)
		{
			return data.Skip(2).SequenceEqual(data2.Skip(2));
		}
		return false;
	}

	internal static string Label(uint[] fields)
	{
		if ((fields[1] & 4) == 0)
		{
			return "关";
		}
		return "开";
	}

	internal static WindowsOptimizeCatalog.Choice[] Choices(WindowsOptimizeCatalog.Setting setting, string raw)
	{
		if (!TryDecode(setting, raw, out uint[] data))
		{
			return Array.Empty<WindowsOptimizeCatalog.Choice>();
		}
		data[1] |= 4u;
		string value = Raw(data);
		data[1] &= 4294967291u;
		return new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice(value, "开"),
			new WindowsOptimizeCatalog.Choice(Raw(data), "关")
		};
	}

	internal static string? Reason(uint flags)
	{
		if ((flags & 1) == 0)
		{
			if ((flags & 2u) != 0)
			{
				return null;
			}
			return "当前设备不支持此辅助功能。";
		}
		return "辅助功能正在使用，不更改它的快捷键。";
	}

	internal static PreferenceReading Read(WindowsOptimizeCatalog.Setting setting)
	{
		uint[] array = ReadFields(setting);
		string raw = Raw(array);
		return new PreferenceReading(raw, Choices(setting, raw), Reason(array[1]));
	}

	internal static bool Request(WindowsOptimizeCatalog.Setting setting, string expected, string target)
	{
		WindowsOptimizeCatalog.Setting setting2 = setting;
		uint[] current = ReadFields(setting2);
		if (Raw(current) != expected || Reason(current[1]) != null || !SameScope(setting2, expected, target) || !TryDecode(setting2, target, out uint[] data) || (current[1] ^ data[1]) != 4)
		{
			return false;
		}
		current[1] = (current[1] & 0xFFFFFFFBu) | (data[1] & 4u);
		return Buffer(current, (nint pointer) => Spi(setting2.Set, current[0], pointer, 3u));
	}

	private static uint[] ReadFields(WindowsOptimizeCatalog.Setting row)
	{
		WindowsOptimizeCatalog.Setting row2 = row;
		Layout layout = Definition(row2);
		uint[] fields = new uint[layout.Fields];
		fields[0] = (uint)(layout.Fields * 4);
		return Buffer(fields, delegate(nint pointer)
		{
			if (!Spi(row2.Get, fields[0], pointer, 0u))
			{
				throw new InvalidOperationException();
			}
			for (int i = 0; i < fields.Length; i++)
			{
				fields[i] = (uint)Marshal.ReadInt32(pointer, i * 4);
			}
			if (!Valid(layout, fields))
			{
				throw new InvalidOperationException();
			}
			return fields;
		});
	}

	private static T Buffer<T>(uint[] data, Func<nint, T> perform)
	{
		nint num = Marshal.AllocHGlobal(checked(data.Length * 4));
		try
		{
			for (int i = 0; i < data.Length; i++)
			{
				Marshal.WriteInt32(num, i * 4, (int)data[i]);
			}
			return perform(num);
		}
		finally
		{
			Marshal.FreeHGlobal(num);
		}
	}

	[DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern bool Spi(uint action, uint ui, nint structure, uint flags);
}
