using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.AccessControl;
using System.Threading;
using Microsoft.Win32;

namespace MaxTool.App.Native;

internal static class WindowsOptimizePower
{
	internal sealed record Rule(Guid Group, Guid Setting, bool Battery, bool Seconds, bool CheckDefinition = false, bool RequiresReadableBattery = false, bool RequiresWireless = false, bool LegacyEnergySaver = false)
	{
		internal bool AllowsOriginal(uint value)
		{
			if (Seconds)
			{
				return value <= int.MaxValue;
			}
			return false;
		}
	}

	internal interface ISchemeApi
	{
		Guid Active();

		string Label(Guid scheme);

		bool CanEdit(Rule row);

		bool HasReadableBattery()
		{
			return false;
		}

		bool SupportsLegacyEnergySaver()
		{
			return false;
		}

		bool SupportsModernEnergySaver()
		{
			return false;
		}

		bool CanEditModernEnergySaver()
		{
			return false;
		}

		bool TryReadModernEnergySaver(out uint state)
		{
			state = 0u;
			return false;
		}

		bool TryWriteModernEnergySaver(uint state)
		{
			return false;
		}

		bool HasRecognizedWirelessInterface()
		{
			return false;
		}

		bool WirelessDefinitionMatches(Rule row)
		{
			return false;
		}

		bool DefinesChoice(Rule row, uint index)
		{
			return false;
		}

		bool TryRead(Guid scheme, Rule row, out uint value);

		bool TryWrite(Guid scheme, Rule row, uint value);

		bool Activate(Guid scheme);
	}

	internal sealed class Coordinator
	{
		[CompilerGenerated]
		private ISchemeApi _003Capi_003EP;

		private static readonly string ModernScope = "整机（所有用户）";

		public Coordinator(ISchemeApi api)
		{
			_003Capi_003EP = api;
		}

		internal PreferenceReading Read(WindowsOptimizeCatalog.Setting setting)
		{
			Rule row = setting.Power ?? throw new InvalidOperationException();
			if (Modern(row))
			{
				return ReadModern(row);
			}
			string? text = DeviceGuard(row);
			if (text != null)
			{
				return new PreferenceReading("", Array.Empty<WindowsOptimizeCatalog.Choice>(), text);
			}
			Guid active = _003Capi_003EP.Active();
			if (active == Guid.Empty)
			{
				throw new InvalidOperationException();
			}
			if (!_003Capi_003EP.TryRead(active, row, out var value))
			{
				return new PreferenceReading("", Array.Empty<WindowsOptimizeCatalog.Choice>(), "当前硬件或 Windows 电源方案未提供此项。");
			}
			bool num = _003Capi_003EP.CanEdit(row);
			string text2 = _003Capi_003EP.Label(active);
			if (_003Capi_003EP.Active() != active)
			{
				throw new InvalidOperationException();
			}
			string scope = ((text2.Length == 0) ? active.ToString("D") : (text2 + "（" + active.ToString("D") + "）"));
			WindowsOptimizeCatalog.Choice[] array = (from option in setting.Choices
				where Declared(row, uint.Parse(option.Value))
				select new WindowsOptimizeCatalog.Choice(Value(active, uint.Parse(option.Value)), option.Label)).ToArray();
			string? text3 = ((!num) ? "此电源项被 Windows 策略限制或未能核对写入权限。" : null);
			if ((!Declared(row, value) || array.Length == 0) && text3 == null)
			{
				text3 = "当前 Windows 未提供可确认的档位，不写入。";
			}
			return new PreferenceReading(Value(active, value), array, text3, scope);
		}

		private bool Modern(Rule row)
		{
			if (row.LegacyEnergySaver && !_003Capi_003EP.SupportsLegacyEnergySaver())
			{
				return _003Capi_003EP.SupportsModernEnergySaver();
			}
			return false;
		}

		private PreferenceReading ReadModern(Rule row)
		{
			string? text = DeviceGuard(row);
			if (text != null)
			{
				return new PreferenceReading("", Array.Empty<WindowsOptimizeCatalog.Choice>(), text, ModernScope);
			}
			uint state;
			bool flag = !_003Capi_003EP.TryReadModernEnergySaver(out state);
			if (!flag)
			{
				flag = state - 1 > 1;
			}
			if (flag)
			{
				return new PreferenceReading("", Array.Empty<WindowsOptimizeCatalog.Choice>(), "无法读取新版节能模式，未更改。", ModernScope);
			}
			WindowsOptimizeCatalog.Choice[] options = new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice(Value(ModernEnergySaverScope, 1u), "始终使用节能模式"),
				new WindowsOptimizeCatalog.Choice(Value(ModernEnergySaverScope, 2u), "关闭")
			};
			return new PreferenceReading(Value(ModernEnergySaverScope, state), options, null, ModernScope);
		}

		private bool Declared(Rule row, uint index)
		{
			if (Modern(row))
			{
				return index - 1 <= 1;
			}
			if (row.CheckDefinition)
			{
				return _003Capi_003EP.DefinesChoice(row, index);
			}
			return true;
		}

		private bool DeviceSupports(Rule row)
		{
			return DeviceGuard(row) == null;
		}

		private string? DeviceGuard(Rule row)
		{
			if (row.LegacyEnergySaver)
			{
				if (_003Capi_003EP.SupportsLegacyEnergySaver())
				{
					if (!Declared(row, 0u) || !Declared(row, 1u))
					{
						return "不能核对旧版节能策略的两个档位，不更改本项。";
					}
				}
				else
				{
					if (!Modern(row))
					{
						return "当前 Windows 未提供可确认的新版节能模式设置，不更改本项。";
					}
					if (!_003Capi_003EP.CanEditModernEnergySaver())
					{
						return "新版节能模式为整机共享设置，需要管理员权限才能更改。";
					}
				}
			}
			if (row.RequiresReadableBattery && !Modern(row) && !_003Capi_003EP.HasReadableBattery())
			{
				return "未检测到状态可读的系统电池，不更改本项。";
			}
			if (row.RequiresWireless && !_003Capi_003EP.HasRecognizedWirelessInterface())
			{
				return "没有可确认的 Wi-Fi 网卡，不更改无线节电偏好。";
			}
			if (row.RequiresWireless && !_003Capi_003EP.WirelessDefinitionMatches(row))
			{
				return "Windows 无线节电档位定义不匹配，不更改此项。";
			}
			return null;
		}

		internal bool Request(WindowsOptimizeCatalog.Setting setting, string expected, string value)
		{
			return Change(setting, expected, value, activate: true);
		}

		internal bool Stage(WindowsOptimizeCatalog.Setting setting, string expected, string value)
		{
			return Change(setting, expected, value, activate: false);
		}

		private bool Change(WindowsOptimizeCatalog.Setting setting, string expected, string value, bool activate)
		{
			Rule row = setting.Power ?? throw new InvalidOperationException();
			if (Modern(row))
			{
				return ChangeModern(setting, row, expected, value);
			}
			if (!setting.Accepts(expected, original: true) || !setting.Accepts(value, original: true) || !TryValue(expected, out var scheme, out var number) || !TryValue(value, out var scheme2, out var number2) || scheme != scheme2 || number == number2 || !DeviceSupports(row) || _003Capi_003EP.Active() != scheme || !_003Capi_003EP.CanEdit(row) || !Declared(row, number) || !Declared(row, number2) || !_003Capi_003EP.TryRead(scheme, row, out var value2) || value2 != number || _003Capi_003EP.Active() != scheme)
			{
				return false;
			}
			if (!DeviceSupports(row) || !_003Capi_003EP.TryWrite(scheme, row, number2) || _003Capi_003EP.Active() != scheme || !DeviceSupports(row) || !_003Capi_003EP.CanEdit(row) || !Declared(row, number2) || !_003Capi_003EP.TryRead(scheme, row, out var value3) || value3 != number2 || _003Capi_003EP.Active() != scheme)
			{
				return false;
			}
			if (!activate)
			{
				return true;
			}
			if (DeviceSupports(row) && _003Capi_003EP.Activate(scheme) && _003Capi_003EP.Active() == scheme && DeviceSupports(row) && _003Capi_003EP.TryRead(scheme, row, out var value4) && value4 == number2)
			{
				return _003Capi_003EP.Active() == scheme;
			}
			return false;
		}

		private bool ChangeModern(WindowsOptimizeCatalog.Setting setting, Rule row, string expected, string value)
		{
			uint number = 0u;
			uint number2 = 0u;
			Guid scheme;
			Guid scheme2;
			bool flag = !setting.Accepts(expected, original: true) || !setting.Accepts(value, original: true) || !TryValue(expected, out scheme, out number) || !TryValue(value, out scheme2, out number2) || scheme != ModernEnergySaverScope || scheme2 != ModernEnergySaverScope;
			if (!flag)
			{
				flag = number - 1 > 1;
			}
			bool flag2 = flag;
			if (!flag2)
			{
				flag2 = number2 - 1 > 1;
			}
			if (flag2 || number == number2 || !DeviceSupports(row) || !_003Capi_003EP.CanEditModernEnergySaver() || !_003Capi_003EP.TryReadModernEnergySaver(out var state) || state != number)
			{
				return false;
			}
			if (!DeviceSupports(row) || !_003Capi_003EP.TryWriteModernEnergySaver(number2) || !DeviceSupports(row) || !_003Capi_003EP.CanEditModernEnergySaver() || !_003Capi_003EP.TryReadModernEnergySaver(out var state2) || state2 != number2)
			{
				return false;
			}
			return true;
		}

		internal bool PublishPair(WindowsOptimizeCatalog.Setting ac, WindowsOptimizeCatalog.Setting dc, string acValue, string dcValue)
		{
			Rule? acRule = ac.Power;
			Rule? dcRule;
			Guid plan;
			uint a;
			uint d;
			if ((object?)acRule != null && !acRule.Battery)
			{
				dcRule = dc.Power;
				if ((object?)dcRule != null && dcRule.Battery && !(acRule.Setting != dcRule.Setting) && !(acRule.Group != dcRule.Group) && ac.Accepts(acValue, original: true) && dc.Accepts(dcValue, original: true) && TryValue(acValue, out plan, out a) && TryValue(dcValue, out var scheme, out d) && !(plan != scheme))
				{
					if (Modern(acRule))
					{
						bool flag = a == d && plan == ModernEnergySaverScope;
						if (flag)
						{
							flag = a - 1 <= 1;
						}
						if (flag && DeviceSupports(acRule) && DeviceSupports(dcRule) && _003Capi_003EP.CanEditModernEnergySaver() && _003Capi_003EP.TryReadModernEnergySaver(out var state))
						{
							return state == a;
						}
						return false;
					}
					if (!Matches())
					{
						return false;
					}
					if (_003Capi_003EP.Activate(plan))
					{
						return Matches();
					}
					return false;
				}
			}
			return false;
			bool Matches()
			{
				if (DeviceSupports(acRule) && DeviceSupports(dcRule) && _003Capi_003EP.Active() == plan && _003Capi_003EP.CanEdit(acRule) && _003Capi_003EP.CanEdit(dcRule) && Declared(acRule, a) && Declared(dcRule, d) && _003Capi_003EP.TryRead(plan, acRule, out var value) && value == a && _003Capi_003EP.TryRead(plan, dcRule, out var value2) && value2 == d)
				{
					return _003Capi_003EP.Active() == plan;
				}
				return false;
			}
		}
	}

	internal sealed class NativeApi : ISchemeApi
	{
		[CompilerGenerated]
		private Func<Guid> _003Cactive_003EP;

		[CompilerGenerated]
		private Func<Guid, string> _003Clabel_003EP;

		public NativeApi(Func<Guid> active, Func<Guid, string> label)
		{
			_003Cactive_003EP = active;
			_003Clabel_003EP = label;
		}

		public Guid Active()
		{
			return _003Cactive_003EP();
		}

		public string Label(Guid scheme)
		{
			return _003Clabel_003EP(scheme);
		}

		public bool HasReadableBattery()
		{
			return ReadableSystemBattery();
		}

		public bool SupportsLegacyEnergySaver()
		{
			if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
			{
				return !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100);
			}
			return false;
		}

		public bool SupportsModernEnergySaver()
		{
			uint value = 0u;
			bool flag = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100) && TryQueryWnfValue(4739477022105675893uL, out value);
			if (flag)
			{
				flag = value - 1 <= 1;
			}
			uint state;
			if (flag)
			{
				return TryReadModernEnergySaver(out state);
			}
			return false;
		}

		public bool CanEditModernEnergySaver()
		{
			if (!WindowsOptimizeMachineProfile.IsAuthorizedAdministrator())
			{
				return false;
			}
			try
			{
				using RegistryKey registryKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
				using RegistryKey? registryKey2 = registryKey.OpenSubKey("SYSTEM\\CurrentControlSet\\Control\\Power", RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryRights.QueryValues | RegistryRights.SetValue);
				return registryKey2 != null;
			}
			catch (UnauthorizedAccessException)
			{
				return false;
			}
			catch (SecurityException)
			{
				return false;
			}
		}

		public bool TryReadModernEnergySaver(out uint state)
		{
			state = 0u;
			try
			{
				using RegistryKey registryKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
				using RegistryKey? registryKey2 = registryKey.OpenSubKey("SYSTEM\\CurrentControlSet\\Control\\Power", RegistryRights.QueryValues);
				if (registryKey2 == null)
				{
					return false;
				}
				if (!(registryKey2.GetValue("EnergySaverState", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is int num) || registryKey2.GetValueKind("EnergySaverState") != RegistryValueKind.DWord)
				{
					return false;
				}
				state = (uint)num;
				return state - 1 <= 1;
			}
			catch (UnauthorizedAccessException)
			{
				return false;
			}
			catch (SecurityException)
			{
				return false;
			}
			catch (IOException)
			{
				return false;
			}
		}

		public bool TryWriteModernEnergySaver(uint state)
		{
			if (state - 1 > 1 || !CanEditModernEnergySaver())
			{
				return false;
			}
			uint state2;
			bool flag = !TryReadModernEnergySaver(out state2);
			if (!flag)
			{
				flag = state2 - 1 > 1;
			}
			if (flag || !TryQueryWnfValue(4739477022105675893uL, out var value) || value != state2)
			{
				return false;
			}
			if (!TryPublishWnfValue(4739477022105677941uL, state))
			{
				return false;
			}
			for (int i = 0; i < 25; i++)
			{
				if (TryQueryWnfValue(4739477022105675893uL, out var value2) && value2 == state && TryReadModernEnergySaver(out var state3) && state3 == state)
				{
					return true;
				}
				Thread.Sleep(100);
			}
			TryPublishWnfValue(4739477022105677941uL, state2);
			return false;
		}

		public bool HasRecognizedWirelessInterface()
		{
			try
			{
				return NetworkInterface.GetAllNetworkInterfaces().Any((NetworkInterface nic) => RecognizeWifi(nic.NetworkInterfaceType, nic.OperationalStatus));
			}
			catch (NetworkInformationException)
			{
				return false;
			}
			catch (PlatformNotSupportedException)
			{
				return false;
			}
		}

		public bool WirelessDefinitionMatches(Rule row)
		{
			if (!IsKnownWirelessRule(row))
			{
				return false;
			}
			for (uint num = 0u; num < WirelessSourceSignatures.Length; num++)
			{
				if (!HasKnownWirelessOption(row, num))
				{
					return false;
				}
			}
			uint type;
			uint bytes;
			Guid value;
			uint num2 = ReadWirelessOption(row, (uint)WirelessSourceSignatures.Length, out type, out bytes, out value);
			if (num2 == 2 || num2 == 259)
			{
				return true;
			}
			return false;
		}

		public bool CanEdit(Rule row)
		{
			Guid setting = row.Setting;
			return PowerSettingAccessCheck(row.Battery ? 1u : 0u, ref setting) == 0;
		}

		public bool DefinesChoice(Rule row, uint index)
		{
			if (row.RequiresWireless)
			{
				if (IsKnownWirelessRule(row))
				{
					return HasKnownWirelessOption(row, index);
				}
				return false;
			}
			Guid group = row.Group;
			Guid setting = row.Setting;
			byte[] array = new byte[64];
			uint bytes = (uint)array.Length;
			uint type;
			bool flag = ReadPossibleValueBytes(0, ref group, ref setting, out type, index, array, ref bytes) == 0;
			if (flag)
			{
				flag = type - 3 <= 1;
			}
			if (flag)
			{
				return true;
			}
			byte[] array2 = new byte[256];
			uint bytes2 = (uint)array2.Length;
			return PowerReadPossibleFriendlyName(0, ref group, ref setting, index, array2, ref bytes2) == 0;
		}

		public bool TryRead(Guid scheme, Rule row, out uint index)
		{
			Guid group = row.Group;
			Guid setting = row.Setting;
			return (row.Battery ? PowerReadDCValueIndex(0, ref scheme, ref group, ref setting, out index) : PowerReadACValueIndex(0, ref scheme, ref group, ref setting, out index)) == 0;
		}

		public bool TryWrite(Guid scheme, Rule row, uint index)
		{
			Guid group = row.Group;
			Guid setting = row.Setting;
			return (row.Battery ? PowerWriteDCValueIndex(0, ref scheme, ref group, ref setting, index) : PowerWriteACValueIndex(0, ref scheme, ref group, ref setting, index)) == 0;
		}

		public bool Activate(Guid scheme)
		{
			return PowerSetActiveScheme(0, ref scheme) == 0;
		}
	}

	private struct PowerStatus
	{
		internal byte AcStatus;

		internal byte BatteryFlag;

		internal byte BatteryLifePercent;

		internal byte SystemStatusFlag;

		internal uint BatteryLifeTime;

		internal uint BatteryFullLifeTime;
	}

	[StructLayout(LayoutKind.Auto)]
	[CompilerGenerated]
	private struct _003C_003Ec__DisplayClass23_1
	{
		public string kind;

		public string source;
	}

	private static readonly Guid DisplayGroup = new Guid("7516b95f-f776-4464-8c53-06167f40cc99");

	private static readonly Guid SleepGroup = new Guid("238c9fa8-0aad-41ed-83f4-97be242c8f20");

	private static readonly Guid DiskGroup = new Guid("0012ee47-9041-4b5d-9b77-535fba8b1442");

	private static readonly Guid PciGroup = new Guid("501a4d13-42af-4429-9fd1-a8218c268e20");

	private static readonly Guid UsbGroup = new Guid("2a737441-1930-4402-8d77-b2bebba308a3");

	private static readonly Guid BackgroundGroup = new Guid("0d7dbae2-4294-402a-ba8e-26777e8488cd");

	private static readonly Guid MediaGroup = new Guid("9596fb26-9850-41fd-ac3e-f7c3c00afd4b");

	private static readonly Guid BatteryGroup = new Guid("e73a048d-bf27-4f12-9731-8b2076e8891f");

	private static readonly Guid WirelessGroup = new Guid("19cbb8fa-5279-450e-9fac-8a3d5fedd0c1");

	private static readonly Guid WirelessPowerSave = new Guid("12bbebe6-58d6-4636-95bb-3217ef867c1a");

	private static readonly Guid[] WirelessSourceSignatures = new Guid[4]
	{
		new Guid("c1ab164f-834f-463d-8544-a40e93ab5472"),
		new Guid("787cbccb-cd4b-4776-8be5-5f8ae4726f2b"),
		new Guid("6728e412-40d1-4ab0-8d15-f3c56f303eb5"),
		new Guid("e012dc0f-8397-46b5-a060-0de84f96388e")
	};

	private static readonly Guid ProcessorGroup = new Guid("54533251-82be-4824-96c1-47b60b740d00");

	internal static readonly Guid ModernEnergySaverScope = new Guid("e9f1a2b3-c4d5-4e6f-8a7b-9c0d1e2f3a4b");

	private const string PowerControlKey = "SYSTEM\\CurrentControlSet\\Control\\Power";

	private const string EnergySaverStateValue = "EnergySaverState";

	private const ulong EnergySaverOverrideWnf = 4739477022105677941uL;

	private const ulong EnergySaverSettingWnf = 4739477022105675893uL;

	[DllImport("ntdll.dll", ExactSpelling = true)]
	private static extern int NtUpdateWnfStateData(ref ulong stateName, byte[] data, int length, nint typeId, nint scope, uint matchingChangeStamp, bool checkStamp);

	[DllImport("ntdll.dll", ExactSpelling = true)]
	private static extern int NtQueryWnfStateData(ref ulong stateName, nint typeId, nint scope, ref uint changeStamp, byte[] buffer, ref int size);

	private static bool TryQueryWnfValue(ulong name, out uint value)
	{
		value = 0u;
		try
		{
			byte[] array = new byte[64];
			int size = array.Length;
			uint changeStamp = 0u;
			ulong stateName = name;
			if (NtQueryWnfStateData(ref stateName, IntPtr.Zero, IntPtr.Zero, ref changeStamp, array, ref size) < 0 || size < 4)
			{
				return false;
			}
			value = BitConverter.ToUInt32(array, 0);
			return true;
		}
		catch (DllNotFoundException)
		{
			return false;
		}
		catch (EntryPointNotFoundException)
		{
			return false;
		}
	}

	private static bool TryPublishWnfValue(ulong name, uint value)
	{
		try
		{
			byte[] bytes = BitConverter.GetBytes(value);
			ulong stateName = name;
			return NtUpdateWnfStateData(ref stateName, bytes, bytes.Length, IntPtr.Zero, IntPtr.Zero, 0u, checkStamp: false) >= 0;
		}
		catch (DllNotFoundException)
		{
			return false;
		}
		catch (EntryPointNotFoundException)
		{
			return false;
		}
	}

	private static WindowsOptimizeCatalog.Choice[] Timer(string zero)
	{
		int[] source = new int[15]
		{
			1, 2, 3, 5, 10, 15, 20, 25, 30, 45,
			60, 120, 180, 240, 300
		};
		List<WindowsOptimizeCatalog.Choice> list = new List<WindowsOptimizeCatalog.Choice>();
		list.Add(new WindowsOptimizeCatalog.Choice("0", zero));
		list.AddRange(source.Select((int x) => new WindowsOptimizeCatalog.Choice(WindowsOptimizeCatalog.Number((uint)(x * 60)), x + " 分钟")));
		return list.ToArray();
	}

	internal static IEnumerable<WindowsOptimizeCatalog.Setting> CreateRows()
	{
		bool[] array = new bool[2] { false, true };
		_003C_003Ec__DisplayClass23_1 CS_0024_003C_003E8__locals4 = default(_003C_003Ec__DisplayClass23_1);
		bool[] array2 = array;
		foreach (bool dc in array2)
		{
			CS_0024_003C_003E8__locals4.kind = (dc ? ".battery" : ".plugged");
			CS_0024_003C_003E8__locals4.source = (dc ? "（电池）" : "（插电）");
			yield return Row("display-idle", "闲置后关闭屏幕", DisplayGroup, "3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e", Timer("不自动关闭"), seconds: true);
			yield return Row("sleep-idle", "闲置后进入睡眠", SleepGroup, "29f6c1db-86da-48c5-9fdb-f2b67b1f44da", Timer("不因闲置进入睡眠"), seconds: true);
			yield return Row("disk-idle", "硬盘闲置停止计时", DiskGroup, "6738e2c4-e8a5-4a42-b16a-e040e769756e", Timer("不因闲置停止"), seconds: true);
			yield return Row("hibernate-idle", "睡眠后转入休眠", SleepGroup, "9d7815a6-7ee4-497e-8888-515a05f02364", Timer("由 Windows 处理（0 秒）"), seconds: true);
			yield return Row("hybrid-sleep", "允许混合睡眠", SleepGroup, "94ac6d29-73ce-41a6-809f-6363ba21b47e", WindowsOptimizeCatalog.Toggle);
			yield return Row("wake-timers", "计划任务唤醒", SleepGroup, "bd3b718a-0680-4d9d-8ab2-e1d2b4ac806d", new WindowsOptimizeCatalog.Choice[3]
			{
				new WindowsOptimizeCatalog.Choice("0", "不允许"),
				new WindowsOptimizeCatalog.Choice("1", "允许"),
				new WindowsOptimizeCatalog.Choice("2", "只允许重要任务")
			});
			yield return Row("pcie-link", "PCIe 链路节能", PciGroup, "ee12f906-d277-404b-b6da-e5fa1a576df5", new WindowsOptimizeCatalog.Choice[3]
			{
				new WindowsOptimizeCatalog.Choice("0", "不使用链路节能"),
				new WindowsOptimizeCatalog.Choice("1", "中等节能"),
				new WindowsOptimizeCatalog.Choice("2", "最大节能")
			}, seconds: false, checkDefinition: true);
			yield return Row("usb-suspend", "USB 设备选择性挂起", UsbGroup, "48e6b7a6-50f5-4782-a5d4-53bb8f07e226", new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice("1", "允许"),
				new WindowsOptimizeCatalog.Choice("0", "不允许")
			}, seconds: false, checkDefinition: true);
			yield return Row("desktop-slideshow", "电源计划中的桌面轮播", BackgroundGroup, "309dce9b-bef4-4119-9921-a851fb12f0f4", new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice("0", "允许轮播"),
				new WindowsOptimizeCatalog.Choice("1", "暂停轮播")
			}, seconds: false, checkDefinition: true);
			yield return Row("video-bias", "视频播放质量与续航倾向", MediaGroup, "10778347-1370-4ee0-8bbd-33bdacaade49", new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice("0", "偏向省电"),
				new WindowsOptimizeCatalog.Choice("1", "偏向视频质量")
			}, seconds: false, checkDefinition: true);
			yield return Row("usb3-link", "USB 3 链路节能模式", UsbGroup, "d4e98f31-5ffe-4ce1-be31-1b38b384c009", new WindowsOptimizeCatalog.Choice[4]
			{
				new WindowsOptimizeCatalog.Choice("0", "不使用链路节能"),
				new WindowsOptimizeCatalog.Choice("1", "轻度节能"),
				new WindowsOptimizeCatalog.Choice("2", "适度节能"),
				new WindowsOptimizeCatalog.Choice("3", "最大节能")
			}, seconds: false, checkDefinition: true);
			yield return Row("wifi-power-saving", "Wi-Fi 网卡节电偏好", WirelessGroup, WirelessPowerSave.ToString("D"), new WindowsOptimizeCatalog.Choice[4]
			{
				new WindowsOptimizeCatalog.Choice("0", "优先连接性能"),
				new WindowsOptimizeCatalog.Choice("1", "少量节电"),
				new WindowsOptimizeCatalog.Choice("2", "适度节电"),
				new WindowsOptimizeCatalog.Choice("3", "优先节电")
			}, seconds: false, checkDefinition: true, needsBattery: false, needsWifi: true);
			yield return Row("legacy-energy-saver", "节能模式策略", new Guid("de830923-a562-41af-a086-e3a2c6bad2da"), "5c5bb349-ad29-4ee2-9d0b-2b25270f7a81", new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice("1", "主动节能"),
				new WindowsOptimizeCatalog.Choice("0", "由用户设置决定")
			}, seconds: false, checkDefinition: true, needsBattery: true, needsWifi: false, legacySaver: true);
			yield return Row("low-battery-warning", "低电量提示", BatteryGroup, "bcded951-187b-4d05-bccc-f7e51960c258", new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice("1", "显示低电量提示"),
				new WindowsOptimizeCatalog.Choice("0", "不显示低电量提示（可能错过提醒）")
			}, seconds: false, checkDefinition: true, needsBattery: true);
			yield return Row("perf-rise", "系统提高处理器性能状态的策略", ProcessorGroup, "465e1f50-b610-473a-ab58-00d1077dc418", new WindowsOptimizeCatalog.Choice[4]
			{
				new WindowsOptimizeCatalog.Choice("0", "选择理想状态"),
				new WindowsOptimizeCatalog.Choice("1", "逐级升高"),
				new WindowsOptimizeCatalog.Choice("2", "直接升至最高"),
				new WindowsOptimizeCatalog.Choice("3", "积极选择理想状态")
			}, seconds: false, checkDefinition: true);
			yield return Row("perf-fall", "系统降低处理器性能状态的策略", ProcessorGroup, "40fbefc7-2e9d-4d25-a185-0cfd8574bac6", new WindowsOptimizeCatalog.Choice[3]
			{
				new WindowsOptimizeCatalog.Choice("0", "选择理想状态"),
				new WindowsOptimizeCatalog.Choice("1", "逐级降低"),
				new WindowsOptimizeCatalog.Choice("2", "直接降至最低")
			}, seconds: false, checkDefinition: true);
			yield return Row("intel-gpu-power-plan", "Intel 显卡电源计划", new Guid("44f3beca-a7c0-460e-9df2-bb8b99e0cba6"), "3619c3f2-afb2-4afc-b0e9-e7fef372de36", new WindowsOptimizeCatalog.Choice[3]
			{
				new WindowsOptimizeCatalog.Choice("0", "最长电池续航时间"),
				new WindowsOptimizeCatalog.Choice("1", "平衡"),
				new WindowsOptimizeCatalog.Choice("2", "最高性能")
			}, seconds: false, checkDefinition: true);
			yield return Row("amd-gpu-power-slider", "AMD 显卡电源滑块（叠加层）", new Guid("c763b4ec-0e50-4b6b-9bed-2b92a6ee884e"), "7ec1751b-60ed-4588-afb5-9819d3d77d90", new WindowsOptimizeCatalog.Choice[4]
			{
				new WindowsOptimizeCatalog.Choice("0", "节电模式"),
				new WindowsOptimizeCatalog.Choice("1", "更长的续航"),
				new WindowsOptimizeCatalog.Choice("2", "更好的性能"),
				new WindowsOptimizeCatalog.Choice("3", "最佳性能")
			}, seconds: false, checkDefinition: true);
			yield return Row("ati-powerplay", "ATI PowerPlay 设置", new Guid("f693fb01-e858-4f00-b20f-f30e12ac06d6"), "191f65b5-d45c-4a4f-8aae-1ab8bfd980e6", new WindowsOptimizeCatalog.Choice[3]
			{
				new WindowsOptimizeCatalog.Choice("0", "最长电池续航时间"),
				new WindowsOptimizeCatalog.Choice("1", "平衡"),
				new WindowsOptimizeCatalog.Choice("2", "最高性能")
			}, seconds: false, checkDefinition: true);
			yield return Row("switchable-gpu-preference", "可切换显卡 GPU 首选项", new Guid("e276e160-7cb0-43c6-b20b-73f5dce39954"), "a1662ab2-9d34-4e53-ba8b-2639b9e20857", new WindowsOptimizeCatalog.Choice[4]
			{
				new WindowsOptimizeCatalog.Choice("0", "强制省电显卡"),
				new WindowsOptimizeCatalog.Choice("1", "优化节能"),
				new WindowsOptimizeCatalog.Choice("2", "最佳性能"),
				new WindowsOptimizeCatalog.Choice("3", "最大化性能")
			}, seconds: false, checkDefinition: true);
			yield return Row("media-sharing-sleep", "共享媒体时的睡眠行为", MediaGroup, "03680956-93bc-4294-bba6-4e0f09bb717f", new WindowsOptimizeCatalog.Choice[3]
			{
				new WindowsOptimizeCatalog.Choice("0", "允许计算机睡眠"),
				new WindowsOptimizeCatalog.Choice("1", "防止空闲进入睡眠"),
				new WindowsOptimizeCatalog.Choice("2", "允许计算机进入离开模式")
			}, seconds: false, checkDefinition: true);
			yield return Row("javascript-timer", "JavaScript 计时器频率", new Guid("02f815b5-a5cf-4c84-bf20-649d1f75d3d8"), "4c793e7d-a264-42e1-87d3-7a0d2f523ccd", new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice("0", "最大电源节省量"),
				new WindowsOptimizeCatalog.Choice("1", "最高性能")
			}, seconds: false, checkDefinition: true);
			yield return Row("system-cooling", "系统散热方式", ProcessorGroup, "94d3a615-a899-4ac5-ae2b-e4d8f634367f", new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice("0", "被动（先降低处理器速度）"),
				new WindowsOptimizeCatalog.Choice("1", "主动（先加速风扇）")
			}, seconds: false, checkDefinition: true);
			yield return Row("video-playback", "播放视频时的电源策略", MediaGroup, "34c7b99f-9a6d-4b3c-8dc7-b6693b78cef4", new WindowsOptimizeCatalog.Choice[3]
			{
				new WindowsOptimizeCatalog.Choice("0", "优化视频质量"),
				new WindowsOptimizeCatalog.Choice("1", "平衡"),
				new WindowsOptimizeCatalog.Choice("2", "优化节能")
			}, seconds: false, checkDefinition: true);
			yield return Row("critical-battery-notification", "低电池电量通知", BatteryGroup, "5dbb7c9f-38e9-40d2-9749-4f8a0e9f640f", new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice("0", "关闭"),
				new WindowsOptimizeCatalog.Choice("1", "启用")
			}, seconds: false, checkDefinition: true, needsBattery: true);
			yield return Row("critical-battery-action", "关键级别电池操作", BatteryGroup, "637ea02f-bbcb-4015-8e2c-a1c7b9c0b546", new WindowsOptimizeCatalog.Choice[4]
			{
				new WindowsOptimizeCatalog.Choice("0", "不采取任何操作"),
				new WindowsOptimizeCatalog.Choice("1", "睡眠"),
				new WindowsOptimizeCatalog.Choice("2", "休眠"),
				new WindowsOptimizeCatalog.Choice("3", "关机")
			}, seconds: false, checkDefinition: true, needsBattery: true);
			yield return Row("low-battery-action", "低电量操作", BatteryGroup, "d8742dcb-3e6a-4b3c-b3fe-374623cdcf06", new WindowsOptimizeCatalog.Choice[4]
			{
				new WindowsOptimizeCatalog.Choice("0", "不采取任何操作"),
				new WindowsOptimizeCatalog.Choice("1", "睡眠"),
				new WindowsOptimizeCatalog.Choice("2", "休眠"),
				new WindowsOptimizeCatalog.Choice("3", "关机")
			}, seconds: false, checkDefinition: true, needsBattery: true);
			CS_0024_003C_003E8__locals4 = default(_003C_003Ec__DisplayClass23_1);
			WindowsOptimizeCatalog.Setting Row(string id, string name, Guid group, string value, WindowsOptimizeCatalog.Choice[] options, bool seconds = false, bool checkDefinition = false, bool needsBattery = false, bool needsWifi = false, bool legacySaver = false)
			{
				return new WindowsOptimizeCatalog.Setting("power." + id + CS_0024_003C_003E8__locals4.kind, name + CS_0024_003C_003E8__locals4.source, WindowsOptimizeCatalog.Argument.SchemeValue, 0u, 0u, options, Motion: false, 0u, new Rule(group, new Guid(value), dc, seconds, checkDefinition, needsBattery, needsWifi, legacySaver));
			}
		}
	}

	internal static string Value(Guid scheme, uint number)
	{
		return scheme.ToString("D") + ":" + WindowsOptimizeCatalog.Number(number);
	}

	internal static bool IsModernEnergySaverRaw(string raw)
	{
		if (TryValue(raw, out var scheme, out var _))
		{
			return scheme == ModernEnergySaverScope;
		}
		return false;
	}

	internal static bool TryValue(string raw, out Guid scheme, out uint number)
	{
		scheme = default(Guid);
		number = 0u;
		int length = raw.Length;
		if (length >= 38 && length <= 47 && raw[36] == ':' && WindowsOptimizeCatalog.CanonicalGuid(raw.Substring(0, 36), out scheme) && uint.TryParse(raw.AsSpan(37), out number))
		{
			return raw == Value(scheme, number);
		}
		return false;
	}

	private static bool IsKnownWirelessRule(Rule row)
	{
		if (row.RequiresWireless && row.CheckDefinition && row.Group == WirelessGroup)
		{
			return row.Setting == WirelessPowerSave;
		}
		return false;
	}

	private static bool HasKnownWirelessOption(Rule row, uint index)
	{
		if (ReadWirelessOption(row, index, out var type, out var bytes, out var value) == 0)
		{
			return RecognizeWirelessChoice(index, type, bytes, value);
		}
		return false;
	}

	private static uint ReadWirelessOption(Rule row, uint index, out uint type, out uint bytes, out Guid value)
	{
		Guid group = row.Group;
		Guid setting = row.Setting;
		bytes = 16u;
		return ReadGuidDefinition(0, ref group, ref setting, out type, index, out value, ref bytes);
	}

	internal static bool RecognizeWirelessChoice(uint index, uint type, uint bytes, Guid fingerprint)
	{
		if (type == 3 && bytes == 16 && index < WirelessSourceSignatures.Length)
		{
			return WirelessSourceSignatures[index] == fingerprint;
		}
		return false;
	}

	internal static bool RecognizeWifi(NetworkInterfaceType type, OperationalStatus status)
	{
		bool flag = type == NetworkInterfaceType.Wireless80211;
		if (flag)
		{
			flag = (((uint)(status - 1) <= 1u || status == OperationalStatus.Dormant) ? true : false);
		}
		return flag;
	}

	internal static bool ReadableSystemBattery()
	{
		if (GetSystemPowerStatus(out var status))
		{
			return RecognizeBattery(status.BatteryFlag, status.BatteryLifePercent);
		}
		return false;
	}

	internal static bool RecognizeBattery(byte batteryFlag, byte percent)
	{
		if ((batteryFlag & 0xF0) == 0)
		{
			return percent <= 100;
		}
		return false;
	}

	[DllImport("kernel32.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetSystemPowerStatus(out PowerStatus status);

	[DllImport("powrprof.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern uint PowerSettingAccessCheck(uint scope, ref Guid setting);

	[DllImport("powrprof.dll", EntryPoint = "PowerReadPossibleValue", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern uint ReadPossibleValueBytes(nint root, ref Guid group, ref Guid setting, out uint type, uint index, [Out] byte[] buffer, ref uint bytes);

	[DllImport("powrprof.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern uint PowerReadPossibleFriendlyName(nint root, ref Guid group, ref Guid setting, uint index, [Out] byte[] buffer, ref uint bytes);

	[DllImport("powrprof.dll", EntryPoint = "PowerReadPossibleValue", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern uint ReadGuidDefinition(nint root, ref Guid group, ref Guid setting, out uint type, uint index, out Guid value, ref uint bytes);

	[DllImport("powrprof.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern uint PowerReadACValueIndex(nint root, ref Guid scheme, ref Guid group, ref Guid setting, out uint index);

	[DllImport("powrprof.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern uint PowerReadDCValueIndex(nint root, ref Guid scheme, ref Guid group, ref Guid setting, out uint index);

	[DllImport("powrprof.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern uint PowerWriteACValueIndex(nint root, ref Guid scheme, ref Guid group, ref Guid setting, uint index);

	[DllImport("powrprof.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern uint PowerWriteDCValueIndex(nint root, ref Guid scheme, ref Guid group, ref Guid setting, uint index);

	[DllImport("powrprof.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern uint PowerSetActiveScheme(nint root, ref Guid scheme);
}
