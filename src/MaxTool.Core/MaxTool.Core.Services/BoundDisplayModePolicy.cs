using System;
using System.Collections.Generic;
using System.Linq;

namespace MaxTool.Core.Services;

public static class BoundDisplayModePolicy
{
	public static bool EquivalentHz(double first, double second)
	{
		if (double.IsFinite(first) && double.IsFinite(second) && first > 0.0 && second > 0.0)
		{
			return Math.Abs(first - second) <= Math.Clamp(Math.Max(first, second) * 0.0011, 0.1, 0.4);
		}
		return false;
	}

	public static int PickRefresh(IEnumerable<int> supported, double previousHz, int? maximumHz = null)
	{
		int[] array = (from hz in supported.Distinct()
			where hz > 0 && (!maximumHz.HasValue || hz <= maximumHz.Value)
			select hz).ToArray();
		if (array.Length == 0 || !double.IsFinite(previousHz) || previousHz <= 0.0)
		{
			return 0;
		}
		return (from hz in array
			orderby !EquivalentHz(hz, previousHz), Math.Abs((double)hz - previousHz), hz
			select hz).First();
	}

	public static bool VerifiedMode(string? target, string? observedTarget, int width, int height, int actualWidth, int actualHeight, double requestedHz, double actualHz, bool requestedDynamic, bool actualDynamic)
	{
		if (IsSameSelection(target, observedTarget) && width == actualWidth && height == actualHeight && requestedDynamic == actualDynamic)
		{
			return EquivalentHz(requestedHz, actualHz);
		}
		return false;
	}

	public static bool IsSameSelection(string? observed, string? submitted)
	{
		if (!string.IsNullOrEmpty(observed))
		{
			return string.Equals(observed, submitted, StringComparison.Ordinal);
		}
		return false;
	}
}
