using System;

namespace MaxTool.App.Native;

internal static class StartupViewPolicy
{
	internal sealed record Decision(bool Qam, bool ShowConsole, bool LivingRoom, bool LegacyFullscreen, bool EvaluateSteam);

	internal static Decision Resolve(string? saved, bool qamRequested, bool startMinimized, bool trayPreference, bool legacyFullscreen)
	{
		if (qamRequested)
		{
			return new Decision(Qam: true, ShowConsole: false, LivingRoom: false, LegacyFullscreen: false, EvaluateSteam: false);
		}
		bool showConsole = !startMinimized && !trayPreference;
		if (string.Equals(saved, "living-room", StringComparison.OrdinalIgnoreCase))
		{
			return new Decision(Qam: false, ShowConsole: true, LivingRoom: true, LegacyFullscreen: false, EvaluateSteam: false);
		}
		if (string.Equals(saved, "steam", StringComparison.OrdinalIgnoreCase))
		{
			return new Decision(Qam: false, showConsole, LivingRoom: false, LegacyFullscreen: false, EvaluateSteam: true);
		}
		if (string.Equals(saved, "desktop", StringComparison.OrdinalIgnoreCase))
		{
			return new Decision(Qam: false, showConsole, LivingRoom: false, LegacyFullscreen: false, EvaluateSteam: false);
		}
		return new Decision(Qam: false, showConsole, LivingRoom: false, string.IsNullOrEmpty(saved) && legacyFullscreen, EvaluateSteam: false);
	}
}
