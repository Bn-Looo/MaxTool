using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MaxTool.App.Native;

public static class AmdRsrService
{
	private struct INPUT
	{
		public uint Type;

		public InputUnion Union;
	}

	[StructLayout(LayoutKind.Explicit)]
	private struct InputUnion
	{
		[FieldOffset(0)]
		public KEYBDINPUT Ki;

		[FieldOffset(0)]
		public MOUSEINPUT Mi;
	}

	private struct KEYBDINPUT
	{
		public KEYBDINPUT() { }

		public ushort WVk;

		public ushort WScan = default;

		public uint DwFlags;

		public uint Time = default;

		public nuint DwExtraInfo = default;
	}

	private struct MOUSEINPUT
	{
		public MOUSEINPUT() { }

		public int Dx = default;

		public int Dy = default;

		public uint MouseData = default;

		public uint DwFlags = default;

		public uint Time = default;

		public nuint DwExtraInfo = default;
	}

	private const uint INPUT_KEYBOARD = 1u;

	private const uint KEYEVENTF_KEYUP = 2u;

	private const ushort VK_MENU = 18;

	private const ushort VK_U = 85;

	private static bool _cachedDriverRunning;

	private static long _cachedDriverTick;

	[DllImport("user32.dll", SetLastError = true)]
	private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

	public static bool IsAmdDriverRunning()
	{
		long tickCount = Environment.TickCount64;
		if (_cachedDriverTick != 0L && tickCount - _cachedDriverTick < 15000)
		{
			return _cachedDriverRunning;
		}
		bool flag = false;
		try
		{
			string[] array = new string[3] { "RadeonSoftware", "AMDRSServ", "atiesrxx" };
			for (int i = 0; i < array.Length; i++)
			{
				Process[] processesByName = Process.GetProcessesByName(array[i]);
				bool flag2 = processesByName.Length != 0;
				Process[] array2 = processesByName;
				for (int j = 0; j < array2.Length; j++)
				{
					array2[j].Dispose();
				}
				if (flag2)
				{
					flag = true;
					break;
				}
			}
		}
		catch
		{
		}
		_cachedDriverRunning = flag;
		_cachedDriverTick = tickCount;
		return flag;
	}

	public static AmdRsrToggleResult TriggerRsrToggle()
	{
		bool flag = IsAmdDriverRunning();
		try
		{
			INPUT[] array = new INPUT[4]
			{
				MakeKey(18, keyUp: false),
				MakeKey(85, keyUp: false),
				MakeKey(85, keyUp: true),
				MakeKey(18, keyUp: true)
			};
			uint num = SendInput((uint)array.Length, array, Marshal.SizeOf<INPUT>());
			if (num == array.Length)
			{
				string message = (flag ? "已向 AMD Adrenalin 发送 RSR 超分切换热键 (Alt+U)" : "已发送 Alt+U（未检测到 AMD Adrenalin 后台进程，如未生效请确认已在驱动中开启热键）");
				return new AmdRsrToggleResult(Ok: true, flag, message);
			}
			return new AmdRsrToggleResult(Ok: false, flag, $"SendInput 仅发送 {num}/{array.Length} 个按键事件");
		}
		catch (Exception ex)
		{
			return new AmdRsrToggleResult(Ok: false, flag, "发送 RSR 切换热键失败: " + ex.Message);
		}
	}

	private static INPUT MakeKey(ushort vk, bool keyUp)
	{
		INPUT result = default(INPUT);
		result.Type = 1u;
		result.Union = new InputUnion
		{
			Ki = new KEYBDINPUT
			{
				WVk = vk,
				DwFlags = (keyUp ? 2u : 0u)
			}
		};
		return result;
	}
}
