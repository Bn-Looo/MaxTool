using System.Collections.Generic;

namespace MaxTool.Core.Services;

public static class HotkeyText
{
	private const uint ModAlt = 1u;

	private const uint ModControl = 2u;

	private const uint ModShift = 4u;

	private const uint ModWin = 8u;

	public static string Format(uint modifiers, uint virtualKey)
	{
		if (virtualKey == 0)
		{
			return string.Empty;
		}
		List<string> list = new List<string>(4);
		if ((modifiers & 2u) != 0)
		{
			list.Add("Ctrl");
		}
		if ((modifiers & (true ? 1u : 0u)) != 0)
		{
			list.Add("Alt");
		}
		if ((modifiers & 4u) != 0)
		{
			list.Add("Shift");
		}
		if ((modifiers & 8u) != 0)
		{
			list.Add("Win");
		}
		list.Add(KeyName(virtualKey));
		return string.Join("+", list);
	}

	public static string KeyName(uint virtualKey)
	{
		if ((virtualKey >= 65 && virtualKey <= 90) || (virtualKey >= 48 && virtualKey <= 57))
		{
			return ((char)virtualKey).ToString();
		}
		if (virtualKey >= 112 && virtualKey <= 135)
		{
			return "F" + (virtualKey - 111);
		}
		return virtualKey switch
		{
			32u => "Space", 
			13u => "Enter", 
			27u => "Esc", 
			9u => "Tab", 
			37u => "Left", 
			38u => "Up", 
			39u => "Right", 
			40u => "Down", 
			_ => $"VK_0x{virtualKey:X2}", 
		};
	}
}
