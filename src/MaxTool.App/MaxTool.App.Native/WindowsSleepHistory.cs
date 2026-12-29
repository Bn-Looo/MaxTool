using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Runtime.InteropServices;
using MaxTool.Core.Services;

namespace MaxTool.App.Native;

internal static class WindowsSleepHistory
{
	[StructLayout(LayoutKind.Explicit, Size = 128)]
	private struct PowerCapabilities
	{
		[FieldOffset(5)]
		internal byte SystemS3;

		[FieldOffset(6)]
		internal byte SystemS4;

		[FieldOffset(8)]
		internal byte HiberFilePresent;
	}

	[DllImport("powrprof.dll", ExactSpelling = true)]
	[return: MarshalAs(UnmanagedType.U1)]
	private static extern bool GetPwrCapabilities(out PowerCapabilities caps);

	internal static SleepSupport ReadSupport()
	{
		try
		{
			PowerCapabilities caps;
			return (GetPwrCapabilities(out caps) && caps.SystemS3 <= 1 && caps.SystemS4 <= 1 && caps.HiberFilePresent <= 1) ? new SleepSupport(caps.SystemS3 != 0, caps.SystemS4 != 0, caps.HiberFilePresent != 0) : new SleepSupport(null, null, null);
		}
		catch (Exception ex) when (((ex is EntryPointNotFoundException || ex is DllNotFoundException) ? 1 : 0) != 0)
		{
			return new SleepSupport(null, null, null);
		}
	}

	internal static SleepHistorySummary ReadHistory(DateTime nowUtc)
	{
		try
		{
			using EventLogPropertySelector propertySelector = new EventLogPropertySelector(new string[5] { "Event/EventData/Data[@Name='BootId']", "Event/EventData/Data[@Name='ScenarioInstanceIdV2']", "Event/EventData/Data[@Name='SleepEntered']", "Event/EventData/Data[@Name='DurationInUs']", "Event/EventData/Data[@Name='SleepDurationInUs']" });
			long value = (long)TimeSpan.FromDays(7.0).TotalMilliseconds;
			using EventLogReader eventLogReader = new EventLogReader(new EventLogQuery("System", PathType.LogName, $"*[System[Provider[@Name='{"Microsoft-Windows-Kernel-Power"}'] and (EventID=42 or EventID=107 or EventID=506 or EventID=507) and TimeCreated[timediff(@SystemTime) <= {value}]]]")
			{
				ReverseDirection = true
			});
			List<KernelSleepMark> list = new List<KernelSleepMark>();
			for (int i = 0; i <= 256; i++)
			{
				using EventRecord eventRecord = eventLogReader.ReadEvent(TimeSpan.FromMilliseconds(200.0));
				if (eventRecord == null)
				{
					break;
				}
				if (!(eventRecord is EventLogRecord eventLogRecord))
				{
					continue;
				}
				long? recordId = eventRecord.RecordId;
				if (!recordId.HasValue)
				{
					continue;
				}
				long valueOrDefault = recordId.GetValueOrDefault();
				DateTime? timeCreated = eventRecord.TimeCreated;
				if (!timeCreated.HasValue)
				{
					continue;
				}
				DateTime valueOrDefault2 = timeCreated.GetValueOrDefault();
				int id = eventRecord.Id;
				if (id == 42 || id == 107)
				{
					list.Add(new KernelSleepMark(eventRecord.Id, valueOrDefault, valueOrDefault2.ToUniversalTime(), null, null, null, null, null));
					continue;
				}
				IList<object> propertyValues = eventLogRecord.GetPropertyValues(propertySelector);
				if (propertyValues.Count == 5)
				{
					list.Add(new KernelSleepMark(eventRecord.Id, valueOrDefault, valueOrDefault2.ToUniversalTime(), AsNumber(propertyValues[0]), AsNumber(propertyValues[1]), AsBoolean(propertyValues[2]), AsNumber(propertyValues[3]), AsNumber(propertyValues[4])));
				}
				continue;
			}
			return DeviceSleepHistory.Summarize(list, nowUtc, readable: true);
		}
		catch (Exception ex) when (((ex is EventLogException || ex is ArgumentException || ex is UnauthorizedAccessException || ex is InvalidOperationException) ? 1 : 0) != 0)
		{
			return DeviceSleepHistory.Summarize(Array.Empty<KernelSleepMark>(), nowUtc, readable: false);
		}
	}

	private static ulong? AsNumber(object? value)
	{
		if (!(value is ulong))
		{
			if (!(value is uint num))
			{
				if (!(value is long num2))
				{
					if (!(value is int num3))
					{
						if (value is string s && ulong.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var result))
						{
							return result;
						}
					}
					else
					{
						int num4 = num3;
						if (num4 >= 0)
						{
							return (ulong)num4;
						}
					}
				}
				else
				{
					long num5 = num2;
					if (num5 >= 0)
					{
						return (ulong)num5;
					}
				}
				return null;
			}
			return num;
		}
		return (ulong)value;
	}

	private static bool? AsBoolean(object? value)
	{
		if (value is bool)
		{
			return (bool)value;
		}
		if (value is string value2 && bool.TryParse(value2, out var result))
		{
			return result;
		}
		return AsNumber(value) switch
		{
			0uL => false, 
			1uL => true, 
			_ => null, 
		};
	}
}
