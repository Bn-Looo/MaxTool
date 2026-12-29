using System;
using System.Collections.Generic;
using System.Linq;

namespace MaxTool.Core.Services;

public static class DeviceSleepHistory
{
	public const string KernelPowerProvider = "Microsoft-Windows-Kernel-Power";

	public const int Days = 7;

	public const int MaximumRecords = 256;

	private const ulong MaximumSessionUs = 604800000000uL;

	public static SleepHistorySummary Summarize(IEnumerable<KernelSleepMark> incoming, DateTime nowUtc, bool readable)
	{
		if (!readable)
		{
			return new SleepHistorySummary("unavailable", 7, Truncated: false, 0, 0, 0, 0, 0, 0, null, null);
		}
		KernelSleepMark[] array = incoming.Take(257).ToArray();
		KernelSleepMark[] array2 = (from m in array.Take(256)
			where m.RecordId > 0 && m.AtUtc <= nowUtc && m.AtUtc >= nowUtc.AddDays(-7.0)
			group m by m.RecordId into g
			select g.Distinct().ToArray() into g
			where g.Length == 1
			select g[0]).ToArray();
		List<double> list = new List<double>();
		List<double> list2 = new List<double>();
		int num = 0;
		int num2 = 0;
		int num3 = 0;
		int num4 = 0;
		foreach (IGrouping<(ulong?, ulong?), KernelSleepMark> item in from m in array2
			where (uint)(m.EventId - 506) <= 1u && m.Boot.HasValue && m.Scenario.HasValue
			group m by (Boot: m.Boot, Scenario: m.Scenario))
		{
			KernelSleepMark[] array3 = item.Where((KernelSleepMark m) => m.EventId == 506).Take(2).ToArray();
			KernelSleepMark[] array4 = item.Where((KernelSleepMark m) => m.EventId == 507).Take(2).ToArray();
			if (array3.Length != 1 || array4.Length != 1 || array3[0].RecordId >= array4[0].RecordId || array3[0].AtUtc > array4[0].AtUtc)
			{
				continue;
			}
			KernelSleepMark kernelSleepMark = array4[0];
			double? num5 = ValidDuration(kernelSleepMark.StandbyDurationUs);
			double totalSeconds = (kernelSleepMark.AtUtc - array3[0].AtUtc).TotalSeconds;
			if (num5.HasValue && Math.Abs(num5.Value - totalSeconds) > 75.0)
			{
				continue;
			}
			num++;
			if (num5.HasValue)
			{
				list.Add(num5.Value);
			}
			if (kernelSleepMark.EnteredSleep.GetValueOrDefault())
			{
				num2++;
				double? num6 = ValidDuration(kernelSleepMark.SleepDurationUs);
				if (num6.HasValue && num6.GetValueOrDefault() > 0.0 && num5.HasValue && num6.Value <= num5.Value + 1.0)
				{
					list2.Add(num6.Value);
				}
			}
			else if ((!kernelSleepMark.EnteredSleep).GetValueOrDefault())
			{
				num3++;
			}
			else
			{
				num4++;
			}
		}
		return new SleepHistorySummary((array2.Length == 0) ? "none" : "read", 7, array.Length > 256, array2.Count((KernelSleepMark m) => m.EventId == 42), array2.Count((KernelSleepMark m) => m.EventId == 107), num, num2, num3, num4, Median(list), Median(list2));
	}

	private static double? ValidDuration(ulong? microseconds)
	{
		if (microseconds.HasValue)
		{
			ulong valueOrDefault = microseconds.GetValueOrDefault();
			if (valueOrDefault <= 604800000000L)
			{
				return (double)valueOrDefault / 1000000.0;
			}
		}
		return null;
	}

	private static double? Median(List<double> values)
	{
		if (values.Count == 0)
		{
			return null;
		}
		values.Sort();
		return Math.Round((values[(values.Count - 1) / 2] + values[values.Count / 2]) / 2.0, 1);
	}
}
