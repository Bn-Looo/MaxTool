using System;
using MaxTool.Core.Models;

namespace MaxTool.Core.Services;

public static class TdpLockPolicy
{
	public const int MinStapmWatts = 3;

	public const int MaxStapmWatts = 120;

	public const int MaxSlowPptWatts = 130;

	public const int MaxFastPptWatts = 140;

	public static readonly TimeSpan DefaultSleepGapThreshold = TimeSpan.FromSeconds(10.0);

	public static TdpPowerTarget ComputeStageLimits(int stapmWatts, bool flatPowerLock, bool unlockThreeStagePower, int slowPptWatts, int fastPptWatts)
	{
		int num = Math.Clamp(stapmWatts, 3, 120);
		if (unlockThreeStagePower)
		{
			return new TdpPowerTarget(num, Math.Clamp(slowPptWatts, 3, 130), Math.Clamp(fastPptWatts, 3, 140));
		}
		int fastWatts = (flatPowerLock ? num : Math.Min(140, num + 2));
		return new TdpPowerTarget(num, num, fastWatts);
	}

	public static TdpPowerTarget ResolveEffectiveTarget(AppSettings config, GameEntry? game, bool acOnline)
	{
		ArgumentNullException.ThrowIfNull(config, "config");
		if (TryGetProfileWatts(config, game, out var watts))
		{
			return ComputeStageLimits(watts, config.FlatPowerLock, unlockThreeStagePower: false, watts, watts);
		}
		return ComputeStageLimits(config.CurrentTdpWatts, config.FlatPowerLock, config.UnlockThreeStagePower, config.SlowPptWatts, config.FastPptWatts);
	}

	private static bool TryGetProfileWatts(AppSettings config, GameEntry? game, out int watts)
	{
		watts = 0;
		if (game == null || !game.IsCurrentlyRunning)
		{
			return false;
		}
		if (!config.PerGameProfiles.TryGetValue(game.Id, out GamePerformanceProfile? value))
		{
			return false;
		}
		if (!value.Enabled)
		{
			return false;
		}
		if (value.TdpWatts < 3 || value.TdpWatts > 120)
		{
			return false;
		}
		watts = value.TdpWatts;
		return true;
	}

	public static int? ResolveStartupPowerLinkageWatts(AppSettings config, bool acConnectedNow, bool gameTdpActive)
	{
		ArgumentNullException.ThrowIfNull(config, "config");
		if (!config.PowerLinkageEnabled || gameTdpActive)
		{
			return null;
		}
		bool? lastAcOnlineState = config.LastAcOnlineState;
		if (lastAcOnlineState.HasValue && lastAcOnlineState.Value == acConnectedNow)
		{
			return null;
		}
		return Math.Clamp(acConnectedNow ? config.AcTdpWatts : config.BatteryTdpWatts, 3, 120);
	}

	public static bool IsSleepTimeGap(DateTime earlierUtc, DateTime laterUtc, TimeSpan? minimumGap = null)
	{
		if (earlierUtc == DateTime.MinValue)
		{
			return false;
		}
		return laterUtc - earlierUtc >= (minimumGap ?? DefaultSleepGapThreshold);
	}

	public static bool IsDisplayWakeTransition(int before, int after)
	{
		if (before == 0)
		{
			return after == 1;
		}
		return false;
	}
}
