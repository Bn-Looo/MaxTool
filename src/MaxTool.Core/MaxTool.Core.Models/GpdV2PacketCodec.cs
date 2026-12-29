using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace MaxTool.Core.Models;

public static class GpdV2PacketCodec
{
	public const int ConfigBufferSize = 1024;

	public const int HeaderSize = 12;

	public const int ReportSize = 64;

	private const int L4ModeOffset = 160;

	private const int L4SlotsOffset = 161;

	private const int L4SlotBase = 82;

	private const int R4ModeOffset = 356;

	private const int R4SlotsOffset = 357;

	private const int R4SlotBase = 180;

	private const int RumbleOffset = 944;

	private const int LeftDeadzoneOffset = 949;

	private const int RightDeadzoneOffset = 951;

	private const int EmulationOffset = 959;

	private const string HidLabelLines = "0000|无 / 未映射\r\n0068|F13（MaxTool 快捷侧栏）\r\n0069|F14（MaxTool 性能 OSD）\r\n006A|F15（OptiScaler Insert）\r\n006C|F17（体感触发）\r\n006D|F18（L4 快捷键专用）\r\n006E|F19（R4 快捷键专用）\r\n006F|F20（扩展背键）\r\n0070|F21（扩展背键）\r\n0071|F22（扩展背键）\r\n0072|F23（扩展背键）\r\n0073|F24（扩展背键）\r\n0049|Insert（呼出插件菜单）\r\n0046|PrintScreen（截图）\r\n0029|Esc\r\n0028|Enter\r\n002C|Space\r\n002B|Tab\r\n003A|F1\r\n003B|F2\r\n003C|F3\r\n003D|F4\r\n003E|F5\r\n003F|F6\r\n0040|F7\r\n0041|F8\r\n0042|F9\r\n0043|F10\r\n0044|F11\r\n0045|F12\r\n00E0|Left Ctrl\r\n00E1|Left Shift\r\n00E2|Left Alt\r\n00E3|Left Win\r\n0010|M\r\n0012|O\r\n000C|I";

	private const string ExtendedLabelLines = "0000|未映射\r\n8000|手柄 ↑ (D-Pad Up)\r\n8001|手柄 ↓ (D-Pad Down)\r\n8002|手柄 ← (D-Pad Left)\r\n8003|手柄 → (D-Pad Right)\r\n8004|手柄 Start\r\n8005|手柄 Select\r\n8006|Xbox / Guide 键\r\n8007|手柄 A\r\n8008|手柄 B\r\n8009|手柄 X\r\n800A|手柄 Y\r\n800B|手柄 LB (L1)\r\n800C|手柄 RB (R1)\r\n800D|手柄 LT (L2)\r\n800E|手柄 RT (R2)\r\n800F|手柄 L3 (左摇杆按下)\r\n8010|手柄 R3 (右摇杆按下)\r\n0004|A\r\n0005|B\r\n0006|C\r\n0007|D\r\n0008|E (互动)\r\n0009|F (互动)\r\n000A|G\r\n000B|H\r\n000C|I\r\n000D|J\r\n000E|K\r\n000F|L\r\n0010|M (地图)\r\n0011|N\r\n0012|O\r\n0013|P\r\n0014|Q\r\n0015|R (换弹)\r\n0016|S\r\n0017|T\r\n0018|U\r\n0019|V (近战)\r\n001A|W\r\n001B|X\r\n001C|Y\r\n001D|Z\r\n001E|1\r\n001F|2\r\n0020|3\r\n0021|4\r\n0022|5\r\n0023|6\r\n0024|7\r\n0025|8\r\n0026|9\r\n0027|0\r\n0028|Enter\r\n0029|Esc\r\n002A|Backspace\r\n002B|Tab\r\n002C|Space (跳跃/确认)\r\n002D|-\r\n002E|=\r\n0035|`\r\n003A|F1\r\n003B|F2\r\n003C|F3\r\n003D|F4\r\n003E|F5\r\n003F|F6\r\n0040|F7\r\n0041|F8\r\n0042|F9\r\n0043|F10\r\n0044|F11\r\n0045|F12\r\n0046|PrintScreen\r\n0049|Insert (菜单)\r\n004A|Home\r\n004B|PageUp\r\n004C|Delete\r\n004D|End\r\n004E|PageDown\r\n004F|→\r\n0050|←\r\n0051|↓\r\n0052|↑\r\n0068|F13 (MaxTool 侧栏)\r\n0069|F14（MaxTool 性能 OSD）\r\n006A|F15 (OptiScaler 菜单)\r\n006B|F16 (MaxTool 主界面)\r\n006C|F17 (体感触发)\r\n006D|F18 (L4 快捷键专用)\r\n006E|F19 (R4 快捷键专用)\r\n006F|F20 (扩展背键)\r\n0070|F21 (扩展背键)\r\n0071|F22 (扩展背键)\r\n0072|F23 (扩展背键)\r\n0073|F24 (扩展背键)\r\n00E0|LCtrl\r\n00E1|LShift (冲刺)\r\n00E2|LAlt\r\n00E3|LWin\r\n00E4|RCtrl\r\n00E5|RShift\r\n00E6|RAlt\r\n00E7|RWin";

	private const string ShortLabelLines = "8000|手柄↑\r\n8001|手柄↓\r\n8002|手柄←\r\n8003|手柄→\r\n8004|Start\r\n8005|Select\r\n8006|Xbox\r\n8007|手柄A\r\n8008|手柄B\r\n8009|手柄X\r\n800A|手柄Y\r\n800B|手柄LB\r\n800C|手柄RB\r\n800D|手柄LT\r\n800E|手柄RT\r\n800F|手柄L3\r\n8010|手柄R3\r\n0008|E\r\n0009|F\r\n0010|M\r\n0015|R\r\n0019|V\r\n002C|Space\r\n0049|Insert\r\n0068|F13\r\n0069|F14\r\n006A|F15\r\n006B|F16\r\n006C|F17\r\n006D|F18\r\n006E|F19\r\n006F|F20\r\n0070|F21\r\n0071|F22\r\n0072|F23\r\n0073|F24\r\n00E0|Ctrl\r\n00E1|Shift\r\n00E2|Alt\r\n00E3|Win\r\n00E4|RCtrl\r\n00E5|RShift\r\n00E6|RAlt\r\n00E7|RWin";

	private static readonly Dictionary<ushort, string> HidLabels = LoadLabelLines("0000|无 / 未映射\r\n0068|F13（MaxTool 快捷侧栏）\r\n0069|F14（MaxTool 性能 OSD）\r\n006A|F15（OptiScaler Insert）\r\n006C|F17（体感触发）\r\n006D|F18（L4 快捷键专用）\r\n006E|F19（R4 快捷键专用）\r\n006F|F20（扩展背键）\r\n0070|F21（扩展背键）\r\n0071|F22（扩展背键）\r\n0072|F23（扩展背键）\r\n0073|F24（扩展背键）\r\n0049|Insert（呼出插件菜单）\r\n0046|PrintScreen（截图）\r\n0029|Esc\r\n0028|Enter\r\n002C|Space\r\n002B|Tab\r\n003A|F1\r\n003B|F2\r\n003C|F3\r\n003D|F4\r\n003E|F5\r\n003F|F6\r\n0040|F7\r\n0041|F8\r\n0042|F9\r\n0043|F10\r\n0044|F11\r\n0045|F12\r\n00E0|Left Ctrl\r\n00E1|Left Shift\r\n00E2|Left Alt\r\n00E3|Left Win\r\n0010|M\r\n0012|O\r\n000C|I");

	private static readonly Dictionary<ushort, string> ExtendedLabels = LoadLabelLines("0000|未映射\r\n8000|手柄 ↑ (D-Pad Up)\r\n8001|手柄 ↓ (D-Pad Down)\r\n8002|手柄 ← (D-Pad Left)\r\n8003|手柄 → (D-Pad Right)\r\n8004|手柄 Start\r\n8005|手柄 Select\r\n8006|Xbox / Guide 键\r\n8007|手柄 A\r\n8008|手柄 B\r\n8009|手柄 X\r\n800A|手柄 Y\r\n800B|手柄 LB (L1)\r\n800C|手柄 RB (R1)\r\n800D|手柄 LT (L2)\r\n800E|手柄 RT (R2)\r\n800F|手柄 L3 (左摇杆按下)\r\n8010|手柄 R3 (右摇杆按下)\r\n0004|A\r\n0005|B\r\n0006|C\r\n0007|D\r\n0008|E (互动)\r\n0009|F (互动)\r\n000A|G\r\n000B|H\r\n000C|I\r\n000D|J\r\n000E|K\r\n000F|L\r\n0010|M (地图)\r\n0011|N\r\n0012|O\r\n0013|P\r\n0014|Q\r\n0015|R (换弹)\r\n0016|S\r\n0017|T\r\n0018|U\r\n0019|V (近战)\r\n001A|W\r\n001B|X\r\n001C|Y\r\n001D|Z\r\n001E|1\r\n001F|2\r\n0020|3\r\n0021|4\r\n0022|5\r\n0023|6\r\n0024|7\r\n0025|8\r\n0026|9\r\n0027|0\r\n0028|Enter\r\n0029|Esc\r\n002A|Backspace\r\n002B|Tab\r\n002C|Space (跳跃/确认)\r\n002D|-\r\n002E|=\r\n0035|`\r\n003A|F1\r\n003B|F2\r\n003C|F3\r\n003D|F4\r\n003E|F5\r\n003F|F6\r\n0040|F7\r\n0041|F8\r\n0042|F9\r\n0043|F10\r\n0044|F11\r\n0045|F12\r\n0046|PrintScreen\r\n0049|Insert (菜单)\r\n004A|Home\r\n004B|PageUp\r\n004C|Delete\r\n004D|End\r\n004E|PageDown\r\n004F|→\r\n0050|←\r\n0051|↓\r\n0052|↑\r\n0068|F13 (MaxTool 侧栏)\r\n0069|F14（MaxTool 性能 OSD）\r\n006A|F15 (OptiScaler 菜单)\r\n006B|F16 (MaxTool 主界面)\r\n006C|F17 (体感触发)\r\n006D|F18 (L4 快捷键专用)\r\n006E|F19 (R4 快捷键专用)\r\n006F|F20 (扩展背键)\r\n0070|F21 (扩展背键)\r\n0071|F22 (扩展背键)\r\n0072|F23 (扩展背键)\r\n0073|F24 (扩展背键)\r\n00E0|LCtrl\r\n00E1|LShift (冲刺)\r\n00E2|LAlt\r\n00E3|LWin\r\n00E4|RCtrl\r\n00E5|RShift\r\n00E6|RAlt\r\n00E7|RWin");

	private static readonly Dictionary<ushort, string> ShortLabels = LoadLabelLines("8000|手柄↑\r\n8001|手柄↓\r\n8002|手柄←\r\n8003|手柄→\r\n8004|Start\r\n8005|Select\r\n8006|Xbox\r\n8007|手柄A\r\n8008|手柄B\r\n8009|手柄X\r\n800A|手柄Y\r\n800B|手柄LB\r\n800C|手柄RB\r\n800D|手柄LT\r\n800E|手柄RT\r\n800F|手柄L3\r\n8010|手柄R3\r\n0008|E\r\n0009|F\r\n0010|M\r\n0015|R\r\n0019|V\r\n002C|Space\r\n0049|Insert\r\n0068|F13\r\n0069|F14\r\n006A|F15\r\n006B|F16\r\n006C|F17\r\n006D|F18\r\n006E|F19\r\n006F|F20\r\n0070|F21\r\n0071|F22\r\n0072|F23\r\n0073|F24\r\n00E0|Ctrl\r\n00E1|Shift\r\n00E2|Alt\r\n00E3|Win\r\n00E4|RCtrl\r\n00E5|RShift\r\n00E6|RAlt\r\n00E7|RWin");

	public static readonly byte[] V2Init1Payload = new byte[56]
	{
		162, 163, 160, 161, 166, 167, 164, 165, 186, 187,
		184, 185, 190, 191, 188, 189, 178, 179, 176, 177,
		182, 183, 180, 181, 138, 139, 136, 137, 142, 143,
		140, 141, 130, 131, 128, 129, 134, 135, 132, 133,
		154, 155, 152, 153, 158, 159, 156, 157, 146, 147,
		144, 145, 150, 151, 148, 149
	};

	public static readonly byte[] V2Init2Payload = new byte[4] { 208, 7, 0, 0 };

	private static Dictionary<ushort, string> LoadLabelLines(string sourceText)
	{
		Dictionary<ushort, string> dictionary = new Dictionary<ushort, string>();
		string[] array = sourceText.Split('\n');
		for (int i = 0; i < array.Length; i++)
		{
			string text = array[i].Trim();
			int num = text.IndexOf('|');
			if (text.Length != 0 && num > 0)
			{
				ushort key = Convert.ToUInt16(text.Substring(0, num), 16);
				string text2 = text;
				int num2 = num + 1;
				dictionary[key] = text2.Substring(num2, text2.Length - num2);
			}
		}
		return dictionary;
	}

	public static string ResolveKeyLabel(ushort keyCode)
	{
		if (ExtendedLabels.TryGetValue(keyCode, out string? value))
		{
			return value;
		}
		if (!HidLabels.TryGetValue(keyCode, out string? value2))
		{
			return $"HID 0x{keyCode:X4}";
		}
		return value2;
	}

	public static string ResolveShortKeyLabel(ushort keyCode)
	{
		if (!ShortLabels.TryGetValue(keyCode, out string? value))
		{
			return ResolveKeyLabel(keyCode);
		}
		return value;
	}

	public static bool IsKeyboardModifier(ushort keyCode)
	{
		if (keyCode >= 224)
		{
			return keyCode <= 231;
		}
		return false;
	}

	public static bool IsAltGrSyntheticLeftCtrl(uint virtualKey, uint scanValue, uint flags)
	{
		bool flag = scanValue == 541;
		bool flag2 = (flags & 1) != 0;
		if (virtualKey == 162)
		{
			return flag || flag2;
		}
		return false;
	}

	public static ushort MapWindowsVkToHidUsage(uint virtualKey, uint scanValue, uint flags)
	{
		if (IsAltGrSyntheticLeftCtrl(virtualKey, scanValue, flags))
		{
			return 0;
		}
		bool flag = (flags & 1) != 0;
		switch (virtualKey)
		{
		case 48u:
			return 39;
		case 13u:
			return 40;
		case 27u:
			return 41;
		case 8u:
			return 42;
		case 9u:
			return 43;
		case 32u:
			return 44;
		case 189u:
			return 45;
		case 187u:
			return 46;
		case 192u:
			return 53;
		case 44u:
			return 70;
		case 45u:
			return 73;
		case 36u:
			return 74;
		case 33u:
			return 75;
		case 46u:
			return 76;
		case 35u:
			return 77;
		case 34u:
			return 78;
		case 39u:
			return 79;
		case 37u:
			return 80;
		case 40u:
			return 81;
		case 38u:
			return 82;
		case 162u:
			return 224;
		case 160u:
			return 225;
		case 164u:
			return 226;
		case 91u:
			return 227;
		case 163u:
			return 228;
		case 161u:
			return 229;
		case 165u:
			return 230;
		case 92u:
			return 231;
		case 17u:
			return (ushort)(flag ? 228u : 224u);
		case 16u:
			return (ushort)(flag ? 229u : 225u);
		case 18u:
			return (ushort)(flag ? 230u : 226u);
		case 65u:
		case 66u:
		case 67u:
		case 68u:
		case 69u:
		case 70u:
		case 71u:
		case 72u:
		case 73u:
		case 74u:
		case 75u:
		case 76u:
		case 77u:
		case 78u:
		case 79u:
		case 80u:
		case 81u:
		case 82u:
		case 83u:
		case 84u:
		case 85u:
		case 86u:
		case 87u:
		case 88u:
		case 89u:
		case 90u:
			return (ushort)(virtualKey - 65 + 4);
		case 49u:
		case 50u:
		case 51u:
		case 52u:
		case 53u:
		case 54u:
		case 55u:
		case 56u:
		case 57u:
			return (ushort)(virtualKey - 49 + 30);
		case 112u:
		case 113u:
		case 114u:
		case 115u:
		case 116u:
		case 117u:
		case 118u:
		case 119u:
		case 120u:
		case 121u:
		case 122u:
		case 123u:
			return (ushort)(virtualKey - 112 + 58);
		case 124u:
		case 125u:
		case 126u:
		case 127u:
		case 128u:
		case 129u:
		case 130u:
		case 131u:
		case 132u:
		case 133u:
		case 134u:
		case 135u:
			return (ushort)(virtualKey - 124 + 104);
		default:
			return 0;
		}
	}

	public static string DescribeHidKey(ushort keyCode, int boardMode, int capacity)
	{
		if (capacity <= 0 || (keyCode == 0 && capacity <= 1))
		{
			return ResolveKeyLabel(0);
		}
		if (boardMode != 2 && boardMode != 6)
		{
			if (boardMode != 0 || keyCode == 0)
			{
				return ResolveKeyLabel(keyCode);
			}
			return ResolveKeyLabel(keyCode) + " (旧格式，请点应用修复)";
		}
		if (capacity == 1 || keyCode == 0)
		{
			return ResolveKeyLabel(keyCode);
		}
		return $"多键组合宏 ({capacity}槽: {ResolveKeyLabel(keyCode)}...)";
	}

	public static string DescribeCombo(IReadOnlyList<ushort> chord, int boardMode, int capacity)
	{
		if (chord.Count < 2)
		{
			return DescribeHidKey((ushort)((chord.Count == 1) ? chord[0] : 0), boardMode, capacity);
		}
		string text = string.Join(" + ", chord.Take(4).Select(ResolveShortKeyLabel));
		if (chord.Count > 4)
		{
			text += $" 等{chord.Count}键";
		}
		return "多键组合宏 (" + text + ")";
	}

	public static ushort ComputeChecksum(ReadOnlySpan<byte> cfgBlock)
	{
		EnsureConfigSize(cfgBlock, "cfgBlock");
		uint num = 0u;
		for (int i = 12; i < 1024; i++)
		{
			num += cfgBlock[i];
		}
		return (ushort)(num & 0xFFFFu);
	}

	private static void EnsureConfigSize(ReadOnlySpan<byte> rawBlock, string parameterName)
	{
		if (rawBlock.Length != 1024)
		{
			throw new ArgumentException($"Expected {1024}-byte rawBlock.", parameterName);
		}
	}

	public static bool VerifyChecksum(ReadOnlySpan<byte> cfgBlock)
	{
		if (cfgBlock.Length != 1024)
		{
			return false;
		}
		ushort num = ComputeChecksum(cfgBlock);
		ushort num2 = BinaryPrimitives.ReadUInt16LittleEndian(cfgBlock.Slice(4, 2));
		ushort num3 = BinaryPrimitives.ReadUInt16LittleEndian(cfgBlock.Slice(8, 2));
		if (num2 == num)
		{
			return num3 == (ushort)(num ^ 0xFFFF);
		}
		return false;
	}

	public static void UpdateChecksumInPlace(Span<byte> cfgBlock)
	{
		ushort num = ComputeChecksum(cfgBlock);
		BinaryPrimitives.WriteUInt16LittleEndian(cfgBlock.Slice(4, 2), num);
		BinaryPrimitives.WriteUInt16LittleEndian(cfgBlock.Slice(8, 2), (ushort)(num ^ 0xFFFFu));
	}

	public static GpdControllerConfig Decode(ReadOnlySpan<byte> cfgBlock, string firmwareX = "", string firmwareK = "")
	{
		EnsureConfigSize(cfgBlock, "cfgBlock");
		ReadOnlySpan<byte> readOnlySpan = cfgBlock.Slice(12, cfgBlock.Length - 12);
		int num = readOnlySpan[160];
		int num2 = readOnlySpan[161];
		ushort num3 = ReadUInt16At(cfgBlock, 176);
		List<ushort> list = ReadComboAt(cfgBlock, num, num2, 82);
		int num4 = readOnlySpan[356];
		int num5 = readOnlySpan[357];
		ushort num6 = ReadUInt16At(cfgBlock, 372);
		List<ushort> list2 = ReadComboAt(cfgBlock, num4, num5, 180);
		return new GpdControllerConfig
		{
			Connected = true,
			FirmwareX = firmwareX,
			FirmwareK = firmwareK,
			EmulationMode = readOnlySpan[959],
			L4Mode = num,
			L4Slots = num2,
			L4KeyCode = num3,
			L4KeyLabel = ((list.Count >= 2) ? DescribeCombo(list, num, num2) : DescribeHidKey(num3, num, num2)),
			L4ComboCodes = list,
			R4Mode = num4,
			R4Slots = num5,
			R4KeyCode = num6,
			R4KeyLabel = ((list2.Count >= 2) ? DescribeCombo(list2, num4, num5) : DescribeHidKey(num6, num4, num5)),
			R4ComboCodes = list2,
			RumbleLevel = Math.Clamp((int)readOnlySpan[944], 0, 2),
			LeftDeadzone = Math.Clamp((int)(sbyte)readOnlySpan[949], -10, 10),
			RightDeadzone = Math.Clamp((int)(sbyte)readOnlySpan[951], -10, 10),
			ChecksumValid = VerifyChecksum(cfgBlock)
		};
	}

	public static (bool SuppressGhostF14, bool SuppressGhostF15) ComputeGhostPaddleSuppression(GpdControllerConfig? cfg)
	{
		if (cfg == null || !cfg.Connected)
		{
			return (SuppressGhostF14: false, SuppressGhostF15: false);
		}
		return (SuppressGhostF14: !Assigns(cfg, 105), SuppressGhostF15: !Assigns(cfg, 106));
		static bool Assigns(GpdControllerConfig config, ushort keyCode)
		{
			if (config.L4Slots <= 0 || config.L4KeyCode != keyCode)
			{
				List<ushort> l4ComboCodes = config.L4ComboCodes;
				if ((l4ComboCodes == null || l4ComboCodes.Count <= 0 || !config.L4ComboCodes.Contains(keyCode)) && (config.R4Slots <= 0 || config.R4KeyCode != keyCode))
				{
					l4ComboCodes = config.R4ComboCodes;
					if (l4ComboCodes != null && l4ComboCodes.Count > 0)
					{
						return config.R4ComboCodes.Contains(keyCode);
					}
					return false;
				}
			}
			return true;
		}
	}

	public static void ApplyUpdateInPlace(Span<byte> cfgBlock, GpdControllerUpdateRequest patch)
	{
		EnsureConfigSize(cfgBlock, "cfgBlock");
		Span<byte> span = cfgBlock.Slice(12, cfgBlock.Length - 12);
		WriteSlotFor(cfgBlock, 160, 161, 82, patch.L4ComboCodes, patch.L4SingleHidCode);
		WriteSlotFor(cfgBlock, 356, 357, 180, patch.R4ComboCodes, patch.R4SingleHidCode);
		span[944] = (byte)Math.Clamp(patch.RumbleLevel, 0, 2);
		span[949] = (byte)(sbyte)Math.Clamp(patch.LeftDeadzone, -10, 10);
		span[951] = (byte)(sbyte)Math.Clamp(patch.RightDeadzone, -10, 10);
		UpdateChecksumInPlace(cfgBlock);
	}

	private static ushort ReadUInt16At(ReadOnlySpan<byte> rawBlock, int offsetLow)
	{
		return BinaryPrimitives.ReadUInt16LittleEndian(rawBlock.Slice(offsetLow, 2));
	}

	private static List<ushort> ReadComboAt(ReadOnlySpan<byte> cfgBlock, int boardMode, int capacity, int slotStart)
	{
		if ((boardMode != 2 && boardMode != 6) || capacity < 2 || capacity > 16)
		{
			return new List<ushort>();
		}
		int num = 12 + slotStart * 2;
		List<ushort> list = new List<ushort>(capacity);
		for (int i = 0; i < capacity; i++)
		{
			int num2 = num + i * 6;
			if (num2 + 2 > cfgBlock.Length)
			{
				break;
			}
			ushort num3 = ReadUInt16At(cfgBlock, num2);
			if (num3 == 0)
			{
				return new List<ushort>();
			}
			list.Add(num3);
		}
		if (list.Count != capacity)
		{
			return new List<ushort>();
		}
		return list;
	}

	private static void WriteSlotFor(Span<byte> cfgBlock, int modeOffset, int slotsOffset, int slotStart, IReadOnlyList<ushort>? chord, int? singleHidCode)
	{
		if (chord != null && chord.Count > 0)
		{
			List<ushort> list = NormalizeCodes(chord);
			if (list.Count >= 2)
			{
				EncodeComboMacro(cfgBlock, modeOffset, slotsOffset, slotStart, list);
				return;
			}
			if (list.Count == 1)
			{
				EncodeSingleKey(cfgBlock, modeOffset, slotsOffset, slotStart, list[0]);
				return;
			}
		}
		if (singleHidCode.HasValue)
		{
			int valueOrDefault = singleHidCode.GetValueOrDefault();
			if (valueOrDefault >= 0 && valueOrDefault <= 65535)
			{
				EncodeSingleKey(cfgBlock, modeOffset, slotsOffset, slotStart, (ushort)singleHidCode.Value);
			}
		}
	}

	private static List<ushort> NormalizeCodes(IReadOnlyList<ushort> codes)
	{
		HashSet<ushort> hashSet = new HashSet<ushort>();
		List<ushort> list = new List<ushort>();
		List<ushort> list2 = new List<ushort>();
		foreach (ushort code in codes)
		{
			if (code != 0 && hashSet.Add(code))
			{
				(IsKeyboardModifier(code) ? list : list2).Add(code);
			}
		}
		return list.Concat(list2).Take(6).ToList();
	}

	private static void EncodeComboMacro(Span<byte> cfgBlock, int modeOffset, int slotsOffset, int slotStart, IReadOnlyList<ushort> chord)
	{
		Span<byte> span = cfgBlock.Slice(12, cfgBlock.Length - 12);
		span[modeOffset] = 2;
		span[slotsOffset] = (byte)Math.Clamp(chord.Count, 1, 32);
		span[modeOffset + 2] = 0;
		span[modeOffset + 3] = 0;
		bool num = chord.Any(IsKeyboardModifier);
		bool flag = chord.Any((ushort keyCode) => !IsKeyboardModifier(keyCode));
		bool flag2 = num && flag;
		int num2 = 12 + slotStart * 2;
		for (int i = 0; i < 32; i++)
		{
			int num3 = num2 + i * 6;
			if (num3 + 6 <= cfgBlock.Length)
			{
				if (i >= chord.Count)
				{
					cfgBlock.Slice(num3, 6).Clear();
					continue;
				}
				ushort num4 = chord[i];
				bool flag3 = IsKeyboardModifier(num4);
				ushort value = (ushort)((flag2 && !flag3) ? 40u : 0u);
				ushort value2 = (ushort)((!flag2) ? 180u : (flag3 ? 240u : 140u));
				BinaryPrimitives.WriteUInt16LittleEndian(cfgBlock.Slice(num3, 2), num4);
				BinaryPrimitives.WriteUInt16LittleEndian(cfgBlock.Slice(num3 + 2, 2), value);
				BinaryPrimitives.WriteUInt16LittleEndian(cfgBlock.Slice(num3 + 4, 2), value2);
				continue;
			}
			break;
		}
	}

	private static void EncodeSingleKey(Span<byte> cfgBlock, int modeOffset, int slotsOffset, int slotStart, ushort hidCode)
	{
		Span<byte> span = cfgBlock.Slice(12, cfgBlock.Length - 12);
		span[modeOffset] = 2;
		span[slotsOffset] = ((hidCode != 0) ? ((byte)1) : ((byte)0));
		span[modeOffset + 2] = 0;
		span[modeOffset + 3] = 0;
		int num = 12 + slotStart * 2;
		BinaryPrimitives.WriteUInt16LittleEndian(cfgBlock.Slice(num, 2), hidCode);
		BinaryPrimitives.WriteUInt16LittleEndian(cfgBlock.Slice(num + 2, 2), 0);
		BinaryPrimitives.WriteUInt16LittleEndian(cfgBlock.Slice(num + 4, 2), (ushort)((hidCode != 0) ? 200u : 0u));
		for (int i = 1; i < 32; i++)
		{
			int num2 = num + i * 6;
			if (num2 + 6 <= cfgBlock.Length)
			{
				cfgBlock.Slice(num2, 6).Clear();
			}
		}
	}

	public static ushort ComputeBytesSum(ReadOnlySpan<byte> payloadBytes)
	{
		int num = 0;
		ReadOnlySpan<byte> readOnlySpan = payloadBytes;
		for (int i = 0; i < readOnlySpan.Length; i++)
		{
			byte b = readOnlySpan[i];
			num += b;
		}
		return (ushort)num;
	}

	public static void UpdateConfigHeaderChecksum(Span<byte> cfgBlock)
	{
		if (cfgBlock.Length >= 1024)
		{
			ushort num = ComputeBytesSum(cfgBlock.Slice(12, 1012));
			BinaryPrimitives.WriteUInt16LittleEndian(cfgBlock.Slice(4, 2), num);
			BinaryPrimitives.WriteUInt16LittleEndian(cfgBlock.Slice(8, 2), (ushort)(num ^ 0xFFFFu));
		}
	}

	public static byte[] BuildV2Init1Report()
	{
		byte[] array = new byte[64];
		array[0] = 1;
		array[1] = 33;
		array[2] = (byte)V2Init1Payload.Length;
		V2Init1Payload.CopyTo(array, 8);
		BinaryPrimitives.WriteUInt16LittleEndian(array.AsSpan(6, 2), ComputeBytesSum(V2Init1Payload));
		return array;
	}

	public static byte[] BuildV2Init2Report()
	{
		byte[] array = new byte[64];
		array[0] = 1;
		array[1] = 43;
		array[2] = (byte)V2Init2Payload.Length;
		V2Init2Payload.CopyTo(array, 8);
		BinaryPrimitives.WriteUInt16LittleEndian(array.AsSpan(6, 2), ComputeBytesSum(V2Init2Payload));
		return array;
	}

	public static byte[] BuildV2SimpleCommand(byte opCode, byte bytesCount = 0, bool withMagic4 = false)
	{
		byte[] array = new byte[64];
		array[0] = 1;
		array[1] = opCode;
		array[2] = bytesCount;
		if (withMagic4)
		{
			array[6] = 4;
			array[9] = 4;
		}
		return array;
	}

	public static byte[] BuildV2WritePageReport(ushort offsetLow, ReadOnlySpan<byte> payloadSlice)
	{
		int num = Math.Min(payloadSlice.Length, 56);
		byte[] array = new byte[64];
		array[0] = 1;
		array[1] = 67;
		array[2] = (byte)num;
		BinaryPrimitives.WriteUInt16LittleEndian(array.AsSpan(4, 2), offsetLow);
		BinaryPrimitives.WriteUInt16LittleEndian(array.AsSpan(6, 2), ComputeBytesSum(payloadSlice.Slice(0, num)));
		payloadSlice.Slice(0, num).CopyTo(array.AsSpan(8));
		return array;
	}

	public static bool IsValidV2Response(ReadOnlySpan<byte> answerFrame)
	{
		if (answerFrame.Length < 64 || answerFrame[8] == 226)
		{
			return false;
		}
		ushort num = BinaryPrimitives.ReadUInt16LittleEndian(answerFrame.Slice(6, 2));
		ushort num2 = ComputeBytesSum(answerFrame.Slice(8, 56));
		return num == num2;
	}

	public static bool IsValidV2DataPacket(ReadOnlySpan<byte> answerFrame)
	{
		if (answerFrame.Length < 64)
		{
			return false;
		}
		byte b = answerFrame[2];
		if (b <= 0 || b > 56)
		{
			return false;
		}
		ushort num = BinaryPrimitives.ReadUInt16LittleEndian(answerFrame.Slice(6, 2));
		ushort num2 = ComputeBytesSum(answerFrame.Slice(8, 56));
		return num == num2;
	}

	public static byte[] BuildCommandReport(byte opCode, byte lowPage = 0, byte highPage = 0)
	{
		byte[] array = new byte[64];
		array[0] = 1;
		array[1] = 165;
		array[2] = opCode;
		array[3] = 90;
		array[4] = (byte)(opCode ^ 0xFFu);
		array[5] = 0;
		array[6] = lowPage;
		array[7] = highPage;
		return array;
	}

	public static byte[] BuildWriteChunkReport(ReadOnlySpan<byte> cfgBlock, int pageNumber)
	{
		int num = pageNumber * 52;
		int length = Math.Min(52, cfgBlock.Length - num);
		byte[] array = BuildCommandReport(65, (byte)(pageNumber * 2), 0);
		cfgBlock.Slice(num, length).CopyTo(array.AsSpan(8, length));
		return array;
	}
}
