using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Linq;
using System.Security;
using MaxTool.Core.Services;

namespace MaxTool.App.Native;

internal static class WindowsStandby507Reader
{
	internal static Standby507Result Read(bool requested, DeviceSleepReport? report)
	{
		try
		{
			return Standby507Evidence.ReadProjected(requested, ((object?)report == null || report.ResumedWithoutSuspend) ? null : report.SuspendedUtc?.ToUniversalTime(), report?.ResumedUtc.ToUniversalTime(), report?.BeforeOnBattery ?? false, ReadBounded);
		}
		catch (Exception ex) when (((ex is EventLogException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException || ex is SecurityException) ? 1 : 0) != 0)
		{
			return new Standby507Result("unavailable");
		}
	}

	private static IReadOnlyList<Standby507Evidence.Mark?> ReadBounded(DateTime startUtc, DateTime endUtc)
	{
		List<Standby507Evidence.Mark?> list = new List<Standby507Evidence.Mark?>();
		string[] array = new string[13]
		{
			"BootId", "ScenarioInstanceIdV2", "DurationInUs", "DripsResidencyInUs", "AudioPlaying", "Reason", "PowerStateAc", "SleepEntered", "SleepDurationInUs", "SleepEnergyCapacityAtStart",
			"SleepEnergyCapacityAtEnd", "SleepFullEnergyCapacityAtStart", "SleepFullEnergyCapacityAtEnd"
		};
		using EventLogPropertySelector propertySelector = new EventLogPropertySelector(array.Select((string k) => "Event/EventData/Data[@Name='" + k + "']"));
		(int, DateTime)[] array2 = new(int, DateTime)[2]
		{
			(506, startUtc),
			(507, endUtc)
		};
		for (int i = 0; i < array2.Length; i++)
		{
			(int, DateTime) tuple = array2[i];
			int item = tuple.Item1;
			DateTime item2 = tuple.Item2;
			string value = item2.AddSeconds(-30.0).ToString("O", CultureInfo.InvariantCulture);
			string value2 = item2.AddSeconds(30.0).ToString("O", CultureInfo.InvariantCulture);
			using EventLogReader eventLogReader = new EventLogReader(new EventLogQuery("System", PathType.LogName, $"*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID={item} and TimeCreated[@SystemTime >= '{value}' and @SystemTime <= '{value2}']]]")
			{
				ReverseDirection = true,
				TolerateQueryErrors = false
			});
			for (int j = 0; j < 9; j++)
			{
				using EventRecord eventRecord = eventLogReader.ReadEvent(TimeSpan.FromMilliseconds(150.0));
				if (eventRecord == null)
				{
					break;
				}
				if (j == 8)
				{
					return new Standby507Evidence.Mark[17];
				}
				if (!(eventRecord is EventLogRecord eventLogRecord) || eventLogRecord.Id != item)
				{
					continue;
				}
				long? recordId = eventLogRecord.RecordId;
				if (!recordId.HasValue || recordId.GetValueOrDefault() <= 0)
				{
					continue;
				}
				DateTime? timeCreated = eventLogRecord.TimeCreated;
				if (!timeCreated.HasValue)
				{
					continue;
				}
				DateTime valueOrDefault = timeCreated.GetValueOrDefault();
				if (eventLogRecord.ProviderName != "Microsoft-Windows-Kernel-Power" || eventLogRecord.LogName != "System")
				{
					continue;
				}
				IList<object> propertyValues = eventLogRecord.GetPropertyValues(propertySelector);
				if (propertyValues.Count != array.Length)
				{
					continue;
				}
				Dictionary<string, string> dictionary = new Dictionary<string, string>(StringComparer.Ordinal);
				for (int l = 0; l < array.Length; l++)
				{
					object obj = propertyValues[l];
					if (obj is bool || obj is byte || obj is ushort || obj is uint || obj is ulong || obj is short || obj is int || obj is long || obj is string)
					{
						dictionary[array[l]] = Convert.ToString(propertyValues[l], CultureInfo.InvariantCulture) ?? "";
					}
				}
				list.Add(Standby507Evidence.FromFields(item, (ulong)recordId.Value, valueOrDefault.ToUniversalTime(), dictionary));
				continue;
			}
		}
		return list;
	}
}
