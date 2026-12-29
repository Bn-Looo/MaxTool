using System;
using System.Collections.Generic;
using System.Linq;

namespace MaxTool.Core.Services;

public static class DisplayRefreshModeResolver
{
	public const uint PathBoostRefreshRate = 16u;

	public const uint PathActive = 1u;

	private static int RatioToHz(uint numerator, uint denominator)
	{
		if (denominator != 0)
		{
			return (int)Math.Round((double)numerator / (double)denominator);
		}
		return 0;
	}

	public static int ResolveDynamicCeilingHz(IReadOnlyCollection<int>? supportedRates, bool currentlyDynamic, int currentRefreshHz)
	{
		int num = 0;
		if (supportedRates != null && supportedRates.Count > 0)
		{
			foreach (int supportedRate in supportedRates)
			{
				if (supportedRate >= 100 && supportedRate % 2 == 0 && supportedRates.Contains(supportedRate / 2) && supportedRate > num)
				{
					num = supportedRate;
				}
			}
		}
		if (num > 0)
		{
			return num;
		}
		if (!currentlyDynamic || currentRefreshHz < 100)
		{
			return 0;
		}
		return currentRefreshHz;
	}

	public static DisplayRefreshModeInfo ResolveFromCcd(uint pathFlags, uint targetRateNumerator, uint targetRateDenominator, uint targetModeVSyncNumerator, uint targetModeVSyncDenominator, int fallbackDevModeHz)
	{
		int num = RatioToHz(targetRateNumerator, targetRateDenominator);
		int num2 = RatioToHz(targetModeVSyncNumerator, targetModeVSyncDenominator);
		if ((pathFlags & 0x10) == 0)
		{
			int num3 = ((num > 0) ? num : ((fallbackDevModeHz > 0) ? fallbackDevModeHz : num2));
			return new DisplayRefreshModeInfo(num3, num3, IsDynamicRefreshRate: false);
		}
		int num4 = ((num2 > 0) ? num2 : ((num > 0) ? (num * 2) : Math.Max(60, fallbackDevModeHz)));
		int baseRefreshRateHz = ((num > 0 && num < num4) ? num : Math.Max(30, num4 / 2));
		return new DisplayRefreshModeInfo(num4, baseRefreshRateHz, IsDynamicRefreshRate: true);
	}
}
