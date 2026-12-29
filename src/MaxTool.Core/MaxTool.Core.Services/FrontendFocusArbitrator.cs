namespace MaxTool.Core.Services;

public static class FrontendFocusArbitrator
{
	public const double ForegroundGraceMs = 450.0;

	public const long CloseShieldWindowMs = 350L;

	public const int CloseWaitLimitMs = 2500;

	public const int ReleaseDrainMs = 160;

	private const string QamTarget = "qam";

	private const string ConsoleTarget = "console";

	public static bool ShouldEngageCloseFocusShield(bool anyButtonOrTriggerHeld, long elapsedSinceLastButtonMs, bool escapeHeld)
	{
		if (!(anyButtonOrTriggerHeld || escapeHeld))
		{
			return WithinRecentGamepadWindow(elapsedSinceLastButtonMs);
		}
		return true;
	}

	public static string? ResolveActiveUiTarget(bool qamVisible, bool qamForeground, bool consoleVisible, bool consoleForeground, bool noForegroundOwner, bool qamBlockedByElevation = false, bool touchKeyboardVisible = false, bool qamSilentSummon = false)
	{
		if (touchKeyboardVisible)
		{
			return null;
		}
		if (qamVisible && HasQamInputContext(qamForeground, noForegroundOwner, qamSilentSummon, qamBlockedByElevation))
		{
			return "qam";
		}
		if (!consoleVisible || !HasConsoleInputContext(consoleForeground, noForegroundOwner))
		{
			return null;
		}
		return "console";
	}

	public static bool ShouldReassertQamForeground(bool qamVisible, double elapsedMs, nint activeWindow, bool qamHasForeground)
	{
		if (CanReassert(qamVisible, qamHasForeground, activeWindow))
		{
			return WithinGraceWindow(elapsedMs);
		}
		return false;
	}

	public static bool ShouldAutoDismissQamOnExternalForeground(bool qamVisible, double elapsedMs, nint activeWindow, uint activeProcessId, uint ownProcessId, bool touchKeyboardVisible, bool activeIsElevated = false, bool ownIsElevated = false, nint expectedWindow = 0)
	{
		if (!IsExternalObservationWanted(qamVisible, touchKeyboardVisible, activeWindow, activeProcessId))
		{
			return false;
		}
		if (!ReachedGraceWindow(elapsedMs))
		{
			return false;
		}
		if (activeProcessId == ownProcessId || activeWindow == expectedWindow)
		{
			return false;
		}
		if (activeIsElevated)
		{
			return ownIsElevated;
		}
		return true;
	}

	private static bool HasQamInputContext(bool qamForeground, bool noForegroundOwner, bool qamSilentSummon, bool qamBlockedByElevation)
	{
		return qamForeground || noForegroundOwner || qamSilentSummon || qamBlockedByElevation;
	}

	private static bool HasConsoleInputContext(bool consoleForeground, bool noForegroundOwner)
	{
		return consoleForeground || noForegroundOwner;
	}

	private static bool CanReassert(bool qamVisible, bool qamHasForeground, nint activeWindow)
	{
		if (qamVisible && !qamHasForeground)
		{
			return activeWindow != 0;
		}
		return false;
	}

	private static bool IsExternalObservationWanted(bool qamVisible, bool touchKeyboardVisible, nint activeWindow, uint activeProcessId)
	{
		if (qamVisible && !touchKeyboardVisible && activeWindow != 0)
		{
			return activeProcessId != 0;
		}
		return false;
	}

	private static bool WithinRecentGamepadWindow(long milliseconds)
	{
		if (milliseconds >= 0)
		{
			return milliseconds <= 350;
		}
		return false;
	}

	private static bool WithinGraceWindow(double milliseconds)
	{
		if (IsUsableElapsed(milliseconds))
		{
			return milliseconds < 450.0;
		}
		return false;
	}

	private static bool ReachedGraceWindow(double milliseconds)
	{
		if (IsUsableElapsed(milliseconds))
		{
			return milliseconds >= 450.0;
		}
		return false;
	}

	private static bool IsUsableElapsed(double milliseconds)
	{
		if (double.IsFinite(milliseconds))
		{
			return milliseconds >= 0.0;
		}
		return false;
	}
}
