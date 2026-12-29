using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security;
using System.Text;
using Microsoft.Win32;

namespace MaxTool.App.Native;

internal static class WindowsOptimizeUserAppearance
{
	internal sealed record Rule(string Id, string Name, string Key, string Field, int BeforeBuild = 0, bool TrackApps = false, bool Suggestions = false, int SinceBuild = 0, WindowsOptimizeCatalog.Choice[]? Options = null, (string Path, string Field)[]? Guards = null, bool Batch2 = false, bool StartRollout = false, string? SecondKey = null, string? B03Note = null, bool Batch5 = false, bool ExistingForBatch5 = false, string[]? ExtraFields = null, bool CreateKeyIfMissing = false)
	{
		internal WindowsOptimizeCatalog.Choice[] Choices => Options ?? WindowsOptimizeCatalog.Toggle;

		[CompilerGenerated]
		private bool PrintMembers(StringBuilder builder)
		{
			RuntimeHelpers.EnsureSufficientExecutionStack();
			builder.Append("Id = ");
			builder.Append((object?)Id);
			builder.Append(", Name = ");
			builder.Append((object?)Name);
			builder.Append(", Key = ");
			builder.Append((object?)Key);
			builder.Append(", Field = ");
			builder.Append((object?)Field);
			builder.Append(", BeforeBuild = ");
			builder.Append(BeforeBuild.ToString());
			builder.Append(", TrackApps = ");
			builder.Append(TrackApps.ToString());
			builder.Append(", Suggestions = ");
			builder.Append(Suggestions.ToString());
			builder.Append(", SinceBuild = ");
			builder.Append(SinceBuild.ToString());
			builder.Append(", Options = ");
			builder.Append(Options);
			builder.Append(", Guards = ");
			builder.Append(Guards);
			builder.Append(", Batch2 = ");
			builder.Append(Batch2.ToString());
			builder.Append(", StartRollout = ");
			builder.Append(StartRollout.ToString());
			builder.Append(", SecondKey = ");
			builder.Append((object?)SecondKey);
			builder.Append(", B03Note = ");
			builder.Append((object?)B03Note);
			builder.Append(", Batch5 = ");
			builder.Append(Batch5.ToString());
			builder.Append(", ExistingForBatch5 = ");
			builder.Append(ExistingForBatch5.ToString());
			builder.Append(", ExtraFields = ");
			builder.Append(ExtraFields);
			builder.Append(", CreateKeyIfMissing = ");
			builder.Append(CreateKeyIfMissing.ToString());
			return true;
		}
	}

	internal interface IAppearanceApi
	{
		string? IsBlocked(Rule rule);

		string ReadField(Rule rule);

		bool CompareAndWrite(Rule rule, string expected, string target);
	}

	private sealed class CurrentUser : IAppearanceApi
	{
		public string? IsBlocked(Rule rule)
		{
			Rule rule2 = rule;
			if (!OperatingSystem.IsWindowsVersionAtLeast(10) || !IsVersionSupported(rule2, Environment.OSVersion.Version.Build))
			{
				return "此设置只在已识别的 Windows 版本提供。";
			}
			if (rule2.Batch2 && !WindowsOptimizeUserAppearanceBatch2.CompatibleNow(rule2))
			{
				return "未在此 Windows 版本或维护修订启用该兼容槽，未写入。";
			}
			if (rule2.Batch5 && !WindowsOptimizeUserAppearanceBatch5.WindowsClient())
			{
				return "未在此 Windows 客户端版本启用该旧兼容设置。";
			}
			if (rule2.B03Note != null)
			{
				using RegistryKey? registryKey = Registry.LocalMachine.OpenSubKey("SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion");
				if (!(registryKey?.GetValue("InstallationType") is string text) || text != "Client")
				{
					return "只在已核对的 Windows 客户端提供此兼容偏好。";
				}
			}
			RegistryKey[] array = new RegistryKey[2]
			{
				Registry.CurrentUser,
				Registry.LocalMachine
			};
			int num = 0;
			while (num < array.Length)
			{
				RegistryKey root = array[num];
				if ((!(rule2.Key == "Software\\Microsoft\\Windows\\DWM") || !Managed(root, "Software\\Policies\\Microsoft\\Windows\\DWM", "DisallowPeek")) && (!rule2.TrackApps || !Managed(root, "Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "NoInstrumentation", "NoStartMenuMFUprogramsList", "NoRecentDocsHistory")) && (!rule2.Suggestions || !Managed(root, "Software\\Policies\\Microsoft\\Windows\\CloudContent", "DisableWindowsConsumerFeatures", "DisableSoftLanding")))
				{
					(string, string)[]? guards = rule2.Guards;
					if (guards == null || !guards.Any(((string Path, string Field) guard) => Managed(root, guard.Path, guard.Field) || Managed(root, guard.Path, rule2.Field)))
					{
						num++;
						continue;
					}
				}
				return "检测到相应的 Windows 管理策略，不覆盖。";
			}
			return null;
		}

		public string ReadField(Rule rule)
		{
			return ReadAtRoot(Registry.CurrentUser, rule);
		}

		public bool CompareAndWrite(Rule rule, string expected, string target)
		{
			Rule rule2 = rule;
			if (IsBlocked(rule2) == null)
			{
				return WriteAtRoot(Registry.CurrentUser, rule2, expected, target, () => IsBlocked(rule2) == null);
			}
			return false;
		}
	}

	private const string DesktopIcons = "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\HideDesktopIcons\\";

	private const string CurrentIconPanel = "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\HideDesktopIcons\\NewStartPanel";

	private const string ClassicIconPanel = "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\HideDesktopIcons\\ClassicStartMenu";

	private const string NonEnumPolicy = "Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\NonEnum";

	private const string SystemPolicy = "Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\System";

	private const string SearchSettings = "Software\\Microsoft\\Windows\\CurrentVersion\\SearchSettings";

	private const string SearchPolicy = "Software\\Policies\\Microsoft\\Windows\\Windows Search";

	private const string ClassicNotepad = "Software\\Microsoft\\Notepad";

	internal const string Unset = "unset";

	private const string Advanced = "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced";

	private const string Dwm = "Software\\Microsoft\\Windows\\DWM";

	private const string Delivery = "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager";

	private const string ExplorerPolicy = "Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer";

	private const string DwmPolicy = "Software\\Policies\\Microsoft\\Windows\\DWM";

	private const string CloudPolicy = "Software\\Policies\\Microsoft\\Windows\\CloudContent";

	private const string Desktop = "Control Panel\\Desktop";

	private const string GameBar = "Software\\Microsoft\\GameBar";

	private const string Cloud = "Software\\Microsoft\\Windows\\CurrentVersion\\CDP";

	private const string StartupToast = "Software\\Microsoft\\Windows\\CurrentVersion\\Notifications\\Settings\\Windows.SystemToast.StartupApp";

	private const string TaskbarDeveloper = "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\\TaskbarDeveloperSettings";

	private const string BarPolicy = "Software\\Policies\\Microsoft\\Windows\\GameDVR";

	private const string PushPolicy = "Software\\Policies\\Microsoft\\Windows\\CurrentVersion\\PushNotifications";

	private const string ModernExplorerPolicy = "Software\\Policies\\Microsoft\\Windows\\Explorer";

	private const string PersonalizationPolicy = "Software\\Policies\\Microsoft\\Windows\\Personalization";

	private static readonly Rule[] Rules;

	private static readonly IAppearanceApi Windows;

	private const string OneNoteOther = "Software\\Microsoft\\Office\\16.0\\OneNote\\Options\\Other";

	private static Rule[] B03Rules()
	{
		return new Rule[10]
		{
			DesktopIcon("desktop.icon.this-pc", "桌面显示「此电脑」", "{20D04FE0-3AEA-1069-A2D8-08002B30309D}"),
			DesktopIcon("desktop.icon.recycle-bin", "桌面显示「回收站」", "{645FF040-5081-101B-9F08-00AA002F954E}"),
			DesktopIcon("desktop.icon.users-files", "桌面显示「用户文件」", "{59031A47-3F72-44A7-89C5-5595FE6B30EE}"),
			DesktopIcon("desktop.icon.control-panel", "桌面显示「控制面板」", "{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}"),
			DesktopIcon("desktop.icon.network", "桌面显示「网络」", "{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}"),
			new Rule("start.shutdown-default", "关闭 Windows 对话框的默认选项", "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "Start_PowerButtonAction", 0, TrackApps: false, Suggestions: false, 22621, new WindowsOptimizeCatalog.Choice[5]
			{
				new WindowsOptimizeCatalog.Choice("2", "关机"),
				new WindowsOptimizeCatalog.Choice("4", "重启"),
				new WindowsOptimizeCatalog.Choice("16", "睡眠"),
				new WindowsOptimizeCatalog.Choice("1", "注销"),
				new WindowsOptimizeCatalog.Choice("256", "切换用户")
			}, new(string, string)[8]
			{
				("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "NoClose"),
				("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "NoLogoff"),
				("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "StartMenuLogOff"),
				("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "PowerButtonAction"),
				("Software\\Policies\\Microsoft\\Windows\\Explorer", "HidePowerOptions"),
				("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\System", "HideFastUserSwitching"),
				("Software\\Policies\\Microsoft\\Windows\\Explorer", "HideUserTile"),
				("Software\\Policies\\Microsoft\\Windows\\Explorer", "HideSwitchAccount")
			}, Batch2: false, StartRollout: false, null, "只保存对话框的预选项，不调用关机、重启、睡眠或注销。"),
			new Rule("alerts.windows-tips-legacy", "Windows 提示旧版兼容偏好", "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "SoftLandingEnabled", 0, TrackApps: false, Suggestions: false, 22621, null, new(string, string)[3]
			{
				("Software\\Policies\\Microsoft\\Windows\\CloudContent", "DisableSoftLanding"),
				("Software\\Policies\\Microsoft\\Windows\\CloudContent", "DisableWindowsConsumerFeatures"),
				("Software\\Policies\\Microsoft\\Windows\\CloudContent", "DisableWindowsSpotlightFeatures")
			}, Batch2: false, StartRollout: false, null, "只保存旧版功能提示偏好；不改其他通知、诊断或隐私授权。"),
			new Rule("privacy.store-search-suggestions-legacy", "商店搜索建议旧版兼容偏好", "Software\\Microsoft\\Windows\\CurrentVersion\\SearchSettings", "IsStoreSuggestionsEnabled", 0, TrackApps: false, Suggestions: false, 22621, null, new(string, string)[3]
			{
				("Software\\Policies\\Microsoft\\Windows\\Windows Search", "DisableStoreSuggestions"),
				("Software\\Policies\\Microsoft\\Windows\\Windows Search", "DisableWebSearch"),
				("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "DisableSearchBoxSuggestions")
			}, Batch2: false, StartRollout: false, null, "只保存旧版商店应用建议偏好，不改网页搜索、索引或联网权限。"),
			new Rule("notepad.classic.word-wrap", "经典记事本自动换行", "Software\\Microsoft\\Notepad", "fWrap", 22000, TrackApps: false, Suggestions: false, 19041, null, null, Batch2: false, StartRollout: false, null, "仅为经典记事本保存显示偏好；不改变 Microsoft Store 版、文件关联或文本。"),
			new Rule("notepad.classic.status-bar", "经典记事本显示状态栏", "Software\\Microsoft\\Notepad", "StatusBar", 22000, TrackApps: false, Suggestions: false, 19041, null, null, Batch2: false, StartRollout: false, null, "仅为经典记事本保存显示偏好；不改变 Microsoft Store 版、文件关联或文本。")
		};
	}

	private static Rule DesktopIcon(string id, string name, string value)
	{
		return new Rule(id, name, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\HideDesktopIcons\\NewStartPanel", value, 0, TrackApps: false, Suggestions: false, 22621, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("0|0", "显示"),
			new WindowsOptimizeCatalog.Choice("1|1", "隐藏")
		}, new(string, string)[4]
		{
			("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "NoDesktop"),
			("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "NoChangingDesktopIcons"),
			("Software\\Policies\\Microsoft\\Windows\\Explorer", "NoChangingDesktopIcons"),
			("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\NonEnum", value)
		}, Batch2: false, StartRollout: false, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\HideDesktopIcons\\ClassicStartMenu", "只保存内置图标的两个可见性偏好，不创建快捷方式或重启资源管理器。");
	}

	private static bool B03Build(Rule rule, int build)
	{
		if (rule.SecondKey != null || rule.BeforeBuild == 0)
		{
			switch (build)
			{
			case 22621:
			case 22631:
			case 26100:
			case 26200:
			case 26300:
				return true;
			default:
				return false;
			}
		}
		if (build >= 19041)
		{
			return build <= 19045;
		}
		return false;
	}

	private static bool SlotValue(string value)
	{
		switch (value)
		{
		case "0":
		case "1":
		case "unset":
			return true;
		default:
			return false;
		}
	}

	private const string MissingClassicKey = "missing_key";

	internal static bool IsPairSetting(WindowsOptimizeCatalog.Setting setting) =>
		setting.Kind == WindowsOptimizeCatalog.Argument.UserAppearance && Definition(setting).SecondKey != null;

	internal static bool IsSingleSlotTarget(WindowsOptimizeCatalog.Setting setting, string value) =>
		IsPairSetting(setting) && PairValue(value, out string first, out string second) &&
		second == MissingClassicKey && (first == "0" || first == "1");

	internal static bool TryPortablePair(WindowsOptimizeCatalog.Setting setting, string raw, out string encoded)
	{
		encoded = "";
		if (!IsSingleSlotTarget(setting, raw) || !PairValue(raw, out string first, out _)) return false;
		encoded = first + "|" + first;
		return true;
	}

	internal static string ResolvePortablePair(WindowsOptimizeCatalog.Setting setting, string raw, string encoded)
	{
		if (IsPairSetting(setting) && PairValue(raw, out _, out string second) &&
			second == MissingClassicKey && (encoded == "0|0" || encoded == "1|1"))
			return encoded.Substring(0, 1) + "|" + MissingClassicKey;
		return encoded;
	}

	internal static bool SameScope(WindowsOptimizeCatalog.Setting setting, string a, string b)
	{
		if (!IsPairSetting(setting)) return true;
		return PairValue(a, out _, out string x) && PairValue(b, out _, out string y) &&
			(x == MissingClassicKey) == (y == MissingClassicKey);
	}

	// Older receipts copied the first value into an absent second key. An unequal
	// prior proves both keys existed; equal legacy values alone prove nothing.
	internal static bool HasPairTopologyProof(WindowsOptimizeCatalog.Setting setting, PreferenceReceipt claim)
	{
		if (!IsPairSetting(setting)) return true;
		return claim.PairTopologyBound == true ||
			(PairValue(claim.Prior, out string first, out string second) &&
			 (second == MissingClassicKey || first != second));
	}

	private static bool PairValue(string value, out string first, out string second)
	{
		first = (second = "");
		int length = value.Length;
		if (length < 3 || length > 17)
		{
			return false;
		}
		int num = value.IndexOf('|');
		if (num <= 0 || num >= value.Length - 1)
		{
			return false;
		}
		first = value.Substring(0, num);
		length = num + 1;
		second = value.Substring(length, value.Length - length);
		if (SlotValue(first))
		{
			return SlotValue(second) || second == MissingClassicKey;
		}
		return false;
	}

	internal static string? DescribePair(WindowsOptimizeCatalog.Setting setting, string value)
	{
		if (Definition(setting).SecondKey == null || !PairValue(value, out string first, out string second))
		{
			return null;
		}
		return "新版：" + Label(first) + "；经典：" + Label(second);
		static string Label(string slot)
		{
			if (slot == MissingClassicKey) return "经典键不存在（不创建）";
			if (!(slot == "unset"))
			{
				if (!(slot == "0"))
				{
					return "隐藏";
				}
				return "显示";
			}
			return "未显式设置";
		}
	}

	private static string ReadPair(RegistryKey root, Rule rule)
	{
		using RegistryKey? registryKey = root.OpenSubKey(rule.Key, writable: false);
		if (registryKey == null)
		{
			throw new InvalidOperationException("当前账户缺少桌面图标设置位置，不创建注册表键。");
		}
		string text = DefinedValue(registryKey, rule);
		using RegistryKey? registryKey2 = root.OpenSubKey(rule.SecondKey ?? throw new InvalidOperationException("Missing secondary key."), writable: false);
		if (registryKey2 == null)
		{
			return text + "|" + MissingClassicKey;
		}
		return text + "|" + DefinedValue(registryKey2, rule);
	}

	private static void WriteField(RegistryKey key, Rule rule, string target)
	{
		if (target == "unset")
		{
			key.DeleteValue(rule.Field, throwOnMissingValue: true);
		}
		else
		{
			key.SetValue(rule.Field, (int)uint.Parse(target, CultureInfo.InvariantCulture), RegistryValueKind.DWord);
		}
	}

	private static bool WritePair(RegistryKey root, Rule rule, string expected, string target, Func<bool> allowed)
	{
		Rule rule2 = rule;
		using RegistryKey? registryKey = root.OpenSubKey(rule2.Key, writable: true);
		if (registryKey == null)
		{
			return false;
		}
		using RegistryKey? registryKey2 = root.OpenSubKey(rule2.SecondKey ?? throw new InvalidOperationException("Missing secondary key."), writable: true);
		if (!PairValue(expected, out string first, out string second) ||
			!PairValue(target, out string first2, out string second2) ||
			(second == MissingClassicKey) != (second2 == MissingClassicKey))
			return false;
		if (registryKey2 == null)
		{
			if (second != MissingClassicKey || first == first2) return false;
			bool changed = false, success = false;
			bool ClassicStillAbsent()
			{
				using RegistryKey? probe = root.OpenSubKey(rule2.SecondKey, writable: false);
				return probe == null;
			}
			try
			{
				if (!allowed() || !ClassicStillAbsent() || DefinedValue(registryKey, rule2) != first) return false;
				// Record the intent before writing; a throwing write may still have changed the value.
				changed = true;
				WriteField(registryKey, rule2, first2);
				success = allowed() && ClassicStillAbsent() && DefinedValue(registryKey, rule2) == first2;
				return success;
			}
			catch (Exception ex) when (B03RegistryFailure(ex)) { return false; }
			finally
			{
				if (changed && !success)
				{
					try
					{
						if (allowed() && DefinedValue(registryKey, rule2) == first2) WriteField(registryKey, rule2, first);
					}
					catch (Exception ex) when (B03RegistryFailure(ex)) { }
				}
			}
		}
		if (second == MissingClassicKey) return false; // a newly created key is not part of the old claim
		RegistryKey[] slots = new RegistryKey[2] { registryKey, registryKey2 };
		return RunPair(expected, target, (int i) => DefinedValue(slots[i], rule2), delegate(int i, string val)
		{
			WriteField(slots[i], rule2, val);
		}, allowed);
	}

	internal static bool RunPair(string expected, string target, Func<int, string> read, Action<int, string> write, Func<bool> allowed)
	{
		if (!PairValue(expected, out string first, out string second) || !PairValue(target, out string first2, out string second2) || expected == target)
		{
			return false;
		}
		if (second == MissingClassicKey || second2 == MissingClassicKey) return false;
		string[] array = new string[2] { first, second };
		string[] array2 = new string[2] { first2, second2 };
		bool[] array3 = new bool[2];
		bool flag = false;
		try
		{
			if (!allowed() || read(0) != array[0] || read(1) != array[1])
			{
				return false;
			}
			for (int i = 0; i < 2; i++)
			{
				if (!allowed() || read(0) != (array3[0] ? array2[0] : array[0]) || read(1) != array[1])
				{
					return false;
				}
				if (!(array[i] == array2[i]))
				{
					write(i, array2[i]);
					array3[i] = true;
					if (read(i) != array2[i])
					{
						return false;
					}
				}
			}
			flag = allowed() && read(0) == array2[0] && read(1) == array2[1];
			return flag;
		}
		catch (Exception ex) when (B03RegistryFailure(ex))
		{
			return false;
		}
		finally
		{
			if (!flag)
			{
				for (int num = 1; num >= 0; num--)
				{
					if (array3[num])
					{
						try
						{
							if (allowed() && read(num) == array2[num])
							{
								write(num, array[num]);
								read(num);
							}
						}
						catch (Exception ex2) when (B03RegistryFailure(ex2))
						{
						}
					}
				}
			}
		}
	}

	private static bool B03RegistryFailure(Exception ex)
	{
		if (ex is InvalidOperationException || ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException)
		{
			return true;
		}
		return false;
	}

	internal static IEnumerable<WindowsOptimizeCatalog.Setting> CreateRows()
	{
		return Rules.Select((Rule rule) => new WindowsOptimizeCatalog.Setting(rule.Id, rule.Name, WindowsOptimizeCatalog.Argument.UserAppearance, 0u, 0u, rule.Choices));
	}

	internal static bool GuardLegacy(string path, string value, out string id)
	{
		string path2 = path;
		string value2 = value;
		if (path2.StartsWith("HKEY_CURRENT_USER\\", StringComparison.OrdinalIgnoreCase))
		{
			string text = path2;
			int length = "HKEY_CURRENT_USER\\".Length;
			path2 = text.Substring(length, text.Length - length);
		}
		id = Rules.FirstOrDefault((Rule r) => (path2.Equals(r.Key, StringComparison.OrdinalIgnoreCase) || path2.Equals(r.SecondKey, StringComparison.OrdinalIgnoreCase)) && (value2.Equals(r.Field, StringComparison.OrdinalIgnoreCase) || (r.ExtraFields?.Any((string f) => value2.Equals(f, StringComparison.OrdinalIgnoreCase)) ?? false)))?.Id ?? "";
		return id.Length != 0;
	}

	internal static PreferenceReading Read(WindowsOptimizeCatalog.Setting setting, IAppearanceApi? testApi = null)
	{
		Rule rule = Definition(setting);
		IAppearanceApi appearanceApi = testApi ?? Windows;
		string? text = appearanceApi.IsBlocked(rule);
		if (text != null)
		{
			return new PreferenceReading("", Array.Empty<WindowsOptimizeCatalog.Choice>(), text);
		}
		string text2 = appearanceApi.ReadField(rule);
		if (text2 == "missing_key")
		{
			return new PreferenceReading("", Array.Empty<WindowsOptimizeCatalog.Choice>(), "当前系统未安装对应组件或未提供此设置。");
		}
		if (rule.StartRollout && text2 == "unset")
		{
			return new PreferenceReading("unset", Array.Empty<WindowsOptimizeCatalog.Choice>(), "当前账户未提供此兼容字段，无法确证开始菜单功能已启用；未写入。");
		}
		if (rule.ExistingForBatch5 && text2 == "unset")
		{
			return new PreferenceReading("unset", Array.Empty<WindowsOptimizeCatalog.Choice>(), "当前账户未提供此旧字段，不会新建设置。");
		}
		string scope = ((rule.Batch2 || rule.Batch5) ? "当前 Windows 用户；仅核实存储读回，Windows 界面实际采用未确认" : ((rule.B03Note != null) ? ("当前 Windows 用户；读回存储值，不保证系统组件已采用。" + rule.B03Note) : "当前 Windows 用户；只读回设置值，必要时重新登录确认外观"));
		if (!LegalOriginal(rule, text2))
		{
			return new PreferenceReading("", Array.Empty<WindowsOptimizeCatalog.Choice>(), "当前设置的数据类型或值不是已核对的格式，不会改写。");
		}
		var choices = setting.Choices;
		if (rule.SecondKey != null && PairValue(text2, out _, out string classic) && classic == MissingClassicKey)
			choices = setting.Choices.Select(c => new WindowsOptimizeCatalog.Choice(
				ResolvePortablePair(setting, text2, c.Value), c.Label)).ToArray();
		return new PreferenceReading(text2, choices, null, scope);
	}

	internal static bool Request(WindowsOptimizeCatalog.Setting setting, string expected, string target, IAppearanceApi? testApi = null)
	{
		Rule rule = Definition(setting);
		IAppearanceApi appearanceApi = testApi ?? Windows;
		if (((!rule.StartRollout && !rule.ExistingForBatch5) || !(expected == "unset")) && LegalOriginal(rule, expected) && LegalOriginal(rule, target) && expected != target && appearanceApi.IsBlocked(rule) == null && appearanceApi.CompareAndWrite(rule, expected, target))
		{
			return appearanceApi.ReadField(rule) == target;
		}
		return false;
	}

	internal static bool LegalOriginal(Rule rule, string value)
	{
		if (rule.ExtraFields == null)
		{
			if (rule.SecondKey == null)
			{
				return LegalScalar(rule, value);
			}
			string first;
			string second;
			return PairValue(value, out first, out second);
		}
		string[] slots;
		return MultiValue(1 + rule.ExtraFields.Length, value, out slots);
	}

	private static bool LegalScalar(Rule rule, string value)
	{
		if (rule.Id == "start.shutdown-default")
		{
			switch (value)
			{
			case "unset":
			case "1":
			case "2":
			case "4":
			case "16":
			case "256":
				return true;
			default:
				return false;
			}
		}
		if (rule.Id == "privacy.ads-promotional-master")
		{
			bool result;
			switch (value)
			{
			case "0":
			case "1":
			case "2":
				result = true;
				break;
			default:
				result = false;
				break;
			}
			return result;
		}
		bool flag;
		switch (value)
		{
		case "0":
		case "1":
		case "unset":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		uint result2;
		return flag || WindowsOptimizeUserAppearanceBatch7.ExtraOriginal(rule, value) || (rule.Batch2 ? WindowsOptimizeUserAppearanceBatch2.ExtraOriginal(rule, value) : (rule.Batch5 ? WindowsOptimizeUserAppearanceBatch5.ExtraOriginal(rule, value) : (uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result2) && WindowsOptimizeCatalog.Number(result2) == value && (rule.Id == "taskbar.thumbnail-hover-delay" || (rule.Id == "desktop.wallpaper-import-quality" && result2 <= 100)))));
	}

	internal static bool IsVersionSupported(Rule rule, int build)
	{
		if (rule.B03Note == null)
		{
			if (build >= Math.Max(14393, rule.SinceBuild))
			{
				if (rule.BeforeBuild != 0)
				{
					return build < rule.BeforeBuild;
				}
				return true;
			}
			return false;
		}
		return B03Build(rule, build);
	}

	internal static bool IsSelect(WindowsOptimizeCatalog.Setting setting)
	{
		Rule rule = Definition(setting);
		if ((object)rule != null && (rule.Options != null || rule.B03Note != null))
		{
			return true;
		}
		return false;
	}

	internal static Rule Definition(WindowsOptimizeCatalog.Setting setting)
	{
		WindowsOptimizeCatalog.Setting setting2 = setting;
		return Rules.FirstOrDefault((Rule r) => r.Id == setting2.Id && setting2.Kind == WindowsOptimizeCatalog.Argument.UserAppearance) ?? throw new InvalidOperationException("未识别此 Windows 外观项。");
	}

	private static bool Managed(RegistryKey hive, string path, params string[] fields)
	{
		RegistryKey? key = hive.OpenSubKey(path, writable: false);
		try
		{
			if (key == null)
			{
				return false;
			}
			return fields.Any((string f) => key.GetValue(f, null, RegistryValueOptions.DoNotExpandEnvironmentNames) != null);
		}
		finally
		{
			if (key != null)
			{
				((IDisposable)key).Dispose();
			}
		}
	}

	internal static Rule FixtureCopy(Rule rule)
	{
		int num = rule.Key.LastIndexOf('\\');
		if (num < 0)
		{
			throw new InvalidOperationException();
		}
		string text = rule.Key.Substring(0, num + 1);
		string key = rule.Key;
		int num2 = num + 1;
		return rule with
		{
			Key = text + "Probe" + key.Substring(num2, key.Length - num2)
		};
	}

	private static bool KnownRule(Rule rule)
	{
		Rule rule2 = rule;
		return Rules.Any(delegate(Rule approved)
		{
			if ((object)approved == rule2)
			{
				return true;
			}
			if (approved.Id == rule2.Id && approved.Field == rule2.Field && rule2.SecondKey == approved.SecondKey)
			{
				bool flag;
				if (approved.ExtraFields != null)
				{
					if (rule2.ExtraFields == null)
					{
						goto IL_00b2;
					}
					flag = approved.ExtraFields.SequenceEqual(rule2.ExtraFields);
				}
				else
				{
					flag = rule2.ExtraFields == null;
				}
				if (flag)
				{
					return rule2.Key == FixtureCopy(approved).Key;
				}
			}
			goto IL_00b2;
			IL_00b2:
			return false;
		});
	}

	internal static string ReadAtRoot(RegistryKey root, Rule rule)
	{
		if (!KnownRule(rule))
		{
			throw new InvalidOperationException();
		}
		if (rule.ExtraFields != null)
		{
			return ReadMulti(root, rule);
		}
		if (rule.SecondKey != null)
		{
			return ReadPair(root, rule);
		}
		using RegistryKey? registryKey = root.OpenSubKey(rule.Key, writable: false);
		if (registryKey == null)
		{
			return rule.CreateKeyIfMissing ? "unset" : "missing_key";
		}
		return DefinedValue(registryKey, rule);
	}

	internal static bool WriteAtRoot(RegistryKey root, Rule rule, string expected, string target, Func<bool>? permitted = null)
	{
		if (!KnownRule(rule) || !LegalOriginal(rule, expected) || !LegalOriginal(rule, target) || expected == target)
		{
			return false;
		}
		Func<bool> func = permitted ?? ((Func<bool>)(() => true));
		if (!func())
		{
			return false;
		}
		if (rule.ExtraFields != null)
		{
			return WriteMulti(root, rule, expected, target, func);
		}
		if (rule.SecondKey != null)
		{
			return WritePair(root, rule, expected, target, func);
		}
		using RegistryKey? registryKey = root.OpenSubKey(rule.Key, writable: true) ?? ((rule.CreateKeyIfMissing && target != "unset") ? root.CreateSubKey(rule.Key, writable: true) : null);
		if (registryKey == null)
		{
			return rule.CreateKeyIfMissing && expected == "unset" && target == "unset";
		}
		if (DefinedValue(registryKey, rule) != expected)
		{
			return false;
		}
		if (rule.B03Note == null)
		{
			WriteField(registryKey, rule, target);
			return DefinedValue(registryKey, rule) == target;
		}
		bool flag = false;
		bool flag2 = false;
		try
		{
			if (!func() || DefinedValue(registryKey, rule) != expected)
			{
				return false;
			}
			WriteField(registryKey, rule, target);
			flag = true;
			flag2 = func() && DefinedValue(registryKey, rule) == target;
			return flag2;
		}
		catch (Exception ex) when (B03RegistryFailure(ex))
		{
			return false;
		}
		finally
		{
			if (flag && !flag2)
			{
				try
				{
					if (func() && DefinedValue(registryKey, rule) == target)
					{
						WriteField(registryKey, rule, expected);
						DefinedValue(registryKey, rule);
					}
				}
				catch (Exception ex2) when (B03RegistryFailure(ex2))
				{
				}
			}
		}
	}

	private static string DefinedValue(RegistryKey? key, Rule rule)
	{
		return DefinedValue(key, rule, rule.Field);
	}

	private static string DefinedValue(RegistryKey? key, Rule rule, string field)
	{
		if (key == null)
		{
			throw new InvalidOperationException("当前账户未提供此 Windows 设置。");
		}
		object? value = key.GetValue(field, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
		if (value != null)
		{
			if (value is int n && key.GetValueKind(field) == RegistryValueKind.DWord && LegalScalar(rule, WindowsOptimizeCatalog.Number((uint)n)))
			{
				return WindowsOptimizeCatalog.Number((uint)n);
			}
			return "unsupported";
		}
		return "unset";
	}

	private static Rule[] B09Rules()
	{
		return new Rule[1]
		{
			new Rule("privacy.onenote-copilot", "OneNote Copilot", "Software\\Microsoft\\Office\\16.0\\OneNote\\Options\\Other", "EnableCopilot", 0, TrackApps: false, Suggestions: false, 22621, new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice("unset|unset|unset", "已启用（移除禁用值）"),
				new WindowsOptimizeCatalog.Choice("0|0|0", "已禁用")
			}, null, Batch2: false, StartRollout: false, null, null, Batch5: false, ExistingForBatch5: false, new string[2] { "EnableCopilotNotebooks", "EnableCopilotSkittle" })
		};
	}

	internal static bool MultiValue(int count, string value, out string[] slots)
	{
		slots = value.Split('|');
		if (slots.Length == count)
		{
			return slots.All(delegate(string slot)
			{
				switch (slot)
				{
				case "0":
				case "1":
				case "unset":
					return true;
				default:
					return false;
				}
			});
		}
		return false;
	}

	internal static string? DescribeMulti(WindowsOptimizeCatalog.Setting setting, string value)
	{
		Rule rule = Definition(setting);
		if (rule.ExtraFields == null || !MultiValue(1 + rule.ExtraFields.Length, value, out string[] slots))
		{
			return null;
		}
		int num = slots.Count((string s) => s == "0");
		int num2 = slots.Count((string s) => s == "1");
		if (num != 0 || num2 != 0)
		{
			if (num != slots.Length)
			{
				return "旧字段未全部一致或含其他值，不会自动改写";
			}
			return "旧字段均为 0（已禁用）";
		}
		return "旧字段都未设置（按启用处理）";
	}

	private static string ReadMulti(RegistryKey root, Rule rule)
	{
		Rule rule2 = rule;
		string field2 = rule2.Field;
		string[]? extraFields = rule2.ExtraFields ?? throw new InvalidOperationException("Missing field list.");
		int num = 0;
		string[] array = new string[1 + extraFields.Length];
		array[num] = field2;
		num++;
		ReadOnlySpan<string> readOnlySpan = new ReadOnlySpan<string>(extraFields);
		readOnlySpan.CopyTo(new Span<string>(array).Slice(num, readOnlySpan.Length));
		num += readOnlySpan.Length;
		string[] source = array;
		RegistryKey? key = root.OpenSubKey(rule2.Key, writable: false);
		try
		{
			return (key != null) ? string.Join('|', source.Select((string field) => DefinedValue(key, rule2, field))) : "missing_key";
		}
		finally
		{
			if (key != null)
			{
				((IDisposable)key).Dispose();
			}
		}
	}

	private static bool WriteMulti(RegistryKey root, Rule rule, string expected, string target, Func<bool> allowed)
	{
		Rule rule2 = rule;
		string field = rule2.Field;
		string[]? extraFields = rule2.ExtraFields ?? throw new InvalidOperationException("Missing field list.");
		int num = 0;
		string[] slots = new string[1 + extraFields.Length];
		slots[num] = field;
		num++;
		ReadOnlySpan<string> readOnlySpan = new ReadOnlySpan<string>(extraFields);
		readOnlySpan.CopyTo(new Span<string>(slots).Slice(num, readOnlySpan.Length));
		num += readOnlySpan.Length;
		string[] fields = slots;
		if (!MultiValue(fields.Length, expected, out slots) || !MultiValue(fields.Length, target, out slots) || expected == target)
		{
			return false;
		}
		RegistryKey? key = root.OpenSubKey(rule2.Key, writable: true);
		try
		{
			if (key == null)
			{
				return false;
			}
			return RunMulti(fields.Length, expected, target, (int i) => DefinedValue(key, rule2, fields[i]), delegate(int i, string val)
			{
				WriteMultiField(key, fields[i], val);
			}, allowed);
		}
		finally
		{
			if (key != null)
			{
				((IDisposable)key).Dispose();
			}
		}
	}

	private static void WriteMultiField(RegistryKey key, string field, string target)
	{
		if (target == "unset")
		{
			key.DeleteValue(field, throwOnMissingValue: true);
		}
		else
		{
			key.SetValue(field, (int)uint.Parse(target, CultureInfo.InvariantCulture), RegistryValueKind.DWord);
		}
	}

	private static bool RunMulti(int count, string expected, string target, Func<int, string> read, Action<int, string> write, Func<bool> allowed)
	{
		if (!MultiValue(count, expected, out string[] slots) || !MultiValue(count, target, out string[] slots2) || expected == target)
		{
			return false;
		}
		bool[] array = new bool[count];
		bool flag = false;
		try
		{
			if (!allowed())
			{
				return false;
			}
			for (int i = 0; i < count; i++)
			{
				if (read(i) != slots[i])
				{
					return false;
				}
			}
			for (int j = 0; j < count; j++)
			{
				for (int k = 0; k < count; k++)
				{
					if (read(k) != (array[k] ? slots2[k] : slots[k]))
					{
						return false;
					}
				}
				if (!(slots[j] == slots2[j]))
				{
					write(j, slots2[j]);
					array[j] = true;
					if (read(j) != slots2[j])
					{
						return false;
					}
				}
			}
			flag = allowed();
			if (flag)
			{
				for (int l = 0; l < count; l++)
				{
					if (read(l) != slots2[l])
					{
						flag = false;
					}
				}
			}
			return flag;
		}
		catch (Exception ex) when (B03RegistryFailure(ex))
		{
			return false;
		}
		finally
		{
			if (!flag)
			{
				for (int num = count - 1; num >= 0; num--)
				{
					if (array[num])
					{
						try
						{
							if (allowed() && read(num) == slots2[num])
							{
								write(num, slots[num]);
								read(num);
							}
						}
						catch (Exception ex2) when (B03RegistryFailure(ex2))
						{
						}
					}
				}
			}
		}
	}

	static WindowsOptimizeUserAppearance()
	{
		List<Rule> list = new List<Rule>();
		list.Add(new Rule("explorer.translucent-selection", "在文件列表中使用半透明选框", "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "ListviewAlphaSelect"));
		list.Add(new Rule("desktop.icon-label-shadow", "桌面图标文字阴影", "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "ListviewShadow"));
		list.Add(new Rule("taskbar.animations", "Windows 任务栏动画", "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "TaskbarAnimations"));
		list.Add(new Rule("taskbar.peek-desktop", "启用速览", "Software\\Microsoft\\Windows\\DWM", "EnableAeroPeek"));
		list.Add(new Rule("taskbar.cache-thumbnails", "保存任务栏缩略图预览", "Software\\Microsoft\\Windows\\DWM", "AlwaysHibernateThumbnails"));
		list.Add(new Rule("start.track-local-apps", "让 Windows 记录应用启动以提供常用项", "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "Start_TrackProgs", 0, TrackApps: true));
		list.Add(new Rule("alerts.pane-suggestions", "在通知中心显示建议", "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "SystemPaneSuggestionsEnabled", 0, TrackApps: false, Suggestions: true));
		list.Add(new Rule("accessibility.feedback-activation-sound", "辅助功能开关的声音反馈", "Control Panel\\Accessibility", "Sound on Activation", 26301, TrackApps: false, Suggestions: false, 26300));
		list.Add(new Rule("accessibility.narrator-audio-ducking", "讲述人朗读时降低其他应用音量", "Software\\Microsoft\\Narrator\\NoRoam", "DuckAudio", 26301, TrackApps: false, Suggestions: false, 26300));
		list.Add(new Rule("accessibility.feedback-warning", "辅助功能快捷操作的警告反馈", "Control Panel\\Accessibility", "Warning Sounds", 26301, TrackApps: false, Suggestions: false, 26300));
		list.Add(new Rule("taskbar.end-task-menu", "在任务栏右键显示「结束任务」", "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\\TaskbarDeveloperSettings", "TaskbarEndTask", 0, TrackApps: false, Suggestions: false, 26200, null, new(string, string)[4]
		{
			("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "NoTrayContextMenu"),
			("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "NoSetTaskbar"),
			("Software\\Policies\\Microsoft\\Windows\\Explorer", "NoTrayContextMenu"),
			("Software\\Policies\\Microsoft\\Windows\\Explorer", "NoSetTaskbar")
		}));
		list.Add(new Rule("taskbar.notification-bell", "显示任务栏通知铃", "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "ShowNotificationIcon", 0, TrackApps: false, Suggestions: false, 26200, null, new(string, string)[3]
		{
			("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "AlwaysShowNotificationIcon"),
			("Software\\Policies\\Microsoft\\Windows\\Explorer", "AlwaysShowNotificationIcon"),
			("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "NoTrayItemsDisplay")
		}));
		list.Add(new Rule("taskbar.thumbnail-hover-delay", "任务栏缩略图的悬停延迟偏好", "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "ExtendedUIHoverTime", 0, TrackApps: false, Suggestions: false, 22621, new WindowsOptimizeCatalog.Choice[6]
		{
			new WindowsOptimizeCatalog.Choice("1", "1 毫秒"),
			new WindowsOptimizeCatalog.Choice("10", "10 毫秒"),
			new WindowsOptimizeCatalog.Choice("50", "50 毫秒"),
			new WindowsOptimizeCatalog.Choice("100", "100 毫秒"),
			new WindowsOptimizeCatalog.Choice("200", "200 毫秒"),
			new WindowsOptimizeCatalog.Choice("400", "400 毫秒")
		}, new(string, string)[2]
		{
			("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "TaskbarNoThumbnail"),
			("Software\\Policies\\Microsoft\\Windows\\Explorer", "TaskbarNoThumbnail")
		}));
		list.Add(new Rule("gaming.gamebar-onboarding", "Game Bar 首次提示偏好", "Software\\Microsoft\\GameBar", "ShowStartupPanel", 0, TrackApps: false, Suggestions: false, 22621, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("unset", "交由 Game Bar 决定"),
			new WindowsOptimizeCatalog.Choice("0", "关闭提示")
		}, new(string, string)[1] { ("Software\\Policies\\Microsoft\\Windows\\GameDVR", "AllowGameDVR") }));
		list.Add(new Rule("desktop.wallpaper-import-quality", "新壁纸导入质量偏好", "Control Panel\\Desktop", "JPEGImportQuality", 0, TrackApps: false, Suggestions: false, 22621, new WindowsOptimizeCatalog.Choice[2]
		{
			new WindowsOptimizeCatalog.Choice("0", "旧版兼容档（数值 0）"),
			new WindowsOptimizeCatalog.Choice("100", "导入质量 100")
		}, new(string, string)[2]
		{
			("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "NoChangingWallPaper"),
			("Software\\Policies\\Microsoft\\Windows\\Personalization", "NoChangingDesktopBackground")
		}));
		list.Add(new Rule("privacy.share-app-suggestions", "Windows 分享面板的应用推荐", "Software\\Microsoft\\Windows\\CurrentVersion\\CDP", "EnablePromotionalAppsForShare", 0, TrackApps: false, Suggestions: false, 22621, null, new(string, string)[2]
		{
			("Software\\Policies\\Microsoft\\Windows\\CloudContent", "DisableWindowsConsumerFeatures"),
			("Software\\Policies\\Microsoft\\Windows\\CloudContent", "DisableThirdPartySuggestions")
		}));
		list.Add(new Rule("desktop.lock-screen-extra-content", "锁屏的趣闻和提示", "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "RotatingLockScreenOverlayEnabled", 0, TrackApps: false, Suggestions: false, 22621, null, new(string, string)[3]
		{
			("Software\\Policies\\Microsoft\\Windows\\CloudContent", "DisableWindowsSpotlightFeatures"),
			("Software\\Policies\\Microsoft\\Windows\\CloudContent", "ConfigureWindowsSpotlightOnLockScreen"),
			("Software\\Policies\\Microsoft\\Windows\\Personalization", "NoChangingLockScreen")
		}));
		list.Add(new Rule("alerts.startup-app-tip", "新增启动应用的普通提醒", "Software\\Microsoft\\Windows\\CurrentVersion\\Notifications\\Settings\\Windows.SystemToast.StartupApp", "Enabled", 0, TrackApps: false, Suggestions: false, 22621, null, new(string, string)[2]
		{
			("Software\\Policies\\Microsoft\\Windows\\CurrentVersion\\PushNotifications", "NoToastApplicationNotification"),
			("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "NoToastApplicationNotification")
		}));
		list.Add(new Rule("explorer.compact-spacing", "文件资源管理器使用紧凑行距", "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "UseCompactMode", 0, TrackApps: false, Suggestions: false, 22621, null, new(string, string)[2]
		{
			("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "NoFolderOptions"),
			("Software\\Policies\\Microsoft\\Windows\\Explorer", "NoFolderOptions")
		}));
		list.Add(new Rule("explorer.cloud-availability-icons", "资源管理器导航栏显示可用状态图标", "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "NavPaneShowAllCloudStates", 0, TrackApps: false, Suggestions: false, 22621, null, new(string, string)[3]
		{
			("Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "NoFolderOptions"),
			("Software\\Policies\\Microsoft\\Windows\\Explorer", "NoFolderOptions"),
			("Software\\Policies\\Microsoft\\Windows\\OneDrive", "DisableFileSyncNGSC")
		}));
		list.AddRange(WindowsOptimizeUserAppearanceBatch2.Rows("Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "Control Panel\\Desktop"));
		list.AddRange(B03Rules());
		list.AddRange(WindowsOptimizeUserAppearanceBatch5.Rows());
		list.AddRange(WindowsOptimizeUserAppearanceBatch6.Rows());
		list.AddRange(WindowsOptimizeUserAppearanceBatch7.Rows());
		list.AddRange(WindowsOptimizeUserAppearanceBatch8.Rows());
		list.AddRange(B09Rules());
		list.AddRange(WindowsOptimizeUserAppearanceBatch10.Rows());
		Rules = list.ToArray();
		Windows = new CurrentUser();
	}
}
