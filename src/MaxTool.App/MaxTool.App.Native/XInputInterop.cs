using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace MaxTool.App.Native;

internal static class XInputInterop
{
	private const uint Ok = 0u;

	private const int SlotCount = 4;

	private const long EmptySlotBackoffMs = 1000L;

	private const int DeadzoneTrigger = 30;

	public const XInputButtons KnownNonGuideButtonsMask = XInputButtons.DPadUp | XInputButtons.DPadDown | XInputButtons.DPadLeft | XInputButtons.DPadRight | XInputButtons.Start | XInputButtons.Back | XInputButtons.LeftThumb | XInputButtons.RightThumb | XInputButtons.LeftShoulder | XInputButtons.RightShoulder | XInputButtons.A | XInputButtons.B | XInputButtons.X | XInputButtons.Y;

	private static readonly string[] BackendNames = new string[5] { "xinput1_4.dll (#100 Ex)", "xinput1_4.dll (Std)", "xinput1_3.dll (#100 Ex)", "xinput1_3.dll (Std)", "xinput9_1_0.dll (Std)" };

	private static volatile int _backend;

	private static volatile string _activeBackendName = BackendNames[0];

	private static long _lastButtonTick;

	private static int _ignoredVirtualSlot = -1;

	private static int _ignoredSecondaryVirtualSlot = -1;

	private static int _ignoredProtocolVirtualSlot = -1;

	private static int _ignoredJoyConVirtualSlot = -1;

	private static readonly long[] SlotRetryTick = new long[4];

	private static readonly Dictionary<string, XInputButtons> ButtonAliases = new Dictionary<string, XInputButtons>(StringComparer.OrdinalIgnoreCase)
	{
		["UP"] = XInputButtons.DPadUp,
		["DPAD_UP"] = XInputButtons.DPadUp,
		["DOWN"] = XInputButtons.DPadDown,
		["DPAD_DOWN"] = XInputButtons.DPadDown,
		["LEFT"] = XInputButtons.DPadLeft,
		["DPAD_LEFT"] = XInputButtons.DPadLeft,
		["RIGHT"] = XInputButtons.DPadRight,
		["DPAD_RIGHT"] = XInputButtons.DPadRight,
		["START"] = XInputButtons.Start,
		["MENU"] = XInputButtons.Start,
		["BACK"] = XInputButtons.Back,
		["SELECT"] = XInputButtons.Back,
		["VIEW"] = XInputButtons.Back,
		["LS"] = XInputButtons.LeftThumb,
		["L3"] = XInputButtons.LeftThumb,
		["LEFT_THUMB"] = XInputButtons.LeftThumb,
		["RS"] = XInputButtons.RightThumb,
		["R3"] = XInputButtons.RightThumb,
		["RIGHT_THUMB"] = XInputButtons.RightThumb,
		["LB"] = XInputButtons.LeftShoulder,
		["L1"] = XInputButtons.LeftShoulder,
		["LEFT_SHOULDER"] = XInputButtons.LeftShoulder,
		["RB"] = XInputButtons.RightShoulder,
		["R1"] = XInputButtons.RightShoulder,
		["RIGHT_SHOULDER"] = XInputButtons.RightShoulder,
		["A"] = XInputButtons.A,
		["B"] = XInputButtons.B,
		["X"] = XInputButtons.X,
		["Y"] = XInputButtons.Y,
		["GUIDE"] = XInputButtons.Guide,
		["HOME"] = XInputButtons.Guide,
		["XBOX"] = XInputButtons.Guide
	};

	private static readonly (XInputButtons Mask, string Name)[] NameOrder = new(XInputButtons, string)[15]
	{
		(XInputButtons.Guide, "GUIDE"),
		(XInputButtons.Back, "BACK"),
		(XInputButtons.Start, "START"),
		(XInputButtons.LeftShoulder, "LB"),
		(XInputButtons.RightShoulder, "RB"),
		(XInputButtons.LeftThumb, "LS"),
		(XInputButtons.RightThumb, "RS"),
		(XInputButtons.DPadUp, "UP"),
		(XInputButtons.DPadDown, "DOWN"),
		(XInputButtons.DPadLeft, "LEFT"),
		(XInputButtons.DPadRight, "RIGHT"),
		(XInputButtons.A, "A"),
		(XInputButtons.B, "B"),
		(XInputButtons.X, "X"),
		(XInputButtons.Y, "Y")
	};

	public const uint ExtendedBackL4Mask = 65536u;

	public const uint ExtendedBackR4Mask = 131072u;

	public const uint ExtendedBackF20Mask = 262144u;

	public const uint ExtendedBackF21Mask = 524288u;

	public const uint ExtendedBackF22Mask = 1048576u;

	public const uint ExtendedBackF23Mask = 2097152u;

	public const uint ExtendedBackF24Mask = 4194304u;

	public const uint ExtendedModeKeyMask = 8388608u;

	public static string ActiveBackendName => _activeBackendName;

	[DllImport("xinput1_4.dll", EntryPoint = "#100")]
	private static extern uint GetState14Ex(uint slot, out XInputState state);

	[DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
	private static extern uint GetState14(uint slot, out XInputState state);

	[DllImport("xinput1_3.dll", EntryPoint = "#100")]
	private static extern uint GetState13Ex(uint slot, out XInputState state);

	[DllImport("xinput1_3.dll", EntryPoint = "XInputGetState")]
	private static extern uint GetState13(uint slot, out XInputState state);

	[DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")]
	private static extern uint GetState910(uint slot, out XInputState state);

	[DllImport("xinput1_4.dll", EntryPoint = "XInputSetState")]
	private static extern uint SetState14(uint slot, ref XInputVibration vibration);

	[DllImport("xinput1_3.dll", EntryPoint = "XInputSetState")]
	private static extern uint SetState13(uint slot, ref XInputVibration vibration);

	[DllImport("xinput9_1_0.dll", EntryPoint = "XInputSetState")]
	private static extern uint SetState910(uint slot, ref XInputVibration vibration);

	[StructLayout(LayoutKind.Sequential)]
	private struct XInputBatteryInformation
	{
		public byte BatteryType;
		public byte BatteryLevel;
	}

	[DllImport("xinput1_4.dll", EntryPoint = "XInputGetBatteryInformation")]
	private static extern uint GetBatteryInfo14(uint dwUserIndex, byte devType, out XInputBatteryInformation pBatteryInformation);

	[DllImport("xinput1_3.dll", EntryPoint = "XInputGetBatteryInformation")]
	private static extern uint GetBatteryInfo13(uint dwUserIndex, byte devType, out XInputBatteryInformation pBatteryInformation);

	internal static List<(int Slot, byte BatteryType, byte BatteryLevel)> TryReadWirelessBatteryStates()
	{
		List<(int, byte, byte)> list = new List<(int, byte, byte)>();
		for (int i = 0; i < 4; i++)
		{
			if (IsIgnoredSlot(i))
			{
				continue;
			}
			try
			{
				XInputBatteryInformation info;
				uint rc;
				try
				{
					rc = GetBatteryInfo14((uint)i, 0, out info);
				}
				catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
				{
					rc = GetBatteryInfo13((uint)i, 0, out info);
				}
				// BatteryType: 0=Disconnected, 1=Wired, 2=Alkaline, 3=NiMH
				if (rc == 0 && (info.BatteryType == 2 || info.BatteryType == 3))
				{
					list.Add((i, info.BatteryType, info.BatteryLevel));
				}
			}
			catch
			{
			}
		}
		return list;
	}

	private static bool IsIgnoredSlot(int slot)
	{
		if (slot != Volatile.Read(ref _ignoredVirtualSlot) && slot != Volatile.Read(ref _ignoredSecondaryVirtualSlot) && slot != Volatile.Read(ref _ignoredProtocolVirtualSlot))
		{
			return slot == Volatile.Read(ref _ignoredJoyConVirtualSlot);
		}
		return true;
	}

	internal static bool TryReadCompanionStick(int slot, out double x, out double y)
	{
		x = (y = 0.0);
		if (slot < 0 || slot >= 4 || IsIgnoredSlot(slot))
		{
			return false;
		}
		try
		{
			if (GetState14((uint)slot, out var state) != 0)
			{
				return false;
			}
			x = (double)state.Gamepad.sThumbLX / 32768.0;
			y = (double)(-state.Gamepad.sThumbLY) / 32768.0;
			return true;
		}
		catch (Exception ex) when (((ex is DllNotFoundException || ex is EntryPointNotFoundException) ? 1 : 0) != 0)
		{
			return false;
		}
	}

	public static void SetIgnoredVirtualSlot(int? slotIndex)
	{
		int value = ((slotIndex.HasValue && slotIndex.Value >= 0 && slotIndex.Value < 4) ? slotIndex.Value : (-1));
		Interlocked.Exchange(ref _ignoredVirtualSlot, value);
	}

	public static void SetIgnoredSecondaryVirtualSlot(int? slotIndex)
	{
		int value = ((slotIndex.HasValue && slotIndex.Value >= 0 && slotIndex.Value < 4) ? slotIndex.Value : (-1));
		Interlocked.Exchange(ref _ignoredSecondaryVirtualSlot, value);
	}

	public static void SetIgnoredProtocolVirtualSlot(int? slotIndex)
	{
		int value = ((slotIndex.HasValue && slotIndex.Value >= 0 && slotIndex.Value < 4) ? slotIndex.Value : (-1));
		Interlocked.Exchange(ref _ignoredProtocolVirtualSlot, value);
	}

	public static void SetIgnoredJoyConVirtualSlot(int? slotIndex)
	{
		int value = ((slotIndex.HasValue && slotIndex.Value >= 0 && slotIndex.Value < 4) ? slotIndex.Value : (-1));
		Interlocked.Exchange(ref _ignoredJoyConVirtualSlot, value);
	}

	public static void SetVibration(ushort leftMotorSpeed, ushort rightMotorSpeed)
	{
		XInputVibration xInputVibration = default(XInputVibration);
		xInputVibration.wLeftMotorSpeed = leftMotorSpeed;
		xInputVibration.wRightMotorSpeed = rightMotorSpeed;
		XInputVibration vibration = xInputVibration;
		for (int i = 0; i < 4; i++)
		{
			if (IsIgnoredSlot(i))
			{
				continue;
			}
			try
			{
				uint slot = (uint)i;
				int backend = _backend;
				if (backend == 4)
				{
					SetState910(slot, ref vibration);
				}
				else if (backend >= 2)
				{
					SetState13(slot, ref vibration);
				}
				else
				{
					SetState14(slot, ref vibration);
				}
			}
			catch
			{
			}
		}
	}

	public static bool TryGetCombinedGamepadState(out XInputGamepad combined, out int connectedCount)
	{
		int slotMask;
		return TryGetCombinedGamepadState(out combined, out connectedCount, out slotMask);
	}

	public static bool TryGetCombinedGamepadState(out XInputGamepad combined, out int connectedCount, out int slotMask)
	{
		combined = default(XInputGamepad);
		slotMask = 0;
		connectedCount = 0;
		bool flag = false;
		long tickCount = Environment.TickCount64;
		for (int i = 0; i < 4; i++)
		{
			if (IsIgnoredSlot(i) || Interlocked.Read(ref SlotRetryTick[i]) > tickCount)
			{
				continue;
			}
			if (!TryGetSingleState((uint)i, out var state))
			{
				Interlocked.Exchange(ref SlotRetryTick[i], tickCount + 1000);
				continue;
			}
			if (Interlocked.Read(ref SlotRetryTick[i]) != 0L)
			{
				Interlocked.Exchange(ref SlotRetryTick[i], 0L);
			}
			flag = true;
			slotMask |= 1 << i;
			connectedCount++;
			Merge(ref combined, state.Gamepad);
		}
		if (flag && (combined.wButtons != 0 || combined.bLeftTrigger > 30 || combined.bRightTrigger > 30))
		{
			Interlocked.Exchange(ref _lastButtonTick, Environment.TickCount64);
		}
		return flag;
	}

	private static void Merge(ref XInputGamepad combined, XInputGamepad incoming)
	{
		combined.wButtons |= incoming.wButtons;
		combined.bLeftTrigger = Math.Max(combined.bLeftTrigger, incoming.bLeftTrigger);
		combined.bRightTrigger = Math.Max(combined.bRightTrigger, incoming.bRightTrigger);
		combined.sThumbLX = LargerAxis(combined.sThumbLX, incoming.sThumbLX);
		combined.sThumbLY = LargerAxis(combined.sThumbLY, incoming.sThumbLY);
		combined.sThumbRX = LargerAxis(combined.sThumbRX, incoming.sThumbRX);
		combined.sThumbRY = LargerAxis(combined.sThumbRY, incoming.sThumbRY);
	}

	private static short LargerAxis(short current, short incoming)
	{
		if (Math.Abs((int)incoming) <= Math.Abs((int)current))
		{
			return current;
		}
		return incoming;
	}

	public static long MillisecondsSinceLastButtonOrTrigger()
	{
		long num = Interlocked.Read(ref _lastButtonTick);
		if (num > 0)
		{
			return Math.Max(0L, Environment.TickCount64 - num);
		}
		return long.MaxValue;
	}

	public static bool HasAnyActiveButtonOrTrigger(byte triggerDeadzone = 30)
	{
		if (!TryGetCombinedGamepadState(out var combined, out var _))
		{
			return false;
		}
		if (combined.wButtons == 0 && combined.bLeftTrigger <= triggerDeadzone)
		{
			return combined.bRightTrigger > triggerDeadzone;
		}
		return true;
	}

	public static bool HasAnyActiveInput(short stickDeadzone = 18000, byte triggerDeadzone = 30)
	{
		if (!TryGetCombinedGamepadState(out var combined, out var _))
		{
			return false;
		}
		if (combined.wButtons != 0 || combined.bLeftTrigger > triggerDeadzone || combined.bRightTrigger > triggerDeadzone)
		{
			return true;
		}
		if (Math.Abs((int)combined.sThumbLX) <= stickDeadzone && Math.Abs((int)combined.sThumbLY) <= stickDeadzone && Math.Abs((int)combined.sThumbRX) <= stickDeadzone)
		{
			return Math.Abs((int)combined.sThumbRY) > stickDeadzone;
		}
		return true;
	}

	private static bool TryGetSingleState(uint slot, out XInputState state)
	{
		state = default(XInputState);
		for (int i = 0; i <= 5; i++)
		{
			int backend = _backend;
			try
			{
				return backend switch
				{
					0 => (int)GetState14Ex(slot, out state), 
					1 => (int)GetState14(slot, out state), 
					2 => (int)GetState13Ex(slot, out state), 
					3 => (int)GetState13(slot, out state), 
					_ => (int)GetState910(slot, out state), 
				} == 0;
			}
			catch (DllNotFoundException)
			{
				int num;
				switch (backend)
				{
				case 0:
				case 1:
					num = 2;
					break;
				case 2:
				case 3:
					num = 4;
					break;
				default:
					num = -1;
					break;
				}
				int num2 = num;
				if (num2 < 0)
				{
					return false;
				}
				Step(backend, num2);
			}
			catch (EntryPointNotFoundException)
			{
				int num3 = backend switch
				{
					0 => 1, 
					2 => 3, 
					3 => 4, 
					_ => -1, 
				};
				if (num3 < 0)
				{
					return false;
				}
				Step(backend, num3);
			}
			catch
			{
				return false;
			}
		}
		return false;
	}

	private static void Step(int from, int to)
	{
		if (Interlocked.CompareExchange(ref _backend, to, from) == from)
		{
			_activeBackendName = BackendNames[to];
		}
	}

	public static XInputButtons ParseButtonName(string name)
	{
		if (string.IsNullOrWhiteSpace(name) || !ButtonAliases.TryGetValue(name.Trim(), out var value))
		{
			return XInputButtons.None;
		}
		return value;
	}

	public static XInputButtons CombineMask(IEnumerable<string> buttonNames)
	{
		XInputButtons xInputButtons = XInputButtons.None;
		if (buttonNames == null)
		{
			return xInputButtons;
		}
		foreach (string buttonName in buttonNames)
		{
			xInputButtons |= ParseButtonName(buttonName);
		}
		return xInputButtons;
	}

	public static uint CombineExtendedMask(IEnumerable<string>? buttonNames)
	{
		if (buttonNames == null)
		{
			return 0u;
		}
		uint num = 0u;
		foreach (string buttonName in buttonNames)
		{
			if (!string.IsNullOrWhiteSpace(buttonName))
			{
				string text = buttonName.Trim();
				if (text.Equals("MODE", StringComparison.OrdinalIgnoreCase) || text.Equals("F13", StringComparison.OrdinalIgnoreCase) || text.Equals("MENU_KEY", StringComparison.OrdinalIgnoreCase))
				{
					num |= ExtendedModeKeyMask;
					continue;
				}
				num = ((!text.Equals("L4", StringComparison.OrdinalIgnoreCase) && !text.Equals("F18", StringComparison.OrdinalIgnoreCase)) ? ((!text.Equals("R4", StringComparison.OrdinalIgnoreCase) && !text.Equals("F19", StringComparison.OrdinalIgnoreCase)) ? ((!text.Equals("F20", StringComparison.OrdinalIgnoreCase)) ? ((!text.Equals("F21", StringComparison.OrdinalIgnoreCase)) ? ((!text.Equals("F22", StringComparison.OrdinalIgnoreCase)) ? ((!text.Equals("F23", StringComparison.OrdinalIgnoreCase)) ? ((!text.Equals("F24", StringComparison.OrdinalIgnoreCase)) ? (num | (uint)ParseButtonName(text)) : (num | 0x400000u)) : (num | 0x200000u)) : (num | 0x100000u)) : (num | 0x80000u)) : (num | 0x40000u)) : (num | 0x20000u)) : (num | 0x10000u));
			}
		}
		return num;
	}

	public static List<string> ToExtendedButtonNames(uint mask)
	{
		List<string> list = ToButtonNames((XInputButtons)(mask & 0xFFFFu));
		if ((mask & 0x10000u) != 0)
		{
			list.Add("L4");
		}
		if ((mask & 0x20000u) != 0)
		{
			list.Add("R4");
		}
		if ((mask & 0x40000u) != 0)
		{
			list.Add("F20");
		}
		if ((mask & 0x80000u) != 0)
		{
			list.Add("F21");
		}
		if ((mask & 0x100000u) != 0)
		{
			list.Add("F22");
		}
		if ((mask & 0x200000u) != 0)
		{
			list.Add("F23");
		}
		if ((mask & 0x400000u) != 0)
		{
			list.Add("F24");
		}
		if ((mask & ExtendedModeKeyMask) != 0)
		{
			list.Add("MODE");
		}
		return list;
	}

	public static List<string> ToButtonNames(XInputButtons mask)
	{
		List<string> list = new List<string>();
		(XInputButtons, string)[] nameOrder = NameOrder;
		for (int i = 0; i < nameOrder.Length; i++)
		{
			(XInputButtons, string) tuple = nameOrder[i];
			if ((mask & tuple.Item1) != 0)
			{
				list.Add(tuple.Item2);
			}
		}
		return list;
	}
}
