using System;
using System.Linq;

namespace MaxTool.Core.Services;

public static class GameProcessProtection
{
	private static readonly string[] Names = new string[42]
	{
		"MaxTool", "Max3-Tool", "HandheldCtrl", "LosslessScaling", "PresentMon", "RTSS", "CapFrameX", "NVIDIA Overlay", "NVIDIA Share", "NVIDIA App",
		"nvcontainer", "nvdisplay.container", "nvsphelper", "nvbackend", "nvstream", "NVIDIA Web Helper", "NVIDIA Broadcast", "nvfbc", "FrameView", "obs64",
		"obs32", "obs-browser", "GameBar", "GameOverlayUI", "DiscordHook", "ReLive", "RadeonSoftware", "AMDRSServ", "MSIAfterburner", "Overwolf",
		"GameCapture", "steam", "EpicGamesLauncher", "launcher_main", "KRInstallExternal", "KRSDKExternal", "KRWebClient", "KRWebRender", "UnityCrashHandler", "manjuu_sdk_browser",
		"Wuthering Waves", "AzurPromilia"
	};

	private static readonly string[] Locations = new string[11]
	{
		"\\steamapps\\common\\", "\\epic games\\", "\\xboxgames\\", "\\gog galaxy\\games\\", "\\binaries\\win64\\", "\\binaries\\win32\\", "\\NVIDIA Corporation\\", "\\Lossless Scaling\\", "\\obs-studio\\", "\\RivaTuner Statistics Server\\",
		"\\MaxTool\\"
	};

	public static bool Matches(string name, string? path)
	{
		string name2 = name;
		if (string.IsNullOrWhiteSpace(name2))
		{
			return true;
		}
		if (name2.Contains("shipping", StringComparison.OrdinalIgnoreCase) || name2.Contains("launcher", StringComparison.OrdinalIgnoreCase) || Names.Any((string prefix) => name2.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
		{
			return true;
		}
		if (string.IsNullOrWhiteSpace(path))
		{
			return false;
		}
		string normalized = path.Replace('/', '\\');
		return Locations.Any((string marker) => normalized.Contains(marker, StringComparison.OrdinalIgnoreCase));
	}
}
