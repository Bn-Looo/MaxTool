using System;
using System.Collections.Generic;

namespace MaxTool.Core.Models;

public sealed class GamepadKeymapConfig
{
	public static readonly string[] AllControls = new string[24]
	{
		"LS_UP", "LS_DOWN", "LS_LEFT", "LS_RIGHT", "L3",
		"RS_UP", "RS_DOWN", "RS_LEFT", "RS_RIGHT", "R3",
		"DPAD_UP", "DPAD_DOWN", "DPAD_LEFT", "DPAD_RIGHT",
		"A", "B", "X", "Y", "LB", "RB", "LT", "RT", "BACK", "START"
	};

	public static readonly HashSet<string> ValidStickModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"off", "keys", "mouse", "scroll"
	};

	private static readonly Dictionary<string, ushort> NamedKeys = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase)
	{
		["SPACE"] = 0x20,
		["ENTER"] = 0x0D,
		["ESC"] = 0x1B,
		["TAB"] = 0x09,
		["BACKSPACE"] = 0x08,
		["SHIFT"] = 0xA0,
		["LSHIFT"] = 0xA0,
		["RSHIFT"] = 0xA1,
		["CTRL"] = 0xA2,
		["LCTRL"] = 0xA2,
		["RCTRL"] = 0xA3,
		["ALT"] = 0xA4,
		["LALT"] = 0xA4,
		["RALT"] = 0xA5,
		["CAPSLOCK"] = 0x14,
		["UP"] = 0x26,
		["DOWN"] = 0x28,
		["LEFT"] = 0x25,
		["RIGHT"] = 0x27,
		["INSERT"] = 0x2D,
		["DELETE"] = 0x2E,
		["HOME"] = 0x24,
		["END"] = 0x23,
		["PGUP"] = 0x21,
		["PGDN"] = 0x22,
		["MINUS"] = 0xBD,
		["EQUAL"] = 0xBB,
		["LBRACKET"] = 0xDB,
		["RBRACKET"] = 0xDD,
		["BACKSLASH"] = 0xDC,
		["SEMICOLON"] = 0xBA,
		["QUOTE"] = 0xDE,
		["COMMA"] = 0xBC,
		["PERIOD"] = 0xBE,
		["SLASH"] = 0xBF,
		["TILDE"] = 0xC0
	};

	private static readonly HashSet<string> ValidMouseTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"LEFT", "RIGHT", "MIDDLE", "X1", "X2", "WHEEL_UP", "WHEEL_DOWN"
	};

	public bool Enabled { get; set; }

	public string ActivePreset { get; set; } = "wasd_fps";

	public string LeftStickMode { get; set; } = "keys";

	public string RightStickMode { get; set; } = "mouse";

	public int StickDeadzonePercent { get; set; } = 28;

	public int MouseSensitivity { get; set; } = 100;

	public Dictionary<string, string> Bindings { get; set; } = CreatePresetBindings("wasd_fps");

	public static Dictionary<string, string> CreatePresetBindings(string? preset)
	{
		Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (string id in AllControls)
		{
			map[id] = "";
		}
		switch (preset?.Trim().ToLowerInvariant())
		{
		case "empty":
		case "clear":
			return map;
		case "wasd_only":
			map["LS_UP"] = "KEY:W";
			map["LS_DOWN"] = "KEY:S";
			map["LS_LEFT"] = "KEY:A";
			map["LS_RIGHT"] = "KEY:D";
			return map;
		case "arrows_retro":
			map["LS_UP"] = "KEY:UP";
			map["LS_DOWN"] = "KEY:DOWN";
			map["LS_LEFT"] = "KEY:LEFT";
			map["LS_RIGHT"] = "KEY:RIGHT";
			map["DPAD_UP"] = "KEY:UP";
			map["DPAD_DOWN"] = "KEY:DOWN";
			map["DPAD_LEFT"] = "KEY:LEFT";
			map["DPAD_RIGHT"] = "KEY:RIGHT";
			map["A"] = "KEY:ENTER";
			map["B"] = "KEY:ESC";
			map["X"] = "KEY:Z";
			map["Y"] = "KEY:X";
			map["LB"] = "KEY:SHIFT";
			map["RB"] = "KEY:CTRL";
			map["BACK"] = "KEY:TAB";
			map["START"] = "KEY:ENTER";
			return map;
		default:
			map["LS_UP"] = "KEY:W";
			map["LS_DOWN"] = "KEY:S";
			map["LS_LEFT"] = "KEY:A";
			map["LS_RIGHT"] = "KEY:D";
			map["L3"] = "KEY:SHIFT";
			map["R3"] = "KEY:C";
			map["DPAD_UP"] = "KEY:1";
			map["DPAD_DOWN"] = "KEY:2";
			map["DPAD_LEFT"] = "KEY:3";
			map["DPAD_RIGHT"] = "KEY:4";
			map["A"] = "KEY:SPACE";
			map["B"] = "KEY:ESC";
			map["X"] = "KEY:R";
			map["Y"] = "KEY:E";
			map["LB"] = "KEY:Q";
			map["RB"] = "KEY:F";
			map["LT"] = "MOUSE:RIGHT";
			map["RT"] = "MOUSE:LEFT";
			map["BACK"] = "KEY:TAB";
			map["START"] = "KEY:ESC";
			return map;
		}
	}

	public static string NormalizeStickMode(string? mode, string fallback)
	{
		string candidate = (mode ?? "").Trim().ToLowerInvariant();
		return ValidStickModes.Contains(candidate) ? candidate : fallback;
	}

	public static string NormalizeToken(string? token)
	{
		if (string.IsNullOrWhiteSpace(token))
		{
			return "";
		}
		string trimmed = token.Trim().ToUpperInvariant();
		return TryParseTarget(trimmed, out _, out _) ? trimmed : "";
	}

	public static GamepadKeymapConfig Normalize(GamepadKeymapConfig? cfg)
	{
		if (cfg == null)
		{
			return new GamepadKeymapConfig();
		}
		string preset = (cfg.ActivePreset ?? "wasd_fps").Trim().ToLowerInvariant();
		if (preset != "wasd_only" && preset != "wasd_fps" && preset != "arrows_retro" && preset != "custom" && preset != "empty")
		{
			preset = "custom";
		}
		Dictionary<string, string> bindings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (string id in AllControls)
		{
			string val = "";
			if (cfg.Bindings != null && cfg.Bindings.TryGetValue(id, out string? raw))
			{
				val = NormalizeToken(raw);
			}
			bindings[id] = val;
		}
		return new GamepadKeymapConfig
		{
			Enabled = cfg.Enabled,
			ActivePreset = preset,
			LeftStickMode = NormalizeStickMode(cfg.LeftStickMode, "keys"),
			RightStickMode = NormalizeStickMode(cfg.RightStickMode, "mouse"),
			StickDeadzonePercent = Math.Clamp(cfg.StickDeadzonePercent == 0 ? 28 : cfg.StickDeadzonePercent, 10, 65),
			MouseSensitivity = Math.Clamp(cfg.MouseSensitivity == 0 ? 100 : cfg.MouseSensitivity, 20, 300),
			Bindings = bindings
		};
	}

	public static bool TryParseTarget(string? token, out ushort vk, out string? mouseToken)
	{
		vk = 0;
		mouseToken = null;
		if (string.IsNullOrWhiteSpace(token))
		{
			return false;
		}
		string t = token.Trim().ToUpperInvariant();
		if (t.StartsWith("MOUSE:", StringComparison.Ordinal))
		{
			string m = t.Substring(6);
			if (ValidMouseTokens.Contains(m))
			{
				mouseToken = m;
				return true;
			}
			return false;
		}
		if (!t.StartsWith("KEY:", StringComparison.Ordinal))
		{
			return false;
		}
		string k = t.Substring(4);
		if (k.Length == 1)
		{
			char ch = k[0];
			if ((ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9'))
			{
				vk = ch;
				return true;
			}
			return false;
		}
		if (k.StartsWith("F", StringComparison.Ordinal) && int.TryParse(k.Substring(1), out int fNum) && fNum >= 1 && fNum <= 12)
		{
			vk = (ushort)(0x6F + fNum);
			return true;
		}
		if (k.StartsWith("VK_", StringComparison.Ordinal) && int.TryParse(k.Substring(3), out int vkNum) && vkNum >= 1 && vkNum <= 254)
		{
			vk = (ushort)vkNum;
			return true;
		}
		if (NamedKeys.TryGetValue(k, out ushort named))
		{
			vk = named;
			return true;
		}
		return false;
	}
}
