using System.Collections.Generic;

namespace MaxTool.Core.Services;

public static class QamKeyLearnValidator
{
	public const uint ValidModifierMask = 15u;

	public const uint ModWin = 8u;

	public const uint ModShift = 4u;

	public const uint ModControl = 2u;

	public const uint ModAlt = 1u;

	private static readonly (uint Code, string Label)[] KeyNameTable = new(uint, string)[21]
	{
		(19u, "Pause"),
		(93u, "Apps"),
		(145u, "ScrollLock"),
		(166u, "BrowserBack"),
		(167u, "BrowserForward"),
		(168u, "BrowserRefresh"),
		(169u, "BrowserStop"),
		(170u, "BrowserSearch"),
		(171u, "BrowserFavorites"),
		(172u, "BrowserHome"),
		(173u, "VolumeMute"),
		(174u, "VolumeDown"),
		(175u, "VolumeUp"),
		(176u, "MediaNext"),
		(177u, "MediaPrev"),
		(178u, "MediaStop"),
		(179u, "MediaPlay"),
		(180u, "LaunchMail"),
		(181u, "LaunchMedia"),
		(182u, "LaunchApp1"),
		(183u, "LaunchApp2")
	};

	public static bool IsModifierVirtualKey(uint virtualKey)
	{
		if (virtualKey >= 160 && virtualKey <= 165)
		{
			return true;
		}
		if (virtualKey != 16 && virtualKey != 17 && virtualKey != 18 && virtualKey != 91)
		{
			return virtualKey == 92;
		}
		return true;
	}

	public static bool IsSafeBareVirtualKey(uint virtualKey)
	{
		if (virtualKey >= 112 && virtualKey <= 135)
		{
			return true;
		}
		if (virtualKey >= 166 && virtualKey <= 183)
		{
			return true;
		}
		if (virtualKey >= 224 && virtualKey <= 254)
		{
			return true;
		}
		if (virtualKey != 19 && virtualKey != 44 && virtualKey != 45 && virtualKey != 93)
		{
			return virtualKey == 145;
		}
		return true;
	}

	public static bool TryValidateLearnedKey(uint modifierMask, uint virtualKey, out string label, out string reason)
	{
		label = string.Empty;
		uint num = modifierMask & 0xFu;
		string? text = DescribeRejection(num, virtualKey);
		if (text != null)
		{
			reason = text;
			return false;
		}
		reason = string.Empty;
		label = FormatHotkeyDisplay(num, virtualKey);
		return true;
	}

	private static string? DescribeRejection(uint mask, uint virtualKey)
	{
		if (virtualKey == 0 || virtualKey > 254)
		{
			return "无效按键，请重新按下目标快捷键";
		}
		if (IsModifierVirtualKey(virtualKey))
		{
			return "请勿仅按修饰键，请按下功能键或组合键";
		}
		if (virtualKey == 27 && mask == 0)
		{
			return "Esc 键用于取消操作，不能单独绑定为侧栏快捷键";
		}
		if (virtualKey == 115 && mask == 1)
		{
			return "Alt + F4 为系统关闭窗口快捷键，请换用其他按键";
		}
		if (virtualKey == 46 && mask == 3)
		{
			return "Ctrl + Alt + Delete 为系统保留快捷键，请换用其他按键";
		}
		if (mask == 0 && !IsSafeBareVirtualKey(virtualKey))
		{
			return "为避免影响打字与游戏操作，常规按键请搭配 Ctrl / Alt / Shift / Win 组合使用，或直接按下 F1–F24 / 机身快捷键";
		}
		return null;
	}

	public static string FormatHotkeyDisplay(uint modifierMask, uint virtualKey)
	{
		uint mask = modifierMask & 0xFu;
		List<string> list = new List<string>(5);
		AddChord(list, mask, 2u, "Ctrl");
		AddChord(list, mask, 1u, "Alt");
		AddChord(list, mask, 4u, "Shift");
		AddChord(list, mask, 8u, "Win");
		list.Add(FormatVirtualKeyName(virtualKey));
		return string.Join(" + ", list);
	}

	private static void AddChord(List<string> chords, uint mask, uint flag, string name)
	{
		if ((mask & flag) != 0)
		{
			chords.Add(name);
		}
	}

	public static string FormatVirtualKeyName(uint virtualKey)
	{
		if (virtualKey >= 112 && virtualKey <= 135)
		{
			return "F" + (virtualKey - 111);
		}
		(uint, string)[] keyNameTable = KeyNameTable;
		for (int i = 0; i < keyNameTable.Length; i++)
		{
			var (num, result) = keyNameTable[i];
			if (num == virtualKey)
			{
				return result;
			}
		}
		return GyroSignalProcessor.FormatVirtualKeyLabel((int)virtualKey);
	}
}
