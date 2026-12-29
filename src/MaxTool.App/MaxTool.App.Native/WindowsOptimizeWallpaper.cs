using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MaxTool.App.Native;

internal static class WindowsOptimizeWallpaper
{
	internal interface IWallpaperOptions
	{
		uint Position();

		bool SetPosition(uint position);

		(uint Options, uint Interval)? Slideshow();

		bool SetSlideshow(uint options, uint interval);
	}

	private sealed class NativeOptions : IWallpaperOptions
	{
		[CompilerGenerated]
		private IDesktopWallpaper _003Cdesktop_003EP;

		public NativeOptions(IDesktopWallpaper desktop)
		{
			_003Cdesktop_003EP = desktop;
		}

		public uint Position()
		{
			if (_003Cdesktop_003EP.GetPosition(out var position) != 0)
			{
				throw new InvalidOperationException();
			}
			return position;
		}

		public bool SetPosition(uint position)
		{
			if (position <= 5)
			{
				return _003Cdesktop_003EP.SetPosition(position) == 0;
			}
			return false;
		}

		public (uint Options, uint Interval)? Slideshow()
		{
			if (_003Cdesktop_003EP.GetStatus(out var state) != 0 || (state & 7) != 3)
			{
				return null;
			}
			if (_003Cdesktop_003EP.GetSlideshowOptions(out var flags, out var interval) != 0 || flags > 1 || !TryValue(Value(interval, flags), out var _, out var _) || _003Cdesktop_003EP.GetStatus(out var state2) != 0 || state2 != state)
			{
				throw new InvalidOperationException();
			}
			return (flags, interval);
		}

		public bool SetSlideshow(uint options, uint interval)
		{
			return _003Cdesktop_003EP.SetSlideshowOptions(options, interval) == 0;
		}
	}

	[ComImport]
	[Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IDesktopWallpaper
	{
		[PreserveSig]
		int SetWallpaper(nint monitor, nint file);

		[PreserveSig]
		int GetWallpaper(nint monitor, out nint file);

		[PreserveSig]
		int GetMonitorDevicePathAt(uint index, out nint monitorId);

		[PreserveSig]
		int GetMonitorDevicePathCount(out uint count);

		[PreserveSig]
		int GetMonitorRect(nint monitor, nint rect);

		[PreserveSig]
		int SetBackgroundColor(uint colorRef);

		[PreserveSig]
		int GetBackgroundColor(out uint colorRef);

		[PreserveSig]
		int SetPosition(uint position);

		[PreserveSig]
		int GetPosition(out uint position);

		[PreserveSig]
		int SetSlideshow(nint shellItemArray);

		[PreserveSig]
		int GetSlideshow(out nint shellItemArray);

		[PreserveSig]
		int SetSlideshowOptions(uint flags, uint interval);

		[PreserveSig]
		int GetSlideshowOptions(out uint flags, out uint interval);

		[PreserveSig]
		int AdvanceSlideshow(nint monitor, uint direction);

		[PreserveSig]
		int GetStatus(out uint state);
	}

	internal static IEnumerable<WindowsOptimizeCatalog.Setting> CreateRows()
	{
		yield return new WindowsOptimizeCatalog.Setting("desktop.wallpaper-fit", "Windows 壁纸的显示方式", WindowsOptimizeCatalog.Argument.WallpaperFit, 0u, 0u, new WindowsOptimizeCatalog.Choice[6]
		{
			new WindowsOptimizeCatalog.Choice("4", "填充并允许裁切"),
			new WindowsOptimizeCatalog.Choice("3", "适应、不裁切"),
			new WindowsOptimizeCatalog.Choice("2", "拉伸"),
			new WindowsOptimizeCatalog.Choice("1", "平铺"),
			new WindowsOptimizeCatalog.Choice("0", "居中"),
			new WindowsOptimizeCatalog.Choice("5", "横跨屏幕")
		});
		yield return new WindowsOptimizeCatalog.Setting("desktop.slideshow-interval", "Windows 壁纸轮换间隔", WindowsOptimizeCatalog.Argument.SlideInterval, 0u, 0u, new WindowsOptimizeCatalog.Choice[6]
		{
			new WindowsOptimizeCatalog.Choice("60000", "1 分钟"),
			new WindowsOptimizeCatalog.Choice("600000", "10 分钟"),
			new WindowsOptimizeCatalog.Choice("1800000", "30 分钟"),
			new WindowsOptimizeCatalog.Choice("3600000", "1 小时"),
			new WindowsOptimizeCatalog.Choice("21600000", "6 小时"),
			new WindowsOptimizeCatalog.Choice("86400000", "24 小时")
		});
		yield return new WindowsOptimizeCatalog.Setting("desktop.slideshow-shuffle", "Windows 壁纸随机轮换", WindowsOptimizeCatalog.Argument.SlideShuffle, 0u, 0u, WindowsOptimizeCatalog.Toggle);
	}

	internal static string Value(uint ms, uint shuffle)
	{
		return WindowsOptimizeCatalog.Number(ms) + ":" + WindowsOptimizeCatalog.Number(shuffle);
	}

	internal static bool TryValue(string value, out uint ms, out uint shuffle)
	{
		ms = (shuffle = 0u);
		int length = value.Length;
		int num = ((length < 3 || length > 12 || value[value.Length - 2] != ':' || !uint.TryParse(value.AsSpan(0, value.Length - 2), out ms)) ? 1 : 0);
		bool flag = (byte)num != 0;
		if (!flag)
		{
			char c = value[value.Length - 1];
			flag = (c != '0' && c != '1') || 1 == 0;
		}
		bool flag2 = flag;
		if (!flag2)
		{
			uint num2 = ms;
			flag2 = ((num2 < 1000 || num2 > 604800000) ? true : false);
		}
		if (flag2)
		{
			return false;
		}
		shuffle = (uint)(value[value.Length - 1] - 48);
		return value == Value(ms, shuffle);
	}

	internal static bool SameScope(WindowsOptimizeCatalog.Argument kind, string left, string right)
	{
		if (TryValue(left, out var ms, out var shuffle) && TryValue(right, out var ms2, out var shuffle2))
		{
			if (kind != WindowsOptimizeCatalog.Argument.SlideInterval)
			{
				return ms == ms2;
			}
			return shuffle == shuffle2;
		}
		return false;
	}

	internal static PreferenceReading Inspect(WindowsOptimizeCatalog.Setting setting, IWallpaperOptions api)
	{
		WindowsOptimizeCatalog.Setting setting2 = setting;
		if (setting2.Kind == WindowsOptimizeCatalog.Argument.WallpaperFit)
		{
			return new PreferenceReading(WindowsOptimizeCatalog.Number(api.Position()), setting2.Choices);
		}
		(uint, uint)? tuple = api.Slideshow();
		if (tuple.HasValue)
		{
			(uint Options, uint Interval) snapshot = tuple.GetValueOrDefault();
			WindowsOptimizeCatalog.Choice[] options = setting2.Choices.Select((WindowsOptimizeCatalog.Choice option) => option with
			{
				Value = ((setting2.Kind == WindowsOptimizeCatalog.Argument.SlideInterval) ? Value(uint.Parse(option.Value), snapshot.Options) : Value(snapshot.Interval, uint.Parse(option.Value)))
			}).ToArray();
			return new PreferenceReading(Value(snapshot.Interval, snapshot.Options), options);
		}
		return new PreferenceReading("", Array.Empty<WindowsOptimizeCatalog.Choice>(), "请先在 Windows 桌面背景中设置并启用幻灯片。");
	}

	internal static bool Apply(WindowsOptimizeCatalog.Setting setting, string expected, string target, IWallpaperOptions api)
	{
		if (setting.Accepts(expected, original: true) && setting.Accepts(target, original: true) && setting.SameScope(expected, target) && !(expected == target))
		{
			PreferenceReading preferenceReading = Inspect(setting, api);
			if ((object)preferenceReading != null && preferenceReading.Guard == null && !(preferenceReading.Raw != expected))
			{
				if (setting.Kind == WindowsOptimizeCatalog.Argument.WallpaperFit)
				{
					return api.SetPosition(uint.Parse(target));
				}
				if (TryValue(target, out var ms, out var shuffle))
				{
					return api.SetSlideshow(shuffle, ms);
				}
				return false;
			}
		}
		return false;
	}

	internal static T Use<T>(Func<IWallpaperOptions, T> perform)
	{
		object obj = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD"), throwOnError: true) ?? throw new InvalidOperationException()) ?? throw new InvalidOperationException();
		try
		{
			return perform(new NativeOptions((IDesktopWallpaper)obj));
		}
		finally
		{
			Marshal.ReleaseComObject(obj);
		}
	}
}
