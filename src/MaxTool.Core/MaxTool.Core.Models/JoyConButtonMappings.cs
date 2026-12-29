using System;
using System.Collections.Generic;

namespace MaxTool.Core.Models;

public static class JoyConButtonMappings
{
	public static readonly string[] AllPhysicalKeys = new string[18]
	{
		"UP", "DOWN", "LEFT", "RIGHT", "MINUS", "LSTICK", "L", "ZL", "CAPTURE", "B",
		"A", "Y", "X", "PLUS", "HOME", "RSTICK", "R", "ZR"
	};

	public static Dictionary<string, string> CreateDefaultDesktopBindings()
	{
		return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
		{
			["UP"] = "wheel_up",
			["DOWN"] = "wheel_down",
			["LEFT"] = "none",
			["RIGHT"] = "none",
			["MINUS"] = "none",
			["LSTICK"] = "none",
			["L"] = "mouse_right",
			["ZL"] = "mouse_right",
			["CAPTURE"] = "screenshot",
			["B"] = "mouse_left",
			["A"] = "mouse_right",
			["Y"] = "none",
			["X"] = "none",
			["PLUS"] = "none",
			["HOME"] = "none",
			["RSTICK"] = "none",
			["R"] = "mouse_left",
			["ZR"] = "mouse_left"
		};
	}

	public static Dictionary<string, string> CreateDefaultGameBindings()
	{
		return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
		{
			["UP"] = "gp:UP",
			["DOWN"] = "gp:DOWN",
			["LEFT"] = "gp:LEFT",
			["RIGHT"] = "gp:RIGHT",
			["MINUS"] = "gp:BACK",
			["LSTICK"] = "gp:L3",
			["L"] = "gp:LB",
			["ZL"] = "gp:LT",
			["CAPTURE"] = "screenshot",
			["B"] = "gp:A",
			["A"] = "gp:B",
			["Y"] = "gp:X",
			["X"] = "gp:Y",
			["PLUS"] = "gp:START",
			["HOME"] = "gp:GUIDE",
			["RSTICK"] = "gp:R3",
			["R"] = "gp:RB",
			["ZR"] = "gp:RT"
		};
	}

	public static Dictionary<string, string> Normalize(Dictionary<string, string>? raw, bool isGame)
	{
		Dictionary<string, string> dictionary = (isGame ? CreateDefaultGameBindings() : CreateDefaultDesktopBindings());
		if (raw == null || raw.Count == 0)
		{
			return dictionary;
		}
		string[] allPhysicalKeys = AllPhysicalKeys;
		foreach (string key in allPhysicalKeys)
		{
			if (raw.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value))
			{
				dictionary[key] = value.Trim();
			}
		}
		return dictionary;
	}
}
