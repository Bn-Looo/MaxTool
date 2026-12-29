using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace MaxTool.Core.Services;

public static class Standby507Evidence
{
	public sealed record Mark(int EventId, ulong Record, ulong Boot, ulong Scenario, DateTime At, Dictionary<string, string> Fields);

	public const int EdgeToleranceSeconds = 30;

	public static bool MayReadFromConsole(string? mode, bool registeredConsole, bool currentMainView, bool presented, bool requested)
	{
		return mode == "console" && registeredConsole && currentMainView && presented && requested;
	}

	public static Standby507Result ReadProjected(bool requested, DateTime? fromUtc, DateTime? toUtc, bool onBatteryBefore, Func<DateTime, DateTime, IReadOnlyList<Mark?>> read)
	{
		if (!requested)
		{
			return new Standby507Result("not-requested");
		}
		if (fromUtc.HasValue)
		{
			DateTime start = fromUtc.GetValueOrDefault();
			if (toUtc.HasValue)
			{
				DateTime end = toUtc.GetValueOrDefault();
				if (start.Kind == DateTimeKind.Utc && end.Kind == DateTimeKind.Utc && !(start >= end) && !(end - start > TimeSpan.FromDays(7.0)) && start.Year >= 2000 && end.Year <= 2999)
				{
					IReadOnlyList<Mark?> readOnlyList;
					try
					{
						readOnlyList = read(start, end);
					}
					catch (Exception ex) when (((ex is UnauthorizedAccessException || ex is IOException || ex is InvalidOperationException) ? 1 : 0) != 0)
					{
						return new Standby507Result("unavailable");
					}
					if (readOnlyList.Count > 16)
					{
						return new Standby507Result("ambiguous");
					}
					Mark[] source = readOnlyList.OfType<Mark>().ToArray();
					Mark[] source2 = source.Where((Mark m) => m.EventId == 506 && Math.Abs((start - m.At).TotalSeconds) <= 30.0).ToArray();
					Mark[] exits = source.Where((Mark m) => m.EventId == 507 && Math.Abs((end - m.At).TotalSeconds) <= 30.0).ToArray();
					(Mark, Mark)[] array = (from e in source2
						from x in exits
						where e.Boot == x.Boot && e.Scenario == x.Scenario && e.Record < x.Record && e.At < x.At
						select (Entry: e, Exit: x)).Take(2).ToArray();
					if (array.Length != 1)
					{
						return new Standby507Result((array.Length == 0) ? "unmatched" : "ambiguous");
					}
					(Mark, Mark) tuple = array[0];
					Dictionary<string, string> fields = tuple.Item2.Fields;
					decimal num = (decimal)(tuple.Item2.At - tuple.Item1.At).Ticks / 10m;
					ulong? num2 = Num(fields, "DurationInUs");
					if (!num2.HasValue || num2.GetValueOrDefault() == 0L || Math.Abs(num - (decimal)num2.Value) > Math.Min(num / 10m, 30000000m))
					{
						return new Standby507Result("duration-unknown");
					}
					ulong? num3 = Num(fields, "DripsResidencyInUs");
					bool? zeroDrips = ((num3.HasValue && num3.Value <= num2.Value) ? new bool?(num3.Value == 0) : null);
					ulong? num4 = Num(fields, "Reason");
					bool? flag;
					if (num4 == 32)
					{
						flag = true;
					}
					else
					{
						bool flag2;
						switch (num4)
						{
						case 1uL:
						case 15uL:
						case 31uL:
						case 33uL:
						case 34uL:
						case 55uL:
							flag2 = true;
							break;
						default:
							flag2 = false;
							break;
						}
						flag = (flag2 ? new bool?(false) : null);
					}
					bool? mouseWake = flag;
					decimal? drainPctPerHour = null;
					ulong? num5 = Num(fields, "SleepEnergyCapacityAtStart");
					ulong? num6 = Num(fields, "SleepEnergyCapacityAtEnd");
					ulong? num7 = Num(fields, "SleepFullEnergyCapacityAtStart");
					ulong? num8 = Num(fields, "SleepFullEnergyCapacityAtEnd");
					ulong? num9 = Num(fields, "SleepDurationInUs");
					if (onBatteryBefore && (!Flag(fields, "PowerStateAc")).GetValueOrDefault())
					{
						flag = Flag(fields, "SleepEntered");
						if (flag.HasValue && flag.GetValueOrDefault() && num7.HasValue)
						{
							ulong valueOrDefault = num7.GetValueOrDefault();
							if (valueOrDefault != 0L && valueOrDefault < uint.MaxValue && num8 == num7 && num5.HasValue && num5.GetValueOrDefault() != 0L && num5 <= num7 && num6.HasValue && num6 <= num5 && num9.HasValue && num9.GetValueOrDefault() >= 1800000000 && num9 <= num2)
							{
								drainPctPerHour = 100m * (decimal)(num5.Value - num6.Value) / (decimal)num7.Value * 3600000000m / (decimal)num9.Value;
							}
						}
					}
					return new Standby507Result("matched", zeroDrips, Flag(fields, "AudioPlaying"), mouseWake, drainPctPerHour, drainPctPerHour.HasValue ? new bool?(drainPctPerHour.Value >= 1m) : null, num4 == 55);
				}
			}
		}
		return new Standby507Result("no-session");
	}

	private static ulong? Num(IReadOnlyDictionary<string, string> f, string key)
	{
		if (!f.TryGetValue(key, out string? value) || !ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var result))
		{
			return null;
		}
		return result;
	}

	private static bool? Flag(IReadOnlyDictionary<string, string> f, string key)
	{
		if (f.TryGetValue(key, out string? value))
		{
			bool? result;
			switch (value.ToLowerInvariant())
			{
			case "true":
			case "1":
				result = true;
				break;
			case "false":
			case "0":
				result = false;
				break;
			default:
				result = null;
				break;
			}
			return result;
		}
		return null;
	}

	public static Mark? FromFields(int id, ulong record, DateTime at, Dictionary<string, string> fields)
	{
		ulong? num = Num(fields, "BootId");
		ulong? num2 = Num(fields, "ScenarioInstanceIdV2");
		if ((uint)(id - 506) > 1u || record == 0L || at.Kind != DateTimeKind.Utc || !num.HasValue || !num2.HasValue || num2.GetValueOrDefault() == 0L)
		{
			return null;
		}
		return new Mark(id, record, num.Value, num2.Value, at, fields);
	}
}
