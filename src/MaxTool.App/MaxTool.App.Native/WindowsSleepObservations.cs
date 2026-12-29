using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Runtime.InteropServices;
using MaxTool.Core.Services;

namespace MaxTool.App.Native;

internal static class WindowsSleepObservations
{
	[DllImport("kernel32.dll", ExactSpelling = true)]
	private static extern ulong GetTickCount64();

	[DllImport("kernel32.dll", ExactSpelling = true)]
	private static extern void QueryUnbiasedInterruptTimePrecise(out ulong unbiasedInterruptTime);

	public static SleepInterruptClock? ReadInterruptClock()
	{
		try
		{
			ulong tickCount = GetTickCount64();
			QueryUnbiasedInterruptTimePrecise(out var unbiasedInterruptTime);
			ulong tickCount2 = GetTickCount64();
			return (tickCount2 >= tickCount && tickCount2 - tickCount <= 25) ? new SleepInterruptClock?(new SleepInterruptClock(tickCount2 * 10000, unbiasedInterruptTime)) : null;
		}
		catch (EntryPointNotFoundException)
		{
			return null;
		}
	}

	public static WindowsWakeEvidence ReadWake(DeviceSleepReport? report)
	{
		if ((object?)report == null || !report.SuspendedUtc.HasValue || report.ResumedWithoutSuspend)
		{
			return new WindowsWakeEvidence("not-paired");
		}
		try
		{
			string value = report.ResumedUtc.ToUniversalTime().AddMinutes(-2.0).ToString("O", CultureInfo.InvariantCulture);
			string value2 = report.ResumedUtc.ToUniversalTime().AddMinutes(2.0).ToString("O", CultureInfo.InvariantCulture);
			using EventLogReader eventLogReader = new EventLogReader(new EventLogQuery("System", PathType.LogName, $"*[System[Provider[@Name='{"Microsoft-Windows-Power-Troubleshooter"}'] and (EventID=1) and TimeCreated[@SystemTime >= '{value}' and @SystemTime <= '{value2}']]]")
			{
				ReverseDirection = true,
				TolerateQueryErrors = false
			});
			List<string> list = new List<string>();
			for (int i = 0; i < 16; i++)
			{
				using EventRecord eventRecord = eventLogReader.ReadEvent(TimeSpan.FromMilliseconds(100.0));
				if (eventRecord == null)
				{
					break;
				}
				list.Add(eventRecord.ToXml());
				continue;
			}
			return SleepQualityEvidence.FindWake(report, list);
		}
		catch (Exception ex) when (((ex is EventLogException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException) ? 1 : 0) != 0)
		{
			return new WindowsWakeEvidence("unavailable");
		}
	}
}
