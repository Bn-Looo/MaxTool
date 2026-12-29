using System;

namespace MaxTool.Core.Services;

public static class DockPerformanceEvidence
{
	public static DockPerformanceDelta Compare(DockPerformanceSample? previous, DockPerformanceSample? current)
	{
		if ((object?)previous == null || (object?)current == null || previous.Id == current.Id)
		{
			return new DockPerformanceDelta("need-two", null, null, null);
		}
		if (previous.Conditions != current.Conditions)
		{
			return new DockPerformanceDelta("different-conditions", null, null, null);
		}
		return new DockPerformanceDelta("comparable", Math.Round(current.TempC - previous.TempC, 1), Math.Round(current.Watts - previous.Watts, 1), Math.Round(current.LowFps - previous.LowFps, 1));
	}
}
