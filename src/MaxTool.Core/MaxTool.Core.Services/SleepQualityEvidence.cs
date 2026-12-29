using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace MaxTool.Core.Services;

public static class SleepQualityEvidence
{
	public const string WindowsPowerProvider = "Microsoft-Windows-Power-Troubleshooter";

	public static bool IsSystemResume(string source)
	{
		switch (source)
		{
		case "SystemEvents.Resume":
		case "WM_POWERBROADCAST:0x7":
		case "WM_POWERBROADCAST:0x12":
		case "WM_POWERBROADCAST:0x6":
			return true;
		default:
			return false;
		}
	}

	public static bool ProvesSleepGap(SleepInterruptClock? previous, SleepInterruptClock? current, TimeSpan minimumElapsed)
	{
		if (previous.HasValue)
		{
			SleepInterruptClock valueOrDefault = previous.GetValueOrDefault();
			if (current.HasValue)
			{
				SleepInterruptClock valueOrDefault2 = current.GetValueOrDefault();
				if (valueOrDefault2.IncludingSleep100ns >= valueOrDefault.IncludingSleep100ns && valueOrDefault2.AwakeOnly100ns >= valueOrDefault.AwakeOnly100ns)
				{
					ulong num = valueOrDefault2.IncludingSleep100ns - valueOrDefault.IncludingSleep100ns;
					ulong num2 = valueOrDefault2.AwakeOnly100ns - valueOrDefault.AwakeOnly100ns;
					if (minimumElapsed.Ticks >= 0 && num >= (ulong)minimumElapsed.Ticks && num >= num2)
					{
						return num - num2 >= (ulong)TimeSpan.FromSeconds(2.0).Ticks;
					}
					return false;
				}
			}
		}
		return false;
	}

	public static SleepReportAcceptance Build(DeviceSleepReport? report, bool pending, WindowsWakeEvidence windows)
	{
		string session;
		if ((object?)report == null)
		{
			session = "none";
		}
		else
		{
			string text;
			if (report.ResumedWithoutSuspend)
			{
				text = "unpaired";
			}
			else
			{
				string state = windows.State;
				text = ((state == "matched" || state == "matched-no-source") ? "windows-confirmed" : (IsSystemResume(report.Source) ? "notifications" : ((report.Source == "InterruptClockGap") ? "clock-evidence" : "unverified")));
			}
			session = text;
		}
		return new SleepReportAcceptance(session, ((object?)report == null) ? "unknown" : (pending ? "pending" : (report.DropWh.HasValue ? "two-readings" : "unknown")), "not-attempted", windows);
	}

	public static WindowsWakeEvidence FindWake(DeviceSleepReport? report, IEnumerable<string> events)
	{
		if ((object?)report != null)
		{
			DateTime? suspendedUtc = report.SuspendedUtc;
			if (suspendedUtc.HasValue)
			{
				DateTime valueOrDefault = suspendedUtc.GetValueOrDefault();
				if (!report.ResumedWithoutSuspend && !(valueOrDefault > report.ResumedUtc))
				{
					HashSet<(DateTimeOffset, DateTimeOffset, string?)> hashSet = new HashSet<(DateTimeOffset, DateTimeOffset, string?)>();
					XNamespace xNamespace = XNamespace.Get("http://schemas.microsoft.com/win/2004/08/events/event");
					foreach (string item2 in events.Take(16))
					{
						int length = item2.Length;
						if (length < 1 || length > 32000)
						{
							continue;
						}
						try
						{
							using StringReader input = new StringReader(item2);
							using XmlReader reader = XmlReader.Create(input, new XmlReaderSettings
							{
								DtdProcessing = DtdProcessing.Prohibit,
								XmlResolver = null,
								MaxCharactersInDocument = 32000L
							});
							XElement? root = XDocument.Load(reader).Root;
							XElement? xElement = root?.Element(xNamespace + "System");
							if (xElement == null || xElement.Element(xNamespace + "Provider")?.Attribute("Name")?.Value != "Microsoft-Windows-Power-Troubleshooter" || xElement.Element(xNamespace + "EventID")?.Value != "1")
							{
								continue;
							}
							XElement[]? values = root?.Element(xNamespace + "EventData")?.Elements(xNamespace + "Data").ToArray();
							if (values != null && TryIsoUtc(Field("SleepTime"), out var result) && TryIsoUtc(Field("WakeTime"), out var result2) && !(result >= result2) && !(Math.Abs((result.UtcDateTime - valueOrDefault.ToUniversalTime()).TotalSeconds) > 75.0) && !(Math.Abs((result2.UtcDateTime - report.ResumedUtc.ToUniversalTime()).TotalSeconds) > 75.0))
							{
								string? text = Field("WakeSourceText")?.Trim();
								if (!int.TryParse(Field("WakeSourceType"), NumberStyles.None, CultureInfo.InvariantCulture, out var result3) || result3 <= 0 || string.IsNullOrEmpty(text) || text.Length > 200 || text.Any(char.IsControl))
								{
									text = null;
								}
								hashSet.Add((result, result2, text));
							}
							string? Field(string name)
							{
								string name2 = name;
								XElement[] array = values.Where((XElement x) => x.Attribute("Name")?.Value == name2).Take(2).ToArray();
								if (array.Length != 1)
								{
									return null;
								}
								return array[0].Value;
							}
						}
						catch (XmlException)
						{
						}
					}
					if (hashSet.Count > 1)
					{
						return new WindowsWakeEvidence("ambiguous");
					}
					if (hashSet.Count == 0)
					{
						return new WindowsWakeEvidence("unmatched");
					}
					string? item = hashSet.Single().Item3;
					if (item == null)
					{
						return new WindowsWakeEvidence("matched-no-source");
					}
					return new WindowsWakeEvidence("matched", item);
				}
			}
		}
		return new WindowsWakeEvidence("not-paired");
	}

	private static bool TryIsoUtc(string? value, out DateTimeOffset result)
	{
		result = default(DateTimeOffset);
		if (value != null)
		{
			int length = value.Length;
			if (length >= 20 && length <= 40 && value.Contains('T') && (value.EndsWith('Z') || value.EndsWith("+00:00", StringComparison.Ordinal)))
			{
				return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out result);
			}
		}
		return false;
	}
}
