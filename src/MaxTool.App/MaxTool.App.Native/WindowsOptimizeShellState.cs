using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace MaxTool.App.Native;

internal static class WindowsOptimizeShellState
{
	internal struct ShellState
	{
		internal uint Flags;

		internal uint Reserved1;

		internal uint Reserved2;

		internal int SortParameter;

		internal int SortDirection;

		internal uint Version;

		internal uint Reserved3;

		internal uint ExtendedFlags;
	}

	internal interface IAccess
	{
		string? Block(bool thumbnails);

		void Transfer(ref ShellState state, uint selector, bool write);

		string ReadTipSize();

		bool WriteTipSize(string expected, string value);
	}

	private sealed record Rule(string Id, string Name, uint Selector, int Bit, bool Upper, bool Thumbnails, WindowsOptimizeCatalog.Choice[]? ChoiceOrder = null);

	private sealed class DesktopShell : IAccess
	{
		private const string Advanced = "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced";

		private const string ExplorerPolicy = "Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer";

		private const string Tip = "FolderContentsInfoTip";

		public string? Block(bool thumbnails)
		{
			if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 14393))
			{
				return "当前 Windows 版本未提供可核对的资源管理器设置。";
			}
			if (PolicyOn(Registry.CurrentUser, "NoFolderOptions") || PolicyOn(Registry.LocalMachine, "NoFolderOptions"))
			{
				return "组织策略不允许调整文件夹选项。";
			}
			if (thumbnails && (PolicyOn(Registry.CurrentUser, "DisableThumbnails") || PolicyOn(Registry.LocalMachine, "DisableThumbnails")))
			{
				return "组织策略管理缩略图，MaxTool 不会覆盖。";
			}
			return null;
		}

		private static bool PolicyOn(RegistryKey hive, string name)
		{
			using RegistryKey? registryKey = hive.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", writable: false);
			object? obj = registryKey?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
			return registryKey != null && obj != null && (!(obj is int) || (int)obj != 0 || registryKey.GetValueKind(name) != RegistryValueKind.DWord);
		}

		public void Transfer(ref ShellState state, uint selector, bool write)
		{
			SHGetSetSettings(ref state, selector, write);
		}

		public string ReadTipSize()
		{
			using RegistryKey? key = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", writable: false);
			return ReadTipSize(key);
		}

		private static string ReadTipSize(RegistryKey? key)
		{
			if (key == null)
			{
				throw new InvalidOperationException("当前账户没有可核实的资源管理器选项。");
			}
			object? value = key.GetValue("FolderContentsInfoTip", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
			if (value != null)
			{
				if (value is int num && (uint)num <= 1u && key.GetValueKind("FolderContentsInfoTip") == RegistryValueKind.DWord)
				{
					if (num != 1)
					{
						return "0";
					}
					return "1";
				}
				throw new InvalidOperationException("文件夹提示设置不是已知的 Windows 值。");
			}
			return "default";
		}

		public bool WriteTipSize(string expected, string value)
		{
			if (!ValidTip(expected) || !ValidTip(value) || Block(thumbnails: false) != null)
			{
				return false;
			}
			using RegistryKey? registryKey = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", writable: true);
			if (registryKey == null || ReadTipSize(registryKey) != expected)
			{
				return false;
			}
			if (value == "default")
			{
				registryKey.DeleteValue("FolderContentsInfoTip", throwOnMissingValue: false);
			}
			else
			{
				registryKey.SetValue("FolderContentsInfoTip", (value == "1") ? 1 : 0, RegistryValueKind.DWord);
			}
			return ReadTipSize(registryKey) == value;
		}

		[DllImport("shell32.dll", ExactSpelling = true)]
		[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
		private static extern void SHGetSetSettings(ref ShellState state, uint selector, [MarshalAs(UnmanagedType.Bool)] bool write);
	}

	private const string Default = "default";

	private const string FolderTipsId = "explorer.folder-tip-details";

	private static readonly WindowsOptimizeCatalog.Choice[] OnOff = new WindowsOptimizeCatalog.Choice[2]
	{
		new WindowsOptimizeCatalog.Choice("1", "显示"),
		new WindowsOptimizeCatalog.Choice("0", "隐藏")
	};

	private static readonly WindowsOptimizeCatalog.Choice[] TipModes = new WindowsOptimizeCatalog.Choice[3]
	{
		new WindowsOptimizeCatalog.Choice("default", "跟随系统默认"),
		new WindowsOptimizeCatalog.Choice("1", "显示大小"),
		new WindowsOptimizeCatalog.Choice("0", "不显示大小")
	};

	private static readonly Rule[] Rules = new Rule[10]
	{
		new Rule("explorer.file-icon-on-thumbnail", "在缩略图上显示文件类型图标", 33554432u, 5, Upper: true, Thumbnails: true),
		new Rule("explorer.folder-thumbnails", "资源管理器显示缩略图", 16777216u, 4, Upper: true, Thumbnails: true, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("0", "显示缩略图"),
			new WindowsOptimizeCatalog.Choice("1", "只显示图标")
		}),
		new Rule("explorer.show-file-ext", "显示已知文件类型的扩展名", 2u, 1, Upper: false, Thumbnails: false),
		new Rule("explorer.show-hidden-items", "显示隐藏的文件和文件夹", 1u, 0, Upper: false, Thumbnails: false),
		new Rule("explorer.show-protected-items", "显示受保护的系统文件", 262144u, 15, Upper: false, Thumbnails: false),
		new Rule("explorer.open-folders-separately", "在独立进程打开文件夹窗口", 524288u, 0, Upper: true, Thumbnails: false, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("1", "独立进程"),
			new WindowsOptimizeCatalog.Choice("0", "按普通方式")
		}),
		new Rule("explorer.file-popups", "显示文件和文件夹的悬停说明", 8192u, 11, Upper: false, Thumbnails: false),
		new Rule("explorer.color-compressed-files", "用颜色区分 NTFS 加密或压缩项目", 8u, 4, Upper: false, Thumbnails: false),
		new Rule("explorer.show-status-bar", "显示资源管理器状态栏", 67108864u, 6, Upper: true, Thumbnails: false),
		new Rule("explorer.select-checkboxes", "用复选框选择文件", 8388608u, 3, Upper: true, Thumbnails: false, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("1", "使用"),
			new WindowsOptimizeCatalog.Choice("0", "不使用")
		})
	};

	private static readonly IAccess Native = new DesktopShell();

	internal static IEnumerable<WindowsOptimizeCatalog.Setting> CreateRows()
	{
		yield return new WindowsOptimizeCatalog.Setting("explorer.folder-tip-details", "在文件夹提示中显示大小", WindowsOptimizeCatalog.Argument.ShellView, 0u, 0u, TipModes);
		yield return Row(Rules[0]);
		yield return Row(Rules[1]);
	}

	internal static IEnumerable<WindowsOptimizeCatalog.Setting> CreateNavigationRows()
	{
		return Rules.Skip(2).Select(Row);
	}

	private static WindowsOptimizeCatalog.Setting Row(Rule rule)
	{
		return new WindowsOptimizeCatalog.Setting(rule.Id, rule.Name, WindowsOptimizeCatalog.Argument.ShellView, rule.Selector, rule.Selector, rule.ChoiceOrder ?? OnOff);
	}

	internal static PreferenceReading Read(WindowsOptimizeCatalog.Setting setting, IAccess? access = null)
	{
		IAccess access2 = access ?? Native;
		if (IsFolderTips(setting))
		{
			return new PreferenceReading(CheckedTip(access2.ReadTipSize()), TipModes, access2.Block(thumbnails: false), "当前 Windows 用户");
		}
		Rule rule = Find(setting);
		return new PreferenceReading(ReadBit(rule, access2), rule.ChoiceOrder ?? OnOff, access2.Block(rule.Thumbnails), "当前 Windows 用户");
	}

	internal static bool Request(WindowsOptimizeCatalog.Setting setting, string expected, string value, IAccess? access = null)
	{
		IAccess access2 = access ?? Native;
		if (IsFolderTips(setting))
		{
			if (ValidTip(expected) && ValidTip(value) && access2.Block(thumbnails: false) == null && access2.WriteTipSize(expected, value))
			{
				return CheckedTip(access2.ReadTipSize()) == value;
			}
			return false;
		}
		Rule rule = Find(setting);
		if (!Binary(expected) || !Binary(value) || access2.Block(rule.Thumbnails) != null || ReadBit(rule, access2) != expected || access2.Block(rule.Thumbnails) != null)
		{
			return false;
		}
		ShellState s = default(ShellState);
		SetBit(ref s, rule, value == "1");
		access2.Transfer(ref s, rule.Selector, write: true);
		if (ReadBit(rule, access2) == value)
		{
			return access2.Block(rule.Thumbnails) == null;
		}
		return false;
	}

	private static bool ValidTip(string mode)
	{
		if (!(mode == "default"))
		{
			return Binary(mode);
		}
		return true;
	}

	private static bool Binary(string mode)
	{
		if (mode == "0" || mode == "1")
		{
			return true;
		}
		return false;
	}

	private static string CheckedTip(string mode)
	{
		if (!ValidTip(mode))
		{
			throw new InvalidOperationException("无法核实文件夹提示的原值。");
		}
		return mode;
	}

	private static bool IsFolderTips(WindowsOptimizeCatalog.Setting s)
	{
		if (s.Kind == WindowsOptimizeCatalog.Argument.ShellView && s.Id == "explorer.folder-tip-details" && s.Get == 0)
		{
			return s.Set == 0;
		}
		return false;
	}

	private static Rule Find(WindowsOptimizeCatalog.Setting s)
	{
		WindowsOptimizeCatalog.Setting s2 = s;
		if (s2.Kind == WindowsOptimizeCatalog.Argument.ShellView)
		{
			Rule? rule = Rules.FirstOrDefault((Rule r) => r.Id == s2.Id && r.Selector == s2.Get && r.Selector == s2.Set);
			if ((object?)rule != null)
			{
				return rule;
			}
		}
		throw new InvalidOperationException("未知的资源管理器偏好。");
	}

	private static string ReadBit(Rule rule, IAccess api)
	{
		ShellState state = default(ShellState);
		ShellState s = default(ShellState);
		SetBit(ref s, rule, value: true);
		api.Transfer(ref state, rule.Selector, write: false);
		api.Transfer(ref s, rule.Selector, write: false);
		bool bit = GetBit(state, rule);
		bool bit2 = GetBit(s, rule);
		if (bit != bit2)
		{
			throw new InvalidOperationException("Windows 未提供稳定的资源管理器设置读回。");
		}
		if (!bit)
		{
			return "0";
		}
		return "1";
	}

	private static bool GetBit(ShellState s, Rule r)
	{
		return ((r.Upper ? s.ExtendedFlags : s.Flags) & (uint)(1 << r.Bit)) != 0;
	}

	private static void SetBit(ref ShellState s, Rule r, bool value)
	{
		ref uint reference = ref r.Upper ? ref s.ExtendedFlags : ref s.Flags;
		uint num = (uint)(1 << r.Bit);
		reference = (value ? (reference | num) : (reference & ~num));
	}
}
