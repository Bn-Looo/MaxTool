using System;
using System.Collections.Generic;
using System.Linq;

namespace MaxTool.Core.Services;

public static class BatteryHealthPolicy
{
	public static double? CapacityWh(object? raw, bool zeroAllowed)
	{
		if (!(raw is uint num) || num > 500000 || !(num != 0 || zeroAllowed))
		{
			return null;
		}
		return (double)num / 1000.0;
	}

	private static bool IsPositive(double? v)
	{
		if (v.HasValue && v.GetValueOrDefault() > 0.0)
		{
			return double.IsFinite(v.Value);
		}
		return false;
	}

	private static bool IsMeasuredRemaining(double? v)
	{
		if (v.HasValue && v.GetValueOrDefault() >= 0.0)
		{
			return double.IsFinite(v.Value);
		}
		return false;
	}

	public static BatteryHealthReading Summarize(IReadOnlyList<BatteryPackReading> packs, bool? acOnline)
	{
		double? designWh = ((packs.Count > 0 && packs.All((BatteryPackReading p) => IsPositive(p.DesignWh))) ? packs.Sum((BatteryPackReading p) => p.DesignWh) : null);
		double? fullWh = ((packs.Count > 0 && packs.All((BatteryPackReading p) => IsPositive(p.FullWh))) ? packs.Sum((BatteryPackReading p) => p.FullWh) : null);
		double? remainingWh = ((packs.Count > 0 && packs.All((BatteryPackReading p) => IsMeasuredRemaining(p.RemainingWh))) ? packs.Sum((BatteryPackReading p) => p.RemainingWh) : null);
		int? num;
		if (packs.Count == 1)
		{
			int? cycleCount = packs[0].CycleCount;
			if (cycleCount.HasValue && cycleCount.GetValueOrDefault() >= 0)
			{
				num = packs[0].CycleCount;
				goto IL_0167;
			}
		}
		num = null;
		goto IL_0167;
		IL_0167:
		int? cycleCount2 = num;
		double? healthPercent = ((fullWh.HasValue && designWh.HasValue) ? new double?(Math.Round(fullWh.Value / designWh.Value * 100.0, 1)) : null);
		return new BatteryHealthReading(designWh, fullWh, remainingWh, healthPercent, cycleCount2, acOnline, (packs.Count == 0) ? "unknown" : "windows-battery");
	}

	public static BatteryBudget ForMinutes(BatteryHealthReading current, int totalMinutes)
	{
		if (totalMinutes < 15 || totalMinutes > 1440)
		{
			return new BatteryBudget(null, "invalid-duration");
		}
		if (current.AcOnline.GetValueOrDefault())
		{
			return new BatteryBudget(null, "plugged-in");
		}
		if (!current.AcOnline.HasValue || !current.RemainingWh.HasValue || !IsMeasuredRemaining(current.RemainingWh))
		{
			return new BatteryBudget(null, "missing-data");
		}
		return new BatteryBudget(Math.Round(current.RemainingWh.Value * 60.0 / (double)totalMinutes, 1), "computed");
	}
}
