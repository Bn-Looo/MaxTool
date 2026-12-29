using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;

namespace MaxTool.App.Native;

internal static class WindowsOptimizeCatalog
{
	internal enum Argument
	{
		Ui,
		Pv,
		Animation,
		Plan,
		SchemeValue,
		MouseAccel,
		Locale,
		Taskbar,
		WallpaperFit,
		SlideInterval,
		SlideShuffle,
		AccessKey,
		ShellView,
		UserAppearance,
		MachineProfile,
		ScheduledTask,
		GameTuning
	}

	internal sealed record Choice(string Value, string Label);

	internal sealed record Setting(string Id, string Name, Argument Kind, uint Get, uint Set, Choice[] Choices, bool Motion = false, uint RequiredFlag = 0u, WindowsOptimizePower.Rule? Power = null)
	{
		internal bool IsPlan => Kind == Argument.Plan;

		internal bool Machine
		{
			get
			{
				if ((uint)(Kind - 14) > 1u)
				{
					if (Kind == Argument.GameTuning)
					{
						return WindowsOptimizeGameTuning.IsMachine(this);
					}
					return false;
				}
				return true;
			}
		}

		internal bool UsesPower
		{
			get
			{
				if (!IsPlan)
				{
					return Kind == Argument.SchemeValue;
				}
				return true;
			}
		}

		internal bool Portable
		{
			get
			{
				switch (Kind)
				{
				case Argument.Ui:
				case Argument.Pv:
				case Argument.Animation:
				case Argument.Plan:
				case Argument.SchemeValue:
				case Argument.Taskbar:
				case Argument.ShellView:
				case Argument.UserAppearance:
				case Argument.MachineProfile:
				case Argument.ScheduledTask:
					return true;
				case Argument.GameTuning:
					return (uint)(WindowsOptimizeGameTuning.Definition(this).Shape - 3) > 1u;
				default:
					return false;
				}
			}
		}

		internal string Control
		{
			get
			{
				if (!IsPlan)
				{
					if (Choices.Length == 2 && !Machine)
					{
						WindowsOptimizePower.Rule? power = Power;
						if (((object?)power == null || !power.LegacyEnergySaver) && (Kind != Argument.UserAppearance || !WindowsOptimizeUserAppearance.IsSelect(this)))
						{
							return "toggle";
						}
					}
					return "select";
				}
				return "dynamic";
			}
		}

		internal bool Accepts(string? raw, bool original = false)
		{
			string? raw2 = raw;
			if (raw2 == null)
			{
				return false;
			}
			if (Kind == Argument.MachineProfile)
			{
				if (!original)
				{
					return Choices.Any((Choice c) => c.Value == raw2);
				}
				return WindowsOptimizeMachineProfile.AcceptsOriginal(WindowsOptimizeMachineProfile.Definition(this), raw2);
			}
			if (Kind == Argument.ScheduledTask)
			{
				if (!original)
				{
					return Choices.Any((Choice c) => c.Value == raw2);
				}
				return WindowsOptimizeScheduledTasks.AcceptsOriginal(WindowsOptimizeScheduledTasks.Definition(this), raw2);
			}
			if (Kind == Argument.GameTuning)
			{
				return WindowsOptimizeGameTuning.AcceptsOriginal(WindowsOptimizeGameTuning.Definition(this), raw2);
			}
			Guid scheme;
			if (IsPlan)
			{
				if (!CanonicalGuid(raw2, out scheme))
				{
					return IsOverlayValue(raw2, out scheme);
				}
				return true;
			}
			if (Kind == Argument.SchemeValue)
			{
				if (Power == null) return false;
				uint powerValue;
				bool flag = WindowsOptimizePower.TryValue(raw2, out scheme, out powerValue);
				if (flag)
				{
					bool flag2 = Choices.Any((Choice item) => item.Value == Number(powerValue)) || (original && Power.AllowsOriginal(powerValue));
					if (!flag2)
					{
						bool flag3 = Power.LegacyEnergySaver;
						if (flag3)
						{
							flag3 = powerValue - 1 <= 1;
						}
						flag2 = flag3;
					}
					flag = flag2;
				}
				return flag;
			}
			if (Kind == Argument.MouseAccel)
			{
				if (WindowsOptimizeDesktopOptions.TryMouse(raw2, out var _, out var _, out var accel))
				{
					if (accel >= 0)
					{
						return accel <= 2;
					}
					return false;
				}
				return false;
			}
			if (Kind == Argument.Taskbar)
			{
				switch (raw2)
				{
				case "0":
				case "1":
				case "2":
				case "3":
					return true;
				default:
					return false;
				}
			}
			if (Kind == Argument.Locale)
			{
				if (WindowsOptimizeDesktopOptions.TryLocale(raw2, out string _, out string loc2))
				{
					if (!Choices.Any((Choice c) => c.Value == loc2))
					{
						if (original)
						{
							return WindowsOptimizeDesktopOptions.LocaleOriginal(Get, loc2);
						}
						return false;
					}
					return true;
				}
				return false;
			}
			if ((uint)(Kind - 9) <= 1u)
			{
				if (WindowsOptimizeWallpaper.TryValue(raw2, out var ms, out var _))
				{
					if (!(Kind == Argument.SlideShuffle || original))
					{
						return Choices.Any((Choice c) => c.Value == Number(ms));
					}
					return true;
				}
				return false;
			}
			uint[] data;
			if (Kind == Argument.AccessKey)
			{
				return WindowsOptimizeAccessKeys.TryDecode(this, raw2, out data);
			}
			if (Kind == Argument.UserAppearance)
			{
				if (!original)
				{
					return Choices.Any((Choice item) => item.Value == raw2) ||
						WindowsOptimizeUserAppearance.IsSingleSlotTarget(this, raw2);
				}
				return WindowsOptimizeUserAppearance.LegalOriginal(WindowsOptimizeUserAppearance.Definition(this), raw2);
			}
			if (Choices.Any((Choice item) => item.Value == raw2))
			{
				return true;
			}
			if (!original || !uint.TryParse(raw2, NumberStyles.None, CultureInfo.InvariantCulture, out var result) || Number(result) != raw2)
			{
				return false;
			}
			switch (Id)
			{
			case "wheel.vertical":
			case "wheel.horizontal":
				return result <= 100;
			case "native.input.mouse-hover-default-ms":
				if (result >= 10)
				{
					return result <= 2000;
				}
				return false;
			case "menu.open-delay":
				return result <= 5000;
			case "alerts.duration":
				if (result >= 5)
				{
					return result <= 300;
				}
				return false;
			default:
				return false;
			}
		}

		internal string Display(string value, Choice[] options)
		{
			string value2 = value;
			Choice? choice = options.FirstOrDefault((Choice c) => c.Value == value2);
			if ((object?)choice != null)
			{
				return choice.Label;
			}
			if (Kind == Argument.MachineProfile)
			{
				return WindowsOptimizeMachineProfile.Describe(this, value2);
			}
			if (Kind == Argument.ScheduledTask)
			{
				return WindowsOptimizeScheduledTasks.Describe(this, value2);
			}
			if (Kind == Argument.GameTuning)
			{
				return WindowsOptimizeGameTuning.Describe(this, value2);
			}
			if (Kind == Argument.SchemeValue && WindowsOptimizePower.TryValue(value2, out var _, out var seconds))
			{
				WindowsOptimizePower.Rule? power = Power;
				if ((object?)power == null || !power.Seconds)
				{
					return Choices.FirstOrDefault((Choice x) => x.Value == Number(seconds))?.Label ?? ("档位 " + seconds + "（自定义）");
				}
				return seconds + " 秒（自定义）";
			}
			if (Kind == Argument.Taskbar && uint.TryParse(value2, out var result))
			{
				if ((result & 1) != 1)
				{
					return "关闭";
				}
				return "开启";
			}
			if (Kind == Argument.MouseAccel && WindowsOptimizeDesktopOptions.TryMouse(value2, out var _, out var second, out var accel))
			{
				return Choices.First((Choice x) => x.Value == Number((uint)accel)).Label;
			}
			if (Kind == Argument.Locale && WindowsOptimizeDesktopOptions.TryLocale(value2, out string _, out string current))
			{
				return Choices.FirstOrDefault((Choice x) => x.Value == current)?.Label ?? ("自定义格式：" + current);
			}
			if ((uint)(Kind - 9) <= 1u && WindowsOptimizeWallpaper.TryValue(value2, out var ms, out var shuffle))
			{
				object? obj;
				if (Kind != Argument.SlideShuffle)
				{
					obj = Choices.FirstOrDefault((Choice x) => x.Value == Number(ms))?.Label;
					if (obj == null)
					{
						return ms + " 毫秒（自定义）";
					}
				}
				else
				{
					if (shuffle != 1)
					{
						return "关";
					}
					obj = "开";
				}
				return (string)obj;
			}
			if (Kind == Argument.AccessKey && WindowsOptimizeAccessKeys.TryDecode(this, value2, out uint[] data))
			{
				return WindowsOptimizeAccessKeys.Label(data);
			}
			if (Kind == Argument.UserAppearance)
			{
				string? text = WindowsOptimizeUserAppearance.DescribePair(this, value2);
				if (text != null)
				{
					return text;
				}
				string? text2 = WindowsOptimizeUserAppearance.DescribeMulti(this, value2);
				if (text2 != null)
				{
					return text2;
				}
				if (value2 == "unset")
				{
					return "未显式设置";
				}
			}
			switch (Id)
			{
			case "wheel.vertical":
				second = 0;
				break;
			case "wheel.horizontal":
				second = 1;
				break;
			case "native.input.mouse-hover-default-ms":
			case "menu.open-delay":
				return value2 + " 毫秒";
			case "alerts.duration":
				return value2 + " 秒";
			default:
				return "自定义值：" + value2;
			}
			if (!(value2 == "0"))
			{
				switch (second)
				{
				case 0:
					return value2 + " 行";
				case 1:
					return value2 + " 个字符";
				}
			}
			return "不滚动";
		}

		internal bool SameScope(string a, string b)
		{
			switch (Kind)
			{
			case Argument.Plan:
			{
				Guid id;
				return IsOverlayValue(a, out id) == IsOverlayValue(b, out id);
			}
			case Argument.SchemeValue:
			{
				if (WindowsOptimizePower.TryValue(a, out var scheme, out var number) && WindowsOptimizePower.TryValue(b, out var scheme2, out number))
				{
					return scheme == scheme2;
				}
				return false;
			}
			case Argument.MouseAccel:
			{
				if (WindowsOptimizeDesktopOptions.TryMouse(a, out var first, out var second, out var accel) && WindowsOptimizeDesktopOptions.TryMouse(b, out var first2, out var second2, out accel) && first == first2)
				{
					return second == second2;
				}
				return false;
			}
			case Argument.Taskbar:
			{
				if (uint.TryParse(a, out var result) && uint.TryParse(b, out var result2))
				{
					return ((result ^ result2) & 0xFFFFFFFEu) == 0;
				}
				return false;
			}
			case Argument.Locale:
			{
				if (WindowsOptimizeDesktopOptions.TryLocale(a, out string loc, out string value) && WindowsOptimizeDesktopOptions.TryLocale(b, out string loc2, out value))
				{
					return loc == loc2;
				}
				return false;
			}
			case Argument.SlideInterval:
			case Argument.SlideShuffle:
				return WindowsOptimizeWallpaper.SameScope(Kind, a, b);
			case Argument.AccessKey:
				return WindowsOptimizeAccessKeys.SameScope(this, a, b);
			case Argument.ScheduledTask:
				return WindowsOptimizeScheduledTasks.SameScope(WindowsOptimizeScheduledTasks.Definition(this), a, b);
			case Argument.UserAppearance:
				return WindowsOptimizeUserAppearance.SameScope(this, a, b);
			case Argument.GameTuning:
				return WindowsOptimizeGameTuning.SameScope(WindowsOptimizeGameTuning.Definition(this), a, b);
			default:
				return true;
			}
		}

		[CompilerGenerated]
		private bool PrintMembers(StringBuilder builder)
		{
			RuntimeHelpers.EnsureSufficientExecutionStack();
			builder.Append("Id = ");
			builder.Append((object?)Id);
			builder.Append(", Name = ");
			builder.Append((object?)Name);
			builder.Append(", Kind = ");
			builder.Append(Kind.ToString());
			builder.Append(", Get = ");
			builder.Append(Get.ToString());
			builder.Append(", Set = ");
			builder.Append(Set.ToString());
			builder.Append(", Choices = ");
			builder.Append(Choices);
			builder.Append(", Motion = ");
			builder.Append(Motion.ToString());
			builder.Append(", RequiredFlag = ");
			builder.Append(RequiredFlag.ToString());
			builder.Append(", Power = ");
			builder.Append(Power);
			return true;
		}
	}

	internal const string ModernSchemePrefix = "modern:";

	internal const string OverlayPrefix = "overlay:";

	internal static readonly Guid OverlayEfficiency;

	internal static readonly Guid OverlayBalanced;

	internal static readonly Guid OverlayPerformance;

	internal static readonly Choice[] OverlayChoices;

	internal static readonly Choice[] Toggle;

	private static readonly Choice[] Repeat;

	private static readonly Choice[] Vertical;

	private static readonly Choice[] Horizontal;

	private static readonly Choice[] Pointer;

	private static readonly Choice[] Hover;

	private static readonly Choice[] Delay;

	private static readonly Choice[] Duration;

	internal static readonly Setting[] Rows;

	internal static readonly IReadOnlyDictionary<string, Setting> ById;

	internal static readonly IReadOnlyDictionary<string, string> Links;

	internal static bool CanonicalGuid(string raw, out Guid id)
	{
		if (Guid.TryParseExact(raw, "D", out id) && id != Guid.Empty)
		{
			return raw == id.ToString("D");
		}
		return false;
	}

	internal static bool TryPortableEncode(Setting setting, string raw, out string encoded)
	{
		encoded = "";
		if (!setting.Portable || raw == null)
		{
			return false;
		}
		if (setting.Kind == Argument.SchemeValue)
		{
			if (!WindowsOptimizePower.TryValue(raw, out var scheme, out var number))
			{
				return false;
			}
			encoded = ((scheme == WindowsOptimizePower.ModernEnergySaverScope) ? ("modern:" + Number(number)) : Number(number));
			return AcceptsPortableValue(setting, encoded);
		}
		if (setting.Kind == Argument.Plan)
		{
			if (!IsOverlayValue(raw, out var _))
			{
				return false;
			}
			encoded = raw;
			return true;
		}
		if (setting.Kind == Argument.UserAppearance &&
			WindowsOptimizeUserAppearance.TryPortablePair(setting, raw, out string portablePair))
		{
			encoded = portablePair;
			return AcceptsPortableValue(setting, encoded);
		}
		if (AcceptsPortableValue(setting, raw))
		{
			encoded = raw;
			return true;
		}
		return false;
	}

	internal static bool AcceptsPortableValue(Setting setting, string? value)
	{
		string? value2 = value;
		if (!setting.Portable || value2 == null)
		{
			return false;
		}
		if (setting.Kind == Argument.SchemeValue)
		{
			if (value2.StartsWith("modern:", StringComparison.Ordinal))
			{
				string text = value2;
				int length = "modern:".Length;
				string text2 = text.Substring(length, text.Length - length);
				bool flag = setting.Power?.LegacyEnergySaver ?? false;
				if (flag)
				{
					flag = ((text2 == "1" || text2 == "2") ? true : false);
				}
				return flag;
			}
			if (!uint.TryParse(value2, NumberStyles.None, CultureInfo.InvariantCulture, out var result) || Number(result) != value2)
			{
				return false;
			}
			if (!setting.Choices.Any((Choice c) => c.Value == value2))
			{
				return setting.Power?.AllowsOriginal(result) ?? false;
			}
			return true;
		}
		Guid id;
		if (setting.Kind == Argument.Plan)
		{
			return IsOverlayValue(value2, out id);
		}
		// Portable files contain declared targets, never raw or machine-specific originals.
		return setting.Kind is Argument.GameTuning or Argument.UserAppearance ? setting.Choices.Any(c => c.Value == value2) : setting.Accepts(value2);
	}

	internal static bool IsOverlayValue(string? raw, out Guid id)
	{
		id = Guid.Empty;
		if (raw == null || !raw.StartsWith("overlay:", StringComparison.Ordinal))
		{
			return false;
		}
		int length = "overlay:".Length;
		string text = raw.Substring(length, raw.Length - length);
		if (!Guid.TryParseExact(text, "D", out id) || text != id.ToString("D"))
		{
			return false;
		}
		if (!(id == OverlayEfficiency) && !(id == OverlayBalanced))
		{
			return id == OverlayPerformance;
		}
		return true;
	}

	internal static string Number(uint n)
	{
		return n.ToString(CultureInfo.InvariantCulture);
	}

	internal static Choice[] Values(IEnumerable<int> values, string unit)
	{
		string unit2 = unit;
		return values.Select((int v) => new Choice(Number((uint)v), Number((uint)v) + unit2)).ToArray();
	}

	internal static bool DestinationExistsOnVersion(string id)
	{
		return id switch
		{
			"native.settings.lighting" => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621), 
			"native.settings.nearby-sharing" => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17134) && !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000), 
			"native.settings.graphics-defaults" => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000), 
			"native.settings.storage-recommendations" => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000), 
			"native.settings.network-advanced" => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000), 
			"native.settings.start-folders" => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000), 
			"native.settings.copilot-key" => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100), 
			"native.settings.offline-maps" => !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100), 
			_ => Links.ContainsKey(id), 
		};
	}

	static WindowsOptimizeCatalog()
	{
		OverlayEfficiency = new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a");
		OverlayBalanced = Guid.Empty;
		OverlayPerformance = new Guid("ded574b5-45a0-4f42-8737-46345c09c238");
		OverlayChoices = new Choice[3]
		{
			new Choice("overlay:" + OverlayEfficiency.ToString("D"), "最佳能效"),
			new Choice("overlay:" + OverlayBalanced.ToString("D"), "平衡"),
			new Choice("overlay:" + OverlayPerformance.ToString("D"), "最佳性能")
		};
		Toggle = new Choice[2]
		{
			new Choice("1", "开"),
			new Choice("0", "关")
		};
		Repeat = new Choice[4]
		{
			new Choice("0", "最短"),
			new Choice("1", "较短"),
			new Choice("2", "较长"),
			new Choice("3", "最长")
		};
		Choice[] array = Values(Enumerable.Range(1, 30), " 行");
		int num = 0;
		Choice[] array2 = new Choice[1 + array.Length];
		ReadOnlySpan<Choice> readOnlySpan = new ReadOnlySpan<Choice>(array);
		readOnlySpan.CopyTo(new Span<Choice>(array2).Slice(num, readOnlySpan.Length));
		num += readOnlySpan.Length;
		array2[num] = new Choice("4294967295", "按页滚动");
		num++;
		Vertical = array2;
		Horizontal = Values(Enumerable.Range(1, 30), " 个字符");
		Pointer = Values(Enumerable.Range(1, 20), " 档");
		Hover = Values(new int[26]
		{
			10, 25, 50, 100, 150, 200, 250, 300, 350, 400,
			450, 500, 550, 600, 650, 700, 750, 800, 850, 900,
			950, 1000, 1050, 1100, 1150, 1200
		}, " 毫秒");
		Delay = Values(new int[12]
		{
			0, 100, 150, 200, 250, 300, 350, 400, 500, 600,
			800, 1000
		}, " 毫秒");
		Duration = Values(new int[7] { 5, 7, 10, 15, 30, 60, 300 }, " 秒");
		List<Setting> list = new List<Setting>();
		list.Add(new Setting("native.power.active-plan", "正在使用的电源计划", Argument.Plan, 0u, 0u, Array.Empty<Choice>()));
		list.Add(new Setting("window.drag-content", "拖动时显示窗口内容", Argument.Ui, 38u, 37u, Toggle));
		list.Add(new Setting("window.transition-min-restore", "最小化与还原动画", Argument.Animation, 72u, 73u, Toggle, Motion: true));
		list.Add(new Setting("native.ui.client-area-animation", "应用内容动效", Argument.Pv, 4162u, 4163u, Toggle, Motion: true));
		list.Add(new Setting("window.drop-shadow", "兼容窗口阴影", Argument.Pv, 4132u, 4133u, Toggle, Motion: true));
		list.Add(new Setting("native.ui.menu-animation", "菜单展开动画", Argument.Pv, 4098u, 4099u, Toggle, Motion: true));
		list.Add(new Setting("menu.open-delay", "子菜单展开等待时间", Argument.Ui, 106u, 107u, Delay));
		list.Add(new Setting("menu.selection-fade", "选中项淡出", Argument.Pv, 4116u, 4117u, Toggle, Motion: true));
		list.Add(new Setting("window.tooltip-animation", "提示框动效", Argument.Pv, 4118u, 4119u, Toggle, Motion: true));
		list.Add(new Setting("window.combo-animation", "下拉框动效", Argument.Pv, 4100u, 4101u, Toggle, Motion: true));
		list.Add(new Setting("window.list-scroll", "列表平滑滚动", Argument.Pv, 4102u, 4103u, Toggle, Motion: true));
		list.Add(new Setting("wheel.vertical", "垂直滚轮", Argument.Ui, 104u, 105u, Vertical));
		list.Add(new Setting("wheel.horizontal", "水平滚轮", Argument.Ui, 108u, 109u, Horizontal));
		list.Add(new Setting("native.input.mouse-hover-default-ms", "鼠标悬停等待时间", Argument.Ui, 102u, 103u, Hover));
		list.Add(new Setting("mouse.pointer-speed", "指针移动速度", Argument.Pv, 112u, 113u, Pointer));
		list.Add(new Setting("mouse.ctrl-locate", "按 Ctrl 定位指针", Argument.Pv, 4124u, 4125u, Toggle));
		list.Add(new Setting("mouse.hide-typing", "输入文字时隐藏指针", Argument.Pv, 4128u, 4129u, Toggle));
		list.Add(new Setting("mouse.shadow", "指针阴影", Argument.Pv, 4122u, 4123u, Toggle, Motion: true));
		list.Add(new Setting("keys.repeat-delay", "按键首次重复延迟", Argument.Ui, 22u, 23u, Repeat));
		list.Add(new Setting("keys.cues", "始终显示菜单键提示", Argument.Pv, 4106u, 4107u, Toggle));
		list.Add(new Setting("alerts.duration", "通知停留时间", Argument.Pv, 8214u, 8215u, Duration));
		list.Add(new Setting("window.font-smoothing", "字体边缘平滑", Argument.Ui, 74u, 75u, Toggle));
		list.Add(new Setting("menu.fade-style", "菜单使用淡入效果", Argument.Pv, 4114u, 4115u, Toggle, Motion: true, 4098u));
		list.Add(new Setting("window.tooltip-fade-style", "提示框使用淡入效果", Argument.Pv, 4120u, 4121u, Toggle, Motion: true, 4118u));
		list.Add(new Setting("window.snap", "拖动窗口时贴靠", Argument.Pv, 130u, 131u, Toggle));
		list.Add(new Setting("keys.repeat-speed", "按住按键的重复速度", Argument.Ui, 10u, 11u, Values(Enumerable.Range(0, 32), " 档")));
		list.AddRange(WindowsOptimizeDesktopOptions.CreateRows());
		list.AddRange(WindowsOptimizePower.CreateRows());
		list.AddRange(WindowsOptimizeWallpaper.CreateRows());
		list.AddRange(WindowsOptimizeAccessKeys.CreateRows());
		list.AddRange(WindowsOptimizeShellState.CreateRows());
		list.AddRange(WindowsOptimizeShellState.CreateNavigationRows());
		list.AddRange(WindowsOptimizeUserAppearance.CreateRows());
		list.AddRange(WindowsOptimizeMachineProfile.CreateRows());
		list.AddRange(WindowsOptimizeScheduledTasks.CreateRows());
		list.AddRange(WindowsOptimizeGameTuning.CreateRows());
		Rows = list.ToArray();
		ById = Rows.ToDictionary<Setting, string>((Setting r) => r.Id, StringComparer.Ordinal);
		Links = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			["native.settings.power-sleep"] = "ms-settings:powersleep",
			["native.settings.battery-use"] = "ms-settings:batterysaver-usagedetails",
			["native.settings.screens"] = "ms-settings:display",
			["native.settings.multi"] = "ms-settings:multitasking",
			["native.settings.visuals"] = "ms-settings:easeofaccess-visualeffects",
			["native.settings.mouse"] = "ms-settings:mousetouchpad",
			["native.settings.keyboard"] = "ms-settings:easeofaccess-keyboard",
			["native.settings.language"] = "ms-settings:regionlanguage",
			["native.settings.date-time"] = "ms-settings:dateandtime",
			["native.settings.notifications"] = "ms-settings:notifications",
			["native.settings.audio"] = "ms-settings:sound",
			["native.settings.game-mode"] = "ms-settings:gaming-gamemode",
			["native.settings.capture"] = "ms-settings:gaming-gamedvr",
			["native.settings.graphics"] = "ms-settings:display-advancedgraphics",
			["native.settings.startup"] = "ms-settings:startupapps",
			["native.settings.storage"] = "ms-settings:storagesense",
			["native.settings.theme"] = "ms-settings:themes",
			["native.settings.colors"] = "ms-settings:personalization-colors",
			["native.settings.taskbar"] = "ms-settings:taskbar",
			["native.settings.start"] = "ms-settings:personalization-start",
			["native.settings.privacy"] = "ms-settings:privacy",
			["native.settings.diagnostics"] = "ms-settings:privacy-feedback",
			["native.settings.update"] = "ms-settings:windowsupdate",
			["native.settings.history"] = "ms-settings:windowsupdate-history",
			["native.settings.advanced-power"] = "control:Microsoft.PowerOptions",
			["native.settings.power-buttons"] = "control:Microsoft.PowerOptions/pageGlobalSettings",
			["native.settings.battery-saver"] = "ms-settings:batterysaver-settings",
			["native.settings.folder-options"] = "control:Microsoft.FolderOptions",
			["native.settings.desktop-background"] = "ms-settings:personalization-background",
			["native.settings.lock-screen"] = "ms-settings:lockscreen",
			["native.settings.lighting"] = "ms-settings:personalization-lighting",
			["native.settings.game-bar"] = "ms-settings:gaming-gamebar",
			["native.settings.graphics-defaults"] = "ms-settings:display-advancedgraphics-default",
			["native.settings.installed-apps"] = "ms-settings:appsfeatures",
			["native.settings.default-apps"] = "ms-settings:defaultapps",
			["native.settings.storage-sense"] = "ms-settings:storagepolicies",
			["native.settings.storage-recommendations"] = "ms-settings:storagerecommendations",
			["native.settings.indexing"] = "control:Microsoft.IndexingOptions",
			["native.settings.search-permissions"] = "ms-settings:search-permissions",
			["native.settings.clipboard"] = "ms-settings:clipboard",
			["native.settings.printers"] = "ms-settings:printers",
			["native.settings.autoplay"] = "ms-settings:autoplay",
			["native.settings.nearby-sharing"] = "ms-settings:crossdevice",
			["native.settings.usb-notifications"] = "ms-settings:usb",
			["native.settings.narrator"] = "ms-settings:easeofaccess-narrator",
			["native.settings.access-mouse"] = "ms-settings:easeofaccess-mouse",
			["native.settings.contrast"] = "ms-settings:easeofaccess-highcontrast",
			["native.settings.access-audio"] = "ms-settings:easeofaccess-audio",
			["native.settings.classic-sound"] = "control:Microsoft.Sound",
			["native.settings.typing"] = "ms-settings:typing",
			["native.settings.region"] = "ms-settings:regionformatting",
			["native.settings.regional-admin"] = "control:Microsoft.RegionAndLanguage/2",
			["native.settings.delivery"] = "ms-settings:delivery-optimization",
			["native.settings.update-advanced"] = "ms-settings:windowsupdate-options",
			["native.settings.update-optional"] = "ms-settings:windowsupdate-optionalupdates",
			["native.settings.update-restart"] = "ms-settings:windowsupdate-restartoptions",
			["native.settings.windows-security"] = "ms-settings:windowsdefender",
			["native.settings.device-encryption"] = "ms-settings:deviceencryption",
			["native.settings.recovery"] = "ms-settings:recovery",
			["native.settings.restore-control"] = "control:Microsoft.Recovery",
			["native.settings.troubleshoot"] = "ms-settings:troubleshoot",
			["native.settings.network"] = "ms-settings:network-status",
			["native.settings.network-advanced"] = "ms-settings:network-advancedsettings",
			["native.settings.mobile-hotspot"] = "ms-settings:network-mobilehotspot",
			["native.settings.remote-desktop"] = "ms-settings:remotedesktop",
			["native.settings.account-signin"] = "ms-settings:signinoptions",
			["native.settings.privacy-general"] = "ms-settings:privacy-general",
			["native.settings.app-location"] = "ms-settings:privacy-location",
			["native.settings.app-camera"] = "ms-settings:privacy-webcam",
			["native.settings.app-microphone"] = "ms-settings:privacy-microphone",
			["native.settings.app-account"] = "ms-settings:privacy-accountinfo",
			["native.settings.app-diagnostics"] = "ms-settings:privacy-appdiagnostics",
			["native.settings.online-speech"] = "ms-settings:privacy-speech",
			["native.settings.ink-personalization"] = "ms-settings:privacy-speechtyping",
			["native.settings.voice-activation"] = "ms-settings:privacy-voiceactivation",
			["native.settings.activity-history"] = "ms-settings:privacy-activityhistory",
			["native.settings.video-playback"] = "ms-settings:videoplayback",
			["native.settings.start-folders"] = "ms-settings:personalization-start-places",
			["native.settings.windows-insider"] = "ms-settings:windowsinsider-optin",
			["native.settings.copilot-key"] = "ms-settings:personalization-textinput-copilot-hardwarekey",
			["native.settings.developer-options"] = "ms-settings:developers",
			["native.settings.offline-maps"] = "ms-settings:maps"
		};
	}
}
